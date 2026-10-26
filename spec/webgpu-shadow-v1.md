# Common directional Shadow producers and caster packets

2026-10-11. The common authoring Plan owns one immutable directional producer. It supports a single map or one to four independent Cascades, Nearest or Interpolated comparison, and the existing radius 0/1 PCF. Physical GPU radiance, seams, quality and performance require separate verification.

## Public ownership

```csharp
var b = new RenderAuthoringBuilder();
var sun = RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 2, castShadow: true);
var declaration = new RenderDirectionalShadow("sun-depth", "scene", sun, lightViewProjection, 256);
var shadow = b.Shadow(declaration);
// Common Color and numerical Compute read an explicitly declared WorldPosition.
var g = new ShaderGraphBuilder();
var map = g.ShadowMap2D("sunDepth");
var worldPosition = g.Input<ShaderFloat3>(RenderViewInputs.WorldPositionInput, ShaderSemantic.WorldPosition);
var visibility = g.ShadowVisibility(map, worldPosition);
// Supply ["sunDepth"] = RenderAuthoringSample.Shadow(shadow) to the authored pass.
// GBufferLightingBound/LayerBound instead use their existing binding.Shadows dictionary.
var scene = RenderSceneDocument.FromScene(forwardScene, shadowEnabled: true, shadowSceneId: "scene");
```

The graph resource kind must exactly match single/Cascade and Nearest/Interpolated. Bias is subtracted from receiver device depth; interpolation averages comparisons, never the depth values. Outside receivers and taps are lit. The shared shader guards and exact ordinal Light ID remain authoritative. All shadow-casting Lights must have their matching owned directional producer and direction. Emission and IBL remain authored independently.

Plans containing producers use schema8 and an owned `shadows` array of `{id,resource,declaration}`; the resource is `directional-shadow-<id>`. Deferred consumers additionally own `shadowBindings` records `{passId,name,resource}`. Plans without Shadow retain their existing schema1–7 and canonical bytes. GBuffer, Layers, lights and immutable Cubes remain optional independently. Numeric writers, History and Geometry inputs cannot alias the depth producer.

Typed Scenes with an explicit `shadowSceneId` use schema3. Browser packet schema5 carries `frame.shadow:{sceneId,selectionView}` and a required boolean `castShadow` on each instance; Motion metadata remains optional. Schema2–4 packets retain their original shape. Cascades capture the explicitly selected Camera, or the primary Camera when none is supplied. A mismatched selection view requires an explicit re-fit and candidate replacement. The producer Scene ID must match the Scene and every supplied frame.

## Raster and sampling ABI

The producer has `engine-webgpu-shadow-raster-v1` vertex/fragment artifacts. `commonShadowMain` uses the unchanged mesh position and instance world rows with a dedicated 64-byte row-vector VP Uniform. The five vertex attributes use their cooked WGSL reflection locations; Slang currently lowers the authored locations 0 and 3–6 to 0–4. Only output clip Y is negated to retain the shared `uv=projected.xy*.5+.5` convention; device depth is already `[0,1]`. `shadowDepthMain` writes fragment device depth to R32Float while a private Depth32Float attachment performs the depth test.

Each producer owns two R32Float texture arrays and one reusable Depth32Float scratch attachment. Array extent is the maximum authored map size; each Cascade uses a distinct array layer and its original size as viewport/scissor. Clear value is one over the whole layer, including padding. A separate immutable VP Uniform is bound for each map. Maps are regenerated on every frame, including a frame with no casters. The padding and shared scratch add explicitly counted capacity; they do not reduce the declared map precision or size.

Every `CastShadow=true` Scene instance casts independently of primary Camera visibility and selected Layer membership. The original instance offset, index order and world transform are retained. Generated Geometry uses the same-frame validated `safe.back` stream after the Geometry prepass guard succeeds. Static vertex bounds and declared generated bounds are checked with the world and Shadow matrices against the existing `float.MaxValue/64` conservative envelope before submission. Extreme finite values that could overflow the raster transform are rejected explicitly.

Generic Color/Compute sampling uses `webgpu-resource-layout-v4` only for Shadow-bearing programs. A producer consumes one `texture_2d_array<f32>` physical binding. The shared single/Cascade helper loads are lowered in the wrapper suffix to their array layers; unused Cascade helpers alias the final actual layer. The generated typed shader prefix and Windows wrapper remain unchanged. Existing alias deduplication, read-only Storage arena and manual Cube sampling are independent of this placement. The same core Storage limit eight and Uniform limit remain in force.

The generic Uniform contains its original author values, sixteen floats per logical sample, View metadata, then exact 20/96-float Shadow metadata. `shadowUniformOffset` and `shadowUniformFloatCount` are independently derived from the authored shader. Deferred primary and Layer lighting use group2/binding7 for the shared 80/384-byte Shadow Uniform and group2/binding8 for the same array; the 1040-byte Light Uniform remains at binding6. Shadow-bearing deferred products add `engine-webgpu-shadow-array-v1` to their source ABI. No filtering sampler or optional GPU feature is required.

## Transactions, diagnosis and remaining scope

Producer declarations, exact canonical strings, content hashes, map extents, binding kinds and Uniform bytes are checked before allocation. Light hashes retain the shared `render-lighting-shadow-v1` domain. The fixed 256 MiB owner budget counts both arrays, depth scratch and all per-map/per-consumer Uniforms; actual device extent, array-layer, Uniform and sampled-texture limits are checked.

Shadow textures remain outside numeric buffers, History, arenas and static Cube reuse. Consumers must execute every frame: `WhenInputsChange` Shadow consumers and Geometry/Material prepasses reading current Shadow depth are rejected as unsupported dynamic dependencies or cycles. `inspectShadows()` exposes accepted producer generation and identity.

A frame snapshots caster and selection metadata before the first await. Shadow candidate arrays advance together with numeric outputs, generated safe vertices, History, reuse statistics and previous Camera only after all GPU receipt, queue and error-scope checks succeed. Failed frames retain the accepted array and generation; retry re-renders every map. Candidate owner/Scene failures reclaim the candidate's resources and preserve the prior Scene and owner. Successful replacement retires old owned resources after completion. Changing caster flags participates in Motion appearance reset.

This stage implements opaque mesh-depth casters. Author-defined alpha/cutout/transparent caster coverage, custom vertex deformation outside the validated Geometry stream, Point/Spot shadows, dynamic projection setters, GBuffer lighting Cube/IBL, reflection-probe producers and the generic gameplay WASM host remain later work. The new Windows common-plan adapter also remains explicitly unsupported. Existing native Windows Shadow declarations and shader generation are preserved.
