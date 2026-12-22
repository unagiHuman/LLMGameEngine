import * as THREE from 'three';
class Pair { a = 1; b = this.a + 1; }
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, new Pair().b, 0.1, 10);
renderer.setAnimationLoop(() => renderer.render(scene, camera));
