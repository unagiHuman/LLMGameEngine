// cutscene.js in a game: an elder opens the gate. The game goes on underneath: its camera follows the hero, and its mixers play "stand".
//   ?at=6.5: as it is 6.5 s after the beginning. ?skip=1: skipped after 2 s. ?play=1: as a player sees it (click: next line, Escape: skip).
import * as THREE from 'three';
import {Cutscene} from '../js/engine/cutscene.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; document.body.prepend(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, innerWidth / innerHeight, .1, 200), sun = new THREE.DirectionalLight(0xffd9a8, 3); scene.background = new THREE.Color(0x2c3e58); scene.fog = new THREE.Fog(0x2c3e58, 18, 60);
sun.position.set(-9, 12, 8); sun.castShadow = true; Object.assign(sun.shadow.camera, {left: -14, right: 14, top: 14, bottom: -14}); sun.shadow.mapSize.set(2048, 2048); scene.add(sun, new THREE.HemisphereLight(0x9fb8e0, 0x3a4030, 1.3));
const solid = (geometry, colour, parent, x = 0, y = 0, z = 0) => { const m = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({color: colour, roughness: .85})); m.castShadow = m.receiveShadow = true; m.position.set(x, y, z); parent.add(m); return m; };
solid(new THREE.BoxGeometry(60, 1, 60), 0x55684a, scene, 0, -.5); for (const x of [-9, 9]) solid(new THREE.BoxGeometry(12, 5, 1.2), 0x7d7a74, scene, x, 2.5, -8); for (const x of [-3.4, 3.4]) solid(new THREE.BoxGeometry(1.2, 6, 1.8), 0x8b877f, scene, x, 3, -8);
const gate = new THREE.Group(); gate.position.set(0, 0, -8); scene.add(gate); for (let i = 0; i < 7; i++) solid(new THREE.BoxGeometry(.75, 4.4, .3), 0x7a5232, gate, -2.4 + i * .8, 2.2); for (const y of [1, 3.4]) solid(new THREE.BoxGeometry(5.6, .3, .45), 0x3b3f45, gate, 0, y);
const lamp = new THREE.PointLight(0xffb060, 0, 14, 1.5); lamp.position.set(0, 3, -9.5); scene.add(lamp);

/** A figure of capsules whose arms and head have names, for the clips. */
function figure(coat, hair, height) {
  const g = new THREE.Group(), body = new THREE.Group(); body.name = 'body'; g.add(body); solid(new THREE.CapsuleGeometry(.32, .8, 6, 16), coat, body, 0, .75); const head = new THREE.Group(); head.name = 'head'; head.position.y = 1.62; body.add(head); solid(new THREE.SphereGeometry(.24, 20, 14), 0xe2b893, head); solid(new THREE.SphereGeometry(.25, 20, 14, 0, 7, 0, 1.5), hair, head, 0, .03, -.03);
  for (const [name, x] of [['left', .4], ['right', -.4]]) { const arm = new THREE.Group(); arm.name = name; arm.position.set(x, 1.3, 0); body.add(arm); solid(new THREE.CapsuleGeometry(.09, .5, 4, 10), coat, arm, 0, -.32); } g.scale.setScalar(height); scene.add(g); return g;
}
const turn = (name, times, angles, axis = [1, 0, 0]) => new THREE.QuaternionKeyframeTrack(`${name}.quaternion`, times, angles.flatMap(a => new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(...axis), a).toArray()));
const stand = new THREE.AnimationClip('stand', -1, [new THREE.VectorKeyframeTrack('body.position', [0, 1, 2], [0, 0, 0, 0, .03, 0, 0, 0, 0]), turn('left', [0, 2], [0, 0]), turn('right', [0, 2], [0, 0]), turn('head', [0, 2], [0, 0])]);
const walk = new THREE.AnimationClip('walk', -1, [new THREE.VectorKeyframeTrack('body.position', [0, .2, .4, .6, .8], [0, 0, 0, 0, .06, 0, 0, 0, 0, 0, .06, 0, 0, 0, 0]), turn('left', [0, .2, .6, .8], [0, .7, -.7, 0]), turn('right', [0, .2, .6, .8], [0, -.7, .7, 0]), turn('head', [0, .8], [0, 0])]);
const point = new THREE.AnimationClip('point', -1, [turn('right', [0, .5, 1.6, 2.1], [0, -1.7, -1.7, 0]), turn('left', [0, 2.1], [0, 0]), turn('head', [0, .5, 1.6, 2.1], [0, .25, .25, 0])]);
const nod = new THREE.AnimationClip('nod', -1, [turn('head', [0, .25, .5, .75, 1], [0, .4, 0, .3, 0]), turn('left', [0, 1], [0, 0]), turn('right', [0, 1], [0, 0])]);
const hero = figure(0x3f6fb0, 0x5a3a22, 1), elder = figure(0x8c5a78, 0xe8e6e0, .92); hero.position.set(1, 0, 6); hero.rotation.y = Math.PI; elder.position.set(-2, 0, -4); elder.rotation.y = .4;
const mixers = [hero, elder].map(o => { const m = new THREE.AnimationMixer(o); m.clipAction(stand).play(); return m; });

const listener = new THREE.AudioListener(); camera.add(listener); const said = [];
/** A short tone, so that the page needs no files. */
const tone = (name, seconds, pitch) => { const a = new THREE.Audio(listener), rate = 22050, buffer = listener.context.createBuffer(1, seconds * rate, rate), d = buffer.getChannelData(0); for (let i = 0; i < d.length; i++) d[i] = Math.sin(i / rate * pitch * 2 * Math.PI) * Math.sin(Math.PI * i / d.length) * .1; a.setBuffer(buffer); const play = a.play; a.play = function () { said.push(name); return play.call(this); }; return a; };
const music = tone('music', 6, 110), voice = tone('voice', 2.2, 220), creak = tone('creak', 2.5, 60), log = [];

const intro = new Cutscene(camera, {bars: .11, hide: ['#hud']});
intro.sound(music, {volume: .5, fade: 1}, 0).fadeOut({duration: 0}).fadeIn({duration: 1})
  .shot({from: [0, 7, 12], to: [3, 3, 5], look: hero, lookTo: elder, duration: 4}, 0)
  .along(hero, [[1.5, 0, 2], [0, 0, -1.6]], {duration: 3.6}, .4).act(mixers[0], walk, {loop: true, duration: 3.6}, '<')
  .label('talk', 4)
  .shot({from: [1.6, 1.9, -1.2], look: () => elder.position.clone().setY(1.45), fov: 32, shake: .01, duration: 3}, 'talk').say('長老', 'よく来たな。\n門の向こうに、火をおこす場所がある。', {voice}, 'talk+=.2').act(mixers[1], point, {}, '<.4')
  .shot({on: elder, from: [.9, 2, -1.6], look: [0, 1.3, 3], fov: 40, duration: 2}).say('あなた', '鹿の肉を焼いてもいいですか？', '<').act(mixers[0], nod, {}, '<.2')
  .label('open').call(({skipped}) => log.push(skipped ? 'open (skipped)' : 'open')).sound(creak).to(gate.position, {y: 4.6, duration: 2.5, ease: 'power2.inOut'}).to(lamp, {intensity: 60, duration: 2}, '<.5').shot({from: [0, 1.2, 1], to: [0, 2.2, -3], look: [0, 2.4, -9], fov: 55, fovTo: 45, shake: .04, duration: 3}, 'open')
  .back({duration: 1.2});

// ---------------------------------------------------------------- the game
const behind = new THREE.Vector3(), at = new THREE.Vector3(); let t = 0;
function step() { t++; for (const m of mixers) m.update(1 / 60); behind.set(1.2, 3.2, 6.5).add(hero.position); camera.position.copy(behind); camera.lookAt(at.copy(hero.position).setY(1.4)); intro.update(1 / 60); }
const bones = [hero, elder].flatMap(o => ['body', 'head', 'left', 'right'].map(n => o.getObjectByName(n)));
function mark() { let h = 2166136261; const say = v => { for (const c of String(v)) h = Math.imul(h ^ c.charCodeAt(0), 16777619); }; for (const o of [hero, elder, gate, camera, ...bones]) { say(o.position.toArray().map(v => v.toFixed(5) + 0)); say(o.quaternion.toArray().map(v => v.toFixed(5) + 0)); } say(camera.fov.toFixed(4)); say(lamp.intensity.toFixed(4)); say(document.querySelector('.cutscene-text')?.textContent ?? ''); return h >>> 0; }

for (let i = 0; i < 30; i++) step(); let over = null; intro.play().then(r => { over = r; });
if (query.get('play')) { addEventListener('keydown', e => { if (e.key === 'Escape') intro.skip(); }); addEventListener('click', () => intro.next()); renderer.setAnimationLoop(() => { step(); renderer.render(scene, camera); }); } else {
  const until = Number(query.get('at') ?? 99); if (query.get('skip')) { for (let i = 0; i < 120; i++) step(); intro.skip(); step(); while (t < 30 + 60 * until && t < 30 + 60 * 20) step(); } else for (let i = 0; i < 60 * Math.min(until, 20); i++) step();
  await null; console.log(`GATE at ${intro.time.toFixed(3)} of ${intro.duration.toFixed(3)} playing ${intro.playing} over ${JSON.stringify(over)} mark ${mark()} sounds ${said} calls ${log} hud ${document.querySelector('#hud').style.visibility || 'seen'} overlay ${document.querySelectorAll('.cutscene').length}`);
  let frames = 0; renderer.setAnimationLoop(() => { renderer.render(scene, camera); if (++frames === 5) globalThis.__done = true; });
}
