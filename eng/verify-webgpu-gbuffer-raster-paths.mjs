// CPU/fake-device checks of the actual production raster selection and encoder.
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {webcrypto,createHash} from 'node:crypto';
import {validateGBufferMetadata,gbufferRasterMode,prepareSelectedGBuffer} from '../src/Engine.Rendering.WebGpu/webgpu-gbuffer.mjs';
import {WebGpuPreparation} from '../src/Engine.Rendering.WebGpu/webgpu-preparation.mjs';
import {allocationBudget,encodeSceneGBufferRaster} from '../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs';
import {prepareLayers} from '../src/Engine.Rendering.WebGpu/webgpu-layers.mjs';
globalThis.crypto??=webcrypto;
globalThis.GPUTextureUsage={RENDER_ATTACHMENT:1,TEXTURE_BINDING:2,STORAGE_BINDING:4};
globalThis.GPUShaderStage={VERTEX:1,FRAGMENT:2,COMPUTE:4};
const [manifestPath]=process.argv.slice(2);
if(!manifestPath)throw Error('Usage: node verify-webgpu-gbuffer-raster-paths.mjs <legacy-or-current-authoring.manifest.json>');
const original=JSON.parse(await readFile(manifestPath,'utf8')),m=structuredClone(original),checks=[];
assert.ok(m.gbuffer.deformationResourceId,'fixture needs a deformation layout');
await validateGBufferMetadata(original);checks.push('original publication accepted');
const code='fake GPU module; no shader execution',codeHash=createHash('sha256').update(code).digest('hex');
function artifact(base,entryPoint,abi,outputs){return {...base,wgsl:entryPoint+'.wgsl',wgslSha256:codeHash,entryPoint,sourceBindingAbi:abi,fragmentOutputs:outputs};}
function install(g,programs){
 const suffix=g.defaultArtifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length),outputs=Array.from({length:5},(_,location)=>({location,format:'float32x4'})).concat({location:5,format:'uint32'});
 g.rasterAbi='engine-webgpu-gbuffer-auxiliary-layout-v1';
 g.defaultFullArtifact=artifact(g.defaultArtifact,'fragmentGBufferMain','engine-webgpu-gbuffer-full-raster-v1:'+suffix,outputs);
 g.defaultAuxiliaryArtifact=artifact(g.defaultSurfaceUvArtifact||g.defaultAuxiliaryArtifact,'fragmentGBufferAuxiliaryMain','engine-webgpu-gbuffer-auxiliary-raster-v1:'+suffix,[{location:0,format:'float32x2'},{location:1,format:'float32x4'}]);
 delete g.defaultSurfaceUvArtifact;delete g.defaultDeformationArtifact;
 for(const p of programs){const own=p.artifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length);
  p.fullArtifact=artifact(p.artifact,'fragmentGBufferMain','engine-webgpu-gbuffer-full-raster-v1:'+own,outputs);
  p.auxiliaryArtifact=artifact(p.surfaceUvArtifact||p.auxiliaryArtifact,'fragmentGBufferAuxiliaryMain','engine-webgpu-gbuffer-auxiliary-raster-v1:'+own,[{location:0,format:'float32x2'},{location:1,format:'float32x4'}]);
  delete p.surfaceUvArtifact;delete p.deformationArtifact;
 }
}
install(m.gbuffer,m.materialPrograms);await validateGBufferMetadata(m);checks.push('owned auxiliary and full metadata accepted');
for(const mutate of [x=>x.gbuffer.defaultAuxiliaryArtifact.fragmentOutputs[1].location=0,x=>x.gbuffer.defaultAuxiliaryArtifact.bindings=x.gbuffer.defaultAuxiliaryArtifact.bindings.filter(b=>b.group!==3),x=>delete x.materialPrograms[0].fullArtifact,x=>x.materialPrograms[0].auxiliaryArtifact.sourceBindingAbi='wrong',x=>x.gbuffer.defaultFullArtifact.fragmentOutputs.pop(),x=>x.materialPrograms[0].surfaceUvArtifact=original.materialPrograms[0].surfaceUvArtifact||{entryPoint:'fragmentGBufferUvMain'}]){
 const bad=structuredClone(m);mutate(bad);await assert.rejects(validateGBufferMetadata(bad),/WEBGPU_GBUFFER_ABI/);
}checks.push('mixed, missing, identity, MRT and source ABI candidates rejected');
const limits={maxColorAttachments:8,maxColorAttachmentBytesPerSample:32,maxTextureDimension2D:8192,maxTextureArrayLayers:256,maxUniformBufferBindingSize:65536,maxStorageBufferBindingSize:134217728,maxBufferSize:268435456,maxVertexAttributes:16,maxBindGroups:4,maxSampledTexturesPerShaderStage:16,maxStorageBuffersPerShaderStage:8};
assert.equal(gbufferRasterMode(m.gbuffer,{limits}),'auxiliary');
assert.equal(gbufferRasterMode(m.gbuffer,{limits:{...limits,maxColorAttachmentBytesPerSample:52}}),'full');
assert.equal(gbufferRasterMode(m.gbuffer,{limits:{...limits,maxColorAttachmentBytesPerSample:51}}),'auxiliary');
assert.equal(gbufferRasterMode(m.gbuffer,{limits:{...limits,maxColorAttachmentBytesPerSample:52,maxColorAttachments:5}}),'auxiliary');
assert.equal(gbufferRasterMode(original.gbuffer,{limits:{...limits,maxColorAttachmentBytesPerSample:128}}),original.gbuffer.defaultFullArtifact?'full':'split');
checks.push('device 32, 51, 52, attachment count and legacy capability selection');
if(!original.gbuffer.defaultFullArtifact){
 const old=allocationBudget(original,1920,1080,{limits},0,[],false),aux=allocationBudget(m,1920,1080,{limits},0,[],false),full=allocationBudget(m,1920,1080,{limits:{...limits,maxColorAttachmentBytesPerSample:52}},0,[],false);
 assert.equal(old.requiredLogicalBytes-aux.requiredLogicalBytes,1920*1080*4);
 assert.equal(old.requiredLogicalBytes-full.requiredLogicalBytes,1920*1080*8);
 assert.equal(aux.storage,old.storage);assert.equal(full.ownerByteBudget,old.ownerByteBudget);checks.push('exact depth savings; storage and owner caps retained');
}
const previousFetch=globalThis.fetch;globalThis.fetch=async()=>({ok:true,arrayBuffer:async()=>new TextEncoder().encode(code).buffer});
function mockOwner(maxBytes){
 const textures=[],pipelines=[],owned=[];
 const device={limits:{...limits,maxColorAttachmentBytesPerSample:maxBytes},createTexture:d=>{const t={descriptor:d,createView:()=>t,destroy(){this.destroyed=true;}};textures.push(t);return t;},createBindGroupLayout:d=>d,createBindGroup:d=>d,createPipelineLayout:d=>d,createRenderPipelineAsync:async d=>{pipelines.push(d);return d;},createComputePipelineAsync:async d=>d};
 const host={forward:{getBindGroupLayout:()=>({})},forwardVertex:{buffers:[]},frameGroup:{},materialGroup:{},timestamps:()=>({})};
 const owner={device,width:1920,height:1080,url:new URL('https://fake.example/plan/'),host,manifest:m,gbuffer:{view:{},extent:{},defaultUniform:{},guideUniform:{}},own:(r,bytes)=>{owned.push({r,bytes});return r;},module:async()=>({}),safe:new Map(),materialGroup:()=>({})};
 owner.preparation=new WebGpuPreparation(device,{});
 return {owner,host,textures,pipelines,owned};
}
function fakeArtifacts(value){if(!value||typeof value!=='object')return;if(value.wgsl)value.wgslSha256=codeHash;for(const child of Object.values(value))fakeArtifacts(child);}
const selectedMetadata=structuredClone(m.gbuffer),programs=structuredClone(m.materialPrograms);fakeArtifacts(selectedMetadata);fakeArtifacts(programs);
try{
 for(const maxBytes of [32,52]){
  const {owner,host,textures,pipelines,owned}=mockOwner(maxBytes),g=await prepareSelectedGBuffer(owner,selectedMetadata,programs);owner.gbuffer=g;
  const full=maxBytes===52;
  assert.equal(g.rasterMode,full?'full':'auxiliary');assert.equal(textures.filter(t=>t.descriptor.format==='depth24plus').length,full?0:1);
  for(const p of pipelines){const count=p.fragment.targets.length;assert.ok(full?count===6:count===4||count===2);assert.equal(p.depthStencil.depthCompare,'less');assert.equal(p.depthStencil.depthWriteEnabled,true);}
  const mesh={name:'mesh',vertex:{},previousWorld:{},index:{},count:3};host.meshes=[mesh];host.instances={};host.ids={createView:()=>({kind:'primary-id'})};host.depth={createView:()=>({kind:'primary-depth'})};host.sceneAssets={materials:new Map([['material',{program:{definition:{id:programs[0].id}}}]])};
  const frame={instances:[{meshId:'mesh',materialId:'material',objectId:1}]},passes=[];
  const encoder={beginRenderPass:d=>{const calls=[],p={descriptor:d,calls,setPipeline(){},setBindGroup:(slot,b)=>calls.push({slot,b}),setVertexBuffer:(slot,b)=>calls.push({vertex:slot,b}),setIndexBuffer(){},drawIndexed:()=>calls.push({draw:true}),end(){}};passes.push(p);return p;}};
  encodeSceneGBufferRaster(host,owner,encoder,frame);
  assert.equal(passes.length,full?1:2);assert.equal(passes[0].descriptor.colorAttachments.length,full?6:4);
  assert.equal(passes[0].calls.filter(c=>c.draw).length,1);assert.ok(passes.every(p=>p.calls.some(c=>c.vertex===2&&c.b===mesh.previousWorld)));
  if(!full){assert.equal(passes[1].descriptor.colorAttachments.length,2);assert.equal(passes[1].descriptor.depthStencilAttachment.depthClearValue,1);assert.ok(passes[1].calls.some(c=>c.slot===3&&c.b.entries[0].resource.kind==='primary-id'));}
  const layer={metadata:{id:'selected'},surface:g,selected:new Set(),ids:{createView:()=>({kind:'selected-id'})},rasterDepth:{createView:()=>({kind:'selected-depth'})}};passes.length=0;
  encodeSceneGBufferRaster(host,owner,encoder,frame,null,layer);assert.equal(passes.length,full?1:2);assert.ok(passes.every(p=>!p.calls.some(c=>c.draw)));assert.equal(passes[0].descriptor.colorAttachments.at(-1).view.kind,'selected-id');
  if(!full){layer.selected.add(1);passes.length=0;encodeSceneGBufferRaster(host,owner,encoder,frame,null,layer);assert.ok(passes[1].calls.some(c=>c.slot===3&&c.b.entries[0].resource.kind==='selected-id'));}
  checks.push((full?'full52':'auxiliary32')+' physical MRT, private depth, prior-world stream, identity and Layer selection');
  owner.manifest={layers:[{id:'inherited',selection:{},depthArtifact:{...selectedMetadata.guidesArtifact,wgslSha256:codeHash}}]};await prepareLayers(owner);const inherited=owner.layers.get('inherited').surface;
  assert.notEqual(inherited.surfaceUv,g.surfaceUv);assert.notEqual(inherited.deformation,g.deformation);
  assert.equal(!!inherited.surfaceUvDepth,!full);assert.equal(inherited.deformationDepth,undefined);
  for(const {r} of owned)r.destroy();assert.ok(owned.every(({r})=>r.destroyed));checks.push((full?'full52':'auxiliary32')+' inherited Layer isolation and complete owned release');
 }
}finally{globalThis.fetch=previousFetch;}
console.log(JSON.stringify({passed:true,scope:'CPU metadata and fake-device production encoder; no GPU or performance claim',manifestPath,checks}));
