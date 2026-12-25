// Engine.Js (J4, J9b): a CanvasRenderingContext2D subset drawn on the CPU. The bitmap is 8-bit sRGB RGBA, premultiplied
// like a browser's canvas; WebGL receives it un-premultiplied (__pixels), as browsers hand a canvas to texImage2D.
// The subset: save/restore; translate/scale/rotate/transform/setTransform/resetTransform/getTransform; beginPath/moveTo/
// lineTo/quadraticCurveTo/bezierCurveTo/arc/ellipse/rect/closePath; fill (nonzero); stroke (lineCap butt/round/square,
// lineJoin miter/round/bevel, miterLimit); fillRect/strokeRect/clearRect; clip (a rectangle on whole pixels);
// fillStyle/strokeStyle as CSS colors (rgb()/rgba(), #rgb/#rgba/#rrggbb/#rrggbbaa, named colors); lineWidth;
// globalAlpha; text (J9b): font (style, weight, px/pt size, family list), fillText/strokeText (maxWidth), measureText,
// textAlign, textBaseline, direction ltr. Glyph outlines come from the OS fonts through DirectWrite (__host.font/glyphs)
// and are filled with this rasterizer (no hinting, no kerning or ligatures). Coverage is the exact area of each pixel
// (one antialiasing method; browsers differ from each other here). Anything else stops with its name.
import {pageFonts} from './fonts.js';
const SUBSET = 'is not in the Engine.Js Canvas 2D subset';

const NAMED = {
  black: '000000', white: 'ffffff', red: 'ff0000', lime: '00ff00', green: '008000', blue: '0000ff', yellow: 'ffff00',
  cyan: '00ffff', aqua: '00ffff', magenta: 'ff00ff', fuchsia: 'ff00ff', gray: '808080', grey: '808080', silver: 'c0c0c0',
  maroon: '800000', olive: '808000', purple: '800080', teal: '008080', navy: '000080', orange: 'ffa500', pink: 'ffc0cb',
  brown: 'a52a2a', gold: 'ffd700', darkgray: 'a9a9a9', darkgrey: 'a9a9a9', lightgray: 'd3d3d3', lightgrey: 'd3d3d3',
  dimgray: '696969', dimgrey: '696969', skyblue: '87ceeb', steelblue: '4682b4', royalblue: '4169e1', crimson: 'dc143c',
  tomato: 'ff6347', coral: 'ff7f50', salmon: 'fa8072', violet: 'ee82ee', indigo: '4b0082', khaki: 'f0e68c', beige: 'f5f5dc',
  ivory: 'fffff0', tan: 'd2b48c', chocolate: 'd2691e', firebrick: 'b22222', darkred: '8b0000', darkgreen: '006400',
  darkblue: '00008b', lightblue: 'add8e6', lightgreen: '90ee90', whitesmoke: 'f5f5f5', gainsboro: 'dcdcdc',
};
function parseColor(s) {
  if (typeof s !== 'string') throw Error('Canvas 2D style ' + (s && s.constructor ? s.constructor.name : typeof s) + ' ' + SUBSET + ' (colors only)');
  const t = s.trim().toLowerCase();
  let m = /^rgba?\(\s*([\d.]+)\s*[,\s]\s*([\d.]+)\s*[,\s]\s*([\d.]+)\s*(?:[,/]\s*([\d.]+%?)\s*)?\)$/.exec(t);
  if (m) {
    const a = m[4] === undefined ? 1 : m[4].endsWith('%') ? parseFloat(m[4]) / 100 : +m[4];
    return [clamp8(+m[1]), clamp8(+m[2]), clamp8(+m[3]), Math.min(1, Math.max(0, a))];
  }
  m = /^hsla?\(\s*([\d.]+)(?:deg)?\s*[,\s]\s*([\d.]+)%\s*[,\s]\s*([\d.]+)%\s*(?:[,/]\s*([\d.]+%?)\s*)?\)$/.exec(t);
  if (m) {
    const h = ((+m[1] % 360) + 360) % 360 / 360, sat = Math.min(1, +m[2] / 100), l = Math.min(1, +m[3] / 100);
    const q = l < 0.5 ? l * (1 + sat) : l + sat - l * sat, p = 2 * l - q;
    const f = t => { t = (t + 1) % 1; return t < 1 / 6 ? p + (q - p) * 6 * t : t < 1 / 2 ? q : t < 2 / 3 ? p + (q - p) * (2 / 3 - t) * 6 : p; };
    const a = m[4] === undefined ? 1 : m[4].endsWith('%') ? parseFloat(m[4]) / 100 : +m[4];
    return [clamp8(f(h + 1 / 3) * 255), clamp8(f(h) * 255), clamp8(f(h - 1 / 3) * 255), Math.min(1, Math.max(0, a))];
  }
  if (t === 'transparent') return [0, 0, 0, 0];
  const hx = t[0] === '#' ? t.slice(1) : NAMED[t];
  if (hx && /^[0-9a-f]+$/.test(hx) && [3, 4, 6, 8].includes(hx.length)) {
    const full = hx.length <= 4 ? [...hx].map(c => c + c).join('') : hx;
    const v = n => parseInt(full.slice(2 * n, 2 * n + 2), 16);
    return [v(0), v(1), v(2), full.length === 8 ? Math.round(v(3) / 255 * 1000) / 1000 : 1];
  }
  throw Error('Canvas 2D color "' + s + '" ' + SUBSET);
}
const clamp8 = v => Math.max(0, Math.min(255, Math.round(v)));
const hex = c => c[3] === 1 ? '#' + c.slice(0, 3).map(v => v.toString(16).padStart(2, '0')).join('') : `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${c[3]})`;

// ---- fonts: CSS font shorthand -> OS font (DirectWrite) ----
// The generic families as Chrome (Japanese, Windows 11) resolves them on the engine's reference PC (measured 2026-12-19:
// the same widths and font boxes), each with the English defaults after it when the first is not installed. A family
// the OS lacks falls back to the sans-serif font, as in Chrome, with a page note.
const GENERIC = {'sans-serif': ['Noto Sans JP', 'Arial'], serif: ['Noto Serif JP', 'Times New Roman'], monospace: ['MS Gothic', 'Consolas', 'Menlo'],
  cursive: ['Comic Sans MS'], fantasy: ['Impact'], 'system-ui': ['Yu Gothic UI', 'Segoe UI', 'Hiragino Sans'], 'ui-sans-serif': ['Yu Gothic UI', 'Segoe UI', 'Hiragino Sans'],
  'ui-serif': ['Noto Serif JP', 'Times New Roman'], 'ui-monospace': ['MS Gothic', 'Consolas', 'Menlo']};
// The last names of each list are macOS fonts: Windows does not have them, so its choice is unchanged.
const FALLBACKS = ['Yu Gothic UI', 'Hiragino Sans'];
const WEIGHTS = {normal: 400, bold: 700, lighter: 300, bolder: 700};
function parseFont(v) {
  const s = String(v).trim();
  const m = /^((?:(?:normal|italic|oblique|small-caps|bold|bolder|lighter|[1-9]00|ultra-condensed|extra-condensed|condensed|semi-condensed|semi-expanded|expanded|extra-expanded|ultra-expanded)\s+)*)([\d.]+)(px|pt|em|rem|%)(?:\s*\/\s*[^\s]+)?\s+(.+)$/i.exec(s);
  if (!m) return null; // an invalid value is ignored, as in a browser
  let style = 0, weight = 400;
  for (const w of m[1].trim().split(/\s+/).filter(Boolean)) {
    const k = w.toLowerCase();
    if (k === 'italic') style = 2; else if (k === 'oblique') style = 1;
    else if (k in WEIGHTS) weight = WEIGHTS[k]; else if (/^\d+$/.test(k)) weight = +k;
  }
  const unit = m[3].toLowerCase();
  if (unit !== 'px' && unit !== 'pt') throw Error('Canvas 2D font size in ' + unit + ' ' + SUBSET + ' (px and pt)');
  const size = +m[2] * (unit === 'pt' ? 4 / 3 : 1);
  const families = m[4].split(',').map(f => f.trim().replace(/^["']|["']$/g, '')).filter(Boolean);
  return {style, weight, size, families, text: s};
}
// The page's own fonts (fonts.js) come first; C# knows one by '\u0001' and its look.
const fonts = new Map(); // "family|weight|style" -> {family, upem, ascent, descent, typoAsc, typoDesc, glyphs: Map}
function openFont(family, weight, style) {
  const key = family.toLowerCase() + '|' + weight + '|' + style;
  if (fonts.has(key)) return fonts.get(key);
  const r = globalThis.__host.font(family, weight, style);
  let f = null;
  if (r !== 'missing') {
    const [, upem, ascent, descent, lineGap, , , typoAsc, typoDesc] = r.split('|').map(Number);
    f = {family, weight, style, upem, ascent, descent, lineGap, typoAsc, typoDesc, glyphs: new Map()};
  }
  fonts.set(key, f);
  return f;
}
export const installed = family => family.toLowerCase() in GENERIC || !!openFont(family, 400, 0);
const STYLES = ['normal', 'oblique', 'italic'], openLook = (p, size) => openFont('\u0001' + p.look + '/' + (p.face._sized ? Math.round(size) : 16), 0, 0);
// The first family of the list the OS has (generic names mapped as Chrome maps them), else Yu Gothic UI with a note.
function resolveFont(spec, notes) {
  if (!spec._synced) { spec._synced = true; pageFonts.sync(); }
  if (spec._face && spec._version === pageFonts.version) return spec._face;
  spec._face = null; const own = pageFonts.stack(spec.families, spec.weight, STYLES[spec.style], installed), ready = own?.ready ?? [];
  spec._version = pageFonts.version;
  if (ready.length) return (spec._face = {...openLook(ready.find(p => p.face._covers(32)) ?? ready[0], spec.size), size: spec.size, weight: spec.weight, style: spec.style, own});
  const first = names => { for (const n of names) { const f = openFont(n, spec.weight, spec.style); if (f) return f; } return null; };
  for (const name of spec.families) {
    const f = first(GENERIC[name.toLowerCase()] || [name]);
    if (f) return (spec._face = f);
  }
  const f = first([...GENERIC['sans-serif'], ...FALLBACKS]);
  notes?.add('JS_FONT_FALLBACK ' + spec.families.join(', ') + ' (no such OS font; ' + f.family + ', the sans-serif font, is used as in Chrome)');
  return (spec._face = f);
}
// The glyphs of a string: [{font, gid, advance (design units), path: [[op, ...coords]]}], with a per-character fallback
// to Yu Gothic UI for characters the font lacks (as browsers fall back per character).
function glyphsOf(font, text, only) { // only: no other font for a character this one lacks
  if (font.own) {
    font.own.need(text); const looks = font.own.ready, rest = {...font, own: null};
    return [...text].flatMap(c => {
      for (const p of looks) if (p.face._covers(c.codePointAt(0))) { const g = glyphsOf(openLook(p, font.size), c, true)[0]; if (g.glyph.gid !== 0) return [g]; }
      return glyphsOf(rest, c);
    });
  }
  const cps = [...text];
  const need = cps.filter(c => !font.glyphs.has(c));
  if (need.length) {
    const unique = [...new Set(need)];
    const lines = globalThis.__host.glyphs(font.family, font.weight, font.style, unique.join('')).split('\n');
    unique.forEach((c, i) => {
      const [gid, adv, ...rest] = lines[i].split(' ');
      font.glyphs.set(c, {gid: +gid, advance: +adv, path: parsePath(rest)});
    });
  }
  const out = [];
  for (const c of cps) {
    let g = font.glyphs.get(c), f = font;
    if (g.gid === 0 && !only && !/\s/.test(c)) {
      for (const name of [...GENERIC['sans-serif'], ...FALLBACKS]) {
        if (name === font.family) continue;
        const fb = openFont(name, font.weight, font.style), h = fb && glyphsOf(fb, c)[0];
        if (h && h.glyph.gid !== 0) { g = h.glyph; f = fb; break; }
      }
    }
    out.push({font: f, glyph: g});
  }
  return out;
}
// The outlines of a text (svg.js): {font: its name, ascent, descent, x: the height of an x, chars: [[advance, path]]} in px.
const specs = new Map();
export function outlines(text, families, weight, style, size) {
  const key = [families, weight, style, size].join('|'); let spec = specs.get(key); if (!spec) { if (specs.size > 500) specs.clear(); specs.set(key, spec = {families, weight, style, size}); }
  spec._synced = false; const face = resolveFont(spec), sized = (g, font) => { const k = size / font.upem; return [g.advance * k, g.path.filter(c => c[0]).map(c => c.map((v, i) => i ? v * k : v))]; };
  const tall = glyphsOf(face, 'x')[0], k = size / tall.font.upem; let x = 0; for (const c of tall.glyph.path) for (let i = 2; i < c.length; i += 2) x = Math.max(x, -c[i] * k);
  return {font: key + '|' + (face.own ? pageFonts.version : face.family), ascent: face.ascent * size / face.upem, descent: face.descent * size / face.upem, x, chars: glyphsOf(face, text).map(({font, glyph}) => sized(glyph, font))};
}
function parsePath(tokens) {
  const cmds = [];
  for (let i = 0; i < tokens.length;) {
    const op = tokens[i++], n = op === 'C' ? 6 : op === 'Z' ? 0 : 2;
    cmds.push([op, ...tokens.slice(i, i + n).map(Number)]); i += n;
  }
  return cmds;
}

export class Context2D {
  constructor(canvas) {
    this.canvas = canvas;
    this._stack = [];
    this._path = []; // subpaths: {pts: [x0, y0, x1, y1, ...] in device space, closed}
    this._acc = new Float32Array(0);
    this._resize();
    this.calls = Object.create(null);
    return new Proxy(this, {
      get(t, k) {
        if (k in t) return t[k];
        if (typeof k === 'string') throw Error('CanvasRenderingContext2D.' + k + ' ' + SUBSET);
        return undefined;
      },
      set(t, k, v) {
        if (k in t || k.startsWith('_')) { t[k] = v; return true; }
        throw Error('CanvasRenderingContext2D.' + String(k) + ' ' + SUBSET);
      },
    });
  }
  _fresh() {
    return {m: [1, 0, 0, 1, 0, 0], fill: [0, 0, 0, 1], stroke: [0, 0, 0, 1], lineWidth: 1, alpha: 1, clip: null,
      cap: 'butt', join: 'miter', miterLimit: 10, font: parseFont('10px sans-serif'), align: 'start', baseline: 'alphabetic'};
  }
  _resize() { // a new bitmap (transparent black) and a reset state, as setting canvas.width/height does
    this.width = this.canvas.width; this.height = this.canvas.height;
    this.data = new Uint8ClampedArray(this.width * this.height * 4);
    this._state = this._fresh();
    this._stack = []; this._path = [];
  }
  _count(name) { this.calls[name] = (this.calls[name] || 0) + 1; }
  get fillStyle() { return hex(this._state.fill); }
  set fillStyle(v) { this._state.fill = parseColor(v); }
  get strokeStyle() { return hex(this._state.stroke); }
  set strokeStyle(v) { this._state.stroke = parseColor(v); }
  get lineWidth() { return this._state.lineWidth; }
  set lineWidth(v) { if (Number.isFinite(v) && v > 0) this._state.lineWidth = v; }
  get globalAlpha() { return this._state.alpha; }
  set globalAlpha(v) { if (Number.isFinite(v) && v >= 0 && v <= 1) this._state.alpha = v; }
  get lineCap() { return this._state.cap; }
  set lineCap(v) { if (['butt', 'round', 'square'].includes(v)) this._state.cap = v; }
  get lineJoin() { return this._state.join; }
  set lineJoin(v) { if (['miter', 'round', 'bevel'].includes(v)) this._state.join = v; }
  get miterLimit() { return this._state.miterLimit; }
  set miterLimit(v) { if (Number.isFinite(v) && v > 0) this._state.miterLimit = v; }
  get globalCompositeOperation() { return 'source-over'; }
  set globalCompositeOperation(v) { if (v !== 'source-over') throw Error('Canvas 2D globalCompositeOperation ' + v + ' ' + SUBSET); }
  get imageSmoothingEnabled() { return true; }
  set imageSmoothingEnabled(v) { }
  get font() { return this._state.font.text; }
  set font(v) { const f = parseFont(v); if (f) this._state.font = f; }
  get textAlign() { return this._state.align; }
  set textAlign(v) { if (['start', 'end', 'left', 'right', 'center'].includes(v)) this._state.align = v; }
  get textBaseline() { return this._state.baseline; }
  set textBaseline(v) { if (['top', 'hanging', 'middle', 'alphabetic', 'ideographic', 'bottom'].includes(v)) this._state.baseline = v; }
  get direction() { return 'ltr'; }
  set direction(v) { if (v !== 'ltr' && v !== 'inherit') throw Error('Canvas 2D direction ' + v + ' ' + SUBSET + ' (ltr)'); }
  save() { this._count('save'); this._stack.push({...this._state, m: [...this._state.m]}); }
  restore() { this._count('restore'); if (this._stack.length) this._state = this._stack.pop(); }
  // ---- transform: device = m * user, m = [a, b, c, d, e, f] as in setTransform ----
  _pt(x, y) { const m = this._state.m; return [m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]]; }
  _mul(a, b, c, d, e, f) {
    const m = this._state.m;
    this._state.m = [m[0] * a + m[2] * b, m[1] * a + m[3] * b, m[0] * c + m[2] * d, m[1] * c + m[3] * d, m[0] * e + m[2] * f + m[4], m[1] * e + m[3] * f + m[5]];
  }
  translate(x, y) { this._count('translate'); const m = this._state.m; m[4] += m[0] * x + m[2] * y; m[5] += m[1] * x + m[3] * y; }
  scale(x, y) { this._count('scale'); this._mul(x, 0, 0, y, 0, 0); }
  rotate(a) { this._count('rotate'); const c = Math.cos(a), s = Math.sin(a); this._mul(c, s, -s, c, 0, 0); }
  transform(a, b, c, d, e, f) { this._count('transform'); this._mul(a, b, c, d, e, f); }
  setTransform(a, b, c, d, e, f) {
    this._count('setTransform');
    if (a === undefined) a = {a: 1, b: 0, c: 0, d: 1, e: 0, f: 0};
    if (typeof a === 'object') ({a, b, c, d, e, f} = {a: 1, b: 0, c: 0, d: 1, e: 0, f: 0, ...a});
    this._state.m = [a, b, c, d, e, f];
  }
  resetTransform() { this._count('resetTransform'); this._state.m = [1, 0, 0, 1, 0, 0]; }
  getTransform() { const [a, b, c, d, e, f] = this._state.m; return {a, b, c, d, e, f, m11: a, m12: b, m21: c, m22: d, m41: e, m42: f, is2D: true}; }
  // ---- path ----
  beginPath() { this._count('beginPath'); this._path = []; }
  moveTo(x, y) { this._count('moveTo'); this._path.push({pts: this._pt(x, y), closed: false}); }
  _last() { if (!this._path.length) this.moveTo(0, 0); return this._path[this._path.length - 1]; }
  _lineDev(x, y) { this._last().pts.push(x, y); }
  lineTo(x, y) {
    this._count('lineTo');
    if (!this._path.length) { this.moveTo(x, y); return; }
    const [dx, dy] = this._pt(x, y); this._last().pts.push(dx, dy);
  }
  quadraticCurveTo(cx, cy, x, y) {
    this._count('quadraticCurveTo');
    if (!this._path.length) this.moveTo(cx, cy);
    const s = this._last().pts, x0 = s[s.length - 2], y0 = s[s.length - 1];
    [cx, cy] = this._pt(cx, cy); [x, y] = this._pt(x, y);
    // Chord error of n segments is |p0 - 2c + p2| / (8 n^2): keep it under 0.05 pixel.
    const dd = Math.hypot(x0 - 2 * cx + x, y0 - 2 * cy + y), n = Math.max(1, Math.ceil(Math.sqrt(dd / 0.4)));
    for (let k = 1; k <= n; k++) {
      const t = k / n, u = 1 - t;
      s.push(u * u * x0 + 2 * u * t * cx + t * t * x, u * u * y0 + 2 * u * t * cy + t * t * y);
    }
  }
  bezierCurveTo(c1x, c1y, c2x, c2y, x, y) {
    this._count('bezierCurveTo');
    if (!this._path.length) this.moveTo(c1x, c1y);
    const s = this._last().pts;
    cubic(s, ...this._pt(c1x, c1y), ...this._pt(c2x, c2y), ...this._pt(x, y));
  }
  arc(x, y, r, a0, a1, ccw = false) { this._count('arc'); this._ellipse(x, y, r, r, 0, a0, a1, ccw); }
  ellipse(x, y, rx, ry, rot, a0, a1, ccw = false) { this._count('ellipse'); this._ellipse(x, y, rx, ry, rot, a0, a1, ccw); }
  _ellipse(x, y, rx, ry, rot, a0, a1, ccw) {
    if (rx < 0 || ry < 0) throw new DOMException('The radius provided is negative.', 'IndexSizeError');
    const TAU = 2 * Math.PI;
    let sweep = a1 - a0;
    if (!ccw && sweep >= TAU || ccw && -sweep >= TAU) sweep = ccw ? -TAU : TAU;
    else { sweep = ((sweep % TAU) + TAU) % TAU; if (ccw && sweep !== 0) sweep -= TAU; }
    const m = this._state.m, scale = Math.sqrt(Math.abs(m[0] * m[3] - m[1] * m[2])) * Math.max(rx, ry);
    // Chord error r (1 - cos(da / 2)) under 0.05 pixel.
    const da = scale > 0.1 ? 2 * Math.acos(Math.max(-1, 1 - 0.05 / scale)) : Math.PI / 2;
    const n = Math.max(1, Math.ceil(Math.abs(sweep) / da)), cr = Math.cos(rot), sr = Math.sin(rot);
    for (let k = 0; k <= n; k++) {
      const a = a0 + sweep * k / n, ex = rx * Math.cos(a), ey = ry * Math.sin(a);
      const [px, py] = this._pt(x + ex * cr - ey * sr, y + ex * sr + ey * cr);
      if (k === 0 && !this._path.length) this._path.push({pts: [px, py], closed: false});
      else this._lineDev(px, py);
    }
  }
  closePath() { this._count('closePath'); if (this._path.length) { const l = this._last(); l.closed = true; this._path.push({pts: [l.pts[0], l.pts[1]], closed: false}); } }
  rect(x, y, w, h) {
    this._count('rect');
    const m = this._state.m;
    if (m[1] === 0 && m[2] === 0 && m[0] === 1 && m[3] === 1) { // the J4 form: device-space rect (clip needs it)
      x += m[4]; y += m[5];
      this._path.push({pts: [x, y, x + w, y, x + w, y + h, x, y + h], closed: true, rect: [x, y, w, h]});
      this._path.push({pts: [x, y], closed: false});
      return;
    }
    const p = [...this._pt(x, y), ...this._pt(x + w, y), ...this._pt(x + w, y + h), ...this._pt(x, y + h)];
    this._path.push({pts: p, closed: true});
    this._path.push({pts: [p[0], p[1]], closed: false});
  }
  clip() {
    this._count('clip');
    const r = this._path.filter(s => s.pts.length > 2);
    if (r.length !== 1 || !r[0].rect) throw Error('Canvas 2D clip() of a path other than one rect() ' + SUBSET);
    let [x, y, w, h] = r[0].rect;
    if (w < 0) { x += w; w = -w; } if (h < 0) { y += h; h = -h; }
    if (x !== Math.round(x) || y !== Math.round(y) || w !== Math.round(w) || h !== Math.round(h))
      throw Error('Canvas 2D clip() of a rect off whole pixels ' + SUBSET);
    let c = [x, y, x + w, y + h];
    if (this._state.clip) { const o = this._state.clip; c = [Math.max(c[0], o[0]), Math.max(c[1], o[1]), Math.min(c[2], o[2]), Math.min(c[3], o[3])]; }
    this._state.clip = c;
  }
  fill(rule) {
    this._count('fill');
    if (rule !== undefined && rule !== 'nonzero') throw Error('Canvas 2D fill("' + rule + '") ' + SUBSET);
    const polys = this._path.filter(s => s.pts.length >= 6).map(s => s.pts);
    if (polys.length) this._paint(polys, this._state.fill);
  }
  stroke() {
    this._count('stroke');
    const polys = this._strokePolys(this._path);
    if (polys.length) this._paint(polys, this._state.stroke);
  }
  _strokePolys(path) {
    const st = this._state, m = st.m, half = st.lineWidth * Math.sqrt(Math.abs(m[0] * m[3] - m[1] * m[2])) / 2, polys = [];
    const simple = st.cap === 'butt' && path.every(s => (s.pts.length >> 1) - 1 + (s.closed ? 1 : 0) <= 1);
    if (simple) { // J4: one segment per subpath, butt caps (kept as it was: the deer's atlas is drawn this way)
      for (const s of path) {
        const p = s.pts;
        if (p.length < 4) continue;
        const [x0, y0, x1, y1] = p, len = Math.hypot(x1 - x0, y1 - y0);
        if (len === 0) continue; // zero-length segment with butt caps draws nothing
        const nx = -(y1 - y0) / len * half, ny = (x1 - x0) / len * half;
        polys.push([x0 + nx, y0 + ny, x1 + nx, y1 + ny, x1 - nx, y1 - ny, x0 - nx, y0 - ny]);
      }
      return polys;
    }
    // General stroker: a quad per segment, a join piece per corner and a cap per open end, each oriented the same way,
    // so the nonzero fill of all of them is their union.
    const add = q => { if (area(q) < 0) for (let i = 0, j = q.length - 2; i < j; i += 2, j -= 2) { [q[i], q[j]] = [q[j], q[i]]; [q[i + 1], q[j + 1]] = [q[j + 1], q[i + 1]]; } polys.push(q); };
    const disc = (x, y) => { const n = Math.max(8, Math.ceil(Math.PI / Math.acos(Math.max(-1, 1 - 0.05 / Math.max(half, 0.1))))), q = []; for (let k = 0; k < n; k++) { const a = 2 * Math.PI * k / n; q.push(x + half * Math.cos(a), y + half * Math.sin(a)); } add(q); };
    for (const s of path) {
      const raw = s.pts, pts = [];
      for (let k = 0; k < raw.length; k += 2) if (!pts.length || raw[k] !== pts[pts.length - 2] || raw[k + 1] !== pts[pts.length - 1]) pts.push(raw[k], raw[k + 1]);
      const closed = s.closed && pts.length >= 6;
      if (closed && pts[0] === pts[pts.length - 2] && pts[1] === pts[pts.length - 1]) pts.length -= 2;
      const n = pts.length >> 1;
      if (n < 2) { if (n === 1 && raw.length >= 4 && st.cap !== 'butt') { if (st.cap === 'round') disc(pts[0], pts[1]); else add([pts[0] - half, pts[1] - half, pts[0] + half, pts[1] - half, pts[0] + half, pts[1] + half, pts[0] - half, pts[1] + half]); } continue; }
      const segs = closed ? n : n - 1, dirs = [];
      for (let i = 0; i < segs; i++) {
        const j = (i + 1) % n, x0 = pts[2 * i], y0 = pts[2 * i + 1], x1 = pts[2 * j], y1 = pts[2 * j + 1], len = Math.hypot(x1 - x0, y1 - y0);
        const ux = (x1 - x0) / len, uy = (y1 - y0) / len, nx = -uy * half, ny = ux * half;
        dirs.push([ux, uy]);
        let ax = x0, ay = y0, bx = x1, by = y1;
        if (!closed && st.cap === 'square') { if (i === 0) { ax -= ux * half; ay -= uy * half; } if (i === segs - 1) { bx += ux * half; by += uy * half; } }
        add([ax + nx, ay + ny, bx + nx, by + ny, bx - nx, by - ny, ax - nx, ay - ny]);
      }
      for (let v = closed ? 0 : 1; v < (closed ? n : n - 1); v++) {
        const d0 = dirs[(v - 1 + segs) % segs], d1 = dirs[v % segs], x = pts[2 * v], y = pts[2 * v + 1];
        const cross = d0[0] * d1[1] - d0[1] * d1[0], dot = d0[0] * d1[0] + d0[1] * d1[1];
        if (Math.abs(cross) < 1e-12 && dot > 0) continue; // straight on
        if (st.join === 'round') { disc(x, y); continue; }
        // The outer side: away from the turn.
        const sgn = cross > 0 ? -1 : 1, n0x = -d0[1] * half * sgn, n0y = d0[0] * half * sgn, n1x = -d1[1] * half * sgn, n1y = d1[0] * half * sgn;
        const theta = Math.acos(Math.max(-1, Math.min(1, -dot))); // angle between the segments
        if (st.join === 'miter' && 1 / Math.sin(theta / 2) <= st.miterLimit) {
          const mx = n0x + n1x, my = n0y + n1y, ml = Math.hypot(mx, my), k = half / Math.sin(theta / 2) / ml;
          add([x, y, x + n0x, y + n0y, x + mx * k, y + my * k, x + n1x, y + n1y]);
        } else add([x, y, x + n0x, y + n0y, x + n1x, y + n1y]);
      }
      if (!closed && st.cap === 'round') { disc(pts[0], pts[1]); disc(pts[2 * n - 2], pts[2 * n - 1]); }
    }
    return polys;
  }
  fillRect(x, y, w, h) { this._count('fillRect'); const saved = this._path; this._path = []; this.rect(x, y, w, h); this.fill(); this._path = saved; }
  strokeRect(x, y, w, h) { this._count('strokeRect'); const saved = this._path; this._path = []; this.rect(x, y, w, h); this.stroke(); this._path = saved; }
  clearRect(x, y, w, h) {
    this._count('clearRect');
    const m = this._state.m;
    if (m[1] !== 0 || m[2] !== 0) throw Error('Canvas 2D clearRect under a rotation ' + SUBSET);
    let x0 = m[0] * x + m[4], x1 = m[0] * (x + w) + m[4], y0 = m[3] * y + m[5], y1 = m[3] * (y + h) + m[5];
    if (x0 > x1) [x0, x1] = [x1, x0]; if (y0 > y1) [y0, y1] = [y1, y0];
    const c = this._state.clip || [0, 0, this.width, this.height];
    x0 = Math.max(c[0], Math.round(x0)); x1 = Math.min(c[2], Math.round(x1)); y0 = Math.max(c[1], Math.round(y0)); y1 = Math.min(c[3], Math.round(y1));
    for (let yy = y0; yy < y1; yy++) this.data.fill(0, (yy * this.width + x0) * 4, (yy * this.width + x1) * 4);
  }
  // ---- text ----
  // The baseline's offset from the y given (down positive), as Chrome's TextMetrics::GetFontBaseline: top / bottom /
  // middle from the OS/2 typographic ascender and descender normalized to the em, hanging at 80 % of the ascent.
  // Chrome (Windows) rounds the font's ascent and descent to whole pixels.
  _baselineShift(f, size) {
    const k = size / f.upem, typo = f.typoAsc - f.typoDesc, ta = typo > 0 ? size * f.typoAsc / typo : f.ascent * k, td = size - ta;
    switch (this._state.baseline) {
      case 'top': return ta;
      case 'hanging': return Math.round(f.ascent * k) * 0.8;
      case 'middle': return (ta - td) / 2;
      case 'ideographic': return -Math.round(f.descent * k);
      case 'bottom': return -td;
      default: return 0;
    }
  }
  _layout(text, maxWidth) {
    const spec = this._state.font, face = resolveFont(spec, this.canvas.ownerDocument?._notes);
    text = String(text).replace(/[\t\n\f\r]/g, ' ');
    const gs = glyphsOf(face, text), size = spec.size;
    let width = 0;
    for (const g of gs) width += g.glyph.advance * size / g.font.upem;
    let sx = 1;
    if (maxWidth !== undefined) { if (!(maxWidth > 0) || !Number.isFinite(maxWidth)) return null; if (width > maxWidth) sx = maxWidth / width; }
    const a = this._state.align, shown = width * sx;
    const dx = a === 'center' ? -shown / 2 : a === 'right' || a === 'end' ? -shown : 0;
    return {face, gs, size, width, sx, dx, dy: this._baselineShift(face, size)};
  }
  _glyphPath(L, x, y) {
    const path = [];
    let pen = 0;
    for (const {font, glyph} of L.gs) {
      const k = L.size / font.upem;
      const P = (gx, gy) => this._pt(x + L.dx + (pen + gx * k) * L.sx, y + L.dy + gy * k);
      let cur = null;
      for (const c of glyph.path) {
        if (c[0] === 'M') { cur = {pts: P(c[1], c[2]), closed: false}; path.push(cur); }
        else if (c[0] === 'L') cur.pts.push(...P(c[1], c[2]));
        else if (c[0] === 'C') cubic(cur.pts, ...P(c[1], c[2]), ...P(c[3], c[4]), ...P(c[5], c[6]));
        else if (c[0] === 'Z') cur.closed = true;
      }
      pen += glyph.advance * k;
    }
    return path;
  }
  fillText(text, x, y, maxWidth) {
    this._count('fillText');
    const L = this._layout(text, maxWidth); if (!L) return;
    const polys = this._glyphPath(L, x, y).filter(s => s.pts.length >= 6).map(s => s.pts);
    if (polys.length) this._paint(polys, this._state.fill);
  }
  strokeText(text, x, y, maxWidth) {
    this._count('strokeText');
    const L = this._layout(text, maxWidth); if (!L) return;
    const polys = this._strokePolys(this._glyphPath(L, x, y).map(s => ({...s, closed: true})));
    if (polys.length) this._paint(polys, this._state.stroke);
  }
  measureText(text) {
    this._count('measureText');
    const L = this._layout(text);
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity, pen = 0;
    for (const {font, glyph} of L.gs) {
      const k = L.size / font.upem;
      for (const c of glyph.path) for (let i = 1; i < c.length; i += 2) {
        const gx = pen + c[i] * k, gy = c[i + 1] * k;
        if (gx < x0) x0 = gx; if (gx > x1) x1 = gx; if (gy < y0) y0 = gy; if (gy > y1) y1 = gy;
      }
      pen += glyph.advance * k;
    }
    if (x0 === Infinity) x0 = x1 = y0 = y1 = 0;
    const f = L.face, k = L.size / f.upem, dy = L.dy, typo = f.typoAsc - f.typoDesc, ta = typo > 0 ? L.size * f.typoAsc / typo : f.ascent * k;
    return {
      width: L.width,
      actualBoundingBoxLeft: -x0 - L.dx, actualBoundingBoxRight: x1 + L.dx,
      actualBoundingBoxAscent: -y0 - dy, actualBoundingBoxDescent: y1 + dy,
      fontBoundingBoxAscent: Math.round(f.ascent * k) - dy, fontBoundingBoxDescent: Math.round(f.descent * k) + dy,
      emHeightAscent: ta - dy, emHeightDescent: L.size - ta + dy,
      hangingBaseline: Math.round(f.ascent * k) * 0.8 - dy, alphabeticBaseline: -dy, ideographicBaseline: -Math.round(f.descent * k) - dy,
    };
  }
  // Exact-area coverage (signed area accumulation per row, then |winding| clamped to 1 = nonzero for these shapes),
  // composited source-over into the premultiplied 8-bit bitmap.
  // evenodd: the other fill rule; shade(x, y, out): the colour of a pixel instead; weigh: another coverage for each of the 256 (svg.js).
  _paint(polys, color, evenodd = false, shade = null, weigh = null) {
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const p of polys) for (let k = 0; k < p.length; k += 2) {
      if (p[k] < x0) x0 = p[k]; if (p[k] > x1) x1 = p[k]; if (p[k + 1] < y0) y0 = p[k + 1]; if (p[k + 1] > y1) y1 = p[k + 1];
    }
    let cx0 = 0, cy0 = 0, cx1 = this.width, cy1 = this.height;
    const c = this._state.clip; if (c) { cx0 = Math.max(cx0, c[0]); cy0 = Math.max(cy0, c[1]); cx1 = Math.min(cx1, c[2]); cy1 = Math.min(cy1, c[3]); }
    const bx = Math.floor(x0), by = Math.floor(y0), bw = Math.ceil(x1) - bx + 2, bh = Math.ceil(y1) - by;
    if (bw <= 0 || bh <= 0 || Math.ceil(x1) <= cx0 || bx >= cx1 || Math.ceil(y1) <= cy0 || by >= cy1) return;
    const n = bw * bh;
    if (this._acc.length < n) this._acc = new Float32Array(Math.max(n, this._acc.length * 2));
    const a = this._acc; a.fill(0, 0, n);
    for (const p of polys) {
      const m = p.length;
      for (let k = 0; k < m; k += 2) {
        const j = (k + 2) % m;
        line(a, bw, bh, p[k] - bx, p[k + 1] - by, p[j] - bx, p[j + 1] - by);
      }
    }
    const alpha = color[3] * this._state.alpha, d = this.data, W = this.width;
    let r = color[0], g = color[1], b = color[2]; const tint = [0, 0, 0, 0];
    const rx0 = Math.max(bx, cx0), rx1 = Math.min(bx + bw, cx1), ry0 = Math.max(by, cy0), ry1 = Math.min(by + bh, cy1);
    for (let y = by; y < ry1; y++) {
      let acc = 0, row = (y - by) * bw;
      for (let x = bx; x < rx1; x++) {
        acc += a[row + x - bx];
        if (y < ry0 || x < rx0) continue;
        let cov = Math.abs(acc); if (evenodd) { cov %= 2; if (cov > 1) cov = 2 - cov; } else if (cov > 1) cov = 1;
        if (cov * 255 < .5) continue;
        cov = (weigh ? weigh[Math.round(cov * 255)] : Math.round(cov * 255)) / 255 * alpha; // 8-bit coverage like a raster backend
        if (cov <= 0) continue;
        if (shade) { shade(x, y, tint); r = tint[0]; g = tint[1]; b = tint[2]; cov *= tint[3]; }
        const i = (y * W + x) * 4, k = 1 - cov;
        d[i] = r * cov + d[i] * k; d[i + 1] = g * cov + d[i + 1] * k; d[i + 2] = b * cov + d[i + 2] * k; d[i + 3] = 255 * cov + d[i + 3] * k;
      }
    }
  }
  // ---- images (J9b-2): drawImage with an axis-aligned transform (bilinear, as with imageSmoothingEnabled), image data ----
  drawImage(img, ...a) {
    this._count('drawImage');
    const src = sourceOf(img);
    let sx = 0, sy = 0, sw = src.w, sh = src.h, dx, dy, dw = src.w, dh = src.h;
    if (a.length === 2) [dx, dy] = a;
    else if (a.length === 4) [dx, dy, dw, dh] = a;
    else if (a.length === 8) [sx, sy, sw, sh, dx, dy, dw, dh] = a;
    else throw TypeError('drawImage: 3, 5 or 9 arguments');
    if (!src.w || !src.h || !sw || !sh || !dw || !dh) return;
    if (sw < 0) { sx += sw; sw = -sw; } if (sh < 0) { sy += sh; sh = -sh; }
    if (dw < 0) { dx += dw; dw = -dw; } if (dh < 0) { dy += dh; dh = -dh; }
    const m = this._state.m;
    if (m[1] !== 0 || m[2] !== 0 || m[0] <= 0 || m[3] <= 0) throw Error('Canvas 2D drawImage with a rotated, skewed or mirrored transform ' + SUBSET);
    // The source rect is clipped to the image; the destination shrinks with it (the HTML rule).
    const cx0 = Math.max(sx, 0), cy0 = Math.max(sy, 0), cx1 = Math.min(sx + sw, src.w), cy1 = Math.min(sy + sh, src.h);
    if (cx1 <= cx0 || cy1 <= cy0) return;
    const kx = dw / sw, ky = dh / sh;
    dx += (cx0 - sx) * kx; dy += (cy0 - sy) * ky; dw = (cx1 - cx0) * kx; dh = (cy1 - cy0) * ky;
    sx = cx0; sy = cy0; sw = cx1 - cx0; sh = cy1 - cy0;
    const X0 = m[0] * dx + m[4], Y0 = m[3] * dy + m[5], X1 = X0 + m[0] * dw, Y1 = Y0 + m[3] * dh;
    let bx0 = 0, by0 = 0, bx1 = this.width, by1 = this.height;
    const c = this._state.clip; if (c) { bx0 = Math.max(bx0, c[0]); by0 = Math.max(by0, c[1]); bx1 = Math.min(bx1, c[2]); by1 = Math.min(by1, c[3]); }
    const px0 = Math.max(bx0, Math.floor(X0)), py0 = Math.max(by0, Math.floor(Y0)), px1 = Math.min(bx1, Math.ceil(X1)), py1 = Math.min(by1, Math.ceil(Y1));
    const d = this.data, W = this.width, S = src.data, SW = src.w, alpha = this._state.alpha;
    const ux = sw / (X1 - X0), uy = sh / (Y1 - Y0);
    // Whole-pixel copy at scale 1: the source pixels as they are.
    const exact = ux === 1 && uy === 1 && X0 === Math.round(X0) && Y0 === Math.round(Y0) && sx === Math.round(sx) && sy === Math.round(sy);
    const lo = [sx + 0.5, sy + 0.5], hi = [sx + sw - 0.5, sy + sh - 0.5];
    const px = new Float64Array(4);
    for (let y = py0; y < py1; y++) {
      const covY = Math.min(y + 1, Y1) - Math.max(y, Y0);
      if (covY <= 0) continue;
      let v = sy + (y + 0.5 - Y0) * uy;
      v = Math.min(Math.max(v, lo[1]), hi[1]) - 0.5;
      for (let x = px0; x < px1; x++) {
        const covX = Math.min(x + 1, X1) - Math.max(x, X0);
        if (covX <= 0) continue;
        if (exact) { const k = ((y - Y0 + sy) * SW + (x - X0 + sx)) * 4; px[0] = S[k]; px[1] = S[k + 1]; px[2] = S[k + 2]; px[3] = S[k + 3]; }
        else {
          let u = sx + (x + 0.5 - X0) * ux;
          u = Math.min(Math.max(u, lo[0]), hi[0]) - 0.5;
          const u0 = Math.floor(u), v0 = Math.floor(v), fu = u - u0, fv = v - v0;
          const u1 = Math.min(u0 + 1, sx + sw - 1), v1 = Math.min(v0 + 1, sy + sh - 1);
          const k00 = (v0 * SW + u0) * 4, k10 = (v0 * SW + u1) * 4, k01 = (v1 * SW + u0) * 4, k11 = (v1 * SW + u1) * 4;
          for (let j = 0; j < 4; j++) px[j] = (S[k00 + j] * (1 - fu) + S[k10 + j] * fu) * (1 - fv) + (S[k01 + j] * (1 - fu) + S[k11 + j] * fu) * fv;
        }
        const cov = Math.round(Math.min(1, covX * covY) * 255) / 255 * alpha;
        const i = (y * W + x) * 4, k = 1 - px[3] / 255 * cov;
        d[i] = px[0] * cov + d[i] * k; d[i + 1] = px[1] * cov + d[i + 1] * k; d[i + 2] = px[2] * cov + d[i + 2] * k; d[i + 3] = px[3] * cov + d[i + 3] * k;
      }
    }
  }
  createImageData(w, h) {
    if (typeof w === 'object') ({width: w, height: h} = w);
    return new ImageData(Math.abs(w | 0), Math.abs(h | 0));
  }
  // Un-premultiplied RGBA of a rect; pixels outside the bitmap are transparent black. Not affected by transform or clip.
  getImageData(x, y, w, h) {
    this._count('getImageData');
    x |= 0; y |= 0; w |= 0; h |= 0;
    if (w < 0) { x += w; w = -w; } if (h < 0) { y += h; h = -h; }
    if (!w || !h) throw new RangeError('getImageData: the width and height must not be 0');
    const out = new ImageData(w, h), o = out.data, d = this.data, W = this.width, H = this.height;
    for (let yy = 0; yy < h; yy++) {
      const sy = y + yy; if (sy < 0 || sy >= H) continue;
      for (let xx = 0; xx < w; xx++) {
        const sx = x + xx; if (sx < 0 || sx >= W) continue;
        const i = (sy * W + sx) * 4, k = (yy * w + xx) * 4, al = d[i + 3];
        if (al === 255) { o[k] = d[i]; o[k + 1] = d[i + 1]; o[k + 2] = d[i + 2]; o[k + 3] = 255; }
        else if (al) { const s = 255 / al; o[k] = Math.round(d[i] * s); o[k + 1] = Math.round(d[i + 1] * s); o[k + 2] = Math.round(d[i + 2] * s); o[k + 3] = al; }
      }
    }
    return out;
  }
  // Writes the pixels as they are (premultiplied into the bitmap), ignoring transform, globalAlpha and clip (HTML rule).
  putImageData(img, dx, dy, rx = 0, ry = 0, rw = img.width, rh = img.height) {
    this._count('putImageData');
    dx |= 0; dy |= 0; rx |= 0; ry |= 0; rw |= 0; rh |= 0;
    if (rw < 0) { rx += rw; rw = -rw; } if (rh < 0) { ry += rh; rh = -rh; }
    const x0 = Math.max(rx, 0), y0 = Math.max(ry, 0), x1 = Math.min(rx + rw, img.width), y1 = Math.min(ry + rh, img.height);
    const s = img.data, d = this.data, W = this.width, H = this.height;
    for (let y = y0; y < y1; y++) {
      const ty = dy + y; if (ty < 0 || ty >= H) continue;
      for (let x = x0; x < x1; x++) {
        const tx = dx + x; if (tx < 0 || tx >= W) continue;
        const k = (y * img.width + x) * 4, i = (ty * W + tx) * 4, al = s[k + 3];
        d[i] = Math.round(s[k] * al / 255); d[i + 1] = Math.round(s[k + 1] * al / 255); d[i + 2] = Math.round(s[k + 2] * al / 255); d[i + 3] = al;
      }
    }
  }
  // Un-premultiplied RGBA, top row first (what a browser gives WebGL and toDataURL).
  pixels() {
    const d = this.data, out = new Uint8Array(d.length);
    for (let i = 0; i < d.length; i += 4) {
      const al = d[i + 3];
      if (al === 255) { out[i] = d[i]; out[i + 1] = d[i + 1]; out[i + 2] = d[i + 2]; out[i + 3] = 255; }
      else if (al) { const s = 255 / al; out[i] = Math.min(255, Math.round(d[i] * s)); out[i + 1] = Math.min(255, Math.round(d[i + 1] * s)); out[i + 2] = Math.min(255, Math.round(d[i + 2] * s)); out[i + 3] = al; }
    }
    return out;
  }
}

function area(p) { let s = 0; for (let i = 0, n = p.length; i < n; i += 2) { const j = (i + 2) % n; s += p[i] * p[j + 1] - p[j] * p[i + 1]; } return s; }
// A cubic Bezier from the last point of s, flattened (chord error under about 0.05 pixel).
export function cubic(s, c1x, c1y, c2x, c2y, x, y) {
  const x0 = s[s.length - 2], y0 = s[s.length - 1];
  const dd = Math.max(Math.hypot(x0 - 2 * c1x + c2x, y0 - 2 * c1y + c2y), Math.hypot(c1x - 2 * c2x + x, c1y - 2 * c2y + y));
  const n = Math.max(1, Math.ceil(Math.sqrt(dd * 0.75 / 0.05)));
  for (let k = 1; k <= n; k++) {
    const t = k / n, u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, e = t * t * t;
    s.push(a * x0 + b * c1x + c * c2x + e * x, a * y0 + b * c1y + c * c2y + e * y);
  }
}

// Signed area of one edge into the row accumulation buffer (font-rs method): after a prefix sum along each row, the
// value is the winding-weighted covered area of each pixel.
function line(a, w, h, x0, y0, x1, y1) {
  if (y0 === y1) return;
  let dir = 1;
  if (y0 > y1) { dir = -1; [x0, x1] = [x1, x0]; [y0, y1] = [y1, y0]; }
  const dxdy = (x1 - x0) / (y1 - y0);
  let x = x0;
  if (y0 < 0) { x -= y0 * dxdy; y0 = 0; }
  if (y1 > h) y1 = h;
  for (let y = Math.floor(y0); y < Math.ceil(y1); y++) {
    const ls = y * w, dy = Math.min(y + 1, y1) - Math.max(y, y0), xn = x + dxdy * dy, d = dy * dir;
    const xa = Math.min(x, xn), xb = Math.max(x, xn);
    const xaf = Math.floor(xa), xai = xaf | 0, xbc = Math.ceil(xb), xbi = xbc | 0;
    if (xbi <= xai + 1) {
      const xmf = 0.5 * (x + xn) - xaf;
      a[ls + xai] += d - d * xmf; a[ls + xai + 1] += d * xmf;
    } else {
      const s = 1 / (xb - xa), x0f = xa - xaf, a0 = 0.5 * s * (1 - x0f) * (1 - x0f), x1f = xb - xbc + 1, am = 0.5 * s * x1f * x1f;
      a[ls + xai] += d * a0;
      if (xbi === xai + 2) a[ls + xai + 1] += d * (1 - a0 - am);
      else {
        const a1 = s * (1.5 - x0f);
        a[ls + xai + 1] += d * (a1 - a0);
        for (let xi = xai + 2; xi < xbi - 1; xi++) a[ls + xi] += d * s;
        const a2 = a1 + (xbi - xai - 3) * s;
        a[ls + xbi - 1] += d * (1 - a2 - am);
      }
      a[ls + xbi] += d * am;
    }
    x = xn;
  }
}

export class ImageData {
  constructor(a, b, c) {
    if (a instanceof Uint8ClampedArray) { this.data = a; this.width = b; this.height = c ?? a.length / 4 / b; }
    else { this.width = a; this.height = b; this.data = new Uint8ClampedArray(a * b * 4); }
    this.colorSpace = 'srgb';
  }
}
// A drawImage source as premultiplied RGBA8: a 2D canvas, an ImageBitmap or a loaded <img>.
function sourceOf(img) {
  if (img && img._kind === '2d' && img._ctx) return {w: img.width, h: img.height, data: img._ctx.data};
  if (img && img._kind) throw Error('Canvas 2D drawImage of a ' + img._kind + ' canvas ' + SUBSET);
  if (img && typeof img.__pixels === 'function') {
    const data = img.__pixels(), w = img.videoWidth ?? img.naturalWidth ?? img.width, h = img.videoHeight ?? img.naturalHeight ?? img.height;
    if (img._premultiplied) return {w, h, data};
    const p = new Uint8ClampedArray(data.length);
    for (let i = 0; i < data.length; i += 4) { const al = data[i + 3]; p[i] = Math.round(data[i] * al / 255); p[i + 1] = Math.round(data[i + 1] * al / 255); p[i + 2] = Math.round(data[i + 2] * al / 255); p[i + 3] = al; }
    return {w, h, data: p};
  }
  throw Error('Canvas 2D drawImage of ' + (img?.constructor?.name ?? typeof img) + ' ' + SUBSET + ' (canvas, ImageBitmap, img, video)');
}
