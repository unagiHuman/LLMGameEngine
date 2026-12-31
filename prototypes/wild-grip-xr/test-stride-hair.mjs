import assert from 'node:assert/strict';
import {HairBatches} from './wild-src/hair-batches.js';
const b=new HairBatches(),gpu=new Map(),base=new Map();
let sends=0,guideSends=0;
function update(n,faces=420,density=5,full=true){
  const vertices=new Float32Array(faces*32);
  for(let k=0;k<vertices.length;k++)vertices[k]=n*100+k*.001+sends;
  const colors=full?new Float32Array(faces*16*density):undefined;
  if(colors)for(let k=0;k<colors.length;k++)colors[k]=n*200+k*.001;
  base.set(n,{vertices:vertices.slice(),density,colors:colors?.slice()??base.get(n).colors});
  b.update(n,{vertices,colors,density});
  vertices.fill(-1);colors?.fill(-1);
}
function picture(order){
  const raw=new Float32Array(order.length*20),words=new Int32Array(raw.buffer);
  const items=order.map((entry,i)=>{
    const [slot,material=5,shadow=1,x=0]=Array.isArray(entry)?entry:[entry];
    const worldOffset=i*20+4,p=base.get(slot);
    const count=p?p.vertices.length/32*p.density*3:99;
    words.set([slot,material,count,shadow],worldOffset-4);
    raw.set([1,0,0,0,0,1,0,0,0,0,1,0,x,0,0,1],worldOffset);
    return {slot,material,count,shadow,worldOffset};
  });
  const frame={items,transforms:raw},prior=words.slice();
  b.draw(frame,(id,{vertices,colors,density})=>{
    sends++;if(colors)guideSends++;
    gpu.set(id,{vertices:vertices.slice(),colors:colors?.slice()??gpu.get(id).colors,density});
  },id=>gpu.delete(id));
  const packet=new Int32Array(frame.transforms.buffer,0,frame.transforms.length);
  let i=0,groups=0;
  for(let j=0;j<packet.length;j+=20){
    const id=packet[j],g=gpu.get(id);
    if(id>=0){assert.deepEqual(packet.slice(j,j+20),prior.slice(i*20,i*20+20));i++;continue;}
    groups++;assert(g);
    let v=0,c=0,total=0;
    for(;v<g.vertices.length;i++){
      const {slot,material,count,shadow,worldOffset:k}=items[i];
      const p=base.get(slot);
      assert.equal(material,packet[j+1]);assert.equal(shadow,packet[j+3]);assert.equal(g.density,p.density);
      assert.deepEqual(packet.slice(j+4,j+20),prior.slice(k,k+16));
      assert.deepEqual(g.vertices.subarray(v,v+p.vertices.length),p.vertices);
      assert.deepEqual(g.colors.subarray(c,c+p.colors.length),p.colors);
      v+=p.vertices.length;c+=p.colors.length;total+=count;
    }
    assert.equal(packet[j+2],total);assert.equal(g.colors.length,c);
  }
  assert.equal(i,items.length);assert.equal(groups,gpu.size);return groups;
}
for(let i=1;i<=9;i++)update(i);
const order=[40,1,2,3,4,5,6,7,8,9,41];
assert.equal(picture(order),3);assert.equal(sends,3);
picture(order);assert.equal(sends,3);
update(3,420,5,false);picture(order);assert.equal(sends,4);assert.equal(guideSends,3);
update(1,420,5,true);picture(order);assert.equal(guideSends,4);
assert.equal(picture([1,2,[3,5,1,1],[4,5,0,1],[5,6,0,1],6,7,8,9]),5);
update(2,1000,14);update(3,1100,14);assert.equal(picture([1,2,3,4,5]),4);
b.free(3);base.delete(3);picture([1,2,3,4,5]);picture([7,8,7,8]);picture([]);
assert.throws(()=>b.update(3,{density:5,vertices:new Float32Array(32)}),/Missing/);
console.log('Per-face pose, guide and transform equality, state boundaries, partial motion and cleanup passed.');
