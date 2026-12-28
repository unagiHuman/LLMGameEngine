// body.js and legs.js: nobody here has a clip. The figure of examples/js-character walks up steps, runs, looks at a lamp and strikes; a spider, a beetle and a dog go over stones.
// It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb).
//   ?at=3: that moment, in steps of 1/60 s. ?live=1: goes on. ?close=1: nearer.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';
import {Body} from '../js/engine/body.js';
import {Legs} from '../js/engine/legs.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(query.has('close') ? 15 : 27, innerWidth / innerHeight, .1, 100); scene.background = new THREE.Color(0xaec4d0); camera.position.set(3.5, 3.4, 12.5); camera.lookAt(query.has('close') ? 2.6 : -.2, .8, 0);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(6, 10, 4); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, {left: -9, right: 9, top: 9, bottom: -9}); scene.add(sun, new THREE.HemisphereLight(0xc0d8f0, 0x807060, 1.5));
const paint = (color, roughness = .8) => new THREE.MeshStandardMaterial({color, roughness}), solid = (geometry, material, x, y, z) => { const m = new THREE.Mesh(geometry, material); m.position.set(x, y, z); m.castShadow = m.receiveShadow = true; return m; };

// ---- The ground: a floor, steps, stones ----
const level = new THREE.Group(), grey = paint(0x8a938c), stone = paint(0x7a746a); level.add(solid(new THREE.BoxGeometry(60, 1, 60), paint(0x74806f), 0, -.5, 0));
const steps = i => i < 0 ? 0 : i < 6 ? (i + 1) * .17 : i < 9 ? 1.02 : 0; for (let i = 0; i < 9; i++) level.add(solid(new THREE.BoxGeometry(.36, steps(i), 1.4), grey, -4.4 + i * .36, steps(i) / 2, -1.4)); const stepUnder = x => Math.max(0, steps(Math.floor((x + 4.58) / .36)));
for (let i = 0; i < 70; i++) { const r = n => (Math.sin(i * 12.9898 + n * 78.233) * 43758.5453) % 1 * .5 + .5, s = solid(new THREE.DodecahedronGeometry(.16 + .14 * r(1), 0), stone, 3.3 + 3.4 * (r(2) - .5), -.05, -4 + 8 * r(3)); s.rotation.set(i, i * 2, i * 3); s.scale.y = .7; level.add(s); } scene.add(level); level.updateMatrixWorld(true);
const lamp = solid(new THREE.SphereGeometry(.12, 24, 12), new THREE.MeshStandardMaterial({color: 0xffe0a0, emissive: 0xffb040, emissiveIntensity: 2}), 0, 1.8, 0); scene.add(lamp);

// ---- People ----
const hero = await new GLTFLoader().loadAsync('hero.glb'); hero.scene.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; }); const person = (x, options = {}) => { const model = clone(hero.scene); model.position.x = x; scene.add(model); return new Body(model, {level, ...options}); };
const climber = person(-6), runner = person(-3.9), fighter = person(-.2), idler = person(1.1); idler.look(lamp); climber.object.position.z = -1.4; climber.object.rotation.y = Math.PI / 2; fighter.object.position.z = 2.2; idler.object.position.z = 2.6; idler.object.rotation.y = .3; fighter.object.rotation.y = 1.1;
const punch = [[.14, {rightUpperArm: {forward: -.5, raise: .3}, rightLowerArm: {bend: 2.1}, rightHand: {grip: 1}, chest: {turn: -.45}}], [.08, {rightUpperArm: {forward: 1.5}, rightLowerArm: {bend: .1}, rightHand: {grip: 1}, chest: {turn: .5}, hips: {turn: .3}}], [.1, {rightUpperArm: {forward: 1.45}, rightLowerArm: {bend: .2}, chest: {turn: .45}}], [.25]];

// ---- Animals out of blocks: a trunk and chains of bones that end on the floor ----
function animal({rows, high, wide, long, joints, color, feet}) {
  const model = new THREE.Group(), trunk = new THREE.Bone(), skin = paint(color, .6); trunk.name = 'trunk'; trunk.position.y = high; model.add(trunk); const body = solid(new THREE.SphereGeometry(1, 24, 16), skin, 0, .02, 0); body.scale.set(wide, wide * .8, long); trunk.add(body); const head = solid(new THREE.SphereGeometry(wide * .62, 20, 14), skin, 0, wide * .35, long + wide * .35); trunk.add(head); for (const s of [-1, 1]) trunk.add(solid(new THREE.SphereGeometry(wide * .13, 12, 8), paint(0x101010, .2), s * wide * .3, wide * .55, long + wide * .85));
  for (let r = 0; r < rows; r++) for (const s of [1, -1]) { let up = trunk, was = new THREE.Vector3(0, high, 0); const chain = joints(rows > 1 ? r / (rows - 1) * 2 - 1 : 0, s); chain.forEach((p, i) => { const b = new THREE.Bone(); b.position.copy(p).sub(was); up.add(b); if (i > 0) { const d = p.clone().sub(was), limb = solid(new THREE.CapsuleGeometry(feet * (1.25 - .2 * i), d.length(), 4, 10), skin, d.x / 2, d.y / 2, d.z / 2); limb.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.normalize()); up.add(limb); } up = b; was = p; }); }
  scene.add(model); return new Legs(model, {level});
}
const V = (x, y, z) => new THREE.Vector3(x, y, z), around = (h, out) => (row, s) => { const a = -row * 1.0, x = Math.cos(a) * s, z = Math.sin(a); return [V(x * .14, h, z * .16), V(x * out * .45, h * 2, z * out * .45), V(x * out * .8, h * 1.1, z * out * .85), V(x * out, 0, z * out * 1.1)]; };
const spider = animal({rows: 4, high: .42, wide: .2, long: .26, joints: around(.42, .85), color: 0x3a3038, feet: .026}), beetle = animal({rows: 3, high: .24, wide: .2, long: .3, joints: around(.24, .45), color: 0x2f5a78, feet: .024});
const dog = animal({rows: 2, high: .62, wide: .17, long: .42, joints: (row, s) => [V(s * .12, .58, -row * .36), V(s * .13, .33, -row * .36 + (row > 0 ? .1 : -.06)), V(s * .13, .13, -row * .36 + (row > 0 ? -.08 : .02)), V(s * .13, 0, -row * .36)], color: 0x9a6a3a, feet: .036}); // row -1 is in front
spider.object.position.set(2.5, 0, -1.6); beetle.object.position.set(3.5, 0, -.4); dog.object.position.set(4.4, 0, -2.4);

let t = 0; const around2 = (o, x, z, r, speed) => { const a = t * speed / r; o.position.set(x + Math.sin(a) * r, 0, z + Math.cos(a) * r); o.rotation.y = a + Math.PI / 2; };
function step() {
  const dt = 1 / 60; t += dt; climber.object.position.x = Math.min(-6 + 1.25 * t, -1.6); climber.object.position.y = stepUnder(climber.object.position.x); climber.update(dt);
  around2(runner.object, -3.4, 1.7, 1.3, 3.6); runner.update(dt); if (Math.abs(t % 1.4 - .7) < dt / 2) { fighter.act(punch, {mirror: Math.floor(t / 1.4) % 2 === 1}); } fighter.update(dt); lamp.position.set(.9 + 1.5 * Math.sin(t * .9 + .4), 1.7 + .5 * Math.sin(t * 1.7), 4); idler.update(dt);
  for (const [legs, speed, turn] of [[spider, .8, .12], [beetle, .5, -.1], [dog, 1.1, 0]]) { const o = legs.object; o.rotation.y = turn * Math.sin(t); o.position.x += Math.sin(o.rotation.y) * speed * dt; o.position.z += Math.cos(o.rotation.y) * speed * dt; legs.update(dt); }
}
const all = {climber, runner, fighter, idler, spider, beetle, dog}, sum = () => { let h = 2166136261; const v = new THREE.Vector3(); scene.updateMatrixWorld(true); for (const b of Object.values(all)) b.object.traverse(o => { if (o.isBone) for (const x of v.setFromMatrixPosition(o.matrixWorld).toArray()) h = Math.imul(h ^ Math.round(x * 1000), 16777619); }); return (h >>> 0).toString(16); };
const start = performance.now(); for (let i = Math.round((query.get('at') ?? 3) * 60); i > 0; i--) step(); const ms = performance.now() - start; globalThis.all = all; let drawn = 0;
renderer.setAnimationLoop(() => { if (query.has('live')) step(); renderer.render(scene, camera); if (++drawn === 5) { console.log(`LEGS at ${t.toFixed(2)} sum ${sum()} climber ${climber.object.position.y.toFixed(2)} high, ${(ms / Math.max(1, t * 60)).toFixed(2)} ms a step GL error ${renderer.getContext().getError()}`); globalThis.__done = true; } });
