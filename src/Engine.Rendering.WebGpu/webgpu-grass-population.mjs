// Fixed seed/heightfield placement, stable workgroup scan, separate camera/light indexed-indirect lists.
const fail=()=>new Error('WEBGPU_GRASS_POPULATION'),proofs=new WeakMap();
const integer=(x,lo,hi)=>Number.isInteger(x)&&x>=lo&&x<=hi;
export function grassPopulationDefinition(p){
  if(proofs.has(p))return proofs.get(p);
  const names=['version','terrain','seed','columns','spacingMm','centerXmm','centerZmm','minimumHeightMm','heightVariationMm','pathHalfWidthMm','pathCentersXmm','batches'];
  if(!p||Object.keys(p).length!==names.length||names.some(k=>!Object.hasOwn(p,k))||![1,2,3,4,5,6].includes(p.version)||typeof p.terrain!=='string'||p.terrain.length>90000
    ||!integer(p.seed,0,0xffffffff)||!integer(p.columns,1,p.version===1?32:p.version===2?56:96)||!integer(p.spacingMm,500,32000)||p.version>=3&&(p.spacingMm>8000||p.centerXmm!==0||p.centerZmm!==0)||!integer(p.centerXmm,-1000000,1000000)||!integer(p.centerZmm,-1000000,1000000)
    ||!integer(p.minimumHeightMm,100,30000)||!integer(p.heightVariationMm,0,10000)||p.minimumHeightMm+p.heightVariationMm>40000||!integer(p.pathHalfWidthMm,0,32000)||!Array.isArray(p.batches)||p.batches.length!==4)throw fail();
  if(p.version>=3&&((p.minimumHeightMm+p.heightVariationMm)*(p.version>=4?2287:1105)+p.spacingMm*1000>p.columns*p.spacingMm*(p.version>=4?7500:9000)/96||(p.version>=4?Math.max((p.minimumHeightMm+p.heightVariationMm)*1210,3880000):(p.minimumHeightMm+p.heightVariationMm)*2100)+p.spacingMm*4000>p.columns*p.spacingMm*250))throw fail();
  const text=atob(p.terrain),data=Uint8Array.from(text,c=>c.charCodeAt(0));if(data.length<48||String.fromCharCode(...data.slice(0,4))!=='THF1')throw fail();
  const view=new DataView(data.buffer),header=Array.from({length:7},(_,i)=>view.getInt32(4+i*4,true)),[width,depth,originXmm,originZmm,spacingMm]=header;
  if(!integer(width,2,129)||!integer(depth,2,129)||!integer(originXmm,-1000000,1000000)||!integer(originZmm,-1000000,1000000)||!integer(spacingMm,100,10000)||header[5]!==0||header[6]!==0||data.length!==32+width*depth*4)throw fail();
  if(!Array.isArray(p.pathCentersXmm)||p.pathCentersXmm.length!==depth||p.pathCentersXmm.some((x,i)=>!integer(x,-1000000,1000000)||i&&Math.abs(x-p.pathCentersXmm[i-1])>100000))throw fail();
  const ground=new Int32Array(width*depth+depth);for(let i=0;i<width*depth;i++){const h=view.getInt32(32+i*4,true);if(Math.abs(h)>40000||i%width&&Math.abs(h-ground[i-1])>10000||i>=width&&Math.abs(h-ground[i-width])>10000)throw fail();ground[i]=h;}ground.set(p.pathCentersXmm,width*depth);
  const ids=new Set();for(const b of p.batches){if(!b||Object.keys(b).length!==2||typeof b.meshId!=='string'||!b.meshId||typeof b.materialId!=='string'||!b.materialId||ids.has(b.meshId+'\n'+b.materialId))throw fail();ids.add(b.meshId+'\n'+b.materialId);}
  const capacity=p.columns*p.columns*(p.version>=3?2:1),result={ground,width,depth,originXmm,originZmm,spacingMm,capacity,bytes:384+ground.byteLength+capacity*32+capacity*8*160+160};proofs.set(p,result);return result;
}
export function validateGrassPopulation(scene,m,frame=scene.frame){
  const p=scene.gpuGrassPopulation;if(!p)return;grassPopulationDefinition(p);const reserved=p.version===1?1024:p.version>=3?0x02000000:p.columns*p.columns;
  if(p.version>=3&&[frame.uniform[32],frame.uniform[34]].some(x=>!Number.isFinite(x)||Math.abs(x)>1000000))throw fail();
  if(!scene.gpuGrassWindEnabled||frame.instances.some(i=>i.values[27]===1||i.objectId>0x10000000&&i.objectId<=0x10000000+reserved||i.objectId>0x20000000&&i.objectId<=0x20000000+reserved)||m.gbuffer?.layout?.id!=='surface-standard-half'||m.plan.layers?.length||m.plan.geometryInputs?.length||m.passes.some(p=>p.motionTableBinding!==undefined)||m.shadows?.length!==1||m.shadows[0].mapCount!==1||!Array.isArray(scene.gpuGrassPalette)||scene.gpuGrassPalette.length!==4)throw fail();
  for(const [name,entry] of [['grassPlacementArtifact','grassPlaceMain'],['grassCompactionArtifact','grassCompactMain']]){const a=m.gbuffer[name];if(!a||a.stage!=='compute'||a.entryPoint!==entry||a.sourceBindingAbi!=='engine-grass-population-v1'||a.requiredLimits?.workgroupX!==64||a.requiredLimits?.workgroupY!==1||a.requiredLimits?.workgroupZ!==1||a.bindings.some(b=>b.group!==0||b.binding>4||b.binding===0&&(b.kind!=='uniform-buffer'||b.minBindingSize!==384)||b.binding>0&&!['storage-buffer','read-only-storage-buffer'].includes(b.kind)))throw fail();}
  for(const [index,b] of p.batches.entries()){const mesh=scene.meshes.find(x=>x.name===b.meshId),material=scene.materials.find(x=>x.id===b.materialId),program=m.plan.materialPrograms?.find(x=>x.id===material?.program?.id),palette=scene.gpuGrassPalette[index];
    if(!Array.isArray(palette)||palette.length!==8||palette.some(x=>!Number.isFinite(x))||palette.slice(0,5).some(x=>x<0||x>1)||palette[3]!==1||palette[5]<.045||palette[5]>1||palette[6]!==Number(material?.texture.filter==='Linear')||palette[7]!==Number(material?.texture.address==='Repeat'))throw fail();
    if(!mesh||mesh.fixedTopologyMotion||material?.blend!=='Opaque'||!program?.fragment.entryPoint.startsWith('engineMasked_shadowCaster_gpuGrass_indirect_'))throw fail();
    if((program.fragment.entryPoint.includes('_window_')||program.fragment.entryPoint.endsWith('_meadow')||program.fragment.entryPoint.endsWith('_region')||(program.fragment.entryPoint.endsWith('_perf')||program.fragment.entryPoint.endsWith('_sperf')))!==(p.version>=3)||program.fragment.entryPoint.endsWith('_meadow')!==(p.version===4)||program.fragment.entryPoint.endsWith('_region')!==(p.version===5)||(program.fragment.entryPoint.endsWith('_perf')||program.fragment.entryPoint.endsWith('_sperf'))!==(p.version===6))throw fail();
    let lo=false,hi=false;for(let i=0;i<mesh.vertices.length;i+=8){const [x,y,z]=mesh.vertices.slice(i,i+3);if(y<0||y>1||Math.abs(x)>.6500001||Math.abs(z)>.6500001)throw fail();lo||=Math.abs(x+(p.version===1?.65:.33))<1e-6&&y===0&&Math.abs(z+(p.version===1?.65:.25))<1e-6;hi||=Math.abs(x-(p.version===1?.65:.33))<1e-6&&y===1&&Math.abs(z-(p.version===1?.65:.25))<1e-6;}if(!lo||!hi)throw fail();
    for(const index of p.version===1?mesh.indices:Array.from({length:mesh.vertices.length/8},(_,i)=>i)){const [x,y,z]=mesh.vertices.slice(index*8,index*8+3),mx=Math.abs(x)+.15*y*y,mz=Math.abs(z)+.06*y*y;if(mx*mx+mz*mz>.36)throw fail();}
  }
}
async function module(owner,a,label){
  if(!/^[a-zA-Z0-9_.-]+\.wgsl$/.test(a.wgsl))throw fail();const r=await owner.preparation.fetchBytes(new URL(a.wgsl,owner.url));if(!r.ok||r.bytes.byteLength>1048576)throw fail();
  const digest=[...new Uint8Array(await crypto.subtle.digest('SHA-256',r.bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');if(digest!==a.wgslSha256)throw fail();return owner.module(new TextDecoder().decode(r.bytes),label);
}
export async function prepareGrassPopulation(owner){
  const p=owner.host.sceneAssets?.scene.gpuGrassPopulation;if(!p)return;validateGrassPopulation(owner.host.sceneAssets.scene,owner.manifest);const d=grassPopulationDefinition(p);
  if(owner.device.limits.maxComputeInvocationsPerWorkgroup<64||owner.device.limits.maxStorageBuffersPerShaderStage<4)throw fail();
  const prep=owner.preparation,layout=prep.groupLayout({entries:Array.from({length:5},(_,binding)=>({binding,visibility:GPUShaderStage.COMPUTE,buffer:{type:binding===0?'uniform':binding===1?'read-only-storage':'storage',minBindingSize:binding===0?384:4}}))});
  const pipelineLayout=prep.pipelineLayout({bindGroupLayouts:[layout]}),a=owner.manifest.gbuffer;
  const buffers=[owner.buffer('grass-parameters',384,GPUBufferUsage.UNIFORM),owner.buffer('grass-ground',d.ground.byteLength,GPUBufferUsage.STORAGE,d.ground),owner.buffer('grass-roots',d.capacity*32,GPUBufferUsage.STORAGE),owner.buffer('grass-compacted',d.capacity*8*160,GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX),owner.buffer('grass-indirect',160,GPUBufferUsage.STORAGE|GPUBufferUsage.INDIRECT)];
  const group=owner.device.createBindGroup({layout,entries:buffers.map((buffer,binding)=>({binding,resource:{buffer}}))});
  const placement=await prep.computePipeline({label:'grass-place',layout:pipelineLayout,compute:{module:await module(owner,a.grassPlacementArtifact,'grass-placement'),entryPoint:'grassPlaceMain'}});
  const compaction=await prep.computePipeline({label:'grass-compact',layout:pipelineLayout,compute:{module:await module(owner,a.grassCompactionArtifact,'grass-compaction'),entryPoint:'grassCompactMain'}});
  owner.grassPopulation={definition:p,data:d,buffers,group,placement,compaction};
}
export function encodeGrassPopulation(owner,encoder,frame,timing){
  const g=owner.grassPopulation;if(!g||owner.host.options.grassPopulationEnabled===false)return;const p=g.definition,d=g.data,bytes=new ArrayBuffer(384),f=new Float32Array(bytes),u=new Uint32Array(bytes),i=new Int32Array(bytes);
  const shadow=[...owner.shadows.values()][0],light=(shadow.candidateValues??shadow.values??shadow.metadata.declaration).viewProjection;
  f.set(frame.uniform.slice(0,16));f.set(light,16);f.set(frame.uniform.slice(32,35),32);u[35]=owner.host.options.grassFrustumCulling===false?0:1;
  u[36]=p.columns;u[37]=p.seed;i[38]=p.spacingMm;i[39]=p.centerXmm;i[40]=p.centerZmm;i[41]=p.minimumHeightMm;i[42]=p.heightVariationMm;u[43]=d.capacity;
  i.set([d.width,d.depth,d.originXmm,d.originZmm,d.spacingMm,p.pathHalfWidthMm],44);
  if(p.version>=3){u[50]=p.version;const unit=p.columns*p.spacingMm*.001/32;f.set((p.version>=4?[8,12,12,13.5,48,56,20/3,12]:[6,10,10,13,48,56,8,12]).map(x=>x*unit),72);}
  if(p.version>=4){const unit=p.columns*p.spacingMm*.001/32;f[51]=100/3*unit;f[72]=6*unit;f[73]=28/3*unit;}
  for(let b=0;b<4;b++){
    // Materials are static ownership data. C# sends these values as a checked population palette.
    const palette=owner.host.sceneAssets.scene.gpuGrassPalette[b];f.set(palette.slice(0,4),52+b*4);f.set(palette.slice(4),80+b*4);u[68+b]=owner.host.meshes.find(m=>m.name===p.batches[b].meshId).count;
  }
  owner.device.queue.writeBuffer(g.buffers[0],0,bytes);
  encoder.clearBuffer(g.buffers[3]);
  for(const [pipeline,count,label] of [[g.placement,Math.ceil(d.capacity/64),'grass-placement'],[g.compaction,8,'grass-compaction']]){const pass=encoder.beginComputePass({label,...owner.host.timestamps(timing,label,'grass-compute')});pass.setPipeline(pipeline);pass.setBindGroup(0,g.group);pass.dispatchWorkgroups(count);pass.end();}
  owner.host.report.gpuGrass={compute:true,capacity:d.capacity,normalReadbackBytes:0,indirect:true};
}
export function drawGrassPopulation(owner,raster,view,frameGroup){
  const g=owner.grassPopulation;if(!g||owner.host.options.grassPopulationEnabled===false)return 0;
  for(let b=0;b<4;b++){const batch=g.definition.batches[b],mesh=owner.host.meshes.find(m=>m.name===batch.meshId),asset=owner.host.sceneAssets.materials.get(batch.materialId);
    if(view===0){const program=owner.materialPrograms.get(asset.program.definition.id);raster.setPipeline(program.pipeline);raster.setBindGroup(0,frameGroup);raster.setBindGroup(1,asset.group);raster.setBindGroup(2,owner.materialGroup(asset,program));}
    else{const shadow=[...owner.shadows.values()][0],program=shadow.masked.get(asset.program.definition.id);raster.setPipeline(program.pipeline);raster.setBindGroup(0,frameGroup);raster.setBindGroup(1,asset.group);raster.setBindGroup(2,owner.materialGroup(asset,program.program));}
    raster.setVertexBuffer(0,mesh.vertex);raster.setVertexBuffer(1,g.buffers[3],(view*4+b)*g.data.capacity*160,g.data.capacity*160);raster.setIndexBuffer(mesh.index,'uint32');raster.drawIndexedIndirect(g.buffers[4],(view*4+b)*20);
  }return 4;
}
export async function captureGrassPopulation(owner,first=0,count){
  const g=owner.grassPopulation;if(!g)throw fail();count??=g.data.capacity;
  if(!integer(first,0,g.data.capacity-1)||!integer(count,1,g.data.capacity-first))throw fail();
  const size=count*1312+160;if(size>4194304)throw fail();
  const read=owner.own(owner.device.createBuffer({label:'grass-explicit-diagnostic',size,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),size);
  try{const encoder=owner.device.createCommandEncoder();encoder.copyBufferToBuffer(g.buffers[2],first*32,read,0,count*32);encoder.copyBufferToBuffer(g.buffers[4],0,read,count*32,160);
    for(let group=0;group<8;group++)encoder.copyBufferToBuffer(g.buffers[3],(group*g.data.capacity+first)*160,read,count*32+160+group*count*160,count*160);
    owner.device.queue.submit([encoder.finish()]);await read.mapAsync(GPUMapMode.READ);const data=read.getMappedRange().slice(0);read.unmap();return {roots:Array.from(new Uint32Array(data,0,count*8)),instances:Array.from(new Float32Array(data,count*32+160,count*8*40)),arguments:Array.from(new Uint32Array(data,count*32,40))};}finally{owner.release(read);}
}
