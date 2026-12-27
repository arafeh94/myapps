import { createApp } from './app.js';
import { openDb } from './db.js';

const db = await openDb();
await db.migrate();
const server = createApp({ db, filesDir: process.env.FILES_DIR || '/data', cacheMs: 5000 });
server.listen(Number(process.env.PORT || 8080), () => console.log('My Apps server is ready'));
for (const s of ['SIGTERM', 'SIGINT']) process.on(s, () => server.close(async () => { await db.close(); process.exit(0); }));
