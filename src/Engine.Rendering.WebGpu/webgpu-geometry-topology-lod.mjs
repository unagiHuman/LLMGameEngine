// engine-topology-kernel-v1 {"schemaVersion":1,"recipe":"engine-topology-construct-wasm-v1","cSha256":"6929e7b028813b7dec8c542d8cbe0d73c58ba642d98b0f082905923d275ea2f7","headerSha256":"e77193a6c4ca8de47ab6ea9c7d6001002b0dbd0f1dd4f737443e4f4108d53689","wasmSha256":"8ca9ba48caa9ceb49d74ec4987dfef179182058e130ae46c0079e86466e231f2","wasmBytes":8527,"emscriptenVersion":"3.1.56","compilerSha256":"e4f681e89cdc7829a7d025f12f102e8de62c898df993e54a83053ca8eff21428","linkerSha256":"cafb70608243101ead75719d5c15b39d100bfcbb33d51347e65a3b8e5a64ae65","compileFlags":["--target=wasm32-unknown-unknown","-O3","-nostdlib","-ffreestanding","-fno-builtin","-c"],"linkFlags":["--no-entry","--import-memory","--export-memory","--export=engine_topology","--export=engine_topology_compare","--export=engine_topology_sort","--export=__heap_base","--initial-memory=131072","--max-memory=16777216","-z","stack-size=65536","--stack-first"]}
// Target-owned CPU topology only. Author data and shader APIs are unchanged.
// referencePositions is immutable: validate/copy/sign once per identity and grid/stride.
// This diagnostic word signature is not cryptographic proof.
const fail=detail=>new Error('WEBGPU_GEOMETRY_TOPOLOGY_LOD: '+detail);
const finite=x=>typeof x==='number'&&Number.isFinite(x)&&Number.isFinite(Math.fround(x));
const owners=new WeakMap(),packets=new WeakMap(),referenceCache=new WeakMap(),epsilon=1e-10,maxCandidates=16,maxBoundaryCandidates=64;
function equal(a,b){if(a.length!==b.length)return false;for(let i=0;i<a.length;i++)if(a[i]!==b[i])return false;return true;}
function outside(bounds,cameras){
  if(!cameras.length)return false;
  for(const c of cameras){let squared=0;for(let k=0;k<3;k++){const d=Math.max(bounds[k]-c.position[k],0,c.position[k]-bounds[k+3]);squared+=d*d;}
    if(squared<=c.radius*c.radius*(1+Number.EPSILON*16))return false;}
  return true;
}
function prepareReference(input,width,height,stride){
  let records=referenceCache.get(input);if(!records){records=new Map();referenceCache.set(input,records);}
  const key=width+'x'+height+'/'+stride;if(records.has(key))return records.get(key);
  if(!input.every(finite))throw fail('reference or cameras');
  const references=new Float32Array(input),words=new Uint32Array(references.buffer);let signature=2166136261;
  for(const word of words)signature=Math.imul(signature^word,16777619);
  const cw=width-1,ch=height-1,n=cw*ch,cellBounds=new Float32Array(n*6);
  for(let y=0;y<ch;y++)for(let x=0;x<cw;x++){
    const cell=y*cw+x,ids=[y*width+x,(y+1)*width+x,y*width+x+1,(y+1)*width+x+1];
    for(let c=0;c<3;c++){let lo=Infinity,hi=-Infinity;for(const id of ids){const v=references[id*4+c];lo=Math.min(lo,v);hi=Math.max(hi,v);}cellBounds[cell*6+c]=lo;cellBounds[cell*6+c+3]=hi;}
  }
  const nodes=[],roots=[];
  function add(x,y,w,h,step){
    const id=nodes.length,bounds=[Infinity,Infinity,Infinity,-Infinity,-Infinity,-Infinity],node={x,y,width:w,height:h,step,bounds,children:[]};nodes.push(node);
    for(let yy=y;yy<y+h;yy++)for(let xx=x;xx<x+w;xx++)for(let c=0;c<3;c++){bounds[c]=Math.min(bounds[c],cellBounds[(yy*cw+xx)*6+c]);bounds[c+3]=Math.max(bounds[c+3],cellBounds[(yy*cw+xx)*6+c+3]);}
    if(step>1){if(w===1||h===1){for(let yy=y;yy<y+h;yy++)for(let xx=x;xx<x+w;xx++)node.children.push(add(xx,yy,1,1,1));}
      else{const next=step/2;for(let yy=y;yy<y+h;yy+=next)for(let xx=x;xx<x+w;xx+=next)node.children.push(add(xx,yy,Math.min(next,x+w-xx),Math.min(next,y+h-yy),next));}}
    return id;
  }
  for(let y=0;y<ch;y+=stride)for(let x=0;x<cw;x+=stride)roots.push(add(x,y,Math.min(stride,cw-x),Math.min(stride,ch-y),stride));
  const record={width,height,stride,cellBounds,nodes,roots,plans:[],scratch:{raw:new Uint8Array(n),horizontal:new Uint8Array(n),protectedCells:new Uint32Array(n),
    prefix:new Uint32Array(width*height),leaves:new Uint32Array(nodes.length)},signature:'f32-words-fnv1a32-v1:'+(signature>>>0).toString(16).padStart(8,'0')};
  records.set(key,record);return record;
}
function classify(record,cameras,enabled){
  const {width,height,cellBounds,nodes,roots,scratch}=record,cw=width-1,ch=height-1,n=cw*ch,{raw,horizontal,protectedCells,prefix}=scratch;
  raw.fill(0);protectedCells.fill(0);prefix.fill(0);
  if(enabled){
    for(let cell=0;cell<n;cell++){
      let safe=cameras.length>0;
      for(const camera of cameras){let squared=0;for(let c=0;c<3;c++){const d=Math.max(cellBounds[cell*6+c]-camera.position[c],0,camera.position[c]-cellBounds[cell*6+c+3]);squared+=d*d;}
        if(squared<=camera.radius*camera.radius*(1+Number.EPSILON*16)){safe=false;break;}}
      if(!safe)raw[cell]=1;
    }
    // Exact separable 3x3 Boolean dilation; keeps the same one-cell halo.
    for(let y=0;y<ch;y++)for(let x=0;x<cw;x++){const i=y*cw+x;horizontal[i]=raw[i]|(x?raw[i-1]:0)|(x+1<cw?raw[i+1]:0);}
    for(let y=0;y<ch;y++)for(let x=0;x<cw;x++){const i=y*cw+x;protectedCells[i]=horizontal[i]|(y?horizontal[i-cw]:0)|(y+1<ch?horizontal[i+cw]:0);}
  }
  let protectedCount=0;
  for(let y=0;y<ch;y++){let row=0;for(let x=0;x<cw;x++){row+=protectedCells[y*cw+x];protectedCount+=protectedCells[y*cw+x];prefix[(y+1)*(cw+1)+x+1]=prefix[y*(cw+1)+x+1]+row;}}
  const forceFine=!enabled||!cameras.length;let leafCount=0;
  const visit=id=>{
    const p=nodes[id];if(p.step===1){scratch.leaves[leafCount++]=id;return;}
    const x0=p.x,y0=p.y,x1=x0+p.width,y1=y0+p.height,pitch=cw+1;
    const protectedPatch=prefix[y1*pitch+x1]-prefix[y0*pitch+x1]-prefix[y1*pitch+x0]+prefix[y0*pitch+x0];
    if(!forceFine&&p.width>1&&p.height>1&&!protectedPatch&&outside(p.bounds,cameras)){scratch.leaves[leafCount++]=id;return;}
    for(const child of p.children)visit(child);
  };
  for(const id of roots)visit(id);
  return {leaves:scratch.leaves.subarray(0,leafCount),protectedCells,protectedCount};
}
function snapshotClassification(value){return {leaves:value.leaves.slice(),protectedCells:value.protectedCells.slice(),protectedCount:value.protectedCount};}
function edgePoints(target,from,to,adjacent,axis,patchOwners,cw,ch){
  let count=0;target[count++]=from;
  if(adjacent>=0&&adjacent<(axis===0?ch:cw)){
    let previous=axis===0?patchOwners[adjacent*cw+from]:patchOwners[from*cw+adjacent];
    for(let v=from+1;v<to;v++){const current=axis===0?patchOwners[adjacent*cw+v]:patchOwners[v*cw+adjacent];if(current!==previous)target[count++]=v;previous=current;}
  }
  target[count++]=to;return count;
}
function boundaryRing(target,edge,q,width,patchOwners,cw,ch){
  const x0=q.x,y0=q.y,x1=x0+q.width,y1=y0+q.height;let length=0,count;
  count=edgePoints(edge,y0,y1,x0-1,1,patchOwners,cw,ch);for(let k=0;k<count;k++)target[length++]=edge[k]*width+x0;
  count=edgePoints(edge,x0,x1,y1,0,patchOwners,cw,ch);for(let k=1;k<count;k++)target[length++]=y1*width+edge[k];
  count=edgePoints(edge,y0,y1,x1,1,patchOwners,cw,ch);for(let k=count-2;k>=0;k--)target[length++]=edge[k]*width+x1;
  count=edgePoints(edge,x0,x1,y0-1,0,patchOwners,cw,ch);for(let k=count-2;k>0;k--)target[length++]=y0*width+edge[k];
  if(length>16)throw fail('patch triangle capacity');return length;
}
function patchDiagnostics(record,leaves,starts,inverse){
  let value=null;
  return ()=>{if(value)return value;const {width,height,nodes}=record,cw=width-1,ch=height-1,list=[],patchOwners=new Uint32Array(cw*ch),edge=new Uint32Array(8),boundary=new Uint32Array(16);
    // Reconstruct diagnostic-only boundaries from immutable leaf IDs. No lazy
    // diagnostic captures the mutable construction workspace or current camera.
    for(let i=0;i<leaves.length;i++){const p=nodes[leaves[i]];for(let y=p.y;y<p.y+p.height;y++)for(let x=p.x;x<p.x+p.width;x++)patchOwners[y*cw+x]=i;}
    for(let i=0;i<leaves.length;i++){
      const q=nodes[leaves[i]],x=q.x,y=q.y,x1=x+q.width,y1=y+q.height,a=y*width+x,b=y1*width+x,c=y*width+x1,d=y1*width+x1,
        ring=q.step===1?Object.freeze([a,b,d,c]):Object.freeze(Array.from(boundary.subarray(0,boundaryRing(boundary,edge,q,width,patchOwners,cw,ch)))),ids=Array.from({length:starts[i+1]-starts[i]},(_,k)=>inverse[starts[i]+k]).sort((a,b)=>a-b);
      list.push(Object.freeze({id:i,x,y,width:q.width,height:q.height,step:q.step,firstTriangle:ids[0],
        centerSourceId:q.step===1||ring.length===4?null:Math.floor((y+y1)/2)*width+Math.floor((x+x1)/2),boundarySourceIds:ring,
        triangleCount:ids.length,triangleIds:Object.freeze(ids),contiguousTriangles:ids.every((id,k)=>id===ids[0]+k)}));
    }return value=Object.freeze(list);
  };
}
function planWrapper(record,base,classification,enabled){
  const counts=Object.freeze({...base.counts,protectedCellCount:classification.protectedCount});
  // Preserve public enumerable order, types and shared identity. Upload/lookup
  // packets use private canonical words; public diagnostic copies are lazy.
  const plan={width:base.width,height:base.height,stride:base.stride};
  for(const key of ['activeSourceIds','indices','sourceTriangles','cellOffsets','cellTriangleIds','cellFine'])Object.defineProperty(plan,key,{enumerable:true,get:()=>base[key]});
  Object.defineProperty(plan,'patches',{enumerable:true,get:base.patchDiagnostics});
  Object.assign(plan,{counts,referenceWordSignature:base.referenceWordSignature,enabled,protectedCells:classification.protectedCells});Object.freeze(plan);owners.set(plan,base.owned);
  const entry={leaves:classification.leaves,protectedCells:classification.protectedCells,enabled,plan,base};
  record.plans.unshift(entry);if(record.plans.length>4)record.plans.pop();return plan;
}
function constructionScratch(record){
  if(record.constructionScratch)return record.constructionScratch;
  const vertices=record.width*record.height,cells=(record.width-1)*(record.height-1);
  // Private, lazy, fixed-capacity workspace: 98*cells + 5*vertices + 108 bytes,
  // at most 3,539,052 bytes under the existing grid/index caps. No returned plan,
  // packet or lazy diagnostic captures these arrays. The reference-cache WeakMap
  // owns this workspace; retiring the owner's reference releases it for GC.
  return record.constructionScratch={patchOwners:new Uint32Array(cells),storage:new Uint32Array(cells*6),activeMask:new Uint8Array(vertices),
    boundsStorage:new Uint16Array(cells*8),fineOrder:new Int32Array(cells*2),firstCells:new Uint32Array(cells*2),bucketCounts:new Uint8Array(cells),
    bucketOffsets:new Uint32Array(cells+1),order:new Uint32Array(cells*2),bucketCursor:new Uint32Array(cells+1),orderedBounds:new Uint16Array(cells*8),
    dense:new Int32Array(vertices),candidateCounts:new Uint8Array(cells),cursor:new Uint32Array(cells+1),edge:new Uint32Array(8),boundary:new Uint32Array(16)};
}
function constructJs(record,classification){
  const {width,height,stride,nodes}=record,{leaves,protectedCells}=classification,cw=width-1,ch=height-1,n=cw*ch,
    {patchOwners,storage,activeMask,boundsStorage,fineOrder,firstCells,bucketCounts,bucketOffsets,order,bucketCursor,orderedBounds,dense,candidateCounts,cursor,edge,boundary}=constructionScratch(record);
  activeMask.fill(0);fineOrder.fill(-1);bucketCounts.fill(0);candidateCounts.fill(0);dense.fill(-1);
  leaves.forEach((id,i)=>{const p=nodes[id];for(let y=p.y;y<p.y+p.height;y++)for(let x=p.x;x<p.x+p.width;x++)patchOwners[y*cw+x]=i;});
  const patchStarts=new Uint32Array(leaves.length+1),fineTriangles=new Int32Array(n*2).fill(-1);let length=0;
  const emit=(a,b,c)=>{
    if(b<a&&b<c){const old=a;a=b;b=c;c=old;}else if(c<a&&c<b){const old=a;a=c;c=b;b=old;}
    const t=length/3,ax=a%width,ay=Math.floor(a/width),bx=b%width,by=Math.floor(b/width),cx=c%width,cy=Math.floor(c/width);
    if((bx-ax)*(cy-ay)-(by-ay)*(cx-ax)>=0)throw fail('generated triangle');
    storage[length++]=a;storage[length++]=b;storage[length++]=c;activeMask[a]=activeMask[b]=activeMask[c]=1;
    boundsStorage[t*4]=Math.min(ax,bx,cx);boundsStorage[t*4+1]=Math.min(ay,by,cy);boundsStorage[t*4+2]=Math.max(ax,bx,cx);boundsStorage[t*4+3]=Math.max(ay,by,cy);
    if(b===a+width&&c===a+1)fineTriangles[(ay*cw+ax)*2]=t;
    if(ax>0&&b===a+width-1&&c===b+1)fineTriangles[(ay*cw+ax-1)*2+1]=t;
  };
  for(let i=0;i<leaves.length;i++){
    const q=nodes[leaves[i]],x0=q.x,y0=q.y,x1=x0+q.width,y1=y0+q.height,a=y0*width+x0,b=y1*width+x0,c=y0*width+x1,d=y1*width+x1;
    patchStarts[i]=length/3;
    if(q.step===1){emit(a,b,c);emit(c,b,d);}
    else{
      const count=boundaryRing(boundary,edge,q,width,patchOwners,cw,ch);
      if(count===4){emit(a,b,c);emit(c,b,d);}
      else{const center=Math.floor((y0+y1)/2)*width+Math.floor((x0+x1)/2);for(let k=0;k<count;k++)emit(center,boundary[k],boundary[(k+1)%count]);}
    }
  }
  patchStarts[leaves.length]=length/3;
  const triangleCount=length/3;if(triangleCount>n*2)throw fail('triangle capacity');
  // Restore the original fine-cell row/triangle order before assigning CSR IDs.
  // Coarse faces use their first positive-area covered cell, then canonical IDs.
  // Bounded per-cell buckets avoid a global O(triangleCount log triangleCount) sort.
  for(let i=0;i<fineTriangles.length;i++)if(fineTriangles[i]>=0)fineOrder[fineTriangles[i]]=i;
  const intersectsCell=(t,x,y)=>{
    for(let edge=0;edge<3;edge++){
      const a=storage[t*3+edge],b=storage[t*3+(edge+1)%3],ax=a%width,ay=Math.floor(a/width),ex=b%width-ax,ey=Math.floor(b/width)-ay;
      // For negative winding, a separating triangle edge has no square point
      // strictly inside. Integer arithmetic also excludes zero-area contacts.
      if(ex*(y-ay)-ey*(x-ax)+Math.min(0,ex)+Math.min(0,-ey)>=0)return false;
    }return true;
  };
  for(let t=0;t<triangleCount;t++){
    let cell=fineOrder[t]>=0?Math.floor(fineOrder[t]/2):-1;
    if(cell<0)search:for(let y=boundsStorage[t*4+1];y<boundsStorage[t*4+3];y++)for(let x=boundsStorage[t*4];x<boundsStorage[t*4+2];x++)if(intersectsCell(t,x,y)){cell=y*cw+x;break search;}
    if(cell<0||++bucketCounts[cell]>maxCandidates)throw fail('primitive ordering coverage');firstCells[t]=cell;
  }
  bucketOffsets[0]=0;for(let cell=0;cell<n;cell++)bucketOffsets[cell+1]=bucketOffsets[cell]+bucketCounts[cell];
  bucketCursor.set(bucketOffsets);
  for(let t=0;t<triangleCount;t++)order[bucketCursor[firstCells[t]]++]=t;
  const compare=(a,b)=>{
    const priorityA=fineOrder[a]>=0?fineOrder[a]%2:2,priorityB=fineOrder[b]>=0?fineOrder[b]%2:2;
    if(priorityA!==priorityB)return priorityA-priorityB;
    for(let k=0;k<3;k++)if(storage[a*3+k]!==storage[b*3+k])return storage[a*3+k]-storage[b*3+k];return a-b;
  };
  for(let cell=0;cell<n;cell++)if(bucketCounts[cell]>1){
    const first=bucketOffsets[cell],a=order[first],b=order[first+1];
    if(bucketCounts[cell]===2&&fineOrder[a]>=0&&fineOrder[b]>=0){if(fineOrder[a]>fineOrder[b]){order[first]=b;order[first+1]=a;}}
    else order.subarray(first,bucketOffsets[cell+1]).sort(compare);
  }
  const sourceTriangles=new Uint32Array(length),inverse=new Uint32Array(triangleCount);
  for(let t=0;t<triangleCount;t++){
    const old=order[t],fromTriangle=old*3,toTriangle=t*3,fromBounds=old*4,toBounds=t*4;inverse[old]=t;
    sourceTriangles[toTriangle]=storage[fromTriangle];sourceTriangles[toTriangle+1]=storage[fromTriangle+1];sourceTriangles[toTriangle+2]=storage[fromTriangle+2];
    orderedBounds[toBounds]=boundsStorage[fromBounds];orderedBounds[toBounds+1]=boundsStorage[fromBounds+1];
    orderedBounds[toBounds+2]=boundsStorage[fromBounds+2];orderedBounds[toBounds+3]=boundsStorage[fromBounds+3];
  }
  for(let i=0;i<triangleCount*4;i++)boundsStorage[i]=orderedBounds[i];
  for(let i=0;i<fineTriangles.length;i++)if(fineTriangles[i]>=0)fineTriangles[i]=inverse[fineTriangles[i]];
  let activeCount=0;for(const present of activeMask)activeCount+=present;
  const activeSourceIds=new Uint32Array(activeCount);let next=0;
  for(let id=0;id<activeMask.length;id++)if(activeMask[id]){activeSourceIds[next]=id;dense[id]=next++;}
  const indices=new Uint32Array(length);for(let i=0;i<length;i++)indices[i]=dense[sourceTriangles[i]];
  for(let t=0;t<triangleCount;t++)for(let y=boundsStorage[t*4+1];y<boundsStorage[t*4+3];y++)for(let x=boundsStorage[t*4];x<boundsStorage[t*4+2];x++)if(++candidateCounts[y*cw+x]>maxCandidates)throw fail('cell triangle capacity');
  const cellFine=new Uint32Array(n),cellOffsets=new Uint32Array(n+1);let candidatePeak=0,fineCount=0;
  for(let cell=0;cell<n;cell++){
    cellFine[cell]=Number(fineTriangles[cell*2]>=0&&fineTriangles[cell*2+1]>=0);fineCount+=cellFine[cell];
    if(protectedCells[cell]&&!cellFine[cell])throw fail('protected fine topology');
    if(!candidateCounts[cell])throw fail('cell triangle capacity');candidatePeak=Math.max(candidatePeak,candidateCounts[cell]);cellOffsets[cell+1]=cellOffsets[cell]+candidateCounts[cell];
  }
  const cellTriangleIds=new Uint32Array(cellOffsets[n]);cursor.set(cellOffsets);
  for(let t=0;t<triangleCount;t++)for(let y=boundsStorage[t*4+1];y<boundsStorage[t*4+3];y++)for(let x=boundsStorage[t*4];x<boundsStorage[t*4+2];x++)cellTriangleIds[cursor[y*cw+x]++]=t;
  const counts=Object.freeze({vertexCount:activeCount,triangleCount,indexCount:length,originalVertexCount:width*height,originalTriangleCount:n*2,originalIndexCount:n*6,
    cellCount:n,patchCount:leaves.length,candidatePeak,protectedCellCount:classification.protectedCount,fineCellCount:fineCount});
  const owned={width,height,activeSourceIds,indices,sourceTriangles,cellOffsets,cellTriangleIds,cellFine,fineTriangles,counts,payload:null};
  const base={width,height,stride},publicCopies=Object.create(null);
  for(const key of ['activeSourceIds','indices','sourceTriangles','cellOffsets','cellTriangleIds','cellFine'])Object.defineProperty(base,key,{enumerable:true,get:()=>publicCopies[key]??(publicCopies[key]=owned[key].slice())});
  return Object.assign(base,{patchDiagnostics:patchDiagnostics(record,leaves,patchStarts,inverse),counts,referenceWordSignature:record.signature,owned});
}
// Private full integer construction kernel. Init-unavailable fallback preserves
// baseline JS; C status/traps are runtime failures and never select fallback.
let topologyKernelModule;const topologyArenas=new WeakMap();
function topologyCompiledModule(){
  if(topologyKernelModule!==undefined)return topologyKernelModule;
  try{topologyKernelModule=typeof WebAssembly==='object'&&typeof WebAssembly.Module==='function'&&typeof atob==='function'?new WebAssembly.Module(Uint8Array.from(atob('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LwEAIgBPDQAgGiABQQJ0QQF0aiInLwEAIgcgJ0EEai8BACInTw0AICAgLiAwbCIpIAdBAnRqaiErICAgKSAHICcgB2tBA3EiL2oiBEECdGpqIS0gJyAEayECIAcgJ2tBfEshBANAAkAgL0UNACAvIScgKyEHA0AgByAHKAIAIilBAWo2AgAgDyApQQJ0aiABNgIAIAdBBGohByAnQX9qIicNAAsLAkAgBA0AIAIhJyAtIQcDQCAHIAcoAgAiKUEBajYCACAPIClBAnRqIAE2AgAgB0EEaiIpICkoAgAiKUEBajYCACAPIClBAnRqIAE2AgAgB0EIaiIpICkoAgAiKUEBajYCACAPIClBAnRqIAE2AgAgB0EMaiIpICkoAgAiKUEBajYCACAPIClBAnRqIAE2AgAgB0EQaiEHICdBfGoiJw0ACwsgLSAxaiEtICsgMWohKyAwQQFqIjAgAEcNAAsLIAFBAWoiASA4Rw0ACwsgKEGxnsGiBTYCHCAoICY2AhggKCADNgIUICggCzYCECAoIB82AgwgKCAyNgIIICggODYCBCAoIAU2AgBBACEJDAELQQUhCQsgCEEgaiSAgICAACAJC6MEAQl/AkACQCACIAFPDQAgAiADTw0AIAEhBCADIQUgAiEDDAELAkAgAyABTw0AIAMgAk8NACACIQQgASEFDAELIAMhBCACIQUgASEDC0EBIQYCQCAEIAAoAgAiAm4iByADIAJuIgFrIAUgBSACbiIIIAJsayIJIAMgASACbGsiCmtsIAogBCAHIAJsayICayAIIAFrbGpBf0oNAEEDIQYgACgCDCILQQNqIAAoAghBBmxLDQAgACALQQFqNgIMIAAoAhAiBiALQQJ0aiADNgIAIAAgACgCDCIMQQFqNgIMIAYgDEECdGogBTYCACAAIAAoAgwiDEEBajYCDCAGIAxBAnRqIAQ2AgAgACgCFCAEakEBOgAAIAAoAhQgBWpBAToAACAAKAIUIANqQQE6AAAgACgCGCALQQNuIgxBA3RqIgYgCiAJIAIgCSACSBsiCyAKIAtIGzsBACAGQQJqIAEgCCAHIAggB0gbIgsgASALSBs7AQAgBkEEaiAKIAkgAiAJIAJKGyICIAogAkobOwEAIAZBBmogASAIIAcgCCAHShsiAiABIAJKGzsBAAJAIAQgA0EBakcNACAFIAAoAgAgA2pHDQAgACgCHCAAKAIEIAFsIApqQQN0aiAMNgIAC0EAIQYgCkEBSA0AIAQgBUEBakcNACAFIAMgACgCAGpBf2pHDQAgACgCHCAAKAIEIAFsIApqQQN0akF8aiAMNgIACyAGCwCZAQRuYW1lABgXdG9wb2xvZ3ktY29uc3RydWN0Lndhc20BZAUAF2VuZ2luZV90b3BvbG9neV9jb21wYXJlARRlbmdpbmVfdG9wb2xvZ3lfc29ydAISZW5naW5lX3NvcnRfYnVja2V0Aw9lbmdpbmVfdG9wb2xvZ3kEDWVtaXRfdHJpYW5nbGUHEgEAD19fc3RhY2tfcG9pbnRlcgB4CXByb2R1Y2VycwEMcHJvY2Vzc2VkLWJ5AQVjbGFuZ1gxOS4wLjBnaXQgKGh0dHBzOi9naXRodWIuY29tL2xsdm0vbGx2bS1wcm9qZWN0IDM0YmE5MDc0NWZhNTU3Nzc0MzZhMjQyOWE1MWEzNzk5YzgzYzZkNGMpACwPdGFyZ2V0X2ZlYXR1cmVzAisPbXV0YWJsZS1nbG9iYWxzKwhzaWduLWV4dA=='),c=>c.charCodeAt(0))):null;}
  catch{topologyKernelModule=null;}
  return topologyKernelModule;
}
function topologyWorkspace(record){
  if(topologyArenas.has(record))return topologyArenas.get(record);
  const compiled=topologyCompiledModule();if(!compiled){topologyArenas.set(record,null);return null;}
  const cells=(record.width-1)*(record.height-1),vertices=record.width*record.height,nodes=record.nodes.length;let memory,instance;
  try{memory=new WebAssembly.Memory({initial:2,maximum:256});instance=new WebAssembly.Instance(compiled,{env:{memory}});}
  catch{topologyArenas.set(record,null);return null;}
  const heapBase=Number(instance.exports.__heap_base.value);let end=Math.ceil(heapBase/16)*16;
  const region=(Type,length)=>{end=Math.ceil(end/Type.BYTES_PER_ELEMENT)*Type.BYTES_PER_ELEMENT;const value={Type,length,offset:end};end+=length*Type.BYTES_PER_ELEMENT;return value;},
    nodeRegion=region(Uint16Array,nodes*5),leafRegion=region(Uint32Array,cells),protectedRegion=region(Uint32Array,cells),layoutRegion=region(Uint32Array,26),regions=[
      region(Uint32Array,cells),region(Uint32Array,cells*6),region(Uint8Array,vertices),region(Uint16Array,cells*8),region(Int32Array,cells*2),region(Uint32Array,cells*2),region(Uint8Array,cells),
      region(Uint32Array,cells+1),region(Uint32Array,cells*2),region(Uint32Array,cells+1),region(Uint16Array,cells*8),region(Int32Array,vertices),region(Uint8Array,cells),region(Uint32Array,cells+1),
      region(Uint32Array,8),region(Uint32Array,16),region(Uint32Array,cells*6),region(Uint32Array,cells*2),region(Uint32Array,vertices),region(Uint32Array,cells*6),region(Uint32Array,cells),
      region(Uint32Array,cells+1),region(Uint32Array,cells*16),region(Int32Array,cells*2),region(Uint32Array,cells+1),region(Uint32Array,8)
    ],pages=Math.max(2,Math.ceil(end/65536));
  if(!Number.isInteger(end)||heapBase<65536||pages>256||end>heapBase+246*cells+9*vertices+10*nodes+512)throw fail('construct kernel memory layout');
  if(pages>2)try{memory.grow(pages-2);}catch{topologyArenas.set(record,null);return null;}
  const buffer=memory.buffer,view=value=>new value.Type(buffer,value.offset,value.length),work={memory,instance,heapBase,pages,end,nodeRegion,leafRegion,protectedRegion,layoutRegion,regions,nodes:view(nodeRegion),leaves:view(leafRegion),protectedCells:view(protectedRegion),layout:view(layoutRegion),arrays:regions.map(view)};
  work.layout.set(regions.map(value=>value.offset));
  for(let i=0;i<nodes;i++){const q=record.nodes[i],at=i*5;if(!Number.isInteger(q.x)||!Number.isInteger(q.y)||!Number.isInteger(q.width)||!Number.isInteger(q.height)||![1,2,4].includes(q.step)||q.x<0||q.y<0||q.width<1||q.height<1||q.width>q.step||q.height>q.step||q.x+q.width>record.width-1||q.y+q.height>record.height-1)throw fail('construct kernel node packing');work.nodes[at]=q.x;work.nodes[at+1]=q.y;work.nodes[at+2]=q.width;work.nodes[at+3]=q.height;work.nodes[at+4]=q.step;}
  topologyArenas.set(record,work);return work;
}
function construct(record,classification){
  const work=topologyWorkspace(record);if(!work)return constructJs(record,classification);
  const {width,height,stride}=record,{leaves,protectedCells}=classification,n=(width-1)*(height-1);
  // TOPOLOGY_INPUT_COPY_BEGIN
  work.leaves.set(leaves);work.protectedCells.set(protectedCells);
  // TOPOLOGY_INPUT_COPY_END
  // TOPOLOGY_CALL_BEGIN
  const status=work.instance.exports.engine_topology(width,height,record.nodes.length,leaves.length,work.nodeRegion.offset,work.leafRegion.offset,work.protectedRegion.offset,work.layoutRegion.offset);
  // TOPOLOGY_CALL_END
  if(status!==0)throw fail(['','generated triangle','patch triangle capacity','triangle capacity','primitive ordering coverage','cell triangle capacity','protected fine topology','construct kernel input'][status]??'construct kernel ABI');
  const result=work.arrays[25],activeCount=result[0],triangleCount=result[1],length=result[2],candidatePeak=result[3],fineCount=result[4],csrLength=work.arrays[21][n];
  if(result[7]!==0x54504f31||activeCount<3||activeCount>width*height||triangleCount>n*2||length!==triangleCount*3||candidatePeak<1||candidatePeak>16||fineCount>n||result[5]!==leaves.length||result[6]!==classification.protectedCount||csrLength>n*16)throw fail('construct kernel ABI');
  // TOPOLOGY_OUTPUT_COPY_BEGIN
  const sourceTriangles=new Uint32Array(work.arrays[16].subarray(0,length)),inverse=new Uint32Array(work.arrays[17].subarray(0,triangleCount)),activeSourceIds=new Uint32Array(work.arrays[18].subarray(0,activeCount)),indices=new Uint32Array(work.arrays[19].subarray(0,length)),
    cellFine=new Uint32Array(work.arrays[20]),cellOffsets=new Uint32Array(work.arrays[21]),cellTriangleIds=new Uint32Array(work.arrays[22].subarray(0,csrLength)),fineTriangles=new Int32Array(work.arrays[23]),patchStarts=new Uint32Array(work.arrays[24].subarray(0,leaves.length+1));
  // TOPOLOGY_OUTPUT_COPY_END
  const counts=Object.freeze({vertexCount:activeCount,triangleCount,indexCount:length,originalVertexCount:width*height,originalTriangleCount:n*2,originalIndexCount:n*6,
    cellCount:n,patchCount:leaves.length,candidatePeak,protectedCellCount:classification.protectedCount,fineCellCount:fineCount});
  const owned={width,height,activeSourceIds,indices,sourceTriangles,cellOffsets,cellTriangleIds,cellFine,fineTriangles,counts,payload:null};
  const base={width,height,stride},publicCopies=Object.create(null);
  for(const key of ['activeSourceIds','indices','sourceTriangles','cellOffsets','cellTriangleIds','cellFine'])Object.defineProperty(base,key,{enumerable:true,get:()=>publicCopies[key]??(publicCopies[key]=owned[key].slice())});
  return Object.assign(base,{patchDiagnostics:patchDiagnostics(record,leaves,patchStarts,inverse),counts,referenceWordSignature:record.signature,owned});

}
/**
 * Initial use copies and validates every immutable f32 reference word. Static AABBs and
 * hierarchy are cached by array identity and shape/stride, with four completed variants.
 * Matching leaf/protection masks return the same plan. Mask-only changes share topology
 * arrays and preserve the current protectedCells. Public upload arrays are owner read-only.
 */
export function planGeometryTopology({width,height,stride,referencePositions,cameras,enabled=true}={}){
  if(!Number.isInteger(width)||width<2||width>256||!Number.isInteger(height)||height<2||height>512||width*height>65536||6*(width-1)*(height-1)>196608||![2,4].includes(stride)||typeof enabled!=='boolean')throw fail('settings');
  if(!(referencePositions instanceof Float32Array)||referencePositions.length!==width*height*4||!Array.isArray(cameras)||cameras.length>32
      ||cameras.some(c=>!c||!Array.isArray(c.position)||c.position.length!==3||!c.position.every(finite)||!finite(c.radius)||c.radius<0))throw fail('reference or cameras');
  const record=prepareReference(referencePositions,width,height,stride),classification=classify(record,cameras,enabled);
  for(let i=0;i<record.plans.length;i++){
    const cached=record.plans[i];if(!equal(cached.leaves,classification.leaves))continue;
    if(cached.enabled===enabled&&equal(cached.protectedCells,classification.protectedCells)){record.plans.splice(i,1);record.plans.unshift(cached);return cached.plan;}
    return planWrapper(record,cached.base,snapshotClassification(classification),enabled);
  }
  const snapshot=snapshotClassification(classification);return planWrapper(record,construct(record,snapshot),snapshot,enabled);
}
/** Engine-owned immutable payload. Public diagnostic arrays never alias these words. */
export function prepareGeometryTopologyPacket(plan){
  const owned=owners.get(plan);if(!owned)throw fail('foreign packet plan');
  let packet=packets.get(plan);if(packet)return packet;
  if(!owned.payload){
    const {width,height,activeSourceIds:ids,indices,sourceTriangles,cellOffsets,cellTriangleIds,cellFine,counts}=owned,n=width*height,cells=(width-1)*(height-1);
    if(!(ids instanceof Uint32Array)||!(indices instanceof Uint32Array)||!(sourceTriangles instanceof Uint32Array)||!(cellOffsets instanceof Uint32Array)
        ||!(cellTriangleIds instanceof Uint32Array)||!(cellFine instanceof Uint32Array)||ids.length<3||ids.length>n||indices.length%3
        ||counts.vertexCount!==ids.length||counts.indexCount!==indices.length||counts.triangleCount*3!==indices.length||sourceTriangles.length!==indices.length
        ||cellOffsets.length!==cells+1||cellFine.length!==cells||cellOffsets[0]!==0||cellOffsets[cells]!==cellTriangleIds.length)throw fail('planner packet shape');
    const selected=new Uint32Array(4+ids.length);selected.set([ids.length,width,height,0]);selected.set(ids,4);
    const lookup=new Uint32Array(n);lookup.fill(0xffffffff);
    ids.forEach((id,i)=>{if(id>=n||i&&id<=ids[i-1])throw fail('selected uniqueness');lookup[id]=i;});
    for(let i=0;i<indices.length;i++)if(indices[i]>=ids.length||sourceTriangles[i]!==ids[indices[i]])throw fail('index mapping');
    for(let c=0;c<cells;c++)if(cellOffsets[c]>cellOffsets[c+1]||cellOffsets[c+1]-cellOffsets[c]>16||cellFine[c]>1)throw fail('CSR cell range');
    for(const id of cellTriangleIds)if(id>=counts.triangleCount)throw fail('CSR triangle ID');
    const flags=16+cells+1,refs=flags+cells,triangles=refs+cellTriangleIds.length,total=triangles+sourceTriangles.length,csr=new Uint32Array(total);
    csr.set([width,height,ids.length,counts.triangleCount,cells,16,flags,refs,triangles,total,1,0,0,0,0,0]);csr.set(cellOffsets,16);csr.set(cellFine,flags);csr.set(cellTriangleIds,refs);csr.set(sourceTriangles,triangles);
    owned.payload=Object.freeze({selected,lookup,csr,index:indices,params:new Uint32Array([ids.length,counts.triangleCount,cellTriangleIds.length,total])});
  }
  packet=Object.freeze({plan,...owned.payload,payload:owned.payload,counts:plan.counts});packets.set(plan,packet);return packet;
}
function barycentric(ids,width,x,y){
  const [a,b,c]=ids,ax=a%width,ay=Math.floor(a/width),bx=b%width,by=Math.floor(b/width),cx=c%width,cy=Math.floor(c/width);
  const denominator=(by-cy)*(ax-cx)+(cx-bx)*(ay-cy);if(!(denominator<0))throw fail('triangle winding');
  const wa=((by-cy)*(x-cx)+(cx-bx)*(y-cy))/denominator,wb=((cy-ay)*(x-cx)+(ax-cx)*(y-cy))/denominator,wc=1-wa-wb;
  if([wa,wb,wc].some(v=>v < -epsilon||v > 1+epsilon))return null;
  const weights=[wa,wb,wc].map(v=>Math.abs(v)<epsilon?0:Math.abs(v-1)<epsilon?1:v),sum=weights.reduce((a,b)=>a+b,0);return weights.map(v=>v/sum);
}
export function interpolateTopology(plan,packedPositionData,uv,{originalFineModeExact=false}={}){
  const owned=owners.get(plan);
  if(!owned||!(packedPositionData instanceof Float32Array)||packedPositionData.length!==owned.width*owned.height*8||!Array.isArray(uv)||uv.length!==2||!uv.every(finite)||uv.some(v=>v<0||v>1)||typeof originalFineModeExact!=='boolean')throw fail('lookup input');
  const {width,height,sourceTriangles,cellOffsets,cellTriangleIds,cellFine,fineTriangles}=owned,cw=width-1,ch=height-1,x=uv[0]*cw,y=uv[1]*ch,cellX=Math.min(Math.floor(x),cw-1),cellY=Math.min(Math.floor(y),ch-1),cell=cellY*cw+cellX;
  let triangleId,ids,weights;
  if(originalFineModeExact&&cellFine[cell]){
    const fx=x-cellX,fy=y-cellY,a=cellY*width+cellX,b=a+width,first=fx+fy<=1;
    ids=first?[a,b,a+1]:[a+1,b,b+1];weights=first?[1-fx-fy,fy,fx]:[1-fy,1-fx,fx+fy-1];triangleId=fineTriangles[cell*2+Number(!first)];
  }else{
    const xs=new Set([cellX]),ys=new Set([cellY]);
    if(Math.abs(x-Math.round(x))<=epsilon&&Math.round(x)>0&&Math.round(x)<cw){xs.add(Math.round(x)-1);xs.add(Math.round(x));}
    if(Math.abs(y-Math.round(y))<=epsilon&&Math.round(y)>0&&Math.round(y)<ch){ys.add(Math.round(y)-1);ys.add(Math.round(y));}
    const candidateIds=new Set();for(const cy of ys)for(const cx of xs)for(let i=cellOffsets[cy*cw+cx];i<cellOffsets[cy*cw+cx+1];i++)candidateIds.add(cellTriangleIds[i]);
    if(candidateIds.size>maxBoundaryCandidates)throw fail('boundary triangle capacity');
    for(const t of [...candidateIds].sort((a,b)=>a-b)){const candidate=Array.from(sourceTriangles.subarray(t*3,t*3+3)),w=barycentric(candidate,width,x,y);if(w){triangleId=t;ids=candidate;weights=w;break;}}
  }
  if(triangleId===undefined||!ids||!weights)throw fail('lookup coverage');
  for(const id of ids)for(let c=0;c<8;c++)if(!finite(packedPositionData[id*8+c]))throw fail('lookup nonfinite record');
  const value=c=>ids.reduce((sum,id,i)=>sum+packedPositionData[id*8+c]*weights[i],0),position=[value(0),value(1),value(2)],normal=[value(3),value(4),value(5)];
  if(![...position,...normal].every(finite))throw fail('lookup nonfinite result');
  return {triangleId,sourceIds:ids,weights,position,normal,cell,fine:cellFine[cell]===1};
}
