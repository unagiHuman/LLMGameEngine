// Engine.Js: what a 2D canvas (canvas2d.js) paints with besides plain colours, on the CPU: gradients and patterns, Path2D, filters and
// shadows, and globalCompositeOperation. A layer is {x, y, w, h, data}: premultiplied RGBA8 at x, y of the canvas.

// ---- matrices [a, b, c, d, e, f] ----
export const multiply = (m, n) => [m[0] * n[0] + m[2] * n[1], m[1] * n[0] + m[3] * n[1], m[0] * n[2] + m[2] * n[3], m[1] * n[2] + m[3] * n[3], m[0] * n[4] + m[2] * n[5] + m[4], m[1] * n[4] + m[3] * n[5] + m[5]];
export function inverse(m) { const d = m[0] * m[3] - m[1] * m[2]; return !Number.isFinite(1 / d) ? null : [m[3] / d, -m[1] / d, -m[2] / d, m[0] / d, (m[2] * m[5] - m[3] * m[4]) / d, (m[1] * m[4] - m[0] * m[5]) / d]; }
export const matrixOf = o => { const p = {a: 1, b: 0, c: 0, d: 1, e: 0, f: 0, ...(o && typeof o === 'object' ? {a: o.a ?? o.m11 ?? 1, b: o.b ?? o.m12 ?? 0, c: o.c ?? o.m21 ?? 0, d: o.d ?? o.m22 ?? 1, e: o.e ?? o.m41 ?? 0, f: o.f ?? o.m42 ?? 0} : null)}; return [p.a, p.b, p.c, p.d, p.e, p.f].map(Number); };

// ---- gradients and patterns: _shader(m) -> (x, y, out) for the pixel x, y, out = [r, g, b (0..255, not premultiplied), alpha (0..1)], or null: nothing ----
const finite = (name, ...v) => { for (const x of v) if (!Number.isFinite(+x)) throw TypeError(`Failed to execute '${name}' on 'CanvasRenderingContext2D': The provided double value is non-finite.`); };
export class CanvasGradient {
  constructor(at, parse) { this._at = at; this._parse = parse; this._stops = []; }
  addColorStop(offset, color) {
    if (!(offset >= 0 && offset <= 1)) throw new DOMException(`Failed to execute 'addColorStop' on 'CanvasGradient': The provided value (${offset}) is outside the range (0.0, 1.0).`, 'IndexSizeError');
    const c = this._parse(color); let k = this._stops.length; while (k > 0 && this._stops[k - 1][0] > offset) k--; this._stops.splice(k, 0, [+offset, ...c]); // equal offsets: in the order they were added
  }
  _shader(m) {
    const q = inverse(m), st = this._stops, last = st.at(-1), n = st.length; if (!q || !n) return null;
    const color = (t, out) => { let k = 0; while (k < n && st[k][0] <= t) k++; const a = st[k - 1] ?? st[0], b = st[k] ?? last, f = b[0] > a[0] ? (t - a[0]) / (b[0] - a[0]) : 0; for (let j = 0; j < 4; j++) out[j] = a[j + 1] + (b[j + 1] - a[j + 1]) * f; };
    const [kind, ...g] = this._at, X = (x, y) => q[0] * (x + .5) + q[2] * (y + .5) + q[4], Y = (x, y) => q[1] * (x + .5) + q[3] * (y + .5) + q[5];
    if (kind === 'linear') { const [x0, y0, x1, y1] = g, dx = x1 - x0, dy = y1 - y0, d = dx * dx + dy * dy; return d ? (x, y, out) => color(((X(x, y) - x0) * dx + (Y(x, y) - y0) * dy) / d, out) : null; }
    if (kind === 'conic') { const [from, cx, cy] = g, turn = 2 * Math.PI; return (x, y, out) => { let t = (Math.atan2(Y(x, y) - cy, X(x, y) - cx) - from) / turn; t -= Math.floor(t); color(t, out); }; }
    const [x0, y0, r0, x1, y1, r1] = g, dx = x1 - x0, dy = y1 - y0, dr = r1 - r0, a = dx * dx + dy * dy - dr * dr; if (!dx && !dy && !dr) return null;
    return (x, y, out) => { // the largest t whose circle, with a radius of 0 or more, goes through the point
      const px = X(x, y) - x0, py = Y(x, y) - y0, b = px * dx + py * dy + r0 * dr, c = px * px + py * py - r0 * r0; let t = NaN;
      if (Math.abs(a) < 1e-9) t = c / (2 * b); else { const e = b * b - a * c; if (e >= 0) { const s = Math.sqrt(e), u = (b + s) / a, v = (b - s) / a, hi = Math.max(u, v); t = r0 + hi * dr >= 0 ? hi : Math.min(u, v); } }
      if (!(r0 + t * dr >= 0)) out[3] = 0; else color(t, out);
    };
  }
}
export const gradient = (kind, name, at, parse) => {
  finite(name, ...at); at = at.map(Number); if (kind === 'radial' && (at[2] < 0 || at[5] < 0)) throw new DOMException(`Failed to execute '${name}' on 'CanvasRenderingContext2D': The ${at[2] < 0 ? 'r0' : 'r1'} provided is less than 0.`, 'IndexSizeError'); return new CanvasGradient([kind, ...at], parse);
};
// A picture {w, h, data} at a place in its own pixels: how: 0 its edge goes on, 1 it repeats, 2 nothing outside, for x and y.
export function sampler(src, box, howX, howY, smooth) {
  const {data: S, w: W} = src, [sx, sy, sw, sh] = box, x1 = Math.ceil(sx + sw) - 1, y1 = Math.ceil(sy + sh) - 1, x0 = Math.floor(sx), y0 = Math.floor(sy), nx = x1 - x0 + 1, ny = y1 - y0 + 1;
  const col = u => howX === 1 ? x0 + ((u - x0) % nx + nx) % nx : u < x0 ? x0 : u > x1 ? x1 : u, row = v => howY === 1 ? y0 + ((v - y0) % ny + ny) % ny : v < y0 ? y0 : v > y1 ? y1 : v;
  return (u, v, out) => {
    if (howX === 2 && (u < sx || u >= sx + sw) || howY === 2 && (v < sy || v >= sy + sh)) { out[3] = 0; return; }
    let r, g, b, a;
    if (!smooth) { const k = (row(Math.floor(v)) * W + col(Math.floor(u))) * 4; r = S[k]; g = S[k + 1]; b = S[k + 2]; a = S[k + 3]; }
    else {
      u -= .5; v -= .5; let ui = Math.floor(u), vi = Math.floor(v), fu = u - ui, fv = v - vi; if (fu < 1e-6) fu = 0; else if (fu > 1 - 1e-6) { fu = 0; ui++; } if (fv < 1e-6) fv = 0; else if (fv > 1 - 1e-6) { fv = 0; vi++; }
      const c0 = col(ui), c1 = col(ui + 1), l0 = row(vi) * W, l1 = row(vi + 1) * W, p = (l0 + c0) * 4, q = (l0 + c1) * 4, s = (l1 + c0) * 4, t = (l1 + c1) * 4, kp = (1 - fu) * (1 - fv), kq = fu * (1 - fv), ks = (1 - fu) * fv, kt = fu * fv;
      r = S[p] * kp + S[q] * kq + S[s] * ks + S[t] * kt; g = S[p + 1] * kp + S[q + 1] * kq + S[s + 1] * ks + S[t + 1] * kt; b = S[p + 2] * kp + S[q + 2] * kq + S[s + 2] * ks + S[t + 2] * kt; a = S[p + 3] * kp + S[q + 3] * kq + S[s + 3] * ks + S[t + 3] * kt;
    }
    if (!(a > 0)) { out[3] = 0; return; } const k = 255 / a; out[0] = r * k; out[1] = g * k; out[2] = b * k; out[3] = a / 255;
  };
}
export class CanvasPattern {
  constructor(src, how) { this._src = {...src, data: src.data.slice()}; this._how = how; this._m = [1, 0, 0, 1, 0, 0]; }
  setTransform(m) { this._m = matrixOf(m); }
  _shader(m, smooth) {
    const q = inverse(multiply(m, this._m)), s = this._src; if (!q || !s.w || !s.h) return null; const at = sampler(s, [0, 0, s.w, s.h], this._how & 1 ? 1 : 2, this._how & 2 ? 1 : 2, smooth);
    return (x, y, out) => at(q[0] * (x + .5) + q[2] * (y + .5) + q[4], q[1] * (x + .5) + q[3] * (y + .5) + q[5], out);
  }
}
export function pattern(src, repetition) {
  const how = {'': 3, repeat: 3, 'repeat-x': 1, 'repeat-y': 2, 'no-repeat': 0}[repetition ?? '']; if (how === undefined) throw new DOMException(`Failed to execute 'createPattern' on 'CanvasRenderingContext2D': The provided type ('${repetition}') is not one of 'repeat', 'no-repeat', 'repeat-x', or 'repeat-y'.`, 'SyntaxError');
  return new CanvasPattern(src, how);
}

// ---- Path2D: the calls, made again on the context that draws it ----
export class Path2D {
  constructor(from) { this._ops = from instanceof Path2D ? [...from._ops] : typeof from === 'string' ? parse(from) : []; }
  addPath(path, m) { if (!(path instanceof Path2D)) throw TypeError("Failed to execute 'addPath' on 'Path2D': parameter 1 is not of type 'Path2D'."); this._ops.push(['', [...path._ops], matrixOf(m)]); }
}
for (const name of ['moveTo', 'lineTo', 'quadraticCurveTo', 'bezierCurveTo', 'arc', 'arcTo', 'ellipse', 'rect', 'roundRect', 'closePath']) Path2D.prototype[name] = function (...a) { this._ops.push([name, ...a]); };
// The path of an SVG d attribute; from the first mistake on it is left out, as in a browser.
function parse(d) {
  const ops = [], re = /[\s,]*(?:([a-z])|([-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?))/iy; let at = 0, x = 0, y = 0, sx = 0, sy = 0, cmd = null, cx = 0, cy = 0, was = '';
  const letter = () => { re.lastIndex = at; const m = re.exec(d); if (m?.[1]) { at = re.lastIndex; return m[1]; } return null; };
  const num = () => { re.lastIndex = at; const m = re.exec(d); if (m?.[2] == null) return NaN; at = re.lastIndex; return +m[2]; };
  const flag = () => { const m = /^[\s,]*([01])/.exec(d.slice(at, at + 20)); if (!m) return NaN; at += m[0].length; return +m[1]; };
  const count = {M: 2, L: 2, H: 1, V: 1, C: 6, S: 4, Q: 4, T: 2, A: 7, Z: 0};
  for (;;) {
    const l = letter(); if (l) cmd = l; else if (!cmd || /z/i.test(cmd)) break; else if (cmd === 'M') cmd = 'L'; else if (cmd === 'm') cmd = 'l';
    const C = cmd.toUpperCase(), rel = cmd !== C, n = count[C]; if (n === undefined || !ops.length && C !== 'M') break;
    const v = []; for (let k = 0; k < n; k++) v.push(C === 'A' && (k === 3 || k === 4) ? flag() : num()); if (v.some(Number.isNaN)) break;
    const X = i => v[i] + (rel ? x : 0), Y = i => v[i] + (rel ? y : 0);
    if (C === 'Z') { ops.push(['closePath']); x = sx; y = sy; } else if (C === 'M') { x = X(0); y = Y(1); sx = x; sy = y; ops.push(['moveTo', x, y]); }
    else if (C === 'L' || C === 'H' || C === 'V') { const a = C === 'V' ? x : X(0), b = C === 'H' ? y : Y(C === 'V' ? 0 : 1); x = a; y = b; ops.push(['lineTo', x, y]); }
    else if (C === 'C' || C === 'S') { const s = C === 'S', a = s ? /[CS]/.test(was) ? 2 * x - cx : x : X(0), b = s ? /[CS]/.test(was) ? 2 * y - cy : y : Y(1), k = s ? 0 : 2, p = X(k), q = Y(k + 1), e = X(k + 2), f = Y(k + 3); ops.push(['bezierCurveTo', a, b, p, q, e, f]); cx = p; cy = q; x = e; y = f; }
    else if (C === 'Q' || C === 'T') { const s = C === 'T', a = s ? /[QT]/.test(was) ? 2 * x - cx : x : X(0), b = s ? /[QT]/.test(was) ? 2 * y - cy : y : Y(1), k = s ? 0 : 2, e = X(k), f = Y(k + 1); ops.push(['quadraticCurveTo', a, b, e, f]); cx = a; cy = b; x = e; y = f; }
    else { const e = X(5), f = Y(6); arc(ops, x, y, Math.abs(v[0]), Math.abs(v[1]), v[2] * Math.PI / 180, v[3], v[4], e, f); x = e; y = f; }
    was = C;
  }
  return ops;
}
function arc(ops, x0, y0, rx, ry, turn, large, sweep, x, y) { // SVG's end points to a centre
  if (x === x0 && y === y0) return; if (!rx || !ry) { ops.push(['lineTo', x, y]); return; }
  const c = Math.cos(turn), s = Math.sin(turn), dx = (x0 - x) / 2, dy = (y0 - y) / 2, u = c * dx + s * dy, v = c * dy - s * dx, over = u * u / (rx * rx) + v * v / (ry * ry); if (over > 1) { rx *= Math.sqrt(over); ry *= Math.sqrt(over); }
  const q = rx * rx * v * v + ry * ry * u * u, k = (large === sweep ? -1 : 1) * Math.sqrt(Math.max(0, (rx * rx * ry * ry - q) / q)), a = k * rx * v / ry, b = -k * ry * u / rx, from = Math.atan2((v - b) / ry, (u - a) / rx), to = Math.atan2((-v - b) / ry, (-u - a) / rx);
  ops.push(['ellipse', c * a - s * b + (x0 + x) / 2, s * a + c * b + (y0 + y) / 2, rx, ry, turn, from, to, !sweep]);
}

// ---- filter ----
const CSS = {blur: 0, brightness: 1, contrast: 1, 'drop-shadow': null, grayscale: 1, 'hue-rotate': 0, invert: 1, opacity: 1, saturate: 1, sepia: 1};
const px = v => { const m = /^([-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?)(px|pt)?$/i.exec(v); return !m || !m[2] && +m[1] ? null : +m[1] * (/pt/i.test(m[2]) ? 4 / 3 : 1); };
// The filter list of ctx.filter, null when it cannot be read (the old one stays); throws for url().
export function parseFilter(text, color) {
  const t = String(text).trim(); if (t === 'none' || t === '') return t ? [] : null; const out = [];
  const re = /\s*([a-z-]+)\(((?:[^()]|\([^()]*\))*)\)\s*/gy; let at = 0;
  while (at < t.length) {
    re.lastIndex = at; const m = re.exec(t); if (!m) return null; at = re.lastIndex; const name = m[1], arg = m[2].trim(); if (name === 'url') throw Error('Canvas 2D filter url() is not in the Engine.Js Canvas 2D subset'); if (!(name in CSS)) return null;
    if (name === 'drop-shadow') {
      const parts = arg.match(/[^\s(]+(?:\([^)]*\))?/g) ?? [], lens = parts.map(px), nums = lens.filter(v => v != null), rest = parts.filter((_, i) => lens[i] == null); if (nums.length < 2 || nums.length > 3 || rest.length > 1 || nums[2] < 0) return null;
      let c; try { c = rest.length ? color(rest[0]) : [0, 0, 0, 1]; } catch { return null; } out.push(['drop-shadow', nums[0], nums[1], nums[2] ?? 0, c]); continue;
    }
    let v = CSS[name]; if (arg) { const a = name === 'hue-rotate' ? /^([-+]?[\d.]+)(deg|rad|turn|grad)?$/i.exec(arg) : null; v = a ? +a[1] * {deg: Math.PI / 180, rad: 1, turn: 2 * Math.PI, grad: Math.PI / 200}[(a[2] ?? 'deg').toLowerCase()] : name === 'blur' ? px(arg) : /^[-+]?(\d+\.?\d*|\.\d+)%?$/.test(arg) ? parseFloat(arg) / (arg.endsWith('%') ? 100 : 1) : null; }
    if (v == null || Number.isNaN(v) || v < 0 && name !== 'hue-rotate') return null; if (/^(grayscale|invert|opacity|sepia)$/.test(name)) v = Math.min(1, v); out.push([name, v]);
  }
  return out;
}
export const filterReach = list => list.reduce((r, f) => r + (f[0] === 'blur' ? Math.ceil(3 * f[1]) : f[0] === 'drop-shadow' ? Math.ceil(3 * f[3] + Math.max(Math.abs(f[1]), Math.abs(f[2]))) : 0), 0);
function tint(name, v) { // [red row, green row, blue row, added]
  const mix = (r, g, b, k) => [[r + (1 - r) * k, g - g * k, b - b * k], [r - r * k, g + (1 - g) * k, b - b * k], [r - r * k, g - g * k, b + (1 - b) * k], 0];
  if (name === 'brightness') return [[v, 0, 0], [0, v, 0], [0, 0, v], 0]; if (name === 'contrast') return [[v, 0, 0], [0, v, 0], [0, 0, v], 127.5 - 127.5 * v]; if (name === 'invert') { const k = 1 - 2 * v; return [[k, 0, 0], [0, k, 0], [0, 0, k], 255 * v]; }
  if (name === 'saturate') return mix(.213, .715, .072, v); if (name === 'grayscale') return mix(.2126, .7152, .0722, 1 - v);
  if (name === 'sepia') { const k = 1 - v; return [[.393 + .607 * k, .769 - .769 * k, .189 - .189 * k], [.349 - .349 * k, .686 + .314 * k, .168 - .168 * k], [.272 - .272 * k, .534 - .534 * k, .131 + .869 * k], 0]; }
  const c = Math.cos(v), s = Math.sin(v); return [[.213 + c * .787 - s * .213, .715 - c * .715 - s * .715, .072 - c * .072 + s * .928], [.213 - c * .213 + s * .143, .715 + c * .285 + s * .14, .072 - c * .072 - s * .283], [.213 - c * .213 - s * .787, .715 - c * .715 + s * .715, .072 + c * .928 + s * .072], 0];
}
export function filtered(layer, list) {
  for (const f of list) {
    const d = layer.data;
    if (f[0] === 'blur') { if (f[1] > 0) layer = blurred(layer, f[1]); }
    else if (f[0] === 'drop-shadow') { const s = shadowOf(layer, f[1], f[2], f[3], f[4]); over(s, layer); layer = s; }
    else if (f[0] === 'opacity') { for (let i = 0; i < d.length; i++) d[i] *= f[1]; }
    else { const [r, g, b, add] = tint(...f), clamp = v => v < 0 ? 0 : v > 255 ? 255 : v; for (let i = 0; i < d.length; i += 4) { const a = d[i + 3] / 255; if (!a) continue; const x = d[i] / a, y = d[i + 1] / a, z = d[i + 2] / a; d[i] = clamp(r[0] * x + r[1] * y + r[2] * z + add) * a; d[i + 1] = clamp(g[0] * x + g[1] * y + g[2] * z + add) * a; d[i + 2] = clamp(b[0] * x + b[1] * y + b[2] * z + add) * a; } }
  }
  return layer;
}
// Gauss, rows then columns; only: just that channel (the alpha of a shadow).
export function blurred({x, y, w, h, data}, sigma, only = -1) {
  const R = Math.max(1, Math.ceil(3 * sigma)), k = new Float32Array(2 * R + 1); let sum = 0; for (let i = -R; i <= R; i++) sum += k[i + R] = Math.exp(-i * i / (2 * sigma * sigma)); for (let i = 0; i < k.length; i++) k[i] /= sum;
  const W = w + 2 * R, H = h + 2 * R, mid = new Float32Array(W * h * 4), out = new Uint8ClampedArray(W * H * 4), c0 = only < 0 ? 0 : only, c1 = only < 0 ? 4 : only + 1;
  for (let c = c0; c < c1; c++) {
    for (let yy = 0; yy < h; yy++) for (let xx = 0; xx < w; xx++) { const v = data[(yy * w + xx) * 4 + c]; if (v) for (let i = 0, at = (yy * W + xx) * 4 + c; i <= 2 * R; i++, at += 4) mid[at] += v * k[i]; }
    const col = new Float32Array(H); for (let xx = 0; xx < W; xx++) { col.fill(0); for (let yy = 0; yy < h; yy++) { const v = mid[(yy * W + xx) * 4 + c]; if (v) for (let i = 0; i <= 2 * R; i++) col[yy + i] += v * k[i]; } for (let yy = 0; yy < H; yy++) out[(yy * W + xx) * 4 + c] = col[yy]; }
  }
  return {x: x - R, y: y - R, w: W, h: H, data: out};
}
// The shadow of a layer: its shape in the colour, moved, on a layer that has room for both.
export function shadowOf(layer, dx, dy, sigma, color) {
  const s = sigma > 0 ? blurred(layer, sigma, 3) : layer, ix = Math.floor(dx), iy = Math.floor(dy), fx = dx - ix, fy = dy - iy, x0 = Math.min(layer.x, s.x + ix), y0 = Math.min(layer.y, s.y + iy), x1 = Math.max(layer.x + layer.w, s.x + ix + s.w + 1), y1 = Math.max(layer.y + layer.h, s.y + iy + s.h + 1);
  const w = x1 - x0, h = y1 - y0, data = new Uint8ClampedArray(w * h * 4), A = (x, y) => x < 0 || y < 0 || x >= s.w || y >= s.h ? 0 : s.data[(y * s.w + x) * 4 + 3];
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const u = x + x0 - s.x - ix, v = y + y0 - s.y - iy, a = (fx || fy ? (A(u, v) * (1 - fx) + A(u - 1, v) * fx) * (1 - fy) + (A(u, v - 1) * (1 - fx) + A(u - 1, v - 1) * fx) * fy : A(u, v)) * color[3] / 255; if (a) { const i = (y * w + x) * 4; data[i] = color[0] * a; data[i + 1] = color[1] * a; data[i + 2] = color[2] * a; data[i + 3] = 255 * a; }
  }
  return {x: x0, y: y0, w, h, data};
}
export function over(to, top) { // top, which is inside of it, over the layer
  for (let y = 0; y < top.h; y++) for (let x = 0; x < top.w; x++) { const i = (y * top.w + x) * 4, a = top.data[i + 3]; if (!a) continue; const j = ((y + top.y - to.y) * to.w + x + top.x - to.x) * 4, k = 1 - a / 255; for (let c = 0; c < 4; c++) to.data[j + c] = top.data[i + c] + to.data[j + c] * k; }
}

// ---- globalCompositeOperation ----
// Porter and Duff: the shares of the source and of the canvas, from the two alphas.
const DUFF = {'source-over': (s, d) => [1, 1 - s], 'source-in': (s, d) => [d, 0], 'source-out': (s, d) => [1 - d, 0], 'source-atop': (s, d) => [d, 1 - s], 'destination-over': (s, d) => [1 - d, 1], 'destination-in': (s, d) => [0, s],
  'destination-out': (s, d) => [0, 1 - s], 'destination-atop': (s, d) => [1 - d, s], xor: (s, d) => [1 - d, 1 - s], copy: () => [1, 0], lighter: () => [1, 1]};
const hard = (b, s) => s <= .5 ? 2 * b * s : 1 - 2 * (1 - b) * (1 - s), dodge = (b, s) => b === 0 ? 0 : s >= 1 ? 1 : Math.min(1, b / (1 - s)), burn = (b, s) => b >= 1 ? 1 : s <= 0 ? 0 : 1 - Math.min(1, (1 - b) / s);
const MIX = {multiply: (b, s) => b * s, screen: (b, s) => b + s - b * s, overlay: (b, s) => hard(s, b), darken: Math.min, lighten: Math.max, 'color-dodge': dodge, 'color-burn': burn, 'hard-light': hard,
  'soft-light': (b, s) => s <= .5 ? b - (1 - 2 * s) * b * (1 - b) : b + (2 * s - 1) * ((b <= .25 ? ((16 * b - 12) * b + 4) * b : Math.sqrt(b)) - b), difference: (b, s) => Math.abs(b - s), exclusion: (b, s) => b + s - 2 * b * s};
const lum = c => .3 * c[0] + .59 * c[1] + .11 * c[2], sat = c => Math.max(...c) - Math.min(...c);
const setLum = (c, l) => { const d = l - lum(c); c = c.map(v => v + d); const m = lum(c), n = Math.min(...c), x = Math.max(...c); if (n < 0) c = c.map(v => m + (v - m) * m / (m - n)); if (x > 1) c = c.map(v => m + (v - m) * (1 - m) / (x - m)); return c; };
const setSat = (c, s) => { const n = Math.min(...c), x = Math.max(...c); return x > n ? c.map(v => (v - n) * s / (x - n)) : [0, 0, 0]; };
const WHOLE = {hue: (b, s) => setLum(setSat(s, sat(b)), lum(b)), saturation: (b, s) => setLum(setSat(b, sat(s)), lum(b)), color: (b, s) => setLum(s, lum(b)), luminosity: (b, s) => setLum(b, lum(s))};
export const operations = new Set([...Object.keys(DUFF), ...Object.keys(MIX), ...Object.keys(WHOLE)]);
/** These change the canvas where nothing is drawn, too. */
export const everywhere = new Set(['source-in', 'source-out', 'destination-in', 'destination-atop', 'copy']);
// layer onto the bitmap {data, width} in the area [x0, y0, x1, y1], where mask ({x, y, w, data 0..1}) lets it.
export function compose(bitmap, layer, op, [x0, y0, x1, y1], mask) {
  const D = bitmap.data, W = bitmap.width, S = layer.data, all = everywhere.has(op), duff = DUFF[op], mix = MIX[op], whole = WHOLE[op];
  if (!all) { x0 = Math.max(x0, layer.x); y0 = Math.max(y0, layer.y); x1 = Math.min(x1, layer.x + layer.w); y1 = Math.min(y1, layer.y + layer.h); }
  for (let y = y0; y < y1; y++) for (let x = x0; x < x1; x++) {
    const lx = x - layer.x, ly = y - layer.y, j = lx < 0 || ly < 0 || lx >= layer.w || ly >= layer.h ? -1 : (ly * layer.w + lx) * 4, sa = j < 0 ? 0 : S[j + 3]; if (!all && !sa) continue;
    const m = mask ? mask.data[(y - mask.y) * mask.w + x - mask.x] : 1; if (!(m > 0)) continue; const i = (y * W + x) * 4, a = sa / 255, b = D[i + 3] / 255; let r, g, l, o;
    const sr = j < 0 ? 0 : S[j], sg = j < 0 ? 0 : S[j + 1], sb = j < 0 ? 0 : S[j + 2];
    if (duff) { const [p, q] = duff(a, b); r = sr * p + D[i] * q; g = sg * p + D[i + 1] * q; l = sb * p + D[i + 2] * q; o = sa * p + D[i + 3] * q; }
    else {
      const one = (s, d, v) => s * (1 - b) + d * (1 - a) + 255 * a * b * v; o = sa + D[i + 3] * (1 - a); if (!b) { r = sr; g = sg; l = sb; }
      else if (mix) { const f = (s, d) => one(s, d, mix(Math.min(1, d / 255 / b), Math.min(1, s / 255 / a))); r = f(sr, D[i]); g = f(sg, D[i + 1]); l = f(sb, D[i + 2]); }
      else { const v = whole([D[i], D[i + 1], D[i + 2]].map(v => Math.min(1, v / 255 / b)), [sr, sg, sb].map(v => Math.min(1, v / 255 / a))); r = one(sr, D[i], v[0]); g = one(sg, D[i + 1], v[1]); l = one(sb, D[i + 2], v[2]); }
    }
    if (m < 1) { const n = 1 - m; r = r * m + D[i] * n; g = g * m + D[i + 1] * n; l = l * m + D[i + 2] * n; o = o * m + D[i + 3] * n; }
    D[i] = r; D[i + 1] = g; D[i + 2] = l; D[i + 3] = o;
  }
}
