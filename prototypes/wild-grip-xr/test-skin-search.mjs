import assert from 'node:assert/strict';
import {Worker as Thread} from 'node:worker_threads';
import {skinPool} from './wild-src/skin-pool.js';

// Run capture-skin-search.mjs to collect the ordered broad phase inputs.
// node test-skin-search.mjs input.bin <previous.wasm> <candidate.wasm> [rounds]
import {readFileSync} from 'node:fs';
import {deserialize} from 'node:v8';
const [fixture,prevPath,nextPath,steps='5']=process.argv.slice(2);
const tasks=deserialize(readFileSync(fixture));
function load(path) {
  const module=new WebAssembly.Module(readFileSync(path));
  const memory=new WebAssembly.Memory({initial:128,maximum:128,shared:true});
  const heap=new Uint8Array(memory.buffer);
  const {exports}=new WebAssembly.Instance(module,{env:{memory}});
  exports.__stack_pointer.value=3*65536;
  const kernel=exports.skin_contacts;
  return function(task,checks){
    let {q,n,f,m,cap,inputs}=task;
    let at=4*65536;
    const ptr=inputs.map(v=>{const p=at;heap.set(v,p);at+=v.length;return p});
    const grid=exports.skin_prepare? at : 0;
    const stamp=grid ? at+exports.skin_grid_bytes(f,m):at, out=stamp+4*f+(grid ? 65536*4:0);
    heap.fill(0,stamp,out);
    const start=performance.now();
    if(grid)exports.skin_prepare(grid,ptr[4],ptr[5],ptr[6],f);
    const count=kernel(...ptr,0,q,stamp,out,cap,grid);
    const elapsed=performance.now()-start;
    assert(count>=0);
    if(checks){
      const got=heap.slice(out,out+20*count);
      if(!task.expected)task.expected=got;
      else assert(Buffer.from(task.expected).equals(got),'ordered contact mismatch');
    }
    return [elapsed,count];
  };
}
const old=load(prevPath),nu=load(nextPath);
// Force duplicates, a non-monotone hash order, an unoccupied slot, a
// degenerate face, an overflow face and a face outside every old query cell.
function checkOrder(){
  const q=1536,n=q+3,f=9;
  const x=new Float32Array(n*3),home=new Float32Array(n*3),sheet=new Int32Array(n);
  x.set([0,0,0,.004,0,0,0,.004,0]);
  x.fill(.001,9);sheet[0]=1;
  const ids=Int32Array.from({length:q},(_,i)=>i+3);
  const planes=new Float32Array(18*f),ints=new Int32Array(planes.buffer);
  for(let t=0;t<f;++t){
    planes.set([.00133,.00133,0,t===4?Infinity:.0001],t*18);
    ints.set([0,1,2],t*18+4);
    planes.set([.004,0,0,0,.004,0,0,0,.000016,t===2?0:2.56e-10,.000016],t*18+7);
  }
  const hash=(i,j,k)=>(i*73856093^j*19349663^k*83492791)&65535;
  const cells=new Map([[hash(-1,-1,-1),[3,1,2,1]],[hash(-1,0,0),[0,3,4]],[0,[0,5,1,6]],[hash(6,7,8),[7]]]);
  const start=new Int32Array(65537),lst=[];
  for(let i=0;i<65536;++i){
    if(cells.has(i))lst.push(...cells.get(i));
    start[i+1]=lst.length;
  }
  const inputs=[x,x,home,sheet,planes,start,Int32Array.from(lst),ids].map(a=>new Uint8Array(a.buffer));
  const task={q,n,f,m:lst.length,cap:q*6,inputs};
  assert.equal(old(task,true)[1],q*6);
  assert.equal(nu(task,true)[1],q*6);
  const output=new Int32Array(task.expected.buffer);
  assert.deepEqual([1,6,11,16,21,26].map(i=>output[i]),[3,1,0,4,5,6]);
  console.log('ordered boundary hits',q*6);
}
checkOrder();
function report(fn,checks=false){
  const all=tasks.map(t=>fn(t,checks)),elapsed=all.map(a=>a[0]),hits=all.map(a=>a[1]);
  if(checks)console.log({elapsed:elapsed.map(a=>+a.toFixed(2)),hits});
  return elapsed;
}
report(old,true); report(nu,true);
const logs=[[],[]];
for(let k=0;k<+steps;k++)for(const j of [k%2,1-k%2])logs[j].push(report(j?nu:old));
function mid(v){v.sort((a,b)=>a-b);return v[v.length>>1]}
for(const log of logs){
  const times=tasks.map((_,i)=>mid(log.map(v=>v[i])));
  console.log('median',times.map(t=>+t.toFixed(2)),'sum',times.reduce((a,b)=>a+b,0).toFixed(2));
}
console.log('ordered',tasks.reduce((s,t)=>s+t.expected.length/20,0),'points',tasks.reduce((s,t)=>s+t.q,0))



globalThis.Worker=class extends Thread {
  constructor(){ super(new URL('./skin-worker-node.mjs',import.meta.url));this.unref(); }
};
const pools=[{},{}];
const now=()=>performance.now();
for (const [i,path] of [prevPath,nextPath].entries()){
  const stats={},pool=skinPool(readFileSync(path),stats);
  assert(pool);
  const heap=new Uint8Array(8*1024*1024);
  async function ready(){
    const deadline=now()+3000;
    while(!pool.ready()){
      if(now()>deadline)throw Error('worker unavailable');
      await new Promise(r=>setTimeout(r,2));
    }
  }
  async function run(){
    const values=[];
    for(const {n,f,m,q,cap,inputs,expected} of tasks){
      await ready();
      let at=64;
      const args=inputs.map(v=>{const p=at;heap.set(v,p);at+=v.length;return p});
      const start=now();
      const count=pool.search(heap,n,f,m,q,cap,...args,at);
      const elapsed=now()-start;
      if(count<0){values.push(null);continue;}
      assert(Buffer.from(expected).equals(heap.subarray(at,at+count*20)));
      values.push(elapsed);
    }
    return values;
  }
  pools[i]={pool,stats,run,times:[]};
}
try{
  for(let k=0;k<+steps;k++)for(const j of [k%2,1-k%2]){
    const test=pools[j];test.times.push(await test.run());
  }
  for(const {stats,times} of pools){
    const per=tasks.map((_,i)=>mid(times.map(row=>row[i]).filter(Boolean)));
    assert(per.every(x=>x>0),'all repetitions of a task timed out');
    const total=per.reduce((s,k)=>s+k,0);
    console.log('workers',JSON.stringify({stats,total,median:per.map(n=>+n.toFixed(2))}));
  }
  assert(pools[1].stats.skinIndexed>0);
} finally { for(const {pool} of pools)pool.stop(); }
