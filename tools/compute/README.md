# GPU kernels in TypeScript (`src/*.compute.ts`)

Write the heavy part of a JS game as TypeScript functions; the page stays three.js. The engine runs the kernels through its
WebGL2 context (`ENGINE_compute`), a browser through WebGPU. Example: `examples/js-compute`.

```ts
// src/swarm.compute.ts
import {add, mul, vec3At, setVec3} from 'engine/compute';
import type {f32, i32} from 'engine/compute';
interface Params { count: i32; dt: f32 }
export function move(i: i32, position: Float32Array, velocity: Float32Array, p: Params) {
  setVec3(position, i * 4, add(vec3At(position, i * 4), mul(vec3At(velocity, i * 4), p.dt)));
}
```

```js
// src/index.js   renderer: a WebGPURenderer ({forceWebGL: !navigator.gpu}) after await renderer.init()
import {computeOf} from 'engine/compute';
import {kernels} from './swarm.compute.js';     // the build makes this file; it is never in src/
const compute = computeOf(renderer);
const position = compute.buffer(new Float32Array(n * 4)), velocity = compute.buffer(data);
const move = await compute.kernel(kernels.move, {position, velocity});   // buffers by parameter name
move({count: n, dt: 1 / 60});                   // every frame, before renderer.render
compute.share(position, attribute);             // three.js draws from the buffer: nothing comes back to JavaScript
```

- `dev-game.ps1`: a saved `.compute.ts` converts and the page reloads. A kernel that does not convert is a failed reload:
  the previous page keeps running and `iterate` / `status` print `src/<file>.compute.ts:<line>: JS_COMPUTE_CONVERT: ...`
  with what to write instead.
- `build-game.ps1`: converts into the product and stops the build on an error. Products carry the generated `.js`, not
  the `.ts` and not the converter. No Node.js installation is needed.
- `publish-js-web.ps1 -Project <game> -OutputDirectory <folder>`: the same game as a static folder for a browser.

## The language

- A file has imports from `'engine/compute'`, `const` numbers and number tables (`const T: i32[] = [...]`), interfaces and
  functions. Exported functions are kernels, the others are helpers. Other files cannot be imported.
- A kernel is `(index: i32, arrays..., p: Params)`. It runs `p.count` times in parallel, in no order (at most 4,194,240 per
  call; split longer work with a `first` parameter; `count` is a whole number, 0 or more). `Params` is an interface of `f32` / `i32` with `count: i32`.
- Arrays are `Float32Array`, `Int32Array` or `AtomicI32` (only `atomicAdd` writes it; read it in another kernel as an
  `Int32Array`), at most 8 per kernel (WebGPU's guarantee). Every other array idea is packing: `a[i * 4 + 3]`, `vec3At`,
  `vec4At`, `setVec3`, `setVec4`.
- Types are `f32`, `i32`, `bool`, `vec2`, `vec3`, `vec4`. A whole number fits either; a declared number needs its type
  when it is whole (`let n: i32 = 0`). `/` always gives an `f32`; `i32(x)` cuts the fraction off.
- Vectors are values: `add`, `sub`, `mul`, `div`, `neg`, `dot`, `cross`, `length`, `distance`, `normalize`, `mix`, `clamp`,
  `min`, `max`, `floor`, `ceil`, `fract`, `abs`, `sign`, `sin`, `cos`, `exp`, `sqrt`, `pow`, `step`, `smoothstep`; swizzles
  read (`v.zyx`), and `v = vec3(v.x, y, v.z)` changes one member. `Math.*` works on numbers.
- Local arrays start with zeros, and functions may stand in any order.
- `if`, `for` (one variable), `while`, `break`, `continue`, `return`, `? :` (without calls of the file's functions: WGSL runs
  both sides), local arrays `new Float32Array(8)`.
- A helper takes an array or the parameter object under the kernel's own name for it. One that changes an array cannot be called
  inside `%`, in the index of `vec3At` (`vec2At`, `vec4At`), or in an index with `+=` or `++`: put its result in a `const` first.

Not checked, so take care: two runs of a kernel that write the same element (use one element per index, or `atomicAdd`),
reading an element another run of the same call writes (use two buffers and swap them: pass an array of buffer sets,
`run(params, k)`), and an index outside an array (the engine reads 0; WebGPU reads some element of the array).
Results on different GPUs differ in the last bits, which a chaotic simulation makes visible: do not decide game state that
must match between machines from them.

A buffer keeps its memory until `compute.free(buffer)`, also when three.js disposes of a geometry that shares it; `compute.dispose()` ends all
buffers and kernels of that `computeOf()`. Dispose of the geometry first, or draw it no more. In a browser `compute.errors` also gets
`JS_COMPUTE_LOST` when the GPU is taken away (a driver update, too much work): the page has to be loaded again.

`kernels.<name>.js` is the function as JavaScript: run it in a test, or to compare with `await compute.read(buffer, out)`.

Editor types: `"paths": {"engine/compute": ["<EngineSdk>/tools/compute/compute.d.ts"]}` in a `tsconfig.json`.
