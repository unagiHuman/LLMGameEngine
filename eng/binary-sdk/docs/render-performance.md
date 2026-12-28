# Rendering performance: measure first

## Where to start

<!-- Search terms: rendering performance; frame rate; frame time; fps; optimize; slow -->

Start Windows GPU1 development with `dev-game.ps1 start -PresentMode Immediate` and use `stats 10 -ProductPacing -Views 1,3,6 -SessionDirectory $session -Json` to compare frame cost. At 60 Hz, FIFO can hold frames at about 16.67 ms when the GPU finishes earlier. IMMEDIATE lets the same workload expose its frame-interval differences. For a product comparison, pass `--present immediate` with `--stats` and match the camera, render and window sizes, GPU, warmup and sample duration. Check the actual mode in both results and measure with other builds and games stopped. Run `release-game` when preparing delivery. [Development timing commands](fast-edit-and-delivery.md#measure-development-frame-cost).

1. [Keep static objects registered](#static-objects) in `SetupScene` and update only what changes.
2. [Use retained instancing](#retained-instancing) for many copies of a mesh. Group trees and other repeated objects by mesh, material and, where useful, visibility or LOD.
3. [Budget shadow maps](#shadow-map-cost). Use `CoverageProjectedMip` for eligible cutouts and `SelectedCascade` for eligible receivers, then tune distance, layers and filtering.
4. [Limit planar reflections](#planar-reflection) to the necessary layers and resolution.
5. [Measure again](fast-edit-and-delivery.md#measure-development-frame-cost) after each change. Check the images as well as the timings.

Replace expensive per-pixel procedural patterns with [baked mipmapped textures](../examples/skeleton-texture-bake/README.md).

A half-resolution `GlslScreenTarget` dispatch shades about one quarter as many pixels; step count, full-resolution resolve and scene rendering still contribute to the total. [Depth-aware shafts example](../examples/skeleton-halfres-shafts/README.md)

## Rendering opt-ins

<!-- Search terms: faster; performance; frame time; msaa; alpha-to-coverage; half float; rgba16f; taa; gpu2; two frames in flight -->

On Windows Forward, compare MSAA with alpha-to-coverage (`Msaa` and `ForwardRasterState.AlphaToCoverage`), half-float HDR color (`HdrColor = Rgba16Float`), or `TemporalAntialiasing`. Inspect two-frame submission with `MaxFramesInFlight` and compare it with one frame in flight. Choose using frame time, input latency and moving images.

See the [MSAA and half-float example](../examples/forward-msaa/README.md), [alpha-to-coverage example](../examples/forward-raster-state/README.md), [TAA example](../examples/taa-render-views/README.md), and [local Forward submissions](#local-forward-submissions). An eligible local presenter already defaults to two in-flight submissions. The explicit `--gpu2` option uses a separate render thread. MSAA with alpha-to-coverage requires an eligible cutout material and multisampling. Compare MSAA and TAA separately.

Set `ENGINE_RENDER_NATIVE_SIZE_OUTPUT_PACK=1` before starting a Windows Forward game to pack the retained pre-UI color directly when render and output sizes match. `ReadPipelineTensor("scaled")` reads that same color buffer. Compare image bytes before adopting the option because it skips the default bilinear coordinate arithmetic.

## Static objects

<!-- Search terms: retained scene; static objects; scene preparation -->

Register meshes, materials and static objects once in `SetupScene`. Keep their handles and change only the affected transforms, materials or camera in `UpdateScene`. See the [retained scene guide](retained-scene.md).

## Retained instancing

<!-- Search terms: instancing; instances; draw calls; instance batching; retained instances -->

Use `AddRetainedInstances` in `SetupScene` when many objects share a mesh and material, such as trees, rocks or tiles. Replace a changed group with `ReplaceRetainedInstances`. For moving rows, register with `AddInstances` once and send changed ranges with `SetInstanceTransforms` in `UpdateScene`.

Use the [static instances skeleton example](../examples/retained-instances/README.md#static-instances-in-the-game-skeleton) and [measure scene preparation](#gpu1-frame-preparation). Place spatial clusters in separate groups when that helps visibility and LOD selection.

In `game-three`, initialize an `InstancedMesh` before its first draw. After the first draw, set `instanceMatrix.needsUpdate = true` to submit edits made with `setMatrixAt` or through the matrix array. Changing `count` or scene visibility updates which instances are drawn. When the renderer can prove that the retained rows and view selection are unchanged, it keeps the packed instance data and the main and offscreen selections. A moving camera reruns visibility for the affected view and can gather the same packed transforms in the new draw order.

For ordered Three opaque draws, Vulkan groups consecutive packed rows with the same geometry, material, priority, view-layer membership, winding and shadow binding. Equal priorities retain their original order. The rule also applies to eligible depth-prepass draws and to ordered layers drawn into the same target. Transparent batches retain their object sort and their face pass order. Look for `THREE_INSTANCED_MESH_SPLIT` when a required difference yields additional draws.

On Windows Vulkan Forward, owned frames can reuse validated material, view, and capacity declarations. A typed author uniform update keeps its declared layout and updates the numeric buffer. A transform update keeps the raster preparation when it preserves the draw assignment and winding. Changing materials, view attachments, resources, or the device budget runs the applicable checks again. The renderer reuses the compiled graph's pass and barrier plan and continues to record commands for the current visible rows and attachments.

Set `ENGINE_GPU_PROFILE_VIEWS=1` with GPU profiling to see the request and variant costs inside raster preparation and the setup, barrier, and pass costs inside command recording. For repository verification, set [`ENGINE_GPU_PROFILE_FULL_VALIDATION=1`](render-diagnostics.md#engine_gpu_profile_full_validation) before launching the process.

## Shadow map cost

<!-- Search terms: shadow performance; shadow map; cascaded shadows; shadow casters; pcf -->

Check shadow cost per map. Use `CoverageProjectedMip` for eligible cutout casters and `SelectedCascade` for named Forward receivers, then tune map resolution, range, caster layers and PCF radius. The generated skeleton selects these two variants. See [cutout depth](#cutout-depth-passes), [receiver details](#color-shadow-receiver), and [view and shadow geometry selection](../examples/shadow-proxy-lod/README.md).

## Planar reflection

<!-- Search terms: reflection; reflection resolution; mirror -->

Use `RenderPlanarReflector.View` with only the layers the mirror needs. Set a fixed or relative extent appropriate to its screen coverage and check shadow cost in the extra view. See the [planar reflector example](../examples/render-views/README.md#平面の鏡) and [color view pipeline statistics](#color-view-pipeline-statistics).

## Image textures

<!-- Search terms: texture; image; image loading; mipmaps -->

Load PNG/JPEG through `draw.Assets.Image` in `SetupScene` and reuse it across materials. Select color space for the data and generate mipmaps for textures likely to be minified. See [asset reload](../QUICKSTART.md#reload-assets-in-a-windows-game-skeleton) and the [texture example](../examples/threejs-discoverability/README.md#texture).

## Authored Three GLSL

Windows Vulkan Cook uses vector intrinsics for common Three GLSL math and applies affine matrices to vectors without building a temporary matrix product for a single point. `ShaderMaterial` and `RawShaderMaterial` provide their own lighting. Their color shaders skip fixed Forward lighting and shadow filtering. The vertex product exports the locations read by its cooked color fragments, including screen-data and depth variants when present. Author-linked varyings, coverage, and object identity stay available where used.

For the linked Three color vertex, Cook packs static component selections into vector swizzles and loads the raster view-projection uniform as one matrix. It uses the existing four instance rows for both the raster and the author transform when they consume the same point. A typed `projectionMatrix * (viewMatrix * point)` that reads the built-in Three matrices directly can use a projection-view matrix precomputed once per view. This matrix uses Three's OpenGL convention; it does not replace the Vulkan raster matrix. Independent reads of projection or view matrices, author overrides, shadow vertices, and non-Three shaders keep their existing inputs. Matrix reassociation can produce small floating-point rounding differences.

The wrapper still converts to the engine clip convention and supplies Forward and render-target inputs. Cook keeps eligible fixed-count sampling loops on the GPU when their straight-line body can use the same derivatives and ignores the induction variable. This reduces static SPIR-V size while retaining the samples executed per iteration. Use draw timing alongside instruction counts. The fixed numerical and `ENGINE_THREE_GLSL_CHECK_NONFINITE=1` paths keep their existing arithmetic and checks. [Three.js differences](threejs-differences.md)

## Antialiasing cost

<!-- Search terms: MSAA; TAA; FXAA; antialiasing; multisampling -->

Compare MSAA and TAA at the same resolution and camera settings. Include the MSAA sample and resolve work or the TAA resolve, history copies and motion preparation. Check fine edges in stills and in motion. See [Forward TAA CPU preparation](#forward-taa-cpu-preparation) and the [MSAA example](../examples/forward-msaa/README.md).

With Windows Forward TAA, the skeleton's default `PostModule` output feeds the resolve. With `SkeletonPostSettings.AfterToneMap = true`, the resolve runs on the input before tone mapping and the `PostModule` runs afterward. Trace the input bindings for authored passes. A pass contributes to the TAA resolve when its output reaches the resolve's color input. An auxiliary target sampled only by a post after TAA is outside that accumulation.

TAA blends the current sample with reprojected, validated history. Changing jitter or time-varying noise in the resolve input can converge across frames. A screen-space pattern that supplies the same value at the same pixel in a static view persists across that average, and effects added after the resolve bypass it. Use [original-size review crops](fast-edit-and-delivery.md#inspect-captures) to check fixed dither and one-pixel patterns.

## Measurement details

Use the same scene, camera, resolution, device, warmup and frame count when comparing changes. Record frame-time distribution and input latency as well as GPU time; a faster GPU does not guarantee responsive input. These are diagnostic measurements, not a frame-rate or image-quality guarantee.

1. **Timing:** for the supported local GPU2 presenter set `RenderWindowPresentationOptions.GpuFrameTimingDirectory` to a new directory. It records per-frame GPU timestamps after ordinary fences; `InspectGpuFrameTimingFailure()` reports output failure. The game-skeleton command line does not expose this directory; a custom host can set the option. See [GPU2 timing and limitations](gpu2-local-window.md). Timestamp-only records are not per-pass attribution; unavailable query data stays unavailable.
2. **Resolution and upscale:** the explicit Vulkan pipeline exposes `RenderPipelineSettings` render/output extents and `RenderPipelineShaderPaths.PresentationUpscale` with `RenderSpatialUpscale` Bilinear, EdgeAware, Fsr1 or Nis when their supported presentation path and shaders are supplied. With Fsr1 and the standard effects, `CompactUpscale = true` (shader `fsr1-compact.comp.spv`) replaces the two full-size RGBA32F planes, 66 MB at 1920x1080, by one 8 MB plane; the pre-UI picture can then not be read back. Its 10 bits a channel round the picture before sharpening: on Windows the result differed from plain Fsr1 by at most 4/255 at `PresentationSharpness` 0.5 and by up to 17/255 at 1.0, on a fine checker with noise. Query `RenderExtentLimits` and validate the actual profile/device. Lower internal resolution may cost detail; review near/far views and motion. The default game-skeleton does not expose a general resolution/upscale command-line switch.
3. **LOD:** scene authors can select meshes by distance and use the bounded `RenderLodCrossfade` path where its scene, material and motion restrictions permit it. Select thresholds for the scene and inspect transitions; the default skeleton has no automatic universal LOD switch.
4. **Scene preparation:** register shared geometry, materials and instances in SetupScene. Update changed values in UpdateScene and let the shell reuse the validated scene. See the [dependencies and compatibility paths](retained-scene.md).
5. **Presentation:** The game skeleton uses its local Forward presenter and FIFO by default. Eligible calls to `BeginPresent` can submit two frames on the renderer's owner thread. This includes the built-in finish (`RenderPipelineSettings` without a `ColorPipeline`) and `ForwardFrameInput` values: a loop that calls `Present(frame)` and does not use its observation can call `BeginPresent(frame)` instead, and `EndPresent()` before it reads results. Deferred and neural frames still wait; `InspectFramePacing().FallbackReason` names the reason. `--gpu2` still selects the explicit render-thread presenter. `--present fifo|mailbox|immediate` selects the present mode and `--fps-cap display|off|number` controls the pre-input frame cap. See [present choices](gpu2-local-window.md).

### Window present path and output size

`ForwardRenderer.CreateDefaultPresentation(paths, width, height, WindowPresentPath.RendererDevice)` (or `WindowPresentPath.DxgiFlip`) chooses how the local (GPU1) window is presented. `SeparateDevice` (default) copies the output on a second Vulkan device. `RendererDevice` copies and presents on the renderer's own device and queue: it removes the second device's work from the middle of the frame, but the copy then sits on the renderer's queue. `DxgiFlip` (Windows) shows the output through a D3D11 FLIP_DISCARD swapchain on the same adapter; Immediate needs tearing support, else `GPU_PRESENT_DXGI_TEARING_UNSUPPORTED`. Neither changes to another path silently. Both reject renderer replacement (`ReplaceWindowResolution`) with `GPU_PRESENT_RENDERER_DEVICE_REPLACE`; the render-thread (GPU2) presenter keeps the separate device.

`CreateWindowPresenter(window, mode, WindowOutputSize.FollowClient, outputScale)` makes the output follow the window client size (times `outputScale`) on the same renderer; `Resize` and `ResizeOutput(width, height)` reallocate the output and keep the previous size on failure. It needs `RendererDevice` or `DxgiFlip` and a whole-frame recorder; the engine Forward without a recorder changes size by `ReplaceWindowResolution` and reports `GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED`. The default `WindowOutputSize.Fixed` keeps the created size.

### Local Forward submissions

`ForwardRenderer.CreateWindowPresenter(window, presentMode, new RenderFramePacing(MaxFramesInFlight: 1))` selects the single-submission path. For a prebuilt game that uses the default presenter options, set `ENGINE_MAX_FRAMES_IN_FLIGHT=1` before starting it. The default limit is two. `EndPresent` drains queued frames in order. With two local submissions in Immediate mode, the presenter queues the oldest image's window copy and records and submits the next draw into the spare shared image. It waits for the copy before calling Present and acknowledging release of the copied image.

Both draw slots use one graphics queue. Per-slot upload memory holds mutable CPU values until their fence completes. Ordered copies update persistent scene buffers and the queue uses the same view, shadow, and post images. A change that replaces a resource waits for all its submitted readers. Explicit DeviceBudget accounts for the extra slot resources and can select one submission if the extra allocation is rejected.

Forward TAA, View-scoped History and transparent temporal material attachments can use both local slots. TAA resolves the main view using the existing History pair and jitter sequence. A material can sample an offscreen view such as a planar reflection during the same draw. Motion and History select the previous submitted frame. Public completion data becomes available after the fence. When an in-frame History reset has pending draws, the renderer completes those draws before clearing the affected History.

Local submissions can sample a 2D view's color or retained depth in post with two frames in flight. Each slot binds its own descriptors and extent metadata. The graphics and post commands stay ordered on the same queue, so view images are reused and a retained inactive view still supplies its previous result. Changing the view attachments can require an owner fence before reusing or replacing them.

Local submissions fall back to one slot for generated or deformed geometry that needs GPU validation, inline finite-value checks, development nonfinite markers, full producer profiling, output viewports, a dynamic color schedule, active cube capture or cube replacement. A completed cube bound through a material can be sampled by both slots. The explicit render-thread presenter retains its own feature restrictions.

The skeleton's product stats print `DISTRIBUTION_FRAME_PACING` with the most recent fallback, the peak pending count, owner fence waits and the number of in-frame temporal resets that drained pending work. Development `stats -ProductPacing` reports pacing counters in `framePacing`. Its separate `gpuProfile` frame returns pass times, view and draw timestamps, and shadow and color pipeline statistics. Use the primary sample to compare frame intervals. `ForwardWindowPresenter.InspectFramePacing()` reads the local producer counters without waiting. `OwnerFenceWaits` counts fences that were unsignaled when checked and required a blocking Vulkan call. `OwnerFenceWaitMilliseconds` and `OwnerFenceWaitReasons` report the time, reason and last involved frame sequences. Set `ENGINE_LOCAL_FRAME_FALLBACKS=1` to trace restriction changes and print these counters at shutdown. Set `ENGINE_GPU2_TIMING_DIRECTORY` to record per-frame local producer fence and commit timings in `producer-local-*.ndjson`. For low-overhead GPU submission intervals, set `ENGINE_GPU_PROFILE_INTERVAL_DIRECTORY`.

Two queued submissions can add a frame of latency between the sampled input and presentation. Callers that require the closest control response can select one submission. Explicit synchronous `Present` and offscreen capture use the completed-frame path.
6. **Pass work:** set `ENGINE_GPU_PROFILE_DIRECTORY`, `ENGINE_GPU_PROFILE_SCENE=1`, and `ENGINE_GPU_PROFILE_WORK=1` on Windows HDR Forward to record the indexed mesh triangles submitted per main view, additional view, transparent pass, and local shadow map. Shadow entries also count draws that use a cutout fragment. The triangle count is before raster clipping and excludes indirect, UI and fullscreen draws. Use `ENGINE_GPU_PROFILE_VIEWS=1` for individual GPU view and cascade times. In a separate run, use `ENGINE_GPU_PROFILE_SHADOW_DRAWS=1` for contiguous shadow draw groups by material program, mesh and facing. Check `sceneWork.shadowPasses[].omittedDrawTimings` for groups past the 2048-per-frame limit. Use [camera and shadow layers](../examples/shadow-proxy-lod/README.md) to select lighter meshes for expensive views.

### GPU1 frame preparation

Set ENGINE_GPU_PROFILE_DIRECTORY and ENGINE_GPU_PROFILE_FRAME_PREPARATION=1 before starting the game. The producer NDJSON framePreparation object breaks down prepare-before-previous-fence and reports ordered input counts and reuse. The intervals are inclusive when compared with the producer's top-level preparation duration. Combine producer and consumer records by connectionId and sequence. For calibrated CPU/GPU overlap, also set ENGINE_GPU_PROFILE_TIMELINE=1 and use clock.qpcFrequency, clock.gpuTick and clock.qpcTick. Measure wall frame time in a separate run with profiling disabled.


| Cached result | Inputs that invalidate reuse |
| --- | --- |
| Main and offscreen visibility | Owned instance and mesh identities, projection bits, view layer declarations, reflector selection, material IDs and displacement bounds. A changed ordinary mesh can keep the selection during early preparation when the original classifier gives the same result. |
| Packed instance rows | Owned instance rows and their material packing inputs. The full payload also depends on the draw order and attribute offsets. A changed order can reuse the unchanged world, normal and tint bytes. |
| View support and named sampler bindings | Renderer configuration and budget, view declarations and layers, material eligibility and instance flags. Named inputs also depend on their exact material object and library. A completed cube that the frame does not capture keeps the accepted checks while its capture declaration and cube readers are unchanged. A capturing frame and standard base-color inputs use full view checks. |
| Material bindings and native hashes | Exact private material, named view binding, material library and pipeline, including bound texture objects and the target budget. Shadow- and field-dependent bindings and bindings with lights are resolved again each frame. Transient candidates keep the normal ownership checks. |
| Raster requests and compacted shadow ranges | Instance order, material raster state, lighting route, tangents and view layout. For shadow packing, the current map must have the same ordered draw ranges and uploaded immutable instance bytes. |

Capacity, required resources and currently installed GPU ownership are checked on each frame. Register a fixed RetainedInstanceSet with AddRetainedInstances and replace it with ReplaceRetainedInstances. AddInstance is suitable for individual transforms. See [the retained instances example](../examples/retained-instances/README.md).

### Forward TAA CPU preparation

For Forward TAA, the main-view selection uses the unjittered projection with side planes wide enough to include every Halton sample. Rasterization and motion reprojection still use the jittered projection. Additional views keep their own projection and visibility rules. The old `ENGINE_RENDER_FORWARD_TAA_EARLY_SELECTION` switch is no longer read. Set `ENGINE_GPU_PROFILE_FULL_VALIDATION=1` to inspect the exact per-phase path and full motion and appearance checks.

GPU1 keeps the rigid motion rows for an accepted owned scene. It writes the camera header each frame and updates rows changed by the retained-scene journal, including the return to stationary motion. Changed topology and correspondence without an ownership proof use the complete path. Named uniform updates invalidate their own appearance values. `ENGINE_GPU_PROFILE_SCENE=1` records the motion, appearance and selection costs alongside the ordinary frame phases. The `sceneWork.temporalPreparation` counters report written motion rows, hashed assignments, updated material receipts and hashed uniforms.

At 1080p on a retained stream scene, main-view CPU preparation was comparable to MSAA. Retained TAA still prepares a camera header and any changed motion rows. `Describe` can reuse exact private rows and otherwise checks correspondence in the declared order. Measure TAA and MSAA at the same resolution, camera and presentation settings, including time for the TAA resolve and history copies. In a foliage-heavy stream scene, MSAA with alpha-to-coverage was preferred in two of four static comparisons, TAA with binary cutout in one, and one was tied. Compare fine leaf edges in stills and a camera pan before choosing between them.

### Cutout depth passes

Cook named Windows Forward cutouts with `ShaderDevelopmentCooker.ShadowDepth = ShadowDepthMode.Coverage` to compile coverage and the linked vertex inputs it needs. The fixed opaque shadow path already uses a position shader. `CoverageProjectedMip` uses the image sampler for eligible top-level LOD-zero image reads. It is the generated binary skeleton default. Mip selection can change the silhouette and reduce aliasing on distant casters. Measure it separately from the coverage shader with the original sampling rules.

### Shadow instance draws

Windows Vulkan Forward GPU1 compacts surviving instances for each compatibility or scene-light shadow map when the material library uses Coverage or CoverageProjectedMip. It combines ranges by material program, mesh, material and facing. It keeps every surviving instance's matrix, tint and attribute offsets. `ForwardFrameInput.Instanced` must allow instancing. Light-layer filtering runs before compaction and cached maps keep their depth. Each map that merges ranges owns a separate vertex buffer. If the compaction allocation exceeds a budget, the map uses the original ranges.

`RenderSceneFrame.WithShadowInstanceMerging(bool)` and `ForwardFrameInput.MergeShadowInstances` override that selection. `ForwardFrameInput.GroupShadowDraws` controls sorting of existing ranges. Setting it to false also opts out of automatic compaction. Explicitly enabling instance merging enables sorting.

### Static mesh memory

Vulkan places static mesh vertices, indices and any tangents in device-local memory by default. The same buffers serve the main view, additional views, depth and shadow draws. The renderer first tries a host-visible, coherent device-local type, then tries a staging transfer into device-local memory. The transfer's staging buffer is released after its fence. If placement is unavailable within the device or application budget, the mesh uses the ordinary host-mapped upload path.

Generated geometry and meshes with GPU deformation or fixed-topology CPU motion keep their existing upload paths. If an ordinary mesh ID is reused with different vertex, index or tangent bytes during frame updates, the renderer keeps that mesh on the host-mapped update path. CPU comparisons, hashes and bounds use CPU data.

`ForwardRenderer.PipelineMemoryObservation()` lists `mesh/<mesh-id>/vertices`, `indices` and `tangents` with their allocation bytes, memory type, heap and Vulkan memory properties. Look for `DeviceLocalBit` in `Properties`. On unified-memory devices a type can be both host-visible and device-local.

`RenderSceneFrame.WithDeviceLocalShadowGeometry()` and `ForwardFrameInput.PreferDeviceLocalShadowGeometry` allow an optional copy only for eligible Windows Vulkan Forward shadows whose main mesh buffers remain host-side. If the copy is available within budget, it appears under `shadow-mesh/<mesh-id>/` in the memory observation. Keep shadow map extents, camera and caster layers fixed when comparing GPU times.

### Shadow pipeline statistics

Set `ENGINE_GPU_PROFILE_DIRECTORY` and `ENGINE_GPU_PROFILE_SHADOW_STATISTICS=1` for Windows Forward GPU1. The producer NDJSON includes `shadowStatistics.supported` and `shadowStatistics.maps`. Each drawn map records input assembly primitives, vertex shader invocations and fragment shader invocations, along with the size, light, face and Vulkan result. Reused maps have no new query. An unsupported device reports `supported: false`. Unavailable counter values are null. Divide vertex invocations by input primitives for vertices executed per triangle. Fragment invocations divided by map pixels count shader invocations per texel, which can include helper lanes and excludes fragments rejected before the shader.

Run timestamps separately from pipeline statistics. For controlled experiments with profiling enabled, `ENGINE_GPU_PROFILE_SHADOW_TINY_VIEWPORT=1` limits the shadow viewport and scissor to 1×1. `ENGINE_GPU_PROFILE_SHADOW_OPAQUE=1` removes the named cutout fragment. `ENGINE_GPU_PROFILE_SHADOW_MERGE=1` and `ENGINE_GPU_PROFILE_SHADOW_LOCAL_GEOMETRY=1` enable the corresponding optimizations. The tiny viewport and opaque variants change the shadow. For a depth identity check, enable `ENGINE_GPU_PROFILE_SHADOW_DEPTH_READBACK=1` at renderer creation and use `ForwardRenderer.ReadLocalShadowDepthRegion` after the completed Forward frame. It returns the native bytes for one rectangle of a scene-light layer and limits each read to 4 MiB.

### Color view pipeline statistics

Set `ENGINE_GPU_PROFILE_DIRECTORY` and `ENGINE_GPU_PROFILE_COLOR_STATISTICS=1` for synchronous Windows Vulkan Forward GPU1. Each producer frame reports `colorStatistics.supported` and `colorStatistics.views`. A query covers the opaque mesh draws in the main view and in each drawn offscreen 2D view. Its counters are input assembly primitives, vertex invocations, primitives output by clipping, and fragment invocations. Divide vertex invocations by input primitives for vertex work per submitted triangle. Divide fragment invocations by the view width × height for fragment work per pixel, including possible helper invocations. Skipped views and additional output viewports have no query. Vulkan errors or unavailable values are reported as a result code and null counts.

Use `ENGINE_GPU_PROFILE_VIEWS=1` for normal timing. Each `view-publication/<id>` interval covers the post-raster image transitions and format conversion, when needed, inside `view-offscreen-<id>`. In separate runs use `ENGINE_GPU_PROFILE_DRAWS=1` and sum the `main-draw`, `view-draw` or `transparent-draw` intervals for each material/program per frame. Draw timings serialize GPU work and can change the result.

Three light targets with a `depthTexture` and an offscreen `OrthographicCamera` can start without color and object ID attachments. An actual color sampler switch enables those attachments on the next draw of the target, including a producer drawn before the reader in that same frame. An initial binding to `target.texture` keeps color from the start. Check `THREE_TARGET_COLOR` in development diagnostics for the decision and the first feedback read's one-pixel default when no color image is available. `depthOnly = true` requires the depth-only path and diagnoses a direct color binding.

With a profiling output directory, `ENGINE_GPU_PROFILE_COLOR_EXPERIMENT` selects one diagnostic intervention per process.

| Value | Intervention |
| --- | --- |
| `tiny` | Rasterize opaque draws in a 1×1 viewport and scissor. The attachments retain their original size. |
| `half` | Halve the opaque viewport and scissor on each axis. The attachment and post sizes stay fixed. |
| `constant` | Use a fragment that writes constant color and object ID on supported opaque Forward pipelines. |
| `three-transparent-constant` | Use constant color with alpha 0.5 on inline Three `ShaderMaterial` draws with explicit transparent blending. The blend state, geometry and depth test stay in place. Use the time as an estimate of raster and blend cost. The replacement removes texture reads and coverage effects. |

Three authored visual GLSL binds uploaded images to Vulkan samplers. GPU filtering and mips use the cooked texture settings. The ordinary path omits automatic per-pixel nonfinite validation. Measure the ordinary product and use `ENGINE_THREE_GLSL_CHECK_NONFINITE=1` in a separate diagnostic run. The retained numerical buffer can still serve simulation. Its sampled image uses additional device memory and is uploaded on the first frame and when `needsUpdate` changes the pixels.
| `no-shadows` | Select the material variants without scene-light shadow sampling. |
| `no-discard` | Bypass simple discard selections in supported opaque fragments and disable alpha-to-coverage on those pipelines. |
| `front-to-back` | Submit existing opaque batches in stable ascending camera depth order. Explicit render priorities take precedence. |
| `empty-view` | Clear single-sample color views and keep publication work while omitting their scene draws. |

These experiments intentionally change what is rendered. Measure the normal configuration with the experiment variable cleared. For a shipped planar reflection, choose its texture dimensions with `RenderPlanarReflector.View` and `RenderViewExtent.Fixed(width, height)` or `RelativeToOutput(scale)`. The viewport experiment is for measuring fragment cost with fixed attachment sizes.

### Color shadow sampling limit

Call `RenderSceneFrame.WithColorShadowPcfRadiusLimit(radius)` or set `ForwardFrameInput.ColorShadowPcfRadiusLimit` on Windows Vulkan Forward. A radius from 0 to 4 caps the effective PCF radius for scene-light cascades in the main and additional color views. For materials or views that specify a radius, the smaller applicable value wins. The shadow maps, caster draws, post shadow reads, and point or spot shadow sampling retain their existing settings. Pass null to restore authored sampling. Smaller footprints can change shadow edges, so check the image with the setting enabled.

### Color shadow receiver

`ShaderDevelopmentCooker.ColorShadowReceiver` selects the material wrapper for named Windows Forward lit GLSL scene-light programs that receive directional cascades. The package records the version. New binary game skeletons generate `skeleton-color-shadow-receiver.txt` with `SelectedCascade`. Choose `Legacy` to reproduce the original wrapper when re-Cooking, or leave an existing skeleton without the file. Restart the development session after changing the Cook policy.

`SelectedCascade` selects a cascade before sampling and selects a second cascade inside the existing crossfade band. Set `ForwardMaterial.ShadowPcfRadius = 0` on foliage. Nearest sampling and interpolated map interiors with `RenderDirectionalShadow.WithComparisonSampler()` issue one comparison lookup per selected cascade. Software interpolation and map edges use one 2×2 Gather per selected cascade. The view and frame limits still apply.

### Main-view depth prepass

New `game-skeleton` and `game-three` projects generate `skeleton-depth-prepass.txt` with `Off`. Set the file to `Main` to Cook coverage fragments and use the prepass. Existing skeletons and products without the file use `Off`. Rebuild or restart the development session after changing the setting. A custom host can set `ShaderDevelopmentCooker.CookColorDepthCoverage` and use `RenderSceneFrame.WithDepthPrepass()` or `ForwardFrameInput.DepthPrepass`.

Opaque geometry writes depth first. Authored HDR cutouts use the color vertex program and a reduced fragment that preserves the authored alpha, discard, centroid UV and alpha-to-coverage equation. The color pass uses equal depth with depth writes disabled. The renderer falls back to the original opaque pass when the queue contains unsupported depth, color-write or stencil state, a standard alpha cutoff, an authored fragment depth, or a cutout without a compatible coverage product. The first material fallback per renderer reports `FORWARD_DEPTH_PREPASS_FALLBACK` with the material and reason. Check coplanar surfaces and MSAA edges in production scenes.

For Three scenes, `Main` also covers eligible cutouts in ordered offscreen 2D color views. The renderer processes consecutive eligible draws separately within each scene, including when multiple scenes share a target. It requires cooked color coverage and device-local placement of any additional attribute buffer. Unlit double-sided cutouts can use the same coverage on both faces. Depth-only views, cube faces and output viewports retain their normal path. Check `THREE_DEPTH_PREPASS_SKIPPED` for material exclusions. Compare both settings on your scene because the extra vertex work pays off only when enough fragments are hidden.

Search the named public types with `find-api.ps1 -Type`. There is no universal automatic quality or performance selector; choose supported options explicitly and retain the accepted configuration on failure.
