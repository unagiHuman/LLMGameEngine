// Animals on four legs that move without clips: dogs, deer, horses, cats, elephants. They walk, trot and gallop by how fast the model moves,
// with the feet on whatever ground there is; back, neck, head and tail go with it. Plain three.js.
//   import {Animal} from '../js/engine/animal.js';
//   const deer = new Animal(gltf.scene, {level});           // the model, standing; level: what it walks on. Or a Character: new Animal(hero)
//   each frame, after the game has moved and turned the model:   deer.update(seconds);
//   deer.look(player);   deer.eat(true);   deer.rest('lie');
// With clips: new Animal(model, {level, walk: false}); then anim.update, deer.update: the clip's feet come to the ground.
// (Anything else with legs: Legs, in legs.js. People: Body, in body.js.)
import {Matrix4, PropertyBinding, Quaternion, Vector3} from 'three';
import {walkingPose, animalPose, neckAngle, contact, kneel} from './pose-solve.js';
import {Character} from './character.js';
import {did, independentTarget, undo} from './human.js';
import {Steps, legsOf, levelOf} from './legs.js';

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const near = (dt, time) => 1 - Math.exp(-dt / time), clamp = (v, a, b) => Math.min(b, Math.max(a, v)), smooth = t => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t), mix = (a, b, t) => a + (b - a) * t, PI = Math.PI, X = new Vector3(1, 0, 0), Y = new Vector3(0, 1, 0), Z = new Vector3(0, 0, 1);
const _a = new Vector3(), _b = new Vector3(), _c = new Vector3(), _d = new Vector3(), _e = new Vector3(), _q = new Quaternion(), _r = new Quaternion(), _s = new Quaternion(), _m = new Matrix4();
// When each foot comes down, as a part of the round: front left, front right, back left, back right. From one gait to the next every foot takes the short way.
const WALK = [.25, .75, 0, .5], TROT = [.5, 1, 0, .5], GALLOP = [.425, .635, 0, .19];
const SETTINGS = ['bounce', 'lively', 'stride', 'trot', 'gallop'], OPTIONS = {level: null, walk: true, feet: null, head: undefined, tail: undefined, bounce: 1, lively: 1, stride: undefined, trot: undefined, gallop: undefined};

function transition(speed, threshold, start, width) {
  if (threshold === Infinity) return 0;
  return threshold === 0 ? +(speed > 0) : smooth((speed - start * threshold) / (width * threshold));
}

/** The turn of a joint about an axis, spread over the joints of a chain so that its end comes as far from its root as wanted. Points of the chain in, angles for its joints out. */
function fold(leg, want, axis, extra, tuck) {
  const {points: p, bend, sign, along, flat, turn} = leg, n = p.length - 1; _a.set(0, 0, 0).addScaledVector(Z, 1).addScaledVector(axis, -axis.z).normalize(); const u = _b.copy(_a), v = _c.crossVectors(axis, u); let side = 0, was = 0;
  for (let i = 0; i < n; i++) { const s = _d.subVectors(p[i + 1], p[i]); side += s.dot(axis); const x = s.dot(u), y = s.dot(v), a = Math.atan2(y, x), l = Math.hypot(x, y); along[i] = a; flat[i] = l; if (i) { let b = a - was; b -= Math.round(b / (2 * PI)) * 2 * PI; bend[i] = b; } was = a; }
  const far = k => { let x = 0, y = 0, t = 0; for (let i = 0; i < n; i++) { if (i) { const w = k < 0 ? k * bend[i] : k * sign[i] * (.3 + Math.min(1, Math.abs(bend[i]))); let to = bend[i] + w + extra[i] * sign[i]; if (tuck) to = kneel(to, sign[i], k, n - i, tuck); else if (to * sign[i] > 2.65) to = 2.65 * sign[i]; turn[i] = t += to - bend[i]; } else turn[0] = 0; const a = along[i] + t; x += Math.cos(a) * flat[i]; y += Math.sin(a) * flat[i]; } return Math.sqrt(x * x + y * y + side * side); };
  let lo = -1, hi = 9; if (far(lo) <= want) return far(lo); if (far(hi) >= want) return far(hi); for (let i = 0; i < 18; i++) { const k = (lo + hi) / 2; if (far(k) > want) lo = k; else hi = k; } return far((lo + hi) / 2);
}

export class Animal {
  /**
   * who: a model that stands, or a Character. level: the group, meshes or scene it walks on (none: a flat floor at the height of the model).
   * walk: false leaves the steps to the clips and only brings the feet to the ground.
   * Where they cannot be found: feet: the names of the four ends of the legs; head: the bone of the head; tail: the first bone of the tail; null: it has none.
   * The manner: bounce, lively (small movements while it stands): 1 is usual, 0 none; stride: 2.3 is usual, less makes short quick steps; trot, gallop: from how many metres a second (found from its size; Infinity: never).
   */
  constructor(who, options = {}) {
    if (options === null || typeof options !== 'object') fail('ANIMAL_SETTING', 'new Animal(model, {level}) needs an object with settings'); for (const k in options) if (!(k in OPTIONS)) fail('ANIMAL_SETTING', `new Animal() has no '${k}'. It has: ${Object.keys(OPTIONS).join(', ')}`); const o = this.settings = {...OPTIONS, ...options}; for (const k of SETTINGS) if (o[k] !== undefined && !(typeof o[k] === 'number' && o[k] >= 0)) fail('ANIMAL_SETTING', `${k} is a number from 0, not ${o[k]}`);
    const hero = this.character = who instanceof Character ? who : null, model = this.object = hero?.object ?? who?.scene ?? who; if (!model?.isObject3D) fail('ANIMAL_MODEL', 'the first argument is a Character or a model, e.g. gltf.scene');
    const ground = o.level === null ? hero?.world ?? null : levelOf(o.level, model) ?? fail('ANIMAL_LEVEL', 'level is a group, a mesh, the scene, or a list of them'); this._ownGround = !!ground && ground !== hero?.world;
    const {at, nodes, path, names, chains} = legsOf(model, o.feet, 'ANIMAL_MODEL'), find = (n, what) => (n?.isObject3D ? n : model.getObjectByName(String(n)) ?? model.getObjectByName(PropertyBinding.sanitizeNodeName(String(n)))) ?? fail('ANIMAL_MODEL', `there is no ${what} '${n}'. There are: ${names}`);
    if (chains.length !== 4) fail('ANIMAL_MODEL', `${chains.length} legs were found (${chains.map(c => c.at(-1).name).join(', ')}), an animal has four. Name their ends: feet: ['...', '...', '...', '...']. For other things: Legs, in legs.js. There are: ${names}`);
    for (const c of chains) { const b = c.at(-1); if (b.isMesh && !b.isSkinnedMesh && b.geometry) { b.geometry.computeBoundingBox(); const s = b.geometry.boundingBox.getSize(_a).multiply(b.getWorldScale(_b)); if (Math.max(s.x, s.y, s.z) > .55 * c.reduce((l, x, i) => l + (i ? at.get(x).distanceTo(at.get(c[i - 1])) : 0), 0) * model.getWorldScale(_b).y) fail('ANIMAL_MODEL', `a leg ends in the mesh of its lower part ('${b.name}'), so there is no ankle to stand on: put a Group at each ankle, inside the knee, with the foot in it`); } }
    // Two legs that part from each other last are a pair; the pair nearer to the head is in front.
    const shared = (a, b) => { const p = path(a[0]), q = path(b[0]); let n = 0; while (p[n] && p[n] === q[n]) n++; return n; }, end = c => at.get(c.at(-1)), mid = (c, d, k = -1) => at.get(c.at(k)).clone().add(at.get(d.at(k))).multiplyScalar(.5), limb = new Set(chains.flatMap(c => c));
    let pairs = null, best = Infinity; for (const [i, j, k] of [[1, 2, 3], [2, 1, 3], [3, 1, 2]]) { const A = [chains[0], chains[i]], B = [chains[j], chains[k]], apart = shared(...A) + shared(...B), wide = end(A[0]).distanceTo(end(A[1])) + end(B[0]).distanceTo(end(B[1])), cost = wide - apart * 1e3; if (cost < best) { best = cost; pairs = [A, B]; } }
    const kin = b => { for (let n = b; n && n !== model; n = n.parent) if (limb.has(n)) return true; return false; }, free = nodes.filter(b => !kin(b)), lower = Math.min(...chains.map(c => end(c).y));
    let head = o.head === undefined ? free.filter(b => /head|skull|頭/i.test(b.name) && !/end|nub|top/i.test(b.name)).sort((a, b) => path(a).length - path(b).length)[0] ?? null : o.head === null ? null : find(o.head, 'head');
    const M = pairs.map(([a, b]) => mid(a, b)), line = M[1].clone().sub(M[0]).setY(0), leaf = free.filter(b => !b.children.some(c => nodes.includes(c))), beyond = b => at.get(b).clone().sub(M[0]).dot(line) / (line.lengthSq() || 1); // 0 at the first pair, 1 at the second
    let first; if (head) first = beyond(head) > .5 ? 1 : 0; else { const out = leaf.map(b => ({b, k: beyond(b)})).filter(l => (l.k < -.05 || l.k > 1.05) && !/tail|尾/i.test(l.b.name)).sort((a, b) => at.get(b.b).y - at.get(a.b).y)[0]; first = out ? out.k > .5 ? 1 : 0 : line.z >= 0 ? 1 : 0; if (o.head === undefined && out) { head = out.b; const up = head.parent, trunk = b => chains.some(c => path(c[0]).includes(b)); if (nodes.includes(up) && !trunk(up) && (head.isMesh || up.children.filter(c => nodes.includes(c)).length > 1)) head = up; } } // (what several things end on, ears and a jaw, is the head) // without a name: the higher end
    const [front, back] = first ? [pairs[1], pairs[0]] : pairs, F = mid(...front).sub(mid(...back)); let face = Math.atan2(F.x, F.z); const quarter = Math.round(face / (PI / 2)) * PI / 2; if (Math.abs(face - quarter) < .2) face = quarter; this.face = face; this._frame = new Quaternion().setFromAxisAngle(Y, face); this._back = this._frame.clone().invert(); const spot = b => at.get(b).clone().applyQuaternion(this._back); // x: its left, z: its front
    for (const p of [front, back]) p.sort((a, b) => spot(b.at(-1)).x - spot(a.at(-1)).x); this.legs = [...front, ...back].map((chain, i) => { while (chain.length > 3 && at.get(chain[0]).distanceTo(at.get(chain[1])) < 1e-3) chain = chain.slice(1); const pts = chain.map(spot), n = chain.length; let long = 0; for (let j = 1; j < n; j++) long += pts[j].distanceTo(pts[j - 1]); if (!(long > 0)) fail('ANIMAL_MODEL', `the leg of '${chain.at(-1).name}' has no length`); return {name: ['frontLeft', 'frontRight', 'backLeft', 'backRight'][i], front: i < 2, side: i % 2 ? -1 : 1, bones: chain, long, hip: pts[0], home: pts.at(-1), points: pts.map(p => p.clone()), bend: new Array(n - 1).fill(0), sign: new Array(n - 1).fill(0), along: new Array(n - 1).fill(0), flat: new Array(n - 1).fill(0), turn: new Array(n - 1).fill(0), extra: new Array(n - 1).fill(0), goal: new Vector3(), pitch: 0, given: 0, paw: new Quaternion()}; });
    // Which way each joint gives: as it is bent at rest; one that is straight, the other way than its neighbour (an elbow points back, a knee to the front).
    for (const l of this.legs) { const {points: p, sign} = l, n = p.length - 1; for (let j = 1; j < n; j++) { _a.subVectors(p[j], p[j - 1]); _b.subVectors(p[j + 1], p[j]); const b = Math.atan2(_a.z * _b.y - _a.y * _b.z, _a.z * _b.z + _a.y * _b.y); sign[j] = Math.abs(b) > .12 ? -Math.sign(b) : 0; } for (let round = 0; round < n; round++) for (let j = 1; j < n; j++) if (!sign[j]) sign[j] = -(sign[j + 1] || sign[j - 1] || 0); if (n > 1 && !sign[1]) for (let j = 1; j < n; j++) sign[j] = (l.front && n < 4 ? -1 : 1) * (j % 2 ? 1 : -1); }
    this.reach = this.legs.reduce((s, l) => s + l.home.distanceTo(l.hip), 0) / 4; const low = Math.min(...this.legs.map(l => l.home.y)); this.floor = Math.abs(low) < .3 * this.reach ? Math.min(0, low) : low; if (o.level !== null || !hero) this._low(model);
    // The trunk: from the bone that carries all to the hips and to the chest; then neck and head; then the tail.
    const joint = (a, b) => path(a[0])[shared(a, b) - 1] ?? null, hips = joint(...back), chest = joint(...front); if (!hips || !chest) fail('ANIMAL_MODEL', `the legs hang on no common bone. There are: ${names}`); const ph = path(hips), pc = path(chest); let n = 0; while (ph[n] && ph[n] === pc[n]) n++; if (!n) fail('ANIMAL_MODEL', `front and back legs hang on no common bone. There are: ${names}`);
    this.trunk = ph[n - 1]; const hind = ph.slice(n), fore = pc.slice(n), tree = [...new Set([...ph, ...pc])].slice(n - 1);
    if (head && (kin(head) || tree.includes(head))) head = null; let neck = []; if (head) { neck = path(head).filter(b => !tree.includes(b) && !path(this.trunk).includes(b)); if (!path(head).includes(chest) && !hind.length) neck = path(head).slice(n); }
    let tail = o.tail === null ? null : o.tail !== undefined ? find(o.tail, 'tail') : free.filter(b => /tail|尾/i.test(b.name)).sort((a, b) => path(a).length - path(b).length)[0] ?? leaf.filter(b => !neck.length || !path(b).includes(neck[0])).map(b => ({b, z: spot(b).z})).filter(l => l.z < spot(hips).z - .15 * this.reach).sort((a, b) => a.z - b.z).map(l => path(l.b).find(x => !tree.includes(x) && !path(this.trunk).includes(x)))[0] ?? null;
    const down = []; for (let b = tail; b; b = b.children.filter(c => nodes.includes(c)).sort((x, y) => spot(x).z - spot(y).z)[0]) down.push(b); this.names = {hips: hips.name, chest: chest.name, spine: fore.slice(0, -1).map(b => b.name), neck: neck.slice(0, -1).map(b => b.name), head: head?.name ?? null, tail: down.map(b => b.name), feet: this.legs.map(l => l.bones.at(-1).name)};
    // All bones on the way to those, parents first; each knows its part.
    const need = new Set(), all = [...tree, ...neck, ...down, ...this.legs.flatMap(l => l.bones)]; for (const b of all) for (let x = b; x && x !== model; x = x.parent) need.add(x); this.rig = []; const index = new Map(); model.traverse(b => { if (need.has(b)) { index.set(b, this.rig.length); this.rig.push({bone: b, up: null, p: new Vector3(), q: new Quaternion(), s: 1, p0: new Vector3(), q0: new Quaternion(), turn: null}); } }); for (const r of this.rig) r.up = this.rig[index.get(r.bone.parent)] ?? null; const rig = b => this.rig[index.get(b)];
    for (const l of this.legs) { l.rig = l.bones.map(rig); l.between = this.rig.filter(r => !l.rig.includes(r) && l.bones.slice(1).some(b => { for (let x = b.parent; x && x !== l.bones[0]; x = x.parent) if (x === r.bone) return true; return false; })); } const legRig = new Set(this.legs.flatMap(l => [...l.rig, ...l.between]));
    this.body = this.rig.filter(r => !legRig.has(r)); this._trunk = rig(this.trunk); this._hind = hind.map(rig); this._fore = fore.map(rig); this._neck = neck.map(rig); this._chest = rig(chest); this._head = head ? rig(head) : null; this.tail = down.map(b => ({r: rig(b), turn: 0, lift: 0})); for (const r of this.body) if (!this._neck.includes(r) && !this.tail.some(t => t.r === r)) r.trunk = true;
    this.own = all.filter((b, i) => all.indexOf(b) === i).map(bone => ({bone, turn: new Quaternion(), place: new Vector3(), madeTurn: null, madePlace: null}));
    this.long = mid(back[0], back[1], 0).distanceTo(mid(front[0], front[1], 0)); if (head) this._mouth(model, head, spot);
    this.steps = new Steps(this.legs.map(l => [l.home.x, l.home.z]), WALK.map(d => 1 - d)); this.steps.ground = ground; this.time = 0; this._first = true; this.on = 1; this.wag = 0; this._look = null; this._eat = null; this._rest = null; this._see = {turn: 0, bend: 0, on: 0, vt: 0, vb: 0, vo: 0}; this._trot = 0; this._fast = 0; this._down = 0; this._sit = 0; this._lie = 0; this._low2 = 0; this._pitch = 0; this._roll = 0; this._high = 0; this._gather = 0; this._load = 0; this._hop = 0; this._sag = [0, 0]; this._turn = 0; this._rise = 0; this._air = 0; this._land = 0; this._vland = 0; this._swish = 0; this._wagTime = 0;
    const pair = () => ({side: 0, twist: 0, up: 0});
    const tall = head ? smooth((spot(head).y - spot(chest).y) / (.6 * this.reach)) : 0;
    this._motion = {pairs: [pair(), pair()], tall, wrist: this.legs.slice(0, 2).every(l => l.bones.length >= 4 && l.sign.at(-1) > 0),
      cruise: 0, brace: 0, drive: 0, lie: 0, sit: 0, neck: 0, z: 0, fx: 0, bx: 0, fy: 0, by: 0, fr: 0, br: 0, fyaw: 0, byaw: 0, steer: 0, stable: 0, nod: 0, tail: 0};
    // Estimate the hanging angle of a long tail. As the rump goes
    // down the root lifts first, then the trailing joints curl aside.
    const span = down.length > 1 ? spot(down[0]).sub(spot(down.at(-1))) : null;
    this._motion.hang = span ? clamp(Math.atan2(span.y, span.z), 0, 1.5) : 0;
    this._motion.raise = this._motion.arch = 0;
    this._ears = [];
    if (head && o.walk && o.lively) head.traverse(bone => {
      if (bone === head || need.has(bone) || !bone.isBone || !/(?:^|[^a-z]|left|right)ear|耳/i.test(bone.name) || /end|tip/i.test(bone.name)) return;
      for (let b = bone.parent; b !== head; b = b.parent) if (this._ears.some(e => e.bone === b)) return;
      this._ears.push({bone, side: Math.sign(spot(bone).x - spot(head).x) || 1, turn: new Quaternion(), place: new Vector3()});
    });
    this._solver = walkingPose(this, true);
  }

  /** The sole under the end of a leg: from the points of the skin, so that a hoof stands on the ground and not its joint. */
  _low(model) { let low = Infinity; const inv = _m.copy(model.matrixWorld).invert().clone(); model.traverse(m => { const pos = m.isMesh && m.geometry?.attributes.position; if (!pos) return; const step = Math.max(1, Math.floor(pos.count / 6000)); for (let i = 0; i < pos.count; i += step) { m.getVertexPosition(i, _a).applyMatrix4(m.matrixWorld).applyMatrix4(inv); low = Math.min(low, _a.y); } }); const end = Math.min(...this.legs.map(l => l.home.y)); if (Number.isFinite(low) && end - low > .55 * this.reach) fail('ANIMAL_MODEL', `the legs end at '${this.legs[0].bones.at(-1).name}', far above their soles, so there is no ankle to stand on: put a bone or a Group at each ankle, inside the lower leg, with the foot in it`); if (Number.isFinite(low) && Math.abs(low - this.floor) < .35 * this.reach) this.floor = low; }

  /** The end of its mouth, from what the head carries: the point farthest to the front. */
  _mouth(model, head, spot) {
    const inv = _m.copy(model.matrixWorld).invert().clone(), h = spot(head), under = new Set(); head.traverse(b => under.add(b)); let far = -Infinity; const tip = new Vector3(0, 0, .3 * this.reach).add(h);
    model.traverse(m => { const pos = m.isMesh && m.geometry?.attributes.position; if (!pos) return; const skin = m.isSkinnedMesh ? m.geometry.attributes : null; if (!skin && !under.has(m)) return; const mine = skin && m.skeleton.bones.map(b => under.has(b)), step = Math.max(1, Math.floor(pos.count / 6000)); for (let i = 0; i < pos.count; i += step) { if (skin) { let w = 0; for (let k = 0; k < 4; k++) if (mine[skin.skinIndex.getComponent(i, k)]) w += skin.skinWeight.getComponent(i, k); if (w < .6) continue; } m.getVertexPosition(i, _a).applyMatrix4(m.matrixWorld).applyMatrix4(inv).applyQuaternion(this._back); const f = _a.z - .3 * (_a.y - h.y); if (f > far) { far = f; tip.copy(_a); tip.x = h.x; } } });
    this.tip = tip.sub(h); // from the joint of the head, as it stands
  }

  /** What is known of its steps: {speed, spin, gait: 'stand' | 'walk' | 'trot' | 'gallop' | 'air'}. feet: [{name, air, position}], for sounds and prints. */
  get values() { const st = this.steps; return {speed: st.speed, spin: st.spin, gait: this.on < .5 ? 'air' : st.speed < .045 * Math.sqrt(9.81 * (st.size ?? 1)) ? 'stand' : this._fast > .5 ? 'gallop' : this._trot > .5 ? 'trot' : 'walk'}; }
  get feet() { return this.steps.feet.map((f, i) => ({name: this.legs[i].name, air: f.air, position: f.foot})); }

  _aim(target, what) { if (!(target?.isObject3D || target?.isVector3 || typeof target === 'function')) fail('ANIMAL_TARGET', `${what} needs an Object3D, a Vector3 or a function that gives one`); if (!this._head) fail('ANIMAL_MODEL', `${what}: no head was found in this model: head: 'name'`); return target; }
  /** Head and neck towards a thing: an Object3D, a Vector3 of the world, or () => Vector3; null lets go. */
  look(target) { this._look = target === null ? null : this._aim(target, 'look()'); return this; }
  /** The mouth goes down: true: to the ground before it; or a thing (a trough, a hand): it looks there and brings the mouth to its height. false: up again. While it runs it waits. */
  eat(what = true) { if (what === true) { if (!this._head) fail('ANIMAL_MODEL', "eat(): no head was found in this model: head: 'name'"); this._eat = true; } else this._eat = what ? this._aim(what, 'eat()') : null; return this; }
  /** 'sit', 'lie' or null: up again. It gets up by itself when it is moved. */
  rest(how = null) { if (![null, 'sit', 'lie'].includes(how)) fail('ANIMAL_SETTING', `rest() has 'sit', 'lie' and null, not '${how}'`); this._rest = how; return this; }

  _spring(key, to, dt, w, z = 1) { const see = this._see, v = 'v' + key[0]; let left = dt; while (left > 1e-6) { const d = Math.min(left, 1 / 90); left -= d; see[v] += (w * w * (to - see[key]) - 2 * z * w * see[v]) * d; see[key] += see[v] * d; } }
  _where(t, out, what) { const p = typeof t === 'function' ? t() : t; if (p?.isObject3D) { p.updateWorldMatrix(true, false); out.setFromMatrixPosition(p.matrixWorld); } else if (p?.isVector3) out.copy(p); else fail('ANIMAL_TARGET', `the function for ${what} gave ${p}`); return out.applyMatrix4(this._inv).applyQuaternion(this._back); }

  /** The place of one bone out of its parent's, with the turn that was added to it. In the space of the model, looking along its own front. */
  _set(r) { const b = r.bone; if (r.up) { r.p.copy(b.position).multiplyScalar(r.up.s).applyQuaternion(r.up.q).add(r.up.p); r.q.copy(r.up.q).multiply(b.quaternion); r.s = r.up.s * b.scale.x; } else { r.p.copy(b.position).applyQuaternion(this._back); r.q.copy(this._back).multiply(b.quaternion); r.s = b.scale.x; } if (r === this._trunk) { r.p.sub(this._mid0).applyQuaternion(this._fix).add(this._mid1); r.q.premultiply(this._fix); } if (r.turn) r.q.premultiply(r.turn); }
  _roots(a, b, out) { out.set(0, 0, 0); for (const l of [a, b]) { const r = l.rig[0], up = r.up ?? null; if (up) out.add(_e.copy(r.bone.position).multiplyScalar(up.s).applyQuaternion(up.q).add(up.p)); else out.add(_e.copy(r.bone.position).applyQuaternion(this._back)); } return out.multiplyScalar(.5); }

  // One set of movement cues for both solvers. All distances are fractions of
  // a leg. Estimate the load from actual stance progress, including early steps.
  _balance(dt, unit, yaw, fly) {
    const m = this._motion, st = this.steps, feet = st.feet, S = this.settings;
    const t = this.time, fast = this._fast, run = Math.max(fast, this._trot), L = this.size * this.reach;
    const turn = clamp(st.spin * L / unit, -.85, .85), speed = st.speed / unit;
    const forward = (st.velocity.x * Math.sin(yaw) + st.velocity.z * Math.cos(yaw)) / unit;
    const scale = clamp(L / unit, .09, .5);
    m.cruise += (forward - m.cruise) * near(dt, .58 * scale);
    m.drive += (clamp(1.65 * (forward - m.cruise), -1, 1) - m.drive) * near(dt, .19 * scale);
    const drive = m.drive * (1 - fly), rest = Math.max(this._lie, m.hind + this._sit);
    const moving = Math.max(st.go, Math.min(1, Math.abs(turn) * 2)) * (1 - fly) * (1 - rest);
    const idle = (1 - st.go) * S.lively * (1 - fly) * (1 - rest);
    const breathe = idle * Math.sin(t * 2.13 + .36 * Math.sin(t * .77));
    const weight = idle * (smooth((Math.sin(t * .87) - .5) * 2) - smooth((-Math.sin(t * .87) - .5) * 2));
    const bank = clamp(forward * turn, -.5, .5);
    const stride = moving * Math.min(1, speed * 2.5 + Math.abs(turn));
    const give = near(dt, .074 / st.rate);
    for (let k = 0; k < 2; k++) {
      const pair = m.pairs[k], l = feet[2 * k], r = feet[2 * k + 1];
      const left = l.air ? 0 : 4 * l.u * (1 - l.u), right = r.air ? 0 : 4 * r.u * (1 - r.u);
      const load = left + right, side = left - right;
      // Walk vaults over the supporting foot. Trot sinks onto a diagonal
      // and rebounds. At a gallop these impulses arrive in distinct groups.
      const rise = mix(.094 * (Math.max(left, right) - .79), (.6 - load) * (.065 - fast * .018), run);
      const phase = st.phase + l.offset;
      const reach = Math.cos(2 * PI * (phase + .035)) * (1 - fast);
      pair.up += (rise * stride * S.bounce - pair.up) * give;
      pair.side += (side * moving - pair.side) * give;
      pair.twist += (reach * stride - pair.twist) * give;
    }
    const f = m.pairs[0], b = m.pairs[1], soft = 1 - .48 * run;
    // Counter the first lift with a small lean over the opposite pair.
    const brace = st.runs ? 0 : clamp(3 * drive, -.8, .8);
    m.brace += (brace - m.brace) * near(dt, .1 * scale);
    m.z = -.085 * drive + .072 * this._down;
    m.fx = .045 * m.brace + .043 * f.side * soft + .08 * bank + weight * .026;
    m.bx = .02 * m.brace + .048 * b.side * soft + .04 * bank + weight * .042;
    m.fy = f.up + .036 * drive + .006 * breathe - .012 * Math.abs(weight);
    m.by = b.up - .045 * drive + .002 * breathe - .009 * Math.abs(weight);
    m.fr = -.074 * f.side * soft;
    m.br = -.091 * b.side * soft;
    m.fyaw = -.094 * f.twist;
    m.byaw = -.083 * b.twist;
    // Head leads into a turn. The neck follows, then the rib cage and
    // pelvis. Give the support exchange a small counter-motion at the poll.
    const focus = clamp(turn * 1.07, -.65, .65);
    m.neck += (focus - m.neck) * near(dt, .25 * scale);
    m.steer = focus;
    m.stable = moving;
    m.nod = (1 - run) * (.045 + .05 * m.tall) * stride * Math.cos(4 * PI * (st.phase + .11)) - .072 * drive + .014 * breathe;
    m.arch = mix(.18, .49 - .23 * m.tall, fast);
    const low = m.hind + this._sit;
    m.tail = .12 * drive - .13 * b.twist + .12 * weight + .42 * low;
    m.raise = 0;
    if (low > 0 && this.tail.length) {
      const drop = .76 * m.hind + .7 * this._sit - (m.wrist ? .74 : .68) * this._lie;
      const angle = Math.asin(clamp(drop * this.reach / Math.max(.1 * this.reach, this.long), 0, .87));
      m.raise = smooth(1.28 * low) * (m.hang + angle - .135 * m.hind + .035 * this._sit);
    }
  }


  /** Each frame, after the model has been moved (and after its clips). grounded, up (metres a second): a Character gives them by itself. */
  update(seconds, {grounded = this.character ? this.character.grounded : true, up = this.character?.values.up ?? 0} = {}) {
    if (!Number.isFinite(seconds) || seconds < 0) fail('ANIMAL_SETTING', `update(seconds): seconds is a number from 0, not ${seconds}`); const dt = Math.min(seconds, .1), model = this.object, st = this.steps, S = this.settings, legs = this.legs, first = this._first, ease = (key, to, time) => this[key] += (to - this[key]) * (first ? 1 : near(dt, time)); this.time += dt;
    if (this._ownGround) st.ground.look(this);
    // The gaze and food targets may read bones under this very model.
    const replace = !!this._solver && S.walk && !this._eat && independentTarget(model, this._look);
    for (const w of this._ears) undo(w);
    for (const w of this.own) undo(w, replace);
    model.updateWorldMatrix(true, false); const e = model.matrixWorld.elements, size = this.size = Math.hypot(e[4], e[5], e[6]), inv = this._inv = (this._inverse ??= new Matrix4()).copy(model.matrixWorld).invert(), L = this.reach * size, R = this.reach;
    _a.set(0, 0, 1).applyQuaternion(this._frame).transformDirection(model.matrixWorld); const yaw = Math.atan2(_a.x, _a.z), root = this._root ??= new Vector3(); root.set(e[12], e[13] + this.floor * size, e[14]);
    // As it is without us: at rest, or as the clip has it.
    const [fl, fr, bl, br] = legs;
    const zero = this._mid0 ??= new Vector3(), one = this._mid1 ??= new Vector3();
    const front = this._front0 ??= new Vector3(), back = this._back0 ??= new Vector3();
    // A food callback can be sampled twice, with user code between the
    // samples. Use the general path while it is in use, not while running.
    const unit = Math.sqrt(9.81 * L), F = st.speed / unit;
    const native = !!this._solver && (typeof this._eat !== 'function' || (F > .3 && this._down < .002));
    if (this._solver && !native) this._solver.active = false;
    if (!native || !S.walk || (first && (this._look || this._eat))) {
      this._fix ??= new Quaternion(); this._fix.identity(); zero.set(0, 0, 0); one.set(0, 0, 0);
      for (const r of this.rig) {
        if (r.turn) r.turn.identity();
        this._set(r); r.p0.copy(r.p); r.q0.copy(r.q);
      }
      this._roots(fl, fr, front); this._roots(bl, br, back);
    }

    // The gait. Animals change it where the next one costs less: at the same speed over the root of the length of the leg, mouse or horse.
    const trotAt = S.trot !== undefined ? S.trot / unit : .68;
    const gallopAt = Math.max(S.gallop !== undefined ? S.gallop / unit : 1.65, trotAt);
    const trot = ease('_trot', transition(F, trotAt, .93, .22), .16);
    const fast = ease('_fast', transition(F, gallopAt, .96, .16), .2);
    const ran = Math.max(trot, fast), go = st.go, walk = S.walk;
    const moving = st.speed > .06 * unit || (walk && Math.abs(st.spin) * L > .12 * unit), rest = moving || !grounded ? null : this._rest;
    const m = this._motion;
    if (walk) {
      // A kneeling animal folds its wrists first, a short foreleg without
      // wrists braces while the rump drops. Reverse the sequence on rising.
      const duration = clamp(L / unit * 4.8, .68, 1.65) / (moving || !grounded ? 2.7 : 1);
      m.settling = m.lie > 0 || m.sit > 0 || rest !== null;
      m.lie = clamp(m.lie + (rest === 'lie' ? 1 : -1) * dt / duration, 0, 1);
      m.sit = clamp(m.sit + (rest === 'sit' ? 1 : -1) * dt / duration, 0, 1);
      const firstPair = smooth(m.lie / .68), lastPair = smooth((m.lie - .32) / .68);
      this._lie = m.wrist ? firstPair : lastPair;
      m.hind = m.wrist ? lastPair : firstPair;
      this._sit = smooth(m.sit) * (1 - m.hind);
    } else {
      ease('_sit', rest === 'sit' ? 1 : 0, .28);
      m.hind = ease('_lie', rest === 'lie' ? 1 : 0, .38);
    }
    const sit = this._sit, lie = this._lie;
    if (walk) {
      const duty = mix(mix(clamp(.74 - .19 * F, .6, .72), clamp(.52 - .08 * F, .385, .47), trot), clamp(.3 - .05 * (F - 1.6), .19, .3), fast);
      m.fast = fast;
      for (let i = 0; i < 4; i++) {
        const f = st.feet[i], l = legs[i];
        const to = 1 - mix(mix(WALK[i], TROT[i], trot), GALLOP[i], fast), most = .28 * st.rate * dt;
        f.offset = st.runs ? f.offset + clamp(to - f.offset, -most, most) : to;
        // Stagger the two sides slightly while kneeling. Bring the paws
        // under the hips before they take the full load.
        const bend = l.front ? lie : m.hind;
        const tuck = bend + (l.front ? .12 : .32) * (1 - bend) * bend * l.side;
        f.tuck = l.front ? (m.wrist ? 0 : tuck) : sit + tuck * (1 - sit);
        f.x = l.home.x * (1 - .36 * ran) + l.side * R * ((l.front ? 0 : .19) * tuck + (l.front ? 0 : .14 * sit));
        const fold = l.front ? (m.wrist ? 0 : .83) * tuck : (.56 + .24 * m.tall) * sit + .37 * tuck;
        f.z = l.home.z + R * (fold + (l.front ? .012 : -.014) * fast);
      }
      const stride = (S.stride ?? 2.3) * (1 - .09 * trot + .025 * fast + .038 * m.tall);
      if (grounded) st.update(dt, {
        position: root, yaw, size: L, scale: size, run: ran, duty, stride, quadruped: m,
        lift: mix(.12, .175, ran) + .055 * fast, above: Math.max(.8 * L, .4 * legs[0].long * size),
        most: .75 * L, below: 1.1 * L, tolerance: .125, far: .68
      }); else st.fly(dt, root, yaw);

    } else { if (!st._clip) { st.speed = 0; st._clip = true; } st.size = L; st.base = root.y; st.above = 1.2 * L; st.below = 1.2 * L; if (dt > 0) { const k = near(dt, .06), x = (root.x - st._was.x) / dt, z = (root.z - st._was.z) / dt; if (!first && Math.hypot(x, z) < 40 * unit) { st.velocity.x += (x - st.velocity.x) * k; st.velocity.z += (z - st.velocity.z) * k; st.speed = Math.hypot(st.velocity.x, st.velocity.z); let turn = yaw - st._yaw; turn -= Math.round(turn / (2 * PI)) * 2 * PI; st.spin += (turn / dt - st.spin) * k; } st._was.copy(root); st._yaw = yaw; } }
    if (!grounded) { this._air += dt; this._rise = up; } else { if (this._air > .06 && this._rise < 0) this._vland += clamp(-this._rise / unit, 0, 2) * 3.2; this._air = 0; } const on = ease('on', grounded ? 1 : 0, grounded ? .05 : .08), fly = walk ? 1 - on : 0; { const n = Math.max(1, Math.ceil(dt / .012)); for (let i = 0; i < n; i++) { this._vland += (-200 * this._land - 20 * this._vland) * dt / n; this._land += this._vland * dt / n; } }

    if (walk) this._balance(dt, unit, yaw, fly);
    for (const ear of this._ears) {
      const side = ear.side, pulse = smooth((Math.sin(this.time * 2.36 + side * 1.8) - .94) / .06);
      const listen = (1 - go) * S.lively * (.07 * Math.sin(this.time * 3 + side) + .38 * pulse);
      ear.bone.quaternion.multiply(_q.setFromAxisAngle(Y, side * listen));
      did(ear);
    }

    // Where the soles are to be, in its own space.
    if (!native || !walk) legs.forEach((l, i) => {
      const f = st.feet[i], end = l.rig.at(-1), g = l.goal, h = end.p0.y - this.floor; l.stands = grounded;
      if (walk) { g.copy(f.foot).applyMatrix4(inv).applyQuaternion(this._back); l.ground = ((f.air ? f.from.y + (f.goal.y - f.from.y) * smooth(f.s) : f.foot.y) - root.y) / size; const n = _b.copy(f.n).transformDirection(inv).applyQuaternion(this._back); l.paw.setFromUnitVectors(Y, n).multiply(_q.setFromAxisAngle(Y, clamp(Math.atan2(Math.sin(f.yaw - yaw), Math.cos(f.yaw - yaw)), -.7, .7)));
        // The heel rises before the foot does; in the air the paw hangs back, and is flat again when it comes down.
        const amp = go * Math.min(1, F * 2.4), off = mix(.5, .95, ran) * amp; if (f.air) { const hang = mix(.75, 1.15, ran) * amp; l.pitch = f.s < .4 ? mix(l.given, hang, smooth(f.s / .4)) : mix(hang, -.12 * amp, smooth((f.s - .4) / .5)); l.fold = Math.sin(PI * Math.pow(f.s, .8)) * mix(.5, 1, ran) * amp; l.landed = -.12 * amp; } else { l.pitch = st.runs ? off * Math.pow(smooth((f.u - .55) / .45), 1.4) : 0; if (f.u < .15) l.pitch += (l.landed ?? 0) * (1 - f.u / .15); l.given = l.pitch; l.fold = 0; }
      } else { g.copy(end.p0); g.y -= h; const w = _c.copy(end.p0).applyQuaternion(this._frame).applyMatrix4(model.matrixWorld), hit = this._hit ??= {y: 0, n: new Vector3(), thing: null}; l.shift ??= 0; let to = 0; l.paw.identity(); if (grounded && st.under(w.x, w.z, hit)) { to = (hit.y - root.y) / size; l.tilt = (l.tilt ?? new Vector3(0, 1, 0)).lerp(_b.copy(hit.n).transformDirection(inv).applyQuaternion(this._back), first ? 1 : near(dt, .05)).normalize(); l.paw.setFromUnitVectors(Y, l.tilt); } l.shift += (to - l.shift) * (first ? 1 : near(dt, .05)); g.y += l.shift; l.ground = l.shift; l.pitch = 0; l.fold = 0; }
    });
    const eats = this._eat && !(F > .3) && grounded && this._sit < .5 ? 1 : 0, dip = ease('_down', eats, .3);
    if (native) {
      if (this._head) {
        this._gaze(dt, dip);
        if (dip >= .002 && this._neck.length >= 2 && this._eat && this._eat !== true) this._ate = this._where(this._eat, _a, 'eat()').y;
      }
      animalPose(this, dt, yaw, go, F, _a, grounded, unit);
      this._first = false;
      for (const w of this.own) did(w);
      return this;
    }
    // The body over them: as high as they stand, tilted with them, softly.
    let mean = 0, sx = 0, sz = 0, xx = 1e-9, zz = 1e-9; for (const l of legs) mean += l.ground / 4; const zmid = (fl.home.z + bl.home.z) / 2; for (const l of legs) { const x = l.home.x, z = l.home.z - zmid, h = l.ground - mean; sx += x * h; sz += z * h; xx += x * x; zz += z * z; } if (fly > .5) { mean = 0; sx = sz = 0; }
    if (!first && dt > 0) this._high += clamp(((this._rootY ?? root.y) - root.y) / size, -.3 * R, .3 * R) * (grounded ? 1 : 0); this._rootY = root.y; const high = ease('_high', mean, .09); const pitch = ease('_pitch', fly > .5 ? clamp(-Math.atan(this._rise / Math.max(st.speed, .8 * unit)) * .6, -.6, .6) : -Math.atan(clamp(sz / zz, -.9, .9)), fly > .5 ? .12 : .11), roll = ease('_roll', Math.atan(clamp(sx / xx, -.5, .5)) * .7 + clamp(-Math.atan(st.speed * st.spin / 9.81), -.4, .4) * .45, .13);
    // Back and height out of what the feet do, not out of a clock: so every start, stop and change of gait fits.
    const ahead = l => (l.goal.z - l.home.z) / R; let bare = 0, pull = 0; if (walk) legs.forEach((l, i) => { const f = st.feet[i]; if (f.air) bare++; else pull += l.front ? 1 : -1; }); const gather = ease('_gather', walk ? clamp((ahead(bl) + ahead(br) - ahead(fl) - ahead(fr)) / 2, -1, 1) * (1 - .6 * (sit + lie)) * (1 - fly) : 0, .03), load = ease('_load', clamp(pull, -1, 1) * fast, .07), hop = ease('_hop', walk ? (bare === 4 ? 1 : bare === 3 ? .1 : -.35) * ran : 0, .055), turn = ease('_turn', clamp(st.spin * .22, -.55, .55), .14);
    const life = (1 - go) * S.lively * (1 - lie), t = this.time, sway = (Math.sin(t * .47) * .6 + Math.sin(t * .21 + 1) * .4) * life, arch = gather * (walk ? m.arch : mix(.14, .52, fast));
    const crouch = R * (.02 * go + .05 * ran + this._land * .5), dropFront = crouch + lie * (walk && !m.wrist ? .68 : .74) * R + this._low2, dropBack = crouch + m.hind * .76 * R + sit * .7 * R + (walk ? .36 * this._low2 : 0), lift = high + hop * (walk ? .026 : .055) * R * S.bounce;
    if (walk) {
      front.add(_a.set(m.fx, m.fy, m.z).multiplyScalar(R));
      back.add(_a.set(m.bx, m.by, m.z).multiplyScalar(R));
    }
    front.y += lift - dropFront; back.y += lift - dropBack; front.x += sway * .035 * R; back.x -= sway * .02 * R; const middle = _d.addVectors(front, back).multiplyScalar(.5).clone(), tilt = this._tilt ??= new Quaternion(); tilt.setFromAxisAngle(X, pitch + load * (walk ? .028 : .075) * S.bounce).premultiply(_q.setFromAxisAngle(Z, roll)); front.sub(middle).applyQuaternion(tilt).add(middle); back.sub(middle).applyQuaternion(tilt).add(middle);
    if (sit > .001) { const d = front.y - back.y, flat = Math.sqrt(Math.max(walk ? .04 * R * R : .04, this.long * this.long - d * d)); back.z = mix(back.z, front.z - flat, sit); }
    // No leg is longer than it is: the body goes as low as the length of its steps needs, and where a foot that stands, or is about to, would not be reached, lower.
    if (walk && grounded) for (const k of [0, 1]) { const half = Math.min(.8 * R, st.speed * st.duty / (st.rate || 1) / 2 / size), long = Math.max(R, .985 * Math.min(legs[k * 2].long, legs[k * 2 + 1].long)), hold = this._hold ??= [0, 0]; hold[k] += (go * .8 * clamp(R - Math.sqrt(Math.max(.2 * R * R, long * long - half * half)), 0, .25 * R) - hold[k]) * (first ? 1 : near(dt, .15)); (k ? back : front).y -= hold[k]; let most = 0; for (const l of k ? [bl, br] : [fl, fr]) { const f = st.feet[legs.indexOf(l)]; const sure = f.air ? contact(f.s, fast) : 1; if (!sure) continue; const r = _a.copy(l.hip).sub(l.front ? this._frontRest ??= mid2(fl.hip, fr.hip) : this._backRest ??= mid2(bl.hip, br.hip)).applyQuaternion(tilt).add(l.front ? front : back), h = l.home.y - this.floor, dx = l.goal.x - r.x, dz = l.goal.z - r.z, far = Math.max(.985 * l.long, l.home.distanceTo(l.hip)), y = Math.sqrt(Math.max(.05 * far * far, far * far - dx * dx - dz * dz)); most = Math.max(most, (r.y - (l.goal.y + h) - y) * sure); } this._sag[k] += (clamp(most, 0, .4 * R) - this._sag[k]) * (first ? 1 : near(dt, most > this._sag[k] ? .02 : .1)); } else this._sag[0] = this._sag[1] = 0; front.y -= this._sag[0]; back.y -= this._sag[1];

    // Trunk: hips and chest turn against each other, the back takes it; then all is laid between the two places.
    const give = (r, x, y, z) => { r.turn ??= new Quaternion(); r.turn.copy(tilt).multiply(_q.setFromAxisAngle(Y, y)).multiply(_r.setFromAxisAngle(X, x)).multiply(_r.setFromAxisAngle(Z, z)).multiply(_s.copy(tilt).invert()); }, P = [-arch * .62, -turn * .5 + m.byaw, sway * .03 + m.br], C = [arch * .5, turn * .5 + m.fyaw, -sway * .02 + m.fr], hind = this._hind, fore = this._fore; const T = fore.length && !hind.length ? P : hind.length && !fore.length ? C : [0, 0, 0];
    give(this._trunk, ...T); for (const [list, to] of [[hind, P], [fore, C]]) for (const r of list) give(r, ...to.map((v, i) => (v - T[i]) / list.length)); this._fix.copy(tilt); zero.addVectors(this._roots0(fl, fr, _a), this._roots0(bl, br, _b)).multiplyScalar(.5); one.addVectors(front, back).multiplyScalar(.5); const spine = this.body; for (const r of spine) if (r.trunk) this._set(r);
    { const f = this._roots(fl, fr, this._f1 ??= new Vector3()), b = this._roots(bl, br, this._b1 ??= new Vector3()), was = _a.subVectors(f, b).normalize(), to = _b.subVectors(front, back).normalize(), more = _q.setFromUnitVectors(was, to); const m = _c.addVectors(f, b).multiplyScalar(.5).sub(one).applyQuaternion(more); this._fix.premultiply(more); _r.copy(more).invert(); for (const r of [this._trunk, ...hind, ...fore]) r.turn.premultiply(more).multiply(_r); one.sub(m); for (const r of spine) if (r.trunk) this._set(r); }
    this._neckAndHead(dt, {dip, gather, fast, trot, go, life, load, R, walk}); this._tails(dt, {fast, trot, go, life, unit, first}); for (const r of spine) if (!r.trunk) this._set(r);

    // The legs: folded as far as the foot is near, then swung to it.
    const axis = this._axis ??= new Vector3(); for (const l of legs) {
      for (const r of l.rig) this._set(r); const f = l.goal, end = l.rig.at(-1), h = end.p0.y - this.floor, goal = _e.set(0, walk ? h : end.p0.y - this.floor, 0), toe = walk ? .8 * h : 0; if (l.pitch) { goal.z -= toe; goal.applyQuaternion(_q.setFromAxisAngle(X, l.pitch)); goal.z += toe; } goal.applyQuaternion(l.paw).add(f); const hip = l.rig[0].p;
      if (fly > .001) { const rise = clamp(this._rise / unit, -1, 1), k = (rise + 1) / 2, a = l.front ? mix(.42, .3, k) : mix(.1, -.62, k), y = l.front ? mix(.02, .42, k) : mix(.34, .1, k); _a.set(l.home.x, l.home.y + y * R, l.home.z + a * R).sub(this._restMid ??= mid2(mid2(fl.hip, fr.hip), mid2(bl.hip, br.hip))).applyQuaternion(tilt).add(middle); goal.lerp(_a, fly); l.pitch = mix(l.pitch, l.front ? mix(.1, 1.1, k) : mix(.4, .9, k), fly); }
      const want = hip.distanceTo(goal), n = l.rig.length; axis.copy(X).applyQuaternion(tilt); l.extra.fill(0); if (l.fold > 0) l.extra[n - 2] = l.fold;
      const tuck = walk && l.front && m.wrist ? smooth((lie - .18) / .82) : 0; for (let i = 0; i < n; i++) l.points[i].copy(l.rig[i].p); if (n > 2) fold(l, want, axis, l.extra, tuck);
      // The joints turned, then the whole leg.
      const was = this._q0 ??= new Quaternion(); for (let i = 0; i < n - 1; i++) { const r = l.rig[i]; r.turnBy = (r.turnBy ??= new Quaternion()).setFromAxisAngle(axis, l.turn[i]); } const p = _a.copy(hip); for (let i = 0; i < n - 1; i++) p.add(_b.subVectors(l.points[i + 1], l.points[i]).applyQuaternion(l.rig[i].turnBy)); was.setFromUnitVectors(_b.subVectors(p, hip).normalize(), _c.subVectors(goal, hip).normalize());
      if (walk && !l.front && m.hind > 0) was.premultiply(_q.setFromAxisAngle(_c, -.8 * l.side * m.hind));
      for (let i = 0; i < n; i++) { const r = l.rig[i]; if (i < n - 1) { const q = _r.copy(was).multiply(r.turnBy); r.q.premultiply(q); const next = l.rig[i + 1]; next.p.copy(l.points[i + 1]).sub(l.points[i]).applyQuaternion(q).add(r.p); } else { r.q.copy(r.q0); if (l.pitch) r.q.premultiply(_q.setFromAxisAngle(X, l.pitch)); r.q.premultiply(l.paw); if (fly > .001) r.q.slerp(_q.copy(tilt).multiply(_s.setFromAxisAngle(X, l.pitch)).multiply(r.q0), fly); } }
    }
    this._write(); this._first = false; for (const w of this.own) did(w); return this;
  }
  _roots0(a, b, out) { return out.addVectors(a.rig[0].p0, b.rig[0].p0).multiplyScalar(.5); }

  _gaze(dt, dip) {
    const target = this._look ?? (dip > .01 && this._eat && this._eat !== true ? this._eat : null);
    const see = this._see, head = this._head;
    let turn = 0, bend = 0, on = 0; if (target) { const p = this._where(target, _a, 'look()').sub(this._eyes ?? head.p0), flat = Math.hypot(p.x, p.z); turn = Math.atan2(p.x, p.z); bend = clamp(-Math.atan2(p.y, flat), -.9, .8); on = smooth((2.7 - Math.abs(turn)) / .5); if (Math.abs(turn) > 2.2 && Math.sign(turn) !== Math.sign(see.turn) && Math.abs(see.turn) > .3) turn = see.turn; turn = clamp(turn, -1.9, 1.9); }
    if (this._first) { see.turn = turn; see.bend = bend; see.on = on; } else { this._spring('on', on, dt, 7); if (on > .01) { this._spring('turn', turn, dt, 9); this._spring('bend', bend, dt, 9); } }
  }

  _neckAndHead(dt, {dip, gather, fast, trot, go, life, load, R, walk}) {
    const neck = this._neck; if (!neck.length) return; const n = neck.length, head = this._head, see = this._see, chest = this._chest, st = this.steps, t = this.time; const spin = _q.copy(chest.q).multiply(_r.copy(chest.q0).invert()), leanX = Math.atan2(2 * (spin.w * spin.x + spin.y * spin.z), 1 - 2 * (spin.x * spin.x + spin.y * spin.y)); // how far the chest is turned up or down
    // Where to look. The neck takes most of it, the head the rest.
    this._gaze(dt, dip);
    // Cancel the rib cage's alternating yaw and roll at the base of
    // the neck. Preserve the deliberate lean into a corner.
    const stable = this._motion.stable * (1 - dip);
    const counter = stable * .9 * Math.atan2(2 * (spin.x * spin.z + spin.w * spin.y), 1 - 2 * (spin.x * spin.x + spin.y * spin.y));
    const right = stable * .84 * Math.atan2(2 * (spin.x * spin.y + spin.w * spin.z), 1 - 2 * (spin.x * spin.x + spin.z * spin.z));
    const idle = Math.sin(t * .53) * Math.sin(t * .19 + 2), glance = life * (1 - see.on) * .38 * smooth((Math.abs(idle) - .35) * 3) * Math.sign(idle), steer = walk ? this._motion.steer : clamp(st.spin * .2, -.4, .4), w = see.on, yaw = mix(glance + steer, see.turn, w) * (1 - .9 * dip * (this._eat === true ? 1 : 0)) - counter, nodStep = walk ? this._motion.nod : 0;
    const level = -leanX, all = level * (walk ? .95 : .85) + nodStep + fast * (walk ? .13 - .035 * gather : .16 - .12 * gather) + mix(0, see.bend, w) * .9 * (1 - dip) - .02 * Math.sin(t * 1.5) * life; const lay = (neckBend, headBend) => { for (let i = 0; i < n; i++) { const r = neck[i], last = r === head, share = n === 1 ? 1 : last ? .3 : .7 / (n - 1); r.turn ??= new Quaternion(); const lead = walk && n > 1 ? (steer - this._motion.neck) * .66 * (1 - w) * (1 - dip) : 0;
        r.turn.setFromAxisAngle(Y, yaw * share + (last ? lead : -lead / (n - 1)));
        const x = last ? headBend : neckAngle(neckBend, i, n, walk ? dip : 0); r.turn.multiply(_q.setFromAxisAngle(X, x));
        if (i === 0 && right) r.turn.premultiply(_q.setFromAxisAngle(Z, -right));
      } for (const r of neck) this._set(r); };
    // The bends are about its own left: turned with what the neck has turned already, nearly enough.
    if (dip < .002 || n < 2) { lay(all * .65, all * .35 + (n < 2 ? dip * .9 : 0)); } else {
      const ground = this._eat === true || !this._eat ? (this._ate ?? this.floor + mean2(this.legs)) : this._where(this._eat, _a, 'eat()').y, bite = R * .02 * Math.abs(Math.sin(t * 5.2)) * (this._eat ? 1 : 0), to = (this._ate = ground) + R * .02 + bite, tip = this._tip ??= new Vector3(), mouth = a => { lay(all * .65 * (1 - dip) + a, all * .35 * (1 - dip) + (1.12 - .75 * a - leanX) * .9); return tip.copy(this.tip).applyQuaternion(_q.copy(head.q).multiply(_r.copy(head.q0).invert())).add(head.p).y; }; const long = _c.subVectors(head.p0, neck[0].p0), most = clamp(Math.atan2(long.y, long.z) + (walk ? 1.38 : 1.15) - leanX, .2, walk ? 2.7 : 2.4); let lo = 0, hi = 0, low = mouth(0); while (low > to && hi < most - 1e-6) { lo = hi; hi = Math.min(most, hi + most / 6); low = mouth(hi); } // no farther than hanging down before the chest: the rest is for the front legs
      if (low < to) for (let i = 0; i < 10; i++) { const m = (lo + hi) / 2; if (mouth(m) > to) lo = m; else hi = m; } else lo = hi; const a = (lo + hi) / 2, miss = low > to ? low - to : -(1 - a / most) * .4 * R; lay(all * .65 * (1 - dip) + a * dip, all * .35 * (1 - dip) + (1.12 - .75 * a - leanX) * .9 * dip); this._low2 += (clamp(this._low2 + miss * dip, 0, .55 * R) * (this._eat ? 1 : dip) - this._low2) * near(dt, .3);
    } if (dip < .002) this._low2 *= 1 - near(dt, .2);
    this._eyes = (this._eyes ?? new Vector3()).copy(head.p);
  }

  /** Each joint of the tail follows the one before it a little later. */
  _tails(dt, {fast, trot, go, life, unit, first}) {
    const tail = this.tail, n = tail.length; if (!n) return; const st = this.steps, t = this.time, wag = clamp(Number(this.wag) || 0, 0, 1); this._wagTime += dt * mix(9, 17, wag); const flick = life * .22 * Math.sin(t * 2.6) * smooth(Math.sin(t * .41) * 2 - .4), step = go * (1 - fast) * .09 * Math.sin(2 * PI * st.phase), aside = clamp(st.spin * .3, -.8, .8) + flick + step + this._motion.tail + wag * .55 * Math.sin(this._wagTime), up = fast * (.42 + .25 * this._gather) + trot * (1 - fast) * .2 + wag * .25 - (this.settings.walk ? 0 : this._lie * .1);
    for (let i = 0; i < n; i++) { const k = tail[i], before = i ? tail[i - 1] : null, a = first ? 1 : near(dt, i ? .06 : .035); k.turn += ((before ? before.turn : aside) - k.turn) * a; k.lift += ((before ? before.lift : up) - k.lift) * a; const r = k.r; r.turn ??= new Quaternion(); r.turn.setFromAxisAngle(Y, -k.turn * 1.5 / Math.sqrt(n) / (n > 2 ? 1.3 : 1)).multiply(_q.setFromAxisAngle(X, k.lift * 1.6 / n + (i ? 0 : this._motion.raise))); }
  }

  _write() { for (const {bone} of this.own) { const r = this._of(bone); if (r.up) { bone.quaternion.copy(_q.copy(r.up.q).invert().multiply(r.q)); if (r === this._trunk) bone.position.copy(_a.copy(r.p).sub(r.up.p).applyQuaternion(_q.copy(r.up.q).invert()).divideScalar(r.up.s)); } else { bone.quaternion.copy(this._frame).multiply(r.q); if (r === this._trunk) bone.position.copy(r.p).applyQuaternion(this._frame); } } this.object.updateMatrixWorld(true); }
  _of(bone) { this._map ??= new Map(this.rig.map(r => [r.bone, r])); return this._map.get(bone); }
}
const mid2 = (a, b) => new Vector3().addVectors(a, b).multiplyScalar(.5), mean2 = legs => (legs[0].ground + legs[1].ground) / 2;
Animal.prototype[Symbol.for('engine.part')] = true;
