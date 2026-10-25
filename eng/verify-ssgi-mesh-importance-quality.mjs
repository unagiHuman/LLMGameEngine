import {WebGpuAuthoringRenderer} from './engine/webgpu-authoring.mjs';
class Renderer extends WebGpuAuthoringRenderer {async fetch(url,json=false){return url==='meshes.json'?[]:super.fetch(url,json);}}
const report={status:'running',errors:[],checks:[],modes:{}},canvas=document.querySelector('canvas');let r;
const check=(ok,name)=>{if(!ok)throw new Error(name);report.checks.push(name);};
const equal=(a,b)=>a.length===b.length&&a.every((v,i)=>v===b[i]);
try{
 const oracle=await(await fetch('oracle.json')).json(),views=await(await fetch('views.json')).json();
 r=new Renderer(canvas,report,{renderSize:[640,360]});await r.initialize();
 const load=async name=>{const root=new URL('./'+name+'/cooked/',location.href),manifest=await(await fetch(new URL('web/plan/authoring.manifest.json',root))).json(),packet=await(await fetch(new URL('packet.json',root))).json();await r.applyScene(packet,manifest,new URL('web/plan/',root));return (packet.scene??packet).frame;};
 const signals={};for(const mode of ['reference','candidate','overlap']){
  const frame=await load(mode+'-proof');await r.drawUpdate(frame);const a=await r.readBuffer('user-buffer-proof');let sum=0,mse=0;
  for(let i=0;i<a.length;i+=4){sum+=a[i];mse+=(a[i]-oracle.expectedRed)**2;}
  signals[mode]={mean:sum/(a.length/4),mse:mse/(a.length/4),pixels:a.length/4};
  if(mode==='overlap')check(a.every((v,i)=>i%4!==1||Math.abs(v-a[i-1]/8)<.00001),'coincident bright emitter never replaces first nearest triangle radiance');
 }
 check(signals.candidate.mse<signals.reference.mse*.1,'same eight rays reduce emissive/occlusion MSE to below ten percent of cosine sampling');
 check(Math.abs(signals.candidate.mean/oracle.expectedRed-1)<.05,'emitter area PDF agrees with independent 512x512 visible-area quadrature within five percent');
 check(Math.abs(signals.overlap.mean/oracle.expectedRed-1)<.05,'coincident emitter area is sampled with exact triangle ownership without duplicate energy');
 report.proof={oracle,signals,ratio:signals.candidate.mse/signals.reference.mse};
 const controls={};
 for(const mode of ['reference','candidate']){
  await load(mode);report.modes[mode]={};
  for(const label of ['near','far','mouse']){
   const frame=views[label].frame;const updates=phase=>[{passId:'gi-offscreen',name:'ssgiPhase',values:[phase]},{passId:'gi-trace',name:'ssgiPhase',values:[phase]},{passId:'gi-temporal',name:'ssgiReuse',values:[phase?1:0]}];
   r.resetHistory('quality-'+label);await r.drawUpdate(frame,updates(0));const screen=await r.readBuffer('user-buffer-gi-raw'),depth=await r.readSceneDepth();
   if(mode==='reference')controls[label]={screen,depth};else check(equal(screen,controls[label].screen)&&equal(depth,controls[label].depth),label+' sampler preserves exact screen trace and scene depth');
   const capture=async()=>{await r.device.queue.onSubmittedWorkDone();await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({kind:'capture',label:'offscreen-'+label+'-'+(mode==='reference'?'off':'on'),png:canvas.toDataURL('image/png')})});};
   await capture();for(let phase=1;phase<16;phase++)await r.drawUpdate(frame,updates(phase));
   if(mode==='candidate'&&label==='far'){
    await r.drawUpdate(frame,[{passId:'gi-composite',name:'ssgiStrength',values:[0]}]);
    await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({kind:'capture',label:'far-detail',png:canvas.toDataURL('image/png')})});
    await r.drawUpdate(frame,[{passId:'gi-composite',name:'ssgiStrength',values:[1]}]);
   }
   const stable=await r.readBuffer('user-buffer-gi-temporal');check(stable.every(Number.isFinite),mode+' '+label+' sixteen-phase accumulation stays finite');
   report.modes[mode][label]={history:r.inspectHistory()};
  }
  const frame=views.near.frame;r.resetHistory('performance');await r.drawUpdate(frame,[{passId:'gi-offscreen',name:'ssgiPhase',values:[0]},{passId:'gi-temporal',name:'ssgiReuse',values:[0]}]);await r.measure(frame);report.modes[mode].timing=structuredClone(report.gpuTiming);
 }
 await r.dispose();check(r.owned.size===0,'all reference and candidate GPU generations released');check(report.errors.length===0,'no WebGPU errors');report.status='passed';
}catch(e){report.status='failed';report.failure=e.stack;try{await r?.dispose();}catch{}}
document.querySelector('#report').textContent=JSON.stringify(report);
