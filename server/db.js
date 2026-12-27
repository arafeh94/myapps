import { readFile } from 'node:fs/promises';
import mysql from 'mysql2/promise';

/** MySQL storage. Settings come from the environment; the password never lives in the project. */
export async function openDb(env = process.env) {
  const pool = mysql.createPool({
    host: env.DB_HOST, port: Number(env.DB_PORT || 3306), user: env.DB_USER, password: env.DB_PASSWORD,
    database: env.DB_NAME, connectionLimit: 4, timezone: 'Z', charset: 'utf8mb4',
    ssl: env.DB_TLS === 'off' ? undefined : env.DB_CA_FILE ? { ca: await readFile(env.DB_CA_FILE) } : { rejectUnauthorized: false },
  });
  const q = async (sql, args = []) => (await pool.execute(sql, args))[0];
  return {
    async migrate() {
      const sql = (await readFile(new URL('./schema.sql', import.meta.url), 'utf8')).replace(/--.*$/gm, '');
      for (const s of sql.split(';').map(x => x.trim()).filter(Boolean)) await pool.query(s);
      // Tables made before Windows apps existed, or before apps could declare what they may ask for. Two servers may do this at once, so "already there" is fine.
      for (const c of ['signed_text TEXT NULL', 'signature VARCHAR(1024) CHARACTER SET ascii NULL', 'may_text TEXT NULL', 'may_signature VARCHAR(1024) CHARACTER SET ascii NULL']) {
        const [there] = await pool.query('SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = ? AND column_name = ?', ['playstore_releases', c.split(' ')[0]]);
        if (!there.length) await pool.query(`ALTER TABLE playstore_releases ADD COLUMN ${c}`).catch(e => { if (e.code !== 'ER_DUP_FIELDNAME') throw e; });
      }
    },
    ping: () => q('SELECT 1'),
    apps: () => q('SELECT * FROM playstore_apps ORDER BY name'),
    app: async p => (await q('SELECT * FROM playstore_apps WHERE package_name = ?', [p]))[0],
    saveApp: a => q(`INSERT INTO playstore_apps (package_name, name, tagline, description, category, color) VALUES (?,?,?,?,?,?)
      ON DUPLICATE KEY UPDATE name = VALUES(name), tagline = VALUES(tagline), description = VALUES(description),
      category = VALUES(category), color = VALUES(color)`, [a.package, a.name, a.tagline, a.description, a.category, a.color]),
    releases: platform => q('SELECT * FROM playstore_releases WHERE platform = ? ORDER BY version_code DESC', [platform]),
    latest: async (p, platform) => (await q('SELECT * FROM playstore_releases WHERE package_name = ? AND platform = ? ORDER BY version_code DESC LIMIT 1', [p, platform]))[0],
    addRelease: r => q(`INSERT INTO playstore_releases (package_name, platform, version_code, version_name, notes, file, size, sha256, cert_sha256, min_os, signed_text, signature, may_text, may_signature)
      VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)`, [r.package, r.platform, r.versionCode, r.versionName, r.notes, r.file, r.size, r.sha256, r.cert, r.minOs, r.signed ?? null, r.signature ?? null, r.may ?? null, r.maySignature ?? null]),
    close: () => pool.end(),
  };
}
