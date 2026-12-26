// Types of 'engine/compute' for an editor or tsc: "paths": {"engine/compute": ["<EngineSdk>/tools/compute/compute.d.ts"]}.
// The build does not need them (it checks the kernels itself).

// ---- the kernel language (*.compute.ts)
export type f32 = number;
export type i32 = number;
/** An Int32Array that many runs of a kernel add to at once (atomicAdd). */
export type AtomicI32 = Int32Array;
type Letters = {2: 'x' | 'y'; 3: 'x' | 'y' | 'z'; 4: 'x' | 'y' | 'z' | 'w'};
type Vector<N extends 2 | 3 | 4> = {readonly size: N} & {readonly [K in Letters[N]]: f32}
  & {readonly [K in `${Letters[N]}${Letters[N]}`]: vec2}
  & {readonly [K in `${Letters[N]}${Letters[N]}${Letters[N]}`]: vec3}
  & {readonly [K in `${Letters[N]}${Letters[N]}${Letters[N]}${Letters[N]}`]: vec4};
/** Vectors are values: make a new one instead of changing a member. */
export interface vec2 extends Vector<2> { }
export interface vec3 extends Vector<3> { }
export interface vec4 extends Vector<4> { }
type V = vec2 | vec3 | vec4;
export function vec2(...c: (f32 | V)[]): vec2;
export function vec3(...c: (f32 | V)[]): vec3;
export function vec4(...c: (f32 | V)[]): vec4;
type Fold = {<T extends V>(a: T, ...b: (T | f32)[]): T; <T extends V>(a: f32, b: T, ...c: (T | f32)[]): T};
export const add: Fold, sub: Fold, mul: Fold, div: Fold;
type Unary = {<T extends V>(a: T): T; (a: f32): f32};
export const neg: Unary, floor: Unary, ceil: Unary, fract: Unary, abs: Unary, sign: Unary, sin: Unary, cos: Unary, exp: Unary, sqrt: Unary;
type Binary = {<T extends V>(a: T, b: T | f32): T; (a: f32, b: f32): f32};
export const min: Binary, max: Binary;
export function clamp<T extends V>(x: T, a: T | f32, b: T | f32): T;
export function clamp(x: f32, a: f32, b: f32): f32;
export function mix<T extends V>(a: T, b: T, t: T | f32): T;
export function mix(a: f32, b: f32, t: f32): f32;
export function dot<T extends V>(a: T, b: T): f32;
export function distance<T extends V>(a: T, b: T): f32;
export function length(a: V): f32;
export function normalize<T extends V>(a: T): T;
export function cross(a: vec3, b: vec3): vec3;
export function pow(a: f32, b: f32): f32;
export function step(edge: f32, x: f32): f32;
export function smoothstep(a: f32, b: f32, x: f32): f32;
export function f32(x: i32): f32;
/** Cuts the fraction off. */
export function i32(x: f32): i32;
export function vec2At(a: Float32Array, i: i32): vec2;
export function vec3At(a: Float32Array, i: i32): vec3;
export function vec4At(a: Float32Array, i: i32): vec4;
export function setVec3(a: Float32Array, i: i32, v: vec3): void;
export function setVec4(a: Float32Array, i: i32, v: vec4): void;
export function atomicAdd(a: AtomicI32, i: i32, v: i32): void;

// ---- running them (the page)
export interface Kernel {
  name: string; glsl: string; wgsl: string; js: Function;
  arrays: {name: string; type: 'f32' | 'i32' | 'atomic'; write: boolean}[]; params: [string, 'f32' | 'i32'][];
}
type ComputeBuffer = object;
type BufferSet = Record<string, ComputeBuffer>;
type Params = {count: number} & Record<string, number>;
export interface Compute {
  readonly name: 'engine' | 'webgpu';
  readonly errors: string[];
  buffer(array: Float32Array | Int32Array | Uint32Array): ComputeBuffer;
  write(buffer: ComputeBuffer, array: ArrayBufferView): void;
  read<T extends ArrayBufferView>(buffer: ComputeBuffer, out: T): Promise<T>;
  share(buffer: ComputeBuffer, attribute: object): void;
  free(buffer: ComputeBuffer): void;
  dispose(): void;
  kernel(kernel: Kernel, buffers: BufferSet | BufferSet[]): Promise<(params: Params, set?: number) => void>;
}
export function computeOf(renderer: object): Compute;
