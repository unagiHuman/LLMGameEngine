// Exact optional execution products for an existing typed outer When. Public Plan/IR stay unchanged.
export const screenTileRecipe='webgpu-screen-active-tile-v1';
const fail=detail=>new Error('WEBGPU_SCREEN_TILE'+(detail?': '+detail:''));
const hash=x=>typeof x==='string'&&/^[0-9a-f]{64}$/.test(x);
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const fields=(a,b)=>Object.keys(a).sort().join('|')===b.slice().sort().join('|');
const bool=value=>{if(value!==undefined&&typeof value!=='boolean')throw fail('boolean option required');return value===true;};
const supportedExtent=(width,height)=>[width,height].every(x=>Number.isSafeInteger(x)&&x>=1&&x<=4096);
export function screenTileControlBytes(width,height){
 if(!supportedExtent(width,height))throw fail('extent');
 return 16+Math.ceil(width/8)*Math.ceil(height/8)*4;
}
export function validateScreenTileMetadata(recipe,metadata){
 const t=metadata.screenTileClassification;if(t===undefined)return null;
 if(!t||!fields(t,['proof','classifier','active','finalizer'])||recipe.kind!=='shader'||recipe.auxiliaryInput!=null
  ||recipe.computePair!=null||recipe.program?.surfaceOutputs!=null||recipe.program?.computePairOutputs!=null
  ||recipe.program?.stage!=='compute'||!metadata.artifact||metadata.motionTableBinding!==undefined)throw fail('typed Colour required');
 const p=t.proof,nodes=recipe.program.nodes,regions=nodes.filter(n=>n.operation==='When').map(n=>({node:n,start:n.values[0]}));
 const outer=regions.filter(r=>!regions.some(parent=>parent.start<=r.start&&parent.node.id>r.node.id));
 const r=outer[0];
 if(!p||p.recipe!==screenTileRecipe||outer.length!==1||!same(p.whenNodeIds,[r.node.id])
  ||p.predicateNodeId!==r.node.arguments[0]||p.bodyNodeCount!==r.node.id-r.start||p.bodyNodeCount<32
  ||p.predicateNodeId>=r.start||nodes[p.predicateNodeId]?.type!=='Bool'||nodes.slice(0,r.start).some(n=>n.operation==='When')
  ||nodes.some(n=>n.operation.startsWith('Fold')||n.operation==='Input'&&!((n.name==='uv'&&n.type==='Float2')||(n.name==='color'&&n.type==='Float4')))
  ||p.controlGroup!==1||p.controlBinding!==0||p.headerWords!==4||p.tileWords!==1
  ||p.workgroupWidth!==8||p.workgroupHeight!==8||p.maximumDispatchDimension!==65535
  ||typeof p.validationContract!=='string'||p.validationContract.length>1024)throw fail('scope proof');
 const base=new Map(metadata.artifact.bindings.filter(b=>b.group===0).map(b=>[b.binding,b]));
 for(const [name,suffix] of [['classifier','st1c'],['active','st1a'],['finalizer','st1f']]){
  const a=t[name],l=a?.requiredLimits;
  if(!a||!/^[A-Za-z0-9_.-]+\.wgsl$/.test(a.wgsl)||!hash(a.wgslSha256)||!hash(a.cacheKey)
   ||typeof a.sourceBindingAbi!=='string'||a.sourceBindingAbi.length>256||!Array.isArray(a.bindings)||!l
   ||a.bindings.some(b=>!Number.isInteger(b.group)||b.group<0||!Number.isInteger(b.binding)||b.binding<0
     ||!['uniform-buffer','sampled-texture','read-only-storage-buffer','storage-buffer'].includes(b.kind)
     ||typeof b.wgslType!=='string'||!Number.isSafeInteger(b.minBindingSize)||b.minBindingSize<0)
   ||new Set(a.bindings.map(b=>b.group+'/'+b.binding)).size!==a.bindings.length
   ||Object.values(l).some(v=>!Number.isSafeInteger(v)||v<0)
   ||l.storageBuffersPerStage>8||l.storageBuffersPerStage!==a.bindings.filter(b=>b.kind.includes('storage-buffer')).length
   ||l.bindGroups!==Math.max(...a.bindings.map(b=>b.group+1))
   ||l.bindGroups>(name==='finalizer'?1:2)||l.workgroupX!==(name==='finalizer'?1:8)||l.workgroupY!==(name==='finalizer'?1:8)||l.workgroupZ!==1
   ||a.entryPoint!==(name==='finalizer'?'finalizeScreenTiles':'authoredMain'))throw fail('artifact ABI');
  if(name==='finalizer'){
   if(a.bindings.length!==1||a.bindings[0].group!==0||a.bindings[0].binding!==0||a.bindings[0].kind!=='storage-buffer'
    ||a.sourceBindingAbi!=='engine-webgpu-wgsl-v1:'+suffix)throw fail('finalizer ABI');
  }else{
   if(a.sourceBindingAbi!==metadata.artifact.sourceBindingAbi+':'+suffix)throw fail('direct product identity');
   const extra=a.bindings.filter(b=>b.group===1);
   if(extra.length!==1||extra[0].binding!==0||extra[0].kind!==(name==='active'?'read-only-storage-buffer':'storage-buffer'))throw fail('private control binding');
   for(const b of a.bindings.filter(b=>b.group!==1)){
    const old=base.get(b.binding);
    if(b.group!==0||!old||old.kind!==b.kind||old.wgslType!==b.wgslType||old.minBindingSize!==b.minBindingSize)throw fail('original resource binding');
   }
  }
 }
 return t;
}
export function screenTileBudget(manifest,width,height,enabled=false,device){
 const on=bool(enabled),passes=[];let logicalBytes=0;
 for(const m of manifest.passes){
  const r=manifest.plan.passes.find(r=>r.id===m.id);if(!r)throw fail('pass identity');
  const t=validateScreenTileMetadata(r,m);if(!t||!on)continue;
  if(!supportedExtent(width,height))continue;
  const bytes=screenTileControlBytes(width,height);
  if(device&&(bytes>device.limits.maxBufferSize||bytes>device.limits.maxStorageBufferBindingSize
   ||device.limits.maxComputeWorkgroupsPerDimension<65535))throw fail('device control limit');
  passes.push(m.id);logicalBytes+=bytes;
 }
 return {enabled:on,passes,logicalBytes};
}
function textureLayout(type){
 const match=/^texture_(depth_)?(multisampled_)?(1d|2d_array|2d|3d|cube_array|cube)(?:<(f32|u32|i32)>)?$/.exec(type);
 if(!match)throw fail('sampled texture type');
 const [,depth,multisampled,dimension,component]=match;
 return {sampleType:depth?'depth':component==='u32'?'uint':component==='i32'?'sint':'unfilterable-float',
  viewDimension:dimension.replace('_','-'),...(multisampled?{multisampled:true}:{})};
}
function groupEntries(artifact){return artifact.bindings.map(b=>({binding:b.binding,visibility:GPUShaderStage.COMPUTE,
 ...(b.kind==='sampled-texture'?{texture:textureLayout(b.wgslType)}:
  {buffer:{type:b.kind==='uniform-buffer'?'uniform':b.kind==='storage-buffer'?'storage':'read-only-storage',minBindingSize:b.minBindingSize||0}})}));}
export async function prepareScreenTilePass(owner,pass){
 if(!bool(owner.host.options?.screenTileClassification)||!pass.metadata.screenTileClassification)return;
 const out=owner.resources.get(pass.recipe.output);
 const fallback=reason=>{const report=owner.host.report.screenTileClassification;report.fallbacks??=[];report.fallbacks.push({passId:pass.recipe.id,reason});};
 if(!supportedExtent(out.width,out.height)){fallback('tile-extent-limit');return;}
 // Both execution recipes use group 1. Keep the established temporal mask path when requested.
 if(owner.temporal?.policies.get(pass.recipe.id)?.mode==='ray-reprojection'){
  fallback('temporal-ray-reprojection');return;
 }
 const metadata=validateScreenTileMetadata(pass.recipe,pass.metadata);
 const control=owner.buffer(pass.recipe.id+'-screen-tile-control',screenTileControlBytes(out.width,out.height),GPUBufferUsage.STORAGE);
 const privateLayouts=Object.fromEntries(['classifier','active'].map(name=>[name,owner.preparation.groupLayout({entries:[{binding:0,visibility:GPUShaderStage.COMPUTE,buffer:{type:name==='active'?'read-only-storage':'storage'}}]})]));
 const products={};
 for(const name of ['classifier','active','finalizer']){
  const a=metadata[name],response=await owner.preparation.fetchBytes(new URL(a.wgsl,owner.url));
  if(!response.ok)throw fail('artifact fetch');
  const sha=[...new Uint8Array(await crypto.subtle.digest('SHA-256',response.bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
  if(sha!==a.wgslSha256)throw fail('artifact hash');
  const module=await owner.module(new TextDecoder().decode(response.bytes),pass.recipe.id+':screen-tile:'+name);
  const group=owner.preparation.groupLayout({entries:groupEntries({...a,bindings:a.bindings.filter(b=>b.group===0)})});
  const layout=owner.preparation.pipelineLayout({bindGroupLayouts:[group,...(name==='finalizer'?[]:[privateLayouts[name]])]});
  const pipeline=await owner.preparation.computePipeline({label:pass.recipe.id+':screen-tile:'+name,layout,compute:{module,entryPoint:a.entryPoint}});
  products[name]={artifact:a,pipeline};
 }
 const privateGroups=Object.fromEntries(['classifier','active'].map(name=>[name,owner.device.createBindGroup({layout:privateLayouts[name],entries:[{binding:0,resource:{buffer:control}}]})]));
 const finalizeGroup=owner.device.createBindGroup({layout:products.finalizer.pipeline.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:control}}]});
 pass.screenTiles={control,privateGroups,finalizeGroup,products};
 owner.host.report.screenTileClassification??={recipe:screenTileRecipe,enabled:true,passes:[],controlBytes:0,extraGpuPassesPerAppliedPass:2,
  scope:'exact authored When; active tile list remains GPU resident; counts have no normal readback'};
 owner.host.report.screenTileClassification.passes.push(pass.recipe.id);
 owner.host.report.screenTileClassification.controlBytes+=screenTileControlBytes(out.width,out.height);
}
export function encodeScreenTilePass(owner,encoder,pass,measure,category){
 const state=pass.screenTiles;if(!state)return false;
 const {control,privateGroups,finalizeGroup,products}=state,out=owner.resources.get(pass.recipe.output);
 owner.device.queue.writeBuffer(control,0,new Uint32Array([0,1,1,0]));
 const encode=(name,record)=>{
  const label=pass.recipe.id+':screen-tile:'+name;
  const compute=encoder.beginComputePass({label,...owner.host.timestamps(measure,label,category)});
  compute.setPipeline(products[name].pipeline);record(compute);compute.end();
 };
 encode('classifier',c=>{c.setBindGroup(0,owner.group(pass,products.classifier.pipeline,products.classifier.artifact.bindings.filter(b=>b.group===0)));
  c.setBindGroup(1,privateGroups.classifier);c.dispatchWorkgroups(Math.ceil(out.width/8),Math.ceil(out.height/8));});
 encode('finalizer',c=>{c.setBindGroup(0,finalizeGroup);c.dispatchWorkgroups(1);});
 encode('active',c=>{c.setBindGroup(0,owner.group(pass,products.active.pipeline,products.active.artifact.bindings.filter(b=>b.group===0)));
  // Capacity is known from the output extent; active count remains GPU-resident. Empty worklist
  // slots return in the original remap prefix before reading inputs or executing authored work.
  // A fixed bounded dispatch also avoids depending on browser indirect execution support.
  const capacity=Math.ceil(out.width/8)*Math.ceil(out.height/8);
  c.setBindGroup(1,privateGroups.active);c.dispatchWorkgroups(Math.min(capacity,65535),Math.ceil(capacity/65535),1);});
 return true;
}
