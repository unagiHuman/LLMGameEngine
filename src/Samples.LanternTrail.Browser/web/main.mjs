import {TrialPanel} from './trial-panel.mjs';
import {WebGpuAuthoringRenderer,loadAuthoringManifest} from './webgpu-authoring.mjs';
import {PlaybackGate,GameSaveStore,withIsolatedGame,gameKey,GameInput,hostFocus} from './code-game-host.mjs';
const $=id=>document.getElementById(id),canvas=$('view');
const report={status:'initializing',runtime:'NativeAOT-LLVM',checks:[],disabledFeatures:['directional-shadow','bloom','fxaa']};
for(const b of document.querySelectorAll('button'))b.disabled=true;
const renderer=new WebGpuAuthoringRenderer(canvas,report),reference=await(await fetch('coreclr.json')).json();
const identity={gameId:reference.gameId??'lantern-trail',saveSchema:reference.saveSchema??2,sourceHash:reference.sourceHash};report.sourceHash=reference.sourceHash;
const store=new GameSaveStore(localStorage,identity),input=new GameInput(),held=input.held,tapped=input.tapped;
let game,accepted=0,shown=0,last=0,accumulator=0,cameraRevision=1;
const showReport=()=>{$('report').textContent=JSON.stringify(report,null,2);const a=$('download');if(a.href)URL.revokeObjectURL(a.href);a.href=URL.createObjectURL(new Blob([$('report').textContent],{type:'application/json'}));a.download='code-game-web-report.json';a.hidden=false;};
const fail=e=>{report.status='failed';report.failure=String(e.stack||e);$('error').textContent=report.failure;gate.pause('error');showReport();};
const gate=new PlaybackGate(fail);
const check=(name,ok)=>{report.checks.push({name,passed:!!ok});if(!ok)throw new Error('CHECK_FAILED: '+name);};
async function createGame(){
 const m=await globalThis.createLanternTrail({locateFile:p=>new URL('runtime/'+p,document.baseURI).href});
 const query=(name,...args)=>{const p=m[name](...args);if(!p)throw new Error(m.UTF8ToString(m._trail_error()));return m.UTF8ToString(p);};
 const call=(name,...args)=>{if(m[name](...args)!==1)throw new Error(query('_trail_error'));};
 const text=(name,value)=>{const data=new TextEncoder().encode(value),p=m._trail_alloc(data.length+1);if(!p)throw new Error('WASM allocation failed');m.HEAPU8.set(data,p);try{call(name,p,data.length);}finally{m._trail_free(p);}};
 const result={call,text,query,state:()=>JSON.parse(query('_trail_state')),frame:()=>JSON.parse(query('_trail_frame')),aim:p=>JSON.parse(query('_trail_aim',p.x,p.y)),dispose:()=>call('_trail_dispose')};
 text('_trail_init',JSON.stringify(identity));return result;
}
function refresh(){
 if(gate.phase!=='open')return;const s=game.state();if(s.lastSequence)input.sequence=Math.max(input.sequence,s.lastSequence);$('progress').textContent=s.trialProfile?s.summary:s.won?'CLEAR!':s.summary??('灯り '+s.count+' / 3'+(s.open?' · 門が開いた！':''));
 $('state').textContent=gate.phase!=='open'?'終了':gate.previewing?'見た目をプレビュー中':gate.paused||!gate.focused?'一時停止':'プレイ中';$('pause').textContent=gate.paused?'再開':'一時停止';
 trialPanel.update(s);
 Object.assign(report,{game:s,gameId:identity.gameId,saveSchema:identity.saveSchema,playbackState:gate.state,pauseReason:gate.reason,focused:gate.focused});
}
async function draw(model=game){if(gate.phase!=='open')return;await renderer.drawPages(model.frame());if(gate.phase==='open')refresh();}
async function look(n,model=game){model.call('_trail_look',n);if(model===game)shown=n;renderer.setUniform('look','tint',reference.appearanceTints[n]);await draw(model);}
const command=fn=>gate.enqueue(async()=>{input.clear();try{await fn();report.lastCommand={status:'applied'};$('error').textContent='';}catch(e){report.lastCommand={status:'rejected',reason:String(e.message||e)};$('error').textContent=report.lastCommand.reason;}refresh();},{interactive:true});
const trialPanel=new TrialPanel($('game-panel'),(action,payload={})=>command(async()=>{
 if(['trial','restart','next-layout'].includes(action)&&gate.previewing)throw new Error('見た目を採用または戻してから始めてください。');
 game.text('_trail_command',JSON.stringify({action,payload}));if(['trial','restart','next-layout'].includes(action)){gate.previewing=false;gate.paused=false;gate.reason=null;accumulator=0;}
 await draw();
}),()=>{
 const state=game.state();report.trial={...state,inputTape:report.inputTape??[],evaluation:{status:'not-performed',participants:null,funImproved:null}};showReport();
 const link=document.createElement('a');link.href=URL.createObjectURL(new Blob([JSON.stringify(report.trial,null,2)],{type:'application/json'}));link.download='river-trial-'+state.trialProfile+'-layout-'+state.layout+'.json';link.click();setTimeout(()=>URL.revokeObjectURL(link.href),1000);
});
try{
 game=await createGame();await renderer.initialize();const url=new URL('plan/authoring.manifest.json',document.baseURI),manifest=await loadAuthoringManifest(url);
 await renderer.applyScene(await(await fetch('scene.json')).json(),manifest,url);await draw();report.status='ready';for(const b of document.querySelectorAll('button'))b.disabled=false;
 $('day').textContent=reference.appearanceNames[0];$('night').textContent=reference.appearanceNames[1];
 if(reference.usesPointer){$('touch').hidden=true;$('instructions').textContent='白い2D照準をマウスで動かし、左クリックでモリを直線に発射。発射後は曲がりません。Spaceで停止。金色の肩帯の鮎もいます。流れと岩陰から次の獲物を選ぼう。';}
 if(reference.title){document.title=reference.title;$('title').textContent=reference.title;$('intro').textContent=reference.description;canvas.setAttribute('aria-label',reference.title+' ゲーム画面');}
}catch(e){fail(e);await gate.close(async()=>{await renderer.dispose();game?.dispose();});showReport();}
$('pause').onclick=()=>command(async()=>gate.toggle());
$('reset').onclick=()=>command(async()=>{game.text('_trail_init',JSON.stringify(identity));accepted=shown=0;gate.previewing=false;gate.paused=false;held.clear();tapped.clear();accumulator=0;await look(0);});
$('day').onclick=()=>command(async()=>{gate.previewing=true;await look(0);});$('night').onclick=()=>command(async()=>{gate.previewing=true;await look(1);});
$('accept').onclick=()=>command(async()=>{accepted=shown;gate.previewing=false;});$('revert').onclick=()=>command(async()=>{await look(accepted);gate.previewing=false;});
$('save').onclick=()=>command(async()=>store.save(game.query('_trail_save')));
$('load').onclick=()=>command(async()=>{game.text('_trail_restore',store.load());gate.pause('user');await draw();});
$('close').onclick=()=>command(async()=>{input.clear();cameraRevision++;game.call('_trail_camera',1);await draw();});$('overview').onclick=()=>command(async()=>{input.clear();cameraRevision++;game.call('_trail_camera',0);await draw();});
$('capture').onclick=()=>command(async()=>{gate.pause('capture');await draw();const a=$('image');a.href=canvas.toDataURL('image/png');a.download=identity.gameId+'-'+game.state().tick+'.png';a.hidden=false;});
addEventListener('keydown',e=>{
 const code=gameKey(e);if(!code)return;
 if(['Space','Enter','Backspace','ArrowUp','ArrowDown','ArrowLeft','ArrowRight'].includes(code))e.preventDefault();
 if(gate.phase!=='open')return;input.down(code,gate.running);report.lastInputCode=code;
 if(e.repeat)return;if(code==='Space')$('pause').click();if(code==='Digit1')$('day').click();if(code==='Digit2')$('night').click();if(code==='Enter')$('accept').click();if(code==='Backspace')$('revert').click();
});
addEventListener('keyup',e=>held.delete(gameKey(e)));
addEventListener('blur',()=>hostFocus(gate,input,false,()=>game&&refresh()));addEventListener('focus',()=>hostFocus(gate,input,true,()=>game&&refresh()));
document.addEventListener('visibilitychange',()=>{if(document.hidden)hostFocus(gate,input,false,()=>game&&refresh());});
for(const b of document.querySelectorAll('[data-key]')){b.onpointerdown=e=>{if(gate.phase!=='open')return;e.preventDefault();b.setPointerCapture(e.pointerId);input.down(b.dataset.key,gate.running);};b.onpointerup=()=>input.up(b.dataset.key);b.onpointercancel=()=>{input.up(b.dataset.key);tapped.delete(b.dataset.key);};}
let primaryHeld=false;
canvas.addEventListener('pointermove',e=>{if(gate.phase==='open')input.point(e.clientX,e.clientY,canvas.getBoundingClientRect());});
canvas.addEventListener('pointerdown',e=>{
 if(e.button!==0||gate.phase!=='open'||!reference.usesPointer)return;e.preventDefault();
 input.point(e.clientX,e.clientY,canvas.getBoundingClientRect());
 if(!primaryHeld&&gate.running){const aim=game.aim(input.pointer);input.press(aim,true,cameraRevision);report.lastPointer=input.presses.at(-1);}
 primaryHeld=true;canvas.setPointerCapture(e.pointerId);
});
canvas.addEventListener('pointerup',()=>{primaryHeld=false;});canvas.addEventListener('pointercancel',()=>{primaryHeld=false;input.clear();});
addEventListener('blur',()=>{primaryHeld=false;});
async function animation(now){
 if(gate.phase!=='open')return;
 try{await gate.enqueue(async()=>{const dt=last?Math.min((now-last)/1000,.125):0;last=now;accumulator+=dt;let count=0;
 while(accumulator>=1/64&&count++<8){accumulator-=1/64;if(gate.running){
 if(game.state().ended){input.clear();continue;}
 const tick=input.take();
 if(reference.usesPointer){const aim=tick.pointer.inside?game.aim(tick.pointer):{x:0,y:-350,z:0};game.text('_trail_pointer_tick',JSON.stringify({aim,primary:tick.primary}));
 (report.inputTape??=[]).push({tick:game.state().tick,aim,primary:tick.primary,cameraRevision});if(report.inputTape.length>8192){report.inputTape.shift();report.droppedInputTicks=(report.droppedInputTicks??0)+1;}}
 else game.call('_trail_controls',tick.x,tick.z,+tick.dash);
 }}
 if(accumulator>=1/64)accumulator=0;await draw();});}catch{}
 if(gate.phase==='open')requestAnimationFrame(animation);
}
if(gate.phase==='open')requestAnimationFrame(animation);
async function verify(injectFailure=false){
 const beforeSave=localStorage.getItem(store.key),beforeGame=game.query('_trail_save'),wasPaused=gate.paused,wasReason=gate.reason,wasPreview=gate.previewing,epoch=gate.epoch;
 gate.pause('verification');input.clear();report.status='verifying';report.checks=[];delete report.verificationError;
 try{await withIsolatedGame(createGame,async(test,storage)=>{
  const isolated=new GameSaveStore(storage,identity);
  check('native-initial-state',JSON.stringify(test.state())===JSON.stringify(JSON.parse(reference.initial)));
  check('native-initial-save',test.query('_trail_save')===reference.initialSave);
  const frames=test.frame();check('bounded-scene-pages',frames.length<=4&&frames.every(p=>p.instances.length<=32));
  for(const action of reference.actions??[]){test.text('_trail_pointer_tick',JSON.stringify({aim:action.aim,primary:action.primary?{sequence:action.primary.sequence,aim:action.primary.target}:null}));await draw(test);}
  for(const input of reference.trace){test.call('_trail_tick',input.x,input.z,+input.dash);await draw(test);}
  check('goal-reached',test.state().won);check('same-coreclr-state',JSON.stringify(test.state())===JSON.stringify(JSON.parse(reference.final)));
  const save=test.query('_trail_save');check('same-coreclr-save',save===reference.save);isolated.save(save);
  if(injectFailure)throw new Error('INJECTED_VERIFICATION_FAILURE');
  let invalid=false;try{test.text('_trail_restore','invalid-save');}catch{invalid=true;}check('invalid-save-retains-game',invalid&&test.query('_trail_save')===save);
  await look(1,test);await look(0,test);check('appearance-does-not-change-game',test.query('_trail_save')===save);
  test.text('_trail_restore',reference.initialSave);test.text('_trail_restore',isolated.load());check('isolated-save-restore',test.state().won);
  check('normal-image-readback-zero',report.normalPixelReadbacks===0);check('gpu-errors-zero',report.errors.length===0);check('wgsl-modules-valid',report.shaders.every(s=>s.errors.length===0));
 });report.status='passed';
 }catch(e){report.status=injectFailure&&String(e.message)==='INJECTED_VERIFICATION_FAILURE'?'injected-failure':'verification-failed';report.verificationError=String(e.stack||e);
 }finally{
  check('normal-save-byte-exact-after-verification',localStorage.getItem(store.key)===beforeSave);
  check('live-game-byte-exact-after-verification',game.query('_trail_save')===beforeGame);
  if(gate.phase==='open'){await look(shown);gate.previewing=wasPreview;if(gate.epoch===epoch){gate.paused=wasPaused;gate.reason=wasReason;}refresh();}
  showReport();
 }
}
$('verify').onclick=()=>gate.enqueue(()=>verify());$('verify-failure').onclick=()=>gate.enqueue(()=>verify(true));
$('inspect').onclick=()=>command(async()=>{refresh();showReport();});
$('dispose').onclick=()=>gate.close(async()=>{input.clear();await renderer.dispose();game.dispose();report.disposed=true;report.status='disposed';report.playbackState='closed';showReport();for(const b of document.querySelectorAll('button'))b.disabled=true;$('state').textContent='終了しました。再読み込みで再開できます。';});
