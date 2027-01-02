# Rules for making this game

1. **Drawing and game logic are TypeScript and three.js.** Write them as for a browser. C# only starts the engine.
2. **Keep it fast from the first scene**, and measure instead of guessing.
3. **C# is the last resort**: one measured, heavy loop, after everything in "When it is slow" has failed. Never the rules, drawing or UI.

## TypeScript

- New files are `src/*.ts`, imported with their ending: `import {step} from './rules.ts'`. The engine runs them,
  and you need no compiler. The starter is `index.js`. It may stay JavaScript or become `index.ts` (change the `<script>` in `index.html` too).
- `enum`, `namespace` and parameter properties work too. An error names your own line.
- A wrong type does not stop the game. `engine check` finds it (`JS_TYPE`, with file and line): run it after every change.
  It knows the types of the browser and of three.js, and is strict. Rules of your own go into `tsconfig.json` in the game's folder.
- A browser does not run `.ts`. For `engine web`, compile to `.js` first and let the page import the `.js` files.
- Keep the rules (numbers, positions, who wins) apart from drawing, in files that do not import three.js. They are easier to test and to speed up.

## Fast from the start

- A frame has 16.7 ms at 60 fps. Aim for half of that on your own machine: phones are slower, and on an iPhone the script runs without a JIT.
- Many equal things: `InstancedMesh`, or `engine/instances` for thousands with detail by distance. Merge what never moves. Share geometries and materials.
- No `new`, no array or object literals and no `map`/`filter` in the loop of a frame. Keep vectors and matrices outside and reuse them.
- Thousands of moving things: one `Float32Array` per property, and a grid to find neighbours instead of comparing all with all.
- Few lights with shadows, small shadow maps, little transparency over the whole screen.
- Look at the engine's own helpers (`engine modules list`) before writing a system yourself.

## When it is slow

Measure with the product's `--stats out.json`, in the worst scene and on the slowest device you aim for. Then in this order, measuring again after each step:

1. Which side? `gpuFrameMs` is drawing, `scriptMs` is the page. C# does not help with drawing.
2. Find the loop that costs the most. Do less: a better algorithm, fewer things, far things less often.
3. Use an engine helper for it, or `engine/physics` for physics.
4. Windows, and browsers with WebGPU: move the loop to the GPU with `src/<name>.compute.ts`.
5. C#, only if all of this is true:
   - `scriptMs` is still over its budget, and this one loop is the main part of it;
   - steps 2 to 4 were tried, and the numbers before and after are written in the game's notes;
   - the loop works on numbers and typed arrays only, not on three.js objects or the page.

## How C# is used then

- Move that loop only. TypeScript stays the source of truth: keep it in the game, run it where there is no C#, and compare the results of both.
- Share typed arrays instead of copying them every frame.
- **Windows SDK:** first `engine dev offload` (it converts a TypeScript method and compares the results). It needs
  the TypeScript compiled to `src/*.js` with `tsc` (`tools/offload/README.md` of the SDK). Write C# by hand only if it cannot convert the loop.
- **Mac and iPhone SDK:** a plugin, `plugins/<name>/` beside `src/`. `engine build`, `dev`, `check` and `release` build it. `Program.cs` and the `.csproj` stay locked.

  ```
  plugins/boids/plugin.json   {"functions": {"step": ["f32", "f32", "number"]}}
  plugins/boids/Boids.cs      public static class Plugin { public static double step(Span<float> p, Span<float> v, double dt) { ... } }
  src/boids.ts                export function step(p: Float32Array, v: Float32Array, dt: number): number { ... }
  ```
  ```ts
  import {plugin} from 'engine/plugins';
  import {step as script} from './boids.ts';
  const step = plugin('boids', 'step', script); // C# on a Mac and an iPhone, the TypeScript version in a browser
  ```
  `engine check` runs both and stops at the first difference. Calculate in `double` and round to `float` only when storing, as JavaScript does.
  No `new` inside the function. C works too (`double step(float* p, int pLength, float* v, int vLength, double dt)` in a `.c` file).
  After a change of a plugin: `engine dev update`. On an iPhone one such loop took 65 ms in TypeScript and 3 ms in C#; on a Mac they were nearly equal, so measure on the iPhone.
- Write down why, and how many milliseconds it saved. If it saved little, go back to TypeScript.
