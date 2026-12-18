import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
async function load(): Promise<number> { return 1; }
const n = await load();
renderer.setAnimationLoop(() => renderer.render(scene, camera));
