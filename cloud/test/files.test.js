import assert from 'node:assert/strict';
import { createHash, randomBytes } from 'node:crypto';
import { existsSync, readdirSync, readFileSync, rmSync, statSync, truncateSync, writeFileSync } from 'node:fs';
import { request } from 'node:http';
import path from 'node:path';
import { after, before, test } from 'node:test';
import { FILES, LOCKED, PIECE } from '../files.js';
import { CLIP, CREW, start, STORE, VID } from './people.js';

const KB = 1024, MB = 1024 * KB, DAY = 86400000; let s; const others = [];
const SMALL = { free: 0, part: 1 * MB, tickets: 6, quiet: 1500 };
before(async () => { s = await start({ apps: [STORE, CLIP, { package: VID, filesMegabytes: 10 }, { package: CREW, filesMegabytes: 10 }], limits: { files: SMALL } }); });
after(async () => { for (const o of others) { o.hangUp(); o.closeAllConnections(); await new Promise(r => o.close(r)); await o.files.idle(); } await s.stop(); });
/** Another server on the same database and folder, with other limits. */
async function also(files, more) { const o = s.make({ files: { ...SMALL, ...files } }, more); others.push(o); await o.files.ready; await new Promise(r => o.listen(0, '127.0.0.1', r)); return `http://127.0.0.1:${o.address().port}`; }

const newId = () => randomBytes(16).toString('hex'), sleep = ms => new Promise(r => setTimeout(r, ms)), sum = b => createHash('sha256').update(b).digest('hex');
const until = async f => { for (let i = 0; i < 200; i++) { const r = await f(); if (r) return r; await sleep(20); } throw new Error('It never happened'); };
const app = async (who, machine = 'pc', pkg = VID) => { const store = (await s.signIn(who, machine)).key; return { store, key: (await s.call('POST', '/v1/apps', { app: pkg }, store)).key }; };
async function ask(key, method, at = '', body, base = s.base) { const r = await fetch(`${base}/v1/files${at}`, { method, headers: { authorization: `Bearer ${key}`, ...(body && { 'content-type': 'application/json' }) }, body: body && JSON.stringify(body) }); return { status: r.status, ...(await r.json()) }; }
const make = (key, size, more = {}, base) => ask(key, 'POST', '', { id: newId(), size, type: 'video/mp4', days: 7, ...more }, base);
async function put(id, ticket, from, data, base = s.base) { const r = await fetch(`${base}/v1/files/${id}/data`, { method: 'PUT', headers: { authorization: `Bearer ${ticket}`, 'upload-offset': String(from) }, body: data }); return { status: r.status, ...(await r.json()) }; }
async function get(id, ticket, range, base = s.base) { const r = await fetch(`${base}/v1/files/${id}/data`, { headers: { authorization: `Bearer ${ticket}`, ...(range && { range }) } }); return { status: r.status, headers: r.headers, body: Buffer.from(await r.arrayBuffer()) }; }
async function upload(key, data, more, base) { const m = await make(key, data.length, more, base); assert.equal(m.status, 200, JSON.stringify(m)); let r; for (let at = 0; at < data.length; at += MB) { r = await put(m.file.id, m.ticket, at, data.subarray(at, at + MB), base); assert.equal(r.status, 200, JSON.stringify(r)); } assert.ok(r.file.done); return { ...r.file, removed: m.removed, putTicket: m.ticket }; }
const ticket = async (key, id, base) => (await ask(key, 'POST', `/${id}/get`, {}, base)).ticket;
const row = async id => (await s.db.q('SELECT * FROM files_items WHERE file_id = ?', [id]))[0];
const disk = async id => path.join(s.filesDir, (await row(id)).disk);
/** Sends the beginning of a part and leaves the line open. */
function begin(id, ticket, from, length, data, base = s.base) {
  const r = request(`${base}/v1/files/${id}/data`, { method: 'PUT', headers: { authorization: `Bearer ${ticket}`, 'upload-offset': from, 'content-length': length } }), o = { req: r, ended: false };
  r.on('error', () => { o.ended = true; }); r.on('close', () => { o.ended = true; }); r.on('response', a => { o.status = a.statusCode; a.resume(); }); r.write(data); return o;
}

test('a file goes up in parts, comes down whole or in part, and is not to be read on the disk', async () => {
  const a = await app('ann'), b = await app('ann', 'phone'), data = randomBytes(3 * MB + 12345); data.write('NOT-TO-BE-READ', 100);
  const f = await upload(a.key, data, { days: 2 }); assert.ok(Math.abs(f.until - Date.now() - 2 * DAY) < 5000);
  const got = await get(f.id, await ticket(b.key, f.id)); assert.deepEqual([got.status, sum(got.body)], [200, sum(data)]);
  for (const [h, v] of [['content-type', 'application/octet-stream'], ['content-disposition', 'attachment'], ['x-content-type-options', 'nosniff'], ['cache-control', 'no-store']]) assert.equal(got.headers.get(h), v);
  const t = await ticket(b.key, f.id), end = data.length - 1;
  for (const [from, to] of [[0, 0], [PIECE - 1, PIECE], [PIECE, 2 * PIECE - 1], [end, end], [MB + 7, null], [5, end + 999]]) {
    const r = await get(f.id, t, `bytes=${from}-${to ?? ''}`), last = Math.min(to ?? end, end); assert.equal(r.status, 206); assert.equal(r.headers.get('content-range'), `bytes ${from}-${last}/${data.length}`); assert.ok(r.body.equals(data.subarray(from, last + 1)), `${from}-${to}`);
  }
  for (const wrong of [`bytes=${data.length}-`, 'bytes=5-2', 'bytes=-5', 'bytes=0-1,3-4', 'lines=1-2']) assert.equal((await get(f.id, t, wrong)).status, 416, wrong);
  const kept = readFileSync(await disk(f.id)); assert.ok(!kept.includes('NOT-TO-BE-READ')); assert.equal(kept.length, data.length + Math.ceil(data.length / PIECE) * (LOCKED - PIECE)); assert.ok(!(await row(f.id)).secret.includes('video'));
  const l = await ask(b.key, 'GET'); assert.deepEqual([l.used, l.limit, l.biggest, l.days, l.files.map(x => [x.id, x.type, x.done])], [data.length, 10 * MB, 10 * MB, 7, [[f.id, 'video/mp4', true]]]);
  assert.deepEqual(await ask(b.key, 'POST', `/${f.id}/delete`, {}), { status: 200 }); assert.equal((await get(f.id, t)).status, 404); assert.equal((await ask(a.key, 'GET')).used, 0); assert.ok(!readdirSync(s.filesDir).length);
});

test('only chosen accounts get in, looked up at every ticket', async () => {
  const a = await app('ida'), b = await app('jon'), f = await upload(a.key, randomBytes(PIECE)), half = await make(a.key, 2 * PIECE), list = on => s.server.files.letIn(on);
  const all = async (k, base) => { const r = []; for (const [m, at, body] of [['GET', ''], ['POST', '', { id: newId(), size: 5, type: 'video/mp4', days: 1 }], ['POST', `/${half.file.id}/put`, {}], ['POST', `/${f.id}/get`, {}]]) { const x = await ask(k, m, at, body, base); r.push(x.code ?? x.status); } return r; }, yes = [200, 200, 200, 200], no = ['no-files', 'no-files', 'no-files', 'no-files'];
  try {
    list(' Other@example.com;\n IDA@Example.COM ,'); assert.deepEqual(await all(a.key), yes); assert.deepEqual(await all(b.key), no);
    assert.equal((await ask(a.key, 'GET')).limit, 10 * MB); assert.equal((await s.call('GET', '/v1/account', null, b.store)).email, 'jon@example.com'); // the rest of the account goes on
    for (const none of ['', ' , ', undefined, 'ida', 'example.com', '*@example.com', 'xida@example.com', '\u0131da@example.com']) { list(none); assert.deepEqual(await all(a.key), no, none); }
    assert.equal((await ask(a.key, 'POST', '/' + half.file.id + '/delete', {})).status, 200); assert.equal(await row(half.file.id), undefined); // taking away one's own always works
    // The address is the one Google said last, and only when Google checked it.
    list('ida@example.com'); const as = async more => { const { nonce } = await s.call('POST', '/v1/nonce'); assert.ok((await s.signIn('ida', 'pc2', STORE, { nonce, idToken: s.google.token('ida', { nonce, ...more }) })).key); return (await ask(a.key, 'GET')).code; };
    assert.equal(await as({}), undefined); assert.equal(await as({ email: 'new@example.com' }), 'no-files'); assert.equal(await as({ email_verified: false }), 'no-files'); assert.equal(await as({}), undefined);
    assert.equal((await ask(a.key, 'GET', '', null, await also({}, { filesPeople: undefined }))).code, 'no-files'); // a server without the setting
  } finally { list('*'); } assert.deepEqual(s.errors, []);
});

test('open to everybody, one person gets a fair part, in all apps together', async () => {
  const a = await app('una'), crew = (await s.call('POST', '/v1/apps', { app: CREW }, a.store)).key, base = await also({ total: 40 * MB, fair: 1 / 10 }), id = (k, size) => make(k, size, {}, base);
  const l = await ask(a.key, 'GET', '', null, base); assert.deepEqual([l.limit, l.biggest], [4 * MB, 4 * MB]); assert.equal((await id(a.key, 4 * MB + 1)).code, 'file-too-big');
  const one = await upload(a.key, randomBytes(2 * MB), {}, base), two = await upload(crew, randomBytes(1 * MB), {}, base); assert.equal((await ask(a.key, 'GET', '', null, base)).limit, 3 * MB);
  assert.equal((await id(crew, 3 * MB)).code, 'full'); assert.ok(await row(two.id)); // another app's files never make room, and nothing went for a no
  assert.deepEqual((await id(a.key, 2 * MB)).removed, [one.id]); assert.equal((await id(crew, 3 * MB)).code, 'full');
  const more = await Promise.all([1, 2, 3, 4].map(i => id(i % 2 ? a.key : crew, 1 * MB))), first = more.find(x => x.file).file.id; assert.ok(more.some(x => x.code === 'full')); // also at the same moment
  const [{ n }] = await s.db.q('SELECT SUM(f.size) n FROM files_items f JOIN files_items x ON x.user_id = f.user_id WHERE x.file_id = ?', [first]); assert.ok(Number(n) <= 4 * MB, String(n));
});

test('an app can have less for one file; what is there already stays', async () => {
  const a = await app('vic'), there = await upload(a.key, randomBytes(3 * MB)), id = newId(), half = await make(a.key, 3 * MB, { id }), data = randomBytes(3 * MB); assert.equal((await put(id, half.ticket, 0, data.subarray(0, MB))).status, 200);
  const base = await also({}, { apps: [STORE, { package: VID, filesMegabytes: 10, fileMegabytes: 2 }, { package: CREW, filesMegabytes: 10 }] }), l = await ask(a.key, 'GET', '', null, base); assert.deepEqual([l.biggest, l.limit, l.files.length], [2 * MB, 10 * MB, 2]);
  const no = await make(a.key, 2 * MB + 1, {}, base); assert.deepEqual([no.status, no.code, no.ticket], [413, 'file-too-big', undefined]); assert.equal((await ask(a.key, 'GET', '', null, base)).files.length, 2); assert.equal((await make(a.key, 2 * MB, {}, base)).status, 200);
  const crew = (await s.call('POST', '/v1/apps', { app: CREW }, a.store)).key; assert.equal((await ask(crew, 'GET', '', null, base)).biggest, 10 * MB); assert.equal((await make(crew, 3 * MB, {}, base)).status, 200); // another app, without the number
  const on = await make(a.key, 3 * MB, { id }, base); assert.equal(on.file?.received, MB, JSON.stringify(on)); for (const at of [1, 2]) assert.equal((await put(id, on.ticket, at * MB, data.subarray(at * MB, (at + 1) * MB), base)).status, 200); // as the SDK goes on
  assert.equal(sum((await get(id, await ticket(a.key, id, base), null, base)).body), sum(data)); assert.equal((await get(there.id, await ticket(a.key, there.id, base), null, base)).body.length, 3 * MB);
});

test('nobody else, no other app and no other ticket reaches a file', async () => {
  const a = await app('bob'), f = await upload(a.key, randomBytes(2 * PIECE)), g = await upload(a.key, randomBytes(PIECE)), other = await app('eve'), crew = await s.call('POST', '/v1/apps', { app: CREW }, a.store);
  for (const k of [other.key, crew.key]) {
    for (const what of ['get', 'put']) { const r = await ask(k, 'POST', `/${f.id}/${what}`, {}), none = await ask(k, 'POST', `/${newId()}/${what}`, {}); assert.deepEqual(r, none); assert.equal(r.code, 'gone'); }
    assert.deepEqual(await ask(k, 'POST', `/${f.id}/delete`, {}), { status: 200 }); assert.deepEqual((await ask(k, 'GET')).files, []);
  }
  const own = await upload(other.key, Buffer.from('mine'), { id: f.id }); assert.equal((await get(own.id, await ticket(other.key, own.id))).body.toString(), 'mine'); // the same id is another file, and neither notices
  const t = await ticket(a.key, f.id), up = (await make(a.key, PIECE)); assert.equal((await get(f.id, t)).body.length, 2 * PIECE);
  for (const [id, wrong] of [[g.id, t], [f.id, up.ticket], [f.id, a.key], [f.id, 'mf_x'], [f.id, `mf_${'A'.repeat(43)}`], [f.id, f.putTicket]]) assert.equal((await get(id, wrong)).status, 401);
  assert.equal((await put(up.file.id, t, 0, Buffer.alloc(PIECE))).code, 'ticket'); assert.equal((await put(f.id, up.ticket, 0, Buffer.alloc(PIECE))).code, 'ticket');
  assert.equal((await ask(t, 'GET')).code, 'signed-out'); assert.equal((await s.call('GET', '/v1/account', null, t)).status, 401); // a ticket is no key
  assert.equal((await fetch(`${s.base}/v1/files/${f.id}/data?ticket=${t}`)).status, 401); // never from the address
  for (let i = 0; i < 6; i++) await ticket(a.key, g.id); assert.equal((await get(f.id, t)).status, 401); // only so many at once
  const clip = await s.call('POST', '/v1/apps', { app: CLIP }, a.store); for (const k of [clip.key, a.store]) assert.equal((await ask(k, 'GET')).code, 'no-files'); assert.equal((await make(clip.key, 5)).code, 'no-files');
  for (const [m, p] of [['GET', `/../account`], ['PUT', `/${f.id}`], ['DELETE', `/${f.id}`], ['POST', `/${f.id}/data`], ['POST', '/ABC/get'], ['POST', `/${f.id}/get/x`]]) assert.notEqual((await fetch(`${s.base}/v1/files${p}`, { method: m, headers: { authorization: `Bearer ${t}` } })).status, 200);
});

test('tickets run out, and end with the key that asked for them', async () => {
  const base = await also({ ticket: 200 }), a = await app('cat'), b = await app('cat', 'phone'), f = await upload(a.key, randomBytes(PIECE)), short = await ticket(a.key, f.id, base);
  assert.equal((await get(f.id, short, null, base)).status, 200); await sleep(250); assert.equal((await get(f.id, short, null, base)).status, 401);
  const t = await ticket(b.key, f.id), late = await ticket(b.key, f.id, base); await s.call('POST', '/v1/sign-out', {}, b.key); assert.equal((await get(f.id, t)).status, 401);
  assert.equal((await get(f.id, late, null, base)).status, 404); // also where nobody was told: the key is looked up again
  assert.equal((await get(f.id, await ticket(a.key, f.id))).status, 200);
});

test('what is refused before anything is sent', async () => {
  const k = (await app('dan')).key, base = await also({ biggest: 5 * MB, fresh: 3 });
  for (const more of [{ id: 'x' }, { id: undefined }, { id: newId().toUpperCase().replace(/\d/g, 'A') }, { size: 0 }, { size: 1.5 }, { size: '5' }, { size: -1 }, { type: 'x' }, { type: 'text/html; charset=x' }, { type: 'a/b\r\nx: y' }, { days: 8 }, { days: 0 }, { days: 1.5 }]) assert.equal((await make(k, 5, more)).status, 400, JSON.stringify(more));
  assert.equal(FILES.biggest, 4294967296); assert.equal((await make(k, 10 * MB + 1)).code, 'file-too-big'); assert.equal((await make(k, 5 * MB + 1, {}, base)).code, 'file-too-big'); assert.equal((await ask(k, 'GET')).files.length, 0);
  const codes = []; for (let i = 0; i < 4; i++) codes.push((await make(k, 5, {}, base)).code); assert.deepEqual(codes, [undefined, undefined, undefined, 'slow-down']);
  const m = await make(k, 3 * MB, { id: newId() }), same = await make(k, 3 * MB, { id: m.file.id }); assert.deepEqual([same.status, same.file, same.removed], [200, m.file, []]); assert.equal((await make(k, 4, { id: m.file.id })).code, 'id-used'); assert.equal((await make(k, 3 * MB, { id: m.file.id, type: 'audio/mpeg' })).code, 'id-used');
  assert.equal((await ask(k, 'POST', `/${m.file.id}/get`, {})).code, 'not-ready'); assert.equal((await put(m.file.id, same.ticket, 0, Buffer.alloc(MB + 1))).status, 413); assert.equal((await put(m.file.id, same.ticket, PIECE, Buffer.alloc(PIECE))).code, 'offset');
  assert.equal((await fetch(`${s.base}/v1/files/${m.file.id}/data`, { method: 'PUT', headers: { authorization: `Bearer ${same.ticket}`, 'upload-offset': '0' }, body: new ReadableStream({ start(c) { c.enqueue(new Uint8Array(9)); c.close(); } }), duplex: 'half' })).status, 411);
  const end = await make(k, PIECE + 5); assert.equal((await put(end.file.id, end.ticket, 0, Buffer.alloc(PIECE + 6))).code, 'offset');
});

test('an upload that breaks goes on where it stopped, also with a new server', async () => {
  const k = (await app('fay')).key, data = randomBytes(2 * MB + 777), m = await make(k, data.length), id = m.file.id;
  const o = begin(id, m.ticket, 0, MB, data.subarray(0, 5 * PIECE + 100)); await until(async () => statSync(await disk(id).catch(() => ''), { throwIfNoEntry: false })?.size === 5 * LOCKED); o.req.destroy();
  const on = await until(async () => { const r = await ask(k, 'POST', `/${id}/put`, {}); return r.file.received && r; }); assert.deepEqual([on.file.received, on.file.done], [5 * PIECE, false]);
  const base = await also({}); assert.equal((await put(id, on.ticket, 5 * PIECE, data.subarray(5 * PIECE, MB), base)).code, 'ticket'); // it was restarted and knows no tickets
  const again = await ask(k, 'POST', `/${id}/put`, {}, base); assert.equal((await put(id, again.ticket, 5 * PIECE, data.subarray(5 * PIECE, 5 * PIECE + MB), base)).file.received, 5 * PIECE + MB);
  // Something is left on the disk after what counts, from a crash: it is written over.
  const at = 5 * PIECE + MB; writeFileSync(await disk(id), randomBytes(LOCKED + 50), { flag: 'a' }); let r = await put(id, again.ticket, at, data.subarray(at, at + 100), base); assert.equal(r.file.received, at); // less than a piece doesn't count
  r = await put(id, again.ticket, at, data.subarray(at), base); assert.ok(r.file.done); assert.equal((await ask(k, 'POST', `/${id}/put`, {})).ticket, undefined); truncateSync(await disk(id), data.length + Math.ceil(data.length / PIECE) * 29);
  assert.equal(sum((await get(id, await ticket(k, id))).body), sum(data));
});

test('a new line ends the old one of the same file, two files go up at once, and a silent one is cut', async () => {
  const k = (await app('gus')).key, k2 = (await app('gus', 'phone')).key, ms = [], data = randomBytes(MB); for (let i = 0; i < 3; i++) ms.push(await make(i ? k : k2, MB));
  const one = begin(ms[0].file.id, ms[0].ticket, 0, MB, data.subarray(0, 2 * PIECE)), two = begin(ms[1].file.id, ms[1].ticket, 0, MB, data.subarray(0, 10)); await until(() => s.server.files.now.moving === 2);
  assert.equal((await put(ms[2].file.id, ms[2].ticket, 0, data)).code, 'too-many'); await until(async () => statSync(await disk(ms[0].file.id)).size === 2 * LOCKED);
  const r = await put(ms[0].file.id, ms[0].ticket, 0, data); assert.equal(r.code, 'offset'); await until(() => one.ended); assert.equal((await row(ms[0].file.id)).received, 2 * PIECE); // what the first one brought counts
  assert.ok((await put(ms[0].file.id, ms[0].ticket, 2 * PIECE, data.subarray(2 * PIECE))).file.done); await until(() => two.ended); assert.ok((await put(ms[2].file.id, ms[2].ticket, 0, data)).file.done); assert.equal(s.server.files.now.moving, 0);
});

test('files end: not to be read from that minute, then gone from the disk', async () => {
  const a = await app('hal'), k = a.key, f = await upload(k, randomBytes(PIECE)), m = await make(k, 2 * PIECE), keep = await upload(k, randomBytes(PIECE)); await put(m.file.id, m.ticket, 0, Buffer.alloc(PIECE)); assert.ok(Math.abs(m.file.until - Date.now() - DAY) < 5000);
  const t = await ticket(k, f.id), where = [await disk(f.id), await disk(m.file.id), await disk(keep.id)];
  await s.db.q('UPDATE files_items SET ends = ? WHERE file_id IN (?)', [Date.now() - 1, [f.id, m.file.id]]); assert.equal((await get(f.id, t)).status, 404); assert.equal((await ask(k, 'POST', `/${f.id}/get`, {})).code, 'gone'); assert.equal((await put(m.file.id, m.ticket, PIECE, Buffer.alloc(PIECE))).code, 'gone'); assert.deepEqual((await ask(k, 'GET')).files.map(x => x.id), [keep.id]);
  await s.server.files.sweep(); assert.deepEqual(where.map(existsSync), [false, false, true]); assert.equal(await row(f.id), undefined);
});

test('a download that runs stops when its file ends, is deleted, or the device is signed out', async () => {
  const a = await app('ida'), b = await app('ida', 'phone'), data = randomBytes(9 * MB);
  for (const stop of [f => s.db.q('UPDATE files_items SET ends = 1 WHERE file_id = ?', [f.id]).then(() => s.server.files.sweep()), f => ask(a.key, 'POST', `/${f.id}/delete`, {}), () => s.call('POST', '/v1/sign-out', {}, b.key)]) {
    const f = await upload(a.key, data), r = await fetch(`${s.base}/v1/files/${f.id}/data`, { headers: { authorization: `Bearer ${await ticket(b.key, f.id)}` } }), from = r.body.getReader(); await from.read(); await stop(f);
    await assert.rejects(async () => { while (!(await from.read()).done) { /* until it breaks */ } }); await until(() => s.server.files.now.moving === 0);
  }
});

test('the oldest make room, unfinished ones do not', async () => {
  const k = (await app('jon')).key, one = await upload(k, randomBytes(4 * MB)); await sleep(5); const two = await upload(k, randomBytes(4 * MB)); await sleep(5); const where = await disk(one.id), t = await ticket(k, one.id);
  const three = await make(k, 5 * MB); assert.deepEqual(three.removed, [one.id]); assert.ok(!existsSync(where)); assert.equal((await get(one.id, t)).status, 404); assert.equal((await ask(k, 'GET')).used, 9 * MB);
  assert.equal((await make(k, 6 * MB)).code, 'full'); assert.ok(await row(two.id)); // nothing was taken for nothing
  assert.deepEqual((await make(k, 5 * MB)).removed, [two.id]); const base = await also({ many: 3 }), m = (await app('jim')).key, ids = []; for (let i = 0; i < 4; i++) { ids.push(await upload(m, Buffer.from('x'), {}, base)); await sleep(3); } assert.deepEqual(ids[3].removed, [ids[0].id]);
});

test('ceilings: all together, the free disk, and what a person moves in a day', async () => {
  const a = await app('kim'), k = a.key, f = await upload(k, randomBytes(MB)), used = Number((await s.db.q('SELECT SUM(received) n FROM files_items'))[0].n);
  const full = await also({ fair: 1, total: used + MB }); assert.equal((await make(k, 2 * MB, {}, full)).status, 200); assert.equal((await make(k, MB, {}, await also({ fair: 1, total: used + MB - 1 }))).code, 'server-full'); assert.equal((await make(k, 5, {}, await also({ free: 1e15 }))).code, 'server-full');
  const day = await also({ sent: 2 * MB, got: 1.5 * MB }), m = await make(k, 2 * MB, {}, day); assert.equal(m.status, 200, JSON.stringify(m)); assert.equal((await put(m.file.id, m.ticket, 0, Buffer.alloc(MB), day)).status, 200);
  assert.equal((await put(m.file.id, m.ticket, MB, Buffer.alloc(MB), day)).code, 'day-full'); assert.equal((await ask(k, 'POST', `/${m.file.id}/put`, {}, day)).code, 'day-full'); // the first MB went to another server of the same day
  const t = await ticket(k, f.id, day); assert.equal((await get(f.id, t, null, day)).status, 200); await assert.rejects(get(f.id, t, null, day)); assert.equal((await get(f.id, t, null, day)).status, 429); assert.equal((await ask(k, 'POST', `/${f.id}/get`, {}, day)).code, 'day-full');
  await s.db.q('UPDATE files_days SET day = day - 1'); assert.equal((await ask(k, 'POST', `/${f.id}/get`, {}, await also({ got: 1 }))).status, 200);
});

test('changed, moved or cut data is noticed, and the file is gone', async () => {
  const k = (await app('lou')).key, data = randomBytes(5 * PIECE), spoil = [b => { b[2 * LOCKED + 500] ^= 1; }, b => { const p = Buffer.from(b.subarray(LOCKED, 2 * LOCKED)); b.copy(b, LOCKED, 2 * LOCKED, 3 * LOCKED); p.copy(b, 2 * LOCKED); }, b => b.subarray(0, 4 * LOCKED), b => b.subarray(0, 4 * LOCKED + 7), b => { b[20] ^= 1; }, () => null];
  for (const [i, change] of spoil.entries()) {
    const f = await upload(k, data), at = await disk(f.id), b = readFileSync(at), now = change(b); if (now === null) rmSync(at); else writeFileSync(at, now ?? b);
    const t = await ticket(k, f.id); if (i < 2) await assert.rejects(get(f.id, t)); else assert.equal((await get(f.id, t)).status, 404); assert.equal((await ask(k, 'POST', `/${f.id}/get`, {})).code, 'gone'); assert.ok(!existsSync(at)); assert.match(s.errors.splice(0).map(e => e.message).join(), /^A file is damaged or cut/);
  }
  // Another file's data in its place, and a shorter length in the database.
  const f = await upload(k, data), g = await upload(k, data); writeFileSync(await disk(f.id), readFileSync(await disk(g.id))); assert.equal((await get(f.id, await ticket(k, f.id))).status, 404);
  await s.db.q('UPDATE files_items SET size = ?, received = ? WHERE file_id = ?', [4 * PIECE, 4 * PIECE, g.id]); truncateSync(await disk(g.id), 4 * LOCKED); assert.equal((await get(g.id, await ticket(k, g.id))).status, 404); assert.equal(s.errors.splice(0).length, 2);
  const m = await make(k, 2 * MB); await put(m.file.id, m.ticket, 0, Buffer.alloc(MB)); truncateSync(await disk(m.file.id), 100); assert.equal((await put(m.file.id, m.ticket, MB, Buffer.alloc(MB))).code, 'gone'); assert.equal(s.errors.splice(0).length, 1);
});

test('signing out everywhere, removing the app and deleting the account take the files; one device does not', async () => {
  const a = await app('mia'), b = await app('mia', 'phone'), f = await upload(a.key, randomBytes(PIECE)), at = await disk(f.id); await s.call('POST', '/v1/sign-out', {}, b.store); assert.ok(existsSync(at));
  await s.call('POST', '/v1/sign-out-all', {}, a.store); assert.ok(!existsSync(at)); assert.equal(await row(f.id), undefined);
  const c = await app('mia'), crew = (await s.call('POST', '/v1/apps', { app: CREW }, c.store)).key, g = await upload(c.key, randomBytes(PIECE)), h = await upload(crew, randomBytes(PIECE)), gone = await disk(g.id), stays = await disk(h.id), m = await make(c.key, MB), o = begin(m.file.id, m.ticket, 0, MB, Buffer.alloc(PIECE)); await until(() => s.server.files.now.moving);
  await s.call('DELETE', `/v1/apps/${VID}`, null, c.store); assert.deepEqual([existsSync(gone), existsSync(stays)], [false, true]); await until(() => o.ended && !s.server.files.now.moving); assert.equal((await s.db.q('SELECT COUNT(*) n FROM files_items WHERE file_id IN (?)', [[g.id, m.file.id]]))[0].n, 0);
  const { nonce } = await s.call('POST', '/v1/nonce'); assert.equal((await s.call('POST', '/v1/delete-account', { nonce, idToken: s.google.token('mia', { nonce }) }, c.store)).status, 200); assert.ok(!existsSync(stays));
});

test('after a crash: what nobody knows goes, what counts stays', async () => {
  const k = (await app('nat')).key, f = await upload(k, randomBytes(PIECE)), lost = path.join(s.filesDir, newId()), other = path.join(s.filesDir, 'readme.txt'); writeFileSync(lost, 'x'); writeFileSync(other, 'x'); await also({}); // it cleans up when it starts
  assert.deepEqual([existsSync(lost), existsSync(other), existsSync(await disk(f.id))], [false, true, true]);
  // The folder is missing: Files is off, and the rest goes on.
  const base = await also({}, { filesDir: path.join(s.filesDir, 'not-there') }); assert.match(s.errors.splice(0).map(e => e.message).join(), /^Files are off/); assert.equal((await ask(k, 'GET', '', null, base)).code, 'files-off'); assert.equal((await fetch(`${base}/healthz`)).status, 200);
  assert.equal((await ask(k, 'GET', '', null, await also({}, { filesDir: undefined }))).code, 'files-off'); rmSync(other);
});

test('signed out while a part comes in: nothing of it counts', async () => {
  const quiet = await also({}), a = await app('pia'), b = await app('pia', 'phone'), id = newId(), m = await make(b.key, 2 * MB, { id }, quiet); assert.equal((await put(id, m.ticket, 0, Buffer.alloc(MB), quiet)).status, 200);
  const o = begin(id, m.ticket, MB, MB, Buffer.alloc(3 * PIECE), quiet), at = await disk(id); await until(() => statSync(at).size === (16 + 3) * LOCKED);
  await s.call('POST', '/v1/sign-out', {}, b.key); o.req.end(Buffer.alloc(MB - 3 * PIECE)); await until(() => o.status); assert.equal(o.status, 401); // this server was told nothing: it looks for itself
  assert.deepEqual([Number((await row(id)).received), (await row(id)).done], [MB, 0]); const on = await ask(a.key, 'POST', `/${id}/put`, {}); assert.ok((await put(id, on.ticket, MB, Buffer.alloc(MB))).file.done); // the person's other device may go on
});

test('nothing went wrong quietly', () => { assert.deepEqual(s.errors, []); });
