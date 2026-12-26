// save.js in a game: a garden with a gardener (a class of its own), trees that are planted and felled, a gate, a boss that comes later, and balls of cannon-es.
//   ?step=play: 300 steps of the game, written; the picture stays. ?step=read: another start of the game, 40 other steps, then read: the same picture. ?then=read: goes on to it by itself.
import * as THREE from 'three';
import {Save} from '../js/engine/save.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; document.body.prepend(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(45, innerWidth / innerHeight, .1, 200), sun = new THREE.DirectionalLight(0xfff0d8, 3); scene.background = new THREE.Color(0x9fc4d6); camera.position.set(0, 13, 17); camera.lookAt(0, 0, 0);
sun.position.set(8, 14, 6); sun.castShadow = true; Object.assign(sun.shadow.camera, {left: -14, right: 14, top: 14, bottom: -14}); sun.shadow.mapSize.set(2048, 2048); scene.add(sun, new THREE.HemisphereLight(0xcfe6ff, 0x5a6b45, 1.2));
const solid = (geometry, colour, parent = scene) => { const m = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({color: colour, roughness: .85})); m.castShadow = m.receiveShadow = true; parent.add(m); return m; };
solid(new THREE.BoxGeometry(26, 1, 20), 0x6f8f4e).position.y = -.5;

class Gardener extends THREE.Group {
  constructor() { super(); this.body = solid(new THREE.CapsuleGeometry(.4, .9), 0x3f6fb0, this); this.body.position.y = .85; this.hat = solid(new THREE.ConeGeometry(.6, .5), 0xd8b45a, this); this.hat.position.y = 2; this.velocity = new THREE.Vector3(); this.bag = new Map([['seed', 12]]); this.target = null; this.steps = 0; }
}
const KINDS = {pine: {colour: 0x2f6b46, wide: .9}, plum: {colour: 0xc76a86, wide: 1.2}};
const gardener = new Gardener(), trees = []; let boss = null, seed = 5; scene.add(gardener); const random = () => (seed = seed * 16807 % 2147483647) / 2147483647;
function plant(kind, at) { const mesh = new THREE.Group(); solid(new THREE.CylinderGeometry(.12, .16, 1), 0x7a5638, mesh).position.y = .5; const top = solid(new THREE.ConeGeometry(KINDS[kind].wide, 2.2, 9), KINDS[kind].colour, mesh); top.position.y = 1.9; mesh.position.copy(at); scene.add(mesh); return {kind, mesh, top, age: 0, watered: false}; }
const uproot = tree => scene.remove(tree.mesh);
const gate = solid(new THREE.BoxGeometry(3, 1.8, .25), 0x8a5a3a); gate.position.set(9, .9, -8); gate.userData = {open: 0};
const comes = colour => { const mesh = solid(new THREE.DodecahedronGeometry(1.1), colour); return {mesh, colour, anger: 0}; };

const balls = []; let world = null, CANNON = null;
if (query.has('physics')) {
  CANNON = await import('cannon-es'); world = new CANNON.World({gravity: new CANNON.Vec3(0, -9.8, 0)}); const floor = new CANNON.Body({mass: 0, shape: new CANNON.Plane()}); floor.quaternion.setFromEuler(-Math.PI / 2, 0, 0); world.addBody(floor);
  for (let i = 0; i < 6; i++) { const body = new CANNON.Body({mass: 1, shape: new CANNON.Sphere(.4)}); body.position.set(-9 + i * .5, 2 + i, 5 - i * .1); world.addBody(body); balls.push({body, mesh: solid(new THREE.SphereGeometry(.4), new THREE.Color().setHSL(i / 6, .6, .55))}); }
}

const save = new Save('savegame', {tables: {KINDS}});
save.keep('gardener', gardener); save.keep('trees', trees, {make: d => plant(d.kind, d.mesh ?? gardener.position), drop: uproot}); save.keep('gate', gate); save.keep('seed', () => seed, v => { seed = v; });
save.keep('boss', () => boss, v => { boss = v; }, {make: d => comes(d.colour), drop: b => scene.remove(b.mesh)}); save.keep('balls', balls); save.keep('eye', camera);

let t = 0;
function step() {
  t++; const g = gardener, a = t / 40; g.velocity.set(Math.cos(a) * 5, 0, Math.sin(a * 1.7) * 4); g.position.addScaledVector(g.velocity, 1 / 60); g.rotation.y = Math.atan2(g.velocity.x, g.velocity.z); g.steps++; g.hat.rotation.y += .1;
  if (t % 20 === 0 && g.bag.get('seed') > 0) { g.bag.set('seed', g.bag.get('seed') - 1); trees.push(plant(random() < .5 ? 'pine' : 'plum', new THREE.Vector3(random() * 22 - 11, 0, random() * 14 - 6))); g.target = trees.at(-1); }
  if (t % 70 === 0) { const [old] = trees.splice(Math.floor(random() * trees.length), 1); uproot(old); g.bag.set('wood', (g.bag.get('wood') ?? 0) + 1); }
  for (const tree of trees) { tree.age++; tree.mesh.scale.setScalar(.5 + Math.min(1, tree.age / 200)); if (g.position.distanceTo(tree.mesh.position) < 2.5) tree.watered = true; tree.top.scale.y = tree.watered ? 1.35 : 1; }
  if (t === 150) boss = comes(0x57436b); if (boss) { boss.anger += .01; boss.mesh.position.set(-6 + boss.anger, 1.2, -5); boss.mesh.rotation.x += .03; if (g.steps > 200) g.target = boss; }
  gate.userData.open = Math.min(1, t / 250); gate.rotation.y = gate.userData.open * 1.2; camera.position.x = Math.sin(t / 90) * 3; camera.lookAt(0, 0, 0);
  if (world) { world.step(1 / 60); for (const b of balls) { b.mesh.position.copy(b.body.position); b.mesh.quaternion.copy(b.body.quaternion); } }
}
/** Everything a player could notice, as one number. */
function mark() { let h = 2166136261; const say = v => { for (const c of String(v)) h = Math.imul(h ^ c.charCodeAt(0), 16777619); }, place = o => { say(o.position.toArray()); say(o.quaternion.toArray()); say(o.scale.toArray()); }; for (const o of [gardener, gardener.hat, gate, camera, ...trees.flatMap(x => [x.mesh, x.top]), ...(boss ? [boss.mesh] : []), ...balls.map(b => b.mesh)]) place(o); say(JSON.stringify([trees.map(x => [x.kind, x.age, x.watered]), [...gardener.bag], gardener.steps, seed, boss?.anger, gate.userData, trees.indexOf(gardener.target), gardener.target === boss])); return h >>> 0; }

const read = query.get('step') === 'read';
for (let i = 0; i < (read ? 40 : 300); i++) step();
if (read) { const from = performance.now(), ok = save.read('朝'); console.log(`SAVEGAME read ${ok} ${save.problem} in ${(performance.now() - from).toFixed(1)} ms`); } else { const from = performance.now(), ok = save.write('朝', {day: 3, wood: gardener.bag.get('wood')}); console.log(`SAVEGAME written ${ok} ${save.problem} in ${(performance.now() - from).toFixed(1)} ms, ${localStorage.getItem('savegame/save/' + encodeURIComponent('朝')).length} letters`); }
for (const s of save.list()) { const b = document.createElement('button'); b.textContent = `${s.slot}　${s.info.day}日目　木材 ${s.info.wood}`; b.addEventListener('click', () => save.read(s.slot)); document.querySelector('#list').append(b); }
console.log(`SAVEGAME ${query.get('step') ?? 'play'} mark ${mark()} trees ${trees.length} boss ${!!boss} children ${scene.children.length} balls ${balls.length}`);
let frames = 0; renderer.setAnimationLoop(() => { renderer.render(scene, camera); if (++frames === 5) { if (query.get('then') === 'read' && !read) location.search = '?step=read'; else globalThis.__done = true; } });
