// The numbers of js/engine/cloth.js: one cloth, one set of swinging bones or one rope, as points and links in flat arrays. A browser runs this file; in the
// exe the engine runs all of a frame at once in C#, on several threads: JsClothSolve.cs, made from this file by `node eng/make-cloth-cs.mjs`. Both give the
// same bits. So it is written in what both languages have: numbers, arrays, methods; int and bool are said in comments; no Math function but sqrt, abs, min,
// max, floor.
//   X: where the points are and how light (0: goes where GOAL says), N: the rest about them, L: the links, E: their ends (4 times the point), F: the triangles that feel the wind (three points each), C: round and square things near it, T: triangles of the level near it,
//   Y: how near each point may come to each thing of C (less than S[RADIUS] when it began closer), S: the whole (names below).
const POINT = 22, WAS = 0, V = 3, FROM = 6, GOAL = 9, HOLD = 12, FAR = 13, ANCHOR = 14, GROUND = 15, AREA = 16, BLOWN = 17, SLOPE = 20;                   // HOLD: (radians/s)^2 towards GOAL. FAR: never farther from point ANCHOR. BLOWN: the wind there in this frame. The ground: y = GROUND + SLOPE . (x, z)
const LINK = 2, SOFT = 1, IM = 3;                                                                                                    // at 0: how long. SOFT: 1 / (radians/s)^2, 0 is stiff. IM: in X
const THING = 35, ROUND = 1, SIZE = 2, BEFORE = 5, NOW = 17, BOX = 29;                                                           // at 0: 0 a capsule, 1 a box. BEFORE, NOW: a capsule's two ends; a box's middle and three axes
const TRIANGLE = 18, BLOCK = 16, PATCH = 24, GRAVITY = 0, AIR = 1, WIND = 2, GUST = 5, TIME = 6, WEIGHT = 7, RADIUS = 8, GRIP = 9, BOUNDS = 10, RUB = 16, WHOLE = 17;
const toInt = v => v | 0;

export {POINT, WAS, V, FROM, GOAL, IM, HOLD, FAR, ANCHOR, GROUND, SLOPE, AREA, LINK, SOFT, THING, ROUND, SIZE, BEFORE, NOW, BOX, TRIANGLE, GRAVITY, AIR, WIND, GUST, TIME, WEIGHT, RADIUS, GRIP, BOUNDS, RUB};
export class ClothSolve {
  constructor(points, links, faces) {
    this.points = points; this.links = links; this.faces = faces; this.X = new Float64Array(points * 4); this.N = new Float64Array(points * POINT); this.E = new Int32Array(links * 2); this.L = new Float64Array(links * LINK); this.F = new Int32Array(faces * 3); this.S = new Float64Array(WHOLE); this.C = new Float64Array(0); this.Y = new Float64Array(0); this.T = new Float64Array(0);
    this.things = 0; this.count = 0; this.near = new Int32Array(64); this.K = new Float64Array(0); this.some = new Int32Array(1); this.first = new Int32Array(points + 1); this.split = new Int32Array(points); this.x = 0; this.y = 0; this.z = 0; this.away = 0;
  }
  /** Room for things: C, and Y after it. */
  room(count) { this.things = count; this.C = new Float64Array(count * THING); this.Y = new Float64Array(count * this.points); }
  /** Room for other triangles: each a, b, c, normal, least and most corner. */
  triangles(count) { this.count = count; if (this.T.length < count * TRIANGLE) this.T = new Float64Array(count * TRIANGLE); if (this.K.length < (count / BLOCK + 1) * 6) { this.K = new Float64Array(6 * Math.ceil(count / BLOCK + 1)); this.some = new Int32Array(Math.ceil(count / BLOCK + 1)); } return this.T; }
  more() { const old = this.near; this.near = new Int32Array(2 * old.length); this.near.set(old); }

  // ---- shared
  /** Something like a sine, of turns. */
  /*double*/ wave(turns) { const f = turns - Math.floor(turns); return f < 0.5 ? 16.0 * f * (0.5 - f) : -16.0 * (f - 0.5) * (1.0 - f); }
  /** The wind at a place: x, y, z. A gust goes with the wind; behind it the air turns a little to the sides. */
  blow(px, py, pz) {
    const /*double[]*/ S = this.S; const wx = S[WIND], wy = S[WIND + 1], wz = S[WIND + 2], gust = S[GUST], speed = Math.sqrt(wx * wx + wy * wy + wz * wz); if (gust === 0 || speed < 1e-6) { this.x = wx; this.y = wy; this.z = wz; return; }
    const t = S[TIME], along = (px * wx + py * wy + pz * wz) / speed - speed * t, a = 1.0 + gust * (0.45 * this.wave(along * 0.11 + 0.3 * py) + 0.3 * this.wave(along * 0.37 + 0.21 * px - 0.17 * pz) + 0.2 * this.wave(t * 0.43)), side = gust * (0.3 * this.wave(along * 0.53 + 0.4 * py) + 0.2 * this.wave(along * 1.13 + 0.7 * py + 0.31 * t)), up = gust * 0.22 * this.wave(along * 0.47 + 0.9 * px + 0.6 * pz);
    const flat = Math.sqrt(wx * wx + wz * wz), sx = flat > 1e-6 ? -wz / flat * speed : speed, sz = flat > 1e-6 ? wx / flat * speed : 0.0; this.x = wx * a + sx * side; this.y = wy * a + speed * up; this.z = wz * a + sz * side;
  }
  /** The place of triangle t nearest to p: x, y, z; true when it is within, not on an edge. */
  /*bool*/ nearest(/*int*/ t, px, py, pz) {
    const /*double[]*/ T = this.T; const ax = T[t], ay = T[t + 1], az = T[t + 2], ux = T[t + 3] - ax, uy = T[t + 4] - ay, uz = T[t + 5] - az, vx = T[t + 6] - ax, vy = T[t + 7] - ay, vz = T[t + 8] - az, wx = px - ax, wy = py - ay, wz = pz - az, uu = ux * ux + uy * uy + uz * uz, uv = ux * vx + uy * vy + uz * vz, vv = vx * vx + vy * vy + vz * vz, d1 = ux * wx + uy * wy + uz * wz, d2 = vx * wx + vy * wy + vz * wz, d3 = d1 - uu, d4 = d2 - uv, d5 = d1 - uv, d6 = d2 - vv;
    let s = 0.0, k = 0.0; let /*bool*/ inside = false;
    if (d1 <= 0 && d2 <= 0) { s = 0.0; k = 0.0; } else if (d3 >= 0 && d4 <= d3) { s = 1.0; k = 0.0; } else if (d1 * d4 - d3 * d2 <= 0 && d1 >= 0 && d3 <= 0) { s = d1 / (d1 - d3); k = 0.0; } else if (d6 >= 0 && d5 <= d6) { s = 0.0; k = 1.0; } else if (d5 * d2 - d1 * d6 <= 0 && d2 >= 0 && d6 <= 0) { s = 0.0; k = d2 / (d2 - d6); }
    else if (d3 * d6 - d5 * d4 <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { k = (d4 - d3) / (d4 - d3 + d5 - d6); s = 1.0 - k; } else { const va = d3 * d6 - d5 * d4, vb = d5 * d2 - d1 * d6, vc = d1 * d4 - d3 * d2, n = 1.0 / (va + vb + vc); s = vb * n; k = vc * n; inside = true; }
    this.x = ax + ux * s + vx * k; this.y = ay + uy * s + vy * k; this.z = az + uz * s + vz * k; return inside;
  }
  /** Point i out of something along n by `deep`; what it touches has moved by u in this step. Held by friction as long as it is pressed hard enough. */
  push(/*int*/ i, nx, ny, nz, deep, ux, uy, uz) {
    const /*double[]*/ N = this.N, X = this.X; const /*int*/ o = i * POINT, p = i * 4; X[p] += nx * deep; X[p + 1] += ny * deep; X[p + 2] += nz * deep; let x = X[p] - N[o + WAS] - ux, y = X[p + 1] - N[o + WAS + 1] - uy, z = X[p + 2] - N[o + WAS + 2] - uz; const d = x * nx + y * ny + z * nz; x -= d * nx; y -= d * ny; z -= d * nz;
    const slid = Math.sqrt(x * x + y * y + z * z); if (slid < 1e-9) return; const k = Math.min(1.0, this.S[GRIP] * deep / slid); X[p] -= x * k; X[p + 1] -= y * k; X[p + 2] -= z * k;
  }
  /** How far p is outside of thing c at `now` (0..1 of the frame): less than 0 is inside. x, y, z: the way out. */
  /*double*/ outside(/*int*/ c, px, py, pz, now) {
    const /*double[]*/ C = this.C; const /*int*/ a = c + BEFORE, b = c + NOW; const ax = C[a] + (C[b] - C[a]) * now, ay = C[a + 1] + (C[b + 1] - C[a + 1]) * now, az = C[a + 2] + (C[b + 2] - C[a + 2]) * now;
    if (C[c] === 0) {
      const ex = C[a + 3] + (C[b + 3] - C[a + 3]) * now - ax, ey = C[a + 4] + (C[b + 4] - C[a + 4]) * now - ay, ez = C[a + 5] + (C[b + 5] - C[a + 5]) * now - az, l = ex * ex + ey * ey + ez * ez, t = l > 1e-12 ? Math.min(1.0, Math.max(0.0, ((px - ax) * ex + (py - ay) * ey + (pz - az) * ez) / l)) : 0.0;
      const x = px - ax - ex * t, y = py - ay - ey * t, z = pz - az - ez * t, d = Math.sqrt(x * x + y * y + z * z); if (d < 1e-9) { this.x = 0.0; this.y = 1.0; this.z = 0.0; } else { this.x = x / d; this.y = y / d; this.z = z / d; } this.away = t; return d - C[c + ROUND];
    }
    // a box: along each of its three axes
    let beyond = 0.0, least = 1e30, sx = 0.0, sy = 0.0, sz = 0.0, ix = 0.0, iy = 1.0, iz = 0.0;
    for (let /*int*/ k = 0; k < 3; k++) {
      const /*int*/ i = a + 3 + 3 * k, j = b + 3 + 3 * k; const vx = C[i] + (C[j] - C[i]) * now, vy = C[i + 1] + (C[j + 1] - C[i + 1]) * now, vz = C[i + 2] + (C[j + 2] - C[i + 2]) * now, d = (px - ax) * vx + (py - ay) * vy + (pz - az) * vz, over = Math.abs(d) - C[c + SIZE + k], way = d < 0 ? -1.0 : 1.0;
      if (over > 0) { beyond += over * over; sx += vx * over * way; sy += vy * over * way; sz += vz * over * way; } if (-over < least) { least = -over; ix = vx * way; iy = vy * way; iz = vz * way; }
    }
    this.away = 0.0; if (beyond > 1e-18) { const e = Math.sqrt(beyond); this.x = sx / e; this.y = sy / e; this.z = sz / e; return e; } this.x = ix; this.y = iy; this.z = iz; return -least;
  }
  /** How near each point is to each thing as it begins: a cape that lies on the back may go on lying there. */
  begin() { const /*double[]*/ X = this.X, Y = this.Y; const r = this.S[RADIUS]; for (let /*int*/ i = 0; i < this.points; i++) for (let /*int*/ c = 0; c < this.things; c++) { const /*int*/ p = i * 4; Y[c * this.points + i] = Math.min(r, this.outside(c * THING, X[p], X[p + 1], X[p + 2], 1.0)); } }

  // ---- time
  /** The box everything may get to within so many seconds. */
  reach(seconds) {
    const /*double[]*/ N = this.N, X = this.X, S = this.S; for (let /*int*/ k = 0; k < 3; k++) { S[BOUNDS + k] = 1e30; S[BOUNDS + 3 + k] = -1e30; } let fast = 0.0;
    for (let /*int*/ i = 0; i < this.points; i++) { const /*int*/ o = i * POINT; fast = Math.max(fast, N[o + V] * N[o + V] + N[o + V + 1] * N[o + V + 1] + N[o + V + 2] * N[o + V + 2]); for (let /*int*/ k = 0; k < 3; k++) { let lo = X[i * 4 + k], hi = lo; if (X[i * 4 + IM] === 0) { lo = Math.min(lo, N[o + GOAL + k]); hi = Math.max(hi, N[o + GOAL + k]); } S[BOUNDS + k] = Math.min(S[BOUNDS + k], lo); S[BOUNDS + 3 + k] = Math.max(S[BOUNDS + 3 + k], hi); } }
    const more = S[RADIUS] + 0.05 + (Math.sqrt(fast) + 2.0) * seconds; for (let /*int*/ k = 0; k < 3; k++) { S[BOUNDS + k] -= more; S[BOUNDS + 3 + k] += more; }
  }
  /** What each point may meet in this frame: near[first[i] .. split[i]] are things, up to first[i + 1] triangles. */
  meet(seconds) {
    const /*double[]*/ N = this.N, X = this.X, C = this.C, T = this.T, S = this.S, K = this.K; const /*int[]*/ some = this.some; const more = S[RADIUS] + 0.008 + 0.3 * seconds; let /*int*/ n = 0, blocks = 0;
    for (let /*int*/ t = 0; t < this.count; t += BLOCK) {   // the boxes round every 16 triangles
      const /*int*/ last = t + BLOCK < this.count ? t + BLOCK : this.count; for (let /*int*/ k = 0; k < 3; k++) { let lo = 1e30, hi = -1e30; for (let /*int*/ u = t; u < last; u++) { lo = Math.min(lo, T[u * TRIANGLE + 12 + k]); hi = Math.max(hi, T[u * TRIANGLE + 15 + k]); } K[blocks * 6 + k] = lo; K[blocks * 6 + 3 + k] = hi; } blocks += 1;
    }
    for (let /*int*/ from = 0; from < this.points; from += PATCH) {
      const /*int*/ to = from + PATCH < this.points ? from + PATCH : this.points; let /*int*/ found = 0;
      if (blocks > 0) {   // the blocks near these 24 points
        let lx = 1e30, ly = 1e30, lz = 1e30, hx = -1e30, hy = -1e30, hz = -1e30; for (let /*int*/ i = from; i < to; i++) { const /*int*/ o = i * POINT + V, p = i * 4; const mx = Math.abs(N[o]) * seconds + more, my = Math.abs(N[o + 1]) * seconds + more, mz = Math.abs(N[o + 2]) * seconds + more; lx = Math.min(lx, X[p] - mx); hx = Math.max(hx, X[p] + mx); ly = Math.min(ly, X[p + 1] - my); hy = Math.max(hy, X[p + 1] + my); lz = Math.min(lz, X[p + 2] - mz); hz = Math.max(hz, X[p + 2] + mz); }
        for (let /*int*/ b = 0; b < blocks; b++) { const /*int*/ q = b * 6; if (K[q] > hx || K[q + 3] < lx || K[q + 1] > hy || K[q + 4] < ly || K[q + 2] > hz || K[q + 5] < lz) continue; some[found] = b; found += 1; }
      }
      for (let /*int*/ i = from; i < to; i++) {
        const /*int*/ o = i * POINT + V, p = i * 4; this.first[i] = n; this.split[i] = n; if (X[p + IM] === 0) continue; const mx = Math.abs(N[o]) * seconds + more, my = Math.abs(N[o + 1]) * seconds + more, mz = Math.abs(N[o + 2]) * seconds + more, ax = X[p] - mx, ay = X[p + 1] - my, az = X[p + 2] - mz, bx = X[p] + mx, by = X[p + 1] + my, bz = X[p + 2] + mz;
        for (let /*int*/ c = 0; c < this.things; c++) { const /*int*/ b = c * THING + BOX; if (C[b] > bx || C[b + 3] < ax || C[b + 1] > by || C[b + 4] < ay || C[b + 2] > bz || C[b + 5] < az) continue; if (n === this.near.length) this.more(); this.near[n] = c; n += 1; } this.split[i] = n;
        for (let /*int*/ u = 0; u < found; u++) {
          const /*int*/ q = some[u] * 6, t0 = some[u] * BLOCK, t1 = t0 + BLOCK < this.count ? t0 + BLOCK : this.count; if (K[q] > bx || K[q + 3] < ax || K[q + 1] > by || K[q + 4] < ay || K[q + 2] > bz || K[q + 5] < az) continue;
          for (let /*int*/ t = t0; t < t1; t++) { const /*int*/ b = t * TRIANGLE + 12; if (T[b] > bx || T[b + 3] < ax || T[b + 1] > by || T[b + 4] < ay || T[b + 2] > bz || T[b + 5] < az) continue; if (n === this.near.length) this.more(); this.near[n] = t; n += 1; }
        }
      }
    }
    this.first[this.points] = n;
  }
  /** What the wind does to the triangles: each is pushed along its normal, by the square of the speed, and dragged along a little. */
  sail(h) {
    const /*double[]*/ N = this.N, X = this.X, S = this.S; const /*int[]*/ F = this.F; const k = 0.5 * h / S[WEIGHT];
    for (let /*int*/ f = 0; f < this.faces; f++) {
      const /*int*/ i0 = F[3 * f], i1 = F[3 * f + 1], i2 = F[3 * f + 2], a = i0 * 4, b = i1 * 4, c = i2 * 4, p = i0 * POINT, q = i1 * POINT, r = i2 * POINT; const ax = X[a], ay = X[a + 1], az = X[a + 2], ux = X[b] - ax, uy = X[b + 1] - ay, uz = X[b + 2] - az, vx = X[c] - ax, vy = X[c + 1] - ay, vz = X[c + 2] - az; let nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx; const l = Math.sqrt(nx * nx + ny * ny + nz * nz); if (l < 1e-14) continue; const e = 1.0 / l; nx *= e; ny *= e; nz *= e;
      const wx = (N[p + BLOWN] + N[q + BLOWN] + N[r + BLOWN] - N[p + V] - N[q + V] - N[r + V]) / 3.0, wy = (N[p + BLOWN + 1] + N[q + BLOWN + 1] + N[r + BLOWN + 1] - N[p + V + 1] - N[q + V + 1] - N[r + V + 1]) / 3.0, wz = (N[p + BLOWN + 2] + N[q + BLOWN + 2] + N[r + BLOWN + 2] - N[p + V + 2] - N[q + V + 2] - N[r + V + 2]) / 3.0;
      const d = wx * nx + wy * ny + wz * nz, along = Math.min(0.5, 0.04 * k * Math.sqrt(wx * wx + wy * wy + wz * wz)) * l * 0.5, m = d * Math.min(0.5, k * Math.abs(d)) * l * 0.5 - d * along, px = nx * m + wx * along, py = ny * m + wy * along, pz = nz * m + wz * along;
      if (X[a + IM] > 0) { const w = N[p + AREA]; N[p + V] += px * w; N[p + V + 1] += py * w; N[p + V + 2] += pz * w; } if (X[b + IM] > 0) { const w = N[q + AREA]; N[q + V] += px * w; N[q + V + 1] += py * w; N[q + V + 2] += pz * w; } if (X[c + IM] > 0) { const w = N[r + AREA]; N[r + V] += px * w; N[r + V + 1] += py * w; N[r + V + 2] += pz * w; }
    }
  }
  /** On by so many steps of h seconds. Points that are held go from FROM to GOAL meanwhile, things from BEFORE to NOW. */
  run(/*int*/ steps, h) {
    const /*double[]*/ N = this.N, X = this.X, L = this.L, S = this.S, Y = this.Y, T = this.T, C = this.C; const /*int[]*/ first = this.first, split = this.split, E = this.E; const less = 1.0 / (1.0 + S[AIR] * h), r = S[RADIUS], hh = h * h; this.meet(steps * h); const /*int[]*/ close = this.near;
    for (let /*int*/ i = 0; i < this.points; i++) { const /*int*/ o = i * POINT + BLOWN; this.blow(X[i * 4], X[i * 4 + 1], X[i * 4 + 2]); N[o] = this.x; N[o + 1] = this.y; N[o + 2] = this.z; } S[TIME] += steps * h;
    for (let /*int*/ step = 0; step < steps; step++) {
      const part = 1.0 / steps, now = (step + 1.0) * part; if (this.faces > 0 && step % 2 === 0) this.sail(step + 1 < steps ? 2.0 * h : h);
      for (let /*int*/ i = 0; i < this.points; i++) {
        const /*int*/ o = i * POINT, p = i * 4; N[o + WAS] = X[p]; N[o + WAS + 1] = X[p + 1]; N[o + WAS + 2] = X[p + 2]; if (X[p + IM] === 0) { for (let /*int*/ k = 0; k < 3; k++) X[p + k] = N[o + FROM + k] + (N[o + GOAL + k] - N[o + FROM + k]) * now; continue; }
        const vx = N[o + BLOWN] + (N[o + V] - N[o + BLOWN]) * less, vy = N[o + BLOWN + 1] + (N[o + V + 1] - N[o + BLOWN + 1]) * less - S[GRAVITY] * h, vz = N[o + BLOWN + 2] + (N[o + V + 2] - N[o + BLOWN + 2]) * less; X[p] += vx * h; X[p + 1] += vy * h; X[p + 2] += vz * h;
        if (N[o + HOLD] > 0) { const w = N[o + HOLD] * hh, f = w / (1.0 + w); for (let /*int*/ k = 0; k < 3; k++) X[p + k] += (N[o + FROM + k] + (N[o + GOAL + k] - N[o + FROM + k]) * now - X[p + k]) * f; }
      }
      // What holds it reaches so far. Before the links: two corners would tear the cloth between them.
      for (let /*int*/ i = 0; i < this.points; i++) { const /*int*/ o = i * POINT, p = i * 4; if (N[o + FAR] <= 0 || X[p + IM] === 0) continue; const /*int*/ a = toInt(N[o + ANCHOR]) * 4; const x = X[p] - X[a], y = X[p + 1] - X[a + 1], z = X[p + 2] - X[a + 2], d = x * x + y * y + z * z; if (d > N[o + FAR] * N[o + FAR]) { const k = N[o + FAR] / Math.sqrt(d); X[p] = X[a] + x * k; X[p + 1] = X[a + 1] + y * k; X[p + 2] = X[a + 2] + z * k; } }
      const softer = 1.0 / hh; for (let /*int*/ i = 0; i < this.links; i++) {
        const /*int*/ q = i * 2, a = E[q], b = E[q + 1]; const ax = X[a], ay = X[a + 1], az = X[a + 2], ia = X[a + 3], bx = X[b], by = X[b + 1], bz = X[b + 2], ib = X[b + 3], x = bx - ax, y = by - ay, z = bz - az, w = ia + ib, d = Math.sqrt(x * x + y * y + z * z); if (w === 0 || d < 1e-9) continue;
        const m = (d - L[q]) / (d * (w + L[q + 1] * softer)), ma = m * ia, mb = m * ib; X[a] = ax + x * ma; X[a + 1] = ay + y * ma; X[a + 2] = az + z * ma; X[b] = bx - x * mb; X[b + 1] = by - y * mb; X[b + 2] = bz - z * mb;
      }
      for (let /*int*/ i = 0; i < this.points; i++) {
        const /*int*/ o = i * POINT, p = i * 4; if (X[p + IM] === 0) continue;
        for (let /*int*/ n = split[i]; n < first[i + 1]; n++) {
          const /*int*/ t = close[n] * TRIANGLE; const nx = T[t + 9], ny = T[t + 10], nz = T[t + 11], over = (X[p] - T[t]) * nx + (X[p + 1] - T[t + 1]) * ny + (X[p + 2] - T[t + 2]) * nz; if (over >= r) continue; const was = (N[o + WAS] - T[t]) * nx + (N[o + WAS + 1] - T[t + 1]) * ny + (N[o + WAS + 2] - T[t + 2]) * nz; if (was < -r) continue;   // from behind it does not touch
          const /*bool*/ inside = this.nearest(t, X[p], X[p + 1], X[p + 2]); if (inside) { this.push(i, nx, ny, nz, r - over, 0.0, 0.0, 0.0); continue; } const x = X[p] - this.x, y = X[p + 1] - this.y, z = X[p + 2] - this.z, d = Math.sqrt(x * x + y * y + z * z); if (over > 0 && d < r && d > 1e-9) this.push(i, x / d, y / d, z / d, r - d, 0.0, 0.0, 0.0);
        }
        for (let /*int*/ n = first[i]; n < split[i]; n++) {
          const /*int*/ c = close[n] * THING, a = c + BEFORE, b = c + NOW; const deep = Y[close[n] * this.points + i] - this.outside(c, X[p], X[p + 1], X[p + 2], now); if (deep <= 0) continue; const t = this.away, k = 1.0 - t; if (C[c] === 0) this.push(i, this.x, this.y, this.z, deep, ((C[b] - C[a]) * k + (C[b + 3] - C[a + 3]) * t) * part, ((C[b + 1] - C[a + 1]) * k + (C[b + 4] - C[a + 4]) * t) * part, ((C[b + 2] - C[a + 2]) * k + (C[b + 5] - C[a + 5]) * t) * part);
          else this.push(i, this.x, this.y, this.z, deep, (C[b] - C[a]) * part, (C[b + 1] - C[a + 1]) * part, (C[b + 2] - C[a + 2]) * part);
        }
        const sx = N[o + SLOPE], sz = N[o + SLOPE + 1], up = 1.0 / Math.sqrt(1.0 + sx * sx + sz * sz), under = r + (N[o + GROUND] + sx * X[p] + sz * X[p + 2] - X[p + 1]) * up; if (under > 0) this.push(i, -sx * up, up, -sz * up, under, 0.0, 0.0, 0.0);
      }
      const often = 1.0 / h, rub = S[RUB] * h; for (let /*int*/ i = 0; i < this.points; i++) { const /*int*/ o = i * POINT, p = i * 4; const x = (X[p] - N[o + WAS]) * often, y = (X[p + 1] - N[o + WAS + 1]) * often, z = (X[p + 2] - N[o + WAS + 2]) * often, s = Math.sqrt(x * x + y * y + z * z), k = s > 50.0 ? 50.0 / s : s > rub ? 1.0 - rub / s : 0.0; N[o + V] = x * k; N[o + V + 1] = y * k; N[o + V + 2] = z * k; }
    }
    for (let /*int*/ o = 0; o < this.points * POINT; o += POINT) for (let /*int*/ k = 0; k < 3; k++) N[o + FROM + k] = N[o + GOAL + k];
    for (let /*int*/ c = 0; c < this.things * THING; c += THING) for (let /*int*/ k = 0; k < 12; k++) C[c + BEFORE + k] = C[c + NOW + k];
  }
}
