// For ai.py: the real account server, the person's phone, a second PC, and a stand-in for Relay's answer-only mode. All on this PC.
// Control: GET /<what>?... on the second port.
import { randomBytes } from 'node:crypto'; import { existsSync, readFileSync } from 'node:fs';
import { createServer } from 'node:http'; import { connect, createServer as createDoor } from 'node:net'; import path from 'node:path';
import { lockQuestion, newPcKey, openAnswer } from '../../cloud/test/ai-box.js'; import { start, STORE } from '../../cloud/test/people.js';

const relayFolder = process.argv[2], s = await start({ limits: { ai: { app: 1000, person: 1000 } } }), sleep = ms => new Promise(r => setTimeout(r, ms));
// The door keeps its address while the server behind it goes away and comes back.
let now = s.server, base = s.base, down = false; const open = new Set(), held = { ms: 0, now: false, take: 0, answer: 0 };
const door = createDoor(c => { c.on('error', () => {}); if (down) return c.destroy(); const t = connect(now.address().port, '127.0.0.1'); open.add(c); c.on('close', () => { open.delete(c); t.destroy(); }); t.on('error', () => {}); t.on('close', () => c.destroy()); t.pipe(c); c.on('end', () => t.end());
  c.on('data', d => {
    const what = /^POST \S+\/(take|answer) HTTP/.exec(d.toString('latin1'))?.[1]; if (held.now && what) held[what]++;
    if (what !== 'answer' || !held.ms) return t.write(d);
    const ms = held.ms; Object.assign(held, { ms: 0, now: true, take: 0, answer: 1 }); const body = d.indexOf('\r\n\r\n') + 4; t.write(d.subarray(0, body)); c.pause(); setTimeout(() => { held.now = false; if (!t.destroyed && body < d.length) t.write(d.subarray(body)); c.resume(); }, ms); // as a full server, which reads the box later
  }); });
async function restart(ai) { const old = now; now = s.make({ ai: { app: 1000, person: 1000, ...ai } }); await new Promise(r => now.listen(0, '127.0.0.1', r)); base = `http://127.0.0.1:${now.address().port}`; old.hangUp(); old.closeAllConnections(); if (old !== s.server) old.close(); }

async function call(method, p, key, body) {
  const r = await fetch(base + p, { method, headers: { ...(body && { 'content-type': 'application/json' }), authorization: `Bearer ${key}`, 'x-forwarded-for': `10.8.${Math.floor(Math.random() * 250)}.${Math.floor(Math.random() * 250)}` }, body: body && JSON.stringify(body) }); return { status: r.status, ...(await r.json()) };
}
const phones = new Map(), questions = new Map(), pcs = new Map(), pcKey = newPcKey();
async function phone(who, app) {
  if (!phones.has(who)) phones.set(who, { store: (await s.signIn(who, 'Pixel 9')).key, apps: new Map() });
  const p = phones.get(who); if (app && !p.apps.has(app)) p.apps.set(app, (await call('POST', '/v1/apps', p.store, { app })).key); return p.apps.get(app);
}
/** Asks as My Apps on the phone does: the state, the lock, the wait, and the same id again after a restart. */
async function ask(q) {
  const key = await phone(q.who, q.app), st = await call('GET', '/v1/ai', key), to = q.to ?? st.pc?.id; if (!to) return { code: st.state };
  const id = q.id ?? randomBytes(16).toString('hex'), old = questions.get(id), where = { id, app: q.app, pc: to }, mine = old ?? lockQuestion(st.pc?.key ?? pcKey.key, where, JSON.stringify({ v: 1, text: q.text ?? 'hi', ...(q.instructions && { instructions: q.instructions }), ...(q.parts && { parts: q.parts.split(',') }) }));
  let box = mine.box; if (q.bad) { const b = Buffer.from(box, 'base64'); b[b.length - 1] ^= 1; box = b.toString('base64'); } questions.set(id, mine);
  let a = await call('POST', '/v1/ai/questions', key, { id, to, box }).catch(() => ({ state: 'working' })), again = false;
  while (a.state === 'working' || (a.code === 'gone' && !again)) { if (a.code === 'gone') { again = true; await sleep(Number(q.back ?? 1500)); a = await call('POST', '/v1/ai/questions', key, { id, to, box }).catch(() => ({ state: 'working' })); } else a = await call('GET', `/v1/ai/questions/${id}`, key).catch(async () => { await sleep(100); return { state: 'working' }; }); }
  return a.state === 'answered' ? (({ v, text, ...rest }) => text === undefined ? rest : { answer: text })(JSON.parse(openAnswer(mine.k, where, a.box))) : { code: a.code };
}

// Relay: only what My Apps may use of it. Anything else is written down as wrong.
const asked = [], wrong = []; let updated = false, cancelled = 0, touched = 0, open_ = 0, session = 'one';
const relay = createServer(async (req, res) => {
  touched++; let t = ''; for await (const p of req) t += p; const file = path.join(relayFolder, 'key.txt'), key = existsSync(file) ? readFileSync(file, 'utf8') : '';
  if (!key || req.headers.authorization !== `Bearer ${key}`) return res.writeHead(401).end(); if (req.url !== '/mcp') { wrong.push(req.url); return res.writeHead(403).end(); } if (req.method === 'DELETE') return res.writeHead(204).end();
  const m = JSON.parse(t), stream = () => res.writeHead(200, { 'content-type': 'text/event-stream', 'mcp-session-id': session }), say = result => res.end(`event: message\ndata: ${JSON.stringify({ jsonrpc: '2.0', id: m.id, result })}\n\n`);
  if (m.method === 'initialize') { stream(); return say({ protocolVersion: '2025-06-18', capabilities: {}, serverInfo: { name: 'relay', version: '0' } }); }
  if (req.headers['mcp-session-id'] !== session) return res.writeHead(404).end(); if (m.method === 'notifications/cancelled') { cancelled++; return res.writeHead(202).end(); } if (m.method === 'notifications/initialized') return res.writeHead(202).end();
  const a = m.params.arguments, { schema, ...rest } = a ?? {}, names = Object.keys(rest).sort().join(); if (m.method !== 'tools/call' || m.params.name !== 'ask' || a.mode !== 'answer' || names !== 'mode,model,prompt,provider') { wrong.push(`${m.method} ${m.params?.name} ${names} ${a?.mode}`); return res.writeHead(400).end(); }
  if (schema && (schema.additionalProperties !== false || Object.keys(schema).join() !== 'type,properties,required,additionalProperties' || Object.keys(schema.properties).join() !== schema.required.join())) wrong.push('schema');
  asked.push(a); stream(); res.write(': still here\n\ndata: {"jsonrpc":"2.0","method":"notifications/message","params":{}}\n\n'); const hold = /HOLD:(\d+)/.exec(a.prompt); if (hold) { open_++; res.once('close', () => { open_--; }); await sleep(Number(hold[1])); } if (res.destroyed) return;
  const text = (o, isError) => say({ content: [{ type: 'text', text: JSON.stringify(o) }], ...(isError && { isError }) });
  if (a.prompt.includes('CHECK FAILED')) return say({ content: [{ type: 'text', text: 'answer_check_failed: mode "answer" can\'t be used with claude: its CLI 2.1 sends the model a file that the prompt only names' }], isError: true });
  if (a.prompt.includes('UPDATED') && !updated) { updated = true; return text({ answer: null, error: { kind: 'config', message: 'not_answer_only: claude was stopped, its CLI is version 2 and Relay had checked 1: ask again, and it is checked first' } }, true); }
  if (a.prompt.includes('SIGNED OUT')) return text({ answer: null, error: { kind: 'auth', message: 'not signed in (sign in with: claude auth login): 401' } }, true);
  if (a.prompt.includes('HAS TOOLS')) return text({ answer: null, error: { kind: 'config', message: 'not_answer_only: claude was stopped, its CLI started with the tool "Bash"; fix [answer] in its file' } }, true);
  if (a.prompt.includes('PLEASE FAIL')) return text({ answer: null, error: { kind: 'limit', message: `about ${a.prompt}` } }, true); if (a.prompt.includes('OTHER MODE')) return text({ answer: 'no', mode: 'auto' });
  if (schema && !a.prompt.includes('NO PARTS')) {
    const json = Object.fromEntries(schema.required.map(p => [p, `${p}: \u0645\u0631\u062d\u0628\u0627`])), last = schema.required.at(-1); json.more = 'not asked for';
    if (a.prompt.includes('PART MISSING')) delete json[last]; if (a.prompt.includes('PART EMPTY')) json[last] = ' \n'; if (a.prompt.includes('PART NUMBER')) json[last] = 5; return text({ answer: null, json, mode: 'answer' });
  }
  text({ json: null, answer: a.prompt.includes('BIG ANSWER') ? 'x'.repeat(300000) : `It's from ${a.model}: \u0645\u0631\u062d\u0628\u0627`, mode: 'answer', provider: a.provider, model: a.model });
});

const control = createServer(async (req, res) => {
  const u = new URL(req.url, 'http://x'), q = Object.fromEntries(u.searchParams); let out = 'ok';
  try {
    switch (u.pathname) {
      case '/browser': { const g = new URL(q.url), p = g.searchParams, back = p.get('redirect_uri'); out = await (await fetch(`${back}?code=${s.google.code(q.who, p.get('code_challenge'), back)}&state=${p.get('state')}`)).text(); break; }
      case '/phone': await phone(q.who, q.app); break;
      case '/other-phone': await s.signIn(q.who, 'Galaxy S24'); break;
      case '/state': out = (await call('GET', '/v1/ai', await phone(q.who, q.app))).state; break;
      case '/allow': out = JSON.stringify(await call('POST', '/v1/ai/allow', await phone(q.who, q.app), {})); break;
      case '/ask': out = JSON.stringify(await ask(q)); break;
      case '/cancel': await call('DELETE', `/v1/ai/questions/${q.id}`, await phone(q.who, q.app)); break;
      case '/restart': await restart(q.life && { life: Number(q.life) }); break;
      case '/hold-answer': held.ms = Number(q.ms); break; case '/held': out = JSON.stringify(held); break;
      case '/down': down = true; for (const c of open) c.destroy(); break; case '/up': down = false; break;
      case '/pc': { const me = await s.signIn(q.who, q.name, STORE, { device: { platform: 'windows', name: q.name, os: 'Windows 11', machine: `machine-of-${q.name}-0000` } }); pcs.set(q.name, me.key); out = me.device ?? 'ok'; break; }
      case '/pc-ready': { const stop = new AbortController(); await fetch(`${base}/v1/ai/work`, { method: 'POST', signal: stop.signal, headers: { 'content-type': 'application/json', authorization: `Bearer ${pcs.get(q.name)}` }, body: JSON.stringify({ v: 1, key: pcKey.key, apps: {} }) }); pcs.set(`${q.name} line`, stop); break; }
      case '/pc-gone': pcs.get(`${q.name} line`).abort(); break;
      case '/pc-picks': out = JSON.stringify(await call('POST', '/v1/ai/answering', pcs.get(q.name), { pc: q.pc })); break;
      case '/asked': out = JSON.stringify({ asked, wrong, cancelled, touched, open: open_ }); break; case '/relay-restart': session = 'two'; break;
      case '/quit': break; default: res.statusCode = 404;
    }
  } catch (e) { res.statusCode = 500; out = String(e.stack); }
  res.end(out); if (u.pathname === '/quit') { door.close(); if (now !== s.server) { now.hangUp(); now.closeAllConnections(); now.close(); } await s.stop(); process.exit(0); }
});
for (const x of [door, control, relay]) await new Promise(r => x.listen(0, '127.0.0.1', r)); const at = x => `http://127.0.0.1:${x.address().port}`;
console.log(JSON.stringify({ server: at(door), control: at(control), relay: at(relay), program: process.execPath }));
