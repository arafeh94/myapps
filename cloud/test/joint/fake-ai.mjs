// The AI behind the real Relay in run.py: speaks as Claude Code does with stream-json, and answers with what it was asked. FAKE_AI is a folder:
// `out` in it means nobody is signed in, and calls.txt gets a line for each question, with its process and size but never its words.
// The instructions say what to do: hold=<ms> before the answer, bytes=<n> for an answer of that many bytes.
import { appendFileSync, existsSync } from 'node:fs'; import path from 'node:path';
const args = process.argv.slice(2), dir = process.env.FAKE_AI, signedIn = !existsSync(path.join(dir, 'out')), out = o => process.stdout.write(JSON.stringify(o) + '\n');
if (args[0] === 'auth') { out({ loggedIn: signedIn }); process.exit(0); }
/** Only \n ends a line: node:readline also splits at U+2028, which a question may have. */
let said = '', asked = false; process.stdin.setEncoding('utf8').on('data', d => { said += d; if (!asked && said.includes('\n')) { asked = true; answer(said.split('\n')[0]); } }).on('end', () => process.exit(0));
async function answer(line) {
  const all = JSON.parse(line).message.content.map(c => c.text ?? '').join(''), m = /^What the app wants from you:\n(.*?)\n\nThe text to do that with.*?\n----- begin (\w{32}) -----\n(.*)\n----- end \2 -----(?:\n|$)/s.exec(all), how = m?.[1] ?? '', text = m?.[3] ?? all, number = name => Number(new RegExp(`\\b${name}=(\\d+)`).exec(how)?.[1] ?? 0);
  appendFileSync(path.join(dir, 'calls.txt'), JSON.stringify({ pid: process.pid, at: Date.now(), bytes: Buffer.byteLength(text), model: args[args.indexOf('--model') + 1] }) + '\n');
  out({ type: 'system', subtype: 'init', session_id: 'fake', model: 'claude-haiku-5-5', tools: [], mcp_servers: [] });
  if (!signedIn) { out({ type: 'result', is_error: true, result: `Not signed in. ${text}`, session_id: 'fake' }); return; } // a CLI may repeat the question in its error
  await new Promise(r => setTimeout(r, number('hold')));
  const schema = args.includes('--json-schema') && JSON.parse(args[args.indexOf('--json-schema') + 1]), most = number('bytes'), full = `${'ZQ'}ANSWER7731 ${text}`, words = most ? full + 'y'.repeat(most - Buffer.byteLength(full)) : full;
  const parts = schema && Object.fromEntries(schema.required.map(p => [p, `${p} ${words}`]));
  if (how.includes('error')) out({ type: 'result', is_error: true, result: `I can't do this: ${text}`, session_id: 'fake' });
  else out({ type: 'result', is_error: false, result: parts ? JSON.stringify(parts) : words, ...(parts && { structured_output: parts }), session_id: 'fake', usage: { input_tokens: 1, output_tokens: 1 } });
}
