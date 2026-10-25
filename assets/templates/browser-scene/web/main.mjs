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
function show(state){lastState=state;renderer.draw(lastState);hud.textContent=`Tick ${lastState.tick}  /  発射 ${lastState.shots}  /  固定更新 ${lastState.updates}  /  描画 ${renderer.frames}  /  ${lastState.paused?'停止':'操作中'}  /  音声 ${audio.inspect().state}`;return lastState;}
function step(timestamp=now(),active){lastTime=Math.max(lastTime,timestamp);const state=host.advance(input.take(timestamp,paused,active));audio.pump(!state.paused);return show(state);}
function cancelled(){if(dead||testing||!host)return;report.focusStops++;step(now(),false);audio.stop();}
function gesture(){audio?.unlock().catch(fail);}
const evidence=async(data)=>{
  const response=await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
  if(!response.ok)throw new Error('Evidence: HTTP '+response.status);
};
async function capture(label){renderer.draw(host.state());const png=await renderer.capture();await evidence({kind:'capture',label,png,state:host.state()});report.captures.push(label);}
function event(type,properties){canvas.dispatchEvent(type.startsWith('key')?new KeyboardEvent(type,{bubbles:true,cancelable:true,...properties}):new PointerEvent(type,{bubbles:true,cancelable:true,pointerId:1,pointerType:'mouse',clientX:600,clientY:350,...properties}));}
async function verify(){
  if(testing||dead)return;testing=true;audio.stop();report.checks=[];report.captures=[];
  const check=(ok,label)=>{if(!ok)throw new Error('VERIFY: '+label);report.checks.push(label);};
  try{
    const p=module._host_verify();check(!!p,'compiled C# verification');let portable;try{portable=JSON.parse(module.UTF8ToString(p));}finally{module._host_free(p);}report.portableChecks=portable.checks.length;
    host.dispose();host=new WasmGameHost(module);input.cancel();canvas.focus();paused=false;let t=0;
    const pump=(increment=0,active=true)=>{t+=increment;lastState=host.advance(input.take(t,paused,active));renderer.draw(lastState);audio.pump(!lastState.paused);return lastState;};
    pump();event('keydown',{code:'Space'});pump(1000);event('keyup',{code:'Space'});pump(1000);
    check(host.state().shots===0,'DOM press retained across zero-step frames');pump(48000);
    check(host.state().shots===1&&host.state().tick===3,'DOM edge consumed once in catchup');
    event('pointerdown',{button:0});event('pointerup',{button:0});pump(15625);check(host.state().pointerDowns===1,'ordered DOM pointer down/up');
    event('keydown',{code:'KeyD'});pump(15625);const position=host.state().positionRaw,tick=host.state().tick;
    canvas.blur();pump(100000,false);pump(500000,false);check(host.state().tick===tick,'blur stops updates and clears controls');
    canvas.focus();pump(100000);pump(15625);check(host.state().positionRaw===position,'focus resume has no stuck key');
    paused=true;const stopped=host.state().tick;pump(100000);pump(500000);check(host.state().tick===stopped,'pause discards elapsed time');paused=false;pump(100000);pump(15625);check(host.state().tick===stopped+1,'resume rebases integer clock');
    const key='LLMGameEngine.HostLab.selftest.'+Date.now(),saved=host.save();try{localStorage.setItem(key,saved);pump(100000);host.restore(localStorage.getItem(key),t);check(host.save()===saved,'localStorage checkpoint read and restore');}finally{localStorage.removeItem(key);}
    const before=host.save();let rejected=false;try{host.restore('AAAA',t);}catch{rejected=true;}check(rejected&&host.save()===before,'invalid checkpoint retains accepted state');
    host.view(0);await capture('near');host.view(1);await capture('far');host.view(0);
    const eye=host.state().eye.slice(),yaw=host.state().yaw;
    event('pointerdown',{button:2});event('pointermove',{button:2,buttons:2,movementX:75,movementY:-8});pump(15625);event('pointerup',{button:2});
    event('keydown',{code:'KeyW'});for(let i=0;i<8;i++)pump(15625);event('keyup',{code:'KeyW'});pump(15625);
    check(host.state().yaw!==yaw&&host.state().eye.some((x,i)=>Math.abs(x-eye[i])>.01),'mouse rotation and WASD camera movement');await capture('mouse-move');
    event('keydown',{code:'Space'});pump(15625);event('keyup',{code:'Space'});pump(15625);await audio.unlock();audio.pump(true);
    check(audio.inspect().state==='running'&&audio.nonzero>0,'Web Audio running with nonzero C# mixer PCM');
    check(renderer.errors.length===0,'actual WebGPU draws without validation errors');
    const scenePointer=module._host_scene_verify();check(!!scenePointer,'compiled C# Scene verification');const sceneProof=JSON.parse(module.UTF8ToString(scenePointer));check(sceneProof.status==='passed'&&sceneProof.checks.length===8,'eight public Scene checks');
    const acceptedFrame=renderer.text('_host_scene_frame',canvas.width,canvas.height),beforeFrames=renderer.frames;acceptedFrame.uniform[0]=NaN;let refused=false;try{renderer.renderer.drawFrame(acceptedFrame);}catch{refused=true;}check(refused&&renderer.frames===beforeFrames,'invalid Scene frame refused before GPU submission');
    const objectIds=await renderer.inspectObjectIds();check([1,2,3,4].every(id=>objectIds[id]>0),'actual GPU ObjectId plane matches four C# instances');
    report.scene={checks:sceneProof.checks,objectIds,diagnosticIdReadbacks:renderer.report.diagnosticIdReadbacks,meshes:renderer.renderer.sceneAssets.meshes.length,materials:renderer.renderer.sceneAssets.materials.size,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes,peakLogicalGpuBytes:renderer.report.peakLogicalGpuBytes};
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
  const resize=()=>{const r=canvas.getBoundingClientRect(),scale=Math.min(devicePixelRatio,2);canvas.width=Math.max(1,Math.round(r.width*scale));canvas.height=Math.max(1,Math.round(r.height*scale));};resize();
  observer=new ResizeObserver(resize);observer.observe(canvas);
  for(const mode of ['near','far'])document.querySelector('#'+mode).onclick=()=>{show(host.view(mode==='near'?0:1));canvas.focus();};
  document.querySelector('#pause').onclick=()=>{paused=!paused;input.cancel();step(now(),false);document.querySelector('#pause').textContent=paused?'再開':'一時停止';canvas.focus();};
  document.querySelector('#save').onclick=()=>{try{localStorage.setItem('LLMGameEngine.SceneDemo.v1',host.save());notice.textContent='保存しました';}catch(e){notice.textContent='保存失敗: '+e.message;}canvas.focus();};
  document.querySelector('#restore').onclick=()=>{try{const saved=localStorage.getItem('LLMGameEngine.SceneDemo.v1');if(!saved)throw new Error('保存がありません');host.restore(saved,now());input.cancel();audio.stop();paused=false;document.querySelector('#pause').textContent='一時停止';show(host.state());notice.textContent='復元しました';}catch(e){notice.textContent='復元失敗: '+e.message;}canvas.focus();};
  document.querySelector('#verify').onclick=verify;
  document.querySelector('#restart').onclick=()=>location.reload();
  document.querySelector('#dispose').onclick=async()=>{if(dead)return;await closeResources();status.textContent=report.disposed?'終了・解放済み':'終了処理でエラー';refresh();await evidence({kind:'report',label:'browser-disposed',report:{...report,audio:audio.inspect(),gpu:{disposed:renderer.dead,errors:renderer.errors,resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes}}}).catch(()=>{});};
  report.status='ready';status.textContent='実WASM / WebGPU 起動済み';
  function frame(){if(dead)return;if(!testing)try{step();}catch(e){fail(e);}requestAnimationFrame(frame);}
  requestAnimationFrame(frame);setInterval(()=>{if(!dead)refresh();},1000);refresh();
}
main().catch(fail);
