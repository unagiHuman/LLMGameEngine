// A night market with many small lamps: plain three.js, nothing about the engine in it.
//   ?measure=1: 1920x1080, the milliseconds of a picture (GPU and all) in the console
//   ?check=1, ?check=2 (shadows): many scenes drawn both ways, compared (check.js)
//   ?n=64 lamps   ?kind=point|spot|mixed   ?reach=8 metres (0: no end)   ?look=standard|phong|lambert|physical|toon   ?still=1   ?lamps=0: as three.js does it   ?shadow=2 of them cast shadows   ?hall=24: torches in a hall (hall.js)   ?walk=8 things that walk about   ?sway=1: the lamps swing (also while measured)
import * as THREE from 'three';
const ask = new URLSearchParams(location.search), num = (k, d) => ask.has(k) ? Number(ask.get(k)) : d;
const N = num('n', 64), KIND = ask.get('kind') ?? 'point', REACH = num('reach', 8), LOOK = ask.get('look') ?? 'standard', STILL = ask.has('still');
let seed = 7; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;

const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(1); const MEASURE = ask.has('measure'), wideScreen = MEASURE ? [1920, 1080] : [innerWidth, innerHeight]; renderer.setSize(...wideScreen); renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.append(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0x05070d); scene.add(new THREE.AmbientLight(0x8899cc, .15));
const camera = new THREE.PerspectiveCamera(60, wideScreen[0] / wideScreen[1], .1, 200);

const Material = {standard: THREE.MeshStandardMaterial, phong: THREE.MeshPhongMaterial, lambert: THREE.MeshLambertMaterial, physical: THREE.MeshPhysicalMaterial, toon: THREE.MeshToonMaterial}[LOOK];
const make = (color, rough) => { const m = new Material({color}); if ('roughness' in m) m.roughness = rough; if (LOOK === 'physical') m.clearcoat = .5; return m; };
const ground = new THREE.Mesh(new THREE.PlaneGeometry(120, 120), make(0x777066, .6)); ground.rotation.x = -Math.PI / 2; scene.add(ground);
const stalls = new THREE.InstancedMesh(new THREE.BoxGeometry(1, 1, 1), make(0xffffff, .8), 400), m = new THREE.Matrix4(), c = new THREE.Color();
for (let i = 0; i < 400; i++) { const x = (i % 20 - 9.5) * 5, z = (Math.floor(i / 20) - 9.5) * 5, h = .8 + rnd() * 2; stalls.setMatrixAt(i, m.makeScale(1.6 + rnd(), h, 1.4 + rnd()).setPosition(x + rnd(), h / 2, z + rnd())); stalls.setColorAt(i, c.setHSL(rnd(), .35, .6)); }
scene.add(stalls);

const wide = Math.ceil(Math.sqrt(N)), gap = 90 / wide, lamps = [], bulb = new THREE.SphereGeometry(.12, 12, 8);
for (let i = 0; i < N; i++) {
  const color = new THREE.Color().setHSL(.02 + rnd() * .14, .9, .6), spot = KIND === 'spot' || (KIND === 'mixed' && i % 2);
  const lamp = spot ? new THREE.SpotLight(color, 60, REACH, .8, .4) : new THREE.PointLight(color, 14, REACH);
  lamp.position.set((i % wide - (wide - 1) / 2) * gap, 2.6 + rnd() * .8, (Math.floor(i / wide) - (wide - 1) / 2) * gap + 2.2); lamp.userData = {home: lamp.position.clone(), t: rnd() * 9};
  lamp.add(new THREE.Mesh(bulb, new THREE.MeshBasicMaterial({color}))); scene.add(lamp); if (spot) { lamp.target.position.set(lamp.position.x, 0, lamp.position.z); scene.add(lamp.target); } lamps.push(lamp);
}
if (ask.get('lamps') === '0') scene.userData.lamps = false;
for (let i = 0; i < num('shadow', 0); i++) { lamps[i].castShadow = true; renderer.shadowMap.enabled = stalls.castShadow = ground.receiveShadow = stalls.receiveShadow = true; }
const walkers = Array.from({length: num('walk', 0)}, (_, i) => { const o = new THREE.Mesh(new THREE.CapsuleGeometry(.35, 1.1, 6, 16), make(0xddbb99, .7)); o.castShadow = o.receiveShadow = true; scene.add(o); return o; });
const go = t => { walkers.forEach((o, i) => o.position.set(Math.sin(t * .5 + i * 2.4) * (3 + i), .9, 14 + Math.cos(t * .5 + i * 2.4) * (3 + i))); if (!STILL) for (const l of lamps) l.position.x = l.userData.home.x + Math.sin(t + l.userData.t) * .25; };
let frame = 0;
if (ask.has('hall')) import('./hall.js').then(m => m.hall(renderer, ask)).catch(e => console.error('LIGHTS ' + e.stack)); else renderer.setAnimationLoop(() => {
  const t = STILL ? 0 : frame / 60; frame++;
  camera.position.set(Math.sin(t * .2) * 6, 5, 40); camera.lookAt(0, 0, 8);
  go(STILL ? frame / 60 : t);
  const began = performance.now(); renderer.render(scene, camera);
  const gl = renderer.getContext(); if (frame === 1 && MEASURE) { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4)); console.log(`LIGHTS first picture after ${(performance.now() - began).toFixed(0)} ms`); }
  if (frame === 3) console.log(`LIGHTS by ${renderer.info.programs.some(p => gl.getShaderSource(p.fragmentShader)?.includes('ENGINE_LAMPS')) ? 'the engine' : 'three.js'} n ${N} ${KIND} ${LOOK} reach ${REACH} calls ${renderer.info.render.calls} programs ${renderer.info.programs.length} glerror ${gl.getError()}`);
  if (frame === 6 && MEASURE) {
    const one = new Uint8Array(4), wait = () => gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, one), times = [];
    for (let r = 0; r < 5; r++) { wait(); const from = performance.now(); for (let i = 0; i < 20; i++) { if (walkers.length || ask.has('sway')) go((r * 20 + i) / 60); renderer.render(scene, camera); } const cpu = performance.now() - from; wait(); times.push([(performance.now() - from) / 20, cpu / 20]); }
    times.sort((a, b) => a[0] - b[0]); console.log(`LIGHTS measure n ${N} ${KIND} ${LOOK}: ${times[2][0].toFixed(2)} ms a picture, script ${times[2][1].toFixed(2)} ms`);
  }
  if (frame === 8) (ask.has('check') ? import('./check.js').then(m => m.check(renderer, num('check'))).catch(e => console.error('LIGHTS ' + e.stack)) : Promise.resolve()).then(() => { globalThis.__done = true; });
});
