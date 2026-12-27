// Runs on the server, started over SSH by tools/publish.py:  node publish.js <folder>
// The folder holds manifest.json, the app itself (app.apk, app.exe, app.zip ...), and optionally icon.png, banner.png
// and shot-0.png ... shot-9.png, which belong to the platform being published.
import { createHash } from 'node:crypto';
import { createReadStream } from 'node:fs';
import { copyFile, mkdir, readdir, readFile, rename, rm, stat } from 'node:fs/promises';
import path from 'node:path';
import { pipeline } from 'node:stream/promises';
import { pathToFileURL } from 'node:url';
import { PACKAGE, PLATFORMS } from './app.js';

const need = (ok, message) => { if (!ok) throw new Error(message); };
const text = (v, max, name) => { need(typeof v === 'string' && v.length <= max, `${name} must be text of at most ${max} characters`); return v.trim(); };
const exists = async f => { try { return (await stat(f)).isFile(); } catch { return false; } };

export async function publish({ db, filesDir, from }) {
  const m = JSON.parse(await readFile(path.join(from, 'manifest.json'), 'utf8')), p = m.package;
  need(typeof p === 'string' && p.length <= 190 && PACKAGE.test(p), 'package is missing or not valid');
  const name = text(m.name, 80, 'name'); need(name, 'name is missing');
  need(/^#[0-9a-fA-F]{6}$/.test(m.color || ''), 'color must look like #2B2F47');
  need(['Games', 'Tools'].includes(m.category), 'category must be Games or Tools');
  need(Number.isInteger(m.versionCode) && m.versionCode > 0, 'versionCode is missing');
  need(Object.hasOwn(PLATFORMS, m.platform ?? ''), 'platform must be android or windows');
  need(PLATFORMS[m.platform].includes(m.ext), `${m.platform} apps are ${PLATFORMS[m.platform].join(', ')} files`);
  need(Number.isInteger(m.minOs), 'minOs is missing');
  need(/^[0-9a-f]{64}$/.test(m.cert || ''), 'cert is missing');
  // Windows has no signature of its own that we can rely on, so the app checks this one. The server only passes it on.
  if (m.platform === 'windows') {
    need(/^[A-Za-z0-9+/]{100,1000}={0,2}$/.test(m.signature || ''), 'signature is missing');
    need(typeof m.signed === 'string' && m.signed.length <= 2000 && [`package=${p}`, `versionCode=${m.versionCode}`, `sha256=${m.sha256}`].every(l => m.signed.split('\n').includes(l)), 'The signed text does not match this app');
  }
  // What the app may ask for, on any platform. My Apps on the PC checks the signature; here only that it is for this very release.
  const may = m.may !== undefined || m.maySignature !== undefined;
  if (may) {
    need(/^[A-Za-z0-9+/]{100,1000}={0,2}$/.test(m.maySignature || ''), 'maySignature is missing');
    const [ai, end] = typeof m.may === 'string' && m.may.length <= 2000 ? m.may.split('\n').slice(5) : [];
    need(/^ai=[a-z]+(,[a-z]+)*$/.test(ai ?? '') && m.may === `myapps-may 1\npackage=${p}\nplatform=${m.platform}\nversionCode=${m.versionCode}\nsha256=${m.sha256}\n${ai}\n` && end === '', 'What the app may do does not match this app');
  }
  const app = { package: p, name, tagline: text(m.tagline ?? '', 120, 'tagline'), description: text(m.description ?? '', 4000, 'description'), category: m.category, color: m.color };
  const release = { package: p, platform: m.platform, file: `${m.platform}-${m.versionCode}.${m.ext}`, versionCode: m.versionCode, versionName: text(m.versionName, 40, 'versionName'), notes: text(m.notes ?? '', 4000, 'notes'), minOs: m.minOs, cert: m.cert, ...(m.platform === 'windows' && { signed: m.signed, signature: m.signature }), ...(may && { may: m.may, maySignature: m.maySignature }) };

  const last = await db.latest(p, m.platform);
  if (last) {
    need(m.versionCode > last.version_code, `Version code ${m.versionCode} must be higher than ${last.version_code}, the one already in the store`);
    need(m.cert === last.cert_sha256, 'Signed with a different key than the version in the store');
  }
  const body = path.join(from, `app.${m.ext}`), hash = createHash('sha256');
  need(await exists(body), `app.${m.ext} is missing`);
  await pipeline(createReadStream(body), hash);
  release.sha256 = hash.digest('hex'); release.size = (await stat(body)).size;
  need(release.sha256 === m.sha256, 'The upload was damaged, try again');

  const home = path.join(filesDir, p); await mkdir(home, { recursive: true });
  const put = async (src, dst) => { const part = path.join(home, `${dst}.part`); await copyFile(path.join(from, src), part); await rename(part, path.join(home, dst)); };
  await put(`app.${m.ext}`, release.file);
  for (const f of ['icon.png', 'banner.png']) if (await exists(path.join(from, f))) await put(f, f);
  let shots = 0; while (shots < 10 && await exists(path.join(from, `shot-${shots}.png`))) { await put(`shot-${shots}.png`, `${m.platform}-shot-${shots}.png`); shots++; }
  if (shots) for (const f of await readdir(home)) { const n = f.match(new RegExp(`^${m.platform}-shot-(\\d)\\.png$`)); if (n && Number(n[1]) >= shots) await rm(path.join(home, f)); }
  // The release row goes last: devices only see a version once all of it is in place.
  try { await db.saveApp(app); await db.addRelease(release); }
  catch (e) { await rm(path.join(home, release.file), { force: true }); throw e; }
  return { package: p, platform: m.platform, versionCode: m.versionCode, versionName: release.versionName, size: release.size, may: release.may?.split('\n')[5] };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const { openDb } = await import('./db.js'); const db = await openDb();
  try { await db.migrate(); const r = await publish({ db, filesDir: process.env.FILES_DIR || '/data', from: process.argv[2] }); console.log(`Published ${r.package} ${r.versionName} for ${r.platform} (${r.versionCode})${r.may ? `, declared: ${r.may}` : ''}`); }
  catch (e) { console.error(`Not published: ${e.message}`); process.exitCode = 1; } finally { await db.close(); }
}
