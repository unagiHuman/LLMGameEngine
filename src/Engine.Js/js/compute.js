// 'engine/compute': GPU compute for a three.js page, the same page on the engine and in a browser with WebGPU.
//   src/swarm.compute.ts   exported functions = kernels, in the kernel language (types: tools/compute/compute.d.ts of the SDK)
//   src/index.js           import {kernels} from './swarm.compute.js'; import {computeOf} from 'engine/compute';
// The build and the development session make swarm.compute.js. The kernels run as GLSL ES 3.10 on the engine's WebGL2
// context (ENGINE_compute) and as WGSL on three.js' WebGPU device. This file is unchanged in both (a browser build carries it).

// ---- the kernels on a renderer. renderer: a three.js WebGPURenderer after await renderer.init() (or a WebGLRenderer, engine only)
export function computeOf(renderer) {
  const backend = renderer.backend, gpu = backend?.isWebGPUBackend ? backend.device : null, gl = backend?.gl ?? renderer.getContext?.();
  if (gpu) return new Compute(webgpu(backend, gpu));
  if (!gl) throw Error('JS_COMPUTE_RENDERER: computeOf needs an initialized renderer: await renderer.init() first');
  const ext = gl.getExtension('ENGINE_compute');
  if (!ext) throw Error('JS_COMPUTE_UNAVAILABLE: this browser gave three.js no WebGPU, and WebGL2 has no compute');
  return new Compute(engine(renderer, backend, gl, ext));
}

class Compute {
  #made = new Set();
  constructor(d) { this.d = d; this.name = d.name; this.errors = d.errors; }
  // A GPU buffer with the array's contents (a Float32Array, Int32Array or Uint32Array).
  buffer(array) {
    if (!ArrayBuffer.isView(array) || array.byteLength === 0 || array.byteLength % 4) throw Error('JS_COMPUTE_BUFFER: pass a typed array of 4-byte numbers, not empty');
    const b = this.d.buffer(array); this.#made.add(b); return b;
  }
  write(buffer, array) { this.d.write(buffer, array); }
  // Results in JavaScript, after the GPU has finished. Slow (it waits); drawing does not need it, see share().
  read(buffer, out) { return this.d.read(buffer, out); }
  // three.js draws straight from the buffer: pass the InterleavedBuffer or BufferAttribute whose data it replaces.
  // The buffer stays the compute's: disposing of the geometry does not take it away. free() does, after the last drawing with it.
  share(buffer, attribute) { this.d.share(buffer, attribute); }
  // Gives the memory of a buffer back; no kernel with it may run any more.
  free(buffer) { if (this.#made.delete(buffer)) this.d.free(buffer); }
  // The end of all of it: every buffer and kernel of this computeOf(). Others on the same renderer go on.
  dispose() { for (const b of this.#made) this.d.free(b); this.#made.clear(); this.d.end(); this.d.ended = true; }
  // One kernel of a .compute.js file with its buffers by parameter name; returns run(params). params.count is how many times.
  // With an array of buffer sets (two sides that swap every step), run(params, k) uses set k.
  async kernel(k, sets) {
    if (!k?.glsl) throw Error('JS_COMPUTE_KERNEL: pass kernels.<name> from a .compute.js file');
    const one = Array.isArray(sets) ? sets : [sets];
    const bound = one.map(set => {
      const known = k.arrays.map(a => a.name), extra = Object.keys(set).filter(n => !known.includes(n));
      if (extra.length) throw Error(`JS_COMPUTE_BUFFERS: ${k.name} has no array ${extra.join(', ')}; it takes ${known.join(', ')}`);
      const list = k.arrays.map(a => set[a.name] ?? (() => { throw Error(`JS_COMPUTE_BUFFERS: ${k.name} needs the buffer ${a.name}`); })());
      // WebGPU refuses this; the engine would run it. Stop on both.
      k.arrays.forEach((a, i) => list.forEach((b, j) => { if (i !== j && b === list[i] && a.write) throw Error(`JS_COMPUTE_BUFFERS: ${k.name} writes ${a.name}, which is also ${known[j]}; use two buffers`); }));
      return list;
    });
    const run = await this.d.kernel(k, bound);
    return (params, set = 0) => {
      if (this.d.ended) throw Error(`JS_COMPUTE_DISPOSED: ${k.name} after dispose()`);
      if (!Number.isInteger(params.count) || params.count < 0) throw Error(`JS_COMPUTE_COUNT: ${k.name} with count ${params.count}; pass a whole number, 0 or more`);
      for (const [n] of k.params) if (typeof params[n] !== 'number') throw Error(`JS_COMPUTE_PARAMS: ${k.name} needs the number ${n}`);
      if (!bound[set]) throw Error(`JS_COMPUTE_BUFFERS: ${k.name} has ${bound.length} buffer set(s), not a set ${set}`);
      const groups = Math.ceil(params.count / 64);
      if (groups > 65535) throw Error(`JS_COMPUTE_COUNT: ${k.name} with count ${params.count}; one run does at most ${65535 * 64}. Split it (a parameter 'first')`);
      if (groups > 0) run(params, set, groups);
    };
  }
}

const watched = new WeakMap(); // device -> its errors: one listener, however often a page calls computeOf
function errorsOf(device) {
  let errors = watched.get(device); if (errors) return errors; watched.set(device, errors = []);
  device.addEventListener('uncapturederror', e => { errors.push(e.error.message); console.error(e.error.message); });
  device.lost?.then(info => { if (info.reason === 'destroyed') return; const text = `JS_COMPUTE_LOST: the browser took the GPU away (${info.message || info.reason}); load the page again`; errors.push(text); console.error(text); });
  return errors;
}
function webgpu(backend, device) {
  const errors = errorsOf(device), U = GPUBufferUsage, own = new Set(), kept = () => { };
  return {
    name: 'webgpu', errors,
    // three.js destroys the buffer of a geometry it disposes of; a shared one is still the kernels'.
    free(b) { delete b.destroy; b.destroy(); },
    end() { for (const b of own) b.destroy(); own.clear(); },
    buffer(a) { const b = device.createBuffer({size: a.byteLength, usage: U.STORAGE | U.VERTEX | U.INDEX | U.COPY_SRC | U.COPY_DST}); device.queue.writeBuffer(b, 0, a); return b; },
    write(b, a) { device.queue.writeBuffer(b, 0, a); },
    share(b, attribute) { b.destroy = kept; backend.get(attribute).buffer = b; },
    async kernel(k, sets) {
      const module = device.createShaderModule({code: k.wgsl});
      const bad = (await module.getCompilationInfo()).messages.find(m => m.type === 'error');
      if (bad) throw Error(`JS_COMPUTE_WGSL: ${k.name}:${bad.lineNum}: ${bad.message}\n${k.wgsl.split('\n')[bad.lineNum - 1]}`);
      // an explicit layout: 'auto' leaves out an array the kernel never reads
      const entry = (type, binding) => ({binding, visibility: GPUShaderStage.COMPUTE, buffer: {type}});
      const layout = device.createBindGroupLayout({entries: [...k.arrays.map((a, i) => entry(a.write ? 'storage' : 'read-only-storage', i)), entry('uniform', k.arrays.length)]});
      const pipeline = await device.createComputePipelineAsync({layout: device.createPipelineLayout({bindGroupLayouts: [layout]}), compute: {module, entryPoint: 'main'}});
      const data = new ArrayBuffer((k.params.length * 4 + 15) & ~15), f = new Float32Array(data), i = new Int32Array(data);
      const uniforms = device.createBuffer({size: data.byteLength, usage: U.UNIFORM | U.COPY_DST}); own.add(uniforms);
      const groups = sets.map(list => device.createBindGroup({layout, entries: [...list, uniforms].map((buffer, binding) => ({binding, resource: {buffer}}))}));
      return (p, set, n) => {
        k.params.forEach(([name, t], j) => { (t === 'f32' ? f : i)[j] = p[name]; });
        device.queue.writeBuffer(uniforms, 0, data);
        const encoder = device.createCommandEncoder(), pass = encoder.beginComputePass();
        pass.setPipeline(pipeline); pass.setBindGroup(0, groups[set]); pass.dispatchWorkgroups(n); pass.end();
        device.queue.submit([encoder.finish()]);
      };
    },
    async read(b, out) {
      const copy = device.createBuffer({size: out.byteLength, usage: U.COPY_DST | U.MAP_READ}), encoder = device.createCommandEncoder();
      encoder.copyBufferToBuffer(b, 0, copy, 0, out.byteLength); device.queue.submit([encoder.finish()]);
      try { await copy.mapAsync(GPUMapMode.READ); new Uint8Array(out.buffer, out.byteOffset, out.byteLength).set(new Uint8Array(copy.getMappedRange())); } finally { copy.destroy(); }
      return out;
    },
  };
}

const shared = new WeakMap(); // context -> buffers that three.js must not delete with a geometry
function sharedOf(gl) {
  let set = shared.get(gl); if (set) return set; shared.set(gl, set = new Set()); const remove = gl.deleteBuffer;
  gl.deleteBuffer = function (b) { if (!set.has(b)) remove.call(gl, b); }; return set;
}
function engine(renderer, backend, gl, ext) {
  const programs = new Set();
  const S = ext.SHADER_STORAGE_BUFFER;
  const restore = () => { if (backend) gl.useProgram(backend.state.currentProgram); else renderer.state.useProgram(null); };
  return {
    name: 'engine', errors: [],
    free(b) { shared.get(gl)?.delete(b); gl.deleteBuffer(b); },
    end() { for (const p of programs) gl.deleteProgram(p); programs.clear(); },
    buffer(a) { const b = gl.createBuffer(); gl.bindBuffer(S, b); gl.bufferData(S, a, gl.DYNAMIC_COPY); return b; },
    write(b, a) { gl.bindBuffer(S, b); gl.bufferSubData(S, 0, a); },
    share(b, attribute) {
      if (!backend) throw Error("JS_COMPUTE_SHARE: share() needs WebGPURenderer (in the engine with {forceWebGL: true}); with a WebGLRenderer use THREE.GLBufferAttribute(buffer, gl.FLOAT, size, 4, count)");
      sharedOf(gl).add(b); Object.assign(backend.get(attribute), {bufferGPU: b, bufferType: gl.ARRAY_BUFFER, version: attribute.version});
      // three.js fills in the rest (the number type) when it creates an attribute, which it skips for one it already knows
      if (attribute.isBufferAttribute) backend.attributeUtils.createAttribute(attribute, gl.ARRAY_BUFFER);
    },
    async kernel(k, sets) {
      const shader = gl.createShader(ext.COMPUTE_SHADER), program = gl.createProgram();
      gl.shaderSource(shader, k.glsl); gl.compileShader(shader); gl.attachShader(program, shader); gl.linkProgram(program); gl.deleteShader(shader); programs.add(program);
      if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw Error(`JS_COMPUTE_GLSL: ${k.name}: ${gl.getProgramInfoLog(program)}`);
      const at = k.params.map(([n]) => gl.getUniformLocation(program, 'U_' + n));
      return (p, set, n) => {
        gl.useProgram(program);
        k.params.forEach(([name, t], j) => (t === 'f32' ? gl.uniform1f(at[j], p[name]) : gl.uniform1i(at[j], p[name])));
        sets[set].forEach((b, j) => gl.bindBufferBase(S, j, b));
        ext.dispatchCompute(n, 1, 1);
        restore();
      };
    },
    async read(b, out) { gl.bindBuffer(S, b); gl.getBufferSubData(S, 0, out); return out; },
  };
}

// ---- the functions of the kernel language as JavaScript: kernels.<name>.js runs a kernel without a GPU (a reference, tests).
class Vec { constructor(...c) { this.c = c; } }
class Vec2 extends Vec { }
class Vec3 extends Vec { }
class Vec4 extends Vec { }
const CLASS = [, , Vec2, Vec3, Vec4], LETTERS = 'xyzw', make = c => new CLASS[c.length](...c), isVec = v => v instanceof Vec;
(function swizzle(s) {
  if (s) Object.defineProperty(Vec.prototype, s, {get: s.length === 1 ? function () { return this.c[LETTERS.indexOf(s)]; } : function () { return make([...s].map(k => this.c[LETTERS.indexOf(k)])); }});
  if (s.length < 4) for (const k of LETTERS) swizzle(s + k);
})('');
const constructorOf = n => (...a) => { const c = a.flatMap(v => isVec(v) ? v.c : [v]); return make(c.length === 1 ? Array(n).fill(c[0]) : c); };
export const vec2 = constructorOf(2), vec3 = constructorOf(3), vec4 = constructorOf(4);
const each = f => (...a) => { const v = a.find(isVec); return v ? make(v.c.map((_, i) => f(...a.map(x => isVec(x) ? x.c[i] : x)))) : f(...a); };
const fold = f => (...a) => a.reduce((x, y) => each(f)(x, y));
export const add = fold((a, b) => a + b), sub = fold((a, b) => a - b), mul = fold((a, b) => a * b), div = fold((a, b) => a / b), neg = each(a => -a);
export const floor = each(Math.floor), ceil = each(Math.ceil), fract = each(a => a - Math.floor(a)), abs = each(Math.abs), sign = each(Math.sign);
export const sin = each(Math.sin), cos = each(Math.cos), exp = each(Math.exp), sqrt = each(Math.sqrt);
export const min = each(Math.min), max = each(Math.max), clamp = each((x, a, b) => Math.min(Math.max(x, a), b)), mix = each((a, b, t) => a * (1 - t) + b * t);
export const pow = Math.pow, step = (edge, x) => x < edge ? 0 : 1;
export const smoothstep = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };
export const dot = (a, b) => a.c.reduce((s, x, i) => s + x * b.c[i], 0), length = a => Math.sqrt(dot(a, a)), distance = (a, b) => length(sub(a, b)), normalize = a => div(a, length(a));
export const cross = (a, b) => vec3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
export const f32 = x => x, i32 = Math.trunc;
const readAt = n => (a, i) => make(Array.from({length: n}, (_, k) => a[i + k]));
export const vec2At = readAt(2), vec3At = readAt(3), vec4At = readAt(4);
export const setVec3 = (a, i, v) => { a.set(v.c, i); }, setVec4 = setVec3, atomicAdd = (a, i, v) => { a[i] += v; };
