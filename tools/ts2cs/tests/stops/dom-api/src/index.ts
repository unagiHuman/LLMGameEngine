import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const started = performance.now();
document.title = "x";
renderer.setAnimationLoop(() => { camera.position.x = performance.now() - started; renderer.render(scene, camera); });
