import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {MeatPage} from './wild-src/bridge.js';

const source=readFileSync(new URL('./wild-src/draw.js',import.meta.url),'utf8');
const Renderer=Function(source.replace('export class','class')+';return WebGL2Renderer')();
const renderer=Object.create(Renderer.prototype);
const buffers=[],deleted=[],disabled=[],enabled=[];
let bound;
renderer.gl={
  ARRAY_BUFFER:1,ELEMENT_ARRAY_BUFFER:2,createVertexArray:()=>({}),createBuffer:()=>({}),
  bindVertexArray(){},bindBuffer(_,x){bound=x},vertexAttribPointer(){},
  enableVertexAttribArray(i){enabled.push(i)},disableVertexAttribArray(i){disabled.push(i)},
  deleteBuffer(x){deleted.push(x)},bufferData(kind,data){buffers.push({kind,bound,data:data.slice()})}
};
Object.assign(renderer,{samples:{epoch:1,consecutive:true},colorOnly:true,canBlend:true,meshes:new Map()});
const page=new MeatPage(null,renderer);
const heap=new Uint8Array(4096),n=8;
const colors=new Float32Array(heap.buffer,1024,n*4);
const send=(i,c,match)=>page.mesh(heap,7,32,n,i,3,c,1,match);
send(512,1024,0);
const m=renderer.meshes.get(7);
assert.equal(buffers.length,3);
m.seen=renderer.samples.epoch++;
send(0,0,0);
assert(m.prior);
const v=m.v,box=m.box,count=buffers.length,prior=m.prior,sent=page.sent;
colors.fill(.55);
m.seen=renderer.samples.epoch++;
send(0,1024,1);
assert.equal(buffers.length,count+1);
assert.equal(buffers.at(-1).bound,m.c);
assert.deepEqual(buffers.at(-1).data,colors);
assert.equal(page.sent-sent,colors.byteLength);
assert.equal(m.box,box);assert.equal(m.v,v);assert(!m.sweep&&!m.prior);
assert.deepEqual(deleted,[prior]);assert.deepEqual(disabled,[4,5]);
assert.throws(()=>renderer.mesh(100,{colors,tinted:true}),/Invalid color/);
assert.throws(()=>renderer.mesh(7,{colors:colors.slice(1),tinted:true}),/Invalid color/);
m.seen=renderer.samples.epoch++;
send(0,0,0);
assert.equal(m.prior,v);
renderer.colorOnly=false;
const start=page.sent;
send(0,1024,1);
assert.equal(page.sent-start,n*(32+16));
// The preceding display must retain the original slot and all buffers
// until the complete replacement is made visible in the next snapshot.
renderer.gl.deleteVertexArray=()=>{};
const verts=new Float32Array(n*8),idx=Uint32Array.of(2,1,0);
const upload={vertices:verts,indices:idx,colors,tinted:true};
const ops=[['mesh',9,{vertices:verts}],['mesh',8,{vertices:verts,indices:idx,tinted:true}],
  ['mesh',7,upload],['mesh',7,upload]];
const staged=renderer.stageCut(ops,1800);
assert.equal(staged,verts.byteLength+idx.byteLength+colors.byteLength);
assert.deepEqual(ops.map(x=>x[0]),['mesh','mesh','adoptMesh','mesh']);
assert.equal(renderer.meshes.get(7),m);
assert.equal(renderer.meshes.size,1);
renderer.beginSnapshot(10);
renderer.adoptMesh(...ops[2].slice(1));
assert.notEqual(renderer.meshes.get(7),m);
assert.equal(renderer.meshes.get(7).updated,renderer.samples.epoch);
assert(deleted.includes(m.v)&&deleted.includes(m.i));
assert(!deleted.includes(renderer.meshes.get(7).v));
const labels=Object.assign(Object.create(Renderer.prototype),{
  textures:new Map(),made:new Map(),sheet:{},pen:{fillText(){},clearRect(){}},
  gl:{createTexture:()=>({}),bindTexture(){},texImage2D(){},texParameteri(){},deleteTexture(){}}
});
const label=['網で焼く',40,1024,76,false,600];
labels.warmLabels([label,label]);
assert.equal(labels.textures.size,1);
const first=[...labels.textures.values()][0];
labels.text(32,...label.slice(0,-1),700);
assert.notEqual(labels.textures.get(32),first);
labels.text(33,...label);
assert.equal(labels.textures.get(33),first);
assert.equal(labels.prefetched.size,0);
assert.deepEqual([...labels.made.keys()],[32,33]);
labels.freeTexture(33);
assert.equal(labels.textures.size,1);
console.log('Color deltas, slot reuse, interpolation, complete fallback, staged replacement and exact prompt caching passed.');
