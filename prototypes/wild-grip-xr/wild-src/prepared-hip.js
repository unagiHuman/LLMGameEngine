import {DetachableBody} from './detachable-body.js';

// The two rigid draw sets belong to one prepared joint. The detailed volume
// worker continues to materialize the cut for later carving and cooking.
const close=(a,b,epsilon)=>a && b && b.every((x,i)=>Math.abs(x-a[i])<=epsilon);
const zero=[0,0,0];

export class PreparedHip {
  constructor(renderer,bytes){
    this.renderer=renderer;
    const length=new DataView(bytes).getUint32(0,true);
    const meta=this.meta=JSON.parse(new TextDecoder().decode(new Uint8Array(bytes,4,length)));
    if(meta.version!==1)throw Error('Unknown hip mesh format');
    let offset=4+((length+3)&~3);
    function read(type,n){
      const view=new type(bytes,offset,n);
      offset+=view.byteLength;
      return view;
    }
    const parent=[],child=[];
    this.groups=meta.groups.map((g,i)=>{
      const slot='hip/'+meta.side+'/'+i;
      const vertices=read(Float32Array,g.v),indices=read(Uint32Array,g.i),colors=read(Float32Array,g.c);
      renderer.mesh(slot,{vertices,indices,colors:g.c?colors:undefined,tinted:g.c>0});
      (g.child?child:parent).push(slot);
      return {...g,slot};
    });
    if(offset!==bytes.byteLength||!child.length||!parent.length)throw Error('Invalid hip mesh data');
    this.parts={parent,child};
    this.offset=new Float64Array(3);
    this.transforms=new Float32Array(0);
    this.bytes=bytes.byteLength;
  }

  // Resolve current slots by mesh identity, never the order of allocations.
  // Any other cut, pose variant or unmatched surface keeps the volume path.
  resolve(scene,split,shank){
    const {materials,meshes}=this.renderer;
    const hidden=new Set(),ids=new Map(),slots=new Map();
    let sleeve;
    for(const src of this.meta.sources){
      if(split&&src.remove)continue;
      let found;
      for(const one of scene.items){
        if(materials[one.material].name!==src.name)continue;
        // The shank and its sliding cuff share one named mesh. Only this
        // source can change topology while the controller is pulling.
        if(shank&&src.name==='camp'&&!src.remove&&src.count===src.after){
          if(one.slot!==shank)continue;
          sleeve=shank;
        }else{
          if(one.count!==(split?src.after:src.count))continue;
          // The two supports have identical index counts. After cutting the
          // bounds move, so keep the slot we identified while still attached.
          if(split ? one.slot!==this.resolved.slots.get(src) :
            !close(meshes.get(one.slot)?.box,src.box,.004))continue;
        }
        if(found)return null;
        found=one;
      }
      if(!found||hidden.has(found.slot))return null;
      hidden.add(found.slot);
      slots.set(src,found.slot);
      ids.set(src.name,found.material);
    }
    if(this.groups.some(g=>!ids.has(g.name)||!meshes.has(g.slot)))return null;
    return {hidden,ids,slots,sleeve};
  }

  reset(){
    if(this.body?.state==='held')this.body.release(this.body.owner,zero);
    this.body=this.resolved=this.boundScene=this.active=null;
    this.owner=0;
  }

  update(joint,reply,scene,time){
    this.active=null;
    const phase=reply?.[32],id=joint.live;
    // After a quick release keep the separated pose until the volume has
    // placed it on the table. The old intact leg must never flash back.
    if(!id&&scene&&this.body?.detached&&
       (phase>=2&&phase<=5||phase===6&&reply[44]===1)){
      if(this.body.state==='held')this.body.release(this.owner,zero);
      this.draw(scene,phase);
      return;
    }
    if(!id||!scene||phase===0||phase===7||!joint.motion){
      this.reset();
      return;
    }
    if(this.owner!==id)this.reset();
    if(!this.body){
      if(phase!==2||reply[42]!==id||reply[47]!==this.meta.side||
          !close(reply.slice(36,39),this.meta.center,.002)||
          !close(reply.slice(33,36),this.meta.point,.006))return;
      const resolved=this.resolve(scene,false,reply[53]);
      if(!resolved)return;
      this.resolved=resolved;
      this.owner=id;
      this.body=new DetachableBody({revision:id,parts:this.parts,center:this.meta.point,
        mass:this.meta.mass,radius:.06});
    }
    const body=this.body;
    if(!body.detached){
      if(phase!==2||reply[42]!==id||reply[47]!==this.meta.side){this.reset();return}
      if(!joint.cut)return;
      if(!body.detach(id,id,zero,joint.motion))return;
      this.lastTime=time;
    }else{
      body.move(id,joint.motion,Math.max(0,(time-this.lastTime)/1000));
      this.lastTime=time;
    }
    this.draw(scene,phase,joint);
  }

  draw(scene,phase,joint){
    if(this.boundScene!==scene){
      if(phase===6){
        const finished=this.resolve(scene,true,this.resolved.sleeve);
        if(!finished){this.reset();return}
        this.resolved=finished;
      }
      this.bind(scene);
    }
    const by=this.body.offset(this.offset);
    const pose=this.transforms;
    pose.set(scene.transforms);
    for(const one of this.added){
      const g=one.group,o=one.worldOffset;
      pose.set(g.world,o);
      if(g.child)for(let k=0;k<3;k++)pose[o+12+k]+=by[k];
    }
    if(joint){
      joint.mark.fromArray(this.meta.point);
      joint.mark.x+=by[0];joint.mark.y+=by[1];joint.mark.z+=by[2];
      joint.correction=null;
      joint.guide=null;
    }
    this.active={items:this.items,transforms:pose};
  }

  bind(scene){
    const {hidden,ids,sleeve}=this.resolved;
    const shank=sleeve&&scene.items.find(one=>one.slot===sleeve);
    const n=scene.transforms.length, length=n+this.groups.length*16;
    if(this.transforms.length<length)this.transforms=new Float32Array(length+512);
    this.items=scene.items.filter(one=>!hidden.has(one.slot));
    this.added=this.groups.map((group,i)=>{
      // Keep the live sleeve animation on the same rigid transform as the
      // freed leg. No upload or replacement of skin geometry on contact.
      const live=group.child&&group.name==='camp'&&shank;
      return {
        slot:live?live.slot:group.slot,shadow:group.shadow,count:live?live.count:group.i,
        material:ids.get(group.name),worldOffset:n+16*i,group
      };
    });
    this.items.push(...this.added);
    this.boundScene=scene;
  }
}
