declare var runQuality:string | undefined;
declare var runMode:string | undefined, outcrops:string;
declare var wallMode: string | undefined;
declare var valleyMode: string | undefined;
declare var pigCapacity: string, packedRadius: string, surfaceScales: string, surfaceCounts: string;
declare var pigDimensions: string, pigProfile: string, herdSize: string, mapSize: string;
declare var demoMode: string, groundView: string, giantView: string;
declare var portraitView: 'side' | 'front' | 'top' | 'quarter' | 'run' | 'walk' | 'legs' | undefined;

declare module '*/js/engine/ecs.js' {
  import type { BufferGeometry, InstancedMesh, ShaderMaterial } from 'three';
  export class EcsBridge {
    define(kind: number, options: {
      instanced: true; geometry: BufferGeometry; material: ShaderMaterial; attributes: string[];
    }): InstancedMesh;
    update(): void;
    request(name:'driveRun',x:number,z:number,yaw:number,pitch:number,zoom:number,drag:number,reset:number,hide:number):void;
    request(name: 'drive', x: number, z: number, toggle: number): void;
  }
}
declare var followPig:string | undefined, riverData:string;
