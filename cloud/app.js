import { randomBytes } from 'node:crypto';
import { createServer } from 'node:http';
import { Refused, need } from './refused.js';
import { hashToken, newId, newToken, open, seal } from './vault.js';

export const STORE = 'com.arafeh.myapps';
const MB = 1024 * 1024;
export const LIMITS = { person: 100 * MB, item: 512 * 1024, body: 8 * MB, batch: 500, page: 4 * MB, extra: 200, devices: 30, people: 300, listeners: 4 };
const ITEM = /^[A-Za-z0-9_.:-]{1,100}$/;

/** Accounts, devices and sync. The store's own server stays apart and read-only. */
export function createApp({ db, vault, google, apps, limits = {}, log = console.error }) {
  const L = { ...LIMITS, ...limits };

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
  }, 60000); sweep.unref();

  // ---- who is listening right now
  const listeners = new Set();
  const tell = (wanted, event, data) => { for (const l of listeners) if (wanted(l)) l.res.write(`event: ${event}\ndata: ${JSON.stringify(data)}\n\n`); };
  const hangUp = wanted => { for (const l of [...listeners]) if (wanted(l)) { l.res.end('event: signed-out\ndata: {}\n\n'); listeners.delete(l); } };

  // ---- helpers
  const text = (v, max, what) => { need(typeof v === 'string' && v.trim() && v.length <= max, `${what} is missing or too long`); return v.trim(); };
  const profileOf = u => JSON.parse(open(vault.unlock(u.id, u.data_key), `profile|${u.id}`, u.profile));
  const known = p => { need(apps.includes(p), 'Unknown app', 404, 'unknown-app'); return p; };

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
    await q('DELETE FROM account_keys WHERE device_id = ? AND package_name = ?', [device, pkg]);
    await q('INSERT INTO account_keys (hash, user_id, device_id, package_name) VALUES (?,?,?,?)', [hashToken(token), user, device, pkg]);
    return token;
  }

  // ---- what can be asked. `me` is the key that asked: user, device, package
  async function signIn(b) {
    const pkg = known(b.app), d = b.device ?? {}, platform = d.platform; need(['android', 'windows'].includes(platform), 'device.platform must be android or windows');
    const about = { name: text(d.name, 80, 'device.name'), os: text(d.os, 80, 'device.os') }, machine = text(d.machine, 200, 'device.machine'); need(machine.length >= 16, 'device.machine is too short');
    const person = await whoIsIt(b), hash = vault.hash('google', person.sub), profile = Buffer.from(JSON.stringify({ name: person.name, email: person.email }));
    const done = await db.together(async q => {
      let [u] = await q('SELECT * FROM account_users WHERE google_hash = ? FOR UPDATE', [hash]);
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
    return { ...who, used: Number(u.used), limit: L.person,
      devices: devices.map(d => ({ id: d.id, platform: d.platform, ...JSON.parse(open(key, `device|${d.id}`, d.about)), added: d.created_at, seen: d.used_at, thisOne: d.id === me.device })),
      apps: [...new Set([...keys, ...spaces].map(x => x.p))].filter(p => p !== STORE).sort().map(p => ({ package: p, used: Number(spaces.find(s => s.p === p)?.used ?? 0) })) };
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
  async function signOutAll(me) { await db.q('DELETE FROM account_devices WHERE user_id = ?', [me.user]); hangUp(l => l.user === me.user); return {}; }
  async function removeApp(me, pkg) {
    known(pkg); need(pkg !== STORE, 'My Apps can not be removed here');
    await db.together(async q => {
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
    await db.q('DELETE FROM account_users WHERE id = ?', [me.user]); hangUp(l => l.user === me.user); return {};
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
    const out = await db.together(async q => {
      const [u] = await q('SELECT id, data_key, used FROM account_users WHERE id = ? FOR UPDATE', [me.user]); need(u, 'Sign in again', 401, 'signed-out');
      await q('INSERT IGNORE INTO sync_spaces (user_id, package_name, epoch) VALUES (?,?,?)', [me.user, me.package, randomBytes(8).toString('hex')]);
      const [s] = await q('SELECT epoch, last FROM sync_spaces WHERE user_id = ? AND package_name = ?', [me.user, me.package]);
      if (b.epoch && b.epoch !== s.epoch) return { reset: true, epoch: s.epoch };
      const old = new Map((await q('SELECT item_id, seq, changed_at, device_id, size FROM sync_items WHERE user_id = ? AND package_name = ? AND item_id IN (?)', [me.user, me.package, list.map(c => c.id)])).map(r => [r.item_id, r]));
      const key = vault.unlock(u.id, u.data_key), rows = [], results = []; let last = Number(s.last), grew = 0, added = false;
      for (const c of list) {
        const o = old.get(c.id);
        if (o && (Number(o.changed_at) > c.at || Number(o.changed_at) === c.at)) { results.push({ id: c.id, kept: !(Number(o.changed_at) === c.at && o.device_id === me.device) }); continue; } // the newer one stays; the same one sent twice is fine
        grew += c.size - (o?.size ?? 0); added ||= !!c.data; results.push({ id: c.id, kept: false });
        rows.push([me.user, me.package, c.id, ++last, c.at, me.device, c.size, c.data && seal(key, place(me, c.id), c.data)]);
      }
      need(grew <= 0 || !added || Number(u.used) + grew <= L.person, 'Your account is full', 413, 'full');
      for (const r of rows) await q('INSERT INTO sync_items (user_id, package_name, item_id, seq, changed_at, device_id, size, data) VALUES (?) ON DUPLICATE KEY UPDATE seq = VALUES(seq), changed_at = VALUES(changed_at), device_id = VALUES(device_id), size = VALUES(size), data = VALUES(data)', [r]);
      if (rows.length) {
        await q('UPDATE sync_spaces SET last = ?, used = used + ? WHERE user_id = ? AND package_name = ?', [last, grew, me.user, me.package]);
        await q('UPDATE account_users SET used = used + ? WHERE id = ?', [grew, me.user]);
      }
      return { epoch: s.epoch, last, results, changed: rows.length > 0 };
    });
    if (out.changed) tell(l => l.user === me.user && l.package === me.package && l.device !== me.device, 'changed', { last: out.last });
    delete out.changed; return out;
  }

  async function pull(me, params) {
    const after = Number(params.get('after') ?? 0), epoch = params.get('epoch'); need(Number.isSafeInteger(after) && after >= 0, 'after must be a number');
    const [s] = await db.q('SELECT s.epoch, s.last, u.data_key FROM sync_spaces s JOIN account_users u ON u.id = s.user_id WHERE s.user_id = ? AND s.package_name = ?', [me.user, me.package]);
    if (!s) return { epoch: null, last: 0, changes: [], more: false, ...((epoch || after) && { reset: true }) };
    if ((epoch && epoch !== s.epoch) || after > Number(s.last)) return { reset: true, epoch: s.epoch, last: 0, changes: [], more: false };
    // Which ones fit is decided from their sizes, so a page never loads more than it sends.
    const sizes = await db.q('SELECT seq, size FROM sync_items WHERE user_id = ? AND package_name = ? AND seq > ? ORDER BY seq LIMIT ?', [me.user, me.package, after, L.batch + 1]);
    let n = 0, total = 0; while (n < Math.min(sizes.length, L.batch) && (n === 0 || total + sizes[n].size <= L.page)) total += sizes[n++].size;
    if (!n) return { epoch: s.epoch, last: after, changes: [], more: false };
    const to = Number(sizes[n - 1].seq), key = vault.unlock(me.user, s.data_key);
    const rows = await db.q('SELECT item_id, changed_at, device_id, data FROM sync_items WHERE user_id = ? AND package_name = ? AND seq > ? AND seq <= ? ORDER BY seq', [me.user, me.package, after, to]);
    return { epoch: s.epoch, last: to, more: n < sizes.length, changes: rows.map(r => ({ id: r.item_id, at: Number(r.changed_at), mine: r.device_id === me.device, data: r.data && open(key, place(me, r.item_id), r.data).toString() })) };
  }

  /** Stays open and says that something changed, never what. Whoever was away asks with the last number it has. */
  function listen(me, req, res) {
    const same = [...listeners].filter(l => l.hash.equals(me.hash)); if (same.length >= L.listeners) { same[0].res.end(); listeners.delete(same[0]); }
    res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-store', 'x-accel-buffering': 'no' }); res.write('event: ready\ndata: {}\n\n');
    const l = { ...me, res }; listeners.add(l);
    const beat = setInterval(() => res.write(': still here\n\n'), 25000);
    res.on('close', () => { clearInterval(beat); listeners.delete(l); }); res.on('error', () => {});
  }

  // ---- the door
  async function read(req) {
    need(/^application\/json\b/.test(req.headers['content-type'] ?? ''), 'Send JSON', 415);
    const parts = []; let n = 0; for await (const p of req) { n += p.length; need(n <= L.body, 'Too much at once', 413, 'too-much'); parts.push(p); }
    let b; try { b = JSON.parse(Buffer.concat(parts)); } catch { throw new Refused(400, 'That is not JSON'); }
    need(b && typeof b === 'object' && !Array.isArray(b), 'Send a JSON object'); return b;
  }
  async function keyFrom(req) {
    const t = /^Bearer (ma_[A-Za-z0-9_-]{43})$/.exec(req.headers.authorization ?? '')?.[1]; need(t, 'Sign in first', 401, 'signed-out');
    const hash = hashToken(t), [k] = await db.q('SELECT k.user_id, k.device_id, k.package_name, d.used_at < NOW() - INTERVAL 1 HOUR AS stale FROM account_keys k JOIN account_devices d ON d.id = k.device_id WHERE k.hash = ?', [hash]);
    need(k, 'This device was signed out', 401, 'signed-out'); allow(`key ${hash.toString('hex')}`, 240, 60);
    if (k.stale) await db.q('UPDATE account_devices SET used_at = NOW() WHERE id = ?', [k.device_id]);
    return { user: k.user_id, device: k.device_id, package: k.package_name, hash };
  }

  const server = createServer(async (req, res) => {
    res.setHeader('x-content-type-options', 'nosniff'); res.setHeader('content-security-policy', "default-src 'none'; frame-ancestors 'none'");
    const json = (status, body) => { res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' }); res.end(JSON.stringify(body)); };
    try {
      const url = new URL(req.url, 'http://x'), [v, a, b, more] = url.pathname.split('/').filter(Boolean), is = (m, path) => req.method === m && url.pathname === path;
      if (is('GET', '/healthz')) { await db.q('SELECT 1'); return json(200, { ok: true }); }
      const ip = String(req.headers['x-forwarded-for'] ?? '').split(',').pop().trim() || req.socket.remoteAddress; allow(`ip ${ip}`, 600, 60);
      if (is('POST', '/v1/nonce')) { allow(`nonce ${ip}`, 30, 600); need(nonces.size < 10000, 'Busy. Try again in a moment.', 503); const n = randomBytes(24).toString('base64url'); nonces.set(n, Date.now() + 600000); return json(200, { nonce: n }); }
      if (is('POST', '/v1/sign-in')) { allow(`sign-in ${ip}`, 20, 600); return json(200, await signIn(await read(req))); }
      need(v === 'v1' && !more, 'Not found', 404);
      const me = await keyFrom(req), store = () => need(me.package === STORE, 'Only My Apps can do that', 403, 'store-only');
      if (is('GET', '/v1/account')) return json(200, await account(me));
      if (is('GET', '/v1/listen')) return listen(me, req, res);
      if (is('GET', '/v1/sync')) return json(200, await pull(me, url.searchParams));
      if (is('POST', '/v1/sync')) return json(200, await push(me, await read(req)));
      if (is('POST', '/v1/sign-out')) return json(200, await signOut(me));
      if (is('POST', '/v1/sign-out-all')) { store(); return json(200, await signOutAll(me)); }
      if (is('POST', '/v1/apps')) { store(); return json(200, await allowApp(me, await read(req))); }
      if (req.method === 'DELETE' && a === 'apps' && b) { store(); return json(200, await removeApp(me, b)); }
      if (req.method === 'DELETE' && a === 'devices' && b) { store(); return json(200, await removeDevice(me, b)); }
      if (is('POST', '/v1/delete-account')) { store(); allow(`sign-in ${ip}`, 20, 600); return json(200, await removeAccount(me, await read(req))); }
      throw new Refused(404, 'Not found');
    } catch (e) {
      if (!(e instanceof Refused)) log(e);
      if (res.headersSent) return res.destroy();
      if (!req.complete) res.setHeader('connection', 'close');
      json(e.status || 500, { error: e instanceof Refused ? e.message : 'Something went wrong on the server', code: e.code && e instanceof Refused ? e.code : undefined });
    }
  });
  server.requestTimeout = 60000; server.on('close', () => clearInterval(sweep));
  server.hangUp = () => { for (const l of listeners) l.res.end(); };
  return server;
}
