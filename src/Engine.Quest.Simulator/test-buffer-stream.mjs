import assert from 'node:assert/strict'
import {createBufferStream} from './native-input.mjs'
assert.equal(EngineXR.createBufferStream,createBufferStream)
let gpu,allocated=0,freed=0,write
const gl={
  ARRAY_BUFFER:1,ELEMENT_ARRAY_BUFFER:2,DYNAMIC_DRAW:3,
  createBuffer:()=>({}),deleteBuffer(){freed++},
  bindBuffer(t,b){assert.equal(t,2);assert.equal(b,stream.buffer)},
  bufferData(t,n,u){assert.equal(u,3);allocated++;gpu=new Uint8Array(n)},
  bufferSubData(t,offset,data){gpu.set(data,offset);write=[offset,data.length]}
}
assert.throws(()=>createBufferStream(gl,{target:4}),RangeError)
const stream=createBufferStream(gl,{target:2,reserveBytes:16,maxCacheBytes:1024})
function send(view){
  write=null
  const sent=stream.upload(view)
  assert.equal(stream.byteLength,view.byteLength)
  assert.deepEqual(gpu.subarray(0,view.byteLength),new Uint8Array(view.buffer,view.byteOffset,view.byteLength))
  return sent
}
const words=new Uint32Array([0x7fc00001,0x80000000,1,2,3,4,5,6])
assert.equal(send(new Float32Array(words.buffer)),32)
assert.equal(send(words),0)
words[0]++;words[1]=0
assert(send(words)<=8)
words[4]=256
assert(send(words)<=4)
assert.equal(write[0],16)
assert.equal(send(words.subarray(0,2)),0)
assert.equal(send(words),24)
assert.equal(allocated,1)
const next=structuredClone(words,{transfer:[words.buffer]})
assert.equal(send(next),0)
assert.equal(send(new Uint8Array(0)),0)
send(new Uint8Array(1024))
send(new Uint8Array(1025).fill(99))
send(new Uint8Array(1025).fill(99))
assert.equal(allocated,4)
let seed=123
for(let i=0;i<250;i++){
  seed=Math.imul(seed,1664525)+1013904223>>>0
  const x=new Uint8Array(1+seed%513).fill(i)
  send(new DataView(x.buffer,1))
  assert.equal(send(x.subarray(1)),0)
}
stream.dispose();stream.dispose()
assert.equal(freed,1)
assert.throws(()=>stream.upload(next),/Disposed/)
console.log('Buffer streaming, detached inputs, byte equality, capacity and cleanup passed')
