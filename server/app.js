import { createReadStream } from 'node:fs';
import { readdir, stat } from 'node:fs/promises';
import { createServer } from 'node:http';
import path from 'node:path';
import { pipeline } from 'node:stream/promises';

// This server only lists and serves apps. Publishing happens over SSH: see publish.js.
export const PACKAGE = /^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+$/;
/** What each platform installs. A new platform starts here. */
export const PLATFORMS = { android: ['apk'], windows: ['exe', 'msi', 'zip'] };
const TYPES = { png: 'image/png', apk: 'application/vnd.android.package-archive' };
const FILE = /^(icon\.png|banner\.png|[a-z]+-shot-\d\.png|[a-z]+-\d+\.(apk|exe|msi|zip))$/;
export const STORE_PACKAGE = 'com.arafeh.myapps';

class Refused extends Error { constructor(status, message) { super(message); this.status = status; } }
const need = (ok, message, status = 400) => { if (!ok) throw new Refused(status, message); };
const text = (v, max, name) => { need(typeof v === 'string' && v.length <= max, `${name} must be text of at most ${max} characters`); return v.trim(); };

async function readJson(req, max) {
  const parts = []; let n = 0;
  for await (const c of req) { n += c.length; need(n <= max, 'Too large', 413); parts.push(c); }
  try { return JSON.parse(Buffer.concat(parts).toString('utf8')); } catch { throw new Refused(400, 'Not valid JSON'); }
}

export function createApp({ db, filesDir, log = console.error }) {
  const file = (p, name) => path.join(filesDir, p, name);
  const version = async (p, name) => { try { return Math.round((await stat(file(p, name))).mtimeMs); } catch { return 0; } };

  const platformOf = v => { need(Object.hasOwn(PLATFORMS, v ?? ''), 'platform must be android or windows'); return v; };

  async function listApps(platform) {
    const [apps, releases] = await Promise.all([db.apps(), db.releases(platform)]);
    return (await Promise.all(apps.map(async a => {
      const p = a.package_name, mine = releases.filter(r => r.package_name === p);
      if (!mine.length) return null;
      const url = async name => { const v = await version(p, name); return v ? `/files/${p}/${name}?v=${v}` : null; };
      const shots = (await readdir(path.join(filesDir, p)).catch(() => [])).filter(f => f.startsWith(`${platform}-shot-`) && FILE.test(f)).sort();
      return {
        package: p, name: a.name, tagline: a.tagline, description: a.description, category: a.category, color: a.color,
        icon: await url('icon.png'), banner: await url('banner.png'),
        screenshots: (await Promise.all(shots.map(url))).filter(Boolean),
        releases: mine.map(r => ({ versionCode: r.version_code, versionName: r.version_name, notes: r.notes, size: Number(r.size),
          sha256: r.sha256, minOs: r.min_os, date: new Date(r.created_at).toISOString(), file: `/files/${p}/${r.file}` })),
      };
    }))).filter(Boolean);
  }

  async function sendFile(req, res, p, name) {
    need(PACKAGE.test(p) && FILE.test(name), 'Not found', 404);
    let info; try { info = await stat(file(p, name)); } catch { throw new Refused(404, 'Not found'); }
    const ext = name.split('.').pop(), picture = ext === 'png';
    res.writeHead(200, { 'content-type': TYPES[ext] || 'application/octet-stream', 'content-length': info.size,
      'cache-control': 'private, max-age=31536000, immutable', ...(!picture && { 'content-disposition': `attachment; filename="${p}-${name}"` }) });
    if (req.method === 'HEAD') return res.end();
    await pipeline(createReadStream(file(p, name)), res);
  }

  async function device(req) {
    const b = await readJson(req, 64 * 1024);
    need(/^[0-9a-f-]{36}$/.test(b.id || ''), 'id is missing'); need(Array.isArray(b.installed) && b.installed.length <= 200, 'installed must be a list');
    const installed = b.installed.map(x => { need(PACKAGE.test(x?.package || '') && Number.isInteger(x.versionCode), 'Bad installed app'); return { package: x.package, versionCode: x.versionCode }; });
    await db.saveDevice({ id: b.id, model: text(b.model, 80, 'model'), platform: platformOf(b.platform), os: text(b.os, 40, 'os'), installed });
    return { ok: true };
  }

  return createServer(async (req, res) => {
    const json = (status, body) => { res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' }); res.end(JSON.stringify(body)); };
    try {
      const url = new URL(req.url, 'http://x'), parts = url.pathname.split('/').filter(Boolean), get = req.method === 'GET' || req.method === 'HEAD';
      if (get && url.pathname === '/healthz') { await db.ping(); return json(200, { ok: true }); }
      if (get && url.pathname === '/api/apps') return json(200, { apps: await listApps(platformOf(url.searchParams.get('platform'))) });
      if (get && parts[0] === 'files' && parts.length === 3) return await sendFile(req, res, parts[1], parts[2]);
      if (get && parts[0] === 'get' && parts.length === 2) { // /get/android: the link a new device opens once
        const last = await db.latest(STORE_PACKAGE, platformOf(parts[1])); need(last, 'My Apps is not published yet', 404);
        res.writeHead(302, { location: `/files/${STORE_PACKAGE}/${last.file}` }); return res.end();
      }
      if (req.method === 'POST' && url.pathname === '/api/devices') return json(200, await device(req));
      throw new Refused(404, 'Not found');
    } catch (e) {
      if (!(e instanceof Refused)) log(e);
      if (res.headersSent) return res.destroy();
      res.setHeader('connection', 'close');
      json(e.status || 500, { error: e instanceof Refused ? e.message : 'Something went wrong on the server' });
    }
  });
}
