// People who move without clips: standing, walking, running, jumping, crouching and swimming are worked out from how the model moves,
// with the feet on whatever ground there is. And over that, or over clips: poses in plain words, looking at things, being hit.
//   import {Body} from '../js/engine/body.js';
//   const body = new Body(hero);                            // hero: a Character. Or a model: new Body(gltf.scene, {level})
//   each frame, after hero.update:  body.update(seconds);
//   body.look(lamp);   body.pose.chest.turn = .4;   body.act([[.12, {rightUpperArm: {forward: -.6}}], [.1, {rightUpperArm: {forward: 1.6}}], [.3]]);
// With clips: new Body(hero, {walk: false}); then anim.update, body.update, limbs.update. Any human model will do: human.js finds its bones.
import {Matrix4, Quaternion, Vector3} from 'three';
import {walkingPose, bodyPose} from './pose-solve.js';
import {Character} from './character.js';
import {did, humanOf, independentTarget, undo, walking} from './human.js';
import {Steps, levelOf} from './legs.js';

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const near = (dt, time) => 1 - Math.exp(-dt / time), clamp = (v, a, b) => Math.min(b, Math.max(a, v)), smooth = t => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t), mix = (a, b, t) => a + (b - a) * t, PI = Math.PI, X = new Vector3(1, 0, 0), Y = new Vector3(0, 1, 0), Z = new Vector3(0, 0, 1);
const _a = new Vector3(), _b = new Vector3(), _c = new Vector3(), _d = new Vector3(), _e = new Vector3(), _q = new Quaternion(), _r = new Quaternion(), _s = new Quaternion(), _m = new Matrix4(), _w = new Quaternion();
// Symplectic spring step. Keep the velocities in their own fields so
// a crowd looking at a target needn't build property names per joint.
const velocity = (x, v, to, w, dt, z = 1) => v + (-2 * z * w * v - w * w * (x - to)) * dt;
const legPair = () => SIDES.map(s => ({s, goal: new Vector3(), foot: new Quaternion(), hip: new Vector3(), pitch: 0}));
const SIDES = ['left', 'right'];
// What each part can do, in radians. Standing upright with hanging arms, everything is 0.
const CAN = {
  hips: ['turn', 'bend', 'lean', 'down', 'keep'], spine: ['turn', 'bend', 'lean', 'keep'], chest: ['turn', 'bend', 'lean', 'keep'], neck: ['turn', 'bend', 'lean', 'keep'], head: ['turn', 'bend', 'lean', 'keep'],
  Shoulder: ['raise', 'forward', 'keep'], UpperArm: ['forward', 'raise', 'twist', 'keep'], LowerArm: ['bend', 'twist', 'keep'], Hand: ['bend', 'turn', 'grip', 'keep'], UpperLeg: ['forward', 'raise', 'twist', 'keep'], LowerLeg: ['bend', 'keep'], Foot: ['raise', 'turn', 'keep'],
};
const TRUNK = ['hips', 'spine', 'chest', 'neck', 'head'], ARM = ['Shoulder', 'UpperArm', 'LowerArm', 'Hand'], LEG = ['UpperLeg', 'LowerLeg', 'Foot'], NAMES = [...TRUNK, ...SIDES.flatMap(s => [...ARM, ...LEG].map(l => s + l))];
const canOf = name => CAN[name] ?? CAN[name.replace(/^(left|right)/, '')], otherOf = name => name.startsWith('left') ? 'right' + name.slice(4) : name.startsWith('right') ? 'left' + name.slice(5) : name;
const check = (name, key, v) => { if (!canOf(name).includes(key)) fail('BODY_POSE', `${name} has no '${String(key)}'. It has: ${canOf(name).join(', ')}`); if (!Number.isFinite(v)) fail('BODY_POSE', `${name}.${key} is a number, not ${v}`); return v; };
const partName = name => NAMES.includes(name) ? name : fail('BODY_POSE', `there is no part '${String(name)}'. There are: ${NAMES.join(', ')}`);
const zero = name => Object.fromEntries(canOf(name).map(k => [k, k === 'keep' ? 1 : 0]));

/** The turn a part makes from standing, out of its numbers. In its parent's frame (x: its left, y: up, z: the front). */
function turnFor(name, side, v, out) {
  const s = side === 'right' ? -1 : 1, kind = side ? name.slice(side.length) : name;
  switch (kind) {
    case 'Shoulder': return out.setFromAxisAngle(Z, s * v.raise).multiply(_w.setFromAxisAngle(Y, -s * v.forward));
    case 'UpperArm': return out.setFromAxisAngle(X, -v.forward).multiply(_w.setFromAxisAngle(Z, s * (v.raise - PI / 2))).multiply(_w.setFromAxisAngle(X, s * v.twist));
    case 'LowerArm': return out.setFromAxisAngle(Y, -s * v.bend).multiply(_w.setFromAxisAngle(X, s * v.twist));
    case 'Hand': return out.setFromAxisAngle(Z, -s * v.bend).multiply(_w.setFromAxisAngle(Y, -s * v.turn));
    case 'UpperLeg': return out.setFromAxisAngle(X, -v.forward).multiply(_w.setFromAxisAngle(Z, s * v.raise)).multiply(_w.setFromAxisAngle(Y, s * v.twist));
    case 'LowerLeg': return out.setFromAxisAngle(X, v.bend);
    case 'Foot': return out.setFromAxisAngle(Y, s * v.turn).multiply(_w.setFromAxisAngle(X, -v.raise));
    default: return out.setFromAxisAngle(Y, v.turn).multiply(_w.setFromAxisAngle(X, v.bend)).multiply(_w.setFromAxisAngle(Z, -v.lean));
  }
}
/** Numbers over a clip: added to what it does. In the parent's frame for arms and legs, in its own for the rest. */
function addTo(name, side, v, q) {
  const s = side === 'right' ? -1 : 1, kind = side ? name.slice(side.length) : name;
  if (kind === 'UpperArm' || kind === 'UpperLeg') q.premultiply(_w.setFromAxisAngle(Z, s * v.raise)).premultiply(_w.setFromAxisAngle(X, -v.forward)).multiply(_w.setFromAxisAngle(kind === 'UpperArm' ? X : Y, s * v.twist)); else q.multiply(turnFor(name, side, v, _r));
}

const OPTIONS = {level: null, walk: true, bones: undefined, armSwing: 1, bounce: 1, lean: 1, stride: undefined, lively: 1};
export class Body {
  /**
   * who: a Character, or a model that something else moves; then level: the group, meshes or scene it walks on (none: a flat floor at its height).
   * walk: false leaves standing and walking to the clips. bones: {leftHand: 'name'} where one cannot be found.
   * The manner: armSwing, bounce, lean, lively (breathing and shifting while he stands): 1 is usual, 0 none; stride: 2.3 is usual, less makes short quick steps.
   */
  constructor(who, options = {}) {
    if (options === null || typeof options !== 'object') fail('BODY_SETTING', 'new Body(model, {level}) needs an object with settings'); for (const k in options) if (!(k in OPTIONS)) fail('BODY_SETTING', `new Body() has no '${k}'. It has: ${Object.keys(OPTIONS).join(', ')}`); const o = this.settings = {...OPTIONS, ...options}; for (const k of ['armSwing', 'bounce', 'lean', 'lively', 'stride']) if (o[k] !== undefined && !(Number.isFinite(o[k]) && o[k] >= 0)) fail('BODY_SETTING', `${k} is a number from 0, not ${o[k]}`);
    const hero = this.character = who instanceof Character ? who : null, model = this.object = hero?.object ?? who?.scene ?? who; if (!model?.isObject3D) fail('BODY_MODEL', 'the first argument is a Character or a model, e.g. gltf.scene');
    const h = this.human = humanOf(model, o.bones); this.walk = !!o.walk; const ground = !this.walk ? null : o.level === null ? hero?.world ?? null : levelOf(o.level, model) ?? fail('BODY_LEVEL', 'level is a group, a mesh, the scene, or a list of them'); this._ownGround = !!ground && ground !== hero?.world;
    const {left: l, right: r} = h.sides, B = h.bones, rest = b => h._at(b); this.sole = (l.ankle.y + r.ankle.y) / 2 - h.floor; const tall = h.height, toe = s => B[s + 'Toes'] ? clamp(rest(B[s + 'Toes']).z - h.sides[s].ankle.z, .06 * tall, .14 * tall) : .1 * tall; this.ball = (toe('left') + toe('right')) / 2; this.heel = .035 * tall;
    this.steps = new Steps([[l.hip.x * .82 + l.ankle.x * .18, l.ankle.z], [r.hip.x * .82 + r.ankle.x * .18, r.ankle.z]], [0, .5], [-this.heel, this.ball * 1.15]); this.steps.ground = ground; if (this.walk) walking.add(model);
    // The bones in the order of the tree, only those that lead to parts of the body; for each part its turn away from the common pose.
    const parts = new Map(), put = (bone, part, side, share = 1, finger = 0) => { if (bone && !parts.has(bone)) parts.set(bone, {bone, part, side, share, finger, by: new Quaternion(), base: new Quaternion()}); };
    put(B.hips, 'hips', null); for (const b of B.spine) put(b, 'spine', null, 1 / B.spine.length); put(B.chest, 'chest', null); for (const b of B.neck) put(b, 'neck', null, 1 / B.neck.length); put(B.head, 'head', null);
    for (const s of SIDES) { for (const k of [...ARM, ...LEG]) for (const b of [B[s + k], ...(k === 'Hand' ? h.extras.get(s + 'Hand') ?? [] : [])]) put(b, s + k, s); put(B[s + 'Toes'], s + 'Foot', s, 1, 3); for (const f of ['Thumb', 'Index', 'Middle', 'Ring', 'Little']) for (let i = 1; i < 4; i++) put(B[s + f + i], s + 'Hand', s, 1, f === 'Thumb' ? 2 : 1); }
    const need = new Set(); for (const b of parts.keys()) for (let n = b; n && n !== model; n = n.parent) need.add(n); this.nodes = h._rest.nodes.filter(n => need.has(n)); const index = new Map(this.nodes.map((n, i) => [n, i]));
    this.rig = this.nodes.map(n => ({node: n, part: parts.get(n) ?? null, up: index.get(n.parent) ?? -1, canon: h.canonical.get(n) ?? null, q: new Quaternion(), p: new Vector3(), s: new Vector3(1, 1, 1), above: null})); const byBone = new Map(this.rig.map(r => [r.node, r])); this.parts = {}; for (const r of this.rig) { if (!r.part) continue; let up = r.node.parent; while (up && up !== model && !parts.has(up)) up = up.parent; r.above = up && up !== model ? byBone.get(up) : null; if (!r.part.finger) (this.parts[r.part.part] ??= []).push(r); }
    this.order = [...this.rig].filter(r => r.part); this.missing = NAMES.filter(n => !this.parts[n]); this.own = this.order.map(r => ({bone: r.node, turn: new Quaternion(), place: new Vector3(), madeTurn: null, madePlace: null}));
    // What the game writes: body.pose.chest.turn = .4
    const values = this._pose = Object.fromEntries(NAMES.map(n => [n, zero(n)])), faces = Object.fromEntries(NAMES.map(n => [n, new Proxy(values[n], {set: (t, k, v) => { t[k] = check(n, k, v); this._poseDirty = true; return true; }, get: (t, k) => typeof k === 'symbol' || k in t ? t[k] : check(n, k, 0)})]));
    this.pose = new Proxy(faces, {get: (t, k) => typeof k === 'symbol' || k === 'toJSON' ? undefined : t[partName(k)], set: (t, k, v) => { partName(k); if (v === null || typeof v !== 'object') fail('BODY_POSE', `pose.${k} is an object like {${canOf(k)[0]}: .4}, not ${v}`); this._poseDirty = true; Object.assign(values[k], zero(k)); for (const key in v) values[k][key] = check(k, key, v[key]); return true; }});
    this.values = {}; this._gait = Object.fromEntries(NAMES.map(n => [n, zero(n)])); this._sum = {}; this._acts = []; this._look = null; this._see = {turn: 0, bend: 0, vt: 0, vb: 0, on: 0, von: 0}; this._shock = {turn: 0, bend: 0, lean: 0, down: 0, vt: 0, vb: 0, vl: 0, vd: 0}; this.time = 0; this._first = true; this.on = 1; this._crouch = 0; this._swim = 0; this._ahead = 0; this._run = 0; this._arms = 1; this._lead = 1; this._aside = 0; this._hang = 0; this._high = 0; this._climb = 0; this._fall = 0; this._air = 0; this._accel = new Vector3(); this._last = new Vector3(); this._upWas = 0; this._yWas = 0; this._slope = 0; this._hipsAt = new Vector3(); this._goal = {left: new Vector3(), right: new Vector3()}; this._pitch = {left: 0, right: 0}; this._low = 0;
    this.lengths = {}; for (const s of SIDES) { const g = h.sides[s]; this.lengths[s] = {upper: g.upper, lower: g.lower, hip: g.hip.clone().sub(h.middle)}; } this._headOff = rest(B.head).clone().sub(h.middle);
    this._solver = walkingPose(this, false);
    if (this._solver) this._pair = legPair();
  }

  /** Eyes on a thing: an Object3D, a Vector3 of the world, or () => Vector3; null lets go. Head, neck and chest share it; what is behind him he does not follow. */
  look(target, {strength = 1} = {}) { if (target !== null && !(target?.isObject3D || target?.isVector3 || typeof target === 'function')) fail('BODY_TARGET', 'look() needs an Object3D, a Vector3, a function that gives one, or null'); if (!Number.isFinite(strength) || strength < 0 || strength > 1) fail('BODY_SETTING', `strength is a number from 0 to 1, not ${strength}`); if (target) this._look = {target, strength}; else this._look = null; return this; }

  /** Pushed by a blow: direction (Vector3 of the world, the way the blow goes), strength: 1 a punch. He gives way and comes back. */
  hit(direction, strength = 1) {
    if (!direction?.isVector3 || !(direction.lengthSq() > 0)) fail('BODY_TARGET', 'hit(direction, strength): direction is a Vector3, the way the blow goes'); if (!Number.isFinite(strength)) fail('BODY_SETTING', `strength is a number, not ${strength}`); const d = this._toBody(_a.copy(direction).normalize(), false), k = this._shock; k.vb += d.z * 7 * strength; k.vl += d.x * 7 * strength; k.vt += (d.x * .4 - d.z * .3) * 6 * strength; k.vd += (.6 + Math.max(0, -d.y)) * 1.1 * strength; return this;
  }

  /**
   * A movement out of poses, over whatever he does: [[seconds, {part: {forward: 1.4, ...}}], ...]. Each pose is reached in its time; parts that were named stay in it until the end, [.3] alone lets go of them.
   * Numbers count from standing with hanging arms. mirror: left and right changed about; speed; loop; end: called at the end. Returns {stop(fade)}.
   */
  act(poses, {mirror = false, speed = 1, loop = false, end = null} = {}) {
    if (!Array.isArray(poses) || !poses.length) fail('BODY_POSE', 'act() needs a list of poses: [[.2, {rightUpperArm: {forward: 1.5}}], [.3]]'); if (!Number.isFinite(speed) || speed <= 0) fail('BODY_SETTING', `speed is a number over 0, not ${speed}`); if (end !== null && typeof end !== 'function') fail('BODY_SETTING', 'end is a function'); const keys = [], used = new Set(); let t = 0;
    for (const p of poses) { if (!Array.isArray(p) || !Number.isFinite(p[0]) || p[0] < 0) fail('BODY_POSE', 'a pose in act() is [seconds, {part: {...}}]'); t += p[0]; const pose = {}; for (const [name, v] of Object.entries(p[1] ?? {})) { partName(name); const to = mirror ? otherOf(name) : name; pose[to] = zero(name); for (const k in v) pose[to][k] = check(name, k, v[k]) * (mirror && to === name && (k === 'turn' || k === 'lean') ? -1 : 1); used.add(to); } keys.push({t, pose, free: !p[1]}); }
    // Each part goes from pose to pose where it is named; between them it stays on its way.
    const lines = [...used].map(name => { const line = [{t: 0, v: null}]; for (const k of keys) { if (k.pose[name]) line.push({t: k.t, v: k.pose[name]}); else if (k.free) line.push({t: k.t, v: null}); } return {name, line}; });
    for (const a of this._acts) if (!a.out && [...used].some(n => a.used.has(n))) a.out = {t: 0, time: .12}; const act = {lines, used, length: t, time: 0, speed, loop, end, out: null}; this._acts.push(act); return {stop: (fade = .15) => { act.out ??= {t: 0, time: fade}; }, get playing() { return !act.out && !act.done; }};
  }

  _toBody(v, point = true) { const m = _m.copy(this.object.matrixWorld).invert(); if (point) v.applyMatrix4(m); else v.transformDirection(m); return v.applyQuaternion(this.human._back); }

  /** Each frame, after the model has been moved (and after its clips). values: as a Character gives them ({grounded, up, crouching, ...}); taken from it by itself. */
  update(seconds, values = this.character?.values) {
    if (!Number.isFinite(seconds) || seconds < 0) fail('BODY_SETTING', `update(seconds): seconds is a number from 0, not ${seconds}`); const dt = Math.min(seconds, .1), model = this.object, h = this.human; if (values) Object.assign(this.values, values); const v = this.values; this.time += dt;
    if (this._ownGround) this.steps.ground.look(this);
    // A target may inspect the unposed skeleton or even start an act.
    const solver = this._solver, replace = !!solver && this.walk && !this._acts.length && independentTarget(model, this._look?.target);
    for (const w of this.own) undo(w, replace);
    model.updateWorldMatrix(true, false); const M = model.matrixWorld.elements, size = this.size = Math.hypot(M[4], M[5], M[6]); this._turn ??= new Quaternion(); this._turn.setFromRotationMatrix(_m.copy(model.matrixWorld).scale(_a.setScalar(1 / size))).multiply(h.frame); // the common frame in the world
    this._reflexes(dt);
    // Clip squats require the original ankle positions. Finish them in JS.
    const native = !!solver && !this._acts.length && (this.walk
      ? !v.climbing && !v.hanging && !v.mounting && !v.swimming && this._hang <= .001 && this._swim <= .001
      : !this._pose.hips.down && this._shock.down <= .002);
    if (solver && !native) solver.active = false;
    if (this.walk) this._move(dt, v, size, native);
    else if (native) bodyPose(this, dt, 0, null, _a, false);
    else this._read();
    if (!native) { this._poses(dt); this._write(); }
    this._first = false; for (const w of this.own) did(w); return this;
  }

  /** The clip's pose, as turns away from the common pose. */
  _read() { for (const r of this.rig) { const up = this.rig[r.up]; if (up) r.q.copy(up.q).multiply(r.node.quaternion); else { r.q.copy(r.node.quaternion); for (let n = r.node.parent; n && n !== this.object; n = n.parent) r.q.premultiply(n.quaternion); } if (r.part) { r.part.by.copy(this.human._back).multiply(r.q).multiply(_q.copy(r.canon).invert()); r.part.base.copy(r.above ? _q.copy(r.above.part.by).invert().multiply(r.part.by) : r.part.by); } } }

  /** Looking, and giving way. */
  _reflexes(dt) {
    const see = this._see;
    let turn = 0, bend = 0, on = 0;
    if (this._look) { const {target, strength} = this._look, p = typeof target === 'function' ? target() : target; if (!p?.isVector3 && !p?.isObject3D) fail('BODY_TARGET', `the function for look() gave ${p}`); if (p.isObject3D) { p.updateWorldMatrix(true, false); _a.setFromMatrixPosition(p.matrixWorld); } else _a.copy(p); this._toBody(_a).sub(this._first ? _b.copy(this.human.middle).add(this._headOff) : this._eyes ?? _b.copy(this.human.middle).add(this._headOff)); const flat = Math.hypot(_a.x, _a.z); turn = Math.atan2(_a.x, _a.z); bend = clamp(-Math.atan2(_a.y, flat), -1, .9); on = strength * smooth((2.6 - Math.abs(turn)) / .5) * smooth(flat / (.15 * this.human.height)); if (Math.abs(turn) > 2.2 && Math.sign(turn) !== Math.sign(see.turn) && Math.abs(see.turn) > .3) turn = see.turn; turn = clamp(turn, -1.45, 1.45); }
    if (this._first) { see.turn = turn; see.bend = bend; see.on = on; return; }
    const n = Math.max(1, Math.ceil(dt / .017)), q = this._shock;
    dt /= n;
    for (let i = 0; i < n; i++) {
      see.von = velocity(see.on, see.von, on, 9, dt); see.on += see.von * dt;
      if (on > .01) {
        if (see.on < .05) { see.turn = turn; see.bend = bend; see.vt = see.vb = 0; }
        else {
          see.vt = velocity(see.turn, see.vt, turn, 13, dt); see.turn += see.vt * dt;
          see.vb = velocity(see.bend, see.vb, bend, 13, dt); see.bend += see.vb * dt;
        }
      }
      q.vt = velocity(q.turn, q.vt, 0, 12, dt, .55); q.turn += q.vt * dt;
      q.vb = velocity(q.bend, q.vb, 0, 12, dt, .55); q.bend += q.vb * dt;
      q.vl = velocity(q.lean, q.vl, 0, 12, dt, .55); q.lean += q.vl * dt;
      q.vd = velocity(q.down, q.vd, 0, 13, dt, .7); q.down += q.vd * dt;
    }
  }

  /** Where the feet are and what the rest does with it, in numbers. */
  _move(dt, v, size, native) {
    const h = this.human, st = this.steps, g = this._gait, S = this.settings, M = this.object.matrixWorld.elements, L = h.leg * size, root = this._root ??= new Vector3(); root.set(M[12], M[13], M[14]); root.y += h.floor * size; _a.copy(h.front).transformDirection(this.object.matrixWorld); const yaw = Math.atan2(_a.x, _a.z), first = this._first, ease = (key, to, time) => this[key] += (to - this[key]) * (first ? 1 : near(dt, time));
    const holds = !!(v.climbing || v.hanging || v.mounting), swims = !!v.swimming, stands = !holds && !swims && v.grounded !== false; if (!native) for (const n of NAMES) Object.assign(g[n], zero(n));
    ease('_hang', holds ? 1 : 0, .1); ease('_swim', swims ? 1 : 0, .18); const crouch = ease('_crouch', v.crouching && stands ? 1 : 0, .1);
    // Down on the ground again: the knees give way as fast as he came.
    const up = v.up ?? 0; if (stands && this._air > 0 && this._upWas < 0) this._shock.vd += clamp(-this._upWas / Math.sqrt(9.81 * L), 0, 2.6) * 2; if (!stands) { this._air += dt; this._upWas = up; } else this._air = 0; if (!stands) st.fly(dt, root, yaw); ease('on', stands ? 1 : 0, stands ? .05 : .09);
    ease('_aside', st.speed > .05 * L ? Math.abs(st.velocity.x * Math.cos(yaw) - st.velocity.z * Math.sin(yaw)) / st.speed : 0, .15); // to the side in short steps: the legs do not cross
    if (stands) st.update(dt, {position: root, yaw, size: L, scale: size, dutyWalk: .63, dutyRun: .36, stride: (S.stride ?? 2.3) * (1 - .62 * this._aside), lift: .055, liftRun: 3.2, above: .95 * L, most: Math.max(.5 * L, 1.4 * (this.character?.settings.stepHeight ?? .3 * L)), below: .5 * L, tolerance: .15});
    if (native) {
      ease('_arms', stands ? 1 : 0, stands ? .15 : .1);
      return bodyPose(this, dt, yaw, _m.copy(this.object.matrixWorld).invert(), _a, stands);
    }
    const run = ease('_run', stands ? st.run ?? 0 : this._run, .09), go = st.go, d = st.duty, [fl, fr] = st.feet, phase = st.phase; const sin = Math.sin(yaw), cos = Math.cos(yaw), vx = st.velocity.x * cos - st.velocity.z * sin, vz = st.velocity.x * sin + st.velocity.z * cos, froude = st.speed / Math.sqrt(9.81 * L), fast = clamp(froude, 0, 2.2); // vx: to his left
    if (dt > 0) { _a.subVectors(st.velocity, this._last).divideScalar(dt); if (first || _a.length() > 60) _a.set(0, 0, 0); this._accel.lerp(_a, near(dt, .16)); this._last.copy(st.velocity); } const ax = clamp((this._accel.x * cos - this._accel.z * sin) / 9.81, -.5, .5), az = clamp((this._accel.x * sin + this._accel.z * cos) / 9.81, -.5, .5);
    // Arms go against the legs, by where the feet are: so they fit every start, stop and turn.
    const fore = f => ((f.foot.x - root.x) * sin + (f.foot.z - root.z) * cos) / L, was = this._swingWas ?? 0, to = stands ? clamp((fore(fl) - fore(fr)) / 2, -.75, .75) : was * Math.exp(-dt / .25), swing = this._swingWas = first ? to : was + clamp(to - was, -8 * dt, 8 * dt), wave = t => Math.cos(2 * PI * t), breath = this.time * 2 * PI * (.24 + .25 * Math.min(1, fast)), still = (1 - go) * S.lively, shift = Math.sin(this.time * .55) * .6 + Math.sin(this.time * .23 + 1) * .4;
    const lean = S.lean * (.035 * Math.min(1, fast * 2) * go + run * (.07 + .07 * fast)) * (vz < 0 ? -.5 : 1); g.hips.bend = lean * .55 + clamp(az * .55, -.18, .28) * S.lean; g.chest.bend = lean * .35 + crouch * .3; g.spine.bend = lean * .25 + crouch * .22; g.hips.bend += crouch * .24; g.hips.lean = clamp(ax * .5, -.3, .3) * S.lean; const roll = go * (1 - .3 * run) * wave(phase - d / 2) * .055; g.hips.lean += roll; g.spine.lean = -roll * .9 + still * shift * .022; g.hips.lean -= still * shift * .03;
    g.hips.turn = -swing * mix(.28, .4, run); g.spine.turn = swing * mix(.2, .3, run); g.chest.turn = swing * mix(.34, .5, run) * S.armSwing; g.neck.turn = -(g.hips.turn + g.spine.turn + g.chest.turn) * .45; g.head.turn = g.neck.turn * 1.1; g.neck.bend = -(g.hips.bend + g.spine.bend + g.chest.bend) * .42; g.head.bend = g.neck.bend * .95; g.head.lean = -(g.hips.lean + g.spine.lean) * .8; const air = Math.sin(breath); g.chest.bend -= .014 * S.lively * air; g.head.turn += clamp(st.spin * .06, -.3, .3) + still * Math.sin(this.time * .37) * .06;
    for (const [s, k] of [['left', 1], ['right', -1]]) {
      const arm = g[s + 'UpperArm'], low = g[s + 'LowerArm'], hand = g[s + 'Hand'], f = -k * swing * S.armSwing; arm.forward = f * mix(1.05, 1.5, run) + mix(.02, -.12, run) * go + crouch * .35 - g.hips.bend * .5; arm.raise = .1 + .07 * run + .03 * crouch + clamp(-k * ax, 0, .4) * .5; arm.twist = -.15 * run; low.bend = .2 + go * .12 + run * 1.2 + Math.max(0, f) * mix(.5, .7, run) + crouch * .7; g[s + 'Shoulder'].raise = .012 * S.lively * air + .03 * run; g[s + 'Shoulder'].forward = f * .12; hand.grip = mix(.22, .6, run); hand.bend = .06;
    }
    // In the air: legs drawn up on the way up, reaching for the ground on the way down.
    if (stands && Math.abs(swing) > .08) this._lead = Math.sign(swing); const fly = 1 - this.on, sail = 1 - ease('_arms', stands ? 1 : 0, stands ? .15 : .1);
    // (the arms come down later than the feet)
    if (fly > .001 || sail > .001) {
      const rise = clamp((stands ? this._upWas : up) / (.9 * Math.sqrt(9.81 * L)), -1.4, 1.2), lead = this._lead, down = clamp(-rise, 0, 1), flail = Math.sin(this.time * 9) * smooth((this._air - .7) * 2);
      const into = (o, k, to, by = sail) => { o[k] = mix(o[k], to, by * (1 - this._hang) * (1 - this._swim)); }; for (const [s, k] of [['left', 1], ['right', -1]]) { const ahead = k * lead > 0 ? 1 : 0; into(g[s + 'UpperLeg'], 'forward', mix(ahead ? .95 : .15, ahead ? .45 : .2, down) + flail * k * .25, fly); into(g[s + 'LowerLeg'], 'bend', mix(ahead ? 1.15 : .8, .4, down) - flail * k * .2, fly); into(g[s + 'Foot'], 'raise', mix(-.45, .05, down), fly); into(g[s + 'UpperLeg'], 'raise', .07, fly); into(g[s + 'UpperArm'], 'raise', mix(.45, .95, down) + flail * k * .3); into(g[s + 'UpperArm'], 'forward', mix(ahead ? -.4 : .8, .35, down)); into(g[s + 'LowerArm'], 'bend', mix(.9, .6, down)); } into(g.chest, 'bend', .1); into(g.hips, 'bend', mix(.05, .16, down));
      if (this._hang > .001) { const w = this._hang, to = (o, k, x) => { o[k] = mix(o[k], x, w); }; for (const s of SIDES) { to(g[s + 'UpperArm'], 'forward', 2.75); to(g[s + 'UpperArm'], 'raise', .15); to(g[s + 'LowerArm'], 'bend', .45); to(g[s + 'UpperLeg'], 'forward', v.climbing ? .8 : .12); to(g[s + 'LowerLeg'], 'bend', v.climbing ? 1.3 : .3); to(g[s + 'Foot'], 'raise', v.climbing ? .2 : -.4); to(g[s + 'Shoulder'], 'raise', .3); to(g[s + 'Hand'], 'grip', .8); } for (const p of TRUNK) for (const k of ['turn', 'bend', 'lean']) to(g[p], k, p === 'head' && k === 'bend' ? -.25 : 0); }
      if (this._swim > .001) { // on the water the crawl; under it and slowly arms and legs together
        const w = this._swim, to = (o, k, x) => { o[k] = mix(o[k], x, w); }, sp = Math.hypot(v.x ?? 0, v.z ?? 0, v.up ?? 0) || v.speed || 0, ahead = ease('_ahead', smooth(sp / (.6 * Math.sqrt(L))), .25), t = this._stroke = ((this._stroke ?? 0) + dt * mix(.7, .75 + .25 * sp / Math.sqrt(L), ahead)) % 1, breast = v.under ? 1 : 0, flat = ahead * 1.35; to(g.hips, 'bend', mix(.12, flat, ahead)); to(g.hips, 'turn', 0); to(g.hips, 'lean', (1 - breast) * ahead * Math.sin(2 * PI * t) * .35); to(g.spine, 'bend', -.1 * ahead); to(g.chest, 'bend', -.15 * ahead); to(g.neck, 'bend', -.38 * ahead); to(g.head, 'bend', -.42 * ahead); for (const p of ['spine', 'chest', 'neck', 'head']) { to(g[p], 'turn', 0); to(g[p], 'lean', 0); }
        for (const [s, k] of [['left', 1], ['right', -1]]) { const c = (t + (k > 0 ? 0 : .5)) % 1, crawl = mix(3.05, -.35, smooth(c / .55)) * (c < .55 ? 1 : 0) + (c >= .55 ? mix(-.35, 3.05, smooth((c - .55) / .45)) : 0), pull = smooth(t < .4 ? t / .4 : (1 - t) / .6), kick = Math.sin(2 * PI * (t * 3 + (k > 0 ? 0 : .5))), tread = Math.sin(2 * PI * t * 1.5 + (k > 0 ? 0 : PI));
          to(g[s + 'UpperArm'], 'forward', mix(.75, mix(crawl, mix(2.9, 1.3, pull), breast), ahead)); to(g[s + 'UpperArm'], 'raise', mix(.55 + .3 * Math.sin(2 * PI * t), mix(c >= .55 ? .75 * Math.sin((c - .55) / .45 * PI) : .1, .15 + pull * .9, breast), ahead)); to(g[s + 'LowerArm'], 'bend', mix(.7, mix(c >= .55 ? 1.3 * Math.sin((c - .55) / .45 * PI) : .35, .2 + pull * .9, breast), ahead)); to(g[s + 'UpperLeg'], 'forward', mix(.45 + tread * .35, mix(kick * .26, .1 + pull * .7, breast), ahead)); to(g[s + 'UpperLeg'], 'raise', mix(.15, breast * pull * .5, ahead)); to(g[s + 'LowerLeg'], 'bend', mix(.8 - tread * .4, mix(.15 + Math.max(0, -kick) * .3, .1 + pull * 1.3, breast), ahead)); to(g[s + 'Foot'], 'raise', -.7); to(g[s + 'Hand'], 'grip', .05); } }
    }
    // The hips: over the feet as high as the legs are long, up and down with the steps, softly over stairs.
    const lower = y => (y - root.y), low = stands ? Math.min(...st.feet.map(f => lower(f.air ? f.from.y + (f.goal.y - f.from.y) * smooth(f.s) : f.at.y))) : 0, mean = stands ? st.feet.reduce((q, f) => q + lower(f.air ? f.goal.y : f.at.y), 0) / 2 : 0, want = root.y + (stands ? clamp(mix(low, mean, .35 + .4 * run), -.45 * L, .3 * L) : 0), rise = st.carry.y;
    if (first || Math.abs(want - this._high) > 1.3 * L || this.on < .3) { this._high = first || this.on < .02 ? want : mix(this._high + (root.y - this._yWas), want, near(dt, .05)); this._climb = 0; } else { const part = near(dt, .075), next = this._high + rise + this._climb * dt, miss = want - next; this._high = next + miss * part * (2 - part); if (dt > 0) this._climb += miss * part * part / dt; } this._yWas = root.y;
    const k = this.on, bob = go * S.bounce * mix(.012 * wave(2 * (phase - d / 2)), -.04 * (.7 + .3 * fast) * wave(2 * (phase - d / 2)), run), hips = this._hipsAt.copy(h.middle); hips.y += (this._high - root.y) / size * k; hips.y += h.leg * (-.012 - .012 * go - .035 * run - .4 * crouch - 1.15 * this._shock.down + bob) * k; hips.x += h.leg * (go * (1 - run * .7) * .028 * wave(phase - d / 2) + still * shift * .03) * k; hips.z -= h.leg * (crouch * .1 + run * .03) * k; hips.z += h.leg * .06 * clamp(az, -.4, .4) * k;
    for (const s of SIDES) this._pitch[s] = 0;
    st.feet.forEach((f, i) => { // the heel leaves the ground before the foot does, and comes down first
      const s = SIDES[i], amp = Math.min(1, froude * 2.2) * go * (vz < -.1 * L ? .35 : 1), off = mix(.72, .95, run) * amp, land = -mix(.3, .06, run) * amp; let p; if (f.air) { p = f.s < .55 ? mix(f.pitch ?? 0, run * .35 * amp, smooth(f.s / .55)) : mix(run * .35 * amp, land, smooth((f.s - .55) / .45)); f.landed = land; } else { p = st.runs ? off * Math.pow(smooth((f.u - .5) / .5), 1.3) : 0; if (f.u < .16 && f.landed) p += f.landed * (1 - smooth(f.u / .16)); else f.landed = 0; f.pitch = p; } this._pitch[s] = p;
    });
  }

  /** The numbers and the clip become turns; then acts and poses; then the legs go where the feet are. */
  _poses(dt) {
    const g = this._gait, own = this._pose, see = this._see, k = this._shock, on = see.on, walk = this.walk, add = this._add ??= Object.fromEntries(NAMES.map(n => [n, zero(n)])); for (const n of NAMES) Object.assign(add[n], own[n]);
    for (const a of this._acts) { a.time += dt * a.speed; if (a.out) { a.out.t += dt; if (a.out.t >= a.out.time) a.done = true; } else if (a.time >= a.length) { if (a.loop) a.time %= a.length || 1; else { a.done = true; a.ended = true; } } } if (this._acts.some(a => a.done)) { const over = this._acts.filter(a => a.ended && a.end); this._acts = this._acts.filter(a => !a.done); for (const a of over) a.end(); }
    const s = {turn: k.turn, bend: k.bend, lean: k.lean}; for (const [n, p] of [['hips', .15], ['spine', .3], ['chest', .45], ['head', -.35]]) { add[n].turn += s.turn * p; add[n].bend += s.bend * p; add[n].lean += s.lean * p; }
    if (on > .001) { // what the body does already is taken off, so that the eyes stay on the thing
      let turn = see.turn, bend = see.bend; for (const n of TRUNK) if (walk) { turn -= g[n].turn; bend -= g[n].bend * .8; } const far = Math.abs(see.turn); const most = .3 + .2 * smooth((far - .6) / .6); add.chest.turn += turn * most * .6 * on; add.spine.turn += turn * most * .4 * on; add.chest.bend += bend * .12 * on; add.neck.turn += turn * (1 - most) * .4 * on; add.head.turn += turn * (1 - most) * .6 * on; add.neck.bend += bend * .35 * on; add.head.bend += bend * .5 * on;
    }
    const base = (r, q) => { const p = r.part, n = p.part; if (p.finger === 3) return walk ? q.identity() : q.copy(p.base); if (p.finger) { const grip = walk ? g[n].grip + own[n].grip : own[n].grip; q.setFromAxisAngle(p.finger === 2 ? Y : Z, (p.side === 'right' ? 1 : -1) * (p.finger === 2 ? .45 : 1.35) * clamp(grip, -.2, 1.15)); if (!walk) q.premultiply(p.base); return q; }
      if (!walk) { const v = add[n], t = p.share !== 1 ? this._shared(v, p.share) : v; q.copy(p.base); if (own[n].keep < 1) { q.slerp(turnFor(n, p.side, this._shared(zero(n), 1), _s), 1 - clamp(own[n].keep, 0, 1)); } addTo(n, p.side, t, q); return q; }
      const keep = clamp(own[n].keep, 0, 1), sum = this._sum[n] ??= zero(n); for (const key in sum) sum[key] = (g[n][key] * keep + add[n][key]) * p.share; return turnFor(n, p.side, sum, q); };
    let down = own.hips.down, actDown = 0; for (const a of this._acts) { const l = a.lines.find(l => l.name === 'hips'); if (l) actDown += this._valueOf(a, l, 'down'); } const deep = clamp(down + actDown, 0, 1); if (walk && deep) { g.hips.bend += deep * .55; g.chest.bend += deep * .25; g.head.bend -= deep * .5; for (const s of SIDES) g[s + 'UpperArm'].forward += deep * .7; } // over his feet, or he would fall back
    for (const r of this.order) { const p = r.part, q = _q; base(r, q); for (const a of this._acts) this._actOn(a, r, q); p.by.copy(r.above ? _r.copy(r.above.part.by).multiply(q) : q); }
    const hips = this._hipsAt; if (!walk) { const bone = this.human.bones.hips; hips.copy(bone.position); let n = bone.parent; for (; n && n !== this.object; n = n.parent) hips.multiply(n.scale).applyQuaternion(n.quaternion).add(n.position); hips.applyQuaternion(this.human._back); } if (walk) hips.z -= this.human.leg * deep * .34; hips.y -= this.human.leg * (down + actDown + (walk ? 0 : .5 * k.down)); this._eyes = (this._eyes ?? new Vector3()).copy(this._headOff).applyQuaternion(this.parts.hips[0].part.by).add(hips);
    if (walk || down || actDown || k.down > .002) this._legs(walk); if (walk && !this.steps.fresh && this.on < .995) this._above();
  }
  _shared(v, share) { const o = this._share ??= {}; for (const k in v) o[k] = v[k] * share; return o; }
  /** Where a part of an act is: the poses before and after, and how far between. */
  _span(a, line) { const l = line.line; let i = 0; while (i < l.length - 1 && l[i + 1].t <= a.time) i++; const from = l[i], to = l[Math.min(i + 1, l.length - 1)]; return {from: from.v, to: to.v, t: to.t > from.t ? smooth((a.time - from.t) / (to.t - from.t)) : 1}; }
  _fade(a) { return a.out ? 1 - smooth(a.out.t / Math.max(1e-6, a.out.time)) : 1; }
  _valueOf(a, line, key) { const {from, to, t} = this._span(a, line); return mix(from?.[key] ?? 0, to?.[key] ?? 0, t) * this._fade(a); }
  _actOn(a, r, q) {
    const p = r.part, line = a.lines.find(l => l.name === p.part); if (!line) return; const {from, to, t} = this._span(a, line); if (!from && !to) return; const w = (from ? 1 - t : 0) + (to ? t : 0), v = this._act ??= {}; for (const k of canOf(p.part)) v[k] = from && to ? mix(from[k], to[k], t) : (to ?? from)[k];
    if (p.finger === 3) return; if (p.finger) _s.setFromAxisAngle(p.finger === 2 ? Y : Z, (p.side === 'right' ? 1 : -1) * (p.finger === 2 ? .45 : 1.35) * clamp(v.grip, -.2, 1.15)); else { if (p.share !== 1) for (const k in v) v[k] *= p.share; turnFor(p.part, p.side, v, _s); } q.slerp(_s, w * this._fade(a));
  }

  /** Two joints from the hip to where the foot stands. */
  _legs(walk) {
    const h = this.human, hips = this._hipsAt, H = this.parts.hips[0].part.by, st = this.steps, on = walk ? this.on : 1, back = _m.copy(this.object.matrixWorld).invert(), frame = this._turn; let drop = 0; const legs = this._pair ??= legPair();
    for (const [i, l] of legs.entries()) {
      const g = this.lengths[l.s]; if (!walk) { l.goal.copy(this._oldAnkle(l.s)); continue; }
      const f = st.feet[i], out = this.parts[l.s + 'Foot']?.[0]; _s.setFromUnitVectors(Y, f.n).multiply(_q.setFromAxisAngle(Y, f.yaw)); l.foot.copy(frame).invert().multiply(_s); // the foot on its ground, in the common frame
      const toe = this._toBody(_a.copy(f.foot)), full = (g.upper + g.lower) * .9985, hip = l.hip.copy(g.hip).applyQuaternion(H).add(hips), ankle = (p, v) => (p >= 0 ? v.set(0, this.sole, -this.ball).applyAxisAngle(X, p).setZ(v.z + this.ball) : v.set(0, this.sole, this.heel).applyAxisAngle(X, p).setZ(v.z - this.heel)).applyQuaternion(l.foot).add(toe);
      let p = this._pitch[l.s]; ankle(p, l.goal); if (!f.air && l.goal.distanceTo(hip) > full && _c.copy(hip).sub(l.goal).dot(_d.copy(Z).applyQuaternion(l.foot)) > 0) { let lo = p, hi = Math.max(p, 1.15); ankle(hi, _b); if (_b.distanceTo(hip) < full) for (let n = 0; n < 9; n++) { const m = (lo + hi) / 2; if (ankle(m, _b).distanceTo(hip) > full) lo = m; else hi = m; } p = hi; ankle(p, l.goal); } l.pitch = p; if (!f.air) f.pitch = p;
      if (!f.air) { const x = l.goal.x - hip.x, z = l.goal.z - hip.z, flat = Math.hypot(x, z), most = Math.sqrt(Math.max(0, full * full - Math.min(flat, full) ** 2)); drop = Math.max(drop, hip.y - l.goal.y - most); }
    }
    if (walk) { drop = clamp(drop, 0, .3 * h.leg); this._low = drop > this._low ? mix(this._low, drop, .5) : mix(this._low, drop, .12); hips.y -= this._low * on; }
    for (const [i, l] of legs.entries()) {
      const g = this.lengths[l.s], U = this.parts[l.s + 'UpperLeg'][0].part, W = this.parts[l.s + 'LowerLeg'][0].part, F = this.parts[l.s + 'Foot']?.[0].part, hip = _a.copy(g.hip).applyQuaternion(H).add(hips), d = _b.copy(l.goal).sub(hip), far = clamp(d.length(), Math.abs(g.upper - g.lower) + .02 * g.upper, (g.upper + g.lower) * .9996); d.normalize();
      const front = walk ? _c.copy(Z).applyQuaternion(l.foot).multiplyScalar(.55).add(_d.copy(Z).applyQuaternion(H).multiplyScalar(.45)) : _c.copy(Z).applyQuaternion(U.by), pole = front.addScaledVector(d, -front.dot(d)).normalize(), x = clamp((g.upper * g.upper + far * far - g.lower * g.lower) / (2 * g.upper * far), -1, 1), thigh = _d.copy(d).multiplyScalar(x).addScaledVector(pole, Math.sqrt(1 - x * x)), shin = _e.copy(d).multiplyScalar(far).addScaledVector(thigh, -g.upper).normalize();
      const side = _hold.crossVectors(pole, d).normalize(); const basis = (down, q) => { const up = _up.copy(down).negate(), z = _fr.crossVectors(side, up); return q.setFromRotationMatrix(_m.makeBasis(side, up, z)); };
      const u = basis(thigh, _q1), w = basis(shin, _q2), foot = walk ? _q3.copy(l.foot).multiply(_r.setFromAxisAngle(X, l.pitch)) : _q3.copy(F?.by ?? u);
      const own = this._pose, extra = n => { const v = own[l.s + n]; return v.keep < 1 || Object.keys(v).some(k => k !== 'keep' && v[k]); }, acts = n => this._acts.some(a => a.used.has(l.s + n)), free = on < 1 || (walk && (extra('UpperLeg') || extra('LowerLeg') || extra('Foot') || acts('UpperLeg') || acts('LowerLeg') || acts('Foot')));
      if (!free) { U.by.copy(u); W.by.copy(w); if (F) F.by.copy(foot); }
      else { // a leg that has something else to do as well: from the ground's way to the pose's, as far as each counts
        const inv = _q4.copy(H).invert(), lu = _q5.copy(inv).multiply(u), lw = _q6.copy(u).invert().multiply(w), lf = _q7.copy(w).invert().multiply(foot); for (const [n, part, ground, above] of [['UpperLeg', U, lu, H], ['LowerLeg', W, lw, U.by], ['Foot', F, lf, W.by]]) { if (!part) continue; const r = this.parts[l.s + n][0], v = own[l.s + n], q = _q8.copy(ground); if (on < 1) { const s = this._sum[l.s + n] ??= zero(l.s + n); for (const key in s) s[key] = this._gait[l.s + n][key]; q.slerp(turnFor(l.s + n, l.s, s, _s), 1 - on); } if (v.keep < 1) q.slerp(turnFor(l.s + n, l.s, zero(l.s + n), _s), 1 - clamp(v.keep, 0, 1)); addTo(l.s + n, l.s, v, q); for (const a of this._acts) this._actOn(a, r, q); part.by.copy(above).multiply(q); }
      }
      const toes = F && this.order.find(r => r.part.finger === 3 && r.part.side === l.s); if (toes) toes.part.by.copy(F.by).multiply(walk ? _r.setFromAxisAngle(X, -Math.max(0, l.pitch) * on) : toes.part.base);
      this._lift ??= {}; if (h.sides[l.s].loose) (this._lift[l.s] ??= new Vector3()).copy(_f1.copy(g.hip).applyQuaternion(H).add(hips)).add(_f2.set(0, -g.upper, 0).applyQuaternion(U.by)).add(_f2.set(0, -g.lower, 0).applyQuaternion(W.by));
    }
  }
  /** Coming down: legs still on their way to the ground's pose must not go through it. The hips stay up by as much. */
  _above() {
    const h = this.human, H = this.parts.hips[0].part.by; let deep = 0; this.steps.feet.forEach((f, i) => { const s = SIDES[i], g = this.lengths[s], F = this.parts[s + 'Foot']?.[0].part.by ?? this.parts[s + 'LowerLeg'][0].part.by, floor = this._toBody(_a.copy(f.at)).y, y = _b.copy(g.hip).applyQuaternion(H).add(this._hipsAt).add(_c.set(0, -g.upper, 0).applyQuaternion(this.parts[s + 'UpperLeg'][0].part.by)).add(_c.set(0, -g.lower, 0).applyQuaternion(this.parts[s + 'LowerLeg'][0].part.by)).y; for (const z of [-this.heel, this.ball]) deep = Math.max(deep, floor - y - _c.set(0, -this.sole, z).applyQuaternion(F).y); });
    this._hipsAt.y += deep; if (deep) for (const s of SIDES) this._lift?.[s] && (this._lift[s].y += deep);
  }
  _oldAnkle(s) { const h = this.human, g = this.lengths[s], b = h.bones.hips, U = this.parts[s + 'UpperLeg'][0].part, W = this.parts[s + 'LowerLeg'][0].part, base = this.parts.hips[0].part.base, u = _q1.copy(base).multiply(U.base), w = _q2.copy(u).multiply(W.base); const p = _f1.copy(b.position); for (let n = b.parent; n && n !== this.object; n = n.parent) p.multiply(n.scale).applyQuaternion(n.quaternion).add(n.position); return p.applyQuaternion(h._back).add(_f2.copy(g.hip).applyQuaternion(base)).add(_f2.set(0, -g.upper, 0).applyQuaternion(u)).add(_f2.set(0, -g.lower, 0).applyQuaternion(w)); }

  /** Turns in the common frame become turns of the bones. */
  _write() {
    const h = this.human, model = this.object; for (const r of this.rig) {
      const up = this.rig[r.up], n = r.node; if (up) { r.q.copy(up.q); r.p.copy(up.p); r.s.copy(up.s); } else { r.q.identity(); r.p.set(0, 0, 0); r.s.set(1, 1, 1); const chain = []; for (let m = n.parent; m && m !== model; m = m.parent) chain.unshift(m); for (const m of chain) { r.p.add(_a.copy(m.position).multiply(r.s).applyQuaternion(r.q)); r.q.multiply(m.quaternion); r.s.multiply(m.scale); } }
      if (r.part) { _q.copy(h.frame).multiply(r.part.by).multiply(r.canon); const place = r.node === h.bones.hips ? this._hipsAt : r.part.part.endsWith('Foot') && h.sides[r.part.side].loose ? this._lift?.[r.part.side] : null; if (place) { n.position.copy(_a.copy(place).applyQuaternion(h.frame).sub(r.p).applyQuaternion(_r.copy(r.q).invert()).divide(r.s)); } n.quaternion.copy(_r.copy(r.q).invert().multiply(_q)).normalize(); }
      r.p.add(_a.copy(n.position).multiply(r.s).applyQuaternion(r.q)); r.q.multiply(n.quaternion); r.s.multiply(n.scale);
    }
  }
}
const _q1 = new Quaternion(), _q2 = new Quaternion(), _q3 = new Quaternion(), _q4 = new Quaternion(), _q5 = new Quaternion(), _q6 = new Quaternion(), _q7 = new Quaternion(), _q8 = new Quaternion(), _hold = new Vector3(), _up = new Vector3(), _fr = new Vector3(), _f1 = new Vector3(), _f2 = new Vector3();
Body.prototype[Symbol.for('engine.part')] = true;
