'use strict';
// Puts the pages on the screen, keeps them up to date without losing focus or typed text, and carries out the buttons.
/** Changes the old markup into the new one, piece by piece, so typing, focus, scrolling and running movements survive. */
function morph(a, b) {
  const old = [...a.childNodes], now = [...b.childNodes];
  now.forEach((y, i) => {
    const x = old[i]; if (!x) return a.append(y);
    if (x.nodeType !== y.nodeType || x.nodeName !== y.nodeName || (x.id || '') !== (y.id || '')) return a.replaceChild(y, x);
    if (x.nodeType !== 1) { if (x.data !== y.data) x.data = y.data; return; }
    if (y.dataset.own || y.classList.contains('lens')) return;
    for (const q of [...x.attributes]) if (!y.hasAttribute(q.name) && !(q.name === 'open' && x.nodeName === 'DETAILS')) x.removeAttribute(q.name);
    for (const q of y.attributes) if (x.getAttribute(q.name) !== q.value) x.setAttribute(q.name, q.value);
    morph(x, y);
    if (x !== document.activeElement && y.dataset.bind) { if (y.type === 'checkbox') x.checked = y.checked; else if (x.value !== y.value) x.value = y.value; }
  });
  for (const x of old.slice(now.length)) x.remove();
}
const swap = (e, html) => { const t = document.createElement(e.nodeName); t.innerHTML = html; morph(e, t); };

let shown = '', entered = 0, handed = 0, holding = null, ht;
const seen = new Set(); // pages that already came in once: after that they are just there
// ---------- what was pressed, and how it answers ----------
let pressed = null, byMouse = false, spot = [0, 0];
/** What you pressed grows into what it opens, and goes back when you leave. The menu and the keyboard are used all day, so they switch at once. */
function grow(from, to, change) {
  if (!from?.isConnected || from.ownerDocument !== document || !byMouse || calm.matches || !document.startViewTransition || document.hidden) return change();
  from.style.viewTransitionName = 'grow';
  const t = document.startViewTransition(() => { change(); from.style.viewTransitionName = ''; const e = to(); if (e) e.style.viewTransitionName = 'grow'; });
  t.ready.catch(() => {}); t.finished.finally(() => { const e = to(); if (e) e.style.viewTransitionName = ''; }).catch(() => {});
}
/** Buttons that wait for an answer turn into a progress bar, then into a tick. The page redraws in between, so the state is kept here. */
const answers = new Map();
function dress() {
  for (const e of $$('.btn.going,.btn.did')) if (!answers.has(e.id)) e.classList.remove('going', 'did');
  for (const [k, c] of answers) { const e = id(k); if (e) { e.classList.toggle('going', c === 'going'); e.classList.toggle('did', c === 'did'); } }
}
function answering() {
  const b = pressed, k = b?.matches?.('.btn[id]:not(.hold)') ? b.id : ''; if (!k) return () => {};
  answers.set(k, 'going'); dress(); const t0 = performance.now();
  return ok => setTimeout(() => { if (ok) { answers.set(k, 'did'); setTimeout(() => { answers.delete(k); dress(); }, 1000); } else answers.delete(k); dress(); }, Math.max(0, 260 - (performance.now() - t0)));
}
/** Puts the violet mark behind the open item. It glides after a press, and is simply there otherwise. */
function place(l, c, tall) {
  if (!l) return; l.style.opacity = c ? 1 : 0; if (!c) return;
  const still = !l.style.width || !byMouse; if (still) l.style.transition = 'none';
  l.style.transform = `translate(${c.offsetLeft}px,${tall ? c.offsetTop : 0}px)`; l.style.width = c.offsetWidth + 'px'; if (tall) l.style.height = c.offsetHeight + 'px';
  if (still) { l.offsetWidth; l.style.transition = ''; }
}
const pillsNow = () => { for (const x of $$('.pills')) place(x.querySelector('.lens'), x.querySelector('[aria-pressed=true]')); place($('.rail .lens'), $('.rail [aria-current]'), true); };
addEventListener('resize', () => { const m = byMouse; byMouse = false; pillsNow(); byMouse = m; });
function draw(enter) {
  if (holding) return; root.dataset.t = S.theme; root.classList.toggle('stale', S.lost);
  const foc = document.activeElement?.id, sel = document.activeElement?.selectionStart, html = shell();
  if (enter && N?.v && !seen.has(S.page)) { seen.add(S.page); entered = Date.now(); setTimeout(() => { id('page')?.classList.remove('enter'); }, 1300); }
  const waited = !!$('#page .load');
  if (enter || html !== shown) { if (enter && id('page')) id('page').innerHTML = ''; shown = html; swap(id('ui'), html); if (enter) $('main')?.scrollTo(0, 0); }
  if (Date.now() - entered < 1200) id('page')?.classList.add('enter');
  if (waited && !$('#page .load')) { handed = Date.now(); setTimeout(() => id('page')?.classList.remove('hand'), 480); }
  if (Date.now() - handed < 450) id('page')?.classList.add('hand');
  pop(); pillsNow(); dress(); pack(); if (N?.v) paint(); refocus(foc, sel); small();
}
function refocus(f, sel) { const e = f && id(f); if (e && e !== document.activeElement) { e.focus({ preventScroll: true }); if (sel != null) try { e.setSelectionRange(sel, sel); } catch {} } }
function shell() {
  const alone = x => `<div class="shell"><main style="grid-column:1/-1;grid-row:1/-1"><div id="page">${x}</div></main></div>`;
  if (!N) return alone(S.lost || S.fault ? `<section class="card"><div class="empty"><h2>${S.lost ? 'AI Pulse is closed' : 'AI Pulse could not read your computer'}</h2><p>${esc(S.fault || 'Open it again from the folder where you unpacked it. This page comes back by itself.')}</p></div></section>` : skeleton());
  if (S.compact && !pip) return `<div class="desk ${S.alone ? 'own' : ''}">${mini()}</div>`;
  if (!N.v) return alone(`<section class="card"><div class="empty"><h2>No computer yet</h2><p>${esc(N.note)}</p>${N.server ? `<div class="act">${btn('Add a computer', 'sheet', 'pair', 'go')}${btn('Sign out', 'signout')}</div>` : ''}</div></section>`);
  const n = N.open.length, h = H(), hosts = [...(N.hosts.length > 1 ? [{ id: 'all', name: 'All computers' }] : []), ...N.hosts], cur = all() ? 'all' : one(), hosted = !['settings', 'automation'].includes(S.page), live = N.fresh && !S.lost;
  const note = S.lost ? `${dot('bad', 'AI Pulse is closed')}<span class="grow">These are the last readings, from ${clock(N.now)}. Open AI Pulse again and this page comes back.</span>` : hosted && !all() && !N.fresh ? `${dot(h.state === 'live' ? 'warn' : 'off', h.state === 'live' ? 'No new readings' : h.name + ' is off')}<span class="grow">${N.at ? `Last seen ${ago(N.at).toLowerCase()}. ` : ''}You see what was recorded before.${N.note ? ' ' + esc(N.note) : ''}</span>` : N.note ? `${dot('warn', 'Good to know')}<span class="grow">${esc(N.note)}</span>` : '';
  return `<div class="shell ${S.thin ? 'thin' : ''}"><header><img class="logo" src="/wordmark.png" alt="AI Pulse">${N.mode === 'demo' ? '<span class="word demo">Demo data</span>' : N.locked ? '<span class="word demo">New version</span>' : ''}<select class="sel" id="hostsel" aria-label="Computer">${hosts.map(x => `<option value="${esc(x.id)}" ${x.id === cur ? 'selected' : ''}>${esc(x.name)}${x.state && x.state !== 'live' ? ' (off)' : ''}</option>`).join('')}</select><button class="search" id="b-find" ${go('sheet', 'find')}>${I.lens}<span>Go to a page, sensor, model or agent</span><kbd>Ctrl K</kbd></button><button class="btn sm flt" id="b-filter" aria-pressed="${!!(S.model || S.agent || S.lab)}" title="Show only one model, agent or lab on every page" ${go('sheet', 'filter')}>${I.funnel}<span>Filter</span></button><span class="grow"></span>${N.test?.running || N.lab ? `<button class="word" ${go('set', N.lab ? 'ag:labs' : 'ag:test')} data-page="agents">${EQ}${N.lab ? 'Recording a lab' : 'Test running'}</button>` : ''}<button class="prob ${n ? 'on' : ''}" id="b-prob" ${go('page', 'alerts')}>${I.alerts}<b>${n || 'No'}</b> open ${n === 1 ? 'problem' : 'problems'}</button><button class="ico" id="b-theme" aria-label="${S.theme === 'dark' ? 'Light' : 'Dark'} colours" title="Light or dark" ${go('theme')}>${swapIcon(S.theme === 'dark', I.moon, I.sun)}</button><button class="btn cpt" id="b-small" title="Small window that stays on top" ${go('compact')}>Compact ${I.small}</button></header>
  <nav class="rail" aria-label="Pages"><button class="it fold" id="fold" ${go('thin')} aria-label="${S.thin ? 'Open the menu' : 'Collapse the menu'}">${I.fold}<span>Collapse menu</span></button><ul class="nav1"><i class="lens"></i>${NAV().map(([k, t]) => { const c = k === 'alerts' ? n : k === 'automation' ? N.waiting : 0; return `<li><button class="it" id="n-${k}" title="${t}" ${S.page === k ? 'aria-current="page"' : ''} ${go('page', k)}>${I[k]}<span class="grow">${t}</span>${c ? `<span class="cnt ${k === 'alerts' ? 'bad' : ''}" aria-label="${c} open">${c}</span>` : ''}</button></li>`; }).join('')}</ul></nav>
  <main tabindex="-1">${chips()}${note ? `<div class="card lost">${note}</div>` : ''}<div id="page">${P[S.page]()}</div></main>
  <footer><i class="st ${live ? 'ok live' : 'bad'}"></i><span class="grow cut">${live ? 'Live' : 'Last reading'} · ${esc(h.name)} · ${esc(N.platform)} · ${day(N.at)} ${new Date(N.at * 1000).toLocaleTimeString('en-GB')} · ${Intl.DateTimeFormat().resolvedOptions().timeZone} · ${plural(n, 'open alert')} · ${N.waiting ? plural(N.waiting, 'job') + ' waiting for you' : 'all jobs fine'} · v${esc(N.version)}</span>${worry() ? `<button class="btn sm" id="ft-ex" ${go('explain', worry().id)}>Explain</button>` : ''}</footer></div>
  <button class="askp" id="b-ask" ${go('sheet', 'chat')} aria-expanded="${S.sheet === 'chat'}"><canvas class="ecg" id="ecg" data-own="1" role="img" aria-label="Heartbeat of the GPU" title="Beats faster when the GPU works harder"></canvas><span>Ask Pulse</span></button>`;
}
/** What every page is limited to now, each with its own way out. */
const chips = () => { const L = [['model', S.model, 'Model'], ['agent', S.agent, 'Agent'], ['lab', S.lab && (S.labName || 'Lab'), 'Lab']].filter(x => x[1]); return L.length ? `<div class="chips" role="status"><span>Showing only</span>${L.map(([k, v, t]) => `<button class="btn sm" id="ch-${k}" ${go('unfilter', k)} aria-label="Remove the filter ${esc(v)}">${t}: <b class="cut">${esc(v)}</b>${I.x}</button>`).join('')}<button class="lnk" id="ch-all" ${go('nofilter')}>Clear all</button>${['hardware', 'sensors', 'disk', 'drive', 'cluster', 'automation', 'settings', 'alerts'].includes(S.page) ? '<span class="sub">This page shows the whole computer.</span>' : ''}</div>` : ''; };
let sheetShown = '';
/** The other times, and a time of your own. */
function times(m) {
  const P = m.kind === 'period', list = P ? MOREP : [RANGES[0], RANGES[4], RANGES[5]], on = v => P ? S.period === v : !S.until && S.range === v;
  return `<div class="menu when-menu" role="dialog" aria-label="Choose a time" style="left:${m.x}px;top:${m.y}px;transform-origin:${m.ox}px ${m.oy}px"><div class="shelf">${list.map(([v, t]) => `<button class="btn sm" id="tm-${v}" aria-pressed="${on(v)}" ${go('set', `${m.kind}:${v}`)}>${t}</button>`).join('')}</div><p class="lab">Your own time</p>${field('From', 'f.from', { type: P ? 'date' : 'datetime-local' })}${field('To', 'f.to', { type: P ? 'date' : 'datetime-local', note: P ? 'This day is included.' : 'Leave it empty to follow the time until now.' })}${S.f.when ? `<p class="e" role="alert">${esc(S.f.when)}</p>` : ''}<button class="btn go" id="tm-go" ${go('ownwhen', m.kind)}>Show this time</button></div>`;
}
function pop() {
  let h = '';
  if (S.menu?.kind) h += times(S.menu);
  else if (S.menu) h += `<div class="menu" role="menu" style="left:${S.menu.x}px;top:${S.menu.y}px;transform-origin:${S.menu.ox}px ${S.menu.oy}px">${BOARDS().map((b, i) => [i, b.n]).map(([v, t]) => `<button role="menuitem" id="mb${v}" ${String(S.board) === String(v) ? 'aria-current="true"' : ''} ${go('board', v)}>${esc(t)}</button>`).join('')}<button role="menuitem" id="mbn" ${go('newboard')}>+ New board</button><button role="menuitem" id="mba" ${go('boardsall')}>Save all boards as a file</button><label role="menuitem" class="filepick" tabindex="0">Open a board file<input type="file" id="boardin" accept=".json,application/json"></label>${(ask('boards', 300).data?.old || []).filter(o => !BOARDS().some(b => b.n === o.name)).map((o, i) => `<button role="menuitem" id="mbo${i}" ${go('oldboard', o.name)}>Bring over “${esc(o.name)}”</button>`).join('')}</div>`;
  id('ui').inert = !!S.sheet && S.sheet !== 'chat'; if (S.sheet) { const [t, b] = SHEET[S.sheet](), wide = ['report', 'trace', 'rule', 'hub'].includes(S.sheet), full = ['big', 'sensor'].includes(S.sheet); if (S.sheet !== 'chat') h += `<div class="veil under" id="veil" ${go('shut')}></div>`; h += `<div class="sheet ${wide ? 'broad' : full ? 'full' : S.sheet === 'find' ? 'finder' : ''}" id="sheet-${S.sheet}" role="dialog" ${S.sheet === 'chat' ? '' : 'aria-modal="true"'} aria-label="${t}" ${S.sheet === 'chat' ? 'style="height:calc(100% - 28px)"' : ''}><div class="hd"><h2 class="cut">${t}</h2><button class="ico" id="shut" aria-label="Close" ${go('shut')}>${I.x}</button></div>${b}</div>`; }
  if (S.toast) h += `<div class="toast" id="toast">${S.toast[3] === 'ok' ? `<i class="tk">${I.tick}</i>` : S.toast[3] === 'bad' ? '<i class="st bad"></i>' : ''}<span>${esc(S.toast[0])}</span>${S.toast[1] ? `<button id="undo" ${go('undo')}>${S.toast[2] || 'Undo'}</button>` : ''}</div>`;
  if (h !== sheetShown) { sheetShown = h; swap(id('pop'), h); pillsNow(); }
  if (S.sheetNew) { S.sheetNew = false; $('.sheet')?.classList.add('in'); }
}
let tt; const toast = (t, undo, word, kind) => { S.toast = [t, undo, word, kind]; id('say').textContent = t; clearTimeout(tt); tt = setTimeout(() => { S.toast = null; pop(); }, undo ? 7000 : 4500); pop(); };
let opener = null; const open = s => {
  if (s === 'chat' && S.sheet === 'chat') return A.shut();
  const from = pressed, big = byMouse && from?.isConnected && !calm.matches && document.startViewTransition; if (!S.sheet) opener = document.activeElement?.id || from?.id;
  grow(from, () => $('.sheet'), () => { S.menu = null; S.sheet = s; S.sheetNew = !big; draw(); (id('cq') || id('fq') || id('shut'))?.focus(); });
};
/** Asks the app to do something, says what came of it, and shows the reason when it can't. */
async function doIt(name, body, done) {
  const said = answering(), quiet = pressed?.matches?.('.sw');
  try { const r = await act(name, body); said(true); if (done !== false) toast(typeof done === 'string' ? done : r.text, null, null, quiet ? '' : 'ok'); draw(); return r; } catch (e) { said(false); toast(e.message, null, null, 'bad'); draw(); return null; }
}

// ---------- the small window that stays on top ----------
// In its own window AI Pulse turns that window small and back. In a browser tab it can't, so there it opens a small one beside the tab.
let pip = null, own = '', naming = false, glass = false; try { own = sessionStorage.getItem('aipulse-own') || ''; } catch {}
if (own) S.compact = S.alone = true;
const keepOwn = v => { own = v; S.alone = !!v; try { v ? sessionStorage.setItem('aipulse-own', v) : sessionStorage.removeItem('aipulse-own'); } catch {} };
const pause = ms => new Promise(r => setTimeout(r, ms));
async function named(t, state) {
  const was = document.title; naming = true; document.title = 'AI Pulse ' + t;
  try { return (await act('window', { id: t, state, host: one() })).own; } catch { return false; } finally { naming = false; document.title = was; }
}
/** Makes the window as large as what is in it. The browser's own frame is unknown here, so it asks for the difference and looks again. */
async function snug() {
  for (let i = 0; i < 5 && own; i++) {
    await pause(i ? 140 : 40); const m = $('.mini'); if (!m) return;
    const r = devicePixelRatio, dx = Math.round(((S.mv ? 300 : 640) - innerWidth) * r), dy = Math.round((m.offsetHeight - innerHeight) * r);
    if (Math.abs(dx) < 3 && Math.abs(dy) < 3) return;
    try { await act('window', { id: own, state: 'size', dx, dy }); } catch { return; }
  }
}
document.addEventListener('visibilitychange', () => { if (glass && !document.hidden) { glass = false; act('window', { state: 'glass-off' }).catch(() => {}); } });
function small() { if (!pip) return; const r = pip.document.body.firstElementChild; r.dataset.t = S.theme; swap(r, N?.v ? mini() : ''); }
/** Shows AI Pulse once which window this page is in, so nothing changes in its title when it moves later. */
let me = '', met = null;
const meet = () => met ??= (async () => { me = uid(); if (!await named(me, 'meet')) met = null; })();
/** The small window gets ready while the mouse is on its way to the button. */
document.addEventListener('pointerover', e => { if (met && e.target.closest?.('.cpt')) act('window', { id: me, state: 'meet', host: one() }).catch(() => {}); });
async function compact() {
  if (pip) return pip.close();
  if (S.compact) { const t = own; S.compact = false; keepOwn(''); if (t) await named(t, 'full'); return draw(true); }
  // On Windows a glass window of AI Pulse itself takes over, and this window waits behind it.
  try { await meet(); if ((await act('window', { id: me, state: 'glass', host: one() })).glass) { glass = true; return; } } catch {}
  const alone = matchMedia('(display-mode: standalone)').matches;
  for (let i = 0; i < (alone ? 3 : 1); i++) { const t = uid(); if (await named(t, 'compact')) { S.compact = true; keepOwn(t); draw(true); return snug(); } }
  // In its own window it never opens a second one.
  if (alone || !window.documentPictureInPicture) { S.compact = true; return draw(true); }
  try {
    pip = await documentPictureInPicture.requestWindow({ width: S.mv ? 300 : 640, height: S.mv ? 560 : 300 }); const d = pip.document; d.title = 'AI Pulse'; d.body.className = 'pip';
    for (const f of ['app']) { const l = d.createElement('link'); l.rel = 'stylesheet'; l.href = location.origin + `/${f}.css`; d.head.append(l); }
    const svg = $('body>svg').cloneNode(true), r = d.createElement('div'); r.className = 'app'; d.body.append(r, svg); d.addEventListener('click', press1); pip.addEventListener('pagehide', () => { pip = null; draw(); }); draw();
  } catch { pip = null; S.compact = true; draw(true); }
}

// ---------- what the buttons do ----------
const visit = pg => { const from = pressed; grow(from?.closest?.('.rail,.sheet,.menu') ? null : from, () => null, () => go1(pg)); };
const go1 = pg => { const same = S.page === pg; S.page = pg; S.find = false; S.menu = null; S.q = ''; S.sheet = null; S.edit = false; S.cur = null; S.f = {}; S.models = null; S.tested = null; S.sched = null; if (!same) S.keep = {}; if (location.hash.slice(1) !== pg) location.hash = pg; draw(true); $('.rail [aria-current]')?.scrollIntoView({ block: 'nearest', inline: 'center' }); };
const saveBoards = () => act('boards', { boards: S.boards }).catch(e => toast(e.message));
const uid = () => crypto.randomUUID().replaceAll('-', ''), alertsNow = () => ask(`alerts?host=${enc(one())}`, 5).data;
const change = (c, done) => doIt('alert', { change: c }, done);
const report = async r => { if (r?.file) { S.report = r.file; open('report'); } };
const fit = t => { const a = nowS() - t; return RANGES.find(r => r[0] >= S.range && a <= r[0])?.[0] || RANGES.find(r => a <= r[0])?.[0] || 2592000; };
const local = t => { const d = new Date(t * 1000 - new Date().getTimezoneOffset() * 6e4); return d.toISOString().slice(0, 16); }, hhmm = m => `${String(m / 60 | 0).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`, mins = s => { const [h, m] = (s || '0:0').split(':').map(Number); return h * 60 + m; };
/** Opens a small panel at the button, growing from the point that was pressed. */
function popAt(b, w, more) {
  const q = b.getBoundingClientRect(), o = root.getBoundingClientRect(), x = Math.max(10, Math.min(q.left - o.left, o.width - w - 10)), y = q.bottom - o.top + 6;
  S.menu = { x, y, ox: byMouse ? Math.round(spot[0] - o.left - x) : 30, oy: byMouse ? Math.round(spot[1] - o.top - y) : 0, ...more }; pop(); pillsNow();
}
function boardsFile(list, name) {
  const back = Object.fromEntries(Object.entries(OLD).map(([a, c]) => [c, a])), a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([JSON.stringify({ format: 'aipulse-dashboards', version: 1, dashboards: list.map(b => ({ name: b.n, seconds: S.range, widgets: b.w.map(([k, x]) => ({ widget: k.startsWith('s:') ? 'chart:' + k.slice(2) : k.startsWith('n:') ? 'metric:' + k.slice(2) : back[k] || k, width: Math.min(4, x * 2) })) })) }, null, 2)], { type: 'application/json' }));
  a.download = name.replace(/[^\w -]/g, '') + '.json'; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000); toast('Saved in your downloads', null, null, 'ok');
}
const ALLP = ['overview', 'settings', 'automation', 'usage'];
/** The moment someone clicked in a chart: the busy spell it is in, or the minutes around it. */
const lookAt = t => { const s = spells().find(x => t >= x.start - S.range * .008 && t <= x.end + S.range * .008); S.focus = s ? { t: s.peak, metric: s.metric, start: s.start, end: s.end } : { t, metric: '', start: t - S.range * .004, end: t + S.range * .004 }; S.sheet = null; S.page === 'investigate' ? draw() : visit('investigate'); };
const A = {
  page: visit, again: u => { const c = known.get(u); if (c) c.at = 0; draw(); },
  host: k => { S.host = k; save('host', k); S.back = null; S.focus = null; S.model = S.agent = S.lab = S.src = ''; S.keep = {}; known.clear(); if (k === 'all' && !ALLP.includes(S.page)) S.page = 'overview'; tick(); draw(true); },
  set: (v, b) => { const i = v.indexOf(':'), k = v.slice(0, i), x = v.slice(i + 1); S[k] = k === 'range' ? +x : x; if (['range', 'period'].includes(k)) save(k, x); if (k === 'range') { S.until = 0; S.back = null; } if (['range', 'period'].includes(k)) S.menu = null; if (k === 'sto') S.path = []; if (k === 'ag') { S.q = ''; S.find = false; } if (k === 'range' && S.focus && nowS() - S.focus.t > S.range) S.focus = null; if (b?.dataset.page) return visit(b.dataset.page); draw(); },
  theme: () => { S.theme = S.theme === 'dark' ? 'light' : 'dark'; save('theme', S.theme); draw(); }, thin: () => { S.thin = !S.thin; save('thin', S.thin ? '1' : ''); draw(); }, compact, mv: () => { S.mv = !S.mv; save('tall', S.mv ? '1' : ''); try { pip?.resizeTo(S.mv ? 320 : 660, S.mv ? 600 : 340); } catch {} draw(); snug(); }, mo: () => { S.mo = !S.mo; draw(); snug(); },
  unfilter: k => { if (k === 'lab') return A.labtime(''); S[k] = ''; S.keep = {}; tick(); draw(); }, nofilter: () => { S.model = S.agent = ''; S.keep = {}; if (S.lab) A.labtime(''); tick(); draw(); },
  /** A lab sets the time of every chart to when it ran. Without one, the time from before comes back. */
  labtime: v => {
    const l = ask(`filters?host=${enc(S.host || one())}`, 30).data?.labs.find(x => x.id === v);
    if (l) { if (!S.beforeLab) S.beforeLab = [S.range, S.until, S.period]; const a = Math.floor(l.start) - 30, z = Math.max(Math.ceil(l.end) + 30, a + 300); S.lab = v; S.labName = l.name; S.range = Math.min(z - a, 31 * 86400 - 120); S.until = Math.min(z, Math.floor(nowS())); S.period = `custom:${a}:${z}`; }
    else { S.lab = ''; if (S.beforeLab) [S.range, S.until, S.period] = S.beforeLab; S.beforeLab = null; } S.back = null; S.focus = null; draw();
  },
  repair: () => doIt('capture-repair'), adapter: v => doIt('adapter', { id: v, host: one() }, false).then(tick),
  gsave: async () => { if (await doIt('drive-client', { id: S.f.gid?.trim() || ask('settings', 15).data?.driveClient || '', secret: S.f.gsec || '' })) { S.f.gid = S.f.gsec = ''; A.shut(); } }, gforget: async () => { S.sheet = null; await doIt('drive-client', { id: '' }); },
  pull: v => { S.pulls = true; doIt('model-pull', { model: v }, false); }, pullstop: () => doIt('model-pull-stop'), trayon: async () => { const d = ask('settings', 15).data; d.tray = !d.tray; draw(); flip('sw-tray'); await doIt('tray', { on: d.tray }, d.tray ? 'It stays by the clock' : 'It closes with the window'); },
  apprestart: () => doIt('restart', {}, 'Restarting. This page comes back by itself'), hubdo: async (n, b) => { S.sheetHub = true; const r = await doIt(n, b); if (r?.restart) { S.hubRestart = true; S.hubSaid = r.text; } draw(); return r; },
  hubmake: () => A.hubdo('hub-create', { address: S.f.hub.address }), hubuse: () => A.hubdo('hub-use'), hubalone: () => A.hubdo('hub-alone'), hubjoin: async () => { const f = S.f.hub; if (await A.hubdo('hub-connect', { url: f.url, network: f.network, fingerprint: f.fingerprint, token: f.token })) f.token = ''; }, agentmake: async () => { const f = S.f.hub; if (await A.hubdo('agent-install', { pairing: f.pairing, history: f.history, tokens: f.tokens })) f.file = f.pairing = ''; draw(); }, svcoff: r => A.hubdo('service-remove', { role: r }),
  sheet: open, shut: () => { const back = opener && id(opener), box = $('.sheet'); grow(back ? box : null, () => id(opener), () => { S.sheet = null; draw(); id(opener)?.focus(); }); },
  find: () => { const on = !(S.find || S.q); S.find = on; if (!on) { S.q = ''; id('q').value = ''; } draw(); id(on ? 'q' : 'findb')?.focus(); },
  shift: d => { const now = nowS(), end = (S.until || now) + d * S.range; S.back = null; S.until = end >= now - 30 ? 0 : Math.floor(end); draw(); }, unzoom, cmpr: () => { S.compare = !S.compare; draw(); }, big: k => { S.big = k; open('big'); }, relayout: () => { const was = S.mine[S.page]; S.mine[S.page] = structuredClone(FIRST[S.page]); keepBoard(); draw(true); toast('Back to the standard layout', () => { S.mine[S.page] = was; keepBoard(); }); },
  toboard: v => { S.sheet = null; S.board = +v; visit('dashboards'); }, rulefor: m => { S.focus = { t: 0, metric: m, start: 0, end: 0 }; A.rule('new'); S.focus = null; },
  csv: k => { const d = dataOf(k), T = [...new Set(d.lines.flatMap(l => l.pts.map(x => x[0])))].sort((a, b) => a - b), q = x => `"${String(x).replace(/"/g, '""')}"`, maps = d.lines.map(l => new Map(l.pts.map(x => [x[0], x[1]]))), a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([[['Time', ...d.lines.map(l => `${l.n} (${d.c.u})`)].map(q).join(','), ...T.map(t => [new Date(t * 1000).toISOString(), ...maps.map(m => m.get(t) ?? '')].join(','))].join('\n')], { type: 'text/csv' })); a.download = d.c.t.replace(/[^\w -]/g, '') + '.csv'; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000); toast('Saved in your downloads', null, null, 'ok'); },
  love: k => { const on = !S.loved.has(k); on ? S.loved.add(k) : S.loved.delete(k); save('loved', JSON.stringify([...S.loved])); S.beat = on ? k : ''; draw(); setTimeout(() => { S.beat = ''; }, 900); },
  custom: (kind, b) => {
    if (S.menu?.kind === kind) { S.menu = null; return pop(); } const P = kind === 'period', c = P && S.period.split(':'), own = c?.[0] === 'custom', d = t => local(t).slice(0, 10); S.f.when = '';
    S.f.from = P ? d(own ? +c[1] : nowS() - 7 * 86400) : local(endS() - S.range); S.f.to = P ? d(own ? +c[2] - 1 : nowS()) : S.until ? local(S.until) : ''; popAt(b, 320, { kind }); id('b-f.from')?.focus();
  },
  ownwhen: kind => {
    const P = kind === 'period', a = new Date(P ? S.f.from + 'T00:00' : S.f.from) / 1000, z = P ? new Date(S.f.to + 'T00:00') / 1000 + 86400 : S.f.to ? new Date(S.f.to) / 1000 : 0, end = z || nowS(), no = t => { S.f.when = t; pop(); };
    if (!a || Number.isNaN(a) || Number.isNaN(z)) return no('Choose a date for From' + (P ? ' and To.' : '.')); if (a >= end) return no('From has to be before To.'); if (a >= nowS() || !P && z > nowS() + 60) return no('This time is still to come.');
    if (!P && end - a > 31 * 86400 - 120) return no('The timeline shows up to 31 days at once.'); if (!P && end - a < 300) return no('Choose at least 5 minutes.');
    if (P) S.period = `custom:${Math.floor(a)}:${Math.floor(z)}`; else { S.range = Math.floor(end - a); S.until = z ? Math.floor(Math.min(z, nowS())) : 0; if (S.focus && (S.focus.t > end || S.focus.t < a)) S.focus = null; } S.back = null; S.menu = null; draw(); id(kind + '-custom')?.focus();
  }, undo: () => { const u = S.toast?.[1]; S.toast = null; u?.(); draw(); },
  // history
  why: v => { const [t, h] = [+v.slice(0, v.indexOf(':')), v.slice(v.indexOf(':') + 1)]; if (h !== one()) { S.host = h; save('host', h); known.clear(); tick(); } S.range = fit(t); S.until = 0; S.focus = { t: t, metric: '', start: t - 120, end: t + 120 }; S.sheet = null; visit('investigate'); },
  spike: v => { const [t, metric, start, end] = JSON.parse(v); S.focus = S.focus?.t === t && S.page === 'investigate' ? null : { t, metric, start, end }; S.page === 'investigate' ? draw() : visit('investigate'); },
  focus: () => { S.focus = null; draw(); }, copy: () => copyText(S.keep.at?.report || ''), copyreport: () => copyText(ask(`report?file=${enc(S.report)}`, 600).data?.text || ''),
  savereport: async () => { const f = S.focus, e = Math.floor(endS()); report(await doIt('save-report', { host: one(), from: f ? f.t - around() : e - S.range, to: f ? Math.min(e, f.t + around()) : e, focus: f?.t || 0 })); },
  trace: v => { S.trace = v; open('trace'); }, sensor: v => { S.sensor = v; open('sensor'); }, report: v => { S.report = v; open('report'); }, runs: v => { S.job = v; open('runs'); },
  // boards
  menu: (v, b) => { if (S.menu) { S.menu = null; return pop(); } popAt(b, 250, {}); $('.menu button')?.focus(); },
  board: v => { S.menu = null; S.board = +v; S.edit = false; draw(true); }, boardcopy: () => { const b = structuredClone(S.boards[S.board]); b.n = (b.n + ' copy').slice(0, 60); S.boards.push(b); S.board = S.boards.length - 1; S.f = {}; saveBoards(); toast('Copied. You are in the copy now', null, null, 'ok'); draw(true); }, boardsall: () => { S.menu = null; pop(); boardsFile(BOARDS(), 'AI Pulse boards'); }, newboard: () => { S.menu = null; S.boards.push({ n: 'My board', w: list('k:gpu k:total c:util p:models') }); S.board = S.boards.length - 1; S.edit = true; S.f = {}; saveBoards(); draw(true); }, edit: () => { S.edit = !S.edit; S.f = {}; draw(); },
  oldboard: n => A.bring(ask('boards', 300).data.old.find(x => x.name === n)), bring: o => { const n = String(o.name || 'Board').slice(0, 60), w = []; let left = 0; for (const x of o.widgets) { const k = newKey(x.id); if (!k) left++; else if (!w.some(q => q[0] === k)) w.push([k, x.width > 2 ? 2 : 1]); } S.boards.push({ n, w }); S.menu = null; S.board = S.boards.length - 1; saveBoards(); toast(left ? `Brought over. ${plural(left, 'widget')} has no match here yet` : 'Brought over'); draw(true); },
  boardfile: () => boardsFile([S.boards[S.board]], S.boards[S.board].n),
  boarddel: v => { const [b] = S.boards.splice(+v, 1); S.board = S.boards.length ? 0 : null; S.edit = false; saveBoards(); toast(b.n + ' deleted', () => { S.boards.splice(+v, 0, b); saveBoards(); }); draw(true); },
  wmove: v => { const [i, d] = v.split(':').map(Number), w = boardNow().w, j = i + d; if (j >= 0 && j < w.length) { [w[i], w[j]] = [w[j], w[i]]; keepBoard(); draw(); id((d < 0 ? 'wl' : 'wr') + j)?.focus(); } }, wwide: i => { const w = boardNow().w[i]; w[1] = w[1] % 3 + 1; keepBoard(); draw(); },
  wdel: i => { const w = boardNow().w, [x] = w.splice(+i, 1); keepBoard(); toast(widget(x[0])[0] + ' removed', () => { w.splice(+i, 0, x); keepBoard(); }); draw(); },
  mark: async () => { if (await doIt('mark', { host: one(), kind: S.f.mk || 'Note', text: S.f.mt || '' })) { S.f.mt = ''; A.shut(); } }, sensors: () => doIt('sensors'),
  pair: async () => { const r = await doIt('pair', { name: S.f.pc || '' }); if (r) S.paired = r.file; draw(); }, phone: async () => { const r = await doIt('phone-link', {}, 'The link is ready'); if (r) S.phone = r.link; draw(); }, phonecopy: () => copyText(S.phone), phoneoff: async () => { if (await doIt('phone-revoke')) S.phone = ''; draw(); },
  // models, agents, labs and tests
  test: m => { S.ag = 'test'; visit('agents'); S.f.tm2 = m; draw(); }, sweep: () => doIt('sweep', { model: S.f.tm2 }, false), evals: () => doIt('evals', { model: S.f.tm2, suite: S.f.suite }, false), teststop: () => doIt('test-stop'),
  labstart: async () => { if (await doIt('lab-start', { name: S.f.lab?.trim() || 'New lab' })) S.f.lab = ''; }, labstop: async () => report(await doIt('lab-stop', { host: one() })), labreport: async v => report(await doIt('lab-report', { host: one(), id: v })), labcompare: async () => report(await doIt('lab-compare', { host: one(), a: S.pick[0], b: S.pick[1] })),
  // usage
  src: k => { S.src = S.src === k ? '' : k; draw(); }, export: async v => { const r = await doIt('export', { host: one(), period: v, model: S.model, agent: S.agent }, false); if (r) N.server ? toast(`${r.file} is ready`, () => A.fetchfile(r.file), 'Download') : toast(`Saved as ${r.file}`, () => A.folder('exports'), 'Open folder'); }, budget: () => { const s = {}; if (S.f.bt != null) s.dailyTokenBudget = S.f.bt; if (S.f.bc != null) s.dailyCostBudgetUsd = S.f.bc; doIt('monitor', { settings: s }, 'Saved'); }, claude: () => doIt('claude-connect'),
  // alerts
  mute: h => { const t = Math.floor(nowS()); change({ op: 'window', window: { id: uid(), name: 'Quiet for 1 hour', host: h, start: t, end: t + 3600, days: 0, startMinute: 0, minutes: 0, timeZone: '' } }, 'Quiet for 1 hour'); },
  explain: async v => { S.explained = null; open('explain'); try { S.explained = await act('explain', { id: v, host: one() }); } catch (e) { S.explained = { text: e.message, by: '' }; } draw(); },
  rule: i => { const r = alertsNow()?.rules.find(x => x.id === i); S.replay = ''; S.f.rule = r ? structuredClone(r) : { id: '', name: '', host: '', severity: 'Warning', enabled: true, groups: [[{ metric: S.focus?.metric || 'gpu.temperature', operator: 'Above', threshold: S.focus?.metric && S.focus.metric !== 'gpu.temperature' ? 90 : 85, seconds: 120 }]], notifyRecovery: true, clearSeconds: 60, cooldownSeconds: 900, inApp: true, jsonLines: false, channels: [] }; open('rule'); },
  template: i => { const t = alertsNow().templates[+i]; Object.assign(S.f.rule, { name: t.name, severity: t.severity, groups: structuredClone(t.groups) }); S.replay = ''; draw(); },
  condadd: g => { S.f.rule.groups[g].push({ metric: 'gpu.load', operator: 'Above', threshold: 90, seconds: 120 }); draw(); }, groupadd: () => { S.f.rule.groups.push([{ metric: 'gpu.load', operator: 'Above', threshold: 90, seconds: 120 }]); draw(); }, conddel: v => { const [g, i] = v.split(':').map(Number), r = S.f.rule; r.groups[g].splice(i, 1); if (!r.groups[g].length) r.groups.splice(g, 1); draw(); },
  replay: async () => { S.replay = 'Checking.'; draw(); try { S.replay = (await act('replay', { host: S.f.rule.host || one(), rule: { ...S.f.rule, id: S.f.rule.id || uid(), name: S.f.rule.name || 'Rule' } })).text; } catch (e) { S.replay = e.message; } draw(); },
  rulesave: async () => { const r = S.f.rule; if (await change({ op: 'rule', rule: { ...r, id: r.id || uid(), name: r.name.trim() || 'My rule' } }, 'Rule saved')) A.shut(); }, ruledel: async v => { S.sheet = null; await change({ op: 'rule-delete', id: v }, 'Rule deleted'); }, ruleon: async i => { const r = alertsNow().rules.find(x => x.id === i); r.enabled = !r.enabled; draw(); flip('sw-' + i); await change({ op: 'rule', rule: r }, r.enabled ? 'On' : 'Off'); },
  channel: i => { const c = alertsNow()?.channels.find(x => x.id === i); S.f.secret = ''; S.f.ch = c ? structuredClone(c) : { id: '', name: '', type: 'Discord', options: {} }; open('channel'); },
  chansave: async () => { const c = S.f.ch, own = { Email: ['host', 'port', 'user', 'from', 'to'], Telegram: ['chat'] }[c.type] || [], options = Object.fromEntries(own.map(k => [k, String(c.options[k] ?? '')])); if (await change({ op: 'channel', channel: { id: c.id || uid(), name: c.name.trim() || c.type, type: c.type, options }, secret: S.f.secret || null }, 'Saved')) { S.f.secret = ''; A.shut(); } }, chantest: v => change({ op: 'test', id: v }), chandel: async v => { S.sheet = null; await change({ op: 'channel-delete', id: v }, 'Removed'); },
  window: i => { const w = alertsNow()?.windows.find(x => x.id === i), t = Math.floor(nowS() / 3600) * 3600 + 3600; S.f.win = w ? { id: w.id, name: w.name, host: w.host, kind: w.days ? 'week' : 'once', days: w.days || 127, from: hhmm(w.startMinute), to: hhmm((w.startMinute + w.minutes) % 1440), a: local(w.start || t), b: local(w.end || t + 3600) } : { id: '', name: '', host: '', kind: 'week', days: 127, from: '22:00', to: '00:00', a: local(t), b: local(t + 3600) }; open('window'); }, winday: i => { S.f.win.days ^= 1 << i; draw(); },
  winsave: async () => { const w = S.f.win, week = w.kind === 'week', a = mins(w.from), s = x => Math.floor(new Date(x) / 1000); if (await change({ op: 'window', window: { id: w.id || uid(), name: w.name.trim() || 'Quiet time', host: w.host, start: week ? 0 : s(w.a), end: week ? 0 : s(w.b), days: week ? w.days : 0, startMinute: week ? a : 0, minutes: week ? (mins(w.to) - a + 1440) % 1440 || 1440 : 0, timeZone: week ? alertsNow().zone : '' } }, 'Saved')) A.shut(); }, windel: async v => { S.sheet = null; await change({ op: 'window-delete', id: v }, 'Deleted'); },
  // storage
  scan: r => { S.scan = true; S.path = []; doIt('scan', { root: r }, false); }, scanfolder: () => { const r = S.f.dir?.trim(); if (!r) return toast('Enter the path of a folder first'); S.sto = r; S.f.dir = ''; A.scan(r); }, driveconnect: () => doIt('drive-connect'), showfolder: n => doIt('show-folder', { root: S.sto, path: [...S.path, n].join('\n') }, false), showfile: f => doIt('show-folder', { root: S.sto, path: 'file:' + f }, false), drivedisconnect: () => doIt('drive-disconnect'), scanstop: () => doIt('scan-stop'), into: n => { S.path.push(n); draw(true); }, up: i => { S.path.length = +i; draw(true); }, jump: v => { S.path = v.split('\n').slice(0, -1); draw(true); }, del: n => doIt('delete', { root: S.sto, path: [...S.path, n].join('\n') }),
  // automation
  taskon: p => doIt('task-add', { path: p }), taskoff: p => doIt('task-remove', { path: p }),
  jobon: k => { const j = ask('automation', 10).data.jobs.find(x => x.id === k); if (!j.approved) return A.review(k); j.on = !j.on; draw(); flip('sw-' + k); doIt('job-set', { id: k, on: j.on }, j.on ? 'On' : 'Off'); }, approve: k => { S.sheet = null; doIt('job-set', { id: k, approve: true, on: true }, 'Approved. It runs by itself from now on'); }, review: k => { S.job = k; open('review'); }, readers: k => { S.job = k; open('readers'); }, jobopen: w => { if (w === 'copies') return open('restore'); S.ag = 'test'; visit('agents'); },
  run: async k => { S.busy = true; if (k === 'reset') { S.boards = null; S.f = {}; } await doIt('job-run', { id: k }, k === 'restart' ? 'Restarting. This page comes back by itself' : false); }, sched: k => { const j = k && ask('automation', 10).data.jobs.find(x => x.id === k); S.sched = S.sched === k ? null : k || null; if (j) { S.f.ev = j.schedule.every === 'week' ? 'week' + j.schedule.day : j.schedule.every; S.f.tm = hhmm(j.schedule.time); } draw(); },
  schsave: k => { const e = S.f.ev; S.sched = null; doIt('job-set', { id: k, schedule: { every: e.startsWith('week') ? 'week' : e, day: +e.slice(4) || 0, time: mins(S.f.tm) }, ...(e === 'never' ? { on: false } : { on: true }) }, 'Schedule saved'); },
  copyfolder: async () => { if (await doIt('hub', { copyFolder: S.f.copy ?? '' }, 'Saved')) S.f.copy = ''; }, reportdays: d => doIt('hub', { reportDays: +d }, false), restore: async f => { S.sheet = null; await doIt('restore', { file: f }); }, restorepath: async () => { if (!S.f.restorepath?.trim()) return toast('Enter the path of the copy first'); if (await doIt('restore', { path: S.f.restorepath.trim() })) A.shut(); }, folder: w => doIt('open-folder', { which: w }, false), fetchfile: f => { const a = document.createElement('a'); a.href = '/file/' + enc(f); a.download = f; a.click(); }, signout: () => location.assign('/signin/out'),
  // settings
  ai: v => { S.f.ai.kind = v; S.tested = null; draw(); }, aisave: () => doIt('ai', { ai: S.f.ai }), aitest: async () => { S.tested = ['ok', 'Asking']; draw(); try { await act('ai', { ai: S.f.ai }); S.tested = ['ok', (await act('ai-test')).text]; } catch (e) { S.tested = ['bad', e.message]; } draw(); },
  key: async () => { if (!S.f.key) return toast('Paste a key first'); await doIt('ai-key', { provider: S.f.ai.provider, key: S.f.key }); S.f.key = ''; draw(); }, keydel: () => doIt('ai-key', { provider: S.f.ai.provider, key: '' }), listmodels: async () => { const r = await doIt('ai-models', { provider: S.f.ai.provider }, false); if (r) S.models = r.models; draw(); },
  setbool: async k => { const m = ask('settings', 15).data.monitor; m[k] = !m[k]; draw(); flip('sw-' + k); await doIt('monitor', { settings: { [k]: m[k] } }); }, setsave: () => { const m = ask('settings', 15).data.monitor, was = { ...m, remoteEndpoints: servers(m.remoteEndpoints), vllmEndpoints: m.vllmEndpoints.join('\n'), usageRoots: m.usageRoots.join('\n') }, s = Object.fromEntries(['retentionDays', 'logRetentionDays', 'temperatureWarning', 'ollamaUrl', 'gatewayPort', 'backupDailyCopies', 'backupWeeklyCopies', 'backupBudgetMiB', 'remoteEndpoints', 'vllmEndpoints', 'usageRoots', 'backupFolder'].filter(k => S.f.set[k] != null && S.f.set[k] !== was[k]).map(k => [k, S.f.set[k]])); if (!Object.keys(s).length) return toast('Nothing has changed'); doIt('monitor', { settings: s }); },
  cluster: v => { S.prom = v === 'forget' ? '' : (S.f.prom || 'http://127.0.0.1:9090').trim(); if (v === 'forget') known.clear(); draw(); }, quit: async () => { await doIt('stop', {}, 'AI Pulse is closing'); lose(true); draw(); },
  cmp: v => { const i = v.lastIndexOf(':'), k = v.slice(0, i), x = v.slice(i + 1); S.cmp[k] === x ? delete S.cmp[k] : S.cmp[k] = x; save('compare', JSON.stringify(S.cmp)); draw(); }, cmpcopy: () => copyText(ask(`compare?host=${enc(one())}`, 5).data.rows.map(r => `${r.label}: ${S.cmp[r.label] || 'not checked'} (${r.value})`).join('\n')),
  q: ask1,
};
async function ask1(t) { if (S.asking) return; S.chat.push(['me', t]); S.asking = true; draw(); try { const r = await act('ask', { host: one(), question: t }); S.chat.push(['', r.text, r.by]); } catch (e) { S.chat.push(['', e.message]); } S.asking = false; draw(); id('cq')?.focus(); const c = $('.chat'); if (c) c.scrollTop = 1e6; }
const copyText = t => navigator.clipboard.writeText(t).then(() => toast('Copied', null, null, 'ok'), () => toast('The browser blocked copying'));
const flip = i => { const e = id(i); if (e) { e.classList.add('flip'); setTimeout(() => e.classList.remove('flip'), 260); } };

// ---------- the heartbeat: pace and height come from the GPU load ----------
let beats = [], beatKey = '';
const loadNow = () => !N?.v || S.lost ? null : all() ? Math.max(-1, ...(N.all || []).map(a => a.v.gpu ?? -1)) : N.fresh ? N.v.gpu ?? null : null;
const wave = (x, a) => a * (.1 * Math.exp(-(((x + .13) / .028) ** 2)) - .16 * Math.exp(-(((x + .026) / .011) ** 2)) + Math.exp(-((x / .014) ** 2)) - .3 * Math.exp(-(((x - .03) / .013) ** 2)) + .2 * Math.exp(-(((x - .17) / .042) ** 2)));
function pulse(ms) {
  const c = id('ecg'); if (!c || !c.clientWidth) return; let L = loadNow(); if (L < 0) L = null;
  const V = 60, W = c.clientWidth, h = c.clientHeight, d = Math.min(2, devicePixelRatio || 1), t = calm.matches ? 100 : ms / 1000, key = S.host + S.lost + calm.matches + (L === null), gap = L === null ? 0 : 60 / (38 + L * .62);
  if (c.width !== Math.round(W * d)) { c.width = Math.round(W * d); c.height = Math.round(h * d); }
  if (key !== beatKey || (beats.length && t - beats.at(-1)[0] > 4)) { beatKey = key; beats = []; if (L !== null) for (let x = t - W / V - 1; x < t + .2; x += gap) beats.push([x, .22 + L * .0078]); }
  if (L !== null && !calm.matches && t + .2 - (beats.at(-1)?.[0] ?? 0) > gap) beats.push([t + .2, .22 + L * .0078]);
  while (beats.length && beats[0][0] < t - W / V - 1) beats.shift();
  const g = c.getContext('2d'); g.setTransform(d, 0, 0, d, 0, 0); g.clearRect(0, 0, W, h);
  g.strokeStyle = g.fillStyle = getComputedStyle(c).getPropertyValue('--cyan'); g.lineWidth = 1.6; g.lineJoin = 'round'; g.beginPath();
  const X = W - 5, base = h * .68; let y = base, b = 0;
  for (let x = 0; x <= X; x += 1) { const now = t - (X - x) / V; while (b < beats.length - 1 && beats[b + 1][0] - now < now - beats[b][0]) b++; y = base - (beats[b] ? wave(now - beats[b][0], beats[b][1]) : 0) * h * .6; x ? g.lineTo(x, y) : g.moveTo(x, y); }
  g.stroke(); g.beginPath(); g.arc(X, y, 2.5, 0, 7); g.fill();
  
}
const loop = ms => { pulse(ms); if (!calm.matches) requestAnimationFrame(loop); }; requestAnimationFrame(loop);
calm.addEventListener('change', () => requestAnimationFrame(loop)); setInterval(() => { if (calm.matches) pulse(0); }, 1000);

// ---------- mouse, touch and keyboard ----------
function press1(e) {
  const b = e.target.closest('[data-go]'); byMouse = e.detail > 0; spot = [e.clientX, e.clientY]; pressed = b;
  if (S.menu && !e.target.closest('.menu') && !['menu', 'custom'].includes(b?.dataset.go)) { S.menu = null; pop(); }
  if (b) { if (!b.disabled && !answers.has(b.id)) A[b.dataset.go](b.dataset.v, b); return; }
}
document.addEventListener('click', press1);
document.addEventListener('pointermove', e => {
  if (holding && !holding.contains(document.elementFromPoint(e.clientX, e.clientY))) drop();
  if (e.pointerType === 'mouse' && !calm.matches) for (const b of $$('.btn.go')) { const q = b.getBoundingClientRect(), x = e.clientX - q.left - q.width / 2, y = e.clientY - q.top - q.height / 2, close = Math.abs(x) < q.width / 2 + 34 && Math.abs(y) < q.height / 2 + 34, k = (v, m) => Math.max(-6, Math.min(6, v * m)), t = close ? `${k(x, .12)}px ${k(y, .2)}px` : ''; if (b.style.translate !== t) b.style.translate = t; }
});
let typing;
function typed(e) {
  const t = e.target, b = t.dataset.bind; if (t.id === 'q') { S.q = t.value; clearTimeout(typing); typing = setTimeout(draw, 250); return; }
  if (t.dataset.pick) { S.pick = t.checked ? [...S.pick.slice(-1), t.dataset.pick] : S.pick.filter(x => x !== t.dataset.pick); return draw(); }
  if (t.dataset.chan) { const c = S.f.rule.channels; t.checked ? c.push(t.dataset.chan) : c.splice(c.indexOf(t.dataset.chan), 1); return; }
  if (!b) return; const ks = b.split('.'), k = ks.pop(), o = ks.reduce((x, y) => x[y] ??= {}, S); o[k] = t.type === 'checkbox' ? t.checked : t.type === 'number' ? t.value === '' ? null : +t.value : t.dataset.num ? +t.value : t.value;
  if (b === 'f.bn' && t.value.trim()) { S.boards[S.board].n = t.value.trim().slice(0, 60); clearTimeout(typing); typing = setTimeout(saveBoards, 500); }
  if (b.startsWith('f.addw') && t.value) { const w = boardNow().w, kind = widget(t.value)[1], j = w.findLastIndex(x => widget(x[0])?.[1] === kind); w.splice(j < 0 ? w.length : j + 1, 0, [t.value, 1]); S.f[b.slice(2)] = ''; keepBoard(); toast(widget(t.value)[0] + ' added', null, null, 'ok'); t.blur(); } if (b === 'f.find') { clearTimeout(typing); typing = setTimeout(pop, 120); return; }
  if (b === 'f.ai.provider') { S.models = null; S.f.ai.model = ''; } if (b === 'lab') return A.labtime(t.value); if (b === 'model' || b === 'agent') { S.keep = {}; tick(); } if (t.nodeName === 'SELECT' || t.type === 'checkbox') draw();
}
document.addEventListener('input', typed);
document.addEventListener('change', e => { if (e.target.id === 'hostsel') A.host(e.target.value); if (e.target.dataset.ownRange) { const v = +e.target.value; v ? S.own[e.target.dataset.ownRange] = v : delete S.own[e.target.dataset.ownRange]; draw(); } if (e.target.id === 'boardin') openBoards(e.target.files[0]); if (e.target.dataset.nic) A.adapter(e.target.value); if (e.target.id === 'pairin') { const f = e.target.files[0]; if (f && f.size < 1e5) f.text().then(t => { S.f.hub.pairing = t; S.f.hub.file = f.name; draw(); }); else if (f) toast('This is not a pairing file'); } });
/** A board file can come from anyone: only names and widget ids are taken from it, and nothing in it is run. */
async function openBoards(f) {
  try {
    if (!f || f.size > 1e6) throw 0; const d = JSON.parse(await f.text()); if (d.format !== 'aipulse-dashboards' || !Array.isArray(d.dashboards)) throw 0; BOARDS();
    for (const b of d.dashboards.slice(0, 20)) A.bring({ name: b.name, widgets: (b.widgets || []).slice(0, 64).map(w => ({ id: String(w.widget || '').slice(0, 500), width: w.width })) });
  } catch { S.menu = null; pop(); toast('This is not an AI Pulse board file'); }
}
document.addEventListener('submit', e => { e.preventDefault(); const t = id('cq').value.trim(); if (t) { id('cq').value = ''; ask1(t); } });
const drop = () => { if (!holding || holding.classList.contains('done')) return; clearTimeout(ht); holding.classList.remove('down'); holding = null; };
const press = b => { if (holding) return; holding = b; b.classList.add('down'); ht = setTimeout(() => { b.classList.add('done'); b.querySelector('i span').textContent = b.dataset.done; setTimeout(() => { holding = null; pressed = null; b.classList.remove('down', 'done'); shown = sheetShown = ''; A[b.dataset.hold](b.dataset.v, b); }, 600); }, 1100); };
document.addEventListener('pointerdown', e => { const b = e.target.closest('.hold'); if (b && !e.button) press(b); });
for (const t of ['pointerup', 'pointercancel', 'blur']) addEventListener(t, drop);
document.addEventListener('keydown', e => {
  byMouse = false; if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); return S.sheet === 'find' ? A.shut() : open('find'); } if (e.target.id === 'fq' && e.key === 'Enter') return id('fd0')?.click(); if (e.key === 'Escape' && !S.menu && !S.sheet && (S.back || S.until)) return unzoom(); if (e.key === 'Escape') { if (S.menu) { const k = S.menu.kind; S.menu = null; pop(); id(k ? k + '-custom' : 'boards')?.focus(); } else if (e.target.id === 'q' && S.find) A.find(); else if (S.sheet) A.shut(); }
  const h = e.target.closest?.('.hold'); if (h && (e.key === ' ' || e.key === 'Enter')) { e.preventDefault(); if (!e.repeat) press(h); }
  if (S.menu && !S.menu.kind && /^Arrow(Up|Down)$/.test(e.key)) { e.preventDefault(); const L = $$('.menu button'); L[(L.indexOf(document.activeElement) + (e.key === 'ArrowDown' ? 1 : L.length - 1)) % L.length].focus(); }
});
document.addEventListener('keyup', e => { if (e.key === ' ' || e.key === 'Enter') drop(); });
document.addEventListener('contextmenu', e => { if (e.target.closest('.hold')) e.preventDefault(); });

// ---------- start, and keep reading ----------
const toldOf = new Set(), told2 = new Set(); let clockwork;
async function tick() {
  clearTimeout(clockwork); const asked = S.host;
  try {
    const n = await read('now?host=' + enc(asked) + only()); if (asked !== S.host) return tick();
    const start = !N; N = n; S.fault = ''; lose(false); if (N.one && S.host !== 'all') S.host = N.one; if (S.host === 'all' && !ALLP.includes(S.page)) S.page = 'overview'; sample(N);
    for (const i of N.open || []) if (!toldOf.has(i.id)) { toldOf.add(i.id); if (!start) toast(`${i.rule} on ${i.host}`, () => A.why(i.start + ':' + i.hostId), 'See why'); }
    if (N.autoExplain) for (const i of N.open || []) if (i.severity === 'Critical' && i.evidenceReady && !i.explanation && !told2.has(i.id)) { told2.add(i.id); act('explain', { id: i.id, host: i.hostId }).catch(() => {}); }
    if (!naming) document.title = (N.open?.length ? `(${N.open.length}) ` : '') + 'AI Pulse'; draw(start);
  } catch (e) { e.closed ? lose(true) : S.fault = e.message; draw(); }
  clockwork = setTimeout(tick, document.hidden && !pip ? 15000 : 2000);
}
document.addEventListener('visibilitychange', () => { if (!document.hidden) tick(); });
let resized; addEventListener('resize', () => { clearTimeout(resized); resized = setTimeout(() => draw(), 120); });
const route = () => { pressed = null; const h = location.hash.slice(1); if (P[h] && h !== S.page) N ? visit(h) : S.page = h; }; addEventListener('hashchange', route);
setInterval(() => { const r = id('rect'); if (r) { const s = (Date.now() - r.dataset.from) / 1000 | 0; r.textContent = `${s / 60 | 0}:${String(s % 60).padStart(2, '0')}`; } }, 1000);
if (location.search === '?small') S.compact = true;
route(); draw(); tick(); if (matchMedia('(display-mode: standalone)').matches) setTimeout(meet, 1500);
