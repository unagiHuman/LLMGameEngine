import {layout,overlay} from './journey.ts';
import {soundtrack} from './migrationSound.ts';
import {distant} from './distant.ts';
import * as THREE from 'three';
import type {EcsBridge} from '../js/engine/ecs.js';
import {crossing} from './crossing.ts';
import {batch} from './batch.ts';
import {canyon} from './canyon.ts';
import {meadow} from './range.ts';
import {livestock} from './stock.ts';

function control(ecs:EcsBridge){
  const held=new Set<string>();
  let music=true,sound=true,drag=false,x=0,y=0;
  const code=(e:KeyboardEvent)=>e.key==='Escape'?'Escape':e.key==='Enter'?'Enter':e.key==='['?'BracketLeft':e.key===']'?'BracketRight':e.code || (e.key===' '?'Space':e.key.startsWith('Arrow')?e.key:'Key'+e.key.toUpperCase());
  const key=(a:string,b:string)=>Number(held.has(a)||held.has(b));
  function send(pan=0,pitch=0,zoom=0,tap=''){
    ecs.request('driveRun',key('KeyD','ArrowRight')-key('KeyA','ArrowLeft'),key('KeyS','ArrowDown')-key('KeyW','ArrowUp'),
      pan,pitch,zoom,+drag,+(tap==='KeyR'),+(tap==='KeyH')+2*Number(held.has('KeyE'))+4*Number(held.has('Space'))+8*Number(tap==='KeyT')+16*Number(tap==='KeyC')+32*Number(tap==='BracketLeft')+64*Number(tap==='BracketRight')+128*Number(tap==='Enter')+256*Number(tap==='Escape')+512*Number(tap==='blur'));
  }
  window.addEventListener('keydown',e=>{const k=code(e);if(!held.has(k)){held.add(k);if(k==='KeyM')music=!music;else if(k==='KeyN')sound=!sound;else send(0,0,0,k);}});
  window.addEventListener('keyup',e=>{held.delete(code(e));send();});
  window.addEventListener('blur',()=>{held.clear();drag=false;send(0,0,0,'blur');});
  window.addEventListener('contextmenu',e=>e.preventDefault());
  window.addEventListener('pointerdown',e=>{if(e.button===2){drag=true;x=e.clientX;y=e.clientY;send();}});
  window.addEventListener('pointermove',e=>{
    if(drag){send((e.clientX-x)*.005,(e.clientY-y)*.004);x=e.clientX;y=e.clientY;}
  });
  window.addEventListener('pointerup',()=>{drag=false;send();});
  window.addEventListener('wheel',e=>send(0,0,Math.sign(e.deltaY)*.5));
  const draw=overlay(),listen=typeof AudioContext==='function'?soundtrack():null;
  const prefs={best:Number((globalThis as {migrationBest?:string}).migrationBest||0),auto:true,gain:1,beat:-1,
    energy:8,hidden:0,music:true,sound:true,fx:640,fy:370};
  let last=0,award=-1;
  return (a:Float32Array,automatic:boolean,gain:number,visibility:number,energy:number,fx:number,fy:number)=>{
    const n=a[0],t=a[1];
    prefs.music=music;prefs.sound=sound;prefs.auto=automatic;prefs.gain=gain;prefs.hidden=visibility;prefs.energy=energy;
    if(a[11]===3)prefs.best=Math.max(prefs.best,n);
    if(n<last || !t){prefs.beat=-1;award=-1;}
    if(last && n>last && [10000,40000,60000,80000,100000].some(v=>last<v && n>=v))prefs.beat=t;
    last=n;
    if(a[28]!==award){
      prefs.fx=Math.max(70,Math.min(1210,fx));prefs.fy=Math.max(183,Math.min(530,fy));award=a[28];
    }
    listen?.(a,music,sound);
    draw(layout(a,prefs));
  };
}

export function run(scene:THREE.Scene,ecs:EcsBridge){
  const camera=new THREE.PerspectiveCamera(55,innerWidth/innerHeight,.06,320);
  const source=(kind:number,attributes:string[])=>ecs.define(kind,{
    instanced:true,geometry:new THREE.BufferGeometry(),material:new THREE.ShaderMaterial(),attributes
  });
  const pigs=source(0,['fur','heading','stride']),grass=source(1,['field']),stock=source(2,['motion','life']),guide=source(3,['camera','play','skill','river','launch','basePoint','eye']);
  const stones=source(4,['spin','block']);
  const ui=source(5,['page','route','food','events','sounds']);
  const attrs=['page','route','food','events','sounds'].map(k=>ui.geometry.getAttribute(k).array as Float32Array);
  const sample=new Float32Array(31);
  const state=(name:string)=>guide.geometry.getAttribute(name).array as Float32Array;
  const lens=state('eye'),skill=state('skill'),river=state('river'),launch=state('launch'),base=state('basePoint');
  const stride=pigs.geometry.getAttribute('stride').array;
  const p=pigs.instanceMatrix.array,h=pigs.geometry.getAttribute('heading').array,fur=pigs.geometry.getAttribute('fur').array;
  const lead=guide.instanceMatrix.array,rig=guide.geometry.getAttribute('camera').array,play=guide.geometry.getAttribute('play').array;
  const origin=new THREE.Vector3(0,0,1),clock={value:0};
  const low=globalThis.runQuality==="low";
  const close=batch(scene,origin,2,low?6:600),mid=batch(scene,origin,1,low?346:5000),far=batch(scene,origin,0,low?3270:20000),tiny=batch(scene,origin,'horizon',6050);
  const dots=distant(scene),follow=Number(globalThis.followPig??-1);
  const firstLandscape=scene.children.length;
  const land=meadow(scene,grass.geometry.getAttribute('field').array,clock);
  canyon(scene,true);
  const flock=livestock(scene,stock,clock);
  const pass=crossing(scene,clock,stones);
  const landscape=scene.children.slice(firstLandscape) as THREE.Mesh[];
  // Reserve two triangles per visible animal first. Spend the remainder in
  // depth order, accounting for contact shadows and the actual scenery.
  let density=1;
  const hud=typeof window==='undefined'?null:control(ecs);
  // Follow the changing support over several ticks. Never lag behind a landing.
  let previous=-1,oldCount=0,raise=0,flank=0;
  const heights=new Float32Array(100000),sidestep=new Float32Array(100000);
  const bins=new Int32Array(160),next=new Int32Array(100000);
  return {
    camera,
    resize(){camera.aspect=innerWidth/innerHeight;camera.updateProjectionMatrix();},
    update(){
      ecs.update();
      const n=pigs.count,t=clock.value=attrs[0][0]===0?attrs[0][1]:play[0],angle=rig[0],x=lead[12],z=lead[14],y=lead[13];
      const bridge=skill[0]===1,ball=skill[0]===2;
      const dt=t-previous,blend=dt>0 && dt<.1 && !ball && !bridge && !launch[1]?1-Math.exp(-23*dt):1;
      for(let i=0;i<n;i++){
        const y=p[16*i+13],delta=y-heights[i];
        heights[i]=i>=oldCount || Math.abs(delta)>1.25?y:
          y-Math.min(stride[i*4+3],Math.max(-.064,delta*(1-blend)));
      }
      previous=t;oldCount=n;


      const tilt=Math.PI/15+rig[1],flat=Math.cos(tilt);
      camera.position.set(lens[0],lens[1],lens[2]);
      camera.up.set(0,1,0);
      camera.lookAt(lens[0]+Math.sin(angle)*flat,lens[1]-Math.sin(tilt),lens[2]-Math.cos(angle)*flat);
      camera.fov=58;
      if(follow>=0 && follow<n && !ball && !bridge){
        const j=follow*16+12,k=4*follow;
        if(!flank || dt<0)flank=(p[j]-x)*Math.cos(angle)+(p[j+2]-z)*Math.sin(angle)<0?-1:1;
        const alpha=h[k]+angle-Math.atan2(launch[2],-launch[3]);
        const ux=flank*Math.cos(alpha),uz=flank*Math.sin(alpha);
        let block=0;
        for(let l=12;l<16*n;l+=16){
          const dx=p[l]-p[j],dz=p[l+2]-p[j+2],depth=dx*ux+dz*uz;
          if(depth>.06 && depth<.78 && Math.abs(dx*uz-dz*ux)<.14)
            block=Math.max(block,Math.min(.34,(p[l+1]-heights[follow]+.085)*.72/depth));
        }
        raise+=(block-raise)*(1-Math.exp(-5*Math.min(.1,Math.max(0,dt))));
        camera.position.set(p[j]+.72*ux,heights[follow]+.118+rig[1]+raise,p[j+2]+.72*uz);
        camera.lookAt(p[j],heights[follow]+.066,p[j+2]);camera.fov=29;
      }
      camera.updateProjectionMatrix();camera.updateMatrixWorld();
      const eye=camera.position,m=camera.matrixWorldInverse.elements,sy=Math.tan(camera.fov*Math.PI/360),sx=sy*camera.aspect;
      function view(x:number,y:number,z:number,r:number){
        x-=eye.x;y-=eye.y;z-=eye.z;
        const d=-m[2]*x-m[6]*y-m[10]*z;
        return d< -r || Math.abs(m[0]*x+m[4]*y+m[8]*z)>d*sx+1.6*r ||
          Math.abs(m[1]*x+m[5]*y+m[9]*z)>d*sy+1.5*r?-1:Math.max(0,d);
      }
      function obstructs(px:number,py:number,pz:number,r:number){
        const a=px-eye.x,b=py-eye.y,c=pz-eye.z;
        const d=-m[2]*a-m[6]*b-m[10]*c;
        if(d< -r || d>Math.hypot(x-eye.x,y-eye.y,z-eye.z)-.35)return false;
        return a*a+b*b+c*c-d*d<r*r;
      }
      sample[0]=n;sample[1]=play[0];sample[2]=z;sample[3]=play[1];sample[4]=skill[0];
      sample[5]=launch[0];sample[6]=river[2];sample[7]=launch[1];
      const pose=ui.instanceMatrix.array;
      for(let k=0;k<3;k++)sample[8+k]=pose[12+k];
      for(let k=0;k<5;k++)sample.set(attrs[k],11+4*k);
      const dx=sample[8]-eye.x,dy=sample[9]-eye.y,dz=sample[10]-eye.z;
      const depth=Math.max(.2,-m[2]*dx-m[6]*dy-m[10]*dz);
      hud?.(sample,rig[3]>.5,rig[2],play[3],skill[2],
        640+640*(m[0]*dx+m[4]*dy+m[8]*dz)/(depth*sx),360-360*(m[1]*dx+m[5]*dy+m[9]*dz)/(depth*sy));
      pass(x,y,z,skill,river,base,launch,obstructs,sample[18],sample[25]);
      land(camera,view,stock,x,z,ball?skill[3]:0,y,sample[11]===0?1:sample[14]*Math.max(0,1-play[0]*1.8));flock(view,obstructs);
      let budget=3500000-2400; // first submission of empty buffers
      for(const mesh of landscape){
        if(!mesh.visible)continue;
        const g=mesh.geometry as THREE.InstancedBufferGeometry;
        budget-=(g.index!.count/3)*(g.instanceCount??1);
      }
      bins.fill(-1);
      let visible=0;
      for(let i=0;i<n;i++){
        const j=16*i+12,k=i*4;
        if(fur[k+1]<.02 || fur[k+3]<=.01)continue;
        const dx=p[j]-eye.x,dz=p[j+2]-eye.z;
        // Guard the interpolated pose during manual orbits. Part to the
        // nearest side of the sightline without sinking feet into the ground.
        let shift=0;
        if(follow<0 && dx*dx+dz*dz<.49){
          const dy=heights[i]+.06-eye.y,side=dx*m[0]+dz*m[8];
          const gap=.42-dy*dy-dx*dx-dz*dz;
          if(gap>0)shift=(side<0?-1:1)*(Math.sqrt(gap+side*side)-Math.abs(side));
        }
        sidestep[i]=shift;
        const d=view(p[j]+m[0]*shift,heights[i]+.06,p[j+2]+m[8]*shift,.17);
        if(d<0 || d>=80)continue;
        visible++;const b=d*2|0;next[i]=bins[b];bins[b]=i;
      }
      budget-=visible*2;
      const demand=Math.min(1,Math.sqrt(9000/Math.max(1,visible)));
      density+=(demand-density)*(dt>0 && dt<.15?1-Math.exp(-dt*3):1);
      const nearLimit=low?3:14,midLimit=low?23:40*density,farLimit=low?39:120*density;
      const midCount=Math.floor(mid.capacity*(.58+.42*density));
      const farCount=Math.floor(far.capacity*density);
      for(let b=0;b<bins.length;b++)for(let i=bins[b];i>=0;i=next[i]){
        const pack=(b<nearLimit || i===follow) && close.count<close.capacity-(follow>=0 && i!==follow?1:0) && budget>=close.triangles?close:
          b<midLimit && mid.count<midCount && budget>=mid.triangles?mid:
          b<farLimit && far.count<farCount && budget>=far.triangles?far:tiny;
        if(pack.count>=pack.capacity || budget<pack.triangles){
          const o=dots.count++*8,k=i*4,j=i*16+12,a=dots.data;
          a[o]=p[j]+m[0]*sidestep[i];a[o+1]=heights[i];a[o+2]=p[j+2]+m[8]*sidestep[i];a[o+3]=fur[k+1];
          a[o+4]=Math.sin(h[k]);a[o+5]=-Math.cos(h[k]);a[o+6]=h[k+1];a[o+7]=fur[k+3];
          continue;
        }
        budget-=pack.triangles-2;
        const a=pack.data,o=12*pack.count++,k=i*4,j=i*16+12;
        a[o]=p[j]+m[0]*sidestep[i];a[o+1]=heights[i];a[o+2]=p[j+2]+m[8]*sidestep[i];a[o+3]=fur[k+1]*1.097;
        const heading=h[k];
        a[o+4]=Math.sin(heading);a[o+5]=-Math.cos(heading);a[o+6]=fur[k]+Math.round(Math.max(-.23,Math.min(.23,h[k+3]))*64)+32*Math.round(stride[k+1]*40);a[o+7]=h[k+2];
        a[o+8]=h[k+1];a[o+9]=fur[k+2];a[o+10]=Math.round(stride[k+2]*48)+Math.min(.99,stride[k]*.5);a[o+11]=fur[k+3]*(.82+.16*fur[k+2]);
      }
      dots.submit();
      for(const pack of [close,mid,far,tiny]){pack.time.value=t;pack.submit();}
    }
  };
}
