// GPU compute in a three.js page: sparks.compute.ts moves the sparks, three.js draws them straight from the same buffer.
import * as THREE from 'three/webgpu';
import {attribute, uniform, uv, vec3, vec4, float, mix, smoothstep, positionGeometry, modelViewMatrix, cameraProjectionMatrix, varying, Fn} from 'three/tsl';
import {computeOf} from 'engine/compute';
import {kernels} from './sparks.compute.js';

const COUNT = 100000;
// The engine draws WebGPURenderer through its WebGL2 path (there is no navigator.gpu); a browser uses WebGPU.
const renderer = new THREE.WebGPURenderer({antialias: true, forceWebGL: !navigator.gpu});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);
await renderer.init();

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x0b0e14);
const camera = new THREE.PerspectiveCamera(45, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.set(0, 3.2, 7.5);
camera.lookAt(0, 1.3, 0);
scene.add(new THREE.HemisphereLight(0x8fa8d8, 0x2a1c10, 1.2));
const lamp = new THREE.PointLight(0xffa050, 30);
lamp.position.set(0, 1.2, 2.2);
scene.add(lamp);
const pillar = new THREE.Mesh(new THREE.CylinderGeometry(0.78, 0.78, 4, 48), new THREE.MeshStandardMaterial({color: 0x4b5160, roughness: 0.6}));
pillar.position.y = 2;
const ground = new THREE.Mesh(new THREE.CircleGeometry(9, 64), new THREE.MeshStandardMaterial({color: 0x2a2f3a, roughness: 0.95}));
ground.rotation.x = -Math.PI / 2;
scene.add(pillar, ground);

// ---- compute: buffers, kernels, and one buffer shared with the drawing
const compute = computeOf(renderer);
const position = compute.buffer(new Float32Array(COUNT * 4)), velocity = compute.buffer(new Float32Array(COUNT * 4));
const [reset, step] = await Promise.all([compute.kernel(kernels.reset, {position, velocity}), compute.kernel(kernels.step, {position, velocity})]);
const params = {count: COUNT, dt: 1 / 60, time: 0, pullX: 0, pullZ: 0, pull: 0};
reset(params);

const quad = new THREE.PlaneGeometry(1, 1), geometry = new THREE.InstancedBufferGeometry();
geometry.index = quad.index;
geometry.setAttribute('position', quad.attributes.position);
geometry.setAttribute('uv', quad.attributes.uv);
geometry.setAttribute('normal', quad.attributes.normal);
geometry.instanceCount = COUNT;
const spark = new THREE.InstancedBufferAttribute(new Float32Array(COUNT * 4), 4);
compute.share(position, spark);
geometry.setAttribute('spark', spark);

const material = new THREE.MeshBasicNodeMaterial({transparent: true, depthWrite: false, blending: THREE.AdditiveBlending});
const size = uniform(0.022), age = varying(float(0), 'vAge');
material.vertexNode = Fn(() => {
  const s = attribute('spark', 'vec4');
  age.assign(s.w);
  return cameraProjectionMatrix.mul(modelViewMatrix.mul(vec4(s.xyz, 1)).add(vec4(positionGeometry.xy.mul(size), 0, 0)));
})();
const fade = smoothstep(0, 0.08, age).mul(smoothstep(0.6, 1, age).oneMinus());
material.colorNode = mix(vec3(1.0, 0.62, 0.2), vec3(0.9, 0.12, 0.05), age).mul(0.55);
material.opacityNode = smoothstep(0.15, 0.5, uv().sub(0.5).length()).oneMinus().mul(fade);
const sparks = new THREE.Mesh(geometry, material);
sparks.frustumCulled = false;
scene.add(sparks);

const pointer = new THREE.Vector2(), ray = new THREE.Raycaster(), floor = new THREE.Plane(new THREE.Vector3(0, 1, 0), -1), hit = new THREE.Vector3();
window.addEventListener('pointermove', e => {
  pointer.set(e.clientX / window.innerWidth * 2 - 1, 1 - e.clientY / window.innerHeight * 2);
  ray.setFromCamera(pointer, camera);
  if (ray.ray.intersectPlane(floor, hit)) { params.pullX = hit.x; params.pullZ = hit.z; }
});
window.addEventListener('pointerdown', () => { params.pull = 14; });
for (const end of ['pointerup', 'pointercancel', 'blur']) window.addEventListener(end, () => { params.pull = 0; });
window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(window.devicePixelRatio); // another monitor, or the browser's zoom
  renderer.setSize(window.innerWidth, window.innerHeight);
});

// The same steps for the same time everywhere: fixed 60 Hz.
let done = 0;
const steps = new URLSearchParams(location.search).get('steps'), fixed = steps !== null && Math.min(36000, Math.max(0, Math.trunc(+steps) || 0));
if (fixed !== false) while (done < fixed) tick(); // ?steps=300: a still picture to compare
function tick() { params.time = done++ / 60; step(params); }
let last = performance.now(), owed = 0; // steps to do: at most 4, so a page that was hidden goes on from where it was
renderer.setAnimationLoop(() => {
  const now = performance.now(); owed = Math.min(4, owed + (now - last) * 0.06); last = now;
  if (fixed === false) for (; owed >= 1; owed--) tick();
  renderer.render(scene, camera);
});
