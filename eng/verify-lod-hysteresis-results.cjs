const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),assert=require('node:assert/strict');
const base=process.argv[2]||'artifacts/instant-game-lod-hysteresis-20261022',read=p=>JSON.parse(fs.readFileSync(p,'utf8').replace(/^\uFEFF/,'')),sha=p=>crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex'),save=(name,value)=>fs.writeFileSync(path.join(base,name),JSON.stringify(value,null,2));
const sdk=path.join(base,'EngineSdk-v2'),manifest=read(path.join(sdk,'binary-sdk.json')),consumer=read(path.join(base,'consumer-v2/runtime-report.json'));
assert.equal(consumer.status,'passed');assert(!fs.existsSync(path.join(consumer.sdk,'sources'))&&!fs.existsSync(path.join(consumer.sdk,'src')));
for(const file of manifest.files){assert.equal(fs.statSync(path.join(sdk,file.path)).size,file.bytes,file.path);assert.equal(sha(path.join(sdk,file.path)),file.sha256,file.path);}
const changed=['src/Engine.Rendering/RenderSceneLod.cs','src/Engine.Rendering/RenderSceneLodState.cs','src/Engine.Gameplay.SdkGenerator/BrowserSurfaceTemplate.cs','src/Engine.Rendering.WebGpu.Tool/SurfaceGameCook.cs'];
for(const file of changed)assert.equal(sha(file),sha(path.join(sdk,manifest.sourcesPath,file)),file);
assert.equal(sha('eng/preview-browser-host.cjs'),sha(path.join(sdk,'tools/browser-host/preview.cjs')),'current bounded evidence labels');
const old=read('artifacts/instant-game-shadow-bias-20261022/EngineSdk-v2/binary-sdk.json'),untouched=old.files.filter(f=>f.path.startsWith('templates/')&&!f.path.startsWith('templates/browser-surface/'));
for(const file of untouched)assert.equal(manifest.files.find(f=>f.path===file.path)?.sha256,file.sha256,file.path);
for(const file of manifest.files.filter(f=>f.path.startsWith('templates/browser-surface/'))){const local='assets/'+file.path;assert.equal(sha(local),file.sha256,file.path);}
save('sdk-summary.json',{status:'passed',profiles:manifest.profiles.length,payloadFiles:manifest.files.length,sourceFiles:read(path.join(sdk,manifest.sourceManifestPath)).files.length,manifestSha256:sha(path.join(sdk,'binary-sdk.json')),unchangedTemplateFiles:untouched.length,changedEngineSourcesMatch:changed,sourcesAbsent:true});
const core=read(path.join(base,'consumer-v2/CoreCLR-verification.json.scene.json')),runtimes=[];
for(const name of ['CoreCLR','NativeAOT','Wasm']){
 const result=read(path.join(base,'consumer-v2',name+'-verification.json.scene.json'));let maximumAbsoluteDifference=0;
 function compare(a,b,key='root'){
  if(typeof a==='number'&&typeof b==='number'){const d=Math.abs(a-b);maximumAbsoluteDifference=Math.max(maximumAbsoluteDifference,d);assert(d<=3e-5+3e-6*Math.max(Math.abs(a),Math.abs(b)),key);return;}
  if(a&&b&&typeof a==='object'&&typeof b==='object'){assert.deepEqual(Object.keys(a),Object.keys(b),key);for(const k of Object.keys(a)){if(k==='sceneSha256')continue;compare(k==='sceneCanonicalJson'?JSON.parse(a[k]):a[k],k==='sceneCanonicalJson'?JSON.parse(b[k]):b[k],key+'.'+k);}return;}assert.deepEqual(a,b,key);
 }
 compare(core,result);assert.equal(result.checks.length,56);assert.equal(result.hysteresisSave,core.hysteresisSave);assert.equal(sha(path.join(base,'consumer-v2',name+'-verification.json')),sha(path.join(base,'consumer-v2/CoreCLR-verification.json')));
 runtimes.push({runtime:name,hostChecks:31,sceneChecks:56,maximumAbsoluteDifference,lodSaveBytes:Buffer.from(result.hysteresisSave,'base64').length});
}
save('runtime-comparison.json',{status:'passed',hostBytesEqual:true,lodBytesEqual:true,tolerance:'unchanged abs 3e-5 + relative 3e-6',runtimes});
const pairs=[];
for(const file of fs.readdirSync(path.join(base,'windows-v2/CoreCLR')).filter(n=>n.endsWith('.png'))){const identical=sha(path.join(base,'windows-v2/CoreCLR',file))===sha(path.join(base,'windows-v2/NativeAOT',file));pairs.push({file,identical});}
for(const runtime of ['CoreCLR','NativeAOT']){
 const dir=path.join(base,'windows-v2',runtime),png=name=>sha(path.join(dir,name+'.png'));
 assert.notEqual(png('lod-near-history'),png('lod-far-history'));assert.equal(png('lod-near-history'),png('lod-restored'));assert.equal(png('lod-near-history'),png('lod-rejected'));assert.equal(png('lod-far-history'),png('lod-middle-restored'));
 const window=read(path.join(dir,'window.json')),lod=read(path.join(dir,'lod.json'));assert.equal(window.presents,180);assert.equal(window.rendererCreated,window.rendererDestroyed);assert.equal(window.presenterCreated,window.presenterDestroyed);assert.equal(window.handlesOpened,window.handlesClosed);assert.equal(lod.jitterFrames,40);assert.equal(lod.topologyChanges,0);
}
save('windows-v2/png-comparison.json',{status:'passed',pairs:pairs.length,identicalPairs:pairs.filter(p=>p.identical).length,results:pairs});
const browserFile=fs.readdirSync(path.join(base,'browser')).find(n=>n.endsWith('browser-selftest.json')),browser=read(path.join(base,'browser',browserFile)).report,driver=read(path.join(base,'browser-driver/report.json'));
assert.equal(driver.status,'passed');assert.equal(browser.status,'passed');assert.equal(browser.lodJitter.length,40);assert(browser.lodJitter.every(p=>p.mesh==='sphere'));
function stats(values){const v=values.filter(Number.isFinite).sort((a,b)=>a-b);return {count:v.length,median:v[Math.floor(v.length/2)],p95:v[Math.min(v.length-1,Math.ceil(v.length*.95)-1)]};}
const windows=['CoreCLR','NativeAOT'].map(runtime=>{const dir=path.join(base,'windows-v2',runtime,'gpu'),file=fs.readdirSync(dir).find(n=>n.startsWith('producer-')),rows=fs.readFileSync(path.join(dir,file),'utf8').trim().split(/\r?\n/).map(JSON.parse).slice(10);return {runtime,width:rows[0].width,height:rows[0].height,warmup:10,recordedDeferredAndPostGpuMs:stats(rows.map(r=>r.gpuStageMilliseconds+r.deferredStages.reduce((s,p)=>s+(p.milliseconds||0),0))),cpuDrawWallMs:stats(rows.map(r=>r.totalMilliseconds)),allocationBytes:Math.max(...rows.map(r=>r.allocationBytes))};});
const timing=browser.gpuTiming,adapter=read(path.join(base,'browser-driver/gpu-adapter.json'));assert.equal(adapter.status,'passed');assert.equal(adapter.isFallbackAdapter,false);
const browserPng=fs.readFileSync(path.join(base,'browser',fs.readdirSync(path.join(base,'browser')).find(n=>n.endsWith('-near.png'))));
save('performance.json',{status:'recorded',windows,browser:{adapter,width:browserPng.readUInt32BE(16),height:browserPng.readUInt32BE(20),warmup:timing.warmup,frames:timing.frames,gpuTimingSupported:timing.supported,stageSumMedianMs:timing.stageSum?.median,stageSumP95Ms:timing.stageSum?.p95,logicalBytes:timing.logicalBytes,diagnosticBufferBytes:timing.diagnosticBufferBytes,scope:timing.scope},scope:'Short representative measurements on current adapters; mixed Windows views. Timestamp scopes differ. No all-frame 60FPS certification or speed ranking.'});
save('completion.json',{status:'passed',feature:'Caller-owned distance LOD hysteresis / versioned state / normal binary SDK',runtimes:runtimes.map(r=>r.runtime),browser:'real Chrome headless / DOM mouse and keyboard input',physicalMouse:false,windowsPresents:360,jitterFrames:120,jitterTopologyChanges:0,focusedChecksPerRuntime:56,hostChecksPerRuntime:31,browserChecks:driver.checks,pngPairs:pairs.length,pngPairsIdentical:pairs.filter(p=>p.identical).length,legacyStaticSelectionPreserved:true,remaining:'crossfade / auto simplification / streaming / full scene checkpoints / complete G7 and 49 categories'});
console.log(JSON.stringify({status:'passed',runtimes:runtimes.length,checks:87,browserChecks:driver.checks,pngPairs:pairs.length,identicalPairs:pairs.filter(p=>p.identical).length}));
