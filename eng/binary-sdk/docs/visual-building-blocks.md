# Visual authoring

## Visual building blocks

These public authoring components are explicit passes, not automatic scene effects. Search the SDK with `find-api.ps1 -Type <name>` or `-Code <diagnostic>`; inspect each target before assuming support. The authoring catalog's `--shader catalog --layer visual` lists focused visual entries; select an ID for its complete example and diagnostics. [Coastal water parts](../examples/coastal-water/README.md) shows `CoastalWaterPreset.BuildGeometry`, FFT, runup, film and surface calls. `ShaderGraphBuilder.DeclareWorldPosition` is an author assertion for already-world numerical coordinates; it does not transform View or local coordinates, and rejects existing non-numeric meanings. For coastal composition the numerical height and tangents must already describe absolute world Y and world X/Z derivatives; a transformed position alone is insufficient.

```csharp
// c is the RenderAuthoringComposer; view and donor belong to its same deferred view.
var ocean = OceanFftAuthoring.Build(new OceanFftSettings());
var water = WaterSurfaceAuthoring.Build(c, view, donor, "water");
var skyColor = AtmosphereSkyAuthoring.Build(c, view, view.Color, "sky", sky, new AtmosphereSolarDiscSettings()).Output;
var clouds = VolumetricCloudAuthoring.Build(c, view, "cloud", new VolumetricCloudOptions());
var fog = VolumeFogAuthoring.Build(c, view, "fog", new VolumeFogOptions());
var bloom = MultiScaleBloomAuthoring.Build(c, "bloom", view.Color);
var jitter = CameraJitter.Halton8(frameIndex);
```

These are independent minimal calls, not a connected pipeline: use the previous linear HDR output as the next input. The water donor must exclude water (`WATER_BACKGROUND_EXCLUSION_REQUIRED`); scene reflection also requires the same registered view (`WATER_REFLECTION_SAME_VIEW_LAYER_REQUIRED`). Caustics needs current wave height and derivatives plus receiver and sun data (`WATER_CAUSTICS_MEANING`). Sky, cloud and fog require same-owner inputs (`COLOR_PLAN_OWNER`); bloom requires linear HDR (`MULTISCALE_BLOOM_COLOR_SPACE`). FFT sizes outside 8/16/32/64/128/256 fail `OCEAN_FFT_RESOLUTION`. Cloud, fog and bloom each need explicitly connected resources and appropriate capacity.

For FXAA, `RenderPipelineSettings.Fxaa` controls the built-in explicit-pipeline path; the existing default is false. For direct `ForwardRenderer.CreateDefault`, opt in separately by setting `ForwardShaderPaths.DefaultFxaaCompute` to this SDK's `shaders/forward-fxaa.comp.spv`. A null path keeps the original graph. The opt-in filters the encoded Forward image including legacy UI rectangles, then draws an explicitly configured image/text UI overlay afterwards; it needs a graphics+compute queue. The fixed shader hash is checked. `RenderTargetProfile.WindowsStandard` and `WindowsDeferred` include `fxaa-v1` for profile composition. TAA is not a profile selection: `TemporalAntiAliasing.Resolve` and `CameraJitter.Halton8` are low-level pieces, requiring declared color/depth History, motion and reset behavior. Enabling `taa-v1` in a profile is rejected with `TARGET_IMPLEMENTATION_UNSUPPORTED`; requiring it without enabling a supported implementation yields `TARGET_REQUIREMENT_UNSATISFIED`. Jitter alone is not TAA. These statements do not certify WebGPU or a particular device.
