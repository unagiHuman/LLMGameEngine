const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),crypto=require('node:crypto');
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
(async()=>{
 const [profile,url,output,evidence]=process.argv.slice(2),port=fs.readFileSync(path.join(profile,'DevToolsActivePort'),'utf8').split(/\r?\n/)[0];
 const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json(),target=targets.find(t=>t.type==='page'&&t.url===url);assert(target,'own test page missing');
 const protocol=await(await fetch('http://127.0.0.1:'+port+'/json/protocol')).json();
 for(const method of ['Input.dispatchMouseEvent','Input.dispatchKeyEvent','Page.captureScreenshot']){const [domain,name]=method.split('.');assert(protocol.domains.find(d=>d.domain===domain)?.commands.some(c=>c.name===name),method);}
 const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
 let sequence=0;const pending=new Map(),errors=[],checks=[],shots=[];
 socket.addEventListener('message',event=>{const message=JSON.parse(event.data);if(message.id){const p=pending.get(message.id);if(p){pending.delete(message.id);clearTimeout(p.timer);message.error?p.reject(new Error(JSON.stringify(message.error))):p.resolve(message.result);}}else if(message.method==='Runtime.exceptionThrown')errors.push(message.params.exceptionDetails.exception?.description??JSON.stringify(message.params.exceptionDetails));});
 function send(method,params={}){const id=++sequence;return new Promise((resolve,reject)=>{const timer=setTimeout(()=>{pending.delete(id);reject(new Error('CDP_TIMEOUT: '+method));},15000);pending.set(id,{resolve,reject,timer});socket.send(JSON.stringify({id,method,params}));});}
 async function evaluate(expression){const result=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});assert(!result.exceptionDetails,JSON.stringify(result.exceptionDetails));return result.result.value;}
 async function state(){return evaluate('(()=>{let r;try{r=JSON.parse(document.querySelector("#report").textContent);}catch{}return {status:document.querySelector("#status")?.textContent,notice:document.querySelector("#notice")?.textContent,report:r};})()');}
 async function until(predicate,timeout=15000){const end=Date.now()+timeout;let s;do{s=await state();assert(!s.report?.errors?.length,JSON.stringify(s.report?.errors));if(predicate(s))return s;await delay(25);}while(Date.now()<end);throw new Error('UI_WAIT_TIMEOUT: '+JSON.stringify({status:s?.status,notice:s?.notice}));}
 async function rectangle(selector){return evaluate('(()=>{const e=document.querySelector('+JSON.stringify(selector)+');if(!e)throw new Error("MISSING_ELEMENT");const r=e.getBoundingClientRect();return {x:r.x,y:r.y,width:r.width,height:r.height,disabled:e.disabled};})()');}
 async function mouse(type,x,y,button='none',buttons=0){return send('Input.dispatchMouseEvent',{type,x,y,button,buttons,clickCount:type==='mouseMoved'?0:1});}
 async function click(selector){const r=await rectangle(selector);assert(!r.disabled,selector+' disabled');const x=r.x+r.width/2,y=r.y+r.height/2;await mouse('mouseMoved',x,y);await mouse('mousePressed',x,y,'left',1);await mouse('mouseReleased',x,y,'left',0);}
 async function key(type,key,code,vk){await send('Input.dispatchKeyEvent',{type,key,code,windowsVirtualKeyCode:vk,nativeVirtualKeyCode:vk});}
 async function capture(name){const r=await rectangle('canvas'),png=await send('Page.captureScreenshot',{format:'png',fromSurface:true,clip:{x:r.x,y:r.y,width:r.width,height:r.height,scale:1}}),bytes=Buffer.from(png.data,'base64');fs.writeFileSync(path.join(output,name+'.png'),bytes);const shot={name,sha256:crypto.createHash('sha256').update(bytes).digest('hex'),bytes:bytes.length};shots.push(shot);return shot;}
 function check(ok,label){assert(ok,label);checks.push(label);}
 try{
  await send('Runtime.enable');await send('Page.enable');await send('Emulation.setDeviceMetricsOverride',{width:1280,height:1200,deviceScaleFactor:1,mobile:false});await send('Page.bringToFront');
  await until(s=>s.report?.status==='ready'&&s.report?.gpu?.frames>0,90000);
  const adapter=await evaluate('(async()=>{const a=await navigator.gpu.requestAdapter();return {vendor:a.info.vendor,architecture:a.info.architecture,isFallbackAdapter:a.info.isFallbackAdapter??a.isFallbackAdapter??null};})()');check(adapter.isFallbackAdapter===false,'real GPU adapter without software fallback');
  await click('#near');await delay(800);const near=await until(s=>s.report?.lightLod?.meshes?.some(m=>m.objectId===2&&m.meshId==='sphere'));await capture('near');
  await click('#pause');await until(s=>s.report?.state?.paused===true);await delay(200);
  async function giCapture(name){const data=await evaluate('document.querySelector("canvas").toDataURL("image/png")'),bytes=Buffer.from(data.split(',')[1],'base64'),shot={name,sha256:crypto.createHash('sha256').update(bytes).digest('hex'),bytes:bytes.length,method:'actual WebGPU canvas.toDataURL'};fs.writeFileSync(path.join(output,name+'.png'),bytes);shots.push(shot);return shot;}
  await click('#temporal');await delay(150);check(await evaluate("document.querySelector('#temporal').textContent==='蓄積 OFF'"),'trusted temporal accumulation toggle reaches static reference mode');
  const externalOn=await giCapture('offscreen-control-on');await click('#offscreen');await delay(150);const externalOff=await giCapture('offscreen-control-off');check(externalOn.sha256!==externalOff.sha256,'trusted offscreen toggle changes actual paused GPU pixels');await click('#offscreen');await delay(150);const externalRestored=await giCapture('offscreen-control-restored');check(externalOn.sha256===externalRestored.sha256,'trusted offscreen restoration reproduces exact paused GPU pixels');
  const importanceOn=await giCapture('importance-control-on');await click('#sampling');await delay(150);const importanceOff=await giCapture('importance-control-off');check(importanceOn.sha256!==importanceOff.sha256,'trusted importance sampling toggle changes actual paused GPU pixels');await click('#sampling');await delay(150);const importanceRestored=await giCapture('importance-control-restored');check(importanceOn.sha256===importanceRestored.sha256,'trusted importance restoration reproduces exact paused GPU pixels');
  const giOn=await giCapture('gi-control-on');await click('#gi');await until(s=>s.notice==='SSGI OFF');await delay(150);const giOff=await giCapture('gi-control-off');
  check(giOn.sha256!==giOff.sha256,'trusted SSGI button changes actual GPU canvas pixels while game time is paused');
  await click('#gi');await until(s=>s.notice==='SSGI ON');await delay(150);const giRestored=await giCapture('gi-control-restored');
  check(giOn.sha256===giRestored.sha256,'trusted SSGI restoration reproduces exact paused GPU canvas');
  await click('#pause');await until(s=>s.report?.state?.paused===false);
  await click('#far');await delay(800);const far=await until(s=>s.report?.lightLod?.meshes?.some(m=>m.objectId===2&&m.meshId==='sphere-low'));await capture('far');check(JSON.stringify(near.report.state.eye)!==JSON.stringify(far.report.state.eye),'trusted near and far button input changes camera and settled LOD');
  await click('#near');await delay(800);await until(s=>s.report?.lightLod?.meshes?.some(m=>m.objectId===2&&m.meshId==='sphere'));
  await click('canvas');await delay(1100);const before=await state(),r=await rectangle('canvas'),x=r.x+r.width/2,y=r.y+r.height/2;
  await mouse('mouseMoved',x,y);await mouse('mousePressed',x,y,'right',2);for(let i=1;i<=6;i++){await mouse('mouseMoved',x+i*12,y-i*2,'none',2);await delay(30);}await mouse('mouseReleased',x+72,y-12,'right',0);
  await key('keyDown','w','KeyW',87);await delay(350);await key('keyUp','w','KeyW',87);await delay(1100);const after=await state();await capture('mouse-move');
  check(after.report.trusted.pointers>before.report.trusted.pointers&&after.report.trusted.keys>before.report.trusted.keys,'browser-generated trusted mouse and keyboard events reach canvas');
  check(after.report.state.yaw!==before.report.state.yaw&&after.report.state.eye.some((v,i)=>Math.abs(v-before.report.state.eye[i])>.1),'trusted right drag and WASD move the actual camera');
  const paths=[];let middleFound=false;
  for(let attempt=0;attempt<3&&!middleFound;attempt++){
   await click('#band-near');await delay(500);let band=await until(s=>Math.abs((s.report?.state?.eye?.[2]??0)-15)<.01&&s.report?.lightLod?.meshes?.some(m=>m.objectId===2&&m.meshId==='sphere'&&!m.crossfade));
   const text=JSON.stringify(band.report);band=await until(s=>JSON.stringify(s.report)!==text&&Math.abs((s.report?.state?.eye?.[2]??0)-15)<.01);await delay(730);
   await key('keyDown','s','KeyS',83);const start=Date.now();let previous='';
   while(Date.now()-start<2400&&!middleFound){const s=await state(),m=s.report?.lightLod?.meshes?.find(m=>m.objectId===2),sample={attempt,eye:s.report?.state?.eye,mesh:m?.meshId,weight:m?.crossfade?.weight??null};const encoded=JSON.stringify(sample);if(encoded!==previous){paths.push(sample);previous=encoded;}if(sample.weight>0&&sample.weight<1)middleFound=true;await delay(15);}
   await key('keyUp','s','KeyS',83);await delay(1100);
  }
  const crossed=await state();check(middleFound&&crossed.report.state.eye[2]>16&&crossed.report.lightLod.meshes.find(m=>m.objectId===2).meshId===(crossed.report.state.eye[2]>=26?'sphere-low':'sphere-medium'),'trusted backward key path observes an intermediate LOD weight and settles at its measured distance');await capture('boundary-after');
  await click('#crossfade-demo');const phases=[];let last='';const end=Date.now()+6000;
  while(Date.now()<end&&phases.length<5){const s=await state(),match=/^LOD遷移 (0|25|50|75|100)%$/.exec(s.notice??'');if(match&&s.notice!==last){const weight=Number(match[1]);phases.push({weight,...await capture('ui-fade-'+weight)});last=s.notice;}await delay(15);}
  check(JSON.stringify(phases.map(p=>p.weight))===JSON.stringify([0,25,50,75,100])&&new Set(phases.map(p=>p.sha256)).size===5,'trusted slow-demo button displays all five distinct transition stages');
  await delay(600);const continued=await state();await delay(1100);const resumed=await state();check(resumed.report.gpu.frames>continued.report.gpu.frames&&resumed.report.errors.length===0,'normal draw loop resumes after slow demo without clock or GPU errors');
  await click('#dispose');const closed=await until(s=>s.report?.disposed===true&&s.report?.audio?.state==='closed');let disposal;for(let i=0;i<40;i++){const f=fs.readdirSync(evidence).find(n=>n.endsWith('browser-disposed.json'));if(f){disposal=JSON.parse(fs.readFileSync(path.join(evidence,f),'utf8')).report;break;}await delay(25);}
  check(disposal?.gpu?.resources===0&&disposal?.audio?.state==='closed'&&errors.length===0,'trusted dispose button closes audio and releases all GPU owners');
  fs.writeFileSync(path.join(output,'report.json'),JSON.stringify({status:'passed',checks,adapter,input:'Chrome DevTools Input domain, browser-generated isTrusted events; no DOM dispatchEvent',physicalDevice:false,trusted:closed.report.trusted,before:before.report.state,after:after.report.state,paths,phases,shots,errors,gpuFinal:disposal.gpu.resources,audioFinal:disposal.audio.state},null,2));
  console.log(JSON.stringify({status:'passed',checks:checks.length,trusted:closed.report.trusted,weights:paths.filter(p=>p.weight>0&&p.weight<1).map(p=>p.weight),phases:phases.map(p=>p.weight)}));
 }catch(e){const observed=await state().catch(()=>null);fs.writeFileSync(path.join(output,'failure.json'),JSON.stringify({status:'failed',error:e.message,checks,shots,errors,observed},null,2));throw e;}
 finally{socket.close();for(const p of pending.values()){clearTimeout(p.timer);p.reject(new Error('CLOSED'));}pending.clear();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
