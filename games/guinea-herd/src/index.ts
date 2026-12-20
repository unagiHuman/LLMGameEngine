import {run} from './run.ts';
import * as THREE from 'three';
import {EcsBridge} from '../js/engine/ecs.js';
import {makeHerd} from './herd.ts';
import {ground} from './ground.ts';
import {follow} from './camera.ts';
import {hud} from './hud.ts';
import {bind} from './input.ts';
import {valley} from './valley.ts';
import {portrait} from './portrait.ts';

const renderer = new THREE.WebGLRenderer({antialias:true});
renderer.setPixelRatio(devicePixelRatio);
renderer.setSize(innerWidth,innerHeight);
document.body.appendChild(renderer.domElement);
const scene=new THREE.Scene();

function game() {
  const ecs=new EcsBridge(), demo=globalThis.demoMode==='1';
  const rig=follow(Number(globalThis.herdSize),demo,globalThis.groundView==='1');
  const herd=makeHerd(scene,ecs);
  ground(scene,Number(globalThis.mapSize));
  const panel=hud(demo);
  bind(ecs,rig,panel,demo);
  return {
    camera:rig.camera,
    resize(){
      rig.camera.aspect=innerWidth/innerHeight;
      rig.camera.updateProjectionMatrix();
    },
    update(now: number){
      ecs.update();
      const mode=herd.lead[2];
      rig.update(now,herd.matrix,mode,herd.pigs.count,herd.lead);
      herd.update(now,rig.camera);
      panel.update(herd.pigs.count,mode);
    }
  };
}
const page=globalThis.runMode==='1'?run(scene,new EcsBridge()):globalThis.valleyMode==='1' ? valley(scene,new EcsBridge()) : globalThis.portraitView ? portrait(scene,globalThis.portraitView) : game();
window.addEventListener('resize',()=>{
  page.resize();
  renderer.setSize(innerWidth,innerHeight);
});
renderer.setAnimationLoop(now=>{
  page.update(now);
  renderer.render(scene,page.camera);
});
