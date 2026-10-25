// Small client-owned WebGPU presentation adapter for the Host example. Scene/render-authoring
// publication protocols remain independent; this is not a replacement for their render executor.
export class HostLabRenderer {
  async initialize(canvas){
    if(!navigator.gpu)throw new Error('WebGPU unavailable');this.canvas=canvas;
    const adapter=await navigator.gpu.requestAdapter();if(!adapter)throw new Error('WebGPU adapter unavailable');
    this.device=await adapter.requestDevice();this.errors=[];this.device.addEventListener('uncapturederror',e=>this.errors.push(e.error.message));
    this.device.lost.then(info=>{if(!this.dead)this.errors.push('device-lost: '+info.message);});
    const d=this.device;this.context=canvas.getContext('webgpu');this.format=navigator.gpu.getPreferredCanvasFormat();this.context.configure({device:d,format:this.format,alphaMode:'opaque'});
    const shader=d.createShaderModule({code:`
struct U { vp:mat4x4f, sun:vec4f, params:vec4f };@group(0) @binding(0) var<uniform> u:U;
struct V { @builtin(position) position:vec4f,@location(0) world:vec3f,@location(1) normal:vec3f,@location(2) @interpolate(flat) id:u32 };
@vertex fn vs(@location(0) p:vec3f,@location(1) n:vec3f,@location(2) object:f32)->V{
 var world=p;let id=u32(object);if(id==1u){world.x+=u.params.x;world.y+=min(u.params.y,1.0)*0.12;}
 var v:V;v.position=u.vp*vec4f(world,1);v.world=world;v.normal=n;v.id=id;return v;
}
@fragment fn fs(v:V)->@location(0) vec4f{
 let colors=array<vec3f,4>(vec3f(.16,.23,.28),vec3f(.13,.77,.53),vec3f(.96,.53,.20),vec3f(.35,.56,.96));
 var color=colors[min(v.id,3u)];if(v.id==0u){let grid=select(1.0,.72,(i32(floor(v.world.x))+i32(floor(v.world.z)))%2==0);color*=grid;}
 let diffuse=max(0.0,dot(normalize(v.normal),normalize(u.sun.xyz)));
 let linear=color*(.32+.68*diffuse);return vec4f(pow(linear,vec3f(1.0/2.2)),1);
}`});
    const info=await shader.getCompilationInfo();if(info.messages.some(x=>x.type==='error'))throw new Error(info.messages.map(x=>x.message).join('\n'));
    this.pipeline=d.createRenderPipeline({layout:'auto',vertex:{module:shader,entryPoint:'vs',buffers:[{arrayStride:28,attributes:[{shaderLocation:0,offset:0,format:'float32x3'},{shaderLocation:1,offset:12,format:'float32x3'},{shaderLocation:2,offset:24,format:'float32'}]}]},fragment:{module:shader,entryPoint:'fs',targets:[{format:this.format}]},primitive:{topology:'triangle-list'},depthStencil:{format:'depth24plus',depthWriteEnabled:true,depthCompare:'less'}});
    const vertices=[];
    const tri=(a,b,c,n,id)=>{for(const p of [a,b,c])vertices.push(...p,...n,id);};
    const box=(center,size,id)=>{
      for(let axis=0;axis<3;axis++)for(const side of [-1,1]){const a=(axis+1)%3,b=(axis+2)%3,n=[0,0,0];n[axis]=side;
        const corners=[[-1,-1],[1,-1],[1,1],[-1,1]].map(([x,y])=>{const p=center.slice();p[axis]+=side*size[axis]/2;p[a]+=x*size[a]/2;p[b]+=y*size[b]/2;return p;});tri(corners[0],corners[1],corners[2],n,id);tri(corners[0],corners[2],corners[3],n,id);}
    };
    box([0,-.2,0],[28,.4,28],0);box([-3,1,0],[2,2,2],1);
    const round=(center,radius,stem,id)=>{const point=(row,col)=>{const phi=Math.PI*row/16,theta=2*Math.PI*col/32,n=[Math.sin(phi)*Math.cos(theta),Math.cos(phi),Math.sin(phi)*Math.sin(theta)];return {n,p:n.map((x,i)=>center[i]+x*radius+(i===1?(row<8?stem:-stem):0))};};
      for(let row=0;row<16;row++)for(let col=0;col<32;col++){const p=[point(row,col),point(row+1,col),point(row+1,col+1),point(row,col+1)];for(const indices of [[0,1,2],[0,2,3]])for(const i of indices)vertices.push(...p[i].p,...p[i].n,id);}};
    round([0,1.25,0],1.25,0,2);round([3,1.8,0],.8,1,3);
    const data=new Float32Array(vertices);this.count=data.length/7;this.vertex=d.createBuffer({size:data.byteLength,usage:GPUBufferUsage.VERTEX|GPUBufferUsage.COPY_DST});d.queue.writeBuffer(this.vertex,0,data);
    this.uniform=d.createBuffer({size:96,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});this.group=d.createBindGroup({layout:this.pipeline.getBindGroupLayout(0),entries:[{binding:0,resource:{buffer:this.uniform}}]});this.frames=0;this.readbacks=0;
  }
  draw(state){
    if(this.dead)throw new Error('GPU_DISPOSED');const {width,height}=this.canvas;if(!width||!height)return;
    if(this.width!==width||this.height!==height){this.depth?.destroy();this.depth=this.device.createTexture({size:[width,height],format:'depth24plus',usage:GPUTextureUsage.RENDER_ATTACHMENT});this.width=width;this.height=height;}
    const eye=state.eye,yaw=state.yaw,pitch=state.pitch,forward=[Math.sin(yaw)*Math.cos(pitch),Math.sin(pitch),-Math.cos(yaw)*Math.cos(pitch)];
    const z=forward.map(x=>-x),normalize=a=>{const l=Math.hypot(...a);return a.map(x=>x/l);},x=normalize([z[2],0,-z[0]]),y=[z[1]*x[2]-z[2]*x[1],z[2]*x[0]-z[0]*x[2],z[0]*x[1]-z[1]*x[0]],dot=(a,b)=>a.reduce((s,v,i)=>s+v*b[i],0);
    const view=[x[0],y[0],z[0],0,x[1],y[1],z[1],0,x[2],y[2],z[2],0,-dot(x,eye),-dot(y,eye),-dot(z,eye),1];
    const f=1/Math.tan(Math.PI/6),near=.1,far=200,projection=[f/(width/height),0,0,0,0,f,0,0,0,0,far/(near-far),-1,0,0,near*far/(near-far),0];
    const vp=Array(16).fill(0);for(let col=0;col<4;col++)for(let row=0;row<4;row++)for(let i=0;i<4;i++)vp[col*4+row]+=projection[i*4+row]*view[col*4+i];
    const uniform=new Float32Array([...vp,-.5,1,.6,0,state.positionRaw/4294967296,Math.min(state.shots,1),0,0]);this.device.queue.writeBuffer(this.uniform,0,uniform);
    const encoder=this.device.createCommandEncoder(),pass=encoder.beginRenderPass({colorAttachments:[{view:this.context.getCurrentTexture().createView(),clearValue:{r:.045,g:.075,b:.12,a:1},loadOp:'clear',storeOp:'store'}],depthStencilAttachment:{view:this.depth.createView(),depthClearValue:1,depthLoadOp:'clear',depthStoreOp:'discard'}});
    pass.setPipeline(this.pipeline);pass.setBindGroup(0,this.group);pass.setVertexBuffer(0,this.vertex);pass.draw(this.count);pass.end();this.device.queue.submit([encoder.finish()]);this.frames++;
    if(this.errors.length)throw new Error(this.errors.join(';'));
  }
  async capture(){await this.device.queue.onSubmittedWorkDone();return this.canvas.toDataURL('image/png');}
  async dispose(){if(this.dead)return;this.dead=true;try{await this.device?.queue.onSubmittedWorkDone();}finally{this.depth?.destroy();this.vertex?.destroy();this.uniform?.destroy();this.context?.unconfigure();this.device?.destroy();}}
}
