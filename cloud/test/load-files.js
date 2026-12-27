// How much memory the server needs with every place for files taken, by lines of any speed:   node test/load-files.js [MB of each file]
// It gets the heap that it has in the pod (deploy/cloud.yaml: 256 MB). The pod's limit is 1 GB for everything.
import { spawn } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { request } from 'node:http';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
const MB = 1024 * 1024, size = Number(process.argv[2] ?? 48) * MB, PART = 8 * MB, people = 20;
const p = spawn(process.execPath, ['--max-old-space-size=256', '--max-semi-space-size=4', fileURLToPath(new URL('./files-server.js', import.meta.url))], { stdio: ['ignore', 'pipe', 'inherit'], env: { ...process.env, PORTS: '0,0', FILES_LIMITS: '{"free":0}' } });
const { server, control } = JSON.parse(await new Promise(ok => createInterface(p.stdout).once('line', ok))), tell = async q => (await fetch(control + q)).text(); let n = 0;
const from = () => `10.1.${n++ >> 8 & 255}.${n & 255}`, ask = async (k, at, body = {}) => { const r = await fetch(`${server}/v1/files${at}`, { method: 'POST', headers: { authorization: `Bearer ${k}`, 'content-type': 'application/json', 'x-forwarded-for': from() }, body: JSON.stringify(body) }), j = await r.json(); if (!r.ok) throw new Error(JSON.stringify(j)); return j; };
const data = randomBytes(PART), whole = createHash('sha256'); for (let at = 0; at < size; at += PART) whole.update(data.subarray(0, Math.min(PART, size - at))); const right = whole.digest('hex');
async function up(k) {
  const id = randomBytes(16).toString('hex'), m = await ask(k, '', { id, size, type: 'video/mp4', days: 1 }); let at = 0;
  while (at < size) { const r = await fetch(`${server}/v1/files/${id}/data`, { method: 'PUT', headers: { authorization: `Bearer ${m.ticket}`, 'upload-offset': String(at), 'x-forwarded-for': from() }, body: data.subarray(0, Math.min(PART, size - at)) }), j = await r.json(); if (!r.ok) throw new Error(JSON.stringify(j)); at = j.file.received; }
  return id;
}
/** `slow`: reads nothing for a while, so all that the server would hold for it is held. */
async function down(k, id, slow) {
  const { ticket } = await ask(k, `/${id}/get`), sum = createHash('sha256');
  return new Promise((ok, no) => request(`${server}/v1/files/${id}/data`, { headers: { authorization: `Bearer ${ticket}`, 'x-forwarded-for': from() } }, r => { if (r.statusCode !== 200) no(new Error(`${r.statusCode}`)); r.on('data', d => sum.update(d)); r.on('end', () => sum.digest('hex') === right ? ok() : no(new Error('other bytes came'))); r.on('error', no); if (slow) { r.pause(); setTimeout(() => r.resume(), 8000); } }).on('error', no).end());
}
try {
  const keys = []; for (let i = 0; i < people; i++) keys.push(JSON.parse(await tell(`/key?who=p${i}`)).key);
  console.log(`at rest ${await tell('/memory')} MB`); const show = async (what, all) => { const t = Date.now(), r = await Promise.all(all), s = (Date.now() - t) / 1000; console.log(`${what}: ${r.length} at once, ${Math.round(r.length * size / MB / s)} MB/s, most memory ${await tell('/memory')} MB`); return r; };
  const ids = await show('sending', keys.flatMap(k => [up(k), up(k)]));
  await show('getting', keys.flatMap((k, i) => [0, 1].map(j => down(k, ids[i * 2 + j], false))));
  await show('sending and getting, a third of them slow', keys.flatMap((k, i) => [up(k), up(k), down(k, ids[i * 2], true), down(k, ids[i * 2 + 1], false)]));
  console.log('problems in the server: ' + await tell('/errors'));
} finally { await fetch(control + '/quit').catch(() => {}); }
