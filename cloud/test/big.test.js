import assert from 'node:assert/strict';
import { connect } from 'node:net';
import { after, before, test } from 'node:test';
import { LIMITS } from '../app.js';
import { CLIP, CREW, start } from './people.js';

// With the real limits: items of 4 MB, on a database as it comes.
let s; before(async () => { s = await start(); }); after(() => s.stop());
const T = 1700000000000, key = async (who, pkg) => (await s.call('POST', '/v1/apps', { app: pkg }, (await s.signIn(who, 'pc')).key)).key;
const push = (k, ...changes) => s.call('POST', '/v1/sync', { changes }, k), pull = (k, after = 0) => s.call('GET', `/v1/sync?after=${after}`, null, k);

test('an item of 4 MB goes there and back, whatever is in it', async () => {
  const k = await key('ann', CREW), max = LIMITS.item, texts = ['a'.repeat(max), '"\\'.repeat(max / 2), '\u0001'.repeat(max), '\u0645'.repeat(max / 2), '\ud83d\ude00'.repeat(max / 4)]; // plain, twice as long in JSON, six times, two bytes, four bytes
  for (const [i, data] of texts.entries()) { const r = await push(k, { id: `t${i}`, at: T, data }); assert.deepEqual([r.status, r.last], [200, i + 1], `text ${i}`); }
  assert.equal((await push(k, { id: 'over', at: T, data: 'a'.repeat(max + 1) })).code, 'item-too-big'); assert.equal((await push(k, { id: 'over', at: T, data: '\u0645'.repeat(max / 2) + 'a' })).code, 'item-too-big');
  let after = 0, got = [], r; do { r = await pull(k, after); assert.equal(r.status, 200); assert.equal(r.changes.length, 1); got.push(...r.changes); after = r.last; } while (r.more); // each has a page of its own
  assert.deepEqual(got.map(c => c.id), texts.map((_, i) => `t${i}`)); got.forEach((c, i) => assert.ok(c.data === texts[i], `text ${i}`));
  await push(k, { id: 't0', at: T + 1, data: 'small' }, { id: 't2', at: T + 1, data: null }); assert.deepEqual((await pull(k, 5)).changes.map(c => [c.id, c.data]), [['t0', 'small'], ['t2', null]]);
});

test('who is refused while still sending gets to hear why', async () => {
  const store = (await s.signIn('bo', 'pc')).key, k = (await s.call('POST', '/v1/apps', { app: CREW }, store)).key, data = 'a'.repeat(LIMITS.item); await s.call('DELETE', `/v1/apps/${CREW}`, null, store);
  for (let i = 0; i < 10; i++) assert.equal((await push(k, { id: 'x', at: T, data })).code, 'signed-out');
});

test('apps from before notice nothing of it', async () => {
  const clip = await key('ann', CLIP), r = await push(clip, { id: 'a', at: T, data: 'x'.repeat(512 * 1024) }); assert.equal(r.status, 200); assert.deepEqual((await pull(clip)).changes.map(c => c.id), ['a']);
  assert.ok(await s.db.biggest() >= LIMITS.item, 'a database as it comes takes 4 MB');
});

/** One request by hand: the body goes out, or the answer comes in, with about so many bytes a second. */
function slowly(at, k, path, body, speed) {
  return new Promise((ok, no) => {
    const c = connect(new URL(at).port, '127.0.0.1'), from = Date.now(), got = []; let sent = 0, n = 0; c.on('error', no); c.on('close', () => ok({ ms: Date.now() - from, text: Buffer.concat(got).toString() }));
    c.write(`${body ? 'POST' : 'GET'} ${path} HTTP/1.1\r\nhost: x\r\nconnection: close\r\nauthorization: Bearer ${k}\r\n${body ? `content-type: application/json\r\ncontent-length: ${Buffer.byteLength(body)}\r\n` : ''}\r\n`);
    const all = Buffer.from(body ?? ''), t = setInterval(() => { if (sent < all.length) c.write(all.subarray(sent, sent += speed / 20)); if (!body) { let p; while (n < (Date.now() - from) / 1000 * speed && (p = c.read(Math.min(65536, c.readableLength || 1)))) { n += p.length; got.push(p); } } }, 50);
    if (body) c.on('data', p => got.push(p)); else c.on('readable', () => {}); c.on('close', () => clearInterval(t));
  });
}

test('a phone with a slow line gets its 4 MB through while others are stuck, and somebody who takes much more gives way', async () => {
  // The way has room for three of the biggest items, so it is full all the time. The slow ones need about 8 seconds, much longer than `slow`.
  const one = s.make({ way: 13 * 1024 * 1024, slow: 1500, wait: 5000 }); await new Promise(r => one.listen(0, '127.0.0.1', r)); const at = `http://127.0.0.1:${one.address().port}`, data = 'slow phone '.repeat(LIMITS.item / 11);
  const up = await key('slow-up', CREW), greedy = await key('greedy', CREW), end = Date.now() + 9000, busy = []; let on = true, refused = 0;
  const big = slowly(at, greedy, '/v1/sync', JSON.stringify({ changes: [{ id: 'g', at: T, data: '\u0001'.repeat(1.5e6) }] }), 3e5); // 9 MB of JSON at once
  const down = await key('slow-down', CREW); assert.equal((await push(down, { id: 'big', at: T, data })).status, 200); const gets = slowly(at, down, '/v1/sync?after=0', null, 5.5e5);
  const slow = slowly(at, up, '/v1/sync', JSON.stringify({ changes: [{ id: 'big', at: T, data }] }), 5.5e5);
  for (let i = 0; i < 3; i++) busy.push((async () => { const k = await key(`busy${i}`, CREW), mine = `${i}`.repeat(LIMITS.item); let done = 0; while (Date.now() < end) { const r = await fetch(at + '/v1/sync', { method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${k}` }, body: JSON.stringify({ changes: [{ id: 'x', at: T + done, data: mine }] }) }), b = await r.json(); if (r.status === 200) done++; else { assert.equal(b.code, 'busy'); refused++; await new Promise(x => setTimeout(x, 300)); } } return done; })());
  const sent = await slow; assert.match(sent.text, /^HTTP\/1.1 200/); assert.ok(sent.ms > 6000, `${sent.ms}`); const got = await gets; assert.ok(got.ms > 6000 && got.text.includes(data) && got.text.includes('"more":false'), `${got.ms} ms, ${got.text.length} letters`); assert.match((await big).text, /^HTTP\/1.1 503[^]*busy/); // the one who had the most
  for (const n of await Promise.all(busy)) assert.ok(n > 0, 'nobody is kept out');
  const other = await key('slow-up', CREW); assert.ok((await pull(other)).changes[0].data === data); // whole
  one.hangUp(); one.closeAllConnections(); await new Promise(r => one.close(r));
});

test('nothing went wrong quietly', () => assert.deepEqual(s.errors, []));
