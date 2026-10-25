// Target-owned quality policy for a declared generated parametric surface.
const proofKeys=['schemaVersion','recipe','proofSha256','gridWidth','gridHeight','stride','paired','nearDistance','transitionDistance','maximumDisplacementRadius','referenceNodeId'];
const finite=x=>Number.isFinite(x)&&Number.isFinite(Math.fround(x));
export function geometryDistanceLod(pass,resources,plan,source,fail){
  const proof=pass.metadata?.artifact?.geometryDistanceLod;
  if(proof===undefined){if(pass.metadata?.geometryDistanceLodResolve!==undefined||pass.metadata?.geometryDistanceLodAnchors!==undefined)throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_RESOLVE_METADATA',pass.recipe.id);return null;}
  const r=pass.recipe,output=resources.get(r.output),second=r.computePair?resources.get(r.computePair.secondResource):null;
  const geometry=plan.geometryInputs?.find(g=>g.resource===r.output);
  if(!proof||typeof proof!=='object'||Array.isArray(proof)||Object.keys(proof).length!==proofKeys.length||proofKeys.some(k=>!Object.hasOwn(proof,k))
    ||proof.schemaVersion!==1||!['gdlod1','gdlod2','gdlod3','gdlod4','gdlod5'].includes(proof.recipe)||!/^[a-f0-9]{64}$/.test(proof.proofSha256)
    ||![2,4].includes(proof.stride)||typeof proof.paired!=='boolean'||!Number.isInteger(proof.gridWidth)||proof.gridWidth<2||proof.gridWidth>256
    ||!Number.isInteger(proof.gridHeight)||proof.gridHeight<2||proof.gridHeight>512||proof.gridWidth*proof.gridHeight>65536
    ||!Number.isInteger(proof.referenceNodeId)||proof.referenceNodeId<0
    ||!['nearDistance','transitionDistance','maximumDisplacementRadius'].every(k=>finite(proof[k])&&proof[k]>0&&proof[k]<=100000)
    ||r.kind!=='compute'||!geometry||!output||output.width!==proof.gridWidth*2||output.height!==proof.gridHeight||output.channels!==4
    ||proof.paired!==!!r.computePair||proof.paired&&(!second||second.width!==output.width||second.height!==output.height||second.channels!==4)
    ||!new RegExp('^engine-webgpu-wgsl-v1:webgpu-resource-layout-v[1-4]:'+proof.recipe+':[a-f0-9]{64}$').test(pass.metadata.artifact.sourceBindingAbi)
    ||typeof source!=='string'||!source.includes('_engineGeometryDistanceLod')
    ||pass.metadata.screenTileClassification!==undefined||pass.metadata.artifact.fixedFieldLod!==undefined)
    throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_METADATA',r.id);
  const p=r.program,nodes=p?.nodes,root=nodes?.[p.computePairOutputs?.first.nodeId??p.outputNodeId];
  if(root?.operation!=='Native'||root.name!=='engineGeometryDistanceLodRecord'||root.arguments?.[5]!==proof.referenceNodeId)
    throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_PROGRAM',r.id);
  const settings=nodes[root.arguments[6]],width=nodes[root.arguments[4]],uv=nodes[root.arguments[3]],grid=nodes[uv?.arguments?.[1]];
  if(settings?.operation!=='Constant'||settings.values?.length!==4
    ||settings.values.some((v,i)=>Math.fround(v)!==Math.fround([proof.nearDistance,proof.transitionDistance,proof.maximumDisplacementRadius,proof.stride][i]))
    ||width?.operation!=='Constant'||width.values?.length!==1||width.values[0]!==proof.gridWidth
    ||uv?.operation!=='Native'||uv.name!=='oceanAuthoredGridUv'||grid?.operation!=='Constant'||grid.values?.length!==2
    ||grid.values[0]!==proof.gridWidth||grid.values[1]!==proof.gridHeight)
    throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_PROGRAM',r.id);
  geometryDistanceLodResolve(pass,undefined,fail);
  geometryDistanceLodAnchors(pass,undefined,fail);
  return {...proof,meshId:geometry.meshId};
}

export function geometryDistanceLodResolve(pass,source,fail){
  const proof=pass.metadata?.artifact?.geometryDistanceLod,a=pass.metadata?.geometryDistanceLodResolve;
  if(!['gdlod4','gdlod5'].includes(proof?.recipe)){if(a!==undefined)throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_RESOLVE_METADATA',pass.recipe.id);return null;}
  const keys=['wgsl','reflection','manifest','cacheKey','wgslSha256','sourceBindingAbi','entryPoint','stage','geometryDistanceLod','bindings','requiredLimits'];
  const wanted=proof.paired?[2,4,31]:[2,31],limits=a?.requiredLimits;
  if(!a||typeof a!=='object'||Array.isArray(a)||Object.keys(a).length!==keys.length||keys.some(k=>!Object.hasOwn(a,k))
    ||JSON.stringify(a.geometryDistanceLod)!==JSON.stringify(proof)||a.sourceBindingAbi!==pass.metadata.artifact.sourceBindingAbi+':resolve'
    ||a.stage!=='compute'||a.entryPoint!=='authoredMain'||!['cacheKey','wgslSha256'].every(k=>/^[a-f0-9]{64}$/.test(a[k]))
    ||!['wgsl','reflection','manifest'].every(k=>typeof a[k]==='string'&&/^[a-zA-Z0-9_.-]+$/.test(a[k]))
    ||!a.wgsl.endsWith('.wgsl')||!a.reflection.endsWith('.json')||!a.manifest.endsWith('.json')
    ||!Array.isArray(a.bindings)||a.bindings.length!==wanted.length||a.bindings.some((b,i)=>b.group!==0||b.binding!==wanted[i]
      ||b.kind!==(b.binding===31?'uniform-buffer':'storage-buffer')||b.minBindingSize!==(b.binding===31?64:0)
      ||b.binding!==31&&b.wgslType!=='array<u32>')
    ||!limits||Object.keys(limits).length!==9||limits.bindGroups!==1||limits.storageBuffersPerStage!==wanted.length-1
    ||limits.uniformBuffersPerStage!==1||limits.sampledTexturesPerStage!==0||limits.samplersPerStage!==0||limits.vertexAttributes!==0
    ||limits.workgroupX!==8||limits.workgroupY!==8||limits.workgroupZ!==1
    ||source!==undefined&&(typeof source!=='string'||!source.includes('_engineGeometryDistanceLod')))
    throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_RESOLVE_METADATA',pass.recipe.id);
  return a;
}

export function geometryDistanceLodAnchors(pass,source,fail){
  const direct=pass.metadata?.artifact,proof=direct?.geometryDistanceLod,a=pass.metadata?.geometryDistanceLodAnchors;
  if(proof?.recipe!=='gdlod5'){if(a!==undefined)throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_ANCHORS_METADATA',pass.recipe.id);return null;}
  const keys=['wgsl','reflection','manifest','cacheKey','wgslSha256','sourceBindingAbi','entryPoint','stage','geometryDistanceLod','bindings','requiredLimits'];
  const limits=a?.requiredLimits;
  if(!a||typeof a!=='object'||Array.isArray(a)||Object.keys(a).length!==keys.length||keys.some(k=>!Object.hasOwn(a,k))
    ||JSON.stringify(a.geometryDistanceLod)!==JSON.stringify(proof)||a.sourceBindingAbi!==direct.sourceBindingAbi+':anchors'
    ||a.stage!=='compute'||a.entryPoint!=='authoredMain'||!['cacheKey','wgslSha256'].every(k=>/^[a-f0-9]{64}$/.test(a[k]))
    ||!['wgsl','reflection','manifest'].every(k=>typeof a[k]==='string'&&/^[a-zA-Z0-9_.-]+$/.test(a[k]))
    ||!a.wgsl.endsWith('.wgsl')||!a.reflection.endsWith('.json')||!a.manifest.endsWith('.json')
    ||!Array.isArray(a.bindings)||JSON.stringify(a.bindings)!==JSON.stringify(direct.bindings)
    ||!limits||Object.keys(limits).length!==9||JSON.stringify(limits)!==JSON.stringify(direct.requiredLimits)
    ||limits.bindGroups!==1||limits.workgroupX!==8||limits.workgroupY!==8||limits.workgroupZ!==1
    ||source!==undefined&&(typeof source!=='string'||!source.includes('_engineGeometryDistanceLod')))
    throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_ANCHORS_METADATA',pass.recipe.id);
  return a;
}

// Generated geometry already requires a near-orthonormal rigid model. Invert its
// actual 3x3 coefficients, including accepted f32 rounding, rather than assuming identity.
function localEye(values,eye,fail){
  const a=values.slice(0,3),b=values.slice(4,7),c=values.slice(8,11),cross=(x,y)=>[x[1]*y[2]-x[2]*y[1],x[2]*y[0]-x[0]*y[2],x[0]*y[1]-x[1]*y[0]],dot=(x,y)=>x.reduce((s,v,i)=>s+v*y[i],0);
  const bc=cross(b,c),ca=cross(c,a),ab=cross(a,b),d=dot(a,bc),q=eye.map((x,i)=>x-values[12+i]);
  if(!finite(d)||Math.abs(d)<1e-8)throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_MODEL');
  const result=[dot(q,bc)/d,dot(q,ca)/d,dot(q,ab)/d];
  if(!result.every(finite))throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_CAMERA');
  return result;
}
export function writeGeometryDistanceLodParameters(target,policy,frame,fail){
  if(!policy)return;
  const instances=frame?.instances?.filter(i=>i.meshId===policy.meshId)||[],eye=frame?.uniform?.slice(32,35).map(Math.fround);
  if(!eye?.every(finite))throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_CAMERA');
  // With no consumer, retain full evaluation so diagnostics remain defined.
  if(!instances.length)return;
  const cameras=instances.map(i=>localEye(i.values.map(Math.fround),eye,fail)),center=cameras[0].map(Math.fround);
  // A sphere enclosing all local camera spheres preserves every instance's near detail.
  const separation=Math.max(...cameras.map(c=>Math.hypot(...c.map((x,i)=>x-center[i]))));
  // Gershgorin bound for the renderer's 1e-4 rigid checks: inverse norm <= 1/sqrt(1-3e-4).
  const padding=.001*(1+Math.max(...center.map(Math.abs))),near=policy.nearDistance*1.0002+separation+padding,transition=policy.transitionDistance*1.0002;
  if(![near,transition].every(finite))throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_CAMERA');
  target.set([...center,near,transition,1,0,0],8);
}
