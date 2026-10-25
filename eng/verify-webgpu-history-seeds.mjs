// Actual production Owner/transaction code with a fake queue, not GPU mathematics.
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {resolve} from 'node:path';
import {webcrypto} from 'node:crypto';
import {WebGpuAuthoringRenderer} from '../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs';
import {WebGpuSceneResources,validateScenePacket} from '../src/Engine.Rendering.WebGpu/webgpu-scene.mjs';
globalThis.crypto??=webcrypto;
globalThis.GPUBufferUsage={MAP_READ:1,COPY_SRC:4,COPY_DST:8,INDEX:16,VERTEX:32,UNIFORM:64,STORAGE:128};
globalThis.GPUTextureUsage={COPY_SRC:1,COPY_DST:2,TEXTURE_BINDING:4,STORAGE_BINDING:8,RENDER_ATTACHMENT:16};
globalThis.GPUShaderStage={VERTEX:1,FRAGMENT:2,COMPUTE:4};globalThis.GPUMapMode={READ:1};
const [manifestPath,scenePath]=process.argv.slice(2);
if(!manifestPath||!scenePath)throw Error('Usage: node verify-webgpu-history-seeds.mjs <manifest> <scene-packet>');
const m=JSON.parse(await readFile(manifestPath,'utf8')),scene=await validateScenePacket(JSON.parse(await readFile(scenePath,'utf8'))),events=[],checks=[];
const host=new WebGpuAuthoringRenderer({}, {normalGuardReadbackBytes:0,authoringFrames:0,revision:0,frames:0});host.width=48;host.height=32;host.canvas={width:48,height:32};
const resource=d=>({descriptor:d,bytes:new Uint8Array(Number.isInteger(d.size)?d.size:0),destroyed:false,destroy(){this.destroyed=true;events.push('destroy:'+d.label);},createView(){return {texture:this};},async mapAsync(){events.push('map:'+d.label);},getMappedRange(){return this.bytes.buffer;},unmap(){}});
let fault=null,seedNumber=0,lastSubmit='',receiptNumber=0;
host.device={limits:{maxBufferSize:268435456,maxStorageBufferBindingSize:134217728,maxUniformBufferBindingSize:65536,maxComputeWorkgroupsPerDimension:65535,maxTextureDimension2D:8192,maxTextureArrayLayers:256,maxSampledTexturesPerShaderStage:16,maxColorAttachments:8,maxColorAttachmentBytesPerSample:52,maxVertexAttributes:16,maxBindGroups:4},pushErrorScope(){},async popErrorScope(){events.push('scope:'+lastSubmit);if(fault==='commit-scope'&&lastSubmit==='common-commit'){fault=null;return Error('injected commit scope');}if(fault==='post-scope'&&lastSubmit==='common-scene-and-post'){fault=null;return Error('injected post scope');}return null;},
 createBuffer(d){if(d.label?.endsWith('-reset-seed')&&fault==='allocation'&&++seedNumber===2)throw Error('injected allocation');return resource(d);},createTexture:resource,createSampler:d=>d,createBindGroup:d=>d,createBindGroupLayout:d=>d,createPipelineLayout:d=>d,
 createShaderModule:d=>({...d,getCompilationInfo:async()=>({messages:[]})}),createComputePipelineAsync:async d=>({descriptor:d,entryPoint:d.compute.entryPoint,getBindGroupLayout:()=>({})}),createRenderPipelineAsync:async d=>({descriptor:d,getBindGroupLayout:()=>({})}),
 createCommandEncoder(d={}){const actions=[];return {beginRenderPass(){return {setPipeline(){},setBindGroup(){},setVertexBuffer(){},setIndexBuffer(){},setViewport(){},setScissorRect(){},drawIndexed(){},draw(){},end(){}};},beginComputePass(desc={}){let group,pipeline;return {setPipeline:p=>pipeline=p,setBindGroup:(i,g)=>{if(i===0)group=g;},dispatchWorkgroups(){},end(){if(!group||desc.label?.startsWith('validate:')||desc.label==='current-device-depth')return;const bindings=pipeline.entryPoint==='gbufferLightingMain'?[0]:[2,4];for(const e of group.entries)if(bindings.includes(e.binding)&&e.resource.buffer)actions.push(()=>e.resource.buffer.bytes.fill(1));}};},copyBufferToBuffer(s,from,t,to,size){actions.push(()=>t.bytes.set(s.bytes.subarray(from,from+size),to));},finish(){return {actions,label:d.label};}};},
 queue:{writeTexture(){},writeBuffer(buffer,offset,data){if(buffer.descriptor.label?.endsWith('-reset-seed')&&fault==='write'&&++seedNumber===2)throw Error('injected write');buffer.bytes.set(new Uint8Array(data.buffer??data,data.byteOffset??0,data.byteLength),offset);},submit(commands){for(const c of commands){lastSubmit=c.label;events.push('submit:'+c.label);for(const action of c.actions)action();}},async onSubmittedWorkDone(){events.push('wait:'+lastSubmit);if(fault==='wait-after-receipt'){fault=null;throw Error('injected wait failure');}}}};
host.uniform=resource({size:208});host.instances=resource({size:128*160});for(const name of ['hdr','ids','depth'])host[name]=resource({size:0});host.forward={getBindGroupLayout:()=>({})};host.forwardVertex={buffers:[]};host.frameGroup={};host.materialGroup={};
const priorFetch=globalThis.fetch;globalThis.fetch=async url=>new Response(await readFile(fileURLToPath(url)),{status:200});
let owner,assets;
try{
 assets=new WebGpuSceneResources(host,scene);await assets.initialize();host.sceneAssets=assets;host.meshes=assets.meshes;host.instances=assets.instances;
 owner=await host.prepare(m,pathToFileURL(resolve(manifestPath)));host.authoring=owner;
 const realReceipt=owner.receiptValid.bind(owner);owner.receiptValid=async()=>{await realReceipt();if(++receiptNumber===2&&['receipt','wait-after-receipt'].includes(fault)){if(fault==='receipt')fault=null;throw Error('injected receipt');}};
 const bytes=()=>[...host.resourceBytes.values()].reduce((sum,n)=>sum+n,0),snapshot=()=>({bytes:bytes(),owned:host.owned.size,ownerBytes:owner.ownedBytes,frames:owner.frames,generation:owner.generation,pending:JSON.stringify(owner.pendingHistoryReset),history:JSON.stringify(host.inspectHistory()),fronts:[...owner.resources.values()].map(r=>[r,r.front,r.front.bytes.slice()]),motion:owner.motionPrevious});
 const same=s=>{assert.equal(bytes(),s.bytes);assert.equal(host.owned.size,s.owned);assert.equal(owner.ownedBytes,s.ownerBytes);assert.equal(owner.frames,s.frames);assert.equal(owner.generation,s.generation);assert.equal(JSON.stringify(owner.pendingHistoryReset),s.pending);assert.equal(JSON.stringify(host.inspectHistory()),s.history);assert.equal(owner.motionPrevious,s.motion);for(const [r,b,data]of s.fronts){assert.equal(r.front,b);assert.deepEqual(b.bytes,data);}assert.ok(owner.histories.every(h=>!h.initial));assert.equal(host.report.transactionOwnedBytes,owner.ownedBytes);assert.equal(host.busy,false);};
 const base=structuredClone(scene.scene.frame),draw=async()=>{receiptNumber=0;seedNumber=0;return host.drawOwned(owner,base,false);};
 assert.ok(owner.histories.every(h=>!h.initial));await draw();const normal=snapshot();assert.equal(host.report.transactionOwnedBytes,owner.ownedBytes);assert.ok(owner.histories.every(h=>!h.initial));assert.equal(events.filter(e=>e.startsWith('wait:common-commit')).length,1);assert.equal(events.filter(e=>e==='wait:common-scene-and-post').length,0);checks.push('cold and normal frames have no seed and only commit queue wait');
 const view=owner.histories.at(-1);view.definition.resetScope='View';
 for(const failure of ['allocation','write','receipt','post-scope','commit-scope','wait-after-receipt']){
  owner.requestHistoryReset('test-'+failure);const before=snapshot();fault=failure;await assert.rejects(draw(),/injected/);fault=null;same(before);
  await draw();assert.equal(owner.frames,before.frames+1);assert.equal(owner.generation,before.generation+1);assert.ok(owner.histories.every(h=>!h.initial));assert.equal(bytes(),before.bytes);assert.equal(host.report.transactionOwnedBytes,owner.ownedBytes);checks.push(failure+' keeps accepted History/Motion and pending reset; retry commits once and releases seeds');
 }
 owner.requestHistoryReset('view-only',true);const before=owner.histories.map(h=>({h,generation:h.generation,frames:h.frames}));await draw();for(const x of before){assert.equal(x.h.generation,x.generation+(x.h===view?1:0));assert.equal(x.h.frames,x.h===view?1:x.frames+1);}assert.equal(host.report.historyResetSeedBytes,0);assert.equal(host.report.transactionOwnedBytes,owner.ownedBytes);checks.push('View-only reset leaves Shared generations intact and retires seed');
 owner.requestHistoryReset('budget');const held=snapshot(),cap=owner.manifest.transactionOwnedByteBudget,allSeedBytes=owner.histories.reduce((sum,h)=>sum+h.bytes,0);owner.manifest.transactionOwnedByteBudget=bytes()+allSeedBytes-1;await assert.rejects(draw(),/OWNER_BUDGET/);owner.manifest.transactionOwnedByteBudget=cap;same(held);await draw();checks.push('aggregate tracked Scene plus reset seeds is rejected before allocation');
 assert.ok(events.some(e=>e.startsWith('destroy:')&&e.endsWith('-reset-seed')));assert.ok(host.report.historyResetSeedPeakBytes>0);
 await owner.dispose();await assets.dispose();assert.equal(host.owned.size,0);assert.equal(host.resourceBytes.size,0);checks.push('all owner and Scene resources released');
 console.log(JSON.stringify({passed:true,scope:'production JS transaction with fake queue and faults; no GPU execution or numeric equivalence claim',manifestPath,scenePath,checks}));
}finally{globalThis.fetch=priorFetch;}
