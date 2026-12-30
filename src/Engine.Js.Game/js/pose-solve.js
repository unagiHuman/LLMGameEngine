// Grounded walking without a clip or another pose. JS reference for eng/make-pose-cs.mjs.
// PoseSolve has no objects from the page. All arithmetic is double, including rotations.
// The adapter below fills one native Float64Array per model. The ordinary JS path
// (including the web) needs neither a host nor a second copy of the rig.
//
// A[0..63] step inputs and continuing state, [64..127] measurements,
// [128..223] four feet, then one row per bone (parent before child).
// A foot has sole, normal, yaw, air, s, u, ground height, pitch/landing state,
// then dimensions and (for animals) the first joint and length of its chain.
// A bone has parent, role, local TRS, rest data and output quaternion + position.
// Common inputs 0..19: dt, first, scale, yaw, time, go, phase, duty,
// speed, spin, vx, vz, -, rootY, -, running, run/rate, carryY, lively, bounce.
// 20..31: settings and orientation for the person, gait and wag for the animal.
// 32..47 are the spring histories read back when we leave the walking path.
// 64..78: frame, lengths and rig indices. 80..106: legs or head in model space.
// In a bone row, slots 12..18 hold canonical rotation, side, share, parent part
// (animal: tail history and hip offset). Slots 22..23 are an independent table
// of animal joints in chain order. The last eight slots hold the local result.
const FEET = 128, FOOT = 24, BONES = 224, BONE = 32;
const index = Math.trunc;
class V {
  constructor(x, y, z) { this.x = x; this.y = y; this.z = z; }
}
class Q {
  constructor(x, y, z, w) { this.x = x; this.y = y; this.z = z; this.w = w; }
}

// -- math (also used as value types in C#)
function clamp(x, a, b) { return Math.min(b, Math.max(a, x)); }
function mix(a, b, t) { return a + (b - a) * t; }
function smooth(t) { return t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t); }
function near(dt, t) { return 1 - Math.exp(-dt / t); }
function wave(t) { return Math.cos(2 * Math.PI * t); }
function /*V*/ plus(/*V*/ a, /*V*/ b) { return new V(a.x + b.x, a.y + b.y, a.z + b.z); }
function /*V*/ sub(/*V*/ a, /*V*/ b) { return new V(a.x - b.x, a.y - b.y, a.z - b.z); }
function /*V*/ mul(/*V*/ a, /*V*/ b) { return new V(a.x * b.x, a.y * b.y, a.z * b.z); }
function /*V*/ scale(/*V*/ a, k) { return new V(a.x * k, a.y * k, a.z * k); }
function /*V*/ mid(/*V*/ a, /*V*/ b) { return scale(plus(a, b), .5); }
function dot(/*V*/ a, /*V*/ b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
function lengthOf(/*V*/ a) { return Math.sqrt(dot(a, a)); }
function /*V*/ unitV(/*V*/ a) { const n = lengthOf(a); return scale(a, n > 0 ? 1 / n : 1); }
function /*V*/ cross(/*V*/ a, /*V*/ b) { return new V(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x); }
function /*V*/ rotate(/*V*/ v, /*Q*/ q) {
  const tx = 2 * (q.y * v.z - q.z * v.y), ty = 2 * (q.z * v.x - q.x * v.z), tz = 2 * (q.x * v.y - q.y * v.x);
  return new V(v.x + q.w * tx + q.y * tz - q.z * ty, v.y + q.w * ty + q.z * tx - q.x * tz, v.z + q.w * tz + q.x * ty - q.y * tx);
}
function /*Q*/ product(/*Q*/ a, /*Q*/ b) {
  return new Q(a.x * b.w + a.w * b.x + a.y * b.z - a.z * b.y, a.y * b.w + a.w * b.y + a.z * b.x - a.x * b.z,
    a.z * b.w + a.w * b.z + a.x * b.y - a.y * b.x, a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
}
function /*Q*/ inverse(/*Q*/ q) { return new Q(-q.x, -q.y, -q.z, q.w); }
function /*Q*/ axis(/*V*/ a, t) { const s = Math.sin(t / 2); return new Q(a.x * s, a.y * s, a.z * s, Math.cos(t / 2)); }
function /*Q*/ rx(t) { return new Q(Math.sin(t / 2), 0, 0, Math.cos(t / 2)); }
function /*Q*/ ry(t) { return new Q(0, Math.sin(t / 2), 0, Math.cos(t / 2)); }
function /*Q*/ rz(t) { return new Q(0, 0, Math.sin(t / 2), Math.cos(t / 2)); }
function /*Q*/ normal(/*Q*/ q) {
  const n = Math.sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
  if (n === 0) return new Q(0, 0, 0, 1);
  const k = 1 / n;
  return new Q(q.x * k, q.y * k, q.z * k, q.w * k);
}
function /*Q*/ between(/*V*/ a, /*V*/ b) {
  const w = dot(a, b) + 1;
  if (w < 2.220446049250313e-16) return normal(Math.abs(a.x) > Math.abs(a.z) ? new Q(-a.y, a.x, 0, 0) : new Q(0, -a.z, a.y, 0));
  const c = cross(a, b);
  return normal(new Q(c.x, c.y, c.z, w));
}
function /*Q*/ basis(/*V*/ x, /*V*/ down) {
  const y = scale(down, -1);
  const z = cross(x, y);
  const trace = x.x + y.y + z.z;
  if (trace > 0) {
    const s = .5 / Math.sqrt(trace + 1);
    return new Q((y.z - z.y) * s, (z.x - x.z) * s, (x.y - y.x) * s, .25 / s);
  }
  if (x.x > y.y && x.x > z.z) {
    const s = 2 * Math.sqrt(1 + x.x - y.y - z.z);
    return new Q(.25 * s, (y.x + x.y) / s, (z.x + x.z) / s, (y.z - z.y) / s);
  }
  if (y.y > z.z) {
    const s = 2 * Math.sqrt(1 + y.y - x.x - z.z);
    return new Q((y.x + x.y) / s, .25 * s, (z.y + y.z) / s, (z.x - x.z) / s);
  }
  const k = 2 * Math.sqrt(1 + z.z - x.x - y.y);
  return new Q((z.x + x.z) / k, (z.y + y.z) / k, .25 * k, (x.y - y.x) / k);
}

// -- solver
export class PoseSolve {
  constructor(count) {
    this.count = count;
    this.A = new Float64Array(BONES + count * BONE);
    for (const key of ['P','P0','Rot','Q0','scales','turn','by','point','bend','along','flat','angle']) this[key] = new Array(count);
    this.goal = new Array(4); this.paw = new Array(4); this.pitch = new Array(4);
  }

  // -- shared
  /*V*/ v(/*int*/ i) { return new V(this.A[i], this.A[i + 1], this.A[i + 2]); }
  /*Q*/ q(/*int*/ i) { return new Q(this.A[i], this.A[i + 1], this.A[i + 2], this.A[i + 3]); }
  putV(/*int*/ i, /*V*/ v) { this.A[i] = v.x; this.A[i + 1] = v.y; this.A[i + 2] = v.z; }
  putQ(/*int*/ i, /*Q*/ q) { this.A[i] = q.x; this.A[i + 1] = q.y; this.A[i + 2] = q.z; this.A[i + 3] = q.w; }
  /*double*/ ease(/*int*/ i, value, time) { return this.A[i] += (value - this.A[i]) * (this.A[1] !== 0 ? 1 : near(this.A[0], time)); }

  // Body: chest, head and arms counter the motion of the legs.
  body() {
    const A = this.A;
    const dt = A[0], size = A[2], yaw = A[3], t = A[4], go = A[5], phase = A[6], duty = A[7], speed = A[8], spin = A[9];
    const vx = A[10], vz = A[11], y = A[13], leg = A[68], L = leg * size, lively = A[18], bounce = A[19], armSwing = A[20], leaning = A[21], crouch = A[22];
    const first = A[1] !== 0;
    const run = this.ease(32, A[16], .09), sin = Math.sin(yaw), cos = Math.cos(yaw), forward = vx * sin + vz * cos;
    const froude = speed / Math.sqrt(9.81 * L), fast = clamp(froude, 0, 2.2);
    if (dt > 0) {
      let x = (vx - A[35]) * (1 / dt), z = (vz - A[36]) * (1 / dt);
      if (first || Math.sqrt(x * x + z * z) > 60) x = z = 0;
      A[33] = mix(A[33], x, near(dt, .16)); A[34] = mix(A[34], z, near(dt, .16)); A[35] = vx; A[36] = vz;
    }
    const ax = clamp((A[33] * cos - A[34] * sin) / 9.81, -.5, .5), az = clamp((A[33] * sin + A[34] * cos) / 9.81, -.5, .5);
    const to = clamp((A[FEET + 11] - A[FEET + FOOT + 11]) / 2, -.75, .75);
    const swing = A[37] = first ? to : A[37] + clamp(to - A[37], -8 * dt, 8 * dt);
    if (Math.abs(swing) > .08) A[38] = Math.sign(swing);
    const air = Math.sin(t * 2 * Math.PI * (.24 + .25 * Math.min(1, fast))), still = (1 - go) * lively, shift = Math.sin(t * .55) * .6 + Math.sin(t * .23 + 1) * .4;
    const lean = leaning * (.035 * Math.min(1, fast * 2) * go + run * (.07 + .07 * fast)) * (forward < 0 ? -.5 : 1);
    const roll = go * (1 - .3 * run) * wave(phase - duty / 2) * .055;
    const hb = lean * .55 + clamp(az * .55, -.18, .28) * leaning + crouch * .24, cb = lean * .35 + crouch * .3, sb = lean * .25 + crouch * .22;
    const hl = clamp(ax * .5, -.3, .3) * leaning + roll - still * shift * .03, sl = -roll * .9 + still * shift * .022;
    const ht = -swing * mix(.28, .4, run), st = swing * mix(.2, .3, run), ct = swing * mix(.34, .5, run) * armSwing, nt = -(ht + st + ct) * .45, nb = -(hb + sb + cb) * .42;
    const hips = product(product(ry(ht), rx(hb)), rz(-hl));
    const head = product(product(ry(nt * 1.1 + (clamp(spin * .06, -.3, .3) + still * Math.sin(t * .37) * .06)), rx(nb * .95)), rz((hl + sl) * .8));
    for (let i = 0; i < this.count; i++) {
      const j = BONES + i * BONE;
      const role = index(A[j + 1]);
      if (role === 0 || (role >= 10 && role <= 13)) continue;
      const side = A[j + 16], share = A[j + 17], f = -side * swing * armSwing;
      let q = hips;
      if (role === 2) q = product(product(ry(st * share), rx(sb * share)), rz(-sl * share));
      if (role === 3) q = product(ry(ct), rx(cb - .014 * lively * air));
      if (role === 4) q = product(ry(nt * share), rx(nb * share));
      if (role === 5) q = head;
      if (role === 6) q = product(rz(side * (.012 * lively * air + .03 * run)), ry(-side * (f * .12)));
      if (role === 7) {
        const a = f * mix(1.05, 1.5, run) + mix(.02, -.12, run) * go + crouch * .35 - hb * .5;
        const b = .1 + .07 * run + .03 * crouch + clamp(-side * ax, 0, .4) * .5;
        q = product(product(rx(-a), rz(side * (b - Math.PI / 2))), rx(side * (-.15 * run)));
      }
      if (role === 8) q = ry(-side * (.2 + go * .12 + run * 1.2 + Math.max(0, f) * mix(.5, .7, run) + crouch * .7));
      if (role === 9) q = rz(-side * .06);
      if (role === 14) q = rz(-side * 1.35 * mix(.22, .6, run));
      if (role === 15) q = ry(-side * .45 * mix(.22, .6, run));
      const above = index(A[j + 18]);
      this.by[i] = above < 0 ? q : product(this.by[above], q);
    }

    // Vertical spring and the small sideways shift above the supporting foot.
    const low = Math.min(A[FEET + 10] - y, A[FEET + FOOT + 10] - y), mean = (A[FEET + 12] - y + (A[FEET + FOOT + 12] - y)) / 2;
    const want = y + clamp(mix(low, mean, .35 + .4 * run), -.45 * L, .3 * L);
    if (first || Math.abs(want - A[39]) > 1.3 * L) {
      A[39] = first ? want : mix(A[39] + (y - A[41]), want, near(dt, .05)); A[40] = 0;
    } else {
      const part = near(dt, .075), next = A[39] + A[17] + A[40] * dt, miss = want - next;
      A[39] = next + miss * part * (2 - part); if (dt > 0) A[40] += miss * part * part / dt;
    }
    A[41] = y;
    const w = wave(2 * (phase - duty / 2)), bob = go * bounce * mix(.012 * w, -.04 * (.7 + .3 * fast) * w, run);
    const xh = A[69] + leg * (go * (1 - run * .7) * .028 * wave(phase - duty / 2) + still * shift * .03);
    const yh = A[70] + (A[39] - y) / size + leg * (-.012 - .012 * go - .035 * run - .4 * crouch + bob);
    const zh = A[71] - leg * (crouch * .1 + run * .03) + leg * .06 * clamp(az, -.4, .4);
    const middle = new V(xh, yh, zh);
    this.putV(43, plus(rotate(this.v(72), hips), middle));
    this.humanLegs(hips, middle, Math.min(1, froude * 2.2) * go * (forward < -.1 * L ? .35 : 1), run);
  }

  /*V*/ ankle(p, /*Q*/ foot, /*V*/ toe) {
    const z = p >= 0 ? -this.A[76] : this.A[77];
    const v = rotate(new V(0, this.A[75], z), rx(p));
    return plus(rotate(new V(v.x, v.y, v.z - z), foot), toe);
  }

  humanLegs(/*Q*/ hips, /*V*/ middle, amp, run) {
    const A = this.A;
    const frame = this.q(64);
    const back = inverse(this.q(24));
    const front = new V(0, 0, 1);
    let drop = 0.0;
    for (let i = 0; i < 2; i++) {
      const j = FEET + FOOT * i;
      const air = A[j + 7] !== 0;
      const s = A[j + 8], u = A[j + 9], land = -mix(.3, .06, run) * amp;
      let p = 0.0;
      if (air) {
        p = s < .55 ? mix(A[j + 13], run * .35 * amp, smooth(s / .55)) : mix(run * .35 * amp, land, smooth((s - .55) / .45));
        A[j + 14] = land;
      } else {
        p = A[15] !== 0 ? mix(.72, .95, run) * amp * Math.pow(smooth((u - .5) / .5), 1.3) : 0;
        if (u < .16 && A[j + 14] !== 0) p += A[j + 14] * (1 - smooth(u / .16)); else A[j + 14] = 0;
      }
      const foot = product(back, product(between(new V(0, 1, 0), this.v(j + 3)), ry(A[j + 6])));
      const toe = this.v(j);
      const hip = plus(rotate(this.v(j + 15), hips), middle);
      const full = (A[j + 18] + A[j + 19]) * .9985;
      A[28 + i] = p;
      let goal = this.ankle(p, foot, toe);
      if (!air && lengthOf(sub(goal, hip)) > full && dot(sub(hip, goal), rotate(front, foot)) > 0) {
        let lo = p, hi = Math.max(p, 1.15);
        if (lengthOf(sub(this.ankle(hi, foot, toe), hip)) < full) {
          for (let n = 0; n < 9; n++) {
            const m = (lo + hi) / 2;
            if (lengthOf(sub(this.ankle(m, foot, toe), hip)) > full) lo = m; else hi = m;
          }
        }
        p = hi; goal = this.ankle(p, foot, toe);
      }
      this.goal[i] = goal; this.pitch[i] = p; this.paw[i] = foot;
      A[30 + i] = p;
      this.putV(80 + 10 * i, goal); this.putQ(83 + 10 * i, foot); this.putV(87 + 10 * i, hip);
      if (!air) {
        A[j + 13] = p;
        const flat = Math.min(Math.hypot(goal.x - hip.x, goal.z - hip.z), full);
        drop = Math.max(drop, hip.y - goal.y - Math.sqrt(Math.max(0, full * full - flat * flat)));
      }
    }
    drop = clamp(drop, 0, .3 * A[68]);
    A[42] = mix(A[42], drop, drop > A[42] ? .5 : .12);
    const center = new V(middle.x, middle.y - A[42], middle.z);
    for (let i = 0; i < 2; i++) {
      const j = FEET + FOOT * i;
      const hip = plus(rotate(this.v(j + 15), hips), center);
      const upper = A[j + 18], lower = A[j + 19];
      const delta = sub(this.goal[i], hip);
      const far = clamp(lengthOf(delta), Math.abs(upper - lower) + .02 * upper, (upper + lower) * .9996);
      const d = unitV(delta);
      const face = plus(scale(rotate(front, this.paw[i]), .55), scale(rotate(front, hips), .45));
      const pole = unitV(plus(face, scale(d, -dot(face, d))));
      const x = clamp((upper * upper + far * far - lower * lower) / (2 * upper * far), -1, 1);
      const thigh = plus(scale(d, x), scale(pole, Math.sqrt(1 - x * x)));
      const shin = unitV(plus(scale(d, far), scale(thigh, -upper)));
      const side = unitV(cross(pole, d));
      this.by[index(A[j + 20])] = basis(side, thigh);
      this.by[index(A[j + 21])] = basis(side, shin);
      const foot = product(this.paw[i], rx(this.pitch[i]));
      if (A[j + 22] >= 0) this.by[index(A[j + 22])] = foot;
      if (A[j + 23] >= 0) this.by[index(A[j + 23])] = product(foot, rx(-Math.max(0, this.pitch[i])));
    }
    // Back to bone space. Only the pelvis moves relative to its parent.
    for (let i = 0; i < this.count; i++) {
      const j = BONES + BONE * i;
      const parent = index(A[j]);
      const q = parent >= 0 ? this.Rot[parent] : new Q(0, 0, 0, 1);
      let local = this.q(j + 5);
      if (A[j + 1] !== 0) {
        local = normal(product(inverse(q), product(product(frame, this.by[i]), this.q(j + 12))));
        this.putQ(j + 24, local);
        if (A[j + 1] === 1) {
          const p = parent >= 0 ? this.P[parent] : new V(0, 0, 0);
          const s = parent >= 0 ? this.scales[parent] : new V(1, 1, 1);
          const v = rotate(sub(rotate(center, frame), p), inverse(q));
          this.putV(j + 28, new V(v.x / s.x, v.y / s.y, v.z / s.z));
        }
      }
      this.Rot[i] = product(q, local);
      if (i < A[78]) {
        const p = parent >= 0 ? this.P[parent] : new V(0, 0, 0);
        const s = parent >= 0 ? this.scales[parent] : new V(1, 1, 1);
        this.P[i] = plus(p, rotate(mul(this.v(j + 2), s), q));
        this.scales[i] = mul(s, this.v(j + 9));
      }
    }
  }

  // Animal: read the unposed tree each step. An animator or the caller may
  // have changed any local transform since the previous pose.
  rest() {
    const A = this.A;
    const back = inverse(this.q(64));
    for (let i = 0; i < this.count; i++) {
      const j = BONES + i * BONE;
      const up = index(A[j]);
      const q = up < 0 ? back : this.Q0[up];
      const s = up < 0 ? 1 : this.scales[up].x;
      const p = rotate(scale(this.v(j + 2), s), q);
      this.P0[i] = up < 0 ? p : plus(p, this.P0[up]);
      this.Q0[i] = product(q, this.q(j + 5));
      this.scales[i] = new V(s * A[j + 9], 0, 0);
      this.P[i] = this.P0[i]; this.Rot[i] = this.Q0[i];
    }
  }
  /*V*/ origin(/*int*/ i) {
    const j = BONES + i * BONE;
    const up = index(this.A[j]);
    if (up < 0) return this.P0[i];
    return plus(rotate(scale(this.v(j + 2), this.scales[up].x), this.Rot[up]), this.P[up]);
  }
  setBone(/*int*/ i) {
    const j = BONES + i * BONE;
    const up = index(this.A[j]);
    this.P[i] = this.origin(i);
    this.Rot[i] = up < 0 ? this.Q0[i] : product(this.Rot[up], this.q(j + 5));
  }
  /*int*/ joint(/*int*/ k) { return index(this.A[BONES + k * BONE + 22]); }
  /*V*/ roots(/*int*/ f) {
    return mid(this.origin(this.joint(index(this.A[f + 21]))), this.origin(this.joint(index(this.A[f + FOOT + 21]))));
  }

  animal() {
    const A = this.A;
    const dt = A[0], size = A[2], yaw = A[3], t = A[4], go = A[5], phase = A[6], duty = A[7], speed = A[8], spin = A[9];
    const first = A[1] !== 0;
    const y = A[13], R = A[68], floor = A[69], F = A[20], trot = A[21], fast = A[22], ran = Math.max(trot, fast);
    this.rest();
    let front = this.roots(FEET);
    let back = this.roots(FEET + 2 * FOOT);
    const zero = mid(front, back);
    const zmid = (A[FEET + 17] + A[FEET + 2 * FOOT + 17]) / 2;
    let mean = 0.0, sx = 0.0, sz = 0.0, xx = 1e-9, zz = 1e-9, bare = 0.0, pull = 0.0;
    const amp = go * Math.min(1, F * 2.4);
    for (let i = 0; i < 4; i++) {
      const j = FEET + i * FOOT;
      this.goal[i] = this.v(j);
      A[j + 10] = (A[j + 10] - y) / size;
      mean += A[j + 10] / 4;
      const deltaYaw = A[j + 6] - yaw, s = A[j + 8], u = A[j + 9];
      this.paw[i] = product(between(new V(0, 1, 0), this.v(j + 3)), ry(clamp(Math.atan2(Math.sin(deltaYaw), Math.cos(deltaYaw)), -.7, .7)));
      this.putQ(80 + 4 * i, this.paw[i]);
      if (A[j + 7] !== 0) {
        bare++;
        const hang = mix(.75, 1.25, ran) * amp;
        this.pitch[i] = s < .4 ? mix(A[j + 13], hang, smooth(s / .4)) : mix(hang, -.12 * amp, smooth((s - .4) / .5));
        A[j + 11] = Math.sin(Math.PI * Math.pow(s, .8)) * mix(.35, .8, ran) * amp;
        A[j + 14] = -.12 * amp;
      } else {
        pull += i < 2 ? 1 : -1;
        let p = A[15] !== 0 ? mix(.5, .95, ran) * amp * Math.pow(smooth((u - .55) / .45), 1.4) : 0;
        if (u < .15) p += A[j + 14] * (1 - u / .15);
        this.pitch[i] = A[j + 13] = p; A[j + 11] = 0;
      }
    }
    for (let i = 0; i < 4; i++) {
      const j = FEET + i * FOOT;
      A[j + 12] = this.pitch[i];
      const x = A[j + 15], z = A[j + 17] - zmid, h = A[j + 10] - mean;
      sx += x * h; sz += z * h; xx += x * x; zz += z * z;
    }
    if (!first && dt > 0) A[32] += clamp((A[33] - y) / size, -.3 * R, .3 * R);
    A[33] = y;
    const high = this.ease(32, mean, .09), pitch = this.ease(34, -Math.atan(clamp(sz / zz, -.9, .9)), .11);
    const roll = this.ease(35, Math.atan(clamp(sx / xx, -.5, .5)) * .7 + clamp(-Math.atan(speed * spin / 9.81), -.4, .4) * .45, .13);
    const gather = this.ease(36, clamp((this.ahead(2) + this.ahead(3) - this.ahead(0) - this.ahead(1)) / 2, -1, 1), .03);
    const load = this.ease(37, clamp(pull, -1, 1) * fast, .07), hop = this.ease(38, (bare === 4 ? 1 : bare === 3 ? .1 : -.35) * ran, .055), turn = this.ease(39, clamp(spin * .22, -.55, .55), .14);
    const life = (1 - go) * A[18], sway = (Math.sin(t * .47) * .6 + Math.sin(t * .21 + 1) * .4) * life;
    const crouch = R * (.02 * go + .05 * ran), lift = high + hop * .055 * R * A[19];
    front = new V(front.x + sway * .035 * R, front.y + (lift - crouch), front.z);
    back = new V(back.x - sway * .02 * R, back.y + (lift - crouch), back.z);
    const middle = mid(front, back);
    const tilt = product(rz(roll), rx(pitch + load * .075 * A[19]));
    front = plus(rotate(sub(front, middle), tilt), middle);
    back = plus(rotate(sub(back, middle), tilt), middle);

    // Height over the front and back pairs. Lower the trunk where a leg cannot reach.
    const half = Math.min(.8 * R, speed * duty / (A[16] !== 0 ? A[16] : 1) / 2 / size);
    for (let k = 0; k < 2; k++) {
      const f = FEET + 2 * k * FOOT;
      const span = Math.max(R, .985 * Math.min(A[f + 18], A[f + FOOT + 18]));
      const hold = this.ease(40 + k, go * .8 * clamp(R - Math.sqrt(Math.max(.2 * R * R, span * span - half * half)), 0, .25 * R), .15);
      const at = k === 0 ? front : back;
      const root = new V(at.x, at.y - hold, at.z);
      let most = 0.0;
      for (let i = k * 2; i < k * 2 + 2; i++) {
        const j = FEET + FOOT * i;
        const sure = A[j + 7] !== 0 ? smooth((A[j + 8] - .55) / .45) : 1;
        if (sure === 0) continue;
        const r = plus(rotate(this.v(BONES + index(A[j + 21]) * BONE + 16), tilt), root);
        const h = A[j + 16] - floor, dx = this.goal[i].x - r.x, dz = this.goal[i].z - r.z, far = A[j + 19];
        const reach = Math.sqrt(Math.max(.05 * far * far, far * far - dx * dx - dz * dz));
        most = Math.max(most, (r.y - (this.goal[i].y + h) - reach) * sure);
      }
      const sag = this.ease(42 + k, clamp(most, 0, .4 * R), most > A[42 + k] ? .02 : .1);
      const lowered = new V(root.x, root.y - sag, root.z);
      if (k === 0) front = lowered; else back = lowered;
    }
    this.spine(front, back, zero, tilt, gather * mix(.14, .52, fast), turn, sway);
    this.faceAndTail(life);
    for (let i = 0; i < 4; i++) this.animalLeg(i, tilt);
    const frame = this.q(64);
    for (let i = 0; i < this.count; i++) {
      const j = BONES + i * BONE;
      if (A[j + 1] === 0) continue;
      const up = index(A[j]);
      const q = up < 0 ? frame : inverse(this.Rot[up]);
      this.putQ(j + 24, product(q, this.Rot[i]));
      if (A[j + 1] === 1) this.putV(j + 28, up < 0 ? rotate(this.P[i], frame) : scale(rotate(sub(this.P[i], this.P[up]), q), 1 / this.scales[up].x));
    }
  }
  /*double*/ ahead(/*int*/ i) { return (this.goal[i].z - this.A[FEET + FOOT * i + 17]) / this.A[68]; }

  spine(/*V*/ front, /*V*/ back, /*V*/ zero, /*Q*/ tilt, arch, turn, sway) {
    const A = this.A;
    const hind = new V(-arch * .62, -turn * .5, sway * .03);
    const fore = new V(arch * .5, turn * .5, -sway * .02);
    const root = A[70] === 0 && A[71] > 0 ? hind : A[71] === 0 && A[70] > 0 ? fore : new V(0, 0, 0);
    for (let i = 0; i < this.count; i++) {
      const role = A[BONES + i * BONE + 1];
      if (role < 1 || role > 3) continue;
      let r = root;
      if (role !== 1) {
        const d = sub(role === 2 ? hind : fore, root);
        const n = role === 2 ? A[70] : A[71];
        r = new V(d.x / n, d.y / n, d.z / n);
      }
      this.turn[i] = product(product(product(product(tilt, ry(r.y)), rx(r.x)), rz(r.z)), inverse(tilt));
    }
    let fix = tilt;
    let one = mid(front, back);
    for (let pass = 0; pass < 2; pass++) {
      for (let i = 0; i < this.count; i++) {
        const role = A[BONES + i * BONE + 1];
        if (role < 1 || role > 3) continue;
        this.setBone(i);
        if (role === 1) {
          this.P[i] = plus(rotate(sub(this.P[i], zero), fix), one);
          this.Rot[i] = product(fix, this.Rot[i]);
        }
        this.Rot[i] = product(this.turn[i], this.Rot[i]);
      }
      if (pass === 0) {
        const f = this.roots(FEET);
        const b = this.roots(FEET + 2 * FOOT);
        const more = between(unitV(sub(f, b)), unitV(sub(front, back)));
        fix = product(more, fix);
        one = sub(one, rotate(sub(mid(f, b), one), more));
        for (let i = 0; i < this.count; i++) {
          const role = A[BONES + i * BONE + 1];
          if (role >= 1 && role <= 3) this.turn[i] = product(product(more, this.turn[i]), inverse(more));
        }
      }
    }
  }

  faceAndTail(life) {
    const A = this.A;
    const dt = A[0], t = A[4], go = A[5], phase = A[6], spin = A[9], trot = A[21], fast = A[22], wag = A[23];
    const chest = index(A[72]);
    const q = product(this.Rot[chest], inverse(this.Q0[chest]));
    const lean = Math.atan2(2 * (q.w * q.x + q.y * q.z), 1 - 2 * (q.x * q.x + q.y * q.y));
    const idle = Math.sin(t * .53) * Math.sin(t * .19 + 2);
    const yaw = life * .38 * smooth((Math.abs(idle) - .35) * 3) * Math.sign(idle) + clamp(spin * .2, -.4, .4);
    const nod = go * (1 - trot) * .07 * Math.cos(4 * Math.PI * (phase + .1));
    const all = -lean * .85 + nod + fast * (.16 - .12 * A[36]) - .02 * Math.sin(t * 1.5) * life;
    const neck = A[73], tail = A[74];
    if (tail > 0) A[44] += dt * mix(9, 17, wag);
    const flick = life * .22 * Math.sin(t * 2.6) * smooth(Math.sin(t * .41) * 2 - .4), step = go * (1 - fast) * .09 * Math.sin(2 * Math.PI * phase);
    let aside = clamp(spin * .3, -.8, .8) + flick + step + wag * .55 * Math.sin(A[44]);
    let up = fast * (.42 + .25 * A[36]) + trot * (1 - fast) * .2 + wag * .25;
    let first = true;
    for (let i = 0; i < this.count; i++) {
      const j = BONES + BONE * i;
      const role = A[j + 1];
      if (role < 4 || role > 6) continue;
      this.setBone(i);
      if (role === 6) {
        aside = this.ease(j + 12, aside, first ? .035 : .06);
        up = this.ease(j + 13, up, first ? .035 : .06);
        first = false;
        this.Rot[i] = product(product(ry(-aside * 1.5 / Math.sqrt(tail) / (tail > 2 ? 1.3 : 1)), rx(up * 1.6 / tail)), this.Rot[i]);
      } else {
        const share = neck === 1 ? 1 : role === 5 ? .3 : .7 / (neck - 1);
        const x = role === 5 ? all * .35 : all * .65 / Math.max(1, neck - 1);
        this.Rot[i] = product(product(ry(yaw * share), rx(x)), this.Rot[i]);
        if (role === 5) {
          // Looking and eating use the mouth in head space.
          this.putV(45, this.P[i]); this.putQ(96, this.Rot[i]);
          this.putQ(100, this.Q0[i]); this.putV(104, this.P0[i]);
        }
      }
    }
  }

  // Fold the chain around the tilted axis, then aim the whole leg at its goal.
  animalLeg(/*int*/ i, /*Q*/ tilt) {
    const A = this.A;
    const f = FEET + FOOT * i;
    const start = index(A[f + 21]);
    const n = index(A[f + 22]) - 1;
    for (let j = 0; j <= n; j++) {
      const bone = this.joint(start + j);
      this.setBone(bone);
      this.point[j] = this.P[bone];
    }
    const end = this.joint(start + n);
    const h = this.P0[end].y - A[69], toe = .8 * h, pitch = this.pitch[i];
    const v = rotate(new V(0, h, -toe), rx(pitch));
    const goal = plus(rotate(new V(v.x, v.y, v.z + toe), this.paw[i]), this.goal[i]);
    const ax = rotate(new V(1, 0, 0), tilt);
    const hip = this.point[0];
    this.angle[0] = 0;
    if (n > 1) this.fold(start, n, lengthOf(sub(hip, goal)), ax, A[f + 11]);
    let p = hip;
    for (let j = 0; j < n; j++) {
      this.turn[j] = axis(ax, this.angle[j]);
      p = plus(p, rotate(sub(this.point[j + 1], this.point[j]), this.turn[j]));
    }
    const swing = between(unitV(sub(p, hip)), unitV(sub(goal, hip)));
    for (let j = 0; j < n; j++) {
      const bone = this.joint(start + j);
      const q = product(swing, this.turn[j]);
      this.Rot[bone] = product(q, this.Rot[bone]);
    }
    this.Rot[end] = product(this.paw[i], pitch !== 0 ? product(rx(pitch), this.Q0[end]) : this.Q0[end]);
  }

  fold(/*int*/ start, /*int*/ n, want, /*V*/ ax, extra) {
    const u = unitV(plus(new V(0, 0, 1), scale(ax, -ax.z)));
    const v = cross(ax, u);
    let side = 0.0, was = 0.0;
    for (let i = 0; i < n; i++) {
      const d = sub(this.point[i + 1], this.point[i]);
      side += dot(d, ax);
      const x = dot(d, u), y = dot(d, v), a = Math.atan2(y, x);
      this.along[i] = a; this.flat[i] = Math.hypot(x, y);
      let b = a - was;
      const rotations = b / (2 * Math.PI), whole = Math.floor(rotations);
      b -= (rotations - whole < .5 ? whole : whole + 1) * 2 * Math.PI;
      this.bend[i] = b; was = a;
    }
    // The first segment has zero turn throughout the search.
    const x0 = Math.cos(this.along[0]) * this.flat[0], y0 = Math.sin(this.along[0]) * this.flat[0];
    let lo = -1.0, hi = 9.0;
    if (this.far(start, n, lo, side, extra, x0, y0) <= want || this.far(start, n, hi, side, extra, x0, y0) >= want) return;
    for (let i = 0; i < 18; i++) {
      const k = (lo + hi) / 2;
      if (this.far(start, n, k, side, extra, x0, y0) > want) lo = k; else hi = k;
    }
    this.far(start, n, (lo + hi) / 2, side, extra, x0, y0);
  }
  /*double*/ far(/*int*/ start, /*int*/ n, k, side, extra, x0, y0) {
    let x = x0, y = y0, t = 0.0;
    for (let i = 1; i < n; i++) {
      const sign = this.A[BONES + (start + i) * BONE + 23], bend = this.bend[i];
      const w = k < 0 ? k * bend : k * sign * (.3 + Math.min(1, Math.abs(bend)));
      let to = bend + w + (i === n - 1 ? extra : 0) * sign;
      if (to * sign > 2.65) to = 2.65 * sign;
      this.angle[i] = t += to - bend;
      const a = this.along[i] + t;
      x += Math.cos(a) * this.flat[i]; y += Math.sin(a) * this.flat[i];
    }
    return Math.sqrt(x * x + y * y + side * side);
  }
}


// -- page adapter
// Set up once. Unsupported rigs use the general implementation. When a new
// action needs it later, leave the walk path with the spring history intact.
// Body roles 1..12, followed by toes, fingers and thumb. Animal has its
// own numbering, in the order of the groups in parts below.
const roles = ['','hips','spine','chest','neck','head','Shoulder','UpperArm','LowerArm','Hand','UpperLeg','LowerLeg','Foot'];
export function walkingPose(a, animal) {
  const host = globalThis.__enginePoses;
  if (!host || a.character || !(animal ? a.settings.walk : a.walk) || !a.rig.length || a.rig.length > 4096) return null;
  const rig = a.rig, at = r => rig.indexOf(r), nodes = rig.map(r => animal ? r.bone : r.node);
  const parent = rig.map(r => animal ? at(r.up) : r.up);
  if (nodes.some((n, i) => n.parent !== (nodes[parent[i]] ?? a.object))) return null;
  const owned = a.own.map(w => nodes.indexOf(w.bone));
  if (owned.includes(-1)) return null;
  const role = [];
  if (animal) {
    if (a.legs.some(l => l.between.length || l.rig.length < 2 || l.rig.some((r, i) => i && r.up !== l.rig[i - 1]))) return null;
    const parts = [[], [a._trunk], a._hind, a._fore, a._neck.filter(r => r !== a._head), a._head ? [a._head] : [], a.tail.map(k => k.r), a.legs.flatMap(l => l.rig)];
    for (let k = 1; k < parts.length; k++) for (const r of parts[k]) {
      const i = at(r); if (i < 0 || role[i]) return null; role[i] = k;
    }
    if (role.filter(Boolean).length !== owned.length || owned.some(i => !role[i])) return null;
    // The torso chains and legs must not pass through unposed helpers.
    for (let i = 0; i < rig.length; i++) if (role[i] && role[i] !== 1 && !role[parent[i]]) return null;
  } else {
    if (a.human.sides.left.loose || a.human.sides.right.loose) return null;
    for (let i = 0; i < rig.length; i++) {
      const p = rig[i].part; if (!p) continue;
      if (!rig[i].canon) return null;
      role[i] = p.finger ? [0, 14, 15, 13][p.finger] : roles.indexOf(p.side ? p.part.slice(p.side.length) : p.part);
      if (role[i] < 1 || (role[i] >= 10 && role[i] <= 13 && a.parts[p.part]?.length !== 1)) return null;
    }
  }

  const solve = host.create(rig.length), A = solve.A;
  for (let i = 0; i < rig.length; i++) {
    const j = BONES + i * BONE, r = rig[i];
    A[j] = parent[i]; A[j + 1] = role[i] ?? 0;
    if (!animal && r.part) {
      r.canon.toArray(A, j + 12); A[j + 16] = r.part.side === 'right' ? -1 : 1;
      A[j + 17] = r.part.share; A[j + 18] = at(r.above);
    }
  }
  if (!animal) {
    a.human.frame.toArray(A, 64); A[68] = a.human.leg;
    a.human.middle.toArray(A, 69); a._headOff.toArray(A, 72);
    A[75] = a.sole; A[76] = a.ball; A[77] = a.heel; A[78] = at(a.parts.hips[0]); A[38] = 1;
    for (const [i, side] of ['left','right'].entries()) {
      const j = FEET + i * FOOT, g = a.lengths[side];
      g.hip.toArray(A, j + 15); A[j + 18] = g.upper; A[j + 19] = g.lower;
      A[j + 20] = at(a.parts[side + 'UpperLeg'][0]); A[j + 21] = at(a.parts[side + 'LowerLeg'][0]);
      A[j + 22] = at(a.parts[side + 'Foot']?.[0]);
      A[j + 23] = rig.findIndex(r => r.part?.finger === 3 && r.part.side === side);
    }
  } else {
    a._frame.toArray(A, 64); A[68] = a.reach; A[69] = a.floor;
    A[70] = a._hind.length; A[71] = a._fore.length; A[72] = at(a._chest); A[73] = a._neck.length; A[74] = a.tail.length;
    let k = 0;
    for (const [i, l] of a.legs.entries()) {
      const j = FEET + i * FOOT;
      l.home.toArray(A, j + 15); A[j + 18] = l.long; A[j + 19] = Math.max(.985 * l.long, l.home.distanceTo(l.hip));
      A[j + 21] = k; A[j + 22] = l.rig.length;
      const pair = i & ~1, center = a.legs[pair].hip.clone().add(a.legs[pair + 1].hip).multiplyScalar(.5);
      l.hip.clone().sub(center).toArray(A, BONES + k * BONE + 16);
      for (let u = 0; u < l.rig.length; u++, k++) {
        A[BONES + k * BONE + 22] = at(l.rig[u]); A[BONES + k * BONE + 23] = l.sign[u] ?? 0;
      }
    }
  }
  const rows = owned.map(i => BONES + i * BONE);
  const originals = nodes.map(n => a.own.find(w => w.bone === n));
  const unposed = animal ? null : nodes.map((_, i) => i).filter(i => !role[i]);
  return {solve, A, nodes, originals, unposed, rows, tails: animal ? a.tail.map(k => BONES + at(k.r) * BONE) : []};
}

// Direct element stores keep the hot path monomorphic even when three.js
// also writes ordinary arrays for the renderer.
function vector(A, j, p) { A[j] = p.x; A[j + 1] = p.y; A[j + 2] = p.z; }
function rotation(A, j, q) { A[j] = q.x; A[j + 1] = q.y; A[j + 2] = q.z; A[j + 3] = q.w; }

function inputs(a, dt, yaw, go, inv, temp, animal) {
  const {A, nodes, originals} = a._solver, size = a.size, st = a.steps, root = a._root, settings = a.settings;
  A[0] = dt; A[1] = +a._first; A[2] = size; A[3] = yaw; A[4] = a.time;
  A[5] = go; A[6] = st.phase; A[7] = st.duty; A[8] = st.speed; A[9] = st.spin;
  A[10] = st.velocity.x; A[11] = st.velocity.z; A[13] = root.y; A[15] = +st.runs;
  A[16] = animal ? st.rate : st.run; A[17] = st.carry.y; A[18] = settings.lively; A[19] = settings.bounce;
  const back = animal ? a._back : a.human._back;
  const sin = Math.sin(yaw), cos = Math.cos(yaw);
  for (let i = 0; i < st.feet.length; i++) {
    const j = FEET + FOOT * i, f = st.feet[i];
    vector(A, j, temp.copy(f.foot).applyMatrix4(inv).applyQuaternion(back));
    if (animal) vector(A, j + 3, temp.copy(f.n).transformDirection(inv).applyQuaternion(back));
    else {
      vector(A, j + 3, f.n);
      A[j + 11] = ((f.foot.x - root.x) * sin + (f.foot.z - root.z) * cos) / st.size;
      A[j + 12] = f.air ? f.goal.y : f.at.y;
    }
    A[j + 6] = f.yaw; A[j + 7] = +f.air; A[j + 8] = f.s; A[j + 9] = f.u;
    A[j + 10] = f.air ? f.from.y + (f.goal.y - f.from.y) * smooth(f.s) : animal ? f.foot.y : f.at.y;
  }
  if (!animal) {
    // Body replaces all owned rotations and moves the pelvis. Only
    // unowned ancestors supply local transforms for the result.
    for (const i of a._solver.unposed) {
      const j = BONES + i * BONE, b = nodes[i];
      vector(A, j + 2, b.position); rotation(A, j + 5, b.quaternion); vector(A, j + 9, b.scale);
    }
    return;
  }
  for (let i = 0; i < nodes.length; i++) {
    const j = BONES + i * BONE, b = nodes[i];
    vector(A, j + 2, b.position); rotation(A, j + 5, originals[i]?.turn ?? b.quaternion); vector(A, j + 9, b.scale);
  }
}
function output(a) {
  const {A, rows} = a._solver;
  for (let i = 0; i < rows.length; i++) {
    const b = a.own[i].bone, j = rows[i];
    if (A[j + 1] === 1) b.position.fromArray(A, j + 28);
    b.quaternion.fromArray(A, j + 24);
  }
}

export function bodyPose(a, dt, yaw, inv, temp) {
  const {solve, A} = a._solver;
  inputs(a, dt, yaw, a.steps.go, inv, temp, false);
  A[20] = a.settings.armSwing; A[21] = a.settings.lean; A[22] = a._crouch; rotation(A, 24, a._turn);
  solve.body();
  a._run = A[32]; a._accel.set(A[33], 0, A[34]); a._last.set(A[35], 0, A[36]);
  a._swingWas = A[37]; a._lead = A[38]; a._high = A[39]; a._climb = A[40]; a._yWas = A[41]; a._low = A[42];
  (a._eyes ??= temp.clone()).fromArray(A, 43);
  for (let i = 0; i < 2; i++) {
    const f = a.steps.feet[i], j = FEET + i * FOOT;
    const l = a._pair[i];
    a._pitch[l.s] = A[28 + i]; l.pitch = A[30 + i];
    l.goal.fromArray(A, 80 + 10 * i); l.foot.fromArray(A, 83 + 10 * i); l.hip.fromArray(A, 87 + 10 * i);
    if (!f.air) f.pitch = A[j + 13];
    f.landed = A[j + 14];
  }
  output(a);
}

export function animalPose(a, dt, yaw, go, F, temp) {
  const {solve, A, tails} = a._solver;
  inputs(a, dt, yaw, go, a._inv, temp, true);
  A[20] = F; A[21] = a._trot; A[22] = a._fast; A[23] = clamp(Number(a.wag) || 0, 0, 1);
  solve.animal();
  a._high = A[32]; a._rootY = A[33]; a._pitch = A[34]; a._roll = A[35]; a._gather = A[36]; a._load = A[37]; a._hop = A[38]; a._turn = A[39];
  a._hold ??= [0, 0]; a._hold[0] = A[40]; a._hold[1] = A[41]; a._sag[0] = A[42]; a._sag[1] = A[43]; a._wagTime = A[44];
  if (a._head) {
    a._head.p.fromArray(A, 45); a._head.q.fromArray(A, 96);
    a._head.q0.fromArray(A, 100); a._head.p0.fromArray(A, 104);
    (a._eyes ??= temp.clone()).copy(a._head.p);
  }
  for (let i = 0; i < tails.length; i++) { a.tail[i].turn = A[tails[i] + 12]; a.tail[i].lift = A[tails[i] + 13]; }
  for (let i = 0; i < 4; i++) {
    const l = a.legs[i], j = FEET + i * FOOT;
    l.goal.fromArray(A, j); l.paw.fromArray(A, 80 + 4 * i);
    l.stands = true; l.ground = A[j + 10]; l.fold = A[j + 11]; l.pitch = A[j + 12];
    l.given = A[j + 13]; l.landed = A[j + 14];
  }
  output(a);
  a.object.updateMatrixWorld(true);
}
