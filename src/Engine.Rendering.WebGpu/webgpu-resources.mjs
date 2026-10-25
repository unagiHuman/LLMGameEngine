import {shadowKinds} from './webgpu-shadows.mjs';
export const resourceLayoutAbi = 'webgpu-resource-layout-v1';
export const resourceArenaAbi = 'webgpu-resource-layout-v2';
export const resourceCubeAbi = 'webgpu-resource-layout-v3';
export const resourceShadowAbi = 'webgpu-resource-layout-v4';
const storageKinds = new Set(['colorBuffer','storageBuffer','normalBuffer','roughnessBuffer','surfaceUvBuffer','layerDepthBuffer']);
const fail = () => new Error('WEBGPU_AUTHORING_RESOURCE_LAYOUT');
const viewOperations=new Set(['ViewWorldPosition','ViewDepth','ViewDistance','ViewValid','ViewProjectedUv','ViewProjectedDepth',
  'ViewProjectedValid','ViewProjectedViewDepth','ViewEye','ViewTexelUv','ViewIncidentDirection','ViewTexelSize','ViewDepthMonotonic']);
export function programViewFloatCount(program) {
  return program.nodes.some(n=>viewOperations.has(n.operation))?44:
    program.nodes.some(n=>n.operation==='Input'&&['worldPosition','viewDepth','cameraDistance','surfaceValid'].includes(n.name))?24:0;
}

/** Derive placement from the authored plan, so rehashed metadata cannot invent resource aliases. */
export function validatePassResourceLayout(recipe, metadata) {
  if(['shader','compute'].includes(recipe.kind)&&recipe.program?.resources?.some(r=>shadowKinds.has(r.kind))&&metadata.resourceLayout?.abi!==resourceShadowAbi)throw fail();
  if(['shader','compute'].includes(recipe.kind)&&recipe.program?.resources?.some(r=>r.kind==='textureCube')&&![resourceCubeAbi,resourceShadowAbi].includes(metadata.resourceLayout?.abi))throw fail();
  if(metadata.resourceLayout === undefined){
    if([resourceLayoutAbi,resourceArenaAbi,resourceCubeAbi,resourceShadowAbi].some(abi=>metadata.artifact?.sourceBindingAbi?.includes(':'+abi+':')))throw fail();
    return null; // Published legacy manifests retain their storage Uniform ABI.
  }
  const declared=metadata.resourceLayout,resources=recipe.program?(recipe.program.resources||[]):null;
  if(!resources||resources.length>8||!['shader','compute'].includes(recipe.kind)||![resourceLayoutAbi,resourceArenaAbi,resourceCubeAbi,resourceShadowAbi].includes(declared.abi))throw fail();
  const counts={Float:1,Float2:2,Float3:3,Float4:4};let uniformFloatCount=0;
  const uniforms=recipe.program.nodes.filter(n=>n.operation==='Uniform').map(n=>{
    const count=counts[n.type];if(!count)throw fail();
    const u={name:n.name,offset:uniformFloatCount,count};uniformFloatCount+=count;return u;
  });
  if(JSON.stringify(uniforms)!==JSON.stringify(metadata.uniforms)||uniformFloatCount!==metadata.uniformFloatCount
      ||metadata.viewUniformFloatCount!==programViewFloatCount(recipe.program))throw fail();
  const hasMotion=resources.some(r=>r.kind==='motion2D');
  const originalStorage=new Set(resources.filter(r=>storageKinds.has(r.kind)).map(r=>JSON.stringify([r.kind,recipe.samples?.[r.name]?.resource])));
  const hasCube=resources.some(r=>r.kind==='textureCube');
  const hasShadow=resources.some(r=>shadowKinds.has(r.kind));
  const useArena=3+originalStorage.size+Number(hasMotion)>8;
  if(declared.abi!==(hasShadow?resourceShadowAbi:hasCube?resourceCubeAbi:useArena?resourceArenaAbi:resourceLayoutAbi))throw fail();
  if(useArena&&3+originalStorage.size+Number(hasMotion)<=8)throw fail();
  const physical=new Map(),samples=[],arenaResources=[];let arenaBinding;
  let storageSampleBindings=0;
  for(let slot=0;slot<resources.length;slot++) {
    const resource=resources[slot],sample=recipe.samples?.[resource.name];
    if(!sample||sample.kind!==resource.kind)throw fail();
    const arena=useArena&&storageKinds.has(sample.kind);
    const key=arena?'readOnlyArena':JSON.stringify([sample.kind,sample.resource]);
    let binding=physical.get(key);
    if(binding===undefined){binding=5+physical.size;physical.set(key,binding);if(storageKinds.has(sample.kind))storageSampleBindings++;}
    if(arena){arenaBinding=binding;if(!arenaResources.includes(sample.resource))arenaResources.push(sample.resource);}
    samples.push({name:resource.name,binding,uniformOffset:uniformFloatCount+slot*16});
  }
  const readOnlyArena=useArena?{binding:arenaBinding,resources:arenaResources}:undefined;
  if(JSON.stringify(declared.readOnlyArena)!==JSON.stringify(readOnlyArena))throw fail();
  const motionTableBinding=hasMotion?5+physical.size:undefined;
  const shadowUniformOffset=uniformFloatCount+resources.length*16+(metadata.viewUniformFloatCount||0),shadowResource=resources.find(r=>shadowKinds.has(r.kind)),
    shadowUniformFloatCount=hasShadow?(shadowResource.kind.includes('Cascades')?96:20):0;
  if(hasShadow?(metadata.shadowUniformOffset!==shadowUniformOffset||metadata.shadowUniformFloatCount!==shadowUniformFloatCount):metadata.shadowUniformOffset!==undefined||metadata.shadowUniformFloatCount!==undefined)throw fail();
  const uniformByteSize=Math.max(16,Math.ceil((shadowUniformOffset+shadowUniformFloatCount)/4)*16);
  const storageBufferBindings=3+storageSampleBindings+Number(hasMotion);
  if(uniformByteSize>65536||storageBufferBindings>8||declared.uniformByteSize!==uniformByteSize||declared.sampleBindingCount!==physical.size
      ||declared.storageBufferBindings!==storageBufferBindings||metadata.motionTableBinding!==motionTableBinding
      ||metadata.samples.length!==samples.length||metadata.samples.some((s,i)=>s.name!==samples[i].name||s.binding!==samples[i].binding
        ||s.uniformOffset!==samples[i].uniformOffset||s.metadataFloats!==16))throw fail();
  const expected=new Map([[0,'sampled-texture'],[1,'read-only-storage-buffer'],[2,'storage-buffer'],[3,'uniform-buffer'],
    [4,recipe.computePair?'storage-buffer':'read-only-storage-buffer'],[31,'uniform-buffer']]);
  for(const s of metadata.samples)expected.set(s.binding,storageKinds.has(s.kind)?'read-only-storage-buffer':'sampled-texture');
  if(hasMotion)expected.set(motionTableBinding,'read-only-storage-buffer');
  metadata.samples.filter(s=>s.kind==='identityDepth2D').forEach((s,i)=>expected.set(5+physical.size+Number(hasMotion)+i,'sampled-texture'));
  const artifact=metadata.artifact,seen=new Set();
  if(!artifact||!artifact.sourceBindingAbi?.includes(':'+declared.abi+':')
      ||[resourceLayoutAbi,resourceArenaAbi,resourceCubeAbi,resourceShadowAbi].some(abi=>abi!==declared.abi&&artifact.sourceBindingAbi.includes(':'+abi+':')))throw fail();
  for(const b of artifact.bindings){
    if(b.group!==0||seen.has(b.binding)||expected.get(b.binding)!==b.kind
        ||metadata.samples.some(s=>s.binding===b.binding&&(s.kind==='textureCube'||shadowKinds.has(s.kind)))&&b.wgslType!=='texture_2d_array<f32>'
        ||b.binding===3&&b.minBindingSize!==uniformByteSize||b.binding===31&&b.minBindingSize!==64)throw fail();
    seen.add(b.binding);
  }
  return {samples,motionTableBinding,uniformByteSize,storageBufferBindings,sampleBindingCount:physical.size,readOnlyArena};
}

/** Derive scratch slices from owned resource sizes; manifest offsets and sizes are never trusted. */
export function readOnlyArenaSlices(metadata,resources) {
  const arena=metadata.resourceLayout?.readOnlyArena;if(!arena)return null;
  let bytes=0;const slices=[];
  for(const id of arena.resources){
    const resource=resources.get(id);if(!resource||!Number.isSafeInteger(resource.bytes)||resource.bytes<4||resource.bytes%4)throw fail();
    const byteOffset=bytes;bytes+=Math.ceil(resource.bytes/16)*16;
    if(!Number.isSafeInteger(bytes)||bytes/4>0xffffffff)throw fail();
    slices.push({resource:id,byteOffset,bytes:resource.bytes,baseWord:byteOffset/4});
  }
  return {binding:arena.binding,bytes,slices};
}

export function passUniformByteSize(metadata) {
  return metadata.resourceLayout?.uniformByteSize
    ?? Math.max(4,(metadata.uniformFloatCount+metadata.samples.length*16+(metadata.viewUniformFloatCount||0))*4);
}

export function validatePostKernel(recipe,metadata) {
  if(recipe.kind!=='fxaa'){if(metadata.kernelAbi!==undefined)throw new Error('WEBGPU_POST_KERNEL_ABI');return;}
  const a=metadata.artifact,expected=new Map([[1,'read-only-storage-buffer'],[2,'storage-buffer'],[31,'uniform-buffer']]);
  if(recipe.program||recipe.outputSpace!=='SrgbColor'||recipe.auxiliaryInput!=null||metadata.kernelAbi!=='engine-fxaa-64-v1'
      ||metadata.resourceLayout!==undefined||metadata.uniformFloatCount!==0||metadata.viewUniformFloatCount!==0
      ||metadata.uniforms.length||metadata.samples.length||!a||a.sourceBindingAbi!=='engine-fxaa-64-v1'
      ||metadata.requiresDepth||metadata.motionTableBinding!==undefined||a.outputChannels!==4
      ||a.entryPoint!=='authoredMain'||a.stage!=='compute'||a.bindings.length!==3
      ||new Set(a.bindings.map(b=>b.binding)).size!==3||a.bindings.some(b=>b.group!==0||expected.get(b.binding)!==b.kind||b.binding===31&&b.minBindingSize!==64)
      ||a.requiredLimits.workgroupX!==8||a.requiredLimits.workgroupY!==8||a.requiredLimits.workgroupZ!==1)throw new Error('WEBGPU_POST_KERNEL_ABI');
}
