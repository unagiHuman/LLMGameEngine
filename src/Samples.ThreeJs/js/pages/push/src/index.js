// character.js in a scene: a lift, a turntable and a raft carry people and a crate; one pushes a crate, one pulls one, two push a heavy one, one walks over a crate, one kicks small ones aside.
// It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb).
//   ?at=5: that moment, in steps of 1/60 s. ?view=<name>: lift, table, raft, push, pull, two, over. ?check=1: the numbers. ?live=1: goes on; the one in red is yours: WASD or arrows, Shift, Space, E takes hold and lets go.
import * as THREE from 'three';
import * as CANNON from 'cannon-es';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';
import {Animator} from '../js/engine/animator.js';
import {Character} from '../js/engine/character.js';
import {Limbs} from '../js/engine/limbs.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(30, innerWidth / innerHeight, .1, 200); scene.background = new THREE.Color(0xb6cad6); scene.fog = new THREE.Fog(0xb6cad6, 30, 80);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(-6, 11, 8); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096); sun.shadow.normalBias = .02; Object.assign(sun.shadow.camera, {left: -13, right: 13, top: 11, bottom: -9}); scene.add(sun, new THREE.HemisphereLight(0xc4daf0, 0x85745f, 1.5));

// Pictures drawn here: planks for crates, tiles for the floor.
const paint = (w, h, draw) => { const c = document.createElement('canvas'); c.width = w; c.height = h; draw(c.getContext('2d')); const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 8; return t; };
const planks = paint(256, 256, g => { for (let i = 0; i < 5; i++) { g.fillStyle = `hsl(32 ${38 + i % 3 * 5}% ${46 + (i * 7) % 5 * 3}%)`; g.fillRect(0, i * 51.2, 256, 51.2); g.fillStyle = '#4a3218'; g.fillRect(0, i * 51.2, 256, 3); } g.strokeStyle = '#8a6334'; g.lineWidth = 30; g.strokeRect(15, 15, 226, 226); g.strokeStyle = '#4a3218'; g.lineWidth = 2; g.strokeRect(31, 31, 194, 194); });
const tiles = paint(256, 256, g => { g.fillStyle = '#8b9692'; g.fillRect(0, 0, 256, 256); g.fillStyle = '#95a09b'; g.fillRect(0, 0, 128, 128); g.fillRect(128, 128, 128, 128); g.strokeStyle = '#77827e'; g.lineWidth = 2; g.strokeRect(1, 1, 254, 254); }); tiles.wrapS = tiles.wrapT = THREE.RepeatWrapping; tiles.repeat.set(30, 30);
const wood = new THREE.MeshStandardMaterial({map: planks, roughness: .85}), steel = new THREE.MeshStandardMaterial({color: 0xd8a93a, roughness: .55, metalness: .2}), stone = new THREE.MeshStandardMaterial({color: 0xa7aca4, roughness: .95});

// The level and the world, as they are usually written. The people are told of neither lift nor crate.
const level = new THREE.Group(), world = new CANNON.World({gravity: new CANNON.Vec3(0, -9.82, 0)}); scene.add(level);
const floor = new THREE.Mesh(new THREE.PlaneGeometry(120, 120), new THREE.MeshStandardMaterial({map: tiles, roughness: .95})); floor.rotation.x = -Math.PI / 2; floor.receiveShadow = true; level.add(floor); const ground = new CANNON.Body({mass: 0, shape: new CANNON.Plane()}); ground.quaternion.setFromEuler(-Math.PI / 2, 0, 0); ground.aabbNeedsUpdate = true; world.addBody(ground);
const crates = [], mesh = (geometry, material, x, y, z) => { const m = new THREE.Mesh(geometry, material); m.position.set(x, y, z); m.castShadow = m.receiveShadow = true; level.add(m); return m; };
const crate = (w, h, d, mass, x, y, z) => { const body = new CANNON.Body({mass, shape: new CANNON.Box(new CANNON.Vec3(w / 2, h / 2, d / 2)), position: new CANNON.Vec3(x, y + h / 2, z)}); world.addBody(body); const c = {body, mesh: mesh(new THREE.BoxGeometry(w, h, d), wood, x, y + h / 2, z)}; crates.push(c); return c; };
const lift = mesh(new THREE.BoxGeometry(3, .2, 2.4), steel, -7.5, .1, -3.5), carrier = new CANNON.Body({type: CANNON.Body.KINEMATIC, mass: 0, shape: new CANNON.Box(new CANNON.Vec3(1.5, .1, 1.2)), position: new CANNON.Vec3(-7.5, .1, -3.5)}); world.addBody(carrier); // a crate rides on it: so it is in the world as well
for (const x of [-9.15, -5.85]) mesh(new THREE.BoxGeometry(.18, 4.4, .18), stone, x, 2.2, -4.8); const ledge = mesh(new THREE.BoxGeometry(3.4, .2, 1.6), stone, -7.5, 2.3, -5.6);
const table = mesh(new THREE.CylinderGeometry(2, 2, .16, 48), steel, -2, .08, -3.5), mark = new THREE.Mesh(new THREE.BoxGeometry(3.6, .02, .3), stone); mark.position.y = .085; table.add(mark);
const raft = mesh(new THREE.BoxGeometry(2, .3, 2), steel, 4, .15, -3.5);

const pushed = crate(1, 1, 1, 20, -5.4, 0, .4), pulled = crate(1, .9, 1, 25, 5, 0, .4), heavy = crate(1.6, 1.3, 2.2, 90, -5, 0, 3), low = crate(1.8, .3, 1.6, 40, 3.2, 0, 3.2), cargo = crate(.9, .9, .9, 20, -8.2, .2, -3.4);
crate(.8, .8, .8, 15, 8, 0, -1.2); crate(.8, .8, .8, 15, 8.1, .8, -1.2); for (let i = 0; i < 6; i++) crate(.24, .24, .24, 1, 5.6 + (i % 3) * .5, 0, 2.7 + (i % 2) * .5);

const {scene: figure, animations} = await new GLTFLoader().loadAsync('hero.glb'); figure.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; });
const make = (name, moves) => new THREE.AnimationClip(name, -1, Object.entries(moves).map(([bone, [x, y, z]]) => { const q = figure.getObjectByName(bone).quaternion.clone().multiply(new THREE.Quaternion().setFromEuler(new THREE.Euler(x, y, z))).toArray(); return new THREE.QuaternionKeyframeTrack(`${bone}.quaternion`, [0, .5], [...q, ...q]); }));
const shove = make('shove', {spine: [.22, 0, 0], upperArmR: [-1.35, 0, 0], upperArmL: [-1.35, 0, 0], foreArmR: [-.35, 0, 0], foreArmL: [-.35, 0, 0]}), haul = make('haul', {spine: [-.12, 0, 0], upperArmR: [-1.15, 0, 0], upperArmL: [-1.15, 0, 0], foreArmR: [-.15, 0, 0], foreArmL: [-.15, 0, 0]});
const people = {}, all = [];
function person(name, x, z, facing, act, y = 0) {
  const model = clone(figure); model.position.set(x, y, z); model.rotation.y = facing; scene.add(model);
  if (name === 'over') model.traverse(o => { if (o.isMesh) { o.material = o.material.clone(); o.material.color?.set(0xd2452f); } });
  const hero = new Character(model, {level, physics: world, others: all}); all.push(hero);
  const anim = new Animator(model, [...animations, shove, haul], {move: {Idle: 0, Walk: 1.6, Run: 5}, states: {jump: {clip: 'Jump', once: true, when: v => !v.grounded && v.up > 0}, fall: {clip: 'Fall', when: v => !v.grounded}, land: {clip: 'Land', whole: true, when: v => v.landed}}});
  const limbs = query.get('limbs') === '0' ? null : new Limbs(hero); // hands on the boxes, feet on the ground
  return people[name] = {name, model, hero, anim, limbs, act, arms: null, clip: ''};
}
const right = Math.PI / 2;
person('lift', -6.8, -3.4, .3, () => ({}), .2); person('table', -2.9, -3.5, .8, () => ({}), .16); person('table2', -1, -3.2, -.6, () => ({}), .16);
person('raft', 4, -2.9, .2, (t, p) => { if (Math.abs(t % 3 - 2) < .008) p.hero.jump(); return {}; }, .3);
person('push', -6.6, .4, right, t => ({x: t > .4 ? 1 : 0}));
person('pull', 6, .4, -right, (t, p) => { if (t > .3 && !p.did) { p.did = true; p.hero.grab(); } if (t > 2.7) p.hero.letGo(); return {x: t > .5 && t < 2.7 ? 1 : 0}; });
person('two', -6.4, 2.4, right, t => ({x: t > .4 ? 1 : 0})); person('two2', -6.4, 3.6, right, t => ({x: t > .4 ? 1 : 0}));
person('over', -1, 3.2, right, t => ({x: t > 1.6 && t < 4.6 ? 1 : 0}));

const keys = new Set(); if (query.has('live')) { addEventListener('keydown', e => { if (e.repeat) return; keys.add(e.code); const {hero} = people.over; if (e.code === 'Space') hero.jump(); if (e.code === 'KeyE') hero.holding ? hero.letGo() : hero.grab(); }); addEventListener('keyup', e => { keys.delete(e.code); if (e.code === 'Space') people.over.hero.releaseJump(); }); people.over.act = () => { const on = (...k) => k.some(c => keys.has(c)) ? 1 : 0; return {x: on('KeyD', 'ArrowRight') - on('KeyA', 'ArrowLeft'), z: on('KeyS', 'ArrowDown') - on('KeyW', 'ArrowUp'), run: !!on('ShiftLeft', 'ShiftRight')}; }; }
let t = 0, spent = 0, frames = 0;
const rise = time => .1 + 2.2 * (.5 - .5 * Math.cos(Math.PI * Math.min(1, Math.max(0, (Math.abs((time + 6) % 12 - 6) - .5) / 4.5))));
function step(dt) {
  t += dt; carrier.velocity.y = (rise(t) - carrier.position.y) / dt; world.step(dt); lift.position.copy(carrier.position); table.rotation.y = t * .7; raft.position.x = 4 + 2 * Math.sin(t * 1.1);
  for (const {body, mesh} of crates) { mesh.position.copy(body.position); mesh.quaternion.copy(body.quaternion); }
  const at = performance.now(); for (const p of all) { const q = Object.values(people).find(q => q.hero === p); p.update(dt, q.act(t, q)); } spent += performance.now() - at; frames++;
  for (const p of Object.values(people)) { const v = p.hero.values, clip = v.holding ? 'haul' : v.pushing ? 'shove' : ''; if (clip !== p.clip) { p.arms?.stop(.2); p.arms = clip ? p.anim.play(clip, {part: 'upper', loop: true, fade: .2}) : null; p.clip = clip; } p.anim.update(dt, v); p.limbs?.update(dt); }
}
for (let i = 0, n = Math.round(60 * Number(query.get('at') ?? 3)); i < n; i++) step(1 / 60);
const views = {lift: [-7.5, 1.4, -3.5], table: [-2, .9, -3.5], raft: [4, 1, -3.5], push: null, pull: null, two: null, over: null}, name = query.get('view');
function look() { if (name in views) { const p = people[name].model.position, [x, y, z] = views[name] ?? [p.x, .8, p.z]; camera.position.set(x + 2, y + 1.7, z + 8); camera.lookAt(x, y, z); } else { camera.position.set(.6, 7.6, 17.2); camera.lookAt(.1, .7, -.6); } }
globalThis.__at = when => { while (t < when - 1e-6) step(1 / 60); look(); renderer.render(scene, camera); return renderer.domElement.toDataURL(); };
const f = v => v.toFixed(3), sum = () => { let h = 2166136261; for (const {position: p, heading} of all) for (const v of [p.x, p.y, p.z, heading]) h = Math.imul(h ^ Math.round(v * 1e3), 16777619); return (h >>> 0).toString(16); };
function say() {
  const P = people, on = (p, thing, top) => f(p.model.position.y - thing.position.y - top); console.log(`PUSH at ${t.toFixed(2)} sum ${sum()} ms ${(spent / frames).toFixed(2)} GL error ${renderer.getContext().getError()}`);
  if (query.has('check')) console.log(`PUSH lift ${on(P.lift, lift, .1)} cargo ${f(cargo.body.position.y - lift.position.y - .55)} table ${f(Math.hypot(P.table.model.position.x + 2, P.table.model.position.z + 3.5))} raft ${f(P.raft.model.position.x - raft.position.x)} push ${f(pushed.body.position.x)} pull ${f(pulled.body.position.x)} two ${f(heavy.body.position.x)} yaw ${f(heavy.body.quaternion.y)} over ${f(P.over.model.position.x)}`);
}
let drawn = 0; renderer.setAnimationLoop(() => { if (query.has('live')) step(1 / 60); look(); renderer.render(scene, camera); if (++drawn === 5) { say(); globalThis.__done = true; } });
