import {WebGpuRenderer} from './webgpu-renderer.mjs';
const status=document.querySelector('#status'),canvas=document.querySelector('canvas');
const report={status:'loading',runtime:'NativeAOT-LLVM',errors:[]};globalThis.engineReport=report;
const keys=new Set();let gate=false,paused=false,disposed=false;let module,renderer;
function fail(error){report.status='failed';report.errors.push(error.message??String(error));status.textContent='起動できません: '+(error.message??error);console.error(error);}
async function main(){
 const profile=await (await fetch('./webgpu-game.json')).json();report.profile=profile;
 module=await globalThis.createEngineGame({locateFile:name=>new URL(name,document.baseURI).href});
 const encoder=new TextEncoder();
 function textCall(name,text,...rest){const bytes=encoder.encode(text),ptr=module._engine_alloc(bytes.length+1);if(!ptr)throw new Error('Input allocation failed');module.HEAPU8.set(bytes,ptr);try{return module[name](ptr,bytes.length,...rest);}finally{module._engine_free(ptr);}}
 function check(result){if(result!==1)throw new Error(module.UTF8ToString(module._engine_error()));}
 const prefab=await (await fetch('./Content/gravity-gate-prefab.json')).text();const hash=encoder.encode(profile.assetHash),ptr=module._engine_alloc(hash.length+1);module.HEAPU8.set(hash,ptr);
 try{check(textCall('_engine_init',prefab,ptr,hash.length));}finally{module._engine_free(ptr);}
 renderer=new WebGpuRenderer(canvas,report);await renderer.initialize();
 const action=name=>check(textCall('_engine_action',name,0));
 const state=()=>JSON.parse(module.UTF8ToString(module._engine_state()));
 const save=()=>{const pointer=module._engine_save();if(!pointer)throw new Error(module.UTF8ToString(module._engine_error()));const value=module.UTF8ToString(pointer),bytes=encoder.encode(value).length;if(bytes>1048576)throw new Error('SAVE_BOUNDS: 保存容量の上限を超えました');localStorage.setItem('llmgameengine/'+profile.assetHash,value);report.saveBytes=bytes;return value;};
 const restore=value=>check(textCall('_engine_restore',value));
 const draw=()=>{const ptr=module._engine_frame();if(!ptr)throw new Error('Frame unavailable');renderer.draw(module.HEAPF32.subarray(ptr/4,ptr/4+4+32*40));};
 const dispose=async()=>{if(disposed)return;disposed=true;try{await renderer.dispose();}finally{check(module._engine_dispose());report.status='disposed';status.textContent='終了しました';}};
 globalThis.engine={state,save,restore,action,draw,dispose,report,tick:(drive,gate)=>check(module._engine_tick(drive,gate?1:0)),async verify(){
   action('reset');action('start');for(let i=1;i<=60;i++)check(module._engine_tick(1,i===48?1:0));const before=state(),snapshot=save();for(let i=0;i<20;i++)check(module._engine_tick(1,0));const after=state();restore(snapshot);
   if(JSON.stringify(state())!==JSON.stringify(before))throw new Error('Restore mismatch');for(let i=0;i<20;i++)check(module._engine_tick(1,0));if(JSON.stringify(state())!==JSON.stringify(after))throw new Error('Replay mismatch');
   const held=JSON.stringify(state());if(textCall('_engine_restore',snapshot.replace('"schemaVersion":2','"schemaVersion":99'))!==0||JSON.stringify(state())!==held)throw new Error('Invalid save was accepted');
   const replaySave=module.UTF8ToString(module._engine_save());action('reset');action('start');check(module._engine_tick(-1,1));const resetAfterRecording=state().tick===1;restore(replaySave);if(!resetAfterRecording)throw new Error('Reset recording was retained');
   renderer.device.pushErrorScope('validation');
   draw();const previousWidth=canvas.style.width,originalSize=[...report.size];canvas.style.width='73%';draw();const resized=report.size[0]!==originalSize[0];canvas.style.width=previousWidth;draw();if(!resized||JSON.stringify(report.size)!==JSON.stringify(originalSize))throw new Error('Resize resource recreation failed');
   await renderer.device.queue.onSubmittedWorkDone();const pointer=module._engine_frame();await renderer.measure(module.HEAPF32.subarray(pointer/4,pointer/4+4+32*40));
   const gpuError=await renderer.device.popErrorScope();if(gpuError)throw gpuError;if(renderer.dead||report.errors.length)throw new Error(report.errors.at(-1)||'Device lost during validation');
   report.verification={saveRestore:true,replay:true,invalidSaveHeld:true,resetAfterRecording,resizeRestored:true,before,after};return report.verification;
 }};
 document.querySelectorAll('[data-action]').forEach(button=>button.onclick=()=>{try{const name=button.dataset.action;if(name==='save')save();else if(name==='load'){const value=localStorage.getItem('llmgameengine/'+profile.assetHash);if(value)restore(value);}else if(name==='dispose')dispose().catch(fail);else action(name);}catch(error){fail(error);}});
 for(const button of document.querySelectorAll('[data-drive]')){button.onpointerdown=e=>{button.setPointerCapture(e.pointerId);keys.add(button.dataset.drive);};button.onpointerup=button.onpointercancel=()=>keys.delete(button.dataset.drive);}
 document.querySelector('#gate').onclick=()=>gate=true;
 addEventListener('keydown',e=>{if(['ArrowLeft','ArrowRight','Space'].includes(e.code))e.preventDefault();keys.add(e.code);if(e.code==='Space'&&!e.repeat)gate=true;});addEventListener('keyup',e=>keys.delete(e.code));addEventListener('blur',()=>{keys.clear();gate=false;});
 document.addEventListener('visibilitychange',()=>{paused=document.hidden;keys.clear();gate=false;});
 let previous=performance.now(),accumulator=0;
 function frame(now){if(disposed)return;try{if(renderer.dead)throw new Error(report.errors.at(-1)||'WebGPU device lost');const elapsed=Math.min((now-previous)/1000,.1);previous=now;if(!paused){accumulator+=elapsed;let steps=0;while(accumulator>=1/60&&steps++<6){const drive=(keys.has('ArrowRight')||keys.has('KeyD')?1:0)-(keys.has('ArrowLeft')||keys.has('KeyA')?1:0);check(module._engine_tick(drive,gate?1:0));gate=false;accumulator-=1/60;}draw();}
   const pointer=module._engine_frame(),packet=module.HEAPF32.subarray(pointer/4,pointer/4+4);status.textContent=`NativeAOT · WebGPU | Tick ${packet[1]} | ${['開始待ち','プレイ中','一時停止','ゴール'][packet[3]]} | 門 ${packet[2]?'開':'閉'}`;
   for(const button of document.querySelectorAll('[data-action]')){const action=button.dataset.action;button.disabled=action==='start'?packet[3]!==0:action==='pause'?packet[3]!==1:action==='resume'?packet[3]!==2:action==='save'?packet[3]===0:false;}
   if(report.frames%60===0)document.querySelector('#diagnostics').textContent=JSON.stringify(report,null,2);
   requestAnimationFrame(frame);}catch(error){fail(error);}}
 report.status='ready';draw();requestAnimationFrame(frame);
 if(new URLSearchParams(location.search).has('verify')){paused=true;await globalThis.engine.verify();report.status='verified';status.textContent='NativeAOT／WebGPU・保存／復元の確認に成功';if(new URLSearchParams(location.search).has('dispose'))await dispose();document.querySelector('#diagnostics').textContent=JSON.stringify(report,null,2);console.info('ENGINE_WEBGPU_VERIFY '+JSON.stringify(report));}
}
main().catch(async error=>{fail(error);try{await renderer?.dispose();}finally{module?._engine_dispose();}});
