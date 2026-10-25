import {WebGpuAuthoringRenderer} from './engine/webgpu-authoring.mjs';
class Renderer extends WebGpuAuthoringRenderer {async fetch(url,json=false){return url==='meshes.json'?[]:super.fetch(url,json);}}
const report={status:'running',errors:[],checks:[],signals:{}},canvas=document.querySelector('canvas');let r;
const save=async(label,data)=>{const response=await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});if(!response.ok)throw Error(await response.text());};
const capture=async(label)=>{await r.device.queue.onSubmittedWorkDone();await save(label,{kind:'capture',label,png:canvas.toDataURL('image/png')});};
try{
 r=new Renderer(canvas,report,{renderSize:[640,360]});await r.initialize();
 const root=new URL('./candidate/cooked/',location.href),manifest=await(await fetch(new URL('web/plan/authoring.manifest.json',root))).json(),packet=await(await fetch(new URL('packet.json',root))).json(),views=await(await fetch('views.json')).json();
 await r.applyScene(packet,manifest,new URL('web/plan/',root));
 for(const label of ['near','far','mouse']){
  const frame=views[label].frame;r.resetHistory(label);
  await r.drawUpdate(frame,[{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[0]},{passId:'gi-temporal',name:'ssgiReuse',values:[0]}]);
  await capture(label==='mouse'?'mouse-move':label);
  const raw=await r.readBuffer('user-buffer-gi-raw'),filtered=await r.readBuffer('user-buffer-gi-filtered');
  report.signals[label]={rawNonzero:raw.filter((v,i)=>i%4===0&&v>0).length,maximum:raw.reduce((m,v)=>Math.max(m,v),0)};
  if(label==='far'){
   await save('far',{kind:'report',label:'far',width:320,height:180,raw:[...raw],filtered:[...filtered]});
   const c=document.createElement('canvas');c.width=320;c.height=180;const ctx=c.getContext('2d'),a=ctx.createImageData(320,180);
   for(const [signal,alpha,name] of [[raw,false,'offscreen-far-off'],[raw,true,'offscreen-far-on'],[filtered,false,'far-detail']]){
    for(let i=0;i<signal.length;i+=4){for(let k=0;k<3;k++)a.data[i+k]=Math.round(255*Math.min(1,alpha?signal[i+3]:Math.max(0,signal[i+k])*8));a.data[i+3]=255;}
    ctx.putImageData(a,0,0);await save(name,{kind:'capture',label:name,png:c.toDataURL('image/png')});
   }
  }
  await r.drawUpdate(frame,[{passId:'gi-composite',name:'ssgiStrength',values:[0]}]);await capture('offscreen-'+label+'-off');
  await r.drawUpdate(frame,[{passId:'gi-composite',name:'ssgiStrength',values:[1]}]);
  report.checks.push(label+' isolated screen GI and zero-GI captures');
 }
 await r.dispose();if(r.owned.size||report.errors.length)throw Error('GPU lifetime/errors');report.checks.push('GPU generations released');report.status='passed';
}catch(e){report.status='failed';report.failure=e.stack;try{await r?.dispose();}catch{}}
document.querySelector('#report').textContent=JSON.stringify(report);
