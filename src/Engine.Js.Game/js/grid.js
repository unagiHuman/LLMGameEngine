// CSS grid for the visible HTML (ui.js): the track lists, where items go and how large the tracks get. No boxes and no text here:
// ui.js gives each item's contributions, and places the boxes in the areas it gets back.

// The words of a CSS value: spaces inside (), [] and quotes do not split.
export function words(v) {
  const out = []; let depth = 0, quote = '', cur = '';
  for (let i = 0; i < v.length; i++) {
    const c = v[i];
    if (quote) { cur += c; if (c === '\\') cur += v[++i] ?? ''; else if (c === quote) quote = ''; continue; }
    if (c === '"' || c === "'") quote = c; else if (c === '(' || c === '[') depth++; else if (c === ')' || c === ']') depth--;
    if (/\s/.test(c) && depth <= 0) { if (cur) out.push(cur); cur = ''; } else cur += c;
  }
  if (cur) out.push(cur);
  return out;
}
// a / b / c, not inside parentheses or quotes.
export function slashes(v) {
  const out = [[]];
  for (const w of words(v.replace(/("[^"]*"|'[^']*'|\([^()]*\))|\//g, (m, kept) => kept ?? ' / '))) w === '/' ? out.push([]) : out.at(-1).push(w);
  return out.map(l => l.join(' '));
}

// ---------- tracks ----------
// {tracks: [{min, max}], names: Map(name -> lines from 0), fit: [first, end] of an auto-fit}. A size is {k: 'px' | 'fr' | 'fit', v}
// or {k: 'auto' | 'min-content' | 'max-content'}. space: the content box (null: not known), len: a length or null.
export function parseTracks(v, space, gap, len, note) {
  const names = new Map(), tracks = []; let fit = null;
  const size = t => {
    if (/^[\d.]+fr$/i.test(t)) return {k: 'fr', v: parseFloat(t)};
    if (t === 'auto' || t === 'min-content' || t === 'max-content') return {k: t};
    if (space == null && t.includes('%')) return {k: 'auto'};
    const n = len(t); return n == null ? {k: 'auto'} : {k: 'px', v: Math.max(0, n)};
  };
  const track = t => {
    let m = /^minmax\(([\s\S]*)\)$/i.exec(t);
    if (m) { const c = comma(m[1]), min = size(m[1].slice(0, c).trim()); return {min: min.k === 'fr' ? {k: 'auto'} : min, max: size(m[1].slice(c + 1).trim())}; }
    m = /^fit-content\(([\s\S]*)\)$/i.exec(t);
    if (m) { const n = size(m[1].trim()); return {min: {k: 'auto'}, max: n.k === 'px' ? {k: 'fit', v: n.v} : {k: 'max-content'}}; }
    const n = size(t); return {min: n.k === 'fr' ? {k: 'auto'} : n, max: n};
  };
  const name = t => { for (const n of t.slice(1, -1).split(/\s+/).filter(Boolean)) names.set(n, [...(names.get(n) || []), tracks.length]); };
  const plain = l => { for (const t of l) if (t[0] === '[') name(t); else tracks.push(track(t)); };
  if (!v || v === 'none') return {tracks, names, fit};
  if (/^(subgrid|masonry)\b/.test(v)) { note(v); return {tracks, names, fit}; }
  const list = words(v), automatic = t => /^repeat\(\s*auto-fi(ll|t)\b/i.test(t), fixed = t => t.max.k === 'px' ? Math.max(t.max.v, t.min.k === 'px' ? t.min.v : 0) : t.min.k === 'px' ? t.min.v : 0;
  for (const t of list) {
    const m = /^repeat\(([\s\S]*)\)$/i.exec(t);
    if (!m) { plain([t]); continue; }
    const c = comma(m[1]), inner = words(m[1].slice(c + 1)), count = m[1].slice(0, c).trim().toLowerCase();
    if (!automatic(t)) { for (let k = Math.min(1000, parseInt(count) || 0); k > 0; k--) plain(inner); continue; }
    // As many as fit in the space that the other tracks leave; one when the space is not known.
    const one = inner.filter(x => x[0] !== '[').map(track), step = one.reduce((a, x) => a + fixed(x) + gap, 0);
    let rest = space == null ? 0 : space + gap;
    for (const o of list) if (o !== t && o[0] !== '[') { const r = /^repeat\(([\s\S]*)\)$/i.exec(o), l = r ? words(r[1].slice(comma(r[1]) + 1)).filter(x => x[0] !== '[') : [o]; rest -= (r ? parseInt(r[1]) || 0 : 1) * l.reduce((a, x) => a + fixed(track(x)) + gap, 0); }
    const first = tracks.length, n = step > 0 ? Math.max(1, Math.min(1000, Math.floor(rest / step + 1e-6))) : 1;
    for (let k = 0; k < n; k++) plain(inner);
    if (count === 'auto-fit') fit = [first, tracks.length];
  }
  return {tracks, names, fit};
}
const comma = v => { let depth = 0; for (let k = 0; k < v.length; k++) { if (v[k] === '(' || v[k] === '[') depth++; else if (v[k] === ')' || v[k] === ']') depth--; else if (v[k] === ',' && !depth) return k; } return v.length; };

// grid-template-areas: {rows, columns, areas: name -> [row, column, end row, end column]}.
export function parseAreas(v) {
  const lines = v && v !== 'none' ? words(v).map(l => l.replace(/^["']|["']$/g, '').trim().split(/\s+/)) : [], areas = new Map();
  lines.forEach((l, r) => l.forEach((n, c) => { if (/^\.+$/.test(n)) return; const a = areas.get(n); if (a) { a[2] = Math.max(a[2], r + 1); a[3] = Math.max(a[3], c + 1); } else areas.set(n, [r, c, r + 1, c + 1]); }));
  return {rows: lines.length, columns: Math.max(0, ...lines.map(l => l.length)), areas};
}

// ---------- placement ----------
// One axis of an item, from its -start and -end values: {start: line from 0 (null: auto), span}.
export function lines(from, to, count, names) {
  const read = (v, side) => {
    if (v == null || v === 'auto') return null;
    const l = words(v), span = l.some(x => /^span$/i.test(x)), n = l.map(Number).find(Number.isInteger), name = l.find(x => !/^span$/i.test(x) && !Number.isInteger(+x));
    if (span) return {span: Math.max(1, n ?? 1)};
    if (!name) return n ? {line: n > 0 ? n - 1 : count + 1 + n} : null;
    const at = n === undefined && names.get(name + '-' + side) || names.get(name) || [], k = n ?? 1;
    return {line: (k > 0 ? at[k - 1] : at[at.length + k]) ?? count + Math.max(1, Math.abs(k) - at.length)}; // no such line: after the last
  };
  const a = read(from, 'start'), b = read(to, 'end');
  if (a?.line != null && b?.line != null) { const [s, e] = a.line <= b.line ? [a.line, b.line] : [b.line, a.line]; return {start: s, span: Math.max(1, e - s)}; }
  if (a?.line != null) return {start: a.line, span: b?.span ?? 1};
  if (b?.line != null) return {start: b.line - (a?.span ?? 1), span: a?.span ?? 1};
  return {start: null, span: a?.span ?? b?.span ?? 1};
}
// Puts each item {row, column} (from lines()) in the grid, in order: the row and column where it starts and ends. Returns how many
// tracks there are and how many came before the first line.
export function place(items, rows, columns, flow) {
  const across = /column/.test(flow), dense = /dense/.test(flow), M = across ? 'column' : 'row', N = across ? 'row' : 'column', taken = new Set();
  const before = {row: 0, column: 0}, count = {row: rows, column: columns};
  for (const k of ['row', 'column']) {
    before[k] = -Math.min(0, ...items.map(i => i[k].start ?? 0)); count[k] += before[k];
    for (const i of items) { if (i[k].start != null) i[k].start += before[k]; count[k] = Math.max(count[k], (i[k].start ?? 0) + i[k].span); }
  }
  const free = (m, n, i) => { for (let a = 0; a < i[M].span; a++) for (let b = 0; b < i[N].span; b++) if (taken.has((m + a) * 65536 + n + b)) return false; return true; };
  const put = (m, n, i) => { i[M].start = m; i[N].start = n; for (let a = 0; a < i[M].span; a++) for (let b = 0; b < i[N].span; b++) taken.add((m + a) * 65536 + n + b); count[M] = Math.max(count[M], m + i[M].span); count[N] = Math.max(count[N], n + i[N].span); };
  const left = [];
  for (const i of items) if (i[M].start != null && i[N].start != null) put(i[M].start, i[N].start, i); else left.push(i);
  const next = new Map();
  for (const i of left) if (i[M].start != null) { const m = i[M].start; let n = dense ? 0 : next.get(m) ?? 0; while (!free(m, n, i)) n++; put(m, n, i); next.set(m, n + i[N].span); }
  let m = 0, n = 0;
  for (const i of left) {
    if (i[M].start != null) continue;
    if (dense) m = n = 0;
    if (i[N].start != null) { if (i[N].start < n) m++; n = i[N].start; while (!free(m, n, i)) m++; }
    else for (;; n++) { if (n + i[N].span > count[N]) { m++; n = 0; } if (free(m, n, i)) break; }
    put(m, n, i);
  }
  return {rows: count.row, columns: count.column, before};
}

// ---------- sizes ----------
// Room for `space` in equal shares, none over its limit: [share of each, what is left].
function share(space, list, room) {
  const add = list.map(() => 0); let open = list.map((t, i) => i);
  while (space > 1e-6 && open.length) {
    const each = space / open.length, next = []; space = 0;
    for (const i of open) { const q = Math.max(0, Math.min(each, room(list[i]) - add[i])); add[i] += q; space += each - q; if (room(list[i]) - add[i] > 1e-6) next.push(i); }
    open = next;
  }
  return [add, space];
}
// The sizes of the tracks of one axis. items: {from, to (tracks), least(), min(), max()} (outer sizes); space: the content box or null, and
// then small: as small as the content allows (min-content) instead of as large as it wants.
export function sizeTracks(tracks, items, space, gap, stretch, small) {
  const all = tracks.map(t => ({...t, base: t.min.k === 'px' ? t.min.v : 0, limit: t.max.k === 'px' ? Math.max(t.max.v, t.min.k === 'px' ? t.min.v : 0) : Infinity}));
  const open = all.filter(t => !t.gone), gaps = gap * Math.max(0, open.length - 1), sum = (l, k = 'base') => l.reduce((a, t) => a + t[k], 0);
  const inside = i => all.slice(i.from, i.to).filter(t => !t.gone), flexible = t => t.max.k === 'fr';
  const spans = [...new Set(items.map(i => i.to - i.from))].sort((a, b) => a - b);
  // What the tracks in `among` (of those an item covers) need more, the most any item of the group asks for.
  const grow = (group, among, need, key) => {
    const plan = new Map();
    for (const i of group) {
      const l = inside(i), to = l.filter(among); if (!to.length) continue;
      const size = t => key === 'limit' && t.limit === Infinity ? t.base : t[key], extra = need(i, l) - l.reduce((a, t) => a + size(t), 0) - gap * (l.length - 1);
      if (!(extra > 0)) continue;
      let add;
      if (to.every(flexible)) { const f = to.reduce((a, t) => a + t.max.v, 0); add = to.map(t => f > 0 ? extra * t.max.v / f : extra / to.length); }
      else {
        const [first, more] = share(extra, to, t => key === 'limit' ? Infinity : t.limit - t.base); add = first;
        if (more > 1e-6) { const soft = to.filter(t => t.max.k !== 'px'), rest = soft.length ? soft : to; to.forEach((t, k) => { if (rest.includes(t)) add[k] += more / rest.length; }); }
      }
      to.forEach((t, k) => plan.set(t, Math.max(plan.get(t) ?? 0, add[k])));
    }
    for (const [t, v] of plan) { t[key] = (t[key] === Infinity ? t.base : t[key]) + v; if (t.limit < t.base) t.limit = t.base; }
  };
  const steps = (group, only) => {
    const ok = f => t => only(t) && f(t);
    // The least an item needs is no more than the tracks it covers may become.
    const least = (i, l) => { const v = i.least(); return l.every(t => t.max.k === 'px') ? Math.min(v, sum(l, 'limit') + gap * (l.length - 1)) : v; };
    grow(group, ok(t => t.min.k !== 'px'), least, 'base');
    grow(group, ok(t => t.min.k === 'min-content' || t.min.k === 'max-content'), i => i.min(), 'base');
    grow(group, ok(t => t.min.k === 'max-content'), i => i.max(), 'base');
    group = group.filter(i => !inside(i).some(flexible)); // an fr track has no limit
    const soft = t => t.max.k !== 'px', fresh = new Set(open.filter(t => t.limit === Infinity));
    grow(group, ok(soft), i => i.min(), 'limit');
    grow(group, ok(t => t.max.k === 'auto' || t.max.k === 'max-content' || t.max.k === 'fit'), i => i.max(), 'limit');
    for (const t of fresh) if (t.limit !== Infinity && t.max.k === 'fit') t.limit = Math.max(t.base, Math.min(t.limit, t.max.v));
  };
  for (const n of spans) steps(items.filter(i => i.to - i.from === n && (n === 1 || !inside(i).some(flexible))), () => true);
  const wide = items.filter(i => i.to - i.from > 1 && inside(i).some(flexible)); if (wide.length) steps(wide, flexible);
  for (const t of open) if (t.limit === Infinity) t.limit = t.base;
  // Up to the limits, then the fr tracks, then the auto ones.
  if (space == null) { if (!small) for (const t of open) if (!flexible(t)) t.base = Math.max(t.base, t.limit); }
  else { const [add] = share(space - gaps - sum(open), open.filter(t => !flexible(t)), t => t.limit - t.base); open.filter(t => !flexible(t)).forEach((t, k) => t.base += add[k]); }
  const fr = open.filter(flexible);
  if (fr.length && !(space == null && small)) {
    // The size of 1fr when these tracks fill the room; one that is larger already keeps its size.
    const unit = (l, room) => {
      let active = l.filter(flexible); room -= sum(l.filter(t => !flexible(t)));
      for (;;) { const f = Math.max(0, room) / Math.max(1, active.reduce((a, t) => a + t.max.v, 0)), over = active.filter(t => t.base > t.max.v * f + 1e-6); if (!over.length || !active.length) return f; for (const t of over) room -= t.base; active = active.filter(t => !over.includes(t)); }
    };
    const f = space != null ? unit(open, space - gaps) : Math.max(0, ...fr.map(t => t.base / Math.max(1, t.max.v)), ...items.filter(i => inside(i).some(flexible)).map(i => { const l = inside(i); return unit(l, i.max() - gap * (l.length - 1)); }));
    for (const t of fr) t.base = Math.max(t.base, f * t.max.v);
  }
  if (space != null && stretch) { const soft = open.filter(t => t.max.k === 'auto'), more = space - gaps - sum(open); if (more > 0) for (const t of soft) t.base += more / soft.length; }
  return {sizes: all.map(t => t.gone ? 0 : t.base), total: sum(open) + gaps};
}
// Where each track starts and ends, with justify-content / align-content for the room that is left.
export function positions(tracks, sizes, total, space, gap, how) {
  const free = space == null ? 0 : space - total, n = tracks.filter(t => !t.gone).length; let at = 0, between = gap;
  switch ((how ?? 'normal').replace(/^(safe|unsafe)\s+/, '')) {
    case 'center': at = free / 2; break;
    case 'end': case 'flex-end': case 'right': at = free; break;
    case 'space-between': if (free > 0 && n > 1) between += free / (n - 1); break;
    case 'space-around': if (free > 0) { between += free / n; at = free / n / 2; } break;
    case 'space-evenly': if (free > 0) { between += free / (n + 1); at = free / (n + 1); } break;
  }
  return tracks.map((t, i) => { const p = [at, at + sizes[i]]; if (!t.gone) at = p[1] + between; return p; });
}
