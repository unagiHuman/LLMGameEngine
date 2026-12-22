import * as THREE from 'three';
import {report} from './logic.js';

const shared = {uTime: {value: 0}, uDir: {value: new THREE.Vector2()}, uMap: {value: null as THREE.Texture | null}};
const additive = {blending: THREE.AdditiveBlending, depthWrite: false, transparent: true};
const half = {type: THREE.HalfFloatType, depthBuffer: false};
class Pass {
  readonly material: THREE.ShaderMaterial;
  constructor(uniforms: Record<string, THREE.IUniform>, blending: THREE.Blending = THREE.NoBlending) {
    this.material = new THREE.ShaderMaterial({uniforms: {...shared, ...uniforms}, blending});
  }
}
const renderer = new THREE.WebGLRenderer({antialias: true, alpha: false, powerPreference: 'high-performance'});
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 10);
const pass = new Pass({uGain: {value: 1}});
const target = new THREE.WebGLRenderTarget(4, 4, half);
const glow = new THREE.MeshBasicMaterial({...additive, color: 0xff8800});
let geometry = new THREE.BoxGeometry();
const triangle = new THREE.BufferGeometry();
const points: number[] = [], index: number[] = [];
for (let i = 0; i < 3; i++) { points.push(i, i * i, 0); index.push(i); }
triangle.setAttribute('position', new THREE.Float32BufferAttribute(points, 3));
triangle.setIndex(index);
triangle.setDrawRange(0, 3);
const meshes: THREE.Mesh[] = [new THREE.Mesh(geometry, glow), new THREE.Mesh(triangle, glow)];
scene.add(...meshes);
const frustum = new THREE.Frustum();
window.addEventListener('pointerup', () => { shared.uTime.value = 0; });
console.log(report());
renderer.setAnimationLoop((time: number) => {
  const u = pass.material.uniforms;
  u.uTime.value = time;
  u.uDir.value.set(1 / target.width, 1 / -target.height).multiplyScalar((triangle.index ? 1 : 3) / 2);
  u.uMap.value = target.texture;
  frustum.setFromProjectionMatrix(camera.projectionMatrix);
  meshes[0].visible = frustum.intersectsObject(meshes[0]);
  (meshes[1].material as THREE.MeshBasicMaterial).color.set(0xff8800);
  renderer.render(scene, camera);
});
