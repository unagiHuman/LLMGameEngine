import * as THREE from 'three';
import { run } from './semantics.js';
const renderer = new THREE.WebGLRenderer();
run();
renderer.setAnimationLoop(() => {});
