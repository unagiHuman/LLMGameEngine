import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {WebGL2Renderer} from './wild-src/draw.js';
import {MeshDeltas} from './wild-src/mesh-delta.js';
import {MeatPage} from './wild-src/bridge.js';

// Model GL stores in bytes, including a distinct element binding for each VAO.
const raw=x=>new Uint8Array(x.buffer,x.byteOffset,x.byteLength);
let vao,array;
const writes=[];
const gl={
  ARRAY_BUFFER:1,ELEMENT_ARRAY_BUFFER:2,
  createBuffer:()=>({}),createVertexArray:()=>({}),
  bindVertexArray(v){vao=v;},
  bindBuffer(target,b){if(target===1)array=b;else vao.i=b;},
  vertexAttribPointer(i){vao[i]=array;},
  enableVertexAttribArray(){},disableVertexAttribArray(){},
  deleteVertexArray(){},deleteBuffer(b){b.deleted=true;},
  bufferData(target,x){
    const b=target===1?array:vao.i;
    b.data=typeof x==='number'?new Uint8Array(x):raw(x).slice();
    writes.push(b);
  },
  bufferSubData(target,offset,x){
    const b=target===1?array:vao.i;
    b.data.set(raw(x),offset);
    writes.push(b);
  }
};
const renderer=Object.assign(Object.create(WebGL2Renderer.prototype),{
  gl,meshes:new Map(),canBlend:true,samples:{serial:null,epoch:0}
});
const delta=new MeshDeltas(),slot=17;
function shape(n){
  return {vertices:Float32Array.from({length:8*n},(_,i)=>i/8),
    colors:Float32Array.from({length:4*n},(_,i)=>i/256),
    indices:Uint32Array.from({length:3*n},(_,i)=>Math.floor(i/3)),tinted:true};
}
function check(m,u){
  assert.equal(m.length,u.vertices.length);
  for(const [key,data] of [['0',u.vertices],['i',u.indices],['3',u.colors]]){
    const b=m.list[key];
    assert(!b.deleted);
    assert.deepEqual(b.data.subarray(0,data.byteLength),raw(data));
  }
}
let serial=0;
function replace(u){
  renderer.beginSnapshot(++serial);
  writes.length=0;
  const upload={...u,...delta.encode(slot,u,x=>x.slice())};
  const before=renderer.meshes.get(slot),version=before?.geometry;
  renderer.mesh(slot,upload);
  if(before && before===renderer.meshes.get(slot))assert.equal(before.geometry,version+1);
  const m=renderer.meshes.get(slot);
  check(m,u);
  assert(!m.prior && !m.sweep);
  m.seen=renderer.samples.epoch;
  return upload;
}
assert(!replace(shape(1024)).patch);
const initial=replace(shape(1024));
assert(initial.patch.initialize);
const u=shape(1024);
u.indices[303]=8;u.colors[117]=-.25;
const changed=replace(u);
assert.equal(changed.patch.indices.offset,303*4);
assert.equal(changed.patch.colors.offset,117*4);
assert.equal(changed.indices.length,1);
assert.equal(changed.colors.length,1);
const moved=structuredClone(u);
moved.vertices[14]=-42;
const empty=replace(moved);
assert(!empty.indices&&!empty.colors&&!empty.patch.initialize);
assert.deepEqual(writes,[renderer.meshes.get(slot).v]); // No pairing or stream writes.
assert.throws(()=>renderer.mesh(99,empty),/Missing mesh update baseline/);
assert.equal(renderer.stageCut([['mesh',slot,changed]],1),0);
assert(!replace(shape(850)).patch.initialize);
assert(!replace(shape(1200)).patch.initialize);
assert(replace(shape(3000)).patch.initialize);
const current=renderer.meshes.get(slot);
const commands=[['mesh',slot,initial]];
assert(renderer.stageCut(commands,1)>0);
assert.equal(commands[0][0],'adoptMesh');
assert.equal(renderer.meshes.get(slot),current);
renderer.adoptMesh(slot,commands[0][2]);
assert(current.v.deleted&&current.c.deleted&&current.i.deleted);
renderer.mesh(slot,changed);
check(renderer.meshes.get(slot),u);
renderer.freeMesh(slot);delta.free(slot);
assert.throws(()=>renderer.mesh(slot,changed),/Missing mesh update baseline/);
assert(!replace(shape(1024)).patch);
assert.throws(()=>renderer.mesh(slot,empty),/Missing mesh update baseline/);

// Pack through the real bridge. Simulate an arena view at a nonzero byte offset.
function packet(ticks,n){
  const floats=new Float32Array(56+n*20),ints=new Int32Array(floats.buffer);
  for(let i=0,k=56;i<n;i++,k+=20){
    ints.set([ticks+i,i+30,i+1000,i%2],k);
    for(let j=0;j<16;j++)floats[k+4+j]=ticks*100+i*16+j+.5;
  }
  let frame;
  const bridge=new MeatPage(null,{draw(data){frame=data;return true;}});
  bridge.draw(null,ints,floats,0,56*4,n,0,0,0,0,0,0);
  const expected=frame.items;
  delete frame.items;frame.packed=true;
  const transforms=new Float32Array(2+20*n).subarray(2);
  transforms.set(frame.transforms);frame.transforms=transforms;
  return {frame,expected,matrices:floats.subarray(56)};
}
const source=readFileSync(new URL('./wild-src/async-page.js',import.meta.url),'utf8');
const factory=Function('thermalPeer','skinPeers','EngineXR','Worker','url',
  source.slice(source.indexOf('export async')).replace('export async','async').replaceAll('import.meta.url','url')+';return asyncPage;');
const spawn=()=>({peers:[],stop(){}});
const sent=[],trace=[];
let next,expected,matrices;
function reply(ticks,n){
  const p=packet(ticks,n);
  expected=p.expected;matrices=p.matrices;
  const buffer=new ArrayBuffer(128),vertices=new Float32Array(buffer,4,8);
  vertices[0]=ticks;
  return {commands:[['freeMesh',ticks],['text',ticks],['mesh',ticks,{vertices}],['adoptMesh',ticks]],
    frame:p.frame,stats:{ticks,sent:ticks*128},recycle:ticks===1?null:buffer};
}
const engine={createSimulation(worker,{apply}){return {
  start(){apply(reply(1,3),1);},
  begin(now){
    if(next){apply(next,next.stats.ticks,0,now);next=null;}
    return {ready:true,due:true,phase:1,ageMs:0};
  },
  submit(data,transfer){sent.push(structuredClone(data,{transfer}));return true;},
  stop(){trace.push('stop');}
};}};
const port={
  deferMeshes:true,beginSnapshot(id){trace.push('begin'+id);},
  freeMesh(id){trace.push('free'+id);},text(id){trace.push('text'+id);},
  mesh(id,u){assert.equal(u.vertices[0],id);trace.push('mesh'+id);},
  adoptMesh(id){trace.push('adopt'+id);},
  draw(frame){
    assert.deepEqual(frame.items,expected);
    assert.deepEqual(frame.transforms,matrices);
    trace.push('draw'+expected.length);
  }
};
const run=factory(spawn,spawn,engine,class{},import.meta.url);
const page=await run(port,{},new Uint8Array(4),new ArrayBuffer(4),36);
assert.deepEqual(trace.splice(0),['begin1','free1','text1','mesh1','adopt1','draw3']);
const a=next=reply(2,1);
page.begin(10);page.step();
assert.deepEqual(trace.splice(0),['begin2','text2','draw1']);
assert(!sent[0].recycle);assert.equal(a.recycle.byteLength,128);
page.flushMeshes();page.flushMeshes(); // Both eyes must share a single upload.
assert.deepEqual(trace.splice(0),['free2','mesh2','adopt2']);
const b=next=reply(3,0);
page.begin(24);page.step();
assert.equal(a.recycle.byteLength,0);assert.equal(b.recycle.byteLength,128);
assert.equal(new Float32Array(sent[1].recycle)[1],2);
assert.deepEqual(trace.splice(0),['begin3','text3','draw0']);
page.begin(38);page.step(); // No eyes rendered on the previous display tick.
assert.deepEqual(trace.splice(0),['free3','mesh3','adopt3']);
assert.equal(b.recycle.byteLength,0);assert.equal(new Float32Array(sent[2].recycle)[1],3);
next=reply(4,4);page.begin(52);page.stop();
assert.deepEqual(trace,['begin4','text4','draw4','free4','mesh4','adopt4','stop']);
console.log('Mesh byte ranges, VAO bindings, replacement, staged adoption, deferred recycling and packed transforms passed.');
