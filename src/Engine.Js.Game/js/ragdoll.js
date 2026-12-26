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
import {BufferGeometry, Box3, CapsuleGeometry, Float32BufferAttribute, Group, LineBasicMaterial, LineSegments, Matrix4, Mesh, MeshBasicMaterial, Quaternion, Vector3} from 'three';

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
function planOf(skins, bones, inverses, joints) {
  const count = bones.length, index = new Map(bones.map((b, i) => [b, i])), up = bones.map(b => { let p = b.parent; while (p && !index.has(p)) p = p.parent; return p ? index.get(p) : -1; }), kids = bones.map((_, i) => bones.map((__, k) => k).filter(k => up[k] === i)), bind = inverses.map(m => m.clone().invert()), at = bind.map(m => V().setFromMatrixPosition(m));
  // The skin: each vertex belongs to the bone that moves it most.
  const points = bones.map(() => []), v = V(); for (const skin of skins) { const g = skin.geometry.attributes, own = skin.skeleton.bones.map(b => index.get(b)), n = g.position.count, step = Math.max(1, Math.floor(n / 20000)); for (let i = 0; i < n; i += step) { let most = 0, bone = -1; for (let k = 0; k < 4; k++) { const w = g.skinWeight.getComponent(i, k); if (w > most) { most = w; bone = own[g.skinIndex.getComponent(i, k)]; } } if (bone >= 0) points[bone].push(v.fromBufferAttribute(g.position, i).applyMatrix4(skin.bindMatrix).clone()); } }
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

// ================================================================ the level
/** The triangles of the level near the body. They are looked for again when it leaves the neighbourhood, or something there has moved. */
class Near {
  constructor(level, ground, model) { this.sources = level === null ? [] : Array.isArray(level) ? level : [level]; for (const s of this.sources) if (!s?.isObject3D) fail('RAGDOLL_LEVEL', 'level needs an Object3D (a mesh, a group, the scene) or a list of them'); this.ground = ground; this.model = model; this.box = new Box3(); this.box.makeEmpty(); this.list = []; this.moved = []; }
  /** True when the triangles are other ones now. */
  look(bounds) {
    let fresh = !this.box.containsBox(bounds); if (!fresh) for (const [o, was] of this.moved) { if (was) o.updateWorldMatrix(true, false); if (was ? !o.matrixWorld.equals(was) || !seen(o) : o.visible) { fresh = true; break; } } if (!fresh) return false; this.box.copy(bounds).expandByScalar(1.2); this.list.length = 0; this.moved.length = 0;
    for (const s of this.sources) { s.updateWorldMatrix(true, false); this._go(s); } return true;
  }
  _go(o) {
    if (o === this.model || o.userData.ragdoll === false) return; if (!o.visible) { this.moved.push([o, null]); return; } if (o.isMesh && !o.isSkinnedMesh && o.userData.sight !== false && o.geometry.attributes.position) { if (o.isBatchedMesh) fail('RAGDOLL_LEVEL', 'a BatchedMesh cannot be fallen on; give plain meshes or an InstancedMesh, or userData.ragdoll = false to leave it out'); const g = o.geometry; g.boundingBox ?? g.computeBoundingBox(); o.updateWorldMatrix(false, false); this.moved.push([o, o.matrixWorld.clone()]); if (o.isInstancedMesh) for (let i = 0; i < o.count; i++) { o.getMatrixAt(i, _m); this._take(g, _m.premultiply(o.matrixWorld)); } else this._take(g, _m.copy(o.matrixWorld)); }
    for (const c of o.children) this._go(c);
  }
  _take(g, m) {
    if (!_box.copy(g.boundingBox).applyMatrix4(m).intersectsBox(this.box)) return; const e = m.elements, at = g.attributes.position, index = g.index, {min, max} = this.box, from = Math.max(0, g.drawRange.start), to = Math.min((index ?? at).count, from + g.drawRange.count), flip = m.determinant() < 0, p = _tri;
    const parts = piecesOf(g); _local.copy(this.box).applyMatrix4(_m2.copy(m).invert()); for (let n = 0; n < parts.length; n++) { const i0 = n * PIECE; if (i0 >= to || i0 + PIECE <= from || !parts[n].intersectsBox(_local)) continue; for (let i = Math.max(i0, from); i < i0 + PIECE && i + 2 < to; i += 3) {
      for (let k = 0; k < 3; k++) { const n = index ? index.getX(i + k) : i + k, x = at.getX(n), y = at.getY(n), z = at.getZ(n), o = 3 * (flip ? 2 - k : k); p[o] = e[0] * x + e[4] * y + e[8] * z + e[12]; p[o + 1] = e[1] * x + e[5] * y + e[9] * z + e[13]; p[o + 2] = e[2] * x + e[6] * y + e[10] * z + e[14]; }
      if (Math.max(p[0], p[3], p[6]) < min.x || Math.min(p[0], p[3], p[6]) > max.x || Math.max(p[1], p[4], p[7]) < min.y || Math.min(p[1], p[4], p[7]) > max.y || Math.max(p[2], p[5], p[8]) < min.z || Math.min(p[2], p[5], p[8]) > max.z) continue;
      const a = V().set(p[0], p[1], p[2]), b = V().set(p[3], p[4], p[5]), c = V().set(p[6], p[7], p[8]), n = V().subVectors(b, a).cross(_x.subVectors(c, a)), l = n.length(); if (l < 1e-12) continue; this.list.push({a, b, c, n: n.divideScalar(l), box: new Box3().setFromPoints([a, b, c]), id: _ids++});
    } }
  }
}
const PIECE = 384, pieces = new WeakMap();   // corners: 128 triangles, which mostly lie together
/** The boxes round every 128 triangles of a geometry, made once. */
function piecesOf(g) {
  const at = g.attributes.position, index = g.index, stamp = `${at.version ?? at.data.version} ${index?.version} ${(index ?? at).count}`; let kept = pieces.get(g); if (kept?.stamp === stamp && kept.at === at && kept.index === index) return kept.list; const list = [], n = (index ?? at).count, v = V();
  for (let i = 0; i < n; i += PIECE) { const box = new Box3(); for (let k = i; k < Math.min(n, i + PIECE); k++) box.expandByPoint(v.fromBufferAttribute(at, index ? index.getX(k) : k)); list.push(box); } pieces.set(g, {stamp, at, index, list}); return list;
}
let _ids = 1; const seen = o => { for (; o; o = o.parent) if (!o.visible) return false; return true; }, _m = new Matrix4(), _m2 = new Matrix4(), _box = new Box3(), _local = new Box3(), _tri = new Float64Array(9), _x = V(), _y = V(), _z = V();

const _ab = V(), _ac = V(), _ap = V(), _t1 = V();
/** The place of a triangle nearest to p; true when it is within, not on an edge. */
function nearest(p, {a, b, c}, out) {
  _ab.subVectors(b, a); _ac.subVectors(c, a); _ap.subVectors(p, a); const d1 = _ab.dot(_ap), d2 = _ac.dot(_ap); if (d1 <= 0 && d2 <= 0) { out.copy(a); return false; } _t1.subVectors(p, b); const d3 = _ab.dot(_t1), d4 = _ac.dot(_t1); if (d3 >= 0 && d4 <= d3) { out.copy(b); return false; } const vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) { out.copy(a).addScaledVector(_ab, d1 / (d1 - d3)); return false; }
  _t1.subVectors(p, c); const d5 = _ab.dot(_t1), d6 = _ac.dot(_t1); if (d6 >= 0 && d5 <= d6) { out.copy(c); return false; } const vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) { out.copy(a).addScaledVector(_ac, d2 / (d2 - d6)); return false; } const va = d3 * d6 - d5 * d4; if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { out.copy(b).addScaledVector(_t1.subVectors(c, b), (d4 - d3) / (d4 - d3 + d5 - d6)); return false; }
  const s = 1 / (va + vb + vc); out.copy(a).addScaledVector(_ab, vb * s).addScaledVector(_ac, vc * s); return true;
}
const _d1 = V(), _d2 = V(), _r = V();
/** The nearest places of two lines, as 0..1 of each. */
function between(p1, q1, p2, q2, out) {
  _d1.subVectors(q1, p1); _d2.subVectors(q2, p2); _r.subVectors(p1, p2); const a = _d1.lengthSq(), e = _d2.lengthSq(), f = _d2.dot(_r), c = _d1.dot(_r), b = _d1.dot(_d2), den = a * e - b * b; let s = den > 1e-12 ? Math.min(1, Math.max(0, (b * f - c * e) / den)) : .5, t = e > 1e-12 ? (b * s + f) / e : 0; if (t < 0) { t = 0; s = a > 1e-12 ? Math.min(1, Math.max(0, -c / a)) : 0; } else if (t > 1) { t = 1; s = a > 1e-12 ? Math.min(1, Math.max(0, (b - c) / a)) : 0; } out[0] = s; out[1] = t;
}

// ================================================================ a stiff body: capsule along its y
class Body {
  constructor() { Object.assign(this, {p: V(), q: Q(), p0: V(), q0: Q(), v: V(), w: V(), half: 0, r: 0, mass: 1, im: 1, i: V(), a: V(), b: V(), wasA: V().setScalar(1e9), wasB: V(), tris: [], sides: new Map(), bounds: new Box3()}); }
  /** The inverse inertia times a vector of the world. */
  turn(d, out) { out.copy(d).applyQuaternion(_qi.copy(this.q).conjugate()); out.x *= this.i.x; out.y *= this.i.y; out.z *= this.i.z; return out.applyQuaternion(this.q); }
  ends() { _y.set(0, this.half, 0).applyQuaternion(this.q); this.a.copy(this.p).sub(_y); this.b.copy(this.p).add(_y); }
  rotate(d, k) { const q = this.q, x = d.x * k * .5, y = d.y * k * .5, z = d.z * k * .5; q.set(q.x + x * q.w + y * q.z - z * q.y, q.y - x * q.z + y * q.w + z * q.x, q.z + x * q.y - y * q.x + z * q.w, q.w - x * q.x - y * q.y - z * q.z).normalize(); }
}
const _qi = Q(), _qd = Q(), _n = V(), _ra = V(), _rb = V(), _ia = V(), _ib = V(), _wa = V(), _wb = V(), _pa = V(), _pb = V(), _c = V(), _e = V(), _g = V(), _o = V();
const STEP = 1 / 480, FRICTION = 1;

/** Moves two bodies (b may be null: the level) at ra and rb (from their middles, in the world) so that they come nearer by `far` along n. */
function pull(a, ra, b, rb, n, far) {
  a.turn(_ia.crossVectors(ra, n), _wa); let w = a.im + _ia.crossVectors(ra, n).dot(_wa); if (b) { b.turn(_ib.crossVectors(rb, n), _wb); w += b.im + _ib.crossVectors(rb, n).dot(_wb); } const l = far / w; a.p.addScaledVector(n, l * a.im); a.rotate(_wa, l); if (b) { b.p.addScaledVector(n, -l * b.im); b.rotate(_wb, -l); }
}
/** Turns a and b against each other about n, in all by `angle`. */
function twist(a, b, n, angle, soft = 0) { a.turn(n, _wa); b.turn(n, _wb); const w = n.dot(_wa) + n.dot(_wb), l = angle / (w + soft); a.rotate(_wa, l); b.rotate(_wb, -l); }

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
    this.parts = this.plan.parts.map(p => { const b = new Body(); b.part = p; b.bone = bones[p.bone]; b.inner = p.bones.map(i => bones[i]); return b; }); this.near = new Near(o.level, o.ground, model); this.state = 'standing'; this.still = false; this.time = 0; this._rest = 0; this._calm = 0; this._last = this._older = null; this._seconds = 0; this._pairs = []; this._hits = []; this._used = 0; this._blend = 0; this._long = 0; this._bounds = new Box3();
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
      body.sides.clear(); body.ends();
    }
    for (const b of parts) b.reach = b.part.parent < 0 ? 0 : b.origin.length(); for (const b of parts) { const above = parts[b.part.parent]; if (above) above.reach = Math.max(above.reach, _x.setFromMatrixPosition(b.bone.matrixWorld).distanceTo(above.p)); b.over = above ? above.back.clone().multiply(rotationOf(b.bone.parent.matrixWorld, Q())) : null; }
    let shares = 0; for (const b of parts) shares += b.mass = Math.max(b.mass / whole, .012); const mean = V(); for (const b of parts) { b.mass *= this.mass / shares; const l = Math.max(2 * b.half + 1.6 * b.r, 1.6 * b.reach), side = b.mass * (3 * b.r * b.r + l * l) / 12 * 1.4, along = b.mass * b.r * b.r / 2 * 1.4; b.im = 1 / b.mass; b.i.set(1 / side, 1 / along, 1 / side); mean.addScaledVector(b.v, b.mass / this.mass); } if (speed) for (const b of parts) b.v.sub(mean).add(speed);
    // Joints in the space of the two bodies; one that is bent farther than it goes comes back slowly.
    this.joints = []; parts.forEach(b => { const p = b.part, a = parts[p.parent]; if (!a) return; const j = p.joint, at = V().setFromMatrixPosition(b.bone.matrixWorld), to = (body, d) => d.clone().applyQuaternion(body.turned), joint = {a, b, ra: at.clone().sub(a.p).applyQuaternion(a.back), rb: b.origin.clone(), hold: a.back.clone().multiply(b.q), leg: !!p.leg, slack: 0, cone: j.cone, twist: j.twist}; if (j.hinge) Object.assign(joint, {hinge: j.hinge, axisA: to(a, j.axisA), axisB: to(b, j.axisB), refA: to(a, j.refA), refB: to(b, j.refB)}); else Object.assign(joint, {centre: to(a, j.centre), wayA: to(a, j.wayA), wayB: to(b, j.wayB), refA: to(a, j.refA), refB: to(b, j.refB)}); this.joints.push(joint); joint.slack = this._beyond(joint); });
    // Whoever stands does not balance on stiff legs: the knees give way first.
    for (const j of this.joints) if (j.leg && j.hinge && j.hinge[0] > -1) { _x.copy(j.axisA).applyQuaternion(j.a.q).multiplyScalar(2.2); j.b.w.add(_x); j.a.w.sub(_x); }
    this._pairs = []; for (let i = 0; i < parts.length; i++) for (let k = i + 1; k < parts.length; k++) { const a = parts[i], b = parts[k]; if (a.part.parent === k || b.part.parent === i || a.part.parent === b.part.parent && a.part.parent >= 0 && a.part.kind === b.part.kind && a.part.kind !== 'hip') continue; between(a.a, a.b, b.a, b.b, _st); const far = _pa.lerpVectors(a.a, a.b, _st[0]).distanceTo(_pb.lerpVectors(b.a, b.b, _st[1])); this._pairs.push({a, b, far: Math.min(a.r + b.r, far)}); }
    this.bones.forEach((b, i) => { const s = this._pose[i]; if (!rising) { s.aq.copy(b.quaternion); s.ap.copy(b.position); } s.q.copy(b.quaternion); s.p.copy(b.position); (s.fq ??= Q()).copy(b.quaternion); (s.fp ??= V()).copy(b.position); }); this.state = 'down'; this.still = false; this.time = 0; this._rest = 0; this._calm = 0; this.near.box.makeEmpty(); if (push) this.hit(blow, push); return this;
  }
  /** A blow while it falls or lies: at a place of the world (null: all of it), so fast (m/s) the body as a whole flies off; the part that is hit much faster. */
  hit(at, push) {
    if (this.state !== 'down') return this.fall({at, push}); push = vector(push, 'push'); let struck = null; if (at) { at = vector(at, 'at'); let least = Infinity; for (const b of this.parts) { b.ends(); const d = onLine(b, at, _x).distanceTo(at) - b.r; if (d < least) { least = d; struck = b; } } }
    let left = this.mass; if (struck) { const m = Math.min(.45 * this.mass, 5 * struck.mass); left -= m; struck.v.addScaledVector(push, m / struck.mass); _ra.subVectors(at, struck.p).clampLength(0, struck.half + struck.r); struck.w.add(struck.turn(_ia.crossVectors(_ra, push).multiplyScalar(m * .5), _wa).clampLength(0, 25)); } for (const b of this.parts) b.v.addScaledVector(push, left / this.mass); this.still = false; this._calm = 0; return this;
  }
  /** Back to the animation, within `seconds`. Put the character where the body lies first (position), and start the clip of getting up. */
  rise(seconds = .5) { if (this.state !== 'down') return this; this.state = 'rising'; this._blend = 0; this._long = number(seconds, 'rise()', 0); return this; }

  /** After the animation of this frame. */
  update(seconds) {
    if (!(Number.isFinite(seconds) && seconds >= 0)) fail('RAGDOLL_NUMBER', `update() needs the seconds since the last frame, not ${seconds}`);
    if (this.state === 'standing') { if (seconds === 0 && this._last) return this; const kept = this._older ?? this.parts.map(() => new Matrix4()); this._older = this._last; this._last = kept; this._seconds = seconds; this.model.updateWorldMatrix(true, true); this.parts.forEach((b, i) => kept[i].copy(b.bone.matrixWorld)); return this; }
    // What the animation has written since; a mixer leaves alone what does not change.
    this.bones.forEach((b, i) => { const s = this._pose[i]; if (!b.quaternion.equals(s.q)) s.aq.copy(b.quaternion); if (!b.position.equals(s.p)) s.ap.copy(b.position); });
    if (this.state === 'down') { this.time += seconds; if (this.still && this.near.look(this._bounds)) { this.still = false; this._calm = 0; } if (!this.still) { this._rest = Math.min(this._rest + seconds, .1); const n = Math.floor(this._rest / STEP + 1e-6); this._rest = Math.max(0, this._rest - n * STEP); for (let i = 0; i < n; i += 8) this._run(Math.min(8, n - i)); } } else { this._blend += seconds; if (this._blend >= this._long) return this._stand(); }
    this._write(); return this;
  }
  _stand() { this.bones.forEach((b, i) => { b.quaternion.copy(this._pose[i].aq); b.position.copy(this._pose[i].ap); }); this.state = 'standing'; this.still = false; this._last = this._older = null; this._seconds = 0; for (const s of this.skins) s.boundingSphere = null; return this; }

  /** How far (radians) a joint is bent beyond what it may. */
  _beyond(j) {
    const {a, b} = j; if (j.hinge) { const angle = hingeAngle(j); return Math.max(0, j.hinge[0] - angle, angle - j.hinge[1]); }
    return Math.max(0, _x.copy(j.centre).applyQuaternion(a.q).angleTo(_y.copy(j.wayB).applyQuaternion(b.q)) - j.cone, Math.abs(twistOf(j)) - j.twist);
  }
  _run(n) {
    const {parts, joints} = this, bounds = this._bounds.makeEmpty(), g = this.gravity * STEP, long = n * STEP; for (const b of parts) { b.ends(); b.bounds.makeEmpty().expandByPoint(b.a).expandByPoint(b.b).expandByScalar(b.r + .04); _x.copy(b.v).multiplyScalar(long); _x.y -= g * n * long; b.bounds.expandByPoint(_y.copy(b.bounds.min).add(_x)).expandByPoint(_y.copy(b.bounds.max).add(_x)); bounds.union(b.bounds); }
    if (this.near.look(bounds)) for (const b of parts) b.sides.clear(); for (const b of parts) { b.tris.length = 0; for (const t of this.near.list) if (t.box.intersectsBox(b.bounds)) { let front = b.sides.get(t.id); if (front === undefined) b.sides.set(t.id, front = Math.max(_x.subVectors(b.a, t.a).dot(t.n), _x.subVectors(b.b, t.a).dot(t.n)) > -b.r * .8); if (front) b.tris.push(t); } if (b.sides.size > 400) b.sides.clear(); }
    const ground = this.near.ground;
    for (let s = 0; s < n; s++) {
      for (const b of parts) { b.v.y -= g; b.p0.copy(b.p); b.q0.copy(b.q); b.p.addScaledVector(b.v, STEP); b.rotate(b.w, STEP); }
      const age = this.time - long + s * STEP, hold = this.stiff > 0 ? Math.max(0, 1 - age / this.stiff) : 0, slack = Math.max(0, 1 - age / .6), heavy = Math.min(1, Math.max(0, age - .9)); this._used = 0;
      for (const j of joints) this._joint(j, hold, slack);
      for (const {a, b, far} of this._pairs) { if (a.p.distanceToSquared(b.p) > (a.half + b.half + far) ** 2) continue; a.ends(); b.ends(); between(a.a, a.b, b.a, b.b, _st); _pa.lerpVectors(a.a, a.b, _st[0]); _pb.lerpVectors(b.a, b.b, _st[1]); _n.subVectors(_pa, _pb); const d = _n.length(); if (d >= far || d < 1e-6) continue; _n.divideScalar(d); pull(a, _ra.subVectors(_pa, a.p), b, _rb.subVectors(_pb, b.p), _n, Math.min(far - d, .003)); }
      for (const b of parts) { b.ends(); for (const t of b.tris) this._touch(b, t); if (ground !== null) for (const end of b.half > b.r * .4 ? [b.a, b.b, b.p] : [b.a, b.b]) { const y = typeof ground === 'function' ? ground(end.x, end.z) : ground; if (!(end.y - (typeof ground === 'function' ? 4 : 1) * b.r < y)) continue; _n.set(0, 1, 0); if (typeof ground === 'function') { const e = .05, x = ground(end.x - e, end.z) - ground(end.x + e, end.z), z = ground(end.x, end.z - e) - ground(end.x, end.z + e); if (Number.isFinite(x + z)) _n.set(x, 2 * e, z).normalize(); } const deep = (y - end.y) * _n.y + b.r; if (deep > 0) { this._push(b, _c.copy(end).addScaledVector(_n, -b.r), _n, deep); b.ends(); } } }
      for (const b of parts) { b.v.subVectors(b.p, b.p0).divideScalar(STEP); _qd.copy(b.q).multiply(_qi.copy(b.q0).conjugate()); const k = (_qd.w < 0 ? -2 : 2) / STEP; b.w.set(_qd.x * k, _qd.y * k, _qd.z * k); }
      // What was pushed out of the ground does not fly up from it.
      for (let i = 0; i < this._used; i++) { const {b, n: up, r, before} = this._hits[i], now = _x.crossVectors(b.w, r).add(b.v).dot(up), want = Math.max(0, before); if (now <= want) continue; b.turn(_ia.crossVectors(r, up), _wa); const l = (want - now) / (b.im + _ia.crossVectors(r, up).dot(_wa)); b.v.addScaledVector(up, l * b.im); b.w.addScaledVector(_wa, l); }
      for (let i = 0; i < this._used; i++) this._hits[i].b.w.multiplyScalar(1 - (5 + 15 * heavy) * STEP); // what lies on the ground hardly rolls
      for (const {a, b} of joints) { _x.subVectors(b.w, a.w).multiplyScalar(Math.min(1, (4 + 20 * hold + 8 * heavy) * STEP) / (1 / a.i.x + 1 / b.i.x)); a.w.addScaledVector(_x, 1 / b.i.x); b.w.addScaledVector(_x, -1 / a.i.x); } // joints are not oiled
      for (const b of parts) { b.v.multiplyScalar(1 - .08 * STEP).clampLength(0, 45); b.w.multiplyScalar(1 - .6 * STEP).clampLength(0, 45); }
    }
    bounds.makeEmpty(); let far = 0; for (const b of parts) { b.ends(); bounds.expandByPoint(b.a).expandByPoint(b.b); far = Math.max(far, b.a.distanceTo(b.wasA), b.b.distanceTo(b.wasB)); } bounds.expandByScalar(.15 + parts[0].r);
    // Still: nothing has got anywhere for half a second. How fast it is does not say so: a hand may tremble on the spot.
    if (far > .02 * (1 + Math.max(0, this.time - 2.5))) { this._calm = 0; for (const b of parts) { b.wasA.copy(b.a); b.wasB.copy(b.b); } } else { this._calm += long; const k = 1 - Math.min(1, this._calm * 4) * .12; for (const b of parts) { b.v.multiplyScalar(k); b.w.multiplyScalar(k); } if (this._calm > .5) { this.still = true; for (const b of parts) { b.v.set(0, 0, 0); b.w.set(0, 0, 0); } } }
  }
  _joint(j, hold, slack) {
    const {a, b} = j; if (hold > 0) { _qd.copy(a.q).multiply(j.hold).multiply(_qi.copy(b.q).conjugate()); const k = _qd.w < 0 ? -2 : 2; _n.set(_qd.x * k, _qd.y * k, _qd.z * k); const angle = _n.length(); if (angle > 1e-5) twist(a, b, _n.divideScalar(angle), -angle * (j.leg ? .003 : .02) * hold * hold); }
    if (j.hinge) {
      _n.crossVectors(_x.copy(j.axisA).applyQuaternion(a.q), _y.copy(j.axisB).applyQuaternion(b.q)); let l = _n.length(); if (l > 1e-6) twist(a, b, _n.divideScalar(l), Math.asin(Math.min(1, l)) * .7);
      const angle = hingeAngle(j), more = j.slack * slack, lo = j.hinge[0] - more, hi = j.hinge[1] + more; if (angle < lo || angle > hi) twist(a, b, _n.copy(j.axisA).applyQuaternion(a.q), (angle < lo ? angle - lo : angle - hi) * .5);
    } else {
      const c = _x.copy(j.centre).applyQuaternion(a.q), w = _y.copy(j.wayB).applyQuaternion(b.q), angle = c.angleTo(w), most = j.cone + j.slack * slack; if (angle > most) { _n.crossVectors(c, w); const l = _n.length(); if (l > 1e-5) twist(a, b, _n.divideScalar(l), (angle - most) * .5); }
      const t = twistOf(j), far = j.twist + j.slack * slack; if (Math.abs(t) > far) twist(a, b, _n.copy(_axis), (t - Math.sign(t) * far) * .5);
    }
    _ra.copy(j.ra).applyQuaternion(a.q); _rb.copy(j.rb).applyQuaternion(b.q); _n.copy(b.p).add(_rb).sub(a.p).sub(_ra); const l = _n.length(); if (l > 1e-9) pull(a, _ra, b, _rb, _n.divideScalar(l), l);
  }
  /** A capsule on a triangle: at both ends, and where it lies over an edge. */
  _touch(b, t) {
    const high = Math.min(_x.subVectors(b.a, t.a).dot(t.n), _x.subVectors(b.b, t.a).dot(t.n)); if (high > b.r) return; let any = false;
    for (const end of [b.a, b.b]) if (this._spot(b, t, end)) any = true; if (any || b.half < b.r * .3) return; let best = null, least = b.r * b.r; for (const [p, q] of [[t.a, t.b], [t.b, t.c], [t.c, t.a]]) { between(b.a, b.b, p, q, _st); if (_st[0] <= 0 || _st[0] >= 1) continue; _pa.lerpVectors(b.a, b.b, _st[0]); const d = _pa.distanceToSquared(_pb.lerpVectors(p, q, _st[1])); if (d < least) { least = d; best = _g.copy(_pa); } } if (best) this._spot(b, t, _o.copy(_g));
  }
  _spot(b, t, at) {
    const over = _x.subVectors(at, t.a).dot(t.n); if (over > b.r) return false; const within = nearest(at, t, _c); let deep; if (within) { if (over < -.5) return false; _n.copy(t.n); deep = b.r - over; } else { if (over < 0) return false; _n.subVectors(at, _c); const d = _n.length(); if (d >= b.r || d < 1e-7) return false; _n.divideScalar(d); deep = b.r - d; }
    this._push(b, _e.copy(_c), _n, deep); b.ends(); return true;
  }
  _push(b, at, n, deep) {
    const hit = this._hits[this._used] ??= {b: null, n: V(), r: V(), before: 0}; this._used++; hit.b = b; hit.n.copy(n); hit.r.subVectors(at, b.p); hit.before = _z.crossVectors(b.w, hit.r).add(b.v).dot(n); const up = hit.n, r = hit.r; _pb.copy(r).applyQuaternion(_qi.copy(b.q).conjugate()); pull(b, r, null, null, up, deep);
    // It does not slide as long as it is pressed hard enough.
    const way = _pa.copy(_pb).applyQuaternion(b.q).add(b.p).sub(_g2.copy(_pb).applyQuaternion(b.q0).add(b.p0)); way.addScaledVector(up, -way.dot(up)); const far = way.length(); if (far > 1e-7) { way.divideScalar(far); pull(b, r, null, null, _h.copy(way), -Math.min(far, FRICTION * deep)); }
  }

  /** The bones, from the bodies. Lengths stay those of the skeleton. */
  _write() {
    const {parts} = this, rising = this.state === 'rising', x = rising && this._long > 0 ? Math.min(1, this._blend / this._long) : 0, k = x * x * (3 - 2 * x), root = parts[0], set = (i, b) => { this._pose[i].q.copy(b.quaternion); this._pose[i].p.copy(b.position); };
    if (!rising) this.limp ??= new Map(); const limp = this.limp; if (!rising) for (const b of parts) { const above = parts[b.part.parent], q = _qd.copy(b.q).multiply(b.turned); if (above) { const p = _qi.copy(above.q).multiply(b.over); q.premultiply(p.conjugate()); } let e = limp.get(b.bone); if (!e) limp.set(b.bone, e = Q()); e.copy(q); }
    const parent = root.bone.parent; if (parent) parent.updateWorldMatrix(true, false); const at = _x.copy(root.origin).applyQuaternion(root.q).add(root.p); if (parent) at.applyMatrix4(_m.copy(parent.matrixWorld).invert()); const base = parent ? rotationOf(parent.matrixWorld, _q3).conjugate() : _q3.identity();
    this.bones.forEach((b, i) => { const s = this._pose[i]; if (b === root.bone) { b.quaternion.copy(limp.get(b)).premultiply(base); b.position.copy(at); } else { const q = limp.get(b); if (q) b.quaternion.copy(q); else b.quaternion.copy(s.fq); b.position.copy(s.fp); } if (rising) { b.quaternion.slerp(s.aq, k); b.position.lerp(s.ap, k); } s.q.copy(b.quaternion); s.p.copy(b.position); });
    // The model stays where it was; what is seen lies somewhere else.
    const middle = this._bounds.isEmpty() ? null : this._bounds; if (middle) for (const s of this.skins) { s.updateWorldMatrix(true, false); s.boundingSphere ?? s.computeBoundingSphere(); middle.getBoundingSphere(s.boundingSphere); s.boundingSphere.radius += .5; s.boundingSphere.applyMatrix4(_m2.copy(s.matrixWorld).invert()); }
  }
  /** Its capsules, to look at: scene.add(doll.helper()). */
  helper() {
    const group = new Group(), colors = {root: 0xffffff, spine: 0xffffff, head: 0xffff40, shoulder: 0x40c0ff, elbow: 0x4080ff, hand: 0x8060ff, hip: 0x40ff80, knee: 0x80c040, foot: 0xc0a040}; group.userData.sight = false; for (const b of this.parts) { const m = b.bone.matrixWorld, r = b.part.r * m.getMaxScaleOnAxis(), h = _x.copy(b.part.a).applyMatrix4(m).distanceTo(_y.copy(b.part.b).applyMatrix4(m)), mesh = new Mesh(new CapsuleGeometry(r, h, 4, 10), new MeshBasicMaterial({color: colors[b.part.kind] ?? 0xff80ff, wireframe: true, depthTest: false, transparent: true, opacity: .5})); mesh.raycast = () => { }; mesh.userData.sight = false; mesh.onBeforeRender = () => { }; mesh.matrixAutoUpdate = false; group.add(mesh); mesh.updateMatrixWorld = () => { const w = b.bone.matrixWorld; _x.copy(b.part.a).applyMatrix4(w); _y.copy(b.part.b).applyMatrix4(w); _n.subVectors(_y, _x).normalize(); mesh.matrixWorld.compose(_x.add(_y).multiplyScalar(.5), _q3.setFromUnitVectors(_z.set(0, 1, 0), _n), _ra.set(1, 1, 1)); }; } return group;
  }
}
const _st = [0, 0], _axis = V(), _g2 = V(), _h = V(), _q3 = Q(), _u = V(), _w1 = V(), _w2 = V(), _s = new Vector3();
const rotationOf = (m, q) => { m.decompose(_s, q, _u); return q; };
const onLine = (b, p, out) => { out.subVectors(b.b, b.a); const l = out.lengthSq(), t = l > 0 ? Math.min(1, Math.max(0, _y.subVectors(p, b.a).dot(out) / l)) : 0; return out.multiplyScalar(t).add(b.a); };
const angleAbout = (axis, p, q) => Math.atan2(_u.crossVectors(p, q).dot(axis), p.dot(q));
const hingeAngle = j => angleAbout(_axis.copy(j.axisA).applyQuaternion(j.a.q), _w1.copy(j.refA).applyQuaternion(j.a.q), _w2.copy(j.refB).applyQuaternion(j.b.q));
/** How far b is turned about its own length against a. Leaves that length in _axis. */
function twistOf(j) { _w1.copy(j.wayA).applyQuaternion(j.a.q); _axis.copy(j.wayB).applyQuaternion(j.b.q); if (_w1.dot(_axis) < -.8) return 0; _axis.add(_w1).normalize(); _w1.copy(j.refA).applyQuaternion(j.a.q); _w1.addScaledVector(_axis, -_w1.dot(_axis)); _w2.copy(j.refB).applyQuaternion(j.b.q); _w2.addScaledVector(_axis, -_w2.dot(_axis)); return angleAbout(_axis, _w1, _w2); }
