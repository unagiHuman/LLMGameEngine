// A walk through a town: js/engine/occlusion.js leaves out what stands behind the houses.
// ?off=1: without it (the picture must be the same). ?mode=check: the choice of the trees in C# and in JavaScript, compared each frame.
// ?open=1: no house hides anything (a plain), for what the test itself costs. ?size=N: N x N houses.
import * as THREE from 'three';
import {mergeGeometries} from 'three/addons/utils/BufferGeometryUtils.js';
import {InstancedLod} from '../js/engine/instances.js';
import {Occlusion} from '../js/engine/occlusion.js';

const query = new URLSearchParams(location.search), SIZE = Number(query.get('size')) || 26, OPEN = query.has('open'), check = query.get('mode') === 'check';
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight);
renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xa9cfe8); scene.fog = new THREE.Fog(0xa9cfe8, 80, 420);
const camera = new THREE.PerspectiveCamera(60, innerWidth / innerHeight, .1, 600);
scene.add(new THREE.HemisphereLight(0xe6f1ff, 0x8a7a66, 1.4)); const sun = new THREE.DirectionalLight(0xffeed2, 3); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, {left: -50, right: 50, top: 50, bottom: -50, near: 1, far: 200}); sun.shadow.bias = -.001; sun.shadow.normalBias = .05; scene.add(sun, sun.target);
const ground = new THREE.Mesh(new THREE.PlaneGeometry(1200, 1200).rotateX(-Math.PI / 2), new THREE.MeshStandardMaterial({color: 0xb0a795, roughness: 1})); ground.receiveShadow = true; scene.add(ground);
let seed = 3; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647, STEP = 18;
const paint = (g, hex) => { const c = new THREE.Color(hex), n = g.attributes.position.count, a = new Float32Array(3 * n); for (let i = 0; i < n; i++) c.toArray(a, 3 * i); g.deleteAttribute('uv'); return g.setAttribute('color', new THREE.BufferAttribute(a, 3)); };

// Houses: walls, a roof, and windows with frames and sills all around.
const plain = new THREE.MeshStandardMaterial({vertexColors: true, roughness: .85}), occlusion = query.has('off') ? null : new Occlusion(scene);
const kinds = [0xe9d8b8, 0xd9b59a, 0xc7cdd2, 0xe3c8c0, 0xcfd6b4].map((color, k) => {
  const w = 11 + k % 2, h = 7 + 3 * (k % 3), d = 11, parts = [paint(new THREE.BoxGeometry(w, h, d).translate(0, h / 2, 0), color), paint(new THREE.CylinderGeometry(.2, 8.6, 3.4, 4).rotateY(Math.PI / 4).translate(0, h + 1.7, 0), 0x9a4b38)];
  for (let s = 0; s < 4; s++) for (let y = 1.8; y < h - 1; y += 2.8) for (let x = -3.9; x < 4; x += 2.6) for (const [g, hex] of [[new THREE.BoxGeometry(1.1, 1.5, .1), 0x35506a], [new THREE.TorusGeometry(.85, .09, 6, 12).scale(.78, 1, 1), 0xffffff], [new THREE.CylinderGeometry(.09, .09, 1.5, 10).rotateZ(Math.PI / 2).translate(0, -.95, .12), 0xf3efe6]])
    parts.push(paint(g.translate(x, y, (s % 2 ? w : d) / 2 + .02).rotateY(s * Math.PI / 2), hex));
  return {geometry: mergeGeometries(parts.map(p => p.index ? p.toNonIndexed() : p)), solid: new THREE.BoxGeometry(w, h, d).translate(0, h / 2, 0)};
});
for (let i = 0; i < SIZE; i++) for (let j = 0; j < SIZE; j++) {
  const kind = kinds[Math.floor(rnd() * kinds.length)], house = new THREE.Mesh(kind.geometry, plain); house.position.set((i - SIZE / 2 + .5) * STEP, 0, (j - SIZE / 2 + .5) * STEP); house.rotation.y = Math.floor(rnd() * 4) * Math.PI / 2; house.castShadow = house.receiveShadow = true;
  scene.add(house); if (!OPEN) occlusion?.add(house, {geometry: kind.solid});
}
if (OPEN) occlusion?.add(ground);
// Trees and lamps along the streets.
const tree = (a, b) => mergeGeometries([paint(new THREE.CylinderGeometry(.1, .16, 1.6, a).translate(0, .8, 0), 0x6b4a2f), paint(new THREE.IcosahedronGeometry(1, b).translate(0, 2.4, 0), 0x4c8a4a)].map(p => p.index ? p.toNonIndexed() : p));
const levels = [tree(12, 4), tree(6, 2), tree(4, 0)].map((geometry, i) => ({geometry, material: plain, pixels: [60, 18, 1][i]})), COUNT = SIZE * SIZE * 12;
const places = Array.from({length: COUNT}, (_, i) => { const h = Math.floor(i / 12), along = i % 12, x = (Math.floor(h / SIZE) - SIZE / 2) * STEP, z = (h % SIZE - SIZE / 2) * STEP, s = .7 + .6 * rnd(); return new THREE.Matrix4().makeScale(s, s, s).setPosition(along < 6 ? x + 3 * along + 1.5 : x + 2.6, 0, along < 6 ? z + 2.6 : z + 3 * (along - 6) + 1.5); });
const row = native => { const t = new InstancedLod(COUNT, levels, {maxDistance: 400, shadow: {level: 2, distance: 50}, native}); places.forEach((m, i) => t.setMatrixAt(i, m)); for (const m of t.meshes) m.receiveShadow = true; scene.add(t); return t; };
const trees = row(true), other = check ? row(false) : null; if (other) for (const m of other.meshes) m.layers.set(5);
let checked = 0, differ = 0; const sum = {tested: 0, hidden: 0, trees: 0, ms: 0, frames: 0};
const hud = document.getElementById('hud'); let start = null, frame = 0;
renderer.setAnimationLoop(now => {
  start ??= now; const t = (now - start) / 1000; frame++;
  // Along one street, looking about, then around the corner.
  camera.position.set(1.2 * Math.sin(t * .4), 1.7, 150 - (t * 6) % 300); camera.rotation.set(.05 * Math.sin(t * .7), 1.1 * Math.sin(t * .5), 0, 'YXZ');
  sun.target.position.set(camera.position.x, 0, camera.position.z); sun.position.copy(sun.target.position).add(new THREE.Vector3(45, 80, 30));
  trees.update(camera, renderer);
  if (other) { other.update(camera, renderer); const a = trees.choice, b = other.choice; let bad = 0; for (let l = 0; l < a.counts.length; l++) { if (a.counts[l] !== b.counts[l]) bad++; for (let i = 0; i < b.counts[l]; i++) if (a.slots[l][i] !== b.slots[l][i]) bad++; } if (a.hidden[0] !== b.hidden[0]) bad++; checked++; if (bad) differ++; if (checked % 60 === 0) console.log('TOWN_CHECK updates', checked, 'left out', a.hidden[0], 'updates that differ', differ); }
  renderer.render(scene, camera);
  if (occlusion) { const s = occlusion.stats; sum.tested += s.tested; sum.hidden += s.hidden; sum.ms += s.ms; } sum.trees += trees.hidden; sum.frames++;
  if (frame % 60 === 0) { const f = sum.frames, n = v => Math.round(v / f); console.log(`TOWN frame ${frame} calls ${renderer.info.render.calls} triangles ${renderer.info.render.triangles} houses in the scene ${n(sum.tested)} left out ${n(sum.hidden)} trees left out ${n(sum.trees)} ms ${(sum.ms / f).toFixed(2)}`); for (const k in sum) sum[k] = 0; }
  if (frame % 30 === 1 && !query.has('quiet')) hud.textContent = occlusion ? `隠れて描かない：家など ${occlusion.stats.hidden}、木 ${trees.hidden}` : 'すべて描く';
});
