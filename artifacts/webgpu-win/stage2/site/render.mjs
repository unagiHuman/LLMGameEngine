// The flock faces +Z. Local vertices and the bridge matrix use the same basis.
const shader = `
struct View { scale: vec4f }
@group(0) @binding(0) var<uniform> view: View;
struct Output {
  @builtin(position) clip: vec4f,
  @location(0) color: vec3f,
}
@vertex fn vs(@location(0) pos: vec3f, @location(1) normal: vec3f,
              @location(2) x: vec4f, @location(3) y: vec4f,
              @location(4) z: vec4f, @location(5) t: vec4f) -> Output {
  let basis = mat3x3f(x.xyz, y.xyz, z.xyz);
  let p = basis * pos + t.xyz;
  let eye = normalize(vec3f(0.42, 0.24, 1.0));
  let right = normalize(cross(vec3f(0, 1, 0), eye));
  let up = cross(eye, right);
  let d = dot(eye, p) * view.scale.z;
  var o: Output;
  o.clip = vec4f(dot(right,p) * view.scale.x, dot(up,p) * view.scale.y, 0.5 - d, 1);
  let light = max(dot(basis * normal, normalize(vec3f(-0.4, 0.8, 0.5))), 0.0);
  let tint = mix(vec3f(0.19,0.64,1), vec3f(0.42,1,0.83), 0.5 + 0.5 * z.y);
  o.color = tint * (0.54 + 0.46 * light) * (0.84 + d);
  return o;
}
@fragment fn fs(i: Output) -> @location(0) vec4f { return vec4f(i.color,1); }`;

function cone() {
  const vertices = [], indices = [];
  const radius = .072, length = .32, sides = 6;
  for (let i=0; i<sides; i++) {
    const angle = 2*Math.PI*i/sides;
    const a = Math.cos(angle), b = Math.sin(angle), h = Math.hypot(length,radius);
    const rim = [a*radius,b*radius,-.11];
    vertices.push(...rim, a*length/h,b*length/h,radius/h, ...rim, 0,0,-1);
    const j = 2*i, k = 2*((i+1)%sides);
    indices.push(j,k,2*sides, k+1,j+1,2*sides+1);
  }
  vertices.push(0,0,.21, 0,0,1, 0,0,-.11, 0,0,-1);
  return [new Float32Array(vertices),new Uint16Array(indices)];
}

export async function renderer(device, canvas, count, side, timed) {
  const context = canvas.getContext('webgpu');
  const format = navigator.gpu.getPreferredCanvasFormat();
  context.configure({device, format, alphaMode:'opaque'});
  const module = device.createShaderModule({code:shader});
  const pipeline = await device.createRenderPipelineAsync({
    layout:'auto',
    vertex:{module,entryPoint:'vs',buffers:[
      {arrayStride:24,attributes:[0,1].map(i => ({shaderLocation:i,offset:i*12,format:'float32x3'}))},
      {arrayStride:64,stepMode:'instance',attributes:[0,1,2,3].map(i =>
        ({shaderLocation:i+2,offset:i*16,format:'float32x4'}))}
    ]},
    fragment:{module,entryPoint:'fs',targets:[{format}]},
    primitive:{topology:'triangle-list'},
    depthStencil:{format:'depth24plus',depthWriteEnabled:true,depthCompare:'less'}
  });
  const B = GPUBufferUsage;
  function upload(data, usage) {
    const buffer = device.createBuffer({size:data.byteLength,usage:usage|B.COPY_DST});
    device.queue.writeBuffer(buffer,0,data);
    return buffer;
  }
  const [mesh,indices] = cone();
  const vertices = upload(mesh,B.VERTEX), index = upload(indices,B.INDEX);
  const instances = device.createBuffer({size:64*count,usage:B.VERTEX|B.COPY_DST});
  const view = device.createBuffer({size:16,usage:B.UNIFORM|B.COPY_DST});
  const group = device.createBindGroup({layout:pipeline.getBindGroupLayout(0),
    entries:[{binding:0,resource:{buffer:view}}]});
  let depth, querySet, resolve, read;
  if (timed) {
    querySet = device.createQuerySet({type:'timestamp',count:2});
    resolve = device.createBuffer({size:16,usage:B.QUERY_RESOLVE|B.COPY_SRC});
    read = device.createBuffer({size:16,usage:B.COPY_DST|B.MAP_READ});
  }
  return async function draw(heap,ptr,measure) {
    const max = device.limits.maxTextureDimension2D;
    const pixels = v => Math.max(1,Math.min(max,Math.round(v*devicePixelRatio)));
    const w = pixels(canvas.clientWidth), h = pixels(canvas.clientHeight);
    if (!depth || w!==canvas.width || h!==canvas.height) {
      canvas.width=w; canvas.height=h;
      depth?.destroy();
      depth=device.createTexture({size:[w,h],format:'depth24plus',usage:GPUTextureUsage.RENDER_ATTACHMENT});
      const radius = .5*Math.sqrt(3)*side + 1.6;
      device.queue.writeBuffer(view,0,new Float32Array([Math.min(1,h/w)/radius,
        Math.min(1,w/h)/radius,.45/radius,0]));
    }
    if (ptr<=0 || ptr%4 || ptr+64*count>heap.byteLength) throw Error('行列の範囲外');
    device.queue.writeBuffer(instances,0,heap,ptr/4,16*count);
    const encoder = device.createCommandEncoder();
    const timing = timed && measure;
    const pass = encoder.beginRenderPass({
      colorAttachments:[{view:context.getCurrentTexture().createView(),loadOp:'clear',storeOp:'store',
        clearValue:[.043,.102,.165,1]}],
      depthStencilAttachment:{view:depth.createView(),depthClearValue:1,depthLoadOp:'clear',depthStoreOp:'discard'},
      timestampWrites:timing ? {querySet,beginningOfPassWriteIndex:0,endOfPassWriteIndex:1} : undefined
    });
    pass.setPipeline(pipeline);
    pass.setBindGroup(0,group);
    pass.setVertexBuffer(0,vertices);
    pass.setVertexBuffer(1,instances);
    pass.setIndexBuffer(index,'uint16');
    pass.drawIndexed(indices.length,count);
    pass.end();
    if (timing) {
      encoder.resolveQuerySet(querySet,0,2,resolve,0);
      encoder.copyBufferToBuffer(resolve,0,read,0,16);
    }
    device.queue.submit([encoder.finish()]);
    if (!timing) return null;
    await read.mapAsync(GPUMapMode.READ);
    const [begin,end] = new BigUint64Array(read.getMappedRange());
    read.unmap();
    if (end<begin) throw Error('GPU 時刻の逆転');
    return Number(end-begin)/1e6;
  };
}
