// The page draws what the C# EcsWorld holds (Program.cs, GameWorld.cs). It owns the camera, lights and looks only:
// ecs.define(kind, ...) says how a kind looks, ecs.update() each frame places every entity from shared memory.
import * as THREE from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {EcsBridge} from '../js/engine/ecs.js';

const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x1d2230);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.set(0, 4.5, 7.5);
const controls = new OrbitControls(camera, renderer.domElement);
controls.target.set(0, 0.5, 0);
controls.update();
scene.add(new THREE.HemisphereLight(0xdfe8ff, 0x403830, 1.2));
const sun = new THREE.DirectionalLight(0xffffff, 2.2);
sun.position.set(4, 9, 6);
scene.add(sun);
const ground = new THREE.Mesh(new THREE.CircleGeometry(4.5, 64), new THREE.MeshStandardMaterial({color: 0x39424f, roughness: 0.9}));
ground.rotation.x = -Math.PI / 2;
scene.add(ground);

const ecs = new EcsBridge();
const box = new THREE.BoxGeometry(0.6, 0.6, 0.6);
const colours = [0xe2703a, 0x3a8fe2];
for (const kind of [0, 1])
  ecs.define(kind, {parent: scene, create: () => new THREE.Mesh(box, new THREE.MeshStandardMaterial({color: colours[kind], roughness: 0.45}))});

window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(window.devicePixelRatio); // another monitor, or the browser's zoom
  renderer.setSize(window.innerWidth, window.innerHeight);
});

renderer.setAnimationLoop(() => {
  ecs.update();
  controls.update();
  renderer.render(scene, camera);
});
