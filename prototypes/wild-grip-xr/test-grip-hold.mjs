import fs from 'node:fs';
import assert from 'node:assert/strict';
import createMeat from './wild-src/wild-module.js';
import {MeatPage} from './wild-src/bridge.js';
import {host} from './wild-src/native.js';
let scene,stamp=100000,labels=new Map();
const stats={ticks:0};
const page=host(new MeatPage(null,{gpuHair:true,program(){},material(){},texture(){},mesh(){},freeTexture(){},freeMesh(){},
  text(i,t){labels.set(i,t)},draw(s){scene=s;return true}
}),stats);
const hand=page.xrHand=new Float32Array(21);
const real=performance.now.bind(performance);
page.solverClock=real;
Object.defineProperty(performance,'now',{value:()=>stamp,configurable:true});
Date.now=()=>1800000000000+Math.floor(stamp);
createMeat({arguments:[],wasmBinary:fs.readFileSync(new URL('./wild-src/Meat.wasm',import.meta.url)),page});
let pressed=false;
const aim=(x,y,on)=>{if(on||pressed)page.pointer(1,on?pressed?0:1:2,x,y);pressed=on};
const text=()=>scene.runs.map(r=>labels.get(r.image)).filter(Boolean).join(' ');
for(let n=1;n<=159;n++){
  if(n>=5&&n<=9)aim(656/1920,89/1080,n<=8);
  if(n>=50&&n<=85)aim(.48,.34+Math.min(34,n-50)*.009,n<=84);
  if(n>=99&&n<=102)aim(.595,.496,n<=101);
  stamp+=1000/72;page.step();
}
function step(id,d=0){
  if(id!==hand[0]&&id){
    const a=page.xrGrip.slice(27,30);
    hand.set(a,1);hand.set(a,4);hand[9]=-1;
  }
  hand[0]=id;
  hand.set(scene.view.slice(36,39).map(x=>x*d),10);
  stamp+=1000/36;page.step();
  const g=page.xrGrip;
  assert(g.every(Number.isFinite));
  assert.equal(g[31],page.solverStats.steps);
  return g;
}
console.log('start',text(),page.xrGrip,scene.view.slice(36,39));
assert(page.xrGrip?.[26]);
let g=step(1);assert.equal(g[0],1);
for(let k=1;k<=10;k++)g=step(1,.008*k);
console.log('hold',g);
const fraction=g[15],free=g[5];
assert(fraction>0&&fraction<1);
for(let i=0;i<18;i++){
  g=step(1,.08);
  assert.equal(g[15],fraction);assert.equal(g[5],free);
}
const at=g.slice(17,20),way=g.slice(20,23),axis=g.slice(23,26);
assert(g[16]);
function knife(d){hand[13]=1;hand.set(at.map((x,i)=>x+way[i]*d),14);hand.set(axis,17);g=step(1,.08)}
knife(1);knife(.987);knife(-.009);assert.equal(g[2],0);
hand[20]=2;knife(.009);assert.equal(g[2],0);
knife(-.009);console.log('knife',g[2]);assert(g[2]>0);
hand[13]=0;
for(let k=9;k>=0;k--){g=step(1,.008*k);assert.equal(g[15],fraction);assert.equal(g[3],0)}
let partial=step(0);
assert(!partial[0]&&!partial[3]&&partial[26]);
for(let i=0;i<12;i++)assert.equal(step(0)[5],partial[5]);
console.log('partial',partial);
g=step(2);assert.equal(g[0],2);
for(let k=1;k<=36;k++)g=step(2,.008*k);
g=step(0);console.log('end',g,text());assert.equal(g[3],1);assert.equal(g[0],0);assert.equal(g[32],1);assert(text().includes('左グリップで後ろ脚をつかむ'));
assert(g[48]>0&&g[53]>0,'missing split or shank on XR hide release');
// Direct left-hand grip on the next display update, with no idle step.
hand.fill(0);hand[0]=-3;hand.set(g.slice(33,36),1);
stamp+=1000/72;page.step();
assert.equal(page.xrGrip[32],2);
assert.equal(page.xrGrip[42],3);
assert.equal(page.xrGrip[48],g[48]);
