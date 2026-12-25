// Guards who go after somebody through a crowd: js/engine/navigation.js finds where one can walk (houses, stairs, a bridge, a gate that
// opens and shuts), the ways, and keeps everybody out of each other. Nobody is controlled: the one in yellow runs from place to place.
// ?people=N. ?floor=1: shows the floor that was found.
import * as THREE from 'three';
import {NavMesh, NavMeshHelper, Crowd} from '../js/engine/navigation.js';

const query = new URLSearchParams(location.search), PEOPLE = Number(query.get('people')) || 160, GUARDS = 9;
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight);
renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xb9d3e0); const camera = new THREE.PerspectiveCamera(45, innerWidth / innerHeight, .5, 300);
scene.add(new THREE.HemisphereLight(0xeaf3ff, 0x8f7f68, 1.5)); const sun = new THREE.DirectionalLight(0xfff0d6, 3); sun.position.set(30, 50, 18); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096);
Object.assign(sun.shadow.camera, {left: -42, right: 42, top: 42, bottom: -42, near: 1, far: 140}); sun.shadow.normalBias = .05; scene.add(sun);
let seed = 21; const rnd = () => (seed = seed * 16807 % 2147483647) / 2147483647;

// The town: what is walked on and what is in the way are ordinary meshes in one group.
const level = new THREE.Group(); scene.add(level);
const paint = {ground: 0xc9bda6, wall: 0xe2c9a4, stone: 0xa9a49a, roof: 0xa9563f, water: 0x4f8fa8}, material = {}; for (const k in paint) material[k] = new THREE.MeshStandardMaterial({color: paint[k], roughness: k === 'water' ? .2 : .9});
const box = (kind, x, y, z, w, h, d, turn = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material[kind]); m.position.set(x, y + h / 2, z); m.rotation.y = turn; m.castShadow = m.receiveShadow = true; level.add(m); return m; };
box('ground', -21, -1, 0, 38, 1, 64); box('ground', 21, -1, 0, 38, 1, 64); const river = box('water', 0, -1.4, 0, 4, .4, 64); river.userData.navigation = false;
const house = (x, z, w, d, h, turn) => { box('wall', x, 0, z, w, h, d, turn); const r = new THREE.Mesh(new THREE.CylinderGeometry(.1, Math.SQRT1_2 * 1.08, 1, 4, 1).rotateY(Math.PI / 4), material.roof); r.scale.set(w, 2.2, d); r.position.set(x, h + 1.1, z); r.rotation.y = turn; r.castShadow = true; r.userData.navigation = false; level.add(r); };
for (const [x, z, w, d, h, t] of [[-30, -22, 9, 7, 5, .1], [-17, -24, 7, 7, 6, 0], [-31, -6, 7, 9, 5, 0], [-18, -8, 7, 6, 4, .5], [-30, 12, 8, 8, 6, -.2], [-15, 10, 6, 9, 5, 0], [-24, 25, 10, 6, 5, .1], [30, -23, 9, 8, 6, 0], [16, -24, 8, 6, 5, -.1], [31, 0, 7, 8, 5, .2], [29, 21, 8, 9, 6, 0], [15, 24, 8, 7, 4, .3]]) house(x, z, w, d, h, t);
// Two bridges; a raised place with stairs; a wall with a gate.
box('stone', 0, -.14, -14, 5, .2, 5); box('stone', 0, -.14, 16, 5, .2, 3.4);
box('stone', 16, 0, 2, 9, 1.6, 9); for (let i = 0; i < 8; i++) { box('stone', 16, 0, 6.5 + .35 * (8 - i) - .175, 4, .2 * (i + 1), .35); box('stone', 11.5 - .35 * (8 - i) + .175, 0, 2, .35, .2 * (i + 1), 4); }
box('stone', -24.6, 0, 2, 27, 2.6, .7); box('stone', -5, 0, 2, 5.8, 2.6, .7); const gate = box('roof', -9.5, 0, 2, 3.2, 2.4, .4);
for (let i = 0; i < 16; i++) { const x = rnd() * 60 - 30, z = rnd() * 56 - 28; if (Math.abs(x) > 4) box('stone', x, 0, z, 1.1, 1, 1.1, rnd()); }

const nav = new NavMesh(level, {radius: .35, height: 1.8, cell: .15}), built = nav.stats.ms, crowd = new Crowd(nav); if (query.has('floor')) scene.add(new NavMeshHelper(nav));
const runner = crowd.add(nav.random(rnd, {near: new THREE.Vector3(-8, 0, -8)}), {speed: 4.2}), guards = [], people = [], inside = {near: runner.position.clone(), within: 80};
for (let i = 0; i < GUARDS; i++) guards.push(Object.assign(crowd.add(nav.random(rnd, inside), {speed: 3.9, acceleration: 16}), {sees: 0, seenAt: new THREE.Vector3()}));
for (let i = 0; i < PEOPLE; i++) people.push(Object.assign(crowd.add(nav.random(rnd, inside), {speed: 1.1 + .7 * rnd()}), {rest: 0}));

// Bodies: two instanced shapes for everybody.
const all = crowd.agents, bodies = new THREE.InstancedMesh(new THREE.CapsuleGeometry(.27, .85, 6, 14).translate(0, .72, 0), new THREE.MeshStandardMaterial({roughness: .8}), all.length), heads = new THREE.InstancedMesh(new THREE.SphereGeometry(.17, 16, 12).translate(0, 1.58, .04), new THREE.MeshStandardMaterial({color: 0xe8b894, roughness: .7}), all.length), colour = new THREE.Color();
all.forEach((a, i) => bodies.setColorAt(i, a === runner ? colour.set(0xffc400) : guards.includes(a) ? colour.set(0xc22f2f) : colour.setHSL(.5 + .15 * rnd(), .22, .35 + .3 * rnd()))); for (const m of [bodies, heads]) { m.castShadow = true; m.frustumCulled = false; m.userData.navigation = false; scene.add(m); }
const alarm = new THREE.InstancedMesh(new THREE.ConeGeometry(.16, .4, 8).rotateX(Math.PI).translate(0, 2.25, 0), new THREE.MeshBasicMaterial({color: 0xff3010}), GUARDS); alarm.frustumCulled = false; scene.add(alarm);

const STEP = 1 / 60, turnTo = new THREE.Quaternion(), up = new THREE.Vector3(0, 1, 0), one = new THREE.Vector3(1, 1, 1), none = new THREE.Vector3(), matrix = new THREE.Matrix4();
let ticks = 0, open = true, caught = 0, closest = Infinity;
function tick() {
  ticks++; const t = ticks * STEP, shut = Math.floor(t / 7) % 2 === 1;
  if (shut === open) { open = !shut; gate.position.y = open ? 4.4 : 1.2; nav.refresh(gate); }     // only the floor at the gate is made again; who was on the way there turns around
  if (runner.state !== 'moving' && runner.state !== 'waiting') { let best = null, far = -1; for (let i = 0; i < 2; i++) { const p = nav.random(rnd, inside), d = Math.min(...guards.map(g => g.position.distanceTo(p))); if (d > far) { far = d; best = p; } } runner.goTo(best); }
  for (const g of guards) {
    const d = g.position.distanceTo(runner.position); closest = Math.min(closest, d);
    if (d < 16 && nav.clear(g.position, runner.position)) { if (g.sees <= 0) g.follow(runner, .9); g.sees = 4; g.seenAt.copy(runner.position); } // in sight: after it
    else if (g.sees > 0 && (g.sees -= STEP) <= 0) g.goTo(g.seenAt);                               // lost: to where it was last
    else if (g.sees <= 0 && g.state !== 'moving' && g.state !== 'waiting') g.goTo(nav.random(rnd, {near: g.position, within: 18}));
  }
  for (const a of people) if (a.state !== 'moving' && a.state !== 'waiting' && (a.rest -= STEP) <= 0) { a.rest = 2 * rnd(); a.goTo(nav.random(rnd, {near: a.position, within: 25})); }
  crowd.update(STEP);
}
let last = null, left = 0, ms = 0, worst = 0, frames = 0; const eye = new THREE.Vector3(), look = new THREE.Vector3().copy(runner.position), hud = document.getElementById('hud');
renderer.setAnimationLoop(now => {
  left += last === null ? STEP : Math.min(.1, (now - last) / 1000); last = now; frames++;
  while (left > STEP - 1e-6) { left -= STEP; const s = performance.now(); tick(); const e = performance.now() - s; ms += e; worst = Math.max(worst, e); }
  all.forEach((a, i) => { matrix.compose(a.position, turnTo.setFromAxisAngle(up, a.heading), one); bodies.setMatrixAt(i, matrix); heads.setMatrixAt(i, matrix); });
  guards.forEach((g, i) => alarm.setMatrixAt(i, matrix.compose(g.position, turnTo.identity(), g.sees > 0 ? one : none))); for (const m of [bodies, heads, alarm]) m.instanceMatrix.needsUpdate = true;
  look.lerp(runner.position, .04); camera.position.copy(look).add(eye.set(0, 23, 21)); camera.lookAt(look); renderer.render(scene, camera);
  if (frames % 60 === 0) { let h = 0; for (const a of all) for (const v of a.position) h = Math.imul(h ^ Math.round(v * 1e6), 16777619) >>> 0; console.log(`CHASE ticks ${ticks} hash ${h} areas ${nav.stats.areas} built ms ${built.toFixed(0)} tick ms ${(ms / ticks).toFixed(3)} worst ${worst.toFixed(2)} seen by ${guards.filter(g => g.sees > 0).length} nearest ${closest.toFixed(2)}`); if (!query.has('quiet')) hud.textContent = `追う人 ${guards.filter(g => g.sees > 0).length}　門 ${open ? '開' : '閉'}`; }
});
