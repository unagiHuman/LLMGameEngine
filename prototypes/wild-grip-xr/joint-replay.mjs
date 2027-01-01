// Only the fixture synthesizes controller poses. Both tests use the same
// world coordinates as the submitted view and the simulation's current joint.
export function replayHands(n,reply,view,origin,cameraRig,Vector3,Quaternion,advance=0) {
  const rig=cameraRig(view), inv=rig.clone().invert();
  const point=new Vector3().fromArray(reply,33), center=new Vector3().fromArray(reply,36);
  const axis=new Vector3().fromArray(reply,39);
  const outward=point.clone().sub(center).normalize();
  const controller=(p,z,squeeze,trigger)=>{
    const pos=p.clone().applyMatrix4(inv).add(origin);pos.z+=z;
    const grip=[...pos.toArray(),0,0,0,1];
    return {aim:grip,grip,squeeze,trigger};
  };
  const pull=n<7?0:Math.min(.045,(n-7)*.006);
  // Move only the knife earlier. The pull and the speed of the blade
  // stay identical when testing a crossing during the sliding hide.
  const blade=n+advance;
  const off=blade<19?-.034:Math.min(.034,-.034+(blade-19)*.004);
  if(Quaternion){
    // Keep both controllers within arm's reach. Translate the left hand
    // after acquisition and rotate only the right wrist through the cut.
    const aim=(p,goal,move,squeeze,trigger)=>{
      const dir=goal.applyMatrix4(inv).sub(p).normalize();
      const q=new Quaternion().setFromUnitVectors(new Vector3(0,0,-1),dir);
      if(move)p.addScaledVector(outward.clone().transformDirection(inv),move);
      const grip=[...p.add(origin).toArray(),...q.toArray()];
      return {aim:grip,grip,squeeze,trigger};
    };
    return [aim(new Vector3(-.19,-.16,-.34),point,pull,n>=2 ? .9 : 0,0),
      aim(new Vector3(.23,-.18,-.36),center.addScaledVector(axis,off),0,0,blade>=16 ? .95 : 0)];
  }
  const left=controller(point.clone().addScaledVector(outward,pull),.055,n>=2 ? .9 : 0,0);
  const right=controller(center.clone().addScaledVector(axis,off),.12,0,blade>=16 ? .95 : 0);
  return [left,right];
}

// Continue from the last real grip instead of targeting the moving leg itself.
export function carryHands(left,t,drop){
  const p=left.grip.slice(),f=Math.min(1,t/26);
  p[0]+=.19*f;p[1]-=.064*f;p[2]+=.11*f;
  return [{aim:p,grip:p,squeeze:drop&&t>=44 ? 0 : .9,trigger:0},null];
}
