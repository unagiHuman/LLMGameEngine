import * as THREE from 'three';
import {EffectComposer} from 'three/addons/postprocessing/EffectComposer.js';
import {RenderPass} from 'three/addons/postprocessing/RenderPass.js';
import {GTAOPass} from 'three/addons/postprocessing/GTAOPass.js';
import {SSRPass} from 'three/addons/postprocessing/SSRPass.js';
import {TAARenderPass} from 'three/addons/postprocessing/TAARenderPass.js';
import {CSM} from 'three/addons/csm/CSM.js';
import {LIMIT, SPEED, Mover} from './parts.ts';

type Press = Pick<PointerEvent, 'button' | 'clientX' | 'clientY' | 'pointerId'>;
const renderer = new THREE.WebGLRenderer({antialias: true});
renderer.shadowMap.enabled = true;
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 2, 0.1, 100);
camera.position.set(0, 3, 9);
camera.lookAt(0, 0, 0);
const floor = new THREE.Mesh(new THREE.PlaneGeometry(12, 12), new THREE.MeshStandardMaterial({color: 0x8899aa, roughness: 0.4}));
floor.rotation.x = -Math.PI / 2;
floor.position.y = -1;
floor.receiveShadow = true;
const box = new THREE.Mesh(new THREE.BoxGeometry(1.5, 1.5, 1.5), new THREE.MeshStandardMaterial({color: 0xcc6633}));
box.castShadow = true;
const group = new THREE.Group();
group.add(floor, box);
scene.add(group, new THREE.HemisphereLight(0xffffff, 0x445566, 1));
const solid = group.children.slice(1) as THREE.Mesh[];
const faces = solid.length > 5 ? solid.map(m => m.position.x) : [];
const csm = new CSM({camera, parent: scene, cascades: 3, maxFar: 40, shadowMapSize: 1024, lightDirection: new THREE.Vector3(-1, -2, -1).normalize(), lightIntensity: 2});
csm.fade = true;
csm.setupMaterial(floor.material);
csm.setupMaterial(box.material);
const mode: string = window.location.search;
const composer = new EffectComposer(renderer);
const steady = new TAARenderPass(scene, camera, 0x000000, 0);
steady.sampleLevel = 2;
steady.unbiased = false;
composer.addPass(mode.includes('taa') ? steady : new RenderPass(scene, camera));
if (mode.includes('gtao')) {
  const ao = new GTAOPass(scene, camera, 640, 320);
  ao.output = GTAOPass.OUTPUT.Default;
  ao.blendIntensity = 0.9;
  ao.updateGtaoMaterial({radius: 0.5, distanceExponent: 1, thickness: 1, scale: 1, samples: 16, distanceFallOff: 1, screenSpaceRadius: false});
  ao.updatePdMaterial({lumaPhi: 10, depthPhi: 2, normalPhi: 3, radius: 4, radiusExponent: 1, rings: 2, samples: 16});
  composer.addPass(ao);
}
if (mode.includes('ssr')) {
  const ssr = new SSRPass({renderer, scene, camera, width: 640, height: 320, selects: solid, groundReflector: null});
  ssr.maxDistance = 8;
  ssr.thickness = 0.1;
  ssr.opacity = 0.7;
  composer.addPass(ssr);
}
let pointer = -1, x = 0, y = 0;
function press(e: Press): void { if (e.button !== 0) return; pointer = e.pointerId; x = e.clientX; y = e.clientY; }
window.addEventListener('pointerdown', press);
window.addEventListener('pointerup', e => { if (e.pointerId === pointer) pointer = -1; });
window.addEventListener('wheel', e => { y += e.deltaY; }, {passive: true});
window.addEventListener('contextmenu', e => e.preventDefault());
window.addEventListener('contextmenu', e => { e.preventDefault(); });
const mover = new Mover(), move = mover.move.bind(mover);
Object.assign(box, {renderOrder: 1, frustumCulled: false});
renderer.setAnimationLoop((time: number) => {
  move(SPEED, LIMIT);
  solid[0].rotation.y = 0.5 + 0 * (time + faces.length + x + y + mover.x);
  csm.update();
  composer.render();
});
