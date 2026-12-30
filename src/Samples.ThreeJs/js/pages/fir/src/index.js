// ?view=near | middle | far | walk   &time=11 or 18.5   &at=seconds to pause.
// 1-4 select the view. T toggles evening. ?view=plain uses ordinary three.js lights.
import * as THREE from 'three';
import {fir} from 'engine/fir';
import {Terrain} from '../js/engine/terrain.js';
import {Sky} from '../js/engine/sky.js';

const query = new URLSearchParams(location.search);
let view = query.get('view') || 'middle';
const renderer = new THREE.WebGLRenderer({antialias:true, preserveDrawingBuffer:true});
renderer.setPixelRatio(devicePixelRatio);
renderer.setSize(innerWidth,innerHeight);
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(57,innerWidth/innerHeight,.06,800);
const sky = new Sky({time:Number(query.get('time') ?? 11), weather:'fair', shadow:135, haze:.87});
const trees = [1,2,3].map(seed => fir({height:16,seed}));
const plain = view === 'plain';
if (plain) {
  scene.background = new THREE.Color(0xb4cee1);
  scene.add(trees[0].clone(), new THREE.HemisphereLight(0xdfefff,0xb8a486,1.6),
    new THREE.DirectionalLight(0xffe5be,3).translateX(4).translateY(6).translateZ(3));
} else scene.add(sky);

const land = new Terrain({size:240, spacing:.6,
  height:(x,z) => Math.max(0,Math.hypot(x*.85,z-9)-21)*(.28+.1*Math.sin(x*.055+z*.03)+.04*Math.cos(z*.18))+
    .3*Math.sin(.18*x)*Math.sin(.3*z),
  layers:[{kind:'grass', grass:{height:.14,distance:26}}, {kind:'rock',steeper:[30,47]}]});
if (!plain) {
  scene.add(land);
  // One tree in the clearing, a mixed stand on the slopes.
  land.plant(trees[0], {spacing:240, scale:1, seed:4825});
  const stand = land.plant(trees,{spacing:7,scale:[.58,1.34], shadow:205, flatter:44,
    where:(x,z) => Math.hypot(x,z-9)<18 ? 0 : .84+.35*Math.sin(x*.13+z*.16)});
  console.log('Fir stand',stand.count+1);
}
const focus = new THREE.Object3D();
focus.position.set(1,2.2,-3);
function select() {
  if (!plain) land.reveal(view==='walk' ? focus : null,{radius:1.05});
}
select();
addEventListener('keydown',e=>{
  if (plain) return;
  if (e.code === 'KeyT') sky.time = sky.time > 15 ? 11 : 18.5;
  if (/^[1-4]$/.test(e.key)) {view = ['near','middle','far','walk'][Number(e.key)-1]; select();}
});
let frames = 0;
function draw(t,dt) {
  const x = 2.5+2.15*Math.sin(t*1.4-1.57);
  const [eye,aim] = ({
    near:[[1.65,1.68,1.4],[-.89,4.6,.4]],
    middle:[[4,2,20],[0,7,0]],
    plain:[[4,2,20],[0,7,0]],
    far:[[12,42,67],[0,10,-17]],
    walk:[[x,2.94,3],[1,3.14,-3]]
  })[view];
  camera.position.set(...eye);
  camera.lookAt(...aim);
  if (!plain) {sky.update(camera,dt); land.update(camera,dt);}
  renderer.render(scene,camera);
  if (!frames++) console.log('Fir',view,sky.time,renderer.info.render.triangles,renderer.info.render.calls);
}
if (query.has('at')) {
  const t = Number(query.get('at'));
  draw(t,t);
}
else renderer.setAnimationLoop(()=>draw(frames/60,1/60));
