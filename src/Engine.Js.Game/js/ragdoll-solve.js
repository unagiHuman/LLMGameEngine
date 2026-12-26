// The numbers of js/engine/ragdoll.js: one body that falls, in flat arrays. A browser runs this file; in the exe the engine runs all falling bodies
// at once in C#, on several threads: JsRagdollSolve.cs, made from this file by `node eng/make-ragdoll-cs.mjs`. Both give the same bits.
// So it is written in what both languages have: numbers, arrays, methods; int and bool are said in comments; no Math function but sqrt, abs, min, max.
//   B: the parts, J: the joints, P: pairs that may not go into each other, T: triangles near it, O: parts of other bodies near it, S: the whole (names below).
const PART = 44, V = 14, W = 17, HALF = 20, R = 21, IM = 22, ACROSS = 23, ALONG = 24, A = 25, E = 28, WAS = 31, BOX = 37;              // at 0: place, 3: turn, 7: place before, 10: turn before
const JOINT = 32, HINGE = 2, LEG = 3, SLACK = 4, RA = 5, RB = 8, HOLD = 11, LOW = 15, HIGH = 16, AXA = 17, AXB = 20, REFA = 23, REFB = 26, WAYA = 29;   // at 0, 1: its parts. A ball: LOW cone, HIGH twist, AXA centre, AXB way
const PAIR = 3, TRIANGLE = 18, HIT = 9, HITS = 2048, OTHER = 20;   // OTHER: its two ends, their speeds (from 6), radius (12), what part of the way out is ours (13), the box it stays in (14)
const TIME = 0, CALM = 1, STILL = 2, GROUND = 3, HEIGHT = 4, GRAVITY = 5, STIFF = 6, BOUNDS = 7, SINCE = 13, WHOLE = 14;                              // GROUND: 0 none, 1 flat, 2 a function (JavaScript alone)
const STEP = 1.0 / 480.0, FRICTION = 1.0;
const toInt = v => v | 0;

export {PART, V, W, HALF, R, IM, ACROSS, ALONG, A, E, WAS, JOINT, PAIR, TRIANGLE, OTHER, SINCE, TIME, CALM, STILL, GROUND, HEIGHT, GRAVITY, STIFF, BOUNDS, STEP};
export class RagdollSolve {
  constructor(parts, joints, pairs) {
    this.parts = parts; this.joints = joints; this.pairs = pairs; this.B = new Float64Array(parts * PART); this.J = new Float64Array(joints * JOINT); this.P = new Float64Array(pairs * PAIR); this.S = new Float64Array(WHOLE); this.H = new Float64Array(HITS * HIT); this.keptB = new Float64Array(parts * PART); this.keptS = new Float64Array(WHOLE);
    this.count = 0; this.hits = 0; this.around = 0; this.O = new Float64Array(0); this.T = new Float64Array(0); this.front = new Int32Array(0); this.keptFront = new Int32Array(0); this.near = new Int32Array(0); this.x = 0; this.y = 0; this.z = 0; this.s = 0; this.t = 0;
  }
  /** Room for other triangles: each a, b, c, normal, least and most corner. */
  triangles(count) { this.count = count; this.T = new Float64Array(count * TRIANGLE); this.front = new Int32Array(count * this.parts); this.keptFront = new Int32Array(count * this.parts); this.near = new Int32Array(count); return this.T; }
  /** Room for the parts of others; where these are is told anew each frame. */
  others(count) { this.around = count; if (this.O.length < count * OTHER) this.O = new Float64Array(2 * count * OTHER); return this.O; }
  keep() { this.keptB.set(this.B); this.keptS.set(this.S); this.keptFront.set(this.front); }
  back() { this.B.set(this.keptB); this.S.set(this.keptS); this.front.set(this.keptFront); }

  // ---- shared
  /*double*/ groundAt(x, z) { return this.S[HEIGHT]; }
  /*double*/ atan2(y, x) {
    let a = Math.abs(y), b = Math.abs(x), from = 0.0, t = 0.0; if (a === 0 && b === 0) return 0.0;
    const /*bool*/ steep = a > b; if (steep) { t = a; a = b; b = t; } t = a / b; if (t > 0.4142135623730951) { from = 0.7853981633974483; t = (t - 1.0) / (t + 1.0); }
    const z = t * t; let v = from + t + t * (z * ((((-8.750608600031904E-1 * z - 1.615753718733365E1) * z - 7.500855792314705E1) * z - 1.2288666844901361E2) * z - 6.485021904942025E1) / (((((z + 2.485846490142306E1) * z + 1.6502700983169885E2) * z + 4.328810604912903E2) * z + 4.853903996359137E2) * z + 1.945506571482614E2));
    if (steep) v = 1.5707963267948966 - v; if (x < 0) v = 3.141592653589793 - v; return y < 0 ? -v : v;
  }
  /** A direction of part o turned into the world: x, y, z. */
  turn(/*int*/ o, vx, vy, vz) {
    const /*double[]*/ B = this.B; const qx = B[o + 3], qy = B[o + 4], qz = B[o + 5], qw = B[o + 6]; const tx = 2.0 * (qy * vz - qz * vy), ty = 2.0 * (qz * vx - qx * vz), tz = 2.0 * (qx * vy - qy * vx);
    this.x = vx + qw * tx + qy * tz - qz * ty; this.y = vy + qw * ty + qz * tx - qx * tz; this.z = vz + qw * tz + qx * ty - qy * tx;
  }
  /** The other way round. */
  into(/*int*/ o, vx, vy, vz) {
    const /*double[]*/ B = this.B; const qx = -B[o + 3], qy = -B[o + 4], qz = -B[o + 5], qw = B[o + 6]; const tx = 2.0 * (qy * vz - qz * vy), ty = 2.0 * (qz * vx - qx * vz), tz = 2.0 * (qx * vy - qy * vx);
    this.x = vx + qw * tx + qy * tz - qz * ty; this.y = vy + qw * ty + qz * tx - qx * tz; this.z = vz + qw * tz + qx * ty - qy * tx;
  }
  /** The inverse inertia times a vector of the world: x, y, z. */
  light(/*int*/ o, vx, vy, vz) {
    const /*double[]*/ B = this.B; const qx = B[o + 3], qy = B[o + 4], qz = B[o + 5], qw = B[o + 6]; const ax = 2.0 * (qx * qy - qw * qz), ay = 1.0 - 2.0 * (qx * qx + qz * qz), az = 2.0 * (qy * qz + qw * qx);
    const i = B[o + ACROSS], d = (B[o + ALONG] - i) * (ax * vx + ay * vy + az * vz); this.x = i * vx + d * ax; this.y = i * vy + d * ay; this.z = i * vz + d * az;
  }
  rotate(/*int*/ o, dx, dy, dz) {
    const /*double[]*/ B = this.B; const x = dx * 0.5, y = dy * 0.5, z = dz * 0.5, qx = B[o + 3], qy = B[o + 4], qz = B[o + 5], qw = B[o + 6];
    const nx = qx + x * qw + y * qz - z * qy, ny = qy - x * qz + y * qw + z * qx, nz = qz + x * qy - y * qx + z * qw, nw = qw - x * qx - y * qy - z * qz, k = 1.0 / Math.sqrt(nx * nx + ny * ny + nz * nz + nw * nw);
    B[o + 3] = nx * k; B[o + 4] = ny * k; B[o + 5] = nz * k; B[o + 6] = nw * k;
  }
  ends(/*int*/ o) {
    const /*double[]*/ B = this.B; const qx = B[o + 3], qy = B[o + 4], qz = B[o + 5], qw = B[o + 6], h = B[o + HALF]; const x = h * 2.0 * (qx * qy - qw * qz), y = h * (1.0 - 2.0 * (qx * qx + qz * qz)), z = h * 2.0 * (qy * qz + qw * qx);
    B[o + A] = B[o] - x; B[o + A + 1] = B[o + 1] - y; B[o + A + 2] = B[o + 2] - z; B[o + E] = B[o] + x; B[o + E + 1] = B[o + 1] + y; B[o + E + 2] = B[o + 2] + z;
  }
  /** Moves part a (and b, unless it is -1: the level) at ra and rb, from their middles, so that they come nearer by `far` along n. */
  pull(/*int*/ a, rax, ray, raz, /*int*/ b, rbx, rby, rbz, nx, ny, nz, far) {
    const /*double[]*/ B = this.B; let cx = ray * nz - raz * ny, cy = raz * nx - rax * nz, cz = rax * ny - ray * nx; this.light(a, cx, cy, cz); const ax = this.x, ay = this.y, az = this.z; let w = B[a + IM] + cx * ax + cy * ay + cz * az, bx = 0.0, by = 0.0, bz = 0.0;
    if (b >= 0) { cx = rby * nz - rbz * ny; cy = rbz * nx - rbx * nz; cz = rbx * ny - rby * nx; this.light(b, cx, cy, cz); bx = this.x; by = this.y; bz = this.z; w += B[b + IM] + cx * bx + cy * by + cz * bz; }
    const l = far / w; let m = l * B[a + IM]; B[a] += nx * m; B[a + 1] += ny * m; B[a + 2] += nz * m; this.rotate(a, ax * l, ay * l, az * l);
    if (b >= 0) { m = l * B[b + IM]; B[b] -= nx * m; B[b + 1] -= ny * m; B[b + 2] -= nz * m; this.rotate(b, -bx * l, -by * l, -bz * l); }
  }
  /** Turns a and b against each other about n, in all by `angle`. */
  twist(/*int*/ a, /*int*/ b, nx, ny, nz, angle) {
    this.light(a, nx, ny, nz); const ax = this.x, ay = this.y, az = this.z; this.light(b, nx, ny, nz); const bx = this.x, by = this.y, bz = this.z, l = angle / (nx * ax + ny * ay + nz * az + nx * bx + ny * by + nz * bz); this.rotate(a, ax * l, ay * l, az * l); this.rotate(b, -bx * l, -by * l, -bz * l);
  }
  /** The nearest places of two lines, as 0..1 of each: s, t. */
  between(px, py, pz, qx, qy, qz, ux, uy, uz, vx, vy, vz) {
    const ax = qx - px, ay = qy - py, az = qz - pz, bx = vx - ux, by = vy - uy, bz = vz - uz, rx = px - ux, ry = py - uy, rz = pz - uz, a = ax * ax + ay * ay + az * az, e = bx * bx + by * by + bz * bz, f = bx * rx + by * ry + bz * rz, c = ax * rx + ay * ry + az * rz, b = ax * bx + ay * by + az * bz, den = a * e - b * b;
    let s = den > 1e-12 ? Math.min(1.0, Math.max(0.0, (b * f - c * e) / den)) : 0.5, t = e > 1e-12 ? (b * s + f) / e : 0.0;
    if (t < 0) { t = 0.0; s = a > 1e-12 ? Math.min(1.0, Math.max(0.0, -c / a)) : 0.0; } else if (t > 1) { t = 1.0; s = a > 1e-12 ? Math.min(1.0, Math.max(0.0, (b - c) / a)) : 0.0; } this.s = s; this.t = t;
  }

  // ---- joints
  /** From p to q about the axis n. */
  /*double*/ about(nx, ny, nz, px, py, pz, qx, qy, qz) { return this.atan2((py * qz - pz * qy) * nx + (pz * qx - px * qz) * ny + (px * qy - py * qx) * nz, px * qx + py * qy + pz * qz); }
  /*double*/ hinge(/*int*/ j, /*int*/ a, /*int*/ b) {
    const /*double[]*/ J = this.J; this.turn(a, J[j + REFA], J[j + REFA + 1], J[j + REFA + 2]); const px = this.x, py = this.y, pz = this.z; this.turn(b, J[j + REFB], J[j + REFB + 1], J[j + REFB + 2]); const qx = this.x, qy = this.y, qz = this.z; this.turn(a, J[j + AXA], J[j + AXA + 1], J[j + AXA + 2]); return this.about(this.x, this.y, this.z, px, py, pz, qx, qy, qz);
  }
  /** How far b is turned about its own length against a. Leaves that length in x, y, z. */
  /*double*/ twisted(/*int*/ j, /*int*/ a, /*int*/ b) {
    const /*double[]*/ J = this.J; this.turn(a, J[j + WAYA], J[j + WAYA + 1], J[j + WAYA + 2]); let nx = this.x, ny = this.y, nz = this.z; this.turn(b, J[j + AXB], J[j + AXB + 1], J[j + AXB + 2]); if (nx * this.x + ny * this.y + nz * this.z < -0.8) return 0.0; nx += this.x; ny += this.y; nz += this.z; const l = 1.0 / Math.sqrt(nx * nx + ny * ny + nz * nz); nx *= l; ny *= l; nz *= l;
    this.turn(a, J[j + REFA], J[j + REFA + 1], J[j + REFA + 2]); let d = this.x * nx + this.y * ny + this.z * nz; const px = this.x - d * nx, py = this.y - d * ny, pz = this.z - d * nz; this.turn(b, J[j + REFB], J[j + REFB + 1], J[j + REFB + 2]); d = this.x * nx + this.y * ny + this.z * nz; const qx = this.x - d * nx, qy = this.y - d * ny, qz = this.z - d * nz; this.x = nx; this.y = ny; this.z = nz; return this.about(nx, ny, nz, px, py, pz, qx, qy, qz);
  }
  /** Between the middle of its cone and where it points; x, y, z: not normalized axis, t: its length. */
  /*double*/ lean(/*int*/ j, /*int*/ a, /*int*/ b) {
    const /*double[]*/ J = this.J; this.turn(a, J[j + AXA], J[j + AXA + 1], J[j + AXA + 2]); const cx = this.x, cy = this.y, cz = this.z; this.turn(b, J[j + AXB], J[j + AXB + 1], J[j + AXB + 2]); const nx = cy * this.z - cz * this.y, ny = cz * this.x - cx * this.z, nz = cx * this.y - cy * this.x, d = cx * this.x + cy * this.y + cz * this.z; this.x = nx; this.y = ny; this.z = nz; this.t = Math.sqrt(nx * nx + ny * ny + nz * nz); return this.atan2(this.t, d);
  }
  /** How far (radians) a joint is bent beyond what it may. */
  /*double*/ beyond(/*int*/ number) {
    const /*double[]*/ J = this.J; const /*int*/ j = number * JOINT, a = toInt(J[j]) * PART, b = toInt(J[j + 1]) * PART; if (J[j + HINGE] > 0) { const angle = this.hinge(j, a, b); return Math.max(0.0, Math.max(J[j + LOW] - angle, angle - J[j + HIGH])); }
    return Math.max(0.0, Math.max(this.lean(j, a, b) - J[j + LOW], Math.abs(this.twisted(j, a, b)) - J[j + HIGH]));
  }
  joint(/*int*/ j, hold, slack) {
    const /*double[]*/ J = this.J, B = this.B; const /*int*/ a = toInt(J[j]) * PART, b = toInt(J[j + 1]) * PART; const more = J[j + SLACK] * slack;
    if (hold > 0) {
      // from b to a * hold
      const ax = B[a + 3], ay = B[a + 4], az = B[a + 5], aw = B[a + 6], hx = J[j + HOLD], hy = J[j + HOLD + 1], hz = J[j + HOLD + 2], hw = J[j + HOLD + 3], x = ax * hw + aw * hx + ay * hz - az * hy, y = ay * hw + aw * hy + az * hx - ax * hz, z = az * hw + aw * hz + ax * hy - ay * hx, w = aw * hw - ax * hx - ay * hy - az * hz, bx = -B[b + 3], by = -B[b + 4], bz = -B[b + 5], bw = B[b + 6];
      const dw = w * bw - x * bx - y * by - z * bz, k = dw < 0 ? -2.0 : 2.0, dx = (x * bw + w * bx + y * bz - z * by) * k, dy = (y * bw + w * by + z * bx - x * bz) * k, dz = (z * bw + w * bz + x * by - y * bx) * k, l = Math.sqrt(dx * dx + dy * dy + dz * dz); if (l > 1e-5) this.twist(a, b, dx / l, dy / l, dz / l, -l * (J[j + LEG] > 0 ? 0.003 : 0.02) * hold * hold);
    }
    if (J[j + HINGE] > 0) {
      this.turn(a, J[j + AXA], J[j + AXA + 1], J[j + AXA + 2]); const cx = this.x, cy = this.y, cz = this.z; this.turn(b, J[j + AXB], J[j + AXB + 1], J[j + AXB + 2]); const nx = cy * this.z - cz * this.y, ny = cz * this.x - cx * this.z, nz = cx * this.y - cy * this.x, d = cx * this.x + cy * this.y + cz * this.z, l = Math.sqrt(nx * nx + ny * ny + nz * nz); if (l > 1e-6) this.twist(a, b, nx / l, ny / l, nz / l, this.atan2(l, d) * 0.7);
      const angle = this.hinge(j, a, b), lo = J[j + LOW] - more, hi = J[j + HIGH] + more; if (angle < lo) this.twist(a, b, this.x, this.y, this.z, (angle - lo) * 0.5); else if (angle > hi) this.twist(a, b, this.x, this.y, this.z, (angle - hi) * 0.5);
    } else {
      const angle = this.lean(j, a, b), most = J[j + LOW] + more, l = this.t; if (angle > most && l > 1e-5) this.twist(a, b, this.x / l, this.y / l, this.z / l, (angle - most) * 0.5);
      const t = this.twisted(j, a, b), far = J[j + HIGH] + more; if (t > far) this.twist(a, b, this.x, this.y, this.z, (t - far) * 0.5); else if (t < -far) this.twist(a, b, this.x, this.y, this.z, (t + far) * 0.5);
    }
    this.turn(a, J[j + RA], J[j + RA + 1], J[j + RA + 2]); const rx = this.x, ry = this.y, rz = this.z; this.turn(b, J[j + RB], J[j + RB + 1], J[j + RB + 2]); const sx = this.x, sy = this.y, sz = this.z, gx = B[b] + sx - B[a] - rx, gy = B[b + 1] + sy - B[a + 1] - ry, gz = B[b + 2] + sz - B[a + 2] - rz, gap = Math.sqrt(gx * gx + gy * gy + gz * gz); if (gap > 1e-9) this.pull(a, rx, ry, rz, b, sx, sy, sz, gx / gap, gy / gap, gz / gap, gap);
  }

  // ---- the level
  /** The place of triangle t nearest to p: x, y, z; true when it is within, not on an edge. */
  /*bool*/ nearest(/*int*/ t, px, py, pz) {
    const /*double[]*/ T = this.T; const ax = T[t], ay = T[t + 1], az = T[t + 2], ux = T[t + 3] - ax, uy = T[t + 4] - ay, uz = T[t + 5] - az, vx = T[t + 6] - ax, vy = T[t + 7] - ay, vz = T[t + 8] - az, wx = px - ax, wy = py - ay, wz = pz - az, uu = ux * ux + uy * uy + uz * uz, uv = ux * vx + uy * vy + uz * vz, vv = vx * vx + vy * vy + vz * vz, d1 = ux * wx + uy * wy + uz * wz, d2 = vx * wx + vy * wy + vz * wz, d3 = d1 - uu, d4 = d2 - uv, d5 = d1 - uv, d6 = d2 - vv;
    let s = 0.0, k = 0.0; let /*bool*/ inside = false;
    if (d1 <= 0 && d2 <= 0) { s = 0.0; k = 0.0; } else if (d3 >= 0 && d4 <= d3) { s = 1.0; k = 0.0; } else if (d1 * d4 - d3 * d2 <= 0 && d1 >= 0 && d3 <= 0) { s = d1 / (d1 - d3); k = 0.0; } else if (d6 >= 0 && d5 <= d6) { s = 0.0; k = 1.0; } else if (d5 * d2 - d1 * d6 <= 0 && d2 >= 0 && d6 <= 0) { s = 0.0; k = d2 / (d2 - d6); }
    else if (d3 * d6 - d5 * d4 <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { k = (d4 - d3) / (d4 - d3 + d5 - d6); s = 1.0 - k; } else { const va = d3 * d6 - d5 * d4, vb = d5 * d2 - d1 * d6, vc = d1 * d4 - d3 * d2, n = 1.0 / (va + vb + vc); s = vb * n; k = vc * n; inside = true; }
    this.x = ax + ux * s + vx * k; this.y = ay + uy * s + vy * k; this.z = az + uz * s + vz * k; return inside;
  }
  /** Out of the ground (which moves by u m/s) along n by `deep` at c, and no sliding as long as it is pressed hard enough. */
  push(/*int*/ o, cx, cy, cz, nx, ny, nz, deep, ux, uy, uz) {
    const /*double[]*/ B = this.B, H = this.H; const rx = cx - B[o], ry = cy - B[o + 1], rz = cz - B[o + 2]; this.into(o, rx, ry, rz); const lx = this.x, ly = this.y, lz = this.z;
    if (this.hits < HITS) { const /*int*/ h = this.hits * HIT; this.hits += 1; H[h] = o; H[h + 1] = nx; H[h + 2] = ny; H[h + 3] = nz; H[h + 4] = rx; H[h + 5] = ry; H[h + 6] = rz; H[h + 8] = ux * nx + uy * ny + uz * nz; H[h + 7] = this.leaving(o, rx, ry, rz, nx, ny, nz) - H[h + 8]; }
    this.pull(o, rx, ry, rz, -1, 0.0, 0.0, 0.0, nx, ny, nz, deep); this.turn(o, lx, ly, lz); let wx = this.x + B[o] - B[o + 7] - ux * STEP, wy = this.y + B[o + 1] - B[o + 8] - uy * STEP, wz = this.z + B[o + 2] - B[o + 9] - uz * STEP;
    const qx = B[o + 10], qy = B[o + 11], qz = B[o + 12], qw = B[o + 13], tx = 2.0 * (qy * lz - qz * ly), ty = 2.0 * (qz * lx - qx * lz), tz = 2.0 * (qx * ly - qy * lx); wx -= lx + qw * tx + qy * tz - qz * ty; wy -= ly + qw * ty + qz * tx - qx * tz; wz -= lz + qw * tz + qx * ty - qy * tx;
    const d = wx * nx + wy * ny + wz * nz; wx -= d * nx; wy -= d * ny; wz -= d * nz; const far = Math.sqrt(wx * wx + wy * wy + wz * wz); if (far > 1e-7) this.pull(o, rx, ry, rz, -1, 0.0, 0.0, 0.0, wx / far, wy / far, wz / far, -Math.min(far, FRICTION * deep)); this.ends(o);
  }
  /** How fast that place of the part goes along n. */
  /*double*/ leaving(/*int*/ o, rx, ry, rz, nx, ny, nz) { const /*double[]*/ B = this.B; const wx = B[o + W], wy = B[o + W + 1], wz = B[o + W + 2]; return (wy * rz - wz * ry + B[o + V]) * nx + (wz * rx - wx * rz + B[o + V + 1]) * ny + (wx * ry - wy * rx + B[o + V + 2]) * nz; }
  /*bool*/ spot(/*int*/ o, /*int*/ t, px, py, pz) {
    const /*double[]*/ B = this.B, T = this.T; const r = B[o + R], over = (px - T[t]) * T[t + 9] + (py - T[t + 1]) * T[t + 10] + (pz - T[t + 2]) * T[t + 11]; if (over > r) return false; const /*bool*/ inside = this.nearest(t, px, py, pz); const cx = this.x, cy = this.y, cz = this.z;
    if (inside) { if (over < -0.5) return false; this.push(o, cx, cy, cz, T[t + 9], T[t + 10], T[t + 11], r - over, 0.0, 0.0, 0.0); return true; } if (over < 0) return false; const nx = px - cx, ny = py - cy, nz = pz - cz, d = Math.sqrt(nx * nx + ny * ny + nz * nz); if (d >= r || d < 1e-7) return false; this.push(o, cx, cy, cz, nx / d, ny / d, nz / d, r - d, 0.0, 0.0, 0.0); return true;
  }
  /** A capsule on a triangle: at both ends, and where it lies over an edge. */
  touch(/*int*/ o, /*int*/ t) {
    const /*double[]*/ B = this.B, T = this.T; const r = B[o + R], nx = T[t + 9], ny = T[t + 10], nz = T[t + 11], at = T[t] * nx + T[t + 1] * ny + T[t + 2] * nz; if (Math.min(B[o + A] * nx + B[o + A + 1] * ny + B[o + A + 2] * nz, B[o + E] * nx + B[o + E + 1] * ny + B[o + E + 2] * nz) - at > r) return;
    const /*bool*/ one = this.spot(o, t, B[o + A], B[o + A + 1], B[o + A + 2]), two = this.spot(o, t, B[o + E], B[o + E + 1], B[o + E + 2]); if (one || two || B[o + HALF] < r * 0.3) return; let least = r * r, bx = 0.0, by = 0.0, bz = 0.0; let /*bool*/ any = false; const ax = B[o + A], ay = B[o + A + 1], az = B[o + A + 2], ex = B[o + E], ey = B[o + E + 1], ez = B[o + E + 2];
    for (let /*int*/ i = 0; i < 3; i++) {
      const /*int*/ p = t + 3 * i, q = i === 2 ? t : p + 3; this.between(ax, ay, az, ex, ey, ez, T[p], T[p + 1], T[p + 2], T[q], T[q + 1], T[q + 2]); if (this.s <= 0 || this.s >= 1) continue; const s = this.s, k = this.t, x = ax + (ex - ax) * s, y = ay + (ey - ay) * s, z = az + (ez - az) * s, dx = x - T[p] - (T[q] - T[p]) * k, dy = y - T[p + 1] - (T[q + 1] - T[p + 1]) * k, dz = z - T[p + 2] - (T[q + 2] - T[p + 2]) * k, d = dx * dx + dy * dy + dz * dz; if (d < least) { least = d; any = true; bx = x; by = y; bz = z; }
    }
    if (any) this.spot(o, t, bx, by, bz);
  }
  /** Against a part of another body: where that is `now` seconds after the frame began, as fast as it was then. The other does the same with this one. */
  meet(/*int*/ o, /*int*/ q, now) {
    const /*double[]*/ B = this.B, O = this.O; const ax = O[q] + O[q + 6] * now, ay = O[q + 1] + O[q + 7] * now, az = O[q + 2] + O[q + 8] * now, ex = O[q + 3] + O[q + 9] * now, ey = O[q + 4] + O[q + 10] * now, ez = O[q + 5] + O[q + 11] * now; this.between(B[o + A], B[o + A + 1], B[o + A + 2], B[o + E], B[o + E + 1], B[o + E + 2], ax, ay, az, ex, ey, ez);
    const s = this.s, t = this.t, px = B[o + A] + (B[o + E] - B[o + A]) * s, py = B[o + A + 1] + (B[o + E + 1] - B[o + A + 1]) * s, pz = B[o + A + 2] + (B[o + E + 2] - B[o + A + 2]) * s, x = px - ax - (ex - ax) * t, y = py - ay - (ey - ay) * t, z = pz - az - (ez - az) * t, r = B[o + R], far = r + O[q + 12], d = Math.sqrt(x * x + y * y + z * z); if (d >= far || d < 1e-6) return;
    const nx = x / d, ny = y / d, nz = z / d; this.push(o, px - nx * r, py - ny * r, pz - nz * r, nx, ny, nz, Math.min((far - d) * O[q + 13], 0.01), O[q + 6] + (O[q + 9] - O[q + 6]) * t, O[q + 7] + (O[q + 10] - O[q + 7]) * t, O[q + 8] + (O[q + 11] - O[q + 8]) * t);
  }
  /** On the ground that is a height. */
  stand(/*int*/ o, px, py, pz) {
    const r = this.B[o + R]; const /*bool*/ round = this.S[GROUND] > 1; const y = this.groundAt(px, pz); if (!(py - (round ? 4.0 : 1.0) * r < y)) return; let nx = 0.0, ny = 1.0, nz = 0.0;
    if (round) { const x = this.groundAt(px - 0.05, pz) - this.groundAt(px + 0.05, pz), z = this.groundAt(px, pz - 0.05) - this.groundAt(px, pz + 0.05), l = Math.sqrt(x * x + 0.01 + z * z); if (l < 1e9) { nx = x / l; ny = 0.1 / l; nz = z / l; } }
    const deep = (y - py) * ny + r; if (deep > 0) this.push(o, px - nx * r, py - ny * r, pz - nz * r, nx, ny, nz, deep, 0.0, 0.0, 0.0);
  }

  // ---- time
  /** The box each part, and the whole (BOUNDS), may get to within so many steps. */
  reach(/*int*/ steps, margin) {
    const /*double[]*/ B = this.B, S = this.S; const span = steps * STEP, fall = S[GRAVITY] * span * span; for (let /*int*/ k = 0; k < 3; k++) { S[BOUNDS + k] = 1e30; S[BOUNDS + 3 + k] = -1e30; }
    for (let /*int*/ i = 0; i < this.parts; i++) { const /*int*/ o = i * PART; this.ends(o); for (let /*int*/ k = 0; k < 3; k++) { const m = B[o + V + k] * span - (k === 1 ? fall : 0.0), r = B[o + R] + margin, lo = Math.min(B[o + A + k], B[o + E + k]) - r, hi = Math.max(B[o + A + k], B[o + E + k]) + r; B[o + BOX + k] = Math.min(lo, lo + m); B[o + BOX + 3 + k] = Math.max(hi, hi + m); S[BOUNDS + k] = Math.min(S[BOUNDS + k], B[o + BOX + k]); S[BOUNDS + 3 + k] = Math.max(S[BOUNDS + 3 + k], B[o + BOX + 3 + k]); } }
  }
  /** On by so many steps of 1/480 s. */
  run(/*int*/ steps) { for (let /*int*/ i = 0; i < steps && this.S[STILL] === 0; i += 8) this.some(steps - i < 8 ? steps - i : 8); }
  some(/*int*/ steps) {
    const /*double[]*/ B = this.B, J = this.J, P = this.P, S = this.S, T = this.T, H = this.H, O = this.O; const /*int[]*/ near = this.near, front = this.front; const /*int*/ end = this.parts * PART; const g = S[GRAVITY] * STEP; this.reach(steps, 0.04); S[TIME] += steps * STEP;
    for (let /*int*/ step = 0; step < steps; step++) {
      for (let /*int*/ o = 0; o < end; o += PART) { B[o + V + 1] -= g; for (let /*int*/ k = 0; k < 7; k++) B[o + 7 + k] = B[o + k]; for (let /*int*/ k = 0; k < 3; k++) B[o + k] += B[o + V + k] * STEP; this.rotate(o, B[o + W] * STEP, B[o + W + 1] * STEP, B[o + W + 2] * STEP); }
      const age = S[TIME] - (steps - step) * STEP, hold = S[STIFF] > 0 ? Math.max(0.0, 1.0 - age / S[STIFF]) : 0.0, slack = Math.max(0.0, 1.0 - age / 0.6), heavy = Math.min(1.0, Math.max(0.0, age - 0.9)); this.hits = 0;
      for (let /*int*/ i = 0; i < this.joints; i++) this.joint(i * JOINT, hold, slack);
      for (let /*int*/ i = 0; i < this.pairs; i++) {
        const /*int*/ p = i * PAIR, a = toInt(P[p]) * PART, b = toInt(P[p + 1]) * PART; const far = P[p + 2], x = B[a] - B[b], y = B[a + 1] - B[b + 1], z = B[a + 2] - B[b + 2], m = B[a + HALF] + B[b + HALF] + far; if (x * x + y * y + z * z > m * m) continue; this.ends(a); this.ends(b);
        this.between(B[a + A], B[a + A + 1], B[a + A + 2], B[a + E], B[a + E + 1], B[a + E + 2], B[b + A], B[b + A + 1], B[b + A + 2], B[b + E], B[b + E + 1], B[b + E + 2]); const s = this.s, t = this.t, px = B[a + A] + (B[a + E] - B[a + A]) * s, py = B[a + A + 1] + (B[a + E + 1] - B[a + A + 1]) * s, pz = B[a + A + 2] + (B[a + E + 2] - B[a + A + 2]) * s, qx = B[b + A] + (B[b + E] - B[b + A]) * t, qy = B[b + A + 1] + (B[b + E + 1] - B[b + A + 1]) * t, qz = B[b + A + 2] + (B[b + E + 2] - B[b + A + 2]) * t;
        const nx = px - qx, ny = py - qy, nz = pz - qz, d = Math.sqrt(nx * nx + ny * ny + nz * nz); if (d >= far || d < 1e-6) continue; this.pull(a, px - B[a], py - B[a + 1], pz - B[a + 2], b, qx - B[b], qy - B[b + 1], qz - B[b + 2], nx / d, ny / d, nz / d, Math.min(far - d, 0.003));
      }
      for (let /*int*/ i = 0; i < this.parts; i++) {
        const /*int*/ o = i * PART; this.ends(o); let /*int*/ count = 0;
        for (let /*int*/ n = 0; n < this.around; n++) { const /*int*/ q = n * OTHER, m = q + 14; if (O[m] > B[o + BOX + 3] || O[m + 3] < B[o + BOX] || O[m + 1] > B[o + BOX + 4] || O[m + 4] < B[o + BOX + 1] || O[m + 2] > B[o + BOX + 5] || O[m + 5] < B[o + BOX + 2]) continue; this.meet(o, q, S[SINCE] + (step + 1) * STEP); }
        for (let /*int*/ n = 0; n < this.count; n++) { const /*int*/ t = n * TRIANGLE; if (T[t + 12] > B[o + BOX + 3] || T[t + 15] < B[o + BOX] || T[t + 13] > B[o + BOX + 4] || T[t + 16] < B[o + BOX + 1] || T[t + 14] > B[o + BOX + 5] || T[t + 17] < B[o + BOX + 2]) continue; near[count] = n; count += 1; }
        for (let /*int*/ m = 0; m < count; m++) {
          const /*int*/ n = near[m], t = n * TRIANGLE, f = n * this.parts + i;   // which side it was on when it first came near: behind, it does not touch
          if (front[f] === 0) { const nx = T[t + 9], ny = T[t + 10], nz = T[t + 11], at = T[t] * nx + T[t + 1] * ny + T[t + 2] * nz; front[f] = Math.max(B[o + A] * nx + B[o + A + 1] * ny + B[o + A + 2] * nz, B[o + E] * nx + B[o + E + 1] * ny + B[o + E + 2] * nz) - at > -B[o + R] * 0.8 ? 1 : 2; } if (front[f] === 1) this.touch(o, t);
        }
        if (S[GROUND] > 0) { this.stand(o, B[o + A], B[o + A + 1], B[o + A + 2]); this.stand(o, B[o + E], B[o + E + 1], B[o + E + 2]); if (B[o + HALF] > B[o + R] * 0.4) this.stand(o, B[o], B[o + 1], B[o + 2]); }
      }
      for (let /*int*/ o = 0; o < end; o += PART) {
        for (let /*int*/ k = 0; k < 3; k++) B[o + V + k] = (B[o + k] - B[o + 7 + k]) / STEP; const x = B[o + 3], y = B[o + 4], z = B[o + 5], w = B[o + 6], bx = -B[o + 10], by = -B[o + 11], bz = -B[o + 12], bw = B[o + 13], k2 = (w * bw - x * bx - y * by - z * bz < 0 ? -2.0 : 2.0) / STEP; B[o + W] = (x * bw + w * bx + y * bz - z * by) * k2; B[o + W + 1] = (y * bw + w * by + z * bx - x * bz) * k2; B[o + W + 2] = (z * bw + w * bz + x * by - y * bx) * k2;
      }
      // What was pushed out of the ground does not fly up from it.
      for (let /*int*/ i = 0; i < this.hits; i++) {
        const /*int*/ h = i * HIT, o = toInt(H[h]); const nx = H[h + 1], ny = H[h + 2], nz = H[h + 3], rx = H[h + 4], ry = H[h + 5], rz = H[h + 6], now = this.leaving(o, rx, ry, rz, nx, ny, nz) - H[h + 8], want = Math.max(0.0, H[h + 7]); if (now <= want) continue; const cx = ry * nz - rz * ny, cy = rz * nx - rx * nz, cz = rx * ny - ry * nx; this.light(o, cx, cy, cz);
        const l = (want - now) / (B[o + IM] + cx * this.x + cy * this.y + cz * this.z), m = l * B[o + IM]; B[o + V] += nx * m; B[o + V + 1] += ny * m; B[o + V + 2] += nz * m; B[o + W] += this.x * l; B[o + W + 1] += this.y * l; B[o + W + 2] += this.z * l;
      }
      const roll = 1.0 - (5.0 + 15.0 * heavy) * STEP; for (let /*int*/ i = 0; i < this.hits; i++) { const /*int*/ o = toInt(H[i * HIT]); for (let /*int*/ k = 0; k < 3; k++) B[o + W + k] *= roll; }   // what lies on the ground hardly rolls
      const stiff = Math.min(1.0, (4.0 + 20.0 * hold + 8.0 * heavy) * STEP); for (let /*int*/ i = 0; i < this.joints; i++) { const /*int*/ a = toInt(J[i * JOINT]) * PART, b = toInt(J[i * JOINT + 1]) * PART; const ia = B[a + ACROSS], ib = B[b + ACROSS], m = stiff / (1.0 / ia + 1.0 / ib); for (let /*int*/ k = 0; k < 3; k++) { const d = (B[b + W + k] - B[a + W + k]) * m; B[a + W + k] += d / ib; B[b + W + k] -= d / ia; } }   // joints are not oiled
      for (let /*int*/ o = 0; o < end; o += PART) { this.slow(o + V, 1.0 - 0.08 * STEP); this.slow(o + W, 1.0 - 0.6 * STEP); }
    }
    S[SINCE] += steps * STEP; let moved = 0.0; for (let /*int*/ o = 0; o < end; o += PART) { this.ends(o); for (let /*int*/ k = 0; k < 6; k += 3) { const x = B[o + A + k] - B[o + WAS + k], y = B[o + A + k + 1] - B[o + WAS + k + 1], z = B[o + A + k + 2] - B[o + WAS + k + 2]; moved = Math.max(moved, x * x + y * y + z * z); } }
    // Still: nothing has got anywhere for half a second. How fast it is does not say so: a hand may tremble on the spot.
    if (Math.sqrt(moved) > 0.02 * (1.0 + Math.max(0.0, S[TIME] - 2.5))) { S[CALM] = 0.0; for (let /*int*/ o = 0; o < end; o += PART) for (let /*int*/ k = 0; k < 6; k++) B[o + WAS + k] = B[o + A + k]; return; }
    S[CALM] += steps * STEP; let less = 1.0 - Math.min(1.0, S[CALM] * 4.0) * 0.12; if (S[CALM] > 0.5) { S[STILL] = 1.0; less = 0.0; } for (let /*int*/ o = 0; o < end; o += PART) for (let /*int*/ k = 0; k < 6; k++) B[o + V + k] *= less;
  }
  slow(/*int*/ at, less) { const /*double[]*/ B = this.B; const x = B[at], y = B[at + 1], z = B[at + 2], l = Math.sqrt(x * x + y * y + z * z), k = l * less > 45.0 ? 45.0 / l : less; B[at] = x * k; B[at + 1] = y * k; B[at + 2] = z * k; }
}
