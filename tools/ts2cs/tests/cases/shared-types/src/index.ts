import * as THREE from 'three';
import { mixer, gain } from './parts.js';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const mix = mixer();
camera.position.z = gain(mix) + mix.low.gain;
renderer.setAnimationLoop(() => renderer.render(scene, camera));
