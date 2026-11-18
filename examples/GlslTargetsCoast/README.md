# GLSL targets coast with ForwardRenderer

The [SDK skeleton version](../../eng/binary-sdk/examples/glsl-targets-coast/README.md) is the main copyable example. This project links its scene and author modules and drives `ForwardRenderer` directly. Build with `EnableGameDevelopment=true` and use the fixed Vulkan shader directory from the matching SDK.

```powershell
dotnet build examples/GlslTargetsCoast -c Release -r win-x64 -p:EnableGameDevelopment=true
dotnet <product>/GlslTargetsCoast.dll capture <source-root> <fixed-shaders> <new-output>
dotnet <product>/GlslTargetsCoast.dll stats <source-root> <fixed-shaders> <new-output>
dotnet <product>/GlslTargetsCoast.dll stats-no-post-depth <source-root> <fixed-shaders> <new-output>
```

`capture` renders frames 0–192 and writes frames 32, 95 and 192 at 1920×1080. `stats` presents for 30 seconds at 1920×1080 with Immediate mode, Vulkan producer timestamps and zero image readback. Both paths check the number of completed sky bakes on every frame and replace the wave data once at frame 128. The sky must bake once on frame 0 and once at the sun change on frame 160.

`stats-no-post-depth` measures the post control with the same scene and color reads, using UV-derived inputs for the sky mask and haze weight. Compare the `user-post` producer intervals with `stats` to estimate the cost of the depth-dependent post. Capture the example with `capture`.

For the same fixed sequence in the SDK window, use a separate generated copy of the coast example and run `Set-SkeletonCapture.ps1 -Game <copy>` before building it. Launch that product once with `--capture-view fixed <unused.ppm> <fixed-shaders> <new-output>`. It writes the three PPM captures and checks the sky execution count and foam History on every frame.

See the [stage c report](../../artifacts/engine-glsl-skeleton-materials/report.md#段-c) for the 1080p captures and measured results.
