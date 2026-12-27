// How much memory the server needs when many devices send and get 4 MB at the same moment:   node test/load.js [how many at once]
// It gets the heap that Node gives itself in the pod (256 MB of its 512). The pod's limit is 512 MB for everything.
import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
const many = Number(process.argv[2] ?? 24), MB = 1024 * 1024;
const p = spawn(process.execPath, ['--max-old-space-size=256', '--max-semi-space-size=4', '--expose-gc', fileURLToPath(new URL('./sdk-windows/serve.js', import.meta.url))], { stdio: ['ignore', 'pipe', 'inherit'] });
const { server, control } = JSON.parse(await new Promise(ok => createInterface(p.stdout).once('line', ok))), tell = async q => (await fetch(control + q, { headers: { connection: 'close' } })).text();
try {
  const keys = []; for (let i = 0; i < 6; i++) keys.push(JSON.parse(await tell(`/key?who=p${i}&machine=pc`)).key);
  console.log(`at rest ${await tell('/memory')} MB`);
  const ask = async (k, path, body) => { for (let tries = 1; ; tries++) { const t = Date.now(), r = await fetch(server + path, { method: body ? 'POST' : 'GET', headers: { authorization: `Bearer ${k}`, 'content-type': 'application/json' }, body }), b = await r.text(); if (r.status !== 503) return { status: r.status, tries, ms: Date.now() - t, length: b.length }; await new Promise(x => setTimeout(x, 1000)); } };
  const show = async (what, all) => { const r = await Promise.all(all), bad = r.filter(x => x.status !== 200); console.log(`${what}: ${r.length} at once, ${bad.length} refused, longest ${Math.max(...r.map(x => x.ms))} ms, most tries ${Math.max(...r.map(x => x.tries))}, most memory ${await tell('/memory')} MB`); if (bad.length) throw new Error(JSON.stringify(bad[0])); };
  const one = n => Array.from({ length: many }, (_, i) => i), text = { plain: 'a'.repeat(4 * MB), 'full of quotes': '{"a":"b"}'.repeat(4 * MB / 9), 'six times as long in JSON': '\u0001'.repeat(4 * MB), 'two bytes a letter': 'a\u0645'.repeat(4 * MB / 3) };
  for (const [name, data] of Object.entries(text)) {
    const at = Date.now(), body = i => JSON.stringify({ changes: [{ id: `i${i % 12}`, at: at + i, data }] });
    await show(`sending 4 MB, ${name}`, one().map(i => ask(keys[i % 6], '/v1/sync', body(i))));
    await show(`getting 4 MB, ${name}`, one().map(i => ask(keys[i % 6], '/v1/sync?after=0')));
  }
  await show('sending and getting', one().map(i => i % 2 ? ask(keys[i % 6], '/v1/sync?after=0') : ask(keys[i % 6], '/v1/sync', JSON.stringify({ changes: [{ id: 'm', at: Date.now() + i, data: text.plain }] }))));
  console.log('problems in the server: ' + await tell('/errors'));
} finally { await fetch(control + '/quit').catch(() => {}); }
