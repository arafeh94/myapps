import assert from 'node:assert/strict';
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

test('nothing went wrong quietly', () => assert.deepEqual(s.errors, []));
