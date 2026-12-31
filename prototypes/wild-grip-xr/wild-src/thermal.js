// The game and the heat solver are siblings. No callbacks on the XR thread
// are needed to progress a job. If there is no worker the game uses Inside.
export function thermalPeer() {
  let worker, peer;
  function stop(){ peer?.close(); worker?.terminate(); peer=worker=undefined; }
  if(typeof Worker==='function' && typeof MessageChannel==='function' && typeof SharedArrayBuffer!=='undefined'){
    try{
      worker=new Worker(new URL('./heat-worker.js',import.meta.url),{type:'module',name:'wild-heat'});
      worker.onerror=worker.onmessageerror=stop;
      const {port1,port2}=new MessageChannel();
      peer=port1;
      worker.postMessage({peer:port2},[port2]);
    }catch{stop();}
  }
  return {peer,stop};
}

// A single in-flight job. Never wait for a result or reuse its buffer until
// publication. A cut, synchronous flush, worker error or missed deadline
// simply leaves the old CPU solver in charge for that substep.
export function thermalClient(peer,stats){
  let arena, control, cached=0, ticket=0, size=0, disabled=!peer;
  stats.heatSubmits=stats.heatGraphs=0;
  function ready(){return !disabled && (!control||Atomics.load(control,0)!==0);}
  function begin(heap,graph,n,sy,sz,fine,ids,mask,props,input){
    if(!ready())return 0;
    try{
      const changed=graph!==cached||n!==size;
      const bytes=4+16*n;
      if(!arena||arena.byteLength<bytes){
        arena=new SharedArrayBuffer(bytes);
        control=new Int32Array(arena,0,1);
      }
      const params={graph,n,sy,sz,fine,arena};
      if(changed){
        // Copy topology once. Only temperatures and time scales change on
        // the intervening steps. No managed array is ever transferred.
        params.ids=heap.slice(ids,ids+4*n);
        params.mask=heap.slice(mask,mask+n);
        params.props=heap.slice(props,props+8*n);
        stats.heatGraphs++;
      }
      new Uint8Array(arena,4,8*n).set(heap.subarray(input,input+8*n));
      Atomics.store(control,0,0);
      peer.postMessage(params);
      cached=graph;size=n;stats.heatSubmits++;
      return ++ticket;
    }catch{disabled=true;stats.heatWorkerError=true;return 0;}
  }
  function finish(heap,id,n,address){
    if(!control||id!==ticket||n!==size)return 0;
    const state=Atomics.load(control,0);
    if(state!==1){
      if(state<0){cached=0;stats.heatWorkerError=true;}
      return 0;
    }
    heap.set(new Uint8Array(arena,4+8*n,8*n),address);
    return 1;
  }
  return {ready,begin,finish};
}
