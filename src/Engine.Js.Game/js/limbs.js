// Hands and feet where things are (inverse kinematics), over whatever clip plays: feet on steps and slopes, hands and feet on the
// rungs of a ladder and on rock, hands on the edge he hangs on and on the box he pushes, a hand on anything the game says. Plain three.js.
//   import {Limbs} from '../js/engine/limbs.js';
//   const limbs = new Limbs(hero);                          // hero: a Character. Without one: new Limbs(gltf.scene, {level})
//   each frame, after hero.update and anim.update:          limbs.update(seconds);
//   limbs.hold('leftHand', lamp);   limbs.letGo('leftHand');
// Which bones are arms and legs is found from the skeleton, as in animator.js.
import {Box3, MathUtils, Matrix4, Quaternion, Vector3} from 'three';
import {Figure} from './animator.js';
import {Character, Ground} from './character.js';

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const known = (given, defaults, what) => { if (given === null || typeof given !== 'object' || Array.isArray(given)) fail('LIMBS_SETTING', `${what} needs an object with settings, not ${given}`); for (const k in given) if (!(k in defaults)) fail('LIMBS_SETTING', `${what} has no '${k}'. It has: ${Object.keys(defaults).join(', ')}`); return {...defaults, ...given}; };
const {clamp, smoothstep} = MathUtils, near = (dt, time) => 1 - Math.exp(-dt / time), UP = new Vector3(0, 1, 0), NAMES = ['leftHand', 'rightHand', 'leftFoot', 'rightFoot'];
const _a = new Vector3(), _b = new Vector3(), _c = new Vector3(), _d = new Vector3(), _k = new Vector3(), _n = new Vector3(), _s = new Vector3(), _e = new Vector3(), _t = new Vector3(), _u = new Vector3(), _v = new Vector3(), _w = new Vector3(), _from = new Vector3(), _to = new Vector3(), _q = new Quaternion(), _r = new Quaternion(), _qa = new Quaternion(), _qb = new Quaternion(), _qc = new Quaternion();
/** From a value towards another within about `time`, beginning and ending softly; o keeps the speed. */
const soft = (value, to, o, key, time, dt) => { const k = 3.4 / time, d = value - to, v = o[key] + k * d, e = Math.exp(-k * dt); o[key] = (o[key] - k * v * dt) * e; return to + (d + v * dt) * e; };
const placeOf = (o, out) => out.setFromMatrixPosition(o.matrixWorld);

/** Three joints one under the other. */
class Limb {
  constructor(name, chain, at) {
    this.name = name; this.hand = name.endsWith('Hand'); [this.a, this.b, this.c] = chain; this.tip = this.c.children.filter(o => at.has(o)).sort((p, q) => at.get(q).distanceTo(at.get(this.c)) - at.get(p).distanceTo(at.get(this.c)))[0] ?? null; this.side = Math.sign(at.get(this.a).x) || 1; this.rest = at.get(this.c).y; this.long = at.get(this.a).distanceTo(at.get(this.b)) + at.get(this.b).distanceTo(at.get(this.c));
    this.pose = new Vector3(); this.turn = new Quaternion(); this.root = new Vector3(); this.goal = new Vector3(); this.weight = 0; this.want = 0; this.pole = new Vector3(); this.poled = 0; this.flat = null; this.key = this.last = null; this.local = new Vector3(); this.from = new Vector3(); this.blend = this.blending = this.weighing = 0; this.blendTime = .12; this.easy = false; // where the clip has it; where it goes, and how much of that
    this.stand = new Quaternion(); this.grip = null; this.step = null; this.user = null; this.was = false; this.x = this.z = this.y = this.sx = this.sz = this.late = this.offset = this.tx = this.tz = this.shift = this.wish = this.back = 0; this.room = Infinity;
  }
}
/** Of a line of bones the two long ones: upper arm and forearm, thigh and shin. */
function longest(line, at) {
  let best = null; for (let i = 0; i + 2 < line.length; i++) { if (![0, 1, 2].every(k => at.has(line[i + k]))) continue; const p = at.get(line[i]).distanceTo(at.get(line[i + 1])), q = at.get(line[i + 1]).distanceTo(at.get(line[i + 2])); if (Math.min(p, q) > .35 * Math.max(p, q) && (!best || p + q > best.sum * 1.02)) best = {sum: p + q, chain: line.slice(i, i + 3)}; } return best?.chain ?? null;
}

const OPTIONS = {level: null, feet: true, hands: true, bones: null};
export class Limbs {
  /**
   * who: a Character, or a model that something else moves, then with level: the group or scene it walks in. feet, hands: false leaves them to the clips (hold() still works).
   * bones: {leftHand: 'Hand_L', ...}: the wrist or ankle (or [upper, middle, end]), where it cannot be found from the skeleton.
   */
  constructor(who, options = {}) {
    const o = known(options, OPTIONS, 'Limbs'); this.character = who instanceof Character ? who : null; const model = this.object = this.character?.object ?? who; if (!model?.isObject3D) fail('LIMBS_MODEL', 'the first argument is a Character or a model: new Limbs(hero)');
    this.feet = !!o.feet; this.hands = !!o.hands; this.world = this.character?.world ?? null; if (!this.world) { const level = [o.level].flat(); if (o.level !== null && !level.every(l => l?.isObject3D)) fail('LIMBS_LEVEL', 'level is a group, a mesh, the scene, or a list of them'); if (o.level !== null) { this.world = new Ground(level, null); this.world.ignored.add(model); } }
    model.updateWorldMatrix(true, false); model.updateMatrixWorld(true); const figure = this._figure = new Figure(model), {at} = figure; if (!figure.bones.length) fail('LIMBS_MODEL', 'the model has no bones'); this.list = []; this.hips = null; let trunk = null; try { trunk = figure._trunk('hips'); } catch { /* told below, if it is needed */ }
    const add = (name, line) => { const chain = line && longest(line, at); if (chain && !this.list.some(l => l.c === chain[2])) this.list.push(new Limb(name, chain, at)); };
    for (const [name, given] of Object.entries(o.bones ?? {})) { if (!NAMES.includes(name)) fail('LIMBS_NAME', `bones has no '${name}'. There are: ${NAMES.join(', ')}`); const list = [given].flat().map(b => (b?.isObject3D ? b : model.getObjectByName(String(b))) ?? fail('LIMBS_MODEL', `there is no bone '${b}'. Bones: ${figure.bones.slice(0, 60).map(b => b.name).join(', ')}`)), chain = list.length === 3 ? list : [list[0].parent?.parent, list[0].parent, list[0]]; if (!chain.every(b => at.has(b)) || chain[1].parent !== chain[0] || chain[2].parent !== chain[1]) fail('LIMBS_MODEL', `'${name}' needs three bones that hang on each other: [upper, middle, end]`); this.list.push(new Limb(name, chain, at)); }
    const free = name => !this.list.some(l => l.name === name);
    if (trunk) {
      this.hips = trunk.spine[0].parent; for (const [name, part] of [['leftHand', 'leftArm'], ['rightHand', 'rightArm']]) if (free(name)) { let arm = null; try { [arm] = figure.part(part).in; } catch { continue; } let end = arm; arm.traverse(b => { if (at.has(b) && !b.children.some(c => at.has(c)) && at.get(b).distanceTo(at.get(arm)) > at.get(end).distanceTo(at.get(arm))) end = b; }); const line = figure._path(end); add(name, line.slice(line.indexOf(arm))); }
    }
    if (figure.feet.length) for (const name of ['leftFoot', 'rightFoot']) if (free(name)) { const left = name === 'leftFoot', best = figure.feet.filter(f => (at.get(f).x > 0) === left).map(f => figure._path(f)).map(line => trunk ? line.slice(line.indexOf(this.hips) + 1) : line).filter(line => longest(line, at)); if (best.length === 1 || (best.length && trunk)) add(name, best[0]); }
    if (!this.list.length) fail('LIMBS_MODEL', `no arms and legs are to be found in this skeleton: give the wrists and ankles, bones: {leftHand: '...', leftFoot: '...'}. Bones: ${figure.bones.slice(0, 60).map(b => b.name).join(', ')}`);
    if (!this.hips) { const leg = this.list.find(l => !l.hand); this.hips = leg?.a.parent?.isBone ? leg.a.parent : null; }
    this.own = [...new Set([this.hips, ...this.list.flatMap(l => [l.a, l.b, l.c])].filter(Boolean))].map(bone => ({bone, turn: bone.quaternion.clone(), place: bone.position.clone(), madeTurn: null, madePlace: null}));
    for (const l of this.list) l.stand.copy(model.getWorldQuaternion(_q).invert()).multiply(l.c.getWorldQuaternion(_r)); // as it stands
    this.move = new Vector3(); this.need = 0; this.high = 0; this.climb = 0; this.drop = 0; this.on = 0; this.toWall = 0; this.lift = 0; this.wall = new Vector3(); this.kind = null; this.since = 0; this.fresh = true;
  }
  limb(name) { return this.list.find(l => l.name === name) ?? fail('LIMBS_NAME', NAMES.includes(name) ? `'${name}' was not found in this skeleton: give it as bones: {${name}: 'name of the bone'}. Bones: ${this._figure.bones.slice(0, 60).map(b => b.name).join(', ')}` : `there is no '${name}'. There are: ${NAMES.join(', ')}`); }

  /** The hand (or foot) goes to a thing and stays there: an Object3D (it may move), a Vector3 of the world, or () => Vector3. turn: true: it also takes the thing's rotation. */
  hold(name, target, options = {}) {
    const o = known(options, {fade: .15, turn: false}, 'hold()'), l = this.limb(name); if (!(target?.isObject3D || target?.isVector3 || typeof target === 'function')) fail('LIMBS_TARGET', 'hold() needs an Object3D, a Vector3 or a function that gives one'); if (!Number.isFinite(o.fade) || o.fade < 0) fail('LIMBS_SETTING', `fade is a number from 0, not ${o.fade}`); if (o.turn && !target.isObject3D) fail('LIMBS_SETTING', 'turn: true needs an Object3D'); l.user = {target, fade: o.fade, turn: o.turn}; return this;
  }
  letGo(name) { for (const l of name === undefined ? this.list : [this.limb(name)]) if (l.user) { l.fade = l.user.fade; l.user = null; } return this; }

  /** After the clips: the pose they made is taken, and the bones are put where they belong. grounded: only without a Character. */
  update(seconds, {grounded = true} = {}) {
    if (!Number.isFinite(seconds) || seconds < 0) fail('LIMBS_SETTING', `update(seconds): seconds is a number from 0, not ${seconds}`); const dt = Math.min(seconds, .1), hero = this.character, model = this.object;
    // A mixer writes a bone only when its clip's value changes: what still is as it was left here gets the clip's value back.
    for (const w of this.own) { const {bone} = w; if (w.madeTurn && bone.quaternion.equals(w.madeTurn)) bone.quaternion.copy(w.turn); else w.turn.copy(bone.quaternion); if (w.madePlace && bone.position.equals(w.madePlace)) bone.position.copy(w.place); else w.place.copy(bone.position); w.madeTurn = w.madePlace = null; }
    if (this.world) { if (!hero) { this._seenAt ??= -1; this._wide ??= new Box3(); this._some ??= []; this.world.look(this); } this.world.who = hero ?? this; }
    model.updateWorldMatrix(true, false); model.updateMatrixWorld(true); (this.inverse ??= new Matrix4()).copy(model.matrixWorld).invert(); const e = model.matrixWorld.elements, size = Math.hypot(e[4], e[5], e[6]); this.size = size; const face = this.face ??= new Vector3(); const heading = hero ? hero.heading : Math.atan2(e[8], e[10]); face.set(Math.sin(heading), 0, Math.cos(heading));
    this.base = hero ? hero.position.y : e[13]; this.tall = hero ? hero._tall : this._figure.height * size * 1.08; const below = hero ? hero.below : 0;
    for (const l of this.list) { placeOf(l.c, l.pose); placeOf(l.a, l.root); l.c.getWorldQuaternion(l.turn); l.sole = Math.max(0, l.rest * size + below); l.reach = l.long * size; l.want = 0; l.poleWant = 0; l.flat = null; l.lay = null; l.level = false; l.time = .1; l.last = l.key; l.key = null; l.easy = false; }
    const doing = hero?.doing ?? null; if (doing !== this.kind) { this.since = 0; if (!(this.kind === 'hang' && doing === 'mount') && !(this.kind === 'climb' && doing === 'mount')) for (const l of this.list) { l.grip = l.step = null; l.group = undefined; } this.kind = doing; } else this.since += dt;
    this.move.set(0, 0, 0); let toWall = 0, lift = 0; const stands = hero ? hero.grounded && !doing : grounded;
    if (doing === 'climb') toWall = this._ladder(dt); else if (doing === 'hang') { toWall = this._edge(dt); lift = this.liftWant; } else if (doing === 'mount') { toWall = this._over(); lift = this.liftWant; } else if (stands && hero && (hero.values.pushing || hero.holding)) { toWall = this._push(); lift = this.liftWant; } else for (const l of this.list) l.room = Infinity;
    for (const l of this.list) if (l.want > 0) l.key = doing ?? 'push'; this._floor(dt, stands && this.feet && !!this.world); const k = near(dt, .09); this.toWall += (toWall - this.toWall) * k; this.lift += (lift - this.lift) * k; this.move.addScaledVector(this.wall, -this.toWall); this.move.y += this.lift;
    for (const l of this.list) if (l.user) { const {target, turn, fade} = l.user, p = typeof target === 'function' ? target() : target; if (!p?.isVector3 && !p?.isObject3D) fail('LIMBS_TARGET', `the function for '${l.name}' gave ${p}`); if (p.isObject3D) { p.updateWorldMatrix(true, false); placeOf(p, l.goal); l.lay = turn ? p : null; } else l.goal.copy(p); l.want = 1; l.time = fade; l.key = l.user; l.poleWant = 0; l.flat = null; l.level = !l.hand && !turn; } else if (l.fade !== undefined) { l.time = l.fade; if (l.weight < .01) delete l.fade; }
    if (this.hips && this.move.lengthSq() > 1e-12) { const parent = this.hips.parent; _u.setFromMatrixPosition(this.hips.matrixWorld).add(this.move); parent.worldToLocal(_u); this.hips.position.copy(_u); this.hips.updateMatrixWorld(true); }
    for (const l of this.list) {
      // What it holds on to has changed: it goes there from where it was. With nothing left to hold it goes along with him, back to the clip.
      if (l.key && l.key !== l.last && l.weight > .01) { l.from.copy(l.local); l.blend = l.weight; l.blending = 0; l.blendTime = l.user?.fade ?? l.last?.fade ?? .16; } if (!l.key) { l.blend = 0; l.goal.copy(l.local).applyMatrix4(model.matrixWorld); }
      l.blend = l.blend > .002 && l.blendTime > 0 ? soft(l.blend, 0, l, 'blending', l.blendTime, dt) : 0; if (l.blend) l.goal.lerp(_v.copy(l.from).applyMatrix4(model.matrixWorld), l.blend); l.local.copy(l.goal).applyMatrix4(this.inverse);
      if (l.key === 'floor') { l.weighing = 0; l.weight = Math.max(this.on, l.blend); l.poled += (0 - l.poled) * near(dt, .06); if (l.easy && !l.blend) continue; this._reachFor(l); continue; }
      if (l.time > 0 && !this.fresh) l.weight = clamp(soft(l.weight, l.want, l, 'weighing', l.time, dt), 0, 1); else { l.weight = l.want; l.weighing = 0; } if (l.want === 1 && l.weight > .999) l.weight = 1; l.poled += (l.poleWant - l.poled) * near(dt, .06); if (l.weight > 1e-3) this._reachFor(l);
    }
    for (const w of this.own) { const {bone} = w; if (!bone.quaternion.equals(w.turn)) w.madeTurn = bone.quaternion.clone(); if (!bone.position.equals(w.place)) w.madePlace = bone.position.clone(); } this.fresh = false; return this;
  }

  /** Upper, middle and end so that the end is where it shall be. */
  _reachFor(l) {
    const a = placeOf(l.a, _a), b = placeOf(l.b, _b), c = placeOf(l.c, _c), w = l.weight, still = w * (1 - l.blend), k = _k.subVectors(b, a), n = _n.subVectors(c, b), thigh = k.length(), shin = n.length(); if (thigh < 1e-6 || shin < 1e-6) return;
    const goal = _t.lerpVectors(c, l.goal, w), way = _d.subVectors(goal, a), full = Math.max(1e-6, way.length()), far = clamp(full, Math.abs(thigh - shin) + .01 * thigh, (thigh + shin) * .9995); way.divideScalar(full);
    // The side to which the middle joint is off the line, in the clip, turned with that line; a straight limb bends as people do.
    const line = _u.subVectors(c, a), whole = line.length() || 1; line.divideScalar(whole); const off = _s.copy(k).addScaledVector(line, -k.dot(line)), some = Math.max(0, .08 * thigh - off.length()); if (some) { _v.copy(this.face).multiplyScalar(l.hand ? -.6 : 1); if (l.hand) _v.y -= .8; off.addScaledVector(_v.addScaledVector(line, -_v.dot(line)), some); }
    const part = off.dot(way) / Math.max(1e-3, 1 + line.dot(way)); off.addScaledVector(line, -part).addScaledVector(way, -part).normalize(); if (l.poled > 1e-3) { _v.copy(l.pole).addScaledVector(way, -l.pole.dot(way)).normalize(); off.multiplyScalar(1 - l.poled).addScaledVector(_v, l.poled); off.addScaledVector(way, -off.dot(way)).normalize(); }
    const along = (thigh * thigh - shin * shin + far * far) / (2 * far), out = Math.sqrt(Math.max(0, thigh * thigh - along * along)), knee = _e.copy(way).multiplyScalar(along).addScaledVector(off, out);
    l.a.getWorldQuaternion(_qa); l.b.getWorldQuaternion(_qb); l.c.getWorldQuaternion(_qc); _q.setFromUnitVectors(_v.copy(k).divideScalar(thigh), _w.copy(knee).normalize()); _qa.premultiply(_q); _qb.premultiply(_q); _qc.premultiply(_q);
    n.applyQuaternion(_q).divideScalar(shin); _w.copy(way).multiplyScalar(far).sub(knee).normalize(); _r.setFromUnitVectors(n, _w); _qb.premultiply(_r); _qc.premultiply(_r);
    if (l.flat) { _qc.slerp(l.turn, still); _q.setFromUnitVectors(UP, l.flat); _qc.premultiply(_r.identity().slerp(_q, still)); } // a foot: as the clip turns it, and level with the ground
    else if (l.level) _qc.slerp(this.object.getWorldQuaternion(_r).multiply(l.stand), still); // on a rung, as he stands
    else if (l.lay?.isObject3D) _qc.slerp(l.lay.getWorldQuaternion(_r), still); else if (l.lay) { if (l.tip) _v.copy(placeOf(l.tip, _v)).sub(c).applyQuaternion(_q.copy(_qc).multiply(l.c.getWorldQuaternion(_r).invert())); else _v.copy(_w); _q.setFromUnitVectors(_v.normalize(), l.lay); _qc.premultiply(_r.identity().slerp(_q, still * .8)); }
    l.a.parent.getWorldQuaternion(_r); l.a.quaternion.copy(_r.invert()).multiply(_qa); l.b.quaternion.copy(_r.copy(_qa).invert()).multiply(_qb); l.c.quaternion.copy(_r.copy(_qb).invert()).multiply(_qc); l.a.updateMatrixWorld(true);
  }

  // ---------------------------------------------------------------- standing and walking
  _under(x, z, top, low) { const g = this.world, slope = this.character?.walkable() ?? .64; _from.set(x, top, z); _to.set(x, low, z); const h = g.ray(_from, _to, null, true); return h && h.up >= slope ? h : null; }
  _floor(dt, stands) {
    const feet = this.list.filter(l => !l.hand), s = this.tall / 1.7, root = this.base, step = (this.character?.settings.stepHeight ?? .3 * s), top = root + step + .15, none = root - step - .3, toe = .16 * s, heel = .06 * s, settled = Math.exp(-dt / .045), f = this.face, part = near(dt, .08); this.on += ((stands ? 1 : 0) - this.on) * part; if (this.fresh) this.on = stands ? 1 : 0;
    if (!feet.length) return; let low = Infinity;
    for (const l of feet) {
      l.shift += ((stands ? l.wish : 0) - l.shift) * near(dt, .04); if (!stands) { l.was = false; continue; } const x = l.pose.x + f.x * l.shift, z = l.pose.z + f.z * l.shift, plane = (h, px, pz) => h.y - (h.n.x * (x - px) + h.n.z * (z - pz)) / h.n.y; let best = null, y = none, most = none;
      const ahead = l.was && dt > 0 ? .04 / dt : 0, tx = x + f.x * toe, tz = z + f.z * toe, places = [[x, z], [tx, tz], [tx + clamp((x - l.x) * ahead, -.4, .4), tz + clamp((z - l.z) * ahead, -.4, .4)]];
      places.forEach(([px, pz], i) => { if (i === 2 && Math.hypot(px - tx, pz - tz) < .02) return; const h = this._under(px, pz, top, none); if (!h) return; most = Math.max(most, h.y); const at = Math.min(most, plane(h, px, pz)); if (at > y) { y = at; best = h; } });
      if (best && best.up > .9999 && l.level === best.y && places.every(([px, pz]) => Math.hypot(px - x, pz - z) < 2) && !l.wish && y === l.level && l.same > 2) l.wish = 0; // on one level floor there is nothing to look for
      else {
        const fits = by => { let first = null; for (const at of [-heel, 0, toe]) { const px = x + f.x * (by - l.shift + at), pz = z + f.z * (by - l.shift + at), h = this._under(px, pz, top, none); if (!h) return false; const v = plane(h, px, pz); if (Math.abs(v - (first ??= v)) > .04) return false; } return true; };
        let whole = fits(0), cost = Infinity; const old = l.wish; l.wish = 0; if (!whole) for (let n = -4; n <= 4; n++) { const by = n * .03 * s, c = Math.abs(by) + Math.abs(by - old); if (n && c < cost && fits(by)) { cost = c; l.wish = by; whole = true; } }
        const px = x + f.x * (l.wish - l.shift), pz = z + f.z * (l.wish - l.shift); if (whole && Math.abs(l.wish - l.shift) < .035 && l.pose.y - root - l.sole < .03) { const h = this._under(px, pz, top, none); if (h) { best = h; y = plane(h, px, pz); } } l.same = whole && !l.wish ? (l.same ?? 0) + 1 : 0;
      }
      l.level = best?.y; if (!best) y = root; const sx = best ? -best.n.x / best.n.y : 0, sz = best ? -best.n.z / best.n.y : 0, dx = x - l.x, dz = z - l.z, rise = this.character?.ground?.y ?? 0;
      l.late = !l.was ? this.on * (l.offset + root - y) : dx * dx + dz * dz > 1 ? 0 : (l.late + l.y + rise * dt + l.sx * dx + l.sz * dz - y) * settled; if (this.fresh) l.late = 0; l.was = true; l.x = x; l.z = z; l.y = y; l.sx = sx; l.sz = sz; l.tx = sx + (l.tx - sx) * settled; l.tz = sz + (l.tz - sz) * settled; l.offset = clamp(y + l.late - root, -.6, .6);
      low = Math.min(low, l.offset + Math.max(0, l.pose.y - root - l.sole));
    }
    // The hips go down until the lower foot is on its ground, and stay low for a while; their height in the world goes on as it went.
    if (stands) {
      low = clamp(low, -.21 * this.tall, 0); this.need = low < this.need ? low : this.need + (low - this.need) * near(dt, .5); const wanted = root + this.need; if (this.fresh) { this.high = wanted; this.climb = 0; this.drop = this.need; }
      if (Math.abs(wanted - this.high) > .6 || this.on < .2) { this.high = root + this.drop; this.climb = 0; } else { const next = this.high + this.climb * dt, miss = wanted - next; this.high = next + miss * part * (2 - part); if (dt > 0) this.climb += miss * part * part / dt; this.drop = clamp(this.high - root, -.21 * this.tall, 0); }
    } else if (this.on < .01) { this.need = this.drop = 0; for (const l of feet) l.offset = 0; }
    this.move.y += this.drop * this.on;
    for (const l of feet) {
      if (this.kind || this.on < 1e-3) continue; const up = Math.max(0, l.pose.y - root - l.sole), down = clamp(1 - (up - .02) / .12, 0, 1), tx = l.tx * down, tz = l.tz * down, steep = Math.hypot(1, tx, tz); if (Math.abs(l.offset) + Math.abs(tx) + Math.abs(tz) + Math.abs(l.shift) + Math.abs(this.drop) + this.move.lengthSq() + l.back < 1e-5 && !(l.room < 1)) l.easy = true; // as the clip has it
      const over = Math.max(0, (l.pose.x - this.object.matrixWorld.elements[12]) * f.x + (l.pose.z - this.object.matrixWorld.elements[14]) * f.z + l.shift - l.room); l.back += (over - l.back) * near(dt, .03); l.goal.set(l.pose.x + f.x * (l.shift - l.back), l.pose.y - up * clamp(l.offset / .4, 0, .6) + l.offset + l.sole * (steep - 1), l.pose.z + f.z * (l.shift - l.back)); l.want = this.on; l.key = 'floor'; l.flat = (l.normal ??= new Vector3()).set(-tx, 1, -tz).normalize();
    }
  }

  // ---------------------------------------------------------------- things to hold
  _keep(l, p, thing) { l.grip = {thing, at: p.clone().applyMatrix4(thing.inverse)}; }
  _where(grip, out) { return out.copy(grip.at).applyMatrix4(grip.thing.matrix); }
  /** The first of a wall behind a place, looked for from the body on: up and down from there until there is some. */
  _find(want, n, deep, span, climb) {
    for (let i = 0; i <= Math.round(span / .04) * 2; i++) { const dy = (i % 2 ? 1 : -1) * Math.ceil(i / 2) * .04; _from.copy(want).setY(want.y + dy); _to.copy(_from).addScaledVector(n, -deep); const h = this.world.ray(_from, _to); if (h && (!climb || h.thing.climb === climb)) return {p: _from.clone().lerp(_to, h.t), thing: h.thing}; } return null;
  }
  /** Hands and feet that let go and take hold again further on, some while the others hold. */
  _gait(l, home, moves, stride, dt, others, find) {
    const speed = moves.length(), loose = speed > .05 || this.since < .1 ? stride / 2 : stride * .15, time = clamp(.5 * stride / Math.max(speed, .01), .1, speed > .05 ? .24 : .16); if (!l.grip) { const g = find(home); if (g) this._keep(l, g.p, g.thing); l.step = null; }
    if (l.grip && !l.step && this._where(l.grip, _v).sub(home).addScaledVector(this.wall, -_v.dot(this.wall)).length() > loose && !others.some(o => o.step)) { const to = home.clone(); if (speed > .05) to.addScaledVector(moves, stride * .5 / speed + time * .5); const g = find(to) ?? find(home); if (g && this._where(l.grip, _v).distanceTo(g.p) > .03) { l.step = {from: l.grip, time: 0, all: time}; this._keep(l, g.p, g.thing); } }
    if (!l.grip) return false; this._where(l.grip, l.goal); if (l.step) { const t = Math.min(1, (l.step.time += dt) / l.step.all), k = t * t * (3 - 2 * t); this._where(l.step.from, _v); l.goal.lerpVectors(_v, l.goal, k).addScaledVector(this.wall, .07 * (4 * t * (1 - t)) ** 2); if (t >= 1) l.step = null; }
    if (l.goal.distanceTo(home) > stride * 1.6 + .2) { l.grip = l.step = null; return false; } return true;
  }
  _speed(thing) { const hero = this.character, v = this._moves ??= new Vector3(); v.copy(hero.velocity); if (thing && hero.speedOf) { hero.speedOf(thing, hero.position, _u); v.sub(_u); } return v.addScaledVector(this.wall, -v.dot(this.wall)); }

  _ladder(dt) {
    const hero = this.character, m = hero._mode, s = this.tall / 1.7, n = this.wall.copy(m.n), p = hero.position, r = hero.settings.radius, deep = r + .3 * s, moves = this._speed(m.thing), hug = Math.max(0, r - .29 * s);
    for (const l of this.list) {
      if (l.hand ? !this.hands : !this.feet) continue; const right = _w.set(n.z, 0, -n.x), side = Math.sign(_v.subVectors(l.root, p).dot(right)) || 1, group = l.hand ? side : -side; l.group = group; const high = l.hand ? l.root.y - p.y + .24 * s : .4 * s, home = l.home ??= new Vector3(); home.copy(p).addScaledVector(right, side * (l.hand ? .19 : .12) * s); home.y += high;
      const find = want => this._find(want, n, deep, .3 * s, m.climb) ?? this._find(_e.copy(want).addScaledVector(right, -side * .1 * s).clone(), n, deep, .3 * s, m.climb);
      if (this._gait(l, home, moves, .42 * s, dt, this.list.filter(o => o !== l && o.group !== undefined && o.group !== group), find)) { l.want = 1; l.goal.addScaledVector(n, (l.hand ? .06 : .09) * s); l.goal.y += l.hand ? -.03 * s : l.sole + .02 * s; l.poleWant = 1; l.pole.copy(right).multiplyScalar(side * (l.hand ? .45 : .55)).addScaledVector(n, l.hand ? .3 : -.7); l.pole.y += l.hand ? -.9 : .3; if (l.hand) l.lay = (l.way ??= new Vector3()).copy(n).multiplyScalar(-.7).setY(.7).normalize(); else l.level = true; }
    }
    return hug;
  }
  _edge(dt) {
    const hero = this.character, m = hero._mode, s = this.tall / 1.7, n = this.wall.copy(m.n), p = hero.position, r = hero.settings.radius, moves = this._speed(m.thing), hug = Math.max(0, r - .24 * s), hands = this.list.filter(l => l.hand); this.liftWant = 0;
    for (const l of this.list) {
      if (l.hand ? !this.hands : !this.feet) continue; const right = _w.set(n.z, 0, -n.x), side = Math.sign(_v.subVectors(l.root, p).dot(right)) || 1, home = l.home ??= new Vector3();
      if (!l.hand) { const g = this._find(home.copy(p).addScaledVector(right, side * .1 * s).setY(l.pose.y + (side > 0 ? .1 : 0) * s), n, r + .25 * s, .04, null); if (g) { l.goal.copy(g.p).addScaledVector(n, .13 * s); l.want = .85; l.poleWant = .7; l.pole.copy(right).multiplyScalar(side).addScaledVector(n, .3).setY(.3); } continue; }
      home.copy(p).addScaledVector(right, side * .19 * s).setY(m.edge); if (!this._gait(l, home, moves, .3 * s, dt, hands.filter(o => o !== l), want => this._rim(want, n, r))) continue; l.want = 1; l.goal.addScaledVector(n, .06 * s).y -= .01 * s; l.lay = (l.way ??= new Vector3()).copy(n).multiplyScalar(-1).setY(.25).normalize(); l.poleWant = .8; l.pole.copy(right).multiplyScalar(side * .5).addScaledVector(n, .5).setY(-.8);
      this._raise(l, n, hug);
    }
    return hug;
  }
  /** So high the body has to be that the arm reaches. */
  _raise(l, n, hug) { const flat = Math.hypot(l.goal.x - l.root.x + n.x * hug, l.goal.z - l.root.z + n.z * hug), can = Math.sqrt(Math.max(0, (.97 * l.reach) ** 2 - flat * flat)); this.liftWant = clamp(Math.max(this.liftWant, l.goal.y - can - l.root.y), 0, .2 * this.tall); }
  /** The rim of what stands before somebody: a place on its top, right behind its face. */
  _rim(want, n, r) { _from.copy(want).addScaledVector(n, -(r + .07)).setY(want.y + .25); _to.copy(_from).setY(want.y - .3); const h = this.world.ray(_from, _to); return h && h.up > .5 ? {p: _from.clone().setY(h.y).addScaledVector(n, .05), thing: h.thing} : null; }
  _over() {
    const m = this.character._mode, s = this.tall / 1.7, k = m.time / m.seconds, n = this.wall.copy(m.n), up = m.to.y > m.from.y, hug = up && k < .5 ? Math.max(0, this.character.settings.radius - .24 * s) : 0; this.liftWant = 0; if (!this.hands) return hug;
    for (const l of this.list) {
      if (!l.hand) continue; if (!l.grip && up && k < .4) { const right = _w.set(n.z, 0, -n.x), side = Math.sign(_v.subVectors(l.root, this.character.position).dot(right)) || 1, g = this._rim(_e.copy(m.from).addScaledVector(right, side * .19 * s).setY(m.to.y).clone(), n, this.character.settings.radius); if (g) this._keep(l, g.p, g.thing); }
      if (!l.grip || k > .72) continue; this._where(l.grip, l.goal).addScaledVector(n, (.06 - .04 * smoothstep(k, 0, .2)) * s); l.goal.y += (-.01 + .04 * smoothstep(k, .2, .45)) * s; if (k < .5) this._raise(l, n, hug); l.lay = (l.way ??= new Vector3()).copy(n).multiplyScalar(-1).setY(.2).normalize(); const far = _v.copy(l.root).addScaledVector(n, -hug).setY(l.root.y + this.liftWant).distanceTo(l.goal) / l.reach; l.want = 1 - smoothstep(far, 1.05, 1.35); l.poleWant = .6; l.pole.copy(n).multiplyScalar(.8).setY(-.6 + 1.2 * smoothstep(k, .06, .24));
    }
    return hug;
  }
  _push() {
    const hero = this.character, f = this.face, s = this.tall / 1.7, right = _w.set(f.z, 0, -f.x); // of somebody who looks along f his left hand is on this side
    const back = hero.holding ? 0 : .09 * s; let low = 0; this.liftWant = 0; this.wall.copy(f).negate(); for (const l of this.list) {
      const side = Math.sign(_v.subVectors(l.root, hero.position).dot(right)) || 1; let hit = null; if (!l.hand) { _from.copy(hero.position).addScaledVector(right, side * .1 * s).setY(this.base + .12 * s); _to.copy(_from).addScaledVector(f, hero.settings.radius + .5 * s); const h = this.world.ray(_from, _to, null, true); l.room = h?.thing.body ? h.t * _from.distanceTo(_to) - .19 * s : Infinity; continue; } if (!this.hands) continue; _e.copy(hero.position).addScaledVector(right, side * .2 * s);
      for (let y = l.root.y - this.base - .12 * s; y > .4 * s; y -= .05 * s) { _from.copy(_e).setY(this.base + y); _to.copy(_from).addScaledVector(f, hero.settings.radius + .5 * s); const h = this.world.ray(_from, _to, null, true); if (h?.thing.body && h.n.dot(f) < -.5 && this.world.ray(_v.copy(_from).setY(_from.y + .08 * s), _u.copy(_to).setY(_from.y + .08 * s), null, true)) { hit = {p: _from.clone().lerp(_to, h.t), n: h.n}; break; } }
      if (!hit) continue; l.goal.copy(hit.p).addScaledVector(hit.n, .05 * s); const flat = Math.hypot(l.goal.x - l.root.x + f.x * back, l.goal.z - l.root.z + f.z * back), can = Math.sqrt(Math.max(0, (.96 * l.reach) ** 2 - flat * flat)); low = Math.min(low, l.goal.y + can - l.root.y); l.want = 1 - smoothstep(Math.hypot(flat, Math.max(0, l.root.y - .17 * s - l.goal.y)) / l.reach, 1.05, 1.4); l.time = .16; l.poleWant = .7; l.pole.copy(right).multiplyScalar(side * .6).addScaledVector(f, -.2).setY(-.8); l.lay = UP;
    }
    this.liftWant = Math.max(-.17 * s, low); return -back; // lower, for the arms to reach, and a little back, for the knees
  }
}
