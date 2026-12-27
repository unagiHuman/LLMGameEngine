// character.js over an obstacle course by the sea: a ladder, a rock face, an edge to hang on, a low passage, deep water and a beach. Nobody is told of edges and water; the ladder and the rock face have userData.climb = true.
// It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb).
//   ?at=5: that moment, in steps of 1/60 s. ?view=<name>: ladder, side, rock, edge, low, swim, dive, beach. ?check=1: the numbers. ?live=1: goes on; the one in red is yours: WASD or arrows, Shift, Space, C crouches, lets go and dives.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';
import {Animator} from '../js/engine/animator.js';
import {Character} from '../js/engine/character.js';
import {Limbs} from '../js/engine/limbs.js';
import {Ocean} from '../js/engine/ocean.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(34, innerWidth / innerHeight, .1, 600); scene.background = new THREE.Color(0xa9c6da); scene.fog = new THREE.Fog(0xa9c6da, 60, 400);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(-9, 14, 10); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096); sun.shadow.normalBias = .03; Object.assign(sun.shadow.camera, {left: -16, right: 16, top: 14, bottom: -14, far: 60}); scene.add(sun, new THREE.HemisphereLight(0xc4daf0, 0x85745f, 1.5));

// The quay behind, the sea in front; at the right a beach.
const level = new THREE.Group(), wood = new THREE.MeshStandardMaterial({color: 0x9a7346, roughness: .85}), stone = new THREE.MeshStandardMaterial({color: 0xa9aaa0, roughness: .95}), dark = new THREE.MeshStandardMaterial({color: 0x7f857e, roughness: .95}), sand = new THREE.MeshStandardMaterial({color: 0xd9c39a, roughness: 1}), steel = new THREE.MeshStandardMaterial({color: 0xd8a93a, roughness: .5, metalness: .2}); scene.add(level);
const box = (w, h, d, x, y, z, material = stone, parent = level) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material); m.position.set(x, y, z); m.castShadow = m.receiveShadow = true; parent.add(m); return m; };
box(20, 5, 14, -3, -2.5, -7); box(60, 1, 40, 0, -4.5, 18, sand); // the quay, top at 0; the bottom of the sea
const beach = box(10, 1, 24, 12, -2.12, 5, sand); beach.rotation.x = .19; box(10, 6, 9, 12, -3.02, -10, sand);
box(4, 3.6, 3, -9, 1.8, -7.5, dark); { const ladder = new THREE.Group(); for (const x of [-.25, .25]) box(.06, 4.4, .08, x, 2.2, 0, steel, ladder); for (let y = .25; y < 4.3; y += .3) box(.5, .045, .045, 0, y, 0, steel, ladder); ladder.position.set(-9, 0, -5.9); ladder.userData.climb = true; level.add(ladder); }
{ const g = new THREE.BoxGeometry(3.4, 4, 2.4, 14, 16, 10), a = g.attributes.position, v = new THREE.Vector3(); for (let i = 0; i < a.count; i++) { v.fromBufferAttribute(a, i); const y = v.y + 2, bump = .13 * Math.sin(v.x * 3.1 + y * 1.3) * Math.cos(y * 2.6 - v.x) + .07 * Math.sin(y * 7 + v.x * 5); if (y < 3.9 && v.z > 1.1) v.z += bump - y * .06; a.setXYZ(i, v.x, v.y, v.z); } g.computeVertexNormals(); const rock = new THREE.Mesh(g, new THREE.MeshStandardMaterial({color: 0x9b8b78, roughness: 1, flatShading: true})); rock.position.set(-4.6, 2, -7.8); rock.castShadow = rock.receiveShadow = true; rock.userData.climb = true; level.add(rock); }
box(3, 2.9, 2.6, -.6, 1.45, -7.9, dark); // an edge
box(.3, 1.2, 4, 2.4, .6, -4.2, wood); box(.3, 1.2, 4, 4.4, .6, -4.2, wood); box(2.6, .25, 4.2, 3.4, 1.32, -4.2, wood); // a low passage
box(1.6, .3, 5, -1.5, -.15, 2.4, wood); for (const z of [.6, 4.4]) for (const x of [-2.1, -.9]) box(.22, 5, .22, x, -2.6, z, wood); // a pier
const sea = new Ocean({wind: 3, ground: level, color: '#0b5a66', clarity: 8, seed: 3}); sea.position.y = -.75; scene.add(sea);

const {scene: figure, animations} = await new GLTFLoader().loadAsync('hero.glb'); figure.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; });
// The clips a bought model has ('Climbing', 'Hanging Idle', 'Crouch Walk', 'Swimming' ...), here made of poses: {bone: [[x, y, z] at each time]}, up: how high the hips are.
const rest = bone => figure.getObjectByName(bone);
const make = (name, seconds, poses, up = [0]) => { const at = n => Array.from({length: n}, (_, i) => n > 1 ? i / (n - 1) * seconds : 0); return new THREE.AnimationClip(name, seconds, [new THREE.VectorKeyframeTrack('hips.position', at(up.length), up.flatMap(y => [0, rest('hips').position.y + y, 0])), ...Object.entries(poses).map(([bone, list]) => { list = Array.isArray(list[0]) ? list : [list]; return new THREE.QuaternionKeyframeTrack(`${bone}.quaternion`, at(list.length), list.flatMap(e => rest(bone).quaternion.clone().multiply(new THREE.Quaternion().setFromEuler(new THREE.Euler(...e))).toArray())); })]); };
const turn = (a, b) => [a, b, a], clips = [...animations,
  make('Climb', 1, {hips: [.05, 0, 0], spine: [.05, 0, 0], head: [-.25, 0, 0], neck: [0, 0, 0], chest: [0, 0, 0], upperArmL: turn([-2.75, 0, .05], [-1.75, 0, .1]), foreArmL: turn([-.35, 0, 0], [-1.25, 0, 0]), upperArmR: turn([-1.75, 0, -.1], [-2.75, 0, -.05]), foreArmR: turn([-1.25, 0, 0], [-.35, 0, 0]), thighL: turn([-.35, 0, .12], [-1.25, 0, .2]), shinL: turn([.6, 0, 0], [1.5, 0, 0]), thighR: turn([-1.25, 0, -.2], [-.35, 0, -.12]), shinR: turn([1.5, 0, 0], [.6, 0, 0])}),
  make('Hang', 2, {hips: turn([-.04, 0, 0], [.02, 0, 0]), spine: [0, 0, 0], chest: [0, 0, 0], neck: [0, 0, 0], head: [-.3, 0, 0], upperArmL: [-2.98, 0, .05], foreArmL: [-.12, 0, 0], upperArmR: [-2.98, 0, -.05], foreArmR: [-.12, 0, 0], thighL: turn([-.1, 0, .04], [0, 0, .04]), shinL: [.25, 0, 0], thighR: turn([0, 0, -.04], [-.12, 0, -.04]), shinR: [.35, 0, 0]}),
  make('Mount', 1, {hips: [[0, 0, 0], [.5, 0, 0], [.7, 0, 0], [0, 0, 0]], spine: [[0, 0, 0], [.35, 0, 0], [.3, 0, 0], [0, 0, 0]], head: [-.2, 0, 0], neck: [0, 0, 0], chest: [0, 0, 0], upperArmL: [[-2.9, 0, 0], [-1.6, 0, .2], [-.9, 0, .15], [0, 0, 0]], foreArmL: [[-.2, 0, 0], [-1, 0, 0], [-.3, 0, 0], [0, 0, 0]], upperArmR: [[-2.9, 0, 0], [-1.6, 0, -.2], [-.9, 0, -.15], [0, 0, 0]], foreArmR: [[-.2, 0, 0], [-1, 0, 0], [-.3, 0, 0], [0, 0, 0]], thighL: [[0, 0, 0], [-.5, 0, 0], [-1.9, 0, .1], [0, 0, 0]], shinL: [[.2, 0, 0], [.9, 0, 0], [1.7, 0, 0], [0, 0, 0]], thighR: [[0, 0, 0], [-.3, 0, 0], [-1.1, 0, 0], [0, 0, 0]], shinR: [[.2, 0, 0], [.7, 0, 0], [1.6, 0, 0], [0, 0, 0]]}, [0, 0, -.25, 0]),
  ...[['Crouch', 0, 2], ['Creep', .35, .9]].map(([name, a, t]) => make(name, t, {hips: [.55, 0, 0], spine: [.25, 0, 0], chest: [.1, 0, 0], neck: [-.35, 0, 0], head: [-.4, 0, 0], upperArmL: turn([-.6 + a, 0, .15], [-.6 - a, 0, .15]), foreArmL: [-1.1, 0, 0], upperArmR: turn([-.6 - a, 0, -.15], [-.6 + a, 0, -.15]), foreArmR: [-1.1, 0, 0], thighL: turn([-1.75 - a, 0, .08], [-1.75 + a, 0, .08]), shinL: turn([1.95, 0, 0], [2 + a * .5, 0, 0]), footL: turn([-.75 + a, 0, 0], [-.8 - a, 0, 0]), thighR: turn([-1.75 + a, 0, -.08], [-1.75 - a, 0, -.08]), shinR: turn([2 + a * .5, 0, 0], [1.95, 0, 0]), footR: turn([-.8 - a, 0, 0], [-.75 + a, 0, 0])}, [a ? -.47 : -.38])),
  make('Tread', 1.6, {hips: [.12, 0, 0], spine: [0, 0, 0], chest: [0, 0, 0], neck: [0, 0, 0], head: [-.1, 0, 0], upperArmL: turn([-.7, 0, .5], [-.7, 0, 1.2]), foreArmL: [-.6, 0, 0], upperArmR: turn([-.7, 0, -.5], [-.7, 0, -1.2]), foreArmR: [-.6, 0, 0], thighL: turn([-.7, 0, .1], [-.1, 0, .1]), shinL: turn([1.1, 0, 0], [.4, 0, 0]), thighR: turn([-.1, 0, -.1], [-.7, 0, -.1]), shinR: turn([.4, 0, 0], [1.1, 0, 0])}),
  make('Swim', 1.5, {hips: [1.42, 0, 0], spine: [-.05, 0, 0], chest: [-.08, 0, 0], neck: [-.35, 0, 0], head: [-.65, 0, 0], upperArmL: [[-2.9, 0, .1], [-2.4, 0, 1], [-1.3, 0, .9], [-1.2, 0, .1], [-2.9, 0, .1]], foreArmL: [[-.1, 0, 0], [-.3, 0, 0], [-1.3, 0, 0], [-1.9, 0, 0], [-.1, 0, 0]], upperArmR: [[-2.9, 0, -.1], [-2.4, 0, -1], [-1.3, 0, -.9], [-1.2, 0, -.1], [-2.9, 0, -.1]], foreArmR: [[-.1, 0, 0], [-.3, 0, 0], [-1.3, 0, 0], [-1.9, 0, 0], [-.1, 0, 0]], thighL: [[.1, 0, .05], [.1, 0, .05], [-.2, 0, .1], [-1, 0, .5], [.1, 0, .05]], shinL: [[.1, 0, 0], [.1, 0, 0], [.6, 0, 0], [1.7, 0, 0], [.1, 0, 0]], thighR: [[.1, 0, -.05], [.1, 0, -.05], [-.2, 0, -.1], [-1, 0, -.5], [.1, 0, -.05]], shinR: [[.1, 0, 0], [.1, 0, 0], [.6, 0, 0], [1.7, 0, 0], [.1, 0, 0]]}, [.3])];

const people = {}, all = [];
function person(name, x, y, z, facing, act, color) {
  const model = clone(figure); model.position.set(x, y, z); model.rotation.y = facing; scene.add(model); if (color) model.traverse(o => { if (o.isMesh) { o.material = o.material.clone(); o.material.color?.set(color); } });
  const hero = new Character(model, {level, others: all}); all.push(hero);
  const anim = new Animator(model, clips, {move: {Idle: 0, Walk: 1.6, Run: 5}, states: {
    mount: {clip: 'Mount', once: true, when: v => v.mounting, fade: .12}, climb: {clip: 'Climb', when: v => v.climbing, speed: v => (v.up + v.speed) / .7}, hang: {clip: 'Hang', when: v => v.hanging}, // these before falling: he stands on nothing there
    swim: {clip: 'Swim', when: v => v.swimming && (v.speed > .5 || v.under), fade: .35}, tread: {clip: 'Tread', when: v => v.swimming, fade: .35},
    creep: {clip: 'Creep', when: v => v.crouching && v.speed > .1, speed: v => v.speed / 1.5}, crouch: {clip: 'Crouch', when: v => v.crouching},
    jump: {clip: 'Jump', once: true, when: v => !v.grounded && v.up > 0}, fall: {clip: 'Fall', when: v => !v.grounded}, land: {clip: 'Land', whole: true, when: v => v.landed}}});
  const limbs = query.get('limbs') === '0' ? null : new Limbs(hero); // hands on the rungs and edges, feet on the ground
  return people[name] = {name, model, hero, anim, limbs, act, did: new Set()};
}
const once = (p, key, call) => { if (!p.did.has(key)) { p.did.add(key); call(); } }, back = Math.PI;
person('ladder', -9, 0, -4.6, back, (t, p) => ({z: t > .3 && p.model.position.z > -7 ? -1 : 0}));
person('rock', -4.9, 0, -4.8, back, (t, p) => ({z: p.model.position.z < -7.4 ? 0 : t > 1.4 && t < 2.4 ? 0 : -1, x: t > 1.4 && t < 2.4 ? 1 : 0}));
person('edge', -.6, 0, -5.4, back, (t, p) => { if (t > .4) once(p, 'jump', () => p.hero.jump()); return t < 1 ? {z: t > .4 ? -1 : 0} : t < 1.6 || t > 5 ? {z: t > 5 && p.model.position.z > -7.2 ? -1 : 0} : t < 2.6 ? {x: 1} : t < 3.6 ? {x: -1} : {}; });
person('low', 3.4, 0, -.9, back, t => t < 4.4 ? {z: -1, crouch: t > .5 && t < 1.5} : {}); // C is let go in the middle: he stays low until there is room
person('swim', -5.5, 0, -1.2, 0, (t, p) => t < 5 ? {z: t < 3.6 ? 1 : 0, x: t < 1.6 ? 0 : .7} : {});
person('dive', .9, 0, -1, 0, t => ({z: t < 2.2 ? 1 : 0, x: t > 2.2 && t < 5 ? 1 : 0, crouch: t > 2 && t < 4}));
person('beach', 11, -1.9, 9, back, (t, p) => ({z: p.model.position.z > -8 ? -1 : 0}), 0xd2452f);

const keys = new Set(); if (query.has('live')) { const {beach} = people; addEventListener('keydown', e => { if (e.repeat) return; keys.add(e.code); if (e.code === 'Space') beach.hero.jump(); }); addEventListener('keyup', e => { keys.delete(e.code); if (e.code === 'Space') beach.hero.releaseJump(); }); beach.act = () => { const on = (...k) => k.some(c => keys.has(c)) ? 1 : 0; return {x: on('KeyD', 'ArrowRight') - on('KeyA', 'ArrowLeft'), z: on('KeyS', 'ArrowDown') - on('KeyW', 'ArrowUp'), run: !!on('ShiftLeft', 'ShiftRight'), crouch: !!on('KeyC')}; }; }
let t = 0, reached = 0, spent = 0, frames = 0;
function step(dt) {
  t += dt; sea.update(dt); const at = performance.now(); for (const p of Object.values(people)) p.hero.update(dt, p.act(t, p)); spent += performance.now() - at; frames++;
  for (const p of Object.values(people)) { p.anim.update(dt, p.hero.values); const from = performance.now(); p.limbs?.update(dt); reached += performance.now() - from; }
}
for (let i = 0, n = Math.round(60 * Number(query.get('at') ?? 3)); i < n; i++) step(1 / 60);
const name = query.get('view'), views = {ladder: [2.6, 1.2, 4.2], rock: [2.8, 1, 4.6], edge: [2.8, 1, 4.6], side: [4, .2, .9], low: [.7, .1, 4.2], swim: [2.2, 1.7, 4], dive: [2.6, .3, 4], beach: [-3.4, 1.3, 3.6]};
function look() { if (views[name]) { const p = (people[name] ?? people.ladder).model.position, [x, y, z] = views[name]; camera.position.set(p.x + x, p.y + .9 + y, p.z + z); camera.lookAt(p.x, p.y + .9, p.z); } else { camera.position.set(1.5, 8.2, 21); camera.lookAt(.9, -.3, -2.5); } }
globalThis.__at = when => { while (t < when - 1e-6) step(1 / 60); look(); renderer.render(scene, camera); return renderer.domElement.toDataURL(); };
const f = v => v.toFixed(3), sum = () => { let h = 2166136261; for (const {position: p, heading} of all) for (const v of [p.x, p.y, p.z, heading]) h = Math.imul(h ^ Math.round(v * 1e3), 16777619); return (h >>> 0).toString(16); };
function say() { console.log(`CLIMB at ${t.toFixed(2)} sum ${sum()} ms ${(spent / frames).toFixed(2)} limbs ${(reached / frames).toFixed(2)} GL error ${renderer.getContext().getError()}`); if (query.has('check')) console.log(`CLIMB ${Object.values(people).map(p => `${p.name} ${p.hero.doing ?? (p.hero.crouching ? 'low' : p.hero.grounded ? 'foot' : 'air')} ${p.hero.position.toArray().map(f).join(' ')}`).join(' | ')}`); }
let drawn = 0; renderer.setAnimationLoop(() => { if (query.has('live')) step(1 / 60); look(); renderer.render(scene, camera); if (++drawn === 5) { say(); globalThis.__done = true; } });
