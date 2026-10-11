import {loadAuthoringManifest} from './webgpu-authoring.mjs';

const clone=x=>structuredClone(x),same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const viewId='user-history-read-motion-view',counterId='user-history-read-motion-counter';
const packedId='user-buffer-motion-history-packed',sampledId='user-buffer-motion-history-sampled',resolvedId='user-buffer-motion-history-resolved';
const resolvePass='motion-history-resolve',counterPass='motion-history-counter',initial=[.1,.2,.3,.4];
const multiply=(a,b)=>Array.from({length:16},(_,i)=>{const r=i>>2,c=i%4;return [0,1,2,3].reduce((s,k)=>s+a[r*4+k]*b[k*4+c],0);});
const translation=(x,y,z)=>[1,0,0,0,0,1,0,0,0,0,1,0,x,y,z,1];

/** New integration checks only; the independent rigid-motion/camera suite has its own frozen receipt. */
export async function verifyMotionHistory(renderer,envelope,frame,manifest,url,report,check,reject,close){
  check('packet4-motion-view-and-shared-state',envelope.schemaVersion===4&&manifest.plan.histories.length===2
    &&manifest.plan.histories.some(h=>h.id==='motion-view'&&h.resetScope==='View')
    &&manifest.plan.histories.some(h=>h.id==='motion-counter'&&h.resetScope==='Shared'));
  const receipts=()=>renderer.inspectHistory(),receipt=id=>receipts().find(h=>h.id===id);
  let previous=null,clock=0,step=1,count=3;
  async function oracle(label,reset=false,expectedMotion=true,requireShift=false){
    const hdr=await renderer.readBuffer('extracted'),packed=await renderer.readBuffer(packedId),sampled=await renderer.readBuffer(sampledId),resolved=await renderer.readBuffer(resolvedId),history=await renderer.readBuffer(viewId);
    let samplingError=0,resolveError=0,validPixels=0,shiftedPixels=0;
    for(let y=0;y<renderer.height;y++)for(let x=0;x<renderer.width;x++){
      const k=(y*renderer.width+x)*4,valid=packed[k+3]===1;
      if(valid){validPixels++;if(Math.abs(packed[k]-(x+.5)/renderer.width)+Math.abs(packed[k+1]-(y+.5)/renderer.height)>1e-5)shiftedPixels++;}
      const px=Math.min(renderer.width-1,Math.max(0,Math.floor(packed[k]*renderer.width))),py=Math.min(renderer.height-1,Math.max(0,Math.floor(packed[k+1]*renderer.height))),j=(py*renderer.width+px)*4;
      for(let c=0;c<4;c++){
        const old=reset||!previous?initial[c]:previous[j+c],current=hdr[k+c]+(c===0?clock*.05:0),want=valid?.25*current+.75*old:current;
        samplingError=Math.max(samplingError,Math.abs(sampled[k+c]-old));resolveError=Math.max(resolveError,Math.abs(resolved[k+c]-want));
      }
    }
    check('history-nearest-and-temporal-consumer-'+label,samplingError<.0002&&resolveError<.0002&&close(history,resolved,0)
      &&renderer.inspectMotion().valid===expectedMotion&&(expectedMotion?validPixels>100:validPixels===0)&&(!requireShift||shiftedPixels>100),{samplingError,resolveError,validPixels,shiftedPixels,size:[renderer.width,renderer.height]});
    check('shared-counter-'+label,close(await renderer.readBuffer(counterId),[count,0,0,0],0)&&close(await renderer.readBuffer('user-buffer-motion-history-counter'),[count,0,0,0],0));
    previous=history;
  }
  async function draw(current,label,{full=false,view=false,valid=true,shift=false}={}){
    await renderer.draw(current);count=(full?3:count)+step;await oracle(label,full||view,valid,shift);
  }
  renderer.resetHistory();await draw(frame,'cold',{full:true,valid:false});
  await draw(frame,'same-tick');
  const beforeClock=receipts();clock=1;renderer.setUniform(resolvePass,'clock',[clock]);await draw(frame,'clock');
  check('clock-keeps-both-generations',receipts().every((h,i)=>h.generation===beforeClock[i].generation));
  const moved=clone(frame);moved.uniform.splice(0,16,...multiply(frame.uniform.slice(0,16),translation(.06,-.025,0)));
  moved.instances[1].values.splice(0,16,...multiply(frame.instances[1].values.slice(0,16),translation(-.08,.025,0)));moved.motion.binding.tick=1;
  await draw(moved,'camera-object-reprojection',{shift:true});
  const beforeInput=receipts();step=2;renderer.setUniform(counterPass,'step',[step]);await draw(moved,'numeric-input');
  check('numeric-input-keeps-view-and-shared-generations',receipts().every((h,i)=>h.generation===beforeInput[i].generation));
  const cut=clone(moved);cut.motion.resetReason='camera-cut';const beforeCut=receipts();await draw(cut,'cut',{view:true,valid:false});
  check('cut-resets-only-view',receipt('motion-view').generation===beforeCut.find(h=>h.id==='motion-view').generation+1
    &&receipt('motion-view').frames===1&&receipt('motion-counter').generation===beforeCut.find(h=>h.id==='motion-counter').generation);
  cut.motion.resetReason=null;await draw(cut,'after-cut');
  const appearance=clone(cut);appearance.uniform[35]=1.1;const sharedGeneration=receipt('motion-counter').generation;
  await draw(appearance,'appearance',{view:true,valid:false});check('appearance-keeps-shared-state',receipt('motion-counter').generation===sharedGeneration);
  await draw(appearance,'after-appearance');
  const projection=clone(appearance);projection.uniform[39]=0;await draw(projection,'projection-mode',{view:true,valid:false});
  await draw(projection,'after-projection');

  // Reads must remain sequential because each diagnostic read owns a temporary GPU mapping.
  async function saved(){const tensors=[];for(const id of [viewId,counterId,packedId,sampledId,resolvedId,'extracted'])tensors.push([id,Array.from(await renderer.readBuffer(id))]);return{motion:renderer.inspectMotion(),history:receipts(),revision:report.revision,resources:report.ownedResources,tensors,depth:Array.from(await renderer.readSceneDepth())};}
  const beforeFailure=await saved(),failed=clone(projection);failed.motion.resetReason='camera-cut';failed.uniform[12]+=.2;
  renderer.setUniform(resolvePass,'rejectFrame',[1]);await reject('cut-post-nan-rejected',()=>renderer.draw(failed),'WEBGPU_AUTHORING_GPU_INVALID');
  check('failed-cut-keeps-front-generation-camera-depth',same(beforeFailure,await saved()));
  renderer.setUniform(resolvePass,'rejectFrame',[0]);await draw(projection,'failed-cut-recovery');
  const beforePending=await saved();renderer.resetHistory('manual-full');renderer.setUniform(resolvePass,'rejectFrame',[1]);
  await reject('pending-full-reset-nan-rejected',()=>renderer.draw(projection),'WEBGPU_AUTHORING_GPU_INVALID');
  check('failed-manual-reset-keeps-accepted-state',same(beforePending,await saved()));
  renderer.setUniform(resolvePass,'rejectFrame',[0]);await draw(projection,'pending-full-retry',{full:true,valid:false});
  check('full-reset-request-consumed-on-success',renderer.inspectMotion().resetReason==='manual-full'&&receipts().every(h=>h.frames===1));
  await draw(projection,'after-full');
  for(const reason of ['cold','none']){
    renderer.resetHistory(reason);await draw(projection,'explicit-'+reason,{full:true,valid:false});
    check('explicit-'+reason+'-is-not-a-synthetic-no-reset',receipts().every(h=>h.frames===1));await draw(projection,'after-explicit-'+reason);
  }
  const beforeNamedView=receipt('motion-counter').generation;renderer.resetViewHistory('run-change');
  await draw(projection,'named-view-request',{view:true,valid:false});
  check('view-request-reason-does-not-reset-shared',receipt('motion-counter').generation===beforeNamedView);await draw(projection,'after-named-view');
  const epoch=clone(projection);epoch.motion.binding.simEpoch++;epoch.motion.resetReason='camera-cut';
  const beforeEpoch=receipts();renderer.resetViewHistory('view-request');await draw(epoch,'epoch-overrides-cut',{full:true,valid:false});
  check('epoch-resets-both-with-identity-reason',renderer.inspectMotion().resetReason==='simulation-discontinuity'
    &&receipts().every((h,i)=>h.generation===beforeEpoch[i].generation+1&&h.frames===1));
  epoch.motion.resetReason=null;await draw(epoch,'after-epoch');
  const rewind=clone(epoch);rewind.motion.binding.tick=0;await draw(rewind,'rewind',{full:true,valid:false});
  await draw(rewind,'after-rewind');
  for(const [field,value] of [['runId','motion-history-other-run'],['renderEpoch',2],['buildHash','a'.repeat(64)],['assetHash','b'.repeat(64)]]){
    rewind.motion.binding[field]=value;await draw(rewind,field,{full:true,valid:false});await draw(rewind,'after-'+field);
  }
  const beforeViewRequest=await saved();renderer.resetViewHistory();check('manual-view-request-is-deferred',same(beforeViewRequest,await saved()));
  await draw(rewind,'manual-view',{view:true,valid:false});await draw(rewind,'after-manual-view');
  const beforeCandidate=await saved(),badUrl=new URL('invalid-motion-post/authoring.manifest.json',document.baseURI),bad=await loadAuthoringManifest(badUrl);
  await reject('failed-history-candidate-reclaims-owner',()=>renderer.apply(bad,badUrl,rewind),'WEBGPU_AUTHORING_GPU_INVALID');
  check('failed-candidate-keeps-history-motion-revision',same(beforeCandidate,await saved()));
  const resourceCount=report.ownedResources;await renderer.resizeTo(125,83,rewind);count=4;step=1;clock=0;previous=null;
  await oracle('resize-cold',true,false);check('resize-cold-scope-and-reclamation',receipts().every(h=>h.generation===1&&h.frames===1)&&resourceCount===report.ownedResources);
  await draw(rewind,'resize-success');
  await renderer.measure(rewind);check('normal-image-readbacks-zero',report.normalPixelReadbacks===0);check('uncaptured-gpu-errors-zero',report.errors.length===0,report.errors);
  report.liveOwnedResources=report.ownedResources;report.liveLogicalGpuBytes=report.logicalGpuBytes;report.acceptedHistories=receipts();
  await renderer.dispose();await renderer.dispose();check('history-motion-all-resources-reclaimed',report.ownedResources===0&&report.logicalGpuBytes===0&&report.resourcesAfterDispose===0);
}
