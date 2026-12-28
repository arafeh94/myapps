import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdir, mkdtemp, readdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { after, before, test } from 'node:test';
import { createApp } from '../app.js';
import { publish } from '../publish.js';

// Set DB_HOST and the other DB_ variables to run these against a real MySQL; otherwise memory stands in for it.
async function memoryDb() {
  const apps = new Map(), rel = [];
  return { ping: async () => 1, apps: async () => [...apps.values()], app: async p => apps.get(p),
    saveApp: async a => apps.set(a.package, { ...a, package_name: a.package }),
    releases: async pf => rel.filter(r => r.platform === pf).sort((a, b) => b.version_code - a.version_code),
    latest: async (p, pf) => rel.filter(r => r.package_name === p && r.platform === pf).sort((a, b) => b.version_code - a.version_code)[0],
    addRelease: async r => rel.push({ package_name: r.package, platform: r.platform, file: r.file, version_code: r.versionCode, version_name: r.versionName, notes: r.notes, size: r.size, sha256: r.sha256, cert_sha256: r.cert, min_os: r.minOs, signed_text: r.signed, signature: r.signature, may_text: r.may, may_signature: r.maySignature, created_at: new Date() }),
    close: async () => {} };
}
const P = 'com.test.sample', cert = 'a'.repeat(64);
let db, dir, server, base;
before(async () => {
  if (process.env.DB_HOST) { db = await (await import('../db.js')).openDb(); await db.migrate(); await db.migrate(); } else db = await memoryDb();
  dir = await mkdtemp(path.join(tmpdir(), 'myapps-'));
  server = createApp({ db, filesDir: dir }); await new Promise(r => server.listen(0, '127.0.0.1', r));
  base = `http://127.0.0.1:${server.address().port}`;
});
after(async () => { server.close(); await db.close(); await rm(dir, { recursive: true, force: true }); });

let n = 0;
async function send(code, body, extra = {}, files = {}) {
  const from = path.join(dir, `incoming-${n++}`); await mkdir(from);
  await writeFile(path.join(from, `app.${extra.ext ?? 'apk'}`), body);
  for (const [f, v] of Object.entries(files)) await writeFile(path.join(from, f), v);
  await writeFile(path.join(from, 'manifest.json'), JSON.stringify({ package: P, name: 'Sample', tagline: 'Hi', description: 'Text', category: 'Tools', color: '#112233',
    versionCode: code, versionName: `1.${code}`, notes: 'Café ✓', platform: 'android', ext: 'apk', minOs: 26, cert, sha256: createHash('sha256').update(body).digest('hex'), ...extra }));
  return publish({ db, filesDir: dir, from });
}
test('publish, list and download', async () => {
  await send(1, 'apk one', {}, { 'icon.png': 'png', 'shot-0.png': 'a', 'shot-1.png': 'b' });
  await send(2, 'apk two'); // no pictures this time: the old ones stay
  const { apps } = await (await fetch(`${base}/api/apps?platform=android`)).json(), a = apps.find(x => x.package === P);
  assert.deepEqual(a.releases.map(r => r.versionCode), [2, 1]);
  assert.equal(a.releases[0].notes, 'Café ✓'); assert.match(a.icon, /icon\.png\?v=\d+/); assert.equal(a.banner, null); assert.equal(a.screenshots.length, 2);
  assert.equal(await (await fetch(base + a.releases[0].file)).text(), 'apk two');
});
test('old versions, other keys, damaged uploads and bad names are refused and leave nothing behind', async () => {
  await assert.rejects(send(2, 'again'), /higher than 2/);
  await assert.rejects(send(3, 'x', { cert: 'b'.repeat(64) }), /different key/);
  await assert.rejects(send(3, 'x', { sha256: 'c'.repeat(64) }), /damaged/);
  await assert.rejects(send(3, 'x', { package: '../../etc' }), /package/);
  assert.deepEqual((await readdir(path.join(dir, P))).sort(), ['android-1.apk', 'android-2.apk', 'android-shot-0.png', 'android-shot-1.png', 'icon.png']);
});
test('each platform has its own versions, and only sees its own', async () => {
  await assert.rejects(send(1, 'x', { platform: 'windows' }), /windows apps are exe, zip, msi, msix, url files/);
  await assert.rejects(send(1, 'x', { platform: 'toaster' }), /platform/);
  await assert.rejects(send(9, 'x', { cert: '' }), /cert/);
  const of = async p => (await (await fetch(`${base}/api/apps?platform=${p}`)).json()).apps.find(x => x.package === P);
  assert.equal(await of('windows'), undefined);
  const sha256 = createHash('sha256').update('windows one').digest('hex'), win = { platform: 'windows', ext: 'exe', minOs: 22000 };
  const signed = `myapps-release 1\npackage=${P}\nplatform=windows\nversionCode=1\nsha256=${sha256}\ninstall=copy\npath=Sample/Sample.exe\n`, signature = 'A'.repeat(683) + '=';
  await assert.rejects(send(1, 'windows one', win), /signature is missing/);
  await assert.rejects(send(1, 'windows one', { ...win, signature, signed: signed.replace('versionCode=1', 'versionCode=2') }), /does not match/);
  await send(1, 'windows one', { ...win, signature, signed }, { 'shot-0.png': 'w' });
  const w = await of('windows'), a = await of('android');
  assert.deepEqual([w.releases.length, w.releases[0].minOs, w.screenshots.length], [1, 22000, 1]);
  assert.deepEqual([w.releases[0].signed, w.releases[0].signature], [signed, signature]);
  assert.deepEqual([a.releases.length, a.screenshots.length, 'signed' in a.releases[0]], [2, 2, false]);
  assert.equal(await (await fetch(base + w.releases[0].file)).text(), 'windows one');
  assert.equal((await fetch(`${base}/api/apps`)).status, 400);
  for (const [code, ext] of [[2, 'zip'], [3, 'msi'], [4, 'url'], [5, 'msix']]) {
    const body = `windows ${ext}`, sum = createHash('sha256').update(body).digest('hex');
    await send(code, body, { ...win, ext, signature, signed: signed.replace('versionCode=1', `versionCode=${code}`).replace(sha256, sum) });
    const r = (await of('windows')).releases[0]; assert.equal(r.file, `/files/${P}/windows-${code}.${ext}`); assert.equal(await (await fetch(base + r.file)).text(), body);
  }
});
test('what an app may ask for is passed on, for this release only, and a release without it looks as before', async () => {
  const of = async p => (await (await fetch(`${base}/api/apps?platform=${p}`)).json()).apps.find(x => x.package === P).releases[0], sum = b => createHash('sha256').update(b).digest('hex');
  assert.deepEqual(Object.keys(await of('android')).sort(), ['date', 'file', 'minOs', 'notes', 'sha256', 'size', 'versionCode', 'versionName']);
  const may = (code, body, more = '') => `myapps-may 1\npackage=${P}\nplatform=android\nversionCode=${code}\nsha256=${sum(body)}\nai=ask\n${more}`, maySignature = 'B'.repeat(683) + '=', good = may(5, 'with ai');
  for (const bad of [may(4, 'with ai'), may(5, 'other'), may(5, 'with ai', 'more=1\n'), good.trimEnd(), good.replace('android', 'windows'), good.replace(P, 'com.other.app'), good.replace('ask', ''), good.replace('may 1', 'may 2'), 5, null]) await assert.rejects(send(5, 'with ai', { may: bad, maySignature }), /does not match/, String(bad));
  await assert.rejects(send(5, 'with ai', { may: good }), /maySignature/); await assert.rejects(send(5, 'with ai', { maySignature }), /does not match/);
  assert.equal((await send(5, 'with ai', { may: good, maySignature })).may, 'ai=ask'); const r = await of('android'); assert.deepEqual([r.versionCode, r.may, r.maySignature, 'signed' in r], [5, good, maySignature, false]);
  assert.equal((await send(6, 'without')).may, undefined); assert.equal('may' in await of('android'), false); // the newest release counts
});
test('nothing can be published over the web', async () => {
  for (const method of ['PUT', 'POST', 'DELETE']) for (const u of [`/api/apps/${P}`, `/api/apps/${P}/releases`, `/files/${P}/3.apk`])
    assert.equal((await fetch(base + u, { method, body: 'x' })).status, 404);
});
test('paths outside the store are refused', async () => {
  for (const u of ['/files/..%2f..%2fetc/passwd', `/files/${P}/..%2f1.apk`, '/files/com.test.sample/android-9.apk', '/nope']) assert.equal((await fetch(base + u)).status, 404);
});
test('visitors can only read', async () => {
  for (const method of ['POST', 'PUT', 'PATCH', 'DELETE'])
    for (const p of ['/api/apps?platform=android', '/api/devices', `/files/${P}/icon.png`, '/get/android'])
      assert.equal((await fetch(base + p, { method, body: '{}', redirect: 'manual' })).status, 404, `${method} ${p}`);
});

test('a download of the store can carry the app that is wanted', async () => {
  const f = `${base}/files/${P}/icon.png`;
  for (const bad of ['a%22b', '..%2fx', 'crew']) assert.equal((await fetch(`${f}?for=${bad}`)).status, 404, bad);
  for (const u of ['/get/windows/x', '/get/windows/com.arafeh.crew/x', '/get/android/com.arafeh.crew']) assert.equal((await fetch(base + u, { redirect: 'manual' })).status, 404, u);
});

test('the web version is served, and only its own files', async () => {
  for (const p of ['/', '/get', `/app/${P}`]) { const r = await fetch(base + p); assert.equal(r.status, 200, p); assert.match(r.headers.get('content-type'), /text\/html/); assert.match(r.headers.get('content-security-policy'), /script-src 'self'/); }
  for (const f of ['main.js', 'style.css', 'qrcode.mjs', 'inter.woff2', 'tower-light.svg', 'tower-dark.svg', 'laptop.svg', 'stack.svg', 'icon.png']) assert.equal((await fetch(`${base}/web/${f}`)).status, 200, f);
  for (const p of ['/web/', '/web/..%2fserver.js', '/web/index.html', '/web/db.js', '/app/x', '/web']) assert.equal((await fetch(base + p)).status, 404, p);
  const tag = (await fetch(`${base}/web/main.js`)).headers.get('etag'); assert.equal((await fetch(`${base}/web/main.js`, { headers: { 'if-none-match': tag } })).status, 304);
});
