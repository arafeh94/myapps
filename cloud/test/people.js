import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { createHash, createSign, generateKeyPairSync, randomBytes } from 'node:crypto';
import { createApp } from '../app.js';
import { openDb } from '../db.js';
import { openGoogle } from '../google.js';
import { openVault } from '../vault.js';
import { startMysql } from './mysql.js';

export const APPS = ['com.arafeh.myapps', 'com.arafeh.clipvault', 'com.stackfall.game', 'com.arafeh.crew'], [STORE, CLIP, FALL, CREW] = APPS, VID = 'com.arafeh.downloader';

/** The real server on a real MySQL, and a stand-in for Google that signs its answers the same way. */
export async function start({ port = 0, limits, apps = APPS } = {}) {
  const filesDir = mkdtempSync(path.join(tmpdir(), 'myapps-files-')), sql = await startMysql(), db = await openDb(sql.env); await db.migrate(); await db.migrate();
  const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 }), codes = new Map(), b64 = o => Buffer.from(JSON.stringify(o)).toString('base64url');
  const google = {
    token(who, more = {}, key = privateKey, head = { alg: 'RS256', kid: 'k1' }) {
      const now = Math.floor(Date.now() / 1000), t = `${b64(head)}.${b64({ iss: 'https://accounts.google.com', aud: 'web', sub: who, email: `${who}@example.com`, email_verified: true, name: `${who} Lee`, iat: now, exp: now + 3600, ...more })}`;
      return `${t}.${createSign('RSA-SHA256').update(t).sign(key).toString('base64url')}`;
    },
    /** What the browser would bring back after the person picked an account. */
    code(who, challenge, redirect) { const c = randomBytes(12).toString('hex'); codes.set(c, { who, challenge, redirect }); return c; },
  };
  const answer = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'cache-control': 'max-age=3600' } });
  const ask = async (url, o) => {
    if (url.includes('certs')) return answer({ keys: [{ ...publicKey.export({ format: 'jwk' }), kid: 'k1', alg: 'RS256' }] });
    const f = o.body, c = codes.get(f.get('code')); codes.delete(f.get('code'));
    const ok = c && c.redirect === f.get('redirect_uri') && c.challenge === createHash('sha256').update(f.get('code_verifier')).digest('base64url') && f.get('client_secret') === 'secret' && f.get('client_id') === 'windows';
    return ok ? answer({ id_token: google.token(c.who, { aud: 'windows' }) }) : answer({ error: 'invalid_grant' }, 400);
  };
  const master = randomBytes(32).toString('base64'), errors = [];
  const make = (limits, more) => createApp({ db, filesDir, filesPeople: '*', vault: openVault(master), google: openGoogle({ web: 'web', windows: 'windows', windowsSecret: 'secret' }, ask), apps, limits, log: e => errors.push(e), ...more }), server = make(limits);
  await new Promise(r => server.listen(port, '127.0.0.1', r));
  const base = `http://127.0.0.1:${server.address().port}`; let ip = 0;
  async function call(method, path, body, key, from) {
    const r = await fetch(base + path, { method, headers: { ...(body && { 'content-type': 'application/json' }), ...(key && { authorization: `Bearer ${key}` }), 'x-forwarded-for': from ?? `10.0.${ip >> 8}.${ip++ & 255}` }, body: body && JSON.stringify(body) });
    return { status: r.status, ...(await r.json()) };
  }
  async function signIn(who, machine, app = STORE, more = {}) {
    const { nonce } = await call('POST', '/v1/nonce');
    return call('POST', '/v1/sign-in', { app, device: { platform: 'android', name: machine, os: 'Android 16', machine: `machine-of-${machine}-0000` }, nonce, idToken: google.token(who, { nonce }), ...more });
  }
  /** Collects what a listener hears. */
  async function hear(key, more = '') {
    const stop = new AbortController(), r = await fetch(`${base}/v1/listen${more}`, { headers: { authorization: `Bearer ${key}` }, signal: stop.signal }), heard = []; let ended = false;
    (async () => { let s = ''; for await (const p of r.body.pipeThrough(new TextDecoderStream())) { s += p; let i; while ((i = s.indexOf('\n\n')) >= 0) { const m = /^event: (.+)\ndata: (.+)$/.exec(s.slice(0, i)); s = s.slice(i + 2); if (m) heard.push([m[1], JSON.parse(m[2])]); } } })().catch(() => {}).finally(() => { ended = true; });
    const until = async f => { for (let i = 0; i < 100; i++) { if (f()) return; await new Promise(x => setTimeout(x, 30)); } throw new Error(`Never heard it: ${JSON.stringify(heard)}`); };
    await until(() => heard.length); return { heard, until, stop: () => stop.abort(), get ended() { return ended; } };
  }
  await server.files.ready; return { base, server, filesDir, db, google, make, call, signIn, hear, errors, master, stop: async () => { server.hangUp(); server.closeAllConnections(); await new Promise(r => server.close(r)); await server.files.idle(); await db.close(); await sql.stop(); rmSync(filesDir, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 }); } };
}
