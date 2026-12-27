import { spawn, spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync } from 'node:fs';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';
import mysql from 'mysql2/promise';

/** A real MySQL in a temporary folder, gone afterwards. Needs mysqld on the PATH, or MYSQLD. */
export async function startMysql() {
  const mysqld = process.env.MYSQLD || 'mysqld', dir = mkdtempSync(path.join(tmpdir(), 'myapps-mysql-')), data = path.join(dir, 'data');
  const port = await new Promise(ok => { const s = createServer().listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => ok(p)); }); });
  const made = spawnSync(mysqld, ['--no-defaults', '--initialize-insecure', `--datadir=${data}`], { encoding: 'utf8' });
  if (made.error || made.status) throw new Error(`mysqld did not start: ${made.error ?? made.stderr}`);
  const p = spawn(mysqld, ['--no-defaults', `--datadir=${data}`, `--port=${port}`, '--bind-address=127.0.0.1', '--no-monitor', '--mysqlx=OFF', '--skip-log-bin', '--console', ...(process.env.MYSQL_FLAGS?.split(' ') ?? [])], { stdio: 'ignore' });
  const env = { DB_HOST: '127.0.0.1', DB_PORT: port, DB_USER: 'root', DB_PASSWORD: '', DB_NAME: 'apps', DB_TLS: 'off' };
  for (let i = 0; ; i++) {
    try { const c = await mysql.createConnection({ host: '127.0.0.1', port, user: 'root' }); await c.query('CREATE DATABASE apps'); await c.end(); break; }
    catch (e) { if (i > 100) { p.kill(); throw e; } await new Promise(r => setTimeout(r, 200)); }
  }
  return { env, stop: () => new Promise(ok => { p.on('exit', () => { rmSync(dir, { recursive: true, force: true, maxRetries: 20, retryDelay: 200 }); ok(); }); p.kill(); }) };
}
