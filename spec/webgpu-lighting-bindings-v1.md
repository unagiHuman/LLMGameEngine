# Common unshadowed LightingBindings v1

2026-10-11. Immutable Directional, Point and Spot lighting is owned by the common Plan and executed through the existing shared GBuffer lighting shader. It applies to primary lighting and selected Layers; it is independent of the legacy Camera frame's single Light data. GPU pixel/quality/performance verification is a separate acceptance scope.

## Public authoring and saved ownership

```csharp
var b = new RenderAuthoringBuilder();
var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
var g = new ShaderGraphBuilder();
var pixel = g.CurrentPixel(g.GBufferSurface());
var radiance = g.Add(g.DirectLighting(pixel.Surface, pixel.WorldPosition, pixel.ViewDirection),
    pixel.Surface.Emission);
var program = g.Build("lighting", g.Compose(radiance, g.Constant(1f)));
var lights = new RenderLighting([
    RenderLight.Directional("sun", new(0, 1, 1), Vector3.One, 2),
    RenderLight.Point("fill", new(1, 2, 3), Vector3.One, 4, 12)
]);
var binding = new RenderGBufferLightingBinding(lighting: lights);
var primary = b.GBufferLightingBound("lighting", surface, program, binding);
var selected = b.LayerBound("background", surface,
    RenderAuthoringSceneSelection.Exclude(waterObjectId), program, binding);
var composed = b.CompositeOver("composition", primary, RenderAuthoringSample.Depth(),
    selected.Color, RenderAuthoringSample.Depth(selected), .35f);
var plan = b.Build(b.ToneMap("tone", composed));
```

`GBufferLightingBound` and `LayerBound` accept the existing owned `RenderGBufferLightingBinding`; their distinct names preserve legacy calls with explicit null Uniform arguments. Uniform values retain the same float4-slot ABI and ownership. The binding validates exactly one GBuffer resource and at most one `sceneLights` resource. Its lighting presence must match the program, including an empty but nonnull `RenderLighting()`.

Lighting follows the existing `RenderLighting` contract: maximum 16 immutable lights, unique ASCII IDs sorted with ordinal comparison, finite float32 values, nonnegative RGB/intensity, positive Point/Spot range, normalized Directional/Spot directions, and valid Spot cones. The common initial stage rejects Cube, Shadow resources and `CastShadow=true` explicitly rather than rendering them without their requested effect. Emission, ambient/sky and exposure are added only by authored shader operations.

Plans with owned lights use schema 6 and an optional `lightingBindings` array of `{passId, lighting}`. `lighting` is the existing schema1 `RenderLighting.WriteTo` JSON. Records are sorted by passId and correspond exactly to `sceneLights`-using `gbuffer-lighting` or `gbuffer-layer` passes. Schema6 supports primary-only Plans without a `layers` property. Uniform-only Bound calls keep schema4/5; Plans without lights preserve previous schemas1–5 and canonical JSON. Missing, duplicate, orphan or wrong-kind bindings are rejected on parse and before allocation.

## Cook, ABI and execution

The manifest owns matching `lightingBindings` records with `passId`, `lighting`, `contentSha256`, `uniformBytes`, `binding` and `uniformByteCount`; these records participate in the execution metadata hash. Binding is group2/binding6 and `uniformByteCount` is 1040. The existing shared source/kernel ABI, guard and 8×8×1 workgroup remain unchanged. Cook requires the actual WGSL reflection to expose the 1040-byte Uniform precisely when `sceneLights` is present. Author Uniform remains the distinct group2/binding0 320-byte buffer.

The 1040 bytes are 65 float4 values, little endian: one header `(count,0,0,0)`, then up to sixteen records, each containing `(position.xyz,type)`, `(direction.xyz,range)`, `(linearColor.xyz,intensity)` and `(cos(innerRadians),cos(outerRadians),0,0)`. Type numbers are Directional=0, Point=1, Spot=2. Unused records remain zero. Directional/Point cone cosines are both one. The value identity is exactly SHA256 UTF8 of `render-lighting-v1\n` + ordinal IDs joined by newline + newline + lowercase hexadecimal of all 1040 bytes.

Browser validation compares the two owned declarations, logical resource kinds/types/semantics, exact float32 values, padding and value hash. JSON decimals are rounded to float32 before shape checks, matching C# `GetSingle` / Restore. For the two Spot cosine values only, two float32 ULPs account for host math library differences; the actual uploaded inner cosine must still exceed the outer cosine. Float32 π/2 is legal, including its very small negative outer cosine. A positive JSON range that underflows to float32 zero is rejected.

Each declared pass owns its own uploaded 1040-byte Uniform, even if primary and Layer use identical values. Group2/binding0 and binding6 bind their respective buffers, and Layer lighting continues to use its private Surface, Depth and Identity. The device must support a Uniform binding of at least 1040 bytes; the fixed 256 MiB transaction budget includes every owned Light buffer. Light data adds no Storage binding, so lighting still uses one output Storage buffer.

Changing only light values produces a new owned Plan/manifest and retains the same Shader cache keys and products. A new Plan is prepared/applied through the existing candidate owner transaction; this stage has no dynamic per-light setter or gameplay WASM update API. Caller changes to input collections, exported byte arrays or manifest objects cannot mutate an accepted owner. Draw rejection preserves accepted Color, Depth, History and static Light buffers; owner disposal reclaims its Light buffers without reclaiming externally owned Scene assets.

## Remaining scope

Actual Directional/Point/Spot GPU radiance, pixel agreement, rendering quality, GPU time and driver memory remain unverified in the Linux build-host/fake-device scope. New common Windows GBuffer/Layer adapters remain explicitly unsupported. General Color/Compute HDR Cube sampling, true Shadow producers/caster packets, dynamic batched C# WASM host updates and SDK publication are subsequent stages. The existing Forward and Vulkan lighting routes are preserved separately.
