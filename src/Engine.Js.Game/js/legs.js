// Walking that is worked out, without clips: feet stand where they were put and step when they have to. For anything with legs: spiders,
// birds, machines, two legs or twenty. (People: Body, in body.js. Dogs, horses, deer: Animal, in animal.js.) Plain three.js.
//   import {Legs} from '../js/engine/legs.js';
//   const legs = new Legs(spider, {level});                 // the model, standing; level: what it walks on
//   each frame, after the game has moved and turned the model:   legs.update(seconds);
// Speed, turning and direction are seen from how the model moves. The legs are found from the skeleton: what ends on the floor.
import {Matrix4, PropertyBinding, Quaternion, Vector3} from 'three';
import {Character, Ground} from './character.js';
import {did, undo} from './human.js';

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const near = (dt, time) => 1 - Math.exp(-dt / time), clamp = (v, a, b) => Math.min(b, Math.max(a, v)), smooth = t => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t), wrap = v => v - Math.floor(v), angle = v => Math.atan2(Math.sin(v), Math.cos(v)), UP = new Vector3(0, 1, 0);
const _a = new Vector3(), _b = new Vector3(), _c = new Vector3(), _d = new Vector3(), _n = new Vector3(), _q = new Quaternion(), _r = new Quaternion(), _m = new Matrix4();
/** The ground made of a group, a mesh, a scene or a list of them; null if it is none of these. */
export const levelOf = (level, model) => {
  const list = [level].flat();
  if (!list.every(l => l?.isObject3D)) return null;
  return model ? Ground.forFeet(list, model) : new Ground(list, null);
};

/**
 * Feet on the ground of a thing that moves: when each lifts, where it comes down, how it goes there. In the space of the world.
 * homes: where the feet stand under the model, [x, z] in its space (its front is +z of `face`); offsets: when each steps in the round, 0..1.
 */
export class Steps {
  constructor(homes, offsets, heels = null) {
    this.feet = homes.map(([x, z], i) => ({i, x, z, offset: offsets[i], at: new Vector3(), n: new Vector3(0, 1, 0), yaw: 0, thing: null, local: new Vector3(), turned: 0, air: false, s: 0, u: 0, from: new Vector3(), yaw0: 0, to: new Vector3(), toN: new Vector3(0, 1, 0), toThing: null, peak: 0, foot: new Vector3(), skip: false, early: false, home: new Vector3(), late: 0}));
    this.heels = heels; this.phase = 0; this.velocity = new Vector3(); this.spin = 0; this.speed = 0; this.go = 0; this.fresh = true; this.runs = false; this.carry = new Vector3(); this.duty = .62; this.rate = 1; this._was = new Vector3(); this._yaw = 0; this._on = null; this._mark = new Vector3(); this._markYaw = 0;
  }
  /** What is under a place: {y, n, thing}, or null. With no level a floor at the height of the model. */
  under(x, z, out) {
    if (!this.ground) { out.y = this.base; out.n.set(0, 1, 0); out.thing = null; return true; }
    const h = this.ground.ray(_a.set(x, this.base + this.above, z), _b.set(x, this.base - this.below, z), null, true); if (!h || h.up < .5) return false; out.y = h.y; out.n.copy(h.n); out.thing = h.thing; return true;
  }
  _put(f, p, n, thing, yaw) { f.at.copy(p); f.n.copy(n); f.yaw = yaw; f.thing = thing; if (thing) { f.local.copy(p).applyMatrix4(thing.inverse); f.turned = yaw - Math.atan2(thing.matrix.elements[8], thing.matrix.elements[10]); } }
  /** In the air: the speed is kept in mind, the feet will be put down anew. */
  fly(dt, p, yaw) { if (dt > 0 && (this.flew || !this.fresh)) { const k = near(dt, .05), v = this.velocity, x = (p.x - this._was.x) / dt, z = (p.z - this._was.z) / dt; if (Math.hypot(x, z) < 60 * (this.size ?? 1)) { v.x += (x - v.x) * k; v.z += (z - v.z) * k; } this.spin *= 1 - k; this.speed = Math.hypot(v.x, v.z); } this._was.copy(p); this._yaw = yaw; this._on = null; this.fresh = this.flew = true; }
  /** Where a foot is to stand: the place wanted, or one beside it where there is ground, and room for heel and toe. */
  _place(f, x, z, yaw) {
    const h = this._hit ??= {y: 0, n: new Vector3(), thing: null}, g = this._hit2 ??= {y: 0, n: new Vector3(), thing: null}, sx = Math.sin(yaw), sz = Math.cos(yaw), size = this.size; let cost = Infinity, some = false;
    if (!this.ground) { this.under(x, z, h); f.to.set(x, h.y, z); f.toN.copy(h.n); f.toThing = null; return true; }
    const tries = this.heels ? [0, 1, -1, 2, -2, 3, -3] : [0, 1, -1, 2, -2]; // along the foot; without a foot that has a length, around the place
    for (let k = 0; k < tries.length; k++) {
      const by = tries[k] * .045 * size, px = this.heels ? x + sx * by : k ? x + Math.cos(k * 1.571) * .12 * size : x, pz = this.heels ? z + sz * by : k ? z + Math.sin(k * 1.571) * .12 * size : z; if (!this.under(px, pz, h)) continue; let c = Math.abs(by) + (1 - h.n.y) * .3 * size + Math.max(0, h.y - this.base - .35 * size) * 2; if (h.y - this.base > this.most) continue; // a wall, not a step
      if (this.heels) for (const e of this.heels) { if (!this.under(px + sx * e, pz + sz * e, g)) { c += size; continue; } const flat = h.y - (h.n.x * sx * e + h.n.z * sz * e) / h.n.y; c += Math.abs(g.y - flat) > .03 * size ? .5 * size : 0; }
      if (c < cost - 1e-6) { cost = c; some = true; f.to.set(px, h.y, pz); f.toN.copy(h.n); f.toThing = h.thing; } if (cost < 1e-6 || (k === 0 && cost < .02 * size)) break;
    }
    if (!some) for (const k of [.6, .3, 0]) { const px = f.home.x + (x - f.home.x) * k, pz = f.home.z + (z - f.home.z) * k; if (this.under(px, pz, h) && h.y - this.base <= this.most) { some = true; f.to.set(px, h.y, pz); f.toN.copy(h.n); f.toThing = h.thing; break; } }
    if (!some) { f.to.set(x, this.base, z); f.toN.copy(UP); f.toThing = null; } return some;
  }
  /**
   * o: {position, yaw, size (length of a leg, in the world), scale, stands, dutyWalk, dutyRun, stride, tolerance}. position: of the model, in the world.
   * After: feet[i].foot (the sole), .yaw, .n, .air, .s (of the step) and .u (of the stand, 0..1); go: 0 stands, 1 walks; run: 0..1.
   */
  update(dt, o) {
    const {position: p, yaw, size, scale = 1} = o; this.base = p.y; this.size = size; this.above = o.above ?? .55 * size; this.below = o.below ?? .75 * size; this.most = o.most ?? this.above; // looked for from far above, so as not to begin inside a step
    // How it moves over what it stands on.
    let stopped = false;
    let on = null; if (this.ground) { const h = this._hit0 ??= {y: 0, n: new Vector3(), thing: null}; if (this.under(p.x, p.z, h)) on = h.thing; } this.carry.set(0, 0, 0);
    if (dt > 0 && (!this.fresh || this.flew)) {
      let bx = this._was.x, bz = this._was.z, by = this._yaw; if (this._on && this._on === on) { _a.copy(this._mark).applyMatrix4(on.matrix); this.carry.subVectors(_a, this._was); bx = _a.x; bz = _a.z; by = this._markYaw + Math.atan2(on.matrix.elements[8], on.matrix.elements[10]); }
      const dx = p.x - bx, dz = p.z - bz, turn = angle(yaw - by); if (o.quadruped) stopped = dx * dx + dz * dz < 1e-8 * size * size && Math.abs(turn) < 1e-5;
      if (Math.hypot(dx, dz) > 1.2 * size + 20 * size * dt) { this.fresh = true; this.flew = false; } else { const k = near(dt, .05), v = this.velocity; v.x += (dx / dt - v.x) * k; v.z += (dz / dt - v.z) * k; this.spin += (turn / dt - this.spin) * k; }
    }
    this._was.copy(p); this._yaw = yaw; this._on = on; if (on) { this._mark.copy(p).applyMatrix4(on.inverse); this._markYaw = yaw - Math.atan2(on.matrix.elements[8], on.matrix.elements[10]); }
    if (this.fresh && !this.flew) { this.velocity.set(0, 0, 0); this.spin = 0; } this.flew = false; const v = this.velocity, speed = this.speed = Math.hypot(v.x, v.z), sin = Math.sin(yaw), cos = Math.cos(yaw), root = Math.sqrt(9.81 * size), froude = speed / root;
    // How people and animals step: longer and quicker the faster, the feet less and less on the ground.
    const run = this.run = o.run ?? smooth((froude - (o.walkTo ?? .55)) / .35), stride = o.stride ?? 2.3; let duty = o.duty ?? o.dutyWalk + (o.dutyRun - o.dutyWalk) * run; if (o.duty === undefined && froude > 1) duty = Math.max(.6 * o.dutyRun, duty - .1 * (froude - 1)); this.duty += (duty - this.duty) * (this.fresh ? 1 : near(dt, .12)); const d = this.duty, moves = speed > .045 * root, still = !moves; this.go += ((moves ? 1 : 0) - this.go) * (this.fresh ? 1 : near(dt, .1));
    const slow = .26 * root / size;
    const cadence = Math.max(moves ? speed / (stride * size * Math.pow(froude, .6)) : 0, slow, Math.min(3 * slow, Math.abs(this.spin) * .35));
    const rate = this.rate = o.quadruped ? Math.min(.27 / Math.max(dt, .001), Math.max(cadence, this.runs && still ? slow * 1.55 : 0)) : cadence;
    const T = 1 / rate, stand = d * T, swing = (1 - d) * T;
    // A turning quadruped follows an arc. Rotate the velocity to the middle
    // of the prediction interval (plus its filter lag), then use the chord.
    // Each shoulder and hip sweeps its own radius, including a pivot in place.
    const animal = o.quadruped;
    const homeOf = (f, ahead, out) => {
      const a = yaw + this.spin * ahead, s = Math.sin(a), c = Math.cos(a), x = f.x * scale, z = f.z * scale;
      if (animal && ahead && Math.abs(this.spin) > .01) {
        const half = .5 * this.spin * ahead, chord = ahead * Math.sin(half) / half;
        const lead = half + clamp(this.spin * .045, -.2, .2), u = Math.cos(lead), w = Math.sin(lead);
        return out.set(p.x + (v.x * u + v.z * w) * chord + x * c + z * s, p.y, p.z + (v.z * u - v.x * w) * chord - x * s + z * c);
      }
      return out.set(p.x + v.x * ahead + x * c + z * s, p.y, p.z + v.z * ahead - x * s + z * c);
    };
    if (this.fresh) { this.fresh = false; this.runs = false; for (const f of this.feet) { homeOf(f, 0, _d); this._place(f, _d.x, _d.z, yaw); this._put(f, f.to, f.toN, f.toThing, yaw); f.air = false; f.foot.copy(f.at); f.s = 0; f.u = .5; } }
    // What stands on something that moves goes with it.
    let need = null, worst = 0; const limit = (o.tolerance ?? .14) * size;
    for (const f of this.feet) { if (f.thing && !f.air) { f.at.copy(f.local).applyMatrix4(f.thing.matrix); f.yaw = f.turned + Math.atan2(f.thing.matrix.elements[8], f.thing.matrix.elements[10]); } homeOf(f, 0, f.home); const off = Math.hypot(f.at.x - f.home.x, f.at.z - f.home.z), miss = off / limit + Math.abs(angle(f.yaw - yaw)) / .5; f.miss = f.air ? 0 : miss; if (!f.air && miss > worst) { worst = miss; need = f; } if (!f.air && off > 1.3 * size) { this._place(f, f.home.x, f.home.z, yaw); this._put(f, f.to, f.toN, f.toThing, yaw); } }
    // Kneeling uses the progression of the fold instead of waiting for
    // another walking cycle. Plant each foot again before resuming steps.
    const settling = animal?.settling && still && !this.runs && Math.abs(this.spin) < .05;
    if (settling || this.kneeling) {
      for (const f of this.feet) {
        if (settling && f.tuck !== (f.tucked ?? 0)) {
          this._place(f, f.home.x, f.home.z, yaw);
          this._put(f, f.to, f.toN, f.toThing, yaw);
          f.tucked = f.tuck;
        }
        f.foot.copy(f.at); f.air = f.early = false; f.u = .5;
        if (settling && f.tuck > 0 && f.tuck < 1) {
          f.air = true; f.s = f.tuck; f.from.copy(f.at);
          f.goal = (f.goal ?? new Vector3()).copy(f.at);
          f.foot.y += .05 * size * 4 * f.s * (1 - f.s);
        }
      }
      this.kneeling = !!settling;
      if (settling) return this;
      for (const f of this.feet) f.tucked = 0;
    }
    // At a gentle start, leave time to shift weight before lifting the
    // first paw. A hard start or a pivot must not leave a foot behind.
    const brace = animal && !this.runs && worst < .56 && this.go < .5 && froude < .5;
    const wants = (moves && !stopped && !brace) || worst > 1 || (this.runs && worst > .45); if (wants && !this.runs) { // off it goes: first the foot that is farthest behind
      let first = need ?? this.feet[0]; if (moves) { let most = -Infinity; for (const f of this.feet) { const behind = (f.home.x - f.at.x) * v.x + (f.home.z - f.at.z) * v.z - 1e-4 * f.offset; if (behind > most) { most = behind; first = f; } } } this.phase = wrap(d - first.offset + 1e-4); this.runs = true; for (const f of this.feet) if (f !== first) f.skip = wrap(this.phase + f.offset) >= d;
    }
    const busy = this.feet.some(f => f.air); if (!wants && !busy) this.runs = false; if (this.runs || busy) this.phase = wrap(this.phase + rate * dt);
    for (const f of this.feet) {
      const t = wrap(this.phase + f.offset), high = t >= d; if (!high) f.skip = false; f.u = this.runs ? clamp(t / d, 0, 1) : .5;
      if (!f.air && high && !f.skip && (this.runs || busy)) { if ((still || stopped) && f.miss < .45) f.skip = true; else { f.air = true; f.s = 0; f.from.copy(f.at); f.yaw0 = f.yaw; f.t0 = animal ? d : t; f.set = false; } }
      if (!f.air && o.far && Math.hypot(f.at.x - f.home.x, f.at.z - f.home.z) > o.far * size) { f.air = true; f.s = 0; f.from.copy(f.at); f.yaw0 = f.yaw; f.t0 = t; f.set = false; f.early = true; } // left behind (a sudden start): it lifts before its turn and comes down with it
      if (!f.air) { f.foot.copy(f.at); continue; }
      // On an abrupt stop the old destination can be several leg lengths
      // ahead. Rebase the horizontal curve on the current paw, leaving a
      // nearly landed paw in place for a separate collecting step.
      if (animal && !f.set) f.halt = 0;
      if (stopped && (!f.set || !f.braking)) {
        f.halt = f.s;
        f.from.x = f.foot.x; f.from.z = f.foot.z;
        const dx = f.foot.x - f.home.x, dz = f.foot.z - f.home.z;
        const keep = Math.min(smooth((f.s - .48) / .4), .54 * size / (Math.hypot(dx, dz) || size));
        this._place(f, f.home.x + dx * keep, f.home.z + dz * keep, yaw);
        f.goal = (f.goal ?? new Vector3()).copy(f.to);
        f.goalYaw = yaw; f.peak = Math.max(f.from.y, f.to.y); f.set = true;
      }
      if (animal) f.braking = stopped;
      const s = f.s = Math.max(f.s, high || (f.early && t >= f.t0) ? clamp((t - f.t0) / (1 - f.t0), 0, 1) : 1), left = (1 - s) * (f.early ? (1 - f.t0) * T : swing);
      // Where it will come down: under the hip when half of the time on the ground is over.
      if (!stopped && (!f.set || s < .75)) {
        const lead = animal ? Math.min(stand * (.5 - (f.i < 2 ? .06 : .035) * run), .5 * size / (speed || root)) : stand * (.5 - .12 * run);
        homeOf(f, left + lead, _d);
        const aim = yaw + this.spin * (left + stand * .5);
        if (!f.set) {
          this._place(f, _d.x, _d.z, aim);
          f.peak = Math.max(f.from.y, f.to.y);
          if (this.ground) for (const k of [.3, .55, .8]) {
            if (this.under(f.from.x + (f.to.x - f.from.x) * k, f.from.z + (f.to.z - f.from.z) * k, this._hit)) f.peak = Math.max(f.peak, this._hit.y);
          }
          f.goal = (f.goal ?? new Vector3()).copy(f.to); f.goalYaw = aim; f.set = true;
        } else if (Math.hypot(_d.x - f.goal.x, _d.z - f.goal.z) > .05 * size) {
          this._place(f, _d.x, _d.z, aim);
          f.peak = Math.max(f.peak, f.to.y);
        }
        const k = near(dt, .05);
        f.goal.lerp(f.to, k); f.goalYaw += angle(aim - f.goalYaw) * k;
      }
      // Hooves clear the ground quickly, then reach down. The forefoot
      // recovers before the hindfoot passes it. Keep zero horizontal speed
      // at both ends, and keep the obstacle envelope for stairs and stones.
      const over = 4 * s * (1 - s), fore = f.i < 2;
      const e = smooth(animal ? s + (fore ? .025 : -.025) * animal.fast * over : s);
      const line = f.from.y + (f.goal.y - f.from.y) * e;
      let lift = (o.lift ?? .1) * size * (.45 + .55 * Math.min(1, froude * 2.2));
      if (animal) {
        const outside = (f.i % 2 ? 1 : -1) * clamp(this.spin * size / root, -.6, .6);
        lift *= (1 + .22 * outside) * (fore ? 1 + .26 * run : .92) * (1 + (.5 - s) * (fore ? .98 : .48));
      }
      f.foot.lerpVectors(f.from, f.goal, animal && f.halt ? smooth((s - f.halt) / (1 - f.halt)) : e);
      f.foot.y = Math.max(line + over * lift * (1 + (o.liftRun ?? 0) * run), over > 0 ? line + (f.peak + lift * .6 - line) * smooth(over * 1.15) : line);
      f.yaw = f.yaw0 + angle(f.goalYaw - f.yaw0) * e; f.n.lerp(f.toN, e).normalize();
      if (s >= 1) { f.early = f.air = false; this._put(f, f.goal, f.toN, f.toThing, f.yaw); if (this.under(f.goal.x, f.goal.z, this._hit3 ??= {y: 0, n: new Vector3(), thing: null})) { f.goal.y = this._hit3.y; this._put(f, f.goal, this._hit3.n, this._hit3.thing, f.yaw); } f.foot.copy(f.at); f.u = 0; }
    }
    return this;
  }
}

/** A chain of joints whose end goes to a place: from the pose it has, each joint moved as little as may be (FABRIK). Points in one space. */
function reach(points, lengths, goal, rounds = 30) {
  const n = points.length - 1, root = _c.copy(points[0]); let sum = 0; for (const l of lengths) sum += l; const far = root.distanceTo(goal);
  if (far >= sum * .999) { const d = _d.subVectors(goal, root).divideScalar(far || 1); for (let i = 1; i <= n; i++) points[i].copy(points[i - 1]).addScaledVector(d, lengths[i - 1]); return; }
  for (let r = 0; r < rounds; r++) { points[n].copy(goal); for (let i = n - 1; i > 0; i--) { _d.subVectors(points[i], points[i + 1]); points[i].copy(points[i + 1]).addScaledVector(_d, lengths[i] / (_d.length() || 1)); } for (let i = 1; i <= n; i++) { _d.subVectors(points[i], points[i - 1]); points[i].copy(points[i - 1]).addScaledVector(_d, lengths[i - 1] / (_d.length() || 1)); } if (points[n].distanceTo(goal) < 1e-4 * sum) break; }
}

/** What ends near the floor, at least two joints from the trunk. */
function ending(nodes, model, at) { const is = new Set(nodes); let low = Infinity, high = -Infinity; for (const b of nodes) { low = Math.min(low, at.get(b).y); high = Math.max(high, at.get(b).y); } const deep = b => { let n = 0; for (let x = b; x && x !== model; x = x.parent) if (is.has(x)) n++; return n; }; return nodes.filter(b => !b.children.some(c => is.has(c)) && at.get(b).y < low + .15 * (high - low) && deep(b) > 2 && !/tail|尾/i.test(b.name)); }
/** The legs of a model that stands: chains of joints that end on the floor, each from where it leaves the others. at: where every node is, in the space of the model. */
export function legsOf(model, feet, code) {
  model.updateWorldMatrix(true, false); model.updateMatrixWorld(true); const inverse = _m.copy(model.matrixWorld).invert().clone(), at = new Map(); let nodes = []; model.traverse(b => { if (b !== model) at.set(b, new Vector3().setFromMatrixPosition(b.matrixWorld).applyMatrix4(inverse)); if (b.isBone) nodes.push(b); }); const bones = nodes.length > 0; if (!bones) model.traverse(b => { if (b !== model && !b.isLight && !b.isCamera) nodes.push(b); }); if (!nodes.length) fail(code, 'the model has no bones and no parts');
  if (!bones && !feet) { const joints = nodes.filter(b => !b.isMesh && !b.isSprite && !b.isLine); if (ending(joints, model, at).length > 1) nodes = joints; } // groups with meshes in them: the groups are the joints
  const is = new Set(nodes), path = b => { const l = []; for (let n = b; n && n !== model; n = n.parent) if (is.has(n)) l.unshift(n); return l; }, names = nodes.slice(0, 60).map(b => b.name).join(', '); let ends, low = Infinity, high = -Infinity; for (const b of nodes) { low = Math.min(low, at.get(b).y); high = Math.max(high, at.get(b).y); }
  if (feet) ends = [feet].flat().map(f => (f?.isObject3D ? f : model.getObjectByName(String(f)) ?? model.getObjectByName(PropertyBinding.sanitizeNodeName(String(f)))) ?? fail(code, `there is no foot '${f}'. There are: ${names}`));
  else ends = ending(nodes, model, at);
  if (ends.length < 2) fail(code, `${ends.length ? 'only one leg' : 'no legs'} to be found: a leg is a chain of joints that ends on the floor. Name the ends: feet: ['...', '...']. There are: ${names}`);
  // Ends that meet just above the floor are toes of one foot: the longest counts.
  const ways = ends.map(path), shared = (a, b) => { let n = 0; while (a[n] && a[n] === b[n]) n++; return n; }, one = []; let top = -Infinity; for (const w of ways) for (const b of w) top = Math.max(top, at.get(b).y);
  for (const w of ways) { const i = feet ? -1 : one.findIndex(o => { const n = shared(o, w); return n && at.get(w[n - 1]).y < low + .3 * (top - low); }); if (i < 0) one.push(w); else if (w.length > one[i].length) one[i] = w; }
  if (one.length < 2) fail(code, `only one leg to be found. Name the ends: feet: ['...', '...']. There are: ${names}`);
  const chains = one.map(w => w.slice(Math.min(w.length - 2, Math.max(...one.map(o => o === w ? 0 : shared(o, w)))))), n = Math.min(...one.slice(1).map(w => shared(w, one[0]))); return {at, nodes, path, names, chains, trunk: n ? one[0][n - 1] : null};
}

const OPTIONS = {level: null, feet: null, stepHeight: undefined, stride: undefined, sway: 1};
export class Legs {
  /**
   * who: a model that stands, or a Character. level: the group, meshes or scene it walks on (none: a flat floor at the height of the model).
   * feet: the names of the ends of the legs, where they cannot be found. stepHeight: how high they are lifted (metres of the scene); stride: length of a round in leg lengths at a walk; sway: 0..1, how much the body goes with the steps.
   */
  constructor(who, options = {}) {
    if (options === null || typeof options !== 'object') fail('LEGS_SETTING', 'new Legs(model, {level, feet}) needs an object with settings'); for (const k in options) if (!(k in OPTIONS)) fail('LEGS_SETTING', `new Legs() has no '${k}'. It has: ${Object.keys(OPTIONS).join(', ')}`); const o = {...OPTIONS, ...options}; for (const k of ['stepHeight', 'stride', 'sway']) if (o[k] !== undefined && !(Number.isFinite(o[k]) && o[k] >= 0)) fail('LEGS_SETTING', `${k} is a number from 0, not ${o[k]}`);
    const hero = this.character = who instanceof Character ? who : null, model = this.object = hero?.object ?? who; if (!model?.isObject3D) fail('LEGS_MODEL', 'the first argument is the model, e.g. gltf.scene'); this.settings = o; this.ground = o.level === null ? hero?.world ?? null : levelOf(o.level, model) ?? fail('LEGS_LEVEL', 'level is a group, a mesh, the scene, or a list of them'); this._own = !hero || o.level !== null;
    const {at, chains, trunk} = legsOf(model, o.feet, 'LEGS_MODEL'); this.trunk = trunk;
    this.legs = chains.map(chain => { while (chain.length > 3 && at.get(chain[0]).distanceTo(at.get(chain[1])) < 1e-3) chain = chain.slice(1); const end = chain.at(-1), points = chain.map(b => at.get(b)); let long = 0; for (let i = 1; i < points.length; i++) long += points[i].distanceTo(points[i - 1]); return {chain, end, long, home: at.get(end).clone(), hip: points[0].clone(), points: chain.map(() => new Vector3()), lengths: new Array(chain.length - 1).fill(0), goal: new Vector3()}; }).filter(l => l.chain.length > 1 && l.long > 0);
    // Rows from the front to the back; neighbours never step together.
    const mid = this.legs.reduce((s, l) => s + l.home.x, 0) / this.legs.length, sides = {left: this.legs.filter(l => l.home.x > mid).sort((a, b) => b.home.z - a.home.z), right: this.legs.filter(l => l.home.x <= mid).sort((a, b) => b.home.z - a.home.z)}, count = this.legs.length; for (const [s, list] of [[0, sides.left], [1, sides.right]]) list.forEach((l, row) => { l.offset = count === 4 && list.length === 2 ? wrap((row + s) % 2 * .5 + (row ? 0 : .12)) : wrap((row + s) % 2 * .5 + row * .04); });
    this.long = this.legs.reduce((s, l) => s + l.long, 0) / count; this.reach = this.legs.reduce((s, l) => s + l.home.distanceTo(l.hip), 0) / count; this.steps = new Steps(this.legs.map(l => [l.home.x, l.home.z]), this.legs.map(l => l.offset)); this.steps.ground = this.ground; const f = this.floor = Math.min(...this.legs.map(l => l.home.y)); this.floor = Math.abs(f) < .3 * this.reach ? Math.min(0, f) : f;
    const own = [...new Set([this.trunk, ...this.legs.flatMap(l => l.chain)].filter(Boolean))]; this.own = own.map(bone => ({bone, turn: new Quaternion(), place: new Vector3(), madeTurn: null, madePlace: null})); this.lift = 0; this.lean = 0; this.roll = 0; this._first = true; this.on = 1;
  }
  /** What is known of the steps: {speed, spin, run}; feet: [{air, position}]. */
  get values() { return {speed: this.steps.speed, spin: this.steps.spin, run: this.steps.run ?? 0}; }
  get feet() { return this.steps.feet.map(f => ({air: f.air, position: f.foot})); }

  /** Each frame, after the model has been moved and after its clips, if it has any. grounded: false in the air: the legs are then left as they are. */
  update(seconds, {grounded = this.character ? this.character.grounded : true} = {}) {
    if (!Number.isFinite(seconds) || seconds < 0) fail('LEGS_SETTING', `update(seconds): seconds is a number from 0, not ${seconds}`); const dt = Math.min(seconds, .1), model = this.object, st = this.steps; if (this.ground && this._own) this.ground.look(this); for (const w of this.own) undo(w);
    model.updateWorldMatrix(true, false); model.updateMatrixWorld(true); const e = model.matrixWorld.elements, size = Math.hypot(e[4], e[5], e[6]), yaw = Math.atan2(e[8], e[10]), base = _n.setFromMatrixPosition(model.matrixWorld).clone(); base.y += this.floor * size; const L = this.reach * size;
    if (!grounded) st.fly(dt, base, yaw); this.on += ((grounded ? 1 : 0) - this.on) * (this._first ? 1 : near(dt, .07)); if (this.on < .01) { for (const w of this.own) did(w); return this; }
    if (grounded) st.update(dt, {position: base, yaw, size: L, scale: size, dutyWalk: this.legs.length > 4 ? .6 : this.legs.length === 4 ? .66 : .62, dutyRun: this.legs.length > 4 ? .5 : .42, stride: this.settings.stride ?? (this.legs.length > 4 ? 1.5 : 2.1), lift: this.settings.stepHeight !== undefined ? this.settings.stepHeight / L : .16, above: Math.max(.9 * L, .5 * this.long * size), below: 1.2 * L, tolerance: .16});
    // The body over its feet: as high as they stand, tilted with them.
    let y = 0, sx = 0, sz = 0, xx = 1e-9, zz = 1e-9, bob = 0; const feet = st.feet, cos = Math.cos(yaw), sin = Math.sin(yaw); const ground = feet.map(f => f.air ? f.from.y + (f.goal.y - f.from.y) * smooth(f.s) : f.foot.y); for (const g of ground) y += (g - base.y) / feet.length; feet.forEach((f, i) => { const x = f.x * size, z = f.z * size, h = ground[i] - base.y - y; sx += x * h; sz += z * h; xx += x * x; zz += z * z; if (f.air) bob += 4 * f.s * (1 - f.s) / feet.length; });
    const k = this._first ? 1 : near(dt, .11), tiltX = clamp(sz / zz, -.8, .8), tiltZ = clamp(sx / xx, -.8, .8); this.lift += (y + bob * .05 * L * this.settings.sway - this.lift) * k; this.lean += (Math.atan(tiltX) - this.lean) * k; this.roll += (Math.atan(tiltZ) - this.roll) * k; this._first = false; const w = this.on;
    const trunk = this.trunk; if (trunk) { const p = _a.setFromMatrixPosition(trunk.matrixWorld); p.y += this.lift * w; trunk.parent.updateWorldMatrix(true, false); trunk.position.copy(trunk.parent.worldToLocal(p)); _q.setFromAxisAngle(_b.set(cos, 0, -sin), -this.lean * w).multiply(_r.setFromAxisAngle(_c.set(sin, 0, cos), this.roll * w)); trunk.getWorldQuaternion(_r); _q.multiply(_r); trunk.quaternion.copy(trunk.parent.getWorldQuaternion(_r).invert().multiply(_q)); trunk.updateMatrixWorld(true); }
    this.legs.forEach((l, i) => {
      const f = feet[i], pts = l.points; for (let j = 0; j < pts.length; j++) pts[j].setFromMatrixPosition(l.chain[j].matrixWorld); for (let j = 0; j < l.lengths.length; j++) l.lengths[j] = pts[j].distanceTo(pts[j + 1]); const goal = l.goal.copy(f.foot); goal.y += (l.home.y - this.floor) * size; if (w < 1) goal.lerp(pts.at(-1), 1 - w); const end = pts.at(-1);
      // First the whole leg is swung towards the place, then its joints give way: so it bends the way it is built.
      const from = _a.subVectors(end, pts[0]), to = _b.subVectors(goal, pts[0]); _q.setFromUnitVectors(_c.copy(from).normalize(), _d.copy(to).normalize()); for (let j = 1; j < pts.length; j++) pts[j].sub(pts[0]).applyQuaternion(_q).add(pts[0]); reach(pts, l.lengths, goal);
      for (let j = 0; j < pts.length - 1; j++) { const bone = l.chain[j], here = _a.setFromMatrixPosition(bone.matrixWorld), next = _b.setFromMatrixPosition(l.chain[j + 1].matrixWorld).sub(here).normalize(), want = _c.subVectors(pts[j + 1], here).normalize(); _q.setFromUnitVectors(next, want); bone.getWorldQuaternion(_r); _q.multiply(_r); bone.quaternion.copy(bone.parent.getWorldQuaternion(_r).invert().multiply(_q)); bone.updateMatrixWorld(true); }
    });
    for (const o of this.own) did(o); return this;
  }
}
Legs.prototype[Symbol.for('engine.part')] = true; Steps.prototype[Symbol.for('engine.part')] = true;
