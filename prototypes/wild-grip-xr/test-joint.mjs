// Usage: node test-joint.mjs <SDK-built game product> [--quick] [--immediate] [--far] [--grill] [--sleeve]
import fs from 'node:fs';
import {createHash} from 'node:crypto';
import assert from 'node:assert/strict';
import {resolve} from 'node:path';
import {pathToFileURL} from 'node:url';
import {replayHands,carryHands} from './joint-replay.mjs';
const root=pathToFileURL(resolve(process.argv[2])+'/');
const load=p=>import(new URL(p,root));
const {Vector3}=await load('node_modules/three/build/three.module.js');
const {JointKnife}=await load('src/joint.js');
const {cameraRig}=await load('src/grip.js');
const {MeatPage}=await load('src/bridge.js');
const {host}=await load('src/native.js');
const {default:createMeat}=await load('src/wild-module.js');
const bake=process.argv[3]==='--bake'?(await import('./bake-joint.mjs')).recorder(process.argv[4]):null;
const stats={ticks:0},labels=new Map();
const sleeve=process.argv.includes('--sleeve');
const tracked=new Map();
function capture(slot,upload){
  if(!sleeve||upload.density)return;
  const mesh=tracked.get(slot)??{};
  for(const key of ['vertices','indices','colors']){
    if(upload[key])mesh[key]=createHash('sha256').update(upload[key]).digest('hex');
  }
  tracked.set(slot,mesh);
}
let scene,stamp=123456,pressed=false;
const page=host(new MeatPage(null,{gpuHair:true,colorOnly:true,program(){},material(){},texture(){},
  mesh:capture,freeTexture(){},freeMesh(slot){tracked.delete(slot)},...bake,text(i,t){labels.set(i,t)},draw(s){scene=s;return true}
}),stats);
const real=performance.now.bind(performance);
page.solverClock=real;
// The asset baker needs a fully rendered split frame. Exercise the compact
// authoritative reply used by the XR simulation in all other tests.
page.xrPreparedDraw=!bake;
const grill=process.argv.includes('--grill');
let graphs=0,initialHeat,latestHeat,expectedGrains,expectedFaces;
if(grill)page.thermal={
  ready(){return 1},
  begin(heap,graph,n,sy,sz,fine,ids,mask,props,input){
    assert.equal(n,expectedGrains,'only the selected leg should heat');
    if(graphs++===0){
      const indices=new Int32Array(heap.buffer,ids,n);
      const neighbors=new Uint8Array(heap.buffer,mask,n);
      const lookup=new Map();
      for(let k=0;k<n;k++)lookup.set(indices[k],k);
      assert.equal(lookup.size,n);
      let faces=0;
      const offsets=[-1,1,-sy,sy,-sz,sz];
      for(let k=0;k<n;k++)for(let d=0;d<6;d++){
        if(!(neighbors[k]&(1<<d))){faces++;continue}
        const other=lookup.get(indices[k]+offsets[d]);
        assert(other!=null && (neighbors[other]&(1<<(d^1))),'heat link leaves the piece');
      }
      assert.equal(faces,expectedFaces);
    }
    let high=-Infinity;
    for(const t of new Float32Array(heap.buffer,input,n))high=Math.max(high,t);
    initialHeat??=high;latestHeat=high;
    return 0; // observe the transfer, let the actual Wasm solver do this pass
  }
};
Object.defineProperty(performance,'now',{value:()=>stamp,configurable:true});
Date.now=()=>1800000000000+Math.floor(stamp);
createMeat({arguments:[],wasmBinary:fs.readFileSync(new URL('src/Meat.wasm',root)),page});
function step(packet){page.xrHand=packet??new Float32Array(21);stamp+=1000/72;page.step();return page.xrGrip}
function point(x,y,on){if(on||pressed)page.pointer(1,on?pressed?0:1:2,x,y);pressed=on}
const far=process.argv.includes('--far'),immediate=process.argv.includes('--immediate');
const text=()=>scene.runs.map(r=>labels.get(r.image)).filter(Boolean).join(' ');
for(let n=1;n<=235;n++){
  if(n>=5&&n<=9)point(656/1920,89/1080,n<=8);
  if(n===49&&far){
    for(let j=0;j<2;j++){
      point(.13,.505,true);step();point(.13,.505,false);step();
      for(let k=0;k<85;k++)step();
    }
  }
  if(n>=50&&n<=85)point(far ? .52 : .48,.34+Math.min(34,n-50)*.009,n<=84);
  if(n>=99&&n<=102)point(far ? .405 : .595,.496,n<=101);
  if(n>=160&&n<=198)point(far ? .52-.22*(n-160)/38 : .48+.22*(n-160)/38,.50-.11*(n-160)/38,n<=197);
  step();
  if((immediate||sleeve)&&page.xrGrip[32]===1){
    if(pressed)point(.5,.5,false);
    assert(page.xrGrip[48]>0,'missing split on first peeled frame');
    assert(page.xrGrip[53]>0&&scene.items.some(one=>one.slot===page.xrGrip[53]),'missing live shank');
    console.log('First peeled tick',n,'Wasm MiB',page.memory()/1048576);
    break;
  }
}
console.log('ready',page.xrGrip.slice(32),text());
assert.equal(page.xrGrip[32],1);
assert.equal(page.xrGrip[47],far?-1:1);
if(sleeve){
  const digest=createHash('sha256'),counts=new Set(),times=[];
  const start=page.xrGrip[54],allocated=page.xrGrip[55],full=page.xrGrip[56];
  for(let frame=0;frame<110;frame++){
    const slot=page.xrGrip[53],mesh=tracked.get(slot);
    const part=scene.items.find(m=>m.slot===slot);
    assert(part&&mesh?.vertices&&mesh.indices&&mesh.colors);
    counts.add(part.count);
    digest.update(JSON.stringify([frame,part.count,mesh.vertices,mesh.indices,mesh.colors]));
    const t=real();
    step();
    times.push(real()-t);
    assert.equal(page.xrGrip[32],1);
  }
  assert(counts.size>8,'sleeve did not roll off');
  times.sort((a,b)=>a-b);
  console.log('Sleeve frames',counts.size,digest.digest('hex'));
  console.log('Worker including hashing',times[54],times.at(-1),'ms');
  if(start!=null)console.log('Collections',page.xrGrip[54]-start,'allocated KiB',page.xrGrip[55]-allocated);
  if(full!=null)console.log('Gen 2 collections',page.xrGrip[56]-full);
  process.exit(0);
}
const knife=new JointKnife(),origin=new Vector3();
const pulses=[];
globalThis.EngineXR={pulse:(...p)=>pulses.push(p)};
let lastGrip;
function pose(n,mode){
  const reply=page.xrGrip;
  const [l,r]=replayHands(n,reply,scene.view,origin,cameraRig,Vector3);
  if(mode==='miss')r.aim[1]+=.15;
  if(mode==='slack')l.aim=l.grip=replayHands(2,reply,scene.view,origin,cameraRig,Vector3)[0].grip;
  if(mode==='no-grip')l.squeeze=0;
  lastGrip=l;
  const packet=knife.update(l,r,mode!=='blur',origin,scene.view,reply,false);
  if(packet?.[13]===1 && reply[32]===2){
    assert.equal(knife.guide.crossed,true);
    assert(reply[48]>0,'missing volume preview');
    expectedGrains=reply[48];
    // One display update without a worker submission. Let the wrist relax
    // while keeping the grip closed and check the original packet survives.
    const relaxed=replayHands(2,reply,scene.view,origin,cameraRig,Vector3)[0];
    const retry=knife.update(relaxed,null,true,origin,scene.view,reply,false);
    assert.deepEqual(retry,packet);
    return step(retry);
  }
  return step(packet);
}
if(!immediate){
  for(const test of ['miss','slack','no-grip']){
    for(let n=0;n<42;n++){
      const r=pose(n,test);
      assert.ok(r[32]<=2 && r[43]===0 && r[49]===0,test);
    }
  }
  assert.equal(pose(2)[32],2);
  assert.equal(pose(3,'blur')[32],1);
  assert.equal(pose(4)[32],1);
}
const stages=[],quick=immediate||process.argv.includes('--quick');
let contact,detached;
for(let n=0;n<240;n++){
  // Release, squeeze, tension and cross, with no idle ticks for preparation.
  const r=pose(quick?([0,2,16][n]??36):n),stage=r[32];
  bake?.capture(scene,r);
  if(knife.cut)contact??=n;
  if(stages.at(-1)!==stage){stages.push(stage);console.log(n,stage,r.slice(42),text())}
  assert.notEqual(stage,7);
  if(stage===6){detached=n;break}
}
// A fully warmed cut finishes in the same simulation update.
assert.match(stages.join(','),/^1,2(,3)?,6$/);
assert.ok(contact!=null && detached>=contact);
if(immediate)assert.equal(detached,contact,'delayed split');
console.log('Simulation updates after crossing',detached-contact);
assert.equal(page.xrGrip[43],1);
assert.equal(page.xrGrip[49],expectedGrains);
expectedFaces=page.xrGrip[50];
assert(expectedFaces>0);
console.log('Committed cooking graph',expectedGrains,expectedFaces);
assert.ok(page.xrGrip[45]>=0 && page.xrGrip[46]>=0);
assert.notEqual(page.xrGrip[45],page.xrGrip[46]);
assert.ok(pulses.some(([side])=>side==='left')&&pulses.some(([side])=>side==='right'));
console.log('Joint separated',page.xrGrip.slice(43,47));
const start=new Vector3().fromArray(page.xrGrip,33);
for(let t=0;t<=44;t++){
  const [l,r]=carryHands(lastGrip,t,true);
  assert.equal(page.xrGrip[44],1);
  if(t===43){
    bake?.save(scene,page.xrGrip);
    const movement=new Vector3().fromArray(page.xrGrip,33).sub(start);
    console.log('Carried leg',movement.toArray(),text());
    assert.ok(movement.length()>.15);
    assert.ok(text().includes('左グリップを離す'));
  }
  step(knife.update(l,r,true,origin,scene.view,page.xrGrip,false));
}
assert.equal(page.xrGrip[44],0);
for(let i=0;i<160;i++)step();
console.log('Released',text());
if(grill){
  function click(x,y){
    point(x,y,true);step();step();point(x,y,false);step();
    for(let i=0;i<7;i++)step();
  }
  click(.35,.68);
  assert(text().includes('網で焼く'),'missing grill action');
  click(.918,.32);
  for(let i=0;i<520&&(!graphs||graphs<3||latestHeat<=initialHeat);i++)step();
  console.log('Grill',graphs,'passes, peak temperature',initialHeat,latestHeat);
  assert(graphs>=3 && latestHeat>initialHeat && page.xrMetrics.heatBatches>0);
}
