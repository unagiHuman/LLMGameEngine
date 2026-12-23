// Fingers: a pad that keeps its finger, a button, and OrbitControls on the rest of the screen.
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

const renderer = new THREE.WebGLRenderer({ antialias: true });
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x2a6a8a);
export const camera = new THREE.PerspectiveCamera(45, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.set(0, 3, 8);
const box = new THREE.Mesh(new THREE.BoxGeometry(2, 2, 2), new THREE.MeshNormalMaterial());
scene.add(box);
export const controls = new OrbitControls(camera, renderer.domElement);
controls.minDistance = 2;
controls.maxDistance = 30;

export const log: string[] = [];
const pad = document.getElementById('pad')!, fire = document.getElementById('fire')!, text = document.getElementById('text')!;
const starts = new Map<number, THREE.Vector2>();
let moveX = 0, moveY = 0, shots = 0;

function show(): void { text.textContent = `move ${moveX.toFixed(2)} ${moveY.toFixed(2)} shots ${shots}`; }
function note(where: string, type: string, e: PointerEvent): void {
  log.push(`${where} ${type} ${e.pointerId} ${e.pointerType} ${e.isPrimary} ${e.clientX},${e.clientY} b${e.button} ${e.buttons} m${e.movementX},${e.movementY}`);
}
pad.addEventListener('pointerdown', e => {
  if (starts.size > 0) return;
  pad.setPointerCapture(e.pointerId);
  starts.set(e.pointerId, new THREE.Vector2(e.clientX, e.clientY));
  note('pad', 'down', e);
});
pad.addEventListener('pointermove', e => {
  const start = starts.get(e.pointerId);
  if (!start || !pad.hasPointerCapture(e.pointerId)) return;
  moveX = Math.max(-1, Math.min(1, (e.clientX - start.x) / 60));
  moveY = Math.max(-1, Math.min(1, (e.clientY - start.y) / 60));
  note('pad', 'move', e);
  show();
});
pad.addEventListener('lostpointercapture', e => {
  if (!starts.delete(e.pointerId)) return;
  moveX = 0; moveY = 0;
  log.push(`pad lost ${e.pointerId}`);
  show();
});
fire.addEventListener('click', () => { shots++; log.push('fire click'); show(); });
const canvas = renderer.domElement;
canvas.addEventListener('pointerdown', e => note('canvas', 'down', e));
canvas.addEventListener('pointermove', e => note('canvas', 'move', e));
canvas.addEventListener('pointerup', e => note('canvas', 'up', e));
canvas.addEventListener('pointercancel', e => note('canvas', 'cancel', e));
canvas.addEventListener('click', () => { log.push('canvas click'); });
window.addEventListener('pointerup', e => note('window', 'up', e));
window.addEventListener('pointercancel', e => note('window', 'cancel', e));
controls.addEventListener('start', () => { log.push('orbit start'); });
controls.addEventListener('end', () => { log.push('orbit end'); });

renderer.setAnimationLoop(() => {
  box.position.x += moveX * 0.05;
  box.position.z += moveY * 0.05;
  controls.update();
  renderer.render(scene, camera);
});
