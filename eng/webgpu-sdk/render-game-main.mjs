import {WebGpuAuthoringRenderer,loadAuthoringManifest} from './webgpu-authoring.mjs';
import {BrowserRenderHost} from './render-game-host.mjs';
import {startupUi} from './startup-ui.mjs';

const report=globalThis.engineReport={status:'initializing',profile:'render-game-webgpu-v1',errors:[]};
const status=document.querySelector('#status'),canvas=document.querySelector('canvas'),dispose=document.querySelector('#dispose');
let renderer,game,stopped=false,inflight=Promise.resolve();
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
  try{await inflight.catch(()=>{});if(game)await game.dispose();else await renderer?.dispose();}catch(cleanup){report.errors.push(String(cleanup.message||cleanup));}
}
async function main(){
  startupUi.phase('data');
  const profile=await json('webgpu-game.json'),url=new URL('plan/authoring.manifest.json',document.baseURI);
  if(profile.profile!=='render-game-webgpu-v1')throw new Error('BROWSER_RENDER_PROFILE');
  const manifest=await loadAuthoringManifest(url),scene=await json('scene.json');
  if(manifest.planSha256!==profile.planSha256||scene.sceneSha256!==profile.sceneSha256)throw new Error('BROWSER_RENDER_PUBLICATION');

  startupUi.phase('graphics');
  const options={powerPreference:parameters.get('powerPreference')??'high-performance'};
  if(parameters.has('attachmentBytes'))options.attachmentByteLimit=Number(parameters.get('attachmentBytes'));
  if(parameters.has('width')||parameters.has('height'))options.renderSize=[Number(parameters.get('width')),Number(parameters.get('height'))];
  report.conditions={runtime:'NativeAOT-LLVM/browser',userAgent:navigator.userAgent,planSha256:profile.planSha256,sceneSha256:profile.sceneSha256,powerPreference:options.powerPreference,attachmentByteLimit:options.attachmentByteLimit??52,fixedRenderSize:options.renderSize??null};
  renderer=new WebGpuAuthoringRenderer(canvas,report,options);await renderer.initialize();await renderer.applyScene(scene,manifest,url);

  startupUi.phase('game');
  await loadGameRuntime();const module=await createGameRuntime();
  game=new BrowserRenderHost(module,renderer,scene.scene.frame,profile.clocks);globalThis.engine=game;
  // A successful presented frame, including the matching C# commit, precedes the reveal.
  // A zero delta keeps loading time out of the game's simulation clock.
  game.prepare(0);inflight=game.draw();await inflight;
  report.gameTick=game.tick;report.gameTimeSeconds=game.timeSeconds;report.status='ready';startupUi.complete();dispose.disabled=false;
  if(diagnostics){
    const panel=document.createElement('section');panel.id='render-diagnostics';panel.innerHTML='<h2>描画の確認</h2><p>解像度・GPU・時計を記録して比較できます。GPUの高性能指定はブラウザへの要求です。</p><button id="render-play">再生</button> <button id="render-step">1フレーム進める</button> <button id="render-measure">GPU計測</button><p id="render-diagnostic-status" role="status">一時停止中</p><details open><summary>測定条件と結果</summary><pre id="render-report"></pre></details>';document.body.append(panel);
    panel.style.cssText='padding:1rem 1.5rem;background:#102530';panel.querySelector('pre').style.cssText='white-space:pre-wrap;overflow-wrap:anywhere';
    const play=panel.querySelector('#render-play'),step=panel.querySelector('#render-step'),measure=panel.querySelector('#render-measure'),message=panel.querySelector('#render-diagnostic-status');
    play.onclick=()=>{paused=!paused;play.textContent=paused?'再生':'一時停止';message.textContent=paused?'一時停止中':'再生中';};
    const action=async task=>{if(diagnosticBusy||stopped)return;paused=true;play.textContent='再生';diagnosticBusy=true;play.disabled=step.disabled=measure.disabled=true;await inflight.catch(()=>{});try{message.textContent='確認中';await task();message.textContent='完了・一時停止中';}catch(error){message.textContent=String(error.message||error);}finally{diagnosticBusy=false;play.disabled=step.disabled=measure.disabled=false;refreshDiagnostics();}};
    step.onclick=()=>action(async()=>{game.prepare(1/60);inflight=game.draw();await inflight;report.gameTick=game.tick;report.gameTimeSeconds=game.timeSeconds;});
    measure.onclick=()=>action(async()=>{report.measurementConditions={...report.conditions,size:report.size,adapter:report.adapter,gameTick:game.tick,timeSeconds:game.timeSeconds,clockPolicy:'frozen accepted Native frame; four warmup, twelve measured frames'};await renderer.measure(game.frame);});
    refreshDiagnostics();
  }

  const inputs=new Map();addEventListener('keydown',e=>{if(!e.repeat&&/^[A-Za-z0-9_-]{1,64}$/.test(e.code)&&(inputs.has(e.code)||inputs.size<32))inputs.set(e.code,1);});addEventListener('keyup',e=>inputs.delete(e.code));addEventListener('blur',()=>inputs.clear());
  let previous=performance.now();dispose.onclick=async()=>{
    stopped=true;dispose.disabled=true;status.textContent='終了中';
    try{await inflight.catch(()=>{});await game.dispose();report.status='disposed';status.textContent='終了しました';}catch(error){await failed(error);}
  };
  async function frame(now){if(stopped)return;
    try{
      if(paused||diagnosticBusy){previous=now;requestAnimationFrame(frame);return;}
      const seconds=document.hidden?0:Math.min(Math.max((now-previous)/1000,0),.1);previous=now;
      game.prepare(seconds,[...inputs].map(([name,value])=>({name,value})));inflight=game.draw();await inflight;
      report.gameTick=game.tick;report.gameTimeSeconds=game.timeSeconds;
      if(diagnostics)refreshDiagnostics();
      requestAnimationFrame(frame);
    }catch(error){await failed(error);}
  }
  requestAnimationFrame(frame);
}
main().catch(failed);
