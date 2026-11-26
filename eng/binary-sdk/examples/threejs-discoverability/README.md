# Three.js concepts in a generated game

These examples use the Windows binary SDK and a fresh `game-skeleton`. The examples replace the game's entry point with a small offscreen capture host. Each case creates a new output folder and writes a GPU capture as PPM.

```powershell
$sdk = (Resolve-Path ./EngineSdk).Path
& "$sdk/new-game.ps1" -Template game-skeleton -Name ThreeJsExamples -OutputDirectory ./ThreeJsExamples
Copy-Item "$sdk/examples/threejs-discoverability/*.cs" ./ThreeJsExamples -Force
& "$sdk/build-game.ps1" -Project ./ThreeJsExamples -Runtime CoreCLR -OutputDirectory ./ThreeJsProduct
. "$sdk/dotnet-host.ps1"
$dotnet = Resolve-BinarySdkDotnet -SdkRoot $sdk
& $dotnet ./ThreeJsProduct/ThreeJsExamples.dll $sdk ./ThreeJsCapture gltf
```

Use a fresh output directory for each case. `Capture.cs` contains the shared public Forward/Deferred composition, Cook and readback setup.

## glTF

`gltf` in [Assets.cs](Assets.cs) imports and registers glTF 2.0 geometry and materials with `GltfSceneImporter.ImportFile` (or `Import` for already loaded bytes), `GltfRenderBinding.Register` and `Instantiate`. The supplied Fox is rigged, so this static example derives a bind-pose GLB in memory by removing animation, skin and joint attributes. Use the animation case to import the original unchanged Fox.

The default adapter draws opaque base color (including a UV0 base-color map) and scalar metallic/roughness. It rejects normal, metallic-roughness, occlusion and emissive maps, nonzero emissive factors, MASK/BLEND, double-sided materials and material extensions. For a static asset, pass a `materialFactory` to create each named `ForwardMaterial`. The example shows that callback for base color. For other inputs the callback can bind a game-authored typed material and its textures within the blend, attribute and raster capabilities of the selected pipeline.

## Animation

`animation` in [Assets.cs](Assets.cs) imports Fox and CesiumMan with `IncludeSkinsAndAnimations: true`. The mixer crosses from clip 0 to clip 1 on Fox, and a player advances CesiumMan. `GltfAnimatedInstance` updates the posed geometry using CPU skinning. Each skin is limited to 32 joints, with at most four influences per vertex. The mixer blends two clips at a time. `GltfAnimatedInstance.Register` uses the default material adapter. See also SDK templates `scene-animation-mixer`, `scene-skeletal` and `scene-animation-state`. [Asset credits and licenses](THIRD-PARTY-NOTICES.md).

## Texture

`texture` in [Assets.cs](Assets.cs) cooks an in-memory 2×2 PNG using the default Windows decoder and sets repeat and mip generation explicitly. The cooker also accepts JPEG. Use sRGB for a color map and Data for numeric pixels. In Windows Forward material fragments, GLSL `texture()` and `texture2D()` choose a mip from the screen-space footprint. [Ground and anisotropy example](../image-texture-lod/README.md).

## LOD

`lod` in [Geometry.cs](Geometry.cs) crosses a distance threshold, then captures the midpoint of the two-mesh ordered coverage crossfade. Use `RenderSceneLod.Apply` or `RenderSceneLodState` for a hard mesh switch with Forward. Crossfade requires opaque Deferred without deformation motion, generated geometry or transparent Deferred layers.

## Vertex normals

`normals` in [Geometry.cs](Geometry.cs) recomputes normals for a folded indexed quad with `RenderMeshNormals.Generate`. Split vertices along a hard edge when constructing a mesh.

## Line

`line` in [Geometry.cs](Geometry.cs) turns a point sequence into an indexed ribbon with `RenderLineDefinition.CreateMesh`. Width is in world units. Pass the active camera for view alignment and rebuild the mesh when it changes. The ribbon uses the mesh raster path and supports an optional authored gradient material.

## Cutout

`cutout` in [Geometry.cs](Geometry.cs) feeds UV.x into the typed surface coverage and uses `BuildMaskedSurface`. Coverage below 0.5 is discarded. This example uses an instance with shadow casting disabled. The hand-written GLSL parser has no `discard` and the ordinary base-map material has no per-material `alphaTest` switch.

## Particles

`particles` in [Particles.cs](Particles.cs) builds one bounded GPU emitter, a generated sprite atlas, camera-facing geometry and an authored premultiplied surface. `GpuParticleEffectAuthoring` supports one to three emitters and up to 128 particles total. A single 3D Sprite declaration and GL_POINTS drawing are unavailable. For 2D sprites, use the `scene-sprite` template and `SpriteScene`.

## Environment

`environment` in [Effects.cs](Effects.cs) assembles six linear RGBA faces with alpha 1, bakes diffuse irradiance and a specular mip chain on the CPU, and attaches them with `MaterialEnvironment.Radiance` in a typed material. The standard cube cap is 64 pixels per face. See [scene environment](../scene-environment/README.md) for HDR/equirectangular import and [GLSL environment](../glsl-environment/README.md) for fragment cube sampling.

## Cube probe

`probe` in [Effects.cs](Effects.cs) creates an opaque Forward source package, advances an explicitly budgeted `DynamicProbeUpdateJob` and uses the completed specular probe's environment in another scene. Capture is limited to 64 pixels per face and an explicitly frozen direct-light/emission source. It excludes arbitrary post-processing, transparent sources and recursive cube lighting. The game owns scheduling and replacement of the completed probe.

## Forward AO

`ao` in [Effects.cs](Effects.cs) uses `ScreenSpaceEffectsAuthoring` with authored Forward depth and surface guides. It turns reflection and temporal accumulation off for one captured frame. The ordinary skeleton `PostModule` receives a `ColorPipelineBuilder` and cannot attach this recipe directly. This example supplies its own `RenderAuthoringJob` instead. There is no dedicated GTAO implementation.

## World text

`text` in [Assets.cs](Assets.cs) cooks a Windows DirectWrite label, samples its Data texture's alpha in a premultiplied material, and puts that material on a 3D quad.

## Bloom

`bloom` in [Effects.cs](Effects.cs) feeds HDR emissive geometry into `MultiScaleBloomAuthoring` before tone mapping. Threshold, intensity and the narrow and wide radii are controllable separately.

## Resolution

`resolution` in [Effects.cs](Effects.cs) sets the GPU presentation render extent to 960×540 and output extent to 1920×1080. It exercises Bilinear, EdgeAware, FSR1 and NIS, and captures FSR1. These explicit filters require the GPU presentation path. Check `ForwardRenderer.QueryExtentLimits` for the chosen renderer before selecting dimensions.

## GLSL numerical targets

Inside a Windows Vulkan composition callback, register a data texture, declare its GLSL sampler, and write a retained history target. `ComputeGlslSteps` advances that target four times for each frame without recording the intermediate results to frame history.

```csharp
var density = new Texture3DAsset(1, 1, 2, [new float[] { 0, 0, 0, 1, 1, 0, 0, 1 }]);
var volume = composer.Resources.DataTexture("density", density);
var target = composer.Resources.GlslTarget("accum", 32, 16, previousFrame: "prior");
var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
var glsl = GlslInputs.Pass(shader.Graph);
shader.BindGlslDataTexture(glsl, "density", volume);
glsl.BindResource("prior", shader.NumericHistory("prior", target.PreviousFrame!));
var color = glsl.CompilePass("""
    uniform sampler3D density;
    uniform sampler2D prior;
    void main() {
        float value = texture(density, vec3(vUv, 0.5)).r;
        gl_FragColor = vec4(texture(prior, vUv).r * 0.5 + value, 0.0, 0.0, 1.0);
    }
    """);
composer.ComputeGlslSteps("integrate", target, shader.Build("integrateDensity", color), 4);
```

Use `Texture2DArrayAsset` with `uniform sampler2DArray` for discrete layers. The declarations do not add a general raster MRT or create writable volume images.

```csharp
var buffers = Enumerable.Range(0, 3).Select(index => composer.Resources.GlslTarget($"record{index}", 32, 16)).ToArray();
var mrt = new RenderShaderBuilder(RenderShaderKind.Compute).BuildGlslPassOutputs("records", """
    layout(location=0) out vec4 positionOut;
    layout(location=1) out vec4 velocityOut;
    layout(location=2) out vec4 colorOut;
    void main(){ positionOut=vec4(vUv,0.0,1.0); velocityOut=vec4(0.0); colorOut=vec4(1.0); }
    """);
composer.ComputeOutputs("records", mrt, [new("positionOut", buffers[0]), new("velocityOut", buffers[1]), new("colorOut", buffers[2])]);
```

## GLSL fragment depth

Use `BuildSurface` for an opaque Windows Forward material. The depth assignment redirects only those fragments that execute it; for all others the raster depth is retained. Supply device depth, not linear view distance.

```csharp
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
var graph = shader.Graph;
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
var color = glsl.CompileMaterial("""
    void main(){
        gl_FragColor=vec4(0.0,1.0,0.0,1.0);
        if(vUv.x < 0.5) gl_FragDepth=0.125;
    }
    """);
var binding = composer.Material("frontDepth", shader.BuildSurface("frontDepthMain", GlslOutputs.Material(graph, color)));
```

## Extruded text

Windows の `game-skeleton` の `GameRules.cs` でメッシュを一度作り、`Describe` から配置します。

```csharp
// Imports: System.Numerics, Engine.Assets, Engine.Rendering.
private static readonly ForwardMesh Title = WindowsTextRasterizer.Extrude("title-mesh", "STUDIO",
    new(FontFamily: "Arial", Size: .6f, Depth: .1f, BevelSize: .008f, BevelThickness: .01f));
// In Describe:
var material = new ForwardMaterial("title-material", new(.34f, .55f, .9f, 1), .25f, .28f,
    [255, 255, 255, 255], new string('0', 64), "GameRules.Title");
draw.Mesh("title", Title, material,
    Matrix4x4.CreateTranslation(-1, .7f, 0));
```

画面向きのラベルには [World text](#world-text) の bitmap quad を使えます。
