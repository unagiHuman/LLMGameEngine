import * as THREE from 'three';

// A TS number literal that reaches a non-number target (any, THREE.Uniform<T>, defines) is a double in C#.
const renderer = new THREE.WebGLRenderer({ antialias: true });
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 50);
const clock = new THREE.Uniform(0);
const offset = new THREE.Uniform(-2);
const phase: THREE.IUniform<number> = { value: 1 };
phase.value = 2;
const material = new THREE.ShaderMaterial({
  uniforms: { uTime: clock, uOffset: offset, uPhase: phase, uScale: { value: 2 }, uHalf: { value: 0.5 } },
  defines: { STEPS: 3 },
  fragmentShader: `
uniform float uTime, uOffset, uPhase, uScale, uHalf;
void main() { gl_FragColor = vec4(vec3(uTime * uScale + uOffset * uHalf + uPhase) / float(STEPS), 1.0); }`,
});
// Integer slots and number targets keep the int literal.
const values = new Float32Array(6);
values[0] = 1;
const attribute = new THREE.BufferAttribute(values, 3);
const geometry = new THREE.BufferGeometry();
geometry.setAttribute('position', attribute);
const color = new THREE.Color().setHex(0x336699);
const sizes: number[] = [1, 2];
let total = 0;
for (const s of sizes) total += s * 2;
scene.add(new THREE.Mesh(geometry, material));
scene.background = color;
renderer.setAnimationLoop((time: number) => {
  clock.value = time / 1000 + total;
  renderer.render(scene, camera);
});
