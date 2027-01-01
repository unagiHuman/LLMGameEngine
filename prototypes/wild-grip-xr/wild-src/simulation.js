// Own the entire Wasm heap on one worker. No GL calls, eye poses or renderer
// objects cross this boundary. A reply is an ordered delta from the last one.
import createMeat from './wild-module.js';
import {MeatPage} from './bridge.js';
import {WebGL2Renderer as Geometry} from './draw.js';
import {host} from './native.js';
import {thermalClient} from './thermal.js';
import {skinPool} from './skin-pool.js';

import {MeshDeltas} from './mesh-delta.js';

import {HairBatches} from './hair-batches.js';
const batches=new HairBatches();
const deltas=new MeshDeltas();
const stats={ticks:0};
let streaming=false;
let page, commands, buffers, frame, scratch, cursor;
function copy(data,spans) {
  // Never transfer Wasm heap views. Recycle the previous upload arena only
  // after both eyes have consumed it and the game has returned ownership.
  if (!data) return;
  let length=data.length;
  if(spans){
    length=0;
    for(let i=0;i<spans.length;i+=2)length+=spans[i+1]-spans[i];
    stats.savedHair=(stats.savedHair||0)+(data.length-length)*4;
  }
  const bytes=length*data.BYTES_PER_ELEMENT;
  if (!scratch || cursor+bytes>scratch.byteLength) {
    scratch=new ArrayBuffer(Math.max(streaming ? 4*1024*1024 : 1024*1024, bytes));
    buffers.push(scratch);
    if(streaming) stats.arenaCount=(stats.arenaCount||0)+1;
    cursor=0;
  }
  const target=new data.constructor(scratch,cursor,length);
  if(spans){
    for(let i=0,k=0;i<spans.length;i+=2){
      target.set(data.subarray(spans[i],spans[i+1]),k);
      k+=spans[i+1]-spans[i];
    }
  }else target.set(data);
  if(streaming)stats.copied=(stats.copied||0)+bytes;
  cursor+=bytes;
  return target;
}
const radii=new Map();
const sink={
  program(...args){commands.push(['program',...args]);},
  material(...args){commands.push(['material',...args]);},
  texture(slot,w,h,rgba,...options){commands.push(['texture',slot,w,h,copy(rgba),...options]);},
  text(...args){commands.push(['text',...args]);},
  freeTexture(slot){commands.push(['freeTexture',slot]);},
  freeMesh(slot){batches.free(slot);radii.delete(slot);deltas.free(slot);commands.push(['freeMesh',slot]);},
  mesh(slot,upload){
    if(upload.density){
      if(!batches.parts.has(slot))sink.freeMesh(slot);
      batches.update(slot,upload);
      return;
    }
    batches.free(slot);
    sink.emitMesh(slot,upload);
  },
  emitMesh(slot,{vertices,indices,colors,tinted,density,poseSpans}){
    if(!vertices&&colors){
      stats.recolors=(stats.recolors||0)+1;
      stats.reusedVertexBytes=(stats.reusedVertexBytes||0)+colors.byteLength*2;
    }
    if(density){
      stats.hairUpdates=(stats.hairUpdates||0)+1;
      stats.hairBytes=(stats.hairBytes||0)+vertices.byteLength+(colors?.byteLength||0);
    }
    let box, radius;
    if (density) {
      if (colors) radii.set(slot,Geometry.hairReach(colors));
      radius=radii.get(slot);
      if (radius!==undefined) box=Geometry.hairBounds(vertices,radius);
    } else {
      radii.delete(slot);
      if (vertices) box=Geometry.meshBounds(vertices);
    }
    const delta=deltas.encode(slot,{vertices,indices,colors,tinted,density},copy);
    if(delta){
      const saved=indices.byteLength+colors.byteLength-(delta.indices?.byteLength||0)-(delta.colors?.byteLength||0);
      stats.savedStreams=(stats.savedStreams||0)+saved;
      stats.patches=(stats.patches||0)+1;
    }
    const streams=delta||{indices:copy(indices),colors:copy(colors)};
    commands.push(['mesh',slot,{vertices:copy(vertices,poseSpans),poseSpans,...streams,tinted,density,box,radius}]);
  },
  draw(data){
    batches.draw(data,sink.emitMesh,sink.freeMesh);
    frame=data;delete frame.items;frame.packed=true;
    return true;
  }
};

let channel;
self.onmessage=({data:{id,value,port}})=>{
  if(id===0 && port) {
    channel=port;
    channel.onmessage=self.onmessage;
  }
  const output=id===0?self:(channel??self);
  try {
    const start=performance.now();
    commands=[]; frame=null; cursor=0;
    streaming=id!==0;
    scratch=value.recycle;
    buffers=scratch?[scratch]:[];
    if(id===0) {
      sink.gpuHair=value.gpuHair;
      sink.colorOnly=value.colorOnly;
      page=host(new MeatPage(null,sink),stats);
      page.xrPreparedDraw=true;
      page.thermal=thermalClient(value.heat,stats);
      page.skinPool=skinPool(value.kernel,stats,value.peers);
      createMeat({arguments:[],wasmBinary:value.wasmBinary,page});
    } else {
      for(const [op,...args] of value.events) {
        if(op==='command'){
          if(page.command(...args))stats.actions=(stats.actions||0)+1;
        }else if(op==='pointer'||op==='wheel'||op==='key')page[op](...args);
        else throw Error('Unknown game input '+op);
      }
    }
    page.xrHand=value.hand;
    page.step();
    const physicsMs=performance.now()-start;
    // Keep the large initial texture uploads out of the steady-state pool.
    const recycle=id===0?null:buffers.find(b=>b.byteLength>=1024*1024 && b.byteLength<=8388608);
    output.postMessage({id,value:{commands,frame,recycle,stats:{...stats,...page.xrMetrics,xrGrip:page.xrGrip,solver:page.solverStats,physicsMs,sent:page.sent},
      firstInput:value.firstInput}},buffers);
    frame=commands=buffers=scratch=null;
  }catch(e){output.postMessage({id,error:e.stack||String(e)});}
};
