// follow.js: the camera behind somebody in an alley, at corners, posts, rails, under a low roof, on stairs, in water, while aiming and locked on.
// It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb).
//   ?live=1: walk about yourself. ?input=1: events made here, and what the camera did with them. Else ?view=<name of a scene below>&at=<seconds>, in steps of 1/60 s. ?plain=1: the same camera as it is usually written, without a thought for walls.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';
import {Animator} from '../js/engine/animator.js';
import {Character} from '../js/engine/character.js';
import {FollowCamera} from '../js/engine/follow.js';
import {Limbs} from '../js/engine/limbs.js';

const query = new URLSearchParams(location.search), live = query.has('live'), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(55, innerWidth / innerHeight, .1, 300); scene.background = new THREE.Color(0xb9d0df); scene.fog = new THREE.Fog(0xb9d0df, 40, 160); addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(14, 30, 18); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096); sun.shadow.normalBias = .03; Object.assign(sun.shadow.camera, {left: -26, right: 26, top: 26, bottom: -26, far: 90}); scene.add(sun, new THREE.HemisphereLight(0xd4e4f2, 0x9a8a78, 1.7));

const brick = (() => { const c = document.createElement('canvas'); c.width = c.height = 256; const g = c.getContext('2d'); g.fillStyle = '#b9aa95'; g.fillRect(0, 0, 256, 256); for (let y = 0; y < 8; y++) for (let x = -1; x < 4; x++) { g.fillStyle = `hsl(${22 + (x * 7 + y * 13) % 9}, 32%, ${52 + (x * 11 + y * 5) % 9}%)`; g.fillRect(x * 64 + (y % 2) * 32 + 2, y * 32 + 2, 60, 28); } const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = 8; return t; })();
const level = new THREE.Group(), wall = new THREE.MeshStandardMaterial({map: brick, roughness: .95}), stone = new THREE.MeshStandardMaterial({color: 0x9c9c92, roughness: .95}), wood = new THREE.MeshStandardMaterial({color: 0x8b6236, roughness: .8}), paint = new THREE.MeshStandardMaterial({color: 0xc8402e, roughness: .5}); scene.add(level);
function box(w, h, d, x, y, z, material = wall) { // bricks of the same size on every side
  const g = new THREE.BoxGeometry(w, h, d), uv = g.attributes.uv, sides = [[d, h], [d, h], [w, d], [w, d], [w, h], [w, h]]; for (let i = 0; i < 24; i++) uv.setXY(i, uv.getX(i) * sides[i >> 2][0] / 1.6, uv.getY(i) * sides[i >> 2][1] / 1.6); const m = new THREE.Mesh(g, material); m.position.set(x, y, z); m.castShadow = m.receiveShadow = true; level.add(m); return m;
}
box(44, 1, 30, 0, -.5, 4, stone); box(18, 1, 14, -13, -.5, -18, stone); box(14, 1, 14, 15, -.5, -18, stone); box(12, 1, 2, 2, -.5, -24, stone); box(12, .4, 12, 2, -3, -17, stone); for (const [x, z, w, d] of [[-4.2, -17, .4, 12], [8.2, -17, .4, 12], [2, -11.2, 12, .4], [2, -22.8, 12, .4]]) box(w, 3, d, x, -1.5, z, stone); // the ground with a pool in it
const pool = new THREE.Mesh(new THREE.BoxGeometry(12, 2.4, 11.6), new THREE.MeshStandardMaterial({color: 0x2f8f9f, transparent: true, opacity: .55, roughness: .08, depthWrite: false})); pool.position.set(2, -1.5, -17); pool.userData.water = true; level.add(pool);
box(5, 5, 11, -12.4, 2.5, 5.5); box(5, 5, 7.6, -5.8, 2.5, 7.2); box(8, 5, 5, -4.3, 2.5, -1.4); // an alley 1.6 m wide with a corner
for (let i = 0; i < 6; i++) { const p = new THREE.Mesh(new THREE.CylinderGeometry(.09, .09, 3, 16), paint); p.position.set(2.6, 1.5, 8 - i * 1.6); p.castShadow = p.receiveShadow = true; level.add(p); } box(.12, .12, 8.4, 2.6, 3, 4, paint); // posts
box(6, .08, .08, 8, 1.05, 9, wood); box(6, .08, .08, 8, .6, 9, wood); for (let x = 5; x <= 11; x += 1.5) box(.1, 1.15, .1, x, .57, 9, wood); // a rail
box(.4, 3.2, 8, 6, 1.6, 2, wall); box(.4, 3.2, 8, 9, 1.6, 2, wall); box(2.7, .4, 7.9, 7.5, 2.2, 2, stone); // a low passage
for (let i = 0; i < 10; i++) box(3, .18 * (i + 1), .32, 14, .09 * (i + 1), 8 - i * .32, stone); box(5, 1.8, 5, 14, .9, 2.4, stone);

const {scene: figure, animations} = await new GLTFLoader().loadAsync('hero.glb'); figure.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; }); const all = [];
function person(x, y, z, heading, colour) { const model = clone(figure); model.position.set(x, y, z); model.rotation.y = heading; if (colour) model.traverse(o => { if (o.isMesh) { o.material = o.material.clone(); o.material.color.set(colour); } }); scene.add(model); const hero = new Character(model, {level, others: all, walkSpeed: 1.8, runSpeed: 5}); all.push(hero); return {hero, model, anim: new Animator(model, animations, {move: {Idle: 0, Walk: 1.6, Run: 5}}), limbs: new Limbs(hero)}; }

// A scene: where he stands, where the view starts (heading, pitch), what is done.
const P = Math.PI, scenes = {
  alley: {at: [-9.1, 0, 12], heading: P, act: t => { if (t > 5.6) follow.turn(-Math.min(1, t - 5.6) * .02, 0); return [0, 1]; }},
  corner: {at: [-2.6, 0, 11.6], heading: P, act: t => { follow.turn(-.006 * Math.min(1, t), 0); return [0, 0]; }},
  posts: {at: [1.4, 0, 7], heading: P / 2, act: t => { follow.turn(.008, 0); return [0, 0]; }},
  walkby: {at: [1.6, 0, 9.6], heading: P, start: P * .7, act: () => [-.45, .9]},
  rail: {at: [8, 0, 8], heading: P, act: () => [0, 0], pitch: .1},
  passage: {at: [7.5, 0, 8], heading: P, pitch: .55, act: () => [0, 1]},
  wall: {at: [-1.6, 0, 1.55], heading: 0, start: 0, pitch: .15, act: () => [0, 0]},
  stairs: {at: [14, 0, 10], heading: P, act: () => [0, 1]},
  swim: {at: [2, -.5, -14], heading: P, act: t => { follow.turn(.004, -.006); return [0, t < 2 ? 1 : 0]; }},
  dive: {at: [2, -.5, -14], heading: P, pitch: .5, act: t => { return [0, .6, t < 9]; }},
  aim: {at: [1, 0, 11], heading: P, act: t => { follow.aim = t > .5; return [t > 1.5 ? .6 : 0, 0]; }},
  lock: {at: [0, 0, 12], heading: P, act: t => { if (t > .5 && !follow.locked) follow.lock(foe.model); return [t > 1 ? .8 : 0, 0]; }},
};
const name = scenes[query.get('view')] ? query.get('view') : 'alley', it = scenes[name], me = person(...it.at, it.heading), foe = person(-.5, 0, 5.5, 0, 0x7a86c8), {hero} = me, start = it.start ?? it.heading;
const follow = new FollowCamera(camera, hero, {element: live || query.has('input') ? renderer.domElement : null, behind: live || name === 'alley' ? 1.2 : 0}); follow.cut(start, it.pitch ?? .3); const cross = document.getElementById('cross'), mark = new THREE.Mesh(new THREE.SphereGeometry(.05, 16, 8), new THREE.MeshBasicMaterial({color: 0xffe000})); mark.visible = false; scene.add(mark);

const keys = new Set(), on = (...k) => k.some(c => keys.has(c)) ? 1 : 0; let jump = false;
if (live) { document.getElementById('help').hidden = false; addEventListener('keydown', e => { if (!e.repeat) { if (e.code === 'Space') hero.jump(); if (e.code === 'KeyQ') follow.lock(follow.locked ? null : foe.model); } keys.add(e.code); }); addEventListener('keyup', e => { if (e.code === 'Space') hero.releaseJump(); keys.delete(e.code); }); addEventListener('blur', () => keys.clear()); addEventListener('contextmenu', e => e.preventDefault()); addEventListener('mousedown', e => { if (e.button === 2) follow.aim = true; }); addEventListener('mouseup', e => { if (e.button === 2) follow.aim = false; }); }
let t = 0, spent = 0, frames = 0, worst = 0;
function step(dt) {
  t += dt; const [right, ahead, crouch = false] = live ? [on('KeyD', 'ArrowRight') - on('KeyA', 'ArrowLeft'), on('KeyW', 'ArrowUp') - on('KeyS', 'ArrowDown'), !!on('KeyC')] : it.act(t);
  hero.update(dt, {...follow.way(right, ahead), run: !!on('ShiftLeft'), crouch}); foe.hero.update(dt, name === 'lock' || live ? {x: Math.sin(t * .7) * .6, z: Math.cos(t * .5) * .3} : {}); for (const p of [me, foe]) { p.anim.update(dt, p.hero.values); p.limbs.update(dt); }
  const from = performance.now(); follow.update(dt); const ms = performance.now() - from; spent += ms; worst = Math.max(worst, ms); frames++;
  cross.hidden = !follow.aim; mark.visible = follow.aim; if (follow.aim) mark.position.copy(follow.look(60, [foe.model]).point);
  if (query.has('plain')) { const back = new THREE.Vector3(Math.sin(follow.yaw) * Math.cos(follow.pitch), Math.sin(follow.pitch), Math.cos(follow.yaw) * Math.cos(follow.pitch)), head = hero.position.clone().setY(hero.position.y + 1.46); camera.position.copy(head).addScaledVector(back, 4.2); camera.lookAt(head); }
}
if (!live) for (let i = 0, n = Math.round(60 * Number(query.get('at') ?? 2)); i < n; i++) step(1 / 60);
globalThis.__at = when => { while (t < when - 1e-6) step(1 / 60); renderer.render(scene, camera); return renderer.domElement.toDataURL(); }; globalThis.follow = follow;
const f = x => x.toFixed(3), sum = () => { let h = 2166136261; for (const c of [...camera.position, ...camera.quaternion.toArray(), camera.fov]) h = Math.imul(h ^ Math.round(c * 1e3), 16777619); return (h >>> 0).toString(16); };
function say() { console.log(`FOLLOW ${name} at ${t.toFixed(2)} sum ${sum()} room ${f(follow.room)} camera ${camera.position.toArray().map(f).join(' ')} ms ${(spent / Math.max(1, frames)).toFixed(3)} GL error ${renderer.getContext().getError()}`); }
if (query.has('input')) { // drag with a held button 100 px, a finger on the left (nothing) and on the right 50 px, the wheel
  const c = renderer.domElement, out = [], turned = (type, id, x, move, buttons) => { const was = follow.yaw; c.dispatchEvent(new PointerEvent('pointerdown', {pointerType: type, pointerId: id, clientX: x, clientY: 300, buttons, bubbles: true})); c.dispatchEvent(new PointerEvent('pointermove', {pointerType: type, pointerId: id, clientX: x + move, clientY: 300, buttons, bubbles: true})); if (type === 'mouse') c.dispatchEvent(new MouseEvent('mousemove', {movementX: move, movementY: 0, buttons, bubbles: true})); c.dispatchEvent(new PointerEvent('pointerup', {pointerType: type, pointerId: id, bubbles: true})); out.push((follow.yaw - was).toFixed(3)); };
  turned('mouse', 1, 640, 100, 1); turned('touch', 2, 100, 50, 1); turned('touch', 3, 900, 50, 1); c.dispatchEvent(new WheelEvent('wheel', {deltaY: 300, bubbles: true, cancelable: true})); console.log(`FOLLOW input ${out.join(' ')} distance ${follow.distance.toFixed(3)} touchAction ${c.style.touchAction}`);
}
let drawn = 0, last = 0; renderer.setAnimationLoop(now => { if (live) step(Math.min(.05, (now - last) / 1000 || 0)); last = now; renderer.render(scene, camera); if (++drawn === 5) { if (!live) say(); globalThis.__done = true; } });
