// J12 entry: boids moved by C# EcsWorld systems (one world per shard of at most 8192), drawn here: one InstancedMesh per
// shard on the bridge's shared matrices. The page owns the look only (ecs-scale-scene.js, the same file as the Chrome page).
import {browser} from './engine/dom.js';
import {environment} from './engine/gl.js';
import {EcsBridge} from './engine/ecs.js';
import {png} from './png.js';
import {makeScene, visibleFraction} from './ecs-scale-scene.js';
import * as THREE from 'three';
const W = globalThis.outputWidth, H = globalThis.outputHeight;
const host = globalThis.__host;
const info = JSON.parse(host.info());
const dom = browser({width: W, height: H});
globalThis.__dom = dom;
const env = environment({host, ring: globalThis.__ring, partWords: globalThis.__partWords, info, width: W, height: H, canvas: dom.canvas});
const cfg = JSON.parse(globalThis.scaleConfig);
const zlib = process.getBuiltinModule('node:zlib'), fs = process.getBuiltinModule('node:fs');
const {PerformanceObserver} = process.getBuiltinModule('node:perf_hooks');
const v8 = process.getBuiltinModule('node:v8');

const renderer = new THREE.WebGLRenderer({canvas: dom.canvas, antialias: true});
renderer.setSize(W, H, false);
renderer.setPixelRatio(1);
const {scene, camera, geometry, material} = makeScene(THREE, {side: cfg.side, camera: cfg.camera, width: W, height: H});
const bridges = globalThis.__ecsShards.map(shared => new EcsBridge(shared));
for (const b of bridges) scene.add(b.define(0, {instanced: true, geometry, material}));
const timing = new Float64Array(globalThis.__timing);

// JS garbage collection seen by V8 in this process (node:perf_hooks 'gc' entries), from resetGc() on.
let gc = {count: 0, ms: 0, byKind: {}};
new PerformanceObserver(list => {
  for (const e of list.getEntries()) { gc.count++; gc.ms += e.duration; const k = String(e.detail?.kind ?? e.kind); gc.byKind[k] = (gc.byKind[k] ?? 0) + 1; }
}).observe({entryTypes: ['gc']});
let heapAtReset = v8.getHeapStatistics().used_heap_size;
globalThis.resetGc = () => { gc = {count: 0, ms: 0, byKind: {}}; heapAtReset = v8.getHeapStatistics().used_heap_size; return ''; };
globalThis.gcStats = () => JSON.stringify({...gc, heapUsedAtReset: heapAtReset, heapUsedNow: v8.getHeapStatistics().used_heap_size});

globalThis.frame = (t, i, base) => {
  env.begin(base);
  const t0 = performance.now();
  for (const b of bridges) b.update();
  const t1 = performance.now();
  renderer.render(scene, camera);
  timing[0] = t1 - t0; timing[1] = performance.now() - t1;
  return env.endFrame();
};
globalThis.capture = (file, base) => {
  env.begin(base);
  const px = new Uint8Array(W * H * 4);
  env.gl.readPixels(0, 0, W, H, env.gl.RGBA, env.gl.UNSIGNED_BYTE, px);
  if (file) fs.writeFileSync(file, png(px, W, H, zlib));
  return env.endFrame();
};
globalThis.visibleFraction = () => JSON.stringify(visibleFraction(THREE, camera, bridges.map(b => ({matrices: b.tables[0].matrices, count: b.counts[0]}))));
globalThis.finish = () => JSON.stringify({three: THREE.REVISION, node: process.version, unknown: env.unknown(), ext: env.stats(),
  info: renderer.info.render, memory: renderer.info.memory, programs: renderer.info.programs.length, meshes: bridges.length, ecs: bridges.map(b => b.stats)});
