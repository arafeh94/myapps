import { createReadStream } from 'node:fs';
import { readdir, stat } from 'node:fs/promises';
import { createServer } from 'node:http';
import path from 'node:path';
import { pipeline } from 'node:stream/promises';
import { fileURLToPath } from 'node:url';

// Anyone on the internet can read this server and nobody can write to it. Publishing happens over SSH: see publish.js.
export const PACKAGE = /^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+$/;
/** What each platform installs. url: only a link to the app's own page. A new platform starts here. */
export const PLATFORMS = { android: ['apk'], windows: ['exe', 'zip', 'msi', 'msix', 'url'] };
const TYPES = { png: 'image/png', apk: 'application/vnd.android.package-archive' };
// The web version: a fixed set of files next to this one.
const WEB = fileURLToPath(new URL('./web/', import.meta.url));
const WEB_TYPES = { html: 'text/html; charset=utf-8', css: 'text/css; charset=utf-8', js: 'text/javascript; charset=utf-8', mjs: 'text/javascript; charset=utf-8', svg: 'image/svg+xml', png: 'image/png', woff2: 'font/woff2' };
const WEB_FILE = /^[a-z-]+\.(css|js|mjs|svg|png|woff2)$/;
const SAFE = { 'x-content-type-options': 'nosniff', 'referrer-policy': 'no-referrer',
  'content-security-policy': "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'" };
const FILE = /^(icon\.png|banner\.png|[a-z]+-shot-\d\.png|[a-z]+-\d+\.(apk|exe|zip|msi|msix|url))$/;
export const STORE_PACKAGE = 'com.arafeh.myapps';

class Refused extends Error { constructor(status, message) { super(message); this.status = status; } }
const need = (ok, message, status = 400) => { if (!ok) throw new Refused(status, message); };

export function createApp({ db, filesDir, log = console.error, cacheMs = 0 }) {
  const file = (p, name) => path.join(filesDir, p, name);
  const version = async (p, name) => { try { return Math.round((await stat(file(p, name))).mtimeMs); } catch { return 0; } };

  const platformOf = v => { need(Object.hasOwn(PLATFORMS, v ?? ''), 'platform must be android or windows'); return v; };

  // Many visitors at once become one question to the shared database.
  const lists = new Map();
  function cachedApps(platform) {
    const old = lists.get(platform); if (old && Date.now() - old.at < cacheMs) return old.list;
    const list = listApps(platform); lists.set(platform, { at: Date.now(), list });
    list.catch(() => lists.delete(platform)); return list;
  }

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
          sha256: r.sha256, minOs: r.min_os, date: new Date(r.created_at).toISOString(), file: `/files/${p}/${r.file}`,
          ...(r.signature && { signed: r.signed_text, signature: r.signature }), ...(r.may_signature && { may: r.may_text, maySignature: r.may_signature }) })),
      };
    }))).filter(Boolean);
  }

  async function sendFile(req, res, p, name, wanted) {
    need(PACKAGE.test(p) && FILE.test(name) && (!wanted || PACKAGE.test(wanted)), 'Not found', 404);
    let info; try { info = await stat(file(p, name)); } catch { throw new Refused(404, 'Not found'); }
    const ext = name.split('.').pop(), picture = ext === 'png';
    res.writeHead(200, { 'content-type': TYPES[ext] || 'application/octet-stream', 'content-length': info.size,
      'cache-control': 'public, max-age=31536000, immutable', ...(!picture && { 'content-disposition': `attachment; filename="${wanted ? `MyApps-for-${wanted}.${ext}` : `${p}-${name}`}"` }) });
    if (req.method === 'HEAD') return res.end();
    await pipeline(createReadStream(file(p, name)), res);
  }

  async function sendWeb(req, res, name) {
    let info; try { info = await stat(path.join(WEB, name)); } catch { throw new Refused(404, 'Not found'); }
    const tag = `"${info.size}-${Math.round(info.mtimeMs)}"`, head = { etag: tag, 'cache-control': name.endsWith('.woff2') ? 'public, max-age=604800' : 'no-cache' };
    if (req.headers['if-none-match'] === tag) { res.writeHead(304, head); return res.end(); }
    res.writeHead(200, { ...head, 'content-type': WEB_TYPES[name.split('.').pop()], 'content-length': info.size });
    if (req.method === 'HEAD') return res.end();
    await pipeline(createReadStream(path.join(WEB, name)), res);
  }

  return createServer(async (req, res) => {
    for (const [k, v] of Object.entries(SAFE)) res.setHeader(k, v);
    const json = (status, body) => { res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' }); res.end(JSON.stringify(body)); };
    try {
      const url = new URL(req.url, 'http://x'), parts = url.pathname.split('/').filter(Boolean), get = req.method === 'GET' || req.method === 'HEAD';
      if (get && url.pathname === '/healthz') { await db.ping(); return json(200, { ok: true }); }
      if (get && url.pathname === '/api/apps') return json(200, { apps: await cachedApps(platformOf(url.searchParams.get('platform'))) });
      if (get && (['/', '/get'].includes(url.pathname) || (parts[0] === 'app' && parts.length === 2 && PACKAGE.test(parts[1])))) return await sendWeb(req, res, 'index.html');
      if (get && parts[0] === 'web' && parts.length === 2 && WEB_FILE.test(parts[1])) return await sendWeb(req, res, parts[1]);
      if (get && parts[0] === 'files' && parts.length === 3) return await sendFile(req, res, parts[1], parts[2], url.searchParams.get('for'));
      // /get/android: the link a new device opens once. /get/windows/com.arafeh.crew: the store, which then opens on that app's page: Windows' installer reads it from its own file name.
      if (get && parts[0] === 'get' && (parts.length === 2 || (parts.length === 3 && parts[1] === 'windows' && PACKAGE.test(parts[2])))) {
        const last = await db.latest(STORE_PACKAGE, platformOf(parts[1])); need(last, 'My Apps is not published yet', 404);
        res.writeHead(302, { location: `/files/${STORE_PACKAGE}/${last.file}${parts[2] ? `?for=${parts[2]}` : ''}` }); return res.end();
      }
      throw new Refused(404, 'Not found');
    } catch (e) {
      if (!(e instanceof Refused)) log(e);
      if (res.headersSent) return res.destroy();
      res.setHeader('connection', 'close');
      json(e.status || 500, { error: e instanceof Refused ? e.message : 'Something went wrong on the server' });
    }
  });
}
