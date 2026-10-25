// Actual production planner/encoder with a deterministic fake device. No browser/GPU/build.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {planLayerRasterReuse,encodeLayerRasterSnapshot,validateLayerRasterProjection} from '../src/Engine.Rendering.WebGpu/webgpu-layer-raster-reuse.mjs';
import {createLayerRasterProjectionFixture,rehashLayerRasterProjectionFixture,fixtureSha256} from '../tests/Engine.Rendering.WebGpu.Fixtures/layer-raster-reuse-proof-fixture.mjs';
import {encodeSceneGBufferRaster} from '../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs';
import {encodeLayerDepth} from '../src/Engine.Rendering.WebGpu/webgpu-layers.mjs';
import {passTimestamps} from '../src/Engine.Rendering.WebGpu/webgpu-measurement.mjs';

const args=process.argv.slice(2);if(args.length!==2||args[0]!=='--output')throw Error('Use --output <new report.json>');
const output=path.resolve(args[1]);if(fs.existsSync(output))throw Error('Use a new report');
globalThis.GPUTextureUsage={COPY_SRC:1,COPY_DST:2,TEXTURE_BINDING:4,STORAGE_BINDING:8,RENDER_ATTACHMENT:16};
const checks=[],check=(name,passed,detail)=>{checks.push({name,passed:!!passed,...(detail===undefined?{}:{detail})});assert.ok(passed,name);};
const half={schemaVersion:2,id:'surface-standard-half',attachments:[
 {id:'base-metal',format:'RGBA16_SFLOAT',channels:['BaseColorR','BaseColorG','BaseColorB','Metallic'],clear:[0,0,0,0]},
 {id:'normal-rough',format:'RGBA16_SFLOAT',channels:['NormalX','NormalY','NormalZ','Roughness'],clear:[0,0,0,0]},
 {id:'emission-coverage',format:'RGBA16_SFLOAT',channels:['EmissionR','EmissionG','EmissionB','Coverage'],clear:[0,0,0,0]}],
 objectIdLocation:3,objectIdFormat:'R32_UINT',objectIdClear:0,depthMeaning:'device-depth-zero-to-one',depthClear:1};
const sourceFile=new URL('../src/Engine.Rendering.WebGpu/webgpu-layer-raster-reuse.mjs',import.meta.url);
const report={schemaVersion:1,status:'failed',scope:'Production planner, raster encoder and Layer depth encoder with deterministic fake resources. Structural order/usage/state checks only; exact pixels, transactions and performance require separate real GPU/Native reports.',
 sourceSha256:createHash('sha256').update(fs.readFileSync(sourceFile)).digest('hex'),checks};
const artifact=(layout,family='engine-opaque-surface-v2')=>({sourceBindingAbi:'engine-webgpu-gbuffer-raster-v1:'+layout+':'+family,wgslSha256:createHash('sha256').update('explicit-fixture/'+layout+'/'+family).digest('hex'),
 bindings:[{group:0,binding:0,kind:'uniform-buffer',minBindingSize:208,wgslType:'Frame'}],fragmentOutputs:[0,1,2].map(location=>({location,format:'float32x4'})).concat({location:3,format:'uint32'})});
function fixture(mode='full'){
 const log=[],groups=[],width=11,height=7,texture=(name,format='rgba16float',usage=GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_SRC|GPUTextureUsage.COPY_DST)=>({name,width,height,format,usage,createView(){return {texture:this};}});
 const pipeline=name=>({name,getBindGroupLayout:slot=>({name,slot})}),program=name=>({pipeline:pipeline(name),layout:{},bindings:[]});
 const vertex={name:'vertex'},indices={name:'index'},previousWorld={name:'previous-world'},instances={name:'instances'};
 const device={createBindGroup:descriptor=>{groups.push(descriptor);return descriptor;}};
 const host={device,meshes:[{name:'triangle',vertex,index:indices,previousWorld,count:6}],instances,frameGroup:{},materialGroup:{},forward:pipeline('fallback'),
  ids:texture('primary-id','r32uint'),depth:texture('primary-depth','depth24plus'),sceneAssets:{materials:new Map([['plain',{}],['known',{program:{definition:{id:'known'}},group:{}}]])},timestamps:()=>({})};
 const primaryLayout=structuredClone(half);if(mode!=='base'){primaryLayout.schemaVersion=4;primaryLayout.id='surface-standard-half-uv-deformation';primaryLayout.attachments.push(
  {id:'surface-uv',format:'RG32_SFLOAT',channels:['SurfaceUvX','SurfaceUvY','Zero','Zero'],clear:[0,0,0,0]},
  {id:'deformation',format:'RGBA32_SFLOAT',channels:['PreviousWorldX','PreviousWorldY','PreviousWorldZ','DeformationValid'],clear:[0,0,0,0]});primaryLayout.objectIdLocation=5;}
 const primaryMeta={layout:primaryLayout,layoutSha256:'primary-layout',defaultArtifact:artifact('primary-layout'),vertexArtifact:{wgslSha256:'a'.repeat(64)},defaultFullArtifact:mode==='base'?undefined:{wgslSha256:'f'.repeat(64)}};
 const layerMeta={layout:structuredClone(half),layoutSha256:'layer-layout',defaultArtifact:artifact('layer-layout'),vertexArtifact:{wgslSha256:'b'.repeat(64)}};
 const surface={metadata:layerMeta,rasterMode:'base',planes:[0,1,2].map(i=>texture('layer-plane'+i)),default:program('layer'),view:{},extent:{},guideUniform:{},defaultUniform:{}};
 const layer={rasterProjectionValidated:true,metadata:{id:'layer',gbuffer:layerMeta,selection:{mode:'Exclude',objectIds:[3]},materialPrograms:[{id:'known',artifact:artifact('layer-layout','engine-material-field-surface-v7')}],
  depthResource:'layer-depth',depthArtifact:{bindings:[]}},selection:{mode:'Exclude',objectIds:[3]},surface,ids:texture('layer-id','r32uint'),rasterDepth:texture('layer-depth','depth24plus'),copiedDepth:texture('copied-depth','r32float'),depthPipeline:pipeline('depth')};
 const gbuffer={metadata:primaryMeta,rasterMode:mode,planes:[0,1,2].map(i=>texture('primary-plane'+i)),default:program('primary'),view:{},extent:{},defaultUniform:{}};
 if(mode!=='base'){primaryMeta.surfaceUvResourceId='uv';primaryMeta.deformationResourceId='deformation';gbuffer.surfaceUv=texture('uv','rg32float');gbuffer.deformation=texture('deformation','rgba32float');
  gbuffer.surfaceUvDepth=texture('uv-depth','depth24plus');gbuffer.deformationDepth=texture('previous-depth','depth24plus');gbuffer.default.surfaceUv=program('aux');gbuffer.default.deformation=program('deformation');}
 const material=program('material');if(mode!=='base'){material.surfaceUv=program('material-aux');material.deformation=program('material-deformation');}
 const owner={width,height,device,host,gbuffer,layers:new Map([['layer',layer]]),safe:new Map(),materialPrograms:new Map([['known',material]]),materialGroup:()=>({}),
  manifest:{planSha256:'c'.repeat(64),gbuffer:primaryMeta,materialPrograms:[{id:'known',fragmentSha256:'d'.repeat(64),vertexSha256:'e'.repeat(64),artifact:artifact('primary-layout','engine-material-field-surface-v7')}]},resources:new Map([['layer-depth',{width,height}]]),current:()=>({}),sizeUniform:{},builtins:{copyDepth:pipeline('copy-depth')}};
 surface.materialPrograms=new Map([['known',program('layer-material')]]);
 const frame={instances:[{objectId:1,meshId:'triangle',materialId:'plain'},{objectId:2,meshId:'triangle',materialId:'known'},{objectId:3,meshId:'triangle',materialId:'plain'}]};
 const encoder={beginRenderPass(descriptor){const entry={type:'raster',descriptor,draws:[],vertices:[]};log.push(entry);let instance=0;return{
  setPipeline(){},setBindGroup(){},setVertexBuffer(slot,buffer,offset=0){entry.vertices.push({slot,buffer});if(slot===1)instance=offset/160;},setIndexBuffer(){},drawIndexed(){entry.draws.push(frame.instances[instance].objectId);},end(){}};},
  copyTextureToTexture(source,destination,extent){assert(source.texture.usage&GPUTextureUsage.COPY_SRC);assert(destination.texture.usage&GPUTextureUsage.COPY_DST);
   assert.equal(source.texture.format,destination.texture.format);assert.deepEqual(extent,[width,height,1]);log.push({type:'copy',source:source.texture.name,destination:destination.texture.name,extent});},
  beginComputePass(descriptor){log.push({type:'compute',descriptor});return{setPipeline(){},setBindGroup(){},dispatchWorkgroups(){},end(){}};}};
 return{owner,host,frame,layer,encoder,log,groups};
}
const state=({owner,frame,layer})=>JSON.stringify({frame,manifest:owner.manifest,primary:owner.gbuffer?.metadata,layer:layer.metadata,selection:layer.selection});
try{
 for(const enabled of [undefined,false]){const f=fixture(),s=state(f),reuse=planLayerRasterReuse(f.owner,f.frame,enabled);check('default-disabled-'+String(enabled),!reuse.applied&&reuse.reason==='disabled'&&!reuse.enabled&&state(f)===s);}
 for(const enabled of [null,0,1,'true',{},[]]){assert.throws(()=>planLayerRasterReuse(fixture().owner,fixture().frame,enabled),/WEBGPU_LAYER_RASTER_REUSE_SETTINGS/);check('invalid-option-'+JSON.stringify(enabled),true);}
 for(const mode of ['base','full']){
  const f=fixture(mode),before=state(f),reuse=planLayerRasterReuse(f.owner,f.frame,true);
  check(mode+'/prefix-planner',reuse.applied&&reuse.reason==='same-view-prefix'&&JSON.stringify([...reuse.selected])==='[1,2]'&&JSON.stringify([...reuse.remaining])==='[3]');
  check(mode+'/correct-cost-observation',reuse.observation.avoidedDrawCandidates===2&&reuse.observation.prefixInstances===2&&reuse.observation.suffixInstances===1&&reuse.observation.copiedBytes===11*7*28);
  encodeSceneGBufferRaster(f.host,f.owner,f.encoder,f.frame,null,null,null,{selected:reuse.selected,label:'prefix'});
  encodeLayerRasterSnapshot(f.owner,f.encoder,reuse);
  encodeLayerDepth(f.owner,f.encoder,{...reuse.layer,rasterDepth:f.host.depth});
  encodeSceneGBufferRaster(f.host,f.owner,f.encoder,f.frame,null,null,null,{selected:reuse.remaining,load:true,label:'suffix'});
  const rasters=f.log.filter(x=>x.type==='raster'),copies=f.log.filter(x=>x.type==='copy');
  check(mode+'/exact-prefix-suffix-draw-order',rasters.length===2&&JSON.stringify(rasters[0].draws)==='[1,2]'&&JSON.stringify(rasters[1].draws)==='[3]');
  check(mode+'/prefix-clear-suffix-load-retains-depth-ties',rasters[0].descriptor.depthStencilAttachment.depthLoadOp==='clear'&&rasters[0].descriptor.depthStencilAttachment.depthClearValue===1
    &&rasters[1].descriptor.depthStencilAttachment.depthLoadOp==='load'&&!Object.hasOwn(rasters[1].descriptor.depthStencilAttachment,'depthClearValue')
    &&rasters[0].descriptor.colorAttachments.every(x=>x.loadOp==='clear')&&rasters[1].descriptor.colorAttachments.every(x=>x.loadOp==='load'&&!Object.hasOwn(x,'clearValue')));
  check(mode+'/snapshot-before-overlay',f.log.indexOf(copies[0])>f.log.indexOf(rasters[0])&&f.log.indexOf(copies[3])<f.log.indexOf(rasters[1])&&copies.length===4);
  check(mode+'/copy-matching-three-Half-plus-ID',JSON.stringify(copies.map(x=>[x.source,x.destination]))===JSON.stringify([0,1,2].map(i=>['primary-plane'+i,'layer-plane'+i]).concat([['primary-id','layer-id']])));
  check(mode+'/layer-depth-reads-prefix-primary-depth',f.groups.some(g=>g.entries.some(e=>e.binding===5&&e.resource.texture===f.host.depth)));
  check(mode+'/same-primary-attachments-used-for-overlay',rasters[0].descriptor.colorAttachments.every((x,i)=>x.view.texture===rasters[1].descriptor.colorAttachments[i].view.texture));
  check(mode+'/metadata-frame-and-material-values-unchanged',state(f)===before);
  if(mode==='full')check('full52/UV-and-priorWorld-unmodified-and-full-precision',rasters[0].descriptor.colorAttachments.length===6
    &&rasters.every(r=>r.descriptor.colorAttachments[3].view.texture.format==='rg32float'&&r.descriptor.colorAttachments[4].view.texture.format==='rgba32float'
      &&r.vertices.some(v=>v.slot===2&&v.buffer===f.host.meshes[0].previousWorld)));
 }
 const fallbacks=[
  ['primary-auxiliary','primary-raster-mode',f=>f.owner.gbuffer.rasterMode='auxiliary'],['primary-legacy-split','primary-raster-mode',f=>f.owner.gbuffer.rasterMode='split'],
  ['no-primary','primary-raster-mode',f=>f.owner.gbuffer=null],['zero-layers','layer-count',f=>f.owner.layers.clear()],['two-layers','layer-count',f=>f.owner.layers.set('other',f.layer)],
  ['unvalidated-projection','projection-unavailable',f=>f.layer.rasterProjectionValidated=false],
  ['layer-UV','layer-layout',f=>f.layer.surface.metadata.surfaceUvResourceId='uv'],['layer-deformation','layer-layout',f=>f.layer.surface.metadata.deformationResourceId='prior'],
  ['layer-non-base','layer-layout',f=>f.layer.surface.rasterMode='full'],['layer-four-planes','layer-layout',f=>f.layer.surface.planes.push(f.owner.gbuffer.surfaceUv)],
  ['layout-channels','layer-layout',f=>f.layer.surface.metadata.layout.attachments[0].channels[0]='Other'],['layout-format','layer-layout',f=>f.layer.surface.metadata.layout.attachments[0].format='RGBA32_SFLOAT'],
  ['depth-meaning','layer-layout',f=>f.layer.surface.metadata.layout.depthMeaning='view-depth'],['depth-clear','layer-layout',f=>f.layer.surface.metadata.layout.depthClear=0],
  ['ID-format','layer-layout',f=>f.layer.surface.metadata.layout.objectIdFormat='R32_SFLOAT'],['ID-clear','layer-layout',f=>f.layer.surface.metadata.layout.objectIdClear=1],
  ['unknown-default-family','default-program',f=>f.owner.gbuffer.metadata.defaultArtifact.sourceBindingAbi='engine-webgpu-gbuffer-raster-v1:primary-layout:user-native'],
  ['default-reflection-binding','default-program',f=>f.layer.surface.metadata.defaultArtifact.bindings[0].minBindingSize=224],
  ['default-output','default-program',f=>f.layer.surface.metadata.defaultArtifact.fragmentOutputs[0].format='float32x3'],
  ['unknown-material-family','material-program',f=>f.owner.manifest.materialPrograms[0].artifact.sourceBindingAbi='engine-webgpu-gbuffer-raster-v1:primary-layout:unknown'],
  ['material-reflection-binding','material-program',f=>f.layer.metadata.materialPrograms[0].artifact.bindings[0].kind='storage-buffer'],
  ['material-output','material-program',f=>f.layer.metadata.materialPrograms[0].artifact.fragmentOutputs.pop()],
  ['non-prefix','selection-not-prefix',f=>f.layer.selection={mode:'Include',objectIds:[1,3]}],['empty','empty-prefix',f=>f.layer.selection={mode:'Include',objectIds:[]}]
 ];
 for(const [name,reason,mutate] of fallbacks){const f=fixture();mutate(f);const before=state(f),reuse=planLayerRasterReuse(f.owner,f.frame,true);check(name+'/conservative-fallback',!reuse.applied&&reuse.reason===reason&&state(f)===before);}
 const all=fixture();all.layer.selection={mode:'Exclude',objectIds:[]};const full=planLayerRasterReuse(all.owner,all.frame,true);check('all-selected-prefix-reuse',full.applied&&full.selected.size===3&&full.remaining.size===0);
 const reordered=fixture();reordered.frame.instances=[reordered.frame.instances[1],reordered.frame.instances[0],reordered.frame.instances[2]];check('prefix-order-preserves-actual-instance-order',JSON.stringify([...planLayerRasterReuse(reordered.owner,reordered.frame,true).selected])==='[2,1]');
 assert.throws(()=>encodeLayerRasterSnapshot(fixture().owner,fixture().encoder,{applied:false}),/WEBGPU_LAYER_RASTER_REUSE_PLAN/);check('unapplied-snapshot-rejected',true);
 const legacy=fixture();encodeSceneGBufferRaster(legacy.host,legacy.owner,legacy.encoder,legacy.frame);check('legacy-six-argument-main-encoder-compatible',JSON.stringify(legacy.log[0].draws)==='[1,2,3]'&&legacy.log[0].descriptor.label==='common-gbuffer');
 for(const explicitNull of[false,true]){
  const f=fixture(),reuse=planLayerRasterReuse(f.owner,f.frame,true);f.host.timestamps=()=>{throw Error('Normal Draw requested timestamps');};
  if(explicitNull)encodeLayerRasterSnapshot(f.owner,f.encoder,reuse,null);else encodeLayerRasterSnapshot(f.owner,f.encoder,reuse);
  check('normal-snapshot-'+(explicitNull?'explicit-null':'default')+'-four-copies-zero-extra-compute',f.log.length===4&&f.log.every(x=>x.type==='copy'));
 }
 const measured=fixture(),reuseMeasured=planLayerRasterReuse(measured.owner,measured.frame,true),beforeMeasured=state(measured),measurement={index:0,count:4096,passes:[],query:{name:'diagnostic-query'}};
 measured.host.timestamps=(t,label,category)=>passTimestamps(t,label,category);
 const originalBegin=measured.encoder.beginComputePass.bind(measured.encoder);let markerCommands=0;
 measured.encoder.beginComputePass=descriptor=>{const p=originalBegin(descriptor);return{setPipeline(){markerCommands++;},setBindGroup(){markerCommands++;},dispatchWorkgroups(){markerCommands++;},end:p.end};};
 encodeLayerRasterSnapshot(measured.owner,measured.encoder,reuseMeasured,measurement);
 const markerPasses=measured.log.filter(x=>x.type==='compute'),markerCopies=measured.log.filter(x=>x.type==='copy');
 check('measurement-snapshot-one-logical-pair-two-query-indices',measurement.index===2&&measurement.passes.length===1&&measurement.passes[0].key==='layer-snapshot/layer-gbuffer-snapshot#0'&&measurement.passes[0].index===0);
 check('measurement-markers-strictly-bracket-all-four-copies',measured.log.length===6&&measured.log[0]===markerPasses[0]&&measured.log[5]===markerPasses[1]&&measured.log.slice(1,5).every(x=>x.type==='copy'));
 check('measurement-start-marker-only-beginning-index',markerPasses[0].descriptor.timestampWrites.querySet===measurement.query&&markerPasses[0].descriptor.timestampWrites.beginningOfPassWriteIndex===0&&!Object.hasOwn(markerPasses[0].descriptor.timestampWrites,'endOfPassWriteIndex'));
 check('measurement-end-marker-only-ending-index',markerPasses[1].descriptor.timestampWrites.querySet===measurement.query&&markerPasses[1].descriptor.timestampWrites.endOfPassWriteIndex===1&&!Object.hasOwn(markerPasses[1].descriptor.timestampWrites,'beginningOfPassWriteIndex'));
 check('measurement-markers-execute-no-pipeline-bind-or-dispatch',markerCommands===0);
 check('measurement-copy-extent-and-state-unchanged',markerCopies.length===4&&markerCopies.every(x=>JSON.stringify(x.extent)==='[11,7,1]')&&state(measured)===beforeMeasured);
 const proofFixture=fixture(),manifest=proofFixture.owner.manifest,layer=proofFixture.layer.metadata;
 check('missing-receipt-falls-back',await validateLayerRasterProjection(manifest,layer)===false);
 layer.rasterProjection=await createLayerRasterProjectionFixture(manifest,layer);
 check('synthetic-current-IR-and-WGSL-bound-receipt-valid',await validateLayerRasterProjection(manifest,layer));
 for(const mutate of [p=>p.schemaVersion=2,p=>p.abi='future']){const l=structuredClone(layer);mutate(l.rasterProjection);check('unknown-receipt-version-falls-back-'+checks.length,await validateLayerRasterProjection(manifest,l)===false);}
 for(const [name,modify,rehash] of [
  ['receipt-hash',({l})=>l.rasterProjection.proofSha256='0'.repeat(64),false],['author-plan',({m})=>m.planSha256='0'.repeat(64),false],
  ['primary-vertex',({m})=>m.gbuffer.vertexArtifact.wgslSha256='0'.repeat(64),false],['target-vertex',({l})=>l.gbuffer.vertexArtifact.wgslSha256='0'.repeat(64),false],
  ['primary-base-WGSL',({m})=>m.gbuffer.defaultArtifact.wgslSha256='0'.repeat(64),false],['primary-full-WGSL',({m})=>m.gbuffer.defaultFullArtifact.wgslSha256='0'.repeat(64),false],
  ['target-base-WGSL',({l})=>l.gbuffer.defaultArtifact.wgslSha256='0'.repeat(64),false],['shared-material-IR',({m})=>m.materialPrograms[0].fragmentSha256='0'.repeat(64),false],
  ['shared-vertex-IR',({m})=>m.materialPrograms[0].vertexSha256='0'.repeat(64),false],['plane-order',({l})=>l.rasterProjection.planeMappings=[0,2,1],true],
  ['copy-ID',({l})=>l.rasterProjection.copyObjectIds=false,true],['program-order',({l})=>l.rasterProjection.programs.reverse(),true],
  ['extra-receipt-key',({l})=>l.rasterProjection.extra=true,false],['extra-program-key',({l})=>l.rasterProjection.programs[0].extra=true,true]
 ]){const m=structuredClone(manifest),l=structuredClone(layer);modify({m,l});if(rehash)await rehashLayerRasterProjectionFixture(l.rasterProjection);await assert.rejects(()=>validateLayerRasterProjection(m,l),/WEBGPU_LAYER_RASTER_REUSE_PROOF/);check('stale-or-corrupt-'+name+'-rejected',true);}
 const sorted=fixture();sorted.owner.manifest.materialPrograms.push({...structuredClone(sorted.owner.manifest.materialPrograms[0]),id:'Alpha'},{...structuredClone(sorted.owner.manifest.materialPrograms[0]),id:'zeta'});
 sorted.layer.metadata.materialPrograms.push({...structuredClone(sorted.layer.metadata.materialPrograms[0]),id:'Alpha'},{...structuredClone(sorted.layer.metadata.materialPrograms[0]),id:'zeta'});
 sorted.layer.metadata.rasterProjection=await createLayerRasterProjectionFixture(sorted.owner.manifest,sorted.layer.metadata);
 check('default-first-and-ASCII-material-order',JSON.stringify(sorted.layer.metadata.rasterProjection.programs.map(p=>p.id))==='[":default","Alpha","known","zeta"]'&&await validateLayerRasterProjection(sorted.owner.manifest,sorted.layer.metadata));
 report.receiptFixtureScope='Synthetic test hashes prove validator relationships and corruption rejection, not C# compiler equivalence.';
 report.status='passed';
}catch(error){report.error=String(error.stack||error);process.exitCode=1;}
report.checkCount=checks.length;report.passedCount=checks.filter(c=>c.passed).length;fs.mkdirSync(path.dirname(output),{recursive:true});fs.writeFileSync(output,JSON.stringify(report,null,2)+'\n',{flag:'wx'});
console.log(JSON.stringify({status:report.status,checks:report.checkCount,passed:report.passedCount,error:report.error}));
