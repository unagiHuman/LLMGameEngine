// Preserve the fine-grained solver updates, but submit contiguous tufts
// with the same render state together. One row of guide texels and eight
// vec4 attributes per face stay in lockstep, so gl_InstanceID is unchanged
// relative to the matching row. Synthetic slots are negative and private.
function sameWorld(a,b,words) {
  if(a.material!==b.material || a.shadow!==b.shadow)return false;
  for(let k=0;k<16;k++)if(words[a.worldOffset+k]!==words[b.worldOffset+k])return false;
  return true;
}
export class HairBatches {
  constructor(){this.parts=new Map();this.groups=[];}
  free(slot){this.parts.delete(slot);}
  update(slot,{vertices,colors,density}){
    let p=this.parts.get(slot);
    if(!p || p.density!==density || p.vertices.length!==vertices.length){
      if(!colors)throw Error('Missing hair guide baseline '+slot);
      p={density,vertices:new Float32Array(vertices.length)};
      this.parts.set(slot,p);
    }
    // Wasm memory is borrowed for this call only. Keep exactly one live
    // pose and one set of guides per part, never a transferred arena.
    p.vertices.set(vertices);
    p.dirty=true;
    if(colors){
      if(colors.length*2!==vertices.length*density)throw Error('Hair guide count');
      p.colors=colors.slice();
      p.changed=true;
    }
  }
  draw(frame,send,release){
    const list=frame.items, raw=frame.transforms;
    const words=new Int32Array(raw.buffer,raw.byteOffset,raw.length);
    let out=0,batch=0;
    for(let i=0;i<list.length;){
      const first=list[i], at=i*20;
      if(out!==at)words.copyWithin(out,at,at+20);
      const part=this.parts.get(first.slot);
      if(!part){i++;out+=20;continue;}
      let end=i+1,length=part.vertices.length,count=first.count;
      // Bound both guide texture height and the extra pose bytes when
      // just one member of a group changes.
      while(end<list.length && end-i<4){
        const one=list[end], next=this.parts.get(one.slot);
        if(!next || next.density!==part.density || length+next.vertices.length>2048*32 ||
            !sameWorld(first,one,words))break;
        length+=next.vertices.length;count+=one.count;end++;
      }
      const slot=-(batch+1);
      let g=this.groups[batch], full=!g || g.members.length!==end-i;
      let dirty=false;
      for(let n=i;n<end;n++){
        const p=this.parts.get(list[n].slot);
        full ||= p.changed || g.members[n-i]!==p;
        dirty ||= p.dirty;
      }
      if(full){
        g={members:[],pose:new Float32Array(length)};
        for(let n=i;n<end;n++)g.members.push(this.parts.get(list[n].slot));
        this.groups[batch]=g;
      }
      if(full || dirty){
        const guides=full?new Float32Array(length*part.density/2):undefined;
        let v=0,c=0;
        const spans=[];
        for(const p of g.members){
          if(full || p.dirty)g.pose.set(p.vertices,v);
          if(!full && p.dirty){
            if(spans.at(-1)===v)spans[spans.length-1]=v+p.vertices.length;
            else spans.push(v,v+p.vertices.length);
          }
          if(full)guides.set(p.colors,c);
          v+=p.vertices.length;c+=p.colors.length;
        }
        const partial=!full && (spans.length!==2 || spans[0]!==0 || spans[1]!==length);
        send(slot,{vertices:g.pose,colors:guides,density:part.density,tinted:true,poseSpans:partial?spans:undefined});
      }
      words[out]=slot;words[out+2]=count;
      out+=20;batch++;i=end;
    }
    for(let k=batch;k<this.groups.length;k++)release(-k-1);
    this.groups.length=batch;
    for(const p of this.parts.values())p.dirty=p.changed=false;
    if(out!==raw.length)frame.transforms=raw.subarray(0,out);
  }
}
