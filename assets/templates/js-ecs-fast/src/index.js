// The page draws what the C# fast path holds (Program.cs, Swarm.cs): one InstancedMesh whose instance matrices are the
// shared array C# writes each frame. The page owns the camera, lights and looks only.
import * as THREE from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {EcsBridge} from '../js/engine/ecs.js';

const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x161a22);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 200);
camera.position.set(0, 11, 17);
const controls = new OrbitControls(camera, renderer.domElement);
controls.update();
scene.add(new THREE.HemisphereLight(0xdfe8ff, 0x302830, 1.3));
const sun = new THREE.DirectionalLight(0xffffff, 2.0);
sun.position.set(5, 10, 4);
scene.add(sun);
const ground = new THREE.Mesh(new THREE.CircleGeometry(10.5, 96), new THREE.MeshStandardMaterial({color: 0x2c333f, roughness: 0.9}));
ground.rotation.x = -Math.PI / 2;
scene.add(ground);

const ecs = new EcsBridge();
// Kind 0: the particles of Swarm.cs. Kind 1: the boxes of Boxes.cs (run with --boxes). C# declares one of them.
let particles = null, boxes = null;
if (ecs.byKind.has(0)) {
  particles = ecs.define(0, {instanced: true, geometry: new THREE.IcosahedronGeometry(0.07, 1),
    material: new THREE.MeshStandardMaterial({color: 0xf0a040, roughness: 0.5})});
  scene.add(particles);
}
if (ecs.byKind.has(1)) {
  boxes = ecs.define(1, {instanced: true, geometry: new THREE.BoxGeometry(0.5, 0.5, 0.5),
    material: new THREE.MeshStandardMaterial({color: 0x6aa8e0, roughness: 0.6})});
  scene.add(boxes);
}

const info = document.getElementById('info');
let shown = -1;
window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(window.devicePixelRatio); // another monitor, or the browser's zoom
  renderer.setSize(window.innerWidth, window.innerHeight);
});

renderer.setAnimationLoop(() => {
  ecs.update();
  const count = particles ? particles.count : boxes.count;
  if (count !== shown) {
    shown = count;
    info.textContent = particles ? `The C# ECS fast path moves ${shown} particles; three.js draws them. Drag to orbit.`
      : `SoftStep drops ${shown} boxes on the C# ECS fast path; three.js draws them. Drag to orbit.`;
  }
  controls.update();
  renderer.render(scene, camera);
});
