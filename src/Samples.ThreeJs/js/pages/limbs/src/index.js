// limbs.js: feet on stairs, slopes and steps, a hand on a rail, two hands on a tray that moves, somebody without a Character. The clips are only Idle and Walk.
// It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb).
//   ?at=5: that moment, in steps of 1/60 s. ?view=<name>: up, down, slope, across, step, tray, lamp, plain. ?limbs=0: the clips alone. ?check=1: the numbers. ?live=1: goes on.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';
import {Animator} from '../js/engine/animator.js';
import {Character} from '../js/engine/character.js';
import {Limbs} from '../js/engine/limbs.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(32, innerWidth / innerHeight, .1, 300); scene.background = new THREE.Color(0xc3d3dd); scene.fog = new THREE.Fog(0xc3d3dd, 30, 120);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(6, 12, 9); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096); sun.shadow.normalBias = .02; Object.assign(sun.shadow.camera, {left: -13, right: 13, top: 11, bottom: -11, far: 40}); scene.add(sun, new THREE.HemisphereLight(0xcfe0f0, 0x85786a, 1.4));

const level = new THREE.Group(), stone = new THREE.MeshStandardMaterial({color: 0xb3b1a6, roughness: .95}), dark = new THREE.MeshStandardMaterial({color: 0x8a8f8a, roughness: .95}), wood = new THREE.MeshStandardMaterial({color: 0x9a7346, roughness: .8}), brass = new THREE.MeshStandardMaterial({color: 0xd9a93a, roughness: .35, metalness: .6}); scene.add(level);
const box = (w, h, d, x, y, z, material = stone, parent = level) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material); m.position.set(x, y, z); m.castShadow = m.receiveShadow = true; parent.add(m); return m; };
box(80, 1, 80, 0, -.5, 0, dark);
for (let i = 0; i < 9; i++) box(3, .17 * (i + 1), .3, -7, .085 * (i + 1), 1.2 - i * .3); box(3, 1.53, 3, -7, .765, -3); // stairs: 17 cm high, 30 cm deep
const slope = box(5.4, .4, 7, -2.6, .55, -1.2); slope.rotation.x = .28; // 16 degrees
for (const [x, y, z, r] of [[1.8, .1, .2, .3], [2.2, .06, .55, -.4], [1.95, .17, -.25, .1]]) box(.5, y * 2, .5, x, y, z, stone).rotation.y = r; // stones
box(.36, .44, .5, 3.55, .22, .35, wood); // a low chest for one foot

const {scene: figure, animations} = await new GLTFLoader().loadAsync('hero.glb'); figure.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; });
const people = {}, all = [], bone = (model, name) => model.getObjectByName(name);
function person(name, x, y, z, facing, act, after) {
  const model = clone(figure); model.position.set(x, y, z); model.rotation.y = facing; scene.add(model);
  const hero = new Character(model, {level, others: all, walkSpeed: 1.6}); all.push(hero); const anim = new Animator(model, animations, {move: {Idle: 0, Walk: 1.6, Run: 5}}), limbs = query.get('limbs') === '0' ? null : new Limbs(hero);
  return people[name] = {name, model, hero, anim, limbs, act, after};
}
const back = Math.PI;
person('up', -7.5, 0, 2.6, back, () => ({z: -1})); person('down', -6.4, 1.53, -2.8, 0, () => ({z: 1}));
person('slope', -4, 0, 3.2, back, t => ({z: t < 2.6 ? -1 : 0})); person('across', -1.4, 1.4, -2, 1.2, () => ({}));
person('stones', 1.9, .3, .1, .2, () => ({}));
// One foot on the chest, a hand on the knee: any point will do.
const chest = person('step', 3.35, 0, 0, 0, () => ({})), knee = new THREE.Vector3(); chest.limbs?.hold('leftFoot', new THREE.Vector3(3.53, .52, .36), {fade: 0}).hold('leftHand', () => bone(chest.model, 'shinL').getWorldPosition(knee).add(new THREE.Vector3(0, .1, .02)), {fade: 0});
// A tray in both hands: the hands go where its handles are.
const tray = new THREE.Group(), grip = [.27, -.27].map(x => { const o = new THREE.Object3D(); o.position.set(x, .01, 0); tray.add(o); return o; }); box(.5, .03, .32, 0, 0, 0, wood, tray); for (const [x, z] of [[-.12, .02], [.1, -.05]]) { const m = new THREE.Mesh(new THREE.CylinderGeometry(.035, .03, .1, 20), brass); m.position.set(x, .065, z); m.castShadow = true; tray.add(m); } scene.add(tray);
const waiter = person('tray', 5.4, 0, 1.6, back * .5, t => ({x: Math.sin(t * .9) > 0 ? .7 : -.7})); waiter.limbs?.hold('leftHand', grip[0], {fade: 0}).hold('rightHand', grip[1], {fade: 0});
// A lamp that swings: the hand comes when he wants it, and lets go again.
const lamp = new THREE.Mesh(new THREE.SphereGeometry(.09, 32, 16), new THREE.MeshStandardMaterial({color: 0xffd98a, emissive: 0xffb030, emissiveIntensity: 1.2})); lamp.castShadow = true; const cord = box(.012, 1.6, .012, 0, .85, 0, dark, lamp); cord.castShadow = false; scene.add(lamp);
const lighter = person('lamp', 7.6, 0, -.6, 0, () => ({}));
// Nobody's Character: the page itself moves the model, over the same ground.
const plain = clone(figure), mixer = new Animator(plain, animations, {move: {Idle: 0, Walk: 1.6}}); plain.position.set(-3, 0, 0); scene.add(plain); const plainLimbs = query.get('limbs') === '0' ? null : new Limbs(plain, {level});

let t = 0, spent = 0, frames = 0; const tan = Math.tan(.28);
function step(dt) {
  t += dt; lamp.position.set(7.75 + .16 * Math.sin(t * 1.7), 1.42, -.22 + .08 * Math.sin(t * 2.3)); const at = [];
  for (const p of Object.values(people)) { p.hero.update(dt, p.act(t, p)); p.anim.update(dt, p.hero.values); }
  { const m = waiter.model; tray.position.set(0, 1.03 + .015 * Math.sin(t * 5), .36).applyQuaternion(m.quaternion).add(m.position); tray.quaternion.copy(m.quaternion); }
  if (lighter.limbs) { if (t > 1 && t < 4 && !lighter.held) { lighter.limbs.hold('leftHand', lamp, {fade: .4}); lighter.held = true; } if (t > 4 && lighter.held) { lighter.limbs.letGo('leftHand'); lighter.held = false; } }
  const z = 2.8 - ((t * 1.1) % 5.2); plain.position.set(-2.6, Math.max(0, .55 + .2 / Math.cos(.28) + (-1.2 - z) * tan), z); plain.rotation.y = back; mixer.update(dt, {speed: 1.1});
  const from = performance.now(); for (const p of Object.values(people)) p.limbs?.update(dt); plainLimbs?.update(dt); spent += performance.now() - from; frames++;
}
for (let i = 0, n = Math.round(60 * Number(query.get('at') ?? 2)); i < n; i++) step(1 / 60);
const name = query.get('view'), views = {up: [-4.4, .4, 1.4], down: [4.4, .5, 1.6], slope: [-3.4, .3, 3], across: [2, .2, 4.4], stones: [1, .2, 4.4], step: [3, .3, 3.4], tray: [1, .5, 4.4], lamp: [-1.7, .3, 4.2], plain: [4, .3, 2.2]};
function look() { if (views[name]) { const p = (people[name]?.model ?? plain).position, [x, y, z] = views[name]; camera.position.set(p.x + x, p.y + .85 + y, p.z + z); camera.lookAt(p.x, p.y + .85, p.z); } else { camera.position.set(.5, 6, 17.5); camera.lookAt(.3, .6, -.6); } }
globalThis.__at = when => { while (t < when - 1e-6) step(1 / 60); look(); renderer.render(scene, camera); return renderer.domElement.toDataURL(); };
const v = new THREE.Vector3(), f = x => x.toFixed(3), sum = () => { let h = 2166136261; for (const m of [...Object.values(people).map(p => p.model), plain]) for (const b of ['footL', 'footR', 'handL', 'handR', 'head']) { bone(m, b).getWorldPosition(v); for (const c of [v.x, v.y, v.z]) h = Math.imul(h ^ Math.round(c * 1e3), 16777619); } return (h >>> 0).toString(16); };
function say() { console.log(`LIMBS at ${t.toFixed(2)} sum ${sum()} ms ${(spent / frames).toFixed(2)} GL error ${renderer.getContext().getError()}`); if (query.has('check')) console.log(`LIMBS tray ${grip.map((g, i) => f(g.getWorldPosition(new THREE.Vector3()).distanceTo(bone(waiter.model, i ? 'handR' : 'handL').getWorldPosition(v)))).join(' ')} lamp ${f(lamp.position.distanceTo(bone(lighter.model, 'handL').getWorldPosition(v)))} feet ${Object.values(people).map(p => `${p.name} ${['footL', 'footR'].map(b => f(bone(p.model, b).getWorldPosition(v).y - p.model.position.y)).join(' ')}`).join(', ')}`); }
let drawn = 0; renderer.setAnimationLoop(() => { if (query.has('live')) step(1 / 60); look(); renderer.render(scene, camera); if (++drawn === 5) { say(); globalThis.__done = true; } });
