import { readFileSync } from 'node:fs';
import { createApp, LIMITS } from './app.js';
import { openDb } from './db.js';
import { openGoogle } from './google.js';
import { openVault } from './vault.js';

const env = process.env, vault = openVault(env.MASTER_KEY), db = await openDb();
await db.migrate();
const google = openGoogle({ web: env.GOOGLE_WEB, windows: env.GOOGLE_WINDOWS, windowsSecret: env.GOOGLE_WINDOWS_SECRET });
const item = Math.min(LIMITS.item, await db.biggest()); if (item < LIMITS.item) console.log(`The database takes only ${item} bytes at once, so that is the limit for an item: raise its max_allowed_packet`);
const server = createApp({ db, vault, google, limits: { item }, filesDir: env.FILES_DIR, filesPeople: env.FILES_PEOPLE, apps: JSON.parse(readFileSync(new URL('./apps.json', import.meta.url))) });
if (!env.FILES_DIR) console.log('Files are off: FILES_DIR is not set');
else if (!env.FILES_PEOPLE?.trim()) console.log('Files is open to nobody: FILES_PEOPLE is empty');
server.listen(Number(env.PORT || 8080), () => console.log('My Apps accounts and sync are ready'));
for (const s of ['SIGTERM', 'SIGINT']) process.on(s, () => { server.hangUp(); server.close(async () => { await server.files.idle(); await db.close(); process.exit(0); }); });
