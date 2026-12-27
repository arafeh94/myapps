// Asks for the HeatWave admin login, makes the shared "apps" database and a login for this store, and prints
// the store's settings on the last line for setup-db.sh to save. The admin password is not kept anywhere.
import { randomBytes } from 'node:crypto';
import { createInterface } from 'node:readline';
import { createRequire } from 'node:module';
const mysql = createRequire('/app/')('mysql2/promise');
const host = process.env.DB_HOST;
const rl = createInterface({ input: process.stdin, output: process.stderr, terminal: true });
const ask = (q, hide) => new Promise(done => {
  rl.question(q, a => { if (hide) { rl._writeToOutput = write; process.stderr.write('\n'); } done(a.trim()); });
  const write = rl._writeToOutput; if (hide) rl._writeToOutput = () => {};
});
const say = t => process.stderr.write(t + '\n');
let db;
for (let i = 0; i < 3 && !db; i++) {
  const user = await ask('HeatWave admin user: '), password = await ask('Password (not shown): ', true);
  try { db = await mysql.createConnection({ host, user, password, ssl: { rejectUnauthorized: false } }); } catch (e) { say(`Could not log in: ${e.message}`); }
}
if (!db) { rl.close(); process.exit(1); }
const [rows] = await db.query('SHOW DATABASES');
const own = rows.map(r => Object.values(r)[0]).filter(d => !/^(mysql|sys|information_schema|performance_schema|mysql_.*)$/.test(d));
say(`\nDatabases there now: ${own.join(', ') || 'none'}`);
const name = await ask('Shared database for your apps [apps]: ') || 'apps';
rl.close();
if (!/^[A-Za-z0-9_]{1,64}$/.test(name)) { say('Use only letters, numbers and _.'); process.exit(1); }
const password = randomBytes(24).toString('base64url') + 'aA1!';
await db.query(`CREATE DATABASE IF NOT EXISTS \`${name}\` CHARACTER SET utf8mb4`);
await db.query("CREATE USER IF NOT EXISTS 'playstore'@'%' IDENTIFIED BY ?", [password]);
await db.query("ALTER USER 'playstore'@'%' IDENTIFIED BY ?", [password]);
// Only its own tables: accounts are in the same database. A new table of the store has to be added here.
for (const t of ['playstore_apps', 'playstore_releases']) await db.query(`GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, REFERENCES ON \`${name}\`.\`${t}\` TO 'playstore'@'%'`);
await db.end();
say(`Database "${name}" is ready.`);
console.log(JSON.stringify({ DB_HOST: host, DB_USER: 'playstore', DB_PASSWORD: password, DB_NAME: name }));
