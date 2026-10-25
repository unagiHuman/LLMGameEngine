const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const root=process.argv[2]||'artifacts/instant-game-ssgi-traversal-20261023';
const read=p=>JSON.parse(fs.readFileSync(p,'utf8').replace(/^\uFEFF/,''));
const stats=a=>{assert(a.length&&a.every(x=>Number.isFinite(x)&&x>=0));const s=[...a].sort((a,b)=>a-b);return {samples:a,median:s[Math.floor(s.length/2)],p95:s[Math.min(s.length-1,Math.ceil(s.length*.95)-1)],maximum:s.at(-1)};};
const windows={};
for(const runtime of ['CoreCLR','NativeAOT']){
 const dir=path.join(root,'accepted-windows',runtime),m=read(path.join(dir,'benchmark-modes.json'));
 assert(m.frozenFrame&&m.phase===0&&m.reuse===0&&m.warmup===4&&m.samplesPerMode===12);
 const rows=fs.readdirSync(path.join(dir,'gpu')).filter(n=>/^producer-.*\.ndjson$/.test(n)).flatMap(n=>fs.readFileSync(path.join(dir,'gpu',n),'utf8').trim().split(/\r?\n/).map(JSON.parse));
 assert.equal(rows.length,180);assert(rows.every(r=>r.width===1920&&r.height===1080&&r.gpuStageMilliseconds>0));
 const modes={};for(const mode of ['reference','adaptive']){
  const [start,end]=m[mode],sample=rows.slice(start-1+m.warmup,end);assert.equal(sample.length,12);
  for(const r of sample){assert(r.timestamps.length>0&&r.timestamps.every(t=>t.queryResult===0));assert(r.passes.every(p=>p.gpuUnavailableReason===null));}
  modes[mode]={ordinalRange:[start+m.warmup,end],gpuStageMilliseconds:stats(sample.map(r=>r.gpuStageMilliseconds)),traceMilliseconds:stats(sample.map(r=>r.passes.find(p=>p.passId==='user-gi-trace').gpuMilliseconds)),hierarchyMilliseconds:stats(sample.map(r=>r.passes.filter(p=>p.passId.startsWith('user-gi-hiz-')).reduce((s,p)=>s+p.gpuMilliseconds,0))),cpuWallMilliseconds:stats(sample.map(r=>r.totalMilliseconds))};
 }
 assert(fs.readFileSync(path.join(dir,'benchmark-reference.png')).equals(fs.readFileSync(path.join(dir,'benchmark-adaptive.png'))),'Frozen-frame pixels differ');
 assert.deepEqual(read(path.join(dir,'benchmark-reference.json')),read(path.join(dir,'benchmark-adaptive.json')),'Frozen scene changed');
 const normal=rows.filter((r,i)=>i>=10&&!(i+1>=140&&i+1<=171));
 const cameraSamples=Object.fromEntries(Object.entries({near:10,middle:50,far:65,mouseMove:115}).map(([name,ordinal])=>{const r=rows[ordinal-1];return [name,{ordinal,gpuStageMilliseconds:r.gpuStageMilliseconds,traceMilliseconds:r.passes.find(p=>p.passId==='user-gi-trace').gpuMilliseconds,scope:'One actual Present of the named verified camera; descriptive sample, not a stable benchmark.'}];}));
 windows[runtime]={resolution:[1920,1080],...modes,cameraSamples,adaptiveToReference:modes.adaptive.gpuStageMilliseconds.median/modes.reference.gpuStageMilliseconds.median,normalGpuStageMilliseconds:stats(normal.map(r=>r.gpuStageMilliseconds)),normalCpuWallMilliseconds:stats(normal.map(r=>r.totalMilliseconds)),maximumAllocationBytes:Math.max(...rows.map(r=>r.allocationBytes)),frozenPixelsIdentical:true,scope:'Normal Present producer timestamps; ordinal ranges, four warmup and twelve samples per mode. Geometry, guides, lighting/donor, six hierarchy levels, GI, post and recorded copies included. CPU wall is separate; presenter/compositor is outside this sum.'};
}
const bd=path.join(root,'accepted-browser/browser'),b=read(path.join(bd,fs.readdirSync(bd).find(n=>n.endsWith('-browser-disposed.json')))).report;
const browser={};for(const mode of ['reference','adaptive']){const t=b.traversalPerformance[mode];assert(t.supported&&t.status==='passed'&&t.frames===12&&t.warmup===4);browser[mode]={allStage:t.stageSum,legacyStage:t.legacyStageSum,trace:t.passes.find(p=>p.label==='gi-trace'),logicalBytes:t.logicalBytes,normalPixelReadbackBytes:t.normalPixelReadbackBytes,scope:t.scope};assert.equal(t.normalPixelReadbackBytes,0);}
browser.adaptiveToReference=browser.adaptive.allStage.median/browser.reference.allStage.median;
browser.scope='Real Chrome GPU timestamps; same frozen frame, phase zero and reuse zero. Both modes include six hierarchy levels. Four warmup plus twelve measured frames. Backend history commits may advance; simulation and camera remain frozen.';
const result={status:'passed',windows,browser,nativeDevice:read(path.join(root,'native-device.json')),numericBufferBytes:44235360,hierarchyBytes:11057760,numericLimitBytes:64*1024*1024,webTransactionLimitBytes:256*1024*1024,historicalPreviousHiZ:{CoreCLR:15.109952,NativeAOT:17.534816,Chrome928x448:41.353216,scope:'Previous accepted selected-level gate, different run, not a controlled pair.'},limitations:'One Windows workstation. Chrome uses its Intel GPU; native device is identified by the retained platform evidence. Background application GPU load was not fully controlled. These GPU stage sums do not establish 60 FPS or whole-frame latency.'};
fs.writeFileSync(path.join(root,'performance.json'),JSON.stringify(result,null,2));
console.log(JSON.stringify({windows:Object.fromEntries(Object.entries(windows).map(([k,v])=>[k,{reference:v.reference.gpuStageMilliseconds.median,adaptive:v.adaptive.gpuStageMilliseconds.median,ratio:v.adaptiveToReference}])),browser:{reference:browser.reference.allStage.median,adaptive:browser.adaptive.allStage.median,ratio:browser.adaptiveToReference}}));
