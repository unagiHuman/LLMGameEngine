// A small arena over the internet with Colyseus: W A S D to move, the mouse to aim, hold the button to shoot.
//   ?server=ws://...  another server     ?bot  plays by itself
import * as THREE from 'three';
import {Client, Predict} from '@colyseus/sdk';
import {LIFE, SIZE, move, walls} from './arena.js';

const query = new URLSearchParams(location.search), say = document.getElementById('state');
const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(devicePixelRatio);
renderer.shadowMap.enabled = true;
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(45, 1, .1, 100);
scene.background = new THREE.Color(0x20262b);
camera.position.set(0, 25, 15); camera.lookAt(0, 0, 1);
const resize = () => { renderer.setSize(innerWidth, innerHeight); camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); };
addEventListener('resize', resize); resize();

scene.add(new THREE.HemisphereLight(0xdfeaf2, 0x4a4238, 1.6));
const sun = new THREE.DirectionalLight(0xfff0d8, 2.4);
sun.position.set(8, 18, 6); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, {left: -16, right: 16, top: 16, bottom: -16});
scene.add(sun);
const block = (w, h, d, color) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), new THREE.MeshStandardMaterial({color, roughness: .85})); m.castShadow = m.receiveShadow = true; scene.add(m); return m; };
block(SIZE * 2, .4, SIZE * 2, 0x6f7f72).position.y = -.2;
for (const b of walls) block(b.w, 1.4, b.d, 0xb98d5f).position.set(b.x, .7, b.z);

const bodies = new Map(); // player's id -> what stands on the field
function body(id, mine) {
  const g = new THREE.Group(), color = mine ? 0x3f9de0 : 0xe0574a;
  const torso = new THREE.Mesh(new THREE.CapsuleGeometry(.42, .7, 6, 16), new THREE.MeshStandardMaterial({color, roughness: .5}));
  const barrel = new THREE.Mesh(new THREE.BoxGeometry(.9, .16, .16), new THREE.MeshStandardMaterial({color: 0x22282c}));
  torso.position.y = .8; barrel.position.set(.6, .9, 0); torso.castShadow = barrel.castShadow = true;
  g.add(torso, barrel); scene.add(g); bodies.set(id, g);
  return g;
}
const shots = [];
function shot(id, aim, far, hit) {
  const from = bodies.get(id);
  if (!from) return;
  const m = new THREE.Mesh(new THREE.BoxGeometry(far, .06, .06), new THREE.MeshBasicMaterial({color: hit ? 0xffd34d : 0xf4f0e0, transparent: true}));
  m.position.set(from.position.x + Math.cos(aim) * far / 2, .9, from.position.z + Math.sin(aim) * far / 2); m.rotation.y = -aim;
  scene.add(m); shots.push(m);
}

const keys = new Set(), ray = new THREE.Raycaster(), ground = new THREE.Plane(new THREE.Vector3(0, 1, 0), -.9), point = new THREE.Vector3(1, 0, 0), pointer = new THREE.Vector2(), origin = new THREE.Vector3();
let firing = false;
addEventListener('keydown', e => keys.add(e.code));
addEventListener('keyup', e => keys.delete(e.code));
addEventListener('blur', () => { keys.clear(); firing = false; });
addEventListener('pointermove', e => pointer.set(e.clientX / innerWidth * 2 - 1, 1 - e.clientY / innerHeight * 2));
addEventListener('pointerdown', () => { firing = true; });
addEventListener('pointerup', () => { firing = false; });

let play = null; // {room, predict, input, me, self} once the server answered
async function join() {
  const address = query.get('server') ?? 'ws://localhost:2567';
  try {
    const room = await new Client(address).joinOrCreate('arena');
    while (!room.state?.players?.get(room.sessionId)) await new Promise(r => setTimeout(r, 10));
    const predict = Predict.get(room, {mode: 'lerp', delay: 100}), input = room.input(), self = room.state.players.get(room.sessionId);
    predict.attachAll('players', {mode: 'lerp', fields: ['x', 'z']}); // the others: a moment ago, but smooth
    // This player moves at once; the server's answer corrects it.
    const me = predict.reconciler(self, {input, step: (time, p, i) => move(p, i, time.dt), fields: ['x', 'z', 'vx', 'vz'], smoothMs: 65});
    room.onMessage('shot', s => shot(s.id, s.aim, s.far, s.hit));
    room.onLeave(() => { play = null; say.textContent = '切れました。つなぎ直しています'; setTimeout(join, 2000); });
    for (const g of bodies.values()) scene.remove(g);
    bodies.clear();
    play = {room, predict, input, me, self};
  } catch (e) {
    say.textContent = `サーバー ${address} につながりません。node server.mjs を動かしてください`;
    setTimeout(join, 2000);
  }
}
join();

function steer(data, now) {
  const {room} = play, here = bodies.get(room.sessionId)?.position ?? origin; // as last drawn: places are read after the inputs are sent
  if (query.has('bot')) {
    const other = [...bodies].find(([id]) => id !== room.sessionId)?.[1].position;
    data.x = Math.sign(Math.round(Math.sin(now / 900 + here.z))); data.z = Math.sign(Math.round(Math.cos(now / 1300)));
    if (other) data.aim = Math.atan2(other.z - here.z, other.x - here.x);
    data.fire = !!other;
    return;
  }
  const held = (...k) => k.some(c => keys.has(c));
  data.x = held('KeyD', 'ArrowRight') - held('KeyA', 'ArrowLeft'); data.z = held('KeyS', 'ArrowDown') - held('KeyW', 'ArrowUp');
  ray.setFromCamera(pointer, camera);
  if (ray.ray.intersectPlane(ground, point)) data.aim = Math.atan2(point.z - here.z, point.x - here.x);
  data.fire = firing;
}

renderer.setAnimationLoop(now => {
  if (play) {
    const {room, predict, input, self} = play;
    for (let n = predict.tick(now); n > 0; n--) { steer(input.data, now); input.send(); }
    for (const [id, p] of room.state.players) {
      const g = bodies.get(id) ?? body(id, p === self);
      g.position.set(predict.value(p, 'x'), 0, predict.value(p, 'z'));
      g.rotation.y = -(p === self ? input.data.aim : p.aim);
    }
    for (const [id, g] of bodies) if (!room.state.players.has(id)) { scene.remove(g); bodies.delete(id); }
    say.textContent = `体力 ${'●'.repeat(self.life)}${'○'.repeat(Math.max(0, LIFE - self.life))}　倒した数 ${self.score}　${room.state.players.size} 人`;
  }
  for (let i = shots.length; i-- > 0;) {
    const m = shots[i]; m.material.opacity -= .12;
    if (m.material.opacity <= 0) { scene.remove(m); m.geometry.dispose(); m.material.dispose(); shots.splice(i, 1); }
  }
  renderer.render(scene, camera);
});
