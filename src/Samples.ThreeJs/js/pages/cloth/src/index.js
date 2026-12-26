// cloth.js in a scene: a flag, a curtain a ball swings through, a table cloth, a cloth on a knot, a lantern on a rope, a line with washing, a runner with a cape, a fox with its own tail.
// It needs hero.glb and Fox.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb, assets/models/fox/Fox.glb).
//   ?at=2: that moment, in steps of 1/60 s (the same picture each time). ?view=flag|curtain|table|knot|lantern|line|cape|tail. ?wind=12. ?live=1: goes on. ?js=1: not in C#, also in the exe. ?crowd=60: so many flags, for the time it takes. ?drop=2: the flag and the cape are let go then.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {Cloth, Rope, Sway} from '../js/engine/cloth.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(36, innerWidth / innerHeight, .1, 200); scene.background = new THREE.Color(0xb4c6cf); scene.fog = new THREE.Fog(0xb4c6cf, 25, 80);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(-6, 10, 8); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096); sun.shadow.normalBias = .02; Object.assign(sun.shadow.camera, {left: -13, right: 13, top: 9, bottom: -9}); scene.add(sun, new THREE.HemisphereLight(0xc0d8f0, 0x807060, 1.3));
if (query.has('js')) globalThis.__engineCloths = undefined;

const paint = (color, more) => new THREE.MeshStandardMaterial({color, roughness: .85, side: THREE.DoubleSide, ...more});
/** Stripes, so that one sees how the cloth lies. */
function stripes(a, b, n = 8) { const data = new Uint8Array(4 * n * n), c = [new THREE.Color(a), new THREE.Color(b)].map(x => x.convertLinearToSRGB()); for (let i = 0; i < n * n; i++) { const s = c[(i % n + Math.floor(i / n)) % 2]; data.set([255 * s.r, 255 * s.g, 255 * s.b, 255], 4 * i); } const t = new THREE.DataTexture(data, n, n); t.colorSpace = THREE.SRGBColorSpace; t.needsUpdate = true; return t; }
const add = (geometry, material, x, y, z, parent = scene) => { const m = new THREE.Mesh(geometry, material); m.position.set(x, y, z); m.castShadow = m.receiveShadow = true; parent.add(m); return m; }, wood = paint(0x8a6a48), stone = paint(0x8f978c), box = (w, h, d) => new THREE.BoxGeometry(w, h, d), post = (x, z, h) => add(new THREE.CylinderGeometry(.03, .03, h, 12), wood, x, h / 2, z);
add(box(60, 1, 40), stone, 0, -.5, 0);
const wind = new THREE.Vector3(Number(query.get('wind') ?? 5), 0, .8), breeze = new THREE.Vector3(.5, 0, .5 * wind.x), all = [], keep = (name, thing) => { all.push({name, thing}); return thing; };

// A flag on its pole.
post(-9, 0, 3.4); const flag = keep('flag', new Cloth(add(new THREE.PlaneGeometry(1.8, 1.1, 36, 22), paint(0xffffff, {map: stripes(0xc8402f, 0xf2e6cf)}), -8.07, 2.75, 0), {pin: 'left', wind}));
// A curtain, and a ball that swings through it.
post(-6.1, 0, 2.4); post(-3.9, 0, 2.4); add(box(2.3, .05, .05), wood, -5, 2.4, 0); const ball = add(new THREE.SphereGeometry(.32, 32, 16), paint(0xe0a030), -5, 1, 1.4);
keep('curtain', new Cloth(add(new THREE.PlaneGeometry(2, 2, 40, 40), paint(0x4f7f9c), -5, 1.36, 0), {against: ball, stiff: .15}));
// A table and its cloth; it falls on it from above.
const table = add(box(1.1, .8, .9), wood, -2, .4, 0); keep('table', new Cloth(add(new THREE.PlaneGeometry(1.7, 1.5, 48, 42).rotateX(-Math.PI / 2), paint(0xffffff, {map: stripes(0xf4f1e8, 0x7fa06a, 16)}), -2, 1.1, 0), {pin: null, against: table, ground: 0}));
const knot = add(new THREE.TorusKnotGeometry(.35, .13, 100, 14), paint(0x9a5a78), .3, .75, 0); keep('knot', new Cloth(add(new THREE.PlaneGeometry(1.7, 1.7, 48, 48).rotateX(-Math.PI / 2), paint(0xe8e2d4), .3, 1.5, 0), {pin: null, against: knot, ground: 0, stiff: .1}));
// A lantern on a rope; a line with washing.
post(2.2, 0, 2.6); add(box(.9, .06, .06), wood, 2.55, 2.55, 0); const lamp = new THREE.Group(); add(box(.03, .1, .03), wood, 0, -.05, 0, lamp); add(new THREE.CylinderGeometry(.11, .15, .28, 6), new THREE.MeshStandardMaterial({color: 0xffc060, emissive: 0xff9020, emissiveIntensity: .8}), 0, -.24, 0, lamp); scene.add(lamp); const rope = keep('lantern', new Rope({from: [2.9, 2.52, 0], length: 1.1, carry: lamp, wind})); rope.castShadow = true; scene.add(rope); rope.push([2.9, 1.42, 0], [0, 0, 2.5]);
post(3.9, -.6, 2); post(6.1, -.6, 2); const line = keep('line', new Rope({from: [3.9, 1.95, -.6], to: [6.1, 1.95, -.6], length: 2.204, radius: .008, wind: breeze})); line.castShadow = true; scene.add(line);
[[4.5, .7, 0xd8dfe4], [5.35, .55, 0xc88a5a]].forEach(([x, w, color]) => keep('line', new Cloth(add(new THREE.PlaneGeometry(w, .8, 20, 22), paint(color), x, 1.38, -.6), {wind: breeze, stiff: .2})));

// The runner: a cape hung on a bone of the back. The fox: nothing but its bones.
const loader = new GLTFLoader(), [hero, fox] = await Promise.all([loader.loadAsync('hero.glb'), loader.loadAsync('Fox.glb')]); for (const g of [hero, fox]) g.scene.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; });
const runner = new THREE.Group(); runner.add(hero.scene); scene.add(runner); const clip = (g, name) => { const m = new THREE.AnimationMixer(g.scene); m.clipAction(g.animations.find(a => a.name.toLowerCase() === name)).play(); return m; }, run = clip(hero, 'run'); fox.scene.scale.setScalar(.012); const hunter = new THREE.Group(); hunter.add(fox.scene); scene.add(hunter); const walk = clip(fox, 'run'); run.update(0); walk.update(0); scene.updateMatrixWorld(true);
const spine = []; hero.scene.traverse(b => { if (b.isBone && /spine|chest/i.test(b.name)) spine.push(b); }); const back = spine.at(-1); if (!back) throw Error('hero.glb has no spine');
const sheet = new THREE.PlaneGeometry(.5, .95, 20, 30); { const p = sheet.attributes.position; for (let i = 0; i < p.count; i++) { const down = .475 - p.getY(i), x = p.getX(i) * (1 + .5 * down); p.setXYZ(i, x, p.getY(i), .35 * x * x - .06 - .05 * down); } sheet.computeVertexNormals(); }
const cape = add(sheet, paint(0xa02c34), 0, 0, 0); { const at = back.getWorldPosition(new THREE.Vector3()), top = hero.scene.getWorldQuaternion(new THREE.Quaternion()); cape.position.set(at.x, 1.45 - .475, at.z).add(new THREE.Vector3(0, 0, Number(query.get('cape') ?? -.13)).applyQuaternion(top)); cape.quaternion.copy(top); scene.updateMatrixWorld(true); back.attach(cape); }
const worn = keep('cape', new Cloth(cape, {wind, stiff: .2})), tail = keep('tail', new Sway(fox.scene, {wind}));

const crowd = Number(query.get('crowd') ?? 0); for (let i = 0; i < crowd; i++) keep('crowd', new Cloth(add(new THREE.PlaneGeometry(1.8, 1.1, 24, 16), paint(0xffffff, {map: stripes(0x305080 + i * 9000, 0xf2e6cf)}), (i % 10 - 4.5) * 2.2, 4 + Math.floor(i / 10) * 1.4, -3), {pin: 'left', wind}));

let t = 0, spent = 0, frames = 0; const times = [], drop = Number(query.get('drop') ?? Infinity);
function step(dt) {
  t += dt; ball.position.z = 1.4 * Math.cos(t * 2.2); const a = t * 1.1; runner.position.set(9.3 + Math.cos(a) * 1.3, 0, 1 - Math.sin(a) * 1.3); runner.rotation.y = a + Math.PI; const b = t * 1.6; hunter.position.set(9 + Math.cos(b) * .1, 0, -2.4); hunter.rotation.y = 1.5 + .9 * Math.sin(t * 3); run.update(dt); walk.update(dt); if (t >= drop && t - dt < drop) { flag.ground = worn.ground = 0; flag.release(); worn.release(); }
  const at = performance.now(); for (const {thing} of all) thing.update(dt); for (const {thing} of all) thing.show(); const ms = performance.now() - at; spent += ms; frames++; times.push(ms);
}
const steps = Math.round(60 * Number(query.get('at') ?? 3)); for (let i = 0; i < steps; i++) step(1 / 60);
const views = {flag: [-8, 2.6, 3.6, -8.1, 2.4, 0], curtain: [-3.4, 1.7, 4, -5, 1.2, 0], table: [-.9, 1.9, 2.4, -2, .55, 0], knot: [1.1, 1.9, 2.5, .3, .6, 0], lantern: [3.4, 1.9, 2.8, 2.75, 1.7, 0], line: [5.9, 1.7, 2.9, 5, 1.3, -.6]}, look = () => { const v = query.get('view'); if (v === 'cape') { const p = runner.position, d = new THREE.Vector3(-1.3, 0, -2.6).applyQuaternion(runner.quaternion); camera.position.set(p.x + d.x, 1.6, p.z + d.z); camera.lookAt(p.x, 1, p.z); } else if (v === 'tail') { const p = hunter.position; camera.position.set(p.x + 1.6, 1.2, p.z + 2.2); camera.lookAt(p.x, .45, p.z); } else if (views[v]) { camera.position.set(...views[v].slice(0, 3)); camera.lookAt(...views[v].slice(3)); } else { camera.position.set(.5, 4.5, 17.5); camera.lookAt(.5, 1.1, 0); } };
globalThis.__at = when => { while (t < when - 1e-6) step(1 / 60); look(); renderer.render(scene, camera); return renderer.domElement.toDataURL(); };
// All numbers in one: the same in C# and in JavaScript.
const sum = () => { let h = 2166136261; for (const {thing} of all) { const s = thing.solve ?? thing.hanging.solve; for (const byte of new Uint8Array(Float64Array.from(s.X).buffer)) h = Math.imul(h ^ byte, 16777619); } return (h >>> 0).toString(16); };
let drawn = 0; renderer.setAnimationLoop(() => { if (query.has('live')) step(1 / 60); look(); renderer.render(scene, camera); if (++drawn === 5) { console.log(`CLOTH ${all[0].thing.solve.queue ? 'C#' : 'JavaScript'} sum ${sum()} things ${all.length} points ${all.reduce((s, {thing}) => s + (thing.points ?? thing.hanging.points), 0)} ms mean ${(spent / frames).toFixed(2)} last 30: ${times.slice(-30).sort((a, b) => a - b)[15]?.toFixed(2)} tail ${tail.found.map(c => c.join('>')).join(' | ')}`); globalThis.__done = true; } });
