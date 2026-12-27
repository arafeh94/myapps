import { readFile } from 'node:fs/promises';
import mysql from 'mysql2/promise';

export async function openDb(env = process.env) {
  const pool = mysql.createPool({
    host: env.DB_HOST, port: Number(env.DB_PORT || 3306), user: env.DB_USER, password: env.DB_PASSWORD, database: env.DB_NAME,
    connectionLimit: 8, timezone: 'Z', charset: 'utf8mb4',
    ssl: env.DB_TLS === 'off' ? undefined : env.DB_CA_FILE ? { ca: await readFile(env.DB_CA_FILE) } : { rejectUnauthorized: false },
  });
  pool.on('connection', c => c.query("SET time_zone = '+00:00'", () => {})); // NOW() is read back as UTC, whatever clock the database's own computer uses
  const on = c => async (sql, args = []) => (await c.query(sql, args))[0];
  async function run(file) {
    const sql = (await readFile(new URL(`./${file}`, import.meta.url), 'utf8')).replace(/--.*$/gm, '');
    for (const s of sql.split(';').map(x => x.trim()).filter(Boolean)) await pool.query(s);
  }
  return {
    q: on(pool), run,
    /** Everything inside happens together or not at all. Two devices that got in each other's way try again. */
    async together(work) {
      for (let i = 0; ; i++) {
        const c = await pool.getConnection();
        try { await c.beginTransaction(); const r = await work(on(c)); await c.commit(); return r; }
        catch (e) { await c.rollback().catch(() => {}); if (i < 3 && ['ER_LOCK_DEADLOCK', 'ER_LOCK_WAIT_TIMEOUT', 'ER_DUP_ENTRY'].includes(e.code)) continue; throw e; }
        finally { c.release(); }
      }
    },
    async migrate() {
      await run('schema.sql');
      const [there] = await pool.query("SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'account_users' AND column_name = 'answering_pc'");
      if (!there.length) await pool.query('ALTER TABLE account_users ADD COLUMN answering_pc CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NULL').catch(e => { if (e.code !== 'ER_DUP_FIELDNAME') throw e; });
    },
    /** The biggest item the database takes in one go: an item is sent to it as hex, so it needs twice the room. */
    async biggest() { const [r] = await on(pool)('SELECT @@max_allowed_packet n'); return Math.floor(Number(r.n) / 2) - 64 * 1024; },
    close: () => pool.end(),
  };
}
