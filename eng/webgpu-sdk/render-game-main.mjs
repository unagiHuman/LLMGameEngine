import {WebGpuAuthoringRenderer,loadAuthoringManifest} from './webgpu-authoring.mjs';
import {BrowserRenderHost} from './render-game-host.mjs';
import {BrowserCamera,bindBrowserCamera} from './camera.mjs';
import {startupUi} from './startup-ui.mjs';

const report=globalThis.engineReport={status:'initializing',profile:'render-game-webgpu-v1',errors:[]};
const status=document.querySelector('#status'),canvas=document.querySelector('canvas'),dispose=document.querySelector('#dispose');
let renderer,game,camera,cameraControls,stopped=false,inflight=Promise.resolve();
const parameters=new URLSearchParams(location.search),diagnostics=parameters.has('diagnostics');
let paused=diagnostics,diagnosticBusy=false;
startupUi.bind(report);
function refreshDiagnostics(){const view=document.querySelector('#render-report');if(view)view.textContent=JSON.stringify(report,null,2);}

async function json(path){
  const response=await fetch(path);if(!response.ok)throw new Error(`${path}: HTTP ${response.status}`);return response.json();
}
async function loadGameRuntime(){
  if(typeof globalThis.createEngineGame==='function')return;
  await new Promise((resolve,reject)=>{
    const script=document.createElement('script');script.src=new URL('Engine.Gameplay.Browser.js',document.baseURI).href;script.async=true;
    script.onload=()=>typeof globalThis.createEngineGame==='function'?resolve():reject(new Error('BROWSER_RUNTIME_FACTORY'));
    script.onerror=()=>reject(new Error('BROWSER_RUNTIME_LOAD: Engine.Gameplay.Browser.js'));
    document.head.append(script);
  });
}
function createGameRuntime(){
  return new Promise((resolve,reject)=>{
    try{Promise.resolve(globalThis.createEngineGame({locateFile:name=>new URL(name,document.baseURI).href,onAbort:reason=>reject(new Error('BROWSER_RUNTIME_ABORT: '+String(reason)))})).then(resolve,reject);}
    catch(error){reject(error);}
  });
}
async function failed(error){
  stopped=true;report.status='failed';report.errors.push(String(error.message||error));dispose.disabled=true;startupUi.fail(error);
  cameraControls?.dispose();
  try{await inflight.catch(()=>{});if(game)await game.dispose();else await renderer?.dispose();}catch(cleanup){report.errors.push(String(cleanup.message||cleanup));}
}
function pauseRejectedCamera(error){
  const message=String(error.message||error);
  if(diagnostics||!camera||!/^WEBGPU_AUTHORING_GPU_INVALID(?::|$)/.test(message))return false;
  if(game.pending)game.discard();if(camera.pending)camera.discard();
  cameraControls.keys.clear();camera.clearInput();paused=true;
  report.status='camera-paused';
  report.cameraFailure={message,mode:camera.mode,tick:game.tick,timeSeconds:game.timeSeconds,status:'paused'};
  report.camera=camera.inspect();
  status.textContent=camera.active?'描画を一時停止しました。移動モードを変えるか「元の位置に戻る」を押してください。':'描画を一時停止しました。移動モードを変更してください。';
  return true;
}
async function main(){
  startupUi.phase('data');
  const profile=await json('webgpu-game.json'),url=new URL('plan/authoring.manifest.json',document.baseURI);
  startupUi.work('data-profile');
  if(profile.profile!=='render-game-webgpu-v1')throw new Error('BROWSER_RENDER_PROFILE');
  const manifest=await loadAuthoringManifest(url);startupUi.work('data-manifest');
  const scene=await json('scene.json');startupUi.work('data-scene');
  if(manifest.planSha256!==profile.planSha256||scene.sceneSha256!==profile.sceneSha256)throw new Error('BROWSER_RENDER_PUBLICATION');
  startupUi.work('data-validated');

  startupUi.phase('graphics');
  const options={powerPreference:parameters.get('powerPreference')??'high-performance',onPreparationProgress:event=>startupUi.preparation(event)};
  if(profile.frustumCulling!==undefined){if(typeof profile.frustumCulling!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.frustumCulling=profile.frustumCulling;}
  if(parameters.has('frustumCulling')){const value=parameters.get('frustumCulling');if(!['true','false'].includes(value))throw new Error('BROWSER_RENDER_PROFILE');options.frustumCulling=value==='true';}
  if(profile.screenTileClassification!==undefined){if(typeof profile.screenTileClassification!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.screenTileClassification=profile.screenTileClassification;}
  if(parameters.has('screenTileClassification')){const value=parameters.get('screenTileClassification');if(!['true','false'].includes(value))throw new Error('BROWSER_RENDER_PROFILE');options.screenTileClassification=value==='true';}
  if(profile.reuseLayerRaster!==undefined){if(typeof profile.reuseLayerRaster!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.reuseLayerRaster=profile.reuseLayerRaster;}
  if(parameters.has('reuseLayerRaster')){const value=parameters.get('reuseLayerRaster');if(!['true','false'].includes(value))throw new Error('BROWSER_RENDER_PROFILE');options.reuseLayerRaster=value==='true';}
  if(profile.reuseFramePreparation!==undefined){if(typeof profile.reuseFramePreparation!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.reuseFramePreparation=profile.reuseFramePreparation;}
  if(parameters.has('reuseFramePreparation')){const value=parameters.get('reuseFramePreparation');if(!['true','false'].includes(value))throw new Error('BROWSER_RENDER_PROFILE');options.reuseFramePreparation=value==='true';}
  if(profile.reuseHistoryCopies!==undefined){if(typeof profile.reuseHistoryCopies!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.reuseHistoryCopies=profile.reuseHistoryCopies;}
  if(parameters.has('reuseHistoryCopies')){const value=parameters.get('reuseHistoryCopies');if(!['true','false'].includes(value))throw new Error('BROWSER_RENDER_PROFILE');options.reuseHistoryCopies=value==='true';}
  if(profile.geometryEvaluationLod!==undefined){if(typeof profile.geometryEvaluationLod!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.geometryEvaluationLod=profile.geometryEvaluationLod;}
  if(parameters.has('geometryEvaluationLod')){const value=parameters.get('geometryEvaluationLod');if(!['true','false'].includes(value))throw new Error('BROWSER_RENDER_PROFILE');options.geometryEvaluationLod=value==='true';}
  if(profile.geometryTopologyLod!==undefined){if(typeof profile.geometryTopologyLod!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.geometryTopologyLod=profile.geometryTopologyLod;}
  if(parameters.has('geometryTopologyLod')){const value=parameters.get('geometryTopologyLod');if(!['true','false'].includes(value))throw new Error('BROWSER_RENDER_PROFILE');options.geometryTopologyLod=value==='true';}
  // Explicit publication-side WebGPU policies; absent temporal settings retain exact per-frame execution.
  if(profile.temporalCompute!==undefined)options.temporalCompute=structuredClone(profile.temporalCompute);
  if(profile.shareTransientResources!==undefined){if(typeof profile.shareTransientResources!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.shareTransientResources=profile.shareTransientResources;}
  if(profile.compactColourResources!==undefined){if(typeof profile.compactColourResources!=='boolean')throw new Error('BROWSER_RENDER_PROFILE');options.compactColourResources=profile.compactColourResources;}
  if(profile.externalColourResources!==undefined){if(!Array.isArray(profile.externalColourResources))throw new Error('BROWSER_RENDER_PROFILE');options.externalColourResources=structuredClone(profile.externalColourResources);}
  if(parameters.has('attachmentBytes'))options.attachmentByteLimit=Number(parameters.get('attachmentBytes'));
  if(parameters.has('width')||parameters.has('height'))options.renderSize=[Number(parameters.get('width')),Number(parameters.get('height'))];
  report.conditions={runtime:'NativeAOT-LLVM/browser',userAgent:navigator.userAgent,planSha256:profile.planSha256,sceneSha256:profile.sceneSha256,powerPreference:options.powerPreference,attachmentByteLimit:options.attachmentByteLimit??52,fixedRenderSize:options.renderSize??null,frustumCulling:options.frustumCulling!==false,screenTileClassification:options.screenTileClassification===true,reuseLayerRaster:options.reuseLayerRaster===true,reuseFramePreparation:options.reuseFramePreparation!==false,reuseHistoryCopies:options.reuseHistoryCopies!==false,geometryTopologyLod:options.geometryTopologyLod===true,geometryEvaluationLod:options.geometryEvaluationLod!==false,shareTransientResources:options.shareTransientResources!==false,compactColourResources:options.compactColourResources===true,externalColourResources:options.externalColourResources??[],temporalCompute:options.temporalCompute??null};
  renderer=new WebGpuAuthoringRenderer(canvas,report,options);await renderer.initialize();await renderer.applyScene(scene,manifest,url);

  startupUi.phase('game');
  await loadGameRuntime();startupUi.work('game-script');
  const module=await createGameRuntime();startupUi.work('game-runtime');
  game=new BrowserRenderHost(module,renderer,scene.scene.frame,profile.clocks);globalThis.engine=game;
  startupUi.work('game-host');
  // A successful presented frame, including the matching C# commit, precedes the reveal.
  // A zero delta keeps loading time out of the game's simulation clock.
  game.prepare(0);inflight=game.draw();await inflight;
  startupUi.work('game-first-frame');
  report.gameTick=game.tick;report.gameTimeSeconds=game.timeSeconds;report.status='ready';startupUi.complete();dispose.disabled=false;
  camera=new BrowserCamera(scene.scene.frame.uniform);
  cameraControls=bindBrowserCamera(canvas,camera,{changed:value=>{
    report.camera=value;
    if(report.status==='camera-paused'){
      paused=false;report.status='ready';report.cameraFailure.status='resumed';status.textContent='プレイ中';
    }
    refreshDiagnostics();
  }});
  async function drawFrame(seconds){
    // A failed diagnostic draw retries the same Native/camera proposal, without consuming new input.
    if(!game.pending){
      const candidate=camera.propose(seconds,game.frame.uniform,[renderer.width,renderer.height],cameraControls.keys);
      try{game.prepare(seconds,cameraControls.gameInput(),candidate);}catch(error){camera.discard();throw error;}
    }
    inflight=game.draw();await inflight;camera.commit(game.frame.uniform);
    report.camera=camera.inspect();report.gameTick=game.tick;report.gameTimeSeconds=game.timeSeconds;
  }
  if(diagnostics){
    const panel=document.createElement('section');panel.id='render-diagnostics';panel.innerHTML='<h2>描画の確認</h2><p>解像度・GPU・時計を記録して比較できます。GPUの高性能指定はブラウザへの要求です。</p><button id="render-play">再生</button> <button id="render-step">1フレーム進める</button> <button id="render-measure">GPU計測</button><p id="render-diagnostic-status" role="status">一時停止中</p><details open><summary>測定条件と結果</summary><pre id="render-report"></pre></details>';document.body.append(panel);
    panel.style.cssText='padding:1rem 1.5rem;background:#102530';panel.querySelector('pre').style.cssText='white-space:pre-wrap;overflow-wrap:anywhere';
    const play=panel.querySelector('#render-play'),step=panel.querySelector('#render-step'),measure=panel.querySelector('#render-measure'),message=panel.querySelector('#render-diagnostic-status');
    play.onclick=()=>{paused=!paused;play.textContent=paused?'再生':'一時停止';message.textContent=paused?'一時停止中':'再生中';};
    const action=async task=>{if(diagnosticBusy||stopped)return;paused=true;play.textContent='再生';diagnosticBusy=true;play.disabled=step.disabled=measure.disabled=true;await inflight.catch(()=>{});try{message.textContent='確認中';await task();message.textContent='完了・一時停止中';}catch(error){message.textContent=String(error.message||error);}finally{diagnosticBusy=false;play.disabled=step.disabled=measure.disabled=false;refreshDiagnostics();}};
    step.onclick=()=>action(()=>drawFrame(1/60));
    measure.onclick=()=>action(async()=>{report.measurementConditions={...report.conditions,size:report.size,adapter:report.adapter,gameTick:game.tick,timeSeconds:game.timeSeconds,clockPolicy:'frozen accepted Native frame; four warmup, twelve measured frames'};await renderer.measure(game.frame);});
    refreshDiagnostics();
  }

  let previous=performance.now();dispose.onclick=async()=>{
    stopped=true;dispose.disabled=true;cameraControls.disable();status.textContent='終了中';
    try{await inflight.catch(()=>{});await game.dispose();report.status='disposed';status.textContent='終了しました';}catch(error){await failed(error);}
    finally{cameraControls.dispose();}
  };
  async function frame(now){if(stopped)return;
    try{
      if(paused||diagnosticBusy){previous=now;requestAnimationFrame(frame);return;}
      const seconds=document.hidden?0:Math.min(Math.max((now-previous)/1000,0),.1);previous=now;
      await drawFrame(seconds);
      if(diagnostics)refreshDiagnostics();
      requestAnimationFrame(frame);
    }catch(error){
      try{if(pauseRejectedCamera(error)){requestAnimationFrame(frame);return;}}catch(cleanup){await failed(cleanup);return;}
      await failed(error);
    }
  }
  requestAnimationFrame(frame);
}
main().catch(failed);
