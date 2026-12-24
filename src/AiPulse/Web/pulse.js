'use strict';
// The base: state, reading from the app, small pieces of markup, and the charts. pages.js holds the pages, app.js the buttons.
const $ = q => document.querySelector(q), $$ = (q, e = document) => [...e.querySelectorAll(q)], id = i => document.getElementById(i);
const root = id('app'), calm = matchMedia('(prefers-reduced-motion:reduce)');
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => '&#' + c.charCodeAt() + ';');
const load = (k, d) => { try { return localStorage.getItem('aipulse-' + k) ?? d; } catch { return d; } }, save = (k, v) => { try { localStorage.setItem('aipulse-' + k, v); } catch {} };

const S = {
  page: 'overview', host: load('host', ''), range: +load('range', 3600) || 3600, theme: load('theme', matchMedia('(prefers-color-scheme:light)').matches ? 'light' : 'dark'), thin: load('thin', '') === '1', until: 0, find: false, loved: new Set(JSON.parse(load('loved', '[]'))), beat: '',
  hw: 'live', ag: 'now', days: '1', mt: 'speed', sto: '', path: [], period: load('period', '24h'), src: '', board: null, edit: false, focus: null, q: '', logs: '', model: '', agent: '', at: null,
  menu: null, sheet: null, toast: null, compact: false, mv: load('tall', '') === '1', mo: false, sched: null, chat: [], asking: false, f: {}, pick: [], keep: {}, lost: false,
};
let N = null; // the newest answer to "what is true right now"

// ---------- reading from the app ----------
const known = new Map();
async function read(url) {
  let r; try { r = await fetch('/api/' + url); } catch { throw Object.assign(new Error('AI Pulse is closed.'), { closed: true }); }
  const d = await r.json().catch(() => ({})); if (!r.ok) throw new Error(d.error || 'This could not be read just now.'); return d;
}
/** Gives what is known about an address at once, and asks again when that is older than `every` seconds. */
function ask(url, every) {
  let c = known.get(url); if (!c) known.set(url, c = { at: 0 }); c.used = Date.now();
  if (!c.busy && Date.now() - c.at > every * 1000) { c.busy = true; read(url).then(d => { c.data = d; c.error = null; }, e => { c.error = e.message; if (e.closed) lose(true); }).finally(() => { c.busy = false; c.at = Date.now(); draw(); }); }
  return c;
}
const stale = () => { for (const [k, c] of known) if (Date.now() - c.used > 120000) known.delete(k); else c.at = 0; };
async function act(name, body = {}) {
  let r; try { r = await fetch('/api/do/' + name, { method: 'POST', headers: { 'X-AI-Pulse': '1', 'Content-Type': 'application/json' }, body: JSON.stringify(body) }); } catch { throw new Error('AI Pulse is closed. Open it again and try once more.'); }
  const d = await r.json().catch(() => ({})); if (!r.ok) throw new Error(d.error || 'This did not work. Try again.'); stale(); return d;
}
const lose = x => { if (S.lost !== x) { S.lost = x; if (!x) stale(); } };

// ---------- words and numbers ----------
const num = (v, d = 0) => v == null || Number.isNaN(v) ? '–' : v.toLocaleString([], { minimumFractionDigits: d, maximumFractionDigits: d });
const unit = (v, d, u) => v == null ? '–' : num(v, d) + u;
const tok = n => n == null ? '–' : n >= 1e6 ? (n / 1e6).toFixed(2) + 'M' : n >= 1000 ? (n / 1000).toFixed(1) + 'k' : num(n);
const size = b => b == null ? '–' : b >= 2 ** 40 ? num(b / 2 ** 40, 2) + ' TB' : b >= 2 ** 30 ? num(b / 2 ** 30, 1) + ' GB' : b >= 2 ** 20 ? num(b / 2 ** 20, 1) + ' MB' : num(b / 1024, 0) + ' KB';
const plural = (n, w) => `${num(n)} ${w}${n === 1 ? '' : 's'}`;
const secs = s => s == null ? '–' : s < 10 ? num(s, 1) + ' s' : s < 90 ? num(s) + ' s' : span(s);
const span = s => s < 60 ? Math.max(0, Math.round(s)) + ' s' : s < 3570 ? Math.round(s / 60) + ' min' : s < 172800 ? Math.floor(Math.round(s / 60) / 60) + ' h' + (s < 36000 && Math.round(s / 60) % 60 ? ' ' + Math.round(s / 60) % 60 + ' min' : '') : Math.round(s / 86400) + ' days';
const nowS = () => Date.now() / 1000;
const ago = t => !t ? 'Never' : nowS() - t < 15 ? 'Just now' : span(nowS() - t) + ' ago';
const clock = t => new Date(t * 1000).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
const day = t => new Date(t * 1000).toLocaleDateString([], { month: 'short', day: 'numeric' });
const when = t => { const d = new Date(t * 1000), a = new Date(), y = new Date(Date.now() - 864e5); return (d.toDateString() === a.toDateString() ? 'Today' : d.toDateString() === y.toDateString() ? 'Yesterday' : d.toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric' })) + ', ' + clock(t); };
const until = t => { const s = t - nowS(); return s <= 0 ? 'now' : s < 86400 ? 'in ' + span(s) : new Date(t * 1000).toLocaleDateString([], { weekday: 'long' }) + ', ' + clock(t); };

// ---------- pictures and small pieces ----------
const ln = (d, b = 20) => `<svg viewBox="0 0 ${b} ${b}" fill="none" stroke="currentColor" stroke-width="${b / 13}" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${d}</svg>`, p = d => ln(`<path d="${d}"/>`);
const I = {
  overview: p('M2 2H8V8H2ZM12 2H18V8H12ZM2 12H8V18H2ZM12 12H18V18H12Z'), hardware: p('M5 5H15V15H5ZM8 1V5M12 1V5M8 15V19M12 15V19M1 8H5M1 12H5M15 8H19M15 12H19'), models: p('M10 1L19 6L10 11L1 6ZM1 10L10 15L19 10M1 14L10 19L19 14'), agents: p('M4 6H16V16H4ZM10 2V6M7 10H8M12 10H13M7 13H13M1 9V13M19 9V13'), usage: p('M10 1L18 5V15L10 19L2 15V5ZM6 7H14M10 7V14'), history: p('M3 6A8 8 0 1 1 2 12M3 1V6H8M10 5V10L14 12'), alerts: p('M10 2L19 18H1ZM10 7V12M10 14.500V15'), storage: p('M2 4H18V16H2ZM2 11H18M13 13.500H15'), automation: p('M16.500 7A7 7 0 0 0 4 5.500M3.500 13A7 7 0 0 0 16 14.500M4 2V6H8M16 18V14H12M8.500 7.500L12.500 10L8.500 12.500Z'), settings: ln('<path d="M3 6h8M15 6h2M3 14h2M9 14h8"/><circle cx="13" cy="6" r="2"/><circle cx="7" cy="14" r="2"/>'), compare: p('M10 2V18M7 5H2V15H7M13 5H18V15H13'),
  lens: ln('<circle cx="8.500" cy="8.500" r="5.500"/><path d="M12.500 12.500L17.500 17.500"/>'), sun: ln('<circle cx="10" cy="10" r="3.500"/><path d="M10 1.500v2M10 16.500v2M1.500 10h2M16.500 10h2M4 4l1.400 1.400M14.600 14.600L16 16M4 16l1.400-1.400M14.600 5.400L16 4"/>'), moon: p('M17 11.500A7.500 7.500 0 1 1 8.500 3a6 6 0 0 0 8.500 8.500Z'), ask: p('M2 3H18V14H10L5 18V14H2ZM6 7H14M6 10H11'), small: p('M2 4H18V16H2ZM10 10H18'), down: p('M4 7L10 13L16 7'), x: p('M5 5L15 15M15 5L5 15'), left: p('M12 4L6 10L12 16'), right: p('M8 4L14 10L8 16'), wide: p('M2 10H18M5 6L1.500 10L5 14M15 6L18.500 10L15 14'), fold: p('M2 3H18V17H2ZM7 3V17M14 7.500L11.500 10L14 12.500'), tick: ln('<path d="M5 12.500l4.500 4.500L19 7.500"/>', 24), grow: p('M11 3H17V9M17 3L10 10M9 17H3V11'), turn: p('M6 2H14V18H6Z'), rot: p('M2 6H18V14H2Z'),
};
const heart = on => `<span class="beat ${on ? 'on' : ''}" aria-hidden="true"><svg viewBox="0 0 48 48"><path pathLength="100" d="M8 24h7.500l5-13 7 26 5-13H40"/><path class="t" pathLength="100" d="M8 24h7.500l5-13 7 26 5-13H40"/></svg></span>`;
const EQ = '<span class="eq" aria-hidden="true"><i></i><i></i><i></i><i></i></span>';
const go = (a, v = '') => `data-go="${a}" data-v="${esc(v)}"`;
const dot = (c, w) => `<span class="word ${c === 'bad' || c === 'warn' ? c : ''}"><i class="st ${c}"></i>${esc(w)}</span>`;
const btn = (t, a, v, c = '', no = '') => `<button class="btn ${c}" id="${a}-${esc(v ?? '')}" ${go(a, v)} ${no ? `disabled title="${esc(no)}"` : ''}>${t}</button>`;
const pills = (key, list) => `<div class="pills" role="group" data-key="${key}"><i class="lens"></i>${list.map(([v, t]) => `<button id="${key}-${esc(v)}" ${go('set', key + ':' + v)} aria-pressed="${String(S[key]) === String(v)}">${esc(t)}</button>`).join('')}</div>`;
const sw = (a, v, on, label, no = '') => `<button class="sw" role="switch" id="sw-${esc(v)}" aria-checked="${!!on}" aria-label="${esc(label)}" ${no ? `disabled title="${esc(no)}"` : ''} ${go(a, v)}></button>`;
const hold = (t, done, a, v) => `<button class="btn sm hold" id="h-${esc(v)}" data-hold="${a}" data-v="${esc(v)}" data-done="${done}" aria-label="${esc(t)}. Press and hold for one second.">${t}<i aria-hidden="true">${I.tick}<span>${t}</span></i></button>`;
const box = (h, body, c = '', extra = '') => `<section class="pane box ${c}">${h ? `<div class="hd"><h2>${h}</h2><span class="grow"></span>${extra}</div>` : ''}${body}</section>`;
const bar = (v, c = '') => `<div class="bar ${c}"><i style="width:${Math.max(0, Math.min(100, v || 0)).toFixed(1)}%"></i></div>`;
const left = v => bar(v, v < 20 ? 'low' : v < 40 ? 'mid' : '');
const title = (t, x = '') => `<div class="title wide"><h1>${t}</h1>${x}</div>`;
const none = (b, t = '') => `<div class="none"><b>${b}</b>${t ? `<p>${t}</p>` : ''}</div>`;
const table = (head, rows) => `<div class="scroll"><table class="t"><tr>${head.map(h => `<th${h[0] === '>' ? ' class="r"' : ''}>${h.replace(/^>/, '')}</th>`).join('')}</tr>${rows.map(r => `<tr>${r.map((c, i) => `<td${head[i][0] === '>' ? ' class="r"' : ''}>${c ?? '–'}</td>`).join('')}</tr>`).join('')}</table></div>`;
/** A field whose value lives in the state: `bind` is the way to it, for example f.rule.name. */
const at = path => path.split('.').reduce((o, k) => o?.[k], S);
const field = (label, bind, o = {}) => `<label class="fld" ${o.style ? `style="${o.style}"` : ''}>${label}<input class="txt" id="b-${bind}" data-bind="${bind}" type="${o.type || 'text'}" value="${esc(at(bind))}" ${o.ph ? `placeholder="${esc(o.ph)}"` : ''} ${o.type === 'password' ? 'autocomplete="off"' : ''} ${o.more || ''}>${o.note ? `<span>${o.note}</span>` : ''}</label>`;
const choose = (label, bind, list, o = {}) => { const s = `<select class="sel" id="b-${bind}" data-bind="${bind}" ${o.num ? 'data-num="1"' : ''} aria-label="${esc(label)}">${list.map(([v, t]) => `<option value="${esc(v)}" ${String(at(bind)) === String(v) ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>`; return o.bare ? s : `<label class="fld">${label}${s}</label>`; };
const servers = list => list.map(e => `${e.name} | ${e.url}`).join('\n');
const area = (label, bind, ph, note) => `<label class="fld" style="flex:1">${label}<textarea class="txt" rows="2" id="b-${bind}" data-bind="${bind}" placeholder="${esc(ph)}">${esc(at(bind))}</textarea><span>${note}</span></label>`;
const tickbox = (label, bind) => `<label class="tick"><input type="checkbox" id="b-${bind}" data-bind="${bind}" ${at(bind) ? 'checked' : ''}><span>${label}</span></label>`;
/** Shapes where the content will be. The same card then receives the real content. */
const skeleton = (h = 460) => `<div class="cols"><section class="pane box load" style="min-height:${h}px" role="status" aria-label="Loading"><div class="hd"><h2 class="sk">Reading this page</h2></div>${[92, 70, 84, 58].slice(0, Math.max(1, Math.round(h / 110))).map(w => `<p class="sk" style="width:${w}%">Reading</p>`).join('')}</section></div>`;
/** Two icons in one place. The change crosses over with scale and blur. */
const swapIcon = (second, a, b) => `<span class="swap"><i class="${second ? '' : 'on'}">${a}</i><i class="${second ? 'on' : ''}">${b}</i></span>`;
const finder = what => `<div class="find ${S.find || S.q ? 'open' : ''}"><button id="findb" ${go('find')} aria-label="${what}" title="${what}" aria-expanded="${!!(S.find || S.q)}">${I.lens}</button><input id="q" placeholder="${what}" aria-label="${what}" value="${esc(S.q)}" autocomplete="off"></div>`;
const LIKE = 'M12 20.500S3.500 15.600 3.500 9.400A4.600 4.600 0 0 1 12 7a4.600 4.600 0 0 1 8.500 2.400C20.500 15.600 12 20.500 12 20.500z';
const like = (k, n) => `<button class="heart ${S.beat === k ? 'now' : ''}" id="lv-${esc(k)}" aria-pressed="${S.loved.has(k)}" aria-label="Keep ${esc(n)} at the top" title="Keep at the top" ${go('love', k)}><svg viewBox="0 0 24 24" aria-hidden="true"><g clip-path="url(#lk)"><path class="l" d="M-4 6q4-3 8 0t8 0 8 0 8 0 8 0 8 0 8 0V40H-4z"/></g><path class="o" d="${LIKE}"/>${S.beat === k ? [[-9, -8], [0, -12], [9, -8], [-11, 2], [11, 2]].map(([x, y]) => `<circle class="d" cx="${12 + x / 2}" cy="${9 + y / 3}" r="1.500" style="--x:${x}px;--y:${y}px"/>`).join('') : ''}</svg></button>`;
const fault = (text, url) => `<div class="none"><b>${esc(text)}</b>${btn('Try again', 'again', url, 'sm')}</div>`;
/** Markup for an answer, or for its loading and error states. */
const from = (url, every, f, h) => { const c = ask(url, every); return c.data ? f(c.data, c) : c.error ? box('', fault(c.error, url)) : skeleton(h); };
const enc = encodeURIComponent;

// ---------- the computers ----------
const one = () => N?.one || '', all = () => S.host === 'all', H = () => N?.hosts.find(h => h.id === one()) || { name: '', state: 'off' };
const hostDot = h => h.state === 'live' ? 'ok' : h.state === 'off' ? 'off' : 'warn';
const opened = () => (N?.open || []).filter(i => all() || i.hostId === one());
const quiet = () => (N?.quiet || []).length > 0;

// ---------- the monitor ----------
/** Where the timeline ends: now, or the end of a time the person chose. */
const endS = () => S.until || nowS();
const LANES = [['gpu', 'GPU', '%', 'gpu'], ['temp', 'Temperature', '°C', 'gpu'], ['vram', 'GPU memory', 'GB', 'gpu'], ['cpu', 'CPU', '%', 'cpu'], ['ram', 'Memory', 'GB', 'cpu']];
const RANGES = [[900, '15 min'], [3600, '1 hour'], [21600, '6 hours'], [86400, '24 hours'], [604800, '7 days'], [2592000, '30 days']];
const digits = k => k === 'vram' || k === 'ram' ? 1 : 0;
const lanes = () => ask(`lanes?host=${enc(one())}&sec=${S.range}&to=${S.until}&model=${enc(S.page === 'history' ? S.model : '')}&agent=${enc(S.page === 'history' ? S.agent : '')}`, S.until ? 600 : S.range > 86400 ? 120 : 30);
const topOf = k => { const v = N.v; if (k === 'vram' && v.vramMax) return v.vramMax; if (k === 'ram' && v.ramMax) return v.ramMax; return k === 'vram' || k === 'ram' ? Math.max(8, ...((lanes().data?.lines[k] || []).map(x => x[2] * 1.15))) : 100; };
const fresh = []; // the newest samples, until the recorded minute replaces them
function sample(n) { if (n.one !== sample.of) { fresh.length = 0; sample.of = n.one; } if (n.fresh && n.v && fresh.at(-1)?.t !== n.at) fresh.push({ t: n.at, v: n.v }); while (fresh.length > 400) fresh.shift(); }
/** Points of one lane as [time, value], with null where nothing was recorded. */
function points(k) {
  const L = lanes().data, end = endS(), start = end - S.range, step = L?.step || 60, out = []; let last = 0;
  const put = (t, v) => { if (t < start || t > end || v == null) return; if (last && t - last > Math.max(step * 2.5, 150)) out.push([t, null]); out.push([t, v]); last = t; };
  for (const x of L?.lines[k] || []) put(x[0], x[1]);
  const till = (L?.lines[k] || []).at(-1)?.[0] || 0; if (!S.until) for (const f of fresh) if (f.t > till + step) put(f.t, f.v[k]);
  if (out.length < 700) return out;
  // More points than pixels: keep the highest of each group, so no spike disappears.
  const n = Math.ceil(out.length / 600), thin = []; for (let i = 0; i < out.length; i += n) { const g = out.slice(i, i + n), gap = g.find(x => x[1] === null); if (gap) thin.push(gap); const v = g.filter(x => x[1] !== null); if (v.length) thin.push(v.reduce((a, b) => b[1] > a[1] ? b : a)); } return thin;
}
const near = (list, t, step) => { let b = null; for (const x of list) if (x[1] !== null && (!b || Math.abs(x[0] - t) < Math.abs(b[0] - t))) b = x; return b && Math.abs(b[0] - t) <= Math.max(step * 2.5, 150) ? b[1] : null; };
const axis = f => { const t = endS() - S.range * (1 - f); return f === 1 && !S.until ? 'Now' : S.range > 172800 ? day(t) : S.range > 86400 || S.until && new Date(t * 1000).toDateString() !== new Date().toDateString() ? `${day(t)}, ${clock(t)}` : clock(t); };
const monitor = () => `<div class="lanes" id="lanes">${LANES.map(([k, n]) => `<div class="vl" data-k="${k}"><div class="nm">${n}<small>${esc(k === 'gpu' ? N.gpu : k === 'cpu' ? N.cpu : k === 'temp' ? `GPU, limit ${num(N.tempLimit)} °C` : 'of ' + num(topOf(k), 1) + ' GB')}</small></div><div class="plot" data-own="1"><svg role="img" aria-label="${n}, ${rangeName()}"></svg></div><div class="val" data-own="1"></div></div>`).join('')}
  <div class="vl mod"><div class="nm">Models<small>in GPU memory</small></div><div class="plot"><div class="gant">${gantt()}</div></div><div class="nm"><span>${plural((N.loaded || []).length, 'model')} loaded</span></div></div>
  <div class="vl ax"><div></div><div class="plot">${[0, .25, .5, .75, 1].map(f => `<i style="left:${f * 100}%">${axis(f)}</i>`).join('')}</div><div></div></div></div>`;
function gantt() {
  const L = lanes().data; if (!L) return '<div></div>'; const end = endS(), start = end - S.range, by = {}; for (const s of L.spans) (by[s.model] ??= []).push(s);
  const rows = Object.entries(by).sort((a, b) => Math.max(...b[1].map(s => s.peak)) - Math.max(...a[1].map(s => s.peak))).slice(0, 4);
  return rows.map(([m, list]) => `<div>${list.map(s => { const a = Math.max(0, (s.from - start) / S.range * 100), z = !S.until && L.end - s.to < L.step * 2 ? 100 : (s.to - start) / S.range * 100, w = z - a; return w <= 0 ? '' : `<span style="left:${a.toFixed(2)}%;width:${w.toFixed(2)}%" title="${esc(m)}, up to ${num(s.peak, 1)} GB, ${clock(s.from)} to ${z === 100 ? 'now' : clock(s.to)}" class="${z === 100 && N.loaded?.some(x => x.name === m && x.active) ? 'now' : ''}">${w > 12 ? esc(m) : ''}</span>`; }).join('')}</div>`).join('') || '<div><small class="sub">No model was loaded</small></div>';
}
let first = true;
/** Numbers run to their new value, so a change is seen. */
function roll(e, k, v) {
  if (v == null) { cancelAnimationFrame(e.f); e.v = null; e.textContent = '–'; return; }
  const a = e.v ?? (first && !calm.matches ? 0 : v), t0 = performance.now(), T = S.at !== null || calm.matches ? 0 : first ? 800 : 450; cancelAnimationFrame(e.f);
  const f = t => { const x = T ? Math.min(1, (t - t0) / T) : 1; e.v = a + (v - a) * (1 - (1 - x) ** 3); e.textContent = num(e.v, digits(k)); if (x < 1) e.f = requestAnimationFrame(f); }; f(performance.now());
}
function paint() {
  const area = id('lanes'); if (!area || !N?.v) return; const end = endS(), start = end - S.range, step = lanes().data?.step || 60, C = 113.1;
  for (const [k, , u, c] of LANES) {
    const row = area.querySelector(`[data-k=${k}]`), svg = row.querySelector('svg'), W = svg.clientWidth, h = svg.clientHeight; if (!W) continue;
    const mx = topOf(k), X = t => (t - start) / S.range * W, Y = v => h - Math.min(1.02, v / mx) * h, list = points(k), limit = k === 'temp' ? N.tempLimit : null; let line = '', fill = '', a = null, last = null;
    for (const [t, v] of list) { if (v === null) { if (a !== null) fill += `L${X(last).toFixed(1)} ${h}L${a} ${h}Z`; a = null; continue; } const xy = X(t).toFixed(1) + ' ' + Y(v).toFixed(1); if (a === null) { a = X(t).toFixed(1); line += 'M' + xy; fill += 'M' + xy; } else { line += 'L' + xy; fill += 'L' + xy; } last = t; }
    if (a !== null) fill += `L${X(last).toFixed(1)} ${h}L${a} ${h}Z`;
    svg.setAttribute('viewBox', `0 0 ${W} ${h}`);
    if (!svg.firstChild) svg.innerHTML = `<defs><linearGradient id="g-${k}" x1="0" y1="0" x2="0" y2="1"><stop stop-color="var(--${c})" stop-opacity=".2"/><stop offset="1" stop-color="var(--${c})" stop-opacity="0"/></linearGradient></defs><path class="a" fill="url(#g-${k})"/>${k === 'temp' ? '<path class="lim85" stroke="var(--bad)" stroke-width="1.5" stroke-dasharray="6 4"/>' : ''}<path class="l" fill="none" stroke="var(--${c})" stroke-width="2" stroke-linejoin="round" stroke-linecap="round"/><circle class="end" r="5" fill="var(--${c})" stroke="var(--ground)" stroke-width="2"/>`;
    const put = (q, o) => { const e = svg.querySelector(q); for (const x in o) e.setAttribute(x, o[x]); };
    put('.a', { d: fill || 'M0 0' }); put('.l', { d: line || 'M0 0' }); if (limit) put('.lim85', { d: `M0 ${Y(limit)}H${W}` });
    const t = S.at === null ? null : start + S.range * S.at, tail = list.findLast(x => x[1] !== null), v = t === null ? S.until ? tail?.[1] ?? null : N.fresh && !S.lost ? N.v[k] : null : near(list, t, step), dotAt = t === null ? tail : v === null ? null : [t, v];
    put('.end', dotAt ? { cx: X(dotAt[0]), cy: Y(dotAt[1]), r: 5 } : { r: 0 });
    const hot = limit && v >= limit, el = row.querySelector('.val');
    if (!el.firstChild) el.innerHTML = `<div><span class="num"></span><small>${u}</small><em></em></div><svg viewBox="0 0 46 46" aria-hidden="true"><circle cx="23" cy="23" r="18"/><circle cx="23" cy="23" r="18" stroke-dasharray="${C}" stroke-dashoffset="${C}"/></svg>`;
    el.classList.toggle('hot', !!hot); el.querySelector('em').textContent = hot ? 'Over your limit' : ''; roll(el.querySelector('.num'), k, v);
    const ring = el.querySelector('circle+circle'); requestAnimationFrame(() => ring.setAttribute('stroke-dashoffset', C * (1 - Math.min(1, (v || 0) / mx))));
  }
  const w = id('when'), t = start + S.range * (S.at ?? 1); if (w) w.textContent = S.at === null ? S.until ? rangeName() : `${N.fresh && !S.lost ? 'Live' : 'Last reading'}, ${new Date((N.at || end) * 1000).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit', second: '2-digit' })}` : `${S.range > 3600 ? day(t) + ', ' : ''}${clock(t)}`;
}
function marks() {
  const area = id('lanes'); if (!area) return; $$('.cross,.band', area).forEach(x => x.remove());
  const a = area.querySelector('.plot'), l = a.offsetLeft + (a.offsetParent === area ? 0 : a.offsetParent.offsetLeft), w = a.clientWidth, h = area.querySelector('.ax').offsetTop, start = endS() - S.range, f = S.page === 'history' && S.focus;
  if (f) { const b = document.createElement('i'), x = Math.max(0, (f.start - start) / S.range), z = Math.min(1, (f.end - start) / S.range); b.className = 'band'; b.style.cssText = `left:${l + x * w}px;width:${Math.max(4, (z - x) * w)}px;height:${h}px`; if (z > 0) area.append(b); }
  const c = document.createElement('i'); c.className = 'cross'; c.style.height = h + 'px'; area.append(c);
}
/** Busy spells: spikes of several readings at the same time are one spell. */
function spells() {
  const out = [], order = { 'gpu.load': 0, 'gpu.temperature': 1, 'cpu.load': 2 };
  for (const s of [...lanes().data?.spikes || []].sort((a, b) => (order[a.metric] ?? 3) - (order[b.metric] ?? 3) || b.value - a.value)) if (!out.some(o => s.start < o.end + 60 && s.end > o.start - 60)) out.push(s);
  return out.sort((a, b) => b.peak - a.peak);
}
const SHORT = { 'gpu.load': 'GPU', 'gpu.temperature': 'GPU temperature', 'cpu.load': 'CPU', 'cpu.temperature': 'CPU temperature', 'gpu.local': 'GPU memory', 'ram.used': 'Memory', 'gpu.power': 'GPU power', 'gpu.engine': 'GPU', 'gpu.shared': 'Shared GPU memory', 'gpu.hotspot': 'GPU hot spot', 'cpu.power': 'CPU power', 'ram.load': 'Memory %', 'ram.available': 'Free memory', 'network.rx': 'Download', 'network.tx': 'Upload', 'logs.errors.5m': 'Error lines in 5 minutes', 'logs.crashes.5m': 'Crashes in 5 minutes' };
/** The chosen time in words. */
const rangeName = () => S.until ? `${when(S.until - S.range)} to ${new Date((S.until - S.range) * 1000).toDateString() === new Date(S.until * 1000).toDateString() ? clock(S.until) : when(S.until)}` : 'last ' + (RANGES.find(r => r[0] === S.range)?.[1].replace(/^1 /, '') || span(S.range));
/** Three usual times and Custom, which opens the other times and a from and to. */
const rangePills = () => { const main = RANGES.slice(1, 4), own = S.until || !main.some(r => r[0] === S.range), t = !S.until && RANGES.find(r => r[0] === S.range)?.[1]; return `<div class="pills" role="group" aria-label="Time"><i class="lens"></i>${main.map(([v, x]) => `<button id="range-${v}" ${go('set', 'range:' + v)} aria-pressed="${!own && S.range === v}">${x}</button>`).join('')}<button id="range-custom" ${go('custom', 'range')} aria-pressed="${!!own}" aria-haspopup="dialog">${own && t ? t : 'Custom'}${I.down}</button></div>`; };
const PERIODS = [['24h', '24 hours'], ['7d', '7 days'], ['30d', '30 days'], ['all', 'All']], MOREP = [['today', 'Today'], ['90d', '90 days'], ['180d', '180 days'], ['365d', '1 year']];
const periodPills = () => { const own = !PERIODS.some(x => x[0] === S.period), t = MOREP.find(x => x[0] === S.period)?.[1]; return `<div class="pills" role="group" aria-label="Time"><i class="lens"></i>${PERIODS.map(([v, x]) => `<button id="period-${v}" ${go('set', 'period:' + v)} aria-pressed="${S.period === v}">${x}</button>`).join('')}<button id="period-custom" ${go('custom', 'period')} aria-pressed="${own}" aria-haspopup="dialog">${own && t ? t : 'Custom'}${I.down}</button></div>`; };
const spell = s => `${SHORT[s.metric] || s.label} ${s.metric.includes('ram') || s.metric === 'gpu.local' ? num(s.value, 1) : num(s.value)}${s.unit === '%' ? '%' : ' ' + s.unit.replace('GiB', 'GB')}`;
/** A line chart for one sensor, with the lowest and highest value named. */
function chart(list, u, h = 180) {
  const v = list.map(x => x[1]).filter(x => x != null); if (v.length < 2) return none('Not enough readings for a chart yet');
  let lo = Math.min(...v), hi = Math.max(...v); const min = lo, max = hi; if (hi - lo < 1e-6) { hi += 1; lo -= 1; } const pad = (hi - lo) * .08; lo -= pad; hi += pad; const t0 = list[0][0], T = list.at(-1)[0] - t0 || 1;
  return `<svg class="one" viewBox="0 0 600 ${h}" preserveAspectRatio="none" style="height:${h}px" role="img" aria-label="From ${num(min, 1)} to ${num(max, 1)} ${esc(u)}"><path d="${list.map((x, i) => (i && x[0] - list[i - 1][0] < T / 8 ? 'L' : 'M') + ((x[0] - t0) / T * 600).toFixed(1) + ' ' + (h - (x[1] - lo) / (hi - lo) * h).toFixed(1)).join('')}" fill="none" stroke="var(--gpu)" stroke-width="2" vector-effect="non-scaling-stroke" stroke-linejoin="round"/></svg><div class="xl"><span>${S.range > 86400 ? day(t0) : clock(t0)}</span><span>Lowest ${num(min, 1)}, highest ${num(max, 1)} ${esc(u)}</span><span>${S.range > 86400 ? day(list.at(-1)[0]) : clock(list.at(-1)[0])}</span></div>`;
}
