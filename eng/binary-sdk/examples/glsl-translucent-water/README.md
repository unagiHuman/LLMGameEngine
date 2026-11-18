# GLSL translucent water

A directional light and shadow map light the opaque terrain and colored markers. The 88×88-cell water grid uses GLSL to add two small sine waves to its height and write their analytic normal. Its displacement bound is 0.051 world units for a maximum amplitude of 0.050 in the identity instance.

The fragment offsets `vScreenUv` with the normal and looks up `opaqueViewDepth` at that position. Subtracting `vViewDepth` gives thickness along the camera's forward axis. A negative result means the shifted UV picked up a foreground object, so the example samples the original UV there. It reads `opaqueColor` at the chosen UV, applies per-channel exponential absorption, and reduces alpha near the shore. The scene copies contain only opaque draws. The engine premultiplies the straight `gl_FragColor` and preserves opaque depth. The water instance casts no shadow.

Copy `Program.cs`, `WaterScene.cs` and `../coastal-water/Png.cs` into a `scene-window` project using an SDK that includes this example. Build with the SDK's `build-game.ps1`. Run the product with the SDK root and a new output directory. It writes two 1920×1080 PNGs from a fixed camera at 0 and 1.15 seconds.

Use `find-api.ps1 -ThreeJs depthTexture`, `-ThreeJs transmission` or `-ThreeJs refraction` to find the material entry. During development, `PipelineDevelopmentSession.TryApplyPrograms` validates the complete candidate on the GPU before adopting the vertex, fragment and scene-copy requirements together.
