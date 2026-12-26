// node eng/verify-js-world.mjs   (Node 24; no GPU, no .NET)
// js/engine/world.js: which squares exist, what is given back, what is saved, the floor to walk on. The GPU half: src/Samples.ThreeJs/js/pages/bigtown.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {World} = await import('../src/Engine.Js.Game/js/world.js'), {NavMesh, Crowd} = await import('../src/Engine.Js.Game/js/navigation.js'), {Occlusion} = await import('../src/Engine.Js.Game/js/occlusion.js');
const tick = () => new Promise(r => setTimeout(r, 0)), camera = new THREE.PerspectiveCamera(60, 1.5, .1, 500), living = new Set(), watch = r => { living.add(r); r.addEventListener('dispose', () => { assert(living.delete(r), 'given back twice'); }); return r; };
const settle = async world => { for (let i = 0; i < 400; i++) { world.update(camera); await tick(); if (!world.stats.waiting && !world.trash.length && !world.nav?.pending.size && !world.building) return; } assert.fail('never settles ' + JSON.stringify(world.stats)); };
{ // A long walk: always the squares around the camera, nothing left behind, shared things kept.
  const scene = new THREE.Scene(), shared = watch(new THREE.BoxGeometry()), paint = watch(new THREE.MeshBasicMaterial()), nav = new NavMesh([]), occlusion = new Occlusion(scene), world = new World(scene, {size: 20, distance: 45, farDistance: 90, nav, occlusion, renderer: {}});
  world.keep(shared, paint); let built = 0, in_ = 0, out = 0;
  world.build = async (x, z, saved) => { built++; await tick(); const g = new THREE.Group(), map = watch(new THREE.DataTexture(new Uint8Array(4), 1, 1)), floor = new THREE.Mesh(watch(new THREE.PlaneGeometry(20, 20).rotateX(-Math.PI / 2)), watch(new THREE.MeshBasicMaterial({map}))), house = new THREE.Mesh(shared, paint); house.scale.set(5, 6, 5); house.position.y = 3; house.userData.occluder = true; g.add(floor, house); g.userData.visits = (saved?.visits ?? 0) + 1; return g; };
  world.far = () => new THREE.Mesh(shared, paint); world.save = g => ({visits: g.userData.visits}); world.entered = () => in_++; world.left = () => out++;
  await world.load(camera.position); const first = world.stats.near; assert(first >= 21 && first <= 32, 'squares ' + first); assert.equal(nav.sources.size, first); assert.equal(occlusion.hiders.length, first);
  for (let i = 0; i <= 200; i++) { camera.position.x = i * 3; world.update(camera); await tick(); }
  await settle(world); for (const s of world.squares.values()) { const dx = Math.max(0, Math.abs(camera.position.x - s.x * 20) - 10), dz = Math.max(0, Math.abs(s.z * 20) - 10), d = Math.hypot(dx, dz); assert(d <= 98.01); assert.equal(!!s.near, d <= 45 || !!s.near && d <= 53.01); if (s.far?.group) assert.equal(s.far.group.visible, s.near?.state !== 'there'); }
  assert.equal(living.size, 2 + 3 * world.stats.near, 'left behind'); assert.equal(nav.sources.size, world.stats.near); assert.equal(occlusion.hiders.length, world.stats.near); assert.equal(in_ - out, world.stats.near);
  camera.position.x = 0; await settle(world); assert.equal(world.at(new THREE.Vector3(3, 0, -2)).group.userData.visits, 2, 'saved'); assert.deepEqual(world.at(new THREE.Vector3(23, 0, -2)).local.toArray(), [3, 0, -2]);
  // Somebody walks over the edges of squares, and gets there.
  const crowd = new Crowd(nav), a = crowd.add(new THREE.Vector3(-7, 0, 7), {speed: 6}); a.goTo(new THREE.Vector3(33, 0, -7)); let t = 0; for (; t < 30 && a.state !== 'arrived'; t += 1 / 60) crowd.update(1 / 60); assert(a.position.distanceTo(new THREE.Vector3(33, 0, -7)) < .5, 'arrives over the edges');
  const data = JSON.parse(JSON.stringify(world)); assert(Object.keys(data).length > 30); const other = new World(new THREE.Scene(), {size: 20, distance: 15, renderer: {}}).fromJSON(data); let got; other.build = (x, z, s) => { if (!x && !z) got = s; return null; }; other.entered = other.left = () => assert.fail('nothing is there'); await other.load(new THREE.Vector3()); assert.equal(got.visits, 2);
  world.dispose(); await tick(); assert.deepEqual(living, new Set([shared, paint])); assert.equal(nav.sources.size, 0); assert.equal(nav.stats.areas ?? 0, 0); assert.equal(scene.children.filter(c => c.isGroup).length, 0); console.log(`  walk of 600 m: ${built} squares made, ${first} at a time`);
}
{ // Work is spread: the floor of a square comes in parts, and equals the floor made at once.
  const make = () => { const g = new THREE.Group(); let s = 3; const r = () => (s = s * 16807 % 2147483647) / 2147483647; const f = new THREE.Mesh(new THREE.PlaneGeometry(60, 60).rotateX(-Math.PI / 2)); g.add(f); for (let i = 0; i < 60; i++) { const b = new THREE.Mesh(new THREE.BoxGeometry(1 + r() * 2, 2, 1 + r() * 2)); b.position.set(r() * 56 - 28, 1, r() * 56 - 28); g.add(b); } g.updateMatrixWorld(true); return g; };
  const once = new NavMesh(make()), parts = new NavMesh([]); parts.addLater(make()); let calls = 0; while (!parts.work(.2)) calls++; assert(calls > 5, 'in parts ' + calls);
  let s = 9; const r = () => (s = s * 16807 % 2147483647) / 2147483647; for (let i = 0; i < 60; i++) { const a = once.random(r), b = once.random(r), p = once.findPath(a, b), q = parts.findPath(a, b); assert.equal(p.complete, q.complete); assert(Math.abs(p.length - q.length) < .02 * p.length + .05, `${p.length} ${q.length}`); }
}
{ // A build that fails is tried again, then left; the others are not held up. What is not an object is told.
  const error = console.error, said = []; console.error = t => said.push(t); const world = new World(new THREE.Scene(), {size: 10, distance: 12, renderer: {}}); world.build = async (x, z) => { if (!x && !z) throw Error('no file'); if (x === 1 && !z) return 5; return new THREE.Group(); };
  await world.load(new THREE.Vector3()); console.error = error; assert.equal(world.stats.failed, 2); assert.equal(world.building, 0); assert(said.some(t => t.includes('JS_WORLD_BUILD') && t.includes('no file')) && said.some(t => t.includes('Object3D')));
  // Left while it was being made: nothing comes into the scene.
  const scene = new THREE.Scene(), late = new World(scene, {size: 10, distance: 4, renderer: {}}); let go; const g = new THREE.Group(), geo = new THREE.BoxGeometry(); let gone = 0; geo.addEventListener('dispose', () => gone++); g.add(new THREE.Mesh(geo)); late.build = x => x ? null : new Promise(r => go = () => r(g)); camera.position.set(0, 0, 0); late.update(camera); camera.position.set(100, 0, 0); late.update(camera); go(); await tick(); late.update(camera); late.update(camera); assert.equal(g.parent, null); assert.equal(gone, 1);
  for (const [f, code] of [[() => new World({}), 'JS_WORLD_SCENE'], [() => new World(scene, {sise: 3}), 'JS_WORLD_SETTING'], [() => new World(scene, {size: 1, distance: 500}), 'JS_WORLD_SETTING'], [() => new World(scene).update(camera), 'JS_WORLD_BUILD']]) assert.throws(f, e => e.message.startsWith(code));
}
console.log('JS_WORLD PASS');
