import {WebGpuForwardHost} from './engine/webgpu-forward-host.mjs';
export class HostLabRenderer {
  constructor(module){this.module=module;this.report={};this.frames=0;this.readbacks=0;this.errors=[];}
  text(name,...args){const pointer=this.module[name](...args);if(!pointer)throw new Error(this.module.UTF8ToString(this.module._host_error()));return JSON.parse(this.module.UTF8ToString(pointer));}
  async initialize(canvas){this.canvas=canvas;this.renderer=new WebGpuForwardHost(canvas,this.report,{reuseLayerRaster:true});await this.renderer.initialize();await this.renderer.applyScene(this.text('_host_scene'));this.errors=this.report.errors;}
  draw(){this.renderer.drawFrame(this.text('_host_scene_frame',Math.max(1,this.canvas.width),Math.max(1,this.canvas.height)));this.frames=this.report.frames;}
  // Explicit diagnostic only. The existing COPY_SRC option enables reading the R32Uint identity plane.
  async inspectObjectIds(){
    const r=this.renderer,width=r.width,height=r.height,row=Math.ceil(width*4/256)*256,size=row*height;
    const buffer=r.own(r.device.createBuffer({label:'diagnostic-scene-ids',size,usage:GPUBufferUsage.COPY_DST|GPUBufferUsage.MAP_READ}),false,size);
    try{
      const encoder=r.device.createCommandEncoder();encoder.copyTextureToBuffer({texture:r.ids},{buffer,bytesPerRow:row},[width,height]);r.device.queue.submit([encoder.finish()]);await buffer.mapAsync(GPUMapMode.READ);
      const pixels=new Uint32Array(buffer.getMappedRange()),counts={};for(let y=0;y<height;y++)for(let x=0;x<width;x++){const id=pixels[y*row/4+x];counts[id]=(counts[id]??0)+1;}
      this.report.diagnosticIdReadbacks=(this.report.diagnosticIdReadbacks??0)+1;return counts;
    }finally{if(buffer.mapState==='mapped')buffer.unmap();buffer.destroy();r.owned.delete(buffer);r.resourceBytes.delete(buffer);r.memory();}
  }
  async capture(){await this.renderer.device.queue.onSubmittedWorkDone();return this.canvas.toDataURL('image/png');}
  async dispose(){await this.renderer?.dispose();this.dead=true;}
}
