import assert from 'node:assert/strict';
import { createHash, generateKeyPairSync, randomBytes } from 'node:crypto';
import { connect } from 'node:net';
import { after, before, test } from 'node:test';
import { openVault } from '../vault.js';
import { openGate } from '../app.js';
import { APPS, CLIP, CREW, FALL, start, STORE } from './people.js';

let s; before(async () => { s = await start({ apps: APPS.map(a => a === CREW ? { package: CREW, megabytes: 0.03 } : a), limits: { app: 20000, item: 5000, people: 40, batch: 10, page: 6000 } }); }); after(() => s.stop());
const app = async (key, pkg = CLIP) => (await s.call('POST', '/v1/apps', { app: pkg }, key)).key;
const push = (key, changes, epoch) => s.call('POST', '/v1/sync', { changes, epoch }, key);
const pull = (key, after = 0, epoch = '') => s.call('GET', `/v1/sync?after=${after}${epoch && `&epoch=${epoch}`}`, null, key);
const T = 1700000000000;

test('signing in: only real answers from Google, each used once', async () => {
  const me = await s.signIn('ann', 'phone'); assert.equal(me.status, 200); assert.deepEqual([me.name, me.email], ['ann Lee', 'ann@example.com']);
  const nonce = async () => (await s.call('POST', '/v1/nonce')).nonce, other = generateKeyPairSync('rsa', { modulusLength: 2048 }).privateKey;
  const bad = async (more, status = 401) => assert.equal((await s.signIn('ann', 'phone', STORE, more)).status, status);
  let n = await nonce(); await bad({ nonce: n, idToken: s.google.token('ann', { nonce: n }, other) });
  n = await nonce(); await bad({ nonce: n, idToken: s.google.token('ann', { nonce: n, aud: 'someone-else' }) });
  n = await nonce(); await bad({ nonce: n, idToken: s.google.token('ann', { nonce: n, iss: 'https://evil.example' }) });
  n = await nonce(); await bad({ nonce: n, idToken: s.google.token('ann', { nonce: n, exp: 1000 }) });
  n = await nonce(); await bad({ nonce: n, idToken: s.google.token('ann', { nonce: 'other' }) });
  n = await nonce(); await bad({ nonce: n, idToken: s.google.token('ann', { nonce: n }, undefined, { alg: 'none', kid: 'k1' }) });
  await bad({ nonce: 'made-up', idToken: s.google.token('ann', { nonce: 'made-up' }) });
  n = await nonce(); const t = { nonce: n, idToken: s.google.token('ann', { nonce: n }) }; await bad(t, 200); await bad(t);
  await bad({ idToken: 'nonsense' }); await bad({ app: 'com.unknown.app' }, 404);
});

test('signing in on Windows: the code only works with its own secret and address', async () => {
  const verifier = randomBytes(32).toString('base64url'), challenge = createHash('sha256').update(verifier).digest('base64url'), redirectUri = 'http://127.0.0.1:50123/';
  const go = (code, v = verifier, r = redirectUri) => s.call('POST', '/v1/sign-in', { app: STORE, device: { platform: 'windows', name: 'PC', os: 'Windows 11', machine: 'machine-of-the-pc' }, code, verifier: v, redirectUri: r });
  const code = s.google.code('bob', challenge, redirectUri), me = await go(code); assert.equal(me.status, 200); assert.equal(me.email, 'bob@example.com');
  assert.equal((await go(code)).status, 401); assert.equal((await go(s.google.code('bob', challenge, redirectUri), 'x'.repeat(43))).status, 401);
  assert.equal((await go(s.google.code('bob', challenge, redirectUri), verifier, 'https://evil.example/')).status, 400);
});

test('two devices: one saves, the other hears it and gets only what is new', async () => {
  const a = await app((await s.signIn('cat', 'pc')).key), b = await app((await s.signIn('cat', 'phone')).key), ears = await s.hear(b), own = await s.hear(a);
  const one = await push(a, [{ id: 'x', at: T, data: 'hello \u0645\u0631\u062d\u0628\u0627' }, { id: 'y', at: T, data: 'two' }]); assert.deepEqual([one.status, one.last], [200, 2]);
  await ears.until(() => ears.heard.some(h => h[0] === 'changed' && h[1].last === 2)); assert.ok(!own.heard.some(h => h[0] === 'changed'));
  const got = await pull(b); assert.deepEqual(got.changes, [{ id: 'x', at: T, mine: false, data: 'hello \u0645\u0631\u062d\u0628\u0627' }, { id: 'y', at: T, mine: false, data: 'two' }]);
  await push(a, [{ id: 'x', at: T + 5, data: null }]); const next = await pull(b, got.last, got.epoch); assert.deepEqual(next.changes, [{ id: 'x', at: T + 5, mine: false, data: null }]);
  assert.deepEqual((await pull(b, next.last, got.epoch)).changes, []); ears.stop(); own.stop();
});

test('many new people signing in at the same moment all get in, and one person on many devices is still one', async () => {
  const were = (await s.db.q('SELECT id FROM account_users')).map(u => u.id); for (let round = 0; round < 5; round++) { const r = await Promise.all([...Array(8)].map((_, i) => s.signIn(`new${round}x${i}`, 'pc'))); assert.deepEqual(r.map(x => x.status), Array(8).fill(200)); await s.db.q('DELETE FROM account_users WHERE id NOT IN (?)', [were]); }
  const r = await Promise.all([1, 2, 3, 4].map(i => s.signIn('new-one', `pc${i}`))); assert.deepEqual(r.map(x => x.status), [200, 200, 200, 200]); assert.equal((await s.call('GET', '/v1/account', null, r[0].key)).devices.length, 4); await s.db.q('DELETE FROM account_users WHERE id NOT IN (?)', [were]);
});

test('the newer change wins, and sending the same thing twice changes nothing', async () => {
  const a = await app((await s.signIn('dan', 'pc')).key), b = await app((await s.signIn('dan', 'phone')).key);
  await push(a, [{ id: 'n', at: T + 10, data: 'new' }]); const again = await push(a, [{ id: 'n', at: T + 10, data: 'new' }]); assert.deepEqual([again.last, again.results[0].kept], [1, false]);
  assert.equal((await push(b, [{ id: 'n', at: T, data: 'old' }])).results[0].kept, true); assert.equal((await pull(b)).changes[0].data, 'new');
  await push(b, [{ id: 'n', at: T + 20, data: null }]); assert.equal((await push(a, [{ id: 'n', at: T + 15, data: 'back?' }])).results[0].kept, true); assert.equal((await pull(a)).changes[0].data, null);
  await push(a, [{ id: 'far', at: Date.now() + 1e9, data: 'fast clock' }]); assert.ok((await pull(a)).changes.find(c => c.id === 'far').at < Date.now() + 61000);
});

test('many devices saving at the same moment lose nothing', async () => {
  const keys = []; for (const d of ['1', '2', '3', '4']) keys.push(await app((await s.signIn('eve', d)).key));
  const all = await Promise.all(keys.flatMap((k, i) => [0, 1, 2, 3].map(j => push(k, [{ id: `${i}-${j}`, at: T, data: 'v' }, { id: 'shared', at: T + i * 10 + j, data: `${i}${j}` }])))); assert.ok(all.every(r => r.status === 200));
  let after = 0, got = new Map(), r; do { r = await pull(keys[0], after); for (const c of r.changes) got.set(c.id, c.data); after = r.last; } while (r.more);
  assert.equal(got.size, 17); assert.equal(got.get('shared'), '33');
});

test('nobody reaches what is not theirs', async () => {
  const store = (await s.signIn('fay', 'pc')).key, clip = await app(store), fall = await app(store, FALL), other = await app((await s.signIn('gus', 'pc')).key);
  await push(clip, [{ id: 'secret', at: T, data: 'mine' }]); for (const k of [fall, other]) assert.deepEqual((await pull(k)).changes, []);
  assert.deepEqual(Object.keys(await s.call('GET', '/v1/account', null, clip)).sort(), ['email', 'name', 'status']);
  for (const [m, p, b] of [['POST', '/v1/sign-out-all', {}], ['POST', '/v1/apps', { app: FALL }], ['DELETE', `/v1/apps/${CLIP}`], ['DELETE', '/v1/devices/x'], ['POST', '/v1/delete-account', {}]]) assert.equal((await s.call(m, p, b, clip)).status, 403, p);
  const mine = (await s.call('GET', '/v1/account', null, store)).devices[0].id; assert.equal((await s.call('DELETE', `/v1/devices/${mine}`, null, (await s.signIn('gus', 'pc')).key)).status, 404);
  for (const k of [null, 'ma_short', `ma_${'A'.repeat(43)}`]) assert.equal((await s.call('GET', '/v1/account', null, k)).status, 401);
});

test('devices: the others hear about a new one, and can sign it out', async () => {
  const pc = (await s.signIn('hal', 'pc')).key, ears = await s.hear(pc), phone = (await s.signIn('hal', 'phone')).key, clip = await app(phone), away = await s.hear(clip);
  await ears.until(() => ears.heard.some(h => h[0] === 'device-added' && h[1].name === 'phone'));
  await s.signIn('hal', 'phone'); assert.equal(ears.heard.filter(h => h[0] === 'device-added').length, 1); // the same phone again
  const list = (await s.call('GET', '/v1/account', null, pc)).devices; assert.equal(list.length, 2); assert.equal((await s.call('DELETE', `/v1/devices/${list.find(d => !d.thisOne).id}`, null, pc)).status, 200);
  await away.until(() => away.ended); assert.equal(away.heard.at(-1)[0], 'signed-out'); assert.equal((await pull(clip)).code, 'signed-out'); assert.equal((await s.call('GET', '/v1/account', null, pc)).status, 200);
  assert.equal((await s.call('POST', '/v1/sign-out-all', {}, pc)).status, 200); assert.equal((await s.call('GET', '/v1/account', null, pc)).status, 401); ears.stop();
});

test('an app signed in by itself leaves no device behind when it signs out', async () => {
  const clip = (await s.signIn('ida', 'pc', CLIP)).key; assert.equal((await s.call('POST', '/v1/sign-out', {}, clip)).status, 200);
  assert.equal((await s.call('GET', '/v1/account', null, (await s.signIn('ida', 'phone')).key)).devices.length, 1);
});

test('removing an app takes its data and starts it again; deleting the account takes everything', async () => {
  const store = (await s.signIn('jon', 'pc')).key; let clip = await app(store); const first = await push(clip, [{ id: 'a', at: T, data: 'x'.repeat(1000) }]);
  let me = await s.call('GET', '/v1/account', null, store); assert.deepEqual([me.used, me.apps], [1200, [{ package: CLIP, used: 1200, limit: 20000 }]]);
  await s.call('DELETE', `/v1/apps/${CLIP}`, null, store); assert.equal((await pull(clip)).status, 401); me = await s.call('GET', '/v1/account', null, store); assert.deepEqual([me.used, me.apps], [0, []]);
  clip = await app(store); assert.equal((await pull(clip, first.last, first.epoch)).reset, true); await push(clip, [{ id: 'b', at: T, data: 'y' }]); assert.equal((await push(clip, [{ id: 'c', at: T, data: 'y' }], first.epoch)).reset, true);
  const del = async who => { const { nonce } = await s.call('POST', '/v1/nonce'); return (await s.call('POST', '/v1/delete-account', { nonce, idToken: s.google.token(who, { nonce }) }, store)).status; };
  assert.equal((await s.call('POST', '/v1/delete-account', {}, store)).status, 400); assert.equal(await del('ann'), 403); assert.equal(await del('jon'), 200);
  assert.equal((await pull(clip)).status, 401); assert.equal((await s.db.q('SELECT COUNT(*) n FROM sync_items i LEFT JOIN account_users u ON u.id = i.user_id WHERE u.id IS NULL'))[0].n, 0);
});

test('limits: size of an item, of a person, how many at once, and pages', async () => {
  const k = await app((await s.signIn('kim', 'pc')).key), big = n => ({ id: `i${n}`, at: T, data: 'z'.repeat(4000) });
  assert.equal((await push(k, [{ id: 'a', at: T, data: 'z'.repeat(5001) }])).code, 'item-too-big'); assert.equal((await push(k, Array.from({ length: 11 }, (_, i) => ({ id: `${i}`, at: T, data: '' })))).status, 400);
  assert.equal((await push(k, [big(1), big(2), big(3), big(4)])).status, 200); assert.equal((await push(k, [big(5)])).code, 'full'); assert.equal((await push(k, [{ id: 'i1', at: T + 1, data: null }])).status, 200); assert.equal((await push(k, [{ ...big(5), at: T }])).status, 200);
  let after = 0, n = 0, pages = 0, r; do { r = await pull(k, after); n += r.changes.length; after = r.last; pages++; } while (r.more); assert.equal(n, 5); assert.ok(pages >= 4);
  for (const c of [{ id: '../x', at: T, data: '' }, { id: 'a', at: 1.5, data: '' }, { id: 'a', at: T, data: 5 }, null]) assert.equal((await push(k, [c])).status, 400);
  assert.equal((await s.call('POST', '/v1/sign-in', { app: CLIP, more: 'x'.repeat(70000) })).code, 'too-much'); // only sync may send a lot
  const codes = []; for (let i = 0; i < 35; i++) codes.push((await s.call('POST', '/v1/nonce', undefined, undefined, '9.9.9.9')).status); assert.ok(codes.includes(429) && codes[0] === 200);
});

test('each app has its own space, and everyone is told the limits', async () => {
  const store = (await s.signIn('pat', 'pc')).key, clip = await app(store), crew = await app(store, CREW), big = n => ({ id: `i${n}`, at: T, data: 'z'.repeat(4000) });
  assert.deepEqual((await pull(clip)).limits, { item: 5000 }); // before anything was saved
  assert.equal((await push(clip, [1, 2, 3, 4].map(big))).status, 200); const full = await push(clip, [big(5)]); assert.deepEqual([full.status, full.code], [413, 'full']);
  const other = await push(crew, [1, 2, 3, 4, 5, 6, 7].map(big)); assert.deepEqual([other.status, other.limits], [200, { item: 5000 }]); assert.equal((await push(crew, [big(8)])).code, 'full'); // its neighbour is full, this one has more room
  const me = await s.call('GET', '/v1/account', null, store); assert.deepEqual([me.used, me.limit], [16800 + 29400, 20000 + 31457.28]); assert.deepEqual(me.apps, [{ package: CLIP, used: 16800, limit: 20000 }, { package: CREW, used: 29400, limit: 31457.28 }]);
  assert.equal((await push(clip, [{ id: 'i1', at: T + 1, data: null }, big(5)])).status, 200); assert.equal((await s.call('GET', '/v1/account', null, (await s.signIn('quy', 'pc')).key)).limit, 20000);
  // How the SDK learns the limit before it sends anything: a number that is never reached costs the server nothing.
  const ask = await pull(crew, Number.MAX_SAFE_INTEGER); assert.deepEqual([ask.reset, ask.changes, ask.limits], [true, [], { item: 5000 }]);
});

test('big questions wait for each other, small ones do not, and nobody waits for ever', async () => {
  const enter = openGate(1e6, 60), a = await enter(6e5), done = []; const b = enter(6e5).then(f => { done.push('b'); return f; }), c = enter(3e5).then(f => { done.push('c'); return f; });
  (await enter(1000))(); await new Promise(r => setTimeout(r, 10)); assert.deepEqual(done, []); a(); a(); (await b)(); (await c)(); assert.deepEqual(done, ['b', 'c']);
  const all = await enter(5e9); await assert.rejects(enter(1e5), e => e.status === 503 && e.code === 'busy'); all(); (await enter(1e6))(); // more than there is room for goes alone
});

test('what a device was still sending when it was signed out is not saved', async () => {
  const pc = await s.signIn('meg', 'pc'), phone = await s.signIn('meg', 'phone'), k = await app(phone.key), other = await app(pc.key), saved = async () => (await pull(other)).changes.map(c => c.id); await push(k, [{ id: 'before', at: T, data: 'x' }]);
  const send = async (id, meanwhile) => {
    const body = JSON.stringify({ changes: [{ id, at: T, data: 'y' }] }), c = connect(new URL(s.base).port, '127.0.0.1'); let got = ''; c.on('data', d => { got += d; }); c.on('error', () => {});
    c.write(`POST /v1/sync HTTP/1.1\r\nhost: x\r\nauthorization: Bearer ${k}\r\ncontent-type: application/json\r\ncontent-length: ${body.length}\r\n\r\n${body.slice(0, 9)}`); await new Promise(r => setTimeout(r, 200)); await meanwhile(); c.write(body.slice(9));
    for (let i = 0; i < 100 && !got; i++) await new Promise(r => setTimeout(r, 20)); c.destroy(); return got;
  };
  assert.match(await send('still-in', () => {}), /^HTTP\/1.1 200/); assert.match(await send('too-late', () => s.call('DELETE', `/v1/devices/${phone.device}`, null, pc.key)), /^HTTP\/1.1 401[^]*signed-out/); assert.deepEqual(await saved(), ['before', 'still-in']);
});

test('a copy of the database says nothing, and pieces cannot be swapped', async () => {
  const a = await app((await s.signIn('lou', 'my-secret-laptop')).key); await push(a, [{ id: 'p1', at: T, data: 'the-password-of-lou' }, { id: 'p2', at: T, data: 'other' }]);
  const all = Buffer.concat((await Promise.all(['account_users', 'account_devices', 'account_keys', 'sync_spaces', 'sync_items'].map(t => s.db.q(`SELECT * FROM ${t}`)))).flat().flatMap(r => Object.values(r).map(v => Buffer.isBuffer(v) ? v : Buffer.from(String(v)))));
  for (const w of ['the-password-of-lou', 'my-secret-laptop', 'lou@example.com', 'lou Lee', a, a.slice(3)]) assert.ok(!all.includes(w), w);
  await s.db.q("UPDATE sync_items x JOIN sync_items y ON x.user_id = y.user_id AND x.item_id = 'p1' AND y.item_id = 'p2' SET x.data = y.data"); assert.equal((await pull(a)).status, 500); assert.equal(s.errors.splice(0).length, 1);
  assert.throws(() => openVault('')); assert.throws(() => openVault(randomBytes(16).toString('base64')));
});

test('nothing went wrong quietly', () => assert.deepEqual(s.errors, []));
