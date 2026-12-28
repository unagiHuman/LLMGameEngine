// Made by eng/make-bounce-cs.mjs from js/bounce-solve.js. Change that file, not this one.
namespace Engine.Js.Game;

/// <summary>Light that surfaces give to each other (js/engine/bounce.js): the same steps as in the JavaScript, to the last bit.</summary>
internal sealed class JsBounceSolve
{
    public const int TRI = 18, NODE = 8, COUNT = 7;                                                    // T: corner, two edges, three uv, colour. B, J: least corner, greatest corner, first (or the left of two children), COUNT (0: has children)
    public const int ROOT = 12, SIDE = 13, COLOR = 14, GLOW = 17, MAP = 20, GLOWMAP = 21, UV = 22, CUT = 28, CAST = 29, LOW = 30, TINTED = 36, THING = 37; // M, at 0: from the world to the shape. SIDE: 0 front 1 back 2 both. LOW: the box in the world
    public const int KIND = 0, PLACE = 1, TOWARDS = 4, POWER = 7, REACH = 10, DECAY = 11, CONE = 12, INNER = 13, SHADE = 14, LIGHT = 15;                    // KIND: 0 from far away, 1 all around, 2 a cone
    public const int SETS = 16, RAYS = 100, EDGE = 8, FACES = 64, WIDE = 12, SPOTS = 144, NEAR = 9, POINT = 5, STATE = 3, AGE = 4, FOUND = 485;                                     // O: how far moved (cells), STATE: 1 good, 0 not looked at, -1 inside something. FOUND: 64 x 3, 144 x 2, POINT
    public const int NX = 0, NY = 1, NZ = 2, STEP = 3, CX = 4, CY = 5, CZ = 6, MIX = 7, SHIFTED = 8, WHOLE = 9, SIDEP = 32;                                              // S: points each way, metres between, the cell at the corner, how much of the new

    public readonly double[] S = new double[WHOLE], D = new double[SETS * RAYS * 3], Y = new double[SETS * RAYS * 3], W = new double[SETS * FACES * RAYS], G = new double[SETS * SPOTS * NEAR];
    public readonly int[] K = new int[SETS * SPOTS * NEAR];
    public double[] T = [], B = [], M = [], J = [], P = [], L = [], O = [], R = [], V = [], Z = [];
    public int[] batch = [];
    private double[] boxes = [], A = new double[RAYS * 3], Q = new double[RAYS];
    private int[] I = [], U = [], stack = new int[128], low = new int[128];
    private int things, lights, nodes, over, hit, face;
    private double t, a, b, r, g, z, alpha;
    private bool back;

    public void shapes(int count) { T = new double[count * TRI]; I = new int[count]; B = new double[Math.Max(1, 2 * count) * NODE]; boxes = new double[count * 6]; nodes = 0; }
    public void scenery(int things, int lights) { this.things = things; this.lights = lights; M = new double[things * THING]; U = new int[things]; J = new double[Math.Max(1, 2 * things) * NODE]; L = new double[lights * LIGHT]; }
    public void lamps(int lights) { this.lights = lights; L = new double[lights * LIGHT]; }
    public void pictures(int count) { P = new double[count * SIDEP * SIDEP * 4]; }
    public void grid(int points) { O = new double[points * POINT]; R = new double[points * FACES * 3]; V = new double[points * SPOTS * 2]; Z = new double[points * FOUND]; batch = new int[points]; }
    /// <summary>One more that looks at points of the same scene, for another thread.</summary>
    public JsBounceSolve another() { var o = (JsBounceSolve)MemberwiseClone(); (o.A, o.Q, o.stack, o.low) = (new double[RAYS * 3], new double[RAYS], new int[128], new int[128]); return o; }

    // ---- shared
    // The tree of the triangles first..first + count: where it begins in B.
    public int shape(int first, int count) {
      double[] T = this.T; double[] X = this.boxes;
      for (int i = first; i < first + count; i++) { int o = i * TRI; int b = i * 6; this.I[i] = i; for (int k = 0; k < 3; k++) { double p = T[o + k], q = p + T[o + 3 + k], r = p + T[o + 6 + k]; X[b + k] = Math.Min(p, Math.Min(q, r)); X[b + 3 + k] = Math.Max(p, Math.Max(q, r)); } }
      int root = this.nodes; this.nodes = this.tree(X, this.I, this.B, root, first, count, 4); return root;
    }
    // The tree over the things.
    public void over_() { double[] M = this.M; double[] X = this.world(); for (int i = 0; i < this.things; i++) { this.U[i] = i; for (int k = 0; k < 6; k++) X[i * 6 + k] = M[i * THING + LOW + k]; } this.over = this.things > 0 ? this.tree(X, this.U, this.J, 0, 0, this.things, 1) : 0; }
    // Halves the boxes at the middle of their widest side, again and again. Gives the next free node.
    public int tree(double[] X, int[] order, double[] N, int root, int first, int count, int few) {
      int[] stack = this.stack; int free = root + 1; int top = 0; N[root * NODE + 6] = first; N[root * NODE + COUNT] = count; stack[top++] = root;
      while (top > 0) {
        int n = stack[--top] * NODE; int from = (int)(N[n + 6]); int many = (int)(N[n + COUNT]);
        double x0 = 1e30, y0 = 1e30, z0 = 1e30, x1 = -1e30, y1 = -1e30, z1 = -1e30, a0 = 1e30, b0 = 1e30, c0 = 1e30, a1 = -1e30, b1 = -1e30, c1 = -1e30;
        for (int i = from; i < from + many; i++) { int b = order[i] * 6; x0 = Math.Min(x0, X[b]); y0 = Math.Min(y0, X[b + 1]); z0 = Math.Min(z0, X[b + 2]); x1 = Math.Max(x1, X[b + 3]); y1 = Math.Max(y1, X[b + 4]); z1 = Math.Max(z1, X[b + 5]); double x = X[b] + X[b + 3], y = X[b + 1] + X[b + 4], z = X[b + 2] + X[b + 5]; a0 = Math.Min(a0, x); b0 = Math.Min(b0, y); c0 = Math.Min(c0, z); a1 = Math.Max(a1, x); b1 = Math.Max(b1, y); c1 = Math.Max(c1, z); }
        N[n] = x0; N[n + 1] = y0; N[n + 2] = z0; N[n + 3] = x1; N[n + 4] = y1; N[n + 5] = z1; if (many <= few || top > 120) continue;
        int axis = a1 - a0 >= b1 - b0 && a1 - a0 >= c1 - c0 ? 0 : b1 - b0 >= c1 - c0 ? 1 : 2; double middle = axis == 0 ? (a0 + a1) * 0.5 : axis == 1 ? (b0 + b1) * 0.5 : (c0 + c1) * 0.5;
        int up = from; int down = from + many - 1; while (up <= down) { int b = order[up] * 6 + axis; if (X[b] + X[b + 3] < middle) up++; else { int s = order[up]; order[up] = order[down]; order[down] = s; down--; } }
        int left = up - from; if (left == 0 || left == many) left = many >> 1;
        N[n + 6] = free; N[n + COUNT] = 0.0; int c = free * NODE; N[c + 6] = from; N[c + COUNT] = left; N[c + NODE + 6] = from + left; N[c + NODE + COUNT] = many - left; stack[top++] = free; stack[top++] = free + 1; free += 2;
      }
      return free;
    }
    // Where a ray enters a box, 1e30 when it does not before `far`.
    public double enters(double[] N, int n, double ox, double oy, double oz, double ix, double iy, double iz, double far) {
      double a = (N[n] - ox) * ix, b = (N[n + 3] - ox) * ix, c = (N[n + 1] - oy) * iy, d = (N[n + 4] - oy) * iy, e = (N[n + 2] - oz) * iz, f = (N[n + 5] - oz) * iz;
      double near = Math.Max(Math.Max(Math.Min(a, b), Math.Min(c, d)), Math.Max(Math.Min(e, f), 0.0)), away = Math.Min(Math.Min(Math.Max(a, b), Math.Max(c, d)), Math.Min(Math.Max(e, f), far)); return near <= away ? near : 1e30;
    }
    // The first thing along a ray (any = false), or whether something that casts a shadow is there (any = true). t, hit, face, a, b, back.
    public bool trace(double ox, double oy, double oz, double dx, double dy, double dz, double far, bool any) {
      this.t = far; this.hit = -1; if (this.things == 0) return false; double[] J = this.J; double[] B = this.B; double[] M = this.M; double[] T = this.T; int[] stack = this.stack; int[] low = this.low;
      if (Math.Abs(dx) < 1e-12) dx = 1e-12; if (Math.Abs(dy) < 1e-12) dy = 1e-12; if (Math.Abs(dz) < 1e-12) dz = 1e-12; double ix = 1.0 / dx, iy = 1.0 / dy, iz = 1.0 / dz; int top = 0; if (this.enters(J, 0, ox, oy, oz, ix, iy, iz, far) < 1e30) stack[top++] = 0;
      while (top > 0) {
        int n = stack[--top] * NODE; int many = (int)(J[n + COUNT]); int first = (int)(J[n + 6]);
        if (many == 0) { int c = first * NODE; double p = this.enters(J, c, ox, oy, oz, ix, iy, iz, this.t), q = this.enters(J, c + NODE, ox, oy, oz, ix, iy, iz, this.t); if (p <= q) { if (q < 1e30) stack[top++] = first + 1; if (p < 1e30) stack[top++] = first; } else { if (p < 1e30) stack[top++] = first; stack[top++] = first + 1; } continue; }
        for (int u = first; u < first + many; u++) {
          int thing = this.U[u]; int m = thing * THING; if (any && M[m + CAST] == 0.0) continue; if (this.enters(M, m + LOW, ox, oy, oz, ix, iy, iz, this.t) == 1e30) continue;
          double px = M[m] * ox + M[m + 1] * oy + M[m + 2] * oz + M[m + 3], py = M[m + 4] * ox + M[m + 5] * oy + M[m + 6] * oz + M[m + 7], pz = M[m + 8] * ox + M[m + 9] * oy + M[m + 10] * oz + M[m + 11];
          double ex = M[m] * dx + M[m + 1] * dy + M[m + 2] * dz, ey = M[m + 4] * dx + M[m + 5] * dy + M[m + 6] * dz, ez = M[m + 8] * dx + M[m + 9] * dy + M[m + 10] * dz; if (Math.Abs(ex) < 1e-12) ex = 1e-12; if (Math.Abs(ey) < 1e-12) ey = 1e-12; if (Math.Abs(ez) < 1e-12) ez = 1e-12;
          double jx = 1.0 / ex, jy = 1.0 / ey, jz = 1.0 / ez; int deep = 0; low[deep++] = (int)(M[m + ROOT]);
          while (deep > 0) {
            int k = low[--deep] * NODE; int all = (int)(B[k + COUNT]); int start = (int)(B[k + 6]);
            if (all == 0) { int c = start * NODE; double p = this.enters(B, c, px, py, pz, jx, jy, jz, this.t), q = this.enters(B, c + NODE, px, py, pz, jx, jy, jz, this.t); if (p <= q) { if (q < 1e30) low[deep++] = start + 1; if (p < 1e30) low[deep++] = start; } else { if (p < 1e30) low[deep++] = start; low[deep++] = start + 1; } continue; }
            for (int i = start; i < start + all; i++) {
              int f = this.I[i]; int o = f * TRI; double ux = T[o + 3], uy = T[o + 4], uz = T[o + 5], vx = T[o + 6], vy = T[o + 7], vz = T[o + 8], hx = ey * vz - ez * vy, hy = ez * vx - ex * vz, hz = ex * vy - ey * vx, det = ux * hx + uy * hy + uz * hz; if (det == 0.0) continue;
              double inv = 1.0 / det, sx = px - T[o], sy = py - T[o + 1], sz = pz - T[o + 2], a = (sx * hx + sy * hy + sz * hz) * inv; if (a < 0.0 || a > 1.0) continue;
              double qx = sy * uz - sz * uy, qy = sz * ux - sx * uz, qz = sx * uy - sy * ux, b = (ex * qx + ey * qy + ez * qz) * inv; if (b < 0.0 || a + b > 1.0) continue; double t = (vx * qx + vy * qy + vz * qz) * inv; if (t <= 1e-7 || t >= this.t) continue;
              if (M[m + CUT] > 0.0) { this.paint(m, o, a, b, (int)(M[m + MAP])); if (this.alpha < M[m + CUT]) continue; } if (any) return true;
              this.t = t; this.hit = thing; this.face = f; this.a = a; this.b = b; this.back = det < 0.0;
            }
          }
        }
      }
      return this.hit >= 0;
    }
    // What a picture has at a place of a triangle: r, g, z (blue), alpha.
    public void paint(int m, int o, double a, double b, int map) {
      this.r = 1.0; this.g = 1.0; this.z = 1.0; this.alpha = 1.0; if (map < 0) return; double[] T = this.T; double[] M = this.M; double[] P = this.P; double c = 1.0 - a - b, u = T[o + 9] * c + T[o + 11] * a + T[o + 13] * b, v = T[o + 10] * c + T[o + 12] * a + T[o + 14] * b;
      double x = M[m + UV] * u + M[m + UV + 1] * v + M[m + UV + 2], y = M[m + UV + 3] * u + M[m + UV + 4] * v + M[m + UV + 5]; x = x - Math.Floor(x); y = y - Math.Floor(y); int i = Math.Min(SIDEP - 1, (int)(x * SIDEP)); int j = Math.Min(SIDEP - 1, (int)(y * SIDEP)); int p = ((map * SIDEP + j) * SIDEP + i) * 4; this.r = P[p]; this.g = P[p + 1]; this.z = P[p + 2]; this.alpha = P[p + 3];
    }
    // The light that leaves what a ray has met, back along it: r, g, z.
    public void shade(double ox, double oy, double oz, double dx, double dy, double dz) {
      int m = this.hit * THING; int o = this.face * TRI; double[] M = this.M; double[] T = this.T; double[] L = this.L; double a = this.a, b = this.b, far = this.t, step = this.S[STEP];
      double gr = M[m + GLOW], gg = M[m + GLOW + 1], gb = M[m + GLOW + 2]; if (gr + gg + gb > 0.0) { this.paint(m, o, a, b, (int)(M[m + GLOWMAP])); gr *= this.r; gg *= this.g; gb *= this.z; }
      double cr = M[m + COLOR], cg = M[m + COLOR + 1], cb = M[m + COLOR + 2]; if (cr + cg + cb <= 0.0) { this.r = gr; this.g = gg; this.z = gb; return; }
      this.paint(m, o, a, b, (int)(M[m + MAP])); cr *= this.r; cg *= this.g; cb *= this.z; if (M[m + TINTED] > 0.0) { cr *= T[o + 15]; cg *= T[o + 16]; cb *= T[o + 17]; }
      double lx = T[o + 4] * T[o + 8] - T[o + 5] * T[o + 7], ly = T[o + 5] * T[o + 6] - T[o + 3] * T[o + 8], lz = T[o + 3] * T[o + 7] - T[o + 4] * T[o + 6]; double nx = M[m] * lx + M[m + 4] * ly + M[m + 8] * lz, ny = M[m + 1] * lx + M[m + 5] * ly + M[m + 9] * lz, nz = M[m + 2] * lx + M[m + 6] * ly + M[m + 10] * lz;
      double s = 1.0 / Math.Max(1e-30, Math.Sqrt(nx * nx + ny * ny + nz * nz)); if (nx * dx + ny * dy + nz * dz > 0.0) s = -s; nx *= s; ny *= s; nz *= s; double off = 0.004 * step + 1e-5 * far, px = ox + dx * far + nx * off, py = oy + dy * far + ny * off, pz = oz + dz * far + nz * off;
      double er = 0.0, eg = 0.0, eb = 0.0;
      for (int i = 0; i < this.lights; i++) {
        int l = i * LIGHT; double wx = L[l + TOWARDS], wy = L[l + TOWARDS + 1], wz = L[l + TOWARDS + 2], away = 1e9, power = 1.0;
        if (L[l + KIND] > 0.0) {
          wx = L[l + PLACE] - px; wy = L[l + PLACE + 1] - py; wz = L[l + PLACE + 2] - pz; away = Math.Sqrt(wx * wx + wy * wy + wz * wz); if (away < 1e-6) continue; double one = 1.0 / away; wx *= one; wy *= one; wz *= one;
          if (L[l + REACH] > 0.0) { if (away >= L[l + REACH]) continue; double q = away / L[l + REACH]; q = q * q; q = 1.0 - q * q; power = q * q; } int halves = (int)(L[l + DECAY] * 2.0 + 0.5); double fall = (halves & 1) == 1 ? Math.Sqrt(away) : 1.0; for (int h = 0; h < halves >> 1; h++) fall *= away; power /= Math.Max(fall, 0.01);
          if (L[l + KIND] == 2.0) { double q = (wx * L[l + TOWARDS] + wy * L[l + TOWARDS + 1] + wz * L[l + TOWARDS + 2] - L[l + CONE]) / Math.Max(1e-6, L[l + INNER] - L[l + CONE]); if (q <= 0.0) continue; q = Math.Min(1.0, q); power *= q * q * (3.0 - 2.0 * q); }
        }
        double cos = nx * wx + ny * wy + nz * wz; if (cos <= 0.0) continue; power *= cos; if (power * (L[l + POWER] + L[l + POWER + 1] + L[l + POWER + 2]) < 1e-5) continue; if (L[l + SHADE] > 0.0 && this.trace(px, py, pz, wx, wy, wz, away - off, true)) continue;
        er += power * L[l + POWER]; eg += power * L[l + POWER + 1]; eb += power * L[l + POWER + 2];
      }
      this.around(px, py, pz, nx, ny, nz); double k = 0.3183098861837907; this.r = gr + cr * k * (er + this.r); this.g = gg + cg * k * (eg + this.g); this.z = gb + cb * k * (eb + this.z);
    }
    // Which point of the grid a cell has. The grid goes round: a point keeps its number while the grid moves with the camera.
    public int number(int x, int y, int z) { int a = (int)(this.S[NX]); int b = (int)(this.S[NY]); int c = (int)(this.S[NZ]); return (x % a + a) % a + a * ((z % c + c) % c + c * ((y % b + b) % b)); }
    // The irradiance at a place, from the points around it, as the shader has it: r, g, z.
    public void around(double px, double py, double pz, double nx, double ny, double nz) {
      double[] S = this.S; double[] O = this.O; double[] R = this.R; double[] V = this.V; double step = S[STEP]; int cx = (int)(S[CX]); int cy = (int)(S[CY]); int cz = (int)(S[CZ]);
      double ax = px / step - cx - S[SHIFTED], ay = py / step - cy - S[SHIFTED], az = pz / step - cz - S[SHIFTED], gx = Math.Max(0.0, Math.Min(S[NX] - 1.0, ax)), gy = Math.Max(0.0, Math.Min(S[NY] - 1.0, ay)), gz = Math.Max(0.0, Math.Min(S[NZ] - 1.0, az)), hx = Math.Max(0.0, Math.Min(S[NX] - 1.0, ax + nx * 0.2)), hy = Math.Max(0.0, Math.Min(S[NY] - 1.0, ay + ny * 0.2)), hz = Math.Max(0.0, Math.Min(S[NZ] - 1.0, az + nz * 0.2));
      int ix = (int)(Math.Min(S[NX] - 2.0, Math.Floor(hx))); int iy = (int)(Math.Min(S[NY] - 2.0, Math.Floor(hy))); int iz = (int)(Math.Min(S[NZ] - 2.0, Math.Floor(hz)));
      double fx = hx - ix, fy = hy - iy, fz = hz - iz; double all = 0.0, r = 0.0, g = 0.0, b = 0.0; this.octa(nx, ny, nz); double u = this.a * 6.0 + 0.5, v = this.b * 6.0 + 0.5; int ui = (int)(u); int vi = (int)(v); double uf = u - ui, vf = v - vi;
      for (int k = 0; k < 8; k++) {
        int kx = k & 1; int ky = k >> 1 & 1; int kz = k >> 2; int p = this.number(cx + ix + kx, cy + iy + ky, cz + iz + kz); int o = p * POINT; if (O[o + STATE] < 0.5) continue;
        double dx = ix + kx + O[o] - gx, dy = iy + ky + O[o + 1] - gy, dz = iz + kz + O[o + 2] - gz, d = Math.Sqrt(dx * dx + dy * dy + dz * dz), turned = d > 1e-6 ? (dx * nx + dy * ny + dz * nz) / d * 0.5 + 0.5 : 1.0;
        double w = (kx == 1 ? fx : 1.0 - fx) * (ky == 1 ? fy : 1.0 - fy) * (kz == 1 ? fz : 1.0 - fz) * (turned * turned + 0.2);
        double qx = hx - gx - dx, qy = hy - gy - dy, qz = hz - gz - dz, q = Math.Sqrt(qx * qx + qy * qy + qz * qz); if (q > 1e-6) {
          this.octa(qx / q, qy / q, qz / q); double s = this.a * 10.0 + 0.5, t = this.b * 10.0 + 0.5; int si = (int)(s); int ti = (int)(t); double sf = s - si, tf = t - ti; int e = p * SPOTS * 2 + (ti * WIDE + si) * 2;
          double mean = (V[e] * (1.0 - sf) + V[e + 2] * sf) * (1.0 - tf) + (V[e + WIDE * 2] * (1.0 - sf) + V[e + WIDE * 2 + 2] * sf) * tf; if (q > mean) { double square = (V[e + 1] * (1.0 - sf) + V[e + 3] * sf) * (1.0 - tf) + (V[e + WIDE * 2 + 1] * (1.0 - sf) + V[e + WIDE * 2 + 3] * sf) * tf, spread = Math.Abs(square - mean * mean), seen = spread / (spread + (q - mean) * (q - mean)); w *= Math.Max(seen * seen * seen, 0.02); }
        }
        w = Math.Max(w, 1e-6); if (w < 0.2) w *= w * w * 25.0; all += w; int c = p * FACES * 3 + (vi * EDGE + ui) * 3; double w0 = w * (1.0 - uf) * (1.0 - vf), w1 = w * uf * (1.0 - vf), w2 = w * (1.0 - uf) * vf, w3 = w * uf * vf; int n = EDGE * 3;
        r += R[c] * w0 + R[c + 3] * w1 + R[c + n] * w2 + R[c + n + 3] * w3; g += R[c + 1] * w0 + R[c + 4] * w1 + R[c + n + 1] * w2 + R[c + n + 4] * w3; b += R[c + 2] * w0 + R[c + 5] * w1 + R[c + n + 2] * w2 + R[c + n + 5] * w3;
      }
      double k1 = all > 0.0 ? 1.0 / all : 0.0; this.r = r * k1; this.g = g * k1; this.z = b * k1;
    }
    // A direction as a place of a square, 0..1: a, b.
    public void octa(double x, double y, double z) { double s = 1.0 / (Math.Abs(x) + Math.Abs(y) + Math.Abs(z)); double u = x * s, v = z * s; if (y < 0.0) { double w = u; u = (1.0 - Math.Abs(v)) * (w >= 0.0 ? 1.0 : -1.0); v = (1.0 - Math.Abs(w)) * (v >= 0.0 ? 1.0 : -1.0); } this.a = u * 0.5 + 0.5; this.b = v * 0.5 + 0.5; }
    // Whether the ray has met the side of a thing that is not drawn: its inside.
    public bool inside() { double side = this.M[this.hit * THING + SIDE]; return side == 0.0 ? this.back : side == 1.0 ? !this.back : false; }
    // Point batch[k]: moved out of what it is in, then its rays. What they find goes to Z.
    public void look(int k) {
      double[] S = this.S; double[] D = this.D; double[] Z = this.Z; double[] A = this.A; double[] Q = this.Q; int p = this.batch[k]; int o = p * POINT; int z = k * FOUND; int nx = (int)(S[NX]); int nz = (int)(S[NZ]); int ny = (int)(S[NY]); double step = S[STEP];
      int mx = p % nx; int mz = (int)(p / nx) % nz; int my = (int)(p / (nx * nz)); int cx = (int)(S[CX]); int cy = (int)(S[CY]); int cz = (int)(S[CZ]);
      double x = cx + S[SHIFTED] + ((mx - cx) % nx + nx) % nx, y = cy + S[SHIFTED] + ((my - cy) % ny + ny) % ny, h = cz + S[SHIFTED] + ((mz - cz) % nz + nz) % nz; double ox = this.O[o], oy = this.O[o + 1], oz = this.O[o + 2], state = this.O[o + STATE]; bool fresh = state == 0.0; double age = this.O[o + AGE]; int set = (int)(age) % SETS; double limit = state > 0.0 ? 35 : 25; double far = 1e5; int turns = fresh ? 4 : 1;
      for (int turn = 0; turn < turns; turn++) {
        int backs = 0; double gate = 1e30, close = 1e30; int door = -1; int wall = -1; double wx = (x + ox) * step, wy = (y + oy) * step, wz = (h + oz) * step; bool last = turn == turns - 1;
        for (int i = 0; i < RAYS; i++) {
          int d = i * 3; int e = set * RAYS * 3 + d; double dx = D[e], dy = D[e + 1], dz = D[e + 2]; if (!this.trace(wx, wy, wz, dx, dy, dz, far, false)) { A[d] = this.Y[e]; A[d + 1] = this.Y[e + 1]; A[d + 2] = this.Y[e + 2]; Q[i] = 2.5; continue; }
          double t = this.t / step; Q[i] = Math.Min(2.5, t); if (this.inside()) { backs++; if (t < gate) { gate = t; door = e; } A[d] = 0.0; A[d + 1] = 0.0; A[d + 2] = 0.0; Q[i] = Math.Min(2.5, t * 0.2); continue; } if (t < close) { close = t; wall = e; }
          if (last) { this.shade(wx, wy, wz, dx, dy, dz); A[d] = this.r; A[d + 1] = this.g; A[d + 2] = this.z; }
        }
        state = backs > limit ? -1.0 : 1.0; if (last) break;
        if (state < 0.0) { double s = gate + 0.12; ox += D[door] * s; oy += D[door + 1] * s; oz += D[door + 2] * s; } else if (close < 0.15) { double s = 0.15 - close; ox -= D[wall] * s; oy -= D[wall + 1] * s; oz -= D[wall + 2] * s; }
        if (Math.Abs(ox) > 0.45 || Math.Abs(oy) > 0.45 || Math.Abs(oz) > 0.45) { if (state < 0.0) { ox = 0.0; oy = 0.0; oz = 0.0; turn = turns - 2; } else { ox = Math.Max(-0.45, Math.Min(0.45, ox)); oy = Math.Max(-0.45, Math.Min(0.45, oy)); oz = Math.Max(-0.45, Math.Min(0.45, oz)); } }
      }
      double mix = fresh ? 1.0 : age < 4.0 ? Math.Max(S[MIX], 1.0 / (age + 1.0)) : S[MIX], drop = fresh ? 1.0 : Math.Max(0.1, 1.0 / (age + 1.0)); int old = p * FACES * 3; for (int f = 0; f < FACES; f++) { double r = 0.0, g = 0.0, b = 0.0; int w = (set * FACES + f) * RAYS; for (int i = 0; i < RAYS; i++) { double e = this.W[w + i]; if (e == 0.0) continue; r += A[i * 3] * e; g += A[i * 3 + 1] * e; b += A[i * 3 + 2] * e; } int q = f * 3; Z[z + q] = this.R[old + q] + (r - this.R[old + q]) * mix; Z[z + q + 1] = this.R[old + q + 1] + (g - this.R[old + q + 1]) * mix; Z[z + q + 2] = this.R[old + q + 2] + (b - this.R[old + q + 2]) * mix; }
      int v = z + FACES * 3; for (int f = 0; f < SPOTS; f++) { double a = 0.0, b = 0.0; for (int i = 0; i < NEAR; i++) { int n = (set * SPOTS + f) * NEAR + i; double d = Q[this.K[n]], e = this.G[n]; a += d * e; b += d * d * e; } int q = (p * SPOTS + f) * 2; Z[v + f * 2] = this.V[q] + (a - this.V[q]) * drop; Z[v + f * 2 + 1] = this.V[q + 1] + (b - this.V[q + 1]) * drop; }
      int e1 = v + SPOTS * 2; Z[e1] = ox; Z[e1 + 1] = oy; Z[e1 + 2] = oz; Z[e1 + STATE] = state; Z[e1 + AGE] = age + 1.0;
    }
    public void put(int count) { double[] Z = this.Z; for (int k = 0; k < count; k++) { int p = this.batch[k]; int z = k * FOUND; for (int i = 0; i < FACES * 3; i++) this.R[p * FACES * 3 + i] = Z[z + i]; for (int i = 0; i < SPOTS * 2; i++) this.V[p * SPOTS * 2 + i] = Z[z + FACES * 3 + i]; for (int i = 0; i < POINT; i++) this.O[p * POINT + i] = Z[z + FACES * 3 + SPOTS * 2 + i]; } }
    public double[] world() { return new double[this.things * 6]; }
}
