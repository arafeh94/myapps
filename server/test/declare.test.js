import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { X509Certificate, createVerify } from 'node:crypto';
import { existsSync, mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { after, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { publish } from '../publish.js';

// The real tools/publish.py with a key made for this test, up to the point where it would send; then the server's own part.
const java = process.env.JAVA_HOME ?? 'C:\\Program Files\\Android\\Android Studio\\jbr', keytool = path.join(java, 'bin/keytool.exe'), here = path.dirname(fileURLToPath(import.meta.url)), tools = path.join(here, '../../tools');
const dir = mkdtempSync(path.join(tmpdir(), 'myapps-declare-')), keys = path.join(dir, 'keys'), env = { ...process.env, MYAPPS_KEYS: keys, JAVA_HOME: java }, P = 'com.test.packed'; after(() => rmSync(dir, { recursive: true, force: true }));
let n = 0;
function make(more) {
  const project = path.join(dir, `p${n}`), keep = path.join(dir, `out${n++}`); mkdirSync(path.join(project, 'store'), { recursive: true });
  const icon = Buffer.alloc(24); Buffer.from('89504e470d0a1a0a', 'hex').copy(icon); icon.writeUInt32BE(512, 16); icon.writeUInt32BE(512, 20); writeFileSync(path.join(project, 'store/icon.png'), icon);
  writeFileSync(path.join(project, 'store/store.json'), JSON.stringify({ package: P, name: 'Packed', tagline: 'T', description: 'D', category: 'Tools', color: '#112233', windows: { install: 'package', path: 'App.exe', family: 'App_mapw9x6gtp3hc', app: 'App', get: 'https://example.com/app', version: '1.2.3', minOs: 22000 }, ...more }));
  const r = spawnSync('python', [path.join(tools, 'publish.py'), project, '--notes', 'New', '--check', '--keep', keep, '--new-key'], { env, encoding: 'utf8' });
  return { code: r.status, out: r.stdout + r.stderr, keep, m: existsSync(path.join(keep, 'manifest.json')) && JSON.parse(readFileSync(path.join(keep, 'manifest.json'), 'utf8')) };
}

test('publish.py signs what store.json declares, apart from the release, and the server takes it', { skip: !existsSync(keytool) && 'needs Java' }, async () => {
  const with1 = make({ ai: ['ask'] }); assert.equal(with1.code, 0, with1.out); assert.match(with1.out, /asks the AI: ask/); const { m } = with1;
  assert.equal(m.may, `myapps-may 1\npackage=${P}\nplatform=windows\nversionCode=1002003\nsha256=${m.sha256}\nai=ask\n`);
  assert.equal(m.signed, `myapps-release 3\npackage=${P}\nplatform=windows\nversionCode=1002003\nsha256=${m.sha256}\ninstall=package\npath=App.exe\nfamily=App_mapw9x6gtp3hc\napp=App\nget=https://example.com/app\n`); // not a letter more than installed versions of My Apps know
  const cert = new X509Certificate(execFileSync(keytool, ['-exportcert', '-rfc', '-keystore', path.join(keys, 'myapps-release.jks'), '-alias', 'myapps', '-storepass:file', path.join(keys, 'myapps-release.password')]));
  const good = (text, signature) => createVerify('RSA-SHA256').update(text).verify(cert.publicKey, signature, 'base64'); assert.ok(good(m.may, m.maySignature)); assert.ok(good(m.signed, m.signature)); assert.ok(!good(m.may.replace('ask', 'run'), m.maySignature)); assert.ok(!good(m.may, m.signature));
  const saved = [], r = await publish({ db: { latest: async () => null, saveApp: async () => {}, addRelease: async x => saved.push(x) }, filesDir: path.join(dir, 'files'), from: with1.keep }); assert.equal(r.may, 'ai=ask'); assert.deepEqual([saved[0].may, saved[0].maySignature], [m.may, m.maySignature]);

  for (const more of [{}, { ai: [] }]) { const none = make(more); assert.equal(none.code, 0, none.out); assert.ok(!('may' in none.m) && !('maySignature' in none.m)); }
  for (const ai of [['run'], 'ask', ['ask', 'ask'], ['ask', 5], { ask: true }]) { const bad = make({ ai }); assert.equal(bad.code, 1, JSON.stringify(ai)); assert.match(bad.out, /"ai" in store\.json can only be \["ask"\]/); }
  // The same for an Android app, which has no signed release text at all.
  const text = execFileSync('python', ['-c', `import sys; sys.path.insert(0, sys.argv[1]); import publish; sys.stdout.reconfigure(newline=""); print(publish.may_text({"ai": ["ask"]}, dict(package="com.a.b", platform="android", versionCode=7, sha256="ab")), end="")`, tools], { env: { ...env, PYTHONDONTWRITEBYTECODE: '1' }, encoding: 'utf8' }); assert.equal(text, 'myapps-may 1\npackage=com.a.b\nplatform=android\nversionCode=7\nsha256=ab\nai=ask\n');
});
