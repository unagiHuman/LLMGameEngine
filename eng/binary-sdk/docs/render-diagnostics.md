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

Fix: Check `ShaderGlslCompiler.LastCost` and simplify or split the GLSL. For a deliberate larger shader, use `ShaderCapacity.DeviceBudget` in `ShaderGraphBuilder` and the corresponding render budget. For supported material outputs, consider `ShaderNumericChecks.FinalOutput` when per-node checks dominate Cook cost.

API: `Engine.Rendering.ShaderGraphBuilder`, `Engine.Rendering.ShaderGlslCompiler`, `Engine.Rendering.ShaderCapacity`

Example: [skeleton render budget](../examples/skeleton-render-budget/README.md), [GLSL subset](../examples/glsl-shader/README.md)

## MATERIAL_FIELD_EXTENT

A retained RGBA32F material field has a width or height outside 1–512 for a regular field.

Fix: Reduce the resolution or use the explicit row-atlas contract for a taller field. Width and slice height each stay in 1–512, with 2–4 rows and total height at most 1024.

API: `Engine.Rendering.RenderMaterialFieldBinding`

Example: [GLSL targets and material fields](../examples/glsl-targets-coast/README.md)

## FORWARD_LOCAL_SHADOW_LIGHT_TYPE

The shadow declaration disagrees with the light kind. A directional light needs a directional projection and a PCF filter. Point and spot lights cannot take the directional projection.

Fix: Construct the sun shadow with `ForwardLightShadow.Directional` and the same direction as the light. Use the point or spot shadow declaration without `DirectionalProjection` for a local light.

API: `Engine.Rendering.ForwardLightShadow`

Example: [Forward scene lights](../examples/forward-scene-lights/README.md), [skeleton scene lights](../examples/skeleton-scene-lights/README.md)
