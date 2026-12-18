import * as THREE from 'three';
import { sin, cos, max, PI, next, half, safe, wrap, scale, table, Counter, type Vec, type Probe } from './util.js';

const renderer = new THREE.WebGLRenderer({ antialias: true });
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, window.innerWidth / window.innerHeight, 0.1, 50);
camera.position.set(0, 1.5, 4);

const tint = 0.25 + 0.5 * next();
const steps = 3;
const material = new THREE.ShaderMaterial({
  uniforms: { uTime: { value: 0 }, uTint: { value: new THREE.Color(tint, 0.6, 0.4) } },
  vertexShader: `
varying vec3 vNormal;
void main() {
  vNormal = normal;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}`,
  fragmentShader: `
uniform float uTime;
uniform vec3 uTint;
varying vec3 vNormal;
void main() {
  float k = 0.0;
  for (int i = 0; i < ${steps}; i++) { k += 0.25; }
  gl_FragColor = vec4(uTint * (0.5 + 0.5 * k * sin(uTime)), 1.0);
}`,
});
const box = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), material);
scene.add(box);

const counter = new Counter(2);
const probes: Probe[] = [];
for (const [i, at] of ([[1, 0, 0], [0, 1, 0]] as Vec[]).entries()) probes.push({ at: scale(at, i + 1), weight: half(7), label: 'p' + i });
counter.add(probes[0]);
const [px, py] = probes[1].at;
const spot = { x: px, y: py };
const ratio = 7 / 2 + wrap(-3, 5) + safe(0) + table[3];
const keys = new Set<string>();
window.addEventListener('keydown', (e) => { keys.add(e.code); });
window.addEventListener('keyup', (e) => { keys.delete(e.code); });

renderer.setAnimationLoop((time) => {
  const t = time / 1000;
  material.uniforms.uTime.value = t;
  box.rotation.y = max(sin(t), cos(t * PI)) * ratio + spot.x;
  if (keys.has('Space')) box.position.y = (counter.count >> 1) * 0.1;
  renderer.render(scene, camera);
});
