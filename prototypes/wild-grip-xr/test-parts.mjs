// node test-parts.mjs <published-SDK game product>
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {resolve} from 'node:path';
import {pathToFileURL} from 'node:url';
const root=pathToFileURL(resolve(process.argv[2])+'/');
const {PreparedHip}=await import(new URL('src/prepared-hip.js',root));
const {Vector3}=await import(new URL('node_modules/three/build/three.module.js',root));
for(const name of ['hip','hip-far']){
  const data=readFileSync(new URL('src/'+name+'.bin',root));
  let bytes=0;
  const renderer={materials:[{name:'camp'},{name:'meat'}],meshes:new Map(),
    mesh(slot,u){
      assert(u.indices.length%3===0 && u.vertices.length%8===0);
      assert(u.indices.every(i=>i*8<u.vertices.length));
      assert(!u.colors||u.colors.length*2===u.vertices.length);
      this.meshes.set(slot,u);
      bytes+=u.vertices.byteLength+u.indices.byteLength+(u.colors?.byteLength??0);
    }};
  const hip=new PreparedHip(renderer,data.buffer.slice(data.byteOffset,data.byteOffset+data.byteLength));
  const {sources,point,center,side}=hip.meta;
  const initial=bytes;
  function snapshot(split=false){
    const items=[];
    sources.forEach((s,i)=>{
      if(split&&s.remove)return;
      renderer.meshes.set(i,{box:s.box});
      items.push({slot:i,count:split?s.after:s.count,material:s.name==='camp'?0:1,worldOffset:i*16});
    });
    return {items,transforms:new Float32Array(sources.length*16)};
  }
  const ready=snapshot(),reply=new Float32Array(48);
  reply[32]=2;reply[42]=4;reply[47]=side;reply.set(point,33);reply.set(center,36);
  const joint={live:4,mark:new Vector3(),motion:[0,0,0]};
  const wrong=snapshot();
  wrong.items[2].count-=3;
  hip.update(joint,reply,wrong,1);
  assert(!hip.body);
  hip.update(joint,reply,ready,2);
  assert.equal(hip.body.state,'attached');
  assert(!hip.active);
  const body=hip.body;
  joint.motion=[.02,0,.03];joint.cut={};
  hip.update(joint,reply,ready,3);
  assert.equal(body.state,'held');
  const first=hip.active.transforms.slice();
  joint.motion=[.12,.04,.02];
  hip.update(joint,reply,ready,17);
  for(const one of hip.added){
    const k=one.worldOffset+12;
    for(const [i,d] of [.10,.04,-.01].entries())
      assert(Math.abs(hip.active.transforms[k+i]-first[k+i]-(one.group.child?d:0))<1e-6);
  }
  reply[32]=6;
  const post=snapshot(true);
  const other={...post.items.find(m=>m.material===0),slot:100};
  post.items.unshift(other);
  hip.update(joint,reply,post,32);
  assert(hip.active.items.includes(other));
  assert.equal(hip.body,body);
  assert.equal(bytes,initial);
  reply[44]=1;
  hip.update({live:null},reply,post,43);
  assert.equal(body.state,'free');
  assert(hip.active);
  reply[44]=0;
  hip.update({live:null},reply,post,44);
  assert(!hip.active);
  console.log(name,initial,'resident bytes, no mesh upload during transfer');
}

// Force a busy worker at the crossing and a failed submission on release.
// The next accepted packets must be the cut and then the release, once each.
const {asyncPage}=await import(new URL('src/async-page.js',root));
const packets=[];
let ready=false,accept=false;
globalThis.Worker=class { postMessage(){} terminate(){} };
globalThis.EngineXR={createSimulation:()=>({
  start(){},stop(){},
  begin:()=>({ready,due:false,phase:0,fresh:true}),
  submit({hand}){
    if(accept)packets.push(hand);
    return accept;
  }
})};
const page=await asyncPage({}, {},new Uint8Array(),new ArrayBuffer(),36);
const cut=new Float32Array(21),release=new Float32Array(21);
cut[0]=-4;cut[13]=1;cut[20]=1;
function display(time,sample){page.begin(time);page.hand(sample);page.step()}
try{
  display(1,cut);
  ready=true;
  display(15,release);
  assert.equal(packets.length,0);
  accept=true;
  display(29,release);
  display(43,release);
  display(57,release);
  assert.deepEqual(packets,[cut,release]);
  console.log('Cut retained across worker backpressure and early release');
}finally{page.stop()}
