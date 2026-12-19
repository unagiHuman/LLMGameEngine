// J20: small pure-JS benchmarks (no three.js, no WebGL) run unchanged in the engine's V8 (libnode), node.exe and Chrome.
// Each case is the shape of work three.js does per object per frame (written here from scratch, not copied):
// property reads/writes, 16-number matrix products in plain arrays, trig, closures and polymorphic calls, short-lived
// objects, a comparator sort, typed-array writes. Result: per case the median ms of `rounds` timed rounds after warm-up.
(function (root) {
  'use strict';
  const now = typeof performance !== 'undefined' ? () => performance.now() : () => Date.now();
  let sink = 0;

  function makeVec(n) { const a = []; for (let i = 0; i < n; i++) a.push({ x: i * 0.5, y: i * 0.25, z: i * 0.125 }); return a; }
  const vecs = makeVec(10000);
  function props() { // read three numbers, write three (Vector3.add-like)
    let s = 0;
    for (let r = 0; r < 20; r++) for (let i = 0; i < vecs.length; i++) { const v = vecs[i]; v.x = v.x * 0.999 + v.y * 0.001; v.y = v.y + 0.5; v.z = v.z - 0.5; s += v.x; }
    sink += s;
  }

  function mat() { const m = new Array(16); for (let i = 0; i < 16; i++) m[i] = i === 0 || i === 5 || i === 10 || i === 15 ? 1 : 0; return m; }
  function mul(out, a, b) { // column-major 4x4 product on plain arrays (as a Matrix4.elements is)
    const a0 = a[0], a1 = a[1], a2 = a[2], a3 = a[3], a4 = a[4], a5 = a[5], a6 = a[6], a7 = a[7],
      a8 = a[8], a9 = a[9], a10 = a[10], a11 = a[11], a12 = a[12], a13 = a[13], a14 = a[14], a15 = a[15];
    for (let c = 0; c < 4; c++) {
      const b0 = b[c * 4], b1 = b[c * 4 + 1], b2 = b[c * 4 + 2], b3 = b[c * 4 + 3];
      out[c * 4] = a0 * b0 + a4 * b1 + a8 * b2 + a12 * b3;
      out[c * 4 + 1] = a1 * b0 + a5 * b1 + a9 * b2 + a13 * b3;
      out[c * 4 + 2] = a2 * b0 + a6 * b1 + a10 * b2 + a14 * b3;
      out[c * 4 + 3] = a3 * b0 + a7 * b1 + a11 * b2 + a15 * b3;
    }
    return out;
  }
  class M { constructor() { this.e = mat(); } }
  const mats = []; for (let i = 0; i < 10000; i++) { const m = new M(); m.e[12] = i; mats.push(m); }
  const view = mat(); view[13] = 2; const tmp = mat();
  function matmul() { // per object: modelView = view * world, then a normal-matrix-like 3x3 copy
    let s = 0;
    for (let r = 0; r < 4; r++) for (let i = 0; i < mats.length; i++) { const o = mul(tmp, view, mats[i].e); s += o[12] + o[0] + o[5] + o[10]; }
    sink += s;
  }

  const angles = new Float64Array(10000); for (let i = 0; i < angles.length; i++) angles[i] = i * 0.001;
  function trig() { // a rotation matrix from three angles (Euler -> matrix shape)
    let s = 0;
    for (let r = 0; r < 4; r++) for (let i = 0; i < angles.length; i++) {
      const x = angles[i], y = x * 0.7, z = x * 0.3;
      const a = Math.cos(x), b = Math.sin(x), c = Math.cos(y), d = Math.sin(y), e = Math.cos(z), f = Math.sin(z);
      s += c * e + a * f + b * d * e - a * d * f + b * c;
    }
    sink += s;
  }

  class Shape { area() { return 0; } }
  class Box extends Shape { constructor(s) { super(); this.s = s; } area() { return this.s * this.s; } }
  class Ball extends Shape { constructor(r) { super(); this.r = r; } area() { return 3.14159 * this.r * this.r; } }
  class Tube extends Shape { constructor(r, h) { super(); this.r = r; this.h = h; } area() { return 6.28318 * this.r * this.h; } }
  class Ring extends Shape { constructor(a, b) { super(); this.a = a; this.b = b; } area() { return 9.8696 * this.a * this.b; } }
  const shapes = []; for (let i = 0; i < 10000; i++) { const k = i & 3; shapes.push(k === 0 ? new Box(i) : k === 1 ? new Ball(i) : k === 2 ? new Tube(i, 2) : new Ring(i, 3)); }
  function poly() { // a call site that sees 4 classes (render-item / material shape)
    let s = 0;
    for (let r = 0; r < 10; r++) for (let i = 0; i < shapes.length; i++) s += shapes[i].area();
    sink += s;
  }

  function closures() { // forEach with closures, a callback per item
    let s = 0;
    for (let r = 0; r < 10; r++) { vecs.forEach(v => { s += v.x; }); s += vecs.reduce((a, v) => a + v.y, 0); }
    sink += s;
  }

  function alloc() { // short-lived objects (temporary vectors and render items)
    let s = 0;
    for (let r = 0; r < 4; r++) for (let i = 0; i < 10000; i++) { const o = { id: i, z: i * 0.5, group: null, material: r, geometry: i & 7, pos: [i, r, 0] }; s += o.z + o.pos[0]; }
    sink += s;
  }

  const items = []; for (let i = 0; i < 10000; i++) items.push({ id: i, z: ((i * 7919) % 10007) * 0.01, program: i % 3, material: i % 8, renderOrder: 0, groupOrder: 0 });
  function cmp(a, b) {
    if (a.groupOrder !== b.groupOrder) return a.groupOrder - b.groupOrder;
    if (a.renderOrder !== b.renderOrder) return a.renderOrder - b.renderOrder;
    if (a.material !== b.material) return a.material - b.material;
    if (a.z !== b.z) return a.z - b.z;
    return a.id - b.id;
  }
  function sort() { // render list sort with a comparator
    const c = items.slice(); for (let i = c.length - 1; i > 0; i -= 3) { const j = (i * 31) % c.length; const t = c[i]; c[i] = c[j]; c[j] = t; }
    c.sort(cmp); sink += c[0].id;
  }

  const ring = new Int32Array(1 << 18); const f32 = new Float32Array(ring.buffer);
  function words() { // command words into a typed array (the gl shim's ring writes)
    let p = 0;
    for (let r = 0; r < 4; r++) { p = 0; for (let i = 0; i < 10000; i++) { ring[p++] = 7; ring[p++] = i; for (let k = 0; k < 16; k++) f32[p++] = k * 0.5 + i; ring[p++] = 3; } }
    sink += ring[p - 1];
  }

  const cases = { props, matmul, trig, poly, closures, alloc, sort, words };
  function run(opts) {
    opts = opts || {};
    const rounds = opts.rounds || 30, warm = opts.warm || 30, only = opts.only;
    const out = { cases: {} };
    for (const name of Object.keys(cases)) {
      if (only && only.indexOf(name) < 0) continue;
      const f = cases[name];
      for (let i = 0; i < warm; i++) f();
      const t = [];
      for (let i = 0; i < rounds; i++) { const a = now(); f(); t.push(now() - a); }
      t.sort((a, b) => a - b);
      out.cases[name] = { median: +t[t.length >> 1].toFixed(4), min: +t[0].toFixed(4) };
    }
    out.sum = +Object.values(out.cases).reduce((a, c) => a + c.median, 0).toFixed(3);
    out.sink = sink;
    return out;
  }
  root.j20Bench = run;
  if (typeof module !== 'undefined' && module.exports) module.exports = run;
})(typeof globalThis !== 'undefined' ? globalThis : this);
