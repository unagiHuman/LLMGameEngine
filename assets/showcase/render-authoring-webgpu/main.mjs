import {WebGpuAuthoringRenderer,loadAuthoringManifest} from './webgpu-authoring.mjs';
import {verifyScene} from './scene-verification.mjs';
import {verifyViewMaterial} from './view-material-verification.mjs';
import {verifyMotion} from './motion-verification.mjs';
import {verifyMotionHistory} from './motion-history-verification.mjs';
import {startupUi} from './startup-ui.mjs';
const report=globalThis.engineReport={status:'initializing',profile:'render-authoring-webgpu-v1',checks:[]};
startupUi.bind(report);startupUi.phase('data');
const canvas=document.querySelector('#view'),status=document.querySelector('#status'),step=document.querySelector('#step'),reset=document.querySelector('#reset');
const diagnostic=new URLSearchParams(location.search).has('verify');if(diagnostic){canvas.style.width='97px';canvas.style.height='65px';}
const verifyButton=document.querySelector('#verify'),diagnostics=document.querySelector('#diagnostics'),reportView=document.querySelector('#report');if(diagnostic){verifyButton.hidden=false;diagnostics.hidden=false;}
const renderer=new WebGpuAuthoringRenderer(canvas,report),manifestUrl=new URL('plan/authoring.manifest.json',document.baseURI);
const sceneResponse=await fetch('scene.json');if(!sceneResponse.ok)throw new Error('scene.json: HTTP '+sceneResponse.status);
const scene=await sceneResponse.json(),frame=[2,3,4,5,6].includes(scene.schemaVersion)?scene.scene.frame:scene.frame;
const check=(name,ok,details=null)=>{report.checks.push({name,passed:!!ok,...(details===null?{}:{details})});if(!ok)throw new Error('CHECK_FAILED: '+name);};
const close=(a,b,tolerance=1e-5)=>a.length===b.length&&a.every((v,i)=>Math.abs(v-b[i])<=tolerance);
const repeated=(v,n)=>Array.from({length:n},()=>v).flat();
const expectReject=async(name,fn,code)=>{let error='';try{await fn();}catch(e){error=String(e.message||e);}check(name,error.includes(code),error);};
let manifest;
function showReport(){reportView.textContent=JSON.stringify(report,null,2);const link=document.querySelector('#report-download');if(link.href)URL.revokeObjectURL(link.href);link.href=URL.createObjectURL(new Blob([reportView.textContent],{type:'application/json'}));link.download='webgpu-report.json';link.hidden=false;}
try{
  manifest=await loadAuthoringManifest(manifestUrl);startupUi.phase('graphics');await renderer.initialize();if([2,3,4,5,6].includes(scene.schemaVersion))await renderer.applyScene(scene,manifest,manifestUrl);else await renderer.apply(manifest,manifestUrl,frame);startupUi.phase('game');await renderer.draw(frame);
  report.status='ready';startupUi.complete();status.textContent='WebGPUで描画しました。';step.disabled=false;reset.disabled=false;verifyButton.disabled=false;
}catch(error){report.status='failed';report.failure=String(error.stack||error);startupUi.fail(error);await renderer.dispose();showReport();}
step.onclick=async()=>{step.disabled=true;try{if(renderer.authoring.passes.get('counter')?.uniforms.step)renderer.setUniform('counter','step',[0,0,0,0]);await renderer.draw(frame);status.textContent='一コマ進めました。';}catch(e){status.textContent=e.message;}finally{step.disabled=false;}};
reset.onclick=async()=>{reset.disabled=true;try{renderer.resetHistory();if(renderer.authoring.passes.get('counter')?.uniforms.step)renderer.setUniform('counter','step',[1,1,1,1]);await renderer.draw(frame);status.textContent='履歴を初期化しました。';}catch(e){status.textContent=e.message;}finally{reset.disabled=false;}};
globalThis.engine={report,verify:async()=>{
  if(report.status!=='ready')return report;report.status='verifying';step.disabled=true;reset.disabled=true;
  try{
    const w=renderer.width,h=renderer.height;check('non-power-of-two-canvas',w%2===1&&h%2===1,[w,h]);
    check('numeric-fixed-extent',close(await renderer.readBuffer('user-buffer-counter'),repeated([2,2,2,2],8)));
    const source=await renderer.readBuffer('user-buffer-vertex-source'),vertices=await renderer.readBuffer('user-buffer-vertices');check('copy-bit-exact',close(source,vertices,0));
    const expected=[];for(let i=0;i<4;i++){const x=i===1||i===2?.5:-.5,y=i>=2?.5:-.5;expected.push(x,y,.02,0,0,1,i===1||i===2?1:0,i>=2?1:0);}check('geometry-independent-cpu',close(vertices,expected));
    const history=await renderer.readBuffer('user-history-read-trail'),image=await renderer.readBuffer('extracted');
    check('history-rgba-two-successes',close(history,Array.from(image,(v,i)=>.75*v+.25*[.1,.2,.3,.4][i%4]),.0001));
    let xs=0,ys=0,pixels=0;for(let y=0;y<h;y++)for(let x=0;x<w;x++)if(image[(y*w+x)*4+2]>.3){xs+=x;ys+=y;pixels++;}check('asymmetric-forward-top-left',pixels>0&&xs/pixels>w/2&&ys/pixels<h/2,{pixels,centroid:[xs/pixels,ys/pixels],selection:'HDR blue > .3; analytic material blue .4365 versus clear .14'});
    const generation=report.historyGeneration;renderer.setUniform('counter','time',[7]);await renderer.draw(frame);check('clock-keeps-state',close(await renderer.readBuffer('user-buffer-counter'),repeated([3,3,3,3],8))&&report.historyGeneration===generation);
    const viewBefore=await renderer.readBuffer('user-history-read-trail');renderer.setUniform('counter','step',[2,2,2,2]);check('numeric-input-keeps-both-histories',close(await renderer.readBuffer('user-history-read-counter'),repeated([3,3,3,3],8))&&close(await renderer.readBuffer('user-history-read-trail'),viewBefore,0)&&renderer.authoring.histories.every(h=>h.generation===1));await renderer.draw(frame);check('numeric-input-shared-progress',close(await renderer.readBuffer('user-buffer-counter'),repeated([5,5,5,5],8)));
    const count=report.ownedResources,revision=report.revision,old=await renderer.readBuffer('user-history-read-counter');
    const badUrl=new URL('invalid-geometry/authoring.manifest.json',document.baseURI),bad=await loadAuthoringManifest(badUrl);await expectReject('invalid-geometry-rollback',()=>renderer.apply(bad,badUrl,frame),'WEBGPU_AUTHORING_GPU_INVALID');
    check('invalid-keeps-owner-revision-history',revision===report.revision&&count===report.ownedResources&&close(old,await renderer.readBuffer('user-history-read-counter'),0));
    await expectReject('null-manifest-cleanup',()=>renderer.apply(null,manifestUrl,frame),'WEBGPU_AUTHORING_MANIFEST');check('failed-init-lock-released',!renderer.preparing&&!renderer.applying&&count===report.ownedResources);
    const mutated=structuredClone(manifest);mutated.geometryPrepassIds.push('blend');await expectReject('metadata-mutation-rejected',()=>renderer.apply(mutated,manifestUrl,frame),'WEBGPU_AUTHORING_METADATA_HASH');
    const changed=structuredClone(manifest);changed.plan.passes[0].uniforms.step=[9,9,9,9];await expectReject('plan-mutation-rejected',()=>renderer.apply(changed,manifestUrl,frame),'WEBGPU_AUTHORING_PLAN_HASH');
    await expectReject('f32-overflow-rejected',()=>renderer.setUniform('counter','time',[1e100]),'WEBGPU_AUTHORING_UNIFORM');await renderer.draw(frame);check('old-plan-still-progresses',close(await renderer.readBuffer('user-buffer-counter'),repeated([7,7,7,7],8)));
    const pending=renderer.apply(manifest,manifestUrl,frame);await expectReject('overlapping-apply-rejected',()=>renderer.apply(manifest,manifestUrl,frame),'WEBGPU_AUTHORING_BUSY');await pending;
    const packedUrl=new URL('packed/authoring.manifest.json',document.baseURI),packed=await loadAuthoringManifest(packedUrl);await renderer.apply(packed,packedUrl,frame);await renderer.draw(frame);
    const n=Math.ceil(w/2)*Math.ceil(h/2);check('packed-r32-copy-relative-npot',close(await renderer.readBuffer('user-buffer-receipt'),repeated([11],n),0));check('packed-sample-rgba',close(await renderer.readBuffer('user-buffer-sample'),repeated([11,0,0,0],n),0));check('compute-pair-first',close(await renderer.readBuffer('user-buffer-first'),repeated([1,1,1,1],4),0));check('compute-pair-second',close(await renderer.readBuffer('user-buffer-second'),repeated([2,2,2,2],4),0));await expectReject('transient-diagnostic-read-rejected',()=>renderer.readBuffer('user-buffer-copy'),'WEBGPU_AUTHORING_TRANSIENT_READ');
    await renderer.apply(manifest,manifestUrl,frame);const sizeCount=report.ownedResources;await renderer.resizeTo(101,69,frame);check('resize-cold-fixed-and-relative',close(await renderer.readBuffer('user-buffer-counter'),repeated([1,1,1,1],8))&&(await renderer.readBuffer('user-history-read-trail')).length===101*69*4&&report.ownedResources===sizeCount);
    renderer.setUniform('counter','step',[0,0,0,0]);await renderer.measure(frame);check('normal-pixel-readbacks-zero',report.normalPixelReadbacks===0);check('uncaptured-errors-zero',report.errors.length===0,report.errors);report.liveOwnedResources=report.ownedResources;report.liveLogicalGpuBytes=report.logicalGpuBytes;
    await renderer.dispose();await renderer.dispose();check('dispose-and-repeat-zero',report.ownedResources===0&&report.logicalGpuBytes===0&&report.resourcesAfterDispose===0);
    report.status='passed';status.textContent='WebGPU検証が完了しました。';
  }catch(error){report.status='failed';report.failure=String(error.stack||error);status.textContent=report.failure;try{await renderer.dispose();}catch(e){report.cleanupFailure=String(e);}}
  return report;
}};
async function verifyLargeGuard(){
  if(report.status!=='ready')return;report.status='verifying';step.disabled=true;reset.disabled=true;
  try{
    check('small-geometry-after-2d-guard',close(await renderer.readBuffer('user-buffer-counter'),repeated([2,2,2,2],8))&&close(await renderer.readBuffer('user-buffer-vertices'),await renderer.readBuffer('user-buffer-vertex-source'),0));
    renderer.setUniform('counter','step',[0,0,0,0]);await renderer.measure(frame);report.smallTimingSize=[renderer.width,renderer.height];
    const largeUrl=new URL('large-guard/authoring.manifest.json',document.baseURI),large=await loadAuthoringManifest(largeUrl);await renderer.apply(large,largeUrl,frame,[1920,1080]);await renderer.draw(frame);check('1080p-finite-guard-dispatch',renderer.width===1920&&renderer.height===1080&&report.errors.length===0,{floatCount:1920*1080*4,workgroups:Math.ceil(1920*1080*4/64),deviceDimensionLimit:renderer.device.limits.maxComputeWorkgroupsPerDimension});
    const revision=report.revision,count=report.ownedResources;const badUrl=new URL('large-guard-invalid/authoring.manifest.json',document.baseURI),bad=await loadAuthoringManifest(badUrl);await expectReject('1080p-last-corner-nan-rejected',()=>renderer.apply(bad,badUrl,frame),'WEBGPU_AUTHORING_GPU_INVALID');check('large-failure-keeps-owner',report.revision===revision&&report.ownedResources===count);await renderer.draw(frame);check('large-old-plan-still-draws',report.errors.length===0&&report.normalPixelReadbacks===0);
    report.liveLogicalGpuBytes=report.logicalGpuBytes;await renderer.dispose();check('large-resources-zero',report.ownedResources===0&&report.logicalGpuBytes===0);report.status='passed';status.textContent='1080pのGPU検証が完了しました。';
  }catch(error){report.status='failed';report.failure=String(error.stack||error);status.textContent=report.failure;try{await renderer.dispose();}catch(e){report.cleanupFailure=String(e);}}
}
verifyButton.onclick=async()=>{verifyButton.disabled=true;if(scene.schemaVersion===4){
  report.status='verifying';step.disabled=true;reset.disabled=true;try{await (manifest.plan.histories.length?verifyMotionHistory:verifyMotion)(renderer,scene,frame,manifest,manifestUrl,report,check,expectReject,close);report.status='passed';status.textContent='Motion・Historyの検証が完了しました。';}catch(error){report.status='failed';report.failure=String(error.stack||error);status.textContent=report.failure;try{await renderer.dispose();}catch(e){report.cleanupFailure=String(e);}}
}else if(scene.schemaVersion===3){
  report.status='verifying';step.disabled=true;reset.disabled=true;try{await verifyViewMaterial(renderer,scene,frame,manifest,manifestUrl,report,check,expectReject,close);report.status='passed';status.textContent='View・Depth・独自Materialの検証が完了しました。';}catch(error){report.status='failed';report.failure=String(error.stack||error);status.textContent=report.failure;try{await renderer.dispose();}catch(e){report.cleanupFailure=String(e);}}
}else if(new URLSearchParams(location.search).get('verify')==='scene'||(scene.schemaVersion===2&&new URLSearchParams(location.search).get('verify')!=='large-guard')){
  report.status='verifying';step.disabled=true;reset.disabled=true;
  try{await verifyScene(renderer,scene,frame,manifest,manifestUrl,report,check,expectReject,close);report.status='passed';status.textContent='Scene・Material・Textureの検証が完了しました。';}
  catch(error){report.status='failed';report.failure=String(error.stack||error);status.textContent=report.failure;try{await renderer.dispose();}catch(e){report.cleanupFailure=String(e);}}
}else if(new URLSearchParams(location.search).get('verify')==='large-guard')await verifyLargeGuard();else await globalThis.engine.verify();showReport();};
