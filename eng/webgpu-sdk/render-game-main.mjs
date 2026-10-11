import {WebGpuAuthoringRenderer,loadAuthoringManifest} from './webgpu-authoring.mjs';
import {BrowserRenderHost} from './render-game-host.mjs';
const report=globalThis.engineReport={status:'initializing',profile:'render-game-webgpu-v1',errors:[]};
const status=document.querySelector('#status'),canvas=document.querySelector('canvas');let renderer,game;
async function main(){
  const profile=await (await fetch('webgpu-game.json')).json(),url=new URL('plan/authoring.manifest.json',document.baseURI);
  if(profile.profile!=='render-game-webgpu-v1')throw new Error('BROWSER_RENDER_PROFILE');
  const manifest=await loadAuthoringManifest(url),scene=await (await fetch('scene.json')).json();
  if(manifest.planSha256!==profile.planSha256||scene.sceneSha256!==profile.sceneSha256)throw new Error('BROWSER_RENDER_PUBLICATION');
  renderer=new WebGpuAuthoringRenderer(canvas,report);await renderer.initialize();await renderer.applyScene(scene,manifest,url);
  const module=await globalThis.createEngineGame({locateFile:name=>new URL(name,document.baseURI).href});
  game=new BrowserRenderHost(module,renderer,scene.scene.frame,profile.clocks);globalThis.engine=game;
  const inputs=new Map();addEventListener('keydown',e=>{if(!e.repeat&&/^[A-Za-z0-9_-]{1,64}$/.test(e.code)&&(inputs.has(e.code)||inputs.size<32))inputs.set(e.code,1);});addEventListener('keyup',e=>inputs.delete(e.code));addEventListener('blur',()=>inputs.clear());
  let previous=performance.now(),stopped=false,inflight=Promise.resolve();document.querySelector('#dispose').onclick=async()=>{
    stopped=true;try{await inflight.catch(()=>{});await game.dispose();report.status='disposed';status.textContent='終了しました';}catch(error){report.status='failed';report.errors.push(error.message);status.textContent=error.message;}
  };
  report.status='ready';
  async function frame(now){if(stopped)return;
    try{
      const seconds=document.hidden?0:Math.min(Math.max((now-previous)/1000,0),.1);previous=now;
      game.prepare(seconds,[...inputs].map(([name,value])=>({name,value})));inflight=game.draw();await inflight;
      report.gameTick=game.tick;report.gameTimeSeconds=game.timeSeconds;status.textContent=`Tick ${game.tick}`;
      requestAnimationFrame(frame);
    }catch(error){report.status='failed';report.errors.push(error.message);status.textContent=error.message;}
  }
  requestAnimationFrame(frame);
}
main().catch(async error=>{report.status='failed';report.errors.push(error.message);status.textContent=error.message;try{if(game)await game.dispose();else await renderer?.dispose();}catch(cleanup){report.errors.push(cleanup.message);}});
