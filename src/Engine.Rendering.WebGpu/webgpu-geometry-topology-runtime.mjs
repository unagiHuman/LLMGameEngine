import {planGeometryTopology,prepareGeometryTopologyPacket} from './webgpu-geometry-topology-lod.mjs';
import {writeGeometryDistanceLodParameters} from './webgpu-geometry-distance-lod.mjs';

const recipe='gtlod1',readerRecipe='gtreader1',fail=detail=>new Error('WEBGPU_GEOMETRY_TOPOLOGY: '+detail);
const finite=value=>typeof value==='number'&&Number.isFinite(value)&&Number.isFinite(Math.fround(value));
const shaPattern=/^[a-f0-9]{64}$/,pathPattern=/^[a-zA-Z0-9_.-]+\.(?:wgsl|json)$/;
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b),encode=value=>new TextEncoder().encode(value);
const sha=async bytes=>[...new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))].map(value=>value.toString(16).padStart(2,'0')).join('');
const producerKeys=['schemaVersion','recipe','proofSha256','sourceDistanceProofSha256','sourceIrSha256','selectedSourceSha256','referenceSourceSha256','gridWidth','gridHeight','paired','nearDistance','transitionDistance','maximumDisplacementRadius','referenceNodeId'];
const readerKeys=['schemaVersion','recipe','proofSha256','sourceTopologyProofSha256','sourceIrSha256','loweredSourceSha256','gridWidth','gridHeight','role','positionNodeId','normalNodeId','parameterNodeId'];
const exactKeys=(value,keys)=>value&&typeof value==='object'&&!Array.isArray(value)&&Object.keys(value).length===keys.length&&keys.every(key=>Object.hasOwn(value,key));
const safeBytes=value=>{if(!Number.isSafeInteger(value)||value<0)throw fail('byte budget');return value;};

function dimensions(proof){
  const w=proof?.gridWidth,h=proof?.gridHeight;
  if(!Number.isInteger(w)||w<2||w>256||!Number.isInteger(h)||h<2||h>512||w*h>65536||6*(w-1)*(h-1)>196608)throw fail('grid dimensions');
  return {width:w,height:h,vertices:w*h,cells:(w-1)*(h-1)};
}
function capacities(proof){
  const {vertices,cells}=dimensions(proof),sizes={selected:(4+vertices)*4,lookup:vertices*4,csr:(17+24*cells)*4,
    index:6*cells*4,vertex:vertices*32,previousWorld:vertices*16};
  return {...sizes,ownedBytes:safeBytes(2*Object.values(sizes).reduce((sum,value)=>sum+value,0)+16),startupBytes:vertices*32};
}

/** Conservative maximum capacities; authored source/History and original Scene are unchanged. */
export function geometryTopologyBudget(manifest,enabled=false){
  if(typeof enabled!=='boolean')throw fail('enabled setting');
  const producers=[];let ownedBytes=0,startupBytes=0;
  if(enabled)for(const pass of manifest?.passes||[]){
    const value=pass.geometryTopologyLod;if(!value||value.proof?.schemaVersion!==1||value.proof?.recipe!==recipe)continue;
    const size=capacities(value.proof);ownedBytes=safeBytes(ownedBytes+size.ownedBytes);startupBytes=Math.max(startupBytes,size.startupBytes);
    producers.push({passId:pass.id,...size});
  }
  return {ownedBytes,peakOwnedBytes:safeBytes(ownedBytes+startupBytes),startupBytes,producerCount:producers.length,producers,
    scope:'Additional bounded private double buffers; original fine buffers/History remain allocated. Reference GPU/read buffers are startup-only.'};
}

// Preserve the exact C# CanonicalJson substring, including escapes and number spellings.
function valueEnd(text,start){
  let i=start;while(/\s/.test(text[i]||''))i++;
  const first=text[i];if(first==='"'){for(i++;i<text.length;i++){if(text[i]==='\\'){i++;continue;}if(text[i]==='"')return i+1;}throw fail('canonical string');}
  if(first==='{'||first==='['){const stack=[first];for(i++;i<text.length;i++){
    if(text[i]==='"'){i=valueEnd(text,i)-1;continue;}
    if(text[i]==='{'||text[i]==='['){stack.push(text[i]);if(stack.length>256)throw fail('canonical depth');}
    if(text[i]==='}'||text[i]===']'){if(stack.pop()!==(text[i]==='}'?'{':'['))throw fail('canonical brackets');if(!stack.length)return i+1;}
  }throw fail('canonical value');}
  for(;i<text.length&&!/[\s,\]}]/.test(text[i]);i++);if(i===start)throw fail('canonical token');return i;
}
function members(text){
  const values=new Map();let i=1;for(;;){while(/[\s,]/.test(text[i]||''))i++;if(text[i]==='}')return values;
    if(text[i]!=='"')throw fail('canonical member');const end=valueEnd(text,i),key=JSON.parse(text.slice(i,end));i=end;
    while(/\s/.test(text[i]||''))i++;if(text[i++]!==':')throw fail('canonical colon');while(/\s/.test(text[i]||''))i++;
    const valueStop=valueEnd(text,i);if(values.has(key))throw fail('canonical duplicate member');values.set(key,text.slice(i,valueStop));i=valueStop;
  }
}
function rawPrograms(canonical){
  if(typeof canonical!=='string'||encode(canonical).byteLength>33554432)throw fail('canonical Plan');
  const passes=members(canonical).get('passes');if(!passes||passes[0]!=='[')throw fail('canonical passes');
  const programs=new Map();let i=1;for(;;){while(/[\s,]/.test(passes[i]||''))i++;if(passes[i]===']')return programs;
    const end=valueEnd(passes,i),fields=members(passes.slice(i,end)),id=JSON.parse(fields.get('id'));if(programs.has(id))throw fail('canonical pass identity');
    programs.set(id,fields.get('program'));i=end;
  }
}

function artifactShape(artifact,group0,privateBindings,abi){
  if(!artifact||artifact.stage!=='compute'||artifact.entryPoint!=='authoredMain'||!shaPattern.test(artifact.wgslSha256)
      ||!shaPattern.test(artifact.cacheKey)||artifact.sourceBindingAbi!==abi||!['wgsl','reflection','manifest'].every(key=>pathPattern.test(artifact[key]))
      ||!Array.isArray(artifact.bindings)||!same(artifact.bindings.filter(binding=>binding.group===0),group0))throw fail('companion artifact ABI');
  const extra=artifact.bindings.filter(binding=>binding.group!==0);
  if(extra.length!==privateBindings.length||extra.some((binding,i)=>binding.group!==1||binding.binding!==privateBindings[i][0]
      ||binding.kind!==privateBindings[i][1]||!Number.isSafeInteger(binding.minBindingSize)||binding.minBindingSize<0))throw fail('private bindings');
  const limits=artifact.requiredLimits;
  if(!limits||limits.workgroupX!==8||limits.workgroupY!==8||limits.workgroupZ!==1||limits.bindGroups!==2)throw fail('companion workgroup');
}
function producerProof(metadata,distance){
  const p=metadata.proof;
  if(!exactKeys(p,producerKeys)||p.schemaVersion!==1||p.recipe!==recipe
      ||!['proofSha256','sourceDistanceProofSha256','sourceIrSha256','selectedSourceSha256','referenceSourceSha256'].every(key=>shaPattern.test(p[key]))
      ||typeof p.paired!=='boolean'||!['nearDistance','transitionDistance','maximumDisplacementRadius'].every(key=>finite(p[key])&&p[key]>0&&p[key]<=100000)
      ||!Number.isInteger(p.referenceNodeId)||p.referenceNodeId<0)throw fail('producer proof');
  dimensions(p);
  if(!distance||p.sourceDistanceProofSha256!==distance.proofSha256||['gridWidth','gridHeight','paired','referenceNodeId'].some(key=>p[key]!==distance[key])
      ||['nearDistance','transitionDistance','maximumDisplacementRadius'].some(key=>Math.fround(p[key])!==Math.fround(distance[key])))throw fail('distance proof link');
}
function readerProof(value,entry){
  const p=value.proof;
  if(!exactKeys(p,readerKeys)||p.schemaVersion!==1||p.recipe!==readerRecipe||!['proofSha256','sourceTopologyProofSha256','sourceIrSha256','loweredSourceSha256'].every(key=>shaPattern.test(p[key]))
      ||p.sourceTopologyProofSha256!==entry.proof.proofSha256||p.gridWidth!==entry.proof.gridWidth||p.gridHeight!==entry.proof.gridHeight
      ||!['current','previous'].includes(value.role)||p.role!==value.role||value.sourceGeometryMeshId!==entry.meshId
      ||!Number.isInteger(p.positionNodeId)||p.positionNodeId<0||!Number.isInteger(p.parameterNodeId)||p.parameterNodeId<0
      ||!Number.isInteger(p.normalNodeId)||p.normalNodeId<(value.role==='previous'?-1:0))throw fail('reader proof');
}
const receiptStruct=`struct Receipt { failed:atomic<u32>,subject:atomic<u32>,element:atomic<u32>,padding:u32 };`;
function validationShader(w,h){
  const n=w*h,cells=(w-1)*(h-1);
  return `${receiptStruct}
@group(0) @binding(0) var<storage,read_write> selected:array<atomic<u32>>;
@group(0) @binding(1) var<storage,read> csr:array<u32>;
@group(0) @binding(2) var<storage,read> indices:array<u32>;
@group(0) @binding(3) var<storage,read> lookup:array<u32>;
@group(0) @binding(4) var<storage,read_write> receipt:Receipt;
@group(0) @binding(5) var<uniform> expected:vec4<u32>;
fn reject(i:u32){atomicOr(&selected[3],1u);atomicOr(&receipt.failed,1u);atomicMin(&receipt.subject,0xfffffffeu);atomicMin(&receipt.element,i);}
fn header()->bool {
 if(arrayLength(&selected)!=expected.x+4u||atomicLoad(&selected[0])!=expected.x||atomicLoad(&selected[1])!=${w}u||atomicLoad(&selected[2])!=${h}u||atomicLoad(&selected[3])!=0u||expected.x<3u||expected.x>${n}u){return false;}
 if(arrayLength(&csr)!=expected.w||expected.w<16u||csr[0]!=${w}u||csr[1]!=${h}u||csr[2]!=expected.x||csr[3]!=expected.y||csr[4]!=${cells}u
  ||csr[5]!=16u||csr[6]!=16u+${cells+1}u||csr[7]!=csr[6]+${cells}u||csr[8]!=csr[7]+expected.z||csr[9]!=expected.w||csr[10]!=1u
  ||expected.y==0u||expected.y>${2*cells}u||expected.z>${16*cells}u||csr[8]+expected.y*3u!=expected.w||arrayLength(&indices)!=expected.y*3u||arrayLength(&lookup)!=${n}u){return false;}
 for(var k=11u;k<16u;k++){if(csr[k]!=0u){return false;}} return true;
}
@compute @workgroup_size(64,1,1) fn validate(@builtin(global_invocation_id) p:vec3<u32>){
 let i=p.x;if(!header()){reject(i);return;}
 if(i<expected.x){let id=atomicLoad(&selected[i+4u]);if(id>=${n}u){reject(i);return;}if(lookup[id]!=i||(i>0u&&atomicLoad(&selected[i+3u])>=id)){reject(i);}}
 if(i<${n}u){let dense=lookup[i];if(dense!=0xffffffffu&&(dense>=expected.x||atomicLoad(&selected[dense+4u])!=i)){reject(i);}}
 if(i<=${cells}u){let offset=csr[16u+i];if(offset>expected.z||(i==0u&&offset!=0u)||(i==${cells}u&&offset!=expected.z)){reject(i);}if(i<${cells}u){let end=csr[17u+i];if(end<offset||end-offset>16u||csr[csr[6]+i]>1u){reject(i);}}}
 if(i<expected.z&&csr[csr[7]+i]>=expected.y){reject(i);}
 if(i<expected.y){let t=i*3u;let dense=vec3<u32>(indices[t],indices[t+1u],indices[t+2u]);let ids=vec3<u32>(csr[csr[8]+t],csr[csr[8]+t+1u],csr[csr[8]+t+2u]);
  if(any(dense>=vec3<u32>(expected.x))||any(ids>=vec3<u32>(${n}u))){reject(i);return;}
  if(any(vec3<u32>(atomicLoad(&selected[dense.x+4u]),atomicLoad(&selected[dense.y+4u]),atomicLoad(&selected[dense.z+4u]))!=ids)){reject(i);return;}
  let a=vec2<i32>(i32(ids.x%${w}u),i32(ids.x/${w}u));let b=vec2<i32>(i32(ids.y%${w}u),i32(ids.y/${w}u));let c=vec2<i32>(i32(ids.z%${w}u),i32(ids.z/${w}u));let d=(b.y-c.y)*(a.x-c.x)+(c.x-b.x)*(a.y-c.y);if(d>=0){reject(i);}
 }
}`;
}
function lookupShader(w,h){
  const cells=(w-1)*(h-1);
  return `struct Triangle { ids:vec3<u32>,weights:vec3<f32>,valid:bool };
fn triangleAt(point:vec2<f32>)->Triangle {
 var r:Triangle;r.ids=vec3<u32>(0u);r.weights=vec3<f32>(0.0);r.valid=false;
 if(arrayLength(&csr)<16u||csr[0]!=${w}u||csr[1]!=${h}u||csr[4]!=${cells}u||csr[5]!=16u||csr[9]>arrayLength(&csr)){return r;}
 let cx=u32(min(floor(point.x),${w-2}.0));let cy=u32(min(floor(point.y),${h-2}.0));var best=0xffffffffu;
 for(var yy=0u;yy<2u;yy++){var y=cy;if(yy==1u){if(abs(point.y-round(point.y))>1e-5||u32(round(point.y))==0u){continue;}y=u32(round(point.y))-1u;if(y==cy||y>=${h-1}u){continue;}}
  for(var xx=0u;xx<2u;xx++){var x=cx;if(xx==1u){if(abs(point.x-round(point.x))>1e-5||u32(round(point.x))==0u){continue;}x=u32(round(point.x))-1u;if(x==cx||x>=${w-1}u){continue;}}
   let cell=y*${w-1}u+x;let begin=csr[16u+cell];let end=csr[17u+cell];if(end<begin||end-begin>16u||csr[7]+end>csr[8]){return r;}
   for(var k=begin;k<end;k++){let id=csr[csr[7]+k];if(id>=csr[3]||id>=best){continue;}let start=csr[8]+id*3u;if(start+2u>=csr[9]){return r;}
    let ids=vec3<u32>(csr[start],csr[start+1u],csr[start+2u]);if(any(ids>=vec3<u32>(${w*h}u))){return r;}
    let a=vec2<f32>(f32(ids.x%${w}u),f32(ids.x/${w}u));let b=vec2<f32>(f32(ids.y%${w}u),f32(ids.y/${w}u));let c=vec2<f32>(f32(ids.z%${w}u),f32(ids.z/${w}u));
    let d=(b.y-c.y)*(a.x-c.x)+(c.x-b.x)*(a.y-c.y);if(d>=0.0){return r;}
    let wb=((c.y-a.y)*(point.x-c.x)+(a.x-c.x)*(point.y-c.y))/d;let wc=1.0-((b.y-c.y)*(point.x-c.x)+(c.x-b.x)*(point.y-c.y))/d-wb;
    let weights=vec3<f32>(1.0-wb-wc,wb,wc);if(all(weights>=vec3<f32>(-1e-5))&&all(weights<=vec3<f32>(1.0+1e-5))){best=id;r.ids=ids;r.weights=weights;r.valid=true;}
   }
  }
 }return r;
}`;
}
function resampleShader(w,h,paired){
  return `@group(0) @binding(0) var<storage,read> selected:array<u32>;
@group(0) @binding(1) var<storage,read> lookup:array<u32>;
@group(0) @binding(2) var<storage,read> csr:array<u32>;
@group(0) @binding(3) var<storage,read_write> geometry:array<vec4<f32>>;
${paired?'@group(0) @binding(4) var<storage,read_write> field:array<vec4<f32>>;':''}
${lookupShader(w,h)}
@compute @workgroup_size(64,1,1) fn resample(@builtin(global_invocation_id) p:vec3<u32>){
 let id=p.x;if(id>=${w*h}u){return;}if(selected[3]!=0u){return;}if(lookup[id]!=0xffffffffu){return;}
 let point=vec2<f32>(f32(id%${w}u),f32(id/${w}u));let t=triangleAt(point);
 // Runtime storage input prevents WGSL constant evaluation of an unrepresentable f32 NaN.
 let invalid=bitcast<f32>(selected[3]|0x7fc00000u);let nan=vec4<f32>(invalid);
 if(!t.valid){geometry[id*2u]=nan;geometry[id*2u+1u]=nan;${paired?'field[id*2u]=nan;field[id*2u+1u]=nan;':''}return;}
 let a=geometry[t.ids.x*2u];let aa=geometry[t.ids.x*2u+1u];let b=geometry[t.ids.y*2u];let bb=geometry[t.ids.y*2u+1u];let c=geometry[t.ids.z*2u];let cc=geometry[t.ids.z*2u+1u];
 let position=a.xyz*t.weights.x+b.xyz*t.weights.y+c.xyz*t.weights.z;let normal=vec3<f32>(a.w,aa.xy)*t.weights.x+vec3<f32>(b.w,bb.xy)*t.weights.y+vec3<f32>(c.w,cc.xy)*t.weights.z;
 let squared=dot(normal,normal);var n=vec3<f32>(invalid);if(squared>1e-12){n=normalize(normal);}
 geometry[id*2u]=vec4<f32>(position,n.x);geometry[id*2u+1u]=vec4<f32>(n.yz,point/vec2<f32>(${w-1}.0,${h-1}.0));
 ${paired?'let value=field[t.ids.x*2u]*t.weights.x+field[t.ids.y*2u]*t.weights.y+field[t.ids.z*2u]*t.weights.z;let second=field[t.ids.x*2u+1u]*t.weights.x+field[t.ids.y*2u+1u]*t.weights.y+field[t.ids.z*2u+1u]*t.weights.z;field[id*2u]=value;field[id*2u+1u]=second;':''}
}`;
}
function gatherShader(w,h){
  return `@group(0) @binding(0) var<storage,read> source:array<vec4<f32>>;
@group(0) @binding(1) var<storage,read> selected:array<u32>;
@group(0) @binding(2) var<storage,read_write> compact:array<vec4<f32>>;
@group(0) @binding(3) var<storage,read> previous:array<vec4<f32>>;
@group(0) @binding(4) var<storage,read_write> compactPrevious:array<vec4<f32>>;
@compute @workgroup_size(64,1,1) fn gather(@builtin(global_invocation_id) p:vec3<u32>){
 let i=p.x;if(selected[3]!=0u||i>=selected[0]){return;}let id=selected[i+4u];if(id>=${w*h}u){return;}
 compact[i*2u]=source[id*2u];compact[i*2u+1u]=source[id*2u+1u];compactPrevious[i]=previous[id];
}`;
}

/** Device/Owner-scoped private topology. No public resources or History pointers are replaced. */
export class GeometryTopologyRuntime{
  constructor(owner,{enabled=false}={}){
    if(!owner||typeof enabled!=='boolean')throw fail('Owner or setting');
    this.owner=owner;this.enabled=enabled;this.entries=new Map();this.readers=new Map();this.exclusions=[];
    this.initialized=false;this.disposed=false;this.pending=null;this.frames=0;this.startupReferenceReadbackBytes=0;this.ownedBytes=0;
    this.totals={topologyPlanBuilds:0,topologyPlanReuses:0,topologyUploads:0,topologyUploadBytes:0};
  }
  async _rawIr(pass,raw){
    const text=raw.get(pass.recipe.id);
    if(typeof text!=='string'||!same(JSON.parse(text),pass.recipe.program))throw fail('canonical IR link');
    return sha(encode(text));
  }
  _coverage(entry){
    const o=this.owner,g=entry.geometry,r=entry.pass.recipe,p=o.plan,mesh=o.host.meshes.find(mesh=>mesh.name===g.meshId);
    const definition=o.host.sceneAssets?.meshDefinitions?.get(g.meshId)||o.host.sceneAssets?.scene?.meshes?.find(mesh=>mesh.name===g.meshId);
    if(!g.worldGrid||g.worldGrid.width!==entry.proof.gridWidth||g.worldGrid.height!==entry.proof.gridHeight||!mesh||mesh.vertexCount!==entry.proof.gridWidth*entry.proof.gridHeight
        ||definition?.fixedTopologyMotion||p.geometryInputs.filter(input=>input.resource===g.resource).length!==1)return 'fixed-world-grid-required';
    if(r.kind!=='compute'||r.updateMode!=='EveryFrame'||entry.resource.lifetime!=='Retained'||entry.pass.screenTiles||o.temporal?.policies?.has(r.id))return 'producer-policy-unsupported';
    if(p.materialInputs?.some(input=>input.resource===g.resource))return 'raw-geometry-material-consumer';
    const related=new Set([g.resource,...(p.histories||[]).filter(h=>h.source===g.resource).map(h=>h.resource)]),readers=[];
    for(const consumer of o.passes.values()){
      const sampled=[...new Set([consumer.recipe.input,consumer.recipe.auxiliaryInput,...Object.values(consumer.recipe.samples||{}).map(sample=>sample.resource)].filter(id=>related.has(id)))];
      if(!sampled.length)continue;
      if(consumer.recipe.kind!=='compute'||consumer.screenTiles||o.temporal?.policies?.has(consumer.recipe.id)||sampled.length!==1)return 'consumer-policy-unsupported';
      const products=consumer.metadata.geometryTopologyReaders;
      if(!Array.isArray(products)||products.length!==1)return 'consumer-reader-unavailable';
      const product=products[0],expectedRole=sampled[0]===g.resource?'current':'previous';
      if(product.resource!==sampled[0]||product.role!==expectedRole||product.sourceGeometryMeshId!==g.meshId)return 'consumer-reader-unavailable';
      readers.push({pass:consumer,metadata:product,entry});
    }
    entry.readerDescriptions=readers;return null;
  }
  _limits(artifact){
    const limits=artifact.requiredLimits,names={bindGroups:'maxBindGroups',storageBuffersPerStage:'maxStorageBuffersPerShaderStage',
      uniformBuffersPerStage:'maxUniformBuffersPerShaderStage',sampledTexturesPerStage:'maxSampledTexturesPerShaderStage',samplersPerStage:'maxSamplersPerShaderStage',
      workgroupX:'maxComputeWorkgroupSizeX',workgroupY:'maxComputeWorkgroupSizeY',workgroupZ:'maxComputeWorkgroupSizeZ'};
    for(const [key,deviceKey]of Object.entries(names))if(!Number.isSafeInteger(limits[key])||limits[key]<0
        ||!Number.isFinite(this.owner.device.limits[deviceKey])||limits[key]>this.owner.device.limits[deviceKey])throw fail('private Device limit '+key);
    if(limits.workgroupX*limits.workgroupY*limits.workgroupZ>this.owner.device.limits.maxComputeInvocationsPerWorkgroup)throw fail('private invocations');
  }
  async _product(artifact,proof,sourceSha,proofKind){
    this._limits(artifact);
    const responses=await Promise.all(['wgsl','manifest','reflection'].map(key=>this.owner.preparation.fetchBytes(new URL(artifact[key],this.owner.url))));
    if(responses.some(response=>!response.ok))throw fail('companion fetch');
    const [wgslHash,reflectionHash]=await Promise.all([sha(responses[0].bytes),sha(responses[2].bytes)]);
    const manifest=JSON.parse(new TextDecoder().decode(responses[1].bytes)),reflection=JSON.parse(new TextDecoder().decode(responses[2].bytes));
    if(wgslHash!==artifact.wgslSha256||manifest.wgslSha256!==wgslHash||manifest.reflectionSha256!==reflectionHash||manifest.cacheKey!==artifact.cacheKey
        ||manifest.bindingAbi!==artifact.sourceBindingAbi||manifest.stage!=='compute'||manifest.entryPoint!==artifact.entryPoint||manifest.sourceSha256!==sourceSha
        ||!same(manifest.bindings,artifact.bindings)||!same(manifest.requiredLimits,artifact.requiredLimits)
        ||!same(manifest[proofKind],proof))throw fail('companion digest/manifest');
    const reflected=reflection.entryPoints?.find(entry=>entry.name===artifact.entryPoint);
    if(!reflected||reflected.stage!=='compute'||!same(reflected.threadGroupSize,[8,8,1]))throw fail('companion reflection');
    const source=new TextDecoder().decode(responses[0].bytes);if(!source.includes('_engineGeometryTopology'))throw fail('companion namespace');
    const groups=[0,1].map(group=>this.owner.preparation.groupLayout({entries:artifact.bindings.filter(binding=>binding.group===group).map(binding=>{
      if(binding.kind==='sampled-texture')return {binding:binding.binding,visibility:GPUShaderStage.COMPUTE,texture:{sampleType:binding.wgslType?.includes('<u32>')?'uint':'unfilterable-float',viewDimension:binding.wgslType?.includes('_array')?'2d-array':'2d'}};
      if(!['uniform-buffer','storage-buffer','read-only-storage-buffer'].includes(binding.kind))throw fail('companion resource kind');
      return {binding:binding.binding,visibility:GPUShaderStage.COMPUTE,buffer:{type:binding.kind==='uniform-buffer'?'uniform':binding.kind==='storage-buffer'?'storage':'read-only-storage',minBindingSize:binding.minBindingSize||0}};
    })}));
    const module=await this.owner.module(source,artifact.wgsl);
    return this.owner.preparation.computePipeline({label:artifact.wgsl,layout:this.owner.preparation.pipelineLayout({bindGroupLayouts:groups}),compute:{module,entryPoint:artifact.entryPoint}});
  }
  async _kernel(code,label,entryPoint){
    const module=await this.owner.module(code,label);
    return this.owner.preparation.computePipeline({label,layout:'auto',compute:{module,entryPoint}});
  }
  _group(pipeline,index,entries){
    const cache=this.owner.framePreparationCache;
    return cache.bindGroup(this.owner.device,cache.layout(pipeline,index),entries);
  }
  _record(entry,label){
    const o=this.owner,s=entry.capacity,usage=GPUBufferUsage.STORAGE;
    const record={selected:o.buffer(label+'-selected',s.selected,usage),lookup:o.buffer(label+'-lookup',s.lookup,usage),csr:o.buffer(label+'-csr',s.csr,usage),
      index:o.buffer(label+'-indices',s.index,usage|GPUBufferUsage.INDEX),vertex:o.buffer(label+'-vertices',s.vertex,usage|GPUBufferUsage.VERTEX),
      previousWorld:o.buffer(label+'-previous-world',s.previousWorld,usage|GPUBufferUsage.VERTEX),packet:null,key:null};
    return record;
  }
  _upload(entry,record,packet,stats=null){
    const o=this.owner;
    if(record.key!==packet.payload){
      record.key=null;
      for(const key of ['selected','lookup','csr','index']){o.device.queue.writeBuffer(record[key],0,packet[key]);if(stats){stats.topologyUploads++;stats.topologyUploadBytes+=packet[key].byteLength;}}
      record.key=packet.payload;
    }
    record.packet=packet;
    if(entry.argsKey!==packet.payload){entry.argsKey=null;o.device.queue.writeBuffer(entry.args,0,packet.params);entry.argsKey=packet.payload;
      if(stats){stats.topologyUploads++;stats.topologyUploadBytes+=packet.params.byteLength;}}
  }
  async _references(entry){
    const o=this.owner,n=entry.proof.gridWidth*entry.proof.gridHeight,size=n*16;let gpu,read;
    try{
      gpu=o.buffer(entry.meshId+'-topology-reference',size,GPUBufferUsage.STORAGE);
      read=o.own(o.device.createBuffer({label:entry.meshId+'-topology-reference-read',size,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),size);
      const e=o.device.createCommandEncoder({label:'topology-reference-startup'}),c=e.beginComputePass({label:'topology-reference-startup'});
      // Startup-only buffers must not remain strongly held by the frame binding cache.
      const group=o.device.createBindGroup({layout:entry.referencePipeline.getBindGroupLayout(1),entries:[{binding:0,resource:{buffer:gpu,offset:0,size}}]});
      c.setPipeline(entry.referencePipeline);c.setBindGroup(1,group);
      c.dispatchWorkgroups(Math.ceil(entry.proof.gridWidth/8),Math.ceil(entry.proof.gridHeight/8));c.end();e.copyBufferToBuffer(gpu,0,read,0,size);o.device.queue.submit([e.finish()]);
      await read.mapAsync(GPUMapMode.READ);const positions=new Float32Array(read.getMappedRange()).slice();read.unmap();
      if(positions.length!==n*4||!positions.every(finite)||positions.some((value,i)=>i%4===3&&value!==1))throw fail('immutable reference values');
      this.startupReferenceReadbackBytes+=size;return positions;
    }finally{
      // A failed map may still have queued uses. Startup retirement never occurs during Draw.
      try{await o.device.queue.onSubmittedWorkDone();}finally{if(read){if(read.mapState==='mapped')read.unmap();o.release(read);}if(gpu)o.release(gpu);}
    }
  }
  async initialize(){
    if(this.initialized||this.disposed)throw fail('initialize lifecycle');
    const o=this.owner,raw=this.enabled?rawPrograms(o.manifest.planCanonicalJson):null;
    if(this.enabled&&await sha(encode(o.manifest.planCanonicalJson))!==o.manifest.planSha256)throw fail('canonical Plan digest');
    for(const pass of o.passes.values()){
      const metadata=pass.metadata.geometryTopologyLod;if(!metadata){
        const geometry=o.plan.geometryInputs?.find(input=>input.resource===pass.recipe.output);
        if(geometry)this.exclusions.push({id:pass.recipe.id,meshId:geometry.meshId,reason:this.enabled?'producer-metadata-unavailable':'disabled'});
        continue;
      }
      const geometry=o.plan.geometryInputs?.find(input=>input.resource===pass.recipe.output),base=pass.metadata.artifact;
      if(!this.enabled){this.exclusions.push({id:pass.recipe.id,meshId:geometry?.meshId,reason:'disabled'});continue;}
      if(metadata.proof?.schemaVersion!==1||metadata.proof?.recipe!==recipe){this.exclusions.push({id:pass.recipe.id,meshId:geometry?.meshId,reason:'unsupported-proof'});continue;}
      producerProof(metadata,base.geometryDistanceLod);
      if(metadata.proof.sourceIrSha256!==await this._rawIr(pass,raw))throw fail('producer IR fingerprint');
      const p=metadata.proof,abi='engine-webgpu-wgsl-v1:'+base.sourceBindingAbi.split(':')[1]+':'+recipe+':'+p.proofSha256;
      artifactShape(metadata.selected,base.bindings,[[0,'read-only-storage-buffer']],abi+':selected');
      artifactShape(metadata.reference,[],[[0,'storage-buffer']],abi+':reference');
      const digest=await sha(encode([recipe,p.sourceDistanceProofSha256,p.sourceIrSha256,p.selectedSourceSha256,p.referenceSourceSha256,
        'selected-index-header4-sorted-unique-immutable-runtime-validation','csr16-stable-fine-slots'].join('\n')));
      if(digest!==p.proofSha256)throw fail('producer proof digest');
      if(!geometry||!o.resources.has(geometry.resource))throw fail('producer Geometry binding');
      const entry={pass,proof:p,geometry,meshId:geometry.meshId,resource:o.resources.get(geometry.resource),capacity:capacities(p),lastKey:null,lastPacket:null,argsKey:null};
      const reason=this._coverage(entry);if(reason){this.exclusions.push({id:pass.recipe.id,meshId:entry.meshId,reason});continue;}
      for(const reader of entry.readerDescriptions){
        readerProof(reader.metadata,entry);
        const q=reader.metadata.proof;
        if(q.sourceIrSha256!==await this._rawIr(reader.pass,raw))throw fail('reader IR fingerprint');
        const nodes=reader.pass.recipe.program.nodes;
        if(nodes[q.positionNodeId]?.operation!=='Native'||!['geometryMotionPreviousWorld','oceanRenderedPosition','oceanRenderedPositionWorld'].includes(nodes[q.positionNodeId]?.name)
            ||!nodes[q.parameterNodeId]||q.normalNodeId>=0&&nodes[q.normalNodeId]?.name!=='oceanRenderedNormalBlend')throw fail('reader IR nodes');
        artifactShape(reader.metadata.artifact,reader.pass.metadata.artifact.bindings,[[0,'read-only-storage-buffer'],[1,'read-only-storage-buffer']],
          'engine-webgpu-wgsl-v1:'+reader.pass.metadata.artifact.sourceBindingAbi.split(':')[1]+':'+readerRecipe+':'+q.proofSha256);
        const readerDigest=await sha(encode([readerRecipe,q.sourceTopologyProofSha256,q.sourceIrSha256,q.role,String(q.gridWidth),String(q.gridHeight),String(q.positionNodeId),String(q.normalNodeId),String(q.parameterNodeId),q.loweredSourceSha256].join('\n')));
        if(readerDigest!==q.proofSha256)throw fail('reader proof digest');
      }
      entry.selectedPipeline=await this._product(metadata.selected,p,p.selectedSourceSha256,'geometryTopologyLod');
      entry.referencePipeline=await this._product(metadata.reference,p,p.referenceSourceSha256,'geometryTopologyLod');
      entry.referencePositions=await this._references(entry);
      entry.validationPipeline=await this._kernel(validationShader(p.gridWidth,p.gridHeight),pass.recipe.id+'/topology-integer-guard','validate');
      entry.resamplePipeline=await this._kernel(resampleShader(p.gridWidth,p.gridHeight,p.paired),pass.recipe.id+'/topology-resample','resample');
      entry.gatherPipeline=await this._kernel(gatherShader(p.gridWidth,p.gridHeight),pass.recipe.id+'/topology-gather','gather');
      entry.front=this._record(entry,entry.meshId+'-topology-accepted');entry.back=this._record(entry,entry.meshId+'-topology-candidate');
      entry.args=o.buffer(entry.meshId+'-topology-validation-arguments',16,GPUBufferUsage.UNIFORM);
      // A valid full topology gives cold/reset History seeds a defined reader domain.
      const full=prepareGeometryTopologyPacket(planGeometryTopology({width:p.gridWidth,height:p.gridHeight,stride:base.geometryDistanceLod.stride,referencePositions:entry.referencePositions,cameras:[],enabled:false}));
      this._upload(entry,entry.front,full);entry.acceptedPacket=full;
      for(const reader of entry.readerDescriptions){reader.pipeline=await this._product(reader.metadata.artifact,reader.metadata.proof,reader.metadata.proof.loweredSourceSha256,'geometryTopologyReader');this.readers.set(reader.pass,reader);}
      this.entries.set(pass,entry);this.ownedBytes+=entry.capacity.ownedBytes;
    }
    this.initialized=true;return this;
  }
  begin(frame,motion,timing=null){
    if(!this.initialized||this.disposed||this.owner.disposed||this.pending)throw fail('begin lifecycle');
    const pending={records:[],stats:{topologyPlanBuilds:0,topologyPlanReuses:0,topologyUploads:0,topologyUploadBytes:0},motion};this.pending=pending;
    try{for(const entry of this.entries.values()){
      timing?.detail('topology-parameters');
      const p=entry.proof,params=new Float32Array(16);
      writeGeometryDistanceLodParameters(params,{...p,meshId:entry.meshId},frame,(code,detail)=>fail(code+(detail?': '+detail:'')));
      if(params[13]!==1)throw fail('missing selected instance');
      const grid=entry.geometry.worldGrid,instances=frame.instances.filter(instance=>instance.meshId===entry.meshId);
      if(instances.length!==1||instances[0].objectId!==grid.objectId||instances[0].values.slice(0,16).some((value,i)=>Math.fround(value)!==Number(i%5===0)))throw fail('dynamic fixed-grid instance');
      const radiusBase=params[11]+params[12]+Math.fround(p.maximumDisplacementRadius),radius=Math.fround(radiusBase+1e-4*(1+Math.abs(radiusBase))),
        position=Array.from(params.subarray(8,11)),stride=entry.pass.metadata.artifact.geometryDistanceLod.stride;
      if(!finite(radius))throw fail('protection radius');
      // View/viewport changes always reclassify, even though this recipe's error
      // policy is a world-distance sphere. Reuse afterwards requires exact leaves.
      const view=[...frame.uniform.slice(0,16),...frame.uniform.slice(36,40)].map(Math.fround);
      if(!view.every(finite))throw fail('projection key');
      const key=[...position,radius,stride,this.owner.host.width??0,this.owner.host.height??0,...view],reused=entry.lastKey&&entry.lastKey.every((value,i)=>Object.is(value,key[i]));let packet;
      timing?.detail('topology-plan-packet');
      if(reused){packet=entry.lastPacket;pending.stats.topologyPlanReuses++;}
      else{packet=prepareGeometryTopologyPacket(planGeometryTopology({width:p.gridWidth,height:p.gridHeight,stride,referencePositions:entry.referencePositions,cameras:[{position,radius}],enabled:true}));
        entry.lastKey=key;entry.lastPacket=packet;pending.stats.topologyPlanBuilds++;}
      timing?.detail('topology-upload');
      pending.records.push({entry,record:entry.back,packet});this._upload(entry,entry.back,packet,pending.stats);
    }}catch(error){this.rollback();throw error;}
  }
  _pending(entry){return this.pending?.records.find(record=>record.entry===entry);}
  _span(encoder,label,category,timing,pipeline,groups,dispatch){
    const c=encoder.beginComputePass({label,...this.owner.host.timestamps(timing,label,category)});c.setPipeline(pipeline);
    groups.forEach((group,i)=>{if(group)c.setBindGroup(i,group);});c.dispatchWorkgroups(...dispatch);c.end();
  }
  encodeValidation(encoder,timing){
    for(const state of this.pending?.records||[]){const {entry,record,packet}=state;
      const group=this._group(entry.validationPipeline,0,[{binding:0,resource:{buffer:record.selected,offset:0,size:packet.selected.byteLength}},
        {binding:1,resource:{buffer:record.csr,offset:0,size:packet.csr.byteLength}},{binding:2,resource:{buffer:record.index,offset:0,size:packet.index.byteLength}},
        {binding:3,resource:{buffer:record.lookup,offset:0,size:packet.lookup.byteLength}},{binding:4,resource:{buffer:this.owner.receipt}},{binding:5,resource:{buffer:entry.args}}]);
      const count=Math.max(packet.counts.vertexCount,packet.counts.triangleCount,packet.params[2],entry.proof.gridWidth*entry.proof.gridHeight,packet.counts.cellCount+1);
      this._span(encoder,entry.pass.recipe.id+'/topology-integer-guard','geometry-topology-validation',timing,entry.validationPipeline,[group],[Math.ceil(count/64),1,1]);
    }
  }
  compute(encoder,pass,timing){
    const entry=this.entries.get(pass);if(!entry)return false;const state=this._pending(entry);if(!state)throw fail('producer outside begin');
    const {record,packet}=state,a=pass.metadata.geometryTopologyLod.selected;
    const direct=this.owner.group(pass,entry.selectedPipeline,a.bindings.filter(binding=>binding.group===0),true);
    const map=this._group(entry.selectedPipeline,1,[{binding:0,resource:{buffer:record.selected,offset:0,size:packet.selected.byteLength}}]);
    this._span(encoder,pass.recipe.id+'/topology-selected','geometry',timing,entry.selectedPipeline,[direct,map],[Math.ceil(packet.counts.vertexCount*2/64),1,1]);
    const bindings=[{binding:0,resource:{buffer:record.selected,offset:0,size:packet.selected.byteLength}},{binding:1,resource:{buffer:record.lookup}},
      {binding:2,resource:{buffer:record.csr,offset:0,size:packet.csr.byteLength}},{binding:3,resource:this.owner.binding(entry.geometry.resource)}];
    if(entry.proof.paired)bindings.push({binding:4,resource:this.owner.binding(pass.recipe.computePair.secondResource)});
    const resample=this._group(entry.resamplePipeline,0,bindings);
    this._span(encoder,pass.recipe.id+'/topology-resample','geometry',timing,entry.resamplePipeline,[resample],[Math.ceil(entry.proof.gridWidth*entry.proof.gridHeight/64),1,1]);
    this.owner.temporal?.note(pass,null);return true;
  }
  hasReader(pass){return this.readers.has(pass);}
  bindReader(pass,compute){
    const reader=this.readers.get(pass);if(!reader)return false;const entry=reader.entry,state=this._pending(entry);
    if(!state)throw fail('reader outside begin');
    const table=reader.metadata.role==='current'?state.record:entry.front,packet=reader.metadata.role==='current'?state.packet:entry.acceptedPacket;
    compute.setPipeline(reader.pipeline);compute.setBindGroup(0,this.owner.group(pass,reader.pipeline,reader.metadata.artifact.bindings.filter(binding=>binding.group===0),true));
    compute.setBindGroup(1,this._group(reader.pipeline,1,[{binding:0,resource:{buffer:table.csr,offset:0,size:packet.csr.byteLength}},
      {binding:1,resource:this.owner.binding(reader.metadata.resource)}]));return true;
  }
  encodeGather(encoder,timing){
    for(const {entry,record,packet} of this.pending?.records||[]){
      const safe=this.owner.safe.get(entry.meshId),mesh=this.owner.host.meshes.find(mesh=>mesh.name===entry.meshId);
      const group=this._group(entry.gatherPipeline,0,[{binding:0,resource:{buffer:safe.back}},{binding:1,resource:{buffer:record.selected,offset:0,size:packet.selected.byteLength}},
        {binding:2,resource:{buffer:record.vertex}},{binding:3,resource:{buffer:mesh.previousWorld}},{binding:4,resource:{buffer:record.previousWorld}}]);
      this._span(encoder,entry.pass.recipe.id+'/topology-gather','geometry-topology-gather',timing,entry.gatherPipeline,[group],[Math.ceil(packet.counts.vertexCount/64),1,1]);
    }
  }
  drawMesh(meshId){
    const state=this.pending?.records.find(record=>record.entry.meshId===meshId);if(!state)return null;
    return {vertex:state.record.vertex,index:state.record.index,count:state.packet.counts.indexCount,vertexCount:state.packet.counts.vertexCount,previousWorld:state.record.previousWorld};
  }
  commit(motion){
    // All next pointers/counts were validated before GPU work. Never requery source
    // resources here: the Owner has already published source/History front pointers.
    const pending=this.pending;
    for(const {entry,record,packet}of pending?.records||[]){const old=entry.front;entry.front=record;entry.back=old;entry.acceptedPacket=packet;}
    if(pending){for(const key of Object.keys(this.totals))this.totals[key]+=pending.stats[key];this.frames++;}
    this.pending=null;
  }
  rollback(){
    for(const {entry,record}of this.pending?.records||[]){record.key=null;entry.argsKey=null;}
    this.pending=null;
  }
  dispose(){
    if(this.disposed)return;
    // GPU allocations remain in Owner.owned and are destroyed there exactly once.
    this.disposed=true;this.pending=null;this.entries.clear();this.readers.clear();this.exclusions.length=0;
    this.frames=0;this.ownedBytes=0;this.startupReferenceReadbackBytes=0;
    for(const key of Object.keys(this.totals))this.totals[key]=0;
  }
  inspect(){
    return {enabled:this.enabled,recipe,disposed:this.disposed,applied:this.entries.size>0,reason:this.disposed?'disposed':this.entries.size?'selected-parametric-fixed-grid':this.enabled?'no-eligible-producer':'disabled',frames:this.frames,ownedBytes:this.ownedBytes,startupReferenceReadbackBytes:this.startupReferenceReadbackBytes,
      normalReadbackBytes:0,...this.totals,exclusions:this.exclusions.map(value=>({...value})),producers:[...this.entries.values()].map(entry=>({id:entry.pass.recipe.id,meshId:entry.meshId,
        reason:'selected-parametric-fixed-grid',fullEvaluationVertexCount:entry.acceptedPacket.counts.vertexCount,fullEvaluationLaneCount:entry.acceptedPacket.counts.vertexCount*2,
        originalVertexCount:entry.proof.gridWidth*entry.proof.gridHeight,drawVertexCount:entry.acceptedPacket.counts.vertexCount,drawTriangleCount:entry.acceptedPacket.counts.triangleCount,
        drawIndexCount:entry.acceptedPacket.counts.indexCount,protectedCellCount:entry.acceptedPacket.counts.protectedCellCount,fineCellCount:entry.acceptedPacket.counts.fineCellCount,
        ownedBytes:entry.capacity.ownedBytes,maxVertexCapacity:entry.proof.gridWidth*entry.proof.gridHeight,maxIndexCapacity:6*(entry.proof.gridWidth-1)*(entry.proof.gridHeight-1),readerCount:entry.readerDescriptions.length})),
      scope:'Selected full evaluation and active raster counts; fine source/History and maximum private capacities remain allocated. Startup reference readback only; successful transactions only.'};
  }
}
