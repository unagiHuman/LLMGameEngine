import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
import { GPUComputationRenderer } from 'three/addons/misc/GPUComputationRenderer.js';
renderer.setAnimationLoop(() => renderer.render(scene, camera));
