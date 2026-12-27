// For run.py: one address for the store and the accounts, as on the real server, with the real code of both behind it; and a way through to Relay that
// notes when things pass. Notes have addresses, times and sizes, never a body.   node servers.mjs <folder> <port> <control port>
import { spawn } from 'node:child_process'; import { createServer, request } from 'node:http'; import { createInterface } from 'node:readline'; import { fileURLToPath } from 'node:url';
import { start } from '../people.js';

const [folder, port, controlPort] = process.argv.slice(2), clock = () => performance.timeOrigin + performance.now(), notes = [];
const store = spawn('node', [fileURLToPath(new URL('../../../windows/test/server.mjs', import.meta.url)), folder], { stdio: ['ignore', 'pipe', 'inherit'] }), shop = JSON.parse(await new Promise(r => createInterface({ input: store.stdout }).once('line', r)));
const s = await start(); let now = s.server; // with the limits of the real one
/** Passes everything on as it comes. */
function pass(to, what) {
  return createServer((q, a) => {
    const n = { what, method: q.method, path: q.url.replace(/([0-9a-f]{6})[0-9a-f]{26}/, '$1'), from: clock(), up: 0, down: 0 }; notes.push(n); q.on('data', d => { n.up += d.length; }); q.on('end', () => { n.whole = clock(); });
    const r = request({ host: '127.0.0.1', port: to(q), path: q.url, method: q.method, headers: q.headers, agent: false }, b => {
      n.status = b.statusCode; a.writeHead(b.statusCode, b.headers); a.flushHeaders(); b.on('data', d => { n.down += d.length; if (q.url === '/v1/ai/work') for (const m of d.toString().matchAll(/^event: (question|cancelled|wants)$/gm)) notes.push({ what: `to the PC: ${m[1]}`, from: clock() }); }); b.on('end', () => { n.to = clock(); }); b.on('error', () => a.destroy()); b.on('close', () => { if (!b.complete) a.destroy(); }); b.pipe(a);
    });
    r.on('error', () => a.destroy()); a.on('close', () => r.destroy()); q.pipe(r);
  });
}
const front = pass(q => q.url.startsWith('/v1/') ? now.address().port : new URL(shop.server).port, 'server'); let relayAt = 0; const relay = pass(() => relayAt, 'relay');
const control = createServer(async (q, a) => {
  const u = new URL(q.url, 'http://x'), v = Object.fromEntries(u.searchParams); let out = 'ok';
  try {
    switch (u.pathname) {
      case '/token': out = s.google.token(v.who, { nonce: v.nonce }); break;
      case '/browser': { const p = new URL(v.url).searchParams, back = p.get('redirect_uri'); out = await (await fetch(`${back}?code=${s.google.code(v.who, p.get('code_challenge'), back)}&state=${p.get('state')}`)).text(); break; }
      case '/restart': { const old = now; now = s.make(); await new Promise(r => now.listen(0, '127.0.0.1', r)); old.hangUp(); old.closeAllConnections(); if (old !== s.server) old.close(); break; }
      case '/relay': relayAt = Number(v.port); break;
      case '/notes': out = JSON.stringify(notes); break;
      case '/errors': out = s.errors.filter(e => !/ECONNRESET/.test(e.stack)).map(e => e.stack).join('\n') || 'none'; break;
      case '/quit': break; default: a.statusCode = 404;
    }
  } catch (e) { a.statusCode = 500; out = String(e.stack); }
  a.end(out); if (u.pathname === '/quit') { store.kill(); front.closeAllConnections(); if (now !== s.server) { now.hangUp(); now.closeAllConnections(); now.close(); } await s.stop(); process.exit(0); }
});
for (const [x, p] of [[front, port], [control, controlPort], [relay, 0]]) await new Promise(r => x.listen(Number(p), '127.0.0.1', r));
console.log(JSON.stringify({ shop: shop.control, relay: `http://127.0.0.1:${relay.address().port}` }));
