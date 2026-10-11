// Node-only checks: actual executor modules with a fake device; no adapter, canvas rendering or screenshot.
import {readFileSync,writeFileSync,existsSync} from 'node:fs';
import {resolve,join} from 'node:path';
import {pathToFileURL,fileURLToPath} from 'node:url';
import {createHash} from 'node:crypto';
import {validatePassResourceLayout,passUniformByteSize,readOnlyArenaSlices,validatePostKernel} from '../src/Engine.Rendering.WebGpu/webgpu-resources.mjs';
import {WebGpuAuthoringRenderer} from '../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs';
import {ComputeReuseState,validateComputeReusePlan} from '../src/Engine.Rendering.WebGpu/webgpu-compute-reuse.mjs';
import {currentViewUniforms} from '../src/Engine.Rendering.WebGpu/webgpu-view.mjs';
import {validateScenePacket,validateSceneAgainstPlan,WebGpuSceneResources} from '../src/Engine.Rendering.WebGpu/webgpu-scene.mjs';
import {shadowUniformValues,shadowKinds} from '../src/Engine.Rendering.WebGpu/webgpu-shadows.mjs';
import {BrowserRenderHost} from './webgpu-sdk/render-game-host.mjs';

const options=new Map();for(let i=2;i<process.argv.length;i+=2)options.set(process.argv[i],process.argv[i+1]);
if(!options.get('--site')||!options.get('--output'))throw new Error('Use --site <verified-site> [--gbuffer-site <focused-site>] [--uv-site <focused-site>] [--motion-site <focused-site>] [--layer-site <focused-site>] [--lighting-site <focused-site>] [--cube-site <focused-site>] [--shadow-site <focused-site>] [--ibl-site <focused-site>] [--game-site <focused-site>] [--focus gbuffer|gbuffer-uv|geometry-motion|layer|lighting|cube|shadow|ibl|game] --output <new-report.json>');
const site=resolve(options.get('--site')),output=resolve(options.get('--output'));
const gbufferSite=resolve(options.get('--gbuffer-site')||site);
const uvSite=options.get('--uv-site')?resolve(options.get('--uv-site')):null;
const motionSite=options.get('--motion-site')?resolve(options.get('--motion-site')):null;
const layerSite=options.get('--layer-site')?resolve(options.get('--layer-site')):null;
const lightingSite=options.get('--lighting-site')?resolve(options.get('--lighting-site')):null;
const cubeSite=options.get('--cube-site')?resolve(options.get('--cube-site')):null;
const shadowSite=options.get('--shadow-site')?resolve(options.get('--shadow-site')):null;
const iblSite=options.get('--ibl-site')?resolve(options.get('--ibl-site')):null;
const gameSite=options.get('--game-site')?resolve(options.get('--game-site')):null;
const focus=options.get('--focus');if(focus&&!['gbuffer','gbuffer-uv','geometry-motion','layer','lighting','cube','shadow','ibl','game'].includes(focus))throw new Error('Unsupported --focus');
if(existsSync(output))throw new Error('Use a new report path.');
const checks=[],check=(name,passed,detail)=>{checks.push({name,passed,detail});if(!passed)throw new Error(name);};
const load=path=>JSON.parse(readFileSync(path,'utf8'));
const sha=text=>createHash('sha256').update(text).digest('hex');
const byteBuffer=v=>ArrayBuffer.isView(v)?Buffer.from(v.buffer,v.byteOffset,v.byteLength):Buffer.from(v);
const sameBytes=(a,b)=>byteBuffer(a).equals(byteBuffer(b));
function rehash(m) {
  const execution={geometryPrepassIds:m.geometryPrepassIds,passes:m.passes};if(m.materialPrograms)execution.materialPrograms=m.materialPrograms;
  if(m.gbuffer)execution.gbuffer=m.gbuffer;
  if(m.layers)execution.layers=m.layers;
  if(m.lightingBindings)execution.lightingBindings=m.lightingBindings;
  if(m.cubes)execution.cubes=m.cubes;
  if(m.shadows)execution.shadows=m.shadows;
  if(m.shadowBindings)execution.shadowBindings=m.shadowBindings;
  if(m.cubeBindings)execution.cubeBindings=m.cubeBindings;
  m.executionMetadataJson=JSON.stringify(execution);m.executionMetadataSha256=sha(m.executionMetadataJson);return m;
}
globalThis.GPUBufferUsage={MAP_READ:1,COPY_SRC:4,COPY_DST:8,INDEX:16,VERTEX:32,UNIFORM:64,STORAGE:128};
globalThis.GPUTextureUsage={COPY_SRC:1,COPY_DST:2,TEXTURE_BINDING:4,STORAGE_BINDING:8,RENDER_ATTACHMENT:16};
globalThis.GPUShaderStage={VERTEX:1,FRAGMENT:2,COMPUTE:4};
const nativeFetch=globalThis.fetch;
globalThis.fetch=async url=>new Response(readFileSync(fileURLToPath(url)),{status:200});
function fakeHost() {
  const descriptors=[],writes=[],groups=[],dispatches=[],copies=[],executions=[],renders=[],pipelines=[],textures=[],uploads=[];
  const host=new WebGpuAuthoringRenderer({}, {normalGuardReadbackBytes:0,authoringFrames:0,revision:0});
  host.width=97;host.height=65;host.meshes=[];host.ids={createView:()=>({kind:'object-id'})};
  const owned=descriptor=>({descriptor,destroyed:false,bytes:new Uint8Array(descriptor.size||0),destroy(){this.destroyed=true;},createView(descriptor){return {texture:this,descriptor};}});
  host.device={limits:{maxBufferSize:268435456,maxStorageBufferBindingSize:134217728,maxUniformBufferBindingSize:65536,maxComputeWorkgroupsPerDimension:65535,maxTextureDimension2D:4096,maxTextureArrayLayers:256,maxSampledTexturesPerShaderStage:16,maxColorAttachments:8,maxColorAttachmentBytesPerSample:32},
    pushErrorScope(){},async popErrorScope(){if(this.nextScopeError){this.nextScopeError=false;return new Error('injected-post-failure');}return null;},
    createBuffer(d){descriptors.push(d);return owned(d);},createTexture(d){textures.push(d);return owned(d);},createSampler:d=>d,
    createShaderModule:d=>({...d,async getCompilationInfo(){return {messages:[]};}}),
    async createComputePipelineAsync(d){return {label:d.label,layout:d.layout,entryPoint:d.compute.entryPoint,module:d.compute.module,getBindGroupLayout:()=>({passId:d.label})};},
    async createRenderPipelineAsync(d){pipelines.push(d);return {label:d.label,getBindGroupLayout:()=>({passId:d.label})};},
    createBindGroupLayout:d=>d,createPipelineLayout:d=>d,
    createBindGroup(d){groups.push(d);return d;},
    createCommandEncoder(){
      const actions=[];return {
        beginRenderPass(d){const record={descriptor:d,pipelines:[],draws:0,drawCommands:[]};renders.push(record);let pipeline,index;const bindGroups=[],vertices=[];
          return {setPipeline(p){record.pipelines.push(p.label);pipeline=p;},setBindGroup(i,g){bindGroups[i]=g;},setVertexBuffer(i,buffer,offset,size){vertices[i]={buffer,offset,size};},
            setViewport(...args){record.viewport=args;},setScissorRect(...args){record.scissor=args;},setIndexBuffer(buffer,format){index={buffer,format};},drawIndexed(...args){record.draws++;record.drawCommands.push({pipeline,groups:bindGroups.slice(),vertices:vertices.slice(),index,args});},draw(){},end(){if(d.label?.startsWith('shadow-'))actions.push(()=>{for(const a of d.colorAttachments){a.view.texture.writeStamp=(a.view.texture.writeStamp||0)+1;a.view.texture.lastShadowDraws=record.draws;}});}};},
        beginComputePass(d={}){let group,pipeline;const boundGroups=[];return {setPipeline(p){pipeline=p;},setBindGroup(i,g){boundGroups[i]=g;if(i===0)group=g;},dispatchWorkgroups(){dispatches.push(d.label);},end(){
          if(!group)return;const bindings=pipeline.entryPoint==='gbufferLightingMain'?[0]:d.label==='common-extract'||d.label==='tone'?[3]:[2,4];
          if(d.label?.startsWith('validate:')||d.label==='current-device-depth')return;
          actions.push(()=>executions.push({label:d.label,groups:boundGroups,arena:group.entries.find(e=>e.resource.buffer?.descriptor.label==='read-only-sample-arena')?.resource.buffer.bytes.slice()}));
          for(const entry of group.entries)if(bindings.includes(entry.binding)&&entry.resource.buffer){const target=entry.resource.buffer;
            actions.push(()=>target.bytes.fill((target.bytes[0]+1)%255||1));}
        }};},
        copyBufferToBuffer(source,from,target,to,size){copies.push({source,from,target,to,size});actions.push(()=>target.bytes.set(source.bytes.slice(from,from+size),to));},
        finish(){return actions;}
      };
    },
    queue:{writeTexture(destination,data,layout,size){uploads.push({destination,bytes:data.slice(),layout,size});},writeBuffer(buffer,offset,data){const bytes=new Uint8Array(data.buffer??data,data.byteOffset??0,data.byteLength);buffer.bytes.set(bytes,offset);writes.push({buffer,offset,bytes:bytes.slice()});},
      submit(commands){for(const actions of commands)for(const action of actions)action();},async onSubmittedWorkDone(){}}
  };
  host.uniform=owned({size:208});host.instances=owned({size:5120});
  for(const name of ['hdr','ids','depth'])host[name]=owned({size:0});
  host.forward={getBindGroupLayout:()=>({})};host.forwardVertex={buffers:[]};host.frameGroup={};host.materialGroup={};
  host.present={getBindGroupLayout:()=>({})};host.context={configure(){}};host.format='rgba8unorm';host.report.resizeCount=0;
  return {host,descriptors,writes,groups,dispatches,copies,executions,renders,pipelines,textures,uploads};
}
let report={status:'failed',scope:'Host JSON/ABI and real JavaScript executor with fake device; no GPU execution claim',focus:focus||'all',checks};
try {
  if(!focus){
  const fixtures=['plan','resource-layout-aliases','resource-layout-packed-pair','compute-reuse','compute-reuse-view','resource-arena','resource-arena-color','shader-ir'];
  for(const fixture of fixtures) {
    const file=join(site,fixture,'authoring.manifest.json'),m=load(file);
    for(let i=0;i<m.passes.length;i++)if(m.passes[i].artifact)check('layout-derived/'+fixture+'/'+m.passes[i].id,
      !!validatePassResourceLayout(m.plan.passes[i],m.passes[i]));
    const {host,descriptors,writes,groups}=fakeHost(),owner=await host.prepare(m,pathToFileURL(file));
    owner.view=new Float32Array(44);
    if(fixture==='resource-layout-aliases'){
      owner.setUniform('aliases','gain',new Float32Array([9]));owner.setUniform('aliases','bias',new Float32Array([11,22,33]));
      owner.setUniform('aliases','shift',new Float64Array([-.5,.25]));
    }
    for(const pass of owner.passes.values())if(pass.metadata.artifact) {
      const group=owner.group(pass),metadata=pass.metadata;
      check('uniform-allocation/'+fixture+'/'+pass.recipe.id,pass.values.descriptor.size===passUniformByteSize(metadata)
        &&!!(pass.values.descriptor.usage&GPUBufferUsage.UNIFORM)&&!(pass.values.descriptor.usage&GPUBufferUsage.STORAGE));
      check('one-entry-per-physical-binding/'+fixture+'/'+pass.recipe.id,new Set(group.entries.map(e=>e.binding)).size===group.entries.length);
      const data=new Float32Array(pass.values.bytes.buffer);
      if(fixture==='resource-layout-aliases')check('dense-scalar-upload-crosses-vec4-boundary-with-zero-padding',
        JSON.stringify(Array.from(data.slice(0,6)))===JSON.stringify([9,11,22,33,-.5,.25])
        &&data.slice(metadata.uniformFloatCount+metadata.samples.length*16+(metadata.viewUniformFloatCount||0)).every(v=>v===0));
      check('logical-sampler-metadata/'+fixture+'/'+pass.recipe.id,metadata.samples.every(s=>data[s.uniformOffset+3]===Number(s.filter==='Linear')
        &&data[s.uniformOffset+4]===Number(s.address==='Repeat')));
    }
    await owner.dispose();check('candidate-cleanup/'+fixture,host.owned.size===0&&host.resourceBytes.size===0);
  }
  const file=join(site,'resource-layout-aliases','authoring.manifest.json'),valid=load(file);
  const mutations=[
    ['split-same-resource',m=>{m.passes[0].samples[1].binding=6;}],
    ['uniform-size',m=>{m.passes[0].resourceLayout.uniformByteSize+=16;}],
    ['uniform-storage-kind',m=>{m.passes[0].artifact.bindings.find(b=>b.binding===3).kind='read-only-storage-buffer';}],
    ['uniform-reflection-size',m=>{m.passes[0].artifact.bindings.find(b=>b.binding===3).minBindingSize-=16;}],
    ['motion-collision',m=>{m.passes[0].motionTableBinding=5;}],
    ['physical-count',m=>{m.passes[0].resourceLayout.sampleBindingCount++;}],
    ['logical-uniform-offset',m=>{m.passes[0].samples[1].uniformOffset=m.passes[0].samples[0].uniformOffset;}],
    ['unknown-layout-abi',m=>{m.passes[0].resourceLayout.abi='unimplemented-layout';}]
  ];
  for(const [name,mutate] of mutations) {
    const m=structuredClone(valid);mutate(m);rehash(m);const {host,descriptors}=fakeHost();let error;
    try{await host.prepare(m,pathToFileURL(file));}catch(e){error=e.message;}
    check('rehashed-forgery-before-allocation/'+name,error?.includes('WEBGPU_AUTHORING_RESOURCE_LAYOUT')&&descriptors.length===0&&!host.preparing,error);
  }
  const wrongAlias=structuredClone(valid);wrongAlias.plan.passes[0].samples.alias1.resource='different-logical-resource';
  wrongAlias.passes[0].samples.find(s=>s.name==='alias1').resource='different-logical-resource';
  wrongAlias.passes[0].resourceLayout.sampleBindingCount++;wrongAlias.passes[0].resourceLayout.storageBufferBindings++;
  wrongAlias.passes[0].motionTableBinding++;let aliasError;
  try{validatePassResourceLayout(wrongAlias.plan.passes[0],wrongAlias.passes[0]);}catch(e){aliasError=e.message;}
  check('distinct-logical-resource-cannot-share-binding',aliasError==='WEBGPU_AUTHORING_RESOURCE_LAYOUT',aliasError);
  const insufficient=structuredClone(valid),{host:limited,descriptors}=fakeHost();
  limited.device.limits.maxUniformBufferBindingSize=16;let limitError;
  try{await limited.prepare(insufficient,pathToFileURL(file));}catch(e){limitError=e.message;}
  check('uniform-device-limit-before-allocation',limitError==='WEBGPU_AUTHORING_UNIFORM_LIMIT'&&descriptors.length===0,limitError);

  const arenaFile=join(site,'resource-arena','authoring.manifest.json'),arenaManifest=load(arenaFile);
  const arenaMetadata=arenaManifest.passes.filter(p=>p.resourceLayout?.readOnlyArena);
  check('arena-eight-distinct-samples-share-one-binding',arenaMetadata.length===2&&arenaMetadata.every(p=>p.resourceLayout.storageBufferBindings===4
    &&p.resourceLayout.readOnlyArena.resources.length===8&&new Set(p.samples.map(s=>s.binding)).size===1));
  for(const [name,mutate] of [
    ['omit-layout',m=>{delete m.passes.find(p=>p.id==='arena-pair').resourceLayout;}],
    ['downgrade-to-v1',m=>{m.passes.find(p=>p.id==='arena-pair').resourceLayout.abi='webgpu-resource-layout-v1';}],
    ['wrong-arena-order',m=>{m.passes.find(p=>p.id==='arena-pair').resourceLayout.readOnlyArena.resources.reverse();}],
    ['wrong-arena-binding',m=>{m.passes.find(p=>p.id==='arena-pair').resourceLayout.readOnlyArena.binding++;}],
    ['omit-arena',m=>{delete m.passes.find(p=>p.id==='arena-pair').resourceLayout.readOnlyArena;}]
  ]){
    const m=structuredClone(arenaManifest);mutate(m);rehash(m);const {host,descriptors}=fakeHost();let error;
    try{await host.prepare(m,pathToFileURL(arenaFile));}catch(e){error=e.message;}
    check('arena-forgery-before-allocation/'+name,error==='WEBGPU_AUTHORING_RESOURCE_LAYOUT'&&descriptors.length===0,error);
  }
  for(const [name,mutate,expected] of [
    ['device-size',(host,m)=>{host.device.limits.maxStorageBufferBindingSize=160;},'WEBGPU_AUTHORING_ARENA_LIMIT'],
    ['owner-budget',(host,m)=>{host.width=1000;host.height=2110;for(const b of m.plan.buffers.slice(0,8)){b.extent={width:256,height:256};b.format='Rgba32Float';}
      m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);},'WEBGPU_AUTHORING_OWNER_BUDGET']
  ]){
    const m=structuredClone(arenaManifest),{host,descriptors}=fakeHost();let error;
    // Use a tiny render extent so the arena, rather than a color Buffer, reaches the device limit.
    host.width=2;host.height=2;
    mutate(host,m);
    try{await host.prepare(m,pathToFileURL(arenaFile));}catch(e){error=e.message;}
    check('arena-budget-before-allocation/'+name,error===expected&&descriptors.length===0,error);
  }
  const bigSlices=readOnlyArenaSlices({resourceLayout:{readOnlyArena:{binding:5,resources:['large','tail']}}},
    new Map([['large',{bytes:4*(65536+1)}],['tail',{bytes:4}]]));
  const bigBase=bigSlices.slices[1].baseWord,low=Math.fround(bigBase%65536),high=Math.fround(Math.floor(bigBase/65536));
  check('arena-large-base-two-exact-f32-lanes',high>0&&low+high*65536===bigBase&&bigSlices.slices[1].byteOffset%16===0);

  const af=fakeHost(),ao=await af.host.prepare(arenaManifest,pathToFileURL(arenaFile));af.host.authoring=ao;ao.receiptValid=async()=>{};
  const arenaFrame={uniform:Array(52).fill(0),instances:[]};for(const start of [0,16])for(let i=0;i<4;i++)arenaFrame.uniform[start+i*5]=1;
  const adraw=async()=>{af.copies.length=0;af.dispatches.length=0;af.executions.length=0;await af.host.drawOwned(ao,arenaFrame,false);return af.copies.filter(c=>c.target===ao.readOnlyArena);};
  const arenaContentsMatchAccepted=id=>{
    const pass=ao.passes.get(id),execution=af.executions.find(e=>e.label===id);
    return pass.arena.slices.every(s=>sameBytes(execution.arena.slice(s.byteOffset,s.byteOffset+s.bytes),ao.resources.get(s.resource).front.bytes));
  };
  const coldCopies=await adraw();
  check('arena-owner-shares-one-scratch-for-two-passes',af.descriptors.filter(d=>d.label==='read-only-sample-arena').length===1
    &&ao.readOnlyArena.descriptor.size===Math.max(...arenaMetadata.map(m=>ao.passes.get(m.id).arena.bytes)));
  check('arena-copy-producer-before-pair-and-next-consumer',coldCopies.length===16&&arenaContentsMatchAccepted('arena-pair')&&arenaContentsMatchAccepted('arena-consumer'));
  check('arena-mixed-format-slices-and-padding',ao.passes.get('arena-pair').arena.slices.slice(0,3).map(s=>s.bytes).join(',')==='4,16,64'
    &&ao.passes.get('arena-pair').arena.slices[1].byteOffset===16);
  check('arena-logical-samplers-have-independent-base-and-filter',arenaMetadata.every(m=>{
    const pass=ao.passes.get(m.id),values=new Float32Array(pass.values.bytes.buffer);
    return m.samples.every(s=>{const slice=pass.arena.slices.find(a=>a.resource===s.resource);return values[s.uniformOffset+6]+values[s.uniformOffset+7]*65536===slice.baseWord
      &&values[s.uniformOffset+3]===Number(s.filter==='Linear')&&values[s.uniformOffset+4]===Number(s.address==='Repeat');});
  }));
  const pairAccepted=ao.resources.get(arenaManifest.plan.passes.find(p=>p.id==='arena-pair').output).front;
  check('arena-unchanged-chain-skips-copies',(await adraw()).length===0&&!af.dispatches.includes('arena-pair')&&!af.dispatches.includes('arena-consumer')
    &&ao.resources.get(arenaManifest.plan.passes.find(p=>p.id==='arena-pair').output).front===pairAccepted);
  ao.setUniform('lut7','gain',[20]);const changedCopies=await adraw();
  check('arena-mixed-reused-front-and-updated-candidate',changedCopies.length===16&&af.dispatches.includes('lut7')&&!af.dispatches.includes('lut0')
    &&arenaContentsMatchAccepted('arena-pair')&&arenaContentsMatchAccepted('arena-consumer'));
  const beforeArenaFailure=JSON.stringify(ao.reuse.inspect()),fronts=new Map([...ao.resources].map(([id,r])=>[id,{front:r.front,bytes:r.front.bytes.slice()}]));
  ao.setUniform('lut7','gain',[21]);af.host.device.nextScopeError=true;let arenaFailure;
  try{await adraw();}catch(e){arenaFailure=e.message;}
  check('arena-failure-keeps-fronts-pair-and-generations',arenaFailure==='injected-post-failure'&&JSON.stringify(ao.reuse.inspect())===beforeArenaFailure
    &&[...ao.resources].every(([id,r])=>r.front===fronts.get(id).front&&sameBytes(r.front.bytes,fronts.get(id).bytes))&&!af.host.busy,arenaFailure);
  ao.setUniform('lut7','gain',[20]);check('arena-revert-after-failure-reuses-accepted-chain',(await adraw()).length===0);
  ao.setUniform('lut7','gain',[21]);check('arena-retry-copies-current-and-commits', (await adraw()).length===16&&arenaContentsMatchAccepted('arena-pair')
    &&arenaContentsMatchAccepted('arena-consumer'));
  await ao.dispose();check('arena-scratch-and-logical-resources-reclaimed',af.host.owned.size===0&&af.host.resourceBytes.size===0&&ao.readOnlyArena.destroyed);
  const colorArenaFile=join(site,'resource-arena-color','authoring.manifest.json'),colorAf=fakeHost();
  const colorAo=await colorAf.host.prepare(load(colorArenaFile),pathToFileURL(colorArenaFile));colorAf.host.authoring=colorAo;colorAo.receiptValid=async()=>{};
  await colorAf.host.drawOwned(colorAo,arenaFrame,false);
  const colorPass=colorAo.passes.get('color-arena'),colorExecution=colorAf.executions.find(e=>e.label==='color-arena');
  check('arena-color-shader-copies-scene-and-current-frame-producers',colorPass.arena.slices.length===8&&colorPass.arena.slices.every(s=>sameBytes(
    colorExecution.arena.slice(s.byteOffset,s.byteOffset+s.bytes),colorAo.resources.get(s.resource).front.bytes)));
  await colorAo.dispose();check('arena-color-candidate-reclaimed',colorAf.host.owned.size===0&&colorAf.host.resourceBytes.size===0);

  const fxaaFile=join(site,'fxaa','authoring.manifest.json'),fxaaManifest=load(fxaaFile);
  const fxaaMetadata=fxaaManifest.passes.find(p=>p.kind==='fxaa'),fxaaRecipe=fxaaManifest.plan.passes.find(p=>p.kind==='fxaa');
  validatePostKernel(fxaaRecipe,fxaaMetadata);
  check('fxaa-owned-builtin-kernel-has-three-exact-bindings',fxaaMetadata.artifact.bindings.map(b=>b.binding).join(',')==='1,2,31');
  for(const [name,mutate] of [
    ['unknown-kernel',m=>{m.passes.find(p=>p.kind==='fxaa').kernelAbi='unknown';}],
    ['wrong-parameter-size',m=>{m.passes.find(p=>p.kind==='fxaa').artifact.bindings.find(b=>b.binding===31).minBindingSize=32;}],
    ['wrong-input-kind',m=>{m.passes.find(p=>p.kind==='fxaa').artifact.bindings.find(b=>b.binding===1).kind='storage-buffer';}],
    ['wrong-group-size',m=>{m.passes.find(p=>p.kind==='fxaa').artifact.requiredLimits.workgroupX=16;}],
    ['invented-resource-layout',m=>{m.passes.find(p=>p.kind==='fxaa').resourceLayout={abi:'webgpu-resource-layout-v1'};}],
    ['fake-compact-color-producer',m=>{const p=m.plan.passes[0];p.kind='copy';m.passes[0].kind='copy';m.plan.buffers=[{id:'wrong',resource:p.output,extent:{width:1,height:1},usage:15,lifetime:'Retained',format:'R32Float'}];
      m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);} ],
    ['linear-input',m=>{m.plan.passes.find(p=>p.kind==='fxaa').input='extracted';m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);}]
  ]){
    const m=structuredClone(fxaaManifest);mutate(m);rehash(m);const {host,descriptors}=fakeHost();let error;
    try{await host.prepare(m,pathToFileURL(fxaaFile));}catch(e){error=e.message;}
    check('fxaa-forgery-before-allocation/'+name,error==='WEBGPU_POST_KERNEL_ABI'&&descriptors.length===0,error);
  }
  const ff=fakeHost(),fo=await ff.host.prepare(fxaaManifest,pathToFileURL(fxaaFile));ff.host.authoring=fo;fo.receiptValid=async()=>{};
  await ff.host.drawOwned(fo,arenaFrame,false);
  const fxaaPass=fo.passes.get('fxaa'),fxaaGroup=ff.groups.findLast(g=>g.layout.passId==='fxaa'),parameterWords=new Uint32Array(fxaaPass.params.bytes.buffer);
  check('fxaa-dispatches-after-tone-with-owned-input-and-output',ff.dispatches.filter(x=>['tone','fxaa'].includes(x)).join(',')==='tone,fxaa'
    &&fxaaGroup.entries.find(e=>e.binding===1).resource.buffer===fo.resources.get(fxaaRecipe.input).front
    &&fxaaGroup.entries.find(e=>e.binding===2).resource.buffer===fo.resources.get(fxaaRecipe.output).front
    &&parameterWords.slice(0,4).join(',')==='97,65,97,65');
  const fxaaFront=fo.resources.get(fxaaRecipe.output).front,fxaaBytes=fxaaFront.bytes.slice(),fxaaFrames=fo.frames;
  ff.host.device.nextScopeError=true;let fxaaFailure;
  try{await ff.host.drawOwned(fo,arenaFrame,false);}catch(e){fxaaFailure=e.message;}
  check('fxaa-failed-frame-retains-accepted-output-and-unlocks',fxaaFailure==='injected-post-failure'&&fo.frames===fxaaFrames
    &&fo.resources.get(fxaaRecipe.output).front===fxaaFront&&sameBytes(fxaaFront.bytes,fxaaBytes)&&!ff.host.busy,fxaaFailure);
  await ff.host.drawOwned(fo,arenaFrame,false);check('fxaa-retries-and-commits-next-output',fo.frames===fxaaFrames+1&&fo.resources.get(fxaaRecipe.output).front!==fxaaFront);
  await fo.dispose();check('fxaa-buffers-and-candidate-reclaimed',ff.host.owned.size===0&&ff.host.resourceBytes.size===0);
  }

  const recordGBufferCheck=check;
  for(const uvVariant of ['geometry-motion','layer','lighting','cube','shadow','ibl','game'].includes(focus)?[]:focus==='gbuffer-uv'?[true]:focus==='gbuffer'?[false]:[false,...(uvSite?[true]:[])]){
  const check=(name,passed,detail)=>recordGBufferCheck(uvVariant?name.replace(/^gbuffer-/, 'gbuffer-uv-'):name,passed,detail);
  const fixtureRoot=uvVariant?(uvSite||site):gbufferSite,fixture=uvVariant?'gbuffer-uv':'gbuffer';
  const gbufferFile=join(fixtureRoot,fixture,'authoring.manifest.json'),gbufferManifest=load(gbufferFile);
  const replan=m=>{m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);return rehash(m);};
  const lightingMetadata=gbufferManifest.passes.find(p=>p.kind==='gbuffer-lighting');
  check('gbuffer-artifact-reflects-one-storage-and-four-mrt',lightingMetadata.artifact.requiredLimits.storageBuffersPerStage===1
    &&gbufferManifest.gbuffer.defaultArtifact.fragmentOutputs.map(o=>o.format).join(',')==='float32x4,float32x4,float32x4,uint32');
  for(const [name,mutate] of [
    ['layout-half-precision',m=>{m.gbuffer.layout.attachments[0].format='RGBA32_SFLOAT';}],
    ['layout-clear',m=>{m.gbuffer.layout.attachments[0].clear[0]=1;}],
    ['missing-producer',m=>{delete m.gbuffer;}],
    ['guide-resource',m=>{m.gbuffer.guidesResourceId='forged-guides';}],
    ['vertex-source-abi',m=>{m.gbuffer.vertexArtifact.sourceBindingAbi+='forged';}],
    ['identity-type',m=>{m.gbuffer.guidesArtifact.bindings.find(b=>b.group===0&&b.binding===3).wgslType='texture_2d<f32>';}],
    ['view-byte-size',m=>{m.gbuffer.guidesArtifact.bindings.find(b=>b.group===0&&b.binding===1).minBindingSize=160;}],
    ['missing-plane',m=>{m.gbuffer.guidesArtifact.bindings=m.gbuffer.guidesArtifact.bindings.filter(b=>b.group!==0||b.binding!==5);}],
    ['lighting-uniform-slot',m=>{m.passes.find(p=>p.kind==='gbuffer-lighting').uniforms[1].offset=1;}],
    ['default-texture',m=>{m.gbuffer.defaultArtifact.bindings.push({group:2,binding:1,kind:'sampled-texture',wgslType:'texture_2d<f32>',minBindingSize:0});}],
    ['material-undeclared-texture',m=>{m.materialPrograms[0].artifact.bindings.push({group:2,binding:1,kind:'sampled-texture',wgslType:'texture_2d<f32>',minBindingSize:0});}],
    ['reserved-guide-writer',m=>{m.plan.passes[1].output=m.gbuffer.guidesResourceId;replan(m);}],
    ['guide-prepass',m=>{m.geometryPrepassIds.push('surface-consumer');}],
    ['surface-reuse',m=>{m.plan.passes[1].updateMode='WhenInputsChange';replan(m);}],
    ['forward-color-unproduced',m=>{m.plan.passes[1].input='extracted';replan(m);}],
    ['lighting-required',m=>{m.plan.passes[0].kind='shader';replan(m);}],
    ['lighting-uniform-capacity',m=>{
      const r=m.plan.passes[0],a=m.passes[0];r.program.nodes=r.program.nodes.filter(n=>n.operation!=='Uniform');r.uniforms={};a.uniforms=[];
      for(let i=0;i<17;i++){const name='u'+String(i).padStart(2,'0');r.program.nodes.push({operation:'Uniform',name,type:'Float'});r.uniforms[name]=[1];a.uniforms.push({name,offset:i*4,count:1});}
      a.uniformFloatCount=17;replan(m);
    }],...(uvVariant?[
      ['split-raster-abi',m=>{delete m.gbuffer.rasterAbi;}],
      ['uv-half-precision',m=>{m.gbuffer.layout.attachments[3].format='RGBA16_SFLOAT';}],
      ['uv-producer-required',m=>{delete m.gbuffer.surfaceUvArtifact;}],
      ['uv-reader-plane',m=>{m.gbuffer.surfaceUvArtifact.bindings=m.gbuffer.surfaceUvArtifact.bindings.filter(b=>b.group!==0||b.binding!==7);}],
      ['uv-fragment-output',m=>{m.gbuffer.defaultSurfaceUvArtifact.fragmentOutputs[0].format='float32x4';}],
      ['uv-identity-type',m=>{m.gbuffer.defaultSurfaceUvArtifact.bindings.find(b=>b.group===3&&b.binding===0).wgslType='texture_2d<f32>';}],
      ['uv-material-source-abi',m=>{m.materialPrograms[0].surfaceUvArtifact.sourceBindingAbi+='forged';}],
      ['reserved-uv-writer',m=>{m.plan.passes[1].output=m.gbuffer.surfaceUvResourceId;replan(m);}],
      ['uv-undeclared-material-texture',m=>{m.materialPrograms[0].surfaceUvArtifact.bindings.push({group:2,binding:1,kind:'sampled-texture',wgslType:'texture_2d<f32>',minBindingSize:0});}]
    ]:[])
  ]){
    const m=structuredClone(gbufferManifest);mutate(m);rehash(m);const gf=fakeHost();let error;
    try{await gf.host.prepare(m,pathToFileURL(gbufferFile));}catch(e){error=e.message;}
    check('gbuffer-forgery-before-allocation/'+name,error?.startsWith('WEBGPU_GBUFFER_ABI')&&gf.descriptors.length===0&&gf.textures.length===0,error);
  }
  for(const [name,limit,value] of [['mrt-count','maxColorAttachments',3],['mrt-bytes','maxColorAttachmentBytesPerSample',27],['uniform-size','maxUniformBufferBindingSize',256]]){
    const gf=fakeHost();gf.host.device.limits[limit]=value;let error;
    try{await gf.host.prepare(gbufferManifest,pathToFileURL(gbufferFile));}catch(e){error=e.message;}
    check('gbuffer-device-limit-before-allocation/'+name,error==='WEBGPU_GBUFFER_ABI: device limits'&&!gf.descriptors.length&&!gf.textures.length,error);
  }
  const hugeGf=fakeHost();hugeGf.host.width=hugeGf.host.height=2048;let hugeGbufferError;
  try{await hugeGf.host.prepare(gbufferManifest,pathToFileURL(gbufferFile));}catch(e){hugeGbufferError=e.message;}
  check('gbuffer-owned-plane-and-double-buffer-budget-before-allocation',hugeGbufferError==='WEBGPU_AUTHORING_OWNER_BUDGET'&&!hugeGf.descriptors.length&&!hugeGf.textures.length,hugeGbufferError);
  if(uvVariant)for(const [name,limit,value] of [['bind-groups','maxBindGroups',3],['reader-textures','maxSampledTexturesPerShaderStage',5]]){
    const f=fakeHost();f.host.device.limits[limit]=value;let error;try{await f.host.prepare(gbufferManifest,pathToFileURL(gbufferFile));}catch(e){error=e.message;}
    check('gbuffer-split-limit-before-allocation/'+name,error==='WEBGPU_GBUFFER_ABI: split raster device limits'&&!f.descriptors.length&&!f.textures.length,error);
  }
  const validatedGBufferScene=await validateScenePacket(load(join(fixtureRoot,fixture,'scene.packet.json')));
  const gf=fakeHost(),gh=gf.host,scene=validatedGBufferScene.scene,frame=scene.frame;
  if(uvVariant){gh.device.limits.maxColorAttachments=4;gh.device.limits.maxColorAttachmentBytesPerSample=28;}
  validateSceneAgainstPlan(scene,gbufferManifest);
  const singularGBufferScene=structuredClone(scene);singularGBufferScene.frame.uniform.fill(0,0,16);let singularGBufferError;
  try{validateSceneAgainstPlan(singularGBufferScene,gbufferManifest);}catch(e){singularGBufferError=e.message;}
  check('gbuffer-scene-camera-rejected-without-explicit-view-nodes',singularGBufferError==='WEBGPU_VIEW_CAMERA',singularGBufferError);
  gh.meshes=scene.meshes.map(m=>({name:m.name,vertexCount:m.vertices.length/8,count:m.indices.length,vertex:{},index:{}}));
  const externalMaterials=new Map(scene.materials.map(m=>{let program=null;
    if(m.program){const uniform=gh.device.createBuffer({size:m.program.uniformBytes.length});gh.device.queue.writeBuffer(uniform,0,new Uint8Array(m.program.uniformBytes));
      program={definition:m.program,uniform,textures:new Map()};}
    return [m.id,{group:{},program}];
  }));
  gh.sceneAssets={scene,materials:externalMaterials,logicalBytes:0};
  const go=await gh.prepare(gbufferManifest,pathToFileURL(gbufferFile));gh.authoring=go;go.receiptValid=async()=>{};
  await gh.drawOwned(go,frame,false);
  const gp=go.passes.get('lighting'),guidesId=go.manifest.gbuffer.guidesResourceId;
  const surfaceHistory=go.histories.find(h=>h.definition.id==='surface-history');
  check('gbuffer-lighting-stores-common-history-after-acceptance',surfaceHistory?.definition.source===gp.recipe.output
    &&surfaceHistory.valid&&surfaceHistory.frames===1&&sameBytes(surfaceHistory.front.bytes,go.resources.get(gp.recipe.output).front.bytes)
    &&gf.copies.some(c=>c.source===go.resources.get(gp.recipe.output).front&&c.target===surfaceHistory.front&&c.from===0&&c.to===0&&c.size===surfaceHistory.bytes));
  const raster=gf.renders.find(r=>r.descriptor.label==='common-gbuffer');
  check('gbuffer-mrt-clears-and-draws-default-and-author-material',raster.descriptor.colorAttachments.length===4
    &&raster.descriptor.colorAttachments.every(a=>a.clearValue.every(v=>v===0))&&raster.descriptor.depthStencilAttachment.depthClearValue===1
    &&raster.draws===frame.instances.length&&raster.pipelines.includes('gbuffer-default')&&raster.pipelines.includes('gbufferSurface')
    &&gf.pipelines.filter(p=>!p.label.endsWith('-surface-uv')).every(p=>p.fragment.targets.map(t=>t.format).join(',')==='rgba16float,rgba16float,rgba16float,r32uint'));
  check('gbuffer-planes-use-render-and-sample-usage',go.gbuffer.planes.length===3&&go.gbuffer.planes.every(t=>t.descriptor.format==='rgba16float'
    &&t.descriptor.size.join(',')==='97,65'&&(t.descriptor.usage&GPUTextureUsage.RENDER_ATTACHMENT)&&(t.descriptor.usage&GPUTextureUsage.TEXTURE_BINDING)));
  check('gbuffer-depth-guides-lighting-order',gf.dispatches.indexOf('current-device-depth')<gf.dispatches.indexOf('gbuffer-guides')
    &&gf.dispatches.indexOf('gbuffer-guides')<gf.dispatches.indexOf('lighting')&&gf.dispatches.indexOf('lighting')<gf.dispatches.indexOf('surface-consumer')
    &&!gf.dispatches.includes('common-extract'));
  const lightExecution=gf.executions.find(e=>e.label==='lighting'),guideExecution=gf.executions.find(e=>e.label==='gbuffer-guides');
  const binding=(execution,index)=>execution.groups[0].entries.find(e=>e.binding===index).resource;
  check('gbuffer-reader-same-frame-depth-identity-and-every-plane',[lightExecution,guideExecution].every(e=>binding(e,2).texture===go.depthAccepted
    &&binding(e,3).texture===gh.ids&&go.gbuffer.planes.every((t,i)=>binding(e,4+i).texture===t)));
  const lightValues=new Float32Array(gp.values.bytes.buffer),expectedView=currentViewUniforms(frame,97,65);
  check('gbuffer-view-176-and-slot-uniform-320-with-zero-padding',go.gbuffer.view.bytes.byteLength===176&&sameBytes(go.gbuffer.view.bytes,new Uint8Array(expectedView.buffer))
    &&gp.values.bytes.byteLength===320&&lightValues[0]===1&&lightValues.slice(1,4).every(v=>v===0)
    &&lightValues.slice(4,7).every((v,i)=>v===Math.fround([1,.8,.6][i]))&&lightValues.slice(7).every(v=>v===0)
    &&new Uint32Array(go.gbuffer.extent.bytes.buffer).join(',')==='97,65,0,0');
  const guidePass=go.passes.get('surface-consumer'),guideGroup=gf.groups.findLast(g=>g.layout.passId==='surface-consumer');
  const normalAndRoughness=guidePass.metadata.samples.filter(s=>s.kind!=='surfaceUvBuffer');
  check('gbuffer-normal-and-roughness-read-one-decoded-guide-resource',normalAndRoughness.length===2
    &&normalAndRoughness.every(s=>guideGroup.entries.find(e=>e.binding===s.binding).resource.buffer===go.resources.get(guidesId).front));
  if(uvVariant){
    const g=go.gbuffer,uvRaster=gf.renders.find(r=>r.descriptor.label==='common-gbuffer-surface-uv'),uvPipelines=gf.pipelines.filter(p=>p.label.endsWith('-surface-uv'));
    check('gbuffer-split-keeps-32-bit-uv-and-private-less-depth',g.surfaceUv.descriptor.format==='rg32float'&&g.surfaceUvDepth.descriptor.format==='depth24plus'
      &&uvRaster.descriptor.colorAttachments.length===1&&uvRaster.descriptor.colorAttachments[0].view.texture===g.surfaceUv
      &&uvRaster.descriptor.depthStencilAttachment.view.texture===g.surfaceUvDepth&&g.surfaceUvDepth!==gh.depth&&uvRaster.descriptor.depthStencilAttachment.depthClearValue===1
      &&uvPipelines.length===2&&uvPipelines.every(p=>p.depthStencil.depthWriteEnabled&&p.depthStencil.depthCompare==='less'&&p.fragment.targets[0].format==='rg32float'));
    check('gbuffer-uv-replay-retains-vertex-index-instance-and-draw-order',uvRaster.drawCommands.length===raster.drawCommands.length
      &&uvRaster.drawCommands.every((u,i)=>{const a=raster.drawCommands[i];return u.index.buffer===a.index.buffer&&u.index.format===a.index.format&&JSON.stringify(u.args)===JSON.stringify(a.args)
        &&u.vertices.every((v,j)=>v.buffer===a.vertices[j].buffer&&v.offset===a.vertices[j].offset&&v.size===a.vertices[j].size)
        &&u.groups[0]===a.groups[0]&&u.groups[1]===a.groups[1]
        &&(u.groups[2].entries.length===a.groups[2].entries.length)&&u.groups[2].entries.every((b,j)=>b.resource.buffer===a.groups[2].entries[j].resource.buffer)
        &&u.groups[3].entries[0].resource.texture===gh.ids;})
      &&uvPipelines.every(p=>p.vertex.module===g.vertex&&p.vertex.entryPoint==='commonMaterialVertexMain'));
    const uvExecution=gf.executions.find(e=>e.label==='gbuffer-surface-uv');
    check('gbuffer-uv-shared-readers-bind-full-precision-plane',[lightExecution,guideExecution,uvExecution].every(e=>binding(e,7).texture===g.surfaceUv)
      &&gf.dispatches.indexOf('gbuffer-surface-uv')<gf.dispatches.indexOf('surface-consumer'));
    const sample=guidePass.metadata.samples.find(s=>s.kind==='surfaceUvBuffer'),uvResource=go.resources.get(g.metadata.surfaceUvResourceId);
    check('gbuffer-uv-owned-accepted-buffer-and-consumer-binding',!!sample&&uvResource.channels===4&&uvResource.front!==uvResource.back
      &&guideGroup.entries.find(e=>e.binding===sample.binding).resource.buffer===uvResource.front&&go.guardInputs.some(x=>x.id===uvResource.id));
  }
  go.setUniform('lighting','gain',[2]);await gh.drawOwned(go,frame,false);
  check('gbuffer-author-uniform-update-reruns-reader',new Float32Array(gp.values.bytes.buffer)[0]===2&&go.frames===2);
  const beforeGbufferFailure=new Map([...go.resources].map(([id,r])=>[id,{front:r.front,bytes:r.front.bytes.slice()}])),acceptedDepth=go.depthAccepted,acceptedFrames=go.frames;
  const acceptedHistory=JSON.stringify(gh.inspectHistory()),acceptedGeneration=go.generation;
  gh.device.nextScopeError=true;let gbufferFailure;
  try{await gh.drawOwned(go,frame,false);}catch(e){gbufferFailure=e.message;}
  check('gbuffer-error-scope-keeps-all-fronts-depth-and-unlocks',gbufferFailure==='injected-post-failure'&&go.frames===acceptedFrames&&go.depthAccepted===acceptedDepth&&!gh.busy
    &&[...go.resources].every(([id,r])=>r.front===beforeGbufferFailure.get(id).front&&sameBytes(r.front.bytes,beforeGbufferFailure.get(id).bytes))
    &&JSON.stringify(gh.inspectHistory())===acceptedHistory&&go.generation===acceptedGeneration,gbufferFailure);
  let receipts=0;go.receiptValid=async()=>{if(++receipts===2)throw new Error('injected-gbuffer-finite');};let finiteGbufferError;
  try{await gh.drawOwned(go,frame,false);}catch(e){finiteGbufferError=e.message;}
  check('gbuffer-finite-rejection-keeps-all-accepted-fronts',finiteGbufferError==='injected-gbuffer-finite'&&go.frames===acceptedFrames&&!gh.busy
    &&[...go.resources].every(([id,r])=>r.front===beforeGbufferFailure.get(id).front&&sameBytes(r.front.bytes,beforeGbufferFailure.get(id).bytes))
    &&JSON.stringify(gh.inspectHistory())===acceptedHistory&&go.generation===acceptedGeneration,finiteGbufferError);
  go.receiptValid=async()=>{};await gh.drawOwned(go,frame,false);
  check('gbuffer-retry-commits-candidate-guides-and-lighting',go.frames===acceptedFrames+1&&go.resources.get(guidesId).front!==beforeGbufferFailure.get(guidesId).front);
  check('gbuffer-retry-advances-history-after-accepted-copy',surfaceHistory.frames===JSON.parse(acceptedHistory)[0].frames+1
    &&surfaceHistory.valid&&surfaceHistory.front!==beforeGbufferFailure.get(surfaceHistory.id).front
    &&sameBytes(surfaceHistory.front.bytes,go.resources.get(gp.recipe.output).front.bytes)&&go.generation===acceptedGeneration
    &&gf.copies.some(c=>c.source===go.resources.get(gp.recipe.output).front&&c.target===surfaceHistory.front&&c.size===surfaceHistory.bytes));
  const originalPrepare=gh.prepare.bind(gh);let rejectResize=true,resizeCandidate,resizeOwned;
  gh.prepare=async(...args)=>{const candidate=await originalPrepare(...args);resizeCandidate=candidate;resizeOwned=[...candidate.owned];
    candidate.receiptValid=async()=>{if(rejectResize)throw new Error('injected-gbuffer-resize');};return candidate;};
  const originalPlanes=[...go.gbuffer.planes,...(uvVariant?[go.gbuffer.surfaceUv,go.gbuffer.surfaceUvDepth]:[])];let resizeError;
  try{await gh.resizeTo(65,33,frame);}catch(e){resizeError=e.message;}
  check('gbuffer-failed-resize-restores-old-owner-and-extent',resizeError==='injected-gbuffer-resize'&&gh.authoring===go&&gh.width===97&&gh.height===65
    &&originalPlanes.every(t=>!t.destroyed)&&resizeOwned.length>0&&resizeOwned.every(t=>t.destroyed)&&!gh.busy&&!gh.applying,resizeError);
  rejectResize=false;await gh.resizeTo(65,33,frame);const resized=gh.authoring;
  check('gbuffer-successful-resize-owns-new-planes-and-reclaims-old',resized!==go&&go.disposed&&originalPlanes.every(t=>t.destroyed)
    &&resized.gbuffer.planes.every(t=>t.descriptor.size.join(',')==='65,33')&&gh.report.resizeCount===1);
  await resized.dispose();gh.dropAttachments(gh.sizeOwned);gh.sizeOwned.clear();
  check('gbuffer-owner-and-resize-attachments-reclaimed',gh.owned.size===0&&gh.resourceBytes.size===0&&resized.gbuffer.planes.every(t=>t.destroyed)
    &&[...externalMaterials.values()].every(m=>!m.program||!m.program.uniform.destroyed));
  }

  if(focus==='geometry-motion'||!focus&&motionSite){
    const fixtureRoot=motionSite||site,file=join(fixtureRoot,'geometry-motion','authoring.manifest.json'),manifest=load(file);
    const validated=await validateScenePacket(load(join(fixtureRoot,'geometry-motion','scene.packet.json'))),scene=validated.scene;
    validateSceneAgainstPlan(scene,manifest);
    const grid=manifest.plan.geometryInputs[0],meshId=grid.meshId,producer='geometry-vertices',motionId='geometry-motion',resolveId='geometry-resolve';
    // CPU contract for a non-dyadic grid. This is not a separately cooked executable manifest.
    const thirds=structuredClone(scene),thirdsManifest=structuredClone(manifest),thirdsMesh=thirds.meshes[0];
    thirdsManifest.plan.geometryInputs[0].worldGrid.width=4;thirdsManifest.plan.buffers.find(b=>b.resource===grid.resource).extent.width=8;
    thirdsMesh.vertices=[];thirdsMesh.indices=[];
    for(let y=0;y<3;y++)for(let x=0;x<4;x++)thirdsMesh.vertices.push(x*.4-.6,y*.5-.5,.3,0,0,1,Math.fround(x/3),y*.5);
    for(let y=0;y<2;y++)for(let x=0;x<3;x++){const a=y*4+x,b=a+4;thirdsMesh.indices.push(a,b,a+1,a+1,b,b+1);}
    validateSceneAgainstPlan(thirds,thirdsManifest);
    check('geometry-motion-cpu-grid-contract-accepts-exact-f32-thirds',thirdsMesh.vertices[14]===Math.fround(1/3));
    const configure=(fake,source=scene)=>{
      const host=fake.host;host.meshes=source.meshes.map(m=>({name:m.name,vertexCount:m.vertices.length/8,count:m.indices.length,vertex:{},index:{}}));
      const materials=new Map(source.materials.map(m=>{let program=null;
        if(m.program){const uniform=host.device.createBuffer({size:m.program.uniformBytes.length});host.device.queue.writeBuffer(uniform,0,new Uint8Array(m.program.uniformBytes));program={definition:m.program,uniform,textures:new Map()};}
        return [m.id,{group:{},program}];}));
      host.sceneAssets={scene:source,materials,logicalBytes:0,motionMeshHashes:new Map(source.meshes.map(m=>[m.name,sha(Buffer.concat([Buffer.from(new Float32Array(m.vertices).buffer),Buffer.from(new Uint32Array(m.indices).buffer)]))]))};
      return materials;
    };
    for(const [name,mutate,expected] of [
      ['uv',s=>{s.meshes[0].vertices[6]=.125;},'WEBGPU_WORLD_GRID_UV'],
      ['topology',s=>{[s.meshes[0].indices[0],s.meshes[0].indices[1]]=[s.meshes[0].indices[1],s.meshes[0].indices[0]];},'WEBGPU_WORLD_GRID_TOPOLOGY'],
      ['world',s=>{s.frame.instances[0].values[12]=.125;},'WEBGPU_WORLD_GRID_IDENTITY_INSTANCE'],
      ['object-id',s=>{s.frame.instances[0].objectId=8;},'WEBGPU_WORLD_GRID_IDENTITY_INSTANCE'],
      ['shared-mesh',s=>{s.frame.instances.push({...structuredClone(s.frame.instances[0]),objectId:9});},'WEBGPU_WORLD_GRID_IDENTITY_INSTANCE']
    ]){
      const bad=structuredClone(scene);mutate(bad);const fake=fakeHost();configure(fake,bad);fake.descriptors.length=0;let error;
      try{await fake.host.prepare(manifest,pathToFileURL(file));}catch(e){error=e.message;}
      check('geometry-motion-static-scene-before-owner-allocation/'+name,error===expected&&!fake.descriptors.length&&!fake.textures.length,error);
    }
    const malformed=structuredClone(manifest);malformed.plan.geometryInputs[0].worldGrid.width++;
    malformed.planCanonicalJson=JSON.stringify(malformed.plan);malformed.planSha256=sha(malformed.planCanonicalJson);rehash(malformed);
    const invalid=fakeHost();let layoutError;try{await invalid.host.prepare(malformed,pathToFileURL(file));}catch(e){layoutError=e.message;}
    check('geometry-motion-forged-grid-before-allocation',layoutError==='WEBGPU_WORLD_GRID_LAYOUT'&&!invalid.descriptors.length&&!invalid.textures.length,layoutError);
    const missing=fakeHost();let missingError;try{await missing.host.prepare(manifest,pathToFileURL(file));}catch(e){missingError=e.message;}
    check('geometry-motion-requires-owned-scene-before-allocation',missingError==='WEBGPU_WORLD_GRID_SCENE_REQUIRED'&&!missing.descriptors.length&&!missing.textures.length,missingError);
    const fake=fakeHost(),host=fake.host,external=configure(fake),owner=await host.prepare(manifest,pathToFileURL(file));host.authoring=owner;owner.receiptValid=async()=>{};
    const frame=structuredClone(scene.frame),numeric=owner.histories.find(h=>h.definition.space==='None'),viewHistory=owner.histories.find(h=>h.definition.resetScope==='View');
    const motionPass=owner.passes.get(motionId),guard=owner.guardInputs.find(g=>g.safe),guardWords=new Uint32Array(guard.params.bytes.buffer),guardFloats=new Float32Array(guard.params.bytes.buffer);
    check('geometry-motion-grid-guard-keeps-48-byte-abi-and-exact-uv',guard.params.bytes.length===48&&guardWords[0]===9&&guardWords[3]===1&&guardFloats[7]===3&&guardFloats[11]===3
      &&owner.guard.module.code.includes('values[j+6u],values[j+7u]')&&owner.guard.module.code.includes('==expected'));
    check('geometry-motion-cook-uses-physical-storage-budget',motionPass.metadata.motionTableBinding===8&&motionPass.metadata.artifact.requiredLimits.storageBuffersPerStage<=6
      &&manifest.geometryPrepassIds.join(',')===producer&&numeric.definition.resetScope==='Shared'&&numeric.width===6&&numeric.height===3);
    const draw=async()=>{fake.dispatches.length=0;fake.executions.length=0;fake.copies.length=0;fake.renders.length=0;await host.drawOwned(owner,frame,false);};
    const sampleBinding=(execution,kind)=>{const s=motionPass.metadata.samples.find(s=>s.kind===kind);return execution.groups[0].entries.find(e=>e.binding===s.binding).resource;};
    await draw();
    check('geometry-motion-cold-camera-and-cold-correspondence',owner.motionObservation.resetReason==='cold'&&!owner.motionObservation.valid&&new Float32Array(owner.motionTable.bytes.buffer)[35]===0
      &&numeric.valid&&numeric.frames===1&&viewHistory.valid&&owner.safe.get(meshId).front!==owner.safe.get(meshId).back);
    check('geometry-motion-producer-before-surface-uv-before-correspondence',fake.dispatches.indexOf(producer)<fake.dispatches.indexOf('gbuffer-surface-uv')
      &&fake.dispatches.indexOf('gbuffer-surface-uv')<fake.dispatches.indexOf(motionId)&&fake.dispatches.indexOf(motionId)<fake.dispatches.indexOf(resolveId));
    check('geometry-motion-both-raster-passes-read-same-safe-candidate',fake.renders.filter(r=>r.descriptor.label?.startsWith('common-gbuffer')).every(r=>r.drawCommands[0].vertices[0].buffer===owner.safe.get(meshId).front));
    const priorNumeric=numeric.front;owner.setUniform(producer,'time',[1]);frame.motion.binding.tick++;await draw();
    const execution=fake.executions.find(e=>e.label===motionId);
    check('geometry-motion-next-frame-reads-previous-successful-vertices',sampleBinding(execution,'storageBuffer').buffer===priorNumeric
      &&sameBytes(numeric.front.bytes,owner.resources.get(grid.resource).front.bytes)&&fake.copies.some(c=>c.source===owner.resources.get(grid.resource).front&&c.target===numeric.front&&c.size===numeric.bytes));
    check('geometry-motion-clock-keeps-both-histories-and-camera-valid',owner.motionObservation.valid&&owner.motionObservation.resetReason==='none'
      &&numeric.generation===1&&numeric.frames===2&&viewHistory.generation===1&&new Float32Array(owner.motionTable.bytes.buffer)[35]===1);
    check('geometry-motion-generated-rigid-entry-stays-invalid-and-neighbour-matches',new Float32Array(owner.motionTable.bytes.buffer)[45]===0
      &&new Float32Array(owner.motionTable.bytes.buffer)[65]===1&&owner.motionObservation.matchedObjects===1
      &&owner.motionPrevious.objects[0].vertexHash===manifest.gbuffer.vertexArtifact.wgslSha256);
    const accepted=()=>({previous:owner.motionPrevious,frames:owner.frames,generation:owner.generation,history:JSON.stringify(host.inspectHistory()),depth:owner.depthAccepted,
      fronts:[...owner.resources].filter(([,r])=>r.lifetime!=='FrameTransient').map(([id,r])=>({id,front:r.front,bytes:r.front.bytes.slice()})),safe:owner.safe.get(meshId).front});
    const unchanged=s=>owner.motionPrevious===s.previous&&owner.frames===s.frames&&owner.generation===s.generation&&JSON.stringify(host.inspectHistory())===s.history&&owner.depthAccepted===s.depth
      &&owner.safe.get(meshId).front===s.safe&&s.fronts.every(r=>owner.resources.get(r.id).front===r.front&&sameBytes(r.front.bytes,r.bytes));
    const before=accepted();frame.instances[0].motionIdentity='fixed-grid:2';host.resetViewHistory('camera-cut');host.device.nextScopeError=true;let scopeError;
    try{await draw();}catch(e){scopeError=e.message;}
    check('geometry-motion-correspondence-change-failure-keeps-accepted-state',scopeError==='injected-post-failure'&&unchanged(before)&&owner.pendingHistoryReset?.reason==='camera-cut'&&!host.busy,scopeError);
    let receipts=0;owner.receiptValid=async()=>{if(++receipts===2)throw new Error('injected-motion-finite');};let finiteError;
    try{await draw();}catch(e){finiteError=e.message;}
    check('geometry-motion-finite-failure-keeps-camera-vertices-and-fronts',finiteError==='injected-motion-finite'&&unchanged(before),finiteError);
    owner.receiptValid=async()=>{};await draw();
    check('geometry-motion-correspondence-reset-takes-precedence-over-view-cut',owner.motionObservation.resetReason==='geometry-correspondence-change'&&!owner.motionObservation.valid
      &&sampleBinding(fake.executions.find(e=>e.label===motionId),'storageBuffer').buffer===numeric.initial&&numeric.generation===2&&viewHistory.generation===2
      &&numeric.frames===1&&viewHistory.frames===1&&!owner.pendingHistoryReset);
    await draw();check('geometry-motion-success-adopts-new-incarnation-and-warms',owner.motionObservation.valid&&numeric.frames===2&&numeric.generation===2&&owner.motionPrevious.objects[0].motionIdentity==='fixed-grid:2');
    owner.setUniform('lighting','gain',[2]);await draw();
    check('geometry-motion-appearance-cut-preserves-numeric-vertices',owner.motionObservation.resetReason==='appearance-change'&&numeric.generation===2&&numeric.frames===3&&viewHistory.generation===3&&viewHistory.frames===1);
    await draw();host.resetViewHistory('camera-cut');await draw();
    check('geometry-motion-explicit-view-cut-preserves-numeric-history',owner.motionObservation.resetReason==='camera-cut'&&numeric.generation===2&&viewHistory.generation===4
      &&sampleBinding(fake.executions.find(e=>e.label===motionId),'storageBuffer').buffer!==numeric.initial);
    await draw();frame.instances[0].sourceEntityId='grid-replacement';await draw();
    check('geometry-motion-source-replacement-invalidates-all-correspondence',owner.motionObservation.resetReason==='geometry-correspondence-change'&&numeric.generation===3&&numeric.frames===1&&!owner.motionObservation.valid);
    await draw();host.sceneAssets.motionMeshHashes.set(meshId,'f'.repeat(64));await draw();
    check('geometry-motion-mesh-content-change-invalidates-prior-vertices',owner.motionObservation.resetReason==='geometry-correspondence-change'&&numeric.generation===4);
    await draw();frame.motion.binding.tick--;await draw();
    check('geometry-motion-simulation-rewind-invalidates-both-histories',owner.motionObservation.resetReason==='simulation-discontinuity'&&numeric.generation===5&&viewHistory.frames===1);
    await draw();host.resetViewHistory('camera-cut');frame.motion.resetReason='geometry-correspondence-change';await draw();
    check('geometry-motion-explicit-full-cut-overrides-pending-view-cut',owner.motionObservation.resetReason==='geometry-correspondence-change'
      &&numeric.generation===6&&numeric.frames===1&&sampleBinding(fake.executions.find(e=>e.label===motionId),'storageBuffer').buffer===numeric.initial);frame.motion.resetReason=null;
    await draw();const beforeVertexChange=numeric.generation;owner.manifest.gbuffer.vertexArtifact.wgslSha256='e'.repeat(64);await draw();
    check('geometry-motion-vertex-abi-change-invalidates-prior-vertices',owner.motionObservation.resetReason==='geometry-correspondence-change'&&numeric.generation===beforeVertexChange+1&&!owner.motionObservation.valid);
    owner.manifest.gbuffer.vertexArtifact.wgslSha256=manifest.gbuffer.vertexArtifact.wgslSha256;await draw();
    const stable=accepted();frame.instances[0].values[12]=.125;let frameError;try{await draw();}catch(e){frameError=e.message;}
    check('geometry-motion-dynamic-world-rejected-before-dispatch',frameError==='WEBGPU_WORLD_GRID_IDENTITY_INSTANCE'&&!fake.dispatches.length&&unchanged(stable)&&!host.busy,frameError);frame.instances[0].values[12]=0;
    const originalInstances=frame.instances;
    for(const [name,mutate] of [
      ['missing',instances=>instances.filter(i=>i.meshId!==meshId)],
      ['object-id',instances=>{instances[0].objectId=8;return instances;}],
      ['shared-mesh',instances=>[...instances,{...structuredClone(instances[0]),objectId:9}]]
    ]){
      frame.instances=mutate(structuredClone(originalInstances));const written=fake.writes.length;let error;try{await draw();}catch(e){error=e.message;}
      check('geometry-motion-dynamic-instance-before-gpu-write/'+name,error==='WEBGPU_WORLD_GRID_IDENTITY_INSTANCE'&&!fake.dispatches.length&&fake.writes.length===written&&unchanged(stable),error);
    }
    frame.instances=originalInstances;
    const originalPrepare=host.prepare.bind(host);let reject=true,candidateOwned=[];
    host.prepare=async(...args)=>{const candidate=await originalPrepare(...args);candidateOwned=[...candidate.owned];candidate.receiptValid=async()=>{if(reject)throw new Error('injected-motion-resize');};return candidate;};
    let resizeError;try{await host.resizeTo(65,33,frame);}catch(e){resizeError=e.message;}
    check('geometry-motion-failed-resize-keeps-old-camera-history-and-safe',resizeError==='injected-motion-resize'&&host.authoring===owner&&host.width===97&&unchanged(stable)&&candidateOwned.every(r=>r.destroyed),resizeError);
    reject=false;await host.resizeTo(65,33,frame);const resized=host.authoring;
    check('geometry-motion-successful-resize-restarts-correspondence',resized!==owner&&owner.disposed&&resized.motionObservation.resetReason==='cold'&&!resized.motionObservation.valid
      &&resized.histories.every(h=>h.frames===1&&h.generation===1)&&resized.safe.get(meshId).front!==owner.safe.get(meshId).front);
    await resized.dispose();host.dropAttachments(host.sizeOwned);host.sizeOwned.clear();
    check('geometry-motion-owned-resources-reclaimed',!host.owned.size&&!host.resourceBytes.size&&[...external.values()].every(m=>!m.program||!m.program.uniform.destroyed));
  }

  if(focus==='layer'||!focus&&layerSite){
    const fixtureRoot=layerSite||site,file=join(fixtureRoot,'layer','authoring.manifest.json'),manifest=load(file);
    const validated=await validateScenePacket(load(join(fixtureRoot,'layer','scene.packet.json'))),scene=validated.scene;
    const declaration=manifest.plan.layers[0],layerId=declaration.id,compositeId='layer-composite';
    const configure=(fake,source=scene)=>{
      const host=fake.host;host.meshes=source.meshes.map(m=>({name:m.name,vertexCount:m.vertices.length/8,count:m.indices.length,vertex:{},index:{}}));
      const materials=new Map(source.materials.map(m=>{let program=null;if(m.program){const uniform=host.device.createBuffer({size:m.program.uniformBytes.length});
        host.device.queue.writeBuffer(uniform,0,new Uint8Array(m.program.uniformBytes));program={definition:m.program,uniform,textures:new Map()};}return [m.id,{group:{},program}];}));
      host.sceneAssets={scene:source,materials,logicalBytes:0,motionMeshHashes:new Map(source.meshes.map(m=>[m.name,sha(Buffer.concat([Buffer.from(new Float32Array(m.vertices).buffer),Buffer.from(new Uint32Array(m.indices).buffer)]))]))};
      return materials;
    };
    const replan=m=>{m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);return rehash(m);};
    check('layer-schema5-with-owned-color-depth-and-shared-material-products',manifest.plan.schemaVersion===5&&declaration.colorResource==='user-color-'+layerId
      &&declaration.depthResource==='layer-depth-'+layerId&&manifest.passes.find(p=>p.id===layerId).artifact.requiredLimits.storageBuffersPerStage===1);
    for(const [name,mutate] of [
      ['selection-mode',m=>{m.plan.layers[0].selection.mode=m.layers[0].selection.mode='Guess';replan(m);}],
      ['selection-zero',m=>{m.plan.layers[0].selection.objectIds=m.layers[0].selection.objectIds=[0];replan(m);}],
      ['selection-duplicate',m=>{m.plan.layers[0].selection.objectIds=m.layers[0].selection.objectIds=[1,1];replan(m);}],
      ['selection-unsorted',m=>{m.plan.layers[0].selection.objectIds=m.layers[0].selection.objectIds=[2,1];replan(m);}],
      ['source',m=>{m.plan.layers[0].sourceGBuffer=m.layers[0].sourceGBuffer='gbuffer-missing';replan(m);}],
      ['color-resource',m=>{m.layers[0].colorResource='forged-color';}],
      ['depth-resource',m=>{m.layers[0].depthResource='forged-depth';}],
      ['missing-depth-reader',m=>{delete m.layers[0].depthArtifact;}],
      ['depth-abi',m=>{m.layers[0].depthArtifact.sourceBindingAbi+='forged';}],
      ['depth-identity-type',m=>{m.layers[0].depthArtifact.bindings.find(b=>b.group===0&&b.binding===3).wgslType='texture_2d<f32>';}],
      ['depth-uv-plane',m=>{m.layers[0].depthArtifact.bindings=m.layers[0].depthArtifact.bindings.filter(b=>b.group!==0||b.binding!==7);}],
      ['layer-lighting-id',m=>{m.passes.find(p=>p.id===layerId).layerId='missing';}],
      ['primary-lighting-with-layer-owner',m=>{m.passes.find(p=>p.kind==='gbuffer-lighting').layerId=layerId;}],
      ['duplicate-layer-producer',m=>{const r=structuredClone(m.plan.passes.find(p=>p.id===layerId)),a=structuredClone(m.passes.find(p=>p.id===layerId));
        r.output=declaration.depthResource;m.plan.passes.push(r);m.passes.push(a);replan(m);}],
      ['layer-compute-pair',m=>{m.plan.passes.find(p=>p.id===layerId).computePair={secondResource:'forged'};replan(m);}],
      ['primary-compute-pair',m=>{m.plan.passes.find(p=>p.kind==='gbuffer-lighting').program.computePairOutputs={};replan(m);}],
      ['layer-uniform-slot',m=>{m.passes.find(p=>p.id===layerId).uniforms[0].offset=1;}],
      ['layer-prepass',m=>{m.geometryPrepassIds.push(layerId);}],
      ['layer-depth-sampler',m=>{const p=m.plan.passes.find(p=>Object.values(p.samples).some(s=>s.kind==='layerDepthBuffer'));Object.values(p.samples).find(s=>s.kind==='layerDepthBuffer').filter='Linear';replan(m);}],
      ['virtual-surface-sample',m=>{const p=m.plan.passes.find(p=>p.id===compositeId);p.samples.backDepth={kind:'colorBuffer',resource:'layer-gbuffer-'+layerId,semantic:'LinearColor',filter:'Nearest',address:'Clamp'};replan(m);}],
      ['reserved-depth-writer',m=>{m.plan.passes.find(p=>p.kind==='shader').output=declaration.depthResource;replan(m);}],
      ['undeclared-layer',m=>{delete m.layers;}]
    ]){
      const bad=structuredClone(manifest);mutate(bad);rehash(bad);const f=fakeHost();let error;try{await f.host.prepare(bad,pathToFileURL(file));}catch(e){error=e.message;}
      check('layer-forgery-before-allocation/'+name,!!error&&!f.descriptors.length&&!f.textures.length,error);
    }
    const missing=fakeHost();let missingError;try{await missing.host.prepare(manifest,pathToFileURL(file));}catch(e){missingError=e.message;}
    check('layer-requires-owned-scene-before-allocation',missingError==='WEBGPU_LAYER_SCENE_REQUIRED'&&!missing.descriptors.length&&!missing.textures.length,missingError);
    const absent=structuredClone(scene);absent.frame.instances=absent.frame.instances.filter(i=>i.objectId!==declaration.selection.objectIds[0]);
    const absentHost=fakeHost();configure(absentHost,absent);absentHost.descriptors.length=0;let absentError;
    try{await absentHost.host.prepare(manifest,pathToFileURL(file));}catch(e){absentError=e.message;}
    check('layer-missing-id-static-before-allocation',absentError==='WEBGPU_LAYER_OBJECT_ID'&&!absentHost.descriptors.length&&!absentHost.textures.length,absentError);
    const f=fakeHost(),host=f.host,external=configure(f);host.device.limits.maxColorAttachments=4;host.device.limits.maxColorAttachmentBytesPerSample=28;
    const owner=await host.prepare(manifest,pathToFileURL(file));host.authoring=owner;const frame=structuredClone(scene.frame),layer=owner.layers.get(layerId);
    const submittedInstances=frame.instances.slice();let firstReceipt=true;
    owner.receiptValid=async()=>{if(firstReceipt){firstReceipt=false;frame.instances.reverse();}};
    const layerPass=owner.passes.get(layerId),selected=()=>new Set(frame.instances.filter(i=>declaration.selection.objectIds.includes(i.objectId)===(declaration.selection.mode==='Include')).map(i=>i.objectId));
    const draw=async()=>{f.renders.length=0;f.dispatches.length=0;f.executions.length=0;f.copies.length=0;await host.drawOwned(owner,frame,false);};
    await draw();frame.instances=submittedInstances;owner.receiptValid=async()=>{};
    const rasters=()=>[f.renders.find(r=>r.descriptor.label==='layer-'+layerId+'-gbuffer'),f.renders.find(r=>r.descriptor.label==='layer-'+layerId+'-surface-uv')];
    const drawsRetainIndex=()=>rasters().every(r=>r.drawCommands.length===selected().size&&r.drawCommands.every((command,index)=>{
      const originalIndex=frame.instances.map((instance,i)=>({instance,i})).filter(({instance})=>selected().has(instance.objectId))[index].i;
      const instance=frame.instances[originalIndex],mesh=host.meshes.find(m=>m.name===instance.meshId);
      return command.vertices[1].buffer===host.instances&&command.vertices[1].offset===originalIndex*160&&command.vertices[1].size===160
        &&command.vertices[0].buffer===(owner.safe.get(instance.meshId)?.front||mesh.vertex)&&command.index.buffer===mesh.index;
    }));
    check('layer-include-exclude-preserves-original-instance-index-and-safe-stream',drawsRetainIndex());
    check('layer-frame-snapshot-survives-caller-mutation-during-receipt',drawsRetainIndex()
      &&submittedInstances.every((instance,i)=>new Uint32Array(host.instances.bytes.buffer)[i*40+36]===instance.objectId));
    check('layer-private-surface-depth-and-identity-do-not-alias-primary',layer.surface.planes.every((t,i)=>t!==owner.gbuffer.planes[i]&&t.descriptor.format==='rgba16float')
      &&layer.ids!==host.ids&&layer.rasterDepth!==host.depth&&layer.copiedDepth!==owner.depthAccepted&&layer.surface.surfaceUv!==owner.gbuffer.surfaceUv
      &&rasters()[0].descriptor.depthStencilAttachment.view.texture===layer.rasterDepth&&rasters()[1].descriptor.depthStencilAttachment.view.texture===layer.surface.surfaceUvDepth
      &&rasters().every(r=>r.descriptor.depthStencilAttachment.depthClearValue===1&&r.descriptor.colorAttachments.every(a=>a.clearValue.every(v=>v===0))));
    check('layer-reuses-primary-raster-pipelines-and-view-uniforms',layer.surface.vertex===owner.gbuffer.vertex&&layer.surface.default===owner.gbuffer.default
      &&layer.surface.view===owner.gbuffer.view&&layer.surface.extent===owner.gbuffer.extent&&f.pipelines.length===2+manifest.materialPrograms.length*2
      &&rasters()[1].drawCommands.every(c=>c.groups[3].entries[0].resource.texture===layer.ids));
    const depth=f.executions.find(e=>e.label==='layer-'+layerId+'-depth'),light=f.executions.find(e=>e.label===layerId);
    const binding=(e,b)=>e.groups[0].entries.find(v=>v.binding===b).resource;
    check('layer-depth-and-lighting-bind-own-four-planes-depth-and-id',[depth,light].every(e=>binding(e,2).texture===layer.copiedDepth&&binding(e,3).texture===layer.ids
      &&binding(e,7).texture===layer.surface.surfaceUv&&layer.surface.planes.every((t,i)=>binding(e,4+i).texture===t)));
    check('layer-depth-extract-precedes-lighting-and-composite',f.dispatches.indexOf('layer-'+layerId+'-device-depth')<f.dispatches.indexOf('layer-'+layerId+'-depth')
      &&f.dispatches.indexOf('layer-'+layerId+'-depth')<f.dispatches.indexOf(layerId)&&f.dispatches.indexOf(layerId)<f.dispatches.indexOf(compositeId));
    const depthResource=owner.resources.get(declaration.depthResource),color=owner.resources.get(declaration.colorResource);
    const privateTextures=[...layer.surface.planes,layer.ids,layer.rasterDepth,layer.copiedDepth,layer.surface.surfaceUv,layer.surface.surfaceUvDepth];
    check('layer-private-textures-depth-fronts-and-color-uniform-are-budgeted',privateTextures.reduce((n,t)=>n+host.resourceBytes.get(t),0)===owner.width*owner.height*48
      &&host.resourceBytes.get(depthResource.front)===owner.width*owner.height*16&&host.resourceBytes.get(depthResource.back)===owner.width*owner.height*16
      &&host.resourceBytes.get(layerPass.values)===320);
    check('layer-depth-is-owned-rgba32f-double-buffer-and-consumer-reads-same-frame',depthResource.channels===4&&depthResource.front!==depthResource.back
      &&owner.guardInputs.some(g=>g.id===depthResource.id)&&owner.guardInputs.some(g=>g.id===color.id)
      &&[...owner.passes.values()].flatMap(p=>p.metadata.samples.map(s=>({p,s}))).filter(({s})=>s.kind==='layerDepthBuffer').every(({p,s})=>{
        const execution=f.executions.find(e=>e.label===p.recipe.id);return binding(execution,s.binding).buffer===depthResource.front;}));
    check('layer-history-copies-explicit-color-only-after-acceptance',owner.histories.length>0&&owner.histories.every(h=>h.valid&&h.frames===1
      &&sameBytes(h.front.bytes,owner.resources.get(h.definition.source).front.bytes)&&f.copies.some(c=>c.target===h.front&&c.source===owner.resources.get(h.definition.source).front)));
    frame.instances.reverse();await draw();check('layer-reordered-frame-keeps-original-instance-offsets',drawsRetainIndex());
    const accepted=()=>({frames:owner.frames,generation:owner.generation,history:JSON.stringify(host.inspectHistory()),depth:owner.depthAccepted,
      fronts:[...owner.resources].filter(([,r])=>r.lifetime!=='FrameTransient').map(([id,r])=>({id,front:r.front,bytes:r.front.bytes.slice()})),safe:[...owner.safe.values()].map(g=>[g,g.front])});
    const unchanged=s=>owner.frames===s.frames&&owner.generation===s.generation&&JSON.stringify(host.inspectHistory())===s.history&&owner.depthAccepted===s.depth
      &&s.fronts.every(r=>owner.resources.get(r.id).front===r.front&&sameBytes(r.front.bytes,r.bytes))&&s.safe.every(([g,front])=>g.front===front);
    const snapshot=accepted();host.device.nextScopeError=true;let scopeError;try{await draw();}catch(e){scopeError=e.message;}
    check('layer-error-scope-keeps-color-depth-history-and-safe',scopeError==='injected-post-failure'&&unchanged(snapshot)&&!host.busy,scopeError);
    let receipts=0;owner.receiptValid=async()=>{if(++receipts===2)throw new Error('injected-layer-finite');};let finiteError;try{await draw();}catch(e){finiteError=e.message;}
    check('layer-finite-failure-keeps-every-accepted-front',finiteError==='injected-layer-finite'&&unchanged(snapshot),finiteError);
    owner.receiptValid=async()=>{};await draw();check('layer-retry-adopts-color-depth-and-history-together',owner.frames===snapshot.frames+1
      &&color.front!==snapshot.fronts.find(r=>r.id===color.id).front&&depthResource.front!==snapshot.fronts.find(r=>r.id===depthResource.id).front&&owner.histories.every(h=>h.frames===3));
    const next=accepted(),original=frame.instances;frame.instances=original.filter(i=>i.objectId!==declaration.selection.objectIds[0]);const written=f.writes.length;let dynamicError;
    try{await draw();}catch(e){dynamicError=e.message;}
    check('layer-missing-id-dynamic-before-gpu-write',dynamicError==='WEBGPU_LAYER_OBJECT_ID'&&!f.dispatches.length&&f.writes.length===written&&unchanged(next),dynamicError);frame.instances=original;
    const prepare=host.prepare.bind(host);let reject=true,candidateOwned=[];
    host.prepare=async(...args)=>{const candidate=await prepare(...args);candidateOwned=[...candidate.owned];candidate.receiptValid=async()=>{if(reject)throw new Error('injected-layer-resize');};return candidate;};
    let resizeError;try{await host.resizeTo(65,33,frame);}catch(e){resizeError=e.message;}
    check('layer-failed-resize-preserves-old-owner-and-reclaims-candidate',resizeError==='injected-layer-resize'&&host.authoring===owner&&host.width===97&&unchanged(next)&&candidateOwned.every(r=>r.destroyed),resizeError);
    reject=false;await host.resizeTo(65,33,frame);const resized=host.authoring;
    check('layer-successful-resize-reclaims-private-planes-and-restarts-history',resized!==owner&&owner.disposed&&layer.surface.planes.every(t=>t.destroyed)
      &&resized.layers.get(layerId).surface.planes.every(t=>t.descriptor.size.join(',')==='65,33')&&resized.histories.every(h=>h.frames===1));
    await resized.dispose();host.dropAttachments(host.sizeOwned);host.sizeOwned.clear();
    check('layer-owned-resources-reclaimed-and-scene-materials-retained',!host.owned.size&&!host.resourceBytes.size&&[...external.values()].every(m=>!m.program||!m.program.uniform.destroyed));
    for(const [mode,ids] of [['Include',[1]],['Exclude',[]],['Include',[]]]){
      const m=mode==='Include'&&!ids.length?load(join(fixtureRoot,'layer-empty','authoring.manifest.json')):structuredClone(manifest);
      m.plan.layers[0].selection=m.layers[0].selection={mode,objectIds:ids};replan(m);
      const test=fakeHost();configure(test);const o=await test.host.prepare(m,pathToFileURL(file));test.host.authoring=o;o.receiptValid=async()=>{};
      await test.host.drawOwned(o,scene.frame,false);const expected=scene.frame.instances.map((instance,i)=>({instance,i})).filter(({instance})=>ids.includes(instance.objectId)===(mode==='Include'));
      const r=test.renders.filter(r=>r.descriptor.label.startsWith('layer-'+layerId+'-'));
      check('layer-selection/'+mode+'/'+(ids.join(',')||'empty'),r.length===2&&r.every(r=>r.drawCommands.length===expected.length
        &&r.drawCommands.every((d,i)=>d.vertices[1].offset===expected[i].i*160&&d.index.buffer===test.host.meshes.find(m=>m.name===expected[i].instance.meshId).index)));
      await o.dispose();check('layer-selection-owner-reclaimed/'+mode+'/'+(ids.join(',')||'empty'),!test.host.owned.size&&!test.host.resourceBytes.size);
    }
    const budget=fakeHost();configure(budget);budget.descriptors.length=0;budget.host.width=1024;budget.host.height=768;let budgetError;
    try{await budget.host.prepare(manifest,pathToFileURL(file));}catch(e){budgetError=e.message;}
    check('layer-owned-budget-rejects-before-allocation',budgetError==='WEBGPU_AUTHORING_OWNER_BUDGET'&&!budget.descriptors.length&&!budget.textures.length,budgetError);
  }

  if(focus==='lighting'||!focus&&lightingSite){
    const fixtureRoot=lightingSite||site,file=join(fixtureRoot,'lighting','authoring.manifest.json'),manifest=load(file);
    const {scene}=await validateScenePacket(load(join(fixtureRoot,'lighting','scene.packet.json')));
    const replan=m=>{m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);return rehash(m);};
    const contentIdentity=a=>{a.contentSha256=sha('render-lighting-v1\n'+a.lighting.lights.map(l=>l.id).join('\n')+'\n'+Buffer.from(a.uniformBytes).toString('hex'));};
    const changeLight=(m,change)=>{const l=structuredClone(m.plan.lightingBindings[0].lighting);change(l);m.plan.lightingBindings[0].lighting=m.lightingBindings[0].lighting=l;replan(m);};
    const configure=f=>{
      const host=f.host;host.meshes=scene.meshes.map(m=>({name:m.name,vertexCount:m.vertices.length/8,count:m.indices.length,vertex:{},index:{}}));
      const materials=new Map(scene.materials.map(m=>{let program=null;if(m.program){const uniform=host.device.createBuffer({size:m.program.uniformBytes.length});
        host.device.queue.writeBuffer(uniform,0,new Uint8Array(m.program.uniformBytes));program={definition:m.program,uniform,textures:new Map()};}return [m.id,{group:{},program}];}));
      host.sceneAssets={scene,materials,logicalBytes:0,motionMeshHashes:new Map(scene.meshes.map(m=>[m.name,sha(Buffer.concat([Buffer.from(new Float32Array(m.vertices).buffer),Buffer.from(new Uint32Array(m.indices).buffer)]))]))};
      return materials;
    };
    check('lighting-schema6-and-owned-three-light-types',manifest.plan.schemaVersion===6&&manifest.lightingBindings.length===2
      &&manifest.lightingBindings.every(a=>a.binding===6&&a.uniformByteCount===1040&&a.uniformBytes.length===1040
        &&a.lighting.lights.map(l=>l.type).sort().join()==='Directional,Point,Spot'));
    for(const [name,mutate] of [
      ['missing-metadata',m=>{delete m.lightingBindings;}],
      ['missing-declaration',m=>{delete m.plan.lightingBindings;replan(m);}],
      ['schema-downgrade',m=>{m.plan.schemaVersion=5;replan(m);}],
      ['duplicate-pass',m=>{m.plan.lightingBindings.push(structuredClone(m.plan.lightingBindings[0]));m.lightingBindings.push(structuredClone(m.lightingBindings[0]));replan(m);}],
      ['orphan-pass',m=>{m.plan.lightingBindings[0].passId=m.lightingBindings[0].passId='tone';replan(m);}],
      ['binding-number',m=>{m.lightingBindings[0].binding=5;}],
      ['uniform-byte-count',m=>{m.lightingBindings[0].uniformByteCount=1024;}],
      ['payload-size',m=>{m.lightingBindings[0].uniformBytes.pop();}],
      ['payload-byte',m=>{m.lightingBindings[0].uniformBytes[0]=256;}],
      ['payload-intent',m=>{m.lightingBindings[0].uniformBytes[4]=1;contentIdentity(m.lightingBindings[0]);}],
      ['content-identity',m=>{m.lightingBindings[0].contentSha256='0'.repeat(64);}],
      ['shadow',m=>{changeLight(m,l=>{l.lights[0].castShadow=true;});}],
      ['light-type',m=>{changeLight(m,l=>{l.lights[0].type='Area';});}],
      ['light-direction',m=>{changeLight(m,l=>{l.lights.find(l=>l.type==='Directional').direction=[0,0,0];});}],
      ['light-range',m=>{changeLight(m,l=>{l.lights.find(l=>l.type==='Point').range=0;});}],
      ['light-range-underflow',m=>{changeLight(m,l=>{l.lights.find(l=>l.type==='Point').range=1e-50;});}],
      ['light-negative-color',m=>{changeLight(m,l=>{l.lights[0].linearColor[0]=-.1;});}],
      ['light-capacity',m=>{changeLight(m,l=>{while(l.lights.length<17)l.lights.push(structuredClone(l.lights[0]));});}],
      ['collapsed-cone',m=>{changeLight(m,l=>{const spot=l.lights.find(l=>l.type==='Spot');spot.innerRadians=0;spot.outerRadians=1e-8;});
        const a=m.lightingBindings[0],bytes=Buffer.from(a.uniformBytes),i=a.lighting.lights.findIndex(l=>l.type==='Spot');bytes.writeFloatLE(1,(4+i*16+12)*4);bytes.writeFloatLE(1,(4+i*16+13)*4);a.uniformBytes=Array.from(bytes);contentIdentity(a);}],
      ['binding-reflection',m=>{const a=m.passes.find(p=>p.id===m.lightingBindings[0].passId).artifact;a.bindings.find(b=>b.group===2&&b.binding===6).minBindingSize=1024;}],
      ['light-resource-type',m=>{m.plan.passes.find(p=>p.id===m.lightingBindings[0].passId).program.resources.find(r=>r.kind==='sceneLights').type='Float4';replan(m);}],
      ['surface-resource-semantic',m=>{m.plan.passes.find(p=>p.id===m.lightingBindings[0].passId).program.resources.find(r=>r.kind==='gbufferSurface').semantic='LinearColor';replan(m);}],
      ['extra-resource',m=>{m.plan.passes.find(p=>p.id===m.lightingBindings[0].passId).program.resources.push({kind:'textureCube',name:'forged'});replan(m);}]
    ]){
      const m=structuredClone(manifest);mutate(m);rehash(m);const f=fakeHost();let error;try{await f.host.prepare(m,pathToFileURL(file));}catch(e){error=e.message;}
      check('lighting-forgery-before-allocation/'+name,!!error&&!f.descriptors.length&&!f.textures.length,error);
    }
    const limited=fakeHost();configure(limited);limited.descriptors.length=0;limited.host.device.limits.maxUniformBufferBindingSize=512;let limitError;
    try{await limited.host.prepare(manifest,pathToFileURL(file));}catch(e){limitError=e.message;}
    check('lighting-uniform-limit-before-allocation',limitError==='WEBGPU_LIGHTING_UNIFORM_LIMIT'&&!limited.descriptors.length&&!limited.textures.length,limitError);
    const f=fakeHost(),external=configure(f),input=structuredClone(manifest),owner=await f.host.prepare(input,pathToFileURL(file));f.host.authoring=owner;owner.receiptValid=async()=>{};
    input.lightingBindings[0].uniformBytes.fill(255);input.plan.lightingBindings[0].lighting.lights[0].intensity=99;
    await f.host.drawOwned(owner,scene.frame,false);
    check('lighting-owned-ubo-byte-exact-and-independent-of-frame-light',manifest.lightingBindings.every(a=>{
      const uniform=owner.lightingBindings.get(a.passId),execution=f.executions.find(e=>e.label===a.passId),group=execution.groups[2];
      return uniform.descriptor.size===1040&&uniform!==f.host.uniform&&sameBytes(uniform.bytes,a.uniformBytes)
        &&group.entries.find(b=>b.binding===6).resource.buffer===uniform
        &&group.entries.find(b=>b.binding===0).resource.buffer===owner.passes.get(a.passId).values&&f.host.resourceBytes.get(uniform)===1040;}));
    check('lighting-input-mutation-cannot-change-owned-intent',owner.plan.lightingBindings[0].lighting.lights[0].intensity===manifest.plan.lightingBindings[0].lighting.lights[0].intensity);
    const fronts=[...owner.resources].filter(([,r])=>r.lifetime!=='FrameTransient').map(([id,r])=>({id,front:r.front,bytes:r.front.bytes.slice()}));
    const histories=JSON.stringify(f.host.inspectHistory()),frames=owner.frames;f.host.device.nextScopeError=true;let failed;
    try{await f.host.drawOwned(owner,scene.frame,false);}catch(e){failed=e.message;}
    check('lighting-failed-frame-preserves-light-color-depth-and-history',failed==='injected-post-failure'&&owner.frames===frames&&JSON.stringify(f.host.inspectHistory())===histories
      &&fronts.every(r=>owner.resources.get(r.id).front===r.front&&sameBytes(r.front.bytes,r.bytes))&&manifest.lightingBindings.every(a=>sameBytes(owner.lightingBindings.get(a.passId).bytes,a.uniformBytes)),failed);
    await f.host.drawOwned(owner,scene.frame,false);check('lighting-retry-commits-color-and-history',owner.frames===frames+1&&owner.histories.every(h=>h.frames===2));
    await owner.dispose();check('lighting-owned-ubo-reclaimed-without-scene-assets',!f.host.owned.size&&!f.host.resourceBytes.size&&[...external.values()].every(m=>!m.program||!m.program.uniform.destroyed));
    for(const fixture of ['lighting-primary','lighting-empty']){
      const m=load(join(fixtureRoot,fixture,'authoring.manifest.json')),test=fakeHost();configure(test);const o=await test.host.prepare(m,pathToFileURL(join(fixtureRoot,fixture,'authoring.manifest.json')));
      test.host.authoring=o;o.receiptValid=async()=>{};await test.host.drawOwned(o,scene.frame,false);
      check('lighting-schema6/'+fixture,m.plan.schemaVersion===6&&(fixture==='lighting-primary'?!m.plan.layers&&o.layers.size===0:
        m.lightingBindings.every(a=>a.lighting.lights.length===0&&a.uniformBytes.every(v=>v===0)))&&o.lightingBindings.size===m.lightingBindings.length);
      await o.dispose();check('lighting-owner-reclaimed/'+fixture,!test.host.owned.size&&!test.host.resourceBytes.size);
    }
  }


  if(focus==='cube'||!focus&&cubeSite){
    const fixtureRoot=cubeSite||site,file=join(fixtureRoot,'cube','authoring.manifest.json'),manifest=load(file);
    const sign=m=>{m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);return rehash(m);};
    const payload=m=>Buffer.from(m.plan.cubes[0].payloadBase64,'base64');
    const changePayload=(m,mutate)=>{const bytes=payload(m);mutate(bytes);m.plan.cubes[0].payloadBase64=bytes.toString('base64');m.cubes[0].contentSha256=sha(bytes);};
    const cubePass=m=>m.passes.find(p=>p.samples.some(s=>s.kind==='textureCube'));
    check('cube-owned-schema7-payload-and-metadata',manifest.plan.schemaVersion===7&&manifest.cubes.length===2
      &&manifest.plan.cubes[0].resource===manifest.cubes[0].resource&&manifest.cubes[0].contentSha256===sha(payload(manifest)));
    const f=fakeHost(),{host}=f,owner=await host.prepare(manifest,pathToFileURL(file));host.authoring=owner;owner.receiptValid=async()=>{};
    const cube=owner.cubes.get(manifest.cubes[0].resource);
    for(const asset of owner.cubes.values()){
      const bytes=Buffer.from(manifest.plan.cubes.find(c=>c.resource===asset.resource).payloadBase64,'base64');
      check('cube-core-hdr-array-texture-and-exact-byte-budget/'+asset.id,asset.texture.descriptor.format==='rgba32float'
        &&JSON.stringify(asset.texture.descriptor.size)===JSON.stringify([asset.size,asset.size,6])
        &&asset.texture.descriptor.mipLevelCount===asset.mipCount&&host.resourceBytes.get(asset.texture)===asset.logicalBytes
        &&asset.view.descriptor.dimension==='2d-array'&&asset.view.descriptor.arrayLayerCount===6);
      let offset=16;
      for(let mip=0;mip<asset.mipCount;mip++){
        const n=Math.max(1,asset.size>>mip),length=n*n*6*16,upload=f.uploads.find(u=>u.destination.texture===asset.texture&&u.destination.mipLevel===mip);
        check('cube-exact-upload/'+asset.id+'/mip-'+mip,!!upload&&sameBytes(upload.bytes,bytes.subarray(offset,offset+length))
          &&JSON.stringify(upload.size)===JSON.stringify([n,n,6])&&upload.layout.bytesPerRow===n*16&&upload.layout.rowsPerImage===n);
        offset+=length;
      }
    }
    check('cube-immutable-assets-outside-arena-history-and-finite-inputs',!owner.resources.has(cube.resource)
      &&owner.guardInputs.every(x=>x.id!==cube.resource)&&owner.histories.every(x=>x.id!==cube.resource)
      &&[...owner.passes.values()].every(p=>!p.arena?.slices.some(s=>s.resource===cube.resource)));
    for(const pass of owner.passes.values())if(pass.metadata.samples.some(s=>s.kind==='textureCube')){
      const group=owner.group(pass),samples=pass.metadata.samples.filter(s=>s.kind==='textureCube'),data=new Float32Array(pass.values.bytes.buffer),sampled=owner.cubes.get(samples[0].resource);
      check('cube-v3-dedup-and-unfilterable-view/'+pass.recipe.id,pass.metadata.resourceLayout.abi==='webgpu-resource-layout-v3'
        &&samples.every(s=>pass.pipeline.layout.bindGroupLayouts[0].entries.some(e=>e.binding===s.binding&&e.texture?.sampleType==='unfilterable-float'&&e.texture?.viewDimension==='2d-array'))
        &&new Set(samples.map(s=>s.binding)).size===1&&group.entries.filter(e=>e.resource===sampled.view).length===1
        &&samples.every(s=>JSON.stringify(Array.from(data.slice(s.uniformOffset,s.uniformOffset+6)))===JSON.stringify([sampled.size,sampled.size,sampled.mipCount,1,0,4]))
        &&pass.metadata.artifact.bindings.filter(b=>samples.some(s=>s.binding===b.binding)).every(b=>b.kind==='sampled-texture'&&b.wgslType==='texture_2d_array<f32>'));
      const code=readFileSync(join(fixtureRoot,'cube',pass.metadata.artifact.wgsl),'utf8');
      check('cube-cooked-manual-load-without-feature-sampler/'+pass.recipe.id,code.includes('texture_2d_array<f32>')&&code.includes('textureLoad(')
        &&!code.includes('textureSample')&&!/var\s+\w+\s*:\s*sampler/.test(code));
    }
    const reference=load(join(fixtureRoot,'cube','cpu-reference.json'));
    check('cube-csharp-reference-covers-axis-edge-corner-and-lod',reference.schemaVersion===1&&reference.cases.length===42
      &&reference.cubeSha256===manifest.cubes.find(a=>a.resource===reference.resource).contentSha256
      &&new Set(reference.cases.map(c=>c.lod)).size===3&&reference.cases.every(c=>c.direction.length===3&&c.expected.length===4&&c.expected.every(Number.isFinite)));
    const frame={uniform:Array(52).fill(0),instances:[]};
    await host.drawOwned(owner,frame,false);await host.drawOwned(owner,frame,false);
    check('cube-retained-compute-reuses-immutable-asset',owner.reuse.inspect().length>0&&owner.reuse.inspect().every(s=>s.executions===1&&s.reuses===1));
    check('cube-reuse-signature-owns-content-hash',[...owner.reuse.states.values()].every(s=>s.signature.assets.some(([id,hash])=>id===cube.resource&&hash===cube.contentSha256)));
    const accepted=()=>({frames:owner.frames,reuse:JSON.stringify(owner.reuse.inspect()),history:JSON.stringify(host.inspectHistory()),
      fronts:[...owner.resources].filter(([,r])=>r.lifetime!=='FrameTransient').map(([id,r])=>({id,front:r.front,bytes:r.front.bytes.slice()}))});
    const before=accepted();host.device.nextScopeError=true;let drawFailure;try{await host.drawOwned(owner,frame,false);}catch(e){drawFailure=e.message;}
    check('cube-failed-frame-preserves-accepted-assets-and-state',drawFailure==='injected-post-failure'&&!cube.texture.destroyed&&owner.frames===before.frames
      &&JSON.stringify(owner.reuse.inspect())===before.reuse&&JSON.stringify(host.inspectHistory())===before.history
      &&before.fronts.every(x=>owner.resources.get(x.id).front===x.front&&sameBytes(x.front.bytes,x.bytes)),drawFailure);
    await host.drawOwned(owner,frame,false);check('cube-frame-retry-commits-without-extra-upload',owner.frames===before.frames+1&&f.uploads.length===manifest.cubes.reduce((sum,a)=>sum+a.mipCount,0));
    for(const [name,mutate] of [
      ['missing-declaration',m=>{delete m.plan.cubes;}],['missing-metadata',m=>{delete m.cubes;}],
      ['empty-declaration',m=>{m.plan.cubes=[];m.cubes=[];}],['wrong-schema',m=>{m.plan.schemaVersion=6;}],
      ['duplicate-id',m=>{m.plan.cubes.push(structuredClone(m.plan.cubes[0]));m.cubes.push(structuredClone(m.cubes[0]));}],
      ['derived-resource',m=>{m.plan.cubes[0].resource='extracted';m.cubes[0].resource='extracted';}],
      ['too-many-assets',m=>{while(m.plan.cubes.length<5){const d=structuredClone(m.plan.cubes[0]),a=structuredClone(m.cubes[0]);d.id+='z'.repeat(m.plan.cubes.length);d.resource='user-cube-'+d.id;a.id=d.id;a.resource=d.resource;m.plan.cubes.push(d);m.cubes.push(a);}}],
      ['payload-base64',m=>{m.plan.cubes[0].payloadBase64='@@@@';}],
      ['payload-extra-bytes',m=>{m.plan.cubes[0].payloadBase64=Buffer.concat([payload(m),Buffer.alloc(4)]).toString('base64');}],
      ['payload-magic',m=>changePayload(m,b=>b[0]=0)],['payload-size',m=>changePayload(m,b=>b.writeInt32LE(65,4))],
      ['payload-mips',m=>changePayload(m,b=>b.writeInt32LE(9,8))],['payload-length',m=>changePayload(m,b=>b.writeInt32LE(0,12))],
      ['payload-nan',m=>changePayload(m,b=>b.writeUInt32LE(0x7fc00000,16))],['payload-infinite',m=>changePayload(m,b=>b.writeUInt32LE(0x7f800000,16))],
      ['payload-negative',m=>changePayload(m,b=>b.writeFloatLE(-1,16))],['payload-alpha',m=>changePayload(m,b=>b.writeFloatLE(.5,28))],
      ['payload-hash',m=>{m.cubes[0].contentSha256='0'.repeat(64);}],['descriptor-size',m=>{m.cubes[0].size++;}],
      ['numeric-writer',m=>{m.plan.passes[0].output=m.plan.cubes[0].resource;}],
      ['numeric-history-source',m=>{m.plan.histories[0].source=m.plan.cubes[0].resource;}],
      ['sample-semantic',m=>{Object.values(m.plan.passes.find(r=>Object.values(r.samples||{}).some(s=>s.kind==='textureCube')).samples).find(s=>s.kind==='textureCube').semantic='SrgbColor';}],
      ['sample-filter',m=>{Object.values(m.plan.passes.find(r=>Object.values(r.samples||{}).some(s=>s.kind==='textureCube')).samples).find(s=>s.kind==='textureCube').filter='Nearest';}],
      ['native-cube-reflection',m=>{cubePass(m).artifact.bindings.find(b=>b.wgslType==='texture_2d_array<f32>').wgslType='texture_cube<f32>';}],
      ['native-sampler',m=>{cubePass(m).artifact.bindings.push({group:0,binding:29,kind:'sampler',wgslType:'sampler',minBindingSize:0});}],
      ['old-physical-abi',m=>{cubePass(m).resourceLayout.abi='webgpu-resource-layout-v1';}],
      ['absent-physical-layout',m=>{delete cubePass(m).resourceLayout;}],
      ['stripped-physical-layout-and-abi',m=>{const p=cubePass(m);delete p.resourceLayout;p.artifact.sourceBindingAbi='legacy-cube-v1';}]
    ]){
      const m=structuredClone(manifest);mutate(m);sign(m);const bad=fakeHost();let error;
      try{await bad.host.prepare(m,pathToFileURL(file));}catch(e){error=e.message;}
      check('cube-forgery-before-allocation/'+name,!!error&&!bad.descriptors.length&&!bad.textures.length,error);
    }
    for(const [limit,value] of [['maxTextureDimension2D',cube.size-1],['maxTextureArrayLayers',5],['maxSampledTexturesPerShaderStage',0]]){
      const limited=fakeHost();limited.host.device.limits[limit]=value;let error;try{await limited.host.prepare(manifest,pathToFileURL(file));}catch(e){error=e.message;}
      check('cube-device-limit-before-allocation/'+limit,!!error&&!limited.descriptors.length&&!limited.textures.length,error);
    }

    for(const [size,mipCount] of [[1,1],[5,2],[64,7]]){
      let logicalBytes=0;for(let mip=0;mip<mipCount;mip++)logicalBytes+=Math.max(1,size>>mip)**2*6*16;
      const bytes=Buffer.alloc(16+logicalBytes);bytes.write('CUB1');bytes.writeInt32LE(size,4);bytes.writeInt32LE(mipCount,8);bytes.writeInt32LE(logicalBytes,12);
      for(let o=16;o<bytes.length;o+=16){bytes.writeFloatLE(-0,o);bytes.writeFloatLE(2.25,o+4);bytes.writeFloatLE(9.5,o+8);bytes.writeFloatLE(1,o+12);}
      const m=structuredClone(manifest);m.plan.cubes[0].payloadBase64=bytes.toString('base64');Object.assign(m.cubes[0],{size,mipCount,logicalBytes,contentSha256:sha(bytes)});sign(m);
      const boundary=fakeHost(),bo=await boundary.host.prepare(m,pathToFileURL(file));
      const uploads=boundary.uploads.filter(u=>u.destination.texture===bo.cubes.get(m.cubes[0].resource).texture);
      check('cube-valid-authored-size-mips-'+size+'-'+mipCount,uploads.length===mipCount
        &&Buffer.concat(uploads.map(u=>Buffer.from(u.bytes))).equals(bytes.subarray(16))
        &&Object.is(new DataView(uploads[0].bytes.buffer).getFloat32(0,true),-0));
      await bo.dispose();check('cube-boundary-owner-reclaimed-'+size,!boundary.host.owned.size&&!boundary.host.resourceBytes.size);
    }
    const uploadFailure=fakeHost(),writeTexture=uploadFailure.host.device.queue.writeTexture;
    uploadFailure.host.device.queue.writeTexture=(...args)=>{writeTexture(...args);if(uploadFailure.uploads.length===3)throw new Error('injected-cube-upload');};
    let uploadError;try{await uploadFailure.host.prepare(manifest,pathToFileURL(file));}catch(e){uploadError=e.message;}
    check('cube-upload-failure-cleans-partially-created-owner',uploadError==='injected-cube-upload'
      &&uploadFailure.uploads.every(u=>u.destination.texture.destroyed)&&!uploadFailure.host.owned.size&&!uploadFailure.host.resourceBytes.size,uploadError);

    const changedFile=join(fixtureRoot,'cube-changed','authoring.manifest.json'),changed=load(changedFile);
    check('cube-value-change-preserves-shader-products',changed.cubes[0].contentSha256!==manifest.cubes[0].contentSha256
      &&changed.planSha256!==manifest.planSha256&&JSON.stringify(changed.passes)===JSON.stringify(manifest.passes));
    const replacementBefore=accepted();
    const prepare=host.prepare.bind(host);let rejectedOwner;host.prepare=async(...args)=>{const candidate=await prepare(...args);rejectedOwner=candidate;candidate.receiptValid=async()=>{throw new Error('injected-cube-candidate-finite');};return candidate;};
    let applyFailure;try{await host.apply(changed,pathToFileURL(changedFile),frame);}catch(e){applyFailure=e.message;}
    check('cube-candidate-failure-reclaims-new-texture-preserves-old-owner',applyFailure==='injected-cube-candidate-finite'&&host.authoring===owner
      &&!cube.texture.destroyed&&owner.frames===replacementBefore.frames&&JSON.stringify(owner.reuse.inspect())===replacementBefore.reuse
      &&JSON.stringify(host.inspectHistory())===replacementBefore.history&&replacementBefore.fronts.every(x=>owner.resources.get(x.id).front===x.front&&sameBytes(x.front.bytes,x.bytes))&&rejectedOwner.disposed&&[...rejectedOwner.cubes.values()].every(c=>c.texture.destroyed),applyFailure);
    host.prepare=async(...args)=>{const candidate=await prepare(...args);candidate.receiptValid=async()=>{};return candidate;};
    await host.apply(changed,pathToFileURL(changedFile),frame);
    check('cube-successful-value-change-cold-compute-and-old-owner-reclaim',host.authoring!==owner&&cube.texture.destroyed&&owner.disposed
      &&host.authoring.reuse.inspect().length>0&&host.authoring.reuse.inspect().every(s=>s.executions===1&&s.reuses===0));
    await host.authoring.dispose();check('cube-owner-dispose-reclaims-every-mip',!host.owned.size&&!host.resourceBytes.size&&[...host.authoring.cubes.values()].every(c=>c.texture.destroyed));

    if(lightingSite){
      const lightingFile=join(lightingSite,'lighting','authoring.manifest.json'),mixed=load(lightingFile);
      mixed.plan.schemaVersion=7;mixed.plan.cubes=structuredClone(manifest.plan.cubes);mixed.cubes=structuredClone(manifest.cubes);sign(mixed);
      const {scene}=await validateScenePacket(load(join(lightingSite,'lighting','scene.packet.json'))),mf=fakeHost();
      mf.host.meshes=scene.meshes.map(m=>({name:m.name,vertexCount:m.vertices.length/8,count:m.indices.length,vertex:{},index:{}}));
      const materials=new Map(scene.materials.map(m=>{let program=null;if(m.program){const uniform=mf.host.device.createBuffer({size:m.program.uniformBytes.length});
        mf.host.device.queue.writeBuffer(uniform,0,new Uint8Array(m.program.uniformBytes));program={definition:m.program,uniform,textures:new Map()};}return [m.id,{group:{},program}];}));
      mf.host.sceneAssets={scene,materials,logicalBytes:0};const mo=await mf.host.prepare(mixed,pathToFileURL(lightingFile));mo.receiptValid=async()=>{};
      mf.host.authoring=mo;await mf.host.drawOwned(mo,scene.frame,false);
      check('cube-schema7-retains-gbuffer-layer-and-lighting',mo.cubes.size===2&&mo.layers.size===1&&mo.lightingBindings.size===2&&mo.frames===1
        &&mf.executions.filter(e=>mixed.lightingBindings.some(a=>a.passId===e.label)).every(e=>e.groups[2].entries.some(b=>b.binding===6)));
      await mo.dispose();check('cube-schema7-mixed-owner-reclaimed',!mf.host.owned.size&&!mf.host.resourceBytes.size);
    }

    const arenaFile=join(fixtureRoot,'cube-arena','authoring.manifest.json');
    check('cube-arena-fixture-required',existsSync(arenaFile));
    if(existsSync(arenaFile)){
      const arena=load(arenaFile),af=fakeHost(),ao=await af.host.prepare(arena,pathToFileURL(arenaFile));
      const cubeConsumers=[...ao.passes.values()].filter(p=>p.metadata.samples.some(s=>s.kind==='textureCube'));
      check('cube-arena-consumer-count',cubeConsumers.length===1);
      for(const p of cubeConsumers){
        const group=ao.group(p);check('cube-v3-arena-keeps-texture-outside-storage-slices',p.metadata.resourceLayout.abi==='webgpu-resource-layout-v3'
          &&p.arena?.slices.length===7&&p.arena.slices.every(s=>!ao.cubes.has(s.resource))&&group.entries.some(e=>e.resource.texture?.descriptor.format==='rgba32float')
          &&p.metadata.resourceLayout.storageBufferBindings<=8);
      }
      ao.receiptValid=async()=>{};af.host.authoring=ao;await af.host.drawOwned(ao,frame,false);await af.host.drawOwned(ao,frame,false);
      check('cube-arena-retained-producers-and-asset-reuse',ao.reuse.inspect().length===8&&ao.reuse.inspect().every(s=>s.executions===1&&s.reuses===1));
      af.host.resetComputeReuse('producer0');await af.host.drawOwned(ao,frame,false);
      check('cube-arena-producer-generation-invalidates-cube-consumer',ao.reuse.inspect().find(s=>s.passId==='cube-arena')?.reason==='producer-generation-changed'
        &&ao.reuse.inspect().find(s=>s.passId==='cube-arena').executions===2);
      await ao.dispose();check('cube-arena-owner-reclaimed',!af.host.owned.size&&!af.host.resourceBytes.size);
    }
  }

  if(focus==='shadow'||!focus&&shadowSite){
    const root=shadowSite||site,file=join(root,'shadow','authoring.manifest.json'),manifest=load(file),packet=load(join(root,'shadow','scene.packet.json'));
    const validated=await validateScenePacket(packet),scene=validated.scene,frame=scene.frame;
    const sign=m=>{m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);return rehash(m);};
    const configure=async(f,v=validated)=>{const assets=new WebGpuSceneResources(f.host,v);await assets.initialize();f.host.sceneAssets=assets;f.host.meshes=assets.meshes;return assets;};
    const f=fakeHost(),assets=await configure(f),host=f.host,owner=await host.prepare(manifest,pathToFileURL(file));host.authoring=owner;owner.receiptValid=async()=>{};
    const producer=[...owner.shadows.values()][0],draw=fr=>host.drawOwned(owner,fr,false);
    check('shadow-schema8-and-packet5-owned-scene',manifest.plan.schemaVersion===8&&packet.schemaVersion===5&&frame.instances.every(x=>typeof x.castShadow==='boolean'));
    check('shadow-raster-r32-depth32-core-pipeline',f.pipelines.some(p=>p.label===producer.metadata.id+'-shadow'&&p.fragment.targets[0].format==='r32float'&&p.depthStencil.format==='depth32float'&&p.primitive.cullMode==='none'));
    check('shadow-distinct-map-vp64-independent-main-camera',producer.maps.length===2&&producer.maps.every((p,i)=>p.uniform!==host.uniform&&p.uniform.descriptor.size===64&&sameBytes(p.uniform.bytes,new Float32Array(p.map.viewProjection)))&&producer.maps[0].uniform!==producer.maps[1].uniform&&!sameBytes(producer.maps[0].uniform.bytes,producer.maps[1].uniform.bytes));
    const initial=producer.front,candidate=producer.back,generated=[...owner.safe.values()][0],safeCandidate=generated.back;
    await draw(frame);
    const shadowRenders=f.renders.filter(r=>r.descriptor.label?.startsWith('shadow-'));
    check('shadow-all-cascades-render-clear-padding-and-own-viewport',shadowRenders.length===2&&shadowRenders.every((r,i)=>r.descriptor.colorAttachments[0].view.texture===candidate&&r.descriptor.colorAttachments[0].view.descriptor.baseArrayLayer===i&&r.descriptor.colorAttachments[0].clearValue[0]===1&&r.viewport[2]===producer.maps[i].map.size&&r.scissor[2]===producer.maps[i].map.size));
    const casterIndices=frame.instances.map((x,i)=>x.castShadow?i:-1).filter(i=>i>=0);
    check('shadow-caster-mask-preserves-original-instance-offsets',casterIndices.length>0&&casterIndices.length<frame.instances.length&&shadowRenders.every(r=>r.drawCommands.map(d=>d.vertices[1].offset).join(',')===casterIndices.map(i=>i*160).join(',')));
    const selectedRenders=f.renders.filter(r=>r.descriptor.label?.startsWith('layer-')&&r.descriptor.label.endsWith('-gbuffer'));
    check('shadow-casts-outside-selected-layer',selectedRenders.length===1&&selectedRenders[0].drawCommands.length>0&&casterIndices.some(i=>!selectedRenders[0].drawCommands.some(d=>d.vertices[1].offset===i*160)));
    check('shadow-raster-uses-reflected-wgsl-vertex-locations',f.pipelines.find(p=>p.label===producer.metadata.id+'-shadow').vertex.buffers.flatMap(b=>b.attributes).every((a,i)=>a.shaderLocation===producer.metadata.vertexArtifact.vertexAttributes[i].location));
    check('shadow-validated-generated-vertices-shared-with-primary',shadowRenders.some(r=>r.drawCommands.some(d=>d.vertices[0].buffer===safeCandidate))&&f.renders.filter(r=>r.descriptor.label==='common-gbuffer').some(r=>r.drawCommands.some(d=>d.vertices[0].buffer===safeCandidate))&&generated.front===safeCandidate);
    check('shadow-success-swaps-once-and-publishes-generation',producer.front===candidate&&producer.back===initial&&producer.generation===1&&host.inspectShadows()[0].generation===1&&candidate.writeStamp===2);
    for(const p of owner.passes.values())if(p.metadata.resourceLayout?.abi==='webgpu-resource-layout-v4'){
      const metadata=p.metadata,layout=metadata.resourceLayout,group=f.groups.findLast(g=>g.entries.some(e=>e.resource.buffer===p.values));
      const values=new Float32Array(p.values.bytes.buffer),shadow=metadata.samples.find(s=>shadowKinds.has(s.kind));
      check('shadow-generic-v4-array-and-exact-appended-data/'+p.recipe.id,layout.abi==='webgpu-resource-layout-v4'&&group.entries.find(e=>e.binding===shadow.binding).resource.texture===candidate&&sameBytes(values.slice(metadata.shadowUniformOffset,metadata.shadowUniformOffset+metadata.shadowUniformFloatCount),shadowUniformValues(producer.metadata.declaration)));
    }
    const lightingShadowGroups=f.groups.filter(g=>g.entries.some(e=>e.binding===7&&e.resource.buffer?.descriptor.label?.endsWith('-shadow-parameters')));
    check('shadow-primary-and-selected-layer-bind-shared-candidate-with-ordinal-data',owner.shadowBindings.size===2&&[...owner.shadowBindings.values()].every(b=>sameBytes(b.uniform.bytes,new Uint8Array(b.metadata.uniformBytes)))&&lightingShadowGroups.length===2&&lightingShadowGroups.every(g=>g.entries.find(e=>e.binding===8).resource.texture===candidate));
    const snapshot=()=>({shadow:producer.front,stamp:producer.front.writeStamp,generation:producer.generation,frames:owner.frames,numeric:[...owner.resources.values()].map(r=>[r,r.front,r.front.bytes.slice()]),safe:generated.front,safeBytes:generated.front.bytes.slice(),history:JSON.stringify(host.inspectHistory()),reuse:JSON.stringify(host.inspectComputeReuse()),motion:owner.motionPrevious,revision:host.report.revision});
    const unchanged=s=>producer.front===s.shadow&&producer.front.writeStamp===s.stamp&&producer.generation===s.generation&&owner.frames===s.frames&&s.numeric.every(([r,b,bytes])=>r.front===b&&sameBytes(b.bytes,bytes))&&generated.front===s.safe&&sameBytes(generated.front.bytes,s.safeBytes)&&JSON.stringify(host.inspectHistory())===s.history&&JSON.stringify(host.inspectComputeReuse())===s.reuse&&owner.motionPrevious===s.motion&&host.report.revision===s.revision;
    for(const failure of ['numeric-receipt','gpu-scope','commit-scope']){
      const before=snapshot(),back=producer.back,stamp=back.writeStamp||0;let receipts=0,pops=0,error;const pop=host.device.popErrorScope;
      owner.receiptValid=async()=>{if(++receipts===2&&failure==='numeric-receipt')throw new Error('shadow-injected-numeric-failure');};
      host.device.popErrorScope=async()=>{pops++;if(pops===(failure==='commit-scope'?3:1)&&failure!=='numeric-receipt')return new Error('shadow-injected-scope-failure');return null;};
      try{await draw(frame);}catch(e){error=e.message;}finally{host.device.popErrorScope=pop;owner.receiptValid=async()=>{};}
      check('shadow-failed-frame-retains-accepted-state/'+failure,!!error&&back.writeStamp>stamp&&unchanged(before),error);
      await draw(frame);check('shadow-retry-renders-and-commits-once/'+failure,producer.front===back&&producer.generation===before.generation+1&&owner.frames===before.frames+1);
    }
    const caller=structuredClone(frame),beforeRenders=f.renders.length;let receipts=0;owner.receiptValid=async()=>{if(++receipts===1){caller.instances.forEach(x=>x.castShadow=false);caller.shadow.selectionView[12]+=10;}};
    await draw(caller);owner.receiptValid=async()=>{};
    const snapshotRenders=f.renders.slice(beforeRenders).filter(r=>r.descriptor.label?.startsWith('shadow-'));
    check('shadow-frame-is-snapshotted-before-await',snapshotRenders.length===producer.maps.length&&snapshotRenders.every(r=>r.draws===casterIndices.length));
    const empty=structuredClone(frame);empty.instances.forEach(x=>x.castShadow=false);const emptyStart=f.renders.length,emptyGeneration=producer.generation;await draw(empty);
    const emptyRenders=f.renders.slice(emptyStart).filter(r=>r.descriptor.label?.startsWith('shadow-'));
    check('shadow-empty-casters-clear-every-cascade-every-frame',producer.generation===emptyGeneration+1&&emptyRenders.length===producer.maps.length&&emptyRenders.every(r=>r.draws===0&&r.descriptor.colorAttachments[0].clearValue[0]===1));
    for(const [name,mutate] of [
      ['nonboolean-caster',fr=>{fr.instances[0].castShadow=1;}],['foreign-scene',fr=>{fr.shadow.sceneId='foreign';}],
      ['changed-selection',fr=>{fr.shadow.selectionView[14]+=1;}],['projection-overflow',fr=>{fr.instances.find(x=>x.castShadow).values[12]=3e38;}]
    ]){const bad=structuredClone(frame);mutate(bad);const before=snapshot(),writes=f.writes.length,renders=f.renders.length;let error;try{await draw(bad);}catch(e){error=e.message;}
      check('shadow-forged-frame-rejected-before-submit/'+name,!!error&&unchanged(before)&&f.writes.length===writes&&f.renders.length===renders,error);}
    for(const [name,mutate] of [
      ['uniform-bytes',m=>{m.shadows[0].uniformBytes[0]^=1;}],['array-size',m=>{m.shadows[0].arraySize++;}],
      ['raster-depth-output',m=>{m.shadows[0].fragmentArtifact.fragmentOutputs[0].format='float32x4';}],
      ['null-binding',m=>{m.plan.shadowBindings=null;}],['empty-binding',m=>{m.plan.shadowBindings=[];m.shadowBindings=[];}],
      ['reserved-numeric-alias',m=>{m.plan.passes.find(p=>p.id==='shadow-color').input=m.plan.shadows[0].resource;}],
      ['uniform-layout',m=>{m.passes.find(p=>p.id==='shadow-color').shadowUniformOffset++;}],
      ['dynamic-reuse',m=>{m.plan.passes.find(p=>p.id==='shadow-compute').updateMode='WhenInputsChange';}]
    ]){const m=structuredClone(manifest);mutate(m);sign(m);const bad=fakeHost();await configure(bad);bad.descriptors.length=0;bad.textures.length=0;let error;try{await bad.host.prepare(m,pathToFileURL(file));}catch(e){error=e.message;}
      check('shadow-rehashed-forgery-before-allocation/'+name,!!error&&bad.descriptors.length===0&&bad.textures.length===0,error);await bad.host.sceneAssets.dispose();}
    const missing=fakeHost();let missingError;try{await missing.host.prepare(manifest,pathToFileURL(file));}catch(e){missingError=e.message;}
    check('shadow-missing-scene-rejected-before-allocation',!!missingError&&missing.descriptors.length===0&&missing.textures.length===0,missingError);
    for(const [name,limit,value] of [['map-size','maxTextureDimension2D',16],['cascade-count','maxTextureArrayLayers',1],['vp-uniform','maxUniformBufferBindingSize',48]]){
      const limited=fakeHost();await configure(limited);limited.descriptors.length=0;limited.textures.length=0;limited.host.width=limited.host.height=16;limited.host.device.limits[limit]=value;let error;try{await limited.host.prepare(manifest,pathToFileURL(file));}catch(e){error=e.message;}
      check('shadow-device-limit-before-allocation/'+name,!!error&&limited.descriptors.length===0&&limited.textures.length===0,error);await limited.host.sceneAssets.dispose();}
    const allocation=fakeHost(),external=await configure(allocation),created=[];const makeTexture=allocation.host.device.createTexture;let count=0;
    allocation.host.device.createTexture=d=>{if(d.label?.endsWith('-shadow-depth'))throw new Error('shadow-injected-allocation');const t=makeTexture(d);created.push(t);count++;return t;};let allocationError;
    try{await allocation.host.prepare(manifest,pathToFileURL(file));}catch(e){allocationError=e.message;}
    check('shadow-partial-allocation-disposes-candidate-retains-scene',!!allocationError&&count>0&&created.every(r=>r.destroyed)&&[...external.resources].every(r=>!r.destroyed)&&allocation.host.owned.size===external.resources.size,allocationError);await external.dispose();
    const beforeExchange=snapshot(),oldAssets=host.sceneAssets,oldSceneResources=[...oldAssets.resources],prepare=host.prepare;let rejectedOwner,rejectedResources,rejectedSceneResources,exchangeError;
    host.prepare=async(...args)=>{const o=await prepare.call(host,...args);rejectedOwner=o;rejectedResources=[...o.owned];rejectedSceneResources=[...host.sceneAssets.resources];let calls=0;o.receiptValid=async()=>{if(++calls===2)throw new Error('shadow-injected-scene');};return o;};
    try{await host.applyScene(packet,manifest,pathToFileURL(file));}catch(e){exchangeError=e.message;}finally{host.prepare=prepare;}
    check('shadow-scene-exchange-failure-retains-old-state-cleans-candidate',!!exchangeError&&host.authoring===owner&&host.sceneAssets===oldAssets&&unchanged(beforeExchange)&&rejectedResources.length>0&&rejectedResources.every(r=>r.destroyed)&&rejectedSceneResources.length>0&&rejectedSceneResources.every(r=>r.destroyed)&&oldSceneResources.every(r=>!r.destroyed),exchangeError);
    host.prepare=async(...args)=>{const o=await prepare.call(host,...args);o.receiptValid=async()=>{};return o;};await host.applyScene(packet,manifest,pathToFileURL(file));host.prepare=prepare;
    check('shadow-scene-exchange-success-retires-previous-owner',owner.disposed&&oldAssets.disposed&&oldSceneResources.every(r=>r.destroyed)&&host.authoring!==owner&&host.authoring.shadows.size===1&&host.report.revision===beforeExchange.revision+1);
    await host.authoring.dispose();await host.sceneAssets.dispose();check('shadow-owned-cleanup',host.owned.size===0&&host.resourceBytes.size===0);
    for(const fixture of ['shadow-single','shadow-interpolated','shadow-arena']){
      const p=join(root,fixture,'authoring.manifest.json'),m=load(p),v=await validateScenePacket(load(join(root,fixture,'scene.packet.json'))),test=fakeHost();await configure(test,v);
      const o=await test.host.prepare(m,pathToFileURL(p));test.host.authoring=o;o.receiptValid=async()=>{};await test.host.drawOwned(o,v.scene.frame,false);
      check('shadow-alternate-real-cook-executes-and-commits/'+fixture,o.frames===1&&[...o.shadows.values()].every(s=>s.generation===1));
      if(fixture==='shadow-single')check('shadow-single-80-byte-no-cascade-selection',m.shadows[0].uniformByteCount===80&&v.scene.frame.shadow.selectionView===null);
      if(fixture==='shadow-interpolated'){const generic=m.passes.filter(p=>p.shadowUniformFloatCount);check('shadow-interpolated-core-texture-load-no-samplers',generic.length===2&&generic.every(p=>p.artifact.requiredLimits.samplersPerStage===0));}
      if(fixture==='shadow-arena'){const p=o.passes.get('shadow-arena');check('shadow-v4-cube-and-six-storage-share-core-arena',p.metadata.resourceLayout.abi==='webgpu-resource-layout-v4'&&p.metadata.resourceLayout.storageBufferBindings===4&&p.arena.slices.length===6&&new Set(p.metadata.samples.map(s=>s.binding)).size===3);}
      await o.dispose();await test.host.sceneAssets.dispose();check('shadow-alternate-cleanup/'+fixture,test.host.owned.size===0);
    }
  }
  if(focus==='ibl'||!focus&&iblSite){
    const root=iblSite||site,file=join(root,'ibl','authoring.manifest.json'),manifest=load(file),validated=await validateScenePacket(load(join(root,'ibl','scene.packet.json'))),frame=validated.scene.frame;
    const sign=m=>{m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);return rehash(m);};
    const configure=async(f,v=validated)=>{const scene=new WebGpuSceneResources(f.host,v);await scene.initialize();f.host.sceneAssets=scene;f.host.meshes=scene.meshes;return scene;};
    const f=fakeHost(),scene=await configure(f),host=f.host,owner=await host.prepare(manifest,pathToFileURL(file));host.authoring=owner;owner.receiptValid=async()=>{};
    const primary=[...owner.passes.values()].find(p=>p.recipe.kind==='gbuffer-lighting'),layer=[...owner.passes.values()].find(p=>p.recipe.kind==='gbuffer-layer'),draw=()=>host.drawOwned(owner,frame,false);
    check('ibl-owned-schema9-shares-two-assets-six-logical-maps',manifest.plan.schemaVersion===9&&owner.cubes.size===2&&manifest.cubeBindings.length===6&&primary.cubeBindings.length===3&&layer.cubeBindings.length===3);
    const textures=[...owner.cubes.values()].map(a=>a.texture),uploads=f.uploads.filter(u=>textures.includes(u.destination.texture));
    check('ibl-uploads-each-asset-mip-once-for-primary-layer-and-alias',uploads.length===[...owner.cubes.values()].reduce((n,a)=>n+a.mipCount,0)&&textures.every(t=>t.descriptor.format==='rgba32float'&&t.descriptor.size[2]===6));
    for(const p of [primary,layer]){
      const entries=p.pipeline.layout.bindGroupLayouts[2].entries;
      check('ibl-deferred-core-array-pipeline/'+p.recipe.id,entries.filter(e=>e.texture).length===3&&entries.filter(e=>e.texture).every(e=>e.texture.sampleType==='unfilterable-float'&&e.texture.viewDimension==='2d-array')&&p.metadata.resourceLayout===undefined&&p.metadata.artifact.requiredLimits.storageBuffersPerStage===1&&p.metadata.artifact.requiredLimits.samplersPerStage===0&&p.values.descriptor.size===320);
    }
    await draw();
    const groupFor=p=>f.executions.findLast(e=>e.label===p.recipe.id).groups[2];
    const cubeData=p=>{const values=new Float32Array(p.values.bytes.buffer);return p.cubeBindings.every(b=>{const a=owner.cubes.get(b.resource),o=(16+b.binding-1)*4;return values[o]===a.mipCount&&values[o+1]===a.size&&values[o+2]===0&&values[o+3]===0;});};
    for(const p of [primary,layer]){
      const group=groupFor(p),alias=p.cubeBindings.find(b=>p.cubeBindings.some(a=>a.name!==b.name&&a.resource===b.resource)),same=p.cubeBindings.find(b=>b.name!==alias.name&&b.resource===alias.resource);
      check('ibl-320-byte-exact-mip-size-and-alias-views/'+p.recipe.id,cubeData(p)&&group.entries.find(e=>e.binding===alias.binding).resource===group.entries.find(e=>e.binding===same.binding).resource&&p.cubeBindings.every(b=>group.entries.find(e=>e.binding===b.binding).resource===owner.cubes.get(b.resource).view));
    }
    check('ibl-layer-and-primary-share-same-immutable-environment',primary.cubeBindings.every(a=>layer.cubeBindings.some(b=>b.resource===a.resource&&groupFor(primary).entries.find(e=>e.binding===a.binding).resource===groupFor(layer).entries.find(e=>e.binding===b.binding).resource)));
    const uploadsBefore=f.uploads.length,intensity=primary.metadata.uniforms.find(u=>u.name==='intensity'),yaw=primary.metadata.uniforms.find(u=>u.name==='yaw');
    host.setUniform(primary.recipe.id,intensity.name,[.002]);host.setUniform(layer.recipe.id,yaw.name,[.5]);await draw();
    check('ibl-uniform-updates-keep-owned-metadata-without-reupload',f.uploads.length===uploadsBefore&&new Float32Array(primary.values.bytes.buffer)[intensity.offset]===Math.fround(.002)&&new Float32Array(layer.values.bytes.buffer)[yaw.offset]===.5&&cubeData(primary)&&cubeData(layer));
    const snapshot=()=>({frames:owner.frames,revision:host.report.revision,history:JSON.stringify(host.inspectHistory()),numeric:[...owner.resources.values()].map(r=>[r,r.front,r.front.bytes.slice()]),cubes:[...owner.cubes.values()].map(a=>[a,a.texture,a.contentSha256])});
    const unchanged=s=>owner.frames===s.frames&&host.report.revision===s.revision&&JSON.stringify(host.inspectHistory())===s.history&&s.numeric.every(([r,b,bytes])=>r.front===b&&sameBytes(b.bytes,bytes))&&s.cubes.every(([a,t,h])=>a.texture===t&&!t.destroyed&&a.contentSha256===h);
    for(const failure of ['numeric-receipt','gpu-scope']){
      const before=snapshot();let calls=0,error;owner.receiptValid=async()=>{if(++calls===2&&failure==='numeric-receipt')throw new Error('ibl-injected-receipt');};if(failure==='gpu-scope')host.device.nextScopeError=true;
      try{await draw();}catch(e){error=e.message;}finally{owner.receiptValid=async()=>{};}
      check('ibl-failed-frame-keeps-cubes-accepted-buffers-history/'+failure,!!error&&unchanged(before),error);await draw();
      check('ibl-retry-commits-once-without-cube-reupload/'+failure,owner.frames===before.frames+1&&f.uploads.length===uploadsBefore);
    }
    for(const [name,mutate] of [
      ['missing-pass-maps',m=>{m.plan.cubeBindings=m.plan.cubeBindings.filter(b=>b.passId!==primary.recipe.id);m.cubeBindings=m.cubeBindings.filter(b=>b.passId!==primary.recipe.id);}],
      ['foreign-resource',m=>{m.plan.cubeBindings[0].resource=m.cubeBindings[0].resource='user-cube-foreign';}],
      ['orphan-pass',m=>{m.plan.cubeBindings[0].passId=m.cubeBindings[0].passId='tone';}],
      ['wrong-physical-slot',m=>{m.cubeBindings[0].binding++;}],
      ['duplicate-map',m=>{m.plan.cubeBindings.push(m.plan.cubeBindings[0]);m.cubeBindings.push(m.cubeBindings[0]);}],
      ['native-cube-type',m=>{m.passes.find(p=>p.id===primary.recipe.id).artifact.bindings.find(b=>b.group===2&&b.binding===1).wgslType='texture_cube<f32>';}],
      ['native-sampler',m=>{m.passes.find(p=>p.id===primary.recipe.id).artifact.bindings.push({group:2,binding:5,kind:'sampler',wgslType:'sampler',minBindingSize:0});}],
      ['small-metadata-uniform',m=>{m.passes.find(p=>p.id===primary.recipe.id).artifact.bindings.find(b=>b.group===2&&b.binding===0).minBindingSize=16;}],
      ['cube-numeric-alias',m=>{m.plan.passes.find(p=>p.id===primary.recipe.id).auxiliaryInput=m.plan.cubes[0].resource;}],
      ['null-maps',m=>{m.plan.cubeBindings=null;}]
    ]){const m=structuredClone(manifest);mutate(m);sign(m);const bad=fakeHost();await configure(bad);bad.descriptors.length=0;bad.textures.length=0;let error;try{await bad.host.prepare(m,pathToFileURL(file));}catch(e){error=e.message;}
      check('ibl-rehashed-forgery-before-allocation/'+name,!!error&&bad.descriptors.length===0&&bad.textures.length===0,error);await bad.host.sceneAssets.dispose();}
    const limited=fakeHost();await configure(limited);limited.descriptors.length=0;limited.textures.length=0;limited.host.device.limits.maxSampledTexturesPerShaderStage=primary.metadata.artifact.requiredLimits.sampledTexturesPerStage-1;let limitError;
    try{await limited.host.prepare(manifest,pathToFileURL(file));}catch(e){limitError=e.message;}
    check('ibl-all-groups-counted-in-device-texture-limit-before-allocation',!!limitError&&limited.descriptors.length===0&&limited.textures.length===0,limitError);await limited.host.sceneAssets.dispose();
    const beforeAllocation=snapshot(),oldOwned=new Set(host.owned),created=[],buffer=host.device.createBuffer,texture=host.device.createTexture,pipeline=host.device.createComputePipelineAsync;
    host.device.createBuffer=d=>{const b=buffer(d);created.push(b);return b;};host.device.createTexture=d=>{const t=texture(d);created.push(t);return t;};host.device.createComputePipelineAsync=async d=>{if(d.label===primary.recipe.id)throw new Error('ibl-injected-pipeline');return pipeline(d);};let allocationError;
    try{await host.prepare(manifest,pathToFileURL(file));}catch(e){allocationError=e.message;}finally{host.device.createBuffer=buffer;host.device.createTexture=texture;host.device.createComputePipelineAsync=pipeline;}
    check('ibl-partial-owner-failure-reclaims-uploaded-cubes-keeps-old-owner',!!allocationError&&created.filter(r=>r.descriptor.format==='rgba32float').length===2&&created.every(r=>r.destroyed)&&oldOwned.size===host.owned.size&&[...oldOwned].every(r=>host.owned.has(r))&&unchanged(beforeAllocation),allocationError);
    const changedFile=join(root,'ibl-changed','authoring.manifest.json'),changed=load(changedFile),beforeExchange=snapshot(),prepare=host.prepare;let candidateResources,error;
    host.prepare=async(...args)=>{const o=await prepare.call(host,...args);candidateResources=[...o.owned];let receipts=0;o.receiptValid=async()=>{if(++receipts===2)throw new Error('ibl-injected-owner-draw');};return o;};
    try{await host.apply(changed,pathToFileURL(changedFile),frame);}catch(e){error=e.message;}finally{host.prepare=prepare;}
    check('ibl-changed-candidate-failure-retains-cubes-history-and-cleans',!!error&&host.authoring===owner&&host.sceneAssets===scene&&candidateResources.length>0&&candidateResources.every(r=>r.destroyed)&&unchanged(beforeExchange),error);
    host.prepare=async(...args)=>{const o=await prepare.call(host,...args);o.receiptValid=async()=>{};return o;};await host.apply(changed,pathToFileURL(changedFile),frame);host.prepare=prepare;
    check('ibl-data-change-accepts-new-assets-and-retires-old-owner',host.authoring!==owner&&owner.disposed&&textures.every(t=>t.destroyed)&&host.report.revision===beforeExchange.revision+1&&host.authoring.cubes.size===2&&[...host.authoring.cubes.values()].some(a=>a.contentSha256!==beforeExchange.cubes.find(([old])=>old.resource===a.resource)[2]));
    await host.authoring.dispose();await scene.dispose();check('ibl-final-owner-and-scene-cleanup',host.owned.size===0&&host.resourceBytes.size===0);
    for(const fixture of ['ibl-no-uniforms','ibl-unused','ibl-shadow']){
      const path=join(root,fixture,'authoring.manifest.json'),m=load(path),v=await validateScenePacket(load(join(root,fixture,'scene.packet.json'))),test=fakeHost();await configure(test,v);
      const o=await test.host.prepare(m,pathToFileURL(path));test.host.authoring=o;o.receiptValid=async()=>{};await test.host.drawOwned(o,v.scene.frame,false);
      const passes=[...o.passes.values()].filter(p=>['gbuffer-lighting','gbuffer-layer'].includes(p.recipe.kind));
      check('ibl-alternate-actual-cook-executes/'+fixture,o.frames===1&&o.cubes.size===2&&passes.length===(fixture==='ibl-unused'?1:2));
      if(fixture==='ibl-no-uniforms'){
        check('ibl-active-cubes-without-author-uniform-retain-metadata320',passes.every(p=>p.metadata.uniforms.length===0&&p.metadata.artifact.bindings.some(b=>b.group===2&&b.binding===0&&b.minBindingSize===320)&&p.cubeBindings.every(b=>new Float32Array(p.values.bytes.buffer)[(16+b.binding-1)*4]===o.cubes.get(b.resource).mipCount)));
        const bad=structuredClone(m);bad.passes.find(p=>p.id===passes[0].recipe.id).artifact.bindings=bad.passes.find(p=>p.id===passes[0].recipe.id).artifact.bindings.filter(b=>b.group!==2||b.binding!==0);sign(bad);const broken=fakeHost();await configure(broken,v);broken.descriptors.length=0;broken.textures.length=0;let error;try{await broken.host.prepare(bad,pathToFileURL(path));}catch(e){error=e.message;}
        check('ibl-no-author-uniform-forged-missing-cube-metadata-rejected',!!error&&broken.descriptors.length===0&&broken.textures.length===0,error);await broken.host.sceneAssets.dispose();
      }
      if(fixture==='ibl-unused')check('ibl-unused-declarations-allow-texture-and-metadata-dce',passes[0].cubeBindings.length===3&&!passes[0].metadata.artifact.bindings.some(b=>b.group===2));
      if(fixture==='ibl-shadow'){
        const producer=[...o.shadows.values()][0];check('ibl-shadow-cubes-and-light-use-distinct-core-slots',o.shadows.size===1&&producer.generation===1&&passes.every(p=>p.metadata.artifact.bindings.filter(b=>b.group===2).map(b=>b.binding).sort((a,b)=>a-b).join(',')==='0,1,2,3,6,7,8'&&p.metadata.artifact.requiredLimits.samplersPerStage===0&&p.metadata.artifact.requiredLimits.sampledTexturesPerStage===10));
        const executions=test.executions.filter(e=>passes.some(p=>p.recipe.id===e.label));check('ibl-shadow-primary-layer-share-accepted-shadow-and-cubes',executions.length===2&&executions.every(e=>e.groups[2].entries.find(b=>b.binding===8).resource.texture===producer.front&&e.groups[2].entries.filter(b=>b.binding>=1&&b.binding<=3).every(b=>[...o.cubes.values()].some(a=>a.view===b.resource))));
      }
      await o.dispose();await test.host.sceneAssets.dispose();check('ibl-alternate-cleanup/'+fixture,test.host.owned.size===0&&test.host.resourceBytes.size===0);
    }
  }
  if(focus==='game'||!focus&&gameSite){
    const root=gameSite||site,file=join(root,'ibl','authoring.manifest.json'),manifest=load(file),validated=await validateScenePacket(load(join(root,'ibl','scene.packet.json'))),frame=validated.scene.frame;
    const f=fakeHost(),host=f.host;host.canvas.width=97;host.canvas.height=65;let deviceDestroyed=false;host.context.unconfigure=()=>{};host.device.destroy=()=>deviceDestroyed=true;
    const scene=new WebGpuSceneResources(host,validated);await scene.initialize();host.sceneAssets=scene;host.meshes=scene.meshes;
    const owner=await host.prepare(manifest,pathToFileURL(file));host.authoring=owner;owner.receiptValid=async()=>{};await host.drawOwned(owner,frame,false);
    const pass=owner.passes.get('lighting'),baseIntensity=pass.uniforms.intensity[0],snap=()=>({frames:owner.frames,generation:owner.generation,history:JSON.stringify(host.inspectHistory()),uniforms:JSON.stringify([...owner.passes.values()].map(p=>p.uniforms)),fronts:[...owner.resources.values()].map(r=>[r,r.front,r.front.bytes.slice()]),owned:host.owned.size,bytes:host.memory()});
    const held=s=>owner.frames===s.frames&&owner.generation===s.generation&&JSON.stringify(host.inspectHistory())===s.history&&JSON.stringify([...owner.passes.values()].map(p=>p.uniforms))===s.uniforms&&s.fronts.every(([r,b,data])=>r.front===b&&sameBytes(b.bytes,data))&&host.owned.size===s.owned;
    check('game-nonmotion-history-has-two-copies-without-extra-seed',owner.histories.length===1&&owner.histories.every(h=>!h.initial&&h.front!==h.back&&h.frames===1));
    for(const failure of ['scope','receipt']){
      const before=snap();if(failure==='scope')host.device.nextScopeError=true;let calls=0,error;owner.receiptValid=async()=>{if(failure==='receipt'&&++calls===2)throw new Error('game-injected-receipt');};
      try{await host.drawUpdate(frame,[{passId:'lighting',name:'intensity',values:[baseIntensity+.01]}],false);}catch(e){error=e.message;}finally{owner.receiptValid=async()=>{};}
      check('game-batch-failure-preserves-history-bytes-uniforms-and-budgets/'+failure,!!error&&held(before),error);
      await host.drawUpdate(frame,[{passId:'lighting',name:'intensity',values:[baseIntensity+.01]}],false);
      check('game-batch-retry-commits-reset-once/'+failure,owner.frames===before.frames+1&&owner.generation===before.generation+1&&owner.histories.every(h=>h.frames===1&&h.resetReason==='appearance-change')&&pass.uniforms.intensity[0]===baseIntensity+.01&&host.owned.size===before.owned);
      // Change appearance on the next iteration as well.
      await host.drawUpdate(frame,[{passId:'lighting',name:'intensity',values:[baseIntensity]}],false);
    }
    const beforeBad=snap(),writes=f.writes.length;let bad;
    try{await host.drawUpdate(frame,[{passId:'lighting',name:'intensity',values:[.3]},{passId:'lighting',name:'missing',values:[1]}],false);}catch(e){bad=e.message;}
    check('game-batch-prevalidates-all-uniforms-before-writing',bad==='WEBGPU_AUTHORING_UNIFORM'&&held(beforeBad)&&f.writes.length===writes,bad);
    // This C ABI model exercises JS/GPU coordination. Actual C# function pointers are tested by RenderProbe; it is not a WASM execution claim.
    let accepted='0',tick=0,time=0,sequence=0,pending=null;const stats={prepares:0,commits:0,discards:0},strings=new Map(),module={HEAPU8:new Uint8Array(1048578),_engine_alloc:()=>1,_engine_free(){},UTF8ToString:p=>strings.get(p),_engine_render_init:()=>1,_engine_render_sequence:()=>pending?.sequence||0,_engine_render_proposal:()=>{strings.set(2,JSON.stringify(pending));return 2;},_engine_render_error:()=>{strings.set(3,'model-error');return 3;},_engine_render_state:()=>{strings.set(4,accepted);return 4;},_engine_render_dispose:()=>1,
      _engine_render_prepare(p,n){if(pending)return 0;const input=JSON.parse(new TextDecoder().decode(this.HEAPU8.subarray(p,p+n))),camera=input.frameUniform.slice(),instance=frame.instances[0],values=instance.values.slice();camera[32]+=.01;values[12]+=.125;
        pending={schemaVersion:1,sequence:++sequence,tick:tick+1,timeSeconds:time+input.deltaSeconds,state:String(Number(accepted)+1),frameUniform:camera,instances:[{objectId:instance.objectId,values}],uniforms:[{passId:'lighting',name:'intensity',values:[.002]}]};stats.prepares++;return 1;},
      _engine_render_commit(s){if(pending?.sequence!==s)return 0;accepted=pending.state;tick=pending.tick;time=pending.timeSeconds;pending=null;stats.commits++;return 1;},_engine_render_discard(s){if(pending?.sequence!==s)return 0;pending=null;stats.discards++;return 1;}};
    const game=new BrowserRenderHost(module,host,frame),proposal=game.prepare(.1,[{name:'KeyA',value:1}]),beforeGame=snap();host.device.nextScopeError=true;let error;
    try{await game.draw(false);}catch(e){error=e.message;}
    check('game-failed-draw-keeps-pending-csharp-state-clock-and-accepted-gpu',!!error&&game.state()==='0'&&game.tick===0&&game.timeSeconds===0&&game.pending.proposal.sequence===proposal.sequence&&held(beforeGame));
    let rejected=false;try{game.prepare(.1,[]);}catch{rejected=true;}check('game-rejects-second-evaluation-while-proposal-pending',rejected&&stats.prepares===1);
    module.HEAPU8=new Uint8Array(2097156);strings.set(2,'changed-after-wasm-memory-growth');await game.draw(false);
    check('game-retry-uses-owned-proposal-and-commits-state-clock-once',stats.prepares===1&&stats.commits===1&&game.state()==='1'&&game.tick===1&&game.timeSeconds===.1&&game.pending===null&&game.frame.uniform[32]===frame.uniform[32]+.01);
    check('game-instance-patch-retains-static-identities',JSON.stringify({...game.frame.instances[0],values:frame.instances[0].values})===JSON.stringify(frame.instances[0])&&game.frame.instances[0].values[12]===frame.instances[0].values[12]+.125);
    game.prepare(.1,[]);game.discard();check('game-discard-does-not-advance-accepted-state-or-clock',stats.discards===1&&game.state()==='1'&&game.tick===1&&game.timeSeconds===.1);
    game.prepare(.1,[]);let release;const gate=new Promise(r=>release=r);owner.receiptValid=async()=>await gate;const drawing=game.draw(false);let busyDispose=false;
    try{await game.dispose();}catch(e){busyDispose=e.message==='BROWSER_RENDER_BUSY';}check('game-serializes-disposal-during-inflight-gpu-work',busyDispose&&game.busy&&stats.commits===1);release();await drawing;owner.receiptValid=async()=>{};
    check('game-inflight-commit-updates-candidate-once',game.tick===2&&game.timeSeconds===.2&&stats.commits===2);
    host.dead=true;const beforeStopped=snap();let stopped;try{await host.drawUpdate(frame,[],false);}catch(e){stopped=e.message;}check('game-device-loss-stops-update-before-mutation',stopped==='WEBGPU_AUTHORING_STOPPED'&&held(beforeStopped));
    await game.dispose();check('game-disposal-reclaims-render-owner-scene-and-resources',game.dead&&deviceDestroyed&&host.owned.size===0&&host.resourceBytes.size===0);
  }
  if(!focus){
  const reuseFile=join(site,'compute-reuse','authoring.manifest.json'),reuseManifest=load(reuseFile);
  const downgraded=structuredClone(reuseManifest);delete downgraded.passes[0].resourceLayout;rehash(downgraded);
  const {host:downgradeHost,descriptors:downgradeBuffers}=fakeHost();let downgradeError;
  try{await downgradeHost.prepare(downgraded,pathToFileURL(reuseFile));}catch(e){downgradeError=e.message;}
  check('new-abi-without-layout-rejected-before-allocation',downgradeError==='WEBGPU_AUTHORING_RESOURCE_LAYOUT'&&downgradeBuffers.length===0,downgradeError);
  for(const [name,mutate] of [
    ['transient-output',m=>{m.plan.buffers[0].lifetime='FrameTransient';}],
    ['every-frame-producer',m=>{m.plan.passes[0].updateMode='EveryFrame';}],
    ['unknown-mode',m=>{m.plan.passes[0].updateMode='Guess';}],
    ['pair-overwrites-prior-producer',m=>{m.plan.passes.find(p=>p.id==='pair').computePair.secondResource=m.plan.passes[0].output;}],
    ['pair-identical-destinations',m=>{const p=m.plan.passes.find(p=>p.id==='pair');p.computePair.secondResource=p.output;}],
    ['pair-wrong-format',m=>{m.plan.buffers.find(b=>b.id==='second').format='R32Float';}],
    ['compute-wrong-stage',m=>{m.plan.passes[0].program.stage='fragment';}],
    ['raster-resource',m=>{m.plan.passes.find(p=>p.id==='pair').samples.r.resource='extracted';}]
  ]){
    const m=structuredClone(reuseManifest);mutate(m);let error;
    try{validateComputeReusePlan(m.plan,m.passes);}catch(e){error=e.message;}
    check('reuse-forged-plan-rejected/'+name,error?.startsWith('WEBGPU_COMPUTE_REUSE'),error);
  }
  const {host,dispatches,groups}=fakeHost(),owner=await host.prepare(reuseManifest,pathToFileURL(reuseFile));
  host.authoring=owner;owner.receiptValid=async()=>{}; // GPU receipt contents are outside this fake-device test's scope.
  const frame={uniform:Array(52).fill(0),instances:[]};
  for(const start of [0,16])for(let i=0;i<4;i++)frame.uniform[start+i*5]=1;
  frame.uniform[36]=0;frame.uniform[37]=0;frame.uniform[38]=1;
  const ids=new Set(['lut-r','lut-rg','pair','consumer','tone']);
  const draw=async()=>{dispatches.length=0;await host.drawOwned(owner,frame,false);return dispatches.filter(id=>ids.has(id));};
  const snap=()=>JSON.stringify(owner.reuse.inspect());
  const sampleTargetsAccepted=id=>{
    const metadata=owner.passes.get(id).metadata,group=groups.findLast(g=>g.layout.passId===id);
    return metadata.samples.every(s=>group.entries.find(e=>e.binding===s.binding).resource.buffer===owner.resources.get(s.resource).front);
  };
  const accepted=new Map();
  check('reuse-cold-dispatches-all-passes',(await draw()).join(',')==='lut-r,lut-rg,pair,consumer,tone');
  for(const [id,r] of owner.resources)accepted.set(id,{front:r.front,bytes:r.front.bytes.slice()});
  for(let i=0;i<3;i++)check('reuse-unchanged-skips-retained-chain/'+i,(await draw()).join(',')==='consumer,tone');
  check('reuse-consumer-binds-accepted-pair-fronts',sampleTargetsAccepted('consumer'));
  check('reuse-accepted-front-and-both-pair-outputs-stay-stable',reuseManifest.plan.buffers.every(b=>owner.resources.get(b.resource).front===accepted.get(b.resource).front
    &&Buffer.from(owner.resources.get(b.resource).front.bytes).equals(Buffer.from(accepted.get(b.resource).bytes))));
  check('reuse-generations-and-success-counters',owner.reuse.inspect().every(s=>s.generation===1&&s.executions===1&&s.reuses===3));
  owner.setUniform('lut-r','gain',[3]);
  check('reuse-producer-change-refreshes-dependent-pair-same-frame',(await draw()).join(',')==='lut-r,pair,consumer,tone');
  check('reuse-refresh-binds-candidate-and-reused-dependencies',sampleTargetsAccepted('pair')&&sampleTargetsAccepted('consumer'));
  const beforeFailure=snap(),beforeFrames=owner.frames,beforeFronts=new Map([...owner.resources].map(([id,r])=>[id,{front:r.front,bytes:r.front.bytes.slice()}]));
  owner.setUniform('lut-r','gain',[4]);host.device.nextScopeError=true;let failure;
  try{await draw();}catch(e){failure=e.message;}
  check('reuse-failed-frame-keeps-accepted-generations-and-bytes',failure==='injected-post-failure'&&snap()===beforeFailure&&owner.frames===beforeFrames
    &&[...owner.resources].every(([id,r])=>r.front===beforeFronts.get(id).front&&Buffer.from(r.front.bytes).equals(Buffer.from(beforeFronts.get(id).bytes)))&&!host.busy,failure);
  owner.setUniform('lut-r','gain',[3]);
  check('reuse-revert-after-failure-reads-accepted-fronts',(await draw()).join(',')==='consumer,tone'&&sampleTargetsAccepted('consumer'));
  owner.setUniform('lut-r','gain',[4]);
  check('reuse-failed-frame-retries-candidate-chain',(await draw()).join(',')==='lut-r,pair,consumer,tone');
  host.resetComputeReuse('lut-rg');
  check('reuse-explicit-reset-refreshes-only-selected-chain',(await draw()).join(',')==='lut-rg,pair,consumer,tone');
  owner.setUniform('lut-r','gain',[4+1e-10]);
  check('reuse-signature-matches-uploaded-float32',(await draw()).join(',')==='consumer,tone');
  owner.setUniform('lut-r','gain',[0]);await draw();owner.setUniform('lut-r','gain',[-0]);
  check('reuse-signature-distinguishes-signed-zero',(await draw()).join(',')==='lut-r,pair,consumer,tone');
  check('reuse-inspection-returns-owned-records',(()=>{const records=host.inspectComputeReuse();records[0].generation=-1;return host.inspectComputeReuse()[0].generation!==-1;})());
  await owner.dispose();check('reuse-owner-cleanup',host.owned.size===0&&host.resourceBytes.size===0);

  const viewFile=join(site,'compute-reuse-view','authoring.manifest.json'),viewManifest=load(viewFile);
  const {host:cameraHost,dispatches:cameraDispatches}=fakeHost(),cameraOwner=await cameraHost.prepare(viewManifest,pathToFileURL(viewFile));
  cameraOwner.receiptValid=async()=>{};const cameraPass=viewManifest.plan.passes.find(p=>p.updateMode==='WhenInputsChange').id;
  await cameraHost.drawOwned(cameraOwner,frame,false);cameraDispatches.length=0;await cameraHost.drawOwned(cameraOwner,frame,false);
  check('reuse-view-unchanged-skips',!cameraDispatches.includes(cameraPass));
  frame.uniform[32]=2;cameraDispatches.length=0;await cameraHost.drawOwned(cameraOwner,frame,false);
  check('reuse-view-change-refreshes',cameraDispatches.includes(cameraPass)&&cameraOwner.reuse.inspect()[0].reason==='view-input-changed');
  await cameraOwner.dispose();
  for(const width of [2,3,4]) {
    const recipe={id:'typed',kind:'compute',output:'typed-output',updateMode:'WhenInputsChange',samples:{}};
    const state=new ComputeReuseState({passes:[recipe]});
    const pass={recipe,metadata:{uniforms:[{name:'vector',count:width}]},uniforms:{vector:new Float32Array(width).fill(1)}};
    state.begin();const cold=state.execute(pass,[2,2]);state.commit();state.begin();
    pass.uniforms.vector=new Float32Array(width).fill(2);const changed=state.execute(pass,[2,2]);state.commit();state.begin();
    pass.uniforms.vector=new Float64Array(width).fill(2+1e-10);const unchanged=!state.execute(pass,[2,2]);
    check('reuse-typed-vector-signature/'+width,cold&&changed&&unchanged);
  }
  if(options.get('--legacy')) {
    const legacyFile=resolve(options.get('--legacy')),legacy=load(legacyFile),{host:legacyHost}=fakeHost();
    check('legacy-manifest-retains-original-placement',legacy.passes.every((m,i)=>validatePassResourceLayout(legacy.plan.passes[i],m)===null));
    const legacyOwner=await legacyHost.prepare(legacy,pathToFileURL(legacyFile));legacyOwner.view=new Float32Array(44);
    check('legacy-uniform-storage-upload-compatible',[...legacyOwner.passes.values()].filter(p=>p.metadata.artifact).every(p=>{
      legacyOwner.group(p);return !!(p.values.descriptor.usage&GPUBufferUsage.STORAGE)&&!(p.values.descriptor.usage&GPUBufferUsage.UNIFORM);
    }));
    await legacyOwner.dispose();check('legacy-owner-cleanup',legacyHost.owned.size===0&&legacyHost.resourceBytes.size===0);
  }
  }
  report.status='passed';
}catch(error){report.failure=error.stack;process.exitCode=1;}
finally{globalThis.fetch=nativeFetch;writeFileSync(output,JSON.stringify(report,null,2)+'\n');}
process.stdout.write(JSON.stringify({status:report.status,checks:checks.length,failure:report.failure})+'\n');
