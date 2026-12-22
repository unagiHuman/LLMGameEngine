import * as THREE from 'three';
import { Names } from './names.js';
interface A { x: number }
interface B { y: number }
interface C extends A, B { z: number }
const renderer = new THREE.WebGLRenderer();
const c: C = { x: 1, y: 2, z: 3 };
const list: C[] = [c];
list.copyWithin(0, 1);
list.forEach((v, i, all) => { v.x = i + all.length; });
const f = new Float32Array(4);
let n = new Names().v;
f.reverse();
f[n++] += 1;
console.log('a-b'.split('-')[0]);
renderer.setAnimationLoop(() => {});
