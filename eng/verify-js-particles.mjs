// node eng/verify-js-particles.mjs   (Node 24; no GPU, no .NET; some seconds)
// js/engine/particles.js: births, deaths, landings, a wind that changes, the order, what is sent to the GPU, mistakes. Where the GPU draws them is compared with positionOf() by the page campsite (?check=1).
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Particles, looks} = await import('../src/Engine.Js.Game/js/particles.js'), V = (x = 0, y = 0, z = 0) => new THREE.Vector3(x, y, z);
let seed = 11; const rnd = () => (seed = seed * 16807 % 2147483647) / 2147483647, r = (a, b) => a + rnd() * (b - a), pick = l => l[Math.floor(rnd() * l.length)];
const run = (p, seconds, dt = 1 / 60, each) => { for (let i = 0, n = Math.round(seconds / dt); i < n; i++) { each?.(i); p.update(dt); } return p; }, near = (a, b, e, what = '') => assert.ok(a.distanceTo(b) <= e, `${what} ${a.toArray()} is not ${b.toArray()}`);
const code = (c, f) => assert.throws(f, e => e.code === c && e.message.startsWith(c), c), all = p => Array.from({length: p.alive}, (_, i) => p.positionOf(i)), drawn = (p, camera) => p.onBeforeRender({getRenderTarget: () => null, getDrawingBufferSize: v => v.set(100, 100)}, null, camera);

const tests = {
  'as many as rate and life say, at any frame rate'() {
    for (const dt of [1 / 240, 1 / 60, 1 / 20, .3]) { const p = run(new Particles({rate: 100, life: 1}), 3, dt); assert.ok(Math.abs(p.alive - 100) <= 1, `${dt}: ${p.alive}`); }
    const p = new Particles({rate: 100, life: 1, warm: true}); p.update(1 / 60); assert.ok(Math.abs(p.alive - 100) <= 3, String(p.alive)); p.playing = false; run(p, 1.1); assert.equal(p.alive, 0); p.playing = true; run(p, .5); assert.ok(p.alive > 45); p.clear(); assert.equal(p.alive, 0);
    for (const name in looks) { const q = run(new Particles({...looks[name], ground: 0}).translateY(5), 1); q.burst(5); q.update(1 / 60); assert.ok(q.alive >= 1, name); q.dispose(); }
  },
  'the flight: throws, drag, wind, as step by step'() {
    for (let n = 0; n < 200; n++) {
      const o = {rate: 0, life: 9, speed: r(0, 9), spread: r(0, 3), gravity: r(0, 10), drag: pick([0, .02, .5, 4]), wind: [r(-4, 4), 0, r(-4, 4)]}, p = new Particles(o); p.seed = n; p.burst(1); const x = p.positionOf(0), v = V(); p.positionOf(0, V(), v); const time = r(.2, 3), steps = 4000, h = time / steps, a = V();
      for (let i = 0; i < steps; i++) { a.copy(p.wind).sub(v).multiplyScalar(o.drag).add(p.gravity); x.addScaledVector(v, h / 2); v.addScaledVector(a, h); x.addScaledVector(v, h / 2); } p.update(time); near(p.positionOf(0), x, .02, `round ${n}`);
    }
  },
  'the ground: none goes under it, each landing is told once, rests or bounces or dies'() {
    const hill = (x, z) => Math.sin(x) * .4 + (Math.abs(x) < 1 ? 1 : 0); for (const [ground, bounce, dies] of [[0, 0, false], [0, .6, false], [hill, .3, false], [hill, 0, true]]) for (const dt of [1 / 60, .11]) {
      let told = 0, born = 0; const p = new Particles({rate: 0, life: [2, 3], from: {disc: 3}, spread: 1.2, speed: [1, 6], gravity: 9.8, ground, bounce, dies, onLand: at => { told++; assert.ok(Math.abs(at.y - (typeof ground === 'number' ? ground : ground(at.x, at.z))) < .02, `lands at ${at.y}`); }}); p.position.y = 2;
      for (let i = 0; i < 300; i++) { if (i < 100 && i % 5 === 0) { p.burst(5); born += 5; } p.update(dt); for (const at of all(p)) if (typeof ground === 'number') assert.ok(at.y >= ground - 1e-3, `under the ground: ${at.y}`); } assert.equal(told, born, `${bounce} ${dies} ${dt}`); assert.equal(p.alive, 0);
    }
    let told = 0; run(new Particles({rate: 60, life: 1, from: {box: [1, 0, 1]}, direction: [0, -1, 0], speed: 5, ground: 0, dies: true, onLand: () => told++}).translateY(.02), 1); assert.ok(told >= 58, `within the frame of birth: ${told}`);
  },
  'another wind, gravity or drag: those in the air go on from where they are'() {
    for (let n = 0; n < 60; n++) {
      const p = new Particles({rate: 60, life: [1, 3], from: {sphere: 1}, direction: 'out', speed: 3, gravity: 5, wind: [1, 0, 0], turbulence: n % 2 * .3, ground: n % 3 ? -1 : null, bounce: n % 5 ? .4 : 0, dies: n % 7 === 0, seed: n + 1}); run(p, 1.5); const before = all(p), ids = p._data.slice(0, p.alive * 20);
      p.wind.set(r(-5, 5), 0, r(-5, 5)); p.gravity.y = -r(0, 12); p.drag = r(0, 3); p.playing = false; p.update(0); const after = all(p); assert.ok(after.length > 20); let k = 0; for (let i = 0; i < before.length; i++) { const same = Array.from({length: p.alive}, (_, j) => j).find(j => p._data[j * 20 + 11] === ids[i * 20 + 11]); if (same !== undefined) { near(after[same], before[i], 2e-3, `round ${n}`); k++; } } assert.ok(k > 20); run(p, .5); if (p.ground !== null) for (const at of all(p)) assert.ok(at.y > -1.01, `round ${n}: ${at.y}`);
    }
  },
  'moving: born along the way; what has left stays, or goes along when local'() {
    const p = new Particles({rate: 600, life: 5, speed: 0}); p.update(0); p.position.x = 10; p.updateMatrixWorld(); p.update(.1); const x = all(p).map(a => a.x).sort((a, b) => a - b); assert.equal(x.length, 60); x.forEach((v, i) => assert.ok(Math.abs(v - (i + 1) / 6) < .02, `${i}: ${v}`)); p.position.x = 50; p.playing = false; p.update(.01); assert.ok(all(p).every(a => a.x <= 10.01));
    const q = new Particles({rate: 0, life: 5, speed: 1, local: true}); q.position.set(5, 0, 0); q.burst(1, [7, 0, 0]); near(q.positionOf(0), V(2, 0, 0), 1e-5); q.rotation.y = 1; q.update(1); near(q.positionOf(0), V(2, 1, 0), 1e-5);
    const g = new THREE.Group(); g.rotation.z = -Math.PI / 2; const s = new Particles({rate: 0, life: 5, speed: 1}); g.add(s); s.burst(1); s.update(1); near(s.positionOf(0), V(1, 0, 0), 1e-5, 'turned with its parent'); s.burst(1, [0, 0, 0], {direction: [0, 0, 1], speed: 3}); s.update(1); near(s.positionOf(1), V(0, 0, 3), 1e-5, 'a direction of the world');
  },
  'from: where they are born'() {
    const at = (from, n = 400) => { const p = new Particles({rate: 0, life: 9, speed: 0, from}); p.burst(n); return all(p); }; assert.ok(at({sphere: 2}).every(a => Math.abs(a.length() - 2) < 1e-4)); const ball = at({ball: 2}); assert.ok(ball.every(a => a.length() <= 2.0001) && ball.some(a => a.length() < 1)); assert.ok(at({disc: 2}).every(a => a.y === 0 && a.length() <= 2.0001)); assert.ok(at({ring: 2}).every(a => Math.abs(a.length() - 2) < 1e-4)); assert.ok(at({box: [2, 4, 6]}).every(a => Math.abs(a.x) <= 1 && Math.abs(a.y) <= 2 && Math.abs(a.z) <= 3));
    const m = new THREE.Mesh(new THREE.BoxGeometry(2, 2, 2)); m.position.x = 10; m.updateMatrixWorld(); assert.ok(at({mesh: m}).every(a => Math.abs(Math.max(Math.abs(a.x - 10), Math.abs(a.y), Math.abs(a.z)) - 1) < 1e-4)); const p = new Particles({rate: 0, life: 9, speed: 1, from: {mesh: m}, direction: 'out'}); p.burst(200); p.update(1); assert.ok(all(p).every(a => Math.abs(Math.max(Math.abs(a.x - 10), Math.abs(a.y), Math.abs(a.z)) - 2) < 1e-4));
    assert.ok(at(q => q.set(1, 2, 3)).every(a => a.distanceTo(V(1, 2, 3)) < 1e-6));
  },
  'what the GPU gets is what there is, sorted or not; the farthest first'() {
    for (const sort of [false, true]) {
      const p = new Particles({rate: 300, life: [.1, 1], from: {ball: 3}, speed: 2, sort, onLand: null}), camera = new THREE.PerspectiveCamera(); camera.position.set(4, 3, 9); camera.lookAt(0, 0, 0); let gpu = new Float32Array(0);
      for (let i = 0; i < 400; i++) {
        if (i === 200) p.burst(500); p.update(i % 50 === 49 ? .4 : 1 / 60, camera); const b = p._buffer; if (gpu.length !== b.array.length) { gpu = b.array.slice(); b.clearUpdateRanges(); b.onUploadCallback(); } else if (b.needsUpdateSeen !== b.version) { for (const u of b.updateRanges) gpu.set(b.array.subarray(u.start, u.start + u.count), u.start); b.clearUpdateRanges(); if (i % 3) b.onUploadCallback(); } b.needsUpdateSeen = b.version;
        const n = p.geometry.instanceCount; assert.equal(n, p.alive); const mine = sort ? null : p._data; if (mine) for (let k = 0; k < n * 20; k++) assert.equal(gpu[k], mine[k], `frame ${i} number ${k}`); else { for (let k = 0; k < n * 20; k++) assert.equal(gpu[k], p._shown[k], `sorted, frame ${i} number ${k}`); const set = l => Array.from({length: n}, (_, k) => l[k * 20 + 11]).sort().join(); assert.equal(set(gpu), set(p._data)); const save = p._data; p._data = gpu; const z = all(p).map(a => a.applyMatrix4(camera.matrixWorldInverse.copy(camera.matrixWorld).invert()).z); p._data = save; for (let k = 1; k < n; k++) assert.ok(z[k] >= z[k - 1] - .002, `frame ${i}: ${z[k - 1]} before ${z[k]}`); }
        drawn(p, camera);
      }
    }
  },
  'an hour: the time stays small and nobody jumps'() {
    const p = new Particles({rate: 30, life: [2, 4], speed: 1, turbulence: .4}); let jumps = 0; for (let i = 0; i < 40; i++) { p.update(99); run(p, .5); const a = new Map(all(p).map((v, j) => [p._data[j * 20 + 11], v])); p.update(1 / 60); all(p).forEach((v, j) => { const w = a.get(p._data[j * 20 + 11]); if (w && w.distanceTo(v) > .1) jumps++; }); assert.ok(p.time < 2200); } assert.equal(jumps, 0);
  },
  'mistakes are named'() {
    code('PARTICLES_SETTING', () => new Particles({colour: 'red'})); code('PARTICLES_SETTING', () => new Particles({shape: 'star'})); code('PARTICLES_SETTING', () => new Particles({map: 'x.png'})); code('PARTICLES_NUMBER', () => new Particles({rate: -1})); code('PARTICLES_NUMBER', () => new Particles({life: NaN})); code('PARTICLES_NUMBER', () => new Particles({bounce: 1})); code('PARTICLES_GRAVITY', () => new Particles({gravity: -9.8})); code('PARTICLES_VECTOR', () => new Particles({wind: 3})); code('PARTICLES_FROM', () => new Particles({from: {cube: 1}})); code('PARTICLES_CURVE', () => new Particles({size: [[0, 1], [.8, 2], [.5, 1]]}));
    const p = new Particles({rate: 0, max: 10}); code('PARTICLES_NUMBER', () => p.update()); code('PARTICLES_SETTING', () => p.burst(1, null, {colour: 1})); const said = [], warn = console.warn; console.warn = t => said.push(t); try { p.burst(100); p.burst(100); } finally { console.warn = warn; } assert.equal(p.alive, 10); assert.equal(said.length, 1); assert.match(said[0], /^PARTICLES_MOST/);
  },
};
let failed = 0; for (const [name, test] of Object.entries(tests)) try { await test(); console.log(`ok   ${name}`); } catch (e) { failed++; console.log(`FAIL ${name}\n     ${String(e.stack).split('\n').slice(0, 4).join('\n     ').slice(0, 700)}`); }
console.log(failed ? `JS_PARTICLES_FAILED ${failed}` : `JS_PARTICLES PASS ${Object.keys(tests).length}`); process.exitCode = failed ? 1 : 0;
