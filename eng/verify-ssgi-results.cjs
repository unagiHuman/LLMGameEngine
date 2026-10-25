const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),assert=require('node:assert/strict');
const root=process.argv[2]||'artifacts/instant-game-ssgi-20261023';
const read=p=>JSON.parse(fs.readFileSync(p,'utf8').replace(/^\uFEFF/,'')),sha=p=>crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');
const save=(n,value)=>fs.writeFileSync(path.join(root,n),JSON.stringify(value,null,2));
const consumer=read(path.join(root,'consumer-v3/runtime-report.json')),sdk=consumer.sdk,manifest=read(path.join(sdk,'binary-sdk.json'));
assert.equal(consumer.status,'passed');assert(!fs.existsSync(path.join(sdk,'src'))&&!fs.existsSync(path.join(sdk,'sources')));
for(const file of manifest.files){const p=path.join(sdk,file.path);assert.equal(fs.statSync(p).size,file.bytes,file.path);assert.equal(sha(p),file.sha256,file.path);}
assert.equal(manifest.profiles.length,33);assert.equal(manifest.files.length,1006);
const original=fs.existsSync(path.join(root,'EngineSdk-v4/sources'))?path.join(root,'EngineSdk-v4/sources'):path.join(root,'accepted-source-audit'),sources=[
 'src/Engine.Rendering/ScreenSpaceGlobalIllumination.cs','src/Engine.Rendering/ScreenSpaceReflectionProjected.cs','src/Engine.Rendering/RenderTargetSupport.cs','src/Engine.Rendering/RenderingAuthoringCatalog.cs',
 'src/Engine.Rendering.Vulkan/VulkanRenderAuthoring.cs','src/Engine.Rendering.Vulkan/VulkanRenderAuthoringDeferred.cs','src/Engine.Rendering.Vulkan/DeferredLightingReload.cs','src/Engine.Rendering.Vulkan/DirectionalShadowsGPU.cs','src/Engine.Rendering.Vulkan/RenderGBufferLightingAuthoring.cs',
 'src/Engine.Rendering.WebGpu.Tool/SurfaceGameCook.cs'];
for(const source of sources)assert.equal(sha(source),sha(path.join(original,source)),source);
assert.equal(sha('eng/binary-sdk/new-ssgi-game.ps1'),sha(path.join(sdk,'new-ssgi-game.ps1')));
const old=read('artifacts/instant-game-lod-crossfade-20261022/EngineSdk-v3/binary-sdk.json');
let unchanged=0;const changed=[];for(const file of old.files.filter(f=>f.path.startsWith('templates/'))){const next=manifest.files.find(n=>n.path===file.path);assert(next,file.path);if(next.sha256===file.sha256)unchanged++;else changed.push(file.path);}
assert.deepEqual(changed,['templates/browser-surface/SceneDemo.cs.template']);
const oldRay=fs.readFileSync(path.join(root,'baseline/ScreenSpaceReflectionProjected.cs'),'utf8').replace(/\r\n/g,'\n'),newRay=fs.readFileSync('src/Engine.Rendering/ScreenSpaceReflectionProjected.cs','utf8').replace(/\r\n/g,'\n');
assert.equal(oldRay.slice(0,oldRay.lastIndexOf('}')).trimEnd(),newRay.slice(0,newRay.indexOf('    /// <summary>Bounded explicit World ray')).trimEnd());
const sourceCount=read(path.join(original,'source-manifest.json')).files.length;
save('sdk-summary.json',{status:'passed',profiles:33,payloadFiles:1006,sourceFiles:sourceCount,manifestSha256:sha(path.join(sdk,'binary-sdk.json')),sourcesAbsent:true,changedEngineSourcesMatch:sources.length,unchangedTemplateFiles:unchanged,changedTemplateFiles:changed,legacyProjectedSsrBodyUnchanged:true});
assert.equal(new Set(consumer.runs.map(r=>r.resultSha256)).size,1);
for(const run of consumer.runs){assert.equal(run.checks,31);assert.equal(run.sceneChecks,95);assert(run.cacheStartedEmpty);assert.equal(run.engineProjectReferences,0);assert.equal(run.compileItems,9);assert.equal(run.engineReferences.length,7);}
const windows={};for(const runtime of ['CoreCLR','NativeAOT']){
 const dir=path.join(root,'windows',runtime),w=read(path.join(dir,'window.json')),q=read(path.join(dir,'ssgi-quality.json'));
 assert.equal(w.status,'passed');assert.equal(w.presents,180);assert.equal(w.rendererCreated,w.rendererDestroyed);assert.equal(w.presenterCreated,w.presenterDestroyed);assert.equal(w.handlesOpened,w.handlesClosed);assert.equal(w.ordinaryReadbacks,0);
 assert.equal(q.status,'passed');assert.equal(q.checks.length,10);assert(q.hitPixels>0&&q.litSignalPixels>0);assert.equal(q.darkerChannels,0);assert(q.constantHdrMaximumError<1e-5);windows[runtime]={...w,ssgi:q};
}
const browserRoot=path.join(root,'final-browser'),browser=read(path.join(browserRoot,'driver/report.json')),adapter=read(path.join(browserRoot,'driver/gpu-adapter.json'));
const b=read(path.join(browserRoot,'browser',fs.readdirSync(path.join(browserRoot,'browser')).find(n=>n.endsWith('-browser-disposed.json')))).report;
assert.equal(browser.status,'passed');assert.equal(browser.checks,52);assert.equal(browser.sceneChecks,95);assert.equal(b.gpu.resources,0);assert.equal(b.audio.state,'closed');assert.equal(b.ssgi.status,'passed');assert.equal(b.ssgi.constantHdrMaximumError,0);assert.equal(b.ssgi.darkerChannels,0);assert.equal(adapter.isFallbackAdapter,false);
const input=read(path.join(root,'trusted-input/report.json'));assert.equal(input.status,'passed');
const scene=read(path.join(root,'consumer-v3/wasm-run/scene-comparison.json'));assert.equal(scene.status,'passed');
save('completion.json',{status:'passed',feature:'Opaque single-bounce SSGI / half-resolution diffuse signal / portable SDK preset',checksPerRuntime:126,hostChecks:31,sceneChecks:95,wasmSceneMaximumDifference:scene.maximumAbsoluteDifference,windows,browser:{checks:52,sceneChecks:95,adapter,ssgi:b.ssgi,gpuFinal:0,audioFinal:'closed'},trustedInput:input,limits:'Current-frame GI; no temporal accumulation, Hi-Z, offscreen/transparent GI or all-frame performance certification.'});
function stats(values){const v=values.filter(Number.isFinite).sort((a,b)=>a-b);return v.length?{samples:v.length,median:v[Math.floor(v.length/2)],p95:v[Math.min(v.length-1,Math.ceil(v.length*.95)-1)],maximum:v.at(-1)}:null;}
const performance=[];for(const runtime of ['CoreCLR','NativeAOT']){
 const dir=path.join(root,'windows',runtime,'gpu');if(!fs.existsSync(dir))continue;
 const files=fs.readdirSync(dir).filter(n=>n.startsWith('producer-')).map(n=>fs.readFileSync(path.join(dir,n),'utf8').trim().split(/\r?\n/).filter(Boolean).map(JSON.parse)).sort((a,b)=>b.length-a.length);
 const all=files[0]||[],rows=all.slice(10);performance.push({runtime,warmup:10,recordedRows:all.length,gpuStageSumMs:stats(rows.map(r=>(r.gpuStageMilliseconds||0)+(r.deferredStages||[]).reduce((sum,p)=>sum+(p.milliseconds||0),0))),cpuDrawWallMs:stats(rows.map(r=>r.totalMilliseconds)),allocationBytes:Math.max(...rows.map(r=>r.allocationBytes||0))});
}
save('performance.json',{status:'recorded',windows:performance,browser:b.gpuTiming,scope:'Normal Present draws across mixed views; explicit quality captures are separate. Available declared GPU stages and CPU draw calls exclude OS composition; no disabled-pipeline baseline or all-frame FPS certification.'});
console.log(JSON.stringify({status:'passed',runtimes:3,checksPerRuntime:126,browserChecks:52,sourceFiles:sourceCount,manifestSha256:sha(path.join(sdk,'binary-sdk.json'))}));
