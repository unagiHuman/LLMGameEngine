const contactWorker=()=>new Worker(new URL('./skin-worker.js',import.meta.url),{type:'module'});

// Engine.Js exposes Worker on the page. Start the two siblings there and
// transfer the returned ports to the game worker in its startup message.
export function skinPeers() {
  const peers=[], helpers=[];
  function stop(){
    for(const helper of helpers.splice(0)) helper.terminate();
    for(const peer of peers.splice(0)) peer.close();
  }
  if(typeof Worker==='function' && typeof MessageChannel==='function' && typeof SharedArrayBuffer!=='undefined'){
    try {
      for(let lane=0;lane<2;lane++){
        const helper=contactWorker();
        helpers.push(helper);
        helper.onerror=helper.onmessageerror=stop;
        const {port1,port2}=new MessageChannel();
        peers.push(port1);
        helper.postMessage({peer:port2},[port2]);
      }
    } catch {stop();}
  }
  return {peers,stop};
}

// Two real workers plus one local slice. A complete, ordered set of answers
// is published to C# only if all three lanes finish successfully.
export function skinPool(bytes, stats, peers) {
  const workers=peers ? peers.slice() : [];
  stats.skinJobs=stats.skinQueries=stats.skinFallbacks=stats.skinTimeouts=stats.skinHits=0;
  stats.skinWorkers=0;
  stats.skinIndexed=0;
  function stop(){
    for(const w of workers.splice(0)) peers ? w.close() : w.terminate();
    stats.skinWorkers=0;
  }
  if((peers ? workers.length!==2 : typeof Worker==='undefined') ||
     typeof SharedArrayBuffer==='undefined'||!bytes) return stop();
  function failed(){
    if(workers.length){stats.skinWorkerError=true;stop();}
  }
  try {
    const memory=new WebAssembly.Memory({initial:128,maximum:128,shared:true});
    const shared=new Uint8Array(memory.buffer), flags=new Int32Array(memory.buffer);
    const module=new WebAssembly.Module(bytes);
    const local=new WebAssembly.Instance(module,{env:{memory}}).exports;
    local.__stack_pointer.value=3*65536;
    for(let lane=0;lane<2;lane++){
      const w=peers ? workers[lane] : contactWorker();
      if(peers) w.addEventListener('close',failed);
      else {workers.push(w);w.onerror=failed;}
      w.onmessageerror=failed;
      w.postMessage({lane,module,memory});
    }
    const ready=()=>{
      if(workers.length!==2) return false;
      const a=Atomics.load(flags,0), b=Atomics.load(flags,16);
      if(a===-2||b===-2){stats.skinWorkerError=true;stop();return false;}
      // 0 also means a previous timed-out query is still using this arena.
      if(!a||!b)return false;
      stats.skinWorkers=2;
      return true;
    };
    function search(heap,n,f,m,q,cap,pos,prior,rest,sheets,planes,start,index,ids,out){
      const fallback=()=>{stats.skinFallbacks++;return -1;};
      try {
        if(!ready())return fallback();
        let offset=4*65536;
        const reserve=size=>{const at=offset;offset+=size;return at;};
        const inputs=[[pos,n*12],[prior,n*12],[rest,n*12],[sheets,n*4],[planes,f*72],
                      [start,65537*4],[index,m*4],[ids,q*4]];
        const pointers=inputs.map(([,length])=>reserve(length));
        // For short jobs, or when memory is tight, the original ordered
        // grid costs less than constructing another broad phase.
        const bytes=q>=1536 && local.skin_prepare ? local.skin_grid_bytes(f,m) : 0;
        const indexed=bytes>0 && offset+bytes+3*(4*(65536+f)+cap*20)<=shared.length;
        const grid=indexed?reserve(bytes):0;
        const slices=[0,1,2].map(i=>[...pointers,Math.floor(q*i/3),Math.floor(q*(i+1)/3),
                                     reserve(4*(indexed?65536+f:f)),reserve(cap*20),cap,grid]);
        if(offset>shared.length)return fallback();
        for(let i=0;i<inputs.length;i++){
          const [src,size]=inputs[i];
          shared.set(heap.subarray(src,src+size),pointers[i]);
        }
        if(indexed)local.skin_prepare(grid,pointers[4],pointers[5],pointers[6],f);
        for(const slice of slices) shared.fill(0,slice[10],slice[10]+4*(indexed?65536:f));
        for(let lane=0;lane<2;lane++){
          Atomics.store(flags,lane*16,0);
          workers[lane].postMessage(slices[lane]);
        }
        const own=local.skin_contacts(...slices[2]);
        const until=performance.now()+12;
        const counts=[];
        for(let lane=0;lane<2;lane++){
          const slot=lane*16;
          // A delayed notify from the preceding query can wake this wait.
          // Only the current mailbox value publishes a completed slice.
          let result;
          while((result=Atomics.load(flags,slot))===0){
            const left=until-performance.now();
            if(left<=0 || Atomics.wait(flags,slot,0,left)==='timed-out'){
              stats.skinTimeouts++;return fallback();
            }
          }
          counts.push(result-1);
        }
        counts.push(own);
        const total=counts[0]+counts[1]+counts[2];
        if(counts.some(x=>x<0)||total>cap)return fallback();
        for(let i=0;i<3;i++){
          const at=slices[i][11], len=counts[i]*20;
          heap.set(shared.subarray(at,at+len),out);
          out+=len;
        }
        stats.skinJobs++;
        if(indexed)stats.skinIndexed++;
        stats.skinQueries+=q;
        stats.skinHits+=total;
        return total;
      } catch {stats.skinWorkerError=true;stop();return fallback();}
    }
    return {ready,search,stop};
  } catch {stats.skinWorkerError=true;stop();}
}

