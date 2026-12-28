// terrain.js: a kilometre of hills.
//   ?at=3: that moment, in steps of 1/60 s. ?live=1: goes on. ?view=near | far | high | slope: where the camera is.
import * as THREE from 'three';
import {Terrain, hills} from '../js/engine/terrain.js';
import {bush, stone, tree} from '../js/engine/plants.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(55, innerWidth / innerHeight, .1, 4000); scene.background = new THREE.Color(0xa9c4dc); scene.fog = new THREE.Fog(0xa9c4dc, 150, 1500);
const sun = new THREE.DirectionalLight(0xfff0d8, 3.4); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); sun.shadow.bias = -.0004; sun.shadow.normalBias = .05; Object.assign(sun.shadow.camera, {left: -70, right: 70, top: 70, bottom: -70, near: 1, far: 500}); scene.add(sun, sun.target, new THREE.HemisphereLight(0xbfd8f0, 0x6a6048, 1.1));

const land = new Terrain({size: 1000, height: hills({height: 110, width: 420, seed: 4}), erosion: .5, layers: [
  {kind: 'grass', grass: true}, {kind: 'forest', where: (x, z, y, slope) => y > 14 && y < 60 && slope < 26 ? .5 : 0}, {kind: 'rock', steeper: [31, 40]}, {kind: 'snow', above: [84, 96], flatter: [46, 38]}, {kind: 'gravel', name: 'path', painted: true}]});
scene.add(land); land.road([[-220, 60], [-120, 10], [-40, 30], [30, 0], [120, 40], [260, 0]], {width: 3.5, layer: 'path'});
const pines = land.plant([1, 2, 3].map(seed => tree({kind: 'pine', seed})), {spacing: 7, flatter: 30, above: 9, below: [80, 66], where: (x, z, y) => .75 * Math.max(0, Math.sin(x * .011 + 1) + Math.cos(z * .013)), clear: 2});
const oaks = land.plant([1, 2].map(seed => tree({kind: 'oak', seed})), {spacing: 16, flatter: 22, below: 12, where: () => .3, clear: 3});
const bushes = land.plant([bush({seed: 1}), bush({seed: 2, height: .8})], {spacing: 9, flatter: 32, below: 60, where: () => .35, shadow: 50});
const stones = land.plant([1, 2, 3].map(seed => stone({seed})), {spacing: 10, scale: [.3, 1.8], where: () => .3, lean: .7, clear: 1});

if (query.get('view') === 'trees') [tree({kind: 'pine'}), tree({kind: 'oak'}), tree({kind: 'birch'}), bush(), stone()].forEach((o, i) => [0, 1, 2].forEach(form => { const g = o.levels[form].object, x = 219 + form * 12, z = -52 + i * 6 + (i > 2 ? 3 : 0) - (i > 3 ? 3 : 0); g.removeFromParent(); g.position.set(x, land.heightAt(x, z), z); scene.add(g); })); // the three forms of each, side by side

const VIEWS = {near: [[30, 1.7, 4], [60, 0, 12]], far: [[-40, 14, 30], [120, 6, -40]], high: [[-300, 160, 300], [60, 10, -40]], slope: [[100, 3, -60], [140, 12, -110]], trees: [[200, 4, -40], [214, 4.6, -40]]}, [from, to] = VIEWS[query.get('view') ?? 'far'];
let t = 0; function step(dt = 1 / 60) {
  t += dt; const x = from[0] + t * 1.5, z = from[2]; camera.position.set(x, land.heightAt(x, z) + from[1], z); camera.lookAt(to[0] + t * 1.5, land.heightAt(to[0], to[2]) + to[1], to[2]);
  sun.target.position.copy(camera.position); sun.position.copy(camera.position).add(new THREE.Vector3(120, 130, 60)); land.update(camera, dt);
}
const until = Math.round(+(query.get('at') ?? 0) * 60); step(); for (let i = 1; i < until; i++) step(); const start = performance.now(); renderer.render(scene, camera);
const gl = renderer.getContext(), size = renderer.getDrawingBufferSize(new THREE.Vector2()), pixels = new Uint8Array(size.x * size.y * 4); gl.readPixels(0, 0, size.x, size.y, gl.RGBA, gl.UNSIGNED_BYTE, pixels); let sum = 0; for (let i = 0; i < pixels.length; i++) sum = Math.imul(sum, 31) + pixels[i] | 0;
let made = 0; for (const h of land.heights) made = Math.imul(made, 31) + Math.round(h * 1000) | 0;
console.log(`LAND at ${t.toFixed(2)}: heights ${(made >>> 0).toString(16)} ${land.lowest.toFixed(2)}..${land.highest.toFixed(2)} m, triangles ${land.triangles}, ${pines.count} pines ${oaks.count} oaks ${bushes.count} bushes ${stones.count} stones, ${renderer.info.render.triangles} drawn in ${renderer.info.render.calls} calls, first picture ${Math.round(performance.now() - start)} ms, picture ${(sum >>> 0).toString(16)}`); globalThis.__done = true;
if (query.has('live')) renderer.setAnimationLoop(() => { step(); renderer.render(scene, camera); });
