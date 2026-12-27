// node eng/verify-js-cover.mjs [name part]   (Node 24; no GPU, no .NET; some seconds)
// Taking cover (js/engine/cover.js, `cover: true` of a Brain): is it hidden while it hides, does it see when it shoots, does it leave a place that somebody has come round.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Brains} = await import('../src/Engine.Js.Game/js/brain.js'), {NavMesh, Crowd} = await import('../src/Engine.Js.Game/js/navigation.js');
const V = (x, y, z) => new THREE.Vector3(x, y, z), DT = 1 / 60, only = process.argv[2] ?? '', flat = (a, b) => Math.hypot(a.x - b.x, a.z - b.z);
const box = (x, z, w, d, h = 1.1, turn = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d)); m.position.set(x, h / 2, z); m.rotation.y = turn; m.userData.navigation = 'block'; return m; };
const crates = [[-6, -7], [0, -8], [6, -7], [-9, -2], [9, -2], [-4, -13], [5, -13], [-8, 7], [8, 7], [0, 10]].map(([x, z], i) => box(x, z, 1.6, 1.2, 1.1, i * .35)), walls = [box(-11, -9, 1, 3, 2.6), box(11, -10, 1, 3, 2.6), box(0, -4, 1.1, 1.1, 2.8)];
function make(n, {things = [...crates, ...walls], brain = {}, squad = null, player = V(0, 0, 4), start = i => V((i - (n - 1) / 2) * 2.5, 0, -17), seed = 1} = {}) {
  const ground = new THREE.Mesh(new THREE.PlaneGeometry(60, 60).rotateX(-Math.PI / 2)), nav = new NavMesh([ground, ...things], {cell: .12}), crowd = new Crowd(nav), brains = new Brains(things, crowd, {seed}), body = {position: player}, hero = brains.watch(body), me = crowd.add(player, {body: true});
  const list = Array.from({length: n}, (_, i) => brains.add(crowd.add(start(i), {speed: 4}), {sight: 30, attack: 16, every: .2, before: .3, notice: .4, cover: true, ...brain})), pack = squad && brains.squad(list, squad), shots = []; let t = 0;
  list.forEach((b, i) => { b.onAttack = w => shots.push({t, i, spot: b.data.spot?.join(), seen: !brains.sight.blocked(V(b.position.x, b.position.y + 1.6, b.position.z), V(w.position.x, 1.1, w.position.z)) || b.look(w) > 0}); });
  const run = (s, each) => { for (const end = t + s; t < end - 1e-9; t += DT) { each?.(t); me.position.copy(body.position); brains.update(DT); crowd.update(DT); } };
  // How much of a body the player sees: head, chest, hips at the height it has now.
  const shows = b => { const e = V(body.position.x, 1.6, body.position.z), top = 1.7 - .7 * b.low; return [.94, .65, .35].filter(k => !brains.sight.blocked(e, V(b.position.x, k * top, b.position.z))).length / 3; };
  return {nav, crowd, brains, body, hero, list, pack, shots, run, shows, get t() { return t; }};
}
const hash = w => { let h = 0; for (const b of w.list) for (const v of b.position) h = Math.imul(h ^ Math.round(v * 1e6), 16777619) >>> 0; return h; };
const tests = {
  'hides, shoots, moves on'() {
    const w = make(4); let hidden = 0, hides = 0, seen = 0, all = 0; const spots = w.list.map(() => new Set()); w.run(40, t => { if (t < 6) return; w.list.forEach((b, i) => { all++; seen += w.shows(b); if (b.data.spot) spots[i].add(b.data.spot.join()); if (b.state === 'cover' && b.data.phase === 'hide' && b.time - b.data.at > .35) { hides++; hidden += w.shows(b) === 0; } }); });
    const by = w.list.map((_, i) => w.shots.filter(s => s.i === i).length); assert(hides > 500 && hidden / hides > .97, `hidden ${hidden} of ${hides}`); assert(by.every(n => n >= 9), `shots ${by}`); assert(w.shots.every(s => s.seen), 'a shot through something'); assert(spots.every(s => s.size >= 2), `places ${spots.map(s => s.size)}`); assert(seen / all < .55, `shows ${seen / all}`);
    return `shots ${by}; hidden while it hides ${(100 * hidden / hides).toFixed(1)} %; shows ${(100 * seen / all).toFixed()} % of the time; places ${spots.map(s => s.size)}`;
  },
  'two do not take one place'() { const w = make(8, {start: i => V((i - 3.5) * 1.5, 0, -18)}); let near = 9; w.run(30, () => { const at = w.list.filter(b => b.data.spot).map(b => b.data.spot); for (let i = 0; i < at.length; i++) for (let j = 0; j < i; j++) near = Math.min(near, Math.hypot(at[i][0] - at[j][0], at[i][2] - at[j][2])); }); assert(near > 1.2, `${near} m`); assert(w.shots.length > 40); return `never nearer than ${near.toFixed(2)} m; ${w.shots.length} shots`; },
  'low and high'() {
    const low = make(1, {things: [box(0, -8, 3, 1)], start: () => V(0, 0, -14)}); let peeks = 0, down = 0; low.run(15, () => { const b = low.list[0]; if (b.data.phase === 'shoot' && b.data.spot) { peeks = Math.max(peeks, b.data.peek ? 2 : 1); } down = Math.max(down, b.low); }); assert.equal(peeks, 1, 'over a low one'); assert.equal(down, 1); assert(low.shots.length > 5);
    const high = make(1, {things: [box(0, -8, 3, 1, 3)], start: () => V(4, 0, -14)}); let side = 0; high.run(15, () => { const b = high.list[0]; if (b.data.phase === 'shoot' && b.data.peek) side = 1; }); assert(side, 'round a high one'); assert(high.shots.length > 5); return `${low.shots.length} and ${high.shots.length} shots`;
  },
  'somebody comes round it'() {
    const w = make(1, {start: () => V(3, 0, -14)}), b = w.list[0]; w.run(20, () => {}); for (let i = 0; i < 900 && b.data.phase !== 'hide'; i++) w.run(DT); assert.equal(b.data.phase, 'hide'); const at = [...b.data.spot], p = w.body.position, left = w.t; const a = Math.atan2(at[0] - p.x, at[2] - p.z); p.set(at[0] + 6 * Math.sin(a), 0, at[2] + 6 * Math.cos(a)); b.agent.heading = a; w.run(.1); b.agent.heading = a; w.run(3); assert(!b.data.spot || Math.hypot(b.data.spot[0] - at[0], b.data.spot[2] - at[2]) > .5, `still there: ${b.data.phase}`); w.run(5); assert(b.state === 'cover', b.state); return `gone from there; now ${b.data.phase}`;
  },
  'shots keep it down'() {
    const w = make(1, {start: () => V(3, 0, -14)}), b = w.list[0]; w.run(8); const n = w.shots.length; assert(n > 0); let out = 0; w.run(6, t => { if (Math.round(t * 60) % 20 === 0) w.brains.shot(V(w.body.position.x, 1.5, w.body.position.z), V(b.position.x, 1.2, b.position.z), w.hero); if (b.aiming && b.data.spot && w.t > 9) out++; }); assert(out < 40, `out for ${out} steps`); const few = w.shots.length - n; w.run(8); assert(w.shots.length > n + few, 'comes out again'); return `${few} shots in 6 s under fire, ${w.shots.length - n - few} in the 8 s after`;
  },
  'nothing to hide behind'() { const w = make(3, {things: [box(25, 25, 1, 1)]}); w.run(15); assert(w.shots.length > 15, `${w.shots.length} shots`); assert(w.list.every(b => flat(b.position, w.body.position) <= 16.5)); return `${w.shots.length} shots from where they stand`; },
  'a squad takes turns'() {
    const w = make(6, {squad: {attackers: 2}}); let most = 0; const idle = w.list.map(() => 0); w.run(40, () => { most = Math.max(most, w.list.filter(b => b.aiming && b.data.spot).length); }); const by = w.list.map((_, i) => w.shots.filter(s => s.i === i).length); assert(most <= 2, `${most} at once`); assert(by.every(n => n >= 3), `shots ${by}`);
    const p = w.body.position, a = w.list.map(b => Math.atan2(b.position.x - p.x, b.position.z - p.z)), wide = Math.max(...a.map(x => Math.max(...a.map(y => Math.abs(Math.atan2(Math.sin(x - y), Math.cos(x - y))))))); assert(wide > .8, `${wide} rad`); return `at most ${most} out, shots ${by}, ${(wide * 57.3).toFixed()} degrees wide`;
  },
  'loses it, and calms down'() { const w = make(3, {brain: {search: 5}}); w.run(10); w.hero.visible = 0; w.run(30); assert(w.list.every(b => b.state === 'patrol' && b.low === 0), w.list.map(b => b.state).join()); w.hero.visible = 1; w.run(15); assert(w.list.some(b => b.state === 'cover')); w.hero.active = false; w.run(20); assert(w.list.every(b => b.state === 'patrol')); return 'patrol, cover, patrol'; },
  'a crate that moves'() { const crate = box(0, -8, 3, 1), w = make(1, {things: [crate], start: () => V(0, 0, -14)}), b = w.list[0]; w.run(6); assert(b.data.spot); crate.position.x = 7; w.nav.refresh(crate); w.brains.sight.refresh(crate); w.run(10); assert(b.data.spot && Math.abs(b.data.spot[0] - 7) < 3, `${b.data.spot}`); return 'follows it'; },
  'saved'() {
    const a = make(4, {squad: {}}), b = make(4, {squad: {}}); a.run(12); const text = JSON.stringify(a.brains); b.body.position.copy(a.body.position); b.brains.fromJSON(text); assert.equal(JSON.stringify(b.brains).length, text.length); b.run(DT); assert.deepEqual(a.list.map(x => x.state), b.list.map(x => x.state)); const n = b.shots.length; b.run(12); assert(b.shots.length > n + 5); return `${text.length} letters, goes on`;
  },
  'the same each time'() { const a = make(5, {seed: 3}), b = make(5, {seed: 3}); a.run(20); b.run(20); assert.equal(hash(a), hash(b)); return String(hash(a)); },
  'wrong settings'() { assert.throws(() => make(1, {brain: {attack: 1.4}}), /JS_BRAIN_SETTING: cover/); return 'said'; },
  'many'() { const things = []; for (let i = 0; i < 120; i++) things.push(box((i % 12 - 5.5) * 4.6 + i % 3, (Math.floor(i / 12) - 4.5) * 5.2 + i % 2, 1.6, 1.1, i % 4 ? 1.1 : 2.6, i)); const w = make(60, {things, start: i => V((i % 10 - 4.5) * 5, 0, -26 + 2 * Math.floor(i / 10))}); let ms = 0, worst = 0, n = 0; w.run(20, t => { if (t > 0) { ms += w.brains.stats.ms; worst = Math.max(worst, w.brains.stats.ms); n++; } }); assert(ms / n < 1.5, `${ms / n} ms`); return `60 of them, 120 things: ${(ms / n).toFixed(3)} ms each update, worst ${worst.toFixed(2)}, ${w.shots.length} shots`; },
};
let bad = 0; for (const [name, f] of Object.entries(tests)) { if (!name.includes(only)) continue; try { console.log(`ok   ${name}: ${f()}`); } catch (e) { bad++; console.log(`FAIL ${name}: ${e.message.slice(0, 300)}${e.code === 'ERR_ASSERTION' ? '' : '\n' + e.stack.split('\n').slice(1, 5).join('\n')}`); } }
console.log(bad ? `JS_COVER FAIL ${bad}` : 'JS_COVER PASS'); process.exit(bad ? 1 : 0);
