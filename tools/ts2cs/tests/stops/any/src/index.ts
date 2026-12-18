import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const loose: any = 3;
camera.position.x = loose;
renderer.setAnimationLoop(() => renderer.render(scene, camera));
