// The real server code over a list in memory, plus a second port through which run.py publishes, breaks and slows things.
import { createServer } from 'node:http';
import { readFile, writeFile, mkdtemp } from 'node:fs/promises';
import path from 'node:path'; import { tmpdir } from 'node:os';
import { createApp } from '../../server/app.js'; import { publish } from '../../server/publish.js';
const apps = new Map(), rel = []; let slow = false, offline = false, day = 0;
const db = { ping: async () => 1, apps: async () => [...apps.values()], app: async p => apps.get(p), saveApp: async a => apps.set(a.package, { ...a, package_name: a.package }),
  releases: async pf => rel.filter(r => r.platform === pf).sort((a, b) => b.version_code - a.version_code), latest: async (p, pf) => (await db.releases(pf)).find(r => r.package_name === p),
  addRelease: async r => rel.push({ package_name: r.package, platform: r.platform, file: r.file, version_code: r.versionCode, version_name: r.versionName, notes: r.notes, size: r.size, sha256: r.sha256, cert_sha256: r.cert, min_os: r.minOs, signed_text: r.signed, signature: r.signature, may_text: r.may, may_signature: r.maySignature, created_at: new Date(Date.now() - day * 864e5) }) };
const filesDir = await mkdtemp(path.join(process.argv[2] ?? tmpdir(), 'files-')); const app = createApp({ db, filesDir });
const front = createServer(async (req, res) => {
  if (offline) return req.socket.destroy();
  if (slow && req.url.startsWith('/api/')) await new Promise(r => setTimeout(r, 700));
  if (!slow || !/\.(exe|zip)$/.test(req.url)) return app.emit('request', req, res);
  const [, , p, f] = req.url.split('/'), b = await readFile(path.join(filesDir, p, f)); res.writeHead(200, { 'content-length': b.length });
  const step = Math.ceil(b.length / 40); for (let i = 0; i < b.length && !res.destroyed; i += step) { res.write(b.subarray(i, i + step)); await new Promise(r => setTimeout(r, 60)); } res.end();
});
const control = createServer(async (req, res) => {
  const u = new URL(req.url, 'http://x'), q = Object.fromEntries(u.searchParams), last = () => rel.filter(r => r.package_name === q.p && r.platform === 'windows').at(-1); let out = 'ok';
  try {
    switch (u.pathname) {
      case '/publish': day = Number(q.day ?? 0); out = JSON.stringify(await publish({ db, filesDir, from: q.from })); break;
      case '/slow': slow = true; break; case '/fast': slow = false; break; case '/offline': offline = true; break; case '/online': offline = false; break;
      case '/file': { const f = path.join(filesDir, q.p, last().file); if (q.how === 'restore') { await writeFile(f, await readFile(f + '.good')); break; } const b = await readFile(f); await writeFile(f + '.good', b);
        const bad = Buffer.from(b); bad[b.length >> 1] ^= 1; await writeFile(f, q.how === 'change' ? bad : q.how === 'longer' ? Buffer.concat([b, b]) : b.subarray(0, 100)); break; }
      case '/row': last()[q.k] = q.v.replaceAll('\\n', '\n'); break; case '/read': out = last()[q.k]; break;
      case '/drop': rel.splice(rel.indexOf(last()), 1); break;
      default: res.statusCode = 404;
    }
  } catch (e) { res.statusCode = 400; out = e.message; }
  res.end(out);
});
await new Promise(r => front.listen(0, '127.0.0.1', r)); await new Promise(r => control.listen(0, '127.0.0.1', r));
console.log(JSON.stringify({ server: `http://127.0.0.1:${front.address().port}`, control: `http://127.0.0.1:${control.address().port}` }));
