import {drawGrassPopulation} from './webgpu-grass-population.mjs';
// Scene-owned directional shadows retain the shared row-vector, [0,1] depth and PCF contracts.
export const shadowKinds=new Set(['directionalShadow2D','directionalShadowCascades2D','directionalShadowInterpolated2D','directionalShadowInterpolatedCascades2D']);
export const shadowRasterAbi='engine-webgpu-shadow-raster-v1';
const fail=detail=>new Error('WEBGPU_SHADOW_ABI'+(detail?': '+detail:''));
const fields=(v,names)=>v&&typeof v==='object'&&!Array.isArray(v)&&Object.keys(v).sort().join()===names.slice().sort().join();
const finite=v=>typeof v==='number'&&Number.isFinite(v)&&Number.isFinite(Math.fround(v));
const vector=(v,n)=>Array.isArray(v)&&v.length===n&&v.every(finite);
const id=v=>typeof v==='string'&&/^[a-zA-Z0-9_-]{1,64}$/.test(v);
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const textureView=(owner,texture,descriptor)=>owner.framePreparationCache?owner.framePreparationCache.textureView(texture,descriptor):descriptor===undefined?texture.createView():texture.createView(descriptor);
const intentSame=(a,b)=>typeof a==='number'&&typeof b==='number'?Object.is(Math.fround(a),Math.fround(b)):
  a&&b&&typeof a==='object'&&typeof b==='object'?same(Object.keys(a),Object.keys(b))&&Object.keys(a).every(k=>intentSame(a[k],b[k])):a===b;
const sha=async v=>[...new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(v)))].map(b=>b.toString(16).padStart(2,'0')).join('');
const cascaded=d=>[2,4].includes(d?.schemaVersion);
const filtered=d=>[3,4].includes(d?.schemaVersion);
export const shadowKind=d=>cascaded(d)?filtered(d)?'directionalShadowInterpolatedCascades2D':'directionalShadowCascades2D':filtered(d)?'directionalShadowInterpolated2D':'directionalShadow2D';
export const shadowMaps=d=>cascaded(d)?d.cascades:[{id:d.id,viewProjection:d.viewProjection,size:d.size,depthBias:d.depthBias,pcfRadius:d.pcfRadius}];
export function shadowLightingSourceAbi(layoutHash,program){
  const resources=program.resources.filter(r=>shadowKinds.has(r.kind)),cascade=resources.some(r=>r.kind.includes('Cascades'));
  return 'engine-webgpu-gbuffer-lighting-v1:'+layoutHash+':'+(cascade?'engine-gbuffer-lighting-cascades-compute-v1':'engine-gbuffer-lighting-compute-v1')
    +(resources.length?':engine-webgpu-shadow-array-v1':'');
}
function affine(m){return vector(m,16)&&m[3]===0&&m[7]===0&&m[11]===0&&m[15]===1;}
function inverseAffine(m){
  if(!affine(m))throw fail('affine matrix');
  m=m.map(Math.fround);
  const a=m[0],b=m[1],c=m[2],d=m[4],e=m[5],f=m[6],g=m[8],h=m[9],i=m[10],det=a*(e*i-f*h)-b*(d*i-f*g)+c*(d*h-e*g);
  const r=[(e*i-f*h)/det,(c*h-b*i)/det,(b*f-c*e)/det,0,(f*g-d*i)/det,(a*i-c*g)/det,(c*d-a*f)/det,0,
    (d*h-e*g)/det,(b*g-a*h)/det,(a*e-b*d)/det,0,0,0,0,1];
  for(let j=0;j<3;j++)r[12+j]=-(m[12]*r[j]+m[13]*r[4+j]+m[14]*r[8+j]);
  if(!det||!r.every(finite))throw fail('invertible matrix');return r;
}
function rigid(m){
  inverseAffine(m);m=m.map(Math.fround);const f=Math.fround,axes=[0,1,2].map(j=>[m[j],m[4+j],m[8+j]]),dot=(a,b)=>f(f(f(a[0]*b[0])+f(a[1]*b[1]))+f(a[2]*b[2]));
  const a=axes[1],b=axes[2],cross=[f(f(a[1]*b[2])-f(a[2]*b[1])),f(f(a[2]*b[0])-f(a[0]*b[2])),f(f(a[0]*b[1])-f(a[1]*b[0]))];
  if(axes.some(a=>Math.abs(dot(a,a)-1)>1e-5)||Math.abs(dot(axes[0],axes[1]))>1e-5||Math.abs(dot(axes[0],axes[2]))>1e-5||Math.abs(dot(axes[1],axes[2]))>1e-5
    ||dot(axes[0],cross)<f(1-1e-5))throw fail('rigid selection view');
}
export function validateShadowDeclaration(d){
  const cascade=cascaded(d),filter=filtered(d);
  if(!d||![1,2,3,4].includes(d.schemaVersion)||!fields(d,['schemaVersion','id','sceneId','lightId','directionToLight',
    ...(cascade?['selectionView','blendFraction','cascades']:['viewProjection','size','depthBias','pcfRadius']),...(filter?['filter']:[])])
    ||![d.id,d.sceneId,d.lightId].every(id)||!vector(d.directionToLight,3)||filter&&d.filter!=='Interpolated')throw fail('declaration');
  const f=Math.fround,dot=(a,b)=>f(f(f(a[0]*b[0])+f(a[1]*b[1]))+f(a[2]*b[2]));
  const dir=d.directionToLight.map(f),square=dot(dir,dir);
  if(Math.abs(square-1)>1e-5)throw fail('light direction');
  if(cascade){rigid(d.selectionView);if(!finite(d.blendFraction)||d.blendFraction<0||d.blendFraction>.5||!Array.isArray(d.cascades)||d.cascades.length<1||d.cascades.length>4)throw fail('cascades');}
  const maps=shadowMaps(d),names=new Set();
  for(let j=0;j<maps.length;j++){
    const m=maps[j];if(cascade&&!fields(m,['id','viewProjection','size','nearDepth','farDepth','depthBias','pcfRadius'])||!id(m.id)||names.has(m.id)
      ||!Number.isInteger(m.size)||m.size<16||m.size>2048||!finite(m.depthBias)||Math.fround(m.depthBias)<0||Math.fround(m.depthBias)>1||![0,1].includes(m.pcfRadius))throw fail('map');
    names.add(m.id);inverseAffine(m.viewProjection);
    const gradient=[m.viewProjection[2],m.viewProjection[6],m.viewProjection[10]].map(f),squared=dot(gradient,gradient),length=f(Math.sqrt(squared));
    if(!Number.isFinite(squared)||squared<=0||dot(gradient.map(v=>f(v/length)),dir.map(v=>-v))<f(1-1e-5))throw fail('projection direction');
    if(cascade&&(!finite(m.nearDepth)||!finite(m.farDepth)||Math.fround(m.nearDepth)<0||Math.fround(m.farDepth)<=Math.fround(m.nearDepth)
      ||j>0&&Math.fround(m.nearDepth)!==Math.fround(maps[j-1].farDepth)))throw fail('splits');
  }
}
export function shadowUniformValues(d,ordinal=-1){
  const maps=shadowMaps(d),values=new Float32Array(cascaded(d)?96:20);
  for(let i=0;i<(cascaded(d)?4:1);i++){const m=maps[Math.min(i,maps.length-1)];values.set([...m.viewProjection,ordinal,m.depthBias,m.pcfRadius,m.size],i*20);}
  if(cascaded(d)){
    const v=d.selectionView;values.set([-v[2],-v[6],-v[10],-v[14]],80);
    for(let i=0;i<4;i++){const m=maps[Math.min(i,maps.length-1)];values[84+i]=m.farDepth;
      values[88+i]=i<maps.length-1?Math.fround(Math.fround(d.blendFraction)*Math.min(Math.fround(Math.fround(m.farDepth)-Math.fround(m.nearDepth)),Math.fround(Math.fround(maps[i+1].farDepth)-Math.fround(maps[i+1].nearDepth)))):0;}
    values.set([maps.length,maps[0].nearDepth,ordinal,0],92);
  }return values;
}
function validateUniformBytes(a,expected){
  if(a.uniformByteCount!==expected.byteLength||!Array.isArray(a.uniformBytes)||a.uniformBytes.length!==expected.byteLength||a.uniformBytes.some(v=>!Number.isInteger(v)||v<0||v>255))throw fail('uniform bytes');
  const v=new DataView(new Uint8Array(a.uniformBytes).buffer),want=new DataView(expected.buffer);
  for(let i=0;i<expected.length;i++)if(v.getUint32(i*4,true)!==want.getUint32(i*4,true))throw fail('uniform intent');
}
function validateRaster(a,vertex){
  if(!a||a.stage!==(vertex?'vertex':'fragment')||a.entryPoint!==(vertex?'commonShadowMain':'shadowDepthMain')||a.sourceBindingAbi!==shadowRasterAbi
    ||!Array.isArray(a.bindings)||!Array.isArray(a.fragmentOutputs))throw fail('raster artifact');
  if(vertex){
    if(a.bindings.length!==1||a.bindings[0].group!==0||a.bindings[0].binding!==0||a.bindings[0].kind!=='uniform-buffer'||a.bindings[0].minBindingSize!==64
      ||a.fragmentOutputs.length||!Array.isArray(a.vertexAttributes)||a.vertexAttributes.length!==5||new Set(a.vertexAttributes.map(v=>v.location)).size!==5
      ||a.vertexAttributes.some(v=>!Number.isInteger(v.location)||v.location<0||v.location>=16)
      ||!same(a.vertexAttributes.map(v=>({name:v.name,format:v.format})),[{name:'position',format:'float32x3'},...Array.from({length:4},(_,i)=>({name:'m'+i,format:'float32x4'}))]))throw fail('vertex ABI');
  }else if(a.bindings.length||a.fragmentOutputs.length!==1||a.fragmentOutputs[0].location!==0||a.fragmentOutputs[0].format!=='float32')throw fail('depth output');
}
export async function validateShadowMetadata(m){
  const declarations=m.plan.shadows,metadata=m.shadows;
  if(!declarations){if(metadata||m.shadowBindings||m.plan.shadowBindings||m.plan.schemaVersion===8||m.plan.passes.some(p=>p.program?.resources?.some(r=>shadowKinds.has(r.kind))))throw fail('undeclared producer');return;}
  if(m.plan.schemaVersion!==12&&m.plan.schemaVersion!==11&&m.plan.schemaVersion!==10&&m.plan.schemaVersion!==(m.plan.cubeBindings?.length?9:8)||!Array.isArray(declarations)||declarations.length!==1||!Array.isArray(metadata)||metadata.length!==declarations.length)throw fail('ownership');
  for(let i=0;i<declarations.length;i++){
    const d=declarations[i],a=metadata[i];if(!fields(d,['id','resource','declaration'])||!a||a.id!==d.id||a.resource!==d.resource||d.resource!=='directional-shadow-'+d.id||d.id!==d.declaration?.id
      ||!fields(a,['id','resource','contentSha256','declaration','declarationCanonicalJson','uniformByteCount','uniformBytes','arraySize','mapCount','vertexArtifact','fragmentArtifact'])||!intentSame(a.declaration,d.declaration)
      ||typeof a.declarationCanonicalJson!=='string'||!intentSame(JSON.parse(a.declarationCanonicalJson),d.declaration))throw fail('owned producer');
    validateShadowDeclaration(d.declaration);const def=d.declaration,maps=shadowMaps(def);
    const domain=cascaded(def)?filtered(def)?'render-directional-shadow-cascades-v2':'render-directional-shadow-cascades-v1':filtered(def)?'render-directional-shadow-v2':'render-directional-shadow-v1';
    if(a.contentSha256!==await sha(domain+'\n'+a.declarationCanonicalJson)||a.arraySize!==Math.max(...maps.map(m=>m.size))||a.mapCount!==maps.length)throw fail('producer identity');
    validateUniformBytes(a,shadowUniformValues(def));validateRaster(a.vertexArtifact,true);validateRaster(a.fragmentArtifact,false);
  }
  const bindings=m.plan.shadowBindings===undefined?[]:m.plan.shadowBindings,owned=m.shadowBindings===undefined?[]:m.shadowBindings;
  if(bindings===null||owned===null||m.plan.shadowBindings!==undefined&&!bindings.length||m.shadowBindings!==undefined&&!owned.length)throw fail('empty lighting bindings');
  if(!Array.isArray(bindings)||!Array.isArray(owned)||owned.length!==bindings.length)throw fail('lighting ownership');
  const seen=new Set();
  for(let i=0;i<bindings.length;i++){
    const d=bindings[i],a=owned[i],r=m.plan.passes.find(r=>r.id===d.passId),producer=declarations.find(s=>s.resource===d.resource);
    if(!fields(d,['passId','name','resource'])||!fields(a,['passId','name','resource','uniformByteCount','uniformBytes','binding','uniformBinding'])||seen.has(d.passId)
      ||i>0&&d.passId<=bindings[i-1].passId||!r||!['gbuffer-lighting','gbuffer-layer'].includes(r.kind)||!producer||a.passId!==d.passId||a.name!==d.name||a.resource!==d.resource||a.binding!==8||a.uniformBinding!==7)throw fail('lighting binding');
    seen.add(d.passId);const def=producer.declaration,resources=r.program.resources.filter(r=>shadowKinds.has(r.kind));
    if(resources.length!==1||resources[0].name!==d.name||resources[0].kind!==shadowKind(def)||resources[0].type!=='Float'||resources[0].semantic!=='None')throw fail('lighting resource');
    const lighting=m.plan.lightingBindings?.find(b=>b.passId===d.passId),lights=lighting?.lighting.lights||[],ordinal=lights.findIndex(l=>l.id===def.lightId);
    if(lighting&&ordinal<0)throw fail('shadow light missing');
    if(ordinal>=0&&(lights[ordinal].type!=='Directional'||!lights[ordinal].castShadow||!same(lights[ordinal].direction.map(Math.fround),def.directionToLight.map(Math.fround))))throw fail('light match');
    validateUniformBytes(a,shadowUniformValues(def,ordinal));
  }
  const pre=new Set(m.geometryPrepassIds);
  for(const r of m.plan.passes){
    const resources=r.program?.resources?.filter(r=>shadowKinds.has(r.kind))||[];
    if(resources.length>1||resources.length&&(r.updateMode==='WhenInputsChange'||pre.has(r.id)))throw fail('dynamic dependency');
    if(r.kind==='sorted-alpha-layer')continue;
    if(['gbuffer-lighting','gbuffer-layer'].includes(r.kind)){if(resources.length!==Number(seen.has(r.id)))throw fail('missing lighting producer');continue;}
    for(const resource of resources){const s=r.samples?.[resource.name],p=declarations.find(p=>p.resource===s?.resource);
      if(!p||s.kind!==resource.kind||s.kind!==shadowKind(p.declaration)||s.semantic!=='None'||s.filter!=='Nearest'||s.address!=='Clamp'||resource.type!=='Float'||resource.semantic!=='None')throw fail('sample ownership');}
  }
  const reserved=new Set(declarations.map(d=>d.resource));
  if(m.plan.passes.some(r=>[r.input,r.auxiliaryInput,r.output,r.computePair?.secondResource].some(s=>reserved.has(s)))
    ||m.plan.buffers?.some(b=>reserved.has(b.resource))||m.plan.histories?.some(h=>reserved.has(h.resource)||reserved.has(h.source))
    ||m.plan.geometryInputs?.some(g=>reserved.has(g.resource))||m.plan.materialInputs?.some(g=>reserved.has(g.resource)))throw fail('producer alias');
  for(const r of m.plan.passes)for(const s of Object.values(r.samples||{}))if(shadowKinds.has(s.kind)!==reserved.has(s.resource))throw fail('producer sample alias');
}
export function shadowOwnedBytes(m,device){
  let bytes=0;for(const a of m.shadows||[]){
    if(a.arraySize>device.limits.maxTextureDimension2D||a.mapCount>device.limits.maxTextureArrayLayers||device.limits.maxUniformBufferBindingSize<64)throw fail('device limits');
    bytes+=a.arraySize*a.arraySize*4*(2*a.mapCount+1)+a.mapCount*(64+(m.materialPrograms?.some(p=>p.maskedShadowArtifact)?208:0));
  }
  for(const a of m.shadowBindings||[]){if(a.uniformByteCount>device.limits.maxUniformBufferBindingSize)throw fail('uniform limit');bytes+=a.uniformByteCount;}
  for(const p of m.passes||[])if(p.artifact?.requiredLimits?.sampledTexturesPerStage>(device.limits.maxSampledTexturesPerShaderStage??16))throw fail('sampled texture limit');
  return bytes;
}
function frameDeclaration(frame,m){
  const original=m.plan.shadows[0].declaration,d=Object.hasOwn(frame.shadow||{},'values')?frame.shadow.values:original;
  if(!fields(frame.shadow,['sceneId','selectionView',...(Object.hasOwn(frame.shadow||{},'values')?['values']:[])]))throw fail('frame fields');
  if(Object.hasOwn(frame.shadow,'values')){
    validateShadowDeclaration(d);
    if(d.id!==original.id||d.sceneId!==original.sceneId||d.lightId!==original.lightId||shadowKind(d)!==shadowKind(original)
      ||!same(d.directionToLight.map(Math.fround),original.directionToLight.map(Math.fround))
      ||shadowMaps(d).length!==shadowMaps(original).length||shadowMaps(d).some((a,i)=>a.id!==shadowMaps(original)[i].id||a.size!==shadowMaps(original)[i].size))throw fail('value layout');
  }
  return d;
}
export function activeShadowDeclaration(owner,resource){const p=owner.shadows.get(resource);return p.candidateValues??p.values??p.metadata.declaration;}
export function validateShadowFrame(frame,scene,m,boundsCache=null){
  if(!m.plan.shadows?.length)return;
  const d=frameDeclaration(frame,m);
  if(frame.shadow.sceneId!==d.sceneId||scene?.frame.shadow?.sceneId!==d.sceneId)throw fail('scene identity');
  if(cascaded(d)){
    const f=Math.fround;rigid(frame.shadow.selectionView);const v=frame.shadow.selectionView.map(f),selection=d.selectionView.map(f),inv=inverseAffine(v).map(f),captured=inverseAffine(selection).map(f);
    const square=(a,b)=>a.reduce((s,x,i)=>{const delta=f(x-b[i]);return f(s+f(delta*delta));},0),tolerance=f(f(1e-5)*f(1e-5));
    if(square(inv.slice(12,15),captured.slice(12,15))>tolerance||square([v[2],v[6],v[10],v[14]],[selection[2],selection[6],selection[10],selection[14]])>tolerance)throw fail('selection view requires refit');
  }else if(frame.shadow.selectionView!==null)throw fail('single-map selection');
  const limit=3.4028234663852886e38/64;
  const envelope=(xyz,rows)=>Array.from({length:3},(_,j)=>{
    let sum=Math.abs(rows[12+j]);for(let i=0;i<3;i++)sum+=xyz[i]*Math.abs(rows[i*4+j]);
    if(!Number.isFinite(sum)||sum>limit)throw fail('caster projection overflow');return sum;
  });
  for(const x of frame.instances){
    if(typeof x.castShadow!=='boolean')throw fail('caster boolean');if(!x.castShadow)continue;
    if(!vector(x.values,40)||!affine(x.values.slice(0,16)))throw fail('caster world');
    let bounds=boundsCache?.get(x.meshId);if(!bounds){
      const g=m.plan.geometryInputs?.find(g=>g.meshId===x.meshId),mesh=scene?.meshes.find(p=>p.name===x.meshId);
      if(g)bounds=g.bounds.minimum.map((v,i)=>Math.max(Math.abs(v),Math.abs(g.bounds.maximum[i])));
      else{if(!mesh)throw fail('caster mesh');bounds=[0,0,0];for(let i=0;i<mesh.vertices.length;i+=8)for(let j=0;j<3;j++)bounds[j]=Math.max(bounds[j],Math.abs(mesh.vertices[i+j]));}
      boundsCache?.set(x.meshId,bounds);
    }
    const world=envelope(bounds.map(Math.fround),x.values.map(Math.fround));for(const map of shadowMaps(d))envelope(world,map.viewProjection.map(Math.fround));
  }
}
// Stage all CPU values before any upload. Metadata and ownership hashes always describe the original Cook.
export function stageShadowValues(owner,frame,sceneAssets){
  if(!owner.shadows.size)return null;
  const d=frameDeclaration(frame,owner.manifest),p=[...owner.shadows.values()][0],prior=p.values??p.metadata.declaration,writes=[];
  const add=(buffer,next,previous)=>writes.push({buffer,next:new Uint8Array(next.buffer,next.byteOffset,next.byteLength),prior:new Uint8Array(previous.buffer,previous.byteOffset,previous.byteLength)});
  shadowMaps(d).forEach((map,i)=>add(p.maps[i].uniform,new Float32Array(map.viewProjection),new Float32Array(shadowMaps(prior)[i].viewProjection)));
  for(const a of owner.shadowBindings.values()){
    const ordinal=new DataView(new Uint8Array(a.metadata.uniformBytes).buffer).getFloat32(64,true);
    add(a.uniform,shadowUniformValues(d,ordinal),shadowUniformValues(prior,ordinal));
  }
  for(const material of sceneAssets?.materials.values()||[]){const program=material.program;
    if(!program?.shadowUniform)continue;
    const bound=program.definition.shadows[0];if(bound.resource!==p.metadata.resource)throw fail('material value owner');
    const ordinal=new DataView(bound.uniformBytes.buffer,bound.uniformBytes.byteOffset,bound.uniformBytes.byteLength).getFloat32(64,true);
    add(program.shadowUniform,shadowUniformValues(d,ordinal),shadowUniformValues(prior,ordinal));
  }
  return {producer:p,declaration:d,writes,uploaded:false,changed:!intentSame(d,prior)};
}
export function uploadShadowValues(owner,candidate){
  if(!candidate)return;candidate.uploaded=true;candidate.producer.candidateValues=candidate.declaration;
  for(const w of candidate.writes)owner.device.queue.writeBuffer(w.buffer,0,w.next);
}
export function acceptShadowValues(owner,candidate){
  if(!candidate)return;const p=candidate.producer;p.values=candidate.declaration;delete p.candidateValues;
  if(candidate.changed)p.valueRevision=(p.valueRevision??0)+1;
  owner.host.report.shadowValues={revision:p.valueRevision??0,declaration:structuredClone(p.values),mapCount:p.maps.length,
    scope:'Same-layout frame values; caster, lighting and material uniforms commit with successful GPU frame. Original Cook metadata retained.'};
}
export function rollbackShadowValues(owner,candidate){
  if(!candidate?.uploaded)return;for(const w of candidate.writes)owner.device.queue.writeBuffer(w.buffer,0,w.prior);delete candidate.producer.candidateValues;
}
async function artifact(owner,a,label){
  if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(a.wgsl))throw fail('artifact path');const r=await owner.preparation.fetchBytes(new URL(a.wgsl,owner.url));if(!r.ok)throw fail('artifact fetch');
  const bytes=r.bytes,digest=[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(b=>b.toString(16).padStart(2,'0')).join('');
  if(digest!==a.wgslSha256)throw fail('artifact hash');return owner.module(new TextDecoder().decode(bytes),label);
}
export async function prepareShadows(owner){
  owner.shadows=new Map((owner.manifest.shadows||[]).map(metadata=>[metadata.resource,null]));owner.shadowBindings=new Map();owner.shadowBounds=new Map();
  await owner.preparation.map(owner.manifest.shadows||[],async a=>{
    const [vertex,fragment]=await owner.preparation.map([[a.vertexArtifact,a.id+'-shadow-vertex'],[a.fragmentArtifact,a.id+'-shadow-fragment']],([source,label])=>artifact(owner,source,label)),device=owner.device,preparation=owner.preparation;
    const layout=preparation.groupLayout({entries:[{binding:0,visibility:GPUShaderStage.VERTEX,buffer:{type:'uniform',minBindingSize:64}}]});
    const pipeline=await preparation.renderPipeline({label:a.id+'-shadow',layout:preparation.pipelineLayout({bindGroupLayouts:[layout]}),
      vertex:{module:vertex,entryPoint:a.vertexArtifact.entryPoint,buffers:[{arrayStride:32,attributes:[{shaderLocation:a.vertexArtifact.vertexAttributes[0].location,offset:0,format:'float32x3'}]},
        {arrayStride:160,stepMode:'instance',attributes:Array.from({length:4},(_,i)=>({shaderLocation:a.vertexArtifact.vertexAttributes[i+1].location,offset:i*16,format:'float32x4'}))}]},
      fragment:{module:fragment,entryPoint:a.fragmentArtifact.entryPoint,targets:[{format:'r32float'}]},primitive:{topology:'triangle-list',cullMode:'none'},
      depthStencil:{format:'depth32float',depthWriteEnabled:true,depthCompare:'less'}});
    const size=a.arraySize,make=label=>owner.own(device.createTexture({label,size:[size,size,a.mapCount],format:'r32float',usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING|(owner.host.options?.diagnosticShadows===true?GPUTextureUsage.COPY_SRC:0)}),size*size*a.mapCount*4);
    const p={metadata:a,pipeline,front:make(a.id+'-shadow-accepted'),back:make(a.id+'-shadow-candidate'),generation:0,
      depth:owner.own(device.createTexture({label:a.id+'-shadow-depth',size:[size,size],format:'depth32float',usage:GPUTextureUsage.RENDER_ATTACHMENT}),size*size*4)};
    p.maps=shadowMaps(a.declaration).map(map=>{const uniform=owner.buffer(map.id+'-shadow-view',64,GPUBufferUsage.UNIFORM,new Float32Array(map.viewProjection));
      const entries=[{binding:0,resource:{buffer:uniform}}];
      return {map,uniform,group:owner.framePreparationCache?owner.framePreparationCache.bindGroup(device,layout,entries):device.createBindGroup({layout,entries})};});
    if(owner.framePreparationCache?.enabled)p.fixedViews=new Map([p.front,p.back].map(texture=>[texture,{
      array:textureView(owner,texture,{dimension:'2d-array'}),
      layers:p.maps.map((_,layer)=>textureView(owner,texture,{dimension:'2d',baseArrayLayer:layer,arrayLayerCount:1}))
    }]));
    if(owner.manifest.materialPrograms?.some(m=>m.maskedShadowArtifact)){
      for(const map of p.maps){map.maskedUniform=owner.buffer('masked-shadow-frame',208,GPUBufferUsage.UNIFORM);
        map.maskedGroup=device.createBindGroup({layout:owner.host.sharedFrameLayout,entries:[{binding:0,resource:{buffer:map.maskedUniform}},{binding:1,resource:textureView(owner,owner.host.shadow)},{binding:2,resource:owner.host.sampler}]});}
      p.masked=new Map();
      for(const metadata of owner.manifest.materialPrograms.filter(m=>m.maskedShadowArtifact)){
        const a=metadata.maskedShadowArtifact,program=owner.materialPrograms.get(metadata.id);
        if(a.stage!=='fragment'||a.entryPoint!=='maskedShadowDepthMain'||!a.sourceBindingAbi?.startsWith('engine-webgpu-masked-shadow-v1:')||a.fragmentOutputs.length!==1||a.fragmentOutputs[0].format!=='float32'||a.bindings.some(b=>b.group>2))throw fail('masked artifact');
        const module=await artifact(owner,a,metadata.id+'-masked-shadow');
        // Common identity vertex, complete shared Surface fragment, explicit material bindings.
        const pipeline=await preparation.renderPipeline({label:metadata.id+'-masked-shadow',layout:preparation.pipelineLayout({bindGroupLayouts:[owner.host.sharedFrameLayout,owner.host.sharedMaterialLayout,program.layout]}),
          vertex:{...owner.host.forwardVertex,module:owner.gbuffer.vertex,entryPoint:owner.manifest.gbuffer.vertexArtifact.entryPoint},
          fragment:{module,entryPoint:a.entryPoint,targets:[{format:'r32float'}]},primitive:{topology:'triangle-list',cullMode:'none'},depthStencil:{format:'depth32float',depthWriteEnabled:true,depthCompare:'less'}});
        p.masked.set(metadata.id,{pipeline,program});
      }
    }
    owner.shadows.set(a.resource,p);
  });
  for(const a of owner.manifest.shadowBindings||[])owner.shadowBindings.set(a.passId,{metadata:a,uniform:owner.buffer(a.passId+'-shadow-parameters',a.uniformByteCount,GPUBufferUsage.UNIFORM,new Uint8Array(a.uniformBytes))});
}
export function shadowView(owner,resource){const p=owner.shadows.get(resource);if(!p)throw fail('producer binding');return (owner.framePreparationCache?.enabled&&p.fixedViews?.get(p.back)?.array)||textureView(owner,p.back,{dimension:'2d-array'});}
export function encodeShadows(owner,encoder,frame,measure,culling=null){
  let grassInstances=0,grassDrawCalls=0;
  for(const p of owner.shadows.values())for(let layer=0;layer<p.maps.length;layer++){
    const {group,maskedUniform,maskedGroup}=p.maps[layer],map=shadowMaps(p.candidateValues??p.values??p.metadata.declaration)[layer],label='shadow-'+p.metadata.id+'-'+map.id,raster=encoder.beginRenderPass({label,...owner.host.timestamps(measure,label,'shadow'),
      colorAttachments:[{view:(owner.framePreparationCache?.enabled&&p.fixedViews?.get(p.back)?.layers[layer])||textureView(owner,p.back,{dimension:'2d',baseArrayLayer:layer,arrayLayerCount:1}),loadOp:'clear',storeOp:'store',clearValue:[1,0,0,0]}],
      depthStencilAttachment:{view:textureView(owner,p.depth),depthLoadOp:'clear',depthStoreOp:'store',depthClearValue:1}});
    const view=culling?.view(label,map.viewProjection,new Set(frame.instances.filter(x=>x.castShadow).map(x=>x.objectId)),'shadow');
    if(maskedUniform){const values=new Float32Array(frame.uniform);values.set(map.viewProjection,0);owner.device.queue.writeBuffer(maskedUniform,0,values);}
    raster.setViewport(0,0,map.size,map.size,0,1);raster.setScissorRect(0,0,map.size,map.size);raster.setPipeline(p.pipeline);raster.setBindGroup(0,group);
    for(let i=0;i<frame.instances.length;i++){const x=frame.instances[i];if(!x.castShadow)continue;const mesh=owner.host.meshes.find(m=>m.name===x.meshId);
      if(culling&&x.values[27]!==1&&!culling.submit(view,x,mesh))continue;
      const asset=owner.host.sceneAssets.materials.get(x.materialId),masked=p.masked?.get(asset?.program?.definition.id);
      if(masked){raster.setPipeline(masked.pipeline);raster.setBindGroup(0,maskedGroup);raster.setBindGroup(1,asset.group);raster.setBindGroup(2,owner.materialGroup(asset,masked.program));}
      else {raster.setPipeline(p.pipeline);raster.setBindGroup(0,group);}
      let count=1;if(x.values[27]===1&&owner.host.options.batchGpuGrass!==false)while(i+count<frame.instances.length){const n=frame.instances[i+count];if(n.values[27]!==1||!n.castShadow||n.meshId!==x.meshId||n.materialId!==x.materialId)break;count++;}
      const topologyMesh=owner.topology?.drawMesh(x.meshId);raster.setVertexBuffer(0,topologyMesh?.vertex||owner.safe.get(x.meshId)?.back||mesh.vertex);raster.setVertexBuffer(1,owner.host.instances,i*160,count*160);raster.setIndexBuffer(topologyMesh?.index||mesh.index,'uint32');raster.drawIndexed(topologyMesh?.count??mesh.count,count);if(x.values[27]===1){grassInstances+=count;grassDrawCalls++;}i+=count-1;}
    if(owner.grassPopulation){grassDrawCalls+=drawGrassPopulation(owner,raster,1,maskedGroup);grassInstances=-1;}
    raster.end();
  }
  owner.host.report.gpuGrass={...owner.host.report.gpuGrass,shadowInstances:grassInstances,shadowDrawCalls:grassDrawCalls};
}
export function commitShadows(owner){for(const p of owner.shadows.values()){[p.front,p.back]=[p.back,p.front];p.generation++;}}
