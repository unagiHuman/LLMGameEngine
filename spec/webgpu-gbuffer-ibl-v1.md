# Common GBuffer / Layer HDR Cube and IBL

2026-10-11. Primary GBuffer lighting and selected Layer lighting share Plan-owned baked Cube assets. This stage connects the existing diffuse irradiance/pi and GGX-prefiltered specular recipe to WebGPU; Scene probe capture/update and physical GPU quality remain separate work.

## Authored ownership

`GBufferLightingBound` and `LayerBound` accept a trailing `cubes` dictionary of `RenderAuthoringCube` handles. Its names must exactly match `RenderGBufferLightingBinding.Cubes` and the shader Cube resources. Each handle must belong to the same builder and its immutable asset content hash must match the binding asset. Missing, orphan, foreign-owner and mismatched assets are rejected before cooking.

The common `MaterialEnvironmentShader` exposes graph-level `Radiance`, `DiffuseRadiance` and `SpecularRadiance`. Existing Vulkan `MaterialEnvironment` APIs forward to these functions. The Native expressions, source spans, direction semantics, irradiance/pi weighting, analytic split-sum BRDF, roughness mip and world-to-environment yaw retain their original contracts. Authored Shader code identity includes its explicitly supplied specular mip count.

```csharp
var b = new RenderAuthoringBuilder();
var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
var diffuse = b.Cube("diffuse", environment.DiffuseCube);
var specular = b.Cube("specular", environment.SpecularCube);
var graph = new ShaderGraphBuilder();
var pixel = graph.CurrentPixel(graph.GBufferSurface());
var radiance = MaterialEnvironmentShader.Radiance(graph, pixel.Surface,
    graph.TextureCube("diffuse"), graph.TextureCube("specular"), environment.SpecularCube.MipCount,
    graph.Uniform<ShaderFloat>("intensity"), graph.Uniform<ShaderFloat>("yaw"));
var program = graph.Build("environmentLighting", graph.Compose(graph.Add(radiance, pixel.Surface.Emission), graph.Constant(1f)));
var binding = new RenderGBufferLightingBinding(
    new Dictionary<string, float[]> { ["intensity"] = [1], ["yaw"] = [0] },
    cubes: new Dictionary<string, TextureCubeAsset> { ["diffuse"] = diffuse.Asset, ["specular"] = specular.Asset });
var handles = new Dictionary<string, RenderAuthoringCube> { ["diffuse"] = diffuse, ["specular"] = specular };
var color = b.GBufferLightingBound("lighting", surface, program, binding, cubes: handles);
// LayerBound receives the same binding and handles when sharing the environment.
```

Plans with deferred Cube bindings use schema9. Their `cubeBindings` array contains `{passId,name,resource}`, sorted by pass ID then logical name. Ordinary Color/Compute Cubes retain schema7; Shadow-only Plans retain schema8; earlier canonical bytes remain unchanged. GBuffer and owned Cube declarations are required for schema9. Layers, lights and Shadow remain independently optional.

## Cook and physical ABI

Cook owns matching `{passId,name,resource,binding}` records. A Cube's group2 binding is one plus its index in the shared shader's texture resource order. Logical aliases retain separate slots but share one owned texture and upload. Existing Cube payloads, full or partial mip chains, NPOT extents and RGBA32F values remain unchanged.

The shared shader prefix and guards are preserved. Only the GBuffer wrapper suffix changes: `TextureCube<float4>` becomes a six-layer `Texture2DArray<float4>`, explicit loads perform bilinear/trilinear filtering, and sampler2/5 is removed. This uses the same manual sampling and adjacent-face corner convention as ordinary WebGPU Cube sampling. It does not claim native three-face corner averaging.

Deferred products append `engine-webgpu-gbuffer-cube-array-v1` after any Shadow array ABI suffix. Group2/b1–4 are unfilterable-float array textures. Light UBO2/6, Shadow UBO2/7 and Shadow array2/8 retain their contracts. The 320-byte author Uniform is unchanged in size. Slots16+i contain `[mipCount,baseSize,0,0]` for each logical Cube; author values occupy slots0–15. WebGPU reconstructs this metadata from its owned assets each dispatch. Shared Windows `UniformData` bytes retain their original mip-count-only metadata.

An active reflected Cube requires its metadata Uniform even when the shader has no user Uniforms. Unused declarations may be eliminated by Slang; reflection may be a subset of declared Cube slots. Present bindings must match their exact slot and array type. No sampler or optional float32-filterable feature is required. HalfUV plus four Cubes plus Shadow uses at most eleven sampled textures and retains the existing Storage limit eight and fixed owner budget.

## Update and verification scope

Uniform intensity/yaw updates write only author values and reconstructed metadata; they do not upload Cube assets again. Primary and Layer share the immutable owner pool. Data-only changes with matching shader declarations reuse shader cache entries and prepare a new candidate owner. Failed receipts, GPU scopes or owner preparation preserve the accepted textures, numeric buffers and History, and reclaim candidate resources. Successful replacement retires the prior owner after completion.

Linux C# build, actual Slang/WGSL cooking, real executor modules with a fake device, and normal publication are the verification targets. Browser/physical GPU sampling values, seams, IBL radiance, picture quality, GPU time and driver memory require separate verification. Scene probe generation, gameplay WASM integration and the new Windows common-plan adapter remain later work.

The completed Linux run passed 13 C# checks and 577 Node checks, including 38 IBL checks. Normal target check returned no diagnostics. Normal publication reused all shader products and copied twelve runtime modules byte-for-byte from source. Evidence is recorded in [completion.json](../artifacts/webgpu-linux/ibl-20261011/completion.json). The IBL fixture omits Motion and static reuse; their independent checks are included in the combined run, but simultaneous IBL rollback with those features remains unverified.
