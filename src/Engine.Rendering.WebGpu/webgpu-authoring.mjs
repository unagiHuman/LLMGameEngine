import {validateSortedAlpha,validateSortedAlphaFrame,prepareSortedAlpha,encodeSortedAlpha} from './webgpu-sorted-alpha.mjs';
import { colorFrameUpdates } from './webgpu-color-frame.mjs';
import { WebGpuRenderer } from './webgpu-renderer.mjs';
import {validateCrossfadeFrame,crossfadeDrawFrame} from './webgpu-lod-crossfade.mjs';
import { WebGpuPreparation } from './webgpu-preparation.mjs';
import {FramePreparationCache} from './webgpu-frame-preparation.mjs';
import {passUniformUpload} from './webgpu-uniform-preparation.mjs';
import {initializeHistoryStorage,resetHistoryStorage,planHistoryCopies,encodeHistoryCopies,commitHistoryCopies} from './webgpu-history-copy-reuse.mjs';
import {FrustumCullingFrame} from './webgpu-frustum-culling.mjs';
import {passTimestamps,CpuFrameTiming,ReceiptTiming,CompletionTiming,queueDoneMeasured,submitMeasured,readPassTimings,aggregateMeasurements,createMeasurement,releaseMeasurement} from './webgpu-measurement.mjs';
import { WebGpuSceneResources, validateScenePacket, validateForwardFrame, validateGrassFrame, validateSceneAgainstPlan, validateWorldGridPlan, validateWorldGridFrame, validateWorldGridScene, sceneInstanceCapacity, validateTexture } from './webgpu-scene.mjs';
import { currentViewUniforms } from './webgpu-view.mjs';
import { prepareMotionFrame, motionTableFloatCount, motionTableFloatCountFor, validateMotionFrame } from './webgpu-motion.mjs';
import { validatePassResourceLayout, passUniformByteSize, readOnlyArenaSlices, validatePostKernel } from './webgpu-resources.mjs';
import { ComputeReuseState, validateComputeReusePlan } from './webgpu-compute-reuse.mjs';
import {fixedFieldLodStride} from './webgpu-fixed-field-lod.mjs';
import {geometryDistanceLod,geometryDistanceLodResolve,geometryDistanceLodAnchors} from './webgpu-geometry-distance-lod.mjs';
import {GeometryTopologyRuntime,geometryTopologyBudget} from './webgpu-geometry-topology-runtime.mjs';
import {TemporalComputeRuntime,temporalComputeBudget,attachTemporalComputeGate} from './webgpu-temporal-runtime.mjs';
import { planTransientAllocation } from './webgpu-transient-allocation.mjs';
import {validateScreenTileMetadata,screenTileBudget,prepareScreenTilePass,encodeScreenTilePass,screenTileRecipe} from './webgpu-screen-tiles.mjs';
import { validateGBufferMetadata, checkGBufferLimits, prepareGBuffer, prepareGBufferMaterial, prepareGBufferLighting,
  encodeGBufferLighting, encodeGBufferGuides, gbufferDefaultGroup, gbufferSurfaceUvIdentityGroup, hasGBufferSurfaceUv, hasGBufferDeformation, rawGBufferAttachment, gbufferRasterMode } from './webgpu-gbuffer.mjs';
import {validateLayerMetadata,validateLayerFrame,selectedLayerObjects,prepareLayers,encodeLayerDepth} from './webgpu-layers.mjs';
import {planLayerRasterReuse,encodeLayerRasterSnapshot} from './webgpu-layer-raster-reuse.mjs';
import {validateLightingMetadata,prepareLightingBindings,lightingUniformBytes,stageSceneLights} from './webgpu-lighting.mjs';

import {validateCubeMetadata,checkCubeLimits,prepareCubes} from './webgpu-cubes.mjs';
import {validateShadowMetadata,shadowOwnedBytes,validateShadowFrame,prepareShadows,encodeShadows,commitShadows,shadowKinds,shadowView,shadowUniformValues,stageShadowValues,uploadShadowValues,acceptShadowValues,rollbackShadowValues} from './webgpu-shadows.mjs';
import {prepareGrassPopulation,encodeGrassPopulation,drawGrassPopulation,captureGrassPopulation} from './webgpu-grass-population.mjs';

const profile = 'render-authoring-webgpu-v1';
const finite = v => Number.isFinite(v) && Number.isFinite(Math.fround(v));
const fail = (code, detail = '') => new Error(code + (detail ? ': ' + detail : ''));
const channels = format => ({R32Float:1,Rg32Float:2,Rgba32Float:4})[format];
const extent = (e,w,h) => e.width>0&&e.height>0 ? [e.width,e.height]
  : [Math.ceil(w / 2 ** e.relativeLevel), Math.ceil(h / 2 ** e.relativeLevel)];
const clone = x => structuredClone(x);
const hash = async bytes => [...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
const encode = x => new TextEncoder().encode(x);
const same = (a,b) => JSON.stringify(a)===JSON.stringify(b);
// Pop in LIFO order before waiting. Both promises must settle before candidate
// cleanup, even when one pop throws/rejects; no scope is popped a second time.
async function popErrorScopePair(device,timing=null,label=null) {
  const pop=order=>{
    const measurement=timing?.completionDetails===true?new CompletionTiming(timing,'error-scope',label,order):null;
    let pending;
    try{pending=device.popErrorScope();measurement?.called();}
    catch(error){measurement?.settled('rejected',error);return Promise.reject(error);}
    if(!measurement)return Promise.resolve(pending);
    return Promise.resolve(pending).then(value=>{measurement.settled('fulfilled',value);return value;},error=>{measurement.settled('rejected',error);throw error;});
  };
  const results=await Promise.allSettled([pop(0),pop(1)]);
  for(const result of results)if(result.status==='rejected')throw result.reason;
  return results.map(result=>result.value);
}
// BEGIN private prevalidated Retained guard proof. No cross-frame numeric proof.
const prevalidatedGuardProofs=new WeakMap(),prevalidatedGuardFrames=new WeakMap();
const guardReuseOutputs=r=>[r.output,...(r.computePair?[r.computePair.secondResource]:[])];
const guardReuseKinds=new Set(['compute','copy','shader','tone','fxaa','gbuffer-lighting','gbuffer-layer']);
function preparePrevalidatedGuards(owner){
  prevalidatedGuardProofs.delete(owner);
  try{
    const allocation=owner.transientAllocation,steps=allocation?.steps;
    if(allocation?.recipe!=='webgpu-frame-transient-allocation-v1'||!Array.isArray(steps))return;
    const pre=steps.filter(s=>s.key==='prepass-validation'),final=steps.filter(s=>s.key==='final-validation');
    if(pre.length!==1||final.length!==1||pre[0].index>=final[0].index||pre[0].type!=='validation'||final[0].type!=='validation')return;
    const postWrites=new Set(),writers=new Map(),scheduled=[],tokens=[],artifacts=[],collections=[];
    for(let i=0;i<steps.length;i++){
      const s=steps[i];if(s.index!==i||!['pass','raster','builtin','validation','transient-guard','commit'].includes(s.type)||!Array.isArray(s.writes))return;
      if(s.type==='builtin'&&!['scene-extract','current-device-depth','gbuffer-guides','gbuffer-surface-uv','gbuffer-deformation'].includes(s.key)&&!s.key.startsWith('layer-depth:'))return;
      for(const id of s.writes){if(!owner.resources.has(id)||writers.has(id))return;writers.set(id,s);if(i>pre[0].index&&i<final[0].index)postWrites.add(id);}
      if(s.type==='pass')scheduled.push(s);
    }
    const preIds=new Set(owner.manifest.geometryPrepassIds),passes=[...owner.passes.values()],ordered=[...passes.filter(p=>preIds.has(p.recipe.id)),...passes.filter(p=>!preIds.has(p.recipe.id))];
    if(ordered.length!==scheduled.length)return;
    const remember=(object,key)=>tokens.push([object,key,object[key]]);
    for(const key of ['compute','group','current','binding','beginGuard','encodeGuard'])remember(owner,key);
    const artifact=(a,writable)=>{
      if(!a||!Array.isArray(a.bindings))return false;
      const bindings=a.bindings.map(b=>({b,group:b.group,binding:b.binding,kind:b.kind}));
      if(bindings.some(b=>!['storage-buffer','read-only-storage-buffer','uniform-buffer','sampled-texture'].includes(b.kind)||b.kind==='storage-buffer'&&!writable(b)))return false;
      artifacts.push({a,array:a.bindings,bindings});return true;
    };
    for(let i=0;i<ordered.length;i++){
      const p=ordered[i],r=p.recipe,s=scheduled[i],outs=guardReuseOutputs(r);
      if(!guardReuseKinds.has(r.kind)||s.passId!==r.id||outs.length!==s.writes.length||outs.some((id,k)=>id!==s.writes[k])
        ||(preIds.has(r.id)?s.index>=pre[0].index:s.index<=pre[0].index||s.index>=final[0].index))return;
      for(const key of ['recipe','metadata','pipeline','geometryAnchorPipeline','geometryResolvePipeline','screenTiles','arena'])remember(p,key);
      for(const key of ['artifact','geometryDistanceLodAnchors','geometryDistanceLodResolve'])remember(p.metadata,key);
      for(const key of ['id','kind','output','computePair'])remember(r,key);
      if(r.computePair)remember(r.computePair,'secondResource');
      const lighting=['gbuffer-lighting','gbuffer-layer'].includes(r.kind),write=b=>b.group===0&&(lighting?b.binding===0:b.binding===2||b.binding===4&&!!r.computePair);
      if(!['copy','tone'].includes(r.kind)&&!artifact(p.metadata.artifact,write))return;
      for(const name of ['geometryDistanceLodAnchors','geometryDistanceLodResolve'])if(p.metadata[name]&&!artifact(p.metadata[name],write))return;
      if(p.screenTiles){
        for(const key of ['products','privateGroups','finalizeGroup'])remember(p.screenTiles,key);
        for(const name of ['classifier','active','finalizer']){
          const product=p.screenTiles.products?.[name];if(!product||!artifact(product.artifact,b=>name==='finalizer'?b.group===0&&b.binding===0:write(b)||name==='classifier'&&b.group===1&&b.binding===0))return;
          remember(p.screenTiles.products,name);
          remember(product,'pipeline');remember(product,'artifact');
        }
      }
    }
    remember(owner,'topology');remember(owner,'temporal');
    if(owner.topology){
      for(const key of ['entries','readers']){remember(owner.topology,key);const map=owner.topology[key];collections.push({map,entries:[...map]});}
      for(const key of ['compute','bindReader','hasReader','encodeValidation','encodeGather','drawMesh'])remember(owner.topology,key);
      for(const e of owner.topology.entries.values())if(e.proof.recipe!=='gtlod1')return;
      for(const reader of owner.topology.readers.values()){
        if(reader.metadata.proof.recipe!=='gtreader1'||!artifact(reader.metadata.artifact,b=>b.group===0&&(b.binding===2||b.binding===4&&!!reader.pass?.recipe.computePair)))return;
        remember(reader,'pipeline');
      }
    }
    if(owner.temporal)for(const key of ['encode','pack','note'])remember(owner.temporal,key);
    const resources=[...owner.resources].map(([id,r])=>({id,r,width:r.width,height:r.height,channels:r.channels,bytes:r.bytes,lifetime:r.lifetime,history:!!r.history,pair:[r.front,r.back]}));
    const declared=new Map(allocation.resources?.map(r=>[r.resource,r]));
    if(declared.size!==resources.length||resources.some(s=>{const d=declared.get(s.id);return !Number.isSafeInteger(s.bytes)||s.bytes<4||s.bytes%4||!d||d.width!==s.width||d.height!==s.height||d.bytes!==s.bytes||d.lifetime!==(s.history?'History':s.lifetime);}))return;
    const candidates=resources.filter(s=>!s.history&&s.lifetime==='Retained'&&s.pair[0]!==s.pair[1]&&writers.get(s.id)?.index<pre[0].index
      &&owner.guardInputs.some(x=>x.id===s.id&&!x.safe&&x.r===s.r));
    for(const s of candidates){s.guard=owner.guardInputs.find(x=>x.id===s.id&&!x.safe&&x.r===s.r);for(const key of ['id','r','safe','params'])remember(s.guard,key);}
    const logicalPairs=new Set(resources.flatMap(s=>s.pair)),privateOrigins=new Set([...owner.owned].filter(b=>!logicalPairs.has(b)));
    prevalidatedGuardProofs.set(owner,{allocation,resources,passes,postWrites,candidates,tokens,artifacts,collections,privateOrigins});
  }catch{/* Unsupported optional execution shape retains the original full guard. */}
}
function prevalidatedGuardShape(owner,proof){
  if(!proof||prevalidatedGuardProofs.get(owner)!==proof||owner.disposed||owner.transientAllocation!==proof.allocation||owner.resources.size!==proof.resources.length||owner.passes.size!==proof.passes.length)return false;
  if(proof.tokens.some(([o,k,v])=>o[k]!==v))return false;
  if(proof.collections.some(({map,entries})=>map.size!==entries.length||entries.some(([k,v])=>map.get(k)!==v)))return false;
  for(const {a,array,bindings} of proof.artifacts)if(a.bindings!==array||array.length!==bindings.length||bindings.some((s,i)=>array[i]!==s.b||s.b.group!==s.group||s.b.binding!==s.binding||s.b.kind!==s.kind))return false;
  for(const p of proof.passes)if(owner.passes.get(p.recipe.id)!==p)return false;
  return proof.candidates.every(s=>owner.guardInputs.includes(s.guard))&&proof.resources.every(s=>{const r=owner.resources.get(s.id);return r===s.r&&r.width===s.width&&r.height===s.height&&r.channels===s.channels&&r.bytes===s.bytes&&r.lifetime===s.lifetime&&!!r.history===s.history
    &&(s.history||s.pair.includes(r.front)&&s.pair.includes(r.back)&&(s.pair[0]===s.pair[1]?r.front===r.back:r.front!==r.back));});
}
function capturePrevalidatedGuards(owner,ids){
  const proof=prevalidatedGuardProofs.get(owner),capture={proof,records:[],reason:'proof-unavailable'};
  try{
    if(!prevalidatedGuardShape(owner,proof))return capture;
    for(const s of proof.candidates){
      if(!ids.has(s.id))continue;const buffer=owner.current(s.id);
      if(!s.pair.includes(buffer)||!owner.owned.has(buffer)||!Number.isSafeInteger(buffer.size)||buffer.size<s.bytes)continue;
      capture.records.push({...s,buffer});
    }
    capture.reason='available';
  }catch{capture.records=[];}
  return capture;
}
function filterPrevalidatedGuards(owner,capture,ids){
  const result={ids,observation:{recipe:'webgpu-prevalidated-retained-guards-v1',skippedResources:[],skippedBytes:0,skippedDispatches:0,reason:capture?.reason||'proof-unavailable'}};
  try{
    const proof=capture?.proof;if(capture?.reason!=='available'||!prevalidatedGuardShape(owner,proof)){result.observation.reason='proof-unavailable-or-changed';return result;}
    // Logical post writers include both sides even when their compute was reused.
    // All remaining buffer writes belong to the closed engine-private paths below.
    const writes=new Set(),add=b=>{if(b)writes.add(b);},post=proof.postWrites;
    for(const id of post){const r=owner.resources.get(id);if(!r)return result;add(r.front);add(r.back);add(r.initial);}
    add(owner.receipt);add(owner.receiptRead);add(owner.guardScratch);add(owner.readOnlyArena);add(owner.motionTable);
    for(const p of owner.passes.values()){add(p.values);add(p.params);add(p.screenTiles?.control);}
    for(const item of owner.temporal?.cache.values()||[]){add(item.front);add(item.back);add(item.uniform);}
    // Gather follows the raw prepass guard. A malformed private-buffer alias must
    // not turn a receipt about the earlier bytes into a proof about gathered bytes.
    for(const state of owner.topology?.pending?.records||[])for(const key of ['selected','lookup','csr','index','vertex','previousWorld','params'])add(state.record[key]);
    for(const entry of owner.topology?.entries.values()||[])add(entry.args);
    for(const safe of owner.safe.values()){add(safe.front);add(safe.back);}
    add(owner.gbuffer?.view);
    for(const layer of owner.layers.values()){
      if(!post.has(layer.metadata.depthResource)){result.observation.reason='unknown-layer-writer';return result;}add(layer.surface.view);
    }
    if(owner.gbuffer)for(const id of [owner.gbuffer.metadata.guidesResourceId,owner.gbuffer.metadata.surfaceUvResourceId,owner.gbuffer.metadata.deformationResourceId]){
      if(id&&owner.resources.has(id)&&!post.has(id)){result.observation.reason='unknown-gbuffer-writer';return result;}
    }
    if(!owner.gbuffer&&owner.resources.has('extracted')&&!post.has('extracted')){result.observation.reason='unknown-extract-writer';return result;}
    const aliases=new Map(),count=b=>{if(b)aliases.set(b,(aliases.get(b)||0)+1);};
    for(const r of owner.resources.values()){count(r.front);if(r.back!==r.front)count(r.back);if(r.initial)count(r.initial);}
    const filtered=new Set(ids);
    for(const s of capture.records){
      if(!ids.has(s.id)||owner.current(s.id)!==s.buffer||!owner.owned.has(s.buffer)||!Number.isSafeInteger(s.buffer.size)||s.buffer.size<s.bytes||proof.privateOrigins.has(s.buffer)||writes.has(s.buffer)||(aliases.get(s.buffer)||0)!==1)continue;
      filtered.delete(s.id);result.observation.skippedResources.push(s.id);result.observation.skippedBytes+=s.bytes;
    }
    result.ids=filtered;result.observation.skippedDispatches=result.observation.skippedResources.length;
    result.observation.reason=result.observation.skippedDispatches?'prepass-receipt-gated':'no-eligible-output';
  }catch{result.ids=ids;result.observation={...result.observation,skippedResources:[],skippedBytes:0,skippedDispatches:0,reason:'unknown-writer-shape'};}
  return result;
}
// END private prevalidated Retained guard proof.
export async function loadAuthoringManifest(url) {
  const response=await fetch(url);if(!response.ok)throw fail('WEBGPU_AUTHORING_FETCH',String(url));
  const bytes=await response.arrayBuffer();if(bytes.byteLength>33554432)throw fail('WEBGPU_AUTHORING_MANIFEST_BOUNDS');
  const manifest=JSON.parse(new TextDecoder().decode(bytes));if(bytes.byteLength>(manifest.plan?.resourceProfile==='BoundedComposition'?33554432:8388608))throw fail('WEBGPU_AUTHORING_MANIFEST_BOUNDS');return manifest;
}
export async function validateManifest(m) {
  if(!m||encode(JSON.stringify(m)).length>(m.plan?.resourceProfile==='BoundedComposition'?33554432:8388608)||m.schemaVersion!==1||m.profile!==profile||m.transactionOwnedByteBudget!==(m.plan?.resourceProfile==='BoundedComposition'?2147483648:268435456))throw fail('WEBGPU_AUTHORING_MANIFEST');
  if(typeof m.planCanonicalJson!=='string'||await hash(encode(m.planCanonicalJson))!==m.planSha256||!same(JSON.parse(m.planCanonicalJson),m.plan))throw fail('WEBGPU_AUTHORING_PLAN_HASH');
  const metadata={geometryPrepassIds:m.geometryPrepassIds,passes:m.passes};if(m.materialPrograms)metadata.materialPrograms=m.materialPrograms;
  if(m.gbuffer)metadata.gbuffer=m.gbuffer;
  if(m.layers)metadata.layers=m.layers;
  if(m.lightingBindings)metadata.lightingBindings=m.lightingBindings;
  if(m.textures)metadata.textures=m.textures;
  if(m.cubes)metadata.cubes=m.cubes;
  if(m.shadows)metadata.shadows=m.shadows;
  if(m.shadowBindings)metadata.shadowBindings=m.shadowBindings;
  if(m.cubeBindings)metadata.cubeBindings=m.cubeBindings;
  if(typeof m.executionMetadataJson!=='string'||await hash(encode(m.executionMetadataJson))!==m.executionMetadataSha256||!same(JSON.parse(m.executionMetadataJson),metadata))throw fail('WEBGPU_AUTHORING_METADATA_HASH');
  const p=m.plan;
  if(![1,2,3,4,5,6,7,8,9,10,11,12].includes(p.schemaVersion)||!['forward-v1','deferred-surface-v1'].includes(p.geometry)||!Array.isArray(p.passes)||p.passes.length>(p.resourceProfile==='BoundedComposition'?32:24)||m.passes.length!==p.passes.length||(p.buffers||[]).length>24||(p.histories||[]).length>4||(p.geometryInputs||[]).length>16)throw fail('WEBGPU_AUTHORING_PLAN');
  if(new Set(p.passes.map(r=>r.id)).size!==p.passes.length||new Set(m.passes.map(a=>a.id)).size!==m.passes.length)throw fail('WEBGPU_AUTHORING_PASS_ID');
  const cubes=await validateCubeMetadata(m);
  await validateShadowMetadata(m);
  await validateLightingMetadata(m);
  await validateGBufferMetadata(m);
  await validateLayerMetadata(m);
  if((m.textures||[]).length!==(p.textures||[]).length||(m.textures||[]).length>32)throw fail('WEBGPU_AUTHORING_TEXTURES');
  for(const t of m.textures||[]){
    const declaration=p.textures.find(r=>r.resource===t.resource&&r.id===t.id),texture=clone(t.texture);
    if(!declaration||declaration.contentSha256!==texture.contentSha256)throw fail('WEBGPU_AUTHORING_TEXTURES');await validateTexture(texture,false);
    const payload=new Uint8Array(24+texture.decoded[0].length),header=new DataView(payload.buffer);
    payload.set([70,84,88,50]);[texture.width,texture.height,Number(texture.colorSpace==='Data'),Number(texture.filter==='Linear'),Number(texture.address==='Repeat')|(texture.mips.length>1?256:0)].forEach((value,i)=>header.setInt32(4+i*4,value,true));payload.set(texture.decoded[0],24);
    if(typeof declaration.payloadBase64!=='string'||btoa(Array.from(payload,b=>String.fromCharCode(b)).join(''))!==declaration.payloadBase64)throw fail('WEBGPU_AUTHORING_TEXTURE_OWNERSHIP');
  }
  const producer=new Map(),seen=new Set(['dummy','extracted','depth','objectId',...cubes.map(a=>a.resource),...(p.shadows||[]).map(a=>a.resource),...(p.histories||[]).map(h=>h.resource),...(p.textures||[]).map(t=>t.resource)]);
  if(m.gbuffer){seen.add('gbuffer-'+m.gbuffer.id);seen.add(m.gbuffer.guidesResourceId);if(hasGBufferSurfaceUv(m))seen.add(m.gbuffer.surfaceUvResourceId);if(hasGBufferDeformation(m))seen.add(m.gbuffer.deformationResourceId);for(const a of m.gbuffer.layout.attachments)seen.add('gbuffer-'+m.gbuffer.id+'-'+a.id);}
  for(const layer of p.layers||[]){seen.add('layer-gbuffer-'+layer.id);seen.add(layer.depthResource);}
  for(let i=0;i<p.passes.length;i++){
    const r=p.passes[i],a=m.passes[i];
    if(a.id!==r.id||a.kind!==r.kind||producer.has(r.output)||!['shader','compute','copy','tone','fxaa','gbuffer-lighting','gbuffer-layer','sorted-alpha-layer'].includes(r.kind)||!!a.artifact!==!!(r.kind!=='sorted-alpha-layer'&&r.program||r.kind==='fxaa'))throw fail('WEBGPU_AUTHORING_PASS',r.id);
    if(!['gbuffer-lighting','gbuffer-layer','sorted-alpha-layer'].includes(r.kind))validatePostKernel(r,a);
    if(r.kind==='fxaa'&&(!['shader','tone','fxaa'].includes(producer.get(r.input)?.kind)||producer.get(r.input)?.outputSpace!=='SrgbColor'))throw fail('WEBGPU_POST_KERNEL_ABI');
    for(const id of [r.input,r.auxiliaryInput,...Object.values(r.samples||{}).map(s=>s.resource)].filter(Boolean))if(!seen.has(id))throw fail('WEBGPU_AUTHORING_DEPENDENCY',id);
    producer.set(r.output,r);seen.add(r.output);if(r.computePair){producer.set(r.computePair.secondResource,r);seen.add(r.computePair.secondResource);}
    if(!same(Object.keys(r.uniforms||{}).sort(),a.uniforms.map(u=>u.name).sort())||a.uniforms.some(u=>!Number.isInteger(u.offset)||u.offset<0||r.uniforms[u.name].length!==u.count||!r.uniforms[u.name].every(finite)))throw fail('WEBGPU_AUTHORING_UNIFORM_METADATA',r.id);
    validateSortedAlpha(r,a,m);
    const layout=r.kind==='sorted-alpha-layer'?null:validatePassResourceLayout(r,a);
    validateScreenTileMetadata(r,a);
    if(a.samples.length!==Object.keys(r.samples||{}).length||a.samples.some((s,j)=>!same(r.samples[s.name],{kind:s.kind,resource:s.resource,semantic:s.semantic,filter:s.filter,address:s.address})||s.binding!==(layout?layout.samples[j].binding:5+j)||s.uniformOffset!==a.uniformFloatCount+j*16||s.metadataFloats!==16))throw fail('WEBGPU_AUTHORING_SAMPLE_METADATA',r.id);
    if(a.samples.some(s=>s.kind==='motion2D')!==(a.motionTableBinding!==undefined))throw fail('WEBGPU_MOTION_ABI');
    if(a.motionTableBinding!==undefined&&a.previousViewRay!==(r.program.nodes.some(n=>['PreviousViewIncidentDirection','PreviousViewIncidentValid'].includes(n.operation))))throw fail('WEBGPU_MOTION_ABI');
    if(a.samples.some(s=>s.kind==='motion2D'&&(s.resource!=='objectId'||s.filter!=='Nearest'||s.address!=='Clamp'||s.semantic!=='None'))||a.motionTableBinding!==undefined&&(a.motionTableBinding!==(layout?layout.motionTableBinding:5+a.samples.length)||!a.samples.some(s=>s.kind==='motion2D'))||!a.samples.some(s=>s.kind==='motion2D')&&a.motionTableBinding!==undefined)throw fail('WEBGPU_MOTION_ABI');
    if(![0,24,44].includes(a.viewUniformFloatCount||0)||a.samples.some(s=>s.kind==='depth2D'&&(s.resource!=='depth'||s.filter!=='Nearest'||s.address!=='Clamp'||s.semantic!=='None')))throw fail('WEBGPU_VIEW_ABI');
    for(const s of a.samples)if(s.kind==='identityDepth2D'&&(p.schemaVersion!==12||s.resource!=='depth'||s.semantic!=='None'||s.filter!=='Nearest'||s.address!=='Clamp'))throw fail('WEBGPU_IDENTITY_ABI');
    for(const s of a.samples)if(s.kind==='texture2D'){
      const owned=m.textures?.find(t=>t.resource===s.resource)?.texture;
      if(owned){if(s.semantic!==(owned.colorSpace==='Srgb'?'LinearColor':'None')||s.filter!==owned.filter||s.address!==owned.address)throw fail('WEBGPU_AUTHORING_TEXTURE_SAMPLE');}
      else if(!m.gbuffer?.layout.attachments.some(t=>s.resource==='gbuffer-'+m.gbuffer.id+'-'+t.id)||s.semantic!=='None'||s.filter!=='Nearest'||s.address!=='Clamp')throw fail('WEBGPU_AUTHORING_ATTACHMENT_SAMPLE');
    }
  }
  validateComputeReusePlan(p,m.passes);
  validateWorldGridPlan(p);
  if(p.geometryInputs?.some(g=>g.worldGrid)&&(!hasGBufferSurfaceUv(m)||!m.passes.some(a=>a.motionTableBinding!==undefined)))throw fail('WEBGPU_WORLD_GRID_ABI');
  const histories=p.histories||[];
  if(new Set(histories.map(h=>h.id)).size!==histories.length||new Set(histories.map(h=>h.resource)).size!==histories.length)throw fail('WEBGPU_AUTHORING_HISTORY_SCOPE');
  for(const h of histories){
    if(h.resetScope==='PreserveAppearance')throw fail('WEBGPU_HISTORY_PRESERVE_APPEARANCE_UNSUPPORTED',h.id);
    if(!['Shared','View'].includes(h.resetScope)||h.appearanceScope!=='AllAppearance'||!Array.isArray(h.initial)||h.initial.length!==4||!h.initial.every(finite)||!seen.has(h.source))throw fail('WEBGPU_AUTHORING_HISTORY_SCOPE');
    const output=(p.buffers||[]).find(b=>b.resource===h.source);
    if(output?output.format!=='Rgba32Float'||!same(output.extent,h.extent):h.source!=='extracted'&&!producer.has(h.source)||h.extent.width!==0||h.extent.height!==0||h.extent.relativeLevel!==0)throw fail('WEBGPU_AUTHORING_HISTORY_EXTENT');
  }
  for(const r of p.passes){
    for(const name of [...(r.historyClocks||[]),...(r.numericHistoryInputs||[])])if(!Object.hasOwn(r.uniforms||{},name))throw fail('WEBGPU_AUTHORING_HISTORY_UNIFORM');
    if(!(r.numericHistoryInputs||[]).length)continue;
    const state=Object.values(r.samples||{}).map(s=>histories.find(h=>h.resource===s.resource)).filter(Boolean);
    if(r.kind!=='compute'||r.outputSpace!=='None'||!state.some(h=>h.space==='None')||state.some(h=>h.resetScope==='View')||histories.some(h=>h.space!=='None'&&h.resetScope!=='View'))throw fail('WEBGPU_AUTHORING_HISTORY_SCOPE');
  }
  const layerInputs=new Set((p.layers||[]).flatMap(l=>[l.depthResource,'layer-gbuffer-'+l.id]));
  const closure=new Set(),visit=id=>{const r=producer.get(id);if(!r){if(!seen.has(id)||id==='extracted'||id==='depth'||id==='objectId'||id===m.gbuffer?.guidesResourceId||id===m.gbuffer?.surfaceUvResourceId||id===m.gbuffer?.deformationResourceId||m.gbuffer?.layout.attachments.some(a=>id==='gbuffer-'+m.gbuffer.id+'-'+a.id)||id==='gbuffer-'+m.gbuffer?.id||layerInputs.has(id)||p.shadows?.some(s=>s.resource===id))throw fail('WEBGPU_AUTHORING_GEOMETRY_DEPENDENCY',id);return;}if(closure.has(r.id))return;if(!['compute','copy'].includes(r.kind))throw fail('WEBGPU_AUTHORING_GEOMETRY_DEPENDENCY',id);closure.add(r.id);for(const x of [r.input,r.auxiliaryInput,...Object.values(r.samples||{}).map(s=>s.resource)].filter(Boolean))visit(x);};
  for(const g of p.geometryInputs||[])visit(g.resource);
  if(p.passes.some(r=>closure.has(r.id)&&r.updateMode==='WhenInputsChange'))throw fail('WEBGPU_AUTHORING_GEOMETRY_DEPENDENCY');
  for(const f of p.materialInputs||[]){const b=(p.buffers||[]).find(b=>b.resource===f.resource);if(!b||b.format!=='Rgba32Float'||b.lifetime!=='Retained'||b.extent.width!==f.width||b.extent.height!==f.height)throw fail('WEBGPU_MATERIAL_FIELD_BINDING');visit(f.resource);}
  if(!same(m.geometryPrepassIds,p.passes.filter(r=>closure.has(r.id)).map(r=>r.id)))throw fail('WEBGPU_AUTHORING_PREPASS_METADATA');
  if((m.materialPrograms||[]).length!==(p.materialPrograms||[]).length||(m.materialPrograms||[]).length>8)throw fail('WEBGPU_MATERIAL_METADATA');
  if(!same((m.materialPrograms||[]).map(a=>a.id).sort(),(p.materialPrograms||[]).map(a=>a.id).sort())||new Set((m.materialPrograms||[]).map(a=>a.id)).size!==(m.materialPrograms||[]).length)throw fail('WEBGPU_MATERIAL_METADATA');
  for(const a of m.materialPrograms||[]){const r=p.materialPrograms.find(r=>r.id===a.id),resources=r?.fragment.resources||[];
    if(!r||![320,384].includes(a.uniformByteCount)||a.uniformByteCount!==(a.fields.length?384:320)||a.textures.length>4||a.fields.length>4||a.uniforms.length>16||!same(a.textures.map(t=>t.name),resources.filter(t=>t.kind==='texture2D').map(t=>t.name))||!same(a.fields,resources.filter(t=>t.kind==='storageBuffer').map(t=>t.name).sort())||a.artifact.entryPoint!==(!p.passes.some(pass=>pass.kind==='sorted-alpha-layer'&&pass.id===a.id)&&m.gbuffer?(hasGBufferSurfaceUv(m)?'fragmentGBufferBaseMain':'fragmentGBufferMain'):'fragmentHdrMain'))throw fail('WEBGPU_MATERIAL_METADATA');
    const lightResources=resources.filter(r=>r.kind==='sceneLights'),lightBindings=a.artifact.bindings.filter(b=>b.group===2&&b.binding===6);
    if(lightResources.length>1||lightResources.some(r=>r.name!=='sceneLights'||r.type!=='Float3'||r.semantic!=='LinearColor')||(lightResources.length?(lightResources.length!==1||a.lightingUniformByteCount!==1040||lightBindings.length!==1||lightBindings[0].kind!=='uniform-buffer'||lightBindings[0].minBindingSize!==1040):(a.lightingUniformByteCount!==undefined||lightBindings.length!==0)))throw fail('WEBGPU_MATERIAL_LIGHTING_METADATA');
    const fixed=new Set(['sampled','factor','uv','metallic','roughness','worldNormal','worldPosition','worldTangent','worldBitangent','worldViewDirection']),counts={Bool:1,Float:1,Float2:2,Float3:3,Float4:4};
    const uniforms=r.fragment.nodes.filter(n=>n.operation==='Uniform'&&!fixed.has(n.name)).sort((a,b)=>a.name<b.name?-1:a.name>b.name?1:0).map(n=>({name:n.name,type:n.type,count:counts[n.type]}));
    if(!same(a.uniforms,uniforms)||a.textures.some((t,i)=>t.semantic!==resources.filter(r=>r.kind==='texture2D')[i].semantic))throw fail('WEBGPU_MATERIAL_METADATA');
    const shadows=resources.filter(r=>shadowKinds.has(r.kind)).map(r=>({name:r.name,kind:r.kind}));
    if(!same(a.shadows||[],shadows)||shadows.length>1||shadows.length&&(!m.gbuffer||a.shadowUniformByteCount!==(shadows[0].kind.includes('Cascades')?384:80)))throw fail('WEBGPU_MATERIAL_SHADOW_METADATA');
  }
  return cubes;
}
function drawSceneRaster(host,owner,raster,frame,uv=false,context=null,deformation=false,culling=null,selected=null){
  const surface=context?.surface||owner.gbuffer,defaultProgram=deformation?surface.default.deformation:uv?surface.default.surfaceUv:surface?.default;
  const defaultPipeline=defaultProgram?.pipeline||host.forward;
  raster.setPipeline(defaultPipeline);raster.setBindGroup(0,host.frameGroup);raster.setBindGroup(1,host.materialGroup);
  let grassInstances=0,grassDrawCalls=0;
  for(let i=0;i<frame.instances.length;i++){
    const x=frame.instances[i];if(owner.plan.passes.some(p=>p.kind==='sorted-alpha-layer')&&owner.host.sceneAssets.scene.materials.some(m=>m.id===x.materialId&&['AlphaBlend','AlphaAdditive'].includes(m.blend)))continue;if((selected||context?.selected)&&!(selected||context.selected).has(x.objectId))continue;
    const mesh=host.meshes.find(m=>m.name===x.meshId),asset=host.sceneAssets?.materials.get(x.materialId);
    const material=asset?.program?(surface?.materialPrograms||owner.materialPrograms).get(asset.program.definition.id):null,program=deformation?material?.deformation:uv?material?.surfaceUv:material;
    if(asset?.program&&!program)throw fail('WEBGPU_MATERIAL_PROGRAM_BINDING');
    if(culling&&x.values[27]!==1&&!culling.frame.submit(culling.view,x,mesh))continue;
    raster.setPipeline(program?.pipeline||defaultPipeline);raster.setBindGroup(0,host.frameGroup);raster.setBindGroup(1,asset?.group||host.materialGroup);
    if(program)raster.setBindGroup(2,owner.materialGroup(asset,program));else if(surface)raster.setBindGroup(2,gbufferDefaultGroup(owner,uv,surface,deformation));
    if(uv||deformation)raster.setBindGroup(3,gbufferSurfaceUvIdentityGroup(owner,program||defaultProgram,context?.ids||host.ids));
    const topologyMesh=owner.topology?.drawMesh(x.meshId);
    let count=1;if(x.values[27]===1&&host.options.batchGpuGrass!==false&&!uv&&!deformation&&!selected&&!context?.selected)while(i+count<frame.instances.length){const n=frame.instances[i+count];if(n.values[27]!==1||n.meshId!==x.meshId||n.materialId!==x.materialId)break;count++;}
    raster.setVertexBuffer(0,topologyMesh?.vertex||owner.safe.get(x.meshId)?.back||mesh.vertex);raster.setVertexBuffer(1,host.instances,i*160,count*160);
    if(surface?.metadata.deformationResourceId)raster.setVertexBuffer(2,topologyMesh?.previousWorld||mesh.previousWorld);
    raster.setIndexBuffer(topologyMesh?.index||mesh.index,'uint32');raster.drawIndexed(topologyMesh?.count??mesh.count,count);
    if(x.values[27]===1){grassInstances+=count;grassDrawCalls++;}i+=count-1;
  }
  if(owner.grassPopulation&&!uv&&!deformation){grassDrawCalls+=drawGrassPopulation(owner,raster,0,host.frameGroup);grassInstances=-1;}
  raster.end();
  if(!uv&&!deformation)host.report.gpuGrass={...host.report.gpuGrass,colorInstances:grassInstances,colorDrawCalls:grassDrawCalls,batching:host.options.batchGpuGrass!==false};
}
/** One coherent full MRT when supported, otherwise the exact owned replay path. */
export function encodeSceneGBufferRaster(host,owner,encoder,frame,timing=null,context=null,culling=null,options={}){
  const g=context?.surface||owner.gbuffer,layer=context?.metadata.id,load=options.load===true;
  const textures=g.rasterMode==='full'?[...g.planes,g.surfaceUv,...(g.deformation?[g.deformation]:[])]:g.planes;
  const color=t=>({view:t.createView(),loadOp:load?'load':'clear',storeOp:'store',...(load?{}:{clearValue:[0,0,0,0]})});
  const colorAttachments=textures.map(color);
  colorAttachments.push(color(context?.ids||host.ids));
  const depth=t=>({view:t.createView(),depthLoadOp:load?'load':'clear',depthStoreOp:'store',...(load?{}:{depthClearValue:1})});
  const primaryLabel=options.label||(layer?'layer-'+layer+'-gbuffer':'common-gbuffer');
  const primary=encoder.beginRenderPass({label:primaryLabel,...host.timestamps(timing,primaryLabel,layer?'layer-raster':'raster'),colorAttachments,depthStencilAttachment:depth(context?.rasterDepth||host.depth)});
  drawSceneRaster(host,owner,primary,frame,false,context,false,culling,options.selected);
  if(g.surfaceUv&&g.rasterMode!=='full'){
    const auxiliary=g.rasterMode==='auxiliary',outputs=auxiliary?[g.surfaceUv,g.deformation]:[g.surfaceUv];
    const label=(layer?'layer-'+layer:'common-gbuffer')+(auxiliary?'-auxiliary':'-surface-uv');
    const raster=encoder.beginRenderPass({label,...host.timestamps(timing,label,layer?'layer-raster':'raster'),
      colorAttachments:outputs.map(color),depthStencilAttachment:depth(g.surfaceUvDepth)});
    drawSceneRaster(host,owner,raster,frame,true,context,false,culling,options.selected);
  }
  if(g.deformation&&g.rasterMode!=='full'&&g.rasterMode!=='auxiliary'){
    const label=(layer?'layer-'+layer:'common-gbuffer')+'-deformation';
    const raster=encoder.beginRenderPass({label,...host.timestamps(timing,label,layer?'layer-raster':'raster'),
      colorAttachments:[color(g.deformation)],depthStencilAttachment:depth(g.deformationDepth)});
    drawSceneRaster(host,owner,raster,frame,false,context,true,culling,options.selected);
  }
}
const transientSettings=options=>({enabled:options?.shareTransientResources!==false,externalResources:options?.externalTransientResources||[],compactColourResources:options?.compactColourResources===undefined?false:options.compactColourResources,externalColourResources:options?.externalColourResources===undefined?[]:options.externalColourResources});
const topologySetting=options=>{const value=options?.geometryTopologyLod===undefined?false:options.geometryTopologyLod;if(typeof value!=='boolean')throw fail('WEBGPU_GEOMETRY_TOPOLOGY_SETTING');return value;};
export function allocationBudget(m,w,h,device,sceneBytes=0,cubes=[],enforce=true,transientOptions={},temporalOptions={},screenTileClassification=false,geometryTopologyLod=false) {
  checkCubeLimits(cubes,device,m);
  checkGBufferLimits(m,device);
  const p=m.plan,transient=planTransientAllocation(m,w,h,transientOptions);let storage=0,owned=52+cubes.reduce((sum,a)=>sum+a.logicalBytes,0)+shadowOwnedBytes(m,device)-transient.totalSavedBytes;
  const bound=(e,c=4,copies=2)=>{const [x,y]=extent(e,w,h),bytes=x*y*c*4;if(!Number.isInteger(x)||!Number.isInteger(y)||x<1||y<1||!c)throw fail('WEBGPU_AUTHORING_EXTENT');if(bytes>device.limits.maxStorageBufferBindingSize||bytes>device.limits.maxBufferSize)throw fail('WEBGPU_AUTHORING_BUFFER_LIMIT',`${bytes} bytes; binding limit ${device.limits.maxStorageBufferBindingSize}; buffer limit ${device.limits.maxBufferSize}`);return bytes*copies;};
  if(!m.gbuffer)owned+=bound({width:w,height:h})+48;
  for(const b of p.buffers||[]){storage+=bound(b.extent,channels(b.format),1);owned+=bound(b.extent,channels(b.format),b.lifetime==='FrameTransient'?1:2)+48;}
  for(const r of p.passes){if(['shader','tone','fxaa','gbuffer-lighting','gbuffer-layer','sorted-alpha-layer'].includes(r.kind))owned+=w*h*32+48;const a=m.passes.find(a=>a.id===r.id);if(a.artifact){const lighting=['gbuffer-lighting','gbuffer-layer'].includes(r.kind),bytes=lighting?320:passUniformByteSize(a);if(a.resourceLayout&&bytes>device.limits.maxUniformBufferBindingSize)throw fail('WEBGPU_AUTHORING_UNIFORM_LIMIT');owned+=(lighting?0:64)+bytes;}}
  owned+=p.passes.filter(r=>r.kind==='sorted-alpha-layer').length*w*h*8;
  if(m.gbuffer)owned+=w*h*24+176+16+320*2+(resourceReferenced(m,m.gbuffer.guidesResourceId)?bound({width:w,height:h})+48:0);
  const primaryRaster=m.gbuffer?gbufferRasterMode(m.gbuffer,device):null,rasterModes=[];
  if(m.gbuffer)rasterModes.push({id:m.gbuffer.id,mode:primaryRaster});
  if(hasGBufferSurfaceUv(m))owned+=w*h*(primaryRaster==='full'?8:12)+(resourceReferenced(m,m.gbuffer.surfaceUvResourceId)?bound({width:w,height:h})+48:0);
  if(hasGBufferDeformation(m))owned+=w*h*(primaryRaster==='split'?20:16)+(resourceReferenced(m,m.gbuffer.deformationResourceId)?bound({width:w,height:h})+48:0);
  owned+=(m.textures||[]).reduce((sum,t)=>sum+t.texture.mips.reduce((n,b)=>n+Math.floor(b.length*3/4),0),0);
  for(const layer of p.layers||[]){const own=layer.layout||m.gbuffer.layout,metadata=layer.layout?m.layers.find(a=>a.id===layer.id).gbuffer:m.gbuffer,mode=gbufferRasterMode(metadata,device);rasterModes.push({id:layer.id,mode});owned+=w*h*(24+4+4+4+(own.attachments.some(a=>a.id==='surface-uv')?(mode==='full'?8:12):0)+(own.attachments.some(a=>a.id==='deformation')?(mode==='split'?20:16):0))+bound({width:w,height:h})+48;}
  if(p.lightingBindings?.length){if(device.limits.maxUniformBufferBindingSize<lightingUniformBytes)throw fail('WEBGPU_LIGHTING_UNIFORM_LIMIT');owned+=p.lightingBindings.length*lightingUniformBytes;}
  if(m.gbuffer||m.passes.some(a=>a.requiresDepth))owned+=w*h*8;
  if(m.passes.some(a=>a.motionTableBinding!==undefined))owned+=motionTableFloatCountFor(4096)*4;
  for(const h of p.histories||[])owned+=bound(h.extent,4,m.passes.some(a=>a.motionTableBinding!==undefined)?3:2);
  const sizes=new Map([['extracted',{bytes:bound({width:w,height:h},4,1)}]]);
  if(m.gbuffer)sizes.set(m.gbuffer.guidesResourceId,{bytes:bound({width:w,height:h},4,1)});
  if(hasGBufferSurfaceUv(m))sizes.set(m.gbuffer.surfaceUvResourceId,{bytes:bound({width:w,height:h},4,1)});
  if(hasGBufferDeformation(m))sizes.set(m.gbuffer.deformationResourceId,{bytes:bound({width:w,height:h},4,1)});
  for(const layer of p.layers||[])sizes.set(layer.depthResource,{bytes:bound({width:w,height:h},4,1)});
  for(const b of p.buffers||[])sizes.set(b.resource,{bytes:bound(b.extent,channels(b.format),1)});
  for(const h of p.histories||[])sizes.set(h.resource,{bytes:bound(h.extent,4,1)});
  for(const r of p.passes)if(['shader','tone','fxaa','gbuffer-lighting','gbuffer-layer','sorted-alpha-layer'].includes(r.kind))sizes.set(r.output,{bytes:bound({width:w,height:h},4,1)});
  const arenaBytes=Math.max(0,...m.passes.map(a=>readOnlyArenaSlices(a,sizes)?.bytes||0));
  if(arenaBytes>device.limits.maxStorageBufferBindingSize||arenaBytes>device.limits.maxBufferSize)throw fail('WEBGPU_AUTHORING_ARENA_LIMIT',`${arenaBytes} bytes; binding limit ${device.limits.maxStorageBufferBindingSize}; buffer limit ${device.limits.maxBufferSize}`);
  owned+=arenaBytes;
  for(const g of p.geometryInputs||[]){const b=(p.buffers||[]).find(b=>b.resource===g.resource);if(!b)throw fail('WEBGPU_AUTHORING_GEOMETRY_BINDING');const bytes=bound(b.extent,channels(b.format),1);storage+=bytes+32;owned+=bytes*2+48;}
  const screenTiles=screenTileBudget(m,w,h,screenTileClassification,device);storage+=screenTiles.logicalBytes;owned+=screenTiles.logicalBytes;
  const temporal=temporalComputeBudget(m,w,h,device,temporalOptions);owned+=temporal.logicalBytes;
  const topology=geometryTopologyBudget(m,geometryTopologyLod);owned+=topology.peakOwnedBytes??topology.ownedBytes;storage+=topology.storageBytes??topology.ownedBytes;
  if(storage+(m.gbuffer?.grassPlacementArtifact?sceneBytes:0)>(p.storageBufferBudget||67108864))throw fail('WEBGPU_AUTHORING_STORAGE_BUDGET');
  const requiredLogicalBytes=owned+w*h*20+sceneBytes+5336;
  if(enforce&&requiredLogicalBytes>m.transactionOwnedByteBudget)throw fail('WEBGPU_AUTHORING_OWNER_BUDGET',`${requiredLogicalBytes} > ${m.transactionOwnedByteBudget}`);
  return {storage,owned,requiredLogicalBytes,ownerByteBudget:m.transactionOwnedByteBudget,withinBudget:requiredLogicalBytes<=m.transactionOwnedByteBudget,arenaBytes,rasterModes,temporal,screenTiles,topology};
}
function resourceReferenced(m,id){return m.plan.histories?.some(h=>h.source===id)||m.plan.passes.some(r=>[r.input,r.auxiliaryInput,...Object.values(r.samples||{}).map(s=>s.resource)].includes(id));}

// All float data stays on the GPU. Only 16-byte validation receipts are read in draw().
const builtin = `
struct Size { width:u32, height:u32, pad0:u32, pad1:u32 };
@group(0) @binding(0) var<uniform> size:Size;
@group(0) @binding(1) var image:texture_2d<f32>;
@group(0) @binding(2) var<storage,read> source:array<vec4<f32>>;
@group(0) @binding(3) var<storage,read_write> destination:array<vec4<f32>>;
@group(0) @binding(4) var outputImage:texture_storage_2d<rgba8unorm,write>;
@group(0) @binding(5) var sceneDepth:texture_depth_2d;
@group(0) @binding(6) var copiedDepth:texture_storage_2d<r32float,write>;
@compute @workgroup_size(8,8,1) fn copyDepth(@builtin(global_invocation_id) t:vec3<u32>) {
 if(t.x>=size.width||t.y>=size.height){return;}
 textureStore(copiedDepth,vec2<i32>(t.xy),vec4<f32>(textureLoad(sceneDepth,vec2<i32>(t.xy),0),0,0,0));
}
fn srgb(c:vec3<f32>)->vec3<f32> {
 return select(1.055*pow(c,vec3<f32>(1.0/2.4))-0.055,12.92*c,c<=vec3<f32>(0.0031308));
}
@compute @workgroup_size(8,8,1) fn extract(@builtin(global_invocation_id) t:vec3<u32>) {
 if(t.x>=size.width||t.y>=size.height){return;}
 destination[t.y*size.width+t.x]=textureLoad(image,vec2<i32>(t.xy),0);
}
@compute @workgroup_size(8,8,1) fn tone(@builtin(global_invocation_id) t:vec3<u32>) {
 if(t.x>=size.width||t.y>=size.height){return;}
 let i=t.y*size.width+t.x;let c=max(source[i].rgb,vec3<f32>(0));
 destination[i]=vec4<f32>(clamp(srgb(c/(vec3<f32>(1)+c)),vec3<f32>(0),vec3<f32>(1)),1);
}
@compute @workgroup_size(8,8,1) fn resolve(@builtin(global_invocation_id) t:vec3<u32>) {
 if(t.x>=size.width||t.y>=size.height){return;}
 textureStore(outputImage,vec2<i32>(t.xy),source[t.y*size.width+t.x]);
}
`;
const guardSource = `
struct Guard { count:u32, geometry:u32, subject:u32, pad:u32, minimum:vec4<f32>, maximum:vec4<f32> };
@group(0) @binding(0) var<uniform> p:Guard;
@group(0) @binding(1) var<storage,read> values:array<f32>;
@group(0) @binding(2) var<storage,read_write> receipt:array<atomic<u32>>;
@group(0) @binding(3) var<storage,read_write> safe:array<f32>;
fn finite(v:f32)->bool {return (bitcast<u32>(v)&0x7f800000u)!=0x7f800000u;}
fn reject(i:u32){atomicOr(&receipt[0],1u);atomicMin(&receipt[1],p.subject);atomicMin(&receipt[2],i);}
@compute @workgroup_size(64,1,1) fn validate(@builtin(global_invocation_id) t:vec3<u32>,@builtin(num_workgroups) groups:vec3<u32>) {
 let i=t.x+t.y*groups.x*64u;
 if(p.geometry==0u){let first=i*4u;if(first>=p.count){return;}if(first+3u<p.count){let v=vec4<f32>(values[first],values[first+1u],values[first+2u],values[first+3u]);let bad=(bitcast<vec4<u32>>(v)&vec4<u32>(0x7f800000u))==vec4<u32>(0x7f800000u);if(any(bad)){for(var k=0u;k<4u;k++){if(bad[k]){reject(first+k);}}}}else{for(var k=0u;k<4u;k++){let at=first+k;if(at<p.count){if(!finite(values[at])){reject(at);}}}}return;}
 if(i>=p.count){return;}
 let j=i*8u;let pos=vec3<f32>(values[j],values[j+1u],values[j+2u]);
 var n=vec3<f32>(values[j+3u],values[j+4u],values[j+5u]);let squared=dot(n,n);
 var ok=finite(squared)&&squared>=1e-8&&all(pos>=p.minimum.xyz)&&all(pos<=p.maximum.xyz);
 for(var k=0u;k<8u;k++){ok=ok&&finite(values[j+k]);}
 if(p.pad==1u){
   let w=u32(p.minimum.w);let h=u32(p.maximum.w);
   if(w<2u||h<2u||p.count!=w*h){reject(i);return;}
   let expected=vec2<f32>(f32(i%w)/f32(w-1u),f32(i/w)/f32(h-1u));
   ok=ok&&all(vec2<f32>(values[j+6u],values[j+7u])==expected);
 }
 if(!ok){reject(i);return;}n*=inverseSqrt(squared);
 for(var k=0u;k<8u;k++){safe[j+k]=values[j+k];}
 safe[j+3u]=n.x;safe[j+4u]=n.y;safe[j+5u]=n.z;
}
`;

class Owner {
  constructor(host,manifest,url) { if(!manifest||typeof manifest!=='object')throw fail('WEBGPU_AUTHORING_MANIFEST');this.host=host;this.device=host.device;this.preparation=host.preparation??=new WebGpuPreparation(this.device,host.report,4,host.options?.onPreparationProgress);this.framePreparationCache=new FramePreparationCache({enabled:host.options?.reuseFramePreparation===undefined?true:host.options.reuseFramePreparation});this.uniformPreparations=new Map();this.reuseHistoryCopies=host.options?.reuseHistoryCopies===undefined?true:host.options.reuseHistoryCopies;if(typeof this.reuseHistoryCopies!=='boolean')throw fail('WEBGPU_HISTORY_COPY_REUSE_SETTING');this.manifest=clone(manifest);this.plan=this.manifest.plan;this.url=url;this.owned=new Set();this.resources=new Map();this.safe=new Map();this.passes=new Map();this.materialPrograms=new Map();this.textures=new Map();this.histories=[];this.frames=0;this.generation=1;this.disposed=false; }
  own(resource,bytes) { const total=(this.ownedBytes||0)+bytes;if(total>this.manifest.transactionOwnedByteBudget){resource.destroy();throw fail('WEBGPU_AUTHORING_OWNER_BUDGET',`${resource.label||'resource'}: ${total} > ${this.manifest.transactionOwnedByteBudget}`);}this.ownedBytes=total;this.owned.add(resource);return this.host.own(resource,false,bytes); }
  release(resource) { if(!this.owned.delete(resource))return;const bytes=this.host.resourceBytes.get(resource)||0;resource.destroy();this.host.owned.delete(resource);this.host.resourceBytes.delete(resource);this.ownedBytes-=bytes;this.host.memory(); }
  buffer(name,bytes,usage,data) {
    if(!Number.isSafeInteger(bytes)||bytes<4||bytes>this.device.limits.maxBufferSize||bytes>this.device.limits.maxStorageBufferBindingSize)throw fail('WEBGPU_AUTHORING_BUFFER_LIMIT',name);
    const b=this.own(this.device.createBuffer({label:name,size:bytes,usage:usage|GPUBufferUsage.COPY_DST|GPUBufferUsage.COPY_SRC}),bytes);
    try{if(data)this.device.queue.writeBuffer(b,0,data);return b;}catch(error){this.release(b);throw error;}
  }
  data(id,width,height,count=4,lifetime='Retained') {
    if(this.compactColourIds?.has(id))lifetime='FrameTransient';
    const bytes=width*height*count*4,usage=GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX;
    const placement=lifetime==='FrameTransient'?this.transientAllocation?.assignments[id]:null;
    let front;
    if(placement){front=this.transientBuffers.get(placement.slotId);if(!front){const slot=this.transientAllocation.slots.find(s=>s.id===placement.slotId);front=this.buffer(slot.id,slot.bytes,usage);this.transientBuffers.set(slot.id,front);}}
    else front=this.buffer(id+'-accepted',bytes,usage);
    const r={id,width,height,channels:count,bytes,lifetime,front};
    r.back=lifetime==='FrameTransient'?r.front:this.buffer(id+'-candidate',bytes,usage);this.resources.set(id,r);return r;
  }
  current(id) { const r=this.resources.get(id);if(!r)throw fail('WEBGPU_AUTHORING_RESOURCE',id);return r.history?(this.frameHistoryReset?.has(id)?r.initial||r.back:r.front):this.reuse?.reusedResources.has(id)?r.front:r.back; }
  binding(id) {const r=this.resources.get(id);if(!r)throw fail('WEBGPU_AUTHORING_RESOURCE',id);return {buffer:this.current(id),offset:0,size:r.bytes};}
  async module(code,label) {
    try{return await this.preparation.module(code,label);}catch(error){if(error.compilationErrors)throw fail('WEBGPU_AUTHORING_WGSL',label+' '+error.compilationErrors.join('; '));throw error;}
  }
  async initialize() {
    return this.preparation.stage('owner-initialize',()=>this.initializeResources());
  }
  async initializeResources() {
    const m=this.manifest,p=this.plan;
    const cubes=await validateManifest(m);
    if(p.geometryInputs?.some(g=>g.worldGrid)||p.layers?.length||p.shadows?.length||p.passes.some(r=>r.kind==='sorted-alpha-layer')){
      if(!this.host.sceneAssets?.scene)throw fail(p.shadows?.length?'WEBGPU_SHADOW_SCENE_REQUIRED':p.layers?.length?'WEBGPU_LAYER_SCENE_REQUIRED':'WEBGPU_WORLD_GRID_SCENE_REQUIRED');
      validateSceneAgainstPlan(this.host.sceneAssets.scene,m);
    }
    this.reuse=new ComputeReuseState(p,m.cubes);
    if(m.schemaVersion!==1||m.profile!==profile||!p||![1,2,3,4,5,6,7,8,9,10,11,12].includes(p.schemaVersion)||!Array.isArray(p.passes)||p.passes.length>(p.resourceProfile==='BoundedComposition'?32:24))throw fail('WEBGPU_AUTHORING_MANIFEST');
    const w=this.host.width,h=this.host.height;this.width=w;this.height=h;
    const transientOptions=transientSettings(this.host.options);
    this.transientAllocation=planTransientAllocation(m,w,h,transientOptions);this.transientBuffers=new Map();
    this.compactColourIds=new Set(this.transientAllocation.compactColour?.compactedResources||[]);
    this.transientGuards=new Map(this.transientAllocation.guardsAfterPass.map(g=>[g.passId,new Set(g.resources)]));
    this.transientBuiltinGuards=new Map(this.transientAllocation.guardsAfterBuiltin.map(g=>[g.key,new Set(g.resources)]));
    this.transientGuardIds=new Set(this.transientAllocation.skipLateGuardResources);
    this.host.report.transientAllocation={recipe:this.transientAllocation.recipe,enabled:transientOptions.enabled,declaredBytes:this.transientAllocation.declaredBytes,allocatedBytes:this.transientAllocation.allocatedBytes,savedBytes:this.transientAllocation.savedBytes,totalSavedBytes:this.transientAllocation.totalSavedBytes,physicalSlots:this.transientAllocation.slots.length,...(this.transientAllocation.compactColour?{compactColour:clone(this.transientAllocation.compactColour)}:{})};
    const budget=allocationBudget(m,w,h,this.device,this.host.sceneAssets?.logicalBytes||0,cubes,true,transientOptions,this.host.options?.temporalCompute??{},this.host.options?.screenTileClassification,topologySetting(this.host.options)),{storage,owned}=budget;
    this.host.report.screenTileClassification={recipe:screenTileRecipe,enabled:budget.screenTiles.enabled,candidates:budget.screenTiles.passes,passes:[],controlBytes:0,extraGpuPassesPerAppliedPass:2,
      scope:'exact authored When; active list stays on GPU; no normal tile count readback'};
    if(budget.temporal.policies.size)this.temporal=new TemporalComputeRuntime(this,budget.temporal.policies);
    this.host.report.publicationBudget={profile:p.resourceProfile,requestedSize:[w,h],requiredLogicalBytes:budget.requiredLogicalBytes,ownerByteBudget:m.transactionOwnedByteBudget,arenaBytes:budget.arenaBytes,rasterModes:budget.rasterModes,temporalComputeBytes:budget.temporal.logicalBytes,deviceLimits:{maxBufferSize:this.device.limits.maxBufferSize,maxStorageBufferBindingSize:this.device.limits.maxStorageBufferBindingSize},scope:'logical owned GPU resources including candidate and History; not measured VRAM'};
    this.storageBytes=storage;this.expectedOwnedBytes=owned;
    prepareCubes(this,cubes);
    for(const item of m.textures||[]){const t=clone(item.texture);await validateTexture(t,false);const texture=this.own(this.device.createTexture({label:item.id,size:[t.width,t.height],mipLevelCount:t.mips.length,format:t.colorSpace==='Srgb'?'rgba8unorm-srgb':'rgba8unorm',usage:GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_DST}),t.decoded.reduce((sum,b)=>sum+b.length,0));for(let level=0;level<t.mips.length;level++){const width=Math.max(1,t.width>>level),height=Math.max(1,t.height>>level);this.device.queue.writeTexture({texture,mipLevel:level},t.decoded[level],{bytesPerRow:width*4},[width,height]);}this.textures.set(item.resource,{...t,mipCount:t.mips.length,channels:4,texture});}
    if(!m.gbuffer)this.data('extracted',w,h);
    for(const b of p.buffers||[]) {
      const [x,y]=extent(b.extent,w,h),c=channels(b.format);
      if(!Number.isInteger(x)||!Number.isInteger(y)||x<1||y<1||!c)throw fail('WEBGPU_AUTHORING_EXTENT',b.resource);
      this.data(b.resource,x,y,c,b.lifetime);
    }
    for(const pass of p.passes)if(['shader','tone','fxaa','gbuffer-lighting','gbuffer-layer','sorted-alpha-layer'].includes(pass.kind))this.data(pass.output,w,h);
    if(m.gbuffer&&resourceReferenced(m,m.gbuffer.guidesResourceId))this.data(m.gbuffer.guidesResourceId,w,h);
    if(hasGBufferSurfaceUv(m)&&resourceReferenced(m,m.gbuffer.surfaceUvResourceId))this.data(m.gbuffer.surfaceUvResourceId,w,h);
    if(hasGBufferDeformation(m)&&resourceReferenced(m,m.gbuffer.deformationResourceId))this.data(m.gbuffer.deformationResourceId,w,h);
    for(const layer of p.layers||[])this.data(layer.depthResource,w,h);
    for(const x of p.histories||[]) {
      const [a,b]=extent(x.extent,w,h),r=this.data(x.resource,a,b);r.history=true;r.definition=x;r.generation=1;r.frames=0;initializeHistoryStorage(r);this.histories.push(r);
      if(x.appearanceScope!=='AllAppearance')throw fail('WEBGPU_AUTHORING_HISTORY_SCOPE');
      this.reset(r);
      // Motion cuts allocate a private immutable seed only for their transaction.
      // Preflight still reserves all seeds as the maximum simultaneous reset cost.
      r.resetReason='created';r.valid=false;
    }
    for(const g of p.geometryInputs||[]) {
      const r=this.resources.get(g.resource),mesh=this.host.meshes.find(x=>x.name===g.meshId);
      if(!r||r.channels!==4||r.lifetime!=='Retained'||r.width*r.height%2||!mesh||mesh.vertexCount!==r.width*r.height/2)throw fail('WEBGPU_AUTHORING_GEOMETRY_BINDING',g.meshId);
      this.safe.set(g.meshId,{...g,front:this.buffer(g.meshId+'-safe-accepted',r.bytes,GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX),back:this.buffer(g.meshId+'-safe-candidate',r.bytes,GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX)});
    }
    this.sizeUniform=this.buffer('common-extent',16,GPUBufferUsage.UNIFORM,new Uint32Array([w,h,0,0]));
    this.receipt=this.buffer('validation-receipt',16,GPUBufferUsage.STORAGE);
    this.guardScratch=this.buffer('unused-safe-stream',4,GPUBufferUsage.STORAGE);
    this.receiptRead=this.own(this.device.createBuffer({label:'validation-read',size:16,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),16);
    if(m.gbuffer||m.passes.some(a=>a.requiresDepth)){const texture=label=>this.own(this.device.createTexture({label,size:[w,h],format:'r32float',usage:GPUTextureUsage.STORAGE_BINDING|GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_SRC}),w*h*4);this.depth=texture('candidate-device-depth');this.depthAccepted=texture('accepted-device-depth');}
    if(m.passes.some(a=>a.motionTableBinding!==undefined))this.motionTable=this.buffer('previous-success-motion-table',motionTableFloatCountFor(this.host.sceneAssets?.scene.instanceCapacity??32)*4,GPUBufferUsage.STORAGE);
    await this.preparation.stage('owner-builtins',async()=>{
      const [bm,gm]=await this.preparation.map([[builtin,'common-builtins'],[guardSource,'common-guard']],([code,label])=>this.module(code,label));
      const entries=m.gbuffer?['tone','resolve','copyDepth']:['extract','tone','resolve','copyDepth'];
      this.builtins={};const pipelines=await this.preparation.map([...entries.map(entryPoint=>({module:bm,entryPoint})),{module:gm,entryPoint:'validate'}],compute=>this.preparation.computePipeline({layout:'auto',compute}));
      entries.forEach((entryPoint,i)=>this.builtins[entryPoint]=pipelines[i]);this.guard=pipelines.at(-1);
    });
    await this.preparation.stage('owner-gbuffer',()=>prepareGBuffer(this));
    prepareLightingBindings(this);
    // Register execution order before any independent compilation can complete out of order.
    for(const metadata of m.materialPrograms||[])this.materialPrograms.set(metadata.id,null);
    for(const recipe of p.passes){
      const metadata=m.passes.find(x=>x.id===recipe.id);if(!metadata||!['shader','compute','copy','tone','fxaa','gbuffer-lighting','gbuffer-layer','sorted-alpha-layer'].includes(recipe.kind))throw fail('WEBGPU_AUTHORING_PASS',recipe.id);
      this.passes.set(recipe.id,{recipe,metadata,uniforms:clone(recipe.uniforms||{})});
    }
    await this.preparation.map([
      ['owner-layers',()=>prepareLayers(this)],
      ['owner-materials',()=>this.preparation.map(m.materialPrograms||[],metadata=>this.prepareMaterial(metadata),'owner-materials')],
      ['owner-passes',()=>this.preparation.map([...this.passes.values()],pass=>this.preparePass(pass),'owner-passes')]
    ],([name,operation])=>this.preparation.stage(name,operation));
    // Masked caster pipelines reuse the completed G-buffer Material layouts.
    await this.preparation.stage('owner-shadows',()=>prepareShadows(this));
    await this.preparation.stage('owner-grass-population',()=>prepareGrassPopulation(this));
    const arenaBytes=Math.max(0,...[...this.passes.values()].map(p=>p.arena?.bytes||0));
    if(arenaBytes)this.readOnlyArena=this.buffer('read-only-sample-arena',arenaBytes,GPUBufferUsage.STORAGE);
    this.guardInputs=[];
    for(const [id,r] of this.resources)if(!r.history) {
      const params=this.buffer(id+'-finite',48,GPUBufferUsage.UNIFORM,new Uint32Array([r.bytes/4,0,this.guardInputs.length,0,0,0,0,0,0,0,0,0]));
      this.guardInputs.push({id,params,r});
    }
    for(const g of this.safe.values()) {
      const r=this.resources.get(g.resource),data=new ArrayBuffer(48);new Uint32Array(data).set([r.bytes/32,1,this.guardInputs.length,g.worldGrid?1:0]);new Float32Array(data).set([...g.bounds.minimum,g.worldGrid?.width||0,...g.bounds.maximum,g.worldGrid?.height||0],4);
      const params=this.buffer(g.meshId+'-guard',48,GPUBufferUsage.UNIFORM,new Uint8Array(data));this.guardInputs.push({id:g.resource,params,r,safe:g});
    }
    if(topologySetting(this.host.options)){this.topology=new GeometryTopologyRuntime(this,{enabled:true});await this.preparation.stage('owner-geometry-topology',()=>this.topology.initialize());}
    preparePrevalidatedGuards(this);
  }
  async prepareMaterial(metadata){
      if(this.manifest.plan.passes.some(p=>p.kind==='sorted-alpha-layer'&&p.id===metadata.id)){
        const bindings=metadata.artifact.bindings.filter(b=>b.group===2);
        const layout=this.preparation.groupLayout({entries:bindings.map(b=>({binding:b.binding,visibility:GPUShaderStage.FRAGMENT,...(b.kind==='sampled-texture'?{texture:{sampleType:b.binding===8?'unfilterable-float':'float',viewDimension:b.binding===8?'2d-array':'2d'}}:{buffer:{type:'uniform',minBindingSize:b.minBindingSize||0}})}))});
        this.materialPrograms.set(metadata.id,{metadata,layout,bindings});return;
      }
      if(this.manifest.gbuffer){this.materialPrograms.set(metadata.id,await prepareGBufferMaterial(this,metadata));return;}
      const a=metadata.artifact;if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(a.wgsl))throw fail('WEBGPU_AUTHORING_ARTIFACT_PATH');
      const response=await this.preparation.fetchBytes(new URL(a.wgsl,this.url));if(!response.ok)throw fail('WEBGPU_AUTHORING_FETCH',a.wgsl);const bytes=response.bytes;if(await hash(bytes)!==a.wgslSha256)throw fail('WEBGPU_AUTHORING_ARTIFACT_HASH',metadata.id);
      const module=await this.module(new TextDecoder().decode(bytes),metadata.id),bindings=a.bindings.filter(b=>b.group===2);
      if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(a.vertexWgsl)||a.vertexEntryPoint!=='commonMaterialVertexMain')throw fail('WEBGPU_MATERIAL_VERTEX_ABI');
      const vr=await this.preparation.fetchBytes(new URL(a.vertexWgsl,this.url));if(!vr.ok)throw fail('WEBGPU_AUTHORING_FETCH',a.vertexWgsl);const vb=vr.bytes;if(await hash(vb)!==a.vertexWgslSha256)throw fail('WEBGPU_AUTHORING_ARTIFACT_HASH',metadata.id);const vertexModule=await this.module(new TextDecoder().decode(vb),metadata.id+'-surface-vertex');
      if(a.bindings.some(b=>b.group>2)||bindings.some(b=>!['uniform-buffer','sampled-texture','read-only-storage-buffer'].includes(b.kind)))throw fail('WEBGPU_MATERIAL_BINDING_ABI');
      const layout=this.preparation.groupLayout({entries:bindings.map(b=>({binding:b.binding,visibility:GPUShaderStage.FRAGMENT,...(b.kind==='sampled-texture'?{texture:{sampleType:'float'}}:{buffer:{type:b.kind==='uniform-buffer'?'uniform':'read-only-storage',minBindingSize:b.minBindingSize||0}})}))});
      const pipeline=await this.preparation.renderPipeline({label:metadata.id,layout:this.preparation.pipelineLayout({bindGroupLayouts:[this.host.sharedFrameLayout??this.host.forward.getBindGroupLayout(0),this.host.sharedMaterialLayout??this.host.forward.getBindGroupLayout(1),layout]}),vertex:{...this.host.forwardVertex,module:vertexModule,entryPoint:a.vertexEntryPoint},fragment:{module,entryPoint:a.entryPoint,targets:[{format:'rgba16float'},{format:'r32uint'}]},primitive:{topology:'triangle-list',cullMode:'none'},depthStencil:{format:'depth24plus',depthWriteEnabled:true,depthCompare:'less'}});
      this.materialPrograms.set(metadata.id,{metadata,pipeline,layout,bindings});
  }
  async preparePass(pass){
      const {recipe,metadata}=pass;
      if(recipe.kind==='sorted-alpha-layer'){await prepareSortedAlpha(this,pass);return;}
      if(['gbuffer-lighting','gbuffer-layer'].includes(recipe.kind)){await prepareGBufferLighting(this,pass);return;}
      pass.arena=readOnlyArenaSlices(metadata,this.resources);
      if(!metadata.artifact)return;
      const path=metadata.artifact.wgsl;
      if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(path))throw fail('WEBGPU_AUTHORING_ARTIFACT_PATH');
      const response=await this.preparation.fetchBytes(new URL(path,this.url));if(!response.ok)throw fail('WEBGPU_AUTHORING_FETCH',path);
      const bytes=response.bytes,hash=[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
      if(hash!==metadata.artifact.wgslSha256)throw fail('WEBGPU_AUTHORING_ARTIFACT_HASH',recipe.id);
      const temporal=this.temporal?.policies.get(recipe.id),gated=temporal?.mode==='ray-reprojection',source=new TextDecoder().decode(bytes);
      pass.fieldLodStride=fixedFieldLodStride(pass,this.resources,source,fail);
      pass.geometryDistanceLod=geometryDistanceLod(pass,this.resources,this.plan,source,fail);
      if(pass.geometryDistanceLod&&temporal)throw fail('WEBGPU_GEOMETRY_DISTANCE_LOD_TEMPORAL_POLICY',recipe.id);
      if(pass.geometryDistanceLod){this.host.report.geometryDistanceLod??=[];this.host.report.geometryDistanceLod.push({id:recipe.id,...metadata.artifact.geometryDistanceLod});}
      if(pass.fieldLodStride!==1&&temporal)throw fail('WEBGPU_FIXED_FIELD_LOD_TEMPORAL_POLICY',recipe.id);
      if(pass.fieldLodStride!==1){this.host.report.fixedFieldLod??=[];this.host.report.fixedFieldLod.push({id:recipe.id,...metadata.artifact.fixedFieldLod});}
      // Exact reuse skips the whole dispatch; retain the original shader and layout on fresh frames.
      const module=await this.module(gated?attachTemporalComputeGate(source):source,recipe.id);
      const bindings=metadata.artifact.bindings;
      if(bindings.some(b=>b.group!==0||!['read-only-storage-buffer','storage-buffer','uniform-buffer','sampled-texture'].includes(b.kind)))throw fail('WEBGPU_AUTHORING_ABI',recipe.id);
      let layout='auto';
      if(gated||bindings.some(b=>b.kind==='sampled-texture')) {
        if(metadata.requiresDepth&&!this.depth)throw fail('WEBGPU_VIEW_DEPTH_BINDING');
        const group=this.preparation.groupLayout({entries:bindings.map(b=>({binding:b.binding,visibility:GPUShaderStage.COMPUTE,
          ...(b.kind==='sampled-texture'?{texture:{sampleType:metadata.samples.some(s=>s.binding===b.binding&&s.kind==='motion2D')||metadata.samples.filter(s=>s.kind==='identityDepth2D').some((s,i)=>b.binding===5+new Set(metadata.samples.map(x=>x.binding)).size+Number(metadata.motionTableBinding!==undefined)+i)?'uint':'unfilterable-float',viewDimension:metadata.samples.some(s=>s.binding===b.binding&&(s.kind==='textureCube'||shadowKinds.has(s.kind)))?'2d-array':'2d'}}:{buffer:{type:b.kind==='uniform-buffer'?'uniform':b.kind==='storage-buffer'?'storage':'read-only-storage',minBindingSize:b.minBindingSize||0}})}))});
        const temporalLayout=gated?this.preparation.groupLayout({entries:[{binding:0,visibility:GPUShaderStage.COMPUTE,texture:{sampleType:'uint'}}]}):null;
        layout=this.preparation.pipelineLayout({bindGroupLayouts:[group,...(gated?[temporalLayout]:[])]});
      }
      pass.pipeline=await this.preparation.computePipeline({label:recipe.id,layout,compute:{module,entryPoint:'authoredMain'}});
      if(pass.geometryDistanceLod?.recipe==='gdlod5'){
        const a=geometryDistanceLodAnchors(pass,undefined,fail),response=await this.preparation.fetchBytes(new URL(a.wgsl,this.url));
        if(!response.ok)throw fail('WEBGPU_AUTHORING_FETCH',a.wgsl);
        const hash=[...new Uint8Array(await crypto.subtle.digest('SHA-256',response.bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
        if(hash!==a.wgslSha256)throw fail('WEBGPU_AUTHORING_ARTIFACT_HASH',recipe.id+'/anchors');
        const source=new TextDecoder().decode(response.bytes);geometryDistanceLodAnchors(pass,source,fail);
        const module=await this.module(source,recipe.id+'/anchors');
        pass.geometryAnchorPipeline=await this.preparation.computePipeline({label:recipe.id+'/anchors',layout,compute:{module,entryPoint:a.entryPoint}});
      }
      if(['gdlod4','gdlod5'].includes(pass.geometryDistanceLod?.recipe)){
        const a=geometryDistanceLodResolve(pass,undefined,fail),response=await this.preparation.fetchBytes(new URL(a.wgsl,this.url));
        if(!response.ok)throw fail('WEBGPU_AUTHORING_FETCH',a.wgsl);
        const hash=[...new Uint8Array(await crypto.subtle.digest('SHA-256',response.bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
        if(hash!==a.wgslSha256)throw fail('WEBGPU_AUTHORING_ARTIFACT_HASH',recipe.id+'/resolve');
        const source=new TextDecoder().decode(response.bytes);geometryDistanceLodResolve(pass,source,fail);
        const module=await this.module(source,recipe.id+'/resolve');
        pass.geometryResolvePipeline=await this.preparation.computePipeline({label:recipe.id+'/resolve',layout:'auto',compute:{module,entryPoint:a.entryPoint}});
      }
      pass.params=this.buffer(recipe.id+'-parameters',64,GPUBufferUsage.UNIFORM);
      pass.values=this.buffer(recipe.id+'-uniforms',passUniformByteSize(metadata),metadata.resourceLayout?GPUBufferUsage.UNIFORM:GPUBufferUsage.STORAGE);
      if(temporal)await this.temporal.prepare(pass);
      await prepareScreenTilePass(this,pass);
  }
  materialGroup(asset,program){const p=asset.program;if(!p)throw fail('WEBGPU_MATERIAL_PROGRAM_BINDING');return this.framePreparationCache.bindGroup(this.device,program.layout,program.bindings.map(b=>{
    let resource;if(b.binding===0)resource={buffer:p.uniform};else if(b.binding>=1&&b.binding<=4){const r=program.metadata.textures[b.binding-1];resource=this.framePreparationCache.textureView(p.textures.get(r.name));}else if(b.binding===6)resource={buffer:p.lighting};else if(b.binding===7)resource={buffer:p.shadowUniform};else if(b.binding===8)resource=shadowView(this,p.definition.shadows[0].resource);else if(b.binding>=12&&b.binding<=15){const name=program.metadata.fields[b.binding-12],field=p.definition.fields.find(f=>f.name===name);resource={buffer:this.current(field.resource)};}else throw fail('WEBGPU_MATERIAL_BINDING_ABI');return{binding:b.binding,resource};}));}
  initialData(r) { const data=new Float32Array(r.width*r.height*4);for(let i=0;i<data.length;i+=4)data.set(r.definition.initial,i);return data; }
  allocateHistoryResetSeeds() {
    if(!this.motionTable)return;
    const reset=this.histories.filter(r=>this.frameHistoryReset?.has(r.id)),bytes=reset.reduce((sum,r)=>sum+r.bytes,0);
    if(!reset.length)return;
    // Include staged Mesh streams and all host-owned resources, not just this Owner.
    const tracked=[...this.host.resourceBytes.values()].reduce((sum,value)=>sum+value,0);
    if(tracked+bytes>this.manifest.transactionOwnedByteBudget)throw fail('WEBGPU_AUTHORING_OWNER_BUDGET','reset seed and staged Scene');
    for(const r of reset){r.initial=this.buffer(r.id+'-reset-seed',r.bytes,GPUBufferUsage.STORAGE,this.initialData(r));this.host.report.historyResetSeedBytes=(this.host.report.historyResetSeedBytes||0)+r.bytes;}
    this.host.report.historyResetSeedPeakBytes=Math.max(this.host.report.historyResetSeedPeakBytes||0,this.host.report.historyResetSeedBytes||0);
  }
  releaseHistoryResetSeeds() { for(const r of this.histories)if(r.initial){const seed=r.initial;delete r.initial;this.release(seed);}this.host.report.historyResetSeedBytes=0;this.host.report.transactionOwnedBytes=this.ownedBytes; }
  reset(r) { resetHistoryStorage(r);const data=this.initialData(r);this.device.queue.writeBuffer(r.front,0,data);this.device.queue.writeBuffer(r.back,0,data); }
  resetHistory(viewOnly=false,reason='explicit') { for(const r of this.histories)if(!viewOnly||r.definition.resetScope==='View'){this.reset(r);r.generation++;r.frames=0;r.valid=false;r.resetReason=reason;}this.generation++; }
  requestHistoryReset(reason,viewOnly=false) {
    if(typeof reason!=='string'||reason.length<1||reason.length>128)throw fail('WEBGPU_HISTORY_RESET_REASON');
    if(viewOnly&&!this.histories.some(r=>r.definition.resetScope==='View'))throw fail('WEBGPU_VIEW_HISTORY_NOT_CONFIGURED');
    if(this.motionTable){
      // A pending full reset dominates a later View-only request and survives failure.
      if(!this.pendingHistoryReset||!viewOnly)this.pendingHistoryReset={reason,viewOnly};
    }else this.resetHistory(viewOnly,reason);
  }
  beginHistoryFrame(motion) {
    this.frameHistoryReset=new Set();this.frameResetReason=null;
    if(!motion){
      if(this.pendingHistoryReset){const {reason,viewOnly}=this.pendingHistoryReset;this.frameResetReason=reason;for(const r of this.histories)if(!viewOnly||r.definition.resetScope==='View')this.frameHistoryReset.add(r.id);}
      return;
    }
    if(!motion.discontinuity)return;
    this.frameResetReason=motion.observation.resetReason;
    const viewOnly=!motion.fullHistoryReset&&(this.pendingHistoryReset?.viewOnly??this.histories.some(r=>r.definition.resetScope==='View'));
    for(const r of this.histories)if(!viewOnly||r.definition.resetScope==='View')this.frameHistoryReset.add(r.id);
  }
  commitHistoryFrame(motion) {
    if(this.frameHistoryReset?.size)this.generation++;
    for(const r of this.histories){
      if(this.frameHistoryReset?.has(r.id)){r.generation++;r.frames=0;r.resetReason=this.frameResetReason;}
      r.frames++;r.valid=true;
    }
    const causes=motion?.observation.resetReason==='appearance-change'?motion.appearanceCauses:[...(this.pendingAppearanceCauses||[])].sort();
    if(causes.length){const key=causes.join(', ');this.appearanceResetFrames=this.lastAppearanceCause===key?(this.appearanceResetFrames||0)+1:1;this.lastAppearanceCause=key;
      const warning=this.appearanceResetFrames>=30?`${key} has reset History for ${this.appearanceResetFrames} consecutive frames. For continuous inputs use NumericHistoryInputUniform or View input; PreserveAppearance is unsupported on WebGPU.`:null;
      this.appearanceResetObservation={causes,consecutiveFrames:this.appearanceResetFrames,warning};console.info('[render] appearance-change: '+key);if(this.appearanceResetFrames===30)console.warn('[render warning] '+warning);
    }else{this.lastAppearanceCause=null;this.appearanceResetFrames=0;}
    this.pendingAppearanceCauses=null;this.pendingHistoryReset=null;
  }
  setUniform(id,name,values) {
    const p=this.passes.get(id),u=p?.metadata.uniforms.find(x=>x.name===name);
    if(!u||values.length!==u.count||!values.every(finite))throw fail('WEBGPU_AUTHORING_UNIFORM');
    if(values.every((v,i)=>Object.is(v,p.uniforms[name][i])))return;
    p.uniforms[name]=values.slice();
    if((p.recipe.historyClocks||[]).includes(name)||(p.recipe.numericHistoryInputs||[]).includes(name))return;
    if(this.motionTable)return; // Compare appearance against the last successful frame.
    (this.pendingAppearanceCauses??=new Set()).add('pass '+id+' uniform '+name);
    this.resetHistory(this.histories.some(r=>r.definition.resetScope==='View'),'appearance-change');
  }
  group(pass,pipeline=pass.pipeline,bindings=pass.metadata.artifact.bindings,upload=true) {
    const m=pass.metadata,r=pass.recipe;
    if(upload){
      const {data,params}=passUniformUpload(this,pass,fail);
      this.device.queue.writeBuffer(pass.values,0,data);
      this.device.queue.writeBuffer(pass.params,0,new Uint8Array(params));
    }
    const resource=b=>{
      if(b.binding===31&&b.kind==='uniform-buffer')return {buffer:pass.params};
      if(b.binding===0&&b.kind==='sampled-texture')return this.framePreparationCache.textureView(this.depth);
      const id=b.binding===1?r.input:b.binding===2?r.output:b.binding===4?(r.computePair?.secondResource||r.auxiliaryInput):null;
      if(b.binding===3)return {buffer:pass.values};
      if(b.binding===m.motionTableBinding)return {buffer:this.motionTable};
      if(b.binding===pass.arena?.binding)return {buffer:this.readOnlyArena};
      if(m.samples.filter(s=>s.kind==='identityDepth2D').some((s,i)=>b.binding===5+new Set(m.samples.map(x=>x.binding)).size+Number(m.motionTableBinding!==undefined)+i))return this.framePreparationCache.textureView(this.host.ids);
      if(b.binding>=5){const s=this.uniformPreparations.get(pass)?.samplesByBinding.get(b.binding)||m.samples.find(x=>x.binding===b.binding);if(s)return s.kind==='texture2D'?this.framePreparationCache.textureView((this.textures.get(s.resource)||rawGBufferAttachment(this,s.resource)).texture):(s.kind==='depth2D'||s.kind==='identityDepth2D')?this.framePreparationCache.textureView(this.depth):s.kind==='motion2D'?this.framePreparationCache.textureView(this.host.ids):s.kind==='textureCube'?this.cubes.get(s.resource).view:shadowKinds.has(s.kind)?shadowView(this,s.resource):this.binding(s.resource);}
      if(id)return this.binding(id);
      throw fail('WEBGPU_AUTHORING_BINDING',r.id+' binding '+b.binding);
    };
    return this.framePreparationCache.bindGroup(this.device,this.framePreparationCache.layout(pipeline,0),bindings.map(b=>({binding:b.binding,resource:resource(b)})));
  }
  compute(encoder,pass,measure) {
    const r=pass.recipe;
    if(r.kind==='sorted-alpha-layer'){encodeSortedAlpha(this,encoder,pass,measure);return;}
    if(['gbuffer-lighting','gbuffer-layer'].includes(r.kind)){encodeGBufferLighting(this,encoder,pass,measure);this.temporal?.note(pass);return;}
    if(r.kind==='compute'){const output=this.resources.get(r.output);if(!this.reuse.execute(pass,[output.width,output.height],this.view)){this.temporal?.note(pass);return;}}
    if(r.kind==='copy'){const a=this.resources.get(r.input),b=this.resources.get(r.output);encoder.copyBufferToBuffer(this.current(r.input),0,this.current(r.output),0,b.bytes);this.temporal?.note(pass);return;}
    const decision=this.temporal?.encode(encoder,pass,measure);
    if(pass.arena)for(const slice of pass.arena.slices)encoder.copyBufferToBuffer(this.current(slice.resource),0,this.readOnlyArena,slice.byteOffset,slice.bytes);
    if(this.topology?.compute(encoder,pass,measure)){this.temporal?.note(pass);return;}
    const output=this.resources.get(r.output),pipeline=r.kind==='tone'?this.builtins.tone:pass.pipeline;
    const group=pass.screenTiles||this.topology?.hasReader(pass)?null:r.kind==='tone'?this.device.createBindGroup({layout:pipeline.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:this.sizeUniform}},{binding:2,resource:this.binding(r.input)},{binding:3,resource:this.binding(r.output)}]}):this.group(pass);
    const category=this.manifest.geometryPrepassIds.includes(r.id)?'geometry':r.kind==='compute'?'compute':'post';
    // The cheap prepass populated both records for masked pixels. The original kernel keeps its bounds/finite checks on every fresh pixel.
    if(decision?.action!=='exact-reuse'&&!encodeScreenTilePass(this,encoder,pass,measure,category)){
      const compute=encoder.beginComputePass({label:r.id,...this.host.timestamps(measure,r.id,category)});
      if(!this.topology?.bindReader(pass,compute)){compute.setPipeline(pipeline);compute.setBindGroup(0,group);}
      if(decision?.policy.mode==='ray-reprojection')compute.setBindGroup(1,this.temporal.maskGroup(pass));
      const lod=pass.geometryDistanceLod,stride=lod?(lod.recipe==='gdlod1'?lod.stride:1):(pass.fieldLodStride??1);
      compute.dispatchWorkgroups(Math.ceil((['gdlod4','gdlod5'].includes(lod?.recipe)?output.width:lod?.gridWidth??output.width)/(8*stride)),Math.ceil((lod?.gridHeight??output.height)/(8*stride)));
      if(pass.geometryAnchorPipeline){
        // The primary group uploaded this frame's data and distance policy once, before all dispatches.
        compute.setPipeline(pass.geometryAnchorPipeline);compute.setBindGroup(0,this.group(pass,pass.geometryAnchorPipeline,pass.metadata.geometryDistanceLodAnchors.bindings,false));
        compute.dispatchWorkgroups(Math.ceil((Math.floor((lod.gridWidth-2)/lod.stride)+2)*2/8),Math.ceil((Math.floor((lod.gridHeight-2)/lod.stride)+2)/8));
      }
      if(pass.geometryResolvePipeline){
        compute.setPipeline(pass.geometryResolvePipeline);compute.setBindGroup(0,this.group(pass,pass.geometryResolvePipeline,pass.metadata.geometryDistanceLodResolve.bindings,false));
        compute.dispatchWorkgroups(Math.ceil(lod.gridWidth/8),Math.ceil(lod.gridHeight/8));
      }
      compute.end();
    }
    this.temporal?.pack(encoder,pass,measure);this.temporal?.note(pass,decision);
  }
  beginGuard() { this.device.queue.writeBuffer(this.receipt,0,new Uint32Array([0,0xffffffff,0xffffffff,0])); }
  encodeGuard(encoder,ids,geometry,measure,copyReceipt=true) {
    let compute=null;
    for(const x of this.guardInputs) {
      if(!ids.has(x.id)||!!x.safe!==geometry)continue;
      const group=this.framePreparationCache.bindGroup(this.device,this.framePreparationCache.layout(this.guard,0),[{binding:0,resource:{buffer:x.params}},{binding:1,resource:this.binding(x.id)},{binding:2,resource:{buffer:this.receipt}},{binding:3,resource:{buffer:x.safe?x.safe.back:this.guardScratch}}]);
      const count=Math.ceil((x.safe?x.r.bytes/32:x.r.bytes/16)/64),limit=this.device.limits.maxComputeWorkgroupsPerDimension,groupsX=Math.min(count,limit),groupsY=Math.ceil(count/groupsX);if(groupsY>limit)throw fail('WEBGPU_AUTHORING_GUARD_DISPATCH_LIMIT');
      const stats=prevalidatedGuardFrames.get(this);
      if(stats){const key=geometry?'geometry':stats.phase+'Raw';stats[key+'Dispatches']++;stats[key+'Workgroups']+=groupsX*groupsY;}
      // Inputs are read-only; each geometry destination is private. The only
      // shared writes are commutative receipt atomics (the nongeometry scratch
      // is never written). No inter-dispatch pass barrier is required.
      if(!compute){const label=geometry?'validate:geometry-batch':'validate:resource-batch';compute=encoder.beginComputePass({label,...this.host.timestamps(measure,label,geometry?'geometry-guard':'guard')});compute.setPipeline(this.guard);}
      compute.setBindGroup(0,group);compute.dispatchWorkgroups(groupsX,groupsY);
    }
    compute?.end();
    if(copyReceipt)encoder.copyBufferToBuffer(this.receipt,0,this.receiptRead,0,16);
  }
  async receiptValid(timing=null,label=null) {
    const measurement=timing?new ReceiptTiming(timing,label):null;let status='rejected';
    try{const pending=this.receiptRead.mapAsync(GPUMapMode.READ);measurement?.called();await pending;measurement?.settled();
      // A successful map must be released even if range access or the owned copy
      // throws. Keep the read error primary; a lone unmap error still rejects.
      let r,readFailed=false;
      try{r=new Uint32Array(this.receiptRead.getMappedRange()).slice();}
      catch(error){readFailed=true;throw error;}
      finally{try{this.receiptRead.unmap();}catch(error){if(!readFailed)throw error;}}
      this.host.report.normalGuardReadbackBytes+=16;
      if(r[0])throw fail('WEBGPU_AUTHORING_GPU_INVALID','subject '+r[1]+' element '+r[2]);status='passed';
    }finally{measurement?.finish(status);}
  }
  async dispose() {
    if(this.disposed)return;this.disposed=true;try{await this.preparation.drain();await this.device.queue.onSubmittedWorkDone();}finally{
    prevalidatedGuardProofs.delete(this);prevalidatedGuardFrames.delete(this);this.framePreparationCache.dispose();this.uniformPreparations.clear();this.topology?.dispose?.();
    for(const r of this.owned){r.destroy();this.host.owned.delete(r);this.host.resourceBytes.delete(r);}this.host.report.authoringDestroyed=(this.host.report.authoringDestroyed||0)+this.owned.size;this.owned.clear();this.host.memory();
    }
  }
}

/** Additive browser adapter. The caller owns Scene, a Windows-contract Frame UBO, epochs and clock. */
export class WebGpuAuthoringRenderer extends WebGpuRenderer {
  async initialize() {
    this.depthSampling=true;
    await super.initialize();
    const meshData=await this.fetch('meshes.json',true);
    for(let i=0;i<this.meshes.length;i++){this.meshes[i].name=meshData[i].name;this.meshes[i].vertexCount=meshData[i].vertices.length/8;}
    this.report.normalGuardReadbackBytes=0;this.report.authoringFrames=0;this.report.revision=0;this.report.failedCandidates=0;this.busy=false;
  }
  timestamps(t,label,category,legacy=true) { return passTimestamps(t,label,category,legacy); }
  async prepare(manifest,url) {
    if(this.measuring||this.busy||this.preparing)throw fail('WEBGPU_AUTHORING_BUSY');this.preparing=true;
    this.device.pushErrorScope('validation');this.device.pushErrorScope('out-of-memory');
    let owner;
    let scopes=true;
    try { owner=new Owner(this,manifest,url);await owner.initialize();const oom=await this.device.popErrorScope(),validation=await this.device.popErrorScope();scopes=false;if(oom||validation)throw oom||validation;return owner; }
    catch(e) { try{if(scopes){await this.device.popErrorScope();await this.device.popErrorScope();}}finally{await owner?.dispose();}throw e; }
    finally { this.preparing=false; }
  }
  resizeCandidate(width,height) {
    if(!Number.isInteger(width)||!Number.isInteger(height)||width<1||height<1||width>this.device.limits.maxTextureDimension2D||height>this.device.limits.maxTextureDimension2D)throw fail('WEBGPU_AUTHORING_RESIZE_BOUNDS');
    const old={width:this.width,height:this.height,hdr:this.hdr,ids:this.ids,depth:this.depth,ldr:this.ldr,presentGroup:this.presentGroup,sizeOwned:this.sizeOwned};
    try{
    this.sizeOwned=new Set();this.width=width;this.height=height;
    const texture=(label,format,usage,channels)=>this.own(this.device.createTexture({label,size:[width,height],format,usage}),true,width*height*channels);
    this.hdr=texture('hdr','rgba16float',GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING,8);this.ids=texture('object-id','r32uint',GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING|(this.options.reuseLayerRaster===true?GPUTextureUsage.COPY_SRC:0),4);this.depth=texture('depth','depth24plus',GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING,4);this.ldr=texture('tone-output','rgba8unorm',GPUTextureUsage.STORAGE_BINDING|GPUTextureUsage.TEXTURE_BINDING,4);
    this.presentGroup=this.device.createBindGroup({layout:this.present.getBindGroupLayout(2),entries:[{binding:2,resource:this.ldr.createView()}]});return old;
    }catch(e){this.dropAttachments(this.sizeOwned);Object.assign(this,old);throw e;}
  }
  dropAttachments(resources){for(const r of resources){r.destroy();this.owned.delete(r);this.resourceBytes.delete(r);}this.memory();}
  async resizeTo(width,height,frame){if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');return this.apply(this.authoring.manifest,this.authoring.url,frame,[width,height]);}
  async applyScene(scene,manifest=this.authoring?.manifest,url=this.authoring?.url) { return this.apply(manifest,url,null,null,scene); }
  async apply(manifest,url,frame,size=null,scene=null) {
    if(this.measuring||this.applying||this.busy||this.preparing||this.reading||this.disposed)throw fail('WEBGPU_AUTHORING_BUSY');this.applying=true;
    const previous=this.authoring,previousScene=this.sceneAssets,previousMeshes=this.meshes,previousInstances=this.instances,previousBudget=this.report.publicationBudget,previousTransient=this.report.transientAllocation,previousTemporal=this.report.temporalCompute,previousCulling=this.report.frustumCulling,previousScreenTiles=this.report.screenTileClassification;let candidate,candidateScene,old,scopes=true,committed=false;
    this.device.pushErrorScope('validation');this.device.pushErrorScope('out-of-memory');
    try {
      const cubes=await validateManifest(manifest);
      const transientOptions=transientSettings(this.options);
      if(scene){const validated=await validateScenePacket(scene);validateSceneAgainstPlan(validated.scene,manifest);allocationBudget(manifest,this.width,this.height,this.device,validated.logicalBytes,cubes,true,transientOptions,this.options?.temporalCompute??{},this.options?.screenTileClassification,topologySetting(this.options));candidateScene=new WebGpuSceneResources(this,validated);await candidateScene.initialize();this.sceneAssets=candidateScene;this.meshes=candidateScene.meshes;this.instances=candidateScene.instances;frame=candidateScene.scene.frame;this.preparation.work('scene-data');}
      else if(this.sceneAssets)validateSceneAgainstPlan(this.sceneAssets.scene,manifest);
      if(size){allocationBudget(manifest,...size,this.device,this.sceneAssets?.logicalBytes||0,cubes,true,transientOptions,this.options?.temporalCompute??{},this.options?.screenTileClassification,topologySetting(this.options));old=this.resizeCandidate(...size);}
      candidate=await this.prepare(manifest,url);await this.drawOwned(candidate,frame,false);const oom=await this.device.popErrorScope(),validation=await this.device.popErrorScope();scopes=false;if(oom||validation)throw oom||validation;
      this.authoring=candidate;this.report.motion=candidate.motionObservation?clone(candidate.motionObservation):null;this.report.frustumCulling=clone(candidate.cullingObservation);this.report.historyCopies=clone(candidate.historyCopyObservation);this.report.geometryTopologyLod=clone(candidate.geometryTopologyObservation);this.report.revision++;committed=true;
      try{
        if(candidateScene){this.report.sceneSha256=candidateScene.sha256;this.report.sceneLogicalBytes=candidateScene.logicalBytes;this.report.sceneRevision=(this.report.sceneRevision||0)+1;}
        if(old){this.canvas.width=this.width;this.canvas.height=this.height;this.context.configure({device:this.device,format:this.format,alphaMode:'opaque'});this.report.resizeCount++;this.report.size=[this.width,this.height];}
      }finally{
        try{if(candidateScene){if(previousScene)await previousScene.dispose();else for(const mesh of previousMeshes)for(const r of [mesh.vertex,mesh.index]){r.destroy();this.owned.delete(r);this.resourceBytes.delete(r);}}}
        finally{try{if(previous)await previous.dispose();}finally{if(old)this.dropAttachments(old.sizeOwned);this.memory();}}
      }
      this.preparation.work('scene-ready');return true;
    }
    catch(e) { if(committed)throw e;this.report.failedCandidates++;try{await candidate?.dispose();}finally{try{await candidateScene?.dispose();}finally{this.sceneAssets=previousScene;this.meshes=previousMeshes;this.instances=previousInstances;this.report.publicationBudget=previousBudget;this.report.transientAllocation=previousTransient;this.report.temporalCompute=previousTemporal;this.report.frustumCulling=previousCulling;this.report.screenTileClassification=previousScreenTiles;if(old){this.dropAttachments(this.sizeOwned);Object.assign(this,old);}}}throw e; }
    finally { try{if(scopes){await this.device.popErrorScope();await this.device.popErrorScope();}}finally{this.applying=false;} }
  }
  setUniform(id,name,values) { if(this.measuring||this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.setUniform(id,name,values); }
  /** Stage a complete game update without overwriting accepted History. Commit author values with the successful frame. */
  async drawUpdate(frame,updates=[],present=true,meshUpdates=[],lightingUpdates=[]) {
    if(this.dead||this.disposed)throw fail('WEBGPU_AUTHORING_STOPPED');
    if(this.measuring||this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    const owner=this.authoring;if(!owner)throw fail('WEBGPU_AUTHORING_NOT_READY');
    const lightWrites=stageSceneLights(owner,lightingUpdates);
    if(!Array.isArray(updates)||updates.length>96||typeof present!=='boolean')throw fail('WEBGPU_AUTHORING_UNIFORM');
    if(this.canvas.width!==owner.width||this.canvas.height!==owner.height)throw fail('WEBGPU_AUTHORING_RESIZE_REQUIRES_REBUILD');
    const staged=new Map(),previous=new Map(),seen=new Set(),appearanceCauses=new Set(lightWrites.filter(w=>w.bytes.some((b,i)=>b!==w.prior[i])).map(w=>'light '+w.id));let appearance=appearanceCauses.size>0;
    for(const update of updates){
      if(!update||Object.keys(update).sort().join()!=='name,passId,values')throw fail('WEBGPU_AUTHORING_UNIFORM');
      const {passId,name,values}=update,p=owner.passes.get(passId),u=p?.metadata.uniforms.find(x=>x.name===name),key=passId+'/'+name;
      if(!u||seen.has(key)||!Array.isArray(values)||values.length!==u.count||!values.every(finite))throw fail('WEBGPU_AUTHORING_UNIFORM');seen.add(key);
      if(!staged.has(p)){previous.set(p,p.uniforms);staged.set(p,{...p.uniforms});}
      staged.get(p)[name]=values.slice();
      if(!values.every((v,i)=>Object.is(v,p.uniforms[name][i]))&&!(p.recipe.historyClocks||[]).includes(name)&&!(p.recipe.numericHistoryInputs||[]).includes(name)){appearance=true;appearanceCauses.add('pass '+passId+' uniform '+name);}
    }
    const pending=owner.pendingHistoryReset,reset=owner.frameHistoryReset,reason=owner.frameResetReason,oldCauses=owner.pendingAppearanceCauses;
    for(const [p,values] of staged)p.uniforms=values;
    if(appearance&&!owner.motionTable){const viewOnly=owner.histories.some(r=>r.definition.resetScope==='View');if(!pending||!viewOnly){owner.pendingHistoryReset={reason:'appearance-change',viewOnly};owner.pendingAppearanceCauses=new Set([...(oldCauses||[]),...appearanceCauses]);}}
    try{
      for(const w of lightWrites)this.device.queue.writeBuffer(w.buffer,0,w.bytes);
      const result=await this.drawOwned(owner,frame,present,null,meshUpdates);
      owner.sceneLightValues??=new Map();for(const w of lightWrites)owner.sceneLightValues.set(w.id,w.bytes);
      this.report.sceneLightValueWrites=(this.report.sceneLightValueWrites??0)+lightWrites.length;return result;
    }
    catch(error){for(const w of lightWrites)this.device.queue.writeBuffer(w.buffer,0,w.prior);for(const [p,values] of previous)p.uniforms=values;owner.pendingHistoryReset=pending;owner.frameHistoryReset=reset;owner.frameResetReason=reason;owner.pendingAppearanceCauses=oldCauses;throw error;}
  }
  resetHistory(reason='explicit') { if(this.measuring||this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.requestHistoryReset(reason); }
  resetViewHistory(reason='camera-cut') { if(this.measuring||this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.requestHistoryReset(reason,true); }
  resetComputeReuse(id) { if(this.measuring||this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.reuse.reset(id); }
  inspectComputeReuse(){return this.authoring?.reuse.inspect()||[];}
  resetTemporalCompute(id) {if(this.measuring||this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');if(!this.authoring.temporal)throw fail('WEBGPU_TEMPORAL_COMPUTE','not enabled');this.authoring.temporal.reset(id);this.report.temporalCompute=this.authoring.temporal.inspect();}
  inspectTemporalCompute(){return this.authoring?.temporal?.inspect()||{enabled:false,passes:[]};}
  async draw(frame,timing=null) {
    if(this.dead||this.disposed)throw fail('WEBGPU_AUTHORING_STOPPED');
    if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');
    if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    if(this.measuring&&timing!==this.measurementTiming)throw fail('WEBGPU_AUTHORING_BUSY');
    if(this.canvas.width!==this.authoring.width||this.canvas.height!==this.authoring.height)throw fail('WEBGPU_AUTHORING_RESIZE_REQUIRES_REBUILD');
    return this.drawOwned(this.authoring,frame,true,timing);
  }
  // Explicit multi-page host: each page retains the existing 32-instance contract. The ordinary draw API stays bounded to 32.
  async drawPages(pages,timing=null) {
    if(this.dead||this.disposed)throw fail('WEBGPU_AUTHORING_STOPPED');
    if(this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    if(this.batchFrames||this.busy||!Array.isArray(pages)||pages.length<1||pages.length>4||!this.sceneAssets)throw fail('WEBGPU_PAGE_CONTRACT');
    if(this.authoring?.motionTable||this.authoring?.manifest.geometryPrepassIds.length||this.authoring?.gbuffer||this.authoring?.layers.size||this.authoring?.shadows.size||this.sceneAssets.scene.lodCrossfadeEnabled||this.sceneAssets.scene.gpuGrassWindEnabled)throw fail('WEBGPU_PAGE_PROFILE_UNSUPPORTED');
    for(const p of pages){validateForwardFrame(p,this.sceneAssets.scene.materials);if(JSON.stringify(p.uniform)!==JSON.stringify(pages[0].uniform)||JSON.stringify(p.clear)!==JSON.stringify(pages[0].clear)||JSON.stringify(p.colorUniforms)!==JSON.stringify(pages[0].colorUniforms))throw fail('WEBGPU_PAGE_CAMERA');}
    const instances=pages.flatMap(p=>p.instances);
    if(new Set(instances.map(p=>p.objectId)).size!==instances.length)throw fail('WEBGPU_PAGE_OBJECT_ID');
    this.batchInstances??=this.buffer('paged-frame-instances',new Float32Array(4*32*40),GPUBufferUsage.VERTEX);
    this.batchFrames=pages;const ordinaryInstances=this.instances;this.instances=this.batchInstances;
    try{return await this.draw({...pages[0],instances},timing);}finally{this.instances=ordinaryInstances;this.batchFrames=null;}
  }
  async drawOwned(owner,frame,present=true,timing=null,meshUpdates=[]) {
    if(this.busy)throw fail('WEBGPU_AUTHORING_BUSY');this.busy=true;
    const cpu=timing?(timing.cpu=new CpuFrameTiming(undefined,timing.completionDetails===true)):null;
    if(timing){timing.submissions=[];timing.receipts=[];timing.submissionTimings=[];if(timing.completionDetails===true){timing.completions=[];cpu.completions=timing.completions;}}
    let scopes=true,meshCandidate=null,meshesCommitted=false,oldMeshes=this.meshes,commitCompleted=false,frameError=null,prepassReceipt=null,overlappedPrepass=false,prevalidatedCapture=null,shadowCandidate=null,shadowValuesAccepted=false;
    prevalidatedGuardFrames.set(owner,{phase:'prepass',rawVectorWidth:4,prepassRawDispatches:0,prepassRawWorkgroups:0,postRawDispatches:0,postRawWorkgroups:0,finalRawDispatches:0,finalRawWorkgroups:0,geometryDispatches:0,geometryWorkgroups:0});
    this.device.pushErrorScope('validation');this.device.pushErrorScope('out-of-memory');
    try {
      cpu?.detail('frame-clone');
      if(owner.motionTable||owner.layers.size||owner.shadows.size)frame=clone(frame);
      cpu?.detail('frame-validation');
      if(frame.uniform.length!==52||!frame.uniform.every(finite)||frame.uniform[48]!==0||!Array.isArray(frame.instances)||frame.instances.length>(this.batchFrames?128:sceneInstanceCapacity(this.sceneAssets?.scene||{}))||new Set(frame.instances.map(x=>x.objectId)).size!==frame.instances.length||(frame.clear&&(!Array.isArray(frame.clear)||frame.clear.length!==4||!frame.clear.every(finite))))throw fail('WEBGPU_AUTHORING_FRAME');
      if(this.sceneAssets){validateForwardFrame(frame,this.sceneAssets.scene.materials,this.batchFrames?128:sceneInstanceCapacity(this.sceneAssets.scene),this.sceneAssets.scene.gpuGrassWindEnabled===true);validateGrassFrame(frame,this.sceneAssets.scene,owner.manifest);}
      validateCrossfadeFrame(frame,this.sceneAssets?.scene,owner.manifest);
      if(this.sceneAssets)validateSortedAlphaFrame(this.sceneAssets.scene,owner.manifest,frame);
      validateWorldGridFrame(frame,owner.plan.geometryInputs);
      validateLayerFrame(frame,owner.plan.layers);
      // Motion / temporal identity owns one semantic instance, never the private two-mesh raster expansion.
      const semanticFrame=frame;
      frame=crossfadeDrawFrame(frame,this.sceneAssets?.scene);
      const frameUpdates=colorFrameUpdates(frame.colorUniforms,owner.passes);
      for(const [pass,name,values] of frameUpdates)owner.setUniform(pass,name,values);
      cpu?.detail('view-uniforms');
      if(owner.gbuffer||owner.manifest.passes.some(p=>p.viewUniformFloatCount))owner.view=currentViewUniforms(frame,this.width,this.height);
      cpu?.detail('mesh-staging');
      if(this.sceneAssets){meshCandidate=await this.sceneAssets.stageMeshes(meshUpdates,cpu);this.sceneAssets.candidateMeshes=meshCandidate;this.meshes=meshCandidate.meshes;}else if(meshUpdates.length)throw fail('WEBGPU_SCENE_MESH_UPDATES');
      cpu?.detail('mesh-grid-validation');
      if(meshCandidate?.staged.length)this.sceneAssets.validateWorldGrids(frame,owner.plan,meshCandidate.definitions);
      cpu?.detail('shadow-frame-validation');
      const candidateShadowBounds=new Map(owner.shadowBounds);for(const patch of meshCandidate?.staged||[])candidateShadowBounds.delete(patch.definition.name);
      validateShadowFrame(frame,this.sceneAssets?{...this.sceneAssets.scene,meshes:[...meshCandidate.definitions.values()]}:null,owner.manifest,candidateShadowBounds);
      shadowCandidate=stageShadowValues(owner,frame,this.sceneAssets);
      cpu?.detail('motion-history-preparation');
      const motion=owner.motionTable?prepareMotionFrame(this,owner,semanticFrame):null;
      owner.beginHistoryFrame(motion);
      owner.allocateHistoryResetSeeds();
      // NonMotion reset reads the existing candidate History buffer as its seed. Accepted front stays untouched.
      for(const r of owner.histories)if(owner.frameHistoryReset.has(r.id)&&!r.initial)this.device.queue.writeBuffer(r.back,0,owner.initialData(r));
      owner.reuse.begin();
      owner.temporal?.begin(semanticFrame,motion);
      cpu?.detail('instance-packet');
      const packet=new ArrayBuffer((this.batchFrames?128:sceneInstanceCapacity(this.sceneAssets?.scene||{}))*160),floats=new Float32Array(packet),uints=new Uint32Array(packet);
      for(let i=0;i<frame.instances.length;i++){const x=frame.instances[i];if(!Array.isArray(x.values)||x.values.length!==40||!x.values.every(finite)||!Number.isInteger(x.objectId)||x.objectId<1||x.objectId>0xffffffff)throw fail('WEBGPU_AUTHORING_INSTANCE');floats.set(x.values,i*40);uints[i*40+36]=x.objectId;const g=owner.safe.get(x.meshId);if(g)this.rigid(x.values);if(!this.meshes.some(m=>m.name===x.meshId))throw fail('WEBGPU_AUTHORING_MESH',x.meshId);if(this.sceneAssets&&!this.sceneAssets.materials.has(x.materialId))throw fail('WEBGPU_AUTHORING_MATERIAL',x.materialId);}
      owner.distanceLodFrame=frame;
      cpu?.detail('topology-plan');
      owner.topology?.begin(frame,motion,cpu);
      cpu?.detail('frustum-culling');
      const culling=new FrustumCullingFrame(frame,this.meshes,owner.plan.geometryInputs||[],this.options.frustumCulling);
      const mainCulling={frame:culling,view:culling.view('camera',frame.uniform.slice(0,16))};
      cpu?.detail('frame-uploads');
      uploadShadowValues(owner,shadowCandidate);
      if(motion)this.device.queue.writeBuffer(owner.motionTable,0,motion.data);
      const instanceBuffer=this.batchFrames?this.batchInstances:this.instances;
      this.device.queue.writeBuffer(instanceBuffer,0,new Uint8Array(packet));this.device.queue.writeBuffer(this.uniform,0,new Float32Array(frame.uniform));
      const pre=new Set(owner.manifest.geometryPrepassIds),preOutputs=new Set();
      cpu?.phase('encode-geometry-prepass');
      cpu?.detail('geometry-validation-encode');
      owner.beginGuard();let encoder=this.device.createCommandEncoder({label:'common-geometry-prepass'});
      owner.topology?.encodeValidation(encoder,timing);
      cpu?.detail('geometry-compute-encode');
      for(const [id,pass] of owner.passes)if(pre.has(id)){owner.compute(encoder,pass,timing);if(owner.transientGuards.has(id))owner.encodeGuard(encoder,owner.transientGuards.get(id),false,timing,false);if(!owner.transientGuardIds.has(pass.recipe.output))preOutputs.add(pass.recipe.output);if(pass.recipe.computePair&&!owner.transientGuardIds.has(pass.recipe.computePair.secondResource))preOutputs.add(pass.recipe.computePair.secondResource);}
      cpu?.detail('prepass-guard-encode');
      owner.encodeGuard(encoder,preOutputs,false,timing,!owner.topology);owner.encodeGuard(encoder,new Set([...owner.safe.values()].map(x=>x.resource)),true,timing,!owner.topology);
      cpu?.detail('topology-gather-encode');
      if(owner.topology){owner.topology.encodeGather(encoder,timing);encoder.copyBufferToBuffer(owner.receipt,0,owner.receiptRead,0,16);}
      prevalidatedCapture=capturePrevalidatedGuards(owner,preOutputs);
      cpu?.detail('prepass-submit');
      submitMeasured(this.device,encoder,timing,'geometry');
      // Start the read now and immediately handle rejection. CPU encoding may
      // proceed while the GPU runs; no later command buffer is submitted yet.
      overlappedPrepass=true;
      prepassReceipt=owner.receiptValid(timing,'geometry').then(()=>({ok:true}),error=>({ok:false,error}));
      prevalidatedGuardFrames.get(owner).phase='post';
      cpu?.phase('encode-scene-post');
      cpu?.detail('shadow-encode');
      owner.beginGuard();encoder=this.device.createCommandEncoder({label:'common-scene-and-post'});
      encodeGrassPopulation(owner,encoder,frame,timing);encodeShadows(owner,encoder,frame,timing,culling);
      cpu?.detail('layer-reuse-plan');
      const layerReuse=planLayerRasterReuse(owner,frame,this.options.reuseLayerRaster);
      cpu?.detail('main-raster-encode');
      if(layerReuse.applied){
        encodeSceneGBufferRaster(this,owner,encoder,frame,timing,null,mainCulling,{selected:layerReuse.selected,label:'common-gbuffer-layer-prefix'});
        encodeLayerRasterSnapshot(owner,encoder,layerReuse,timing);
        owner.device.queue.writeBuffer(layerReuse.layer.surface.view,0,owner.view);
        encodeLayerDepth(owner,encoder,layerReuse.layer,timing,this.depth);
        if(layerReuse.remaining.size)encodeSceneGBufferRaster(this,owner,encoder,frame,timing,null,mainCulling,{selected:layerReuse.remaining,load:true,label:'common-gbuffer-layer-overlay'});
      }
      else if(owner.gbuffer)encodeSceneGBufferRaster(this,owner,encoder,frame,timing,null,mainCulling);
      else{
        const raster=encoder.beginRenderPass({label:'common-forward',...this.timestamps(timing,'common-forward','raster'),colorAttachments:[{view:this.hdr.createView(),loadOp:'clear',storeOp:'store',clearValue:frame.clear||[.055,.095,.14,1]},{view:this.ids.createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]}],depthStencilAttachment:{view:this.depth.createView(),depthLoadOp:'clear',depthStoreOp:'store',depthClearValue:1}});
        drawSceneRaster(this,owner,raster,frame,false,null,false,mainCulling);
      }
      cpu?.detail('layer-raster-encode');
      for(const layer of owner.layers.values()){
        if(layerReuse.applied&&layer===layerReuse.layer)continue;
        const context={...layer,selected:selectedLayerObjects(frame,layer)};
        const layerCulling={frame:culling,view:culling.view('layer-'+layer.metadata.id,frame.uniform.slice(0,16),context.selected,'layer')};
        encodeSceneGBufferRaster(this,owner,encoder,frame,timing,context,layerCulling);
        // Same-view data is extracted before the authored layer lighting/consumer passes.
        owner.device.queue.writeBuffer(layer.surface.view,0,owner.view);
        encodeLayerDepth(owner,encoder,layer,timing);
      }
      cpu?.detail('depth-guide-encode');
      if(owner.depth){const pipeline=owner.builtins.copyDepth,cache=owner.framePreparationCache,group=cache.bindGroup(this.device,cache.layout(pipeline,0),[{binding:0,resource:{buffer:owner.sizeUniform}},{binding:5,resource:cache.textureView(this.depth)},{binding:6,resource:cache.textureView(owner.depth)}]);const c=encoder.beginComputePass({label:'current-device-depth',...this.timestamps(timing,'current-device-depth','depth')});c.setPipeline(pipeline);c.setBindGroup(0,group);c.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));c.end();}
      if(owner.gbuffer)encodeGBufferGuides(owner,encoder,timing);
      else{
        const extract=this.device.createBindGroup({layout:owner.builtins.extract.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:owner.sizeUniform}},{binding:1,resource:this.hdr.createView()},{binding:3,resource:{buffer:owner.current('extracted')}}]});
        const e=encoder.beginComputePass({label:'common-extract',...this.timestamps(timing,'common-extract','extract')});e.setPipeline(owner.builtins.extract);e.setBindGroup(0,extract);e.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));e.end();
        if(owner.transientBuiltinGuards.has('scene-extract'))owner.encodeGuard(encoder,owner.transientBuiltinGuards.get('scene-extract'),false,timing,false);
      }
      cpu?.detail('post-compute-encode');
      for(const [id,pass] of owner.passes)if(!pre.has(id)){owner.compute(encoder,pass,timing);if(owner.transientGuards.has(id))owner.encodeGuard(encoder,owner.transientGuards.get(id),false,timing,false);}
      cpu?.detail('final-guard-encode');
      const prevalidated=filterPrevalidatedGuards(owner,prevalidatedCapture,new Set([...owner.resources.keys()].filter(id=>!owner.transientGuardIds.has(id))));
      // This provisional encoding is submitted only after the first receipt succeeds.
      prevalidatedGuardFrames.get(owner).phase='final';
      owner.encodeGuard(encoder,prevalidated.ids,false,timing,false);
      cpu?.phase('guard-prepass-receipt-map');
      const prepassResult=await prepassReceipt;prepassReceipt=null;if(!prepassResult.ok)throw prepassResult.error;
      // The shared readback buffer is unmapped before even encoding its next use.
      cpu?.phase('submit-scene-post');encoder.copyBufferToBuffer(owner.receipt,0,owner.receiptRead,0,16);
      submitMeasured(this.device,encoder,timing,'scene-post');cpu?.phase('guard-final-receipt-map');
      // receiptValid issues mapAsync before its first await. All evaluation GPU
      // validation calls therefore precede the LIFO scope pops. Range access and
      // READ unmap add no GPU validation errors; their synchronous errors remain
      // receipt failures. Await both handled paths before cleanup or commit.
      const finalReceipt=owner.receiptValid(timing,'scene-post').then(()=>({ok:true}),error=>({ok:false,error}));
      scopes=false;const evaluationScopes=popErrorScopePair(this.device,timing,'evaluation').then(value=>({ok:true,value}),error=>({ok:false,error}));
      const receiptResult=await finalReceipt;cpu?.phase('validation-scopes');
      cpu?.detail('evaluation-error-scopes');const evaluationResult=await evaluationScopes;
      if(!receiptResult.ok)throw receiptResult.error;if(!evaluationResult.ok)throw evaluationResult.error;
      const [oom,validation]=evaluationResult.value;if(oom||validation)throw oom||validation;
      // History and accepted buffers are changed together only after validation completes.
      this.device.pushErrorScope('validation');this.device.pushErrorScope('out-of-memory');scopes=true;
      cpu?.phase('encode-commit');
      cpu?.detail('history-copy-plan');
      encoder=this.device.createCommandEncoder({label:'common-commit'});
      // Capture each exact candidate before swapping accepted resources. A History
      // may reference it only after this entire GPU transaction succeeds.
      const historyCopies=planHistoryCopies(owner,owner.reuseHistoryCopies);
      cpu?.detail('history-copy-encode');
      encodeHistoryCopies(owner,encoder,historyCopies,timing);
      cpu?.detail('resolve-present-encode');
      if(present){const cache=owner.framePreparationCache,group=cache.bindGroup(this.device,cache.layout(owner.builtins.resolve,0),[{binding:0,resource:{buffer:owner.sizeUniform}},{binding:2,resource:{buffer:owner.current(owner.plan.output)}},{binding:4,resource:cache.textureView(this.ldr)}]);const c=encoder.beginComputePass({label:'commit-resolve',...this.timestamps(timing,'commit-resolve','resolve',false)});c.setPipeline(owner.builtins.resolve);c.setBindGroup(0,group);c.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));c.end();const p=encoder.beginRenderPass({label:'present',...this.timestamps(timing,'present','present',false),colorAttachments:[{view:this.context.getCurrentTexture().createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,1]}]});p.setPipeline(this.present);p.setBindGroup(2,this.presentGroup);p.draw(3);p.end();}
      cpu?.detail('timestamp-resolve-encode');
      if(timing&&timing.timestamps!==false){encoder.resolveQuerySet(timing.query,0,timing.index,timing.resolve,0);encoder.copyBufferToBuffer(timing.resolve,0,timing.read,0,timing.index*8);}
      cpu?.detail('commit-submit');
      submitMeasured(this.device,encoder,timing,'commit');cpu?.phase('commit-queue-completion');
      // All commit API calls are issued. Start both scope pops after the queue
      // completion call and handle every promise immediately; neither may publish
      // accepted state or retire candidates until both paths have settled.
      const commitQueue=Promise.resolve(queueDoneMeasured(this.device,timing,'commit')).then(()=>{commitCompleted=true;return {ok:true};},error=>({ok:false,error}));
      scopes=false;const commitScopes=popErrorScopePair(this.device,timing,'commit').then(value=>({ok:true,value}),error=>({ok:false,error}));
      const queueResult=await commitQueue;cpu?.phase('commit-validation-scopes');
      cpu?.detail('commit-error-scopes');const scopeResult=await commitScopes;
      // Preserve the original sequential error precedence, including a queue
      // rejection when an earlier-settling scope also reports a failure.
      if(!queueResult.ok)throw queueResult.error;if(!scopeResult.ok)throw scopeResult.error;
      const [commitOom,commitValidation]=scopeResult.value;if(commitOom||commitValidation)throw commitOom||commitValidation;
      cpu?.phase('accept-frame');
      cpu?.detail('accept-resource-swaps');
      for(const r of owner.resources.values())if(!r.history&&r.front!==r.back&&!owner.reuse.reusedResources.has(r.id))[r.front,r.back]=[r.back,r.front];for(const g of owner.safe.values())[g.front,g.back]=[g.back,g.front];owner.frames++;
      if(owner.depth)[owner.depth,owner.depthAccepted]=[owner.depthAccepted,owner.depth];
      if(meshCandidate){this.sceneAssets.commitMeshes(meshCandidate);meshesCommitted=true;}
      owner.shadowBounds=candidateShadowBounds;
      cpu?.detail('accept-history-motion');
      commitShadows(owner);
      acceptShadowValues(owner,shadowCandidate);shadowValuesAccepted=true;
      commitHistoryCopies(historyCopies);
      owner.commitHistoryFrame(motion);
      owner.topology?.commit(motion);
      cpu?.detail('publish-observations');
      const {phase:guardPhase,...guardCounts}=prevalidatedGuardFrames.get(owner);
      owner.prevalidatedGuardObservation={...prevalidated.observation,...guardCounts,frames:owner.frames,generation:owner.generation};
      if(present)this.report.prevalidatedGuards=clone(owner.prevalidatedGuardObservation);
      owner.geometryTopologyObservation=owner.topology?{...owner.topology.inspect(),frames:owner.frames,generation:owner.generation}:{enabled:false,applied:false,reason:'disabled',meshes:[],frames:owner.frames,generation:owner.generation};
      if(present)this.report.geometryTopologyLod=clone(owner.geometryTopologyObservation);
      owner.historyCopyObservation={...historyCopies.observation,frames:owner.frames,generation:owner.generation,
        scope:'Accepted owned Retained source references replace exact History copies; dedicated recovery buffers and GPU validation/completion waits remain; published after successful commit'};
      if(present)this.report.historyCopies=clone(owner.historyCopyObservation);
      owner.cullingObservation={...culling.inspect(),frames:owner.frames,generation:owner.generation};if(present)this.report.frustumCulling=clone(owner.cullingObservation);
      owner.layerRasterReuseObservation={...layerReuse.observation,frames:owner.frames,generation:owner.generation};if(present)this.report.layerRasterReuse=clone(owner.layerRasterReuseObservation);
      owner.framePreparationObservation={...owner.framePreparationCache.inspect(),uniformPlans:owner.uniformPreparations.size,
        uniformScratchBytes:[...owner.uniformPreparations.values()].reduce((sum,p)=>sum+p.data.byteLength+p.params.byteLength,0),frames:owner.frames,generation:owner.generation,
        scope:'CPU preparation references and scratch only; unchanged GPU allocation/readbacks; counts published after successful commit'};
      if(present)this.report.framePreparation=clone(owner.framePreparationObservation);
      cpu?.detail('accept-reuse-motion');
      owner.reuse.commit();
      owner.temporal?.commit();if(!owner.temporal)this.report.temporalCompute={enabled:false,passes:[]};
      if(motion){owner.motionPrevious=motion.current;owner.motionObservation={...motion.observation,frames:owner.frames,generation:owner.generation};if(present)this.report.motion=clone(owner.motionObservation);}
      this.report.authoringFrames++;this.report.historyGeneration=owner.generation;this.report.historyFrames=owner.frames;this.report.declaredStorageBytes=owner.storageBytes;this.report.transactionOwnedBytes=owner.ownedBytes;if(present)this.report.frames++;
      return true;
    } catch(error){
      // A CPU encode failure cannot orphan the already-started map. A prepass
      // rejection still takes priority, as in the original ordered transaction.
      if(prepassReceipt){const result=await prepassReceipt;prepassReceipt=null;if(!result.ok)error=result.error;}
      frameError=error;
      // GPU creation may fail asynchronously. A failed transaction cannot leave
      // an invalid cached binding behind for the next proposal's retry.
      owner.framePreparationCache.reset();owner.uniformPreparations.clear();throw error;
    } finally {
      cpu?.phase('retire-candidate-cleanup');
      // A failed overlapped encode/reset may have queued uploads or seed reads.
      // Drain before candidate retirement; successful commit already drained.
      let retirementError=null;
      try{if(!commitCompleted&&(overlappedPrepass||owner.histories.some(r=>r.initial)))await queueDoneMeasured(this.device,timing,'retirement');}catch(error){retirementError=error;}
      finally{try{if(!shadowValuesAccepted)rollbackShadowValues(owner,shadowCandidate);}catch(error){retirementError??=error;}prevalidatedGuardFrames.delete(owner);owner.releaseHistoryResetSeeds();if(this.sceneAssets)this.sceneAssets.candidateMeshes=null;if(meshCandidate&&!meshesCommitted){this.sceneAssets.rollbackMeshes(meshCandidate);this.meshes=oldMeshes;}owner.frameHistoryReset=null;owner.reuse?.begin();owner.temporal?.rollback();owner.topology?.rollback();try{if(scopes){scopes=false;await popErrorScopePair(this.device,timing,'retirement');}}catch(error){retirementError??=error;}finally{this.busy=false;cpu?.finish();}}
      if(retirementError&&!frameError)throw retirementError;
    }
  }
  rigid(v) {
    const rows=[v.slice(0,3),v.slice(4,7),v.slice(8,11)],dot=(a,b)=>a.reduce((s,x,i)=>s+x*b[i],0);
    if([v[3],v[7],v[11]].some(x=>x!==0)||v[15]!==1||rows.some(a=>Math.abs(dot(a,a)-1)>1e-4)||Math.abs(dot(rows[0],rows[1]))>1e-4||Math.abs(dot(rows[0],rows[2]))>1e-4||Math.abs(dot(rows[1],rows[2]))>1e-4)throw fail('WEBGPU_AUTHORING_RIGID_WORLD_REQUIRED');
    for(let i=0;i<3;i++)for(let j=0;j<3;j++)if(Math.abs(v[16+i*4+j]-rows[i][j])>1e-4)throw fail('WEBGPU_AUTHORING_NORMAL_WORLD_REQUIRED');
  }
  inspectMotion(){return this.authoring?.motionObservation?clone(this.authoring.motionObservation):null;}
  inspectAppearanceReset(){return this.authoring?.appearanceResetObservation?clone(this.authoring.appearanceResetObservation):null;}
  inspectFrustumCulling(){return this.authoring?.cullingObservation?clone(this.authoring.cullingObservation):null;}
  inspectShadows(){return [...(this.authoring?.shadows?.values()||[])].map(p=>({id:p.metadata.id,resource:p.metadata.resource,mapCount:p.metadata.mapCount,arraySize:p.metadata.arraySize,generation:p.generation,contentSha256:p.metadata.contentSha256}));}
  async readGrassPopulation(first=0,count){if(this.busy||this.preparing||this.applying||this.reading||this.measuring||this.disposed)throw fail('WEBGPU_AUTHORING_BUSY');this.reading=true;try{return await captureGrassPopulation(this.authoring,first,count);}finally{this.reading=false;}}
  /** Explicit accepted-map diagnostic. Normal frames never copy the shadow image to CPU. */
  async readShadow(id,layer=0){
    if(this.busy||this.preparing||this.applying||this.reading||this.measuring||this.disposed)throw fail('WEBGPU_AUTHORING_BUSY');
    const p=[...(this.authoring?.shadows.values()||[])].find(p=>p.metadata.id===id);
    if(this.options.diagnosticShadows!==true||!p||!Number.isInteger(layer)||layer<0||layer>=p.metadata.mapCount)throw fail('WEBGPU_SHADOW_DIAGNOSTIC');
    const size=p.metadata.arraySize,row=Math.ceil(size*4/256)*256,bytes=row*size;
    const read=this.own(this.device.createBuffer({label:'diagnostic-shadow',size:bytes,usage:GPUBufferUsage.COPY_DST|GPUBufferUsage.MAP_READ}),false,bytes);this.reading=true;
    try{const e=this.device.createCommandEncoder();e.copyTextureToBuffer({texture:p.front,origin:[0,0,layer]},{buffer:read,bytesPerRow:row},[size,size]);this.device.queue.submit([e.finish()]);await read.mapAsync(GPUMapMode.READ);const raw=new Float32Array(read.getMappedRange()),result=new Float32Array(size*size);for(let y=0;y<size;y++)result.set(raw.subarray(y*row/4,y*row/4+size),y*size);this.report.diagnosticShadowReadbackBytes=(this.report.diagnosticShadowReadbackBytes||0)+bytes;return result;}
    finally{if(read.mapState==='mapped')read.unmap();read.destroy();this.owned.delete(read);this.resourceBytes.delete(read);this.memory();this.reading=false;}
  }
  inspectHistory(){return (this.authoring?.histories||[]).map(r=>({id:r.definition.id,resource:r.id,resetScope:r.definition.resetScope,valid:r.valid,frames:r.frames,generation:r.generation,resetReason:r.resetReason,width:r.width,height:r.height}));}
  async readBuffer(id) {
    if(this.measuring||this.busy||this.applying||this.preparing||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');const r=this.authoring.resources.get(id);if(!r||r.lifetime==='FrameTransient')throw fail('WEBGPU_AUTHORING_TRANSIENT_READ',id);this.reading=true;
    const read=this.own(this.device.createBuffer({size:r.bytes,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,r.bytes);
    try{const e=this.device.createCommandEncoder();e.copyBufferToBuffer(r.front,0,read,0,r.bytes);this.device.queue.submit([e.finish()]);await read.mapAsync(GPUMapMode.READ);const values=new Float32Array(read.getMappedRange()).slice();read.unmap();this.report.diagnosticTensorReadbackBytes=(this.report.diagnosticTensorReadbackBytes||0)+r.bytes;return values;}
    finally{read.destroy();this.owned.delete(read);this.resourceBytes.delete(read);this.memory();this.reading=false;}
  }
  async readSceneTexture(id,level=0) {
    if(this.measuring||this.busy||this.applying||this.preparing||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    const m=this.sceneAssets?.materials.get(id);if(!m||!Number.isInteger(level)||level<0||level>=m.definition.mips.length)throw fail('WEBGPU_SCENE_TEXTURE_LEVEL');this.reading=true;
    const w=Math.max(1,m.definition.width>>level),h=Math.max(1,m.definition.height>>level),row=Math.ceil(w*4/256)*256;
    const read=this.own(this.device.createBuffer({size:row*h,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,row*h);
    try{const e=this.device.createCommandEncoder();e.copyTextureToBuffer({texture:m.texture,mipLevel:level},{buffer:read,bytesPerRow:row},[w,h]);this.device.queue.submit([e.finish()]);await read.mapAsync(GPUMapMode.READ);const mapped=new Uint8Array(read.getMappedRange()),result=new Uint8Array(w*h*4);for(let y=0;y<h;y++)result.set(mapped.subarray(y*row,y*row+w*4),y*w*4);read.unmap();this.report.diagnosticTextureReadbackBytes=(this.report.diagnosticTextureReadbackBytes||0)+row*h;return result;}
    finally{read.destroy();this.owned.delete(read);this.resourceBytes.delete(read);this.memory();this.reading=false;}
  }
  async readSceneDepth() {
    if(this.measuring||this.busy||this.applying||this.preparing||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    if(!this.authoring?.depth)throw fail('WEBGPU_VIEW_DEPTH_NOT_DECLARED');this.reading=true;
    const row=Math.ceil(this.width*4/256)*256,read=this.own(this.device.createBuffer({size:row*this.height,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,row*this.height);
    try{const e=this.device.createCommandEncoder();e.copyTextureToBuffer({texture:this.authoring.depthAccepted},{buffer:read,bytesPerRow:row},[this.width,this.height]);this.device.queue.submit([e.finish()]);await read.mapAsync(GPUMapMode.READ);const raw=new Float32Array(read.getMappedRange()),result=new Float32Array(this.width*this.height);for(let y=0;y<this.height;y++)result.set(raw.subarray(y*row/4,y*row/4+this.width),y*this.width);read.unmap();this.report.diagnosticDepthReadbackBytes=(this.report.diagnosticDepthReadbackBytes||0)+row*this.height;return result;}
    finally{read.destroy();this.owned.delete(read);this.resourceBytes.delete(read);this.memory();this.reading=false;}
  }
  async measure(frame) {
    if(!this.timestampAvailable){this.report.gpuTiming={supported:false};return;}
    if(this.measuring||this.busy||this.preparing||this.applying||this.reading||this.disposed)throw fail('WEBGPU_AUTHORING_BUSY');
    const ownedFrame=clone(frame);this.measuring=true;
    try{this.measurementPromise=this.measureOwned(ownedFrame);return await this.measurementPromise;}finally{this.measuring=false;this.measurementTiming=null;this.measurementPromise=null;}
  }
  async measureOwned(frame){
    let t=null,error=null;const samples=[],logicalBytesBefore=this.report.logicalGpuBytes;
    this.report.gpuTiming={schemaVersion:2,supported:true,status:'initializing'};
    try{
      t=await createMeasurement(this);this.measurementTiming=t;
      this.report.gpuTiming.queryCapacity=t.count;this.report.gpuTiming.queryCreationValidated=t.creationValidated;
      for(let i=0;i<16;i++){
        t.index=0;t.passes=[];t.cpu=null;const start=performance.now();await this.draw(frame,t);const drawWallMilliseconds=performance.now()-start,readStarted=performance.now();let passes;
        try{await t.read.mapAsync(GPUMapMode.READ);passes=readPassTimings(t,new BigUint64Array(t.read.getMappedRange()));}
        finally{t.read.unmap();}
        const queryReadbackMilliseconds=performance.now()-readStarted;
        if(i>=4)samples.push({passes,cpu:t.cpu,submissions:t.submissionTimings,drawWallMilliseconds,queryReadbackMilliseconds});
      }
      this.report.gpuTiming={schemaVersion:2,supported:true,status:'passed',warmup:4,frames:12,unit:'ms',...aggregateMeasurements(samples),queryCapacity:t.count,queryCreationValidated:t.creationValidated,maxQueriesUsed:Math.max(...samples.map(s=>s.passes.length*2)),logicalBytes:this.report.logicalGpuBytes,logicalBytesBefore,diagnosticBufferBytes:t.count*16,
        scope:'All timestamped Geometry/compute/guard/raster/shadow/layer/depth/guides/post plus Layer snapshot and History copy spans, commit Resolve/Present. The transfer spans include measurement-only empty marker overhead; normal Draw adds no marker passes. legacyStageSum preserves the previous pass scope. Other copies/receipt-copy/query-resolve, queue gaps/maps/compositor are excluded. CPU-wall intervals overlap GPU execution.',
        nativeScope:'Frozen accepted rendering frame only: no Native prepare/update/commit, no simulation advance. Renderer History may still advance from repeated successful rendering; accepted Native time/state remain unchanged.',
        normalPixelReadbackBytes:this.report.normalImageReadbackBytes??this.report.normalPixelReadbackBytes??0};
    }catch(failure){error=failure;this.report.gpuTiming={...this.report.gpuTiming,status:'failed',error:String(failure.message||failure),completedSamples:samples.length};throw failure;}
    finally{if(t)try{await releaseMeasurement(this,t);}catch(cleanup){this.report.gpuTiming.status='failed';this.report.gpuTiming.cleanupError=String(cleanup.message||cleanup);this.report.gpuTiming.error??=this.report.gpuTiming.cleanupError;if(!error)throw cleanup;}}
  }
  async dispose() { await this.measurementPromise?.catch(()=>{});if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');try{await this.authoring?.dispose();}finally{this.authoring=null;try{await this.sceneAssets?.dispose();}finally{this.sceneAssets=null;await super.dispose();}} }
}
