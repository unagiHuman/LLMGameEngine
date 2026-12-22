import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
const renderer = new THREE.WebGLRenderer();
const canvas = renderer.domElement;
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const controls = new OrbitControls(camera, canvas);
let n = 0;
class Input {
  constructor(private el: HTMLElement, public other: HTMLElement | null = null) { el.addEventListener('pointerdown', this.down); }
  down = (e: PointerEvent) => { n += e.button; };
  close() { this.el.removeEventListener('pointerdown', this.down); }
}
function attach(el: HTMLElement, label: HTMLElement) { label.textContent = 'x'; return new Input(el); }
const input = attach(canvas, document.getElementById('hud')!);
canvas.addEventListener('pointerdown', (e: PointerEvent) => { n += e.button; });
function f() { const k = renderer.domElement; k.addEventListener('pointerup', (e: PointerEvent) => { n += e.button; input.close(); }); }
f();

renderer.setAnimationLoop(() => { controls.update(); renderer.render(scene, camera); });
