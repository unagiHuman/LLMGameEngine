// Bake from the game's real volume solver. Keep both sides of the original
// incision, including interior surfaces, UVs, normals and per-vertex colours.
import {writeFileSync} from 'node:fs';
import assert from 'node:assert/strict';

export function recorder(output){
  const materials=[], meshes=new Map();
  let before,cut;
  const snap=scene=>scene.items.map(({slot,count,material,worldOffset:i,shadow})=>({
    slot,count,name:materials[material],material,shadow,world:scene.transforms.slice(i,i+16),
    ...meshes.get(slot)
  })).filter(m=>m.name==='meat'||m.name==='camp');
  function bounds(m){
    const lo=[Infinity,Infinity,Infinity],hi=[-Infinity,-Infinity,-Infinity];
    for(let k=0;k<m.v.length;k+=8)for(let j=0;j<3;j++){
      lo[j]=Math.min(lo[j],m.v[k+j]); hi[j]=Math.max(hi[j],m.v[k+j]);
    }
    return [...lo.map((x,j)=>(x+hi[j])*.5),...lo.map((x,j)=>(hi[j]-x)*.5)];
  }
  function save(scene,reply){
    const held=snap(scene);
    const groups=[],sources=[];
    for(const m of before){
      const {slot,name,count,material}=m,split=cut.find(s=>s.slot===slot);
      if(!split){
        if(name==='camp')sources.push({name,count,box:bounds(m),remove:true});
        continue;
      }
      const after=held.find(s=>s.slot===slot);
      if(!after||!split.v)continue;
      const {v,i,c}=split;
      if(!i||after.v.length!==v.length||after.i.length!==i.length)continue;
      const moved=new Uint8Array(v.length/8);
      let many=0;
      for(let k=0;k<moved.length;k++){
        if(Math.abs(after.v[k*8]-v[k*8]+after.world[12]-split.world[12])>.1){
          moved[k]=1;many++;
        }
      }
      if(!many&&split.count===count)continue;

      sources.push({name,count,box:bounds(m),after:split.count});
      assert.equal(i.length,split.count);
      assert.deepEqual(i,after.i);
      const groupsBySide=[[],[]];
      let mixed=0;
      for(let k=0;k<i.length;k+=3){
        const n=moved[i[k]]+moved[i[k+1]]+moved[i[k+2]];
        if(n===1||n===2)mixed++;
        groupsBySide[+(n>=2)].push(i[k],i[k+1],i[k+2]);
      }
      assert.equal(mixed,0,'A triangle spans both bodies');
      for(const [child,list] of groupsBySide.entries()){
        if(!list.length)continue;
        const map=new Map(),indices=new Uint32Array(list.length);
        for(let k=0;k<list.length;k++){
          const old=list[k];
          if(!map.has(old))map.set(old,map.size);
          indices[k]=map.get(old);
        }
        const vertices=new Float32Array(map.size*8);
        const colors=split.tinted?new Float32Array(map.size*4):new Float32Array();
        for(const [old,k] of map){
          vertices.set(v.subarray(old*8,old*8+8),k*8);
          if(split.tinted)colors.set(c.subarray(old*4,old*4+4),k*4);
        }
        groups.push({child,vertices,indices,colors,world:[...split.world],shadow:m.shadow,name});
      }
    }
    assert.ok(groups.some(g=>g.child)&&groups.some(g=>!g.child));
    const meta={version:1,mass:1.607,side:reply[47],point:beforePoint,center:beforeCenter,sources,groups:[]},buffers=[];
    for(const {vertices,indices,colors,...item} of groups){
      meta.groups.push({...item,v:vertices.length,i:indices.length,c:colors.length});
      for(const a of [vertices,indices,colors])buffers.push(Buffer.from(a.buffer));
    }
    const json=Buffer.from(JSON.stringify(meta)),header=Buffer.alloc(4);
    header.writeUInt32LE(json.length);
    console.log('Baked',groups.length,'meshes from',sources.length,'sources');
    writeFileSync(output,Buffer.concat([header,json,Buffer.alloc((-json.length)&3),...buffers]));
  }
  let beforePoint,beforeCenter;
  return {
    material(i,m){materials[i]=m.name},
    mesh(slot,u){
      if(u.density)return;
      const prev=meshes.get(slot);
      meshes.set(slot,{v:u.vertices?.slice()??prev?.v,i:u.indices?.slice()??prev?.i,
        c:u.colors?.slice()??prev?.c,tinted:u.tinted});
    },
    freeMesh(i){meshes.delete(i)},
    capture(scene,reply){
      if(reply[32]===2){before=snap(scene);beforePoint=reply.slice(33,36);beforeCenter=reply.slice(36,39)}
      if(reply[32]===6&&!cut)cut=snap(scene);
    },
    save
  }
}
