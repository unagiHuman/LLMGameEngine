import {Vector3} from 'three';
import {ToolGrip} from './xr-interaction.js';
import {sample,cameraRig} from './grip.js';
const vec=(a,i=0)=>new Vector3().fromArray(a,i);
const pulse=(hand,a,ms)=>globalThis.EngineXR?.pulse?.(hand,a,ms);
function pose(h,origin,rig){
  const p=rig&&sample(h,origin,rig);
  if(p)return {point:p.finger.toArray(),origin:p.eye.toArray(),direction:p.dir.toArray(),
    squeeze:h.squeeze,trigger:h.trigger};
}

// The display thread sees both controllers at the headset's cadence. Send the
// full accepted stroke until acknowledged, even when physics runs less often.
export class JointKnife {
  grip=new ToolGrip();
  serial=0;
  blocked=false;
  reset(){
    this.grip.cancel();
    this.live=this.mark=this.guide=this.tool=this.correction=this.start=this.cut=null;
    this.blocked=true;
  }
  update(left,right,focused,origin,view,reply,busy){
    this.motion=null;
    const phase=reply?.[32]||0;
    this.mark=this.tool=this.guide=this.correction=null;
    if(focused&&right&&right.trigger<=.32)this.blocked=false;
    if(phase===6&&reply[43]!==this.finished){
      this.finished=reply[43];
      pulse('left',.75,90);
    }
    const carrying=phase===6 && reply[44]===1;
    if(!focused||!view||busy||phase===0||(phase>=6&&!carrying)){
      if(this.live||!focused)this.reset();
      return null;
    }
    const point=vec(reply,33),center=vec(reply,36),axis=vec(reply,39);
    const rig=cameraRig(view), hand=pose(left,origin,rig), knife=pose(right,origin,rig);
    const target={key:reply[47],point:point.toArray(),center:center.toArray(),
      radius:.055,reach:2.5,toolLength:.12,contactRadius:.038};
    const held=this.grip.update(hand,carrying?null:knife,target);
    this.mark=point;
    if(!held){
      if(this.live)this.reset();
      this.mark=point;
      // Don't dispatch menu clicks while the simulation owns the cut.
      return phase>=3?new Float32Array(21):null;
    }
    this.blocked=true;
    if(held.id!==this.live){
      this.live=held.id;
      this.first=hand;
      this.start=this.cut=null;
      pulse('left',.35,32);
    }
    const packet=new Float32Array(21), delta=vec(held.delta).clampLength(0,.30);
    this.motion=delta.toArray();
    packet[0]=-held.id;
    packet.set(this.first.point,1);packet.set(this.first.origin,4);
    packet.set(this.first.direction,7);delta.toArray(packet,10);
    if(carrying)return packet;
    const taut=delta.dot(point.clone().sub(center).normalize())>=.018;
    const offset=delta.clone().clampLength(0,.034);
    this.mark=point.clone().add(offset);
    this.correction={at:point.toArray(),delta:offset.toArray(),radius:.10,leg:true};
    if(held.tip){
      const tip=vec(held.tip),dir=vec(knife.direction);
      this.tool={tip,heel:tip.clone().addScaledVector(dir,-.105),down:held.down,dir};
    }
    if(!taut||!held.down||held.stroke!==this.serial)this.start=null;
    this.serial=held.stroke;
    if(!this.cut&&taut&&held.contact){
      const a=vec(held.contact.from),b=vec(held.contact.to);
      const along=p=>p.clone().sub(center).dot(axis);
      if(!this.start&&Math.abs(along(a))>=.015){
        this.start=a;pulse('right',.24,20);
      }
      if(this.start&&Math.abs(along(b))>=.015&&along(this.start)*along(b)<0){
        // Capture tension and stroke together. A delayed worker submission
        // must see the pull at contact even if the wrist has already relaxed.
        this.cut={from:this.start,to:b,pull:delta,stroke:this.serial};
        pulse('right',.65,55);
      }
    }else if(!held.contact&&held.tip&&vec(held.tip).distanceTo(center)>.039)this.start=null;
    this.guide={center,axis,taut,crossed:!!this.cut};
    if(this.cut){
      this.cut.pull.toArray(packet,10);
      packet[13]=1;this.cut.from.toArray(packet,14);this.cut.to.toArray(packet,17);
      packet[20]=this.cut.stroke;
    }
    return packet;
  }
}
