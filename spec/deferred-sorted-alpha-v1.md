# Deferred sorted alpha v1

`RenderAuthoringBuilder.SortedAlphaLayer(id, linearColor, primaryGBuffer, includeSelection)` declares one late transparent raster after primary GBuffer lighting and before Tone. Canonical common Plan schema11 owns the exact subset and straight-alpha Surface IR. The binary SDK's `browser-surface` Cook adapter emits both Vulkan DPV4 / ColorPlan34 and WebGPU products from this declaration.

Opaque geometry writes the primary GBuffer. AlphaBlend / AlphaAdditive instances are excluded from that raster. The late raster borrows the same camera's opaque Depth and ObjectId, tests depth without writing either plane, and preserves destination alpha. Source RGB is straight linear color and source coverage is texture alpha times factor alpha. AlphaBlend uses `srcAlpha, 1-srcAlpha`; AlphaAdditive uses `srcAlpha, one`. The common C# queue sorts transformed local AABB centers by descending camera depth, with ascending ObjectId ties. Web consumes the C# order; Vulkan calls the same queue builder. Mesh-internal triangle order remains authored.

Vulkan reuses the explicit GPU load/raster/copy layer infrastructure with RGBA32F scratch. Web uses portable blendable RGBA16F scratch and GPU-only storage-buffer format conversion. This introduces half-float rounding on Web; cross-backend byte-identical color is not promised. No regular image readback is introduced. Scratch and output buffers participate in logical allocation budgets, resize/candidate preparation, and disposal.

The first bounded integration supports one primary StandardHalf GBuffer and default identity-vertex, unbound straight-alpha Surface, with no Shadow input, temporal history, extra deferred layers or deformation. Transparent instances cannot cast shadows. Transparent lighting currently uses the explicit Forward camera directional/ambient settings; it does not inherit the opaque Deferred point/spot light table. Opaque materials retain their normal maps, metallic/roughness and explicit Deferred lights. Unsupported combinations fail rather than substituting an opaque path. Explicit selection must contain all transparent and no opaque instances, and must resolve to existing objects before upload. Resource ownership remains unchanged when an invalid candidate is rejected.

No refraction, OIT, per-triangle sorting, transparent self-shadowing, photoreal quality or 60 FPS certification is included.

Example: [scene-deferred-transparency](../assets/showcase/scene-deferred-transparency/README.md).
