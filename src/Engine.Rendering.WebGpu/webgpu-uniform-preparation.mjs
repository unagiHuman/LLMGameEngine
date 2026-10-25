import {passUniformByteSize} from './webgpu-resources.mjs';
import {writeCurrentView} from './webgpu-view.mjs';
import {rawGBufferAttachment} from './webgpu-gbuffer.mjs';
import {shadowKinds,shadowUniformValues,activeShadowDeclaration} from './webgpu-shadows.mjs';
import {writeGeometryDistanceLodParameters} from './webgpu-geometry-distance-lod.mjs';

// The Owner's validated metadata, resource extents and layouts are immutable.
// Only those descriptions and CPU scratch storage are reused. Author values,
// current View and LOD camera parameters are written on every invocation.
function description(owner,pass,fail){
  const m=pass.metadata,r=pass.recipe,out=owner.resources.get(r.output);
  const samples=m.samples.map(s=>{
    const a=s.kind==='texture2D'?(owner.textures.get(s.resource)||rawGBufferAttachment(owner,s.resource))
      :['depth2D','motion2D','identityDepth2D'].includes(s.kind)?{width:owner.width,height:owner.height,channels:1}
      :s.kind==='textureCube'?owner.cubes.get(s.resource)
      :shadowKinds.has(s.kind)?{width:owner.shadows.get(s.resource)?.metadata.arraySize,height:owner.shadows.get(s.resource)?.metadata.arraySize,channels:1}
      :owner.resources.get(s.resource);
    if(!a)throw fail('WEBGPU_AUTHORING_SAMPLE',s.resource);
    const values=[a.width,a.height,['textureCube','texture2D'].includes(s.kind)?a.mipCount:1,s.filter==='Linear'?1:0,s.address==='Repeat'?1:0,a.channels];
    return {offset:s.uniformOffset,values};
  });
  const arenas=pass.arena?m.samples.filter(s=>s.binding===pass.arena.binding).map(s=>{
    const slice=pass.arena.slices.find(a=>a.resource===s.resource);
    return {offset:s.uniformOffset+6,values:[slice.baseWord%65536,Math.floor(slice.baseWord/65536)]};
  }):[];
  const shadow=m.shadowUniformFloatCount?m.samples.find(s=>shadowKinds.has(s.kind)).resource:null;
  const samplesByBinding=new Map();for(const sample of m.samples)if(!samplesByBinding.has(sample.binding))samplesByBinding.set(sample.binding,sample);
  return {data:new Float32Array(passUniformByteSize(m)/4),params:new ArrayBuffer(64),samples,arenas,shadow,
    dimensions:[owner.width,owner.height,out.width,out.height,0,0,out.channels,0],samplesByBinding};
}

export function passUniformUpload(owner,pass,fail){
  if(!owner.framePreparationCache?.enabled){
    const m=pass.metadata,r=pass.recipe,out=owner.resources.get(r.output),data=new Float32Array(passUniformByteSize(m)/4);
    for(const u of m.uniforms)data.set(pass.uniforms[u.name],u.offset);
    for(const s of m.samples){const a=s.kind==='texture2D'?(owner.textures.get(s.resource)||rawGBufferAttachment(owner,s.resource)):['depth2D','motion2D','identityDepth2D'].includes(s.kind)?{width:owner.width,height:owner.height,channels:1}:s.kind==='textureCube'?owner.cubes.get(s.resource):shadowKinds.has(s.kind)?{width:owner.shadows.get(s.resource)?.metadata.arraySize,height:owner.shadows.get(s.resource)?.metadata.arraySize,channels:1}:owner.resources.get(s.resource);if(!a)throw fail('WEBGPU_AUTHORING_SAMPLE',s.resource);data.set([a.width,a.height,['textureCube','texture2D'].includes(s.kind)?a.mipCount:1,s.filter==='Linear'?1:0,s.address==='Repeat'?1:0,a.channels],s.uniformOffset);}
    if(pass.arena)for(const s of m.samples)if(s.binding===pass.arena.binding){const slice=pass.arena.slices.find(a=>a.resource===s.resource);data.set([slice.baseWord%65536,Math.floor(slice.baseWord/65536)],s.uniformOffset+6);}
    if(m.viewUniformFloatCount)writeCurrentView(data,m.uniformFloatCount+m.samples.length*16,m.viewUniformFloatCount,owner.view);
    if(m.shadowUniformFloatCount){const sample=m.samples.find(s=>shadowKinds.has(s.kind));data.set(shadowUniformValues(activeShadowDeclaration(owner,sample.resource)),m.shadowUniformOffset);}
    const params=new ArrayBuffer(64);new Uint32Array(params).set([owner.width,owner.height,out.width,out.height,0,0,out.channels,0]);
    writeGeometryDistanceLodParameters(new Float32Array(params),pass.geometryDistanceLod,owner.distanceLodFrame,fail);
    if(owner.host?.options?.geometryEvaluationLod===false)new Float32Array(params)[13]=0;
    return {data,params};
  }
  let prepared=owner.framePreparationCache?.enabled?owner.uniformPreparations.get(pass):null;
  if(!prepared){prepared=description(owner,pass,fail);if(owner.framePreparationCache?.enabled)owner.uniformPreparations.set(pass,prepared);}
  const m=pass.metadata,data=prepared.data;
  // Retain the original writes and zeroed padding, including exceptional inputs.
  data.fill(0);
  for(const u of m.uniforms)data.set(pass.uniforms[u.name],u.offset);
  for(const s of prepared.samples)data.set(s.values,s.offset);
  for(const s of prepared.arenas)data.set(s.values,s.offset);
  if(m.viewUniformFloatCount)writeCurrentView(data,m.uniformFloatCount+m.samples.length*16,m.viewUniformFloatCount,owner.view);
  if(prepared.shadow)data.set(shadowUniformValues(activeShadowDeclaration(owner,prepared.shadow)),m.shadowUniformOffset);
  const params=prepared.params;new Uint8Array(params).fill(0);new Uint32Array(params).set(prepared.dimensions);
  writeGeometryDistanceLodParameters(new Float32Array(params),pass.geometryDistanceLod,owner.distanceLodFrame,fail);
  if(owner.host?.options?.geometryEvaluationLod===false)new Float32Array(params)[13]=0;
  return prepared;
}
