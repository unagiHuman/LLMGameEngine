import * as THREE from 'three';
import {batch,length} from './batch.ts';
import type {giantStride} from './gait.ts';
import {formation} from './flow.ts';

type Rows={positions:Float32Array,fur:Float32Array,heading:Float32Array,
  joined:Float32Array,arrived:Float64Array};

function depth(m: Float64Array,p: Float32Array,j: number) {
  const x=p[j],y=p[j+1]+.07,z=p[j+2];
  const d=-(m[2]*x+m[6]*y+m[10]*z+m[14]);
  if(d<-.28 || Math.abs(m[0]*x+m[4]*y+m[8]*z+m[12])>d*m[16]+m[18] ||
      Math.abs(m[1]*x+m[5]*y+m[9]*z+m[13])>d*m[17]+m[19]) return -1;
  return m[20]/Math.max(.01,d);
}

export function drawRows(scene: THREE.Scene,centre: THREE.Vector3,capacity: number,
    positions: Float32Array,fur: Float32Array,heading: Float32Array,variants: Float32Array,stride:ReturnType<typeof giantStride>){
  const far=batch(scene,centre,0,capacity+1), medium=batch(scene,centre,1,capacity+1);
  const near=batch(scene,centre,2,Math.min(1500,capacity+1)), close=batch(scene,centre,3,Math.min(64,capacity+1));
  // Reserve a far animal for every row, even before culling. Charge only upgrades.
  const budget={left:0};
  const packed=formation(scene,centre,capacity,stride,budget);
  const airFar=batch(scene,centre,0,capacity,false,undefined,true);
  const airMid=batch(scene,centre,1,capacity,false,undefined,true);
  const sets=[far,medium,near,close,airFar,airMid];
  const big=centre.z>2;
  const live:Rows={positions,fur,heading,joined:new Float32Array(capacity),arrived:new Float64Array(capacity)};
  const m=new Float64Array(22);
  const eye=new THREE.Vector3();
  const leader=new Float32Array(12);
  leader[3]=2.6; leader[9]=.069; leader[11]=1.08;

  function emit(r:Rows,i:number,px:number,lock:number,air:boolean,fine:boolean,moving:boolean){
    const k=i*4,j=i*16+12,p=r.positions,h=r.heading;
    const pixels=px*length*variants[k]*(1+.19*lock);
    const adjusted=pixels*variants[k+3];
    const middle=(adjusted>30 || (moving && pixels>=30)) && budget.left>240000;
    let dest=air ? (middle?airMid:airFar) : (middle?medium:far);
    if(fine && budget.left>=close.triangles && adjusted>204 && close.count<close.capacity) dest=close;
    else if(fine && budget.left>=near.triangles && adjusted>76 && near.count<near.capacity) dest=near;
    budget.left-=dest.triangles-far.triangles;
    const o=dest.count++*12,a=dest.data;
    a[o]=p[j]; a[o+1]=p[j+1]; a[o+2]=p[j+2]; a[o+3]=variants[k];
    a[o+4]=h[k]; a[o+5]=h[k+1]; a[o+6]=r.fur[k]; a[o+7]=h[k+2];
    // Phase occupies one turn. A signed whole-turn offset carries pitch.
    a[o+6]+=Math.round(h[k+3]*64);
    a[o+8]=r.fur[k+1]; a[o+9]=variants[k+1]; a[o+10]=lock; a[o+11]=variants[k+2];
  }

  function rider(r:Rows,i:number,px:number){
    const j=i*16+12,k=i*4,p=r.positions;
    const t=Math.min(1,(m[21]-r.arrived[i])*.005);
    const settle=(1-t)*Math.sin(9.42*t);
    packed.add(r.fur[k+3],p[j],p[j+1]+.06,p[j+2],eye,px,r.fur[k+1],
      variants[k+1],variants[k+2],variants[k+3],settle);
  }

  function walkRows(r:Rows,count:number){
    for(let i=0;i<count;i++){
      const px=depth(m,r.positions,i*16+12);
      if(px>0) emit(r,i,px,0,false,true,false);
    }
  }

  function movingRows(r:Rows,count:number){
    for(let i=0;i<count;i++){
      const k=i*4,code=r.fur[k+3];
      if(r.fur[k+2]>.5){r.joined[i]=-1;continue;}
      if(code>=1 && r.joined[i]<1) r.arrived[i]=m[21];
      r.joined[i]=Math.min(1,code);
      const px=depth(m,r.positions,i*16+12);
      if(px<0) continue;
      if(code>=1) rider(r,i,px);
      else emit(r,i,px,code,r.positions[i*16+13]>.08,true,true);
    }
  }

  function lockedRows(r:Rows,count:number){
    for(let i=0;i<count;i++){
      if(r.fur[i*4+2]>.5) continue;
      const px=depth(m,r.positions,i*16+12);
      if(px<0) continue;
      if(r.fur[i*4+3]>=1) rider(r,i,px);
      else emit(r,i,px,0,false,true,false);
    }
  }

  function burstRows(r:Rows,count:number,release:number){
    for(let i=0;i<count;i++){
      const px=depth(m,r.positions,i*16+12);
      if(px<0) continue;
      const k=i*4,seed=variants[k+1],launch=r.joined[i];
      const lock=Math.abs(launch)*Math.max(0,1-release/(4+4*seed));
      if(big && launch<0 && release<4 && seed*4>=release){
        const pixels=px*length*variants[k]*(1+.19*lock);
        if(pixels<30 && pixels*variants[k+3]<30) continue;
      }
      emit(r,i,px,lock,r.positions[i*16+13]>.08,seed*8<release,true);
    }
  }

  // Independent inputs, including arrival history. Reuse only the private draw
  // destinations and discard their counts before writing the first live row.
  const n=Math.min(4096,capacity);
  const sample:Rows={positions:new Float32Array(n*16),fur:new Float32Array(n*4),
    heading:new Float32Array(n*4),joined:new Float32Array(n),arrived:new Float64Array(n)};
  for(let i=0;i<n;i++){
    const k=i*4,j=i*16+12,part=1+Math.floor(i/3)%15;
    sample.positions[j]=i%17===0?200:variants[k+1]-.5;
    sample.positions[j+1]=i%5===0?0:variants[k+2];
    sample.positions[j+2]=i%31===0?1:-[.72,1.48,3.6,7,12,24,59,110][i%8];
    sample.fur[k]=variants[k+1];
    sample.fur[k+1]=i%4;
    sample.fur[k+2]=i%11===0?1:0;
    sample.fur[k+3]=i%3===0 ? (32<<18)|(((i*359+4023)&16383)<<4)|part : i%3===1?.48:0;
    sample.heading[k]=.6; sample.heading[k+1]=-.8; sample.heading[k+2]=.84;
    sample.heading[k+3]=variants[k+1]-.5;
  }
  type State={locked:boolean,release:number};
  const state:State={locked:false,release:0}, rehearsal:State={locked:false,release:0};
  function dispatch(r:Rows,count:number,mode:number,s:State){
    s.release=mode===3?Math.min(8,s.release+1):0;
    if(mode===0) walkRows(r,count);
    else if(mode===3) burstRows(r,count,s.release);
    else if(mode===2 && s.locked) lockedRows(r,count);
    else movingRows(r,count);
    s.locked=mode===2;
  }
  let warmFrame=0;
  function clear(){
    for(const set of sets) set.count=0;
    packed.fitEyes();
    packed.reset();
  }
  function warm(){
    // Give each mode a fresh budget. The first close-ups can exhaust it
    // before any seated rows exercise the medium and recessed batches.
    const allowance=warmFrame%3===0?0:1700000;
    budget.left=allowance;
    m.fill(0); m[0]=m[5]=m[10]=1;
    m[16]=.81;m[17]=.43;m[18]=.37;m[19]=.32;m[20]=1410.23;m[21]=warmFrame*16.7;
    eye.set(6.16,2.84,2.34);
    dispatch(sample,n,0,rehearsal); clear();
    sample.joined.fill(0);
    budget.left=allowance;
    packed.begin(.6,.8,m[21],.013,false,0);
    dispatch(sample,n,1,rehearsal); clear();
    m[21]+=47.2;
    budget.left=allowance;
    packed.begin(.6,.8,m[21],.014,true,.82);
    dispatch(sample,n,2,rehearsal); clear();
    m[21]+=47.2;
    budget.left=allowance;
    packed.begin(.6,.8,m[21],.113,true,1);
    dispatch(sample,n,2,rehearsal);
    if(!big){
      // Feed both sides of the small eye rim threshold to the spacing pass.
      packed.add((32<<18)|((64*128+127)<<4)|3,centre.x+2.31636/.6,1.87,centre.y,
        eye,54.6,1,.2,1.07,.98,.035);
    }
    clear();
    budget.left=allowance;
    rehearsal.release=warmFrame%8;
    dispatch(sample,n,3,rehearsal); clear();
    warmFrame++;
  }

  const core=Math.max(0,Math.round(10000*centre.z**3)-packed.total);
  const lockedCredit=far.triangles*core-20*packed.inner;
  let completedAt=0;
  return function draw(camera:THREE.PerspectiveCamera,count:number,mode:number,now:number,
      x:number,z:number,dx:number,dz:number,phase:number,travel:number){
    if(warmFrame<12) warm();
    eye.set(camera.position.x,camera.position.y,camera.position.z);
    m.set(camera.matrixWorldInverse.elements);
    const sy=Math.tan(camera.fov*Math.PI/360),sx=sy*camera.aspect;
    m[16]=sx; m[17]=sy; m[18]=.28*Math.sqrt(1+sx*sx); m[19]=.28*Math.sqrt(1+sy*sy);
    m[20]=innerHeight*devicePixelRatio*.5/sy; m[21]=now;
    budget.left=5460000-far.triangles*count+(mode===2?lockedCredit:0);
    if(mode!==2){
      const pixels=m[20]*length*2.6/Math.max(.01,-m[2]*x-m[10]*z-m[14]);
      const dest=pixels>185?close:pixels>52?near:medium;
      leader[0]=x;leader[2]=z;leader[4]=dx;leader[5]=dz;leader[6]=phase;leader[7]=travel>.0001?4/(2.6*length):0;
      dest.data.set(leader);dest.count++;
    }
    const wasLocked=state.locked;
    if(mode!==2 || !wasLocked) completedAt=now;
    const progress=Math.min(1,Math.max(0,(now-completedAt)/300));
    packed.begin(dx,dz,now,travel,mode===2,progress);
    dispatch(live,count,mode,state);
    packed.submit();
    for(const set of sets){
      set.time.value=now*.001;
      set.seal.value=mode===1?0:1;
      set.submit();
    }
  };
}
