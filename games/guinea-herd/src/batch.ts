import * as THREE from 'three';
import {hull,liningVertex,liningFragment} from './packed.ts';
import {model} from './model.ts';
import type {Detail} from './model.ts';
import {vertexShader,fragmentShader,contactVertex,contactFragment} from './coat.ts';

const [w,h,l]=globalThis.pigDimensions.split(',').map(Number);
export const length=l;
const dimensions=new THREE.Vector3(w/.6,h/.48,l);

// Never compact in place: the bridge owns and reuses every source row.
export function batch(scene: THREE.Scene, centre: THREE.Vector3, detail: Detail | 'lining' | 'horizon',
    capacity: number, studio=false, riding?: {course: THREE.Vector3, clock: {value: number}, seal: {value: number}}, airborne=false, recessed=false) {
  const horizon=detail==='horizon',level=horizon?0:detail;
  const lining=level==='lining';
  const geometry=typeof level==='number'?model(level,!!riding,airborne,recessed,horizon):hull();
  const defines: Record<string,number>={};
  if (typeof level==='number' && level>=2) defines.CLOSE=1;
  if (level===0) defines.DISTANT=1;
  if (globalThis.valleyMode==='1') defines.VALLEY=1;
  if (airborne) defines.AIRBORNE=1;
  const feet=studio && globalThis.portraitView==='legs';
  if (feet) defines.LEGS=1;
  const time={value:0},seal=riding?.seal ?? {value:1};
  if (riding) defines.RIDER=1;
  const material=lining?new THREE.ShaderMaterial({
    vertexShader:liningVertex,fragmentShader:liningFragment,side:THREE.FrontSide,
    uniforms:{packedRadius:{value:Number(globalThis.packedRadius)}}
  }):new THREE.ShaderMaterial({
    vertexShader,fragmentShader,defines,side:!defines.CLOSE?THREE.FrontSide:THREE.DoubleSide,
    uniforms:{centre:{value:centre},dimensions:{value:dimensions},idleTime:time,seal,
      ...(riding ? {course:{value:riding.course},seconds:riding.clock} : {})}
  });
  const contact=new THREE.InstancedBufferGeometry();
  contact.setAttribute('position',new THREE.Float32BufferAttribute([
    -.38,.004,-.57, -.38,.004,.57, .38,.004,.57, .38,.004,-.57],3));
  contact.setAttribute('uv',new THREE.Float32BufferAttribute([-1,-1,-1,1,1,1,1,-1],2));
  contact.setIndex([0,1,2,0,2,3]);
  const shadow=new THREE.Mesh(contact,new THREE.ShaderMaterial({
    vertexShader:contactVertex,fragmentShader:contactFragment,defines:studio?{STUDIO:1}:defines.CLOSE?{PAWS:1}:defines.VALLEY?{RUNNER:1}:{},
    transparent:true,depthWrite:false,side:THREE.FrontSide,uniforms:{dimensions:{value:dimensions}}
  }));
  const data=new Float32Array(capacity*12);
  const buffer=new THREE.InstancedInterleavedBuffer(data,12);
  buffer.setUsage(THREE.DynamicDrawUsage);
  for (const [index,name] of ['origin','motion','markings'].entries()) {
    const attr=new THREE.InterleavedBufferAttribute(buffer,4,index*4);
    geometry.setAttribute(name,attr);
    contact.setAttribute(name,attr);
  }
  const mesh=new THREE.Mesh(geometry,material);
  mesh.frustumCulled=shadow.frustumCulled=false;
  scene.add(mesh);
  if (!horizon && !lining && !riding && !airborne && !feet && !(studio && (globalThis.portraitView==='run' || globalThis.portraitView==='walk'))) scene.add(shadow);
  let first=true;
  return {
    data, capacity, count:0,time,seal, triangles:geometry.index!.count/3+(horizon || lining || riding || airborne?0:2),
    submit(){
      // Exercise even unused LOD buffers and shader variants during the first frame.
      if (first && !this.count) {
        data[1]=-900;
        data[5]=1;
        if (riding) data[3]=data[10]=1;
        this.count=1;
      }
      first=false;
      mesh.visible=shadow.visible=this.count>0;
      geometry.instanceCount=this.count;
      contact.instanceCount=globalThis.wallMode==='1' && level===0 ? Math.min(640,this.count) : this.count;
      if (this.count) {
        buffer.clearUpdateRanges();
        buffer.addUpdateRange(0,this.count*12);
        buffer.needsUpdate=true;
      }
      this.count=0;
    }
  };
}
