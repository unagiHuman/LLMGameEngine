// Simulate a fixed 36 Hz grip stream. The controller coordinates and
// the wall clock visible to the game are fixed, but solver timing is real.
import {readFileSync,writeFileSync} from 'node:fs';
import {join} from 'node:path';
import {homedir} from 'node:os';
import {pathToFileURL} from 'node:url';
import {createHash} from 'node:crypto';
import assert from 'node:assert/strict';
const base=process.argv[2]||'.', out=process.argv[3], audit=process.argv.includes('--audit');
const root=pathToFileURL(join(base,'wild-src')+'/');
const {default:createMeat}=await import(new URL('wild-module.js',root));
const {MeatPage}=await import(new URL('bridge.js',root));
const {host}=await import(new URL('native.js',root));
const {skinPool,skinPeers}=await import(new URL('skin-pool.js',root));
const {sdk}=JSON.parse(readFileSync(join(homedir(),'UnityProj/LLMGameEngine/artifacts/engine-sdk/current.json'),'utf8'));
const engine=await import(pathToFileURL(join(sdk,'js/engine/worker.js')));
engine.installWorkers();
const real=performance.now.bind(performance), group=skinPeers(), stats={ticks:0}, rows=[];
// The scene also has randomized fire and scenery. Compare the ordered
// skin and hair stream, including colors, indices and control points.
const digest=createHash('sha256'),material=[],pending=new Map(),byName=new Map();
let audited=0, recolors=0, saved=0;
const currentVertices=new Map();
let scene,held=false,stamp=123456, sent=0;
const labels=new Map();
const page=host(new MeatPage(null,{
  colorOnly:true,gpuHair:true,program(){},material(i,m){material[i]=m.name},texture(){},freeTexture(i){labels.delete(i)},freeMesh(i){pending.delete(i);currentVertices.delete(i)},
  text(i,s){labels.set(i,s)},draw(s){
    scene=s;
    if(audit)for(const {slot,material:i} of s.items){
      const m=pending.get(slot);
      if(!m)continue;
      const name=material[i];
      if(!byName.has(name))byName.set(name,createHash('sha256'));
      byName.get(name).update(m.hash);
      if(name==='skin'||m.hair){digest.update(m.hash);audited++}
      pending.delete(slot);
    }
    return true;
  },
  mesh(id,upload){
    const hash=audit?createHash('sha256'):null;
    for(const a of [upload.vertices,upload.indices,upload.colors])if(a){
      sent+=a.byteLength;
    }
    if(!upload.vertices){
      assert(upload.colors&&!upload.indices&&!upload.density);
      recolors++;
      saved+=2*upload.colors.byteLength;
    }
    if(audit){
      if(upload.vertices&&!upload.density)currentVertices.set(id,upload.vertices.slice());
      const v=upload.vertices??currentVertices.get(id);
      assert(v);
      hash.update(v);
      if(upload.indices)hash.update(upload.indices);
      if(upload.colors)hash.update(upload.colors);
    }
    if(audit)pending.set(id,{hash:hash.digest(),hair:!!upload.density});
  }
}),stats);
const data=name=>new Uint8Array(readFileSync(new URL(name,root)));
page.solverClock=real;
page.skinPool=skinPool(data('skin-contact.wasm'),stats,group.peers);
for(let i=0;!page.skinPool.ready()&&i<250;i++)await new Promise(done=>setTimeout(done,10));
assert(page.skinPool.ready());
Object.defineProperty(performance,'now',{value:()=>stamp,configurable:true});
Date.now=()=>1800000000000+Math.floor(stamp);
const hand=page.xrHand=new Float32Array(21);try{ createMeat({arguments:[],wasmBinary:data('Meat.wasm'),page});let pressed=false;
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
  const last=page.solverStats,prior=sent;
  stamp+=1000/36;
  const t=real();page.step();
  const row={ms:real()-t,id,d,bytes:sent-prior,free:page.xrGrip[5],progress:page.xrGrip[15],pose:page.xrGrip.slice(6,15)};
  for(const [k,v] of Object.entries(page.solverStats))row[k]=v-(last[k]||0);
  if(audit)row.hash=digest.copy().digest('hex');
  rows.push(row);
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
for(let k=1;k<=36;k++){g=step(2,.008*k);if(k===23)for(let j=0;j<12;j++)g=step(2,.008*k)}
g=step(0);console.log('end',g,text());assert.equal(g[3],1);assert.equal(g[0],0);if(g.length===32)assert(text().includes('肉を切る'));
else {assert.equal(g[32],1);assert(text().includes('左グリップで後ろ脚をつかむ'))}

writeFileSync(out,JSON.stringify({rows,stats,audited,recolors,saved,hash:digest.digest("hex"),byName:Object.fromEntries([...byName].map(([k,v])=>[k,v.digest("hex")]))}));}finally{group.stop()}
