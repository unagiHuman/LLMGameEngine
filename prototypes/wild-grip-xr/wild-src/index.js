import {PreparedHip} from './prepared-hip.js';
import {Matrix4,Vector3,Quaternion} from 'three';
import createMeat from './wild-module.js';
import {MeatPage} from './bridge.js';
import {WebGL2Renderer} from './draw.js';
import {host} from './native.js';
import {asyncPage} from './async-page.js';
import {skinPool} from './skin-pool.js';
import {Grip,cameraRig} from './grip.js';
import {JointKnife} from './joint.js';
import {panelHit} from './xr-interaction.js';
const grip=new Grip(), joint=new JointKnife();


const wasmBinary = new Uint8Array(await (await fetch(new URL('./Meat.wasm',import.meta.url))).arrayBuffer());
const light={
  night:await (await fetch(new URL('./night.bin',import.meta.url))).arrayBuffer(),
  room:await (await fetch(new URL('./room.bin',import.meta.url))).arrayBuffer(),
  table:await (await fetch(new URL('./table.bin',import.meta.url))).arrayBuffer()
};
const canvas=document.createElement('canvas');
document.body.appendChild(canvas);
const stats={updates:0,ticks:0,eyes:0,presses:0};
const renderer=new WebGL2Renderer(canvas,light);
let hip;
const hips=new Map();
if(globalThis.EngineXR?.createSimulation){
  for(const file of ['hip.bin','hip-far.bin']){
    const part=new PreparedHip(renderer,await (await fetch(new URL('./'+file,import.meta.url))).arrayBuffer());
    hips.set(part.meta.side,part);
  }
}
if (globalThis.EngineXR) {
  // Warm the fixed help, tools and status glyphs before the first XR frame.
  // Exact dimensions and style are part of the key; generated weights and
  // other dynamic labels continue to use the normal rasterizer.
  const labels=[];
  const add=(size,h,middle,items)=>{
    for(const text of items)labels.push([text,size,1024,h,middle,600]);
  };
  add(32,64,true,[
    '左グリップで後ろ脚をつかむ　右手で包丁',
    '左グリップを離すと調理台に置く',
    '左手で後ろ脚を外へ引く','右手のトリガーを握って関節の線を横切る','関節を切り離しています',
    '皮をなぞって切る　どこを切っても、引けば一気にめくれる',
    '皮をはぐ　線に沿って皮だけを切る',
    '肉を切る　取りたい部位を、ざっとなぞる',
    '切れた　光っている肉を引っぱると、取れる',
    '焚き火か皿の近くで離すと、のせられる','離すと竿で焼ける','肉を押して選ぶ　包丁でも切れる'
  ]);
  add(24,52,false,['のこぎり','包丁']);
  add(28,58,false,['頭側へ','丸焼きにする','お腹側へ','背中側へ','穴を掘る','早送り']);
  add(40,76,false,['皮を切る','切る','描いた線のまま','網で焼く','皿にのせる','切り分ける','竿・裏返す']);
  for (const glyph of '長丸葉　大小石１２つを火へ引く計測中生あと分')
    labels.push([glyph,30,60,61,false,700]);
  renderer.warmLabels(labels);
}
let scene,origin,previous=0;
const port=Object.create(renderer);
port.deferMeshes=true;
port.draw=frame=>{
  scene=frame;
  stats.objects=frame.items.length;
  stats.triangles=frame.items.reduce((sum,item)=>sum+item.count/3,0);
  stats.ui=frame.corners.length/48;
  return true;
};
const textLabels=new Map();
port.text=(id,s,...rest)=>{textLabels.set(id,s);renderer.text(id,s,...rest);};
port.freeTexture=id=>{textLabels.delete(id);renderer.freeTexture(id);};
const kernel=globalThis.EngineXR?await (await fetch(new URL('./skin-contact.wasm',import.meta.url))).arrayBuffer():null;
let page;
if(globalThis.EngineXR?.createSimulation){
  page=await asyncPage(port,stats,wasmBinary,kernel,36);
}else{
  page=host(new MeatPage(canvas,port),stats);
  if(kernel)page.skinPool=skinPool(kernel,stats);
  createMeat({arguments:[],wasmBinary,page});
}
const v=()=>new Vector3(), unit=new Vector3(1,1,1);
const pose=values=>new Matrix4().compose(v().fromArray(values).sub(origin),new Quaternion().fromArray(values,3),unit);
const tanY=Math.tan(.55/2), tanX=tanY*16/9;
const held=[false,false], cursor=[null,null];
function input(hand,index,focused) {
  const id=1+index,down=focused && hand?.trigger>.45;
  if(!hand?.aim || !focused || !scene || !hand.aim.every(Number.isFinite)) {
    if(held[index])page.pointer(id,3,.5,.5);
    held[index]=false;cursor[index]=null;return;
  }
  const handPose=pose(hand.aim);
  const dir=v().set(0,0,-1).transformDirection(handPose);
  const p=v().setFromMatrixPosition(handPose), depth=scene.view[55]||1.9;
  // A close-up may put a controller past the virtual focus plane. Start its ray behind that plane.
  if(p.z<=-depth+.10)p.multiplyScalar((depth*.65)/Math.max(-p.z,.001));
  const hit=panelHit(p.toArray(),dir.toArray(),depth,depth*tanX,depth*tanY);
  const valid=!!hit, [x,y]=hit??[0,0];
  cursor[index]=valid?[x,y]:null;
  if(held[index] && !valid)page.pointer(id,3,.5,.5);
  if(valid && (down||held[index])) {
    page.pointer(id,!down?2:held[index]?0:1,x,y);
    if(!held[index]){
      stats.presses++;
      // Give a light click on panel press. This also initializes native
      // haptic dispatch before the first time-critical grip or knife hit.
      globalThis.EngineXR?.pulse?.(index===0?'right':'left',.12,12);
    }
  }
  held[index]=!!(valid&&down);
}
let lastReset=false,scroll=0;
function update({head,time,left,right,focused}) {
  const start=performance.now();
  page.begin?.(time);
  renderer.blend=stats.blend??1;
  stats.updates++;
  const recenter=!!left?.stickPressed;
  if(!origin || recenter)origin=v().fromArray(head);
  const sample=grip.update([right,left],focused&&!recenter,origin,scene?.view,stats.xrGrip,held.some(Boolean));
  const leg=joint.update(left,right,focused&&!recenter&&!left?.secondary,origin,scene?.view,
    stats.xrGrip,held.some(Boolean)||!!grip.live);
  const target=hips.get(stats.xrGrip?.[47]);
  if(hip!==target){hip?.reset();hip=target;}
  hip?.update(joint,stats.xrGrip,scene,time);
  page.hand?.(leg??sample);
  renderer.grip=joint.correction??grip.correction;
  if(leg||grip.live){
    cursor[0]=cursor[1]=null;
    if(renderer.grip) {
      stats.gripFrames=(stats.gripFrames||0)+1;
      stats.gripMax=Math.max(stats.gripMax||0,Math.hypot(...renderer.grip.delta));
    }
  }else{
    input(grip.blocked[0]||joint.blocked?null:right,0,focused);
    input(grip.blocked[1]?null:left,1,focused);
  }
  const reset=!!(focused&&left?.secondary);
  if(lastReset!==reset)page.key(1,+reset);
  lastReset=reset;
  if(!leg && !grip.live && focused && Math.abs(right?.y)>.4 && time>scroll) { page.wheel(Math.sign(right.y)*90);scroll=time+100; }
  // Use the game's own availability check and action dispatch; unavailable shortcuts are ignored.
  const buttons=focused ? (right?.primary?1:0)|(right?.secondary?2:0)|(left?.primary?4:0) : 0;
  const edge=buttons & ~previous;
  previous=buttons;
  if(edge && !leg && !grip.live && !held.some(Boolean)){
    const action=(edge&1)?2048:(edge&2)?1024:4;
    if(page.command(action))stats.actions=(stats.actions||0)+1;
  }

  page.step();
  stats.stepMs=performance.now()-start;
  stats.depth=scene?.view[55];
}
function ui(frame) {
  const data=frame.corners;
  if(!cursor[0]&&!cursor[1])return {corners:data,runs:frame.runs};
  const runs=frame.runs.slice(), visible=cursor.filter(Boolean);
  const out=new Float32Array(data.length+visible.length*12*8);
  out.set(data);
  let at=data.length;
  for(const [x,y] of visible){
    for(const r of [.012,.007]){
      const c=r>.01?[.05,.025,.01,1]:[1,.9,.54,1];
      for(const [i,j] of [[-1,-1],[1,-1],[1,1],[-1,-1],[1,1],[-1,1]]){
        out.set([2*x-1+i*r,2*y-1+j*r*16/9,0,0,...c],at);at+=8;
      }
    }
  }
  if(at>data.length)runs.push({image:0,first:data.length/8,count:(at-data.length)/8});
  return {corners:out,runs};
}
// Project each world-space marker from the eye onto the existing UI plane.
// This keeps the same binocular disparity as the skin even at close range.
function tools(base,rig,eye,depth,grip){
  const inv=rig.clone().invert(), e=v().setFromMatrixPosition(eye);
  const vertex=[];
  function project(point){
    const q=point.clone().applyMatrix4(inv).sub(e);
    if(q.z>=-.025)return null;
    q.multiplyScalar((-depth-e.z)/q.z).add(e);
    return [q.x/(tanX*depth),-q.y/(tanY*depth)];
  }
  function segment(a,b,width,c){
    if(!a||!b)return;
    const dx=(b[0]-a[0])*16/9,dy=b[1]-a[1],d=Math.hypot(dx,dy);
    const u=d?-dy/d*width*9/16:0,w=d?dx/d*width:width;
    for(const [p,s] of [[a,1],[b,1],[b,-1],[a,1],[b,-1],[a,-1]])
      vertex.push(p[0]+s*u,p[1]+s*w,0,0,...c);
  }
  function cross(p,r,c){
    if(!p)return;
    segment([p[0]-r*9/16,p[1]],[p[0]+r*9/16,p[1]],r*.27,c);
    segment([p[0],p[1]-r],[p[0],p[1]+r],r*.27,c);
  }
  const dark=[.02,.025,.028,1],gold=[1,.71,.17,1],mark=project(grip.mark);
  cross(mark,.018,dark);cross(mark,.012,gold);
  if(grip.guide){
    const {center,axis,taut,crossed}=grip.guide;
    const a=project(center.clone().addScaledVector(axis,-.038));
    const b=project(center.clone().addScaledVector(axis,.038));
    const mid=project(center);
    if(crossed&&mid){
      // Acknowledge the stroke on the same XR frame, before mesh uploads.
      const [x,y]=mid,lo=[x-.010,y],elbow=[x-.003,y+.012],hi=[x+.011,y-.015];
      for(const [width,color] of [[.012,dark],[.006,[.34,1,.64,1]]]){
        segment(lo,elbow,width,color);segment(elbow,hi,width,color);
      }
    }else{
      segment(a,b,.008,dark);
      segment(a,b,.004,taut?[.34,1,.64,1]:[1,.70,.22,1]);
      cross(mid,.011,[1,1,1,1]);
    }
  }
  if(grip.tool?.dir){
    // Project the blade, bevel and handle separately for each eye.
    const {tip,dir,heel,down}=grip.tool;
    const up=new Vector3(0,1,0).applyMatrix4(new Matrix4().extractRotation(rig));
    const side=up.addScaledVector(dir,-up.dot(dir)).normalize();
    const at=(d,w)=>project(tip.clone().addScaledVector(dir,-d).addScaledVector(side,w));
    const tri=(a,b,c,color)=>{
      if(a&&b&&c)for(const p of [a,b,c])vertex.push(...p,0,0,...color);
    };
    const metal=down?[1,.51,.23,1]:[.58,.80,.91,1];
    const a=at(0,0),b=at(.10,.009),c=at(.10,-.014),d=at(.029,-.010);
    tri(a,b,c,metal);tri(a,c,d,metal);
    tri(a,at(.10,-.009),c,[.92,.97,1,1]);
    const end=at(.185,0);
    segment(project(heel),end,.016,dark);
    segment(project(heel),end,.010,[.39,.18,.08,1]);
    for(const k of [.121,.161])cross(at(k,0),.004,gold);
    cross(a,.007,down?[1,.29,.08,1]:[.66,1,1,1]);
  }else if(grip.tool){
    const a=project(grip.tool.heel),b=project(grip.tool.tip);
    const c=grip.tool.down?[1,.28,.12,1]:[.52,.91,1,1];
    segment(a,b,.007,dark);segment(a,b,.0035,c);cross(b,.012,dark);cross(b,.008,c);
  }
  // The multiview panel normally shares one vertex stream. These markers
  // are drawn independently because the two projected positions differ.
  if(renderer.offscreen)return {...base,markers:{corners:new Float32Array(vertex),runs:[{image:0,first:0,count:vertex.length/8}]}};
  const corners=new Float32Array(base.corners.length+vertex.length);
  corners.set(base.corners);corners.set(vertex,base.corners.length);
  return {corners,runs:[...base.runs,{image:0,first:base.corners.length/8,count:vertex.length/8}]};
}
function renderEye(eye) { page.flushMeshes?.(); renderView(eye,ui(scene)); }
function renderView({width,height,pose:eye,projection,eye:index},overlay) {
  if(!scene)throw Error('Wild Cooking produced no scene');
  if(canvas.width!==width||canvas.height!==height){canvas.width=width;canvas.height=height;}
  const view=scene.view.slice(), rig=cameraRig(view);
  const local=pose(eye),world=new Matrix4().multiplyMatrices(rig,local);
  const p=new Matrix4().fromArray(projection);
  // The original scene renders top row first, with clip depth [0,w]. Preserve asymmetric OpenXR frusta.
  const near=.025,far=80;
  p.elements[5]*=-1;p.elements[9]*=-1;
  p.elements[10]=far/(near-far);p.elements[14]=near*p.elements[10];
  view.set(new Matrix4().multiplyMatrices(p,world.clone().invert()).elements);
  v().setFromMatrixPosition(world).toArray(view,32);
  v().set(0,0,1).transformDirection(world).toArray(view,36);
  view[52]=p.elements[10];view[53]=p.elements[14];
  const depth=view[55]||1.9;
  const panel=new Matrix4().makeScale(tanX*depth,-tanY*depth,1).setPosition(0,0,-depth);
  if(grip.mark)overlay=tools(overlay,rig,local,depth,grip);
  else if(joint.mark)overlay=tools(overlay,rig,local,depth,joint);
  renderer.panel=new Float32Array(panel.premultiply(local.invert()).premultiply(p).elements);
  renderer.reuseShadow=index===1;
  renderer.draw({...scene,...hip?.active,view,...overlay});
  stats.blendedDraws=renderer.blendedDraws;
  stats.blendedSkinDraws=renderer.blendedSkinDraws;
  stats.gpuHairDraws=renderer.gpuHairDraws||0;
  stats.gripDraws=renderer.gripDraws||0;
  stats.gripHairDraws=renderer.gripHairDraws||0;
  stats.shadowPasses=renderer.shadowPasses;
  stats.shadowHits=renderer.shadowHits;
  stats.depthPasses=renderer.depthPasses;
  stats.eyes++;
}
function renderStereo(left,right) {
  page.flushMeshes?.();
  if(canvas.width!==left.width||canvas.height!==left.height){canvas.width=left.width;canvas.height=left.height;}
  const overlay=ui(scene);
  renderer.stereo(left.width,left.height,i=>renderView(i?right:left,overlay));
}
if(globalThis.EngineXR)EngineXR.register({stats,update,renderEye,renderStereo,blur(){grip.cancel();joint.reset();hip?.reset();renderer.grip=null;page.hand?.(new Float32Array(21));origin=null;for(let i=0;i<2;i++)input(null,i,false);previous=0;}});
else {
  canvas.width=1280;canvas.height=720;
  renderer.panel=new Float32Array(new Matrix4().elements);
  const tick=()=>{page.step();renderer.draw(scene);requestAnimationFrame(tick);};
  requestAnimationFrame(tick);
}
