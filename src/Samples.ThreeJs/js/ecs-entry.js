// J5 entry: three.js draws what C#'s EcsWorld holds (Engine.Js.Ecs). The page owns the camera, lights and looks only.
//   e1: three entities, one object each (kinds 0..2: box, ball, knot)
//   e2: physics boxes falling into a pit; kinds 0, 1 (two colours) and 2 (selected) as InstancedMesh, kind 3 one object each.
//       A click picks a box with a three.js raycast and sends its entity id to C# (request 'select').
import {browser} from './engine/dom.js';
import {environment} from './engine/gl.js';
import {EcsBridge} from './engine/ecs.js';
import {png} from './png.js';
import * as THREE from 'three';
const W = globalThis.outputWidth, H = globalThis.outputHeight;
const host = globalThis.__host;
const info = JSON.parse(host.info());
const dom = browser({width: W, height: H});
globalThis.__dom = dom; // the host dispatches pointer / key events through it
const env = environment({host, ring: globalThis.__ring, partWords: globalThis.__partWords, info, width: W, height: H, canvas: dom.canvas});
const which = globalThis.ecsScene;
const zlib = process.getBuiltinModule('node:zlib'), fs = process.getBuiltinModule('node:fs');

const renderer = new THREE.WebGLRenderer({canvas: dom.canvas, antialias: true});
renderer.setSize(W, H, false);
renderer.setPixelRatio(1);
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(50, W / H, 0.1, 200);
scene.add(new THREE.HemisphereLight(0xdfe8ff, 0x403830, 1.2));
const sun = new THREE.DirectionalLight(0xffffff, 2.2); sun.position.set(4, 9, 6); scene.add(sun);
const ecs = new EcsBridge();
globalThis.__ecsBridge = ecs;
let pickables = [];

if (which === 'e1') {
  scene.background = new THREE.Color(0x1d2230);
  camera.position.set(0, 3.4, 6.8); camera.lookAt(0, 0.5, 0);
  const ground = new THREE.Mesh(new THREE.CircleGeometry(4.5, 64), new THREE.MeshStandardMaterial({color: 0x39424f, roughness: 0.9}));
  ground.rotation.x = -Math.PI / 2; ground.position.y = -0.6; scene.add(ground);
  const looks = [() => new THREE.BoxGeometry(0.8, 0.8, 0.8), () => new THREE.IcosahedronGeometry(0.5, 3), () => new THREE.TorusKnotGeometry(0.34, 0.12, 128, 16)];
  const colours = [0xe2703a, 0x3a8fe2, 0x6cc56a];
  for (const k of [0, 1, 2])
    ecs.define(k, {parent: scene, create: () => new THREE.Mesh(looks[k](), new THREE.MeshStandardMaterial({color: colours[k], roughness: 0.45, metalness: 0.1}))});
} else {
  scene.background = new THREE.Color(0x9fb6cc);
  scene.fog = new THREE.Fog(0x9fb6cc, 40, 90);
  camera.position.set(0, 17, 27); camera.lookAt(0, -0.5, 0);
  const wideFloor = globalThis.ecsFloorGrid === true;
  if (wideFloor) {
    camera.position.set(0, 37, 58); camera.lookAt(0, -2, 0);
    scene.fog = new THREE.Fog(0x9fb6cc, 76, 130);
  }
  // A pit (24 m square) with a dark surface at y = -3.5: boxes are destroyed in C# below y = -4.
  const ground = new THREE.MeshStandardMaterial({color: 0x6f7b68, roughness: 0.95}), wall = new THREE.MeshStandardMaterial({color: 0x4a4f55, roughness: 0.9});
  if (!wideFloor) for (const [x, z, w, d] of [[0, -20, 64, 16], [0, 20, 64, 16], [-20, 0, 16, 24], [20, 0, 16, 24]]) {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w, 0.5, d), ground); m.position.set(x, -0.25, z); scene.add(m);
  }
  if (!wideFloor) for (const [x, z, w, d] of [[0, -12.1, 24.4, 0.2], [0, 12.1, 24.4, 0.2], [-12.1, 0, 0.2, 24], [12.1, 0, 0.2, 24]]) {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w, 3.5, d), wall); m.position.set(x, -1.75, z); scene.add(m);
  }
  const surface = new THREE.Mesh(new THREE.PlaneGeometry(wideFloor ? 56 : 24, wideFloor ? 56 : 24), new THREE.MeshStandardMaterial({color: 0x10202c, roughness: 0.3, metalness: 0.2}));
  surface.rotation.x = -Math.PI / 2; surface.position.y = -3.5; scene.add(surface);
  const cube = new THREE.BoxGeometry(0.4, 0.4, 0.4);
  const mats = [0xe07a2f, 0x2f7de0, 0xffd21f].map((c, i) => new THREE.MeshStandardMaterial({color: c, roughness: 0.55, emissive: i === 2 ? 0x664400 : 0x000000}));
  for (const k of [0, 1, 2]) { const m = ecs.define(k, {instanced: true, geometry: cube, material: mats[k]}); scene.add(m); pickables.push(m); }
  ecs.define(3, {parent: scene, create: () => new THREE.Mesh(new THREE.BoxGeometry(0.4, 0.4, 0.4), new THREE.MeshStandardMaterial({color: 0xf0f0f0, roughness: 0.25, metalness: 0.7}))});
  // Pick: three.js raycast on what is drawn now; the hit's entity id (integers) goes to C# as a request.
  const ray = new THREE.Raycaster(), ndc = new THREE.Vector2();
  dom.canvas.addEventListener('pointerdown', e => {
    ndc.set(e.offsetX / W * 2 - 1, -(e.offsetY / H) * 2 + 1);
    ray.setFromCamera(ndc, camera);
    for (const m of pickables) m.boundingSphere = null; // instances moved since the last raycast
    const targets = [...pickables, ...ecs.table(3).objects.filter(Boolean)];
    const hit = ray.intersectObjects(targets, false)[0];
    const entity = hit ? ecs.entityOf(hit) : null;
    globalThis.lastPick = {x: e.offsetX, y: e.offsetY, hit: !!hit, entity, distance: hit ? hit.distance : null, instanceId: hit ? hit.instanceId ?? null : null};
    if (entity) ecs.request('select', entity.index, entity.generation);
  });
}
const memoryAtStart = {...renderer.info.memory};

let jsTicks = 0;
globalThis.frame = (t, frame, base) => {
  env.begin(base);
  const t0 = performance.now();
  ecs.update();
  renderer.render(scene, camera);
  jsTicks += performance.now() - t0;
  return env.endFrame();
};
globalThis.capture = (file, base) => {
  env.begin(base);
  const px = new Uint8Array(W * H * 4);
  env.gl.readPixels(0, 0, W, H, env.gl.RGBA, env.gl.UNSIGNED_BYTE, px);
  if (file) fs.writeFileSync(file, png(px, W, H, zlib));
  return env.endFrame();
};
// What three.js holds now, per kind: rows (entity ids from the events), and the matrix three.js draws with
// (InstancedMesh: its instanceMatrix; one object per entity: its matrixWorld after the last render).
globalThis.ecsState = () => JSON.stringify({
  tables: ecs.tables.map(t => {
    const n = ecs.counts[t.table], rows = [], m = [], user = [];
    for (let r = 0; r < n; r++) {
      const e = t.rows[r]; rows.push(e ? [e.index, e.generation] : null);
      if (t.def && t.def.instanced) for (let k = 0; k < 16; k++) m.push(t.mesh.instanceMatrix.array[r * 16 + k]);
      else if (t.def) { const o = t.objects[r]; for (let k = 0; k < 16; k++) m.push(o.matrixWorld.elements[k]); user.push([o.userData.entity.index, o.userData.entity.generation]); }
    }
    return {kind: t.kind, name: t.name, count: n, drawn: t.def && t.def.instanced ? t.mesh.count : t.objects.filter(Boolean).length, rows, m, user};
  }),
  stats: ecs.stats, memory: {...renderer.info.memory}, memoryAtStart, sceneChildren: scene.children.length,
});
// Test helper: screen pixel of the first drawn instance of kind 0 (or 1), where a click should hit a box.
globalThis.evaluateScreenOfFirst = () => {
  for (const k of [0, 1]) {
    const t = ecs.table(k); if (ecs.counts[t.table] === 0) continue;
    let best = 0, bz = Infinity;
    for (let r = 0; r < ecs.counts[t.table]; r++) { const z = t.matrices[r * 16 + 14]; const y = t.matrices[r * 16 + 13]; if (y > 1 && y < 4 && Math.abs(t.matrices[r * 16 + 12]) < 6 && z > 4 && z < bz) { bz = z; best = r; } }
    const p = new THREE.Vector3(t.matrices[best * 16 + 12], t.matrices[best * 16 + 13], t.matrices[best * 16 + 14]).project(camera);
    return JSON.stringify([(p.x + 1) / 2 * W, (1 - p.y) / 2 * H]);
  }
  return JSON.stringify([W / 2, H / 2]);
};
globalThis.lastPickJson = () => JSON.stringify(globalThis.lastPick ?? null);
globalThis.takeStats = () => { const r = JSON.stringify({jsMs: jsTicks}); jsTicks = 0; return r; };
globalThis.finish = () => JSON.stringify({three: THREE.REVISION, node: process.version, unknown: env.unknown(), ext: env.stats(),
  info: renderer.info.render, memory: renderer.info.memory, programs: renderer.info.programs.length, ecs: ecs.stats});
