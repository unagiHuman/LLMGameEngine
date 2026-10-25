// Independent integer-UV triangulation/coverage and CPU lookup oracle. No GPU or Build.
import assert from 'node:assert/strict';
import {existsSync,mkdirSync,writeFileSync,readFileSync} from 'node:fs';
import {dirname} from 'node:path';
import {createHash} from 'node:crypto';
import {planGeometryTopology,interpolateTopology} from '../src/Engine.Rendering.WebGpu/webgpu-geometry-topology-lod.mjs';
const args=new Map();for(let i=2;i<process.argv.length;i+=2)args.set(process.argv[i],process.argv[i+1]);
const output=args.get('--output');if(!output||existsSync(output))throw Error('Use --output <new-report.json>');
const checks=[],cases=[],check=(name,value)=>{assert.ok(value,name);checks.push({name,passed:true});},f=Math.fround;
const report={schemaVersion:1,status:'failed',scope:'CPU-only target topology planner and independent signed-area/clipping/manifold/lookup oracle. No Build, GPU, actual ocean quality or performance claim.',checks,cases};
const cross=(a,b,c)=>(b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0]),point=(id,w)=>[id%w,Math.floor(id/w)];
const signedArea=p=>p.reduce((s,a,i)=>{const b=p[(i+1)%p.length];return s+a[0]*b[1]-b[0]*a[1];},0)/2;
function clippedArea(points,x,y){
  let polygon=points;
  for(const [axis,bound,greater]of[[0,x,true],[0,x+1,false],[1,y,true],[1,y+1,false]]){
    const result=[];for(let i=0;i<polygon.length;i++){
      const a=polygon[i],b=polygon[(i+1)%polygon.length],inside=v=>greater?v[axis]>=bound:v[axis]<=bound,ia=inside(a),ib=inside(b);
      if(ia)result.push(a);if(ia!==ib){const t=(bound-a[axis])/(b[axis]-a[axis]);result.push([a[0]+(b[0]-a[0])*t,a[1]+(b[1]-a[1])*t]);}
    }polygon=result;if(!polygon.length)return 0;
  }return Math.abs(signedArea(polygon));
}
function reference(w,h,kind='flat'){
  const positions=new Float32Array(w*h*4),axis=(u,a,b,c,d)=>u<=1/6?a+(b-a)*u*6:u<=5/6?b+(c-b)*(u-1/6)*1.5:c+(d-c)*(u-5/6)*6;
  for(let y=0;y<h;y++)for(let x=0;x<w;x++){
    const k=(y*w+x)*4,u=f(x/(w-1)),v=f(y/(h-1));
    if(kind==='nonuniform'){positions[k]=axis(u,-32,-15,9,32);positions[k+2]=axis(v,-40,-8,5,16);}
    else if(kind==='nonlinear'){positions[k]=f(Math.sin(u*Math.PI*2)*10);positions[k+1]=f(Math.sin(v*Math.PI)*3);positions[k+2]=f((v-.5)*20);}
    else{positions[k]=f((u-.5)*20);positions[k+2]=f((v-.5)*20);}
  }return positions;
}
function originalIndices(w,h){
  const values=[];for(let y=0;y<h-1;y++)for(let x=0;x<w-1;x++){const a=y*w+x,b=a+w;values.push(a,b,a+1,a+1,b,b+1);}return Uint32Array.from(values);
}
function packed(refs,w,h){
  const data=new Float32Array(w*h*8);for(let i=0;i<w*h;i++){
    data[i*8]=f(refs[i*4]+Math.sin(i*.37)*.1);data[i*8+1]=f(refs[i*4+1]+Math.cos(i*.13)*.2);data[i*8+2]=refs[i*4+2];
    data.set([.125,1,-.25,f((i%w)/(w-1)),f(Math.floor(i/w)/(h-1))],i*8+3);
  }return data;
}
function oracle(plan,data,uv){
  const p=[uv[0]*(plan.width-1),uv[1]*(plan.height-1)];
  for(let t=0;t<plan.counts.triangleCount;t++){
    const ids=Array.from(plan.sourceTriangles.subarray(t*3,t*3+3)),q=ids.map(id=>point(id,plan.width)),area=cross(...q),weights=[cross(p,q[1],q[2])/area,cross(q[0],p,q[2])/area,cross(q[0],q[1],p)/area];
    if(weights.every(x=>x>=-1e-10&&x<=1+1e-10))return {triangleId:t,ids,weights,position:[0,1,2].map(c=>ids.reduce((s,id,i)=>s+data[id*8+c]*weights[i],0))};
  }throw Error('independent oracle coverage');
}
function validate(plan,name){
  const w=plan.width,h=plan.height,cw=w-1,ch=h-1,n=cw*ch,source=plan.sourceTriangles,active=plan.activeSourceIds,edges=new Map(),keys=new Set(),cellAreas=new Float64Array(n),intersections=Array.from({length:n},()=>[]);
  let area=0,winding=true,allInBounds=true,unique=true,noTJunction=true;
  const activeMask=new Uint8Array(w*h);for(const id of active)activeMask[id]=1;
  for(let t=0;t<source.length/3;t++){
    const ids=Array.from(source.subarray(t*3,t*3+3)),points=ids.map(id=>point(id,w)),a=cross(...points);area+=-a/2;winding&&=a<0;
    allInBounds&&=ids.every(id=>id<w*h&&activeMask[id]);const key=ids.join(',');unique&&=!keys.has(key);keys.add(key);
    for(let i=0;i<3;i++){
      const from=ids[i],to=ids[(i+1)%3],edge=[Math.min(from,to),Math.max(from,to)].join(',');if(!edges.has(edge))edges.set(edge,[]);edges.get(edge).push([from,to]);
      const p=point(from,w),q=point(to,w);for(let y=Math.min(p[1],q[1]);y<=Math.max(p[1],q[1]);y++)for(let x=Math.min(p[0],q[0]);x<=Math.max(p[0],q[0]);x++){
        const id=y*w+x;if(activeMask[id]&&id!==from&&id!==to&&cross(p,q,[x,y])===0)noTJunction=false;
      }
    }
    const xs=points.map(p=>p[0]),ys=points.map(p=>p[1]);for(let y=Math.min(...ys);y<Math.max(...ys);y++)for(let x=Math.min(...xs);x<Math.max(...xs);x++){
      const a=clippedArea(points,x,y);cellAreas[y*cw+x]+=a;if(a>1e-9)intersections[y*cw+x].push(t);
    }
  }
  let manifold=true;for(const uses of edges.values()){
    if(uses.length===2){manifold&&=uses[0][0]===uses[1][1]&&uses[0][1]===uses[1][0];continue;}
    const [a,b]=uses[0].map(id=>point(id,w));manifold&&=uses.length===1&&((a[0]===b[0]&&(a[0]===0||a[0]===cw))||(a[1]===b[1]&&(a[1]===0||a[1]===ch)));
  }
  check(name+'/negative-original-winding-positive-area-no-duplicates',winding&&unique&&Math.abs(area-n)<1e-8);
  check(name+'/oriented-manifold-no-T-junctions',manifold&&noTJunction);
  check(name+'/independent-every-cell-clipped-area-complete',cellAreas.every(a=>Math.abs(a-1)<1e-8));
  check(name+'/source-dense-remap-exact-sorted-without-unused-vertices',allInBounds&&active.every((v,i)=>i===0||active[i-1]<v)&&plan.indices.length===source.length&&plan.indices.every((v,i)=>active[v]===source[i])&&new Set(source).size===active.length);
  let masks=true,csr=true;for(let y=0;y<ch;y++)for(let x=0;x<cw;x++){
    const cell=y*cw+x,a=y*w+x,b=a+w,expected=[a+','+b+','+(a+1),(a+1)+','+b+','+(b+1)],actual=intersections[cell].map(t=>Array.from(source.subarray(t*3,t*3+3)).join(','));
    const fine=actual.length===2&&expected.every(k=>actual.includes(k));masks&&=plan.cellFine[cell]===Number(fine)&&(!plan.protectedCells[cell]||fine);
    const candidates=Array.from(plan.cellTriangleIds.subarray(plan.cellOffsets[cell],plan.cellOffsets[cell+1]));csr&&=candidates.length>0&&candidates.length<=16&&new Set(candidates).size===candidates.length&&intersections[cell].every(t=>candidates.includes(t));
  }
  check(name+'/actual-fine-mask-and-protected-triangle-set-exact',masks);
  check(name+'/CSR-contains-all-intersections-and-capacity16',csr&&plan.cellOffsets[0]===0&&plan.cellOffsets[n]===plan.cellTriangleIds.length&&plan.counts.candidatePeak<=16);
  check(name+'/counts-compact-never-exceed-original',plan.counts.vertexCount<=w*h&&plan.counts.triangleCount<=2*n&&plan.counts.indexCount===plan.counts.triangleCount*3&&plan.counts.vertexCount===active.length);
}
try{
  const definitions=[
    ['minimum',2,2,4,'flat',[{position:[0,0,0],radius:0}],true],
    ['even-partial-strip',8,10,4,'flat',[{position:[-8,0,-8],radius:1}],true],
    ['odd-partial-rectangle',7,11,4,'flat',[{position:[-8,0,-8],radius:2}],true],
    ['stride2-edges',8,9,2,'flat',[{position:[-7,0,0],radius:2}],true],
    ['mixed-near-far',17,17,4,'flat',[{position:[0,0,0],radius:3}],true],
    ['multiple-cameras',25,17,4,'flat',[{position:[-8,0,-8],radius:2},{position:[8,0,8],radius:2}],true],
    ['nonlinear-reference',17,21,4,'nonlinear',[{position:[0,0,0],radius:3}],true],
    ['nonuniform-world-grid',33,25,4,'nonuniform',[{position:[7,2,8],radius:10}],true],
    ['actual-grid-shape-nonuniform',169,193,4,'nonuniform',[{position:[7.004,2.001811,7.9967],radius:29.01}],true],
    ['all-fine-protected',9,13,4,'flat',[{position:[0,0,0],radius:1000}],true],
    ['disabled',9,13,4,'flat',[{position:[1000,0,0],radius:1}],false],
    ['no-consumer-conservative',9,13,4,'flat',[],true],
  ];
  for(const [name,w,h,stride,kind,cameras,enabled]of definitions){
    const refs=reference(w,h,kind),start=performance.now(),p=planGeometryTopology({width:w,height:h,stride,referencePositions:refs,cameras,enabled}),elapsed=performance.now()-start;
    cases.push({name,width:w,height:h,stride,kind,counts:p.counts,plannerWallMilliseconds:elapsed});validate(p,name);
    const data=packed(refs,w,h),samples=[[0,0],[1,1],[0,1],[1,0],[.5,.5],[1/3,2/3]],seeded=[];
    for(let i=0;i<24;i++)seeded.push([((i*7919+17)%100003)/100003,((i*3571+43)%100019)/100019]);
    for(let x=0;x<w;x+=Math.max(1,Math.floor(w/7)))samples.push([x/(w-1),.5]);for(let y=0;y<h;y+=Math.max(1,Math.floor(h/7)))samples.push([.5,y/(h-1)]);
    let lookup=true,fineMode=true;for(const uv of [...samples,...seeded]){
      const actual=interpolateTopology(p,data,uv),expected=oracle(p,data,uv);lookup&&=actual.triangleId===expected.triangleId&&actual.position.every((v,i)=>Math.abs(v-expected.position[i])<1e-7);
      const old=interpolateTopology(p,data,uv,{originalFineModeExact:true});if(old.fine){const x=uv[0]*(w-1),y=uv[1]*(h-1),cx=Math.min(Math.floor(x),w-2),cy=Math.min(Math.floor(y),h-2),fx=x-cx,fy=y-cy,a=cy*w+cx,b=a+w;
        const ids=fx+fy<=1?[a,b,a+1]:[a+1,b,b+1],weights=fx+fy<=1?[1-fx-fy,fy,fx]:[1-fy,1-fx,fx+fy-1];fineMode&&=JSON.stringify(old.sourceIds)===JSON.stringify(ids)&&JSON.stringify(old.weights)===JSON.stringify(weights);}
    }
    check(name+'/lookup-all-boundaries-and-independent-triangle-oracle',lookup);check(name+'/original-fine-fraction-diagonal-exact',fineMode);
    const again=planGeometryTopology({width:w,height:h,stride,referencePositions:refs,cameras,enabled});check(name+'/deterministic-output',p.sourceTriangles.every((v,i)=>again.sourceTriangles[i]===v)&&p.activeSourceIds.every((v,i)=>again.activeSourceIds[i]===v)&&p.cellFine.every((v,i)=>again.cellFine[i]===v));
    if(name==='all-fine-protected'||name==='disabled'||name==='no-consumer-conservative')check(name+'/full-topology-preserved',p.counts.vertexCount===w*h&&p.counts.triangleCount===2*(w-1)*(h-1)&&p.cellFine.every(v=>v===1));
    if(p.cellFine.every(v=>v===1)){
      const old=originalIndices(w,h);check(name+'/all-fine-original-row-major-index-bits',p.indices.length===old.length&&p.indices.every((value,i)=>value===old[i])&&p.sourceTriangles.every((value,i)=>value===old[i]));
    }
    // Independent clipping finds a face's first covered cell. Verify global order,
    // fine diagonal priority and a stable canonical-ID tie; no planner helper is used.
    const faceKeys=[];let fineRelativeOrder=true,lastFine=-1;
    for(let t=0;t<p.counts.triangleCount;t++){
      const ids=Array.from(p.sourceTriangles.slice(t*3,t*3+3)),points=ids.map(id=>point(id,w)),a=ids[0],ax=a%w,ay=Math.floor(a/w);
      let fineId=-1;if(ids[1]===a+w&&ids[2]===a+1)fineId=(ay*(w-1)+ax)*2;
      else if(ax>0&&ids[1]===a+w-1&&ids[2]===ids[1]+1)fineId=(ay*(w-1)+ax-1)*2+1;
      let cell=fineId>=0?Math.floor(fineId/2):-1;
      if(cell<0){const x0=Math.min(...points.map(p=>p[0])),x1=Math.max(...points.map(p=>p[0])),y0=Math.min(...points.map(p=>p[1])),y1=Math.max(...points.map(p=>p[1]));
        search:for(let y=y0;y<y1;y++)for(let x=x0;x<x1;x++)if(clippedArea(points,x,y)>1e-9){cell=y*(w-1)+x;break search;}}
      faceKeys.push([cell,fineId>=0?fineId%2:2,...ids]);if(fineId>=0){fineRelativeOrder&&=fineId>lastFine;lastFine=fineId;}
    }
    const compareKeys=(a,b)=>{for(let i=0;i<a.length;i++)if(a[i]!==b[i])return a[i]-b[i];return 0;};
    check(name+'/primitive-order-first-positive-cell-and-stable-tie',faceKeys.every((key,i)=>key[0]>=0&&(!i||compareKeys(faceKeys[i-1],key)<=0)));
    check(name+'/all-retained-fine-primitives-preserve-relative-order',fineRelativeOrder);
    check(name+'/patch-triangle-ID-metadata-remapped-to-global-order',p.patches.every(patch=>patch.triangleIds.length===patch.triangleCount&&patch.firstTriangle===patch.triangleIds[0]
      &&patch.triangleIds.every(id=>id<p.counts.triangleCount)&&patch.contiguousTriangles===patch.triangleIds.every((id,i)=>id===patch.firstTriangle+i))
      &&new Set(p.patches.flatMap(patch=>patch.triangleIds)).size===p.counts.triangleCount);
    if(name==='mixed-near-far'||name==='actual-grid-shape-nonuniform')check(name+'/vertices-and-triangles-really-reduced',p.counts.vertexCount<w*h&&p.counts.triangleCount<2*(w-1)*(h-1));
  }
  const refs=reference(9,9);for(let i=0;i<81;i++){refs[i*4]=100;refs[i*4+2]=100;}refs.set([0,0,0,0],(4*9+4)*4);
  const nonlinear=planGeometryTopology({width:9,height:9,stride:4,referencePositions:refs,cameras:[{position:[0,0,0],radius:.1}]});validate(nonlinear,'interior-reference-corners-far');
  check('interior-reference-not-four-corner-only-protection',nonlinear.protectedCells.reduce((a,b)=>a+b,0)>0&&nonlinear.cellFine[3*8+3]===1&&nonlinear.cellFine[4*8+4]===1);
  const base={width:9,height:9,stride:4,referencePositions:reference(9,9),cameras:[{position:[0,0,0],radius:2}]};
  for(const [name,patch]of [['width-zero',{width:0}],['width-noninteger',{width:2.5}],['grid-over-capacity',{width:256,height:512}],['stride-string',{stride:'4'}],['stride-invalid',{stride:3}],['enabled-null',{enabled:null}],['reference-f64',{referencePositions:new Float64Array(81*4)}],['reference-length',{referencePositions:new Float32Array(4)}],['camera-negative',{cameras:[{position:[0,0,0],radius:-1}]}],['camera-nonfinite',{cameras:[{position:[Infinity,0,0],radius:1}]}],['camera-count',{cameras:Array(33).fill({position:[0,0,0],radius:1})}]]){assert.throws(()=>planGeometryTopology({...base,...patch}),/WEBGPU_GEOMETRY_TOPOLOGY_LOD/);check('reject/'+name,true);}
  const invalidRef=new Float32Array(base.referencePositions);invalidRef[3]=NaN;assert.throws(()=>planGeometryTopology({...base,referencePositions:invalidRef}),/WEBGPU_GEOMETRY_TOPOLOGY_LOD/);check('reject/nonfinite-reference-fourth-word',true);
  const p=planGeometryTopology(base),data=packed(base.referencePositions,9,9);
  for(const [name,plan,values,uv]of [['foreign-plan',{...p},data,[.5,.5]],['packed-f64',p,new Float64Array(data),[.5,.5]],['packed-short',p,data.subarray(1),[.5,.5]],['UV-nan',p,data,[NaN,.5]],['UV-negative',p,data,[-.001,.5]],['UV-over-one',p,data,[.5,1.001]]]){assert.throws(()=>interpolateTopology(plan,values,uv),/WEBGPU_GEOMETRY_TOPOLOGY_LOD/);check('reject/'+name,true);}
  const before=interpolateTopology(p,data,[.5,.5]);const bad=new Float32Array(data);bad[before.sourceIds[0]*8+4]=NaN;assert.throws(()=>interpolateTopology(p,bad,[.5,.5]),/WEBGPU_GEOMETRY_TOPOLOGY_LOD/);check('reject/nonfinite-selected-full-record',true);
  p.sourceTriangles.fill(0);p.cellOffsets.fill(0);p.cellFine.fill(0);base.referencePositions.fill(NaN);check('lookup-owned-snapshot-does-not-alias-public-upload-arrays-or-input',JSON.stringify(interpolateTopology(p,data,[.5,.5]))===JSON.stringify(before));
  const cacheRefs=reference(17,17),cacheBase={width:17,height:17,stride:4,referencePositions:cacheRefs,cameras:[{position:[0,0,0],radius:3}]};
  const tiePlan=planGeometryTopology({width:5,height:5,stride:4,referencePositions:reference(5,5),cameras:[{position:[0,0,0],radius:1000}]});
  const firstOpaque=indices=>{
    let accepted=null,depth=Infinity;const sample=[.2,.3];
    for(let i=0;i<indices.length;i+=3){
      const ids=Array.from(indices.slice(i,i+3)),tag=ids.join(',');if(!['2,7,3','5,10,6'].includes(tag))continue;
      // Fold two different parameter-space faces onto overlapping coplanar raster
      // triangles; other faces are clipped by the material's parameter mask.
      const points=ids.map(id=>[id%5%2,Math.floor(id/5)%2]),edges=points.map((a,k)=>cross(a,points[(k+1)%3],sample));
      if(!(edges.every(v=>v>=0)||edges.every(v=>v<=0)))continue;
      const candidateDepth=1;if(candidateDepth<depth){depth=candidateDepth;accepted=tag;}
    }return accepted;
  };
  check('all-near-coplanar-self-overlap-strict-less-keeps-original-first-opaque-face',firstOpaque(originalIndices(5,5))==='2,7,3'&&firstOpaque(tiePlan.indices)==='2,7,3');
  const firstCache=planGeometryTopology(cacheBase),secondCache=planGeometryTopology({...cacheBase,cameras:[{position:[0,0,0],radius:3}]});
  check('cache-exact-camera-mask-leaves-return-same-completed-plan',firstCache===secondCache);
  const sameLeaves=planGeometryTopology({...cacheBase,cameras:[{position:[.00001,0,0],radius:3}]});
  check('cache-tiny-camera-change-shares-matching-topology',sameLeaves.sourceTriangles===firstCache.sourceTriangles&&sameLeaves.indices===firstCache.indices);
  const newRef=planGeometryTopology({...cacheBase,referencePositions:new Float32Array(cacheRefs)});
  check('cache-distinct-reference-identities-rebuild-with-identical-output-signature',newRef!==firstCache&&newRef.referenceWordSignature===firstCache.referenceWordSignature&&newRef.sourceTriangles.every((v,i)=>v===firstCache.sourceTriangles[i]));
  const positive=reference(3,3),negative=new Float32Array(positive);positive[3]=0;negative[3]=-0;
  const signedA=planGeometryTopology({width:3,height:3,stride:2,referencePositions:positive,cameras:[]}),signedB=planGeometryTopology({width:3,height:3,stride:2,referencePositions:negative,cameras:[]});
  check('immutable-reference-signature-retains-f32-word-signs',signedA.referenceWordSignature!==signedB.referenceWordSignature);
  const measuredRefs=reference(169,193,'nonuniform'),eye=[7.004,2.001811,7.9967],radius=29.01,
    measuredBase={width:169,height:193,stride:4,referencePositions:measuredRefs,cameras:[{position:eye,radius}]},baselinePlan=planGeometryTopology(measuredBase);
  const summarize=(name,make)=>{const samples=[],sameIdentity=[],sameTopology=[],protectedCounts=[];let previous=baselinePlan;
    for(let i=0;i<5;i++){const settings=make(i),start=performance.now(),plan=planGeometryTopology(settings);samples.push(performance.now()-start);sameIdentity.push(plan===previous);sameTopology.push(plan.sourceTriangles===previous.sourceTriangles);protectedCounts.push(plan.counts.protectedCellCount);previous=plan;}
    const sorted=[...samples].sort((a,b)=>a-b);return {name,samplesMilliseconds:samples,medianMilliseconds:sorted[2],minimumMilliseconds:sorted[0],maximumMilliseconds:sorted[4],sameCompletedPlan:sameIdentity,sameTopologyArrays:sameTopology,protectedCounts};};
  report.cpuTiming={scope:'Standalone Node CPU planner wall, five calls per case after the functional fixture. Warm engine/JIT and unrelated garbage collection are uncontrolled. This is not browser Draw/GPU or end-to-end performance.',grid:[169,193],reference:'generic nonuniform static grid samples',radius,eye,
    cases:[summarize('full-construction-fresh-reference-identity',()=>({...measuredBase,referencePositions:new Float32Array(measuredRefs)})),
      summarize('frozen-camera-existing-reference',()=>measuredBase),
      summarize('single-0p05m-change-then-frozen',()=>({...measuredBase,cameras:[{position:[eye[0]+.05,eye[1],eye[2]],radius}]})),
      summarize('continuous-0p05m-per-call',i=>({...measuredBase,cameras:[{position:[eye[0]+.05*(i+1),eye[1],eye[2]],radius}]})),
      summarize('continuous-0p2m-per-call',i=>({...measuredBase,cameras:[{position:[eye[0]+.2*(i+1),eye[1],eye[2]],radius}]}))]};
  check('cache-timing-five-calls-per-mode-recorded',report.cpuTiming.cases.every(c=>c.samplesMilliseconds.length===5&&c.samplesMilliseconds.every(v=>Number.isFinite(v)&&v>=0)));
  check('cache-frozen-timing-all-completed-plan-identities-match',report.cpuTiming.cases.find(c=>c.name==='frozen-camera-existing-reference').sameCompletedPlan.every(v=>v));
  report.sourceSha256=createHash('sha256').update(readFileSync(new URL('../src/Engine.Rendering.WebGpu/webgpu-geometry-topology-lod.mjs',import.meta.url))).digest('hex');report.status='passed';
}catch(error){report.error=String(error.stack||error);}
report.checkCount=checks.length;mkdirSync(dirname(output),{recursive:true});writeFileSync(output,JSON.stringify(report,null,2)+'\n');console.log(JSON.stringify({status:report.status,checks:checks.length,cases:cases.length,error:report.error,output}));if(report.status!=='passed')process.exitCode=1;
