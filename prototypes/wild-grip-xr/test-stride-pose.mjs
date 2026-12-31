import {readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import {HairBatches} from './wild-src/hair-batches.js';
const src=readFileSync('./wild-src/simulation.js','utf8');
const pack=Function('const stats={};let streaming=true,buffers=[],scratch,cursor=0;'+src.slice(src.indexOf('function copy('),src.indexOf('const radii='))+';return copy;')();
const draw=readFileSync('./wild-src/draw.js','utf8');
const Renderer=Function(draw.replace('export class','class')+';return WebGL2Renderer;')();
const r=Object.create(Renderer.prototype);
let bound;
const noop=()=>{},alive=new Set(),make=()=>{const b={};alive.add(b);return b},drop=b=>assert(alive.delete(b));
const gl={bindVertexArray:noop,enableVertexAttribArray:noop,vertexAttribPointer:noop,vertexAttribDivisor:noop,
  createBuffer:make,deleteBuffer:drop,createVertexArray:make,deleteVertexArray:drop,
  bindTexture:noop,texSubImage2D:noop,deleteTexture:drop,bindBuffer(_,v){bound=v;},bufferData(_,d){bound.data=new Float32Array(d)}};
Object.assign(r,{gl,meshes:new Map(),gpuHair:true,hairBlend:true,samples:{consecutive:true,epoch:0},plain:make});
const h=new HairBatches(),sources=[],sizes=[32,64,96,128],items=sizes.map((v,n)=>({slot:n,material:5,shadow:true,worldOffset:n*20+4,count:v/32*15}));
let prev,steps=0,saved=0;
for(let mask of [15,5,8,2,6,15,3,0,13,1]){
  r.samples.epoch++;
  for(let i=0;i<4;i++)if(mask&(1<<i)){
    const vertices=sources[i]=Float32Array.from({length:sizes[i]},(_,n)=>n+500*r.samples.epoch+10000*i);
    h.update(i,{vertices,colors:prev?undefined:new Float32Array(vertices.length*2.5),density:5});
  }
  h.draw({items,transforms:new Float32Array(80)},(slot,u)=>{
    const packed=pack(u.vertices,u.poseSpans);
    saved+=u.vertices.byteLength-packed.byteLength;
    r.hairMesh(slot,{...u,vertices:packed,box:null,radius:1});
    packed.fill(NaN);steps++;
  },()=>assert.fail('unexpected release'));
  const m=r.meshes.get(-1),now=Float32Array.from(sources.flatMap(s=>Array.from(s)));
  assert.deepEqual(m.v.data,now);
  if(prev&&mask)assert.deepEqual(m.back.data,prev);
  prev=now;m.seen=r.samples.epoch;
}
assert(saved>0);assert.equal(steps,9);r.freeMesh(-1);assert.equal(alive.size,0);
console.log('Sparse pose transfers, alternating VBO contents, skipped tick and VAO cleanup passed.',{saved});
