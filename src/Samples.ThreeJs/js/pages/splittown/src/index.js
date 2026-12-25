// A town that was one file: `engine split town.glb src/town`, then js/engine/world.js loads the squares around the camera. Made by ../make.mjs.
// ?whole=1: the one file, as it is. ?all=1: every square at once (the same picture as ?whole=1). ?still=1: stays at the start. ?speed=N m/s.
import * as THREE from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {World} from '../js/engine/world.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xa9cfe8); scene.fog = new THREE.Fog(0xa9cfe8, 200, 760); scene.add(new THREE.HemisphereLight(0xe6f1ff, 0x8a7a66, 1.2));
const camera = new THREE.PerspectiveCamera(60, innerWidth / innerHeight, .1, 1200), hud = document.getElementById('hud'), started = performance.now(), loader = new GLTFLoader(), mixers = new Map(), world = new World(scene, {distance: query.has('all') ? 1500 : 160, farDistance: query.has('all') ? 0 : 760, renderer});
const place = d => { camera.position.set(3, 14, 420 - d); camera.rotation.set(-.08, .3 * Math.sin(d * .012), 0, 'YXZ'); camera.updateMatrixWorld(); }; place(0);
const turn = g => { if (g.animations?.length) { const m = new THREE.AnimationMixer(g); m.clipAction(g.animations[0]).play(); mixers.set(g, m); } };
world.entered = turn; world.left = g => mixers.delete(g); let ready = false, frame = 0, went = 0, last = null, worst = 0;
if (query.has('whole')) { const gltf = await loader.loadAsync('./town.glb'); gltf.scene.animations = gltf.animations; scene.add(gltf.scene); turn(gltf.scene); } else { await world.open('./town/', loader); await world.load(camera.position); }
ready = true; if (query.has('quiet')) hud.hidden = true; console.log(`SPLIT ready in ${(performance.now() - started).toFixed(0)} ms`);
renderer.setAnimationLoop(now => {
  const dt = last === null ? 0 : Math.min(.1, (now - last) / 1000); last = now; frame++; if (!query.has('still')) went = (went + dt * (Number(query.get('speed')) || 14)) % 840; place(went);
  if (!query.has('whole')) world.update(camera); worst = Math.max(worst, world.stats.ms); for (const m of mixers.values()) m.setTime(query.has('still') ? 1 : now / 1000); renderer.render(scene, camera);
  if (frame % 60 === 0) { const m = renderer.info.memory; console.log(`SPLIT frame ${frame} at ${went.toFixed(0)} m squares ${world.stats.near} far ${world.stats.far} waiting ${world.stats.waiting} failed ${world.stats.failed} geometries ${m.geometries} textures ${m.textures} programs ${renderer.info.programs.length} mills ${mixers.size} calls ${renderer.info.render.calls} triangles ${renderer.info.render.triangles} worst update ${worst.toFixed(1)} ms`); worst = 0; }
  if (!query.has('quiet') && frame % 20 === 1) hud.textContent = `${went.toFixed(0)} m　区画 ${world.stats.near}　遠景 ${world.stats.far}`;
});
