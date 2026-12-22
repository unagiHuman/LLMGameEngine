// Collect the crystals with the fox. Left thumb: the stick. Right thumb: jump, or drag the view. Keyboard and mouse work too.
import * as THREE from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';

const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x9cc7e6);
scene.fog = new THREE.Fog(0x9cc7e6, 18, 55);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 200);
camera.position.set(0, 6, 10);
const controls = new OrbitControls(camera, renderer.domElement);
controls.enablePan = false; controls.maxPolarAngle = 1.45; controls.minDistance = 4; controls.maxDistance = 25;

scene.add(new THREE.HemisphereLight(0xdfeeff, 0x5a6b3a, 1.3));
const sun = new THREE.DirectionalLight(0xfff0d8, 3);
sun.position.set(8, 14, 6); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, {left: -16, right: 16, top: 16, bottom: -16, near: 1, far: 50});
sun.shadow.bias = -0.0005; sun.shadow.normalBias = 0.03;
scene.add(sun);
const ground = new THREE.Mesh(new THREE.CircleGeometry(60, 64), new THREE.MeshStandardMaterial({color: 0x6f9a4c, roughness: 1}));
ground.rotation.x = -Math.PI / 2; ground.receiveShadow = true; scene.add(ground);

let seed = 7; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
const trunk = new THREE.CylinderGeometry(0.15, 0.22, 1.2), leaf = new THREE.ConeGeometry(1, 2.6, 9);
const trunks = new THREE.InstancedMesh(trunk, new THREE.MeshStandardMaterial({color: 0x6b4a2f}), 60);
const leaves = new THREE.InstancedMesh(leaf, new THREE.MeshStandardMaterial({color: 0x2f6b3a, roughness: 0.9}), 60);
for (let i = 0; i < 60; i++) {
  const a = rnd() * 6.283, d = 13 + rnd() * 24, m = new THREE.Matrix4();
  trunks.setMatrixAt(i, m.makeTranslation(Math.cos(a) * d, 0.6, Math.sin(a) * d));
  leaves.setMatrixAt(i, m.makeTranslation(Math.cos(a) * d, 2.3, Math.sin(a) * d));
}
for (const t of [trunks, leaves]) { t.castShadow = true; scene.add(t); }

// A sign drawn with Canvas 2D text.
const c = document.createElement('canvas'); c.width = 512; c.height = 128;
const g = c.getContext('2d'); g.fillStyle = '#3b2a1c'; g.fillRect(0, 0, 512, 128);
g.fillStyle = '#ffe9b0'; g.font = 'bold 56px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText('きつねの森', 256, 66);
const signTex = new THREE.CanvasTexture(c); signTex.colorSpace = THREE.SRGBColorSpace;
const sign = new THREE.Mesh(new THREE.BoxGeometry(5, 1.25, 0.15), [0, 1, 2, 3, 4, 5].map(i => new THREE.MeshStandardMaterial(i === 4 ? {map: signTex} : {color: 0x3b2a1c})));
sign.position.set(0, 2.2, -8); sign.castShadow = true; scene.add(sign);

const crystals = [];
for (let i = 0; i < 12; i++) {
  const a = i / 12 * 6.283, m = new THREE.Mesh(new THREE.OctahedronGeometry(0.35), new THREE.MeshPhysicalMaterial({color: new THREE.Color().setHSL(i / 12, 0.8, 0.55), roughness: 0.15, clearcoat: 1}));
  m.position.set(Math.sin(a) * (4 + i % 3 * 1.5), 0.7, -Math.cos(a) * (4 + i % 3 * 1.5)); m.castShadow = true; scene.add(m); crystals.push(m);
}

const fox = new THREE.Group(); scene.add(fox);
let mixer, clips = {}, playing;
new GLTFLoader().load('./Fox.glb', gltf => {
  gltf.scene.scale.setScalar(0.015); gltf.scene.traverse(o => { if (o.isMesh) o.castShadow = true; }); fox.add(gltf.scene);
  mixer = new THREE.AnimationMixer(gltf.scene);
  for (const a of gltf.animations) clips[a.name] = mixer.clipAction(a);
  play('Survey'); console.log('fox loaded: ' + Object.keys(clips));
}, undefined, e => console.error('fox failed ' + e));
function play(n) { if (playing === n || !clips[n]) return; if (playing) clips[playing].fadeOut(0.2); clips[n].reset().fadeIn(0.2).play(); playing = n; }

const keys = new Set(), $ = id => document.getElementById(id), hud = $('hud');
window.addEventListener('keydown', e => keys.add(e.code));
window.addEventListener('keyup', e => keys.delete(e.code));
// The app went to the background, or the window lost the focus: let go of everything.
window.addEventListener('blur', () => { keys.clear(); release(); });

// The stick belongs to the finger that touched it.
const push = {id: null, x: 0, y: 0}, stick = $('stick'), knob = $('knob');
function release() { push.id = null; push.x = push.y = 0; knob.style.left = knob.style.top = '39px'; }
function steer(e) {
  const b = stick.getBoundingClientRect(), x = e.clientX - b.left - 65, y = e.clientY - b.top - 65, d = Math.hypot(x, y), k = d > 50 ? 50 / d : 1;
  push.x = x * k / 50; push.y = y * k / 50;
  knob.style.left = 39 + x * k + 'px'; knob.style.top = 39 + y * k + 'px';
}
stick.addEventListener('pointerdown', e => { if (push.id !== null) return; push.id = e.pointerId; stick.setPointerCapture(e.pointerId); steer(e); });
stick.addEventListener('pointermove', e => { if (e.pointerId === push.id) steer(e); });
for (const t of ['pointerup', 'pointercancel']) stick.addEventListener(t, e => { if (e.pointerId === push.id) release(); });
let jump = false;
$('jump').addEventListener('pointerdown', () => { jump = true; });
$('licenses').addEventListener('click', () => { if (globalThis.showLicenses) showLicenses(); else hud.textContent = 'THIRD-PARTY-NOTICES.txt'; });

// Sound: a quiet pad and a note for each crystal, made here.
const audio = new AudioContext(), master = audio.createGain(); master.gain.value = 0.35; master.connect(audio.destination);
for (const [f, v] of [[110, 0.10], [164.8, 0.06], [220, 0.05]]) {
  const o = audio.createOscillator(), g = audio.createGain(); o.type = 'triangle'; o.frequency.value = f; g.gain.value = v; o.connect(g).connect(master); o.start();
}
function chime(n) {
  const o = audio.createOscillator(), g = audio.createGain(), t = audio.currentTime;
  o.frequency.value = 440 * 2 ** ([0, 2, 4, 7, 9][n % 5] / 12 + Math.floor(n / 5));
  g.gain.setValueAtTime(0.5, t); g.gain.exponentialRampToValueAtTime(0.001, t + 0.7); o.connect(g).connect(master); o.start(t); o.stop(t + 0.7);
}
let quiet = false;
$('sound').addEventListener('click', () => { quiet = !quiet; master.gain.value = quiet ? 0 : 0.35; $('sound').textContent = quiet ? '音を出す' : '音を消す'; });

window.addEventListener('resize', () => {
  camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight);
});

let last = 0, vy = 0, score = 0;
const dir = new THREE.Vector3(), fwd = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0), before = new THREE.Vector3();
renderer.setAnimationLoop(now => {
  const dt = Math.min(0.05, (now - last) / 1000); last = now;
  const x = (keys.has('KeyD') || keys.has('ArrowRight')) - (keys.has('KeyA') || keys.has('ArrowLeft'));
  const z = (keys.has('KeyW') || keys.has('ArrowUp')) - (keys.has('KeyS') || keys.has('ArrowDown'));
  camera.getWorldDirection(fwd).setY(0).normalize();
  dir.copy(fwd).multiplyScalar(z - push.y).addScaledVector(fwd.clone().cross(up), x + push.x);
  before.copy(fox.position);
  if (dir.lengthSq() > 0.03) {
    dir.normalize(); fox.position.addScaledVector(dir, 5 * dt);
    const target = Math.atan2(dir.x, dir.z), d = THREE.MathUtils.euclideanModulo(target - fox.rotation.y + Math.PI, 2 * Math.PI) - Math.PI;
    fox.rotation.y += d * Math.min(1, dt * 12); play('Run');
  } else play('Survey');
  if ((jump || keys.has('Space')) && fox.position.y === 0) vy = 5.5;
  jump = false;
  vy -= 14 * dt; fox.position.y = Math.max(0, fox.position.y + vy * dt); if (fox.position.y === 0) vy = 0;
  camera.position.add(fox.position).sub(before);
  controls.target.copy(fox.position).y += 0.8; controls.update();
  for (const m of crystals) {
    m.rotation.y += dt * 2;
    if (m.visible && m.position.distanceTo(fox.position) < 1.2) { m.visible = false; score++; hud.textContent = score === 12 ? 'クリア！ 12 / 12' : `スコア ${score} / 12`; chime(score); }
  }
  mixer?.update(dt);
  renderer.render(scene, camera);
  if (globalThis.report) tell();
});
// The app's self-test (FoxCheck.cs) reads these.
function tell() {
  const b = $('sound').getBoundingClientRect();
  for (const [k, v] of Object.entries({score, x: fox.position.x, y: fox.position.y, z: fox.position.z, view: controls.getAzimuthalAngle(), quiet: +quiet, width: innerWidth, soundX: b.left + b.width / 2, soundY: b.top + b.height / 2})) report(k, v);
}
