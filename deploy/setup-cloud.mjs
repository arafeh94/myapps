// Asks for what the accounts server needs, makes its database login, and prints its settings on the last line for setup-cloud.sh to
// save. The database admin password is not kept anywhere. HAS_KEY is set when the server already has its master key,
// FILES_NOW says who may use Files now, without naming anybody.
import { randomBytes } from 'node:crypto';
import { createInterface } from 'node:readline';
import { createRequire } from 'node:module';
const env = process.env, mysql = createRequire(env.APP_DIR ?? '/app/')('mysql2/promise');
const host = env.DB_HOST, port = Number(env.DB_PORT || 3306), name = env.DB_NAME || 'apps';
const rl = createInterface({ input: process.stdin, output: process.stderr, terminal: true });
const ask = (q, hide) => new Promise(done => {
  rl.question(q, a => { if (hide) { rl._writeToOutput = write; process.stderr.write('\n'); } done(a.trim()); });
  const write = rl._writeToOutput; if (hide) rl._writeToOutput = () => {};
});
const say = t => process.stderr.write(t + '\n'), stop = t => { say(t); process.exit(1); };
rl.on('SIGINT', () => stop('\nStopped. Nothing was changed.'));
if (!/^[A-Za-z0-9_]{1,64}$/.test(name)) stop('DB_NAME may only have letters, numbers and _.');

say('\n1 of 4: the database');
let db;
for (let i = 0; i < 3 && !db; i++) {
  const user = await ask('HeatWave admin user: '), password = await ask('Password (not shown): ', true);
  try { db = await mysql.createConnection({ host, port, user, password, ssl: { rejectUnauthorized: false } }); } catch (e) { say(`Could not log in: ${e.message}`); }
}
if (!db) stop('Nothing was changed.');
if (!(await db.query('SELECT 1 FROM information_schema.schemata WHERE schema_name = ?', [name]))[0].length) stop(`There is no database "${name}". Nothing was changed.`);
const tableThere = async t => (await db.query('SELECT 1 FROM information_schema.tables WHERE table_schema = ? AND table_name = ?', [name, t]))[0].length > 0;
const people = await tableThere('account_users') ? (await db.query(`SELECT COUNT(*) n FROM \`${name}\`.account_users`))[0][0].n : 0;

say('\n2 of 4: Google');
say('The client secret of "My Apps Windows", from Vaultwarden. It starts with GOCSPX-.');
let secret;
for (let i = 0; i < 3 && !secret; i++) {
  const s = await ask('Secret (not shown): ', true); if (!s) continue;
  // A made-up code is always refused, but Google first says whether the secret itself is right.
  const r = await fetch(env.GOOGLE_TOKENS ?? 'https://oauth2.googleapis.com/token', { method: 'POST', signal: AbortSignal.timeout(15000),
    body: new URLSearchParams({ grant_type: 'authorization_code', code: 'check', redirect_uri: 'http://127.0.0.1:1/', client_id: env.GOOGLE_WINDOWS, client_secret: s }) })
    .then(r => r.json()).catch(e => stop(`Google did not answer: ${e.message}. Nothing was changed.`));
  if (r.error === 'invalid_grant') secret = s; else say(`Google says that it is not right (${r.error}). Try again.`);
}
if (!secret) stop('Nothing was changed.');
say('Google accepts it.');

say('\n3 of 4: Files, the store for big files');
say(`Now it is open to ${env.FILES_NOW || 'nobody'}. Type the Google addresses that may use it, all of them, with commas between them.`);
say('* is everybody with an account, - is nobody, and Enter leaves it as it is.');
let mayUse;
while (mayUse === undefined) {
  const a = (await ask('Who may use Files: ')).split(/[\s,;]+/).filter(Boolean), wrong = a.filter(x => !/^[^@*]+@[^@*]+\.[^@*.]+$/.test(x));
  if (!a.length) mayUse = null; else if (a.length === 1 && a[0] === '-') mayUse = ''; else if (a.length === 1 && a[0] === '*') mayUse = '*';
  else if (wrong.length) say(`This is no address: ${wrong.join(' ')}. Try again.`); else mayUse = a.join(',');
}

say('\n4 of 4: the master key');
let key = null;
if (env.HAS_KEY) say('The server already has it. It stays the same.');
else if (people) {
  say(`${people} account(s) are already saved with a master key that this server doesn't have. Paste it from Vaultwarden.`);
  key = await ask('Master key (not shown): ', true); if (Buffer.from(key, 'base64').length !== 32) stop('That is not a master key. Nothing was changed.');
} else {
  key = randomBytes(32).toString('base64');
  say('Save this in Vaultwarden now, as "My Apps master key". Without it, nobody can read what people saved.\n'); say(`    ${key}\n`);
  for (let left = key.slice(-6); ;) { const a = await ask('Saved? Copy it back from Vaultwarden to check (not shown): ', true); if (a === key) break; say(left && a ? 'That is not the same. Try again.' : 'Paste the whole key.'); }
  process.stderr.write('\x1b[2J\x1b[3J\x1b[H'); say('The key is saved, and gone from this screen.');
}
rl.close();

// Each login reaches only its own tables, though the database is shared.
const password = randomBytes(24).toString('base64url') + 'aA1!', RIGHTS = 'SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, REFERENCES';
await db.query("CREATE USER IF NOT EXISTS 'myapps_accounts'@'%' IDENTIFIED BY ?", [password]);
await db.query("ALTER USER 'myapps_accounts'@'%' IDENTIFIED BY ?", [password]);
for (const t of ['account_users', 'account_devices', 'account_keys', 'sync_spaces', 'sync_items', 'files_items', 'files_days']) await db.query(`GRANT ${RIGHTS} ON \`${name}\`.\`${t}\` TO 'myapps_accounts'@'%'`);
if ((await db.query("SELECT 1 FROM mysql.user WHERE user = 'playstore' AND host = '%'"))[0].length) {
  for (const t of ['playstore_apps', 'playstore_releases']) await db.query(`GRANT ${RIGHTS} ON \`${name}\`.\`${t}\` TO 'playstore'@'%'`);
  const wide = `\`${name.replace(/_/g, '\\_')}\`.*`, [grants] = await db.query("SHOW GRANTS FOR 'playstore'@'%'");
  if (grants.some(g => Object.values(g)[0].includes(` ON ${wide} `))) await db.query(`REVOKE ${RIGHTS} ON ${wide} FROM 'playstore'@'%'`);
}
await db.end();
say('The database is ready.');
console.log(JSON.stringify({ DB_HOST: host, DB_USER: 'myapps_accounts', DB_PASSWORD: password, DB_NAME: name, GOOGLE_WINDOWS_SECRET: secret, ...(mayUse !== null && { FILES_PEOPLE: mayUse }), ...(key && { MASTER_KEY: key }) }));
