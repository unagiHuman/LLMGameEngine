import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
function size(s: number | (() => number) | number[]): number { return typeof s === "number" ? s : 1; }
camera.position.x = size(2);
renderer.setAnimationLoop(() => renderer.render(scene, camera));
