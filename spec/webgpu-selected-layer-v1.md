# Common selected Layer Color/Depth v1

2026-10-11. This extends common Render Authoring with one independently lit, same-view opaque selection. It is a generic scene feature; it does not contain an ocean-specific renderer or publish branch. Linux build-host and fake-device results are recorded separately from GPU acceptance.

## Public authoring

```csharp
var b = new RenderAuthoringBuilder();
var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
var primary = b.GBufferLighting("lighting", surface, lightingProgram);
var background = b.Layer("background", surface,
    RenderAuthoringSceneSelection.Exclude(waterObjectId), lightingProgram);
var composed = b.CompositeOver("composition", primary, RenderAuthoringSample.Depth(),
    background.Color, RenderAuthoringSample.Depth(background), opacity: .35f);
var plan = b.Build(b.Fxaa("fxaa", b.ToneMap("tone", composed)));
```

`Layer(id, sourceGBuffer, selection, lightingProgram, uniforms)` owns `.Color`, `.Depth` and `.Selection`. `RenderAuthoringSample.Depth(layer)` and `Depth(layer.Depth)` declare numeric device-depth sampling. A typed graph reads it with `LayerDepthBuffer(name)` / `SampleLayerDepth(resource, uv)`.

Selections contain copied, sorted, unique, nonzero uint ObjectIds, at most 4096. Include selects only listed IDs; Exclude selects every other instance. Empty Include draws nothing; empty Exclude selects the entire submitted frame. Every listed ID must exist in the supplied Scene and in each submitted frame, including Exclude IDs. Missing IDs report `AUTHORING_LAYER_OBJECT_ID` or `WEBGPU_LAYER_OBJECT_ID` before frame GPU writes. The existing Scene/packet schema, opaque material restriction and frame instance capacity remain in force. Layer selection does not use DrawLayer metadata.

One Layer is supported, matching the initial owned Vulkan Layer capacity. Builder ownership, ID uniqueness, finite values, layout capacity and prepass dependency checks remain required. Geometry/material prepasses cannot read current-frame Layer Color, Depth or the virtual selected GBuffer. Current-frame depth cannot feed `WhenInputsChange` reuse.

## Saved declaration and Cook

Layer plans use schema 5 and `deferred-surface-v1`. Plans without Layers retain schemas 1–4 and their previous canonical JSON. A declaration contains exactly `id`, `sourceGBuffer`, `selection`, `colorResource` and `depthResource`; resources derive as `gbuffer-{primaryId}`, `user-color-{layerId}` and `layer-depth-{layerId}`. These names are reserved against other producers. Exactly one corresponding `gbuffer-layer` pass uses virtual `layer-gbuffer-{layerId}` as its input. Duplicate pass IDs and forged Pair declarations are rejected before allocation.

The manifest owns a matching Layer declaration plus `depthArtifact`. Layers are included in the execution metadata hash. The Layer lighting pass retains the primary GBuffer lighting kernel, layout hash, View 176-byte ABI, 320-byte float4-slot author Uniform ABI and 8×8×1 workgroup. Its metadata explicitly identifies both the primary GBuffer and the Layer. Primary lighting cannot claim a Layer ID.

Depth is physically RGBA32F `(deviceDepth,0,0,0)`, sampled logically as Float/None with Nearest/Clamp/LOD0. Its source ABI is `engine-webgpu-gbuffer-layer-depth-v1:{layoutHash}:engine-gbuffer-lighting-compute-v1`, outputChannels is 4 and output Storage binding count is one. It cooks the existing guarded GBuffer reader. A precisely checked background exit stores depth 1 instead of the Color reader's zero; typed source prefixes, source maps, finite/normal/half/UV guards and reconstructed Camera validation remain shared. Foreground depth must be in [0,1).

## Raster and transaction

Layer reraster uses the same Camera, extent, frame packet, meshes, generated safe candidate vertex streams, named/default Material programs and lighting layout as the primary. Original instance-buffer offsets are retained when filtering. A frame snapshot prevents mutation during the prepass receipt wait from changing the uploaded packet's selection or draw order.

Its three RGBA16F planes, R32UInt identity, raster Depth24Plus and copied R32Float depth are private. StandardHalfWithSurfaceUv also rerasterizes full-precision RG32Float UV with a private Depth24Plus and the Layer's own identity texture. The primary's shader products and immutable View/default/extent uniforms are reused. Empty attachments clear to zero and raster depth clears to one. Background Layer Color follows the existing shared Color reader's zero output; sky color remains an explicit authored input.

Depth extraction precedes Layer lighting and all downstream consumers. Public Color and Depth use distinct accepted/candidate buffers and finite guards; explicit Color History copies after candidate validation. Error scopes, finite rejection and failed resize preserve previously accepted public Color, Depth, History, safe vertices and frame counters. Resize candidates reclaim private resources on failure; successful replacement and disposal reclaim the previous owner's resources while retaining externally owned Scene assets.

Private working attachments cost 36 bytes/pixel for Half, or 48 for HalfUV. Public Depth fronts add 32 bytes/pixel and one 48-byte guard. Layer Color fronts and guard are counted with normal pass outputs; its author Uniform adds 320 bytes. Shared primary View/default/extent uniforms are not duplicated. All costs are included in the fixed 256 MiB transaction owner budget; core binding and MRT limits are unchanged.

## Explicit composition and limits

`CompositeOver(id, frontColor, frontDepth, backColor, backDepth, opacity)` requires LinearColor inputs and explicit depths. If front depth is below 1 and strictly nearer than back (or back is background 1), RGB is `lerp(back, front, opacity)`; otherwise back RGB wins. Equal depths choose back. Output alpha is one. Opacity is finite in [0,1]; runtime invalid opacity or depths produce a rejected nonfinite candidate instead of an implicit clamp. This is authored Color/depth composition; it does not introduce transparent material MRT, OIT, depth peeling or transparent geometry History.

The new common Windows adapter reports `TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED`. Existing Vulkan Layer and Forward routes are separate implementations. Actual WebGPU pixels, UV ties, depth ordering, rendering quality, GPU memory/time and Windows adapter acceptance require their own later verification. Linux source/Cook/fake-device checks do not certify those results.
