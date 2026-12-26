// Tables of the HTML screen (display: table and its parts), laid out as Chrome does: https://drafts.csswg.org/css-tables-3/.
// A part has b.part: 'table', 'caption', 'col', 'group', 'row' or 'cell'. ui.js lays out what is in a cell and paints.
const PARTS = {'table': 'table', 'inline-table': 'table', 'table-caption': 'caption', 'table-column': 'col', 'table-column-group': 'col', 'table-row-group': 'group', 'table-header-group': 'group', 'table-footer-group': 'group', 'table-row': 'row', 'table-cell': 'cell'};
const SIDES = ['top', 'right', 'bottom', 'left'], RANK = ['none', 'inset', 'groove', 'outset', 'ridge', 'dotted', 'dashed', 'solid', 'double'];
const sum = l => l.reduce((a, v) => a + v, 0);
export const partOf = display => PARTS[display];

// env: of ui.js: anon(b, display, children): a box without an element; later(c): an absolute box, laid out at the end; and its measures.
export function tabler({len, edges, hpb, vpb, declared, clampW, minWidth, maxContent, contentHeight, layoutBlock, baseOf, inFlow, anon, later, borderOf, place}) {
  // The boxes that are missing around the children of b: a row for cells, a cell for anything else in a row, a table around parts that stand alone.
  function complete(b) {
    const own = b.part, fits = own === 'table' ? ['caption', 'col', 'group', 'row'] : own === 'group' ? ['row'] : own === 'row' ? ['cell'] : null;
    const alone = c => c.part && c.part !== 'table' && inFlow(c), blank = c => c.text != null && !c.text.trim();
    if (own === 'col') return; if (!fits && !b.children.some(alone)) return;
    const out = []; let run = [];
    const flush = () => {
      while (run.length && blank(run.at(-1))) run.pop();
      if (run.length) { const c = anon(b, fits ? own === 'row' ? 'table-cell' : 'table-row' : 'table', run); for (const k of run) if (k.parent) k.parent = c; complete(c); out.push(c); } run = [];
    };
    for (const c of b.children) {
      if (fits ? fits.includes(c.part) || !inFlow(c) : !alone(c) && !(run.length && blank(c))) { flush(); out.push(c); } else if (run.length || !blank(c)) run.push(c);
    }
    flush(); b.children = out;
  }

  // The rows in the order they show, the cells with the rows and columns they cover, and the columns.
  function gridOf(b) {
    if (b.grid) return b.grid;
    const kids = b.children.filter(c => c.part && inFlow(c)), groups = [], loose = {box: null, rows: []}; let head = null, foot = null, last = null;
    for (const c of kids) {
      if (c.part === 'group') { const g = {box: c, rows: c.children.filter(r => r.part === 'row' && inFlow(r))}; last = null; if (c.display === 'table-header-group' && !head) head = g; else if (c.display === 'table-footer-group' && !foot) foot = g; else groups.push(g); }
      else if (c.part === 'row') { if (!last) groups.push(last = {...loose, rows: []}); last.rows.push(c); }
    }
    const all = [head, ...groups, foot].filter(Boolean), rows = [], cells = [], cols = [];
    for (const g of all) {
      const from = rows.length, end = from + g.rows.length, taken = [];
      for (const row of g.rows) {
        const r = rows.length; rows.push({b: row, group: g.box, cells: []}); let c = 0;
        for (const cell of row.children) {
          if (cell.part !== 'cell' || !inFlow(cell)) continue;
          const n = (a, most) => { const v = cell.anon ? 1 : parseInt(cell.el.getAttribute?.(a)); return v >= 0 ? Math.min(v, most) : 1; }, cs = n('colspan', 1000) || 1, rs = Math.min(n('rowspan', 65534) || end, end - r);
          while (taken[r]?.[c]) c++;
          for (let y = r; y < r + rs; y++) for (let x = c; x < c + cs; x++) (taken[y] ??= [])[x] = true;
          const one = {b: cell, r, c, rs, cs}; cells.push(one); rows[r].cells.push(one); c += cs;
        }
      }
    }
    const column = (c, group) => { const n = Math.max(1, Math.min(1000, parseInt(c.el.getAttribute?.('span')) || 1)); for (let k = 0; k < n; k++) cols.push({b: c, group}); };
    for (const c of kids) if (c.part === 'col') { const inside = c.display === 'table-column-group' ? c.children.filter(k => k.part === 'col') : []; if (inside.length) for (const k of inside) column(k, c); else column(c, null); }
    // Columns that only spanning cells reach are not there, unless a <col> makes them.
    let count = cols.length; for (const x of cells) count = Math.max(count, x.c + 1); const starts = new Set(cells.map(x => x.c));
    for (let k = count; k < Math.max(0, ...cells.map(x => x.c + x.cs)); k++) if (starts.has(k)) count = k + 1;
    for (const x of cells) x.cs = Math.min(x.cs, count - x.c);
    const s = b.s, collapse = s['border-collapse'] === 'collapse', [h = '0', v = h] = String(s['border-spacing'] ?? '0').trim().split(/\s+/), px = t => collapse ? 0 : len(t, 0, s['font-size']) ?? 0;
    const g = b.grid = {rows, cells, cols, count, groups: all, collapse, sx: px(h), sy: px(v), captions: kids.filter(c => c.part === 'caption')};
    if (collapse) borders(b, g);
    return g;
  }

  // border-collapse: the border that wins on each piece of the lines between the cells; half of it is in the cell on each side.
  function borders(b, g) {
    const R = g.rows.length, C = g.count, at = Array.from({length: R}, () => []); for (const x of g.cells) for (let r = x.r; r < x.r + x.rs; r++) for (let c = x.c; c < x.c + x.cs; c++) at[r][c] ??= x;
    const wins = l => { let best = null; for (const [box, side] of l) { if (!box) continue; const v = borderOf(box.s, side); if (v.style === 'hidden') return null; if (v.w > 0 && (!best || v.w > best.w || v.w === best.w && RANK.indexOf(v.style) > RANK.indexOf(best.style))) best = v; } return best; };
    const H = [], V = [], group = r => g.rows[r]?.group, col = c => g.cols[c]?.b, over = c => g.cols[c]?.group;
    for (let r = 0; r <= R; r++) { H.push([]); for (let c = 0; c < C; c++) {
      const up = at[r - 1]?.[c], down = at[r]?.[c]; if (up && up === down) { H[r].push(null); continue; }
      const edge = r === 0 || r === R, side = r === 0 ? 'top' : 'bottom', apart = group(r - 1) !== group(r);
      H[r].push(wins([[up?.b, 'bottom'], [down?.b, 'top'], [g.rows[r - 1]?.b, 'bottom'], [g.rows[r]?.b, 'top'], ...apart ? [[group(r - 1), 'bottom'], [group(r), 'top']] : [], ...edge ? [[col(c), side], [over(c), side], [b, side]] : []]));
    } }
    for (let r = 0; r < R; r++) { V.push([]); for (let c = 0; c <= C; c++) {
      const left = at[r][c - 1], right = at[r][c]; if (left && left === right) { V[r].push(null); continue; }
      const edge = c === 0 || c === C, side = c === 0 ? 'left' : 'right';
      V[r].push(wins([[left?.b, 'right'], [right?.b, 'left'], ...edge ? [[g.rows[r].b, side], [group(r), side]] : [], [col(c - 1), 'right'], [col(c), 'left'], ...over(c - 1) !== over(c) ? [[over(c - 1), 'right'], [over(c), 'left']] : [], ...edge ? [[b, side]] : []]));
    } }
    const most = l => Math.max(0, ...l.map(v => v?.w ?? 0)) / 2, line = (r, x) => H[r].slice(x.c, x.c + x.cs), side = (c, x) => V.slice(x.r, x.r + x.rs).map(l => l[c]);
    for (const x of g.cells) x.b.half = [most(line(x.r, x)), most(side(x.c + x.cs, x)), most(line(x.r + x.rs, x)), most(side(x.c, x))];
    b.half = R && C ? [most(H[0]), most(V.map(l => l[C])), most(H[R]), most(V.map(l => l[0]))] : SIDES.map(k => borderOf(b.s, k).w / 2);
    g.H = H; g.V = V;
  }

  // Sizes for columns {min, max, pct, fixed} that fill the width.
  function share(cols, width) {
    const min = cols.map(c => c.min), pct = cols.map(c => c.pct != null ? Math.max(c.min, c.pct * width + (c.more ?? 0)) : c.min), some = cols.map((c, k) => c.pct == null && c.fixed ? c.max : pct[k]), max = cols.map((c, k) => c.pct == null ? c.max : pct[k]);
    let was = min; if (width <= sum(min)) return min;
    for (const next of [pct, some, max]) { const a = sum(was), z = sum(next); if (width < z) return was.map((v, k) => v + (next[k] - v) * (width - a) / (z - a)); was = next; }
    const free = width - sum(max), auto = cols.map(c => c.pct == null && !c.fixed), kinds = [[auto, c => c.max], [cols.map(c => c.pct == null && c.fixed), c => c.max], [cols.map(c => c.pct != null), c => c.pct]];
    if (!cols.some((c, k) => auto[k] && c.even)) for (const [on, weight] of kinds) { const total = sum(cols.map((c, k) => on[k] ? weight(c) : 0)); if (total > 0) return max.map((v, k) => on[k] ? v + free * weight(cols[k]) / total : v); }
    const n = auto.some(Boolean) ? auto : cols.map(() => true), many = n.filter(Boolean).length; return max.map((v, k) => n[k] ? v + free / many : v);
  }

  // The narrowest and widest size of each column, and of all of them, without the spacing.
  function columnsOf(b) {
    const g = gridOf(b); if (g.columns) return g.columns;
    const cols = Array.from({length: g.count}, () => ({min: 0, max: 0, pct: null, fixed: false})), fixed = b.s['table-layout'] === 'fixed' && b.s.width != null && b.s.width !== 'auto';
    const given = box => { const v = box.s.width; if (v == null || v === 'auto') return {}; const p = /^([\d.]+)%$/.exec(v); if (p) return {pct: p[1] / 100, more: fixed && box.part === 'cell' && box.s['box-sizing'] !== 'border-box' ? hpb(box) : 0}; const w = len(v, 0, box.s['font-size']); return w == null ? {} : {w: box.part === 'col' || box.s['box-sizing'] === 'border-box' ? w : w + hpb(box)}; };
    g.cols.forEach(({b: c, group}, k) => { const v = given(c), o = cols[k], w = v.w ?? (v.pct == null && group ? given(group).w : null); if (v.pct != null) o.pct = v.pct; else if (w != null) { o.max = w; o.fixed = o.own = true; } });
    if (fixed) {
      for (const x of g.rows[0]?.cells ?? []) {
        edges(x.b, 0); const v = given(x.b), l = cols.slice(x.c, x.c + x.cs), free = l.filter(o => !o.fixed && o.pct == null); if (free.length < l.length) continue;
        if (v.pct != null) for (const o of l) { o.pct = v.pct / l.length; o.more = v.more / l.length; } else if (v.w != null) for (const o of l) { o.max = Math.max(0, v.w - g.sx * (l.length - 1)) / l.length; o.fixed = true; }
      }
      for (const o of cols) { o.min = o.fixed ? o.max : 0; o.even = true; }
    } else {
      const wants = g.cells.map(x => {
        edges(x.b, 0); const v = given(x.b), min = clampW(x.b, minWidth(x.b), null); let max = Math.max(min, clampW(x.b, maxContent(x.b), null)); if (v.w != null) max = Math.max(min, clampW(x.b, v.w, null));
        return {x, min, max, pct: v.pct ?? null, fixed: v.w != null};
      });
      for (const {x, min, max, pct, fixed} of wants) if (x.cs === 1) {
        const o = cols[x.c]; o.min = Math.max(o.min, min);
        if (fixed && !o.fixed) { o.fixed = true; o.max = max; } else if (fixed || !o.fixed) o.max = Math.max(o.max, max);
        if (pct != null) o.pct = Math.max(o.pct ?? 0, pct);
      }
      for (const o of cols) o.max = Math.max(o.min, o.max);
      for (const {x, min, max, pct, fixed} of wants.filter(v => v.x.cs > 1).sort((a, b) => a.x.cs - b.x.cs)) {
        const l = cols.slice(x.c, x.c + x.cs), gaps = g.sx * (x.cs - 1);
        if (pct != null) { const free = l.filter(o => o.pct == null), rest = pct - sum(l.map(o => o.pct ?? 0)), all = sum(free.map(o => o.max)); if (rest > 0) for (const o of free) o.pct = rest * (all ? o.max / all : 1 / free.length); }
        const least = share(l, min - gaps), most = share(l, max - gaps); l.forEach((o, k) => { o.min = Math.max(o.min, least[k]); o.max = Math.max(o.min, o.max, most[k]); }); if (fixed && l.every(o => !o.fixed && o.pct == null)) for (const o of l) o.fixed = true;
      }
    }
    let left = 1; for (const o of cols) if (o.pct != null) { o.pct = Math.min(o.pct, left); left -= o.pct; }
    const plain = sum(cols.map(o => o.pct == null ? o.max : 0)), min = sum(cols.map(o => o.min)); let max = sum(cols.map(o => o.max));
    if (left < 1) { for (const o of cols) if (o.pct) max = Math.max(max, o.max / o.pct); if (plain && left > 0) max = Math.max(max, plain / left); if (plain && left <= 0) max = Infinity; }
    return g.columns = {cols, min, max: Math.max(min, max), fixed};
  }
  const gaps = g => g.count ? g.sx * (g.count + 1) : 0;
  // The border-box width: at least its columns, at most what they want in the room there is (null: any). own: its declared width.
  function widthOf(b, own, room) {
    const g = gridOf(b); edges(b, room ?? 0); const c = columnsOf(b), more = hpb(b) + gaps(g), named = g.captions.length ? Math.max(...g.captions.map(k => { edges(k, 0); return minWidth(k) + k.m[1] + k.m[3]; })) : 0;
    const least = Math.max(c.min + more, named); return own != null ? Math.max(own, least) : Math.max(least, Math.min(c.max + more, room ?? 1e6));
  }

  // The heights of the rows for these column widths, each cell with its own content height and baseline.
  function heights(b, g, spanned, high) {
    const rows = g.rows.map(r => { const v = r.b.s.height, p = /^([\d.]+)%$/.exec(v ?? ''); return {h: p ? 0 : len(v, null, r.b.s['font-size']) ?? 0, pct: p && high != null ? p[1] / 100 : null, own: v != null && v !== 'auto' && !p, up: 0, down: 0, cells: r.cells}; });
    for (const x of g.cells) {
      const c = x.b, w = spanned(x); edges(c, w); c.drop = 0; x.w = w; x.high = contentHeight(c, w); const own = declared(c, 'height', null), p = /^([\d.]+)%$/.exec(c.s.height ?? ''); x.h = Math.max(x.high, own ?? 0, declared(c, 'min-height', null) ?? 0);
      const v = c.s['vertical-align']; x.stand = !/^(top|middle|bottom)$/.test(v ?? '') ? baseOf(c) ?? x.high - c.bd[2] - c.pd[2] : null;
      const row = rows[x.r]; if (x.stand != null) row.up = Math.max(row.up, x.stand);
      if (x.rs === 1) { if (own != null) row.own = true; if (p && high != null) row.pct = Math.max(row.pct ?? 0, p[1] / 100); }
    }
    for (const x of g.cells) if (x.rs === 1) rows[x.r].h = Math.max(rows[x.r].h, x.stand != null ? rows[x.r].up - x.stand + x.h : x.h);
    for (const x of g.cells.filter(x => x.rs > 1).sort((a, b) => a.rs - b.rs)) {
      const l = rows.slice(x.r, x.r + x.rs), rest = (x.stand != null ? rows[x.r].up - x.stand : 0) + x.h - sum(l.map(r => r.h)) - g.sy * (x.rs - 1); if (rest > 0) grow(l, rest);
    }
    const total = sum(rows.map(r => r.h)) + (rows.length ? g.sy * (rows.length + 1) : 0);
    if (high != null && high > total && rows.length) {
      let rest = high - total; const room = high - 2 * g.sy;
      for (const r of rows) if (r.pct != null) { const more = Math.min(rest, Math.max(0, r.pct * room - r.h)); r.h += more; rest -= more; }
      if (rest > 0) grow(rows, rest);
    }
    return rows;
  }
  // More height for rows: those without a height of their own first, by how high they are.
  function grow(l, rest) {
    const free = l.filter(r => !r.own && r.pct == null && r.h > 0), on = free.length ? free : l.filter(r => !r.own && r.pct == null).length ? l.filter(r => !r.own && r.pct == null) : l, all = sum(on.map(r => r.h));
    for (const r of on) r.h += all ? rest * r.h / all : rest / on.length;
  }

  // Lays out a table at its content origin (x, y) with the content width w; high: its content height when it has one. Returns the height, with the captions.
  function layout(b, x, y, w, high, measureOnly) {
    const g = gridOf(b), {cols, fixed} = columnsOf(b), {sx, sy} = g, sizes = share(cols, Math.max(0, w - gaps(g))), left = [], back = b.s.direction === 'rtl'; void fixed;
    let at = sx; for (const v of sizes) { left.push(at); at += v + sx; }
    const spanned = q => sum(sizes.slice(q.c, q.c + q.cs)) + sx * (q.cs - 1), rows = heights(b, g, spanned, high), top = [], from = (k, wide) => back ? w - left[k] - wide : left[k]; // from right to left
    const wide = w + hpb(b), caption = (k, t) => { edges(k, wide); if (measureOnly) { const cw = declared(k, 'width', wide) ?? wide - k.m[1] - k.m[3]; return k.m[0] + (declared(k, 'height', null) ?? contentHeight(k, cw)) + k.m[2]; } layoutBlock(k, x - b.bd[3] - b.pd[3], t, wide); return k.m[0] + k.h + k.m[2]; };
    const low = k => k.s['caption-side'] === 'bottom', start = y - b.bd[0] - b.pd[0]; let above = 0; for (const k of g.captions) if (!low(k)) above += caption(k, start + above);
    at = sy; for (const r of rows) { top.push(at); at += r.h + sy; }
    const tall = Math.max(rows.length ? at : 0, high ?? 0), y0 = y + above; b.above = above; b.tall = tall + vpb(b);
    const first = rows[0]; b.first = first?.cells.length ? above + top[0] + (first.up || Math.max(...first.cells.map(q => { const t = baseOf(q.b); return t == null ? 0 : t + drop(q, first); }))) : null; b.last = b.first;
    if (!measureOnly) {
      for (const c of b.children) if (!inFlow(c)) { c.staticPos = [x, y0]; later(c); }
      const inner = [x + sx, w - 2 * sx];
      g.rows.forEach((r, k) => { set(r.b, inner[0], y0 + top[k], inner[1], rows[k].h); for (const c of r.b.children) if (!inFlow(c)) { c.staticPos = [inner[0], y0 + top[k]]; later(c); } });
      for (const q of g.groups) if (q.box) { const k = g.rows.findIndex(r => r.group === q.box), n = q.rows.length; if (n) set(q.box, inner[0], y0 + top[k], inner[1], top[k + n - 1] + rows[k + n - 1].h - top[k]); else set(q.box, inner[0], y0, inner[1], 0); }
      g.cols.forEach((c, k) => { if (k < sizes.length) { c.x = x + from(k, sizes[k]); c.w = sizes[k]; } });
      for (const c of new Set(g.cols.flatMap(c => [c.b, c.group].filter(Boolean)))) { const l = g.cols.filter(k => (k.b === c || k.group === c) && k.w != null); if (l.length) set(c, Math.min(l[0].x, l.at(-1).x), y0 + sy, Math.max(l[0].x + l[0].w, l.at(-1).x + l.at(-1).w) - Math.min(l[0].x, l.at(-1).x), Math.max(0, tall - 2 * sy)); }
      for (const q of g.cells) {
        const h = sum(rows.slice(q.r, q.r + q.rs).map(r => r.h)) + sy * (q.rs - 1); q.b.drop = drop(q, rows[q.r], h);
        q.b.under = [g.cols[q.c]?.group, g.cols[q.c]?.b, g.rows[q.r].group, g.rows[q.r].b].filter(Boolean);
        layoutBlock(q.b, x + from(q.c, q.w), y0 + top[q.r], q.w, q.w, h);
      }
      if (g.collapse) b.lines = lines(g, x, y0, [...left, w], [...top, tall]);
    }
    let below = 0; for (const k of g.captions) if (low(k)) below += caption(k, start + above + b.tall + below);
    return above + tall + below;
  }
  const set = (b, x, y, w, h) => { edges(b, 0); b.x = x; b.y = y; b.w = w; b.h = h; place(b); };
  // How far down in its cell the content goes.
  function drop(q, row, h = q.rs === 1 ? row.h : q.h) { const free = h - q.high, v = q.b.s['vertical-align']; return q.stand != null ? Math.max(0, row.up - q.stand) : v === 'middle' ? Math.max(0, free / 2) : v === 'bottom' ? Math.max(0, free) : 0; }
  // The collapsed borders as [x, y, w, h, colour, style], the wider ones last.
  function lines(g, x, y, left, top) {
    const out = [], {H, V} = g, half = v => (v?.w ?? 0) / 2;
    H.forEach((l, r) => l.forEach((v, c) => { if (!v) return; const a = Math.max(half(V[r - 1]?.[c]), half(V[r]?.[c])), z = Math.max(half(V[r - 1]?.[c + 1]), half(V[r]?.[c + 1])); out.push([x + left[c] - a, y + top[r] - v.w / 2, left[c + 1] - left[c] + a + z, v.w, v]); }));
    V.forEach((l, r) => l.forEach((v, c) => { if (!v) return; const a = Math.max(half(H[r][c - 1]), half(H[r][c])), z = Math.max(half(H[r + 1][c - 1]), half(H[r + 1][c])), i = v.w > 2 * a ? a : -a, j = v.w > 2 * z ? z : -z; out.push([x + left[c] - v.w / 2, y + top[r] - i, v.w, top[r + 1] - top[r] + i + j, v]); }));
    return out.sort((a, b) => a[4].w - b[4].w);
  }
  return {complete, gridOf, widthOf, layout};
}
