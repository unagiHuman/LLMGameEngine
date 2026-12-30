// node eng/verify-js-save.mjs   (Node 24; no GPU, no .NET; a few seconds)
// js/engine/save.js: a game is written, everything is changed or the game is started anew, and read again.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const url = p => new URL(p, import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: url('../third_party/three/r174/build/three.module.js'), shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Save} = await import('../src/Engine.Js.Game/js/save.js'), {NavMesh, Crowd} = await import('../src/Engine.Js.Game/js/navigation.js'), {Brains, Sight} = await import('../src/Engine.Js.Game/js/brain.js'), {World} = await import('../src/Engine.Js.Game/js/world.js');
const {Vector3, Mesh, Group, Object3D, Quaternion, Color} = THREE;

class Storage { // localStorage's shape, with its limit
  constructor(limit = 5 * 1024 * 1024) { this.map = new Map(); this.limit = limit; } get length() { return this.map.size; } key(i) { return [...this.map.keys()][i] ?? null; } getItem(k) { return this.map.get(k) ?? null; } removeItem(k) { this.map.delete(k); }
  setItem(k, v) { let n = k.length + v.length; for (const [a, b] of this.map) if (a !== k) n += a.length + b.length; if (n > this.limit) throw new DOMException('no room', 'QuotaExceededError'); this.map.set(k, v); }
}
const said = []; for (const k of ['warn', 'error']) console[k] = t => said.push(String(t)); const code = (f, c) => assert.throws(f, e => { assert.equal(e.code, c, e.stack); return true; });
const near = (a, b) => assert(a.distanceTo(b) < 1e-9, `${a.toArray()} is not ${b.toArray()}`), mesh = (x = 0) => { const m = new Mesh(); m.position.x = x; return m; };

const tests = {
  'aside is also a legal slot'() {
    const storage = new Storage(), save = new Save('g', {storage});
    assert(save.write('slot.aside')); const original = storage.getItem('g/save/slot.aside');
    storage.setItem('g/save/slot', 'bad'); assert(save.write('slot'));
    assert.equal(storage.getItem('g/save/slot.aside'), original);
    assert.deepEqual(save.list().map(x => x.slot).sort(), ['slot', 'slot.aside']);
  },
  'autosave during loading keeps both directions and new edits'() {
    const storage = new Storage(), begin = full => {
      const save = new Save('auto', {storage}), a = {hp: 1}, b = {};
      save.keep('a', a); if (full) save.keep('b', b); return {save, a, b};
    };
    const x = begin(true); x.a.target = x.b; x.b.target = x.a; assert(x.save.write());
    const y = begin(false); assert(y.save.read()); y.a.hp++; y.a.loop = {}; y.a.loop.self = y.a.loop;
    assert(y.save.write()); assert(y.save.write());
    const z = begin(true); assert(z.save.read(), z.save.problem); assert.equal(z.a.hp, 2);
    assert.equal(z.a.target, z.b); assert.equal(z.b.target, z.a); assert.equal(z.a.loop.self, z.a.loop);
  },
  'a started game gets what the last one had, in its own objects'() {
    const storage = new Storage(), begin = () => {
      const scene = new Group(), player = {mesh: mesh(), hp: 100, bag: new Map([['wood', 1]]), seen: new Set(['home']), velocity: new Vector3(), look: {colour: new Color(1, 0, 0), box: new THREE.Box3()}, at: new Date(0), grid: new Float32Array(3), target: null, onHit: () => 'hit'};
      scene.add(player.mesh); let score = 0; const door = mesh(5); door.userData = {open: false}; scene.add(door); const save = new Save('g', {storage});
      save.keep('player', player); save.keep('door', door); save.keep('score', () => score, v => { score = v; }); return {scene, player, door, save, score: v => v === undefined ? score : (score = v)};
    };
    const a = begin(); a.player.mesh.position.set(1, 2, 3); a.player.mesh.rotation.set(.1, .2, .3); a.player.mesh.visible = false; a.player.hp = 7; a.player.bag.set('meat', 2).delete('wood'); a.player.seen.add('forest'); a.player.velocity.set(0, -0, Infinity); a.player.look.colour.set(0x123456); a.player.look.box.expandByPoint(new Vector3(1, 2, 3));
    a.player.at.setTime(5e11); a.player.grid.set([1.5, 2, NaN]); a.player.target = a.door; a.player.nothing = undefined; a.door.userData.open = true; a.door.hits = 3; a.scene.remove(a.door); a.score(12n); assert(a.save.write('slot 1', {day: 3}));
    const b = begin(), {mesh: m, bag, seen, velocity, look, grid} = b.player, {colour} = look; assert.equal(b.save.read('nothing'), false); assert.equal(b.save.problem, null); assert(b.save.read('slot 1'), b.save.problem);
    assert.equal(b.player.mesh, m); near(m.position, new Vector3(1, 2, 3)); assert(m.quaternion.angleTo(a.player.mesh.quaternion) < 1e-7); assert(Math.abs(m.rotation.y - .2) < 1e-9); assert.equal(m.visible, false); assert.equal(b.player.hp, 7);
    assert.equal(b.player.bag, bag); assert.deepEqual([...bag], [['meat', 2]]); assert.equal(b.player.seen, seen); assert.deepEqual([...seen], ['home', 'forest']); assert.equal(b.player.velocity, velocity); assert(Object.is(velocity.y, -0)); assert.equal(velocity.z, Infinity);
    assert.equal(look.colour, colour); assert.equal(colour.getHex(), 0x123456); near(look.box.max, new Vector3(1, 2, 3)); assert.equal(b.player.at.getTime(), 5e11); assert.equal(b.player.grid, grid); assert.deepEqual([...grid], [1.5, 2, NaN]);
    assert.equal(b.player.target, b.door); assert('nothing' in b.player); assert.equal(b.player.onHit(), 'hit'); assert.deepEqual(b.door.userData, {open: true}); assert.equal(b.door.hits, 3); assert.equal(b.door.parent, null, 'taken out of the scene'); assert.equal(b.score(), 12n);
    b.save.reset(); assert.equal(b.door.parent, b.scene, 'a new game'); assert.deepEqual(b.door.userData, {open: false}); assert(!('hits' in b.door)); assert.deepEqual([...bag], [['wood', 1]]); assert.equal(b.score(), 0); near(m.position, new Vector3()); assert.equal(b.player.target, null); assert(!('nothing' in b.player)); assert(m.visible);
    assert.deepEqual(b.save.list().map(s => [s.slot, s.info, s.broken, s.version]), [['slot 1', {day: 3}, null, 1]]); assert(b.save.read('slot 1')); assert.equal(b.player.hp, 7); b.save.remove('slot 1'); assert.equal(b.save.has('slot 1'), false);
  },
  'things come and go'() {
    const storage = new Storage(), begin = () => {
      const scene = new Group(), enemies = [], game = {scene, enemies, made: 0, player: {mesh: mesh(), target: null, sword: null}}; const POINTS = [new Vector3(1, 0, 0), new Vector3(9, 0, 0)];
      const spawn = (kind, at = 0) => { game.made++; const e = {kind, mesh: mesh(), hp: 10, home: POINTS[at], friend: null, parts: [{mesh: mesh()}], say: () => kind}; scene.add(e.mesh); return e; }; const save = new Save('g', {storage});
      save.keep('player', game.player); save.keep('enemies', enemies, {make: d => { assert.equal(d.mesh, undefined); assert.equal(typeof d.hp, 'number'); assert(d.home.isVector3); return spawn(d.kind); }, drop: e => scene.remove(e.mesh)}); return Object.assign(game, {spawn, save, POINTS});
    };
    const a = begin(); for (let i = 0; i < 4; i++) a.enemies.push(a.spawn('w' + i, 1)); a.enemies.splice(1, 1); a.enemies[2].hp = 3; a.enemies[2].mesh.position.z = 8; a.enemies[2].parts[0].mesh.position.y = 4; a.enemies[0].friend = a.enemies[2]; a.enemies[2].friend = a.enemies[0]; a.player.target = a.enemies[2]; a.player.sword = a.enemies[0].mesh; assert(a.save.write());
    const b = begin(); b.enemies.push(b.spawn('old')); const list = b.enemies, old = list[0].mesh; assert(b.save.read(), said.at(-1)); assert.equal(b.enemies, list); assert.deepEqual(list.map(e => e.kind), ['w0', 'w2', 'w3']); assert.equal(b.scene.children.length, 3); assert.equal(old.parent, null);
    assert.equal(list[2].hp, 3); assert.equal(list[2].mesh.position.z, 8); assert.equal(list[2].parts[0].mesh.position.y, 4); assert.equal(list[2].mesh.parent, b.scene); assert.equal(list[0].friend, list[2]); assert.equal(list[2].friend, list[0]); assert.equal(b.player.target, list[2]); assert.equal(b.player.sword, list[0].mesh); assert.equal(list[1].say(), 'w2');
    near(list[0].home, new Vector3(9, 0, 0)); near(b.POINTS[0], new Vector3(1, 0, 0)); assert.equal(b.made, 4, 'each made once'); b.save.reset(); assert.equal(list.length, 0); assert.equal(b.scene.children.length, 0);
    // A Map and a Set, and a list that is another array by now.
    let shots = [1, 2, 3].map(x => ({x})); const things = new Map([['a', mesh(1)]]), all = new Set(), s = new Save('m', {storage}); s.keep('shots', () => shots, v => { shots = v; }); s.keep('things', things, {make: (d, k) => { const m = mesh(); m.name = k; return m; }, drop: () => {}}); s.keep('all', all, {make: () => mesh(), drop: () => {}});
    shots = shots.filter(o => o.x !== 2); shots.push({x: 9}); things.set('b', mesh(2)); all.add(things.get('b')).add(mesh(7)); assert(s.write()); shots = []; things.clear(); all.clear(); assert(s.read(), said.at(-1)); assert.deepEqual(shots, [{x: 1}, {x: 3}, {x: 9}]); assert.deepEqual([...things].map(([k, m]) => [k, m.name, m.position.x]), [['a', 'a', 1], ['b', 'b', 2]]); assert.equal([...all][0], things.get('b')); assert.equal([...all][1].position.x, 7);
  },
  'one thing that comes and goes'() {
    const storage = new Storage(), begin = () => { const g = {scene: new Group(), boss: null, me: {target: null}}, save = new Save('g', {storage}); g.spawn = kind => { const b = {kind, mesh: mesh(), hp: 9}; g.scene.add(b.mesh); return b; }; save.keep('me', g.me); save.keep('boss', () => g.boss, v => { g.boss = v; }, {make: d => g.spawn(d.kind), drop: b => g.scene.remove(b.mesh)}); return Object.assign(g, {save}); };
    const a = begin(); assert(a.save.write('none')); a.boss = a.spawn('bear'); a.boss.hp = 2; a.boss.mesh.position.x = 5; a.me.target = a.boss; assert(a.save.write()); const b = begin(); assert(b.save.read(), said.at(-1)); assert.equal(b.boss.hp, 2); assert.equal(b.boss.mesh.position.x, 5); assert.equal(b.me.target, b.boss); assert.equal(b.scene.children.length, 1); assert(b.save.read()); assert.equal(b.scene.children.length, 1); assert(b.save.read('none')); assert.equal(b.boss, null); assert.equal(b.me.target, null); assert.equal(b.scene.children.length, 0);
  },
  'constants of the game are not written over'() {
    const storage = new Storage(), begin = tables => { const ITEMS = {axe: {name: 'axe', harm: 3}, bow: {name: 'bow', harm: 5}}, me = {held: ITEMS.axe, spot: new Vector3()}, save = new Save('g', {storage, tables: tables ? {ITEMS} : {}}); save.keep('me', me); return {ITEMS, me, save}; };
    for (const tables of [false, true]) {
      const a = begin(tables); a.me.held = a.ITEMS.bow; assert(a.save.write()); const b = begin(tables); assert(b.save.read()); assert.equal(b.me.held.name, 'bow'); assert.equal(b.ITEMS.axe.name, 'axe'); assert.equal(b.me.held === b.ITEMS.bow, tables);
      b.save.reset(); assert.equal(b.me.held, b.ITEMS.axe); assert.deepEqual(b.ITEMS, begin().ITEMS);
    }
  },
  'classes'() {
    const storage = new Storage(); class Bag { constructor() { this.items = []; } add(x) { this.items.push(x); return this; } get size() { return this.items.length; } } class Hero extends Group { constructor() { super(); this.hp = 5; this.bag = new Bag(); this.mixer = new THREE.AnimationMixer(this); this.keys = {}; } }
    class Secret { #n = 1; up() { this.#n++; return this; } get n() { return this.#n; } } class Told extends Secret { toJSON() { return {n: this.n, at: new Vector3(1, 2, 3)}; } fromJSON(d) { assert(d.at.isVector3); while (this.n < d.n) this.up(); } }
    const begin = () => { const hero = new Hero(), told = new Told(), save = new Save('g', {storage, skip: ['keys']}); save.keep('hero', hero); save.keep('told', told); return {hero, told, save}; };
    const a = begin(); a.hero.hp = 2; a.hero.keys.w = true; a.hero.bag.add('nut').add({n: 1}); a.hero.position.y = 3; a.told.up().up(); assert(a.save.write()); const b = begin(), {bag, mixer} = b.hero; assert(b.save.read(), said.at(-1)); assert.equal(b.hero.hp, 2); assert.equal(b.hero.bag, bag); assert.equal(bag.size, 2); assert.equal(b.hero.mixer, mixer); assert.equal(b.hero.position.y, 3); assert.equal(b.told.n, 3); assert.deepEqual(b.hero.keys, {});
    code(() => b.save.keep('secret', new Secret()), 'SAVE_PRIVATE'); assert(!b.save.kept.has('secret'));
  },
  'bodies of cannon-es'() {
    const vec = (...v) => ({x: v[0], y: v[1], z: v[2], w: v[3], set(x, y, z, w) { Object.assign(this, {x, y, z, w}); }}), body = () => ({mass: 1, position: vec(0, 0, 0), quaternion: vec(0, 0, 0, 1), velocity: vec(0, 0, 0), angularVelocity: vec(0, 0, 0), previousPosition: vec(0, 0, 0), interpolatedPosition: vec(0, 0, 0), force: vec(1, 1, 1), woken: 0, wakeUp() { this.woken++; }}); class Body { constructor() { Object.assign(this, body()); } }
    const storage = new Storage(), begin = () => { const ball = {body: new Body(), mesh: mesh()}, save = new Save('g', {storage}); save.keep('ball', ball); return {ball, save}; }, a = begin(); a.ball.body.position.set(1, 2, 3); a.ball.body.quaternion.set(0, 1, 0, 0); a.ball.body.velocity.set(4, 5, 6); a.save.write();
    const b = begin(), p = b.ball.body; assert(b.save.read()); assert.deepEqual([p.position.y, p.quaternion.y, p.velocity.z, p.previousPosition.x, p.interpolatedPosition.z, p.force.x, p.woken], [2, 1, 6, 1, 3, 0, 1]);
  },
  'an older game'() {
    const storage = new Storage(), old = new Save('g', {storage}), was = {money: 5, bag: {a: 1, b: 2}}; old.keep('me', was); delete was.bag.a; old.keep('gone', {x: 1}); old.write();
    const start = (settings, me = {coins: 0, bag: {a: 1, b: 2}, energy: 80, spot: new Vector3(1, 1, 1)}) => { const save = new Save('g', {storage, ...settings}); save.keep('me', me); return [save, me]; }; const text = storage.getItem('g/save/auto');
    const [s, me] = start({version: 3, upgrade: {1: d => { d.me.coins = d.me.money; delete d.me.money; }, 2: d => ({...d, me: {...d.me, coins: d.me.coins * 10}})}}); me.energy = 3; me.spot.set(9, 9, 9); assert(s.read(), said.at(-1)); assert.equal(me.coins, 50); assert.equal(me.energy, 80, 'newer than the save: as at the start'); near(me.spot, new Vector3(1, 1, 1)); assert.deepEqual(me.bag, {b: 2}, 'taken away before it was saved');
    const [n, mine] = start({version: 2}); mine.coins = 4; assert.equal(n.read(), false); assert.equal(n.problem, 'SAVE_UPGRADE'); assert.equal(mine.coins, 4); assert.equal(storage.getItem('g/save/auto'), text); assert(n.write()); assert.equal(storage.getItem('g/save/auto/aside'), text, 'never lost'); assert.equal(n.list().length, 1);
    const [first] = start({}); assert.equal(first.read(), false); assert.equal(first.problem, 'SAVE_NEWER'); assert.equal(first.list()[0].broken, 'SAVE_NEWER');
    for (const bad of ['', 'x', text.slice(0, -5), text.replace('"b"', '"b')]) { storage.setItem('g/save/auto', bad); assert.equal(first.read(), false); assert.equal(first.problem, 'SAVE_DAMAGED'); assert.equal(first.list()[0].slot, 'auto'); }
  },
  'kept after the read'() {
    const storage = new Storage(), begin = () => ({save: new Save('g', {storage}), me: {target: null}, boss: {hp: 9, mesh: mesh()}}), a = begin(); a.save.keep('me', a.me); a.save.keep('boss', a.boss); a.me.target = a.boss; a.boss.hp = 1; a.boss.mesh.position.x = 3; a.save.write();
    const b = begin(); b.save.keep('me', b.me); assert(b.save.read()); assert.equal(b.me.target, null); assert.equal(b.save.keep('boss', b.boss), true); assert.equal(b.boss.hp, 1); assert.equal(b.boss.mesh.position.x, 3); assert.equal(b.me.target, b.boss);
    const c = begin(); c.save.keep('me', c.me); c.save.read(); c.save.write(); const d = begin(); d.save.keep('boss', d.boss); d.save.read(); assert.equal(d.boss.hp, 1, 'written again without having been asked for');
  },
  'a read that fails changes nothing'() {
    const storage = new Storage(), begin = (fails, extra = 0) => { const scene = new Group(), list = [], me = {hp: 1}, save = new Save('g', {storage}), add = () => { const m = mesh(); scene.add(m); return m; }; save.keep('me', me); let n = 0; save.keep('list', list, {make: () => { if (fails.on && ++n === 3) throw Error('no such model'); return add(); }, drop: m => scene.remove(m)}); return {scene, list, me, save, add}; };
    const fails = {on: false}, a = begin(fails); a.me.hp = 50; for (let i = 0; i < 4; i++) a.list.push(a.add()); a.save.write(); const b = begin(fails); b.list.push(b.add()); b.list[0].position.x = 6; fails.on = true; assert.equal(b.save.read(), false); assert.equal(b.save.problem, 'SAVE_READ'); assert(/no such model/.test(said.at(-1)));
    assert.equal(b.me.hp, 1); assert.equal(b.scene.children.length, 1); assert.equal(b.list.length, 1); assert.equal(b.list[0].position.x, 6); assert.equal(b.list[0].parent, b.scene);
    // No room: false, and the old one stays.
    const small = new Storage(400), me = {t: 'a'}, s = new Save('g', {storage: small}); s.keep('me', me); assert(s.write()); const t = small.getItem('g/save/auto'); me.t = 'x'.repeat(500); assert.equal(s.write(), false); assert.equal(s.problem, 'SAVE_FULL'); assert.equal(small.getItem('g/save/auto'), t);
    const none = new Save('g', {storage: {getItem() { throw Error('closed'); }, setItem() { throw Error('closed'); }, get length() { throw Error('closed'); }}}); assert.equal(none.write(), false); assert.equal(none.problem, 'SAVE_CLOSED'); assert.equal(none.read(), false); assert.deepEqual(none.list(), []);
  },
  'mistakes say what to do'() {
    const s = new Save('g', {storage: new Storage()}), list = [mesh()], me = {target: null, notes: []}; code(() => s.keep('n', 3), 'SAVE_KEEP'); code(() => s.keep('n', () => 3), 'SAVE_KEEP'); code(() => s.keep('n', new THREE.MeshBasicMaterial()), 'SAVE_KEEP'); code(() => s.keep('n', [], {make: () => {}}), 'SAVE_KEEP'); code(() => s.keep('n', [], {mak: 1}), 'SAVE_KEEP'); code(() => new Save(''), 'SAVE_NAME');
    s.keep('list', list); s.keep('me', me); code(() => s.keep('me', {}), 'SAVE_KEEP'); said.length = 0; list.push(mesh()); me.target = {mesh: mesh(), hp: 0}; me.notes.push({end: () => {}}, {n: 1}); assert(s.write()); assert(s.write()); assert.deepEqual(said.map(t => t.split(':')[0]), ['SAVE_NEW', 'SAVE_NEW', 'SAVE_FUNCTION'], 'each once'); assert(/list\[1\] is a Mesh .*make/.test(said[0]), said[0]); assert(s.read()); assert.deepEqual([list.length, list[1], me.target, me.notes], [2, null, null, [null, {n: 1}]]); list.length = 1; me.notes.length = 0;
    const ring = {a: {}}; ring.a.back = ring; ring.self = ring; const r = new Save('r', {storage: new Storage()}); r.keep('ring', ring); assert(r.write()); ring.self = null; assert(r.read()); assert.equal(ring.self, ring); assert.equal(ring.a.back, ring); const odd = {$: 'x', $id: 4, 'a/b': [1, , 3], '': 2}; r.keep('odd', odd); r.write(); odd.$ = 1; delete odd['']; r.read(); assert.deepEqual(odd, {$: 'x', $id: 4, 'a/b': [1, undefined, 3], '': 2});
  },
  'the engine: people on a NavMesh, brains, squares'() {
    const storage = new Storage(), begin = () => {
      const scene = new Group(), floor = new Mesh(new THREE.PlaneGeometry(40, 40).rotateX(-Math.PI / 2)); scene.add(floor); const nav = new NavMesh(scene), crowd = new Crowd(nav), brains = new Brains(scene, crowd), me = {position: new Vector3(3, 0, 3)}, watched = brains.watch(me), guard = {agent: crowd.add(new Vector3(-5, 0, -5)), mesh: mesh()}, walker = {agent: crowd.add(new Vector3(8, 0, 0))}; guard.brain = brains.add(guard.agent, {patrol: [new Vector3(-5, 0, -5), new Vector3(5, 0, -5)]});
      const save = new Save('g', {storage}); save.keep('me', me); save.keep('brains', brains); save.keep('guard', guard); save.keep('walker', walker); return {crowd, brains, me, guard, walker, save, run(n) { for (let i = 0; i < n; i++) { brains.update(1 / 60); crowd.update(1 / 60); } }};
    };
    const a = begin(); a.walker.agent.follow(a.me, 1); a.run(120); assert(a.save.write(), said.at(-1)); const b = begin(); b.run(7); assert(b.save.read(), said.at(-1)); near(b.guard.agent.position, a.guard.agent.position); assert.equal(b.guard.brain.state, a.guard.brain.state); near(b.walker.agent.position, a.walker.agent.position); for (let i = 0; i < 300; i++) { a.run(1); b.run(1); } assert.equal(b.guard.brain.state, a.guard.brain.state); assert(b.guard.agent.position.distanceTo(a.guard.agent.position) < .5, 'the guard goes on'); assert.equal(b.walker.agent.target, b.me); b.run(600); assert(b.walker.agent.position.distanceTo(b.me.position) < 1.3);
  },
  async 'the squares of a world'() {
    const storage = new Storage(), begin = () => { const w = new World(new THREE.Scene(), {size: 20, distance: 15, renderer: {}}), built = []; w.build = async (x, z, saved) => { built.push(x + ',' + z); const g = new Group(); g.userData.nuts = saved?.nuts ?? 3; return g; }; w.save = g => ({nuts: g.userData.nuts}); const save = new Save('g', {storage}); save.keep('world', w); return {w, save, built}; }, at = new Vector3();
    const a = begin(); await a.w.load(at); a.w.at(at).group.userData.nuts = 1; a.save.write(); const b = begin(); b.save.read(); await b.w.load(at); assert.equal(b.w.at(at).group.userData.nuts, 1); b.w.at(at).group.userData.nuts = 0; b.built.length = 0; assert(b.save.read()); await b.w.load(at); assert.equal(b.w.at(at).group.userData.nuts, 1); assert.deepEqual(b.built, ['0,0'], 'only what differs is made again');
  },
  'games put together at random'() {
    let seed = 1; const r = n => { seed = (Math.imul(seed, 1103515245) + 12345) >>> 0; return (seed >>> 8) % n; }, storage = new Storage(1e9); class Own { constructor() { this.a = 1; this.v = new Vector3(); } }
    // The same thing from both sides: each object gets the number of its first visit, so what is one object must be one object again.
    const shape = (v, seen = new Map()) => { if (typeof v === 'function') return 'f'; if (v === null || typeof v !== 'object') return Object.is(v, -0) ? '-0' : String(v) + typeof v; if (seen.has(v)) return '#' + seen.get(v); seen.set(v, seen.size); const s = x => shape(x, seen);
      if (v.isVector3) return `v${v.toArray().map(s)}`; if (v.isObject3D) return `o${v.position.toArray().map(s)} ${v.visible} ${!!v.parent} ${s(v.userData)}`; if (v instanceof Map) return `m(${[...v].map(([k, x]) => s(k) + ':' + s(x))})`; if (v instanceof Set) return `s(${[...v].map(s)})`; if (Array.isArray(v)) return `[${[...v].map(s)}]`; return `${v.constructor.name}{${Object.keys(v).sort().map(k => k + ':' + s(v[k]))}}`; };
    const begin = () => { const scene = new Group(), solid = [], m = () => { const x = mesh(); scene.add(x); solid.push(x); return x; }, own = () => { const x = new Own(); solid.push(x); return x; };
      const a = {n: 1, list: [1, [2, {x: 3}], new Vector3()], mesh: m(), own: own(), map: new Map([['k', {q: 1}], [4, new Vector3(1)]]), none: null}, b = {a, twice: a.list, set: new Set([1, 'x']), deep: {deep: {deep: [m(), m()]}}}, live = []; b.deep.back = b; let c = {of: a.map};
      const save = new Save('g', {storage}), spawn = () => { const e = {mesh: mesh(), own: new Own(), bag: [], f: () => {}}; scene.add(e.mesh); return e; }; save.keep('a', a); save.keep('live', live, {make: spawn, drop: e => { if (e.mesh?.isObject3D) scene.remove(e.mesh); }}); save.keep('b', b); save.keep('c', () => c, v => { c = v; }); return {scene, solid, a, b, live, save, spawn, all: () => ({a, b, live, c}), c: v => { c = v; }}; };
    const change = g => {
      const loose = () => { const all = new Set(), look = v => { if (v && typeof v === 'object' && !all.has(v) && !v.isVector3 && !v.isObject3D) { all.add(v); for (const x of v instanceof Map || v instanceof Set ? [...v].flat() : Object.values(v)) look(x); } }; look([g.a, g.b, g.all().c]); all.delete([...all][0]); return [...all]; };
      const value = d => { switch (r(d > 2 ? 6 : 12)) { case 0: return r(100); case 1: return 't' + r(9); case 2: return null; case 3: return [undefined, NaN, -0, true, 7n][r(5)]; case 4: return new Vector3(r(9), r(9), r(9)); case 5: { const l = loose(); return l[r(l.length)]; } case 6: return g.solid[r(g.solid.length)]; case 7: return g.live.length ? g.live[r(g.live.length)] : 0; case 8: return Array.from({length: r(4)}, () => value(d + 1)); case 9: return new Map(Array.from({length: r(3)}, () => [r(3) ? 'k' + r(5) : value(d + 1), value(d + 1)])); case 10: return new Set(Array.from({length: r(3)}, () => value(d + 1))); default: return {['f' + r(4)]: value(d + 1), $x: value(d + 1)}; } };
      for (let i = r(12); i--;) {
        const l = loose(), o = l[r(l.length)], v = value(0); if (o instanceof Map) r(3) ? o.set('k' + r(5), v) : o.delete('k'); else if (o instanceof Set) r(3) ? o.add(v) : o.clear(); else if (Array.isArray(o)) [() => o.push(v), () => o.splice(r(o.length + 1), 1), () => { o[r(o.length + 1)] = v; }, () => o.reverse()][r(4)](); else if (o === g.a || o === g.b || !(o instanceof Own)) { const k = Object.keys(o); r(4) ? o[r(2) ? 'n' + r(4) : k[r(k.length)] ?? 'z'] = v : o.f || delete o[k[r(k.length)]]; } else o.a = v;
        const m = g.solid.filter(s => s.isObject3D); m[r(m.length)].position.set(r(9), r(9), r(9)); if (!r(3)) m[r(m.length)].userData['u' + r(3)] = value(1); if (!r(4)) m[r(m.length)].removeFromParent(); if (!r(3)) g.live.splice(r(g.live.length + 1), r(2), g.spawn()); if (g.live.length && !r(2)) { const e = g.live[r(g.live.length)]; if (e.own instanceof Own) e.own.a = value(1); if (e.mesh?.isObject3D) e.mesh.position.y = r(9); e['e' + r(3)] = value(1); if (Array.isArray(e.bag)) e.bag.push(value(1)); } if (!r(6)) g.c(value(0));
      }
    };
    let named = 0, start = shape(begin().all()); const ROUNDS = 3000; for (let i = 0; i < ROUNDS; i++) {
      const from = seed, a = begin(); change(a); said.length = 0; try { assert(a.save.write()); } catch (e) { e.message += ' seed ' + from; throw e; } let want = shape(a.all()), other = begin(); if (i % 2) change(other);
      assert(other.save.read(), `seed ${from}: ${said.at(-1)}`); assert(said.every(t => /^SAVE_(NEW|FUNCTION|MADE): /.test(t)), said.at(-1));
      if (said.length) { named++; said.length = 0; want = shape(other.all()); assert(other.save.write()); assert.deepEqual(said, [], 'seed ' + from); other = begin(); assert(other.save.read()); assert.deepEqual(said, [], 'seed ' + from); } // something was null and named: from then on it stays the same
      assert.equal(shape(other.all()), want, 'seed ' + from); if (i % 5 === 0) { other.save.reset(); assert.equal(shape(other.all()), start, 'reset, seed ' + from); }
    } assert(named < ROUNDS / 2); return `${ROUNDS - named} of ${ROUNDS} came back the same, ${named} but for things that cannot be made again`;
  },
  'large'() {
    const storage = new Storage(), list = [], s = new Save('g', {storage}); s.keep('list', list, {make: () => ({mesh: mesh(), v: new Vector3()}), drop: () => {}}); for (let i = 0; i < 5000; i++) list.push({mesh: mesh(i), hp: i, v: new Vector3(i, 1.23456789, 0), name: 'n' + i}); let t = performance.now(); assert(s.write()); const w = performance.now() - t; t = performance.now(); assert(s.read(), said.at(-1)); const r = performance.now() - t; assert.equal(list[4999].mesh.position.x, 4999); return `5000 things: written in ${w.toFixed(0)} ms, read in ${r.toFixed(0)} ms, ${(storage.getItem('g/save/auto').length / 1000).toFixed(0)} thousand letters`;
  },
};
let bad = 0; for (const [name, f] of Object.entries(tests)) try { const more = await f(); console.log('ok   ' + name + (more ? ': ' + more : '')); } catch (e) { bad++; console.log('FAIL ' + name + '\n' + e.stack); }
console.log(bad ? `JS_SAVE FAIL ${bad}` : 'JS_SAVE PASS'); process.exit(bad ? 1 : 0);
