import {shadowKinds,shadowView} from './webgpu-shadows.mjs';
// The first common deferred profile shares the C# StandardHalf and lighting contracts.
import {validateLightingPass,lightingPlanSchema} from './webgpu-lighting.mjs';
import {cubeBindingsForPass,cubeLightingSourceAbi} from './webgpu-cubes.mjs';
const fail = detail => new Error('WEBGPU_GBUFFER_ABI' + (detail ? ': ' + detail : ''));
const same = (a,b) => JSON.stringify(a)===JSON.stringify(b);
const sha = async value => [...new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(value)))].map(x=>x.toString(16).padStart(2,'0')).join('');
const counts = {Float:1,Float2:2,Float3:3,Float4:4};
const standardHalf = {
  schemaVersion:2,id:'surface-standard-half',attachments:[
    {id:'base-metal',format:'RGBA16_SFLOAT',channels:['BaseColorR','BaseColorG','BaseColorB','Metallic'],clear:[0,0,0,0]},
    {id:'normal-rough',format:'RGBA16_SFLOAT',channels:['NormalX','NormalY','NormalZ','Roughness'],clear:[0,0,0,0]},
    {id:'emission-coverage',format:'RGBA16_SFLOAT',channels:['EmissionR','EmissionG','EmissionB','Coverage'],clear:[0,0,0,0]}],
  objectIdLocation:3,objectIdFormat:'R32_UINT',objectIdClear:0,depthMeaning:'device-depth-zero-to-one',depthClear:1
};
const standardHalfUv = {...standardHalf,schemaVersion:3,id:'surface-standard-half-uv',attachments:[...standardHalf.attachments,
  {id:'surface-uv',format:'RG32_SFLOAT',channels:['SurfaceUvX','SurfaceUvY','Zero','Zero'],clear:[0,0,0,0]}],objectIdLocation:4};
export const splitGBufferRasterAbi='engine-webgpu-gbuffer-split-raster-v1';
export function hasGBufferSurfaceUv(m){return !!m.gbuffer?.surfaceUvResourceId;}

function validateArtifact(a,stage,entryPoint) {
  if(!a||a.stage!==stage||a.entryPoint!==entryPoint||!Array.isArray(a.bindings)||!Array.isArray(a.fragmentOutputs)
    ||typeof a.sourceBindingAbi!=='string'||!a.sourceBindingAbi.startsWith('engine-webgpu-gbuffer-')
    ||new Set(a.bindings.map(b=>b.group+'/'+b.binding)).size!==a.bindings.length)throw fail('artifact');
}
export function validateGBufferLightingArtifact(a,planeCount=3,sceneLights=false,shadowBytes=0,cubes=[]) {
  validateArtifact(a,'compute','gbufferLightingMain');
  const l=a.requiredLimits;
  if(!l||l.workgroupX!==8||l.workgroupY!==8||l.workgroupZ!==1||a.fragmentOutputs.length)throw fail('lighting dispatch');
  for(const b of a.bindings){
    const valid=b.group===0&&(b.binding===0&&b.kind==='storage-buffer'&&b.wgslType==='array<u32>'
      ||b.binding===1&&b.kind==='uniform-buffer'&&b.minBindingSize===176
      ||b.binding>=2&&b.binding<4+planeCount&&b.kind==='sampled-texture'&&b.wgslType===(b.binding===3?'texture_2d<u32>':'texture_2d<f32>')
      ||b.binding===31&&b.kind==='uniform-buffer'&&b.minBindingSize===16)
      ||b.group===2&&b.kind==='uniform-buffer'&&(b.binding===0&&b.minBindingSize===320||sceneLights&&b.binding===6&&b.minBindingSize===1040||shadowBytes&&b.binding===7&&b.minBindingSize===shadowBytes)
      ||shadowBytes&&b.group===2&&b.binding===8&&b.kind==='sampled-texture'&&b.wgslType==='texture_2d_array<f32>'
      ||b.group===2&&cubes.some(c=>c.binding===b.binding)&&b.kind==='sampled-texture'&&b.wgslType==='texture_2d_array<f32>';
    if(!valid)throw fail('lighting binding '+b.group+'/'+b.binding);
  }
  for(const index of [0,1,2,3,...Array.from({length:planeCount},(_,i)=>4+i),31])if(!a.bindings.some(b=>b.group===0&&b.binding===index))throw fail('missing lighting binding');
  if(sceneLights&&!a.bindings.some(b=>b.group===2&&b.binding===6))throw fail('missing sceneLights binding');
  if(shadowBytes&&![7,8].every(index=>a.bindings.some(b=>b.group===2&&b.binding===index)))throw fail('missing shadow binding');
  if(a.bindings.some(b=>b.group===2&&cubes.some(c=>c.binding===b.binding))&&!a.bindings.some(b=>b.group===2&&b.binding===0))throw fail('missing Cube metadata Uniform');
}
function validateRasterArtifact(a,vertex=false,split=false,uv=false) {
  validateArtifact(a,vertex?'vertex':'fragment',vertex?'commonMaterialVertexMain':uv?'fragmentGBufferUvMain':split?'fragmentGBufferBaseMain':'fragmentGBufferMain');
  const outputs=uv?[{location:0,format:'float32x2'}]:[
    {location:0,format:'float32x4'},{location:1,format:'float32x4'},{location:2,format:'float32x4'},{location:3,format:'uint32'}];
  if(!vertex&&!same(a.fragmentOutputs.map(o=>({location:o.location,format:o.format})).sort((a,b)=>a.location-b.location),outputs))throw fail('MRT');
  for(const b of a.bindings){
    const valid=b.group===0&&b.binding===0&&b.kind==='uniform-buffer'&&b.minBindingSize===208
      ||b.group===1&&(b.binding===0&&b.kind==='sampled-texture'||b.binding===1&&b.kind==='sampler')
      ||!vertex&&b.group===2&&(b.binding===0&&b.kind==='uniform-buffer'&&b.minBindingSize===320||b.binding>=1&&b.binding<=4&&b.kind==='sampled-texture')
      ||uv&&b.group===3&&b.binding===0&&b.kind==='sampled-texture'&&b.wgslType==='texture_2d<u32>';
    if(!valid)throw fail('raster binding');
  }
  if(uv&&!a.bindings.some(b=>b.group===3&&b.binding===0))throw fail('UV identity binding');
}

/** Verify exact owned declarations, rather than accepting rehashed layout metadata. */
export async function validateGBufferMetadata(m) {
  const declaration=m.plan.gbuffer,g=m.gbuffer;
  if(!declaration){if(g!==undefined||m.plan.geometry!=='forward-v1'||m.plan.schemaVersion===4
    ||m.plan.passes.some(r=>r.kind==='gbuffer-lighting'||Object.values(r.samples||{}).some(s=>['normalBuffer','roughnessBuffer','surfaceUvBuffer'].includes(s.kind))))throw fail('undeclared GBuffer');return;}
  const split=same(declaration.layout,standardHalfUv),layout=split?standardHalfUv:standardHalf,planeCount=split?4:3;
  if(m.plan.schemaVersion!==lightingPlanSchema(m)||m.plan.geometry!=='deferred-surface-v1'||!g||g.id!==declaration.id
    ||typeof g.id!=='string'||!/^[a-zA-Z0-9_-]{1,48}$/.test(g.id)
    ||!same(declaration.layout,layout)||!same(g.layout,layout)
    ||g.layoutCanonicalJson!==JSON.stringify(layout)||g.layoutSha256!==await sha('gbuffer-layout-v'+layout.schemaVersion+'\n'+g.layoutCanonicalJson)
    ||declaration.guidesResource!=='gbuffer-guides-'+g.id||g.guidesResourceId!==declaration.guidesResource)throw fail('declaration/layout');
  if(split){
    if(g.rasterAbi!==splitGBufferRasterAbi||declaration.surfaceUvResource!=='gbuffer-surface-uv-'+g.id
      ||g.surfaceUvResourceId!==declaration.surfaceUvResource)throw fail('split raster declaration');
    validateRasterArtifact(g.defaultSurfaceUvArtifact,false,true,true);validateGBufferLightingArtifact(g.surfaceUvArtifact,4);
    if(g.defaultSurfaceUvArtifact.bindings.some(b=>b.group===2&&b.binding!==0)
      ||g.defaultSurfaceUvArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-uv-raster-v1:'+g.defaultArtifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)
      ||g.surfaceUvArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-surface-uv-v1:'+g.layoutSha256+':engine-gbuffer-lighting-compute-v1')throw fail('UV source ABI');
  }else if(g.rasterAbi!==undefined||declaration.surfaceUvResource!==undefined||g.surfaceUvResourceId!==undefined
    ||g.defaultSurfaceUvArtifact!==undefined||g.surfaceUvArtifact!==undefined)throw fail('undeclared UV raster');
  validateRasterArtifact(g.vertexArtifact,true);validateRasterArtifact(g.defaultArtifact,false,split);
  if(g.defaultArtifact.bindings.some(b=>b.group===2&&b.binding!==0))throw fail('default material binding');
  validateGBufferLightingArtifact(g.guidesArtifact,planeCount);
  if(g.vertexArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-vertex-v1:'+g.layoutSha256
    ||!g.defaultArtifact.sourceBindingAbi.startsWith('engine-webgpu-gbuffer-raster-v1:'+g.layoutSha256+':')
    ||g.guidesArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-guides-v1:'+g.layoutSha256+':engine-gbuffer-lighting-compute-v1')throw fail('source ABI');
  for(const a of m.materialPrograms||[]){
    validateRasterArtifact(a.artifact,false,split);
    if(a.fields.length||!a.artifact.sourceBindingAbi.startsWith('engine-webgpu-gbuffer-raster-v1:'+g.layoutSha256+':')
      ||a.artifact.bindings.some(b=>b.group===2&&b.binding>0&&b.binding>a.textures.length))throw fail('material resource binding');
    if(split){validateRasterArtifact(a.surfaceUvArtifact,false,true,true);
      if(a.surfaceUvArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-uv-raster-v1:'+a.artifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)
        ||a.surfaceUvArtifact.bindings.some(b=>b.group===2&&b.binding>0&&b.binding>a.textures.length))throw fail('UV material binding');
    }else if(a.surfaceUvArtifact!==undefined)throw fail('undeclared UV material');
  }
  const forbidden=new Set(['gbuffer-'+g.id,g.guidesResourceId,...(split?[g.surfaceUvResourceId]:[])]);
  if(m.plan.buffers?.some(b=>forbidden.has(b.resource))||m.plan.histories?.some(h=>forbidden.has(h.resource)))throw fail('reserved resources');
  if(m.plan.passes.some(r=>forbidden.has(r.output)||forbidden.has(r.computePair?.secondResource)))throw fail('reserved writer');
  const pre=new Set(m.geometryPrepassIds);
  if(!m.plan.passes.some(r=>r.kind==='gbuffer-lighting'))throw fail('explicit lighting required');
  if(m.plan.histories?.some(h=>h.source==='extracted'))throw fail('explicit lighting color required');
  for(const r of m.plan.passes){
    const a=m.passes.find(a=>a.id===r.id);
    if([r.input,r.auxiliaryInput,...Object.values(r.samples||{}).map(s=>s.resource)].includes('extracted'))throw fail('explicit lighting color required');
    if(r.kind==='gbuffer-lighting'){
      if(r.input!=='gbuffer-'+g.id||a.gbufferId!==g.id||r.outputSpace!=='LinearColor'
        ||r.auxiliaryInput!==null||r.updateMode==='WhenInputsChange'||a.kernelAbi!=='engine-gbuffer-lighting-compute-v1'
        ||a.resourceLayout!==undefined||a.samples.length||Object.keys(r.samples||{}).length||a.viewUniformFloatCount!==44
        ||a.requiresDepth!==true||a.artifact?.outputChannels!==4||a.motionTableBinding!==undefined
        ||r.computePair!=null||r.program?.computePairOutputs!=null
        ||r.program?.stage!=='compute')throw fail('lighting declaration');
      const sceneLights=validateLightingPass(m,r,a);
      const uniforms=r.program.nodes.filter(n=>n.operation==='Uniform').sort((a,b)=>a.name<b.name?-1:a.name>b.name?1:0)
        .map((n,i)=>({name:n.name,offset:i*4,count:counts[n.type]}));
      if(uniforms.length>16||uniforms.some(u=>!u.count)||!same(uniforms,a.uniforms)||a.uniformFloatCount!==uniforms.reduce((sum,u)=>sum+u.count,0))throw fail('lighting uniforms');
      validateGBufferLightingArtifact(a.artifact,planeCount,sceneLights,m.shadowBindings?.find(s=>s.passId===r.id)?.uniformByteCount||0,cubeBindingsForPass(m,r.id));
      if(a.artifact.sourceBindingAbi!==cubeLightingSourceAbi(g.layoutSha256,r.program)
        ||uniforms.length&&!a.artifact.bindings.some(b=>b.group===2&&b.binding===0))throw fail('lighting source ABI');
    }
    for(const s of Object.values(r.samples||{}))if(['normalBuffer','roughnessBuffer','surfaceUvBuffer'].includes(s.kind)){
      if(s.resource!==(s.kind==='surfaceUvBuffer'?split&&g.surfaceUvResourceId:g.guidesResourceId)||s.filter!=='Nearest'||s.address!=='Clamp'
        ||s.semantic!==(s.kind==='normalBuffer'?'WorldNormal':'None')||pre.has(r.id)||r.updateMode==='WhenInputsChange')throw fail('surface dependency');
    }
  }
}

export function checkGBufferLimits(m,device) {
  if(!m.gbuffer)return;
  // RGBA16F costs eight bytes per sample, then R32Uint costs four; no UV precision is reduced.
  if((device.limits.maxColorAttachments??8)<4||(device.limits.maxColorAttachmentBytesPerSample??32)<28
    ||device.limits.maxUniformBufferBindingSize<320)throw fail('device limits');
  if(hasGBufferSurfaceUv(m)&&((device.limits.maxBindGroups??4)<4||(device.limits.maxSampledTexturesPerShaderStage??16)<6))throw fail('split raster device limits');
}

async function artifactModule(owner,a,label) {
  if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(a.wgsl))throw fail('artifact path');
  const response=await fetch(new URL(a.wgsl,owner.url));if(!response.ok)throw fail('artifact fetch');
  const bytes=await response.arrayBuffer();
  const digest=[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
  if(digest!==a.wgslSha256)throw fail('artifact hash');
  return owner.module(new TextDecoder().decode(bytes),label);
}
export async function lightingPipeline(owner,a,label) {
  const module=await artifactModule(owner,a,label),device=owner.device;
  const layouts=[0,1,2].map(group=>device.createBindGroupLayout({entries:a.bindings.filter(b=>b.group===group).map(b=>({
    binding:b.binding,visibility:GPUShaderStage.COMPUTE,...(b.kind==='sampled-texture'?{texture:{sampleType:b.group===0&&b.binding===3?'uint':'unfilterable-float',viewDimension:b.group===2?'2d-array':'2d'}}
      :{buffer:{type:b.kind==='storage-buffer'?'storage':'uniform',minBindingSize:b.minBindingSize||0}})}))}));
  return device.createComputePipelineAsync({label,layout:device.createPipelineLayout({bindGroupLayouts:layouts}),compute:{module,entryPoint:a.entryPoint}});
}
export async function prepareGBuffer(owner) {
  const m=owner.manifest.gbuffer;if(!m)return;
  const device=owner.device,g=owner.gbuffer={metadata:m},w=owner.width,h=owner.height;
  g.planes=standardHalf.attachments.map(a=>owner.own(device.createTexture({label:'gbuffer-'+m.id+'-'+a.id,size:[w,h],format:'rgba16float',
    usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING}),w*h*8));
  if(hasGBufferSurfaceUv(owner.manifest)){
    g.surfaceUv=owner.own(device.createTexture({label:'gbuffer-'+m.id+'-surface-uv',size:[w,h],format:'rg32float',
      usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING}),w*h*8);
    g.surfaceUvDepth=owner.own(device.createTexture({label:'gbuffer-'+m.id+'-surface-uv-depth',size:[w,h],format:'depth24plus',usage:GPUTextureUsage.RENDER_ATTACHMENT}),w*h*4);
    g.surfaceUvReader=await lightingPipeline(owner,m.surfaceUvArtifact,'gbuffer-surface-uv');
  }
  g.view=owner.buffer('gbuffer-view',176,GPUBufferUsage.UNIFORM);
  g.extent=owner.buffer('gbuffer-extent',16,GPUBufferUsage.UNIFORM,new Uint32Array([w,h,0,0]));
  g.defaultUniform=owner.buffer('gbuffer-default-uniform',320,GPUBufferUsage.UNIFORM);
  g.guideUniform=owner.buffer('gbuffer-guides-uniform',320,GPUBufferUsage.UNIFORM);
  g.vertex=await artifactModule(owner,m.vertexArtifact,'gbuffer-vertex');
  g.guides=await lightingPipeline(owner,m.guidesArtifact,'gbuffer-guides');
  g.default=await prepareGBufferMaterial(owner,{id:'gbuffer-default',artifact:m.defaultArtifact,surfaceUvArtifact:m.defaultSurfaceUvArtifact,textures:[],fields:[]});
}
export async function prepareGBufferMaterial(owner,metadata,uv=false) {
  const a=uv?metadata.surfaceUvArtifact:metadata.artifact,device=owner.device,label=metadata.id+(uv?'-surface-uv':''),module=await artifactModule(owner,a,label),bindings=a.bindings.filter(b=>b.group===2);
  const layout=device.createBindGroupLayout({entries:bindings.map(b=>({binding:b.binding,visibility:GPUShaderStage.FRAGMENT,
    ...(b.kind==='sampled-texture'?{texture:{sampleType:'float'}}:{buffer:{type:'uniform',minBindingSize:b.minBindingSize||0}})}))});
  const identityLayout=uv?device.createBindGroupLayout({entries:[{binding:0,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:'uint'}}]}):null;
  const layouts=[owner.host.forward.getBindGroupLayout(0),owner.host.forward.getBindGroupLayout(1),layout];if(identityLayout)layouts.push(identityLayout);
  const pipeline=await device.createRenderPipelineAsync({label,layout:device.createPipelineLayout({bindGroupLayouts:layouts}),
    vertex:{...owner.host.forwardVertex,module:owner.gbuffer.vertex,entryPoint:owner.manifest.gbuffer.vertexArtifact.entryPoint},
    fragment:{module,entryPoint:a.entryPoint,targets:uv?[{format:'rg32float'}]:[...standardHalf.attachments.map(()=>({format:'rgba16float'})),{format:'r32uint'}]},
    primitive:{topology:'triangle-list',cullMode:'none'},depthStencil:{format:'depth24plus',depthWriteEnabled:true,depthCompare:'less'}});
  const product={metadata,pipeline,layout,bindings,identityLayout};
  if(!uv&&metadata.surfaceUvArtifact)product.surfaceUv=await prepareGBufferMaterial(owner,metadata,true);
  return product;
}
export async function prepareGBufferLighting(owner,pass) {
  pass.pipeline=await lightingPipeline(owner,pass.metadata.artifact,pass.recipe.id);
  pass.values=owner.buffer(pass.recipe.id+'-gbuffer-uniforms',320,GPUBufferUsage.UNIFORM);
  pass.cubeBindings=cubeBindingsForPass(owner.manifest,pass.recipe.id);
}
function lightingGroups(owner,pipeline,artifact,output,values,context=null,lighting=null,shadow=null,cubes=[]) {
  const g=context?.surface||owner.gbuffer,depth=context?.copiedDepth||owner.depth,ids=context?.ids||owner.host.ids;
  const group=index=>owner.device.createBindGroup({layout:pipeline.getBindGroupLayout(index),entries:artifact.bindings.filter(b=>b.group===index).map(b=>({binding:b.binding,resource:
    index===2?(b.binding>=1&&b.binding<=4?owner.cubes.get(cubes.find(c=>c.binding===b.binding).resource).view:b.binding===8?shadowView(owner,shadow.metadata.resource):{buffer:b.binding===7?shadow.uniform:b.binding===6?lighting:values}):b.binding===0?{buffer:owner.current(output)}:b.binding===1?{buffer:g.view}:b.binding===2?depth.createView()
      :b.binding===3?ids.createView():b.binding===31?{buffer:g.extent}:b.binding===7?g.surfaceUv.createView():g.planes[b.binding-4].createView()}))});
  return [group(0),group(1),group(2)];
}
export function encodeGBufferLighting(owner,encoder,pass,measure) {
  const values=new Float32Array(80);for(const u of pass.metadata.uniforms)values.set(pass.uniforms[u.name],u.offset);
  for(const b of pass.cubeBindings){const asset=owner.cubes.get(b.resource);values.set([asset.mipCount,asset.size,0,0],(16+b.binding-1)*4);}
  owner.device.queue.writeBuffer(pass.values,0,values);
  dispatch(owner,encoder,pass.pipeline,pass.metadata.artifact,pass.recipe.output,pass.values,pass.recipe.id,measure,
    pass.metadata.layerId?owner.layers.get(pass.metadata.layerId):null,owner.lightingBindings.get(pass.recipe.id),owner.shadowBindings.get(pass.recipe.id),pass.cubeBindings);
}
export function dispatch(owner,encoder,pipeline,artifact,output,values,label,measure,context=null,lighting=null,shadow=null,cubes=[]) {
  const groups=lightingGroups(owner,pipeline,artifact,output,values,context,lighting,shadow,cubes),pass=encoder.beginComputePass({label,...owner.host.timestamps(measure)});
  pass.setPipeline(pipeline);groups.forEach((g,i)=>pass.setBindGroup(i,g));pass.dispatchWorkgroups(Math.ceil(owner.width/8),Math.ceil(owner.height/8));pass.end();
}
export function encodeGBufferGuides(owner,encoder,measure) {
  const g=owner.gbuffer;if(!g)return;
  owner.device.queue.writeBuffer(g.view,0,owner.view);
  dispatch(owner,encoder,g.guides,g.metadata.guidesArtifact,g.metadata.guidesResourceId,g.guideUniform,'gbuffer-guides',measure);
  if(g.surfaceUv)dispatch(owner,encoder,g.surfaceUvReader,g.metadata.surfaceUvArtifact,g.metadata.surfaceUvResourceId,g.guideUniform,'gbuffer-surface-uv',measure);
}
export function gbufferDefaultGroup(owner,uv=false,surface=owner.gbuffer) {
  const p=uv?surface.default.surfaceUv:surface.default;
  return owner.device.createBindGroup({layout:p.layout,entries:p.bindings.map(b=>{
    if(b.binding!==0)throw fail('default material binding');return {binding:0,resource:{buffer:surface.defaultUniform}};
  })});
}
export function gbufferSurfaceUvIdentityGroup(owner,program,ids=owner.host.ids){
  return owner.device.createBindGroup({layout:program.identityLayout,entries:[{binding:0,resource:ids.createView()}]});
}
