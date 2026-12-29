// node eng/verify-js-crowd.mjs (Node 24, no GPU). Count actual visits as well as timing update on this machine.
import {registerHooks} from 'node:module';
import fs from 'node:fs';
import assert from 'node:assert/strict';
const root = new URL('../third_party/three/r174/', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: root + 'build/three.module.js', shortCircuit: true} : s.startsWith('three/addons/') ? {url: root + 'examples/jsm/' + s.slice(13), shortCircuit: true} : next(s, c)});
globalThis.self = globalThis;
globalThis.createImageBitmap ??= async () => ({width: 1, height: 1, close() {}});
globalThis.ProgressEvent ??= class {};
const T = await import('three'), {GLTFLoader} = await import('three/addons/loaders/GLTFLoader.js'), {clone} = await import('three/addons/utils/SkeletonUtils.js');
const J = '../src/Engine.Js.Game/js/', {Body} = await import(J + 'body.js'), {Animal} = await import(J + 'animal.js'), {Legs} = await import(J + 'legs.js');
const {Character, Ground} = await import(J + 'character.js'), {Terrain} = await import(J + 'terrain.js'), {Limbs} = await import(J + 'limbs.js');
const dt = 1 / 60;
async function load(path) {
  const bytes = fs.readFileSync(new URL(path, import.meta.url));
  return (await new GLTFLoader().parseAsync(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length), '')).scene;
}
const hero = await load('./binary-sdk/examples/js-character/src/hero.glb'), fox = await load('../assets/models/fox/Fox.glb');
function model(type) {
  if (type === Body) return clone(hero);
  const m = clone(fox); m.scale.setScalar(.0125); return m;
}
function box(w, h, d, x, y, z) {
  const m = new T.Mesh(new T.BoxGeometry(w, h, d)); m.position.set(x, y, z); return m;
}
function floor() { return box(100, 1, 100, 0, -.5, 0); }

// Timed region: only update, after the game has placed the models. A mixture has equal numbers.
function crowd(kind, count, boxes) {
  const level = new T.Group().add(floor()), actors = [];
  for (let i = 0; i < boxes; i++) level.add(box(1.4, .1, 1.4, (i % 20 - 9.5) * 2, .05, (Math.floor(i / 20) - 9.5) * 2));
  for (let i = 0; i < count; i++) {
    const type = kind === 'Body' || (kind === 'mixed' && i % 2) ? Body : Animal;
    const m = model(type);
    m.position.set((i % 25 - 12) * 1.5, 0, Math.floor(i / 25) * 1.5 - 16);
    actors.push(new type(m, {level}));
  }
  return {level, actors};
}
function step(actors) {
  for (const a of actors) a.object.position.z += (a instanceof Body ? 1.4 : 2) * dt;
  const start = performance.now();
  for (const a of actors) a.update(dt);
  return performance.now() - start;
}
function benchmark(kind, count, boxes, warm, frames) {
  const {actors, level} = crowd(kind, count, boxes);
  const visits = countVisits(level);
  for (let i = 0; i < warm; i++) step(actors);
  const times = Array.from({length: frames}, () => step(actors)).sort((a, b) => a - b);
  assert.equal(visits(), warm + frames, `${count} ${kind}, ${boxes} boxes: one level scan per step`);
  const ms = p => times[Math.ceil(frames * p) - 1];
  console.log(kind, count, boxes, 'boxes, median', ms(.5).toFixed(3), 'ms, p95', ms(.95).toFixed(3), 'ms');
  return ms(.5);
}
// Checks
function countVisits(root) {
  const update = root.updateWorldMatrix;
  let visits = 0;
  root.updateWorldMatrix = function (...args) { visits++; return update.apply(this, args); };
  return () => visits;
}
function height(actor, x = 0, z = 0) {
  const hit = {n: new T.Vector3()};
  assert.ok(actor.steps.under(x, z, hit), 'a floor under the feet');
  return hit.y;
}
function near(y, expected) { assert.ok(Math.abs(y - expected) < 1e-6, `height ${y}, expected ${expected}`); }
function pose(a) {
  const bones = [];
  a.object.traverse(o => {
    if (!o.isBone) return;
    o.updateWorldMatrix(true, false);
    bones.push(...o.matrixWorld.elements);
  });
  assert.ok(bones.length && bones.every(Number.isFinite));
  const feet = a.steps.feet.map(f => [f.air, ...f.foot.toArray(), ...f.n.toArray(), f.yaw]);
  return {bones, feet, values: {...a.values}};
}
function makeLevel() {
  const ground = floor(), lift = box(12, .1, 12, 0, -.05, 0), parent = new T.Group().add(lift);
  const extra = box(10, .1, 10, 0, .12, 0), root = new T.Group().add(ground, parent);
  return {root, move(i) {
    parent.position.set(Math.sin(i / 28) * .2, .04 + .02 * Math.sin(i / 15), 0);
    parent.rotation.y = i * .003;
    if (i === 10) root.add(extra);
    if (i === 20) extra.visible = false;
    if (i === 32) extra.visible = true;
    if (i === 40) root.remove(extra);
    if (i === 55) lift.userData.solid = false;
    if (i === 70) lift.userData.solid = true;
    if (i === 85) lift.geometry.setDrawRange(0, 0);
    if (i === 92) lift.geometry.setDrawRange(0, Infinity);
  }};
}

// Against one identical, independent level per actor, including when the first caller changes.
{
  const level = makeLevel(), visits = countVisits(level.root);
  const pairs = [Body, Animal, Legs, Body, Animal].map((type, i) => {
    const own = makeLevel();
    return {own, a: new type(model(type), {level: i % 2 ? [level.root] : level.root}), b: new type(model(type), {level: own.root}), x: i - 2};
  });
  for (let i = 0; i < 110; i++) {
    level.move(i);
    for (const {own, a, b, x} of pairs.reverse()) {
      own.move(i);
      for (const p of [a, b]) {
        p.object.position.set(x, 0, -1.5 + i * dt * (p instanceof Body ? 1.4 : 2));
        p.update(dt);
      }
      assert.deepEqual(pose(a), pose(b), `pose on frame ${i} at x=${x}`);
      assert.equal(height(a, x), height(b, x));
    }
    assert.equal(visits(), i + 1);
  }
}

// A Character and its Body, a separate Body and Legs. Lists are equal by ordered roots.
// Check that finding candidates for one doesn't overwrite the Character's current selection.
{
  const base = floor(), lift = box(20, .1, 20, 0, -.05, 0), level = [base, lift];
  const man = model(Body); man.position.x = -4;
  const c = new Character(man, {level}), attached = new Body(c);
  const a = new Body(model(Body), {level: [...level]}), b = new Legs(model(Legs), {level: [...level]});
  const limbs = new Limbs(a.object, {level});
  const visits = countVisits(base);
  for (let i = 1; i <= 60; i++) {
    lift.position.y += .001;
    if (i % 2) a.update(dt);
    c.update(dt); attached.update(dt);
    const nearby = [...c._some];
    if (!(i % 2)) a.update(dt);
    limbs.update(dt); b.update(dt);
    assert.equal(c.world.who, c);
    assert.deepEqual(c._some, nearby);
    assert.equal(visits(), i);
    near(height(a), i * .001); near(height(b), i * .001);
  }
  assert.ok(c.on && c.position.y > .05, 'the lift carries the Character');
  const other = new Animal(model(Animal), {level: [base, box(4, .1, 4, 0, .13, 0)]});
  other.update(dt); near(height(other), .18); near(height(a), .06);
}

// Compare the large-level search with an exhaustive ray, including equal-height
// hits, exact boundaries, movement after the first move and a changed geometry.
for (const axis of ['x', 'z']) {
  const {level, actors} = crowd('mixed', 4, 0), full = new Ground([level], null);
  const tiles = Array.from({length: 97}, (_, i) => {
    const t = box(1, .125, 1, 0, .0625, 0);
    t.position[axis] = i - 48; level.add(t); return t;
  });
  const tile = tiles[45], extra = tile.clone(), many = new T.InstancedMesh(new T.BoxGeometry(1, .25, 1), undefined, 1);
  const visits = countVisits(level);
  const changes = [
    () => level.add(extra),
    () => { tile.position[axis] = .25; },
    () => { tile.position[axis] = 31; },
    () => { tile.position.y += .0625; },
    () => { tile.visible = false; },
    () => level.remove(extra),
    () => { tiles[79].geometry.translate(0, .05, 0); },
    () => level.add(many),
    () => { many.setMatrixAt(0, new T.Matrix4().makeTranslation(16, .0625, 16)); many.instanceMatrix.needsUpdate = true; },
    () => { many.count = 0; },
    () => level.clear()
  ];
  for (const change of changes) {
    change();
    const before = visits();
    for (const a of actors) a.update(dt);
    assert.equal(visits(), before + 1);
    full.look(full);
    for (const s of [-50, -3, -.5, 0, .00001, .5, 16, 31, 31.5, 49, null]) {
      const from = new T.Vector3(0, 1, 0);
      if (s === null) from.set(16, 1, 16); else from[axis] = s;
      const to = from.clone().setY(-1), expected = full.ray(from, to);
      for (const a of actors) {
        const hit = a.steps.ground.ray(from, to);
        assert.equal(hit?.y, expected?.y);
        assert.equal(hit?.thing.source, expected?.thing.source);
      }
    }
  }
}

// A changed instance, a changed count including zero, changed ancestors and edited Terrain.
{
  const many = new T.InstancedMesh(new T.BoxGeometry(4, .125, 4), undefined, 2);
  const put = y => { many.setMatrixAt(1, new T.Matrix4().makeTranslation(0, y - .0625, 0)); many.instanceMatrix.needsUpdate = true; };
  many.setMatrixAt(0, new T.Matrix4().makeTranslation(8, 0, 0));
  const level = new T.Group().add(floor(), many), parent = new T.Group().add(level);
  const a = new Animal(model(Animal), {level}), b = new Body(model(Body), {level});
  const check = y => { for (const p of [a, b]) { p.update(dt); near(height(p), y); } };
  put(.125); check(.125); put(.1875); check(.1875);
  many.count = 1; check(0); many.count = 0; check(0); many.count = 2; check(.1875);
  parent.position.y = .025; check(.2125);
  const land = new Terrain({size: 32, spacing: 1, height: .0625});
  level.add(land); many.visible = false; check(.0875);
  land.flatten(0, 0, 3, {height: .125}); check(.15);
  level.remove(land); check(.025);
}

// A model is not its own floor, but a plain mesh beneath it is visible to its neighbour,
// including the transform just written by the owner. No permanent exclusions after reparenting.
{
  const level = new T.Group().add(floor()), m = model(Body), n = model(Animal);
  const a = new Body(m, {level}), b = new Animal(n, {level});
  const board = box(1, .1, 1, 0, .1, 0);
  level.add(m, n); m.add(new T.Group().add(board));
  a.update(dt); b.update(dt);
  near(height(a), 0); near(height(b), .15);
  b.update(dt); m.position.x = 2; a.update(dt); near(height(a, 2), 0);
  const rider = new Legs(model(Legs), {level});
  rider.update(dt); near(height(rider, 2), .15); near(height(rider), 0);
  level.add(board); a.update(dt); near(height(a), .15);
}

// A box under two feet moves between readers, then disappears. Each foot
// should keep the pose it observed, even after another reader saw a later one.
{
  const level = new T.Scene().add(floor()), carrier = new Body(model(Body), {level});
  const rider = new Body(model(Body), {level}), later = new Animal(model(Animal), {level});
  const board = box(3, .1, 3, 0, .05, 0);
  carrier.object.add(board); level.add(carrier.object);
  rider.update(dt);
  const feet = rider.steps.feet.map(f => f.foot.clone());
  for (const p of feet) near(p.y, .1);
  carrier.object.position.x += .06;
  carrier.update(dt); later.update(dt);
  near(height(later, 1.54), .1);
  board.visible = false;
  rider.update(dt);
  assert.deepEqual(rider.steps.feet.map(f => f.foot), feet);
  near(height(rider), 0);
}

// Different filters and worlds, including an ignore introduced after the first update.
{
  const pad = box(5, .1, 5, 0, .1, 0), level = new T.Group().add(floor(), pad);
  const a = new Body(model(Body), {level}); a.update(dt);
  const c = new Character(model(Body), {level, ignore: [pad]}), attached = new Body(c);
  const b = new Animal(model(Animal), {level});
  c.update(dt); attached.update(dt); a.update(dt); b.update(dt);
  near(height(attached), 0); near(height(a), .15); near(height(b), .15);
  const d = new Character(model(Body), {level, physics: {bodies: []}});
  assert.notEqual(c.world, d.world);
  assert.equal(d.world.things.has(pad), true);
}

// A different subset can run on the next callback, with no repeated caller.
{
  const level = floor(), a = new Body(model(Body), {level}), b = new Animal(model(Animal), {level});
  a.update(dt); near(height(a), 0);
  await Promise.resolve();
  level.position.y += .1; b.update(dt); near(height(b), .1);
}
for (const [type, code] of [[Body, 'BODY_LEVEL'], [Animal, 'ANIMAL_LEVEL'], [Legs, 'LEGS_LEVEL']])
  assert.throws(() => new type(model(type), {level: [floor(), {}]}), {code});
{
  const level = new T.Group().add(floor()), m = model(Body);
  const a = new Body(m, {level}), b = new Animal(model(Animal), {level});
  const batch = new T.BatchedMesh(1, 24, 36, new T.MeshBasicMaterial());
  batch.addGeometry(new T.BoxGeometry()); level.add(m); m.add(batch);
  a.update(dt);
  assert.throws(() => b.update(dt), {code: 'CHARACTER_LEVEL'});
}
console.log('crowd: ground, poses, timing of reads and errors OK');
// Wall time is diagnostic: the repeatable performance check is the visit count.
for (const count of [100, 500]) for (const kind of ['Body', 'Animal', 'mixed']) {
  const flat = benchmark(kind, count, 0, 20, 60), boxes = benchmark(kind, count, 400, 20, 60);
  console.log('  boxes / flat', (boxes / flat).toFixed(2), '(goal <= 2)');
}
console.log('JS_CROWD PASS');
