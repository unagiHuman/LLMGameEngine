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
    request(name: 'drive', x: number, z: number, toggle: number): void;
  }
}
