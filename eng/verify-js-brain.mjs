// node eng/verify-js-brain.mjs   (Node 24; no GPU, no .NET; some seconds)
// js/engine/brain.js: what hides against three.js' own Raycaster; seeing, hearing, and each change of what an enemy does.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Brains, Sight, SightHelper} = await import('../src/Engine.Js.Game/js/brain.js'), {NavMesh, Crowd} = await import('../src/Engine.Js.Game/js/navigation.js');
const V = (x, y, z) => new THREE.Vector3(x, y, z), DT = 1 / 60; let seed = 5; const rnd = () => (seed = seed * 16807 % 2147483647) / 2147483647;
const box = (x, z, w, d, h = 3, y = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), new THREE.MeshBasicMaterial({side: THREE.DoubleSide})); m.position.set(x, y + h / 2, z); return m; };
const flat = (a, b) => Math.hypot(a.x - b.x, a.z - b.z);

{ // the same as the Raycaster, for turned, scaled, mirrored, instanced, nested and partly see-through meshes
  const level = new THREE.Group(), mat = new THREE.MeshBasicMaterial({side: THREE.DoubleSide}), glass = new THREE.MeshBasicMaterial({transparent: true, opacity: .3}); level.position.set(3, 1, -2); level.rotation.y = .4;
  for (let i = 0; i < 25; i++) { const m = new THREE.Mesh(i % 3 ? new THREE.TorusKnotGeometry(1, .3, 60, 8) : new THREE.BoxGeometry(1, 2, 3), mat); m.position.set(rnd() * 30 - 15, rnd() * 6, rnd() * 30 - 15); m.rotation.set(rnd() * 6, rnd() * 6, rnd() * 6); m.scale.set(1 + rnd(), .5 + rnd(), i % 5 ? 1 : -1); level.add(m); }
  const many = new THREE.InstancedMesh(new THREE.IcosahedronGeometry(.7, 1), mat, 40), q = new THREE.Matrix4(); for (let i = 0; i < 40; i++) many.setMatrixAt(i, q.makeRotationX(rnd() * 6).setPosition(rnd() * 30 - 15, rnd() * 6, rnd() * 30 - 15)); level.add(many);
  const window = new THREE.Mesh(new THREE.PlaneGeometry(60, 60), glass); level.add(window); const pane = new THREE.Mesh(new THREE.BoxGeometry(8, 8, .2), [mat, mat, mat, mat, glass, glass]); pane.position.y = 3; level.add(pane);
  const sight = new Sight(level), ray = new THREE.Raycaster(), solid = []; level.updateMatrixWorld(true); level.traverse(o => { if (o.isMesh && o !== window) solid.push(o); }); let hits = 0;
  const check = () => { for (let i = 0; i < 3000; i++) { const a = V(rnd() * 40 - 20, rnd() * 8, rnd() * 40 - 20), b = V(rnd() * 40 - 20, rnd() * 8, rnd() * 40 - 20), d = b.clone().sub(a), l = d.length(); ray.set(a, d.clone().normalize()); ray.far = l; const h = ray.intersectObjects(solid, false).find(e => !(e.object === pane && e.face.materialIndex >= 4)); assert.equal(sight.blocked(a, b), !!h, `ray ${i}`); assert(Math.abs(sight.reach(a, d, l) - (h?.distance ?? l)) < 1e-4); if (h) hits++; } };
  check(); level.children[3].position.x += 4; many.setMatrixAt(2, q.makeTranslation(0, 1, 0)); level.updateMatrixWorld(true); many.boundingSphere = null; sight.refresh(level.children[3], many); check(); sight.remove(level.children[0]); solid.splice(solid.indexOf(level.children[0]), 1); check();
  assert(hits > 1500 && hits < 7500); window.userData.sight = true; sight.refresh(window); assert(sight.blocked(window.localToWorld(V(20, 20, 1)), window.localToWorld(V(20, 20, -1)))); level.userData.sight = false; sight.refresh(level.children[5]); assert.equal(sight.meshes.has(level.children[5]), false);
  console.log(`rays: ${hits} of 9000 hit, all as the Raycaster`);
}

const make = (things, settings = {}, at = V(0, 0, 0)) => { const ground = new THREE.Mesh(new THREE.PlaneGeometry(60, 60).rotateX(-Math.PI / 2)), level = [ground, ...things]; ground.userData.navigation = undefined; const crowd = new Crowd(new NavMesh(level, {cell: .15})), brains = new Brains(level, crowd), player = {position: V(0, 0, 100)}, hero = brains.watch(player), log = []; const guard = brains.add(crowd.add(at, {speed: 4}), settings); guard.onChange = s => log.push(s);
  let t = 0; const run = (s, each) => { for (const end = t + s; t < end - 1e-9; t += DT) { each?.(t); brains.update(DT); crowd.update(DT); } }; return {level, crowd, brains, player, hero, guard, log, run}; };

{ // in front, behind, too far, behind a wall, crouching behind a crate, in the dark
  const {brains, player, hero, guard} = make([box(5, 6, 4, .4), box(-4, 6, 3, 1, 1)]), see = (x, z) => { player.position.set(x, 0, z); return guard.look(hero); };
  assert.equal(see(0, 10), 1); assert.equal(see(0, -10), 0); assert.equal(see(0, -1), 1); assert.equal(see(0, 19), 0); assert.equal(see(5, 9), 0); assert(see(-5, 8.2) > 0 && see(-5, 8.2) < 1); hero.height = .9; assert.equal(see(-5, 8.2), 0); assert(see(0, 10) > 0); hero.height = 1.7; hero.visible = .25; assert.equal(see(0, 10), .25); hero.active = false; assert.equal(see(0, 10), 0);
  assert.throws(() => brains.add({}, {}), /JS_BRAIN_AGENT/); assert.throws(() => brains.add(guard.agent, {sigth: 1}), /JS_BRAIN_SETTING/); assert.throws(() => guard.go('nap'), /JS_BRAIN_STATE/); assert.throws(() => new Brains([], null), /JS_BRAIN_CROWD/); assert.throws(() => brains.watch({}), /JS_BRAIN_TARGET/);
}
{ // the time to be sure: the farther the longer; a short glimpse makes it look only
  const time = z => { const w = make([], {patrol: []}); w.player.position.set(0, 0, z); let at = null; w.run(4, t => { if (at === null && w.guard.sure) at = t; }); return at; }; const a = time(17), b = time(9), c = time(3); assert(a > 1 && a < 1.7 && b < a && c < b && c < .6, `${a} ${b} ${c}`);
  const w = make([]); w.player.position.set(0, 0, 14); w.run(.6); assert(w.guard.awareness > .35 && !w.guard.sure); w.player.position.set(0, 0, 100); w.run(20); assert.deepEqual(w.log, ['suspicious', 'patrol']); assert.equal(w.guard.awareness, 0); assert(flat(w.guard.position, V(0, 0, 0)) < .7, 'back at its post'); console.log(`sure after ${a.toFixed(2)} s at 17 m, ${b.toFixed(2)} s at 9 m, ${c.toFixed(2)} s at 3 m`);
}
{ // chase, blows, lost behind a wall, search, back to the patrol
  const wall = box(0, 14, 20, .5), w = make([wall], {patrol: [V(-6, 0, 0), V(6, 0, 0)]}, V(-6, 0, 0)); let blows = 0; w.guard.onAttack = t => { assert.equal(t, w.hero); blows++; }; w.run(12); const seen = new Set(); assert.deepEqual(w.log, []); w.run(20, () => seen.add(Math.round(w.guard.position.x))); assert(seen.has(-6) && seen.has(6));
  w.player.position.set(0, 0, 8); for (let i = 0; i < 30 && w.guard.state !== 'attack'; i++) w.run(.5); w.run(4); assert.equal(w.guard.state, 'attack'); assert(blows >= 3 && blows <= 5, `${blows} blows`); const n = blows; // 4 s, one each 1.1 s assert(whole(w.guard.position, w.player.position) <= 1.4);
  w.run(4, () => { const p = w.player.position; if (p.x < 12) p.x += 6 * DT; else if (p.z < 25) p.z += 6 * DT; }); assert.equal(w.guard.state, 'chase'); w.hero.visible = 0; w.run(1.2); w.player.position.set(-25, 0, 28); w.hero.visible = 1; // memory: it knew the place for 1 s
  w.run(30); assert(w.log.includes('search')); assert.equal(w.log.at(-1), 'patrol', w.log.join()); assert(blows <= n + 1); console.log(`chase: ${w.log.join(' ')}, ${blows} blows`);
}
function whole(a, b) { return a.distanceTo(b); }
{ // noises: only the place, half as far through a wall, not from its own side; steps
  const w = make([box(0, -6, 12, .5)]), g = w.guard; assert.equal(w.brains.noise(V(0, 0, -10), 12).length, 0); assert.equal(w.brains.noise(V(0, 0, -10), 9).length, 0); assert.equal(w.brains.noise(V(0, 0, -10), 21).length, 1); w.run(1.2); assert.equal(g.state, 'suspicious'); assert.equal(g.target, null); w.run(8.8); /* 16 m round the wall at 1.8 m/s */ assert(flat(g.position, V(0, 0, -10)) < 1, `${g.position.toArray()}`); w.run(20); assert.equal(g.state, 'patrol');
  w.player.position.set(0, 0, -4.5); g.angle = 60; g.agent.heading = 0; g.facing = 0; w.run(1); assert.equal(g.state, 'patrol'); w.hero.noise = 5; w.run(.5); assert.equal(g.state, 'suspicious'); w.run(3); assert(['chase', 'attack'].includes(g.state), g.state);
}
{ // a shout brings the others; the same team is left alone
  const w = make([box(0, 6, 30, .5)], {call: 25}); w.player.position.set(0, 0, 5); const far = w.brains.add(w.crowd.add(V(0, 0, 12)), {}), cat = w.brains.watch({position: V(1, 0, 3)}, {team: 'enemy'}); w.run(.5); assert.equal(far.state, 'chase'); assert.equal(far.target, w.hero); assert(!w.guard.known.has(cat)); w.brains.unwatch(w.hero); w.run(.3); assert.equal(w.guard.state, 'patrol'); w.brains.remove(far); assert.equal(w.brains.list.length, 1);
}
{ // one that flees hides from who is after it
  let hidden = 0; for (let i = 0; i < 6; i++) { const w = make([box(-8, 4, 5, 5), box(8, -4, 5, 5), box(0, -12, 8, 3), box(12, 12, 6, 6)], {flee: true}, V(i - 3, 0, 0)); w.player.position.set(0, 0, 6); w.run(8); assert(w.log[0] === 'flee' || w.log[1] === 'flee'); if (w.brains.sight.blocked(V(0, 1.6, 6), w.guard.position.clone().setY(1))) hidden++; assert(flat(w.guard.position, w.player.position) > 5); w.player.position.z = 100; w.run(25); assert.equal(w.guard.state, 'patrol'); } assert(hidden >= 5, `${hidden} of 6 hidden`); console.log(`flee: ${hidden} of 6 out of sight after 8 s`);
  const w = make([], {flee: b => b.health < 3}); w.guard.health = 9; w.player.position.set(0, 0, 6); w.run(1); assert(w.log.includes('chase')); w.guard.health = 1; w.run(.2); assert.equal(w.guard.state, 'flee');
}
{ // a door that shuts, a state of the game's own
  const door = box(0, 5, 60, .4), w = make([door], {states: {sleep: {enter(b) { b.stand(); }, update(b) { if (b.time > 2) return 'patrol'; }}}}); w.player.position.set(0, 0, 9); w.guard.go('sleep'); w.run(1.9); assert.equal(w.guard.state, 'sleep'); w.run(2); assert.equal(w.guard.state, 'patrol'); assert.equal(w.guard.awareness, 0); door.position.y = 20; w.brains.sight.refresh(door); w.crowd.nav.refresh(door); w.run(1); assert.equal(w.guard.state, 'chase'); const h = new SightHelper(w.guard); assert(h.material.color.r > .9); h.geometry.dispose();
}
{ // saved in the middle and played on: the same as without; and the same twice
  const town = () => { const w = make([box(-8, 4, 5, 5), box(8, -4, 5, 5), box(0, -12, 8, 3)], {patrol: [V(-12, 0, -8), V(12, 0, 8)]}); for (let i = 0; i < 7; i++) w.brains.add(w.crowd.add(V(3 * i - 9, 0, 14), {speed: 3}), {patrol: [V(-12, 0, 3 * i - 9), V(3 * i - 9, 0, 14)], call: i % 2 ? 9 : 0, flee: i === 3}); return w; }, move = w => t => w.player.position.set(12 * Math.sin(t * .4), 0, 12 * Math.cos(t * .27)), state = w => w.brains.list.map(b => [b.state, ...b.position.toArray().map(v => v.toFixed(9))].join()).join(' ');
  const a = town(), b = town(); a.run(20, move(a)); b.run(20, move(b)); assert.equal(state(a), state(b)); const text = JSON.stringify(a.brains), c = town(); c.run(.5); c.brains.fromJSON(text); assert.equal(JSON.stringify(c.brains), text); assert(new Set(a.brains.list.map(e => e.state)).size > 1); c.run(5); assert.throws(() => make([]).brains.fromJSON(text), /JS_BRAIN_SAVE/); assert.throws(() => c.brains.fromJSON({}), /JS_BRAIN_SAVE/);
}
{ // two hundred in a town of 400 houses
  const things = Array.from({length: 400}, (_, i) => box((i % 20) * 9 - 85, Math.floor(i / 20) * 9 - 85, 4, 4)), ground = new THREE.Mesh(new THREE.PlaneGeometry(190, 190).rotateX(-Math.PI / 2)), level = [ground, ...things]; for (const h of things) h.userData.navigation = 'block'; const crowd = new Crowd(new NavMesh(level, {cell: .3, radius: .4})), brains = new Brains(level, crowd); for (let i = 0; i < 200; i++) { const p = crowd.nav.random(rnd), q = crowd.nav.random(rnd); brains.add(crowd.add(p, {speed: 3.5}), {patrol: [p, q], call: 10}); }
  const heroes = Array.from({length: 4}, () => crowd.add(crowd.nav.random(rnd), {speed: 4})); for (const h of heroes) brains.watch(h, {noise: 5}); let sum = 0, worst = 0, rays = 0; const n = 900; for (let i = 0; i < n; i++) { for (const h of heroes) if (h.state !== 'moving' && h.state !== 'waiting') h.goTo(crowd.nav.random(rnd)); brains.update(DT); if (i > 60) { sum += brains.stats.ms; worst = Math.max(worst, brains.stats.ms); rays += brains.stats.rays; } crowd.update(DT); } console.log(`200 brains: ${(sum / (n - 61)).toFixed(3)} ms each update, worst ${worst.toFixed(2)}, ${(rays / (n - 61)).toFixed(0)} rays, ${brains.list.filter(b => b.state !== 'patrol').length} not on patrol`); assert(rays / (n - 61) > 20 && sum / (n - 61) < 3);
}
console.log('JS_BRAIN PASS');
