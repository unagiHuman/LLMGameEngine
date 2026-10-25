import assert from 'node:assert/strict';
import {webcrypto,createHash} from 'node:crypto';
import {mkdir,writeFile} from 'node:fs/promises';
import {resolve,dirname} from 'node:path';
import {GeometryTopologyRuntime,geometryTopologyBudget} from '../src/Engine.Rendering.WebGpu/webgpu-geometry-topology-runtime.mjs';
globalThis.crypto??=webcrypto;
globalThis.GPUBufferUsage={MAP_READ:1,COPY_SRC:4,COPY_DST:8,INDEX:16,VERTEX:32,UNIFORM:64,STORAGE:128};
globalThis.GPUShaderStage={COMPUTE:4};globalThis.GPUMapMode={READ:1};
const sha=value=>createHash('sha256').update(value).digest('hex'),utf8=value=>new TextEncoder().encode(value),H=character=>character.repeat(64);
const checks=[];async function check(name,action){await action();checks.push({name,passed:true});}
const args=process.argv.slice(2);
if(args.length!==0&&(args.length!==2||args[0]!=='--output'||!args[1]))throw Error('Usage: node verify-webgpu-geometry-topology-runtime.mjs [--output <report.json>]');
const output=args.length?resolve(args[1]):null;

class Buffer{
  constructor(descriptor){Object.assign(this,descriptor);this.bytes=new Uint8Array(this.size);this.mapState='unmapped';this.destroyCount=0;}
  async mapAsync(){this.mapState='mapped';}getMappedRange(){return this.bytes.buffer;}unmap(){this.mapState='unmapped';}destroy(){this.destroyCount++;}
}
class Device{
  limits={maxBufferSize:268435456,maxStorageBufferBindingSize:134217728,maxBindGroups:4,maxStorageBuffersPerShaderStage:8,maxUniformBuffersPerShaderStage:12,
    maxSampledTexturesPerShaderStage:16,maxSamplersPerShaderStage:16,maxComputeWorkgroupSizeX:256,maxComputeWorkgroupSizeY:256,maxComputeWorkgroupSizeZ:64,maxComputeInvocationsPerWorkgroup:256,maxComputeWorkgroupsPerDimension:65535};
  events=[];buffers=[];writes=[];failWrite=null;failReferenceMap=false;
  createBuffer(d){const b=new Buffer(d);this.buffers.push(b);if(this.failReferenceMap&&d.label?.includes('reference-read'))b.mapAsync=async()=>{throw Error('injected reference map');};return b;}
  createBindGroup(d){return d;}
  createCommandEncoder(descriptor={}){
    const device=this,actions=[];return {beginComputePass(d={}){let pipeline;const groups=new Map();device.events.push({type:'pass',label:d.label,descriptor:d,groups});return {
      setPipeline(p){pipeline=p;device.events.push({type:'pipeline',label:d.label,pipeline:p});},setBindGroup(i,g){groups.set(i,g);},
      dispatchWorkgroups(...dispatch){device.events.push({type:'dispatch',label:d.label,dispatch});if(pipeline.descriptor.compute.module.code.includes('reference-fixture')){
        const target=groups.get(1).entries[0].resource.buffer;actions.push(()=>{const data=new Float32Array(target.bytes.buffer);for(let i=0;i<data.length/4;i++)data.set([i%5,0,Math.floor(i/5),1],i*4);});
      }},end(){}};},copyBufferToBuffer(source,from,target,to,bytes){device.events.push({type:'copy',source,target,bytes});actions.push(()=>target.bytes.set(source.bytes.subarray(from,from+bytes),to));},finish(){return {actions,label:descriptor.label};}};
  }
  queue={writeBuffer:(buffer,offset,value)=>{if(this.failWrite&&buffer.label.includes(this.failWrite)){this.failWrite=null;throw Error('injected upload');}
    const bytes=new Uint8Array(value.buffer??value,value.byteOffset??0,value.byteLength);buffer.bytes.set(bytes,offset);this.writes.push({buffer,offset,bytes:bytes.slice()});},
    submit:commands=>commands.forEach(command=>command.actions.forEach(action=>action())),onSubmittedWorkDone:async()=>{this.events.push({type:'done'});}};
}
const binding=(binding,kind,group=0)=>({name:'binding'+group+'_'+binding,group,binding,kind,wgslType:kind==='uniform-buffer'?'vec4<u32>':'array<u32>',minBindingSize:0});
const mainBindings=paired=>[binding(2,'storage-buffer'),binding(3,'uniform-buffer'),...(paired?[binding(4,'storage-buffer')]:[]),binding(31,'uniform-buffer')];
const sampleBindings=[binding(2,'storage-buffer'),binding(5,'read-only-storage-buffer'),binding(31,'uniform-buffer')];
function fixture({paired=true,withCurrent=true,withPrevious=true,enabled=true}={}){
  const device=new Device(),files=new Map(),groupCalls=[];
  const producerProgram={schemaVersion:1,stage:'compute',entryPoint:'producer',outputNodeId:0,nodes:[{operation:'Native',name:'engineGeometryDistanceLodRecord',source:{file:'<é+>'}}],nativeFunctions:[]};
  const readerProgram=role=>({schemaVersion:1,stage:'compute',entryPoint:role,nodes:[{operation:'Constant',values:[.5,.5]},
    {operation:'Native',name:role==='previous'?'geometryMotionPreviousWorld':'oceanRenderedPositionWorld'},
    {operation:'Native',name:'oceanRenderedNormalBlend'}],nativeFunctions:[]});
  const producer={id:'producer',kind:'compute',updateMode:'EveryFrame',output:'vertices',input:'dummy',program:producerProgram,samples:{},...(paired?{computePair:{secondResource:'field'}}:{})};
  const consumers=[...(withCurrent?[{id:'current',kind:'compute',updateMode:'EveryFrame',input:'dummy',output:'current-output',program:readerProgram('current'),samples:{geometry:{resource:'vertices'}}}]:[]),
    ...(withPrevious?[{id:'previous',kind:'compute',updateMode:'EveryFrame',input:'dummy',output:'previous-output',program:readerProgram('previous'),samples:{geometry:{resource:'old-vertices'}}}]:[])];
  const geometry={meshId:'mesh',resource:'vertices',worldGrid:{width:5,height:5,objectId:7},bounds:{minimum:[-10,-10,-10],maximum:[10,10,10]}},histories=withPrevious?[{resource:'old-vertices',source:'vertices'}]:[];
  const plan={passes:[producer,...consumers],geometryInputs:[geometry],histories,materialInputs:[]};
  const programs=new Map(plan.passes.map(pass=>[pass.id,JSON.stringify(pass.program).replace('é','\\u00e9').replace('+','\\u002B')]));
  const canonical=JSON.stringify(plan).replace(JSON.stringify(producerProgram),programs.get('producer'));
  const distance={schemaVersion:1,recipe:'gdlod5',proofSha256:H('d'),gridWidth:5,gridHeight:5,stride:2,paired,nearDistance:1,transitionDistance:1,maximumDisplacementRadius:1,referenceNodeId:0};
  const proof={schemaVersion:1,recipe:'gtlod1',proofSha256:'',sourceDistanceProofSha256:distance.proofSha256,sourceIrSha256:sha(programs.get('producer')),
    selectedSourceSha256:sha('selected-slang'),referenceSourceSha256:sha('reference-slang'),gridWidth:5,gridHeight:5,paired,nearDistance:1,transitionDistance:1,maximumDisplacementRadius:1,referenceNodeId:0};
  proof.proofSha256=sha(['gtlod1',proof.sourceDistanceProofSha256,proof.sourceIrSha256,proof.selectedSourceSha256,proof.referenceSourceSha256,
    'selected-index-header4-sorted-unique-immutable-runtime-validation','csr16-stable-fine-slots'].join('\n'));
  const base={bindings:mainBindings(paired),sourceBindingAbi:'engine-webgpu-wgsl-v1:webgpu-resource-layout-v4:gdlod5:'+H('d'),geometryDistanceLod:distance};
  const product=(name,bindings,abi,sourceSha,proof,proofKind)=>{
    const code='// _engineGeometryTopology '+name,reflectionBytes=utf8(JSON.stringify({entryPoints:[{name:'authoredMain',stage:'compute',threadGroupSize:[8,8,1]}]}));
    const artifact={wgsl:name+'.wgsl',reflection:name+'.reflection.json',manifest:name+'.manifest.json',cacheKey:sha(name),wgslSha256:sha(code),sourceBindingAbi:abi,entryPoint:'authoredMain',stage:'compute',bindings,
      requiredLimits:{bindGroups:2,storageBuffersPerStage:bindings.filter(b=>b.kind.includes('storage')).length,uniformBuffersPerStage:bindings.filter(b=>b.kind==='uniform-buffer').length,
        sampledTexturesPerStage:0,samplersPerStage:0,workgroupX:8,workgroupY:8,workgroupZ:1}};
    files.set(artifact.wgsl,utf8(code));files.set(artifact.reflection,reflectionBytes);
    files.set(artifact.manifest,utf8(JSON.stringify({cacheKey:artifact.cacheKey,bindingAbi:abi,entryPoint:'authoredMain',stage:'compute',sourceSha256:sourceSha,wgslSha256:artifact.wgslSha256,
      reflectionSha256:sha(reflectionBytes),bindings,requiredLimits:artifact.requiredLimits,[proofKind]:proof})));return artifact;
  };
  const topologyAbi='engine-webgpu-wgsl-v1:webgpu-resource-layout-v4:gtlod1:'+proof.proofSha256;
  const selected=product('selected-fixture',[...base.bindings,binding(0,'read-only-storage-buffer',1)],topologyAbi+':selected',proof.selectedSourceSha256,proof,'geometryTopologyLod');
  const reference=product('reference-fixture',[binding(0,'storage-buffer',1)],topologyAbi+':reference',proof.referenceSourceSha256,proof,'geometryTopologyLod');
  const metadata=[{id:'producer',artifact:base,geometryTopologyLod:{proof,selected,reference}}];
  for(const consumer of consumers){
    const role=consumer.id,q={schemaVersion:1,recipe:'gtreader1',proofSha256:'',sourceTopologyProofSha256:proof.proofSha256,sourceIrSha256:sha(programs.get(role)),loweredSourceSha256:sha(role+'-slang'),
      gridWidth:5,gridHeight:5,role,positionNodeId:1,normalNodeId:role==='previous'?-1:2,parameterNodeId:0};
    q.proofSha256=sha(['gtreader1',q.sourceTopologyProofSha256,q.sourceIrSha256,q.role,'5','5','1',String(q.normalNodeId),'0',q.loweredSourceSha256].join('\n'));
    const artifact=product(role+'-fixture',[...sampleBindings,binding(0,'read-only-storage-buffer',1),binding(1,'read-only-storage-buffer',1)],
      'engine-webgpu-wgsl-v1:webgpu-resource-layout-v4:gtreader1:'+q.proofSha256,q.loweredSourceSha256,q,'geometryTopologyReader');
    metadata.push({id:consumer.id,artifact:{bindings:sampleBindings,sourceBindingAbi:'engine-webgpu-wgsl-v1:webgpu-resource-layout-v4'},
      geometryTopologyReaders:[{role,resource:role==='current'?'vertices':'old-vertices',sourceGeometryMeshId:'mesh',proof:q,artifact}]});
  }
  const manifest={plan,passes:metadata,planCanonicalJson:canonical,planSha256:sha(canonical),transactionOwnedByteBudget:268435456};
  const owner={manifest,plan,device,url:new URL('https://fixture.invalid/plan/authoring.manifest.json'),resources:new Map(),passes:new Map(),safe:new Map(),owned:new Set(),ownedBytes:0,disposed:false,
    temporal:{policies:new Map(),note(){owner.temporalNotes++;}},temporalNotes:0,frameHistoryReset:new Set(),host:{meshes:[],timestamps:()=>({}),sceneAssets:{meshDefinitions:new Map([['mesh',{fixedTopologyMotion:false}]])}},
    own(buffer,bytes){this.owned.add(buffer);this.ownedBytes+=bytes;return buffer;},buffer(name,size,usage,data){const b=this.own(device.createBuffer({label:name,size,usage:usage|GPUBufferUsage.COPY_SRC|GPUBufferUsage.COPY_DST}),size);if(data)device.queue.writeBuffer(b,0,data);return b;},
    release(buffer){if(!this.owned.delete(buffer))return;this.ownedBytes-=buffer.size;buffer.destroy();},async module(code,label){return {code,label};},
    current(id){const r=this.resources.get(id);if(!r)throw Error('unknown resource');return r.history?(this.frameHistoryReset.has(id)?r.initial||r.back:r.front):r.back;},
    binding(id){return {buffer:this.current(id),offset:0,size:this.resources.get(id).bytes};},
    group(pass,pipeline,bindings,upload){groupCalls.push({pass,pipeline,bindings,upload});return {pass,pipeline,entries:bindings};}};
  owner.framePreparationCache={bindGroup:(d,layout,entries)=>d.createBindGroup({layout,entries}),layout:(p,i)=>p.getBindGroupLayout(i)};
  owner.preparation={async fetchBytes(url){const bytes=files.get(url.pathname.split('/').at(-1));return bytes?{ok:true,bytes:bytes.buffer.slice(bytes.byteOffset,bytes.byteOffset+bytes.byteLength)}:{ok:false};},
    groupLayout:descriptor=>({descriptor}),pipelineLayout:descriptor=>({descriptor}),async computePipeline(descriptor){const layouts=new Map();return {descriptor,getBindGroupLayout(i){if(!layouts.has(i))layouts.set(i,{pipeline:this,index:i});return layouts.get(i);}};}};
  const resource=(id,bytes=800,history=false)=>{const r={id,width:10,height:5,channels:4,bytes,lifetime:'Retained',front:owner.buffer(id+'-front',bytes,GPUBufferUsage.STORAGE),back:owner.buffer(id+'-back',bytes,GPUBufferUsage.STORAGE),history,definition:{source:'vertices'}};owner.resources.set(id,r);return r;};
  resource('vertices');if(paired)resource('field');if(withPrevious)resource('old-vertices',800,true);consumers.forEach(c=>resource(c.output,256));
  owner.safe.set('mesh',{front:owner.buffer('safe-front',800,GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX),back:owner.buffer('safe-back',800,GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX)});
  owner.receipt=owner.buffer('receipt',16,GPUBufferUsage.STORAGE);
  owner.host.meshes.push({name:'mesh',vertexCount:25,previousWorld:owner.buffer('mesh-previous-world',400,GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX)});
  for(const definition of plan.passes){const pass={recipe:definition,metadata:metadata.find(m=>m.id===definition.id)};owner.passes.set(definition.id,pass);}
  const frame={uniform:Array(40).fill(0),instances:[{meshId:'mesh',objectId:7,values:Array.from({length:40},(_,i)=>i<16&&i%5===0?1:0)}]};frame.uniform.splice(32,3,1000,10,1000);
  const runtime=new GeometryTopologyRuntime(owner,{enabled});
  const dispose=()=>{owner.disposed=true;for(const b of owner.owned)b.destroy();owner.owned.clear();owner.ownedBytes=0;};
  return {owner,device,files,metadata,manifest,runtime,frame,groupCalls,dispose};
}
const entry=f=>f.runtime.entries.values().next().value;
const commandLabels=f=>f.device.events.filter(e=>e.type==='pass').map(e=>e.label);

await check('off-uses-no-compilation-reference-readback-or-private-allocation',async()=>{
  const f=fixture({enabled:false}),bytes=f.owner.ownedBytes;await f.runtime.initialize();assert.equal(f.owner.ownedBytes,bytes);assert.equal(f.runtime.inspect().startupReferenceReadbackBytes,0);assert.equal(f.device.events.length,0);
  f.runtime.begin(f.frame,null);assert.equal(f.runtime.compute(f.device.createCommandEncoder(),f.owner.passes.get('producer')),false);assert.equal(f.runtime.hasReader(f.owner.passes.get('previous')),false);assert.equal(f.runtime.drawMesh('mesh'),null);f.runtime.commit();assert.equal(f.runtime.inspect().reason,'disabled');f.dispose();
});
await check('startup-reference-is-read-once-and-both-temporary-buffers-retired',async()=>{
  const f=fixture(),base=f.owner.ownedBytes;await f.runtime.initialize();assert.equal(f.runtime.inspect().startupReferenceReadbackBytes,400);
  const temporary=f.device.buffers.filter(b=>b.label.includes('topology-reference'));assert.equal(temporary.length,2);assert.ok(temporary.every(b=>b.destroyCount===1&&!f.owner.owned.has(b)));
  assert.equal(f.owner.ownedBytes-base,geometryTopologyBudget(f.manifest,true).ownedBytes);assert.equal(f.runtime.inspect().normalReadbackBytes,0);f.dispose();
});
await check('canonical-IR-substring-preserves-CSharp-escaping',async()=>{
  const f=fixture();assert.ok(f.manifest.planCanonicalJson.includes('\\u00e9')&&f.manifest.planCanonicalJson.includes('\\u002B'));
  assert.notEqual(sha(JSON.stringify(f.owner.passes.get('producer').recipe.program)),f.metadata[0].geometryTopologyLod.proof.sourceIrSha256);await f.runtime.initialize();assert.equal(f.runtime.entries.size,1);f.dispose();
});
await check('initial-accepted-CSR-is-valid-full-fine-for-cold-History',async()=>{
  const f=fixture();await f.runtime.initialize();const e=entry(f),csr=e.acceptedPacket.csr;assert.equal(csr[2],25);assert.equal(csr[3],32);assert.ok(e.acceptedPacket.plan.cellFine.every(value=>value===1));
  assert.deepEqual(new Uint32Array(e.front.csr.bytes.buffer).slice(0,csr.length),csr);f.dispose();
});
await check('begin-plans-private-candidate-only-and-commit-publishes-counts',async()=>{
  const f=fixture();await f.runtime.initialize();const e=entry(f),front=e.front,held=front.csr.bytes.slice(),before=f.runtime.inspect();f.runtime.begin(f.frame,null);
  const draw=f.runtime.drawMesh('mesh');assert.ok(draw.vertexCount<25&&draw.count<96);assert.equal(draw.vertex,e.back.vertex);assert.equal(e.front,front);assert.deepEqual(front.csr.bytes,held);
  assert.equal(f.runtime.inspect().topologyUploads,before.topologyUploads);assert.equal(f.runtime.inspect().drawVertexCount,undefined);f.runtime.commit();assert.equal(e.front.vertex,draw.vertex);assert.equal(f.runtime.inspect().producers[0].drawIndexCount,draw.count);f.dispose();
});
await check('map-CSR-and-index-payloads-exactly-match-immutable-plan',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);const {record,packet}=f.runtime.pending.records[0],csr=packet.csr;
  assert.deepEqual(Array.from(packet.selected.slice(0,4)),[packet.counts.vertexCount,5,5,0]);assert.deepEqual(packet.selected.slice(4),packet.plan.activeSourceIds);
  assert.equal(csr[5],16);assert.equal(csr[6],33);assert.equal(csr[7],49);assert.equal(csr[9],csr.length);assert.equal(csr[10],1);assert.ok(csr.slice(11,16).every(value=>value===0));
  assert.deepEqual(csr.slice(16,csr[6]),packet.plan.cellOffsets);assert.deepEqual(csr.slice(csr[6],csr[7]),packet.plan.cellFine);assert.deepEqual(csr.slice(csr[7],csr[8]),packet.plan.cellTriangleIds);
  assert.deepEqual(csr.slice(csr[8]),packet.plan.sourceTriangles);assert.deepEqual(new Uint32Array(record.index.bytes.buffer).slice(0,packet.index.length),packet.index);
  for(let i=0;i<packet.selected.length-4;i++)assert.equal(packet.lookup[packet.selected[i+4]],i);f.runtime.rollback();f.dispose();
});
await check('validation-selected-resample-gather-order-and-logical-binding-sizes',async()=>{
  const f=fixture();await f.runtime.initialize();f.device.events.length=0;f.runtime.begin(f.frame,null);const e=f.device.createCommandEncoder();f.runtime.encodeValidation(e);assert.equal(f.runtime.compute(e,f.owner.passes.get('producer')),true);f.runtime.encodeGather(e);
  assert.deepEqual(commandLabels(f),['producer/topology-integer-guard','producer/topology-selected','producer/topology-resample','producer/topology-gather']);
  const state=f.runtime.pending.records[0],passes=f.device.events.filter(e=>e.type==='pass'),map=passes[1].groups.get(1).entries[0].resource;
  assert.equal(map.size,state.packet.selected.byteLength);assert.ok(map.size<map.buffer.size);assert.equal(passes[0].groups.get(0).entries.find(e=>e.binding===1).resource.size,state.packet.csr.byteLength);
  assert.equal(f.groupCalls.length,1);assert.equal(f.groupCalls[0].upload,true);assert.ok(f.groupCalls[0].bindings.every(b=>b.group===0));assert.equal(f.owner.temporalNotes,1);f.runtime.rollback();f.dispose();
});
await check('shader-integer-failure-latch-stops-scatter-and-gather',async()=>{
  const f=fixture();await f.runtime.initialize();const e=entry(f),validation=e.validationPipeline.descriptor.compute.module.code;
  assert.ok(validation.includes('atomicOr(&selected[3],1u)')&&validation.includes('atomicOr(&receipt.failed,1u)'));
  assert.ok(e.gatherPipeline.descriptor.compute.module.code.includes('selected[3]!=0u'));assert.ok(e.resamplePipeline.descriptor.compute.module.code.includes('selected[3]!=0u'));
  assert.ok(validation.includes('expected.x+4u')&&validation.includes('indices[t]')&&validation.includes('dense>=expected.x'));f.dispose();
});
await check('runtime-kernel-sentinels-use-storage-dependent-canonical-NaN-bits',async()=>{
  const f=fixture();await f.runtime.initialize();const e=entry(f),resample=e.resamplePipeline.descriptor.compute.module.code;
  assert.ok(resample.includes('bitcast<f32>(selected[3]|0x7fc00000u)'));
  assert.ok(resample.includes('geometry[id*2u]=nan')&&resample.includes('var n=vec3<f32>(invalid)'));
  for(const pipeline of [e.validationPipeline,e.resamplePipeline,e.gatherPipeline])assert.ok(!/bitcast<f32>\(\s*(?:0x7fc00000u|2143289344u)\s*\)/.test(pipeline.descriptor.compute.module.code));
  const bits=new Uint32Array([0|0x7fc00000]),value=new Float32Array(bits.buffer);assert.equal(bits[0],0x7fc00000);assert.ok(Number.isNaN(value[0]));f.dispose();
});
await check('reader-current-uses-candidate-CSR-and-previous-uses-accepted-History',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);const e=entry(f),compute=f.device.createCommandEncoder().beginComputePass();
  for(const id of ['current','previous']){const pass=f.owner.passes.get(id);assert.equal(f.runtime.hasReader(pass),true);assert.equal(f.runtime.bindReader(pass,compute),true);}
  const calls=f.groupCalls;assert.equal(calls.length,2);assert.ok(calls.every(c=>c.upload));const passes=f.device.events.filter(e=>e.type==='pass');
  const group=passes.at(-1).groups.get(1);assert.equal(group.entries[0].resource.buffer,e.front.csr);assert.equal(group.entries[0].resource.size,e.acceptedPacket.csr.byteLength);
  assert.equal(group.entries[1].resource.buffer,f.owner.resources.get('old-vertices').front);f.runtime.rollback();f.dispose();
});
await check('reset-reader-binds-private-seed-without-changing-accepted-topology',async()=>{
  const f=fixture();await f.runtime.initialize();const e=entry(f),front=e.front,seed=f.owner.buffer('reset-seed',800,GPUBufferUsage.STORAGE),history=f.owner.resources.get('old-vertices');history.initial=seed;f.owner.frameHistoryReset.add(history.id);
  f.runtime.begin(f.frame,{discontinuity:true});const c=f.device.createCommandEncoder().beginComputePass();f.runtime.bindReader(f.owner.passes.get('previous'),c);
  const group=f.device.events.filter(event=>event.type==='pass').at(-1).groups.get(1);assert.equal(group.entries[1].resource.buffer,seed);assert.equal(group.entries[0].resource.buffer,front.csr);assert.equal(e.front,front);f.runtime.rollback();f.dispose();
});
await check('same-camera-warm-spares-skip-plan-and-packet-uploads',async()=>{
  const f=fixture();await f.runtime.initialize();for(let i=0;i<3;i++){f.runtime.begin(f.frame,null);f.runtime.commit();}
  const before=f.runtime.inspect(),writes=f.device.writes.length;f.runtime.begin(f.frame,null);assert.equal(f.device.writes.length,writes);f.runtime.commit();const after=f.runtime.inspect();
  assert.equal(after.topologyPlanBuilds,1);assert.equal(after.topologyPlanReuses,before.topologyPlanReuses+1);assert.equal(after.topologyUploads,before.topologyUploads);f.dispose();
});
await check('wave-Uniform-reuses-and-View-change-reclassifies-topology-key',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);const packet=f.runtime.pending.records[0].packet;f.runtime.commit();f.owner.passes.get('producer').uniforms={clock:[42]};
  f.runtime.begin(f.frame,null);assert.equal(f.runtime.pending.records[0].packet,packet);assert.equal(f.runtime.pending.stats.topologyPlanReuses,1);f.runtime.commit();
  // Projection mode is a View key member even if the selected topology is unchanged.
  f.frame.uniform[39]=1;f.runtime.begin(f.frame,null);assert.equal(f.runtime.pending.stats.topologyPlanBuilds,1);assert.equal(f.runtime.pending.stats.topologyPlanReuses,0);assert.deepEqual(f.runtime.pending.records[0].packet.counts,packet.counts);f.runtime.rollback();f.dispose();
});
await check('camera-and-protection-change-refresh-current-topology',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);f.runtime.commit();f.frame.uniform.splice(32,3,2,0,2);f.runtime.begin(f.frame,null);
  const state=f.runtime.pending.records[0];assert.equal(state.packet.counts.vertexCount,25);assert.equal(state.packet.counts.indexCount,96);assert.ok(state.packet.plan.protectedCells.some(Boolean));assert.equal(f.runtime.pending.stats.topologyPlanBuilds,1);f.runtime.rollback();f.dispose();
});
await check('failed-frame-keeps-accepted-table-and-counts-and-invalidates-written-spare-key',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);f.runtime.commit();const e=entry(f),front=e.front,before=f.runtime.inspect(),bytes=front.csr.bytes.slice();
  f.runtime.begin(f.frame,null);const back=e.back;f.runtime.rollback();assert.equal(e.front,front);assert.deepEqual(front.csr.bytes,bytes);assert.equal(back.key,null);assert.deepEqual(f.runtime.inspect(),before);
  const writes=f.device.writes.length;f.runtime.begin(f.frame,null);assert.ok(f.device.writes.length>writes);assert.equal(f.runtime.pending.stats.topologyPlanReuses,1);f.runtime.commit();assert.equal(f.runtime.inspect().frames,before.frames+1);f.dispose();
});
await check('partial-upload-failure-never-publishes-or-poisons-cached-retry',async()=>{
  const f=fixture();await f.runtime.initialize();const e=entry(f),front=e.front,before=f.runtime.inspect();f.device.failWrite='topology-candidate-csr';assert.throws(()=>f.runtime.begin(f.frame,null),/injected upload/);
  assert.equal(f.runtime.pending,null);assert.equal(e.back.key,null);assert.equal(e.front,front);assert.deepEqual(f.runtime.inspect(),before);f.runtime.begin(f.frame,null);assert.ok(f.runtime.pending.stats.topologyUploads>=4);f.runtime.commit();f.dispose();
});
await check('commit-never-queries-already-swapped-source-or-History',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);const state=f.runtime.pending.records[0],draw=f.runtime.drawMesh('mesh');f.owner.current=()=>{throw Error('commit requeried');};
  f.owner.resources.get=()=>{throw Error('commit looked up');};f.runtime.commit();assert.equal(entry(f).front,state.record);assert.equal(f.runtime.inspect().producers[0].drawIndexCount,draw.count);f.dispose();
});
for(const [name,mutate]of [
  ['missing-reader',f=>{delete f.metadata.find(m=>m.id==='current').geometryTopologyReaders;}],
  ['raw-geometry-Material',f=>{f.owner.plan.materialInputs.push({resource:'vertices'});}],
  ['CPU-deformation',f=>{f.owner.host.sceneAssets.meshDefinitions.get('mesh').fixedTopologyMotion=true;}],
  ['consumer-temporal',f=>{f.owner.temporal.policies.set('current',{});}],
  ['consumer-screen-tiles',f=>{f.owner.passes.get('current').screenTiles={};}],
  ['missing-WorldGrid',f=>{delete f.owner.plan.geometryInputs[0].worldGrid;}]
])await check('unsupported-falls-back-as-whole-source/'+name,async()=>{
  const f=fixture();mutate(f);const bytes=f.owner.ownedBytes;await f.runtime.initialize();assert.equal(f.runtime.entries.size,0);assert.equal(f.runtime.readers.size,0);assert.equal(f.owner.ownedBytes,bytes);assert.equal(f.runtime.inspect().applied,false);f.dispose();
});
for(const [name,mutate,pattern]of [
  ['producer-proof-digest',f=>{f.metadata[0].geometryTopologyLod.proof.proofSha256=H('a');},/artifact ABI|proof digest/],
  ['source-IR',f=>{f.metadata[0].geometryTopologyLod.proof.sourceIrSha256=H('a');},/IR fingerprint/],
  ['group1-extra',f=>{f.metadata[0].geometryTopologyLod.selected.bindings.push(binding(9,'storage-buffer',1));},/private bindings/],
  ['wrong-shape',f=>{f.metadata[0].geometryTopologyLod.proof.gridWidth=6;},/distance proof link/],
  ['WGSL-bytes',f=>{f.files.set(f.metadata[0].geometryTopologyLod.selected.wgsl,utf8('changed'));},/digest\/manifest/],
  ['manifest-source-SHA',f=>{const key=f.metadata[0].geometryTopologyLod.selected.manifest,m=JSON.parse(new TextDecoder().decode(f.files.get(key)));m.sourceSha256=H('a');f.files.set(key,utf8(JSON.stringify(m)));},/digest\/manifest/],
  ['manifest-missing-proof',f=>{const key=f.metadata[0].geometryTopologyLod.selected.manifest,m=JSON.parse(new TextDecoder().decode(f.files.get(key)));delete m.geometryTopologyLod;f.files.set(key,utf8(JSON.stringify(m)));},/digest\/manifest/],
  ['canonical-corrupt',f=>{f.manifest.planCanonicalJson+=' ';},/Plan digest/],
  ['private-limit',f=>{f.device.limits.maxStorageBuffersPerShaderStage=1;},/Device limit/]
])await check('malformed-present-rejected/'+name,async()=>{const f=fixture();mutate(f);await assert.rejects(f.runtime.initialize(),pattern);f.dispose();});
await check('reference-map-failure-retires-inflight-temporary-resources',async()=>{
  const f=fixture();f.device.failReferenceMap=true;await assert.rejects(f.runtime.initialize(),/injected reference map/);assert.ok(f.device.buffers.filter(b=>b.label.includes('topology-reference')).every(b=>b.destroyCount===1&&!f.owner.owned.has(b)));f.dispose();
});
await check('unpaired-producer-binds-no-field-and-uses-same-safe-compact-contract',async()=>{
  const f=fixture({paired:false});await f.runtime.initialize();f.runtime.begin(f.frame,null);const e=f.device.createCommandEncoder();f.runtime.compute(e,f.owner.passes.get('producer'));
  const pass=f.device.events.filter(event=>event.label==='producer/topology-resample'&&event.type==='pass').at(-1);assert.equal(pass.groups.get(0).entries.length,4);f.runtime.rollback();f.dispose();
});
await check('disposal-destroys-all-original-owned-private-and-source-allocations-once',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);f.runtime.commit();f.dispose();assert.equal(f.owner.owned.size,0);assert.equal(f.owner.ownedBytes,0);assert.ok(f.device.buffers.every(buffer=>buffer.destroyCount===1));assert.throws(()=>f.runtime.begin(f.frame,null),/lifecycle/);
});
await check('runtime-dispose-clears-CPU-references-and-inspection-without-destroying-Owner-GPU-buffers',async()=>{
  const f=fixture();await f.runtime.initialize();f.runtime.begin(f.frame,null);const owned=[...f.owner.owned],bytes=f.owner.ownedBytes;
  f.runtime.dispose();f.runtime.dispose();assert.equal(f.runtime.pending,null);assert.equal(f.runtime.entries.size,0);assert.equal(f.runtime.readers.size,0);
  assert.equal(f.owner.ownedBytes,bytes);assert.equal(f.owner.owned.size,owned.length);assert.ok(owned.every(buffer=>buffer.destroyCount===0));
  const state=f.runtime.inspect();assert.equal(state.disposed,true);assert.equal(state.reason,'disposed');assert.equal(state.applied,false);assert.equal(state.frames,0);assert.equal(state.ownedBytes,0);
  assert.equal(state.startupReferenceReadbackBytes,0);assert.equal(state.topologyPlanBuilds,0);assert.deepEqual(state.producers,[]);assert.deepEqual(state.exclusions,[]);
  assert.equal(f.runtime.hasReader(f.owner.passes.get('previous')),false);assert.equal(f.runtime.drawMesh('mesh'),null);assert.throws(()=>f.runtime.begin(f.frame,null),/lifecycle/);await assert.rejects(f.runtime.initialize(),/lifecycle/);
  f.dispose();assert.ok(f.device.buffers.every(buffer=>buffer.destroyCount===1));
});
await check('fresh-owner-and-shape-have-separate-reference-and-accepted-table-identity',async()=>{
  const a=fixture(),b=fixture();await a.runtime.initialize();await b.runtime.initialize();assert.notEqual(entry(a).referencePositions,entry(b).referencePositions);assert.notEqual(entry(a).front.csr,entry(b).front.csr);a.dispose();b.dispose();
});
await check('bounded-budget-and-setting-validation',async()=>{
  const f=fixture(),off=geometryTopologyBudget(f.manifest,false),on=geometryTopologyBudget(f.manifest,true);assert.equal(off.ownedBytes,0);assert.equal(on.startupBytes,800);assert.equal(on.peakOwnedBytes,on.ownedBytes+800);
  assert.throws(()=>geometryTopologyBudget(f.manifest,1),/enabled/);assert.throws(()=>new GeometryTopologyRuntime(f.owner,{enabled:1}),/setting/);
  const invalid=structuredClone(f.manifest);invalid.passes[0].geometryTopologyLod.proof.gridHeight=Infinity;assert.throws(()=>geometryTopologyBudget(invalid,true),/dimensions/);f.dispose();
});
assert.equal(new Set(checks.map(value=>value.name)).size,checks.length);
const report={status:'passed',scope:'CPU-only actual runtime with fake Device/queue and immutable metadata fixtures; actual planner packet/identity/invalidation/failure protocols. WGSL execution, GPU safety, quality and speed are not certified.',checkCount:checks.length,passedCount:checks.length,checks};
const json=JSON.stringify(report,null,2);if(output){await mkdir(dirname(output),{recursive:true});await writeFile(output,json+'\n');}console.log(json);
