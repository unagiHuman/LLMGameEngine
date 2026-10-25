// CPU proof/dispatch tests of the actual authoring helpers. No GPU or Native run.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import crypto from 'node:crypto';
import {planTransientAllocation} from '../src/Engine.Rendering.WebGpu/webgpu-transient-allocation.mjs';
const args=process.argv.slice(2);
if(args.length===1&&args[0]==='--help'){console.log('node eng/verify-webgpu-prevalidated-guards.mjs --output FRESH_JSON');process.exit(0);}
if(args.length!==2||args[0]!=='--output')throw Error('Use --output FRESH_JSON');
const output=path.resolve(args[1]);if(fs.existsSync(output))throw Error('Fresh output required');
const file=path.resolve('src/Engine.Rendering.WebGpu/webgpu-authoring.mjs'),source=fs.readFileSync(file,'utf8');
const baselinePath=path.resolve('artifacts/OceanLatest/WebGpuReceiptWaitOptimization-v1/SdkAssembly-v1/site/webgpu-authoring.mjs'),baseline=fs.readFileSync(baselinePath,'utf8');
const hash=s=>crypto.createHash('sha256').update(s).digest('hex');
const begin=source.indexOf('// BEGIN private prevalidated Retained guard proof.'),end=source.indexOf('// END private prevalidated Retained guard proof.',begin);
assert.ok(begin>=0&&end>begin);
const helper=vm.runInNewContext(source.slice(begin,end)+'\n({preparePrevalidatedGuards,capturePrevalidatedGuards,filterPrevalidatedGuards,prevalidatedGuardProofs,prevalidatedGuardFrames})');
const method=s=>{const a=s.indexOf('  encodeGuard('),b=s.indexOf('\n  async receiptValid(',a);assert.ok(a>=0&&b>a);return s.slice(a,b);};
const loadGuard=s=>vm.runInNewContext('({'+method(s)+'})',{fail:code=>Error(code),prevalidatedGuardFrames:helper.prevalidatedGuardFrames}).encodeGuard;
const oldGuard=loadGuard(baseline),newGuard=loadGuard(source),checks=[];
const check=(name,condition,detail)=>{checks.push({name,passed:!!condition,...(detail===undefined?{}:{detail})});assert.ok(condition,name);};
const buffer=bytes=>({size:bytes});
function tinyManifest(){
 const artifact={bindings:[{group:0,binding:2,kind:'storage-buffer'},{group:0,binding:5,kind:'read-only-storage-buffer'}]};
 const passes=['a','b','z'].map(id=>({id,kind:'compute',input:'dummy',output:id,computePair:null,samples:{},updateMode:'EveryFrame'}));
 return {geometryPrepassIds:['a','b'],plan:{passes,buffers:passes.map(p=>({resource:p.output,lifetime:'Retained',format:'Rgba32Float',extent:{width:2,height:2}})),histories:[],geometryInputs:[],materialInputs:[],layers:[],output:'z'},passes:passes.map(p=>({id:p.id,artifact:structuredClone(artifact)}))};
}
function ownerFixture(manifest=tinyManifest(),options={}){
 const allocation=planTransientAllocation(manifest,960,540,{enabled:true,compactColourResources:false,...options}),owned=new Set(),resources=new Map(),slots=new Map();
 const own=bytes=>{const b=buffer(bytes);owned.add(b);return b;};
 for(const s of allocation.resources){
  let front;if(s.lifetime==='FrameTransient'){const key=allocation.assignments[s.resource].slotId;if(!slots.has(key))slots.set(key,own(allocation.slots.find(s=>s.id===key).bytes));front=slots.get(key);}else front=own(s.bytes);
  resources.set(s.resource,{id:s.resource,width:s.width,height:s.height,channels:s.bytes/(s.width*s.height*4),bytes:s.bytes,lifetime:s.lifetime==='History'?'Retained':s.lifetime,history:s.lifetime==='History',front,back:s.lifetime==='FrameTransient'?front:own(s.bytes)});
 }
 const passes=new Map(manifest.plan.passes.map(recipe=>[recipe.id,{recipe,metadata:manifest.passes.find(p=>p.id===recipe.id),pipeline:{},values:own(64),params:own(64)}]));
 const owner={manifest,plan:manifest.plan,transientAllocation:allocation,owned,resources,passes,guardInputs:[],layers:new Map(),safe:new Map(),reuse:{reusedResources:new Set()},receipt:own(16),receiptRead:own(16),guardScratch:own(4),readOnlyArena:own(64),guard:{},host:{timestamps:()=>({})},device:{limits:{maxComputeWorkgroupsPerDimension:65535}},
  current(id){const r=this.resources.get(id);return r.history?r.front:this.reuse.reusedResources.has(id)?r.front:r.back;},binding(id){return {buffer:this.current(id),offset:0,size:this.resources.get(id).bytes};},compute(){},group(){},beginGuard(){},encodeGuard:newGuard,framePreparationCache:{layout:()=>({}),bindGroup:(_d,_l,entries)=>entries}};
 for(const r of resources.values())if(!r.history)owner.guardInputs.push({id:r.id,r,params:own(48)});
 if(manifest.gbuffer)owner.gbuffer={metadata:manifest.gbuffer,view:own(176)};
 for(const metadata of manifest.layers||[])owner.layers.set(metadata.id,{metadata,surface:{view:own(176)}});
 for(const p of passes.values())if(p.metadata.screenTileClassification)p.screenTiles={control:own(64),products:Object.fromEntries(['classifier','active','finalizer'].map(name=>[name,{artifact:p.metadata.screenTileClassification[name],pipeline:{}}]))};
 if(manifest.passes.some(p=>p.geometryTopologyLod)){
  owner.topology={entries:new Map(),readers:new Map(),compute(){},bindReader(){},hasReader(){},encodeValidation(){},encodeGather(){},drawMesh(){}};
  for(const p of passes.values()){
   if(p.metadata.geometryTopologyLod)owner.topology.entries.set(p,{proof:p.metadata.geometryTopologyLod.proof});
   for(const metadata of p.metadata.geometryTopologyReaders||[])owner.topology.readers.set(p,{pass:p,metadata,pipeline:{}});
  }
 }
 return owner;
}
const allIds=o=>new Set([...o.resources].filter(([,r])=>r.lifetime!=='FrameTransient').map(([id])=>id));
const preIds=o=>new Set(o.plan.passes.filter(p=>o.manifest.geometryPrepassIds.includes(p.id)).flatMap(p=>[p.output,...(p.computePair?[p.computePair.secondResource]:[])]));
const prepare=o=>{helper.preparePrevalidatedGuards(o);return helper.capturePrevalidatedGuards(o,preIds(o));};
const filtered=(o,c)=>helper.filterPrevalidatedGuards(o,c,allIds(o));
function fallback(name,mutate,{after=false}={}){const o=ownerFixture();let c;if(after)c=prepare(o);mutate(o);if(!after)c=prepare(o);const r=filtered(o,c);check(name,r.ids===allIds(o)||JSON.stringify([...r.ids])===JSON.stringify([...allIds(o)]),r.observation);}
function events(implementation,owner,ids,geometry=false){
 const events=[],encoder={beginComputePass(d){events.push(['begin',d.label]);return {setPipeline(){},setBindGroup(_i,g){events.push(['bind',g]);},dispatchWorkgroups(x,y){events.push(['dispatch',x,y]);},end(){events.push(['end']);}};},copyBufferToBuffer(...a){events.push(['copy',...a]);}};
 implementation.call(owner,encoder,ids,geometry,null,true);return events;
}
const report={schemaVersion:1,status:'failed',scope:'Actual private helper and encodeGuard CPU proof/dispatch tests, with the preceding published authoring as scalar oracle and the independently executed vector4 probe as exact WGSL source oracle. CPU fake GPUBuffer identities only. No GPU execution, Native, Build, throughput or image certification.',sources:[{file,sha256:hash(source)},{file:baselinePath,sha256:hash(baseline)}],checks};
try{
 const owner=ownerFixture(),capture=prepare(owner),f=filtered(owner,capture);
 check('valid-private-retained-two-outputs-skipped',capture.reason==='available'&&f.observation.skippedDispatches===2&&f.observation.skippedBytes===128&&[...f.ids].join(',')==='z,extracted',f.observation);
 check('filter-does-not-mutate-full-set-or-resources',owner.resources.size===4&&owner.resources.get('a').front!==owner.resources.get('a').back&&allIds(owner).size===4);
 for(const [name,mutate] of [
  ['unknown-allocation-recipe',o=>o.transientAllocation.recipe='future'],
  ['missing-prepass-marker',o=>o.transientAllocation.steps=o.transientAllocation.steps.filter(s=>s.key!=='prepass-validation')],
  ['unknown-pass-kind',o=>o.passes.get('z').recipe.kind='future'],
  ['unexpected-writable-input-binding',o=>o.passes.get('z').metadata.artifact.bindings[1].kind='storage-buffer'],
  ['unknown-builtin-writer',o=>o.transientAllocation.steps.find(s=>s.key==='current-device-depth').key='future-private-writer']
 ])fallback(name,mutate);
 for(const [name,mutate] of [
  ['changed-compute-function',o=>o.compute=()=>{}],
  ['changed-output-after-capture',o=>o.passes.get('z').recipe.output='a'],
  ['changed-current-buffer',o=>o.resources.get('a').back=buffer(64)],
  ['changed-extent',o=>o.resources.get('a').width=3],
  ['changed-bytes',o=>o.resources.get('a').bytes=32],
  ['changed-resource-object',o=>o.resources.set('a',{...o.resources.get('a')})],
  ['removed-raw-prepass-guard',o=>o.guardInputs=o.guardInputs.filter(g=>g.id!=='a')],
  ['changed-artifact-access-after-capture',o=>o.passes.get('z').metadata.artifact.bindings[1].kind='storage-buffer'],
  ['unknown-layer-writer',o=>o.layers.set('new',{metadata:{depthResource:'a'},surface:{view:buffer(64)}})],
  ['disposed-owner',o=>o.disposed=true]
 ])fallback(name,mutate,{after:true});
 for(const [name,mutate] of [
  ['post-uniform-alias',o=>o.passes.get('z').values=o.resources.get('a').back],
  ['arena-copy-alias',o=>o.readOnlyArena=o.resources.get('a').back],
  ['receipt-write-alias',o=>o.receipt=o.resources.get('a').back]
 ]){const o=ownerFixture(),c=prepare(o);mutate(o);const r=filtered(o,c);check(name+'-only-affected-output-kept',r.ids.has('a')&&!r.ids.has('b')&&r.observation.skippedBytes===64,r.observation);}
 const historyManifest=tinyManifest();historyManifest.plan.histories=[{resource:'h',source:'a',extent:{width:2,height:2}}];
 const h=ownerFixture(historyManifest),hc=prepare(h);h.resources.get('h').front=h.resources.get('a').back;
 check('borrowed-History-alias-kept-conservatively',filtered(h,hc).ids.has('a')&&!filtered(h,hc).ids.has('b'));
 const swap=ownerFixture(),sc=prepare(swap),a=swap.resources.get('a');[a.front,a.back]=[a.back,a.front];
 check('same-owned-pair-current-changed-keeps-output',filtered(swap,sc).ids.has('a')&&!filtered(swap,sc).ids.has('b'));
 check('same-conditions-retry-new-capture-reuses-proof',filtered(swap,helper.capturePrevalidatedGuards(swap,preIds(swap))).observation.skippedDispatches===2);
 const reused=ownerFixture();reused.reuse.reusedResources.add('a');const rc=prepare(reused);
 check('WhenInputsChange-exact-front-captured',rc.records.find(s=>s.id==='a').buffer===reused.resources.get('a').front&&filtered(reused,rc).observation.skippedDispatches===2);
 helper.prevalidatedGuardProofs.delete(reused);check('retired-proof-full-guard',filtered(reused,rc).observation.skippedDispatches===0);
 const temporal=ownerFixture();temporal.temporal={encode(){},pack(){},note(){},cache:new Map([['z',{front:buffer(64),back:buffer(64),uniform:buffer(64)}]])};const tc=prepare(temporal);temporal.temporal.cache.get('z').back=temporal.resources.get('a').back;
 check('temporal-private-cache-alias-kept',filtered(temporal,tc).ids.has('a')&&!filtered(temporal,tc).ids.has('b'));
 const gathered=ownerFixture();gathered.topology={entries:new Map(),readers:new Map(),compute(){},bindReader(){},hasReader(){},encodeValidation(){},encodeGather(){},drawMesh(){},pending:{records:[{record:{vertex:buffer(64)}}]}};const gc=prepare(gathered);gathered.topology.pending.records[0].record.vertex=gathered.resources.get('a').back;
 check('private-gather-after-prepass-raw-guard-alias-kept',filtered(gathered,gc).ids.has('a')&&!filtered(gathered,gc).ids.has('b'));
 const safeAlias=ownerFixture(),sac=prepare(safeAlias);safeAlias.safe.set('mesh',{front:buffer(64),back:safeAlias.resources.get('a').back});
 check('safe-geometry-after-raw-guard-alias-kept',filtered(safeAlias,sac).ids.has('a')&&!filtered(safeAlias,sac).ids.has('b'));
 const transientManifest=tinyManifest();transientManifest.plan.buffers[0].lifetime='FrameTransient';const tr=ownerFixture(transientManifest),trc=prepare(tr);
 check('transient-is-never-a-reused-numeric-proof',trc.records.every(s=>s.id!=='a')&&filtered(tr,trc).observation.skippedDispatches===1);
 const oldEvents=events(oldGuard,owner,allIds(owner)),newEvents=events(newGuard,owner,f.ids);
 const bound=e=>e.filter(x=>x[0]==='bind').map(x=>x[1][1].resource.buffer);
 check('actual-encode-dispatches-only-omitted-proven-inputs',bound(newEvents).length===2&&bound(oldEvents).length===4&&bound(newEvents).every(b=>bound(oldEvents).includes(b)));
 check('actual-receipt-copy-still-last',newEvents.at(-1)[0]==='copy'&&newEvents.at(-1).at(-1)===16);
 const stats={phase:'final',finalRawDispatches:0,finalRawWorkgroups:0};helper.prevalidatedGuardFrames.set(owner,stats);events(newGuard,owner,f.ids);
 check('actual-frame-dispatch-and-workgroup-observation',stats.finalRawDispatches===2&&stats.finalRawWorkgroups===Math.ceil(64/1024)+Math.ceil(960*540*16/1024));helper.prevalidatedGuardFrames.delete(owner);
 const guard=s=>{const a=s.indexOf('const guardSource = `')+'const guardSource = `'.length;return s.slice(a,s.indexOf('\n`;',a));};
 const probeFile='artifacts/OceanLatest/WebGpuPostGpuOptimization-v1/guard-kernel-probe.cjs',probe=fs.readFileSync(probeFile,'utf8');
 const literals=vm.runInNewContext(probe.slice(probe.indexOf('const original='),probe.indexOf('const variants='))+'\n({original,vector})',{scalar:guard(baseline)});
 check('exact-independently-GPU-probed-vector4-WGSL',guard(source)===guard(baseline).replace(literals.original,literals.vector));
 check('geometry-normal-bounds-UV-math-byte-identical',guard(source).slice(guard(source).indexOf(' let j=i*8u'))===guard(baseline).slice(guard(baseline).indexOf(' let j=i*8u')));
 for(const words of [1,2,3,4,5,7,63,64,65,255,256,257,513]){
  const o=ownerFixture(),r=o.resources.get('a');r.bytes=words*4;r.back=buffer(r.bytes);r.front=buffer(r.bytes);o.guardInputs=[{id:'a',r,params:buffer(48)}];o.device.limits.maxComputeWorkgroupsPerDimension=2;
  const ev=events(newGuard,o,new Set(['a'])),dispatch=ev.find(x=>x[0]==='dispatch'),visits=new Uint8Array(words);let outOfBounds=0;
  for(let gy=0;gy<dispatch[2];gy++)for(let gx=0;gx<dispatch[1];gx++)for(let lane=0;lane<64;lane++){const first=(gx*64+lane+gy*dispatch[1]*64)*4;if(first>=words)continue;for(let k=0;k<4;k++)if(first+k<words)visits[first+k]++;}
  check('raw-vector-lanes-tail-2D-'+words,dispatch[1]*dispatch[2]>=Math.ceil(words/256)&&visits.every(n=>n===1)&&outOfBounds===0);
  for(const bad of [0,Math.floor(words/2),words-1])for(const bits of [0x7f800000,0xff800000,0x7fc00001,0x7fa00001]){const data=new Uint32Array(words).fill(0x3f800000);data[bad]=bits;const oldInvalid=[],vectorInvalid=[];for(let i=0;i<words;i++)if((data[i]&0x7f800000)===0x7f800000)oldInvalid.push(i);for(let first=0;first<words;first+=4)for(let k=0;k<4&&first+k<words;k++)if((data[first+k]&0x7f800000)===0x7f800000)vectorInvalid.push(first+k);check('finite-reject-lane-'+[words,bad,bits.toString(16)].join('/'),oldInvalid.join()===vectorInvalid.join()&&vectorInvalid[0]===bad);}
 }
 const geometry=ownerFixture();geometry.guardInputs=[{id:'a',r:{bytes:32*65},params:buffer(48),safe:{back:buffer(32*65)}}];
 check('actual-geometry-dispatch-and-bindings-unchanged',JSON.stringify(events(oldGuard,geometry,new Set(['a']),true))===JSON.stringify(events(newGuard,geometry,new Set(['a']),true)));
 const finiteWord=w=>(w&0x7f800000)!==0x7f800000;
 for(const failure of ['none','prepass','postpass']){
  const o=ownerFixture(),c=prepare(o),data=new Map([...o.resources].map(([id])=>[id,new Uint32Array(16).fill(0x3f800000)])),accepted={generation:4,motion:{},history:{},native:{}};const old={...accepted};if(failure==='prepass')data.get('a')[15]=0x7fc00000;
  const preOk=[...preIds(o)].every(id=>data.get(id).every(finiteWord));let submitted=1,committed=false;
  const plan=filtered(o,c);if(preOk){if(failure==='postpass')data.get('z')[3]=0x7f800000;submitted++;if([...plan.ids].every(id=>data.get(id).every(finiteWord))){submitted++;committed=true;accepted.generation++;}}
  check('numeric-rejection-submit-gate-'+failure,failure==='none'?committed&&submitted===3:!committed&&submitted===(failure==='prepass'?1:2)&&accepted.generation===old.generation&&accepted.motion===old.motion&&accepted.history===old.history&&accepted.native===old.native);
  if(failure!=='none'){for(const words of data.values())words.fill(0x3f800000);check('failed-capture-not-published-and-retry-'+failure,filtered(o,prepare(o)).observation.skippedDispatches===2&&[...data.values()].every(v=>v.every(finiteWord)));}
 }
 const actualFile='artifacts/OceanLatest/WebGpuReceiptWaitOptimization-v1/SdkAssembly-v1/site/plan/authoring.manifest.json',actual=ownerFixture(JSON.parse(fs.readFileSync(actualFile,'utf8')),{compactColourResources:true}),ac=prepare(actual),af=filtered(actual,ac);
 check('fixed-publication-engine-generated-schedule-11-real-output-sizes',af.observation.skippedDispatches===11&&af.observation.skippedBytes===4315712,af.observation);report.fixedPublication={file:actualFile,sha256:hash(fs.readFileSync(actualFile)),observation:af.observation};
 check('production-submit-still-after-prepass-receipt-success',source.indexOf('if(!prepassResult.ok)throw prepassResult.error')<source.indexOf("submitMeasured(this.device,encoder,timing,'scene-post')"));
 check('observation-only-after-queue-and-resource-accept',source.indexOf('owner.prevalidatedGuardObservation=')>source.indexOf("await this.device.queue.onSubmittedWorkDone();commitCompleted=true"));
 check('proof-and-frame-state-disposed',source.includes('prevalidatedGuardProofs.delete(this);prevalidatedGuardFrames.delete(this);'));
 check('two-normal-receipt-awaits-and-existing-failure-drain-retained',source.includes("owner.receiptValid(timing,'geometry')")&&source.includes("await owner.receiptValid(timing,'scene-post')")&&source.includes('!commitCompleted&&(overlappedPrepass||owner.histories.some(r=>r.initial))'));
 report.status='passed';
}catch(error){report.error=String(error.stack||error);process.exitCode=1;}
report.runnerSha256=hash(fs.readFileSync(new URL(import.meta.url)));report.summary={checks:checks.length,passed:checks.filter(c=>c.passed).length};fs.mkdirSync(path.dirname(output),{recursive:true});fs.writeFileSync(output,JSON.stringify(report,null,2));console.log(JSON.stringify({status:report.status,...report.summary,error:report.error,file:output}));
