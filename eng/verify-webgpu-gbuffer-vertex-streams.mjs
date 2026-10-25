// Artifact-only stream binding checks; no browser or GPU is initialized.
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {gbufferVertexBuffers} from '../src/Engine.Rendering.WebGpu/webgpu-gbuffer.mjs';
const [manifestPath]=process.argv.slice(2);if(!manifestPath)throw Error('Usage: node verify-webgpu-gbuffer-vertex-streams.mjs <authoring.manifest.json>');
const m=JSON.parse(await readFile(manifestPath,'utf8')),checks=[];
// Give each physical member distinct values, including uint ObjectId and old world.
const mesh=new Float32Array([11,12,13,21,22,23,31,32]),instance=new Float32Array(40).map((_,i)=>100+i),previous=new Float32Array([301,302,303,1]);new Uint32Array(instance.buffer)[36]=0x12345678;
const expected={position:[11,12,13],normal:[21,22,23],uv:[31,32],color:[128,129,130,131],material:[132,133,134,135],objectId:[0x12345678],previousWorld:[301,302,303,1]};
for(let i=0;i<4;i++)expected['m'+i]=Array.from(instance.slice(i*4,i*4+4));for(let i=0;i<3;i++)expected['n'+i]=Array.from(instance.slice(16+i*4,20+i*4));
for(const g of [m.gbuffer,...(m.layers||[]).map(l=>l.gbuffer).filter(Boolean)]){
 const layouts=gbufferVertexBuffers(g),physical=[mesh.buffer,instance.buffer,previous.buffer];
 for(const a of g.vertexArtifact.vertexAttributes){const slot=layouts.findIndex(b=>b.attributes.some(b=>b.shaderLocation===a.location)),binding=layouts[slot].attributes.find(b=>b.shaderLocation===a.location),count=a.format==='uint32'?1:Number(a.format.at(-1)),view=new DataView(physical[slot]);
  const values=Array.from({length:count},(_,i)=>a.format==='uint32'?view.getUint32(binding.offset+i*4,true):view.getFloat32(binding.offset+i*4,true));assert.deepEqual(values,expected[a.name]);
 }
 const duplicate=structuredClone(g);duplicate.vertexArtifact.vertexAttributes[1].location=duplicate.vertexArtifact.vertexAttributes[0].location;assert.throws(()=>gbufferVertexBuffers(duplicate),/vertex stream ABI/);
 const wrong=structuredClone(g);wrong.vertexArtifact.vertexAttributes.find(a=>a.name==='normal').format='float32x4';assert.throws(()=>gbufferVertexBuffers(wrong),/vertex stream ABI/);
 checks.push({id:g.id,attributes:g.vertexArtifact.vertexAttributes.length,streams:layouts.length,previousWorldLocation:g.vertexArtifact.vertexAttributes.find(a=>a.name==='previousWorld')?.location??null});
}
console.log(JSON.stringify({passed:true,scope:'artifact-only physical 32/160/16-byte stream decoding by reflected WGSL location; no GPU execution',checks,invalidLocationAndFormatRejected:true},null,2));
