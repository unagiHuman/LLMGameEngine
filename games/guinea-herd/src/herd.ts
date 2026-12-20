import {length} from './batch.ts';
import * as THREE from 'three';
import type {EcsBridge} from '../js/engine/ecs.js';
import {giantStride} from './gait.ts';
import {drawRows} from './rows.ts';

export function makeHerd(scene: THREE.Scene,ecs: EcsBridge) {
  const size=Number(globalThis.herdSize), capacity=Number(globalThis.pigCapacity);
  const centre=new THREE.Vector3(0,0,size);
  // These two are views of shared memory only. Neither is added to the scene.
  const source=(kind: number,attributes: string[])=>ecs.define(kind,{
    instanced:true,geometry:new THREE.BufferGeometry(), material:new THREE.ShaderMaterial(), attributes
  });
  const pigs=source(0,['fur','heading']), boss=source(1,['lead','soleX','soleY','soleZ','stride']);
  const positions=pigs.instanceMatrix.array;
  const fur=pigs.geometry.getAttribute('fur').array, heading=pigs.geometry.getAttribute('heading').array;
  const matrix=boss.instanceMatrix.array, lead=boss.geometry.getAttribute('lead').array;
  const soleX=boss.geometry.getAttribute('soleX').array, soleY=boss.geometry.getAttribute('soleY').array;
  const soleZ=boss.geometry.getAttribute('soleZ').array, gait=boss.geometry.getAttribute('stride').array;
  const growth={value:0};
  const variants=new Float32Array(capacity*4);
  let key=351;
  const noise=()=>((key=Math.imul(key,1664525)+1013904223>>>0)/4294967296);
  for (let i=0;i<variants.length;i+=4) {
    variants[i]=.88+.24*noise();
    variants[i+1]=noise();
    variants[i+2]=.89+.20*noise();
    variants[i+3]=.92+.16*noise();
  }
  const stride=giantStride();
  const draw=drawRows(scene,centre,capacity,positions,fur,heading,variants,stride);
  const marker=new THREE.Group();
  const amber=new THREE.MeshBasicMaterial({color:0xffd05b,side:THREE.DoubleSide});
  const ring=new THREE.Mesh(new THREE.RingGeometry(.55,.61,48),amber);
  ring.rotation.x=-Math.PI/2;
  const arrow=new THREE.Mesh(new THREE.ConeGeometry(.16,.23,5),amber);
  arrow.rotation.z=Math.PI;
  marker.add(arrow,ring);
  const shadow=new THREE.Mesh(new THREE.PlaneGeometry(4.9*size,7.6*size),new THREE.ShaderMaterial({
    transparent:true,depthWrite:false,
    uniforms:{growth,rh:{value:stride.feet[0]},rf:{value:stride.feet[1]},lh:{value:stride.feet[2]},lf:{value:stride.feet[3]}},
    vertexShader:`
      varying vec2 point;
      void main(){
        point=uv*2.-1.;
        gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);
      }`,
    fragmentShader:`
      varying vec2 point;
      uniform float growth;
      uniform vec3 rh,rf,lh,lf;
      float contact(vec2 p,vec3 foot,float len){
        vec2 d=(p-foot.xz)/vec2(.43,len);
        return (1.-smoothstep(.03,1.,dot(d,d)))*(1.-smoothstep(0.,.24,foot.y));
      }
      void main(){
        vec2 p=point*vec2(2.45,-3.8);
        float width=2.24-.54*smoothstep(-.8,2.8,p.y);
        vec2 d=vec2(p.x/width,max(abs(p.y)-1.42,0.)/2.35);
        float paws=max(max(contact(p,rh,.76),contact(p,lh,.76)),
                       max(contact(p,rf,.54),contact(p,lf,.54)));
        float alpha=(.56-.12*smoothstep(.2,3.3,p.y))*(1.-smoothstep(.015,1.,dot(d,d)));
        // The four bases darken first, then the widening trunk joins them.
        float coverage=smoothstep(0.,1.,growth);
        float spread=1.-smoothstep(.06+.94*coverage,1.06,dot(d,d));
        float shade=mix(alpha*spread*coverage,.91*smoothstep(0.,.68,growth),paws);
        gl_FragColor=vec4(.12,.10,.08,shade);
      }`
  }));
  scene.add(marker,shadow);
  let oldX=0,oldZ=0,phase=0,first=true;
  const low=globalThis.groundView==='1';
  return {pigs,matrix,lead,update(now: number,camera: THREE.PerspectiveCamera){
    const mode=lead[2], x=matrix[12], z=matrix[14];
    centre.set(x,z,size);
    // Submit the giant shadow outside the frustum once to prepare its pipeline.
    growth.value=lead[3];
    for(let i=0;i<4;i++) stride.feet[i].set(soleX[i],soleY[i],soleZ[i]);
    shadow.visible=growth.value>0 || first;
    shadow.frustumCulled=!first;
    shadow.position.set(x,growth.value>0 ? .006 : -900,z);
    first=false;
    shadow.rotation.set(-Math.PI/2,Math.atan2(lead[0],lead[1]),0,'YXZ');
    const distance2=(camera.position.x-x)**2+camera.position.y**2+(camera.position.z-z)**2;
    marker.visible=!low && distance2>16 && camera.position.y>.65 && (mode===0 || mode===3);
    marker.position.set(x,.008,z);
    arrow.position.y=.72+.05*Math.sin(now*.006);
    marker.scale.setScalar(Math.max(1,camera.position.y*.045));

    camera.updateMatrixWorld();
    const travel=Math.hypot(x-oldX,z-oldZ);
    oldX=x; oldZ=z;
    stride.advance(gait[0],now*.001,mode===2,travel>.00001 || Math.abs(gait[1])>.00001);
    const span=.42*2.6*length+.078*4;
    phase=(phase+travel/span)%1;
    const invDir=Math.pow(Math.max(1e-8,lead[0]*lead[0]+lead[1]*lead[1]),-.5);
    const dx=lead[0]*invDir, dz=dx===0 && lead[1]===0?1:lead[1]*invDir;
    draw(camera,pigs.count,mode,now,x,z,dx,dz,phase,travel);
  }};
}
