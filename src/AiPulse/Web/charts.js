'use strict';
// The charts. Coloured lines on axes with units and a grid, as AI Pulse always drew them, plus what a monitoring tool needs:
// a legend with now, lowest, average and highest, alert limits, open alerts and events, one crosshair for the whole page, and zoom.
const HUES = ['cyan', 'violet', 'orange', 'green', 'blue', 'gold'];
const COLOR = {
  dark: { cyan: '#40d5ed', violet: '#ad8bfa', orange: '#f2ac63', green: '#59dfae', blue: '#5b8def', gold: '#f2d06b', grey: '#7486a0', bad: '#ff7187', warn: '#ffbe61', line: '#223047', text: '#91a4be', strong: '#e1e9f7', panel: '#121c2b' },
  light: { cyan: '#0a7c9e', violet: '#7a4fd0', orange: '#b5601a', green: '#0a8a66', blue: '#2f62c9', gold: '#8a6a00', grey: '#8292a8', bad: '#ae263f', warn: '#a35c00', line: '#dbe4f0', text: '#435974', strong: '#14243a', panel: '#ffffff' },
};
const ink = c => COLOR[S.theme][c] || c;
const cap = v => N?.v?.[v];
/** Every chart of the app. `id` is a reading, `get` builds lines from another answer. */
const CH = {
  util: { t: 'CPU / GPU utilization', u: '%', top: () => 100, lines: [['cpu.load', 'CPU', 'cyan'], ['gpu.load', 'GPU', 'violet']] },
  temp: { t: 'Temperature', u: '°C', auto: 1, lines: [['gpu.temperature', 'GPU core', 'violet'], ['cpu.temperature', 'CPU package', 'cyan'], ['gpu.hotspot', 'GPU hot spot', 'orange']] },
  vram: { t: 'GPU memory', u: 'GiB', top: () => cap('vramMax'), cap: () => cap('vramMax'), lines: [['gpu.local', 'Local', 'violet'], ['gpu.shared', 'Shared', 'orange']] },
  held: { t: 'GPU memory by model', u: 'GiB', kind: 'area', top: () => cap('vramMax'), cap: () => cap('vramMax'), get: heldBy },
  ram: { t: 'System memory', u: 'GiB', top: () => cap('ramMax'), cap: () => cap('ramMax'), lines: [['ram.used', 'RAM used', 'cyan']] },
  power: { t: 'Power', u: 'W', lines: [['gpu.power', 'GPU', 'violet'], ['cpu.power', 'CPU package', 'cyan']] },
  clock: { t: 'GPU clock', u: 'MHz', lines: [['gpu.clock', 'GPU core clock', 'violet']] },
  fan: { t: 'GPU fan', u: 'RPM', lines: [['gpu.fan', 'GPU fan', 'cyan']] },
  net: { t: 'Network', u: 'MiB/s', get lines() { const n = N?.network?.id || 'network'; return [[n + '.rx', 'Download', 'cyan'], [n + '.tx', 'Upload', 'orange']]; } },
  gpu: { t: 'GPU utilization', u: '%', top: () => 100, lines: [['gpu.load', 'GPU', 'violet']] },
  gputemp: { t: 'GPU temperature', u: '°C', auto: 1, lines: [['gpu.temperature', 'GPU core', 'violet']] },
  cpu: { t: 'CPU utilization', u: '%', top: () => 100, lines: [['cpu.load', 'CPU utilization', 'cyan']] },
  tokens: { t: 'Tokens by source', u: 'tokens', kind: 'bars', get: w => split(w, 'source') },
  tokmodel: { t: 'Tokens by model', u: 'tokens', kind: 'bars', get: w => split(w, 'model') },
  calls: { t: 'Model requests', u: 'requests', kind: 'bars', get: w => fromWork(w, d => { const c = calls(d); return [line('Completed', 'cyan', c.map(x => [x.at, x.requests - x.failed])), line('Failed', 'bad', c.map(x => [x.at, x.failed]))]; }) },
  ttft: { t: 'Time to first token', u: 's', dots: 1, get: w => fromWork(w, d => [line('Median', 'cyan', calls(d).map(x => [x.at + d.step / 2, x.ttft])), line('Slowest 5%', 'orange', calls(d).map(x => [x.at + d.step / 2, x.ttft95]))]) },
  rate: { t: 'Generation speed', u: 'tok/s', dots: 1, get: w => fromWork(w, d => [line('Median', 'green', calls(d).map(x => [x.at + d.step / 2, x.rate]))]) },
  usage: { t: 'Tokens over time', u: 'tokens', kind: 'bars', fixed: 1, get: () => { const c = ask(usageUrl(), 15), d = c.data; if (!d) return c; const L = d.split.filter(r => !S.src || r.source === S.src), times = d.bars.map(b => b.at);
    if (S.by === 'kind') return { lines: [line('Read (input)', 'cyan', times.map(t => [t, sumOf(L, t, 'input')])), line('Written (output)', 'violet', times.map(t => [t, sumOf(L, t, 'output')]))], step: d.step, start: times[0], end: d.until };
    return { lines: stacks(L, S.by, times), step: d.step, start: times[0], end: d.until }; } },
  cluster: { t: 'CPU of the whole cluster', u: 'cores', plain: 1, get: () => { const c = ask(clusterUrl(), 20), d = c.data; return d?.history ? { lines: [line('CPU used', 'cyan', d.history)], step: 60 } : c; } },
};
const sumOf = (L, t, k) => L.reduce((a, r) => r.at === t ? a + r[k] : a, 0);
const usageUrl = () => `usage?host=${enc(S.host || one())}&period=${S.period}&source=${enc(S.src)}${only()}`, clusterUrl = () => `cluster?url=${enc(S.prom || '')}&sec=${S.range}`;
const line = (n, c, pts) => ({ n, c, pts: pts.filter(x => x[1] != null).map(x => [x[0], x[1], x[2] ?? x[1], x[3] ?? x[1]]) });
const windowOf = k => { const own = S.own[k]; return { sec: own || S.range, end: S.until || Math.floor(nowS()), live: !S.until }; };
const every = w => w.live ? w.sec > 86400 ? 120 : w.sec > 7200 ? 45 : 15 : 600;
const where = w => `host=${enc(one())}&sec=${w.sec}&to=${S.until}`;
const calls = d => d.calls;
function fromWork(w, f) { const c = ask('work?' + where(w) + only(), every(w)), d = c.data; return d ? { lines: f(d), step: d.step, buckets: 1 } : c; }
/** Tokens per bucket. The largest five get a colour, the rest is one line called Others. */
function split(w, by) {
  return fromWork(w, d => { const times = []; for (let t = d.first; t <= d.end; t += d.step) times.push(t); return stacks(d.tokens, by, times); });
}
/** One line for each source or model, always in the same colour while the names stay the same. The smallest are added up. */
function stacks(rows, by, times) {
  const sum = {}, at = {}; for (const r of rows) { const k = r[by] || 'Unknown', v = r.input + r.output; sum[k] = (sum[k] || 0) + v; (at[k] ??= {})[r.at] = (at[k][r.at] || 0) + v; }
  const names = Object.keys(sum).sort((a, b) => sum[b] - sum[a]), few = names.length > 6 ? names.slice(0, 5) : names;
  const L = [...few].sort().map((n, i) => line(n, HUES[i], times.map(t => [t, at[n][t] || 0]))); if (few.length < names.length) L.push(line('Others', 'grey', times.map(t => [t, names.slice(5).reduce((a, n) => a + (at[n][t] || 0), 0)]))); return L;
}
function heldBy(w) {
  const c = ask('held?' + where(w), every(w)), v = ask('plot?' + where(w) + '&ids=gpu.local', every(w)); if (!c.data || !v.data) return c.error ? c : v;
  const names = Object.keys(c.data.series).sort(), sum = {}, L = names.slice(0, 5).map((n, i) => { const m = new Map(c.data.series[n].map(x => [x[0], x[1]])), pts = (v.data.series['gpu.local'] || []).map(x => { const g = m.get(x[0]) ?? 0; sum[x[0]] = (sum[x[0]] || 0) + g; return [x[0], g]; }); return line(n, HUES[i + 1], pts); });
  L.push(line('Other apps', 'grey', (v.data.series['gpu.local'] || []).map(x => [x[0], Math.max(0, x[1] - (sum[x[0]] || 0))]))); return { lines: L, step: c.data.step };
}
// ---------- live readings between two recorded minutes ----------
const fresh = [];
function sample(n) { if (n.one !== sample.of) { fresh.length = 0; sample.of = n.one; } if (n.fresh && n.s && fresh.at(-1)?.t !== n.at) fresh.push({ t: n.at, s: n.s }); while (fresh.length > 400) fresh.shift(); }
function tail(id, pts, w, step) { if (!w.live) return pts; const last = pts.at(-1)?.[0] || 0, more = []; for (const f of fresh) if (f.t > last + (w.sec > 3600 ? step : 0) && f.s[id] != null) more.push([f.t, f.s[id], f.s[id], f.s[id]]); return more.length ? [...pts, ...(w.sec > 3600 ? more.slice(-1) : more)] : pts; }
const spec = k => k.startsWith('s:') ? (([n, u]) => ({ t: n, u, top: () => u === '%' ? 100 : null, auto: u === '°C' || u === 'MHz', lines: [[k.slice(2), n, /cpu|ram|network|disk|nic/.test(k) ? 'cyan' : 'violet']] }))(sensorName(k.slice(2))) : CH[k];
/** The lines of a chart with their numbers, for the time the page or the chart shows. */
function dataOf(k) {
  const c = spec(k), w = windowOf(k), out = { ...w, start: w.end - w.sec, c, lines: null, step: 60 };
  if (c.get) { const d = c.get(w); if (!d.lines) return { ...out, error: d.error }; out.lines = d.lines; out.step = d.step; out.buckets = d.buckets; if (d.start) { out.start = d.start; out.end = Math.max(d.end, d.start + d.step); out.sec = out.end - out.start; } }
  else {
    const a = ask(`plot?${where(w)}&ids=${c.lines.map(l => enc(l[0])).join(',')}`, every(w)), d = a.data; if (!d) return { ...out, error: a.error }; out.step = d.step;
    out.lines = c.lines.filter(l => d.series[l[0]]?.length || c.lines.length < 3 || N.s?.[l[0]] != null).map(l => ({ n: l[1], c: l[2], id: l[0], pts: tail(l[0], d.series[l[0]] || [], w, d.step) }));
    if (S.compare) { const b = ask(`plot?host=${enc(one())}&sec=${w.sec}&to=${Math.floor((w.end - w.sec) / 60) * 60}&ids=${c.lines.map(l => enc(l[0])).join(',')}`, 600).data; if (b) out.before = c.lines.map(l => ({ c: l[2], n: l[1], pts: (b.series[l[0]] || []).map(x => [x[0] + w.sec, x[1]]) })); }
  }
  for (const l of out.lines) { const p = l.pts.filter(x => x[0] >= out.start - out.step && x[0] <= out.end), q = l.pts = p; l.off = S.off.has(k + '|' + l.n); if (!q.length) continue; let lo = Infinity, hi = -Infinity, sum = 0; for (const x of q) { if (x[3] < lo) lo = x[3]; if (x[2] > hi) hi = x[2]; sum += x[1]; } l.min = lo; l.max = hi; l.avg = sum / q.length; l.sum = sum; l.now = q.at(-1)[1]; }
  return out;
}
const marksOf = w => w.c.plain ? { events: [], problems: [], limits: [] } : ask(`marks?host=${enc(one())}&sec=${Math.round(w.c.fixed ? nowS() - w.start : w.sec)}&to=${w.c.fixed ? 0 : S.until}`, every(w)).data || { events: [], problems: [], limits: [] };
const val = (v, u) => v == null ? '–' : u === 'tokens' ? tok(v) : u === 'requests' ? num(v) : num(v, Math.abs(v) >= 1000 || u === '%' && v >= 10 || u === 'RPM' || u === 'MHz' ? 0 : u === 's' ? 2 : 1);
const withU = (v, u) => v == null ? '–' : val(v, u) + (u === '%' ? '%' : u === '°C' ? '°C' : u === 'tokens' || u === 'requests' ? '' : ' ' + u);
// ---------- the panel around a chart ----------
const OWN = [[0, 'Page'], [900, '15 min'], [3600, '1 hour'], [21600, '6 hours'], [86400, '24 hours'], [604800, '7 days'], [2592000, '30 days']];
const plotBox = (k, h) => `<div class="plot" data-own="1" data-plot="${esc(k)}" id="pl-${esc(k)}" ${h ? `style="--h:${h}px"` : ''}><canvas></canvas><canvas></canvas></div><div class="leg" data-own="1" data-leg="${esc(k)}" id="lg-${esc(k)}"></div>`;
const panel = (k, w = 1, tools = '') => { const c = spec(k), own = S.own[k] || 0; return `<section class="card ch w${w}" id="cp-${esc(k)}"><div class="hd"><h3>${esc(c.t)}</h3><span class="grow"></span>${k === 'net' && N?.network?.list.length > 1 ? adapters() : ''}${tools || `<select class="sel s" aria-label="Time of ${esc(c.t)}" data-own-range="${esc(k)}" id="ow-${esc(k)}">${OWN.map(([v, t]) => `<option value="${v}" ${own === v ? 'selected' : ''}>${v ? t : 'Page · ' + shortRange()}</option>`).join('')}</select><button class="ib" id="bg-${esc(k)}" ${go('big', k)} aria-label="Open ${esc(c.t)} large" title="Open large, with the numbers">${I.grow}</button>`}</div>${plotBox(k)}</section>`; };
/** Which adapter the network chart shows. Automatic is the Wi-Fi that is connected. */
const adapters = () => { const n = N.network; return `<select class="sel s" id="nic" data-nic="1" aria-label="Network adapter">${[['auto', 'Active Wi-Fi'], ['all', 'All adapters'], ...n.list.map(x => [x.id, x.name + (x.connected ? '' : ' (not connected)')])].map(([v, t]) => `<option value="${esc(v)}" ${n.chosen === v ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>`; };
const shortRange = () => S.until ? 'own time' : OWN.find(r => r[0] === S.range)?.[1] || span(S.range);
// ---------- drawing ----------
const STEPS = [60, 120, 300, 600, 900, 1800, 3600, 7200, 10800, 21600, 43200, 86400, 172800, 345600, 604800, 864000, 1209600, 2592000];
const even = (m, n) => { const r = m / n || 1, p = 10 ** Math.floor(Math.log10(r)), f = r / p; return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * p; };
const hm = t => new Date(t * 1000).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }), sizes = { l: 46, r: 14, t: 20, b: 32 };
const alpha = (hex, a) => hex + Math.round(a * 255).toString(16).padStart(2, '0');
const FONT = '11px "Segoe UI",system-ui,sans-serif';
function fit2(cv, W, H) { const d = Math.min(2, devicePixelRatio || 1); if (cv.width !== Math.round(W * d) || cv.height !== Math.round(H * d)) { cv.width = Math.round(W * d); cv.height = Math.round(H * d); } const g = cv.getContext('2d'); g.setTransform(d, 0, 0, d, 0, 0); g.clearRect(0, 0, W, H); g.font = FONT; return g; }
const merged = L => { const o = []; for (const e of L) o.at(-1) && e.x - o.at(-1).x < 13 ? (o.at(-1).list.push(e), o.at(-1)) : o.push({ x: e.x, list: [e] }); return o; };
function drawPlot(e) {
  const k = e.dataset.plot, W = e.clientWidth, H = e.clientHeight; if (!W || !H || !spec(k)) return; const d = dataOf(k), g = fit2(e.children[0], W, H), c = d.c, { l, r, t, b } = sizes, x0 = l, x1 = W - r, y0 = t, y1 = H - b, P = COLOR[S.theme]; e.d = null;
  const live = (d.lines || []).filter(q => !q.off), stack = c.kind === 'area' || c.kind === 'bars', u = c.u;
  let hi = 0, lo = Infinity; if (stack) { const s = new Map(); for (const q of live) for (const p of q.pts) s.set(p[0], (s.get(p[0]) || 0) + p[1]); hi = Math.max(0, ...s.values()); lo = 0; } else for (const q of live) { hi = Math.max(hi, q.max ?? 0); lo = Math.min(lo, q.min ?? Infinity); }
  const M = marksOf(d), lim = (M.limits || []).filter(m => (c.lines || []).some(q => q[0] === m.metric)); for (const m of lim) if (m.threshold > hi && m.threshold < hi * 1.4) hi = m.threshold;
  const top = c.top?.(), from = c.auto && lo > 25 && Number.isFinite(lo) ? 1 : 0, room = H < 150 ? 3 : 4; let bot = 0, st, max;
  if (u === '%' && top === 100) { max = 100; st = 25; } else { const h = top ? Math.max(top, hi) : hi * 1.08 || 1; if (from) { st = even(h - lo * .85, room); bot = Math.floor(lo * .92 / st) * st; } else { st = even(h, room); if (u === 'requests' || u === 'tokens') st = Math.max(1, st === 2.5 ? 2 : st); } max = top && hi <= top ? top : Math.ceil(h / st) * st; }
  const X = v => x0 + (v - d.start) / d.sec * (x1 - x0), Y = v => y1 - (Math.min(v, max) - bot) / (max - bot) * (y1 - y0);
  // grid and axes
  g.lineWidth = 1; g.strokeStyle = P.line; g.fillStyle = P.text; g.textBaseline = 'middle'; g.textAlign = 'right';
  for (let v = bot; v <= max + st * .01; v += st) { const y = Math.round(Y(v)) + .5; g.beginPath(); g.moveTo(x0, y); g.lineTo(x1, y); g.stroke(); if (!(top && v < max && max - v < st * .4)) g.fillText(u === 'tokens' ? tok(v).replace(/\.0+(?=\D|$)/, '') : num(v, st < 1 ? st < .1 ? 2 : 1 : st % 1 ? 1 : 0), x0 - 7, y); }
  g.textAlign = 'left'; g.fillText(u, 2, 7);
  const tz = -new Date(d.end * 1000).getTimezoneOffset() * 60, ts = STEPS.find(s => d.sec / s <= (x1 - x0) / 74) || STEPS.at(-1); let day0 = ''; g.textBaseline = 'top'; g.textAlign = 'center';
  for (let v = Math.ceil((d.start + tz) / ts) * ts - tz; v <= d.end; v += ts) { const x = Math.round(X(v)) + .5; g.strokeStyle = P.line; g.beginPath(); g.moveTo(x, y0); g.lineTo(x, y1); g.stroke(); const dd = day(v), at = Math.max(x0 + 4, Math.min(x1 - 14, x)); if (ts < 86400) { g.fillText(hm(v), at, y1 + 6); if (dd !== day0) g.fillText(dd, at, y1 + 19); } else g.fillText(dd, at, y1 + 6); day0 = dd; }
  g.strokeStyle = alpha(P.text, .55); g.beginPath(); g.moveTo(x0, y1 + .5); g.lineTo(x1, y1 + .5); g.stroke();
  e.d = { ...d, X, Y, x0, x1, y0, y1, max, bot, M, live, stack }; e.setAttribute('role', 'img'); e.setAttribute('aria-label', `${c.t}. ` + live.map(q => `${q.n} now ${withU(q.now, u)}, highest ${withU(q.max, u)}`).join('. '));
  g.save(); g.beginPath(); g.rect(x0, y0 - 12, x1 - x0 + 1, y1 - y0 + 12); g.clip();
  // open alerts: a red band while they lasted
  for (const p of M.problems || []) { const a = Math.max(x0, X(p.start)), z = Math.min(x1, X(p.end || d.end)), own = (c.lines || []).some(q => q[0] === p.metric), col = p.severity === 'Critical' ? P.bad : P.warn; if (z < x0 || a > x1) continue; g.fillStyle = alpha(col, own ? .17 : .07); g.fillRect(a, y0, Math.max(2, z - a), y1 - y0); g.fillStyle = col; g.fillRect(a, y0 - 3, Math.max(3, z - a), 3); }
  if (S.focus && ['history', 'investigate'].includes(S.page)) { const a = X(S.focus.start), z = X(S.focus.end); g.fillStyle = alpha(P.orange, .22); g.fillRect(a, y0, Math.max(3, z - a), y1 - y0); }
  if (!d.lines || !live.some(q => q.pts.length)) { g.restore(); g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillStyle = P.text; g.fillText(d.error ? 'Could not be read' : d.lines ? (d.lines.length && !live.length ? 'All lines are switched off' : 'No reading in this time') : 'Reading…', (x0 + x1) / 2, (y0 + y1) / 2); legend(e); return hover(e); }
  // limits and capacity
  const dash = (v, col, label, under) => { if (v > max * 1.001 || v < bot) return; const y = Math.round(Y(v)) + .5; g.strokeStyle = col; g.setLineDash([5, 4]); g.beginPath(); g.moveTo(x0, y); g.lineTo(x1, y); g.stroke(); g.setLineDash([]); g.textAlign = 'left'; g.textBaseline = 'bottom'; const w = g.measureText(label).width; g.fillStyle = alpha(P.panel, .8); g.fillRect(x0 + 3, under ? y + 2 : y - 15, w + 6, 13); g.fillStyle = col; g.fillText(label, x0 + 6, under ? y + 15 : y - 2); };
  const gapAt = Math.max(d.step * 2.5, 150);
  if (c.kind === 'bars') {
    const bw = Math.max(1.5, (x1 - x0) * d.step / d.sec), gap = bw > 6 ? 2 : bw > 3 ? 1 : 0, base = new Map();
    for (const q of live) { g.fillStyle = ink(q.c); for (const p of q.pts) { if (!p[1]) continue; const a = base.get(p[0]) || 0, y = Y(a + p[1]), h = Y(a) - y; base.set(p[0], a + p[1]); g.globalAlpha = .92; g.fillRect(X(p[0]) + gap / 2, y, bw - gap, Math.max(1, h - (a ? 1 : 0))); } } g.globalAlpha = 1;
  } else if (c.kind === 'area') {
    const base = new Map(); for (const q of live) { const col = ink(q.c); let up = [], dn = []; const end = () => { if (!up.length) return; g.beginPath(); up.forEach((p, i) => i ? g.lineTo(p[0], p[1]) : g.moveTo(p[0], p[1])); g.strokeStyle = col; g.lineWidth = 1.5; g.stroke(); for (const p of dn.reverse()) g.lineTo(p[0], p[1]); g.closePath(); g.fillStyle = alpha(col, .34); g.fill(); up = []; dn = []; }; let last = 0; for (const p of q.pts) { if (last && p[0] - last > gapAt) end(); const a = base.get(p[0]) || 0, z = a + p[1]; base.set(p[0], z); up.push([X(p[0]), Y(z)]); dn.push([X(p[0]), Y(a)]); last = p[0]; } end(); }
  } else {
    for (const q of d.before || []) { if (live.every(z => z.n !== q.n)) continue; g.strokeStyle = alpha(ink(q.c), .5); g.lineWidth = 1.2; g.setLineDash([2, 3]); g.beginPath(); let last = 0; for (const p of q.pts) { p[0] - last > gapAt ? g.moveTo(X(p[0]), Y(p[1])) : g.lineTo(X(p[0]), Y(p[1])); last = p[0]; } g.stroke(); g.setLineDash([]); }
    for (const q of live) {
      const col = ink(q.c), P1 = q.pts, few = P1.length < (x1 - x0) / 4.5; if (!P1.length) continue; const runs = []; let run = null, last = 0; for (const p of P1) { if (!run || p[0] - last > gapAt * (c.dots ? 4 : 1)) runs.push(run = []); run.push(p); last = p[0]; }
      for (const R of runs) {
        if (live.length === 1 || S.lit === k + '|' + q.n) { const f = g.createLinearGradient(0, y0, 0, y1); f.addColorStop(0, alpha(col, .26)); f.addColorStop(1, alpha(col, .02)); g.fillStyle = f; g.beginPath(); g.moveTo(X(R[0][0]), y1); for (const p of R) g.lineTo(X(p[0]), Y(p[1])); g.lineTo(X(R.at(-1)[0]), y1); g.fill(); }
        // The lowest and highest reading inside each step, so no spike is averaged away.
        if (d.step > 60) { g.fillStyle = alpha(col, .2); g.beginPath(); R.forEach((p, i) => i ? g.lineTo(X(p[0]), Y(p[2])) : g.moveTo(X(p[0]), Y(p[2]))); for (let i = R.length; i--;) g.lineTo(X(R[i][0]), Y(R[i][3])); g.fill(); }
        g.strokeStyle = S.lit && S.lit.startsWith(k + '|') && S.lit !== k + '|' + q.n ? alpha(col, .3) : col; g.lineWidth = 1.8; g.lineJoin = 'round'; g.beginPath(); if (R.length === 1) g.moveTo(X(R[0][0]) - 1, Y(R[0][1])); R.forEach((p, i) => i || R.length === 1 ? g.lineTo(X(p[0]), Y(p[1])) : g.moveTo(X(p[0]), Y(p[1]))); g.stroke();
      }
      if (few || c.dots) { g.fillStyle = col; for (const p of P1) { g.beginPath(); g.arc(X(p[0]), Y(p[1]), 2.2, 0, 7); g.fill(); } }
    }
  }
  const capv = c.cap?.(); if (capv) dash(capv * .9999, alpha(P.text, .9), `${num(capv, 1)} ${u} capacity`, true);
  for (const m of lim) dash(m.threshold, m.severity === 'Critical' ? P.bad : P.warn, `Alert ${m.operator.toLowerCase()} ${num(m.threshold)}${u === '%' || u === '°C' ? u : ' ' + u}`);
  g.restore();
  // events: the amber line with its dot. Several close together share one, with their number.
  e.d.ev = merged((M.events || []).filter(m => m.time >= d.start && m.time <= d.end).map(m => ({ x: X(m.time), ...m })));
  for (const m of e.d.ev) { g.strokeStyle = alpha(P.warn, m.list.length > 1 ? .45 : .6); g.lineWidth = 1; g.beginPath(); g.moveTo(Math.round(m.x) + .5, y0); g.lineTo(Math.round(m.x) + .5, y1); g.stroke(); g.fillStyle = P.warn; g.beginPath(); if (m.list.length > 1) { const w = 13; g.roundRect(m.x - w / 2, y0 - 13, w, 12, 6); g.fill(); g.fillStyle = P.panel; g.textAlign = 'center'; g.textBaseline = 'middle'; g.font = '700 9.5px "Segoe UI",system-ui'; g.fillText(m.list.length > 9 ? '9+' : m.list.length, m.x, y0 - 6.5); g.font = FONT; } else { g.arc(m.x, y0 - 5, 3.5, 0, 7); g.fill(); } }
  legend(e); hover(e);
}
/** The value of a line at a time, or null when nothing was recorded near it. */
function valueAt(q, t, step, bucket) { const P = q.pts; if (!P.length) return null; if (bucket) return P.find(p => t >= p[0] && t < p[0] + step) || null; let a = 0, z = P.length - 1; while (a < z) { const m = (a + z) >> 1; P[m][0] < t ? a = m + 1 : z = m; } if (a && t - P[a - 1][0] < Math.abs(P[a][0] - t)) a--; return Math.abs(P[a][0] - t) <= Math.max(step * 1.6, 100) ? P[a] : null; }
function legend(e) {
  const k = e.dataset.plot, L = e.nextElementSibling, d = e.d; if (!L?.dataset.leg) return; if (!d?.lines) { if (!L.firstChild) L.innerHTML = '<table><tr><td>&nbsp;</td></tr></table>'; return; }
  const cur = S.cur, u = d.c.u, bars = d.c.kind === 'bars';
  const html = `<table><thead><tr><th>${bars ? `Per ${d.step >= 86400 ? span(d.step).replace('24 h', 'day') : span(d.step)}` : S.compare && d.before ? 'Dotted: the time before' : ''}</th><th>${cur ? 'At ' + hm(cur) : bars ? 'Total' : 'Now'}</th><th>Min</th><th>Avg</th><th>Max</th></tr></thead><tbody>${d.lines.map(q => { const v = cur ? valueAt(q, cur, d.step, bars)?.[1] : bars ? q.sum : S.until ? q.now : q.now; return `<tr class="${q.off ? 'off' : ''}"><td><button data-line="${esc(k + '|' + q.n)}" aria-pressed="${!q.off}" title="Press to hide or show. Double-click to see only this one."><i style="background:${ink(q.c)}"></i>${esc(q.n)}</button></td><td><b>${withU(v, u)}</b></td><td>${val(q.min, u)}</td><td>${val(q.avg, u)}</td><td>${val(q.max, u)}</td></tr>`; }).join('')}</tbody></table>`;
  if (L.last !== html) { L.last = html; const t = document.createElement('div'); t.innerHTML = html; morph(L, t); }
}
/** The crosshair, on every chart at the same moment, and the part being chosen while dragging. */
function hover(e) {
  const d = e.d, g = fit2(e.children[1], e.clientWidth, e.clientHeight); if (!d?.lines) return; const P = COLOR[S.theme], t = S.cur;
  if (S.drag) { const a = Math.max(d.x0, d.X(Math.min(...S.drag))), z = Math.min(d.x1, d.X(Math.max(...S.drag))); if (z > a) { g.fillStyle = alpha(P.violet, .22); g.fillRect(a, d.y0, z - a, d.y1 - d.y0); g.strokeStyle = P.violet; g.strokeRect(a + .5, d.y0 + .5, z - a, d.y1 - d.y0); } }
  if (!t || t < d.start || t > d.end) return; const x = Math.round(d.X(t)) + .5; g.strokeStyle = alpha(P.strong, .75); g.lineWidth = 1; g.beginPath(); g.moveTo(x, d.y0 - 6); g.lineTo(x, d.y1); g.stroke();
  if (d.stack) return; for (const q of d.live) { const p = valueAt(q, t, d.step); if (!p) continue; g.fillStyle = ink(q.c); g.strokeStyle = P.panel; g.lineWidth = 2; g.beginPath(); g.arc(d.X(p[0]), d.Y(p[1]), 4, 0, 7); g.fill(); g.stroke(); }
}
const redraw = k => plots().forEach(e => { if (e.dataset.plot === k) drawPlot(e); });
let plotSizes; const plots = () => $$('.plot[data-plot]');
function paint() { const L = plots(); plotSizes?.disconnect(); plotSizes = new ResizeObserver(() => plots().forEach(e => { if (e.children[0].style && (e.was !== e.clientWidth + 'x' + e.clientHeight)) { e.was = e.clientWidth + 'x' + e.clientHeight; drawPlot(e); } })); for (const e of L) { e.was = e.clientWidth + 'x' + e.clientHeight; drawPlot(e); plotSizes.observe(e); } for (const e of $$('.gx')) moveCross(e); }
const moveCross = e => { const w = { end: S.until || nowS() }, sec = +e.dataset.sec || S.range, f = S.cur ? 1 - (w.end - S.cur) / sec : -1; e.style.opacity = f >= 0 && f <= 1 ? 1 : 0; e.style.left = f * 100 + '%'; };
let waiting = 0; const follow = () => { if (!waiting) waiting = requestAnimationFrame(() => { waiting = 0; for (const e of plots()) { hover(e); legend(e); } for (const e of $$('.gx')) moveCross(e); }); };
function tip(e, x, y) {
  const box = id('tip'), d = e?.d; if (!d?.lines || !S.cur) { box.hidden = true; return; } const u = d.c.u, bars = d.c.kind === 'bars', t = S.cur, near = (d.ev || []).filter(m => Math.abs(m.x - d.X(t)) < 9).flatMap(m => m.list).slice(0, 5), prob = (d.M.problems || []).filter(p => t >= p.start && t <= (p.end || d.end));
  const rows = d.live.map(q => { const p = valueAt(q, t, d.step, bars); return p && (!bars || p[1]) ? `<tr><td><i style="background:${ink(q.c)}"></i>${esc(q.n)}</td><td><b>${withU(p[1], u)}</b></td><td>${d.step > 60 && !d.stack && p[2] - p[3] > .05 ? `${val(p[3], u)} to ${val(p[2], u)}` : ''}</td></tr>` : ''; }).join(''), total = d.stack && d.live.length > 1 ? d.live.reduce((a, q) => a + (valueAt(q, t, d.step, bars)?.[1] || 0), 0) : null, at = bars ? Math.floor((t - (d.live[0]?.pts[0]?.[0] || 0)) / d.step) * d.step + (d.live[0]?.pts[0]?.[0] || t) : t;
  box.innerHTML = `<time>${new Date(at * 1000).toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric' })}, ${hm(at)}${bars ? ' to ' + hm(at + d.step) : d.step <= 60 && !bars ? ':' + String(Math.floor(at % 60)).padStart(2, '0') : ''}</time>${rows ? `<table>${rows}${total != null ? `<tr class="sum"><td>Together</td><td><b>${withU(total, u)}</b></td><td></td></tr>` : ''}</table>` : '<p>No reading here</p>'}${prob.map(p => `<p class="p"><i></i>${esc(p.rule)}, ${p.end ? 'lasted ' + span(p.end - p.start) : 'open'}</p>`).join('')}${near.map(m => `<p class="v"><i></i>${hm(m.time)} ${esc(m.title)}</p>`).join('')}${d.c.fixed || d.c.plain ? '' : '<small>Click to investigate, drag to zoom</small>'}`;
  box.hidden = false; const R = root.getBoundingClientRect(), w = box.offsetWidth, h = box.offsetHeight; box.style.left = Math.max(6, x + 18 + w > R.width ? x - w - 18 : x + 18) + 'px'; box.style.top = Math.max(6, Math.min(R.height - h - 6, y - h / 2)) + 'px';
}
/** Changes the time of the page. The way back is kept, so a double-click undoes every zoom. */
function zoomTo(a, z) { const sec = Math.max(300, Math.round(z - a)); if (!S.back) S.back = [S.range, S.until]; let end = Math.round(z); if (end > nowS()) end = 0; S.range = sec; S.until = end; S.cur = null; draw(); }
const unzoom = () => { if (S.back) { [S.range, S.until] = S.back; S.back = null; } else S.until = 0; S.cur = null; draw(); };
const tOf = (e, ev) => { const q = e.getBoundingClientRect(), d = e.d; return d.start + Math.max(0, Math.min(1, (ev.clientX - q.left - d.x0) / (d.x1 - d.x0))) * d.sec; };
let grip = null, later;
document.addEventListener('pointerdown', ev => { const e = ev.target.closest?.('.plot'); if (!e?.d || ev.button) return; clearTimeout(later); grip = { e, t: tOf(e, ev), x: ev.clientX }; try { e.setPointerCapture(ev.pointerId); } catch {} });
document.addEventListener('pointermove', ev => {
  const e = grip?.e || ev.target.closest?.('.plot'), ok = e?.d?.lines; if (!ok) { if (S.cur) { S.cur = null; follow(); tip(); } return; }
  S.cur = tOf(e, ev); if (grip && !e.d.c.fixed && Math.abs(ev.clientX - grip.x) > 4) S.drag = [grip.t, S.cur]; follow(); const R = root.getBoundingClientRect(); tip(e, ev.clientX - R.left, ev.clientY - R.top);
});
document.addEventListener('pointerup', ev => { const g = grip; grip = null; if (!g) return; const d = S.drag; S.drag = null; if (g.e.d?.c.fixed || g.e.d?.c.plain) return follow(); if (d) { tip(); return zoomTo(Math.min(...d), Math.max(...d)); } if (!g.e.d) return; const t = Math.round(g.t); clearTimeout(later); later = setTimeout(() => { S.cur = null; tip(); follow(); lookAt(t); }, 280); });
document.addEventListener('pointercancel', () => { grip = S.drag = null; });
document.addEventListener('dblclick', ev => { if (ev.target.closest?.('.plot')) { clearTimeout(later); unzoom(); } const b = ev.target.closest?.('[data-line]'); if (b) { const [k] = b.dataset.line.split('|'), all = plots().find(e => e.dataset.plot === k).d.lines.map(q => k + '|' + q.n), only = all.every(x => x === b.dataset.line || S.off.has(x)); for (const x of all) only || x === b.dataset.line ? S.off.delete(x) : S.off.add(x); redraw(k); } });
document.addEventListener('click', ev => { const b = ev.target.closest?.('[data-line]'); if (!b || ev.detail > 1) return; const x = b.dataset.line; S.off.has(x) ? S.off.delete(x) : S.off.add(x); redraw(x.split('|')[0]); });
document.addEventListener('pointerover', ev => { const b = ev.target.closest?.('[data-line]'), x = b?.dataset.line || null; if (x !== S.lit) { const k = (x || S.lit).split('|')[0]; S.lit = x; redraw(k); } });
// ---------- small lines for figures and tables ----------
/** One answer holds many readings, so a table of thirty small lines is one request. */
function many(ids, sec = S.range) { const out = {}; for (let i = 0; i < ids.length; i += 40) Object.assign(out, ask(`plot?host=${enc(one())}&sec=${sec}&to=${S.until}&ids=${ids.slice(i, i + 40).map(enc).join(',')}`, sec > 86400 ? 120 : 30).data?.series || {}); return out; }
function spark(pts, c = 'cyan', w = 120, h = 30, from0) {
  if (!pts || pts.length < 2) return `<svg class="spark" viewBox="0 0 ${w} ${h}" aria-hidden="true"></svg>`; let P = pts; if (P.length > w) { const n = Math.ceil(P.length / w), o = []; for (let i = 0; i < P.length; i += n) o.push(P.slice(i, i + n).reduce((a, b) => b[1] > a[1] ? b : a)); P = o; }
  let lo = Math.min(...P.map(p => p[1])), hi = Math.max(...P.map(p => p[1])); if (from0) lo = 0; if (hi - lo < 1e-6) { hi = lo + 1; } const t0 = P[0][0], T = P.at(-1)[0] - t0 || 1, d = P.map((p, i) => `${i ? 'L' : 'M'}${((p[0] - t0) / T * w).toFixed(1)} ${(h - 2 - (p[1] - lo) / (hi - lo) * (h - 4)).toFixed(1)}`).join('');
  return `<svg class="spark c-${c}" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" aria-hidden="true"><path class="f" d="${d}L${w} ${h}L0 ${h}Z"/><path class="s" d="${d}"/></svg>`;
}
const stats = p => { if (!p?.length) return {}; let a = Infinity, z = -Infinity, s = 0; for (const x of p) { a = Math.min(a, x[3] ?? x[1]); z = Math.max(z, x[2] ?? x[1]); s += x[1]; } return { min: a, max: z, avg: s / p.length }; };
