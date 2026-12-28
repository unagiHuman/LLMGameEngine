// A body that falls: a skinned model goes limp from the pose it is in, tumbles over the level, lies still, and may get up again.
//
//   import {Ragdoll} from '../js/engine/ragdoll.js';
//   const doll = new Ragdoll(model, {level});                               // model: gltf.scene or its SkinnedMesh, standing; level: the meshes (or groups) it falls on
//   doll.fall({at: hit.point, push: shotDirection.multiplyScalar(3)});      // m/s; without anything it sinks down where it stands
//   each frame, after mixer.update(seconds): doll.update(seconds);
//   doll.rise(.6);                                                          // back to the animation within .6 s
//
// Nothing has to be said about the bones: which are arms, legs, knees is found from the skeleton and its skin, whatever their names are.
// Plain three.js, no physics engine: the same in a browser. Docs: spec/js-ragdoll-v1.md.
import {BufferGeometry, Box3, CapsuleGeometry, Float32BufferAttribute, Group, LineBasicMaterial, LineSegments, Matrix4, Mesh, MeshBasicMaterial, Quaternion, Sphere, Vector3} from 'three';
import {PART, V as SPEED, W as SPIN, HALF, R as RADIUS, IM, ACROSS, ALONG, A as FROM, E as TO, WAS, JOINT, PAIR, TRIANGLE, OTHER, SINCE, TIME, CALM, STILL, GROUND, HEIGHT, GRAVITY, STIFF, BOUNDS, STEP, RagdollSolve} from './ragdoll-solve.js';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const number = (v, what, least = -Infinity) => typeof v === 'number' && Number.isFinite(v) && v >= least ? v : fail('RAGDOLL_NUMBER', `${what} is ${v}${typeof v === 'number' && v < least ? `, less than ${least}` : ', not a number'}`);
const vector = (v, what) => Array.isArray(v) && v.length === 3 && v.every(Number.isFinite) ? new Vector3().fromArray(v) : v && [v.x, v.y, v.z].every(Number.isFinite) ? new Vector3(v.x, v.y, v.z) : fail('RAGDOLL_VECTOR', `${what} needs [x, y, z] or a Vector3`);
const known = (options, all, who) => { for (const k in options) if (!Object.hasOwn(all, k)) fail('RAGDOLL_SETTING', `${who} has no '${k}'. It has ${Object.keys(all).join(', ')}`); return {...all, ...options}; };
const RAD = Math.PI / 180, V = () => new Vector3(), Q = () => new Quaternion();

/** How far joints go, in degrees. ball: cone round `centre` and twist; hinge: from (straight) to (bent). */
const LIMITS = {spine: {cone: 22, twist: 14}, head: {cone: 38, twist: 40}, shoulder: {cone: 80, twist: 45}, hip: {cone: 52, twist: 25}, elbow: {hinge: [-3, 140]}, knee: {hinge: [-3, 135]}, hand: {cone: 45, twist: 15}, foot: {cone: 28, twist: 10}, other: {cone: 35, twist: 15}};

// ================================================================ from a skeleton to parts
const plans = new WeakMap();

function skinsOf(model) { const list = []; model?.traverse?.(o => { if (o.isSkinnedMesh) list.push(o); }); if (!list.length) fail('RAGDOLL_MODEL', `new Ragdoll(model, options): model needs a SkinnedMesh in it (gltf.scene)${model?.isObject3D ? '; this one has none' : ''}`); return list; }

/** What moves as one piece, its capsule and its joint, in the space of its bone. Bones are numbers here, so clones share it. */
function planOf(skins, bones, inverses, joints, without) {
  const count = bones.length, index = new Map(bones.map((b, i) => [b, i])), up = bones.map(b => { let p = b.parent; while (p && !index.has(p)) p = p.parent; return p ? index.get(p) : -1; }), kids = bones.map((_, i) => bones.map((__, k) => k).filter(k => up[k] === i)), bind = inverses.map(m => m.clone().invert()), at = bind.map(m => V().setFromMatrixPosition(m));
  // The skin: each vertex belongs to the bone that moves it most.
  const points = bones.map(() => []), v = V(); for (const skin of skins) { const g = skin.geometry.attributes, own = skin.skeleton.bones.map(b => index.get(b)), n = g.position.count, step = Math.max(1, Math.floor(n / 20000)); for (let i = 0; i < n; i += step) { let most = 0, bone = -1; for (let k = 0; k < 4; k++) { const w = g.skinWeight.getComponent(i, k); if (w > most) { most = w; bone = own[g.skinIndex.getComponent(i, k)]; } } if (bone >= 0 && !without?.(skin, i, bones[bone])) points[bone].push(v.fromBufferAttribute(g.position, i).applyMatrix4(skin.bindMatrix).clone()); } }
  const under = Array(count), all = i => under[i] ??= points[i].length + kids[i].reduce((s, k) => s + all(k), 0); let root = up.indexOf(-1); if (!all(root)) root = up.findIndex((u, i) => u < 0 && all(i)); while (points[root].length === 0 || kids[root].filter(all).length === 1 && points[root].length < .01 * all(root)) { const next = kids[root].filter(all); if (next.length !== 1) break; root = next[0]; }
  // Up as it stands now; the axis on whose two sides the bones mirror each other.
  const rise = V().set(0, 1, 0).transformDirection(new Matrix4().multiplyMatrices(bones[root].matrixWorld, inverses[root]).invert()), inside = i => { for (; i >= 0; i = up[i]) if (i === root) return true; return false; }, mine = bones.map((_, i) => i).filter(i => inside(i) && all(i)); let low = Infinity, high = -Infinity; for (const i of mine) for (const p of points[i]) { const h = p.dot(rise); low = Math.min(low, h); high = Math.max(high, h); }
  const box = new Box3(); for (const i of mine) for (const p of points[i]) box.expandByPoint(p); const size = Math.max(high - low, .6 * box.getSize(V()).length() / Math.sqrt(3), 1e-9), axes = [V().set(1, 0, 0), V().set(0, 1, 0), V().set(0, 0, 1)].filter(a => Math.abs(a.dot(rise)) < .7);
  let side = null, best = 0; for (const a of axes) { const off = i => at[i].dot(a) - at[root].dot(a); let pairs = 0, lone = 0; for (const i of mine) { const d = off(i); if (Math.abs(d) < .03 * size) continue; const mirror = at[i].clone().addScaledVector(a, -2 * d); if (mine.some(k => k !== i && off(k) * d < 0 && at[k].distanceTo(mirror) < .09 * size)) pairs++; else lone++; } const score = pairs - lone; if (score > best) { best = score; side = a; } }
  const central = i => !side || Math.abs(at[i].dot(side) - at[root].dot(side)) < .035 * size || i === root;
  const parts = [], partOf = Array(count).fill(-1), begin = (bone, parent, kind) => { parts.push({bone, parent, kind, bones: [bone], tip: null}); partOf[bone] = parts.length - 1; return parts.length - 1; }, join = (bone, part) => { parts[part].bones.push(bone); partOf[bone] = part; }, rest = (bone, part) => { for (const k of kids[bone]) { join(k, part); rest(k, part); } }, reach = i => { let far = 0; const go = k => { for (const p of points[k]) far = Math.max(far, p.distanceTo(at[i])); kids[k].forEach(go); }; go(i); return far; };
  const limbs = []; const trunk = (bone, part) => { for (const k of kids[bone]) { if (!all(k)) { join(k, part); rest(k, part); continue; } if (!central(k)) { limbs.push([k, part]); continue; } if (at[k].distanceTo(at[parts[part].bone]) >= .075 * size && reach(k) > .06 * size) trunk(k, begin(k, part, 'spine')); else { join(k, part); trunk(k, part); } } }; begin(root, -1, 'root'); trunk(root, 0);
  for (const [first, torso] of limbs) {
    const chain = [first]; for (let b = first; ;) { const next = kids[b].filter(all).sort((x, y) => reachFrom(y, b) - reachFrom(x, b))[0]; if (next === undefined) break; chain.push(next); b = next; } function reachFrom(k, b) { let far = 0; const go = q => { for (const p of points[q]) far = Math.max(far, p.distanceTo(at[b])); kids[q].forEach(go); }; go(k); return far; }
    const long = i => i + 1 < chain.length ? at[chain[i]].distanceTo(at[chain[i + 1]]) : reach(chain[i]) * .9; let start = 0; if (chain.length > 2) { let most = 0; for (let i = 0; i + 2 < chain.length; i++) { const l = long(i) + long(i + 1); if (l > most * 1.05) { most = l; start = i; } } }
    let lowest = Infinity; { const go = b => { for (const p of points[b]) lowest = Math.min(lowest, p.dot(rise)); kids[b].forEach(go); }; go(first); } const leg = lowest < low + .12 * (high - low); let part = torso; const names = leg ? ['hip', 'knee', 'foot'] : ['shoulder', 'elbow', 'hand']; let given = 0;
    if (reach(first) < .09 * size) { join(first, torso); rest(first, torso); continue; } chain.forEach((b, i) => { const n = i - start; if (n >= 0 && n < 3 && (n === 0 || reach(b) > .035 * size && at[b].distanceTo(at[parts[part].bone]) > .04 * size)) { part = begin(b, part, names[given++]); parts[part].leg = leg; } else join(b, part); }); for (const b of chain) for (const k of kids[b]) if (partOf[k] < 0) { join(k, part = partOf[b]); rest(k, part); }
  }
  // The way it looks: that of its feet.
  const front = V(); for (const p of parts) if (p.leg && p.kind !== 'hip') { const last = !parts.some(q => q.parent === parts.indexOf(p)); if (!last) continue; const middle = V(); let n = 0; for (const b of p.bones) for (const q of points[b]) if (q.dot(rise) < low + .06 * (high - low)) { middle.add(q); n++; } if (n) front.add(middle.divideScalar(n).sub(at[p.bone])); } front.addScaledVector(rise, -front.dot(rise)); if (side) front.addScaledVector(side, -front.dot(side)); const faces = front.length() > .01 * size ? front.normalize() : side ? V().crossVectors(side, rise).normalize() : null;
  const inBone = (b, d) => d.clone().transformDirection(inverses[b]), quantile = (list, k) => list.length ? list.sort((x, y) => x - y)[Math.min(list.length - 1, Math.floor(k * list.length))] : 0;
  parts.forEach((p, n) => {
    const next = parts.find(q => q.parent === n && q.kind !== 'root'), cloud = p.bones.flatMap(b => points[b]), here = at[p.bone], limb = p.leg !== undefined; if (!cloud.length) cloud.push(here.clone()); const middle = V(); for (const q of cloud) middle.add(q); middle.divideScalar(cloud.length);
    const along = limb && next ? at[next.bone].clone().sub(here) : middle.clone().sub(here); if (along.length() < 1e-9) along.copy(rise); const way = along.clone().normalize(); p.way = way; let a, b, r;
    if (limb) { // from its joint to the next one, or to its end
      const t = cloud.map(q => q.clone().sub(here).dot(way)), end = next ? along.length() : Math.max(quantile(t, .97), .02 * size); r = quantile(cloud.map(q => { const d = q.clone().sub(here); return d.addScaledVector(way, -d.dot(way)).length(); }), next ? .6 : .55); r = Math.min(Math.max(r, .012 * size), .38 * end + .008 * size); a = here.clone().addScaledVector(way, Math.min(r * .6, end * .4)); b = here.clone().addScaledVector(way, Math.max(end - (next ? r * .3 : r), end * .55));
      if (p.kind === 'foot' || p.kind === 'hand') { const d = middle.clone().sub(here); d.addScaledVector(way, -d.dot(way)); a.add(d); b.add(d); }
    } else { // the trunk: along the longest of its three directions
      const three = side ? [side, rise, V().crossVectors(side, rise).normalize()] : [V().set(1, 0, 0), V().set(0, 1, 0), V().set(0, 0, 1)], half = three.map(d => { const t = cloud.map(q => q.dot(d)); const lo = quantile(t, .06), hi = quantile(t, .94); return {d, lo, hi, half: (hi - lo) / 2}; }).sort((x, y) => y.half - x.half); r = Math.max((half[1].half + half[2].half) / 2, .015 * size); const c = V(); for (const h of half) c.addScaledVector(h.d, (h.lo + h.hi) / 2); const l = Math.max(half[0].half - r, .002 * size); a = c.clone().addScaledVector(half[0].d, -l); b = c.clone().addScaledVector(half[0].d, l);
      // Hardly any skin of its own, but a long way to the next joint (a tail): as long as that way.
      const gap = next && n > 0 ? at[next.bone].distanceTo(here) : 0; if (r + l < .3 * gap) { a = here.clone().lerp(at[next.bone], .15); b = here.clone().lerp(at[next.bone], .85); r = Math.max(r, .12 * gap); }
    }
    p.name = bones[p.bone].name; p.a = a.applyMatrix4(inverses[p.bone]); p.b = b.applyMatrix4(inverses[p.bone]); p.r = r / bind[p.bone].getMaxScaleOnAxis();
  });
  // Joints: a knee that is bent already says which way it bends; a straight one bends as those of people do.
  parts.forEach((p, n) => {
    if (p.parent < 0) return; if (p.kind === 'spine' && !parts.some(q => q.parent === n)) p.kind = 'head'; const own = joints?.[p.name] ?? {}; known(own, {cone: 0, twist: 0, hinge: 0, axis: 0}, `joints['${p.name}']`); const limit = {...(own.cone !== undefined || own.twist !== undefined ? {cone: 30, twist: 15} : LIMITS[p.kind]), ...own}, above = parts[p.parent], j = p.joint = {hinge: null, cone: 0, twist: 0};
    let either = false, axis = own.axis ? vector(own.axis, 'axis').transformDirection(bind[p.bone]) : null; const range = own.cone !== undefined ? null : limit.hinge; if (range && !axis) { axis = V().crossVectors(above.way, p.way); const bent = Math.asin(Math.min(1, axis.length())) / RAD; if (bent > 14) { axis.normalize(); j.straight = bent; } else if (p.leg && parts.filter(q => q.kind === 'hip').length > 2) { either = true; axis = side.clone(); } else if (faces) { axis.crossVectors(p.way, faces.clone().multiplyScalar(p.leg ? -1 : 1)); if (axis.length() < .3) axis = null; else axis.normalize(); } else axis = null; }
    const centre = p.way.clone(); if (faces && p.kind === 'shoulder') { const out = side.clone().multiplyScalar(Math.sign(at[p.bone].dot(side) - at[root].dot(side)) || 1); centre.copy(out).multiplyScalar(.75).addScaledVector(faces, .6).addScaledVector(rise, -.45).normalize(); } if (faces && p.kind === 'hip' && Math.abs(faces.dot(p.way)) < .5) centre.addScaledVector(faces, .75).normalize();
    if (range && axis) { const other = V().crossVectors(axis, p.way).normalize(), first = V().crossVectors(other, axis); j.hinge = [(range[0] - (j.straight ?? 0)) * RAD, (range[1] - (j.straight ?? 0)) * RAD]; if (either && !own.hinge) j.hinge = [-75 * RAD, 75 * RAD]; j.axisA = inBone(above.bone, axis); j.axisB = inBone(p.bone, axis); j.refA = inBone(above.bone, first); j.refB = inBone(p.bone, first); }
    else { const c = range ? LIMITS.other : limit; j.cone = number(c.cone, 'cone', 0) * RAD; j.twist = number(c.twist, 'twist', 0) * RAD; const other = Math.abs(p.way.x) < .7 ? V().set(1, 0, 0) : V().set(0, 1, 0); other.cross(p.way).normalize(); j.centre = inBone(above.bone, centre); j.wayA = inBone(above.bone, p.way); j.wayB = inBone(p.bone, p.way); j.refA = inBone(above.bone, other); j.refB = inBone(p.bone, other); }
  });
  if (joints) for (const name in joints) if (!parts.some(p => p.name === name && p.parent >= 0)) fail('RAGDOLL_JOINT', `joints: '${name}' is not the bone of a joint. Those are ${parts.filter(p => p.parent >= 0).map(p => p.name).join(', ')}`);
  return {parts: parts.map(({points: _, ...p}) => p), root, up, faces: faces && inBone(root, faces), order: mine};
}

/** The capsules of a figure as it is drawn, for js/engine/cloth.js: {bone, a, b, r} in the space of each bone. without(skin, vertex, bone): what does not belong to the body. */
export function capsulesOf(skins, without) {
  const bones = [], inverses = []; for (const s of skins) s.skeleton.bones.forEach((b, i) => { if (b && !bones.includes(b)) { bones.push(b); inverses.push(s.skeleton.boneInverses[i]); } }); for (const b of bones) b.updateWorldMatrix(b === bones[0], false);
  return planOf(skins, bones, inverses, null, without).parts.map(p => ({bone: p.bone, name: p.name, a: p.a, b: p.b, r: p.r}));
}
/** Cloths and ropes (js/engine/cloth.js): nobody falls on them. */
export const SOFT = new WeakSet();

// ================================================================ the level
/** The triangles of the level near the body. They are looked for again when it leaves the neighbourhood, or something there has moved. */
export class Near {
  constructor(level, ground, model, but = null) { this.but = but; this.sources = level === null ? [] : Array.isArray(level) ? level : [level]; for (const s of this.sources) if (!s?.isObject3D) fail('RAGDOLL_LEVEL', 'level needs an Object3D (a mesh, a group, the scene) or a list of them'); this.ground = ground; this.model = model; this.box = new Box3(); this.box.makeEmpty(); this.list = []; this.moved = []; }
  /** True when the triangles are other ones now. */
  look(bounds) {
    let fresh = !this.box.containsBox(bounds); if (!fresh) for (const [o, was] of this.moved) { if (was) o.updateWorldMatrix(true, false); if (was ? !o.matrixWorld.equals(was) || !seen(o) || o.isTerrain && o.version !== this._ground : o.visible) { fresh = true; break; } } if (!fresh) return false; this.box.copy(bounds).expandByScalar(1.2); this.list.length = 0; this.moved.length = 0;
    for (const s of this.sources) { s.updateWorldMatrix(true, false); this._go(s); } return true;
  }
  _go(o) {
    if (o === this.model || o.userData.ragdoll === false || SOFT.has(o)) return; if (!o.visible) { this.moved.push([o, null]); return; } if (o.isMesh && !o.isSkinnedMesh && o.userData.sight !== false && !this.but?.has(o) && o.geometry.attributes.position) { if (o.isBatchedMesh) fail('RAGDOLL_LEVEL', 'a BatchedMesh cannot be fallen on; give plain meshes or an InstancedMesh, or userData.ragdoll = false to leave it out'); const g = o.geometry; g.boundingBox ?? g.computeBoundingBox(); o.updateWorldMatrix(false, false); this.moved.push([o, o.matrixWorld.clone()]); this._of = o; if (o.isInstancedMesh) for (let i = 0; i < o.count; i++) { o.getMatrixAt(i, _m); this._take(g, _m.premultiply(o.matrixWorld)); } else this._take(g, _m.copy(o.matrixWorld)); }
    if (o.isTerrain) { o.updateWorldMatrix(false, false); this._ground = o.version; this.moved.push([o, o.matrixWorld.clone()]); this._of = o; const e = o.matrixWorld.elements, at = o.solid.at, p = _tri; o.solid.find(_local.copy(this.box).translate(_x.set(-e[12], -e[13], -e[14])), n => { for (let k = 0; k < 9; k++) p[k] = at[n * 9 + k] + e[12 + k % 3]; this._put(p); }); }
    for (const c of o.children) this._go(c);
  }
  _put(p) {
    const {min, max} = this.box; if (Math.max(p[0], p[3], p[6]) < min.x || Math.min(p[0], p[3], p[6]) > max.x || Math.max(p[1], p[4], p[7]) < min.y || Math.min(p[1], p[4], p[7]) > max.y || Math.max(p[2], p[5], p[8]) < min.z || Math.min(p[2], p[5], p[8]) > max.z) return;
    const a = V().set(p[0], p[1], p[2]), b = V().set(p[3], p[4], p[5]), c = V().set(p[6], p[7], p[8]), n = V().subVectors(b, a).cross(_x.subVectors(c, a)), l = n.length(); if (l < 1e-12) return; this.list.push({a, b, c, of: this._of, n: n.divideScalar(l), box: new Box3().setFromPoints([a, b, c])});
  }
  _take(g, m) {
    if (!_box.copy(g.boundingBox).applyMatrix4(m).intersectsBox(this.box)) return; const e = m.elements, at = g.attributes.position, index = g.index, from = Math.max(0, g.drawRange.start), to = Math.min((index ?? at).count, from + g.drawRange.count), flip = m.determinant() < 0, p = _tri;
    const parts = piecesOf(g); _local.copy(this.box).applyMatrix4(_m2.copy(m).invert()); for (let n = 0; n < parts.length; n++) { const i0 = n * PIECE; if (i0 >= to || i0 + PIECE <= from || !parts[n].intersectsBox(_local)) continue; for (let i = Math.max(i0, from); i < i0 + PIECE && i + 2 < to; i += 3) {
      for (let k = 0; k < 3; k++) { const n = index ? index.getX(i + k) : i + k, x = at.getX(n), y = at.getY(n), z = at.getZ(n), o = 3 * (flip ? 2 - k : k); p[o] = e[0] * x + e[4] * y + e[8] * z + e[12]; p[o + 1] = e[1] * x + e[5] * y + e[9] * z + e[13]; p[o + 2] = e[2] * x + e[6] * y + e[10] * z + e[14]; }
      this._put(p);
    } }
  }
}
const PIECE = 384, pieces = new WeakMap();   // corners: 128 triangles, which mostly lie together
/** The boxes round every 128 triangles of a geometry, made once. */
function piecesOf(g) {
  const at = g.attributes.position, index = g.index, stamp = `${at.version ?? at.data.version} ${index?.version} ${(index ?? at).count}`; let kept = pieces.get(g); if (kept?.stamp === stamp && kept.at === at && kept.index === index) return kept.list; const list = [], n = (index ?? at).count, v = V();
  for (let i = 0; i < n; i += PIECE) { const box = new Box3(); for (let k = i; k < Math.min(n, i + PIECE); k++) box.expandByPoint(v.fromBufferAttribute(at, index ? index.getX(k) : k)); list.push(box); } pieces.set(g, {stamp, at, index, list}); return list;
}
const seen = o => { for (; o; o = o.parent) if (!o.visible) return false; return true; }, _m = new Matrix4(), _m2 = new Matrix4(), _box = new Box3(), _local = new Box3(), _tri = new Float64Array(9), _x = V(), _y = V(), _z = V();

const _d1 = V(), _d2 = V(), _r = V();
/** The nearest places of two lines, as 0..1 of each. */
function between(p1, q1, p2, q2, out) {
  _d1.subVectors(q1, p1); _d2.subVectors(q2, p2); _r.subVectors(p1, p2); const a = _d1.lengthSq(), e = _d2.lengthSq(), f = _d2.dot(_r), c = _d1.dot(_r), b = _d1.dot(_d2), den = a * e - b * b; let s = den > 1e-12 ? Math.min(1, Math.max(0, (b * f - c * e) / den)) : .5, t = e > 1e-12 ? (b * s + f) / e : 0; if (t < 0) { t = 0; s = a > 1e-12 ? Math.min(1, Math.max(0, -c / a)) : 0; } else if (t > 1) { t = 1; s = a > 1e-12 ? Math.min(1, Math.max(0, (b - c) / a)) : 0; } out[0] = s; out[1] = t;
}

// ================================================================ all bodies that fall
/** A part, as the rest of this file sees it; the numbers that count while it falls are in the solver's array B. */
class Body { constructor() { Object.assign(this, {p: V(), q: Q(), v: V(), w: V(), half: 0, r: 0, mass: 1, a: V(), b: V()}); } ends() { _y.set(0, this.half, 0).applyQuaternion(this.q); this.a.copy(this.p).sub(_y); this.b.copy(this.p).add(_y); } }
const _qd = Q(), _qi = Q(), _n = V(), _ra = V(), _pa = V(), _pb = V();

/**
 * Everybody of one scene. The game updates its ragdolls one by one; a round begins when one comes for the second time. Then it is written down where everybody is and how fast: against that
 * each moves for itself in this round, so it does not matter who comes first, nor whether they are moved one by one (a browser) or all at once at the beginning, on several threads (the exe).
 * All at once is right as long as each gets the same seconds and nothing hits it in between; where not, its step is taken back and done again.
 */
class Crowd {
  constructor(top) { this.top = top; this.dolls = new Set(); this.round = 0; this.shots = []; this.widest = 0; }
  begin(seconds) {
    this.round++; this.shots = []; let active = 0; for (const d of this.dolls) { if (topOf(d.model) !== this.top) { if (d._ready !== null) d._undo(); this.dolls.delete(d); d._crowd = null; continue; } if (d._ready !== null) { d._undo(); d._away = true; } if (d.state === 'down') active += d.still ? 0 : 1; }
    let lying = false; for (const d of this.dolls) if (d.state === 'down' && seen(d.model)) { this.shots.push(d._rough(seconds)); lying ||= d.still; }
    if (this.shots.length) { this.sort(); const standing = []; for (const d of this.dolls) if (d.state !== 'down' && seen(d.model)) { const box = d._about(); if (this.any(box, null)) standing.push({doll: d, list: null, box, firm: true, near: true, round: 0}); } if (standing.length) { this.shots.push(...standing); this.sort(); } for (const s of this.shots) { s.near = this.any(s.box, s.doll); if (s.near && !s.list) s.list = s.doll._list(seconds); s.doll._seen = s; s.round = this.round; } if (lying) for (const {doll} of this.shots) if (doll.still && doll._disturbed(seconds)) doll._wake(); for (const s of this.shots) s.firm = s.doll.state !== 'down' || s.doll.still; }
    const native = globalThis.__engineRagdolls; if (native && active) { for (const d of this.dolls) if (d.state === 'down' && !d.still && !d._away && d.solve.queue) { d._prepare(seconds); d._ready = seconds; d.solve.queue(d._steps, true); } native.go(); }
  }
  sort() { this.shots.sort((a, b) => a.box[0] - b.box[0]); this.widest = 0; for (const {box} of this.shots) this.widest = Math.max(this.widest, box[3] - box[0]); }
  /** Calls each(shot) for all whose box touches this one, but not for `but`. Without each: whether there is one. */
  any(box, but, each) {
    const {shots} = this; let lo = 0, hi = shots.length; const from = box[0] - this.widest; while (lo < hi) { const m = lo + hi >> 1; if (shots[m].box[0] < from) lo = m + 1; else hi = m; }
    for (; lo < shots.length && shots[lo].box[0] <= box[3]; lo++) { const s = shots[lo]; if (s.doll === but || apart(s.box, 0, box)) continue; if (!each) return true; each(s); } return false;
  }
}
const crowds = new WeakMap(), topOf = o => { while (o.parent) o = o.parent; return o; }, apart = (a, i, b) => a[i] > b[3] || a[i + 3] < b[0] || a[i + 1] > b[4] || a[i + 4] < b[1] || a[i + 2] > b[5] || a[i + 5] < b[2];
/** At each update: which crowd, and is this a new round? */
function enter(doll, seconds) {
  const top = topOf(doll.model); let crowd = doll._crowd; if (crowd?.top !== top) { doll._seen = null; crowd?.dolls.delete(doll); if (doll._ready !== null) doll._undo(); crowd = crowds.get(top); if (!crowd) crowds.set(top, crowd = new Crowd(top)); crowd.dolls.add(doll); doll._crowd = crowd; doll._asked = -1; }
  doll._away = false; if (doll._asked === crowd.round) crowd.begin(seconds); doll._asked = crowd.round;
}
function advance(doll, seconds) { if (doll._ready === seconds) { doll._ready = null; return; } if (doll._ready !== null) doll._undo(); doll._prepare(seconds); if (doll.solve.queue) { doll.solve.queue(doll._steps, false); globalThis.__engineRagdolls.go(); } else doll.solve.run(doll._steps); }

const OPTIONS = {level: null, ground: null, gravity: 9.8, mass: 70, stiff: .5, joints: null}, FALL = {velocity: null, at: null, push: null};

export class Ragdoll {
  /**
   * @param model gltf.scene or whatever the SkinnedMesh is in; it stands upright now.
   * @param options level: what it falls on, Object3Ds; and/or ground: a height or (x, z) => height. stiff (s): how long the muscles still hold a little. joints: {'bone name': {cone, twist} | {hinge: [from, to]}} in degrees.
   */
  constructor(model, options = {}) {
    const o = known(options, OPTIONS, 'Ragdoll'); this.model = model; this.skins = skinsOf(model); this.gravity = number(o.gravity, 'gravity'); this.mass = number(o.mass, 'mass', .001); this.stiff = number(o.stiff, 'stiff', 0); if (o.ground !== null && typeof o.ground !== 'function') number(o.ground, 'ground'); if (o.level === null && o.ground === null) fail('RAGDOLL_LEVEL', 'it would fall for ever: give level (the meshes to fall on) or ground (a height, or (x, z) => height)');
    const bones = [], inverses = []; for (const s of this.skins) s.skeleton.bones.forEach((b, i) => { if (b && !bones.includes(b)) { bones.push(b); inverses.push(s.skeleton.boneInverses[i]); } }); this.bones = bones; model.updateWorldMatrix(true, true);
    const key = this.skins[0].geometry, kept = plans.get(key); if (kept && !o.joints && kept.count === bones.length) this.plan = kept.plan; else { this.plan = planOf(this.skins, bones, inverses, o.joints); if (!o.joints) plans.set(key, {plan: this.plan, count: bones.length}); }
    this.parts = this.plan.parts.map(p => { const b = new Body(); b.part = p; b.bone = bones[p.bone]; b.inner = p.bones.map(i => bones[i]); return b; }); this.near = new Near(o.level, o.ground, model); this.state = 'standing'; this.still = false; this.time = 0; this._rest = 0; this._last = this._older = null; this._seconds = 0; this._blend = 0; this._long = 0; this._bounds = new Box3(); this._ready = null; this._steps = 0; this._after = 0; this._crowd = null; this._asked = -1; this._away = false; this._kept = null; this._reach = 0; this._others = null; this._count = -1; this._seen = null; this._around = []; this._on = []; this.solve = null;
    this._pose = bones.map(b => ({q: b.quaternion.clone(), p: b.position.clone(), aq: b.quaternion.clone(), ap: b.position.clone()}));
  }
  /** Lying, falling or getting up: the animation does not show, or not alone. */
  get down() { return this.state !== 'standing'; }
  /** Where its hips are, in the world. */
  get position() { return this.state === 'standing' ? this.parts[0].bone.getWorldPosition(V()) : this.parts[0].p.clone(); }
  /** Lies on its back (the way it looks goes up): which clip of getting up fits. */
  get faceUp() { const f = this.plan.faces; return f ? f.clone().transformDirection(this.parts[0].bone.matrixWorld).y > 0 : true; }
  /** What was found: {bone, kind, bones} for each part. */
  get found() { return this.parts.map(b => ({bone: b.part.name, kind: b.part.kind, bones: b.inner.length, hinge: !!b.part.joint?.hinge})); }

  /** Goes limp, from this pose and with the speed it has. velocity: that of all of it (m/s), if the game knows better. at, push: the blow. */
  fall(options = {}) {
    const o = known(options, FALL, 'fall()'); if (o.at && !o.push) fail('RAGDOLL_SETTING', 'fall({at}) needs push as well: the way and the speed of the blow'); const push = o.push && vector(o.push, 'push'), blow = o.at && vector(o.at, 'at'), speed = o.velocity && vector(o.velocity, 'velocity'); if (this.state === 'down') { if (push) this.hit(blow, push); return this; } const rising = this.state === 'rising'; for (const b of this.bones) b.updateWorldMatrix(b === this.bones[0], false); this.model.updateWorldMatrix(true, true);
    // Its speed: from the last pose to this one; when nothing has moved it since, from the one before.
    const parts = this.parts, same = this._last && parts.every((b, i) => b.bone.matrixWorld.equals(this._last[i])), last = same ? this._older : this._last, ago = this._seconds; let whole = 0;
    for (const body of parts) {
      const p = body.part, m = body.bone.matrixWorld; if (m.determinant() <= 0) fail('RAGDOLL_MODEL', 'the model is mirrored (a negative scale); this is not supported'); const scale = m.getMaxScaleOnAxis(); _pa.copy(p.a).applyMatrix4(m); _pb.copy(p.b).applyMatrix4(m); body.p.addVectors(_pa, _pb).multiplyScalar(.5); _n.subVectors(_pb, _pa); body.half = _n.length() / 2; body.r = p.r * scale; if (body.half < 1e-5) _n.set(0, 1, 0); body.q.setFromUnitVectors(_x.set(0, 1, 0), _n.normalize()); body.mass = body.r * body.r * (2 * body.half + 4 / 3 * body.r); whole += body.mass;
      const back = body.back = body.q.clone().conjugate(); body.turned = back.clone().multiply(rotationOf(m, Q())); body.origin = V().setFromMatrixPosition(m).sub(body.p).applyQuaternion(back); body.v.set(0, 0, 0); body.w.set(0, 0, 0);
      if (last && ago > 0 && !rising) { const was = last[parts.indexOf(body)]; body.v.copy(_x.copy(body.origin).applyQuaternion(body.q).add(body.p)).sub(_y.setFromMatrixPosition(was)).divideScalar(ago); _qd.copy(rotationOf(m, _qi)).multiply(rotationOf(was, Q()).conjugate()); if (_qd.w < 0) _qd.set(-_qd.x, -_qd.y, -_qd.z, -_qd.w); body.w.set(_qd.x, _qd.y, _qd.z).multiplyScalar(2 / ago).clampLength(0, 12); if (body.v.length() > 25) { body.v.set(0, 0, 0); body.w.set(0, 0, 0); } }
      body.ends();
    }
    for (const b of parts) b.reach = b.part.parent < 0 ? 0 : b.origin.length(); for (const b of parts) { const above = parts[b.part.parent]; if (above) above.reach = Math.max(above.reach, _x.setFromMatrixPosition(b.bone.matrixWorld).distanceTo(above.p)); b.over = above ? above.back.clone().multiply(rotationOf(b.bone.parent.matrixWorld, Q())) : null; }
    let shares = 0; for (const b of parts) shares += b.mass = Math.max(b.mass / whole, .012); const mean = V(); for (const b of parts) { b.mass *= this.mass / shares; const l = Math.max(2 * b.half + 1.6 * b.r, 1.6 * b.reach), side = b.mass * (3 * b.r * b.r + l * l) / 12 * 1.4, along = b.mass * b.r * b.r / 2 * 1.4; b.im = 1 / b.mass; b.across = 1 / side; b.along = 1 / along; mean.addScaledVector(b.v, b.mass / this.mass); } if (speed) for (const b of parts) b.v.sub(mean).add(speed);
    // Joints in the space of the two bodies; one that is bent farther than it goes comes back slowly.
    this.joints = []; parts.forEach(b => { const p = b.part, a = parts[p.parent]; if (!a) return; const j = p.joint, at = V().setFromMatrixPosition(b.bone.matrixWorld), to = (body, d) => d.clone().applyQuaternion(body.turned), joint = {a, b, ra: at.clone().sub(a.p).applyQuaternion(a.back), rb: b.origin.clone(), hold: a.back.clone().multiply(b.q), leg: !!p.leg, slack: 0, cone: j.cone, twist: j.twist}; if (j.hinge) Object.assign(joint, {hinge: j.hinge, axisA: to(a, j.axisA), axisB: to(b, j.axisB), refA: to(a, j.refA), refB: to(b, j.refB)}); else Object.assign(joint, {centre: to(a, j.centre), wayA: to(a, j.wayA), wayB: to(b, j.wayB), refA: to(a, j.refA), refB: to(b, j.refB)}); this.joints.push(joint); });
    // Whoever stands does not balance on stiff legs: the knees give way first.
    for (const j of this.joints) if (j.leg && j.hinge && j.hinge[0] > -1) { _x.copy(j.axisA).applyQuaternion(j.a.q).multiplyScalar(2.2); j.b.w.add(_x); j.a.w.sub(_x); }
    const pairs = []; for (let i = 0; i < parts.length; i++) for (let k = i + 1; k < parts.length; k++) { const a = parts[i], b = parts[k]; if (a.part.parent === k || b.part.parent === i || a.part.parent === b.part.parent && a.part.parent >= 0 && a.part.kind === b.part.kind && a.part.kind !== 'hip') continue; between(a.a, a.b, b.a, b.b, _st); const far = _pa.lerpVectors(a.a, a.b, _st[0]).distanceTo(_pb.lerpVectors(b.a, b.b, _st[1])); pairs.push(i, k, Math.min(a.r + b.r, far)); }
    this.bones.forEach((b, i) => { const s = this._pose[i]; if (!rising) { s.aq.copy(b.quaternion); s.ap.copy(b.position); } s.q.copy(b.quaternion); s.p.copy(b.position); (s.fq ??= Q()).copy(b.quaternion); (s.fp ??= V()).copy(b.position); }); this._ready = null; this._load(pairs); this.state = 'down'; this.still = false; this.time = 0; this._rest = 0; this.near.box.makeEmpty(); this._kept = null; this._count = -1; this._seen = null; this._around = []; this._on = []; if (push) this.hit(blow, push); return this;
  }
  /** All numbers into the solver. */
  _load(pairs) {
    const {parts, joints} = this, make = typeof this.near.ground === 'function' ? null : globalThis.__engineRagdolls, count = pairs.length / PAIR; if (!this.solve || this.solve.pairs !== count) { this._others = null; this.solve = make ? make.create(parts.length, joints.length, count) : new RagdollSolve(parts.length, joints.length, count); if (typeof this.near.ground === 'function') this.solve.groundAt = this.near.ground; }
    const {B, J, P, S} = this.solve; B.fill(0); S.fill(0); P.set(pairs); parts.forEach((b, i) => { const o = i * PART; b.p.toArray(B, o); b.q.toArray(B, o + 3); b.v.toArray(B, o + SPEED); b.w.toArray(B, o + SPIN); B[o + HALF] = b.half; B[o + RADIUS] = b.r; B[o + IM] = b.im; B[o + ACROSS] = b.across; B[o + ALONG] = b.along; B[o + WAS] = 1e9; });
    joints.forEach((j, i) => { const o = i * JOINT, h = j.hinge; j.number = i; [parts.indexOf(j.a), parts.indexOf(j.b), h ? 1 : 0, j.leg ? 1 : 0, 0, ...j.ra, ...j.rb, ...j.hold, h ? h[0] : j.cone, h ? h[1] : j.twist, ...(h ? j.axisA : j.centre), ...(h ? j.axisB : j.wayB), ...j.refA, ...j.refB, ...(h ? j.axisA : j.wayA)].forEach((v, k) => J[o + k] = v); }); joints.forEach((j, i) => { J[i * JOINT + 4] = this.solve.beyond(i); });
    const g = this.near.ground; S[GROUND] = g === null ? 0 : typeof g === 'function' ? 2 : 1; S[HEIGHT] = typeof g === 'number' ? g : 0; S[GRAVITY] = this.gravity; S[STIFF] = this.stiff;
  }
  /** How many steps now, and the triangles it may meet in them. */
  _prepare(seconds) {
    const all = Math.min(this._rest + seconds, .1); this._steps = Math.floor(all / STEP + 1e-6); this._after = Math.max(0, all - this._steps * STEP); this.solve.reach(this._steps, .3); const S = this.solve.S; _box.min.fromArray(S, BOUNDS); _box.max.fromArray(S, BOUNDS + 3); if (this.near.look(_wide.copy(_box))) this._triangles();
    S[SINCE] = 0; const around = this._around = []; if (this._seen?.round === this._crowd.round && !this._seen.near) { if (this._count) { this._count = 0; this.solve.others(0); } return; } // nobody near
    const reach = [S[BOUNDS], S[BOUNDS + 1], S[BOUNDS + 2], S[BOUNDS + 3], S[BOUNDS + 4], S[BOUNDS + 5]], span = this._steps * STEP; this._crowd.any(reach, this, shot => { if (shot.list) for (let i = 0; i < shot.list.length; i += OTHER) if (!apart(shot.list, i + 14, reach)) around.push(shot, i); });
    if (!around.length && !this._count) return; this._count = around.length / 2; const O = this.solve.others(this._count) ?? this._others; this._others = O; for (let n = 0; n < around.length; n += 2) { const {list, doll, firm} = around[n], from = around[n + 1], o = n / 2 * OTHER; for (let k = 0; k < 13; k++) O[o + k] = list[from + k]; O[o + 13] = firm ? 1 : doll.mass / (doll.mass + this.mass); sweep(O, o, span); }
  }
  /** What the others see of it in this round: a box it stays in; its parts only if somebody is near. */
  _rough(seconds) {
    if (this.still && this._kept) return this._kept; const box = [Infinity, Infinity, Infinity, -Infinity, -Infinity, -Infinity]; let fast = 0, r = 0;
    for (const {a, b, v, w, half, r: own} of this.parts) { box[0] = Math.min(box[0], a.x, b.x); box[1] = Math.min(box[1], a.y, b.y); box[2] = Math.min(box[2], a.z, b.z); box[3] = Math.max(box[3], a.x, b.x); box[4] = Math.max(box[4], a.y, b.y); box[5] = Math.max(box[5], a.z, b.z); fast = Math.max(fast, Math.sqrt(v.x * v.x + v.y * v.y + v.z * v.z) + half * Math.sqrt(w.x * w.x + w.y * w.y + w.z * w.z)); r = Math.max(r, own); }
    if (!this.still) r += fast * (Math.min(seconds, .1) + STEP); for (let k = 0; k < 3; k++) { box[k] -= r; box[k + 3] += r; } const shot = {doll: this, list: null, box, firm: false, near: false, round: 0}; this._kept = this.still ? shot : null; return shot;
  }
  /** Where its parts are and how fast. */
  _list(seconds) {
    const down = this.state === 'down', list = new Float64Array(this.parts.length * OTHER), last = this._last, older = last && this._seconds > 0 ? this._older : null; if (!down && !last) this.model.updateWorldMatrix(true, true);
    this.parts.forEach((b, i) => {
      const o = i * OTHER; if (down) { b.a.toArray(list, o); b.b.toArray(list, o + 3); list[o + 12] = b.r; if (!this.still) { _x.subVectors(b.b, b.p); _y.crossVectors(b.w, _x); _z.copy(b.v).add(_y).toArray(list, o + 9); _z.copy(b.v).sub(_y).toArray(list, o + 6); } }
      else { const m = last ? last[i] : b.bone.matrixWorld; _x.copy(b.part.a).applyMatrix4(m).toArray(list, o); _y.copy(b.part.b).applyMatrix4(m).toArray(list, o + 3); list[o + 12] = b.part.r * m.getMaxScaleOnAxis(); if (older) { _x.sub(_z.copy(b.part.a).applyMatrix4(older[i])).divideScalar(this._seconds); _y.sub(_z.copy(b.part.b).applyMatrix4(older[i])).divideScalar(this._seconds); if (_x.length() < 25 && _y.length() < 25) { _x.toArray(list, o + 6); _y.toArray(list, o + 9); } } }
      sweep(list, o, Math.min(seconds, .1) + STEP);
    }); return list;
  }
  /** A box it is in for sure while it stands or gets up. */
  _about() { const m = this._last?.[0] ?? this.parts[0].bone.matrixWorld; if (!this._reach) { let far = 0; for (const b of this.parts) far = Math.max(far, _x.setFromMatrixPosition(b.bone.matrixWorld).distanceTo(_y.setFromMatrixPosition(this.parts[0].bone.matrixWorld)) + 2 * b.part.a.distanceTo(b.part.b) * b.bone.matrixWorld.getMaxScaleOnAxis()); this._reach = far * 1.5 + .3; } const e = m.elements, r = this._reach; return [e[12] - r, e[13] - r, e[14] - r, e[12] + r, e[13] + r, e[14] + r]; }
  /** It lies still. Has what it lies on gone, or does something bump into it? */
  _disturbed(seconds) {
    const {shots} = this._crowd; for (const {doll, at, was} of this._on) { const list = shots.find(s => s.doll === doll)?.list; if (!list) return true; for (let k = 0; k < 6; k += 3) if (Math.hypot(list[at + k] - was[k], list[at + k + 1] - was[k + 1], list[at + k + 2] - was[k + 2]) > .03) return true; }
    let hit = false; const mine = this._kept; this._crowd.any(mine.box, this, ({doll, list}) => { if (hit || !list || doll.still) return; for (let i = 0; i < list.length && !hit; i += OTHER) { const fast = Math.max(Math.hypot(list[i + 6], list[i + 7], list[i + 8]), Math.hypot(list[i + 9], list[i + 10], list[i + 11])); if (fast > .5 && !apart(list, i + 14, mine.box)) for (const b of this.parts) if (away(b, list, i) < Math.min(seconds, .1) * fast) { hit = true; break; } } }); return hit;
  }
  _triangles() { const {list} = this.near, T = this.solve.triangles(list.length); list.forEach((t, i) => { const o = i * TRIANGLE; t.a.toArray(T, o); t.b.toArray(T, o + 3); t.c.toArray(T, o + 6); t.n.toArray(T, o + 9); t.box.min.toArray(T, o + 12); t.box.max.toArray(T, o + 15); }); }
  _undo() { this.solve.back(); this._ready = null; }
  /** The numbers of this frame out of the solver. */
  _fetch() {
    const {B, S} = this.solve; this._rest = this._after; this.time = S[TIME]; this.still = S[STILL] > 0; this._kept = null; this._bounds.makeEmpty();
    this.parts.forEach((b, i) => { const o = i * PART; b.p.fromArray(B, o); b.q.fromArray(B, o + 3); b.v.fromArray(B, o + SPEED); b.w.fromArray(B, o + SPIN); b.a.fromArray(B, o + FROM); b.b.fromArray(B, o + TO); this._bounds.expandByPoint(b.a).expandByPoint(b.b); }); this._bounds.expandByScalar(.15 + this.parts[0].r);
    if (this.still) { this._on = []; for (let n = 0; n < this._around.length; n += 2) { const {doll, list} = this._around[n], at = this._around[n + 1]; if (this.parts.some(b => away(b, list, at) < .02)) this._on.push({doll, at, was: list.slice(at, at + 6)}); } this._around = []; }
  }
  _wake() { this.still = false; this.solve.S[STILL] = 0; this.solve.S[CALM] = 0; this._kept = null; this._on = []; }
  /** A blow while it falls or lies: at a place of the world (null: all of it), so fast (m/s) the body as a whole flies off; the part that is hit much faster. */
  hit(at, push) {
    if (this.state !== 'down') return this.fall({at, push}); push = vector(push, 'push'); let struck = null; if (at) { at = vector(at, 'at'); let least = Infinity; for (const b of this.parts) { b.ends(); const d = onLine(b, at, _x).distanceTo(at) - b.r; if (d < least) { least = d; struck = b; } } }
    if (this._ready !== null) this._undo(); let left = this.mass; if (struck) { const m = Math.min(.45 * this.mass, 5 * struck.mass); left -= m; struck.v.addScaledVector(push, m / struck.mass); _ra.subVectors(at, struck.p).clampLength(0, struck.half + struck.r); _n.crossVectors(_ra, push).multiplyScalar(m * .5); _x.set(0, 1, 0).applyQuaternion(struck.q); _pa.copy(_n).multiplyScalar(struck.across).addScaledVector(_x, (struck.along - struck.across) * _x.dot(_n)); struck.w.add(_pa.clampLength(0, 25)); } for (const b of this.parts) b.v.addScaledVector(push, left / this.mass); const {B} = this.solve; this.parts.forEach((b, i) => { b.v.toArray(B, i * PART + SPEED); b.w.toArray(B, i * PART + SPIN); }); this._wake(); return this;
  }
  /** Back to the animation, within `seconds`. Put the character where the body lies first (position), and start the clip of getting up. */
  rise(seconds = .5) { if (this.state !== 'down') return this; if (this._ready !== null) this._undo(); this._kept = null; this._last = this._older = null; this.state = 'rising'; this._blend = 0; this._long = number(seconds, 'rise()', 0); return this; }

  /** After the animation of this frame. */
  update(seconds) {
    if (!(Number.isFinite(seconds) && seconds >= 0)) fail('RAGDOLL_NUMBER', `update() needs the seconds since the last frame, not ${seconds}`);
    enter(this, seconds); if (this.state === 'standing') { if (seconds === 0 && this._last) return this; const kept = this._older ?? this.parts.map(() => new Matrix4()); this._older = this._last; this._last = kept; this._seconds = seconds; this.model.updateWorldMatrix(true, true); this.parts.forEach((b, i) => kept[i].copy(b.bone.matrixWorld)); return this; }
    // What the animation has written since; a mixer leaves alone what does not change.
    this.bones.forEach((b, i) => { const s = this._pose[i]; if (!b.quaternion.equals(s.q)) s.aq.copy(b.quaternion); if (!b.position.equals(s.p)) s.ap.copy(b.position); });
    if (this.state === 'down') { if (this.still && this.near.look(_wide.copy(this._bounds))) { this._triangles(); this._wake(); } if (!this.still) { advance(this, seconds); this._fetch(); } } else { this._blend += seconds; if (this._blend >= this._long) return this._stand(); }
    this._write(); return this;
  }
  _stand() { this.bones.forEach((b, i) => { b.quaternion.copy(this._pose[i].aq); b.position.copy(this._pose[i].ap); }); this.state = 'standing'; this.still = false; this._last = this._older = null; this._seconds = 0; for (const s of this.skins) s.boundingSphere = null; return this; }

  /** How far (radians) a joint is bent beyond what it may. */
  _beyond(j) { return this.solve.beyond(j.number); }

  /** The bones, from the bodies. Lengths stay those of the skeleton. */
  _write() {
    const {parts} = this, rising = this.state === 'rising', x = rising && this._long > 0 ? Math.min(1, this._blend / this._long) : 0, k = x * x * (3 - 2 * x), root = parts[0], set = (i, b) => { this._pose[i].q.copy(b.quaternion); this._pose[i].p.copy(b.position); };
    if (!rising) this.limp ??= new Map(); const limp = this.limp; if (!rising) for (const b of parts) { const above = parts[b.part.parent], q = _qd.copy(b.q).multiply(b.turned); if (above) { const p = _qi.copy(above.q).multiply(b.over); q.premultiply(p.conjugate()); } let e = limp.get(b.bone); if (!e) limp.set(b.bone, e = Q()); e.copy(q); }
    const parent = root.bone.parent; if (parent) parent.updateWorldMatrix(true, false); const at = _x.copy(root.origin).applyQuaternion(root.q).add(root.p); if (parent) at.applyMatrix4(_m.copy(parent.matrixWorld).invert()); const base = parent ? rotationOf(parent.matrixWorld, _q3).conjugate() : _q3.identity();
    this.bones.forEach((b, i) => { const s = this._pose[i]; if (b === root.bone) { b.quaternion.copy(limp.get(b)).premultiply(base); b.position.copy(at); } else { const q = limp.get(b); if (q) b.quaternion.copy(q); else b.quaternion.copy(s.fq); b.position.copy(s.fp); } if (rising) { b.quaternion.slerp(s.aq, k); b.position.lerp(s.ap, k); } s.q.copy(b.quaternion); s.p.copy(b.position); });
    // The model stays where it was; what is seen lies somewhere else.
    const middle = this._bounds.isEmpty() ? null : this._bounds; if (middle) for (const s of this.skins) { s.updateWorldMatrix(true, false); s.boundingSphere ??= new Sphere(); middle.getBoundingSphere(s.boundingSphere); s.boundingSphere.radius += .5; s.boundingSphere.applyMatrix4(_m2.copy(s.matrixWorld).invert()); }
  }
  /** Its capsules, to look at: scene.add(doll.helper()). */
  helper() {
    const group = new Group(), colors = {root: 0xffffff, spine: 0xffffff, head: 0xffff40, shoulder: 0x40c0ff, elbow: 0x4080ff, hand: 0x8060ff, hip: 0x40ff80, knee: 0x80c040, foot: 0xc0a040}; group.userData.sight = false; for (const b of this.parts) { const m = b.bone.matrixWorld, r = b.part.r * m.getMaxScaleOnAxis(), h = _x.copy(b.part.a).applyMatrix4(m).distanceTo(_y.copy(b.part.b).applyMatrix4(m)), mesh = new Mesh(new CapsuleGeometry(r, h, 4, 10), new MeshBasicMaterial({color: colors[b.part.kind] ?? 0xff80ff, wireframe: true, depthTest: false, transparent: true, opacity: .5})); mesh.raycast = () => { }; mesh.userData.sight = false; mesh.onBeforeRender = () => { }; mesh.matrixAutoUpdate = false; group.add(mesh); mesh.updateMatrixWorld = () => { const w = b.bone.matrixWorld; _x.copy(b.part.a).applyMatrix4(w); _y.copy(b.part.b).applyMatrix4(w); _n.subVectors(_y, _x).normalize(); mesh.matrixWorld.compose(_x.add(_y).multiplyScalar(.5), _q3.setFromUnitVectors(_z.set(0, 1, 0), _n), _ra.set(1, 1, 1)); }; } return group;
  }
}
const _st = [0, 0], _q3 = Q(), _u = V(), _wide = new Box3(), _s = new Vector3();
const rotationOf = (m, q) => { m.decompose(_s, q, _u); return q; };
/** The box a part of another stays in for so long, into the table. */
const sweep = (O, o, span) => { for (let k = 0; k < 3; k++) { const a = O[o + k], b = O[o + 3 + k], c = a + O[o + 6 + k] * span, d = b + O[o + 9 + k] * span, r = O[o + 12]; O[o + 14 + k] = Math.min(a, b, c, d) - r; O[o + 17 + k] = Math.max(a, b, c, d) + r; } };
/** From the skin of a part to that of another's. */
const away = (b, O, o) => { _ra.fromArray(O, o); _u.fromArray(O, o + 3); between(b.a, b.b, _ra, _u, _st); return _pa.lerpVectors(b.a, b.b, _st[0]).distanceTo(_pb.lerpVectors(_ra, _u, _st[1])) - b.r - O[o + 12]; };
const onLine = (b, p, out) => { out.subVectors(b.b, b.a); const l = out.lengthSq(), t = l > 0 ? Math.min(1, Math.max(0, _y.subVectors(p, b.a).dot(out) / l)) : 0; return out.multiplyScalar(t).add(b.a); };
