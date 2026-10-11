import { WebGpuRenderer } from './webgpu-renderer.mjs';
import { WebGpuPreparation } from './webgpu-preparation.mjs';
import { WebGpuSceneResources, validateScenePacket, validateForwardFrame, validateSceneAgainstPlan, validateWorldGridPlan, validateWorldGridFrame, validateWorldGridScene, sceneInstanceCapacity, validateTexture } from './webgpu-scene.mjs';
import { currentViewUniforms, writeCurrentView } from './webgpu-view.mjs';
import { prepareMotionFrame, motionTableFloatCount, motionTableFloatCountFor, validateMotionFrame } from './webgpu-motion.mjs';
import { validatePassResourceLayout, passUniformByteSize, readOnlyArenaSlices, validatePostKernel } from './webgpu-resources.mjs';
import { ComputeReuseState, validateComputeReusePlan } from './webgpu-compute-reuse.mjs';
import { validateGBufferMetadata, checkGBufferLimits, prepareGBuffer, prepareGBufferMaterial, prepareGBufferLighting,
  encodeGBufferLighting, encodeGBufferGuides, gbufferDefaultGroup, gbufferSurfaceUvIdentityGroup, hasGBufferSurfaceUv, hasGBufferDeformation, rawGBufferAttachment, gbufferRasterMode } from './webgpu-gbuffer.mjs';
import {validateLayerMetadata,validateLayerFrame,selectedLayerObjects,prepareLayers,encodeLayerDepth} from './webgpu-layers.mjs';
import {validateLightingMetadata,prepareLightingBindings,lightingUniformBytes} from './webgpu-lighting.mjs';

import {validateCubeMetadata,checkCubeLimits,prepareCubes} from './webgpu-cubes.mjs';
import {validateShadowMetadata,shadowOwnedBytes,validateShadowFrame,prepareShadows,encodeShadows,commitShadows,shadowKinds,shadowView,shadowUniformValues} from './webgpu-shadows.mjs';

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
  if(![1,2,3,4,5,6,7,8,9,10].includes(p.schemaVersion)||!['forward-v1','deferred-surface-v1'].includes(p.geometry)||!Array.isArray(p.passes)||p.passes.length>(p.resourceProfile==='BoundedComposition'?32:24)||m.passes.length!==p.passes.length||(p.buffers||[]).length>24||(p.histories||[]).length>4||(p.geometryInputs||[]).length>16)throw fail('WEBGPU_AUTHORING_PLAN');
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
    if(a.id!==r.id||a.kind!==r.kind||producer.has(r.output)||!['shader','compute','copy','tone','fxaa','gbuffer-lighting','gbuffer-layer'].includes(r.kind)||!!a.artifact!==!!(r.program||r.kind==='fxaa'))throw fail('WEBGPU_AUTHORING_PASS',r.id);
    if(!['gbuffer-lighting','gbuffer-layer'].includes(r.kind))validatePostKernel(r,a);
    if(r.kind==='fxaa'&&(!['shader','tone','fxaa'].includes(producer.get(r.input)?.kind)||producer.get(r.input)?.outputSpace!=='SrgbColor'))throw fail('WEBGPU_POST_KERNEL_ABI');
    for(const id of [r.input,r.auxiliaryInput,...Object.values(r.samples||{}).map(s=>s.resource)].filter(Boolean))if(!seen.has(id))throw fail('WEBGPU_AUTHORING_DEPENDENCY',id);
    producer.set(r.output,r);seen.add(r.output);if(r.computePair){producer.set(r.computePair.secondResource,r);seen.add(r.computePair.secondResource);}
    if(!same(Object.keys(r.uniforms||{}).sort(),a.uniforms.map(u=>u.name).sort())||a.uniforms.some(u=>!Number.isInteger(u.offset)||u.offset<0||r.uniforms[u.name].length!==u.count||!r.uniforms[u.name].every(finite)))throw fail('WEBGPU_AUTHORING_UNIFORM_METADATA',r.id);
    const layout=validatePassResourceLayout(r,a);
    if(a.samples.length!==Object.keys(r.samples||{}).length||a.samples.some((s,j)=>!same(r.samples[s.name],{kind:s.kind,resource:s.resource,semantic:s.semantic,filter:s.filter,address:s.address})||s.binding!==(layout?layout.samples[j].binding:5+j)||s.uniformOffset!==a.uniformFloatCount+j*16||s.metadataFloats!==16))throw fail('WEBGPU_AUTHORING_SAMPLE_METADATA',r.id);
    if(a.samples.some(s=>s.kind==='motion2D')!==(a.motionTableBinding!==undefined))throw fail('WEBGPU_MOTION_ABI');
    if(a.motionTableBinding!==undefined&&a.previousViewRay!==(r.program.nodes.some(n=>['PreviousViewIncidentDirection','PreviousViewIncidentValid'].includes(n.operation))))throw fail('WEBGPU_MOTION_ABI');
    if(a.samples.some(s=>s.kind==='motion2D'&&(s.resource!=='objectId'||s.filter!=='Nearest'||s.address!=='Clamp'||s.semantic!=='None'))||a.motionTableBinding!==undefined&&(a.motionTableBinding!==(layout?layout.motionTableBinding:5+a.samples.length)||!a.samples.some(s=>s.kind==='motion2D'))||!a.samples.some(s=>s.kind==='motion2D')&&a.motionTableBinding!==undefined)throw fail('WEBGPU_MOTION_ABI');
    if(![0,24,44].includes(a.viewUniformFloatCount||0)||a.samples.some(s=>s.kind==='depth2D'&&(s.resource!=='depth'||s.filter!=='Nearest'||s.address!=='Clamp'||s.semantic!=='None')))throw fail('WEBGPU_VIEW_ABI');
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
    if(!r||![320,384].includes(a.uniformByteCount)||a.uniformByteCount!==(a.fields.length?384:320)||a.textures.length>4||a.fields.length>4||a.uniforms.length>16||!same(a.textures.map(t=>t.name),resources.filter(t=>t.kind==='texture2D').map(t=>t.name))||!same(a.fields,resources.filter(t=>t.kind==='storageBuffer').map(t=>t.name).sort())||a.artifact.entryPoint!==(m.gbuffer?(hasGBufferSurfaceUv(m)?'fragmentGBufferBaseMain':'fragmentGBufferMain'):'fragmentHdrMain'))throw fail('WEBGPU_MATERIAL_METADATA');
    const fixed=new Set(['sampled','factor','uv','metallic','roughness','worldNormal','worldPosition','worldTangent','worldBitangent','worldViewDirection']),counts={Bool:1,Float:1,Float2:2,Float3:3,Float4:4};
    const uniforms=r.fragment.nodes.filter(n=>n.operation==='Uniform'&&!fixed.has(n.name)).sort((a,b)=>a.name<b.name?-1:a.name>b.name?1:0).map(n=>({name:n.name,type:n.type,count:counts[n.type]}));
    if(!same(a.uniforms,uniforms)||a.textures.some((t,i)=>t.semantic!==resources.filter(r=>r.kind==='texture2D')[i].semantic))throw fail('WEBGPU_MATERIAL_METADATA');
    const shadows=resources.filter(r=>shadowKinds.has(r.kind)).map(r=>({name:r.name,kind:r.kind}));
    if(!same(a.shadows||[],shadows)||shadows.length>1||shadows.length&&(!m.gbuffer||a.shadowUniformByteCount!==(shadows[0].kind.includes('Cascades')?384:80)))throw fail('WEBGPU_MATERIAL_SHADOW_METADATA');
  }
  return cubes;
}
function drawSceneRaster(host,owner,raster,frame,uv=false,context=null,deformation=false){
  const surface=context?.surface||owner.gbuffer,defaultProgram=deformation?surface.default.deformation:uv?surface.default.surfaceUv:surface?.default;
  const defaultPipeline=defaultProgram?.pipeline||host.forward;
  raster.setPipeline(defaultPipeline);raster.setBindGroup(0,host.frameGroup);raster.setBindGroup(1,host.materialGroup);
  for(let i=0;i<frame.instances.length;i++){
    const x=frame.instances[i];if(context&&!context.selected.has(x.objectId))continue;
    const mesh=host.meshes.find(m=>m.name===x.meshId),asset=host.sceneAssets?.materials.get(x.materialId);
    const material=asset?.program?(surface?.materialPrograms||owner.materialPrograms).get(asset.program.definition.id):null,program=deformation?material?.deformation:uv?material?.surfaceUv:material;
    if(asset?.program&&!program)throw fail('WEBGPU_MATERIAL_PROGRAM_BINDING');
    raster.setPipeline(program?.pipeline||defaultPipeline);raster.setBindGroup(0,host.frameGroup);raster.setBindGroup(1,asset?.group||host.materialGroup);
    if(program)raster.setBindGroup(2,owner.materialGroup(asset,program));else if(surface)raster.setBindGroup(2,gbufferDefaultGroup(owner,uv,surface,deformation));
    if(uv||deformation)raster.setBindGroup(3,gbufferSurfaceUvIdentityGroup(owner,program||defaultProgram,context?.ids||host.ids));
    raster.setVertexBuffer(0,owner.safe.get(x.meshId)?.back||mesh.vertex);raster.setVertexBuffer(1,host.instances,i*160,160);
    if(surface?.metadata.deformationResourceId)raster.setVertexBuffer(2,mesh.previousWorld);
    raster.setIndexBuffer(mesh.index,'uint32');raster.drawIndexed(mesh.count,1);
  }
  raster.end();
}
/** One coherent full MRT when supported, otherwise the exact owned replay path. */
export function encodeSceneGBufferRaster(host,owner,encoder,frame,timing=null,context=null){
  const g=context?.surface||owner.gbuffer,layer=context?.metadata.id;
  const textures=g.rasterMode==='full'?[...g.planes,g.surfaceUv,...(g.deformation?[g.deformation]:[])]:g.planes;
  const colorAttachments=textures.map(t=>({view:t.createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]}));
  colorAttachments.push({view:(context?.ids||host.ids).createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]});
  const depth=t=>({view:t.createView(),depthLoadOp:'clear',depthStoreOp:'store',depthClearValue:1});
  const primary=encoder.beginRenderPass({label:layer?'layer-'+layer+'-gbuffer':'common-gbuffer',...host.timestamps(timing),colorAttachments,depthStencilAttachment:depth(context?.rasterDepth||host.depth)});
  drawSceneRaster(host,owner,primary,frame,false,context);
  if(g.surfaceUv&&g.rasterMode!=='full'){
    const auxiliary=g.rasterMode==='auxiliary',outputs=auxiliary?[g.surfaceUv,g.deformation]:[g.surfaceUv];
    const raster=encoder.beginRenderPass({label:(layer?'layer-'+layer:'common-gbuffer')+(auxiliary?'-auxiliary':'-surface-uv'),...host.timestamps(timing),
      colorAttachments:outputs.map(t=>({view:t.createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]})),depthStencilAttachment:depth(g.surfaceUvDepth)});
    drawSceneRaster(host,owner,raster,frame,true,context);
  }
  if(g.deformation&&g.rasterMode!=='full'&&g.rasterMode!=='auxiliary'){
    const raster=encoder.beginRenderPass({label:(layer?'layer-'+layer:'common-gbuffer')+'-deformation',...host.timestamps(timing),
      colorAttachments:[{view:g.deformation.createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]}],depthStencilAttachment:depth(g.deformationDepth)});
    drawSceneRaster(host,owner,raster,frame,false,context,true);
  }
}
export function allocationBudget(m,w,h,device,sceneBytes=0,cubes=[],enforce=true) {
  checkCubeLimits(cubes,device,m);
  checkGBufferLimits(m,device);
  const p=m.plan;let storage=0,owned=52+cubes.reduce((sum,a)=>sum+a.logicalBytes,0)+shadowOwnedBytes(m,device);
  const bound=(e,c=4,copies=2)=>{const [x,y]=extent(e,w,h),bytes=x*y*c*4;if(!Number.isInteger(x)||!Number.isInteger(y)||x<1||y<1||!c)throw fail('WEBGPU_AUTHORING_EXTENT');if(bytes>device.limits.maxStorageBufferBindingSize||bytes>device.limits.maxBufferSize)throw fail('WEBGPU_AUTHORING_BUFFER_LIMIT',`${bytes} bytes; binding limit ${device.limits.maxStorageBufferBindingSize}; buffer limit ${device.limits.maxBufferSize}`);return bytes*copies;};
  if(!m.gbuffer)owned+=bound({width:w,height:h})+48;
  for(const b of p.buffers||[]){storage+=bound(b.extent,channels(b.format),1);owned+=bound(b.extent,channels(b.format),b.lifetime==='FrameTransient'?1:2)+48;}
  for(const r of p.passes){if(['shader','tone','fxaa','gbuffer-lighting','gbuffer-layer'].includes(r.kind))owned+=w*h*32+48;const a=m.passes.find(a=>a.id===r.id);if(a.artifact){const lighting=['gbuffer-lighting','gbuffer-layer'].includes(r.kind),bytes=lighting?320:passUniformByteSize(a);if(a.resourceLayout&&bytes>device.limits.maxUniformBufferBindingSize)throw fail('WEBGPU_AUTHORING_UNIFORM_LIMIT');owned+=(lighting?0:64)+bytes;}}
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
  for(const r of p.passes)if(['shader','tone','fxaa','gbuffer-lighting','gbuffer-layer'].includes(r.kind))sizes.set(r.output,{bytes:bound({width:w,height:h},4,1)});
  const arenaBytes=Math.max(0,...m.passes.map(a=>readOnlyArenaSlices(a,sizes)?.bytes||0));
  if(arenaBytes>device.limits.maxStorageBufferBindingSize||arenaBytes>device.limits.maxBufferSize)throw fail('WEBGPU_AUTHORING_ARENA_LIMIT',`${arenaBytes} bytes; binding limit ${device.limits.maxStorageBufferBindingSize}; buffer limit ${device.limits.maxBufferSize}`);
  owned+=arenaBytes;
  for(const g of p.geometryInputs||[]){const b=(p.buffers||[]).find(b=>b.resource===g.resource);if(!b)throw fail('WEBGPU_AUTHORING_GEOMETRY_BINDING');const bytes=bound(b.extent,channels(b.format),1);storage+=bytes+32;owned+=bytes*2+48;}
  if(storage>(p.storageBufferBudget||67108864))throw fail('WEBGPU_AUTHORING_STORAGE_BUDGET');
  const requiredLogicalBytes=owned+w*h*20+sceneBytes+5336;
  if(enforce&&requiredLogicalBytes>m.transactionOwnedByteBudget)throw fail('WEBGPU_AUTHORING_OWNER_BUDGET',`${requiredLogicalBytes} > ${m.transactionOwnedByteBudget}`);
  return {storage,owned,requiredLogicalBytes,ownerByteBudget:m.transactionOwnedByteBudget,withinBudget:requiredLogicalBytes<=m.transactionOwnedByteBudget,arenaBytes,rasterModes};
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
 let i=t.x+t.y*groups.x*64u;if(i>=p.count){return;}
 if(p.geometry==0u){if(!finite(values[i])){reject(i);}return;}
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
  constructor(host,manifest,url) { if(!manifest||typeof manifest!=='object')throw fail('WEBGPU_AUTHORING_MANIFEST');this.host=host;this.device=host.device;this.preparation=host.preparation??=new WebGpuPreparation(this.device,host.report,4,host.options?.onPreparationProgress);this.manifest=clone(manifest);this.plan=this.manifest.plan;this.url=url;this.owned=new Set();this.resources=new Map();this.safe=new Map();this.passes=new Map();this.materialPrograms=new Map();this.textures=new Map();this.histories=[];this.frames=0;this.generation=1;this.disposed=false; }
  own(resource,bytes) { const total=(this.ownedBytes||0)+bytes;if(total>this.manifest.transactionOwnedByteBudget){resource.destroy();throw fail('WEBGPU_AUTHORING_OWNER_BUDGET');}this.ownedBytes=total;this.owned.add(resource);return this.host.own(resource,false,bytes); }
  release(resource) { if(!this.owned.delete(resource))return;const bytes=this.host.resourceBytes.get(resource)||0;resource.destroy();this.host.owned.delete(resource);this.host.resourceBytes.delete(resource);this.ownedBytes-=bytes;this.host.memory(); }
  buffer(name,bytes,usage,data) {
    if(!Number.isSafeInteger(bytes)||bytes<4||bytes>this.device.limits.maxBufferSize||bytes>this.device.limits.maxStorageBufferBindingSize)throw fail('WEBGPU_AUTHORING_BUFFER_LIMIT',name);
    const b=this.own(this.device.createBuffer({label:name,size:bytes,usage:usage|GPUBufferUsage.COPY_DST|GPUBufferUsage.COPY_SRC}),bytes);
    try{if(data)this.device.queue.writeBuffer(b,0,data);return b;}catch(error){this.release(b);throw error;}
  }
  data(id,width,height,count=4,lifetime='Retained') {
    const bytes=width*height*count*4,usage=GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX;
    const r={id,width,height,channels:count,bytes,lifetime,front:this.buffer(id+'-accepted',bytes,usage)};
    r.back=lifetime==='FrameTransient'?r.front:this.buffer(id+'-candidate',bytes,usage);this.resources.set(id,r);return r;
  }
  current(id) { const r=this.resources.get(id);if(!r)throw fail('WEBGPU_AUTHORING_RESOURCE',id);return r.history?(this.frameHistoryReset?.has(id)?r.initial||r.back:r.front):this.reuse?.reusedResources.has(id)?r.front:r.back; }
  async module(code,label) {
    try{return await this.preparation.module(code,label);}catch(error){if(error.compilationErrors)throw fail('WEBGPU_AUTHORING_WGSL',label+' '+error.compilationErrors.join('; '));throw error;}
  }
  async initialize() {
    return this.preparation.stage('owner-initialize',()=>this.initializeResources());
  }
  async initializeResources() {
    const m=this.manifest,p=this.plan;
    const cubes=await validateManifest(m);
    if(p.geometryInputs?.some(g=>g.worldGrid)||p.layers?.length||p.shadows?.length){
      if(!this.host.sceneAssets?.scene)throw fail(p.shadows?.length?'WEBGPU_SHADOW_SCENE_REQUIRED':p.layers?.length?'WEBGPU_LAYER_SCENE_REQUIRED':'WEBGPU_WORLD_GRID_SCENE_REQUIRED');
      validateSceneAgainstPlan(this.host.sceneAssets.scene,m);
    }
    this.reuse=new ComputeReuseState(p,m.cubes);
    if(m.schemaVersion!==1||m.profile!==profile||!p||![1,2,3,4,5,6,7,8,9,10].includes(p.schemaVersion)||!Array.isArray(p.passes)||p.passes.length>(p.resourceProfile==='BoundedComposition'?32:24))throw fail('WEBGPU_AUTHORING_MANIFEST');
    const w=this.host.width,h=this.host.height;this.width=w;this.height=h;
    const budget=allocationBudget(m,w,h,this.device,this.host.sceneAssets?.logicalBytes||0,cubes),{storage,owned}=budget;
    this.host.report.publicationBudget={profile:p.resourceProfile,requestedSize:[w,h],requiredLogicalBytes:budget.requiredLogicalBytes,ownerByteBudget:m.transactionOwnedByteBudget,arenaBytes:budget.arenaBytes,rasterModes:budget.rasterModes,deviceLimits:{maxBufferSize:this.device.limits.maxBufferSize,maxStorageBufferBindingSize:this.device.limits.maxStorageBufferBindingSize},scope:'logical owned GPU resources including candidate and History; not measured VRAM'};
    this.storageBytes=storage;this.expectedOwnedBytes=owned;
    prepareCubes(this,cubes);
    for(const item of m.textures||[]){const t=clone(item.texture);await validateTexture(t,false);const texture=this.own(this.device.createTexture({label:item.id,size:[t.width,t.height],mipLevelCount:t.mips.length,format:t.colorSpace==='Srgb'?'rgba8unorm-srgb':'rgba8unorm',usage:GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_DST}),t.decoded.reduce((sum,b)=>sum+b.length,0));for(let level=0;level<t.mips.length;level++){const width=Math.max(1,t.width>>level),height=Math.max(1,t.height>>level);this.device.queue.writeTexture({texture,mipLevel:level},t.decoded[level],{bytesPerRow:width*4},[width,height]);}this.textures.set(item.resource,{...t,mipCount:t.mips.length,channels:4,texture});}
    if(!m.gbuffer)this.data('extracted',w,h);
    for(const b of p.buffers||[]) {
      const [x,y]=extent(b.extent,w,h),c=channels(b.format);
      if(!Number.isInteger(x)||!Number.isInteger(y)||x<1||y<1||!c)throw fail('WEBGPU_AUTHORING_EXTENT',b.resource);
      this.data(b.resource,x,y,c,b.lifetime);
    }
    for(const pass of p.passes)if(['shader','tone','fxaa','gbuffer-lighting','gbuffer-layer'].includes(pass.kind))this.data(pass.output,w,h);
    if(m.gbuffer&&resourceReferenced(m,m.gbuffer.guidesResourceId))this.data(m.gbuffer.guidesResourceId,w,h);
    if(hasGBufferSurfaceUv(m)&&resourceReferenced(m,m.gbuffer.surfaceUvResourceId))this.data(m.gbuffer.surfaceUvResourceId,w,h);
    if(hasGBufferDeformation(m)&&resourceReferenced(m,m.gbuffer.deformationResourceId))this.data(m.gbuffer.deformationResourceId,w,h);
    for(const layer of p.layers||[])this.data(layer.depthResource,w,h);
    for(const x of p.histories||[]) {
      const [a,b]=extent(x.extent,w,h),r=this.data(x.resource,a,b);r.history=true;r.definition=x;r.generation=1;r.frames=0;this.histories.push(r);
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
      const metadata=m.passes.find(x=>x.id===recipe.id);if(!metadata||!['shader','compute','copy','tone','fxaa','gbuffer-lighting','gbuffer-layer'].includes(recipe.kind))throw fail('WEBGPU_AUTHORING_PASS',recipe.id);
      this.passes.set(recipe.id,{recipe,metadata,uniforms:clone(recipe.uniforms||{})});
    }
    await this.preparation.map([
      ['owner-layers',()=>prepareLayers(this)],['owner-shadows',()=>prepareShadows(this)],
      ['owner-materials',()=>this.preparation.map(m.materialPrograms||[],metadata=>this.prepareMaterial(metadata),'owner-materials')],
      ['owner-passes',()=>this.preparation.map([...this.passes.values()],pass=>this.preparePass(pass),'owner-passes')]
    ],([name,operation])=>this.preparation.stage(name,operation));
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
  }
  async prepareMaterial(metadata){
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
      if(['gbuffer-lighting','gbuffer-layer'].includes(recipe.kind)){await prepareGBufferLighting(this,pass);return;}
      pass.arena=readOnlyArenaSlices(metadata,this.resources);
      if(!metadata.artifact)return;
      const path=metadata.artifact.wgsl;
      if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(path))throw fail('WEBGPU_AUTHORING_ARTIFACT_PATH');
      const response=await this.preparation.fetchBytes(new URL(path,this.url));if(!response.ok)throw fail('WEBGPU_AUTHORING_FETCH',path);
      const bytes=response.bytes,hash=[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
      if(hash!==metadata.artifact.wgslSha256)throw fail('WEBGPU_AUTHORING_ARTIFACT_HASH',recipe.id);
      const module=await this.module(new TextDecoder().decode(bytes),recipe.id);
      const bindings=metadata.artifact.bindings;
      if(bindings.some(b=>b.group!==0||!['read-only-storage-buffer','storage-buffer','uniform-buffer','sampled-texture'].includes(b.kind)))throw fail('WEBGPU_AUTHORING_ABI',recipe.id);
      let layout='auto';
      if(bindings.some(b=>b.kind==='sampled-texture')) {
        if(metadata.requiresDepth&&!this.depth)throw fail('WEBGPU_VIEW_DEPTH_BINDING');
        const group=this.preparation.groupLayout({entries:bindings.map(b=>({binding:b.binding,visibility:GPUShaderStage.COMPUTE,
          ...(b.kind==='sampled-texture'?{texture:{sampleType:metadata.samples.some(s=>s.binding===b.binding&&s.kind==='motion2D')?'uint':'unfilterable-float',viewDimension:metadata.samples.some(s=>s.binding===b.binding&&(s.kind==='textureCube'||shadowKinds.has(s.kind)))?'2d-array':'2d'}}:{buffer:{type:b.kind==='uniform-buffer'?'uniform':b.kind==='storage-buffer'?'storage':'read-only-storage',minBindingSize:b.minBindingSize||0}})}))});
        layout=this.preparation.pipelineLayout({bindGroupLayouts:[group]});
      }
      pass.pipeline=await this.preparation.computePipeline({label:recipe.id,layout,compute:{module,entryPoint:'authoredMain'}});
      pass.params=this.buffer(recipe.id+'-parameters',64,GPUBufferUsage.UNIFORM);
      pass.values=this.buffer(recipe.id+'-uniforms',passUniformByteSize(metadata),metadata.resourceLayout?GPUBufferUsage.UNIFORM:GPUBufferUsage.STORAGE);
  }
  materialGroup(asset,program){const p=asset.program;if(!p)throw fail('WEBGPU_MATERIAL_PROGRAM_BINDING');return this.device.createBindGroup({layout:program.layout,entries:program.bindings.map(b=>{
    let resource;if(b.binding===0)resource={buffer:p.uniform};else if(b.binding>=1&&b.binding<=4){const r=program.metadata.textures[b.binding-1];resource=p.textures.get(r.name).createView();}else if(b.binding===7)resource={buffer:p.shadowUniform};else if(b.binding===8)resource=shadowView(this,p.definition.shadows[0].resource);else if(b.binding>=12&&b.binding<=15){const name=program.metadata.fields[b.binding-12],field=p.definition.fields.find(f=>f.name===name);resource={buffer:this.current(field.resource)};}else throw fail('WEBGPU_MATERIAL_BINDING_ABI');return{binding:b.binding,resource};})});}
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
  reset(r) { const data=this.initialData(r);this.device.queue.writeBuffer(r.front,0,data);this.device.queue.writeBuffer(r.back,0,data); }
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
    this.pendingHistoryReset=null;
  }
  setUniform(id,name,values) {
    const p=this.passes.get(id),u=p?.metadata.uniforms.find(x=>x.name===name);
    if(!u||values.length!==u.count||!values.every(finite))throw fail('WEBGPU_AUTHORING_UNIFORM');
    if(values.every((v,i)=>Object.is(v,p.uniforms[name][i])))return;
    p.uniforms[name]=values.slice();
    if((p.recipe.historyClocks||[]).includes(name)||(p.recipe.numericHistoryInputs||[]).includes(name))return;
    if(this.motionTable)return; // Compare appearance against the last successful frame.
    this.resetHistory(this.histories.some(r=>r.definition.resetScope==='View'),'appearance-change');
  }
  group(pass) {
    const m=pass.metadata,r=pass.recipe,out=this.resources.get(r.output),data=new Float32Array(passUniformByteSize(m)/4);
    for(const u of m.uniforms)data.set(pass.uniforms[u.name],u.offset);
    for(const s of m.samples){const a=s.kind==='texture2D'?(this.textures.get(s.resource)||rawGBufferAttachment(this,s.resource)):['depth2D','motion2D'].includes(s.kind)?{width:this.width,height:this.height,channels:1}:s.kind==='textureCube'?this.cubes.get(s.resource):shadowKinds.has(s.kind)?{width:this.shadows.get(s.resource)?.metadata.arraySize,height:this.shadows.get(s.resource)?.metadata.arraySize,channels:1}:this.resources.get(s.resource);if(!a)throw fail('WEBGPU_AUTHORING_SAMPLE',s.resource);data.set([a.width,a.height,['textureCube','texture2D'].includes(s.kind)?a.mipCount:1,s.filter==='Linear'?1:0,s.address==='Repeat'?1:0,a.channels],s.uniformOffset);}
    if(pass.arena)for(const s of m.samples)if(s.binding===pass.arena.binding){const slice=pass.arena.slices.find(a=>a.resource===s.resource);data.set([slice.baseWord%65536,Math.floor(slice.baseWord/65536)],s.uniformOffset+6);}
    if(m.viewUniformFloatCount)writeCurrentView(data,m.uniformFloatCount+m.samples.length*16,m.viewUniformFloatCount,this.view);
    if(m.shadowUniformFloatCount){const sample=m.samples.find(s=>shadowKinds.has(s.kind));data.set(shadowUniformValues(this.shadows.get(sample.resource).metadata.declaration),m.shadowUniformOffset);}
    this.device.queue.writeBuffer(pass.values,0,data);
    const params=new ArrayBuffer(64);new Uint32Array(params).set([this.width,this.height,out.width,out.height,0,0,out.channels,0]);this.device.queue.writeBuffer(pass.params,0,new Uint8Array(params));
    const resource=b=>{
      if(b.binding===31&&b.kind==='uniform-buffer')return {buffer:pass.params};
      if(b.binding===0&&b.kind==='sampled-texture')return this.depth.createView();
      const id=b.binding===1?r.input:b.binding===2?r.output:b.binding===4?(r.computePair?.secondResource||r.auxiliaryInput):null;
      if(b.binding===3)return {buffer:pass.values};
      if(b.binding===m.motionTableBinding)return {buffer:this.motionTable};
      if(b.binding===pass.arena?.binding)return {buffer:this.readOnlyArena};
      if(b.binding>=5){const s=m.samples.find(x=>x.binding===b.binding);if(s)return s.kind==='texture2D'?(this.textures.get(s.resource)||rawGBufferAttachment(this,s.resource)).texture.createView():s.kind==='depth2D'?this.depth.createView():s.kind==='motion2D'?this.host.ids.createView():s.kind==='textureCube'?this.cubes.get(s.resource).view:shadowKinds.has(s.kind)?shadowView(this,s.resource):{buffer:this.current(s.resource)};}
      if(id)return {buffer:this.current(id)};
      throw fail('WEBGPU_AUTHORING_BINDING',r.id+' binding '+b.binding);
    };
    return this.device.createBindGroup({layout:pass.pipeline.getBindGroupLayout(0),entries:m.artifact.bindings.map(b=>({binding:b.binding,resource:resource(b)}))});
  }
  compute(encoder,pass,measure) {
    const r=pass.recipe;
    if(['gbuffer-lighting','gbuffer-layer'].includes(r.kind)){encodeGBufferLighting(this,encoder,pass,measure);return;}
    if(r.kind==='compute'){const output=this.resources.get(r.output);if(!this.reuse.execute(pass,[output.width,output.height],this.view))return;}
    if(r.kind==='copy'){const a=this.resources.get(r.input),b=this.resources.get(r.output);encoder.copyBufferToBuffer(this.current(r.input),0,this.current(r.output),0,b.bytes);return;}
    if(pass.arena)for(const slice of pass.arena.slices)encoder.copyBufferToBuffer(this.current(slice.resource),0,this.readOnlyArena,slice.byteOffset,slice.bytes);
    const output=this.resources.get(r.output),pipeline=r.kind==='tone'?this.builtins.tone:pass.pipeline;
    const group=r.kind==='tone'?this.device.createBindGroup({layout:pipeline.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:this.sizeUniform}},{binding:2,resource:{buffer:this.current(r.input)}},{binding:3,resource:{buffer:this.current(r.output)}}]}):this.group(pass);
    const compute=encoder.beginComputePass({label:r.id,...this.host.timestamps(measure)});compute.setPipeline(pipeline);compute.setBindGroup(0,group);compute.dispatchWorkgroups(Math.ceil(output.width/8),Math.ceil(output.height/8));compute.end();
  }
  beginGuard() { this.device.queue.writeBuffer(this.receipt,0,new Uint32Array([0,0xffffffff,0xffffffff,0])); }
  encodeGuard(encoder,ids,geometry,measure) {
    for(const x of this.guardInputs) {
      if(!ids.has(x.id)||!!x.safe!==geometry)continue;
      const group=this.device.createBindGroup({layout:this.guard.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:x.params}},{binding:1,resource:{buffer:this.current(x.id)}},{binding:2,resource:{buffer:this.receipt}},{binding:3,resource:{buffer:x.safe?x.safe.back:this.guardScratch}}]});
      const count=Math.ceil((x.safe?x.r.bytes/32:x.r.bytes/4)/64),limit=this.device.limits.maxComputeWorkgroupsPerDimension,groupsX=Math.min(count,limit),groupsY=Math.ceil(count/groupsX);if(groupsY>limit)throw fail('WEBGPU_AUTHORING_GUARD_DISPATCH_LIMIT');
      const compute=encoder.beginComputePass({label:'validate:'+x.id,...this.host.timestamps(measure)});compute.setPipeline(this.guard);compute.setBindGroup(0,group);compute.dispatchWorkgroups(groupsX,groupsY);compute.end();
    }
    encoder.copyBufferToBuffer(this.receipt,0,this.receiptRead,0,16);
  }
  async receiptValid() {
    await this.receiptRead.mapAsync(GPUMapMode.READ);const r=new Uint32Array(this.receiptRead.getMappedRange()).slice();this.receiptRead.unmap();this.host.report.normalGuardReadbackBytes+=16;
    if(r[0])throw fail('WEBGPU_AUTHORING_GPU_INVALID','subject '+r[1]+' element '+r[2]);
  }
  async dispose() {
    if(this.disposed)return;this.disposed=true;try{await this.preparation.drain();await this.device.queue.onSubmittedWorkDone();}finally{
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
  timestamps(t) { if(!t)return {};const i=t.index;t.index+=2;if(t.index>t.count)throw fail('WEBGPU_AUTHORING_TIMESTAMP_CAPACITY');return {timestampWrites:{querySet:t.query,beginningOfPassWriteIndex:i,endOfPassWriteIndex:i+1}}; }
  async prepare(manifest,url) {
    if(this.busy||this.preparing)throw fail('WEBGPU_AUTHORING_BUSY');this.preparing=true;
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
    this.hdr=texture('hdr','rgba16float',GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING,8);this.ids=texture('object-id','r32uint',GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING,4);this.depth=texture('depth','depth24plus',GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING,4);this.ldr=texture('tone-output','rgba8unorm',GPUTextureUsage.STORAGE_BINDING|GPUTextureUsage.TEXTURE_BINDING,4);
    this.presentGroup=this.device.createBindGroup({layout:this.present.getBindGroupLayout(2),entries:[{binding:2,resource:this.ldr.createView()}]});return old;
    }catch(e){this.dropAttachments(this.sizeOwned);Object.assign(this,old);throw e;}
  }
  dropAttachments(resources){for(const r of resources){r.destroy();this.owned.delete(r);this.resourceBytes.delete(r);}this.memory();}
  async resizeTo(width,height,frame){if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');return this.apply(this.authoring.manifest,this.authoring.url,frame,[width,height]);}
  async applyScene(scene,manifest=this.authoring?.manifest,url=this.authoring?.url) { return this.apply(manifest,url,null,null,scene); }
  async apply(manifest,url,frame,size=null,scene=null) {
    if(this.applying||this.busy||this.preparing||this.reading||this.disposed)throw fail('WEBGPU_AUTHORING_BUSY');this.applying=true;
    const previous=this.authoring,previousScene=this.sceneAssets,previousMeshes=this.meshes,previousInstances=this.instances;let candidate,candidateScene,old,scopes=true,committed=false;
    this.device.pushErrorScope('validation');this.device.pushErrorScope('out-of-memory');
    try {
      const cubes=await validateManifest(manifest);
      if(scene){const validated=await validateScenePacket(scene);validateSceneAgainstPlan(validated.scene,manifest);allocationBudget(manifest,this.width,this.height,this.device,validated.logicalBytes,cubes);candidateScene=new WebGpuSceneResources(this,validated);await candidateScene.initialize();this.sceneAssets=candidateScene;this.meshes=candidateScene.meshes;this.instances=candidateScene.instances;frame=candidateScene.scene.frame;this.preparation.work('scene-data');}
      else if(this.sceneAssets)validateSceneAgainstPlan(this.sceneAssets.scene,manifest);
      if(size){allocationBudget(manifest,...size,this.device,this.sceneAssets?.logicalBytes||0,cubes);old=this.resizeCandidate(...size);}
      candidate=await this.prepare(manifest,url);await this.drawOwned(candidate,frame,false);const oom=await this.device.popErrorScope(),validation=await this.device.popErrorScope();scopes=false;if(oom||validation)throw oom||validation;
      this.authoring=candidate;this.report.motion=candidate.motionObservation?clone(candidate.motionObservation):null;this.report.revision++;committed=true;
      try{
        if(candidateScene){this.report.sceneSha256=candidateScene.sha256;this.report.sceneLogicalBytes=candidateScene.logicalBytes;this.report.sceneRevision=(this.report.sceneRevision||0)+1;}
        if(old){this.canvas.width=this.width;this.canvas.height=this.height;this.context.configure({device:this.device,format:this.format,alphaMode:'opaque'});this.report.resizeCount++;this.report.size=[this.width,this.height];}
      }finally{
        try{if(candidateScene){if(previousScene)await previousScene.dispose();else for(const mesh of previousMeshes)for(const r of [mesh.vertex,mesh.index]){r.destroy();this.owned.delete(r);this.resourceBytes.delete(r);}}}
        finally{try{if(previous)await previous.dispose();}finally{if(old)this.dropAttachments(old.sizeOwned);this.memory();}}
      }
      this.preparation.work('scene-ready');return true;
    }
    catch(e) { if(committed)throw e;this.report.failedCandidates++;try{await candidate?.dispose();}finally{try{await candidateScene?.dispose();}finally{this.sceneAssets=previousScene;this.meshes=previousMeshes;this.instances=previousInstances;if(old){this.dropAttachments(this.sizeOwned);Object.assign(this,old);}}}throw e; }
    finally { try{if(scopes){await this.device.popErrorScope();await this.device.popErrorScope();}}finally{this.applying=false;} }
  }
  setUniform(id,name,values) { if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.setUniform(id,name,values); }
  /** Stage a complete game update without overwriting accepted History. Commit author values with the successful frame. */
  async drawUpdate(frame,updates=[],present=true,meshUpdates=[]) {
    if(this.dead||this.disposed)throw fail('WEBGPU_AUTHORING_STOPPED');
    if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    const owner=this.authoring;if(!owner)throw fail('WEBGPU_AUTHORING_NOT_READY');
    if(!Array.isArray(updates)||updates.length>96||typeof present!=='boolean')throw fail('WEBGPU_AUTHORING_UNIFORM');
    if(this.canvas.width!==owner.width||this.canvas.height!==owner.height)throw fail('WEBGPU_AUTHORING_RESIZE_REQUIRES_REBUILD');
    const staged=new Map(),previous=new Map(),seen=new Set();let appearance=false;
    for(const update of updates){
      if(!update||Object.keys(update).sort().join()!=='name,passId,values')throw fail('WEBGPU_AUTHORING_UNIFORM');
      const {passId,name,values}=update,p=owner.passes.get(passId),u=p?.metadata.uniforms.find(x=>x.name===name),key=passId+'/'+name;
      if(!u||seen.has(key)||!Array.isArray(values)||values.length!==u.count||!values.every(finite))throw fail('WEBGPU_AUTHORING_UNIFORM');seen.add(key);
      if(!staged.has(p)){previous.set(p,p.uniforms);staged.set(p,{...p.uniforms});}
      staged.get(p)[name]=values.slice();
      if(!values.every((v,i)=>Object.is(v,p.uniforms[name][i]))&&!(p.recipe.historyClocks||[]).includes(name)&&!(p.recipe.numericHistoryInputs||[]).includes(name))appearance=true;
    }
    const pending=owner.pendingHistoryReset,reset=owner.frameHistoryReset,reason=owner.frameResetReason;
    for(const [p,values] of staged)p.uniforms=values;
    if(appearance&&!owner.motionTable){const viewOnly=owner.histories.some(r=>r.definition.resetScope==='View');if(!pending||!viewOnly)owner.pendingHistoryReset={reason:'appearance-change',viewOnly};}
    try{return await this.drawOwned(owner,frame,present,null,meshUpdates);}
    catch(error){for(const [p,values] of previous)p.uniforms=values;owner.pendingHistoryReset=pending;owner.frameHistoryReset=reset;owner.frameResetReason=reason;throw error;}
  }
  resetHistory(reason='explicit') { if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.requestHistoryReset(reason); }
  resetViewHistory(reason='camera-cut') { if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.requestHistoryReset(reason,true); }
  resetComputeReuse(id) { if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');this.authoring.reuse.reset(id); }
  inspectComputeReuse(){return this.authoring?.reuse.inspect()||[];}
  async draw(frame,timing=null) {
    if(this.dead||this.disposed)throw fail('WEBGPU_AUTHORING_STOPPED');
    if(!this.authoring)throw fail('WEBGPU_AUTHORING_NOT_READY');
    if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    if(this.canvas.width!==this.authoring.width||this.canvas.height!==this.authoring.height)throw fail('WEBGPU_AUTHORING_RESIZE_REQUIRES_REBUILD');
    return this.drawOwned(this.authoring,frame,true,timing);
  }
  async drawOwned(owner,frame,present=true,timing=null,meshUpdates=[]) {
    if(this.busy)throw fail('WEBGPU_AUTHORING_BUSY');this.busy=true;
    let scopes=true,meshCandidate=null,meshesCommitted=false,oldMeshes=this.meshes,commitCompleted=false,frameError=null;
    this.device.pushErrorScope('validation');this.device.pushErrorScope('out-of-memory');
    try {
      if(owner.motionTable||owner.layers.size||owner.shadows.size)frame=clone(frame);
      if(frame.uniform.length!==52||!frame.uniform.every(finite)||frame.uniform[48]!==0||!Array.isArray(frame.instances)||frame.instances.length>sceneInstanceCapacity(this.sceneAssets?.scene||{})||new Set(frame.instances.map(x=>x.objectId)).size!==frame.instances.length||(frame.clear&&(!Array.isArray(frame.clear)||frame.clear.length!==4||!frame.clear.every(finite))))throw fail('WEBGPU_AUTHORING_FRAME');
      if(this.sceneAssets)validateForwardFrame(frame,this.sceneAssets.scene.materials,sceneInstanceCapacity(this.sceneAssets.scene));
      validateWorldGridFrame(frame,owner.plan.geometryInputs);
      validateLayerFrame(frame,owner.plan.layers);
      if(owner.gbuffer||owner.manifest.passes.some(p=>p.viewUniformFloatCount))owner.view=currentViewUniforms(frame,this.width,this.height);
      if(this.sceneAssets){meshCandidate=await this.sceneAssets.stageMeshes(meshUpdates);this.sceneAssets.candidateMeshes=meshCandidate;this.meshes=meshCandidate.meshes;}else if(meshUpdates.length)throw fail('WEBGPU_SCENE_MESH_UPDATES');
      if(meshCandidate?.staged.length)validateWorldGridScene({...this.sceneAssets.scene,meshes:[...meshCandidate.definitions.values()],frame},owner.plan);
      const candidateShadowBounds=new Map(owner.shadowBounds);for(const patch of meshCandidate?.staged||[])candidateShadowBounds.delete(patch.definition.name);
      validateShadowFrame(frame,this.sceneAssets?{...this.sceneAssets.scene,meshes:[...meshCandidate.definitions.values()]}:null,owner.manifest,candidateShadowBounds);
      const motion=owner.motionTable?prepareMotionFrame(this,owner,frame):null;
      owner.beginHistoryFrame(motion);
      owner.allocateHistoryResetSeeds();
      // NonMotion reset reads the existing candidate History buffer as its seed. Accepted front stays untouched.
      for(const r of owner.histories)if(owner.frameHistoryReset.has(r.id)&&!r.initial)this.device.queue.writeBuffer(r.back,0,owner.initialData(r));
      owner.reuse.begin();
      const packet=new ArrayBuffer(sceneInstanceCapacity(this.sceneAssets?.scene||{})*160),floats=new Float32Array(packet),uints=new Uint32Array(packet);
      for(let i=0;i<frame.instances.length;i++){const x=frame.instances[i];if(!Array.isArray(x.values)||x.values.length!==40||!x.values.every(finite)||!Number.isInteger(x.objectId)||x.objectId<1||x.objectId>0xffffffff)throw fail('WEBGPU_AUTHORING_INSTANCE');floats.set(x.values,i*40);uints[i*40+36]=x.objectId;const g=owner.safe.get(x.meshId);if(g)this.rigid(x.values);if(!this.meshes.some(m=>m.name===x.meshId))throw fail('WEBGPU_AUTHORING_MESH',x.meshId);if(this.sceneAssets&&!this.sceneAssets.materials.has(x.materialId))throw fail('WEBGPU_AUTHORING_MATERIAL',x.materialId);}
      if(motion)this.device.queue.writeBuffer(owner.motionTable,0,motion.data);
      this.device.queue.writeBuffer(this.instances,0,new Uint8Array(packet));this.device.queue.writeBuffer(this.uniform,0,new Float32Array(frame.uniform));
      const pre=new Set(owner.manifest.geometryPrepassIds),preOutputs=new Set();
      owner.beginGuard();let encoder=this.device.createCommandEncoder({label:'common-geometry-prepass'});
      for(const [id,pass] of owner.passes)if(pre.has(id)){owner.compute(encoder,pass,timing);preOutputs.add(pass.recipe.output);if(pass.recipe.computePair)preOutputs.add(pass.recipe.computePair.secondResource);}
      owner.encodeGuard(encoder,preOutputs,false,timing);owner.encodeGuard(encoder,new Set([...owner.safe.values()].map(x=>x.resource)),true,timing);
      this.device.queue.submit([encoder.finish()]);await owner.receiptValid();
      encoder=this.device.createCommandEncoder({label:'common-scene-and-post'});
      encodeShadows(owner,encoder,frame,timing);
      if(owner.gbuffer)encodeSceneGBufferRaster(this,owner,encoder,frame,timing);
      else{
        const raster=encoder.beginRenderPass({label:'common-forward',...this.timestamps(timing),colorAttachments:[{view:this.hdr.createView(),loadOp:'clear',storeOp:'store',clearValue:frame.clear||[.055,.095,.14,1]},{view:this.ids.createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]}],depthStencilAttachment:{view:this.depth.createView(),depthLoadOp:'clear',depthStoreOp:'store',depthClearValue:1}});
        drawSceneRaster(this,owner,raster,frame);
      }
      for(const layer of owner.layers.values()){
        const context={...layer,selected:selectedLayerObjects(frame,layer)};
        encodeSceneGBufferRaster(this,owner,encoder,frame,timing,context);
        // Same-view data is extracted before the authored layer lighting/consumer passes.
        owner.device.queue.writeBuffer(layer.surface.view,0,owner.view);
        encodeLayerDepth(owner,encoder,layer,timing);
      }
      if(owner.depth){const pipeline=owner.builtins.copyDepth,group=this.device.createBindGroup({layout:pipeline.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:owner.sizeUniform}},{binding:5,resource:this.depth.createView()},{binding:6,resource:owner.depth.createView()}]});const c=encoder.beginComputePass({label:'current-device-depth',...this.timestamps(timing)});c.setPipeline(pipeline);c.setBindGroup(0,group);c.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));c.end();}
      if(owner.gbuffer)encodeGBufferGuides(owner,encoder,timing);
      else{
        const extract=this.device.createBindGroup({layout:owner.builtins.extract.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:owner.sizeUniform}},{binding:1,resource:this.hdr.createView()},{binding:3,resource:{buffer:owner.current('extracted')}}]});
        const e=encoder.beginComputePass({label:'common-extract',...this.timestamps(timing)});e.setPipeline(owner.builtins.extract);e.setBindGroup(0,extract);e.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));e.end();
      }
      for(const [id,pass] of owner.passes)if(!pre.has(id))owner.compute(encoder,pass,timing);
      owner.beginGuard();owner.encodeGuard(encoder,new Set([...owner.resources.keys()]),false,timing);this.device.queue.submit([encoder.finish()]);await owner.receiptValid();
      // The receipt copy is the final command and mapAsync has completed its queue
      // use. Still await both validation scopes; accepted state is not committed yet.
      const oom=await this.device.popErrorScope(),validation=await this.device.popErrorScope();scopes=false;if(oom||validation)throw oom||validation;
      // History and accepted buffers are changed together only after validation completes.
      this.device.pushErrorScope('validation');this.device.pushErrorScope('out-of-memory');scopes=true;
      encoder=this.device.createCommandEncoder({label:'common-commit'});
      for(const h of owner.histories)encoder.copyBufferToBuffer(owner.current(h.definition.source),0,h.back,0,h.bytes);
      if(present){const group=this.device.createBindGroup({layout:owner.builtins.resolve.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:owner.sizeUniform}},{binding:2,resource:{buffer:owner.current(owner.plan.output)}},{binding:4,resource:this.ldr.createView()}]});const c=encoder.beginComputePass();c.setPipeline(owner.builtins.resolve);c.setBindGroup(0,group);c.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));c.end();const p=encoder.beginRenderPass({colorAttachments:[{view:this.context.getCurrentTexture().createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,1]}]});p.setPipeline(this.present);p.setBindGroup(2,this.presentGroup);p.draw(3);p.end();}
      if(timing){encoder.resolveQuerySet(timing.query,0,timing.index,timing.resolve,0);encoder.copyBufferToBuffer(timing.resolve,0,timing.read,0,timing.index*8);}
      this.device.queue.submit([encoder.finish()]);await this.device.queue.onSubmittedWorkDone();commitCompleted=true;
      const commitOom=await this.device.popErrorScope(),commitValidation=await this.device.popErrorScope();scopes=false;if(commitOom||commitValidation)throw commitOom||commitValidation;
      for(const r of owner.resources.values())if(r.front!==r.back&&!owner.reuse.reusedResources.has(r.id))[r.front,r.back]=[r.back,r.front];for(const g of owner.safe.values())[g.front,g.back]=[g.back,g.front];owner.frames++;
      if(owner.depth)[owner.depth,owner.depthAccepted]=[owner.depthAccepted,owner.depth];
      if(meshCandidate){this.sceneAssets.commitMeshes(meshCandidate);meshesCommitted=true;}
      owner.shadowBounds=candidateShadowBounds;
      commitShadows(owner);
      owner.commitHistoryFrame(motion);
      owner.reuse.commit();
      if(motion){owner.motionPrevious=motion.current;owner.motionObservation={...motion.observation,frames:owner.frames,generation:owner.generation};if(present)this.report.motion=clone(owner.motionObservation);}
      this.report.authoringFrames++;this.report.historyGeneration=owner.generation;this.report.historyFrames=owner.frames;this.report.declaredStorageBytes=owner.storageBytes;this.report.transactionOwnedBytes=owner.ownedBytes;if(present)this.report.frames++;
      return true;
    } catch(error){frameError=error;throw error;
    } finally {
      // A failed reset may have queued seed reads or uploads. Drain before retiring
      // those private seeds; normal frames add no wait and commit already drained.
      let retirementError=null;
      try{if(!commitCompleted&&owner.histories.some(r=>r.initial))await this.device.queue.onSubmittedWorkDone();}catch(error){retirementError=error;}
      finally{owner.releaseHistoryResetSeeds();if(this.sceneAssets)this.sceneAssets.candidateMeshes=null;if(meshCandidate&&!meshesCommitted){this.sceneAssets.rollbackMeshes(meshCandidate);this.meshes=oldMeshes;}owner.frameHistoryReset=null;owner.reuse?.begin();try{if(scopes){await this.device.popErrorScope();await this.device.popErrorScope();}}catch(error){retirementError??=error;}finally{this.busy=false;}}
      if(retirementError&&!frameError)throw retirementError;
    }
  }
  rigid(v) {
    const rows=[v.slice(0,3),v.slice(4,7),v.slice(8,11)],dot=(a,b)=>a.reduce((s,x,i)=>s+x*b[i],0);
    if([v[3],v[7],v[11]].some(x=>x!==0)||v[15]!==1||rows.some(a=>Math.abs(dot(a,a)-1)>1e-4)||Math.abs(dot(rows[0],rows[1]))>1e-4||Math.abs(dot(rows[0],rows[2]))>1e-4||Math.abs(dot(rows[1],rows[2]))>1e-4)throw fail('WEBGPU_AUTHORING_RIGID_WORLD_REQUIRED');
    for(let i=0;i<3;i++)for(let j=0;j<3;j++)if(Math.abs(v[16+i*4+j]-rows[i][j])>1e-4)throw fail('WEBGPU_AUTHORING_NORMAL_WORLD_REQUIRED');
  }
  inspectMotion(){return this.authoring?.motionObservation?clone(this.authoring.motionObservation):null;}
  inspectShadows(){return [...(this.authoring?.shadows?.values()||[])].map(p=>({id:p.metadata.id,resource:p.metadata.resource,mapCount:p.metadata.mapCount,arraySize:p.metadata.arraySize,generation:p.generation,contentSha256:p.metadata.contentSha256}));}
  inspectHistory(){return (this.authoring?.histories||[]).map(r=>({id:r.definition.id,resource:r.id,resetScope:r.definition.resetScope,valid:r.valid,frames:r.frames,generation:r.generation,resetReason:r.resetReason,width:r.width,height:r.height}));}
  async readBuffer(id) {
    if(this.busy||this.applying||this.preparing||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');const r=this.authoring.resources.get(id);if(!r||r.lifetime==='FrameTransient')throw fail('WEBGPU_AUTHORING_TRANSIENT_READ',id);this.reading=true;
    const read=this.own(this.device.createBuffer({size:r.bytes,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,r.bytes);
    try{const e=this.device.createCommandEncoder();e.copyBufferToBuffer(r.front,0,read,0,r.bytes);this.device.queue.submit([e.finish()]);await read.mapAsync(GPUMapMode.READ);const values=new Float32Array(read.getMappedRange()).slice();read.unmap();this.report.diagnosticTensorReadbackBytes=(this.report.diagnosticTensorReadbackBytes||0)+r.bytes;return values;}
    finally{read.destroy();this.owned.delete(read);this.resourceBytes.delete(read);this.memory();this.reading=false;}
  }
  async readSceneTexture(id,level=0) {
    if(this.busy||this.applying||this.preparing||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    const m=this.sceneAssets?.materials.get(id);if(!m||!Number.isInteger(level)||level<0||level>=m.definition.mips.length)throw fail('WEBGPU_SCENE_TEXTURE_LEVEL');this.reading=true;
    const w=Math.max(1,m.definition.width>>level),h=Math.max(1,m.definition.height>>level),row=Math.ceil(w*4/256)*256;
    const read=this.own(this.device.createBuffer({size:row*h,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,row*h);
    try{const e=this.device.createCommandEncoder();e.copyTextureToBuffer({texture:m.texture,mipLevel:level},{buffer:read,bytesPerRow:row},[w,h]);this.device.queue.submit([e.finish()]);await read.mapAsync(GPUMapMode.READ);const mapped=new Uint8Array(read.getMappedRange()),result=new Uint8Array(w*h*4);for(let y=0;y<h;y++)result.set(mapped.subarray(y*row,y*row+w*4),y*w*4);read.unmap();this.report.diagnosticTextureReadbackBytes=(this.report.diagnosticTextureReadbackBytes||0)+row*h;return result;}
    finally{read.destroy();this.owned.delete(read);this.resourceBytes.delete(read);this.memory();this.reading=false;}
  }
  async readSceneDepth() {
    if(this.busy||this.applying||this.preparing||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');
    if(!this.authoring?.depth)throw fail('WEBGPU_VIEW_DEPTH_NOT_DECLARED');this.reading=true;
    const row=Math.ceil(this.width*4/256)*256,read=this.own(this.device.createBuffer({size:row*this.height,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,row*this.height);
    try{const e=this.device.createCommandEncoder();e.copyTextureToBuffer({texture:this.authoring.depthAccepted},{buffer:read,bytesPerRow:row},[this.width,this.height]);this.device.queue.submit([e.finish()]);await read.mapAsync(GPUMapMode.READ);const raw=new Float32Array(read.getMappedRange()),result=new Float32Array(this.width*this.height);for(let y=0;y<this.height;y++)result.set(raw.subarray(y*row/4,y*row/4+this.width),y*this.width);read.unmap();this.report.diagnosticDepthReadbackBytes=(this.report.diagnosticDepthReadbackBytes||0)+row*this.height;return result;}
    finally{read.destroy();this.owned.delete(read);this.resourceBytes.delete(read);this.memory();this.reading=false;}
  }
  async measure(frame) {
    if(!this.timestampAvailable){this.report.gpuTiming={supported:false};return;}
    const count=512,t={count,index:0,query:this.device.createQuerySet({type:'timestamp',count}),resolve:this.own(this.device.createBuffer({size:count*8,usage:GPUBufferUsage.QUERY_RESOLVE|GPUBufferUsage.COPY_SRC}),false,count*8),read:this.own(this.device.createBuffer({size:count*8,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,count*8)},samples=[],wall=[];
    try{for(let i=0;i<16;i++){t.index=0;const start=performance.now();await this.draw(frame,t);wall.push(performance.now()-start);await t.read.mapAsync(GPUMapMode.READ);const values=new BigUint64Array(t.read.getMappedRange());let sum=0;for(let j=0;j<t.index;j+=2)sum+=Number(values[j+1]-values[j])/1e6;t.read.unmap();if(i>=4)samples.push(sum);}const stats=v=>{const s=v.toSorted((a,b)=>a-b);return{median:s[Math.floor(s.length/2)],p95:s[Math.ceil(s.length*.95)-1]};};this.report.gpuTiming={supported:true,warmup:4,frames:12,unit:'ms',stageSum:stats(samples),drawWall:stats(wall.slice(4)),samples,logicalBytes:this.report.logicalGpuBytes,scope:'Compute/guard/Forward/extract/post pass timestamps; commit copy/resolve/Present, queue gaps/maps/compositor excluded; draw wall includes validation waits'};}
    finally{t.query.destroy();for(const r of [t.resolve,t.read]){r.destroy();this.owned.delete(r);this.resourceBytes.delete(r);}this.memory();}
  }
  async dispose() { if(this.busy||this.preparing||this.applying||this.reading)throw fail('WEBGPU_AUTHORING_BUSY');try{await this.authoring?.dispose();}finally{this.authoring=null;try{await this.sceneAssets?.dispose();}finally{this.sceneAssets=null;await super.dispose();}} }
}
