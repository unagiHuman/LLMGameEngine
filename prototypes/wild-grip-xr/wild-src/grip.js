import {Matrix4,Quaternion,Vector3} from 'three';

const vec=a=>new Vector3().fromArray(a), forward=new Vector3(0,0,-1);
const valid=a=>a?.length===7 && a.every(Number.isFinite) && Math.abs(Math.hypot(...a.slice(3))-1)<.02;
export function cameraRig(view){
  const back=vec(view.slice(36,39)).normalize();
  const right=new Vector3(view[0],view[4],view[8]).normalize();
  return new Matrix4().makeBasis(right,new Vector3().crossVectors(back,right),back)
    .setPosition(new Vector3().fromArray(view,32));
}
export function sample(h,origin,rig){
  if(!valid(h?.aim)||!valid(h?.grip))return;
  const dir=forward.clone().applyQuaternion(new Quaternion().fromArray(h.aim,3)).transformDirection(rig);
  const eye=vec(h.aim).sub(origin).applyMatrix4(rig);
  // A point 55 mm ahead of the grip makes a turn of the wrist count, too.
  const finger=forward.clone().multiplyScalar(.055).applyQuaternion(new Quaternion().fromArray(h.grip,3))
    .add(vec(h.grip)).sub(origin).applyMatrix4(rig);
  return {dir,eye,finger};
}
const read=(a,i)=>new Vector3().fromArray(a,i);
const idle=()=>new Float32Array(21);
export class Grip {
  id=0; stroke=0; previous=[false,false]; blocked=[false,false];
  cancel(){
    this.live=null;this.mark=null;this.tool=null;this.correction=null;
  }
  update(hands,focused,origin,view,reply,busy){
    this.mark=this.tool=this.correction=null;
    const rig=view&&cameraRig(view), pose=hands.map(h=>focused&&rig&&sample(h,origin,rig));
    const pressed=hands.map((h,i)=>!pose[i]?this.previous[i]:(h.squeeze??0)>(this.previous[i] ? .32 : .55));
    const was=this.live;
    if(was&&(!pose[was.i]||!pressed[was.i]||(reply?.[1]===was.id&&reply[0]!==was.id)))this.cancel();
    const i=pressed.findIndex((d,k)=>d&&!this.previous[k]&&pose[k]);
    this.previous=pressed;
    if(!was&&i>=0&&!busy&&reply?.[26]){
      const {finger,eye,dir}=pose[i];
      this.live={i,id:++this.id,first:finger,eye,dir,last:finger,blade:false};
    }
    // Do not turn an already held knife trigger into a fresh menu press.
    for(let k=0;k<2;k++){
      if(focused&&hands[k]&&!(hands[k].trigger>.45))this.blocked[k]=false;
      else if(was||this.live)this.blocked[k]=true;
    }
    const g=this.live;
    const packet=idle();
    if(!g)return packet;
    const current=pose[g.i].finger;
    if(current.distanceTo(g.last)>.18){this.cancel();return packet;}
    g.last=current;
    const delta=current.clone().sub(g.first).clampLength(0,.30);
    packet[0]=g.id;
    g.first.toArray(packet,1);g.eye.toArray(packet,4);g.dir.toArray(packet,7);delta.toArray(packet,10);
    if(reply?.[0]!==g.id)return packet;
    const goal=read(reply,6).add(delta);
    const actual=read(reply,12), correction=goal.clone().sub(actual).clampLength(0,.035);
    this.correction={at:actual.toArray(),delta:correction.toArray()};
    this.mark=actual.clone().add(correction);
    const other=pose[1-g.i];
    if(other){
      const {eye,dir}=other;
      const down=hands[1-g.i].trigger>.45;
      // In the close view the tip is 12 cm from the controller. For a
      // distant workbench extend it once, then keep depth under hand control.
      if(!g.blade){
        const edge=reply[16]?read(reply,17):actual;
        const d=edge.sub(eye).dot(dir);
        g.reach=d>.42?Math.min(2.5,d):.12;
      }
      const tip=eye.clone().addScaledVector(dir,g.reach);
      this.tool={tip,heel:tip.clone().addScaledVector(dir,-.022),down};
      if(down&&!g.blade)this.stroke++;
      packet[20]=this.stroke;
      packet[13]=+down;tip.toArray(packet,14);dir.toArray(packet,17);
      g.blade=down;
    }else g.blade=false;
    return packet;
  }
}
