// CPU-only comparison with the frozen literal planner; no Device, Build or GPU.
import assert from 'node:assert/strict';
import {readFileSync,existsSync,mkdirSync,writeFileSync} from 'node:fs';
import {resolve,dirname} from 'node:path';
import {pathToFileURL} from 'node:url';
import {createHash} from 'node:crypto';
const root=resolve(import.meta.dirname,'..'),task=resolve(root,'artifacts/OceanLatest/WebGpuWaitLodOptimization-v1');
const beforePath=resolve(task,'BeforeTopology-v1/webgpu-geometry-topology-lod.mjs'),afterPath=resolve(root,'src/Engine.Rendering.WebGpu/webgpu-geometry-topology-lod.mjs');
const args=process.argv.slice(2);
if(args.length!==2||args[0]!=='--output'||existsSync(args[1]))throw Error('Usage: node eng/verify-webgpu-topology-preparation-reuse.mjs --output <new-report.json>');
const output=resolve(args[1]),sha=value=>createHash('sha256').update(value).digest('hex');
const sources={before:readFileSync(beforePath,'utf8'),after:readFileSync(afterPath,'utf8')},checks=[],cases=[];
const report={schemaVersion:1,status:'failed',scope:'CPU-only literal differential, private workspace ownership, fixed allocation bound and balanced Node timings. Node timings do not certify browser, GPU or whole Draw speed.',
  products:{before:{path:beforePath,sha256:sha(sources.before)},after:{path:afterPath,sha256:sha(sources.after)}},checks,cases};
function check(name,action){action();checks.push({name,passed:true});}
const bytes=a=>Buffer.from(a.buffer,a.byteOffset,a.byteLength),arrayKeys=['activeSourceIds','indices','sourceTriangles','cellOffsets','cellTriangleIds','cellFine','protectedCells'],packetKeys=['selected','lookup','csr','index','params'];
function compare(before,after,name){
  for(const key of arrayKeys)assert.ok(bytes(before[key]).equals(bytes(after[key])),name+'/'+key);
  for(const key of ['width','height','stride','referenceWordSignature','enabled'])assert.equal(after[key],before[key],name+'/'+key);
  assert.deepEqual(after.counts,before.counts,name+'/counts');
}
function comparePackets(before,after,name){for(const key of packetKeys)assert.ok(bytes(before[key]).equals(bytes(after[key])),name+'/'+key);}
function refs(width,height,kind='flat'){
  const a=new Float32Array(width*height*4),axis=(u,a,b,c,d)=>u<=1/6?a+(b-a)*u*6:u<=5/6?b+(c-b)*(u-1/6)*1.5:c+(d-c)*(u-5/6)*6;
  for(let y=0;y<height;y++)for(let x=0;x<width;x++){const k=(y*width+x)*4,u=Math.fround(x/(width-1)),v=Math.fround(y/(height-1));
    a[k]=kind==='nonuniform'?axis(u,-32,-15,9,32):(u-.5)*20;a[k+1]=kind==='curved'?Math.sin(u*7)*Math.sin(v*5):0;
    a[k+2]=kind==='nonuniform'?axis(v,-40,-8,5,16):(v-.5)*20;a[k+3]=1;
  }return a;
}
function instrument(source){
  const allocations=[],names=['Float32Array','Uint32Array','Int32Array','Uint16Array','Uint8Array'];
  const constructors=names.map(name=>new Proxy(globalThis[name],{construct(target,args){const value=Reflect.construct(target,args);allocations.push(value);return value;}}));
  // Test-only lexical inspection; production exports and diagnostics expose no workspace.
  const api=Function(...names,source.replace(/^export /gm,'')+'\nreturn {planGeometryTopology,prepareGeometryTopologyPacket,interpolateTopology,record:(r,w,h,s)=>referenceCache.get(r)?.get(w+"x"+h+"/"+s),owned:p=>owners.get(p)};')(...constructors);
  return {...api,allocations};
}
function allocationRun(api,input){const start=api.allocations.length,plan=api.planGeometryTopology(input);return {plan,allocations:api.allocations.slice(start)};}
const snapshot=value=>Object.fromEntries(arrayKeys.map(key=>[key,Buffer.from(bytes(value[key]))]));
try{
  const before=await import(pathToFileURL(beforePath)),after=await import(pathToFileURL(afterPath));
  const definitions=[{width:2,height:2,stride:2},{width:8,height:10,stride:4},{width:7,height:11,stride:4},{width:8,height:9,stride:2},
    {width:17,height:21,stride:4,kind:'curved'},{width:25,height:17,stride:4},{width:169,height:193,stride:4,kind:'nonuniform'}];
  for(const d of definitions){
    const referencePositions=refs(d.width,d.height,d.kind),base={...d,referencePositions},held=[],payloads=new Set();
    const cameras=[[],[{position:[1000,10,1000],radius:0}],[{position:[0,0,0],radius:1000}],
      ...Array.from({length:12},(_,i)=>[{position:[-8+i*1.37,2,-6+i*.83],radius:2.2+i*.17}]),
      [{position:[7.004,2.001811,7.9967],radius:29.01}],[{position:[7.084,2.001811,7.9967],radius:29.01}]];
    for(let i=0;i<cameras.length;i++){
      const input={...base,cameras:cameras[i],enabled:i!==4},a=before.planGeometryTopology(input),b=after.planGeometryTopology(input),pa=before.prepareGeometryTopologyPacket(a),pb=after.prepareGeometryTopologyPacket(b);
      check(d.width+'x'+d.height+'/'+d.stride+'/frame'+i,()=>{compare(a,b,'plan');comparePackets(pa,pb,'packet');});
      held.push({a,b,pa,pb,snapshot:snapshot(b),packet:Object.fromEntries(packetKeys.map(key=>[key,Buffer.from(bytes(pb[key]))]))});payloads.add(pb.payload);
    }
    check(d.width+'x'+d.height+'/'+d.stride+'/retained-lazy-plans',()=>{for(const h of held){compare(h.a,h.b,'held');assert.deepEqual(h.b.patches,h.a.patches);for(const k of arrayKeys)assert.ok(bytes(h.b[k]).equals(h.snapshot[k]));for(const k of packetKeys)assert.ok(bytes(h.pb[k]).equals(h.packet[k]));}});
    const h=held.at(-1),sameInput={...base,cameras:cameras.at(-1),enabled:true};
    check(d.width+'x'+d.height+'/'+d.stride+'/completed-variant-and-packet-identity',()=>{assert.equal(after.planGeometryTopology(sameInput),h.b);assert.equal(after.prepareGeometryTopologyPacket(h.b),h.pb);});
    cases.push({...d,frames:cameras.length,distinctPayloads:payloads.size});
  }
  const measuredBefore=instrument(sources.before),measuredAfter=instrument(sources.after),width=33,height=25,stride=4,referencePositions=refs(width,height),base={width,height,stride,referencePositions};
  for(const api of [measuredBefore,measuredAfter])api.planGeometryTopology({...base,cameras:[{position:[1000,0,1000],radius:0}]});
  const input={...base,cameras:[{position:[0,0,0],radius:100}]},oldRun=allocationRun(measuredBefore,input),newRun=allocationRun(measuredAfter,input),record=measuredAfter.record(referencePositions,width,height,stride),workspace=record.constructionScratch;
  check('warm-rebuild-removes-fourteen-temporary-array-constructions',()=>{compare(oldRun.plan,newRun.plan,'allocation-plan');assert.equal(oldRun.allocations.length-newRun.allocations.length,14);});
  const scratchArrays=Object.values(workspace),scratchBytes=scratchArrays.reduce((sum,a)=>sum+a.byteLength,0),cells=(width-1)*(height-1);
  check('private-fixed-workspace-byte-bound',()=>{assert.equal(scratchArrays.length,14);assert.equal(scratchBytes,98*cells+5*width*height+12);assert.equal(98*32768+5*65536+12,3538956);});
  check('no-workspace-buffer-aliases-public-private-or-packet-data',()=>{
    const buffers=new Set(scratchArrays.map(a=>a.buffer)),packet=measuredAfter.prepareGeometryTopologyPacket(newRun.plan),owned=measuredAfter.owned(newRun.plan);
    for(const object of [newRun.plan,packet,owned])for(const value of Object.values(object))if(ArrayBuffer.isView(value))assert.ok(!buffers.has(value.buffer));
    const beforePayload=packet.csr.slice();newRun.plan.sourceTriangles.fill(0);newRun.plan.indices.fill(0);assert.deepEqual(packet.csr,beforePayload);assert.notEqual(packet.index.buffer,newRun.plan.indices.buffer);
  });
  check('workspace-reused-across-leaf-changes-and-new-stride-is-independent',()=>{
    for(let i=0;i<12;i++)measuredAfter.planGeometryTopology({...base,cameras:[{position:[-9+i*1.6,0,0],radius:2}]});
    assert.equal(measuredAfter.record(referencePositions,width,height,stride).constructionScratch,workspace);
    measuredAfter.planGeometryTopology({...base,stride:2,cameras:[]});assert.notEqual(measuredAfter.record(referencePositions,width,height,2).constructionScratch,workspace);
    for(const k of Object.keys(workspace))assert.equal(workspace[k],scratchArrays[Object.keys(workspace).indexOf(k)]);
  });
  check('invalid-input-rejects-identically-and-next-valid-plan-recovers',()=>{
    for(const bad of [{width:1},{stride:3},{cameras:[{position:[NaN,0,0],radius:1}]},{referencePositions:new Float32Array(4)}]){
      let a,b;try{before.planGeometryTopology({...base,cameras:[],...bad});}catch(e){a=e.message;}try{after.planGeometryTopology({...base,cameras:[],...bad});}catch(e){b=e.message;}assert.equal(b,a);assert.ok(a);
    }compare(before.planGeometryTopology({...base,cameras:[]}),after.planGeometryTopology({...base,cameras:[]}),'recovered');
  });
  const timings=[];
  function run(api,name,round){
    const referencePositions=refs(169,193,'nonuniform'),input={width:169,height:193,stride:4,referencePositions},rows=[];let previous=null,leafChanges=0;
    for(let frame=0;frame<48;frame++){
      const cameras=[{position:[7.004+frame*.08,2.001811,7.9967],radius:29.01}],start=performance.now(),plan=api.planGeometryTopology({...input,cameras}),packet=api.prepareGeometryTopologyPacket(plan),milliseconds=performance.now()-start;
      if(frame>=16){if(previous!==packet.payload)leafChanges++;rows.push({frame,milliseconds,vertices:packet.counts.vertexCount,triangles:packet.counts.triangleCount});}previous=packet.payload;
    }const sorted=rows.map(row=>row.milliseconds).sort((a,b)=>a-b);return {round,name,warmFrames:16,measuredFrames:32,leafChanges,medianMs:(sorted[15]+sorted[16])/2,maxMs:sorted.at(-1),rows};
  }
  for(const [round,order]of [[1,[[before,'before'],[after,'after']]],[2,[[after,'after'],[before,'before']]]])for(const [api,name]of order)timings.push(run(api,name,round));
  check('moving-timing-tape-has-leaf-changes-and-identical-selection',()=>{
    for(const round of [1,2]){const a=timings.find(v=>v.round===round&&v.name==='before'),b=timings.find(v=>v.round===round&&v.name==='after');assert.ok(a.leafChanges>4);assert.equal(b.leafChanges,a.leafChanges);assert.deepEqual(a.rows.map(({vertices,triangles})=>[vertices,triangles]),b.rows.map(({vertices,triangles})=>[vertices,triangles]));}
  });
  report.allocation={oldWarmRebuildConstructors:oldRun.allocations.length,newWarmRebuildConstructors:newRun.allocations.length,removed:14,retainedWorkspaceBytes:scratchBytes,retainedFormula:'98*cells + 5*vertices + 12',maximumPerReferenceGridStrideBytes:3538956,
    lifetime:'Private lazy workspace retained by the immutable-reference WeakMap record. Runtime.dispose clears entries holding references; release to GC requires no remaining caller/reference/plan retention. No actual heap reclamation assertion.'};
  report.timings=timings;report.status='passed';report.passedCount=checks.length;
}catch(error){report.error={message:error.message,stack:error.stack};throw error;}
finally{mkdirSync(dirname(output),{recursive:true});writeFileSync(output,JSON.stringify(report,null,2)+'\n');console.log(JSON.stringify({status:report.status,passedCount:report.passedCount,error:report.error?.message,output}));}
