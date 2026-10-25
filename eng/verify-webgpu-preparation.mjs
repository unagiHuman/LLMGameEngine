// Controlled asynchronous Device mocks verify failure drain and cache identity; no GPU or browser is used.
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {resolve} from 'node:path';
import {WebGpuPreparation,settledPreparation} from '../src/Engine.Rendering.WebGpu/webgpu-preparation.mjs';
import {WebGpuRenderer} from '../src/Engine.Rendering.WebGpu/webgpu-renderer.mjs';
import {WebGpuAuthoringRenderer} from '../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs';
import {WebGpuSceneResources,validateScenePacket} from '../src/Engine.Rendering.WebGpu/webgpu-scene.mjs';
const wait=milliseconds=>new Promise(resolve=>setTimeout(resolve,milliseconds)),checks=[],observations={};
function check(name,test){assert.ok(test,name);checks.push({name,passed:true});}

function deviceMock(options={}){
  const resources=new Set(),calls={modules:[],pipelines:[],active:0,peak:0,scopes:0,layouts:0,destroyed:false};
  async function compile(value,type){calls.active++;calls.peak=Math.max(calls.peak,calls.active);try{await wait(typeof options.delay==='function'?options.delay(value):options.delay??8);if(options.failPipeline!==undefined&&options.failPipeline===value.label&&type==='pipeline')throw Error('MOCK_PIPELINE_REJECT');}finally{calls.active--;}}
  function resource(extra={}){const r={...extra,destroy(){resources.delete(r);}};resources.add(r);return r;}
  const limits={maxColorAttachmentBytesPerSample:52,maxTextureDimension2D:8192,maxBufferSize:268435456,maxStorageBufferBindingSize:134217728,maxUniformBufferBindingSize:65536,maxComputeWorkgroupsPerDimension:65535,maxTextureArrayLayers:256,maxVertexAttributes:16,maxStorageBuffersPerShaderStage:8,maxSampledTexturesPerShaderStage:16,maxColorAttachments:8,maxBindGroups:4};
  const device={limits,lost:new Promise(()=>{}),addEventListener(){},destroy(){calls.destroyed=true;},queue:{writeBuffer(){},writeTexture(){},async onSubmittedWorkDone(){}},
    pushErrorScope(){calls.scopes++;},async popErrorScope(){assert.ok(calls.scopes>0);calls.scopes--;return null;},
    createShaderModule(descriptor){calls.modules.push(descriptor);return{async getCompilationInfo(){await compile(descriptor,'module');return{messages:options.failCode===descriptor.code?[{type:'error',lineNum:1,linePos:1,message:'MOCK_WGSL_REJECT'}]:[]};}};},
    createBindGroupLayout(){calls.layouts++;return{};},createPipelineLayout(){calls.layouts++;return{};},createBindGroup(){return{};},createSampler(){return{};},
    async createRenderPipelineAsync(descriptor){calls.pipelines.push(descriptor);await compile(descriptor,'pipeline');return{getBindGroupLayout(){return{};}};},
    async createComputePipelineAsync(descriptor){calls.pipelines.push(descriptor);await compile(descriptor,'pipeline');return{getBindGroupLayout(){return{};}};},
    createBuffer(){return resource();},createTexture(){return resource({createView(){return{};}});}
  };
  return {device,calls,resources,options};
}

let active=0,peak=0,finished=[];
const values=await settledPreparation(Array.from({length:9},(_,i)=>i),async i=>{active++;peak=Math.max(peak,active);await wait((9-i)%3+1);finished.push(i);active--;return i*2;},4);
check('bounded-jobs-and-input-result-order',peak===4&&active===0&&values.every((value,i)=>value===i*2)&&finished.length===9);
finished=[];let error;
try{await settledPreparation([0,1,2,3,4],async i=>{await wait(i===0?1:14);finished.push(i);if(i===0)throw Error('first');return i;},3);}catch(e){error=e;}
check('rejection-waits-for-all-started-and-queued-jobs',error?.message==='first'&&finished.length===5);

const cached=deviceMock(),cacheReport={},cache=new WebGpuPreparation(cached.device,cacheReport,4);
const same=await Promise.all([cache.module('valid-code','first'),cache.module('valid-code','alias')]);
check('exact-code-pending-module-coalesced',same[0]===same[1]&&cached.calls.modules.length===1&&cacheReport.preparation.modules.hits===1);
const layout1=cache.groupLayout({label:'one',entries:[]}),layoutAgain=cache.groupLayout({label:'different-label',entries:[]}),layout2=cache.groupLayout({entries:[{binding:0,visibility:1,buffer:{type:'uniform'}}]});
check('structural-layout-cache-preserves-binding-differences',layout1===layoutAgain&&layout1!==layout2);
const pipelineLayout1=cache.pipelineLayout({bindGroupLayouts:[layout1]}),pipelineLayout2=cache.pipelineLayout({bindGroupLayouts:[layout2]});
const firstDescriptor={label:'first',layout:pipelineLayout1,compute:{module:same[0],entryPoint:'main',constants:{label:1}}};
const pipelines=await Promise.all([cache.computePipeline(firstDescriptor),cache.computePipeline({...firstDescriptor,label:'alias'}),cache.computePipeline({...firstDescriptor,layout:pipelineLayout2}),cache.computePipeline({...firstDescriptor,compute:{...firstDescriptor.compute,constants:{label:2}}})]);
check('pipeline-cache-keys-layout-and-specialization-not-debug-label',pipelines[0]===pipelines[1]&&pipelines[0]!==pipelines[2]&&pipelines[0]!==pipelines[3]&&cached.calls.pipelines.length===3);
await Promise.all([cache.map(Array.from({length:6},(_,i)=>'batchA'+i),code=>cache.module(code,code)),cache.map(Array.from({length:6},(_,i)=>'batchB'+i),code=>cache.module(code,code))]);
check('device-compilation-limit-shared-across-batches',cached.calls.peak<=4&&cacheReport.preparation.peakDeviceCompilations<=4);
cached.options.failCode='bad';try{await cache.module('bad','bad');}catch{}
cached.options.failCode=null;await cache.module('bad','retry');
check('failed-module-cache-entry-evicted-for-retry',cached.calls.modules.filter(m=>m.code==='bad').length===2);
cached.options.failPipeline='bad-pipeline';const badPipeline={label:'bad-pipeline',layout:'auto',compute:{module:same[0],entryPoint:'bad'}};try{await cache.computePipeline(badPipeline);}catch{}
cached.options.failPipeline=null;await cache.computePipeline(badPipeline);
check('failed-pipeline-cache-entry-evicted-for-retry',cached.calls.pipelines.filter(p=>p.label==='bad-pipeline').length===2);
await cache.map(Array.from({length:130},(_,i)=>'limit'+i),code=>cache.module(code,code));await cache.drain();
check('cache-entry-cap-and-drain',cache.modules.size===128&&cache.pending.size===0&&cached.calls.active===0);
cache.close();check('cache-cleared-at-device-lifetime-end',cache.modules.size===0&&cache.pipelines.size===0&&cacheReport.preparation.cacheModuleBytes===0);

function browserMocks(mock){
  const requested=[],requests=[];
  Object.defineProperty(globalThis,'navigator',{configurable:true,value:{gpu:{getPreferredCanvasFormat:()=> 'bgra8unorm',async requestAdapter(options){requested.push(options);return{features:new Set(),limits:{maxColorAttachmentBytesPerSample:64},info:{vendor:'mock'},async requestDevice(options){requested.push(options);mock.device.limits.maxColorAttachmentBytesPerSample=options.requiredLimits.maxColorAttachmentBytesPerSample;return mock.device;}};}}}});
  Object.assign(globalThis,{isSecureContext:true,devicePixelRatio:2,GPUShaderStage:{VERTEX:1,FRAGMENT:2,COMPUTE:4},GPUBufferUsage:{COPY_DST:1,COPY_SRC:2,UNIFORM:4,VERTEX:8,INDEX:16},GPUTextureUsage:{COPY_DST:1,RENDER_ATTACHMENT:2,TEXTURE_BINDING:4,STORAGE_BINDING:8},document:{baseURI:'http://localhost/'}});
  const attributes=['position','normal','uv','m0','m1','m2','m3','n0','n1','n2','color','material','objectId'].map((name,location)=>({name,location,format:name==='uv'?'float32x2':name==='position'||name==='normal'?'float32x3':name==='objectId'?'uint32':'float32x4'}));
  globalThis.fetch=async url=>{const name=new URL(url).pathname;requests.push(name);return{ok:true,async text(){return name;},async json(){return name==='/meshes.json'?[{name:'triangle',vertices:[0,0,0,0,1,0,0,0],indices:[0,0,0]}]:{vertexAttributes:attributes,entryPoint:'vertexMain',bindings:[]};}};};
  const context={configure(){},unconfigure(){}},canvas={clientWidth:100,clientHeight:60,getContext:()=>context};return{canvas,requested,requests};
}
const success=deviceMock(),browser=browserMocks(success),report={},renderer=new WebGpuRenderer(browser.canvas,report,{powerPreference:'low-power',renderSize:[720,408]});renderer.depthSampling=true;
await renderer.initialize();
check('host-five-used-modules-three-pipelines-and-preserved-device-options',success.calls.modules.length===5&&success.calls.pipelines.length===3&&!browser.requests.some(path=>/forward-fragment|generated-bloom-compose/.test(path))&&browser.requested[0].powerPreference==='low-power'&&browser.requested[1].requiredLimits.maxColorAttachmentBytesPerSample===52&&report.size[0]===720&&report.size[1]===408&&report.hostInitialization.status==='ready');
await renderer.dispose();check('successful-host-dispose-resources-zero',success.resources.size===0&&report.ownedResources===0&&report.logicalGpuBytes===0&&success.calls.scopes===0);
const auxiliary=deviceMock(),auxiliaryBrowser=browserMocks(auxiliary),auxiliaryReport={},auxiliaryRenderer=new WebGpuRenderer(auxiliaryBrowser.canvas,auxiliaryReport,{attachmentByteLimit:32});
await auxiliaryRenderer.initialize();check('explicit-32-byte-device-request-and-report',auxiliaryBrowser.requested[1].requiredLimits.maxColorAttachmentBytesPerSample===32&&auxiliaryReport.deviceLimits.maxColorAttachmentBytesPerSample===32&&auxiliaryReport.requestedDeviceLimits.maxColorAttachmentBytesPerSample===32);await auxiliaryRenderer.dispose();
const invalidBrowser=browserMocks(deviceMock()),invalidRenderer=new WebGpuRenderer(invalidBrowser.canvas,{}, {attachmentByteLimit:53});error=null;try{await invalidRenderer.initialize();}catch(e){error=e;}
check('unsupported-attachment-byte-limit-refused-before-adapter-request',error?.message==='WEBGPU_ATTACHMENT_BYTE_LIMIT'&&invalidBrowser.requested.length===0);await invalidRenderer.dispose();
const failure=deviceMock({failPipeline:'engine-tone',delay:18}),failureBrowser=browserMocks(failure),failureReport={},failing=new WebGpuRenderer(failureBrowser.canvas,failureReport);
try{await failing.initialize();}catch(e){error=e;}
check('host-pipeline-failure-drained-before-caller-rollback',error?.message==='MOCK_PIPELINE_REJECT'&&failure.calls.active===0&&failure.calls.pipelines.length===3&&failure.calls.scopes===0&&failureReport.hostInitialization.status==='failed');
await failing.dispose();await wait(25);check('failed-host-no-late-resource-or-scope-leak',failure.resources.size===0&&failureReport.ownedResources===0&&failureReport.logicalGpuBytes===0&&failing.preparation.pending.size===0);
const cancellation=deviceMock({delay:30}),cancelBrowser=browserMocks(cancellation),cancelReport={},cancelled=new WebGpuRenderer(cancelBrowser.canvas,cancelReport);
const initialization=cancelled.initialize().catch(e=>e);await wait(5);await cancelled.dispose();await initialization;
check('dispose-during-initialization-drains-before-device-destroy',cancellation.calls.active===0&&cancellation.calls.scopes===0&&cancellation.resources.size===0&&cancellation.calls.destroyed&&cancelled.preparation.pending.size===0);
const priorNetworkFetch=globalThis.fetch,networkReport={},network=new WebGpuPreparation(deviceMock().device,networkReport);let cancelStarted=0,cancelFinished=0;
try{
  globalThis.fetch=async()=>({ok:false,body:{async cancel(){cancelStarted++;await wait(20);cancelFinished++;}}});
  const requests=Array.from({length:7},(_,i)=>network.fetchBytes(new URL('https://mock.example/failure-'+i))),settlement=Promise.allSettled(requests);
  await wait(5);check('non-ok-response-body-cancellation-remains-in-flight',cancelStarted===4&&cancelFinished===0&&networkReport.preparation.activeFetches===4&&network.pending.size===7);
  network.close();const settled=await settlement;await network.drain();
  check('close-drains-started-error-bodies-and-rejects-queued-fetches',cancelStarted===4&&cancelFinished===4&&settled.filter(result=>result.status==='fulfilled'&&!result.value.ok).length===4&&settled.filter(result=>result.status==='rejected'&&result.reason.message==='WEBGPU_PREPARATION_STOPPED').length===3&&networkReport.preparation.activeFetches===0&&network.pending.size===0&&network.requests.length===0);
  observations.failedHttpBody={started:cancelStarted,cancelled:cancelFinished,queuedRequestsRejected:3,activeFetchesAfterDrain:networkReport.preparation.activeFetches,pendingAfterDrain:network.pending.size};
}finally{globalThis.fetch=priorNetworkFetch;network.close();await network.drain();}
const [manifestPath,scenePath]=process.argv.slice(2);
if(manifestPath||scenePath){
  assert.ok(manifestPath&&scenePath,'Provide both manifest and Scene paths');
  Object.assign(globalThis,{GPUBufferUsage:{MAP_READ:1,COPY_SRC:4,COPY_DST:8,INDEX:16,VERTEX:32,UNIFORM:64,STORAGE:128},GPUTextureUsage:{COPY_SRC:1,COPY_DST:2,TEXTURE_BINDING:4,STORAGE_BINDING:8,RENDER_ATTACHMENT:16}});
  const manifest=JSON.parse(await readFile(manifestPath,'utf8')),scene=await validateScenePacket(JSON.parse(await readFile(scenePath,'utf8'))),mock=deviceMock({delay:4}),ownerReport={normalGuardReadbackBytes:0,authoringFrames:0,revision:0,frames:0},host=new WebGpuAuthoringRenderer({},ownerReport);
  host.device=mock.device;host.width=48;host.height=32;host.forwardVertex={buffers:[]};host.sharedFrameLayout={};host.sharedMaterialLayout={};host.forward={getBindGroupLayout:index=>index?host.sharedMaterialLayout:host.sharedFrameLayout};
  const priorFetch=globalThis.fetch;let fetchActive=0,fetchPeak=0;
  globalThis.fetch=async url=>{fetchActive++;fetchPeak=Math.max(fetchPeak,fetchActive);return{ok:true,async arrayBuffer(){try{await wait(3);const bytes=await readFile(fileURLToPath(url));return bytes.buffer.slice(bytes.byteOffset,bytes.byteOffset+bytes.byteLength);}finally{fetchActive--;}}};};
  let accepted,reused;
  try{
    const assets=host.sceneAssets=new WebGpuSceneResources(host,scene);await assets.initialize();host.meshes=assets.meshes;host.instances=assets.instances;
    const url=pathToFileURL(resolve(manifestPath));accepted=await host.prepare(manifest,url);host.authoring=accepted;
    observations.coldOwner={modules:mock.calls.modules.length,pipelines:mock.calls.pipelines.length,peakDeviceCompilations:ownerReport.preparation.peakDeviceCompilations,peakArtifactFetches:ownerReport.preparation.peakFetches,scope:'Owner products only; the host adds five modules and three pipelines'};
    check('owner-authored-order-preserved-with-independent-compile-completion',JSON.stringify([...accepted.passes.keys()])===JSON.stringify(manifest.plan.passes.map(p=>p.id))&&JSON.stringify([...accepted.materialPrograms.keys()])===JSON.stringify((manifest.materialPrograms||[]).map(p=>p.id))&&mock.calls.peak===4&&ownerReport.preparation.peakDeviceCompilations===4&&fetchPeak===4&&ownerReport.preparation.peakFetches===4);
    check('owner-unused-numeric-readers-skipped-with-raw-attachments-retained',(!accepted.gbuffer?.surfaceUv||accepted.resources.has(manifest.gbuffer.surfaceUvResourceId)||!accepted.gbuffer.surfaceUvReader)&&(!accepted.gbuffer?.deformation||accepted.resources.has(manifest.gbuffer.deformationResourceId)||!accepted.gbuffer.deformationReader)&&!accepted.builtins.extract&&accepted.histories.every(h=>!h.initial));
    const modules=mock.calls.modules.length,pipelines=mock.calls.pipelines.length;reused=await host.prepare(manifest,url);
    check('owner-reprepare-reuses-immutable-products-with-private-resource-state',mock.calls.modules.length===modules&&mock.calls.pipelines.length===pipelines&&[...accepted.resources].every(([id,r])=>r.front!==reused.resources.get(id).front)&&ownerReport.preparation.modules.hits>0&&ownerReport.preparation.pipelines.hits>0);
    await reused.dispose();reused=null;const retained=new Set(mock.resources),fronts=[...accepted.resources.values()].map(r=>r.front),target=manifest.plan.passes.find(p=>manifest.passes.find(m=>m.id===p.id)?.artifact)?.id;
    assert.ok(target);host.preparation.pipelines.clear();mock.options.failPipeline=target;mock.options.delay=descriptor=>descriptor.label===target?1:12;
    error=null;try{await host.prepare(manifest,url);}catch(e){error=e;}
    check('owner-failure-settles-late-jobs-before-rollback-and-scope-pop',error?.message==='MOCK_PIPELINE_REJECT'&&mock.calls.active===0&&mock.calls.scopes===0&&fetchActive===0&&host.preparation.pending.size===0&&host.preparing===false);
    await wait(20);check('failed-owner-releases-candidate-only-and-keeps-accepted-history',mock.resources.size===retained.size&&[...retained].every(r=>mock.resources.has(r))&&host.authoring===accepted&&fronts.every((r,i)=>r===[...accepted.resources.values()][i].front)&&accepted.histories.every(h=>!h.initial));
    mock.options.failPipeline=null;reused=await host.prepare(manifest,url);check('failed-owner-pipeline-evicted-and-retry-succeeds',reused.passes.get(target).pipeline&&host.preparation.report.pipelines.failed===1);
    await reused.dispose();reused=null;await host.dispose();accepted=null;check('owner-host-and-scene-complete-release-after-parallel-preparation',mock.resources.size===0&&ownerReport.logicalGpuBytes===0&&ownerReport.ownedResources===0&&host.preparation.pending.size===0);
  }finally{globalThis.fetch=priorFetch;if(reused)await reused.dispose();if(accepted)await host.dispose();}
}
console.log(JSON.stringify({status:'passed',scope:'Controlled Device mocks; no GPU, browser, pixel or performance certification',observations,checks},null,2));
