import {WebGpuAuthoringRenderer,allocationBudget} from './engine/webgpu-authoring.mjs';
import {validateScenePacket} from './engine/webgpu-scene.mjs';
class SurfaceRenderer extends WebGpuAuthoringRenderer { async fetch(url,json=false){if(url==='meshes.json')return [];return super.fetch(url,json);} }
export function validateSurfacePlan(actual,expected){
  function same(a,b){if(typeof a==='number'&&typeof b==='number')return Number.isFinite(a)&&Number.isFinite(b)&&Math.abs(a-b)<=3e-5+3e-6*Math.max(Math.abs(a),Math.abs(b));if(a===null||b===null||typeof a!=='object'||typeof b!=='object')return a===b;const keys=Object.keys(a);return keys.length===Object.keys(b).length&&keys.every(k=>Object.hasOwn(b,k)&&same(a[k],b[k]));}
  if(!same(actual,expected))throw new Error('SURFACE_SHADER_PRODUCTS_OUTDATED: recook the SDK for this authoring plan');
}
export class HostLabRenderer {
  constructor(module){this.module=module;this.giEnabled=true;this.report={};this.frames=0;this.readbacks=0;this.errors=[];}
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
  frame(){const live=this.text('_host_scene_frame',this.canvas.width,this.canvas.height);if(!this.reloadFrame)return live;const base=structuredClone(this.reloadFrame);base.uniform=live.uniform;base.clear=live.clear;base.instances=base.instances.map(i=>{const current=live.instances.find(j=>j.objectId===i.objectId);if(current){i.meshId=current.meshId;i.crossfade=current.crossfade;if(i.meshId==='box')i.values[13]+=current.values[13]-1;i.castShadow=i.castShadow&&current.castShadow;if(i.materialId==='sphere-material'&&current.values[33]>.9){i.values[32]=0;i.values[33]=.95;}}return i;});return base;}
  draw(){const run=async()=>{const frame=this.frame();if(this.canvas.width!==this.renderer.width||this.canvas.height!==this.renderer.height)await this.renderer.resizeTo(this.canvas.width,this.canvas.height,frame);const lights=this.text("_host_scene_lights");await this.renderer.drawUpdate(frame,[{passId:"gi-composite",name:"ssgiStrength",values:[this.giEnabled?1:0]}],true,[],this.manifest.lightingBindings.map(b=>({passId:b.passId,lighting:lights})));this.report.lightLod={lights,meshes:frame.instances.map(i=>({objectId:i.objectId,meshId:i.meshId,crossfade:i.crossfade??null}))};this.frames=this.report.frames;};this.pending=(this.pending??Promise.resolve()).catch(()=>{}).then(run);return this.pending;}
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
    this.lightBasis=nextBasis;this.manifest=manifest;this.url=new URL('web/plan/',url);this.reloadFrame=structuredClone((packet.scene??packet).frame);this.generation=receipt.generation;this.report.reloadAccepted=(this.report.reloadAccepted??0)+1;return receipt.generation;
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
    check(r.inspectHistory().length===0,'SSGI moving camera objects and LOD use current-frame fallback');
    this.report.ssgi={status:'passed',hitPixels,litPixels,maximumSignal,addedHdrChannels:added,darkerChannels:darker,maximumAddedHdr,constantHdrMaximumError:error,historyCount:0};
  }
  async capture(){await this.renderer.device.queue.onSubmittedWorkDone();return this.canvas.toDataURL('image/png');}
  async dispose(){await this.pending?.catch(()=>{});await this.renderer?.dispose();this.dead=true;}
}
