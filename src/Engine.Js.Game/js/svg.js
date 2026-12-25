// Engine.Js.Game: <svg> in the page's visible HTML. ui.js gives the computed styles and the size; this makes a list of shapes
// (path, rect, circle, ellipse, line, polyline, polygon, text; g, use, symbol and nested svg; linear and radial gradients; clip-path and mask) and draws
// it with the Canvas 2D rasterizer (canvas2d.js) at the size it is shown. ui.js keeps the picture until the list changes.
// Text is the outlines of its glyphs. Everything else (filter, marker, pattern, image, <animate>) is named once in the page notes.
import {Context2D, cubic} from './canvas2d.js';

export const mul = (m, n) => [m[0] * n[0] + m[2] * n[1], m[1] * n[0] + m[3] * n[1], m[0] * n[2] + m[2] * n[3], m[1] * n[2] + m[3] * n[3], m[0] * n[4] + m[2] * n[5] + m[4], m[1] * n[4] + m[3] * n[5] + m[5]];
const inverse = m => { const d = m[0] * m[3] - m[1] * m[2]; return d ? [m[3] / d, -m[1] / d, -m[2] / d, m[0] / d, (m[2] * m[5] - m[3] * m[4]) / d, (m[1] * m[4] - m[0] * m[5]) / d] : null; };
const numbers = v => (String(v ?? '').match(/[-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?/gi) || []).map(Number);

// ---------- geometry: absolute commands [M x y] [L x y] [C x1 y1 x2 y2 x y] [Z] ----------
const paths = new Map();
export function pathOf(d) {
  let r = paths.get(d); if (r) return r;
  if (paths.size > 2000) paths.clear();
  paths.set(d, r = parsePath(d)); return r;
}
const COUNT = {M: 2, L: 2, H: 1, V: 1, C: 6, S: 4, Q: 4, T: 2, A: 7, Z: 0};
// A mistake ends the path where it is, as in a browser.
function parsePath(d) {
  const out = []; let i = 0, x = 0, y = 0, sx = 0, sy = 0, px = 0, py = 0, last = '', cmd = '', open = false;
  const skip = () => { while (i < d.length && /[\s,]/.test(d[i])) i++; }, num = /[-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?/iy;
  const read = flag => { skip(); if (flag) { const c = d[i]; if (c !== '0' && c !== '1') return NaN; i++; return +c; } num.lastIndex = i; const m = num.exec(d); if (!m) return NaN; i = num.lastIndex; return +m[0]; };
  for (;;) {
    skip(); if (i >= d.length) break;
    if (/[a-z]/i.test(d[i])) cmd = d[i++]; else if (!cmd || /z/i.test(cmd)) break; else if (cmd === 'M') cmd = 'L'; else if (cmd === 'm') cmd = 'l';
    const up = cmd.toUpperCase(), n = COUNT[up]; if (n === undefined || !out.length && up !== 'M') break;
    const a = []; for (let k = 0; k < n; k++) a.push(read(up === 'A' && (k === 3 || k === 4))); if (a.some(Number.isNaN)) break;
    const rel = cmd !== up, ox = rel ? x : 0, oy = rel ? y : 0;
    if (up !== 'M' && up !== 'Z' && !open) { out.push(['M', x, y]); sx = x; sy = y; open = true; } // goes on after a Z
    const curve = (a1, b1, a2, b2, u, v) => { out.push(['C', a1, b1, a2, b2, u, v]); x = u; y = v; };
    switch (up) {
      case 'M': x = sx = ox + a[0]; y = sy = oy + a[1]; out.push(['M', x, y]); open = true; break;
      case 'L': x = ox + a[0]; y = oy + a[1]; out.push(['L', x, y]); break;
      case 'H': x = ox + a[0]; out.push(['L', x, y]); break;
      case 'V': y = oy + a[0]; out.push(['L', x, y]); break;
      case 'C': px = ox + a[2]; py = oy + a[3]; curve(ox + a[0], oy + a[1], px, py, ox + a[4], oy + a[5]); break;
      case 'S': { const u = /[CS]/.test(last) ? 2 * x - px : x, v = /[CS]/.test(last) ? 2 * y - py : y; px = ox + a[0]; py = oy + a[1]; curve(u, v, px, py, ox + a[2], oy + a[3]); break; }
      case 'Q': case 'T': {
        if (up === 'Q') { px = ox + a[0]; py = oy + a[1]; } else if (/[QT]/.test(last)) { px = 2 * x - px; py = 2 * y - py; } else { px = x; py = y; }
        const u = ox + a[n - 2], v = oy + a[n - 1]; curve(x + (px - x) * 2 / 3, y + (py - y) * 2 / 3, u + (px - u) * 2 / 3, v + (py - v) * 2 / 3, u, v); break;
      }
      case 'A': { const u = ox + a[5], v = oy + a[6]; arc(out, x, y, Math.abs(a[0]), Math.abs(a[1]), a[2] * Math.PI / 180, a[3], a[4], u, v); x = u; y = v; break; }
      case 'Z': if (open) out.push(['Z']); x = sx; y = sy; open = false; break;
    }
    last = up;
  }
  return out;
}
// An SVG arc as cubic curves (SVG 2, B.2.4).
function arc(out, x0, y0, rx, ry, turn, large, sweep, x, y) {
  if (x0 === x && y0 === y) return; if (!rx || !ry) { out.push(['L', x, y]); return; }
  const c = Math.cos(turn), s = Math.sin(turn), dx = (x0 - x) / 2, dy = (y0 - y) / 2, u = c * dx + s * dy, v = c * dy - s * dx;
  const grow = Math.sqrt((u / rx) ** 2 + (v / ry) ** 2); if (grow > 1) { rx *= grow; ry *= grow; }
  const q = (rx * v) ** 2 + (ry * u) ** 2, k = (large === sweep ? -1 : 1) * Math.sqrt(Math.max(0, ((rx * ry) ** 2 - q) / q)), a = k * rx * v / ry, b = -k * ry * u / rx;
  const cx = c * a - s * b + (x0 + x) / 2, cy = s * a + c * b + (y0 + y) / 2, from = Math.atan2((v - b) / ry, (u - a) / rx); let by = Math.atan2((-v - b) / ry, (-u - a) / rx) - from;
  if (sweep && by < 0) by += 2 * Math.PI; else if (!sweep && by > 0) by -= 2 * Math.PI;
  const n = Math.max(1, Math.ceil(Math.abs(by) / (Math.PI / 2) - 1e-9)), step = by / n, t = 4 / 3 * Math.tan(step / 4), at = (p, q) => [cx + rx * p * c - ry * q * s, cy + rx * p * s + ry * q * c];
  for (let j = 0; j < n; j++) {
    const f = from + j * step, g = f + step, cf = Math.cos(f), sf = Math.sin(f), cg = Math.cos(g), sg = Math.sin(g);
    out.push(['C', ...at(cf - t * sf, sf + t * cf), ...at(cg + t * sg, sg - t * cg), ...j === n - 1 ? [x, y] : at(cg, sg)]);
  }
}
const ROUND = 4 / 3 * Math.tan(Math.PI / 8);
function commands(g) {
  const [kind, ...a] = g;
  if (kind === 'glyphs') return g.cmds;
  if (kind === 'd') return pathOf(a[0]);
  if (kind === 'poly') { const p = numbers(a[0]), out = []; for (let k = 0; k + 1 < p.length; k += 2) out.push([k ? 'L' : 'M', p[k], p[k + 1]]); if (a[1] && out.length) out.push(['Z']); return out; }
  if (kind === 'line') return [['M', a[0], a[1]], ['L', a[2], a[3]]];
  if (kind === 'oval') {
    const [x, y, rx, ry] = a, u = rx * ROUND, v = ry * ROUND;
    return [['M', x + rx, y], ['C', x + rx, y + v, x + u, y + ry, x, y + ry], ['C', x - u, y + ry, x - rx, y + v, x - rx, y], ['C', x - rx, y - v, x - u, y - ry, x, y - ry], ['C', x + u, y - ry, x + rx, y - v, x + rx, y], ['Z']];
  }
  const [x, y, w, h, rx, ry] = a, r = x + w, b = y + h, u = rx * (1 - ROUND), v = ry * (1 - ROUND);
  if (!rx || !ry) return [['M', x, y], ['L', r, y], ['L', r, b], ['L', x, b], ['Z']];
  return [['M', x + rx, y], ['L', r - rx, y], ['C', r - u, y, r, y + v, r, y + ry], ['L', r, b - ry], ['C', r, b - v, r - u, b, r - rx, b], ['L', x + rx, b], ['C', x + u, b, x, b - v, x, b - ry], ['L', x, y + ry], ['C', x, y + v, x + u, y, x + rx, y], ['Z']];
}
// Subpaths of points, in the space of m.
function flatten(cmds, m) {
  const out = [], X = (x, y) => m[0] * x + m[2] * y + m[4], Y = (x, y) => m[1] * x + m[3] * y + m[5]; let p = null;
  for (const c of cmds) {
    if (c[0] === 'M') out.push(p = {pts: [X(c[1], c[2]), Y(c[1], c[2])], closed: false});
    else if (c[0] === 'L') p.pts.push(X(c[1], c[2]), Y(c[1], c[2]));
    else if (c[0] === 'C') cubic(p.pts, X(c[1], c[2]), Y(c[1], c[2]), X(c[3], c[4]), Y(c[3], c[4]), X(c[5], c[6]), Y(c[5], c[6]));
    else p.closed = true;
  }
  return out;
}
// [x, y, width, height] of the shape itself, without its stroke.
export function boxOf(cmds) {
  let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity, x = 0, y = 0;
  const add = (u, v) => { l = Math.min(l, u); r = Math.max(r, u); t = Math.min(t, v); b = Math.max(b, v); };
  for (const c of cmds) {
    if (c[0] === 'Z') continue;
    if (c[0] === 'C') {
      const at = (p0, p1, p2, p3, k) => { const q = 1 - k; return q * q * q * p0 + 3 * q * q * k * p1 + 3 * q * k * k * p2 + k * k * k * p3; };
      for (const [p0, p1, p2, p3] of [[x, c[1], c[3], c[5]], [y, c[2], c[4], c[6]]]) {
        const A = p3 - 3 * p2 + 3 * p1 - p0, B = 2 * (p2 - 2 * p1 + p0), C = p1 - p0, D = Math.sqrt(B * B - 4 * A * C);
        for (const k of Math.abs(A) < 1e-12 ? [-C / B] : [(-B + D) / (2 * A), (-B - D) / (2 * A)]) if (k > 0 && k < 1) add(at(x, c[1], c[3], c[5], k), at(y, c[2], c[4], c[6], k));
      }
    }
    x = c[c.length - 2]; y = c[c.length - 1]; add(x, y);
  }
  return l > r ? [0, 0, 0, 0] : [l, t, r - l, b - t];
}
const boxOfShape = geo => geo[0] === 'glyphs' ? geo[2] : boxOf(commands(geo)); // of a text: all of its characters' cells
const walked = s => { const p = s.pts, q = s.closed ? [...p, p[0], p[1]] : p, at = [0]; for (let k = 2; k < q.length; k += 2) at.push(at.at(-1) + Math.hypot(q[k] - q[k - 2], q[k + 1] - q[k - 1])); return {q, at, length: at.at(-1)}; };
// Lengths are measured on a large copy, as finely as they are drawn.
function measured(cmds) { const [, , w, h] = boxOf(cmds), k = 1000 / Math.max(w, h, 1e-6); return {k, parts: flatten(cmds, [k, 0, 0, k, 0, 0]).map(walked)}; }
export function lengthOf(cmds) { const {k, parts} = measured(cmds); return parts.reduce((a, p) => a + p.length, 0) / k; }
export function pointAt(cmds, distance) {
  const {k, parts} = measured(cmds); let d = Math.max(0, distance * k);
  for (const [n, p] of parts.entries()) {
    if (d > p.length && n < parts.length - 1) { d -= p.length; continue; }
    let j = 1; while (j < p.at.length - 1 && p.at[j] < d) j++; if (p.at.length < 2) return [p.q[0] / k, p.q[1] / k];
    const t = Math.min(1, (d - p.at[j - 1]) / (p.at[j] - p.at[j - 1] || 1)); return [(p.q[2 * j - 2] + (p.q[2 * j] - p.q[2 * j - 2]) * t) / k, (p.q[2 * j - 1] + (p.q[2 * j + 1] - p.q[2 * j - 1]) * t) / k];
  }
  return [0, 0];
}
// The dashes of each subpath; on a closed one the last goes on into the first.
function dashes(subs, pattern, offset) {
  const total = pattern.reduce((a, b) => a + b, 0), out = []; if (!(total > 0)) return subs;
  for (const s of subs) {
    const {q, at, length} = walked(s); if (length / total * pattern.length > 100000) { out.push(s); continue; }
    let k = 0, left = ((offset % total) + total) % total; while (left > pattern[k] || left === pattern[k] && left > 0) { left -= pattern[k]; k = (k + 1) % pattern.length; }
    let pos = 0, j = 1, on = k % 2 === 0; const starts = on, mine = [], point = d => { while (j < at.length - 1 && at[j] < d) j++; const t = (d - at[j - 1]) / (at[j] - at[j - 1] || 1); return [q[2 * j - 2] + (q[2 * j] - q[2 * j - 2]) * t, q[2 * j - 1] + (q[2 * j + 1] - q[2 * j - 1]) * t]; };
    let cur = on ? [q[0], q[1]] : null, need = pattern[k] - left;
    while (pos + need < length) {
      const end = pos + need; if (on) { while (j < at.length - 1 && at[j] < end) { if (at[j] > pos) cur.push(q[2 * j], q[2 * j + 1]); j++; } cur.push(...point(end)); mine.push({pts: cur, closed: false}); cur = null; } else cur = point(end);
      pos = end; on = !on; k = (k + 1) % pattern.length; need = pattern[k];
    }
    if (on) { for (; j < at.length; j++) if (at[j] > pos) cur.push(q[2 * j], q[2 * j + 1]); if (s.closed && starts && mine.length) mine[0].pts = [...cur, ...mine[0].pts.slice(2)]; else mine.push({pts: cur, closed: s.closed && !mine.length}); }
    out.push(...mine);
  }
  return out;
}

// ---------- attributes ----------
export const link = el => /^\s*#(.+?)\s*$/.exec(el.getAttribute('href') ?? el.getAttribute('xlink:href') ?? '')?.[1];
export function viewBox(el) { const v = numbers(el.getAttribute('viewBox')); return v.length === 4 && v[2] > 0 && v[3] > 0 ? v : null; }
// viewBox and preserveAspectRatio: the space in a box of w x h.
function fit(el, w, h) {
  const v = viewBox(el); if (!v) return {m: [1, 0, 0, 1, 0, 0], vp: {w, h}};
  const [, align = 'xMidYMid', how] = /^\s*(?:defer\s+)?(none|x(?:Min|Mid|Max)Y(?:Min|Mid|Max))(?:\s+(meet|slice))?\s*$/.exec(el.getAttribute('preserveAspectRatio') ?? '') ?? [];
  let a = w / v[2], b = h / v[3]; if (align !== 'none') a = b = how === 'slice' ? Math.max(a, b) : Math.min(a, b);
  const at = (n, room) => align === 'none' ? 0 : {Min: 0, Mid: .5, Max: 1}[align.slice(n, n + 3)] * room;
  return {m: [a, 0, 0, b, at(1, w - v[2] * a) - v[0] * a, at(5, h - v[3] * b) - v[1] * b], vp: {w: v[2], h: v[3]}};
}
// The transform attribute as a CSS transform.
export function transformText(v) {
  const out = [];
  for (const [, f, inside] of v.matchAll(/([a-z]+)\s*\(([^)]*)\)/gi)) {
    const a = numbers(inside), [x = 0, y] = a;
    if (f === 'translate') out.push(`translate(${x}px, ${y ?? 0}px)`); else if (f === 'scale') out.push(`scale(${x}, ${y ?? x})`);
    else if (f === 'rotate') out.push(a.length > 2 ? `translate(${y}px, ${a[2]}px) rotate(${x}deg) translate(${-y}px, ${-a[2]}px)` : `rotate(${x}deg)`);
    else if (f === 'skewX' || f === 'skewY') out.push(`${f}(${x}deg)`); else if (f === 'matrix' && a.length === 6) out.push(`matrix(${a.join(', ')})`);
  }
  return out.join(' ') || 'none';
}
const LENGTHS = new Set(['width', 'height', 'x', 'y', 'cx', 'cy', 'r', 'rx', 'ry']);
const ASIDE = new Set(['defs', 'symbol', 'lineargradient', 'radialgradient', 'clippath', 'mask', 'marker', 'pattern', 'filter', 'title', 'desc', 'metadata', 'style', 'script', 'stop', 'view']);
const PRESENTED = new Set(['fill', 'fill-opacity', 'fill-rule', 'stroke', 'stroke-opacity', 'stroke-width', 'stroke-linecap', 'stroke-linejoin', 'stroke-miterlimit', 'stroke-dasharray', 'stroke-dashoffset',
  'stop-color', 'stop-opacity', 'opacity', 'color', 'display', 'visibility', 'pointer-events', 'overflow', 'vector-effect', 'transform', 'transform-origin', 'font-size', 'font-weight', 'font-family', 'font-style',
  'text-anchor', 'dominant-baseline', 'baseline-shift', 'letter-spacing', 'word-spacing', 'text-decoration', 'writing-mode', 'clip-rule', 'mask-type', 'clip-path', 'mask', 'filter', 'marker-start', 'marker-mid', 'marker-end', 'mix-blend-mode', 'paint-order', ...LENGTHS]);
const SIZED = new Set(['svg', 'rect', 'use', 'image', 'symbol', 'foreignobject']), PLACED = new Set(['circle', 'ellipse', 'rect', 'use', 'svg', 'image', 'foreignobject']);
// The attributes that are CSS declarations, weaker than any rule of the page.
export function presented(el) {
  const out = [], tag = el.localName;
  for (const [name, v0] of el._attrs) {
    if (!PRESENTED.has(name)) continue; const v = v0.trim(); if (!v) continue;
    if (LENGTHS.has(name)) { if (!(name === 'width' || name === 'height' ? SIZED : PLACED).has(tag) || tag === 'svg' && !el.ownerSVGElement && (name === 'x' || name === 'y') || ASIDE.has(tag)) continue; if (/^-?[\d.]+(px|%|em|rem|pt)?$/.test(v)) out.push({prop: name, value: /^-?[\d.]+$/.test(v) ? v + 'px' : v}); continue; }
    if (v === 'none' && /^(clip-path|mask|filter|marker)/.test(name)) continue;
    out.push({prop: name, value: name === 'transform' ? transformText(v) : v});
  }
  return out;
}

// ---------- the list of shapes ----------
// env: styles (element -> style), restyle(el, parent style), color(v, current), len(v, base, font size), local(style, box) -> matrix or null, byId, note.
export function shapesOf(svg, style, w, h, env) {
  const owners = [], {m, vp} = fit(svg, w, h), items = [], {visit} = scene(env, owners);
  for (const c of svg.children) visit(c, env.styles.get(c), m, vp, items, false, null, 0);
  return {items, owners};
}
// What the <clipPath> id leaves of the box w x h of an element of the page: lists of shapes that all have to cover a point; null: there is none.
export function clipShapes(id, w, h, env) { return scene(env, []).cutBy(id, [1, 0, 0, 1, 0, 0], {w, h}, [0, 0, w, h], 0); }
const cuts = new WeakMap(); // shape -> the lists of shapes that cut it
function scene(env, owners) {
  let plain = 0; // in a <clipPath>: every shape is solid
  const number = (v, d) => { const n = parseFloat(v); return Number.isFinite(n) ? /%\s*$/.test(v) ? n / 100 : n : d; }, unit = (v, d) => Math.max(0, Math.min(1, number(v, d)));
  function gradient(id, vp) {
    let el = env.byId(id); const chain = []; while (el && /^(linear|radial)gradient$/.test(el.localName) && !chain.includes(el)) { chain.push(el); const next = link(el); el = next && env.byId(next); }
    if (!chain.length) return undefined; if (!env.styles.get(chain[0]) || env.styles.get(chain[0]).gone) return null; // in an svg with display: none it paints nothing
    const kind = chain[0].localName, own = n => chain.find(e => (e.localName === kind || !/^(c|r|f|x|y)/.test(n)) && e.hasAttribute(n))?.getAttribute(n), box = own('gradientUnits') !== 'userSpaceOnUse';
    const at = (n, base, d) => { const v = own(n) ?? d, k = parseFloat(v) || 0; return /%\s*$/.test(v) ? k / 100 * (box ? 1 : base) : k; }, diagonal = Math.sqrt((vp.w ** 2 + vp.h ** 2) / 2);
    const from = chain.find(e => e.children.some(c => c.localName === 'stop')), st = []; let least = 0;
    for (const e of from?.children ?? []) if (e.localName === 'stop') {
      const s = env.styles.get(e) ?? {}, c = env.color(s['stop-color'] ?? 'black', s.color) ?? [0, 0, 0, 1]; least = Math.max(least, unit(e.getAttribute('offset'), 0));
      st.push([least, c[0], c[1], c[2], (c[3] ?? 1) * unit(s['stop-opacity'], 1)]);
    }
    if (!st.length) return null; if (st.length === 1) return st[0].slice(1);
    const g = {box, t: env.local({transform: transformText(own('gradientTransform') ?? '')}, [0, 0, 0, 0]), spread: own('spreadMethod') ?? 'pad', st};
    if (kind === 'lineargradient') g.line = [at('x1', vp.w, '0%'), at('y1', vp.h, '0%'), at('x2', vp.w, '100%'), at('y2', vp.h, '0%')];
    else { const cx = at('cx', vp.w, '50%'), cy = at('cy', vp.h, '50%'); g.round = [own('fx') == null ? cx : at('fx', vp.w), own('fy') == null ? cy : at('fy', vp.h), at('fr', diagonal, '0%'), cx, cy, at('r', diagonal, '50%')]; }
    return g;
  }
  function paint(v, s, vp) {
    v = (v ?? '').trim(); if (!v || v === 'none') return null;
    const u = /^url\(\s*["']?#([^"')]+)["']?\s*\)\s*(.*)$/i.exec(v);
    if (u) { const g = gradient(u[1], vp); if (g !== undefined) return g; if (env.byId(u[1])) env.note('JS_UI_CSS_UNSUPPORTED', '<' + env.byId(u[1]).localName + '> as a paint in <svg>'); return paint(u[2], s, vp); }
    const c = env.color(v, s.color); return c && [c[0], c[1], c[2], c[3] ?? 1];
  }
  function shape(el, s, vp) {
    const fs = s['font-size'], L = (v, base) => env.len(v, base, fs) ?? 0, A = (n, base) => { const v = el.getAttribute(n); return v == null ? 0 : L(v, base); }, diagonal = Math.sqrt((vp.w ** 2 + vp.h ** 2) / 2);
    switch (el.localName) {
      case 'path': { const d = el.getAttribute('d'); return d ? ['d', d] : null; }
      case 'polyline': case 'polygon': return ['poly', el.getAttribute('points') ?? '', el.localName === 'polygon' ? 1 : 0];
      case 'line': return ['line', A('x1', vp.w), A('y1', vp.h), A('x2', vp.w), A('y2', vp.h)];
      case 'circle': { const r = L(s.r, diagonal); return r > 0 ? ['oval', L(s.cx, vp.w), L(s.cy, vp.h), r, r] : null; }
      case 'ellipse': { const a = env.len(s.rx, vp.w, fs), b = env.len(s.ry, vp.h, fs), rx = a ?? b ?? 0, ry = b ?? a ?? 0; return rx > 0 && ry > 0 ? ['oval', L(s.cx, vp.w), L(s.cy, vp.h), rx, ry] : null; }
      case 'rect': {
        const w = L(s.width, vp.w), h = L(s.height, vp.h), a = env.len(s.rx, vp.w, fs), b = env.len(s.ry, vp.h, fs); if (!(w > 0 && h > 0)) return null;
        return ['rect', L(s.x, vp.w), L(s.y, vp.h), w, h, Math.min(Math.max(0, a ?? b ?? 0), w / 2), Math.min(Math.max(0, b ?? a ?? 0), h / 2)];
      }
    }
  }
  function visit(el, s, m, vp, out, inUse, owner, depth) {
    if (!s || s.display === 'none' || ASIDE.has(el.localName)) return;
    const geo = shape(el, s, vp), box = s['transform-box'] === 'fill-box' && geo ? boxOf(commands(geo)) : [0, 0, vp.w, vp.h], t = env.local(s, box); if (t) m = mul(m, t);
    if (s.filter && s.filter !== 'none') env.note('JS_UI_CSS_UNSUPPORTED', 'filter of a shape in <svg> (not applied; the filter of the <svg> is)');
    const clip = s['clip-path'] && s['clip-path'] !== 'none', mask = !plain && s['mask-image'] && s['mask-image'] !== 'none'; if (!clip && !mask) return content(el, s, geo, m, vp, out, inUse, owner, depth);
    const held = [], first = owners.length; content(el, s, geo, m, vp, held, inUse, owner, depth); if (!held.length) return;
    const room = extent(held, m), cut = clip && cutOf(s, m, vp, room, depth), veil = mask && veilOf(s, m, vp, room, depth); if (!cut && !veil) { out.push(...held); return; }
    if (cut) for (const [, one] of owners.slice(first)) cuts.set(one, [...cuts.get(one) ?? [], ...cut]);
    out.push({o: 1, items: held, ...cut && {cut}, ...veil && {veil}});
  }
  // One shape with the paints of its style.
  function put(el, geo, s, m, vp, into, owner) {
    if (plain) { const one = {geo, m, fill: [0, 0, 0, 1], fo: 1}; if (s['clip-rule'] === 'evenodd') one.odd = 1; into.push(one); return; }
    const fs = s['font-size'], fill = el.localName === 'line' ? null : paint(s.fill ?? 'black', s, vp), diagonal = Math.sqrt((vp.w ** 2 + vp.h ** 2) / 2), width = s['stroke-width'] == null ? 1 : env.len(s['stroke-width'], diagonal, fs) ?? 1, stroke = width > 0 ? paint(s.stroke, s, vp) : null;
    if (!fill && !stroke) return;
    const one = {geo, m}; if (fill) { one.fill = fill; one.fo = unit(s['fill-opacity'], 1); if (s['fill-rule'] === 'evenodd' && geo[0] !== 'glyphs') one.odd = 1; }
    if (stroke) {
      Object.assign(one, {stroke, so: unit(s['stroke-opacity'], 1), w: width, cap: s['stroke-linecap'] ?? 'butt', join: s['stroke-linejoin'] ?? 'miter', miter: number(s['stroke-miterlimit'], 4)}); if (s['vector-effect'] === 'non-scaling-stroke') one.fixed = 1;
      const order = (s['paint-order'] ?? '').split(/\s+/), at = order.indexOf('stroke'); if (at >= 0 && (order.indexOf('fill') < 0 || order.indexOf('fill') > at)) one.under = 1;
      const dash = s['stroke-dasharray']; if (dash && dash !== 'none') { const a = dash.split(/[\s,]+/).filter(Boolean).map(v => env.len(v, diagonal, fs) ?? -1); if (a.every(v => v >= 0)) { one.dash = a.length % 2 ? [...a, ...a] : a; one.off = L0(s['stroke-dashoffset'], diagonal, fs); one.whole = number(el.getAttribute('pathLength'), 0); } }
    }
    if (s['pointer-events'] !== 'none') owners.push([owner ?? el, one]);
    into.push(one);
  }
  function content(el, s, geo, m, vp, out, inUse, owner, depth) {
    const tag = el.localName, fs = s['font-size'];
    const o = plain ? 1 : Math.max(0, Math.min(1, number(s.opacity, 1))); let into = out; if (o < 1) out.push({o, items: into = []});
    const inside = (e, st, m, vp) => { for (const c of e.children) visit(c, inUse ? env.restyle(c, st) : env.styles.get(c), m, vp, into, inUse, owner ?? null, depth); };
    if (geo) { if (s.visibility !== 'hidden' && s.visibility !== 'collapse') put(el, geo, s, m, vp, into, owner); return; }
    if (tag === 'text') text(el, s, m, vp, into, inUse, owner);
    else if (tag === 'g' || tag === 'a') inside(el, s, m, vp);
    else if (tag === 'switch') { const c = el.children[0]; if (c) visit(c, inUse ? env.restyle(c, s) : env.styles.get(c), m, vp, into, inUse, owner, depth); }
    else if (tag === 'svg') { const w = env.len(s.width ?? '100%', vp.w, fs) ?? vp.w, h = env.len(s.height ?? '100%', vp.h, fs) ?? vp.h, f = fit(el, w, h); if (w > 0 && h > 0) inside(el, s, mul(mul(m, [1, 0, 0, 1, L0(s.x, vp.w, fs), L0(s.y, vp.h, fs)]), f.m), f.vp); }
    else if (tag === 'use') {
      const id = link(el), to = id && env.byId(id); if (!to?._svg || depth > 7 || to.contains(el)) return;
      const at = mul(m, [1, 0, 0, 1, L0(s.x, vp.w, fs), L0(s.y, vp.h, fs)]), st = env.restyle(to, s);
      if (to.localName === 'symbol' || to.localName === 'svg') {
        const own = n => s[n] ?? (to.localName === 'svg' ? st[n] : null) ?? '100%', w = env.len(own('width'), vp.w, fs) ?? vp.w, h = env.len(own('height'), vp.h, fs) ?? vp.h, f = fit(to, w, h);
        for (const c of to.children) visit(c, env.restyle(c, st), mul(at, f.m), f.vp, into, true, owner ?? el, depth + 1);
      } else visit(to, st, at, vp, into, true, owner ?? el, depth + 1);
    } else if (!['path', 'polyline', 'polygon', 'circle', 'ellipse', 'rect'].includes(tag)) env.note('JS_UI_ELEMENT_UNSUPPORTED', '<' + el.tagName + '> in <svg> (not drawn)');
  }
  const L0 = (v, base, fs) => env.len(v, base, fs) ?? 0;
  // [x, y, w, h] around the shapes, in the space whose matrix is m.
  function extent(list, m) {
    const q = inverse(m); let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity; if (!q) return [0, 0, 0, 0];
    const add = i => { if (i.items) return i.items.forEach(add); const [x, y, w, h] = boxOfShape(i.geo), n = mul(q, i.m); for (const [u, v] of [[x, y], [x + w, y], [x, y + h], [x + w, y + h]]) { const X = n[0] * u + n[2] * v + n[4], Y = n[1] * u + n[3] * v + n[5]; l = Math.min(l, X); r = Math.max(r, X); t = Math.min(t, Y); b = Math.max(b, Y); } };
    list.forEach(add); return l > r ? [0, 0, 0, 0] : [l, t, r - l, b - t];
  }
  function cutBy(id, m, vp, box, depth) {
    const el = env.byId(id), s = el && env.styles.get(el); if (el?.localName !== 'clippath' || !s || s.gone || depth > 7) return null;
    const list = []; if (el.getAttribute('clipPathUnits') === 'objectBoundingBox') { m = mul(m, [box[2], 0, 0, box[3], box[0], box[1]]); vp = {w: 1, h: 1}; }
    const t = env.local(s, [0, 0, vp.w, vp.h]); if (t) m = mul(m, t);
    plain++; for (const c of el.children) if (c.localName !== 'g') visit(c, env.styles.get(c), m, vp, list, true, null, depth + 1); plain--;
    return [list, ...cutOf(s, m, vp, box, depth + 1) ?? []];
  }
  function cutOf(s, m, vp, box, depth) {
    const c = env.clip.parse(s['clip-path']); if (!c) return null; if (c.url) return cutBy(c.url, m, vp, box, depth);
    const p = env.clip.place(c.shape, c.box === 'view-box' ? [0, 0, vp.w, vp.h] : box, s['font-size']), one = {m, fill: [0, 0, 0, 1], fo: 1}; if (p.odd) one.odd = 1;
    if (p.geo) { one.geo = p.geo; one.m = mul(m, [1, 0, 0, 1, ...p.at]); } else { const [x, y, w, h] = p.box, q = Array.isArray(p.radius) ? p.radius : [0, 1].map(k => Math.min((k ? h : w) / 2, env.len(p.radius.split(/[\s/]+/)[0], k ? h : w, s['font-size']) ?? 0)); one.geo = ['rect', x, y, w, h, ...q]; }
    return [[one]];
  }
  // mask: {items, light, region}: what shows through, by its light or its alpha.
  function veilOf(s, m, vp, box, depth) {
    const v = s['mask-image']; if (!v || v === 'none') return null; const id = /^url\(\s*["']?#([^"')]+)["']?\s*\)$/i.exec(v.trim())?.[1], el = id && env.byId(id), st = el && env.styles.get(el);
    if (el?.localName !== 'mask' || !st || st.gone || depth > 7) { if (!id) env.note('JS_UI_CSS_UNSUPPORTED', 'mask: ' + v.slice(0, 60) + ' of a shape in <svg> (not applied; a <mask> is)'); return null; }
    const part = (n, k, d) => { const own = el.getAttribute(n) ?? d, f = parseFloat(own) || 0; return el.getAttribute('maskUnits') === 'userSpaceOnUse' ? /%\s*$/.test(own) ? f / 100 * (k ? vp.h : vp.w) : f : (k > 1 ? 0 : box[k]) + (/%\s*$/.test(own) ? f / 100 : f) * box[2 + k % 2]; };
    const at = [part('x', 0, '-10%'), part('y', 1, '-10%'), part('width', 2, '120%'), part('height', 3, '120%')], list = [], inner = el.getAttribute('maskContentUnits') === 'objectBoundingBox' ? mul(m, [box[2], 0, 0, box[3], box[0], box[1]]) : m;
    for (const c of el.children) visit(c, env.styles.get(c), inner, inner === m ? vp : {w: 1, h: 1}, list, true, null, depth + 1);
    return {items: list, light: st['mask-type'] !== 'alpha', region: {geo: ['rect', ...at, 0, 0], m, fill: [0, 0, 0, 1], fo: 1}};
  }
  // Text: each run of characters of one style as the outlines of its glyphs, with the matrix of its element.
  function text(el, s, m, vp, out, inUse, owner) {
    for (const r of layText(el, s, vp, env, inUse)) {
      if (r.s.visibility === 'hidden' || r.s.visibility === 'collapse') continue;
      const geo = ['glyphs', r.key, r.box]; Object.defineProperty(geo, 'cmds', {value: r.cmds}); put(r.el, geo, r.s, m, vp, out, owner);
    }
  }
  return {visit, cutBy};
}

// ---------- text ----------
const written = new Map(); // a run of glyphs -> its outlines
// The runs [{el, s, key, cmds, box}] of a <text>, with where = the cells of its characters [{x, y, w, turn}] and its length. env.glyphs(text, style):
// {ascent, descent, x height, chars: [[advance, path]]} in px.
export function layText(root, style, vp, env, inUse) {
  let chars = [], space = true; const spans = [], keep = s => /^(pre|pre-wrap|break-spaces)$/.test(s['white-space'] ?? '');
  const read = (el, s) => {
    const from = chars.length;
    for (const n of el.childNodes) {
      if (n.nodeType === 3 || n.nodeType === 4) { let t = env.cased(String(n.data).replace(/[\t\n\r\f]/g, ' '), s); if (el.getAttribute('xml:space') !== 'preserve' && !keep(s)) t = t.replace(/ +/g, ' '); for (const c of t) { if (c === ' ' && space && !keep(s) && el.getAttribute('xml:space') !== 'preserve') continue; space = c === ' '; chars.push({c, s, el}); } }
      else if (n.nodeType === 1 && /^(tspan|a|textpath)$/.test(n.localName)) { const st = inUse ? env.restyle(n, s) : env.styles.get(n); if (st && st.display !== 'none') read(n, st); }
      else if (n.nodeType === 1 && !ASIDE.has(n.localName)) env.note('JS_UI_ELEMENT_UNSUPPORTED', '<' + n.tagName + '> in <text> (not drawn)');
    }
    spans.push([el, s, from, chars.length]);
  };
  read(root, style); if (chars.at(-1)?.c === ' ' && !keep(chars.at(-1).s)) chars.pop();
  for (const [el, s, from, to] of spans.reverse()) { // the outer ones first, so that the inner ones have the last word
    for (const n of ['x', 'y', 'dx', 'dy']) { const v = (el.getAttribute(n) ?? '').split(/[\s,]+/).filter(Boolean); for (let k = 0; k < v.length && from + k < to && from + k < chars.length; k++) chars[from + k][n] = env.len(v[k], n.endsWith('x') ? vp.w : vp.h, s['font-size']) ?? 0; }
    const turn = numbers(el.getAttribute('rotate')); if (turn.length) for (let k = from; k < to && k < chars.length; k++) chars[k].turn = turn[Math.min(k - from, turn.length - 1)];
    if (el.localName === 'textpath') {
      const to2 = env.byId(link(el) ?? ''), cmds = to2 && geometryOf(to2, env.styles.get(to2), env); const all = cmds ? lengthOf(cmds) : 0, o = el.getAttribute('startOffset') ?? '0', at = /%\s*$/.test(o) ? parseFloat(o) / 100 * all : env.len(o, 0, s['font-size']) ?? 0;
      for (let k = from; k < to && k < chars.length; k++) { chars[k].along = cmds ?? []; chars[k].long = all; if (k === from) { chars[k].x = at; chars[k].y = 0; } } if (chars[to]) { chars[to].x ??= 0; chars[to].y ??= 0; }
    }
    if (el.hasAttribute('textLength')) env.note('JS_UI_CSS_UNSUPPORTED', 'textLength in <svg> (the text has its own length)');
  }
  const runs = []; for (const c of chars) { const r = runs.at(-1); if (r && r.el === c.el && r.along === c.along) r.chars.push(c); else runs.push({el: c.el, s: c.s, along: c.along, chars: [c]}); }
  let x = 0, y = 0, chunk = []; const chunks = [chunk];
  for (const r of runs) {
    const g = r.g = env.glyphs(r.chars.map(c => c.c).join(''), r.s), gap = typeof r.s['letter-spacing'] === 'number' ? r.s['letter-spacing'] : 0;
    const line = r.s['dominant-baseline'], up = {middle: g.x / 2, central: (g.ascent - g.descent) / 2, hanging: g.ascent * .8, mathematical: g.ascent / 2, 'text-before-edge': g.ascent, 'text-top': g.ascent, 'text-after-edge': -g.descent, 'text-bottom': -g.descent, ideographic: -g.descent}[line] ?? 0;
    const shift = r.s['baseline-shift'], lift = up - (shift === 'super' ? (g.ascent + g.descent) / 2 : shift === 'sub' ? -(g.ascent + g.descent) / 2 : shift && shift !== 'baseline' ? env.len(shift, r.s['font-size'], r.s['font-size']) ?? 0 : 0);
    r.chars.forEach((c, k) => {
      if (c.x != null || c.y != null) { if (chunk.length) chunks.push(chunk = []); x = c.x ?? x; y = c.y ?? y; }
      x += c.dx ?? 0; y += c.dy ?? 0; const [w, path] = g.chars[k]; Object.assign(c, {px: x, py: y + lift, w: w + gap, path}); x += c.w; c.end = x; chunk.push(c);
    });
  }
  for (const l of chunks) { const how = l[0]?.s['text-anchor'], from = l[0] ? l[0].px : 0, off = how === 'middle' ? (l.at(-1).end - from) / 2 : how === 'end' ? l.at(-1).end - from : 0; if (off) for (const c of l) c.px -= off; }
  const where = []; let l = Infinity, t = Infinity, right = -Infinity, b = -Infinity;
  for (const r of runs) for (const c of r.chars) {
    let turn = (c.turn ?? 0) * Math.PI / 180; c.at = [Math.cos(turn), Math.sin(turn), -Math.sin(turn), Math.cos(turn), c.px, c.py];
    if (c.along) { // the middle of the character stands on the path
      const mid = c.px + c.w / 2; if (!(c.long > 0) || mid < 0 || mid > c.long) { c.gone = true; continue; }
      const e = c.long / 1000, p = pointAt(c.along, mid), q = pointAt(c.along, Math.min(c.long, mid + e)), o = pointAt(c.along, Math.max(0, mid - e)), a = Math.atan2(q[1] - o[1], q[0] - o[0]), u = Math.cos(a), v = Math.sin(a);
      c.at = mul([u, v, -v, u, p[0], p[1]], [1, 0, 0, 1, -c.w / 2, c.py]); if (turn) c.at = mul(c.at, [Math.cos(turn), Math.sin(turn), -Math.sin(turn), Math.cos(turn), 0, 0]);
    }
    const n = c.at; for (const [u, v] of [[0, -r.g.ascent], [c.w, -r.g.ascent], [0, r.g.descent], [c.w, r.g.descent]]) { const X = n[0] * u + n[2] * v + n[4], Y = n[1] * u + n[3] * v + n[5]; l = Math.min(l, X); right = Math.max(right, X); t = Math.min(t, Y); b = Math.max(b, Y); }
    where.push({x: n[4], y: n[5], w: c.w, turn: Math.atan2(n[1], n[0]) * 180 / Math.PI});
  }
  const box = l > right ? [0, 0, 0, 0] : [l, t, right - l, b - t], six = v => +v.toFixed(4);
  const out = runs.map(r => {
    const shown = r.chars.filter(c => !c.gone), key = r.g.font + '|' + shown.map(c => c.c + c.at.map(six).join(',')).join(';'); let cmds = written.get(key);
    if (!cmds) {
      if (written.size > 1000) written.clear(); cmds = [];
      for (const {at: n, path} of shown) for (const c of path) { const o = [c[0]]; for (let k = 1; k < c.length; k += 2) o.push(n[0] * c[k] + n[2] * c[k + 1] + n[4], n[1] * c[k] + n[3] * c[k + 1] + n[5]); cmds.push(o); }
      written.set(key, cmds);
    }
    return {el: r.el, s: r.s, key, cmds, box};
  });
  out.where = where; out.long = chars.reduce((n, c) => n + c.w + (c.dx ?? 0), 0); out.box = box; return out;
}

// Whether a point (in px from the corner of the svg) is on the shape.
export function onShape(one, x, y) {
  if (cuts.get(one)?.some(list => !list.some(q => onShape(q, x, y)))) return false;
  if (one.geo[0] === 'glyphs') { const q = inverse(one.m), [l, t, w, h] = one.geo[2]; if (!q) return false; const u = q[0] * x + q[2] * y + q[4], v = q[1] * x + q[3] * y + q[5]; return u >= l && v >= t && u <= l + w && v <= t + h; }
  const subs = flatten(commands(one.geo), one.m); let turns = 0, near = Infinity;
  for (const s of subs) {
    const p = s.pts, n = p.length;
    for (let k = 0; k < n; k += 2) {
      const j = (k + 2) % n, ax = p[k], ay = p[k + 1], bx = p[j], by = p[j + 1], side = (bx - ax) * (y - ay) - (by - ay) * (x - ax);
      if (ay <= y ? by > y && side > 0 : by <= y && side < 0) turns += ay <= y ? 1 : -1;
      if (j || s.closed) { const q = (bx - ax) ** 2 + (by - ay) ** 2, t = q ? Math.max(0, Math.min(1, ((x - ax) * (bx - ax) + (y - ay) * (by - ay)) / q)) : 0; near = Math.min(near, Math.hypot(ax + (bx - ax) * t - x, ay + (by - ay) * t - y)); }
    }
  }
  const {m} = one, half = (one.w ?? 0) / 2 * (one.fixed ? 1 : Math.sqrt(Math.abs(m[0] * m[3] - m[1] * m[2])));
  return !!one.fill && (one.odd ? turns % 2 !== 0 : turns !== 0) || !!one.stroke && near <= half;
}
// The box of a shape, in px from the corner of the svg.
export function shapeBox(one) {
  const [x, y, w, h] = boxOfShape(one.geo), {m} = one, p = [[x, y], [x + w, y], [x, y + h], [x + w, y + h]].map(([a, b]) => [m[0] * a + m[2] * b + m[4], m[1] * a + m[3] * b + m[5]]);
  const xs = p.map(q => q[0]), ys = p.map(q => q[1]), l = Math.min(...xs), t = Math.min(...ys); return [l, t, Math.max(...xs) - l, Math.max(...ys) - t];
}

// ---------- drawing ----------
// The outline of a stroke as pieces that touch but do not lie on each other along its edges: their coverage adds up to the edge's.
function strokePolys(subs, half, cap, join, limit) {
  const polys = [], add = q => { let a = 0; for (let i = 0, n = q.length; i < n; i += 2) { const j = (i + 2) % n; a += q[i] * q[j + 1] - q[j] * q[i + 1]; } if (a < 0) for (let i = 0, j = q.length - 2; i < j; i += 2, j -= 2) { [q[i], q[j]] = [q[j], q[i]]; [q[i + 1], q[j + 1]] = [q[j + 1], q[i + 1]]; } if (a) polys.push(q); };
  const fine = 2 * Math.acos(Math.max(0, 1 - .05 / Math.max(half, .1)));
  // Part of a disc, from the direction a over an angle (all of it: 2 pi).
  const pie = (x, y, a, over) => { const n = Math.max(1, Math.ceil(Math.abs(over) / fine)), q = Math.abs(over) < 6.28 ? [x, y] : []; for (let k = 0; k <= n; k++) q.push(x + half * Math.cos(a + over * k / n), y + half * Math.sin(a + over * k / n)); add(q); };
  for (const {pts: raw, closed: ends} of subs) {
    const p = []; for (let k = 0; k < raw.length; k += 2) if (!p.length || raw[k] !== p[p.length - 2] || raw[k + 1] !== p[p.length - 1]) p.push(raw[k], raw[k + 1]);
    if (ends && p.length > 2 && p[0] === p[p.length - 2] && p[1] === p[p.length - 1]) p.length -= 2;
    const n = p.length >> 1, closed = ends && n > 1;
    if (n < 2) { const [x, y] = p; if ((raw.length > 2 || ends) && cap === 'round') pie(x, y, 0, 2 * Math.PI); else if ((raw.length > 2 || ends) && cap === 'square') add([x - half, y - half, x + half, y - half, x + half, y + half, x - half, y + half]); continue; }
    const segs = closed ? n : n - 1, dir = [], long = [];
    for (let i = 0; i < segs; i++) { const j = (i + 1) % n, dx = p[2 * j] - p[2 * i], dy = p[2 * j + 1] - p[2 * i + 1], l = Math.hypot(dx, dy); long.push(l); dir.push([dx / l, dy / l]); }
    // At each point the offset to the left: one for both segments where the line bends little, else none and a piece between them.
    const both = [];
    for (let v = 0; v < n; v++) {
      if (!closed && (v === 0 || v === n - 1)) continue;
      const i = (v - 1 + segs) % segs, d = dir[i], e = dir[v % segs], x = p[2 * v], y = p[2 * v + 1], cross = d[0] * e[1] - d[1] * e[0], dot = d[0] * e[0] + d[1] * e[1];
      if (dot > .8 && half * Math.abs(cross) / (1 + dot) < .9 * Math.min(long[i], long[v % segs])) { both[v] = [-(d[1] + e[1]) * half / (1 + dot), (d[0] + e[0]) * half / (1 + dot)]; continue; }
      const out = cross > 0 ? -half : half, ax = -d[1] * out, ay = d[0] * out, bx = -e[1] * out, by = e[0] * out, t = Math.sqrt(Math.max(0, (1 + dot) / 2)); // t: sin of half the angle between the two
      if (join === 'round') { const a = Math.atan2(ay, ax); let over = Math.atan2(by, bx) - a; if (over > Math.PI) over -= 2 * Math.PI; else if (over < -Math.PI) over += 2 * Math.PI; pie(x, y, a, over || Math.PI); }
      else if (join === 'miter' && t > 1e-6 && 1 / t <= limit) add([x, y, x + ax, y + ay, x + (ax + bx) / (1 + dot), y + (ay + by) / (1 + dot), x + bx, y + by]);
      else add([x, y, x + ax, y + ay, x + bx, y + by]);
    }
    for (let i = 0; i < segs; i++) {
      const j = (i + 1) % n, [ux, uy] = dir[i], own = [-uy * half, ux * half], a = both[i] ?? own, b = both[j] ?? own; let x0 = p[2 * i], y0 = p[2 * i + 1], x1 = p[2 * j], y1 = p[2 * j + 1];
      if (!closed && cap === 'square') { if (i === 0) { x0 -= ux * half; y0 -= uy * half; } if (i === segs - 1) { x1 += ux * half; y1 += uy * half; } }
      add([x0 + a[0], y0 + a[1], x1 + b[0], y1 + b[1], x1 - b[0], y1 - b[1], x0 - a[0], y0 - a[1]]);
    }
    if (!closed && cap === 'round') { const a = Math.atan2(dir[0][1], dir[0][0]), b = Math.atan2(dir[segs - 1][1], dir[segs - 1][0]); pie(p[0], p[1], a + Math.PI / 2, Math.PI); pie(p[2 * n - 2], p[2 * n - 1], b - Math.PI / 2, Math.PI); }
  }
  return polys;
}
// The edges of text as Chrome draws them, stronger for light and weaker for dark text (HtmlUiPainter.Weighed); with a gradient as for grey.
const weights = [];
function weighed(one, paint) {
  if (one.geo[0] !== 'glyphs') return null;
  const c = Array.isArray(paint) ? paint : [127, 127, 127], light = Math.max(0, Math.min(255, Math.floor(.2126 * c[0] + .7152 * c[1] + .0722 * c[2] + .5))) >> 5; if (weights[light]) return weights[light];
  const text = light / 7, under = 1 - text, a = text ** 2.2, b = under ** 2.2;
  return weights[light] = Uint8Array.from({length: 256}, (_, i) => { let x = i / 255; x += (1 - x) * x * b; return Math.max(0, Math.min(255, 255 * ((a * x + b * (1 - x)) ** (1 / 2.2) - under) / (text - under) + .5)); });
}
const canvasOf = (width, height) => { const c = {width, height, _kind: '2d'}; c._ctx = new Context2D(c); return c; };
function strokeOf(one, D, scale) {
  const m = mul(D, one.m), cmds = commands(one.geo), k = one.fixed ? 1 : Math.max(Math.hypot(m[0], m[1]), Math.hypot(m[2], m[3])); if (!(k > 0)) return [];
  let subs = flatten(cmds, one.fixed ? m : [k, 0, 0, k, 0, 0]); const unit = one.fixed ? scale : k; // the space the pen moves in
  if (one.dash) { const f = one.whole > 0 ? lengthOf(cmds) / one.whole * unit : unit; subs = dashes(subs, one.dash.map(v => v * f), one.off * f); }
  const polys = strokePolys(subs, one.w * unit / 2, one.cap, one.join, one.miter); if (one.fixed) return polys;
  const t = [m[0] / k, m[1] / k, m[2] / k, m[3] / k, m[4], m[5]];
  for (const p of polys) for (let i = 0; i < p.length; i += 2) { const x = p[i], y = p[i + 1]; p[i] = t[0] * x + t[2] * y + t[4]; p[i + 1] = t[1] * x + t[3] * y + t[5]; }
  return polys;
}
function shader(g, one, D) {
  let m = mul(D, one.m); if (g.box) { const b = boxOfShape(one.geo); if (!b[2] || !b[3]) return null; m = mul(m, [b[2], 0, 0, b[3], b[0], b[1]]); } if (g.t) m = mul(m, g.t);
  const q = inverse(m), last = g.st.at(-1); if (!q) return null;
  const color = (t, out) => {
    if (g.spread === 'repeat') t -= Math.floor(t); else if (g.spread === 'reflect') { t = Math.abs(t) % 2; if (t > 1) t = 2 - t; }
    let k = 0; while (k < g.st.length && g.st[k][0] <= t) k++;
    const a = g.st[k - 1] ?? g.st[0], b = g.st[k] ?? last, f = b[0] > a[0] ? (t - a[0]) / (b[0] - a[0]) : 0; for (let j = 0; j < 4; j++) out[j] = a[j + 1] + (b[j + 1] - a[j + 1]) * f;
  };
  if (g.line) {
    const [x1, y1, x2, y2] = g.line, dx = x2 - x1, dy = y2 - y1, d = dx * dx + dy * dy; if (!d) return (x, y, out) => { for (let j = 0; j < 4; j++) out[j] = last[j + 1]; };
    return (x, y, out) => color(((q[0] * x + q[2] * y + q[4] - x1) * dx + (q[1] * x + q[3] * y + q[5] - y1) * dy) / d, out);
  }
  const [fx, fy, fr, cx, cy, r] = g.round, dx = cx - fx, dy = cy - fy, dr = r - fr, a = dx * dx + dy * dy - dr * dr; if (r <= 0) return (x, y, out) => { for (let j = 0; j < 4; j++) out[j] = last[j + 1]; };
  return (x, y, out) => { // the largest t whose circle, between the two, goes through the point
    const px = q[0] * x + q[2] * y + q[4] - fx, py = q[1] * x + q[3] * y + q[5] - fy, b = px * dx + py * dy + fr * dr, c = px * px + py * py - fr * fr; let t = NaN;
    if (Math.abs(a) < 1e-9) t = c / (2 * b); else { const e = b * b - a * c; if (e >= 0) { const s = Math.sqrt(e), u = (b + s) / a, v = (b - s) / a, hi = Math.max(u, v), lo = Math.min(u, v); t = fr + hi * dr >= 0 ? hi : lo; } }
    if (Number.isNaN(t) || fr + t * dr < 0) out[3] = 0; else color(t, out);
  };
}
// The picture of the list: D takes px of the svg to pixels, clip [width, height] in pixels or null (overflow: visible).
// Returns {x, y, width, height, pixels} in pixels (RGBA, not premultiplied), or null when nothing shows.
export function draw(items, D, scale, clip) {
  let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity;
  const ready = list => list.map(i => {
    if (i.items) return i.o > 0 ? {o: i.o, items: ready(i.items), cut: i.cut?.map(ready), veil: i.veil && {items: ready(i.veil.items), light: i.veil.light, region: ready([i.veil.region])}} : {o: 0, items: []};
    const out = []; if (i.fill) out.push([flatten(commands(i.geo), mul(D, i.m)).filter(s => s.pts.length >= 6).map(s => s.pts), i.fill, i.fo, !!i.odd, i]); if (i.stroke) out[i.under ? 'unshift' : 'push']([strokeOf(i, D, scale), i.stroke, i.so, false, i]);
    for (const [polys] of out) for (const p of polys) for (let k = 0; k < p.length; k += 2) { if (p[k] < l) l = p[k]; if (p[k] > r) r = p[k]; if (p[k + 1] < t) t = p[k + 1]; if (p[k + 1] > b) b = p[k + 1]; }
    return {parts: out};
  }), all = ready(items);
  l = Math.floor(l); t = Math.floor(t); r = Math.ceil(r); b = Math.ceil(b); if (clip) { l = Math.max(l, 0); t = Math.max(t, 0); r = Math.min(r, clip[0]); b = Math.min(b, clip[1]); }
  const w = Math.min(r - l, 8192), h = Math.min(b - t, 8192); if (!(w > 0 && h > 0)) return null;
  const at = mul([1, 0, 0, 1, -l, -t], D);
  const render = (list, to, o) => {
    for (const i of list) {
      if (i.items) {
        if (!i.o) continue;
        if (!i.cut && !i.veil && i.items.length === 1 && i.items[0].parts?.length === 1) { render(i.items, to, o * i.o); continue; } // nothing lies on anything
        const layer = canvasOf(w, h); render(i.items, layer._ctx, 1);
        const keep = (list, light) => { const c = canvasOf(w, h); render(list, c._ctx, 1); const a = c._ctx.data, d = layer._ctx.data; for (let k = 0; k < d.length; k += 4) { if (!d[k + 3]) continue; const f = light ? (.2126 * a[k] + .7152 * a[k + 1] + .0722 * a[k + 2]) / 255 : a[k + 3] / 255; if (f < 1) for (let j = 0; j < 4; j++) d[k + j] *= f; } };
        for (const list of i.cut ?? []) keep(list); if (i.veil) { keep(i.veil.items, i.veil.light); keep(i.veil.region); }
        to.globalAlpha = o * i.o; to.drawImage(layer, 0, 0); to.globalAlpha = 1; continue;
      }
      for (const [polys, paint, alpha, odd, one] of i.parts) {
        for (const p of polys) for (let k = 0; k < p.length; k += 2) { p[k] -= l; p[k + 1] -= t; }
        if (!polys.length) continue;
        if (Array.isArray(paint)) { if (paint[3] > 0) to._paint(polys, [paint[0], paint[1], paint[2], paint[3] * alpha * o], odd, null, weighed(one, paint)); }
        else { const s = shader(paint, one, at); if (s) to._paint(polys, [0, 0, 0, alpha * o], odd, (x, y, out) => s(x + .5, y + .5, out), weighed(one, paint)); }
      }
    }
  };
  const canvas = canvasOf(w, h); render(all, canvas._ctx, 1);
  return {x: l, y: t, width: w, height: h, pixels: canvas._ctx.pixels()};
}
export const geometryOf = (el, style, env) => { const L = n => env.len(style?.[n] ?? el.getAttribute(n), 0, 16) ?? 0; // for getBBox() and getTotalLength()
  const g = {path: () => ['d', el.getAttribute('d') ?? ''], polyline: () => ['poly', el.getAttribute('points') ?? '', 0], polygon: () => ['poly', el.getAttribute('points') ?? '', 1], line: () => ['line', ...['x1', 'y1', 'x2', 'y2'].map(L)],
    circle: () => ['oval', L('cx'), L('cy'), L('r'), L('r')], ellipse: () => ['oval', L('cx'), L('cy'), L('rx'), L('ry')], rect: () => ['rect', L('x'), L('y'), L('width'), L('height'), L('rx'), L('ry')]}[el.localName];
  return g ? commands(g()) : null; };
