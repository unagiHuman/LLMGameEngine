// animator.js with clips of other models: the figure of examples/js-character lends its walk to three bodies built here with other bones, and borrows a cheer from one of them.
// Each of the three has its own names, axes, rest pose, build and front. It needs hero.glb beside index.html (eng/binary-sdk/examples/js-character/src/hero.glb).
//   ?at=2: that moment, in steps of 1/60 s. ?view=side. ?live=1: goes on.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {Animator} from '../js/engine/animator.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(26, innerWidth / innerHeight, .1, 100); scene.background = new THREE.Color(0xaec4d0); camera.position.set(0, 1.7, 10); camera.lookAt(0, 1.1, 0);
const sun = new THREE.DirectionalLight(0xfff0dc, 3); sun.position.set(-4, 9, 7); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, {left: -6, right: 6, top: 6, bottom: -6}); scene.add(sun, new THREE.HemisphereLight(0xc0d8f0, 0x807060, 1.5));
const floor = new THREE.Mesh(new THREE.PlaneGeometry(60, 60), new THREE.MeshStandardMaterial({color: 0x7f8a86, roughness: 1})); floor.rotation.x = -Math.PI / 2; floor.receiveShadow = true; scene.add(floor);

/** A body of blocks as a loader would give it. names: of its bones; arms: how far they hang at rest; back: it looks along -z; leg, body, arm, wide: its build. */
function figure({names, arms, back = false, leg, body, arm, wide, color, tilt}) {
  const model = new THREE.Group(), at = new Map(), side = back ? -1 : 1, look = new THREE.MeshStandardMaterial({color, roughness: .7});
  const bone = (name, up, x, y, z, to, thick) => { // `to`: where its block ends; `tilt` turns every bone's own axes, as each program does it in its own way
    const b = new THREE.Bone(), turn = new THREE.Quaternion().setFromEuler(new THREE.Euler(...tilt)), place = new THREE.Vector3(x * side, y, z * side), from = at.get(up); b.name = name; at.set(name, {b, place, turn}); if (from) { b.quaternion.copy(from.turn).invert().multiply(turn); b.position.copy(place).sub(from.place).applyQuaternion(from.turn.clone().invert()); from.b.add(b); } else { b.quaternion.copy(turn); b.position.copy(place); model.add(b); }
    const end = new THREE.Vector3(to[0] * side, to[1], to[2] * side), long = end.clone().sub(place), block = new THREE.Mesh(new THREE.CapsuleGeometry(thick, Math.max(.01, long.length() - thick), 4, 12), look); block.castShadow = block.receiveShadow = true; const away = turn.clone().invert(); block.position.copy(long).multiplyScalar(.5).applyQuaternion(away); block.quaternion.copy(away).multiply(new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 1, 0), long.normalize())); b.add(block);
  };
  const [hips, chest, head, UA, LA, H, UL, LL, F] = names, foot = .07, hip = foot + leg, top = hip + body, half = arm / 2, dx = Math.cos(arms), dy = -Math.sin(arms);
  bone(hips, null, 0, hip + .06, 0, [0, hip + body * .4, 0], wide * .8); bone(chest, hips, 0, hip + body * .45, 0, [0, top, 0], wide); bone(head, chest, 0, top + .08, 0, [0, top + .3, .02], .14);
  for (const [s, n] of [[1, 'Left'], [-1, 'Right']]) {
    const S = [s * (wide + .06), top - .05]; bone(UA(n), chest, S[0], S[1], 0, [S[0] + s * dx * half, S[1] + dy * half, 0], .055); bone(LA(n), UA(n), S[0] + s * dx * half, S[1] + dy * half, 0, [S[0] + s * dx * arm, S[1] + dy * arm, 0], .045); bone(H(n), LA(n), S[0] + s * dx * arm, S[1] + dy * arm, 0, [S[0] + s * dx * (arm + .1), S[1] + dy * (arm + .1), 0], .05);
    const x = s * wide * .6; bone(UL(n), hips, x, hip, 0, [x, foot + leg / 2, .01], .075); bone(LL(n), UL(n), x, foot + leg / 2, .01, [x, foot, 0], .06); bone(F(n), LL(n), x, foot, 0, [x, .05, .16], .05);
  }
  return {scene: model, animations: [], bones: at};
}
const child = figure({names: ['Hips', 'Spine', 'Head', s => s + 'Arm', s => s + 'ForeArm', s => s + 'Hand', s => s + 'UpLeg', s => s + 'Leg', s => s + 'Foot'].map(n => typeof n === 'string' ? 'mixamorig' + n : s => 'mixamorig' + n(s)), arms: 0, back: true, leg: .42, body: .36, arm: .36, wide: .12, color: 0x3f8f6a, tilt: [0, 0, 0]});
const giant = figure({names: ['pelvis', 'spine_01', 'head', ...['upperarm', 'lowerarm', 'hand', 'thigh', 'calf', 'foot'].map(n => s => `${n}_${s[0].toLowerCase()}`)], arms: .8, leg: 1, body: .9, arm: .95, wide: .27, color: 0x8a5f9e, tilt: [1.1, .4, -2]});
const thin = figure({names: ['Bone_00', 'Bone_01', 'Bone_02', ...['A', 'B', 'C', 'D', 'E', 'F'].map(n => s => `Bone_${n}${s === 'Left' ? 1 : 2}`)], arms: 1.5, leg: 1.15, body: .5, arm: .8, wide: .1, color: 0xb07a35, tilt: [0, 1.57, .7]});
// The giant's own clip, in turns of the giant's own bones: both arms up, twice.
const times = Array.from({length: 25}, (_, i) => i / 24 * 1.2), raise = (name, sign) => { const {b, turn} = giant.bones.get(name), up = turn.clone().multiply(b.quaternion.clone().invert()); return new THREE.QuaternionKeyframeTrack(`${name}.quaternion`, times, times.flatMap(t => up.clone().invert().multiply(new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(0, 0, 1), sign * (1.6 + .35 * Math.cos(t / 1.2 * 4 * Math.PI)) * Math.min(1, t * 6, (1.2 - t) * 6))).multiply(up).multiply(b.quaternion).toArray())); };
giant.animations = [new THREE.AnimationClip('Cheer', 1.2, [raise('upperarm_l', 1), raise('upperarm_r', -1)])];

const hero = await new GLTFLoader().loadAsync('hero.glb'); hero.scene.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; }); const start = performance.now(), people = [];
for (const [file, back, own] of [[hero, 0, hero.animations], [child, Math.PI, [hero]], [giant, 0, [...giant.animations, hero]], [thin, 0, [hero]]]) {
  const stand = new THREE.Group(); stand.position.x = (people.length - 1.5) * 1.35; stand.rotation.y = back + (query.get('view') === 'side' ? Math.PI / 2 : .5); stand.add(file.scene); scene.add(stand); // the whole file among the clips: that is all
  people.push({file, anim: new Animator(file.scene, file === giant ? own : [...own, giant], {move: {idle: 0, walk: 1.6, run: 5}})});
}
const ready = performance.now() - start; let t = 0; function step() { t += 1 / 60; for (const p of people) { if (Math.abs(t % 3 - 1.5) < 1 / 121) p.anim.play('Cheer', {part: 'upper'}); p.anim.update(1 / 60, {speed: p.anim.speedOf('walk')}); } }
const sum = () => { let h = 2166136261; const v = new THREE.Vector3(); scene.updateMatrixWorld(true); for (const p of people) p.file.scene.traverse(o => { if (o.isBone) for (const x of v.setFromMatrixPosition(o.matrixWorld).toArray()) h = Math.imul(h ^ Math.round(x * 1000), 16777619); }); return (h >>> 0).toString(16); };
for (let i = Math.round((query.get('at') ?? 1) * 60); i > 0; i--) step(); globalThis.people = people; let drawn = 0;
renderer.setAnimationLoop(() => { if (query.has('live')) step(); renderer.render(scene, camera); if (++drawn === 5) { console.log(`BORROW at ${t.toFixed(2)} sum ${sum()} walks ${people.map(p => p.anim.speedOf('walk').toFixed(2)).join(' ')} made in ${ready.toFixed(0)} ms GL error ${renderer.getContext().getError()}`); globalThis.__done = true; } });
