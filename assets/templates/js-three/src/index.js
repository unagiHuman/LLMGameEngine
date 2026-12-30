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
const loading = document.getElementById('loading');
prepare(renderer, scene, camera, {progress: k => { loading.style.width = `${k * 100}%`; }}).then(() => {
  loading.remove();
  renderer.setAnimationLoop(time => {
    box.rotation.y = time / 1000 * 0.8;
    controls.update();
    renderer.render(scene, camera);
  });
});
