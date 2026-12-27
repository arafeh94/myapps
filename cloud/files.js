import { randomBytes } from 'node:crypto';
import { constants, open as openFile, readdir, rm, statfs, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { Refused, need } from './refused.js';
import { hashToken, newId, open, seal } from './vault.js';

const KB = 1024, MB = 1024 * KB, GB = 1024 * MB, SECOND = 1000, HOUR = 3600 * SECOND, DAY = 24 * HOUR;
/** docs/files.md, "Limits". */
export const FILES = { biggest: 4 * GB, many: 500, total: 60 * GB, fair: 1 / 10, free: 20 * GB, part: 8 * MB, up: 2, upAll: 40, down: 3, downAll: 60, sent: 30 * GB, got: 60 * GB, ticket: 900 * SECOND, tickets: 50, fresh: 200, quiet: 60 * SECOND, unfinished: DAY, days: 7, sweep: 600 * SECOND };
/** A file is kept in pieces, each locked by itself, so any part of it can be read, and never more than one is in memory. */
export const PIECE = 64 * KB, LOCKED = PIECE + 29;
const ID = /^[0-9a-f]{32}$/, TYPE = /^[a-z0-9][a-z0-9.+-]{0,63}\/[a-z0-9][a-z0-9.+-]{0,63}$/;
const gone = () => new Refused(404, 'No such file', 'gone');
/** Only plain letters change: others that look like them stay other letters. */
const plain = address => address.trim().replace(/[A-Z]/g, c => c.toLowerCase());
const OFF = [503, 'Files are off right now', 'files-off'];

/**
 * A private store for files with an end date. `spaces`: how many bytes each app may keep for one person. `biggest`: the most for one file, for apps with less than FILES.biggest. `dir`: a folder of its own.
 * `people`: who may use it, as Google addresses with commas between them; `*` is everybody, nothing is nobody. From the settings of the server, never from here.
 * Rows in the database come first and go first: a file on the disk without a row is thrown away.
 */
export function createFiles({ db, vault, dir, spaces, biggest = new Map(), people, allow, log, limits = {} }) {
  const L = { ...FILES, ...limits }, onDisk = name => path.join(dir, name); let on = false, tables = false;

  // ---- on and off: accounts and sync go on without it
  async function turnOn() {
    if (!dir) return;
    if (!tables) { await db.run('files.sql'); tables = true; }
    const probe = onDisk('probe'); await writeFile(probe, 'x'); await rm(probe); on = true;
  }

  // ---- tickets: in memory only. After a restart the SDK asks for new ones
  const tickets = new Map();
  function giveTicket(me, id, way) {
    const now = Date.now(), mine = []; for (const [h, t] of tickets) if (t.ends <= now) tickets.delete(h); else if (t.user === me.user) mine.push(h);
    while (mine.length >= L.tickets) tickets.delete(mine.shift());
    const ticket = `mf_${randomBytes(32).toString('base64url')}`;
    tickets.set(hashToken(ticket).toString('hex'), { user: me.user, device: me.device, package: me.package, key: me.hash, id, way, ends: now + L.ticket }); return ticket;
  }
  function ticketFrom(req, id, way) {
    const given = /^Bearer (mf_[A-Za-z0-9_-]{43})$/.exec(req.headers.authorization ?? '')?.[1], t = given && tickets.get(hashToken(given).toString('hex'));
    need(t && t.id === id && t.way === way && t.ends > Date.now(), 'Ask for a new ticket', 401, 'ticket'); return t;
  }

  // ---- rows. `me` is a key or a ticket: user and package
  const COLUMNS = 'f.*, u.data_key', FROM = 'files_items f JOIN account_users u ON u.id = f.user_id', MINE = 'f.user_id = ? AND f.package_name = ?';
  const read = r => r && { user: r.user_id, package: r.package_name, id: r.file_id, disk: r.disk, size: Number(r.size), received: Number(r.received), days: r.days, done: !!r.done, made: Number(r.made), ends: Number(r.ends), secret: r.secret, dataKey: r.data_key };
  /** With a ticket: only while the key that asked for it is still good. */
  async function find(me, id, key) {
    const [r] = await db.q(`SELECT ${COLUMNS} FROM ${FROM} WHERE ${MINE} AND f.file_id = ? AND f.ends > ?${key ? ' AND EXISTS (SELECT 1 FROM account_keys k WHERE k.hash = ?)' : ''}`, [me.user, me.package, id, Date.now(), ...(key ? [key] : [])]);
    if (!r) throw gone(); return read(r);
  }
  const secretPlace = f => `file|${f.user}|${f.package}|${f.disk}`, piecePlace = (f, i) => `piece|${f.user}|${f.package}|${f.disk}|${f.size}|${i}`;
  const secretOf = (f, dataKey = vault.unlock(f.user, f.dataKey)) => { const s = JSON.parse(open(dataKey, secretPlace(f), f.secret)); return { key: Buffer.from(s.key, 'base64'), type: s.type }; };
  const view = (f, type) => ({ id: f.id, size: f.size, type, received: f.received, done: f.done, until: f.ends });
  /** How much a file takes on the disk when `n` bytes of it are there. */
  const locked = n => n + Math.ceil(n / PIECE) * (LOCKED - PIECE);

  // ---- what one person sends and gets in a day. In memory while it runs, so many at once can't pass the limit
  const days = new Map();
  async function dayOf(user) {
    const day = Math.floor(Date.now() / DAY); let d = days.get(user);
    if (d?.day !== day) {
      d = { day, sent: 0, got: 0 }; days.set(user, d);
      d.ready = db.q('SELECT sent, got FROM files_days WHERE user_id = ? AND day = ?', [user, day]).then(([r]) => { if (r) { d.sent += Number(r.sent); d.got += Number(r.got); } });
      d.ready.catch(() => { if (days.get(user) === d) days.delete(user); });
    }
    await d.ready; return d;
  }
  const count = async (user, sent, got) => sent + got > 0 && db.q('INSERT IGNORE INTO files_days (user_id, sent, got, day) VALUES (?,?,?,?) ON DUPLICATE KEY UPDATE sent = IF(day = VALUES(day), sent, 0) + VALUES(sent), got = IF(day = VALUES(day), got, 0) + VALUES(got), day = VALUES(day)', [user, sent, got, Math.floor(Date.now() / DAY)]);

  // ---- room for everybody
  let kept = { at: 0, bytes: 0 };
  async function room(bytes) {
    if (Date.now() - kept.at > 5 * SECOND) kept = { at: Date.now(), bytes: Number((await db.q('SELECT COALESCE(SUM(received), 0) n FROM files_items'))[0].n) };
    const disk = await statfs(dir); need(kept.bytes + bytes <= L.total && disk.bavail * disk.bsize - bytes >= L.free, 'The server has no room right now', 503, 'server-full');
  }

  // ---- what moves right now
  const moving = new Set();
  /** Takes a place. The same file again, sent by anybody or got by the same device, ends the one before it: that one is a connection that broke. */
  async function enter(me, id, way, cut) {
    const same = m => m.way === way && m.user === me.user && m.package === me.package && m.id === id && (way === 'put' || m.device === me.device);
    for (let old; (old = [...moving].find(same));) { old.cut(); await old.over; }
    const all = [...moving].filter(m => m.way === way), put = way === 'put';
    need(all.filter(m => m.user === me.user).length < (put ? L.up : L.down), 'Too many files at once', 429, 'too-many'); need(all.length < (put ? L.upAll : L.downAll), 'Busy. Try again in a moment.', 503, 'busy');
    const m = { user: me.user, device: me.device, package: me.package, id, way, stopped: false, cut() { m.stopped = true; cut(); } };
    let left; m.over = new Promise(r => { left = r; }); m.leave = () => { clearTimeout(m.timer); moving.delete(m); left(); };
    m.alive = () => { clearTimeout(m.timer); m.timer = setTimeout(m.cut, L.quiet); }; m.alive(); moving.add(m); return m;
  }
  const cutAll = wanted => { for (const m of [...moving]) if (wanted(m)) m.cut(); };
  /** Takes them off the disk; their rows are gone already. One that can't be removed now goes with the next sweep. */
  async function drop(files, but) {
    for (const f of files) { cutAll(m => m !== but && m.user === f.user && m.package === f.package && m.id === f.id); await rm(onDisk(f.disk), { force: true }).catch(log); }
    if (files.length) kept.at = 0;
  }
  async function remove(f, but) { const r = await db.q('DELETE FROM files_items WHERE disk = ?', [f.disk]); await drop([f], but); return r.affectedRows > 0; }
  /** `m` found it, and still has to say so. Nothing is wrong when it was taken away meanwhile. */
  const damaged = async (f, m) => { if (await remove(f, m)) log(new Error('A file is damaged or cut, and was removed')); };

  // ---- what an app asks, with its key
  const mayMove = async (me, sent, got) => { const d = await dayOf(me.user); need(d.sent + sent <= L.sent && d.got + got <= L.got, 'Enough for today', 429, 'day-full'); };
  /** Said before anything is sent, so nobody sends 8 MB to hear a no. */
  async function mayPut(me, f) { const next = Math.min(L.part, f.size - f.received); await mayMove(me, next, 0); await room(next); }
  let chosen; const letIn = list => { chosen = new Set(String(list ?? '').split(/[\s,;]+/).map(plain).filter(Boolean)); }; letIn(people); const forAll = () => chosen.has('*');
  const NO = [403, 'no-files'];
  /** For every new ticket: the address that Google last said is really this person's. An account without one is on no list. */
  async function mayUse(me) {
    need(spaces.get(me.package) > 0, 'This app has no space for files', ...NO); if (forAll()) return;
    const [u] = chosen.size ? await db.q('SELECT id, data_key, profile FROM account_users WHERE id = ?', [me.user]) : [];
    need(u && chosen.has(plain(JSON.parse(open(vault.unlock(u.id, u.data_key), `profile|${u.id}`, u.profile)).email)), 'Files is not open to this account', ...NO);
  }
  /** When it is open to everybody, nobody gets more than a fair part of it, in all apps together. */
  async function spaceOf(me, q = db.q) {
    const n = spaces.get(me.package) ?? 0; if (!forAll()) return n;
    const [r] = await q('SELECT COALESCE(SUM(size), 0) n FROM files_items WHERE user_id = ? AND package_name <> ? AND ends > ?', [me.user, me.package, Date.now()]); return Math.max(0, Math.min(n, Math.floor(L.total * L.fair) - Number(r.n)));
  }

  const mostOf = me => Math.min(L.biggest, biggest.get(me.package) ?? Infinity);

  async function create(me, b) {
    need(typeof b.id === 'string' && ID.test(b.id), 'id must be 32 hex digits'); need(Number.isSafeInteger(b.size) && b.size > 0, 'size must be a number of bytes');
    need(typeof b.type === 'string' && TYPE.test(b.type), 'type must be like video/mp4'); need(Number.isInteger(b.days) && b.days >= 1 && b.days <= L.days, `days must be 1 to ${L.days}`);
    need(b.size <= Math.min(L.biggest, spaces.get(me.package), forAll() ? L.total * L.fair : Infinity), 'This file is too big', 413, 'file-too-big'); allow(`files ${me.user}`, L.fresh, 600); await mayPut(me, { size: b.size, received: 0 });
    const { f, out } = await db.together(async q => {
      const [u] = await q('SELECT data_key FROM account_users WHERE id = ? FOR UPDATE', [me.user]), now = Date.now(), out = [];
      need(u && (await q('SELECT 1 FROM account_keys WHERE hash = ?', [me.hash])).length, 'This device was signed out', 401, 'signed-out');
      const take = async r => { await q('DELETE FROM files_items WHERE disk = ?', [r.disk]); out.push({ ...r, ended: r.ends <= now }); };
      let rows = (await q(`SELECT ${COLUMNS} FROM ${FROM} WHERE ${MINE} ORDER BY f.made, f.file_id`, [me.user, me.package])).map(read);
      for (const r of rows) if (r.ends <= now) await take(r); rows = rows.filter(r => r.ends > now);
      const same = rows.find(r => r.id === b.id); if (same) { need(same.size === b.size && same.days === b.days && secretOf(same).type === b.type, 'This id is used', 409, 'id-used'); return { f: same, out }; } // also one that is bigger than new ones may be now
      need(b.size <= mostOf(me), 'This file is too big', 413, 'file-too-big');
      const space = await spaceOf(me, q); let used = rows.reduce((n, r) => n + r.size, 0), many = rows.length; const old = rows.filter(r => r.done);
      while (used + b.size > space || many >= L.many) { const r = old.shift(); need(r, 'Other files take the space', 413, 'full'); await take(r); used -= r.size; many--; }
      const f = { user: me.user, package: me.package, id: b.id, disk: newId(), size: b.size, received: 0, days: b.days, done: false, made: now, ends: now + L.unfinished, dataKey: u.data_key };
      f.secret = seal(vault.unlock(me.user, u.data_key), secretPlace(f), Buffer.from(JSON.stringify({ key: randomBytes(32).toString('base64'), type: b.type })));
      await q('INSERT INTO files_items (user_id, package_name, file_id, disk, size, days, made, ends, secret) VALUES (?)', [[f.user, f.package, f.id, f.disk, f.size, f.days, f.made, f.ends, f.secret]]); return { f, out };
    });
    await drop(out); return { file: view(f, b.type), removed: out.filter(r => !r.ended).map(r => r.id), ...(!f.done && { ticket: giveTicket(me, f.id, 'put'), part: L.part }) };
  }
  async function goOn(me, id) {
    const f = await find(me, id), file = view(f, secretOf(f).type); if (f.done) return { file }; await mayPut(me, f); return { file, ticket: giveTicket(me, id, 'put'), part: L.part };
  }
  async function fetchIt(me, id) {
    const f = await find(me, id); need(f.done, 'It is not all there yet', 409, 'not-ready'); await mayMove(me, 0, 1); return { file: view(f, secretOf(f).type), ticket: giveTicket(me, id, 'get') };
  }
  async function takeAway(me, id) { const f = await find(me, id).catch(e => { if (e.code !== 'gone') throw e; }); if (f) await remove(f); return {}; }
  async function list(me) {
    const limit = await spaceOf(me), rows = (await db.q(`SELECT ${COLUMNS} FROM ${FROM} WHERE ${MINE} AND f.ends > ?`, [me.user, me.package, Date.now()])).map(read).sort((a, b) => b.made - a.made), key = rows.length && vault.unlock(me.user, rows[0].dataKey);
    return { used: rows.reduce((n, f) => n + f.size, 0), limit, biggest: Math.min(mostOf(me), limit), days: L.days, files: rows.map(f => view(f, secretOf(f, key).type)) };
  }

  // ---- the bytes, with a ticket
  const number = v => /^\d{1,15}$/.test(v ?? '') ? Number(v) : NaN;
  async function put(req, id) {
    const t = ticketFrom(req, id, 'put'), length = number(req.headers['content-length']), from = number(req.headers['upload-offset']); allow(`put ${t.user}`, 240, 60);
    need(length > 0, 'Say how much comes, with Content-Length', 411); need(length <= L.part, 'Send less at once', 413, 'too-much'); need(from >= 0, 'Upload-Offset is missing');
    const m = await enter(t, id, 'put', () => req.destroy()); let f, file, came = 0, saved = 0, wrong;
    try {
      f = await find(t, id, t.key); need(!f.done && f.received === from && from + length <= f.size, 'It goes on somewhere else', 409, 'offset'); await mayMove(t, length, 0); await room(length);
      const { key, type } = secretOf(f), day = await dayOf(t.user); let i = from / PIECE, n = 0; const piece = Buffer.allocUnsafe(PIECE);
      file = await openFile(onDisk(f.disk), constants.O_RDWR | constants.O_CREAT, 0o600);
      if ((await file.stat()).size < locked(from)) { await damaged(f, m); throw gone(); }
      const write = async () => { const sealed = seal(key, piecePlace(f, i), piece.subarray(0, n)); await writeAll(file, sealed, i * LOCKED); saved += n; i++; n = 0; };
      try {
        for await (const p of req.iterator({ destroyOnReturn: false })) {
          m.alive(); came += p.length; day.sent += p.length;
          for (let at = 0; at < p.length;) { const c = p.copy(piece, n, at); n += c; at += c; if (n === PIECE) await write(); }
          if (m.stopped) break;
        }
        if (n && from + saved + n === f.size) await write();
      } catch (e) { wrong = e; }
      if (saved) { // also what came before a break. First on the disk, then in the row
        await file.datasync(); const received = from + saved, done = received === f.size, ends = done ? Date.now() + f.days * DAY : f.ends;
        const r = await db.q('UPDATE files_items SET received = ?, done = ?, ends = ? WHERE disk = ? AND received = ? AND EXISTS (SELECT 1 FROM account_keys k WHERE k.hash = ?)', [received, done, ends, f.disk, from, t.key]);
        if (!r.affectedRows) { // taken away meanwhile, or signed out: then nothing of this part counts
          if ((await db.q('SELECT 1 FROM files_items WHERE disk = ?', [f.disk])).length) throw new Refused(401, 'This device was signed out', 'ticket'); await drop([f], m); throw gone();
        } Object.assign(f, { received, done, ends });
      }
      if (!req.complete && (req.destroyed || m.stopped)) return null; // nobody listens any more
      if (wrong) throw wrong; return { file: view(f, type) };
    } catch (e) { if (e.code !== 'ENOSPC') throw e; log(e); throw new Refused(503, 'The server has no room right now', 'server-full');
    } finally { await file?.close().catch(log); await count(t.user, came, 0).catch(log); m.leave(); }
  }
  async function writeAll(file, data, at) { for (let n = 0; n < data.length;) n += (await file.write(data, n, data.length - n, at + n)).bytesWritten; }

  async function get(req, res, id) {
    const t = ticketFrom(req, id, 'get'); allow(`get ${t.user}`, 240, 60); const m = await enter(t, id, 'get', () => res.destroy()); let f, file, went = 0;
    try {
      f = await find(t, id, t.key); need(f.done, 'It is not all there yet', 409, 'not-ready'); await mayMove(t, 0, 1);
      const asked = req.headers.range, [, a, b] = /^bytes=(\d{1,15})-(\d{0,15})$/.exec(asked ?? '') ?? [], from = asked ? Number(a) : 0, to = Math.min(b ? Number(b) : Infinity, f.size - 1);
      if (!(from <= to)) { res.setHeader('content-range', `bytes */${f.size}`); throw new Refused(416, 'There is nothing there', 'range'); }
      const { key } = secretOf(f), day = await dayOf(t.user), sealed = Buffer.allocUnsafe(LOCKED); const missing = e => { if (e.code !== 'ENOENT') throw e; };
      file = await openFile(onDisk(f.disk), 'r').catch(missing); if (!file || (await file.stat()).size !== locked(f.size)) { await damaged(f, m); throw gone(); }
      for (let i = Math.floor(from / PIECE); i * PIECE <= to; i++) {
        const size = Math.min(PIECE, f.size - i * PIECE) + LOCKED - PIECE; let n = 0, r; while (n < size && (r = (await file.read(sealed, n, size - n, i * LOCKED + n)).bytesRead)) n += r;
        let piece; try { piece = open(key, piecePlace(f, i), sealed.subarray(0, n)); } catch { await damaged(f, m); if (res.headersSent) { res.destroy(); return; } throw gone(); }
        if (m.stopped || res.destroyed || f.ends <= Date.now() || day.got >= L.got) { res.destroy(); return; }
        if (!res.headersSent) res.writeHead(asked ? 206 : 200, { 'content-type': 'application/octet-stream', 'content-disposition': 'attachment', 'cache-control': 'no-store', 'accept-ranges': 'bytes', 'content-length': to - from + 1, ...(asked && { 'content-range': `bytes ${from}-${to}/${f.size}` }) });
        piece = piece.subarray(Math.max(0, from - i * PIECE), to + 1 - i * PIECE); went += piece.length; day.got += piece.length;
        if (!res.write(piece)) await left(res, 'drain'); m.alive();
      }
      res.end(); await left(res, 'finish');
    } finally { await file?.close().catch(log); await count(t.user, 0, went).catch(log); m.leave(); }
  }
  /** Until it left, or the other end went away, or `quiet` cut it. */
  const left = (res, event) => new Promise(ok => { if (res.destroyed || (event === 'finish' && res.writableFinished)) return ok(); const end = () => { res.off(event, end); res.off('close', end); ok(); }; res.on(event, end); res.on('close', end); });

  // ---- everything that ended
  let sweeping = null;
  const sweep = () => sweeping ??= (async () => {
    if (!on) await turnOn(); if (!on) return;
    for (const r of await db.q('SELECT user_id, package_name, file_id, disk FROM files_items WHERE ends <= ?', [Date.now()]))
      if ((await db.q('DELETE FROM files_items WHERE disk = ? AND ends <= ?', [r.disk, Date.now()])).affectedRows) await drop([{ user: r.user_id, package: r.package_name, id: r.file_id, disk: r.disk }]);
    const there = (await readdir(dir)).filter(n => ID.test(n)), known = new Set((await db.q('SELECT disk FROM files_items')).map(r => r.disk)); // in this order: a file is made after its row
    for (const n of there) if (!known.has(n)) await rm(onDisk(n), { force: true }).catch(log);
    const day = Math.floor(Date.now() / DAY); for (const [u, d] of days) if (d.day !== day) days.delete(u);
  })().catch(e => { log(new Error(`Files${on ? '' : ' are off'}: ${e.message}`)); }).finally(() => { sweeping = null; });
  const timer = setInterval(sweep, L.sweep); timer.unref(); const ready = sweep();

  return {
    ready, sweep,
    /** Everything under /v1/files. Gives nothing back when the answer went out by itself. */
    async answer(req, res, [id, what, more], keyFrom, readBody) {
      need(!more && (id === undefined || ID.test(id)), 'Not found', 404); const at = `${req.method} ${id ? 'id' : ''}/${what ?? ''}`;
      if (at === 'PUT id/data' || at === 'GET id/data') { need(on, OFF[1], OFF[0], OFF[2]); return req.method === 'PUT' ? put(req, id) : get(req, res, id); }
      const does = { 'POST /': create, 'GET /': list, 'POST id/put': goOn, 'POST id/get': fetchIt, 'POST id/delete': takeAway }[at]; need(does, 'Not found', 404);
      const me = await keyFrom(req); need(on, OFF[1], OFF[0], OFF[2]); if (does !== takeAway) await mayUse(me); if (does === list) return list(me); const b = await readBody(req); return does(await keyFrom(req), id ?? b); // looked up again: it may have been signed out while it was sending
    },
    /** Somebody was signed out: `wanted` says for a { user, device, package } if it is one of them. */
    hangUp(wanted) { for (const [h, t] of tickets) if (wanted(t)) tickets.delete(h); cutAll(wanted); },
    /** Inside a transaction, together with what signs them out: a person's files, of one app or of all. Give the answer to `drop` afterwards. */
    async clear(q, user, pkg) {
      if (!tables) return []; await q('SELECT id FROM account_users WHERE id = ? FOR UPDATE', [user]); const which = `user_id = ?${pkg ? ' AND package_name = ?' : ''}`, args = pkg ? [user, pkg] : [user];
      const rows = (await q(`SELECT * FROM files_items WHERE ${which}`, args)).map(read); if (rows.length) await q(`DELETE FROM files_items WHERE ${which}`, args); return rows;
    },
    drop,
    /** The server stops: what came in so far is still written down. */
    stop() { clearInterval(timer); cutAll(() => true); }, idle: () => Promise.all([sweeping, ...[...moving].map(m => m.over)]),
    /** For tests. */
    spaces, biggest, letIn,
    get now() { return { on, moving: moving.size, tickets: tickets.size }; },
  };
}
