import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const bag: { [k: string]: number } = { a: 1 };
delete bag.a;
const mesh = new THREE.Mesh();
(mesh as unknown as { extra: number }).extra = 2;
renderer.setAnimationLoop(() => renderer.render(scene, camera));
