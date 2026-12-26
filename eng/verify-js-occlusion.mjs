// node eng/verify-js-occlusion.mjs   (Node 24; no GPU, no .NET)
// js/engine/occlusion.js against rays: nothing that a ray of a finer grid reaches may be left out, and most of what none reaches is.
// The C# half is compared with the JavaScript by the page src/Samples.ThreeJs/js/pages/town (?mode=check).
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Occlusion} = await import('../src/Engine.Js.Game/js/occlusion.js'), {InstancedLod} = await import('../src/Engine.Js.Game/js/instances.js');
let seed = 11; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647, solid = new THREE.MeshBasicMaterial(), V = (x, y, z) => new THREE.Vector3(x, y, z);
// What three.js does with a scene, without a GPU: the objects it would draw, and those it would cast shadows from afterwards.
function render(scene, camera) {
  scene.updateMatrixWorld(); camera.updateMatrixWorld(); scene.onBeforeRender(null, scene, camera, null); const drawn = new Set(), casts = new Set();
  const walk = (o, to) => { if (!o.visible) return; if (o.layers.test(camera.layers)) { if (o.isLOD && to === drawn) o.update(camera); else if (o.isMesh) to.add(o); } o.children.forEach(c => walk(c, to)); };
  walk(scene, drawn); walk(scene, casts); return {drawn, casts};
}
let tested = 0, left = 0, unseen = 0;
for (let round = 0; round < 24; round++) {
  const scene = new THREE.Scene(), occlusion = new Occlusion(scene), walls = [], flat = round % 4 === 3;
  for (let i = 0; i < 14; i++) {
    const mirrored = i % 5 === 4, w = new THREE.Mesh(i % 3 ? new THREE.BoxGeometry(3 + 9 * rnd(), 3 + 7 * rnd(), .3 + 3 * rnd()) : new THREE.IcosahedronGeometry(2 + 3 * rnd(), 1), solid);
    w.position.set(rnd() * 40 - 20, rnd() * 4, rnd() * 30 - 15); w.rotation.set(rnd() * .4, rnd() * 6, rnd() * .4); if (mirrored) w.scale.x = -1; scene.add(w); occlusion.add(w); walls.push(w);
  }
  const things = Array.from({length: 150}, () => { const g = new THREE.Mesh(new THREE.BoxGeometry(.2 + rnd(), .2 + 2 * rnd(), .2 + rnd()), solid); g.position.set(rnd() * 60 - 30, rnd() * 6 - 1, rnd() * 60 - 40); g.rotation.set(rnd() * 6, rnd() * 6, 0); g.castShadow = true; scene.add(g); return g; });
  const camera = flat ? new THREE.OrthographicCamera(-24, 24, 13.5, -13.5, .1, 120) : new THREE.PerspectiveCamera(55, 16 / 9, .1, 200); camera.position.set(rnd() * 30 - 15, 2 + 6 * rnd(), 34); camera.lookAt(rnd() * 10 - 5, 1, -10);
  if (round % 6 === 5) { camera.updateMatrixWorld(); camera.position.copy(walls[0].position); } // from inside a wall
  const {drawn, casts} = render(scene, camera), seen = new Set(), ray = new THREE.Raycaster(), p = new THREE.Vector2(), frustum = new THREE.Frustum().setFromProjectionMatrix(new THREE.Matrix4().multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse));
  // Rays to points of each thing.
  for (const t of things) {
    if (!frustum.intersectsObject(t)) continue; tested++; let visible = false; const {width: w, height: h, depth: d} = t.geometry.parameters;
    for (let k = 0; k < 60 && !visible; k++) {
      const q = V((rnd() - .5) * w, (rnd() - .5) * h, (rnd() - .5) * d); q.setComponent(k % 3, (k & 4 ? .5 : -.5) * [w, h, d][k % 3]); t.localToWorld(q); const s = q.clone().project(camera); if (Math.abs(s.x) > 1 || Math.abs(s.y) > 1 || Math.abs(s.z) > 1) continue;
      ray.setFromCamera(p.set(s.x, s.y), camera); if (!flat) ray.near = 0; const far = q.distanceTo(ray.ray.origin), hit = ray.intersectObjects(walls)[0]; visible = !hit || hit.distance >= far - 1e-6;
    }
    if (visible) { seen.add(t); assert(drawn.has(t), `round ${round}: a thing in sight was left out`); } else { unseen++; if (!drawn.has(t)) left++; }
  }
  for (const w of walls) assert(casts.has(w)); for (const t of things) { assert(casts.has(t), 'the shadow is still cast'); assert.equal(t.layers.mask, 1); }
}
assert(unseen > 300 && left > unseen * .6, `${left} of ${unseen}`);
{ // One wall: what is behind it, beside it, in front of it, on it, and what is never left out.
  const scene = new THREE.Scene(), occlusion = new Occlusion(scene), wall = new THREE.Mesh(new THREE.PlaneGeometry(10, 10), solid), camera = new THREE.PerspectiveCamera(50, 1.5, .1, 100); camera.position.z = 10; scene.add(wall); occlusion.add(wall);
  const thing = (x, z, material = solid) => { const m = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), material); m.position.set(x, 0, z); scene.add(m); return m; };
  const behind = thing(0, -5), beside = thing(9, -5), front = thing(0, 2), poster = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), solid), always = thing(0, -5), over = thing(0, -5, new THREE.MeshBasicMaterial({depthTest: false})), grown = thing(0, -5); poster.position.z = .001; scene.add(poster);
  always.frustumCulled = false; grown.geometry.boundingSphere = new THREE.Sphere(V(0, 0, 0), 30); const child = thing(20, 0); behind.add(child); child.position.set(9, 0, 0);
  const is = (o, want) => assert.equal(render(scene, camera).drawn.has(o), want); is(behind, false); for (const o of [beside, front, poster, always, over, grown, wall, child]) is(o, true);
  assert.equal(occlusion.stats.hidden, 1); assert.deepEqual(scene.children.at(-1).name, 'engine-occlusion'); scene.add(thing(0, -8)); is(scene.children.at(-1), false);
  const box = new THREE.Box3(V(-1, -1, -4), V(1, 1, -3)); assert(occlusion.hides(camera, box)); assert(!occlusion.hides(camera, box.clone().translate(V(0, 0, 8))));
  wall.visible = false; is(behind, true); wall.visible = true; is(behind, false); wall.position.x = 30; is(behind, true); wall.position.x = 0; wall.rotation.y = Math.PI; is(behind, true); wall.rotation.y = 0; // its back is not drawn
  camera.position.z = -20; camera.lookAt(0, 0, 0); is(behind, true); camera.position.z = 10; camera.lookAt(0, 0, 0); occlusion.enabled = false; is(behind, true); occlusion.enabled = true; is(behind, false);
  let called = 0; scene.onBeforeRender = () => called++; is(behind, false); assert.equal(called, 1);
  // The copies of an InstancedLod: the hidden ones are not drawn, but cast shadows.
  const lod = new InstancedLod(100, [{geometry: new THREE.SphereGeometry(.2), material: solid, pixels: 0}], {shadow: {level: 0}}), m = new THREE.Matrix4(); for (let i = 0; i < 100; i++) lod.setMatrixAt(i, m.makeTranslation(i % 10 - 4.5, Math.floor(i / 10) - 4.5, i < 50 ? -8 : 3)); scene.add(lod);
  lod.update(camera, 720); assert.equal(lod.hidden, 50); assert(lod.drawn[0] > 20 && lod.drawn[0] <= 50); assert.equal(lod.choice.counts[1], 100); assert.equal(lod.update(camera, 720), false);
  wall.position.x = 40; assert(lod.update(camera, 720)); assert.equal(lod.hidden, 0); wall.position.x = 0; lod.update(camera, 720); assert.equal(lod.hidden, 50); occlusion.dispose(); lod.update(camera, 720); assert.equal(lod.hidden, 0); is(behind, true); assert.equal(called > 1, true);
}
{ // Another Occlusion in the same place is another picture, also for an InstancedLod that knew the first.
  const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, 1.5, .1, 100), seen = new Set(); camera.position.z = 10;
  for (let i = 0; i < 3; i++) { const o = new Occlusion(scene); o.look(camera); assert(!seen.has(o.version)); seen.add(o.version); o.dispose(); }
}
{ // Houses as an InstancedMesh, a shape inside a see-through thing, and wrong use.
  const scene = new THREE.Scene(), occlusion = new Occlusion(scene), camera = new THREE.PerspectiveCamera(50, 1.5, .1, 100); camera.position.z = 10; const row = new THREE.InstancedMesh(new THREE.BoxGeometry(4, 8, 1), solid, 3); for (let i = 0; i < 3; i++) row.setMatrixAt(i, new THREE.Matrix4().makeTranslation(4 * i - 4, 0, 0)); scene.add(row); occlusion.add(row);
  const behind = new THREE.Mesh(new THREE.SphereGeometry(1), solid); behind.position.set(2, 0, -5); scene.add(behind); assert(!render(scene, camera).drawn.has(behind)); row.count = 1; assert(render(scene, camera).drawn.has(behind));
  const glass = new THREE.Mesh(new THREE.BoxGeometry(12, 8, 1), new THREE.MeshBasicMaterial({transparent: true})); scene.add(glass); assert.throws(() => occlusion.add(glass), /JS_OCCLUSION_SEE_THROUGH/); occlusion.add(glass, {geometry: new THREE.BoxGeometry(12, 7, .5)}); assert(!render(scene, camera).drawn.has(behind));
  assert.throws(() => new Occlusion(scene), /JS_OCCLUSION_TWICE/); assert.throws(() => new Occlusion(new THREE.Group()), /JS_OCCLUSION_SCENE/); assert.throws(() => occlusion.add(new THREE.Group()), /JS_OCCLUSION_OBJECT/);
}
{ // A wall that is not drawn, or turned to glass, hides nothing from then on, and one with other points stands where they are.
  const scene = new THREE.Scene(), occlusion = new Occlusion(scene), camera = new THREE.PerspectiveCamera(50, 1.5, .1, 100), skin = new THREE.MeshBasicMaterial(), wall = new THREE.Mesh(new THREE.BoxGeometry(8, 8, 1), skin), behind = new THREE.Mesh(new THREE.SphereGeometry(1), solid); camera.position.z = 10; behind.position.z = -5; scene.add(wall, behind); occlusion.add(wall);
  const hidden = () => !render(scene, camera).drawn.has(behind); assert(hidden()); for (const [name, off, on] of [['visible', false, true], ['transparent', true, false], ['alphaTest', .5, 0], ['depthWrite', false, true], ['colorWrite', false, true]]) { skin[name] = off; assert(!hidden(), name); skin[name] = on; assert(hidden(), name); }
  wall.material = [skin, solid]; assert(hidden()); skin.visible = false; assert(!hidden()); skin.visible = true; wall.material = skin; assert(hidden());
  const old = wall.geometry.attributes.position, moved = old.clone().translate?.(0, 0, 0) ?? old.clone(); for (let i = 0; i < moved.count; i++) moved.setX(i, moved.getX(i) + 40); moved.version = old.version; wall.geometry.setAttribute('position', moved); wall.geometry.computeBoundingSphere(); assert(!hidden(), 'other points, same version'); wall.geometry.setAttribute('position', old); wall.geometry.computeBoundingSphere(); assert(hidden());
  const box = {geometry: new THREE.BoxGeometry(8, 8, .5)}; skin.transparent = true; occlusion.add(wall, box); assert(hidden()); skin.visible = false; assert(!hidden(), 'a shape given for what is not drawn');
}
{ // discardTarget: what is given up, and which targets stay.
  const {discardTarget} = await import('../src/Engine.Js.Game/js/targets.js'), log = [], gl = {READ_FRAMEBUFFER: 1, READ_FRAMEBUFFER_BINDING: 2, COLOR_ATTACHMENT0: 10, DEPTH_ATTACHMENT: 4, DEPTH_STENCIL_ATTACHMENT: 5, getParameter: () => 'before', bindFramebuffer: (t, b) => { gl.now = b; }, invalidateFramebuffer: (t, l) => log.push(gl.now + ':' + l)}, give = t => { log.length = 0; discardTarget({getContext: () => gl, properties: {get: () => ({__webglFramebuffer: 'f'})}}, t); return log.join(); };
  assert.equal(give(new THREE.WebGLRenderTarget(2, 2)), 'f:10,4'); assert.equal(give(new THREE.WebGLArrayRenderTarget(2, 2, 3)), ''); assert.equal(give(new THREE.WebGL3DRenderTarget(2, 2, 3)), '');
}
console.log(`JS_OCCLUSION PASS ${tested} things in view: ${left} of the ${unseen} out of sight were left out, none in sight`);
