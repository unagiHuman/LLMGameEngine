// Exercise emitted reflection metadata and real runtime preparation/encoding on a fake device.
// This verifies ownership and command contracts; it does not execute WGSL or establish pixel parity.
import {readFileSync,writeFileSync,existsSync,mkdirSync} from 'node:fs';
import {resolve,join,dirname} from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {createHash} from 'node:crypto';
import {screenTileRecipe,screenTileControlBytes,validateScreenTileMetadata,screenTileBudget,prepareScreenTilePass,encodeScreenTilePass} from '../src/Engine.Rendering.WebGpu/webgpu-screen-tiles.mjs';
import {WebGpuPreparation} from '../src/Engine.Rendering.WebGpu/webgpu-preparation.mjs';
import {passTimestamps} from '../src/Engine.Rendering.WebGpu/webgpu-measurement.mjs';

const args=new Map();for(let i=2;i<process.argv.length;i+=2)args.set(process.argv[i],process.argv[i+1]);
if(!args.has('--fixtures')||!args.has('--output'))throw new Error('Use --fixtures <real Cook verification directory> --output <new-report.json>');
const directory=resolve(args.get('--fixtures')),output=resolve(args.get('--output'));
if(existsSync(output))throw new Error('Use a new output path.');
const json=file=>JSON.parse(readFileSync(file,'utf8')),clone=value=>structuredClone(value);
const checks=[],check=(name,passed,detail=null)=>{checks.push({name,passed,detail});if(!passed)throw new Error(name);};
const rejects=(name,operation)=>{let rejected=false;try{operation();}catch{rejected=true;}check(name,rejected);};
const sha=data=>createHash('sha256').update(data).digest('hex');
globalThis.GPUShaderStage={VERTEX:1,FRAGMENT:2,COMPUTE:4};
globalThis.GPUBufferUsage={COPY_SRC:4,COPY_DST:8,UNIFORM:64,STORAGE:128,INDIRECT:256};

function fixture(name){
 const folder=join(directory,name),program=json(join(folder,'program.ir.json')),proof=json(join(folder,'proof.json'));
 const artifact=type=>{const manifest=json(join(folder,type+'.manifest.json'));return {
  wgsl:type+'.wgsl',wgslSha256:manifest.wgslSha256,cacheKey:manifest.cacheKey,sourceBindingAbi:manifest.bindingAbi,
  entryPoint:manifest.entryPoint,bindings:manifest.bindings,requiredLimits:manifest.requiredLimits,uniformFields:manifest.uniformFields
 };};
 const recipe={id:name,kind:'shader',program,input:'incoming',output:'result',samples:{},uniforms:{}};
 const metadata={id:name,artifact:artifact('direct'),screenTileClassification:{proof,classifier:artifact('classifier'),active:artifact('active'),finalizer:artifact('finalizer')}};
 return {folder,recipe,metadata};
}
function hostFixture(option=true){
 const buffers=[],groups=[],pipelines=[],commands=[],report={screenTileClassification:{recipe:screenTileRecipe,enabled:option,passes:[],controlBytes:0,extraGpuPassesPerAppliedPass:2}};
 const device={limits:{maxBufferSize:2147483648,maxStorageBufferBindingSize:268435456,maxComputeWorkgroupsPerDimension:65535},
  queue:{writeBuffer(buffer,offset,value){buffer.bytes.set(new Uint8Array(value.buffer,value.byteOffset,value.byteLength),offset);}},
  createBuffer(descriptor){const buffer={descriptor,bytes:new Uint8Array(descriptor.size),destroyed:false,destroy(){this.destroyed=true;}};buffers.push(buffer);return buffer;},
  createBindGroupLayout:d=>d,createPipelineLayout:d=>d,createBindGroup(d){groups.push(d);return d;},
  createShaderModule:d=>({...d,async getCompilationInfo(){return {messages:[]};}}),
  async createComputePipelineAsync(d){const pipeline={...d,getBindGroupLayout:index=>d.layout.bindGroupLayouts[index]};pipelines.push(pipeline);return pipeline;}
 };
 const host={device,options:{screenTileClassification:option},report};
 const owner={host,device,resources:new Map([['result',{width:9,height:9}]]),owned:new Set(),
  buffer(label,size,usage){const b=device.createBuffer({label,size,usage:usage|GPUBufferUsage.COPY_SRC|GPUBufferUsage.COPY_DST});this.owned.add(b);return b;},
  group(pass,pipeline,bindings){return device.createBindGroup({layout:pipeline.getBindGroupLayout(0),entries:bindings.map(b=>({binding:b.binding,resource:{buffer:{label:'original-'+b.binding}}}))});}
 };
 owner.preparation=new WebGpuPreparation(device,report);owner.preparation.fetchBytes=async url=>{const data=readFileSync(fileURLToPath(url));return {ok:true,bytes:new Uint8Array(data).buffer};};
 owner.module=(code,label)=>owner.preparation.module(code,label);
 host.timestamps=(timing,label,category)=>passTimestamps(timing,label,category);
 const encoder={beginComputePass(descriptor){const record={label:descriptor.label,descriptor,groups:[],dispatch:null};commands.push(record);return {
  setPipeline(p){record.pipeline=p;},setBindGroup(index,group){record.groups[index]=group;},
  dispatchWorkgroups(...dimensions){record.dispatch={kind:'direct',dimensions};},
  dispatchWorkgroupsIndirect(buffer,offset){record.dispatch={kind:'indirect',buffer,offset};},end(){record.ended=true;}
 };}};
 return {host,owner,encoder,buffers,groups,pipelines,commands,dispose(){owner.preparation.close();for(const b of owner.owned)b.destroy();owner.owned.clear();}};
}
const report={status:'running',scope:'Real Slang reflection/hash metadata plus actual runtime methods on an explicit fake device; not browser WGSL execution or GPU timing.',checks};
try{
 const receipts=['ordinary','renamed','nested','eager-body-uniform'].map(fixture);
 for(const f of receipts){
  check(f.recipe.id+'/real-cook-products-admitted',validateScreenTileMetadata(f.recipe,f.metadata)===f.metadata.screenTileClassification);
  check(f.recipe.id+'/artifact-byte-hashes-match',Object.values(f.metadata.screenTileClassification).filter(a=>a.wgsl).every(a=>sha(readFileSync(join(f.folder,a.wgsl)))===a.wgslSha256));
 }
 const f=receipts[0],manifest={passes:[f.metadata],plan:{passes:[f.recipe]}};
 check('default-disabled-no-control-memory',screenTileBudget(manifest,1920,1080).logicalBytes===0);
 check('full-hd-control-words-accounted',screenTileControlBytes(1920,1080)===129616&&screenTileBudget(manifest,1920,1080,true).logicalBytes===129616);
 check('partial-tiles-and-maximum-size-bounded',screenTileControlBytes(9,9)===32&&screenTileControlBytes(4096,4096)===1048592);
 check('larger-renderer-extents-reserve-no-tile-control',screenTileBudget(manifest,4097,1,true).logicalBytes===0);
 for(const value of [null,1,'true',{},[]])rejects('non-boolean-option-'+JSON.stringify(value),()=>screenTileBudget(manifest,9,9,value));
 for(const [name,mutate] of [
  ['predicate',x=>x.screenTileClassification.proof.predicateNodeId++],
  ['outer-body',x=>x.screenTileClassification.proof.bodyNodeCount--],
  ['active-control-write',x=>x.screenTileClassification.active.bindings.find(b=>b.group===1).kind='storage-buffer'],
  ['duplicate-binding',x=>x.screenTileClassification.active.bindings.push(clone(x.screenTileClassification.active.bindings[0]))],
  ['core-storage-limit',x=>x.screenTileClassification.classifier.requiredLimits.storageBuffersPerStage=9],
  ['fractional-limit',x=>x.screenTileClassification.classifier.requiredLimits.bindGroups=1.5],
  ['wrong-private-group',x=>x.screenTileClassification.active.bindings.find(b=>b.group===1).group=2],
  ['direct-abi-identity',x=>x.screenTileClassification.active.sourceBindingAbi+='x'],
  ['finalizer-entry',x=>x.screenTileClassification.finalizer.entryPoint='otherEntry'],
  ['artifact-path',x=>x.screenTileClassification.classifier.wgsl='../classifier.wgsl']
 ]){const m=clone(f.metadata);mutate(m);rejects('tampered-'+name,()=>validateScreenTileMetadata(f.recipe,m));}
 const folded=clone(f.recipe);folded.program.nodes[0].operation='Fold';rejects('unsupported-fold-metadata-rejected',()=>validateScreenTileMetadata(folded,f.metadata));
 const input=clone(f.recipe);input.program.nodes.find(n=>n.operation==='Input').name='worldPosition';rejects('unsupported-input-metadata-rejected',()=>validateScreenTileMetadata(input,f.metadata));
 const fake=hostFixture();fake.owner.url=pathToFileURL(join(f.folder,'authoring.manifest.json'));
 const pass={recipe:f.recipe,metadata:f.metadata};await prepareScreenTilePass(fake.owner,pass);
 check('one-owned-control-allocation-and-three-pipelines',fake.buffers.length===1&&fake.pipelines.length===3&&fake.owner.owned.size===1);
 const state=pass.screenTiles,usage=state.control.descriptor.usage;
 check('control-copy-storage-without-indirect-usage',(usage&GPUBufferUsage.STORAGE)!==0&&(usage&GPUBufferUsage.INDIRECT)===0&&(usage&GPUBufferUsage.COPY_DST)!==0);
 check('active-control-read-only-classifier-write',state.privateGroups.active.layout.entries[0].buffer.type==='read-only-storage'&&state.privateGroups.classifier.layout.entries[0].buffer.type==='storage');
 // Synthetic reflection shapes exercise the generic explicit-layout path. These cases do not
 // claim that the fixture WGSL uses the replacement texture or that a real GPU accepted it.
 for(const [type,sampleType,viewDimension,multisampled] of [
  ['texture_2d_array<f32>','unfilterable-float','2d-array',false],['texture_cube<f32>','unfilterable-float','cube',false],
  ['texture_cube_array<f32>','unfilterable-float','cube-array',false],['texture_depth_2d','depth','2d',false],
  ['texture_depth_2d_array','depth','2d-array',false],['texture_2d<u32>','uint','2d',false],
  ['texture_2d<i32>','sint','2d',false],['texture_depth_multisampled_2d','depth','2d',true]
 ]){
  const texture=hostFixture(),texturePass={recipe:f.recipe,metadata:clone(f.metadata)};texture.owner.url=fake.owner.url;
  for(const artifact of [texturePass.metadata.artifact,...['classifier','active'].map(n=>texturePass.metadata.screenTileClassification[n])]){
   let binding=artifact.bindings.find(b=>b.group===0&&b.binding===5);
   if(binding)artifact.requiredLimits.storageBuffersPerStage--;
   else{binding={name:'syntheticSample',group:0,binding:5};artifact.bindings.push(binding);}
   Object.assign(binding,{kind:'sampled-texture',wgslType:type,minBindingSize:0});artifact.requiredLimits.sampledTexturesPerStage++;
  }
  await prepareScreenTilePass(texture.owner,texturePass);
  const entry=texture.pipelines[1].layout.bindGroupLayouts[0].entries.find(e=>e.binding===5).texture;
  check('generic-texture-layout-'+type,entry.sampleType===sampleType&&entry.viewDimension===viewDimension&&(entry.multisampled===true)===multisampled);texture.dispose();
 }
 check('reported-memory-matches-owner-allocation',fake.host.report.screenTileClassification.controlBytes===32&&fake.host.report.screenTileClassification.passes.join()===f.recipe.id);
 const timing={count:4096,index:0,passes:[],query:{}};
 check('tile-encoder-selected',encodeScreenTilePass(fake.owner,fake.encoder,pass,timing,'post'));
 check('counter-reset-without-map-readback',new Uint32Array(state.control.bytes.buffer).slice(0,4).join()==='0,1,1,0');
 check('separate-classify-finalize-active-passes',fake.commands.map(c=>c.label).join()===['classifier','finalizer','active'].map(n=>f.recipe.id+':screen-tile:'+n).join()&&fake.commands.every(c=>c.ended));
 check('partial-output-classified-with-ceil-grid',fake.commands[0].dispatch.dimensions.join()==='2,2');
 check('argument-finalizer-single-invocation',fake.commands[1].dispatch.dimensions.join()==='1');
 check('active-fixed-dispatch-covers-bounded-worklist',fake.commands[2].dispatch.kind==='direct'&&fake.commands[2].dispatch.dimensions.join()==='4,1,1'&&fake.commands[2].groups[1]===state.privateGroups.active);
 check('all-extra-passes-have-diagnostic-timestamps',timing.index===6&&timing.passes.length===3&&timing.passes.every(p=>p.category==='post'));
 state.control.bytes.fill(255);encodeScreenTilePass(fake.owner,fake.encoder,pass,null,'post');check('counter-reset-on-each-frame',new Uint32Array(state.control.bytes.buffer)[3]===0);
 fake.dispose();check('owned-control-fully-collected',fake.owner.owned.size===0&&fake.buffers.every(b=>b.destroyed));
 const disabled=hostFixture(false),offPass={recipe:f.recipe,metadata:f.metadata};await prepareScreenTilePass(disabled.owner,offPass);
 check('disabled-keeps-direct-without-products-or-control',!offPass.screenTiles&&disabled.buffers.length===0&&disabled.pipelines.length===0&&!encodeScreenTilePass(disabled.owner,disabled.encoder,offPass,null,'post'));disabled.dispose();
 const unsupported=hostFixture(),plainPass={recipe:f.recipe,metadata:{...f.metadata,screenTileClassification:undefined}};await prepareScreenTilePass(unsupported.owner,plainPass);check('unsupported-keeps-direct',!plainPass.screenTiles&&unsupported.buffers.length===0);unsupported.dispose();
 const large=hostFixture(),largePass={recipe:f.recipe,metadata:f.metadata};large.owner.resources.set('result',{width:4097,height:1});await prepareScreenTilePass(large.owner,largePass);
 check('larger-renderer-extent-keeps-direct-path',!largePass.screenTiles&&large.buffers.length===0&&large.host.report.screenTileClassification.fallbacks[0].reason==='tile-extent-limit');large.dispose();
 const temporal=hostFixture(),temporalPass={recipe:f.recipe,metadata:f.metadata};temporal.owner.temporal={policies:new Map([[f.recipe.id,{mode:'ray-reprojection'}]])};await prepareScreenTilePass(temporal.owner,temporalPass);
 check('temporal-mask-group-keeps-original-path',!temporalPass.screenTiles&&temporal.buffers.length===0&&temporal.host.report.screenTileClassification.fallbacks[0].reason==='temporal-ray-reprojection');temporal.dispose();
 const bad=hostFixture(),badPass={recipe:f.recipe,metadata:clone(f.metadata)};bad.owner.url=pathToFileURL(join(f.folder,'authoring.manifest.json'));badPass.metadata.screenTileClassification.active.wgslSha256='0'.repeat(64);
 let hashFailed=false;try{await prepareScreenTilePass(bad.owner,badPass);}catch(error){hashFailed=String(error).includes('artifact hash');}
 check('artifact-hash-failure-does-not-publish-execution-state',hashFailed&&!badPass.screenTiles&&bad.host.report.screenTileClassification.passes.length===0);bad.dispose();
 check('failed-preparation-control-collectible-by-owner',bad.buffers.every(b=>b.destroyed));
 report.status='passed';report.checksPassed=checks.length;report.fixtureDirectory=directory;report.recipe=screenTileRecipe;
}catch(error){report.status='failed';report.error=String(error.stack||error);throw error;}
finally{mkdirSync(dirname(output),{recursive:true});writeFileSync(output,JSON.stringify(report,null,2)+'\n');}
console.log('Screen tile runtime verified: '+checks.length+' checks. '+output);
