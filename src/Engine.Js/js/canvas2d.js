// Engine.Js (J4): a CanvasRenderingContext2D subset drawn on the CPU. The bitmap is 8-bit sRGB RGBA, premultiplied
// like a browser's canvas; WebGL receives it un-premultiplied (__pixels), as browsers hand a canvas to texImage2D.
// The subset: save/restore, translate, beginPath/moveTo/lineTo/quadraticCurveTo/rect/closePath, fill (nonzero),
// stroke (butt caps; one segment per subpath), clip (a rectangle on whole pixels), fillStyle/strokeStyle as
// 'rgb(r,g,b)' / 'rgba(r,g,b,a)' / '#rrggbb', lineWidth, globalAlpha. Coverage is the exact area of each pixel
// (one antialiasing method; browsers differ from each other here). Anything else stops with its name.
const SUBSET = 'is not in the Engine.Js Canvas 2D subset';

function parseColor(s) {
  if (typeof s !== 'string') throw Error('Canvas 2D style ' + typeof s + ' ' + SUBSET + ' (colors only)');
  let m = /^rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)\s*(?:,\s*([\d.]+)\s*)?\)$/.exec(s);
  if (m) return [clamp8(+m[1]), clamp8(+m[2]), clamp8(+m[3]), m[4] === undefined ? 1 : Math.min(1, Math.max(0, +m[4]))];
  m = /^#([0-9a-f]{6})$/i.exec(s);
  if (m) { const v = parseInt(m[1], 16); return [v >> 16, (v >> 8) & 255, v & 255, 1]; }
  throw Error('Canvas 2D color "' + s + '" ' + SUBSET);
}
const clamp8 = v => Math.max(0, Math.min(255, Math.round(v)));
const hex = c => '#' + c.slice(0, 3).map(v => v.toString(16).padStart(2, '0')).join('');

export class Context2D {
  constructor(canvas) {
    this.canvas = canvas;
    this._state = {tx: 0, ty: 0, fill: [0, 0, 0, 1], stroke: [0, 0, 0, 1], lineWidth: 1, alpha: 1, clip: null};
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
  _resize() { // a new bitmap (transparent black) and a reset state, as setting canvas.width/height does
    this.width = this.canvas.width; this.height = this.canvas.height;
    this.data = new Uint8ClampedArray(this.width * this.height * 4);
    this._state = {tx: 0, ty: 0, fill: [0, 0, 0, 1], stroke: [0, 0, 0, 1], lineWidth: 1, alpha: 1, clip: null};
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
  get lineCap() { return 'butt'; }
  set lineCap(v) { if (v !== 'butt') throw Error('Canvas 2D lineCap ' + v + ' ' + SUBSET); }
  get lineJoin() { return 'miter'; }
  set lineJoin(v) { if (v !== 'miter') throw Error('Canvas 2D lineJoin ' + v + ' ' + SUBSET); }
  get globalCompositeOperation() { return 'source-over'; }
  set globalCompositeOperation(v) { if (v !== 'source-over') throw Error('Canvas 2D globalCompositeOperation ' + v + ' ' + SUBSET); }
  save() { this._count('save'); this._stack.push({...this._state}); }
  restore() { this._count('restore'); if (this._stack.length) this._state = this._stack.pop(); }
  translate(x, y) { this._count('translate'); this._state.tx += x; this._state.ty += y; }
  beginPath() { this._count('beginPath'); this._path = []; }
  moveTo(x, y) { this._count('moveTo'); this._path.push({pts: [x + this._state.tx, y + this._state.ty], closed: false}); }
  _last() { if (!this._path.length) this.moveTo(0, 0); return this._path[this._path.length - 1]; }
  lineTo(x, y) {
    this._count('lineTo');
    if (!this._path.length) { this.moveTo(x, y); return; }
    this._last().pts.push(x + this._state.tx, y + this._state.ty);
  }
  quadraticCurveTo(cx, cy, x, y) {
    this._count('quadraticCurveTo');
    if (!this._path.length) this.moveTo(cx, cy);
    const s = this._last().pts, x0 = s[s.length - 2], y0 = s[s.length - 1];
    cx += this._state.tx; cy += this._state.ty; x += this._state.tx; y += this._state.ty;
    // Chord error of n segments is |p0 - 2c + p2| / (8 n^2): keep it under 0.05 pixel.
    const dd = Math.hypot(x0 - 2 * cx + x, y0 - 2 * cy + y), n = Math.max(1, Math.ceil(Math.sqrt(dd / 0.4)));
    for (let k = 1; k <= n; k++) {
      const t = k / n, u = 1 - t;
      s.push(u * u * x0 + 2 * u * t * cx + t * t * x, u * u * y0 + 2 * u * t * cy + t * t * y);
    }
  }
  closePath() { this._count('closePath'); if (this._path.length) { const l = this._last(); l.closed = true; this._path.push({pts: [l.pts[0], l.pts[1]], closed: false}); } }
  rect(x, y, w, h) {
    this._count('rect');
    x += this._state.tx; y += this._state.ty;
    this._path.push({pts: [x, y, x + w, y, x + w, y + h, x, y + h], closed: true, rect: [x, y, w, h]});
    this._path.push({pts: [x, y], closed: false});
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
    const half = this._state.lineWidth / 2, polys = [];
    for (const s of this._path) {
      const p = s.pts, segs = (p.length >> 1) - 1 + (s.closed ? 1 : 0);
      if (segs < 1) continue;
      if (segs > 1) throw Error('Canvas 2D stroke() of a subpath with joins ' + SUBSET);
      const [x0, y0, x1, y1] = p, len = Math.hypot(x1 - x0, y1 - y0);
      if (len === 0) continue; // zero-length segment with butt caps draws nothing
      const nx = -(y1 - y0) / len * half, ny = (x1 - x0) / len * half;
      polys.push([x0 + nx, y0 + ny, x1 + nx, y1 + ny, x1 - nx, y1 - ny, x0 - nx, y0 - ny]);
    }
    if (polys.length) this._paint(polys, this._state.stroke);
  }
  // Exact-area coverage (signed area accumulation per row, then |winding| clamped to 1 = nonzero for these shapes),
  // composited source-over into the premultiplied 8-bit bitmap.
  _paint(polys, color) {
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
    const r = color[0], g = color[1], b = color[2];
    const rx0 = Math.max(bx, cx0), rx1 = Math.min(bx + bw, cx1), ry0 = Math.max(by, cy0), ry1 = Math.min(by + bh, cy1);
    for (let y = by; y < ry1; y++) {
      let acc = 0, row = (y - by) * bw;
      for (let x = bx; x < rx1; x++) {
        acc += a[row + x - bx];
        if (y < ry0 || x < rx0) continue;
        let cov = Math.abs(acc); if (cov > 1) cov = 1;
        cov = Math.round(cov * 255) / 255 * alpha; // 8-bit coverage like a raster backend
        if (cov <= 0) continue;
        const i = (y * W + x) * 4, k = 1 - cov;
        d[i] = r * cov + d[i] * k; d[i + 1] = g * cov + d[i + 1] * k; d[i + 2] = b * cov + d[i + 2] * k; d[i + 3] = 255 * cov + d[i + 3] * k;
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
