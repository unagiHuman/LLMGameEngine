// Things that break: a crate, a wall, a pane of glass, a vase falls to pieces where it is hit, and the pieces tumble, pile up and lie still.
//
//   import {Breakable} from '../js/engine/fracture.js';
//   const crate = new Breakable(mesh, {level: scene, like: 'wood'});             // mesh: any Mesh or group, as it stands in the scene; level: what the pieces fall on; and/or ground: 0
//   crate.break({at: hit.point, push: direction.multiplyScalar(6)});             // m/s; without anything it falls to pieces where it stands
//   wall.break({at: hit.point, push, reach: .6});                                // only what is that near (m) comes out, and what then has nothing to stand on
//   each frame: crate.update(seconds); wall.update(seconds);
//   Breakable.of(hit.object)?.break(...)                                         // from what a Raycaster found
//
// The pieces are made when the Breakable is made, once for all things of the same geometry and size. A broken thing is drawn in one call, with its own material.
// Plain three.js, no physics engine: the same in a browser. Docs: spec/js-fracture-v1.md.
import {Bone, Box3, BufferAttribute, BufferGeometry, Matrix4, Quaternion, Skeleton, SkinnedMesh, Sphere, Vector3} from 'three';
import {cut, dice, frameOf, look, meshesOf, seedsOf, solidOf, triangles} from './fracture-cut.js';
import {BODY, Q as TURN, V as SPEED, W as SPIN, IM, IL, BOX, FLOOR, RADIUS, CALM, WAS, HIT, STATE, POINTS, PLANES, AGE, HITAT, GONE, AWAKE, ASLEEP, HELD, MOST, TRIANGLE, STEP, FractureSolve} from './fracture-solve.js';
import {Near} from './ragdoll.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity) => typeof v === 'number' && !Number.isNaN(v) && v >= least ? v : fail('FRACTURE_NUMBER', `${what} is ${v}${typeof v === 'number' && v < least ? `, less than ${least}` : ', not a number'}`);
const vector = (v, what) => Array.isArray(v) && v.length === 3 && v.every(Number.isFinite) ? new Vector3().fromArray(v) : v && [v.x, v.y, v.z].every(Number.isFinite) ? new Vector3(v.x, v.y, v.z) : fail('FRACTURE_VECTOR', `${what} needs [x, y, z] or a Vector3`);
const known = (given, defaults, what) => { for (const k in given) if (!(k in defaults)) fail('FRACTURE_SETTING', `${what} has no '${k}'. It has ${Object.keys(defaults).join(', ')}`); return {...defaults, ...given}; };
const V = () => new Vector3(), _a = V(), _b = V(), _c = V(), _m = new Matrix4(), _q = new Quaternion(), ONE = new Vector3(1, 1, 1), HIDDEN = new Matrix4().makeScale(0, 0, 0), topOf = o => { while (o.parent) o = o.parent; return o; };

/** How things break. pieces: how many; long: so many times longer than wide, along the longest side; round: cracks run from where it is hit; fixed: what holds the rest of it. */
export const kinds = {stone: {pieces: 24, long: 1, round: false, fixed: 'bottom'}, wood: {pieces: 20, long: 5, round: false, fixed: 'bottom'}, glass: {pieces: 44, long: 1, round: true, fixed: 'edges'}};
const LIKE = {metal: 'stone', brick: 'stone', concrete: 'stone', ice: 'glass'};

// ================================================================ the pieces
/** 26 directions: which points of a piece stick out. */
const WAYS = []; for (let x = -1; x < 2; x++) for (let y = -1; y < 2; y++) for (let z = -1; z < 2; z++) if (x || y || z) WAYS.push(new Vector3(x, y, z).normalize());
/** Everything of a broken thing that does not depend on where it is: one geometry, and of each piece its middle, weight, points, planes, neighbours. */
function planOf(solid, kind, count, seed, at) {
  const {size, lo, hi, kinds: attributes, width, materials} = solid, random = dice(seed), across = new Vector3(1, 1, 1), sides = ['x', 'y', 'z'].sort((a, b) => size[b] - size[a]); if (kind.long > 1) across[sides[0]] = 1 / kind.long;
  let seeds; if (kind.round && size[sides[2]] < .3 * size[sides[1]]) {
    // Rays and rings round the blow, closer the nearer they are.
    const [u, v, w] = sides, mid = at ?? lo.clone().add(hi).multiplyScalar(.5), far = Math.hypot(size[u], size[v]), rays = 7 + Math.floor(random() * 3), rings = Math.max(2, Math.round(count / rays)); seeds = [];
    for (let r = 0; r < rings; r++) for (let k = 0; k < rays; k++) { const angle = (k + .5 * (r % 2) + .5 * random()) / rays * 2 * Math.PI, away = far * .85 * ((r + .35 + .45 * random()) / rings) ** 2.2, p = V(); p[u] = mid[u] + away * Math.cos(angle); p[v] = mid[v] + away * Math.sin(angle); p[w] = (lo[w] + hi[w]) / 2; if (p[u] > lo[u] && p[u] < hi[u] && p[v] > lo[v] && p[v] < hi[v]) seeds.push(p); }
    while (seeds.length < 3) { const p = V(); for (const k of sides) p[k] = lo[k] + size[k] * random(); seeds.push(p); }
  } else seeds = seedsOf(solid, count, random, across);
  const cells = cut(solid, seeds, across), pieces = [], groups = materials.map(() => []), inner = []; cells.forEach((cell, n) => { const own = {n, cell, list: cell.faces.map(f => triangles(cell.at, f))}; pieces.push(own); cell.faces.forEach((f, i) => { if (own.list[i].length) (f.mat < 0 ? inner : groups[f.mat]).push([own, f, own.list[i]]); }); });
  let corners = 0; for (const p of pieces) for (const l of p.list) corners += l.length; const position = new Float32Array(3 * corners), index = new Uint16Array(4 * corners), weight = new Float32Array(4 * corners), data = new Float32Array(width * corners), ranges = []; let c = 0;
  for (const [mat, list] of [...groups.entries(), [-1, inner]]) { const from = c; for (const [{n, cell}, f, l] of list) for (const i of l) { const x = cell.at[3 * i], y = cell.at[3 * i + 1], z = cell.at[3 * i + 2]; position[3 * c] = x; position[3 * c + 1] = y; position[3 * c + 2] = z; index[4 * c] = n; weight[4 * c] = 1; look(solid, f, x, y, z, data, c * width); c++; } if (c > from) ranges.push({start: from, count: c - from, mat}); }
  const attrs = {position: new BufferAttribute(position, 3), skinIndex: new BufferAttribute(index, 4), skinWeight: new BufferAttribute(weight, 4)}; let w = 0; for (const {name, size: s} of attributes) { const a = new Float32Array(s * corners); for (let i = 0; i < corners; i++) for (let k = 0; k < s; k++) a[s * i + k] = data[width * i + w + k]; attrs[name] = new BufferAttribute(a, s); w += s; }
  // Weight, middle and inertia: the sum over the tetrahedra from the origin to each triangle.
  let all = 0; for (const p of pieces) {
    const {cell} = p; let volume = 0; const mid = V(), s = [0, 0, 0, 0, 0, 0], from = _c.fromArray(cell.at).clone(), points = []; for (let i = 0; i < cell.at.length; i += 3) points.push(V().fromArray(cell.at, i));
    for (const l of p.list) for (let k = 0; k < l.length; k += 3) { const a = points[l[k]].clone().sub(from), b = points[l[k + 1]].clone().sub(from), d = points[l[k + 2]].clone().sub(from), v = a.dot(_a.crossVectors(b, d)) / 6, sum = a.clone().add(b).add(d); volume += v; mid.addScaledVector(sum, v / 4); const pair = (i, j) => (a[i] * a[j] + b[i] * b[j] + d[i] * d[j] + sum[i] * sum[j]) * v / 20; s[0] += pair('x', 'x'); s[1] += pair('y', 'y'); s[2] += pair('z', 'z'); s[3] += pair('x', 'y'); s[4] += pair('x', 'z'); s[5] += pair('y', 'z'); }
    const box = new Box3().setFromPoints(points), e = box.getSize(V()), least = Math.max(e.x, e.y, e.z) * .02, whole = Math.max(e.x, least) * Math.max(e.y, least) * Math.max(e.z, least); if (volume > whole * 1e-4) { mid.divideScalar(volume); const {x, y, z} = mid; s[0] -= volume * x * x; s[1] -= volume * y * y; s[2] -= volume * z * z; s[3] -= volume * x * y; s[4] -= volume * x * z; s[5] -= volume * y * z; mid.add(from); } else { volume = whole * .1; box.getCenter(mid); s.splice(0, 6, volume * e.x * e.x / 12, volume * e.y * e.y / 12, volume * e.z * e.z / 12, 0, 0, 0); }
    p.volume = volume; p.mid = mid; p.box = box; all += volume; const o = points.map(q => q.clone().sub(mid)); p.radius = Math.max(...o.map(q => q.length())); const thin = volume * p.radius * p.radius * .004;   // a splinter does not spin as fast as it might
    p.inertia = inverse(s[1] + s[2] + thin, s[0] + s[2] + thin, s[0] + s[1] + thin, -s[3], -s[4], -s[5]);
    // Planes: those of its faces, the large ones first, pushed out until all of it is behind them; with too many of them a few, and a box, so that it is closed.
    const planes = []; const plane = n => { if (planes.length >= MOST || planes.some(q => q.n.dot(n) > .985)) return; let d = -Infinity; for (const q of o) d = Math.max(d, q.dot(n)); planes.push({n: n.clone(), d}); }; const wide = cell.faces.map((f, i) => { let a = 0; const l = p.list[i]; for (let k = 0; k < l.length; k += 3) a += _a.subVectors(points[l[k + 1]], points[l[k]]).cross(_b.subVectors(points[l[k + 2]], points[l[k]])).length(); return {n: f.n, a}; }).sort((a, b) => b.a - a.a);
    let enough = true; for (const {n} of wide) if (planes.length < MOST - 6) plane(n); else { enough = planes.some(q => q.n.dot(n) > .985); if (!enough) break; } if (!enough) for (const k of [0, 1, 2]) for (const f of [1, -1]) plane(_c.set(0, 0, 0).setComponent(k, f)); p.planes = planes;
    const kept = new Set(), best = n => { let i = 0, d = -Infinity; o.forEach((q, k) => { const v = q.dot(n); if (v > d + 1e-9) { d = v; i = k; } }); return i; }; const near = i => [...kept].some(k => o[k].distanceToSquared(o[i]) < (p.radius * .06) ** 2); for (const n of [...WAYS.filter((_, i) => i % 2 === 0), ...WAYS.filter((_, i) => i % 2)]) { if (kept.size >= MOST) break; const i = best(n); if (!kept.has(i) && !near(i)) kept.add(i); }
    p.points = [...kept].map(i => o[i]);
  }
  // Neighbours: two pieces with a cut face between them.
  const of = new Map(); for (const p of pieces) (of.get(p.cell.seed) ?? of.set(p.cell.seed, []).get(p.cell.seed)).push(p); const gap = .001 * Math.max(size.x, size.y, size.z); for (const p of pieces) { p.next = new Set(); for (const f of p.cell.faces) if (f.to !== undefined) { const box = new Box3(); for (const i of f.e) box.expandByPoint(_a.fromArray(p.cell.at, 3 * i)); box.expandByScalar(gap); for (const q of of.get(f.to) ?? []) if (q.box.intersectsBox(box)) p.next.add(q.n); } }
  const mean = all / pieces.length; return {attrs, ranges, materials: solid.materials, lo, hi, size, sides, inverses: pieces.map(p => new Matrix4().makeTranslation(-p.mid.x, -p.mid.y, -p.mid.z)), pieces: pieces.map(({n, mid, volume, inertia, planes, points, radius, next, box}) => ({n, mid, box, mass: Math.max(volume, mean * .02), inertia: inertia.map(i => i * volume / Math.max(volume, mean * .02)), planes, points, radius, next: [...next]}))};
}
/** Of a symmetric matrix: xx, yy, zz, xy, xz, yz. */
function inverse(a, b, c, d, e, f) { const A = b * c - f * f, B = e * f - d * c, C = d * f - b * e, det = a * A + d * B + e * C; return [A / det, (a * c - e * e) / det, (a * b - d * d) / det, B / det, C / det, (d * e - a * f) / det]; }
const plans = new WeakMap(), solids = new WeakMap();
function keep(map, object, key, make) { const g = meshesOf(object)[0].geometry; let own = map.get(g); if (!own) map.set(g, own = new Map()); if (!own.has(key)) own.set(key, make()); return own.get(key); }

// ================================================================ all loose pieces of a scene
/** The numbers: in the exe they belong to C#. */
class Pool {
  constructor() { this.native = globalThis.__engineFractures?.create() ?? null; this.own = this.native ? null : new FractureSolve(); this.bodies = 0; this.B = this.G = this.H = new Float64Array(0); this.most = 0; }
  room(n) { this.most = n; if (this.native) { const {B, G, H} = this.native.room(n); this.B = B; this.G = G; this.H = H; } else { this.own.room(n); this.B = this.own.B; this.G = this.own.G; this.H = this.own.H; } for (let i = 0; i < this.bodies; i++) if (this.B[i * BODY + STATE] !== GONE) this.place(i, 0); }
  place(i, span) { (this.native ?? this.own).place(i, span); }
  wake(o) { (this.native ?? this.own).wake(o); }
  triangles(n) { return (this.native ?? this.own).triangles(n); }
  swift(far) { if (this.native) this.native.swift(far); else this.own.swift = far; }
  blocks() { (this.native ?? this.own).blocks(); }
  run(steps) { if (this.native) this.native.run(steps, this.bodies); else { this.own.bodies = this.bodies; this.own.run(steps); } }
  pace(o) { const {B} = this; return Math.sqrt(B[o + SPEED] ** 2 + B[o + SPEED + 1] ** 2 + B[o + SPEED + 2] ** 2) + Math.sqrt(B[o + SPIN] ** 2 + B[o + SPIN + 1] ** 2 + B[o + SPIN + 2] ** 2) * B[o + RADIUS]; }
}
class Rubble {
  constructor(top) { this.top = top; this.solve = new Pool(); this.things = new Set(); this.round = 0; this.free = []; this.near = new Near([], null, null); this.rest = 0; this.owner = []; this.moving = false; }
  slot() { if (this.free.length) return this.free.pop(); const i = this.solve.bodies; if (i >= this.solve.most) this.solve.room(Math.max(64, 2 * i)); this.solve.bodies = i + 1; return i; }
  source(level) { if (level === null) return; for (const o of Array.isArray(level) ? level : [level]) { if (!o?.isObject3D) fail('FRACTURE_LEVEL', 'level needs an Object3D (a mesh, a group, the scene) or a list of them'); if (!this.near.sources.includes(o)) { this.near.sources.push(o); this.near.box.makeEmpty(); } } }
  /** Sleepers near that box wake. */
  stir(box) { const {B, bodies} = this.solve; for (let o = 0; o < bodies * BODY; o += BODY) if (B[o + STATE] === ASLEEP && !(B[o + BOX] > box.max.x || B[o + BOX + 3] < box.min.x || B[o + BOX + 1] > box.max.y || B[o + BOX + 4] < box.min.y || B[o + BOX + 2] > box.max.z || B[o + BOX + 5] < box.min.z)) this.solve.wake(o); }
  step(seconds) {
    const all = Math.min(this.rest + seconds, .1), steps = Math.floor(all / STEP + 1e-6); this.rest = Math.max(0, all - steps * STEP); if (!steps || !this.owner.length) return; const {solve, near} = this;
    // Something of the level that moves, comes or goes wakes what lies there.
    const from = new Map(); for (const [o, was] of near.moved) { const now = shown(o); if (was) o.updateWorldMatrix(true, false); if (was ? now && o.matrixWorld.equals(was) : !now) continue; if (was && now && !o.isInstancedMesh) from.set(o, was.clone().multiply(_m.copy(o.matrixWorld).invert())); const box = o.geometry?.boundingBox; if (box && !o.isInstancedMesh) { if (was) this.stir(_box.copy(box).applyMatrix4(was).expandByScalar(.03)); if (now) this.stir(_box.copy(box).applyMatrix4(o.matrixWorld).expandByScalar(.03)); } else if (o.isInstancedMesh) this.stir(near.box); }
    const {bodies} = solve; let B = solve.B, awake = 0; _box.makeEmpty(); for (let i = 0; i < bodies; i++) { const o = i * BODY; if (B[o + STATE] !== AWAKE) continue; awake++; const r = B[o + RADIUS] + .05 + solve.pace(o) * steps * STEP; _box.expandByPoint(_a.set(B[o] - r, B[o + 1] - r, B[o + 2] - r)).expandByPoint(_a.set(B[o] + r, B[o + 1] + r, B[o + 2] + r)); const g = this.owner[i].ground; if (typeof g === 'function') { const x = B[o], z = B[o + 2], e = Math.max(.02, B[o + RADIUS] * .7), h = g(x, z); if (Number.isFinite(h)) { _a.set(g(x - e, z) - g(x + e, z), 2 * e, g(x, z - e) - g(x, z + e)).normalize(); if (!Number.isFinite(_a.x + _a.z)) _a.set(0, 1, 0); _a.toArray(B, o + FLOOR); B[o + FLOOR + 3] = _a.x * x + _a.y * h + _a.z * z; } else B.fill(0, o + FLOOR, o + FLOOR + 4); } }
    if (!awake) return; const span = steps * STEP; if (near.sources.length && (near.look(_box) || this.moving)) { let swift = 0; this.moving = from.size > 0; const T = solve.triangles(near.list.length); near.list.forEach((t, i) => { const o = i * TRIANGLE; t.a.toArray(T, o); t.b.toArray(T, o + 3); t.c.toArray(T, o + 6); t.n.toArray(T, o + 9); T[o + 12] = T[o + 13] = T[o + 14] = 0;
      // What moves begins where it was, and gets to where it is within these steps.
      const last = from.get(t.of); if (last) { _c.copy(t.a).add(t.b).add(t.c).divideScalar(3); _a.copy(_c).applyMatrix4(last).sub(_c); const far = _a.length(); if (far > 1e-9 && far < 30 * span) { for (let k = 0; k < 9; k++) T[o + k] += _a.getComponent(k % 3); _a.multiplyScalar(-1 / span).toArray(T, o + 12); swift = Math.max(swift, far); } } }); solve.blocks(); solve.swift(swift); }
    solve.run(steps); B = solve.B; for (const t of this.things) t._take(B);
  }
}
const shown = o => { for (; o; o = o.parent) if (!o.visible) return false; return true; }, _box = new Box3(), rubbles = new WeakMap(), owners = new WeakMap();

const OPTIONS = {like: null, pieces: null, level: null, ground: null, inside: null, fixed: null, thick: null, seed: 1, stays: Infinity, onland: null}, BREAK = {at: null, push: null, reach: Infinity};

export class Breakable {
  /** The thing it was made of, from a mesh of it: whole, or its pieces. */
  static of(object) { for (let o = object; o; o = o.parent) { const b = owners.get(o); if (b) return b; } return null; }
  /**
   * @param object a Mesh, or a group of them; it stands in the scene with the size it will have.
   * @param options level: what the pieces fall on, Object3Ds; and/or ground: a height or (x, z) => height. like: 'stone', 'wood', 'glass' (else userData.surface). inside: the material of the cut faces.
   * fixed: what holds the rest when only a part comes out: 'bottom', 'edges' or p => true for the places (Vector3, in the world) that hold. stays (s): then the pieces vanish. onland({point, speed}): a piece hits something.
   */
  constructor(object, options = {}) {
    const o = known(options, OPTIONS, 'Breakable'); if (!object?.isObject3D) fail('FRACTURE_MESH', 'it needs a Mesh or a group of them'); let surface = null; object.traverse(m => { surface ??= m.userData.surface; }); for (let p = object.parent; p && surface === null; p = p.parent) surface = p.userData.surface ?? null;
    const like = o.like ?? LIKE[surface] ?? (kinds[surface] ? surface : 'stone'); this.kind = typeof like === 'object' ? known(like, kinds.stone, 'like') : Object.hasOwn(kinds, like) ? kinds[like] : fail('FRACTURE_KIND', `like: there is no '${like}'. There are ${Object.keys(kinds).join(', ')}`); this.object = object; this.count = number(o.pieces ?? this.kind.pieces, 'pieces', 2); if (this.count > 200) fail('FRACTURE_NUMBER', `pieces is ${this.count}, more than 200`); this.seed = number(o.seed, 'seed'); this.inside = o.inside; this.fixed = o.fixed ?? this.kind.fixed; this.stays = number(o.stays, 'stays', 0); this.onland = o.onland; this.ground = o.ground; this.level = o.level; this.thick = o.thick === null ? null : number(o.thick, 'thick', 1e-5);
    if (o.ground !== null && typeof o.ground !== 'function') number(o.ground, 'ground'); if (o.level === null && o.ground === null) fail('FRACTURE_LEVEL', 'the pieces would fall for ever: give level (the meshes to fall on) or ground (a height, or (x, z) => height)'); if (typeof this.fixed !== 'function' && !['bottom', 'edges'].includes(this.fixed)) fail('FRACTURE_SETTING', `fixed is ${this.fixed}: 'bottom', 'edges' or a function`);
    const frame = frameOf(object).clone().invert(), key = meshesOf(object).map(m => { const p = m.geometry.attributes.position; return `${m.geometry.id} ${p.version} ${m.geometry.index?.version} ${_m.multiplyMatrices(frame, m.matrixWorld).elements.map(e => e.toFixed(4))} ${[m.material].flat().map(x => x.id)}`; }).join() + this.thick;
    this._solid = keep(solids, object, key, () => solidOf(object, this.thick)); this._key = `${key} ${this.count} ${this.seed} ${JSON.stringify(this.kind)}`; this.plan = keep(plans, object, this._key, () => planOf(this._solid, this.kind, this.count, this.seed, null));
    this.state = 'whole'; this._last = null; this._older = null; this._seconds = 0; this._asked = -1; this._rubble = null; this._slots = []; this._bones = []; this._out = []; this.mesh = null; owners.set(object, this); this._draw(); this._ready();
  }
  get broken() { return this.state !== 'whole'; }
  /** Nothing of it moves. */
  get still() { const B = this._rubble?.solve.B; return !this._slots.some(s => s >= 0 && B[s * BODY + STATE] === AWAKE); }
  /** Where the pieces are: {position, held}. */
  get pieces() { const B = this._rubble?.solve.B; return this._slots.flatMap(s => s < 0 ? [] : [{position: V().fromArray(B, s * BODY), held: B[s * BODY + STATE] === HELD}]); }

  /** The mesh of the pieces: one bone for each. */
  _draw() {
    const {plan} = this, first = meshesOf(this.object)[0], g = new BufferGeometry(); for (const n in plan.attrs) g.setAttribute(n, plan.attrs[n]); const list = plan.ranges.map(r => r.mat < 0 ? this.inside ?? plan.materials[0] : plan.materials[r.mat]), one = list.every(m => m === list[0]); if (!one) plan.ranges.forEach((r, i) => g.addGroup(r.start, r.count, i));
    const bones = plan.pieces.map(() => { const b = new Bone(); b.matrixAutoUpdate = b.matrixWorldAutoUpdate = false; return b; }), skeleton = new Skeleton(bones, plan.inverses), mesh = new SkinnedMesh(g, one ? list[0] : list), update = skeleton.update; let done = -1; this._drawn = 0; skeleton.update = () => { if (done === this._drawn) return; done = this._drawn; update.call(skeleton); };
    mesh.bind(skeleton, new Matrix4()); mesh.name = `${this.object.name || first.name || 'thing'} in pieces`; mesh.castShadow = first.castShadow; mesh.receiveShadow = first.receiveShadow; mesh.renderOrder = first.renderOrder; mesh.layers.mask = first.layers.mask; mesh.customDepthMaterial = first.customDepthMaterial; mesh.customDistanceMaterial = first.customDistanceMaterial; mesh.boundingSphere = new Sphere(); mesh.boundingBox = new Box3(); mesh.computeBoundingSphere = mesh.computeBoundingBox = () => {}; mesh.userData = {ragdoll: undefined, surface: first.userData.surface}; delete mesh.userData.ragdoll; if (mesh.userData.surface === undefined) delete mesh.userData.surface; this._drop(); this.mesh = mesh; this._bones = bones; owners.set(mesh, this);
  }
  /** Draws nothing, once: so its shaders and buffers are there when it breaks. */
  _ready() { const {mesh} = this; if (!this.object.parent) return; mesh.geometry.setDrawRange(0, 0); mesh.frustumCulled = false; mesh.raycast = () => {}; this.object.parent.add(mesh); let drawn = false; mesh.onAfterRender = () => { drawn = true; }; this._warm = () => { if (!drawn) return; this._warm = null; if (!this.broken) mesh.removeFromParent(); }; }
  _drop() { if (this.mesh) { this.mesh.removeFromParent(); this.mesh.geometry.dispose(); this.mesh.skeleton.dispose(); owners.delete(this.mesh); this.mesh = null; } }

  /** Breaks it. at: where it is hit, push: which way and how fast (m/s) the pieces there fly, reach (m): only so much of it. On what is broken already: hits the pieces. */
  break(options = {}) {
    const o = known(options, BREAK, 'break()'), at = o.at && vector(o.at, 'at'), push = o.push && vector(o.push, 'push'), reach = number(o.reach, 'reach', 0); if (reach < Infinity && !at) fail('FRACTURE_SETTING', 'break({reach}) needs at as well: the middle of the hole');
    if (this.state === 'whole') this._apart(at); const {B} = this._rubble.solve, {plan} = this, mid = at ?? _c.copy(plan.lo).add(plan.hi).multiplyScalar(.5).applyMatrix4(this._frame).clone(), random = this._random, wide = Math.min(reach, plan.size.length() * .5) * .6 + 1e-6, hard = push ? push.length() : 0; let nearest = -1, least = Infinity; const hit = [];
    this._slots.forEach((s, i) => { if (s < 0) return; const b = s * BODY, d = this._distance(i, mid); if (d < least) { least = d; nearest = i; } if (d < reach) hit.push(i); if (B[b + STATE] === ASLEEP && d < reach) this._rubble.solve.wake(b); }); if (!hit.length && nearest >= 0 && least < reach + .5) hit.push(nearest);
    for (const i of hit) { const b = this._slots[i] * BODY; if (B[b + STATE] === HELD) { this._loose(i); if (push) B[b + AGE] = -.25; } _a.fromArray(B, b).sub(mid); const d = _a.length(), f = 1 / (1 + (d / wide) ** 2), out = hard ? hard * .35 * f : this._out[i] ? 0 : .25; this._out[i] = true; if (d > 1e-6) _a.multiplyScalar(out / d); if (push) _a.addScaledVector(push, at ? f : 1); for (let k = 0; k < 3; k++) { B[b + SPEED + k] += _a.getComponent(k); B[b + SPIN + k] += (random() - .5) * Math.min(20, hard * f * 1.5 / Math.max(.08, plan.pieces[i].radius)); } }
    this._hold(); return this;
  }
  /** From one thing to its pieces, all of them still where they were. */
  _apart(at) {
    const top = topOf(this.object); if (!this.object.parent) fail('FRACTURE_MESH', 'it is not in the scene'); let rubble = rubbles.get(top); if (!rubble) rubbles.set(top, rubble = new Rubble(top)); this._rubble = rubble; rubble.source(this.level); const frame = this._frame = frameOf(this.object).clone();
    if (this.kind.round && at) { this.plan = planOf(this._solid, this.kind, this.count, this.seed, at.clone().applyMatrix4(_m.copy(frame).invert())); this._draw(); }   // cracks from where it was hit
    this._random = dice(this.seed + 7); frame.decompose(_a, _q, _b); const last = this._last && !this._last.equals(this.object.matrixWorld) ? this._last : this._older, back = last && this._seconds > 0 ? last.clone().multiply(_m.copy(this.object.matrixWorld).invert()) : null; let {solve} = rubble; this._out = [];
    this._slots = this.plan.pieces.map(p => {
      const s = rubble.slot(), B = solve.B, b = s * BODY; B.fill(0, b, b + BODY); rubble.owner[s] = this; _c.copy(p.mid).applyMatrix4(frame); _c.toArray(B, b); _q.toArray(B, b + TURN); if (back) { _a.copy(_c).applyMatrix4(back).sub(_c).divideScalar(-this._seconds); if (_a.length() < 60) _a.toArray(B, b + SPEED); }
      B[b + IM] = 1 / p.mass; for (let k = 0; k < 6; k++) B[b + IL + k] = p.inertia[k]; B[b + RADIUS] = p.radius; B[b + STATE] = HELD; B[b + POINTS] = s * MOST; B[b + POINTS + 1] = p.points.length; B[b + PLANES] = s * MOST; B[b + PLANES + 1] = p.planes.length; p.points.forEach((q, k) => q.toArray(solve.G, 3 * (s * MOST + k))); p.planes.forEach((q, k) => { q.n.toArray(solve.H, 4 * (s * MOST + k)); solve.H[4 * (s * MOST + k) + 3] = q.d; });
      if (typeof this.ground === 'number') { B[b + FLOOR + 1] = 1; B[b + FLOOR + 3] = this.ground; } solve.place(s, 0); return s;
    });
    const {mesh, object} = this; this._warm = null; mesh.onAfterRender = () => {}; mesh.geometry.setDrawRange(0, Infinity); mesh.frustumCulled = object.frustumCulled !== false; delete mesh.raycast; if (mesh.parent !== object.parent) object.parent.add(mesh); mesh.visible = true; mesh.updateMatrixWorld(true); object.visible = false; this.state = 'broken'; this._time = 0; this._shrink = 0; rubble.things.add(this); this._show(solve.B, true);
  }
  /** What holds the rest: from what is fixed, from neighbour to neighbour. The others fall. */
  _hold() {
    const {B} = this._rubble.solve, {plan} = this, held = i => this._slots[i] >= 0 && B[this._slots[i] * BODY + STATE] === HELD; if (!plan.pieces.some((_, i) => held(i))) return; if (!this._firm) { this._firm = plan.pieces.map(p => this._grips(p)); if (!this._firm.some(Boolean)) fail('FRACTURE_SETTING', 'fixed: no piece is at a place that holds'); }
    const firm = new Set(), go = plan.pieces.map((_, i) => i).filter(i => held(i) && this._firm[i]); for (const i of go) firm.add(i); while (go.length) for (const n of plan.pieces[go.pop()].next) if (!firm.has(n) && held(n)) { firm.add(n); go.push(n); } plan.pieces.forEach((_, i) => { if (held(i) && !firm.has(i)) this._loose(i); });
  }
  _grips(p) {
    const {plan} = this, corners = p.points.map(q => q.clone().add(p.mid)); if (typeof this.fixed === 'function') return corners.some(q => this.fixed(q.applyMatrix4(this._frame))); if (this.fixed === 'edges') return plan.sides.slice(0, 2).some(k => { const e = plan.size[k] * .01; return corners.some(q => q[k] < plan.lo[k] + e || q[k] > plan.hi[k] - e); });
    if (this._low === undefined) { let lo = Infinity, hi = -Infinity; for (const o of plan.pieces) for (const q of o.points) { const y = _a.copy(q).add(o.mid).applyMatrix4(this._frame).y; lo = Math.min(lo, y); hi = Math.max(hi, y); } this._low = lo + (hi - lo) * .02; } return corners.some(q => q.applyMatrix4(this._frame).y < this._low);
  }
  _loose(i) { const {solve} = this._rubble, b = this._slots[i] * BODY, B = solve.B; B[b + STATE] = AWAKE; B[b + AGE] = 0; B[b + CALM] = 0; for (let k = 0; k < 7; k++) B[b + WAS + k] = B[b + k]; _box.min.fromArray(B, b + BOX); _box.max.fromArray(B, b + BOX + 3); this._rubble.stir(_box); }
  /** From that place to the piece: 0 within it. */
  _distance(i, at) { const {solve} = this._rubble, s = this._slots[i], p = this.plan.pieces[i]; _q.fromArray(solve.B, s * BODY + TURN).conjugate(); _a.fromArray(solve.B, s * BODY); _b.copy(at).sub(_a).applyQuaternion(_q); let most = 0; for (const {n, d} of p.planes) most = Math.max(most, _b.dot(n) - d); return most; }

  /** Once a frame, after the game has moved everything. */
  update(seconds) {
    number(seconds, 'seconds', 0); if (this._warm) this._warm(); if (this.state === 'whole') { const m = this.object; m.updateWorldMatrix(true, false); if (!this._last) this._last = m.matrixWorld.clone(); else if (seconds > 0) { this._older ??= new Matrix4(); this._older.copy(this._last); this._last.copy(m.matrixWorld); this._seconds = seconds; } return; }
    const r = this._rubble; if (this._asked === r.round) { r.round++; r.step(seconds); } this._asked = r.round;
    this._time += seconds; if (this._time > this.stays && this._slots.length) { this._shrink = Math.min(1, this._shrink + seconds / .5); if (this._shrink >= 1) this._clear(); else this._show(r.solve.B, true); }
  }
  /** After a step of all. */
  _take(B) {
    this._show(B, false); if (!this.onland) return; let told = 0; for (const s of this._slots) if (s >= 0 && B[s * BODY + HIT] > 1 && told < 3) { told++; this.onland({point: V().fromArray(B, s * BODY + HITAT), speed: B[s * BODY + HIT]}); }
  }
  _show(B, all) {
    let any = all; const {mesh, plan} = this, k = 1 - this._shrink, box = mesh.boundingBox; if (!any) for (const s of this._slots) if (s >= 0 && (B[s * BODY + STATE] === AWAKE || B[s * BODY + CALM] > 0 && B[s * BODY + STATE] === ASLEEP)) { any = true; break; } if (!any) return; box.makeEmpty();
    this._slots.forEach((s, i) => { const o = s * BODY, r = plan.pieces[i].radius; _a.fromArray(B, o); this._bones[i].matrixWorld.compose(_a, _q.fromArray(B, o + TURN), _b.setScalar(k)); if (B[o + STATE] === ASLEEP) B[o + CALM] = 0; box.expandByPoint(_b.copy(_a).addScalar(r)).expandByPoint(_b.copy(_a).subScalar(r)); }); this._drawn++;
    mesh.updateWorldMatrix(true, false); box.applyMatrix4(_m.copy(mesh.matrixWorld).invert()); box.getBoundingSphere(mesh.boundingSphere);
  }
  _clear() { const r = this._rubble; if (!r) return; for (const s of this._slots) { const b = s * BODY, {B} = r.solve; _box.min.fromArray(B, b + BOX); _box.max.fromArray(B, b + BOX + 3); B[b + STATE] = GONE; r.stir(_box); r.free.push(s); } this._slots = []; r.things.delete(this); this.mesh.visible = false; }
  /** Whole again, where the object is now. */
  mend() { if (this.state === 'whole') return this; this._clear(); this.mesh.removeFromParent(); this.object.visible = true; this.state = 'whole'; this._last = this._older = null; this._firm = null; this._low = undefined; this._shrink = 0; return this; }
  /** Takes the pieces away; the object is left as it is. */
  dispose() { this._clear(); this._drop(); owners.delete(this.object); }
}
