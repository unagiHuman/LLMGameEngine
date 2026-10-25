import {WebGpuAuthoringRenderer} from './engine/webgpu-authoring.mjs';
class Renderer extends WebGpuAuthoringRenderer {async fetch(url,json=false){return url==='meshes.json'?[]:super.fetch(url,json);}}
const report={status:'running',errors:[],checks:[],modes:{}},canvas=document.querySelector('canvas');let r;
const check=(ok,name)=>{if(!ok)throw Error(name);report.checks.push(name);};
const equal=(a,b)=>a.length===b.length&&a.every((v,i)=>v===b[i]);
const save=async(label)=>{await r.device.queue.onSubmittedWorkDone();const res=await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({kind:'capture',label,png:canvas.toDataURL('image/png')})});if(!res.ok)throw Error(await res.text());};
try{
 const views=await(await fetch('views.json')).json(),controls={};
 r=new Renderer(canvas,report,{renderSize:[640,360]});await r.initialize();
 for(const mode of ['reference','candidate']){
  const root=new URL('./'+mode+'/cooked/',location.href),manifest=await(await fetch(new URL('web/plan/authoring.manifest.json',root))).json(),packet=await(await fetch(new URL('packet.json',root))).json();
  await r.applyScene(packet,manifest,new URL('web/plan/',root));report.modes[mode]={};
  for(const label of ['near','far','mouse']){
   const frame=views[label].frame;r.resetHistory(mode+'-'+label);
   await r.drawUpdate(frame,[{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[0]},{passId:'gi-trace',name:'ssgiPhase',values:[0]},{passId:'gi-temporal',name:'ssgiReuse',values:[0]}]);
   const raw=await r.readBuffer('user-buffer-gi-raw'),depth=await r.readSceneDepth(),guide=await r.readBuffer('user-buffer-gi-surface'),filtered=await r.readBuffer('user-buffer-gi-filtered');
   if(mode==='reference')controls[label]={raw,depth,guide};else check(equal(raw,controls[label].raw)&&equal(depth,controls[label].depth)&&equal(guide,controls[label].guide),label+' plane filter preserves raw trace, depth, normal and identity');
   await save('offscreen-'+label+'-'+(mode==='reference'?'off':'on'));
   const sum=new Float64Array(raw.length),sumFiltered=new Float64Array(raw.length),squares=new Float64Array(raw.length);sum.set(raw);sumFiltered.set(filtered);for(let i=0;i<raw.length;i++)squares[i]=filtered[i]**2;
   for(let phase=1;phase<32;phase++){
    await r.drawUpdate(frame,[{passId:'gi-trace',name:'ssgiPhase',values:[phase]},{passId:'gi-temporal',name:'ssgiReuse',values:[0]}]);
    const a=await r.readBuffer('user-buffer-gi-raw'),f=await r.readBuffer('user-buffer-gi-filtered');for(let i=0;i<a.length;i++){sum[i]+=a[i];sumFiltered[i]+=f[i];squares[i]+=f[i]**2;}
   }
   // Independent phase average of unfiltered radiance. Require a 7x7 all-floor footprint to exclude silhouettes.
   let count=0,mse=0,variance=0,energy=0,expected=0;const rows=[];
   for(let y=3;y<177;y++){let rowError=0,rowCount=0;for(let x=3;x<317;x++){
    let floor=true;for(let dy=-3;dy<=3&&floor;dy++)for(let dx=-3;dx<=3;dx++){const k=((y+dy)*320+x+dx)*4;if(guide[k+2]!==4||guide[k+3]!==0){floor=false;break;}}
    if(!floor)continue;
    const i=(y*320+x)*4;for(let c=0;c<3;c++){const target=sum[i+c]/32,error=filtered[i+c]-target;mse+=error**2;variance+=Math.max(0,squares[i+c]/32-(sumFiltered[i+c]/32)**2);energy+=sumFiltered[i+c]/32;expected+=target;rowError+=error;}
    count++;rowCount++;
   }if(rowCount>8)rows.push(rowError/(rowCount*3));}
   const metrics={pixels:count,coldMse:mse/(count*3),phaseVariance:variance/(count*3),meanEnergy:energy/(count*3),rawMeanEnergy:expected/(count*3),rowResidualPower:rows.reduce((a,v)=>a+v*v,0)/rows.length};
   report.modes[mode][label]=metrics;
   check(count>1000&&Object.values(metrics).every(Number.isFinite),mode+' '+label+' independent 32-phase floor estimate finite');
   await r.drawUpdate(frame,[{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[1]},{passId:'gi-temporal',name:'ssgiReuse',values:[1]}]);
   await save(label==='mouse'?'mouse-move':label);
  }
  r.resetHistory(mode+'-timing');await r.drawUpdate(views.near.frame,[{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[1]},{passId:'gi-temporal',name:'ssgiReuse',values:[0]}]);await r.measure(views.near.frame);report.modes[mode].timing=structuredClone(report.gpuTiming);
 }
 const old=report.modes.reference.far,now=report.modes.candidate.far;report.farRatios={mse:now.coldMse/old.coldMse,variance:now.phaseVariance/old.phaseVariance,rows:now.rowResidualPower/old.rowResidualPower,energy:now.meanEnergy/old.meanEnergy};
 check(now.coldMse<old.coldMse,'far plane filter lowers cold radiance MSE against independent phase mean');
 check(now.phaseVariance<old.phaseVariance,'far plane filter lowers low-ray phase variance');
 check(now.rowResidualPower<old.rowResidualPower,'far plane filter lowers coherent row residual');
 await r.dispose();check(r.owned.size===0,'all reference and candidate GPU resources released');check(report.errors.length===0,'no WebGPU errors');report.status='passed';
}catch(e){report.status='failed';report.failure=e.stack;try{await r?.dispose();}catch{}}
document.querySelector('#report').textContent=JSON.stringify(report);
