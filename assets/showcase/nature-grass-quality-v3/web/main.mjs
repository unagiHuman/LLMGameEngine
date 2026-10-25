import {WasmGameHost,BrowserHostInput,BrowserHostAudio} from './game-host.mjs';
import {HostLabRenderer} from './gpu-scene.mjs';
const canvas=document.querySelector('canvas'),status=document.querySelector('#status'),hud=document.querySelector('#hud'),notice=document.querySelector('#notice');
const report={status:'loading',runtime:'NativeAOT-LLVM / browser-wasm',errors:[],checks:[],captures:[],trusted:{keys:0,pointers:0}};
let host,input,audio,renderer,module,dead=false,testing=false,paused=false,lastTime=0,lastState,closing;
const now=()=>lastTime=Math.max(lastTime,Math.floor(performance.now()*1000));
const refresh=()=>{report.state=lastState;document.querySelector('#report').textContent=JSON.stringify({...report,audio:audio?.inspect(),terrain:renderer?.report.terrain,gpu:renderer?{frames:renderer.frames,readbacks:renderer.readbacks,errors:renderer.errors}:null},null,2);};
const evidence=async data=>{const r=await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});if(!r.ok)throw new Error('EVIDENCE '+r.status);};
async function close(){if(closing)return closing;dead=true;closing=(async()=>{input?.dispose();await renderer?.pending?.catch(()=>{});await audio?.dispose();await renderer?.dispose();host?.dispose();report.disposed=true;for(const b of document.querySelectorAll('button'))if(b.id!=='restart')b.disabled=true;refresh();})();return closing;}
function fail(e){report.status='failed';report.errors.push(e.stack??String(e));status.textContent='停止: '+e.message;void close().finally(()=>evidence({kind:'report',label:'browser-failure',report}).catch(()=>{}));refresh();}
async function show(s){lastState=s;await renderer.draw();hud.textContent=`${s.walking?'接地歩行':'遠景の自由移動'}  | 足元 ${(s.footYmm/1000).toFixed(3)} m | X ${(s.xmm/1000).toFixed(2)} / Z ${(s.zmm/1000).toFixed(2)} m | Tick ${s.tick}`;refresh();return s;}
async function step(t=now(),active){lastTime=Math.max(lastTime,t);const s=host.advance(input.take(t,paused,active));audio.pump(!s.paused);return show(s);}
async function capture(label){await renderer.draw();await evidence({kind:'capture',label,png:await renderer.capture(),state:host.state()});report.captures.push(label);}
async function dispose(){await close();status.textContent='終了・解放済み';await evidence({kind:'report',label:'browser-disposed',report:{...report,audio:audio.inspect(),gpu:{resources:renderer.report.ownedResources,logicalGpuBytes:renderer.report.logicalGpuBytes,errors:renderer.errors}}});}
async function verify(){
 if(testing||dead)return;testing=true;input.cancel();audio.stop();await renderer.pending;const saved=host.save();let cpuRoots;const check=(ok,label)=>{if(!ok)throw new Error('N2_BROWSER '+label);report.checks.push(label);};
 try{
  const q=module._host_verify();check(!!q,'actual compiled C# Host verification');try{report.host=JSON.parse(module.UTF8ToString(q));check(report.host.status==='passed'&&report.host.checks.length===31,'portable host input save PCM checks pass');}finally{module._host_free(q);}
  report.scene=renderer.text('_host_scene_verify');check(report.scene.status==='passed','compiled height mesh seams slope walk restore checks pass');const packedRoots=Uint8Array.from(atob(report.scene.gpuRoots),c=>c.charCodeAt(0)),words=new Uint32Array(packedRoots.buffer);cpuRoots=Array.from({length:words.length/8},(_,i)=>Array.from(words.slice(i*8,i*8+8)));
  host.view(0);await show(host.state());await capture('near');const ids=await renderer.inspectObjectIds();check(Object.entries(ids).filter(([id])=>Number(id)>0).reduce((a,[,v])=>a+v,0)>canvas.width*canvas.height*.35,'near camera sees actual terrain pixels');
  report.gpuTimes={};await renderer.renderer.measure(renderer.frame());report.gpuTimes.near=structuredClone(renderer.report.gpuTiming);check(report.gpuTimes.near.supported&&report.gpuTimes.near.frames===12,'near GPU timestamp warmup4 sample12');
  host.view(1);await show(host.state());const farPacket=renderer.frame();await capture('far');const farIds=await renderer.inspectObjectIds();report.farGrassPixels=Object.entries(farIds).filter(([id])=>Number(id)>=0x10000000&&Number(id)<0x30000000).reduce((n,[,v])=>n+v,0);check(renderer.report.terrain.meshes.some(m=>m.meshId.endsWith('-coarse'))&&report.farGrassPixels>10,'far camera uses coarse terrain and visible grass pixels');await renderer.renderer.measure(renderer.frame());report.gpuTimes.far=structuredClone(renderer.report.gpuTiming);check(report.gpuTimes.far.supported&&report.gpuTimes.far.frames===12,'far GPU timestamp warmup4 sample12');
  host.view(0);let t=now()+1000;host.advance({timestamp:t,width:canvas.width,height:canvas.height,active:true,paused:false,controls:[],pointers:[]});const before=host.state(),walk=[];
  for(let i=1;i<=100;i++){const s=host.advance({timestamp:t+i*15625,width:canvas.width,height:canvas.height,active:true,paused:false,controls:i===1?[{source:0,control:'KeyW',value:1}]:[],pointers:[]});if(i%10===0)walk.push(s);}
  lastTime=t+100*15625;lastState=host.state();report.walk=walk;check(lastState.walking&&lastState.zmm<0&&lastState.footYmm!==before.footYmm,'W walking crosses patch seam with changing ground elevation');check(walk.every(s=>Math.abs(s.eye[1]-(s.footYmm+1700)/1000)<.00001),'each walked eye stays 1.7m over shared triangle ground');await show(lastState);await capture('mouse-move');
  const checkpoint=host.save();host.advance({timestamp:lastTime=now()+15625,width:canvas.width,height:canvas.height,active:true,paused:false,controls:[],pointers:[]});host.restore(checkpoint,lastTime=now()+15625);check(host.save()===checkpoint,'actual WASM walking checkpoint restores exact pose');
  const r=renderer.renderer,accepted=renderer.frame();
  const readGrass=async()=>{const capacity=cpuRoots.length,result={roots:new Uint32Array(capacity*8),instances:new Float32Array(capacity*8*40),arguments:[]};for(let first=0;first<capacity;first+=1024){const count=Math.min(1024,capacity-first),p=await r.readGrassPopulation(first,count);result.roots.set(p.roots,first*8);for(let b=0;b<8;b++)result.instances.set(p.instances.slice(b*count*40,(b+1)*count*40),(b*capacity+first)*40);result.arguments=p.arguments;}return result;};await r.drawUpdate(accepted);const pixelBefore=await renderer.capture();let refused=false;const invalid=structuredClone(accepted);invalid.uniform[0]=null;try{await r.drawUpdate(invalid);}catch{refused=true;}check(refused,'invalid frame refused by actual GPU adapter');await r.drawUpdate(accepted);check(await renderer.capture()===pixelBefore,'rejected frame retains accepted terrain pixels');
  host.advance({timestamp:lastTime=now()+50000,width:canvas.width,height:canvas.height,active:true,paused:false,controls:[{source:0,control:'KeyW',value:0}],pointers:[]});
  r.options.grassPopulationEnabled=false;const base=renderer.frame(),tree=base.instances.find(i=>i.objectId>=2000&&i.objectId<3000);
  const caster=(f,opaque)=>({...structuredClone(f),instances:f.instances.map(i=>({...i,castShadow:i.objectId===tree.objectId,materialId:opaque&&i.objectId===tree.objectId?'bark':i.materialId}))});
  await r.drawUpdate(caster(base,false));const cutout=await r.readShadow('sun-shadow');
  await r.drawUpdate(caster(base,true));const solid=await r.readShadow('sun-shadow');let holes=0,covered=0;for(let i=0;i<cutout.length;i++){if(cutout[i]===1&&solid[i]<1)holes++;if(cutout[i]<1)covered++;}
  check(holes>10&&covered>10,'actual masked shadow has leaf holes while opaque card fills them');
  await r.drawUpdate(base);const windBefore=await renderer.capture();
  const windStart=lastTime+125000;for(let i=0;i<8;i++)host.advance({timestamp:lastTime=windStart+i*125000,width:canvas.width,height:canvas.height,active:true,paused:false,controls:[],pointers:[]});
  const moving=renderer.frame();await r.drawUpdate(caster(moving,false));const wind=await r.readShadow('sun-shadow');let changed=0;for(let i=0;i<wind.length;i++)if(wind[i]!==cutout[i])changed++;
  check(changed>10,'actual caster depth follows the same host-clock plant wind');await r.drawUpdate(moving);check(await renderer.capture()!==windBefore,'wind changes real foliage pixels at fixed camera');report.vegetation={holes,covered,windShadowChanged:changed,plants:base.instances.length,treeMesh:tree.meshId};
  await r.drawUpdate(base);const counts=await renderer.inspectObjectIds(),visible=Object.entries(counts).filter(([id])=>Number(id)>=2000&&Number(id)<3000).sort((a,b)=>b[1]-a[1])[0][0];
  const probe={...base.instances.find(i=>i.objectId===Number(visible)),materialId:'pine-detail'},transition=[];let middleIds,middleShadow;
  for(const distance of [60,84,96,108,130,96]){
    const frame=structuredClone(base);frame.instances=[probe];frame.uniform[32]=probe.values[12]+distance;frame.uniform[34]=probe.values[14];await r.drawUpdate(frame);
    const color=await renderer.inspectObjectIds(),shadow=await r.readShadow('sun-shadow');transition.push({distance,color:color[probe.objectId]??0,shadow:shadow.reduce((n,v)=>n+Number(v<1),0)});
    if(distance===96&&middleIds===undefined){middleIds=JSON.stringify(color);middleShadow=shadow;}
    else if(distance===96)check(middleIds===JSON.stringify(color)&&middleShadow.every((v,i)=>v===shadow[i]),'reversing observer distance restores exact foliage identity and shadow');
  }
  check(transition.slice(0,4).every((v,i)=>v.color>=transition[i+1].color&&v.shadow>=transition[i+1].shadow)&&transition[0].color>transition[2].color&&transition[2].color>0&&transition[0].shadow>transition[2].shadow&&transition[2].shadow>0&&transition[4].color===0&&transition[4].shadow===0,'fixed-camera nested detail fades monotonically in color and fixed-projection shadow');
  report.transition=transition;await r.drawUpdate(moving);
  host.view(0);await show(host.state());r.options.grassPopulationEnabled=true;r.options.grassFrustumCulling=true;const g0=structuredClone(renderer.frame());g0.uniform[50]=0;const g1=structuredClone(g0);g1.uniform[50]=1;
  await r.drawUpdate(g0);const gp=await renderer.capture(),gs=await r.readShadow('sun-shadow'),selected=await readGrass();
  const grassCounts=x=>Array.from({length:8},(_,b)=>x.arguments[b*5+1]);
  const expected=cpuRoots;let rootsMatch=selected.roots.length===expected.length*8;for(let i=0;i<expected.length;i++)for(let k=0;k<8;k++)rootsMatch&&=selected.roots[i*8+k]===(expected[i][k]>>>0);
  check(rootsMatch,'GPU computes exact seeded integer root placement and path/slope exclusions against independent C# reference');
  r.options.grassFrustumCulling=false;await r.drawUpdate(g0);const full=await readGrass(),fullShadow=await r.readShadow('sun-shadow');const sc=grassCounts(selected),uc=grassCounts(full);
  const bits=new Uint32Array(selected.instances.buffer);let stable=true;for(let b=0;b<8;b++){let previous=0;stable&&=sc[b]<=uc[b]&&sc[b]<=expected.length&&selected.arguments[b*5]>0&&selected.arguments.slice(b*5+2,b*5+5).every(x=>x===0);for(let n=0;n<sc[b];n++){const id=bits[(b*expected.length+n)*40+36];stable&&=id>previous;previous=id;}}
  check(stable&&sc.slice(0,4).reduce((a,b)=>a+b,0)<uc.slice(0,4).reduce((a,b)=>a+b,0)&&await renderer.capture()===gp&&gs.every((v,i)=>v===fullShadow[i]),'stable GPU compaction reduces real instances while camera/light frustum selection preserves exact color and shadow pixels');
  r.options.grassFrustumCulling=true;await r.drawUpdate(farPacket);const farData=await readGrass();check(grassCounts(farData).slice(4).some(x=>x>0),'far camera window retains world-fixed grass in the independent light list');
  const stableRoots=new Map();for(let i=0;i<selected.roots.length;i+=8)if(selected.roots[i+6])stableRoots.set(selected.roots[i],selected.roots.slice(i,i+8));let overlapCount=0;
  for(const [dx,dz] of [[2.1,-2.1],[22,-18],[-30,-32]]){const shifted=structuredClone(g0);shifted.uniform[32]+=dx;shifted.uniform[34]+=dz;await r.drawUpdate(shifted);const data=await readGrass();for(let i=0;i<data.roots.length;i+=8)if(data.roots[i+6]&&stableRoots.has(data.roots[i])){if(JSON.stringify(stableRoots.get(data.roots[i]))!==JSON.stringify(data.roots.slice(i,i+8)))throw new Error('GPU_GRASS_WINDOW_OVERLAP');overlapCount++;}}
  if(overlapCount<1000)throw new Error('GPU_GRASS_WINDOW_OVERLAP_EMPTY');report.windowOverlap={status:'passed',exactRoots:overlapCount};
  await r.drawUpdate(g1);const moved=await renderer.capture(),movedShadow=await r.readShadow('sun-shadow'),windData=await readGrass();let changedGrassShadow=0;for(let i=0;i<gs.length;i++)if(gs[i]!==movedShadow[i])changedGrassShadow++;
  report.windProof={startSeconds:g0.uniform[50],endSeconds:g1.uniform[50],pixelsChanged:moved!==gp,shadowChanged:changedGrassShadow,rootsExact:selected.roots.every((v,i)=>v===windData.roots[i]),argumentsExact:selected.arguments.every((v,i)=>v===windData.arguments[i]),instancesExact:selected.instances.every((v,i)=>v===windData.instances[i])};
  check(moved!==gp&&changedGrassShadow>10&&selected.roots.every((v,i)=>v===windData.roots[i])&&selected.arguments.every((v,i)=>v===windData.arguments[i])&&selected.instances.every((v,i)=>v===windData.instances[i]),'GPU vertex wind alone moves blades and shadow while placement/compacted matrices/indirect counts remain exact');
  const badGrass=structuredClone(g1);badGrass.instances[0].objectId=0x10000001;let badRejected=false;try{await r.drawUpdate(badGrass);}catch{badRejected=true;}check(badRejected&&await renderer.capture()===moved,'reserved generated ID collision rejects before drawing and retains accepted pixels');
  report.gpuGrass={capacity:expected.length,activeRoots:expected.filter(x=>x[6]).length,selectedCounts:sc,unculledCounts:uc,colorDrawCalls:4,shadowDrawCalls:4,rootsMatchCpuReference:true,stableCompaction:true,frustumPixelsExact:true,farGrassPresent:true,windOnlyStaticInstances:true,windShadowChanged:changedGrassShadow,normalGrassReadbackBytes:0,rejectionHeld:true};await r.drawUpdate(moving);
  check(renderer.errors.length===0,'no uncaptured WebGPU validation errors');report.status='passed';notice.textContent=`植生の検証 ${report.checks.length} 条件 passed`;await evidence({kind:'report',label:'browser-selftest',report:{...report,audio:audio.inspect(),gpu:renderer.report}});
 }catch(e){fail(e);throw e;}finally{if(!dead){host.restore(saved,lastTime=now()+20000);input.cancel();testing=false;await show(host.state());}}
}
async function main(){
 module=await globalThis.createHostLab();host=new WasmGameHost(module);renderer=new HostLabRenderer(module);await renderer.initialize(canvas);audio=new BrowserHostAudio(frames=>host.pcm(frames));
 input=new BrowserHostInput(canvas,{gesture:()=>audio.unlock().catch(fail),cancelled:()=>{if(!dead&&!testing)step(now(),false).catch(fail);audio.stop();}});
 for(const type of ['keydown','keyup'])canvas.addEventListener(type,e=>{if(e.isTrusted)report.trusted.keys++;});for(const type of ['pointerdown','pointermove','pointerup'])canvas.addEventListener(type,e=>{if(e.isTrusted)report.trusted.pointers++;});
 for(const [id,mode] of [['near',0],['far',1]])document.querySelector('#'+id).onclick=async()=>{if(testing||dead)return;input.cancel();host.view(mode);await show(host.state());canvas.focus();};
 document.querySelector('#pause').onclick=()=>{paused=!paused;input.cancel();step(now(),false).catch(fail);document.querySelector('#pause').textContent=paused?'再開':'一時停止';canvas.focus();};
 document.querySelector('#save').onclick=()=>{localStorage.setItem('LLMGameEngine.NatureN2.v1',host.save());notice.textContent='接地位置・視点を保存しました';canvas.focus();};
 document.querySelector('#restore').onclick=async()=>{try{const s=localStorage.getItem('LLMGameEngine.NatureN2.v1');if(!s)throw new Error('保存がありません');host.restore(s,now());input.cancel();await show(host.state());notice.textContent='接地位置・視点を復元しました';}catch(e){notice.textContent=e.message;}canvas.focus();};
 document.querySelector('#verify').onclick=()=>verify().catch(fail);document.querySelector('#dispose').onclick=()=>dispose().catch(fail);document.querySelector('#restart').onclick=()=>location.reload();
 canvas.focus();await step(now(),true);report.status='ready';status.textContent='実WASM / 地形上の歩行';refresh();
 if(new URLSearchParams(location.search).get('selfTest')==='1'){await verify();await dispose();return;}
 async function frame(){if(dead)return;if(!testing)try{await step();}catch(e){fail(e);}requestAnimationFrame(frame);}requestAnimationFrame(frame);
}
main().catch(fail);
