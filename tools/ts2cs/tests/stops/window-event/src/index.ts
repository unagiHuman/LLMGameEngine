import * as THREE from 'three';
const renderer = new THREE.WebGLRenderer();
interface Loop { next: Loop | null; at: number }
class Part { n = 0; go(k = 1): void { this.n += k; } }
const part = new Part(), other = new Part();
window.addEventListener('lostpointercapture', () => {});
window.addEventListener('contextmenu', e => { e.preventDefault(); part.n = 1; });
window.addEventListener('wheel', () => {}, {once: true});
const go = part.go.bind(part), odd = part.go.bind(other);
const saved = JSON.parse('1');
const [a] = JSON.parse('[1]');
const loop: Loop = JSON.parse('{}');
const parts: Part[] = JSON.parse('[]');
console.log(JSON.stringify(a) + saved + loop.at + parts.length);
const list = [1, 2] as number[];
const press = (e: Pick<PointerEvent, 'clientX'>) => { part.n = e.clientX; };
press({clientX: 1});
renderer.setAnimationLoop(() => {});
