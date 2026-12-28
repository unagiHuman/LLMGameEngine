// js/engine/volumetric.js.  ?view=sun|torch|fire|mist|all   ?off=1: without it   ?plain=1: density 0 through its targets   ?shadow=basic|pcf|soft|vsm   ?a=0&size=.5&steps=24&uneven=..: its settings
import * as THREE from 'three';
import {VolumetricLight} from '../js/engine/volumetric.js';
const Q = new URLSearchParams(location.search), view = Q.get('view') ?? 'sun', has = k => view === k || view === 'all';
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setSize(innerWidth, innerHeight); renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.shadowMap.enabled = true; document.body.appendChild(renderer.domElement);
renderer.shadowMap.type = {basic: THREE.BasicShadowMap, pcf: THREE.PCFShadowMap, vsm: THREE.VSMShadowMap}[Q.get('shadow')] ?? THREE.PCFSoftShadowMap;
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(55, innerWidth / innerHeight, .1, 200), M = (color, more) => new THREE.MeshStandardMaterial({color, roughness: .9, ...more});
const put = (g, m, x, y, z) => { const o = new THREE.Mesh(g, m); o.position.set(x, y, z); o.castShadow = o.receiveShadow = true; scene.add(o); return o; };
put(new THREE.PlaneGeometry(120, 120).rotateX(-Math.PI / 2), M(0x4c5a40), 0, 0, 0); scene.add(new THREE.HemisphereLight(0x8ea4c8, 0x40382c, has('sun') ? .8 : .12)); scene.background = new THREE.Color(has('sun') ? 0x6f86a4 : 0x05070c);
let seed = 7; const chance = () => (seed = seed * 16807 % 2147483647) / 2147483647, bark = M(0x4a3a2c), leaf = M(0x35592c, {flatShading: true});
for (let i = 0; i < 46; i++) { const a = chance() * 6.283, r = 6 + chance() * 17, x = Math.cos(a) * r, z = Math.sin(a) * r - 4; if (Math.abs(x) < 1.5 && z > 0) continue; put(new THREE.CylinderGeometry(.16, .26, 9, 9), bark, x, 4.5, z); if (has('sun')) for (let k = 0; k < 14; k++) put(new THREE.IcosahedronGeometry(.4 + chance() * .6, 0), leaf, x + chance() * 6 - 3, 6 + chance() * 3.5, z + chance() * 6 - 3); }
const S = light => { light.castShadow = true; light.shadow.mapSize.set(1024, 1024); light.shadow.normalBias = .03; light.shadow.bias = -.0006; scene.add(light); return light; };
if (has('sun')) { const sun = S(new THREE.DirectionalLight(0xffdfae, 5)); sun.position.set(-13, 17, -26); Object.assign(sun.shadow.camera, {left: -26, right: 26, top: 26, bottom: -26, near: 1, far: 80}); sun.shadow.mapSize.set(2048, 2048); }
if (has('torch') || has('mist')) { const torch = S(new THREE.SpotLight(0xe8f0ff, 420, 40, .3, .35, 2)); torch.position.set(-4, 1.7, 3); torch.target.position.set(3, 1.2, -12); scene.add(torch.target); }
if (has('fire') || has('mist')) { const fire = S(new THREE.PointLight(0xff8b3d, 46, 26, 1.5)); fire.position.set(1.2, .8, -2.5); for (let k = 0; k < 7; k++) { const a = k / 7 * 6.283; put(new THREE.CylinderGeometry(.09, .09, 1.6, 8), bark, 1.2 + Math.cos(a) * 1.3, .8, -2.5 + Math.sin(a) * 1.3); } put(new THREE.SphereGeometry(.16, 16, 10), new THREE.MeshBasicMaterial({color: 0xffc070}), 1.2, .8, -2.5).castShadow = false; }
camera.position.set(0, 1.7, 9); camera.lookAt(0, 2.2, -6);
const own = {sun: {density: .03}, torch: {density: .05}, fire: {density: .06}, mist: {density: .12, height: 1.2, uneven: .8, scale: 3}, all: {density: .03}}[view]; for (const k of ['density', 'size', 'steps', 'uneven', 'height', 'forward', 'samples']) if (Q.has(k)) own[k] = +Q.get(k); if (Q.has('plain')) own.density = 0;
const air = new VolumetricLight(renderer, own); let n = 0;
renderer.setAnimationLoop(() => { air.update(1 / 60); if (Q.has('off')) renderer.render(scene, camera); else air.render(scene, camera); if (++n === 4) { const e = renderer.getContext().getError(); console.log(`VOLUMETRIC ${view} lights ${air.lights.length} gl ${e} OK`); globalThis.__done = true; } });
