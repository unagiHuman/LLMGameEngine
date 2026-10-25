import {WebGpuAuthoringRenderer} from './engine/webgpu-authoring.mjs';
class FixtureRenderer extends WebGpuAuthoringRenderer {async fetch(url,json=false){return url==='meshes.json'?[]:super.fetch(url,json);}}
const report={status:'running',errors:[],checks:[]},canvas=document.querySelector('canvas');let renderer;
const check=(ok,name)=>{if(!ok)throw new Error(name);report.checks.push(name);};
try{
 renderer=new FixtureRenderer(canvas,report,{renderSize:[256,144]});await renderer.initialize();
 const signals={};for(const encoding of ['Radiance','DiffuseIrradianceOverPi']){
  const root=new URL('./'+encoding+'/cooked/',location.href),manifest=await(await fetch(new URL('web/plan/authoring.manifest.json',root))).json(),packet=await(await fetch(new URL('packet.json',root))).json();
  await renderer.applyScene(packet,manifest,new URL('web/plan/',root));await renderer.drawUpdate((packet.scene??packet).frame);
  signals[encoding]=Array.from(await renderer.readBuffer('user-buffer-probe-proof'));
 }
 const d=signals.DiffuseIrradianceOverPi;let maximumError=0,coveredPixels=0;
 for(let i=0;i<d.length;i+=4){if(d[i+3]>0)coveredPixels++;maximumError=Math.max(maximumError,Math.abs(d[i]),Math.abs(d[i+2]),Math.abs(d[i+1]-d[i+3]));}
 check(coveredPixels>0&&maximumError<1e-6,'normal +Y samples green irradiance/pi exactly once times offscreen coverage');
 check(signals.Radiance.some((v,i)=>(i%4===0||i%4===2)&&v>0),'radiance Cube samples ray directions rather than the fixed normal');
 report.coveredPixels=coveredPixels;report.maximumError=maximumError;
 await renderer.dispose();check(renderer.owned.size===0&&renderer.authoring===null&&renderer.sceneAssets===null,'both Cube generations and renderer GPU resources released');
 check(report.errors.length===0,'no WebGPU errors');report.status='passed';
}catch(error){report.status='failed';report.failure=error.stack;try{await renderer?.dispose();}catch{}}
document.querySelector('#report').textContent=JSON.stringify(report);
