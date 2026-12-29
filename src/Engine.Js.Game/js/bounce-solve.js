// The numbers of js/engine/bounce.js: rays through the triangles of a scene, and what they bring to a grid of points. A browser runs this file; in the exe the
// engine runs it in C#, on several threads: JsBounceSolve.cs, made from this file by `node eng/make-bounce-cs.mjs`. Both give the same bits. So it is written in
// what both languages have: numbers, arrays, methods; types other than double are said in comments; no Math function but sqrt, abs, min, max, floor.
//   T: triangles of all shapes, in the space of their shape. I: their order in the trees. B: the trees of the shapes. M: the things: a shape at a place with a look. J, U: the tree over the things.
//   P: small pictures, 32 x 32 x rgba. L: lights. Y: what comes from the sky along each ray. D: the rays, in SETS that lie between each other: a point takes the next one each time it is looked at. W: how much each ray gives to each direction of irradiance. K, G: which rays make each distance, and how much.
//   O: the points of the grid. R: their irradiance, V: their distances (mean, mean of squares, in cells). Z: what a batch has found, before it is put in R, V and O. S: the whole.
const TRI = 18, NODE = 8, COUNT = 7;                                                    // T: corner, two edges, three uv, colour. B, J: least corner, greatest corner, first (or the left of two children), COUNT (0: has children)
const ROOT = 12, SIDE = 13, COLOR = 14, GLOW = 17, MAP = 20, GLOWMAP = 21, UV = 22, CUT = 28, CAST = 29, LOW = 30, TINTED = 36, THING = 37; // M, at 0: from the world to the shape. SIDE: 0 front 1 back 2 both. LOW: the box in the world
const KIND = 0, PLACE = 1, TOWARDS = 4, POWER = 7, REACH = 10, DECAY = 11, CONE = 12, INNER = 13, SHADE = 14, LIGHT = 15;                    // KIND: 0 from far away, 1 all around, 2 a cone
const SETS = 16, RAYS = 100, EDGE = 8, FACES = 64, WIDE = 12, SPOTS = 144, NEAR = 9, POINT = 5, STATE = 3, AGE = 4, FOUND = 485;                                     // O: how far moved (cells), STATE: 1 good, 0 not looked at, -1 inside something. FOUND: 64 x 3, 144 x 2, POINT
const NX = 0, NY = 1, NZ = 2, STEP = 3, CX = 4, CY = 5, CZ = 6, MIX = 7, SHIFTED = 8, WHOLE = 9, SIDEP = 32;                                              // S: points each way, metres between, the cell at the corner, how much of the new
const toInt = v => v | 0;

export {TRI, NODE, ROOT, SIDE, COLOR, GLOW, MAP, GLOWMAP, UV, CUT, CAST, LOW, TINTED, THING, KIND, PLACE, TOWARDS, POWER, REACH, DECAY, CONE, INNER, SHADE, LIGHT, SETS, RAYS, EDGE, FACES, WIDE, SPOTS, NEAR, POINT, STATE, AGE, FOUND, NX, NY, NZ, STEP, CX, CY, CZ, MIX, SHIFTED, SIDEP};
export class BounceSolve {
  constructor() {
    this.S = new Float64Array(WHOLE); this.D = new Float64Array(SETS * RAYS * 3); this.Y = new Float64Array(SETS * RAYS * 3); this.W = new Float64Array(SETS * FACES * RAYS); this.K = new Int32Array(SETS * SPOTS * NEAR); this.G = new Float64Array(SETS * SPOTS * NEAR);
    this.T = this.B = this.M = this.J = this.P = this.L = this.O = this.R = this.V = this.Z = this.boxes = new Float64Array(0); this.I = this.U = this.batch = new Int32Array(0); this.things = 0; this.lights = 0; this.nodes = 0; this.over = 0;
    this.stack = new Int32Array(128); this.low = new Int32Array(128); this.A = new Float64Array(RAYS * 3); this.Q = new Float64Array(RAYS); this.t = 0; this.hit = 0; this.face = 0; this.a = 0; this.b = 0; this.back = false; this.r = 0; this.g = 0; this.z = 0; this.alpha = 0; this.nx = 0; this.ny = 0; this.nz = 0;
  }
  /** Room for all triangles. The trees begin anew. */
  shapes(count) { this.T = new Float64Array(count * TRI); this.I = new Int32Array(count); this.B = new Float64Array(Math.max(1, 2 * count) * NODE); this.boxes = new Float64Array(count * 6); this.nodes = 0; return {T: this.T}; }
  scenery(things, lights, pictures) { this.things = things; this.lights = lights; this.M = new Float64Array(things * THING); this.U = new Int32Array(things); this.J = new Float64Array(Math.max(1, 2 * things) * NODE); this.L = new Float64Array(lights * LIGHT); return {M: this.M, L: this.L}; }
  lamps(lights) { this.lights = lights; this.L = new Float64Array(lights * LIGHT); return {L: this.L}; }
  pictures(count) { this.P = new Float64Array(count * SIDEP * SIDEP * 4); return {P: this.P}; }
  grid(points, most = points) { this.O = new Float64Array(points * POINT); this.R = new Float64Array(points * FACES * 3); this.V = new Float64Array(points * SPOTS * 2); this.Z = new Float64Array(most * FOUND); this.batch = new Int32Array(most); return {O: this.O, R: this.R, V: this.V, batch: this.batch}; }
  /** The points batch[0..count): looked at, then put down. */
  run(count) { for (let k = 0; k < count; k++) this.look(k); this.put(count); }

  /** What another has found about the points of a list. */
  down(list, Z) { const batch = this.batch, own = this.Z; this.batch = list; this.Z = Z; this.put(list.length); this.batch = batch; this.Z = own; }

  // ---- shared
  /** The tree of the triangles first..first + count: where it begins in B. */
  /*int*/ shape(/*int*/ first, /*int*/ count) {
    const /*double[]*/ T = this.T; const /*double[]*/ X = this.boxes;
    for (let /*int*/ i = first; i < first + count; i++) { const /*int*/ o = i * TRI; const /*int*/ b = i * 6; this.I[i] = i; for (let /*int*/ k = 0; k < 3; k++) { const p = T[o + k], q = p + T[o + 3 + k], r = p + T[o + 6 + k]; X[b + k] = Math.min(p, Math.min(q, r)); X[b + 3 + k] = Math.max(p, Math.max(q, r)); } }
    const /*int*/ root = this.nodes; this.nodes = this.tree(X, this.I, this.B, root, first, count, 4); return root;
  }
  /** The tree over the things. */
  over_() { const /*double[]*/ M = this.M; const /*double[]*/ X = this.world(); for (let /*int*/ i = 0; i < this.things; i++) { this.U[i] = i; for (let /*int*/ k = 0; k < 6; k++) X[i * 6 + k] = M[i * THING + LOW + k]; } this.over = this.things > 0 ? this.tree(X, this.U, this.J, 0, 0, this.things, 1) : 0; }
  /** Halves the boxes at the middle of their widest side, again and again. Gives the next free node. */
  /*int*/ tree(/*double[]*/ X, /*int[]*/ order, /*double[]*/ N, /*int*/ root, /*int*/ first, /*int*/ count, /*int*/ few) {
    const /*int[]*/ stack = this.stack; let /*int*/ free = root + 1; let /*int*/ top = 0; N[root * NODE + 6] = first; N[root * NODE + COUNT] = count; stack[top++] = root;
    while (top > 0) {
      const /*int*/ n = stack[--top] * NODE; const /*int*/ from = toInt(N[n + 6]); const /*int*/ many = toInt(N[n + COUNT]);
      let x0 = 1e30, y0 = 1e30, z0 = 1e30, x1 = -1e30, y1 = -1e30, z1 = -1e30, a0 = 1e30, b0 = 1e30, c0 = 1e30, a1 = -1e30, b1 = -1e30, c1 = -1e30;
      for (let /*int*/ i = from; i < from + many; i++) { const /*int*/ b = order[i] * 6; x0 = Math.min(x0, X[b]); y0 = Math.min(y0, X[b + 1]); z0 = Math.min(z0, X[b + 2]); x1 = Math.max(x1, X[b + 3]); y1 = Math.max(y1, X[b + 4]); z1 = Math.max(z1, X[b + 5]); const x = X[b] + X[b + 3], y = X[b + 1] + X[b + 4], z = X[b + 2] + X[b + 5]; a0 = Math.min(a0, x); b0 = Math.min(b0, y); c0 = Math.min(c0, z); a1 = Math.max(a1, x); b1 = Math.max(b1, y); c1 = Math.max(c1, z); }
      N[n] = x0; N[n + 1] = y0; N[n + 2] = z0; N[n + 3] = x1; N[n + 4] = y1; N[n + 5] = z1; if (many <= few || top > 120) continue;
      const /*int*/ axis = a1 - a0 >= b1 - b0 && a1 - a0 >= c1 - c0 ? 0 : b1 - b0 >= c1 - c0 ? 1 : 2; const middle = axis === 0 ? (a0 + a1) * 0.5 : axis === 1 ? (b0 + b1) * 0.5 : (c0 + c1) * 0.5;
      let /*int*/ up = from; let /*int*/ down = from + many - 1; while (up <= down) { const /*int*/ b = order[up] * 6 + axis; if (X[b] + X[b + 3] < middle) up++; else { const /*int*/ s = order[up]; order[up] = order[down]; order[down] = s; down--; } }
      let /*int*/ left = up - from; if (left === 0 || left === many) left = many >> 1;
      N[n + 6] = free; N[n + COUNT] = 0.0; const /*int*/ c = free * NODE; N[c + 6] = from; N[c + COUNT] = left; N[c + NODE + 6] = from + left; N[c + NODE + COUNT] = many - left; stack[top++] = free; stack[top++] = free + 1; free += 2;
    }
    return free;
  }
  /** Where a ray enters a box, 1e30 when it does not before `far`. */
  /*double*/ enters(/*double[]*/ N, /*int*/ n, ox, oy, oz, ix, iy, iz, far) {
    const a = (N[n] - ox) * ix, b = (N[n + 3] - ox) * ix, c = (N[n + 1] - oy) * iy, d = (N[n + 4] - oy) * iy, e = (N[n + 2] - oz) * iz, f = (N[n + 5] - oz) * iz;
    const near = Math.max(Math.max(Math.min(a, b), Math.min(c, d)), Math.max(Math.min(e, f), 0.0)), away = Math.min(Math.min(Math.max(a, b), Math.max(c, d)), Math.min(Math.max(e, f), far)); return near <= away ? near : 1e30;
  }
  /** The first thing along a ray (any = false), or whether something that casts a shadow is there (any = true). t, hit, face, a, b, back. */
  /*bool*/ trace(ox, oy, oz, dx, dy, dz, far, /*bool*/ any) {
    this.t = far; this.hit = -1; if (this.things === 0) return false; const /*double[]*/ J = this.J; const /*double[]*/ B = this.B; const /*double[]*/ M = this.M; const /*double[]*/ T = this.T; const /*int[]*/ stack = this.stack; const /*int[]*/ low = this.low;
    if (Math.abs(dx) < 1e-12) dx = 1e-12; if (Math.abs(dy) < 1e-12) dy = 1e-12; if (Math.abs(dz) < 1e-12) dz = 1e-12; const ix = 1.0 / dx, iy = 1.0 / dy, iz = 1.0 / dz; let /*int*/ top = 0; if (this.enters(J, 0, ox, oy, oz, ix, iy, iz, far) < 1e30) stack[top++] = 0;
    while (top > 0) {
      const /*int*/ n = stack[--top] * NODE; const /*int*/ many = toInt(J[n + COUNT]); const /*int*/ first = toInt(J[n + 6]);
      if (many === 0) { const /*int*/ c = first * NODE; const p = this.enters(J, c, ox, oy, oz, ix, iy, iz, this.t), q = this.enters(J, c + NODE, ox, oy, oz, ix, iy, iz, this.t); if (p <= q) { if (q < 1e30) stack[top++] = first + 1; if (p < 1e30) stack[top++] = first; } else { if (p < 1e30) stack[top++] = first; stack[top++] = first + 1; } continue; }
      for (let /*int*/ u = first; u < first + many; u++) {
        const /*int*/ thing = this.U[u]; const /*int*/ m = thing * THING; if (any && M[m + CAST] === 0.0) continue; if (this.enters(M, m + LOW, ox, oy, oz, ix, iy, iz, this.t) === 1e30) continue;
        const px = M[m] * ox + M[m + 1] * oy + M[m + 2] * oz + M[m + 3], py = M[m + 4] * ox + M[m + 5] * oy + M[m + 6] * oz + M[m + 7], pz = M[m + 8] * ox + M[m + 9] * oy + M[m + 10] * oz + M[m + 11];
        let ex = M[m] * dx + M[m + 1] * dy + M[m + 2] * dz, ey = M[m + 4] * dx + M[m + 5] * dy + M[m + 6] * dz, ez = M[m + 8] * dx + M[m + 9] * dy + M[m + 10] * dz; if (Math.abs(ex) < 1e-12) ex = 1e-12; if (Math.abs(ey) < 1e-12) ey = 1e-12; if (Math.abs(ez) < 1e-12) ez = 1e-12;
        const jx = 1.0 / ex, jy = 1.0 / ey, jz = 1.0 / ez; let /*int*/ deep = 0; low[deep++] = toInt(M[m + ROOT]);
        while (deep > 0) {
          const /*int*/ k = low[--deep] * NODE; const /*int*/ all = toInt(B[k + COUNT]); const /*int*/ start = toInt(B[k + 6]);
          if (all === 0) { const /*int*/ c = start * NODE; const p = this.enters(B, c, px, py, pz, jx, jy, jz, this.t), q = this.enters(B, c + NODE, px, py, pz, jx, jy, jz, this.t); if (p <= q) { if (q < 1e30) low[deep++] = start + 1; if (p < 1e30) low[deep++] = start; } else { if (p < 1e30) low[deep++] = start; low[deep++] = start + 1; } continue; }
          for (let /*int*/ i = start; i < start + all; i++) {
            const /*int*/ f = this.I[i]; const /*int*/ o = f * TRI; const ux = T[o + 3], uy = T[o + 4], uz = T[o + 5], vx = T[o + 6], vy = T[o + 7], vz = T[o + 8], hx = ey * vz - ez * vy, hy = ez * vx - ex * vz, hz = ex * vy - ey * vx, det = ux * hx + uy * hy + uz * hz; if (det === 0.0) continue;
            const inv = 1.0 / det, sx = px - T[o], sy = py - T[o + 1], sz = pz - T[o + 2], a = (sx * hx + sy * hy + sz * hz) * inv; if (a < 0.0 || a > 1.0) continue;
            const qx = sy * uz - sz * uy, qy = sz * ux - sx * uz, qz = sx * uy - sy * ux, b = (ex * qx + ey * qy + ez * qz) * inv; if (b < 0.0 || a + b > 1.0) continue; const t = (vx * qx + vy * qy + vz * qz) * inv; if (t <= 1e-7 || t >= this.t) continue;
            if (M[m + CUT] > 0.0) { this.paint(m, o, a, b, toInt(M[m + MAP])); if (this.alpha < M[m + CUT]) continue; } if (any) return true;
            this.t = t; this.hit = thing; this.face = f; this.a = a; this.b = b; this.back = det < 0.0;
          }
        }
      }
    }
    return this.hit >= 0;
  }
  /** What a picture has at a place of a triangle: r, g, z (blue), alpha. */
  paint(/*int*/ m, /*int*/ o, a, b, /*int*/ map) {
    this.r = 1.0; this.g = 1.0; this.z = 1.0; this.alpha = 1.0; if (map < 0) return; const /*double[]*/ T = this.T; const /*double[]*/ M = this.M; const /*double[]*/ P = this.P; const c = 1.0 - a - b, u = T[o + 9] * c + T[o + 11] * a + T[o + 13] * b, v = T[o + 10] * c + T[o + 12] * a + T[o + 14] * b;
    let x = M[m + UV] * u + M[m + UV + 1] * v + M[m + UV + 2], y = M[m + UV + 3] * u + M[m + UV + 4] * v + M[m + UV + 5]; x = x - Math.floor(x); y = y - Math.floor(y); const /*int*/ i = Math.min(SIDEP - 1, toInt(x * SIDEP)); const /*int*/ j = Math.min(SIDEP - 1, toInt(y * SIDEP)); const /*int*/ p = ((map * SIDEP + j) * SIDEP + i) * 4; this.r = P[p]; this.g = P[p + 1]; this.z = P[p + 2]; this.alpha = P[p + 3];
  }
  /** The light that leaves what a ray has met, back along it: r, g, z. */
  shade(ox, oy, oz, dx, dy, dz) {
    const /*int*/ m = this.hit * THING; const /*int*/ o = this.face * TRI; const /*double[]*/ M = this.M; const /*double[]*/ T = this.T; const /*double[]*/ L = this.L; const a = this.a, b = this.b, far = this.t, step = this.S[STEP];
    let gr = M[m + GLOW], gg = M[m + GLOW + 1], gb = M[m + GLOW + 2]; if (gr + gg + gb > 0.0) { this.paint(m, o, a, b, toInt(M[m + GLOWMAP])); gr *= this.r; gg *= this.g; gb *= this.z; }
    let cr = M[m + COLOR], cg = M[m + COLOR + 1], cb = M[m + COLOR + 2]; if (cr + cg + cb <= 0.0) { this.r = gr; this.g = gg; this.z = gb; return; }
    this.paint(m, o, a, b, toInt(M[m + MAP])); cr *= this.r; cg *= this.g; cb *= this.z; if (M[m + TINTED] > 0.0) { cr *= T[o + 15]; cg *= T[o + 16]; cb *= T[o + 17]; }
    const lx = T[o + 4] * T[o + 8] - T[o + 5] * T[o + 7], ly = T[o + 5] * T[o + 6] - T[o + 3] * T[o + 8], lz = T[o + 3] * T[o + 7] - T[o + 4] * T[o + 6]; let nx = M[m] * lx + M[m + 4] * ly + M[m + 8] * lz, ny = M[m + 1] * lx + M[m + 5] * ly + M[m + 9] * lz, nz = M[m + 2] * lx + M[m + 6] * ly + M[m + 10] * lz;
    let s = 1.0 / Math.max(1e-30, Math.sqrt(nx * nx + ny * ny + nz * nz)); if (nx * dx + ny * dy + nz * dz > 0.0) s = -s; nx *= s; ny *= s; nz *= s; const off = 0.004 * step + 1e-5 * far, px = ox + dx * far + nx * off, py = oy + dy * far + ny * off, pz = oz + dz * far + nz * off;
    let er = 0.0, eg = 0.0, eb = 0.0;
    for (let /*int*/ i = 0; i < this.lights; i++) {
      const /*int*/ l = i * LIGHT; let wx = L[l + TOWARDS], wy = L[l + TOWARDS + 1], wz = L[l + TOWARDS + 2], away = 1e9, power = 1.0;
      if (L[l + KIND] > 0.0) {
        wx = L[l + PLACE] - px; wy = L[l + PLACE + 1] - py; wz = L[l + PLACE + 2] - pz; away = Math.sqrt(wx * wx + wy * wy + wz * wz); if (away < 1e-6) continue; const one = 1.0 / away; wx *= one; wy *= one; wz *= one;
        if (L[l + REACH] > 0.0) { if (away >= L[l + REACH]) continue; let q = away / L[l + REACH]; q = q * q; q = 1.0 - q * q; power = q * q; } const /*int*/ halves = toInt(L[l + DECAY] * 2.0 + 0.5); let fall = (halves & 1) === 1 ? Math.sqrt(away) : 1.0; for (let /*int*/ h = 0; h < halves >> 1; h++) fall *= away; power /= Math.max(fall, 0.01);
        if (L[l + KIND] === 2.0) { let q = (wx * L[l + TOWARDS] + wy * L[l + TOWARDS + 1] + wz * L[l + TOWARDS + 2] - L[l + CONE]) / Math.max(1e-6, L[l + INNER] - L[l + CONE]); if (q <= 0.0) continue; q = Math.min(1.0, q); power *= q * q * (3.0 - 2.0 * q); }
      }
      const cos = nx * wx + ny * wy + nz * wz; if (cos <= 0.0) continue; power *= cos; if (power * (L[l + POWER] + L[l + POWER + 1] + L[l + POWER + 2]) < 1e-5) continue; if (L[l + SHADE] > 0.0 && this.trace(px, py, pz, wx, wy, wz, away - off, true)) continue;
      er += power * L[l + POWER]; eg += power * L[l + POWER + 1]; eb += power * L[l + POWER + 2];
    }
    this.around(px, py, pz, nx, ny, nz); const k = 0.3183098861837907; this.r = gr + cr * k * (er + this.r); this.g = gg + cg * k * (eg + this.g); this.z = gb + cb * k * (eb + this.z);
  }
  /** Which point of the grid a cell has. The grid goes round: a point keeps its number while the grid moves with the camera. */
  /*int*/ number(/*int*/ x, /*int*/ y, /*int*/ z) { const /*int*/ a = toInt(this.S[NX]); const /*int*/ b = toInt(this.S[NY]); const /*int*/ c = toInt(this.S[NZ]); return (x % a + a) % a + a * ((z % c + c) % c + c * ((y % b + b) % b)); }
  /** The irradiance at a place, from the points around it, as the shader has it: r, g, z. */
  around(px, py, pz, nx, ny, nz) {
    const /*double[]*/ S = this.S; const /*double[]*/ O = this.O; const /*double[]*/ R = this.R; const /*double[]*/ V = this.V; const step = S[STEP]; const /*int*/ cx = toInt(S[CX]); const /*int*/ cy = toInt(S[CY]); const /*int*/ cz = toInt(S[CZ]);
    const ax = px / step - cx - S[SHIFTED], ay = py / step - cy - S[SHIFTED], az = pz / step - cz - S[SHIFTED], gx = Math.max(0.0, Math.min(S[NX] - 1.0, ax)), gy = Math.max(0.0, Math.min(S[NY] - 1.0, ay)), gz = Math.max(0.0, Math.min(S[NZ] - 1.0, az)), hx = Math.max(0.0, Math.min(S[NX] - 1.0, ax + nx * 0.2)), hy = Math.max(0.0, Math.min(S[NY] - 1.0, ay + ny * 0.2)), hz = Math.max(0.0, Math.min(S[NZ] - 1.0, az + nz * 0.2));
    const /*int*/ ix = toInt(Math.min(S[NX] - 2.0, Math.floor(hx))); const /*int*/ iy = toInt(Math.min(S[NY] - 2.0, Math.floor(hy))); const /*int*/ iz = toInt(Math.min(S[NZ] - 2.0, Math.floor(hz)));
    const fx = hx - ix, fy = hy - iy, fz = hz - iz; let all = 0.0, r = 0.0, g = 0.0, b = 0.0; this.octa(nx, ny, nz); const u = this.a * 6.0 + 0.5, v = this.b * 6.0 + 0.5; const /*int*/ ui = toInt(u); const /*int*/ vi = toInt(v); const uf = u - ui, vf = v - vi;
    for (let /*int*/ k = 0; k < 8; k++) {
      const /*int*/ kx = k & 1; const /*int*/ ky = k >> 1 & 1; const /*int*/ kz = k >> 2; const /*int*/ p = this.number(cx + ix + kx, cy + iy + ky, cz + iz + kz); const /*int*/ o = p * POINT; if (O[o + STATE] < 0.5) continue;
      const dx = ix + kx + O[o] - gx, dy = iy + ky + O[o + 1] - gy, dz = iz + kz + O[o + 2] - gz, d = Math.sqrt(dx * dx + dy * dy + dz * dz), turned = d > 1e-6 ? (dx * nx + dy * ny + dz * nz) / d * 0.5 + 0.5 : 1.0;
      let w = (kx === 1 ? fx : 1.0 - fx) * (ky === 1 ? fy : 1.0 - fy) * (kz === 1 ? fz : 1.0 - fz) * (turned * turned + 0.2);
      const qx = hx - gx - dx, qy = hy - gy - dy, qz = hz - gz - dz, q = Math.sqrt(qx * qx + qy * qy + qz * qz); if (q > 1e-6) {
        this.octa(qx / q, qy / q, qz / q); const s = this.a * 10.0 + 0.5, t = this.b * 10.0 + 0.5; const /*int*/ si = toInt(s); const /*int*/ ti = toInt(t); const sf = s - si, tf = t - ti; const /*int*/ e = p * SPOTS * 2 + (ti * WIDE + si) * 2;
        const mean = (V[e] * (1.0 - sf) + V[e + 2] * sf) * (1.0 - tf) + (V[e + WIDE * 2] * (1.0 - sf) + V[e + WIDE * 2 + 2] * sf) * tf; if (q > mean) { const square = (V[e + 1] * (1.0 - sf) + V[e + 3] * sf) * (1.0 - tf) + (V[e + WIDE * 2 + 1] * (1.0 - sf) + V[e + WIDE * 2 + 3] * sf) * tf, spread = Math.abs(square - mean * mean), seen = spread / (spread + (q - mean) * (q - mean)); w *= Math.max(seen * seen * seen, 0.02); }
      }
      w = Math.max(w, 1e-6); if (w < 0.2) w *= w * w * 25.0; all += w; const /*int*/ c = p * FACES * 3 + (vi * EDGE + ui) * 3; const w0 = w * (1.0 - uf) * (1.0 - vf), w1 = w * uf * (1.0 - vf), w2 = w * (1.0 - uf) * vf, w3 = w * uf * vf; const /*int*/ n = EDGE * 3;
      r += R[c] * w0 + R[c + 3] * w1 + R[c + n] * w2 + R[c + n + 3] * w3; g += R[c + 1] * w0 + R[c + 4] * w1 + R[c + n + 1] * w2 + R[c + n + 4] * w3; b += R[c + 2] * w0 + R[c + 5] * w1 + R[c + n + 2] * w2 + R[c + n + 5] * w3;
    }
    const k1 = all > 0.0 ? 1.0 / all : 0.0; this.r = r * k1; this.g = g * k1; this.z = b * k1;
  }
  /** A direction as a place of a square, 0..1: a, b. */
  octa(x, y, z) { const s = 1.0 / (Math.abs(x) + Math.abs(y) + Math.abs(z)); let u = x * s, v = z * s; if (y < 0.0) { const w = u; u = (1.0 - Math.abs(v)) * (w >= 0.0 ? 1.0 : -1.0); v = (1.0 - Math.abs(w)) * (v >= 0.0 ? 1.0 : -1.0); } this.a = u * 0.5 + 0.5; this.b = v * 0.5 + 0.5; }
  /** Whether the ray has met the side of a thing that is not drawn: its inside. */
  /*bool*/ inside() { const side = this.M[this.hit * THING + SIDE]; return side === 0.0 ? this.back : side === 1.0 ? !this.back : false; }
  /** Point batch[k]: moved out of what it is in, then its rays. What they find goes to Z. */
  look(/*int*/ k) {
    const /*double[]*/ S = this.S; const /*double[]*/ D = this.D; const /*double[]*/ Z = this.Z; const /*double[]*/ A = this.A; const /*double[]*/ Q = this.Q; const /*int*/ p = this.batch[k]; const /*int*/ o = p * POINT; const /*int*/ z = k * FOUND; const /*int*/ nx = toInt(S[NX]); const /*int*/ nz = toInt(S[NZ]); const /*int*/ ny = toInt(S[NY]); const step = S[STEP];
    const /*int*/ mx = p % nx; const /*int*/ mz = toInt(p / nx) % nz; const /*int*/ my = toInt(p / (nx * nz)); const /*int*/ cx = toInt(S[CX]); const /*int*/ cy = toInt(S[CY]); const /*int*/ cz = toInt(S[CZ]);
    const x = cx + S[SHIFTED] + ((mx - cx) % nx + nx) % nx, y = cy + S[SHIFTED] + ((my - cy) % ny + ny) % ny, h = cz + S[SHIFTED] + ((mz - cz) % nz + nz) % nz; let ox = this.O[o], oy = this.O[o + 1], oz = this.O[o + 2], state = this.O[o + STATE]; const /*bool*/ fresh = state === 0.0; const age = this.O[o + AGE]; const /*int*/ set = toInt(age) % SETS; const limit = state > 0.0 ? 35 : 25; const far = 1e5; const /*int*/ turns = fresh ? 4 : 1;
    for (let /*int*/ turn = 0; turn < turns; turn++) {
      let /*int*/ backs = 0; let gate = 1e30, close = 1e30; let /*int*/ door = -1; let /*int*/ wall = -1; const wx = (x + ox) * step, wy = (y + oy) * step, wz = (h + oz) * step; const /*bool*/ last = turn === turns - 1;
      for (let /*int*/ i = 0; i < RAYS; i++) {
        const /*int*/ d = i * 3; const /*int*/ e = set * RAYS * 3 + d; const dx = D[e], dy = D[e + 1], dz = D[e + 2]; if (!this.trace(wx, wy, wz, dx, dy, dz, far, false)) { A[d] = this.Y[e]; A[d + 1] = this.Y[e + 1]; A[d + 2] = this.Y[e + 2]; Q[i] = 2.5; continue; }
        const t = this.t / step; Q[i] = Math.min(2.5, t); if (this.inside()) { backs++; if (t < gate) { gate = t; door = e; } A[d] = 0.0; A[d + 1] = 0.0; A[d + 2] = 0.0; Q[i] = Math.min(2.5, t * 0.2); continue; } if (t < close) { close = t; wall = e; }
        if (last) { this.shade(wx, wy, wz, dx, dy, dz); A[d] = this.r; A[d + 1] = this.g; A[d + 2] = this.z; }
      }
      state = backs > limit ? -1.0 : 1.0; if (last) break;
      if (state < 0.0) { const s = gate + 0.12; ox += D[door] * s; oy += D[door + 1] * s; oz += D[door + 2] * s; } else if (close < 0.15) { const s = 0.15 - close; ox -= D[wall] * s; oy -= D[wall + 1] * s; oz -= D[wall + 2] * s; }
      if (Math.abs(ox) > 0.45 || Math.abs(oy) > 0.45 || Math.abs(oz) > 0.45) { if (state < 0.0) { ox = 0.0; oy = 0.0; oz = 0.0; turn = turns - 2; } else { ox = Math.max(-0.45, Math.min(0.45, ox)); oy = Math.max(-0.45, Math.min(0.45, oy)); oz = Math.max(-0.45, Math.min(0.45, oz)); } }
    }
    const mix = fresh ? 1.0 : age < 4.0 ? Math.max(S[MIX], 1.0 / (age + 1.0)) : S[MIX], drop = fresh ? 1.0 : Math.max(0.1, 1.0 / (age + 1.0)); const /*int*/ old = p * FACES * 3; for (let /*int*/ f = 0; f < FACES; f++) { let r = 0.0, g = 0.0, b = 0.0; const /*int*/ w = (set * FACES + f) * RAYS; for (let /*int*/ i = 0; i < RAYS; i++) { const e = this.W[w + i]; if (e === 0.0) continue; r += A[i * 3] * e; g += A[i * 3 + 1] * e; b += A[i * 3 + 2] * e; } const /*int*/ q = f * 3; Z[z + q] = this.R[old + q] + (r - this.R[old + q]) * mix; Z[z + q + 1] = this.R[old + q + 1] + (g - this.R[old + q + 1]) * mix; Z[z + q + 2] = this.R[old + q + 2] + (b - this.R[old + q + 2]) * mix; }
    const /*int*/ v = z + FACES * 3; for (let /*int*/ f = 0; f < SPOTS; f++) { let a = 0.0, b = 0.0; for (let /*int*/ i = 0; i < NEAR; i++) { const /*int*/ n = (set * SPOTS + f) * NEAR + i; const d = Q[this.K[n]], e = this.G[n]; a += d * e; b += d * d * e; } const /*int*/ q = (p * SPOTS + f) * 2; Z[v + f * 2] = this.V[q] + (a - this.V[q]) * drop; Z[v + f * 2 + 1] = this.V[q + 1] + (b - this.V[q + 1]) * drop; }
    const /*int*/ e1 = v + SPOTS * 2; Z[e1] = ox; Z[e1 + 1] = oy; Z[e1 + 2] = oz; Z[e1 + STATE] = state; Z[e1 + AGE] = age + 1.0;
  }
  put(/*int*/ count) { const /*double[]*/ Z = this.Z; for (let /*int*/ k = 0; k < count; k++) { const /*int*/ p = this.batch[k]; const /*int*/ z = k * FOUND; for (let /*int*/ i = 0; i < FACES * 3; i++) this.R[p * FACES * 3 + i] = Z[z + i]; for (let /*int*/ i = 0; i < SPOTS * 2; i++) this.V[p * SPOTS * 2 + i] = Z[z + FACES * 3 + i]; for (let /*int*/ i = 0; i < POINT; i++) this.O[p * POINT + i] = Z[z + FACES * 3 + SPOTS * 2 + i]; } }
  /*double[]*/ world() { return new Float64Array(this.things * 6); }
}
