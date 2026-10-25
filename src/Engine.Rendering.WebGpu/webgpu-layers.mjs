import {cubeBindingsForPass,cubeLightingSourceAbi} from './webgpu-cubes.mjs';
import {hasGBufferSurfaceUv,validateGBufferLightingArtifact,lightingPipeline,dispatch,validateGBufferMetadata,prepareSelectedGBuffer} from './webgpu-gbuffer.mjs';
import {validateLightingPass,lightingPlanSchema} from './webgpu-lighting.mjs';
import {validateLayerRasterProjection} from './webgpu-layer-raster-reuse.mjs';

const fail=detail=>new Error('WEBGPU_LAYER_ABI'+(detail?': '+detail:''));
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const textureView=(owner,texture)=>owner.framePreparationCache?owner.framePreparationCache.textureView(texture):texture.createView();
const fields=['id','sourceGBuffer','selection','colorResource','depthResource'];
const counts={Float:1,Float2:2,Float3:3,Float4:4};

/** Saved intent, owned metadata and current-frame dependencies are checked before allocation. */
export async function validateLayerMetadata(m){
  const declarations=m.plan.layers,metadata=m.layers;
  if(m.passes.some(p=>p.layerId!==undefined&&(p.kind!=='gbuffer-layer'||p.layerId!==p.id)))throw fail('lighting owner');
  if(declarations===undefined){
    if(metadata!==undefined||m.plan.schemaVersion===5||m.plan.passes.some(p=>p.kind==='gbuffer-layer'
      ||Object.values(p.samples||{}).some(s=>s.kind==='layerDepthBuffer')))throw fail('undeclared layer');
    return;
  }
  if(m.plan.schemaVersion!==lightingPlanSchema(m)||!m.gbuffer||!Array.isArray(declarations)||declarations.length!==1
    ||!Array.isArray(metadata)||metadata.length!==declarations.length)throw fail('declaration');
  const pre=new Set(m.geometryPrepassIds);
  for(let index=0;index<declarations.length;index++){
    const d=declarations[index],a=metadata[index],selection=d.selection,own=d.layout!==undefined,keys=own?[...fields,'layout']:fields;
    if(Object.keys(d).sort().join()!==keys.slice().sort().join()||Object.keys(a).sort().join()!==[...keys,'depthArtifact',...(own?['gbuffer','materialPrograms']:[]),...(a.rasterProjection!==undefined?['rasterProjection']:[])].sort().join()
      ||typeof d.id!=='string'||!/^[a-zA-Z0-9_-]{1,48}$/.test(d.id)||d.sourceGBuffer!=='gbuffer-'+m.gbuffer.id
      ||d.colorResource!=='user-color-'+d.id||d.depthResource!=='layer-depth-'+d.id
      ||!same(d,Object.fromEntries(keys.map(f=>[f,a[f]]))))throw fail('owned resources');
    if(!selection||Object.keys(selection).sort().join()!=='mode,objectIds'||!['Include','Exclude'].includes(selection.mode)
      ||!Array.isArray(selection.objectIds)||selection.objectIds.length>4096
      ||selection.objectIds.some((id,i)=>!Number.isInteger(id)||id<1||id>0xffffffff||i>0&&id<=selection.objectIds[i-1]))throw fail('selection');
    const r=m.plan.passes.find(p=>p.id===d.id),p=m.passes.find(p=>p.id===d.id);
    if(!r||!p||r.kind!=='gbuffer-layer'||r.input!=='layer-gbuffer-'+d.id||r.output!==d.colorResource||r.outputSpace!=='LinearColor'
      ||r.auxiliaryInput!==null||r.updateMode==='WhenInputsChange'||Object.keys(r.samples||{}).length||p.samples.length
      ||p.layerId!==d.id||p.gbufferId!==m.gbuffer.id||p.resourceLayout!==undefined||p.viewUniformFloatCount!==44||p.requiresDepth!==true
      ||p.motionTableBinding!==undefined||p.kernelAbi!=='engine-gbuffer-lighting-compute-v1'||p.artifact?.outputChannels!==4
      ||r.computePair!=null||r.program?.computePairOutputs!=null
      ||r.program?.stage!=='compute')throw fail('lighting declaration');
    const sceneLights=validateLightingPass(m,r,p);
    const uniforms=r.program.nodes.filter(n=>n.operation==='Uniform').sort((a,b)=>a.name<b.name?-1:a.name>b.name?1:0)
      .map((n,i)=>({name:n.name,offset:i*4,count:counts[n.type]}));
    if(uniforms.length>16||uniforms.some(u=>!u.count)||!same(uniforms,p.uniforms)||p.uniformFloatCount!==uniforms.reduce((n,u)=>n+u.count,0))throw fail('uniforms');
    const surface=own?a.gbuffer:m.gbuffer,planeCount=surface.layout.attachments.length;
    if(own){
      if(!same(d.layout,a.gbuffer.layout)||a.gbuffer.id!==d.id||!Array.isArray(a.materialPrograms)||a.materialPrograms.length!==(m.materialPrograms||[]).length)throw fail('selected raster products');
      const g={id:a.gbuffer.id,layout:a.gbuffer.layout,guidesResource:a.gbuffer.guidesResourceId};if(a.gbuffer.surfaceUvResourceId)g.surfaceUvResource=a.gbuffer.surfaceUvResourceId;if(a.gbuffer.deformationResourceId)g.deformationResource=a.gbuffer.deformationResourceId;
      const recipe={...r,kind:'gbuffer-lighting',input:'gbuffer-'+d.id},product={...p,kind:'gbuffer-lighting',gbufferId:d.id};delete product.layerId;
      await validateGBufferMetadata({...m,plan:{...m.plan,gbuffer:g,passes:[recipe]},gbuffer:a.gbuffer,passes:[product],materialPrograms:a.materialPrograms.map(own=>({...m.materialPrograms.find(base=>base.id===own.id),...own,surfaceUvArtifact:own.surfaceUvArtifact,deformationArtifact:own.deformationArtifact,auxiliaryArtifact:own.auxiliaryArtifact,fullArtifact:own.fullArtifact}))});
    }
    validateGBufferLightingArtifact(p.artifact,planeCount,sceneLights,m.shadowBindings?.find(s=>s.passId===r.id)?.uniformByteCount||0,cubeBindingsForPass(m,r.id));validateGBufferLightingArtifact(a.depthArtifact,planeCount);
    if(p.artifact.sourceBindingAbi!==cubeLightingSourceAbi(surface.layoutSha256,r.program)
      ||uniforms.length&&!p.artifact.bindings.some(b=>b.group===2&&b.binding===0)
      ||a.depthArtifact.outputChannels!==4||a.depthArtifact.sourceBindingAbi!=='engine-webgpu-gbuffer-layer-depth-v1:'+surface.layoutSha256+':engine-gbuffer-lighting-compute-v1')throw fail('source ABI');
    await validateLayerRasterProjection(m,a);
    const reserved=new Set([d.colorResource,d.depthResource,'layer-gbuffer-'+d.id]);
    if(m.plan.buffers?.some(b=>reserved.has(b.resource))||m.plan.histories?.some(h=>reserved.has(h.resource))
      ||m.plan.passes.some(p=>p.id!==d.id&&reserved.has(p.output)||reserved.has(p.computePair?.secondResource)))throw fail('reserved writer');
    for(const pass of m.plan.passes){
      if(pass.id!==d.id&&[pass.input,pass.auxiliaryInput,...Object.values(pass.samples||{}).map(s=>s.resource)].includes('layer-gbuffer-'+d.id))throw fail('surface input');
      if(pre.has(pass.id)&&[pass.input,pass.auxiliaryInput,...Object.values(pass.samples||{}).map(s=>s.resource)].some(id=>reserved.has(id)))throw fail('prepass dependency');
      for(const sample of Object.values(pass.samples||{})){
        if(sample.kind==='layerDepthBuffer'||sample.resource===d.depthResource){
          if(sample.kind!=='layerDepthBuffer'||sample.resource!==d.depthResource||sample.semantic!=='None'||sample.filter!=='Nearest'||sample.address!=='Clamp'
            ||pass.updateMode==='WhenInputsChange')throw fail('depth sample');
        }
      }
    }
  }
  if(m.plan.passes.some(p=>p.kind==='gbuffer-layer'&&!declarations.some(d=>d.id===p.id)))throw fail('undeclared lighting');
}

export function validateLayerFrame(frame,layers){
  const present=new Set(frame.instances.map(i=>i.objectId));
  for(const layer of layers||[])if(layer.selection.objectIds.some(id=>!present.has(id)))throw new Error('WEBGPU_LAYER_OBJECT_ID');
}
export function selectedLayerObjects(frame,layer){
  const listed=new Set(layer.selection.objectIds),include=layer.selection.mode==='Include';
  return new Set(frame.instances.filter(i=>listed.has(i.objectId)===include).map(i=>i.objectId));
}

/** Reuse immutable primary programs and same-view uniforms; only the selected working attachments are new. */
export async function prepareLayers(owner){
  owner.layers=new Map((owner.manifest.layers||[]).map(metadata=>[metadata.id,null]));
  await owner.preparation.map(owner.manifest.layers||[],async metadata=>{
    const w=owner.width,h=owner.height,base=owner.gbuffer,label='layer-'+metadata.id;
    const texture=(name,format,bytes,usage)=>owner.own(owner.device.createTexture({label:label+'-'+name,size:[w,h],format,usage}),w*h*bytes);
    const renderSample=GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING|(owner.host.options?.reuseLayerRaster===true?GPUTextureUsage.COPY_DST:0);
    const surface=metadata.layout?await prepareSelectedGBuffer(owner,metadata.gbuffer,metadata.materialPrograms):{...base,planes:base.planes.map((_,i)=>texture('plane'+i,'rgba16float',8,renderSample))};
    const layer={metadata,selection:metadata.selection,surface,
      rasterProjectionValidated:await validateLayerRasterProjection(owner.manifest,metadata),
      ids:texture('identity','r32uint',4,renderSample),rasterDepth:texture('depth','depth24plus',4,renderSample),
      copiedDepth:texture('copied-depth','r32float',4,GPUTextureUsage.STORAGE_BINDING|GPUTextureUsage.TEXTURE_BINDING)};
    if(!metadata.layout&&base.surfaceUv){
      surface.surfaceUv=texture('surface-uv','rg32float',8,renderSample);
      surface.surfaceUvDepth=surface.rasterMode==='full'?undefined:texture('surface-uv-depth','depth24plus',4,GPUTextureUsage.RENDER_ATTACHMENT);
    }
    if(!metadata.layout&&base.deformation){
      surface.deformation=texture('deformation','rgba32float',16,renderSample);
      surface.deformationDepth=surface.rasterMode==='full'||surface.rasterMode==='auxiliary'?undefined:texture('deformation-depth','depth24plus',4,GPUTextureUsage.RENDER_ATTACHMENT);
    }
    layer.depthPipeline=await lightingPipeline(owner,metadata.depthArtifact,label+'-depth-reader');
    owner.layers.set(metadata.id,layer);
  });
}

export function encodeLayerDepth(owner,encoder,layer,measure,rasterDepth=layer.rasterDepth){
  const pipeline=owner.builtins.copyDepth,cache=owner.framePreparationCache,layout=cache?cache.layout(pipeline,0):pipeline.getBindGroupLayout(0),entries=[
    {binding:0,resource:{buffer:owner.sizeUniform}},{binding:5,resource:textureView(owner,rasterDepth)},{binding:6,resource:textureView(owner,layer.copiedDepth)}];
  const copy=cache?cache.bindGroup(owner.device,layout,entries):owner.device.createBindGroup({layout,entries});
  const label='layer-'+layer.metadata.id+'-device-depth',pass=encoder.beginComputePass({label,...owner.host.timestamps(measure,label,'layer-depth')});
  pass.setPipeline(pipeline);pass.setBindGroup(0,copy);pass.dispatchWorkgroups(Math.ceil(owner.width/8),Math.ceil(owner.height/8));pass.end();
  dispatch(owner,encoder,layer.depthPipeline,layer.metadata.depthArtifact,layer.metadata.depthResource,layer.surface.guideUniform,
    'layer-'+layer.metadata.id+'-depth',measure,layer);
}
