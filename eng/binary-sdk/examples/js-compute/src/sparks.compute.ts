// 100,000 sparks around a pillar. Every exported function is one GPU kernel: it runs p.count times, i = 0, 1, 2, ...
// dev-game / build-game turn this file into sparks.compute.js (GLSL for the engine, WGSL for a browser).
import {vec3, add, sub, mul, dot, cross, length, normalize, fract, vec3At, setVec3, f32} from 'engine/compute';
import type {i32} from 'engine/compute';

interface Params { count: i32; dt: f32; time: f32; pullX: f32; pullZ: f32; pull: f32 }

const RADIUS = 0.8;

function hash(n: f32): f32 { let p = fract(n * 0.1031); p *= p + 33.33; p *= p + p; return fract(p); }
function noise(p: vec3, t: f32): vec3 {
  return vec3(Math.sin(p.y * 2.1 + t) + Math.cos(p.z * 1.7 - t), Math.sin(p.z * 1.9 + t * 0.7), Math.sin(p.x * 2.3 - t) + Math.cos(p.y * 1.3 + t));
}

// position: x y z, age (0..1) of each spark; velocity: x y z, 0
export function reset(i: i32, position: Float32Array, velocity: Float32Array, p: Params) {
  const a = hash(f32(i) + 1) * 2 * Math.PI, r = 1.0 + 1.6 * Math.sqrt(hash(f32(i) + 0.5));
  setVec3(position, i * 4, vec3(Math.cos(a) * r, hash(f32(i) + 0.25) * 3, Math.sin(a) * r));
  position[i * 4 + 3] = hash(f32(i) + 0.75);
  setVec3(velocity, i * 4, vec3(0));
}

export function step(i: i32, position: Float32Array, velocity: Float32Array, p: Params) {
  let x = vec3At(position, i * 4), v = vec3At(velocity, i * 4);
  const flat = vec3(x.x, 0, x.z), out = normalize(add(flat, vec3(1e-4, 0, 0)));
  let force = mul(cross(vec3(0, 1, 0), out), 2.4);                 // around the pillar
  force = add(force, mul(out, (1.6 - length(flat)) * 3), vec3(0, 0.9, 0), mul(noise(x, p.time), 0.9));
  const to = sub(vec3(p.pullX, 1, p.pullZ), x);
  force = add(force, mul(to, p.pull / (0.3 + dot(to, to))));       // to the pointer while a button is down
  v = mul(add(v, mul(force, p.dt)), Math.exp(-1.1 * p.dt));
  x = add(x, mul(v, p.dt));
  const r = length(vec3(x.x, 0, x.z));
  if (r < RADIUS) x = add(x, mul(out, RADIUS - r));                // not into the pillar
  let age = position[i * 4 + 3] + p.dt * (0.12 + 0.1 * hash(f32(i)));
  if (age > 1) { age = 0; x = vec3(x.x, 0.02, x.z); v = mul(v, 0.3); }
  setVec3(position, i * 4, x); position[i * 4 + 3] = age;
  setVec3(velocity, i * 4, v);
}
