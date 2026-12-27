import { readFileSync } from 'node:fs';
import { createApp } from './app.js';
import { openDb } from './db.js';
import { openGoogle } from './google.js';
import { openVault } from './vault.js';

const env = process.env, vault = openVault(env.MASTER_KEY), db = await openDb();
await db.migrate();
const google = openGoogle({ web: env.GOOGLE_WEB, windows: env.GOOGLE_WINDOWS, windowsSecret: env.GOOGLE_WINDOWS_SECRET });
const server = createApp({ db, vault, google, apps: JSON.parse(readFileSync(new URL('./apps.json', import.meta.url))) });
server.listen(Number(env.PORT || 8080), () => console.log('My Apps accounts and sync are ready'));
for (const s of ['SIGTERM', 'SIGINT']) process.on(s, () => { server.hangUp(); server.close(async () => { await db.close(); process.exit(0); }); });
