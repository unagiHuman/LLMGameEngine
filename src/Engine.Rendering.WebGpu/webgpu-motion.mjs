import { currentViewUniforms } from './webgpu-view.mjs';

const f=Math.fround, finite=x=>Number.isFinite(x)&&Number.isFinite(f(x));
const fail=code=>new Error(code);
export const motionTableFloatCount=44+32*20+17;
export const motionTableFloatCountFor=capacity=>44+capacity*20+17;
export function validateMotionFrame(frame){
  const m=frame.motion,b=m?.binding;
  const text=x=>typeof x==='string'&&x.trim().length>0&&x.length<=4096;
  const integer=(x,max)=>Number.isInteger(x)&&x>=0&&x<=max;
  if(!m||!b||Object.keys(m).sort().join()!=='binding,jitterPixels,resetReason'||Object.keys(b).sort().join()!=='assetHash,buildHash,renderEpoch,runId,simEpoch,tick'
    ||!text(b.runId)||!(/^[a-f0-9]{64}$/.test(b.buildHash))||!(/^[a-f0-9]{64}$/.test(b.assetHash))||!integer(b.tick,2147483647)||!integer(b.simEpoch,0xffffffff)||b.simEpoch===0||!integer(b.renderEpoch,0xffffffff)||b.renderEpoch===0
    ||m.resetReason!==null&&(typeof m.resetReason!=='string'||m.resetReason.length<1||m.resetReason.length>128)
    ||!Array.isArray(m.jitterPixels)||m.jitterPixels.length!==2||m.jitterPixels.some(x=>!finite(x)||Math.abs(x)>1))throw fail('WEBGPU_MOTION_CONTEXT');
  for(const i of frame.instances){const v=i.values;
    if(!text(i.sourceEntityId)||typeof i.motionIdentity!=='string'||!i.motionIdentity.trim()||i.motionIdentity.length>256||[v[3],v[7],v[11]].some(x=>x!==0)||v[15]!==1)throw fail('WEBGPU_MOTION_IDENTITY');
    inverse(v.slice(0,16));
  }
}
function inverse(m){
  const a=Array.from({length:4},(_,r)=>[...m.slice(r*4,r*4+4).map(f),...Array.from({length:4},(_,c)=>Number(r===c))]);
  for(let c=0;c<4;c++){let p=c;for(let r=c+1;r<4;r++)if(Math.abs(a[r][c])>Math.abs(a[p][c]))p=r;const d=a[p][c];if(d===0||!Number.isFinite(d))throw fail('WEBGPU_MOTION_WORLD');[a[c],a[p]]=[a[p],a[c]];for(let k=c+1;k<8;k++)a[c][k]/=d;a[c][c]=1;for(let r=0;r<4;r++)if(r!==c){const k=a[r][c];for(let j=c+1;j<8;j++)a[r][j]-=k*a[c][j];a[r][c]=0;}}
  const result=a.flatMap(r=>r.slice(4).map(f));if(!result.every(finite))throw fail('WEBGPU_MOTION_WORLD');return result;
}
function multiply(a,b){return Array.from({length:16},(_,i)=>{const r=i>>2,c=i%4;return f(f(f(f(a[r*4]*b[c])+f(a[r*4+1]*b[c+4]))+f(a[r*4+2]*b[c+8]))+f(a[r*4+3]*b[c+12]));});}
function appearance(frame,owner){
  const uniforms=[...owner.passes.values()].map(p=>[p.recipe.id,Object.entries(p.uniforms).filter(([k])=>!(p.recipe.historyClocks||[]).includes(k)&&!(p.recipe.numericHistoryInputs||[]).includes(k))]);
  const base=[frame.uniform.slice(16,32),frame.uniform[35],frame.uniform.slice(40,48),frame.instances.map(i=>[i.objectId,i.materialId,i.values.slice(28,36)]),uniforms];
  if(owner.shadows?.size)base.push(frame.instances.map(i=>[i.objectId,i.castShadow]));
  return JSON.stringify(base);
}
function appearanceDetails(frame,owner){
  const result={'light/camera':JSON.stringify([frame.uniform.slice(16,32),frame.uniform[35],frame.uniform.slice(40,48)])};
  for(const i of frame.instances)result['material '+i.materialId+' object '+i.objectId]=JSON.stringify(i.values.slice(28,36));
  if(owner.shadows?.size)result['shadow assignments']=JSON.stringify(frame.instances.map(i=>[i.objectId,i.castShadow]));
  for(const p of owner.passes.values())for(const [name,value] of Object.entries(p.uniforms))
    if(!(p.recipe.historyClocks||[]).includes(name)&&!(p.recipe.numericHistoryInputs||[]).includes(name))result['pass '+p.recipe.id+' uniform '+name]=JSON.stringify(value);
  return result;
}
/** Owned CPU metadata only. Mesh pixels and simulation state are never retained here. */
export function prepareMotionFrame(host,owner,frame){
  validateMotionFrame(frame);if(!host.sceneAssets)throw fail('WEBGPU_MOTION_SCENE_REQUIRED');
  const view=currentViewUniforms(frame,host.width,host.height),old=owner.motionPrevious;
  const definitions=host.sceneAssets.candidateMeshes?.definitions||host.sceneAssets.meshDefinitions,hashes=host.sceneAssets.candidateMeshes?.hashes||host.sceneAssets.motionMeshHashes;
  for(const mesh of definitions.values())if(mesh.fixedTopologyMotion&&(frame.instances.filter(i=>i.meshId===mesh.name).length!==1||owner.safe.has(mesh.name)))throw fail('WEBGPU_CPU_DEFORMATION_CONTRACT');
  const current={binding:structuredClone(frame.motion.binding),jitterPixels:frame.motion.jitterPixels.map(f),view:Array.from(view),appearance:appearance(frame,owner),appearanceDetails:appearanceDetails(frame,owner),
    objects:frame.instances.map(i=>{const definition=definitions.get(i.meshId),snapshot=definition?.fixedTopologyMotion?host.sceneAssets.cpuDeformationSnapshot?.(definition):null;return {objectId:i.objectId,sourceEntityId:i.sourceEntityId,motionIdentity:i.motionIdentity,crossfading:i.crossfade!=null,world:i.values.slice(0,16).map(f),meshId:i.meshId,meshHash:hashes.get(i.meshId),
      cpuDeformation:definition?.fixedTopologyMotion===true,
      positions:definition?.fixedTopologyMotion?(snapshot?.positions||definition.vertices.filter((_,k)=>k%8<3).map(f)):null,
      indices:definition?.fixedTopologyMotion?(snapshot?.indices||definition.indices.slice()):null,
      vertexHash:owner.manifest.gbuffer?owner.manifest.gbuffer.vertexArtifact.wgslSha256:host.sceneAssets.materials.get(i.materialId)?.program?owner.materialPrograms.get(host.sceneAssets.materials.get(i.materialId).program.definition.id)?.metadata.artifact.vertexWgslSha256:host.artifacts['forward-vertex'].manifest.wgslSha256,
      generated:owner.safe.has(i.meshId),worldGrid:structuredClone(owner.safe.get(i.meshId)?.worldGrid||null)};}).sort((a,b)=>a.objectId-b.objectId)};
  if(current.objects.some(i=>!i.meshHash||!i.vertexHash))throw fail('WEBGPU_MOTION_ASSET_IDENTITY');
  const a=current.binding,b=old?.binding;
  const fullReasons=['run-change','render-identity-change','simulation-discontinuity','geometry-correspondence-change'];
  const requestedFull=fullReasons.includes(frame.motion.resetReason);
  let reason=!old?'cold':requestedFull?frame.motion.resetReason:owner.pendingHistoryReset?.reason||frame.motion.resetReason;
  let bindingReset=false;
  const previous=new Map(old?.objects.map(o=>[o.objectId,o])||[]);
  const geometryReset=!!old&&current.objects.some(o=>{if(!o.worldGrid)return false;const p=previous.get(o.objectId);
    return !p||o.sourceEntityId!==p.sourceEntityId||o.motionIdentity!==p.motionIdentity||o.meshHash!==p.meshHash||o.vertexHash!==p.vertexHash
      ||JSON.stringify(o.worldGrid)!==JSON.stringify(p.worldGrid);});
  if(old){if(a.runId!==b.runId){reason='run-change';bindingReset=true;}else if(a.buildHash!==b.buildHash||a.assetHash!==b.assetHash||a.renderEpoch!==b.renderEpoch){reason='render-identity-change';bindingReset=true;}else if(a.simEpoch!==b.simEpoch||a.tick<b.tick){reason='simulation-discontinuity';bindingReset=true;}else if(geometryReset)reason='geometry-correspondence-change';else if(!reason&&current.view[40]!==old.view[40])reason='projection-mode-change';else if(!reason&&current.appearance!==old.appearance)reason='appearance-change';}
  const valid=!!old&&!reason,data=new Float32Array(motionTableFloatCountFor(host.sceneAssets.scene.instanceCapacity??32)),words=new Uint32Array(data.buffer);
  data.set(current.view.slice(0,16));data.set(old?.view.slice(24,40)||[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1],16);
  if(old){data.set(old.view.slice(16,19),32);data.set(old.view.slice(20,23),36);}data[35]=Number(valid);data[39]=current.objects.length;data[40]=host.width;data[41]=host.height;
  let matched=0;
  current.objects.forEach((o,i)=>{const offset=44+i*20,p=previous.get(o.objectId);words[offset]=o.objectId;
    if(valid&&p&&!o.crossfading&&!p.crossfading&&!o.cpuDeformation&&!p.cpuDeformation&&!o.generated&&!p.generated&&o.sourceEntityId===p.sourceEntityId&&o.motionIdentity===p.motionIdentity&&o.meshHash===p.meshHash&&o.vertexHash===p.vertexHash){const transform=multiply(inverse(o.world),p.world);if(transform.every(finite)){data[offset+1]=1;data.set(transform,offset+4);matched++;}}
  });
  let cpuDeclared=0,cpuMatched=0,cpuUploadBytes=0,zeroStreamUploads=0,zeroStreamUploadBytes=0,zeroStreamReuses=0;
  const resources=host.sceneAssets.candidateMeshes?.meshes||host.sceneAssets.meshes;
  for(const mesh of resources){
    const declared=current.objects.filter(o=>o.meshId===mesh.name&&o.cpuDeformation);
    // createMesh writes this exact stream with zeros. CPU deformation writes
    // invalidate the proof; replacement buffers never inherit an old proof.
    if(!declared.length&&owner.framePreparationCache?.enabled&&mesh.previousWorldZeroState?.buffer===mesh.previousWorld&&mesh.previousWorldZeroState.zero){zeroStreamReuses++;continue;}
    const data=new Float32Array(mesh.vertexCount*4);
    if(declared.length){
      cpuDeclared++;const o=declared[0],p=previous.get(o.objectId);
      const match=valid&&declared.length===1&&p?.cpuDeformation&&!o.generated&&!p.generated&&o.meshId===p.meshId
        &&o.sourceEntityId===p.sourceEntityId&&o.motionIdentity===p.motionIdentity&&o.vertexHash===p.vertexHash
        &&o.positions.length===p.positions.length&&o.indices.length===p.indices.length&&(host.sceneAssets.sameCpuDeformationIndices?.(o.indices,p.indices)===true||o.indices.every((value,index)=>value===p.indices[index]));
      if(match){for(let index=0;index<mesh.vertexCount;index++){
        const x=p.positions[index*3],y=p.positions[index*3+1],z=p.positions[index*3+2],w=p.world,offset=index*4;
        for(let c=0;c<3;c++)data[offset+c]=f(f(f(f(x*w[c])+f(y*w[4+c]))+f(z*w[8+c]))+w[12+c]);data[offset+3]=1;
      }if(!data.every(finite))throw fail('WEBGPU_CPU_DEFORMATION_WORLD');cpuMatched++;}
      else for(let index=3;index<data.length;index+=4)data[index]=-1;
      cpuUploadBytes+=data.byteLength;
    }
    host.device.queue.writeBuffer(mesh.previousWorld,0,data);
    mesh.previousWorldZeroState={buffer:mesh.previousWorld,zero:declared.length===0};
    if(!declared.length){zeroStreamUploads++;zeroStreamUploadBytes+=data.byteLength;}
  }
  const tail=44+current.objects.length*20;data.set(old?.view.slice(0,16)||[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1],tail);data[tail+16]=old?.view[40]||0;
  const changes=reason==='appearance-change'&&old?[...new Set([...Object.keys(old.appearanceDetails||{}),...Object.keys(current.appearanceDetails)])].filter(k=>old.appearanceDetails?.[k]!==current.appearanceDetails[k]).sort():[];
  return{current,data,discontinuity:!!old&&!!reason,appearanceCauses:changes.length?changes:reason==='appearance-change'?['appearance (details unavailable)']:[],
    fullHistoryReset:bindingReset||geometryReset||requestedFull,
    observation:{valid,resetReason:reason||'none',objectCount:current.objects.length,matchedObjects:matched,cpuDeformationDeclared:cpuDeclared,cpuDeformationMatched:cpuMatched,cpuDeformationUploadBytes:cpuUploadBytes,zeroStreamUploads,zeroStreamUploadBytes,zeroStreamReuses,currentViewProjection:current.view.slice(24,40),previousViewProjection:old?.view.slice(24,40)||null,currentJitterPixels:current.jitterPixels,previousJitterPixels:old?.jitterPixels||null}};
}
