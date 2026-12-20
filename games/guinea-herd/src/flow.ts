import * as THREE from 'three';
import type {giantStride} from './gait.ts';
import {batch,length} from './batch.ts';

// Inverse of Pose.Normal. Decode the table only once, not for every animal per frame.
const normals=new Float32Array(16384*3);
const downhill=new Float32Array(16384);
for (let i=0;i<16384;i++){
  const a=(i&127)/63.5-1, b=(i>>7)/63.5-1;
  const z=1-Math.abs(a)-Math.abs(b);
  const x=z<0?Math.sign(a)*(1-Math.abs(b)):a;
  const y=z<0?Math.sign(b)*(1-Math.abs(a)):b;
  const d=1/Math.sqrt(x*x+y*y+z*z);
  downhill[i]=Math.atan2(x,y*z*d);
  normals[i*3]=x*d; normals[i*3+1]=y*d; normals[i*3+2]=z*d;
}

export function formation(scene: THREE.Scene,centre: THREE.Vector3,capacity: number,stride:ReturnType<typeof giantStride>,budget:{left:number}){
  const course=new THREE.Vector3(0,0,1),clock={value:0},seal={value:0},motion={course,clock,seal};
  const [outer,inner]=globalThis.surfaceCounts.split(',').map(n=>Math.min(capacity,Math.max(1,Number(n))));
  // Until the skin closes, both layers can occupy the same LOD.
  const total=Math.min(capacity,outer+inner);
  const far=batch(scene,centre,0,total,false,motion);
  const middle=batch(scene,centre,1,total,false,motion);
  const near=batch(scene,centre,2,total,false,motion);
  const lining=batch(scene,centre,'lining',inner);
  const recessed=batch(scene,centre,1,total,false,motion,false,true);
  const scales=globalThis.surfaceScales.split(',').map(Number);
  const smallEye=centre.z===1;
  const size=centre.z;
  const eyeBuffers=new Array<Float32Array>(smallEye?outer:0).fill(far.data);
  const eyeOffsets=new Int32Array(smallEye?outer:0);
  let detail=0,eyeCount=0,fill=0;
  return {
    total,inner,
    begin(dx: number,dz: number,now: number,travel: number,complete: boolean,progress:number) {
      seal.value=progress;
      // Grow the gap filler inside the already darkened coat in the last 90 ms.
      const t=Math.min(1,Math.max(0,(progress-.7)/.3));
      fill=t*t*(3-2*t);
      detail=complete ? Math.min(1,detail+.167) : 0;
      eyeCount=0;
      course.set(dx,course.y+.2*(Math.min(1,travel*8)-course.y),dz);
      clock.value=now*.001;
    },
    add(code: number,x: number,y: number,z: number,eye: THREE.Vector3,px: number,
        family: number,seed: number,brightness: number,threshold: number,settle: number) {
      const part=code&15, j=3*((code>>4)&16383);
      const nx=course.z*normals[j]+course.x*normals[j+2];
      const ny=normals[j+1], nz=course.z*normals[j+2]-course.x*normals[j];
      const vx=eye.x-x, vy=eye.y-y, vz=eye.z-z;
      const facing=nx*vx+ny*vy+nz*vz;
      const backing=part>=7 && part<=10;
      const leg=part===14 || part===6;
      const axis=(x-centre.x)*course.x+(z-centre.y)*course.z;
      const height=y/size;
      if(leg){
        // Only the deeply hidden arc can be dropped on a closed, moving leg.
        if(part===14 && seal.value===1 && facing<0 && facing*facing>.55*(vx*vx+vy*vy+vz*vz)) return;
        // Foot yaw, lateral travel and lift are already in the rider positions.
        const root=part===6?0:Math.min(1,Math.max(0,(height-.25)/1.12));
        if(part===6) y+=.036*size-.061;
        y+=size*stride.heave*root;
      }
      // The far side can still support a visible climber on the open shell.
      if (!leg && part!==2 && part!==8 && facing<0 && seal.value>.33*seed){
        // Keep the grazing-angle cheeks behind the small nose and lip.
        const guard=axis>2.65*size ? .48 : backing ? .16 : 0;
        if(facing*facing>guard*(vx*vx+vy*vy+vz*vz)) return;
      }
      // Apply after the eye fit (which uses rest coordinates) on the outer layer.
      const bob=leg ? 0 : size*seal.value*(stride.heave+stride.nod*Math.min(1,Math.max(0,axis/size-1)));
      if (backing && part!==8 && fill>0) {
        const a=lining.data,o=lining.count++*12;
        a[o]=x; a[o+1]=y+bob; a[o+2]=z; a[o+3]=fill;
        a[o+4]=nx; a[o+5]=ny; a[o+6]=nz;
        a[o+7]=((code>>18)-31.5)*(Math.PI/126);
        a[o+8]=family; a[o+9]=seed; a[o+10]=part; a[o+11]=brightness;
        if(seal.value===1) return;
      }
      // The curled ear has an exposed underside. Retain small backs there.
      const scale=part===8 ? .69 : backing ? (part===7 ? 1 : part===9 ? .52 : .4)*(1-.7*fill) :
        part===14 ? scales[14]*(.76+.24*Math.min(1,height/.74)) : scales[part];
      const pixels=px*length*scale;
      // Introduce the high-detail geometry over six frames when the camera cuts in.
      const dest=pixels*threshold>75 && part!==8 && (part<11 || leg) && (backing || seed<detail) && budget.left>=near.triangles?near:
        (pixels>=30 || pixels*threshold>28) && budget.left>240000 ?
          (seal.value===1 && (part===8 || (part>=11 && part<=13)) ? recessed : middle) : far;
      budget.left-=dest.triangles-far.triangles;
      const o=dest.count++*12, a=dest.data;
      let turn=((code>>18)-31.5)*(Math.PI/126)+settle*(seed-.5)*.52;
      if(part===1 || (part>=11 && part<=13)) turn+=Math.PI;
      if(part===14){
        const root=Math.min(1,Math.max(0,(height-.45)/.85));
        const down=downhill[j/3];
        turn+=down+root*((down<0?-2.74:2.74)-down);
      }
      if(backing) turn+=(seed-.5)*1.36;
      // Seat tucked animals on the lower flank while the next row is missing.
      // Ease the visual offset out before returning to the exact closed pose.
      if(part>=11 && part<=13 && ny<0 && seal.value<1){
        const open=1-seal.value*seal.value*(3-2*seal.value);
        const lean=open*Math.min(1,-2*ny);
        const shift=.1*normals[j]*lean;
        y-=.042*lean;
        x+=course.z*shift;
        z-=course.x*shift;
      }
      if (smallEye && part===3) {
        // Project the offset from the eye centre onto the two cheek tangents.
        // Shell uses u=.112 on a 5.97 m body, with a .054 m rim offset along the normal.
        const lateral=normals[j], axial=normals[j+2];
        const span=Math.sqrt(1-axial*axial);
        const along=((x-centre.x)*course.x+(z-centre.y)*course.z-.388*5.97-.054*axial)/span;
        const across=((1.87+.054*ny-y)*span-ny*axial*along)/lateral;
        const rim=along*along+across*across>.13*.13;
        if (rim) turn=Math.atan2(along,-across);
        eyeBuffers[eyeCount]=a;
        eyeOffsets[eyeCount++]=rim?o:~o;
      }
      a[o]=x; a[o+1]=y+bob; a[o+2]=z; a[o+3]=scale;
      a[o+4]=nx; a[o+5]=ny; a[o+6]=nz; a[o+7]=turn;
      a[o+8]=family; a[o+9]=seed; a[o+10]=part; a[o+11]=brightness;
    },
    fitEyes(){
      // Keep the same spacing floor as Surface.TryPlace after a rim animal turns.
      // The normal's length carries foreshortening without adding an instance stream.
      const pitch=.553*length*scales[3];
      for(let i=0;i<eyeCount;i++){
        const a=eyeBuffers[i],o=eyeOffsets[i];
        if(o<0) continue;
        let d2=pitch*pitch;
        for(let k=0;k<eyeCount;k++){
          if(k===i) continue;
          const b=eyeBuffers[k],j=eyeOffsets[k]<0?~eyeOffsets[k]:eyeOffsets[k];
          d2=Math.min(d2,(a[o]-b[j])**2+(a[o+1]-b[j+1])**2+(a[o+2]-b[j+2])**2);
        }
        const fit=Math.sqrt(d2)/pitch;
        a[o+4]*=fit; a[o+5]*=fit; a[o+6]*=fit;
      }
    },
    reset(){
      far.count=middle.count=near.count=lining.count=recessed.count=eyeCount=0;
      detail=0;
      course.set(0,0,1);
    },
    submit(){
      this.fitEyes();
      far.submit(); middle.submit(); near.submit(); lining.submit(); recessed.submit();
    }
  };
}
