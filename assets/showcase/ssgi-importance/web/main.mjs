import {WasmGameHost,BrowserHostInput,BrowserHostAudio} from './game-host.mjs';
import {HostLabRenderer} from './gpu-scene.mjs';
const canvas=document.querySelector('canvas'),status=document.querySelector('#status'),hud=document.querySelector('#hud'),notice=document.querySelector('#notice');
const report={status:'loading',runtime:'NativeAOT-LLVM / browser-wasm',errors:[],checks:[],captures:[],trusted:{keys:0,pointers:0},focusStops:0};
let host,input,audio,renderer,module,observer,closing,paused=false,dead=false,testing=false,lastTime=0,lastState;
const now=()=>lastTime=Math.max(lastTime,Math.floor(performance.now()*1000));
const refresh=()=>{report.state=lastState;document.querySelector('#report').textContent=JSON.stringify({...report,audio:audio?.inspect(),lightLod:renderer?.report.lightLod,gpu:renderer?{frames:renderer.frames,readbacks:renderer.readbacks,errors:renderer.errors}:null},null,2);};
function fail(e){if(dead)return;report.status='failed';report.errors.push(String(e.message??e));report.failureStack=e.stack;report.gpuFailure=renderer?.report;status.textContent='停止: '+report.errors.at(-1);void closeResources();refresh();}
async function closeResources(){
  if(closing)return closing;dead=true;
  closing=(async()=>{
    const errors=[];
    for(const close of [()=>input?.dispose(),()=>observer?.disconnect(),()=>audio?.dispose(),()=>host?.dispose(),()=>renderer?.dispose()])try{await close();}catch(e){errors.push(String(e.message??e));}
    report.disposed=errors.length===0;report.cleanupErrors=errors;
    for(const button of document.querySelectorAll('button'))if(button.id!=='restart')button.disabled=true;
    refresh();
  })();return closing;
}
async function show(state){lastState=state;await renderer.draw(lastState);hud.textContent=`Tick ${lastState.tick}  /  発射 ${lastState.shots}  /  固定更新 ${lastState.updates}  /  描画 ${renderer.frames}  /  ${lastState.paused?'停止':'操作中'}  /  音声 ${audio.inspect().state}`;return lastState;}
async function step(timestamp=now(),active){lastTime=Math.max(lastTime,timestamp);const state=host.advance(input.take(timestamp,paused,active));audio.pump(!state.paused);return await show(state);}
function cancelled(){if(dead||testing||!host)return;report.focusStops++;step(now(),false).catch(fail);audio.stop();}
function gesture(){audio?.unlock().catch(fail);}
const evidence=async(data)=>{
  const response=await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
  if(!response.ok)throw new Error('Evidence: HTTP '+response.status);
};
async function capture(label){renderer.temporal=null;await renderer.draw(host.state());const png=await renderer.capture();await evidence({kind:'capture',label,png,state:{...host.state(),lightLod:renderer.report.lightLod}});report.captures.push(label);}
document.querySelector('#temporal').onclick=()=>{if(!renderer||dead||testing)return;renderer.temporalEnabled=!renderer.temporalEnabled;renderer.temporal=null;document.querySelector('#temporal').textContent=renderer.temporalEnabled?'蓄積 ON':'蓄積 OFF';renderer.draw().catch(fail);};
document.querySelector('#sampling').onclick=()=>{if(!renderer||dead||testing)return;renderer.importanceEnabled=!renderer.importanceEnabled;renderer.temporal=null;document.querySelector('#sampling').textContent=renderer.importanceEnabled?'重点サンプル ON':'重点サンプル OFF';renderer.draw().catch(fail);};
document.querySelector('#offscreen').onclick=()=>{if(!renderer||dead||testing)return;renderer.offscreenEnabled=!renderer.offscreenEnabled;renderer.temporal=null;document.querySelector('#offscreen').textContent=renderer.offscreenEnabled?'画面外補完 ON':'画面外補完 OFF';renderer.draw().catch(fail);};
function event(type,properties){canvas.dispatchEvent(type.startsWith('key')?new KeyboardEvent(type,{bubbles:true,cancelable:true,...properties}):new PointerEvent(type,{bubbles:true,cancelable:true,pointerId:1,pointerType:'mouse',clientX:600,clientY:350,...properties}));}
let crossfadeMode=1;
function setCrossfadeMode(value){if(module._host_crossfade_mode(value)!==1)throw new Error('LOD_MODE');crossfadeMode=value;}
function fadeTime(value){if(module._host_crossfade_time(value)!==1)throw new Error('LOD_CLOCK');}
function lodSave(){const p=crossfadeMode?module._host_crossfade_save():module._host_lod_save();if(!p)throw new Error('LOD_SAVE');return module.UTF8ToString(p);}
function lodRestore(value){const bytes=new TextEncoder().encode(value),p=module._host_alloc(bytes.length);if(!p)throw new Error('LOD_ALLOC');try{module.HEAPU8.set(bytes,p);if((crossfadeMode?module._host_crossfade_restore(p,bytes.length):module._host_lod_restore(p,bytes.length))!==1)throw new Error(module.UTF8ToString(module._host_error()));}finally{module._host_free(p);}}
async function verify(){
  if(testing||dead)return;testing=true;audio.stop();report.checks=[];report.captures=[];
  const check=(ok,label)=>{if(!ok)throw new Error('VERIFY: '+label);report.checks.push(label);};
  try{
    await renderer.pending;const p=module._host_verify();check(!!p,'compiled C# verification');let portable;try{portable=JSON.parse(module.UTF8ToString(p));}finally{module._host_free(p);}report.portableChecks=portable.checks.length;
    host.dispose();host=new WasmGameHost(module);setCrossfadeMode(0);renderer.setLightBasis(renderer.lightBasis);input.cancel();canvas.focus();paused=false;let t=0;
    const pump=async(increment=0,active=true)=>{t+=increment;lastState=host.advance(input.take(t,paused,active));await renderer.draw(lastState);audio.pump(!lastState.paused);return lastState;};
    await pump();event('keydown',{code:'Space'});await pump(1000);event('keyup',{code:'Space'});await pump(1000);
    check(host.state().shots===0,'DOM press retained across zero-step frames');await pump(48000);
    check(host.state().shots===1&&host.state().tick===3,'DOM edge consumed once in catchup');
    event('pointerdown',{button:0});event('pointerup',{button:0});await pump(15625);check(host.state().pointerDowns===1,'ordered DOM pointer down/up');
    event('keydown',{code:'KeyD'});await pump(15625);const position=host.state().positionRaw,tick=host.state().tick;
    canvas.blur();await pump(100000,false);await pump(500000,false);check(host.state().tick===tick,'blur stops updates and clears controls');
    canvas.focus();await pump(100000);await pump(15625);check(host.state().positionRaw===position,'focus resume has no stuck key');
    paused=true;const stopped=host.state().tick;await pump(100000);await pump(500000);check(host.state().tick===stopped,'pause discards elapsed time');paused=false;await pump(100000);await pump(15625);check(host.state().tick===stopped+1,'resume rebases integer clock');
    const key='LLMGameEngine.HostLab.selftest.'+Date.now(),saved=host.save();try{localStorage.setItem(key,saved);await pump(100000);host.restore(localStorage.getItem(key),t);check(host.save()===saved,'localStorage checkpoint read and restore');}finally{localStorage.removeItem(key);}
    const before=host.save();let rejected=false;try{host.restore('AAAA',t);}catch{rejected=true;}check(rejected&&host.save()===before,'invalid checkpoint retains accepted state');
    host.view(0);await capture('near');await renderer.verifyHiZ(check);report.hiZQuality=renderer.report.hiZQuality;report.traversalStatistics=renderer.report.traversalStatistics;await renderer.verifyGi(check);report.ssgi=renderer.report.ssgi;await renderer.verifyTemporal(check);report.temporalQuality=renderer.report.temporalQuality;await renderer.verifyMotion(check);report.motionQuality=renderer.report.motionQuality;await renderer.verifyOffscreen(check);report.offscreenQuality=renderer.report.offscreenQuality;report.offscreenPerformance=renderer.report.offscreenPerformance;await renderer.verifyImportance(check);report.importanceQuality=renderer.report.importanceQuality;await evidence({kind:"capture",label:"near",png:renderer.report.temporalColdPng,temporalStage:"cold"});await evidence({kind:"capture",label:"restored",png:renderer.report.temporalWarmPng,temporalStage:"warm"});delete renderer.report.temporalColdPng;delete renderer.report.temporalWarmPng;const nearMesh=renderer.report.lightLod.meshes.find(i=>i.objectId===2).meshId;report.lodPath=[];
    for(let i=0;i<=20;i++){const f=i/20;if(module._host_restore_view(6+10*f,4+6*f,8+16*f,-.55,-.3)!==1)throw new Error('LOD_PATH_VIEW');await renderer.draw();report.lodPath.push({eye:host.state().eye,mesh:renderer.report.lightLod.meshes.find(i=>i.objectId===2).meshId});if(i===10)await capture('middle');}
    host.view(1);await capture('far');const farMesh=renderer.report.lightLod.meshes.find(i=>i.objectId===2).meshId,lowPixels=await renderer.capture();
    check(nearMesh==='sphere'&&farMesh==='sphere-low'&&new Set(report.lodPath.map(p=>p.mesh)).size===3,'continuous actual camera path selects all three C# mesh levels');
    module._host_light_lod_mode(1,1);await capture('far-detail');const detailPixels=await renderer.capture();module._host_light_lod_mode(1,0);await renderer.draw();
    check(detailPixels!==lowPixels&&await renderer.capture()===lowPixels,'actual far LOD topology changes pixels and returns without GPU generation replacement');
    const lodView=async z=>{if(module._host_restore_view(0,1,z,0,0)!==1)throw new Error('LOD_VIEW');await renderer.draw();return renderer.report.lightLod.meshes.find(i=>i.objectId===2).meshId;};
    await lodView(1);await lodView(15);await capture('lod-near-history');const highPixels=await renderer.capture(),highState=lodSave(),generation=renderer.generation,owned=renderer.report.ownedResources;report.lodJitter=[];
    for(let i=0;i<40;i++)report.lodJitter.push({distance:i%2?14.9:15.1,mesh:await lodView(i%2?14.9:15.1)});
    check(report.lodJitter.every(p=>p.mesh==='sphere'),'forty actual WebGPU camera oscillations retain near topology');
    await lodView(16);await lodView(15);await capture('lod-far-history');const mediumPixels=await renderer.capture(),middleState=lodSave();
    check(mediumPixels!==highPixels&&renderer.report.lightLod.meshes.find(i=>i.objectId===2).meshId==='sphere-medium','identical camera displays different topology according to approach direction');
    lodRestore(highState);await renderer.draw();await capture('lod-restored');check(await renderer.capture()===highPixels,'saved LOD history restores exact GPU pixels inside band');
    const heldGiHistory=JSON.stringify(renderer.renderer.inspectHistory());let badLod=false;try{lodRestore('AAAA');}catch{badLod=true;}check(badLod&&lodSave()===highState&&JSON.stringify(renderer.renderer.inspectHistory())===heldGiHistory&&await renderer.capture()===highPixels,'invalid LOD checkpoint retains history and exact pixels');
    lodRestore(middleState);await renderer.draw();check(await renderer.capture()===mediumPixels&&renderer.generation===generation&&renderer.report.ownedResources===owned,'middle history restores exact pixels without creating GPU resources');
    setCrossfadeMode(1);fadeTime(0);await lodView(1);await lodView(15);await capture('cf-high');const cfHigh=await renderer.capture(),cfGeneration=renderer.generation,cfResources=renderer.report.ownedResources;report.crossfade={weights:[]};
    await lodView(16);await lodView(15);await capture('cf-0');check(await renderer.capture()===cfHigh,'crossfade starts at exact high endpoint at unchanged camera');
    let cfSaved,cfMiddle;const cfImages=[];
    for(const [clock,label,weight] of [[62500,'cf-25',.25],[125000,'cf-50',.5],[187500,'cf-75',.75],[250000,'cf-100',1]]){fadeTime(clock);await renderer.draw();const mesh=renderer.report.lightLod.meshes.find(i=>i.objectId===2);report.crossfade.weights.push(mesh.crossfade?.weight??1);check((mesh.crossfade?.weight??1)===weight,'compiled C# crossfade weight '+weight);await capture(label);const pixels=await renderer.capture();cfImages.push(pixels);if(weight===.5){cfSaved=lodSave();cfMiddle=pixels;}}
    check(new Set([cfHigh,...cfImages]).size===5,'five real WebGPU transition stages have distinct displayed pixels');
    lodRestore(cfSaved);await renderer.draw();await capture('cf-restored');check(await renderer.capture()===cfMiddle,'mid-transition checkpoint restores exact GPU pixels after clock rebase');
    const heldFade=lodSave();let fadeRejected=false;try{lodRestore('AAAA');}catch{fadeRejected=true;}await renderer.draw();await capture('cf-rejected');check(fadeRejected&&lodSave()===heldFade&&await renderer.capture()===cfMiddle,'bad transition checkpoint preserves elapsed time and accepted image');
    await lodView(13.9);await lodView(15);await capture('cf-reversed');check(await renderer.capture()===cfMiddle,'mid-transition reversal preserves exact coverage pattern and caster tie break');
    fadeTime(375000);await renderer.draw();await capture('cf-return');check(await renderer.capture()===cfHigh,'reverse completion returns exact high endpoint');
    const badFade=renderer.frame();badFade.instances.find(i=>i.objectId===2).crossfade={previousMeshId:'missing',weight:.5,targetUsesLowerMask:true};let frameRejected=false;try{await renderer.renderer.drawUpdate(badFade);}catch{frameRejected=true;}check(frameRejected&&await renderer.capture()===cfHigh&&renderer.generation===cfGeneration&&renderer.report.ownedResources===cfResources,'invalid transition frame is refused with exact image and GPU owners retained');
    report.crossfade.inputPath=[];const inputYaw=host.state().yaw;event('pointerdown',{button:2});event('pointermove',{button:2,buttons:2,movementX:10,movementY:0});event('keydown',{code:'KeyS'});
    for(let i=0;i<36;i++){await pump(15625);const lod=renderer.report.lightLod.meshes.find(i=>i.objectId===2);report.crossfade.inputPath.push({eye:host.state().eye,mesh:lod.meshId,weight:lod.crossfade?.weight??null});}
    event('keyup',{code:'KeyS'});event('pointerup',{button:2});await pump(15625);
    check(host.state().yaw!==inputYaw&&report.crossfade.inputPath.some(p=>p.weight>0&&p.weight<1)&&report.crossfade.inputPath.at(-1).mesh==='sphere-medium','DOM mouse rotation and backward movement cross the actual LOD boundary through intermediate frames');
    host.view(0);module._host_light_lod_mode(0,0);await capture('lights-off');const dark=await renderer.capture();module._host_light_lod_mode(1,0);await capture('lights-on');const lit=await renderer.capture();
    check(dark!==lit,'SceneGraph point and spot lights change actual pixels');
    const badLights=structuredClone(renderer.text('_host_scene_lights'));badLights.lights.find(l=>l.id==='sun').direction=[0,1,0];let lightRejected=false;
    try{await renderer.renderer.drawUpdate(renderer.frame(),[],true,[],[{passId:'lighting',lighting:badLights}]);}catch{lightRejected=true;}
    check(lightRejected&&await renderer.capture()===lit,'invalid shadow light update keeps accepted GPU values and pixels');await capture('lights-rejected');
    const eye=host.state().eye.slice(),yaw=host.state().yaw;
    event('pointerdown',{button:2});event('pointermove',{button:2,buttons:2,movementX:75,movementY:-8});await pump(15625);event('pointerup',{button:2});
    event('keydown',{code:'KeyW'});for(let i=0;i<8;i++)await pump(15625);event('keyup',{code:'KeyW'});await pump(15625);
    check(host.state().yaw!==yaw&&host.state().eye.some((x,i)=>Math.abs(x-eye[i])>.01),'mouse rotation and WASD camera movement');await capture('mouse-move');
    event('keydown',{code:'Space'});await pump(15625);event('keyup',{code:'Space'});await pump(15625);await audio.unlock();audio.pump(true);
    check(audio.inspect().state==='running'&&audio.nonzero>0,'Web Audio running with nonzero C# mixer PCM');
    check(renderer.errors.length===0,'actual WebGPU draws without validation errors');
    const scenePointer=module._host_scene_verify();check(!!scenePointer,'compiled C# Scene verification');const sceneProof=JSON.parse(module.UTF8ToString(scenePointer));check(sceneProof.status==='passed'&&sceneProof.checks.length===156,'156 public SSGI Light LOD surface checks');
    const acceptedFrame=renderer.text('_host_scene_frame',canvas.width,canvas.height),beforeFrames=renderer.frames;acceptedFrame.uniform[0]=NaN;let refused=false;try{await renderer.renderer.drawUpdate(acceptedFrame);}catch{refused=true;}check(refused&&renderer.frames===beforeFrames,'invalid Scene frame refused before GPU submission');
    host.view(0);await renderer.draw();await capture('shadow-on');const shadedImage=await renderer.capture();const shadowOn=await renderer.renderer.readShadow('sun-map');check(shadowOn.some(x=>x<.99),'actual GPU shadow depth contains casters');module._host_surface_mode(0,1);await renderer.draw();const shadowOff=await renderer.renderer.readShadow('sun-map');check(shadowOff.every(x=>x===1),'shadow toggle clears actual GPU map');await capture('no-shadow');check(await renderer.capture()!==shadedImage,'actual shadow changes displayed pixels');module._host_surface_mode(1,1);await renderer.draw();const polishedImage=await renderer.capture();module._host_surface_mode(1,0);await renderer.draw();await capture('matte');check(await renderer.capture()!==polishedImage,'roughness and metallic change displayed pixels');module._host_surface_mode(1,1);await renderer.draw();report.shadow={...renderer.renderer.inspectShadows()[0],writtenPixels:shadowOn.filter(x=>x<.99).length,minimum:shadowOn.reduce((a,b)=>Math.min(a,b),1),diagnosticBytes:renderer.report.diagnosticShadowReadbackBytes};const objectIds=await renderer.inspectObjectIds();check([1,2,3,4].every(id=>objectIds[id]>0),'actual GPU ObjectId plane matches four C# instances');
    report.scene={checks:sceneProof.checks,objectIds,diagnosticIdReadbacks:renderer.report.diagnosticIdReadbacks,guardReadbackBytes:renderer.report.normalGuardReadbackBytes,meshes:renderer.renderer.sceneAssets.meshes.length,materials:renderer.renderer.sceneAssets.materials.size,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes,peakLogicalGpuBytes:renderer.report.peakLogicalGpuBytes};
    report.gpuTiming=renderer.report.offscreenPerformance.adaptive;
    report.status='passed';report.state=host.state();status.textContent='動作検証 passed';notice.textContent='入力・固定更新・保存復元・近遠・視点移動・音声の検証を完了しました。';
    await evidence({kind:'report',label:'browser-selftest',report:{...report,audio:audio.inspect(),gpu:{frames:renderer.frames,errors:renderer.errors,readbacks:renderer.readbacks},portable}});
    // Rebase the example after the explicit self-test clock; live wall time starts fresh.
    host.restore(host.save(),now());canvas.focus();
  }catch(e){report.status='failed';report.errors.push(String(e.message??e));status.textContent='検証失敗: '+report.errors.at(-1);await evidence({kind:'report',label:'browser-failure',report}).catch(()=>{});}
  finally{testing=false;refresh();}
}
async function main(){
  module=await globalThis.createHostLab();host=new WasmGameHost(module);renderer=new HostLabRenderer(module);await renderer.initialize(canvas);
  const restartKey='LLMGameEngine.Surface.restart.v1',savedRestart=localStorage.getItem(restartKey);
  if(savedRestart){try{const saved=JSON.parse(savedRestart);if(saved.schemaVersion!==1||!Array.isArray(saved.eye)||saved.eye.length!==3||![...saved.eye,saved.yaw,saved.pitch].every(Number.isFinite)||saved.eye.some(v=>Math.abs(v)>1000000)||Math.abs(saved.pitch)>1.3)throw new Error('RESTART_SCHEMA');host.restore(saved.checkpoint,now());if(!module._host_restore_view(...saved.eye,saved.yaw,saved.pitch))throw new Error('RESTART_VIEW');report.restartRestored={tick:host.state().tick,shots:host.state().shots,eye:host.state().eye,yaw:host.state().yaw,pitch:host.state().pitch};localStorage.removeItem(restartKey);}catch(e){report.restartError=e.message;localStorage.removeItem(restartKey);}}
  audio=new BrowserHostAudio(frames=>host.pcm(frames));input=new BrowserHostInput(canvas,{cancelled,gesture});
  canvas.addEventListener('keydown',e=>{if(e.isTrusted)report.trusted.keys++;});canvas.addEventListener('pointerdown',e=>{if(e.isTrusted)report.trusted.pointers++;});
  const resize=()=>{};
  observer=new ResizeObserver(resize);observer.observe(canvas);
  for(const mode of ['near','far'])document.querySelector('#'+mode).onclick=()=>{show(host.view(mode==='near'?0:1)).catch(fail);canvas.focus();};
  document.querySelector('#crossfade-demo').onclick=async()=>{if(testing||dead)return;testing=true;input.cancel();audio.stop();try{setCrossfadeMode(1);fadeTime(0);for(const z of [1,15,16,15]){module._host_restore_view(0,1,z,0,0);await show(host.state());}for(const time of [0,62500,125000,187500,250000]){fadeTime(time);await show(host.state());notice.textContent='LOD遷移 '+Math.round(time/2500)+'%';await new Promise(resolve=>setTimeout(resolve,350));}}catch(e){fail(e);}finally{host.restore(host.save(),now());testing=false;canvas.focus();}};
  let savedLod;
  for(const mode of ['band-near','band-far'])document.querySelector('#'+mode).onclick=async()=>{if(testing||dead)return;testing=true;try{for(const z of [mode==='band-near'?1:17,15]){if(!module._host_restore_view(0,1,z,0,0))throw new Error('LOD_VIEW');await show(host.state());}notice.textContent='同じ位置・距離15。'+(mode==='band-near'?'近景へ遷移して保持':'中景へ遷移して保持');}catch(e){fail(e);}finally{testing=false;canvas.focus();}};
  document.querySelector('#lod-save').onclick=()=>{try{savedLod=lodSave();notice.textContent='LODの選択履歴を保存しました';}catch(e){notice.textContent=e.message;}canvas.focus();};
  document.querySelector('#lod-restore').onclick=()=>{try{if(!savedLod)throw new Error('LOD状態を先に保存してください');lodRestore(savedLod);show(host.state()).catch(fail);notice.textContent='LODの選択履歴を復元しました';}catch(e){notice.textContent=e.message;}canvas.focus();};
  let shadows=1,polished=1;
  let localLights=1,detail=0;for(const mode of ['lights','detail'])document.querySelector('#'+mode).onclick=()=>{if(testing||dead)return;if(mode==='lights')localLights=1-localLights;else detail=1-detail;module._host_light_lod_mode(localLights,detail);show(host.state()).catch(fail);canvas.focus();};
  for(const mode of ['shadow','material'])document.querySelector('#'+mode).onclick=()=>{if(testing||dead)return;if(mode==='shadow')shadows=1-shadows;else polished=1-polished;module._host_surface_mode(shadows,polished);show(host.state()).catch(fail);canvas.focus();};
  document.querySelector('#pause').onclick=()=>{paused=!paused;input.cancel();step(now(),false).catch(fail);document.querySelector('#pause').textContent=paused?'再開':'一時停止';canvas.focus();};
  document.querySelector('#save').onclick=()=>{try{localStorage.setItem('LLMGameEngine.SceneDemo.v1',host.save());notice.textContent='保存しました';}catch(e){notice.textContent='保存失敗: '+e.message;}canvas.focus();};
  document.querySelector('#restore').onclick=()=>{try{const saved=localStorage.getItem('LLMGameEngine.SceneDemo.v1');if(!saved)throw new Error('保存がありません');host.restore(saved,now());input.cancel();audio.stop();paused=false;document.querySelector('#pause').textContent='一時停止';show(host.state()).catch(fail);notice.textContent='復元しました';}catch(e){notice.textContent='復元失敗: '+e.message;}canvas.focus();};
  document.querySelector('#verify').onclick=verify;
  document.querySelector('#reload').onclick=async()=>{if(testing||dead)return;testing=true;try{await renderer.reload(document.querySelector('#reload-path').value);await show(host.state());notice.textContent='描画を更新しました';}catch(e){report.lastReloadError=e.message;notice.textContent='更新失敗・旧版を継続: '+e.message;}finally{testing=false;refresh();canvas.focus();}};
  document.querySelector('#verify-reload').onclick=async()=>{
    if(testing||dead)return;testing=true;input.cancel();audio.stop();const checks=[];const check=(ok,label)=>{if(!ok)throw new Error('RELOAD_VERIFY: '+label);checks.push(label);};
    try{
      await renderer.pending;const saved=host.save(),view=JSON.stringify([host.state().eye,host.state().yaw,host.state().pitch]);await renderer.draw();const before=await renderer.capture();await capture('reload-before');
      const generation=await renderer.reload('./reloads/candidate/');await renderer.draw();check(await renderer.capture()!==before,'cooked Surface and Scene change displayed pixels');await capture('reload-after');
      check(host.save()===saved&&JSON.stringify([host.state().eye,host.state().yaw,host.state().pitch])===view,'tick checkpoint and camera preserved across render reload');
      let rejected=false;try{await renderer.reload('./reloads/invalid/');}catch{rejected=true;}check(rejected&&renderer.generation===generation,'corrupt generation rejected and accepted identity retained');await renderer.draw();await capture('reload-rejected');
      const failedBeforeBudget=renderer.report.failedCandidates??0,resourcesBeforeBudget=renderer.report.ownedResources;let budgetCode='';try{await renderer.reload('./reloads/budget/');}catch(e){budgetCode=e.message;}check(budgetCode==='RELOAD_TRANSACTION_BUDGET'&&renderer.generation===generation&&(renderer.report.failedCandidates??0)===failedBeforeBudget&&renderer.report.ownedResources===resourcesBeforeBudget,'oversized generation refused before GPU preparation with old resources intact');
      const failed=renderer.report.failedCandidates??0;rejected=false;try{await renderer.reload('./reloads/gpu-invalid/');}catch{rejected=true;}check(rejected&&renderer.generation===generation&&(renderer.report.failedCandidates??0)>failed,'invalid WGSL candidate rejected during GPU preparation');await renderer.draw();await capture('reload-gpu-rejected');
      check(host.save()===saved&&renderer.errors.length===0,'old game continues after both rejected candidates');
      await renderer.reload('./reloads/current/');await renderer.draw();check(renderer.report.reloadAccepted>=3,'accepted generations and retired resources replaced');
      check(renderer.report.peakLogicalGpuBytes<=renderer.manifest.transactionOwnedByteBudget,'accepted and candidate generations stay within unchanged GPU budget');
      report.reload={status:'passed',checks,generation,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes,peakLogicalGpuBytes:renderer.report.peakLogicalGpuBytes,failedCandidates:renderer.report.failedCandidates};
      await evidence({kind:'report',label:'browser-reload',report:{...report,audio:audio.inspect(),gpu:renderer.report}});notice.textContent='更新検証 passed';
    }catch(e){report.reload={status:'failed',checks,error:e.message};notice.textContent=e.message;await evidence({kind:'report',label:'browser-reload',report}).catch(()=>{});}
    finally{host.restore(host.save(),now());testing=false;refresh();canvas.focus();}
  };
  document.querySelector('#restart-save').onclick=async()=>{if(testing||dead)return;const state=host.state();report.restartSaved={schemaVersion:1,checkpoint:host.save(),tick:state.tick,shots:state.shots,eye:state.eye,yaw:state.yaw,pitch:state.pitch};localStorage.setItem(restartKey,JSON.stringify(report.restartSaved));await closeResources();await evidence({kind:'report',label:'browser-restart',report:{...report,audio:audio.inspect(),gpu:renderer.report}}).catch(()=>{});location.reload();};
  document.querySelector('#restart').onclick=()=>location.reload();
  document.querySelector('#dispose').onclick=async()=>{if(dead)return;await closeResources();status.textContent=report.disposed?'終了・解放済み':'終了処理でエラー';refresh();await evidence({kind:'report',label:'browser-disposed',report:{...report,audio:audio.inspect(),gpu:{disposed:renderer.dead,errors:renderer.errors,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes}}}).catch(()=>{});};
  document.querySelector('#gi').onclick=async()=>{if(testing||dead)return;renderer.giEnabled=!renderer.giEnabled;await renderer.draw();notice.textContent=renderer.giEnabled?'SSGI ON':'SSGI OFF';};
  report.status='ready';status.textContent='実WASM / WebGPU / SSGI 起動済み';
  if(new URLSearchParams(location.search).get('selfTest')==='1'){
    await verify();await closeResources();
    await evidence({kind:'report',label:'browser-disposed',report:{...report,audio:audio.inspect(),gpu:{disposed:renderer.dead,errors:renderer.errors,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes}}});return;
  }
  async function frame(){if(dead)return;if(!testing)try{await step();}catch(e){fail(e);}requestAnimationFrame(frame);}
  requestAnimationFrame(frame);setInterval(()=>{if(!dead)refresh();},1000);refresh();
}
main().catch(fail);
