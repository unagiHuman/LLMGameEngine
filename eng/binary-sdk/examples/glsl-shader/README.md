# GLSL subset in author shader modules

These two module files use the existing author shader workflow. Copy them to a generated game's `AuthorShaders/MaterialModule.cs.txt` and `AuthorShaders/PostModule.cs.txt`; keep the raw GLSL string inside `BuildShader()`. `ShaderGlslCompiler` binds typed graph values, rejects unsupported syntax with a GLSL file, line and column, and emits owned typed nodes. Discard a failed candidate. Search `find-api.ps1 -Type Engine.Rendering.ShaderGlslCompiler` or `find-api.ps1 -Code SHADER_GLSL_UNSUPPORTED`.

The Material example explicitly binds time 0. The Post example uses `GlslInputs.Post(graph)` to request SceneColor, the active output extent and simulation time in seconds (tick / 64); each input is declared only when used. `GlslInputs.Post` also has an overload accepting caller-owned time, extent and optional SceneColor. `fragCoord` uses a lower-left origin. Mipmapped RGBA8 images and numerical textures with declared mips use implicit LOD in Windows Forward material fragments. Other implicit reads use LOD 0. The material-only `textureGrad` takes explicit UV gradients. Material output uses zero BaseColor and RGB Emission; opaque alpha must be 1. The supplied post result is linear Color. The default lowering can emit GPU branches for expensive regions and runtime loops, and can evaluate both paths of smaller branches. In AuthorShaders/MaterialModule.cs.txt or AuthorShaders/PostModule.cs.txt, set `glsl.PreferRuntimeBranches = true` before `CompileMaterial`, `CompileLitMaterial`, `CompileTranslucentMaterial`, `CompilePost`, or `CompilePass` (including multiple outputs) to prefer real GPU `if`/ `else` branches on Windows Vulkan. Put the setting on the compiler used for each authored pass. Cutout coverage, derivatives, and exits from statically expanded loops can still require eager evaluation. `SHADER_GLSL_CONTROL` in build output and `glslControl` in development update results list the opt-in and the number of eager source sites. `SHADER_GLSL_CONTROL_EAGER` warnings give the location, reason and rewrite when an opt-in branch has to stay eager. Loop diagnostics report FoldRange or expansion. Existing graph budgets, finite checks, resource ownership and product loading remain authoritative.

The subset reports diagnostics for recursive functions, non-square matrices, `iFrame`, `iMouse`, and channels after `iChannel0`. Opaque material fragments can use `discard` in `main`, outside runtime loops.

## Integer hash

Start the skeleton with this example's `MaterialModule.cs.txt` and `PostModule.cs.txt` in `AuthorShaders/`. Copy `IntegerHashPostModule.cs.txt` over the installed `PostModule.cs.txt` to try a live shader update. Both post modules use the same SceneColor, resolution, and time bindings. The new pass converts pixel coordinates to `uvec2`, hashes them with `uint` multiplication and shifts, and mixes the low byte into the linear scene color. Find the entry with `find-api.ps1 -ThreeJs uint` or `find-api.ps1 -ThreeJs floatBitsToUint`. The same scalar helper can be called from `CompileMaterial`, `CompileLitMaterial`, `CompileTranslucentMaterial`, `CompilePass`, and `CompileVertex`, using the existing stage-specific color, material, or vertex output. The typed numeric program uses Windows Vulkan. WebGPU reports `TARGET_WEBGPU_GLSL_TYPED_NUMERIC_UNSUPPORTED`.

See the [GLSL noise library](../../docs/glsl-noise-library.md) for the versioned include, screen derivatives, and texture sampling without tile repetition.

See [GLSL vertex water](../glsl-vertex-water/README.md) for local mesh displacement, smooth varyings and directional shadows on the opaque Forward path.

[GLSL translucent water](../glsl-translucent-water/README.md) uses Forward scene color and view depth for refraction and absorption.

## Bounded runtime loops

Use `while`, `do` or a varying `for` bound in Windows Vulkan. Set `RuntimeLoopIterationLimit` before compiling if the default of 256 is not appropriate. Test `engineLoopLimitReached` after the loop to show truncated pixels rather than silently using a partial result. The [Three.js map](../../docs/threejs-map.md) has a minimal `CompilePass` example; use `find-api.ps1 -ThreeJs while` to find it. WebGPU returns `TARGET_WEBGPU_GLSL_RUNTIME_LOOP_UNVERIFIED`.

### Arrays, structs and square matrices

Declare the fixed length at the variable and the constructor (`float weights[2] = float[2](0.25, 0.75);`). Arrays may contain structs, which use a constructor in field order. Pass structs by value and return them from functions. Bind a uniform array with `BindArray` and a square matrix with `BindMatrix`, passing owned graph expressions in element or column order. Use `m[column][row]`, `inverse(m)` for non-singular matrices, or `m * n` for equal-size square matrices. A fixed out-of-range index is rejected; a dynamic one clamps to the end elements. Browse examples via `find-api.ps1 -ThreeJs struct` or `find-api.ps1 -ThreeJs mat4`.

## Large GLSL and ray marching

`RaymarchPostModule.cs.txt` is a small full-screen example. Copy it as `AuthorShaders/PostModule.cs.txt`. The default `Standard` capacity allows 4,096 nodes. Use `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget)` to explicitly select the input budget, which defaults to and cannot exceed 2 MiB. Roughly ten thousand nodes can fit, depending on their declarations (the larger B-2 example uses 8,396 nodes); this is not a node guarantee. The budget also applies to other declaration data.

For an independent capture, generate a `scene-window` game, copy `Program.cs` into it, build it, and run the product with three arguments: the SDK root, a new output directory, and the path to `RaymarchPostModule.cs.txt`. The program reads the same GLSL from that module, cooks it with a DeviceBudget Color builder and writes `raymarch.ppm` at 256×256.

Pass `--stats` as the third argument instead to run a paired `ComputeGlslSteps` example. The position and velocity targets advance four times in one frame; the example checks both readbacks and prints one GPU time per dispatch. `inspect.csv` joins `PipelineFrameCapture.PassTimings` to the corresponding `Graph.Passes` resource accesses. Keep pass IDs distinct and use `GlslTarget` with named previous-frame inputs so the first step reads History and the intermediate steps do not overwrite it.

Copy `RuntimeAggregatesPostModule.cs.txt` to `AuthorShaders/PostModule.cs.txt` to try a live `while` over an array of `struct` values with a `mat4` color transform. This uses the stock Post module boundary without changing the scene or simulation.

Compatible constant `for` loops can use a single `FoldRange` when their carried values, return value and control flags fit in four floats and there is no nested loop. Other compatible constant `for` loops may still unroll. `while`, `do` and dynamic `for` use bounded runtime control flow. `SHADER_GLSL_LOOP_RUNTIME`, `SHADER_GLSL_LOOP_FOLD` and `SHADER_GLSL_LOOP_UNROLLED` distinguish the paths. Use `engineLoopLimitReached` to diagnose a runtime loop that hit its cap.

After each compile, inspect `ShaderGlslCompiler.LastCost` for node totals and inclusive function and loop costs, including partial work after failure. `SHADER_GLSL_COST` reports successful usage: node count against 4,096 for Standard, or declaration bytes against the input budget for DeviceBudget. Function totals include callees and overlap; loop totals include their bodies. On a limit error, read `Expected`, `Actual`, `Source` and `Hint`, plus the largest functions and unrolled loops in the message. A failed compile mutates its candidate graph: discard it.

For a slow GLSL shader, opt in with `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput)`. For a Color pass in RenderAuthoringJob use `new RenderShaderBuilder(RenderShaderKind.Color, ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput)` and compile with its `Graph`. Paired Compute, ordinary C# graph outputs and `RenderGBufferLightingBuilder` / `RenderGBufferLightingDefinition.FromProgram` reject this policy with `SHADER_NUMERIC_CHECKS_SCOPE`. A nonfinite value at the output still rejects the frame. Switch to the default `ShaderNumericChecks.PerNode` to locate intermediate NaN and infinity.

### Choose the policy for skeleton shaders

The optional modules in `templates/game-skeleton/AuthorShaders` use DeviceBudget and FinalOutput. To locate intermediate NaN, use `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.PerNode)`. In a named material module, select the policy on each graph returned by `ISkeletonMaterialPrograms.BuildMaterialPrograms`.

```csharp
var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
var surface = glsl.CompileLitMaterial("void main() { materialRoughness = 0.42; }");
return graph.BuildSurface("sand", surface);
```

[FinalMaterialModule.cs.txt](FinalMaterialModule.cs.txt) is a complete named module with a lit cutout and an unlit opaque material. Copy it to `AuthorShaders/MaterialModule.cs.txt` with the example PostModule and use its material IDs in the scene. `CompileLitPhysicalMaterial` uses the same builder settings. For unlit materials, pass `CompileMaterial`'s RGBA through `GlslOutputs.Material`. The development session, `build-game.ps1` and `release-game.ps1` read the same declarations. Capacity controls the declaration budget. `BuildSurface(..., deviceMaterialAbi: true)` separately selects the expanded binding ABI when a material needs it.

Forward validates base RGB, opacity or coverage, metalness, roughness, world normal, emission, physical fields and authored depth before accepting a fragment. It checks the floating-point values used directly by the discard predicate before comparing them. The existing range rules, resource checks and invalid-frame path still apply. The development session preserves the previous renderer and image when a candidate fails.

Programs above 4,096 nodes can use bounded generated helper functions to help the fixed Slang compiler process large graphs; smaller programs and already outlined Compute validation without control flow retain their existing generated source. An 8,396-node post program has cooked with the normal optimized compiler, but the 2 MiB input budget is not a guarantee that every permitted program can compile. If `SHADER_COMPILER` reports a compiler stack overflow, use its node and generated-statement counts, reduce repeated heavy calls or unrolled loops, and move work to uniforms, textures, or another pass. The default PerNode checks and normal optimization remain enabled; the explicit FinalOutput option above changes numeric validation.

`DisplaySrgbPostModule.cs.txt` is a Shadertoy-style alternative Post module. Its final authored Color declares `ColorOutputEncoding.DisplaySrgb`. Presentation can follow directly or after one FXAA pass over the encoded RGB. Packing clamps to 0..1 without tone or further encoding. At native output resolution its flat white 1.0 is 255 and flat gray 0.5 is 128 (±1). For a linear Scene color, `ToneMapOperator.None` at exposure 1 clamps and encodes sRGB. Linear 0.18 is approximately 118 (±1), and 1.0 is 255. The default remains SceneLinear with the existing tone. DisplaySrgb requires equal render and output extents and is available for Windows post Color. UI stays after Color. Use `ColorOutputEncoding.DisplaySrgb` to select the display output contract explicitly.
