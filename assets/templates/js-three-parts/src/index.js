// Puts the parts together and runs them; nothing of the game itself is here. The designer keeps this file, parts.json and look.js.
// With ?part=enemies the same page tests one part alone (js/engine/parts.js).
import * as THREE from 'three';
import {startParts} from '../js/engine/parts.js';
import {prepare} from '../js/engine/prepare.js';
import {colors} from './look.js';
import * as world from './parts/world/index.js';
import * as player from './parts/player/index.js';
import * as enemies from './parts/enemies/index.js';
import * as hud from './parts/hud/index.js';

const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);

const scene = new THREE.Scene();
scene.background = new THREE.Color(colors.sky);
scene.add(new THREE.HemisphereLight(0xdfe8ff, 0x3a3328, 1.2));
const sun = new THREE.DirectionalLight(0xffffff, 2.5);
sun.position.set(4, 10, 6);
scene.add(sun);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.set(0, 13, 10);
camera.lookAt(0, 0, 0);

const game = await startParts({world, player, enemies, hud}, {scene, camera, renderer, base: import.meta.url});

window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(window.devicePixelRatio);
  renderer.setSize(window.innerWidth, window.innerHeight);
});

// Every shader is made before the first picture; a part puts what appears later into the scene too, hidden.
const loading = document.getElementById('loading');
let before = null;
prepare(renderer, scene, camera, {progress: k => { loading.style.width = `${k * 100}%`; }}).then(() => {
  loading.remove();
  renderer.setAnimationLoop(time => {
    const seconds = before === null ? 0 : Math.min((time - before) / 1000, 0.1);
    before = time;
    game.update(seconds);
    renderer.render(scene, camera);
  });
});
