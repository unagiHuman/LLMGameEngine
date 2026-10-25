// Same-view opaque Layer snapshots. Only a contiguous prefix preserves strict
// depth-less draw order, including ties within a mesh and between instances.
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const proofAbi='engine-webgpu-layer-raster-projection-v1';
const digest=async text=>[...new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(text)))].map(b=>b.toString(16).padStart(2,'0')).join('');
const proofKeys=['schemaVersion','abi','authorPlanSha256','primaryLayoutSha256','targetLayoutSha256','primaryVertexWgslSha256','targetVertexWgslSha256','planeMappings','copyObjectIds','programs'];
const programKeys=['id','sharedFragmentSha256','sharedVertexSha256','primaryBaseWgslSha256','primaryFullWgslSha256','targetBaseWgslSha256'];
const hex=value=>typeof value==='string'&&/^[a-f0-9]{64}$/.test(value);
/** Bind the compiler's shared author IR to both immutable layout projections. */
export async function validateLayerRasterProjection(manifest,layer){
  const proof=layer.rasterProjection;if(proof===undefined)return false;
  const fail=()=>{throw new Error('WEBGPU_LAYER_RASTER_REUSE_PROOF');};
  if(!proof||typeof proof!=='object'||Array.isArray(proof))fail();
  if(!Number.isInteger(proof.schemaVersion)||proof.schemaVersion<1||typeof proof.abi!=='string'||proof.abi.length<1||proof.abi.length>128)fail();
  if(proof.schemaVersion!==1||proof.abi!==proofAbi)return false;
  if(!same(Object.keys(proof).sort(),[...proofKeys,'proofSha256'].sort()))fail();
  const payload=Object.fromEntries(proofKeys.map(key=>[key,proof[key]]));
  if(!hex(proof.proofSha256)||await digest(proofAbi+'\n'+JSON.stringify(payload))!==proof.proofSha256)fail();
  const primary=manifest.gbuffer,target=layer.gbuffer||primary;
  if(!primary||!target||proof.authorPlanSha256!==manifest.planSha256
    ||proof.primaryLayoutSha256!==primary.layoutSha256||proof.targetLayoutSha256!==target.layoutSha256
    ||proof.primaryVertexWgslSha256!==primary.vertexArtifact.wgslSha256||proof.targetVertexWgslSha256!==target.vertexArtifact.wgslSha256
    ||!same(proof.planeMappings,[0,1,2])||proof.copyObjectIds!==true)fail();
  const materials=(manifest.materialPrograms||[]).slice().sort((a,b)=>a.id<b.id?-1:a.id>b.id?1:0);
  if(!Array.isArray(proof.programs)||proof.programs.length!==materials.length+1)fail();
  for(let i=0;i<proof.programs.length;i++){
    const row=proof.programs[i],base=i?materials[i-1]:null,id=base?.id||':default';
    if(!row||!same(Object.keys(row).sort(),programKeys.slice().sort())||row.id!==id
      ||!hex(row.sharedFragmentSha256)||!hex(row.sharedVertexSha256))fail();
    const own=base?(layer.materialPrograms?.find(p=>p.id===id)||base):null;
    if(base&&(row.sharedFragmentSha256!==base.fragmentSha256||row.sharedVertexSha256!==base.vertexSha256))fail();
    if(row.primaryBaseWgslSha256!==(base?.artifact||primary.defaultArtifact).wgslSha256
      ||row.primaryFullWgslSha256!==((base?.fullArtifact||(!base?primary.defaultFullArtifact:null))?.wgslSha256??null)
      ||row.targetBaseWgslSha256!==(own?.artifact||target.defaultArtifact).wgslSha256)fail();
  }
  return true;
}
const families=new Set(['engine-opaque-surface-v2','engine-opaque-surface-bindings-v3',
  'engine-material-field-surface-v7','engine-opaque-surface-resources-v4']);
const family=(artifact,layout)=>{
  const prefix='engine-webgpu-gbuffer-raster-v1:'+layout+':';
  return artifact?.sourceBindingAbi?.startsWith(prefix)?artifact.sourceBindingAbi.slice(prefix.length):null;
};
function compatibleProgram(primary,layer,primaryLayout,layerLayout){
  const abi=family(primary,primaryLayout);
  return families.has(abi)&&abi===family(layer,layerLayout)
    &&same(primary.bindings,layer.bindings)&&same(primary.fragmentOutputs,layer.fragmentOutputs);
}
export function planLayerRasterReuse(owner,frame,enabled){
  if(enabled!==undefined&&typeof enabled!=='boolean')throw new Error('WEBGPU_LAYER_RASTER_REUSE_SETTINGS');
  const result={enabled:enabled===true,applied:false,reason:'disabled',selected:null,remaining:null,layer:null,
    observation:{enabled:enabled===true,applied:false,reason:'disabled',avoidedDrawCandidates:0}};
  const fallback=reason=>{result.reason=reason;result.observation.reason=reason;return result;};
  if(!result.enabled)return result;
  const primary=owner.gbuffer;
  if(!primary||!['full','base'].includes(primary.rasterMode))return fallback('primary-raster-mode');
  if(owner.layers.size!==1)return fallback('layer-count');
  const layer=owner.layers.values().next().value,g=layer.surface,p=primary.metadata,l=g.metadata;
  if(layer.rasterProjectionValidated!==true)return fallback('projection-unavailable');
  // The first profile snapshots exactly the three StandardHalf planes and IDs.
  // UV/prior-world remain on the primary full MRT and are loaded by the suffix.
  if(g.rasterMode!=='base'||l.surfaceUvResourceId||l.deformationResourceId||g.planes.length!==3
    ||l.layout.schemaVersion!==2||p.layout.schemaVersion<2||p.layout.schemaVersion>4
    ||!same(p.layout.attachments.slice(0,3),l.layout.attachments)
    ||p.layout.depthMeaning!==l.layout.depthMeaning||p.layout.depthClear!==l.layout.depthClear
    ||p.layout.objectIdFormat!==l.layout.objectIdFormat||p.layout.objectIdClear!==l.layout.objectIdClear)
    return fallback('layer-layout');
  if(!compatibleProgram(p.defaultArtifact,l.defaultArtifact,p.layoutSha256,l.layoutSha256))return fallback('default-program');
  const listed=new Set(layer.selection.objectIds),include=layer.selection.mode==='Include';
  const selected=new Set(),remaining=new Set();let suffix=false,prefixInstances=0;
  for(const instance of frame.instances){
    if(listed.has(instance.objectId)!==include){suffix=true;remaining.add(instance.objectId);continue;}
    if(suffix)return fallback('selection-not-prefix');
    selected.add(instance.objectId);prefixInstances++;
    const asset=owner.host.sceneAssets?.materials.get(instance.materialId);
    if(asset?.program){
      const id=asset.program.definition.id,base=owner.manifest.materialPrograms.find(a=>a.id===id),own=layer.metadata.materialPrograms?.find(a=>a.id===id)??base;
      if(!base||!own||!compatibleProgram(base.artifact,own.artifact,p.layoutSha256,l.layoutSha256))return fallback('material-program');
    }
  }
  if(!selected.size)return fallback('empty-prefix');
  result.applied=true;result.reason='same-view-prefix';result.layer=layer;result.selected=selected;result.remaining=remaining;
  result.observation={enabled:true,applied:true,reason:result.reason,layerId:layer.metadata.id,
    prefixInstances,suffixInstances:frame.instances.length-prefixInstances,avoidedDrawCandidates:prefixInstances,
    copiedBytes:owner.width*owner.height*28};
  return result;
}
export function encodeLayerRasterSnapshot(owner,encoder,reuse,measure=null){
  if(!reuse.applied)throw new Error('WEBGPU_LAYER_RASTER_REUSE_PLAN');
  // Normal frames add no passes. During profiling one logical timestamp pair
  // spans the transfer commands, rather than excluding copies from stageSum.
  const writes=measure?owner.host.timestamps(measure,'layer-gbuffer-snapshot','layer-snapshot').timestampWrites:null;
  if(writes)encoder.beginComputePass({label:'layer-gbuffer-snapshot-begin',timestampWrites:{querySet:writes.querySet,beginningOfPassWriteIndex:writes.beginningOfPassWriteIndex}}).end();
  const extent=[owner.width,owner.height,1];
  for(let i=0;i<3;i++)encoder.copyTextureToTexture({texture:owner.gbuffer.planes[i]},{texture:reuse.layer.surface.planes[i]},extent);
  encoder.copyTextureToTexture({texture:owner.host.ids},{texture:reuse.layer.ids},extent);
  if(writes)encoder.beginComputePass({label:'layer-gbuffer-snapshot-end',timestampWrites:{querySet:writes.querySet,endOfPassWriteIndex:writes.endOfPassWriteIndex}}).end();
}
