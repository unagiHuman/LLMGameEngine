// Focused CPU/mock checks. This script does not initialize a browser or GPU.
import assert from 'node:assert/strict';
import {webcrypto,createHash} from 'node:crypto';
import {WebGpuSceneResources} from '../src/Engine.Rendering.WebGpu/webgpu-scene.mjs';
import {prepareMotionFrame} from '../src/Engine.Rendering.WebGpu/webgpu-motion.mjs';
import {prepareLayers} from '../src/Engine.Rendering.WebGpu/webgpu-layers.mjs';
import {prepareSelectedGBuffer} from '../src/Engine.Rendering.WebGpu/webgpu-gbuffer.mjs';
import {WebGpuPreparation} from '../src/Engine.Rendering.WebGpu/webgpu-preparation.mjs';
globalThis.crypto??=webcrypto;
globalThis.GPUBufferUsage={COPY_DST:1,VERTEX:2,INDEX:4,UNIFORM:8};
const mesh={name:'deformed',fixedTopologyMotion:true,vertices:[0,0,0,0,1,0,0,0,1,0,0,0,1,0,0,0,0,0,1,0,1,0,0,0],indices:[0,1,2]};
const digest=data=>createHash('sha256').update(data).digest('hex');
const indexHash=digest(new Uint32Array(mesh.indices));
let allocations=0,failAt=0,failWrite=false;const uploads=new Map();
const host={width:64,height:64,owned:new Set(),resourceBytes:new Map(),memory(){},own(resource,unused,bytes){this.owned.add(resource);this.resourceBytes.set(resource,bytes);return resource;},device:{
  createBuffer({label,size}){if(++allocations===failAt)throw Error('allocation failed');return {label,size,destroyed:false,destroy(){this.destroyed=true;}};},
  queue:{writeBuffer(buffer,offset,data){if(failWrite)throw Error('write failed');uploads.set(buffer,new Float32Array(data.buffer.slice(data.byteOffset,data.byteOffset+data.byteLength)));}}
}};
const assets=host.sceneAssets=new WebGpuSceneResources(host,{scene:{instanceCapacity:128,meshes:[structuredClone(mesh)],materials:[]},logicalBytes:0,sha256:'a'.repeat(64)});
assets.indexHashes.set(mesh.name,indexHash);assets.motionMeshHashes.set(mesh.name,'b'.repeat(64));assets.meshes=[assets.createMesh(mesh)];
const initial=assets.meshes[0],initialResources=host.owned.size;
const patch=(x=7)=>{const vertices=mesh.vertices.map((v,i)=>i%8===0?v+x:v);return {meshId:mesh.name,vertexCount:3,indexSha256:indexHash,vertexBytesBase64:Buffer.from(new Float32Array(vertices).buffer).toString('base64')};};
const input=patch(),copy=structuredClone(input),candidate=await assets.stageMeshes([input]);
assert.deepEqual(input,copy);assert.equal(assets.meshDefinitions.get(mesh.name).vertices[0],0);assert.equal(candidate.definitions.get(mesh.name).vertices[0],7);
assets.rollbackMeshes(candidate);assert.equal(host.owned.size,initialResources);assert.equal(initial.vertex.destroyed,false);
const bad=patch();bad.indexSha256='0'.repeat(64);await assert.rejects(assets.stageMeshes([bad]),/TOPOLOGY/);assert.equal(host.owned.size,initialResources);
const changedCount=patch();changedCount.vertexCount=4;await assert.rejects(assets.stageMeshes([changedCount]),/TOPOLOGY/);assert.equal(host.owned.size,initialResources);
const nan=patch(),nanBytes=Buffer.from(nan.vertexBytesBase64,'base64');nanBytes.writeFloatLE(NaN,0);nan.vertexBytesBase64=nanBytes.toString('base64');
await assert.rejects(assets.stageMeshes([nan]),/SCENE_MESH/);assert.equal(host.owned.size,initialResources);
for(const allocationOffset of [1,2,3]){failAt=allocations+allocationOffset;await assert.rejects(assets.stageMeshes([patch()]),/allocation failed/);assert.equal(host.owned.size,initialResources);failAt=0;}
failWrite=true;await assert.rejects(assets.stageMeshes([patch()]),/write failed/);failWrite=false;assert.equal(host.owned.size,initialResources);
host.authoring={manifest:{transactionOwnedByteBudget:1}};await assert.rejects(assets.stageMeshes([patch()]),/OWNER_BUDGET/);host.authoring=null;
const identity=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1],uniform=Array(52).fill(0);uniform.splice(0,16,...identity);uniform.splice(16,16,...identity);uniform[35]=100;uniform[38]=-1;
const values=[...identity,1,0,0,0,0,1,0,0,0,0,1,0,1,1,1,1,0,.5,0,0,0,0,0,0];
const frame=tick=>({uniform,instances:[{meshId:mesh.name,materialId:'material',objectId:1,sourceEntityId:'entity',motionIdentity:'identity',values}],motion:{binding:{runId:'run',buildHash:'a'.repeat(64),assetHash:'b'.repeat(64),simEpoch:1,renderEpoch:1,tick},resetReason:null,jitterPixels:[0,0]}});
const owner={manifest:{gbuffer:{vertexArtifact:{wgslSha256:'c'.repeat(64)}}},passes:new Map(),safe:new Map(),shadows:new Map()};
const cold=prepareMotionFrame(host,owner,frame(1));assert.equal(cold.observation.cpuDeformationMatched,0);assert.equal(uploads.get(initial.previousWorld)[3],-1);owner.motionPrevious=cold.current;
const moved=await assets.stageMeshes([patch()]);assets.candidateMeshes=moved;
const motion=prepareMotionFrame(host,owner,frame(2));assert.equal(motion.observation.cpuDeformationMatched,1);assert.deepEqual(Array.from(uploads.get(moved.meshes[0].previousWorld).slice(0,4)),[0,0,0,1]);
assert.equal(owner.motionPrevious.objects[0].positions[0],0);assets.rollbackMeshes(moved);assets.candidateMeshes=null;
const retry=await assets.stageMeshes([patch()]);assets.candidateMeshes=retry;const retried=prepareMotionFrame(host,owner,frame(2));assert.equal(retried.observation.cpuDeformationMatched,1);assert.equal(uploads.get(retry.meshes[0].previousWorld)[0],0);
assets.commitMeshes(retry);assets.candidateMeshes=null;owner.motionPrevious=retried.current;assert.equal(initial.vertex.destroyed,true);assert.equal(initial.index.destroyed,true);assert.equal(initial.previousWorld.destroyed,true);
const next=prepareMotionFrame(host,owner,frame(3));assert.equal(uploads.get(assets.meshes[0].previousWorld)[0],7);assert.equal(next.observation.cpuDeformationMatched,1);
const changed=frame(4);changed.instances=[{...changed.instances[0],motionIdentity:'replacement'}];assert.equal(prepareMotionFrame(host,owner,changed).observation.cpuDeformationMatched,0);assert.equal(uploads.get(assets.meshes[0].previousWorld)[3],-1);
const duplicate=frame(5);duplicate.instances.push({...duplicate.instances[0],objectId:2,sourceEntityId:'second'});assert.throws(()=>prepareMotionFrame(host,owner,duplicate),/CPU_DEFORMATION_CONTRACT/);
for(const resource of assets.resources)assets.release(resource);assert.equal(host.owned.size,0);assert.equal(host.resourceBytes.size,0);
// An inherited deformation layout owns every selected raster attachment privately.
globalThis.GPUTextureUsage={RENDER_ATTACHMENT:1,TEXTURE_BINDING:2,STORAGE_BINDING:4};globalThis.GPUShaderStage={COMPUTE:1};
const code='mock shader bytes',codeHash=digest(code),primary={planes:[{},{},{}],surfaceUv:{},surfaceUvDepth:{},deformation:{},deformationDepth:{},view:{}};
const priorFetch=globalThis.fetch;globalThis.fetch=async()=>({ok:true,arrayBuffer:async()=>new TextEncoder().encode(code).buffer});
const layerOwner={width:64,height:64,url:new URL('https://mock.example/plan/'),gbuffer:primary,manifest:{layers:[{id:'selected',selection:{},depthArtifact:{wgsl:'depth.wgsl',wgslSha256:codeHash,bindings:[],entryPoint:'entry'}}]},
  own(resource){return resource;},module:async()=>({}),device:{createTexture:descriptor=>({descriptor}),createBindGroupLayout:descriptor=>descriptor,createPipelineLayout:descriptor=>descriptor,createComputePipelineAsync:async descriptor=>descriptor}};
layerOwner.preparation=new WebGpuPreparation(layerOwner.device,{});
try{await prepareLayers(layerOwner);}finally{globalThis.fetch=priorFetch;}
const selected=layerOwner.layers.get('selected').surface;for(const name of ['surfaceUv','surfaceUvDepth','deformation','deformationDepth'])assert.notEqual(selected[name],primary[name]);
selected.planes.forEach((p,i)=>assert.notEqual(p,primary.planes[i]));assert.equal(selected.view,primary.view);
// A selected StandardHalf layout must not inherit the primary UV/deformation products.
const artifact={wgsl:'selected.wgsl',wgslSha256:codeHash,bindings:[],entryPoint:'entry'},pipelines=[];
Object.assign(layerOwner,{host:{forward:{getBindGroupLayout:()=>({})},forwardVertex:{buffers:[]}},manifest:{materialPrograms:[{id:'material',artifact,surfaceUvArtifact:{wgsl:'primary-uv.wgsl'},deformationArtifact:{wgsl:'primary-deformation.wgsl'},textures:[],fields:[]}]}});
layerOwner.device.createRenderPipelineAsync=async descriptor=>{pipelines.push(descriptor);return descriptor;};
globalThis.fetch=async url=>{assert.equal(new URL(url).pathname,'/plan/selected.wgsl');return {ok:true,arrayBuffer:async()=>new TextEncoder().encode(code).buffer};};
let ownSelected;try{ownSelected=await prepareSelectedGBuffer(layerOwner,{id:'selected',vertexArtifact:artifact,defaultArtifact:artifact},[{id:'material',artifact}]);}finally{globalThis.fetch=priorFetch;}
assert.equal(pipelines.length,2);assert.equal(ownSelected.materialPrograms.get('material').surfaceUv,undefined);assert.equal(ownSelected.materialPrograms.get('material').deformation,undefined);
assert.equal(ownSelected.surfaceUv,undefined);assert.equal(ownSelected.deformation,undefined);
console.log(JSON.stringify({passed:true,checks:['private candidate staging','topology/count and NaN rejection','partial allocation and write cleanup','bounded candidate budget','cold invalid stream','prior-success world stream','failed candidate retry baseline','success retires all streams','identity reset','shared mesh instance rejection','complete resource release','inherited Layer raster isolation','owned Layer layout projection']}));
