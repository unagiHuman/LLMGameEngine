import * as THREE from 'three';
import type {EcsBridge} from '../js/engine/ecs.js';
import {batch,length} from './batch.ts';
import {canyon} from './canyon.ts';
import {sward} from './sward.ts';
import {wall} from './wall.ts';

const smooth=THREE.MathUtils.smoothstep;

function shot(camera:THREE.PerspectiveCamera,t:number){
  const drift=smooth(t,0,4.5), dip=smooth(t,5.58,6.92), pull=smooth(t,7.44,10);
  const lift=smooth(t,4.5,5.54)*(1-dip);
  const x=-.26*(1-drift)+9.83*pull;
  const y=.966-.172*drift+.31*lift-.503*dip+.383*smooth(t,6.93,7.48)+3.31*pull+.29*smooth(t,6.46,6.96)*(1-smooth(t,7.06,7.42));
  const follow=Math.min(4,Math.max(0,t-10));
  const z=.39*smooth(t,6.66,7.08)+2.87*smooth(t,6.91,7.78)+11.56*pull+3.58*(follow-.125*follow*follow);
  const angle=.048+.081*drift-.133*dip+.224*pull;
  camera.position.set(x,y,z);
  camera.lookAt(x-.34*pull,y-Math.tan(angle),z-1);
  camera.fov=48+11*dip-4*pull;
  camera.updateProjectionMatrix();
  camera.updateMatrixWorld();
}

export function valley(scene:THREE.Scene,ecs:EcsBridge){
  const camera=new THREE.PerspectiveCamera(48,innerWidth/innerHeight,.029,204);
  const source=(kind:number,attributes:string[])=>ecs.define(kind,{
    instanced:true,geometry:new THREE.BufferGeometry(),material:new THREE.ShaderMaterial(),attributes
  });
  const pigs=source(0,['fur','heading']),grass=source(1,['field']);
  const p=pigs.instanceMatrix.array,h=pigs.geometry.getAttribute('heading').array;
  const fur=pigs.geometry.getAttribute('fur').array,field=grass.geometry.getAttribute('field').array;
  const capacity=Number(globalThis.pigCapacity),origin=new THREE.Vector3(0,0,1);
  const clock={value:0};
  const siege=globalThis.wallMode==='1';
  const close=batch(scene,origin,3,siege?5:18),near=batch(scene,origin,2,siege?48:160);
  const mid=batch(scene,origin,1,siege?410:1024),far=batch(scene,origin,0,siege?3100:capacity);
  const horizon=siege?batch(scene,origin,'horizon',capacity):far;
  const packs=[close,near,mid,far];
  if(siege)packs.push(horizon);
  const drawField=sward(scene,field,clock);
  canyon(scene);
  const dam=siege?wall(scene,source(2,['spin','block','cue'])):null;

  // Counting sort in half-metre bins. Coats in front reject hidden fragments first.
  const heads=new Int32Array(230),next=new Int32Array(capacity),depth=new Float32Array(capacity);
  return {
    camera,
    resize(){camera.aspect=innerWidth/innerHeight;camera.updateProjectionMatrix();},
    update(){
      ecs.update();
      clock.value=field[3];
      if(dam)dam.update(camera,clock.value);else shot(camera,clock.value);
      const eye=camera.position,m=camera.matrixWorldInverse.elements;
      const sy=Math.tan(camera.fov*Math.PI/360),sx=sy*camera.aspect;
      const px=.5*innerHeight*devicePixelRatio*length/sy;
      const still=dam && dam.ages.breach<0;
      const distance=dam?38:113;
      const light=dam?1:1-.48*(1-smooth(clock.value,5.65,6.74));
      let first=-Infinity;
      // While the sight barrier is complete we only need the leader's position.
      if(!dam)for(let i=0;i<pigs.count;i++){
        if(fur[i*4+3]>.5) first=Math.max(first,p[i*16+14]);
      }
      const screened=drawField(camera,first,dam?.ages) && !dam && clock.value<=4.5;
      // Warm the packing path before the reveal. Skip sorting only behind an intact barrier.
      if(!screened || clock.value<.34){
        heads.fill(-1);
        for(let i=0;i<pigs.count;i++){
          const j=i*16+12,z=p[j+2];
          const skin=fur[i*4+3];
          if(skin===0 || skin===-1 || (dam && z<eye.z-20 && p[j+1]<.19)) continue;
          const dx=p[j]-eye.x,dy=p[j+1]+.071-eye.y,dz=z-eye.z;
          // Sightline at the wall plane, excluding the three open joints.
          if(still && z<-.57){
            const f=eye.z/-dz,through=eye.x+f*dx;
            if(eye.y+f*(dy+.21)<.88 && Math.abs(through)<11.8 && Math.abs(through)>3.25)continue;
          }
          const d=-m[2]*dx-m[6]*dy-m[10]*dz;
          if(d<-.2 || d>=distance || Math.abs(m[0]*dx+m[8]*dz)>d*sx+.31 ||
              Math.abs(m[1]*dx+m[5]*dy+m[9]*dz)>d*sy+.31) continue;
          const slot=Math.max(0,Math.floor(d*2));
          depth[i]=d;next[i]=heads[slot];heads[slot]=i;
        }
        for(let slot=0;slot<heads.length;slot++) for(let i=heads[slot];i!==-1;i=next[i]){
          const j=i*16+12,k=i*4,s=fur[k+2];
          const width=px*fur[k+1]*(.91+.18*s)/Math.max(.03,depth[i]);
          const set=width>255 && close.count<close.capacity?close:
            width>98 && near.count<near.capacity?near:width>43 && mid.count<mid.capacity?mid:
            !dam || (width>21 && far.count<far.capacity)?far:horizon;
          const o=set.count++*12,a=set.data;
          a[o]=p[j];a[o+1]=p[j+1];a[o+2]=p[j+2];a[o+3]=fur[k+1];
          a[o+4]=h[k];a[o+5]=1;a[o+6]=fur[k]+Math.round(h[k+3]*64);a[o+7]=h[k+2];
          const exposure=fur[k+3];
          a[o+8]=h[k+1];
          a[o+9]=s;a[o+10]=0;
          a[o+11]=exposure>.5?(.91+.08*(s*31%1))*exposure*light:.47;
        }
      }
      for(const pack of packs){
        if(screened) pack.count=0;
        pack.time.value=clock.value;
        pack.submit();
      }
    }
  };
}
