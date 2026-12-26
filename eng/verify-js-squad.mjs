// node eng/verify-js-squad.mjs [name part]   (Node 24; no GPU, no .NET; some seconds)
// The squads of js/engine/brain.js: who surrounds, who attacks and for how long, on open ground, at walls, in a corridor; the march; saving.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Brains} = await import('../src/Engine.Js.Game/js/brain.js'), {NavMesh, Crowd} = await import('../src/Engine.Js.Game/js/navigation.js');
const V = (x, y, z) => new THREE.Vector3(x, y, z), DT = 1 / 60, only = process.argv[2] ?? '', flat = (a, b) => Math.hypot(a.x - b.x, a.z - b.z), TURN = 2 * Math.PI;
const box = (x, z, w, d, h = 3) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d)); m.position.set(x, h / 2, z); return m; };
/** n of them in rows from (0, -8) on, looking along +z at a player. squad: settings, or null for none. */
function make(n, {walls = [], squad = {}, brain = {}, player = V(0, 0, 4), start = i => V((i % 4 - 1.5) * 1.2, 0, -8 - 1.2 * Math.floor(i / 4))} = {}) {
  const ground = new THREE.Mesh(new THREE.PlaneGeometry(80, 80).rotateX(-Math.PI / 2)), nav = new NavMesh([ground, ...walls], {cell: .15}), crowd = new Crowd(nav), brains = new Brains(walls, crowd), body = {position: player}, hero = brains.watch(body), me = crowd.add(player, {body: true});
  const list = Array.from({length: n}, (_, i) => brains.add(crowd.add(start(i), {speed: 4}), {notice: .5, ...brain})), pack = squad && brains.squad(list, squad), blows = list.map(() => 0), times = []; list.forEach((b, i) => { b.onAttack = () => { blows[i]++; times.push(t); }; });
  let t = 0; const run = (s, each) => { for (const end = t + s; t < end - 1e-9; t += DT) { each?.(t); me.position.copy(body.position); brains.update(DT); crowd.update(DT); } }; return {nav, crowd, brains, body, hero, list, pack, blows, times, run};
}
/** Where they stand around the player: how many are close, the widest open side (degrees), how far the others are. */
const around = w => { const p = w.body.position, a = w.list.map(b => Math.atan2(b.position.x - p.x, b.position.z - p.z)).sort((x, y) => x - y), gap = Math.max(...a.map((x, i) => (i ? x - a[i - 1] : x - a.at(-1) + TURN))) * 180 / Math.PI, d = w.list.map(b => flat(b.position, p)).sort((x, y) => x - y); return {close: d.filter(x => x < 2.2).length, gap: Math.round(gap), far: +d.at(-1).toFixed(1), states: w.list.map(b => b.state).join(' ')}; };
const text = o => JSON.stringify(o);
const tests = {
  'open ground'() {
    const w = make(6), alone = make(6, {squad: null}); let most = 0, crowded = 0; const seen = [];
    w.run(6); alone.run(6); const first = around(w); for (let i = 0; i < 40; i++) { w.run(.5); alone.run(.5); const a = around(w); most = Math.max(most, w.pack.attacking.length); crowded = Math.max(crowded, a.close); seen.push(a.gap); }
    const gap = seen.sort((a, b) => a - b)[20]; assert(most <= 2); assert(crowded <= 3, `${crowded} close`); assert(gap < 110, `open side ${gap}`); assert(w.blows.every(n => n >= 2), w.blows.join()); assert(around(alone).close >= 4);
    for (const b of w.list) if (b.state === 'surround' && b.there) { const to = Math.atan2(w.body.position.x - b.position.x, w.body.position.z - b.position.z), d = b.heading - to; assert(Math.abs(d - TURN * Math.round(d / TURN)) < .35, 'faces it'); }
    return `after 6 s ${text(first)}; blows ${w.blows}; open side ${gap} degrees, without a squad ${around(alone).gap}, close ${crowded}, without ${around(alone).close}`;
  },
  'at a wall and in a corner'() {
    const wall = make(6, {walls: [box(0, 5.2, 30, 1)], player: V(0, 0, 4)}); wall.run(12); const a = around(wall); assert(a.far < 5.5, text(a)); assert(wall.blows.every(n => n > 0) || (wall.run(8), wall.blows.every(n => n > 0)), wall.blows.join());
    const corner = make(6, {walls: [box(0, 5.2, 30, 1), box(1.2, 0, 1, 11)], player: V(0, 0, 4), start: i => V(-6 - i, 0, -6)}); corner.run(20); const c = around(corner); assert(c.far < 8, text(c)); assert(corner.blows.reduce((x, y) => x + y) > 10, corner.blows.join()); return `${text(a)} ${wall.blows}; corner ${text(c)} ${corner.blows}`;
  },
  'in a corridor'() {
    const w = make(6, {walls: [box(-1.7, 0, 1, 40), box(1.7, 0, 1, 40)], start: i => V((i % 2 - .5) * .9, 0, -8 - Math.floor(i / 2))}); w.run(25); const a = around(w); assert(w.blows.reduce((x, y) => x + y) > 12, w.blows.join()); assert(a.far < 9, text(a)); return `${text(a)} ${w.blows}`;
  },
  'one who runs'() {
    const w = make(6, {player: V(0, 0, 6)}), p = w.body.position; let a = 0, close = 0, n = 0; w.run(25, t => { a = t * 3.2 / 14; p.set(14 * Math.sin(a), 0, 6 - 14 + 14 * Math.cos(a)); if (t > 10) { n++; close += w.list.filter(b => flat(b.position, p) < 7).length; } }); assert(close / n > 4, `${close / n} near`); assert(w.pack.target === w.hero); return `${(close / n).toFixed(1)} of 6 stay within 7 m`;
  },
  'who sees tells'() {
    const wall = box(6, -8, .6, 12), w = make(3, {walls: [wall], brain: {sight: 14}, player: V(0, 0, 4), start: i => i ? V(9 + i, 0, -8) : V(0, 0, -8)}); w.run(3); assert(w.list.every(b => b.sure), 'all know'); w.run(9); assert(w.list.every(b => flat(b.position, w.body.position) < 5), text(around(w)));
    const far = make(2, {squad: {voice: 10}, start: i => V(i * 30, 0, -8)}); far.run(3); assert(far.list[0].sure && !far.list[1].sure); far.list[0].calm(); far.hero.active = false; far.run(20); assert.equal(far.list[0].state, 'patrol'); assert.equal(far.pack.target, null);
  },
  'archers and the dead'() {
    const w = make(5); for (const b of w.list.slice(3)) b.attack = 9; w.run(12); const p = w.body.position; for (const b of w.list.slice(3)) assert(flat(b.position, p) > 5, `${flat(b.position, p)}`); assert(w.blows[3] > 0 && w.blows[4] > 0, w.blows.join());
    while (!w.pack.attacking.length) w.run(.1); const gone = w.pack.attacking[0], n = w.pack.members.length; w.brains.remove(gone); w.crowd.remove(gone.agent); assert.equal(w.pack.members.length, n - 1); assert.equal(gone.squad, null); const had = [...w.blows]; w.run(10); assert(w.blows.some((b, i) => b > had[i]));
    for (const b of [...w.pack.members]) w.brains.remove(b); w.run(1); assert.equal(w.pack.leader, null); assert.equal(w.pack.target, null);
  },
  'the march'() {
    const out = [];
    for (const formation of ['column', 'line', 'wedge', 'square', 'circle', (i, n, s) => ({x: i * s, z: 0})]) {
      const w = make(7, {squad: {formation, patrol: [V(0, 0, 20), V(20, 0, 20)]}, player: V(-39, 0, -39)}); w.run(12); let worst = 0, sum = 0, n = 0; const q = V(); w.run(4, () => { for (const b of w.pack.members.slice(1)) { w.pack._place(b.part.place, 7, q); const d = flat(b.position, q); worst = Math.max(worst, d); sum += d; n++; } }); assert(sum / n < .6 && worst < 1.6, `${formation} ${sum / n} ${worst}`); out.push(`${typeof formation === 'function' ? 'own' : formation} ${(sum / n).toFixed(2)}`);
    }
    const gate = make(7, {walls: [box(-20.7, 5, 40, 1), box(20.7, 5, 40, 1)], squad: {formation: 'line', patrol: [V(0, 0, 25)]}, player: V(-39, 0, -39)}); let t = 0; gate.run(60, now => { if (!t && gate.list.every(b => b.position.z > 7)) t = now; }); assert(t && t < 32, `through the gate after ${t}`); const xs = gate.list.map(b => b.position.x); assert(Math.max(...xs) - Math.min(...xs) > 7, 'a line again');
    return `m from their places: ${out.join(', ')}; through a gate 1.4 m wide after ${t.toFixed(1)} s, then a line again`;
  },
  'orders'() {
    const w = make(5, {squad: {formation: 'wedge'}, player: V(-39, 0, -39)}); w.run(1); assert(w.list.every(b => b.state === 'patrol')); w.pack.goTo(V(10, 0, 10), 3); assert(!w.pack.arrived); w.run(14); assert(w.pack.arrived, w.list.map(b => b.agent.state).join()); assert(flat(w.pack.leader.position, V(10, 0, 10)) < .5); const p = {position: V(10, 0, 10)}; w.pack.follow(p); w.run(10, () => { p.position.x -= 3 * DT; }); w.run(3); assert(w.list.every(b => flat(b.position, p.position) < 6 && flat(b.position, p.position) > .8), w.list.map(b => flat(b.position, p.position)).join()); w.pack.goTo(null);
  },
  'companions'() {
    const w = make(3, {squad: {formation: 'circle'}, brain: {team: 'hero'}}); w.hero.team = 'hero'; w.pack.follow(w.body); const p = w.body.position; w.run(6, () => { p.x += 2 * DT; }); w.run(2); assert(w.list.every(b => b.state === 'patrol' && flat(b.position, p) < 3), text(around(w)));
    const beast = {position: V(p.x + 9, 0, p.z)}, foe = w.brains.watch(beast, {team: 'enemy'}); for (const b of w.list) b.face(beast.position, 9); w.run(10); assert(w.pack.target === foe && w.blows.reduce((x, y) => x + y) > 2, w.blows.join()); foe.active = false; w.run(15); assert(w.list.every(b => b.state === 'patrol' && flat(b.position, p) < 3), w.list.map(b => `${b.state} ${flat(b.position, p).toFixed(1)}`).join());
  },
  'settings'() { const w = make(2), {brains} = w; assert.throws(() => brains.squad(w.list, {atackers: 1}), /JS_BRAIN_SETTING.*attackers/); assert.throws(() => brains.squad(w.list, {formation: 'heap'}), /there is no formation 'heap'/); assert.throws(() => brains.squad([{}]), /JS_BRAIN_SQUAD/); assert.throws(() => w.pack.follow({}), /JS_BRAIN_TARGET/); const s = brains.squad([w.list[0]]); assert.equal(w.pack.members.length, 1); assert.equal(w.list[0].squad, s); },
  'saved'() {
    const w = make(6); w.run(9); const saved = JSON.stringify(w.brains), b = make(6); b.brains.fromJSON(saved); assert.deepEqual(b.pack.members.map(m => m.part.turn), w.pack.members.map(m => m.part.turn)); b.run(6); w.run(6); assert(Math.abs(around(b).gap - around(w).gap) < 60); assert(b.blows.some(n => n)); const none = make(6, {squad: null}); none.brains.fromJSON(JSON.stringify(make(6, {squad: null}).brains)); assert.throws(() => { const c = make(6); c.brains.squad([]); c.brains.fromJSON(saved); }, /JS_BRAIN_SAVE.*squads/);
  },
  'the same each time'() { const sum = () => { const w = make(8, {walls: [box(4, 4, 1, 5)]}); w.run(15); return w.list.map(b => b.position.toArray().join()).join(); }; assert.equal(sum(), sum()); },
  'many'() { const w = make(120, {squad: null, start: i => V(i % 20 * 3 - 30, 0, -10 - 3 * Math.floor(i / 20))}); for (let i = 0; i < 120; i += 6) w.brains.squad(w.list.slice(i, i + 6)); let ms = 0, n = 0; w.run(10, () => { ms += w.brains.stats.ms; n++; }); assert(ms / n < 3, `${ms / n} ms`); return `20 squads of 6: ${(ms / n).toFixed(2)} ms each update`; },
};
let bad = 0; for (const [name, f] of Object.entries(tests)) if (name.includes(only)) try { const more = f(); console.log('ok   ' + name + (more ? ': ' + more : '')); } catch (e) { bad++; console.log('FAIL ' + name + '\n     ' + e.stack.split('\n').slice(0, 6).join('\n     ')); }
console.log(bad ? `JS_SQUAD FAIL ${bad}` : 'JS_SQUAD PASS'); process.exit(bad ? 1 : 0);
