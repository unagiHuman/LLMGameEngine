// The numbers of js/engine/fracture.js: all loose pieces of one scene, in flat arrays. A piece is a convex body: up to 16 points and 16 planes round it.
// Written in what JavaScript and C# both have (int and bool are said in comments; no Math function but sqrt, abs, min, max), like ragdoll-solve.js.
//   B: the bodies, G: their points and H: their planes, as they lie in the body; T: triangles of the level near them; K: where something touches in this frame.
const BODY = 56, Q = 3, V = 7, W = 10, IM = 13, IL = 14, IW = 20, BOX = 26, FLOOR = 32, RADIUS = 36, CALM = 37, WAS = 38, HIT = 45, STATE = 46, POINTS = 47, PLANES = 49, AGE = 51, HITAT = 52;   // at 0: place; POINTS, PLANES: first and how many
const GONE = 0, AWAKE = 1, ASLEEP = 2, HELD = 3, MOST = 16;
const TRIANGLE = 15, BLOCK = 16, TOUCH = 32;   // T: a, b, c, normal, and how it moves. K at 0, 1: its bodies (-1: the level), 2: normal, 5: arm of a, 8: arm of b, 11: gap, 12: pressed, 13, 14: held sideways, 15: tangent, 18: tangent, 21, 22, 23: how light it is each way, 24: how fast it came, 25: which touch it is, 26: how the level moves there
const STEP = 1.0 / 240.0, FRICTION = 0.6, SLOP = 0.002;
const toInt = v => v | 0;

export {BODY, Q, V, W, IM, IL, BOX, FLOOR, RADIUS, CALM, WAS, HIT, STATE, POINTS, PLANES, AGE, HITAT, GONE, AWAKE, ASLEEP, HELD, MOST, TRIANGLE, STEP};
export class FractureSolve {
  constructor() {
    this.bodies = 0; this.B = new Float64Array(0); this.G = new Float64Array(0); this.H = new Float64Array(0); this.GW = new Float64Array(0); this.HW = new Float64Array(0); this.T = new Float64Array(0); this.TB = new Float64Array(0); this.count = 0;
    this.K = new Float64Array(256 * TOUCH); this.touches = 0; this.keys = new Float64Array(1024); this.force = new Float64Array(3 * 1024); this.order = new Int32Array(0); this.listed = 0; this.gravity = 9.8; this.low = new Int32Array(64); this.gaps = new Float64Array(64); this.x = 0; this.y = 0; this.z = 0; this.s = 0; this.t = 0; this.mx = 0; this.my = 0; this.mz = 0; this.swift = 0;
  }
  /** Room for so many bodies; those that are there stay. */
  room(/*int*/ bodies) {
    const /*int*/ had = this.B.length / BODY; if (bodies <= had) return; const grow = (old, n) => { const a = new Float64Array(n); a.set(old); return a; };
    this.B = grow(this.B, bodies * BODY); this.G = grow(this.G, bodies * MOST * 3); this.H = grow(this.H, bodies * MOST * 4); this.GW = new Float64Array(this.G.length); this.HW = new Float64Array(this.H.length); const o = new Int32Array(bodies); o.set(this.order); this.order = o;
  }
  triangles(/*int*/ count) { this.count = count; if (this.T.length < count * TRIANGLE) { this.T = new Float64Array(2 * count * TRIANGLE); this.TB = new Float64Array((2 * count / BLOCK + 2) * 6); } return this.T; }
  table(/*int*/ size) { this.keys = new Float64Array(size); this.force = new Float64Array(3 * size); }
  more() { const k = new Float64Array(this.K.length * 2); k.set(this.K); this.K = k; }

  // ---- shared
  /** After other triangles: the boxes round every 16 of them. */
  blocks() {
    const /*double[]*/ T = this.T, TB = this.TB;
    for (let /*int*/ b = 0; b * BLOCK < this.count; b++) { const /*int*/ o = b * 6, end = Math.min(this.count, (b + 1) * BLOCK); for (let /*int*/ k = 0; k < 3; k++) { TB[o + k] = 1e30; TB[o + 3 + k] = -1e30; } for (let /*int*/ t = b * BLOCK; t < end; t++) for (let /*int*/ k = 0; k < 9; k++) { const v = T[t * TRIANGLE + k]; const /*int*/ a = o + k % 3; TB[a] = Math.min(TB[a], v); TB[a + 3] = Math.max(TB[a + 3], v); } }
  }
  /** Points, planes, box and inertia of a body as it lies in the world now; the box with what it may do within `span` seconds. */
  place(/*int*/ i, span) {
    const /*double[]*/ B = this.B, G = this.G, H = this.H, GW = this.GW, HW = this.HW; const /*int*/ o = i * BODY; const px = B[o], py = B[o + 1], pz = B[o + 2], qx = B[o + Q], qy = B[o + Q + 1], qz = B[o + Q + 2], qw = B[o + Q + 3];
    const a = 1.0 - 2.0 * (qy * qy + qz * qz), b = 2.0 * (qx * qy - qz * qw), c = 2.0 * (qx * qz + qy * qw), d = 2.0 * (qx * qy + qz * qw), e = 1.0 - 2.0 * (qx * qx + qz * qz), f = 2.0 * (qy * qz - qx * qw), g = 2.0 * (qx * qz - qy * qw), h = 2.0 * (qy * qz + qx * qw), l = 1.0 - 2.0 * (qx * qx + qy * qy);
    let x0 = 1e30, y0 = 1e30, z0 = 1e30, x1 = -1e30, y1 = -1e30, z1 = -1e30; const /*int*/ p0 = toInt(B[o + POINTS]) * 3, p1 = p0 + toInt(B[o + POINTS + 1]) * 3;
    for (let /*int*/ p = p0; p < p1; p += 3) { const x = G[p], y = G[p + 1], z = G[p + 2], wx = a * x + b * y + c * z + px, wy = d * x + e * y + f * z + py, wz = g * x + h * y + l * z + pz; GW[p] = wx; GW[p + 1] = wy; GW[p + 2] = wz; x0 = Math.min(x0, wx); x1 = Math.max(x1, wx); y0 = Math.min(y0, wy); y1 = Math.max(y1, wy); z0 = Math.min(z0, wz); z1 = Math.max(z1, wz); }
    const /*int*/ n0 = toInt(B[o + PLANES]) * 4, n1 = n0 + toInt(B[o + PLANES + 1]) * 4;
    for (let /*int*/ n = n0; n < n1; n += 4) { const x = H[n], y = H[n + 1], z = H[n + 2], wx = a * x + b * y + c * z, wy = d * x + e * y + f * z, wz = g * x + h * y + l * z; HW[n] = wx; HW[n + 1] = wy; HW[n + 2] = wz; HW[n + 3] = H[n + 3] + wx * px + wy * py + wz * pz; }
    const m = 0.01 + (Math.sqrt(B[o + V] * B[o + V] + B[o + V + 1] * B[o + V + 1] + B[o + V + 2] * B[o + V + 2]) + this.gravity * span + Math.sqrt(B[o + W] * B[o + W] + B[o + W + 1] * B[o + W + 1] + B[o + W + 2] * B[o + W + 2]) * B[o + RADIUS]) * span;
    B[o + BOX] = x0 - m; B[o + BOX + 1] = y0 - m; B[o + BOX + 2] = z0 - m; B[o + BOX + 3] = x1 + m; B[o + BOX + 4] = y1 + m; B[o + BOX + 5] = z1 + m;
    const xx = B[o + IL], yy = B[o + IL + 1], zz = B[o + IL + 2], xy = B[o + IL + 3], xz = B[o + IL + 4], yz = B[o + IL + 5];   // R I Rt
    const r0 = a * xx + b * xy + c * xz, r1 = a * xy + b * yy + c * yz, r2 = a * xz + b * yz + c * zz, s0 = d * xx + e * xy + f * xz, s1 = d * xy + e * yy + f * yz, s2 = d * xz + e * yz + f * zz, t0 = g * xx + h * xy + l * xz, t1 = g * xy + h * yy + l * yz, t2 = g * xz + h * yz + l * zz;
    B[o + IW] = r0 * a + r1 * b + r2 * c; B[o + IW + 1] = s0 * d + s1 * e + s2 * f; B[o + IW + 2] = t0 * g + t1 * h + t2 * l; B[o + IW + 3] = r0 * d + r1 * e + r2 * f; B[o + IW + 4] = r0 * g + r1 * h + r2 * l; B[o + IW + 5] = s0 * g + s1 * h + s2 * l;
  }
  /** The inverse inertia times a vector: x, y, z. */
  light(/*int*/ o, x, y, z) { const /*double[]*/ B = this.B; const /*int*/ i = o + IW; this.x = B[i] * x + B[i + 3] * y + B[i + 4] * z; this.y = B[i + 3] * x + B[i + 1] * y + B[i + 5] * z; this.z = B[i + 4] * x + B[i + 5] * y + B[i + 2] * z; }
  /** How far a blow at that arm along n moves the body: 0 for what does not move. */
  /*double*/ give(/*int*/ o, rx, ry, rz, nx, ny, nz) { if (o < 0 || this.B[o + STATE] !== AWAKE) return 0.0; const cx = ry * nz - rz * ny, cy = rz * nx - rx * nz, cz = rx * ny - ry * nx; this.light(o, cx, cy, cz); return this.B[o + IM] + cx * this.x + cy * this.y + cz * this.z; }
  /** At (x, y, z) body a (and b, or the level: -1) touch, or will: n points from b to a. */
  add(/*int*/ a, /*int*/ b, x, y, z, nx, ny, nz, gap, which) {
    if ((this.touches + 1) * TOUCH > this.K.length) this.more(); const /*double[]*/ B = this.B, K = this.K; const /*int*/ k = this.touches * TOUCH; this.touches += 1; const rx = x - B[a], ry = y - B[a + 1], rz = z - B[a + 2]; let sx = 0.0, sy = 0.0, sz = 0.0; if (b >= 0) { sx = x - B[b]; sy = y - B[b + 1]; sz = z - B[b + 2]; }
    let ux = 0.0, uy = 0.0, uz = 0.0; if (Math.abs(nx) < 0.6) { const l = 1.0 / Math.sqrt(ny * ny + nz * nz); uy = nz * l; uz = -ny * l; } else { const l = 1.0 / Math.sqrt(nx * nx + ny * ny); ux = -ny * l; uy = nx * l; } const wx = ny * uz - nz * uy, wy = nz * ux - nx * uz, wz = nx * uy - ny * ux;
    K[k] = a; K[k + 1] = b; K[k + 2] = nx; K[k + 3] = ny; K[k + 4] = nz; K[k + 5] = rx; K[k + 6] = ry; K[k + 7] = rz; K[k + 8] = sx; K[k + 9] = sy; K[k + 10] = sz; K[k + 11] = gap; K[k + 26] = this.mx; K[k + 27] = this.my; K[k + 28] = this.mz; K[k + 12] = 0.0; K[k + 13] = 0.0; K[k + 14] = 0.0; K[k + 15] = ux; K[k + 16] = uy; K[k + 17] = uz; K[k + 18] = wx; K[k + 19] = wy; K[k + 20] = wz;
    K[k + 25] = (which * 1048576.0 + (b < 0 ? 0 : b / BODY + 1)) * 2.0 + 1.0;
  }
  /** When all touches are known, and who is awake: how light the two are there, and the force of the last frame. */
  prepare() {
    const /*double[]*/ B = this.B, K = this.K, keys = this.keys, force = this.force; const /*int*/ last = this.touches * TOUCH, mask = keys.length - 1;
    for (let /*int*/ k = 0; k < last; k += TOUCH) {
      const /*int*/ a = toInt(K[k]), b = toInt(K[k + 1]); const rx = K[k + 5], ry = K[k + 6], rz = K[k + 7], sx = K[k + 8], sy = K[k + 9], sz = K[k + 10]; for (let /*int*/ j = 0; j < 3; j++) { const /*int*/ d = j === 0 ? k + 2 : k + 12 + 3 * j; const x = K[d], y = K[d + 1], z = K[d + 2]; K[k + 21 + j] = 1.0 / (this.give(a, rx, ry, rz, x, y, z) + this.give(b, sx, sy, sz, x, y, z)); }
      K[k + 24] = this.speed(k, 2); const key = K[k + 25]; let /*int*/ h = this.spot(key, mask); while (keys[h] !== 0 && keys[h] !== key) h = (h + 1) & mask; if (keys[h] === key) for (let /*int*/ j = 0; j < 3; j++) K[k + 12 + j] = force[3 * h + j];
    }
  }
  /*int*/ spot(key, /*int*/ mask) { const v = key * 0.6180339887498949; return toInt((v - Math.floor(v)) * mask); }
  keep() {
    const /*double[]*/ K = this.K; const /*int*/ last = this.touches * TOUCH; if (this.keys.length < 3 * this.touches) this.table(this.keys.length * 4); const /*double[]*/ keys = this.keys, force = this.force; const /*int*/ mask = keys.length - 1; for (let /*int*/ h = 0; h < keys.length; h++) keys[h] = 0.0;
    for (let /*int*/ k = 0; k < last; k += TOUCH) if (K[k + 12] > 0) { const key = K[k + 25]; let /*int*/ h = this.spot(key, mask); while (keys[h] !== 0 && keys[h] !== key) h = (h + 1) & mask; keys[h] = key; for (let /*int*/ j = 0; j < 3; j++) force[3 * h + j] = K[k + 12 + j]; }
  }
  /** How fast the two leave each other there, along the direction that stands at `at`. */
  /*double*/ speed(/*int*/ k, /*int*/ at) {
    const /*double[]*/ B = this.B, K = this.K; const /*int*/ a = toInt(K[k]), b = toInt(K[k + 1]); const nx = K[k + at], ny = K[k + at + 1], nz = K[k + at + 2]; let rx = K[k + 5], ry = K[k + 6], rz = K[k + 7], wx = B[a + W], wy = B[a + W + 1], wz = B[a + W + 2], v = (B[a + V] + wy * rz - wz * ry) * nx + (B[a + V + 1] + wz * rx - wx * rz) * ny + (B[a + V + 2] + wx * ry - wy * rx) * nz;
    if (b >= 0) { rx = K[k + 8]; ry = K[k + 9]; rz = K[k + 10]; wx = B[b + W]; wy = B[b + W + 1]; wz = B[b + W + 2]; v -= (B[b + V] + wy * rz - wz * ry) * nx + (B[b + V + 1] + wz * rx - wx * rz) * ny + (B[b + V + 2] + wx * ry - wy * rx) * nz; } else v -= K[k + 26] * nx + K[k + 27] * ny + K[k + 28] * nz; return v;
  }
  blow(/*int*/ k, /*int*/ at, l) {
    const /*double[]*/ B = this.B, K = this.K; const /*int*/ a = toInt(K[k]), b = toInt(K[k + 1]); const nx = K[k + at] * l, ny = K[k + at + 1] * l, nz = K[k + at + 2] * l;
    if (B[a + STATE] === AWAKE) { const rx = K[k + 5], ry = K[k + 6], rz = K[k + 7], m = B[a + IM]; B[a + V] += nx * m; B[a + V + 1] += ny * m; B[a + V + 2] += nz * m; this.light(a, ry * nz - rz * ny, rz * nx - rx * nz, rx * ny - ry * nx); B[a + W] += this.x; B[a + W + 1] += this.y; B[a + W + 2] += this.z; }
    if (b >= 0 && B[b + STATE] === AWAKE) { const rx = K[k + 8], ry = K[k + 9], rz = K[k + 10], m = B[b + IM]; B[b + V] -= nx * m; B[b + V + 1] -= ny * m; B[b + V + 2] -= nz * m; this.light(b, ry * nz - rz * ny, rz * nx - rx * nz, rx * ny - ry * nx); B[b + W] -= this.x; B[b + W + 1] -= this.y; B[b + W + 2] -= this.z; }
  }

  // ---- what touches
  /** A body on the plane under it. */
  onFloor(/*int*/ i, reach) {
    const /*double[]*/ B = this.B, GW = this.GW; const /*int*/ o = i * BODY; const nx = B[o + FLOOR], ny = B[o + FLOOR + 1], nz = B[o + FLOOR + 2], d = B[o + FLOOR + 3]; const /*int*/ p0 = toInt(B[o + POINTS]) * 3, p1 = p0 + toInt(B[o + POINTS + 1]) * 3;
    for (let /*int*/ p = p0; p < p1; p += 3) { const gap = GW[p] * nx + GW[p + 1] * ny + GW[p + 2] * nz - d; if (gap < reach) this.add(o, -1, GW[p], GW[p + 1], GW[p + 2], nx, ny, nz, gap, p * 9 + 1); }
  }
  /** A body on a triangle of the level: its points over it, its edges over the triangle's, the triangle's corners under it. */
  onTriangle(/*int*/ i, /*int*/ t, reach) {
    const /*double[]*/ B = this.B, GW = this.GW, HW = this.HW, T = this.T, gaps = this.gaps; const /*int[]*/ low = this.low; const /*int*/ o = i * BODY; const nx = T[t + 9], ny = T[t + 10], nz = T[t + 11], d = T[t] * nx + T[t + 1] * ny + T[t + 2] * nz; if (B[o] * nx + B[o + 1] * ny + B[o + 2] * nz - d < -0.01) return;   // it lies behind it
    const /*int*/ p0 = toInt(B[o + POINTS]) * 3, p1 = p0 + toInt(B[o + POINTS + 1]) * 3; const deep = -0.05 - reach; let /*int*/ n = 0, found = 0; let least = 1e30;
    for (let /*int*/ p = p0; p < p1; p += 3) { const gap = GW[p] * nx + GW[p + 1] * ny + GW[p + 2] * nz - d; least = Math.min(least, gap); if (gap < reach) { low[n] = p; gaps[n] = gap; n += 1; } } if (n === 0) return;
    for (let /*int*/ k = 0; k < n; k++) { const /*int*/ p = low[k]; if (gaps[k] > deep && this.over(t, GW[p], GW[p + 1], GW[p + 2], nx, ny, nz)) { this.add(o, -1, GW[p], GW[p + 1], GW[p + 2], nx, ny, nz, gaps[k], p * 9 + 1); found += 1; } }
    if (found >= 3) return;
    for (let /*int*/ e = 0; e < 9; e += 3) {   // the corners of the triangle: how far below it does the body begin?
      const x = T[t + e], y = T[t + e + 1], z = T[t + e + 2]; if (x < B[o + BOX] || x > B[o + BOX + 3] || y < B[o + BOX + 1] || y > B[o + BOX + 4] || z < B[o + BOX + 2] || z > B[o + BOX + 5]) continue; const gap = this.under(o, x, y, z, nx, ny, nz); if (gap > deep && gap < reach) { this.add(o, -1, x, y, z, nx, ny, nz, gap, (p0 + e / 3) * 9 + 2); found += 1; }
    }
    if (found >= 2 || n < 2) return;
    for (let /*int*/ a = 0; a < n && a < 6; a++) for (let /*int*/ b = a + 1; b < n && b < 6; b++) {
      const /*int*/ p = low[a], q = low[b]; let from = 0.0, to = 1.0; const ux = GW[q] - GW[p], uy = GW[q + 1] - GW[p + 1], uz = GW[q + 2] - GW[p + 2];
      for (let /*int*/ e = 0; e < 9 && from < to; e += 3) { const /*int*/ f = e === 6 ? 0 : e + 3; const ex = T[t + f] - T[t + e], ey = T[t + f + 1] - T[t + e + 1], ez = T[t + f + 2] - T[t + e + 2], mx = ny * ez - nz * ey, my = nz * ex - nx * ez, mz = nx * ey - ny * ex, s = (GW[p] - T[t + e]) * mx + (GW[p + 1] - T[t + e + 1]) * my + (GW[p + 2] - T[t + e + 2]) * mz, v = ux * mx + uy * my + uz * mz; if (Math.abs(v) < 1e-12) { if (s < 0) to = -1.0; } else if (v > 0) from = Math.max(from, -s / v); else to = Math.min(to, -s / v); }
      if (to - from < 1e-6 || from <= 0 && to >= 1) continue; const gp = gaps[a] + (gaps[b] - gaps[a]) * from, gq = gaps[a] + (gaps[b] - gaps[a]) * to; if (gp > deep) this.add(o, -1, GW[p] + ux * from, GW[p + 1] + uy * from, GW[p + 2] + uz * from, nx, ny, nz, gp, (p + b) * 9 + 4); if (gq > deep) this.add(o, -1, GW[p] + ux * to, GW[p + 1] + uy * to, GW[p + 2] + uz * to, nx, ny, nz, gq, (p + b) * 9 + 5);
    }
  }
  /*bool*/ over(/*int*/ t, x, y, z, nx, ny, nz) {
    const /*double[]*/ T = this.T; for (let /*int*/ e = 0; e < 9; e += 3) { const /*int*/ f = e === 6 ? 0 : e + 3; const ex = T[t + f] - T[t + e], ey = T[t + f + 1] - T[t + e + 1], ez = T[t + f + 2] - T[t + e + 2]; if ((ny * ez - nz * ey) * (x - T[t + e]) + (nz * ex - nx * ez) * (y - T[t + e + 1]) + (nx * ey - ny * ex) * (z - T[t + e + 2]) < -1e-9) return false; } return true;
  }
  /** From that place along n: how far to where the body begins (below 0: it lies within). 1e30: it passes it by. */
  /*double*/ under(/*int*/ o, x, y, z, nx, ny, nz) {
    const /*double[]*/ HW = this.HW; const /*int*/ n0 = toInt(this.B[o + PLANES]) * 4, n1 = n0 + toInt(this.B[o + PLANES + 1]) * 4; let from = -1e30, to = 1e30;
    for (let /*int*/ n = n0; n < n1; n += 4) { const s = HW[n] * x + HW[n + 1] * y + HW[n + 2] * z - HW[n + 3], v = HW[n] * nx + HW[n + 1] * ny + HW[n + 2] * nz; if (Math.abs(v) < 1e-9) { if (s > 0) return 1e30; } else if (v < 0) from = Math.max(from, -s / v); else to = Math.min(to, -s / v); } return from < to ? from : 1e30;
  }
  /** The plane of a from which b keeps farthest away: s how far, t which. */
  apart(/*int*/ a, /*int*/ b, reach) {
    const /*double[]*/ B = this.B, GW = this.GW, HW = this.HW; const /*int*/ n0 = toInt(B[a + PLANES]) * 4, n1 = n0 + toInt(B[a + PLANES + 1]) * 4, p0 = toInt(B[b + POINTS]) * 3, p1 = p0 + toInt(B[b + POINTS + 1]) * 3; this.s = -1e30; this.t = 0;
    const dx = B[b] - B[a], dy = B[b + 1] - B[a + 1], dz = B[b + 2] - B[a + 2]; let most = -1e30, near = 1e30; let /*int*/ f = n0; for (let /*int*/ m = n0; m < n1; m += 4) { const v = HW[m] * dx + HW[m + 1] * dy + HW[m + 2] * dz; if (v > most) { most = v; f = m; } }
    for (let /*int*/ p = p0; p < p1; p += 3) near = Math.min(near, HW[f] * GW[p] + HW[f + 1] * GW[p + 1] + HW[f + 2] * GW[p + 2]); if (near - HW[f + 3] > reach) { this.s = near - HW[f + 3]; this.t = f; return; }   // the one that looks at it says it mostly
    for (let /*int*/ n = n0; n < n1; n += 4) { const x = HW[n], y = HW[n + 1], z = HW[n + 2]; let least = 1e30; for (let /*int*/ p = p0; p < p1; p += 3) least = Math.min(least, x * GW[p] + y * GW[p + 1] + z * GW[p + 2]); least -= HW[n + 3]; if (least > this.s) { this.s = least; this.t = n; if (least > reach) return; } }
  }
  /*bool*/ far(/*int*/ a, /*int*/ b, reach) { const /*double[]*/ B = this.B; const x = B[a] - B[b], y = B[a + 1] - B[b + 1], z = B[a + 2] - B[b + 2], r = B[a + RADIUS] + B[b + RADIUS] + reach; return x * x + y * y + z * z > r * r; }
  /** Two pieces. */
  meet(/*int*/ a, /*int*/ b, reach) {
    if (this.far(a, b, reach)) return; this.apart(a, b, reach); if (this.s > reach) return; const first = this.s, plane = this.t; this.apart(b, a, reach); if (this.s > reach) return; const /*bool*/ turned = this.s > first + 0.001;
    const /*int*/ r = turned ? b : a, i = turned ? a : b, n = turned ? toInt(this.t) : toInt(plane); const gap0 = turned ? this.s : first; const /*double[]*/ B = this.B, GW = this.GW, HW = this.HW, gaps = this.gaps; const /*int[]*/ low = this.low; const nx = HW[n], ny = HW[n + 1], nz = HW[n + 2], d = HW[n + 3], most = Math.min(reach, gap0 + 0.03 + reach * 0.5), k = turned ? 1.0 : -1.0;   // from b to a
    const /*int*/ p0 = toInt(B[i + POINTS]) * 3, p1 = p0 + toInt(B[i + POINTS + 1]) * 3; let /*int*/ count = 0, found = 0; for (let /*int*/ p = p0; p < p1; p += 3) { const gap = nx * GW[p] + ny * GW[p + 1] + nz * GW[p + 2] - d; if (gap < most) { low[count] = p; gaps[count] = gap; count += 1; } }
    for (let /*int*/ j = 0; j < count; j++) { const /*int*/ p = low[j]; if (this.within(r, n, GW[p], GW[p + 1], GW[p + 2], nx, ny, nz)) { this.add(a, b, GW[p], GW[p + 1], GW[p + 2], nx * k, ny * k, nz * k, gaps[j], p * 9 + 1); found += 1; } } if (found >= 3) return;
    const /*int*/ n0 = toInt(B[r + PLANES]) * 4, n1 = n0 + toInt(B[r + PLANES + 1]) * 4; let /*int*/ best = -1;
    for (let /*int*/ e = 0; e < count && e < 5; e++) for (let /*int*/ f = e + 1; f < count && f < 5; f++) {
      const /*int*/ p = low[e], q = low[f]; let from = 0.0, to = 1.0; const ux = GW[q] - GW[p], uy = GW[q + 1] - GW[p + 1], uz = GW[q + 2] - GW[p + 2];
      for (let /*int*/ m = n0; m < n1 && from < to; m += 4) { if (m === n || HW[m] * nx + HW[m + 1] * ny + HW[m + 2] * nz > 0.99) continue; const s = HW[m] * GW[p] + HW[m + 1] * GW[p + 1] + HW[m + 2] * GW[p + 2] - HW[m + 3], v = HW[m] * ux + HW[m + 1] * uy + HW[m + 2] * uz; if (Math.abs(v) < 1e-12) { if (s > 0) to = -1.0; } else if (v < 0) from = Math.max(from, -s / v); else to = Math.min(to, -s / v); }
      if (to - from < 1e-6 || from <= 0 && to >= 1) continue; best = p; this.add(a, b, GW[p] + ux * from, GW[p + 1] + uy * from, GW[p + 2] + uz * from, nx * k, ny * k, nz * k, gaps[e] + (gaps[f] - gaps[e]) * from, (p + f) * 9 + 4); this.add(a, b, GW[p] + ux * to, GW[p + 1] + uy * to, GW[p + 2] + uz * to, nx * k, ny * k, nz * k, gaps[e] + (gaps[f] - gaps[e]) * to, (p + f) * 9 + 5);
    }
    if (found === 0 && best < 0 && gap0 < 0) for (let /*int*/ j = 0; j < count; j++) if (gaps[j] <= gap0 + 1e-6) { const /*int*/ p = low[j]; this.add(a, b, GW[p], GW[p + 1], GW[p + 2], nx * k, ny * k, nz * k, gap0, p * 9 + 7); return; }   // edge on edge
  }
  /** Is that place over the face n of body r? */
  /*bool*/ within(/*int*/ r, /*int*/ n, x, y, z, nx, ny, nz) {
    const /*double[]*/ HW = this.HW; const /*int*/ n0 = toInt(this.B[r + PLANES]) * 4, n1 = n0 + toInt(this.B[r + PLANES + 1]) * 4; for (let /*int*/ m = n0; m < n1; m += 4) if (m !== n && HW[m] * x + HW[m + 1] * y + HW[m + 2] * z - HW[m + 3] > 0.001 && HW[m] * nx + HW[m + 1] * ny + HW[m + 2] * nz < 0.99) return false; return true;
  }
  wake(/*int*/ o) { const /*double[]*/ B = this.B; if (B[o + STATE] !== ASLEEP) return; B[o + STATE] = AWAKE; B[o + CALM] = 0.0; B[o + AGE] = Math.min(B[o + AGE], 2.0); this.place(o / BODY, STEP); }
  /*double*/ pace(/*int*/ o) { const /*double[]*/ B = this.B; return Math.sqrt(B[o + V] * B[o + V] + B[o + V + 1] * B[o + V + 1] + B[o + V + 2] * B[o + V + 2]) + Math.sqrt(B[o + W] * B[o + W] + B[o + W + 1] * B[o + W + 1] + B[o + W + 2] * B[o + W + 2]) * B[o + RADIUS]; }

  // ---- time
  /** On by so many steps of 1/240 s. What touches is looked for once. */
  run(/*int*/ steps) {
    const /*double[]*/ B = this.B; const /*int[]*/ order = this.order; const span = steps * STEP; this.touches = 0; let /*int*/ n = 0;
    // From left to right: a list that is nearly in order from the last time.
    for (let /*int*/ k = 0; k < this.listed; k++) { const /*int*/ i = order[k]; if (i < this.bodies && B[i * BODY + STATE] !== GONE) { order[n] = i; n += 1; B[i * BODY + HIT] = -1.0; } } for (let /*int*/ i = 0; i < this.bodies; i++) if (B[i * BODY + STATE] !== GONE && B[i * BODY + HIT] >= 0) { order[n] = i; n += 1; } this.listed = n;
    for (let /*int*/ i = 0; i < this.bodies; i++) { B[i * BODY + HIT] = 0.0; if (B[i * BODY + STATE] === AWAKE) this.place(i, span); }
    for (let /*int*/ k = 1; k < n; k++) { const /*int*/ i = order[k]; const x = B[i * BODY + BOX]; let /*int*/ m = k - 1; while (m >= 0 && B[order[m] * BODY + BOX] > x) { order[m + 1] = order[m]; m -= 1; } order[m + 1] = i; }
    // Who bumps into a sleeper wakes it, and it those that lie on it, in the frames to come.
    for (let /*int*/ k = 0; k < n; k++) {
      const /*int*/ a = order[k] * BODY; const x1 = B[a + BOX + 3], y0 = B[a + BOX + 1], y1 = B[a + BOX + 4], z0 = B[a + BOX + 2], z1 = B[a + BOX + 5];
      for (let /*int*/ m = k + 1; m < n; m++) {
        const /*int*/ b = order[m] * BODY; if (B[b + BOX] > x1) break; if (B[b + BOX + 1] > y1 || B[b + BOX + 4] < y0 || B[b + BOX + 2] > z1 || B[b + BOX + 5] < z0) continue; const /*bool*/ one = B[a + STATE] === AWAKE, two = B[b + STATE] === AWAKE; if (!one && !two) continue;
        if (one && B[a + AGE] < 0 && B[b + STATE] === HELD || two && B[b + AGE] < 0 && B[a + STATE] === HELD) continue;   // knocked out just now: past the slanting cuts of what stays
        const pa = one ? this.pace(a) : 0.0, pb = two ? this.pace(b) : 0.0; const /*int*/ had = this.touches; this.meet(a, b, 0.01 + (pa + pb) * span); if (this.touches === had) continue;
        if (!one && pb > 0.15 && B[a + STATE] === ASLEEP) { let least = 1e30; for (let /*int*/ t = had; t < this.touches; t++) least = Math.min(least, this.K[t * TOUCH + 11]); if (least < 0.004 + pb * span) { this.wake(a); this.touches = had; this.meet(a, b, 0.01 + pb * span); } } else if (!two && pa > 0.15 && B[b + STATE] === ASLEEP) { let least = 1e30; for (let /*int*/ t = had; t < this.touches; t++) least = Math.min(least, this.K[t * TOUCH + 11]); if (least < 0.004 + pa * span) { this.wake(b); this.touches = had; this.meet(a, b, 0.01 + pa * span); } }
      }
    }
    const /*double[]*/ TB = this.TB, T = this.T;
    for (let /*int*/ i = 0; i < this.bodies; i++) {
      const /*int*/ o = i * BODY; if (B[o + STATE] !== AWAKE) continue; const reach = 0.01 + this.pace(o) * span; if (B[o + FLOOR] !== 0 || B[o + FLOOR + 1] !== 0 || B[o + FLOOR + 2] !== 0) this.onFloor(i, reach); const x0 = B[o + BOX], y0 = B[o + BOX + 1], z0 = B[o + BOX + 2], x1 = B[o + BOX + 3], y1 = B[o + BOX + 4], z1 = B[o + BOX + 5];
      for (let /*int*/ b = 0; b * BLOCK < this.count; b++) { const /*int*/ q = b * 6; if (TB[q] > x1 + this.swift || TB[q + 3] < x0 - this.swift || TB[q + 1] > y1 + this.swift || TB[q + 4] < y0 - this.swift || TB[q + 2] > z1 + this.swift || TB[q + 5] < z0 - this.swift) continue; const /*int*/ end = Math.min(this.count, (b + 1) * BLOCK); for (let /*int*/ t = b * BLOCK; t < end; t++) if (this.beside(t * TRIANGLE, x0 - this.swift, y0 - this.swift, z0 - this.swift, x1 + this.swift, y1 + this.swift, z1 + this.swift)) { const /*int*/ m = t * TRIANGLE + 12; this.mx = T[m]; this.my = T[m + 1]; this.mz = T[m + 2]; this.onTriangle(i, t * TRIANGLE, reach + Math.sqrt(this.mx * this.mx + this.my * this.my + this.mz * this.mz) * span); this.mx = 0.0; this.my = 0.0; this.mz = 0.0; } }
    }
    this.prepare(); for (let /*int*/ s = 0; s < steps; s++) this.step(); this.keep(); this.rest(span);
  }
  /*bool*/ beside(/*int*/ t, x0, y0, z0, x1, y1, z1) { const /*double[]*/ T = this.T; return Math.min(T[t], Math.min(T[t + 3], T[t + 6])) <= x1 && Math.max(T[t], Math.max(T[t + 3], T[t + 6])) >= x0 && Math.min(T[t + 1], Math.min(T[t + 4], T[t + 7])) <= y1 && Math.max(T[t + 1], Math.max(T[t + 4], T[t + 7])) >= y0 && Math.min(T[t + 2], Math.min(T[t + 5], T[t + 8])) <= z1 && Math.max(T[t + 2], Math.max(T[t + 5], T[t + 8])) >= z0; }
  step() {
    const /*double[]*/ B = this.B, K = this.K; const g = this.gravity * STEP; const /*int*/ end = this.bodies * BODY, last = this.touches * TOUCH;
    for (let /*int*/ o = 0; o < end; o += BODY) if (B[o + STATE] === AWAKE) B[o + V + 1] -= g;
    for (let /*int*/ k = 0; k < last; k += TOUCH) if (K[k + 12] > 0) { this.blow(k, 2, K[k + 12]); this.blow(k, 15, K[k + 13]); this.blow(k, 18, K[k + 14]); }
    this.press(true); for (let /*int*/ k = 0; k < last; k += TOUCH) K[k + 11] += this.speed(k, 2) * STEP;
    for (let /*int*/ o = 0; o < end; o += BODY) if (B[o + STATE] === AWAKE) {
      for (let /*int*/ k = 0; k < 3; k++) B[o + k] += B[o + V + k] * STEP; const h = 0.5 * STEP, x = B[o + W] * h, y = B[o + W + 1] * h, z = B[o + W + 2] * h, qx = B[o + Q], qy = B[o + Q + 1], qz = B[o + Q + 2], qw = B[o + Q + 3];
      const nx = qx + x * qw + y * qz - z * qy, ny = qy - x * qz + y * qw + z * qx, nz = qz + x * qy - y * qx + z * qw, nw = qw - x * qx - y * qy - z * qz, l = 1.0 / Math.sqrt(nx * nx + ny * ny + nz * nz + nw * nw); B[o + Q] = nx * l; B[o + Q + 1] = ny * l; B[o + Q + 2] = nz * l; B[o + Q + 3] = nw * l;
    }
    this.press(false);
  }
  /** Nothing goes into anything, nor slides as long as it is pressed. push: what has gone in comes out slowly; without it that speed is taken away again. */
  press(/*bool*/ push) {
    const /*double[]*/ K = this.K; const /*int*/ last = this.touches * TOUCH;
    for (let /*int*/ k = 0; k < last; k += TOUCH) {
      const gap = K[k + 11]; const want = gap > 0 ? gap / STEP : push ? Math.max((gap + SLOP < 0 ? gap + SLOP : 0.0) * 40.0, -1.0) : 0.0; const had = K[k + 12], now = Math.max(0.0, had - (this.speed(k, 2) + want) * K[k + 21]); if (now !== had) { K[k + 12] = now; this.blow(k, 2, now - had); }
      const most = now * FRICTION; for (let /*int*/ j = 0; j < 2; j++) { const was = K[k + 13 + j]; if (most === 0 && was === 0) continue; const to = Math.max(-most, Math.min(most, was - this.speed(k, 15 + 3 * j) * K[k + 22 + j])); K[k + 13 + j] = to; this.blow(k, 15 + 3 * j, to - was); }
    }
  }
  /** Who has not got anywhere for half a second sleeps. */
  rest(span) {
    const /*double[]*/ B = this.B, K = this.K; const /*int*/ last = this.touches * TOUCH, end = this.bodies * BODY;
    for (let /*int*/ k = 0; k < last; k += TOUCH) if (K[k + 12] > 0) { const /*int*/ a = toInt(K[k]), b = toInt(K[k + 1]); const roll = 1.0 - 2.0 * span; for (let /*int*/ i = 0; i < 3; i++) B[a + W + i] *= roll; const fast = -K[k + 24]; if (fast > B[a + HIT] && B[a + STATE] === AWAKE) { B[a + HIT] = fast; for (let /*int*/ i = 0; i < 3; i++) B[a + HITAT + i] = K[k + 5 + i] + B[a + i]; } if (b >= 0) for (let /*int*/ i = 0; i < 3; i++) B[b + W + i] *= roll; }
    for (let /*int*/ o = 0; o < end; o += BODY) if (B[o + STATE] === AWAKE) {
      B[o + AGE] += span; const l = Math.sqrt(B[o + W] * B[o + W] + B[o + W + 1] * B[o + W + 1] + B[o + W + 2] * B[o + W + 2]); if (l > 30) for (let /*int*/ i = 0; i < 3; i++) B[o + W + i] *= 30.0 / l;
      const x = B[o] - B[o + WAS], y = B[o + 1] - B[o + WAS + 1], z = B[o + 2] - B[o + WAS + 2]; let turn = 0.0; for (let /*int*/ i = 0; i < 4; i++) turn += B[o + Q + i] * B[o + WAS + 3 + i]; const moved = Math.sqrt(x * x + y * y + z * z) + 2.0 * Math.sqrt(Math.max(0.0, 1.0 - turn * turn)) * B[o + RADIUS];
      if (moved > 0.01 * (1.0 + Math.max(0.0, B[o + AGE] - 3.0))) { B[o + CALM] = 0.0; for (let /*int*/ i = 0; i < 7; i++) B[o + WAS + i] = B[o + i]; } else { B[o + CALM] += span; if (B[o + CALM] > 0.5) { B[o + STATE] = ASLEEP; for (let /*int*/ i = 0; i < 6; i++) B[o + V + i] = 0.0; } }
    }
  }
}
