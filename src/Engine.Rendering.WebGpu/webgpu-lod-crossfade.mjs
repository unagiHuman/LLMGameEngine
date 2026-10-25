const fail=()=>{throw new Error('WEBGPU_LOD_CROSSFADE');};
export function validateCrossfadeFrame(frame,scene,manifest){
  if(!scene?.lodCrossfadeEnabled){if(frame.instances.some(i=>Object.hasOwn(i,'crossfade')))fail();return;}
  if(frame.instances.length>2048||frame.instances.length*2>(scene.instanceCapacity??32)||scene.materials.some(m=>m.blend!=='Opaque')||scene.meshes.some(m=>m.fixedTopologyMotion))fail();
  if(manifest&&(!manifest.gbuffer||manifest.gbuffer.deformationResourceId||manifest.plan.layers?.length||manifest.plan.geometryInputs?.length))fail();
  const meshes=new Set(scene.meshes.map(m=>m.name));
  for(const i of frame.instances){
    if(!Object.hasOwn(i,'crossfade'))fail();const f=i.crossfade;if(f===null)continue;
    if(!f||Object.keys(f).sort().join(',')!=='previousMeshId,targetUsesLowerMask,weight'||!meshes.has(f.previousMeshId)||f.previousMeshId===i.meshId||!Number.isFinite(f.weight)||!Number.isFinite(Math.fround(f.weight))||f.weight<0||f.weight>1||typeof f.targetUsesLowerMask!=='boolean')fail();
  }
}
// Only the private raster list has repeated Object IDs. Original frame validation and resource ownership stay semantic.
export function crossfadeDrawFrame(frame,scene){
  if(!scene?.lodCrossfadeEnabled)return frame;
  const instances=[];
  for(const i of frame.instances){const f=i.crossfade;if(!f){instances.push(i);continue;}
    if(f.weight===0){instances.push({...i,meshId:f.previousMeshId});continue;}if(f.weight===1){instances.push(i);continue;}
    const split=Math.fround(f.targetUsesLowerMask?f.weight:1-f.weight),draw=(meshId,lower,upper,castShadow)=>{const values=i.values.slice();values[19]=lower;values[23]=upper;return {...i,meshId,values,castShadow};};
    const targetCasts=f.weight>.5||(f.weight===.5&&f.targetUsesLowerMask);
    instances.push(draw(f.previousMeshId,f.targetUsesLowerMask?split:0,f.targetUsesLowerMask?1:split,i.castShadow&&!targetCasts));
    instances.push(draw(i.meshId,f.targetUsesLowerMask?0:split,f.targetUsesLowerMask?split:1,i.castShadow&&targetCasts));
  }
  return {...frame,instances};
}
