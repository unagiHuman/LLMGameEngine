# Optional WebGPU Compute history

`webgpu-temporal-compute.mjs` defines an execution policy and GPU helper sources; `webgpu-temporal-runtime.mjs` integrates them with the owner and `webgpu-authoring.mjs`. This changes neither the published authoring plan nor Windows CoreCLR/Vulkan execution. No policy is enabled by default.

## Supported scope

Select post-geometry Compute passes with two RGBA32F outputs, `dummy` input, UV-only numeric input and no numeric History, History clocks or motion-table dependencies. A `ray-reprojection` policy must name an existing sampled `depth2D` or `layerDepthBuffer` resource. The frozen Ocean publication admits visible-cloud transport and air transport. Water Signal is intentionally excluded by its History clocks.

`exact` reuses only a cache produced by full execution with an identical complete input signature. `ray-reprojection` is an explicitly labelled approximation: refresh one of two/four pixel phases, reproject the remaining pixels from accepted history, reject disocclusion, depth mismatch, excessive angular/pixel displacement and expired pixels. This initial volume policy permits camera rotation and rejects all eye translation and orthographic views. A volume has no single surface anchor, so arbitrary translation cannot be safely treated as surface reprojection.

The maximum age is one frame for two phases or at most three frames for four phases. This bounds staleness, not an HDR error norm. Nearest old rays and depth tolerances can still change appearance. A quality contract and real moving-camera comparisons are required before enabling a policy for a shipped scene. Approximate pixels intentionally do not evaluate the current authored kernel; final finite-value validation remains mandatory, but it cannot certify unevaluated arithmetic as an eager error oracle. Exact/default execution retains that oracle.

## Runtime option

Pass IDs are supplied by the caller rather than hard-coded in the module. For example:

```js
const temporalCompute = {
  passes: [{
    passId: selectedVolumePass,
    mode: 'ray-reprojection',
    depthResource: selectedDeviceDepthResource,
    refreshPeriod: 2,
    maxAgeFrames: 1,
    maxTranslationMeters: 0,
    maxRayAngleRadians: 0.01,
    maxReprojectionPixels: 32,
    absoluteDepthTolerance: 0.05,
    relativeDepthTolerance: 0.025,
    qualityContract: 'project-specific measured volume quality policy',
    temporalResources: []
  }]
};
// Passed to CommonRenderer as options.temporalCompute; generated game profiles
// may provide the same optional temporalCompute property.
```

Changed uniforms, parameters, reset/exposure/appearance, immutable assets, scene identity or non-depth producer generations force full execution. Depth content changes use GPU disocclusion tests; depth `semanticKey` changes still invalidate everything. If animated input fields are explicitly listed in `temporalResources`, only their content-generation changes may cross the bounded history interval; their semantic identity must remain unchanged. For air, a changing coast/spray field needs this explicit quality decision. Without it, the module refreshes instead of silently using stale spray. Do not list arbitrary dynamic resources to force a benchmark improvement.

`renderer.inspectTemporalCompute()` reports successful executions, exact reuses and frames selected for reprojection, plus the last reason. Reprojection frame counts do not establish how many pixels passed GPU rejection or a performance gain. `renderer.resetTemporalCompute(passId)` invalidates one selected pass; omitting the ID invalidates all. Reset does not advance the accepted frame or private cache. Ordinary History resets, owner replacement and failed-frame rollback are covered by the same transaction.

## Internal dependency identities

Construct `TemporalComputeState` after ordinary manifest validation. `begin()` opens a pending frame. Before the selected original Compute dispatch, call `decide(pass, extent, context)` with:

- The current 44-float view and the exact 16-float original `Parameters` upload, including exposure/extent.
- Stable `resetKey` and `appearanceKey` strings covering reset epochs, scene/publication replacement and exposure/appearance changes.
- A trusted internal Map for **every sampled resource**, containing `{valid: true, contentKey, semanticKey}`. Immutable assets use verified hashes. Retained producers use the accepted/pending dependency generation. Raster/depth identities must include all contributing meshes, topology, material/deformation identities, transforms, geometry producer generations, camera/projection, layer selection and raster mode. Shadow identities also include its matrix/uniform inputs. History reset/candidate state must never be conflated with accepted state.

These stamps are not user-provided truth. A producer generation that changes every frame is conservative but offers no exact hit. Repeated CPU frame metadata alone cannot prove dynamic GPU data unchanged. `valid: true` must come from an accepted validated producer or a producer safety/validation step in this transaction. Missing identities throw before the policy decision. Avoid globally hashing frame clocks into unrelated static assets, and avoid omitting those clocks from resources they actually affect.

`execute` clears the mask and runs every original invocation. `exact-reuse` copies all cached output bits without ageing an original pair. `reproject` performs the bounded per-pixel checks. After an approximate frame, the state does not claim that identical subsequent inputs make the mixed-age cache exact.

## GPU integration and ownership

1. Use `temporalComputeAllocation(width,height)` in the owner/binding budget before allocation. Allocate two STORAGE caches (`cacheBytes`, ten raw words per pixel), one r32uint mask texture (STORAGE_BINDING | TEXTURE_BINDING) and a 400-byte UNIFORM buffer. Each cache stores two complete float4 output records, device depth and age. At 960x540 this is 43,546,000 logical bytes per pass, about 41.5 MiB. Register all four objects with owner disposal; check buffer, texture and sampled-texture limits.
2. Prepare `temporalComputeShaders({hasDepth})` through the existing pipeline preparation/error scopes. The depth texture must be the **same device-depth source** read by the selected original kernel: `owner.depth` for the common depth sample, or the matching layer's `copiedDepth` for a layer-depth sample. Neither world/view-depth guides nor another layer are interchangeable. Pack uses that same source at the original low-resolution pixel's nearest full-resolution UV.
3. Upload `temporalComputeUniforms(decision, owner.view, outWidth, outHeight, depthWidth, depthHeight)`. Bind reproject group 0: uniform 0, accepted cache 1, current first/second raw u32 output buffers 2/3, current device-depth sampled texture 4, mask storage texture 5. Dispatch ceil(outWidth/8), ceil(outHeight/8).
4. Append `maskDeclaration` to the vetted original WGSL, then insert `maskReturn(actualInvocationCoordinate)` after its invocation bounds check and before any authored expression. Add bind group 1 binding 0 for the sampled r32uint mask. The mask uses a sampled texture, so it does not consume a ninth storage-buffer slot. Keep the original group 0 layout, argument uploads, generated kernel, finite guards and wrapper output checks. This modification is only for the opt-in runtime pipeline; leave verified Cook WGSL files and published hashes unchanged. The caller must establish the exact entry-point/bounds-check location, and map diagnostics for the inserted runtime line.
5. Invalid or scheduled pixels run the original kernel unchanged. Masked pixels already have both output records copied by the preceding reproject pass. Preserve the ordinary full-resource finite guard and its 16-byte receipt. Pack group 0: uniform 0, current first/second outputs 1/2, candidate cache 3, matching device-depth sampled texture 4, mask sampled texture 5. Dispatch after all original writes; packing preserves raw output bits.
6. Swap accepted/candidate caches and call `state.commit()` only with the transaction that successfully validates and accepts output/history/presentation. Failure calls `rollback()` and keeps the accepted cache, accepted phase and age unchanged. Full reset calls `reset()`. Candidate-cache and mask contents need not survive failure. Free all private objects on owner disposal/replacement. Do not add a CPU image/depth readback or a GPU wait solely for this policy.

The wrapper consumes one additional sampled texture and one additional bind group. Check those limits against the reflected original pipeline before compiling. Helpers alone do not skip the expensive kernel; the mask branch and binding are required. A policy selection without these integration steps must not report reduced work.

## Focused checks

`node eng/verify-webgpu-temporal-compute.mjs --manifest <authoring.manifest.json> --output <new-report.json>` checks option bounds, complete signatures, exact reuse, rotation/translation, disocclusion, age, appearance/reset/uniform/resource invalidation and rollback. It uses CPU references and generated-source inspection. It does not compile WGSL, run a GPU, verify pixels or certify speed/quality.

After integration, the required focused GPU checks are default output equality, opt-in original-versus-reprojected cloud/air pair quality during rotation and translation fallback, near occluder disocclusion, changed cloud/sun/coast inputs, failed candidate retention, reset, ownership recovery and actual per-pass GPU work/time. Report any age/sampling error and additional cache memory explicitly.
