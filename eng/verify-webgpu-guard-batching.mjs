// Exercise the actual production methods without a GPU; old checked dispatches
// are the oracle. Real GPU validation/recovery is checked separately.
import assert from 'node:assert/strict';
import {readFileSync,writeFileSync,mkdirSync,existsSync} from 'node:fs';
import {resolve,dirname} from 'node:path';
import {createHash} from 'node:crypto';
import vm from 'node:vm';
const args=process.argv.slice(2);
if(args.length!==2||args[0]!=='--output')throw Error('Use --output <fresh-report.json>');
const output=resolve(args[1]);if(existsSync(output))throw Error('Fresh output required');
const source=readFileSync(new URL('../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs',import.meta.url),'utf8');
const baseline=readFileSync(new URL('../artifacts/OceanLatest/WebGpuDrawWaitOptimization-v1/SdkAssembly-v1/site/webgpu-authoring.mjs',import.meta.url),'utf8');
const method=s=>s.slice(s.indexOf('  encodeGuard('),s.indexOf('\n  async receiptValid()',s.indexOf('  encodeGuard(')));
const load=s=>vm.runInNewContext('({'+method(s)+'})',{fail:code=>Error(code)}).encodeGuard;
const before=load(baseline),after=load(source),checks=[];
const check=(name,condition)=>{assert.ok(condition,name);checks.push({name,passed:true});};
function fixture(implementation,geometry,ids,copy=true,limit=2){
  const events=[],groups=[],host={timestamps(measure,label,category){events.push(['timestamp',!!measure,label,category]);return {};}};
  const owner={host,guard:'pipeline',receipt:'receipt',receiptRead:'read',guardScratch:'scratch',guardInputs:[
    {id:'a',params:'a-params',r:{bytes:1024}},{id:'b',params:'b-params',r:{bytes:256}},
    {id:'shared-transient',params:'alias-params',r:{bytes:512}},
    {id:'a',params:'geometry-a-params',r:{bytes:2048},safe:{back:'safe-a'}},
    {id:'b',params:'geometry-b-params',r:{bytes:512},safe:{back:'safe-b'}}],
    device:{limits:{maxComputeWorkgroupsPerDimension:limit}},
    binding(id){return {buffer:id==='shared-transient'?'b-buffer':id+'-buffer'};},
    framePreparationCache:{layout:()=> 'layout',bindGroup(device,layout,entries){groups.push(entries);return entries;}}};
  const encoder={beginComputePass(d){events.push(['begin',d.label]);return {setPipeline(p){events.push(['pipeline',p]);},setBindGroup(i,g){events.push(['group',i,g]);},dispatchWorkgroups(x,y){events.push(['dispatch',x,y]);},end(){events.push(['end']);}};},copyBufferToBuffer(...a){events.push(['copy',...a]);}};
  let error=null;try{implementation.call(owner,encoder,new Set(ids),geometry,{},copy);}catch(e){error=e.message;}
  return {events,groups,error};
}
const result={schemaVersion:1,status:'failed',scope:'Actual production encodeGuard and paired scope pop CPU contracts. Dispatch/binding/receipt placement oracle is the previously executed final site. No GPU work, numeric guard result or performance certification.',sourceSha256:createHash('sha256').update(source).digest('hex'),checks};
try{
 for(const geometry of [false,true])for(const ids of [[],['a'],['a','b'],['a','b','shared-transient'],['absent']])for(const copy of [false,true]){
  const name=[geometry,ids.join('+')||'none',copy].join('/'),old=fixture(before,geometry,ids,copy),current=fixture(after,geometry,ids,copy);
  const relevant=x=>x.events.filter(e=>['group','dispatch','copy'].includes(e[0]));
  check(name+'/same-dispatch-bindings-and-receipt',JSON.stringify(relevant(old))===JSON.stringify(relevant(current)));
  check(name+'/single-pass-or-none',current.events.filter(e=>e[0]==='begin').length===(current.groups.length?1:0));
  check(name+'/receipt-after-end',!copy||current.events.at(-1)[0]==='copy'&&(!current.groups.length||current.events.at(-2)[0]==='end'));
 }
 const limitOld=fixture(before,false,['a'],true,1),limitNew=fixture(after,false,['a'],true,1);
 check('dispatch-limit-unchanged',limitOld.error==='WEBGPU_AUTHORING_GUARD_DISPATCH_LIMIT'&&limitNew.error===limitOld.error&&limitNew.events.length===0);
 const start=source.indexOf('async function popErrorScopePair('),end=source.indexOf('\nexport async function loadAuthoringManifest',start);
 assert.ok(start>=0&&end>start);const pair=vm.runInNewContext('('+source.slice(start,end).trim()+')');
 let calls=0,first,second,settled=false;
 const waiting=pair({popErrorScope(){calls++;return new Promise(resolve=>{if(calls===1)first=resolve;else second=resolve;});}}).then(v=>{settled=true;return v;});
 check('scope-pair-both-popped-before-wait',calls===2);
 second(null);await Promise.resolve();check('scope-pair-no-early-cleanup',!settled);first(null);
 check('scope-pair-lifo-results',JSON.stringify(await waiting)==='[null,null]');
 for(const bad of [0,1]){
  calls=0;let releaseOther,done=false;
  const promise=pair({popErrorScope(){const n=calls++;return n===bad?Promise.reject(Error('reject-'+n)):new Promise(resolve=>{releaseOther=resolve;});}}).catch(e=>{done=true;return e;});
  await Promise.resolve();await Promise.resolve();check('scope-reject-'+bad+'/both-called-and-other-awaited',calls===2&&!done);
  releaseOther(null);check('scope-reject-'+bad+'/original-error',(await promise).message==='reject-'+bad);
 }
 calls=0;await assert.rejects(pair({popErrorScope(){const n=calls++;if(!n)throw Error('synchronous-pop');return Promise.resolve(null);}}),/synchronous-pop/);
 check('scope-sync-throw-still-pops-other',calls===2);
 calls=0;const both=await pair({popErrorScope(){return Promise.resolve(calls++===0?'oom':'validation');}});
 check('scope-values-preserve-oom-first-priority',JSON.stringify(both)==='["oom","validation"]');
 result.status='passed';
}catch(error){result.error=String(error.stack||error);process.exitCode=1;}
finally{result.checkCount=checks.length;mkdirSync(dirname(output),{recursive:true});writeFileSync(output,JSON.stringify(result,null,2)+'\n',{flag:'wx'});}
console.log(JSON.stringify({status:result.status,checks:checks.length,output,error:result.error}));
