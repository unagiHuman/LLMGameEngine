// Diagnostic-only query/readback helpers. Normal Draw supplies no measurement object.
const fail=code=>new Error('WEBGPU_AUTHORING_'+code);
export const measurementQueryCount=4096;
const clock=()=>performance.now();
/** Only the diagnostic path records CPU intervals; normal submit is unchanged. */
export function submitMeasured(device,encoder,t,label,now=clock){
  if(!t){device.queue.submit([encoder.finish()]);return;}
  const firstPass=t.submissions?.at(-1)?.lastPass??0,finishStarted=now(),commands=encoder.finish(),submitStarted=now();
  const record={label,firstPass,lastPass:t.passes.length,finishMilliseconds:submitStarted-finishStarted,submitStartedAt:submitStarted,submitReturnedAt:null,submitMilliseconds:null};
  (t.submissions??=[]).push(record);
  try{device.queue.submit([commands]);}finally{record.submitReturnedAt=now();record.submitMilliseconds=record.submitReturnedAt-submitStarted;}
}
export class ReceiptTiming{
  constructor(t,label,now=clock){this.now=now;this.row={label,mapStartedAt:now(),mapCallReturnedAt:null,mapSettledAt:null,readCompletedAt:null,status:'pending'};(t.receipts??=[]).push(this.row);}
  called(){this.row.mapCallReturnedAt=this.now();}
  settled(){this.row.mapSettledAt=this.now();}
  finish(status){const r=this.row;r.readCompletedAt=this.now();r.status=status;r.mapCallMilliseconds=r.mapCallReturnedAt===null?null:r.mapCallReturnedAt-r.mapStartedAt;r.mapAwaitMilliseconds=r.mapSettledAt===null||r.mapCallReturnedAt===null?null:r.mapSettledAt-r.mapCallReturnedAt;r.readParseUnmapMilliseconds=r.mapSettledAt===null?null:r.readCompletedAt-r.mapSettledAt;r.totalMilliseconds=r.readCompletedAt-r.mapStartedAt;}
}
// Call/return/settlement are CPU notification observations, not GPU clock calibration.
export class CompletionTiming{
  constructor(t,kind,label,order=null,now=clock){this.now=now;this.row={kind,label,order,callStartedAt:now(),callReturnedAt:null,settledAt:null,status:'pending',returnedError:null};(t.completions??=[]).push(this.row);}
  called(){this.row.callReturnedAt=this.now();}
  settled(status,value){const r=this.row;r.settledAt=this.now();r.status=status;r.returnedError=value==null?null:String(value.message??value);r.callMilliseconds=r.callReturnedAt===null?null:r.callReturnedAt-r.callStartedAt;r.awaitMilliseconds=r.callReturnedAt===null?null:r.settledAt-r.callReturnedAt;r.totalMilliseconds=r.settledAt-r.callStartedAt;}
}
export function queueDoneMeasured(device,t,label,now=clock){
  if(t?.completionDetails!==true)return device.queue.onSubmittedWorkDone();
  const measurement=new CompletionTiming(t,'queue-done',label,null,now);let pending;
  try{pending=device.queue.onSubmittedWorkDone();measurement.called();}
  catch(error){measurement.settled('rejected',error);throw error;}
  return Promise.resolve(pending).then(value=>{measurement.settled('fulfilled',value);return value;},error=>{measurement.settled('rejected',error);throw error;});
}
export function readSubmissionTimings(t,values){
  return (t.submissions??[]).map(s=>{
    const passes=t.passes.slice(s.firstPass,s.lastPass),first=passes[0],last=passes.at(-1),start=first?values[first.index]:null,end=last?values[last.index+1]:null;
    let sum=0;for(const p of passes){if(values.length<=p.index+1||values[p.index+1]<values[p.index])throw fail('TIMESTAMP_READ');sum+=Number(values[p.index+1]-values[p.index])/1e6;}
    const span=start===null?null:Number(end-start)/1e6,receipt=(t.receipts??[]).find(r=>r.label===s.label);
    return {...s,passCount:passes.length,gpuFirstTimestamp:start?.toString()??null,gpuLastTimestamp:end?.toString()??null,gpuPassSpanMilliseconds:span,gpuPassSumMilliseconds:sum,gpuInterPassGapMilliseconds:span===null?null:span-sum,receipt:receipt?{...receipt}:null,
      receiptWallMinusGpuPassSpanMilliseconds:receipt?.totalMilliseconds!==undefined&&span!==null?receipt.totalMilliseconds-span:null};
  });
}
export function timingStats(values){
  if(!values.length)return {median:null,p95:null};
  const sorted=values.toSorted((a,b)=>a-b);return {median:sorted[Math.floor(sorted.length/2)],p95:sorted[Math.ceil(sorted.length*.95)-1]};
}
export function passTimestamps(t,label='unlabeled',category='unclassified',legacy=true){
  if(!t||t.timestamps===false)return {};
  const index=t.index;if(!Number.isInteger(index)||index<0||index%2||!Number.isInteger(t.count)||t.count>measurementQueryCount||index+2>t.count)throw fail('TIMESTAMP_CAPACITY');
  if(typeof label!=='string'||!label||typeof category!=='string'||!category)throw fail('TIMESTAMP_LABEL');
  const passes=t.passes??=[],occurrence=passes.filter(p=>p.label===label&&p.category===category).length;
  passes.push({key:category+'/'+label+'#'+occurrence,label,category,occurrence,index,legacy});t.index=index+2;
  return {timestampWrites:{querySet:t.query,beginningOfPassWriteIndex:index,endOfPassWriteIndex:index+1}};
}
export class CpuFrameTiming{
  constructor(now=()=>performance.now(),completionDetails=false){this.now=now;this.start=this.previous=now();this.label='prepare-frame';this.segments=[];this.details=[];if(completionDetails)this.milestones=[{kind:'start',label:this.label,atMilliseconds:this.start}];this.detailLabel=null;this.detailPrevious=this.start;this.finished=false;}
  closeDetail(now){if(this.detailLabel!==null)this.details.push({label:this.detailLabel,parent:this.label,milliseconds:Math.max(0,now-this.detailPrevious)});this.detailLabel=null;}
  detail(label){if(this.finished)return;const now=this.now();this.milestones?.push({kind:'detail',label,parent:this.label,atMilliseconds:now});this.closeDetail(now);this.detailLabel=label;this.detailPrevious=now;}
  phase(label){if(this.finished)return;const now=this.now();this.milestones?.push({kind:'phase',label,atMilliseconds:now});this.closeDetail(now);this.segments.push({label:this.label,milliseconds:Math.max(0,now-this.previous)});this.previous=now;this.label=label;}
  finish(){if(this.finished)return;this.phase('finished');this.finished=true;this.wallMilliseconds=Math.max(0,this.previous-this.start);}
}
export function readPassTimings(t,values){
  if(values.length<t.index||t.passes.length*2!==t.index)throw fail('TIMESTAMP_READ');
  t.submissionTimings=readSubmissionTimings(t,values);
  return t.passes.map(p=>{const begin=values[p.index],end=values[p.index+1];if(end<begin)throw fail('TIMESTAMP_ORDER');return {...p,milliseconds:Number(end-begin)/1e6};});
}
export function aggregateMeasurements(frames){
  const keys=new Map(),categories=new Map(),cpu=new Map(),details=new Map();
  frames.forEach((frame,index)=>{
    for(const p of frame.passes){
      if(!keys.has(p.key))keys.set(p.key,{key:p.key,label:p.label,category:p.category,occurrence:p.occurrence,legacyStage:p.legacy,samples:Array(frames.length).fill(null)});
      keys.get(p.key).samples[index]=p.milliseconds;
      if(!categories.has(p.category))categories.set(p.category,Array(frames.length).fill(0));categories.get(p.category)[index]+=p.milliseconds;
    }
    for(const s of frame.cpu.segments){if(!cpu.has(s.label))cpu.set(s.label,Array(frames.length).fill(0));cpu.get(s.label)[index]+=s.milliseconds;}
    for(const s of frame.cpu.details??[]){const key=s.parent+'/'+s.label;if(!details.has(key))details.set(key,{label:s.label,parent:s.parent,samples:Array(frames.length).fill(0)});details.get(key).samples[index]+=s.milliseconds;}
  });
  const samples=frames.map(f=>f.passes.reduce((sum,p)=>sum+p.milliseconds,0)),legacySamples=frames.map(f=>f.passes.filter(p=>p.legacy).reduce((sum,p)=>sum+p.milliseconds,0));
  const wallFor=labels=>frames.map(f=>f.cpu.segments.reduce((sum,s)=>sum+(labels.includes(s.label)?s.milliseconds:0),0));
  const receiptMapWall=wallFor(['guard-prepass-receipt-map','guard-final-receipt-map']),
    commitQueueWall=wallFor(['commit-queue-completion']),
    errorScopeWall=wallFor(['validation-scopes','commit-validation-scopes']);
  const wallStats=samples=>({...timingStats(samples),samples});
  const synchronizationWall={unit:'ms',receiptMapWall:wallStats(receiptMapWall),commitQueueWall:wallStats(commitQueueWall),
    errorScopeWall:wallStats(errorScopeWall),total:wallStats(frames.map((_,i)=>receiptMapWall[i]+commitQueueWall[i]+errorScopeWall[i])),
    scope:'Exclusive wall intervals from drawOwned segments. Receipt intervals include mapAsync and receipt read/parse/unmap; scope intervals await both error scopes popped in LIFO order before waiting. These intervals include actual GPU queue/execution and browser scheduling, not pure synchronization overhead, and overlap GPU timestamps. They are already included in cpuWall/drawWall; do not add them again or treat all waiting wall time as removable.'};
  return {
    stageSum:timingStats(samples),samples,legacyStageSum:{...timingStats(legacySamples),samples:legacySamples,scope:'Geometry/author compute/guard/raster/shadow/layer/depth/guides/post; excludes commit Resolve and Present, matching the previous stageSum scope'},
    commitPresentSum:{...timingStats(samples.map((v,i)=>v-legacySamples[i])),samples:samples.map((v,i)=>v-legacySamples[i]),
      scope:'Compatibility key for all legacy=false commit GPU spans: measured History copies, Resolve and Present. This is included in stageSum and is not presentation time alone.'},
    passes:[...keys.values()].map(p=>({...p,...timingStats(p.samples.filter(v=>v!==null)),executedFrames:p.samples.filter(v=>v!==null).length})),
    categories:[...categories].map(([category,samples])=>({category,...timingStats(samples),samples})),
    cpuWall:{unit:'ms',segments:[...cpu].map(([label,samples])=>({label,...timingStats(samples),samples})),details:[...details.values()].map(d=>({...d,...timingStats(d.samples)})),samples:frames.map(f=>{const sample={wallMilliseconds:f.cpu.wallMilliseconds,segments:f.cpu.segments,details:f.cpu.details??[]};if(f.cpu.milestones){sample.startedAt=f.cpu.start;sample.milestones=f.cpu.milestones;sample.completions=f.cpu.completions??[];}return sample;}),scope:'Exclusive sequential coarse wall intervals inside drawOwned, including encode/driver work and awaited GPU completion/maps/scopes; intervals overlap GPU execution. Detailed intervals partition parts of their named parent and are already included in it; do not add detail to parent. Encode is not isolated CPU utilization. GPU and CPU-wall numbers must not be added.'},
    synchronizationWall,
    submissions:{samples:frames.map(f=>f.submissions??[]),scope:'Diagnostic CPU submit/receipt and GPU first-to-last timestamped pass per submission. GPU span includes unclassified inter-pass gaps/copies but excludes unmarked leading/trailing work. CPU/GPU clocks are not calibrated. Map lifetime may overlap CPU encoding; residual awaited wall is in cpuWall. The difference between CPU receipt lifetime and GPU pass span is unclassified, not pure transfer/scheduling or removable overhead.'},
    drawWall:timingStats(frames.map(f=>f.drawWallMilliseconds)),drawWallSamples:frames.map(f=>f.drawWallMilliseconds),
    queryReadback:{...timingStats(frames.map(f=>f.queryReadbackMilliseconds)),samples:frames.map(f=>f.queryReadbackMilliseconds),scope:'Diagnostic query map/copy-to-JS/unmap wall time after draw completes; excluded from drawWall and CPU draw segments'},
    frameSamples:frames.map(f=>({passCount:f.passes.length,queryCount:f.passes.length*2,passes:f.passes,drawWallMilliseconds:f.drawWallMilliseconds,queryReadbackMilliseconds:f.queryReadbackMilliseconds}))
  };
}
export async function createMeasurement(host,{timestamps=true,completionDetails=false}={}){
  if(typeof timestamps!=='boolean')throw fail('TIMESTAMP_MODE');
  if(typeof completionDetails!=='boolean')throw fail('COMPLETION_MODE');
  const t={timestamps,completionDetails,count:timestamps?measurementQueryCount:0,index:0,passes:[],submissions:[],receipts:[],cpu:null,query:null,resolve:null,read:null,creationValidated:false};
  // CPU-only diagnostics retain transaction clocks without GPU queries, marker
  // passes, query buffers, creation scopes or a diagnostic retirement fence.
  if(!timestamps)return t;
  let scopes=2;
  host.device.pushErrorScope('validation');host.device.pushErrorScope('out-of-memory');
  const pop=()=>{scopes--;return host.device.popErrorScope();};
  try{
    t.query=host.device.createQuerySet({label:'diagnostic-pass-timestamps',type:'timestamp',count:t.count});
    t.resolve=host.own(host.device.createBuffer({label:'diagnostic-timestamp-resolve',size:t.count*8,usage:GPUBufferUsage.QUERY_RESOLVE|GPUBufferUsage.COPY_SRC}),false,t.count*8);
    t.read=host.own(host.device.createBuffer({label:'diagnostic-timestamp-read',size:t.count*8,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,t.count*8);
    const oom=await pop(),validation=await pop();if(oom||validation)throw oom||validation;
    t.creationValidated=true;return t;
  }catch(error){try{await releaseMeasurement(host,t);}catch(cleanup){host.report.gpuTiming.cleanupError=String(cleanup.message||cleanup);}throw error;}
  finally{while(scopes>0)try{await pop();}catch(cleanup){host.report.gpuTiming.cleanupScopeError=String(cleanup.message||cleanup);}}
}
export async function releaseMeasurement(host,t){
  if(t.timestamps===false){host.memory();return;}
  // A failed draw/resolve may already have submitted commands. Retire query resources only
  // after their queue use ends. Diagnostic cleanup is outside normal Draw and measured time.
  try{await host.device.queue.onSubmittedWorkDone();}
  finally{try{t.query?.destroy();}finally{for(const r of [t.resolve,t.read])if(r){try{r.unmap?.();}finally{r.destroy();host.owned.delete(r);host.resourceBytes.delete(r);host.sizeOwned.delete(r);}}host.memory();}}
}
