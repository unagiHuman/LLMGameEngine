// Thin bars, a turning body and a moving camera: what aliases and flickers when few pixels are drawn.
import * as THREE from 'three';
import {Picture} from './picture.js';

const renderer = new THREE.WebGLRenderer();
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.shadowMap.enabled = true;
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x9fb8c9);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 100);
const sun = new THREE.DirectionalLight(0xfff0d8, 3);
sun.position.set(6, 10, 4); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, {left: -9, right: 9, top: 9, bottom: -9});
scene.add(sun, new THREE.HemisphereLight(0xdfeaff, 0x5a5348, 1.2));

const solid = (geometry, color, metalness = 0) => {
  const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({color, metalness, roughness: 0.45}));
  mesh.castShadow = mesh.receiveShadow = true; scene.add(mesh); return mesh;
};
solid(new THREE.CylinderGeometry(9, 9, 0.2, 64).translate(0, -0.1, 0), 0x7d8a72);
const knot = solid(new THREE.TorusKnotGeometry(0.8, 0.22, 200, 24), 0xc7652f, 0.3); knot.position.y = 1.7;
const COUNT = 160, bars = new THREE.InstancedMesh(new THREE.BoxGeometry(0.04, 1.6, 0.04), new THREE.MeshStandardMaterial({color: 0x37424d}), COUNT);
for (let i = 0; i < COUNT; i++) { const a = i / COUNT * 2 * Math.PI; bars.setMatrixAt(i, new THREE.Matrix4().makeTranslation(Math.cos(a) * 5, 0.8, Math.sin(a) * 5)); }
bars.castShadow = true; scene.add(bars);

const small = new Picture(renderer, {scale: 0.67}), plain = new Picture(renderer, {scale: 0.67});
if (!small.up) document.getElementById('info').textContent = 'There is no FSR 2 here: drawn at full size.';
let held = false;
plain.up = null; plain.screen.material.map = plain.target.texture;           // for comparison: the same pixels, only enlarged
window.addEventListener('pointerdown', () => { held = true; });
window.addEventListener('pointerup', () => { held = false; small.reset(); });
window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight; camera.updateProjectionMatrix();
  renderer.setPixelRatio(window.devicePixelRatio); renderer.setSize(window.innerWidth, window.innerHeight);
});
let last = null, time = 0;
renderer.setAnimationLoop(now => {
  const seconds = last === null ? 1 / 60 : Math.min((now - last) / 1000, 0.1);
  last = now; time += seconds;
  camera.position.set(Math.sin(time * 0.15) * 8, 2.6, Math.cos(time * 0.15) * 8); camera.lookAt(0, 1.1, 0);
  knot.rotation.set(time * 0.7, time, 0);
  (held ? plain : small).render(scene, camera, seconds);
});
