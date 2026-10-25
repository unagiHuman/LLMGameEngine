import {shadowKinds} from './webgpu-shadows.mjs';
// Owned generic unshadowed lights use the existing shared GBuffer sceneLights ABI.
const fail=detail=>new Error('WEBGPU_LIGHTING_ABI'+(detail?': '+detail:''));
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const fields=(value,names)=>value&&typeof value==='object'&&!Array.isArray(value)
  &&Object.keys(value).sort().join()===names.slice().sort().join();
const finiteF32=value=>typeof value==='number'&&Number.isFinite(value)&&Number.isFinite(Math.fround(value));
const vector=value=>Array.isArray(value)&&value.length===3&&value.every(finiteF32);
const sha=async value=>[...new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(value)))].map(b=>b.toString(16).padStart(2,'0')).join('');
export const lightingUniformBytes=1040;
export function lightingForPass(m,id){return m.plan.lightingBindings?.find(b=>b.passId===id);}
export function lightingPlanSchema(m){return m.plan.passes?.some(p=>Object.values(p.samples||{}).some(s=>s.kind==='identityDepth2D'))||m.plan.histories?.some(h=>h.space!=='None'&&(h.extent.width!==0||h.extent.height!==0||h.extent.relativeLevel!==0||m.plan.buffers?.some(b=>b.resource===h.source)))?12:m.plan.passes?.some(p=>p.kind==='sorted-alpha-layer')?11:m.plan.resourceProfile==='BoundedComposition'||m.plan.textures?.length||m.plan.layers?.some(l=>l.layout)||m.plan.gbuffer?.layout.schemaVersion===4?10: m.plan.cubeBindings?.length?9:m.plan.shadows?.length?8:m.plan.cubes?.length?7:m.plan.lightingBindings?.length?6:m.plan.layers?.length?5:4;}
export function validateLightingPass(m,recipe,metadata){
  const resources=recipe.program?.resources||[],required=resources.some(r=>r.kind==='sceneLights'),owned=lightingForPass(m,recipe.id);
  if(resources.filter(r=>r.kind==='gbufferSurface').length!==1||resources.filter(r=>r.kind==='sceneLights').length>1
    ||resources.some(r=>!['gbufferSurface','sceneLights','textureCube'].includes(r.kind)&&!shadowKinds.has(r.kind)
      ||r.kind==='sceneLights'&&(r.name!=='sceneLights'||r.type!=='Float3'||r.semantic!=='LinearColor')
      ||r.kind==='gbufferSurface'&&(r.type!=='Float4'||r.semantic!=='None')
      ||r.kind==='textureCube'&&(r.type!=='Float4'||r.semantic!=='LinearColor')
      ||shadowKinds.has(r.kind)&&(r.type!=='Float'||r.semantic!=='None'))||required!==!!owned)throw fail('pass resources');
  const bindings=metadata.artifact?.bindings.filter(b=>b.group===2&&b.binding===6)||[];
  if(required?(bindings.length!==1||bindings[0].kind!=='uniform-buffer'||bindings[0].minBindingSize!==lightingUniformBytes):bindings.length!==0)throw fail('light binding');
  return required;
}

export function validateLightValues(lighting,m=null,passId=null,materialShadows=null){
  if(!fields(lighting,['schemaVersion','lights'])||lighting.schemaVersion!==1||!Array.isArray(lighting.lights)||lighting.lights.length>16)throw fail('light set');
  const expected=new Float32Array(lightingUniformBytes/4),coneSlots=new Set();expected[0]=lighting.lights.length;
  for(let i=0;i<lighting.lights.length;i++){
    const l=lighting.lights[i],types=['Directional','Point','Spot'],type=types.indexOf(l.type);
    if(!fields(l,['id','type','position','direction','linearColor','intensity','range','innerRadians','outerRadians','castShadow'])
      ||typeof l.id!=='string'||!/^[a-zA-Z0-9_-]{1,64}$/.test(l.id)||i>0&&l.id<=lighting.lights[i-1].id||type<0
      ||!vector(l.position)||!vector(l.direction)||!vector(l.linearColor)
      ||![l.intensity,l.range,l.innerRadians,l.outerRadians].every(finiteF32)||typeof l.castShadow!=='boolean'||l.castShadow&&type!==0)throw fail('light values');
    if(l.castShadow&&m){const binding=materialShadows?.find(s=>m.plan.shadows?.some(d=>d.resource===s.resource&&d.declaration.lightId===l.id))??m.plan.shadowBindings?.find(b=>b.passId===passId),def=m.plan.shadows?.find(s=>s.resource===binding?.resource)?.declaration;
      if(!def||def.lightId!==l.id||!same(def.directionToLight.map(Math.fround),l.direction.map(Math.fround)))throw fail('shadow producer required');}
    const position=l.position.map(Math.fround),direction=l.direction.map(Math.fround),color=l.linearColor.map(Math.fround),
      intensity=Math.fround(l.intensity),range=Math.fround(l.range),inner=Math.fround(l.innerRadians),outer=Math.fround(l.outerRadians);
    if(intensity<0||color.some(v=>v<0))throw fail('light values');
    if(type===0&&(position.some(v=>v!==0)||range!==0)||type===1&&direction.some(v=>v!==0)
      ||type!==0&&range<=0||type!==2&&(inner!==0||outer!==0))throw fail('light shape');
    if(type!==1){const d=direction,square=Math.fround(Math.fround(Math.fround(d[0]*d[0])+Math.fround(d[1]*d[1]))+Math.fround(d[2]*d[2]));
      if(Math.abs(square-1)>1e-5)throw fail('light direction');}
    if(type===2&&(inner<0||outer<=inner||outer>Math.fround(Math.PI/2)))throw fail('spot cone');
    if(type===2&&!(Math.fround(Math.cos(inner))>Math.fround(Math.cos(outer))))throw fail('collapsed cone');
    const o=4+i*16;expected.set([...position,type,...direction,range,...color,intensity,
      Math.fround(Math.cos(inner)),Math.fround(Math.cos(outer)),0,0],o);
    if(type===2){coneSlots.add(o+12);coneSlots.add(o+13);}
  }
  return {expected,coneSlots};
}
function orderedFloat(bits){return bits&0x80000000?0x80000000-(bits&0x7fffffff):0x80000000+bits;}

/** Compare saved intent with owned f32 bytes; the two spot cosines permit two ULPs across host math libraries. */
export async function validateLightingMetadata(m){
  const declarations=m.plan.lightingBindings,metadata=m.lightingBindings;
  if(declarations===undefined){
    if(metadata!==undefined||m.plan.schemaVersion===6||m.plan.passes.some(p=>p.kind!=='sorted-alpha-layer'&&p.program?.resources?.some(r=>r.kind==='sceneLights')))throw fail('undeclared lights');
    return;
  }
  if(m.plan.schemaVersion!==lightingPlanSchema(m)||!m.plan.gbuffer||!Array.isArray(declarations)||!declarations.length||declarations.length>(m.plan.resourceProfile==='BoundedComposition'?32:24)
    ||!Array.isArray(metadata)||metadata.length!==declarations.length)throw fail('declarations');
  for(let i=0;i<declarations.length;i++){
    const d=declarations[i],a=metadata[i],r=m.plan.passes.find(p=>p.id===d.passId),p=m.passes.find(p=>p.id===d.passId);
    if(!fields(d,['passId','lighting'])||!fields(a,['passId','lighting','contentSha256','uniformBytes','binding','uniformByteCount'])
      ||typeof d.passId!=='string'||i>0&&d.passId<=declarations[i-1].passId||a.passId!==d.passId||!same(a.lighting,d.lighting)
      ||a.binding!==6||a.uniformByteCount!==lightingUniformBytes||!r||!p||!['gbuffer-lighting','gbuffer-layer'].includes(r.kind))throw fail('owned binding');
    validateLightingPass(m,r,p);
    if(!Array.isArray(a.uniformBytes)||a.uniformBytes.length!==lightingUniformBytes||a.uniformBytes.some(v=>!Number.isInteger(v)||v<0||v>255))throw fail('light bytes');
    validateLightValues(d.lighting,m,d.passId);
    await validateLightingData(d.lighting,a.uniformBytes,a.contentSha256);
  }
  if(m.plan.passes.some(r=>r.kind!=='sorted-alpha-layer'&&r.program?.resources?.some(resource=>resource.kind==='sceneLights')&&!declarations.some(d=>d.passId===r.id)))throw fail('missing binding');
}

export function prepareLightingBindings(owner){
  owner.lightingBindings=new Map();
  for(const metadata of owner.manifest.lightingBindings||[]){
    const uniform=owner.buffer(metadata.passId+'-scene-lights',lightingUniformBytes,GPUBufferUsage.UNIFORM,new Uint8Array(metadata.uniformBytes));
    owner.lightingBindings.set(metadata.passId,uniform);
  }
}

/** Validate the whole value batch before any GPU writes. Shadow producers and light slot shapes stay fixed. */
export function stageSceneLights(owner,updates){
  if(!Array.isArray(updates)||updates.length>32)throw fail('value batch');
  const seen=new Set(),writes=[];
  for(const u of updates){
    if(!fields(u,['passId','lighting'])||seen.has(u.passId))throw fail('value batch');seen.add(u.passId);
    const declared=lightingForPass(owner.manifest,u.passId),buffer=owner.lightingBindings.get(u.passId);
    if(!declared||!buffer)throw fail('binding required');
    const {expected}=validateLightValues(u.lighting,owner.manifest,u.passId),old=declared.lighting.lights,next=u.lighting.lights;
    if(old.length!==next.length||old.some((l,i)=>l.id!==next[i].id||l.type!==next[i].type||l.castShadow!==next[i].castShadow))throw fail('binding shape');
    const prior=owner.sceneLightValues?.get(u.passId)??new Uint8Array(owner.manifest.lightingBindings.find(b=>b.passId===u.passId).uniformBytes);
    writes.push({id:u.passId,buffer,bytes:new Uint8Array(expected.buffer),prior});
  }
  return writes;
}

/** Shared host intent / f32 byte / identity validation for pass and material tables. */
export async function validateLightingData(lighting,uniformBytes,contentSha256){
  if(uniformBytes.length!==lightingUniformBytes)throw fail('light bytes');
    const {expected,coneSlots}=validateLightValues(lighting),bytes=new Uint8Array(uniformBytes),view=new DataView(bytes.buffer),expectedView=new DataView(expected.buffer);
    for(let slot=0;slot<expected.length;slot++){
      const bits=view.getUint32(slot*4,true),wanted=expectedView.getUint32(slot*4,true);
      if(coneSlots.has(slot)){
        if(!Number.isFinite(view.getFloat32(slot*4,true))||Math.abs(orderedFloat(bits)-orderedFloat(wanted))>2)throw fail('cone bytes');
      }else if(bits!==wanted)throw fail('intent bytes');
    }
    for(let index=0;index<lighting.lights.length;index++)if(lighting.lights[index].type==='Spot'){
      const o=(4+index*16)*4;if(!(view.getFloat32(o+48,true)>view.getFloat32(o+52,true)))throw fail('collapsed cone');
    }
    const hex=[...bytes].map(b=>b.toString(16).padStart(2,'0')).join(''),identity='render-lighting-v1\n'+lighting.lights.map(l=>l.id).join('\n')+'\n'+hex;
    let content=await sha(identity);const cast=lighting.lights.filter(l=>l.castShadow);
    if(cast.length)content=await sha('render-lighting-shadow-v1\n'+content+'\n'+cast.map(l=>l.id).join('\n'));
    if(contentSha256!==content)throw fail('light identity');
}
