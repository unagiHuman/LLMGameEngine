# GLSL vertex water

`WaterScene.cs` creates two CPU-built `ForwardMesh` grids. The terrain has static relief. The 88×88-cell water grid uses an opaque Forward material with two sine waves driven by the `clock` material uniform. The GLSL vertex stage supplies the analytic `objectNormal` from the two partial derivatives and passes `waveHeight` as a smooth varying. The fragment stage maps height to linear base color. One directional light shades both grids and projects the water's displaced silhouette onto the terrain.

In a `scene-window` project with this SDK, use the example's `Program.cs` and `WaterScene.cs` and copy `../coastal-water/Png.cs` into the project. Build with the SDK's `build-game.ps1`. Run the product with the SDK root and a new output directory. It writes two 1920×1080 PNGs from a fixed camera at 0 and 1.15 seconds.

`CompileVertex` takes the maximum local-space distance from the original position. The declared `0.51` covers the sum of amplitudes `0.34 + 0.16` with rounding allowance. Forward frustum culling uses that bound after accounting for the instance transform. Link the result of `BuildVertex` when compiling the fragment GLSL with `CompileMaterial`. This example uses `gl_Position = projectionMatrix * modelViewMatrix * vec4(position + offset, 1.0);`. Assign `transformed` for the equivalent local-space output.

Run `find-api.ps1 -ThreeJs vertexShader` to find the related APIs. `RenderAuthoringJob` cooks both stages from the same material declaration. `PipelineDevelopmentSession.TryApplyPrograms` validates the complete candidate on the GPU before exchanging its stages.
