// A character on a small test level: keyboard and mouse, a gamepad, or fingers (touch.js). The movement is character.js.
import * as THREE from 'three';
import {Character, LevelOctree, Mover} from './character.js';
import {loadModel, Model} from './model.js';
import {Poses} from './pose.js';
import {makeLevel, makeMovers} from './level.js';
import {TouchControls} from './touch.js';

const renderer = new THREE.WebGLRenderer({antialias: true});
// A phone has 3 pixels to a point: more than one sees, and much work for its GPU. 2 are enough there.
const pixelRatio = () => globalThis.matchMedia?.('(pointer: coarse)').matches ? Math.min(2, window.devicePixelRatio) : window.devicePixelRatio;
renderer.setPixelRatio(pixelRatio());
renderer.setSize(window.innerWidth, window.innerHeight);
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0xa9c4d6);
scene.fog = new THREE.Fog(0xa9c4d6, 25, 70);
const camera = new THREE.PerspectiveCamera(60, window.innerWidth / window.innerHeight, 0.1, 200);
scene.add(new THREE.HemisphereLight(0xe8f1ff, 0x6a6255, 1.4));
const sun = new THREE.DirectionalLight(0xfff0d8, 2.6);
sun.castShadow = true;
sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, {left: -14, right: 14, top: 14, bottom: -14, far: 60});
sun.shadow.normalBias = 0.03;
scene.add(sun, sun.target);

const level = makeLevel();
scene.add(level);
const world = new LevelOctree().fromGraphNode(level);     // static: build it once, after the level is in place
const moving = makeMovers();
scene.add(moving.group);
const movers = moving.meshes.map(mesh => new Mover(mesh));
const people = [[0, 4], [-2.5, 1], [8.5, 5]].map(([x, z]) => new Character(world, new THREE.Vector3(x, 0, z)));   // the player, two others
for (const person of people) { person.movers = movers; person.others = people; }
const character = people[0];

// The bodies: one file, three models, each with its own shirt. Which clip plays is model.js; feet on steps, look and lean are pose.js.
const file = await loadModel('./hero.glb');
const poses = new Poses();
const bodies = people.map((person, i) => {
  const model = poses.add(new Model(file, person));
  model.object.traverse(mesh => {
    if (mesh.material?.name !== 'shirt') return;
    mesh.material = mesh.material.clone(); mesh.material.color.set([0xd9622b, 0x3f7f5a, 0x6a5aa8][i]);
  });
  scene.add(model.object);
  return model;
});
const body = bodies[0].object;
// Everybody looks at the nearest other face within 5 m.
function lookAround() {
  for (const model of bodies) {
    let nearest = 5, other = null;
    for (const {character: c} of bodies) { const far = c.position.distanceTo(model.character.position); if (c !== model.character && far < nearest) { nearest = far; other = c; } }
    model.look = other && (model.look ?? new THREE.Vector3()).copy(other.position).setY(other.position.y + 1.5);
  }
}
character.addEventListener('land', ({speed, fall}) => {});   // the place for a sound or dust

// Input. The view: a click takes the mouse (Escape gives it back).
const keys = new Set();
let yaw = 0, pitch = 0.3;
window.addEventListener('keydown', e => { if (!e.repeat && e.code === 'Space') character.jump(); keys.add(e.code); });
window.addEventListener('keyup', e => { if (e.code === 'Space') character.releaseJump(); keys.delete(e.code); });
window.addEventListener('blur', () => { keys.clear(); character.releaseJump(); });
renderer.domElement.addEventListener('click', async () => { if (!touch.finger) try { await renderer.domElement.requestPointerLock(); } catch { } }); // refused in some frames of other sites: then a held button turns the view
document.addEventListener('mousemove', e => { if (document.pointerLockElement || e.buttons & 1) turn(e.movementX * 0.0025, e.movementY * 0.0025); });
function turn(x, y) { yaw -= x; pitch = THREE.MathUtils.clamp(pitch + y, -0.6, 1.3); }
const touch = new TouchControls(renderer.domElement, {turn, jump: () => character.jump(), release: () => character.releaseJump()});
let jumpHeld = false;
// A frame of another site may refuse gamepads (it throws); one with an unknown layout is left alone.
function gamepad() { try { return [...navigator.getGamepads?.() ?? []].find(p => p?.mapping === 'standard' && p.axes.length >= 4 && p.buttons.length > 4); } catch { return null; } }
function readInput(dt) {
  let x = keys.has('KeyD') - keys.has('KeyA'), y = keys.has('KeyS') - keys.has('KeyW');
  let run = keys.has('ShiftLeft') || keys.has('ShiftRight');
  x += touch.x; y += touch.y; run ||= touch.run;
  const pad = gamepad();
  if (pad) {
    const stick = (h, v) => {                       // nothing in the middle 15%, then from 0 to 1
      const length = Math.hypot(h, v), use = Math.min(1, Math.max(0, (length - 0.15) / 0.8));
      return length ? [h / length * use, v / length * use] : [0, 0];
    };
    const move = stick(pad.axes[0], pad.axes[1]), look = stick(pad.axes[2], pad.axes[3]);
    x += move[0]; y += move[1];
    turn(look[0] * 2.8 * dt, look[1] * 2 * dt);
    run ||= pad.buttons[4].pressed;                 // LB
    if (pad.buttons[0].pressed && !jumpHeld) character.jump();   // A
    if (!pad.buttons[0].pressed && jumpHeld) character.releaseJump();
    jumpHeld = pad.buttons[0].pressed;
  }
  // From the camera's view to the level.
  return {x: x * Math.cos(yaw) + y * Math.sin(yaw), z: y * Math.cos(yaw) - x * Math.sin(yaw), run};
}

// The camera: behind the character, in front of walls, and near enough that no wall hides the body. It moves in at once and
// out again slowly.
const head = new THREE.Vector3(), back = new THREE.Vector3(), ray = new THREE.Ray();
const point = new THREE.Vector3(), to = new THREE.Vector3(), bodyRay = new THREE.Ray();
let distance = 4.5, headY = null;
// Whether shoulders and hips can be seen from this far behind the head (and a little below it: room under the camera).
function seesBody(far) {
  for (const [side, height] of [[-0.25, 1.2], [0.25, 1.2], [-0.15, 0.8], [0.15, 0.8]]) {
    point.copy(character.position); point.x += Math.cos(yaw) * side; point.y += height; point.z -= Math.sin(yaw) * side;
    to.copy(head).addScaledVector(back, far).sub(point); to.y -= 0.12;
    const length = to.length(), hit = world.rayIntersect(bodyRay.set(point, to.normalize()));
    if (hit && hit.distance < length) return false;
  }
  return true;
}
// The most room up to `far` that shows the body. Not nearer than 1.5 m: behind a low wall the head over it is enough.
function roomForBody(far) {
  if (far <= 1.5 || seesBody(far)) return far;
  let near = 1.5;
  for (let i = 0; i < 7; i++) { const middle = (near + far) / 2; if (seesBody(middle)) near = middle; else far = middle; }
  return near;
}
function moveCamera(dt) {
  headY ??= character.position.y;
  headY += (character.position.y - headY) * (1 - Math.exp(-14 * dt));   // steps do not shake the view
  head.set(character.position.x, headY + 1.45, character.position.z);
  back.set(Math.sin(yaw) * Math.cos(pitch), Math.sin(pitch), Math.cos(yaw) * Math.cos(pitch));
  ray.set(head, back);
  const hit = world.rayIntersect(ray), room = roomForBody(Math.max(0.4, Math.min(4.5, hit ? hit.distance - 0.25 : 4.5)));
  distance = room < distance ? room : distance + (room - distance) * (1 - Math.exp(-4 * dt));
  camera.position.copy(head).addScaledVector(back, distance);
  camera.lookAt(head);
  body.visible = distance > 0.8;
}

window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(pixelRatio()); // another monitor, or the browser's zoom
  renderer.setSize(window.innerWidth, window.innerHeight);
  touch.draw();
});

let last = null, time = 0;
renderer.setAnimationLoop(now => {
  const dt = last === null ? 0 : Math.min((now - last) / 1000, 0.1);
  last = now;
  time += dt;
  moving.move(time, people);                               // first what moves, then who stands on it
  character.update(dt, readInput(dt));
  people[1].update(dt);                                    // stands there; the other walks in a circle
  const x = 6 + 2.5 * Math.cos(time * 0.6) - people[2].feet.x, z = 5 + 2.5 * Math.sin(time * 0.6) - people[2].feet.z, far = Math.max(1, Math.hypot(x, z));
  people[2].update(dt, {x: x / far, z: z / far});
  lookAround();
  poses.update(dt);

  sun.position.copy(character.position).add(new THREE.Vector3(9, 18, 7));
  sun.target.position.copy(character.position);
  moveCamera(dt);
  renderer.render(scene, camera);
});
