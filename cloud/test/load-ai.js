// How much memory the server needs when everything that AI may take is taken, while sync is as busy as in load.js, and whether it comes back:
//   node test/load-ai.js [people] [seconds for each busy part] [seconds to rest at the end]
// 300 people: a PC with its line and its account's listener, and a phone that listens. The questions and answers are the biggest that are allowed.
// The server runs apart, with the heap that Node gives itself in the pod (256 MB of its 512). What it says is all of its memory, looked at 50 times a second.
import { fork } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import http from 'node:http';
import { connect } from 'node:net';
import { fileURLToPath } from 'node:url';
import { getHeapSpaceStatistics } from 'node:v8';
const MB = 1024 * 1024, me = fileURLToPath(import.meta.url), sleep = ms => new Promise(r => setTimeout(r, ms));

if (process.argv[2] === 'server') {
  const { start } = await import('./people.js'), s = await start(); let most = 0, room = 0, open = 0, top = null;
  const look = () => { const m = process.memoryUsage.rss(); if (m > most) { most = m; top = process.memoryUsage(); top.young = getHeapSpaceStatistics().filter(x => /new/.test(x.space_name)).reduce((n, x) => n + x.space_size, 0); } const h = s.server.ai.held; room = Math.max(room, h.letters); open = Math.max(open, h.open); }; setInterval(look, 20);
  process.on('message', async ({ n, what, who, nonce }) => {
    let out = null;
    if (what === 'token') out = s.google.token(who, { nonce });
    if (what === 'look') { look(); const m = process.memoryUsage(); out = { most, top, now: m.rss, heap: m.heapUsed, buffers: m.arrayBuffers, room, open, held: s.server.ai.held, sockets: await new Promise(r => s.server.getConnections((e, c) => r(c))), errors: s.errors.map(e => e.stack), max: process.resourceUsage().maxRSS * 1024 }; most = room = open = 0; }
    if (what === 'clean') { for (let i = 0; i < 3; i++) { globalThis.gc(); await sleep(50); } }
    if (what === 'quit') { process.removeAllListeners('disconnect'); await s.stop(); return process.exit(0); }
    process.send({ n, out });
  });
  process.on('disconnect', () => s.stop().finally(() => process.exit(1))); // never stays behind with its database
  process.send({ base: s.base });
} else {
  const people = Number(process.argv[2] ?? 300), seconds = Number(process.argv[3] ?? 40), rest = Number(process.argv[4] ?? 330);
  const child = fork(me, ['server'], { execArgv: [...(process.env.FLAGS ?? '--max-old-space-size=256 --max-semi-space-size=4').split(' '), '--expose-gc'] }), asked = new Map(); let n = 0;
  const base = await new Promise((ok, no) => { child.on('exit', c => no(new Error(`The server stopped: ${c}`))); child.on('message', m => { if (m.base) ok(m.base); else { asked.get(m.n)(m.out); asked.delete(m.n); } }); }), port = Number(new URL(base).port);
  child.on('exit', c => { if (c) { console.log(`THE SERVER FELL OVER: ${c}`); process.exit(1); } });
  const tell = (what, more) => new Promise(ok => { asked.set(++n, ok); child.send({ n, what, ...more }); }), mb = x => Math.round(x / MB), problems = new Map(), count = k => problems.set(k, (problems.get(k) ?? 0) + 1);
  const show = async what => { const r = await tell('look'); console.log(`${what.padEnd(58)} most ${String(mb(r.most)).padStart(3)} MB (heap ${mb(r.top.heapTotal)}, of it young ${mb(r.top.young)}, buffers ${mb(r.top.external)}), now ${String(mb(r.now)).padStart(3)} (heap ${mb(r.heap)}, buffers ${mb(r.buffers)}); boxes ${(r.room / MB).toFixed(1)} MB, open ${r.open}, names ${r.held.questions}, lines ${r.held.lines}, sockets ${r.sockets}`); return r; };

  // ---- the people. Everyone has an address of their own, as on the internet
  const agent = new http.Agent({ keepAlive: true, maxSockets: Infinity }); let address = 0;
  const head = (key, len) => ({ ...(key && { authorization: `Bearer ${key}` }), 'x-forwarded-for': `10.${address >> 16 & 255}.${address >> 8 & 255}.${address++ & 255}`, ...(len !== undefined && { 'content-type': 'application/json', 'content-length': len }) });
  /** `leave`: hangs up after so many milliseconds. */
  const ask = (method, path, key, body, leave) => new Promise((ok, no) => {
    const b = body === undefined ? undefined : typeof body === 'string' ? body : JSON.stringify(body), r = http.request({ port, method, path, agent, headers: head(key, b === undefined ? undefined : Buffer.byteLength(b)) }, a => { const parts = []; a.on('data', d => parts.push(d)); a.on('end', () => ok({ status: a.statusCode, text: Buffer.concat(parts) })); a.on('error', no); });
    r.on('error', no); if (leave) setTimeout(() => r.destroy(new Error('left')), leave); r.end(b);
  }), json = async (...a) => { const r = await ask(...a); return { status: r.status, ...JSON.parse(r.text) }; };
  const all = async (list, many, f) => { let i = 0; await Promise.all(Array.from({ length: many }, async () => { while (i < list.length) await f(list[i++]); })); };
  async function signIn(who, platform) { const { nonce } = await json('POST', '/v1/nonce', null, {}), r = await json('POST', '/v1/sign-in', null, { app: 'com.arafeh.myapps', device: { platform, name: platform, os: 'x', machine: `machine-of-${platform}-000` }, nonce, idToken: await tell('token', { who, nonce }) }); if (!r.key) throw new Error(JSON.stringify(r)); return r; }
  const CLIP = 'com.arafeh.clipvault', key = (() => { const k = Buffer.alloc(384, 0xab); k[383] = 1; return k.toString('base64'); })(), box = n => randomBytes(n).toString('base64');
  const QUESTION = box(1 + 384 + 16 + 65552 + 32), ANSWER = box(1 + 16 + 262160 + 32), folk = [];
  await all(Array.from({ length: people }, (_, i) => i), 1, async i => { const pc = await signIn(`p${i}`, 'windows'), phone = await signIn(`p${i}`, 'android'); folk[i] = { i, phone: phone.key, pc: pc.key, device: pc.device, app: (await json('POST', '/v1/apps', phone.key, { app: CLIP })).key }; });
  await tell('clean'); await show(`${people} people signed in, nobody there`);

  // ---- what stays open. `deaf`: a socket that is there and never reads, as when a phone or PC lost its connection without a word
  function stream(method, path, k, body, heard, ended) {
    let gone = false, r; const o = { stop() { gone = true; r.destroy(); }, get gone() { return gone; } };
    o.ready = new Promise(ok => { const b = body && JSON.stringify(body); r = http.request({ port, method, path, agent: false, headers: head(k, b ? Buffer.byteLength(b) : undefined) }, a => { ok(a.statusCode); let t = ''; a.setEncoding('utf8'); a.on('data', d => { t += d; let i; while ((i = t.indexOf('\n\n')) >= 0) { const m = /^event: (.+)\ndata: (.+)$/.exec(t.slice(0, i)); t = t.slice(i + 2); if (m && !gone) heard?.(m[1], m[2]); } }); a.on('close', () => { if (!gone) { gone = true; ended?.(); } }); a.on('error', () => {}); }); r.on('error', () => { gone = true; ok(0); }); r.end(b); });
    return o;
  }
  const deaf = (method, path, k, body) => { const b = body ? JSON.stringify(body) : '', c = connect(port, '127.0.0.1'); c.on('error', () => {}); c.pause(); c.write(`${method} ${path} HTTP/1.1\r\nhost: x\r\n${Object.entries(head(k, body ? Buffer.byteLength(b) : undefined)).map(([a, v]) => `${a}: ${v}`).join('\r\n')}\r\n\r\n${b}`); return c; };
  const work = { v: 1, key, apps: { [CLIP]: 'ready' } }; let slowPc = 2000, slowAi = 2000, answers = 0, over = false;
  const line = p => { p.line = stream('POST', '/v1/ai/work', p.pc, work, async (event, data) => {
    if (event !== 'question') return; const { id } = JSON.parse(data), at = `/v1/ai/questions/${id}`;
    try { await sleep(Math.random() * slowPc); if ((await ask('POST', `${at}/take`, p.pc, {})).status !== 200) return; await sleep(Math.random() * slowAi);
      for (let i = 0; i < 60; i++) { const r = await ask('POST', `${at}/answer`, p.pc, `{"box":"${ANSWER}"}`); if (r.status === 503) { count('answer had to wait'); await sleep(1000); continue; } if (r.status === 200) answers++; else count(`answer ${JSON.parse(r.text).code}`); return; } } catch (e) { count(`PC: ${e.message}`); }
  }, () => { if (!over) { count('line ended'); setTimeout(() => { if (p.line.gone && !over) line(p); }, 1000); } }); return p.line.ready; }; // as My Apps does
  const listen = p => { p.ears = stream('GET', '/v1/listen?ai=1', p.app); p.own = stream('GET', '/v1/listen', p.pc); return Promise.all([p.ears.ready, p.own.ready]); };
  await all(folk, 20, async p => { await line(p); await listen(p); }); await tell('clean'); await sleep(1000); const calm = await show('all PCs ready, all phones listening'); if (calm.held.lines !== people) throw new Error('Not all PCs are ready');

  // ---- sync, as load.js does it with 40 at once
  const keys = []; for (let i = 0; i < 20; i++) keys.push((await json('POST', '/v1/apps', folk[i].phone, { app: 'com.arafeh.crew' })).key);
  const texts = ['a'.repeat(4 * MB), '{"a":"b"}'.repeat(4 * MB / 9), '\u0001'.repeat(4 * MB), 'a\u0645'.repeat(4 * MB / 3)]; let syncs = 0, slowest = 0;
  const sync = async until => Promise.all(Array.from({ length: 40 }, async (_, i) => { for (let turn = i; Date.now() < until; turn++) { const k = keys[i >> 1], t = Date.now();
    try { const r = i % 2 ? await ask('GET', '/v1/sync?after=0', k) : await ask('POST', '/v1/sync', k, `{"changes":[{"id":"i","at":${t + i},"data":${JSON.stringify(texts[turn % 4])}}]}`); if (r.status === 200) { syncs++; slowest = Math.max(slowest, Date.now() - t); } else { count(`sync ${r.status}`); await sleep(1000); } } catch (e) { count(`sync: ${e.message}`); } } }));

  // ---- phones that ask, all the time, for as long as the server lets them
  let asks = 0, got = 0, longest = 0;
  async function question(p, leaves) {
    const id = randomBytes(16).toString('hex'), t = Date.now(), go = `{"id":"${id}","to":"${p.device}","box":"${QUESTION}"}`; asks++;
    try {
      let r = await ask('POST', '/v1/ai/questions', p.app, go, leaves && 200 + Math.random() * 3000);
      for (;;) { const s = JSON.parse(r.text); if (s.state === 'answered') { got++; longest = Math.max(longest, Date.now() - t); return; } if (s.state !== 'working') { count(`question ${s.code}`); if (r.status === 503) await sleep(1000); return; } r = await ask('GET', `/v1/ai/questions/${id}`, p.app); }
    } catch (e) { count(`phone ${e.message}`); }
  }
  const phones = async (until, leaving) => Promise.all(folk.slice(0, 260).map(async p => { while (Date.now() < until) { const t = Date.now(); await question(p, Math.random() < leaving); await sleep(Math.max(0, 3100 - (Date.now() - t))); } }));
  const report = what => { console.log(`   ${what}: ${syncs} syncs (slowest ${slowest} ms), ${asks} questions, ${got} answers fetched of ${answers} given (longest ${longest} ms)${[...problems].map(([k, v]) => `; ${k}: ${v}`).join('')}`); problems.clear(); syncs = slowest = asks = got = answers = longest = 0; };
  const during = s => Date.now() + s * 1000;

  if (process.env.ONLY === 'both') { slowPc = 5000; sync(during(seconds)); phones(during(seconds), 0.5); await sleep(seconds * 1000); await show('SYNC AND AI TOGETHER'); report('both'); child.removeAllListeners('exit'); child.send({ n: 0, what: 'quit' }); await new Promise(r => child.on('exit', r)); process.exit(0); }
  await sync(during(seconds)); const only = await show('sync alone, 40 at once'); report('sync');
  await phones(during(seconds), 0); const asking = await show('AI alone: biggest questions and answers'); report('AI');
  slowPc = 5000; await phones(during(seconds), 0.7); const full = await show('AI alone, slow PCs, and phones that leave their answer'); report('AI');
  await Promise.all([sync(during(seconds)), phones(during(seconds), 0.5)]); const both = await show('SYNC AND AI TOGETHER'); report('both'); slowPc = 2000;

  // ---- they drop off in the middle, again and again
  const flat = []; let sockets = [];
  for (let round = 1; round <= 6; round++) {
    const until = during(seconds / 2), busy = Promise.all([sync(until), phones(until, 0.5)]), drop = (async () => { while (Date.now() < until) {
      await all([...folk].sort(() => Math.random() - 0.5).slice(0, 60), 20, async p => {
        if (Math.random() < 0.5) { p.line.stop(); p.ears.stop(); await sleep(Math.random() * 300); await line(p); p.ears = stream('GET', '/v1/listen?ai=1', p.app); }
        else { sockets.push(deaf('POST', '/v1/ai/questions', p.app, { id: randomBytes(16).toString('hex'), to: p.device, box: QUESTION })); if (Math.random() < 0.3) { p.line.stop(); sockets.push(deaf('POST', '/v1/ai/work', p.pc, work)); for (let i = 0; i < 3; i++) question(p, true); setTimeout(() => line(p), 9000); } }
      }); await sleep(700); } })();
    await Promise.all([busy, drop]); const r = await show(`dropping off, round ${round}: ${sockets.length} silent so far`); report('round'); flat.push(r);
  }
  if (sockets.length) await sleep(75000); await tell('clean'); const settled = await show('75 seconds later, silent ones still connected');
  for (const c of sockets) c.destroy(); sockets = []; await all(folk, 20, async p => { if (p.line.gone) await line(p); }); await sleep(rest * 1000); const alone = await show(`${rest} seconds of rest, not told to clean up`); await tell('clean'); const end = await show('and cleaned up');
  const most = Math.max(...[only, asking, full, both, ...flat].map(r => r.most)); console.log(`most ever ${mb(end.max)} MB (looked at: ${mb(most)}); heap and buffers ${mb(calm.heap + calm.buffers)} MB before, ${mb(end.heap + end.buffers)} MB after; at rest ${mb(calm.now)} MB before, ${mb(alone.now)} after`);
  console.log(`problems in the server: ${end.errors.length ? end.errors.join('\n') : 'none'}`); over = true; for (const p of folk) { p.line.stop(); p.ears.stop(); p.own.stop(); } agent.destroy();
  child.removeAllListeners('exit'); const bye = new Promise(r => child.on('exit', r)); child.send({ n: 0, what: 'quit' }); asked.set(0, () => {}); await bye; process.exit(0);
}
