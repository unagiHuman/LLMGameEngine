# Rendering diagnostics

Use `find-api.ps1 -Code <code>` for the meaning, repair, related public API, and example. `find-api.ps1 -Query` also searches these entries.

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

The cutout must evaluate the same way in the color and light projections. The diagnostic identifies the offending name and kind, the GLSL file, line and column, and a one-line Hint. A rejected shader update retains the accepted process and frame. Read the development session's diagnostic object for the location and Hint.

Fix: Express discard using UVs, mesh data, linked vertex varyings, uniforms, or textureLod with an explicit LOD on a 2D texture. For instanced leaf shadows, bind the phase with BindInstanceAttribute in CompileVertex, assign it to a linked varying, and read that varying in CompileLitMaterial. The light pass uses the same instance stream. Replace screen-space inputs, screen derivatives, and implicit texture LOD in the cutout.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [lit GLSL materials](../examples/glsl-lit-material/README.md), [skeleton cutout shadows](../examples/skeleton-scene-lights/README.md)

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
