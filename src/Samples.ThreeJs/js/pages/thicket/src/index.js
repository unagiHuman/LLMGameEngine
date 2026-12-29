// terrain.js and sky.js: things that lie in the grass (land.lay), leaves before somebody (land.reveal), haze that is red towards the evening sun (hazeSun).
//   ?view=things | close | lifted (two are taken up) | leaves | sun | away | side | sea; ?plain=1: the same without the three. ?walk=3: he has walked for 3 s. ?time=18.7, ?volumetric=1, ?weather=. ?live=1: goes on.
import * as THREE from 'three';
import {Terrain, hills} from '../js/engine/terrain.js';
import {bush, stone, tree} from '../js/engine/plants.js';
import {Sky} from '../js/engine/sky.js';
import {Ocean} from '../js/engine/ocean.js';
import {Particles, looks} from '../js/engine/particles.js';

const query = new URLSearchParams(location.search), plain = query.has('plain'), view = query.get('view') ?? 'things', low = ['sun', 'away', 'side', 'sea'].includes(view), renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(55, innerWidth / innerHeight, .1, 4000);
const sky = new Sky({time: +(query.get('time') ?? (low ? 18.75 : 10)), weather: query.get('weather') ?? 'clear', haze: low ? 1 : .35, hazeSun: plain ? 0 : 1, volumetric: query.has('volumetric')}); scene.add(sky);
const land = new Terrain({size: 1000, height: hills({height: 90, width: 300, seed: 6}), layers: [{kind: 'grass', grass: true}, {kind: 'forest', where: (x, z, y, slope) => slope < 26 ? .35 : 0}, {kind: 'rock', steeper: [31, 40]}]}); scene.add(land);
const X = 40, Z = 20, open = view === 'leaves' ? 0 : 9; land.plant([tree({kind: 'oak', seed: 1, height: 6}), tree({kind: 'birch', seed: 2, height: 7}), tree({kind: 'pine', seed: 3, height: 9})], {spacing: view === 'leaves' ? 3.4 : 8, flatter: 32, where: (x, z) => Math.hypot(x - X, z - Z) > open ? .8 : 0}); land.plant([bush({seed: 1}), stone({seed: 2, size: .7})], {spacing: 7, where: (x, z) => Math.hypot(x - X, z - Z) > 5 ? .5 : 0});
const sea = view === 'sea' ? new Ocean({wind: 4, ground: land, groundSize: 1000}) : null; if (sea) { sea.position.y = 6; scene.add(sea); }

// to pick up: branches, a box, a plate; a bench
const wood = new THREE.MeshStandardMaterial({color: 0x6d5038, roughness: .9}), things = new THREE.Group(); scene.add(things); const put = (geometry, x, z, turn, high, roll = 0) => { const m = new THREE.Mesh(geometry, wood); m.castShadow = m.receiveShadow = true; m.rotation.set(0, turn, roll, 'YXZ'); const y = land.heightAt(X + x, Z + z); m.position.set(X + x, y + high, Z + z); if (roll) m.quaternion.premultiply(new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 1, 0), land.normalAt(X + x, Z + z))); things.add(m); return m; };
const items = [[-1.6, .4, .3], [.2, -.7, 1.4], [1.7, .8, 2.3], [-.4, 1.7, -.5]].map(([x, z, turn]) => put(new THREE.CylinderGeometry(.045, .06, 1.1, 10), x, z, turn, .06, Math.PI / 2)); items.push(put(new THREE.BoxGeometry(.6, .35, .4), 3.1, -1, .5, .17), put(new THREE.CylinderGeometry(.16, .12, .03, 24), -2.9, -.8, 0, .03)); const bench = put(new THREE.BoxGeometry(1.8, .12, .4), -.6, -2.6, .2, .4); for (const s of [-.7, .7]) { const leg = new THREE.Mesh(new THREE.BoxGeometry(.1, .4, .36), wood); leg.position.set(s, -.22, 0); leg.castShadow = true; bench.add(leg); }
if (view === 'lifted') { items[0].visible = false; items[1].position.y += 1.1; }
const hero = new THREE.Group(), coat = new THREE.MeshStandardMaterial({color: 0xb4472f, roughness: .8}); for (const [g, y] of [[new THREE.CapsuleGeometry(.22, .8), .95], [new THREE.SphereGeometry(.14, 24, 16), 1.62]]) { const m = new THREE.Mesh(g, coat); m.position.y = y; m.castShadow = true; hero.add(m); } scene.add(hero);
if (!plain) { land.lay([...items, bench]); land.reveal(hero); }
const smoke = view === 'side' ? new Particles({...looks.smoke, scale: 6, rate: 12}) : null; if (smoke) { smoke.position.set(X, land.heightAt(X, Z + 5), Z + 5); scene.add(smoke); }

let t = 0; function step(dt = 1 / 60) {
  t += dt; const x = X + (view === 'leaves' ? -4 + t : 4.4), z = Z + (view === 'leaves' ? 3 : -2.4); hero.position.set(x, land.heightAt(x, z), z);
  if (low) { const s = sky.sunward, l = Math.hypot(s.x, s.z), a = Math.atan2(s.z, s.x) + {sun: 0, sea: 0, away: Math.PI, side: Math.PI / 2}[view]; camera.position.set(X, land.heightAt(X, Z) + (sea ? 40 : 14), Z); camera.lookAt(X + 100 * Math.cos(a), camera.position.y - (sea ? 12 : 4), Z + 100 * Math.sin(a)); }
  else if (view === 'leaves') { camera.position.set(x + 1.2, hero.position.y + 2.3, z + 4.6); camera.lookAt(x, hero.position.y + 1.2, z); }
  else { const c = view === 'close'; camera.position.set(X + (c ? .6 : 0), land.heightAt(X, Z + 6) + (c ? .9 : 2.6), Z + (c ? 3 : 7)); camera.lookAt(X + (c ? .2 : 0), land.heightAt(X, Z) + (c ? .1 : 0), Z - (c ? .4 : 0)); }
  sky.update(camera, dt); land.update(camera, dt); sea?.update(dt); smoke?.update(dt, camera);
}
const until = Math.max(1, Math.round(+(query.get('walk') ?? 0) * 60)); step(); for (let i = 1; i < until + (smoke ? 240 : 0); i++) step(); renderer.render(scene, camera);
console.log(`THICKET ${view}${plain ? ' plain' : ''}: ${items.length} things, ${renderer.info.render.triangles} triangles in ${renderer.info.render.calls} calls`); globalThis.__done = true;
renderer.setAnimationLoop(() => { if (query.has('live')) step(); renderer.render(scene, camera); });
