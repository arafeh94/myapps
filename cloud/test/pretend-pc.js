import { CLIP, STORE } from './people.js';
import { codeOf, lockAnswer, newPcKey, openQuestion } from './ai-box.js';

/** A PC that was off comes back with the same key. */
const keys = new Map();

/**
 * Stands in for My Apps for Windows with "AI for apps" on, for the tests of the SDK and of My Apps for Android. It keeps its line open and comes back
 * like the real one. `how` says what it does with a question:
 *   echo        answers "<instructions>|<text>"        big      answers with 256 KB
 *   wait        works on it until it is told to stop, or `let go`: then echo
 *   part        leaves one of the parts out            more     adds one
 *   deaf        says nothing at all                    wrong    answers in a box that somebody changed
 *   unreadable-once                                    anything else: fails with that code
 */
export async function pretendPc({ s, server, who, name, state = 'ready', how = 'echo' }) {
  const me = await s.signIn(who, name, STORE, { device: { platform: 'windows', name, os: 'Windows 11', machine: `machine-of-${name}-0000` } });
  const p = { device: me.device, apps: { [CLIP]: state === 'no-ai' ? 'ready' : state }, ai: state !== 'no-ai', how, heard: [], asked: [], stopped: [] }; let mine = keys.get(me.device) ?? newPcKey(), on = true, line = null, up = false; keys.set(me.device, mine); const known = new Map(), held = [];
  const call = async (path, body) => { const r = await fetch(`${server()}${path}`, { method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${me.key}` }, body: JSON.stringify(body) }); return { status: r.status, ...(await r.json()) }; };
  const patient = async f => { for (let i = 0; i < 40; i++) { try { const r = await f(); if (r.status < 500) return r; } catch { /* the server is away */ } await new Promise(r => setTimeout(r, 250)); } };
  async function question({ id, app, box }) {
    if (p.how === 'deaf') return; const say = body => patient(() => call(`/v1/ai/questions/${id}/answer`, body));
    await patient(() => call(`/v1/ai/questions/${id}/take`, {})); const had = known.get(id); if (had) return had.body && say(had.body); // never the AI twice for one id
    const q = { body: null }; known.set(id, q); if (p.how === 'unreadable-once') { p.how = 'echo'; q.body = { failed: 'unreadable' }; return say(q.body); }
    const where = { id, app, pc: me.device }; let open; try { open = openQuestion(mine.secret, where, box); } catch { q.body = { failed: 'unreadable' }; return say(q.body); }
    const said = JSON.parse(open.text), lock = m => lockAnswer(open.k, where, JSON.stringify({ v: 1, ...m })), full = m => lock({ text: m }), names = said.parts && [...said.parts, ...(p.how === 'more' ? ['more'] : [])].slice(p.how === 'part' ? 1 : 0), echo = names ? lock({ parts: Object.fromEntries(names.map(n => [n, `${n}: ${said.text}`])) }) : full(`${said.instructions ?? ''}|${said.text}`); p.asked.push({ id, app, ...said });
    if (p.how === 'wait') await new Promise(r => held.push(r));
    q.body = ['echo', 'wait', 'part', 'more'].includes(p.how) ? { box: echo } : p.how === 'big' ? { box: full('\u0645'.repeat(131000)) } : p.how === 'wrong' ? { box: echo.slice(0, -8) + 'AAAAAAA=' } : { failed: p.how }; return say(q.body);
  }
  (async () => {
    while (on) {
      try {
        line = new AbortController(); const r = await fetch(`${server()}/v1/ai/work`, { method: 'POST', signal: line.signal, headers: { 'content-type': 'application/json', authorization: `Bearer ${me.key}` }, body: JSON.stringify({ v: 1, key: mine.key, apps: p.apps, ai: p.ai }) });
        let t = ''; if (r.status === 200) for await (const x of r.body.pipeThrough(new TextDecoderStream())) {
          up = true; t += x; let i; while ((i = t.indexOf('\n\n')) >= 0) { const m = /^event: (.+)\ndata: (.+)$/.exec(t.slice(0, i)); t = t.slice(i + 2); if (!m) continue; const d = JSON.parse(m[2]); p.heard.push(m[1]); if (m[1] === 'question') question(d).catch(() => {}); if (m[1] === 'cancelled') p.stopped.push(d.id); }
        }
      } catch { /* away, or a new line is wanted */ }
      up = false; if (on) await new Promise(r => setTimeout(r, 300));
    }
  })();
  const ready = async () => { for (let i = 0; !up; i++) { if (i > 300) throw new Error('The PC has no line'); await new Promise(r => setTimeout(r, 20)); } };
  await ready();
  return Object.assign(p, {
    code: () => codeOf(mine.key), known: () => known.size,
    say: async state => { p.ai = state !== 'no-ai'; if (p.ai) p.apps = { [CLIP]: state }; await call('/v1/ai/apps', { apps: p.apps, ai: p.ai }); },
    pick: () => call('/v1/ai/answering', { pc: me.device }), letGo() { for (const f of held.splice(0)) f(); },
    newKey: async () => { keys.set(me.device, mine = newPcKey()); up = false; line.abort(); await ready(); },
    off() { on = false; line.abort(); },
  });
}
