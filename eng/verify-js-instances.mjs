// node eng/verify-js-instances.mjs   (Node 24; no GPU, no .NET)
// js/engine/instances.js (InstancedLod) in JavaScript against three.js's own frustum, matrices and raycasts.
// The C# half is compared with the JavaScript by the page src/Samples.ThreeJs/js/pages/forest (?mode=check).
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {InstancedLod} = await import('../src/Engine.Js.Game/js/instances.js');

let seed = 5; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647, N = 3000, HEIGHT = 720;
const geometries = [24, 12, 6].map(n => new THREE.SphereGeometry(1, n, n)), material = new THREE.MeshBasicMaterial(), pixels = [60, 20, 3];
const make = options => {
  const lod = new InstancedLod(N, geometries.map((geometry, i) => ({geometry, material, pixels: pixels[i]})), {colors: true, attributes: {tag: 2}, ...options}), m = new THREE.Matrix4();
  for (let i = 0; i < N; i++) {
    m.compose(new THREE.Vector3(rnd() * 200 - 100, rnd() * 20, rnd() * 200 - 100), new THREE.Quaternion().random(), new THREE.Vector3().setScalar(.3 + rnd()));
    lod.setMatrixAt(i, m); lod.setColorAt(i, new THREE.Color(i / N, 0, 1)); lod.setAttributeAt(i, 'tag', i, -i);
  }
  return lod;
};
const drawnOf = lod => new Map(lod.meshes.flatMap((mesh, l) => Array.from({length: mesh.visible ? mesh.count : 0}, (_, n) => [lod.indexOf({object: mesh, instanceId: n}), l])));
// What each copy should be, from three.js: null (not seen) or its size on the screen.
function expected(lod, camera, i, m = new THREE.Matrix4()) {
  lod.getMatrixAt(i, m); m.premultiply(lod.matrixWorld);
  const ball = geometries[0].boundingSphere.clone(); ball.radius = Math.max(...geometries.map(g => g.boundingSphere.center.distanceTo(ball.center) + g.boundingSphere.radius)); ball.applyMatrix4(m);
  const frustum = new THREE.Frustum().setFromProjectionMatrix(new THREE.Matrix4().multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse));
  const planes = Math.min(...frustum.planes.map(p => p.distanceToPoint(ball.center) + ball.radius)), d = ball.center.distanceTo(camera.getWorldPosition(new THREE.Vector3())), focal = camera.projectionMatrix.elements[5] * HEIGHT / 2;
  return {planes, d, r: ball.radius, size: camera.isOrthographicCamera ? ball.radius * focal : d > ball.radius ? ball.radius * focal / d : focal};
}
let checks = 0; const EDGE = 1e-3;
for (const flat of [false, true]) for (const moved of [false, true]) {
  const lod = make({maxDistance: 80}), rig = new THREE.Group();
  if (moved) { lod.position.set(5, -2, 9); lod.rotation.set(.2, .7, -.1); lod.scale.setScalar(1.7); rig.position.set(3, 1, -4); }
  const camera = flat ? new THREE.OrthographicCamera(-32, 32, 18, -18, .1, 300) : new THREE.PerspectiveCamera(55, 16 / 9, .1, 300); rig.add(camera);
  for (let k = 0; k < 5; k++) {
    camera.position.set(30 * k - 60, 8, 40 - 9 * k); camera.lookAt(0, 0, 0);
    // A fresh history for each view: keeping a level a little longer is checked below.
    lod.choice.wanted.fill(255);
    assert.equal(lod.update(camera, HEIGHT), true); assert.equal(lod.update(camera, HEIGHT), false, 'nothing changed');
    const drawn = drawnOf(lod); assert(drawn.size > 20);
    for (let i = 0; i < N; i++) {
      const e = expected(lod, camera, i), far = e.d - e.r - 80;
      if (Math.abs(e.planes) < EDGE || Math.abs(far) < EDGE || pixels.some(p => Math.abs(e.size - p) < EDGE * p)) continue;
      const l = pixels.findIndex(p => e.size >= p), want = e.planes < 0 || far > 0 || l < 0 ? undefined : l;
      assert.equal(drawn.get(i), want, `copy ${i}, flat ${flat}, moved ${moved}, view ${k}`); checks++;
    }
    // The data of each drawn copy is its own.
    const got = new THREE.Matrix4(), own = new THREE.Matrix4();
    for (const mesh of lod.meshes) for (let n = 0; n < mesh.count; n++) { const i = lod.indexOf({object: mesh, instanceId: n}); mesh.getMatrixAt(n, got); lod.getMatrixAt(i, own); assert(got.equals(own)); assert.equal(mesh.geometry.attributes.tag.getY(n), -i); assert.equal(mesh.instanceColor.getX(n), Math.fround(i / N)); }
  }
}
const camera = new THREE.PerspectiveCamera(55, 16 / 9, .1, 300); camera.position.set(0, 8, 60); camera.lookAt(0, 0, 0);
{ // Near ones first, and the triangles are kept to: the far ones lose detail first.
  const lod = make({}), cost = geometries.map(g => g.index.count / 3), total = () => lod.meshes.reduce((s, m, l) => s + (m.visible ? m.count * cost[l] : 0), 0);
  lod.update(camera, HEIGHT); const free = total(), copies = drawnOf(lod).size, limit = copies * cost[2] + (free - copies * cost[2]) / 2;
  lod.maxTriangles = limit; assert(lod.update(camera, HEIGHT)); assert(total() <= limit && total() > limit * .9); assert.equal(drawnOf(lod).size, copies, 'no copy disappears');
}
{ // A level is kept until the size is 13 % under its limit.
  const lod = new InstancedLod(1, [{geometry: geometries[0], material, pixels: 60}, {geometry: geometries[1], material, pixels: 0}]), c = new THREE.PerspectiveCamera(55, 1, .1, 1000), focal = () => c.projectionMatrix.elements[5] * HEIGHT / 2;
  const at = size => { c.position.set(0, 0, focal() / size); c.lookAt(0, 0, 0); lod.update(c, HEIGHT); return lod.drawn.indexOf(1); };
  assert.deepEqual([61, 59, 53, 51, 59, 61].map(at), [0, 0, 0, 1, 1, 0]);
}
{ // Hidden, moved, picked; shadows also from behind the camera.
  const lod = make({shadow: {level: 2, distance: 30}}); lod.update(camera, HEIGHT);
  const [i] = drawnOf(lod).keys(); lod.setVisibleAt(i, false); assert(lod.update(camera, HEIGHT)); assert(!drawnOf(lod).has(i)); lod.setVisibleAt(i, true);
  const m = new THREE.Matrix4().makeTranslation(0, 7, 52); lod.setMatrixAt(i, m); lod.update(camera, HEIGHT); lod.updateMatrixWorld(true);
  const hits = new THREE.Raycaster(camera.position, new THREE.Vector3(0, -1, -8).normalize()).intersectObject(lod, true); assert.equal(lod.indexOf(hits[0]), i);
  const casts = new Set(Array.from(lod.choice.slots[3].subarray(0, lod.choice.counts[3])));
  for (let k = 0; k < N; k++) { const e = expected(lod, camera, k); if (Math.abs(e.d - e.r - 30) > EDGE) assert.equal(casts.has(k), e.d - e.r < 30); }
  lod.shadowMesh.onBeforeRender(); assert.equal(lod.shadowMesh.count, 0); lod.shadowMesh.onBeforeShadow(); assert.equal(lod.shadowMesh.count, casts.size);
  let freed = 0; const shared = geometries[0]; shared.addEventListener('dispose', () => freed++); lod.dispose(); assert.equal(freed, 0); assert(shared.attributes.position && shared.index); assert.equal(lod.children.length, 0);
}
{ // The GPU has room for the copies a level draws, not for all; what it was sent is always what is to be drawn, also after a change of colours or of what is shown.
  const lod = make({shadow: {level: 2, distance: 30}}), gpu = new Map(), c = camera.clone(); let grown = 0, sent = 0;
  for (let k = 0; k < 60; k++) {
    c.position.set(40 * Math.sin(k / 9), 20 + k, 60 + k); c.lookAt(0, 0, 0); const i = Math.floor(rnd() * N);
    if (k % 7 === 3) lod.setColorAt(i, new THREE.Color(rnd(), 1, 0)); if (k % 7 === 4) lod.setVisibleAt(i, false); if (k % 7 === 5) lod.setAttributeAt(i, 'tag', k, 9);
    lod.update(c, HEIGHT);
    lod.children.forEach((mesh, l) => {
      const n = lod.choice.counts[l]; if (!n || k % 4 === 2) return; assert(mesh.instanceMatrix.count >= n && mesh.instanceMatrix.count <= Math.max(256, Math.ceil(n * 1.25), mesh.userData.most ?? 0)); mesh.userData.most = mesh.instanceMatrix.count;
      mesh.userData.copies.forEach((a, s) => {
        const had = gpu.get(a); if (!had) { gpu.set(a, {version: a.version, data: a.array.slice()}); grown++; } else if (had.version !== a.version) { for (const r of a.updateRanges) { had.data.set(a.array.subarray(r.start, r.start + r.count), r.start); sent += r.count; } a.clearUpdateRanges(); had.version = a.version; }
        const own = lod.choice.sources[s], {data} = gpu.get(a); for (let j = 0; j < n; j++) { const from = lod.choice.slots[l][j]; for (let q = 0; q < a.itemSize; q++) assert.equal(data[j * a.itemSize + q], own[from * a.itemSize + q]); }
      });
    });
  }
  assert(grown > lod.children.length * 3 - 2 && sent > 0, `${grown} buffers, ${sent} numbers`); const [mesh] = lod.meshes, {geometry} = mesh; assert.equal(geometry.attributes.position, geometries[0].attributes.position); assert.equal(geometry.index, geometries[0].index);
}
for (const [f, code] of [[() => new InstancedLod(0, []), 'COUNT'], [() => new InstancedLod(1, []), 'LEVELS'], [() => new InstancedLod(1, [{geometry: geometries[0], material, pixels: 5}, {geometry: geometries[1], material, pixels: 9}]), 'PIXELS'], [() => make({}).setMatrixAt(N, new THREE.Matrix4()), 'INDEX'], [() => make({}).setAttributeAt(0, 'x', 1), 'ATTRIBUTE'], [() => make({}).setAttributeAt(0, 'tag', 1, 2, 3), 'ATTRIBUTE']]) assert.throws(f, e => e.message.includes('JS_INSTANCED_LOD_' + code), code);
console.log(`JS_INSTANCED_LOD PASS ${checks} copies compared with three.js`);
