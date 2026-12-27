// node eng/verify-js-animator.mjs   (Node 24; no GPU, no .NET; some seconds)
// js/engine/animator.js: feet that do not slide between walk and run, states, blows over the walk with a part of the body, no jumps in
// the pose whatever is interrupted when, moments that come once, clips that travel, mistakes.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
import fs from 'node:fs';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {Animator} = await import('../src/Engine.Js.Game/js/animator.js'), {Cutscene} = await import('../src/Engine.Js.Game/js/cutscene.js');
let seed = 5; const rnd = () => (seed = seed * 16807 % 2147483647) / 2147483647, pick = l => l[Math.floor(rnd() * l.length)];

/** Nodes, bones and clips of a .glb, without its meshes. */
function load(file) {
  const b = fs.readFileSync(new URL(file, import.meta.url)), n = b.readUInt32LE(12), j = JSON.parse(b.subarray(20, 20 + n)), bin = b.subarray(28 + n), joints = new Set((j.skins ?? []).flatMap(s => s.joints));
  const read = i => { const a = j.accessors[i], v = j.bufferViews[a.bufferView], size = {SCALAR: 1, VEC3: 3, VEC4: 4}[a.type], out = new Float32Array(a.count * size); assert(a.componentType === 5126); for (let k = 0; k < a.count; k++) for (let c = 0; c < size; c++) out[k * size + c] = bin.readFloatLE((v.byteOffset ?? 0) + (a.byteOffset ?? 0) + k * (v.byteStride ?? size * 4) + c * 4); return out; };
  const names = j.nodes.map((x, i) => THREE.PropertyBinding.sanitizeNodeName(x.name ?? `node${i}`));
  const clips = j.animations.map(a => new THREE.AnimationClip(a.name, -1, a.channels.filter(c => c.target.path !== 'weights').map(c => { const s = a.samplers[c.sampler], K = c.target.path === 'rotation' ? THREE.QuaternionKeyframeTrack : THREE.VectorKeyframeTrack; return new K(`${names[c.target.node]}.${{rotation: 'quaternion', translation: 'position', scale: 'scale'}[c.target.path]}`, read(s.input), read(s.output)); })));
  const make = () => { const nodes = j.nodes.map((x, i) => { const o = joints.has(i) ? new THREE.Bone() : new THREE.Object3D(); o.name = names[i]; if (x.translation) o.position.fromArray(x.translation); if (x.rotation) o.quaternion.fromArray(x.rotation); if (x.scale) o.scale.fromArray(x.scale); if (x.matrix) new THREE.Matrix4().fromArray(x.matrix).decompose(o.position, o.quaternion, o.scale); o.userData = x.extras ?? {}; return o; }); j.nodes.forEach((x, i) => { for (const c of x.children ?? []) nodes[i].add(nodes[c]); }); const root = new THREE.Group(); for (const i of j.scenes[j.scene ?? 0].nodes) root.add(nodes[i]); return root; };
  return {clips, make};
}
const hero = load('./binary-sdk/examples/js-character/src/hero.glb'), fox = load('../assets/models/fox/Fox.glb');
const bones = root => { const l = []; root.traverse(o => { if (o.isBone) l.push(o); }); return l; }, pose = root => bones(root).flatMap(b => [...b.position.toArray(), ...b.quaternion.toArray().map(v => v * (b.quaternion.w < 0 ? -1 : 1))]);
const apart = (a, b) => Math.max(...a.map((v, i) => Math.abs(v - b[i]))), turn = (a, b) => 2 * Math.asin(Math.min(1, Math.min(Math.hypot(a.x - b.x, a.y - b.y, a.z - b.z, a.w - b.w), Math.hypot(a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w)) / 2)) * 2; // exact near 0, unlike angleTo
/** A clip made here: bone -> [[time, x, y, z in radians], ...]. */
const make = (name, root, moves, more = []) => new THREE.AnimationClip(name, -1, [...Object.entries(moves).map(([bone, keys]) => new THREE.QuaternionKeyframeTrack(`${bone}.quaternion`, keys.map(k => k[0]), keys.flatMap(k => root.getObjectByName(bone).quaternion.clone().multiply(new THREE.Quaternion().setFromEuler(new THREE.Euler(k[1], k[2], k[3]))).toArray()))), ...more]);
const base = hero.make(), punch = make('punch', base, {upperArmR: [[0, 0, 0, 0], [.2, -1.5, 0, 0], [.6, 0, 0, 0]], chest: [[0, 0, 0, 0], [.2, 0, .5, 0], [.6, 0, 0, 0]], thighL: [[0, 0, 0, 0], [.2, -.8, 0, 0], [.6, 0, 0, 0]]});
const nod = make('nod', base, {head: [[0, 0, 0, 0], [.3, .5, 0, 0], [.6, 0, 0, 0]]}), hips = base.getObjectByName('hips').position;
const roll = make('roll', base, {spine: [[0, 0, 0, 0], [.4, 1.2, 0, 0], [.8, 0, 0, 0]]}, [new THREE.VectorKeyframeTrack('hips.position', [0, .4, .8], [hips.x, hips.y, hips.z, hips.x, hips.y - .3, hips.z + 1, hips.x, hips.y, hips.z + 2])]);
const clips = [...hero.clips, punch, nod, roll], move = {idle: 0, walk: 1.6, run: 5};
const mine = (o = {move}) => { const root = hero.make(); return {root, anim: new Animator(root, clips, o)}; };
const pure = (name, time) => { const root = hero.make(), m = new THREE.AnimationMixer(root), a = m.clipAction(clips.find(c => c.name === name)).play(); a.time = time; a.timeScale = 0; m.update(0); return root; };
const quiet = f => { const said = [], warn = console.warn, error = console.error; console.warn = console.error = t => said.push(String(t)); try { f(); } finally { console.warn = warn; console.error = error; } return said; };
/** How fast the standing foot goes over the ground, as a part of the speed of the body: the middle of all moments. */
function slides(root, anim, speed, feet, dt = 1 / 120) {
  const last = new Map(), list = []; for (let i = 0; i < 120; i++) anim.update(dt, {speed}); let z = 0; const low = new Map(feet.map(f => [f, Infinity])), all = [];
  for (let i = 0; i < 360; i++) { anim.update(dt, {speed}); z += speed * dt; root.position.z = z; root.updateMatrixWorld(true); for (const f of feet) { const p = new THREE.Vector3().setFromMatrixPosition(root.getObjectByName(f).matrixWorld); low.set(f, Math.min(low.get(f), p.y)); if (last.has(f)) all.push([f, p.y, Math.hypot(p.x - last.get(f).x, p.z - last.get(f).z) / dt / speed]); last.set(f, p); } }
  const high = new Map(feet.map(f => [f, Math.max(...all.filter(a => a[0] === f).map(a => a[1]))])); for (const [f, y, v] of all) if (y < low.get(f) + .1 * (high.get(f) - low.get(f))) list.push(v); list.sort((a, b) => a - b); return list[list.length >> 1];
}

const tests = {
  'walk and run: the way of the feet is found in the clips, and they do not slide at any speed'() {
    const {root, anim} = mine(), cycles = (() => { let c; root.traverse(o => c ??= o.userData.cycles); return c; })(); const said = [];
    for (const [name, way] of [['walk', cycles.walk], ['run', cycles.run]]) { const found = anim.speedOf(name) * clips.find(c => c.name === name).duration; said.push(`${name} ${found.toFixed(2)} m of ${way}`); assert(Math.abs(found / way - 1) < .12, `${name}: ${found} m a round, made for ${way}`); }
    for (const speed of [.5, 1, 1.6, 2.5, 3.5, 5, 6.5]) { const s = slides(root, anim, speed, ['footL', 'footR']); said.push(`${speed}: ${(s * 100).toFixed(0)}%`); assert(s < .25, `at ${speed} m/s the feet slide by ${(s * 100).toFixed(0)}%`); }
    root.scale.setScalar(2); assert(Math.abs(anim.speedOf('walk') / 2 * clips.find(c => c.name === 'walk').duration / cycles.walk - 1) < .12, 'a model twice as large goes twice as far'); return said.join(', ');
  },
  'clips that start on the other foot, or go round twice, keep step'() {
    const run = hero.clips.find(c => c.name === 'run'), d = run.duration, shift = (by, rounds) => new THREE.AnimationClip('run', d * rounds, run.tracks.map(t => { const n = 40 * rounds, f = t.createInterpolant(), times = [], values = []; for (let i = 0; i <= n; i++) { times.push(i / n * d * rounds); values.push(...f.evaluate(((i / 40 + by) % 1) * d)); } return new t.constructor(t.name, times, values); }));
    const at = list => { const root = hero.make(), anim = new Animator(root, [...hero.clips.filter(c => c.name !== 'run'), list], {move}); const out = []; for (let i = 0; i < 200; i++) { anim.update(1 / 60, {speed: 3.3}); out.push(pose(root)); } return out; };
    const a = at(shift(0, 1)), worst = b => Math.max(...a.map((p, i) => apart(p, b[i]))); const off = worst(at(shift(.5, 1))), twice = worst(at(shift(.25, 2))); assert(off < .06, `half a round later: ${off}`); assert(twice < .06, `two rounds in the clip: ${twice}`); return `differ by ${off.toFixed(3)} and ${twice.toFixed(3)}`;
  },
  'at the values themselves only the one clip is seen, and standing still does not walk'() {
    const {root, anim} = mine(); for (let i = 0; i < 200; i++) anim.update(1 / 60, {speed: 0}); assert(apart(pose(root), pose(pure('idle', 200 / 60 % 3))) < 1e-4); for (let i = 0; i < 300; i++) anim.update(1 / 60, {speed: 5});
    let best = Infinity; for (let i = 0; i < 400; i++) best = Math.min(best, apart(pose(root), pose(pure('run', i / 400 * hero.clips.find(c => c.name === 'run').duration)))); assert(best < .02, `${best}`);
  },
  'a plane of directions: each clip alone at its place, all shares together 1'() {
    const {anim} = mine({states: {go: {blend: {idle: [0, 0], walk: [0, 1.6], run: [0, 5], fall: [-1.6, 0], land: [1.6, 0]}, by: ['side', 'ahead']}}}), out = new Array(5), s = anim._states.get('go');
    s.list.forEach((e, i) => { anim._shares(s, e.at, out); assert(Math.abs(out[i] - 1) < 1e-9); }); for (let i = 0; i < 2000; i++) { anim._shares(s, [rnd() * 14 - 7, rnd() * 14 - 7], out); assert(Math.abs(out.reduce((a, b) => a + b) - 1) < 1e-9 && out.every(v => v >= 0)); } anim.update(.1, {side: 1, ahead: 1});
  },
  'a blow with the upper body: legs go on walking to the bit, the arm is the blow alone'() {
    const a = mine(), b = mine(), legs = ['hips', 'thighL', 'shinL', 'footL', 'thighR', 'shinR'], q = (r, n) => r.getObjectByName(n).quaternion; let most = 0;
    for (let i = 0; i < 90; i++) { if (i === 30) a.anim.play('Punch', {part: 'upper'}); a.anim.update(1 / 60, {speed: 1.6}); b.anim.update(1 / 60, {speed: 1.6}); for (const n of legs) assert(turn(q(a.root, n), q(b.root, n)) < 1e-6, `${n} at ${i}`); if (i === 41) { assert(turn(q(a.root, 'upperArmR'), q(pure('punch', .2), 'upperArmR')) < .02); assert(turn(q(a.root, 'head'), q(b.root, 'head')) < 1e-6, 'the blow has nothing for the head'); } most = Math.max(most, turn(q(a.root, 'chest'), q(b.root, 'chest'))); }
    assert(most > .3); assert(apart(pose(a.root), pose(b.root)) < 1e-6, 'after it all is as if nothing had been'); const c = mine(); c.anim.play('punch'); for (let i = 0; i < 12; i++) c.anim.update(1 / 60, {speed: 0}); assert(turn(q(c.root, 'thighL'), q(pure('punch', .2), 'thighL')) < .02, 'without a part the leg kicks');
  },
  'parts: found from the shape, whatever the bones are called; a bone by its name'() {
    const want = {upper: ['spine', 'chest', 'head', 'handL', 'handR'], lower: ['hips', 'footL', 'thighR'], head: ['head'], leftArm: ['upperArmL', 'handL'], rightArm: ['upperArmR', 'handR']};
    for (const renamed of [false, true]) { const root = hero.make(); let n = 0; const names = new Map(); root.traverse(o => { names.set(o.name, renamed ? `b${n++}` : o.name); }); root.traverse(o => { o.name = names.get(o.name); }); const list = clips.map(c => new THREE.AnimationClip(c.name, c.duration, c.tracks.map(t => { const k = t.clone(), [a, b] = t.name.split('.'); k.name = `${names.get(a)}.${b}`; return k; }))), anim = new Animator(root, list, {move});
      for (const [part, bones] of Object.entries(want)) { const set = anim._part(part); for (const b of Object.values(want).flat()) assert.equal(set.has(`${names.get(b)}.quaternion`), bones.includes(b) || (part === 'upper' && /upperArm/.test(b)), `${part}: ${b}${renamed ? ' without names' : ''}`); } }
    const {anim} = mine(); assert(anim._part('shinL').has('footL.quaternion') && !anim._part('shinL').has('thighL.quaternion')); assert.throws(() => new Animator(fox.make(), fox.clips).play('Survey', {part: 'upper'}), /ANIMATOR_PART/); new Animator(fox.make(), fox.clips).play('Survey', {part: 'b_Neck_04'});
  },
  'whatever is played, stopped and changed when: never a jump in the pose, never a rest pose shining through'() {
    let worst = 0; const ROUNDS = 150; quiet(() => { for (let n = 1; n <= ROUNDS; n++) {
      seed = n * 131; const {root, anim} = mine({move, states: {jump: {clip: 'jump', once: true, when: v => v.up > 0}, fall: {clip: 'fall', when: v => v.air}, land: {clip: 'land', whole: true, when: v => v.hit}}}), v = {speed: 0, up: 0, air: false, hit: false}; let last = null; const free = hero.clips.map(c => c.name);
      for (let i = 0; i < 240; i++) { const k = rnd(); if (k < .04) v.speed = rnd() * 6; else if (k < .06) { v.up = 1; v.air = true; } else if (k < .09) v.up = 0; else if (k < .12) { v.hit = v.air; v.air = false; v.up = 0; } else if (k < .17) anim.play(...pick([['punch', 'upper'], ['punch', 'rightArm'], ['punch'], ['nod', 'upper'], ['nod'], ['land', 'upper'], ['land', 'rightArm'], ['jump'], ['roll']]).map((x, i) => i ? {part: x, fade: pick([.1, .2])} : x)); else if (k < .19) anim.stop(); else if (k < .2) anim.play('nod', {add: true});
        else if (k < .21) anim.play('walk', {part: 'upper', loop: true});
        anim.update(1 / 120, v); v.hit = false; const p = bones(root).map(b => b.quaternion.clone()); if (last) p.forEach((q, b) => { const a = q.angleTo(last[b]); if (a > worst) worst = a; }); last = p; } anim.stop(); for (let i = 0; i < 400; i++) anim.update(1 / 120, {speed: 0, up: 0, air: false}); assert.equal(anim._stack.length, 1, `round ${n}: ${anim._stack.map(p => p.name)}`); anim.dispose(); } });
    assert(worst < .32, `a bone turned ${worst.toFixed(2)} rad in 1/120 s`); return `most in 1/120 s: ${worst.toFixed(2)} rad`;
  },
  'a new part while something plays does not show the model at rest, not even between play() and update()'() {
    const {root, anim} = mine(); for (let i = 0; i < 30; i++) anim.update(1 / 60, {speed: 5}); const p = pose(root); anim.play('punch', {part: 'rightArm'}); assert.equal(apart(p, pose(root)), 0); anim.update(0); assert(apart(p, pose(root)) < 1e-5);
  },
  'states: the first that holds, a landing to its end, a jump again cuts it, and go()'() {
    const {anim} = mine({move, states: {jump: {clip: 'jump', once: true, when: v => !v.ground && v.up > 0}, fall: {clip: 'fall', when: v => !v.ground}, land: {clip: 'land', whole: true, when: v => v.landed}, sit: 'idle', }}); const seen = [], go = (t, v) => { for (let i = 0; i < Math.round(t * 60); i++) { anim.update(1 / 60, v); if (seen.at(-1) !== anim.state) seen.push(anim.state); v.landed = false; } };
    anim.go('move'); go(.2, {speed: 1, ground: true, up: 0, landed: false}); go(.5, {ground: false, up: 1}); go(.5, {up: -1}); go(.2, {ground: true, landed: true}); assert.equal(anim.state, 'land'); go(.5, {}); go(.1, {ground: false, up: -1}); go(.1, {ground: true, landed: true}); go(.1, {ground: false, up: 1}); assert.equal(anim.state, 'jump'); go(.1, {ground: true}); anim.go('sit'); go(.1, {});
    assert.deepEqual(seen, ['move', 'jump', 'fall', 'land', 'move', 'fall', 'land', 'jump', 'move', 'sit']);
  },
  'a state as fast as a value says: it stands still, goes back, and names a wrong one'() {
    const {root, anim} = mine({move, states: {climb: {clip: 'walk', when: v => v.climbing, speed: v => v.up / 2, fade: 0}}}), d = hero.clips.find(c => c.name === 'walk').duration, is = t => apart(pose(root), pose(pure('walk', ((t % d) + d) % d))), go = (n, up) => { for (let i = 0; i < n; i++) anim.update(1 / 60, {speed: 0, climbing: true, up}); };
    go(30, 2); assert(is(.5) < 1e-4); go(60, 0); assert(is(.5) < 1e-4, 'still'); go(60, -1); assert(is(0) < 1e-4, 'back'); go(30, -1); assert(is(-.25) < 1e-4, 'back through the beginning'); assert.throws(() => go(1, undefined), /ANIMATOR_VALUE/);
  },
  'moments: once each at any frame rate, after the pose, not when cut short'() {
    for (const dt of [1 / 240, 1 / 60, 1 / 7]) { const {root, anim} = mine(), log = []; anim.on('punch', .2, () => log.push(['hit', turn(root.getObjectByName('upperArmR').quaternion, base.getObjectByName('upperArmR').quaternion) > .5])); anim.on('punch', 'end', () => log.push('end')); const p = anim.play('punch', {part: 'upper', end: q => log.push(q === p && !p.playing)}); for (let t = 0; t < 1.2; t += dt) anim.update(dt, {speed: 1}); if (dt > .1) log[0][1] = true; assert.deepEqual(log, [['hit', true], 'end', true], `${dt}: ${JSON.stringify(log)}`); }
    const {anim} = mine(); let hits = 0, steps = 0; anim.on('punch', .2, () => hits++); const off = anim.on('walk', 0, () => steps++); anim.play('punch'); for (let i = 0; i < 6; i++) anim.update(1 / 60, {speed: 1.6}); anim.play('punch'); for (let i = 0; i < 60; i++) anim.update(1 / 60); assert.equal(hits, 1, 'the first blow was cut short by the second'); anim.stop(); steps = 0; const rate = anim.speedOf('walk'); for (let i = 0; i < 600; i++) anim.update(1 / 60, {speed: 1.6}); const want = 10 * 1.6 / (rate * clips.find(c => c.name === 'walk').duration); assert(Math.abs(steps - want) <= 1, `${steps} rounds of ${want}`); off(); steps = 0; anim.update(3); assert.equal(steps, 0);
  },
  'a clip that travels: on the spot in a blend, by anim.motion in a roll, told of otherwise'() {
    const walk = hero.clips.find(c => c.name === 'walk'), far = walk.clone(), d = walk.duration, i = far.tracks.findIndex(t => t.name === 'hips.position'), way = 1.4; { const t = far.tracks[i]; for (let k = 0; k < t.times.length; k++) t.values[k * 3 + 2] += way * t.times[k] / d; }
    const root = hero.make(), anim = new Animator(root, [...hero.clips.filter(c => c !== walk), far, roll], {move}); assert(Math.abs(anim.speedOf('walk') - way / d) < .02, `${anim.speedOf('walk')} of ${way / d}`); let most = 0; for (let k = 0; k < 200; k++) { anim.update(1 / 60, {speed: 1.6}); most = Math.max(most, Math.abs(root.getObjectByName('hips').position.z - hips.z)); } assert(most < .15, `the hips go ${most} away`);
    for (const [dt, more] of [[1 / 240, {}], [1 / 30, {}], [1 / 60, {fade: 0}], [1 / 60, {speed: 1.7}]]) { const {root, anim} = mine(); root.rotation.y = Math.PI / 2; root.scale.setScalar(1.5); anim.update(dt, {speed: 0}); const p = new THREE.Vector3(); anim.play('roll', {motion: true, ...more}); for (let t = 0; t < 1.2; t += dt) { anim.update(dt); p.add(anim.motion); assert(Math.abs(root.getObjectByName('hips').position.z - hips.z) < .1); } assert(p.distanceTo(new THREE.Vector3(3, 0, 0)) < .02, `${p.toArray()}`); }
    const said = quiet(() => { const {anim} = mine(); anim.play('roll'); anim.play('roll'); }); assert(said.length === 1 && /ANIMATOR_TRAVELS: 'roll' goes 2.00/.test(said[0]), said.join()); assert.throws(() => mine().anim.play('punch', {motion: true}), /ANIMATOR_MOTION/);
  },
  'on top of the walk (add), a hold until let go, a loop, the same blow twice'() {
    const {root, anim} = mine(), plain = mine(), step = n => { for (let i = 0; i < n; i++) { anim.update(1 / 60, {speed: 1.6}); plain.anim.update(1 / 60, {speed: 1.6}); } }, off = b => turn(root.getObjectByName(b).quaternion, plain.root.getObjectByName(b).quaternion);
    anim.play('nod', {add: true}); step(18); assert(Math.abs(off('head') - .5) < .03, `${off('head')}`); assert(off('chest') < 1e-6); step(40); assert(off('head') < 1e-6); const p = anim.play('punch', {part: 'rightArm', hold: true}); step(120); assert(p.playing && p.progress === 1); p.stop(.1); step(8); assert(!p.playing && off('upperArmR') < 1e-6);
    const q = anim.play('nod', {loop: true}); step(300); assert(q.playing); anim.stop('nod'); step(20); assert(off('head') < 1e-6); anim.play('punch'); step(10); const at = root.getObjectByName('upperArmR').quaternion.clone(); anim.play('punch'); step(1); assert(root.getObjectByName('upperArmR').quaternion.angleTo(at) < .1, 'a second blow begins where the first one was');
  },
  'a cutscene and a mixer of the game work on it'() {
    const {root, anim} = mine(), camera = new THREE.PerspectiveCamera(); globalThis.document ??= {querySelectorAll: () => [], body: {append() { }}, createElement: () => ({style: {}, append() { }, remove() { }})}; const s = new Cutscene(camera).act(anim.mixer, nod, {fade: .1}, 0); s.play(); const plain = mine(); for (let i = 0; i < 18; i++) { anim.update(1 / 60, {speed: 1.6}); s.update(1 / 60); plain.anim.update(1 / 60, {speed: 1.6}); }
    const head = b => b.getObjectByName('head').quaternion; assert(head(root).angleTo(head(pure('nod', .3))) < .03); for (let i = 0; i < 60; i++) { anim.update(1 / 60); s.update(1 / 60); plain.anim.update(1 / 60); } assert(apart(pose(root), pose(plain.root)) < 1e-5);
  },
  'names as Blender writes them, four legs, a model without bones, one without states'() {
    const list = hero.clips.map(c => { const k = c.clone(); k.name = `Armature|${c.name[0].toUpperCase()}${c.name.slice(1)}`; return k; }); new Animator(hero.make(), list, {move}).update(.1, {speed: 2});
    const root = fox.make(), anim = new Animator(root, fox.clips, {move: {Survey: 0, Walk: 80, Run: 250}}), feet = anim._figure.feet.map(b => b.name); assert.equal(feet.length, 4, feet.join()); const s = [80, 250].map(v => slides(root, anim, v, feet)); 
    const box = new THREE.Group(), door = new THREE.Object3D(); door.name = 'door'; box.add(door); const open = new THREE.AnimationClip('open', 1, [new THREE.VectorKeyframeTrack('door.position', [0, 1], [0, 0, 0, 2, 0, 0])]), d = new Animator(box, [open]); d.play('open', {hold: true}); for (let i = 0; i < 90; i++) d.update(1 / 60); assert.equal(door.position.x, 2); return `fox: ${anim.speedOf('Walk').toFixed(0)} and ${anim.speedOf('Run').toFixed(0)} units/s, feet slide ${s.map(v => (v * 100).toFixed(0) + '%').join(' and ')}`;
  },
  'mistakes are named'() {
    const root = hero.make(), no = (f, code) => assert.throws(f, e => e.code === code && e.message.startsWith(code), code); no(() => new Animator({}, clips), 'ANIMATOR_TARGET'); no(() => new Animator(root, []), 'ANIMATOR_CLIP'); no(() => new Animator(root, clips, {moves: {}}), 'ANIMATOR_SETTING'); no(() => new Animator(root, clips, {move: {Idel: 0}}), 'ANIMATOR_CLIP'); no(() => new Animator(root, clips, {move: ['idle']}), 'ANIMATOR_STATE'); no(() => new Animator(root, clips, {move: {idle: 1, walk: 1}}), 'ANIMATOR_STATE'); no(() => new Animator(root, clips, {states: {a: {clip: 'idle', when: () => 1}}}), 'ANIMATOR_STATE'); no(() => new Animator(root, clips, {states: {a: {when: () => 1}}}), 'ANIMATOR_STATE');
    const {anim} = mine(); no(() => anim.update(.1), 'ANIMATOR_VALUE'); no(() => anim.update(.1, {speed: NaN}), 'ANIMATOR_VALUE'); no(() => anim.update(NaN), 'ANIMATOR_SETTING'); no(() => anim.play('kick'), 'ANIMATOR_CLIP'); no(() => anim.play('punch', {parts: 'upper'}), 'ANIMATOR_SETTING'); no(() => anim.play('punch', {part: 'tail'}), 'ANIMATOR_PART'); no(() => anim.play('nod', {part: 'lower'}), 'ANIMATOR_PART'); no(() => anim.go('swim'), 'ANIMATOR_STATE'); no(() => anim.on('punch', 3, () => { }), 'ANIMATOR_SETTING');
  },
  'its cost beside a plain mixer'() {
    const N = 100, time = f => { let best = Infinity; for (let k = 0; k < 5; k++) { const t = performance.now(); for (let i = 0; i < 60; i++) f(); best = Math.min(best, (performance.now() - t) / 60); } return best; }; const all = Array.from({length: N}, () => mine().anim), mix = Array.from({length: N}, () => { const root = hero.make(), m = new THREE.AnimationMixer(root); for (const n of ['idle', 'walk', 'run']) m.clipAction(hero.clips.find(c => c.name === n)).play().setEffectiveWeight(1 / 3); return m; });
    const a = time(() => { for (const x of all) x.update(1 / 60, {speed: 3}); }), b = time(() => { for (const m of mix) m.update(1 / 60); }); const t = performance.now(); mine(); return `${N} people: ${a.toFixed(2)} ms, mixers with three clips ${b.toFixed(2)} ms; making one more ${(performance.now() - t).toFixed(1)} ms`;
  },
};
let bad = 0; for (const [name, test] of Object.entries(tests)) { try { const said = await test(); console.log(`ok   ${name}${said ? ` (${said})` : ''}`); } catch (e) { bad++; console.log(`FAIL ${name}\n     ${e.code === 'ERR_ASSERTION' ? e.message : e.stack}`); } }
console.log(bad ? `JS_ANIMATOR ${bad} FAILED` : 'JS_ANIMATOR PASS'); process.exit(bad ? 1 : 0);
