// Writes src/hero.glb: a simple person (1.7 m, the feet at the origin, facing +z) with 17 bones and six clips, from nothing but
// numbers. The game only needs the .glb; run this to change it:  node make-model.mjs <folder of three.js r174> [out.glb]
import {writeFileSync} from 'node:fs';
import {fileURLToPath, pathToFileURL} from 'node:url';
import {registerHooks} from 'node:module';
import {resolve} from 'node:path';

const three = pathToFileURL(resolve(process.argv[2] ?? 'node_modules/three') + '/');
registerHooks({resolve: (name, context, next) => next(name === 'three' ? new URL('build/three.module.js', three).href
  : name.startsWith('three/addons/') ? new URL('examples/jsm/' + name.slice(13), three).href : name, context)});
const THREE = await import('three'), {GLTFExporter} = await import('three/addons/exporters/GLTFExporter.js');
const {Vector3, Quaternion, Euler, Matrix4} = THREE, V = (x, y, z) => new Vector3(x, y, z), mix = THREE.MathUtils.lerp, ease = THREE.MathUtils.smoothstep;

// ---- Bones: name, parent, joint in the rest pose (standing straight, arms down; left is +x) ----
const THIGH = 0.42, SHIN = 0.38, ANKLE = 0.08, HIP = V(0.09, 0.88, 0);
const joints = {hips: [null, 0, 0.92, 0], spine: ['hips', 0, 1.02, 0], chest: ['spine', 0, 1.16, 0], neck: ['chest', 0, 1.39, -0.01], head: ['neck', 0, 1.46, 0]};
for (const [s, x] of [['L', 1], ['R', -1]]) Object.assign(joints, {
  ['upperArm' + s]: ['chest', 0.2 * x, 1.335, -0.01], ['foreArm' + s]: ['upperArm' + s, 0.2 * x, 1.075, -0.01], ['hand' + s]: ['foreArm' + s, 0.2 * x, 0.84, -0.01],
  ['thigh' + s]: ['hips', HIP.x * x, HIP.y, 0], ['shin' + s]: ['thigh' + s, HIP.x * x, HIP.y - THIGH, 0], ['foot' + s]: ['shin' + s, HIP.x * x, ANKLE, 0]});
const names = Object.keys(joints), at = name => V(...joints[name].slice(1));
const bones = names.map(name => Object.assign(new THREE.Bone(), {name}));
names.forEach((name, i) => {
  const parent = joints[name][0];
  bones[i].position.copy(at(name));
  if (parent) { bones[i].position.sub(at(parent)); bones[names.indexOf(parent)].add(bones[i]); }
});

// ---- Skin: closed shapes made of rings; each ring is tied to one bone, or to two around a joint ----
const position = [], skinIndex = [], skinWeight = [], groups = [[], [], [], []], SHIRT = 0, TROUSERS = 1, SKIN = 2, DARK = 3, SEGMENTS = 12;
function vertex(p, tie) {
  position.push(p.x, p.y, p.z);
  skinIndex.push(names.indexOf(tie[0]), names.indexOf(tie[1] ?? tie[0]), 0, 0); skinWeight.push(1 - (tie[2] ?? 0), tie[2] ?? 0, 0, 0);
  return position.length / 3 - 1;
}
// rings: {c: centre, a, b: the two half axes as vectors, tie: [bone, other bone, its part], floor: not below this height}
function loft(rings, material) {
  const rows = rings.map(({c, a, b, tie, floor = -9}) => Array.from({length: SEGMENTS}, (_, i) => {
    const t = i / SEGMENTS * 2 * Math.PI, p = c.clone().addScaledVector(a, Math.cos(t)).addScaledVector(b, Math.sin(t));
    p.y = Math.max(p.y, floor); return vertex(p, tie);
  }));
  const out = groups[material], quad = (i, j, k, l) => out.push(i, k, j, i, l, k);
  for (let r = 0; r + 1 < rows.length; r++) for (let i = 0; i < SEGMENTS; i++) { const j = (i + 1) % SEGMENTS; quad(rows[r][i], rows[r + 1][i], rows[r + 1][j], rows[r][j]); }
  const first = vertex(rings[0].c, rings[0].tie), last = vertex(rings.at(-1).c, rings.at(-1).tie), end = rows.at(-1);
  for (let i = 0; i < SEGMENTS; i++) { const j = (i + 1) % SEGMENTS; out.push(first, rows[0][j], rows[0][i], last, end[i], end[j]); }
}
// Upright shapes: [y, half width, half depth, tie, z]
const upright = (x, list, material) => loft(list.map(([y, w, d, tie, z = 0]) => ({c: V(x, y, z), a: V(w, 0, 0), b: V(0, 0, -d), tie})), material);
const ball = (c, w, h, d, tie, material, rows = 9) => loft(Array.from({length: rows}, (_, i) => {
  const t = (i + 0.35) / (rows - 0.3) * Math.PI;
  return {c: V(c.x, c.y - h * Math.cos(t), c.z), a: V(w * Math.sin(t), 0, 0), b: V(0, 0, -d * Math.sin(t)), tie};
}), material);
upright(0, [[0.8, 0.07, 0.07, ['hips']], [0.83, 0.135, 0.1, ['hips']], [0.89, 0.165, 0.118, ['hips']], [0.96, 0.16, 0.115, ['hips']], [1.0, 0.15, 0.105, ['hips']]], TROUSERS);
upright(0, [[0.945, 0.172, 0.126, ['hips']], [0.955, 0.176, 0.13, ['hips']], [1.0, 0.166, 0.12, ['hips', 'spine', 0.4]], [1.05, 0.16, 0.114, ['spine']], [1.11, 0.163, 0.115, ['spine', 'chest', 0.35]],
  [1.18, 0.174, 0.12, ['spine', 'chest', 0.8]], [1.25, 0.186, 0.122, ['chest'], 0.004], [1.31, 0.19, 0.114, ['chest'], 0.002], [1.355, 0.168, 0.098, ['chest'], -0.004], [1.385, 0.115, 0.08, ['chest'], -0.008], [1.405, 0.062, 0.062, ['chest'], -0.008]], SHIRT);
upright(0, [[1.37, 0.05, 0.052, ['chest'], -0.008], [1.41, 0.048, 0.05, ['neck'], -0.006], [1.47, 0.048, 0.05, ['head']]], SKIN);
ball(V(0, 1.565, 0.012), 0.118, 0.137, 0.128, ['head'], SKIN, 11);
// Hair: a cap over the top and back of the head; the eyes.
loft(Array.from({length: 9}, (_, i) => { const t = (i + 0.2) / 8.4 * 1.9, s = Math.sin(t); return {c: V(0, 1.572 + 0.143 * Math.cos(t), -0.012 - 0.02 * (1 - Math.cos(t))), a: V(-0.127 * s, 0, 0), b: V(0, -0.045 * s, -0.128 * s), tie: ['head']}; }), DARK);
for (const x of [-0.043, 0.043]) ball(V(x, 1.565, 0.132), 0.013, 0.02, 0.01, ['head'], DARK, 5);
for (const [s, x] of [['L', 1], ['R', -1]]) {
  const u = 'upperArm' + s, f = 'foreArm' + s, h = 'hand' + s, t = 'thigh' + s, k = 'shin' + s, g = 'foot' + s, X = 0.2 * x, L = HIP.x * x;
  upright(X, [[1.16, 0.057, 0.06, [u], -0.01], [1.165, 0.061, 0.064, [u], -0.01], [1.24, 0.062, 0.066, [u], -0.01], [1.31, 0.064, 0.068, [u], -0.01], [1.355, 0.055, 0.06, [u], -0.01], [1.385, 0.03, 0.036, [u], -0.01]], SHIRT);
  upright(X, [[0.82, 0.027, 0.03, [f, h, 0.7], -0.01], [0.86, 0.028, 0.031, [f, h, 0.2], -0.01], [0.95, 0.037, 0.038, [f], -0.01], [1.02, 0.041, 0.041, [f], -0.01], [1.05, 0.041, 0.041, [f, u, 0.25], -0.01], [1.075, 0.041, 0.041, [f, u, 0.5], -0.01],
    [1.1, 0.042, 0.042, [f, u, 0.75], -0.01], [1.14, 0.045, 0.045, [u], -0.01], [1.2, 0.046, 0.046, [u], -0.01]], SKIN);
  ball(V(X, 0.785, 0), 0.027, 0.065, 0.044, [h], SKIN, 7);
  ball(V(X - 0.022 * x, 0.8, 0.032), 0.014, 0.036, 0.016, [h], SKIN, 5);                                      // thumb
  upright(L, [[0.095, 0.056, 0.06, [k]], [0.105, 0.06, 0.064, [k]], [0.2, 0.06, 0.066, [k], -0.004], [0.32, 0.068, 0.074, [k], -0.008], [0.4, 0.068, 0.071, [k], -0.002], [0.43, 0.069, 0.071, [k, t, 0.25]], [0.46, 0.07, 0.071, [k, t, 0.5]],
    [0.49, 0.071, 0.072, [k, t, 0.75]], [0.53, 0.073, 0.075, [t]], [0.65, 0.08, 0.086, [t]], [0.76, 0.084, 0.094, [t]], [0.83, 0.082, 0.094, [t, 'hips', 0.3]], [0.89, 0.07, 0.085, [t, 'hips', 0.6]]], TROUSERS);
  loft([[-0.082, 0.026, 0.045, 0.03], [-0.074, 0.038, 0.047, 0.05], [-0.03, 0.044, 0.053, 0.058], [0.02, 0.046, 0.05, 0.055], [0.07, 0.049, 0.04, 0.042], [0.12, 0.049, 0.034, 0.034], [0.16, 0.043, 0.031, 0.026], [0.185, 0.026, 0.03, 0.014]]
    .map(([z, w, y, r], i) => ({c: V(L, y, z), a: V(w, 0, 0), b: V(0, r, 0), tie: [g], floor: i === 7 ? 0.014 : i === 6 ? 0.004 : 0})), DARK);
}
const geometry = new THREE.BufferGeometry();
geometry.setAttribute('position', new THREE.Float32BufferAttribute(position, 3));
geometry.setAttribute('skinIndex', new THREE.Uint8BufferAttribute(skinIndex, 4)); geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute(skinWeight, 4));
geometry.setIndex(groups.flat());
let start = 0; groups.forEach((list, i) => { geometry.addGroup(start, list.length, i); start += list.length; });
geometry.computeVertexNormals();
const materials = [['shirt', 0xd9622b, 0.85], ['trousers', 0x39465a, 0.9], ['skin', 0xe3ab82, 0.65], ['dark', 0x2a2523, 0.7]].map(([name, color, roughness]) => new THREE.MeshStandardMaterial({name, color, roughness}));
const mesh = new THREE.SkinnedMesh(geometry, materials);
mesh.name = 'body';
const hero = new THREE.Group(); hero.name = 'hero'; hero.add(bones[0], mesh); hero.updateMatrixWorld(true);
mesh.bind(new THREE.Skeleton(bones));

// ---- Poses. Angles in radians: about x, + leans the body forward, swings an arm or a leg back, puts the toes down. ----
// foot: {z: where its sole is flat, y: lift, pitch, x: aside}. It turns on its toe or heel, so what is on the ground stays there.
const TOE = 0.165, HEEL = -0.07, stand = {z: 0, y: 0, pitch: 0, x: 0};
let overreach = 0;
function pose({hips = [0, 0, 0], tilt = [0, 0, 0], spine = [0, 0, 0], chest = [0, 0, 0], head = [0, 0, 0], feet = [stand, stand], arms = [[0, 0.1, 0.2], [0, 0.1, 0.2]], knees = 0.12}) {
  const q = {}, turn = a => new Quaternion().setFromEuler(new Euler(...a, 'YXZ'));
  q.hips = turn(tilt); q.spine = turn(spine); q.chest = turn(chest); q.neck = turn(head.map(v => v / 2)); q.head = turn(head.map(v => v / 2));
  const centre = at('hips').add(V(...hips));
  ['L', 'R'].forEach((s, i) => {
    const side = i ? -1 : 1, {z, y, pitch, x} = feet[i], pivot = pitch > 0 ? TOE : HEEL;
    const hip = at('thigh' + s).sub(at('hips')).applyQuaternion(q.hips).add(centre), foot = turn([pitch, side * 0.08, 0]);
    const ankle = V(0, ANKLE, -pivot).applyQuaternion(turn([pitch, 0, 0])).add(V(side * (HIP.x + x), y, z + pivot));
    const down = ankle.clone().sub(hip), far = down.length(), reach = Math.min(far, (THIGH + SHIN) * 0.9995); overreach = Math.max(overreach, far - reach); down.normalize();
    const front = V(side * knees, 0, 1).applyQuaternion(q.hips); front.addScaledVector(down, -front.dot(down)).normalize();
    const bend = Math.acos((THIGH * THIGH + reach * reach - SHIN * SHIN) / (2 * THIGH * reach)), axis = front.clone().cross(down);
    const along = d => { const Y = d.clone().negate(); return new Quaternion().setFromRotationMatrix(new Matrix4().makeBasis(axis, Y, axis.clone().cross(Y))); };
    const thigh = down.clone().multiplyScalar(Math.cos(bend)).addScaledVector(front, Math.sin(bend));
    const thighTurn = along(thigh), shinTurn = along(down.clone().multiplyScalar(reach).addScaledVector(thigh, -THIGH).normalize());
    q['thigh' + s] = q.hips.clone().invert().multiply(thighTurn); q['shin' + s] = thighTurn.clone().invert().multiply(shinTurn); q['foot' + s] = shinTurn.clone().invert().multiply(foot);
    const [swing, out, elbow, inward = 0.25] = arms[i];
    q['upperArm' + s] = turn([swing, 0, 0]).multiply(turn([0, 0, side * out])).multiply(turn([0, -side * inward, 0]));
    q['foreArm' + s] = turn([-elbow, 0, 0]); q['hand' + s] = turn([-0.1, 0, 0]);
  });
  return {centre, q};
}
function clip(name, seconds, keys, at01) {
  const times = Array.from({length: keys + 1}, (_, i) => i / keys * seconds), poses = times.map((_, i) => pose(at01(i / keys))), tracks = [];
  tracks.push(new THREE.VectorKeyframeTrack('hips.position', times, poses.flatMap(p => p.centre.toArray())));
  for (const bone of names) {
    const list = poses.map(p => p.q[bone]);
    list.forEach((v, i) => { if (i && v.dot(list[i - 1]) < 0) v.set(-v.x, -v.y, -v.z, -v.w); });
    const still = list.every(v => v.angleTo(list[0]) < 1e-5);
    tracks.push(new THREE.QuaternionKeyframeTrack(bone + '.quaternion', still ? [0] : times, (still ? [list[0]] : list).flatMap(v => v.toArray())));
  }
  return new THREE.AnimationClip(name, seconds, tracks);
}
// A gait: the left foot comes down at phase 0, the right one at 0.5. On the ground the foot goes back evenly by `step`.
const TAU = 2 * Math.PI, wave = (t, at = 0) => Math.cos(TAU * (t - at));
function gait({front, step, duty, strike, off, lift, liftAt, low, bob, bobAt, side, lean, twist, arm, elbow, elbowSwing, out}) {
  const foot = phase => {
    const t = ((phase % 1) + 1) % 1, back = front - step;
    if (t <= duty) { const u = t / duty; return {x: side, y: 0, z: front - step * u, pitch: u < 0.25 ? -strike * (1 - ease(u, 0, 0.25)) : off * Math.pow(ease(u, 0.45, 1), 1.3)}; }
    const u = (t - duty) / (1 - duty), v = -step * (1 - duty) / duty, u2 = u * u, u3 = u2 * u;       // back to the front, starting and ending at the ground's speed
    const z = (2 * u3 - 3 * u2 + 1) * back + (u3 - 2 * u2 + u) * v + (3 * u2 - 2 * u3) * front + (u3 - u2) * v;
    const up = Math.sin(Math.PI * Math.pow(u, Math.log(0.5) / Math.log(liftAt)));
    return {x: side, y: lift * Math.pow(up, 1.4), z, pitch: mix(off * (1 + 0.35 * Math.sin(Math.PI * Math.min(1, u * 2))) * (1 - ease(u, 0.1, 0.75)), -strike, ease(u, 0.55, 1))};
  };
  return t => ({
    hips: [0.012 * Math.sin(TAU * (t - 0.0)) , low + bob * Math.cos(2 * TAU * (t - bobAt)), 0], tilt: [lean * 0.35, -twist * wave(t), 0.03 * Math.sin(TAU * t)],
    spine: [lean * 0.4, twist * wave(t), 0], chest: [lean * 0.35, twist * 0.9 * wave(t), 0], head: [-lean * 0.9, -twist * 0.9 * wave(t), 0],
    feet: [foot(t), foot(t - 0.5)],
    arms: [0, 0.5].map(p => [arm[0] + arm[1] * wave(t, p + 0.02), out, elbow - elbowSwing * wave(t, p + 0.06), 0.35]), knees: 0.05});
}
const walk = {front: 0.3, step: 0.8, duty: 0.52, strike: 0.3, off: 0.85, lift: 0.07, liftAt: 0.4, low: -0.055, bob: 0.018, bobAt: 0.27, side: -0.02, lean: 0.1, twist: 0.13, arm: [-0.05, 0.55], elbow: 0.55, elbowSwing: 0.25, out: 0.1};
const run = {front: 0.25, step: 0.78, duty: 0.31, strike: 0.05, off: 0.95, lift: 0.3, liftAt: 0.42, low: -0.09, bob: 0.035, bobAt: 0.4, side: -0.045, lean: 0.27, twist: 0.2, arm: [-0.05, 0.85], elbow: 1.55, elbowSwing: 0.25, out: 0.16};
const cycles = {walk: walk.step / walk.duty, run: run.step / run.duty};
const idleFeet = [{z: 0.03, y: 0, pitch: 0, x: 0.03}, {z: -0.03, y: 0, pitch: 0, x: 0.03}];
const between = (a, b, t) => typeof a === 'number' ? mix(a, b, t) : Array.isArray(a) ? a.map((v, i) => between(v, b[i], t)) : Object.fromEntries(Object.keys(a).map(k => [k, between(a[k], b[k], t)]));
const push = {hips: [0, 0.02, 0.02], tilt: [0.08, 0, 0], spine: [0.02, 0, 0], chest: [-0.02, 0, 0], head: [-0.1, 0, 0], feet: [{z: -0.05, y: 0.03, pitch: 0.95, x: 0}, {z: -0.08, y: 0.03, pitch: 0.95, x: 0}], arms: [[-0.6, 0.25, 0.6, 0.3], [-0.6, 0.25, 0.6, 0.3]], knees: 0.1};
const air = {hips: [0, 0.02, 0], tilt: [0.1, 0, 0], spine: [0.1, 0, 0], chest: [0.05, 0, 0], head: [-0.2, 0, 0], feet: [{z: 0.17, y: 0.33, pitch: 0.25, x: 0}, {z: -0.26, y: 0.2, pitch: 0.9, x: 0}], arms: [[-0.75, 0.55, 0.9, 0.3], [-0.5, 0.6, 0.9, 0.3]], knees: 0.1};
const drop = {hips: [0, 0.02, 0], tilt: [0.05, 0, 0], spine: [0.06, 0, 0], chest: [0.06, 0, 0], head: [0.08, 0, 0], feet: [{z: 0.1, y: 0.12, pitch: 0.35, x: 0.03}, {z: -0.14, y: 0.17, pitch: 0.6, x: 0.03}], arms: [[-0.35, 1.1, 0.6, 0.3], [-0.2, 1.15, 0.6, 0.3]], knees: 0.15};
const rest = {hips: [0, -0.022, 0], tilt: [0, 0, 0], spine: [0.02, 0, 0], chest: [0.01, 0, 0], head: [-0.02, 0, 0], feet: idleFeet, arms: [[0.02, 0.13, 0.22, 0.3], [0.02, 0.13, 0.22, 0.3]], knees: 0.15};
const crouch = {hips: [0, -0.25, -0.05], tilt: [0.3, 0, 0], spine: [0.2, 0, 0], chest: [0.12, 0, 0], head: [-0.35, 0, 0], feet: idleFeet, arms: [[0.35, 0.4, 0.55, 0.3], [0.3, 0.4, 0.55, 0.3]], knees: 0.3};
const clips = [
  clip('idle', 3, 24, t => { const b = Math.sin(TAU * t), s = Math.sin(TAU * t - 1); return {...rest, hips: [0.008 * s, -0.022 + 0.003 * b, 0], spine: [0.02 - 0.012 * b, 0, -0.012 * s], chest: [0.01 - 0.02 * b, 0.02 * s, 0], head: [-0.02 + 0.025 * b, 0.05 * s, 0],
    arms: [0, 1].map(i => [0.02 + 0.02 * s, 0.13 + 0.02 * b, 0.22 + 0.03 * b, 0.3])}; }),
  clip('walk', 0.5, 32, gait(walk)), clip('run', 0.44, 32, gait(run)),
  clip('jump', 0.3, 12, t => between(push, air, ease(t, 0, 1))),
  clip('fall', 0.8, 16, t => { const s = Math.sin(TAU * t); return {...drop, arms: [[-0.35 + 0.12 * s, 1.1 + 0.1 * s, 0.6, 0.3], [-0.2 - 0.12 * s, 1.15 + 0.1 * s, 0.6, 0.3]], spine: [0.06, 0.04 * s, 0]}; }),
  clip('land', 0.45, 18, t => between(crouch, rest, ease(t, 0.22, 1) + (t < 0.22 ? 0.35 * Math.pow(1 - t / 0.22, 2) : 0))),
];
hero.userData = {cycles};                                      // metres walked in one round of the clip
if (overreach > 1e-3) throw new Error('A leg is too short for a pose by ' + overreach.toFixed(4) + ' m');

globalThis.FileReader ??= class { readAsArrayBuffer(blob) { blob.arrayBuffer().then(result => { this.result = result; this.onloadend(); }); } };   // Node has none
const out = process.argv[3] ?? fileURLToPath(new URL('src/hero.glb', import.meta.url)), glb = Buffer.from(await new GLTFExporter().parseAsync(hero, {binary: true, animations: clips}));
writeFileSync(out, glb);
console.log(`${out}: ${glb.length} bytes, ${geometry.index.count / 3} triangles, ${position.length / 3} vertices, ${bones.length} bones, one round: ${JSON.stringify(cycles)}`);
