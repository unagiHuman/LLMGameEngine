// Run with node test-grip-draw.mjs. Set GLSLC to the NDK glslc executable
// to compile all shader variants in addition to testing the draw stream.
import {readFileSync} from 'node:fs';
import {spawnSync} from 'node:child_process';
import assert from 'node:assert/strict';
const code=readFileSync(new URL('./wild-src/draw.js',import.meta.url),'utf8');
globalThis.EngineXR={};
const {renderer:r,vs,depth,preview,nearGrip}=Function(code.replace('export class','class')+
  ';return {renderer:Object.create(WebGL2Renderer.prototype),vs:VERTEX,depth:DEPTH_VERTEX,preview,nearGrip}')();

let compiled=0;
r.link=(source,fragment,name)=>{
  if(process.env.GLSLC){
    const shader=source.replace('#version 300 es','#version 310 es');
    const result=spawnSync(process.env.GLSLC,['--target-env=opengl','-fshader-stage=vert',
      '-fauto-bind-uniforms','-fauto-map-locations','-o','-','-'],{input:shader});
    assert.equal(result.status,0,name+' '+(result.error??result.stderr));
    compiled++;
  }
  const at={u_world:true,u_blend:true};
  if(source.includes('#define XR_GRIP'))Object.assign(at,{u_grip:true,u_pull:true});
  return {source,from:[source],at,ok:true,weight:0};
};
for(const blend of [false,true]){
  r.canBlend=r.hairBlend=blend;r.gpuHair=true;
  r.dark=r.sceneProgram(depth(true),'');
  r.solid=r.sceneProgram(depth(false),'');
  r.programs=new Map(['meat','skin'].map(name=>[name,r.sceneProgram(vs,'',name)]));
  for(const prog of [r.dark,r.solid,r.programs.get('skin')]){
    assert(prog.hair);
    for(const p of [prog,prog.hair])assert(p.at.u_grip&&p.at.u_pull);
  }
  assert(r.programs.get('meat').at.u_grip && r.programs.get('meat').at.u_pull);
}

const grip={at:[.1,.2,.3],delta:[.3,.4,0]};
const leg={...grip,leg:true,radius:.10};
const g=preview(grip);
assert(Math.abs(g.scale*.5-.035)<1e-7);
assert(!preview(null));assert(!preview({...grip,delta:[NaN,0,0]}));
assert(!preview({...grip,radius:0}));
const id=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1];
const transform=[...id, 0,2,0,0,-1,0,0,0,0,0,1,0,.1,-.2,.3,1];
const local=[.2,0,0,.01,.01,.01], far=[-.2,0,0,.01,.01,.01];
assert(nearGrip(local,transform,16,g));assert(!nearGrip(far,transform,16,g));
const draws=[];
let current,slot,writeDepth;
function capture(){draws.push({slot,writeDepth,weight:current.weight,phase:current.phase,pull:current.pull});}
r.gl=new Proxy({
  depthMask(value){writeDepth=value;},
  useProgram(p){current=p;},
  uniform4f(_,x,y,z,w){if(w)assert.deepEqual([x,y,z],grip.at);current.weight=w;},
  uniform3f(_,x,y,z){current.pull=[x,y,z];},
  bindVertexArray(i){slot=i;},drawArraysInstanced:capture,drawElements:capture
},{get:(target,key)=>target[key]??(()=>{})});
Object.assign(r,{room:{},bind(){},materials:[{name:'skin',images:[]},{name:'meat',images:[]}],
  samples:{epoch:5,phase:0},blend:.5,pulled:new Set(),gripDraws:0,gripHairDraws:0,
  blendedDraws:0,blendedSkinDraws:0,gpuHairDraws:0,meshes:new Map()});
const items=[0,0,1,0,0].map((material,i)=>{
  const box=i>=3?far:local;
  r.meshes.set(i,{list:i,box,sweep:box,density:i===1||i===4?5:0,seen:5,animate:true});
  return {slot:i,material,worldOffset:16,shadow:true,count:3};
});
const frame={items,transforms:transform,view:[...id,...id]};
for(const [input,right] of [[grip,false],[grip,true],[leg,false],[leg,true],[null,false],[grip,false],[null,true]]){
  r.grip=input;r.reuseShadow=right;draws.length=0;
  r.drawScene(frame,1440,1584);
  assert.equal(draws.length,items.length*(right?2:3));
  for (const d of draws) {
    const active=input&&(input.leg ? d.slot===2 : d.slot<2);
    assert.equal(d.phase,.5);
    assert.equal(d.weight,active?1/preview(input).radius:0);
    if(active)assert.deepEqual(d.pull,grip.delta.map(x=>x*preview(input).scale));
  }
}
assert.equal(r.gripDraws,21);
assert.equal(r.gripHairDraws,8);
assert.deepEqual(grip.delta,[.3,.4,0]);
// Use recycled buffers, as in the worker. An eye-only change may reuse
// shadow depth, but a deformation or a slot replacement must refresh it.
Object.assign(r,{xrOpaque:true,grip:null,shadowPasses:0,shadowHits:0,depthPasses:0});
frame.transforms=new Float32Array(frame.transforms);
frame.view=new Float32Array(frame.view);
function eye(shadow,right=false){
  r.reuseShadow=right;
  draws.length=0;
  const passes=r.shadowPasses,hits=r.shadowHits;
  r.drawScene(frame,1440,1584);
  assert.equal(r.depthPasses,0);
  assert.equal(r.shadowPasses-passes,Number(shadow));
  assert.equal(r.shadowHits-hits,Number(!right&&!shadow));
  assert.equal(draws.length,items.length*(shadow?2:1));
  assert.equal(writeDepth,false);
  for(const d of draws.slice(-items.length))
    assert.equal(d.writeDepth,!r.materials[items[d.slot].material].clear);
}
eye(true);
eye(false,true);
frame.view[12]=.002;
eye(false);
frame.view[28]=.002;
eye(true);
frame.transforms[28]+=.001;
eye(true);
r.meshes.get(1).geometry=1;
eye(true);
r.meshes.set(1,{...r.meshes.get(1)});
eye(true);
r.blend=.75;
eye(true);
eye(false);
r.grip=leg;
eye(true);
eye(false,true);
eye(true);
r.grip=null;
eye(true);
r.materials[1].clear=true;
eye(false);
console.log('Grip draw tests passed', {compiled,draws:r.gripDraws,hair:r.gripHairDraws});
