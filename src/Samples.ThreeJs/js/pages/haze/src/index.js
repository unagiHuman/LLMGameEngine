// distort.js in a scene: hot air over a fire, a shield that is hit, a pool, an explosion with its shock wave, somebody invisible.
//   ?at=1.2: that moment, in steps of 1/60 s (the same picture each time). ?view=fire|shield|pool|boom|ghost. ?off=1: without any of it. ?composer=1: through EffectComposer, four samples per pixel. ?split=1: two views. ?log=1: a logarithmic depth buffer. ?film=campfire.json: a fire made by `engine bake fire`, with its own heat. ?more=1: hot air left behind by something that moves, drops, a normal map, depth. ?live=1: goes on.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {EffectComposer} from 'three/addons/postprocessing/EffectComposer.js';
import {RenderPass} from 'three/addons/postprocessing/RenderPass.js';
import {OutputPass} from 'three/addons/postprocessing/OutputPass.js';
import {DistortionMaterial, Heat, copiesOf} from '../js/engine/distort.js';
import {Particles, looks} from '../js/engine/particles.js';
import {Film, loadFilm} from '../js/engine/film.js';
import {Impacts} from '../js/engine/impact.js';

const query = new URLSearchParams(location.search), off = query.has('off'), renderer = new THREE.WebGLRenderer({logarithmicDepthBuffer: query.has('log'), antialias: true, preserveDrawingBuffer: true}); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(45, innerWidth / innerHeight, .1, 200); scene.background = new THREE.Color(0x8fa8bc); scene.fog = new THREE.Fog(0x8fa8bc, 30, 90);
const views = {all: [[0, 4.2, 13], [0, 1.4, 0]], fire: [[-5, 1.4, 4.6], [-5, 1.3, 0]], shield: [[-1.2, 1.6, 5.2], [-1.2, 1.1, 0]], pool: [[2.6, 2, 5.6], [2.6, 0, 1.5]], boom: [[6, 2.2, 9], [6, 1.4, 0]], ghost: [[1.6, 1.4, 1.4], [1.6, .9, -2]]}, [from, to] = views[query.get('view') ?? 'all']; camera.position.set(...from); camera.lookAt(...to);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(-5, 9, 6); sun.castShadow = true; Object.assign(sun.shadow.camera, {left: -12, right: 12, top: 8, bottom: -8}); sun.shadow.mapSize.set(2048, 2048); scene.add(sun, new THREE.HemisphereLight(0xbcd0ea, 0x4a4238, 1.6));

// Something straight to see it by: tiles on the floor, bricks and posts behind.
const tiles = (a, b, n, m) => { const size = 256, data = new Uint8Array(size * size * 4), A = new THREE.Color(a).convertLinearToSRGB(), B = new THREE.Color(b).convertLinearToSRGB(); for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) { const row = Math.floor(y / 32), line = y % 32 < 2 || (x + (row % 2) * 32) % 64 < 2, c = line ? B : A; data.set([c.r * 255, c.g * 255, c.b * 255, 255], (y * size + x) * 4); } const t = new THREE.DataTexture(data, size, size); t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(n, m); t.magFilter = THREE.LinearFilter; t.minFilter = THREE.LinearMipmapLinearFilter; t.generateMipmaps = true; t.anisotropy = 8; t.needsUpdate = true; return t; };
const solid = (geometry, more, x, y, z) => { const m = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({roughness: .9, ...more})); m.castShadow = m.receiveShadow = true; m.position.set(x, y, z); scene.add(m); return m; };
solid(new THREE.BoxGeometry(60, 1, 60), {map: tiles(0x8a8578, 0x57534a, 20, 20)}, 0, -.5, 0); solid(new THREE.BoxGeometry(22, 5, .4), {map: tiles(0xa06a50, 0xd8cfc0, 8, 3)}, 0, 2.5, -4); for (let i = 0; i < 9; i++) solid(new THREE.CylinderGeometry(.12, .12, 3, 16), {color: i % 2 ? 0xf0f0f0 : 0x2a5f8a}, -9 + i * 2.3, 1.5, -3);

const each = [], place = new THREE.Vector3();
const flames = query.has('film') ? new Film(await loadFilm(query.get('film')), {height: 1.9, heat: !off}) : new Particles({...looks.fire, ground: 0, warm: true}); flames.position.set(-5, .1, 0); scene.add(flames); each.push(s => flames.update(s, camera)); solid(new THREE.CylinderGeometry(.35, .45, .16, 16), {color: 0x3a3330}, -5, .08, 0);
const cut = new THREE.Mesh(new THREE.SphereGeometry(.16, 24, 16), new THREE.MeshStandardMaterial({color: 0xffffff})); cut.position.set(-5.3, 1.6, .9); scene.add(cut); // stands before the hot air
const impacts = new Impacts({ground: 0, kinds: ['explosion', 'energy'], kind: 'energy', distort: !off}); scene.add(impacts); each.push(s => impacts.update(s, camera));
let shield = null; if (!off) {
  if (!query.has('film')) { const heat = new Heat({width: 1.5, height: 3}); heat.position.set(-5, .3, 0); scene.add(heat); each.push(s => heat.update(s)); }
  shield = new THREE.Mesh(new THREE.SphereGeometry(1.25, 64, 32, 0, 2 * Math.PI, 0, Math.PI / 2), new DistortionMaterial({strength: .05, rim: '#3a9cff', color: '#d8ecff'})); shield.position.set(-1.2, 0, 0); scene.add(shield); each.push(s => shield.material.update(s));
  const pool = new THREE.Mesh(new THREE.CircleGeometry(1.4, 48).rotateX(-Math.PI / 2), new DistortionMaterial({strength: .09, scale: .3, flow: [1, 0, .4], color: '#7fb8c4'})); pool.position.set(2.6, .03, 1.5); scene.add(pool); each.push(s => pool.material.update(s));
}
solid(new THREE.CapsuleGeometry(.3, .7, 8, 16), {color: 0xd8a040}, -1.2, .65, 0);
const hero = (await new GLTFLoader().loadAsync('./hero.glb')), mixer = new THREE.AnimationMixer(hero.scene); hero.scene.position.set(1.6, 0, -2); scene.add(hero.scene); mixer.clipAction(hero.animations.find(a => /run/i.test(a.name)) ?? hero.animations[0]).play(); each.push(s => mixer.update(s));
if (!off) { const unseen = new DistortionMaterial({strength: .02, scale: .2, lens: .08, rim: '#14323c'}); hero.scene.traverse(o => { if (o.isMesh) { o.material = unseen; o.castShadow = false; } }); each.push(s => unseen.update(s)); }

if (query.has('more')) { // particles that bend
  const jet = new Particles({...looks.heat, rate: 60, distort: .06}), drops = new Particles({rate: 0, life: 9, speed: 0, size: [.45, .45], opacity: [1, 1], shape: 'dot', distort: .2}); scene.add(jet, drops); let x = -8; jet.position.set(x, 3.2, 0); each.push(s => { jet.position.x = x += 5 * s; jet.update(s, camera); drops.update(s, camera); }); for (let i = 0; i < 6; i++) drops.burst(1, [-3 + i * .7, 2.7 + .3 * (i % 2), 1]);
  const n = 64, data = new Uint8Array(n * n * 4); for (let i = 0; i < n * n; i++) { const X = i % n / n * 2 - 1, Y = Math.floor(i / n) / n * 2 - 1, r = Math.hypot(X, Y), k = r < 1 ? Math.sin(r * 9) * (1 - r) : 0; data.set([127.5 + 127 * k * X / (r || 1), 127.5 + 127 * k * Y / (r || 1), 255, r < 1 ? 255 : 0], i * 4); }
  const map = new THREE.DataTexture(data, n, n); map.magFilter = map.minFilter = THREE.LinearFilter; map.needsUpdate = true; const rings = new Particles({rate: 0, life: 9, speed: 0, size: 1.6, opacity: [1, 1], angle: 0, map, distort: .12, color: '#ffe0a0'}); scene.add(rings); rings.burst(1, [3.6, 3, 1]); each.push(s => rings.update(s, camera));
}

const composer = query.has('composer') ? new EffectComposer(renderer, new THREE.WebGLRenderTarget(innerWidth, innerHeight, {type: THREE.HalfFloatType, samples: 4})) : null; composer?.addPass(new RenderPass(scene, camera)); composer?.addPass(new OutputPass());
let t = 0, boomed = false, hits = 0, spent = 0; function step(s) {
  t += s; if (t > .5 && !boomed) { boomed = true; impacts.strike({point: [6, .02, 0], normal: [0, 1, 0]}, 'explosion'); } if (t > .35 * (hits + 1) && hits < 40) { const a = hits * 2.4, e = .35 + .5 * (hits % 3) / 2; place.set(Math.cos(a) * Math.cos(e), Math.sin(e), Math.abs(Math.sin(a)) * Math.cos(e)); const at = place.clone().multiplyScalar(1.25).add(new THREE.Vector3(-1.2, 0, 0)); hits++; impacts.strike({point: at, normal: place.clone()}, 'energy', {mark: false, power: .4}); shield?.material.hit(shield, at); }
  const a = performance.now(); for (const f of each) f(s); spent += performance.now() - a;
}
for (let i = 0, n = Math.round(60 * Number(query.get('at') ?? .62)); i < n; i++) step(1 / 60);
function draw() {
  if (composer) composer.render(); else if (query.has('split')) { renderer.setScissorTest(true); const w = innerWidth / 2; camera.aspect = w / innerHeight; camera.updateProjectionMatrix(); for (let i = 0; i < 2; i++) { renderer.setViewport(i * w, 0, w, innerHeight); renderer.setScissor(i * w, 0, w, innerHeight); renderer.render(scene, camera); } } else renderer.render(scene, camera);
}
let drawn = 0; renderer.setAnimationLoop(() => { if (query.has('live')) step(1 / 60); draw(); if (++drawn === 5) { console.log(`HAZE copies ${copiesOf(renderer) / drawn} a picture, calls ${renderer.info.render.calls}, ms ${(spent / Math.max(1, Math.round(60 * t))).toFixed(3)} a step, GL error ${renderer.getContext().getError()}`); globalThis.__done = true; } });
