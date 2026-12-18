import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const value: unknown = scene;
const group = value as THREE.Group;
renderer.setAnimationLoop(() => renderer.render(group, camera));
