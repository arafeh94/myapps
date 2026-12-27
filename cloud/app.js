import { randomBytes } from 'node:crypto';
import { createServer } from 'node:http';
import { createAi } from './ai.js';
import { createFiles } from './files.js';
import { Refused, need } from './refused.js';
import { hashToken, newId, newToken, open, seal } from './vault.js';

export const STORE = 'com.arafeh.myapps';
const MB = 1024 * 1024;
// app: what one app may save for one person. body: one item as JSON, where a letter can take six (\u0001), so every item that is not too big
// fits. busy: how much text may be worked on at once; each MB of it takes about 12 MB of the pod's 1024 (test/load.js measures it).
// way: how much may be coming in or leaving at once. That takes only its own size, however long a slow phone needs, and nothing of busy.
// boxes: the same for questions and answers of the AI (test/load-ai.js measures all together). A big one has to be here within `send`.
// one, oneBoxes: how much of way and boxes one person may have; the rest of theirs waits outside, in nobody's way.
// slow, fair, crawl: who gives way when the way is full and somebody is stuck. See giveWay.
export const LIMITS = { app: 100 * MB, item: 4 * MB, body: 25 * MB, small: 64 * 1024, busy: 12.5 * MB, way: 40 * MB, boxes: 4 * MB, wait: 15000, work: 12000, one: 9 * MB, oneBoxes: 0.75 * MB, slow: 10000, fair: 5 * MB, crawl: 16 * 1024, send: 12000, batch: 500, page: 4 * MB, extra: 200, devices: 30, people: 300, listeners: 4 };
const ITEM = /^[A-Za-z0-9_.:-]{1,100}$/;

/** Lets big questions in one after the other when together they would take too much memory. Small ones never wait. `after` hears the size of what left. */
export function openGate(room, wait, after = () => {}) {
  let used = 0; const line = [];
  const next = () => { while (line.length && used + line[0].size <= room) { const w = line.shift(); clearTimeout(w.timer); used += w.size; w.enter(); } };
  /** Call what it gives back once, when the work is done. */
  async function enter(size, who, most = wait) {
    if (size <= 64 * 1024) return () => {};
    size = Math.min(size, room);
    if (!line.length && used + size <= room) used += size;
    else await new Promise((enter, no) => {
      const w = { size, enter, who, at: Date.now() }; line.push(w);
      w.timer = setTimeout(() => { line.splice(line.indexOf(w), 1); no(new Refused(503, 'Busy. Try again in a moment.', 'busy')); next(); }, Math.min(wait, most));
    });
    let left = false; return () => { if (!left) { left = true; used -= size; after(size); next(); } };
  }
  /** Those who have waited so long that it isn't only busy: a third of what they wait at most. */
  enter.stuck = () => line.filter(w => Date.now() - w.at > wait / 3); enter.empty = () => !used && !line.length; return enter;
}

/** Accounts, devices and sync. The store's own server stays apart and read-only. `apps`: names, or { package, megabytes, filesMegabytes, fileMegabytes } for one with its own limits. `filesDir`: where Files keeps them; without it Files is off. */
export function createApp({ db, vault, google, apps, filesDir, filesPeople, limits = {}, log = console.error }) {
  // What went through leaves many times its size behind, and Node is in no hurry to clean up what lies outside its own heap: with a lot at once that alone was
  // over 100 MB. With --expose-gc (deploy/cloud.yaml) it is told to, each time that as much went through as there is room for.
  let gone = 0; const clean = size => { gone += size; if (gone >= L.busy && globalThis.gc) { gone = 0; setImmediate(() => globalThis.gc()); } };
  const L = { ...LIMITS, ...limits }, spaceOf = new Map(apps.map(a => typeof a === 'string' ? [a, L.app] : [a.package, (a.megabytes ?? L.app / MB) * MB])), enter = openGate(L.busy, L.work, clean), enterWay = openGate(L.way, L.wait), enterBox = openGate(L.boxes, L.wait, clean);
  /** Through a person's own gate first, and then through the one for everybody; both together within `wait`, before an app gives up. */
  const gates = new Map();
  async function through(size, who, kind, room, gate) {
    const name = `${kind} ${who}`, until = Date.now() + L.wait;
    if (!gates.has(name)) gates.set(name, openGate(room, L.wait)); const left = [], leave = () => { while (left.length) left.pop()(); };
    try { for (const g of [gates.get(name), gate]) left.push(await g(size, who, until - Date.now())); return leave; } catch (e) { leave(); throw e; }
  }
  const told = { limits: { item: L.item } }; // in every answer about sync, so an app never has to know the number

  // ---- not too much at once: `many` in `seconds`, for each address or key
  const buckets = new Map();
  function allow(who, many, seconds) {
    const now = Date.now(), b = buckets.get(who) ?? { left: many, at: now, seconds };
    b.left = Math.min(many, b.left + (now - b.at) / 1000 * many / seconds); b.at = now; buckets.set(who, b);
    need(b.left >= 1, 'Too many requests. Try again in a moment.', 429, 'slow-down'); b.left--;
  }
  const nonces = new Map();
  const sweep = setInterval(() => {
    const now = Date.now();
    for (const [k, b] of buckets) if (now - b.at > b.seconds * 1000) buckets.delete(k);
    for (const [k, t] of nonces) if (t < now) nonces.delete(k);
    for (const [k, g] of gates) if (g.empty()) gates.delete(k);
  }, 60000); sweep.unref();

  // ---- who is listening right now
  const listeners = new Set();
  const tell = (wanted, event, data) => { for (const l of listeners) if (wanted(l)) l.res.write(`event: ${event}\ndata: ${JSON.stringify(data)}\n\n`); };
  const hangUp = wanted => { for (const l of [...listeners]) if (wanted(l)) { l.res.end('event: signed-out\ndata: {}\n\n'); listeners.delete(l); } ai.hangUp(wanted); files.hangUp(wanted); };

  // ---- questions for the AI on the person's PC: ai.js. Only listeners that asked for it hear its states, so apps from before never do.
  const sayAi = (l, { state, pc }) => { const now = `${state} ${pc?.id} ${pc?.key}`; if (l.ai !== now) { l.ai = now; l.res.write(`event: ai\ndata: ${JSON.stringify({ state })}\n\n`); } };
  // A PC that was signed out is no choice any more: then the column still has its id, but it counts for nothing.
  const HERE = 'EXISTS (SELECT 1 FROM account_devices d WHERE d.id = u.answering_pc AND d.user_id = u.id)', picked = {
    of: async user => (await db.q(`SELECT u.answering_pc pc FROM account_users u WHERE u.id = ? AND ${HERE}`, [user]))[0]?.pc ?? null,
    set: async (user, pc) => (await db.q("UPDATE account_users u JOIN account_devices d ON d.user_id = u.id AND d.id = ? AND d.platform = 'windows' SET u.answering_pc = d.id WHERE u.id = ?", [pc, user])).affectedRows > 0,
    first: (user, pc) => db.q(`UPDATE account_users u SET u.answering_pc = ? WHERE u.id = ? AND NOT ${HERE}`, [pc, user]),
  };
  const ai = createAi({ store: STORE, allow, picked, log: e => log(bare(e)), limits: limits.ai, tell: (user, stateOf) => { for (const l of listeners) if (l.ai && l.user === user) sayAi(l, stateOf(l.package)); } });

  // ---- files with an end date: files.js. Their bytes take none of the room of sync and AI, and giveWay never stops them: they have places of their own there
  const files = createFiles({ db, vault, dir: filesDir, people: filesPeople, spaces: new Map(apps.map(a => [a.package, (a.filesMegabytes ?? 0) * MB])), biggest: new Map(apps.filter(a => a.fileMegabytes).map(a => [a.package, a.fileMegabytes * MB])), allow, log, limits: limits.files });
  /** Signs somebody out of an app or of everything, and takes the files with it. */
  const withFiles = async (user, pkg, work) => files.drop(await db.together(async q => { const left = await files.clear(q, user, pkg); await work(q); return left; }));

  // ---- helpers
  const text = (v, max, what) => { need(typeof v === 'string' && v.trim() && v.length <= max, `${what} is missing or too long`); return v.trim(); };
  const profileOf = u => JSON.parse(open(vault.unlock(u.id, u.data_key), `profile|${u.id}`, u.profile));
  const known = p => { need(spaceOf.has(p), 'Unknown app', 404, 'unknown-app'); return p; };

  async function whoIsIt(b) {
    if (b.idToken !== undefined) {
      const nonce = text(b.nonce, 100, 'nonce'); need(nonces.get(nonce) > Date.now(), 'Start signing in again', 401, 'start-again'); nonces.delete(nonce);
      return google.fromToken(text(b.idToken, 5000, 'idToken'), nonce);
    }
    const back = text(b.redirectUri, 100, 'redirectUri'); need(/^http:\/\/127\.0\.0\.1:\d{2,5}\/$/.test(back), 'redirectUri is not allowed');
    const verifier = text(b.verifier, 128, 'verifier'); need(/^[A-Za-z0-9._~-]{43,128}$/.test(verifier), 'verifier is not allowed');
    return google.fromCode(text(b.code, 2000, 'code'), verifier, back);
  }

  async function giveKey(q, user, device, pkg) {
    const token = newToken();
    if ((await q('SELECT 1 FROM account_keys WHERE device_id = ? AND package_name = ?', [device, pkg])).length) await q('DELETE FROM account_keys WHERE device_id = ? AND package_name = ?', [device, pkg]);
    await q('INSERT INTO account_keys (hash, user_id, device_id, package_name) VALUES (?,?,?,?)', [hashToken(token), user, device, pkg]);
    return token;
  }

  // ---- what can be asked. `me` is the key that asked: user, device, package
  async function signIn(b) {
    const pkg = known(b.app), d = b.device ?? {}, platform = d.platform; need(['android', 'windows'].includes(platform), 'device.platform must be android or windows');
    const about = { name: text(d.name, 80, 'device.name'), os: text(d.os, 80, 'device.os') }, machine = text(d.machine, 200, 'device.machine'); need(machine.length >= 16, 'device.machine is too short');
    const person = await whoIsIt(b), hash = vault.hash('google', person.sub), profile = Buffer.from(JSON.stringify({ name: person.name, email: person.email }));
    const done = await db.together(async q => {
      // Looked for first without a lock: locking or deleting what isn't there locks the gap where it would be, and new people who sign in together then block each other.
      let [u] = await q('SELECT 1 FROM account_users WHERE google_hash = ?', [hash]); if (u) [u] = await q('SELECT * FROM account_users WHERE google_hash = ? FOR UPDATE', [hash]);
      if (!u) {
        need((await q('SELECT COUNT(*) n FROM account_users'))[0].n < L.people, 'No new accounts right now', 403, 'closed');
        const id = newId(), k = vault.newKey(id); u = { id, data_key: k.locked };
        await q('INSERT INTO account_users (id, google_hash, data_key, profile) VALUES (?,?,?,?)', [id, hash, k.locked, seal(k.key, `profile|${id}`, profile)]);
      } else await q('UPDATE account_users SET profile = ? WHERE id = ?', [seal(vault.unlock(u.id, u.data_key), `profile|${u.id}`, profile), u.id]);
      const key = vault.unlock(u.id, u.data_key), same = vault.hash('machine', `${u.id}|${machine}`);
      let [old] = await q('SELECT id FROM account_devices WHERE user_id = ? AND machine = ?', [u.id, same]);
      const device = old?.id ?? newId(), sealed = seal(key, `device|${device}`, Buffer.from(JSON.stringify(about)));
      if (old) await q('UPDATE account_devices SET about = ?, used_at = NOW() WHERE id = ?', [sealed, device]);
      else {
        need((await q('SELECT COUNT(*) n FROM account_devices WHERE user_id = ?', [u.id]))[0].n < L.devices, 'Too many devices. Sign one out first.', 403, 'too-many-devices');
        await q('INSERT INTO account_devices (id, user_id, machine, platform, about) VALUES (?,?,?,?,?)', [device, u.id, same, platform, sealed]);
      }
      return { user: u.id, device, isNew: !old, key: await giveKey(q, u.id, device, pkg) };
    });
    hangUp(l => l.device === done.device && l.package === pkg); // its old key ended
    if (done.isNew) tell(l => l.user === done.user && l.package === STORE && l.device !== done.device, 'device-added', { id: done.device, platform, ...about });
    return { key: done.key, device: done.device, name: person.name, email: person.email };
  }

  async function account(me) {
    const [u] = await db.q('SELECT * FROM account_users WHERE id = ?', [me.user]), who = profileOf(u);
    if (me.package !== STORE) return who;
    const key = vault.unlock(u.id, u.data_key), devices = await db.q('SELECT * FROM account_devices WHERE user_id = ? ORDER BY used_at DESC, id', [u.id]);
    const keys = await db.q('SELECT DISTINCT package_name p FROM account_keys WHERE user_id = ?', [u.id]), spaces = await db.q('SELECT package_name p, used FROM sync_spaces WHERE user_id = ?', [u.id]);
    const list = [...new Set([...keys, ...spaces].map(x => x.p))].filter(p => p !== STORE).sort().map(p => ({ package: p, used: Number(spaces.find(s => s.p === p)?.used ?? 0), limit: spaceOf.get(p) ?? L.app }));
    // My Apps up to 1.2 shows only the two totals: what all apps use, of what they may use together.
    return { ...who, used: Number(u.used), limit: list.reduce((n, a) => n + a.limit, 0) || L.app,
      devices: devices.map(d => ({ id: d.id, platform: d.platform, ...JSON.parse(open(key, `device|${d.id}`, d.about)), added: d.created_at, seen: d.used_at, thisOne: d.id === me.device })),
      apps: list };
  }

  /** My Apps asks this after the person pressed Allow. */
  const allowApp = async (me, b) => { const pkg = known(b.app); need(pkg !== STORE, 'My Apps already has a key'); return { key: await db.together(q => giveKey(q, me.user, me.device, pkg)) }; };

  async function removeDevice(me, id) {
    const r = await db.q('DELETE FROM account_devices WHERE id = ? AND user_id = ?', [id, me.user]); need(r.affectedRows, 'No such device', 404);
    hangUp(l => l.device === id); return {};
  }
  async function signOut(me) {
    if (me.package === STORE) return removeDevice(me, me.device);
    await db.q('DELETE FROM account_keys WHERE hash = ?', [me.hash]);
    await db.q('DELETE FROM account_devices WHERE id = ? AND NOT EXISTS (SELECT 1 FROM account_keys k WHERE k.device_id = ?)', [me.device, me.device]);
    hangUp(l => l.device === me.device && l.package === me.package); return {};
  }
  async function signOutAll(me) { await withFiles(me.user, null, q => q('DELETE FROM account_devices WHERE user_id = ?', [me.user])); hangUp(l => l.user === me.user); return {}; }
  async function removeApp(me, pkg) {
    known(pkg); need(pkg !== STORE, 'My Apps can not be removed here');
    await withFiles(me.user, pkg, async q => {
      await q('SELECT id FROM account_users WHERE id = ? FOR UPDATE', [me.user]);
      const [s] = await q('SELECT used FROM sync_spaces WHERE user_id = ? AND package_name = ?', [me.user, pkg]);
      if (s) { await q('UPDATE account_users SET used = used - ? WHERE id = ?', [s.used, me.user]); await q('DELETE FROM sync_spaces WHERE user_id = ? AND package_name = ?', [me.user, pkg]); }
      await q('DELETE FROM account_keys WHERE user_id = ? AND package_name = ?', [me.user, pkg]);
    });
    hangUp(l => l.user === me.user && l.package === pkg); return {};
  }
  /** Asks for a new Google sign-in first, so an unlocked PC is not enough to delete everything. */
  async function removeAccount(me, b) {
    const person = await whoIsIt(b), [u] = await db.q('SELECT google_hash FROM account_users WHERE id = ?', [me.user]);
    need(u?.google_hash.equals(vault.hash('google', person.sub)), 'That is a different Google account', 403, 'other-account');
    await withFiles(me.user, null, q => q('DELETE FROM account_users WHERE id = ?', [me.user])); hangUp(l => l.user === me.user); return {};
  }

  const place = (me, item) => `item|${me.user}|${me.package}|${item}`;
  async function push(me, b) {
    need(Array.isArray(b.changes) && b.changes.length && b.changes.length <= L.batch, `Send 1 to ${L.batch} changes`);
    const now = Date.now(), seen = new Set(), list = b.changes.map(c => {
      need(typeof c?.id === 'string' && ITEM.test(c.id) && !seen.has(c.id), 'An item id is wrong or used twice'); seen.add(c.id);
      need(Number.isSafeInteger(c.at) && c.at > 0, 'at must be a time in milliseconds'); need(c.data === null || typeof c.data === 'string', 'data must be text, or null to delete');
      const data = c.data === null ? null : Buffer.from(c.data); need(!data || data.length <= L.item, 'An item is too big', 413, 'item-too-big');
      return { id: c.id, at: Math.min(c.at, now + 60000), data, size: L.extra + (data?.length ?? 0) }; // a clock far ahead must not win for ever
    });
    b.changes = null; // the text isn't needed any more, and saving can take a while
    const out = await db.together(async q => {
      const [u] = await q('SELECT id, data_key FROM account_users WHERE id = ? FOR UPDATE', [me.user]); need(u, 'Sign in again', 401, 'signed-out');
      // Looked up again: it may have been signed out while it was sending. Signing out waits until this is saved, or was first and then this is not.
      need((await q('SELECT 1 FROM account_keys WHERE hash = ? FOR SHARE', [me.hash])).length, 'This device was signed out', 401, 'signed-out');
      await q('INSERT IGNORE INTO sync_spaces (user_id, package_name, epoch) VALUES (?,?,?)', [me.user, me.package, randomBytes(8).toString('hex')]);
      const [s] = await q('SELECT epoch, last, used FROM sync_spaces WHERE user_id = ? AND package_name = ?', [me.user, me.package]);
      if (b.epoch && b.epoch !== s.epoch) return { reset: true, epoch: s.epoch, ...told };
      const old = new Map((await q('SELECT item_id, seq, changed_at, device_id, size FROM sync_items WHERE user_id = ? AND package_name = ? AND item_id IN (?)', [me.user, me.package, list.map(c => c.id)])).map(r => [r.item_id, r]));
      const key = vault.unlock(u.id, u.data_key), rows = [], results = []; let last = Number(s.last), grew = 0, added = false;
      for (const c of list) {
        const o = old.get(c.id);
        if (o && (Number(o.changed_at) > c.at || Number(o.changed_at) === c.at)) { results.push({ id: c.id, kept: !(Number(o.changed_at) === c.at && o.device_id === me.device) }); continue; } // the newer one stays; the same one sent twice is fine
        grew += c.size - (o?.size ?? 0); added ||= !!c.data; results.push({ id: c.id, kept: false });
        rows.push([me.user, me.package, c.id, ++last, c.at, me.device, c.size, c.data && seal(key, place(me, c.id), c.data)]);
      }
      need(grew <= 0 || !added || Number(s.used) + grew <= (spaceOf.get(me.package) ?? L.app), 'This app has no space left in your account', 413, 'full');
      for (const r of rows) await q('INSERT INTO sync_items (user_id, package_name, item_id, seq, changed_at, device_id, size, data) VALUES (?) ON DUPLICATE KEY UPDATE seq = VALUES(seq), changed_at = VALUES(changed_at), device_id = VALUES(device_id), size = VALUES(size), data = VALUES(data)', [r]);
      if (rows.length) {
        await q('UPDATE sync_spaces SET last = ?, used = used + ? WHERE user_id = ? AND package_name = ?', [last, grew, me.user, me.package]);
        await q('UPDATE account_users SET used = used + ? WHERE id = ?', [grew, me.user]);
      }
      return { epoch: s.epoch, last, results, changed: rows.length > 0, ...told };
    });
    if (out.changed) tell(l => l.user === me.user && l.package === me.package && l.device !== me.device, 'changed', { last: out.last });
    delete out.changed; return out;
  }

  async function pull(me, params, res) {
    const after = Number(params.get('after') ?? 0), epoch = params.get('epoch'); need(Number.isSafeInteger(after) && after >= 0, 'after must be a number');
    const [s] = await db.q('SELECT s.epoch, s.last, u.data_key FROM sync_spaces s JOIN account_users u ON u.id = s.user_id WHERE s.user_id = ? AND s.package_name = ?', [me.user, me.package]);
    if (!s) return { epoch: null, last: 0, changes: [], more: false, ...told, ...((epoch || after) && { reset: true }) };
    if ((epoch && epoch !== s.epoch) || after > Number(s.last)) return { reset: true, epoch: s.epoch, last: 0, changes: [], more: false, ...told };
    // Which ones fit is decided from their sizes, so a page never loads more than it sends.
    const sizes = await db.q('SELECT seq, size FROM sync_items WHERE user_id = ? AND package_name = ? AND seq > ? ORDER BY seq LIMIT ?', [me.user, me.package, after, L.batch + 1]);
    let n = 0, total = 0; while (n < Math.min(sizes.length, L.batch) && (n === 0 || total + sizes[n].size <= L.page)) total += sizes[n++].size;
    if (!n) return { epoch: s.epoch, last: after, changes: [], more: false, ...told };
    until(me, total, res, await through(total, me.user, 'sync', L.one, enterWay)); worksOn(res, await enter(total));
    const to = Number(sizes[n - 1].seq), key = vault.unlock(me.user, s.data_key);
    // Sorted here: the database can refuse to sort rows with 4 MB in them.
    const rows = (await db.q('SELECT item_id, seq, changed_at, device_id, data FROM sync_items WHERE user_id = ? AND package_name = ? AND seq > ? AND seq <= ?', [me.user, me.package, after, to])).sort((a, b) => Number(a.seq) - Number(b.seq));
    return { epoch: s.epoch, last: to, more: n < sizes.length, ...told, changes: rows.map(r => ({ id: r.item_id, at: Number(r.changed_at), mine: r.device_id === me.device, data: r.data && open(key, place(me, r.item_id), r.data).toString() })) };
  }

  /** Stays open and says that something changed, never what. Whoever was away asks with the last number it has. */
  function listen(me, params, res) {
    const same = [...listeners].filter(l => l.hash.equals(me.hash)); if (same.length >= L.listeners) { same[0].res.end(); listeners.delete(same[0]); }
    res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-store', 'x-accel-buffering': 'no' }); res.write('event: ready\ndata: {}\n\n');
    const l = { ...me, res }; listeners.add(l); if (params.get('ai') === '1' && me.package !== STORE) { l.ai = 'new'; sayAi(l, ai.stateOf(me.user, me.package)); }
    const beat = setInterval(() => res.write(': still here\n\n'), 25000);
    res.on('close', () => { clearInterval(beat); listeners.delete(l); }); res.on('error', () => {});
  }

  // ---- the door
  /** What is coming in or leaving right now: { who, size, since, moved, stop }. */
  const moving = new Set();
  /**
   * When the way is full and somebody is stuck, one that took longer than `slow` stops and has to come again: of the person who has the most of it, if that is
   * more than `fair` and more than who waits would have. So a phone with a slow line and one big item (they come one at a time) stays, unless it hardly moves.
   */
  const giveWay = setInterval(() => {
    const stuck = enterWay.stuck(); if (!stuck.length) return; const has = new Map(), now = Date.now(); for (const m of moving) has.set(m.who, (has.get(m.who) ?? 0) + m.size);
    const enough = Math.max(L.fair, Math.min(...stuck.map(w => (has.get(w.who) ?? 0) + w.size))), speed = m => m.moved() / (now - m.since) * 1000;
    const go = [...moving].filter(m => now - m.since > L.slow && (has.get(m.who) > enough || speed(m) < L.crawl)).sort((a, b) => has.get(b.who) - has.get(a.who) || speed(a) - speed(b))[0];
    if (go) { moving.delete(go); go.stop(); }
  }, 500); giveWay.unref();
  /** Its place is free again when the answer has left. An app that stops reading loses it after a minute. */
  function until(me, size, res, leave) {
    if (res.destroyed) return leave(); let m;
    res.leaves = () => { if (size <= L.small || res.destroyed) return; const left = () => (res.socket?.bytesWritten ?? 0) - res.writableLength, was = left(); moving.add(m = { who: me.user, size, since: Date.now(), moved: () => left() - was, stop: () => res.destroy() }); };
    res.on('close', () => { moving.delete(m); leave(); }); res.setTimeout(60000, () => res.destroy());
  }
  /** Its place among what is worked on is free as soon as the answer is on its way, however slowly that leaves. */
  function worksOn(res, leave) { if (res.destroyed) return leave(); res.worked = leave; res.on('close', leave); }
  /** All that is sent, at most `max`. `late` says after so many milliseconds and bytes if it has to stop; the rest is then thrown away as it comes. */
  const all = (req, max, late) => new Promise((ok, no) => {
    const from = Date.now(); let parts = [], n = 0; const done = (f, v) => { clearInterval(t); req.off('data', more); parts = null; req.resume(); f(v); };
    const more = p => { n += p.length; if (n > max) done(no, new Refused(413, 'Too much at once', 'too-much')); else parts.push(p); };
    const t = setInterval(() => { if (late?.(Date.now() - from, n)) done(no, new Refused(503, 'It came in too slowly', 'busy')); }, 250); t.unref();
    req.on('data', more); req.on('end', () => { if (parts) done(ok, Buffer.concat(parts)); }); req.on('error', e => { if (parts) done(no, e); }); req.on('close', () => { if (parts) done(no, new Refused(400, 'It was cut off')); });
  });
  async function read(req, max = L.small, late, here = () => {}) {
    need(/^application\/json\b/.test(req.headers['content-type'] ?? ''), 'Send JSON', 415);
    need(!(Number(req.headers['content-length']) > max), 'Too much at once', 413, 'too-much');
    const sent = await all(req, max, late); await here(); let b; try { b = JSON.parse(sent); } catch { throw new Refused(400, 'That is not JSON'); }
    need(b && typeof b === 'object' && !Array.isArray(b), 'Send a JSON object'); return b;
  }
  /** Asks for a place before the first byte is taken in, so what waits stays with whoever sends it. */
  async function readBig(me, req, res) {
    const size = Math.min(L.body, Number(req.headers['content-length'] ?? L.body)); until(me, size, res, await through(size, me.user, 'sync', L.one, enterWay));
    let n = 0, stop = false; const m = { who: me.user, size, since: Date.now(), moved: () => n, stop: () => { stop = true; } }; if (size > L.small) moving.add(m);
    return await read(req, L.body, (ms, now) => { n = now; return stop; }, async () => { moving.delete(m); worksOn(res, await enter(size)); }).finally(() => moving.delete(m));
  }
  /** Boxes for the AI: a place while they come in, and not while their answer is waited for. */
  async function readBox(me, req, max) {
    const size = Math.min(max, Number(req.headers['content-length'] ?? max)); await ai.room(me, size, true); const leave = await through(size, me.user, 'ai', L.oneBoxes, enterBox);
    try { await ai.room(me, size); return await read(req, max, ms => ms > (size > L.small ? L.send : 60000)); } finally { leave(); }
  }
  async function keyFrom(req) {
    const t = /^Bearer (ma_[A-Za-z0-9_-]{43})$/.exec(req.headers.authorization ?? '')?.[1]; need(t, 'Sign in first', 401, 'signed-out');
    const hash = hashToken(t), [k] = await db.q('SELECT k.user_id, k.device_id, k.package_name, d.platform, d.used_at < NOW() - INTERVAL 1 HOUR AS stale FROM account_keys k JOIN account_devices d ON d.id = k.device_id WHERE k.hash = ?', [hash]);
    need(k, 'This device was signed out', 401, 'signed-out'); allow(`key ${hash.toString('hex')}`, 240, 60);
    if (k.stale) await db.q('UPDATE account_devices SET used_at = NOW() WHERE id = ?', [k.device_id]);
    return { user: k.user_id, device: k.device_id, package: k.package_name, platform: k.platform, hash };
  }

  /** Everything under /v1/ai. Gives nothing back when the answer goes out by itself, now or later. */
  async function askAi(me, req, res, path) {
    const at = `${req.method} ${path}`, [, id, what] = /^questions\/([0-9a-f]{32})(?:\/(take|answer))?$/.exec(path) ?? [];
    if (at === 'GET ') return ai.state(me);
    if (at === 'POST work') { ai.answerer(me); const b = await read(req); await ai.choose(me.user); return ai.work(await keyFrom(req), b, res); } // looked up again: signed out while it was sending, it must not stay
    if (at === 'POST apps') { ai.answerer(me); return ai.setApps(me, await read(req)); }
    if (at === 'POST answering') { ai.answerer(me); return ai.pick(me, await read(req)); }
    if (at === 'POST allow') return ai.wants(me);
    if (at === 'POST questions') { ai.asks(me); const b = await readBox(me, req, ai.most.question); return ai.ask(await keyFrom(req), b, res); } // the same
    if (id && !what && req.method === 'GET') return ai.get(me, id, res);
    if (id && !what && req.method === 'DELETE') return ai.cancel(me, id);
    if (what === 'take' && req.method === 'POST') return ai.take(me, id);
    if (what === 'answer' && req.method === 'POST') { ai.expects(me, id); return ai.answer(me, id, await readBox(me, req, ai.most.answer)); }
    throw new Refused(404, 'Not found');
  }
  /** Where it went wrong, without the message: that could have a piece of what somebody asked. */
  const bare = e => { const b = new Error('In the questions for the AI'); b.stack = `${b.message}: ${e?.name} ${e?.code ?? ''}\n${String(e?.stack).split('\n').filter(l => /^\s+at /.test(l)).join('\n')}`; return b; };

  const server = createServer(async (req, res) => {
    res.setHeader('x-content-type-options', 'nosniff'); res.setHeader('content-security-policy', "default-src 'none'; frame-ancestors 'none'");
    const json = (status, body) => { res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' }); res.end(JSON.stringify(body)); res.leaves?.(); res.worked?.(); };
    try {
      const url = new URL(req.url, 'http://x'), [v, a, b, c, d, more] = url.pathname.split('/').filter(Boolean), is = (m, path) => req.method === m && url.pathname === path;
      if (is('GET', '/healthz')) { await db.q('SELECT 1'); return json(200, { ok: true }); }
      const ip = String(req.headers['x-forwarded-for'] ?? '').split(',').pop().trim() || req.socket.remoteAddress; allow(`ip ${ip}`, 600, 60);
      if (is('POST', '/v1/nonce')) { allow(`nonce ${ip}`, 30, 600); need(nonces.size < 10000, 'Busy. Try again in a moment.', 503); const n = randomBytes(24).toString('base64url'); nonces.set(n, Date.now() + 600000); return json(200, { nonce: n }); }
      if (is('POST', '/v1/sign-in')) { allow(`sign-in ${ip}`, 20, 600); return json(200, await signIn(await read(req))); }
      if (v === 'v1' && a === 'files') { const said = await files.answer(req, res, [b, c, d, more].filter(x => x !== undefined), keyFrom, read); return said && json(200, said); }
      need(v === 'v1' && !more && (!c || (a === 'ai' && b === 'questions')), 'Not found', 404);
      const me = await keyFrom(req), store = () => need(me.package === STORE, 'Only My Apps can do that', 403, 'store-only');
      if (is('GET', '/v1/account')) return json(200, await account(me));
      if (is('GET', '/v1/listen')) return listen(me, url.searchParams, res);
      if (is('GET', '/v1/sync')) return json(200, await pull(me, url.searchParams, res));
      if (is('POST', '/v1/sync')) return json(200, await push(me, await readBig(me, req, res)));
      if (is('POST', '/v1/sign-out')) return json(200, await signOut(me));
      if (is('POST', '/v1/sign-out-all')) { store(); return json(200, await signOutAll(me)); }
      if (is('POST', '/v1/apps')) { store(); return json(200, await allowApp(me, await read(req))); }
      if (req.method === 'DELETE' && a === 'apps' && b) { store(); return json(200, await removeApp(me, b)); }
      if (req.method === 'DELETE' && a === 'devices' && b) { store(); return json(200, await removeDevice(me, b)); }
      if (is('POST', '/v1/delete-account')) { store(); allow(`sign-in ${ip}`, 20, 600); return json(200, await removeAccount(me, await read(req))); }
      if (a === 'ai') { const said = await askAi(me, req, res, [b, c, d].filter(Boolean).join('/')); return said && json(200, said); }
      throw new Refused(404, 'Not found');
    } catch (e) {
      if (e === req.errored) return res.destroy(); // they hung up while sending: nothing went wrong here
      if (!(e instanceof Refused)) log(/^\/v1\/ai\b/.test(req.url) ? bare(e) : e);
      if (res.headersSent) return res.destroy();
      // The rest of what was being sent is let through and thrown away; hanging up on it could lose this answer on its way.
      if (!req.complete && !(Number(req.headers['content-length']) <= L.body)) res.setHeader('connection', 'close');
      json(e.status || 500, { error: e instanceof Refused ? e.message : 'Something went wrong on the server', code: e.code && e instanceof Refused ? e.code : undefined });
    }
  });
  server.requestTimeout = 5 * 60000; // 4 MB from a slow phone
  server.on('close', () => { clearInterval(sweep); clearInterval(giveWay); });
  server.ai = ai; server.files = files; // for tests, and to wait for what still comes in
  server.hangUp = () => { ai.stop(); files.stop(); for (const l of listeners) l.res.end(); };
  return server;
}
