// Sound: Web Audio on its own context, three.js sounds with a filter and a place, a file, events and an analyser.
import * as THREE from 'three';
import { Chime } from './chime.js';

const renderer = new THREE.WebGLRenderer({ antialias: true });
renderer.setSize(window.innerWidth, window.innerHeight);
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0x102030);
const camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 100);
camera.position.set(0, 1, 6);
camera.lookAt(0, 0, 0);
scene.add(camera);

const listener = new THREE.AudioListener();
camera.add(listener);
listener.setMasterVolume(0.8);

let seed = 5;
const noise = () => ((seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0) / 4294967296) * 2 - 1;
function wind(ctx: BaseAudioContext, seconds: number): AudioBuffer {
  const b = ctx.createBuffer(2, Math.floor(seconds * ctx.sampleRate), ctx.sampleRate);
  for (let c = 0; c < b.numberOfChannels; c++) {
    const d = b.getChannelData(c);
    let low = 0;
    for (let i = 0; i < d.length; i++) { low += 0.05 * (noise() - low); d[i] = low; }
  }
  return b;
}
const air = new THREE.Audio(listener);
const filter: BiquadFilterNode = listener.context.createBiquadFilter();
filter.type = 'lowpass'; filter.frequency.value = 500; filter.Q.value = 0.8;
air.setBuffer(wind(listener.context, 0.4)).setLoop(true).setVolume(0.6);
air.setFilter(filter);
air.play();

const box = new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshBasicMaterial({ color: 0xffaa33 }));
scene.add(box);
const hum = new THREE.PositionalAudio(listener);
const wave = listener.context.createOscillator();
wave.type = 'triangle'; wave.frequency.value = 220;
hum.setNodeSource(wave);
wave.start();
hum.setRefDistance(2); hum.setRolloffFactor(1.5); hum.setDirectionalCone(120, 200, 0.3);
box.add(hum);
const meter = new THREE.AudioAnalyser(hum, 64);

const ding = new THREE.Audio(listener);
new THREE.AudioLoader().load('assets/ding.wav', buffer => { ding.setBuffer(buffer); ding.setPlaybackRate(1.25); });

const chime: Chime | null = typeof AudioContext !== 'function' ? null : new Chime(null);
const near = new Chime(listener.context);
const resume = () => { if (listener.context.state !== 'running') void listener.context.resume(); };
window.addEventListener('pointerdown', resume);

let last = -1;
renderer.setAnimationLoop((time: number) => {
  const t = time / 1000;
  // Odd steps: 1/60 s is 6.25 blocks of 128 samples, so none falls on the edge of a block.
  const step = Math.round(t * 60), fresh = step !== last;
  last = step;
  box.position.set(3 * Math.sin(t * 2), 0, 3 * Math.cos(t * 2));
  box.rotation.y = t;
  if (fresh && step === 61 && ding.buffer) ding.play();
  if (fresh && step === 21) air.pause();
  if (fresh && step === 31) air.play();
  if (fresh && step % 10 === 3) { filter.frequency.setTargetAtTime(500 + 300 * Math.sin(t * 5), listener.context.currentTime, 0.1); chime?.ring(step); near.ring(step * 2); }
  box.scale.setScalar(1 + meter.getAverageFrequency() / 255 + 0.1 * (chime?.finished ?? 0));
  renderer.render(scene, camera);
});
