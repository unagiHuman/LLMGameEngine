// What hangs and swings: a flag, a curtain, a cape (Cloth); hair, tails, ears, anything with bones (Sway); ropes and what hangs on them (Rope).
//
//   import {Cloth, Sway, Rope} from '../js/engine/cloth.js';
//   const wind = new THREE.Vector3(5, 0, 1);                                 // m/s; one for all, change it when you like
//   const flag = new Cloth(flagMesh, {pin: 'left', wind});                   // any Mesh or SkinnedMesh with enough triangles
//   const hair = new Sway(gltf.scene, {wind});                               // finds the bones of hair, tails, ears by their names, or bones: ['tail_01']
//   const rope = new Rope({from: hook, length: 2, carry: lamp}); scene.add(rope);
//   each frame, after mixer.update(seconds): flag.update(seconds); hair.update(seconds); rope.update(seconds);
//
// The body it hangs on is found by itself: a cape does not go through the back. Everything else it shall lie on: against: [table, ball, house], ground: 0.
// Plain three.js, no physics engine: the same in a browser. Docs: spec/js-cloth-v1.md.
import {Bone, BufferAttribute, BufferGeometry, DynamicDrawUsage, Matrix4, Mesh, MeshStandardMaterial, Quaternion, Sphere, Vector3, Box3} from 'three';
import {POINT, WAS, V as SPEED, FROM, GOAL, IM, HOLD, FAR, ANCHOR, GROUND, SLOPE, AREA, LINK, THING, ROUND, SIZE, BEFORE, NOW, BOX, TRIANGLE, GRAVITY, AIR, WIND, GUST, WEIGHT, RADIUS, GRIP, BOUNDS, RUB, ClothSolve} from './cloth-solve.js';
import {Near, capsulesOf, SOFT} from './ragdoll.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); }, V = () => new Vector3(), Q = () => new Quaternion();
const number = (v, what, least = -Infinity, most = Infinity) => typeof v === 'number' && Number.isFinite(v) && v >= least && v <= most ? v : fail('CLOTH_NUMBER', `${what} is ${v}; it needs a number${least > -Infinity ? ` from ${least}` : ''}${most < Infinity ? ` to ${most}` : ''}`);
const vector = (v, what) => v?.isVector3 ? v : Array.isArray(v) && v.length === 3 && v.every(Number.isFinite) ? new Vector3().fromArray(v) : v && [v.x, v.y, v.z].every(Number.isFinite) ? new Vector3(v.x, v.y, v.z) : fail('CLOTH_VECTOR', `${what} needs [x, y, z] or a Vector3`);
const known = (options, all, who) => { for (const k in options) if (!Object.hasOwn(all, k)) fail('CLOTH_SETTING', `${who} has no '${k}'. It has ${Object.keys(all).join(', ')}`); return {...all, ...options}; };
const seen = o => { for (; o; o = o.parent) if (!o.visible) return false; return true; }, topOf = o => { while (o.parent) o = o.parent; return o; };
const _a = V(), _b = V(), _c = V(), _d = V(), _q = Q(), _q2 = Q(), _s = V(), _m = new Matrix4(), _m2 = new Matrix4(), _box = new Box3();
const RATE = 480, LONGEST = .1, SHARED = {wind: null, gust: .5, gravity: 9.8, stiff: .25, against: null, ground: null, body: true, warm: 0};

// ================================================================ what it lies on
/** The skins of the figure an object belongs to: the one whose bones move it, or it hangs on. */
function figureOf(object, bones, but) { for (let o = object; o; o = o.parent) { const list = []; o.traverse(k => { if (k.isSkinnedMesh && k !== but && !SOFT.has(k) && k.skeleton.bones.some(b => bones.has(b))) list.push(k); }); if (list.length) return list; } return []; }
const plans = new WeakMap();
/** The capsules of a figure. Clones share the work: its bones are numbers here. */
function figure(skins, key, without) {
  const first = skins[0].geometry, bones = []; for (const s of skins) for (const b of s.skeleton.bones) if (b && !bones.includes(b)) bones.push(b); let kept = plans.get(first); if (!kept) plans.set(first, kept = new Map()); const name = `${bones.length} ${skins.length} ${key}`; let list = kept.get(name);
  if (!list) { try { list = capsulesOf(skins, without); } catch (e) { console.warn(`CLOTH_BODY: no shape was found for "${skins[0].name}" (${e.message}); cloth goes through it`); list = []; } kept.set(name, list); } return list.map(c => ({bone: bones[c.bone], a: c.a, b: c.b, r: c.r}));
}
/** A sphere, a capsule or a box that is still what its geometry was made as. */
function simple(mesh) {
  const g = mesh.geometry, p = g.parameters; if (!p || mesh.isInstancedMesh || !/^(Sphere|Capsule|Box)Geometry$/.test(g.type)) return null; if (p.phiLength < 6.28 || p.thetaLength < 3.14) return null; g.computeBoundingBox(); const size = g.boundingBox.getSize(V()), middle = g.boundingBox.getCenter(V()), near = (a, b) => Math.abs(a - b) < .06 * Math.max(a, b);
  if (g.type === 'BoxGeometry') { const want = [p.width, p.height, p.depth].sort((a, b) => a - b), has = size.toArray().sort((a, b) => a - b); return want.every((w, i) => near(w, has[i])) ? {box: size.multiplyScalar(.5), middle} : null; }
  const d = 2 * p.radius, axis = ['x', 'y', 'z'].reduce((m, k) => size[k] > size[m] ? k : m, 'y'); if (['x', 'y', 'z'].some(k => k !== axis && !near(size[k], d))) return null; if (g.type === 'SphereGeometry' && !near(size[axis], d)) return null; const half = Math.max(0, size[axis] / 2 - p.radius), way = V(); way[axis] = half; return {a: middle.clone().sub(way), b: middle.clone().add(way), r: p.radius};
}

// ================================================================ what all three have in common
class Hanging {
  /** o: the options that all have. host: what is hidden or shown with it. */
  _begin(o, host) {
    this.wind = o.wind === null ? V() : vector(o.wind, 'wind'); this.gust = number(o.gust, 'gust', 0); this.gravity = number(o.gravity, 'gravity'); this.warm = number(o.warm, 'warm', 0, 60); if (o.ground !== null && typeof o.ground !== 'function') number(o.ground, 'ground'); this.ground = o.ground; this.host = host;
    this._steps = 0; this._h = 0; this._fresh = true; this._old = false; this._gone = false; this.still = false; this._calm = 0; this._look = false; this._seen = null; this._air = null; this.things = []; this.near = null; this.solve = null; this._against = o.against === null ? [] : Array.isArray(o.against) ? o.against : [o.against]; for (const a of this._against) if (!a?.isObject3D) fail('CLOTH_AGAINST', 'against needs an Object3D (a mesh, a group, a model) or a list of them');
  }
  /** What it may touch: round things and boxes one by one, everything else as triangles. */
  _things(body, mine) {
    const list = body.map(c => ({bone: c.bone, a: c.a, b: c.b, r: c.r, box: null, of: c.bone})), taken = new Set(); let some = false;
    for (const root of this._against) {
      const skins = []; root.traverse(o => { if (o === mine || SOFT.has(o)) return; if (o.isBatchedMesh) fail('CLOTH_AGAINST', 'cloth cannot lie on a BatchedMesh; give plain meshes or an InstancedMesh'); if (o.isSkinnedMesh) skins.push(o); else if (o.isMesh && o.userData.ragdoll !== false) { const shape = list.length < 256 ? simple(o) : null; if (shape) { taken.add(o); list.push({bone: o, a: shape.a ?? shape.middle, b: shape.b ?? null, r: shape.r ?? 0, box: shape.box ?? null, of: o}); } else some = true; } else if (o.isTerrain) some = true; });
      const own = new Set(body.map(c => c.bone)); while (skins.length) { const [first] = skins, bones = new Set(first.skeleton.bones), same = skins.filter(s => s.skeleton.bones.some(b => bones.has(b))); for (const s of same) skins.splice(skins.indexOf(s), 1); if (!first.skeleton.bones.some(b => own.has(b))) list.push(...figure(same, '').map(c => ({...c, box: null, of: c.bone}))); }
      if (!root.isSkinnedMesh) some = true;
    }
    this.things = list; this.near = some ? new Near(this._against, null, mine, taken) : null;
  }
  _make(points, links, faces) {
    const native = globalThis.__engineCloths; if (native) { const s = this.solve = native.create(points, links, faces), room = s.room; s.room = n => { const r = room(n); s.C = r.C; s.Y = r.Y; }; } else this.solve = new ClothSolve(points, links, faces); this.points = points; this.solve.room(this.things.length); this._empty = true;
  }
  _tie(links) { const {L, E} = this.solve; links.forEach(([a, b, rest, soft], i) => { E[2 * i] = 4 * a; E[2 * i + 1] = 4 * b; L[i * LINK] = rest; L[i * LINK + 1] = soft; }); }
  /** Where the things are now. */
  _place() {
    const {C, S} = this.solve, r = S[RADIUS]; this.things.forEach((t, i) => {
      const o = i * THING, at = o + NOW, here = seen(t.of); t.of.updateWorldMatrix(true, false); const m = t.of.matrixWorld, back = here && t.gone; t.gone = !here; if (!here) { for (let k = 0; k < 3; k++) { C[o + BOX + k] = 1e30; C[o + BOX + 3 + k] = -1e30; } return; } const e = m.elements;
      if (t.box) { C[o] = 1; _a.copy(t.a).applyMatrix4(m).toArray(C, at); for (let k = 0; k < 3; k++) { const l = Math.hypot(e[4 * k], e[4 * k + 1], e[4 * k + 2]) || 1; C[o + SIZE + k] = t.box.getComponent(k) * l; for (let i = 0; i < 3; i++) C[at + 3 + 3 * k + i] = e[4 * k + i] / l; } }
      else { C[o] = 0; C[o + ROUND] = t.r * m.getMaxScaleOnAxis(); _a.copy(t.a).applyMatrix4(m).toArray(C, at); _b.copy(t.b).applyMatrix4(m).toArray(C, at + 3); }
      if (this._fresh || back) for (let k = 0; k < 12; k++) C[o + BEFORE + k] = C[at + k];
      for (let k = 0; k < 3; k++) { let lo = Infinity, hi = -Infinity; for (const p of [o + BEFORE, at]) if (t.box) { const s = Math.abs(C[p + 3 + k]) * C[o + SIZE] + Math.abs(C[p + 6 + k]) * C[o + SIZE + 1] + Math.abs(C[p + 9 + k]) * C[o + SIZE + 2]; lo = Math.min(lo, C[p + k] - s); hi = Math.max(hi, C[p + k] + s); } else { lo = Math.min(lo, C[p + k], C[p + 3 + k]); hi = Math.max(hi, C[p + k], C[p + 3 + k]); } const more = r + (t.box ? 0 : C[o + ROUND]); C[o + BOX + k] = lo - more; C[o + BOX + 3 + k] = hi + more; }
    });
  }
  /** One frame: what holds it has been written to GOAL already. */
  _go(seconds) {
    const {X, N, S} = this.solve; S[GRAVITY] = this.gravity; this.wind.toArray(S, WIND); S[GUST] = this.gust; this._place();
    if (this._fresh) { for (let i = 0; i < this.points; i++) { const o = i * POINT; this._lay(X, 4 * i, i); for (let k = 0; k < 3; k++) { N[o + WAS + k] = X[4 * i + k]; N[o + FROM + k] = N[o + GOAL + k]; N[o + SPEED + k] = 0; } } this.solve.begin(); this._fresh = false; this._wake(); const {warm} = this; this._level(.1); if (warm) { for (let t = 0; t < warm; t += .05) { this._level(.05); this._steps = 24; this._h = .05 / 24; this._run(); } } }
    this._old = true; if (seconds === 0) return; if (this.still) { if (!this._stirred()) { this._old = false; return; } this._wake(); } const all = Math.min(seconds, LONGEST); this._steps = Math.max(1, Math.ceil(all * RATE - 1e-6)); this._h = all / this._steps; this._level(all); if (this.solve.queue) this.solve.queue(this._steps, this._h);
    this._calm += all; if (this._calm > .5 && !this._windy()) this._look = true;
  }
  _windy() { return this.gust > 0 && this.wind.lengthSq() > 1e-6; }
  _wake() { this.still = false; this._calm = 0; this._seen = null; }
  /** Nothing has got farther than 4 mm in half a second: until something touches it, there is nothing to do. */
  _rests() { this._look = false; this._calm = 0; const {X} = this.solve, was = this._seen; let far = 0; if (was) for (let i = 0; i < X.length; i++) far = Math.max(far, Math.abs(X[i] - was[i])); this._seen = X.slice(); if (was && far < .004) { this.still = true; this._air = [this.wind.x, this.wind.y, this.wind.z, this.gravity, this.ground]; } }
  /** It lies still. Has its holder moved, or something it lies on, or the wind? */
  _stirred() {
    const {N, C} = this.solve, a = this._air; if (this._windy() || a[0] !== this.wind.x || a[1] !== this.wind.y || a[2] !== this.wind.z || a[3] !== this.gravity || a[4] !== this.ground) return true; for (let o = 0; o < N.length; o += POINT) for (let k = 0; k < 3; k++) if (Math.abs(N[o + GOAL + k] - N[o + FROM + k]) > 1e-6) return true;
    for (let c = 0; c < C.length; c += THING) for (let k = 0; k < 12; k++) if (Math.abs(C[c + NOW + k] - C[c + BEFORE + k]) > 1e-6) return true; if (this.things.some(t => !t.gone !== !t.rested)) return true; if (this.near) { _box.min.fromArray(this.solve.S, BOUNDS); _box.max.fromArray(this.solve.S, BOUNDS + 3); if (this.near.look(_box)) { this._empty = true; return true; } } return false;
  }
  /** Where a point begins: where it is held, a hair's breadth aside, for what is perfectly flat would never bend. */
  _lay(X, p, i) { const {N} = this.solve; for (let k = 0; k < 3; k++) X[p + k] = N[i * POINT + GOAL + k] + (X[p + IM] > 0 ? 2e-4 * Math.sin(i * (1.7 + k) + k) : 0); }
  /** The ground under each point and the triangles near it. */
  _level(seconds) {
    const {X, N, S} = this.solve, g = this.ground; for (let i = 0; i < this.points; i++) { const o = i * POINT; if (typeof g !== 'function') { N[o + GROUND] = g ?? -1e30; N[o + SLOPE] = N[o + SLOPE + 1] = 0; continue; } const x = X[4 * i], z = X[4 * i + 2], y = g(x, z), near = X[4 * i + 1] - y < 1, sx = near ? (g(x + .01, z) - y) * 100 : 0, sz = near ? (g(x, z + .01) - y) * 100 : 0; N[o + GROUND] = y - sx * x - sz * z; N[o + SLOPE] = sx; N[o + SLOPE + 1] = sz; } if (!this.near) return;
    this.solve.reach(seconds); _box.min.fromArray(S, BOUNDS); _box.max.fromArray(S, BOUNDS + 3); if (!this.near.look(_box) && !this._empty) return; this._empty = false; const {list} = this.near, T = this.solve.triangles(list.length); list.forEach((t, i) => { const o = i * TRIANGLE; t.a.toArray(T, o); t.b.toArray(T, o + 3); t.c.toArray(T, o + 6); t.n.toArray(T, o + 9); t.box.min.toArray(T, o + 12); t.box.max.toArray(T, o + 15); });
  }
  _run() { if (this.solve.queue) { this.solve.queue(this._steps, this._h); globalThis.__engineCloths.go(); } else this.solve.run(this._steps, this._h); this._steps = 0; }
  /** The step of this frame is done when somebody wants to see it: in the exe that of all cloths at once. */
  _done() { if (!this._steps) return; if (this.solve.queue) globalThis.__engineCloths.go(); else this.solve.run(this._steps, this._h); this._steps = 0; if (this._look) { this._rests(); if (this.still) for (const t of this.things) t.rested = t.gone; } }
  /** three.js asks for the matrices at the beginning of every render: that is when it is written. */
  _hook(object) { const own = object.updateMatrixWorld, me = this; object.updateMatrixWorld = function (force) { me.show(); own.call(this, force); }; }
  /** Writes what is drawn. A render does this by itself. */
  show() { if (this._gone || !this._old) return this; this._done(); this._old = false; this._write(); return this; }
  update(seconds) {
    if (!(Number.isFinite(seconds) && seconds >= 0)) fail('CLOTH_NUMBER', `update() needs the seconds since the last frame, not ${seconds}`); if (this._gone) return this; this._done(); if (!seen(this.host)) { this._fresh = true; return this; } this._gather(); this._go(seconds); return this;
  }
  /** Back to the shape it was made in, where its holder is now. For a figure that was put somewhere else; a jump of more than a metre in a frame is noticed by itself. */
  reset() { this._done(); this._fresh = true; return this; }
  /** Its points are where they are, also before the first update. */
  _ready() { this._done(); this._wake(); if (this._fresh) { this._gather(); this._go(0); } }
  /** A blow or a gust: all of it within `radius` of a place gets so much speed (m/s) more, less towards the edge. */
  push(at, speed, radius = .5) { at = vector(at, 'at'); speed = vector(speed, 'speed'); number(radius, 'radius', 1e-6); this._ready(); const {X, N} = this.solve; for (let i = 0; i < this.points; i++) { const o = i * POINT, p = 4 * i, d = Math.hypot(X[p] - at.x, X[p + 1] - at.y, X[p + 2] - at.z) / radius; if (d < 1 && X[p + IM] > 0) { const k = 1 - d * d; N[o + SPEED] += speed.x * k; N[o + SPEED + 1] += speed.y * k; N[o + SPEED + 2] += speed.z * k; } } return this; }
  /** Its holder has jumped: everything goes along. */
  _jump(before, now, seconds) {
    if (this._fresh || !before) return; _a.setFromMatrixPosition(before); _b.setFromMatrixPosition(now); if (_a.distanceTo(_b) < 1 + 30 * (seconds ?? 0)) return; const {X, N} = this.solve; _m.copy(before).invert().premultiply(now); const move = (A, o) => _c.fromArray(A, o).applyMatrix4(_m).toArray(A, o); for (let i = 0; i < this.points; i++) { const o = i * POINT; move(X, 4 * i); move(N, o + FROM); _c.fromArray(N, o + SPEED).applyMatrix4(_m2.copy(_m).setPosition(0, 0, 0)).toArray(N, o + SPEED); } this.things.forEach((t, i) => { t.gone = true; });
  }
  /** The place of point i, in the world. */
  positionOf(i, target = V()) { this._done(); if (this._fresh) this._ready(); return target.fromArray(this.solve.X, 4 * i); }
  _sphere(target, inverse) { const {X} = this.solve; _box.makeEmpty(); for (let p = 0; p < 4 * this.points; p += 4) _box.expandByPoint(_a.fromArray(X, p)); _box.getBoundingSphere(target); target.radius += .05; return target.applyMatrix4(inverse); }
}
/** How stiff a link over two pieces of length s is: as cloth that holds itself up over `bend` metres. */
const bent = (bend, s) => Math.max(1e-5, s ** 4 / (bend ** 3 * 9.8));

// ================================================================ cloth
const CLOTH = {...SHARED, pin: 'top', weight: .2, thick: null}, SIDES = {top: ['y', 1], bottom: ['y', -1], left: ['x', -1], right: ['x', 1]};

export class Cloth extends Hanging {
  /**
   * @param mesh a Mesh or SkinnedMesh. Its triangles are the threads: a PlaneGeometry(2, 1, 24, 12) has enough of them, a PlaneGeometry(2, 1) does not.
   * @param options pin: what is held: 'top' 'bottom' 'left' 'right' 'corners' (the upper two), null (nothing), a list of vertices, or (place, vertex) => true | false | 0..1 (held softly).
   * wind (m/s), gust 0..1, stiff 0..1 (silk .1, cotton .25, canvas .7), weight (kg/m2), thick (m), against: what it lies on, ground: a height or (x, z) => height, body: false: goes through its wearer, warm: seconds it has hung there already.
   */
  constructor(mesh, options = {}) {
    super(); const o = known(options, CLOTH, 'Cloth'); if (!mesh?.isMesh) fail('CLOTH_MESH', `new Cloth(mesh, options): mesh is ${mesh?.isObject3D ? `a ${mesh.type}; give the mesh in it: model.getObjectByName('cape')` : 'not a Mesh'}`); if (mesh.isInstancedMesh || mesh.isBatchedMesh) fail('CLOTH_MESH', 'an InstancedMesh or BatchedMesh cannot be cloth: make a Mesh for each'); if (SOFT.has(mesh)) fail('CLOTH_MESH', `"${mesh.name}" is cloth already`);
    this.mesh = mesh; this._begin(o, mesh); const g = mesh.geometry = mesh.geometry.clone(), at = g.attributes.position; if (g.morphAttributes.position) fail('CLOTH_MESH', 'its geometry has morph targets; delete geometry.morphAttributes.position first'); if (!g.attributes.normal) g.computeVertexNormals(); g.computeBoundingBox(); const size = g.boundingBox.getSize(V()), scale = size.length();
    for (const k of ['position', 'normal']) { const a = g.attributes[k], own = new BufferAttribute(new Float32Array(3 * a.count), 3); for (let i = 0; i < a.count; i++) own.setXYZ(i, a.getX(i), a.getY(i), a.getZ(i)); g.setAttribute(k, own.setUsage(DynamicDrawUsage)); } const place = g.attributes.position.array.slice(), normal = g.attributes.normal, count = at.count, skinned = mesh.isSkinnedMesh;
    // Vertices at the same place are one point; where the light shows an edge between them, it goes on doing so.
    const points = this._point = new Int32Array(count), first = this._first = [], cells = new Map(), group = this._group = new Int32Array(count), groups = []; const step = 1e-5 * scale || 1; for (let i = 0; i < count; i++) {
      const key = `${Math.round(place[3 * i] / step)} ${Math.round(place[3 * i + 1] / step)} ${Math.round(place[3 * i + 2] / step)}`; let cell = cells.get(key); if (!cell) { cells.set(key, cell = {point: first.length, groups: []}); first.push(i); } else if (skinned) for (const k of ['skinIndex', 'skinWeight']) { const a = g.attributes[k], f = first[cell.point]; for (let n = 0; n < 4; n++) a.setComponent(i, n, a.getComponent(f, n)); }
      points[i] = cell.point; _a.fromBufferAttribute(normal, i); let same = cell.groups.find(n => groups[n].dot(_a) > .7); if (same === undefined) { same = groups.length; groups.push(_a.clone()); cell.groups.push(same); } group[i] = same;
    }
    this._normals = new Float64Array(3 * groups.length); const total = first.length; if (total > 20000) fail('CLOTH_SIZE', `"${mesh.name}" has ${total} points; more than 20000 cannot be moved in a frame. Some thousand are plenty`);
    const corner = i => g.index ? g.index.getX(i) : i, faces = [], drawn = []; for (let i = 0, n = Math.floor((g.index?.count ?? count) / 3) * 3; i < n; i += 3) { const a = corner(i), b = corner(i + 1), c = corner(i + 2); drawn.push(a, b, c); if (points[a] !== points[b] && points[b] !== points[c] && points[a] !== points[c]) faces.push(points[a], points[b], points[c]); } this._drawn = Int32Array.from(drawn); if (faces.length < 24) fail('CLOTH_SIZE', `"${mesh.name}" has ${faces.length / 3} triangles; cloth bends only between them. Give its geometry more segments: new PlaneGeometry(width, height, 24, 16)`);
    // What is held.
    const {pin} = o, held = new Float64Array(total); if (typeof pin === 'function') first.forEach((v, p) => { const h = pin(_a.fromArray(place, 3 * v).clone(), v); held[p] = h === true ? 1 : h === false || h == null ? 0 : number(h, 'what pin() gives back', 0, 1); }); else if (Array.isArray(pin)) for (const v of pin) { if (!Number.isInteger(v) || v < 0 || v >= count) fail('CLOTH_PIN', `pin: ${v} is not a vertex; there are ${count}`); held[points[v]] = 1; } else if (pin === 'corners') { for (const s of [-1, 1]) { let best = -Infinity, p = 0; first.forEach((v, i) => { const d = place[3 * v + 1] / (size.y || 1) + s * place[3 * v] / (size.x || 1); if (d > best) { best = d; p = i; } }); held[p] = 1; } }
    else if (pin !== null) { const side = SIDES[pin] ?? fail('CLOTH_PIN', `pin is '${pin}'. It is 'top', 'bottom', 'left', 'right', 'corners', null, a list of vertices or (place, vertex) => true | false | 0..1`), [axis, way] = side, k = 'xyz'.indexOf(axis), edge = way > 0 ? g.boundingBox.max[axis] : g.boundingBox.min[axis]; if (size[axis] < 1e-6 * scale) fail('CLOTH_PIN', `pin: '${pin}' is a side of the geometry itself, which is flat in ${axis}. Give a function: pin: place => place.z < -.9`); first.forEach((v, p) => { if ((edge - place[3 * v + k]) * way < .02 * size[axis]) held[p] = 1; }); }
    const fixed = held.some(h => h === 1); if (pin !== null && !held.some(h => h > 0)) fail('CLOTH_PIN', 'pin holds nothing; pin: null when it shall fall'); if (!held.some(h => h > 0) && !this._against.length && o.ground === null) fail('CLOTH_PIN', 'nothing holds it and nothing is under it: give against (the meshes to lie on) or ground (a height)');
    // Its size in the world, and the links: along the edges; across them softly, which is what keeps it from folding like paper.
    if (skinned) { const s = g.attributes.skinIndex, w = g.attributes.skinWeight; this._skin = {index: Int32Array.from(first.flatMap(v => [0, 1, 2, 3].map(n => s.getComponent(v, n)))), weight: Float64Array.from(first.flatMap(v => { const l = [0, 1, 2, 3].map(n => w.getComponent(v, n)), all = l.reduce((a, b) => a + b) || 1; return l.map(x => x / all); })), bones: null}; } this._place0 = Float64Array.from(first.flatMap(v => [place[3 * v], place[3 * v + 1], place[3 * v + 2]])); this._world = new Float64Array(12 * total); this._mats();
    const X = new Float64Array(3 * total); for (let p = 0; p < total; p++) this._out(p, X); const far = (a, b) => Math.hypot(X[3 * a] - X[3 * b], X[3 * a + 1] - X[3 * b + 1], X[3 * a + 2] - X[3 * b + 2]), edges = new Map(), links = [], area = new Float64Array(total);
    for (let f = 0; f < faces.length; f += 3) { const t = [faces[f], faces[f + 1], faces[f + 2]], l = [0, 1, 2].map(k => far(t[k], t[(k + 1) % 3])), sorted = [...l].sort((a, b) => b - a), s = (l[0] + l[1] + l[2]) / 2, size = Math.sqrt(Math.max(0, s * (s - l[0]) * (s - l[1]) * (s - l[2]))); for (let k = 0; k < 3; k++) { const a = t[k], b = t[(k + 1) % 3], c = t[(k + 2) % 3], key = a < b ? a * total + b : b * total + a; area[a] += size; let e = edges.get(key); if (!e) edges.set(key, e = {a, b, over: [], slant: false}); e.over.push(c); if (l[k] > 1.2 * sorted[1]) e.slant = true; } }
    let mean = 0; for (const e of edges.values()) { e.rest = far(e.a, e.b); mean += e.rest / edges.size; } const bend = .15 * number(o.stiff, 'stiff', 0, 1); for (const e of edges.values()) { links.push([e.a, e.b, e.rest, e.slant ? 1e-4 : 0]); if (e.over.length === 2 && e.over[0] !== e.over[1]) { const d = far(...e.over); if (e.slant) links.push([...e.over, d, 1e-4]); else if (bend > 0) links.push([...e.over, d, bent(bend, d / 2)]); } }
    // How far each point can get from what holds it, along the cloth: it does not stretch farther than that.
    const reach = new Float64Array(total).fill(Infinity), anchor = new Int32Array(total), next = first.map(() => []); for (const [a, b, d] of links) { next[a].push([b, d]); next[b].push([a, d]); } let line = []; held.forEach((h, p) => { if (h === 1) { reach[p] = 0; anchor[p] = p; line.push(p); } }); while (line.length) { const then = new Set(); for (const p of line) for (const [q, d] of next[p]) if (reach[p] + d < reach[q] - 1e-9) { reach[q] = reach[p] + d; anchor[q] = anchor[p]; then.add(q); } line = [...then]; }
    if (fixed) links.sort((a, b) => Math.min(reach[a[0]], reach[a[1]]) - Math.min(reach[b[0]], reach[b[1]])); this.pinned = [...held.keys()].filter(p => held[p] === 1);
    const skins = o.body ? this._wearer(held, points) : []; this._things(skins, mesh); this._make(total, links.length, faces.length / 3); const {X: at4, N, F, S} = this.solve; F.set(faces); this._tie(links); let whole = 0; for (const a of area) whole += a / total; S[RADIUS] = o.thick === null ? Math.min(.04, Math.max(.004, .36 * mean)) : number(o.thick, 'thick', 0) / 2; S[WEIGHT] = number(o.weight, 'weight', .001); S[AIR] = .15; S[GRIP] = .5; S[RUB] = .4;
    for (let p = 0; p < total; p++) { const n = p * POINT; at4[4 * p + IM] = held[p] === 1 ? 0 : Math.min(4, Math.max(.25, whole / (area[p] || whole))); N[n + HOLD] = held[p] > 0 && held[p] < 1 ? (40 * held[p] / (1 - held[p])) ** 2 : 0; N[n + AREA] = area[p] > 0 ? 1 / area[p] : 0; if (reach[p] < Infinity && reach[p] > 0) { N[n + FAR] = reach[p]; N[n + ANCHOR] = anchor[p]; } }
    this._keep = this.pinned[0] ?? 0; this._last = null; SOFT.add(mesh); this._hook(mesh); const m = [mesh.material].flat(); if (m.some(x => x?.side === 0) && !this._closed(edges)) console.warn(`CLOTH_SIDE: "${mesh.name}" is seen from one side only; material.side = THREE.DoubleSide shows the back of the cloth too`);
  }
  _closed(edges) { for (const e of edges.values()) if (e.over.length < 2) return false; return true; }
  /** The capsules of who wears it. */
  _wearer(held, points) {
    const {mesh} = this, bones = new Set(), names = []; if (mesh.isSkinnedMesh) for (const b of mesh.skeleton.bones) bones.add(b); else for (let o = mesh.parent; o; o = o.parent) if (o.isBone) { bones.add(o); break; } if (!bones.size) return [];
    let mine = null; if (mesh.isSkinnedMesh) { mine = i => held[points[i]] < 1; } const body = figureOf(mesh, bones, mesh); if (!body.length && !(mesh.isSkinnedMesh && held.some(h => h === 1))) return [];
    // A cape in a mesh of its own is not part of the body; in one mesh with the body, only what is loose is left out.
    return body.length ? figure(body, names.join()) : figure([mesh], `cloth ${held.reduce((s, h, i) => h === 1 ? (s * 31 + i) % 1e9 : s, 7)}`, (s, i) => mine(i));
  }
  /** The matrix from the geometry to the world of every point: 12 numbers each. */
  _mats() {
    const {mesh, _world: W, _skin: skin} = this; mesh.updateWorldMatrix(true, false); if (!skin) { const e = mesh.matrixWorld.elements; for (let o = 0; o < W.length; o += 12) for (let c = 0; c < 4; c++) for (let r = 0; r < 3; r++) W[o + 3 * c + r] = e[4 * c + r]; return; }
    const {bones, boneInverses} = mesh.skeleton, B = skin.bones ??= new Float64Array(12 * bones.length), outer = mesh.bindMode === 'detached' ? _m2.multiplyMatrices(mesh.matrixWorld, mesh.bindMatrixInverse) : _m2.identity(); bones.forEach((b, i) => { b.updateWorldMatrix(true, false); const e = _m.multiplyMatrices(outer, b.matrixWorld).multiply(boneInverses[i]).multiply(mesh.bindMatrix).elements; for (let c = 0; c < 4; c++) for (let r = 0; r < 3; r++) B[12 * i + 3 * c + r] = e[4 * c + r]; });
    const {index, weight} = skin; W.fill(0); for (let p = 0, n = index.length / 4; p < n; p++) for (let k = 0; k < 4; k++) { const w = weight[4 * p + k]; if (w === 0) continue; const b = 12 * index[4 * p + k], o = 12 * p; for (let j = 0; j < 12; j++) W[o + j] += w * B[b + j]; }
  }
  _out(p, X, at = 3 * p) { const W = this._world, P = this._place0, o = 12 * p, x = P[3 * p], y = P[3 * p + 1], z = P[3 * p + 2]; X[at] = W[o] * x + W[o + 3] * y + W[o + 6] * z + W[o + 9]; X[at + 1] = W[o + 1] * x + W[o + 4] * y + W[o + 7] * z + W[o + 10]; X[at + 2] = W[o + 2] * x + W[o + 5] * y + W[o + 8] * z + W[o + 11]; }
  _gather() { this._mats(); const {N} = this.solve, W = this._world, k = 12 * this._keep, now = new Matrix4().set(W[k], W[k + 3], W[k + 6], W[k + 9], W[k + 1], W[k + 4], W[k + 7], W[k + 10], W[k + 2], W[k + 5], W[k + 8], W[k + 11], 0, 0, 0, 1); if (this.pinned.length) this._jump(this._last, now); this._last = now; for (let p = 0; p < this.points; p++) this._out(p, N, p * POINT + GOAL); }
  /** Lets go of what is held: the flag flies off, the cape falls. */
  release() { this._ready(); const {X, N} = this.solve; for (const p of this.pinned) X[4 * p + IM] = 1; for (let o = 0; o < this.points * POINT; o += POINT) { N[o + FAR] = 0; N[o + HOLD] = 0; } this.pinned = []; return this; }
  _write() {
    const {mesh, _world: W, _point: points, _group: group, _drawn: D, _normals: M} = this, {X: N} = this.solve, g = mesh.geometry, place = g.attributes.position, normal = g.attributes.normal, P = place.array, R = normal.array, count = place.count, plain = !this._skin; M.fill(0);
    for (let f = 0; f < D.length; f += 3) { const a = 4 * points[D[f]], b = 4 * points[D[f + 1]], c = 4 * points[D[f + 2]], ux = N[b] - N[a], uy = N[b + 1] - N[a + 1], uz = N[b + 2] - N[a + 2], vx = N[c] - N[a], vy = N[c + 1] - N[a + 1], vz = N[c + 2] - N[a + 2], nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx; for (let k = 0; k < 3; k++) { const n = 3 * group[D[f + k]]; M[n] += nx; M[n + 1] += ny; M[n + 2] += nz; } }
    const I = this._back ??= new Float64Array(12 * (plain ? 1 : this.points)); for (let o = 0; o < I.length; o += 12) { // the inverse of each matrix
      const a = W[o], b = W[o + 3], c = W[o + 6], d = W[o + 1], e = W[o + 4], f = W[o + 7], h = W[o + 2], i = W[o + 5], j = W[o + 8], A = e * j - f * i, B = f * h - d * j, C = d * i - e * h, k = 1 / (a * A + b * B + c * C || 1e-30), x = W[o + 9], y = W[o + 10], z = W[o + 11]; I[o] = A * k; I[o + 1] = B * k; I[o + 2] = C * k; I[o + 3] = (c * i - b * j) * k; I[o + 4] = (a * j - c * h) * k; I[o + 5] = (b * h - a * i) * k; I[o + 6] = (b * f - c * e) * k; I[o + 7] = (c * d - a * f) * k; I[o + 8] = (a * e - b * d) * k; for (let r = 0; r < 3; r++) I[o + 9 + r] = -(I[o + r] * x + I[o + 3 + r] * y + I[o + 6 + r] * z); }
    const mirrored = W[0] * (W[4] * W[8] - W[5] * W[7]) - W[3] * (W[1] * W[8] - W[2] * W[7]) + W[6] * (W[1] * W[5] - W[2] * W[4]) < 0 ? -1 : 1;
    for (let v = 0; v < count; v++) { const p = points[v], o = plain ? 0 : 12 * p, n = 4 * p, x = N[n], y = N[n + 1], z = N[n + 2], m = 3 * group[v], nx = M[m] * mirrored, ny = M[m + 1] * mirrored, nz = M[m + 2] * mirrored; P[3 * v] = I[o] * x + I[o + 3] * y + I[o + 6] * z + I[o + 9]; P[3 * v + 1] = I[o + 1] * x + I[o + 4] * y + I[o + 7] * z + I[o + 10]; P[3 * v + 2] = I[o + 2] * x + I[o + 5] * y + I[o + 8] * z + I[o + 11];
      let rx, ry, rz; if (plain) { rx = W[0] * nx + W[1] * ny + W[2] * nz; ry = W[3] * nx + W[4] * ny + W[5] * nz; rz = W[6] * nx + W[7] * ny + W[8] * nz; } else { rx = I[o] * nx + I[o + 3] * ny + I[o + 6] * nz; ry = I[o + 1] * nx + I[o + 4] * ny + I[o + 7] * nz; rz = I[o + 2] * nx + I[o + 5] * ny + I[o + 8] * nz; } const l = 1 / (Math.sqrt(rx * rx + ry * ry + rz * rz) || 1); R[3 * v] = rx * l; R[3 * v + 1] = ry * l; R[3 * v + 2] = rz * l; }
    place.needsUpdate = normal.needsUpdate = true; if (plain) g.boundingSphere = this._sphere(g.boundingSphere ?? new Sphere(), _m.copy(mesh.matrixWorld).invert()); else mesh.boundingSphere = this._sphere(mesh.boundingSphere ?? new Sphere(), _m.copy(mesh.matrixWorld).invert());
  }
  dispose() { this._gone = true; SOFT.delete(this.mesh); this.mesh.geometry.dispose(); }
}

// ================================================================ bones that swing
const SWAY = {...SHARED, gravity: 0, stiff: .35, bones: null, thick: null}, WORDS = ['hair', 'tail', 'tails', 'ponytail', 'pigtail', 'twintail', 'bangs', 'fringe', 'braid', 'ear', 'ears', 'skirt', 'cape', 'cloak', 'mantle', 'scarf', 'ribbon', 'mane', 'antenna', 'feather', 'tassel', 'necktie', 'strand', 'whisker'], SIGNS = /髪|しっぽ|尻尾|耳|スカート|マント|リボン|マフラー|三つ編み/;
const swings = name => SIGNS.test(name) || name.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase().split(/[^a-z]+/).some(w => WORDS.includes(w) || /^(hair|ponytail|skirt|cape|cloak|scarf|ribbon)/.test(w));

export class Sway extends Hanging {
  /**
   * @param model gltf.scene or whatever the bones are in.
   * @param options bones: names or Bones (all below them swing too), or a RegExp; without it those that are called hair, tail, ear, skirt, cape, ribbon ... stiff 0..1: how strongly they keep the shape of the animation. gravity: more than that of the animation, for heavy hair (0).
   */
  constructor(model, options = {}) {
    super(); const o = known(options, SWAY, 'Sway'); if (!model?.isObject3D) fail('SWAY_MODEL', 'new Sway(model, options): model is not an Object3D (gltf.scene)'); this.model = model; this._begin(o, model); const all = []; model.traverse(b => { if (b.isBone) all.push(b); }); if (!all.length) fail('SWAY_MODEL', 'there are no bones in this model'); const list = [...new Set(all.map(b => b.name))], names = list.slice(0, 80).join(', ') + (list.length > 80 ? ` ... (${list.length})` : '');
    let chosen; if (o.bones === null || o.bones instanceof RegExp) { chosen = all.filter(b => o.bones ? o.bones.test(b.name) : swings(b.name)); if (!chosen.length) fail('SWAY_BONES', `${o.bones ? `no bone matches ${o.bones}` : 'no bone is called hair, tail, ear, skirt or the like'}. Say which: bones: ['...']. The bones are ${names}`); } else chosen = [o.bones].flat().map(b => b?.isBone ? b : all.find(k => k.name === b) ?? fail('SWAY_BONES', `there is no bone '${b}'. The bones are ${names}`));
    // Chains: a bone and all below it. A bone at the end swings about its own joint, so it gets a point beyond it.
    const mine = new Set(); for (const b of chosen) b.traverse(k => { if (k.isBone) mine.add(k); }); const roots = [...mine].filter(b => !mine.has(b.parent)); model.updateWorldMatrix(true, true); const skins = figureOf(model, mine); this.bones = []; const points = [], links = [];
    const long = b => { let most = 0; for (const k of b.children) if (mine.has(k)) most = Math.max(most, k.position.length() + long(k)); return most; };
    const grow = (bone, parent, depth) => {
      const me = this.bones.length, kids = bone.children.filter(k => mine.has(k) && k.position.length() > 1e-6).sort((x, y) => long(y) - long(x)), e = {bone, parent, point: points.length, next: -1, tip: null, q: bone.quaternion.clone(), animated: bone.quaternion.clone(), world: Q(), now: Q(), base: Q()}; this.bones.push(e); points.push({of: me, tip: false, depth});
      for (const k of bone.children) if (mine.has(k) && !kids.includes(k)) kids.push(k); for (const k of kids) { const child = grow(k, me, depth + 1); if (e.next < 0) e.next = child.point; links.push([e.point, child.point]); }
      if (!kids.length) { let far = 0; const way = V(); for (const s of skins) { const i = s.skeleton.bones.indexOf(bone); if (i < 0) continue; const g = s.geometry.attributes; for (let v = 0; v < g.position.count; v++) for (let k = 0; k < 4; k++) if (g.skinIndex.getComponent(v, k) === i && g.skinWeight.getComponent(v, k) > .5) { _a.fromBufferAttribute(g.position, v).applyMatrix4(s.bindMatrix).applyMatrix4(s.skeleton.boneInverses[i]); if (_a.length() > far) { far = _a.length(); way.copy(_a); } } } if (far < 1e-6) way.copy(bone.position).multiplyScalar(.7); if (way.length() < 1e-6) way.set(0, 1e-3, 0); e.tip = way; e.next = points.length; points.push({of: me, tip: true, depth: depth + 1}); links.push([e.point, e.next]); } return e;
    }; for (const r of roots) grow(r, -1, 0); this.found = roots.map(r => { const chain = []; r.traverse(b => { if (b.isBone) chain.push(b.name); }); return chain; });
    const deepest = points.map(p => p.depth); for (const [a, b] of [...links].reverse()) deepest[a] = Math.max(deepest[a], deepest[b]); for (const [a, b] of links) deepest[b] = Math.max(deepest[b], deepest[a]);
    const loose = new Set(mine), body = o.body && skins.length ? figure(skins.filter(s => !SOFT.has(s)), `sway ${this.bones.map(e => e.bone.name).join()}`, (s, i, bone) => loose.has(bone)).filter(c => !mine.has(c.bone)) : []; this._things(body, null); this._make(points.length, links.length, 0); const {X, N, S} = this.solve; this._gather(); let mean = 0;
    this._tie(links.map(([a, b]) => { const d = _a.fromArray(N, a * POINT + GOAL).distanceTo(_b.fromArray(N, b * POINT + GOAL)); mean += d / links.length; return [a, b, d, 0]; })); number(o.stiff, 'stiff', 0, 1); points.forEach((p, i) => { const w = 2 * Math.PI * (.5 + 5 * o.stiff) * (1 - .5 * p.depth / Math.max(1, deepest[i])); X[4 * i + IM] = p.depth === 0 ? 0 : 1; N[i * POINT + HOLD] = p.depth === 0 ? 0 : w * w; }); S[RADIUS] = o.thick === null ? Math.min(.02, .15 * mean) : number(o.thick, 'thick', 0) / 2; S[AIR] = 3.5; S[WEIGHT] = 1; S[GRIP] = .1; this._last = null; this._hook(model);
  }
  /** The pose of the animation: what a mixer has written since, or else what it wrote last. */
  _gather() {
    const {N} = this.solve; for (const e of this.bones) { const {bone} = e; if (!bone.quaternion.equals(e.q)) e.animated.copy(bone.quaternion); }
    for (const e of this.bones) {
      const {bone, parent} = e; if (parent < 0) { bone.parent.updateWorldMatrix(true, false); bone.parent.matrixWorld.decompose(_a, e.base, _s); e.matrix ??= new Matrix4(); _m.compose(bone.position, e.animated, bone.scale); e.matrix.multiplyMatrices(bone.parent.matrixWorld, _m); e.world.copy(e.base).multiply(e.animated); } else { const p = this.bones[parent]; e.matrix ??= new Matrix4(); _m.compose(bone.position, e.animated, bone.scale); e.matrix.multiplyMatrices(p.matrix, _m); e.world.copy(p.world).multiply(e.animated); }
      _a.setFromMatrixPosition(e.matrix).toArray(N, e.point * POINT + GOAL); if (e.tip) _a.copy(e.tip).applyMatrix4(e.matrix).toArray(N, e.next * POINT + GOAL);
    } const now = this.bones[0].matrix.clone(); this._jump(this._last, now); this._last = now;
  }
  _write() {
    const {X, N} = this.solve; for (const e of this.bones) {
      const a = e.point * POINT, b = e.next * POINT; _a.fromArray(N, b + GOAL); _b.fromArray(N, a + GOAL); _a.sub(_b).normalize(); _c.fromArray(X, 4 * e.next); _d.fromArray(X, 4 * e.point); _c.sub(_d).normalize(); e.now.copy(e.world); if (_a.lengthSq() > .5 && _c.lengthSq() > .5) e.now.premultiply(_q.setFromUnitVectors(_a, _c)); const above = e.parent < 0 ? e.base : this.bones[e.parent].now; e.bone.quaternion.copy(_q2.copy(above).conjugate().multiply(e.now)).normalize(); e.q.copy(e.bone.quaternion);
    }
  }
  /** Leaves the bones to the animation again. */
  dispose() { this._gone = true; for (const e of this.bones) e.bone.quaternion.copy(e.animated); }
}

// ================================================================ ropes
const ROPE = {...SHARED, gust: .3, stiff: .1, from: null, to: null, length: null, radius: .015, material: null, carry: null, load: 10, parts: null, sides: 7};

export class Rope extends Mesh {
  /**
   * A mesh of its own: scene.add(rope). from, to: an Object3D (a hook, a hand) or a place of the world; without `to` its end is free. length (m): without it, the way from one to the other.
   * carry: an Object3D that hangs on its end; its origin is where the rope holds it, its own y is up along the rope. load: how many times as heavy as the rope it is.
   */
  constructor(options = {}) {
    const o = known(options, ROPE, 'Rope'); super(new BufferGeometry(), o.material ?? new MeshStandardMaterial({color: 0x8a6f4d, roughness: .95})); const end = (v, what) => v?.isObject3D ? v : vector(v, what); if (!o.from) fail('ROPE_END', 'from is missing: an Object3D or a place [x, y, z]'); this.from = end(o.from, 'from'); this.to = o.to ? end(o.to, 'to') : null; if (o.carry && !o.carry.isObject3D) fail('ROPE_END', 'carry is not an Object3D'); if (o.carry && o.to) fail('ROPE_END', 'carry hangs on the free end; a rope that is held at both ends has none'); this.carry = o.carry;
    const a = this._end(this.from, V()), b = this.to && this._end(this.to, V()), apart = b ? a.distanceTo(b) : 0; if (o.length === null && !b) fail('ROPE_END', 'length is missing (m)'); this.length = number(o.length ?? apart, 'length', 1e-3); this.radius = number(o.radius, 'radius', 1e-4); const parts = this.parts = number(o.parts ?? Math.min(80, Math.max(8, Math.round(this.length / .1))), 'parts', 2, 2000), sides = this.sides = number(o.sides, 'sides', 3, 32); this.name = 'rope'; this.frustumCulled = true;
    const h = this.hanging = new Hanging(); h._begin(o, this); h._things([], this); const near = this.length / parts, links = []; for (let i = 0; i < parts; i++) links.push([i, i + 1, near, 0]); const bend = .15 * number(o.stiff, 'stiff', 0, 1); if (bend > 0) for (let i = 0; i + 2 <= parts; i++) links.push([i, i + 2, 2 * near, bent(bend, near)]); for (let n = Math.min(8, Math.ceil(parts / 6)); n-- > 0;) { for (let i = parts; i-- > 0;) links.push([i, i + 1, near, 0]); if (n) for (let i = 0; i < parts; i++) links.push([i, i + 1, near, 0]); }   // to and fro: a taut rope is long to solve
    h._make(parts + 1, links.length, 0); const {X, N, S} = h.solve; h._tie(links); for (let i = 0; i <= parts; i++) { X[4 * i + IM] = 1; if (i) { N[i * POINT + FAR] = i * near; N[i * POINT + ANCHOR] = 0; } } X[IM] = 0; if (b) { X[4 * parts + IM] = 0; N[parts * POINT + FAR] = 0; } else if (o.carry) X[4 * parts + IM] = 1 / (1 + number(o.load, 'load', 0) * parts); S[RADIUS] = this.radius; S[AIR] = .25; S[WEIGHT] = 1; S[GRIP] = .5; S[RUB] = .08;
    // Hanging already: a free end straight down, between two ends a bow of about the right length.
    h._lay = (X, p, i) => { this._end(this.from, _a); if (!this.to) { _a.y -= Math.sign(h.gravity || 1) * i * near; } else { this._end(this.to, _b); const d = _a.distanceTo(_b), t = i / parts, sag = Math.sqrt(Math.max(0, 3 / 8 * d * (this.length - d))) || 0; _a.lerp(_b, t); _a.y -= 4 * Math.min(sag, this.length / 2) * t * (1 - t); } _a.toArray(X, p); };
    h._gather = () => { this._end(this.from, _d); const now = new Matrix4().setPosition(_d); h._jump(h._last, now); h._last = now; _d.toArray(h.solve.N, GOAL); if (this.to) this._end(this.to, _d).toArray(h.solve.N, parts * POINT + GOAL); }; h._write = () => this._write();
    const g = this.geometry, count = (parts + 1) * (sides + 1), uv = new Float32Array(2 * count), index = []; for (let i = 0; i <= parts; i++) for (let k = 0; k <= sides; k++) { uv[2 * (i * (sides + 1) + k)] = k / sides; uv[2 * (i * (sides + 1) + k) + 1] = i * near; if (i < parts && k < sides) { const p = i * (sides + 1) + k, q = p + sides + 1; index.push(p, p + 1, q, p + 1, q + 1, q); } } g.setIndex(index); g.setAttribute('position', new BufferAttribute(new Float32Array(3 * count), 3).setUsage(DynamicDrawUsage)); g.setAttribute('normal', new BufferAttribute(new Float32Array(3 * count), 3).setUsage(DynamicDrawUsage)); g.setAttribute('uv', new BufferAttribute(uv, 2)); g.boundingSphere = new Sphere(); SOFT.add(this); h._hook(this); if (o.carry) h._hook(o.carry);
  }
  /** Lies or hangs still: it costs nothing until something stirs it. */
  get still() { return this.hanging.still; }
  get wind() { return this.hanging.wind; }
  set wind(v) { this.hanging.wind = vector(v, 'wind'); }
  _end(e, out) { if (!e.isObject3D) return out.copy(e); e.updateWorldMatrix(true, false); return out.setFromMatrixPosition(e.matrixWorld); }
  update(seconds) { this.updateWorldMatrix(true, false); this.hanging.update(seconds); return this; }
  show() { this.hanging.show(); return this; }
  reset() { this.hanging.reset(); return this; }
  push(at, speed, radius) { this.hanging.push(at, speed, radius); return this; }
  positionOf(i, target) { return this.hanging.positionOf(i, target); }
  /** Lets go: release() of the end that hangs on something (`to`, or else `from`), release('from') or release('to'). */
  release(end = this.to ? 'to' : 'from') { if (end !== 'from' && end !== 'to' || !this.to && end === 'to') fail('ROPE_END', `release('${end}'): ${this.to ? "'from' or 'to'" : "only 'from' is held"}`); const h = this.hanging; h._ready(); const {X, N} = h.solve, {parts} = this; X[(end === 'to' ? parts : 0) * 4 + IM] = 1; const other = end === 'from' && X[4 * parts + IM] === 0; for (let i = 0; i <= parts; i++) { const o = i * POINT; if (end === 'from') { N[o + FAR] = other && i < parts ? (parts - i) * this.length / parts : 0; N[o + ANCHOR] = parts; } else if (i === parts && X[IM] === 0) { N[o + FAR] = this.length; N[o + ANCHOR] = 0; } } return this; }
  _write() {
    const {X} = this.hanging.solve, {parts, sides, radius} = this, P = this.geometry.attributes.position, R = this.geometry.attributes.normal, back = _m.copy(this.matrixWorld).invert(), at = i => _a.fromArray(X, 4 * i); const way = V(), side = V(), other = V(), here = V();
    for (let i = 0; i <= parts; i++) { way.copy(at(Math.min(parts, i + 1))).sub(_b.fromArray(X, 4 * Math.max(0, i - 1))).normalize(); if (way.lengthSq() < .5) way.set(0, -1, 0); if (i === 0) side.set(1, 0, 0); side.addScaledVector(way, -side.dot(way)); if (side.lengthSq() < 1e-4) side.set(0, 0, 1).addScaledVector(way, -way.z); side.normalize(); other.crossVectors(way, side); here.copy(at(i)); for (let k = 0; k <= sides; k++) { const t = 2 * Math.PI * k / sides, n = i * (sides + 1) + k; _c.copy(side).multiplyScalar(Math.cos(t)).addScaledVector(other, Math.sin(t)); _d.copy(here).addScaledVector(_c, radius).applyMatrix4(back); P.setXYZ(n, _d.x, _d.y, _d.z); _c.transformDirection(back); R.setXYZ(n, _c.x, _c.y, _c.z); } }
    P.needsUpdate = R.needsUpdate = true; this.hanging._sphere(this.geometry.boundingSphere, back); const {carry} = this; if (!carry) return; way.copy(at(parts - 1)).sub(_b.fromArray(X, 4 * parts)).normalize(); const parent = carry.parent; if (parent) parent.updateWorldMatrix(true, false); carry.getWorldQuaternion(_q); _c.set(0, 1, 0).applyQuaternion(_q); _q.premultiply(_q2.setFromUnitVectors(_c, way)); if (parent) { parent.matrixWorld.decompose(_c, _q2, _s); _q.premultiply(_q2.conjugate()); } carry.quaternion.copy(_q); carry.position.copy(_b); if (parent) carry.position.applyMatrix4(_m.copy(parent.matrixWorld).invert());
  }
  dispose() { this.hanging._gone = true; SOFT.delete(this); this.geometry.dispose(); }
}
