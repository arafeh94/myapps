// The real server on this PC for trying out Files from an app, with a stand-in for Google, its own database and a temporary folder: docs/files.md, section 6.
//     node test/files-server.js                 PORTS=8098,8097 is what it uses when nothing else is said; 0 takes any
import { createServer } from 'node:http';
import { connect, createServer as createDoor } from 'node:net';
import { openVault } from '../vault.js';
import { APPS, start, VID } from './people.js';

const limits = JSON.parse(process.env.FILES_LIMITS ?? '{}'), s = await start({ apps: [...APPS, { package: VID, filesMegabytes: 10240 }], limits: { files: { fair: 1, ...limits } } }), names = openVault(s.master), open = new Set(); let down = false;
// The app talks to this door, so the server can "go away" and come back at the same address.
const door = createDoor(c => { c.on('error', () => {}); if (down) return c.destroy(); const t = connect(new URL(s.base).port, '127.0.0.1'); open.add(c); c.on('close', () => { open.delete(c); t.destroy(); }); t.on('error', () => {}); t.on('close', () => c.destroy()); c.pipe(t).pipe(c); });
const control = createServer(async (req, res) => {
  const u = new URL(req.url, 'http://x'), p = u.searchParams, who = p.get('who') ?? 'ann'; let out = 'ok';
  try {
    if (u.pathname === '/key') { const me = await s.signIn(who, p.get('machine') ?? 'pc'), k = await s.call('POST', '/v1/apps', { app: p.get('app') ?? VID }, me.key); out = JSON.stringify(k.key ? { key: k.key, name: me.name, email: me.email } : { error: k.code ?? me.code, message: k.error ?? me.error }); }
    else if (u.pathname === '/down') { down = true; for (const c of open) c.destroy(); }
    else if (u.pathname === '/up') down = false;
    else if (u.pathname === '/break') for (const c of open) c.destroy(); // once: whoever comes again gets in
    else if (u.pathname === '/files-end') { await s.db.q('UPDATE files_items f JOIN account_users u ON u.id = f.user_id SET f.ends = 1 WHERE u.google_hash = ?', [names.hash('google', who)]); await s.server.files.sweep(); }
    else if (u.pathname === '/files-small') s.server.files.spaces.set(VID, Number(p.get('megabytes')) * 1024 * 1024);
    else if (u.pathname === '/files-biggest') s.server.files.biggest.set(VID, Number(p.get('megabytes')) * 1024 * 1024);
    else if (u.pathname === '/files-people') s.server.files.letIn(p.get('list') ?? '*');
    else if (u.pathname === '/sign-out-all') await s.call('POST', '/v1/sign-out-all', {}, (await s.signIn(who, 'control')).key);
    else if (u.pathname === '/memory') out = String(Math.round(process.resourceUsage().maxRSS / 1024)); // the most it ever had, in MB
    else if (u.pathname === '/errors') out = s.errors.map(e => e.stack).join('\n') || 'none';
    else if (u.pathname !== '/quit') { res.writeHead(404); out = 'What?'; }
    res.end(out);
  } catch (e) { res.writeHead(500).end(String(e.stack)); }
  if (u.pathname === '/quit') quit();
});
async function quit() { door.close(); control.close(); for (const c of open) c.destroy(); await s.stop(); process.exit(0); }
for (const x of ['SIGINT', 'SIGTERM']) process.on(x, quit);
const [here, there] = (process.env.PORTS ?? '8098,8097').split(',').map(Number);
await new Promise(r => door.listen(here, '127.0.0.1', r)); await new Promise(r => control.listen(there, '127.0.0.1', r));
console.log(JSON.stringify({ server: `http://127.0.0.1:${door.address().port}`, control: `http://127.0.0.1:${control.address().port}` }));
