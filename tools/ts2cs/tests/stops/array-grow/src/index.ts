import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const xs: [number, number] = [1, 2];
xs.push(1);
renderer.setAnimationLoop(() => renderer.render(scene, camera));
