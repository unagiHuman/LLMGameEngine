# Rendering diagnostics

Use `find-api.ps1 -Code <code>` for the meaning, repair, related public API, and example. `find-api.ps1 -Query` also searches these entries.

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

Fix: Use the material's existing named samplers, including `DataTexture` with or without mips and `Texture2DAsset`. For identical UV and LOD, `textureLod(leafAtlas, vUv, 1.0)` reads the same value in both passes. Implicit `texture()` uses the current pass's footprint. The existing opt-in `CoverageProjectedMip` mode can also promote eligible ordinary image reads at literal LOD zero to the shadow footprint. It leaves explicit DataTexture LODs as authored.
- `vViewDirection` is a world-space direction toward the raster eye. `vMaterialViewDirection` and `vMaterialViewNormal` use the raster view basis. `vMaterialViewDepth` is linear depth and `vMaterialDeviceDepth` is Vulkan raster depth. In color passes these use the active camera, including an additional color view. In shadows they use that shadow map's light projection. Perspective shadow depth starts at the light eye. Orthographic shadow depth starts at the near plane and its view direction is parallel. `BindMaterialCameraProjection()` exposes the corresponding matrix as `cameraViewProjection`.
- Use UVs or a linked varying in place of `vScreenUv` or `gl_FragCoord`. Use `textureLod(leafAtlas, vUv, 0.0)` in place of authored screen derivatives for a fixed filter level. For instanced leaf shadows, read the phase with `BindInstanceAttribute` in `CompileVertex` and assign a varying that `CompileLitMaterial` can read. Supply a named material uniform when a value must stay identical in both projections. Keep opaque scene inputs in a separate translucent surface.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [mipmapped leaf atlas](../examples/skeleton-leaf-atlas/README.md), [skeleton sunlight](../examples/skeleton-scene-lights/README.md)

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

Instance tint uses linear RGB in [0,1].

Fix: For numerical data use `instance with { InstanceColor = null, InstanceAttributes = [new("instanceData", ShaderValueType.Float3, new Vector4(value, 0f))] }` and read the named instance input in the vertex shader.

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

Build the pair with `RenderAuthoringComposer.TemporalAntialiasing` or the skeleton's `TemporalAntialiasing` option. Keep the pair private to the resolve. Give other passes their own History declarations.

## appearance-change

`ForwardRenderer.InspectAppearanceReset()` identifies changed inputs. `TaaHistoryPreserved` is true when the appearance change retains TAA color, depth and motion. The renderer logs the reset and retained histories after 30 consecutive frames with the same cause. A change that resets no History is not logged; `InspectAppearanceReset()` still reports it.

If a material or post time uniform resets TAA every frame, set `ForwardTemporalAntialiasingSettings.AppearancePolicy` to `ForwardTaaAppearancePolicy.PreserveOnValueChange`. The skeleton selects that policy when `TemporalAntialiasing = new()`. Author History still follows its own reset scope and input declarations.

[TAA and render views](../examples/taa-render-views/README.md)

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

Fix: Use `ForwardSide.Front` or `ForwardSide.Legacy` for the skeleton material. A standalone CookMaterial host can pass the matching Back or Double ForwardRasterState when cooking.

API: `Engine.Rendering.ForwardRasterState`, `Engine.Rendering.ForwardMaterial`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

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

A directional cascade map size is outside the supported powers of two.

Fix: Choose a power of two from 16 to 2048, for example 1024 or 2048 for a declaration that used 1536.

API: `Engine.Rendering.ForwardLightShadow`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## SHADER_FRAGMENT_DERIVATIVE_TYPE

A fragment derivative receives a value with a type or semantic the selected derivative overload does not accept.

Fix: Use floating-point fragment expressions with the required untagged semantic. For a rejected vector fwidth expression, take supported scalar component derivatives and combine the results.

API: `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.ShaderGlslCompiler`

Example: [glsl-numeric-textures](../examples/glsl-numeric-textures/README.md)

## SHADER_GLSL_UNSUPPORTED

A GLSL construct is outside the supported subset for the current stage. The source span identifies the restriction that applies.

Fix: Follow the source-positioned hint. For recursive calls, express the computation as a bounded loop or explicitly stage it. Check the selected shader stage and profile before replacing the construct.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [glsl-numeric-textures](../examples/glsl-numeric-textures/README.md)

## GAME_DEV_SESSION_STOPPED

The recorded development host has exited. Commands from an old session cannot update the abandoned host.

Fix: Start dev-game again and wait for the new session to be ready before sending updates. Run product builds and captures without targeting the old session.

API: `Engine.Gameplay.GameHost`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## GAME_DEV_RENDER_PLAN_FORMAT

The skeleton build or development host found an external render plan or shader declarations outside its supported module slots.

Fix: Use AuthorShaders/MaterialModule.cs and AuthorShaders/PostModule.cs in a game-skeleton. Put external render plans in a host that owns the explicit render composition. Keep GameRules focused on the scene and game state.

API: `Engine.Gameplay.GameHost`, `Engine.Rendering.Vulkan.AuthorShaderComposition`

Example: [skeleton-stream-techniques](../examples/skeleton-stream-techniques/README.md)

## GPU_PRESENT_EXTENT

The regular windowed Forward path was given explicit render or output extents other than 1920×1080.

Fix: Use the skeleton's normal presentation extent. For a lower internal resolution with authored DisplaySrgb post, use `GameShell.AuthorRenderScale`. For an offscreen explicit pipeline, set RenderPipelineSettings render and output dimensions independently.

API: `Engine.Rendering.RenderPipelineSettings`, `Engine.Rendering.Vulkan.ForwardRenderer`

Example: [threejs-discoverability](../examples/threejs-discoverability/README.md)

## RELOAD_SIZE

A reload payload exceeds its byte envelope. RGBA8 reload images include a header and four bytes per pixel, so checking only the pixel count can miss the limit.

Fix: Check `ForwardReloadPayload.MaximumPayloadBytes`. Reduce the dimensions or use an owned scene or shader declaration when the asset needs a larger payload.

API: `Engine.Rendering.ForwardReloadPayload`, `Engine.Rendering.ForwardTexturePayload`

Example: [skeleton-named-materials](../examples/glsl-lit-material/README.md)

## SKELETON_INSPECT_DUPLICATE

The skeleton Inspect callback wrote the same JSON key twice. This includes a collision with an existing host field such as tick.

Fix: Choose a unique key for each field when adding to JsonFields. Keep the host's own keys available.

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

Fix: Compare the same edit sequence, contract codes and pixels from the ordinary and test runs. Check which edits invalidate the preparation in the [scene dependency table](retained-scene.md#dependencies).

API: `RenderSceneBuilder.BuildRetainedFrame`, `RenderSceneBuilder.TryEdit`

Examples: [Retained instances](../examples/retained-instances/README.md).
