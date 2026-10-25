import {shadowLightingSourceAbi} from './webgpu-shadows.mjs';
// Immutable RGBA32F Cube assets use six array layers and explicit textureLoad filtering.
const fail=detail=>new Error('WEBGPU_CUBE_ABI'+(detail?': '+detail:''));
const fields=(v,names)=>v&&typeof v==='object'&&!Array.isArray(v)&&Object.keys(v).sort().join()===names.slice().sort().join();
const sha=async bytes=>[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(b=>b.toString(16).padStart(2,'0')).join('');
export const gbufferCubeArrayAbi='engine-webgpu-gbuffer-cube-array-v1';
export const cubeBindingsForPass=(m,passId)=>(m.cubeBindings||[]).filter(b=>b.passId===passId);
export function cubeLightingSourceAbi(layoutHash,program){
  return shadowLightingSourceAbi(layoutHash,program)+(program.resources?.some(r=>r.kind==='textureCube')?':'+gbufferCubeArrayAbi:'');
}

function validateCubeBindings(m,resources){
  const declarations=m.plan.cubeBindings,metadata=m.cubeBindings;
  if(declarations===undefined){if(metadata!==undefined||m.plan.schemaVersion===9)throw fail('undeclared lighting Cube');return;}
  if(![9,10,12].includes(m.plan.schemaVersion)||!m.plan.gbuffer||!Array.isArray(declarations)||!declarations.length||declarations.length>(m.plan.resourceProfile==='BoundedComposition'?128:96)
    ||!Array.isArray(metadata)||metadata.length!==declarations.length)throw fail('lighting Cube ownership');
  const seen=new Set();
  for(let i=0;i<declarations.length;i++){
    const d=declarations[i],a=metadata[i];if(!fields(d,['passId','name','resource'])||!fields(a,['passId','name','resource','binding']))throw fail('lighting Cube record');
    const r=m.plan.passes.find(r=>r.id===d.passId),textures=r?.program?.resources?.filter(r=>r.kind==='textureCube')||[],slot=textures.findIndex(t=>t.name===d.name),key=d.passId+'/'+d.name;
    if(seen.has(key)
      ||i>0&&(d.passId<declarations[i-1].passId||d.passId===declarations[i-1].passId&&d.name<=declarations[i-1].name)
      ||!r||!['gbuffer-lighting','gbuffer-layer'].includes(r.kind)||textures.length>4||slot<0||textures[slot].type!=='Float4'||textures[slot].semantic!=='LinearColor'
      ||!resources.has(d.resource)||a.passId!==d.passId||a.name!==d.name||a.resource!==d.resource||a.binding!==slot+1)throw fail('lighting Cube binding');
    seen.add(key);
  }
  for(const r of m.plan.passes)if(['gbuffer-lighting','gbuffer-layer'].includes(r.kind)){
    const textures=r.program?.resources?.filter(r=>r.kind==='textureCube')||[],bindings=declarations.filter(d=>d.passId===r.id);
    if(textures.length!==bindings.length||textures.some(t=>!seen.has(r.id+'/'+t.name)))throw fail('missing lighting Cube binding');
  }
}

/** Validate owned payloads and every Cube reference before any GPU allocation. */
export async function validateCubeMetadata(m){
  const declarations=m.plan.cubes,metadata=m.cubes;
  if(declarations===undefined){
    if(metadata!==undefined||m.cubeBindings!==undefined||m.plan.cubeBindings!==undefined||[7,9].includes(m.plan.schemaVersion)||m.plan.passes.some(p=>p.program?.resources?.some(r=>r.kind==='textureCube')
      ||Object.values(p.samples||{}).some(s=>s.kind==='textureCube')))throw fail('undeclared Cube');
    return [];
  }
  if(m.plan.schemaVersion!==12&&m.plan.schemaVersion!==10&&m.plan.schemaVersion!==(m.plan.cubeBindings?.length?9:m.plan.shadows?.length?8:7)||!Array.isArray(declarations)||!declarations.length||declarations.length>4
    ||!Array.isArray(metadata)||metadata.length!==declarations.length)throw fail('declarations');
  const assets=[],resources=new Set();
  for(let i=0;i<declarations.length;i++){
    const d=declarations[i],a=metadata[i];
    if(!fields(d,['id','resource','payloadBase64'])||!fields(a,['id','resource','contentSha256','size','mipCount','logicalBytes'])
      ||typeof d.id!=='string'||!/^[a-zA-Z0-9_-]{1,48}$/.test(d.id)||i>0&&d.id<=declarations[i-1].id
      ||d.resource!=='user-cube-'+d.id||a.id!==d.id||a.resource!==d.resource||resources.has(d.resource)
      ||typeof d.payloadBase64!=='string'||d.payloadBase64.length>1398104
      ||!/^[A-Za-z0-9+/]*={0,2}$/.test(d.payloadBase64)||d.payloadBase64.length%4!==0)throw fail('owned asset');
    let binary;try{binary=atob(d.payloadBase64);}catch{throw fail('payload encoding');}
    const bytes=Uint8Array.from(binary,c=>c.charCodeAt(0));
    if(btoa(binary)!==d.payloadBase64||bytes.length<16||bytes.length>1048576)throw fail('payload bounds');
    const view=new DataView(bytes.buffer),size=view.getInt32(4,true),mipCount=view.getInt32(8,true),logicalBytes=view.getInt32(12,true);
    if(String.fromCharCode(...bytes.subarray(0,4))!=='CUB1'||size<1||size>64||mipCount<1||mipCount>Math.floor(Math.log2(size))+1)throw fail('payload header');
    const levels=[];let offset=16;
    for(let mip=0;mip<mipCount;mip++){
      const extent=Math.max(1,size>>mip),length=extent*extent*6*16;levels.push({mip,extent,offset,length});offset+=length;
    }
    if(logicalBytes!==offset-16||bytes.length!==offset||a.size!==size||a.mipCount!==mipCount||a.logicalBytes!==logicalBytes)throw fail('payload shape');
    for(let o=16;o<bytes.length;o+=16){
      if([0,4,8].some(c=>!Number.isFinite(view.getFloat32(o+c,true))||view.getFloat32(o+c,true)<0)||view.getFloat32(o+12,true)!==1)throw fail('HDR texel');
    }
    if(a.contentSha256!==await sha(bytes))throw fail('payload hash');
    resources.add(d.resource);assets.push({...a,bytes,levels});
  }
  validateCubeBindings(m,resources);
  for(const r of m.plan.passes){
    if([r.input,r.auxiliaryInput,r.output,r.computePair?.secondResource].some(id=>resources.has(id)))throw fail('numeric resource');
    const ir=r.program?.resources||[];
    for(const [name,s] of Object.entries(r.samples||{}))if(s.kind==='textureCube'||resources.has(s.resource)){
      const resource=ir.find(a=>a.name===name);
      if(!['shader','compute'].includes(r.kind)||s.kind!=='textureCube'||!resources.has(s.resource)
        ||s.semantic!=='LinearColor'||s.filter!=='Linear'||s.address!=='Clamp'
        ||resource?.kind!=='textureCube'||resource.type!=='Float4'||resource.semantic!=='LinearColor')throw fail('sample contract');
    }
    if(ir.some(a=>a.kind==='textureCube'&&(!['gbuffer-lighting','gbuffer-layer'].includes(r.kind)
      ?r.samples?.[a.name]?.kind!=='textureCube'||!resources.has(r.samples[a.name].resource)
      :!m.plan.cubeBindings?.some(b=>b.passId===r.id&&b.name===a.name))))throw fail('missing sample');
  }
  if((m.plan.buffers||[]).some(b=>resources.has(b.resource))||(m.plan.histories||[]).some(h=>resources.has(h.resource)||resources.has(h.source))
    ||(m.plan.geometryInputs||[]).some(g=>resources.has(g.resource))||(m.plan.materialInputs||[]).some(f=>resources.has(f.resource)))throw fail('numeric declaration');
  return assets;
}

export function checkCubeLimits(assets,device,manifest){
  if(assets.length&&manifest.passes.some(p=>p.artifact?.bindings.filter(b=>b.kind==='sampled-texture').length>device.limits.maxSampledTexturesPerShaderStage))throw new Error('WEBGPU_CUBE_BINDING_LIMIT');
  if(assets.some(a=>a.size>device.limits.maxTextureDimension2D)||assets.length&&device.limits.maxTextureArrayLayers<6)throw new Error('WEBGPU_CUBE_TEXTURE_LIMIT');
}

/** Keep immutable assets outside numeric front/back, History and read-only arenas. */
export function prepareCubes(owner,assets){
  owner.cubes=new Map();
  for(const a of assets){
    const texture=owner.own(owner.device.createTexture({label:a.resource,size:[a.size,a.size,6],mipLevelCount:a.mipCount,
      format:'rgba32float',usage:GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_DST}),a.logicalBytes);
    for(const level of a.levels)owner.device.queue.writeTexture({texture,mipLevel:level.mip,origin:[0,0,0]},
      a.bytes.subarray(level.offset,level.offset+level.length),{bytesPerRow:level.extent*16,rowsPerImage:level.extent},[level.extent,level.extent,6]);
    owner.cubes.set(a.resource,{...a,width:a.size,height:a.size,channels:4,texture,
      view:texture.createView({dimension:'2d-array',baseArrayLayer:0,arrayLayerCount:6,baseMipLevel:0,mipLevelCount:a.mipCount})});
  }
}
