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

## Shoreline: film, wet sand and foam

[Coastal shoreline](../examples/coastal-shoreline/README.md) connects these public pieces in one owned field. Start with `CoastalWaterPreset.BuildGeometry`, then read its same recipe at a matching source UV and world position:

```csharp
var contact = coast.SampleContact(shader, sourceUv, worldPosition);
var foamSource = contact.Contact;
var flow = contact.Flow;
```

The UV must be the FFT parameter corresponding to that world point; this API does not invert horizontal displacement. The recipe-free case reports `COASTAL_CONTACT_RECIPE_REQUIRED`. Feed contact and flow to `WaterFoamAuthoring.BuildCoast`, then read its ground-fixed History with `SampleWetness`. In the example, wet albedo is 0.43–0.49 of dry albedo, roughness drops to 0.25, and a small wetness-weighted contribution uses the existing reflected sky signal. Choose the runup reach and field together: draw their world-space bounds and the camera-visible sand, then place the wet/dry transition inside the views while retaining a fine waterline texel. A gradual History decay makes the wet sand lighten after the water recedes; renewed contact wets it again.

For connected white filaments around dark holes, the example authors numerical R texels from jittered, curved cellular boundaries of varied width via `Texture2DAsset`, encodes them with `ForwardTexturePayload.Encode`, and loads them with `FoamDetailTexture.Load`. `WaterFoamDetailAuthoring` erodes low coverage, while different scales, orientations and slow world-space warp and density variation reduce repetition. A direction-dependent inverse stretch can also widen a line: in this example it produced thick view-9 streaks in the cross layer. Both stretch settings are therefore disabled while flow advection remains. This is opt-in game data; `FoamDetailTexture.Create` retains its existing cellular islands. Estimate the projected world footprint before sampling the area mips: the example reconstructs adjacent depth pixels rather than hiding aliasing with fog or screen blur. This does not guarantee artifact-free filtering at intersections or grazing angles. `WaterFilmAuthoring.Coverage` gives the edge a continuous transition.

Choose a world-anchored Clear field that covers the intended swash band and enough texels for the waterline; a broad coarse field visibly smears the edge. A binary depth test for wetness loses the drying history, and saturating or maximising foam after breakup can fill its holes. The sample is local, not a whole-coast solution. Invalid field options and missing flow export report `WATER_FOAM_OPTIONS` and `WATER_COAST_FLOW_SOURCE_REQUIRED`; keep the accepted candidate on failure.

For FXAA, `RenderPipelineSettings.Fxaa` controls the built-in explicit-pipeline path; the existing default is false. For direct `ForwardRenderer.CreateDefault`, opt in separately by setting `ForwardShaderPaths.DefaultFxaaCompute` to this SDK's `shaders/forward-fxaa.comp.spv`. A null path keeps the original graph. The opt-in filters the encoded Forward image including legacy UI rectangles, then draws an explicitly configured image/text UI overlay afterwards; it needs a graphics+compute queue. The fixed shader hash is checked. `RenderTargetProfile.WindowsStandard` and `WindowsDeferred` include `fxaa-v1` for profile composition. TAA is not a profile selection: `TemporalAntiAliasing.Resolve` and `CameraJitter.Halton8` are low-level pieces, requiring declared color/depth History, motion and reset behavior. Enabling `taa-v1` in a profile is rejected with `TARGET_IMPLEMENTATION_UNSUPPORTED`; requiring it without enabling a supported implementation yields `TARGET_REQUIREMENT_UNSATISFIED`. Jitter alone is not TAA. These statements do not certify WebGPU or a particular device.
