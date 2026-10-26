import {shadowKinds,shadowView} from './webgpu-shadows.mjs';
// The first common deferred profile shares the C# StandardHalf and lighting contracts.
import {validateLightingPass,lightingPlanSchema} from './webgpu-lighting.mjs';
import {cubeBindingsForPass,cubeLightingSourceAbi} from './webgpu-cubes.mjs';
const fail = detail => new Error('WEBGPU_GBUFFER_ABI' + (detail ? ': ' + detail : ''));
const same = (a,b) => JSON.stringify(a)===JSON.stringify(b);
const sha = async value => [...new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(value)))].map(x=>x.toString(16).padStart(2,'0')).join('');
const counts = {Float:1,Float2:2,Float3:3,Float4:4};
const textureView=(owner,texture)=>owner.framePreparationCache?owner.framePreparationCache.textureView(texture):texture.createView();
const bindLayout=(owner,pipeline,index)=>owner.framePreparationCache?owner.framePreparationCache.layout(pipeline,index):pipeline.getBindGroupLayout(index);
const bindGroup=(owner,layout,entries)=>owner.framePreparationCache?owner.framePreparationCache.bindGroup(owner.device,layout,entries):owner.device.createBindGroup({layout,entries});
const standardHalf = {
  schemaVersion:2,id:'surface-standard-half',attachments:[
    {id:'base-metal',format:'RGBA16_SFLOAT',channels:['BaseColorR','BaseColorG','BaseColorB','Metallic'],clear:[0,0,0,0]},
    {id:'normal-rough',format:'RGBA16_SFLOAT',channels:['NormalX','NormalY','NormalZ','Roughness'],clear:[0,0,0,0]},
    {id:'emission-coverage',format:'RGBA16_SFLOAT',channels:['EmissionR','EmissionG','EmissionB','Coverage'],clear:[0,0,0,0]}],
  objectIdLocation:3,objectIdFormat:'R32_UINT',objectIdClear:0,depthMeaning:'device-depth-zero-to-one',depthClear:1
};
const standardHalfUv = {...standardHalf,schemaVersion:3,id:'surface-standard-half-uv',attachments:[...standardHalf.attachments,
  {id:'surface-uv',format:'RG32_SFLOAT',channels:['SurfaceUvX','SurfaceUvY','Zero','Zero'],clear:[0,0,0,0]}],objectIdLocation:4};
const standardHalfUvDeformation={...standardHalfUv,schemaVersion:4,id:'surface-standard-half-uv-deformation',attachments:[...standardHalfUv.attachments,
  {id:'deformation',format:'RGBA32_SFLOAT',channels:['PreviousWorldX','PreviousWorldY','PreviousWorldZ','DeformationValid'],clear:[0,0,0,0]}],objectIdLocation:5};
export const hasGBufferDeformation=m=>!!m.gbuffer?.deformationResourceId;
export const splitGBufferRasterAbi='engine-webgpu-gbuffer-split-raster-v1';
export const auxiliaryGBufferRasterAbi='engine-webgpu-gbuffer-auxiliary-layout-v1';
export function hasGBufferSurfaceUv(m){return !!m.gbuffer?.surfaceUvResourceId;}
/** Keep owned formats/precision; select only a published, validated device path. */
export function gbufferRasterMode(metadata,device){
  const deformation=!!metadata.deformationResourceId,uv=!!metadata.surfaceUvResourceId;
  if(uv&&metadata.defaultFullArtifact&&(device.limits.maxColorAttachments??8)>=(deformation?6:5)
    &&(device.limits.maxColorAttachmentBytesPerSample??32)>=(deformation?52:36))return 'full';
  if(!uv)return 'base';
  return metadata.rasterAbi===auxiliaryGBufferRasterAbi?'auxiliary':'split';
}

/** Slang may reorder WGSL locations. Byte offsets belong to our unchanged Scene ABI. */
export function gbufferVertexBuffers(metadata,fallback){
  const attributes=metadata.vertexArtifact?.vertexAttributes,deformation=!!metadata.deformationResourceId;
  if(attributes===undefined&&!deformation)return fallback;
  const fields={position:[0,0,'float32x3'],normal:[0,12,'float32x3'],uv:[0,24,'float32x2'],
    m0:[1,0,'float32x4'],m1:[1,16,'float32x4'],m2:[1,32,'float32x4'],m3:[1,48,'float32x4'],
    n0:[1,64,'float32x4'],n1:[1,80,'float32x4'],n2:[1,96,'float32x4'],color:[1,112,'float32x4'],material:[1,128,'float32x4'],objectId:[1,144,'uint32']};
  if(deformation)fields.previousWorld=[2,0,'float32x4'];
  if(!Array.isArray(attributes)||attributes.length!==Object.keys(fields).length)throw fail('vertex stream ABI');
  const buffers=[{arrayStride:32,attributes:[]},{arrayStride:160,stepMode:'instance',attributes:[]},...(deformation?[{arrayStride:16,attributes:[]}]:[])],names=new Set(),locations=new Set();
  for(const a of attributes){const name=a.name?.replace(/_\d+$/,''),field=fields[name];
    if(!field||names.has(name)||a.format!==field[2]||!Number.isInteger(a.location)||a.location<0||a.location>=16||locations.has(a.location))throw fail('vertex stream ABI');
    names.add(name);locations.add(a.location);buffers[field[0]].attributes.push({shaderLocation:a.location,offset:field[1],format:field[2]});
  }
  return buffers;
}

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
function validateRasterArtifact(a,vertex=false,split=false,uv=false,deformation=false,shadowBytes=0,auxiliary=false,fullPlanes=0) {
  validateArtifact(a,vertex?'vertex':'fragment',vertex?'commonMaterialVertexMain':auxiliary?'fragmentGBufferAuxiliaryMain':deformation?'fragmentGBufferDeformationMain':uv?'fragmentGBufferUvMain':split?'fragmentGBufferBaseMain':'fragmentGBufferMain');
  const outputs=fullPlanes?[...Array.from({length:fullPlanes},(_,location)=>({location,format:'float32x4'})),{location:fullPlanes,format:'uint32'}]
    :auxiliary?[{location:0,format:'float32x2'},{location:1,format:'float32x4'}]:deformation?[{location:0,format:'float32x4'}]:uv?[{location:0,format:'float32x2'}]:[
    {location:0,format:'float32x4'},{location:1,format:'float32x4'},{location:2,format:'float32x4'},{location:3,format:'uint32'}];
  if(!vertex&&!same(a.fragmentOutputs.map(o=>({location:o.location,format:o.format})).sort((a,b)=>a.location-b.location),outputs))throw fail('MRT');
  for(const b of a.bindings){
    const valid=b.group===0&&b.binding===0&&b.kind==='uniform-buffer'&&b.minBindingSize===208
      ||b.group===1&&(b.binding===0&&b.kind==='sampled-texture'||b.binding===1&&b.kind==='sampler')
      ||!vertex&&b.group===2&&(b.binding===0&&b.kind==='uniform-buffer'&&[320,384].includes(b.minBindingSize)||b.binding>=1&&b.binding<=4&&b.kind==='sampled-texture'||b.binding>=12&&b.binding<=15&&b.kind==='read-only-storage-buffer'
        ||shadowBytes&&b.binding===7&&b.kind==='uniform-buffer'&&b.minBindingSize===shadowBytes||shadowBytes&&b.binding===8&&b.kind==='sampled-texture'&&b.wgslType==='texture_2d_array<f32>')
      ||(uv||deformation||auxiliary)&&b.group===3&&b.binding===0&&b.kind==='sampled-texture'&&b.wgslType==='texture_2d<u32>';
    if(!valid)throw fail('raster binding');
  }
  if((uv||deformation||auxiliary)&&!a.bindings.some(b=>b.group===3&&b.binding===0))throw fail('UV identity binding');
}

/** Verify exact owned declarations, rather than accepting rehashed layout metadata. */
export async function validateGBufferMetadata(m) {
  const declaration=m.plan.gbuffer,g=m.gbuffer;
  if(!declaration){if(g!==undefined||m.plan.geometry!=='forward-v1'||m.plan.schemaVersion===4
    ||m.plan.passes.some(r=>r.kind==='gbuffer-lighting'||Object.values(r.samples||{}).some(s=>['normalBuffer','roughnessBuffer','surfaceUvBuffer'].includes(s.kind))))throw fail('undeclared GBuffer');return;}
  const deformation=same(declaration.layout,standardHalfUvDeformation),split=deformation||same(declaration.layout,standardHalfUv),layout=deformation?standardHalfUvDeformation:split?standardHalfUv:standardHalf,planeCount=layout.attachments.length;
  const auxiliary=deformation&&g?.rasterAbi===auxiliaryGBufferRasterAbi;
  if(m.plan.schemaVersion!==lightingPlanSchema(m)||m.plan.geometry!=='deferred-surface-v1'||!g||g.id!==declaration.id
    ||typeof g.id!=='string'||!/^[a-zA-Z0-9_-]{1,48}$/.test(g.id)
    ||!same(declaration.layout,layout)||!same(g.layout,layout)
    ||g.layoutCanonicalJson!==JSON.stringify(layout)||g.layoutSha256!==await sha('gbuffer-layout-v'+layout.schemaVersion+'\n'+g.layoutCanonicalJson)
    ||declaration.guidesResource!=='gbuffer-guides-'+g.id||g.guidesResourceId!==declaration.guidesResource)throw fail('declaration/layout');
  if(split){
    if(g.rasterAbi!==(auxiliary?auxiliaryGBufferRasterAbi:splitGBufferRasterAbi)||declaration.surfaceUvResource!=='gbuffer-surface-uv-'+g.id
      ||g.surfaceUvResourceId!==declaration.surfaceUvResource)throw fail('split raster declaration');
    validateGBufferLightingArtifact(g.surfaceUvArtifact,planeCount);
    if(!auxiliary){validateRasterArtifact(g.defaultSurfaceUvArtifact,false,true,true);
      if(g.defaultSurfaceUvArtifact.bindings.some(b=>b.group===2&&b.binding!==0)
        ||g.defaultSurfaceUvArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-uv-raster-v1:'+g.defaultArtifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length))throw fail('UV source ABI');
    }else if(g.defaultSurfaceUvArtifact!==undefined||g.defaultDeformationArtifact!==undefined)throw fail('mixed auxiliary raster');
    if(g.surfaceUvArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-surface-uv-v1:'+g.layoutSha256+':engine-gbuffer-lighting-compute-v1')throw fail('UV source ABI');
  }else if(g.rasterAbi!==undefined||declaration.surfaceUvResource!==undefined||g.surfaceUvResourceId!==undefined
    ||g.defaultSurfaceUvArtifact!==undefined||g.surfaceUvArtifact!==undefined)throw fail('undeclared UV raster');
  if(deformation){
    if(g.deformationResourceId!=='gbuffer-deformation-'+g.id||declaration.deformationResource!==g.deformationResourceId)throw fail('deformation declaration');
    const raster=auxiliary?g.defaultAuxiliaryArtifact:g.defaultDeformationArtifact;
    validateRasterArtifact(raster,false,true,false,!auxiliary,0,auxiliary);validateGBufferLightingArtifact(g.deformationArtifact,planeCount);
    if(raster.sourceBindingAbi!==(auxiliary?'engine-webgpu-gbuffer-auxiliary-raster-v1:':'engine-webgpu-gbuffer-deformation-raster-v1:')+g.defaultArtifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)
      ||auxiliary&&raster.bindings.some(b=>b.group===2&&b.binding!==0)
      ||g.deformationArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-deformation-v1:'+g.layoutSha256+':engine-gbuffer-lighting-compute-v1')throw fail('deformation source ABI');
  }else if(g.deformationResourceId!==undefined||g.deformationArtifact!==undefined||g.defaultDeformationArtifact!==undefined||declaration.deformationResource!==undefined)throw fail('undeclared deformation');
  if(!auxiliary&&g.defaultAuxiliaryArtifact!==undefined)throw fail('undeclared auxiliary raster');
  if(g.defaultFullArtifact!==undefined){if(!split)throw fail('undeclared full raster');validateRasterArtifact(g.defaultFullArtifact,false,false,false,false,0,false,planeCount);
    if(g.defaultFullArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-full-raster-v1:'+g.defaultArtifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)
      ||g.defaultFullArtifact.bindings.some(b=>b.group===2&&b.binding!==0))throw fail('full source ABI');}
  validateRasterArtifact(g.vertexArtifact,true);gbufferVertexBuffers(g);validateRasterArtifact(g.defaultArtifact,false,split);
  if(g.defaultArtifact.bindings.some(b=>b.group===2&&b.binding!==0))throw fail('default material binding');
  validateGBufferLightingArtifact(g.guidesArtifact,planeCount);
  const grass=m.plan.materialPrograms?.some(p=>p.fragment.entryPoint.startsWith('engineMasked_shadowCaster_gpuGrass_'));
  if(g.vertexArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-vertex-v1:'+g.layoutSha256+(grass?':gpu-grass-v1':'')
    ||!g.defaultArtifact.sourceBindingAbi.startsWith('engine-webgpu-gbuffer-raster-v1:'+g.layoutSha256+':')
    ||g.guidesArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-guides-v1:'+g.layoutSha256+':engine-gbuffer-lighting-compute-v1')throw fail('source ABI');
  for(const a of m.materialPrograms||[]){
    if(m.plan.passes.some(p=>p.kind==='sorted-alpha-layer'&&p.id===a.id))continue;
    const invalidMaterialBinding=b=>b.group===2&&(b.binding>=1&&b.binding<=4&&b.binding>a.textures.length||b.binding>=12&&b.binding>=12+a.fields.length);
    validateRasterArtifact(a.artifact,false,split,false,false,a.shadowUniformByteCount||0);
    const fragment=m.plan.materialPrograms?.find(p=>p.id===a.id)?.fragment;
    if(a.maskedShadowArtifact){const q=a.maskedShadowArtifact;
      if(!fragment?.entryPoint?.startsWith('engineMasked_')||q.sourceBindingAbi!=='engine-webgpu-masked-shadow-v1:'+g.layoutSha256+':'+a.fragmentSha256
        ||q.stage!=='fragment'||q.entryPoint!=='maskedShadowDepthMain'||q.bindings.some(b=>b.group===2&&![0,1,2,3,4].includes(b.binding))
        ||q.fragmentOutputs.length!==1||q.fragmentOutputs[0].location!==0||q.fragmentOutputs[0].format!=='float32')throw fail('masked shadow contract');
    }
    if(!a.artifact.sourceBindingAbi.startsWith('engine-webgpu-gbuffer-raster-v1:'+g.layoutSha256+':')
      ||a.artifact.bindings.some(invalidMaterialBinding))throw fail('material resource binding');
    if(split&&!auxiliary){validateRasterArtifact(a.surfaceUvArtifact,false,true,true,false,a.shadowUniformByteCount||0);
      if(a.surfaceUvArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-uv-raster-v1:'+a.artifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)
        ||a.surfaceUvArtifact.bindings.some(invalidMaterialBinding))throw fail('UV material binding');
    }else if(a.surfaceUvArtifact!==undefined)throw fail('undeclared UV material');
    if(deformation&&!auxiliary){validateRasterArtifact(a.deformationArtifact,false,true,false,true,a.shadowUniformByteCount||0);if(a.deformationArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-deformation-raster-v1:'+a.artifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)||a.deformationArtifact.bindings.some(invalidMaterialBinding))throw fail('deformation material source ABI');}else if(a.deformationArtifact!==undefined)throw fail('undeclared deformation material');
    if(auxiliary){validateRasterArtifact(a.auxiliaryArtifact,false,true,false,false,a.shadowUniformByteCount||0,true);
      if(a.auxiliaryArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-auxiliary-raster-v1:'+a.artifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)||a.auxiliaryArtifact.bindings.some(invalidMaterialBinding))throw fail('auxiliary material source ABI');
    }else if(a.auxiliaryArtifact!==undefined)throw fail('undeclared auxiliary material');
    if(!!a.fullArtifact!==!!g.defaultFullArtifact)throw fail('incomplete full material');
    if(a.fullArtifact){validateRasterArtifact(a.fullArtifact,false,false,false,false,a.shadowUniformByteCount||0,false,planeCount);
      if(a.fullArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-full-raster-v1:'+a.artifact.sourceBindingAbi.slice('engine-webgpu-gbuffer-raster-v1:'.length)||a.fullArtifact.bindings.some(invalidMaterialBinding))throw fail('full material source ABI');}
  }
  const forbidden=new Set(['gbuffer-'+g.id,g.guidesResourceId,...(split?[g.surfaceUvResourceId]:[]),...(deformation?[g.deformationResourceId]:[])]);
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
  if(hasGBufferDeformation(m)&&((device.limits.maxVertexAttributes??16)<14||(device.limits.maxSampledTexturesPerShaderStage??16)<7))throw fail('deformation device limits');
  if(hasGBufferSurfaceUv(m)&&((device.limits.maxBindGroups??4)<4||(device.limits.maxSampledTexturesPerShaderStage??16)<6))throw fail('split raster device limits');
}

async function artifactModule(owner,a,label) {
  if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(a.wgsl))throw fail('artifact path');
  const response=await owner.preparation.fetchBytes(new URL(a.wgsl,owner.url));if(!response.ok)throw fail('artifact fetch');
  const bytes=response.bytes;
  const digest=[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
  if(digest!==a.wgslSha256)throw fail('artifact hash');
  return owner.module(new TextDecoder().decode(bytes),label);
}
export async function lightingPipeline(owner,a,label) {
  const module=await artifactModule(owner,a,label),preparation=owner.preparation;
  const layouts=[0,1,2].map(group=>preparation.groupLayout({entries:a.bindings.filter(b=>b.group===group).map(b=>({
    binding:b.binding,visibility:GPUShaderStage.COMPUTE,...(b.kind==='sampled-texture'?{texture:{sampleType:b.group===0&&b.binding===3?'uint':'unfilterable-float',viewDimension:b.group===2?'2d-array':'2d'}}
      :{buffer:{type:b.kind==='storage-buffer'?'storage':'uniform',minBindingSize:b.minBindingSize||0}})}))}));
  return preparation.computePipeline({label,layout:preparation.pipelineLayout({bindGroupLayouts:layouts}),compute:{module,entryPoint:a.entryPoint}});
}
export async function prepareGBuffer(owner) {
  const m=owner.manifest.gbuffer;if(!m)return;
  const device=owner.device,g=owner.gbuffer={metadata:m,rasterMode:gbufferRasterMode(m,owner.device)},w=owner.width,h=owner.height;
  g.planes=standardHalf.attachments.map(a=>owner.own(device.createTexture({label:'gbuffer-'+m.id+'-'+a.id,size:[w,h],format:'rgba16float',
    usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING|(owner.host.options?.reuseLayerRaster===true?GPUTextureUsage.COPY_SRC:0)}),w*h*8));
  if(hasGBufferSurfaceUv(owner.manifest)){
    g.surfaceUv=owner.own(device.createTexture({label:'gbuffer-'+m.id+'-surface-uv',size:[w,h],format:'rg32float',
      usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING}),w*h*8);
    if(g.rasterMode!=='full')g.surfaceUvDepth=owner.own(device.createTexture({label:'gbuffer-'+m.id+'-surface-uv-depth',size:[w,h],format:'depth24plus',usage:GPUTextureUsage.RENDER_ATTACHMENT}),w*h*4);
  }
  g.view=owner.buffer('gbuffer-view',176,GPUBufferUsage.UNIFORM);
  g.extent=owner.buffer('gbuffer-extent',16,GPUBufferUsage.UNIFORM,new Uint32Array([w,h,0,0]));
  g.defaultUniform=owner.buffer('gbuffer-default-uniform',320,GPUBufferUsage.UNIFORM);
  g.guideUniform=owner.buffer('gbuffer-guides-uniform',320,GPUBufferUsage.UNIFORM);
  if(hasGBufferDeformation(owner.manifest)){g.deformation=owner.own(device.createTexture({label:'gbuffer-'+m.id+'-deformation',size:[w,h],format:'rgba32float',usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING}),w*h*16);if(g.rasterMode==='split')g.deformationDepth=owner.own(device.createTexture({label:'gbuffer-'+m.id+'-deformation-depth',size:[w,h],format:'depth24plus',usage:GPUTextureUsage.RENDER_ATTACHMENT}),w*h*4);}
  const jobs=[['vertex',()=>artifactModule(owner,m.vertexArtifact,'gbuffer-vertex')]];
  // Raw raster attachments remain available to Motion and typed samples. Numeric readers only serve declared outputs.
  if(owner.resources.has(m.guidesResourceId))jobs.push(['guides',()=>lightingPipeline(owner,m.guidesArtifact,'gbuffer-guides')]);
  if(g.surfaceUv&&owner.resources.has(m.surfaceUvResourceId))jobs.push(['surfaceUvReader',()=>lightingPipeline(owner,m.surfaceUvArtifact,'gbuffer-surface-uv')]);
  if(g.deformation&&owner.resources.has(m.deformationResourceId))jobs.push(['deformationReader',()=>lightingPipeline(owner,m.deformationArtifact,'gbuffer-deformation')]);
  await owner.preparation.map(jobs,async([name,operation])=>{g[name]=await operation();});
  g.default=await prepareGBufferMaterial(owner,{id:'gbuffer-default',artifact:m.defaultArtifact,surfaceUvArtifact:m.defaultSurfaceUvArtifact,deformationArtifact:m.defaultDeformationArtifact,auxiliaryArtifact:m.defaultAuxiliaryArtifact,fullArtifact:m.defaultFullArtifact,textures:[],fields:[]});
}
export async function prepareGBufferMaterial(owner,metadata,uv=false,surface=owner.gbuffer,deformation=false) {
  const jobs=[()=>prepareGBufferMaterialProduct(owner,metadata,uv,surface,deformation)];
  if(surface.rasterMode!=='full'&&!uv&&!deformation&&(metadata.surfaceUvArtifact||metadata.auxiliaryArtifact))jobs.push(()=>prepareGBufferMaterialProduct(owner,metadata,true,surface,false));
  if(surface.rasterMode!=='full'&&!uv&&!deformation&&metadata.deformationArtifact)jobs.push(()=>prepareGBufferMaterialProduct(owner,metadata,false,surface,true));
  const [product,...variants]=await owner.preparation.map(jobs,operation=>operation());
  if(variants.length&&(metadata.surfaceUvArtifact||metadata.auxiliaryArtifact))product.surfaceUv=variants.shift();
  if(variants.length)product.deformation=variants.shift();return product;
}
async function prepareGBufferMaterialProduct(owner,metadata,uv,surface,deformation) {
  const full=surface.rasterMode==='full',auxiliary=surface.rasterMode==='auxiliary'&&uv;
  const a=full?metadata.fullArtifact:auxiliary?metadata.auxiliaryArtifact:deformation?metadata.deformationArtifact:uv?metadata.surfaceUvArtifact:metadata.artifact,device=owner.device,label=metadata.id+(full?'-full':auxiliary?'-auxiliary':deformation?'-deformation':uv?'-surface-uv':''),module=await artifactModule(owner,a,label),bindings=a.bindings.filter(b=>b.group===2);
  const preparation=owner.preparation,layout=preparation.groupLayout({entries:bindings.map(b=>({binding:b.binding,visibility:GPUShaderStage.FRAGMENT,
    ...(b.kind==='sampled-texture'?{texture:{sampleType:b.binding===8?'unfilterable-float':'float',viewDimension:b.binding===8?'2d-array':'2d'}}:{buffer:{type:b.kind==='uniform-buffer'?'uniform':'read-only-storage',minBindingSize:b.minBindingSize||0}})}))});
  const identityLayout=(uv||deformation)?preparation.groupLayout({entries:[{binding:0,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:'uint'}}]}):null;
  const layouts=[owner.host.sharedFrameLayout??owner.host.forward.getBindGroupLayout(0),owner.host.sharedMaterialLayout??owner.host.forward.getBindGroupLayout(1),layout];if(identityLayout)layouts.push(identityLayout);
  const pipeline=await preparation.renderPipeline({label,layout:preparation.pipelineLayout({bindGroupLayouts:layouts}),
    vertex:{...owner.host.forwardVertex,module:surface.vertex,entryPoint:surface.metadata.vertexArtifact.entryPoint,buffers:gbufferVertexBuffers(surface.metadata,owner.host.forwardVertex.buffers)},
    fragment:{module,entryPoint:a.entryPoint,targets:full?[...standardHalf.attachments.map(()=>({format:'rgba16float'})),{format:'rg32float'},...(surface.metadata.deformationResourceId?[{format:'rgba32float'}]:[]),{format:'r32uint'}]
      :auxiliary?[{format:'rg32float'},{format:'rgba32float'}]:deformation?[{format:'rgba32float'}]:uv?[{format:'rg32float'}]:[...standardHalf.attachments.map(()=>({format:'rgba16float'})),{format:'r32uint'}]},
    primitive:{topology:'triangle-list',cullMode:'none'},depthStencil:{format:'depth24plus',depthWriteEnabled:true,depthCompare:'less'}});
  return {metadata,pipeline,layout,bindings,identityLayout};
}
export async function prepareGBufferLighting(owner,pass) {
  pass.pipeline=await lightingPipeline(owner,pass.metadata.artifact,pass.recipe.id);
  pass.values=owner.buffer(pass.recipe.id+'-gbuffer-uniforms',320,GPUBufferUsage.UNIFORM);
  pass.cubeBindings=cubeBindingsForPass(owner.manifest,pass.recipe.id);
}
function lightingGroups(owner,pipeline,artifact,output,values,context=null,lighting=null,shadow=null,cubes=[]) {
  const g=context?.surface||owner.gbuffer,depth=context?.copiedDepth||owner.depth,ids=context?.ids||owner.host.ids;
  const group=index=>bindGroup(owner,bindLayout(owner,pipeline,index),artifact.bindings.filter(b=>b.group===index).map(b=>({binding:b.binding,resource:
    index===2?(b.binding>=1&&b.binding<=4?owner.cubes.get(cubes.find(c=>c.binding===b.binding).resource).view:b.binding===8?shadowView(owner,shadow.metadata.resource):{buffer:b.binding===7?shadow.uniform:b.binding===6?lighting:values}):b.binding===0?{buffer:owner.current(output)}:b.binding===1?{buffer:g.view}:b.binding===2?textureView(owner,depth)
      :b.binding===3?textureView(owner,ids):b.binding===31?{buffer:g.extent}:b.binding===8?textureView(owner,g.deformation):b.binding===7?textureView(owner,g.surfaceUv):textureView(owner,g.planes[b.binding-4])})));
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
  const groups=lightingGroups(owner,pipeline,artifact,output,values,context,lighting,shadow,cubes),category=context?'layer-lighting':['gbuffer-guides','gbuffer-surface-uv','gbuffer-deformation'].includes(label)?'guides':'lighting',pass=encoder.beginComputePass({label,...owner.host.timestamps(measure,label,category)});
  pass.setPipeline(pipeline);groups.forEach((g,i)=>pass.setBindGroup(i,g));pass.dispatchWorkgroups(Math.ceil(owner.width/8),Math.ceil(owner.height/8));pass.end();
}
export function encodeGBufferGuides(owner,encoder,measure) {
  const g=owner.gbuffer;if(!g)return;
  owner.device.queue.writeBuffer(g.view,0,owner.view);
  if(owner.resources.has(g.metadata.guidesResourceId))dispatch(owner,encoder,g.guides,g.metadata.guidesArtifact,g.metadata.guidesResourceId,g.guideUniform,'gbuffer-guides',measure);
  if(g.surfaceUv&&owner.resources.has(g.metadata.surfaceUvResourceId))dispatch(owner,encoder,g.surfaceUvReader,g.metadata.surfaceUvArtifact,g.metadata.surfaceUvResourceId,g.guideUniform,'gbuffer-surface-uv',measure);
  if(g.deformation&&owner.resources.has(g.metadata.deformationResourceId))dispatch(owner,encoder,g.deformationReader,g.metadata.deformationArtifact,g.metadata.deformationResourceId,g.guideUniform,'gbuffer-deformation',measure);
}
export function gbufferDefaultGroup(owner,uv=false,surface=owner.gbuffer,deformation=false) {
  const p=deformation?surface.default.deformation:uv?surface.default.surfaceUv:surface.default;
  return bindGroup(owner,p.layout,p.bindings.map(b=>{
    if(b.binding!==0)throw fail('default material binding');return {binding:0,resource:{buffer:surface.defaultUniform}};
  }));
}
export function gbufferSurfaceUvIdentityGroup(owner,program,ids=owner.host.ids){
  return bindGroup(owner,program.identityLayout,[{binding:0,resource:textureView(owner,ids)}]);
}

export function rawGBufferAttachment(owner,resource){
  const g=owner.gbuffer;if(!g)return null;
  const prefix='gbuffer-'+g.metadata.id+'-';if(!resource.startsWith(prefix))return null;
  const id=resource.slice(prefix.length),index=g.metadata.layout.attachments.findIndex(a=>a.id===id);if(index<0)return null;
  return {width:owner.width,height:owner.height,mipCount:1,channels:4,texture:index===3?g.surfaceUv:index===4?g.deformation:g.planes[index]};
}
export async function prepareSelectedGBuffer(owner,metadata,programs){
  const device=owner.device,w=owner.width,h=owner.height,texture=(id,format,size)=>owner.own(device.createTexture({label:'layer-'+metadata.id+'-'+id,size:[w,h],format,usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING|(owner.host.options?.reuseLayerRaster===true?GPUTextureUsage.COPY_DST:0)}),w*h*size);
  const surface={metadata,rasterMode:gbufferRasterMode(metadata,device),planes:standardHalf.attachments.map(a=>texture(a.id,'rgba16float',8)),view:owner.gbuffer.view,extent:owner.gbuffer.extent,defaultUniform:owner.gbuffer.defaultUniform,guideUniform:owner.gbuffer.guideUniform};
  if(metadata.surfaceUvResourceId){surface.surfaceUv=texture('surface-uv','rg32float',8);if(surface.rasterMode!=='full')surface.surfaceUvDepth=texture('surface-uv-depth','depth24plus',4);}
  if(metadata.deformationResourceId){surface.deformation=texture('deformation','rgba32float',16);if(surface.rasterMode==='split')surface.deformationDepth=texture('deformation-depth','depth24plus',4);}
  surface.vertex=await artifactModule(owner,metadata.vertexArtifact,'layer-'+metadata.id+'-vertex');
  surface.materialPrograms=new Map(programs.map(own=>[own.id,null]));
  await owner.preparation.map([
    ()=>prepareGBufferMaterial(owner,{id:'layer-'+metadata.id+'-default',artifact:metadata.defaultArtifact,surfaceUvArtifact:metadata.defaultSurfaceUvArtifact,deformationArtifact:metadata.defaultDeformationArtifact,auxiliaryArtifact:metadata.defaultAuxiliaryArtifact,fullArtifact:metadata.defaultFullArtifact,textures:[],fields:[]},false,surface).then(product=>surface.default=product),
    ...programs.map(own=>async()=>{const base=owner.manifest.materialPrograms.find(p=>p.id===own.id);surface.materialPrograms.set(own.id,await prepareGBufferMaterial(owner,{...base,...own,surfaceUvArtifact:own.surfaceUvArtifact,deformationArtifact:own.deformationArtifact,auxiliaryArtifact:own.auxiliaryArtifact,fullArtifact:own.fullArtifact},false,surface));})
  ],operation=>operation());
  return surface;
}
