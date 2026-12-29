// new Sky({volumetric: true}) beside other things: a village in a valley with mist.
//   ?with=air,bounce,lamps,room,env: also VolumetricLight, Bounce, 60 lamps, a second scene in a corner, scene.environment. ?time= ?weather= ?base= ?thick= ?ortho=1 ?live=1
//   What must take the clouds by itself: standard, basic, lambert, phong, toon materials, a glass, points, a line, a sprite and a ShaderMaterial with the fog of three.js.
import * as THREE from 'three';
import {Sky} from '../js/engine/sky.js';
import {VolumetricLight} from '../js/engine/volumetric.js';
import {Bounce} from '../js/engine/bounce.js';

const query = new URLSearchParams(location.search), more = new Set((query.get('with') ?? '').split(',')), number = (k, v) => +(query.get(k) ?? v);
const renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), wide = innerWidth / innerHeight, camera = query.has('ortho') ? new THREE.OrthographicCamera(-60 * wide, 60 * wide, 60, -60, .1, 2000) : new THREE.PerspectiveCamera(50, wide, .1, 4000); camera.position.set(-46, 22, 78); camera.lookAt(0, 9, 0);

const sky = new Sky({time: number('time', 7.4), weather: query.get('weather') ?? 'mist', volumetric: true, cloudBase: number('base', 700), cloudHeight: number('thick', 800), mistTop: 9, shadow: 90}); scene.add(sky);
const ground = new THREE.Mesh(new THREE.PlaneGeometry(900, 900).rotateX(-Math.PI / 2), new THREE.MeshStandardMaterial({color: 0x5d7a3a, roughness: 1})); ground.receiveShadow = true; scene.add(ground);
const kinds = [THREE.MeshStandardMaterial, THREE.MeshLambertMaterial, THREE.MeshPhongMaterial, THREE.MeshToonMaterial, THREE.MeshBasicMaterial], box = new THREE.BoxGeometry(1, 1, 1).translate(0, .5, 0);
for (let i = 0; i < 40; i++) { const m = new THREE.Mesh(box, new kinds[i % 5]({color: new THREE.Color().setHSL(i * .13 % 1, .35, .55)})), r = 14 + i * 4; m.position.set(Math.sin(i * 2.4) * r, 0, Math.cos(i * 2.4) * r - 30); m.scale.set(4, 5 + i * 7 % 16, 4); m.castShadow = m.receiveShadow = true; scene.add(m); }
const glass = new THREE.Mesh(new THREE.SphereGeometry(6, 32, 16), new THREE.MeshPhysicalMaterial({color: 0xaaccff, transparent: true, opacity: .35, roughness: .1})); glass.position.set(-14, 7, 30); scene.add(glass);
const dots = new THREE.Points(new THREE.BufferGeometry().setAttribute('position', new THREE.BufferAttribute(Float32Array.from({length: 600}, (_, i) => i % 3 === 1 ? i * 7 % 23 : Math.sin(i * 12.9898) * 60), 3)), new THREE.PointsMaterial({color: 0xffee88, size: .6})); scene.add(dots);
scene.add(new THREE.Line(new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(-60, 14, 0), new THREE.Vector3(60, 14, -60)]), new THREE.LineBasicMaterial({color: 0xff3322})));
const flag = new THREE.Sprite(new THREE.SpriteMaterial({color: 0xffffff})); flag.position.set(20, 18, 20); flag.scale.set(3, 2, 1); scene.add(flag);
const own = new THREE.Mesh(box, new THREE.ShaderMaterial({fog: true, uniforms: THREE.UniformsUtils.merge([THREE.UniformsLib.fog, {color: {value: new THREE.Color(0xcc3377)}}]), vertexShader: '#include <fog_pars_vertex>\nvoid main() { vec4 mvPosition = modelViewMatrix * vec4(position, 1.); gl_Position = projectionMatrix * mvPosition;\n#include <fog_vertex>\n}', fragmentShader: '#include <common>\n#include <fog_pars_fragment>\nuniform vec3 color; void main() { gl_FragColor = vec4(color, 1.);\n#include <tonemapping_fragment>\n#include <colorspace_fragment>\n#include <fog_fragment>\n}'})); own.scale.set(5, 20, 5); own.position.set(34, 0, -8); scene.add(own);
if (more.has('lamps')) for (let i = 0; i < 60; i++) { const l = new THREE.PointLight(0xffa040, 60, 16); l.position.set(Math.sin(i * 1.7) * (10 + i), 3, Math.cos(i * 1.7) * (10 + i)); scene.add(l); }
const air = more.has('air') ? new VolumetricLight(renderer, {density: .004}) : null, bounce = more.has('bounce') ? new Bounce(renderer, scene, {workers: 0}) : null;
const room = more.has('room') ? new THREE.Scene() : null, eye = new THREE.PerspectiveCamera(40, 1, .1, 100); if (room) { eye.position.z = 5; room.background = new THREE.Color(0x222222); room.fog = new THREE.Fog(0x222222, 20, 40); const sun = new THREE.DirectionalLight(0xffffff, 3); sun.position.set(1, 1, 2); room.add(sun, new THREE.Mesh(new THREE.SphereGeometry(1.4, 32, 16), new THREE.MeshStandardMaterial({color: 0xffffff}))); }
function draw() {
  camera.updateMatrixWorld(); if (air) air.render(scene, camera); else renderer.render(scene, camera);
  if (room) { renderer.setScissorTest(true); renderer.setScissor(10, 10, 160, 160); renderer.setViewport(10, 10, 160, 160); renderer.render(room, eye); renderer.setScissorTest(false); renderer.setViewport(0, 0, innerWidth, innerHeight); }
}
let t = 0; const step = dt => { t += dt; sky.update(camera, dt); bounce?.update(camera); }; for (let i = 0; i < 40; i++) step(1 / 60); if (more.has('env')) scene.environment = sky.environment(renderer); draw();
const gl = renderer.getContext(), size = renderer.getDrawingBufferSize(new THREE.Vector2()), pixels = new Uint8Array(size.x * size.y * 4); gl.readPixels(0, 0, size.x, size.y, gl.RGBA, gl.UNSIGNED_BYTE, pixels); let sum = 0; for (let i = 0; i < pixels.length; i++) sum = Math.imul(sum, 31) + pixels[i] | 0;
const corner = (() => { if (!room) return ''; const o = (Math.round(90 * size.y / innerHeight) * size.x + Math.round(90 * size.x / innerWidth)) * 4; return `, the ball in the corner ${pixels.slice(o, o + 3)}`; })();
console.log(`CLOUDS ${sky.weather.mist.toFixed(2)} mist, ${renderer.info.programs.length} programs, picture ${(sum >>> 0).toString(16)}${corner}, GL error ${gl.getError()}`); globalThis.__done = true;
if (query.has('live')) renderer.setAnimationLoop(() => { step(1 / 60); draw(); });
