// 20,000 trees and a camera that flies among them: js/engine/instances.js (InstancedLod).
// ?mode=js: the choice in JavaScript. ?mode=check: both, compared each frame. ?mode=all: one InstancedMesh, every tree in full detail.
// ?stay=1: the page does not follow a new devicePixelRatio.
// ?trees=N. ?heavy=N: N more full-screen layers, for a GPU with too much to do.
import * as THREE from 'three';
import {mergeGeometries} from 'three/addons/utils/BufferGeometryUtils.js';
import {InstancedLod} from '../js/engine/instances.js';

const query = new URLSearchParams(location.search), mode = query.get('mode') ?? 'lod', TREES = Number(query.get('trees')) || 20000, HEAVY = Number(query.get('heavy')) || 0;
const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight);
renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0x9cc7e6); scene.fog = new THREE.Fog(0x9cc7e6, 60, 260);
const camera = new THREE.PerspectiveCamera(55, innerWidth / innerHeight, .1, 400);
scene.add(new THREE.HemisphereLight(0xdfeeff, 0x5a6b3a, 1.3));
const sun = new THREE.DirectionalLight(0xfff0d8, 3); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, {left: -45, right: 45, top: 45, bottom: -45, near: 1, far: 160}); sun.shadow.bias = -.001; sun.shadow.normalBias = .05; scene.add(sun, sun.target);
const ground = new THREE.Mesh(new THREE.CircleGeometry(300, 64).rotateX(-Math.PI / 2), new THREE.MeshStandardMaterial({color: 0x6f9a4c, roughness: 1})); ground.receiveShadow = true; scene.add(ground);

const paint = (g, hex) => { const c = new THREE.Color(hex), n = g.attributes.position.count, a = new Float32Array(3 * n); for (let i = 0; i < n; i++) c.toArray(a, 3 * i); g.deleteAttribute('uv'); return g.setAttribute('color', new THREE.BufferAttribute(a, 3)); };
const tree = (sides, tiers) => mergeGeometries([paint(new THREE.CylinderGeometry(.12, .2, 1.4, sides, 1).translate(0, .7, 0), 0x6b4a2f),
  ...Array.from({length: tiers}, (_, k) => paint(new THREE.ConeGeometry(1.15 - .8 * k / tiers, 3.2 / tiers + .7, sides * 2, 1).translate(0, 1.5 + 3.2 * (k + .5) / tiers, 0), 0x3b7a45))]);
const levels = [[14, 6], [7, 4], [4, 1]].map(a => tree(...a)), pixels = [70, 22, 1];

// Each tree bends in the wind at its own time.
const wind = {value: 0}, material = new THREE.MeshStandardMaterial({vertexColors: true, roughness: .9, flatShading: true});
material.onBeforeCompile = s => {
  s.uniforms.wind = wind;
  s.vertexShader = 'uniform float wind; attribute float phase;\n' + s.vertexShader.replace('#include <begin_vertex>', '#include <begin_vertex>\ntransformed.x += .012 * position.y * position.y * sin(wind + phase);');
};
let seed = 7; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
const places = Array.from({length: TREES}, () => {
  const a = rnd() * 6.2832, d = 6 + 270 * Math.sqrt(rnd()), s = .8 + rnd() * 1.3;
  return {matrix: new THREE.Matrix4().compose(new THREE.Vector3(Math.cos(a) * d, 0, Math.sin(a) * d), new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(0, 1, 0), rnd() * 6.2832), new THREE.Vector3(s, s * (.8 + .5 * rnd()), s)),
    color: new THREE.Color().setHSL(.02 + .12 * rnd(), .35 * rnd(), .75 + .25 * rnd()), phase: rnd() * 6.2832};
});
function forest(native) {
  const f = new InstancedLod(TREES, levels.map((geometry, i) => ({geometry, material, pixels: pixels[i]})),
    {maxDistance: 250, maxTriangles: 700000, shadow: {level: 1, distance: 50}, attributes: {phase: 1}, colors: true, margin: .5, native});
  places.forEach((p, i) => { f.setMatrixAt(i, p.matrix); f.setColorAt(i, p.color); f.setAttributeAt(i, 'phase', p.phase); });
  for (const m of f.meshes) m.receiveShadow = true;
  return f;
}
let trees, other, all;
if (mode === 'all') {
  const g = levels[0].clone().setAttribute('phase', new THREE.InstancedBufferAttribute(Float32Array.from(places, p => p.phase), 1));
  all = new THREE.InstancedMesh(g, material, TREES); all.castShadow = all.receiveShadow = true;
  places.forEach((p, i) => { all.setMatrixAt(i, p.matrix); all.setColorAt(i, p.color); }); scene.add(all);
} else { trees = forest(mode !== 'js'); scene.add(trees); if (mode === 'check') other = forest(false); console.log('forest', TREES, 'trees, the choice in', trees.native ? 'C#' : 'JavaScript'); }
if (HEAVY) { const m = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), new THREE.ShaderMaterial({transparent: true, depthTest: false, depthWrite: false, vertexShader: 'void main(){gl_Position=vec4(position.xy,0.,1.);}',
  fragmentShader: 'void main(){float v=0.;for(int i=0;i<40;i++)v+=sin(gl_FragCoord.x*.01+float(i)*v);gl_FragColor=vec4(vec3(v*.0001),.004);}'})); m.frustumCulled = false; for (let i = 0; i < HEAVY; i++) scene.add(m.clone()); }

let checked = 0, differ = 0;
function check() {
  let bad = 0; const a = trees.choice, b = other.choice, same = (x, y, n) => { for (let i = 0; i < n; i++) if (x[i] !== y[i]) bad++; };
  same(a.counts, b.counts, 4); same(a.starts, b.starts, 4); same(a.ends, b.ends, 4); same(a.whole, b.whole, 4);
  for (let l = 0; l < 4; l++) for (let k = 0; k < a.outputs[l].length; k++) same(a.outputs[l][k], b.outputs[l][k], b.counts[l] * a.sizes_[k]);
  checked++; if (bad) differ++;
  if (checked % 60 === 0 || bad && differ < 5) console.log('FOREST_CHECK updates', checked, 'copies', b.counts.join('/'), 'differ now', bad, 'updates that differ', differ);
}
if (other) trees.choice.sizes_ = other.choice.sizes;
if (!query.has('stay')) addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); console.log('canvas', renderer.domElement.width, renderer.domElement.height); });
const hud = document.getElementById('hud'); let shown = '';
let start = null;
renderer.setAnimationLoop(now => {
  start ??= now; const t = (now - start) / 1000, a = t * .12, r = 90 + 60 * Math.sin(t * .17); wind.value = t * 1.7;
  camera.position.set(Math.cos(a) * r, 5 + 3 * Math.sin(t * .3), Math.sin(a) * r); camera.lookAt(Math.cos(a + .5) * r * .9, 3.5, Math.sin(a + .5) * r * .9);
  sun.target.position.set(camera.position.x, 0, camera.position.z); sun.position.copy(sun.target.position).add(new THREE.Vector3(40, 70, 25));
  trees?.update(camera, renderer); if (other) { other.update(camera, renderer); check(); }
  renderer.render(scene, camera);
  const text = trees ? `木 ${trees.drawn.join(' / ')}　三角形 ${Math.round(renderer.info.render.triangles / 1000)}k` : `木 ${TREES}（すべて細かく）`;
  if (Math.floor(t * 2) !== shown) { shown = Math.floor(t * 2); hud.textContent = text; }
});
