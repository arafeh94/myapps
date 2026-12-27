// The real server for the SDK's test, with a stand-in for Google. Run by run.py.
// For the Android apps in an emulator: PORTS=8098,8097 node serve.js, and build with -Pserver=http://10.0.2.2:8098 -Pgoogle=http://10.0.2.2:8097
import { createServer, request } from 'node:http';
import { start, CLIP, CREW } from '../people.js';
import { pretendPc } from '../pretend-pc.js';

const ai = { app: 1000, person: 1000 }, s = await start({ limits: { ai } }), stores = new Map(), pcs = new Map(); let down = false, old = false, newest = null; // the server after a restart: the same database, and nothing in memory
// A server from before the limits: 512 KB for an item, which it doesn't tell, and not much space.
const small = s.make({ item: 512 * 1024, app: 3500000 }); await new Promise(r => small.listen(0, '127.0.0.1', r));
const before = createServer((q, a) => q.pipe(request({ port: small.address().port, path: q.url, method: q.method, headers: q.headers }, async r => {
  if (r.headers['content-type'] === 'text/event-stream') { a.writeHead(r.statusCode, r.headers); a.on('close', () => r.destroy()); return r.pipe(a); }
  let t = ''; r.setEncoding('utf8'); for await (const p of r) t += p; const said = JSON.parse(t); delete said.limits; const { 'content-length': _, 'transfer-encoding': __, ...h } = r.headers; a.writeHead(r.statusCode, h); a.end(JSON.stringify(said));
}).on('error', () => a.destroy()))); await new Promise(r => before.listen(0, '127.0.0.1', r));
/** Asks the server that runs now, which tells whoever listens there. */
const remove = async (path, key) => (await fetch(`http://127.0.0.1:${(newest ?? s.server).address().port}${path}`, { method: 'DELETE', headers: { authorization: `Bearer ${key}` } })).text();
// A server that is full: what is big hears 503, is cut off in the middle, or was saved while its answer got lost, one after the other. Small things pass.
const trouble = { up: [], down: [] }; let isRough = false; const BUSY = '{"error":"Busy. Try again in a moment.","code":"busy"}';
const rough = createServer((q, a) => {
  const what = q.url.startsWith('/v1/sync') && q.method === 'POST' && Number(q.headers['content-length']) > 1e6 ? trouble.up.shift() : null; q.on('error', () => {}); a.on('error', () => {});
  if (what === 'busy') { a.writeHead(503, { 'content-type': 'application/json' }).end(BUSY); return; }
  if (what === 'cut') { let n = 0; q.on('data', d => { n += d.length; if (n > 1e6) q.destroy(); }); return; }
  q.pipe(request({ port: new URL(s.base).port, path: q.url, method: q.method, headers: q.headers }, async r => {
    if (r.headers['content-type'] === 'text/event-stream') { a.writeHead(r.statusCode, r.headers); a.on('close', () => r.destroy()); return r.pipe(a); }
    const all = []; for await (const p of r) all.push(p); const said = Buffer.concat(all); if (what === 'lost') return a.destroy();
    const down = q.method === 'GET' && said.length > 1e6 ? trouble.down.shift() : null; if (down === 'busy') return a.writeHead(503, { 'content-type': 'application/json' }).end(BUSY);
    a.writeHead(r.statusCode, r.headers); if (down === 'cut') return a.write(said.subarray(0, said.length / 2), () => a.destroy()); a.end(said);
  }).on('error', () => a.destroy()));
}); await new Promise(r => rough.listen(0, '127.0.0.1', r));
const control = createServer(async (req, res) => {
  const u = new URL(req.url, 'http://x'), who = u.searchParams.get('who'); let out = 'ok';
  try {
    if (u.pathname === '/key') { // what My Apps does after the person pressed Allow
      if (who === 'nobody') out = JSON.stringify({ error: 'cancelled', message: 'You did not sign in.' });
      else { const me = await s.signIn(who, u.searchParams.get('machine')), k = await s.call('POST', '/v1/apps', { app: CLIP }, me.key); out = JSON.stringify({ key: k.key, name: me.name, email: me.email }); }
    }
    if (u.pathname === '/two-apps') { const me = await s.signIn(who, 'one-phone'), k = []; for (const app of [CLIP, CREW]) k.push((await s.call('POST', '/v1/apps', { app }, me.key)).key); out = JSON.stringify({ me: me.key, clip: k[0], crew: k[1] }); }
    // The person's PC with the AI: ../pretend-pc.js
    if (u.pathname === '/pc') {
      const name = u.searchParams.get('name') ?? 'desk', at = `${who}/${name}`, state = u.searchParams.get('state'), how = u.searchParams.get('how'), what = u.searchParams.get('do'); let p = pcs.get(at);
      if (!p) pcs.set(at, p = await pretendPc({ s, server: () => `http://127.0.0.1:${door.address().port}`, who, name, state: state ?? 'ready', how: how ?? 'echo' })); else { if (how) p.how = how; if (state) await p.say(state); }
      if (what === 'pick') await p.pick(); if (what === 'let-go') p.letGo(); if (what === 'new-key') await p.newKey(); if (what === 'off') { p.off(); pcs.delete(at); }
      out = JSON.stringify({ device: p.device, code: p.code(), heard: p.heard, asked: p.asked, stopped: p.stopped, known: p.known() });
    }
    if (u.pathname === '/restart') { const was = newest; newest = s.make({ ai }); await new Promise(r => newest.listen(0, '127.0.0.1', r)); for (const c of open) c.destroy(); if (was) { was.hangUp(); was.closeAllConnections(); was.close(); } }
    if (u.pathname === '/token') out = s.google.token(who, { nonce: u.searchParams.get('nonce') }); // what Google's sheet gives an Android app
    // For the test of My Apps itself (windows/test/run.py): the person at Google, and the same person on a phone.
    if (u.pathname === '/browser') {
      const g = new URL(u.searchParams.get('url')), p = g.searchParams, back = p.get('redirect_uri');
      if (g.origin !== 'https://accounts.google.com' || p.get('code_challenge_method') !== 'S256') throw new Error('wrong sign-in page');
      await fetch(`${back}favicon.ico`).then(r => r.text()); await fetch(`${back}?code=stolen&state=wrong`).then(r => r.text());
      out = await (await fetch(back + (who === 'nobody' ? `?error=access_denied&state=${p.get('state')}` : `?code=${s.google.code(who, p.get('code_challenge'), back)}&state=${p.get('state')}`))).text();
    }
    if (u.pathname === '/phone') { const me = await s.signIn(who, u.searchParams.get('name') ?? 'Pixel 9'); out = me.key ? 'ok' : JSON.stringify(me); stores.set(who, me.key); }
    if (u.pathname === '/account') out = JSON.stringify(await s.call('GET', '/v1/account', null, stores.get(who)));
    if (u.pathname === '/remove-app' || u.pathname === '/sign-out-others') {
      if (!stores.has(who)) stores.set(who, (await s.signIn(who, 'phone')).key); const key = stores.get(who);
      if (u.pathname === '/remove-app') await remove(`/v1/apps/${CLIP}`, key);
      else for (const d of (await s.call('GET', '/v1/account', null, key)).devices) if (!d.thisOne) await remove(`/v1/devices/${d.id}`, key);
    }
    if (u.pathname === '/old' || u.pathname === '/new') { old = u.pathname === '/old'; for (const c of open) c.destroy(); }
    if (u.pathname === '/trouble') { isRough = true; trouble.up = ['busy', 'cut', 'lost']; trouble.down = ['busy', 'cut']; for (const c of open) c.destroy(); }
    if (u.pathname === '/trouble-left') out = String(trouble.up.length + trouble.down.length); if (u.pathname === '/calm') { isRough = false; for (const c of open) c.destroy(); }
    if (u.pathname === '/down') down = true; if (u.pathname === '/up') down = false;
    if (u.pathname === '/memory') out = String(Math.round(process.resourceUsage().maxRSS / 1024)); // the most it ever had, in MB
    if (u.pathname === '/errors') out = s.errors.filter(e => !/^In the questions for the AI: \w+ ECONNRESET/.test(e.stack)).map(e => e.stack).join('\n') || 'none';
    res.end(out);
  } catch (e) { res.writeHead(500).end(String(e.stack)); }
  if (u.pathname === '/quit') { for (const p of pcs.values()) p.off(); if (newest) { newest.hangUp(); newest.closeAllConnections(); newest.close(); } door.close(); before.closeAllConnections(); before.close(); rough.closeAllConnections(); rough.close(); small.hangUp(); small.closeAllConnections(); small.close(); await s.stop(); process.exit(0); }
});
// The SDK talks to this door, so the server can "go away" and come back at the same address.
const open = new Set();
import { connect, createServer as createDoor } from 'node:net';
const door = createDoor(c => { c.on('error', () => {}); if (down) return c.destroy(); const t = connect(old ? before.address().port : isRough ? rough.address().port : newest ? newest.address().port : new URL(s.base).port, '127.0.0.1'); open.add(c); c.on('close', () => { open.delete(c); t.destroy(); }); t.on('error', () => {}); t.on('close', () => c.destroy()); c.pipe(t).pipe(c); });
setInterval(() => { if (down) for (const c of open) c.destroy(); }, 20);
const [here, there] = (process.env.PORTS ?? '0,0').split(',').map(Number);
await new Promise(r => door.listen(here, '127.0.0.1', r)); await new Promise(r => control.listen(there, '127.0.0.1', r));
console.log(JSON.stringify({ server: `http://127.0.0.1:${door.address().port}`, control: `http://127.0.0.1:${control.address().port}` }));
