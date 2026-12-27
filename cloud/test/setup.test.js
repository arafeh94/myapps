import { test, after } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createServer } from 'node:http';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import mysql from 'mysql2/promise';
import { startMysql } from './mysql.js';
import { openDb } from '../db.js';
import { openDb as openStore } from '../../server/db.js';

const here = path.dirname(fileURLToPath(import.meta.url)), my = await startMysql(), port = my.env.DB_PORT;
const google = createServer(async (q, r) => { let b = ''; for await (const p of q) b += p; r.end(JSON.stringify({ error: new URLSearchParams(b).get('client_secret') === 'right' ? 'invalid_grant' : 'invalid_client' })); });
await new Promise(ok => google.listen(0, '127.0.0.1', ok));
const root = await mysql.createConnection({ host: '127.0.0.1', port, user: 'root', multipleStatements: true });
after(async () => { await root.end(); google.close(); await my.stop(); });

/** Answers the questions as a person would. `answers` are [part of the question, what to type]. */
function setup(answers, env = {}) {
  return new Promise(done => {
    const p = spawn(process.execPath, [path.join(here, '../../deploy/setup-cloud.mjs')], { env: { ...process.env, APP_DIR: path.join(here, '../'), DB_HOST: '127.0.0.1', DB_PORT: port, DB_NAME: 'apps', GOOGLE_WINDOWS: 'client', GOOGLE_TOKENS: `http://127.0.0.1:${google.address().port}/`, ...env } });
    let screen = '', from = 0, out = ''; p.stdout.on('data', d => out += d);
    p.stderr.on('data', d => { screen += d; while (answers.length) { const at = screen.indexOf(answers[0][0], from); if (at < 0) break; from = at + answers[0][0].length; const a = answers.shift()[1]; p.stdin.write((typeof a === 'function' ? a(screen) : a) + '\n'); } });
    p.on('exit', code => done({ code, screen, out: out && JSON.parse(out) }));
  });
}
const shown = s => /^ {4}(\S{44})\s*$/m.exec(s)[1], admin = [['admin user', 'boss'], ['Password', 'adminpass']];
const login = o => ({ DB_HOST: o.DB_HOST, DB_PORT: port, DB_USER: o.DB_USER, DB_PASSWORD: o.DB_PASSWORD, DB_NAME: o.DB_NAME });

test('setting up the accounts server', async () => {
  await root.query(`CREATE USER boss@'%' IDENTIFIED BY 'adminpass'; GRANT ALL ON *.* TO boss@'%' WITH GRANT OPTION;
    CREATE USER playstore@'%' IDENTIFIED BY 'p'; GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, REFERENCES ON \`apps\`.* TO playstore@'%'; CREATE TABLE apps.other_app (id INT PRIMARY KEY)`);
  const storeLogin = { DB_HOST: '127.0.0.1', DB_PORT: port, DB_USER: 'playstore', DB_PASSWORD: 'p', DB_NAME: 'apps' }, before = await openStore(storeLogin); await before.migrate();

  const first = await setup([['admin user', 'boss'], ['Password', 'wrong'], ...admin, ['Secret', 'wrong'], ['Secret', 'right'], ['Who may', 'ann@example.com, nonsense'], ['Who may', 'Ann@example.com;  bob@example.org'], ['Saved?', ''], ['Saved?', 'nope'], ['Saved?', shown]]);
  assert.equal(first.code, 0, first.screen); const key = first.out.MASTER_KEY; assert.equal(Buffer.from(key, 'base64').length, 32); assert.equal(first.out.GOOGLE_WINDOWS_SECRET, 'right');
  assert.match(first.screen, /open to nobody/); assert.match(first.screen, /no address: nonsense\./); assert.equal(first.out.FILES_PEOPLE, 'Ann@example.com,bob@example.org');
  for (const hidden of ['adminpass', 'right\r', first.out.DB_PASSWORD]) assert.ok(!first.screen.includes(hidden)); assert.equal(first.screen.split(key).length, 2); // shown once

  // Each login reaches its own tables, also when they are made for the first time, and nothing else.
  const db = await openDb(login(first.out)); await db.migrate(); await db.migrate(); await db.q("INSERT INTO account_users (id, google_hash, data_key, profile) VALUES ('a', REPEAT('x', 32), 'k', 'p')");
  await db.run('files.sql'); await db.q('SELECT * FROM files_items'); await db.q('SELECT * FROM files_days');
  for (const t of ['playstore_apps', 'other_app']) await assert.rejects(db.q(`SELECT * FROM ${t}`), /denied/);
  assert.deepEqual(await before.apps(), []); await before.close();
  const store = await openStore(storeLogin); await store.migrate(); assert.deepEqual(await store.apps(), []); await store.close();
  const s = await mysql.createConnection({ host: '127.0.0.1', port, user: 'playstore', password: 'p', database: 'apps', ssl: { rejectUnauthorized: false } }); for (const t of ['account_users', 'other_app']) await assert.rejects(s.query(`SELECT * FROM ${t}`), /denied/); await s.end();

  // Again: the key stays. And when the server lost it, a new one is never made.
  const again = await setup([...admin, ['Secret', 'right'], ['Who may', '']], { HAS_KEY: 'yes', FILES_NOW: '2 account(s)' }); assert.equal(again.code, 0, again.screen); assert.match(again.screen, /open to 2 account/); assert.ok(!('FILES_PEOPLE' in again.out)); // as it was assert.ok(!('MASTER_KEY' in again.out)); assert.notEqual(again.out.DB_PASSWORD, first.out.DB_PASSWORD);
  const lost = await setup([...admin, ['Secret', 'right'], ['Who may', '*'], ['Master key', key]]); assert.equal(lost.out.FILES_PEOPLE, '*'); assert.equal(lost.out.MASTER_KEY, key);
  const wrong = await setup([...admin, ['Secret', 'right'], ['Who may', '-'], ['Master key', 'abc']]); assert.equal(wrong.code, 1); assert.equal(wrong.out, ''); await db.close();
});
