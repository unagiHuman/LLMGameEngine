// CPU-only doubles. No browser, network, shader compilation or GPU execution.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import createBoids from './site/Boids.js';
const expected=JSON.parse(readFileSync(new URL('./site/hashes.json',import.meta.url)));
const elements = new Map();
globalThis.document={
  getElementById(id) {
    if (!elements.has(id)) elements.set(id,{});
    return elements.get(id);
  },
  querySelectorAll:()=>[],
  querySelector:()=>({clientWidth:900,clientHeight:540,getContext:()=>({
    configure(){},getCurrentTexture:()=>({createView(){}})
  })})
};
globalThis.window={createBoids};
globalThis.location={search:'?count=1024&verify'};
globalThis.devicePixelRatio=1;
globalThis.requestAnimationFrame=fn=>setImmediate(fn);
globalThis.GPUBufferUsage={VERTEX:1,INDEX:2,COPY_DST:4,UNIFORM:8,COPY_SRC:16,QUERY_RESOLVE:32,MAP_READ:64};
globalThis.GPUTextureUsage={RENDER_ATTACHMENT:1};
globalThis.GPUMapMode={READ:1};

const print=console.log;
for (const mode of ['timed','unsupported','validation','mismatch']) {
  const timed=mode==='timed';
  let draws=0, uploads=0, queries=0;
  const queue={
    writeBuffer(buffer,offset,source,start,size){
      if (buffer.size===64*1024) {
        assert.ok(source instanceof Float32Array);
        assert.equal(size,16*1024);
        assert.equal(source[start+15],1);
        uploads++;
      }
    },
    submit(){}, onSubmittedWorkDone(){}
  };
  const device={
    queue,limits:{maxTextureDimension2D:8192},lost:new Promise(()=>{}),
    addEventListener(){},pushErrorScope(){},
    popErrorScope:()=>mode==='validation'?{message:'模擬検証エラー'}:null,
    createShaderModule(){},
    createRenderPipelineAsync:()=>({getBindGroupLayout(){}}),
    createBuffer:spec=>({...spec,mapAsync(){},unmap(){},
      getMappedRange:()=>new BigUint64Array([0n,500000n]).buffer}),
    createBindGroup(){},createTexture:()=>({createView(){}}),createQuerySet:()=>({}),
    createCommandEncoder:()=>({
      beginRenderPass(desc) {
        assert.equal(!!desc.timestampWrites,timed && draws>=97);
        return {setPipeline(){},setBindGroup(){},setVertexBuffer(){},setIndexBuffer(){},
          drawIndexed(n,count){assert.equal(n,36);assert.equal(count,1024);draws++;},end(){}};
      },
      resolveQuerySet(){queries++;},copyBufferToBuffer(){},finish(){}
    })
  };
  navigator.gpu={
    requestAdapter:()=>({features:new Set(timed?['timestamp-query']:[]),requestDevice:()=>device}),
    getPreferredCanvasFormat:()=> 'bgra8unorm'
  };
  globalThis.fetch=async url=>{
    assert.equal(url,'./hashes.json');
    return {ok:true,json:()=>mode==='mismatch'?{1024:'0'.repeat(64)}:expected};
  };
  const {promise,resolve}=Promise.withResolvers();
  console.log=(tag,json)=>{assert.equal(tag,'BOIDS_WEBGPU_VERIFY');resolve(JSON.parse(json));};
  await import('./site/page.mjs?'+mode);
  const result=await promise;
  console.log=print;
  assert.equal(result.status, ['validation','mismatch'].includes(mode)?'failed':'verified');
  assert.equal(result.tick,448);
  assert.equal(result.frames,60);
  assert.equal(result.hashMatch,mode!=='mismatch');
  assert.equal(result.validationErrors.length,mode==='validation'?1:0);
  assert.equal(uploads,157);
  assert.equal(draws,157);
  assert.equal(queries,timed?60:0);
  if (timed) {
    assert.equal(result.gpuMs.samples.length,60);
    assert.equal(result.gpuMs.median,.5);
  } else {
    assert.equal(result.gpuMs,null);
    assert.ok(result.gpuReason);
  }
  print('模擬描画の結果を確認',mode,result.status);
}
