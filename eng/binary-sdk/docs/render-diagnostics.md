# Rendering diagnostics

Use `find-api.ps1 -Code <code>` for the meaning, repair, related public API, and example. `find-api.ps1 -Query` also searches these entries.

## SHADER_GLSL_DISCARD_SHADOW

The cutout condition must evaluate consistently in both the color and light projections. A screen-space input, implicit texture LOD, or missing coverage output can prevent the shadow from using the same cutout.

Fix: Express `discard` using UVs, mesh data, linked varyings, uniforms or a 2D texture with explicit LOD. Use `CompileLitMaterial` to carry the coverage output into the shadow pass.

API: `Engine.Rendering.ShaderGlslCompiler`

Example: [lit GLSL materials](../examples/glsl-lit-material/README.md), [skeleton cutout shadows](../examples/skeleton-scene-lights/README.md)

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
