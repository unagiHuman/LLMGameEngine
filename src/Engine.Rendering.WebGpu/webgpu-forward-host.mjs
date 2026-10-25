import {WebGpuRenderer} from './webgpu-renderer.mjs';
import {WebGpuSceneResources,validateScenePacket,validateForwardFrame} from './webgpu-scene.mjs';

/** The existing 160-byte vertex instance ABI stores ObjectId as uint bits, not a float value. */
export function packSceneInstances(instances){
  if(!Array.isArray(instances)||instances.length>32)throw new Error('WEB_SCENE_INSTANCE_BOUNDS');
  const floats=new Float32Array(instances.length*40),uints=new Uint32Array(floats.buffer);
  instances.forEach((i,n)=>{
    if(!i||!Number.isInteger(i.objectId)||i.objectId<1||i.objectId>0xffffffff||!Array.isArray(i.values)||i.values.length!==40||!i.values.every(v=>Number.isFinite(v)&&Number.isFinite(Math.fround(v))))throw new Error('WEB_SCENE_INSTANCE');
    floats.set(i.values,n*40);uints[n*40+36]=i.objectId;
  });return floats;
}

/** Shared default ForwardScene execution. Uses the existing cooked material shaders and resource owner. */
export class WebGpuForwardHost extends WebGpuRenderer {
  constructor(...args){super(...args);this.depthSampling=true;}
  async fetch(path,json=false){if(path==='meshes.json')return [];return super.fetch(path,json);}
  async applyScene(packet){
    if(this.sceneAssets||this.disposed)throw new Error('WEB_SCENE_OWNER_BUSY');
    const checked=await validateScenePacket(packet);
    if(checked.scene.lodCrossfadeEnabled)throw new Error('LOD_CROSSFADE_GBUFFER_REQUIRED');
    if((checked.scene.instanceCapacity??32)>32||checked.scene.materials.some(m=>m.program)||checked.scene.frame.motion||checked.scene.frame.shadow)throw new Error('WEB_SCENE_PLAN_REQUIRED');
    const owner=new WebGpuSceneResources(this,checked);
    try{
      this.alphaPipelines=new Map();
      const blends=[...new Set(checked.scene.materials.map(m=>m.blend).filter(b=>b&&b!=='Opaque'))];
      if(blends.length){
        const [code,metadata,vertexCode,vertexMetadata]=await Promise.all([this.fetch('shaders/hdr-alpha-fragment.wgsl'),this.fetch('shaders/hdr-alpha-fragment.manifest.json',true),this.fetch('shaders/scene-alpha-vertex.wgsl'),this.fetch('shaders/scene-alpha-vertex.manifest.json',true)]);
        if(metadata.entryPoint!=='fragmentHdrMain'||vertexMetadata.entryPoint!=='commonVertexMain')throw new Error('WEB_SCENE_ALPHA_SHADER_ABI');
        const module=await this.preparation.module(code,'scene-alpha');
        const vertexModule=await this.preparation.module(vertexCode,'scene-alpha-vertex');
        const layout=this.preparation.pipelineLayout({bindGroupLayouts:[this.sharedFrameLayout,this.sharedMaterialLayout]});
        for(const blend of blends)this.alphaPipelines.set(blend,await this.preparation.renderPipeline({label:'scene-'+blend,layout,vertex:{...this.forwardVertex,module:vertexModule,entryPoint:'commonVertexMain'},
          fragment:{module,entryPoint:'fragmentHdrMain',targets:[{format:'rgba16float',writeMask:GPUColorWrite.RED|GPUColorWrite.GREEN|GPUColorWrite.BLUE,blend:{color:{srcFactor:'src-alpha',dstFactor:blend==='AlphaBlend'?'one-minus-src-alpha':'one',operation:'add'},alpha:{srcFactor:'zero',dstFactor:'one',operation:'add'}}},{format:'r32uint',writeMask:0}]},
          primitive:{topology:'triangle-list',cullMode:'none'},depthStencil:{format:'depth24plus',depthWriteEnabled:false,depthCompare:'less'}}));
      }
      await owner.initialize();this.sceneAssets=owner;this.meshes=owner.meshes;this.report.sceneSha256=checked.sha256;
    }
    catch(error){await owner.dispose();throw error;}
  }
  drawFrame(source){
    if(this.dead||this.disposed||!this.sceneAssets)throw new Error('WEB_SCENE_STOPPED');
    const frame=structuredClone(source),owner=this.sceneAssets;
    validateForwardFrame(frame,owner.scene.materials,owner.scene.instanceCapacity??32);
    if(!Array.isArray(frame.uniform)||frame.uniform.length!==52||!frame.uniform.every(Number.isFinite)||frame.uniform[48]!==0
      ||!Array.isArray(frame.clear)||frame.clear.length!==4||!frame.clear.every(Number.isFinite)
      ||frame.instances.some(i=>!owner.meshes.some(m=>m.name===i.meshId)||!owner.materials.has(i.materialId)))throw new Error('WEB_SCENE_FRAME');
    const values=packSceneInstances(frame.instances);
    this.resize();
    this.device.queue.writeBuffer(this.uniform,0,new Float32Array(frame.uniform));
    if(values.length)this.device.queue.writeBuffer(owner.instances,0,values);
    const encoder=this.device.createCommandEncoder({label:'shared-forward-scene'});
    const pass=encoder.beginRenderPass({colorAttachments:[{view:this.hdr.createView(),loadOp:'clear',storeOp:'store',clearValue:frame.clear},{view:this.ids.createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]}],depthStencilAttachment:{view:this.depth.createView(),depthLoadOp:'clear',depthStoreOp:'store',depthClearValue:1}});
    pass.setPipeline(this.forward);pass.setBindGroup(0,this.frameGroup);
    const queue=[];let opaque=0,transparent=0;
    for(const alpha of [false,true])frame.instances.forEach((instance,n)=>{
      const material=owner.scene.materials.find(m=>m.id===instance.materialId),blend=material.blend||'Opaque';if((blend!=='Opaque')!==alpha)return;
      const mesh=owner.meshes.find(m=>m.name===instance.meshId);pass.setPipeline(alpha?this.alphaPipelines.get(blend):this.forward);
      pass.setBindGroup(0,this.frameGroup);pass.setBindGroup(1,owner.materials.get(instance.materialId).group);pass.setVertexBuffer(0,mesh.vertex);pass.setVertexBuffer(1,owner.instances,n*160,160);pass.setIndexBuffer(mesh.index,'uint32');pass.drawIndexed(mesh.count);
      if(alpha){transparent++;queue.push(instance.objectId);}else opaque++;
    });pass.end();this.report.draws={opaque,transparent,total:opaque+transparent,transparentObjectIds:queue};
    const tone=encoder.beginComputePass();tone.setPipeline(this.tone);tone.setBindGroup(2,this.toneGroup);tone.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));tone.end();
    const present=encoder.beginRenderPass({colorAttachments:[{view:this.context.getCurrentTexture().createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,1]}]});present.setPipeline(this.present);present.setBindGroup(2,this.presentGroup);present.draw(3);present.end();
    this.device.queue.submit([encoder.finish()]);this.report.frames++;this.report.instances=frame.instances.length;
  }
  async dispose(){try{await this.sceneAssets?.dispose();}finally{await super.dispose();}}
}
