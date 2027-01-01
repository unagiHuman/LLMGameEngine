import {thermalPeer} from './thermal.js';
import {skinPeers} from './skin-pool.js';

// Pose tracking, both eyes and the pointer overlay stay on the XR thread.
export async function asyncPage(port,stats,wasmBinary,kernel,hz) {
  const group=skinPeers(), thermal=thermalPeer();
  let events=[],recycle,firstInput,time,frame;
  let interactiveUntil=-Infinity,hand,queuedCut,lastHand=0,lastKnife=0;
  const worker=new Worker(new URL('./simulation.js',import.meta.url),{type:'module',name:'wild-simulation'});
  let pending,deferred,spare;
  // The bridge already copies the four integer fields of each draw into
  // the transform packet. Decode those fields once on the receiving side.
  const items=[];
  function unpack(frame){
    if(!frame.packed)return;
    const raw=frame.transforms, a=new Int32Array(raw.buffer,raw.byteOffset,raw.length);
    for(let i=0,k=0;k<a.length;k+=20,i++){
      const x=items[i]??={worldOffset:k+4};
      x.slot=a[k];x.material=a[k+1];x.count=a[k+2];x.shadow=!!a[k+3];
    }
    items.length=a.length/20;
    frame.items=items;
  }
  // Keep dynamic uploads in the native renderer's in-frame command buffer.
  // Don't return ownership until the upload data has been copied there.
  const isMesh=op=>op==='mesh'||op==='freeMesh'||op==='adoptMesh';
  function flushMeshes(){
    if(!deferred)return;
    for(const c of deferred.commands)if(isMesh(c[0]))port[c[0]](c[1],c[2]);
    if(recycle)spare=recycle;
    recycle=deferred.recycle??spare;
    if(recycle===spare)spare=undefined;
    deferred=undefined;
  }
  function commit(reply,id,now){
    port.beginSnapshot(id);
    const defer=port.deferMeshes===true && stats.commits>0;
    for(const c of reply.commands){
      if(defer && isMesh(c[0]))continue;
      const [op,...args]=c;
      port[op](...args);
    }
    if(reply.frame){unpack(reply.frame);port.draw(reply.frame);}
    if(defer)deferred=reply;
    else recycle=reply.recycle;
    Object.assign(stats,reply.stats);
    stats.commits=(stats.commits||0)+1;
    if(reply.firstInput!=null && now!=null) {
      stats.inputLagMs=Math.max(0,now-reply.firstInput);
      stats.lagMaxMs=Math.max(stats.lagMaxMs||0,stats.inputLagMs);
      stats.inputBatches=(stats.inputBatches||0)+1;
    }
  }
  const sim=EngineXR.createSimulation(worker,{hz,direct:true,apply(reply,id,sampled,now){
    const bytes=reply.stats.sent-stats.sent;
    if (stats.commits && bytes>6*1024*1024 && !reply.stats.xrGrip?.[0] && !stats.xrGrip?.[0]) {
      const staged=port.stageCut(reply.commands,bytes);
      if(staged) {
        // Keep displaying the complete old frame until all new buffers are
        // ready. The recycle arena stays owned by this thread until commit.
        pending={reply,id};
        stats.stagedCuts=(stats.stagedCuts||0)+1;
        stats.stagedBytes=(stats.stagedBytes||0)+staged;
        return;
      }
    }
    commit(reply,id,now);
  }});
  try {
    await sim.start({wasmBinary,kernel,peers:group.peers,heat:thermal.peer,gpuHair:port.gpuHair===true,colorOnly:port.colorOnly===true},
      [wasmBinary.buffer,kernel,...group.peers,...(thermal.peer?[thermal.peer]:[])]);
  } catch(e) { group.stop();thermal.stop();throw e; }
  stats.idleHz=hz;
  function push(op,...args) {
    firstInput??=time;
    // Keep all button transitions. Collapse only consecutive intermediate
    // positions of the same held pointer under backpressure.
    const last=events.at(-1);
    if(op==='pointer' && args[1]===0) {
      if(last?.[0]==='pointer' && last[1]===args[0] && last[2]===0)events.pop();
    }
    // Keep gesture and camera transitions responsive, then return to idle rate.
    interactiveUntil=(time??0)+800;
    events.push([op,...args]);
  }
  return {
    hand(sample){
      hand=sample;
      // A crossing is an event. Keep it until accepted, even if the player
      // lets go while the simulation is still processing the previous pose.
      if(sample?.[0]<0&&sample[13]===1&&(lastHand!==sample[0]||lastKnife!==1))
        queuedCut??=sample;
    },
    pointer(...args){push('pointer',...args);},
    key(...args){
      if(args[0]===1&&args[1])queuedCut=undefined;
      push('key',...args);
    },
    wheel(...args){push('wheel',...args);},
    command(...args){push('command',...args);},
    flushMeshes,
    begin(displayTime){
      flushMeshes();
      time=displayTime;
      stats.inputLagMs=0;
      if(pending){
        commit(pending.reply,pending.id,time);
        pending=undefined;
      }
      frame=sim.begin(time);
      stats.ageMs=frame.ageMs;
      if(!frame.fresh)stats.reused=(stats.reused||0)+1;
      // Half a simulation tick of visual smoothing, with no extra lag for the cursor.
      stats.blend=Math.min(1,0.5+frame.phase);

    },
    step(){
      // Pose and local deformation run at display rate. Only deliberate
      // transitions bypass the 36 Hz cadence of the authoritative skin.
      const packet=queuedCut??hand;
      const id=packet?.[0]||0,knife=packet?.[13]||0;
      const edge=id!==lastHand||knife!==lastKnife;
      if(pending||!frame.ready||(!edge&&!frame.due&&(id||time>interactiveUntil)))return;
      if(sim.submit({events,firstInput,recycle,hand:packet},recycle?[recycle]:[])){
        queuedCut=undefined;
        lastHand=id;lastKnife=knife;
        events=[]; firstInput=undefined;
        recycle=spare;spare=undefined;
      }
    },
    stop(){
      // Complete ownership transfer even on an exit between staged frames.
      if(pending){commit(pending.reply,pending.id,time);pending=undefined;}
      flushMeshes();
      sim.stop();group.stop();thermal.stop();
    }
  };
}
