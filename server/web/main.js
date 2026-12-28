import qrcode from './qrcode.mjs';

const STORE = 'com.arafeh.myapps';
const PLATFORMS = { android: 'Android', windows: 'Windows' };
const ANDROID = { 26: '8+', 27: '8.1+', 28: '9+', 29: '10+', 30: '11+', 31: '12+', 32: '12+', 33: '13+', 34: '14+', 35: '15+', 36: '16+', 37: '17+' };
const here = /Android/i.test(navigator.userAgent) ? 'android' : /Windows/i.test(navigator.userAgent) ? 'windows' : null;
const phone = here === 'android' || /iPhone|iPad/i.test(navigator.userAgent);
const top = document.getElementById('top'), main = document.getElementById('main');
const chosen = { category: 'All', platform: null, search: '' };
let apps = null, failed = false;

// Text always goes in as text, never as HTML: names and notes come from the server.
function h(tag, attrs = {}, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (v == null || v === false) continue;
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v); else if (k === 'own') e.style.setProperty('--own', v); else e.setAttribute(k, v === true ? '' : v);
  }
  e.append(...kids.flat().filter(k => k != null && k !== false)); return e;
}
function svg(box, d, cls, fill) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'), p = document.createElementNS('http://www.w3.org/2000/svg', 'path');
  s.setAttribute('viewBox', box); s.setAttribute('aria-hidden', 'true'); if (cls) s.setAttribute('class', cls); p.setAttribute('d', d); if (fill) p.setAttribute('fill', fill); s.append(p); return s;
}
const ICONS = { android: 'M8 3h8a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2zM11 17.5h2', windows: 'M5 5h14a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zM8 20h8', find: 'M17 11a6 6 0 1 1-12 0 6 6 0 0 1 12 0zM15.5 15.5 20 20', back: 'M15 5l-7 7 7 7' };
const icon = k => svg('0 0 24 24', ICONS[k], 'i');
function code(path, label) {
  const q = qrcode(0, 'M'); q.addData(location.origin + path); q.make(); const n = q.getModuleCount(); let d = '';
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) if (q.isDark(y, x)) d += `M${x} ${y}h1v1h-1z`;
  const s = svg(`0 0 ${n} ${n}`, d, null, '#17211C'); s.setAttribute('shape-rendering', 'crispEdges');
  return h('div', { class: 'qr desk' }, s, label);
}
const size = n => n < 100 * 1024 ? `${Math.max(1, Math.round(n / 1024))} KB` : n < 10 * 1048576 ? `${(n / 1048576).toFixed(1).replace('.0', '')} MB` : `${Math.round(n / 1048576)} MB`;
const day = (d, year) => new Date(d).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', ...(year && { year: 'numeric' }) });
const last = (a, p) => a.on[p]?.[0];
const newest = a => Object.values(a.on).map(r => r[0]).sort((x, y) => y.date.localeCompare(x.date))[0];
const has = a => Object.keys(PLATFORMS).filter(p => a.on[p]);
const face = a => h('img', { class: 'icon', src: a.icon, alt: '', own: a.color, width: 52, height: 52 });
const appPath = a => `/app/${a.package}`;
const link = (href, attrs, ...kids) => h('a', { href, ...attrs }, ...kids);

async function load() {
  failed = false;
  try {
    const all = new Map();
    await Promise.all(Object.keys(PLATFORMS).map(async p => {
      const r = await fetch(`/api/apps?platform=${p}`); if (!r.ok) throw new Error(r.status);
      for (const a of (await r.json()).apps) {
        for (const r of a.releases) r.page = /^get=(https:\/\/\S+)$/m.exec(r.signed?.includes('\ninstall=package\n') ? r.signed : '')?.[1] ?? (r.signed?.includes('\ninstall=package\n') ? `/get?app=${a.package}` : undefined); // it comes from its own page, or only My Apps can install it
        const old = all.get(a.package) || { ...a, on: {}, shots: {} }; old.on[p] = a.releases; old.shots[p] = a.screenshots; all.set(a.package, old);
      }
    }));
    apps = [...all.values()].sort((a, b) => a.name.localeCompare(b.name));
  } catch { failed = true; }
  draw();
}

function bar(app) {
  const field = h('input', { type: 'search', placeholder: 'Search apps', 'aria-label': 'Search apps', value: chosen.search, autocomplete: 'off',
    oninput: e => { chosen.search = e.target.value; if (location.pathname !== '/') { go('/'); top.querySelector('input').focus(); } else body(); } });
  return h('div', { class: 'wide bar' },
    app ? link('/', { class: 'home' }, icon('back'), 'Apps') : link('/', { class: 'home' }, h('img', { src: '/web/icon.png', alt: '', width: 40, height: 40 }), 'My Apps'),
    h('label', { class: 'find' }, icon('find'), field), link('/get', { class: 'store' }, 'Get the store'));
}
function filters() {
  const press = (key, value, ...label) => { const b = h('button', { type: 'button', 'aria-pressed': String(chosen[key] === value) }, ...label);
    b.onclick = () => { chosen[key] = key === 'platform' && chosen[key] === value ? null : value; for (const x of b.parentNode.children) x.setAttribute('aria-pressed', String(x === b && chosen[key] === value)); body(); }; return b; };
  return h('div', { class: 'filters' }, h('div', { class: 'wide' },
    h('div', { class: 'tabs', role: 'group', 'aria-label': 'Kind' }, ['All', 'Games', 'Tools'].map(c => press('category', c, c))),
    h('div', { class: 'plats desk', role: 'group', 'aria-label': 'Works on' }, Object.entries(PLATFORMS).map(([p, n]) => press('platform', p, icon(p), n)))));
}

/** The app someone wanted when they came to the page with the store: the store opens on it. */
const wanted = () => location.pathname === '/get' && apps?.find(a => a.package === new URLSearchParams(location.search).get('app') && has(a).includes('windows'));
function getButton(p, cls = '') {
  const store = apps?.find(a => a.package === STORE), r = store && last(store, p);
  return r ? link(`/get/${p}${p === 'windows' && wanted() ? `/${wanted().package}` : ''}`, { class: `pill ${cls}` }, `Download for ${PLATFORMS[p]}`) : h('span', { class: 'pill off' }, `${PLATFORMS[p]}: coming soon`);
}
function hero() {
  const r = last(apps.find(a => a.package === STORE) || { on: {} }, here || 'android');
  return h('section', { class: 'hero' }, h('div', {}, h('h1', {}, phone ? 'Get My Apps' : 'Your apps, on every device'),
    h('p', {}, phone ? 'It installs and updates your apps.' : 'Install My Apps once. It keeps the others up to date.'),
    h('div', { class: 'row' }, phone ? getButton('android') : [getButton('android'), getButton('windows', 'line')]), r && h('p', { class: 'small' }, `Version ${r.versionName}`)),
    h('div', { class: 'tower' }), code('/get/android', 'Scan with your phone'));
}
function card(a) {
  const on = has(a), p = on.includes(here) ? here : on.length === 1 ? on[0] : null, r = p ? last(a, p) : newest(a);
  const wrong = phone && here && !on.includes(here);
  return h('li', { class: 'card', own: a.color }, a.banner ? h('img', { class: 'banner', src: a.banner, alt: '', loading: 'lazy' }) : h('div', { class: 'banner' }), face(a),
    h('div', {}, link(appPath(a), { class: 'name' }, a.name), h('span', { class: 'for' }, icon(p || on[0]), `${on.map(x => PLATFORMS[x]).join(', ')}${r.page ? '' : `, ${size(r.size)}`}`)),
    wrong ? h('span', { class: 'for wrong' }, 'For your PC') : link(p ? r.page || r.file : appPath(a), { class: 'pill soft', 'aria-label': `${p && r.page ? 'Get' : 'Download'} ${a.name}` }, p && r.page ? 'Get' : 'Download'));
}
function home() {
  const words = chosen.search.trim().toLowerCase();
  const list = apps.filter(a => a.package !== STORE && (chosen.category === 'All' || a.category === chosen.category) && (!chosen.platform || a.on[chosen.platform]) && (!words || `${a.name} ${a.tagline} ${a.description}`.toLowerCase().includes(words)));
  const news = apps.flatMap(a => has(a).map(p => ({ a, p, r: last(a, p) }))).filter(x => Date.now() - new Date(x.r.date) < 7 * 864e5).sort((x, y) => y.r.date.localeCompare(x.r.date)).slice(0, 5);
  const plain = !words && chosen.category === 'All' && !chosen.platform;
  return h('div', { class: 'wide' }, !words && hero(), h('h2', { class: 'title' }, words ? 'Results' : 'Apps'),
    list.length ? h('ul', { class: 'cards' }, list.map(card)) : h('p', { class: 'muted title', role: 'status' }, words ? `No app matches "${chosen.search.trim()}".` : 'No apps here yet.'),
    plain && news.length > 0 && [h('h2', { class: 'title' }, 'New this week'), h('ul', { class: 'news' }, news.map(({ a, r }) => h('li', {}, face(a), link(appPath(a), { class: 'name' }, `${a.name} ${r.versionName}`), h('span', { class: 'what' }, r.notes), h('time', { datetime: r.date }, day(r.date)))))],
    h('div', { class: 'end' }));
}

function appHead(a) {
  const on = has(a), p = on.includes(here) ? here : on[0], r = last(a, p);
  return h('div', { class: 'wide about' }, h('div', {}, h('div', { class: 'who' }, face(a), h('div', {}, h('h1', {}, a.name), h('p', { class: 'tag' }, a.tagline), facts(r, p, 'desk'))), facts(r, p, 'thin'),
    h('div', { class: 'row' }, (phone && on.includes(here) ? [here] : on).map(x => link(last(a, x).page || last(a, x).file, { class: 'pill' }, `${last(a, x).page ? 'Get' : 'Download'} for ${PLATFORMS[x]}`)), on.includes('android') && a.package !== STORE && h('span', { class: 'muted desk' }, 'Or open it in My Apps on your phone'))),
    on.includes('android') && code(appPath(a), 'Scan with your phone'));
}
const facts = (r, p, cls) => h('dl', { class: `facts ${cls}` }, [['Version', r.versionName], ...(r.page ? [] : [['Size', size(r.size)]]), [PLATFORMS[p], p === 'android' ? ANDROID[r.minOs] || `API ${r.minOs}` : r.minOs >= 22000 ? '11' : '10+']].map(([k, v]) => h('div', {}, h('dt', {}, k), h('dd', {}, v))));
function appBody(a) {
  const p = has(a).includes(here) ? here : has(a)[0], r = last(a, p), old = a.on[p].slice(1), shots = a.shots[p] || [];
  return h('div', { class: `wide more${shots.length ? '' : ' bare'}` }, shots.length > 0 && h('div', { class: 'shots', tabindex: 0, role: 'group', 'aria-label': 'Screenshots' }, shots.map((s, i) => h('img', { src: s, alt: `${a.name}, screenshot ${i + 1}` }))),
    h('div', { class: 'side' }, h('section', { class: 'box' }, h('h2', {}, "What's new"), h('p', { class: 'muted date' }, `Version ${r.versionName}, ${day(r.date, true)}`), h('p', {}, r.notes),
      old.length > 0 && h('details', {}, h('summary', {}, 'Older versions'), h('ul', {}, old.map(o => h('li', {}, `${o.versionName}, ${day(o.date, true)}`, !o.page && link(o.file, { 'aria-label': `Download version ${o.versionName}` }, 'Download')))))),
    h('section', { class: 'box' }, h('h2', {}, 'About this app'), h('p', {}, a.description), h('span', { class: 'chip' }, a.category.replace(/s$/, '')))));
}
function getPage() {
  const store = apps.find(a => a.package === STORE) || { on: {} };
  const way = (p, art, steps) => { const r = last(store, p); return h('section', { class: 'way' }, h('div', { class: 'art' }, art), h('div', { class: 'in' }, h('h2', {}, icon(p), PLATFORMS[p], h('span', {}, r ? size(r.size) : '')), h('ol', { class: 'steps' }, steps.map(s => h('li', {}, s))), getButton(p))); };
  const ways = { android: way('android', phone ? h('div', { class: 'tower' }) : code('/get/android', ''), [phone ? 'Tap Download' : 'Scan the code with your phone', 'Open the file when it has downloaded', 'Allow your browser to install apps, if asked']),
    windows: way('windows', h('img', { src: '/web/laptop.svg', alt: '', width: 300, height: 268 }), ['Download the installer on that PC', 'Open it. If Windows warns you, choose More info', wanted() ? `Choose Run anyway. My Apps opens on ${wanted().name}` : 'Choose Run anyway. My Apps opens by itself']) };
  return h('div', { class: 'wide get' }, h('h1', {}, 'Get My Apps'), h('p', { class: 'muted' }, wanted() ? `${wanted().name} installs from My Apps. Free, no account needed.` : 'Free for anyone. No account needed.'), h('div', { class: 'pair' }, ways.android, ways.windows), h('p', { class: 'muted' }, 'After this, My Apps updates itself.'), h('div', { class: 'end' }));
}

const say = (title, text, ...more) => h('div', { class: 'empty' }, h('div', { class: 'tower gone' }), h('h2', {}, title), h('p', { class: 'muted' }, text), ...more);
const waiting = () => h('div', { class: 'wide', 'aria-busy': 'true', 'aria-label': 'Loading' }, ...[276, 32, 288].map(x => { const e = h('div', { class: 'wait' }); e.style.height = `${x}px`; e.style.marginTop = '24px'; return e; }));
const current = () => { const m = /^\/app\/([\w.]+)$/.exec(location.pathname); return m && apps?.find(a => a.package === m[1]); };

function body() {
  const p = location.pathname;
  if (failed) return main.replaceChildren(say("Can't reach the store", 'Check your connection, then try again.', h('button', { class: 'pill', type: 'button', onclick: () => { failed = false; body(); load(); } }, 'Try again')));
  if (!apps) return main.replaceChildren(waiting());
  const a = current();
  main.replaceChildren(p === '/' ? home() : p === '/get' ? getPage() : a ? appBody(a) : say('This page is not here', 'The app may have been removed.', link('/', { class: 'pill' }, 'See all apps')));
}
function draw() {
  const a = current(), typing = document.activeElement?.type === 'search';
  top.className = a ? 'app' : ''; if (a) top.style.setProperty('--own', a.color);
  top.replaceChildren(bar(a), ...(a ? [appHead(a)] : location.pathname === '/' ? [filters()] : []));
  document.title = a ? `${a.name} - My Apps` : location.pathname === '/get' ? 'Get My Apps' : 'My Apps';
  body(); if (typing) top.querySelector('input').focus();
}
function go(path) { history.pushState(null, '', path); draw(); scrollTo(0, 0); }
document.addEventListener('click', e => {
  const l = e.target.closest?.('a'); if (!l || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey || l.origin !== location.origin) return;
  if (l.pathname === '/' || l.pathname === '/get' || l.pathname.startsWith('/app/')) { e.preventDefault(); if (l.pathname === '/') chosen.search = ''; go(l.pathname + (l.pathname === '/get' ? l.search : '')); main.focus({ preventScroll: true }); }
});
addEventListener('popstate', draw);
draw(); load();
