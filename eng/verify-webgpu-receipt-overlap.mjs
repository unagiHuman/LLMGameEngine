// Actual production transaction methods in a VM; controlled fake map/queue, no GPU.
import assert from 'node:assert/strict';
import vm from 'node:vm';
import {readFileSync,writeFileSync,mkdirSync,existsSync} from 'node:fs';
import {resolve,dirname} from 'node:path';
import {createHash} from 'node:crypto';
import {initializeHistoryStorage,planHistoryCopies,encodeHistoryCopies,commitHistoryCopies} from '../src/Engine.Rendering.WebGpu/webgpu-history-copy-reuse.mjs';
const args=process.argv.slice(2);
if(args.length!==2||args[0]!=='--output'||existsSync(args[1]))throw Error('Use --output <new-report.json>');
const output=resolve(args[1]),root=resolve(import.meta.dirname,'..'),authoringPath=resolve(root,'src/Engine.Rendering.WebGpu/webgpu-authoring.mjs'),measurementPath=resolve(root,'src/Engine.Rendering.WebGpu/webgpu-measurement.mjs');
const authoring=readFileSync(authoringPath,'utf8'),measurement=readFileSync(measurementPath,'utf8'),sha=s=>createHash('sha256').update(s).digest('hex');
function between(source,start,end){const a=source.indexOf(start),b=source.indexOf(end,a+start.length);assert.ok(a>=0&&b>a,start);return source.slice(a,b).trim();}
const drawMethod=between(authoring,'  async drawOwned(','\n  rigid('),receiptMethod=between(authoring,'  async receiptValid(','\n  async dispose('),scopeFunction=between(authoring,'async function popErrorScopePair(','\nexport async function loadAuthoringManifest(');
const submitHelpers=between(measurement,'const clock=','\nexport function readSubmissionTimings(').replace(/^export /gm,''),cpuClass=between(measurement,'export class CpuFrameTiming','\nexport function readPassTimings(').replace(/^export /gm,'');
const checks=[],traces=[],report={schemaVersion:1,status:'failed',scope:'Actual drawOwned, receiptValid, submitMeasured, CpuFrameTiming and error-scope helpers, with controlled fake buffers/queue and actual History alias planning. CPU command/lifecycle contracts only; no Build, Native, browser, GPU mathematics or speed certification.',
  source:{authoringPath,authoringSha256:sha(authoring),drawOwnedSha256:sha(drawMethod),receiptValidSha256:sha(receiptMethod),measurementPath,measurementSha256:sha(measurement)},checks,traces};
function check(name,action){action();checks.push({name,passed:true});}
function deferred(){let resolve,reject;const promise=new Promise((a,b)=>{resolve=a;reject=b;});return {promise,resolve,reject};}
async function until(predicate,label){for(let i=0;i<100;i++){if(predicate())return;await Promise.resolve();}throw Error('Did not reach '+label);}
function fixture(name,{fault=null,measured=false}={}){
  const events=[],state={fault,clockCalls:0,settled:false,attempt:0,mapCalls:0,queueWaits:0,scopePops:0},gates={geometry:deferred(),final:deferred(),queue:deferred()};
  const event=value=>events.push(value),buffer=id=>({id,value:1,bytes:new Uint8Array(64)}),read=buffer('receipt-read'),receipt=buffer('receipt');read.mapState='unmapped';
  const acceptedMesh={name:'mesh'},candidateMesh={name:'mesh',candidate:true},oldMotion={token:'accepted-motion'},candidateMotion={token:'candidate-motion'};
  const resource=id=>({id,width:2,height:2,channels:4,bytes:64,lifetime:'Retained',front:buffer(id+'-accepted'),back:buffer(id+'-candidate')});
  const out=resource('out'),geometry=resource('geometry'),history={...resource('history'),history:true,definition:{source:'out'},frames:7,generation:3};initializeHistoryStorage(history);history.front=out.front;
  const owner={disposed:false,resources:new Map([['out',out],['geometry',geometry],['history',history]]),owned:new Set([out.front,out.back,geometry.front,geometry.back,...history.historyStorage.buffers]),
    histories:[history],frames:7,generation:3,ownedBytes:384,storageBytes:256,receipt,receiptRead:read,width:2,height:2,reuseHistoryCopies:true,
    plan:{geometryInputs:[],layers:[],output:'out'},manifest:{passes:[],geometryPrepassIds:['geometry']},motionTable:buffer('motion'),
    safe:new Map([['mesh',{resource:'geometry',front:buffer('safe-accepted'),back:buffer('safe-candidate')}]]),layers:new Map(),shadows:new Map(),shadowBounds:new Map(),
    gbuffer:{},uniformPreparations:new Map(),transientGuards:new Map(),transientGuardIds:new Set(),transientBuiltinGuards:new Map(),motionPrevious:oldMotion,
    passes:new Map([['geometry',{recipe:{output:'geometry'}}],['post',{recipe:{output:'out'}}]]),
    beginHistoryFrame(){this.frameHistoryReset=new Set();event('history:begin');},allocateHistoryResetSeeds(){},releaseHistoryResetSeeds(){event('seeds:release');},
    commitHistoryFrame(){history.frames++;event('history:commit');},current(id){const r=this.resources.get(id);return r.history?r.front:r.back;},
    beginGuard(){device.queue.writeBuffer(receipt,0,new Uint32Array([0]));},
    encodeGuard(encoder,ids,safe,timing,copy=true){encoder.add('guard');if(copy)encoder.copyBufferToBuffer(receipt,0,read,0,16);},
    compute(encoder,pass){const label=pass.recipe.output==='geometry'?'geometry':'post';event('encode:'+label);device.queue.writeBuffer(buffer(label+'-uniform'),0,new Uint32Array([1]));if(label==='post'&&state.fault==='encode')throw Error('diagnostic-cpu-encode');encoder.add(label,()=>{this.resources.get(pass.recipe.output).back.value=2;});},
    framePreparationCache:{reset(){event('cache:reset');},inspect(){return {enabled:true};}},
    reuse:{reusedResources:new Set(),begin(){event('reuse:begin');},commit(){event('reuse:commit');}},
    temporal:{begin(){event('temporal:begin');},commit(){event('temporal:commit');},rollback(){event('temporal:rollback');}},
    topology:{begin(){event('topology:begin');},encodeValidation(encoder){encoder.add('integer-guard');},encodeGather(encoder){encoder.add('gather');},commit(){event('topology:commit');},rollback(){event('topology:rollback');},inspect(){return {applied:true};}}};
  read.mapAsync=async()=>{const label=state.mapCalls++%2===0?'geometry':'final';event('map:'+label+':start');read.mapState='pending';try{const result=await gates[label].promise;read.mapState='mapped';read.bytes.fill(0);if(result==='invalid')new Uint32Array(read.bytes.buffer)[0]=1;event('map:'+label+':settled');}catch(error){read.mapState='unmapped';event('map:'+label+':rejected');throw error;}};
  read.getMappedRange=()=>{assert.equal(read.mapState,'mapped');event('receipt:read');return read.bytes.buffer.slice(0,16);};read.unmap=()=>{assert.equal(read.mapState,'mapped');read.mapState='unmapped';event('receipt:unmap');};
  function encoder(label){const actions=[];event('encoder:'+label);return {label,add(name,action=()=>{}){actions.push({name,action});},
    copyBufferToBuffer(source,from,target,to,size){if(target===read){assert.equal(read.mapState,'unmapped','receipt copy encoded during pending/mapped read');event('receipt:copy-encode:'+label);}actions.push({name:'copy',action:()=>{if(target!==read)target.value=source.value;}});},
    beginComputePass(){return {end(){}};},resolveQuerySet(){},finish(){event('finish:'+label);return {label,actions};}};}
  const device={pushErrorScope(){event('scope:push');},async popErrorScope(){state.scopePops++;event('scope:pop');return null;},
    createCommandEncoder:d=>encoder(d.label),queue:{writeBuffer(target){event('write:'+target.id);},submit(commands){for(const command of commands){assert.equal(read.mapState,'unmapped','submit while receipt mapped');event('submit:'+command.label);command.actions.forEach(a=>a.action());}},async onSubmittedWorkDone(){state.queueWaits++;event('queue:wait');await gates.queue.promise;event('queue:done');}}};
  const sceneAssets={scene:{materials:[],instanceCapacity:1},meshes:[acceptedMesh],candidateMeshes:null,
    async stageMeshes(){event('mesh:stage');return {staged:[{definition:{name:'mesh'}}],definitions:new Map([['mesh',{}]]),meshes:[candidateMesh]};},validateWorldGrids(){},
    commitMeshes(candidate){this.meshes=candidate.meshes;event('mesh:commit');},rollbackMeshes(){event('mesh:rollback');}};
  const host={device,sceneAssets,meshes:[acceptedMesh],instances:buffer('instances'),uniform:buffer('view'),options:{},report:{normalGuardReadbackBytes:0,authoringFrames:0,frames:0},width:2,height:2,busy:false};owner.host=host;
  class Culling{view(){return {};}inspect(){return {};}}
  const context=vm.createContext({Map,Set,Array,Float32Array,Uint32Array,Uint8Array,ArrayBuffer,structuredClone,Promise,Error,GPUMapMode:{READ:1},
    performance:{now(){state.clockCalls++;if(!measured)throw Error('normal Draw touched diagnostic clock');return state.clockCalls;}},
    fail:(code,detail='')=>Error(code+(detail?': '+detail:'')),finite:Number.isFinite,clone:structuredClone,sceneInstanceCapacity:()=>1,
    validateForwardFrame(){},validateWorldGridFrame(){},validateLayerFrame(){},validateShadowFrame(){},currentViewUniforms:()=>[],
    prepareMotionFrame:()=>({data:new Float32Array(4),current:candidateMotion,observation:{},discontinuity:false}),FrustumCullingFrame:Culling,
    encodeShadows(){event('encode:shadows');},planLayerRasterReuse:()=>({applied:false,observation:{}}),encodeSceneGBufferRaster(){event('encode:raster');},
    encodeGBufferGuides(){event('encode:guides');},commitShadows(){event('shadow:commit');},planHistoryCopies,encodeHistoryCopies,commitHistoryCopies});
  vm.runInContext(submitHelpers+'\n'+cpuClass+'\n'+scopeFunction+'\nglobalThis.actual={'+drawMethod+','+receiptMethod+'};',context);
  host.drawOwned=context.actual.drawOwned;owner.receiptValid=context.actual.receiptValid;
  const frame={uniform:new Array(52).fill(0),instances:[]},timing=measured?{count:4096,index:0,passes:[],query:{},resolve:buffer('query-resolve'),read:buffer('query-read')}:null;
  let result=null;const start=()=>{state.settled=false;state.attempt++;const promise=host.drawOwned(owner,frame,false,timing).then(value=>{state.settled=true;result={value};return result;},error=>{state.settled=true;result={error};return result;});return promise;};
  const accepted=()=>({out:out.front,geometry:geometry.front,historyFront:history.front,historyBack:history.back,frames:owner.frames,generation:owner.generation,motion:owner.motionPrevious,meshes:sceneAssets.meshes});
  const original=accepted();
  const held=()=>{const a=accepted();for(const key of Object.keys(original))assert.equal(a[key],original[key],name+'/'+key);assert.equal(out.front.value,1);assert.equal(geometry.front.value,1);};
  return {name,events,state,gates,host,owner,read,original,held,accepted,start,frame,timing,get result(){return result;},retry(){for(const k of Object.keys(gates))gates[k]=deferred();state.mapCalls=0;state.fault=null;},save(){traces.push({name:this.name,events:[...events],clockCalls:state.clockCalls,mapCalls:state.mapCalls,queueWaits:state.queueWaits,scopePops:state.scopePops});}};
}
async function success(f){
  const operation=f.start();await until(()=>f.events.includes('encode:post'),'CPU post encode');
  check(f.name+'/encode-overlaps-pending-geometry-map',()=>{assert.equal(f.read.mapState,'pending');assert.equal(f.host.busy,true);assert.deepEqual(f.events.filter(e=>e.startsWith('submit:')),['submit:common-geometry-prepass']);f.held();});
  check(f.name+'/new-queue-writes-follow-prepass-submit',()=>{assert.ok(f.events.indexOf('write:post-uniform')>f.events.indexOf('submit:common-geometry-prepass'));});
  f.gates.geometry.resolve();await until(()=>f.events.includes('map:final:start'),'post submit and final map');
  check(f.name+'/receipt-unmapped-before-final-copy-and-post-submit',()=>{const unmap=f.events.indexOf('receipt:unmap');assert.ok(unmap<f.events.indexOf('receipt:copy-encode:common-scene-and-post'));assert.ok(unmap<f.events.indexOf('submit:common-scene-and-post'));assert.equal(f.events.filter(e=>e==='queue:wait').length,0);f.held();});
  f.gates.final.resolve();await until(()=>f.events.includes('queue:wait'),'commit completion');
  if(!f.events.includes('submit:common-commit')){f.gates.queue.resolve();const failed=await operation;throw Error('Fixture failed before commit submit: '+failed.error?.stack);}
  check(f.name+'/accepted-History-motion-held-until-commit-completion',()=>{assert.equal(f.state.settled,false);f.held();assert.ok(f.events.includes('submit:common-commit'),f.events.join('\n'));});
  f.gates.queue.resolve();const result=await operation;
  check(f.name+'/successful-commit-unchanged-two-maps-one-queue-wait',()=>{assert.equal(result.error,undefined);assert.equal(result.value,true);assert.equal(f.state.mapCalls,2);assert.equal(f.state.queueWaits,1);assert.equal(f.host.report.normalGuardReadbackBytes,32);assert.equal(f.owner.frames,8);assert.equal(f.host.busy,false);assert.equal(f.owner.motionPrevious.token,'candidate-motion');assert.equal(f.owner.histories[0].front,f.owner.resources.get('out').front);assert.ok(f.events.indexOf('queue:done')<f.events.indexOf('mesh:commit'));assert.equal(f.events.filter(e=>e==='mesh:rollback').length,0);assert.equal(f.state.scopePops,4);});
  if(!f.timing)check(f.name+'/normal-path-has-zero-diagnostic-clock-calls',()=>assert.equal(f.state.clockCalls,0));
  else check(f.name+'/measured-path-keeps-three-submit-and-two-receipt-records',()=>{assert.deepEqual(Array.from(f.timing.submissions,x=>x.label),['geometry','scene-post','commit']);assert.deepEqual(Array.from(f.timing.receipts,x=>[x.label,x.status]),[['geometry','passed'],['scene-post','passed']]);assert.ok(f.state.clockCalls>0);assert.equal(f.timing.cpu.finished,true);});
  f.save();
}
async function failure(name,{cpu=false,invalid=false,mapReject=false,finalInvalid=false}={}){
  const f=fixture(name,{fault:cpu?'encode':null}),operation=f.start();await until(()=>f.events.includes('encode:post'),'post encode or throw');
  check(name+'/pending-map-defers-rejection-cleanup',()=>{assert.equal(f.state.settled,false);assert.equal(f.state.queueWaits,0);assert.ok(!f.events.includes('mesh:rollback'));f.held();});
  if(mapReject)f.gates.geometry.reject(Error('diagnostic-geometry-map'));
  else f.gates.geometry.resolve(invalid?'invalid':undefined);
  if(finalInvalid){await until(()=>f.events.includes('map:final:start'),'final failure map');f.gates.final.resolve('invalid');}
  await until(()=>f.events.includes('queue:wait'),'failure-only queue drain');
  check(name+'/failure-drains-before-rollback-and-busy-release',()=>{assert.equal(f.state.settled,false);assert.ok(!f.events.includes('mesh:rollback'));assert.equal(f.host.busy,true);assert.equal(f.read.mapState,'unmapped');f.held();});
  f.gates.queue.resolve();const result=await operation;
  check(name+'/expected-error-priority-and-accepted-state-held',()=>{assert.ok(result.error);const expected=mapReject?/diagnostic-geometry-map/:invalid||finalInvalid?/WEBGPU_AUTHORING_GPU_INVALID/:/diagnostic-cpu-encode/;assert.match(result.error.message,expected);f.held();assert.equal(f.host.busy,false);assert.equal(f.host.sceneAssets.candidateMeshes,null);assert.equal(f.host.meshes[0],f.original.meshes[0]);assert.equal(f.state.queueWaits,1);assert.ok(f.events.indexOf('queue:done')<f.events.indexOf('mesh:rollback'));assert.ok(f.events.includes('topology:rollback'));assert.ok(f.events.includes('temporal:rollback'));assert.ok(!f.events.includes('history:commit'));assert.ok(!f.events.includes('topology:commit'));assert.equal(f.state.scopePops,2);assert.equal(f.state.clockCalls,0);});
  check(name+'/failed-geometry-never-submits-post-or-commit',()=>{assert.ok(!f.events.includes('submit:common-commit'));if(!finalInvalid)assert.ok(!f.events.includes('submit:common-scene-and-post'));});
  f.save();return f;
}
try{
  await success(fixture('normal-no-timing'));
  await success(fixture('measured',{measured:true}));
  await failure('cpu-encode-error',{cpu:true});
  await failure('geometry-reject-after-encode',{invalid:true});
  const retry=await failure('geometry-reject-prioritizes-over-cpu-error',{cpu:true,invalid:true});
  await failure('map-rejection-prioritizes-over-cpu-error',{cpu:true,mapReject:true});
  await failure('final-guard-rejection',{finalInvalid:true});
  retry.events.length=0;retry.host.report.normalGuardReadbackBytes=0;retry.state.queueWaits=0;retry.state.scopePops=0;retry.retry();retry.name='same-owner-same-frame-retry';await success(retry);
  report.status='passed';report.passedCount=checks.length;
}catch(error){report.error={message:error.message,stack:error.stack};throw error;}
finally{mkdirSync(dirname(output),{recursive:true});writeFileSync(output,JSON.stringify(report,null,2)+'\n');console.log(JSON.stringify({status:report.status,passedCount:report.passedCount,error:report.error?.message,output}));}
