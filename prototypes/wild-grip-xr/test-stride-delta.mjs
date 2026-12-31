// node test-stride-delta.mjs
import assert from 'node:assert/strict';
import {MeshDeltas} from './wild-src/mesh-delta.js';

const bytes=x=>new Uint8Array(x.buffer,x.byteOffset,x.byteLength);
const u32=x=>new Uint32Array(x.buffer,x.byteOffset,x.length);
const deltas=new MeshDeltas(), stores=new Map();
const upload=(n=2048)=>({
  indices:new Uint32Array(new ArrayBuffer(12*n+16),8,3*n),
  colors:new Float32Array(new ArrayBuffer(16*n+32),16,4*n),
  vertices:new Float32Array(8*n),tinted:true
});

function check(slot,u) {
  // Model the real worker copy: the arrays share one transfer arena, and its
  // worker-side buffer is detached at the end of every successful send.
  const arena=new ArrayBuffer(u.indices.byteLength+u.colors.byteLength+32);
  let cursor=16;
  const encoded=deltas.encode(slot,u,x=>{
    const out=new x.constructor(arena,cursor,x.length);
    out.set(x);
    cursor+=x.byteLength;
    return out;
  });
  if (!encoded) {
    stores.delete(slot);
    return;
  }
  const m=structuredClone(encoded,{transfer:[arena]});
  assert.equal(arena.byteLength,0);
  const dst=stores.get(slot)??{};
  for(const k of ['indices','colors']) {
    const {offset,length,capacity}=m.patch[k];
    if (m.patch.initialize) dst[k]=new Uint8Array(capacity);
    assert.equal(capacity,dst[k].byteLength);
    assert.equal(m[k]?.byteLength??0,length);
    assert(offset%4===0 && length%4===0 && offset+length<=u[k].byteLength);
    if (length) dst[k].set(bytes(m[k]),offset);
    else assert.equal(m[k],undefined);
    assert.deepEqual(dst[k].subarray(0,u[k].byteLength),bytes(u[k]));
  }
  stores.set(slot,dst);
  return m.patch;
}

const a=upload();
assert.equal(check(2,a),undefined);
assert.equal(deltas.bytes,0);
const first=check(2,a);
assert(first.initialize);
assert.equal(first.indices.length,a.indices.byteLength);
assert.equal(first.colors.length,a.colors.byteLength);
const same=check(2,a);
assert(!same.initialize);
assert.equal(same.colors.length+same.indices.length,0);
a.indices[17]=43;
a.indices[24]=45;
a.colors[89]=-0;
const changed=check(2,a);
assert.equal(changed.indices.offset,17*4);
assert.equal(changed.indices.length,8*4);
assert.equal(changed.colors.offset,89*4);
assert.equal(changed.colors.length,4);
u32(a.colors)[90]=0x7fc00001;
assert.equal(check(2,a).colors.length,4);
u32(a.colors)[90]=0x7fc00002;
assert.equal(check(2,a).colors.length,4);

const b=upload(2048+16*6);
b.indices.set(a.indices);
u32(b.colors).set(u32(a.colors));
const tail=check(2,b);
assert(!tail.initialize);
assert.equal(tail.colors.offset,a.colors.byteLength);
assert.equal(tail.indices.offset,a.indices.byteLength);
const shrink=check(2,a);
assert.equal(shrink.colors.length+shrink.indices.length,0);
assert.equal(check(2,b).colors.offset,a.colors.byteLength);
assert(check(2,upload(5000)).initialize);
for (const invalid of [{density:5},{indices:undefined},{vertices:undefined},
                      {tinted:false},{colors:undefined},{colors:a.colors.subarray(1)}]) {
  assert.equal(deltas.encode(2,{...a,...invalid},x=>x.slice()),undefined);
  assert.equal(deltas.bytes,0);
  assert.equal(check(2,a),undefined);
  assert(check(2,a).initialize);
}
assert.throws(()=>deltas.encode(2,b,()=>{throw Error('test');}),/test/);
assert.equal(check(2,b),undefined);
assert(check(2,b).initialize);
deltas.free(2);
assert.equal(deltas.bytes,0);
assert.equal(check(2,b),undefined);

// Try sparse edits, complete replacements, slot reuse and LRU eviction.
let seed=62;
const rnd=n=>(seed=(Math.imul(seed,1664525)+1013904223)>>>0)%n;
for (let i=0;i<300;i++) {
  const slot=rnd(8), value=upload(2048+rnd(32));
  for(let j=rnd(25);j>0;j--) {
    value.indices[rnd(value.indices.length)]=rnd(2048);
    u32(value.colors)[rnd(value.colors.length)]=rnd(0xffffffff);
  }
  check(slot,value);
}
const big=upload(25000);
for (let slot=20;slot<31;slot++) {
  assert.equal(check(slot,big),undefined);
  assert(check(slot,big).initialize);
  assert(deltas.bytes<=4*1024*1024);
}
assert.equal(check(20,big),undefined);
for (let i=0;i<32;i++) deltas.free(i);
assert.equal(deltas.bytes,0);
console.log('Mesh delta reconstruction, transfer detachment, growth, shrink, invalidation and eviction passed.');
