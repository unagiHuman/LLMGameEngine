import {validateTemporalComputeOptions,TemporalComputeState,temporalComputeAllocation,temporalComputeShaders,temporalComputeUniforms} from './webgpu-temporal-compute.mjs';
import {selectedLayerObjects} from './webgpu-layers.mjs';
import {shadowKinds} from './webgpu-shadows.mjs';

const fail=detail=>new Error('WEBGPU_TEMPORAL_COMPUTE'+(detail?': '+detail:''));
const bits=values=>Array.from(new Uint32Array(new Float32Array(values).buffer));
const extent=(e,w,h)=>e.width>0&&e.height>0?[e.width,e.height]:[Math.ceil(w/2**e.relativeLevel),Math.ceil(h/2**e.relativeLevel)];
const outputs=r=>[r.output,r.computePair?.secondResource].filter(Boolean);

export function temporalComputeBudget(manifest,w,h,device,options={}) {
  const policies=validateTemporalComputeOptions(manifest,options),passes=[];let logicalBytes=0;
  for(const [id,policy] of policies) {
    const r=manifest.plan.passes.find(r=>r.id===id),m=manifest.passes.find(m=>m.id===id),b=manifest.plan.buffers.find(b=>b.resource===r.output),[width,height]=extent(b.extent,w,h),allocation=temporalComputeAllocation(width,height),gated=policy.mode==='ray-reprojection';
    if(allocation.cacheBytes>device.limits.maxStorageBufferBindingSize||allocation.cacheBytes>device.limits.maxBufferSize
      ||width>device.limits.maxTextureDimension2D||height>device.limits.maxTextureDimension2D
      ||400>device.limits.maxUniformBufferBindingSize||gated&&(device.limits.maxBindGroups??4)<2
      ||Math.max((m.artifact.requiredLimits.sampledTexturesPerStage??0)+Number(gated),1+Number(policy.depthResource!==undefined))>(device.limits.maxSampledTexturesPerShaderStage??16)
      ||(device.limits.maxStorageTexturesPerShaderStage??4)<1)throw fail('device or cache binding limits');
    // Caller policies use device depth from the same declared sample; no additional depth texture is allocated.
    if(policy.depthResource==='depth'&&!manifest.gbuffer&&!manifest.passes.some(p=>p.requiresDepth))throw fail('device-depth texture unavailable');
    logicalBytes+=allocation.logicalBytes;passes.push({passId:id,width,height,...allocation,mode:policy.mode});
  }
  return {policies,logicalBytes,passes};
}

/** Accept only the frozen paired Slang wrapper's no-work bounds prefix. Published source is never edited. */
export function attachTemporalComputeGate(source) {
  if(source.includes('_engineTemporalMask'))throw fail('duplicate mask');
  const entry=/fn authoredMain\(@builtin\(global_invocation_id\)\s+([A-Za-z_]\w*)\s*:\s*vec3<u32>\)\s*\{\s*/g,match=entry.exec(source);
  if(!match||entry.exec(source))throw fail('paired entry point');
  const start=match.index+match[0].length;
  const declaration=/\bvar\s+index_\d+\s*:\s*u32\s*=/.exec(source.slice(start));
  if(!declaration)throw fail('paired output index');
  const insertion=start+declaration.index,prefix=source.slice(start,insertion).replace(/\s+/g,'');
  const vetted=/^var([A-Za-z_]\w*):u32=([A-Za-z_]\w*)\.x;var(_engineComputePairInvalid_\d+):bool;if\(\1>=\(([A-Za-z_]\w*)\.(outWidth_\d+)\)\)\{\3=true;\}else\{\3=\(\2\.y\)>=\(\4\.(outHeight_\d+)\);\}if\(\3\)\{return;\}$/;
  const shape=vetted.exec(prefix);if(!shape||shape[2]!==match[1])throw fail('unrecognized paired invocation bounds');
  const helpers=temporalComputeShaders();return source.slice(0,insertion)+helpers.maskReturn(match[1]+'.xy')+'\n    '+source.slice(insertion)+'\n'+helpers.maskDeclaration+'\n';
}

// Collision-free revisions from complete CPU-owned signatures; only one accepted and one candidate per resource.
class Fingerprints {
  constructor(){this.accepted=new Map();this.pending=new Map();}
  begin(){this.pending.clear();}
  key(id,content,semantic) {
    const old=this.accepted.get(id),contentSignature=JSON.stringify(content),semanticSignature=JSON.stringify(semantic);
    const entry={contentSignature,semanticSignature,contentRevision:(old?.contentRevision||0)+Number(!old||old.contentSignature!==contentSignature),
      semanticRevision:(old?.semanticRevision||0)+Number(!old||old.semanticSignature!==semanticSignature)};
    this.pending.set(id,entry);return {valid:true,contentKey:id+':content:'+entry.contentRevision,semanticKey:id+':semantic:'+entry.semanticRevision};
  }
  commit(){for(const [id,value] of this.pending)this.accepted.set(id,value);this.pending.clear();}
}

export class TemporalComputeRuntime {
  constructor(owner,policies) {this.owner=owner;this.policies=policies;this.state=new TemporalComputeState(policies);this.cache=new Map();this.fingerprints=new Fingerprints();this.resourceKeys=new Map();}
  async prepare(pass) {
    const owner=this.owner,policy=this.policies.get(pass.recipe.id);if(!policy)return;
    const output=owner.resources.get(pass.recipe.output),{cacheBytes,maskBytes}=temporalComputeAllocation(output.width,output.height),label=pass.recipe.id+'-temporal';
    const mask=owner.own(owner.device.createTexture({label:label+'-mask',size:[output.width,output.height],format:'r32uint',usage:GPUTextureUsage.STORAGE_BINDING|GPUTextureUsage.TEXTURE_BINDING}),maskBytes);
    const item={policy,width:output.width,height:output.height,mask,front:owner.buffer(label+'-accepted',cacheBytes,GPUBufferUsage.STORAGE),
      back:owner.buffer(label+'-candidate',cacheBytes,GPUBufferUsage.STORAGE),uniform:owner.buffer(label+'-parameters',400,GPUBufferUsage.UNIFORM)};
    const shaders=temporalComputeShaders({hasDepth:policy.depthResource!==undefined}),modules=await owner.preparation.map([[shaders.reproject,'reproject'],[shaders.pack,'pack']],([code,stage])=>owner.module(code,label+'-'+stage));
    // Explicit unfilterable depth layouts avoid auto-layout requiring float32-filterable.
    const makeLayout=pack=>owner.preparation.groupLayout({entries:[{binding:0,visibility:GPUShaderStage.COMPUTE,buffer:{type:'uniform',minBindingSize:400}},
      ...[1,2,3].map(binding=>({binding,visibility:GPUShaderStage.COMPUTE,buffer:{type:pack?(binding===3?'storage':'read-only-storage'):(binding===1?'read-only-storage':'storage')}})),
      ...(policy.depthResource!==undefined?[{binding:4,visibility:GPUShaderStage.COMPUTE,texture:{sampleType:'unfilterable-float'}}]:[]),
      {binding:5,visibility:GPUShaderStage.COMPUTE,...(pack?{texture:{sampleType:'uint'}}:{storageTexture:{access:'write-only',format:'r32uint'}})}]});
    [item.reproject,item.pack]=await owner.preparation.map(modules,(module,i)=>owner.preparation.computePipeline({label:label+(i?'-pack':'-reproject'),
      layout:owner.preparation.pipelineLayout({bindGroupLayouts:[makeLayout(i===1)]}),compute:{module,entryPoint:i?'temporalPack':'temporalReproject'}}));
    this.cache.set(pass.recipe.id,item);
  }
  begin(frame,motion) {
    this.frame=frame;this.motion=motion;this.fingerprints.begin();this.resourceKeys.clear();this.state.begin();
    const o=this.owner,assets=o.host.sceneAssets;
    this.meshHashes=assets?.candidateMeshes?.hashes||assets?.motionMeshHashes||new Map();
    this.indexHashes=assets?.indexHashes||new Map();
    const uniforms=[...o.passes.values()].filter(p=>this.policies.has(p.recipe.id)).map(p=>[p.recipe.id,Object.entries(p.uniforms).map(([name,v])=>[name,bits(v)])]);
    // Frame 0..15 is ViewProjection, 16..31 LightViewProjection, 32..39 camera/exposure.
    // Camera matrices belong to the view/depth signature; shadow projections belong to their producer.
    const appearance=[bits([frame.uniform[35],...frame.uniform.slice(40)]),frame.instances.map(i=>[i.objectId,i.materialId,bits(i.values.slice(28)),i.castShadow]),uniforms];
    this.appearance=this.fingerprints.key('@appearance',appearance,[assets?.sha256||o.manifest.planSha256]).contentKey;
    this.resetKey='generation:'+(o.generation+Number(o.frameHistoryReset?.size>0));
  }
  meshIdentity(instance) {return [instance.meshId,this.indexHashes.get(instance.meshId)||'unowned-mesh',this.meshHashes.get(instance.meshId)||'unowned-mesh',instance.materialId,instance.objectId,instance.sourceEntityId||null,instance.motionIdentity||null];}
  geometryOnlyDepth(id,layer) {
    const m=this.owner.manifest,g=layer?.metadata.gbuffer||m.gbuffer,hash=g?.layoutSha256;
    if(!/^[a-f0-9]{64}$/.test(hash||'')||g.vertexArtifact?.sourceBindingAbi!=='engine-webgpu-gbuffer-vertex-v1:'+hash
      ||!g.defaultArtifact?.sourceBindingAbi?.startsWith('engine-webgpu-gbuffer-raster-v1:'+hash+':')
      ||(layer?.metadata.materialPrograms||m.materialPrograms||[]).some(p=>!p.artifact?.sourceBindingAbi?.startsWith('engine-webgpu-gbuffer-raster-v1:'+hash+':')))return false;
    if(!layer)return id==='depth';
    // The shared reader writes device depth or a NaN rejection. Its Retained output is still
    // generated and guarded every frame; validity must succeed before any cache is accepted.
    return id===layer.metadata.depthResource&&this.owner.resources.get(id)?.lifetime==='Retained'
      &&layer.metadata.depthArtifact?.sourceBindingAbi==='engine-webgpu-gbuffer-layer-depth-v1:'+hash+':engine-gbuffer-lighting-compute-v1';
  }
  raster(id,layer=null) {
    const o=this.owner,selected=layer?selectedLayerObjects(this.frame,layer.metadata):null,instances=this.frame.instances.filter(i=>!selected||selected.has(i.objectId));
    const geometry=instances.map(i=>{const field=o.safe.get(i.meshId);return field?[i.meshId,this.resource(field.resource).contentKey]:[i.meshId,this.meshHashes.get(i.meshId)||'unowned-mesh'];});
    // Shared primary GBuffer fragments return color/normal/coverage or NaN planes, never discard
    // or write fragment depth. Fields remain dependencies of every color/guide stamp. On a
    // successful frame the shared device-depth stamp needs geometry, not changing wetness/color.
    const geometryDepth=this.geometryOnlyDepth(id,layer),materialFields=geometryDepth?[]:(o.plan.materialInputs||[]).map(f=>[f.resource,this.resource(f.resource).contentKey]);
    return this.fingerprints.key(id,[bits(this.frame.uniform),instances.map(i=>[this.meshIdentity(i),bits(i.values),i.castShadow]),geometry,materialFields,
      o.manifest.gbuffer?.layoutSha256,layer?.surface.rasterMode||o.gbuffer?.rasterMode,geometryDepth?'guarded-shared-device-depth-v1':'conservative-surface'],
      [o.host.sceneAssets?.sha256||o.manifest.planSha256,instances.map(i=>this.meshIdentity(i)),layer?.metadata.selection||null]);
  }
  resource(id) {
    if(this.resourceKeys.has(id))return this.resourceKeys.get(id);
    const o=this.owner;let value;
    if(id==='dummy')value=this.fingerprints.key(id,['zero'],['dummy']);
    else if(o.textures.has(id))value=this.fingerprints.key(id,[o.textures.get(id).contentSha256],['owned-texture',o.textures.get(id).contentSha256]);
    else if(o.cubes?.has(id)){const c=o.manifest.cubes.find(c=>c.resource===id);value=this.fingerprints.key(id,[c.contentSha256],['owned-cube',c.contentSha256]);}
    else if(o.shadows?.has(id)) {
      const shadow=o.shadows.get(id),casters=this.frame.instances.filter(i=>i.castShadow),geometry=casters.map(i=>{const g=o.safe.get(i.meshId);return [i.meshId,g?this.resource(g.resource).contentKey:this.meshHashes.get(i.meshId)];});
      value=this.fingerprints.key(id,[shadow.metadata.contentSha256,shadow.metadata.declaration,this.frame.shadow,casters.map(i=>[this.meshIdentity(i),bits(i.values)]),geometry],['shadow',shadow.metadata.contentSha256,casters.map(i=>this.meshIdentity(i))]);
    } else if(o.resources.get(id)?.history) {const h=o.resources.get(id),reset=o.frameHistoryReset?.has(id);value=this.fingerprints.key(id,[h.generation,h.frames,!!reset,reset?bits(h.definition.initial):null],['history',h.definition]);}
    else {
      const layer=[...o.layers.values()].find(l=>l.metadata.depthResource===id||id==='layer-gbuffer-'+l.metadata.id);
      if(layer)value=this.raster(id,layer);
      else if(['depth','objectId','extracted'].includes(id)||id===o.manifest.gbuffer?.guidesResourceId||id===o.manifest.gbuffer?.surfaceUvResourceId||id===o.manifest.gbuffer?.deformationResourceId||id==='gbuffer-'+o.manifest.gbuffer?.id||o.manifest.gbuffer?.layout.attachments.some(a=>id==='gbuffer-'+o.manifest.gbuffer.id+'-'+a.id))value=this.raster(id);
      else throw fail('untracked resource producer: '+id);
    }
    this.resourceKeys.set(id,value);return value;
  }
  parameters(pass) {const o=this.owner,out=o.resources.get(pass.recipe.output),data=new ArrayBuffer(64);new Uint32Array(data).set([o.width,o.height,out.width,out.height,0,0,out.channels,0]);return new Float32Array(data);}
  dependencies(pass) {const ids=new Set(Object.values(pass.recipe.samples||{}).map(s=>s.resource));if(pass.metadata.artifact?.bindings?.some(b=>b.group===0&&b.binding===0&&b.kind==='sampled-texture'))ids.add('depth');return new Map([...ids].map(id=>[id,this.resource(id)]));}
  note(pass,decision=null) {
    const o=this.owner,r=pass.recipe,m=pass.metadata,out=o.resources.get(r.output);if(!out)return;
    let content;
    if(r.kind==='compute'&&r.program.nodes.every(n=>n.operation!=='Input'||n.name==='uv')&&m.motionTableBinding===undefined) {
      content=[m.artifact.wgslSha256,bits(m.uniforms.flatMap(u=>pass.uniforms[u.name])),bits(this.parameters(pass)),m.viewUniformFloatCount?bits(o.view):[],[...this.dependencies(pass)]];
      if(decision?.action==='reproject')content.push(['approximate',decision.generation]);
    } else if(r.kind==='copy')content=['copy',this.resource(r.input),out.bytes];
    else content=['conservative-frame',o.frames+1,r.id];
    for(const id of outputs(r))this.resourceKeys.set(id,this.fingerprints.key(id,content,[o.manifest.planSha256,r.id,id,out.width,out.height]));
  }
  depthTexture(policy) {
    if(policy.depthResource===undefined)return null;
    if(policy.depthResource==='depth')return this.owner.depth;
    const layer=[...this.owner.layers.values()].find(l=>l.metadata.depthResource===policy.depthResource);if(!layer)throw fail('matching device depth');return layer.copiedDepth;
  }
  encode(encoder,pass,measure) {
    const o=this.owner,item=this.cache.get(pass.recipe.id);if(!item)return null;
    const decision=this.state.decide(pass,[item.width,item.height],{view:o.view,parameters:this.parameters(pass),resources:this.dependencies(pass),
      resetKey:this.resetKey,appearanceKey:this.appearance,cameraCut:!!this.motion?.discontinuity});
    item.decision=decision;const depth=this.depthTexture(item.policy);
    o.device.queue.writeBuffer(item.uniform,0,temporalComputeUniforms(decision,o.view,item.width,item.height,o.width,o.height));
    const group=o.device.createBindGroup({layout:item.reproject.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:item.uniform}},
      {binding:1,resource:{buffer:item.front}},{binding:2,resource:o.binding(pass.recipe.output)},{binding:3,resource:o.binding(pass.recipe.computePair.secondResource)},
      ...(depth?[{binding:4,resource:depth.createView()}]:[]),{binding:5,resource:item.mask.createView()}]});
    this.dispatch(encoder,item.reproject,group,item,pass.recipe.id+'-temporal-reproject',measure);return decision;
  }
  pack(encoder,pass,measure) {
    const o=this.owner,item=this.cache.get(pass.recipe.id);if(!item)return;const depth=this.depthTexture(item.policy);
    const group=o.device.createBindGroup({layout:item.pack.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:item.uniform}},
      {binding:1,resource:o.binding(pass.recipe.output)},{binding:2,resource:o.binding(pass.recipe.computePair.secondResource)},{binding:3,resource:{buffer:item.back}},
      ...(depth?[{binding:4,resource:depth.createView()}]:[]),{binding:5,resource:item.mask.createView()}]});
    this.dispatch(encoder,item.pack,group,item,pass.recipe.id+'-temporal-pack',measure);
  }
  dispatch(encoder,pipeline,group,item,label,measure) {const c=encoder.beginComputePass({label,...this.owner.host.timestamps(measure,label,'temporal-compute')});c.setPipeline(pipeline);c.setBindGroup(0,group);c.dispatchWorkgroups(Math.ceil(item.width/8),Math.ceil(item.height/8));c.end();}
  maskGroup(pass) {return this.owner.device.createBindGroup({layout:pass.pipeline.getBindGroupLayout(1),entries:[{binding:0,resource:this.cache.get(pass.recipe.id).mask.createView()}]});}
  commit(){for(const item of this.cache.values())if(this.state.pending.has(item.policy.passId))[item.front,item.back]=[item.back,item.front];this.state.commit();this.fingerprints.commit();this.owner.host.report.temporalCompute=this.inspect();}
  rollback(){this.state.rollback();this.fingerprints.begin();this.resourceKeys.clear();}
  reset(id){this.state.reset(id);}
  inspect(){return {enabled:true,scope:'opt-in exact dependency cache or explicitly approximate rotation-only ray history',passes:this.state.inspect().map(s=>({...s,policy:this.policies.get(s.passId)}))};}
}
