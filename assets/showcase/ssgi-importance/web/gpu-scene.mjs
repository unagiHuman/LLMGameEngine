import {WebGpuAuthoringRenderer,allocationBudget} from './engine/webgpu-authoring.mjs';
import {validateScenePacket} from './engine/webgpu-scene.mjs';
class SurfaceRenderer extends WebGpuAuthoringRenderer { async fetch(url,json=false){if(url==='meshes.json')return [];return super.fetch(url,json);} }
export function validateSurfacePlan(actual,expected){
  function same(a,b){if(typeof a==='number'&&typeof b==='number')return Number.isFinite(a)&&Number.isFinite(b)&&Math.abs(a-b)<=3e-5+3e-6*Math.max(Math.abs(a),Math.abs(b));if(a===null||b===null||typeof a!=='object'||typeof b!=='object')return a===b;const keys=Object.keys(a);return keys.length===Object.keys(b).length&&keys.every(k=>Object.hasOwn(b,k)&&same(a[k],b[k]));}
  if(!same(actual,expected))throw new Error('SURFACE_SHADER_PRODUCTS_OUTDATED: recook the SDK for this authoring plan');
}
export class HostLabRenderer {
  constructor(module){this.module=module;this.giEnabled=true;this.offscreenEnabled=true;this.importanceEnabled=true;this.temporalEnabled=true;this.report={};this.frames=0;this.readbacks=0;this.errors=[];}
  text(name,...args){const pointer=this.module[name](...args);if(!pointer)throw new Error(this.module.UTF8ToString(this.module._host_error()));return JSON.parse(this.module.UTF8ToString(pointer));}
  setLightBasis(basis){const bytes=new TextEncoder().encode(JSON.stringify(basis)),m=this.module,p=m._host_alloc(bytes.length);if(!p)throw new Error('LIGHT_BASIS_ALLOC');try{m.HEAPU8.set(bytes,p);if(m._host_scene_light_basis(p,bytes.length)!==1)throw new Error(m.UTF8ToString(m._host_error()));}finally{m._host_free(p);}}
  async initialize(canvas){
    this.canvas=canvas;this.manifest=await (await fetch('./plan/authoring.manifest.json')).json();validateSurfacePlan(this.text('_host_scene_plan'),this.manifest.plan);
    this.renderer=new SurfaceRenderer(canvas,this.report,{reuseLayerRaster:true,diagnosticShadows:true});await this.renderer.initialize();this.errors=this.report.errors;
    const r=this.renderer,native=[r.width,r.height],scene=await validateScenePacket(this.text('_host_scene'));
    // Reserve room for accepted + candidate owners under the existing 256 MiB transaction cap.
    // Keep the display aspect; report the actual render target rather than raising the cap.
    const fits=(w,h)=>{try{const b=allocationBudget(this.manifest,w,h,r.device,scene.logicalBytes,[],false);return b.owned*2+w*h*20+scene.logicalBytes*2+5336+8*1024*1024<=this.manifest.transactionOwnedByteBudget;}catch(e){if(/BUFFER_LIMIT|ARENA_LIMIT/.test(e.message))return false;throw e;}};
    let w=native[0],h=native[1],scale=1;while(!fits(w,h)){scale*=.95;w=Math.max(8,Math.floor(native[0]*scale/8)*8);h=Math.max(8,Math.floor(native[1]*scale/8)*8);if(scale<.1)throw new Error('RELOAD_RENDER_TARGET_BUDGET');}
    if(w!==native[0]||h!==native[1]){r.options.renderSize=[w,h];r.resize();}
    this.report.renderTarget={native,actual:[w,h],reason:'accepted and candidate generations within unchanged transaction budget'};
    await this.reload('./reloads/current/');
  }
  frame(){const live=this.text('_host_scene_frame',this.canvas.width,this.canvas.height);if(!this.reloadFrame)return live;const base=structuredClone(this.reloadFrame);base.uniform=live.uniform;if(live.motion!==undefined)base.motion=live.motion;else delete base.motion;base.clear=live.clear;base.instances=base.instances.map(i=>{const current=live.instances.find(j=>j.objectId===i.objectId);if(current){i.motionIdentity=current.motionIdentity;i.sourceEntityId=current.sourceEntityId;i.meshId=current.meshId;i.crossfade=current.crossfade;if(i.meshId==='box')i.values[13]+=current.values[13]-1;i.castShadow=i.castShadow&&current.castShadow;if(i.materialId==='sphere-material'&&current.values[33]>.9){i.values[32]=0;i.values[33]=.95;}}return i;});return base;}
  reactiveGeometry(frame,previous){
    const definitions=this.renderer.sceneAssets.meshDefinitions;
    const geometry=frame.instances.map(i=>{
      const meshes=[i.meshId,...(i.crossfade?[i.crossfade.previousMeshId]:[])],lo=[Infinity,Infinity,Infinity],hi=[-Infinity,-Infinity,-Infinity],m=i.values;
      for(const name of meshes){const mesh=definitions.get(name);for(let v=0;v<mesh.vertices.length;v+=8)for(let c=0;c<3;c++){const p=mesh.vertices[v]*m[c]+mesh.vertices[v+1]*m[c+4]+mesh.vertices[v+2]*m[c+8]+m[c+12];lo[c]=Math.min(lo[c],p);hi[c]=Math.max(hi[c],p);}}
      return {id:i.objectId,key:JSON.stringify([i.sourceEntityId,i.motionIdentity,meshes.map(m=>this.renderer.sceneAssets.motionMeshHashes.get(m)),i.materialId,i.values.slice(0,16),i.castShadow,i.crossfade]),lo,hi,fade:i.crossfade!=null,shadow:i.castShadow};
    });
    let shadowChanged=false;const regions=[],old=new Map(previous?.map(i=>[i.id,i])||[]),next=new Map(geometry.map(i=>[i.id,i]));
    if(previous)for(const id of new Set([...old.keys(),...next.keys()])){const a=old.get(id),b=next.get(id);if(a?.key===b?.key&&!b?.fade)continue;shadowChanged ||= !!a?.shadow||!!b?.shadow;
      regions.push({lo:[0,1,2].map(c=>Math.min((a||b).lo[c],(b||a).lo[c])-8.3),hi:[0,1,2].map(c=>Math.max((a||b).hi[c],(b||a).hi[c])+8.3)});}
    const reset=!previous||regions.length>4||shadowChanged,updates=[];for(let i=0;i<4;i++){const r=!reset&&regions[i];for(const [j,v] of (r?[...r.lo,1,...r.hi,1]:[0,0,0,0,0,0,0,0]).entries())updates.push({passId:'gi-temporal',name:'ssgiR'+(i*8+j),values:[v]});}
    return {geometry,regions,reset,updates};
  }
  temporalValues(frame,lights,reset=false,hostTick){
    const old=this.temporal,w=this.renderer.width,h=this.renderer.height,u=frame.uniform;
    const binding=frame.motion?.binding||{},tick=hostTick??binding.tick??old?.tick??0,key=JSON.stringify([this.generation,lights,u.slice(16,32),u.slice(40),{...binding,tick:0},this.giEnabled,this.offscreenEnabled,this.importanceEnabled]);
    const eye=u.slice(32,35),direction=u.slice(36,39),distance=old?Math.hypot(...eye.map((v,i)=>v-old.eye[i])):Infinity,dot=old?direction.reduce((v,x,i)=>v+x*old.direction[i],0):0;
    const reactive=this.reactiveGeometry(frame,old?.geometry);
    const reuse=this.temporalEnabled&&!reset&&!reactive.reset&&!!old&&old.w===w&&old.h===h&&old.key===key&&tick>=(old.tick??0)&&!frame.motion?.resetReason&&distance<=2&&dot>.9;
    const updates=[{passId:'gi-offscreen',name:'ssgiOffscreenSampling',values:[this.importanceEnabled?1:0]},{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[this.offscreenEnabled?1:0]},{passId:'gi-offscreen',name:'ssgiPhase',values:[reuse?(old.phase||0):0]},{passId:"gi-trace",name:"ssgiDepthSkip",values:[2]},{passId:"gi-trace",name:"ssgiTraversal",values:[1]},...reactive.updates,{passId:'gi-temporal',name:'ssgiReuse',values:[reuse?1:0]},{passId:'gi-trace',name:'ssgiPhase',values:[reuse?(old.phase||0):0]}];
    return {updates,next:{eye,direction,key,w,h,tick,geometry:reactive.geometry,phase:reuse?((old.phase||0)+1)%64:1,frames:(old?.frames||0)+1},reuse,reactiveRegions:reactive.regions.length};
  }
  draw(hostState){const run=async()=>{const frame=this.frame();if(this.canvas.width!==this.renderer.width||this.canvas.height!==this.renderer.height)await this.renderer.resizeTo(this.canvas.width,this.canvas.height,frame);const lights=this.text('_host_scene_lights'),temporal=this.temporalValues(frame,lights,false,hostState?.tick);await this.renderer.drawUpdate(frame,[{passId:'gi-composite',name:'ssgiStrength',values:[this.giEnabled?1:0]},...temporal.updates],true,[],this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:lights})));this.temporal=temporal.next;this.report.temporal={reuse:temporal.reuse,reactiveRegions:temporal.reactiveRegions,motion:this.renderer.inspectMotion(),frames:temporal.next.frames,histories:this.renderer.inspectHistory()};this.report.lightLod={lights,meshes:frame.instances.map(i=>({objectId:i.objectId,meshId:i.meshId,crossfade:i.crossfade??null}))};this.frames=this.report.frames;};this.pending=(this.pending??Promise.resolve()).catch(()=>{}).then(run);return this.pending;}
  // The queue includes both draw and reload, including rejection. A failed candidate cannot poison future frames.
  reload(directory){const run=async()=>{
    const url=new URL(directory,document.baseURI);if(url.origin!==location.origin||url.search||url.hash)throw new Error('RELOAD_ORIGIN');if(!url.pathname.endsWith('/'))url.pathname+='/';
    const response=await fetch(new URL('reload.json',url),{cache:'no-store'});if(!response.ok)throw new Error('RELOAD_RECEIPT');const receipt=await response.json();
    if(receipt.schemaVersion!==1||receipt.contract!=='game-render-reload-v1'||!Array.isArray(receipt.files)||receipt.files.length<4||receipt.files.length>512)throw new Error('RELOAD_SCHEMA');
    const bytes=new Map(),lines=[];let total=0;const hash=async value=>Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',value)),b=>b.toString(16).padStart(2,'0')).join('');
    for(const f of receipt.files){if(typeof f.path!=='string'||f.path.includes('\\')||f.path.split('/').some(p=>!p||p==='.'||p==='..')||bytes.has(f.path)||!Number.isSafeInteger(f.bytes)||f.bytes<0||(total+=f.bytes)>128*1024*1024)throw new Error('RELOAD_BOUNDS');const target=new URL(f.path,url);if(target.origin!==url.origin||!target.pathname.startsWith(url.pathname))throw new Error('RELOAD_PATH');const r=await fetch(target,{cache:'no-store'});if(!r.ok)throw new Error('RELOAD_MISSING');const data=await r.arrayBuffer();if(data.byteLength!==f.bytes||await hash(data)!==f.sha256)throw new Error('RELOAD_HASH');bytes.set(f.path,data);lines.push(`${f.path}|${f.bytes}|${f.sha256}`);}
    if(await hash(new TextEncoder().encode(lines.join('\n')))!==receipt.generation)throw new Error('RELOAD_GENERATION');
    const json=name=>JSON.parse(new TextDecoder().decode(bytes.get(name)??new ArrayBuffer()));
    const manifest=json('web/plan/authoring.manifest.json'),packet=json('packet.json');
    if(await hash(bytes.get('plan.json'))!==receipt.planSha256||await hash(bytes.get('scene.json'))!==receipt.sceneSha256)throw new Error('RELOAD_DOCUMENT_HASH');validateSurfacePlan(json('plan.json'),manifest.plan);
    const validated=await validateScenePacket(packet),budget=allocationBudget(manifest,this.renderer.width,this.renderer.height,this.renderer.device,validated.logicalBytes,[],false);
    if((this.report.logicalGpuBytes??0)+budget.owned+validated.logicalBytes>manifest.transactionOwnedByteBudget)throw new Error('RELOAD_TRANSACTION_BUDGET');
    const accepted=this.generation,oldBasis=this.lightBasis??this.text('_host_scene_plan').lightingBindings.find(b=>b.passId==='lighting').lighting,nextBasis=manifest.plan.lightingBindings.find(b=>b.passId==='lighting').lighting;
    this.setLightBasis(nextBasis);
    try{await this.renderer.applyScene(packet,manifest,new URL('web/plan/',url));}catch(e){this.setLightBasis(oldBasis);this.report.reloadRejected=(this.report.reloadRejected??0)+1;if(this.generation!==accepted)throw new Error('RELOAD_ACCEPTED_CHANGED');throw e;}
    this.temporal=null;this.lightBasis=nextBasis;this.manifest=manifest;this.url=new URL('web/plan/',url);this.reloadFrame=structuredClone((packet.scene??packet).frame);this.generation=receipt.generation;this.report.reloadAccepted=(this.report.reloadAccepted??0)+1;return receipt.generation;
  };const result=(this.pending??Promise.resolve()).catch(()=>{}).then(run);this.pending=result.catch(()=>{});return result;}
  // Explicit diagnostic only. The existing COPY_SRC option enables reading the R32Uint identity plane.
  async inspectObjectIds(){
    const r=this.renderer,width=r.width,height=r.height,row=Math.ceil(width*4/256)*256,size=row*height;
    const buffer=r.own(r.device.createBuffer({label:'diagnostic-scene-ids',size,usage:GPUBufferUsage.COPY_DST|GPUBufferUsage.MAP_READ}),false,size);
    try{
      const encoder=r.device.createCommandEncoder();encoder.copyTextureToBuffer({texture:r.ids},{buffer,bytesPerRow:row},[width,height]);r.device.queue.submit([encoder.finish()]);await buffer.mapAsync(GPUMapMode.READ);
      const pixels=new Uint32Array(buffer.getMappedRange()),counts={};for(let y=0;y<height;y++)for(let x=0;x<width;x++){const id=pixels[y*row/4+x];counts[id]=(counts[id]??0)+1;}
      this.report.diagnosticIdReadbacks=(this.report.diagnosticIdReadbacks??0)+1;return counts;
    }finally{if(buffer.mapState==='mapped')buffer.unmap();buffer.destroy();r.owned.delete(buffer);r.resourceBytes.delete(buffer);r.memory();}
  }

  async verifyHiZ(check){
    this.offscreenEnabled=false;await this.renderer.drawUpdate(this.frame(),[{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[0]}]);
    await this.pending;const r=this.renderer,original=this.frame(),size=[r.width,r.height],samples=[];
    const lights=this.text('_host_scene_lights'),lighting=this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:lights}));
    const draw=async(f,mode,depthSkip=2)=>{r.resetHistory('hiz-compare');const start=performance.now();await r.drawUpdate(f,[{passId:'gi-trace',name:'ssgiDepthSkip',values:[depthSkip]},{passId:'gi-trace',name:'ssgiTraversal',values:[mode]},{passId:'gi-trace',name:'ssgiPhase',values:[0]},{passId:'gi-temporal',name:'ssgiReuse',values:[0]}],true,[],lighting);return performance.now()-start;};
    const equal=(a,b)=>a.length===b.length&&a.every((v,i)=>v===b[i]);
    const pyramid=async(depth,f)=>{
      let w=r.width,h=r.height,expected=new Float32Array(depth.length*4),ok=true,bytes=0;
      const m=f.uniform.slice(0,16),a=Array.from({length:4},(_,i)=>[...m.slice(i*4,i*4+4),...Array.from({length:4},(_,j)=>+(i===j))]);for(let c=0;c<4;c++){let p=c;for(let i=c+1;i<4;i++)if(Math.abs(a[i][c])>Math.abs(a[p][c]))p=i;[a[c],a[p]]=[a[p],a[c]];const d=a[c][c];for(let j=0;j<8;j++)a[c][j]/=d;for(let i=0;i<4;i++)if(i!==c){const d=a[i][c];for(let j=0;j<8;j++)a[i][j]-=d*a[c][j];}}const inv=a.flatMap(row=>row.slice(4)),eye=f.uniform.slice(32,35),forward=f.uniform.slice(36,39).map(v=>-v),length=Math.hypot(...forward);for(let i=0;i<3;i++)forward[i]/=length;
      for(let i=0;i<depth.length;i++){expected[i*4]=expected[i*4+1]=depth[i];if(depth[i]<1){const p=[((i%w+.5)/w)*2-1,((Math.floor(i/w)+.5)/h)*2-1,depth[i],1],q=[0,1,2,3].map(c=>p.reduce((s,x,j)=>s+x*inv[j*4+c],0));let v=q.slice(0,3).reduce((s,x,c)=>s+(x/q[3]-eye[c])*forward[c],0);expected[i*4+2]=expected[i*4+3]=v;}}
      for(let level=0;level<7;level++){
        if(level>0){const actual=await r.readBuffer('user-buffer-gi-hiz-'+level);ok&&=actual.length===expected.length&&actual.every((v,i)=>i%4<2?v===expected[i]:Math.abs(v-expected[i])<=.0003+.0001*Math.max(Math.abs(v),Math.abs(expected[i])));bytes+=actual.byteLength;}
        const nw=Math.ceil(w/2),nh=Math.ceil(h/2),next=new Float32Array(nw*nh*4);
        for(let y=0;y<nh;y++)for(let x=0;x<nw;x++){let at=(y*nw+x)*4;next[at]=1;next[at+2]=3.4028234663852886e38;for(let dy=0;dy<2;dy++)for(let dx=0;dx<2;dx++){let k=(Math.min(y*2+dy,h-1)*w+Math.min(x*2+dx,w-1))*4;next[at]=Math.min(next[at],expected[k]);next[at+1]=Math.max(next[at+1],expected[k+1]);if(expected[k]<1)next[at+2]=Math.min(next[at+2],expected[k+2]);next[at+3]=Math.max(next[at+3],expected[k+3]);}}
        for(let i=0;i<next.length;i+=4)if(next[i]===1)next[i+2]=0;expected=next;w=nw;h=nh;
      }return {ok,bytes};
    };
    for(const [label,view] of [['near',[6,4,8,-.55,-.3]],['far',[16,10,24,-.55,-.3]],['rotation',[-7,4,7,.65,-.25]],['odd',[6,4,8,-.55,-.3]]]){
      if(label==='odd')await r.resizeTo(65,33,original);
      if(this.module._host_restore_view(...view)!==1)throw new Error('HIZ_VIEW');const f=this.frame();
      const aWall=await draw(f,0),raw=await r.readBuffer('user-buffer-gi-raw'),hdr=await r.readBuffer('user-color-gi-composite'),depth=await r.readSceneDepth();
      const bWall=await draw(f,1);check(equal(raw,await r.readBuffer('user-buffer-gi-raw'))&&equal(hdr,await r.readBuffer('user-color-gi-composite'))&&equal(depth,await r.readSceneDepth()),label+' Hi-Z/reference exact raw HDR and Depth');
      await draw(f,1,0);check(equal(raw,await r.readBuffer('user-buffer-gi-raw'))&&equal(hdr,await r.readBuffer('user-color-gi-composite'))&&equal(depth,await r.readSceneDepth()),label+' empty-only baseline exact raw HDR Depth');samples.push({label,width:r.width,height:r.height,referenceWall:aWall,hiZWall:bWall});
      await draw(f,1,1);check(equal(raw,await r.readBuffer('user-buffer-gi-raw'))&&equal(hdr,await r.readBuffer('user-color-gi-composite'))&&equal(depth,await r.readSceneDepth()),label+' cached/query intervals exact raw HDR Depth');await draw(f,1);
      if(label==='near'||label==='odd'){const p=await pyramid(depth,f);check(p.ok,label+' all six fused device/View minmax levels match CPU reference');samples.at(-1).hierarchyBytes=p.bytes;}
      if(label==='near'){
        await draw(f,2);const stats=await r.readBuffer('user-buffer-gi-raw');let skipped=0,leafVisits=0,hierarchyQueries=0,earlyExitCandidates=0,bounded=true;
        for(let i=0;i<stats.length;i+=4){let total=stats[i]+stats[i+1]+stats[i+3];bounded&&=(total===0||total===16)&&stats[i]>=0&&stats[i+1]>=0&&stats[i+2]>=0&&stats[i+2]<=7&&stats[i+3]>=0;skipped+=stats[i];leafVisits+=stats[i+1];hierarchyQueries+=stats[i+2];earlyExitCandidates+=stats[i+3];}
        check(bounded&&skipped>0&&hierarchyQueries>0,'GPU traversal skips proven empty multi-point spans with bounded candidate accounting');this.report.traversalStatistics={skippedCandidates:skipped,leafVisits,hierarchyQueries,earlyExitCandidates};await draw(f,3);const interval=await r.readBuffer('user-buffer-gi-raw');let occupiedSkipped=0;for(let i=0;i<interval.length;i+=4)occupiedSkipped+=interval[i];check(occupiedSkipped>0,'occupied depth interval skip executes on GPU');this.report.traversalStatistics.occupiedSkipped=occupiedSkipped;
      }
    }
    await r.resizeTo(...size,original);this.module._host_restore_view(6,4,8,-.55,-.3);await draw(this.frame(),1);this.temporal=null;
    await draw(this.frame(),1);
    this.report.hiZQuality={status:'passed',maximumRawDifference:0,samples,scope:'Same ray/refinement positions; modes isolate the gate and both retain/build hierarchy. Diagnostic wall includes queue wait but excludes explicit buffer readbacks.'};
  }
  async verifyOffscreen(check){
    await this.pending;const r=this.renderer,original=this.frame(),lighting=this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:this.text('_host_scene_lights')}));
    const eq=(a,b)=>a.length===b.length&&a.every((v,i)=>v===b[i]);
    const draw=async(f,strength,occlusion=1,tint=[1,1,1])=>{r.resetHistory('offscreen-compare');await r.drawUpdate(f,[{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[strength]},{passId:'gi-offscreen',name:'ssgiOffscreenOcclusion',values:[occlusion]},{passId:'gi-offscreen',name:'ssgiOffscreenTint',values:tint},{passId:'gi-offscreen',name:'ssgiPhase',values:[0]},{passId:'gi-trace',name:'ssgiPhase',values:[0]},{passId:'gi-trace',name:'ssgiTraversal',values:[1]},{passId:'gi-trace',name:'ssgiDepthSkip',values:[2]},{passId:'gi-temporal',name:'ssgiReuse',values:[0]}],true,[],lighting);};
    const capture=async label=>fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({kind:'capture',label,png:await this.capture()})});
    const ids=async()=>{const row=Math.ceil(r.width*4/256)*256,size=row*r.height,b=r.own(r.device.createBuffer({label:'offscreen-diagnostic-ids',size,usage:GPUBufferUsage.COPY_DST|GPUBufferUsage.MAP_READ}),false,size);try{const e=r.device.createCommandEncoder();e.copyTextureToBuffer({texture:r.ids},{buffer:b,bytesPerRow:row},[r.width,r.height]);r.device.queue.submit([e.finish()]);await b.mapAsync(GPUMapMode.READ);return new Uint32Array(b.getMappedRange()).slice();}finally{if(b.mapState==='mapped')b.unmap();b.destroy();r.owned.delete(b);r.resourceBytes.delete(b);r.memory();}};
    let near,litHdrChannels=0,proxyHitPixels=0,blockedChannels=0,blendMaximumError=0,energyMaximumError=0;
    for(const [label,view] of [['near',[6,4,8,-.55,-.3]],['far',[16,10,24,-.55,-.3]],['mouse',[5,4,7,-.4,-.2]]]){
      if(this.module._host_restore_view(...view)!==1)throw new Error('OFFSCREEN_VIEW');const f=this.frame();
      await draw(f,0);const screen=await r.readBuffer('user-buffer-gi-raw'),baseline=await r.readBuffer('user-color-gi-composite'),depth=await r.readSceneDepth(),oldIds=await ids();await capture('offscreen-'+label+'-off');
      await draw(f,1);const external=await r.readBuffer('user-buffer-gi-offscreen'),hybrid=await r.readBuffer('user-buffer-gi-hybrid'),hdr=await r.readBuffer('user-color-gi-composite'),onIds=await ids();await capture('offscreen-'+label+'-on');
      const sources=onIds.filter(x=>x===5).length;
      check(label==='far'?sources>0:sources===0,label+' offscreen emitter visibility measured in actual GPU ObjectIds');
      check(eq(depth,await r.readSceneDepth())&&eq(oldIds,onIds)&&eq(screen,await r.readBuffer('user-buffer-gi-raw')),label+' complement preserves exact Depth ID and screen GI');
      let positive=0,nonnegative=true;for(let i=0;i<hdr.length;i++)if(i%4!==3){const delta=hdr[i]-baseline[i];if(delta>1e-6)positive++;nonnegative&&=delta>=-1e-6;}
      check(label==='far'?external.every(v=>v===0):positive>100&&nonnegative,label==='far'?'visible emitter has zero offscreen contribution':'offscreen emitter illuminates visible receivers in '+label);
      if(label==='near'){near={f,screen,baseline,external,hybrid,hdr};litHdrChannels=positive;proxyHitPixels=external.filter((v,i)=>i%4===3&&v>0).length;}
    }
    for(let i=0;i<near.hybrid.length;i++){const expected=i%4===3?near.screen[i]:near.screen[i]+(1-near.screen[Math.floor(i/4)*4+3])*near.external[i];blendMaximumError=Math.max(blendMaximumError,Math.abs(expected-near.hybrid[i]));}
    check(blendMaximumError<.00003&&proxyHitPixels>0,'confidence blend matches CPU formula with single receiver response');
    await draw(near.f,1,0);const clear=await r.readBuffer('user-buffer-gi-offscreen');let monotonic=true;for(let i=0;i<clear.length;i++)if(i%4!==3){monotonic&&=clear[i]+1e-6>=near.external[i];if(clear[i]-near.external[i]>1e-6)blockedChannels++;}check(monotonic&&blockedChannels>0,'world proxy occlusion reduces offscreen energy');
    await draw(near.f,1,1,[0,0,0]);check(eq(near.baseline,await r.readBuffer('user-color-gi-composite')),'zero external energy restores exact screen-only HDR');
    await draw(near.f,1,1,[2,2,2]);const doubled=await r.readBuffer('user-buffer-gi-offscreen');for(let i=0;i<doubled.length;i++)if(i%4!==3)energyMaximumError=Math.max(energyMaximumError,Math.abs(doubled[i]-near.external[i]*2));check(energyMaximumError<.00001,'offscreen source energy is linear');
    await draw(near.f,1,1,[0,1,0]);const green=await r.readBuffer('user-buffer-gi-offscreen');check(green.every((v,i)=>i%4!==0&&i%4!==2||v===0)&&green.some((v,i)=>i%4===1&&v>0),'offscreen source colour follows radiance binding');
    const held=await r.readBuffer('user-color-gi-composite');let rejected=false;try{await draw(near.f,1,1,[-1,1,1]);}catch{rejected=true;}check(rejected&&eq(held,await r.readBuffer('user-color-gi-composite')),'invalid offscreen energy retains completed HDR');
    const timings={};for(const [mode,sampling] of [['reference',0],['adaptive',1]]){await draw(near.f,1);await r.drawUpdate(near.f,[{passId:'gi-offscreen',name:'ssgiOffscreenSampling',values:[sampling]}],true,[],lighting);await r.measure(near.f);timings[mode]=structuredClone(r.report.gpuTiming);}
    this.report.offscreenPerformance=timings;this.report.offscreenQuality={status:'passed',checks:15,litHdrChannels,proxyHitPixels,blockedChannels,blendMaximumError,energyMaximumError};
    this.module._host_restore_view(6,4,8,-.55,-.3);await r.drawUpdate(this.frame(),[{passId:'gi-offscreen',name:'ssgiOffscreenSampling',values:[1]}],true,[],lighting);await draw(this.frame(),1);this.offscreenEnabled=true;this.temporal=null;
  }
  async verifyImportance(check){
    await this.pending;const r=this.renderer,lighting=this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:this.text('_host_scene_lights')})),cameras=[];
    const thin=data=>{const out=[];for(let i=0;i<data.length;i+=4*17)out.push(data[i],data[i+1],data[i+2]);return out;},error=(a,b)=>a.reduce((s,v,i)=>s+(v-b[i])**2,0)/a.length;
    for(const [name,view] of [['near',[6,4,8,-.55,-.3]],['mouse',[5,4,7,-.4,-.2]]]){
      this.module._host_restore_view(...view);const f=this.frame(),first=[],means=[],variances=[],temporal=[];let reference,screen,depth;
      const draw=async(mode,phase,reuse)=>{await r.drawUpdate(f,[{passId:'donor',name:'donorConstant',values:[0,0,0]},{passId:'donor',name:'constantMode',values:[1]},{passId:'gi-offscreen',name:'ssgiOffscreenStrength',values:[1]},{passId:'gi-offscreen',name:'ssgiOffscreenSampling',values:[mode]},{passId:'gi-offscreen',name:'ssgiPhase',values:[phase]},{passId:'gi-trace',name:'ssgiPhase',values:[0]},{passId:'gi-temporal',name:'ssgiReuse',values:[reuse?1:0]},...Array.from({length:32},(_,i)=>({passId:'gi-temporal',name:'ssgiR'+i,values:[0]}))],true,[],lighting);};
      for(let mode=0;mode<=1;mode++){
        r.resetHistory('importance-mode');let sum,squares;
        for(let phase=0;phase<8;phase++){
          await draw(mode,phase,phase>0);const signal=thin(await r.readBuffer('user-buffer-gi-filtered'));sum??=signal.map(()=>0);squares??=signal.map(()=>0);
          if(phase===0){first[mode]=signal;if(!depth){depth=await r.readSceneDepth();screen=await r.readBuffer('user-buffer-gi-raw');}await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({kind:'capture',label:'importance-'+name+'-'+(mode===0?'reference':'adaptive'),png:await this.capture()})});}
          signal.forEach((v,i)=>{sum[i]+=v;squares[i]+=v*v;});
        }
        means[mode]=sum.map(v=>v/8);variances[mode]=squares.reduce((s,v,i)=>s+Math.max(0,v/8-means[mode][i]**2),0)/sum.length;temporal[mode]=thin(await r.readBuffer('user-buffer-gi-temporal'));
      }
      r.resetHistory('importance-reference');for(let phase=32;phase<40;phase++){await draw(1,phase,false);const signal=thin(await r.readBuffer('user-buffer-gi-filtered'));reference??=signal.map(()=>0);signal.forEach((v,i)=>reference[i]+=v/8);}
      const legacyMse=error(first[0],reference),importanceMse=error(first[1],reference),legacyTemporalMse=error(temporal[0],reference),importanceTemporalMse=error(temporal[1],reference);
      check(legacyMse>0&&importanceMse<legacyMse*.5,name+' importance single-frame MSE improves against separate 64-ray phase reference');
      check(variances[0]>0&&variances[1]<variances[0]*.5,name+' importance phase variance falls without increasing rays');
      check(importanceTemporalMse<legacyTemporalMse,name+' accumulated importance error improves after eight successful frames');
      const endScreen=await r.readBuffer('user-buffer-gi-raw'),endDepth=await r.readSceneDepth();check(screen.every((v,i)=>v===endScreen[i])&&depth.every((v,i)=>v===endDepth[i]),name+' sampling modes preserve original screen signal and exact Depth');
      cameras.push({name,legacyMse,importanceMse,mseRatio:importanceMse/legacyMse,legacyVariance:variances[0],importanceVariance:variances[1],varianceRatio:variances[1]/variances[0],legacyTemporalMse,importanceTemporalMse});
    }
    this.module._host_restore_view(6,4,8,-.55,-.3);r.resetHistory('importance-complete');await r.drawUpdate(this.frame(),[{passId:'donor',name:'constantMode',values:[0]},{passId:'gi-offscreen',name:'ssgiOffscreenSampling',values:[1]},{passId:'gi-offscreen',name:'ssgiPhase',values:[0]}],true,[],lighting);this.temporal=null;
    this.report.importanceQuality={status:'passed',checks:8,raysPerEmitter:8,phasesPerMode:8,referencePhases:8,cameras,scope:'Filtered irradiance, fixed screen phase / black donor, separate phase32..39 reference; no full path tracing certification.'};
  }

  async verifyGi(check){
    await this.pending;const r=this.renderer,frame=this.frame(),lights=this.text('_host_scene_lights'),lighting=this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:lights}));
    const draw=async(strength=1,constant=null,f=frame)=>r.drawUpdate(f,[{passId:'gi-composite',name:'ssgiStrength',values:[strength]},{passId:'donor',name:'donorConstant',values:constant||[0,0,0]},{passId:'donor',name:'constantMode',values:[constant?1:0]}],true,[],lighting);
    const equal=(a,b)=>a.length===b.length&&a.every((v,i)=>Object.is(v,b[i])||v===b[i]);
    await draw();const raw=await r.readBuffer('user-buffer-gi-raw'),on=await r.readBuffer('user-color-gi-composite'),depth=await r.readSceneDepth();
    let hitPixels=0,litPixels=0,maximumSignal=0;for(let i=0;i<raw.length;i+=4){if(raw[i+3]>0)hitPixels++;if(raw[i]+raw[i+1]+raw[i+2]>0)litPixels++;maximumSignal=Math.max(maximumSignal,raw[i],raw[i+1],raw[i+2]);}
    check(raw.every(Number.isFinite)&&hitPixels>0&&litPixels>0,'SSGI actual finite nonzero indirect diffuse rays');
    await draw(0);const off=await r.readBuffer('user-color-gi-composite'),direct=await r.readBuffer('user-color-lighting'),offDepth=await r.readSceneDepth();
    check(equal(off,direct),'SSGI zero strength preserves exact direct HDR');check(equal(depth,offDepth),'SSGI does not alter opaque depth');
    let added=0,darker=0,maximumAddedHdr=0;for(let i=0;i<on.length;i++)if(i%4!==3){let d=on[i]-off[i];if(d>1e-6)added++;if(d< -1e-6)darker++;maximumAddedHdr=Math.max(maximumAddedHdr,d);}
    check(added>0&&darker===0,'SSGI adds illumination without AO darkening');
    await draw(1,[0,0,0]);const black=await r.readBuffer('user-buffer-gi-raw');check(black.every((v,i)=>i%4===3||v===0),'SSGI black donor contributes zero');
    await draw(1,[2,1,.5]);const constant=await r.readBuffer('user-buffer-gi-raw');let error=0,constantHits=0,coverage=true;
    for(let i=0;i<constant.length;i+=4){let a=constant[i+3];if(a>0)constantHits++;coverage&&=a>=0&&a<=1&&Math.abs(a*8-Math.round(a*8))<1e-6;error=Math.max(error,Math.abs(constant[i]-a*2),Math.abs(constant[i+1]-a),Math.abs(constant[i+2]-a*.5));}
    check(coverage,'SSGI cosine ray coverage is bounded in eighths');check(constantHits>0&&error<1e-5,'SSGI constant HDR divided by all rays including misses');
    const metal=structuredClone(frame);for(const instance of metal.instances)instance.values[32]=1;await draw(1,null,metal);
    check(equal(await r.readBuffer('user-color-gi-composite'),await r.readBuffer('user-color-lighting')),'SSGI fully metallic receivers have no diffuse response');
    await draw();check(equal(raw,await r.readBuffer('user-buffer-gi-raw')),'SSGI restores current signal without stale object or light history');
    check(r.inspectHistory().length===2,'SSGI typed radiance and packed surface histories with rigid Motion');
    this.report.ssgi={status:'passed',hitPixels,litPixels,maximumSignal,addedHdrChannels:added,darkerChannels:darker,maximumAddedHdr,constantHdrMaximumError:error,historyCount:2};
  }
  async verifyMotion(check){
    await this.pending;const r=this.renderer,frame=this.frame(),lights=this.text('_host_scene_lights'),lighting=this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:lights})),w=Math.ceil(r.width/2),h=Math.ceil(r.height/2);
    const draw=async(f,phase=0,reuse=1,regions=[])=>{const extra=[];for(let i=0;i<4;i++)for(const [j,v] of (regions[i]?[...regions[i].lo,1,...regions[i].hi,1]:[0,0,0,0,0,0,0,0]).entries())extra.push({passId:'gi-temporal',name:'ssgiR'+(i*8+j),values:[v]});return r.drawUpdate(f,[{passId:'gi-trace',name:'ssgiPhase',values:[phase]},{passId:'gi-temporal',name:'ssgiReuse',values:[reuse]},...extra],true,[],lighting);};
    const transform=(p,m)=>[0,1,2,3].map(c=>p.reduce((s,x,i)=>s+x*m[i*4+c],0));
    const inverse=m=>{const a=Array.from({length:4},(_,i)=>[...m.slice(i*4,i*4+4),...Array.from({length:4},(_,j)=>+(i===j))]);for(let c=0;c<4;c++){let p=c;for(let i=c+1;i<4;i++)if(Math.abs(a[i][c])>Math.abs(a[p][c]))p=i;[a[c],a[p]]=[a[p],a[c]];const d=a[c][c];for(let j=0;j<8;j++)a[c][j]/=d;for(let i=0;i<4;i++)if(i!==c){const d=a[i][c];for(let j=0;j<8;j++)a[i][j]-=d*a[c][j];}}return a.flatMap(row=>row.slice(4));};
    r.resetHistory('motion-quality');await draw(frame,0,0);await draw(frame,1);const prior=await r.readBuffer('user-buffer-gi-temporal'),priorGuide=await r.readBuffer('user-buffer-gi-surface');
    const moved=structuredClone(frame),box=moved.instances.find(i=>i.objectId===1);box.values[12]+=.12;await draw(moved,2);
    let current=await r.readBuffer('user-buffer-gi-filtered'),result=await r.readBuffer('user-buffer-gi-temporal'),guide=await r.readBuffer('user-buffer-gi-surface');
    const invView=inverse(moved.uniform.slice(0,16)),invWorld=inverse(box.values.slice(0,16)),oldWorld=frame.instances.find(i=>i.objectId===1).values.slice(0,16),oldView=frame.uniform.slice(0,16);
    const world=(x,y,depth)=>{const uv=[(Math.min(2*x+1,r.width-1)+.5)/r.width,(Math.min(2*y+1,r.height-1)+.5)/r.height],p=transform([uv[0]*2-1,uv[1]*2-1,depth,1],invView);return p.map(v=>v/p[3]);};
    let accepted=0,shifted=0,oracleError=0,ambiguous=0;
    for(let y=0;y<h;y++)for(let x=0;x<w;x++){
      const at=(y*w+x)*4;if(guide[at+2]!==1||guide[at+3]!==0||result[at+3]<=1)continue;
      const clip=transform(transform(transform(world(x,y,guide[at]),invWorld),oldWorld),oldView),px=(clip[0]/clip[3]*.5+.5)*r.width*.5,py=(clip[1]/clip[3]*.5+.5)*r.height*.5;
      const tie=1/64,xs=[...new Set([Math.floor(px-tie),Math.floor(px+tie)].map(v=>Math.max(0,Math.min(w-1,v))))],ys=[...new Set([Math.floor(py-tie),Math.floor(py+tie)].map(v=>Math.max(0,Math.min(h-1,v))))];
      if(xs.length*ys.length>1)ambiguous++;accepted++;if(Math.floor(px)!==x||Math.floor(py)!==y)shifted++;
      const lows=[],highs=[];for(let c=0;c<3;c++){let lo=current[at+c],hi=lo;for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++){const n=(Math.max(0,Math.min(h-1,y+dy))*w+Math.max(0,Math.min(w-1,x+dx)))*4;if(guide[at]<1&&guide[n]<1&&guide[n+2]===guide[at+2]&&guide[n+3]===guide[at+3]&&Math.abs(guide[n]-guide[at])<.00025){lo=Math.min(lo,current[n+c]);hi=Math.max(hi,current[n+c]);}}lows[c]=lo;highs[c]=hi;}
      let best=Infinity;for(const yy of ys)for(const xx of xs){const old=(yy*w+xx)*4;if(priorGuide[old+2]!==1||priorGuide[old+3]!==0||prior[old+3]<1||Math.min(32,prior[old+3]+1)!==result[at+3])continue;let error=0;for(let c=0;c<3;c++){const weight=Math.min(.9,prior[old+3]/(prior[old+3]+1)),expected=current[at+c]+(Math.max(lows[c],Math.min(highs[c],prior[old+c]))-current[at+c])*weight;error=Math.max(error,Math.abs(expected-result[at+c]));}best=Math.min(best,error);}oracleError=Math.max(oracleError,best);
    }
    check(accepted>20&&shifted>20&&oracleError<.00003,'moving rigid receiver uses shifted donor and CPU clamped blend oracle');
    check(r.inspectMotion().valid&&r.inspectMotion().matchedObjects===6,'Motion success matches six explicit incarnations');
    const baseline=this.reactiveGeometry(frame),changed=this.reactiveGeometry(moved,baseline.geometry);
    r.resetHistory('reactive-quality');await draw(frame,0,0);await draw(frame,1);await draw(moved,2,1,changed.regions);
    result=await r.readBuffer('user-buffer-gi-temporal');current=await r.readBuffer('user-buffer-gi-filtered');guide=await r.readBuffer('user-buffer-gi-surface');
    let localRejected=0,farRetained=0,violations=0;
    for(let y=0;y<h;y++)for(let x=0;x<w;x++){const at=(y*w+x)*4;if(guide[at]>=1)continue;const p=world(x,y,guide[at]),inside=changed.regions.some(b=>p.slice(0,3).every((v,c)=>v>=b.lo[c]&&v<=b.hi[c]));if(inside){localRejected++;if(result[at+3]!==1||[0,1,2].some(c=>result[at+c]!==current[at+c]))violations++;}else if(result[at+3]>1)farRetained++;}
    check(localRejected>20&&farRetained>20&&violations===0,'reactive region drops changed indirect light locally and keeps unaffected history');
    await draw(moved,3);check((await r.readBuffer('user-buffer-gi-temporal')).some((v,i)=>i%4===3&&v>1),'stable geometry resumes accumulation after reactive frame');
    const born=structuredClone(moved);born.instances.find(i=>i.objectId===1).motionIdentity='new-life';await draw(born,4);result=await r.readBuffer('user-buffer-gi-temporal');guide=await r.readBuffer('user-buffer-gi-surface');
    check(result.every((v,i)=>i%4!==3||guide[i-1]!==1||guide[i]!==0||v===1),'same uint ID new incarnation rejects old GI');
    await draw(frame,0,0);await draw(frame,1);
    for(const weight of [0,.25,.5,.75,1]){const fade=structuredClone(frame),i=fade.instances.find(i=>i.objectId===2);i.crossfade={previousMeshId:i.meshId,weight,targetUsesLowerMask:true};i.meshId='sphere-medium';await draw(fade,5);result=await r.readBuffer('user-buffer-gi-temporal');guide=await r.readBuffer('user-buffer-gi-surface');check(r.inspectMotion().matchedObjects===5&&result.every((v,i)=>i%4!==3||guide[i-1]!==2||guide[i]!==0||v===1),'LOD coverage '+weight+' rejects transitioning identity while stable Motion remains');}
    const held=JSON.stringify([r.inspectMotion(),r.inspectHistory()]),bad=structuredClone(frame);bad.instances[0].values[0]=0;bad.instances[0].values[5]=0;bad.instances[0].values[10]=0;let rejected=false;try{await draw(bad,6);}catch(e){rejected=true;}
    check(rejected&&JSON.stringify([r.inspectMotion(),r.inspectHistory()])===held,'failed transform commits neither Motion nor GI history');
    r.resetHistory('motion-diagnostic-complete');await draw(frame,0,0);this.temporal=null;
    this.report.motionQuality={status:'passed',nearestTieRadiusHalfTexels:1/64,movingAcceptedPixels:accepted,shiftedDonorPixels:shifted,oracleMaximumError:oracleError,ambiguousDonors:ambiguous,localRejectedPixels:localRejected,farRetainedPixels:farRetained,reactiveViolations:violations};
  }
  async verifyTemporal(check){
    await this.pending;const r=this.renderer,frame=this.frame(),lights=this.text('_host_scene_lights'),lighting=this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:lights}));
    r.resetHistory('temporal-quality');const hs=r.inspectHistory(),w=Math.ceil(r.width/2),h=Math.ceil(r.height/2);
    check(hs.length===2&&hs.every(x=>x.width===w&&x.height===h),'temporal two typed ceil-half histories');
    let prior,first,last,mean,accepted=0,oracleError=0;
    const draw=async(phase,reuse=1,f=frame,matrix=frame.uniform.slice(0,16),extra=[])=>r.drawUpdate(f,[{passId:'gi-trace',name:'ssgiPhase',values:[phase]},{passId:'gi-temporal',name:'ssgiReuse',values:[reuse]},...Array.from({length:32},(_,i)=>({passId:'gi-temporal',name:'ssgiR'+i,values:[0]})),...extra],true,[],lighting);
    for(let n=0;n<16;n++){
      await draw(n,n?1:0);const current=await r.readBuffer('user-buffer-gi-filtered'),result=await r.readBuffer('user-buffer-gi-temporal');
      mean??=new Float64Array(result.length);for(let i=0;i<mean.length;i++)mean[i]+=current[i]/16;
      if(n===0){first=current;check(result.every((v,i)=>i%4===3||v===current[i]),'temporal cold first frame equals current spatial signal');}
      if(n===1){
        const guide=await r.readBuffer('user-buffer-gi-surface');
        for(let y=0;y<h;y++)for(let x=0;x<w;x++){
          const at=(y*w+x)*4;if(result[at+3]!==2)continue;accepted++;
          for(let c=0;c<3;c++){
            let lo=current[at+c],hi=lo;
            for(let yy=-1;yy<=1;yy++)for(let xx=-1;xx<=1;xx++){
              const near=(Math.max(0,Math.min(h-1,y+yy))*w+Math.max(0,Math.min(w-1,x+xx)))*4;
              if(guide[at]<1&&guide[near]<1&&guide[at+2]===guide[near+2]&&guide[at+3]===guide[near+3]&&Math.abs(guide[at]-guide[near])<.00025){lo=Math.min(lo,current[near+c]);hi=Math.max(hi,current[near+c]);}
            }
            const expected=(current[at+c]+Math.max(lo,Math.min(hi,prior[at+c])))*.5;oracleError=Math.max(oracleError,Math.abs(expected-result[at+c]));
          }
        }
      }
      prior=result;last=current;
      if(n===0)this.report.temporalColdPng=await this.capture();if(n===15)this.report.temporalWarmPng=await this.capture();
    }
    check(accepted>100&&oracleError<.00002,'temporal second-frame clamped half weight agrees with CPU oracle');
    check(prior.some((v,i)=>i%4===3&&v>=16),'temporal static geometry retains bounded history age');
    let rawError=0,temporalError=0;for(let i=0;i<last.length;i++)if(i%4!==3){rawError+=(last[i]-mean[i])**2;temporalError+=(prior[i]-mean[i])**2;}
    check(temporalError<rawError,'temporal signal reduces error against deterministic sixteen-phase mean');
    const moved=structuredClone(frame);for(let j=0;j<4;j++)moved.uniform[12+j]-=.1*moved.uniform[j];moved.uniform[32]+=.1;
    await draw(16,1,moved);const cameraAccepted=(await r.readBuffer('user-buffer-gi-temporal')).filter((v,i)=>i%4===3&&v>1).length;
    check(cameraAccepted>100,'temporal small camera translation reprojects static surface history');
    const held=JSON.stringify(r.inspectHistory()),oldFrame=this.temporal;let rejected=false;
    try{await draw(16,2);}catch(e){rejected=true;}
    check(rejected&&JSON.stringify(r.inspectHistory())===held&&this.temporal===oldFrame,'temporal GPU rejection preserves completed histories and metadata');
    await draw(0,0);check((await r.readBuffer('user-buffer-gi-temporal')).every((v,i)=>i%4!==3||v===0||v===1),'temporal camera cut scene and LOD revision discard old age');
    r.resetHistory('cold-restart');await draw(0,0);check((await r.readBuffer('user-buffer-gi-filtered')).every((v,i)=>v===first[i]),'temporal cold restore restarts deterministic phase sequence');
    const originalSize=[r.width,r.height];await r.resizeTo(65,33,frame);await draw(0,0);const oddDepth=await r.readSceneDepth();await draw(1,1);
    check(r.inspectHistory().every(h=>h.width===33&&h.height===17),'temporal odd render extent retains exact ceil-half histories');
    const odd=await r.readBuffer('user-buffer-gi-temporal'),oddNext=await r.readSceneDepth();check(odd.every(Number.isFinite)&&odd.some((v,i)=>i%4===3&&v===2)&&oddDepth.every((v,i)=>v===oddNext[i]),'temporal NPOT accumulation keeps finite signal and exact opaque depth');
    await r.resizeTo(...originalSize,frame);
    r.resetHistory('temporal-diagnostic-complete');this.temporal=null;
    this.report.temporalQuality={status:'passed',acceptedPixels:accepted,oracleMaximumError:oracleError,rawSquaredError:rawError,temporalSquaredError:temporalError,errorRatio:temporalError/rawError,cameraAcceptedPixels:cameraAccepted,npot:[65,33,33,17]};
  }
  async capture(){await this.renderer.device.queue.onSubmittedWorkDone();return this.canvas.toDataURL('image/png');}
  async dispose(){await this.pending?.catch(()=>{});await this.renderer?.dispose();this.dead=true;}
}
