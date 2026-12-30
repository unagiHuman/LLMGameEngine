// node eng/verify-js-bounce.mjs   (Node 24; no GPU, no .NET; some seconds)
// js/engine/bounce.js: how much light there is against what is known by thought, walls, doors, lamps, the grid that follows the camera, mistakes. How it looks: the page bounce.
import {registerHooks} from 'node:module'; import {spawnSync} from 'node:child_process'; import {fileURLToPath} from 'node:url'; import assert from 'node:assert/strict'; import {Worker as Thread} from 'node:worker_threads';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href; registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const T = await import('three'), {Bounce} = await import('../src/Engine.Js.Game/js/bounce.js'), code = (c, f) => assert.throws(f, e => e.code === c && e.message.startsWith(c), c), camera = new T.PerspectiveCamera(), PI = Math.PI;
const fake = (paint = [1, 1, 1, 1]) => ({isWebGLRenderer: true, shadowMap: {enabled: true, autoUpdate: true}, autoClear: true, toneMapping: 0, xr: {enabled: false}, getRenderTarget: () => null, getActiveCubeFace: () => 0, getActiveMipmapLevel: () => 0, setRenderTarget() { }, render() { }, coordinateSystem: 2000, readRenderTargetPixels(t, x, y, w, h, out) { for (let i = 0; i < out.length; i++) out[i] = paint[i % 4]; }});
const M = (color, more) => new T.MeshStandardMaterial({color, ...more}), put = (s, g, m, x = 0, y = 0, z = 0) => { const o = new T.Mesh(g, m); o.position.set(x, y, z); o.castShadow = true; s.add(o); return o; }, box = (w, h, d) => new T.BoxGeometry(w, h, d), grey = v => M(new T.Color(v, v, v));
/** Irradiance at a place, as a surface there gets it. */
const at = (b, p, n) => { const s = b._solve; s.around(...p, ...n); return [s.r, s.g, s.z]; }, near = (a, b, part, what = '') => assert.ok(Math.abs(a - b) <= Math.abs(b) * part, `${what} ${a} is not ${b} +- ${part * 100}%`);
const on = (b, n, eye = camera) => { for (let i = 0; i < n; i++) b.update(eye); return b; }, rest = b => { for (let i = 0; i < 20000 && b.busy; i++) b.update(camera); assert.ok(!b.busy, 'it comes to rest'); return b; };
const tests = {
  'C# is that of the JavaScript'() { const r = spawnSync(process.execPath, [fileURLToPath(new URL('make-bounce-cs.mjs', import.meta.url)), '--check'], {encoding: 'utf8'}); assert.equal(r.status, 0, r.stdout); },
  'a closed room that glows: glow / (1 - colour), wherever you stand'() { const s = new T.Scene(); put(s, box(4, 4, 4), M(new T.Color(.5, .5, .5), {side: T.BackSide, emissive: 0xffffff, emissiveIntensity: .2})); const b = rest(new Bounce(fake(), s, {spacing: 1, budget: 400}).update(camera)); for (const [p, n] of [[[0, 0, 0], [0, 1, 0]], [[1.9, 0, .5], [-1, 0, 0]], [[-1, -1.9, 1], [0, 1, 0]]]) near(at(b, p, n)[0], PI * .2 / .5, .04, `at ${p}`); },
  'under an open sky a floor has the light three.js gives it'() { const s = new T.Scene(); s.add(new T.HemisphereLight(0x8080ff, 0x404040, 2), new T.AmbientLight(0xffffff, .3)); put(s, box(6, .2, 6), grey(0), 0, -.1, 0); const b = on(new Bounce(fake(), s, {spacing: 1}), 1), sky = new T.Color(0x8080ff); near(at(b, [0, 0, 0], [0, 1, 0])[0], sky.r * 2 + .3, .03, 'red'); near(at(b, [0, 0, 0], [0, 1, 0])[2], sky.b * 2 + .3, .03, 'blue'); },
  'a red wall reddens a white floor, and more near it'() { const s = new T.Scene(), sun = new T.DirectionalLight(0xffffff, 3); sun.position.set(3, 3, 0); s.add(sun); put(s, box(8, .2, 8), grey(.8), 0, -.1, 0); put(s, box(.2, 4, 8), M(0xff0000), -3, 2, 0); const b = on(new Bounce(fake(), s, {spacing: .5}), 1), a = at(b, [-2.5, 0, 0], [0, 1, 0]), c = at(b, [2.5, 0, 0], [0, 1, 0]); assert.ok(a[0] > 5 * a[1] && a[0] > 3 * c[0], `${a} ${c}`); },
  'the sun on a floor: what the ceiling gets back'() { const s = new T.Scene(), sun = new T.DirectionalLight(0xffffff, 2); sun.position.set(0, 1, 0); s.add(sun); put(s, box(60, .2, 60), grey(.5), 0, -.1, 0); const b = on(new Bounce(fake(), s, {spacing: 1.5}), 1); near(at(b, [0, 1, 0], [0, -1, 0])[0], 2 * .5, .06); },
  'a lamp falls off as in three.js, and only where its cone is'() { const s = new T.Scene(), l = new T.SpotLight(0xffffff, 50, 20, .5, .2, 2); l.position.set(0, 4, 0); l.castShadow = true; s.add(l, l.target); put(s, box(8, .2, 8), grey(1), 0, -.1, 0); const b = on(new Bounce(fake(), s, {spacing: 1}), 1), q = b._solve; q.trace(0, 2, 0, 0, -1, 0, 100, false); q.shade(0, 2, 0, 0, -1, 0); near(q.r * PI / .95, 50 / 16 * (1 - (4 / 20) ** 4) ** 2, .01); q.trace(3.5, 2, 0, 0, -1, 0, 100, false); q.shade(3.5, 2, 0, 0, -1, 0); assert.ok(q.r < .01, `${q.r}`); },
  'light does not come through a wall'() { const s = new T.Scene(), l = new T.PointLight(0xffffff, 30); l.position.set(-2, 1.5, 0); l.castShadow = true; s.add(l); for (const [w, h, d, x, y, z] of [[8.2, .1, 4.2, 0, -.05, 0], [8.2, .1, 4.2, 0, 3.05, 0], [8.2, 3, .1, 0, 1.5, -2.05], [8.2, 3, .1, 0, 1.5, 2.05], [.1, 3, 4, -4.05, 1.5, 0], [.1, 3, 4, 4.05, 1.5, 0], [.1, 3, 4, 0, 1.5, 0]]) put(s, box(w, h, d), grey(.8), x, y, z); const b = rest(new Bounce(fake(), s, {budget: 3000}).update(camera)), a = at(b, [-.06, 1.5, 0], [-1, 0, 0])[0], c = at(b, [.06, 1.5, 0], [1, 0, 0])[0], d = at(b, [2, 0, 1], [0, 1, 0])[0]; assert.ok(c < a * .01 && d < a * .01, `lit ${a}, behind ${c} ${d}`); },
  'a door that shuts counts when it has rested; a ball in the air never does'() { const s = new T.Scene(); s.add(new T.AmbientLight(0xffffff, 1)); for (const [w, h, d, x, y, z] of [[4, .2, 4, 0, -.1, 0], [4, .2, 4, 0, 3.1, 0], [4, 3, .2, 0, 1.5, -2], [.2, 3, 4, -2, 1.5, 0], [.2, 3, 4, 2, 1.5, 0]]) put(s, box(w, h, d), grey(.3), x, y, z); const door = put(s, box(4, 3, .2), grey(.3), 0, 1.5, 9), ball = put(s, box(.5, .5, .5), grey(.3), 0, 1, 0), b = on(new Bounce(fake(), s, {spacing: .6, budget: 3000}), 1), open = at(b, [0, 1.5, 0], [0, 0, 1])[0];
    door.position.z = 2; for (let i = 0; i < 100; i++) { ball.position.x = Math.sin(i); b.update(camera); } assert.equal(b.things, 6); const shut = at(b, [0, 1.5, 0], [0, 0, 1])[0]; assert.ok(shut < open * .1, `${open} -> ${shut}`); s.remove(door); s.remove(ball); on(b, 60); assert.equal(b.things, 5); near(at(b, [0, 1.5, 0], [0, 0, 1])[0], open, .15); },
  'nothing changes: nothing is worked out; a lamp that is lit: the light comes'() { const s = new T.Scene(), l = new T.PointLight(0xffffff, 0); l.position.y = 2; s.add(l); put(s, box(4, .2, 4), grey(.8)); const b = rest(new Bounce(fake(), s, {budget: 500}).update(camera)); assert.equal(at(b, [0, 1, 0], [0, -1, 0])[0], 0); const was = b._solve.O.slice(); on(b, 50); assert.deepEqual(b._solve.O, was); l.intensity = 20; on(b, 40); assert.ok(at(b, [0, 1, 0], [0, -1, 0])[0] > .5); },
  'a large scene: the grid goes with the camera, and what stays in it is not worked out again'() { const s = new T.Scene(), eye = new T.PerspectiveCamera(); s.add(new T.HemisphereLight(0xffffff, 0x000000, 1)); put(s, box(300, .2, 300), grey(.5), 0, -.1, 0); eye.position.set(0, 1.7, 0); const b = on(new Bounce(fake(), s, {budget: 600, points: 1000}), 1, eye); assert.equal(b._whole, false); assert.ok(b.points <= 1000); eye.position.x = 12; b.update(eye); let anew = 0; /* six of its 22 rows */ for (let i = 0; i < b.points; i++) anew += b._solve.O[i * 5 + 4] < 4; assert.ok(anew > b.points * .2 && anew < b.points * .4, `${anew} of ${b.points}`); on(b, 20, eye); near(at(b, [12, 0, 0], [0, 1, 0])[0], 1, .1); },
  'every kind of thing: copies, LODs, cut-outs, glass, characters, what is left out'() { const s = new T.Scene(), many = new T.InstancedMesh(box(1, 1, 1), grey(.5), 5), lod = new T.LOD(), glass = put(s, box(1, 1, 1), M(0xffffff, {transparent: true, opacity: .3})), out = put(s, box(1, 1, 1), grey(.5)), t = new T.DataTexture(new Uint8Array(4), 1, 1); t.needsUpdate = true; for (let i = 0; i < 5; i++) many.setMatrixAt(i, new T.Matrix4().makeTranslation(i * 2, 0, 0)); lod.addLevel(new T.Mesh(box(1, 1, 1), grey(.5)), 0); lod.addLevel(new T.Mesh(box(1, 1, 1), grey(.5)), 10); lod.position.z = 5; s.add(many, lod, new T.SkinnedMesh(box(1, 1, 1), grey(.5))); out.userData.bounce = false; assert.ok(glass);
    const leaf = put(s, box(1, 1, .01), M(0x00ff00, {map: t, alphaTest: .5, side: T.DoubleSide}), 0, 5, 0), b = on(new Bounce(fake([1, 1, 1, 0]), s), 1); assert.equal(b.things, 7); assert.equal(b._solve.trace(0, 5, 3, 0, 0, -1, 10, false), false); leaf.material.alphaTest = 0; b.changed(); b.update(camera); assert.equal(b._solve.trace(0, 5, 3, 0, 0, -1, 10, false), true); },
  'userData.bounce: another colour; a sun of cascades counts once'() { const s = new T.Scene(), o = put(s, box(2, 2, 2), new T.ShaderMaterial()); o.userData.bounce = {color: 0xff0000, glow: 0x00ff00}; for (let i = 0; i < 3; i++) { const l = new T.DirectionalLight(0xffffff, 2); l.position.set(0, 5, 0); s.add(l); } const b = on(new Bounce(fake(), s), 1), q = b._solve; assert.equal(b._lit.length, 1); q.trace(0, 5, 0, 0, -1, 0, 10, false); q.shade(0, 5, 0, 0, -1, 0); near(q.r, .95 * 2 / PI, .1); assert.ok(q.g >= 1 && q.z === 0, `${q.g} ${q.z}`); },
  'materials: those that are lit take part once; the shader code is there once'() { const s = new T.Scene(), m = M(0xffffff), basic = new T.MeshBasicMaterial(); put(s, box(1, 1, 1), m); put(s, box(1, 1, 1), basic); on(new Bounce(fake(), s), 2); const v = m.version; on(new Bounce(fake(), s), 2); assert.equal(m.version, v); assert.equal(m.defines.ENGINE_BOUNCE, ''); assert.equal(m.defines.STANDARD, ''); assert.equal(basic.defines, undefined); assert.equal(T.ShaderChunk.lights_fragment_maps.split('bounceFlat = ').length, 2); const late = put(s, box(1, 1, 1), new T.MeshLambertMaterial()); on(new Bounce(fake(), s), 1); assert.equal(late.material.defines.ENGINE_BOUNCE, ''); },
  async 'workers find the same bits as the page, however many; a broken one is no harm'() { // a Worker of a browser, made of a thread of node
    const boot = `const {parentPort: p, workerData: u} = require('worker_threads'), early = []; globalThis.postMessage = (m, t) => p.postMessage(m, t); p.on('message', e => globalThis.onmessage ? globalThis.onmessage(e) : early.push(e)); import(u).then(() => { for (const e of early) globalThis.onmessage(e); });`;
    globalThis.Worker = class { constructor(url) { this.w = new Thread(boot, {eval: true, workerData: String(url)}); this.w.on('message', data => this.onmessage({data})); this.w.on('error', e => this.onerror(e)); } postMessage(data, ports = []) { this.w.postMessage({data, ports}, ports); } terminate() { this.w.terminate(); } };
    const sum = b => { let h = 0; for (const v of b._data) h = Math.imul(h, 31) + v | 0; return h >>> 0; }, run = async (workers, broken) => { const s = new T.Scene(), l = new T.PointLight(0xfff2dc, 20); l.position.set(0, 2.6, 0); l.castShadow = true; s.add(l, new T.HemisphereLight(0xbcd8ff, 0x6a5c44, 1)); put(s, box(6, .2, 6), grey(.8), 0, -.1, 0); put(s, box(6, .2, 6), grey(.8), 0, 3.1, 0); put(s, box(.2, 3, 6), M(0xc0281e), -3, 1.5, 0); put(s, box(6, 3, .2), grey(.8), 0, 1.5, -3); const thing = put(s, box(1, 1, 1), M(0x8080ff), .6, .5, .4);
      const b = new Bounce(fake(), s, {workers, budget: 96, points: 300, spacing: 1}), out = [], calm = async () => { b.updates = 100; /* things are looked through every tenth update */ let n = 0; do { b.update(camera); while (b._crew?.waiting) await new Promise(go => setTimeout(go, 1)); } while ((b.busy || b._crew?.list) && ++n < 3000); b.update(camera); out.push(sum(b)); }; if (broken) { b.update(camera); b._crew.workers[0].onerror({}); } await b.prepare(camera); out.push(sum(b)); assert.equal(b._crew?.workers.length ?? 0, broken ? 0 : workers);
      await calm(); l.intensity = 60; b.changed(); await calm(); thing.position.x = -1.2; b.changed(); await calm(); b.dispose(); return out; };
    try { const [page, one, three, broken] = [await run(0), await run(1), await run(3), await run(2, true)]; assert.equal(new Set(page).size, 4); assert.deepEqual(one, page); assert.deepEqual(three, page); assert.deepEqual(broken, page); } finally { delete globalThis.Worker; } },
  async 'C# at the first light: nothing is touched meanwhile, the same bits; what the camera has come to is not forgotten'() { // js/engine/bounce.js with a solver that is slow, as C# behind the picture
    const {BounceSolve} = await import('../src/Engine.Js.Game/js/bounce-solve.js'); let late = 0, asked = 0; const native = deterministic => ({deterministic, create() { const s = new BounceSolve(); let n = 0, wait = 0; const free = () => { assert.ok(wait <= 0, 'touched while C# works'); if (n) { const k = n; n = 0; s.run(k); } };
      return new Proxy(s, {get: (_, k) => k === 'ready' ? () => { asked++; return --wait <= 0; } : k === 'begin' ? k => { free(); n = k; wait = late; } : k === 'finish' ? free : typeof s[k] === 'function' ? (...p) => { free(); return s[k](...p); } : s[k], set: (_, k, v) => { s[k] = v; return true; }}); }});
    const world = () => { const s = new T.Scene(); s.add(new T.HemisphereLight(0xffffff, 0x604020, 1)); put(s, box(200, .2, 200), grey(.5), 0, -.1, 0); put(s, box(3, 3, 3), M(0xff2010), 2, 1.5, 0); return s; }, sum = b => { let h = 0; for (const v of b._data) h = Math.imul(h, 31) + v | 0; return h >>> 0; };
    try { globalThis.__engineBounce = native(true); const now = new Bounce(fake(), world(), {points: 600}); now.update(camera); assert.equal(now._opening, -1); const want = sum(now); globalThis.__engineBounce = native(false); late = 5; const b = new Bounce(fake(), world(), {points: 600}); b.update(camera); assert.equal(b._opening, 1); assert.equal(b._shown, 0); await b.prepare(camera); assert.equal(sum(b), want); assert.ok(asked > 15); assert.equal(b._shown, 1);
      const c = new Bounce(fake(), world(), {points: 600}), eye = new T.PerspectiveCamera(); for (let i = 0; i < 12; i++) { eye.position.x = i; c.update(eye); } late = 0; for (let i = 0; i < 3000 && c.busy; i++) c.update(eye); assert.ok(!c.busy); for (let i = 0; i < c.points; i++) assert.notEqual(c._O[i * 5 + 3], 0, 'a point is forgotten');
      const d = new Bounce(fake(), world(), {points: 600, workers: 0}); d.update(camera); assert.equal(sum(d), want); } finally { delete globalThis.__engineBounce; } },
  'a small luminous square over a black floor: projected solid angle, counted once'() {
    const s = new T.Scene(), a = .5, d = 2;
    put(s, box(4, .1, 4), grey(0), 0, -.05, 0);
    put(s, box(2 * a, .04, 2 * a), M(0, {emissive: 0xffffff}), 0, d + .02, 0);
    const b = rest(new Bounce(fake(), s).update(camera));
    const floor = b._charts.find(c => c.facing.y === 1 && c.width === 4);
    const q = a / Math.hypot(d, a), target = 4 * q * Math.atan(q);
    const {x, y, w, h} = floor; let total = 0;
    for (let j = -1; j <= 1; j++) for (let i = -1; i <= 1; i++) {
      const p = (y + (h >> 1) + j) * 192 + x + (w >> 1) + i;
      total += T.DataUtils.fromHalfFloat(b._atlas[p * 4]) ** 2;
    }
    near(total / 9, target, .06);
  },
  'the contact shadow stays on the floor when the camera scrolls'() {
    const s = new T.Scene(), eye = new T.PerspectiveCamera();
    s.add(new T.AmbientLight(0xffffff, 1));
    put(s, box(200, .2, 200), grey(0), 0, -.2, 0);
    put(s, box(4, .1, 4), grey(0), 0, -.05, 0);
    put(s, box(1, 2, 1), grey(0), 0, 1, 0);
    const b = rest(new Bounce(fake(), s, {points: 600, spacing: .5}).update(eye));
    const {first, w, h} = b._charts.find(c => c.facing.y === 1 && c.width === 4);
    const row = Math.floor(h / 2), sample = i => (first + row * w + i) * 4;
    assert.equal(b._F[sample(w >> 1) + 3], -1);
    assert.ok(b._F[sample(Math.ceil(.64 * w))] < b._F[sample(w - 2)] * .8);
    const before = b._atlas.slice(), start = b._corner;
    eye.position.x = 2;
    on(b, 30, eye);
    assert.notDeepEqual(start, b._corner);
    assert.deepEqual(before, b._atlas);
  },
  'a continuously changing light reaches the end of the grid'() {
    const s = new T.Scene(), light = new T.AmbientLight(0xffffff, 1);
    s.add(light); put(s, box(3, .2, 3), grey(0), 0, -.1, 0);
    const b = new Bounce(fake(), s, {budget: 8}).update(camera);
    const start = b._sweep;
    for (let i = 0; i < b.points; i += 8) { light.intensity += .01; b.update(camera); }
    assert.ok(b._sweep > start);
  },
  async 'a covered sample takes the nearest exposed neighbour on the same plane'() {
    const s = new T.Scene();
    put(s, box(4, .1, 4), grey(0), 0, -.05, 0);
    const b = new Bounce(fake(), s).update(camera);
    const {STRIDE} = await import('../src/Engine.Js.Game/js/bounce-solve.js');
    const i = b._charts.findIndex(c => c.facing.y > 0), a = b._charts[i];
    const x = a.w >> 1, y = a.h >> 1, p = 4 * (a.first + x + y * a.w);
    b._F[p + 3] = -1; b._F[p + 4] = .75;
    const pos = a.origin.clone().addScaledVector(a.u, (x + .95) / a.w).addScaledVector(a.v, (y + .5) / a.h);
    assert.ok(b._solve.reflected(i * STRIDE, ...pos)); assert.equal(b._solve.r, .75);
    pos.y -= .2;
    assert.ok(!b._solve.reflected(i * STRIDE, ...pos));
  },
  'the pose of this very frame, even when several materials share the bones'() {
    const scene = new T.Scene(), root = new T.Group();
    scene.add(root);
    // Two disjoint patches, no dependence on joint names or an engine character.
    const g = box(.12, .38, .12).toNonIndexed(), p = g.attributes.position;
    const index = [], weight = [];
    for (let i = 0; i < p.count; i++) {
      index.push(0, +(p.getX(i) > 0), 0, 0); weight.push(0, 1, 0, 0);
      p.setX(i, p.getX(i) * 4 + (i % 3) * .01);
    }
    g.setAttribute('skinIndex', new T.Uint16BufferAttribute(index, 4));
    g.setAttribute('skinWeight', new T.Float32BufferAttribute(weight, 4));
    const bones = [new T.Bone(), new T.Bone()]; root.add(...bones);
    for (let i = 0; i < 2; i++) {
      const mesh = new T.SkinnedMesh(g, grey(.5)); root.add(mesh);
      mesh.bind(new T.Skeleton(bones));
    }
    bones[1].name = 'joint';
    const mixer = new T.AnimationMixer(root);
    mixer.clipAction(new T.AnimationClip('step', 1, [new T.NumberKeyframeTrack('joint.position[y]', [0,1], [0,1])])).play();
    const b = new Bounce(fake(), scene, {workers: 0}).update(camera);
    const data = T.ShaderLib.standard.uniforms.bounceMotion.value;
    assert.equal(b.things, 0);
    assert.equal(data[7], 8, 'one group, two capsules');
    const before = data.slice();
    mixer.update(.25); root.position.x = 2; b.update(camera);
    const dy = [];
    for (const i of [16, 24]) {
      near(data[i] - before[i], 2, 1e-5);
      dy.push(data[i+1] - before[i+1]);
    }
    dy.sort((a,b) => a-b); assert.equal(dy[0], 0); near(dy[1], .25, 1e-5);
    root.userData.bounce = false; b.update(camera); assert.equal(data[7], 0);
    delete root.userData.bounce; b.update(camera); assert.equal(data[7], 8);
    const held = put(bones[1], box(.1,.1,.1), grey(.2));
    b.update(camera);
    assert.equal(held.material.defines.ENGINE_BOUNCE, '');
    mixer.update(.125); b.update(camera); assert.equal(data[7], 12);
    bones[1].remove(held); b.update(camera); assert.equal(data[7], 8);
    root.visible = false; b.update(camera); assert.equal(data[7], 0);
    root.visible = true; b.update(camera); b.dispose(); assert.equal(data[7], 0);
    assert.ok(!('ENGINE_BOUNCE' in root.children.find(o => o.isMesh).material.defines));
  },
  'a moving group immediately uncovers the floor, then yields to the next displayed sweep'() {
    const s = new T.Scene(), group = new T.Group();
    s.add(group, new T.AmbientLight(0xffffff, 1));
    put(s, box(6,.2,4), grey(.6), 0,-.1,0);
    const crate = put(group, box(1,.8,1), grey(.3), -1,.4,0);
    const b = rest(new Bounce(fake(), s, {workers: 0, budget: 48}).update(camera));
    const data = T.ShaderLib.standard.uniforms.bounceMotion.value;
    const under = () => {
      const face = b._charts.find(a => a.facing.y === 1 && a.height === 6);
      const i = face.x + Math.floor(face.w / 2), j = face.y + Math.floor(face.h / 3);
      return T.DataUtils.fromHalfFloat(b._atlas[(j*192+i)*4]);
    };
    assert.equal(data[7], 0); assert.equal(under(), 0);
    group.position.x = 2; b.update(camera);
    assert.equal(b.things, 1); assert.ok(under() > .7);
    assert.equal(data[7], 6); assert.equal(data[8], 1);
    for (let i = 0; i < 29; i++) { b.update(camera); assert.equal(data[11], 1); }
    const weights = [];
    // A change of height also replaces the volume. It needs five passes
    // on its new points before the first complete surface sweep.
    for (let i = 0; i < 160; i++) { b.update(camera); weights.push(data[7] ? data[11] : 0); }
    assert.equal(b.things, 2); assert.equal(weights.at(-1), 0);
    assert.ok(weights.some(w => w > 0 && w < 1));
    assert.deepEqual(weights, weights.slice().sort((a,b) => b-a));
    crate.position.x += .02; b.update(camera); assert.equal(data[7], 6);
    group.remove(crate); b.update(camera); assert.equal(data[7], 0);
  },
  'many moving copies have a bound, prefer near ones and fade on a change of camera'() {
    const s = new T.Scene(), eye = new T.PerspectiveCamera();
    const many = new T.InstancedMesh(box(.3,.3,.3), grey(.4), 80);
    put(s, box(8,.2,4), grey(.6), 0,-.1,0);
    for (let i = 0; i < 80; i++) many.setMatrixAt(i, new T.Matrix4().makeTranslation(i,.15,0));
    s.add(many);
    const b = new Bounce(fake(), s, {points: 64, workers: 0}).update(eye);
    const data = T.ShaderLib.standard.uniforms.bounceMotion.value;
    function step() {
      many.instanceMatrix.needsUpdate = true; b.update(eye);
      assert.ok(data[7] > 2 && data[7]*4 <= data.length);
      const result = new Map();
      for (let i = 8; i < data[7]*4; i += 16) result.set(data[i], data[i+3]);
      return result;
    }
    let a; for (let i = 0; i < 10; i++) a = step();
    assert.equal(a.get(0), 1); assert.ok(!a.has(79));
    const cells = T.ShaderLib.standard.uniforms.bounceCrowd.value;
    assert.ok(cells.w > 0);
    const lists = b._previous.slice(0, 2048);
    b.settle();
    assert.deepEqual(b._previous.subarray(0, 2048), lists);
    const ids = Array.from(b._previous.subarray(0,2048), T.DataUtils.fromHalfFloat).filter(Boolean);
    assert.ok(ids.length && ids.every(i => i > 14 && i <= 80));
    for (const i of ids) {
      const p = 2048 + 4*(i-1);
      near(T.DataUtils.fromHalfFloat(b._previous[p]) + cells.x, i-1, .001);
      const radius = T.DataUtils.fromHalfFloat(b._previous[p+3]);
      near(Math.abs(radius), .15, .001);
      const fade = T.DataUtils.fromHalfFloat(b._previous[4096+i-1]);
      assert.ok(radius < 0 ? fade > 0 && fade < 1 : fade === 1);
    }
    eye.position.x = 79; a = step();
    assert.ok(a.get(0) > 0 && a.get(0) < 1 && a.get(79) > 0 && a.get(79) < 1);
    for (let i = 0; i < 18; i++) a = step();
    assert.equal(a.get(79), 1); assert.ok(!a.has(0));
    many.count = 0; b.update(eye); assert.equal(data[7], 0); assert.equal(cells.w, 0);
  },
  'an empty scene is no mistake'() { on(new Bounce(fake(), new T.Scene()), 3); },
  'mistakes are named'() { const s = new T.Scene(); code('BOUNCE_RENDERER', () => new Bounce({}, s)); code('BOUNCE_SCENE', () => new Bounce(fake(), camera)); code('BOUNCE_SETTING', () => new Bounce(fake(), s, {rays: 3})); code('BOUNCE_SETTING', () => new Bounce(fake(), s, {spacing: 0})); const a = new Bounce(fake(), s); code('BOUNCE_CAMERA', () => a.update()); new Bounce(fake(), s); code('BOUNCE_DISPOSED', () => a.update(camera)); },
  // Last: a second copy of the module, for a device that promises no more than WebGL2 does.
  async 'a small device follows fewer things, but the nearest person whole'() {
    const {Bounce: Small} = await import('../src/Engine.Js.Game/js/bounce.js?small'), s = new T.Scene(), eye = new T.PerspectiveCamera(), root = new T.Group(); s.add(root);
    const g = box(.12, .38, .12).toNonIndexed(), p = g.attributes.position, many = 12, index = [], weight = [];
    for (let i = 0; i < p.count; i++) { index.push(i % many, 0, 0, 0); weight.push(1, 0, 0, 0); const j = Math.floor(i / many); p.setXYZ(i, i % many * .1 + j * .01, j * j * .02, j % 2 * .03); }
    g.setAttribute('skinIndex', new T.Uint16BufferAttribute(index, 4)); g.setAttribute('skinWeight', new T.Float32BufferAttribute(weight, 4));
    const bones = Array.from({length: many}, () => new T.Bone()); root.add(...bones); const mesh = new T.SkinnedMesh(g, grey(.5)); root.add(mesh); mesh.bind(new T.Skeleton(bones));
    const boxes = new T.InstancedMesh(box(.3, .3, .3), grey(.4), 9); for (let i = 0; i < 9; i++) boxes.setMatrixAt(i, new T.Matrix4().makeTranslation(3 + i, .15, 0)); s.add(boxes); put(s, box(8, .2, 4), grey(.6), 0, -.1, 0);
    const b = new Small({...fake(), capabilities: {maxFragmentUniforms: 224}}, s, {points: 64, workers: 0}), data = T.ShaderLib.standard.uniforms.bounceMotion.value; assert.equal(data.length, 62 * 4); assert.ok(T.ShaderChunk.lights_physical_pars_fragment.includes('bounceMotion[62]'));
    for (let i = 0; i < 30; i++) { boxes.instanceMatrix.needsUpdate = true; b.update(eye); assert.ok(data[7] * 4 <= data.length); } assert.ok(T.ShaderLib.standard.uniforms.bounceCrowd.value.w > 0);
    assert.equal(data[3] - 4, 2 * many, 'every bone of the person'); b.dispose();
  },
};
let bad = 0; const begin = Date.now(); for (const [name, f] of Object.entries(tests)) { const t = Date.now(); try { await f(); console.log('ok  ', name, Date.now() - t, 'ms'); } catch (e) { bad++; console.log('FAIL', name, '\n', (e.code?.startsWith?.('BOUNCE') || e.name === 'AssertionError' ? e.message : e.stack).slice(0, 600)); } }
console.log(bad ? `${bad} FAILED` : 'ALL OK', Date.now() - begin, 'ms'); process.exit(bad ? 1 : 0);
