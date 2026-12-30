// Synchronous human and animal poses. JS reference for eng/make-pose-cs.mjs.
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
// speed, spin, vx, vz, grounded, rootY, ground weight, running, run/rate, carryY, lively, bounce.
// 20..31: settings and orientation for the person, gait and wag for the animal.
// 32..45 are spring histories, 46..48 gaze. For people, 49..52 shock,
// 53..56 flight and recovery, 57 hip offset, 58 clip, 59..60 floor heights.
// For animals, 49..52 rise, landing, sit and lie, 53..55 grazing and unit,
// 56..57 food present and grazing, 58 clip, 59..60 last bite and validity,
// Animal 24..31: hind rest, wrist, arch gain, steering, neck, nod, tail, tail lift.
// 122: head stabilization. 113..121: inertial offset, chest/hip pairs of sway, heave, roll and yaw.
// 75 body length, 76..78 center between the four hips, 107..109 muzzle.
// 64..78: frame, lengths and rig indices. 80..106: legs or head in model space.
// In a bone row, slots 12..18 hold canonical rotation, side, share, parent part
// (animal: tail history and hip offset). People use 19..22 for keep and
// three pose channels, 23 for a leg override. Slots 22..23 are an independent table
// of animal joints in chain order. The last eight slots hold the local result.
// Of this file, by eng/make-pose-cs.mjs. A host built from another version (an app with a fixed host) is not used: the page computes the pose.
export const MARK = 'e4541d876607c4fe';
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
// Retain support through breakover, but wait for a galloping paw to
// come back from full extension before lowering the chest for touchdown.
function contact(s, fast) {
  return s < .2 ? smooth(1 - s / .2) : smooth((s - .55 - .28 * fast) / (.45 - .28 * fast));
}
// A deep kneel closes the wrist almost completely. Share the remaining
// flexion with the elbow before the shoulder, keeping the upper arm down.
function kneel(angle, sign, k, fromEnd, weight) {
  const wrist = fromEnd === 1;
  const initial = wrist ? 2.9 : fromEnd === 2 ? 1.5 : 1;
  const slope = wrist ? .12 : fromEnd === 2 ? .83 : 1.05;
  const target = initial + k * (k < 0 ? initial : slope);
  return sign * mix(Math.min(2.65, angle * sign), Math.min(wrist ? 3.06 : 2.65, target), weight);
}
function neckAngle(bend, i, count, dip) {
  return mix(bend / (count - 1), i === 0 ? bend : 0, .86 * dip);
}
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
// Same endpoint, sign and small-angle rules as Quaternion.slerp in r174.
function /*Q*/ blend(/*Q*/ a, /*Q*/ b, t) {
  if (t === 0) return a;
  if (t === 1) return b;
  let c = a.w * b.w + a.x * b.x + a.y * b.y + a.z * b.z;
  if (c < 0) { c = -c; b = new Q(-b.x, -b.y, -b.z, -b.w); }
  if (c >= 1) return a;
  const d = 1 - c * c;
  const s = Math.sqrt(d), h = Math.atan2(s, c);
  const small = d <= 2.220446049250313e-16;
  const u = small ? 1 - t : Math.sin((1 - t) * h) / s, v = small ? t : Math.sin(t * h) / s;
  const q = new Q(a.x * u + b.x * v, a.y * u + b.y * v, a.z * u + b.z * v, a.w * u + b.w * v);
  return small ? normal(q) : q;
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
    if (A[58] !== 0) { this.clip(); return; }
    const dt = A[0], size = A[2], yaw = A[3], t = A[4], go = A[5], phase = A[6], duty = A[7], speed = A[8], spin = A[9];
    const vx = A[10], vz = A[11], y = A[13], leg = A[68], L = leg * size, lively = A[18], bounce = A[19], armSwing = A[20], leaning = A[21], crouch = A[22];
    const first = A[1] !== 0;
    const stands = A[12] !== 0;
    const run = this.ease(32, stands ? A[16] : A[32], .09), sin = Math.sin(yaw), cos = Math.cos(yaw), forward = vx * sin + vz * cos;
    const froude = speed / Math.sqrt(9.81 * L), fast = clamp(froude, 0, 2.2);
    if (dt > 0) {
      let x = (vx - A[35]) * (1 / dt), z = (vz - A[36]) * (1 / dt);
      if (first || Math.sqrt(x * x + z * z) > 60) x = z = 0;
      A[33] = mix(A[33], x, near(dt, .16)); A[34] = mix(A[34], z, near(dt, .16)); A[35] = vx; A[36] = vz;
    }
    const ax = clamp((A[33] * cos - A[34] * sin) / 9.81, -.5, .5), az = clamp((A[33] * sin + A[34] * cos) / 9.81, -.5, .5);
    const to = stands ? clamp((A[FEET + 11] - A[FEET + FOOT + 11]) / 2, -.75, .75) : A[37] * Math.exp(-dt / .25);
    const swing = A[37] = first ? to : A[37] + clamp(to - A[37], -8 * dt, 8 * dt);
    if (stands && Math.abs(swing) > .08) A[38] = Math.sign(swing);
    const air = Math.sin(t * 2 * Math.PI * (.24 + .25 * Math.min(1, fast))), still = (1 - go) * lively, shift = Math.sin(t * .55) * .6 + Math.sin(t * .23 + 1) * .4;
    const lean = leaning * (.035 * Math.min(1, fast * 2) * go + run * (.07 + .07 * fast)) * (forward < 0 ? -.5 : 1);
    const roll = go * (1 - .3 * run) * wave(phase - duty / 2) * .055;
    const hb = lean * .55 + clamp(az * .55, -.18, .28) * leaning + crouch * .24, cb = lean * .35 + crouch * .3, sb = lean * .25 + crouch * .22;
    const hl = clamp(ax * .5, -.3, .3) * leaning + roll - still * shift * .03, sl = -roll * .9 + still * shift * .022;
    const ht = -swing * mix(.28, .4, run), st = swing * mix(.2, .3, run), ct = swing * mix(.34, .5, run) * armSwing, nt = -(ht + st + ct) * .45, nb = -(hb + sb + cb) * .42;
    const headTurn = nt * 1.1 + (clamp(spin * .06, -.3, .3) + still * Math.sin(t * .37) * .06);
    const fly = 1 - A[14], sail = 1 - A[23], deep = clamp(A[57], 0, 1);
    const jumping = fly > .001 || sail > .001;
    const down = jumping ? clamp(-A[53] / (.9 * Math.sqrt(9.81 * L)), 0, 1) : 0;
    const flail = jumping ? Math.sin(t * 9) * smooth((A[54] - .7) * 2) : 0;
    const arms = jumping ? sail * (1 - A[55]) * (1 - A[56]) : 0;
    const hipBend = jumping ? mix(hb, mix(.05, .16, down), arms) : hb;
    const chest = cb - .014 * lively * air, chestBend = jumping ? mix(chest, .1, arms) : chest;

    // Take out the gait before distributing the gaze, then add the pose.
    const gaze = A[46] > .001 ? A[46] : 0;
    const turn = A[47] - ht - st - ct - nt - headTurn, bend = A[48] - hipBend * .8 - sb * .8 - chestBend * .8 - nb * .8 - nb * .95 * .8;
    const most = .3 + .2 * smooth((Math.abs(A[47]) - .6) / .6);
    for (let i = 0; i < this.count; i++) {
      const j = BONES + i * BONE;
      const role = index(A[j + 1]);
      if (role === 0 || (role >= 10 && role <= 13)) continue;
      const side = A[j + 16], f = -side * swing * armSwing;
      const keep = A[j + 19], x = A[j + 20], y0 = A[j + 21], z = A[j + 22];
      let q = new Q(0, 0, 0, 1);
      if (role <= 5) {
        const a = role === 1 ? ht : role === 2 ? st : role === 3 ? ct : role === 4 ? nt : headTurn;
        const b = role === 1 ? hipBend + deep * .55 : role === 2 ? sb : role === 3 ? chestBend + deep * .25 : role === 4 ? nb : nb * .95 - deep * .5;
        const c = role === 1 ? hl : role === 2 ? sl : role === 5 ? -(hl + sl) * .8 : 0;
        q = this.trunk(j, a, b, c, turn, bend, most, gaze);
      }
      if (role === 6) q = product(rz(side * ((.012 * lively * air + .03 * run) * keep + x)), ry(-side * (f * .12 * keep + y0)));
      if (role === 7) {
        let a = f * mix(1.05, 1.5, run) + mix(.02, -.12, run) * go + crouch * .35 - hb * .5;
        let b = .1 + .07 * run + .03 * crouch + clamp(-side * ax, 0, .4) * .5;
        if (jumping) {
          a = mix(a, mix(side * A[38] > 0 ? -.4 : .8, .35, down), arms);
          b = mix(b, mix(.45, .95, down) + flail * side * .3, arms);
        }
        q = product(product(rx(-((a + deep * .7) * keep + x)), rz(side * (b * keep + y0 - Math.PI / 2))), rx(side * (-.15 * run * keep + z)));
      }
      if (role === 8) {
        let b = .2 + go * .12 + run * 1.2 + Math.max(0, f) * mix(.5, .7, run) + crouch * .7;
        if (jumping) b = mix(b, mix(.9, .6, down), arms);
        q = product(ry(-side * (b * keep + x)), rx(side * y0));
      }
      if (role === 9) q = product(rz(-side * (.06 * keep + x)), ry(-side * y0));
      if (role === 14) q = rz(-side * 1.35 * clamp(mix(.22, .6, run) + z, -.2, 1.15));
      if (role === 15) q = ry(-side * .45 * clamp(mix(.22, .6, run) + z, -.2, 1.15));
      const above = index(A[j + 18]);
      this.by[i] = above < 0 ? q : product(this.by[above], q);
    }
    const hips = this.by[index(A[78])];

    // Vertical spring and the small sideways shift above the supporting foot.
    const low = Math.min(A[FEET + 10] - y, A[FEET + FOOT + 10] - y), mean = (A[FEET + 12] - y + (A[FEET + FOOT + 12] - y)) / 2;
    const on = A[14], want = y + (stands ? clamp(mix(low, mean, .35 + .4 * run), -.45 * L, .3 * L) : 0);
    if (first || Math.abs(want - A[39]) > 1.3 * L || on < .3) {
      A[39] = first || on < .02 ? want : mix(A[39] + (y - A[41]), want, near(dt, .05)); A[40] = 0;
    } else {
      const part = near(dt, .075), next = A[39] + A[17] + A[40] * dt, miss = want - next;
      A[39] = next + miss * part * (2 - part); if (dt > 0) A[40] += miss * part * part / dt;
    }
    A[41] = y;
    const w = wave(2 * (phase - duty / 2)), bob = go * bounce * mix(.012 * w, -.04 * (.7 + .3 * fast) * w, run);
    const xh = A[69] + leg * (go * (1 - run * .7) * .028 * wave(phase - duty / 2) + still * shift * .03) * on;
    const yh = A[70] + (A[39] - y) / size * on + leg * (-.012 - .012 * go - .035 * run - .4 * crouch - 1.15 * A[52] + bob) * on - leg * A[57];
    const zh = A[71] - leg * (crouch * .1 + run * .03) * on + leg * .06 * clamp(az, -.4, .4) * on - leg * deep * .34;
    const middle = new V(xh, yh, zh);
    this.putV(43, plus(rotate(this.v(72), hips), middle));
    this.humanLegs(hips, middle, Math.min(1, froude * 2.2) * go * (forward < -.1 * L ? .35 : 1), run, jumping ? fly * (1 - A[55]) * (1 - A[56]) : 0, down, flail);
  }

  // Shock and gaze add to the same channels on a clip and on a walk.
  /*Q*/ trunk(/*int*/ j, twist, bow, lean, turn, bend, most, gaze) {
    const A = this.A;
    const role = A[j + 1], keep = A[j + 19], share = A[j + 17];
    const response = role === 1 ? .15 : role === 2 ? .3 : role === 3 ? .45 : role === 5 ? -.35 : 0;
    let x = A[j + 20] + A[49] * response, y = A[j + 21] + A[50] * response, z = A[j + 22] + A[51] * response;
    if (gaze > 0) {
      if (role === 2) x += turn * most * .4 * gaze;
      if (role === 3) { x += turn * most * .6 * gaze; y += bend * .12 * gaze; }
      if (role === 4) { x += turn * (1 - most) * .4 * gaze; y += bend * .35 * gaze; }
      if (role === 5) { x += turn * (1 - most) * .6 * gaze; y += bend * .5 * gaze; }
    }
    return product(product(ry((twist * keep + x) * share), rx((bow * keep + y) * share)), rz(-(lean * keep + z) * share));
  }

  // Clip overlays keep the animation's local turns. Convert through
  // the same reference frame as Body._read, then add the author's edits.
  clip() {
    const A = this.A;
    const back = inverse(this.q(64));
    const gaze = A[46] > .001 ? A[46] : 0, turn = A[47], bend = A[48], most = .3 + .2 * smooth((Math.abs(turn) - .6) / .6);
    for (let i = 0; i < this.count; i++) {
      const j = BONES + i * BONE;
      const parent = index(A[j]);
      const role = index(A[j + 1]);
      this.Rot[i] = parent < 0 ? this.q(j + 5) : product(this.Rot[parent], this.q(j + 5));
      if (role === 0) continue;
      this.Q0[i] = product(product(back, this.Rot[i]), inverse(this.q(j + 12)));
      const above = index(A[j + 18]);
      let q = above < 0 ? this.Q0[i] : product(inverse(this.Q0[above]), this.Q0[i]);
      const side = A[j + 16], keep = A[j + 19];
      const x = A[j + 20], y = A[j + 21], z = A[j + 22];
      if (role < 13 && keep < 1) q = blend(q, role === 7 ? rz(side * (-Math.PI / 2)) : new Q(0, 0, 0, 1), 1 - keep);
      if (role <= 5) q = product(q, this.trunk(j, 0, 0, 0, turn, bend, most, gaze));
      if (role === 6) q = product(q, product(rz(side * x), ry(-side * y)));
      if (role === 7 || role === 10) q = product(product(rx(-x), product(rz(side * y), q)), role === 7 ? rx(side * z) : ry(side * z));
      if (role === 8) q = product(q, product(ry(-side * x), rx(side * y)));
      if (role === 9) q = product(q, product(rz(-side * x), ry(-side * y)));
      if (role === 11) q = product(q, rx(x));
      if (role === 12) q = product(q, product(ry(side * y), rx(-x)));
      if (role === 14) q = product(q, rz(-side * 1.35 * clamp(z, -.2, 1.15)));
      if (role === 15) q = product(q, ry(-side * .45 * clamp(z, -.2, 1.15)));
      this.by[i] = above < 0 ? q : product(this.by[above], q);
    }
    const hips = index(A[78]);
    let p = this.v(BONES + hips * BONE + 2);
    for (let k = index(A[BONES + hips * BONE]); k >= 0; k = index(A[BONES + k * BONE])) {
      const j = BONES + k * BONE;
      p = plus(rotate(mul(p, this.v(j + 9)), this.q(j + 5)), this.v(j + 2));
    }
    p = rotate(p, back);
    p = new V(p.x, p.y - A[68] * (.5 * A[52]), p.z);
    this.putV(43, plus(rotate(this.v(72), this.by[hips]), p));
    this.writeBody(p);
  }

  /*V*/ ankle(p, /*Q*/ foot, /*V*/ toe) {
    const z = p >= 0 ? -this.A[76] : this.A[77];
    const v = rotate(new V(0, this.A[75], z), rx(p));
    return plus(rotate(new V(v.x, v.y, v.z - z), foot), toe);
  }

  humanLegs(/*Q*/ hips, /*V*/ middle, amp, run, flight, down, flail) {
    const A = this.A;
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
    const on = A[14];
    const center = new V(middle.x, middle.y - A[42] * on, middle.z);
    let lift = 0.0;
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
      const thighId = index(A[j + 20]);
      const shinId = index(A[j + 21]);
      const footId = index(A[j + 22]);
      const u = basis(side, thigh);
      const w = basis(side, shin);
      const foot = product(this.paw[i], rx(this.pitch[i]));
      if (on < 1 || A[BONES + BONE * thighId + 23] !== 0) {
        // Relative rotations, as in Body._legs. The air pose is blended
        // first. The caller's leg pose is relative to that result.
        const k = i === 0 ? 1.0 : -1.0;
        const lead = k * A[38] > 0;
        const forward = (mix(lead ? .95 : .15, lead ? .45 : .2, down) + flail * k * .25) * flight;
        const knee = (mix(lead ? 1.15 : .8, .4, down) - flail * k * .2) * flight;
        const a = product(rx(-forward), rz(k * (.07 * flight)));
        this.by[thighId] = product(hips, this.legPose(thighId, product(inverse(hips), u), a));
        this.by[shinId] = product(this.by[thighId], this.legPose(shinId, product(inverse(u), w), rx(knee)));
        if (footId >= 0) this.by[footId] = product(this.by[shinId], this.legPose(footId, product(inverse(w), foot), rx(-(mix(-.45, .05, down) * flight))));
      } else {
        this.by[thighId] = u; this.by[shinId] = w;
        if (footId >= 0) this.by[footId] = foot;
      }
      if (A[j + 23] >= 0) this.by[index(A[j + 23])] = product(this.by[footId], rx(-Math.max(0, this.pitch[i]) * on));
      if (A[12] !== 0 && on < .995) {
        const ankle = plus(plus(hip, rotate(new V(0, -upper, 0), this.by[thighId])), rotate(new V(0, -lower, 0), this.by[shinId]));
        const orientation = this.by[footId >= 0 ? footId : shinId];
        const height = A[59 + i] - ankle.y;
        lift = Math.max(lift, height - rotate(new V(0, -A[75], -A[77]), orientation).y);
        lift = Math.max(lift, height - rotate(new V(0, -A[75], A[76]), orientation).y);
      }
    }
    this.writeBody(new V(center.x, center.y + lift, center.z));
  }

  /*Q*/ legPose(/*int*/ i, /*Q*/ ground, /*Q*/ air) {
    const A = this.A;
    const j = BONES + i * BONE;
    const role = A[j + 1], side = A[j + 16], keep = A[j + 19], x = A[j + 20], y = A[j + 21], z = A[j + 22];
    let q = blend(ground, air, 1 - A[14]);
    if (keep < 1) q = blend(q, new Q(0, 0, 0, 1), 1 - keep);
    if (role === 10) return product(product(rx(-x), product(rz(side * y), q)), ry(side * z));
    if (role === 11) return product(q, rx(x));
    return product(q, product(ry(side * y), rx(-x)));
  }

  writeBody(/*V*/ center) {
    const A = this.A;
    const frame = this.q(64);
    // Back to bone space. Only the pelvis moves relative to its parent.
    for (let i = 0; i < this.count; i++) {
      const j = BONES + BONE * i;
      const parent = index(A[j]);
      const q = parent >= 0 ? this.Rot[parent] : new Q(0, 0, 0, 1);
      let local = this.q(j + 5);
      if (A[j + 1] !== 0) {
        local = normal(product(inverse(q), product(product(frame, this.by[i]), this.q(j + 12))));
        // Owned local inputs are no longer needed. Return the reference
        // frame orientation as well (e.g. parts.head[0].part.by).
        this.putQ(j + 5, this.by[i]);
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
    const walk = A[58] === 0;
    const grounded = A[12] !== 0;
    const fly = walk ? 1 - A[14] : 0, sit = A[51], lie = A[52];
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
      if (!walk) {
        this.paw[i] = this.q(80 + 4 * i);
        this.pitch[i] = A[j + 11] = 0;
        mean += A[j + 10] / 4;
        continue;
      }
      A[j + 10] = (A[j + 10] - y) / size;
      mean += A[j + 10] / 4;
      const deltaYaw = A[j + 6] - yaw, s = A[j + 8], u = A[j + 9];
      this.paw[i] = product(between(new V(0, 1, 0), this.v(j + 3)), ry(clamp(Math.atan2(Math.sin(deltaYaw), Math.cos(deltaYaw)), -.7, .7)));
      this.putQ(80 + 4 * i, this.paw[i]);
      if (A[j + 7] !== 0) {
        bare++;
        const hang = mix(.75, 1.15, ran) * amp;
        this.pitch[i] = s < .4 ? mix(A[j + 13], hang, smooth(s / .4)) : mix(hang, -.12 * amp, smooth((s - .4) / .5));
        A[j + 11] = Math.sin(Math.PI * Math.pow(s, .8)) * mix(.5, 1, ran) * amp;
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
    if (fly > .5) { mean = 0; sx = sz = 0; }
    if (!first && dt > 0 && grounded) A[32] += clamp((A[33] - y) / size, -.3 * R, .3 * R);
    A[33] = y;
    const high = this.ease(32, mean, .09), pitch = this.ease(34, fly > .5 ? clamp(-Math.atan(A[49] / Math.max(speed, .8 * A[55])) * .6, -.6, .6) : -Math.atan(clamp(sz / zz, -.9, .9)), fly > .5 ? .12 : .11);
    const roll = this.ease(35, Math.atan(clamp(sx / xx, -.5, .5)) * .7 + clamp(-Math.atan(speed * spin / 9.81), -.4, .4) * .45, .13);
    const gather = this.ease(36, walk ? clamp((this.ahead(2) + this.ahead(3) - this.ahead(0) - this.ahead(1)) / 2, -1, 1) * (1 - .6 * (sit + lie)) * (1 - fly) : 0, .03);
    const load = this.ease(37, clamp(pull, -1, 1) * fast, .07), hop = this.ease(38, walk ? (bare === 4 ? 1 : bare === 3 ? .1 : -.35) * ran : 0, .055), turn = this.ease(39, clamp(spin * .22, -.55, .55), .14);
    const life = (1 - go) * A[18] * (1 - lie), sway = (Math.sin(t * .47) * .6 + Math.sin(t * .21 + 1) * .4) * life;
    const crouch = R * (.02 * go + .05 * ran + A[50] * .5), lift = high + hop * (walk ? .026 : .055) * R * A[19];
    if (walk) {
      front = plus(front, scale(new V(A[114], A[116], A[113]), R));
      back = plus(back, scale(new V(A[115], A[117], A[113]), R));
    }
    front = new V(front.x + sway * .035 * R, front.y + (lift - (crouch + lie * (walk && A[25] === 0 ? .68 : .74) * R + A[53])), front.z);
    back = new V(back.x - sway * .02 * R, back.y + (lift - (crouch + A[24] * .76 * R + sit * .7 * R + (walk ? .36 * A[53] : 0))), back.z);
    const middle = mid(front, back);
    const tilt = product(rz(roll), rx(pitch + load * (walk ? .028 : .075) * A[19]));
    front = plus(rotate(sub(front, middle), tilt), middle);
    back = plus(rotate(sub(back, middle), tilt), middle);

    if (sit > .001) {
      const d = front.y - back.y, flat = Math.sqrt(Math.max(walk ? .04 * R * R : .04, A[75] * A[75] - d * d));
      back = new V(back.x, back.y, mix(back.z, front.z - flat, sit));
    }

    // Height over the front and back pairs. Lower the trunk where a leg cannot reach.
    const half = Math.min(.8 * R, speed * duty / (A[16] !== 0 ? A[16] : 1) / 2 / size);
    if (!walk || !grounded) A[42] = A[43] = 0;
    else for (let k = 0; k < 2; k++) {
      const f = FEET + 2 * k * FOOT;
      const span = Math.max(R, .985 * Math.min(A[f + 18], A[f + FOOT + 18]));
      const hold = this.ease(40 + k, go * .8 * clamp(R - Math.sqrt(Math.max(.2 * R * R, span * span - half * half)), 0, .25 * R), .15);
      const at = k === 0 ? front : back;
      const root = new V(at.x, at.y - hold, at.z);
      let most = 0.0;
      for (let i = k * 2; i < k * 2 + 2; i++) {
        const j = FEET + FOOT * i;
        const sure = A[j + 7] !== 0 ? contact(A[j + 8], fast) : 1;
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
    this.spine(front, back, zero, tilt, gather * (walk ? A[26] : mix(.14, .52, fast)), turn, sway);
    this.faceAndTail(life);
    for (let i = 0; i < 4; i++) this.animalLeg(i, tilt, middle, fly);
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
    const hind = new V(-arch * .62, -turn * .5 + A[121], sway * .03 + A[119]);
    const fore = new V(arch * .5, turn * .5 + A[120], -sway * .02 + A[118]);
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

  // Search in neck order. Each probe rebuilds the neck from the same
  // solved chest; the final pose is written by faceAndTail.
  /*double*/ mouth(yaw, all, lean, angle, right) {
    const A = this.A;
    const count = index(A[73]);
    const dip = A[54];
    let bone = 0;
    for (let k = 0; k < count; k++) {
      bone = index(A[BONES + k * BONE + 19]);
      this.setBone(bone);
      const last = k === count - 1;
      const x = last ? all * .35 * (1 - dip) + (1.12 - .75 * angle - lean) * .9 : neckAngle(all * .65 * (1 - dip) + angle, k, count, A[58] === 0 ? dip : 0);
      const lead = (A[27] - A[28]) * .66 * (1 - A[46]) * (1 - dip);
      const joint = product(ry(yaw * (last ? .3 : .7 / (count - 1)) + (last ? lead : -lead / (count - 1))), rx(x));
      this.Rot[bone] = product(k === 0 && right !== 0 ? product(rz(-right), joint) : joint, this.Rot[bone]);
    }
    return rotate(this.v(107), product(this.Rot[bone], inverse(this.Q0[bone]))).y + this.P[bone].y;
  }
  /*double*/ graze(yaw, all, lean, right) {
    const A = this.A;
    const R = A[68], dip = A[54];
    if (A[60] === 0) { A[59] = A[69] + (A[FEET + 10] + A[FEET + FOOT + 10]) / 2; A[60] = 1; }
    const bite = R * .02 * Math.abs(Math.sin(A[4] * 5.2)) * A[56], to = A[59] + R * .02 + bite;
    const first = index(A[BONES + 19]);
    const last = index(A[BONES + (index(A[73]) - 1) * BONE + 19]);
    const delta = sub(this.P0[last], this.P0[first]);
    const most = clamp(Math.atan2(delta.y, delta.z) + (A[58] === 0 ? 1.38 : 1.15) - lean, .2, A[58] === 0 ? 2.7 : 2.4);
    let lo = 0.0, hi = 0.0, low = this.mouth(yaw, all, lean, 0, right);
    while (low > to && hi < most - 1e-6) {
      lo = hi; hi = Math.min(most, hi + most / 6);
      low = this.mouth(yaw, all, lean, hi, right);
    }
    if (low < to) {
      for (let i = 0; i < 10; i++) {
        const m = (lo + hi) / 2;
        if (this.mouth(yaw, all, lean, m, right) > to) lo = m; else hi = m;
      }
    } else lo = hi;
    const a = (lo + hi) / 2, miss = low > to ? low - to : -(1 - a / most) * .4 * R;
    A[53] += (clamp(A[53] + miss * dip, 0, .55 * R) * (A[56] !== 0 ? 1 : dip) - A[53]) * near(A[0], .3);
    return a;
  }

  faceAndTail(life) {
    const A = this.A;
    const dt = A[0], t = A[4], go = A[5], phase = A[6], spin = A[9], trot = A[21], fast = A[22], wag = A[23];
    const chest = index(A[72]);
    const q = product(this.Rot[chest], inverse(this.Q0[chest]));
    const lean = Math.atan2(2 * (q.w * q.x + q.y * q.z), 1 - 2 * (q.x * q.x + q.y * q.y));
    const idle = Math.sin(t * .53) * Math.sin(t * .19 + 2);
    const glance = life * (1 - A[46]) * .38 * smooth((Math.abs(idle) - .35) * 3) * Math.sign(idle);
    const walk = A[58] === 0;
    const stable = A[122] * (1 - A[54]);
    const counter = stable * .9 * Math.atan2(2 * (q.x * q.z + q.w * q.y), 1 - 2 * (q.x * q.x + q.y * q.y));
    const right = stable * .84 * Math.atan2(2 * (q.x * q.y + q.w * q.z), 1 - 2 * (q.x * q.x + q.z * q.z));
    const dip = A[54], yaw = mix(glance + (walk ? A[27] : clamp(spin * .2, -.4, .4)), A[47], A[46]) * (1 - .9 * dip * A[57]) - counter;
    const nod = A[29];
    const all = -lean * (walk ? .95 : .85) + nod + fast * (walk ? .13 - .035 * A[36] : .16 - .12 * A[36]) + mix(0, A[48], A[46]) * .9 * (1 - A[54]) - .02 * Math.sin(t * 1.5) * life;
    const neck = A[73], tail = A[74];
    let neckBend = all * .65, headBend = all * .35 + (neck < 2 ? dip * .9 : 0);
    if (dip >= .002 && neck >= 2) {
      const a = this.graze(yaw, all, lean, right);
      neckBend = all * .65 * (1 - dip) + a * dip;
      headBend = all * .35 * (1 - dip) + (1.12 - .75 * a - lean) * .9 * dip;
    }
    if (dip < .002) A[53] *= 1 - near(dt, .2);
    if (tail > 0) A[44] += dt * mix(9, 17, wag);
    const flick = life * .22 * Math.sin(t * 2.6) * smooth(Math.sin(t * .41) * 2 - .4), step = go * (1 - fast) * .09 * Math.sin(2 * Math.PI * phase);
    let aside = clamp(spin * .3, -.8, .8) + flick + step + A[30] + wag * .55 * Math.sin(A[44]);
    let up = fast * (.42 + .25 * A[36]) + trot * (1 - fast) * .2 + wag * .25 - (walk ? 0 : A[52] * .1);
    let first = true;
    let neckIndex = 0;
    for (let i = 0; i < this.count; i++) {
      const j = BONES + BONE * i;
      const role = A[j + 1];
      if (role < 4 || role > 6) continue;
      this.setBone(i);
      if (role === 6) {
        aside = this.ease(j + 12, aside, first ? .035 : .06);
        up = this.ease(j + 13, up, first ? .035 : .06);
        this.Rot[i] = product(product(ry(-aside * 1.5 / Math.sqrt(tail) / (tail > 2 ? 1.3 : 1)), rx(up * 1.6 / tail + (first ? A[31] : 0))), this.Rot[i]);
        first = false;
      } else {
        const share = neck === 1 ? 1 : role === 5 ? .3 : .7 / (neck - 1);
        const x = role === 5 ? headBend : neckAngle(neckBend, neckIndex, neck, walk ? dip : 0);
        const lead = neck > 1 ? (A[27] - A[28]) * .66 * (1 - A[46]) * (1 - dip) : 0;
        const joint = product(ry(yaw * share + (role === 5 ? lead : -lead / (neck - 1))), rx(x));
        this.Rot[i] = product(neckIndex === 0 && right !== 0 ? product(rz(-right), joint) : joint, this.Rot[i]);
        neckIndex++;
        if (role === 5) {
          // Looking and eating use the mouth in head space.
          this.putV(110, this.P[i]); this.putQ(96, this.Rot[i]);
          this.putQ(100, this.Q0[i]); this.putV(104, this.P0[i]);
        }
      }
    }
  }

  // Fold the chain around the tilted axis, then aim the whole leg at its goal.
  animalLeg(/*int*/ i, /*Q*/ tilt, /*V*/ middle, fly) {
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
    const h = this.P0[end].y - A[69], toe = A[58] === 0 ? .8 * h : 0;
    let pitch = this.pitch[i];
    const v = rotate(new V(0, h, -toe), rx(pitch));
    let goal = plus(rotate(new V(v.x, v.y, v.z + toe), this.paw[i]), this.goal[i]);
    if (fly > .001) {
      const k = (clamp(A[49] / A[55], -1, 1) + 1) / 2, R = A[68];
      const a = i < 2 ? mix(.42, .3, k) : mix(.1, -.62, k), y = i < 2 ? mix(.02, .42, k) : mix(.34, .1, k);
      const home = new V(A[f + 15], A[f + 16] + y * R, A[f + 17] + a * R);
      const to = plus(rotate(sub(home, this.v(76)), tilt), middle);
      goal = plus(goal, scale(sub(to, goal), fly));
      A[f + 12] = pitch = mix(pitch, i < 2 ? mix(.1, 1.1, k) : mix(.4, .9, k), fly);
    }
    const ax = rotate(new V(1, 0, 0), tilt);
    const hip = this.point[0];
    this.angle[0] = 0;
    const wrist = i < 2 && A[25] !== 0 && A[58] === 0 ? smooth((A[52] - .18) / .82) : 0;
    if (n > 1) this.fold(start, n, lengthOf(sub(hip, goal)), ax, A[f + 11], wrist);
    let p = hip;
    for (let j = 0; j < n; j++) {
      this.turn[j] = axis(ax, this.angle[j]);
      p = plus(p, rotate(sub(this.point[j + 1], this.point[j]), this.turn[j]));
    }
    const direction = unitV(sub(goal, hip));
    let swing = between(unitV(sub(p, hip)), direction);
    if (A[58] === 0 && i >= 2 && A[24] > 0) swing = product(axis(direction, (i === 2 ? -.8 : .8) * A[24]), swing);
    for (let j = 0; j < n; j++) {
      const bone = this.joint(start + j);
      const q = product(swing, this.turn[j]);
      this.Rot[bone] = product(q, this.Rot[bone]);
    }
    this.Rot[end] = product(this.paw[i], pitch !== 0 ? product(rx(pitch), this.Q0[end]) : this.Q0[end]);
    if (fly > .001) this.Rot[end] = blend(this.Rot[end], product(product(tilt, rx(pitch)), this.Q0[end]), fly);
  }

  fold(/*int*/ start, /*int*/ n, want, /*V*/ ax, extra, tuck) {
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
    if (this.far(start, n, lo, side, extra, x0, y0, tuck) <= want || this.far(start, n, hi, side, extra, x0, y0, tuck) >= want) return;
    for (let i = 0; i < 18; i++) {
      const k = (lo + hi) / 2;
      if (this.far(start, n, k, side, extra, x0, y0, tuck) > want) lo = k; else hi = k;
    }
    this.far(start, n, (lo + hi) / 2, side, extra, x0, y0, tuck);
  }
  /*double*/ far(/*int*/ start, /*int*/ n, k, side, extra, x0, y0, tuck) {
    let x = x0, y = y0, t = 0.0;
    for (let i = 1; i < n; i++) {
      const sign = this.A[BONES + (start + i) * BONE + 23], bend = this.bend[i];
      const w = k < 0 ? k * bend : k * sign * (.3 + Math.min(1, Math.abs(bend)));
      let to = bend + w + (i === n - 1 ? extra : 0) * sign;
      if (tuck !== 0) to = kneel(to, sign, k, n - i, tuck);
      else if (to * sign > 2.65) to = 2.65 * sign;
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
export {neckAngle, contact, kneel};

// Body roles 1..12, followed by toes, fingers and thumb. Animal has its
// own numbering, in the order of the groups in parts below.
const roles = ['','hips','spine','chest','neck','head','Shoulder','UpperArm','LowerArm','Hand','UpperLeg','LowerLeg','Foot'];
export function walkingPose(a, animal) {
  const host = globalThis.__enginePoses;
  if (host?.mark !== MARK || !a.rig.length || a.rig.length > 4096) return null;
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
      A[j + 17] = r.part.share; A[j + 18] = at(r.above); A[j + 19] = 1;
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
      if (A[j + 23] >= 0 && A[j + 22] < 0) return null;
    }
  } else {
    a._frame.toArray(A, 64); A[68] = a.reach; A[69] = a.floor;
    A[70] = a._hind.length; A[71] = a._fore.length; A[72] = at(a._chest); A[73] = a._neck.length; A[74] = a.tail.length;
    A[75] = a.long;
    for (let i = 0; i < a._neck.length; i++) A[BONES + i * BONE + 19] = at(a._neck[i]);
    const pairHip = i => a.legs[i].hip.clone().add(a.legs[i + 1].hip).multiplyScalar(.5);
    pairHip(0).add(pairHip(2)).multiplyScalar(.5).toArray(A, 76);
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
  const originals = new Array(nodes.length);
  if (animal) owned.forEach((index, i) => { originals[index] = a.own[i]; });
  const parts = animal ? null : a.order.map(r => r.part.by);
  const unposed = animal ? null : nodes.map((_, i) => i).filter(i => !role[i]);
  return {solve, A, active: false, parts, nodes, originals, unposed, rows, tails: animal ? a.tail.map(k => BONES + at(k.r) * BONE) : []};
}

// Direct element stores keep the hot path monomorphic even when three.js
// also writes ordinary arrays for the renderer.
function vector(A, j, p) { A[j] = p.x; A[j + 1] = p.y; A[j + 2] = p.z; }
function rotation(A, j, q) { A[j] = q.x; A[j + 1] = q.y; A[j + 2] = q.z; A[j + 3] = q.w; }

function inputs(a, dt, yaw, go, inv, temp, animal) {
  const {A, nodes, originals} = a._solver, size = a.size, st = a.steps, root = a._root, settings = a.settings;
  A[0] = dt; A[1] = +a._first; A[2] = size; A[3] = yaw; A[4] = a.time;
  A[5] = go; A[6] = st.phase; A[7] = st.duty; A[8] = st.speed; A[9] = st.spin;
  A[10] = st.velocity.x; A[11] = st.velocity.z; A[13] = root?.y ?? 0; A[15] = +st.runs;
  A[16] = animal ? st.rate : st.run ?? 0; A[17] = st.carry.y; A[18] = settings.lively; A[19] = settings.bounce;
  const back = animal ? a._back : a.human._back;
  const sin = Math.sin(yaw), cos = Math.cos(yaw);
  if (animal || a.walk) for (let i = 0; i < st.feet.length; i++) {
    const j = FEET + FOOT * i, f = st.feet[i];
    if (animal && !settings.walk) {
      const l = a.legs[i];
      vector(A, j, l.goal); rotation(A, 80 + 4 * i, l.paw); A[j + 10] = l.ground;
      continue;
    }
    vector(A, j, temp.copy(f.foot).applyMatrix4(inv).applyQuaternion(back));
    if (animal) vector(A, j + 3, temp.copy(f.n).transformDirection(inv).applyQuaternion(back));
    else {
      vector(A, j + 3, f.n);
      A[j + 11] = ((f.foot.x - root.x) * sin + (f.foot.z - root.z) * cos) / (st.size ?? 1);
      A[j + 12] = f.air ? f.goal.y : f.at.y;
    }
    A[j + 6] = f.yaw; A[j + 7] = +f.air; A[j + 8] = f.s; A[j + 9] = f.u;
    A[j + 10] = f.air ? f.from.y + (f.goal.y - f.from.y) * smooth(f.s) : animal ? f.foot.y : f.at.y;
  }
  if (!animal && a.walk) {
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
  const {A, rows, parts} = a._solver;
  a._solver.active = true;
  for (let i = 0; i < rows.length; i++) {
    const b = a.own[i].bone, j = rows[i];
    if (A[j + 1] === 1) b.position.fromArray(A, j + 28);
    b.quaternion.fromArray(A, j + 24);
    if (parts) parts[i].fromArray(A, j + 5);
  }
}

// Pack persistent edits only when the author writes to pose. The axes
// depend on the part (see Body.turnFor). Fingers use their hand's grip.
function packPose(a, A) {
  for (let i = 0; i < 2; i++) A[BONES + BONE * A[FEET + FOOT * i + 20] + 23] = 0;
  for (let i = 0; i < a.rig.length; i++) {
    const p = a.rig[i].part;
    if (!p) continue;
    const j = BONES + i * BONE, role = A[j + 1], v = a._pose[p.part];
    A[j + 19] = clamp(v.keep, 0, 1);
    if (role <= 5) { A[j + 20] = v.turn; A[j + 21] = v.bend; A[j + 22] = v.lean; }
    else if (role === 6) { A[j + 20] = v.raise; A[j + 21] = v.forward; }
    else if (role === 7 || role === 10) { A[j + 20] = v.forward; A[j + 21] = v.raise; A[j + 22] = v.twist; }
    else if (role === 8 || role === 11) { A[j + 20] = v.bend; A[j + 21] = v.twist ?? 0; }
    else if (role === 12) { A[j + 20] = v.raise; A[j + 21] = v.turn; }
    else if (role !== 13) { A[j + 20] = v.bend; A[j + 21] = v.turn; A[j + 22] = v.grip; }
    if (role >= 10 && role <= 12) {
      const thigh = BONES + BONE * A[FEET + (p.side === 'left' ? 0 : FOOT) + 20];
      if (v.keep < 1 || A[j + 20] || A[j + 21] || A[j + 22]) A[thigh + 23] = 1;
    }
  }
  A[57] = a._pose.hips.down;
  a._poseDirty = false;
}

export function bodyPose(a, dt, yaw, inv, temp, stands) {
  const {solve, A} = a._solver;
  inputs(a, dt, yaw, a.steps.go, inv, temp, false);
  A[20] = a.settings.armSwing; A[21] = a.settings.lean; A[22] = a._crouch; rotation(A, 24, a._turn);
  A[12] = +stands; A[14] = a.on; A[23] = a._arms; A[58] = +!a.walk;
  const see = a._see, shock = a._shock;
  A[46] = see.on; A[47] = see.turn; A[48] = see.bend;
  A[49] = shock.turn; A[50] = shock.bend; A[51] = shock.lean; A[52] = shock.down;
  A[53] = a._upWas; A[54] = a._air; A[55] = a._hang; A[56] = a._swim;
  if (a._poseDirty) packPose(a, A);
  if (!a.walk) {
    solve.body();
    (a._eyes ??= temp.clone()).fromArray(A, 43);
    output(a);
    return;
  }
  // Pull history back only after JS has advanced it. On consecutive
  // native steps it is already in the shared array.
  if (!a._solver.active) {
    A[32] = a._run; A[33] = a._accel.x; A[34] = a._accel.z; A[35] = a._last.x; A[36] = a._last.z;
    A[37] = a._swingWas ?? 0; A[38] = a._lead; A[39] = a._high; A[40] = a._climb; A[41] = a._yWas; A[42] = a._low;
    for (let i = 0; i < 2; i++) {
      const f = a.steps.feet[i], j = FEET + FOOT * i;
      A[j + 13] = f.pitch ?? 0; A[j + 14] = f.landed ?? 0;
    }
  }
  if (stands && a.on < .995) {
    for (let i = 0; i < 2; i++) A[59 + i] = temp.copy(a.steps.feet[i].at).applyMatrix4(inv).applyQuaternion(a.human._back).y;
  }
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

export function animalPose(a, dt, yaw, go, F, temp, grounded, unit) {
  const {solve, A, tails} = a._solver;
  inputs(a, dt, yaw, go, a._inv, temp, true);
  A[20] = F; A[21] = a._trot; A[22] = a._fast; A[23] = clamp(Number(a.wag) || 0, 0, 1);
  A[12] = +!!grounded; A[14] = a.on; A[58] = +!a.settings.walk;
  A[46] = a._see.on; A[47] = a._see.turn; A[48] = a._see.bend;
  const m = a._motion;
  A[24] = m.hind; A[25] = +m.wrist; A[26] = m.arch; A[27] = m.steer;
  A[28] = m.neck; A[29] = m.nod; A[30] = m.tail; A[31] = m.raise;
  A[113] = m.z; A[114] = m.fx; A[115] = m.bx; A[116] = m.fy; A[117] = m.by;
  A[118] = m.fr; A[119] = m.br; A[120] = m.fyaw; A[121] = m.byaw; A[122] = m.stable;
  A[49] = a._rise; A[50] = a._land; A[51] = a._sit; A[52] = a._lie;
  A[53] = a._low2; A[54] = a._down; A[55] = unit;
  A[56] = +!!a._eat; A[57] = +(a._eat === true);
  A[59] = a._ate ?? 0; A[60] = +(a._ate != null);
  if (a._down >= .002 && a._head) vector(A, 107, a.tip);
  if (!a._solver.active) {
    A[32] = a._high; A[33] = a._rootY ?? a._root.y; A[34] = a._pitch; A[35] = a._roll;
    A[36] = a._gather; A[37] = a._load; A[38] = a._hop; A[39] = a._turn;
    A[40] = a._hold?.[0] ?? 0; A[41] = a._hold?.[1] ?? 0;
    A[42] = a._sag[0]; A[43] = a._sag[1]; A[44] = a._wagTime;
    for (let i = 0; i < tails.length; i++) { A[tails[i] + 12] = a.tail[i].turn; A[tails[i] + 13] = a.tail[i].lift; }
    for (let i = 0; i < 4; i++) {
      const l = a.legs[i], j = FEET + i * FOOT;
      A[j + 13] = l.given ?? 0; A[j + 14] = l.landed ?? 0;
    }
  }
  solve.animal();
  a._high = A[32]; a._rootY = A[33]; a._pitch = A[34]; a._roll = A[35]; a._gather = A[36]; a._load = A[37]; a._hop = A[38]; a._turn = A[39];
  a._hold ??= [0, 0]; a._hold[0] = A[40]; a._hold[1] = A[41]; a._sag[0] = A[42]; a._sag[1] = A[43]; a._wagTime = A[44];
  if (a._head) {
    a._low2 = A[53]; if (A[60]) a._ate = A[59];
    a._head.p.fromArray(A, 110); a._head.q.fromArray(A, 96);
    a._head.q0.fromArray(A, 100); a._head.p0.fromArray(A, 104);
    (a._eyes ??= temp.clone()).copy(a._head.p);
  }
  for (let i = 0; i < tails.length; i++) { a.tail[i].turn = A[tails[i] + 12]; a.tail[i].lift = A[tails[i] + 13]; }
  for (let i = 0; i < 4; i++) {
    const l = a.legs[i], j = FEET + i * FOOT;
    l.goal.fromArray(A, j); l.paw.fromArray(A, 80 + 4 * i);
    l.stands = grounded; l.ground = A[j + 10]; l.fold = A[j + 11]; l.pitch = A[j + 12];
    l.given = A[j + 13]; l.landed = A[j + 14];
  }
  output(a);
  a.object.updateMatrixWorld(true);
}
