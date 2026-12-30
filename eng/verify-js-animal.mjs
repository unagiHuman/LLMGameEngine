// node eng/verify-js-animal.mjs   (Node 24; no GPU, no .NET; some seconds)
// js/engine/animal.js: four-legged models without clips and over clips: which bones are what, gaits, feet that do not slide, ground, resting, eating, looking.
import {registerHooks} from 'node:module'; import fs from 'node:fs'; import assert from 'node:assert/strict';
const root = new URL('../third_party/three/r174/', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: root + 'build/three.module.js', shortCircuit: true} : s.startsWith('three/addons/') ? {url: root + 'examples/jsm/' + s.slice(13), shortCircuit: true} : next(s, c)});
globalThis.self = globalThis; const THREE = await import('three'), {GLTFLoader} = await import('three/addons/loaders/GLTFLoader.js'), {clone} = await import('three/addons/utils/SkeletonUtils.js'), J = '../src/Engine.Js.Game/js/', {Animal} = await import(J + 'animal.js'), {Legs} = await import(J + 'legs.js'), {Character} = await import(J + 'character.js');
const V = (x, y, z) => new THREE.Vector3(x, y, z), P = Math.PI, dt = 1 / 60, below = (a, b, what) => assert.ok(a <= b, `${what}: ${a}, at most ${b}`), above = (a, b, what) => assert.ok(a >= b, `${what}: ${a}, at least ${b}`), near = (a, b, by, what) => assert.ok(Math.abs(a - b) <= by, `${what}: ${a}, wanted ${b} within ${by}`), stops = (code, call, says) => assert.throws(call, e => e.code === code && (!says || e.message.includes(says)) || assert.fail(`wanted ${code} '${says ?? ''}', got ${e.code} ${e.message}`));
const bytes = fs.readFileSync(new URL('../assets/models/fox/Fox.glb', import.meta.url)); globalThis.createImageBitmap ??= async () => ({width: 1, height: 1, close() {}}); globalThis.ProgressEvent ??= class {}; const foxFile = await new GLTFLoader().parseAsync(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length), '');
const fox = () => { const m = clone(foxFile.scene); m.scale.setScalar(.0125); return m; }, at = o => { o.updateWorldMatrix(true, false); return V(0, 0, 0).setFromMatrixPosition(o.matrixWorld); }, box = (x, y, z, w, h, d) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d)); m.position.set(x, y, z); return m; }, group = (...l) => { const g = new THREE.Group(); g.add(...l); g.updateMatrixWorld(true); return g; }, floor = () => box(0, -.5, 0, 400, 1, 400);

/** A beast of bones: size (height of the hips), names or not, how its trunk hangs together, which way it looks. */
function beast({h = 1, names = true, tree = 'hips', face = 0, spine = 2, scapula = true, bent = true, tail = 2} = {}) {
  const m = new THREE.Group(), spots = new Map(); let n = 0; const bone = (name, up, x, y, z) => { const b = new THREE.Bone(); b.name = names ? name : `bone${n}`; n++; const p = V(x, y, z).multiplyScalar(h).applyAxisAngle(V(0, 1, 0), face); spots.set(b, p); b.position.copy(p); if (up) { b.position.sub(spots.get(up)); up.add(b); } else m.add(b); return b; };
  let hips, chest; const between = (from, to, a, b) => { let up = from; for (let i = 1; i <= spine; i++) up = bone('back' + i, up, 0, 1, a + (b - a) * i / (spine + 1)); return bone(to, up, 0, 1, b); };
  if (tree === 'hips') { hips = bone('pelvis', null, 0, 1, -.5); chest = between(hips, 'chest', -.5, .4); } else if (tree === 'chest') { chest = bone('chest', null, 0, 1, .4); hips = between(chest, 'pelvis', .4, -.5); } else if (tree === 'middle') { const c = bone('cog', null, 0, 1, 0); hips = bone('pelvis', c, 0, 1, -.5); chest = between(c, 'chest', 0, .4); } else hips = chest = bone('trunk', null, 0, 1, 0);
  const neck = bone('neck', chest, 0, 1.15, .6), neck2 = bone('neck2', neck, 0, 1.4, .72), head = bone('head', neck2, 0, 1.6, .8); bone('nose', head, 0, 1.52, 1.1); let t = hips; for (let i = 0; i < tail; i++) t = bone('tail' + i, t, 0, 1 - .12 * i, -.7 - .1 * i); const k = bent ? 1 : .02;
  for (const s of [1, -1]) { const N = s > 0 ? 'L' : 'R'; let up = scapula ? bone('scapula' + N, chest, s * .12, 1, .36) : chest; up = bone('upperarm' + N, up, s * .13, .82, .4 + .06 * k); up = bone('forearm' + N, up, s * .13, .6, .4 - .1 * k); up = bone('cannon' + N, up, s * .12, .32, .4); bone('hoof' + N, up, s * .12, .05, .41); up = bone('thigh' + N, hips, s * .1, .93, -.5); up = bone('shin' + N, up, s * .13, .68, -.5 + .14 * k); up = bone('hock' + N, up, s * .12, .4, -.5 - .12 * k); bone('hoofBack' + N, up, s * .12, .05, -.5); }
  return m;
}
const go = (v, i, from = 20) => { const k = Math.max(0, i - from), n = Math.min(k, 50); return v * dt * (n * n / 100 + Math.max(0, k - 50)); };
/** Moves it and tells how the feet did: slip of a foot that stands, distance of a foot from its place, jumps of turns. */
function run(a, frames, path, options) {
  const out = {slip: 0, miss: 0, jerk: 0, who: '', least: 9, air: 0, gaits: [], beats: [[], [], [], []], high: 0, low: 9}, last = [], was = new Map(), rate = new Map(), aired = [], size = () => a.reach * a.size;
  for (let i = 0; i < frames; i++) {
    const [x, y, z, yaw = 0] = path(i); a.object.position.set(x, y, z); a.object.rotation.y = yaw; a.update(dt, options?.(i)); let on = 0; const g = a.values.gait; if (out.gaits.at(-1) !== g) out.gaits.push(g);
    a.legs.forEach((l, k) => { const f = a.steps.feet[k], p = at(l.bones.at(-1)); assert.ok(Number.isFinite(p.x + p.y + p.z), `${l.name} at ${i}`); const h = (l.home.y - a.floor) * a.size, miss = p.distanceTo(V(f.foot.x, f.foot.y + h, f.foot.z)); if (!f.air) { on++; if (Math.abs(l.pitch) < .01) { if (last[k]) out.slip = Math.max(out.slip, p.distanceTo(last[k]) / size()); last[k] = p; if (f.n.y > .999) out.miss = Math.max(out.miss, miss / size()); } else last[k] = null; if (aired[k]) out.beats[k].push(i); } else last[k] = null; aired[k] = f.air; }); out.least = Math.min(out.least, on); if (!on) out.air++;
    for (const {bone} of a.own) { const q = bone.getWorldQuaternion(new THREE.Quaternion()), w = was.get(bone); assert.ok(Number.isFinite(q.x), `${bone.name} at ${i}`); if (w) { const d = w.angleTo(q) * 180 / P, b = rate.get(bone) ?? d; if (i > 5 && Math.abs(d - b) > out.jerk) { out.jerk = Math.abs(d - b); out.who = `${bone.name} at ${i}`; } rate.set(bone, d); } was.set(bone, q); }
    const y2 = at(a._trunk.bone).y; if (i > frames / 2) { out.high = Math.max(out.high, y2); out.low = Math.min(out.low, y2); }
  } return out;
}
const say = (what, o) => console.log(`     ${what}: slides ${(o.slip * 100).toFixed(1)} % of a leg a frame, ${(o.miss * 100).toFixed(1)} % from its place, greatest change of a turn ${o.jerk.toFixed(1)}° (${o.who}), in the air ${o.air}, ${o.gaits.join(' ')}`);
/** When in a round each foot comes down, back left at 0. */
const beat = (o, rate) => { const T = 60 / rate, base = o.beats[2].at(-3); return o.beats.map(b => { const n = b.map(x => (x - base) / T).filter(x => x > -.03 && x < .97).at(0); return n; }); };

const tests = {
  'which bones are what: fox, and beasts with and without names'() {
    const f = new Animal(fox()); assert.deepEqual(f.names, {hips: 'b_Hip_01', chest: 'b_Spine02_03', spine: ['b_Spine01_02'], neck: ['b_Neck_04'], head: 'b_Head_05', tail: ['b_Tail01_012', 'b_Tail02_013', 'b_Tail03_014'], feet: ['b_LeftHand_011', 'b_RightHand_08', 'b_LeftFoot02_018', 'b_RightFoot02_022']});
    for (const tree of ['hips', 'chest', 'middle', 'one']) for (const face of [0, P / 2, P, .6]) for (const names of [true, false]) { const m = beast({tree, face, names}), a = new Animal(m), other = beast({tree, face}), list = []; other.traverse(b => list.push(b)); const real = []; m.traverse(b => real.push(b)); const plain = n => list[real.findIndex(b => b.name === n)]?.name, what = `${tree} ${face} ${names}`; assert.deepEqual(a.names.feet.map(plain), ['hoofL', 'hoofR', 'hoofBackL', 'hoofBackR'], what); assert.equal(plain(a.names.head), names ? 'head' : 'nose', what); assert.deepEqual(a.names.tail.map(plain), ['tail0', 'tail1'], what); near(a.face, face, 1e-3, 'looks that way'); }
    const l = new Legs(fox()); assert.equal(l.legs.length, 4, 'Legs, too, sees two legs in front where they share a back');
  },
  'a dog of groups and boxes, as one writes it by hand; no names'() {
    const group2 = (up, x, y, z) => { const g = new THREE.Group(); g.position.set(x, y, z); up.add(g); return g; }, part = (up, w, h, d, x = 0, y = 0, z = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d)); m.position.set(x, y, z); up.add(m); return m; };
    const make = (ankles = true) => { const dog = new THREE.Group(), body = group2(dog, 0, .55, 0); part(body, .22, .24, .7); const neck = group2(body, 0, .08, .34); part(neck, .12, .2, .14, 0, .08, .04); const head = group2(neck, 0, .2, .08); part(head, .16, .16, .2, 0, .04, .04); part(head, .08, .07, .14, 0, 0, .2); part(head, .04, .1, .02, .06, .15, 0); part(head, .04, .1, .02, -.06, .15, 0); const tail = group2(body, 0, .08, -.36); part(tail, .04, .04, .3, 0, .04, -.14);
      for (const z of [.27, -.27]) for (const s of [1, -1]) { const hip = group2(body, s * .09, -.05, z); part(hip, .07, .26, .09, 0, -.12, 0); const knee = group2(hip, 0, -.24, 0); part(knee, .05, .24, .06, 0, -.11, 0); if (!ankles) continue; const foot = group2(knee, 0, -.22, 0); part(foot, .06, .05, .1, 0, -.015, .02); } return {dog, head, tail, neck}; };
    const {dog, head, tail, neck} = make(), a = new Animal(dog, {level: group(floor())}); assert.equal(a._head.bone, head, 'the head'); assert.deepEqual(a._neck.map(r => r.bone), [neck, head]); assert.equal(a.tail[0].r.bone, tail, 'the tail'); near(a.floor, 0, .03, 'the soles'); const o = run(a, 300, i => [0, 0, go(1.8, i)]); say('dog', o); below(o.miss, .02, 'from its place'); below(o.jerk, 32, o.who); a.rest('sit'); run(a, 160, () => [0, 0, go(1.8, 300)]); a.rest(); a.eat(); run(a, 200, () => [0, 0, go(1.8, 300)]); stops('ANIMAL_MODEL', () => new Animal(make(false).dog), 'ankle');
  },
  'joints give the way they are built'() { for (const bent of [true, false]) { const a = new Animal(beast({bent})); assert.deepEqual(a.legs[0].sign.slice(1), [1, -1, 1], 'shoulder, elbow, wrist'); assert.deepEqual(a.legs[2].sign.slice(1), [1, -1], 'knee, hock'); } assert.deepEqual(new Animal(beast({scapula: false, bent: false})).legs[0].sign.slice(1), [-1, 1], 'elbow, wrist'); },
  'at rest it stands as it was built'() { for (const make of [fox, beast]) { const m = make(), a0 = m.clone(), a = new Animal(m, {lively: 0}); a.update(dt); for (const {bone} of a.own) { const b = a0.getObjectByName(bone.name); below(at(bone).distanceTo(at(b)) / a.reach / a.size, .02, bone.name); } } },
  'walk, trot, gallop by the speed for the size, feet do not slide'() {
    for (const [name, make, unit] of [['fox', fox, 1], ['beast', beast, 1], ['mouse', () => beast({h: .05}), 1], ['elephant', () => beast({h: 2.6}), 1]]) for (const [F, gait] of [[.38, 'walk'], [1.05, 'trot'], [2.4, 'gallop']]) { const a = new Animal(make(), {level: group(floor())}); a.update(0); const v = F * Math.sqrt(9.81 * a.reach * a.size), o = run(a, 360, i => [0, 0, go(v, i)]); say(`${name} ${v.toFixed(1)} m/s`, o); assert.equal(o.gaits.at(-1), gait, name); below(o.slip, gait === 'gallop' ? .06 : .02, 'slides'); below(o.miss, gait === 'gallop' ? .14 : .03, 'from its place'); below(o.jerk, (gait === 'walk' ? 14 : gait === 'trot' ? 26 : 45) * Math.max(1, Math.sqrt(.45 / (a.reach * a.size))), o.who); } // small ones make more steps a second
  },
  'the order of the feet'() { const of = (F, options) => { const a = new Animal(fox(), options); a.update(0); const v = F * Math.sqrt(9.81 * a.reach * a.size), o = run(a, 600, i => [0, 0, go(v, i)]); return beat(o, a.steps.rate); }, is = (b, want, what) => b.forEach((x, i) => { const d = x - want[i]; below(Math.abs(d - Math.round(d)), .09, `${what} foot ${i} (${b.map(y => y?.toFixed(2))})`); }); is(of(.4), [.25, .75, 0, .5], 'walk'); is(of(1.1), [.5, 0, 0, .5], 'trot'); is(of(2.4), [.44, .6, 0, .14], 'gallop'); },
  'from a stand to a gallop and back to a stand'() { const a = new Animal(fox(), {level: group(floor())}); let z = 0; const o = run(a, 700, i => { const v = i < 30 ? 0 : i < 330 ? (i - 30) / 50 : i < 480 ? 6 : Math.max(0, 6 - (i - 480) / 15); z += v * dt; return [0, 0, z]; }); say('fox', o); assert.deepEqual(o.gaits, ['stand', 'walk', 'trot', 'gallop', 'trot', 'walk', 'stand']); below(o.jerk, 45, o.who); a.legs.forEach((l, i) => { const f = a.steps.feet[i]; below(Math.hypot(f.at.x - f.home.x, f.at.z - f.home.z) / a.reach / a.size, .2, 'stands over its feet again'); assert.ok(!f.air); }); },
  'turning, on the spot and at a trot; backwards'() { for (const path of [i => [0, 0, 0, Math.max(0, i - 20) * .03], i => { const a = Math.max(0, i - 20) * .025; return [2 * Math.cos(a) - 2, 0, 2 * Math.sin(a), -a]; }, i => [0, 0, -go(.7, i)]]) { const o = run(new Animal(fox(), {level: group(floor())}), 300, path); say('fox', o); below(o.slip, .06, 'slides'); below(o.jerk, 30, o.who); } },
  'uphill, over steps and stones: feet on the ground, the body goes with it'() {
    const hill = group(floor()); hill.children[0].rotation.x = -.3; hill.updateMatrixWorld(true); const a = new Animal(fox(), {level: hill}), up = z => z * Math.tan(.3) + .5 / Math.cos(.3) - .5, o = run(a, 240, i => { const z = go(1, i); return [0, up(z), z]; }); near(a._pitch, -.3, .05, 'tilted'); a.legs.forEach((l, i) => { const f = a.steps.feet[i]; if (!f.air) near(f.at.y, up(f.at.z), .02, 'on the slope'); }); below(o.slip, .03, 'slides');
    const stones = group(floor(), ...Array.from({length: 60}, (_, i) => box(Math.sin(i * 7.3) * .8, .04, i * .2, .5, .08 + .16 * (i * .618 % 1), .5))), b = new Animal(fox(), {level: stones}), s = run(b, 420, i => [0, 0, go(1, i)]); say('stones', s); below(s.miss, .12, 'from its place on stones'); below(s.jerk, 32, s.who);
  },
  'a floor that moves takes it along'() { const raft = group(box(0, -.5, 0, 6, 1, 6)), a = new Animal(fox(), {level: raft}); run(a, 160, i => { raft.position.x = i * .03; raft.updateMatrixWorld(true); return [i * .03, 0, 0]; }); assert.equal(a.values.gait, 'stand'); assert.ok(a.steps.feet.every(f => !f.air)); },
  'eating: the mouth comes to the ground, or to a thing; and up again'() {
    const mouth = a => a.object.localToWorld(a.tip.clone().applyQuaternion(a._head.q.clone().multiply(a._head.q0.clone().invert())).add(a._head.p).applyQuaternion(a._frame)); for (const make of [fox, beast, () => beast({h: 2, face: 1})]) { const a = new Animal(make(), {level: group(floor()), lively: 0}); a.update(dt); const high = mouth(a).y; a.eat(); const o = run(a, 240, () => [0, 0, 0]); below(Math.abs(mouth(a).y) / a.reach / a.size, .06, 'at the ground'); below(o.jerk, 6, o.who); below(o.slip, .002, 'the feet stay'); const down = mouth(a).applyMatrix4(a.object.matrixWorld.clone().invert()).applyQuaternion(a._back); above(down.z, a.legs[0].home.z * .9, 'before the feet'); a.eat(false); run(a, 200, () => [0, 0, 0]); near(mouth(a).y, high, .02 * a.reach * a.size, 'up again'); a.eat(V(.3, high * .5, 5)); run(a, 240, () => [0, 0, 0]); near(mouth(a).y, high * .5, .06 * a.reach * a.size, 'at the trough'); a.eat(); run(a, 60, i => [0, 0, i * .08 * a.reach * a.size]); above(mouth(a).y, .6 * high, 'not while it runs'); }
  },
  'looking'() { for (const make of [fox, beast]) for (const p of [V(3, 1, 2), V(-2, .4, 3), V(0, 2.5, 4)]) { const a = new Animal(make(), {lively: 0}); a.look(p); const o = run(a, 160, () => [0, 0, 0]), h = a._head, is = V(0, 0, 1).applyQuaternion(h.q.clone().multiply(h.q0.clone().invert())), want = p.clone().sub(at(h.bone)).normalize(); below(is.angleTo(want), .35, 'towards it'); below(o.jerk, 4, o.who); a.look(null); run(a, 160, () => [0, 0, 0]); near(V(0, 0, 1).applyQuaternion(h.q.clone().multiply(h.q0.clone().invert())).z, 1, .02, 'to the front again'); } },
  'sitting and lying, and up when it goes'() { for (const make of [fox, beast]) { const a = new Animal(make(), {level: group(floor()), lively: 0}); a.update(dt); const L = a.reach * a.size, hips = () => at(a.legs[2].bones[0]).y, chest = () => at(a.legs[0].bones[0]).y, h = hips(), c = chest(); a.rest('sit'); let o = run(a, 200, () => [0, 0, 0]); below(hips(), h - .5 * L, 'hips down'); above(chest(), c - .2 * L, 'chest up'); below(o.jerk, 8, o.who); a.rest('lie'); o = run(a, 220, () => [0, 0, 0]); below(chest(), c - .5 * L, 'down in front'); above(Math.min(hips(), chest()), .05 * L, 'not into the ground'); below(o.jerk, 8, o.who); run(a, 200, i => [0, 0, go(.8, i)]); above(hips(), h - .2 * L, 'up again'); } },
  'a jump: the legs gather and reach, and it gives way as it lands'() { const a = new Animal(fox(), {level: group(floor())}); let y = 0, up = 0; const o = run(a, 260, i => { if (i === 120) up = 3; if (i >= 120) { up -= 9.81 * dt; y = Math.max(0, y + up * dt); if (y === 0) up = 0; } return [0, y, go(3, i)]; }, () => ({grounded: y === 0, up})); say('jump', o); assert.ok(o.gaits.includes('air')); below(o.jerk, 45, o.who); },
  'over clips: the feet of the clip come to the ground, nothing adds up'() {
    const step = group(floor(), box(.6, .05, 0, 1, .1, 4)), m = fox(), a = new Animal(m, {level: step, walk: false}), mixer = new THREE.AnimationMixer(m), flat = fox(), other = new THREE.AnimationMixer(flat); for (const x of [mixer, other]) x.clipAction(foxFile.animations[1]).play(); let most = 0;
    for (let i = 0; i < 300; i++) { mixer.update(dt); a.update(dt); other.update(dt); if (i > 40) a.legs.forEach((l, k) => { const p = at(l.bones.at(-1)), q = at(flat.getObjectByName(l.bones.at(-1).name)), on = p.x > .1; most = Math.max(most, Math.abs(p.y - q.y - (on ? .1 : 0))); }); } below(most, .035, 'as high over the ground as in the clip');
    const plain = fox(), p = new Animal(plain, {level: group(floor()), walk: false, lively: 0}), mx = new THREE.AnimationMixer(plain); mx.clipAction(foxFile.animations[1]).play(); other.setTime(0); for (let i = 0; i < 200; i++) { mx.update(dt); p.update(dt); other.update(dt); } for (const l of p.legs) below(at(l.bones.at(-1)).distanceTo(at(flat.getObjectByName(l.bones.at(-1).name))), .01, 'on a flat floor the clip itself');
  },
  'over clips: eating, sitting, looking'() { const m = fox(), a = new Animal(m, {level: group(floor()), walk: false, lively: 0}), mixer = new THREE.AnimationMixer(m); mixer.clipAction(foxFile.animations[0]).play(); a.update(0); const L = a.reach * a.size, step = n => { for (let i = 0; i < n; i++) { mixer.update(dt); a.update(dt); } }; step(30); const h = at(a.legs[2].bones[0]).y, y = at(a._head.bone).y; a.eat(); step(200); below(at(a._head.bone).y, y - .4 * L, 'head down'); a.eat(false); a.rest('sit'); step(200); below(at(a.legs[2].bones[0]).y, h - .4 * L, 'sits'); a.rest(); step(200); near(at(a.legs[2].bones[0]).y, h, .1 * L, 'up'); },
  'with a Character'() { const m = fox(), h = new Character(m, {level: group(floor(), box(0, .1, 3, 4, .2, 2)), height: 1, radius: .3}), a = new Animal(h); let high = 0; for (let i = 0; i < 240; i++) { h.update(dt, {x: 0, z: 1}); a.update(dt); high = Math.max(high, h.position.y); } above(high, .19, 'up on the box'); above(a.values.speed, 1, 'it moves'); },
  'load passes from shoulder to shoulder, the head stays directed along the path'() {
    const a = new Animal(beast(), {lively: 0}), x = [], y = [], roll = [], face = [];
    for (let i = 0; i < 300; i++) {
      a.object.position.z = go(1.2, i); a.update(dt);
      if (i < 120) continue;
      const [fl, fr, bl, br] = a.legs.map(l => at(l.bones[0]));
      x.push((fl.x + fr.x) / 2); y.push((bl.y + br.y) / 2);
      roll.push((bl.y - br.y) / bl.distanceTo(br));
      face.push(V(0, 0, 1).applyQuaternion(a._head.q).x);
    }
    const range = l => Math.max(...l) - Math.min(...l);
    above(range(x), .04, 'chest shifts'); above(range(y), .015, 'pelvis rises');
    above(range(roll), .07, 'pelvis rolls'); below(range(face), .1, 'steady gaze');
  },
  'gallop keeps the feet separated and the long neck balanced'() {
    for (const make of [beast, fox]) {
      const a = new Animal(make(), {lively: 0}), extent = [], neck = [];
      for (let i = 0; i < 360; i++) {
        a.object.position.z = go(6, i); a.update(dt);
        if (i < 120) continue;
        const z = a.legs.map(l => at(l.bones.at(-1)).z);
        extent.push(Math.max(...z) - Math.min(...z));
        neck.push(at(a._head.bone).z - at(a._chest.bone).z);
      }
      const L = a.reach * a.size;
      above(Math.min(...extent), .32 * L, 'gather'); above(Math.max(...extent), 1.9 * L, 'extension');
      below(Math.max(...neck) - Math.min(...neck), .2 * L, 'neck travel');
    }
  },
  'a pivot leads with the head, in either direction'() {
    for (const sign of [-1, 1]) {
      const a = new Animal(beast(), {lively: 0}); a.update(dt);
      for (let i = 0; i < 4; i++) { a.object.rotation.y += sign * .03; a.update(dt); }
      const turn = r => sign * V(0, 0, 1).applyQuaternion(r.q).x;
      above(turn(a._head), turn(a._neck[0]) + .12, 'head leads');
      above(turn(a._neck[0]), turn(a._chest) + .02, 'neck leads');
      above(turn(a._chest), turn(a._trunk) + .03, 'chest leads hips');
    }
  },
  'braces before a slow first step, brakes and collects after a hard stop'() {
    const a = new Animal(beast(), {lively: 0}); a.update(dt);
    const start = at(a._trunk.bone);
    for (let i = 0; i < 4; i++) { a.object.position.z += .005; a.update(dt); }
    assert.ok(a.feet.every(f => !f.air));
    below(at(a._trunk.bone).z - a.object.position.z, start.z - .001, 'weight behind the first step');
    for (const frames of [128, 135, 142, 149]) {
      const b = new Animal(fox(), {lively: 0}); b.update(dt);
      const center = () => (at(b._trunk.bone).z + at(b._chest.bone).z) / 2 - b.object.position.z;
      const rest = center();
      for (let i = 0; i < frames; i++) { b.object.position.z += 6 * dt; b.update(dt); }
      let ahead = 0;
      for (let i = 0; i < 125; i++) { b.update(dt); ahead = Math.max(ahead, center() - rest); }
      above(ahead, .02, 'body catches up');
      for (const f of b.steps.feet) { assert.ok(!f.air); below(f.at.distanceTo(f.home), .08 * b.size * b.reach, 'collected'); }
    }
  },
  'kneeling, folding the wrist, resting on the haunches and rising in sequence'() {
    for (const make of [beast, fox]) {
      const a = new Animal(make(), {lively: 0}); a.update(dt);
      const L = a.reach * a.size, wrist = make === beast;
      const high = () => [0, 2].map(i => at(a.legs[i].bones[0]).y);
      const [first, second] = wrist ? [0, 1] : [1, 0];
      const from = high();
      const advance = n => { for (let i = 0; i < n; i++) a.update(dt); };
      a.rest('lie'); advance(22);
      above(from[first] - high()[first], .13 * L, 'first pair folds');
      below(from[second] - high()[second], .09 * L, 'second pair braces');
      advance(140);
      const down = high(), leg = a.legs[0].bones;
      for (const l of a.legs) for (const b of l.bones) above(at(b).y, -.01 * L, b.name);
      if (wrist) {
        below(at(leg.at(-2)).y, .15 * L, 'wrist close to ground');
        above(at(leg.at(-2)).z - at(leg.at(-1)).z, .2 * L, 'hoof folded back');
        above(at(a.legs[2].bones[1]).x, .2 * L, 'hind leg out to the side');
      }
      for (const k of a.tail) above(at(k.r.bone).y, 0, 'tail above ground');
      a.rest(); advance(22);
      above(high()[second] - down[second], .13 * L, 'second pair rises first');
      below(high()[first] - down[first], .09 * L, 'first pair still folded');
      advance(140);
      near(high()[0], from[0], .02 * L, 'chest up'); near(high()[1], from[1], .02 * L, 'hips up');
    }
  },
  'ascending and descending six steps, then resting on a moving floor'() {
    for (const direction of [1, -1]) {
      const steps = Array.from({length: 6}, (_, i) => box(0, .04 * (i + 1), 1.2 + i * .4, 2, .08 * (i + 1), .4));
      const level = group(floor(), ...steps, box(0, .24, 6.2, 2, .48, 5.6));
      const a = new Animal(fox(), {level});
      const o = run(a, 370, i => {
        const z = direction > 0 ? go(1, i) : 5.45 - go(1, i);
        return [0, .48 * Math.min(1, Math.max(0, (z - .8) / 2.4)), z, direction > 0 ? 0 : P];
      });
      below(o.slip, .02, 'slides on the stairs'); below(o.jerk, 32, o.who);
      for (const f of a.steps.feet) near(f.at.y, direction > 0 ? .48 : 0, .002, 'last tread');
    }
    const level = group(floor()), a = new Animal(fox(), {level});
    a.rest('lie'); run(a, 150, () => [0, 0, 0]);
    const planted = a.steps.feet.map(f => f.at.clone());
    run(a, 120, i => {
      level.position.x = i * .01; level.updateMatrixWorld(true);
      return [level.position.x + i * .0001, 0, 0];
    });
    a.steps.feet.forEach((f, i) => near(f.at.x - level.position.x, planted[i].x, 1e-6, 'resting paw'));
  },
  'ear motion is optional, and disabled over a clip'() {
    for (const options of [{}, {walk: false}, {lively: 0}]) {
      const m = beast(), ear = new THREE.Bone(); ear.name = 'earL'; ear.position.set(.05, .1, 0);
      m.getObjectByName('head').add(ear);
      const a = new Animal(m, options), q = ear.quaternion.clone(); let most = 0;
      for (let i = 0; i < 320; i++) { a.update(dt); most = Math.max(most, ear.quaternion.angleTo(q)); }
      if (options.walk === false || options.lively === 0) assert.equal(most, 0);
      else { above(most, .2, 'flick'); below(most, .5, 'no accumulation'); }
    }
  },
  'disabled gait thresholds and food callbacks keep a finite pose'() {
    const a = new Animal(beast(), {trot: Infinity, gallop: Infinity, lively: 0});
    a.update(dt); a.eat(() => V(0, 0, 2)); run(a, 210, () => [0, 0, 0]);
    above(at(a._chest.bone).y, .64, 'uses the neck');
    a.eat(false); run(a, 200, i => [0, 0, go(3, i)]);
    assert.equal(a.values.gait, 'walk');
  },
  'mistakes are named'() { stops('ANIMAL_MODEL', () => new Animal(null)); stops('ANIMAL_MODEL', () => new Animal(new THREE.Group())); stops('ANIMAL_SETTING', () => new Animal(fox(), {gait: 1}), 'trot'); stops('ANIMAL_LEVEL', () => new Animal(fox(), {level: 1})); stops('ANIMAL_MODEL', () => new Animal(fox(), {feet: ['b_LeftHand_011', 'b_RightHand_08']}), 'four'); stops('ANIMAL_MODEL', () => new Animal(fox(), {head: 'skull'}), 'b_Head_05'); const a = new Animal(fox()); stops('ANIMAL_TARGET', () => a.look(5)); stops('ANIMAL_SETTING', () => a.rest('sleep'), 'lie'); stops('ANIMAL_SETTING', () => a.update('x')); stops('ANIMAL_MODEL', () => new Animal(fox(), {head: null}).eat(), 'head'); },
  'the same twice, and what it costs'() { const once = () => { const a = new Animal(fox(), {level: group(floor())}); run(a, 120, i => [0, 0, go(2, i)]); return a.own.flatMap(o => at(o.bone).toArray()).join(); }; assert.equal(once(), once()); const level = group(floor()), all = Array.from({length: 100}, () => new Animal(fox(), {level})); let ms = Infinity; for (let r = 0; r < 6; r++) { const s = performance.now(); for (let i = 0; i < 20; i++) for (const [k, a] of all.entries()) { a.object.position.set(k, 0, a.object.position.z + 2 * dt); a.update(dt); } ms = Math.min(ms, (performance.now() - s) / 20); } console.log(`     ${ms.toFixed(2)} ms a frame for 100 foxes at a trot`); below(ms, 12, 'ms'); },
};
let failed = 0; const only = process.argv[2]; for (const [name, test] of Object.entries(tests)) { if (only && !name.includes(only)) continue; try { test(); console.log(`ok   ${name}`); } catch (e) { failed++; console.log(`FAIL ${name}\n     ${e.message.split('\n').slice(0, 5).join(' ')}\n     ${e.stack.split('\n').filter(l => l.includes('.mjs') || l.includes('/js/')).slice(0, 3).join('\n     ')}`); } }
console.log(failed ? `JS_ANIMAL FAIL ${failed}` : 'JS_ANIMAL PASS'); process.exit(failed ? 1 : 0);
