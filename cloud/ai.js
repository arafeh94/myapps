import { need } from './refused.js';

const KB = 1024, SECOND = 1000, box64 = n => Math.ceil(n / 3) * 4; // how long n bytes are in base64
/**
 * docs/ai.md, "Limits". question, answer: bytes of JSON inside a box. room: letters of all boxes held at once; a letter of base64 takes one byte.
 * share: how much of it one person may have. With everything full that is 8 MB, next to the 12.5 MB of text that sync may work on.
 */
export const AI = { question: 64 * KB, answer: 256 * KB, life: 120 * SECOND, take: 8 * SECOND, silent: 30 * SECOND, keep: 60 * SECOND, remember: 300 * SECOND, wait: 25 * SECOND, quiet: 660 * SECOND, beat: 25 * SECOND, stall: 30 * SECOND, queue: 10 * SECOND, open: 4, all: 200, room: 8 * KB * KB, share: KB * KB, app: 20, person: 40, remembered: 20000 };
const ID = /^[0-9a-f]{32}$/, NAME = /^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$/, BASE64 = /^[A-Za-z0-9+/]+={0,2}$/;
const STATES = ['ready', 'limit', 'needs-allow', 'not-declared'], FAILED = ['off', 'no-ai', 'needs-allow', 'not-declared', 'limit', 'failed', 'unreadable', 'answer-too-big'];
const NO = { off: [409, 'No PC is ready'], 'no-ai': [409, 'The AI on the PC is not set up'], 'needs-allow': [403, 'The person has not allowed this app on the PC'], 'not-declared': [403, 'This app does not declare that it uses AI'], limit: [429, 'This app has asked enough for today'] };

/**
 * Passes locked questions from a phone to one PC of the same person, and the answer back. All of it is in memory only, and gone after a restart.
 * Nothing in here may write a box to the log or put it in an error. `tell` says a new state, or another PC, to the listeners that asked for it.
 * `picked` keeps which PC answers, the only thing that is stored: of(user), set(user, pc) and first(user, pc), which counts only when nobody picked yet.
 */
export function createAi({ store, allow, tell, picked, log, limits = {} }) {
  const L = { ...AI, ...limits }, most = { question: box64(1 + 384 + 16 + L.question + 16 + 32), answer: box64(1 + 16 + L.answer + 16 + 32) };
  /** One for each PC that is ready: { user, device, package, key, apps, ai, res, at }. In the order they came. */
  const lines = new Map();
  /** By person and id, so nobody can tell or take the ids of somebody else: { id, user, device, package (who asked), pc, box, state: sent, taken, answered or over, code, waiting }. One that is over keeps only its name for a while, so nothing is asked or given twice. */
  const questions = new Map(); let held = 0;
  const later = (ms, f) => { const t = setTimeout(f, ms); t.unref(); return t; };
  const told = { limits: { question: L.question, answer: L.answer, seconds: Math.floor(L.life / SECOND) } };

  // ---- who may ask, and who may answer
  const asker = me => { need(me.package !== store, 'My Apps itself does not ask', 403, 'not-an-app'); need(me.platform === 'android', 'On a PC an app asks My Apps there', 403, 'use-my-apps'); };
  const answerer = me => { need(me.package === store, 'Only My Apps can do that', 403, 'store-only'); need(me.platform === 'windows', 'Only a PC answers', 403, 'not-a-pc'); };
  const known = (me, id) => questions.get(`${me.user} ${id}`);
  const mine = (me, id) => { const q = known(me, id); need(q && q.device === me.device && q.package === me.package, 'No such question', 404, 'gone'); return q; };
  const given = (me, id) => { const q = known(me, id); need(q && q.pc === me.device, 'No such question', 404, 'gone'); return q; };
  const isOpen = q => q.state === 'sent' || q.state === 'taken';

  /** Whoever stops reading loses the connection, and with it what was on its way to them. */
  const hurry = res => { const t = later(L.stall, () => res.destroy()); res.on('close', () => clearTimeout(t)); };

  // ---- lines
  const say = (l, event, data) => { if (!l.res.destroyed) l.res.write(`event: ${event}\ndata: ${JSON.stringify(data)}\n\n`); };
  /** A PC without an AI says so once, for all apps. That comes before what the person allowed, but not before what the app didn't declare. */
  const of = (l, pkg) => { const s = l.apps.get(pkg) ?? 'not-declared'; return s === 'not-declared' || l.ai ? s : 'no-ai'; };
  const own = user => [...lines.values()].filter(l => l.user === user);
  /** user -> the PC that was picked, or null. Known for everybody who has had a line. */
  const choices = new Map(), reading = new Map();
  /** The one line that gets questions: of the PC that was picked, and of the first one when nobody picked. Another never steps in. */
  const answering = user => { const pc = choices.get(user), l = pc ? lines.get(pc) : own(user)[0]; return l?.user === user ? l : null; };
  function stateOf(user, pkg) { const l = answering(user); return l ? { state: of(l, pkg), pc: { id: l.device, key: l.key } } : { state: 'off', pc: null }; }
  /** Reads the choice again, and tells the PCs when it is another one. One after the other for each person, so an old answer never comes last. */
  function choose(user) {
    const now = (reading.get(user) ?? Promise.resolve()).catch(() => {}).then(async () => {
      const pc = await picked.of(user); if (choices.get(user) === pc) return;
      choices.set(user, pc); for (const l of own(user)) say(l, 'answering', { pc }); news(user);
    }).finally(() => { if (reading.get(user) === now) reading.delete(user); });
    reading.set(user, now); return now;
  }
  const news = user => tell(user, pkg => stateOf(user, pkg));
  /** One that was silent goes at once, with the questions that are still on their way to it: nobody counts those any more. */
  function drop(l, event, silent) {
    if (lines.get(l.device) !== l) return;
    lines.delete(l.device); clearInterval(l.beat); if (silent) l.res.destroy(); else l.res.end(event && `event: ${event}\ndata: {}\n\n`); hurry(l.res); news(l.user);
  }
  function appsFrom(v) {
    need(v && typeof v === 'object' && !Array.isArray(v), 'apps is missing'); const list = Object.entries(v); need(list.length <= 100, 'Too many apps');
    for (const [p, s] of list) need(p.length <= 190 && NAME.test(p) && STATES.includes(s), 'An app or its state is wrong');
    return new Map(list);
  }

  const aiFrom = v => { need(v === undefined || typeof v === 'boolean', 'ai must be true or false'); return v !== false; };

  /** The PC is ready for as long as this answer stays open. */
  function work(me, b, res) {
    answerer(me); need(b.v === 1, 'Unknown version'); const raw = typeof b.key === 'string' && b.key.length === 512 && BASE64.test(b.key) ? Buffer.from(b.key, 'base64') : null;
    need(raw?.length === 384 && raw[0] > 127 && raw[383] % 2, 'The key is wrong'); const apps = appsFrom(b.apps), hasAi = aiFrom(b.ai); if (res.destroyed) return;
    const old = lines.get(me.device); if (old) { lines.delete(me.device); clearInterval(old.beat); old.res.end('event: replaced\ndata: {}\n\n'); hurry(old.res); }
    res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-store', 'x-accel-buffering': 'no' });
    const l = { user: me.user, device: me.device, package: me.package, key: b.key, apps, ai: hasAi, res, at: Date.now() }; lines.set(me.device, l);
    l.beat = setInterval(() => { if (Date.now() - l.at > L.quiet) drop(l, null, true); else res.write(': still here\n\n'); }, L.beat); l.beat.unref();
    res.on('close', () => drop(l)); res.on('error', () => {});
    say(l, 'ready', {}); say(l, 'answering', { pc: choices.get(me.user) ?? null }); for (const q of questions.values()) if (q.pc === l.device && q.state === 'sent') hand(q, l); // what it did not take before its line broke
    news(me.user);
    // A second PC, and nobody picked: the one that answers now stays the one.
    const first = own(me.user)[0]; if (!choices.get(me.user) && first !== l) picked.first(me.user, first.device).then(() => choose(me.user)).catch(log);
  }
  async function pick(me, b) {
    answerer(me); need(typeof b.pc === 'string' && ID.test(b.pc) && await picked.set(me.user, b.pc), 'No such PC', 404, 'no-such-pc'); await choose(me.user); return { answering: b.pc };
  }
  function setApps(me, b) {
    answerer(me); const apps = appsFrom(b.apps), hasAi = aiFrom(b.ai), l = lines.get(me.device); need(l, 'This PC is not ready', 409, 'off');
    l.apps = apps; l.ai = hasAi; l.at = Date.now(); news(me.user); return {};
  }

  // ---- questions
  function hand(q, l) {
    clearTimeout(q.quiet); q.quiet = later(L.take, () => { fail(q, 'off'); drop(l, null, true); }); // it sleeps or is gone, and nobody told us
    say(l, 'question', { id: q.id, app: q.package, left: q.until - Date.now(), box: q.box });
  }
  /**
   * Makes room for a box of this person, or refuses it. When everything is full, an answer that somebody with more in here did not fetch gives way, first
   * one that no phone is reading: so a few people can't keep the rest out. `look`: only says if there would be room, because nothing has arrived yet.
   */
  function room(user, size, was = 0, look = false) {
    const busy = ok => need(ok, 'Busy. Try again in a moment.', 503, 'busy'), has = new Map(); for (const q of questions.values()) if (q.box) has.set(q.user, (has.get(q.user) ?? 0) + q.box.length);
    const own = (has.get(user) ?? 0) - was + size, go = new Set(); busy(own <= L.share);
    for (let free = L.room - held + was; free < size;) {
      let best = null; for (const q of questions.values()) if (q.state === 'answered' && !go.has(q) && has.get(q.user) > own && (!best || has.get(q.user) > has.get(best.user) || (q.user === best.user && best.giving && !q.giving))) best = q;
      busy(best); go.add(best); free += best.box.length; has.set(best.user, has.get(best.user) - best.box.length);
    }
    if (!look) for (const q of go) { const res = q.giving; over(q, 'expired'); if (res) res.destroy(); }
  }
  const letGo = q => { held -= q.box?.length ?? 0; q.box = null; };
  function over(q, code) {
    letGo(q); clearTimeout(q.quiet); clearTimeout(q.end); q.state = 'over'; q.code = code;
    clearTimeout(q.forget); q.forget = later(L.remember, () => questions.delete(`${q.user} ${q.id}`)); const w = q.waiting; if (w) { q.waiting = null; w.now(); }
  }
  /** Ends it without an answer. */
  function fail(q, code, tellPc) {
    if (q.state === 'over') return;
    const l = isOpen(q) && tellPc && lines.get(q.pc); over(q, code); if (l) say(l, 'cancelled', { id: q.id });
  }

  /** The PC that this may be sent to, or why not. */
  function ready(me, to) {
    const l = answering(me.user), state = l && (to === undefined || l.device === to) ? of(l, me.package) : 'off'; if (state !== 'ready') need(false, NO[state][1], NO[state][0], state);
    let mine = 0; for (const q of questions.values()) if (q.user === me.user && q.state !== 'over') mine++; // an answer that nobody fetched counts for its person
    need(mine < L.open, 'Too many questions at once', 429, 'too-many'); return l;
  }
  /** Before anything of a question is read. One that was asked already may come again, and only its id says so: then the rest is looked at afterwards. */
  function asks(me) {
    asker(me); allow(`ai-in ${me.user}`, 2 * L.person, 60);
    for (const q of questions.values()) if (q.user === me.user && q.device === me.device && q.package === me.package) return; ready(me);
  }
  function ask(me, b, res) {
    asker(me); need(typeof b.id === 'string' && ID.test(b.id), 'id must be 32 hex digits');
    const old = known(me, b.id); if (old) { need(old.device === me.device && old.package === me.package, 'This id is used', 409, 'id-used'); return hold(old, res); }
    need(typeof b.box === 'string' && b.box.length % 4 === 0 && BASE64.test(b.box), 'box is missing'); need(b.box.length <= most.question, 'The question is too big', 413, 'question-too-big');
    allow(`ai ${me.user}|${me.package}`, L.app, 60); allow(`ai ${me.user}`, L.person, 60);
    const l = ready(me, b.to ?? null); let all = 0; for (const q of questions.values()) if (isOpen(q)) all++;
    need(all < L.all && questions.size < L.remembered, 'Busy. Try again in a moment.', 503, 'busy'); room(me.user, b.box.length);
    const q = { id: b.id, user: me.user, device: me.device, package: me.package, pc: l.device, box: b.box, state: 'sent', until: Date.now() + L.life };
    questions.set(`${q.user} ${q.id}`, q); held += q.box.length; q.end = later(L.life, () => fail(q, 'expired', true)); hand(q, l); hold(q, res);
  }

  /** Answers when there is something to say, or that the PC still works on it. Only the newest one waits. */
  function hold(q, res) {
    const send = (body, status = 200) => { if (res.destroyed) return; res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' }); res.setTimeout(L.stall, () => res.destroy()); res.end(JSON.stringify(body)); };
    const w = { res, now() {
      clearTimeout(w.timer); if (res.destroyed) return;
      if (q.state === 'over') return q.code === 'given' ? send({ error: 'The answer was given already', code: 'given' }, 410) : send({ state: 'failed', code: q.code });
      // Given once: it is over when all of it has left. When the phone went away before that, the next one gets it.
      q.giving = res; res.on('finish', () => { q.giving = null; if (q.state === 'answered') over(q, 'given'); });
      res.on('close', () => { if (!q.giving) return; q.giving = null; const next = q.waiting; if (next && q.state === 'answered') { q.waiting = null; next.now(); } });
      send({ state: 'answered', box: q.box });
    }, still() { clearTimeout(w.timer); send({ state: 'working' }); } };
    if (res.destroyed) return;
    if (q.state === 'over' || (q.state === 'answered' && !q.giving)) return w.now();
    q.waiting?.still(); q.waiting = w; const leave = () => { if (q.waiting === w) q.waiting = null; };
    w.timer = later(L.wait, () => { leave(); w.still(); }); res.on('close', () => { clearTimeout(w.timer); leave(); });
  }

  function cancel(me, id) {
    asker(me); need(ID.test(id), 'id must be 32 hex digits'); const q = known(me, id);
    if (!q) { // it can overtake its question
      allow(`ai-cancel ${me.user}`, L.person, 60);
      if (questions.size < L.remembered) { const gone = { id, user: me.user, device: me.device, package: me.package, pc: null, box: null }; questions.set(`${me.user} ${id}`, gone); over(gone, 'cancelled'); }
    } else if (q.device === me.device && q.package === me.package) fail(q, 'cancelled', true);
    return {};
  }

  // ---- what the PC says about one
  const end = q => need(q.state !== 'over', 'That question is over', 410, q.code);
  const heard = me => { const l = lines.get(me.device); if (l) l.at = Date.now(); };
  const watch = q => { clearTimeout(q.quiet); q.quiet = later(L.silent, () => { const l = lines.get(q.pc); fail(q, 'off'); if (l) drop(l, null, true); }); };
  function take(me, id) {
    answerer(me); heard(me); const q = given(me, id); end(q); need(isOpen(q), 'It was answered already', 409, 'answered');
    if (q.state === 'sent') { q.state = 'taken'; letGo(q); } // the PC has it now
    watch(q); return { left: Math.max(0, q.until - Date.now()) };
  }
  /** Before its answer is read. Also one that has to come again, because there is no room, says that the PC is alive. */
  function expects(me, id) {
    answerer(me); heard(me); const q = given(me, id); end(q); need(isOpen(q), 'It was answered already', 409, 'answered'); if (q.state === 'taken') watch(q); return q;
  }
  function answer(me, id, b) {
    const q = expects(me, id);
    if (b.failed !== undefined) { need(FAILED.includes(b.failed), 'failed is unknown'); fail(q, b.failed); return {}; }
    need(typeof b.box === 'string' && b.box.length % 4 === 0 && BASE64.test(b.box), 'box is missing'); need(b.box.length <= most.answer, 'The answer is too big', 413, 'answer-too-big');
    room(me.user, b.box.length, q.box?.length);
    letGo(q); q.box = b.box; held += q.box.length; q.state = 'answered'; clearTimeout(q.quiet); clearTimeout(q.end); q.end = later(L.keep, () => fail(q, 'expired'));
    const w = q.waiting; if (w) { q.waiting = null; w.now(); } return {};
  }

  return {
    /** The most a body may have, in bytes: the box, and room for the slashes that Android writes as two letters. */
    most: { question: most.question + most.question / 16 + 4 * KB, answer: most.answer + most.answer / 16 + 4 * KB },
    work, setApps, pick, choose, ask, cancel, take, expects, answer, answerer, asks,
    stateOf,
    async state(me) {
      if (me.package === store) return { answering: await picked.of(me.user), pcs: own(me.user).map(l => ({ id: l.device, key: l.key })) };
      asker(me); return { ...stateOf(me.user, me.package), ...told };
    },
    get(me, id, res) { asker(me); hold(mine(me, id), res); },
    /**
     * Refuses a big body for which there is no room, before any of it is read. An answer waits a while first: it would only be sent again a second later,
     * and what is refused still has to be taken in and thrown away.
     */
    async room(me, size, wait) {
      if (size <= 64 * KB) return; const pc = me.platform === 'windows', until = Date.now() + (wait && pc ? L.queue : 0);
      for (;;) try { return room(me.user, Math.min(size, pc ? most.answer : most.question), 0, true); } catch (e) { if (Date.now() >= until) throw e; await new Promise(r => setTimeout(r, Math.min(500, L.queue))); }
    },
    /** The person pressed Allow on the phone: the PC asks there. */
    wants(me) {
      asker(me); allow(`ai-allow ${me.user}|${me.package}`, 3, 600);
      const l = answering(me.user); if (l && of(l, me.package) === 'needs-allow') say(l, 'wants', { app: me.package, from: me.device });
      return { state: stateOf(me.user, me.package).state };
    },
    /** Somebody was signed out: `wanted` says for a { user, device, package } if it is one of them. */
    hangUp(wanted) {
      for (const q of questions.values()) if (wanted(q)) fail(q, 'cancelled', true); else if (wanted({ user: q.user, device: q.pc, package: store })) fail(q, 'off');
      for (const l of [...lines.values()]) if (wanted(l)) drop(l, 'signed-out');
      for (const [user, pc] of choices) if (pc && wanted({ user, device: pc, package: store })) choose(user).catch(log); // signed out for good, or only again
    },
    /** The server stops: who waits asks again, and hears that nothing is known. */
    stop() { for (const q of questions.values()) { q.waiting?.still(); q.waiting = null; } for (const l of [...lines.values()]) drop(l); },
    /** For tests. */
    get held() { return { letters: held, questions: questions.size, open: [...questions.values()].filter(isOpen).length, lines: lines.size }; },
  };
}
