// A thousand fish. The two heavy loops are plugins: C# (boids) and C (wander), with their TypeScript versions for browsers.
import * as THREE from 'three';
import {plugin} from 'engine/plugins';
import {step as stepScript} from './boids.ts';
import {push as pushScript} from './wander.ts';

const step = plugin('boids', 'step', stepScript), push = plugin('wander', 'push', pushScript);
const n = 1000, p = new Float32Array(n * 3), v = new Float32Array(n * 3);
let seed = push(p, 7); for (let i = 0; i < n * 3; i++) p[i] *= 400;

const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setSize(innerWidth, innerHeight); document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, innerWidth / innerHeight, 0.1, 100); camera.position.z = 14;
scene.add(new THREE.HemisphereLight(0xffffff, 0x224466, 3));
const fish = new THREE.InstancedMesh(new THREE.ConeGeometry(0.06, 0.25, 6), new THREE.MeshStandardMaterial({color: 0x66ccff}), n); fish.frustumCulled = false; scene.add(fish);
const place = new THREE.Matrix4();
renderer.setAnimationLoop(() => {
  seed = push(v, seed); step(p, v, 1 / 60);
  for (let i = 0; i < n; i++) fish.setMatrixAt(i, place.makeTranslation(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]));
  fish.instanceMatrix.needsUpdate = true; renderer.render(scene, camera);
});
