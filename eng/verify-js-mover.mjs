// node eng/verify-js-mover.mjs   (Node 24; no GPU, no .NET; some seconds)      CANNON_ES=<path of dist/cannon-es.js>: with the pushing as well
// js/engine/character.js: walking on any mesh of the level, being carried and pushed by what moves, pushing, pulling and standing on bodies of cannon-es, mistakes. In the exe and in a browser: the page push with ?check=1.
import {registerHooks} from 'node:module';
import {pathToFileURL} from 'node:url';
import assert from 'node:assert/strict';
const root = new URL('../third_party/three/r174/', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: root + 'build/three.module.js', shortCircuit: true} : s.startsWith('three/addons/') ? {url: root + 'examples/jsm/' + s.slice(13), shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Character} = await import('../src/Engine.Js.Game/js/character.js'), CANNON = process.env.CANNON_ES ? await import(pathToFileURL(process.env.CANNON_ES).href) : null;
const DT = 1 / 60, box = (w, h, d, x = 0, y = 0, z = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d)); m.position.set(x, y, z); return m; }, near = (a, b, by, what) => assert.ok(Math.abs(a - b) <= by, `${what}: ${a}, wanted ${b} within ${by}`);
/** A level with a floor whose top is at 0, somebody of 1.7 m on it, and what each frame does. */
function place(things = [], {at = [0, 0, 0], options, floor = true, before} = {}) {
  const level = new THREE.Group(), man = new THREE.Group(), body = box(.5, 1.7, .4, 0, .85, 0); man.add(body); man.position.set(...at); if (floor) level.add(box(60, 1, 60, 0, -.5, 0)); if (things.length) level.add(...things); const hero = new Character(man, {level, ...options}); let time = 0;
  return {level, man, hero, get time() { return time; }, go(seconds, input, each) { for (let i = Math.round(seconds / DT); i > 0; i--) { time += DT; before?.(time); hero.update(DT, typeof input === 'function' ? input(time) : input); each?.(time); } return this; }};
}
/** The same with a world of cannon-es: boxes of a size, a mass and a place. */
function crates(list, {at = [0, 0, 0], options, things = [], friction = .4, move} = {}) {
  const world = new CANNON.World({gravity: new CANNON.Vec3(0, -9.82, 0)}); world.defaultContactMaterial.friction = friction; const ground = new CANNON.Body({mass: 0, shape: new CANNON.Plane()}); ground.quaternion.setFromEuler(-Math.PI / 2, 0, 0); ground.aabbNeedsUpdate = true; world.addBody(ground);
  const bodies = [], meshes = []; for (const [size, mass, x, y, z] of list) { const b = new CANNON.Body({mass, shape: new CANNON.Box(new CANNON.Vec3(size[0] / 2, size[1] / 2, size[2] / 2))}); b.position.set(x, y, z); world.addBody(b); bodies.push(b); meshes.push(box(...size, x, y, z)); }
  const p = place([...things, ...meshes], {at, options: {physics: world, ...options}, before(t) { move?.(t, world, bodies); world.step(DT); bodies.forEach((b, i) => { meshes[i].position.copy(b.position); meshes[i].quaternion.copy(b.quaternion); }); }}); return Object.assign(p, {world, bodies, meshes});
}
const tests = {
  'walks, runs, stops at a wall, goes up steps and not up a high one'() {
    let p = place(); p.go(1); assert.ok(p.hero.grounded); near(p.man.position.y, 0, .003, 'on the floor'); p.go(2, {x: 0, z: 1}); near(p.hero.values.speed, 3, .01, 'walk'); near(p.man.rotation.y, 0, .01, 'faces +z'); p.go(1, {x: 1, z: 0, run: true}); near(p.hero.values.speed, 6, .01, 'run'); near(p.man.rotation.y, Math.PI / 2, .02, 'faces +x');
    p = place([box(4, 3, .4, 0, 1.5, 2)]); p.go(2, {x: 0, z: 1}); near(p.man.position.z, 1.8 - p.hero.settings.radius, .01, 'at the wall'); assert.ok(p.hero.values.speed < .1, 'stands');
    p = place([box(4, .4, 2, 0, 0, 2), box(4, .8, 2, 0, 0, 4)]); p.go(.8, {x: 0, z: 1}); near(p.man.position.y, .2, .01, 'up'); p.go(.6, {x: 0, z: 1}); near(p.man.position.y, .4, .01, 'up twice'); p = place([box(4, 1, 2, 0, 0, 2)]); p.go(2, {x: 0, z: 1}); near(p.man.position.y, 0, .01, 'not up');
  },
  'a ground made of many triangles, scaled, turned, mirrored and instanced'() {
    const land = new THREE.PlaneGeometry(200, 200, 256, 256).rotateX(-Math.PI / 2), a = land.attributes.position, high = (x, z) => 1.5 * Math.sin(x * .12) * Math.cos(z * .1); for (let i = 0; i < a.count; i++) a.setY(i, high(a.getX(i), a.getZ(i))); const mesh = new THREE.Mesh(land); const p = place([mesh], {floor: false, at: [3, 3, 3]}); p.go(1); let worst = 0; p.go(8, t => ({x: Math.cos(t), z: Math.sin(t * .7), run: true}), () => { if (p.hero.grounded) worst = Math.max(worst, Math.abs(p.man.position.y - high(p.man.position.x, p.man.position.z))); }); assert.ok(p.hero.grounded && worst < .1, `left the land by ${worst}`);
    const odd = box(1, 1, 1, 0, -.5, 0); odd.scale.set(-20, 1, 20); odd.rotation.y = .4; let q = place([odd], {floor: false}); q.go(1); near(q.man.position.y, 0, .003, 'mirrored');
    const many = new THREE.InstancedMesh(new THREE.BoxGeometry(1, 1, 1), undefined, 400), m = new THREE.Matrix4(); for (let i = 0; i < 400; i++) many.setMatrixAt(i, m.makeTranslation(i % 20 - 10, -.5, Math.floor(i / 20) - 10)); q = place([many], {floor: false}); q.go(2, {x: 0, z: 1}); near(q.man.position.y, 0, .003, 'instances'); near(q.man.position.z, 5.9, .2, 'over the seams');
  },
  'a lift, a shuttle and a turntable carry without being told about'() {
    const lift = box(2, .2, 2, 0, .1, 0); let p = place([lift], {at: [0, .2, 0], before: t => lift.position.y = .1 + Math.max(0, t - .5)}); p.go(.5); let off = 0; p.go(3, undefined, () => off = Math.max(off, Math.abs(p.man.position.y - lift.position.y - .1))); assert.ok(off < .003, `off the lift by ${off}`); near(p.man.position.y, 3.2, .01, 'up'); assert.equal(p.hero.on, true); assert.equal(p.hero.values.speed, 0);
    lift.position.set(0, .1, 0); p = place([lift], {at: [0, .2, 0], before: t => lift.position.set(2 * Math.sin(t), .1, 0)}); p.go(3); near(p.man.position.x, lift.position.x, .01, 'on the shuttle');
    const table = box(4, .2, 4, 0, .1, 0); p = place([table], {at: [1, .2, 0], before: t => table.rotation.y = t}); p.go(2); near(p.man.position.x, Math.cos(2), .02, 'round'); near(p.man.position.z, -Math.sin(2), .02, 'round'); near(Math.atan2(Math.sin(p.hero.heading - 2), Math.cos(p.hero.heading - 2)), 0, .02, 'turned');
    const holder = new THREE.Group(), child = box(2, .2, 2, 0, .1, 0); holder.add(child); p = place([holder], {at: [0, .2, 0], before: t => holder.position.z = t}); p.go(2); near(p.man.position.z, 2, .02, 'a mesh whose parent moves');
  },
  'a jump keeps the speed of the floor; a door pushes; between two things: crushed'() {
    const raft = box(2, .2, 8, 0, .1, 0); let p = place([raft], {at: [0, .2, 0], before: t => raft.position.x = 2 * t}); p.go(1); const ahead = p.man.position.x - raft.position.x; p.hero.jump(); let up = 0; p.go(.9, undefined, () => up = Math.max(up, p.man.position.y)); near(up, 1.4, .06, 'height'); near(p.man.position.x - raft.position.x, ahead, .02, 'lands on it again'); assert.ok(p.hero.grounded);
    const door = box(.3, 3, 3, 3, 1.5, 0); p = place([door], {before: t => door.position.x = 3 - t}); p.go(4); assert.ok(p.man.position.x < door.position.x - .15 - p.hero.settings.radius + .02, 'pushed ahead of the door'); assert.ok(p.man.position.x > -2);
    const press = box(.3, 3, 3, 3, 1.5, 0); p = place([press, box(.3, 3, 3, -.6, 1.5, 0)], {before: t => press.position.x = Math.max(-.3, 3 - t)}); let crushed = 0; p.hero.addEventListener('crushed', () => crushed++); p.go(5); assert.ok(crushed > 0);
  },
  'what goes, comes, is hidden or left out'() {
    const wall = box(4, 3, .4, 0, 1.5, 2), p = place([wall]); p.go(1.5, {x: 0, z: 1}); const z = p.man.position.z; wall.visible = false; p.go(.5, {x: 0, z: 1}); assert.ok(p.man.position.z > z + 1, 'through what is hidden'); const next = box(4, 3, .4, 0, 1.5, p.man.position.z + 1.5); p.level.add(next); p.go(1.5, {x: 0, z: 1}); near(p.man.position.z, next.position.z - .2 - p.hero.settings.radius, .02, 'a new one'); const grass = new THREE.Group(); grass.add(box(4, 3, .4, 0, 1.5, p.man.position.z + .8)); grass.userData.sight = false; p.level.add(grass); next.userData.solid = false; p.go(.5, {x: 0, z: 1}); assert.ok(p.man.position.z > next.position.z + .5, 'not solid, nor what is in a group that nobody sees');
  },
  'the way of a clip is gone exactly, against a wall it is not'() {
    const p = place([box(4, 3, .4, 0, 1.5, 5)]); p.go(.2); const from = p.man.position.z; for (let i = 0; i < 60; i++) p.hero.update(DT, {motion: new THREE.Vector3(0, 0, .04)}); near(p.man.position.z - from, 2.4, .05, 'way'); for (let i = 0; i < 120; i++) p.hero.update(DT, {motion: new THREE.Vector3(0, 0, .04)}); near(p.man.position.z, 4.8 - p.hero.settings.radius, .02, 'wall');
  },
  'the same at 30, 60 and 144 pictures a second'() {
    const ends = [30, 60, 144].map(rate => { const p = place([box(4, .4, 2, 0, 0, 2)]); for (let i = 0; i < 2 * rate; i++) p.hero.update(1 / rate, {x: .2, z: 1}); return p.man.position.clone(); }); for (const e of ends) near(e.distanceTo(ends[1]), 0, .06, 'place');
  },
  'a thousand things in the level, fifty people: what it costs'() {
    const things = [], shape = new THREE.BoxGeometry(1, 1, 1); for (let i = 0; i < 1000; i++) { const m = new THREE.Mesh(shape); m.position.set(i % 40 * 3 - 60, .5, Math.floor(i / 40) * 3 - 36); things.push(m); } const level = new THREE.Group(); level.add(box(200, 1, 200, 0, -.5, 0), ...things); const all = []; for (let i = 0; i < 50; i++) { const g = new THREE.Group(); g.add(box(.5, 1.7, .4, 0, .85, 0)); g.position.set(i % 10 * 3 - 13.5, 0, Math.floor(i / 10) * 3 - 7.5); all.push(new Character(g, {level, others: all})); }
    for (let i = 0; i < 60; i++) for (const c of all) c.update(DT, {x: Math.sin(i / 20), z: 1}); const t = performance.now(); for (let i = 0; i < 120; i++) for (const c of all) c.update(DT, {x: Math.sin(i / 20), z: 1}); const many = (performance.now() - t) / 120, u = performance.now(); for (let i = 0; i < 120; i++) all[0].update(DT, {x: 1, z: 0}); console.log(`     1 person ${((performance.now() - u) / 120).toFixed(2)} ms, 50 people ${many.toFixed(2)} ms a frame`); assert.ok(many < 40);
  },
  'a figure with bones, never drawn, that starts up high: its feet are where it was put'() {
    for (const y of [-1.9, 0, 5]) { const g = new THREE.BoxGeometry(.5, 1.7, .4).translate(0, .85, 0), n = g.attributes.position.count, bone = new THREE.Bone(), skin = new THREE.SkinnedMesh(g); g.setAttribute('skinIndex', new THREE.BufferAttribute(new Uint16Array(n * 4), 4)); g.setAttribute('skinWeight', new THREE.BufferAttribute(new Float32Array(n * 4).map((_, i) => i % 4 ? 0 : 1), 4)); skin.add(bone); skin.bind(new THREE.Skeleton([bone]));
      const man = new THREE.Group(), floor = new THREE.Mesh(new THREE.BoxGeometry(9, 1, 9)); man.add(skin); man.position.set(1, y, 2); floor.position.y = y - .5; const hero = new Character(man, {level: floor}); for (let i = 0; i < 30; i++) hero.update(1 / 60); assert.ok(Math.abs(man.position.y - y) < .01 && Math.abs(hero.settings.height - 1.7) < .01, `${man.position.y} for ${y}, height ${hero.settings.height}`); }
  },
  'mistakes are named'() {
    const code = f => { try { f(); } catch (e) { return e.code; } return null; }, man = new THREE.Group(), level = box(9, 1, 9);
    assert.equal(code(() => new Character({}, {level})), 'CHARACTER_MODEL'); assert.equal(code(() => new Character(man)), 'CHARACTER_LEVEL'); assert.equal(code(() => new Character(man, {level: {}})), 'CHARACTER_LEVEL'); assert.equal(code(() => new Character(man, {level, speed: 3})), 'CHARACTER_SETTING'); assert.equal(code(() => new Character(man, {level, mass: 'a'})), 'CHARACTER_SETTING'); assert.equal(code(() => new Character(man, {level, physics: {}})), 'CHARACTER_SETTING');
    const c = new Character(man, {level}); assert.equal(code(() => c.update()), 'CHARACTER_INPUT'); assert.equal(code(() => c.update(DT, {x: NaN})), 'CHARACTER_INPUT');
  },
};
const pushing = {
  'pushes a box, slower than walking, and a light one faster than a heavy one'() {
    const speeds = [10, 40, 80].map(mass => { const p = crates([[[1, 1, 1], mass, 0, .5, 2]]); p.go(1); p.go(3, {x: 0, z: 1}); const z = p.bodies[0].position.z; p.go(1, {x: 0, z: 1}); const v = p.bodies[0].position.z - z; const gap = p.bodies[0].position.z - .5 - p.man.position.z - p.hero.settings.radius; assert.ok(gap > -.05 && gap < .15, `gap ${gap} at ${mass} kg`); return v; }); console.log('     m/s for 10, 40, 80 kg:', speeds.map(v => v.toFixed(2)).join(' ')); assert.ok(speeds[0] > speeds[1] && speeds[1] > speeds[2] && speeds[2] > .3 && speeds[0] <= 3.05);
    const p = crates([[[1, 1, 1], 2000, 0, .5, 2]]); p.go(3, {x: 0, z: 1}); near(p.bodies[0].position.z, 2, .01, 'too heavy'); near(p.man.position.z, 1.5 - p.hero.settings.radius, .03, 'stops at it');
  },
  'pulls a box after grab(), and lets go'() {
    const p = crates([[[1, 1, 1], 30, 0, .5, 1]]); p.go(1, {x: 0, z: .3}); p.go(.3); assert.equal(p.hero.grab(), p.bodies[0]); const z = p.bodies[0].position.z; p.go(2, {x: 0, z: -1}); assert.ok(p.bodies[0].position.z < z - 1.5, `pulled ${z - p.bodies[0].position.z}`); near(p.hero.heading, 0, .05, 'still faces it'); assert.equal(p.hero.values.holding, true); p.hero.letGo(); const y = p.bodies[0].position.z; p.go(1, {x: 0, z: -1}); near(p.bodies[0].position.z, y, .5, 'stays'); assert.equal(p.hero.values.holding, false);
    const q = crates([[[1, 1, 1], 30, 0, .5, 4]]); q.go(.2); assert.equal(q.hero.grab(), null);
  },
  'stands on boxes, rides one that is moved, and climbs a pile'() {
    const p = crates([[[1.5, .25, 1.5], 40, 0, .125, 1.5]]); p.go(.5); p.go(.55, {x: 0, z: 1}); p.go(.5); near(p.man.position.y, .25, .02, 'on it'); near(p.man.position.z, 1.5, .4, 'on it'); const b = p.bodies[0], d = p.man.position.z - b.position.z; let off = 0; p.go(1, undefined, () => { b.velocity.x = 1; off = Math.max(off, Math.abs(p.man.position.y - .25)); }); near(p.man.position.x, b.position.x, .1, 'carried'); near(p.man.position.z - b.position.z, d, .1, 'carried'); assert.ok(off < .03);
    const still = crates([[[1, 1, 1], 20, 0, .5, 0]], {at: [0, 1, 0]}); still.go(3); near(still.man.position.y, 1, .02, 'stands on a box'); near(still.bodies[0].position.x, 0, .02, 'which stays');
  },
  'small things are kicked aside and do not stop anybody; a thrown one hits'() {
    const p = crates([[[.2, .2, .2], 1, 0, .1, 1.5]]); p.go(1.5, {x: 0, z: 1}); assert.ok(p.man.position.z > 3.9, `slowed to ${p.man.position.z}`); assert.ok(p.bodies[0].position.length() > 2);
    const q = crates([[[.5, .5, .5], 20, 0, 1.2, 4]]); q.bodies[0].velocity.set(0, 1, -9); let hits = 0; q.hero.addEventListener('hit', e => { hits++; assert.equal(e.body, q.bodies[0]); assert.ok(e.speed > 4); }); q.go(1.5); assert.ok(hits >= 1 && hits < 4, `hits ${hits}`); assert.ok(q.man.position.z < -.05, 'pushed back');
  },
  'a box carried by a lift that is only a mesh is not promised; one between him and a wall holds'() {
    const p = crates([[[1, 1, 1], 20, 0, .5, 1.5]], {things: [box(4, 3, .4, 0, 1.5, 3.2)], move(t, w) { if (!w.wall) { w.wall = new CANNON.Body({mass: 0, shape: new CANNON.Box(new CANNON.Vec3(2, 1.5, .2))}); w.wall.position.set(0, 1.5, 3.2); w.addBody(w.wall); } }}); p.go(4, {x: 0, z: 1, run: true}); near(p.bodies[0].position.z, 2.5, .06, 'at the wall'); near(p.man.position.z, 2 - p.hero.settings.radius, .06, 'behind it');
  },
  'over an edge it falls, up a slope it goes, off the middle it turns'() {
    const p = crates([[[1, 1, 1], 20, 0, 1.5, 1]], {at: [0, 1, 0], things: [box(4, 1, 4, 0, .5, 0)], move(t, w) { if (!w.table) { w.table = new CANNON.Body({mass: 0, shape: new CANNON.Box(new CANNON.Vec3(2, .5, 2))}); w.table.position.set(0, .5, 0); w.addBody(w.table); } }}); let tilt = 0; p.go(2.5, () => ({x: 0, z: p.man.position.z < 1.6 ? 1 : 0}), () => tilt = Math.max(tilt, Math.abs(p.bodies[0].quaternion.x))); assert.ok(p.bodies[0].position.y < .9, `fell to ${p.bodies[0].position.y}`); assert.ok(tilt > .1, 'tipped'); near(p.man.position.y, 1, .02, 'he stays up');
    const a = .3, ramp = box(4, 1, 12, 0, 0, 0); ramp.rotation.x = -a; ramp.position.set(0, 6 * Math.sin(a) - .5 * Math.cos(a), 2 + 6 * Math.cos(a)); const q = crates([[[1, 1, 1], 20, 0, .5, 1]], {things: [ramp], move(t, w) { if (!w.ramp) { w.ramp = new CANNON.Body({mass: 0, shape: new CANNON.Box(new CANNON.Vec3(2, .5, 6))}); w.ramp.position.copy(ramp.position); w.ramp.quaternion.copy(ramp.quaternion); w.addBody(w.ramp); } }}); q.go(4, {x: 0, z: 1}); assert.ok(q.bodies[0].position.y > 1.5, `up to ${q.bodies[0].position.y}`); near(q.bodies[0].quaternion.x, ramp.quaternion.x, .06, 'flat on the slope');
    const o = crates([[[1, 1, 1], 20, .35, .5, 1.5]]); o.go(2, {x: 0, z: 1}); const e = Math.abs(2 * Math.asin(o.bodies[0].quaternion.y)); assert.ok(e > .1, `turned ${e}`);
  },
  'a lift with a kinematic body carries a box and him; two push together'() {
    const lift = box(4, .2, 4, 0, .1, 0), p = crates([[[1, 1, 1], 20, 1, .7, 0]], {at: [-1, .2, 0], things: [lift], move(t, w) { w.lift ??= (() => { const b = new CANNON.Body({type: CANNON.Body.KINEMATIC, mass: 0, shape: new CANNON.Box(new CANNON.Vec3(2, .1, 2))}); b.position.set(0, .1, 0); w.addBody(b); return b; })(); w.lift.velocity.y = t > .5 && t < 2.5 ? 1 : 0; lift.position.copy(w.lift.position); }}); p.go(3.5); near(p.man.position.y, lift.position.y + .1, .03, 'he'); near(p.bodies[0].position.y, lift.position.y + .6, .05, 'the box');
    const q = crates([[[2, 1, 1], 60, 0, .5, 1.5]], {at: [-.6, 0, 0]}), other = new THREE.Group(); other.add(box(.5, 1.7, .4, 0, .85, 0)); other.position.set(.6, 0, 0); const hero = new Character(other, {level: q.level, physics: q.world}); q.go(3, {x: 0, z: 1}, () => hero.update(DT, {x: 0, z: 1})); assert.ok(q.bodies[0].position.z > 4, `to ${q.bodies[0].position.z}`); near(q.bodies[0].quaternion.y, 0, .05, 'straight');
  },
  'runs, jumps and pushes among 60 boxes without sinking in or flying off'() {
    let seed = 7; const r = () => (seed = seed * 16807 % 2147483647) / 2147483647, list = []; for (let i = 0; i < 60; i++) list.push([[.5 + r(), .5 + r() * .7, .5 + r()], 5 + r() * 40, r() * 12 - 6, .6 + (i % 3) * 1.3, r() * 12 - 6]); const p = crates(list, {at: [0, .01, -9]}); let deep = 0, high = 0; const t0 = performance.now(); let own = 0; p.go(20, t => { if (Math.floor(t * 60) % 80 === 0) p.hero.jump(); return {x: Math.sin(t * .9), z: Math.cos(t * .5), run: t % 4 > 2}; }, () => { high = Math.max(high, p.man.position.y); deep = Math.min(deep, p.man.position.y); }); console.log(`     lowest ${deep.toFixed(3)}, highest ${high.toFixed(2)}, ${((performance.now() - t0) / 1200).toFixed(2)} ms a frame with cannon-es`); assert.ok(deep > -.05 && high < 6); for (const b of p.bodies) assert.ok(b.velocity.length() < 12 && b.position.y > -.2);
  },
};
let bad = 0; for (const [name, run] of Object.entries({...tests, ...(CANNON ? pushing : {})})) { const t = performance.now(); try { run(); console.log(`  ok ${name} (${(performance.now() - t).toFixed(0)} ms)`); } catch (e) { bad++; console.log(`  BAD ${name}\n     ${e.code ?? ''} ${e.message}\n     ${(e.stack ?? '').split('\n').filter(l => /at /.test(l)).slice(0, 3).join('\n     ')}`); } }
console.log(bad ? `JS_MOVER FAIL ${bad}` : `JS_MOVER PASS${CANNON ? '' : ' (without CANNON_ES: no pushing)'}`); process.exitCode = bad ? 1 : 0;
