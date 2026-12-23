// A character on a small test level: keyboard and mouse, or a gamepad. The movement is character.js.
import * as THREE from 'three';
import {Character, LevelOctree, Mover} from './character.js';
import {makeLevel, makeMovers} from './level.js';

const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(window.devicePixelRatio);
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

// A body: a capsule with limbs that swing with the distance walked. Put your model here.
const dark = new THREE.MeshStandardMaterial({color: 0x2f3b4a, roughness: 0.8}), skin = new THREE.MeshStandardMaterial({color: 0xe6b48c, roughness: 0.7});
function makeBody(character, color) {
  const body = new THREE.Group(), limbs = [], cloth = new THREE.MeshStandardMaterial({color, roughness: 0.8});
  const part = (geometry, material, x, y, z) => {
    const mesh = new THREE.Mesh(geometry, material);
    mesh.position.set(x, y, z); mesh.castShadow = true; body.add(mesh); return mesh;
  };
  part(new THREE.CapsuleGeometry(0.21, 0.36, 6, 16), cloth, 0, 1.05, 0);
  part(new THREE.SphereGeometry(0.17, 20, 14), skin, 0, 1.53, 0);
  part(new THREE.BoxGeometry(0.2, 0.06, 0.08), dark, 0, 1.56, 0.14);
  for (const [x, y, length, radius, material, phase] of [[-0.11, 0.8, 0.62, 0.085, dark, 0], [0.11, 0.8, 0.62, 0.085, dark, Math.PI],
    [-0.29, 1.27, 0.46, 0.06, cloth, Math.PI], [0.29, 1.27, 0.46, 0.06, cloth, 0]]) {
    const geometry = new THREE.CapsuleGeometry(radius, length, 4, 10).translate(0, -length / 2, 0);
    limbs.push([part(geometry, material, x, y, 0), phase]);
  }
  scene.add(body);
  let walked = 0, lean = 0, squash = 0;
  character.addEventListener('land', ({speed}) => { squash = Math.min(0.25, speed * 0.02); });   // the place for a sound or dust
  const update = dt => {
    const speed = Math.hypot(character.velocity.x, character.velocity.z);   // on a platform: relative to it
    body.position.copy(character.position);
    body.rotation.y += character.turned;
    if (speed > 0.2) {
      const to = Math.atan2(character.velocity.x, character.velocity.z) - body.rotation.y;
      body.rotation.y += Math.atan2(Math.sin(to), Math.cos(to)) * (1 - Math.exp(-14 * dt));
    }
    walked += speed * dt;
    lean += ((character.grounded ? Math.min(1, speed / 5) : 0.5) - lean) * (1 - Math.exp(-12 * dt));
    for (const [limb, phase] of limbs) limb.rotation.x = Math.sin(walked * 3.2 + phase) * 0.8 * lean;
    squash *= Math.exp(-10 * dt);
    body.scale.set(1 + squash / 2, 1 - squash, 1 + squash / 2);
  };
  return {body, update};
}
const bodies = [0xd9622b, 0x3f7f5a, 0x6a5aa8].map((color, i) => makeBody(people[i], color)), body = bodies[0].body;

// Input. The view: a click takes the mouse (Escape gives it back).
const keys = new Set();
let yaw = 0, pitch = 0.3;
window.addEventListener('keydown', e => { if (!e.repeat && e.code === 'Space') character.jump(); keys.add(e.code); });
window.addEventListener('keyup', e => { if (e.code === 'Space') character.releaseJump(); keys.delete(e.code); });
window.addEventListener('blur', () => { keys.clear(); character.releaseJump(); });
renderer.domElement.addEventListener('click', () => renderer.domElement.requestPointerLock());
document.addEventListener('mousemove', e => { if (document.pointerLockElement) turn(e.movementX * 0.0025, e.movementY * 0.0025); });
function turn(x, y) { yaw -= x; pitch = THREE.MathUtils.clamp(pitch + y, -0.6, 1.3); }
let jumpHeld = false;
function readInput(dt) {
  let x = keys.has('KeyD') - keys.has('KeyA'), y = keys.has('KeyS') - keys.has('KeyW');
  let run = keys.has('ShiftLeft') || keys.has('ShiftRight');
  const pad = navigator.getGamepads().find(p => p);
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
  renderer.setSize(window.innerWidth, window.innerHeight);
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
  for (const {update} of bodies) update(dt);

  sun.position.copy(character.position).add(new THREE.Vector3(9, 18, 7));
  sun.target.position.copy(character.position);
  moveCamera(dt);
  renderer.render(scene, camera);
});
