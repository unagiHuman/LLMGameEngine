// terrain.js: a kilometre of hills.
//   ?time=18.4: hours. ?weather=clear | fair | cloudy | overcast | rain | storm | snow | fog.
//   ?sea=4: a sea at that height, into which the river runs; ?view=mouth is there. ?view=river&along=.3 | fall | trees.
//   ?volumetric=1: clouds with a body, mist and shadows of clouds; ?weather=mist; ?view=up | above | inside | valley, ?fly=100: that way with 100 m/s, ?base=60&thick=200: low clouds.
//   ?at=3: that moment, in steps of 1/60 s. ?live=1: goes on. ?bounce=1: the light that the ground gives back. ?view=near | far | high | slope: where the camera is.
import * as THREE from 'three';
import {Terrain, hills} from '../js/engine/terrain.js';
import {bush, stone, tree} from '../js/engine/plants.js';
import {Sky} from '../js/engine/sky.js';
import {River} from '../js/engine/river.js';
import {Ocean} from '../js/engine/ocean.js';
import {Bounce} from '../js/engine/bounce.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(55, innerWidth / innerHeight, .1, 4000); 
const sky = new Sky({time: +(query.get('time') ?? 9.5), weather: query.get('weather') ?? 'fair', volumetric: query.has('volumetric'), cloudBase: +(query.get('base') ?? 900), cloudHeight: +(query.get('thick') ?? 900), beams: +(query.get('beams') ?? 1)}); scene.add(sky);

const land = new Terrain({size: 1000, height: hills({height: 110, width: 420, seed: 4}), erosion: .5, layers: [
  {kind: 'grass', grass: true}, {kind: 'forest', where: (x, z, y, slope) => y > 14 && y < 60 && slope < 26 ? .5 : 0}, {kind: 'rock', steeper: [31, 40]}, {kind: 'snow', above: [84, 96], flatter: [46, 38]}, {kind: 'gravel', name: 'path', painted: true}]});
scene.add(land); land.road([[-220, 60], [-120, 10], [-40, 30], [30, 0], [120, 40], [260, 0]], {width: 3.5, layer: 'path'});
const sea = query.has('sea') ? new Ocean({wind: 5, ground: land, groundSize: 1000}) : null; if (sea) { sea.position.y = +query.get('sea'); scene.add(sea); }
const river = new River(land, {from: [-60, -140], width: [3, 7], depth: 1.1, sea}); scene.add(river);
const pines = land.plant([1, 2, 3].map(seed => tree({kind: 'pine', seed})), {spacing: 7, flatter: 30, above: 9, below: [80, 66], where: (x, z, y) => .75 * Math.max(0, Math.sin(x * .011 + 1) + Math.cos(z * .013)), clear: 2});
const dry = sea ? sea.position.y + .8 : null;
const oaks = land.plant([1, 2].map(seed => tree({kind: 'oak', seed})), {spacing: 16, flatter: 22, above: dry, below: 12, where: () => .3, clear: 3});
const bushes = land.plant([bush({seed: 1}), bush({seed: 2, height: .8})], {spacing: 9, flatter: 32, above: dry, below: 60, where: () => .35, shadow: 50});
const stones = land.plant([1, 2, 3].map(seed => stone({seed})), {spacing: 10, scale: [.3, 1.8], where: () => .3, lean: .7, clear: 1});

if (query.get('view') === 'trees') [tree({kind: 'pine'}), tree({kind: 'oak'}), tree({kind: 'birch'}), bush(), stone()].forEach((o, i) => [0, 1, 2].forEach(form => { const g = o.levels[form].object, x = 219 + form * 12, z = -52 + i * 6 + (i > 2 ? 3 : 0) - (i > 3 ? 3 : 0); g.removeFromParent(); sky.soak(g); g.position.set(x, land.heightAt(x, z), z); scene.add(g); })); // the three forms of each, side by side

land.plant([4, 5].map(seed => stone({seed, flat: 1})), {spacing: 3.2, scale: [.5, 2], water: true, where: (x, z) => river.heightAt(x, z) > -Infinity ? .22 : 0});

const half = river.line[Math.floor(river.line.length * +(query.get('along') ?? .5))], next = river.line[Math.min(river.line.length - 1, river.line.indexOf(half) + 16)], fall = river.falls.reduce((a, b) => b.height > (a?.height ?? 0) ? b : a, null) ?? {x: half[0], z: half[1]};
const last = river.line.at(-1), before = river.line[Math.max(0, river.line.length - 40)];
const w = sky.sunward, flat = Math.hypot(w.x, w.z) || 1, VIEWS = {sun: [[-300, 160, 300], [-300 + w.x / flat * 100, 160 + +(query.get('up') ?? 12), 300 + w.z / flat * 100]], mouth: [[before[0], 5, before[1]], [last[0], 0, last[1]]], river: [[half[0], 2.6, half[1]], [next[0], .3, next[1]]], fall: [[...river.line[Math.min(river.line.length - 1, (fall.foot ?? 0) + 14)]].flatMap((v, i) => i ? [fall.height * .35 + 2.2, v] : [v]), [fall.x, fall.height * .4, fall.z]], near: [[30, 1.7, 4], [60, 0, 12]], far: [[-40, 14, 30], [120, 6, -40]], high: [[-300, 160, 300], [60, 10, -40]], slope: [[100, 3, -60], [140, 12, -110]], trees: [[200, 4, -40], [214, 4.6, -40]], up: [[-40, 14, 30], [120, 60, -40]], above: [[-300, 2300, 300], [900, 1500, -900]], inside: [[-300, 1200, 300], [900, 1220, -900]], valley: [[-300, 95, 300], [60, 0, -40]]}, [from, to] = VIEWS[query.get('view') ?? 'far'];
const bounce = query.has('bounce') ? new Bounce(renderer, scene) : null;
const fly = +(query.get('fly') ?? 0); let t = 0; function step(dt = 1 / 60) {
  t += dt; const x = from[0] + t * 1.5, z = from[2]; camera.position.set(x, land.heightAt(x, z) + from[1], z); camera.lookAt(to[0] + t * 1.5, land.heightAt(to[0], to[2]) + to[1], to[2]);
  if (fly) { camera.position.set(from[0], from[1], from[2]); camera.lookAt(...to); camera.translateZ(-t * fly); } sky.update(camera, dt); land.update(camera, dt); river.update(dt); sea?.update(dt); bounce?.update(camera);
}
const until = Math.round(+(query.get('at') ?? 0) * 60); step(); for (let i = 1; i < until; i++) step(); const start = performance.now(); renderer.render(scene, camera);
const gl = renderer.getContext(), size = renderer.getDrawingBufferSize(new THREE.Vector2()), pixels = new Uint8Array(size.x * size.y * 4); gl.readPixels(0, 0, size.x, size.y, gl.RGBA, gl.UNSIGNED_BYTE, pixels); let sum = 0; for (let i = 0; i < pixels.length; i++) sum = Math.imul(sum, 31) + pixels[i] | 0;
let made = 0; for (const h of land.heights) made = Math.imul(made, 31) + Math.round(h * 1000) | 0;
console.log(`LAND at ${t.toFixed(2)}: heights ${(made >>> 0).toString(16)} ${land.lowest.toFixed(2)}..${land.highest.toFixed(2)} m, triangles ${land.triangles}, ${pines.count} pines ${oaks.count} oaks ${bushes.count} bushes ${stones.count} stones, river ${river.long.toFixed(0)} m with ${river.falls.map(f => f.height.toFixed(1)).join('/')} m falls and ${river.stones.length} stones, ${renderer.info.render.triangles} drawn in ${renderer.info.render.calls} calls, first picture ${Math.round(performance.now() - start)} ms, picture ${(sum >>> 0).toString(16)}`); globalThis.__done = true;
if (query.has('live')) renderer.setAnimationLoop(() => { step(); renderer.render(scene, camera); });
