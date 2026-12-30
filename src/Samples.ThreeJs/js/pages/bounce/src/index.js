// js/engine/bounce.js.  ?view=room | house | in | garden | lamp | kinds   ?off=1: without it   ?at=90: that picture (updates of 1/60 s)   ?live=1: goes on, in a browser with workers   ?spacing=.5&keep=.2&strength=1: its settings   ?door=30: shuts the door at that picture
import * as THREE from 'three';
import {RoomEnvironment} from 'three/addons/environments/RoomEnvironment.js';
import {Bounce} from '../js/engine/bounce.js';
const Q = new URLSearchParams(location.search), view = Q.get('view') ?? 'room', renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(60, innerWidth / innerHeight, .05, 400), M = (color, more) => new THREE.MeshStandardMaterial({color, roughness: .9, ...more}), white = M(0xe8e4dc), red = M(0xc0281e), green = M(0x2c8a34), wood = M(0x8a5a34);
const box = (w, h, d, m, x, y, z, at = scene) => { const o = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), m); o.position.set(x, y, z); o.castShadow = o.receiveShadow = true; at.add(o); return o; };
const sun = new THREE.DirectionalLight(0xfff0d8, 4); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); sun.shadow.normalBias = .03; Object.assign(sun.shadow.camera, {left: -16, right: 16, top: 16, bottom: -16, near: 1, far: 80});
let door = null, ball = null, walk = null;
if (view === 'walk') { // Put eng/binary-sdk/examples/js-character/src/hero.glb beside this file. Try &live=1 or &at=480&shot=feet|far, &sun=1.
  const {GLTFLoader} = await import('three/addons/loaders/GLTFLoader.js');
  const {scene: person, animations} = await new GLTFLoader().loadAsync('hero.glb');
  const mixer = new THREE.AnimationMixer(person);
  mixer.clipAction(animations.find(a => a.name === 'walk')).play();
  person.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; });
  scene.add(person, new THREE.AmbientLight(0xfff6eb, 2.6));
  scene.background = new THREE.Color(0xc7d9e4);
  if (Q.has('sun')) { sun.position.set(-5, 9, 4); scene.add(sun); }
  box(9, .2, 6, M(0xc2b9ac), 0, -.1, 0);
  box(9, 3.4, .2, M(0xe9e0ce), 0, 1.7, -2.9);
  box(.2, 3.4, 5.8, M(0x437684), -4.4, 1.7, 0);
  box(.2, 3.4, 5.8, white, 4.4, 1.7, 0);
  box(8.6, .14, .06, wood, 0, .07, -2.77);
  const cart = new THREE.Group(); scene.add(cart);
  box(.94, .68, .78, M(0x37646b), 0, .34, 0, cart);
  box(.58, .42, .6, M(0xc98442), .09, .89, -.03, cart).rotation.y = .14;
  const crate = box(.82, .82, .82, M(0xa05433), 0, .41, -2.25);
  const toy = new THREE.Mesh(new THREE.SphereGeometry(.29, 32, 20), M(0x296589));
  toy.castShadow = toy.receiveShadow = true; scene.add(toy);
  walk = frame => {
    const t = (frame - 480) / 60, phase = Math.sin(t * .55);
    mixer.setTime((t + 8) * .5 + .075);
    person.position.set(2.8 * phase, 0, .5);
    person.rotation.y = Math.PI / 2 * Math.cos(t * .55);
    cart.position.set(1.72 + phase, 0, -.36);
    crate.position.x = -1.95 - phase; crate.rotation.y = .22 + phase;
    toy.position.set(-1.6 + .7 * phase, .29 + .62 * Math.abs(Math.sin(t * 3)), .45);
  };
  if (Q.get('shot') === 'feet') { camera.position.set(.45, .44, 1.69); camera.lookAt(0, .22, .5); }
  else { camera.position.set(1.15, 1.95, Q.get('shot') === 'far' ? 12 : 5); camera.lookAt(0, .8, 0); }
} else if (view === 'room' || view === 'lamp') { // a closed box with a lamp under the ceiling
  box(4.4, .2, 4.4, white, 0, -.1, 0); box(4.4, .2, 4.4, white, 0, 4.1, 0); box(4.4, 4, .2, white, 0, 2, -2.1); box(.2, 4, 4.2, red, -2.1, 2, 0); box(.2, 4, 4.2, green, 2.1, 2, 0); box(4.4, 4, .2, white, 0, 2, 7.1); box(4.4, .2, 5, white, 0, -.1, 4.7); box(4.4, .2, 5, white, 0, 4.1, 4.7); box(.2, 4, 5, white, -2.1, 2, 4.6); box(.2, 4, 5, white, 2.1, 2, 4.6);
  const block = M(0xe8e4dc, {shadowSide: THREE.DoubleSide});
  box(1.2, 2.4, 1.2, block, -.7, 1.2, -.7).rotation.y = .3; box(1.2, 1.2, 1.2, block, .75, .6, .5).rotation.y = -.3; scene.add(new THREE.AmbientLight(0xffffff, .6));
  if (view === 'room') { const l = new THREE.PointLight(0xfff2dc, 22, 0, 2); l.position.set(0, 3.5, 0); l.castShadow = true; l.shadow.mapSize.set(1024, 1024); l.shadow.normalBias = .03; scene.add(l); } else box(1.4, .06, 1.4, M(0x000000, {emissive: 0xffe6bc, emissiveIntensity: 9}), 0, 3.95, 0); // the panel alone: nothing but glow
  ball = new THREE.Mesh(new THREE.SphereGeometry(.35, 32, 20), M(0xffffff, {roughness: .35})); ball.castShadow = ball.receiveShadow = true; scene.add(ball); camera.position.set(0, 2, 5.6); camera.lookAt(0, 1.9, 0);
} else if (view === 'kinds') { // every lit material of three.js, a picture on the floor, scene.environment, copies
  const c = document.createElement('canvas'); c.width = 512; c.height = 64; const g = c.getContext('2d'); g.fillStyle = '#d8b060'; g.fillRect(0, 0, c.width, c.height); g.fillStyle = '#4060c0'; g.fillRect(0, 0, c.width / 2, c.height); const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.generateMipmaps = false; t.minFilter = THREE.LinearFilter; // the left half of the floor is blue
  scene.environment = new THREE.PMREMGenerator(renderer).fromScene(new RoomEnvironment(), .04).texture; scene.background = new THREE.Color(0x303438); box(8, .2, 5, M(0xffffff, {map: t}), 0, -.1, 0); box(8, 3, .2, white, 0, 1.5, -2.5); box(8, .2, 3, M(0xe8e4dc, {shadowSide: THREE.DoubleSide}), 0, 3.1, -1);
  [M(0xffffff), new THREE.MeshPhysicalMaterial({color: 0xffffff, roughness: .5, clearcoat: 1}), M(0xffffff, {metalness: 1, roughness: .2}), new THREE.MeshPhongMaterial({color: 0xffffff}), new THREE.MeshLambertMaterial({color: 0xffffff}), new THREE.MeshToonMaterial({color: 0xffffff})].forEach((m, i) => { const o = new THREE.Mesh(new THREE.SphereGeometry(.5, 32, 20), m); o.position.set(i * 1.25 - 3.1, .6, 0); o.castShadow = o.receiveShadow = true; scene.add(o); });
  const posts = new THREE.InstancedMesh(new THREE.BoxGeometry(.3, 3, .3), M(0xffffff), 3); [0xd02020, 0x20a040, 0xe0c020].forEach((v, i) => { posts.setMatrixAt(i, new THREE.Matrix4().makeTranslation(i * 3.4 - 3.4, 1.5, -1.6)); posts.setColorAt(i, new THREE.Color(v)); }); posts.castShadow = posts.receiveShadow = true; scene.add(posts); sun.position.set(2, 6, 9); scene.add(sun); camera.position.set(0, 1.9, 6); camera.lookAt(0, 1.2, 0);
} else { // a house in a garden: sun through a window and an open door
  const g = new THREE.Mesh(new THREE.PlaneGeometry(view === 'garden' ? 200 : 30, view === 'garden' ? 200 : 30).rotateX(-Math.PI / 2), M(0x5c7a34)); g.receiveShadow = true; scene.add(g); scene.background = new THREE.Color(0x9cc4ec); scene.add(new THREE.HemisphereLight(0xbcd8ff, 0x6a5c44, 1.6)); sun.position.set(14, 15, 11); scene.add(sun);
  box(8, .1, 6, wood, 0, .05, 0); box(8.4, .2, 6.4, M(0x7a3b2a, {shadowSide: THREE.DoubleSide}), 0, 3.1, 0); box(8, 3, .2, white, 0, 1.5, -3); box(.2, 3, 6, red, -4, 1.5, 0); box(.2, 3, 2, white, 4, 1.5, -2); box(.2, 3, 2, white, 4, 1.5, 2); box(.2, 1, 2, white, 4, .5, 0); box(.2, .5, 2, white, 4, 2.75, 0); box(3, 3, .2, white, -2.5, 1.5, 3); box(3.8, 3, .2, white, 2.1, 1.5, 3); box(1.2, .6, 3, white, -.4, 2.7, 3).scale.z = .067;
  box(.2, 3, 3.4, white, -.4, 1.5, -1.3); box(1.4, .7, .8, wood, 2, .45, -1); box(.6, 1.6, .6, M(0x3a62b0), -2.6, .9, -1.8); door = box(1.2, 2.4, .1, wood, -.4, 1.3, 4.6); door.visible = Q.has('door');
  for (let i = 0; i < 14; i++) { const a = i * 2.4, r = 9 + i % 4 * 2; box(.5, 2.5, .5, wood, Math.cos(a) * r, 1.25, Math.sin(a) * r); const t = new THREE.Mesh(new THREE.IcosahedronGeometry(1.5, 1), M(0x3f6b2a, {flatShading: true})); t.position.set(Math.cos(a) * r, 3.2, Math.sin(a) * r); t.castShadow = t.receiveShadow = true; scene.add(t); }
  if (view === 'in') { camera.position.set(3.4, 1.7, 2.4); camera.lookAt(-.6, 1.2, -1.6); } else { camera.position.set(9, 3.2, 10); camera.lookAt(0, 1.4, 0); }
}
const start = performance.now(), own = {}; for (const k of ['spacing', 'keep', 'strength', 'budget', 'points', 'workers']) if (Q.has(k)) own[k] = +Q.get(k); if (!Q.has('live')) own.workers ??= 0; /* pictures made without a pause between them: workers would have no time */ const bounce = Q.has('off') ? null : new Bounce(renderer, scene, own); let n = 0, first = 0, slow = 0; const spent = {busy: [0, 0], calm: [0, 0]};
function step() { n++; walk?.(n); if (ball) ball.position.set(Math.sin(n / 60) * 1.4, 1.9, 1.5); if (door && n === +Q.get('door')) door.position.z = 3.05; const t = performance.now(); bounce?.update(camera); const ms = performance.now() - t; if (n === 1) first = ms; else { slow = Math.max(slow, ms); const s = spent[bounce?.busy ? 'busy' : 'calm']; s[0] += ms; s[1]++; } }
const until = +(Q.get('at') ?? (Q.has('live') ? 1 : 4)); for (let i = 0; i < until; i++) step(); renderer.render(scene, camera);
const gl = renderer.getContext(), size = renderer.getDrawingBufferSize(new THREE.Vector2()), pixels = new Uint8Array(size.x * size.y * 4); gl.readPixels(0, 0, size.x, size.y, gl.RGBA, gl.UNSIGNED_BYTE, pixels); let sum = 0, light = 0; for (let i = 0; i < pixels.length; i++) { sum = Math.imul(sum, 31) + pixels[i] | 0; light += pixels[i]; }
let made = 0, good = 0; if (bounce) { for (const v of bounce._R) made = Math.imul(made, 31) + Math.round(v * 1e6) | 0; for (let i = 0; i < bounce.points; i++) good += bounce._O[i * 5 + 3] > 0; }
console.log(`BOUNCE ${view} at ${n}: ${bounce ? `${bounce.points} points (${good} good) every ${bounce.spacing.toFixed(2)} m, ${bounce.things} things ${bounce.triangles} triangles, light ${(made >>> 0).toString(16)}, first ${first.toFixed(0)} ms, then at most ${slow.toFixed(1)} ms, ${Object.entries(spent).filter(e => e[1][1]).map(([k, [a, b]]) => `${k} ${(a / b).toFixed(2)} ms (${b})`).join(', ')}, busy ${bounce.busy}` : 'off'}; mean ${(light / pixels.length).toFixed(2)} picture ${(sum >>> 0).toString(16)} gl ${gl.getError()} OK`); globalThis.__done = !Q.has('live');
if (Q.has('live')) { // how the light comes in while the game goes on, for a phone too: written on the picture
  const note = document.createElement('div'); note.style.cssText = 'position:fixed;left:12px;top:12px;font:16px sans-serif;color:#fff;background:#000a;padding:6px 10px'; note.textContent = 'light: being worked out'; document.body.append(note); let last = 0, gap = 0, where = 0, frames = 0, told = false;
  renderer.setAnimationLoop(now => { if (last && !told) { frames++; if (now - last > gap) { gap = now - last; where = frames; } } last = now; step(); renderer.render(scene, camera);
    if (!told && (bounce ? bounce._opening < 0 : frames === 60)) { told = true; note.textContent = `${bounce ? 'light' : 'without: 60 pictures'} after ${(performance.now() - start).toFixed(0)} ms, ${frames} pictures meanwhile, longest update ${Math.max(first, slow).toFixed(1)} ms, longest between two pictures ${gap.toFixed(0)} ms (the ${where}.), by ${!bounce ? 'nobody' : globalThis.__engineBounce ? 'C#' : bounce._crew ? bounce._crew.workers.length + ' workers' : 'the page'}`; console.log(`BOUNCE live ${view}: ${note.textContent}`); setTimeout(() => { globalThis.__done = true; }, 1500); } });
}
