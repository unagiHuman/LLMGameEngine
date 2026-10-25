const fail=code=>new Error(code);
const isAlpha=m=>['AlphaBlend','AlphaAdditive'].includes(m?.blend);
export function validateSortedAlpha(recipe,metadata,manifest){
  if(recipe.kind!=='sorted-alpha-layer'){if(metadata.transparency!==undefined)throw fail('WEBGPU_SORTED_ALPHA_UNEXPECTED');return;}
  const t=metadata.transparency,p=manifest.plan,ids=recipe.transparentObjectIds;
  if(![11,12].includes(p.schemaVersion)||!manifest.gbuffer||p.passes.filter(r=>r.kind==='sorted-alpha-layer').length!==1
    ||p.layers?.length||p.histories?.length||p.geometryInputs?.length
    ||!p.passes.some(r=>r.kind==='gbuffer-lighting'&&r.output===recipe.input)||recipe.outputSpace!=='LinearColor'
    ||!Array.isArray(ids)||!ids.length||ids.length>4096||new Set(ids).size!==ids.length||ids.some(i=>!Number.isInteger(i)||i<1||i>0xffffffff)
    ||metadata.artifact!==null||metadata.resourceLayout||metadata.uniforms.length||metadata.samples.length||metadata.uniformFloatCount!==0
    ||t?.abi!=='sorted-alpha-layer-v1'||t.scratchFormat!=='rgba16float')throw fail('WEBGPU_SORTED_ALPHA_CONTRACT');
  const named=p.materialPrograms?.find(m=>m.id===recipe.id);
  if(p.shadows?.length&&recipe.program.surfaceOutputs.lightingRadiance===undefined)throw fail('WEBGPU_SORTED_ALPHA_SHADOW_RADIANCE');
  if(named&&(!named.fragment.entryPoint.startsWith('engineStraightAlpha_')||JSON.stringify(named.fragment)!==JSON.stringify(recipe.program)))throw fail('WEBGPU_SORTED_ALPHA_PROGRAM_OWNERSHIP');
  if(((recipe.program.resources?.length||0)||recipe.program.nodes.some(n=>n.operation==='Uniform'&&!['factor','metallic','roughness'].includes(n.name)))&&!named)throw fail('WEBGPU_SORTED_ALPHA_NAMED_PROGRAM_REQUIRED');
  if(named){
    const material=manifest.materialPrograms?.find(m=>m.id===recipe.id),bindings=material?.artifact.bindings;
    if(!material||material.artifact.wgslSha256!==t.fragment.wgslSha256||material.artifact.vertexWgslSha256!==t.vertex.wgslSha256||!Array.isArray(bindings)||bindings.some(b=>b.group>2||b.group===2&&!(b.binding===0&&b.kind==='uniform-buffer'&&b.minBindingSize===320||b.binding>=1&&b.binding<=material.textures.length&&b.kind==='sampled-texture'||b.binding===6&&b.kind==='uniform-buffer'&&b.minBindingSize===1040&&material.lightingUniformByteCount===1040||b.binding===7&&b.kind==='uniform-buffer'&&b.minBindingSize===material.shadowUniformByteCount&&[80,384].includes(b.minBindingSize)||b.binding===8&&b.kind==='sampled-texture')))throw fail('WEBGPU_SORTED_ALPHA_MATERIAL_ABI');
  }
  for(const [key,entry] of [['fragment','fragmentHdrMain'],['vertex','commonVertexMain']]){
    const a=t[key];if(!a||!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(a.wgsl)||!/^([a-f0-9]{64})$/.test(a.wgslSha256)||a.entryPoint!==entry)throw fail('WEBGPU_SORTED_ALPHA_SHADER_ABI');
  }
}
export function validateSortedAlphaFrame(scene,manifest,frame=scene.frame){
  const passes=(manifest.plan?.passes??[]).filter(p=>p.kind==='sorted-alpha-layer'),alpha=scene.materials.filter(isAlpha);
  if(!passes.length){if(alpha.length)throw fail('WEBGPU_SCENE_ALPHA_FORWARD_HOST_REQUIRED');return;}
  if(!!frame.shadow!==!!manifest.plan.shadows?.length||frame.shadow&&frame.shadow.sceneId!==manifest.plan.shadows[0].declaration.sceneId)throw fail('WEBGPU_SORTED_ALPHA_SHADOW_SCENE');
  const pass=passes[0],selected=new Set(pass.transparentObjectIds),actual=new Set(frame.instances.map(i=>i.objectId));
  if(passes.length!==1||scene.materials.some(m=>isAlpha(m)&&m.program&&m.program.id!==pass.id||!isAlpha(m)&&m.program?.id===pass.id)||[...selected].some(id=>!actual.has(id)))throw fail('WEBGPU_SORTED_ALPHA_SCENE');
  const declared=(manifest.materialPrograms??[]).find(p=>p.id===pass.id);
  if(declared&&scene.materials.some(m=>isAlpha(m)&&m.program?.id!==pass.id))throw fail('WEBGPU_SORTED_ALPHA_BINDING_REQUIRED');
  if(frame.instances.some(i=>selected.has(i.objectId)&&i.castShadow))throw fail('WEBGPU_SORTED_ALPHA_CAST_SHADOW');
  for(const i of frame.instances){if(selected.has(i.objectId)!==isAlpha(scene.materials.find(m=>m.id===i.materialId)))throw fail('WEBGPU_SORTED_ALPHA_SELECTION');}
}
// Format conversion is GPU-only. rgba16float is the portable blendable HDR attachment;
// all plan edges retain the existing float4 storage-buffer ABI.
const transfer=`struct Size {w:u32,h:u32,p0:u32,p1:u32};
@group(0) @binding(0) var<uniform> size:Size;
@group(0) @binding(1) var<storage,read> source:array<vec4f>;
@group(0) @binding(2) var hdrTarget:texture_storage_2d<rgba16float,write>;
@group(0) @binding(3) var image:texture_2d<f32>;
@group(0) @binding(4) var<storage,read_write> destination:array<vec4f>;
@compute @workgroup_size(8,8) fn seed(@builtin(global_invocation_id) p:vec3u){if(p.x>=size.w||p.y>=size.h){return;}textureStore(hdrTarget,vec2i(p.xy),source[p.y*size.w+p.x]);}
@compute @workgroup_size(8,8) fn extract(@builtin(global_invocation_id) p:vec3u){if(p.x>=size.w||p.y>=size.h){return;}destination[p.y*size.w+p.x]=textureLoad(image,vec2i(p.xy),0);}`;
export async function prepareSortedAlpha(owner,pass){
  const device=owner.device,host=owner.host,t=pass.metadata.transparency;
  async function load(a){const response=await owner.preparation.fetchBytes(new URL(a.wgsl,owner.url));if(!response.ok)throw fail('WEBGPU_SORTED_ALPHA_FETCH');const bytes=response.bytes,sha=[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(b=>b.toString(16).padStart(2,'0')).join('');if(sha!==a.wgslSha256)throw fail('WEBGPU_SORTED_ALPHA_SHADER_HASH');return owner.module(new TextDecoder().decode(bytes),a.wgsl);}
  const fragment=await load(t.fragment),vertex=await load(t.vertex);const named=owner.manifest.materialPrograms?.find(m=>m.id===pass.recipe.id);if(named&&!owner.materialPrograms.has(named.id))await owner.prepareMaterial(named);pass.alphaMaterial=owner.materialPrograms.get(pass.recipe.id);const layout=owner.preparation.pipelineLayout({bindGroupLayouts:[host.sharedFrameLayout,host.sharedMaterialLayout,...(pass.alphaMaterial?[pass.alphaMaterial.layout]:[])]});
  pass.alphaPipelines=new Map();
  for(const blend of ['AlphaBlend','AlphaAdditive'])pass.alphaPipelines.set(blend,await owner.preparation.renderPipeline({label:pass.recipe.id+'-'+blend,layout,vertex:{...host.forwardVertex,module:vertex,entryPoint:t.vertex.entryPoint},fragment:{module:fragment,entryPoint:t.fragment.entryPoint,targets:[{format:'rgba16float',writeMask:7,blend:{color:{srcFactor:'src-alpha',dstFactor:blend==='AlphaBlend'?'one-minus-src-alpha':'one',operation:'add'},alpha:{srcFactor:'zero',dstFactor:'one',operation:'add'}}},{format:'r32uint',writeMask:0}]},primitive:{topology:'triangle-list',cullMode:'none'},depthStencil:{format:'depth24plus',depthWriteEnabled:false,depthCompare:'less'}}));
  pass.alphaScratch=owner.own(device.createTexture({label:pass.recipe.id+'-hdr-scratch',size:[owner.width,owner.height],format:'rgba16float',usage:GPUTextureUsage.STORAGE_BINDING|GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.RENDER_ATTACHMENT}),owner.width*owner.height*8);
  const module=await owner.module(transfer,'sorted-alpha-format-transfer');
  for(const key of ['seed','extract'])pass[key]=await owner.preparation.computePipeline({label:pass.recipe.id+'-'+key,layout:'auto',compute:{module,entryPoint:key}});
}
export function encodeSortedAlpha(owner,encoder,pass,timing){
  const host=owner.host,frame=owner.distanceLodFrame;validateSortedAlphaFrame(host.sceneAssets.scene,owner.manifest,frame);
  const group=(pipeline,entries)=>owner.device.createBindGroup({layout:pipeline.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:owner.sizeUniform}},...entries]});
  const view=pass.alphaScratch.createView(),seed=encoder.beginComputePass({label:pass.recipe.id+'-seed',...host.timestamps(timing,pass.recipe.id+'-seed','post')});
  seed.setPipeline(pass.seed);seed.setBindGroup(0,group(pass.seed,[{binding:1,resource:owner.binding(pass.recipe.input)},{binding:2,resource:view}]));seed.dispatchWorkgroups(Math.ceil(owner.width/8),Math.ceil(owner.height/8));seed.end();
  const raster=encoder.beginRenderPass({label:pass.recipe.id,...host.timestamps(timing,pass.recipe.id,'raster'),colorAttachments:[{view,loadOp:'load',storeOp:'store'},{view:host.ids.createView(),loadOp:'load',storeOp:'store'}],depthStencilAttachment:{view:host.depth.createView(),depthReadOnly:true}});
  const queue=[],selected=new Set(pass.recipe.transparentObjectIds);
  frame.instances.forEach((i,n)=>{if(!selected.has(i.objectId))return;const m=host.sceneAssets.scene.materials.find(m=>m.id===i.materialId),asset=host.sceneAssets.materials.get(i.materialId),mesh=host.meshes.find(m=>m.name===i.meshId);raster.setPipeline(pass.alphaPipelines.get(m.blend));raster.setBindGroup(0,host.frameGroup);raster.setBindGroup(1,asset.group);if(pass.alphaMaterial)raster.setBindGroup(2,owner.materialGroup(asset,pass.alphaMaterial));raster.setVertexBuffer(0,mesh.vertex);raster.setVertexBuffer(1,host.instances,n*160,160);raster.setIndexBuffer(mesh.index,'uint32');raster.drawIndexed(mesh.count);queue.push(i.objectId);});raster.end();
  const extract=encoder.beginComputePass({label:pass.recipe.id+'-extract',...host.timestamps(timing,pass.recipe.id+'-extract','post')});extract.setPipeline(pass.extract);extract.setBindGroup(0,group(pass.extract,[{binding:3,resource:view},{binding:4,resource:owner.binding(pass.recipe.output)}]));extract.dispatchWorkgroups(Math.ceil(owner.width/8),Math.ceil(owner.height/8));extract.end();
  host.report.sortedAlpha={passId:pass.recipe.id,transparentObjectIds:queue,depthWrite:false,objectIdWrite:false,scratchFormat:'rgba16float'};
}
