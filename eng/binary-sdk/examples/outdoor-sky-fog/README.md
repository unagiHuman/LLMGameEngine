# Outdoor sky, fog and tone starter

Generate a `scene-window` game, replace its `Program.cs` with this file and build using `build-game.ps1`. Run the produced DLL with the SDK root and a **new** output directory. It cooks an authored Windows Forward composition and opens the GPU for a 256×256 `outdoor.ppm` capture. `RenderAuthoringJob.TryApply` keeps a previously accepted owner if a candidate fails; inspect its diagnostics rather than discarding checks.

Append `--self-test` to validate the scene and camera on the CPU without cooking or opening the GPU. Use a separate new output directory for the subsequent capture.

The example composes `AtmosphereSkyAuthoring` into the linear HDR scene, then `VolumeFogAuthoring` with explicit homogeneous extinction and scattering, then selects `ToneMapOperator.AcesFilmic` and exposure 1 through `RenderAuthoringComposer.SetToneMap`. Fog does not implicitly sample scene lights or shadows. The current parameters are a reproducible starting point, not an accepted photorealistic outdoor default, temporal-quality result, or 60 FPS guarantee. The example does not establish WebGPU support.

Find exact APIs with `find-api.ps1 -Type Engine.Rendering.Vulkan.AtmosphereSkyAuthoring`, `-Type Engine.Rendering.Vulkan.VolumeFogAuthoring`, or `-Type Engine.Rendering.Vulkan.RenderAuthoringComposer`. The separate [coastal-water](../coastal-water/README.md) example adds water and clouds; the [tonemap](../tonemap/README.md) example focuses on the operator contract.
