// node eng/verify-js-crowd.mjs (Node 24, no GPU). Count actual visits as well as timing update on this machine.
import {registerHooks} from 'node:module';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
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
// Compare a shared cell lookup with the full list, including ties on
// boundaries and the first lookup after the platform crosses a cell.
{
  const level = new T.Group().add(floor());
  for (let z = -4; z <= 4; z++) for (let x = -4; x <= 4; x++) level.add(box(1, .25, 1, x, .125, z));
  const lift = box(1, .25, 1, -4, .375, -1);
  level.add(lift);
  const feet = [0, 1].map(() => Ground.forFeet([level], new T.Group()));
  const full = new Ground([level], null);
  for (let i = 0; i <= 8; i++) {
    lift.position.x = i - 4;
    full.look(full);
    for (const f of feet) f.look();
    for (let x = -4; x <= 4; x += .5) for (const dx of [0, .0002, .6]) {
      const start = new T.Vector3(x, 2, -1), end = new T.Vector3(x + dx, -1, -1);
      const a = feet[1].ray(start, end), b = full.ray(start, end);
      assert.equal(a.thing.source, b.thing.source);
      assert.equal(a.t, b.t);
      assert.deepEqual(a.n, b.n);
    }
  }
}
console.log('crowd: ground, poses, timing of reads and errors OK');

execFileSync(process.execPath, [fileURLToPath(new URL('make-pose-cs.mjs', import.meta.url)), '--check']);
// The JS source of the native solver against the general JS path. Keep
// references acquired before update, including the actual elements array.
// Reads must not need an intervening renderer or an explicit batch flush.
const {PoseSolve, MARK} = await import(J + 'pose-solve.js');
const {Animator} = await import(J + 'animator.js'), {Ragdoll} = await import(J + 'ragdoll.js');
const {Cloth, Sway} = await import(J + 'cloth.js');
class CountedPose extends PoseSolve {
  calls = 0;
  body() { this.calls++; super.body(); }
  animal() { this.calls++; super.animal(); }
}
function paired(type, options = {}, make = model) {
  const level = floor();
  const ref = new type(make(type), {level, ...options});
  const host = globalThis.__enginePoses;
  try {
    globalThis.__enginePoses = {mark: MARK, create: n => new CountedPose(n)};
    const fast = new type(make(type), {level, ...options});
    assert.ok(fast._solver && !ref._solver);
    for (const mark of [undefined, 'another']) {
      globalThis.__enginePoses = {mark, create: () => { throw Error('a host of another version was used'); }};
      assert.ok(!new type(make(type), {level, ...options})._solver);
    }
    return [fast, ref];
  } finally {
    if (host === undefined) delete globalThis.__enginePoses;
    else globalThis.__enginePoses = host;
  }
}
function retained(a) {
  const {values, steps: {feet}} = a;
  const bones = a.own.map(({bone}) => {
    const {position, rotation, quaternion, matrixWorld: {elements}} = bone;
    return () => [...position, ...quaternion, rotation.x, rotation.y, rotation.z, ...elements];
  });
  return () => [
    ...feet.flatMap(f => [...f.foot, ...f.n, f.yaw, f.air, f.s, f.u]),
    ...Object.values(values ?? {}), ...bones.flatMap(read => read()),
    ...(a.order ?? []).flatMap(r => r.part.by.toArray())
  ];
}
function equalNumbers(x, y, label) {
  assert.ok(x.length && x.length === y.length, label);
  const i = x.findIndex((v, i) => v !== y[i]);
  if (i !== -1) assert.fail(`${label} [${i}] ${x[i]} vs ${y[i]}`);
}
for (const type of [Body, Animal]) {
  const pair = paired(type), read = pair.map(retained);
  const skin = pair.map(a => a.object.getObjectByProperty('isSkinnedMesh', true));
  for (let i = 0; i < 100; i++) {
    for (const a of pair) {
      a.object.position.set(.2 * Math.sin(i * .03), 0, .04 * i);
      a.object.rotation.y = i * .017;
      if (i === 18) a.own[2].bone.rotateX(.15);
      if (i === 29) a.own[0].bone.position.y += .01;
      if (type === Animal) a.wag = .3;
      assert.equal(a.update(i % 9 === 0 ? 0 : dt, {grounded: true, crouching: i < 20, speed: i}), a);
    }
    assert.ok(pair[0]._solver);
    equalNumbers(read[0](), read[1](), type.name + ' immediate ' + i);
    assert.deepEqual(pair[0].values, pair[1].values);
    if (type === Body) assert.equal(pair[0].values.speed, i);
    else assert.deepEqual(pair[0].feet, pair[1].feet);
    for (const a of pair) a.object.updateMatrixWorld(true);
    for (const mesh of skin) mesh.skeleton.update();
    equalNumbers(skin[0].skeleton.boneMatrices, skin[1].skeleton.boneMatrices, 'skinning ' + i);
    equalNumbers(read[0](), read[1](), type.name + ' world ' + i);
  }
  // A callback in the second update sees the first update's pose. Both
  // walkers must resolve targets immediately, including on the native path.
  const order = [];
  let firstPose;
  for (const [i, a] of pair.entries()) {
    a.look(() => {
      order.push(i);
      if (i) equalNumbers(read[0](), firstPose, 'other pose in callback');
      return new T.Vector3(1, 1, 4);
    });
    a.update(dt);
    if (!i) firstPose = read[0]();
    assert.deepEqual(order, i ? [0, 1] : [0]);
    if (!i) assert.equal(a._solver.solve.calls, 101);
  }
  equalNumbers(read[0](), read[1](), type.name + ' look');
  pair[0].look(() => null);
  assert.throws(() => pair[0].update(dt), {code: type === Body ? 'BODY_TARGET' : 'ANIMAL_TARGET'});
}

// A downstream consumer runs immediately, then the next walk must account
// for its edits to the same skeleton.
for (const kind of ['limbs', 'animator', 'cloth', 'sway', 'ragdoll']) {
  const pair = paired(kind === 'sway' ? Animal : Body);
  const follow = pair.map(a => {
    if (kind === 'limbs') return new Limbs(a.object).hold('leftHand', new T.Vector3(.3, 1.1, .6));
    if (kind === 'animator') {
      const track = new T.QuaternionKeyframeTrack('chest.quaternion', [0, 1], [0, 0, 0, 1, .6, 0, 0, .8]);
      return new Animator(a.object, [new T.AnimationClip('idle', 1, [track])], {move: {idle: 0}});
    }
    if (kind === 'sway') return new Sway(a.object, {bones: [a.tail[0].r.bone]});
    if (kind === 'ragdoll') return new Ragdoll(a.object, {ground: 0});
    const cape = new T.Mesh(new T.PlaneGeometry(.4, .6, 4, 5), new T.MeshBasicMaterial({side: T.DoubleSide}));
    a.human.bones.chest.add(cape);
    return new Cloth(cape, {pin: 'top'});
  });
  for (let i = 0; i < 12; i++) {
    for (const [k, a] of pair.entries()) {
      a.object.position.z = i * .025;
      a.update(dt);
      if (i === 11 && kind === 'ragdoll') follow[k].fall();
      follow[k].update(dt, {speed: 0});
    }
    assert.deepEqual(pose(pair[0]), pose(pair[1]), kind + ' after walk ' + i);
    if (kind === 'cloth') assert.deepEqual(follow[0].positionOf(0), follow[1].positionOf(0));
  }
}

// Named toe, finger and thumb chains use distinct rotation axes.
{
  const pair = paired(Body, {}, () => {
    const root = model(Body);
    for (const side of ['L', 'R']) {
      const toe = new T.Bone();
      toe.name = 'toe' + side; toe.position.z = .08;
      root.getObjectByName('foot' + side).add(toe);
      for (const kind of ['Thumb', 'Index']) {
        let parent = root.getObjectByName('hand' + side);
        for (let j = 1; j <= 3; j++) {
          const b = new T.Bone();
          b.name = (side === 'L' ? 'Left' : 'Right') + 'Hand' + kind + j;
          b.position.set(side === 'R' ? -.02 : .02, 0, .004);
          parent.add(b); parent = b;
        }
      }
    }
    return root;
  });
  for (let i = 0; i < 60; i++) {
    for (const a of pair) { a.object.position.z += .07; a.update(dt); }
    assert.deepEqual(pose(pair[0]), pose(pair[1]), 'fingers and toes ' + i);
  }
}

// Start an action after a stretch of ordinary walking. This exercises
// transfer of the spring, eye and foot histories in both directions of travel.
for (const mode of ['pose', 'act', 'hit', 'jump', 'eat', 'sit', 'flight']) {
  const type = ['eat', 'sit', 'flight'].includes(mode) ? Animal : Body;
  const pair = paired(type), solver = pair[0]._solver.solve;
  const calls = [0, 0];
  for (let i = 0; i < 220; i++) {
    const before = solver.calls;
    for (const [k, a] of pair.entries()) {
      a.object.position.z = Math.min(i, 40) * .021;
      if (i === 40) {
        if (mode === 'pose') a.pose.chest.turn = .3;
        if (mode === 'act') a.act([[.2, {hips: {down: .2}}], [.1]], {end: () => calls[k]++});
        if (mode === 'hit') a.hit(new T.Vector3(.2, 0, 1));
        if (mode === 'eat') a.eat(() => { calls[k]++; return new T.Vector3(0, .2, 2); });
        if (mode === 'sit') a.rest('sit');
      }
      if (i === 70) {
        if (mode === 'eat') a.eat(false);
        if (mode === 'pose') a.pose.chest = {};
        if (mode === 'sit') a.rest('lie');
      }
      if (i >= 84) {
        if (mode === 'sit') a.rest(null);
        a.object.position.z += (i - 83) * .025;
      }
      const jump = mode === 'jump' || mode === 'flight';
      a.update(dt, {grounded: !jump || i < 40 || i >= 58, up: (49 - i) * .2});
    }
    const used = solver.calls - before;
    if (i < 40 || i >= 200 || !['act', 'eat'].includes(mode)) assert.equal(used, 1, mode + ' frame ' + i);
    if (i === 52 && ['act', 'eat'].includes(mode)) assert.equal(used, 0, mode + ' in JS');
    assert.deepEqual(pose(pair[0]), pose(pair[1]), mode + ' frame ' + i);
    assert.equal(calls[0], calls[1]);
  }
  if (mode === 'act' || mode === 'eat') assert.ok(calls[0] > 0);
}

// Repeated interruptions with a live target, even when an action starts
// inside look(), must not lose a step or change which pose a callback sees.
for (const type of [Body, Animal]) {
  const person = type === Body;
  const pair = paired(type), read = pair.map(retained), events = [[], []];
  const target = new T.Group(), solver = pair[0]._solver.solve;
  for (let i = 0; i < 260; i++) {
    target.position.set(Math.cos(i * .06), .85, 1.5 + Math.sin(i * .025));
    const before = solver.calls;
    for (const [k, a] of pair.entries()) {
      a.object.position.set(0, i < 30 ? .6 : 0, .01 * i);
      if (!i) a.look(target, {strength: .74});
      if (i === 18) a.look(() => {
        events[k].push(a.own[1].bone.quaternion.toArray());
        if (events[k].length === 3 && person) {
          a.hit(new T.Vector3(1, -.2, 0));
          a.act([[.2, {leftUpperArm: {forward: 1.1}}], [.2]], {end() {
            events[k].push('end');
            a.pose.leftFoot = {turn: .1, raise: .13, keep: .75};
          }});
        }
        return a.own[2].bone;
      });
      if (i === 65) a.look(null);
      if (i === 74 && person) {
        a.pose.hips = {down: .14, bend: .15, lean: .1, turn: -.15, keep: .7};
        a.pose.rightUpperLeg = {forward: .2, twist: -.25, raise: .31};
        a.pose.leftShoulder.forward = .4;
        a.pose.leftLowerArm.twist = .28;
      }
      if (i === 90) a.look(target.position);
      if (i === 185 && person) for (const name of Object.keys(a.pose)) a.pose[name] = {};
      const swimming = person && i >= 84 && i < 103;
      a.update([dt, 0, .012, .073, .11][i % 5], {grounded: i >= 30 && !(i >= 160 && i < 190), up: (14 - i % 40) * .21, swimming, under: swimming && i > 95});
    }
    if (i < 20 || i >= 156 || !person) assert.equal(solver.calls, before + 1);
    if (person && (i === 20 || i === 99)) assert.equal(solver.calls, before);
    assert.deepEqual(events[0], events[1]);
    equalNumbers(read[0](), read[1](), type.name + ' combined ' + i);
    assert.deepEqual(pose(pair[0]), pose(pair[1]));
  }
  if (person) assert.ok(events[0].includes('end'));
}

// An external look target can be picked up and put down between steps.
for (const type of [Body, Animal]) {
  const pair = paired(type), read = pair.map(retained);
  const targets = pair.map(a => {
    const t = new T.Group();
    t.position.set(.3, .5, 2);
    a.look(t);
    return t;
  });
  for (let i = 0; i < 36; i++) {
    for (const [k, a] of pair.entries()) {
      if (i === 8) a.own[2].bone.add(targets[k]);
      if (i === 24) targets[k].removeFromParent();
      a.object.position.z += .022;
      a.update(dt);
    }
    equalNumbers(read[0](), read[1](), type.name + ' reparented target ' + i);
    assert.deepEqual(pose(pair[0]), pose(pair[1]));
  }
}

// A function feeding a stationary animal is sampled for both the gaze
// and the height. Then the native solver takes over the same mouth search.
{
  const pair = paired(Animal), solver = pair[0]._solver.solve;
  const trough = new T.Group(), samples = [[], []];
  for (let i = 0; i < 320; i++) {
    trough.position.set(.1, .14 + .08 * Math.sin(i / 8), 1.3);
    const before = solver.calls, count = samples[0].length;
    for (const [k, a] of pair.entries()) {
      if (i === 0) a.eat(true);
      if (i === 30) a.eat(() => { samples[k].push(a.time); return trough; });
      if (i === 61) a.eat(trough);
      if (i === 89) a.eat(true);
      if (i === 115) a.eat(false);
      if (i === 164) a.eat(() => { samples[k].push(a.time); return trough; });
      if (i >= 169) a.object.position.z += .05;
      a.update(dt);
    }
    if (i < 30 || (i >= 61 && i < 164) || i >= 310) assert.equal(solver.calls, before + 1);
    if (i === 38) assert.equal(samples[0].length - count, 2);
    assert.deepEqual(samples[0], samples[1]);
    assert.deepEqual(pose(pair[0]), pose(pair[1]), 'mouth ' + i);
  }
}

// Same pose adapter with a controller, including a real jump and landing.
for (const type of [Body, Animal]) {
  const pair = paired(type, {}, t => new Character(model(t), {level: floor()}));
  const solver = pair[0]._solver.solve, target = new T.Vector3(.7, 1.6, 8);
  let flew = false;
  for (let i = 0; i < 130; i++) {
    for (const a of pair) {
      if (i === 15) a.character.jump();
      a.character.update(dt, {z: .6, crouch: i >= 94});
      a.look(target);
      a.update(dt);
    }
    if (!pair[0].character.grounded) flew = true;
    assert.equal(solver.calls, i + 1);
    assert.deepEqual(pose(pair[0]), pose(pair[1]), type.name + ' controller ' + i);
  }
  assert.ok(flew && pair[0].character.grounded);
}

// Clip overlays read the animation afresh. Read back the result before
// any scene update, through references acquired before the first frame.
for (const type of [Body, Animal]) {
  const pair = paired(type, {walk: false}), solver = pair[0]._solver.solve, read = pair.map(retained);
  const target = new T.Vector3(-1, .7, 2);
  for (let i = 0; i < 115; i++) {
    const before = solver.calls;
    for (const a of pair) {
      a.own[1].bone.rotation.x = .1 * Math.sin(i / 7);
      a.own[0].bone.position.x = .015 * Math.sin(i / 5);
      if (!i) a.look(target);
      if (type === Body) {
        a.pose.rightUpperArm = {raise: .3, forward: -.12, twist: .5, keep: .6};
        a.pose.hips.down = i >= 7 && i < 28 ? .17 : 0;
      } else if (i === 24) a.rest('lie');
      a.update(dt);
    }
    if (type === Animal || i < 7 || i >= 28) assert.equal(solver.calls, before + 1);
    equalNumbers(read[0](), read[1](), type.name + ' over clip ' + i);
    assert.deepEqual(pose(pair[0]), pose(pair[1]));
  }
}

// Another walker can stand on a mesh attached to a just-posed bone.
{
  const level = new T.Group().add(floor());
  const [carrier] = paired(Body, {level});
  const rider = new Animal(model(Animal), {level});
  level.add(carrier.object);
  const board = box(.8, .06, .8, 0, 0, 0);
  const hand = carrier.human.bones.leftHand;
  hand.add(board);
  for (let i = 0; i < 30; i++) {
    carrier.object.position.z += .04;
    carrier.update(dt);
    rider.update(dt);
    const point = hand.getWorldPosition(new T.Vector3());
    const hit = rider.steps.ground.ray(point.clone().setY(point.y + 1), point.clone().setY(point.y - 1));
    assert.equal(hit.thing.source, board);
    const ray = new T.Raycaster(point.clone().setY(point.y + 1), new T.Vector3(0, -1, 0));
    near(hit.y, ray.intersectObject(board)[0].point.y);
  }
}
console.log('crowd: synchronous bone, feet, values, consumers and transitions OK');

// Wall time is diagnostic: the repeatable performance check is the visit count.
for (const count of [100, 500]) for (const kind of ['Body', 'Animal', 'mixed']) {
  const flat = benchmark(kind, count, 0, 20, 60), boxes = benchmark(kind, count, 400, 20, 60);
  console.log('  boxes / flat', (boxes / flat).toFixed(2), '(goal <= 2)');
}
console.log('JS_CROWD PASS');
