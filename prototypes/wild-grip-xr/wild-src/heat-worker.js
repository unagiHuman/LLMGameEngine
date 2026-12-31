// Dense grain indices sorted by global id. Three monotone scans build
// adjacency in O(n). Missing links are cuts. Negative entries transfer at
// half rate where either endpoint is bone. Zero denotes an open face.
let edges, material, graph;
function build(data) {
  const {n,sy,sz,mask}=data, ids=new Int32Array(data.ids.buffer);
  edges=new Int32Array(6*n);
  for(const [axis,stride] of [1,sy,sz].entries()){
    const bit=1<<(2*axis);
    for(let i=0,j=0;i<n;i++){
      if(!(mask[i]&(bit<<1)))continue;
      const target=ids[i]+stride;
      while(j<n&&ids[j]<target)j++;
      if(j===n||ids[j]!==target||!(mask[j]&bit))throw Error('Inactive neighbour');
      const weight=((mask[i]|mask[j])&128)?-1:1;
      edges[6*i+axis*2+1]=weight*(j+1);
      edges[6*j+axis*2]=weight*(i+1);
    }
  }
  for(let i=0;i<n;i++)for(let k=0;k<6;k++)
    if(!!(mask[i]&(1<<k))!==!!edges[6*i+k])throw Error('Asymmetric link');
  material=new Float32Array(data.props.buffer);
  graph=data.graph;
}

export function diffuse(data) {
  const {arena,n,fine}=data, status=new Int32Array(arena,0,1);
  let result=-1;
  try{
    if(data.ids)build(data);
    if(graph!==data.graph||material.length!==2*n||fine<1)throw Error('Stale heat graph');
    const field=new Float32Array(arena,4,4*n), dt=field.subarray(n,2*n);
    const prior=field.subarray(2*n,3*n), final=field.subarray(3*n);
    let now=field.subarray(0,n);
    const f=Math.fround;
    for(let step=0;step<fine;step++){
      // Alternate destinations so the last two iterations always land in
      // the expected order. When fine=1 the caller leaves Temperature alone.
      const out=(fine-step)%2===1?final:prior;
      for(let i=0;i<n;i++){
        const t=now[i];
        let sum=0;
        for(let k=6*i;k<6*i+6;k++){
          const q=edges[k];
          if(q>0)sum=f(sum+f(now[q-1]-t));
          if(q<0)sum=f(sum+f(f(now[-q-1]-t)*.5));
        }
        out[i]=f(t+f(f(f(material[i]*dt[i])*sum)/material[n+i]));
      }
      now=out;
    }
    result=1;
  }catch{graph=undefined;}
  Atomics.store(status,0,result);
}
if(typeof self!=='undefined')self.onmessage=({data:{peer}})=>{
  peer.onmessage=({data})=>diffuse(data);
  peer.addEventListener('close',()=>self.close?.());
  self.postMessage(0);
};
