// Actual GBuffer/Layer/Shadow integration with a fake command encoder and the
// production preparation cache. No browser, GPU, compiler or Native execution.
import assert from 'node:assert/strict';
import {readFileSync,writeFileSync,mkdirSync,existsSync} from 'node:fs';
import {resolve,dirname} from 'node:path';
import {createHash,webcrypto} from 'node:crypto';
import {FramePreparationCache} from '../src/Engine.Rendering.WebGpu/webgpu-frame-preparation.mjs';
import {gbufferDefaultGroup,gbufferSurfaceUvIdentityGroup,dispatch} from '../src/Engine.Rendering.WebGpu/webgpu-gbuffer.mjs';
import {encodeLayerDepth} from '../src/Engine.Rendering.WebGpu/webgpu-layers.mjs';
import {prepareShadows,shadowView,encodeShadows,commitShadows} from '../src/Engine.Rendering.WebGpu/webgpu-shadows.mjs';
import {WebGpuSceneResources} from '../src/Engine.Rendering.WebGpu/webgpu-scene.mjs';
globalThis.crypto??=webcrypto;
globalThis.GPUBufferUsage={COPY_DST:1,VERTEX:2,INDEX:4,UNIFORM:8};
globalThis.GPUTextureUsage={RENDER_ATTACHMENT:1,TEXTURE_BINDING:2};
globalThis.GPUShaderStage={VERTEX:1};
const args=process.argv.slice(2);if(args.length!==2||args[0]!=='--output'||!args[1])throw Error('Use --output <new-report.json>');
const output=resolve(args[1]);if(existsSync(output))throw Error('Use a new report file.');
const checks=[],check=(name,value)=>{assert.ok(value,name);checks.push({name,passed:true});};
const report={schemaVersion:1,status:'failed',scope:'Actual GBuffer/Layer/Shadow preparation bindings with a fake GPU and production cache, plus actual createMesh zero-buffer evidence. Command formation and identities only; no GPU pixels, numeric validation, Native execution or speed claim.',checks};
class FakeTextureView{constructor(id,texture,descriptor){this.id=id;this.texture=texture;this.descriptor=descriptor;}}
function fixture(enabled){
 let serial=0;const calls={groups:0,views:0,layouts:0,buffers:0},uploads=new Map();
 const device={createBindGroup(descriptor){calls.groups++;return {descriptor};},
  createTexture(descriptor){return texture(descriptor.label);},
  createBuffer(descriptor){calls.buffers++;return {...descriptor,id:descriptor.label,destroy(){}};},
  queue:{writeBuffer(buffer,offset,data){uploads.set(buffer,new Uint8Array(data.buffer,data.byteOffset,data.byteLength).slice());}}};
 function texture(id){return {id,createView(descriptor){calls.views++;return new FakeTextureView(id+'-view-'+serial++,this,descriptor);}};}
 function pipeline(id){return {id,getBindGroupLayout(index){calls.layouts++;return {id:id+'-layout-'+index+'-'+serial++};}};}
 const buffer=id=>({id,size:4096}),cache=new FramePreparationCache({enabled});
 const owner={device,framePreparationCache:cache,width:16,height:8,current(){return this.output;},output:buffer('output-back'),
  host:{ids:texture('ids'),options:{},timestamps(){return {};},forwardVertex:{},meshes:[],instances:buffer('instances')},safe:new Map(),
  gbuffer:{planes:[texture('p0'),texture('p1'),texture('p2')],surfaceUv:texture('uv'),deformation:texture('previous'),
   view:buffer('view'),extent:buffer('extent'),defaultUniform:buffer('default'),guideUniform:buffer('guide')},
  depth:texture('depth'),sizeUniform:buffer('size'),builtins:{copyDepth:pipeline('copy-depth')},owned:new Set(),resourceBytes:new Map()};
 owner.gbuffer.default={layout:{id:'default-layout'},bindings:[{binding:0}]};
 owner.own=r=>r;owner.buffer=(id,size)=>device.createBuffer({label:id,size});
 const artifact={bindings:[...[0,1,2,3,4,5,6,7,8,31].map(binding=>({group:0,binding})),{group:2,binding:0}]};
 const lighting=pipeline('lighting'),values=buffer('values');
 const semanticResource=r=>'buffer' in r?{buffer:r.buffer.id,offset:r.offset??null,size:r.size??null}:r.texture?{texture:r.texture.id,descriptor:r.descriptor??null}:{id:r.id};
 const commands=[];
 const encoder={beginComputePass(descriptor){commands.push({kind:'compute',label:descriptor.label});return {
  setPipeline(p){commands.push({pipeline:p.id});},setBindGroup(i,g){commands.push({group:i,entries:g.descriptor.entries.map(e=>({binding:e.binding,resource:semanticResource(e.resource)}))});},
  dispatchWorkgroups(...xyz){commands.push({dispatch:xyz});},end(){commands.push({kind:'end'});}};},
  beginRenderPass(descriptor){commands.push({kind:'raster',label:descriptor.label,color:descriptor.colorAttachments.map(a=>({texture:a.view.texture.id,view:a.view.descriptor,load:a.loadOp})),depth:{texture:descriptor.depthStencilAttachment.view.texture.id,load:descriptor.depthStencilAttachment.depthLoadOp}});
   return {setViewport(){},setScissorRect(){},setPipeline(){},setBindGroup(){},setVertexBuffer(){},setIndexBuffer(){},drawIndexed(){},end(){commands.push({kind:'end'});}};}};
 return {owner,cache,calls,uploads,texture,pipeline,artifact,lighting,values,commands,encoder};
}
function light(f){dispatch(f.owner,f.encoder,f.lighting,f.artifact,'out',f.values,'light',null);}
try{
 const off=fixture(false),on=fixture(true);light(off);light(on);
 check('first-lighting-commands-identical',JSON.stringify(off.commands)===JSON.stringify(on.commands));
 const firstGroups=on.calls.groups,firstViews=on.calls.views,firstLayouts=on.calls.layouts;
 off.commands.length=on.commands.length=0;light(off);light(on);
 check('repeat-lighting-commands-identical',JSON.stringify(off.commands)===JSON.stringify(on.commands));
 check('repeat-lighting-caches-native-groups-views-layouts',on.calls.groups===firstGroups&&on.calls.views===firstViews&&on.calls.layouts===firstLayouts);
 check('disabled-lighting-retains-native-creation',off.calls.groups===6&&off.calls.views===14&&off.calls.layouts===6);
 const originalOutput=on.owner.output;on.owner.output={id:'output-front',size:4096};light(on);
 check('output-front-back-change-rebinds',on.calls.groups===firstGroups+1);
 on.owner.output=originalOutput;light(on);check('return-to-accepted-output-reuses-correct-group',on.calls.groups===firstGroups+1);
 on.owner.depth=on.texture('resized-depth');light(on);check('new-depth-identity-invalidates-view-and-group',on.calls.groups===firstGroups+2&&on.calls.views===firstViews+1);
 const resetGroups=on.calls.groups;on.cache.reset();light(on);check('reset-recreates-lighting-groups',on.calls.groups===resetGroups+3);
 const a=gbufferDefaultGroup(on.owner),b=gbufferDefaultGroup(on.owner);check('default-material-group-reused',a===b);
 const replacement={...on.owner.gbuffer,defaultUniform:{id:'replacement-default',size:320}};check('new-default-buffer-identity-rebinds',gbufferDefaultGroup(on.owner,false,replacement)!==a);
 const program={identityLayout:{id:'identity-layout'}},i=gbufferSurfaceUvIdentityGroup(on.owner,program);
 check('identity-group-reuses-default-view',gbufferSurfaceUvIdentityGroup(on.owner,program)===i);
 check('layer-identity-texture-rebinds',gbufferSurfaceUvIdentityGroup(on.owner,program,on.texture('layer-ids'))!==i);
 const bad={...on.owner.gbuffer,default:{layout:{},bindings:[{binding:1}]}};assert.throws(()=>gbufferDefaultGroup(on.owner,false,bad),/default material binding/);check('invalid-default-binding-still-rejected',true);
 const layerFixture=enabled=>{const f=fixture(enabled);return {f,layer:{metadata:{id:'selected',depthArtifact:f.artifact,depthResource:'depth-out'},surface:f.owner.gbuffer,rasterDepth:f.texture('layer-depth'),copiedDepth:f.texture('layer-copied'),ids:f.texture('layer-ids'),depthPipeline:f.lighting}};};
 const lo=layerFixture(false),lc=layerFixture(true);
 for(const q of [lo,lc])encodeLayerDepth(q.f.owner,q.f.encoder,q.layer,null);
 check('layer-depth-commands-identical',JSON.stringify(lo.f.commands)===JSON.stringify(lc.f.commands));
 const layerGroups=lc.f.calls.groups,layerViews=lc.f.calls.views;
 lo.f.commands.length=lc.f.commands.length=0;for(const q of [lo,lc])encodeLayerDepth(q.f.owner,q.f.encoder,q.layer,null);
 check('repeat-layer-depth-commands-identical',JSON.stringify(lo.f.commands)===JSON.stringify(lc.f.commands));
 check('repeat-layer-depth-caches-native-preparation',lc.f.calls.groups===layerGroups&&lc.f.calls.views===layerViews);
 encodeLayerDepth(lc.f.owner,lc.f.encoder,lc.layer,null,lc.f.owner.depth);
 check('snapshot-main-depth-rebinds-copy-source',lc.f.calls.groups===layerGroups+1&&lc.f.commands.some(c=>c.entries?.some(e=>e.binding===5&&e.resource.texture==='depth')));
 const code='CPU shadow artifact',hash=createHash('sha256').update(code).digest('hex'),descriptor={wgsl:'fixture.wgsl',wgslSha256:hash,entryPoint:'main'};
 async function shadows(enabled){
  const f=fixture(enabled),identity=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1];
  f.owner.manifest={shadows:[{id:'shadow',resource:'shadow-resource',arraySize:4,mapCount:2,
   vertexArtifact:{...descriptor,vertexAttributes:[0,1,2,3,4].map(location=>({location}))},fragmentArtifact:descriptor,
   declaration:{schemaVersion:2,cascades:[0,1].map(i=>({id:'map'+i,viewProjection:identity,size:4}))}}],shadowBindings:[]};
  f.owner.url=new URL('https://fixture.invalid/');f.owner.module=async()=>({});f.owner.preparation={map:(a,fn)=>Promise.all(a.map(fn)),groupLayout:d=>d,pipelineLayout:d=>d,
   fetchBytes:async()=>({ok:true,bytes:new TextEncoder().encode(code)}),renderPipeline:async()=>({id:'shadow-pipeline'})};
  await prepareShadows(f.owner);return f;
 }
 const so=await shadows(false),sc=await shadows(true),frame={instances:[]};
 encodeShadows(so.owner,so.encoder,frame,null);encodeShadows(sc.owner,sc.encoder,frame,null);
 check('shadow-raster-commands-identical',JSON.stringify(so.commands)===JSON.stringify(sc.commands));
 const shadowViews=sc.calls.views,current=shadowView(sc.owner,'shadow-resource');
 check('shadow-array-view-stable',shadowView(sc.owner,'shadow-resource')===current);
 sc.commands.length=0;encodeShadows(sc.owner,sc.encoder,frame,null);
 check('shadow-held-array-layer-depth-views-reused',sc.calls.views===shadowViews);
 commitShadows(sc.owner);const next=shadowView(sc.owner,'shadow-resource');check('shadow-front-back-identity-selects-other-view',next!==current);
 commitShadows(sc.owner);check('shadow-return-to-original-view-reused',shadowView(sc.owner,'shadow-resource')===current);
 const originalTexture=sc.owner.shadows.get('shadow-resource').back;sc.owner.shadows.get('shadow-resource').back=sc.texture('replacement-shadow');const changed=shadowView(sc.owner,'shadow-resource');
 check('unexpected-shadow-texture-does-not-use-stale-held-view',changed.texture!==originalTexture&&changed.texture.id==='replacement-shadow');
 const mf=fixture(true);mf.owner.host.device=mf.owner.device;mf.owner.host.own=r=>r;
 const assets=new WebGpuSceneResources(mf.owner.host,{scene:{meshes:[],materials:[]},logicalBytes:0,sha256:'fixture'});
 const mesh=assets.createMesh({name:'triangle',vertices:[0,0,0,0,1,0,0,0,1,0,0,0,1,0,0,0,0,0,1,0,1,0,0,0],indices:[0,1,2]});
 check('mesh-previous-world-zero-state-binds-exact-buffer',mesh.previousWorldZeroState.buffer===mesh.previousWorld&&mesh.previousWorldZeroState.zero===true);
 check('mesh-previous-world-zero-state-has-real-uploaded-zero-bytes',mf.uploads.get(mesh.previousWorld).length===3*16&&mf.uploads.get(mesh.previousWorld).every(v=>v===0));
 report.cache=on.cache.inspect();report.nativePreparationCalls={disabled:off.calls,enabled:on.calls,layerDisabled:lo.f.calls,layerEnabled:lc.f.calls,shadowDisabled:so.calls,shadowEnabled:sc.calls};report.status='passed';
}catch(error){report.error=String(error.stack||error);process.exitCode=1;}
finally{report.checkCount=checks.length;mkdirSync(dirname(output),{recursive:true});writeFileSync(output,JSON.stringify(report,null,2)+'\n',{flag:'wx'});}
console.log(JSON.stringify({status:report.status,checks:checks.length,output,error:report.error??null}));
