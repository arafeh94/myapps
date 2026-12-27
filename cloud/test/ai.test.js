import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { connect } from 'node:net';
import { after, before, test } from 'node:test';
import { AI } from '../ai.js';
import { codeOf, lockAnswer, lockQuestion, newPcKey, openAnswer, openQuestion, secretFrom } from './ai-box.js';
import { CLIP, CREW, start, STORE } from './people.js';

// One server with the real times, and `quick`, on the same database, where nobody waits long.
let s, quick; const pcKey = newPcKey(), printed = [], real = {};
before(async () => {
  for (const k of ['log', 'info', 'warn', 'error', 'debug']) { real[k] = console[k]; console[k] = (...a) => { printed.push(a.join(' ')); }; }
  s = await start({ limits: { ai: { app: 1000, person: 1000 } } });
  const q = s.make({ ai: { take: 250, silent: 400, life: 1500, keep: 400, wait: 150, remember: 1500, quiet: 700, beat: 50, stall: 300 } }); await new Promise(r => q.listen(0, '127.0.0.1', r)); quick = { server: q, base: `http://127.0.0.1:${q.address().port}` };
});
after(async () => { Object.assign(console, real); quick.server.hangUp(); quick.server.closeAllConnections(); await new Promise(r => quick.server.close(r)); await s.stop(); });

const id = () => randomBytes(16).toString('hex'), sleep = ms => new Promise(r => setTimeout(r, ms)), T = 1700000000000;
async function call(at, method, path, key, body, signal) {
  const r = await fetch(at.base + path, { method, signal, headers: { ...(body && { 'content-type': 'application/json' }), authorization: `Bearer ${key}`, 'x-forwarded-for': `10.9.${Math.floor(Math.random() * 250)}.${Math.floor(Math.random() * 250)}` }, body: body && JSON.stringify(body) });
  return { status: r.status, ...(await r.json()) };
}
const phone = async (who, app = CLIP, name = 'phone') => { const store = (await s.signIn(who, name)).key; return { store, key: (await s.call('POST', '/v1/apps', { app }, store)).key }; };
/** A PC that is signed in, and what it can do. */
async function pc(who, name = 'pc', at = s) {
  const me = await s.signIn(who, name, STORE, { device: { platform: 'windows', name, os: 'Windows 11', machine: `machine-of-${name}-0000` } }), p = { store: me.key, device: me.device, heard: [], ended: false };
  p.ready = async (apps = { [CLIP]: 'ready' }, key = pcKey.key, ai) => {
    const stop = new AbortController(), r = await fetch(`${at.base}/v1/ai/work`, { method: 'POST', signal: stop.signal, headers: { 'content-type': 'application/json', authorization: `Bearer ${p.store}` }, body: JSON.stringify({ v: 1, key, apps, ai }) });
    if (r.status !== 200) return { status: r.status, ...(await r.json()) };
    p.ended = false; p.stop = () => stop.abort(); const from = p.heard.length;
    (async () => { let t = ''; for await (const x of r.body.pipeThrough(new TextDecoderStream())) { t += x; let i; while ((i = t.indexOf('\n\n')) >= 0) { const m = /^event: (.+)\ndata: (.+)$/.exec(t.slice(0, i)); t = t.slice(i + 2); if (m) p.heard.push([m[1], JSON.parse(m[2])]); } } })().catch(() => {}).finally(() => { p.ended = true; });
    await p.until(() => p.heard.length > from); return { status: 200 };
  };
  p.until = async f => { for (let i = 0; i < 200; i++) { const r = f(); if (r) return r; await sleep(15); } throw new Error(`Never heard it: ${JSON.stringify(p.heard).slice(0, 500)}`); };
  p.question = q => p.until(() => p.heard.find(h => h[0] === 'question' && h[1].id === q))
  p.say = (q, what, body = {}) => call(at, 'POST', `/v1/ai/questions/${q}/${what}`, p.store, body);
  p.apps = (apps, ai) => call(at, 'POST', '/v1/ai/apps', p.store, { apps, ai });
  return p;
}
const ask = (at, key, to, q = id(), box = 'AAAA', signal) => call(at, 'POST', '/v1/ai/questions', key, { id: q, to, box }, signal), get = (at, key, q, signal) => call(at, 'GET', `/v1/ai/questions/${q}`, key, null, signal);
const held = at => at.server.ai.held;

test('a question goes to the PC and its answer comes back, and only the two can read them', async () => {
  const p = await phone('ann'), w = await pc('ann'); assert.equal((await call(s, 'GET', '/v1/ai', p.key)).state, 'off'); await w.ready();
  const now = await call(s, 'GET', '/v1/ai', p.key); assert.deepEqual([now.state, now.pc, now.limits], ['ready', { id: w.device, key: pcKey.key }, { question: 65536, answer: 262144, seconds: 120 }]);
  const where = { id: id(), app: CLIP, pc: now.pc.id }, mine = lockQuestion(now.pc.key, where, '{"v":1,"text":"hello \u0645\u0631\u062d\u0628\u0627"}'), waiting = ask(s, p.key, w.device, where.id, mine.box);
  const [, q] = await w.question(where.id); assert.deepEqual([q.app, q.left > 100000, q.left <= 120000], [CLIP, true, true]);
  const took = await w.say(q.id, 'take'); assert.ok(took.status === 200 && took.left > 100000); assert.equal(held(s).letters, 0); // the PC has it now
  const got = openQuestion(pcKey.secret, { id: q.id, app: q.app, pc: w.device }, q.box); assert.equal(got.text, '{"v":1,"text":"hello \u0645\u0631\u062d\u0628\u0627"}');
  assert.throws(() => openQuestion(pcKey.secret, { id: q.id, app: CREW, pc: w.device }, q.box), /unreadable/); // locked for this app, this question and this PC
  assert.equal((await w.say(q.id, 'answer', { box: lockAnswer(got.k, where, '{"v":1,"text":"hi"}') })).status, 200);
  const a = await waiting; assert.equal(a.state, 'answered'); assert.equal(openAnswer(mine.k, where, a.box), '{"v":1,"text":"hi"}'); assert.throws(() => openAnswer(randomBytes(32), where, a.box), /unreadable/);
  const again = await get(s, p.key, q.id); assert.deepEqual([again.status, again.code], [410, 'given']); assert.equal((await ask(s, p.key, w.device, q.id)).code, 'given'); // never twice, by any way
  assert.deepEqual((await w.say(q.id, 'answer', { box: 'BBBB' })).code, 'given'); assert.equal(held(s).letters, 0); assert.equal(w.heard.filter(h => h[0] === 'question').length, 1); w.stop();
});

test('the examples in docs/ai-vectors.json open', () => {
  const v = JSON.parse(readFileSync(new URL('../../docs/ai-vectors.json', import.meta.url))), q = openQuestion(secretFrom(v.testOnlyPrivateKey.pkcs8), v, v.questionBox);
  assert.deepEqual([q.text, q.k.toString('base64'), openAnswer(q.k, v, v.answerBox), codeOf(v.pcKey)], [v.question, v.k, v.answer, v.code]); assert.match(v.code, /^(\d{4} ){5}\d{4}$/);
});

test('nobody reaches a question of another person, app or device, and only a PC answers', async () => {
  const p = await phone('bea'), crew = (await s.call('POST', '/v1/apps', { app: CREW }, p.store)).key, tablet = await phone('bea', CLIP, 'tablet'), other = await phone('cyd'), w = await pc('bea'), w2 = await pc('bea', 'laptop'), wOther = await pc('cyd');
  await w.ready({ [CLIP]: 'ready', [CREW]: 'ready' }); await w2.ready({}); await wOther.ready(); const q = id(), waiting = ask(s, p.key, w.device, q); await w.question(q);
  for (const k of [crew, tablet.key, other.key]) {
    assert.deepEqual([(await get(s, k, q)).code, (await ask(s, k, w.device, q)).status !== 200], ['gone', true]); assert.equal((await call(s, 'DELETE', `/v1/ai/questions/${q}`, k)).status, 200); // says nothing and does nothing
  }
  for (const x of [w2, wOther]) for (const what of ['take', 'answer']) assert.equal((await x.say(q, what, { box: 'EVIL' })).code, 'gone');
  assert.equal((await ask(s, other.key, w.device)).code, 'off'); // a PC of somebody else
  for (const [k, code] of [[p.key, 'store-only'], [p.store, 'not-a-pc']]) {
    assert.equal((await call(s, 'POST', `/v1/ai/questions/${q}/answer`, k, { box: 'EVIL' })).code, code); assert.equal((await call(s, 'POST', `/v1/ai/questions/${q}/take`, k, {})).code, code);
    assert.equal((await call(s, 'POST', '/v1/ai/work', k, { v: 1, key: pcKey.key, apps: {} })).code, code); assert.equal((await call(s, 'POST', '/v1/ai/apps', k, { apps: {} })).code, code); assert.equal((await call(s, 'POST', '/v1/ai/answering', k, { pc: w2.device })).code, code);
  }
  const onPc = (await s.call('POST', '/v1/apps', { app: CLIP }, w.store)).key; assert.equal((await ask(s, onPc, w.device)).code, 'use-my-apps'); assert.equal((await ask(s, w.store, w.device)).code, 'not-an-app'); assert.equal((await call(s, 'GET', '/v1/ai', onPc)).code, 'use-my-apps');
  assert.equal((await call(s, 'GET', '/v1/ai', 'ma_nothing')).status, 401); const all = await call(s, 'GET', '/v1/ai', p.store); assert.deepEqual([all.pcs.map(x => x.id), all.answering], [[w.device, w2.device], w.device]);
  await w.say(q, 'answer', { box: 'GOOD' }); assert.equal((await waiting).box, 'GOOD'); assert.ok(![...w2.heard, ...wOther.heard].some(h => h[0] === 'question')); for (const x of [w, w2, wOther]) x.stop();
});

test('two PCs: only the one that was picked answers, also after a restart, and never the other in its place', async () => {
  const p = await phone('dee'), a = await pc('dee', 'desk'), b = await pc('dee', 'laptop'), state = async (at = s) => { const r = await call(at, 'GET', '/v1/ai', p.key); return [r.state, r.pc?.id]; };
  const pick = (w, x) => call(s, 'POST', '/v1/ai/answering', w.store, { pc: x }), last = w => w.heard.filter(h => h[0] === 'answering').at(-1)?.[1].pc, choice = async () => (await call(s, 'GET', '/v1/ai', p.store)).answering;
  await b.ready(); await b.until(() => last(b) === null); assert.deepEqual(await state(), ['ready', b.device]); b.stop(); await b.until(() => held(s).lines === 0); // alone, each of them just answers
  await a.ready(); assert.deepEqual([...await state(), await choice()], ['ready', a.device, null]); await b.ready(); await b.until(() => last(a) === a.device && last(b) === a.device); assert.deepEqual([...await state(), await choice()], ['ready', a.device, a.device]); // now it is settled
  assert.equal((await ask(s, p.key, b.device)).code, 'off'); assert.ok(!b.heard.some(h => h[0] === 'question'));
  await a.apps({ [CLIP]: 'needs-allow' }); assert.deepEqual(await state(), ['needs-allow', a.device]); assert.deepEqual([(await ask(s, p.key, a.device)).status, (await ask(s, p.key, a.device)).code], [403, 'needs-allow']); // though b would be ready
  await call(s, 'POST', '/v1/ai/allow', p.key, {}); const [, wants] = await a.until(() => a.heard.find(h => h[0] === 'wants')), phones = (await call(s, 'GET', '/v1/account', a.store)).devices.filter(d => d.platform === 'android'); assert.deepEqual(wants, { app: CLIP, from: phones[0].id }); assert.ok(!b.heard.some(h => h[0] === 'wants')); await a.apps({ [CLIP]: 'limit' }); assert.equal((await ask(s, p.key, a.device)).status, 429); await a.apps({}); assert.equal((await ask(s, p.key, a.device)).code, 'not-declared'); await a.apps({ [CLIP]: 'ready' });
  const q = id(), waiting = ask(s, p.key, a.device, q); await a.question(q); const ears = await s.hear(p.key, '?ai=1'); assert.equal((await pick(a, b.device)).answering, b.device); await b.until(() => last(a) === b.device && last(b) === b.device); assert.deepEqual(await state(), ['ready', b.device]);
  assert.equal((await b.say(q, 'answer', { box: 'EVIL' })).code, 'gone'); await a.say(q, 'answer', { box: 'GOOD' }); assert.equal((await waiting).box, 'GOOD'); // what it has it finishes
  b.stop(); await ears.until(() => ears.heard.at(-1)[1].state === 'off'); assert.deepEqual(await state(), ['off', undefined]); assert.equal((await ask(s, p.key, a.device)).code, 'off'); assert.equal((await a.apps({ [CLIP]: 'ready' })).status, 200); ears.stop();
  const again = s.make({}); await new Promise(r => again.listen(0, '127.0.0.1', r)); const at = { base: `http://127.0.0.1:${again.address().port}` }, a2 = await pc('dee', 'desk', at); await a2.ready(); await a2.until(() => last(a2) === b.device); assert.equal((await state(at))[0], 'off'); again.hangUp(); again.closeAllConnections(); await new Promise(r => again.close(r)); // another server, the same choice
  const other = await pc('dov'), tablet = (await call(s, 'GET', '/v1/account', p.store)).devices.find(d => d.platform === 'android').id; for (const x of [other.device, tablet, id(), 'x', null]) assert.deepEqual([(await pick(a2, x)).status, await choice()], [404, b.device]);
  a.stop(); await a.until(() => held(s).lines === 0); const a3 = await pc('dee', 'desk'); await a3.ready(); await s.call('DELETE', `/v1/devices/${b.device}`, null, p.store); await a3.until(() => last(a3) === null); assert.deepEqual([...await state(), await choice()], ['ready', a3.device, null]); a3.stop(); // the chosen one was signed out
});

test('a database from before gets its new column, once', async () => {
  await s.db.q('ALTER TABLE account_users DROP COLUMN answering_pc'); await s.db.migrate(); await s.db.migrate(); assert.equal((await s.db.q("SELECT COUNT(*) n FROM information_schema.columns WHERE table_schema = DATABASE() AND column_name = 'answering_pc'"))[0].n, 1);
});

test('Allow on the phone is heard on the PC, and states only by listeners that asked for them', async () => {
  const p = await phone('eli'), w = await pc('eli'), old = await s.hear(p.key), ears = await s.hear(p.key, '?ai=1'), states = () => ears.heard.filter(h => h[0] === 'ai').map(h => h[1].state);
  await ears.until(() => states().length === 1); await w.ready({ [CLIP]: 'needs-allow' }); assert.equal((await call(s, 'POST', '/v1/ai/allow', p.key, {})).state, 'needs-allow'); await w.until(() => w.heard.some(h => h[0] === 'wants' && h[1].app === CLIP));
  await w.apps({ [CLIP]: 'ready', [CREW]: 'limit' }); await w.apps({ [CLIP]: 'ready' }); await ears.until(() => states().at(-1) === 'ready'); w.stop(); await ears.until(() => states().at(-1) === 'off'); assert.deepEqual(states(), ['off', 'needs-allow', 'ready', 'off']); // each once
  const store = await s.hear(w.store, '?ai=1'), t = await phone('eli', CLIP, 'tablet'); await s.call('POST', '/v1/sync', { changes: [{ id: 'x', at: T, data: 'd' }] }, t.key); await old.until(() => old.heard.some(h => h[0] === 'changed'));
  assert.deepEqual(old.heard.map(h => h[0]), ['ready', 'changed']); assert.ok(!store.heard.some(h => h[0] === 'ai')); for (let i = 0; i < 2; i++) await call(s, 'POST', '/v1/ai/allow', p.key, {}); assert.equal((await call(s, 'POST', '/v1/ai/allow', p.key, {})).code, 'slow-down'); old.stop(); ears.stop(); store.stop();
});

test('a PC without an AI says so for all apps, and a question may fail with it', async () => {
  const p = await phone('rob'), crew = (await s.call('POST', '/v1/apps', { app: CREW }, p.store)).key, w = await pc('rob'), state = async (k = p.key) => (await call(s, 'GET', '/v1/ai', k)).state;
  await w.ready({ [CLIP]: 'ready' }, pcKey.key, false); const ears = await s.hear(p.key, '?ai=1'), last = () => ears.heard.at(-1)[1].state; await ears.until(() => last() === 'no-ai');
  const now = await call(s, 'GET', '/v1/ai', p.key); assert.deepEqual([now.state, now.pc.id, await state(crew)], ['no-ai', w.device, 'not-declared']); const no = await ask(s, p.key, w.device); assert.deepEqual([no.status, no.code], [409, 'no-ai']); // there, unlike off
  for (const own of ['needs-allow', 'limit']) { await w.apps({ [CLIP]: own }, false); assert.equal(await state(), 'no-ai'); } assert.equal((await call(s, 'POST', '/v1/ai/allow', p.key, {})).state, 'no-ai');
  await w.apps({ [CLIP]: 'needs-allow' }, true); assert.equal(await state(), 'needs-allow'); await w.apps({ [CLIP]: 'ready' }); await ears.until(() => last() === 'ready'); assert.ok(!w.heard.some(h => ['question', 'wants'].includes(h[0]))); // left out: it has one
  const q = id(), waiting = ask(s, p.key, w.device, q); await w.question(q); await w.say(q, 'take'); assert.equal((await w.say(q, 'answer', { failed: 'no-ai' })).status, 200); const r = await waiting; assert.deepEqual([r.state, r.code], ['failed', 'no-ai']);
  for (const bad of ['no', 0, null]) assert.equal((await w.apps({ [CLIP]: 'ready' }, bad)).status, 400); assert.equal((await w.apps({ [CLIP]: 'no-ai' })).status, 400); assert.equal(await state(), 'ready'); w.stop(); await ears.until(() => last() === 'off'); ears.stop();
});

test('an answer in parts goes through the same lock, and the server sees nothing of it', async () => {
  const p = await phone('sue'), w = await pc('sue'); await w.ready(); const where = { id: id(), app: CLIP, pc: w.device }, asked = '{"v":1,"text":"see you","parts":["formal","casual"]}', said = '{"v":1,"parts":{"formal":"Goodbye.","casual":"Bye!"}}';
  const mine = lockQuestion(pcKey.key, where, asked), waiting = ask(s, p.key, w.device, where.id, mine.box), [, q] = await w.question(where.id), got = openQuestion(pcKey.secret, where, q.box); assert.equal(got.text, asked); assert.deepEqual(Object.keys(q).sort(), ['app', 'box', 'id', 'left']);
  await w.say(q.id, 'answer', { box: lockAnswer(got.k, where, said) }); assert.equal(openAnswer(mine.k, where, (await waiting).box), said); w.stop();
});

test('another PC that answers is news, also when the state stays the same', async () => {
  const p = await phone('vic'), a = await pc('vic', 'desk'), b = await pc('vic', 'laptop'); await a.ready(); await b.ready(); const ears = await s.hear(p.key, '?ai=1'), states = () => ears.heard.filter(h => h[0] === 'ai').map(h => h[1]); await ears.until(() => states().length === 1);
  await call(s, 'POST', '/v1/ai/answering', a.store, { pc: b.device }); await ears.until(() => states().length === 2); assert.deepEqual(states(), [{ state: 'ready' }, { state: 'ready' }]); assert.equal((await call(s, 'GET', '/v1/ai', p.key)).pc.id, b.device);
  await call(s, 'POST', '/v1/ai/answering', a.store, { pc: b.device }); await b.apps({ [CLIP]: 'ready' }); await a.apps({ [CLIP]: 'limit' }); await sleep(100); assert.equal(states().length, 2); // nothing new for this phone
  await b.ready({ [CLIP]: 'ready' }, newPcKey().key); await ears.until(() => states().length === 3); ears.stop(); a.stop(); b.stop(); // the same PC with a new key
});

test('who hangs up while sending is not an error of the server', async () => {
  const p = await phone('wes'), was = s.errors.length; for (const path of ['/v1/ai/questions', '/v1/sync', '/v1/sign-in']) { let closed; const c = connect(new URL(s.base).port, '127.0.0.1'), gone = new Promise(r => { closed = r; }); s.server.once('connection', x => x.on('close', closed)); c.on('error', () => {});
    c.write(`POST ${path} HTTP/1.1\r\nhost: x\r\nauthorization: Bearer ${p.key}\r\ncontent-type: application/json\r\ncontent-length: 5000\r\n\r\n{"id":`); await sleep(150); c.resetAndDestroy(); await gone; } await sleep(50); assert.equal(s.errors.length, was);
});

test('no answer in time: it expires, and a late answer goes nowhere', async () => {
  const p = await phone('fia'), w = await pc('fia', 'pc', quick); await w.ready(); const q = id(), first = ask(quick, p.key, w.device, q); await w.question(q); await w.say(q, 'take');
  const alive = setInterval(() => w.say(q, 'take').catch(() => {}), 100); let r = await first; assert.equal(r.state, 'working'); while (r.state === 'working') r = await get(quick, p.key, q); clearInterval(alive); assert.deepEqual([r.state, r.code], ['failed', 'expired']);
  await w.until(() => w.heard.some(h => h[0] === 'cancelled' && h[1].id === q)); const late = await w.say(q, 'answer', { box: 'LATE' }); assert.deepEqual([late.status, late.code], [410, 'expired']); assert.equal((await get(quick, p.key, q)).code, 'expired');
  await sleep(1600); assert.equal((await get(quick, p.key, q)).code, 'gone'); assert.equal((await w.say(q, 'answer', { box: 'LATE' })).code, 'gone'); assert.deepEqual(held(quick).letters, 0); w.stop();
});

test('two answers: the first one counts, and one that nobody fetches is thrown away', async () => {
  const p = await phone('gil'), w = await pc('gil', 'pc', quick); await w.ready(); const q = id(); const first = new AbortController(), gone = ask(quick, p.key, w.device, q, 'AAAA', first.signal).catch(() => 'left'); await w.question(q); first.abort(); assert.equal(await gone, 'left'); await sleep(30);
  assert.equal((await w.say(q, 'answer', { box: 'ONE1' })).status, 200); const two = await w.say(q, 'answer', { box: 'TWO2' }); assert.deepEqual([two.status, two.code], [409, 'answered']); assert.equal((await w.say(q, 'take')).code, 'answered');
  const both = await Promise.all([get(quick, p.key, q), get(quick, p.key, q)]); assert.deepEqual(both.map(r => r.box ?? r.code).sort(), ['ONE1', 'given']); // the phone came back, twice at once
  const q2 = id(), left = ask(quick, p.key, w.device, q2); await w.question(q2); assert.equal((await left).state, 'working'); await w.say(q2, 'answer', { box: 'ONE1' }); assert.equal(held(quick).letters, 4); await sleep(500); assert.equal(held(quick).letters, 0); assert.equal((await get(quick, p.key, q2)).code, 'expired'); w.stop();
});

test('cancel: the PC hears it, the phone too, and a cancel that comes first counts', async () => {
  const p = await phone('hue'), w = await pc('hue'); await w.ready(); const q = id(), waiting = ask(s, p.key, w.device, q); await w.question(q); await w.say(q, 'take'); assert.equal((await call(s, 'DELETE', `/v1/ai/questions/${q}`, p.key)).status, 200);
  assert.deepEqual([(await waiting).code, (await w.say(q, 'answer', { box: 'LATE' })).code], ['cancelled', 'cancelled']); await w.until(() => w.heard.some(h => h[0] === 'cancelled' && h[1].id === q));
  const early = id(); await call(s, 'DELETE', `/v1/ai/questions/${early}`, p.key); assert.equal((await ask(s, p.key, w.device, early)).code, 'cancelled'); assert.ok(!w.heard.some(h => h[1].id === early && h[0] === 'question')); w.stop();
});

test('the same question sent again is one question, and only the newest one waits', async () => {
  const p = await phone('ivy'), w = await pc('ivy'); await w.ready(); const q = id(), one = ask(s, p.key, w.device, q); await w.question(q); const two = ask(s, p.key, w.device, q); assert.equal((await one).state, 'working');
  await w.say(q, 'answer', { failed: 'limit' }); const r = await two; assert.deepEqual([r.state, r.code], ['failed', 'limit']); assert.equal(w.heard.filter(h => h[0] === 'question').length, 1); w.stop();
});

test('a PC that sleeps: with a word, without one, and before it took the question', async () => {
  const p = await phone('jan'), w = await pc('jan', 'pc', quick), end = async q => { let r; do r = await get(quick, p.key, q); while (r.state === 'working'); return r.code; };
  await w.ready(); let q = id(); ask(quick, p.key, w.device, q); await w.question(q); const t = Date.now(); assert.equal(await end(q), 'off'); assert.ok(Date.now() - t < 900); await w.until(() => w.ended); assert.ok(Date.now() - t < 600); assert.equal((await call(quick, 'GET', '/v1/ai', p.key)).state, 'off'); // never took it
  await w.ready(); q = id(); ask(quick, p.key, w.device, q); await w.question(q); await w.say(q, 'take'); assert.equal(await end(q), 'off'); await w.until(() => w.ended); assert.equal((await w.say(q, 'answer', { box: 'LATE' })).code, 'off'); // took it and fell silent
  await w.ready(); q = id(); ask(quick, p.key, w.device, q); await w.question(q); await w.say(q, 'answer', { failed: 'off' }); assert.equal(await end(q), 'off'); assert.ok(!w.ended); // said so
  await w.until(() => w.ended); assert.equal(held(quick).lines, 0); // not a word for too long, also without a question
});

test('a line that breaks: what was not taken comes again, what was taken is answered all the same', async () => {
  const p = await phone('kay'), w = await pc('kay'); await w.ready(); const a = id(), b = id(), first = ask(s, p.key, w.device, a), second = ask(s, p.key, w.device, b); await w.question(a); await w.question(b); await w.say(a, 'take');
  w.stop(); await w.until(() => held(s).lines === 0); assert.equal((await ask(s, p.key, w.device)).code, 'off'); await w.ready(); await w.until(() => w.heard.filter(h => h[1].id === b).length === 2); assert.equal(w.heard.filter(h => h[1].id === a).length, 1);
  await w.say(a, 'answer', { box: 'AAA1' }); await w.say(b, 'answer', { box: 'BBB1' }); assert.deepEqual([(await first).box, (await second).box], ['AAA1', 'BBB1']);
  const old = w.until(() => w.heard.some(h => h[0] === 'replaced')); await w.ready(); await old; assert.equal(held(s).lines, 1); assert.equal((await call(s, 'GET', '/v1/ai', p.key)).state, 'ready'); w.stop();
});

test('signing out ends lines and questions', async () => {
  const p = await phone('lea'), w = await pc('lea'); await w.ready(); const q = id(), waiting = ask(s, p.key, w.device, q); await w.question(q); await s.call('POST', '/v1/sign-out', {}, p.key); assert.equal((await waiting).code, 'cancelled'); assert.equal((await get(s, p.key, q)).code, 'signed-out');
  const again = (await s.call('POST', '/v1/apps', { app: CLIP }, p.store)).key, q2 = id(), next = ask(s, again, w.device, q2); await w.question(q2); await s.call('POST', '/v1/sign-out', {}, w.store); assert.equal((await next).code, 'off'); await w.until(() => w.ended); assert.equal(w.heard.at(-1)[0], 'signed-out');
  assert.equal((await w.say(q2, 'answer', { box: 'LATE' })).status, 401); assert.equal((await w.ready()).status, 401);
});

test('a restart: everything is forgotten, both sides hear it, and the same question may be sent again', async () => {
  const p = await phone('max'), one = s.make({}); await new Promise(r => one.listen(0, '127.0.0.1', r)); const at = { server: one, base: `http://127.0.0.1:${one.address().port}` }, w = await pc('max', 'pc', at); await w.ready();
  const q = id(), waiting = ask(at, p.key, w.device, q); await w.question(q); const closed = new Promise(r => one.close(r)); one.hangUp(); assert.equal((await waiting).state, 'working'); await w.until(() => w.ended); one.closeAllConnections(); await closed;
  const w2 = await pc('max', 'pc'); assert.equal((await get(s, p.key, q)).code, 'gone'); assert.equal((await w2.say(q, 'answer', { box: 'LATE' })).code, 'gone'); await w2.ready(); const next = ask(s, p.key, w2.device, q); await w2.question(q); await w2.say(q, 'answer', { box: 'GOOD' }); assert.equal((await next).box, 'GOOD'); w2.stop();
});

test('limits: size, how many at once, how often, and everybody together', async () => {
  const p = await phone('ned'), w = await pc('ned'); await w.ready(); const biggest = lockQuestion(pcKey.key, { id: id(), app: CLIP, pc: w.device }, 'x'.repeat(AI.question)).box, q = id(), waiting = ask(s, p.key, w.device, q, biggest); await w.question(q);
  const more = await ask(s, p.key, w.device, id(), `${biggest}AAAA`); assert.deepEqual([more.status, more.code], [413, 'question-too-big']); assert.equal((await ask(s, p.key, w.device, id(), 'A'.repeat(200000))).status, 413);
  const answer = lockAnswer(randomBytes(32), { id: q, app: CLIP, pc: w.device }, 'x'.repeat(AI.answer)); assert.equal((await w.say(q, 'answer', { box: `${answer}AAAA` })).code, 'answer-too-big'); assert.equal((await w.say(q, 'answer', { box: answer })).status, 200); assert.equal((await waiting).box, answer);
  const open = [1, 2, 3, 4].map(() => id()), all = open.map(x => ask(s, p.key, w.device, x)); for (const x of open) await w.question(x); assert.equal((await ask(s, p.key, w.device)).code, 'too-many'); for (const x of open) await w.say(x, 'answer', { failed: 'failed' }); assert.ok((await Promise.all(all)).every(r => r.code === 'failed'));
  const tight = s.make({ ai: { app: 3, all: 1, room: 100 } }); await new Promise(r => tight.listen(0, '127.0.0.1', r)); const at = { base: `http://127.0.0.1:${tight.address().port}` }, t = await pc('ned', 'pc', at), o = await phone('oda'), to = await pc('oda', 'pc', at); await t.ready(); await to.ready();
  const mine = id(), wait = ask(at, p.key, t.device, mine); await t.question(mine); assert.deepEqual([(await ask(at, o.key, to.device)).status, (await t.say(mine, 'answer', { box: 'A'.repeat(104) })).code], [503, 'busy']); await t.say(mine, 'answer', { box: 'GOOD' }); assert.equal((await wait).box, 'GOOD');
  assert.equal((await ask(at, p.key, t.device, id(), 'A'.repeat(104))).code, 'busy'); await ask(at, p.key, 'nobody'); assert.equal((await ask(at, p.key, t.device)).code, 'slow-down'); tight.hangUp(); tight.closeAllConnections(); await new Promise(r => tight.close(r)); w.stop();
});

test('who stops reading is cut off', async () => {
  const p = await phone('tia'), one = s.make({ ai: { stall: 400, wait: 50, share: 2e6 } }); await new Promise(r => one.listen(0, '127.0.0.1', r)); const at = { server: one, base: `http://127.0.0.1:${one.address().port}` }, w = await pc('tia', 'pc', at); await w.ready();
  const all = [1, 2, 3, 4].map(() => id()); for (const q of all) { await ask(at, p.key, w.device, q); await w.say(q, 'answer', { box: 'A'.repeat(349612) }); } assert.equal(held(at).letters, 4 * 349612);
  // It asks for all four and reads none: more than the system between them takes in.
  const c = connect(new URL(at.base).port, '127.0.0.1'); c.on('error', () => {}); c.pause(); let ended = false; one.on('connection', x => x.on('close', () => { ended = true; })); c.write(all.map(q => `GET /v1/ai/questions/${q} HTTP/1.1\r\nhost: x\r\nauthorization: Bearer ${p.key}\r\n\r\n`).join('')); await sleep(200); assert.ok(held(at).letters > 0, 'the system took it all in');
  await w.until(() => ended); assert.ok(held(at).letters > 0); c.destroy(); assert.ok((await Promise.all(all.map(q => get(at, p.key, q)))).some(r => r.state === 'answered')); assert.equal(held(at).letters, 0); one.hangUp(); one.closeAllConnections(); await new Promise(r => one.close(r)); // what did not leave can still be fetched
});

test('a PC that hears nothing loses its line at once, with the questions on their way to it', async () => {
  const p = await phone('sam'), at = await another({ ai: { take: 300, wait: 50 } }), w = await pc('sam', 'pc', at), apps = JSON.stringify({ v: 1, key: pcKey.key, apps: { [CLIP]: 'ready' } }); let line; at.server.once('connection', x => { line = x; });
  const c = start1(at, w.store, '/v1/ai/work', apps.length, apps); while (!c.got.includes('ready')) await sleep(20); c.pause(); // it sleeps
  await Promise.all([1, 2, 3, 4].map(() => ask(at, p.key, w.device, id(), 'A'.repeat(80000)))); for (let i = 0; i < 50 && !line.destroyed; i++) await sleep(20); assert.ok(line.destroyed, 'its line is still there'); c.destroy(); await at.stop();
});

/** Another server on the same database, and how to stop it. */
async function another(limits) { const one = s.make(limits); await new Promise(r => one.listen(0, '127.0.0.1', r)); return { server: one, base: `http://127.0.0.1:${one.address().port}`, async stop() { one.hangUp(); one.closeAllConnections(); await new Promise(r => one.close(r)); } }; }
/** Sends only the start of something, and hears what comes back. */
function start1(at, key, path, length, text = '{') {
  const c = connect(new URL(at.base).port, '127.0.0.1'); c.got = ''; c.on('data', d => { c.got += d; }); c.on('error', () => {});
  c.write(`POST ${path} HTTP/1.1\r\nhost: x\r\nauthorization: Bearer ${key}\r\ncontent-type: application/json\r\ncontent-length: ${length}\r\n\r\n${text}`); return c;
}

test('answers that nobody fetches count for their person, and one that must wait for room keeps its question alive', async () => {
  const p = await phone('uma'), at = await another({ ai: { room: 350000, silent: 500, wait: 50, queue: 100 } }), w = await pc('uma', 'pc', at); await w.ready();
  const mine = [1, 2, 3, 4].map(() => id()); for (const q of mine) { await ask(at, p.key, w.device, q); await w.say(q, 'answer', { box: 'AAAA' }); } assert.equal((await ask(at, p.key, w.device)).code, 'too-many'); for (const q of mine) await get(at, p.key, q);
  const big = id(), q = id(); await ask(at, p.key, w.device, big); await w.say(big, 'answer', { box: 'A'.repeat(300000) }); await ask(at, p.key, w.device, q); await w.say(q, 'take');
  for (let i = 0; i < 5; i++) { await sleep(200); const r = await w.say(q, 'answer', { box: 'B'.repeat(80000) }); assert.deepEqual([r.status, r.code], [503, 'busy']); } // a second, twice as long as it may be silent
  assert.equal((await get(at, p.key, big)).box.length, 300000); assert.equal((await w.say(q, 'answer', { box: 'B'.repeat(80000) })).status, 200); assert.equal((await get(at, p.key, q)).box.length, 80000); await at.stop();
});

test('an answer for which there is no room yet waits for it', async () => {
  const p = await phone('kai'), at = await another({ ai: { room: 350000, wait: 50, queue: 5000 } }), w = await pc('kai', 'pc', at); await w.ready(); const a = id(), b = id(); await ask(at, p.key, w.device, a); await ask(at, p.key, w.device, b); await w.say(a, 'answer', { box: 'A'.repeat(300000) });
  let said = null; w.say(b, 'answer', { box: 'B'.repeat(80000) }).then(r => { said = r; }); await sleep(700); assert.equal(said, null); await get(at, p.key, a); await w.until(() => said); assert.equal(said.status, 200); assert.equal((await get(at, p.key, b)).box.length, 80000); await at.stop();
});

test('a few people who fill all the room keep nobody out', async () => {
  const at = await another({ ai: { wait: 50, queue: 1 } }), box = 'A'.repeat(349612), people = []; for (let n = 0; n < 9; n++) { const p = await phone(`hog${n}`), w = await pc(`hog${n}`, 'pc', at); await w.ready(); people.push([p, w]); }
  let kept = 0; const first = []; for (const [p, w] of people) for (let i = 0; i < 4; i++) { const q = id(); await ask(at, p.key, w.device, q); const r = await w.say(q, 'answer', { box }); if (r.status === 200) { kept++; first.push([p, q]); } else assert.equal(r.code, 'busy'); }
  assert.equal(kept, 18, 'two of the biggest for each'); // 18 * 350 KB is not full yet: 6 more people with one each
  const more = []; for (let n = 0; n < 6; n++) { const p = await phone(`one${n}`), w = await pc(`one${n}`, 'pc', at); await w.ready(); const q = id(); await ask(at, p.key, w.device, q); assert.equal((await w.say(q, 'answer', { box })).status, 200); more.push([p, q]); }
  const p = await phone('good'), w = await pc('good', 'pc', at); await w.ready(); const q = id(), sent = await ask(at, p.key, w.device, q, 'A'.repeat(80000)); assert.equal(sent.state, 'working'); await w.say(q, 'take'); assert.equal((await w.say(q, 'answer', { box })).status, 200);
  assert.equal((await get(at, p.key, q)).box.length, box.length); for (const [o, x] of more) assert.equal((await get(at, o.key, x)).state, 'answered'); // only those with more gave way
  const lost = []; for (const [o, x] of first) { const r = await get(at, o.key, x); if (r.state === 'failed') lost.push(r.code); } assert.ok(lost.length >= 1 && lost.length <= 2 && lost.every(c => c === 'expired')); assert.equal(held(at).letters, 18 * 4); await at.stop();
});

test('uploads that hardly move keep nobody out: neither the AI nor sync', async () => {
  const at = await another({ slow: 500, send: 1500, wait: 3000, ai: { wait: 50 } }), bad = await phone('sly'), bp = await pc('sly', 'pc', at), good = await phone('ann'), gp = await pc('ann', 'pc', at); await bp.ready(); await gp.ready(); const all = [], big = 'A'.repeat(80000);
  for (let i = 0; i < 60; i++) all.push(start1(at, bad.key, '/v1/ai/questions', 92000)); await sleep(300);
  let t = Date.now(); assert.equal((await ask(at, good.key, gp.device, id(), big)).state, 'working'); assert.ok(Date.now() - t < 1000, 'the other person had to wait');
  await sleep(1600); assert.ok(all.some(c => /^HTTP\/1.1 503[^]*busy/.test(c.got)), 'too slow, and nobody said so'); for (const c of all) c.destroy();
  // Sync the same way, from two accounts: it takes all of the room, and gives way when somebody waits.
  const crew = await phone('sly', CREW), two = await phone('sly2', CREW), sly = [...Array(30)].map((_, i) => start1(at, i % 2 ? crew.key : two.key, '/v1/sync', 24e6)); await sleep(300);
  t = Date.now(); const r = await call(at, 'POST', '/v1/sync', good.key, { changes: [{ id: 'a', at: T, data: 'x'.repeat(70000) }] }); assert.equal(r.status, 200); assert.ok(Date.now() - t < 2500); for (const c of sly) c.destroy(); await at.stop();
});

test('an upload that is slow, but in nobody\'s way, is taken', async () => {
  const at = await another({ slow: 100 }), p = await phone('lea', CREW), body = JSON.stringify({ changes: [{ id: 'a', at: T, data: 'x'.repeat(100000) }] }), c = start1(at, p.key, '/v1/sync', body.length, body.slice(0, 50000)); await sleep(1200); c.write(body.slice(50000));
  for (let i = 0; i < 100 && !c.got; i++) await sleep(20); assert.match(c.got, /^HTTP\/1.1 200/); c.destroy(); await at.stop();
});

test('a phone that was signed out while it was sending gets no answer', async () => {
  const p = await phone('rae'), w = await pc('rae'); await w.ready(); const q = id(), body = JSON.stringify({ id: q, to: w.device, box: 'AAAA' }), c = start1(s, p.key, '/v1/ai/questions', body.length, body.slice(0, 5)); await sleep(200);
  const at = (await call(s, 'GET', '/v1/account', w.store)).devices.find(d => d.platform === 'android').id; assert.equal((await call(s, 'DELETE', `/v1/devices/${at}`, w.store)).status, 200); c.write(body.slice(5));
  for (let i = 0; i < 100 && !c.got; i++) await sleep(20); assert.match(c.got, /^HTTP\/1.1 401[^]*signed-out/); assert.equal((await w.say(q, 'take')).code, 'gone'); c.destroy(); w.stop();
});

test('an id that somebody else used says nothing about them', async () => {
  const a = await phone('noa'), b = await phone('ben'), wa = await pc('noa'), wb = await pc('ben'); await wa.ready({ [CLIP]: 'ready', [CREW]: 'ready' }); await wb.ready(); const q = id(), one = ask(s, a.key, wa.device, q); await wa.question(q);
  const two = ask(s, b.key, wb.device, q, 'BBBB'); await wb.question(q); await wb.say(q, 'answer', { box: 'CCCC' }); assert.equal((await two).box, 'CCCC'); await call(s, 'DELETE', `/v1/ai/questions/${q}`, b.key);
  await wa.say(q, 'answer', { box: 'DDDD' }); assert.equal((await one).box, 'DDDD'); assert.equal((await ask(s, (await phone('noa', CREW)).key, wa.device, q)).code, 'id-used'); wa.stop(); wb.stop(); // only another app or phone of the same person hears that
});

test('what makes no sense is refused', async () => {
  const p = await phone('pia'), w = await pc('pia'); for (const [key, apps] of [['AAAA', {}], [null, {}], [Buffer.alloc(384).toString('base64'), {}], [pcKey.key, null], [pcKey.key, { [CLIP]: 'yes' }], [pcKey.key, { '../x': 'ready' }]]) assert.equal((await w.ready(apps, key)).status, 400);
  await w.ready(); for (const b of [{}, { id: 'x', to: w.device, box: 'AAAA' }, { id: id(), to: w.device }, { id: id(), to: w.device, box: 'a b!' }, { id: id(), to: w.device, box: 5 }]) assert.equal((await call(s, 'POST', '/v1/ai/questions', p.key, b)).status, 400);
  for (const path of ['', '/x', `/questions/${id()}/x`, `/questions/${id()}/take/more`, '/questions/x/take']) assert.equal((await call(s, 'POST', `/v1/ai${path}`, w.store, {})).status, 404, path); assert.equal((await call(s, 'GET', '/v1/account/a/b', p.key)).status, 404);
  const q = id(), waiting = ask(s, p.key, w.device, q); await w.question(q); for (const b of [{}, { box: 'a b!' }, { failed: 'whatever I like' }]) assert.equal((await w.say(q, 'answer', b)).status, 400); await w.say(q, 'answer', { box: 'GOOD' }); assert.equal((await waiting).box, 'GOOD'); w.stop();
});

test('nothing of it is in the database or the log, also when something breaks', async () => {
  const tables = ['account_users', 'account_devices', 'account_keys', 'sync_spaces', 'sync_items'], rows = async () => JSON.stringify(await Promise.all(tables.map(t => s.db.q(`SELECT * FROM ${t} ORDER BY 1, 2, 3`))));
  const p = await phone('quy'), w = await pc('quy'); await w.ready(); const was = await rows(), asked = 'c2VjcmV0LXF1ZXN0aW9u', said = 'c2VjcmV0LWFuc3dlcjEy', q = id(), before = s.errors.length, waiting = ask(s, p.key, w.device, q, asked); await w.question(q); await w.say(q, 'take'); await w.say(q, 'answer', { box: said }); assert.equal((await waiting).box, said); assert.equal(await rows(), was);
  assert.equal(s.errors.length, before); const real = s.db.q; s.db.q = async () => { throw Object.assign(new Error(`broke on ${asked}`), { code: 'ER_X', sql: asked }); };
  try { const r = await ask(s, p.key, w.device, id(), asked); assert.deepEqual([r.status, JSON.stringify(r).includes(asked)], [500, false]); } finally { s.db.q = real; }
  const [e, ...rest] = s.errors.splice(before); assert.equal(rest.length, 0); assert.match(e.stack, /ER_X\n\s+at /); const { inspect } = await import('node:util'); assert.ok(!inspect(e, { depth: 9 }).includes(asked)); assert.deepEqual(printed, []); w.stop();
});

test('nothing went wrong quietly', async () => { await sleep(100); assert.deepEqual(s.errors, []); assert.equal(held(s).letters, 0); assert.equal(held(s).lines, 0); });
