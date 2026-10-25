const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),assert=require('node:assert/strict');
const root=path.resolve(process.argv[2]||'artifacts/instant-game-ssgi-mesh-importance-20261024');
const read=p=>JSON.parse(fs.readFileSync(p,'utf8').replace(/^\uFEFF/,'')),sha=p=>crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');
const consumer=read(path.join(root,'consumer/runtime-report.json')),sdk=consumer.sdk,manifest=read(path.join(sdk,'binary-sdk.json'));
assert.equal(consumer.status,'passed');assert.equal(consumer.runs.length,3);assert(!fs.existsSync(path.join(sdk,'sources'))&&!fs.existsSync(path.join(sdk,'src')));
for(const r of consumer.runs){assert(r.cacheStartedEmpty&&r.compileItems===9&&r.engineProjectReferences===0&&r.checks===31&&r.sceneChecks===170);assert.equal(read(path.join(r.game,'game-sdk-manifest.json')).binarySdk.manifestSha256,sha(path.join(sdk,'binary-sdk.json')));}
assert.equal(new Set(consumer.runs.map(r=>r.resultSha256)).size,1);
for(const f of manifest.files.filter(f=>f.path.startsWith('tools/ssgi-mesh-importance/')))assert.equal(sha(path.join(sdk,f.path)),sha(path.resolve('assets/showcase/ssgi-mesh-importance',f.path.slice('tools/ssgi-mesh-importance/'.length))));
const baseline=read(path.resolve('artifacts/instant-game-ssgi-mesh-probe-20261023/consumer-v2/runtime-report.json')),old=read(path.join(baseline.sdk,'binary-sdk.json'));
const immutable=old.files.filter(f=>f.path.startsWith('templates/')||/^tools\/ssgi(?:\/|-)/.test(f.path)||/^new-ssgi(?:-|\.)/.test(f.path));
for(const f of immutable)assert.equal(sha(path.join(sdk,f.path)),f.sha256,'old preset changed: '+f.path);
const stats=a=>{const b=[...a].sort((a,b)=>a-b);assert(b.length&&b.every(v=>Number.isFinite(v)&&v>=0));return {samples:a,median:b[Math.floor(b.length/2)],p95:b[Math.min(b.length-1,Math.ceil(b.length*.95)-1)]};};
const windows={};for(const name of ['CoreCLR','NativeAOT']){
 const dir=path.join(root,'accepted-windows',name),w=read(path.join(dir,'window.json')),q=read(path.join(dir,'offscreen-quality.json')),m=read(path.join(dir,'mesh-probe-quality.json')),reject=read(path.join(dir,'offscreen-rejection.json'));
 assert(w.status==='passed'&&w.presents===180&&w.rendererCreated===w.rendererDestroyed&&w.presenterCreated===w.presenterDestroyed&&w.handlesOpened===w.handlesClosed&&w.ordinaryReadbacks===0);
 assert(q.status==='passed'&&q.checks.length===15&&q.blendMaximumError<.00003&&m.checks.length===4&&reject.rejected&&reject.hdrPreserved&&reject.resources===0);
 const rows=fs.readdirSync(path.join(dir,'gpu')).filter(n=>/^producer-.*\.ndjson$/.test(n)).flatMap(n=>fs.readFileSync(path.join(dir,'gpu',n),'utf8').trim().split(/\r?\n/).map(JSON.parse));assert.equal(rows.length,180);
 const modes=read(path.join(dir,'benchmark-modes.json'));assert(modes.frozenFrame&&modes.warmup===4&&modes.samplesPerMode===12);
 const [start,end]=modes.adaptive,sample=rows.slice(start-1+4,end);assert.equal(sample.length,12);
 for(const row of sample){assert(row.timestamps.length&&row.timestamps.every(t=>t.queryResult===0));assert(row.passes.every(p=>p.gpuUnavailableReason===null));}
 windows[name]={...w,offscreen:q,meshProbe:m,gpu:{extent:[sample[0].width,sample[0].height],stageMilliseconds:stats(sample.map(r=>r.gpuStageMilliseconds)),offscreenMilliseconds:stats(sample.map(r=>r.passes.find(p=>p.passId==='user-gi-offscreen').gpuMilliseconds)),scope:'Eight split-estimator rays, Mesh plus Probe, frozen accepted frame, four warmup plus twelve samples. Producer GPU stage excludes presenter/compositor. Clocks and background load uncontrolled.'}};
}
const bd=path.join(root,'accepted-browser/browser'),b=read(path.join(bd,fs.readdirSync(bd).find(n=>n.endsWith('browser-disposed.json')))).report;
const driver=read(path.join(root,'accepted-browser/driver/report.json')),input=read(path.join(root,'trusted-input/report.json'));
const adapter=read(path.join(root,'accepted-browser/driver/gpu-adapter.json'));assert.equal(adapter.isFallbackAdapter,false);
assert(driver.status==='passed'&&driver.checks===109&&driver.sceneChecks===170&&b.gpu.resources===0&&b.audio.state==='closed');assert(input.status==='passed'&&input.checks.length===15&&input.gpuFinal===0&&input.errors.length===0);
const quality=read(path.join(root,'quality-final-ownership/report.json')),native=read(path.join(root,'native-quality.json'));
assert(quality.status==='passed'&&quality.checks.length===15&&quality.proof.ratio<.1&&native.status==='passed'&&native.ratio<.1);
const comparison=read(path.join(root,'consumer/wasm-run/scene-comparison.json'));assert.equal(comparison.status,'passed');
const footprint=read(path.join(root,'compiled-shader-footprint.json'));assert(footprint.largestPostShaderBytes<=1048576);
const source=read(path.join(root,'accepted-source-audit/source-manifest.json')),changedSources=source.files.filter(f=>['src/Engine.Rendering/ScreenGiMeshScene.cs','src/Engine.Rendering/ScreenGiMeshSceneImportance.cs','src/Engine.Rendering/ScreenGiOffscreenFallback.cs'].includes(f.path));assert.equal(changedSources.length,3);for(const f of changedSources)assert.equal(sha(path.resolve(f.path)),f.sha256,'source differs from final SDK: '+f.path);
assert.equal(read(path.join(root,'legacy-mesh-plan.json')).status,'passed');
const timing=b.offscreenPerformance.adaptive;
assert(timing.supported&&timing.status==='passed'&&timing.frames===12&&timing.warmup===4);
const result={status:'passed',feature:'SSGI emissive triangle area sampling, scrambled probe visibility and disjoint composition',sdk,sdkManifestSha256:sha(path.join(sdk,'binary-sdk.json')),profiles:manifest.profiles.length,payloadFiles:manifest.files.length,checksPerRuntime:201,sceneChecks:170,hostChecks:31,sourcesAbsent:true,threeIndependentEmptyCaches:true,emptyEmCache:true,unchangedOldPayloadFiles:immutable.length,sceneMaximumAbsoluteDifference:comparison.maximumAbsoluteDifference,windows,browser:{checks:driver.checks,sceneChecks:driver.sceneChecks,adapter:b.adapter,gpuFinal:0,audioFinal:'closed',offscreenMilliseconds:timing.passes.find(p=>p.label==='gi-offscreen'),stage:timing.stageSum},input,nativeQuality:native,browserQuality:{checks:quality.checks,proof:quality.proof,old:quality.modes.reference.timing.stageSum,candidate:quality.modes.candidate.timing.stageSum},compiledShaderFootprint:footprint,limits:'Importance path: 32 total / 16 emissive triangles, 4..32 rays. Legacy 96-triangle path preserved. Static authored radiance, no BVH/capture/deformation. Far-view screen GI bands remain; disabling GI removes them. Whole-frame 60 FPS is not certified.'};
result.sourceFiles=source.files.length;result.nativeDevice=read(path.join(root,'native-device.json'));result.browser.adapter=adapter;
if(fs.existsSync(path.join(root,'cleanup-total.json')))result.cleanup=read(path.join(root,'cleanup-total.json'));
fs.writeFileSync(path.join(root,'completion.json'),JSON.stringify(result,null,2));console.log(JSON.stringify({status:result.status,checksPerRuntime:201,payloadFiles:result.payloadFiles,unchangedOldPayloadFiles:immutable.length,noiseRatio:quality.proof.ratio,windows:Object.fromEntries(Object.entries(windows).map(([k,v])=>[k,v.gpu.offscreenMilliseconds.median])),browser:result.browser.offscreenMilliseconds.median}));
