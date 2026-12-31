// node test-heat-worker.mjs — use the published Engine.Js worker and the
// actual client protocol, with a small stand-in for the managed wasm heap.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {homedir} from 'node:os';
import {join} from 'node:path';
import {pathToFileURL} from 'node:url';
import {setTimeout as sleep} from 'node:timers/promises';
import {thermalClient,thermalPeer} from './wild-src/thermal.js';

const pointer=join(homedir(),'UnityProj/LLMGameEngine/artifacts/engine-sdk/current.json');
const {sdk}=JSON.parse(readFileSync(pointer,'utf8').replace(/^\uFEFF/,''));
const engine=await import(pathToFileURL(join(sdk,'js/engine/worker.js')));
engine.installWorkers();

const f=Math.fround;
function grid({x,y,z,bones,cut,gaps}) {
  // Leave a border of empty grains so even a full slab has non-contiguous ids.
  const sy=x+2, sz=sy*(y+2), volume=sz*(z+2);
  const active=[], inside=new Uint8Array(volume), bone=new Uint8Array(volume);
  for(let k=1;k<=z;k++)for(let j=1;j<=y;j++)for(let i=1;i<=x;i++){
    const id=i+j*sy+k*sz;
    if(gaps && (id%7===0 || (k===3 && j>4 && i<8)))continue;
    active.push(id);
    inside[id]=1;
    bone[id]=+(bones && (i===3 || (k===2 && j%4===0)));
  }
  const dirs=[-1,1,-sy,sy,-sz,sz];
  const held=new Uint8Array(volume);
  for(const i of active){
    for(const [d,step] of dirs.entries()){
      const other=i+step;
      if(!inside[other])continue;
      const low=Math.min(i,other);
      if(cut && ((d<2 && low%sy===Math.floor(x/2)) || low%17===2))continue;
      held[i]|=1<<d;
      if(bone[other])held[i]|=64;
    }
    if(bone[i])held[i]|=64;
  }
  return {active,volume,sy,sz,dirs,held,bone};
}

// Reference for MeatHeat.Inside and Keep. Use global grain ids and the
// original six direction mask, independently of the worker's packed graph.
function reference(g,whole,fine,temperature,slow,spread,eased,filled) {
  const {volume,active,dirs,held,bone}=g;
  const now=temperature.slice(), next=new Float32Array(volume);
  for(let pass=0;pass<fine;pass++){
    if(pass)now.set(next);
    for(const i of active){
      const t=now[i], dt=f(f(whole/fine)*slow[i]);
      let sum=0;
      for(let d=0;d<6;d++){
        if(!(held[i]&(1<<d)))continue;
        const j=i+dirs[d];
        let delta=f(now[j]-t);
        if(held[i]&64)delta=f(delta*(bone[j] ? .5 : bone[i] ? .5 : 1));
        sum=f(sum+delta);
      }
      next[i]=f(t+f(f(f(f(spread*eased[i])*dt)*sum)/filled[i]));
    }
  }
  return {now,next};
}

const cases=[
  {x:12,y:9,z:5},
  {x:12,y:9,z:5,bones:true},
  {x:12,y:9,z:5,bones:true,cut:true}, // same count, different links
  {x:23,y:18,z:12,bones:true,cut:true,gaps:true},
  {x:11,y:7,z:4,cut:true,gaps:true} // reuse a larger shared arena
];
const subdivisions=[1,2,3,4,7,10];
const group=thermalPeer(), stats={};
assert(group.peer,'Heat worker unavailable');
let delayed, block=false, sentGraphs=0;
const channel={
  postMessage(message){
    if(message.ids)sentGraphs++;
    if(block)delayed=message;
    else group.peer.postMessage(message);
  }
};
const solver=thermalClient(channel,stats);
async function waitForResult(){
  const deadline=performance.now()+5000;
  while(!solver.ready()){
    if(performance.now()>deadline)throw Error('Heat worker did not publish');
    await sleep(1);
  }
}

let compared=0, mismatches=0, rejected=0, lateId=0;
try {
  for(const [index,config] of cases.entries()){
    const g=grid(config), {active,volume,sy,sz,held,bone}=g, n=active.length;
    assert(n>=128);
    const ids=16, mask=ids+n*4, props=(mask+n+3)&~3, input=props+8*n;
    const heap=new Uint8Array(input+8*n+16);
    const ints=new Int32Array(heap.buffer), floats=new Float32Array(heap.buffer);
    ints.set(active,ids/4);
    const eased=new Float32Array(volume), filled=new Float32Array(volume);
    const h=f(index%2 ? .003 : .002);
    const spread=f(f(f(.48)/f(3.7e6))/f(h*h));
    active.forEach((i,k)=>{
      heap[mask+k]=held[i] | (bone[i]?128:0);
      eased[i]=1+(i%14)*.61;
      filled[i]=.5+(i%27)*.05;
      floats[props/4+k]=f(spread*eased[i]);
      floats[props/4+n+k]=filled[i];
    });
    for(const fine of subdivisions){
      const t=new Float32Array(volume), slow=new Float32Array(volume);
      const whole=f(.0381*fine);
      active.forEach((i,k)=>{
        t[i]=15+((59*i+fine*71)%1009)*.12;
        slow[i]=[.15,.7,1,1.25][(i+fine)%4];
        floats[input/4+k]=t[i];
        floats[input/4+n+k]=f(f(whole/fine)*slow[i]);
      });
      const start=()=>solver.begin(heap,index+1,n,sy,sz,fine,ids,mask,props,input);
      block=index===0 && fine===1;
      const id=start();
      assert(id>0);
      // Submit must have copied the inputs. Use the same memory for the two
      // outputs as Thermal.cs, and detect any writes before publication.
      heap.fill(0xa5,input);
      if(block){
        assert.equal(solver.ready(),false);
        assert.equal(solver.finish(heap,id,n,input),0);
        assert.equal(start(),0);
        assert(heap.subarray(input).every(v=>v===0xa5));
        rejected++;
        block=false;
        group.peer.postMessage(delayed);
        await waitForResult();
        lateId=id;
        continue; // CPU fallback already took ownership of this step
      }
      const {now,next}=reference(g,whole,fine,t,slow,spread,eased,filled);
      await waitForResult();
      if(lateId){
        assert.equal(solver.finish(heap,lateId,n,input),0);
        assert(heap.subarray(input).every(v=>v===0xa5));
        lateId=0;
      }
      assert.equal(solver.finish(heap,id,n,input),1);
      assert(heap.subarray(input+8*n).every(v=>v===0xa5));
      // FinishDiffusion ignores the penultimate field for a single pass.
      const fields=fine===1 ? [[next,1]] : [[now,0],[next,1]];
      for(const [field,offset] of fields){
        const bits=new Int32Array(field.buffer);
        active.forEach((i,k)=>{
          if(ints[input/4+n*offset+k]!==bits[i])mismatches++;
          compared++;
        });
      }
    }
  }
  assert.equal(mismatches,0);
  assert.equal(sentGraphs,cases.length);
  assert.equal(stats.heatGraphs,sentGraphs);
  assert.equal(stats.heatSubmits,cases.length*subdivisions.length);
  assert(!stats.heatWorkerError);
  console.log(JSON.stringify({fine:subdivisions,graphs:sentGraphs,reused:stats.heatSubmits-sentGraphs,
    delayedFallbacks:rejected,compared,bitMismatches:mismatches}));
} finally {
  group.stop();
  assert.equal(engine.workerStats().live,0);
}
