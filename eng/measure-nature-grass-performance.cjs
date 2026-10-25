const fs=require('fs'),path=require('path'),crypto=require('crypto'),assert=require('assert/strict');
const read=p=>JSON.parse(fs.readFileSync(p,'utf8').replace(/^\uFEFF/,''));
const sha=p=>crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');
const delay=ms=>new Promise(r=>setTimeout(r,ms));
if(process.argv[2]==='prepare'){
 const [,, ,output,settleRaw,...reports]=process.argv,settle=Number(settleRaw);assert(Number.isInteger(settle)&&settle>=0&&settle<=60000);fs.mkdirSync(output,{recursive:true});const provenance=[];
 for(let k=0;k<reports.length;k++){
  const labeled=reports[k].match(/^(baseline|previous|current)=(.+)$/),reportPath=labeled?labeled[2]:reports[k];
  const r=read(reportPath),label=labeled?labeled[1]:(reports.length===4?['v2','v4','shadow','current']:['v2','v4','current'])[k],run=r.runs.find(x=>x.runtime==='Wasm'),site=path.join(run.product,'site'),target=path.join(output,'sites',label);
  fs.cpSync(site,target,{recursive:true,force:false,errorOnExist:true});const file=path.join(target,'main.mjs'),original=fs.readFileSync(file,'utf8');
  const frozen=original.replace("canvas.focus();await step(now(),true);report.status='ready'","canvas.focus();testing=true;await step(0,true);report.status='ready'");assert.notEqual(frozen,original);
  fs.writeFileSync(file,frozen+`
globalThis.__grassCostProbe=async()=>{
 if(report.status!=='ready'||dead)throw Error('COST_NOT_READY');testing=true;input.cancel();await audio.unlock();audio.stop();await renderer.pending;
 const adapter=await navigator.gpu.requestAdapter(),info=adapter.info,result={label:${JSON.stringify(label)},width:canvas.width,height:canvas.height,adapter:{vendor:info.vendor,architecture:info.architecture,device:info.device,description:info.description,isFallbackAdapter:adapter.isFallbackAdapter},modes:{},conditions:[]};
 const measure=async(condition)=>{const modes={};for(const [name,mode] of [['near',0],['far',1]]){host.view(mode);await show(host.state());const f=renderer.frame();const start=performance.now();await renderer.renderer.measure(f);modes[name]={eye:f.uniform.slice(32,35),viewProjection:f.uniform.slice(0,16),windSeconds:f.uniform[50],tick:host.state().tick,elapsedMs:performance.now()-start,timing:structuredClone(renderer.report.gpuTiming)};}return {condition,atMs:performance.now(),modes};};
 await new Promise(r=>setTimeout(r,${settle}));result.conditions.push(await measure(${JSON.stringify(settle?'after-fixed-initialization-idle':'initial')}));result.modes=result.conditions[0].modes;
 ${k===reports.length-1?`const start=performance.now();const q=module._host_scene_verify();if(!q)throw Error('CPU_VERIFY');module._host_free(q);result.cpuVerificationMs=performance.now()-start;result.conditions.push(await measure('after-cpu-verification'));await new Promise(r=>setTimeout(r,10000));result.conditions.push(await measure('after-10s-idle'));`:''}
 await close();result.gpuFinal=renderer.report.ownedResources;result.logicalGpuBytes=renderer.report.logicalGpuBytes;result.audio=audio.inspect();result.errors=renderer.errors;return result;
};`);
  const changed=fs.readdirSync(site,{recursive:true}).filter(f=>fs.statSync(path.join(site,f)).isFile()&&sha(path.join(site,f))!==sha(path.join(target,f)));assert.deepEqual(changed,['main.mjs']);
  provenance.push({label,report:path.resolve(reportPath),sourceSite:site,diagnosticSite:path.resolve(target),onlyChangedFiles:changed,originalMainSha256:sha(path.join(site,'main.mjs')),diagnosticMainSha256:sha(file),engineGameWasmShadersSameByte:true});
 }
 fs.writeFileSync(path.join(output,'provenance.json'),JSON.stringify({scope:'same Chrome process; Tick0; same cameras; 880x424; warmup4/sample12; fixed initialization idle on every product; CPU verification and idle control on final product; physical GPU clocks unavailable',settleMilliseconds:settle,provenance},null,2));
}else (async()=>{
 const [profile,output,...urls]=process.argv.slice(2),port=fs.readFileSync(path.join(profile,'DevToolsActivePort'),'utf8').split(/\r?\n/)[0],target=(await(await fetch('http://127.0.0.1:'+port+'/json/list')).json()).find(t=>t.type==='page'&&t.url===urls[0]);assert(target);
 const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});let n=0;const pending=new Map();socket.addEventListener('message',e=>{const m=JSON.parse(e.data),p=pending.get(m.id);if(p){pending.delete(m.id);clearTimeout(p.timer);m.error?p.reject(Error(JSON.stringify(m.error))):p.resolve(m.result);}});
 const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++n,timer=setTimeout(()=>{pending.delete(id);reject(Error(method+' timeout'));},300000);pending.set(id,{resolve,reject,timer});socket.send(JSON.stringify({id,method,params}));});
 let closed=false;socket.addEventListener('close',()=>{closed=true;for(const p of pending.values()){clearTimeout(p.timer);p.reject(Error('CDP_CONNECTION_CLOSED'));}pending.clear();});
 const evaluate=async expression=>{if(closed)throw Error('CDP_CONNECTION_CLOSED');const r=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(JSON.stringify(r.exceptionDetails));return r.result.value;};const results=[];
 try{await send('Runtime.enable');for(let k=0;k<urls.length;k++){
  if(k)await send('Page.navigate',{url:urls[k]});let ready=false;for(let attempt=0;attempt<2400;attempt++){if(closed)throw Error('CDP_CONNECTION_CLOSED');try{ready=await evaluate('typeof __grassCostProbe==="function"&&JSON.parse(document.querySelector("#report").textContent).status==="ready"');if(ready)break;}catch{}await delay(50);}assert(ready,'diagnostic ready');
  const r=await evaluate('__grassCostProbe()');assert.equal(r.gpuFinal,0);assert.equal(r.audio.state,'closed');assert.equal(r.width,880);assert.equal(r.height,424);assert.deepEqual(r.errors,[]);
  for(const condition of r.conditions)for(const [mode,m] of Object.entries(condition.modes)){assert.equal(m.windSeconds,0);assert.equal(m.tick,0);assert.equal(m.timing.frames,12);assert.equal(m.timing.warmup,4);if(k){assert.deepEqual(m.eye,results[0].modes[mode].eye);assert.deepEqual(m.viewProjection,results[0].modes[mode].viewProjection);}}
  results.push(r);fs.writeFileSync(output,JSON.stringify({status:'running',sameChromeProcess:true,results},null,2));
 }fs.writeFileSync(output,JSON.stringify({status:'passed',sameChromeProcess:true,sequence:results.map(r=>r.label),results},null,2));console.log(JSON.stringify(results.map(r=>({label:r.label,extent:[r.width,r.height],conditions:r.conditions.map(c=>({condition:c.condition,near:c.modes.near.timing.stageSum,far:c.modes.far.timing.stageSum}))}))));
 }finally{socket.close();for(const p of pending.values()){clearTimeout(p.timer);p.reject(Error('CLOSED'));}}
})().catch(e=>{console.error(e);process.exitCode=1;});
