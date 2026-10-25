// Browser execution is isolated from the Windows Vulkan host. No pixel readback in draw().
import {WebGpuPreparation} from './webgpu-preparation.mjs';
import {FrustumCullingFrame,meshPositionBounds,validateFrustumCullingOption} from './webgpu-frustum-culling.mjs';

export class WebGpuRenderer {
  constructor(canvas, report, options={}) { validateFrustumCullingOption(options.frustumCulling);this.canvas=canvas;this.report=report;this.options=options;this.owned=new Set();this.resourceBytes=new Map();this.sizeOwned=new Set();this.dead=false; }
  own(resource,size=false,bytes=0){this.owned.add(resource);this.resourceBytes.set(resource,bytes);if(size)this.sizeOwned.add(resource);this.memory();return resource;}
  memory(){const bytes=[...this.resourceBytes.values()].reduce((a,b)=>a+b,0);this.report.ownedResources=this.owned.size;this.report.logicalGpuBytes=bytes;this.report.peakLogicalGpuBytes=Math.max(this.report.peakLogicalGpuBytes||0,bytes);}
  buffer(label,data,usage){const bytes=Math.max(4,data.byteLength);const b=this.own(this.device.createBuffer({label,size:bytes,usage:usage|GPUBufferUsage.COPY_DST}),false,bytes);this.device.queue.writeBuffer(b,0,data);return b;}
  async initialize(){
    if(this.initializing||this.disposed)throw new Error('WEBGPU_INITIALIZATION_BUSY');
    const started=performance.now();this.report.hostInitialization={status:'initializing',milliseconds:0};
    this.initializing=this.initializeResources();
    try{await this.initializing;this.report.hostInitialization.status='ready';this.preparation.work('host-ready');}
    catch(error){await this.preparation?.drain();this.report.hostInitialization.status='failed';throw error;}
    finally{this.report.hostInitialization.milliseconds=performance.now()-started;this.initializing=null;}
  }
  async initializeResources(){
    if(!globalThis.isSecureContext)throw new Error('WebGPU requires HTTPS or localhost.');
    if(!navigator.gpu)throw new Error('WebGPU is unavailable in this browser.');
    const powerPreference=this.options.powerPreference??'high-performance';
    if(!['high-performance','low-power','default'].includes(powerPreference))throw new Error('WEBGPU_POWER_PREFERENCE');
    const attachmentByteLimit=this.options.attachmentByteLimit??52;
    if(![32,52].includes(attachmentByteLimit))throw new Error('WEBGPU_ATTACHMENT_BYTE_LIMIT');
    const adapter=await navigator.gpu.requestAdapter(powerPreference==='default'?{}:{powerPreference});if(!adapter)throw new Error('No WebGPU adapter available.');
    this.timestampAvailable=adapter.features.has('timestamp-query');
    // Device defaults remain at 32 bytes unless the advertised capacity is requested.
    const attachmentBytes=Math.min(attachmentByteLimit,adapter.limits.maxColorAttachmentBytesPerSample??32);
    this.device=await adapter.requestDevice({requiredFeatures:this.timestampAvailable?['timestamp-query']:[],requiredLimits:{maxColorAttachmentBytesPerSample:attachmentBytes}});
    if(this.disposed)throw new Error('WEBGPU_PREPARATION_STOPPED');
    this.preparation=new WebGpuPreparation(this.device,this.report,4,this.options.onPreparationProgress);this.preparation.work('adapter');
    const info=adapter.info;this.report.adapter={requestedPowerPreference:powerPreference,vendor:info.vendor,architecture:info.architecture,device:info.device,description:info.description,isFallbackAdapter:info.isFallbackAdapter??null};this.report.errors=[];
    const limitNames=['maxBufferSize','maxStorageBufferBindingSize','maxStorageBuffersPerShaderStage','maxSampledTexturesPerShaderStage','maxColorAttachments','maxColorAttachmentBytesPerSample','maxTextureDimension2D','maxBindGroups'];
    this.report.deviceLimits=Object.fromEntries(limitNames.map(name=>[name,this.device.limits[name]]));
    this.report.requestedDeviceLimits={maxColorAttachmentBytesPerSample:attachmentBytes};
    this.device.addEventListener('uncapturederror',e=>{this.report.errors.push(e.error.message);this.dead=true;this.report.status='failed';});
    this.device.lost.then(info=>{if(!this.disposed){this.dead=true;this.preparation.close();this.report.status='device-lost';this.report.errors.push(info.message);}});
    this.context=this.canvas.getContext('webgpu');this.format=navigator.gpu.getPreferredCanvasFormat();
    // The forward-fragment and generated-bloom fixtures are not used by this Host.
    const names=['forward-vertex','hdr-fragment','web-tone','web-present-vertex','web-present-fragment'];
    this.artifacts={};this.report.shaders=names.map(name=>({name,status:'pending',errors:[]}));
    const artifacts=await this.preparation.stage('host-shaders',()=>this.preparation.map(names,async(name,index)=>{
      const entry=this.report.shaders[index];
      try{
        const [code,manifest]=await Promise.all([this.fetch('shaders/'+name+'.wgsl'),this.fetch('shaders/'+name+'.manifest.json',true)]);
        const module=await this.preparation.module(code,name);entry.status='ready';return {module,manifest};
      }catch(error){entry.status='failed';entry.errors=error.compilationErrors||[String(error.message||error)];throw error;}
    },'host-shaders'));
    names.forEach((name,index)=>{this.artifacts[name]=artifacts[index];});
    const vertex=this.artifacts['forward-vertex'];
    const attributes=vertex.manifest.vertexAttributes;
    const mesh=[],instance=[];
    for(const attr of attributes){
      const name=attr.name.replace(/_[0-9]+$/,'');let offset;
      if(name==='position')offset=0;else if(name==='normal')offset=12;else if(name==='uv')offset=24;
      else if(/^m[0-3]$/.test(name))offset=Number(name[1])*16;
      else if(/^n[0-2]$/.test(name))offset=64+Number(name[1])*16;
      else if(name==='color')offset=112;else if(name==='material')offset=128;else if(name==='objectId')offset=144;
      else throw new Error('Unsupported vertex field: '+attr.name);
      const item={shaderLocation:attr.location,offset,format:attr.format};
      (['position','normal','uv'].includes(name)?mesh:instance).push(item);
    }
    if(mesh.length!==3||instance.length!==10)throw new Error('Forward vertex ABI mismatch.');
    this.forwardVertex={module:vertex.module,entryPoint:vertex.manifest.entryPoint,buffers:[{arrayStride:32,attributes:mesh},{arrayStride:160,stepMode:'instance',attributes:instance}]};
    let forwardLayout='auto';
    this.device.pushErrorScope('validation');
    try{
    if(this.depthSampling){
      this.sharedFrameLayout=this.preparation.groupLayout({entries:[{binding:0,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{type:'uniform',minBindingSize:208}},{binding:1,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:'float'}},{binding:2,visibility:GPUShaderStage.FRAGMENT,sampler:{type:'filtering'}}]});
      this.sharedMaterialLayout=this.preparation.groupLayout({entries:[{binding:0,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:'float'}},{binding:1,visibility:GPUShaderStage.FRAGMENT,sampler:{type:'filtering'}}]});
      forwardLayout=this.preparation.pipelineLayout({bindGroupLayouts:[this.sharedFrameLayout,this.sharedMaterialLayout]});
    }
    const descriptors=[
      ['render',{label:'engine-forward-hdr',layout:forwardLayout,vertex:this.forwardVertex,fragment:{module:this.artifacts['hdr-fragment'].module,entryPoint:'fragmentHdrMain',targets:[{format:'rgba16float'},{format:'r32uint'}]},primitive:{topology:'triangle-list'},depthStencil:{format:'depth24plus',depthWriteEnabled:true,depthCompare:'less'}}],
      ['compute',{label:'engine-tone',layout:'auto',compute:{module:this.artifacts['web-tone'].module,entryPoint:'toneMain'}}],
      ['render',{label:'engine-present',layout:'auto',vertex:{module:this.artifacts['web-present-vertex'].module,entryPoint:'presentVertex'},fragment:{module:this.artifacts['web-present-fragment'].module,entryPoint:'presentFragment',targets:[{format:this.format}]},primitive:{topology:'triangle-list'}}]
    ];
    [this.forward,this.tone,this.present]=await this.preparation.stage('host-pipelines',()=>this.preparation.map(descriptors,([kind,descriptor])=>this.preparation.pipeline(kind,descriptor),'host-pipelines'));
    }finally{const error=await this.device.popErrorScope();if(error)throw error;}
    if(this.disposed)throw new Error('WEBGPU_PREPARATION_STOPPED');
    this.uniform=this.buffer('frame-uniform',new Float32Array(52),GPUBufferUsage.UNIFORM);
    this.instances=this.buffer('frame-instances',new Float32Array(32*40),GPUBufferUsage.VERTEX);
    this.texture=this.own(this.device.createTexture({label:'white-base',size:[1,1],format:'rgba8unorm',usage:GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_DST}),false,4);this.device.queue.writeTexture({texture:this.texture},new Uint8Array([255,255,255,255]),{bytesPerRow:4},[1,1]);
    this.shadow=this.own(this.device.createTexture({label:'disabled-shadow',size:[1,1],format:'rgba8unorm',usage:GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_DST}),false,4);this.device.queue.writeTexture({texture:this.shadow},new Uint8Array([255,255,255,255]),{bytesPerRow:4},[1,1]);
    this.sampler=this.device.createSampler({minFilter:'nearest',magFilter:'nearest'});
    this.frameGroup=this.device.createBindGroup({layout:this.forward.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:this.uniform}},{binding:1,resource:this.shadow.createView()},{binding:2,resource:this.sampler}]});
    this.materialSamplerActive=!!this.depthSampling||this.artifacts['hdr-fragment'].manifest.bindings.some(b=>b.group===1&&b.binding===1&&b.kind==='sampler');
    this.materialGroup=this.device.createBindGroup({layout:this.forward.getBindGroupLayout(1),entries:[{binding:0,resource:this.texture.createView()},...(this.materialSamplerActive?[{binding:1,resource:this.sampler}]:[])]});
    const meshes=await this.fetch('meshes.json',true);this.meshes=meshes.map(m=>({name:m.name,bounds:meshPositionBounds(m.vertices),vertex:this.buffer(m.name+'-vertices',new Float32Array(m.vertices),GPUBufferUsage.VERTEX),index:this.buffer(m.name+'-indices',new Uint32Array(m.indices),GPUBufferUsage.INDEX),count:m.indices.length}));
    this.report.frames=0;this.report.normalPixelReadbacks=0;this.report.resizeCount=0;this.resize();
  }
  async fetch(url,json=false){const response=await fetch(new URL(url,document.baseURI));if(!response.ok)throw new Error(`${url}: HTTP ${response.status}`);return json?response.json():response.text();}
  resize(){
    const size=this.options.renderSize;
    if(size&&(!Array.isArray(size)||size.length!==2||size.some(x=>!Number.isInteger(x)||x<1||x>this.device.limits.maxTextureDimension2D)))throw new Error('WEBGPU_RENDER_SIZE');
    const width=size?.[0]??Math.max(1,Math.min(this.device.limits.maxTextureDimension2D,Math.round(this.canvas.clientWidth*devicePixelRatio)));
    const height=size?.[1]??Math.max(1,Math.min(this.device.limits.maxTextureDimension2D,Math.round(this.canvas.clientHeight*devicePixelRatio)));
    if(width===this.width&&height===this.height)return;
    for(const resource of this.sizeOwned){resource.destroy();this.owned.delete(resource);this.resourceBytes.delete(resource);}this.sizeOwned.clear();
    this.width=width;this.height=height;this.canvas.width=width;this.canvas.height=height;this.context.configure({device:this.device,format:this.format,alphaMode:'opaque'});
    const texture=(label,format,usage)=>this.own(this.device.createTexture({label,size:[width,height],format,usage}),true,width*height*({rgba16float:8,r32uint:4,depth24plus:4,rgba8unorm:4}[format]));
    this.hdr=texture('hdr','rgba16float',GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING);
    this.ids=texture('object-id','r32uint',GPUTextureUsage.RENDER_ATTACHMENT|(this.depthSampling?GPUTextureUsage.TEXTURE_BINDING:0)|(this.options.reuseLayerRaster===true?GPUTextureUsage.COPY_SRC:0));
    this.depth=texture('depth','depth24plus',GPUTextureUsage.RENDER_ATTACHMENT|(this.depthSampling?GPUTextureUsage.TEXTURE_BINDING:0));
    this.ldr=texture('tone-output','rgba8unorm',GPUTextureUsage.STORAGE_BINDING|GPUTextureUsage.TEXTURE_BINDING);
    this.toneGroup=this.device.createBindGroup({layout:this.tone.getBindGroupLayout(2),entries:[{binding:0,resource:this.hdr.createView()},{binding:1,resource:this.ldr.createView()}]});
    this.presentGroup=this.device.createBindGroup({layout:this.present.getBindGroupLayout(2),entries:[{binding:2,resource:this.ldr.createView()}]});
    this.report.resizeCount++;this.report.size=[width,height];
  }
  draw(frame,timing=null){
    if(this.dead||this.disposed)return;this.resize();
    const count=frame[0];if(!Number.isInteger(count)||count<0||count>32)throw new Error('Instance packet bounds.');
    this.device.queue.writeBuffer(this.instances,0,frame.subarray(4,4+count*40));
    const u=new Float32Array(52),eye=[8,7,10],target=[0,1,0];
    u.set(viewProjection(eye,target,this.width/this.height),0);u.set([1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1],16);
    u.set([...eye,1],32);u.set([0,0,1,0],36);const light=normalize([5,9,4]);u.set([...light,2],40);u.set([1,1,1,.08],44);u.set([0,1,0,.001],48);this.device.queue.writeBuffer(this.uniform,0,u);
    const cullingFrame={instances:Array.from({length:count},(_,i)=>({objectId:i+1,meshId:this.meshes[i===1?1:0].name,values:Array.from(frame.subarray(4+i*40,4+(i+1)*40))}))};
    const culling=new FrustumCullingFrame(cullingFrame,this.meshes,[],this.options.frustumCulling),view=culling.view('camera',u.subarray(0,16));
    const encoder=this.device.createCommandEncoder({label:'engine-frame'});
    const timestamps=index=>timing?{querySet:timing.query,beginningOfPassWriteIndex:index,endOfPassWriteIndex:index+1}:undefined;
    const pass=encoder.beginRenderPass({timestampWrites:timestamps(0),colorAttachments:[{view:this.hdr.createView(),loadOp:'clear',storeOp:'store',clearValue:[.055,.095,.14,1]},{view:this.ids.createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,0]}],depthStencilAttachment:{view:this.depth.createView(),depthLoadOp:'clear',depthStoreOp:'store',depthClearValue:1}});
    pass.setPipeline(this.forward);pass.setBindGroup(0,this.frameGroup);pass.setBindGroup(1,this.materialGroup);
    for(let i=0;i<count;i++){const m=this.meshes[i===1?1:0];if(!culling.submit(view,cullingFrame.instances[i],m))continue;pass.setVertexBuffer(0,m.vertex);pass.setVertexBuffer(1,this.instances,i*160,160);pass.setIndexBuffer(m.index,'uint32');pass.drawIndexed(m.count,1);}
    pass.end();const compute=encoder.beginComputePass({timestampWrites:timestamps(2)});compute.setPipeline(this.tone);compute.setBindGroup(2,this.toneGroup);compute.dispatchWorkgroups(Math.ceil(this.width/8),Math.ceil(this.height/8));compute.end();
    const present=encoder.beginRenderPass({timestampWrites:timestamps(4),colorAttachments:[{view:this.context.getCurrentTexture().createView(),loadOp:'clear',storeOp:'store',clearValue:[0,0,0,1]}]});present.setPipeline(this.present);present.setBindGroup(2,this.presentGroup);present.draw(3);present.end();
    if(timing){encoder.resolveQuerySet(timing.query,0,6,timing.resolve,0);encoder.copyBufferToBuffer(timing.resolve,0,timing.read,0,48);}
    this.device.queue.submit([encoder.finish()]);this.report.frames++;this.report.frustumCulling={...culling.inspect(),frames:this.report.frames};
  }
  async measure(frame){
    if(!this.timestampAvailable){this.report.gpuTiming={supported:false};return;}
    const timing={query:this.device.createQuerySet({type:'timestamp',count:6}),resolve:this.own(this.device.createBuffer({size:48,usage:GPUBufferUsage.QUERY_RESOLVE|GPUBufferUsage.COPY_SRC}),false,48),read:this.own(this.device.createBuffer({size:48,usage:GPUBufferUsage.MAP_READ|GPUBufferUsage.COPY_DST}),false,48)};
    const samples=[];try{for(let i=0;i<70;i++){this.draw(frame,timing);await timing.read.mapAsync(GPUMapMode.READ);const t=new BigUint64Array(timing.read.getMappedRange());const ms=[Number(t[1]-t[0])/1e6,Number(t[3]-t[2])/1e6,Number(t[5]-t[4])/1e6];timing.read.unmap();if(i>=10)samples.push(ms);}
      const stats=values=>{const sorted=values.toSorted((a,b)=>a-b);return{median:sorted[Math.floor(sorted.length/2)],p95:sorted[Math.ceil(sorted.length*.95)-1]};};
      this.report.gpuTiming={supported:true,unit:'ms',warmup:10,frames:samples.length,forward:stats(samples.map(x=>x[0])),tone:stats(samples.map(x=>x[1])),present:stats(samples.map(x=>x[2])),stageSum:stats(samples.map(x=>x.reduce((a,b)=>a+b,0))),samples,scope:'GPU pass timestamps; queue gaps, map latency and compositor excluded'};
    }finally{timing.query.destroy();for(const resource of [timing.resolve,timing.read]){resource.destroy();this.owned.delete(resource);this.resourceBytes.delete(resource);}this.memory();}
  }
  async dispose(){if(this.disposed)return;this.disposed=true;this.preparation?.close();try{await this.initializing?.catch(()=>{});await this.preparation?.drain();await this.device?.queue.onSubmittedWorkDone();}finally{for(const resource of this.owned)resource.destroy();this.report.destroyedResources=this.owned.size;this.owned.clear();this.resourceBytes.clear();this.sizeOwned.clear();this.memory();this.context?.unconfigure();this.device?.destroy();this.report.resourcesAfterDispose=0;}}
}
function normalize(a){const l=Math.hypot(...a);return a.map(x=>x/l);}
function dot(a,b){return a.reduce((s,x,i)=>s+x*b[i],0);}
function cross(a,b){return[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];}
function viewProjection(eye,target,aspect){
 const z=normalize(eye.map((x,i)=>x-target[i])),x=normalize(cross([0,1,0],z)),y=cross(z,x);
 const view=[x[0],y[0],z[0],0,x[1],y[1],z[1],0,x[2],y[2],z[2],0,-dot(x,eye),-dot(y,eye),-dot(z,eye),1];
 const f=1/Math.tan(Math.PI/8),near=.1,far=100,p=[f/aspect,0,0,0,0,f,0,0,0,0,far/(near-far),-1,0,0,near*far/(near-far),0],out=new Float32Array(16);
 for(let r=0;r<4;r++)for(let c=0;c<4;c++)for(let k=0;k<4;k++)out[r*4+c]+=view[r*4+k]*p[k*4+c];return out;
}
