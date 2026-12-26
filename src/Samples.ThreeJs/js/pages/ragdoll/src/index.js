// ragdoll.js in a scene: the figure of examples/js-character falls on flat ground, down stairs, on a slope, against a wall, over a box, off a roof; one just sinks down.
// It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb), or ?model=<a skinned .glb>&size=<scale>.
//   ?at=1.2: that moment, in steps of 1/60 s (the same picture each time). ?only=stairs,roof. ?bones=1: the capsules. ?rise=3: gets up at 3 s. ?crowd=40 (&apart=2.5: so that they do not touch). ?pile=16: close together, towards the middle, one walks into them. ?view=<name>. ?live=1: goes on. ?js=1: not in C#, also in the exe.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {clone} from 'three/addons/utils/SkeletonUtils.js';
import {Ragdoll} from '../js/engine/ragdoll.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(38, innerWidth / innerHeight, .1, 200); scene.background = new THREE.Color(0xaec4d0); scene.fog = new THREE.Fog(0xaec4d0, 25, 80);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(-6, 10, 7); sun.castShadow = true; sun.shadow.mapSize.set(4096, 4096); Object.assign(sun.shadow.camera, {left: -14, right: 14, top: 10, bottom: -10}); scene.add(sun, new THREE.HemisphereLight(0xc0d8f0, 0x807060, 1.3));

const level = new THREE.Group(); scene.add(level); const box = (x, y, z, w, h, d, color) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), new THREE.MeshStandardMaterial({color, roughness: .9})); m.position.set(x, y + h / 2, z); m.castShadow = m.receiveShadow = true; level.add(m); return m; };
box(0, -1, 0, 60, 1, query.has('crowd') ? 200 : 40, 0x8f978c); for (let i = 0; i < 8; i++) box(-6, 0, -2.6 + .3 * (7 - i), 1.8, .2 * (i + 1), .3, 0x5f8297); box(-6, 0, -3.7, 1.8, 1.6, 1.9, 0x5f8297);
const slope = box(-3, 0, -2.2, 1.8, .3, 5, 0xc7a468); slope.rotation.x = .5; slope.position.y = .9; box(0, 0, -2.4, 1.8, 2.2, .3, 0x9aa39a); box(3, 0, -.9, 1.2, .5, .5, 0xb45a48); box(6, 0, -2.6, 1.8, 2, 2, 0x76808c);

// Who falls, where it stands, which way it looks, and the blow (m/s, and how high it hits).
const casts = {flat: {at: [-9, 0, .5], push: [0, .5, -3.2], high: 1.25}, stairs: {at: [-6, 1.6, -3.1], push: [0, .3, 2.6], high: 1.3, turn: Math.PI}, slope: {at: [-3, 2.0, -3.9], push: [.4, 0, 1.6], high: 1.1, turn: Math.PI / 2}, wall: {at: [0, 0, -.9], push: [0, .8, -4.5], high: 1.1}, box: {at: [3, 0, .3], push: [0, 0, -3], high: 1.2, turn: Math.PI}, roof: {at: [6, 2, -1.95], push: [.3, .5, 2], high: 1.4}, sink: {at: [9, 0, .5]}};
const {scene: figure, animations} = await new GLTFLoader().loadAsync(query.get('model') ?? 'hero.glb'); figure.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; }); figure.scale.setScalar(Number(query.get('size') ?? 1)); const clip = query.get('clip') ?? 'idle', moves = animations.find(a => a.name.toLowerCase() === clip) ?? animations[0];
if (query.has('js')) globalThis.__engineRagdolls = undefined;
const far = Number(query.get('apart') ?? 1); let list = Object.entries(casts); if (query.has('crowd')) list = Array.from({length: Number(query.get('crowd'))}, (_, i) => [`crowd${i}`, {at: [(i % 10 - 4.5) * 1.3 * far, 0, 1 + Math.floor(i / 10) * 1.2 * far], push: [Math.sin(i * 2.4) * 2.5, .5, Math.cos(i * 2.4) * 2.5], high: 1 + (i % 4) * .15}]); const pile = Number(query.get('pile') ?? 0); if (pile) { const wide = Math.ceil(Math.sqrt(pile)); list = Array.from({length: pile}, (_, i) => { const x = (i % wide - (wide - 1) / 2) * .6, z = (Math.floor(i / wide) - (wide - 1) / 2) * .6; return [`pile${i}`, {at: [x, 0, z + 3], push: [-x * 1.4, .3, -z * 1.4], high: 1.2, turn: i * 2.4}]; }); if (query.has('walk')) list.push(['walker', {at: [-6, 0, 3], turn: Math.PI / 2, walks: true}]); } if (query.has('only')) list = list.filter(([n]) => query.get('only').split(',').includes(n));
const people = list.map(([name, cast], i) => { const model = clone(figure); model.position.set(...cast.at); model.rotation.y = cast.turn ?? 0; scene.add(model); const mixer = new THREE.AnimationMixer(model); if (moves) mixer.clipAction(moves).play().time = i * .37 % moves.duration; mixer.update(0); const doll = new Ragdoll(model, {level}); if (query.has('bones')) scene.add(doll.helper()); return {name, cast, model, mixer, doll}; });

const times = []; let t = 0, spent = 0, worst = 0, frames = 0; const rise = Number(query.get('rise') ?? Infinity);
function step(dt) {
  t += dt; for (const {cast, model, mixer, doll} of people) {
    if (cast.walks) { model.position.x += 1.5 * dt; mixer.update(dt); continue; }
    if (t >= .1 && t - dt < .1) { const at = cast.push && new THREE.Vector3(0, cast.high, 0).add(model.position); doll.fall(cast.push ? {at, push: cast.push} : {}); }
    if (t >= rise && t - dt < rise) { const p = doll.position; model.position.set(p.x, Math.max(0, p.y - .25), p.z); doll.rise(.8); } mixer.update(dt);
  }
  const at = performance.now(); for (const {doll} of people) doll.update(dt); const ms = performance.now() - at; spent += ms; worst = Math.max(worst, ms); frames++; times.push(ms);
}
const steps = Math.round(60 * Number(query.get('at') ?? 1)); for (let i = 0; i < steps; i++) step(1 / 60);
const one = pile ? null : casts[query.get('view')]; if (one) { camera.position.set(one.at[0] + 2.4, 2.2, one.at[2] + 4.6); camera.lookAt(one.at[0], one.at[1] * .5 + .5, one.at[2] + .2); } else { camera.position.set(0, 6.5, 17); camera.lookAt(0, .6, -.8); if (pile) { camera.position.set(0, 3.2, 9.5); camera.lookAt(0, .4, 3); } }
globalThis.__at = when => { while (t < when - 1e-6) step(1 / 60); renderer.render(scene, camera); return renderer.domElement.toDataURL(); };
// All numbers of all bodies in one: the same in C# and in JavaScript.
const sum = () => { let h = 2166136261; for (const {doll} of people) if (doll.solve) for (const byte of new Uint8Array(Float64Array.from(doll.solve.B).buffer)) h = Math.imul(h ^ byte, 16777619); return (h >>> 0).toString(16); };
const say = () => console.log(`RAGDOLL ${people.map(({name, doll}) => `${name} ${doll.state}${doll.still ? ' still' : ''} ${doll.position.toArray().map(v => v.toFixed(3)).join(',')}`).slice(0, 8).join(' | ')} ${people[0].doll.solve?.queue ? 'C#' : 'JavaScript'} sum ${sum()} ms mean ${(spent / frames).toFixed(3)} worst ${worst.toFixed(2)} last 30: ${times.slice(-30).sort((a, b) => a - b)[15]?.toFixed(2)} calls ${renderer.info.render.calls}`);
let drawn = 0; renderer.setAnimationLoop(() => { if (query.has('live')) step(1 / 60); renderer.render(scene, camera); if (++drawn === 5) { say(); globalThis.__done = true; } });
