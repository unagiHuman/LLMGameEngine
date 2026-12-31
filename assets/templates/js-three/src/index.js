// The game's module script: plain three.js, as in a browser. 'three' resolves from node_modules (the SDK's r174 copy
// unless the game has its own node_modules/three). Save this file during `dev-game.ps1 start` to see the change.
// Lighting, reflections, wear and focus: "Improve the look" in the SDK's docs/js-backend.md.
import * as THREE from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {prepare} from '../js/engine/prepare.js';

const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x20252e);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.set(3, 2.2, 4);
const controls = new OrbitControls(camera, renderer.domElement);
controls.target.set(0, 0.5, 0);
controls.update();

scene.add(new THREE.HemisphereLight(0xdfe8ff, 0x3a3328, 1.0));
const sun = new THREE.DirectionalLight(0xffffff, 2.5);
sun.position.set(4, 8, 5);
scene.add(sun);

const box = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshStandardMaterial({color: 0xe2703a, roughness: 0.45}));
box.position.y = 0.5;
scene.add(box);
const ground = new THREE.Mesh(new THREE.PlaneGeometry(10, 10), new THREE.MeshStandardMaterial({color: 0x4a5563, roughness: 0.9}));
ground.rotation.x = -Math.PI / 2;
scene.add(ground);

window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(window.devicePixelRatio); // another monitor, or the browser's zoom
  renderer.setSize(window.innerWidth, window.innerHeight);
});

// Every shader is made before the first picture, so that nothing stops when it comes into sight. Put things into the scene above
// this line, also those that are hidden until later.
// Only the optional simulator host provides poses in local space, in metres.
const vr = globalThis.questSimulator;
let pose;
const hands = [];
if (vr) {
  controls.enabled = false;
  globalThis.questPose = data => { pose = JSON.parse(data); return "ready"; };
  for (const color of [0x39ccff, 0xff6699]) {
    const hand = new THREE.Group();
    const ray = new THREE.Mesh(new THREE.BoxGeometry(.009,.009,1.5), new THREE.MeshBasicMaterial({color}));
    ray.position.z = -.75;
    hand.add(ray);
    scene.add(hand);
    hands.push(hand);
  }
}

function renderStereo() {
  if (!pose) return;
  let pressed = false;
  hands.forEach((hand, i) => {
    const p = pose.hands[i];
    hand.visible = !!p;
    if (!p) return;
    hand.position.fromArray(p).add(new THREE.Vector3(0,1.4,2.6));
    hand.quaternion.fromArray(p,3);
    hand.scale.x = hand.scale.y = p[7] ? 3 : 1;
    pressed ||= !!p[7];
  });
  box.material.color.setHex(pressed ? 0x40ee98 : 0xe2703a);
  const w = window.innerWidth / 2, h = window.innerHeight;
  renderer.setScissorTest(true);
  pose.eyes.forEach((p,i) => {
    camera.position.fromArray(p).add(new THREE.Vector3(0,1.4,2.6));
    camera.quaternion.fromArray(p,3);
    const [l,r,b,t] = p.slice(7).map(a => camera.near * Math.tan(a));
    camera.projectionMatrix.makePerspective(l,r,t,b,camera.near,camera.far);
    camera.projectionMatrixInverse.copy(camera.projectionMatrix).invert();
    renderer.setViewport(i*w,0,w,h);
    renderer.setScissor(i*w,0,w,h);
    renderer.render(scene,camera);
  });
  renderer.setScissorTest(false);
}

const loading = document.getElementById('loading');
prepare(renderer, scene, camera, {progress: k => { loading.style.width = `${k * 100}%`; }}).then(() => {
  loading.remove();
  renderer.setAnimationLoop(time => {
    box.rotation.y = time / 1000 * 0.8;
    if (vr) return renderStereo();
    controls.update();
    renderer.render(scene, camera);
  });
});
