declare module 'three' {
  export const FrontSide: 0, DoubleSide: 2, DynamicDrawUsage: 35048;
  export const MathUtils: { smoothstep(x: number, min: number, max: number): number };
  export class Color { constructor(hex: number) }
  export class Vector3 {
    lerp(v:Vector3,t:number):this;
    constructor(x?: number, y?: number, z?: number);
    x: number; y: number; z: number;
    set(x: number, y: number, z: number): this;
    setScalar(value: number): this;
  }
  class Object3D {
    position: Vector3; scale: Vector3;
    rotation: {x: number; y: number; z: number; set(x: number,y: number,z: number,order?: string): void};
    visible: boolean; frustumCulled: boolean;
    add(...children: Object3D[]): this;
  }
  export class Group extends Object3D {}
  export class Scene extends Object3D { children: Object3D[]; background: Color | null }
  class Camera extends Object3D {
    up: Vector3;
    lookAt(x: number, y: number, z: number): void;
    updateProjectionMatrix(): void;
    updateMatrixWorld(): void;
    matrixWorldInverse: { elements: number[] };
  }
  export class PerspectiveCamera extends Camera {
    constructor(fov: number, aspect: number, near: number, far: number);
    fov: number; aspect: number;
  }
  export class OrthographicCamera extends Camera {
    constructor(left: number, right: number, top: number, bottom: number, near: number, far: number);
    left: number; right: number; top: number; bottom: number;
  }
  class BufferAttribute { array: Float32Array; count: number }
  export class Float32BufferAttribute extends BufferAttribute { needsUpdate: boolean; constructor(values: number[], size: number) }
  export class InstancedBufferAttribute extends BufferAttribute {
    constructor(values: Float32Array, size: number);
    setUsage(usage: typeof DynamicDrawUsage): this;
    clearUpdateRanges(): void;
    addUpdateRange(start: number, count: number): void;
    needsUpdate: boolean;
  }
  export class InstancedInterleavedBuffer {
    constructor(array: Float32Array, stride: number);
    setUsage(usage: typeof DynamicDrawUsage): this;
    clearUpdateRanges(): void;
    addUpdateRange(start: number, count: number): void;
    needsUpdate: boolean;
  }
  export class InterleavedBufferAttribute {
    constructor(buffer: InstancedInterleavedBuffer, size: number, offset: number);
    array: Float32Array; count: number;
  }
  export class BufferGeometry {
    index: BufferAttribute | null;
    setAttribute(name: string, attribute: BufferAttribute): this;
    getAttribute(name: string): BufferAttribute;
    setIndex(indices: number[]): this;
  }
  export class InstancedBufferGeometry extends BufferGeometry { instanceCount: number }
  export class PlaneGeometry extends BufferGeometry { constructor(width: number, height: number) }
  export class RingGeometry extends BufferGeometry { constructor(inner: number, outer: number, segments: number) }
  export class ConeGeometry extends BufferGeometry { constructor(radius: number, height: number, segments: number) }
  export class ShaderMaterial {
    constructor(options?: {
      vertexShader?: string; fragmentShader?: string; side?: typeof FrontSide | typeof DoubleSide;
      transparent?: boolean; depthWrite?: boolean; defines?: Record<string, number>;
      uniforms?: Record<string, {value: Vector3 | number}>;
    });
  }
  export class MeshBasicMaterial { constructor(options: {color: number; side: typeof DoubleSide}) }
  export class Mesh extends Object3D {
    constructor(geometry: BufferGeometry, material: ShaderMaterial | MeshBasicMaterial);
    geometry: BufferGeometry;
  }
  export class InstancedMesh extends Mesh { count: number; instanceMatrix: InstancedBufferAttribute }
  export class WebGLRenderer {
    constructor(options: {antialias: boolean});
    domElement: HTMLCanvasElement;
    setPixelRatio(ratio: number): void;
    setSize(width: number, height: number): void;
    setAnimationLoop(callback: (now: number) => void): void;
    render(scene: Scene, camera: Camera): void;
  }
}
