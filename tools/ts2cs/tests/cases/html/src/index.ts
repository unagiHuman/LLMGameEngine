import * as THREE from 'three';
import { toast } from './toast.ts';

const renderer = new THREE.WebGLRenderer({ antialias: true });
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x2a6a8a);
const camera = new THREE.PerspectiveCamera(45, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.z = 6;
const box = new THREE.Mesh(new THREE.BoxGeometry(2, 2, 2), new THREE.MeshBasicMaterial({ color: 0xffaa33 }));
box.position.x = 2.5;
scene.add(box);

const score = document.getElementById('score')!;
const menu = document.getElementById('menu');
const start = document.querySelector('.row button') as HTMLButtonElement;
const help = document.getElementById('help');
let points = 0;
let playing = false;

function setScore(value: number) {
  points = value;
  score.textContent = `SCORE ${points}`;
  score.classList.toggle('hot', points >= 100);
}
start.addEventListener('pointerdown', e => e.stopPropagation());
start.addEventListener('click', () => {
  playing = true;
  if (menu) menu.style.display = 'none';
  setScore(100);
  toast('Go!');
});
window.addEventListener('pointerdown', (e: PointerEvent) => { if (playing) setScore(points + e.button + 10); });
window.addEventListener('keydown', e => {
  if (e.code === 'KeyH' && help) help.style.display = help.style.display === 'none' ? 'block' : 'none';
  if (e.code === 'Escape' && menu) { menu.hidden = !menu.hidden; start.disabled = menu.hidden; }
});
toast('HTML over the scene');
renderer.setAnimationLoop((time: number) => {
  box.rotation.y = time / 1000;
  renderer.render(scene, camera);
});
