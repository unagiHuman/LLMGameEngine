// node eng/verify-js-navigation.mjs   (Node 24; no GPU, no .NET; about 10 s)
// js/engine/navigation.js: ways against the shortest ones found another way, room around the walkers against the real walls, floors above
// each other, changes of the level, links, and crowds that pass each other without touching.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {NavMesh, NavMeshHelper, Crowd} = await import('../src/Engine.Js.Game/js/navigation.js'), {makeLevel} = await import('./binary-sdk/examples/js-character/src/level.js');
const V = (x, y, z) => new THREE.Vector3(x, y, z), floor = (w, d) => new THREE.Mesh(new THREE.PlaneGeometry(w, d).rotateX(-Math.PI / 2)), box = (x, z, w, d, h = 3, y = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d)); m.position.set(x, y + h / 2, z); return m; };
let seed = 7; const rnd = () => (seed = seed * 16807 % 2147483647) / 2147483647;
const flat = (a, b) => Math.hypot(a.x - b.x, a.z - b.z);

{ // slide: along a wall, not through it, not over the edge
  const nav = new NavMesh([floor(10, 10), box(0, 2, 10, .4)], {radius: .3}), p = V(-3, 0, 0); for (let i = 0; i < 100; i++) nav.slide(p, .05, .05); assert(Math.abs(p.x - 2) < 1e-6 && p.z > 1.3 && p.z < 1.55, `${p.toArray()}`); for (let i = 0; i < 100; i++) nav.slide(p, .1, 0); assert(p.x > 4.5 && p.x < 5); const far = V(50, 0, 0); assert.equal(nav.slide(far, 1, 0).x, 50);
  // along the very line where two rectangles of the floor meet: as far in the one as in the other
  const yard = new NavMesh([floor(20, 20), box(-3, 1, 7, .4), box(4, -5, 3, 3), box(5, 5, 2, 6)], {radius: .35}); let edges = 0; for (const t of yard.tiles.values()) for (const a of t.areas) for (const l of a.links) if (!(l.side & 1)) for (const dz of [-3, 3]) { const z = dz < 0 ? l.lo + .02 : l.hi - .02, go = b => { const at = {}; yard._walk(b, l.at, z, l.at, z + dz, true, at); return Math.abs(at.z - z); }; edges++; assert(Math.abs(go(a) - go(l.to)) < .01, `stuck on the edge at ${l.at}, ${z}`); } assert(edges > 200);
}
let longest = 0, sum = 0, paths = 0, least = Infinity;
for (let round = 0; round < 12; round++) { // Boxes turned any way on a floor. The shortest way: Dijkstra over the corners of the boxes grown by the radius.
  const turned = round % 2, r = .4, boxes = Array.from({length: 14}, () => { const b = box(rnd() * 26 - 13, rnd() * 26 - 13, 1 + 6 * rnd(), 1 + 2 * rnd()); b.rotation.y = turned ? rnd() * 3 : 0; b.updateMatrixWorld(); return b; }), nav = new NavMesh([floor(34, 34), ...boxes], {radius: r, cell: .1});
  const shape = boxes.map(b => ({w: b.geometry.parameters.width / 2, d: b.geometry.parameters.depth / 2, c: Math.cos(b.rotation.y), s: Math.sin(b.rotation.y), x: b.position.x, z: b.position.z}));
  const local = (o, p) => { const x = p.x - o.x, z = p.z - o.z; return [x * o.c - z * o.s, x * o.s + z * o.c]; }, away = (o, p) => { const [x, z] = local(o, p); return Math.hypot(Math.max(0, Math.abs(x) - o.w), Math.max(0, Math.abs(z) - o.d)); };
  const hits = (o, a, b, g) => { const [ax, az] = local(o, a), [bx, bz] = local(o, b); let lo = 0, hi = 1; for (const [p, q, m] of [[ax, bx, o.w + g], [az, bz, o.d + g]]) { if (Math.abs(q - p) < 1e-12) { if (Math.abs(p) >= m) return false; continue; } const s = (-m - p) / (q - p), t = (m - p) / (q - p); lo = Math.max(lo, Math.min(s, t)); hi = Math.min(hi, Math.max(s, t)); } return lo < hi - 1e-9; };
  const grown = r + .12, corners = shape.flatMap(o => [[1, 1], [1, -1], [-1, 1], [-1, -1]].map(([i, k]) => { const x = i * (o.w + grown + 1e-6), z = k * (o.d + grown + 1e-6); return V(o.x + x * o.c + z * o.s, 0, o.z - x * o.s + z * o.c); })).filter(p => Math.abs(p.x) < 16.5 && Math.abs(p.z) < 16.5 && shape.every(o => away(o, p) >= 0 && !hits(o, p, V(p.x + 1e-7, 0, p.z), grown)));
  const shortest = (a, b) => { const all = [a, b, ...corners], d = all.map(() => Infinity), done = new Set(); d[0] = 0; for (;;) { let k = -1; d.forEach((v, i) => { if (!done.has(i) && v < Infinity && (k < 0 || v < d[k])) k = i; }); if (k < 0) return Infinity; if (k === 1) return d[1]; done.add(k); all.forEach((q, i) => { if (!done.has(i) && d[k] + flat(all[k], q) < d[i] && shape.every(o => !hits(o, all[k], q, grown))) d[i] = d[k] + flat(all[k], q); }); } };
  for (let i = 0; i < 40; i++) {
    const a = nav.random(rnd), b = nav.random(rnd); if (shape.some(o => away(o, a) < grown + .01 || away(o, b) < grown + .01)) continue; const p = nav.findPath(a, b), want = shortest(a, b); if (want === Infinity) continue; assert(p.complete); assert(flat(p.points[0], a) < 1e-3 && flat(p.points.at(-1), b) < 1e-3);
    for (let k = 1; k < p.points.length; k++) for (let t = 0; t <= 1; t += .02) { const q = p.points[k - 1].clone().lerp(p.points[k], t); for (const o of shape) least = Math.min(least, away(o, q)); assert(Math.abs(q.x) < 17 - r + .06 && Math.abs(q.z) < 17 - r + .06); }
    longest = Math.max(longest, p.length / want); sum += p.length / want; paths++;
  }
}
assert(paths > 200); assert(least > .4 - .1, 'nearest to a wall ' + least); assert(sum / paths < 1.03 && longest < 1.35, `lengths ${sum / paths} ${longest}`);

{ // The level of the character example: slopes, steps, the passage.
  const nav = new NavMesh(makeLevel()), way = (...p) => nav.findPath(V(...p.slice(0, 3)), V(...p.slice(3)));
  for (const p of [[-10, 0, 4, -10.5, 2, -6.5], [0, 0, 4, 3, 2, -6], [10.75, 0, 4, 10.75, 0, -6], [-3, 0, 0, -3, .2, -3]]) { const w = way(...p); assert(w.complete, p.join()); assert(Math.abs(w.points.at(-1).y - p[4]) < .02); }
  for (const p of [[-10, 0, 4, -6.5, 2, -6.5], [-.5, 0, 0, -.5, .5, -3], [3, 2, -6, 7.5, 2, -6.5]]) assert(!way(...p).complete, p.join());
  assert.equal(way(0, 50, 0, 1, 0, 1), null); const gap = nav.link(V(3.5, 2, -6.5), V(6.5, 2, -6.5), {both: true, name: 'jump'}); const w = way(0, 0, 4, 7.5, 2, -6.5); assert(w.complete && w.links.length === 1 && w.links[0].link === gap); assert(way(7.5, 2, -6.5, 0, 0, 4).complete); nav.unlink(gap); assert(!way(0, 0, 4, 7.5, 2, -6.5).complete);
  const up = nav.link(V(7.5, 2, -5.4), V(7.5, 0, -4)); assert(way(7.5, 2, -6.5, 0, 0, 4).complete, 'down'); assert(!way(0, 0, 4, 7.5, 2, -6.5).complete, 'not up again'); nav.unlink(up);
  const crowd = new Crowd(nav), a = crowd.add(V(0, 0, 4), {speed: 4}).goTo(V(3, 2, -6)); let most = 0, last = a.position.y; for (let i = 0; i < 600 && a.state !== 'arrived'; i++) { crowd.update(1 / 60); most = Math.max(most, Math.abs(a.position.y - last)); last = a.position.y; } assert.equal(a.state, 'arrived'); assert(Math.abs(a.position.y - 2) < .02 && most < .12, 'no jerk on the stairs ' + most);
}
{ // Over and under a bridge; inside of closed boxes; what is left out; mirrored and instanced walls.
  const bridge = box(0, 0, 4, 20, .3, 2.2), ramp = new THREE.Mesh(new THREE.BoxGeometry(4, .3, 8)); ramp.position.set(0, 1.1, 13.3); ramp.rotation.x = .322; const nav = new NavMesh([floor(60, 60), bridge, ramp, box(20, 20, 8, 8, 5)]);
  const under = nav.findPath(V(-8, 0, 0), V(8, 0, 0)), over = nav.findPath(V(-8, 0, 0), V(0, 2.5, 0)); assert(under.complete && under.length < 16.01); assert(over.complete && over.length > 25 && Math.abs(over.points.at(-1).y - 2.5) < .02, 'over ' + over.length);
  assert.equal(nav.nearest(V(20, 0, 20), 1), null, 'nobody stands inside a box'); assert(Math.abs(nav.nearest(V(20, 5, 20)).y - 5) < 1e-3); for (let i = 0; i < 300; i++) { const p = nav.random(rnd, {near: V(-8, 0, 0), within: 12}); assert(flat(p, V(-8, 0, 0)) <= 12); }
  const row = new THREE.InstancedMesh(new THREE.BoxGeometry(2, 3, 1), new THREE.MeshBasicMaterial(), 10); for (let i = 0; i < 10; i++) row.setMatrixAt(i, new THREE.Matrix4().makeTranslation(-9 + 2 * i, 1.5, 0)); row.scale.x = -1; const n2 = new NavMesh([floor(30, 30), row]); assert(n2.findPath(V(0, 0, -3), V(0, 0, 3)).length > 20); row.userData.navigation = false; n2.refresh(row); assert(n2.findPath(V(0, 0, -3), V(0, 0, 3)).length < 6.01);
  const table = box(0, 0, 3, 3, .25); table.userData.navigation = 'block'; assert(new NavMesh([floor(10, 10), table]).findPath(V(-4, 0, 0), V(4, 0, 0)).length > 8.2); table.userData.navigation = undefined; assert(new NavMesh([floor(10, 10), table]).findPath(V(-4, 0, 0), V(4, 0, 0)).length < 8.01);
}
{ // A door that closes: only the floor around it is made again, and the same as if made at once; who is on the way turns around.
  const parts = [floor(40, 40), box(-11, 0, 18, 1), box(6, 0, 8, 1), box(17, 0, 6, 1)], door = box(0, 0, 4, 1), nav = new NavMesh(parts), crowd = new Crowd(nav), a = crowd.add(V(0, 0, 8)).goTo(V(0, 0, -8)), free = nav.findPath(a.position, a.goal).length; for (let i = 0; i < 60; i++) crowd.update(1 / 60);
  const before = nav.tiles.size, tiles = new Set(nav.tiles.values()); nav.add(door); assert([...nav.tiles.values()].filter(t => !tiles.has(t)).length < before / 4); const shut = nav.findPath(V(0, 0, 8), V(0, 0, -8)); assert(shut.complete && shut.length > free + 5);
  const whole = new NavMesh([...parts, door]); assert.equal(whole.stats.areas, nav.stats.areas); assert(Math.abs(whole.findPath(V(0, 0, 8), V(0, 0, -8)).length - shut.length) < 1e-9);
  let i = 0; for (; i < 1200 && a.state !== 'arrived'; i++) { crowd.update(1 / 60); assert(Math.abs(a.position.x) > 2 || Math.abs(a.position.z) > .5, 'not through the door'); } assert.equal(a.state, 'arrived'); assert(a.complete); door.position.x = 100; nav.refresh(door); assert(Math.abs(nav.findPath(V(0, 0, 8), V(0, 0, -8)).length - free) < 1e-9); nav.remove(door); assert(new NavMeshHelper(nav).geometry.attributes.position.count > 100);
}
// Crowds: everybody arrives, nobody walks through another or into a wall.
function run(name, crowd, seconds, walls = []) {
  let deep = 0, t = 0; const all = crowd.agents; for (; t < seconds && !all.every(a => a.state === 'arrived'); t += 1 / 60) { crowd.update(1 / 60); for (let i = 0; i < all.length; i++) { const a = all[i]; for (let k = 0; k < i; k++) { const b = all[k]; deep = Math.max(deep, a.radius + b.radius - flat(a.position, b.position)); } for (const w of walls) { const g = w.geometry.parameters; assert(Math.hypot(Math.max(0, Math.abs(a.position.x - w.position.x) - g.width / 2), Math.max(0, Math.abs(a.position.z - w.position.z) - g.depth / 2)) > .28, name + ': into a wall'); } } }
  assert(all.every(a => a.state === 'arrived'), `${name}: ${all.filter(a => a.state === 'arrived').length} of ${all.length} after ${seconds} s`); assert(deep < .1, `${name}: ${deep} m into another`); return `${name} ${t.toFixed(1)} s`;
}
const wide = [box(-11, 0, 18, 1), box(11, 0, 18, 1)], narrow = [box(-10.6, 0, 20, 1), box(10.6, 0, 20, 1)], done = [];
{ const c = new Crowd(new NavMesh(floor(40, 40))); c.add(V(-8, 0, 0)).goTo(V(8, 0, 0)); c.add(V(8, 0, 0)).goTo(V(-8, 0, 0)); done.push(run('two', c, 8)); }
{ const c = new Crowd(new NavMesh(floor(60, 60))); for (let i = 0; i < 40; i++) { const t = i / 20 * Math.PI; c.add(V(15 * Math.cos(t), 0, 15 * Math.sin(t))).goTo(V(-15 * Math.cos(t), 0, -15 * Math.sin(t))); } done.push(run('circle of 40', c, 30)); }
{ const c = new Crowd(new NavMesh([floor(40, 40), ...wide])); for (let i = 0; i < 60; i++) c.add(V(i % 10 - 4.5, 0, 6 + Math.floor(i / 10))).goTo(V(0, 0, -10)); done.push(run('60 to one place', c, 30, wide)); }
{ const c = new Crowd(new NavMesh([floor(40, 40), ...narrow])); for (let i = 0; i < 30; i++) c.add(V(i % 10 - 4.5, 0, 6 + Math.floor(i / 10))).goTo(V(i % 10 - 4.5, 0, -8 - Math.floor(i / 10))); done.push(run('30 through 1.2 m', c, 45, narrow)); }
{ const c = new Crowd(new NavMesh([floor(40, 40), ...wide])); for (let i = 0; i < 30; i++) { const s = i % 2 ? 1 : -1; c.add(V(i % 10 - 4.5, 0, s * (6 + Math.floor(i / 10)))).goTo(V(i % 10 - 4.5, 0, -s * (6 + Math.floor(i / 10)))); } done.push(run('both ways', c, 30, wide)); }
{ // After somebody who moves; the same again gives the same; a body others go around; steer; wrong use.
  const go = () => { const nav = new NavMesh([floor(40, 40), ...wide]), c = new Crowd(nav), t = c.add(V(0, 0, -10), {body: true}); for (let i = 0; i < 12; i++) c.add(V(i - 6, 0, 10)).follow(t, 1.5); for (let i = 0; i < 900; i++) { t.position.x = i < 500 ? 8 * Math.sin(i / 100) : t.position.x; c.update(1 / 60); } return {c, t}; }, {c, t} = go(), again = go();
  // The one they follow may come nearer to them than the distance they keep, but they get out of its way.
  assert(c.agents.every(a => a === t || a.state === 'arrived' && flat(a.position, t.position) < 4 && flat(a.position, t.position) > .6), c.agents.map(a => a.state + flat(a.position, t.position).toFixed(1)).join()); assert.deepEqual(c.agents.map(a => a.position.toArray()), again.c.agents.map(a => a.position.toArray()));
  const nav = new NavMesh(floor(30, 30)), d = new Crowd(nav), post = d.add(V(0, 0, 0), {body: true, radius: 1}), w = d.add(V(-6, 0, 0)).goTo(V(6, 0, 0)), s = d.add(V(0, 0, 8), {steer: true}).goTo(V(8, 0, 8)); let near = Infinity; for (let i = 0; i < 400; i++) { d.update(1 / 60); near = Math.min(near, flat(w.position, post.position)); s.position.x += s.wish.x * 3 / 60; s.position.z += s.wish.z * 3 / 60; } assert(w.state === 'arrived' && near > 1.3, 'around ' + near); assert(s.state === 'arrived' && flat(s.position, V(8, 0, 8)) < .3); assert.equal(flat(post.position, V(0, 0, 0)), 0);
  assert.throws(() => new NavMesh(floor(5, 5), {raduis: 1}), /JS_NAV_SETTING/); assert.throws(() => new NavMesh(floor(5, 5), {cell: 1}), /JS_NAV_CELL/); assert.throws(() => d.add(V(0, 0, 0), {sped: 1}), /JS_NAV_AGENT/); assert.throws(() => w.follow({}), /JS_NAV_TARGET/); assert.throws(() => new NavMesh([{}]), /JS_NAV_OBJECT/); assert.throws(() => new NavMesh(floor(1e5, 1e5)), /JS_NAV_SIZE/); const e = new NavMesh([]); assert.equal(e.findPath(V(0, 0, 0), V(1, 0, 0)), null); assert.equal(e.random(), null);
}
console.log(`JS_NAVIGATION PASS ${paths} ways: ${((sum / paths - 1) * 100).toFixed(1)}% longer than the shortest on average, ${((longest - 1) * 100).toFixed(0)}% at most; ${least.toFixed(2)} m from walls (radius 0.4); ${done.join(', ')}`);
