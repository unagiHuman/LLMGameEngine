import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {fileURLToPath,pathToFileURL} from 'node:url';

globalThis.crypto??=crypto.webcrypto;
globalThis.GPUBufferUsage??={VERTEX:1,INDEX:2,COPY_DST:4,STORAGE:8};
const args=process.argv.slice(2);
if(args.includes('--help')){console.log('node eng/verify-webgpu-mesh-validation-reuse.mjs --output <fresh-directory>');process.exit(0);}
if(args.length!==2||args[0]!=='--output')throw new Error('Specify --output <fresh-directory>');
const output=path.resolve(args[1]);if(fs.existsSync(output))throw new Error('Use a fresh output directory');fs.mkdirSync(output,{recursive:true});
const sha=data=>crypto.createHash('sha256').update(data).digest('hex');
const raw=data=>Buffer.from(data.buffer,data.byteOffset,data.byteLength);
const f32=values=>raw(new Float32Array(values)),u32=values=>raw(new Uint32Array(values));
const report={schemaVersion:1,status:'running',scope:'CPU differential validation against the immediately preceding published scene module. Owned GPUBuffer mocks only; no GPU execution, Native execution, performance or broad Target claim.',checks:[],cases:[],sources:[],cleanupErrors:[]};
const check=(name,passed,detail)=>{report.checks.push({name,passed:!!passed,...(detail===undefined?{}:{detail})});if(!passed)throw new Error(name);};
const active=[];
async function loadScene(file,label){
  const source=fs.readFileSync(file,'utf8'),absolute=source.replaceAll(/from '(\.\/[^']+)'/g,(_match,relative)=>`from '${pathToFileURL(path.resolve(path.dirname(file),relative)).href}'`);
  report.sources.push({label,path:path.relative(process.cwd(),file).replaceAll('\\','/'),sha256:sha(source),loadedSourceSha256:sha(absolute),transformation:'Only resolve relative import specifiers to the same module directory; module body unchanged.'});
  return import('data:text/javascript;base64,'+Buffer.from(absolute).toString('base64'));
}
function hostFixture(){
  const host={owned:new Set(),resourceBytes:new Map(),writes:[],created:[],width:960,height:540,options:{geometryTopologyLod:true}};
  host.own=(buffer,_owned,bytes)=>{host.owned.add(buffer);host.resourceBytes.set(buffer,bytes);return buffer;};host.memory=()=>{};
  host.device={createBuffer(descriptor){const buffer={descriptor,destroyCount:0,destroy(){this.destroyCount++;}};host.created.push(buffer);return buffer;},queue:{
    writeBuffer(buffer,offset,data){if(host.rejectWriteLabel===buffer.descriptor.label)throw new Error('diagnostic-write-failure');host.writes.push({buffer,offset,bytes:Buffer.from(raw(data))});},async onSubmittedWorkDone(){if(host.rejectCompletion)throw new Error('diagnostic-completion-failure');}
  }};return host;
}
function vertices(count=3){return Array.from({length:count},(_,i)=>[i===0?-0:i,i*.25,i%2,0,1,0,i/(count-1),i%2]).flat();}
async function fixture(module,mesh={name:'mesh',vertices:vertices(),indices:[0,1,2],fixedTopologyMotion:true}){
  const host=hostFixture(),caller=structuredClone(mesh),assets=new module.WebGpuSceneResources(host,{scene:{instanceCapacity:32,meshes:[caller],materials:[]},logicalBytes:0,sha256:'a'.repeat(64)});
  active.push(assets);await assets.initialize();return {host,assets,caller};
}
const acceptedState=({host,assets})=>({definition:assets.meshDefinitions.get('mesh'),mesh:assets.meshes[0],hash:assets.motionMeshHashes.get('mesh'),owned:host.owned.size,bytes:[...host.resourceBytes.values()].reduce((a,b)=>a+b,0),snapshot:assets.cpuDeformationSnapshot(assets.meshDefinitions.get('mesh'))});
const stateHeld=(f,s)=>f.assets.meshDefinitions.get('mesh')===s.definition&&f.assets.meshes[0]===s.mesh&&f.assets.motionMeshHashes.get('mesh')===s.hash&&f.host.owned.size===s.owned&&[...f.host.resourceBytes.values()].reduce((a,b)=>a+b,0)===s.bytes&&f.assets.cpuDeformationSnapshot(s.definition)===s.snapshot&&[s.mesh.vertex,s.mesh.index,s.mesh.previousWorld].every(b=>b.destroyCount===0);
const written=(host,buffer)=>host.writes.findLast(w=>w.buffer===buffer).bytes;
const boundsBits=bounds=>bounds&&raw(new Float64Array([...bounds.minimum,...bounds.maximum])).toString('hex');
function observe(f,candidate){
  const patch=candidate.staged[0],d=patch.definition,r=patch.resource,s=f.assets.cpuDeformationSnapshot(d);
  return {vertex:written(f.host,r.vertex).toString('hex'),index:written(f.host,r.index).toString('hex'),previousWorld:written(f.host,r.previousWorld).toString('hex'),normal:sha(f32(d.vertices.flatMap((_v,i)=>i%8===3?d.vertices.slice(i,i+3):[]))),hash:patch.hash,bounds:boundsBits(r.bounds),motionPositions:f32(s.positions).toString('hex'),motionIndices:u32(s.indices).toString('hex'),privateSnapshot:Object.isFrozen(s)&&Object.isFrozen(s.positions)&&s.indices===d.indices,vertexCount:r.vertexCount,indexCount:r.count,owned:candidate.owned.length};
}
async function stage(f,bytes,count=bytes.length/32){
  try{return {candidate:await f.assets.stageMeshes([{meshId:'mesh',vertexCount:count,vertexBytesBase64:bytes.toString('base64'),indexSha256:f.assets.indexHashes.get('mesh')}])};}catch(error){return {code:error.message};}
}
async function differential(name,pair,bytes,{count=bytes.length/32,expected,commit=false}={}){
  const before=pair.map(acceptedState),results=[];
  for(const f of pair)results.push(await stage(f,bytes,count));
  const codes=results.map(r=>r.code??'accepted');
  check(name+'-decision',codes[0]===codes[1]&&(expected===undefined||codes[0]===expected),{old:codes[0],current:codes[1],expected});
  if(results[0].candidate){
    const observations=results.map((r,i)=>observe(pair[i],r.candidate));
    check(name+'-bits-hash-motion-bounds',JSON.stringify(observations[0])===JSON.stringify(observations[1])&&observations[1].vertex===bytes.toString('hex')&&observations[1].hash===sha(Buffer.concat([bytes,written(pair[1].host,results[1].candidate.staged[0].resource.index)])),observations[1]);
    check(name+'-private-unpublished',pair.every((f,i)=>f.assets.meshDefinitions.get('mesh')===before[i].definition&&f.assets.meshes[0]===before[i].mesh));
    for(let i=0;i<pair.length;i++)commit?pair[i].assets.commitMeshes(results[i].candidate):pair[i].assets.rollbackMeshes(results[i].candidate);
    check(name+(commit?'-commit':'-rollback'),pair.every((f,i)=>commit?f.assets.meshDefinitions.get('mesh')===results[i].candidate.staged[0].definition&&[before[i].mesh.vertex,before[i].mesh.index,before[i].mesh.previousWorld].every(b=>b.destroyCount===1):stateHeld(f,before[i])&&results[i].candidate.owned.every(b=>b.destroyCount===1)&&f.assets.cpuDeformationSnapshot(results[i].candidate.staged[0].definition)===null));
  }else check(name+'-rejection-keeps-accepted',pair.every((f,i)=>stateHeld(f,before[i])));
  report.cases.push({name,inputSha256:sha(bytes),vertexCount:count,result:codes[0]});
}
const identity=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1];
const gridMesh=()=>({name:'mesh',fixedTopologyMotion:false,vertices:[0,0,0,0,1,0,0,0,1,0,0,0,1,0,1,0,0,0,1,0,1,0,0,1,1,0,1,0,1,0,1,1],indices:[0,2,1,1,2,3]});
const gridFrame=()=>({instances:[{meshId:'mesh',objectId:7,values:[...identity,...Array(24).fill(0)]}]});
const gridPlan=(w=2,h=2)=>({geometryInputs:[{meshId:'mesh',resource:'geometry',worldGrid:{width:w,height:h,objectId:7}}],buffers:[{resource:'geometry',format:'Rgba32Float',lifetime:'Retained',extent:{width:w*2,height:h}}]});
const errorCode=fn=>{try{fn();return 'accepted';}catch(error){return error.message;}};

try{
  const oldFile=path.resolve('artifacts/OceanLatest/WebGpuDrawWaitOptimization-v1/DiagnosticBaseline-v2/site/webgpu-scene.mjs'),currentFile=path.resolve('src/Engine.Rendering.WebGpu/webgpu-scene.mjs');
  const old=await loadScene(oldFile,'published-literal-oracle'),current=await loadScene(currentFile,'current-production');
  check('literal-baseline-does-not-have-new-world-grid-proof-method',old.WebGpuSceneResources.prototype.validateWorldGrids===undefined&&typeof current.WebGpuSceneResources.prototype.validateWorldGrids==='function');
  const pair=[await fixture(old),await fixture(current)];
  check('constructor-private-immutable-caller-isolation',pair.every(f=>{const d=f.assets.meshDefinitions.get('mesh');f.caller.vertices[0]=99;f.caller.indices[0]=2;return d!==f.caller&&Object.is(d.vertices[0],-0)&&d.indices[0]===0&&Object.isFrozen(d)&&Object.isFrozen(d.indices)&&!Object.isFrozen(f.caller.indices);}));
  let seed=0x279bc31d;const random=()=>{seed^=seed<<13;seed^=seed>>>17;seed^=seed<<5;return seed>>>0;};
  const special=[0,0x80000000,1,0x80000001,0x007fffff,0x00800000,0x7f7fffff,0xff7fffff,0x7f800000,0xff800000,0x7fc00001,0x7f800001,0x3f800000,0xbf800000];
  for(let i=0;i<128;i++){
    const bytes=Buffer.from(f32(vertices()));bytes.writeUInt32LE(i<special.length?special[i]:random(),(i%24)*4);
    await differential('raw-f32-'+String(i).padStart(3,'0'),pair,bytes);
  }
  const thresholdBits=new Uint32Array(new Float32Array([1e-4]).buffer)[0];
  for(const [name,word,expected] of [['below-normal-threshold',thresholdBits-1,'WEBGPU_SCENE_NORMAL'],['rounded-normal-threshold',thresholdBits,'WEBGPU_SCENE_NORMAL'],['above-normal-threshold',thresholdBits+1,'accepted']]){
    const values=vertices();values.splice(3,3,0,0,0);const bytes=Buffer.from(f32(values));bytes.writeUInt32LE(word,3*4);await differential(name,pair,bytes,{expected});
  }
  for(const [name,edit,expected] of [
    ['zero-normal',v=>v.splice(3,3,0,-0,0),'WEBGPU_SCENE_NORMAL'],
    ['normal-square-overflows-f32',v=>v.splice(3,3,3e38,1,0),'WEBGPU_SCENE_NORMAL'],
    ['normal-reduction-order',v=>v.splice(3,3,1e-4,1e-8,-1e-7),'accepted'],
    ['invalid-normal-before-late-nan',v=>{v.splice(3,3,0,0,0);v[23]=NaN;},'WEBGPU_SCENE_MESH'],
    ['invalid-normal-before-late-infinity',v=>{v.splice(3,3,0,0,0);v[23]=Infinity;},'WEBGPU_SCENE_MESH'],
    ['huge-finite-position',v=>{v[0]=Math.fround(3.4e38);v[8]=-Math.fround(3.4e38);},'accepted']
  ]){const values=vertices();edit(values);await differential(name,pair,f32(values),{expected});}
  await differential('fixed-topology-count-reject',pair,f32(vertices(4)),{expected:'WEBGPU_SCENE_MESH_TOPOLOGY'});
  const loose=[await fixture(old,{name:'mesh',vertices:vertices(4),indices:[0,1,3],fixedTopologyMotion:false}),await fixture(current,{name:'mesh',vertices:vertices(4),indices:[0,1,3],fixedTopologyMotion:false})];
  await differential('private-index-max-equals-new-count',loose,f32(vertices(3)),{expected:'WEBGPU_SCENE_MESH'});
  await differential('private-index-max-below-new-count',loose,f32(vertices(4)),{expected:'accepted'});
  await differential('variable-count-grow-commit',loose,f32(vertices(5)),{expected:'accepted',commit:true});
  await differential('cached-index-max-after-grow-still-rejects-shrink',loose,f32(vertices(3)),{expected:'WEBGPU_SCENE_MESH'});
  for(const f of loose){const d=f.assets.meshDefinitions.get('mesh');f.assets.meshDefinitions.set('mesh',{...d,indices:[0,1,5]});}
  await differential('unowned-mutable-index-no-private-proof',loose,f32(vertices(5)),{expected:'WEBGPU_SCENE_MESH'});
  for(const f of loose)f.assets.meshDefinitions.get('mesh').indices[2]=4;
  await differential('unowned-mutable-index-revalidation-recovery',loose,f32(vertices(5)),{expected:'accepted'});
  const states=pair.map(acceptedState);for(const f of pair)f.host.rejectWriteLabel='mesh-indices';
  await differential('candidate-upload-failure',pair,f32(vertices()),{expected:'diagnostic-write-failure'});
  check('upload-failure-destroys-all-partials',pair.every((f,i)=>stateHeld(f,states[i])&&f.host.created.slice(-2).every(b=>b.destroyCount===1)));
  for(const f of pair)delete f.host.rejectWriteLabel;
  await differential('same-proposal-after-upload-failure',pair,f32(vertices()),{expected:'accepted'});

  const grids=[await fixture(old,gridMesh()),await fixture(current,gridMesh())];
  const gridCheck=(name,frame,plan,definitions,expected)=>{
    const codes=grids.map((f,i)=>errorCode(()=>i===0?old.validateWorldGridScene({frame,meshes:[...(definitions?.[i]??f.assets.meshDefinitions).values()]},plan):f.assets.validateWorldGrids(frame,plan,definitions?.[i])));
    check(name,codes[0]===expected&&codes[1]===expected,{old:codes[0],current:codes[1],expected});
  };
  gridCheck('world-grid-private-cold',gridFrame(),gridPlan(),undefined,'accepted');
  gridCheck('world-grid-private-proof-repeat',gridFrame(),gridPlan(),undefined,'accepted');
  for(const f of grids){f.caller.vertices[6]=.25;f.caller.indices[0]=3;}
  gridCheck('world-grid-caller-same-array-mutation-isolated',gridFrame(),gridPlan(),undefined,'accepted');
  const mutable=grids.map(()=>new Map([['mesh',gridMesh()]]));
  gridCheck('world-grid-external-definition-first-call',gridFrame(),gridPlan(),mutable,'accepted');
  for(const map of mutable)map.get('mesh').vertices[6]=.25;
  gridCheck('world-grid-external-same-array-uv-mutation',gridFrame(),gridPlan(),mutable,'WEBGPU_WORLD_GRID_UV');
  for(const map of mutable){map.get('mesh').vertices[6]=0;map.get('mesh').indices[0]=3;}
  gridCheck('world-grid-external-same-array-index-mutation',gridFrame(),gridPlan(),mutable,'WEBGPU_WORLD_GRID_TOPOLOGY');
  for(const map of mutable)map.get('mesh').indices[0]=0;
  gridCheck('world-grid-external-restored',gridFrame(),gridPlan(),mutable,'accepted');
  gridCheck('world-grid-new-width-revalidates-private-definition',gridFrame(),gridPlan(3,2),undefined,'WEBGPU_WORLD_GRID_TOPOLOGY');
  gridCheck('world-grid-new-height-revalidates-private-definition',gridFrame(),gridPlan(2,3),undefined,'WEBGPU_WORLD_GRID_TOPOLOGY');
  const wrongLayout=gridPlan();wrongLayout.buffers[0].format='Rg32Float';
  gridCheck('world-grid-cached-proof-does-not-skip-plan-layout',gridFrame(),wrongLayout,undefined,'WEBGPU_WORLD_GRID_LAYOUT');
  const wrongObject=gridFrame();wrongObject.instances[0].objectId=8;
  gridCheck('world-grid-new-frame-object-id',wrongObject,gridPlan(),undefined,'WEBGPU_WORLD_GRID_IDENTITY_INSTANCE');
  const wrongTransform=gridFrame();wrongTransform.instances[0].values[12]=.001;
  gridCheck('world-grid-same-frame-in-place-transform-mutation',wrongTransform,gridPlan(),undefined,'WEBGPU_WORLD_GRID_IDENTITY_INSTANCE');
  const duplicate=gridFrame();duplicate.instances.push(structuredClone(duplicate.instances[0]));
  gridCheck('world-grid-duplicate-instance',duplicate,gridPlan(),undefined,'WEBGPU_WORLD_GRID_IDENTITY_INSTANCE');
  const gridBefore=grids.map(acceptedState),badGrid=gridMesh().vertices;badGrid[6]=.5;
  const invalidCandidates=[];for(const f of grids)invalidCandidates.push((await stage(f,f32(badGrid))).candidate);
  check('invalid-world-grid-candidate-stages-privately',invalidCandidates.every(Boolean)&&grids.every((f,i)=>f.assets.meshDefinitions.get('mesh')===gridBefore[i].definition));
  gridCheck('world-grid-candidate-must-not-use-accepted-proof',gridFrame(),gridPlan(),invalidCandidates.map(c=>c.definitions),'WEBGPU_WORLD_GRID_UV');
  grids.forEach((f,i)=>f.assets.rollbackMeshes(invalidCandidates[i]));
  check('world-grid-reject-rollback-old-state-held',grids.every((f,i)=>stateHeld(f,gridBefore[i])));
  gridCheck('world-grid-old-proof-valid-after-candidate-rejection',gridFrame(),gridPlan(),undefined,'accepted');
  await differential('world-grid-successful-new-private-definition',grids,f32(gridMesh().vertices),{expected:'accepted',commit:true});
  gridCheck('world-grid-committed-definition-revalidated',gridFrame(),gridPlan(),undefined,'accepted');
  check('source-remained-frozen-during-run',sha(fs.readFileSync(currentFile))===report.sources.find(s=>s.label==='current-production').sha256);
  report.status='passed';
}catch(error){report.status='failed';report.error=String(error.stack||error);process.exitCode=1;}
finally{
  for(const assets of active)try{await assets.dispose();}catch(error){report.cleanupErrors.push(String(error));}
  const clean=active.every(a=>a.host.owned.size===0&&a.host.resourceBytes.size===0&&a.resources.size===0&&a.host.created.every(b=>b.destroyCount===1));
  report.checks.push({name:'all-mock-resources-disposed-exactly-once',passed:clean});
  if(!clean||report.cleanupErrors.length){report.status='failed';process.exitCode=1;}
}
report.runnerSha256=sha(fs.readFileSync(fileURLToPath(import.meta.url)));
report.summary={checks:report.checks.length,passed:report.checks.filter(c=>c.passed).length,rawF32Cases:report.cases.filter(c=>c.name.startsWith('raw-f32-')).length,acceptedCases:report.cases.filter(c=>c.result==='accepted').length,rejectedCases:report.cases.filter(c=>c.result!=='accepted').length};
fs.writeFileSync(path.join(output,'report.json'),JSON.stringify(report,null,2));
console.log(JSON.stringify({status:report.status,...report.summary,error:report.error,cleanupErrors:report.cleanupErrors}));
