# Examples and components by purpose

The SDK examples are starting points for the public API. They do not certify natural appearance, temporal quality, performance, or every target. Follow each linked example for its inputs, build and run steps; indexed diagnostic codes can be looked up with `find-api.ps1 -Code`.

| Purpose | Example and principal types | Scope and quality |
| --- | --- | --- |
| Coastal FFT waves, foam, atmosphere, clouds | [coastal-water](../examples/coastal-water/README.md): `CoastalWaterPreset`, `OceanFftAuthoring`, `WaterFoamComposition`, `AtmosphereSkyAuthoring`, `VolumetricCloudAuthoring` | Composes public parts for WindowsDeferred; the water and sky appearance and motion are still being adjusted. |
| GPU terrain grass and wind | [skeleton-gpu-grass](../examples/skeleton-gpu-grass/README.md) | Deferred main view and one directional shadow map. |
| Wind bounds and shadow culling | [Vertex displacement bounds](#vertex-displacement-bounds) | Forward GLSL grass, per-view culling and per-light shadow counts. |
| Shadow in post | [Shadow in post](#shadow-in-post) | Read the Forward sun's depth maps in a GLSL Color pass. |
| Local diffuse light under vegetation | [skeleton-static-probe](../examples/skeleton-static-probe/README.md) | Startup cube bake and a named GLSL receiver in Forward. |
| Sky, distance haze and cloud layer | [skeleton-atmosphere-clouds](../examples/skeleton-atmosphere-clouds/README.md) | Same-view depth and shared sun in HDR Forward. |
| Terrain height in shader | [skeleton-terrain-height](../examples/skeleton-terrain-height/README.md) | Typed height sampled in material and post. |
| GPU particles | [skeleton-gpu-particles](../examples/skeleton-gpu-particles/README.md) | Emitter history and generated geometry in Forward. |
| Planar reflection, mirror | [Planar reflection](#planar-reflection) | `RenderPlanarReflector` and a separate view. Three.js lookup: `Reflector`. |
| Flow-map water | [Flow map water](#flow-map-water) | Author-controlled direction data and translucent refraction. Three.js lookup: `Water2`. |
| Foam advection, waves and other feedback simulation | [Numeric feedback](#numeric-feedback) | Read the previous frame. Three.js lookup: `GPUComputationRenderer` or `ping-pong`. |
| Caustics | [Caustics](#caustics) | Author a repeating GPU texture and sample it on submerged geometry. Three.js lookup: `WebGLRenderTarget`. |
| Light shafts, god rays | [Light shafts](#light-shafts) | Depth input and the Forward sun's cascade visibility for authored GLSL post. |
| Biplanar, triplanar | [Surface projection](#surface-projection) | Author world-space or object-space projections. Three.js lookup: `Texture tiling`. |
| Wet sand, wet rocks | [Wet surfaces](#wet-surfaces) | Drive base color and roughness from wetness. |
| Leaf cutouts and alpha to coverage | [Cutout coverage](#cutout-coverage) | Lit GLSL cutouts share their predicate with shadows. |
| Larger declared scenes | [device-budget](../examples/device-budget/README.md): `RenderResourceProfile`, `RenderBudgetSupport` | Resource and ownership example, not an image-quality or frame-rate claim. |
| GPU2 and present modes | [gpu2-local-window](gpu2-local-window.md), [loop](../examples/gpu2-local-window/FrameLoop.cs): `RenderThreadWindowPresenter`, `RenderWindowPresentationOptions`, `RenderPresentMode` | Explicit FIFO, Mailbox or Immediate; unsupported modes are rejected. GPU1 is the game-skeleton default. Performance and input latency depend on workload and device. |
| Offscreen image | [offscreen-capture](../examples/offscreen-capture/README.md): `ForwardRenderer`, `ForwardFrameCapture` | Reads the same state without a window; not a visual-quality certification. |
| Physics preflight | [physics-preview](../examples/physics-preview/README.md): `PhysicsPreview`, `RigidDynamicsWorld` | Steps a saved clone; not a proof of future behavior. No image-quality claim. |
| Shader expressions | [shader-expression](../examples/shader-expression/README.md): `ShaderExpressionCompiler` | Typed graph expressions and explicit bindings; target restrictions remain. No image-quality claim. |
| GLSL subset | [glsl-shader](../examples/glsl-shader/README.md): explicit typed input bindings and opaque Material / linear Color outputs |
| GLSL vertex deformation and varyings | [glsl-vertex-water](../examples/glsl-vertex-water/README.md): animated opaque Forward mesh with analytic normals and directional shadows |
| Lit GLSL and cutout shadows | [glsl-lit-material](../examples/glsl-lit-material/README.md): standard Forward lighting for authored material fields, with HDR and matching cutout shadows |
| Skeleton sunlight and cutouts | [skeleton-scene-lights](../examples/skeleton-scene-lights/README.md) uses named lit GLSL, a PCF sun, hemisphere light, and a perforated leaf card. |
| Leaf atlas and cutout shadows | [skeleton-leaf-atlas](../examples/skeleton-leaf-atlas/README.md) uses a mipmapped DataTexture for both the leaf card and its shadow. |
| GLSL translucent refraction | [glsl-translucent-water](../examples/glsl-translucent-water/README.md): animated water, opaque color and view depth, and shoreline transparency |
| Skeleton budget declaration | [skeleton-render-budget](../examples/skeleton-render-budget/README.md): `ISkeletonRenderBudget` in `PostModule` sets the scene builder, author pipeline and UI policy; a 90,601-vertex mesh | Budget wiring example, not an image-quality or frame-rate claim. |
| GLSL numerical targets | [glsl-targets-coast](../examples/glsl-targets-coast/README.md): windowed skeleton with vertex data texture, ping-pong foam and a retained sky bake |
| Text overlay | [small-text](../examples/small-text/README.md): `WindowsTextRasterizer`, `TextCookOptions`, `UiCanvas` | Measures and cooks text for actual output dimensions; fonts and visual quality depend on the environment. |
| State and checkpoint | [state-checkpoint](../examples/state-checkpoint/README.md): `GameFormat` | One state for Step, display, inspection and save/load; example appearance is illustrative. |
| Tone mapping and exposure | [tonemap](../examples/tonemap/README.md): `ToneMapOperator`, `RenderAuthoringComposer` | Reinhard or explicit ACES approximation and profile-owned exposure; appearance requires review. |
| Moving light and shadow in direct Forward | [moving-forward-shadow](../examples/moving-forward-shadow/README.md): `ForwardCamera`, `RenderSceneFrame`, `ForwardRenderer` | Recomputes direction and projection together for two captures. Ordinary named-shadow setters retain their direction checks. |
| Moving a named Sun and shadow | [moving-named-sun](../examples/moving-named-sun/README.md): `RenderDirectionalSunValues`, `RenderAuthoringJob` | Explicit Forward material-owned value transaction; reports unverified author dependencies and rejects independent owners. |
| Moving an outdoor Sun | [moving-outdoor-sun](../examples/moving-outdoor-sun/README.md): `RenderDirectionalSunDeferredValues`, `CloudGroundShadowComposition` | Explicit Deferred lighting, fitted cascades and cloud ground-shadow values; caller-owned dependencies remain explicit. |
| Input-driven camera and moving scene object | [scene-camera template](../templates/scene-camera/README.md): `FreeCameraController`, `CameraRigController`, `SceneGraph` | Free and target-following camera input; the example updates an avatar transform and synchronizes the renderer. Physical simulation remains separate. |
| Outdoor sky, fog, exposure and tone | [outdoor sky and fog](../examples/outdoor-sky-fog/README.md): `AtmosphereSkyAuthoring`, `VolumeFogAuthoring`, `RenderAuthoringComposer` | Small Windows Forward composition; parameters and appearance are starting points, not an accepted photorealistic default. |

## Choose an API before building your own
<!-- Search terms: examples by purpose; Three.js examples; technique examples -->

| Need | Available support and limits |
| --- | --- |
| Directional shadows with a moving light | [moving-forward-shadow](../examples/moving-forward-shadow/README.md) changes the direct Forward Camera light. [moving-named-sun](../examples/moving-named-sun/README.md) uses a Forward material-owned transaction; [moving-outdoor-sun](../examples/moving-outdoor-sun/README.md) supplies the complete Deferred/cloud closure. Review the dependency warning. Ordinary named-shadow setters retain their direction checks. |
| Tone mapping and exposure | `ToneMapOperator` and `RenderAuthoringComposer` provide explicit profile choices and exposure. The direct ACES input must already be exposed; see the tonemap example. |
| Text drawn over the scene | `WindowsTextRasterizer` and `UiDocument` provide text textures and image overlay; sizing, font availability and readability remain the author's responsibility. |
| Expressions in a shader | `ShaderExpressionCompiler` parses supported typed expressions into an explicit graph; discard failed candidates and retain the accepted renderer. |
| Water surface | `CoastalWaterPreset` composes public water/FFT/foam parts. The sample is a construction example, not an accepted beach or a complete water solution. |
| Antialiasing | Select `SkeletonPostSettings.TemporalAntialiasing` in PostModule or `RenderTargetProfile.WindowsForwardTaa` in an explicit pipeline. [TAA and render views](../examples/taa-render-views/README.md) |
| Color maps and numeric images | Use an sRGB base map for standard color. Bind RGBA8 Data images by name in GLSL material inputs. Search for `map`, `DataTexture`, `CanvasTexture` or `ShaderMaterial.uniforms`. [Named image binding](render-diagnostics.md#material_texture_binding) |
| Render resolution and pixel ratio | Use `--width` and `--height` for the Windows skeleton's launch size and output pixels. Use `GameShell.AuthorRenderScale` with an authored DisplaySrgb post to scale the internal render. [Product launch options](fast-edit-and-delivery.md#evaluation-and-distribution-launch-options) |
| Orthographic views and pointer picking | Use `ForwardCamera.Orthographic` with an orthographic view-projection. Use `RenderSceneFrame.CreatePicker` to intersect CPU scene meshes or `PointerInput.Ray` to construct a ray. Search for `OrthographicCamera` and `Raycaster`. [Three.js map](threejs-map.md) |
| Sun cascades and shadow or reflection proxies | Use `ForwardLightShadow.DirectionalCascades` for CSM or SunLight. Select color objects per camera and independently select casters per cascade. [Layers and proxies](../examples/shadow-proxy-lod/README.md) |
| Terrain and scattered grass | Build a `TerrainHeightfield` and submit a `TerrainMeshBuilder.Patch` through SceneDraw.Mesh. Scatter cards using `VegetationPlacement.Scatter` and `SceneDraw.InstancedMesh`. Search for `ImprovedNoise`, `TerrainGenerator` or `MeshSurfaceSampler`. [Three.js map](threejs-map.md) |
| Light probes, clouds and aerial perspective | Local probe bake/update and the volumetric cloud and atmosphere recipes require an explicit composition host. The skeleton provides scene environment and cube views. [Three.js map and diagnostics](threejs-map.md) |
| Sky and clouds | `AtmosphereSkyAuthoring` and `VolumetricCloudAuthoring` expose separate composition parts; supply their resources and review the result. |

Use `find-api.ps1 -Query 'foam advection'` to search by technique, `-ThreeJs` for the names below, `-Code` for a diagnostic, and `-Type` with optional `-Member` for exact signatures. For the development host and `-ShaderIteration`, read [fast edit and delivery](fast-edit-and-delivery.md); for FIFO/Mailbox/Immediate and `--gpu2`, read [GPU2 local window](gpu2-local-window.md).

## Measure development frame cost

Search terms: dev session stats; fps after hot reload; per pass gpu time; frame time percentiles; stats.js; 開発中 fps; パス別 gpu 時間

Run `dev-game.ps1 stats 5 -SessionDirectory <session>` in a running CoreCLR skeleton to see FPS, frame-time percentiles, CPU phases and GPU time per pass. The [measurement guide](fast-edit-and-delivery.md#measure-development-frame-cost) describes the result fields and how to compare with a release.

## Non-finite GLSL material output

Search terms: NaN; nonfiniteRecheck

Skeleton GLSL materials normally check only final output. When a development session detects a non-finite value, it re-checks the material at the same tick and view. The session JSON field `nonfiniteRecheck` and the Hint report the first failing node, GLSL file, line and column, and elapsed time. A failed re-check rejects the shader candidate and keeps the previous renderer. See [non-finite shader output](fast-edit-and-delivery.md#non-finite-shader-output).

## Planar reflection

Search terms: reflection; mirror; reflector; planar mirror; planar reflection; instance color; named instance streams

The [render-views mirror example](../examples/render-views/README.md) uses `RenderPlanarReflector.View`, `TextureProjection` and `draw.Views`. Use `find-api.ps1 -ThreeJs Reflector` for the mapping. For water, see the [translucent shader inputs](../examples/glsl-translucent-water/README.md) alongside the mirror example.

Two planar HDR reflections feed lit-by-GLSL translucent water with opaque snapshots. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)

Four posts use per-instance RGB tint and a named vertex stream for height in both the main view and the reflection. [Reflected instances](../examples/skeleton-reflected-instances/README.md)

## Flow map water

Search terms: flow map; flowmap; water2; advected normals

[GLSL targets coast](../examples/glsl-targets-coast/README.md) feeds direction values through a `DataTexture` and reads data and opaque color/depth in a water material. [GLSL translucent water](../examples/glsl-translucent-water/README.md) shows the material inputs. Use `find-api.ps1 -ThreeJs Water2` for the water API.

The flow field in the stream example drives ripples and foam. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)

## Numeric feedback

Search terms: foam advection; ping-pong; ping pong; feedback; simulation; gpucomputationrenderer; previous frame

[GLSL targets coast](../examples/glsl-targets-coast/README.md) shows `previousFrame` foam advection and a flow field in the skeleton. Use `find-api.ps1 -ThreeJs GPUComputationRenderer` for `ComputeGlslSteps` substeps and `find-api.ps1 -ThreeJs ping-pong` for `CompilePass`, `GlslTarget` and `HistoryClock`.

The foam pass in the stream example advances a named numeric history. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)

## Caustics

Search terms: caustics; caustic texture; underwater light patterns

Build an authored numeric texture using the target declaration in [GLSL targets coast](../examples/glsl-targets-coast/README.md). Use the repeat sampler in [GLSL numeric textures](../examples/glsl-numeric-textures/README.md) and bind that field to the terrain material. Use `find-api.ps1 -ThreeJs WebGLRenderTarget` for the corresponding render-target and pass APIs. The SDK examples provide the target and material wiring.

A periodic compute target supplies terrain emission in the stream. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)

## Light shafts

Search terms: god rays; godrays; light shafts; volumetric; volumetric light; crepuscular rays

Use `find-api.ps1 -ThreeJs 'God rays'` to find the Forward sun binding. A Windows Forward Color pass binds `RenderShaderBuilder.ForwardDirectionalShadow` and evaluates `shadowVisibility` at positions along the view ray. [Shadowed light shafts](../examples/glsl-shadow-visibility/README.md#color-pass)

The stream uses reconstructed position and opaque depth to composite artistic shafts. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)

## Vertex displacement bounds

Search terms: boundingSphere; frustumCulled; shadow culling; wind bounds

Declare the maximum local-space distance in `CompileVertex` and set `ForwardMaterial.CullWithVertexDisplacement`. The Forward renderer expands the bounds before applying the instance transform. The example compares the submitted grass and per-map culled instances in development stats and GPU profiles. [Wind and shadow culling example](../examples/skeleton-shadow-cost/README.md)

## Shadow in post

Search terms: shadow in post; post shadow lookup; cascade shadow rays

Bind `ColorSampleBinding.ForwardDirectionalShadow` to the scene light ID and read its visibility at a world position. The example compares 0, 1, 4 and 8 lookups with ordinary texture reads at the same output resolution. [GLSL post shadow example](../examples/skeleton-shadow-cost/README.md#post-の影)

## Surface projection

Search terms: biplanar; triplanar; top and side projection; texture projection; textureNoTile; triplanarNoTile

In an authored GLSL material, derive two or three projected UVs from the position and blend their samples using normal weights. Combine with `textureNoTile` in the [GLSL noise library example](../examples/glsl-noise-library/README.md). Use `find-api.ps1 -ThreeJs 'Texture tiling'` for the repeat-texture sampling API. Projection and blend weights are authored GLSL.

The stream terrain uses normal weights. Three `textureNoTile` projections read nine samples per pixel. The stream example uses `triplanarNoTile` to skip low-weight projections and read three, six or nine samples. It includes a switch and per-draw GPU timing instructions. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md#triplanar-terrain) [GLSL filter notes](glsl-noise-library.md)

## Wet surfaces

Search terms: wet rocks; wet stone; wet sand; terrain wetness

[Coastal shoreline](../examples/coastal-shoreline/README.md) modulates albedo and roughness using a wetness field. For a custom surface, return those fields from `CompileLitMaterial` as in [lit GLSL materials](../examples/glsl-lit-material/README.md).

The stream terrain also drives wet albedo and roughness from world position. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)

## Cutout coverage

Search terms: alpha to coverage; alpha-to-coverage; alphatocoverage; cutout shadows; foliage

Use `CompileLitMaterial` with `discard` for a binary alpha test. For Three.js `Material.alphaToCoverage`, select [Forward MSAA](../examples/forward-msaa/README.md), use `BuildAlphaToCoverageSurface` with `materialOpacity`, and set `ForwardRasterState.AlphaToCoverage` on the material.

The stream foliage uses a complementary binary dither in both passes for the Forward leaf transition. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)

## Cutout shadow textures

Search terms: alphaTest; leaf shadow; cutout shadow texture; customDepthMaterial

Use `CompileLitMaterial` with `discard` and a named material sampler. The same mipmapped DataTexture supplies leaf coverage in the color and shadow projections. Shader view inputs follow the camera or light for the current pass. [Leaf atlas example](../examples/skeleton-leaf-atlas/README.md) [Cutout diagnostics](render-diagnostics.md#shader_glsl_discard_shadow)

## Forward leaf LOD crossfade

Search terms: LOD crossfade; forward foliage; alpha dither

Blend near and far foliage cards with complementary distance-based dither and the same cutout in their shadow programs. [Skeleton stream techniques](../examples/skeleton-stream-techniques/README.md)
