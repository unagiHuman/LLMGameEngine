# Rendering diagnostics

Use `find-api.ps1 -Code <code>` for the meaning, repair, related public API, and example. `find-api.ps1 -Query` also searches these entries.

## THREE_MATERIAL_PARAMETER

The message identifies an unsupported material property. For `bumpMap` and `bumpScale`, author a tangent-space `normalMap`. For `displacementMap`, `displacementScale` and `displacementBias`, displace the geometry or use a cooked vertex shader. For unsupported Physical volume and dispersion controls, choose the corresponding native Forward options where available.

API: `Engine.Three.THREE.MeshPhysicalMaterial`, `Engine.Three.THREE.MeshStandardMaterial`

## THREE_MATERIAL_MAP

Use a texture created inside `ThreeScene.Create()`, with a `DataTexture`, `TextureLoader` 2D texture or cooked color target. `THREE_MATERIAL_MAP_COLOR_SPACE` identifies a numeric image that needs `NoColorSpace`.

API: `Engine.Three.THREE.MeshStandardMaterial`

## THREE_MATERIAL_VARIANT

Cook each required set of map slots and each enabled/disabled `alphaTest` or `transmission` variant in `ThreeScene.Create()`. To animate `MeshPhysicalMaterial.anisotropy`, declare a nonzero strength or rotation or set `anisotropyMap` before Cook. Change numeric values within the variant or assign a cooked material. `THREE_AO_UV1_NOT_COOKED` requires a first-frame mesh with that material and a two-component `uv1` stream.

API: `Engine.Three.THREE.MeshStandardMaterial`, `Engine.Three.THREE.BufferGeometry`

## GPU_SKIN_MOTION_LAYOUT_REQUIRED

Forward TAA cannot reproject GPU skinning or morph deformation. In `game-three`, leave `TemporalAntialiasing` unset and select screen MSAA with `antialias = true`. Previous deformed positions require a deferred layout with deformation motion and a compatible vertex program.

API: `Engine.Three.THREE.SkinnedMesh`, `Engine.Three.THREE.WebGLRenderer`

## THREE_ENV_MAP

Supply an owned HDRLoader texture or a 2:1 RGBA `DataTexture` with `EquirectangularReflectionMapping`. For a cube texture, declare the captured `WebGLCubeRenderTarget` and its first-frame use. `THREE_ENV_MAP_LAYOUT_CHANGED` requires a new scene generation after changing the baked equirectangular image.

API: `Engine.Three.THREE.MeshStandardMaterial`, `Engine.Three.THREE.PMREMGenerator`

## DEVICE_BUDGET_MEMORY

The allocation would exceed the application's native limit. The message includes the requested bytes and the current native categories and host staging for the requesting renderer and the other renderers on that device. During a development replacement those groups include the candidate and the accepted renderer. A borrowed allocation is charged once and moves to the candidate only after acceptance.

For a Windows skeleton session, `dev-game.ps1 stats` shows current native bytes, host staging and the largest categories. With `-Json`, `memory.NativeBreakdown` and `memory.OtherOwnerNativeBreakdown` show all nonzero categories. With `ENGINE_BUILD_TIMING=1`, a tier 2 candidate's `hostTiming.candidateMemory` includes its high-water mark for the application budget, including reservations and both owners. `ForwardRenderer.InspectResourceBudget()` returns the same runtime accounting for an owned renderer. Use `ColorPipelinePlan.InspectResourceBudget()` for individual logical declarations and storage checks.

`AuthorTargets` includes authored GLSL pass outputs at full resolution as well as explicitly sized targets. `EngineTargets` includes the main raster attachments and the display conversion buffers. Shader-visible instance and vertex attribute storage belongs to `GeometryAndInstances` even when it is CPU mapped. `Staging` and `FrameCopies` show retained host-visible buffers and resources in flight, including texture transfers until their fences complete. The output surfaces shared with the presenter belong to `FrameCopies`.

`ForwardRenderer.InspectMaterialFields()` reports the bound `Image` handle for a Three image sampler and the bound `Buffer` handle for a numerical field.

Compare bytes before resizing a target or when trimming textures. The explicit allocation totals include image footprint overhead where the format has a known logical size. Vulkan descriptor pools, driver allocations and swapchain images have implementation-defined sizes. Windows GPU process counters include allocations beyond this ledger. Imported presentation memory is charged once, at the producer allocation.

## SKELETON_GRASS_POPULATION_COUNT

The frame declares multiple GPU grass populations.

Fix: Declare one `RenderGrassPopulation` in `SceneDraw.GpuGrass`.

API: `Engine.Rendering.RenderGrassPopulation`

Example: [Skeleton gpu-grass](../examples/skeleton-gpu-grass/README.md)

## SKELETON_GRASS_PIPELINE

The scene does not have the Deferred geometry and directional shadow map used by indirect grass.

Fix: Use Deferred StandardHalf and one directional shadow map, with no Deferred layers. For Forward, use CPU-scattered instances.

API: `Engine.Rendering.RenderGrassPopulation`

Example: [Skeleton gpu-grass](../examples/skeleton-gpu-grass/README.md)

## SKELETON_GRASS_VIEWS

The scene combines indirect grass and a RenderViews declaration.

Fix: Use the main view for GPU grass. For additional views or view layers, submit CPU-scattered instances.

API: `Engine.Rendering.RenderGrassPopulation`

Example: [Skeleton gpu-grass](../examples/skeleton-gpu-grass/README.md)

## SKELETON_GRASS_PROGRAM

The Deferred renderer and named material supplied different GPU grass programs.

Fix: Register the same indirect grass surface in MaterialModule and in the Deferred composer.

API: `Engine.Rendering.RenderGrassWind`

Example: [Skeleton gpu-grass](../examples/skeleton-gpu-grass/README.md)

## SKELETON_PROBE_COUNT

The frame declares multiple startup diffuse probes.

Fix: Declare a single static diffuse probe in SceneDraw.

API: `Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob`

Example: [Skeleton static-probe](../examples/skeleton-static-probe/README.md)

## SKELETON_PROBE_RECEIVER

The receiver or its cube sampler is missing from the named material declaration.

Fix: Use an existing scene material, its assigned named program and the program's declared cube sampler.

API: `Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob`

Example: [Skeleton static-probe](../examples/skeleton-static-probe/README.md)

## SKELETON_PROBE_VIEWS

The startup probe was submitted with additional views, Deferred geometry or GPU grass.

Fix: Use one HDR Forward view or use an owned static probe in an explicit host.

API: `Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob`

Example: [Skeleton static-probe](../examples/skeleton-static-probe/README.md)

## SKELETON_PROBE_CAPTURE_SHADOW

The standard startup capture requested an authored shadow map.

Fix: Use StaticDiffuseProbeBakeJob.Bake with an owned pipeline package for authored shadow maps.

API: `Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob`

Example: [Skeleton static-probe](../examples/skeleton-static-probe/README.md)

## SKELETON_PROBE_STATIC_RECIPE

The startup bake options or receiver changed during the session.

Fix: Keep the recipe fixed for the life of the game instance or restart with the new recipe.

API: `Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob`

Example: [Skeleton static-probe](../examples/skeleton-static-probe/README.md)

## SKELETON_PROBE_CAPTURE_SCENE

The capture includes unsupported resources or lighting.

Fix: Use a separate opaque capture scene with standard materials and the camera's directional light.

API: `Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob`

Example: [Skeleton static-probe](../examples/skeleton-static-probe/README.md)

## SKELETON_PROBE_CAPTURE_RETAINED

The temporary capture renderer still has live resources after disposal.

Fix: Inspect the probe capture teardown.

API: `Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob`

Example: [Skeleton static-probe](../examples/skeleton-static-probe/README.md)

## SKELETON_SCENE_COMPOSITION_VIEW

The geometry producer uses a different scene or view ID than the skeleton host supplies.

Fix: Declare one geometry producer with AuthorShaderComposition.SceneId and view main.

API: `Engine.Rendering.Vulkan.AuthorShaderComposition`

Example: [Skeleton atmosphere-clouds](../examples/skeleton-atmosphere-clouds/README.md)

## SKELETON_SCENE_COMPOSITION_MATERIAL

A Forward skeleton composer registered materials directly.

Fix: Declare Forward programs in MaterialModule. Register Deferred G-buffer surfaces in ConfigureScene before declaring Deferred geometry.

API: `Engine.Rendering.Vulkan.RenderAuthoringComposer`

Example: [Skeleton atmosphere-clouds](../examples/skeleton-atmosphere-clouds/README.md)

## SKELETON_DEFERRED_FORWARD_EFFECT

The skeleton selected a Forward-only output format or effect for Deferred.

Fix: Select RGBA32F and omit Forward TAA, MSAA, motion blur, SSR and depth fog.

API: `Engine.Rendering.Vulkan.AuthorShaderComposition`

Example: [Skeleton gpu-grass](../examples/skeleton-gpu-grass/README.md)

## SKELETON_CLOUD_GROUND_SHADOW_FORWARD

The Forward shadow map stores geometry depth. RequireDeferredReceiver checks for a view that can apply cloud transmittance to the selected sun's direct lighting.

Fix: Use CloudGroundShadowAuthoring.Build in Deferred lighting, or submit the Forward sky and cloud passes without the ground shadow.

API: `Engine.Rendering.Vulkan.CloudGroundShadowAuthoring`

Example: [Skeleton atmosphere-clouds](../examples/skeleton-atmosphere-clouds/README.md)

## WORLD_TERRAIN_HEIGHT_STAGE

The shader stage cannot read the terrain height resource.

Fix: Sample terrain on a Color, Compute or Material fragment graph. Supply the source Data texture by its declared sampler name.

API: `Engine.Rendering.Vulkan.WorldTerrainHeightAuthoring`

Example: [Skeleton terrain-height](../examples/skeleton-terrain-height/README.md)

## WORLD_TERRAIN_HEIGHT_MEANING

The terrain position lacks the WorldPosition shader semantic.

Fix: Use a typed WorldPosition expression from the same graph.

API: `Engine.Rendering.Vulkan.WorldTerrainHeightAuthoring`

Example: [Skeleton terrain-height](../examples/skeleton-terrain-height/README.md)

## GPU_EMITTER_FRAME

An emitter's accepted clock, epoch, origin or section list violates its declared options.

Fix: Supply a validated timeline from the emitter controller.

API: `Engine.Rendering.Vulkan.GpuParticleEmitterAuthoring`

Example: [Skeleton gpu-particles](../examples/skeleton-gpu-particles/README.md)

## MATERIAL_RENDER_VIEW_RECEIVE_SHADOW

An instance with ReceiveShadow=false uses a material that reads the render view values (GLSL uniform vec4 uRenderView, or GlslInputs.RenderViewValues). Instances that do not receive shadows are drawn with a frame that does not carry those values. WEBGPU_MATERIAL_RENDER_VIEW_UNSUPPORTED reports the same input in a WebGPU product.

Fix: Draw the instance with ReceiveShadow=true, or remove uRenderView from its material. For WebGPU, remove the input from the browser material.

API: `Engine.Rendering.RenderView2D`, `Engine.Rendering.GlslInputs`

Example: [Three.js map: Changing a material uniform before rendering a view](threejs-map.md)

## RENDER_SHADOW_DRAW_OPTIONS_UNSUPPORTED

A cascaded directional shadow sets RenderShadowCascade.Update, Revision, Layers or RenderDirectionalShadow.WithInstanceLayers, and the shadow is used by a renderer that does not implement them: a named shadow in a render authoring plan or job, a post or material shadow sample, Deferred, or WebGPU. Only Windows Forward light shadows (ForwardLightShadow.ProjectedDirectionalCascades) keep, redraw and filter cascade maps.

Fix: Use the options through ForwardLightShadow.ProjectedDirectionalCascades on Windows Forward, or remove them for this shadow.

API: `Engine.Rendering.RenderShadowCascade`, `Engine.Rendering.RenderShadowMapUpdate`, `Engine.Rendering.RenderDirectionalShadow`

Example: [Three.js map: LightShadow.autoUpdate / needsUpdate](threejs-map.md)

## RENDER_SHADOW_COMPARISON_FILTER

RenderDirectionalShadow.WithComparisonSampler was used on a shadow whose filter is not RenderShadowFilter.Interpolated, or on a single-map shadow. The comparison sampler reads each bilinear tap of the Interpolated filter in one instruction. FORWARD_SHADOW_COMPARISON_UNSUPPORTED means the device cannot filter the depth format linearly.

Fix: Declare the cascades with RenderShadowFilter.Interpolated, or remove WithComparisonSampler. On a device without linear depth filtering, remove WithComparisonSampler; Interpolated gives the same picture with depth reads.

API: `Engine.Rendering.RenderDirectionalShadow`, `Engine.Rendering.RenderShadowFilter`

Example: [Three.js map: sampler2DShadow / PCFShadowMap](threejs-map.md)

## RENDER_SHADOW_CASCADE_LAYERS

A cascade has Layers 0, so it would draw no casters. RENDER_SHADOW_INSTANCE_LAYERS reports instance layer entries with a zero or repeated object ID, or more than 1024 entries. RENDER_SHADOW_CASCADE_UPDATE reports an unknown update mode, or a Revision on a cascade whose Update is not Manual.

Fix: Give each cascade a nonzero layer mask. Unlisted instances use mask 1, so a cascade with Layers 1 draws them. List each object ID once. Use Revision only with RenderShadowMapUpdate.Manual and increase it to draw the map again.

API: `Engine.Rendering.RenderShadowCascade`, `Engine.Rendering.RenderViewInstanceLayers`

Example: [Three.js map: object.layers for shadow cascades](threejs-map.md)
## MATERIAL_PROGRAM_CAPACITY

The skeleton named material program count is 1–8 by default, with at most 128 material IDs. This is the 材質 上限 (material program count limit) for a skeleton without a declared DeviceBudget. The Hint identifies the declared count and current limit.

Fix: Implement ISkeletonRenderBudget in PostModule and set RenderBudgetPolicy(inputBytes: ...) to cover 256 bytes per program and per distinct material ID, including each program's own ID. A declaration over that budget returns DEVICE_BUDGET_INPUT. Development start, updates and the product Cook use the same rule.

API: `Engine.Rendering.Live.ISkeletonRenderBudget`, `Engine.Rendering.Live.ISkeletonMaterialPrograms`, `Engine.Rendering.RenderBudgetPolicy`

Example: [skeleton render budget](../examples/skeleton-render-budget/README.md)

## SHADER_GLSL_DISCARD_SHADOW

Color and shadow evaluate the same authored cutout in their respective projections. The diagnostic gives the offending name and kind, GLSL file, line, column, and a concrete fix in `hint`. A rejected development update retains the accepted process, scene, and frame.

Opaque `CompileMaterial` and `CompileLitMaterial` fragments can [discard in a helper](threejs-reference.md#discard-in-a-fragment-function) called directly or indirectly from `main`. A helper's discard condition includes the branch guarding the call. Keep derivatives and implicit mip selection out of this condition. Use a linked UV or an explicit `textureLod`. Derivatives used only for color can be computed before the call. The pass-local footprint rules below apply to `discard` in `main`.

Fix: Use the material's existing named samplers, including `DataTexture` with or without mips and `Texture2DAsset`. For identical UV and LOD, `textureLod(leafAtlas, vUv, 1.0)` reads the same value in both passes. Implicit `texture()` uses the current pass's footprint. The existing opt-in `CoverageProjectedMip` mode can also promote eligible ordinary image reads at literal LOD zero to the shadow footprint. It leaves explicit DataTexture LODs as authored.
- `vViewDirection` is a world-space direction toward the raster eye. `vMaterialViewDirection` and `vMaterialViewNormal` use the raster view basis. `vMaterialViewDepth` is linear depth and `vMaterialDeviceDepth` is Vulkan raster depth. In color passes these use the active camera, including an additional color view. In shadows they use that shadow map's light projection. Perspective shadow depth starts at the light eye. Orthographic shadow depth starts at the near plane and its view direction is parallel. `BindMaterialCameraProjection()` exposes the corresponding matrix as `cameraViewProjection`.
- An opaque Three `ShaderMaterial` on a shadow-casting mesh reads the directional light's camera matrices and eye when evaluating the shadow. The same rule applies when the vertex shader passes a camera-dependent varying to the fragment.
- In a Three `ShaderMaterial`, `dFdx`, `dFdy`, `fwidth` and `gl_FragCoord` are evaluated by the pass that runs the cutout, so the shadow uses the shadow map's footprint and pixel (`gl_FragCoord.xy` has a top-left origin there). Use `textureLod(leafAtlas, vUv, 0.0)` when both passes must read the same filter level. Elsewhere, use UVs or a linked varying in place of `vScreenUv` or `gl_FragCoord`. For instanced leaf shadows, read the phase with `BindInstanceAttribute` in `CompileVertex` and assign a varying that `CompileLitMaterial` can read. Supply a named material uniform when a value must stay identical in both projections. Keep opaque scene inputs in a separate translucent surface.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [mipmapped leaf atlas](../examples/skeleton-leaf-atlas/README.md), [skeleton sunlight](../examples/skeleton-scene-lights/README.md)

## SHADER_GLSL_COMPILER_STACK

The Slang compiler process ran out of stack while compiling the named shader entry. The diagnostic reports the stage and the GLSL file, line and column when available. If Slang exits before mapping a line, the location points to an authored expression in a helper or the entry. A rejected development update retains the accepted shader.

Fix: Reduce repeated dependencies in manually unrolled expressions. Move independent work into another pass or use a lookup texture for the repeated calculation.

## NATIVEAOT_VSWHERE_MISSING

Windows NativeAOT linking requires vswhere.exe from the standard Visual Studio Installer directory under %ProgramFiles(x86)%. The Windows build entry points add that directory to the link subprocess PATH.

Fix: Install or repair Visual Studio Build Tools through Visual Studio Installer and select Desktop development with C++. Retry release-game.ps1 or build-game.ps1 -Runtime NativeAOT.

API: `build-game.ps1`, `release-game.ps1`

Example: [Windows skeleton build and release](../examples/skeleton-scene-lights/README.md)

## MATERIAL_UNSUPPORTED

A Forward material or serialized base-color pixel is outside the supported representation. Color channels and metallic must be in 0–1, roughness in 0.045–1, and the sRGB base-color pixel must contain four bytes.

Fix: Supply RGBA and keep opaque material alpha at 1 (255 for the byte pixel). Declare the intended blend mode and a matching material program for authored transparency.

API: `Engine.Rendering.ForwardMaterial`

Example: [standard PBR maps](../examples/standard-pbr-maps/README.md), [translucent GLSL](../examples/glsl-translucent-water/README.md)

## SHADER_NODE_BOUNDS

Shader graph nodes, including function bodies and call sites, have reached the selected capacity.

Fix: Check `ShaderGlslCompiler.LastCost` and simplify or split the GLSL. The skeleton modules use `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput)` to check only final output. A development session automatically re-checks a material that produces a non-finite value. Select `ShaderNumericChecks.PerNode` for manual inspection.

API: `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.ShaderGlslCompiler`, `Engine.Rendering.ShaderCapacity`

Example: [skeleton render budget](../examples/skeleton-render-budget/README.md), [GLSL subset](../examples/glsl-shader/README.md)

## PIPELINE_NONFINITE_RESULT

A GPU pass produced NaN or infinity. Windows skeleton development marks affected screen pixels magenta and reports the producer, resource, count and an example coordinate on the first bad frame. A recoverable cooked marker can also identify the GLSL site. Fixed data outputs report element indices. The renderer holds the last accepted History.

Fix: With FinalOutput, the normal check covers only final output. The development session automatically re-checks a non-finite material at the same tick and view. Read `nonfiniteRecheck` and the Hint for the node, GLSL location and elapsed time. Constrain `pow` to a valid base and exponent (use `x*x` for a signed square), `sqrt` to nonnegative inputs, and `log` to positive inputs. Handle a zero denominator and zero-length vector before division or normalization. Select `ShaderNumericChecks.PerNode` to inspect intermediates manually.

API: `Engine.Rendering.Vulkan.AuthorShaderComposition`, `Engine.Rendering.ShaderNumericChecks`

Example: [development and delivery](fast-edit-and-delivery.md#non-finite-shader-output)

## GAME_SHADER_AUTHOR_NONFINITE

The skeleton host rejected an invalid author-shader frame. The inner diagnostic names the affected rendering output. The CoreCLR and NativeAOT product defaults preserve this validation.

Fix: Run the same view and tick in a development session. A material using FinalOutput is automatically re-checked when its final output is non-finite. Read `nonfiniteRecheck` to locate the expression. Repair the domains of `pow`, `sqrt`, `log`, normalization and division. Set `ENGINE_DEV_NONFINITE=reject` before starting development for strict candidate rejection.

API: `Engine.Rendering.Vulkan.AuthorShaderComposition`

Example: [development and delivery](fast-edit-and-delivery.md#non-finite-shader-output)

## MESH_VERTEX_COLOR_VALUE

Vertex tint uses linear RGBA in [0,1].

Fix: For numerical data use `mesh with { VertexColors = null, VertexAttributes = [new ForwardAttribute("vertexData", values)] }` and declare `vertexData` in the vertex shader. Supply one finite `Vector4` per vertex.

API: `Engine.Rendering.ForwardMesh`, `Engine.Rendering.ForwardAttribute`

Example: [vertex streams](../examples/vertex-streams/README.md)

## INSTANCE_COLOR_VALUE

Instance tint uses finite, nonnegative linear RGB. Components may exceed one to brighten the material before tone mapping.

Fix: Remove negative or non-finite tint components. For signed numerical data use `instance with { InstanceColor = null, InstanceAttributes = [new("instanceData", ShaderValueType.Float3, new Vector4(value, 0f))] }` and read the named instance input in the vertex shader.

API: `Engine.Rendering.ForwardInstance`, `Engine.Rendering.ForwardInstanceAttribute`

Example: [vertex streams](../examples/vertex-streams/README.md)

## MATERIAL_FIELD_EXTENT

A retained RGBA32F material field has a width or height outside 1–512 for a regular field.

Fix: Select an explicit `RenderBudgetPolicy` with `targets.UseDeviceBudget(policy)` (skeleton: `ISkeletonRenderBudget`) before declaring a larger fixed field. Budget width × height × 16 bytes for RGBA32F or × 8 for RGBA16F, plus mip levels and upload staging. The owned buffer and dispatch must fit the device. An explicit row atlas allows 2–4 rows, width and slice height at most 512 and total height at most 1024.

API: `Engine.Rendering.RenderMaterialFieldBinding`

Example: [GLSL targets and material fields](../examples/glsl-targets-coast/README.md)

## FORWARD_LOCAL_SHADOW_LIGHT_TYPE

The shadow declaration disagrees with the light kind. A directional light needs a directional projection and a PCF filter. Point and spot lights cannot take the directional projection.

Fix: Construct the sun shadow with `ForwardLightShadow.Directional` and the same direction as the light. Use the point or spot shadow declaration without `DirectionalProjection` for a local light.

API: `Engine.Rendering.ForwardLightShadow`

Example: [Forward scene lights](../examples/forward-scene-lights/README.md), [skeleton scene lights](../examples/skeleton-scene-lights/README.md)

## FORWARD_TAA_ADDITIONAL_VIEW_JITTER

An additional camera has a nonzero JitterPixels value in a WindowsForwardTaa composition.

Fix: Give RenderViews the original camera. WindowsForwardTaa jitters and resolves the main view only.

API: `Engine.Rendering.Vulkan.SkeletonPostSettings`, `Engine.Rendering.Vulkan.RenderTargetProfile`, `Engine.Rendering.RenderViews`

Example: [TAA and render views](../examples/taa-render-views/README.md)

## FORWARD_TAA_PROFILE_CONFLICT

WindowsForwardTaa requires a single-sample Forward scene.

Fix: Disable MSAA in the profile, skeleton module and renderer settings, or choose an MSAA profile without TAA.

API: `Engine.Rendering.Vulkan.RenderTargetProfile`, `Engine.Rendering.Vulkan.SkeletonPostSettings`

Example: [TAA and render views](../examples/taa-render-views/README.md)

## FORWARD_TAA_APPEARANCE_HISTORY

A plan with `PreserveOnValueChange` must use the engine-owned TAA color and depth pair with the Windows Forward TAA resolve.

Fix: Build the pair with `RenderAuthoringComposer.TemporalAntialiasing` or the skeleton's `TemporalAntialiasing` option. Keep the pair private to the resolve. Give other passes their own History declarations.

API: `Engine.Rendering.Vulkan.ColorPipelineBuilder`

Example: [TAA and render views](../examples/taa-render-views/README.md)

## appearance-change

`ForwardRenderer.InspectAppearanceReset()` identifies changed inputs. A warning starts at 30 consecutive frames with the same cause and a History reset. When all histories are retained, the change remains visible in the observation and the warning is empty.

Fix: Authored History survives changes to uniforms, materials and lighting. For continuous Forward TAA inputs use `AppearancePolicy = ForwardTaaAppearancePolicy.PreserveOnValueChange` and keep the producer programs and bindings stable. Explicit resets, resize and simulation discontinuities can still start new histories.

API: `Engine.Rendering.Vulkan.ForwardRenderer`, `Engine.Rendering.Vulkan.ColorPipelineBuilder`

Example: [TAA and render views](../examples/taa-render-views/README.md)

## COLOR_HISTORY_CLOCK_PASS

`HistoryClock` could not find an existing shader or compute pass with the supplied ID.

Fix: Declare the pass first. Use the inspected ID such as `user-foam` for a pass authored as `foam`. Use that ID in `HistoryClock` and the authored name in `SceneDraw.SetShaderValue`.

API: `Engine.Rendering.Vulkan.ColorPipelineBuilder`

Example: [Foam clock](../examples/glsl-targets-coast/README.md)

## COLOR_HISTORY_CLOCK_UNIFORM

`HistoryClock` requires an existing scalar float with semantic None. A component of a packed vector cannot be declared as a clock.

Fix: Remove the clock declaration to keep a packed uniform. For a separate clock bind `graph.Uniform<ShaderFloat>("uTime")`, then call `targets.HistoryClock("user-foam", "uTime")` after declaring the pass. Ordinary uniforms already keep authored History.

API: `Engine.Rendering.Vulkan.ColorPipelineBuilder`

Example: [Accumulating ping-pong](../examples/three-ping-pong/README.md)

## NUMERIC_HISTORY_INPUT_UNIFORM

Fix: Use an ordinary uniform for feedback. To declare an explicit numeric input in a compute pass sampling Shared NumericHistory, use `builder.NumericHistoryInputUniform("flow", Vector4.Zero)` or mark an existing semantic-None float or vector with `targets.NumericHistoryInput("user-foam", "flow")`. Give each input only one role.

API: `Engine.Rendering.Vulkan.ColorPipelineBuilder`, `Engine.Rendering.Vulkan.RenderShaderBuilder`

Example: [Accumulating ping-pong](../examples/three-ping-pong/README.md)

## SCENE_BUILDER_REFERENCE

The requested Scene ID or collection row is missing from this builder, or the row range is invalid.

Fix: Register resources before using their IDs and obtain handles from the same scene. Use `AddInstances` and valid row indices for range edits. For one shared static mesh, register it once and reuse it through `AddRetainedInstances`. To combine distinct static meshes, call `ForwardGeometry.MergeMeshes` with the mesh values and their transforms, then register the result with `AddMesh`.

API: `Engine.Rendering.RenderSceneBuilder`

Example: [Retained instances](../examples/retained-instances/README.md)

## MESH_MERGE_ATTRIBUTE_MISMATCH

Two inputs to a static merge disagree on tangent or color presence, or on the names or types of custom vertex attributes. The diagnostic identifies the input mesh and the incompatible stream.

Fix: Supply the same layout on all input meshes or merge them in separate compatible groups. Custom streams are matched by name and type.

API: `Engine.Rendering.ForwardGeometry.MergeMeshes`

Example: [Static mesh merge](../examples/forward-raster-state/README.md#静的メッシュを結合する)

## SHADER_GLSL_SHADOW_SAMPLER

The GLSL shadow call requires a bound sampler and a world-space vec3.

Fix: Declare a `uniform sampler2DShadow`, connect it with `ShaderGlslCompiler.BindShadow` and pass the name directly to `shadowVisibility(name, worldPosition)`.

API: `Engine.Rendering.ShaderGlslCompiler`, `Engine.Rendering.ShaderShadowMap2D`

Example: [GLSL shadow visibility](../examples/glsl-shadow-visibility/README.md)

## SHADER_GLSL_SHADOW_STAGE

A GLSL vertex shader requests directional shadow visibility.

Fix: Move the shadow visibility call into a GLSL fragment or Color post pass.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [GLSL shadow visibility](../examples/glsl-shadow-visibility/README.md)

## COLOR_FORWARD_DIRECTIONAL_SHADOW_STAGE

A stage other than Color requests the Forward sun's shadow.

Fix: Use `RenderShaderBuilder.ForwardDirectionalShadow` in a Color pass. For a separately declared map, use `RenderShaderBuilder.Shadow`.

API: `Engine.Rendering.Vulkan.RenderShaderBuilder`

Example: [Shadowed light shafts](../examples/glsl-shadow-visibility/README.md#color-pass)

## MATERIAL_TEXTURE_BINDING

The material program's named image inputs must match the shader by name and sampler kind. An absent or extra entry, a cube supplied for a 2D slot, or an invalid identifier can stop binding.

Fix: For a numeric sampler2D, use `glsl.BindResource(name, graph.Texture2D(name, ShaderSemantic.None))` and pass the same name and a `TextureColorSpace.Data` image in `MaterialProgramBinding`'s `textures`. Use `cubes` for a declared samplerCube. Check spelling and case and remove names the shader does not declare.

API: `Engine.Rendering.MaterialProgramBinding`, `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.ShaderGlslCompiler`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

## MATERIAL_TEXTURE_COLOR

BaseTexture is a color input. Numeric Data images are rejected. An image with alpha requires mask or blend on the scene material, and a base-image reload also requires opacity.

Fix: Use an sRGB image for BaseTexture and explicitly select the material's alpha mode when necessary. For numeric Data, use `glsl.BindResource(name, graph.Texture2D(name, ShaderSemantic.None))` and put the image under that name in `MaterialProgramBinding`'s `textures`. Replace a translucent base image through the scene declaration.

API: `Engine.Rendering.ForwardMaterial`, `Engine.Rendering.ForwardTexturePayload`, `Engine.Rendering.MaterialProgramBinding`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md), [standard-pbr-maps](../examples/standard-pbr-maps/README.md)

## MATERIAL_FIELD_FORWARD_GPU1_REQUIRED

Windows Forward material fields use resources owned by the single-frame GPU path. Selecting GPU2 while a material samples a DataTexture or GlslTarget field triggers this rejection.

Fix: Run with GPU1 or configure one GPU frame in flight. For a fixed RGBA8 image without a retained field producer, use a named Texture2DAsset in MaterialProgramBinding.

API: `Engine.Rendering.Vulkan.ForwardRenderer`, `Engine.Rendering.RenderMaterialFieldBinding`, `Engine.Rendering.MaterialProgramBinding`

Example: [glsl-targets-coast](../examples/glsl-targets-coast/README.md)

## RENDER_VIEW_INSTANCE_LAYERS

A RenderViewInstanceLayers list has object ID zero or repeats an object ID.

Fix: Use one entry per registered nonzero object ID. Combine layer bits in that entry. Omitting an instance gives it mask 1 (bit zero). A mask of 0 hides it from layer-filtered color views. Cascade shadow masks are declared separately.

API: `Engine.Rendering.RenderViewInstanceLayers`, `Engine.Rendering.RenderViews`

Example: [shadow-proxy-lod](../examples/shadow-proxy-lod/README.md)

## MATERIAL_PREMULTIPLIED_CAST_SHADOW_UNSUPPORTED

A draw with a premultiplied material requests shadow casting, often because its mesh helper defaults castShadow to true.

Fix: Set `castShadow: false` on the premultiplied draw. If the silhouette must cast, submit a separate opaque or alpha-cutout mesh as a caster, with independent color and shadow layer selection.

API: `Engine.Rendering.ForwardMaterial`, `Engine.Rendering.ForwardInstance`, `Engine.Rendering.RenderViews`

Example: [glsl-translucent-water](../examples/glsl-translucent-water/README.md), [shadow-proxy-lod](../examples/shadow-proxy-lod/README.md)

## MATERIAL_PREMULTIPLIED_AUTHOR_ORDERED_NAMED_REQUIRED

An `AuthorOrderedPremultiplied` scene material is missing its premultiplied blend or named program binding.

Fix: Set `Blend = ForwardMaterialBlend.Premultiplied`. Cook a named material using `CompileTranslucentMaterial` and `GlslOutputs.TranslucentMaterial`, then pass the program name to `MaterialProgramBinding` before registering the material.

API: `Engine.Rendering.ForwardMaterial`, `Engine.Rendering.MaterialProgramBinding`, `Engine.Rendering.RenderSceneBuilder`

Example: [premultiplied instances](../examples/glsl-translucent-water/README.md#premultiplied-instances)

## MATERIAL_PREMULTIPLIED_IDENTITY_WORLD_REQUIRED

Older SDKs required identity transforms for premultiplied materials.

Fix: Update to an SDK with premultiplied instancing and use an affine local-to-world matrix with `AddInstances`. See [MATERIAL_PREMULTIPLIED_AFFINE_WORLD_REQUIRED](#material_premultiplied_affine_world_required) for the transform contract.

API: `Engine.Rendering.ForwardInstance`, `Engine.Rendering.RenderSceneBuilder`

Example: [premultiplied instances](../examples/glsl-translucent-water/README.md#premultiplied-instances)

## MATERIAL_PREMULTIPLIED_AFFINE_WORLD_REQUIRED

The premultiplied instance matrix includes projective terms.

Fix: Use an affine local-to-world matrix made from scale, rotation and translation. Put projection on the camera. The authored GLSL vertex body deforms local positions before the engine applies the instance matrix.

API: `Engine.Rendering.ForwardInstance`, `Engine.Rendering.RenderSceneBuilder`

Example: [premultiplied instances](../examples/glsl-translucent-water/README.md#premultiplied-instances)

## MATERIAL_PREMULTIPLIED_SORTED_ALPHA_UNSUPPORTED

The scene mixes an author-ordered premultiplied instance collection with depth-sorted straight-alpha draws.

Fix: Use named premultiplied programs and `RenderOrder` for transparent materials, or use the sorted straight-alpha route for all transparent draws.

API: `Engine.Rendering.ForwardMaterial`, `Engine.Rendering.RenderSceneBuilder`

Example: [premultiplied instances](../examples/glsl-translucent-water/README.md#premultiplied-instances)

## MATERIAL_TEXTURE_COLOR_SPACE

A named 2D image's color space disagrees with the shader resource semantic.

Fix: Pair `ShaderSemantic.None` with `TextureColorSpace.Data` for numerical texels. Pair `ShaderSemantic.LinearColor` with `TextureColorSpace.Srgb` for color texels.

API: `Engine.Rendering.MaterialProgramBinding`, `Engine.Rendering.Texture2DAsset`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

## RENDER_VIEW_EXTENT

An additional view has a zero, negative, nonfinite or overflowing extent. A default-constructed extent also fails validation.

Fix: Choose `RenderViewExtent.Fixed(width, height)` with positive dimensions or `RenderViewExtent.RelativeToOutput(scale)` with a finite positive scale and a valid parent extent. Reduce a scale that overflows.

API: `Engine.Rendering.RenderViewExtent`, `Engine.Rendering.RenderView2D`

Example: [render-views](../examples/render-views/README.md)

## RENDER_VIEW_DECLARATION

An additional view entry or its camera is null.

Fix: Construct a RenderView2D with a camera and add only populated declarations to RenderViews.

API: `Engine.Rendering.RenderViews`, `Engine.Rendering.RenderView2D`

Example: [render-views](../examples/render-views/README.md)

## SHADER_SCHEMA_UNSUPPORTED

The shader document uses an unsupported schema or wraps a feature under an incompatible outer schema. This also occurs when a producer and a reader use different SDK generations.

Fix: Cook the original shader with the SDK pinned by the game. Keep shader features inside the documented stage and profile and regenerate saved or cooked artifacts together with that SDK.

API: `Engine.Rendering.ShaderGlslCompiler`, `Engine.Rendering.ShaderCompiler`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

## MATERIAL_RASTER_FACING_PRODUCT_REQUIRED

A skeleton's lit GLSL material uses Back or Double raster facing without a matching cooked material variant.

Fix: Set `CookFacingNormals = true` on the matching `SkeletonMaterialProgram` in `MaterialModule.BuildMaterialPrograms` and rebuild or update the game. Set `Side = ForwardSide.Double` or `ForwardSide.Back` on the material. Standalone hosts pass the matching `ForwardRasterState` to `CookMaterial`.

API: `Engine.Rendering.Live.SkeletonMaterialProgram`, `Engine.Rendering.ForwardRasterState`, `Engine.Rendering.ForwardMaterial`

Example: [Lit GLSL facing](../examples/forward-raster-state/README.md#両面の-lit-glsl)

## SHADER_SHADOW_POSITION

An authored shadow visibility lookup receives a value without the required float3 WorldPosition semantic.

Fix: Pass the world position, for example `surface.WorldPosition` in a material. In post, reconstruct world position using the scene depth and inverse view-projection before calling ShadowVisibility.

API: `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.RenderDirectionalShadow`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## SHADER_SYMBOL_DUPLICATE

Two bindings, parameters, resources, functions or entry symbols share a shader name.

Fix: Give each symbol a distinct name and update the GLSL declaration and the C# binding together. Check for built-in symbols already bound by the selected GLSL inputs.

API: `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.ShaderGlslCompiler`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

## GAME_SHADER_AUTHOR_COOK_FAILED

The SDK build failed while cooking an AuthorShaders module. The preceding diagnostic identifies the original failure.

Fix: Fix the first specific diagnostic in the Cook output and rerun build-game. Keep material and post modules in the documented AuthorShaders slots.

API: `Engine.Rendering.Vulkan.AuthorShaderComposition`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## SHADER_IDENTIFIER

A shader symbol has an invalid or reserved identifier. A hyphen in a sampler name is a common cause.

Fix: Use a nonreserved ASCII identifier of at most 64 characters. Start with a letter or underscore and use letters, digits or underscores in the rest, for example `noise_tex`. Match the name in the declaration and in the binding.

API: `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.ShaderGlslCompiler`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

## FORWARD_DIRECTIONAL_CASCADE_MAP_SIZE

A directional cascade map size is outside the inclusive range from 16 to 2048. The development compiler rejects out-of-range constants before starting the renderer.

Fix: Choose an integer from 16 to 2048. Sizes like 1024, 1536 and 2048 are valid.

API: `Engine.Rendering.ForwardLightShadow`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## MATERIAL_SHADOW_BINDING

The material declares a shadow sampler without a matching shadow map. In a custom Forward host match each sampler name with a `RenderDirectionalShadow` in `MaterialProgramBinding.Shadows`.

Fix: In a skeleton, use `CompileLitMaterial` and enable shadow reception on the opaque instance for standard lighting. Use a Color pass in `AuthorShaders/PostModule.cs.txt` with `ColorSampleBinding.ForwardDirectionalShadow` when the shader needs to read the scene sun's visibility explicitly.

API: `Engine.Rendering.MaterialProgramBinding`, `Engine.Rendering.ShaderGlslCompiler`

Example: [explicit shadow visibility](../examples/glsl-shadow-visibility/README.md)

## COLOR_SAMPLE_KIND

A Color or Compute shader sample has a missing binding or its declared resource kind differs from the supplied binding.

Fix: For a skeleton `DataTexture`, use `glsl.BindResource("flow", graph.StorageBuffer("flow"))` and supply `["flow"] = ColorSampleBinding.DataTexture(flow)` in the pass samples. Use a matching image binding for a declared image. Keep the exact sampler name in both places.

API: `Engine.Rendering.Vulkan.ColorSampleBinding`, `Engine.Rendering.ShaderGraphBuilder`

Example: [GLSL targets and numerical textures](../examples/glsl-targets-coast/README.md)

## SHADER_FRAGMENT_DERIVATIVE_TYPE

A fragment derivative receives a value with a type or semantic the selected derivative overload does not accept.

Fix: Convert GLSL integer operands to `float` or `vec2`–`vec4` before `dFdx`, `dFdy` or `fwidth`. The typed graph derivative requires untagged values. Extract numerical components from a tagged world position, normal or color before using that API. Pass untagged `vec2` UV gradients to `textureGrad`, calculated before divergent flow, or use `textureLod` with an explicit scalar level.

API: `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.ShaderGlslCompiler`

Example: [glsl-numeric-textures](../examples/glsl-numeric-textures/README.md)

## SHADER_GLSL_UNSUPPORTED

A GLSL construct is outside the supported subset for the current stage. The source span identifies the restriction that applies.

Fix: Follow the source-positioned hint. For recursive calls, express the computation as a bounded loop or explicitly stage it. Check the selected shader stage and profile before replacing the construct.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [glsl-numeric-textures](../examples/glsl-numeric-textures/README.md)

## GAME_DEV_SESSION_STOPPED

The recorded development host has exited. Commands from an old session cannot update the abandoned host.

`iterate` and `update` can start a new host at the recorded session path. `status` reports the recorded state without starting a host.

API: `Engine.Gameplay.GameHost`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## GAME_DEV_RENDER_PLAN_FORMAT

The skeleton build or development host found an external render plan or shader declarations outside its supported module slots. In `game-three`, keep the generated `ThreeSceneRules.cs` intact and register keyboard, wheel and pointer events in the scene. Keep scene C# helpers under `AuthorShaders/`.

Fix: Follow the named file and shader token. Generate a fresh game-skeleton, move rules into `GameRules.cs` and use the `AuthorShaders/MaterialModule.cs.txt` and `AuthorShaders/PostModule.cs.txt` slots. To keep an external render plan or custom host, build and run the product. See [custom product hosts](fast-edit-and-delivery.md#custom-product-hosts).

API: `Engine.Gameplay.GameHost`, `Engine.Rendering.Vulkan.AuthorShaderComposition`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## GAME_DEV_REBUILD_REQUIRED

The development session found changed build inputs or a host pair outside the supported versions and policy regions.

Fix: Read the named files and restore the standard host from a fresh game-skeleton. Move scene logic and shader declarations into `GameRules.cs` and the `AuthorShaders` modules. Use `build-game.ps1` and the product's own launch and capture options with a custom host. See [custom product hosts](fast-edit-and-delivery.md#custom-product-hosts).

API: `Engine.Gameplay.GameHost`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## THREE_CAPABILITIES_UNSUPPORTED

The playback GPU does not meet the renderer limits saved by the Windows game-three Cook. Check the reported property, required value and device value. Re-Cook for this adapter. A stronger device keeps the original values for scene branching.

`THREE_CAPABILITIES_FORMAT` indicates invalid saved limits. Rebuild the product. For `THREE_CAPABILITIES_UNAVAILABLE` or `THREE_CAPABILITIES_CHANGED`, restart Cook with a stable Forward adapter.

## THREE_DATA_BUDGET

Three Cook uses the available bytes of the largest device-local heap for scene input, Canvas and native memory. `DEVICE_BUDGET_INPUT`, `THREE_TEXTURE_BUDGET` and `THREE_CANVAS_SIZE` report the requested resource and bytes. Check the image dimension or layer limit, free memory or remove a lower `skeleton-three-data-budget.txt` limit and rebuild or restart. Runtime allocation checks still account for active owners and upload staging.

`THREE_BILLBOARD_*` and `THREE_POINT_*` report a `Points` or `Sprite` material that was not cooked in `Create()`, a changed cooked layout, or a point attribute without one item per position. `THREE_RAYCAST_*` names the unsupported target, camera or range. `THREE_GEOMETRY_DISPOSED`, `THREE_TEXTURE_DISPOSED` and `THREE_TARGET_DISPOSED` report a disposed resource that is still drawn. `THREE_OVERLAY_CLEAR` reports `clearColor()` after a draw or `clearDepth()` before a target or fullscreen draw; `THREE_OVERLAY_ORDER`, `THREE_OVERLAY_POST` and `THREE_OVERLAY_BACKGROUND` report a screen overlay that is not the last screen draw, follows fullscreen passes or has a background; `TARGET_RENDER_OVERLAY_PIPELINE` reports an overlay with MSAA, TAA or a separate transparent pass. `THREE_CANVAS_FONT` reports a `ctx.font` that is not `[italic] [bold|100-900] <size>px|pt|em <family>`; `THREE_CANVAS_GLYPH` names a character outside the bundled Lato Regular; `THREE_CANVAS_TEXT_ALIGN` and `THREE_CANVAS_TEXT_BASELINE` report other values. See `threejs-differences.md`.

## THREE_DESCRIPTOR_LIMIT

A Three material or post pass exceeded a Vulkan descriptor limit on the selected GPU. The diagnostic names the program or pass and its inputs, reports the descriptor type and stage or pipeline layout, and gives the required and available counts. The sampled-image and sampler limits are the Vulkan counterparts of WebGL's `MAX_TEXTURE_IMAGE_UNITS`. Buffer-backed numerical render targets use the storage-buffer limit. Engine bindings in the same layout also contribute to the reported count.

Remove or combine the named inputs in that program. If splitting the work into passes, budget the intermediate target as well. The scene input budget, native allocation budget and heap limits are checked separately.

## Three render targets

Codes: THREE_TARGET_RESIZE_HISTORY, THREE_TARGET_RESIZE_LAYOUT, THREE_CUBE_UPDATE_REQUIRED, THREE_SHADOW_VARIANT, THREE_GLTF_MORPH_TRACK, GLTF_ACCESSOR_COUNT, THREE_CUBE_SIZE, THREE_TARGET_MRT_SAMPLER, THREE_TARGET_MRT_FORMAT, THREE_SHADOW_BUDGET, THREE_ASSET_BUDGET

| Diagnostic | What to check |
|---|---|
| `GLSL_SCREEN_TARGET_UNSUPPORTED` | Use Windows Vulkan Forward for screen-relative GLSL targets. Main MSAA can resolve before the reduced or half-precision pass. |
| `THREE_TARGET_RESIZE_HISTORY`, `THREE_TARGET_RESIZE_LAYOUT` | Redraw every resized mipmapped or numerical attachment in that frame. Use matching dimensions for retained history, ping-pong pairs and alternating chains. |
| `THREE_TARGET_MRT_SAMPLER`, `THREE_TARGET_MRT_FORMAT` | Use matching RGBA, mip and filter settings for every output. Keep the same output to sampler assignments. |
| `THREE_CUBE_UPDATE_REQUIRED`, `THREE_CUBE_SIZE` | Call CubeCamera.update after setSize. Budget for all six faces and their mips within the device cube extent. |
| `THREE_SHADOW_VARIANT`, `THREE_SHADOW_BUDGET` | Set a rectangular map before Cook. Each depth layer uses the maximum width and maximum height across lights. |
| `GLTF_ACCESSOR_COUNT`, `THREE_ASSET_BUDGET`, `IMAGE_EXTENT` | Check the decoded element count, input bytes, scene JSON and texture dimensions. |
| `GPU_SKIN_DEVICE_LIMIT`, `THREE_GLTF_MORPH_TRACK` | Check storage and dispatch limits for skinning. Each weight key needs one value per target of the animated primitive. |
| `THREE_TARGET_RASTER_SAMPLER` | Clamp both axes of a scene target. Use `generateMipmaps` with a mip `minFilter` and match its within-level filter to `magFilter`. |
| `THREE_TARGET_LAYOUT_CHANGED`, `THREE_COLOR_TARGET_CHAIN` | Keep the cooked sampler and depth attachment. Redraw mipmapped offscreen and numerical targets after resizing. Retain the shader, target and sampler sequence for reduced, half or mipmapped post chains. |
| `RENDER_VIEW_POST_SAMPLE`, `RENDER_VIEW_POST_ORDER`, `RENDER_VIEW_READ_ORDER` | Bind a matching view plane and filter. Draw the producing camera before the numerical reader. A shadow caster or earlier view cannot consume a field that still needs that draw. |
| `THREE_TARGET_FEEDBACK`, `THREE_SAMPLER_ORDER` | Sample a distinct target after its producer. Use separate destinations for each adjacent pair of reads and writes. |

## THREE_DEPTH_PREPASS_SKIPPED

New binary skeletons use `Off`. With `Main` selected in `skeleton-depth-prepass.txt`, this informational line gives the material or ordered pass and the reason it uses the normal draw. Examples include custom depth writes, an incompatible cutout coverage shader and explicit ordered draws into one target. Eligible draws elsewhere in the opaque queue still use the prepass. The ordinary Forward path continues to report `FORWARD_DEPTH_PREPASS_FALLBACK` when its whole queue requires normal drawing.

## THREE_INSTANCED_MESH_SPLIT

The renderer reports the material ID and reason once per material and reason when these rows need separate draws. Ordered opaque rows can split at differences in `renderOrder`, layer membership, shadow binding or face winding. Transparent rows can require separate draws for face passes, individual sorting or gaps in the packed rows. Keep compatible instances together where their raster state and intended order allow it.

## GPU_PRESENT_EXTENT

The fixed Forward presentation path was given explicit render or output extents other than 1920×1080.

For window-sized capture, use `ForwardRenderer.CreateWindowPipeline(paths, settings, pipelinePaths)` with matching render and output dimensions of at least 960×540. The generated product accepts `--capture 1 --out shot.png --width 960 --height 540`. For a lower internal resolution with authored DisplaySrgb post, use `GameShell.AuthorRenderScale`.

API: `Engine.Rendering.RenderPipelineSettings`, `Engine.Rendering.Vulkan.ForwardRenderer`

Example: [threejs-discoverability](../examples/threejs-discoverability/README.md)

## RELOAD_SIZE

A reload payload exceeds its byte envelope. RGBA8 reload images include a header and four bytes per pixel, so checking only the pixel count can miss the limit.

Fix: Check `ForwardReloadPayload.MaximumPayloadBytes`. Reduce the dimensions or use an owned scene or shader declaration when the asset needs a larger payload.

API: `Engine.Rendering.ForwardReloadPayload`, `Engine.Rendering.ForwardTexturePayload`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

## SKELETON_INSPECT_DUPLICATE

The skeleton Inspect callback wrote the same JSON key twice. This includes a collision with an existing host field such as tick.

Fix: Choose a unique key for each field when adding to JsonFields. Rename `tick`, which the host already writes. The development compiler locates constant `tick` writes in `Inspect` before opening a window. The runtime still checks computed keys.

API: `Engine.Gameplay.GameHost`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## API_FIND_EMPTY

The requested API or exact diagnostic has no results for the chosen lookup mode.

Fix: Use `-ThreeJs` for a Three.js concept, `-Query` for a purpose, `-Type` for metadata and `-Code` for an exact diagnostic; follow any suggested nearby terms.

API: `Engine.Rendering.RenderingAuthoringCatalog`

Example: [threejs-discoverability](../examples/threejs-discoverability/README.md)


## RENDER_VIEW_MATERIAL_INPUT

A material input list contains a null entry.

Fix: Remove the empty entry or declare a RenderViewMaterialInput with the destination material and producer view. Use a sampler name for named GLSL inputs.

API: `Engine.Rendering.RenderViewMaterialInput`, `Engine.Rendering.RenderViews`

Example: [render-views](../examples/render-views/README.md)

## RENDER_VIEW_POST_INPUT

A post input list contains a null entry.

Fix: Remove the empty entry or declare a RenderViewPostInput with the destination pass and sampler and the producer view.

API: `Engine.Rendering.RenderViewPostInput`, `Engine.Rendering.RenderViews`

Example: [render-views](../examples/render-views/README.md)

## RENDER_SHADOW_CASCADE_SPLITS

Custom cascade depth ranges are invalid, or cascade fitting received a map size out of range. G1's 3072 map was rejected here.

Fix: Use finite, increasing split depths with no gaps. Use a map within the supported extent and the power-of-two rule; 2048 is the upper supported map size on this path.

API: `Engine.Rendering.RenderDirectionalShadow`, `Engine.Rendering.RenderShadowCascadeFitting`

Example: [shadow-proxy-lod](../examples/shadow-proxy-lod/README.md)
## MATERIAL_SHADOW_DEPTH_LEGACY

The selected cutout package evaluates the complete Surface using the original shadow shader.

Fix: Set `ShaderDevelopmentCooker.ShadowDepth` to `ShadowDepthMode.Coverage` when you cook it. A binary game skeleton reads `skeleton-shadow-depth.txt`. Select `CoverageProjectedMip` to also use light-projected mip sampling for eligible image reads. Rebuild the game or restart its development session.

API: `Engine.Rendering.ShadowDepthMode`, `Engine.Rendering.Vulkan.ShaderDevelopmentCooker`

Examples: [shadow proxy LOD](../examples/shadow-proxy-lod/README.md)

## ENGINE_GPU_PROFILE_FULL_VALIDATION

Repository probes can set `ENGINE_GPU_PROFILE_FULL_VALIDATION=1` before launching the process. The retained builder checks accepted frames with the full CPU validator and GPU1 bypasses the preparation receipts.

For Forward pipeline comparisons, the option also reruns material-program, scene-capacity, and view checks and uses the per-frame material and raster preparation and graph-recording paths. Use it to compare diagnostics and image bytes with the ordinary retained path. Dynamic camera and uniform checks apply in either mode.

Fix: Compare the same edit sequence, contract codes and pixels from the ordinary and test runs. Check which edits invalidate the preparation in the [scene dependency table](retained-scene.md#dependencies).

API: `RenderSceneBuilder.BuildRetainedFrame`, `RenderSceneBuilder.TryEdit`

Examples: [Retained instances](../examples/retained-instances/README.md).

## Scene registration diagnostics

A scene declaration uses an invalid ID or resource reference, or tries to remove a resource that still has users.

Fix: Register the named mesh, material, texture or program under one stable ID in SetupScene. Reassign dependent instances or materials before removing the asset. Keep the replacement ID and the registered ID equal.

API: `Engine.Rendering.RenderSceneBuilder`

Example: [retained-instances](../examples/retained-instances/README.md)

Codes: SCENE_BUILDER_ASSET_ID, SCENE_BUILDER_DUPLICATE_ID, SCENE_BUILDER_ID, SCENE_BUILDER_MATERIAL_MISSING, SCENE_BUILDER_PROGRAM_MISSING, SCENE_BUILDER_RESOURCE_IN_USE, SCENE_ID, SCENE_MATERIAL_DEVICE_ABI_REQUIRED, SCENE_MATERIAL_DEVICE_BUDGET_REQUIRED, SCENE_MATERIAL_READER_BUDGET, SCENE_REFERENCE_CAPACITY, SCENE_REFERENCE_DUPLICATE, SCENE_REFERENCE_UNRESOLVED

## Scene edit diagnostics

The retained scene edit does not match the live owner, registration generation or edit phase.

Fix: Use handles from the current builder and reacquire handles after removal or replacement. Apply edits through one builder transaction, avoid nested edits, and keep UI declaration apart from retained scene setup.

API: `Engine.Rendering.RenderSceneBuilder`

Example: [skeleton-retained-mesh](../examples/skeleton-retained-mesh/README.md)

Codes: SCENE_BUILDER_DECLARATION_UI_MIXED, SCENE_BUILDER_EDIT_REENTRANT, SCENE_BUILDER_EDIT_SCOPE, SCENE_BUILDER_HANDLE_OWNER, SCENE_BUILDER_HANDLE_STALE, SCENE_BUILDER_REVISION_BOUNDS, SCENE_OWNED_BUDGET, SCENE_REENTRANT_MUTATION, SCENE_REVISION_OVERFLOW

## Scene material value diagnostics

A named material or light edit is incompatible with the accepted scene declaration.

Fix: Check the material program name and its reflected sampler or uniform names and dimensions. Bind one declared texture for each sampler. Use the scene light types supported by the selected renderer.

API: `Engine.Rendering.RenderSceneBuilder`

Example: [skeleton-scene-lights](../examples/skeleton-scene-lights/README.md)

Codes: SCENE_BUILDER_LIGHT_CAPABILITY, SCENE_BUILDER_TEXTURE_AMBIGUOUS, SCENE_BUILDER_TEXTURE_BINDING_MISSING, SCENE_BUILDER_TEXTURE_UNSUPPORTED, SCENE_BUILDER_UNIFORM_MISSING, SCENE_BUILDER_UNIFORM_SHAPE

## Scene document diagnostics

Scene storage contains an invalid or unsupported document, missing value or reference.

Fix: Write the scene through the current scene document API. Regenerate rejected input with the source game and keep its resource IDs and sidecar assets together.

API: `Engine.Rendering.RenderSceneDocument`

Example: [skeleton-retained-mesh](../examples/skeleton-retained-mesh/README.md)

Codes: SCENE_CONTRACT_UNSUPPORTED, SCENE_DOCUMENT_ARRAY, SCENE_DOCUMENT_ATTRIBUTE_TYPE, SCENE_DOCUMENT_ATTRIBUTE_VALUES, SCENE_DOCUMENT_BASE64, SCENE_DOCUMENT_CAPABILITY, SCENE_DOCUMENT_CLEAR, SCENE_DOCUMENT_ENUM, SCENE_DOCUMENT_FIELDS, SCENE_DOCUMENT_ID, SCENE_DOCUMENT_JSON, SCENE_DOCUMENT_JSON_BUDGET, SCENE_DOCUMENT_MATERIAL_BINDING_HASH, SCENE_DOCUMENT_MATERIAL_RESOURCE_UNSUPPORTED, SCENE_DOCUMENT_MOTION_BINDING, SCENE_DOCUMENT_MOTION_BINDING_REQUIRED, SCENE_DOCUMENT_NONFINITE, SCENE_DOCUMENT_OWNED_BUDGET, SCENE_DOCUMENT_READER_BUDGET, SCENE_DOCUMENT_SCHEMA, SCENE_DOCUMENT_TEXT, SCENE_DOCUMENT_TEXTURE_FORMAT, SCENE_DOCUMENT_TEXTURE_HASH, SCENE_DOCUMENT_TEXTURE_MIP, SCENE_DOCUMENT_TEXTURE_SAMPLER_CANONICAL, SCENE_JSON_BUDGET, SCENE_JSON_SCHEMA, SCENE_NOT_VISIBLE, SCENE_NULL, SCENE_SCHEMA

## Scene object diagnostics

A scene node, transform, component or LOD declaration violates the indicated scene contract.

Fix: Check the named node and parent, use finite transforms with a valid rotation, and register its geometry before selecting it. Reduce the number of objects or component entries if a capacity check fails.

API: `Engine.Rendering.RenderSceneBuilder`

Example: [retained-instances](../examples/retained-instances/README.md)

Codes: SCENE_ASPECT, SCENE_BOX_ORDER, SCENE_CAPACITY_OVERFLOW, SCENE_COMPONENT_BYTES, SCENE_COMPONENT_CAPACITY, SCENE_COMPONENT_DUPLICATE, SCENE_COMPONENT_MISSING, SCENE_COMPONENT_VALUE, SCENE_COMPONENT_VERSION, SCENE_HIERARCHY_CYCLE, SCENE_LOD_DECLARATION, SCENE_LOD_GROUPS, SCENE_LOD_LEVEL, SCENE_LOD_REFERENCE, SCENE_LOD_SAVE, SCENE_LOD_VIEW, SCENE_NODE_CAPACITY, SCENE_NODE_NULL, SCENE_ROTATION, SCENE_SURFACE, SCENE_TRANSFORM_AFFINE, SCENE_TRANSFORM_NONFINITE, SCENE_TRANSFORM_SHAPE

## Scene flow diagnostics

A scene transition or renderer declaration uses an unsupported mode, resource or capacity.

Fix: Start from a matching generated scene profile. Check the active scene and the named renderer capability, then remove the unsupported layer, light, GPU resource or transition from that profile.

API: `Engine.Rendering.RenderSceneBuilder`

Example: [skeleton-scene-lights](../examples/skeleton-scene-lights/README.md)

Codes: SCENE_FLOW_CONTRACT, SCENE_FLOW_FACTORY_ALIAS, SCENE_FLOW_FACTORY_NULL, SCENE_FLOW_KEY, SCENE_FLOW_PAYLOAD_BOUNDS, SCENE_FLOW_PAYLOAD_FORMAT, SCENE_FLOW_PAYLOAD_HASH, SCENE_FLOW_PAYLOAD_VERSION, SCENE_FLOW_PHASE, SCENE_FLOW_REENTRANT, SCENE_FLOW_REGISTRY, SCENE_FLOW_THREAD, SCENE_FLOW_TRANSITION, SCENE_FLOW_UNKNOWN, SCENE_FLOW_VERSION, SCENE_GPU_RETAINED, SCENE_LIGHT_TRANSFORM, SCENE_WINDOW_VERIFICATION

## Material textures and samplers

A material resource or vertex attribute is missing or cannot satisfy its shader binding.

Fix: Match the sampler name, dimension, format and color space to the bound texture. Supply one value per vertex or per instance for the declared attribute, with finite normals and tangents when required.

API: `Engine.Rendering.MaterialProgramBinding`

Example: [instanced-attributes](../examples/instanced-attributes/README.md)

Codes: MATERIAL_ATTRIBUTES_FORWARD_REQUIRED, MATERIAL_ATTRIBUTES_NAMED_REQUIRED, MATERIAL_ATTRIBUTE_CAPACITY, MATERIAL_ATTRIBUTE_DEVICE_LOCATION, MATERIAL_ATTRIBUTE_DEVICE_RANGE, MATERIAL_ATTRIBUTE_DEVICE_STORAGE, MATERIAL_ATTRIBUTE_REFLECTION, MATERIAL_CUBE_BINDING, MATERIAL_CUBE_DEVICE_UNSUPPORTED, MATERIAL_CUBE_EXPORT_REQUIRED, MATERIAL_CUBE_HASH, MATERIAL_CUBE_REFLECTION, MATERIAL_CUBE_SIZE, MATERIAL_NORMAL_MEANING, MATERIAL_SAMPLER_WRAPPER, MATERIAL_TANGENT_UV_DEGENERATE, MATERIAL_TEXTURE_BUDGET, MATERIAL_TEXTURE_EXPORT_REQUIRED, MATERIAL_TEXTURE_FORMAT_UNAVAILABLE, MATERIAL_TEXTURE_HASH, MATERIAL_TEXTURE_SIZE, MATERIAL_TEXTURE_UV_SET, MATERIAL_TEXTURE_UV_TRANSFORM

## Material parameters and program bindings

The named program, parameter or input is absent, duplicated or incompatible with its declaration.

Fix: Use the exact program and binding IDs from MaterialModule. Match each value, sampler and optional vertex attribute to the declared type and shape. For a capacity rejection, lower the number of entries or select a supported explicit budget.

API: `Engine.Rendering.MaterialProgramBinding`

Example: [glsl-lit-material](../examples/glsl-lit-material/README.md)

Codes: MATERIAL_BINDING_CAPACITY, MATERIAL_BINDING_REFLECTION, MATERIAL_BOUND_TEXTURE_SAMPLER_UNSUPPORTED, MATERIAL_COUNT, MATERIAL_DUPLICATE_ID, MATERIAL_IMPLICIT_IMAGE_TARGET, MATERIAL_INPUT_CONFLICT, MATERIAL_PROGRAM_BINDING, MATERIAL_PROGRAM_DEFAULT_BOUND, MATERIAL_PROGRAM_DEFAULT_REQUIRED, MATERIAL_PROGRAM_GPU_LIMIT, MATERIAL_PROGRAM_ID, MATERIAL_PROGRAM_LIBRARY_REQUIRED, MATERIAL_PROGRAM_MATERIAL_ID, MATERIAL_PROGRAM_MISSING, MATERIAL_UNIFORM_BINDING, MATERIAL_UNIFORM_DEVICE_RANGE, MATERIAL_UNIFORM_LAYOUT, MATERIAL_UNIFORM_VALUE, MATERIAL_UNKNOWN_ID

## Material field and vertex inputs

A field, vertex stage or previous-frame input is unsupported by the active material or renderer route.

Fix: Declare the producer and sampler in the same supported plan. Match resource dimensions, vertex layout and History scope to the consuming pass. For Windows Forward field sampling, start from the GPU1 example.

API: `Engine.Rendering.MaterialProgramBinding`

Example: [glsl-vertex-water](../examples/glsl-vertex-water/README.md)

Codes: MATERIAL_FIELD_BINDINGS, MATERIAL_FIELD_CAPACITY, MATERIAL_FIELD_CYCLE, MATERIAL_FIELD_DECLARATION_MISMATCH, MATERIAL_FIELD_DECLARATION_REQUIRED, MATERIAL_FIELD_DEVICE_UNSUPPORTED, MATERIAL_FIELD_EXTENT_BUDGET, MATERIAL_FIELD_FRAME_INPUT_UNSUPPORTED, MATERIAL_FIELD_FUSED_SUBMISSION_REQUIRED, MATERIAL_FIELD_GPU_LIMIT, MATERIAL_FIELD_ID, MATERIAL_FIELD_JSON_VERSION, MATERIAL_FIELD_LAYERED_ROWS_JSON_SCHEMA, MATERIAL_FIELD_LAYOUT, MATERIAL_FIELD_OWNER_LAYOUT, MATERIAL_FIELD_PIPELINE_DRAW_REQUIRED, MATERIAL_FIELD_PIPELINE_REQUIRED, MATERIAL_FIELD_PREPASS_UNSUPPORTED, MATERIAL_FIELD_PRODUCER_REQUIRED, MATERIAL_FIELD_PROGRAM_DECLARATION, MATERIAL_FIELD_PROGRAM_LIBRARY_REQUIRED, MATERIAL_FIELD_REFLECTION, MATERIAL_FIELD_RESOURCE, MATERIAL_FIELD_RESOURCE_ID, MATERIAL_FIELD_RETAINED_REQUIRED, MATERIAL_FIELD_SAMPLER, MATERIAL_FIELD_SCENE_DEPENDENCY, MATERIAL_OPAQUE_COLOR_NOT_CONFIGURED, MATERIAL_OPAQUE_DEPTH_FORWARD_REQUIRED, MATERIAL_OPAQUE_DEPTH_NOT_CONFIGURED, MATERIAL_OPAQUE_DEPTH_REFLECTION, MATERIAL_OPAQUE_VIEW_DEPTH_CAMERA, MATERIAL_PREVIOUS_VIEW_REFLECTION, MATERIAL_SCREEN_DATA_REQUIRED, MATERIAL_SCREEN_DATA_RESERVED_SYMBOL, MATERIAL_TEMPORAL_SURFACE_ENTRY, MATERIAL_TEMPORAL_WRAPPER_SOURCE, MATERIAL_VERTEX_COLOR_PROGRAM, MATERIAL_VERTEX_PARAMETER, MATERIAL_VERTEX_PRESET

## Material alpha and raster state

The selected material output, depth mode, culling settings or alpha mode cannot be composed on this raster path.

Fix: For cutout, use the opaque masked shader contract and request MSAA before enabling AlphaToCoverage. For blending, use a matching translucent output and accepted blend mode. Review shadow and depth restrictions for the chosen mode.

API: `Engine.Rendering.ForwardRasterState`

Example: [forward-raster-state](../examples/forward-raster-state/README.md)

Codes: MATERIAL_ADDITIVE_CAST_SHADOW_UNSUPPORTED, MATERIAL_ADDITIVE_DEFERRED_UNSUPPORTED, MATERIAL_ADDITIVE_FORMAT_UNSUPPORTED, MATERIAL_ADDITIVE_HDR_REQUIRED, MATERIAL_ALPHA_AFFINE_WORLD_REQUIRED, MATERIAL_ALPHA_CAST_SHADOW_UNSUPPORTED, MATERIAL_ALPHA_DEFAULT_HDR_FORWARD_REQUIRED, MATERIAL_ALPHA_FORMAT_UNSUPPORTED, MATERIAL_BLEND_PIPELINE_UNSUPPORTED, MATERIAL_BLEND_UNSUPPORTED, MATERIAL_DEPTH_COMPARE, MATERIAL_FRONT_FACING_FORWARD_REQUIRED, MATERIAL_GLSL_DISCARD_OPAQUE_REQUIRED, MATERIAL_GLSL_FRAG_DEPTH_FORWARD_REQUIRED, MATERIAL_GLSL_TRANSLUCENT_BLEND_REQUIRED, MATERIAL_GLSL_TRANSLUCENT_DEFERRED_UNSUPPORTED, MATERIAL_GLSL_TRANSLUCENT_OUTPUT_REQUIRED, MATERIAL_GLSL_VERTEX_OPAQUE_REQUIRED, MATERIAL_MASKED_CAST_SHADOW_UNSUPPORTED, MATERIAL_MASKED_ENTRY, MATERIAL_MASKED_FORWARD_GEOMETRY, MATERIAL_MASKED_OPAQUE_BLEND_REQUIRED, MATERIAL_MASKED_SHADOW_INPUTS, MATERIAL_MASKED_SHADOW_SOURCE, MATERIAL_MASKED_TEMPORAL_UNSUPPORTED, MATERIAL_POLYGON_OFFSET, MATERIAL_PREMULTIPLIED_AUTHOR_ORDERED_TEMPORAL_UNSUPPORTED, MATERIAL_PREMULTIPLIED_BLEND_FORMAT_UNSUPPORTED, MATERIAL_PREMULTIPLIED_DEFERRED_UNSUPPORTED, MATERIAL_PREMULTIPLIED_ENTRY, MATERIAL_PREMULTIPLIED_FORMAT_UNSUPPORTED, MATERIAL_PREMULTIPLIED_HDR_FORWARD_REQUIRED, MATERIAL_PREMULTIPLIED_HDR_REQUIRED, MATERIAL_PREMULTIPLIED_NAMED_PROGRAM_REQUIRED, MATERIAL_PREMULTIPLIED_PROGRAM_BLEND_REQUIRED, MATERIAL_PREMULTIPLIED_SINGLE_INSTANCE_REQUIRED, MATERIAL_RASTER_PASS_UNSUPPORTED, MATERIAL_RASTER_PIPELINE_CAPACITY, MATERIAL_RASTER_SIDE, MATERIAL_STRAIGHT_ALPHA_BINDING_REQUIRED, MATERIAL_STRAIGHT_ALPHA_DEFAULT_INPUTS_REQUIRED, MATERIAL_STRAIGHT_ALPHA_DEFAULT_PACKAGE_REQUIRED, MATERIAL_STRAIGHT_ALPHA_ENTRY, MATERIAL_STRAIGHT_ALPHA_HDR_FORWARD_REQUIRED, MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED, MATERIAL_STRAIGHT_ALPHA_SCREEN_DATA_UNSUPPORTED

## Material lighting diagnostics

The material stage, light, shadow receiver or view binding is incompatible with the rendering profile.

Fix: Select the supported named Windows Forward material route, register the required environment or light inputs and use the matching Surface output. Disable the rejected lighting role or use a supported target.

API: `Engine.Rendering.MaterialProgramBinding`

Example: [glsl-lit-material](../examples/glsl-lit-material/README.md)

Codes: MATERIAL_CLASSIC_MODEL, MATERIAL_CLASSIC_OPAQUE_REQUIRED, MATERIAL_CLASSIC_PARAMETER, MATERIAL_CLASSIC_PHONG_SETTINGS, MATERIAL_CLASSIC_TOON_GRADIENT, MATERIAL_COMBINE, MATERIAL_DEVICE_ABI_MISMATCH, MATERIAL_DEVICE_ABI_REQUIRED, MATERIAL_FORWARD_FOG_PARAMETER, MATERIAL_FORWARD_GEOMETRY_REQUIRED, MATERIAL_FORWARD_LOCAL_SHADOW_PRODUCT_REQUIRED, MATERIAL_FORWARD_RECT_AREA_PBR_REQUIRED, MATERIAL_FORWARD_RECT_AREA_RECOOK_REQUIRED, MATERIAL_FORWARD_SCENE_LIGHT_PRODUCT_REQUIRED, MATERIAL_FORWARD_SURFACE_LIGHTING_UNSUPPORTED, MATERIAL_GLSL_FORWARD_REQUIRED, MATERIAL_GLSL_LIT_ENVIRONMENT_BINDING, MATERIAL_GLSL_LIT_ENVIRONMENT_REFLECTION, MATERIAL_GLSL_LIT_FORWARD_REQUIRED, MATERIAL_GLSL_LIT_MASK_REQUIRED, MATERIAL_GLSL_LIT_NAMED_PROGRAM_REQUIRED, MATERIAL_GLSL_VARYING_CAPACITY, MATERIAL_GLSL_VERTEX_FIELD_FORWARD_REQUIRED, MATERIAL_GLSL_VERTEX_FIELD_SOURCE, MATERIAL_GLSL_VERTEX_GRASS_WIND_UNSUPPORTED, MATERIAL_LIGHTING_BINDING, MATERIAL_LIGHTING_GPU_LIMIT, MATERIAL_LIGHTING_REFLECTION, MATERIAL_LIGHT_DEVICE_RANGE, MATERIAL_SCENE_READ_LOD, MATERIAL_SCENE_READ_REFLECTION, MATERIAL_SHADOW_LIGHT, MATERIAL_SHADOW_REFLECTION, MATERIAL_SHADOW_REQUIRED, MATERIAL_UNLIT_LIGHTING_MAP

## Physical material values

A physical Surface field or its map, range or combination is invalid for this material.

Fix: Supply finite values in the field ranges and bind the requested map with its documented color space and channel layout. Build a supported physical Surface on a profile that supplies its lighting and scene inputs.

API: `Engine.Rendering.ForwardMaterial`

Example: [gltf-pbr-maps](../examples/gltf-pbr-maps/README.md)

Codes: MATERIAL_ANISOTROPY_FACTOR, MATERIAL_ANISOTROPY_IMPLICIT_REQUIRED, MATERIAL_CLEARCOAT_NORMAL_SCALE, MATERIAL_CLEARCOAT_RANGE, MATERIAL_DIELECTRIC_SPECULAR_RANGE, MATERIAL_IRIDESCENCE_FACTOR, MATERIAL_NONFINITE, MATERIAL_PBR_MAP_COLOR_SPACE, MATERIAL_PBR_MAP_FACTOR, MATERIAL_PBR_MAP_FORWARD, MATERIAL_PBR_MAP_TARGET, MATERIAL_PBR_TEXTURE_FORMAT, MATERIAL_PBR_TEXTURE_SHAPE, MATERIAL_PHYSICAL_DESCRIPTOR_LIMIT, MATERIAL_SHEEN_FACTOR, MATERIAL_SURFACE_HDR_REQUIRED, MATERIAL_TRANSMISSION_DEPTH_FORMAT, MATERIAL_TRANSMISSION_DEPTH_NOT_CONFIGURED, MATERIAL_TRANSMISSION_FACTOR, MATERIAL_TRANSMISSION_MIP_FORMAT, MATERIAL_TRANSMISSION_MIXED_LAYER, MATERIAL_TRANSMISSION_TARGET

## Material product diagnostics

A material Cook input, package, revision or renderer binding is missing, stale, incompatible or invalid.

Fix: Fix the first compiler diagnostic and Cook again using the pinned SDK. Keep the package, its manifest and resource files from the same generation. Rebuild or restart when the shader declaration or native layout changed.

API: `Engine.Rendering.Vulkan.ShaderDevelopmentCooker`

Example: [shader-development](../examples/shader-development/README.md)

Codes: MATERIAL_CHANGE_COUNT, MATERIAL_CHANGE_DUPLICATE, MATERIAL_CHANGE_EXPECTED, MATERIAL_COMPILER, MATERIAL_COOK_IMAGE_MISMATCH, MATERIAL_HASH_CACHE_CLOSED, MATERIAL_LEGACY_FRAGMENT_HDR_UNSUPPORTED, MATERIAL_LEGACY_FRAGMENT_RELOAD, MATERIAL_LIBRARY_BUDGET_REQUIRED, MATERIAL_LIBRARY_HASH, MATERIAL_LIBRARY_READER_BUDGET, MATERIAL_LIBRARY_REFERENCE, MATERIAL_LIBRARY_SCHEMA, MATERIAL_LIBRARY_SIZE, MATERIAL_LIBRARY_VERSION, MATERIAL_PACKAGE_CONTRACT, MATERIAL_PACKAGE_ENTRY, MATERIAL_PACKAGE_FILE, MATERIAL_PACKAGE_HASH, MATERIAL_PACKAGE_SCHEMA, MATERIAL_PACKAGE_SIZE, MATERIAL_PACKAGE_SOURCE, MATERIAL_PRESET, MATERIAL_SHADER_CONTRACT, MATERIAL_SHADER_GENERATION, MATERIAL_SHADER_PARAMETER, MATERIAL_SHADER_RESERVED_SYMBOL, MATERIAL_SNAPSHOT_CANONICAL, MATERIAL_SNAPSHOT_FORMAT, MATERIAL_SNAPSHOT_HASH, MATERIAL_SNAPSHOT_LENGTH, MATERIAL_SNAPSHOT_NESTED, MATERIAL_SNAPSHOT_ORDER, MATERIAL_SOURCE_SIZE, MATERIAL_WRAPPER_SOURCE

## GLSL stage and binding diagnostics

The GLSL declaration or operation has an incompatible shader stage, type or input binding.

Fix: Use the stage-specific GlslInputs entry point. Bind the sampler or varying by its exact name and match the declared type on both stages. Use explicit LOD in stages without derivatives.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [glsl-shader](../examples/glsl-shader/README.md)

Codes: SHADER_GLSL_ATTRIBUTE_STAGE, SHADER_GLSL_CUBE_OPERATION, SHADER_GLSL_CUBE_STAGE, SHADER_GLSL_CUBE_UNIFORM, SHADER_GLSL_DERIVATIVE_STAGE, SHADER_GLSL_IMPLICIT_LOD_STAGE, SHADER_GLSL_LAYERED_OPERATION, SHADER_GLSL_LAYERED_SAMPLER, SHADER_GLSL_MATRIX_UNIFORM, SHADER_GLSL_POST_SCENE_INPUT, SHADER_GLSL_POST_VIEW, SHADER_GLSL_TEXEL_SAMPLER, SHADER_GLSL_VARYING_INTERFACE, SHADER_GLSL_VARYING_NAME, SHADER_GLSL_VARYING_QUALIFIER, SHADER_GLSL_VARYING_TYPE, SHADER_GLSL_VARYING_UNUSED, SHADER_GLSL_VARYING_VERTEX, SHADER_GLSL_VERTEX_CONTRACT, SHADER_GLSL_VERTEX_RESOURCE

## GLSL fragment output diagnostics

A GLSL fragment output, discard or depth operation violates the selected pass contract.

Fix: Use the matching GlslOutputs entry point, write every declared output and keep discard and depth writes within a supported fragment entry point. Check the profile before selecting multiple color outputs.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [glsl-lit-material](../examples/glsl-lit-material/README.md)

`SHADER_GLSL_DISCARD_STAGE` rejects discard in vertex, post, compute and translucent programs, including their helpers.

Codes: SHADER_GLSL_DISCARD_STAGE, SHADER_GLSL_FRAG_DEPTH_DISCARD, SHADER_GLSL_FRAG_DEPTH_ENTRY, SHADER_GLSL_FRAG_DEPTH_RANGE, SHADER_GLSL_OUTPUT_LOCATION, SHADER_GLSL_PASS_OUTPUT, SHADER_GLSL_PHYSICAL_ENTRY, SHADER_GLSL_RASTER_MRT_UNSUPPORTED

## GLSL typed program diagnostics

The GLSL parser or lowering pass rejected the indicated syntax, numeric signature, aggregate or control-flow expression.

`THREE_SHADER_GLSL` identifies the material by `material.name` or by its C# construction site. `SHADER_GLSL_CONTROL_IR` can identify the output and the region that owns its value. For a local used after the region, declare the variable before the branch or loop and assign it within the region. `SHADER_GLSL_CONTROL_EAGER` identifies a branch that still evaluates both paths. A Three `ShaderMaterial` helper that takes a `sampler2D` parameter, such as `float shadow(sampler2D map, vec2 uv)`, reads it inside the branch with implicit LOD, as WebGL does, when its footprint cannot be computed before the branch. In a Three cutout material, the location and reason refer to the color pass. `SHADER_GLSL_DISCARD_DEFERRED` identifies color shading that needs a derivative or an implicit mip footprint the compiler cannot move ahead of the final cutout. Move that calculation before `discard`, or use `textureGrad` with gradients computed before `discard` or `textureLod`. Shadow coverage keeps its separate cutout checks.

`THREE_SHADER_UNIFORM_ARRAY_LENGTH` identifies the uniform and the declared and supplied sizes. Use a C# array with the declared length, within the GPU uniform buffer range (16 bytes per scalar or vector, 64 per `Matrix4`); split larger tables or move them to a `DataTexture`. `THREE_SHADER_DEFINE` identifies an invalid define key or a multiline replacement. With `THREE_SHADER_DEFINES_CHANGED`, apply the new definitions in the scene declaration and run a development update or Cook. For `SHADER_GLSL_INCLUDE`, check the chunk name in the diagnostic. Three supports the definitions listed under [Defines and chunks](threejs-differences.md).

`GAME_DEV_THREE_ASSET_TIER3` indicates a change to the scene's glTF/HDR inputs or their contents. If a loaded file changed, the development log includes its path. The new process prepares its own cooked scene before taking over.

### Three GLSL nonfinite output

Set `ENGINE_THREE_GLSL_CHECK_NONFINITE=1` before cooking a test product or starting its development session. Render the same view and tick that produced the bad value. The development marker reports the output and pixel, and the material recheck can resolve the GLSL source and node. Add `ENGINE_DEV_NONFINITE=reject` when testing strict rejection. Normal Three Cook uses GPU arithmetic for authored mesh and visual post GLSL. Fixed numerical passes use their existing checks.

`THREE_IMAGE_FORMAT` reports the Vulkan format and required sampling features. Use a device that supports the requested format and filtering, or select a texture format and sampler supported by the target. `THREE_IMAGE_UPLOAD_REQUIRED` identifies a sampler without the matching cooked texture in the current renderer.

Fix: Use the source location in the diagnostic. Match the declared types and signatures, initialize all reachable outputs, use supported includes and bounded control flow, then compile the isolated expression or pass again.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [glsl-shader](../examples/glsl-shader/README.md)

Codes: SHADER_GLSL_AGGREGATE_BOUND, SHADER_GLSL_BRANCH_RUNTIME, SHADER_GLSL_CONTROL_EAGER, SHADER_GLSL_CONTROL_IR, SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE, SHADER_GLSL_CUTOUT_PAIR, SHADER_GLSL_DISCARD_DEFERRED, SHADER_GLSL_INCLUDE, SHADER_GLSL_INCLUDE_SYMBOL, SHADER_GLSL_STRUCT, SHADER_GLSL_TYPED_NUMERIC_SIGNATURE, SHADER_GLSL_VERTEX_POSITION_FORM, SHADER_GLSL_VERTEX_CLIP_BOUND, THREE_SHADER_GLSL

- In Three `ShaderMaterial`, `gl_Position` is the built-in WebGL clip-space output. Assign it with a `vec4`, including on every reachable path that emits a vertex. Remove any declaration of the built-in name. The separate local-space `GlslInputs.Vertex` entry accepts `transformed` and `objectNormal` and retains its direct projection shorthand.
- `SHADER_GLSL_VERTEX_CLIP_BOUND` means that the material specifies a local `displacementBound` together with a general clip position. An arbitrary projection supplies no local displacement for the engine to check. Omit the bound and set `mesh.frustumCulled = false` when the original bounds could hide visible geometry, or use the direct affine form to keep the local displacement contract.

## Shader graph input diagnostics

A graph resource, binding, symbol, sample mode or referenced node is invalid for the program.

Fix: Use a node and resource from the same ShaderGraphBuilder. Declare input resources first, bind matching types by name and check required texture format, dimension and stage before sampling.

API: `Engine.Rendering.ShaderGraphBuilder`

Example: [glsl-numeric-textures](../examples/glsl-numeric-textures/README.md)

Codes: SHADER_ASSET_BOUNDS, SHADER_ASSET_DUPLICATE, SHADER_ASSET_FIELD, SHADER_ASSET_JSON, SHADER_BUFFER_TEXEL_COORDINATE, SHADER_BUFFER_TEXEL_RESOURCE, SHADER_BUFFER_TEXEL_STAGE, SHADER_CUBE_ABI, SHADER_CUBE_STAGE, SHADER_DESCRIPTOR_BINDING, SHADER_DESCRIPTOR_TYPE, SHADER_INPUT_BUDGET, SHADER_PARAMETER_BOUNDS, SHADER_PREVIOUS_VIEW_POSITION, SHADER_PREVIOUS_VIEW_RESOURCE, SHADER_PREVIOUS_VIEW_STAGE, SHADER_PREVIOUS_VIEW_UV, SHADER_REFERENCE_BOOL, SHADER_REFERENCE_BUFFER_TEXEL, SHADER_REFERENCE_COMPUTE_PAIR, SHADER_REFERENCE_FOLD, SHADER_REFERENCE_FRAGMENT_DERIVATIVE, SHADER_REFERENCE_GLSL_INTEGER_UNDEFINED, SHADER_REFERENCE_GLSL_TYPED_NUMERIC, SHADER_REFERENCE_NATIVE, SHADER_REFERENCE_NONFINITE, SHADER_REFERENCE_PARAMETER, SHADER_REFERENCE_PREVIOUS_VIEW, SHADER_REFERENCE_RESOURCE, SHADER_REFERENCE_SURFACE, SHADER_REFERENCE_SURFACE_IDENTITY, SHADER_REFERENCE_TEXTURE_GRAD, SHADER_REFERENCE_VERTEX, SHADER_REFERENCE_VIEW, SHADER_RESOURCE_BOUNDS, SHADER_RESOURCE_DECLARATION, SHADER_RESOURCE_OWNER, SHADER_RESOURCE_TYPE, SHADER_RESOURCE_UNDEFINED, SHADER_SAMPLE_ABI, SHADER_SAMPLE_STAGE, SHADER_SHADOW_ABI, SHADER_SHADOW_CAPACITY, SHADER_SHADOW_FILTER, SHADER_SHADOW_RECEIVER_FILTER, SHADER_SHADOW_STAGE, SHADER_VIEW_COORDINATE_ABI, SHADER_VIEW_STAGE

## Shader numeric and expression diagnostics

A shader operation, constant, expression or semantic has an invalid shape, range or stage.

Fix: Inspect the reported node and source span. Match scalar, vector or matrix widths and semantics, use finite constants and valid component indices, and choose an operation supported by that stage.

API: `Engine.Rendering.ShaderGraphBuilder`

Example: [shader-expression](../examples/shader-expression/README.md)

Codes: SHADER_COLOR_SPACE, SHADER_COMPONENTS_INDICES, SHADER_COMPONENTS_SEMANTIC, SHADER_COMPONENTS_STAGE, SHADER_COMPONENT_BINDING_BOUNDS, SHADER_COMPONENT_BOUNDS, SHADER_COMPONENT_BUILD, SHADER_COMPONENT_CONSTRUCTION_FAILED, SHADER_COMPONENT_HIDDEN_INPUT, SHADER_COMPONENT_HIDDEN_PARAMETER, SHADER_COMPONENT_HIDDEN_RESOURCE, SHADER_COMPONENT_ID, SHADER_COMPONENT_OUTPUT, SHADER_COMPONENT_OUTPUT_RESOURCE, SHADER_COMPONENT_PORTS, SHADER_COMPONENT_PORT_BINDING, SHADER_COMPONENT_PORT_TYPE, SHADER_COMPONENT_RESOURCES, SHADER_COMPONENT_RESOURCE_BINDING, SHADER_COMPONENT_RESOURCE_TYPE, SHADER_COMPONENT_STAGE, SHADER_COMPONENT_STAGES, SHADER_CONDITIONAL_BOUNDS, SHADER_CONDITIONAL_BUILD, SHADER_CONDITIONAL_CONSTRUCTION_FAILED, SHADER_CONDITIONAL_REGION, SHADER_CONDITIONAL_SAMPLE_STAGE, SHADER_CONDITIONAL_SCOPE, SHADER_CONDITIONAL_STAGE, SHADER_CONDITIONAL_TYPE, SHADER_CONSTANT_NONFINITE, SHADER_DERIVATIVE_STAGE, SHADER_ENUM, SHADER_EXPRESSION_DEFAULT, SHADER_FOLD_BOUNDS, SHADER_FOLD_BUILD, SHADER_FOLD_CONSTRUCTION_FAILED, SHADER_FOLD_COUNT, SHADER_FOLD_NESTING, SHADER_FOLD_REGION, SHADER_FOLD_SCOPE, SHADER_FOLD_STAGE, SHADER_FOLD_TYPE, SHADER_NATIVE_CONFLICT, SHADER_NATIVE_SIGNATURE, SHADER_NATIVE_UNDEFINED, SHADER_NUMERIC_SEMANTIC, SHADER_NUMERIC_STAGE, SHADER_NUMERIC_TARGET_STAGE, SHADER_NUMERIC_TEXTURE_BINDING, SHADER_NUMERIC_TEXTURE_LAYOUT, SHADER_NUMERIC_TYPE, SHADER_OPERATION_UNSUPPORTED, SHADER_SEMANTIC_MISMATCH, SHADER_SEMANTIC_TYPE, SHADER_TYPE_MISMATCH, SHADER_TYPE_UNSUPPORTED, SHADER_WORLD_POSITION_DECLARATION

## Shader stage and output diagnostics

The shader lacks the inputs or output required by its selected stage, producer, material or post profile.

Fix: Start from a stage-specific example. Match the output semantic and shape, bind the required color, depth and motion inputs and select a compatible render profile.

API: `Engine.Rendering.ShaderGraphBuilder`

Example: [glsl-targets-coast](../examples/glsl-targets-coast/README.md)

Codes: SHADER_COMPUTE_NATIVE_NAMES, SHADER_COMPUTE_NATIVE_STAGE, SHADER_COMPUTE_NATIVE_UNDEFINED, SHADER_COMPUTE_PAIR_ABI, SHADER_COMPUTE_PAIR_NAME, SHADER_COMPUTE_PAIR_OUTPUT, SHADER_COMPUTE_PAIR_PRIMARY, SHADER_COMPUTE_PAIR_STAGE, SHADER_COMPUTE_PROOF_MODE, SHADER_COMPUTE_PROOF_STAGE, SHADER_COMPUTE_VALIDATION_MODE, SHADER_COMPUTE_VALIDATION_STAGE, SHADER_FRAGMENT_DERIVATIVE_STAGE, SHADER_FRAME_BINDING, SHADER_FRAME_LAYOUT, SHADER_GBUFFER_ABI, SHADER_GBUFFER_CAPACITY, SHADER_GBUFFER_STAGE, SHADER_LIGHTING_STAGE, SHADER_MASKED_ABI, SHADER_MASKED_TEMPORAL_UNSUPPORTED, SHADER_MATERIAL_DEVICE_ABI, SHADER_MATERIAL_FIELD_ABI, SHADER_MOTION_ABI, SHADER_MOTION_STAGE, SHADER_OUTPUT_TYPE, SHADER_POST_TEXTURE2D_STAGE, SHADER_PREMULTIPLIED_ABI, SHADER_STAGE_UNSUPPORTED, SHADER_STRAIGHT_ALPHA_ABI, SHADER_SURFACE_ABI, SHADER_SURFACE_BUFFER_ABI, SHADER_SURFACE_LIGHTING_VALUE, SHADER_SURFACE_OUTPUT, SHADER_SURFACE_PHYSICAL_VALUE, SHADER_SURFACE_RESOURCE_STAGE, SHADER_SURFACE_SAMPLE_ABI, SHADER_SURFACE_STAGE, SHADER_SURFACE_VALUE, SHADER_TEMPORAL_SURFACE_ABI, SHADER_TEMPORAL_SURFACE_VALUE, SHADER_VERTEX_NORMAL_OUTPUT

## Shader cook and product diagnostics

The Shader compiler or package check found a missing tool, invalid product, unsupported target or exceeded budget.

Fix: Read the first Cook diagnostic, use the pinned SDK and matching target, and trim the named nodes or resources when a budget is exceeded. Regenerate the shader and keep the binary and reflection from one Cook.

For `game-three`, `AUTHORING_COOK_CACHE_CAPACITY` reports the required cache bytes and available device memory. The cache has no separate entry quota on a Forward device. `SHADER_PRODUCT_BUDGET` names the program, file size and applicable shader limit. Give the material a name to locate it. Extended IR budget schemas 60 and 61 allow more than 2 MiB. Use a matching reader for post package 2 and material packages 33–64. Check explicit input and archive budgets before retrying.

API: `Engine.Rendering.Vulkan.ShaderDevelopmentCooker`

Example: [shader-development](../examples/shader-development/README.md)

Codes: AUTHORING_COOK_CACHE_CAPACITY, SHADER_BUDGET_CAPABILITY, SHADER_BUDGET_ENVELOPE, SHADER_CAPABILITY_DECLARATION, SHADER_CAPABILITY_REQUIRED, SHADER_COMPILER, SHADER_COMPILER_ARCHIVE, SHADER_COMPILER_BYTES, SHADER_COMPILER_HOST, SHADER_COMPILER_ID, SHADER_COMPILER_PATH, SHADER_COMPILER_START, SHADER_DEV_CANDIDATE_ASSET_OWNER, SHADER_DEV_CANDIDATE_COMPATIBLE, SHADER_DEV_CANDIDATE_MISMATCH, SHADER_DEV_CANDIDATE_PENDING, SHADER_DEV_COLOR_NOT_PREPARED, SHADER_DEV_FIRST_FRAME_TIMING_BUSY, SHADER_DEV_HISTORY_COPY_LAYOUT, SHADER_DEV_MATERIAL_DIAGNOSTIC_FAILED, SHADER_DEV_MATERIAL_DIAGNOSTIC_NO_EXPRESSION, SHADER_DEV_MATERIAL_DIAGNOSTIC_NO_SITE, SHADER_DEV_MATERIAL_DIAGNOSTIC_SOURCE, SHADER_DEV_MATERIAL_DIAGNOSTIC_TEARDOWN, SHADER_DEV_MATERIAL_DIAGNOSTIC_UNAVAILABLE, SHADER_DEV_MATERIAL_FIXTURE, SHADER_DEV_NOT_READY, SHADER_DEV_OUTPUT_EXISTS, SHADER_DEV_RENDERER_RETAINED, SHADER_DEV_SHARED_DEVICE_PROFILE, SHADER_DEV_SOURCE_NOT_DECLARED, SHADER_DEV_SUBMISSION_LEDGER_MISMATCH, SHADER_DEV_VERTEX_REQUIRED, SHADER_DEV_WORKER_ID, SHADER_DEV_WORKER_POOL, SHADER_DEV_WORKER_PRODUCT, SHADER_DEV_WORKER_PROTOCOL, SHADER_DEV_WORKER_STAGE, SHADER_DEV_WORKER_START, SHADER_GRAPH_FROZEN, SHADER_GRAPH_FUNCTION_RESOURCE, SHADER_GRAPH_FUNCTION_SIGNATURE, SHADER_GRAPH_FUNCTION_UNDEFINED, SHADER_GRAPH_OWNER, SHADER_IDENTITY_RESOURCE, SHADER_IDENTITY_STAGE, SHADER_IR_INVALID, SHADER_ITERATION_SPIRV, SHADER_NODE_ORDER, SHADER_NODE_REFERENCE, SHADER_PACKAGE_IDENTITY, SHADER_PRODUCT_BUDGET, SHADER_PRODUCT_LENGTH, SHADER_PROGRAM_BOUNDS, SHADER_PROOF, SHADER_REFLECTION_SCHEMA, SHADER_SOURCE_BOUNDS, SHADER_SOURCE_IDENTITY, SHADER_TARGET_UNSUPPORTED

## Forward multisample diagnostics

The selected multisampling, antialiasing or HDR attachment format exceeds the active Forward profile or device capability.

Fix: Check the requested sample count and color format on the device. Select either MSAA or explicit FXAA. Disable the reported incompatible feature, or compare an available lower sample count with the default HDR format.

API: `Engine.Rendering.RenderPipelineSettings`

Example: [forward-msaa](../examples/forward-msaa/README.md)

Codes: FORWARD_FXAA_ARGUMENTS, FORWARD_FXAA_DEVICE_UNSUPPORTED, FORWARD_FXAA_NOT_CONFIGURED, FORWARD_FXAA_SHADER_UNSUPPORTED, FORWARD_HDR_COLOR_DEVICE_FORMAT, FORWARD_MSAA_CONFIGURATION, FORWARD_MSAA_DEVICE_UNAVAILABLE, FORWARD_MSAA_FXAA_CONFLICT, FORWARD_MSAA_OPAQUE_READ_SORTED_ALPHA, FORWARD_MSAA_OPAQUE_READ_VERTEX_ATTRIBUTES, FORWARD_MSAA_SAMPLE_COUNT, FORWARD_MSAA_STENCIL, FORWARD_MSAA_TARGET, FORWARD_MSAA_TRANSPARENT_TEMPORAL, FORWARD_MSAA_VULKAN_VERSION

## Forward shadow and lighting diagnostics

A Forward light, shadow map or receiver has incompatible inputs, resource counts, descriptors or device capabilities.

Fix: Check the light and receiver IDs, finite axes and radiance, and the selected renderer route. Reduce shadow extent, light count or required descriptors. Use the shadow map and filter type supported by the target.

API: `Engine.Rendering.RenderDirectionalShadow`

Example: [forward-scene-lights](../examples/forward-scene-lights/README.md)

Codes: FORWARD_DIRECTIONAL_SHADOW_PROJECTION, FORWARD_HEMISPHERE_CAPACITY, FORWARD_HEMISPHERE_COLOR, FORWARD_HEMISPHERE_DIRECTION, FORWARD_LIGHT_DEVICE_DESCRIPTOR_SETS, FORWARD_LIGHT_DEVICE_RANGE, FORWARD_LIGHT_FALLOFF, FORWARD_LIGHT_PIPELINE_LAYOUT, FORWARD_LIGHT_RADIANCE, FORWARD_LIGHT_REFLECTION, FORWARD_LIGHT_SHADOW_UNSUPPORTED, FORWARD_LOCAL_SHADOW_CAPACITY, FORWARD_LOCAL_SHADOW_DEPTH_UNSUPPORTED, FORWARD_LOCAL_SHADOW_DESCRIPTOR_SETS, FORWARD_LOCAL_SHADOW_DEVICE_EXTENT, FORWARD_LOCAL_SHADOW_FILTER, FORWARD_LOCAL_SHADOW_LIGHT_ID, FORWARD_LOCAL_SHADOW_MAP_SIZE, FORWARD_LOCAL_SHADOW_PIPELINE, FORWARD_LOCAL_SHADOW_PROJECTION, FORWARD_LOCAL_SHADOW_RESOURCE_ID, FORWARD_LOCAL_SHADOW_VSM_UNSUPPORTED, FORWARD_RECEIVE_SHADOW_PIPELINE, FORWARD_RECT_AREA_AXES, FORWARD_RECT_AREA_BUDGET, FORWARD_RECT_AREA_CAPACITY, FORWARD_RECT_AREA_PIPELINE, FORWARD_RECT_AREA_SHADOW_UNSUPPORTED, FORWARD_RECT_AREA_VALUE, FORWARD_SCENE_LIGHTING_ATTACHMENT_LAYOUT, FORWARD_SCENE_LIGHTING_PIPELINE, FORWARD_SHADOW_COMPARISON_UNSUPPORTED, FORWARD_SHADOW_READBACK_BYTES, FORWARD_SHADOW_READBACK_REGION, FORWARD_SHADOW_READBACK_UNAVAILABLE, FORWARD_SPOT_COOKIE_BUDGET, FORWARD_SPOT_COOKIE_LIGHT, FORWARD_SPOT_COOKIE_SAMPLER

## Forward post diagnostics

A Forward post effect received an incompatible color, depth, motion or view input, or invalid settings.

Fix: Connect the source from the matching view and HDR Forward pass. Check finite parameter ranges and the required motion or depth resources. Use the supported TAA resolve when selecting temporal accumulation.

API: `Engine.Rendering.Vulkan.ForwardRenderer`

Example: [taa-render-views](../examples/taa-render-views/README.md)

Codes: FORWARD_AO_COLOR_INPUT, FORWARD_AO_METHOD_UNSUPPORTED, FORWARD_AO_SETTINGS, FORWARD_BOKEH_SETTINGS, FORWARD_DEPTH_FOG_COLOR_INPUT, FORWARD_DEPTH_FOG_DENSITY, FORWARD_DEPTH_FOG_RANGE, FORWARD_DEPTH_FOG_SETTINGS, FORWARD_GTAO_UNSUPPORTED, FORWARD_MOTION_BLUR_SETTINGS, FORWARD_OUTLINE_SELECTION, FORWARD_OUTLINE_SETTINGS, FORWARD_OUTLINE_VIEW_REQUIRED, FORWARD_POST_HDR_INPUT, FORWARD_SSR_COLOR_INPUT, FORWARD_SSR_SETTINGS, FORWARD_TAA_COLOR_INPUT, FORWARD_TAA_RESOLVE_REQUIRED, FORWARD_TAA_SETTINGS

## Forward geometry inputs

The Forward pipeline cannot use the submitted vertex data, layout or raster capability.

Fix: Match the named vertex and instance attributes to their declaration, verify the value counts, and select a vertex and raster layout that the device supports.

API: `Engine.Rendering.ForwardRasterState`

Example: [vertex-streams](../examples/vertex-streams/README.md)

Codes: FORWARD_ATTRIBUTE_NAME, FORWARD_ATTRIBUTE_TYPE, FORWARD_ATTRIBUTE_VALUE, FORWARD_MESH_LOCAL_MEMORY_TYPE, FORWARD_MESH_RELOAD_TEST_ALLOCATION, FORWARD_VERTEX_INPUT_ATTRIBUTES, FORWARD_WIREFRAME_DEVICE_UNSUPPORTED

## Development capture diagnostics

The requested development or product capture has invalid options, an occupied destination or an unsupported host capability.

Fix: Choose a fresh output and a valid view and tick. Use start for FixedTick and FixedView, update for capture and review, and the product workflow when the host is custom.

API: `Engine.Gameplay.GameHost`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

Codes: GAME_DEV_CAPTURE, GAME_DEV_CAPTURE_EXISTS, GAME_DEV_CAPTURE_FORMAT, GAME_DEV_CAPTURE_REVIEW, GAME_DEV_CAPTURE_REVIEW_REFERENCE, GAME_DEV_FIXED_TICK, GAME_DEV_FIXED_VIEW, GAME_DEV_SCENE_REBUILD_COMMAND, GAME_DEV_SCENE_REBUILD_UNSUPPORTED, GAME_DEV_UPDATE_CAPTURE_REQUEST, GAME_FIRST_FRAME_UNANSWERED, GAME_STATS_PRESENT_FALLBACK

## Development host lifetime diagnostics

The development supervisor could not start, reach or update the requested host or generation.

The session log and status record startup errors. After a failed start or a stop, `iterate` and `update` restart the recorded project at the same session path. A rejected edit leaves the accepted state running.

API: `Engine.Gameplay.GameHost`

Example: [skeleton-asset-reload](../examples/skeleton-asset-reload/README.md)

Codes: GAME_DEV_CANDIDATE_FAILED, GAME_DEV_CANDIDATE_TIMEOUT, GAME_DEV_CHILD_FAILED, GAME_DEV_COMMAND, GAME_DEV_COMMAND_ID, GAME_DEV_COMMAND_PENDING, GAME_DEV_COMMAND_STALLED, GAME_DEV_CONTROL_MISSING, GAME_DEV_FORCED_STOP, GAME_DEV_GENERATION, GAME_DEV_GENERATION_MISSING, GAME_DEV_HANDOFF_FOCUS, GAME_DEV_HOST_EXITED, GAME_DEV_HOST_REJECTED, GAME_DEV_INPUT_CHANGED, GAME_DEV_REJECTED, GAME_DEV_RETIRE_FAILED, GAME_DEV_SESSION_DIRECTORY_REQUIRED, GAME_DEV_SESSION_OVERLAP, GAME_DEV_STARTUP_INPUT_TIMEOUT, GAME_DEV_STATE_INCOMPATIBLE, GAME_DEV_STOP_FAILED, GAME_DEV_STOP_TIMEOUT

## Development build and cache diagnostics

A development build, asset swap, prepared host or measurement request could not use the requested inputs.

Fix: Check the first compile, package or asset error in the session log. Use the pinned SDK, one active session and locked package inputs. For a prepared-host timeout or mismatch, use an ordinary start with a fresh session.

API: `Engine.Gameplay.GameHost`

Example: [skeleton-asset-reload](../examples/skeleton-asset-reload/README.md)

Codes: GAME_DEV_ARGUMENT, GAME_DEV_ASSET_APPLIED, GAME_DEV_ASSET_BUSY, GAME_DEV_ASSET_READ, GAME_DEV_ASSET_RENDERER_RETAINED, GAME_DEV_AUTHORING_MISSING, GAME_DEV_BASELINE_COMPILE, GAME_DEV_BUILD_ID, GAME_DEV_BUILD_REQUEST, GAME_DEV_BUILD_REQUEST_SIZE, GAME_DEV_CACHE_DIRECTORY, GAME_DEV_COMBINED_CSHARP, GAME_DEV_COMBINED_UNAVAILABLE, GAME_DEV_COMPILE_FAILED, GAME_DEV_DATA_TEXTURE_CACHE_LINK, GAME_DEV_DATA_TEXTURE_CACHE_WRITE, GAME_DEV_DELTA_RESTORED, GAME_DEV_DEPENDENCY_UNSHARED, GAME_DEV_ENVIRONMENT, GAME_DEV_HOST_CACHE_BOUNDS, GAME_DEV_HOST_CACHE_CLEANUP, GAME_DEV_HOST_CACHE_HASH, GAME_DEV_HOST_CACHE_INVENTORY, GAME_DEV_HOST_CACHE_LINK, GAME_DEV_HOST_CACHE_MISS, GAME_DEV_HOST_CACHE_PRODUCT, GAME_DEV_HOST_CACHE_WRITE, GAME_DEV_MEASUREMENT_PAUSED, GAME_DEV_PAUSE_UNAVAILABLE, GAME_DEV_PREPARED_HOST_ARGUMENTS, GAME_DEV_PREPARED_HOST_ATTACH_TIMEOUT, GAME_DEV_PREPARED_HOST_AUTO_MISS, GAME_DEV_PREPARED_HOST_CACHE, GAME_DEV_PREPARED_HOST_CUSTOM_PACKAGES, GAME_DEV_PREPARED_HOST_ENTRY, GAME_DEV_PREPARED_HOST_EXISTS, GAME_DEV_PREPARED_HOST_FAILED, GAME_DEV_PREPARED_HOST_INPUTS, GAME_DEV_PREPARED_HOST_LAUNCH_TIMEOUT, GAME_DEV_PREPARED_HOST_LIFETIME, GAME_DEV_PREPARED_HOST_MISS, GAME_DEV_PREPARED_HOST_OPTIONS, GAME_DEV_PREPARED_HOST_PROFILE, GAME_DEV_PREPARED_HOST_READY_TIMEOUT, GAME_DEV_PREPARED_HOST_RETRY, GAME_DEV_PREPARED_HOST_UNAVAILABLE, GAME_DEV_PRODUCT_PACING, GAME_DEV_PRODUCT_STATS_LOG, GAME_DEV_RESPONSE_ID, GAME_DEV_RESTORE_PROOF_MISSING, GAME_DEV_SHARED_IDENTITY, GAME_DEV_STATS_GPU1_REQUIRED, GAME_DEV_STATS_SECONDS, GAME_DEV_STATS_UNAVAILABLE

## Game build and cook diagnostics

The game build or Cook rejected its configuration, module, artifact or verification receipt.

Fix: Build with the game-pinned SDK and a fresh destination. Read the first compiler or Cook diagnostic. Keep the author module pair together and rebuild rather than reusing stale or iteration-only output for release.

API: `Engine.Rendering.Vulkan.ShaderDevelopmentCooker`

Example: [custom-cook-diagnostics](../examples/custom-cook-diagnostics/README.md)

Codes: GAME_COOK_INPUT_BOUNDS, GAME_COOK_INPUT_CHANGED, GAME_COOK_NATIVE_PLAN, GAME_COOK_PLAN_UNSUPPORTED, GAME_COOK_REUSE_BOUNDS, GAME_COOK_REUSE_COPY, GAME_COOK_REUSE_FILES, GAME_COOK_REUSE_GENERATION, GAME_COOK_REUSE_HASH, GAME_COOK_REUSE_INPUT, GAME_COOK_REUSE_LINK, GAME_COOK_REUSE_PATH, GAME_COOK_REUSE_RECEIPT, GAME_COOK_REUSE_RECEIPT_BOUNDS, GAME_COOK_REUSE_SCHEMA, GAME_COOK_SCENE_UNSUPPORTED, GAME_DEVELOPMENT_AUTHORING, GAME_DEVELOPMENT_PROFILE, GAME_DEVELOPMENT_REQUIRES_ITERATION, GAME_EXPORTER_CACHE_PATH, GAME_EXPORTER_INPUT_CHANGED, GAME_PRODUCT_PAYLOAD, GAME_PRODUCT_SOURCE_CHANGED, GAME_PRODUCT_SOURCE_LINK, GAME_PRODUCT_STALE, GAME_RAW_FORMAT, GAME_RENDER_WARNING, GAME_SDK_BINDING, GAME_SDK_PROFILE, GAME_SHADER_INPUT_REJECTED, GAME_SHADER_PROFILE, GAME_SHADER_RELEASE_FORMAT, GAME_SHADER_RELEASE_PATH, GAME_SHADER_RELEASE_SIZE

## Game execution and verification diagnostics

The product cannot launch, process the command or pass its smoke and UI checks with the supplied arguments.

Fix: Use the generated host or the custom host’s documented launch arguments. Choose a new run path and inspect the product log and first-frame failure, then rebuild the game and rerun the affected check.

API: `Engine.Gameplay.GameHost`

Example: [offscreen-capture](../examples/offscreen-capture/README.md)

Codes: GAME_CHECK_BINDING, GAME_CHECK_GPU_UNSUPPORTED, GAME_CHECK_OUTPUT_EXISTS, GAME_CHECK_PRODUCT_BOUNDARY, GAME_CHECK_PRODUCT_REQUIRED, GAME_COMMAND_UNSUPPORTED, GAME_HOST_CLOCK, GAME_HOST_COUNTER, GAME_HOST_FAULTED, GAME_HOST_INPUT, GAME_HOST_INPUT_CAPACITY, GAME_HOST_POINTER, GAME_HOST_POINTER_LIMIT, GAME_HOST_REENTRANT, GAME_HOST_RESET, GAME_HOST_SETTINGS, GAME_HOST_SURFACE, GAME_HOST_THREAD, GAME_PREFAB, GAME_RUN_BUILD_FAILED, GAME_RUN_LAUNCHER_ARGUMENT, GAME_RUN_LAUNCH_FAILED, GAME_RUN_SDK_FAILED, GAME_RUN_SMOKE_INCOMPLETE, GAME_RUN_SMOKE_PROFILE, GAME_SCRIPT_BUTTON, GAME_SCRIPT_CONFIGURATION, GAME_SCRIPT_EARLY_EXIT, GAME_SCRIPT_INSPECT_LIMIT, GAME_SCRIPT_INSPECT_OBJECT, GAME_SCRIPT_KEY, GAME_SCRIPT_KIND, GAME_SCRIPT_MODE, GAME_SCRIPT_POINTER, GAME_SCRIPT_SCHEMA, GAME_SCRIPT_SEND_TIMEOUT, GAME_SCRIPT_TIME, GAME_SCRIPT_WINDOWS_ONLY, GAME_SCRIPT_WINDOW_AMBIGUOUS, GAME_SMOKE_FRAMES, GAME_SMOKE_KEY, GAME_SMOKE_RECEIPT, GAME_UI_PHASE, GAME_WRONG_EXECUTION_THREAD

## SDK payload integrity diagnostics

SDK verification failed because an inventory, manifest, receipt or payload did not satisfy the package contract.

Fix: Use a fresh intact SDK matching the game manifest and rebuild the game. Keep the SDK paths regular and local. Avoid copying individual scripts or DLLs from another version into a verified SDK.

API: SDK command named in the diagnostic.

Guide: [SDK setup and commands](../QUICKSTART.md)

Codes: SDK_BINARY_FILE_HASH, SDK_BINARY_FILE_INVENTORY, SDK_BINARY_FILE_SCHEMA, SDK_BINARY_FIXED_SHADER_MISSING, SDK_BINARY_MANIFEST, SDK_BINARY_MANIFEST_BOUNDS, SDK_BINARY_MANIFEST_HASH, SDK_BINARY_MANIFEST_SCHEMA, SDK_BINARY_NATIVE_CORECLR_PAYLOAD, SDK_BINARY_PAYLOAD_BOUNDS, SDK_BINARY_PUBLIC_API, SDK_BINARY_RECEIPT_BOUNDS, SDK_BINARY_RECEIPT_NONCE, SDK_BINARY_RECEIPT_PATH, SDK_BINARY_SOURCE_REFERENCE, SDK_FILE_KIND, SDK_INVENTORY, SDK_PAYLOAD, SDK_PAYLOAD_CHANGED, SDK_REDIRECTED_PATH, SDK_TOTAL

## SDK generation and binding diagnostics

The SDK tool rejected the specified template, target, project binding or destination.

Fix: Use the game’s pinned SDK and a template and runtime in its manifest. Supply a new, short output path distinct from the SDK and game sources. Review the template-specific SDK prerequisites.

API: SDK command named in the diagnostic.

Guide: [SDK setup and commands](../QUICKSTART.md)

Codes: SDK_ARGUMENT, SDK_BINARY_GAME_IN_SDK_ROOT, SDK_BINARY_OUTPUT_PATH, SDK_BINARY_PATH_SYNTAX, SDK_BINARY_PORTABLE_PATH, SDK_BINARY_PROFILE, SDK_BINARY_PROFILE_SCHEMA, SDK_BINARY_PROJECT, SDK_BINARY_WASM_PROFILE, SDK_BINDING_HASH, SDK_BROWSER_HOST_TEMPLATE_INPUT, SDK_BROWSER_HOST_TEMPLATE_SCHEMA, SDK_BROWSER_SCENE_TEMPLATE_INPUT, SDK_BROWSER_SCENE_TEMPLATE_SCHEMA, SDK_BROWSER_SURFACE_TEMPLATE_INPUT, SDK_BROWSER_SURFACE_TEMPLATE_SCHEMA, SDK_ENTRY, SDK_FIXED_SHADER_MISSING, SDK_FIXED_SHADER_NOT_EXPORTED, SDK_GAME_NAME, SDK_GAME_SKELETON_TEMPLATE_INPUT, SDK_GAME_SKELETON_TEMPLATE_SCHEMA, SDK_PHYSICS_CONTROLLER_SCHEMA, SDK_PHYSICS_DEVELOPMENT_SCHEMA, SDK_PHYSICS_LARGE_MUTABLE_SCHEMA, SDK_PHYSICS_MUTABLE_CONTROLLER_SCHEMA, SDK_PHYSICS_MUTABLE_SCHEMA, SDK_PHYSICS_TEMPLATE, SDK_PHYSICS_TEMPLATE_SCHEMA, SDK_PROFILE, SDK_RELATIVE_BINDING, SDK_RUNTIME_OWNER_MISMATCH, SDK_RUNTIME_REPARSE, SDK_RUNTIME_REPORT_BINDING, SDK_SCENE_ANIMATION_TEMPLATE_INPUT, SDK_SCENE_ANIMATION_TEMPLATE_SCHEMA, SDK_SCENE_G6_TEMPLATE_INPUT, SDK_SCENE_G6_TEMPLATE_SCHEMA, SDK_SCENE_HOST_TEMPLATE_INPUT, SDK_SCENE_HOST_TEMPLATE_SCHEMA, SDK_SCENE_TEMPLATE_SCHEMA, SDK_SCENE_WINDOW_TEMPLATE_SCHEMA, SDK_TEMPLATE, SDK_TEMPLATE_SCHEMA, SDK_UI_EVIDENCE, SDK_UI_GPU

## SDK tool execution diagnostics

The SDK tool could not use its locked inputs, local build tool, output path or verification scope.

Fix: Run the pinned SDK tool from PowerShell 7 with the required local .NET SDK. Check the named path, make sure another invocation is not editing the same inputs, and retry using a fresh project output directory.

API: SDK command named in the diagnostic.

Guide: [SDK setup and commands](../QUICKSTART.md)

Codes: SDK_DEV_READYTORUN, SDK_DEV_VERIFICATION_CACHE_FILE_VERSION, SDK_DEV_VERIFICATION_CACHE_LINK, SDK_DEV_VERIFICATION_CACHE_PATH, SDK_ENGINE_MISSING, SDK_FLOW_ARGUMENTS, SDK_FLOW_BINDING, SDK_FLOW_LOCK_BOUNDS, SDK_FLOW_LOCK_PATH, SDK_FLOW_LOCK_UNAVAILABLE, SDK_FLOW_RECEIPT_OWNERSHIP, SDK_FLOW_SCRIPT, SDK_MSBUILD_BINDING, SDK_PUBLIC_API, SDK_TEMP_ALREADY_EXISTS, SDK_TEMP_OWNER_MISMATCH, SDK_TEMP_PROCESS_REFERENCE, SDK_TEMP_READONLY_SHARED, SDK_TEMP_RECENT, SDK_TEMP_REPARSE, SDK_TEMP_SCOPE, SDK_WRAPPER_CHANGED, SDK_XML_MISSING

## ECS fast path instance attributes

A `FastRenderAttribute` of a `FastRenderKind` cannot become an instance attribute of the page's `InstancedMesh`. The message names the kind, the attribute and the column or component.

Fix: Use a GLSL name that three.js does not use itself (not `position`, `normal`, `uv`, `color`, `instanceMatrix` …), 1 to 4 float columns of the kind's own table with one `FastInterpolation` each, a positive finite `Cyclic` period, and at most 8 attributes per kind. On the page, list only declared names in `ecs.define(kind, {instanced: true, geometry, material, attributes: [...]})`.

API: `Engine.Js.Ecs.Fast.FastRenderAttribute`, `Engine.Js.Ecs.Fast.FastInterpolation`, `Engine.Js.Ecs.Fast.FastRenderBridge`

Guide: [ECS fast path](ecs-fast.md)

Codes: ECS_BRIDGE_ATTRIBUTE_NAME, ECS_BRIDGE_ATTRIBUTE_TABLE, ECS_BRIDGE_ATTRIBUTE_SIZE, ECS_BRIDGE_ATTRIBUTE_COUNT, ECS_BRIDGE_ATTRIBUTE_PERIOD

## ECS fast path typed requests

A page request does not match its `FastRequest` declaration, or a float value is not finite or outside the declared range. `TakeRequests` leaves such a request out, counts it in `RejectedRequests`, takes the others, then throws naming the first one.

Fix: Declare the request with one type letter per value (`i` int32, `f` float32, at most 8) and a finite `Min` / `Max`. Send it with `ecs.request(name, ...values)` in the declared order; the page stops a non-finite or out-of-range float before it reaches C#. Read values with `FastRequestValue.Int(k)` / `Float(k)` matching the letter.

API: `Engine.Js.Ecs.Fast.FastRequest`, `Engine.Js.Ecs.Fast.FastRequestValue`, `Engine.Js.Ecs.Fast.FastRenderBridge`

Guide: [ECS fast path](ecs-fast.md)

Codes: ECS_BRIDGE_REQUEST_ARGS, ECS_BRIDGE_REQUEST_RANGE, ECS_BRIDGE_REQUEST_NOT_FINITE, ECS_BRIDGE_REQUEST_TYPE, ECS_BRIDGE_REQUEST_FORM, ECS_BRIDGE_REQUEST_OVERRUN

## ECS fast path step overlap

The world was read or changed while its `Step` ran on another thread (`JsGameOptions.Step`): `Write` of a bridge that never took a snapshot, `Snapshot()` called inside `Step`, or `Create` / `Destroy` / `Set` from another thread during the step. `ECS_BRIDGE_WRITE_THREADS`: `WriteThreads` outside 1..64.

Fix: In `Step`, call `world.Step()` and then `bridge.Snapshot()` on the same thread; call `bridge.Sync()` in `AfterStep`, `bridge.Write(alpha)` in `BeforeFrame`, and put world changes (`TakeRequests` → `world.Set`) in `Tick` or `AfterStep`.

API: `Engine.Js.Ecs.Fast.FastRenderBridge`, `Engine.Simulation.Fast.FastWorld`, `Engine.Js.Game.JsGameOptions`

Guide: [ECS fast path](ecs-fast.md)

Codes: ECS_BRIDGE_IN_STEP, ECS_FAST_IN_STEP, ECS_BRIDGE_WRITE_THREADS
