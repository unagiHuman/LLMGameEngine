// animator.js in a scene: the figure of examples/js-character stands and waves, walks slowly, walks, jogs, runs, boxes while it walks and while it runs, jumps.
// The ground under each goes back as fast as it walks: feet that slide are seen at once. It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb).
//   ?at=2: that moment, in steps of 1/60 s. ?plain=1: the same with a mixer alone, as it is usually written. ?view=<name>. ?crowd=100: that many, with the time they take. ?live=1: goes on.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';
import {Animator} from '../js/engine/animator.js';

const query = new URLSearchParams(location.search), plain = query.has('plain'), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true});
renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(30, innerWidth / innerHeight, .1, 200); scene.background = new THREE.Color(0xaec4d0);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(-5, 9, 7); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096); Object.assign(sun.shadow.camera, {left: -11, right: 11, top: 8, bottom: -8}); scene.add(sun, new THREE.HemisphereLight(0xc0d8f0, 0x807060, 1.4));
const floor = new THREE.Mesh(new THREE.PlaneGeometry(120, 120), new THREE.MeshStandardMaterial({color: 0x7f8a86, roughness: 1})); floor.rotation.x = -Math.PI / 2; floor.position.y = -.02; floor.receiveShadow = true; scene.add(floor);

const {scene: figure, animations} = await new GLTFLoader().loadAsync('hero.glb'); figure.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; });
// Two clips more, made here: [seconds, x, y, z] for a bone, on top of how it is at rest.
const make = (name, moves) => new THREE.AnimationClip(name, -1, Object.entries(moves).map(([bone, keys]) => new THREE.QuaternionKeyframeTrack(`${bone}.quaternion`, keys.map(k => k[0]), keys.flatMap(k => figure.getObjectByName(bone).quaternion.clone().multiply(new THREE.Quaternion().setFromEuler(new THREE.Euler(k[1], k[2], k[3]))).toArray()))));
const punch = make('punch', {spine: [[0, 0, 0, 0], [.12, 0, -.35, 0], [.26, .1, .45, 0], [.36, .1, .45, 0], [.6, 0, 0, 0]], upperArmR: [[0, 0, 0, 0], [.12, .5, 0, 0], [.26, -1.5, 0, 0], [.36, -1.5, 0, 0], [.6, 0, 0, 0]], foreArmR: [[0, -.4, 0, 0], [.12, -2, 0, 0], [.26, -.05, 0, 0], [.36, -.05, 0, 0], [.6, -.4, 0, 0]], upperArmL: [[0, 0, 0, 0], [.15, -.7, 0, 0], [.6, 0, 0, 0]], foreArmL: [[0, -.4, 0, 0], [.15, -2, 0, 0], [.6, -.4, 0, 0]]});
const wave = make('wave', {upperArmR: [[0, 0, 0, -2.5], [.3, 0, 0, -2.2], [.6, 0, 0, -2.5]], foreArmR: [[0, 0, 0, -.5], [.3, 0, 0, .4], [.6, 0, 0, -.5]]});
const clips = [...animations, punch, wave], hits = [];

/** As it is usually written: a mixer, weights by the speed, crossfades of the whole body. */
class Plain {
  constructor(object) { this.mixer = new THREE.AnimationMixer(object); this.a = Object.fromEntries(clips.map(c => [c.name, this.mixer.clipAction(c)])); for (const n of ['idle', 'walk', 'run']) this.a[n].play(); this.over = 0; }
  play(name, {loop} = {}) { const a = this.a[name.toLowerCase()].reset(); if (!loop) a.setLoop(THREE.LoopOnce); a.play(); this.top = a; this.end = loop ? Infinity : a.getClip().duration; }
  on() { }
  update(dt, {speed, up}) { this.over = Math.min(1, Math.max(0, this.over + (this.top && (this.end -= dt) > .1 ? dt : -dt) / .1)); const rest = 1 - this.over, w = Math.min(1, speed / 1.6), r = Math.min(1, Math.max(0, (speed - 1.6) / 3.4)), air = up === undefined || up === null ? 0 : 1; this.top?.setEffectiveWeight(this.over); this.a.idle.setEffectiveWeight(rest * (1 - w) * (1 - air)); this.a.walk.setEffectiveWeight(rest * w * (1 - r)); this.a.run.setEffectiveWeight(rest * w * r); if (air) this.a.fall.play().setEffectiveWeight(1); else this.a.fall.stop(); this.mixer.update(dt); }
}
const stripes = (() => { const d = new Uint8Array(4 * 64); for (let i = 0; i < 64; i++) d.set(i < 32 ? [205, 196, 170, 255] : [120, 104, 84, 255], i * 4); return d; })();
const casts = {waves: {speed: 0, act: a => a.play('Wave', {part: 'rightArm', loop: true})}, slow: {speed: .8}, walks: {speed: 1.6}, jogs: {speed: 3.2}, runs: {speed: 5}, boxes: {speed: 1.6, box: true}, storms: {speed: 5, box: true}, jumps: {speed: 0, jump: true}};
const count = Number(query.get('crowd') ?? 0), names = Object.keys(casts), list = count ? Array.from({length: count}, (_, i) => [`crowd${i}`, {speed: (i * .37) % 5.5, box: i % 3 === 0, at: [(i % 14 - 6.5) * 1.1, 0, -Math.floor(i / 14) * 1.3 + 2]}]) : names.map((n, i) => [n, {...casts[n], at: [(i - (names.length - 1) / 2) * 2, 0, 0]}]);
const people = list.map(([name, cast]) => {
  const object = clone(figure); object.position.set(...cast.at); object.rotation.y = 1.05; scene.add(object); let strip = null;
  if (!count) { const map = new THREE.DataTexture(stripes, 1, 64); map.colorSpace = THREE.SRGBColorSpace; map.wrapT = THREE.RepeatWrapping; map.repeat.y = 3; map.magFilter = THREE.LinearFilter; map.needsUpdate = true; strip = new THREE.Mesh(new THREE.PlaneGeometry(.9, 1.8), new THREE.MeshStandardMaterial({map, roughness: 1})); strip.rotation.set(-Math.PI / 2, 0, 1.05); strip.position.set(...cast.at); strip.receiveShadow = true; scene.add(strip); }
  const anim = plain ? new Plain(object) : new Animator(object, clips, {move: {Idle: 0, Walk: 1.6, Run: 5}, states: {jump: {clip: 'Jump', once: true, when: v => v.up > 0}, fall: {clip: 'Fall', when: v => v.up !== undefined && v.up !== null && v.up <= 0}, land: {clip: 'Land', whole: true, when: v => v.landed}}});
  if (cast.act) cast.act(anim); anim.on('Punch', .26, () => hits.push(name)); return {name, cast, object, anim, strip, v: {speed: cast.speed, up: null, landed: false}, y: 0};
});

let t = 0, spent = 0, frames = 0, worst = 0;
function step(dt) {
  t += dt; for (const p of people) {
    const {cast, anim, v} = p; v.landed = false; if (cast.box && Math.floor(t / 1.1) !== Math.floor((t - dt) / 1.1)) anim.play('Punch', {part: 'upper'});
    if (cast.jump) { if (v.up === null && t % 1.8 < dt) v.up = 3.6; else if (v.up !== null) { v.up -= 9.8 * dt; p.y += v.up * dt; if (p.y <= 0) { p.y = 0; v.up = null; v.landed = true; } } p.object.position.y = p.y; }
    if (p.strip) p.strip.material.map.offset.y = (p.strip.material.map.offset.y + cast.speed * dt / 1.8 * 3) % 1;
  }
  const at = performance.now(); for (const {anim, v} of people) anim.update(dt, v); const ms = performance.now() - at; spent += ms; worst = Math.max(worst, ms); frames++;
}
for (let i = 0, n = Math.round(60 * Number(query.get('at') ?? 2)); i < n; i++) step(1 / 60);
const one = people.find(p => p.name === query.get('view')); if (one) { camera.position.set(one.cast.at[0] + .6, 1.5, 5); camera.lookAt(one.cast.at[0], .95, 0); } else if (count) { camera.position.set(0, 7, 20); camera.lookAt(0, .5, -2); } else { camera.position.set(0, 2.6, 16.6 / (2 * Math.tan(Math.PI / 12) * camera.aspect)); camera.lookAt(0, .85, 0); }
globalThis.__at = when => { while (t < when - 1e-6) step(1 / 60); renderer.render(scene, camera); return renderer.domElement.toDataURL(); };
const sum = () => { let h = 2166136261; for (const {object} of people) object.traverse(o => { if (o.isBone) for (const v of o.quaternion.toArray()) h = Math.imul(h ^ Math.round(v * 1e4), 16777619); }); return (h >>> 0).toString(16); };
const say = () => console.log(`MOVES ${people.length} at ${t.toFixed(2)} hits ${hits.length} ${people.at(-1).anim.state ?? ''} sum ${sum()} ms mean ${(spent / frames).toFixed(3)} worst ${worst.toFixed(2)} GL error ${renderer.getContext().getError()}`);
let drawn = 0; renderer.setAnimationLoop(() => { if (query.has('live')) step(1 / 60); renderer.render(scene, camera); if (++drawn === 5) { say(); globalThis.__done = true; } });
