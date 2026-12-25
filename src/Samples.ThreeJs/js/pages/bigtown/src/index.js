// A town without end: js/engine/world.js makes the squares around the camera and gives back those it leaves.
// Each square has its own houses, picture of the ground, trees, people who walk about, and lamps that stay lit once the walker has passed.
// ?mode=back: walks away and comes back (the memory must be the same, and the picture that of ?mode=stay). ?speed=N m/s. ?far=0: no stand-ins.
import * as THREE from 'three';
import {mergeGeometries} from 'three/addons/utils/BufferGeometryUtils.js';
import {InstancedLod} from '../js/engine/instances.js';
import {NavMesh, Crowd} from '../js/engine/navigation.js';
import {Occlusion} from '../js/engine/occlusion.js';
import {World} from '../js/engine/world.js';

const query = new URLSearchParams(location.search), MODE = query.get('mode') ?? 'walk', SPEED = Number(query.get('speed')) || 12, SIZE = 64;
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight);
renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xa9cfe8); scene.fog = new THREE.Fog(0xa9cfe8, 150, 620);
const camera = new THREE.PerspectiveCamera(60, innerWidth / innerHeight, .1, 900);
scene.add(new THREE.HemisphereLight(0xe6f1ff, 0x8a7a66, 1.4)); const sun = new THREE.DirectionalLight(0xffeed2, 3); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, {left: -60, right: 60, top: 60, bottom: -60, near: 1, far: 220}); sun.shadow.bias = -.001; sun.shadow.normalBias = .05; scene.add(sun, sun.target);

const random = (x, z) => { let s = ((x * 73856093 ^ z * 19349663) >>> 0) % 2147483646 + 1; const r = () => (s = s * 16807 % 2147483647) / 2147483647; r(); r(); return r; };
const paint = (g, hex) => { const c = new THREE.Color(hex), n = g.attributes.position.count, a = new Float32Array(3 * n); for (let i = 0; i < n; i++) c.toArray(a, 3 * i); g.deleteAttribute('uv'); g.setAttribute('color', new THREE.BufferAttribute(a, 3)); return g.index ? g.toNonIndexed() : g; };
const pause = () => new Promise(r => setTimeout(r, 0)), COLORS = [0xe9d8b8, 0xd9b59a, 0xc7cdd2, 0xe3c8c0, 0xcfd6b4, 0xd8c7a2];
// What all squares share.
const plain = new THREE.MeshStandardMaterial({vertexColors: true, roughness: .85}), dark = new THREE.MeshStandardMaterial({color: 0x4a4f55}), lit = new THREE.MeshStandardMaterial({color: 0xffe0a0, emissive: 0xffb040, emissiveIntensity: 2}), unlit = new THREE.MeshStandardMaterial({color: 0xd8dde0}), post = new THREE.CylinderGeometry(.07, .09, 3.6, 8).translate(0, 1.8, 0), bulb = new THREE.SphereGeometry(.24, 12, 8), body = new THREE.CapsuleGeometry(.28, 1.1, 4, 10).translate(0, .84, 0), square = new THREE.PlaneGeometry(SIZE, SIZE).rotateX(-Math.PI / 2);
const tree = (a, b) => mergeGeometries([paint(new THREE.CylinderGeometry(.12, .2, 1.8, a).translate(0, .9, 0), 0x6b4a2f), paint(new THREE.IcosahedronGeometry(1.2, b).translate(0, 2.7, 0), 0x4c8a4a)]), levels = [tree(12, 4), tree(6, 2), tree(4, 0)].map((geometry, i) => ({geometry, material: plain, pixels: [60, 18, 1][i]}));
const cloths = [0x7c8fa8, 0xa88f7c, 0x7ca88d, 0xa87c92].map(color => new THREE.MeshStandardMaterial({color}));

// The houses of a square: the same for build and far.
const houses = (x, z) => { const r = random(x, z), list = []; for (const hx of [-19, 0, 19]) for (const hz of [-19, 0, 19]) { if (!hx && !hz && r() < .5) continue; list.push({x: hx, z: hz, w: 10 + 3 * r(), d: 10 + 3 * r(), h: (r() < .15 ? 14 : 6) + 6 * r(), color: COLORS[Math.floor(r() * COLORS.length)]}); } return list; };
const shell = h => [paint(new THREE.BoxGeometry(h.w, h.h, h.d).translate(h.x, h.h / 2, h.z), h.color), paint(new THREE.CylinderGeometry(.2, 9, 3, 4).rotateY(Math.PI / 4).translate(h.x, h.h + 1.5, h.z), 0x9c4a32)];

const nav = new NavMesh([], {cell: .25}), crowd = new Crowd(nav), occlusion = new Occlusion(scene);
const world = new World(scene, {size: SIZE, distance: 170, farDistance: query.get('far') === '0' ? 0 : 560, nav, occlusion});
world.keep(plain, dark, lit, unlit, post, bulb, body, square, ...levels.map(l => l.geometry), ...cloths);
world.build = async (x, z, saved) => {
  const r = random(x * 7 + 1, z * 5 + 3), group = new THREE.Group(), parts = [], list = houses(x, z);
  for (const h of list) {
    parts.push(...shell(h));
    for (let s = 0; s < 4; s++) { const half = (s % 2 ? h.w : h.d) / 2, long = (s % 2 ? h.d : h.w) / 2 - 1.2; for (let y = 1.8; y < h.h - 1; y += 2.8) for (let u = -long; u <= long; u += 2.4) for (const [g, hex] of [[new THREE.BoxGeometry(1.1, 1.5, .1), 0x35506a], [new THREE.BoxGeometry(1.5, .12, .3).translate(0, -.8, 0), 0xf3efe6]]) parts.push(paint(g.translate(u, y, half + .02).rotateY(s * Math.PI / 2).translate(h.x, 0, h.z), hex)); }
    await pause(); // a house at a time
  }
  const town = new THREE.Mesh(mergeGeometries(parts), plain); town.castShadow = town.receiveShadow = true; town.userData.navigation = false; group.add(town); await pause();
  // What hides, and what is walked around: the bare walls.
  const solid = mergeGeometries(list.map(h => new THREE.BoxGeometry(h.w, h.h, h.d).translate(h.x, h.h / 2, h.z))), walls = new THREE.Mesh(solid, plain); walls.visible = false; town.userData.occluder = solid; walls.userData.navigation = true; group.add(walls);
  // The ground: a picture of its own.
  const n = 256, data = new Uint8Array(4 * n * n); for (let j = 0, k = 0; j < n; j++) for (let i = 0; i < n; i++, k += 4) { const u = (i + .5) / n * SIZE - SIZE / 2, v = (j + .5) / n * SIZE - SIZE / 2, road = Math.max(Math.abs(u), Math.abs(v)) > 27, line = road && Math.max(Math.abs(u), Math.abs(v)) > 31.7 && (Math.floor((Math.abs(u) > Math.abs(v) ? v : u) / 2) & 1), c = (line ? 235 : road ? 120 : 178) + r() * 14 - 7; data[k] = c; data[k + 1] = c - (road ? 0 : 8); data[k + 2] = c - (road ? -4 : 26); data[k + 3] = 255; }
  const map = new THREE.DataTexture(data, n, n); map.colorSpace = THREE.SRGBColorSpace; map.generateMipmaps = true; map.minFilter = THREE.LinearMipmapLinearFilter; map.magFilter = THREE.LinearFilter; map.anisotropy = 8; map.needsUpdate = true; const ground = new THREE.Mesh(square, new THREE.MeshStandardMaterial({map, roughness: 1})); ground.receiveShadow = true; group.add(ground); await pause();
  const trees = new InstancedLod(24, levels, {maxDistance: 300, shadow: {level: 2, distance: 70}}), m = new THREE.Matrix4(); for (let i = 0; i < 24; i++) { const a = -24 + (i % 6) * 9.6, side = Math.floor(i / 6), s = .8 + .5 * r(); m.makeScale(s, s, s).setPosition(side < 2 ? a : side === 2 ? 26 : -26, 0, side < 2 ? (side ? 26 : -26) : a); trees.setMatrixAt(i, m); } for (const t of trees.meshes) t.receiveShadow = true; trees.traverse(o => { o.userData.navigation = false; }); group.add(trees);
  // Lamps: lit ones stay lit.
  group.userData.lamps = [[-28, -28], [28, -28], [-28, 28], [28, 28]].map(([a, b], i) => { const p = new THREE.Mesh(post, dark), l = new THREE.Mesh(bulb, saved?.[i] ? lit : unlit); p.position.set(a, 0, b); l.position.y = 3.7; p.castShadow = true; p.add(l); group.add(p); return l; });
  return group;
};
world.far = (x, z) => { const m = new THREE.Mesh(mergeGeometries([paint(new THREE.PlaneGeometry(SIZE, SIZE).rotateX(-Math.PI / 2), 0xa9a294), ...houses(x, z).flatMap(shell)]), plain); return m; };
world.save = group => { const on = group.userData.lamps.map(l => l.material === lit); return on.some(Boolean) ? on : null; };
// People belong to a square and leave with it.
world.entered = (group, x, z) => { const r = random(x + 90, z - 40); group.userData.people = Array.from({length: MODE === 'walk' ? 4 : 0}, () => { const mesh = new THREE.Mesh(body, cloths[Math.floor(r() * 4)]), a = crowd.add(new THREE.Vector3(x * SIZE + (r() < .5 ? -29 : 29), 0, z * SIZE + r() * 50 - 25), {speed: 1 + r()}); mesh.castShadow = true; scene.add(mesh); return {a, mesh, r, x, z}; }); };
world.left = group => { for (const p of group.userData.people) { crowd.remove(p.a); scene.remove(p.mesh); } };

const START = new THREE.Vector3(32, 1.7, 30), hud = document.getElementById('hud'), first = performance.now(); let ready = false, last = null, frame = 0, went = 0, worst = 0, slowest = 0;
const place = d => { camera.position.set(START.x, 1.7, START.z - d); camera.rotation.set(0, .25 * Math.sin(d * .013), 0, 'YXZ'); };
place(0); camera.updateMatrixWorld(); world.renderer = renderer; world.load(camera.position, (done, all) => { hud.textContent = `読み込み ${done} / ${all}`; }).then(() => { ready = true; if (query.has('quiet')) hud.hidden = true; console.log(`BIGTOWN loaded in ${(performance.now() - first).toFixed(0)} ms squares ${world.stats.near} far ${world.stats.far}`); });
renderer.setAnimationLoop(now => {
  const dt = last === null ? 0 : Math.min(.1, (now - last) / 1000); last = now; if (!ready) { renderer.render(scene, camera); return; } frame++;
  if (MODE === 'walk') went += dt * SPEED; else if (MODE === 'back') went = frame < 200 ? frame * 3 : Math.max(0, (400 - frame) * 3);
  place(went); world.update(camera); if (world.stats.ms > worst) worst = world.stats.ms;
  for (const s of world.squares.values()) { const g = s.near?.told && s.near.group; if (!g) continue;
    for (const l of MODE === 'walk' ? g.userData.lamps : []) if (l.material !== lit && l.getWorldPosition(new THREE.Vector3()).distanceTo(camera.position) < 9) l.material = lit;
    for (const p of g.userData.people) { if (p.a.state === 'idle' || p.a.state === 'arrived') p.a.goTo(new THREE.Vector3(p.x * SIZE + (p.r() < .5 ? -29 : 29), 0, p.z * SIZE + p.r() * 50 - 25)); p.mesh.position.copy(p.a.position); } }
  crowd.update(dt);
  sun.target.position.set(Math.round(camera.position.x), 0, Math.round(camera.position.z)); sun.position.copy(sun.target.position).add(new THREE.Vector3(45, 80, 30));
  const drawing = performance.now(); renderer.render(scene, camera); if (frame > 5) slowest = Math.max(slowest, performance.now() - drawing);
  if (frame % 120 === 0) { const m = renderer.info.memory, s = world.stats; console.log(`BIGTOWN frame ${frame} at ${went.toFixed(0)} m squares ${s.near} far ${s.far} waiting ${s.waiting} failed ${s.failed} geometries ${m.geometries} textures ${m.textures} programs ${renderer.info.programs.length} people ${crowd.agents.length} areas ${nav.stats.areas} lamps saved ${world.saved.size} worst update ${worst.toFixed(1)} ms worst render ${slowest.toFixed(1)} ms calls ${renderer.info.render.calls} triangles ${renderer.info.render.triangles}`); worst = slowest = 0; }
  if (!query.has('quiet') && frame % 20 === 1) hud.textContent = `${went.toFixed(0)} m　区画 ${world.stats.near}　遠景 ${world.stats.far}　人 ${crowd.agents.length}`;
});
