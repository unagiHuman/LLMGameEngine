import {WasmGameHost,BrowserHostInput,BrowserHostAudio} from './game-host.mjs';
import {HostLabRenderer} from './gpu-scene.mjs';
const canvas=document.querySelector('canvas'),status=document.querySelector('#status'),hud=document.querySelector('#hud'),notice=document.querySelector('#notice');
const report={status:'loading',runtime:'NativeAOT-LLVM / browser-wasm',errors:[],checks:[],captures:[],trusted:{keys:0,pointers:0},focusStops:0};
let host,input,audio,renderer,module,observer,closing,paused=false,dead=false,testing=false,lastTime=0,lastState;
const now=()=>lastTime=Math.max(lastTime,Math.floor(performance.now()*1000));
const refresh=()=>{report.state=lastState;document.querySelector('#report').textContent=JSON.stringify({...report,audio:audio?.inspect(),gpu:renderer?{frames:renderer.frames,readbacks:renderer.readbacks,errors:renderer.errors}:null},null,2);};
function fail(e){if(dead)return;report.status='failed';report.errors.push(String(e.message??e));status.textContent='停止: '+report.errors.at(-1);void closeResources();refresh();}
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
function step(timestamp=now(),active){lastTime=Math.max(lastTime,timestamp);const state=host.advance(input.take(timestamp,paused,active));audio.pump(!state.paused);return show(state);}
function cancelled(){if(dead||testing||!host)return;report.focusStops++;step(now(),false);audio.stop();}
function gesture(){audio?.unlock().catch(fail);}
const evidence=async(data)=>{
  const response=await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
  if(!response.ok)throw new Error('Evidence: HTTP '+response.status);
};
async function capture(label){await renderer.draw(host.state());const png=await renderer.capture();await evidence({kind:'capture',label,png,state:host.state()});report.captures.push(label);}
function event(type,properties){canvas.dispatchEvent(type.startsWith('key')?new KeyboardEvent(type,{bubbles:true,cancelable:true,...properties}):new PointerEvent(type,{bubbles:true,cancelable:true,pointerId:1,pointerType:'mouse',clientX:600,clientY:350,...properties}));}
async function verify(){
  if(testing||dead)return;testing=true;audio.stop();report.checks=[];report.captures=[];
  const check=(ok,label)=>{if(!ok)throw new Error('VERIFY: '+label);report.checks.push(label);};const qualityFrames=[];
  try{
    await renderer.pending;const p=module._host_verify();check(!!p,'compiled C# verification');let portable;try{portable=JSON.parse(module.UTF8ToString(p));}finally{module._host_free(p);}report.portableChecks=portable.checks.length;
    host.dispose();host=new WasmGameHost(module);input.cancel();canvas.focus();paused=false;let t=0;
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
            host.view(0);await capture('near');
        const alphaFull=await renderer.capture(),idsFull=await renderer.inspectObjectIds(),depthFull=await renderer.renderer.readSceneDepth();
        check(module._host_alpha_mode(1)===1,'disable additive through compiled C#');await capture('no-additive');const noAdd=await renderer.capture();
        check(alphaFull!==noAdd,'actual additive HDR pixels');
        check(module._host_alpha_mode(2)===1,'zero coverage through compiled C#');await capture('opaque-only');const opaque=await renderer.capture(),idsOpaque=await renderer.inspectObjectIds(),depthOpaque=await renderer.renderer.readSceneDepth();
        check(opaque!==noAdd,'actual alpha blend pixels');check(JSON.stringify(idsFull)===JSON.stringify(idsOpaque),'alpha preserves opaque ObjectId plane');
        check(module._host_alpha_mode(0)===1,'restore all alpha values');await capture('restored');check(await renderer.capture()===alphaFull,'restored values preserve exact Canvas PNG');
        const acceptedHdr=await renderer.renderer.readBuffer('user-color-alpha');
        const badAlpha=renderer.text('_host_scene_frame',canvas.width,canvas.height),alphaFrames=renderer.frames;badAlpha.instances.find(i=>i.objectId===5).values[31]=NaN;let alphaRejected=false;try{await renderer.renderer.drawUpdate(badAlpha);}catch{alphaRejected=true;}await capture('rejected');const afterHdr=await renderer.renderer.readBuffer('user-color-alpha');let hdrMaximumDifference=0;for(let k=0;k<acceptedHdr.length;k++)hdrMaximumDifference=Math.max(hdrMaximumDifference,Math.abs(acceptedHdr[k]-afterHdr[k]));report.alphaRejectionDiagnostic={alphaRejected,alphaFrames,wrapperFrames:renderer.frames,backendFrames:renderer.report.frames,expectedFrames:alphaFrames+1,pngEqual:await renderer.capture()===alphaFull,hdrMaximumDifference,currentAlpha:renderer.text('_host_scene_frame',canvas.width,canvas.height).instances.filter(i=>i.objectId>=5).map(i=>({id:i.objectId,alpha:i.values[31]}))};check(alphaRejected&&renderer.frames===alphaFrames+1&&await renderer.capture()===alphaFull,'invalid alpha rejected before upload and accepted pixels retained');check(hdrMaximumDifference===0,'rejected alpha retains exact accepted linear HDR values');
        check(depthFull.length===depthOpaque.length&&depthFull.every((v,i)=>v===depthOpaque[i]),'alpha preserves actual opaque device-depth pixels');
        report.alpha={draws:renderer.report.sortedAlpha,idsFull,idsOpaque,opaqueDepthPixels:depthFull.length,opaqueDepthIdentical:true};
        check(module._host_shadow_mode(0)===1,'opaque shadow caster switch through compiled C#');await capture('no-shadow');const shadowOff=await renderer.renderer.readBuffer('user-color-alpha');
        module._host_alpha_mode(2);await renderer.draw(host.state());const opaqueShadowOff=await renderer.renderer.readBuffer('user-color-alpha');
        module._host_shadow_mode(1);await renderer.draw(host.state());const opaqueShadowOn=await renderer.renderer.readBuffer('user-color-alpha');
        let receiverPixels=0;for(let i=0;i<acceptedHdr.length;i+=4){let a=0,b=0;for(let c=0;c<3;c++){a=Math.max(a,Math.abs(acceptedHdr[i+c]-shadowOff[i+c]));b=Math.max(b,Math.abs(opaqueShadowOn[i+c]-opaqueShadowOff[i+c]));}if(a>1e-4&&b<1e-6)receiverPixels++;}
        check(receiverPixels>10,'shadow changes transparent receiver pixels above unchanged opaque background');module._host_alpha_mode(0);await capture('shadow-on');check(await renderer.capture()===alphaFull,'shadow restoration retains exact PNG');
        const changed=(a,b)=>{let count=0;for(let i=0;i<a.length;i+=4)if([0,1,2].some(c=>Math.abs(a[i+c]-b[i+c])>1e-4))count++;return count;};
        const variants={};for(const variant of ['dim','flat','no-directional','no-point','no-spot']){const packet=await(await fetch('packet-'+variant+'.json')).json();await renderer.renderer.applyScene(packet,renderer.manifest,renderer.url);await renderer.draw(host.state());variants[variant]=changed(acceptedHdr,await renderer.renderer.readBuffer('user-color-alpha'));check(variants[variant]>10,'owned alpha '+variant+' changes actual HDR pixels');}
        const beforeCandidate=await renderer.renderer.readBuffer('user-color-alpha'),beforeCandidateOwners=renderer.report.ownedResources;let gpuRefused=false;try{await renderer.renderer.applyScene(await(await fetch('packet-invalid.json')).json(),renderer.manifest,renderer.url);}catch{gpuRefused=true;}const afterCandidate=await renderer.renderer.readBuffer('user-color-alpha');check(gpuRefused&&beforeCandidate.length===afterCandidate.length&&beforeCandidate.every((v,i)=>Object.is(v,afterCandidate[i]))&&renderer.report.ownedResources===beforeCandidateOwners,'invalid bound radiance rejected on GPU and accepted HDR/owners retained');
        await renderer.reload('./reloads/current/');await renderer.draw(host.state());report.boundMaterial={transparentShadowReceiverPixels:receiverPixels,uniformPixels:variants.dim,normalTexturePixels:variants.flat,sceneLightPixels:{directional:variants['no-directional'],point:variants['no-point'],spot:variants['no-spot']},gpuCandidateRejected:gpuRefused,candidateOwnerCountHeld:true};
        {
        const own=renderer.renderer,shadow=renderer.manifest.shadows[0],maps=shadow.declaration.cascades;
        check(maps.length===3&&renderer.manifest.materialPrograms.find(m=>m.id==='alpha').shadowUniformByteCount===384,'three owned cascade maps and 384byte alpha ABI');
        const rootFrame=renderer.frame(),reference=await own.readBuffer('user-color-alpha'),ownerCount=renderer.report.ownedResources,ownerBytes=renderer.report.logicalGpuBytes,nearDepth=[],depthPixels=[];
        for(let layer=0;layer<3;layer++){const depth=await own.readShadow(shadow.id,layer),covered=depth.reduce((n,v)=>n+Number(v<1),0);check(covered>10&&depth.every(v=>Number.isFinite(v)&&v>=0&&v<=1),'refitted cascade '+layer+' actual depth');nearDepth.push(depth);depthPixels.push(covered);}
        check(rootFrame.shadow.values.cascades.length===3&&JSON.stringify(renderer.report.shadowValues.declaration)===JSON.stringify(rootFrame.shadow.values),'accepted Shadow values match compiled display-Camera refit');
        host.view(1);await renderer.draw(host.state());const farFrame=renderer.frame(),mapPixels=[];
        qualityFrames.push(structuredClone(rootFrame),structuredClone(farFrame));
        for(let layer=0;layer<3;layer++){const depth=await own.readShadow(shadow.id,layer),pixels=depth.reduce((n,v,i)=>n+Number(v!==nearDepth[layer][i]),0);check(pixels>4&&JSON.stringify(farFrame.shadow.values.cascades[layer].viewProjection)!==JSON.stringify(rootFrame.shadow.values.cascades[layer].viewProjection),'Camera translation updates actual cascade '+layer+' depth map');mapPixels.push(pixels);}
        check(renderer.report.ownedResources===ownerCount&&renderer.report.logicalGpuBytes===ownerBytes,'refit reuses GPU resources and Cooked shaders');host.view(0);await renderer.draw(host.state());
        const beforeInvalid=await own.readBuffer('user-color-alpha'),accepted=JSON.stringify(renderer.report.shadowValues),beforeFrames=renderer.frames,bad=structuredClone(rootFrame);bad.shadow.values.cascades[1].size*=2;let layoutRefused=false;try{await own.drawUpdate(bad);}catch{layoutRefused=true;}const afterInvalid=await own.readBuffer('user-color-alpha');check(layoutRefused&&renderer.frames===beforeFrames&&JSON.stringify(renderer.report.shadowValues)===accepted&&beforeInvalid.every((v,i)=>Object.is(v,afterInvalid[i])),'invalid value layout retains accepted Shadow and HDR');
        const shifted=structuredClone(rootFrame);for(const map of shifted.shadow.values.cascades)map.viewProjection[12]+=.2;await own.drawUpdate(shifted);const shiftedHdr=await own.readBuffer('user-color-alpha'),shiftedPixels=changed(reference,shiftedHdr);check(shiftedPixels>10,'frame-only projection update changes actual shadowed HDR');
        const shiftedAccepted=JSON.stringify(renderer.report.shadowValues),failedFrames=renderer.frames,invalidPacket=await(await fetch('packet-invalid.json')).json(),red=own.sceneAssets.materials.get('red').program,invalidUniform=Uint8Array.fromBase64(invalidPacket.scene.materials.find(m=>m.id==='red').program.uniformDataBase64);let gpuRejected=false;
        try{own.device.queue.writeBuffer(red.uniform,0,invalidUniform);await own.drawUpdate(rootFrame);}catch{gpuRejected=true;}finally{own.device.queue.writeBuffer(red.uniform,0,red.definition.uniformBytes);}
        const failedHdr=await own.readBuffer('user-color-alpha');check(gpuRejected&&renderer.frames===failedFrames&&JSON.stringify(renderer.report.shadowValues)===shiftedAccepted&&shiftedHdr.every((v,i)=>Object.is(v,failedHdr[i])),'GPU rejection after Shadow upload retains accepted HDR and values');
        await own.drawUpdate(rootFrame);const restored=await own.readBuffer('user-color-alpha');check(reference.every((v,i)=>Object.is(v,restored[i])),'post-rejection retry restores exact refitted HDR');
        const restoredMaps=[];for(let layer=0;layer<3;layer++){const depth=await own.readShadow(shadow.id,layer);restoredMaps.push(depth.every((v,i)=>Object.is(v,nearDepth[layer][i])));}check(restoredMaps.every(Boolean),'Camera return restores exact three depth maps');
        report.shadowFollow={mapSizes:maps.map(m=>m.size),depthPixels,mapPixels,shiftedPixels,valuesMatchDisplayCamera:true,resourcesHeld:true,gpuFailureRollback:true,restoredHdrExact:true,restoredDepthExact:true};
        }
        host.view(2);await capture('reverse');check(renderer.report.sortedAlpha.transparentObjectIds.join(',')===renderer.frame().instances.filter(i=>i.objectId>=5).map(i=>i.objectId).join(','),'actual raster consumes reversed C# transparent queue');host.view(1);await capture('far');host.view(0);
    const eye=host.state().eye.slice(),yaw=host.state().yaw;
    event('pointerdown',{button:2});event('pointermove',{button:2,buttons:2,movementX:75,movementY:-8});await pump(15625);event('pointerup',{button:2});
    event('keydown',{code:'KeyW'});for(let i=0;i<8;i++)await pump(15625);event('keyup',{code:'KeyW'});await pump(15625);
    check(host.state().yaw!==yaw&&host.state().eye.some((x,i)=>Math.abs(x-eye[i])>.01),'mouse rotation and WASD camera movement');await capture('mouse-move');check(JSON.stringify(renderer.report.shadowValues.declaration)===JSON.stringify(renderer.frame().shadow.values),'DOM mouse Camera and accepted cascade refit advance together');
    qualityFrames.push(structuredClone(renderer.frame()));report.shadowQuality=await renderer.verifyShadowQuality(qualityFrames);check(report.shadowQuality.status==='passed','receiver-plane shadow quality near far and moved: self-shadow removed, real cast shadows retained');
    event('keydown',{code:'Space'});await pump(15625);event('keyup',{code:'Space'});await pump(15625);await audio.unlock();audio.pump(true);
    check(audio.inspect().state==='running'&&audio.nonzero>0,'Web Audio running with nonzero C# mixer PCM');
    check(renderer.errors.length===0,'actual WebGPU draws without validation errors');
    const scenePointer=module._host_scene_verify();check(!!scenePointer,'compiled C# Scene verification');const sceneProof=JSON.parse(module.UTF8ToString(scenePointer));check(sceneProof.status==='passed'&&sceneProof.checks.length===76,'76 public follow Scene checks');
    const acceptedFrame=renderer.text('_host_scene_frame',canvas.width,canvas.height),beforeFrames=renderer.frames;acceptedFrame.uniform[0]=NaN;let refused=false;try{await renderer.renderer.drawUpdate(acceptedFrame);}catch{refused=true;}check(refused&&renderer.frames===beforeFrames,'invalid Scene frame refused before GPU submission');
    const objectIds=await renderer.inspectObjectIds();check([1,2,3,4].every(id=>objectIds[id]>0),'actual GPU ObjectId plane matches four C# instances');
    report.scene={checks:sceneProof.checks,objectIds,diagnosticIdReadbacks:renderer.report.diagnosticIdReadbacks,meshes:renderer.renderer.sceneAssets.meshes.length,materials:renderer.renderer.sceneAssets.materials.size,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes,peakLogicalGpuBytes:renderer.report.peakLogicalGpuBytes};
    await renderer.pending;await renderer.renderer.measure(renderer.frame());report.gpuTiming=renderer.report.gpuTiming;
    report.status='passed';report.state=host.state();status.textContent='動作検証 passed';notice.textContent='入力・固定更新・保存復元・近遠・視点移動・音声の検証を完了しました。';
    await evidence({kind:'report',label:'browser-selftest',report:{...report,audio:audio.inspect(),gpu:{frames:renderer.frames,errors:renderer.errors,readbacks:renderer.readbacks},portable}});
    // Rebase the example after the explicit self-test clock; live wall time starts fresh.
    host.restore(host.save(),now());canvas.focus();
  }catch(e){report.status='failed';report.errors.push(String(e.message??e));status.textContent='検証失敗: '+report.errors.at(-1);await evidence({kind:'report',label:'browser-failure',report}).catch(()=>{});}
  finally{testing=false;refresh();}
}
async function main(){
  module=await globalThis.createHostLab();host=new WasmGameHost(module);renderer=new HostLabRenderer(module);await renderer.initialize(canvas);
  audio=new BrowserHostAudio(frames=>host.pcm(frames));input=new BrowserHostInput(canvas,{cancelled,gesture});
  canvas.addEventListener('keydown',e=>{if(e.isTrusted)report.trusted.keys++;});canvas.addEventListener('pointerdown',e=>{if(e.isTrusted)report.trusted.pointers++;});
  // The Surface adapter already selected a render extent within the transaction budget.
  const resize=()=>{};
  observer=new ResizeObserver(resize);observer.observe(canvas);
  for(const mode of ['near','far'])document.querySelector('#'+mode).onclick=()=>{show(host.view(mode==='near'?0:1));canvas.focus();};
  document.querySelector('#shadow').onclick=()=>{const enabled=module._host_shadow_mode(1-shadowMode);shadowMode=1-shadowMode;if(enabled!==1)throw new Error('SHADOW_MODE');show(host.state());canvas.focus();};let shadowMode=1;
  document.querySelector('#reverse').onclick=()=>{show(host.view(2));canvas.focus();};let alphaMode=0;document.querySelector('#alpha').onclick=()=>{alphaMode=alphaMode===2?0:2;module._host_alpha_mode(alphaMode);show(host.state());canvas.focus();};document.querySelector('#glow').onclick=()=>{alphaMode=alphaMode===1?0:1;module._host_alpha_mode(alphaMode);show(host.state());canvas.focus();};
  document.querySelector('#pause').onclick=()=>{paused=!paused;input.cancel();step(now(),false);document.querySelector('#pause').textContent=paused?'再開':'一時停止';canvas.focus();};
  document.querySelector('#save').onclick=()=>{try{localStorage.setItem('LLMGameEngine.SceneDemo.v1',host.save());notice.textContent='保存しました';}catch(e){notice.textContent='保存失敗: '+e.message;}canvas.focus();};
  document.querySelector('#restore').onclick=()=>{try{const saved=localStorage.getItem('LLMGameEngine.SceneDemo.v1');if(!saved)throw new Error('保存がありません');host.restore(saved,now());input.cancel();audio.stop();paused=false;document.querySelector('#pause').textContent='一時停止';show(host.state());notice.textContent='復元しました';}catch(e){notice.textContent='復元失敗: '+e.message;}canvas.focus();};
  let lightMode=0;document.querySelector('#lights').onclick=async()=>{if(testing||dead)return;testing=true;try{await renderer.pending;const nextLightMode=(lightMode+1)%4;if(nextLightMode===0)await renderer.reload('./reloads/current/');else{const kind=['directional','point','spot'][nextLightMode-1],packet=await(await fetch('packet-no-'+kind+'.json')).json();await renderer.renderer.applyScene(packet,renderer.manifest,renderer.url);}await renderer.draw(host.state());lightMode=nextLightMode;document.querySelector('#lights').textContent='透明面の照明: '+['すべて','方向光なし','点光源なし','スポットなし'][lightMode];}catch(e){notice.textContent=e.message;}finally{testing=false;canvas.focus();}};
  let cascadeMode=0;document.querySelector('#cascade').onclick=async()=>{if(testing||dead)return;testing=true;try{await renderer.pending;const next=(cascadeMode+1)%3;if(module._host_cascade_mode(next)!==1)throw Error('CASCADE_MODE');await show(host.state());cascadeMode=next;document.querySelector('#cascade').textContent='透明面の位置: '+['通常','境界1','境界2'][next];}catch(e){notice.textContent=e.message;}finally{testing=false;canvas.focus();}};
  document.querySelector('#verify').onclick=verify;
  document.querySelector('#restart').onclick=()=>location.reload();
  document.querySelector('#dispose').onclick=async()=>{if(dead)return;await closeResources();status.textContent=report.disposed?'終了・解放済み':'終了処理でエラー';refresh();await evidence({kind:'report',label:'browser-disposed',report:{...report,audio:audio.inspect(),gpu:{disposed:renderer.dead,errors:renderer.errors,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes}}}).catch(()=>{});};
  report.status='ready';status.textContent='実WASM / WebGPU 起動済み';
  async function frame(){if(dead)return;if(!testing)try{await step();}catch(e){fail(e);}requestAnimationFrame(frame);}
  requestAnimationFrame(frame);setInterval(()=>{if(!dead)refresh();},1000);refresh();
  if(new URLSearchParams(location.search).has("selfTest")){report.testDriver={mode:"isolated automated Chrome",userAgent:navigator.userAgent,gpuAdapter:renderer.report.adapter,physicalInput:false};await verify();if(report.status==="passed")await document.querySelector("#dispose").onclick();}
}
main().catch(fail);
