# Three.js concepts and the public engine API

Generated from `api-search/threejs-map.json` by `eng/generate-threejs-map.ps1`; edit the JSON source. Examples construct declarations; rendering additionally requires the appropriate scene, pipeline, Cook and host. ShaderGlslCompiler accepts the documented GLSL subset; the expression compiler remains a separate typed-expression entry.

| Three.js | Engine entry | Difference | Example |
| --- | --- | --- | --- |
| **Material** | | | |
| `MeshStandardMaterial.color / roughness / metalness` | `RenderSceneBuilder.CreateOpaqueMaterial` | linear RGBA。metallic/roughness 既定 0/.5。 | [C#](#example-1) |
| `MeshPhysicalMaterial` | `RenderSceneBuilder.CreateOpaqueMaterial` | 金属度・粗さのみ。拡張材質は未対応。 | [C#](#example-2) |
| `MeshStandardMaterial.emissive` | `ShaderMaterialSurface.Emission / ShaderGraphBuilder.BuildSurface` | surface.Emission に linear RGB。 | [C#](#example-3) |
| `MeshStandardMaterial.map` | `RenderSceneBuilder.CreateTexture / SetMaterialTexture` | base texture は sRGB と所有 handle を明示する。 | [C#](#example-4) |
| `MeshStandardMaterial.normalMap` | `MaterialNormalMapping.Decode / ToWorld` | Data texture を world normal に変換。接線 Y は正。 | [C#](#example-5) |
| `transparent / opacity` | `RenderSceneBuilder.AddTransparentMaterial / GlslOutputs.TranslucentMaterial` | GLSL は straight RGBA→premultiplied、作者順。深度書込なし。 | [C#](#example-6) |
| `side` | `RenderSceneBuilder` | glTF の side 情報は保持。描画側の材質別切替は未対応。 | [C#](#example-7) |
| `MeshBasicMaterial` | `ShaderMaterialSurface.Emission / ShaderGraphBuilder.BuildSurface` | 反射ゼロの base と線形 emission で unlit を近似。 | [C#](#example-8) |
| **Light and shadow** | | | |
| `DirectionalLight` | `RenderLight.Directional` | 方向は光に向かう方向、色は linear、強度は radiance。 | [C#](#example-9) |
| `AmbientLight / HemisphereLight` | `ForwardCamera.Ambient` | scalar ambient の近似。空・地面の二色は未対応。 | [C#](#example-10) |
| `PointLight` | `RenderLight.Point` | 線形色、radiant intensity、明示 range。対応は pipeline による。 | [C#](#example-11) |
| `SpotLight` | `RenderLight.Spot` | 方向と内外角（radians）。対応は pipeline による。 | [C#](#example-12) |
| `castShadow / receiveShadow` | `RenderSceneBuilder.SetCastShadow` | instance の cast を指定。receiveShadow 切替なし。 | [C#](#example-13) |
| `shadow.mapSize` | `RenderDirectionalShadow.Size` | 方向光 shadow は正方形 size。光と projection の方向を一致させる。 | [C#](#example-14) |
| **Camera** | | | |
| `PerspectiveCamera.fov / near / far / aspect / lookAt` | `ForwardCamera.Create / ViewProjection` | fov は rad。Vulkan 用に M22 を反転。 | [C#](#example-15) |
| `OrbitControls` | `CameraRigController / CameraRigMode.Orbit` | rig と input binding が操作と既定値を決める。 | [C#](#example-16) |
| **Geometry and mesh** | | | |
| `BoxGeometry` | `PrimitiveFactory.Box` | 幅・高さ・奥行きは full size、固定小数点。 | [C#](#example-17) |
| `SphereGeometry` | `PrimitiveFactory.Sphere` | 半径は固定小数点、segments=32 / rings=16 が既定。 | [C#](#example-18) |
| `PlaneGeometry` | `PrimitiveFactory.Plane` | 幅と奥行き、固定小数点。 | [C#](#example-19) |
| `BufferGeometry.attribute` | `ForwardMesh.Vertices / Indices / ForwardVertex.Position / Normal / Uv` | 頂点は Position・Normal・Uv 固定、index は uint。65,536 頂点超は skeleton の ISkeletonRenderBudget で予算を宣言（[例](../examples/skeleton-render-budget/README.md)）。 | [C#](#example-20) |
| `InstancedMesh` | `RenderSceneBuilder.CreateInstance` | geometry・material を共有し objectId を分ける。 | [C#](#example-21) |
| **Post-processing** | | | |
| `EffectComposer / RenderPass / ShaderPass / WebGLRenderTarget / ping-pong` | `ShaderGlslCompiler.CompilePost / GlslOutputs.Color / ShaderGlslCompiler.CompilePass / ColorPipelineBuilder.GlslTarget / HistoryClock / HistoryResetScope` | mainImage→Color（SceneLinear 既定、DisplaySrgb 可）。HalfFloatType は `RenderBufferFormat.Rgba16Float`。generateMipmaps と LinearMipmapLinearFilter は `mipFilter: TextureMipFilter.Linear` と `TextureFilter.Linear` で宣言し、`textureLod` で段を選ぶ。ping-pong は毎 frame 1 回で履歴は LOD 0。uTime・uDt は個別の float uniform と HistoryClock で宣言する。gl_FragCoord は pass 左上・post 左下。[half と mip の例](../examples/glsl-numeric-textures/README.md)。 | [C#](#example-22) |
| `UnrealBloomPass` | `RenderPipelineSettings.Bloom` | 既定は Bloom=false、threshold=1、intensity=0.2。 | [C#](#example-23) |
| `OutputPass` | `RenderAuthoringComposer.SetToneMap` | 線形色は tone→sRGB、None は clamp→sRGB。DisplaySrgb は直通または最終 FXAA。 | [C#](#example-24) |
| **Tone and color** | | | |
| `toneMapping ACES / Reinhard / NoToneMapping` | `ToneMapOperator` | 既定は Reinhard。None は線形色を clamp して sRGB に符号化。転送曲線は独立。 | [C#](#example-25) |
| `toneMappingExposure` | `RenderPipelineSettings.Exposure` | 既定 1。SetToneMap の露出は別指定。None も露出後に clamp。 | [C#](#example-26) |
| `outputColorSpace / SRGBColorSpace` | `ColorOutputEncoding / ToneMapOperator.None` | SceneLinear は tone→sRGB。符号化済み Color は DisplaySrgb。 | [C#](#example-27) |
| **Shader** | | | |
| `ShaderMaterial / RawShaderMaterial vertexShader / uniform / varying` | `ShaderGlslCompiler.CompileVertex / ShaderGraphBuilder.BuildVertex / ShaderGlslCompiler.CompileMaterial` | Forward、smooth varying、displacementBound はローカル変位上限。vertex は DataTexture/target を読み、mip 宣言で明示 LOD が使える。texelFetch の座標は各段の端へ clamp。Standard は 4 field。 | [C#](#example-28) |
| `multiple ShaderMaterial programs` | `AuthorShaderComposition.BuildNamedMaterialLibrary / RenderSceneBuilder.BuildFrameInAuthorOrder` | Skeleton の ISkeletonMaterialPrograms で宣言。program id と material Id を対応させ、SetMaterialShaderValue の値は program 内で共有。半透明 instance は作者が遠い順に追加。[例](../examples/glsl-targets-coast/README.md)。 | [C#](#example-29) |
| `onBeforeCompile` | `ShaderExpressionCompiler` | 候補 graph を構築し、失敗時は旧版を保持。文字列 hook は未対応。 | [C#](#example-30) |
| `clock.getElapsedTime()` | `ShaderGraphBuilder.Uniform` | 経過秒はゲームから uniform へ。 | [C#](#example-31) |
| `renderer size` | `RenderPipelineSettings.OutputWidth / OutputHeight` | render 解像度と output 解像度は別々。既定は各 256。 | [C#](#example-32) |
| **Time and loop** | | | |
| `requestAnimationFrame / renderer.setAnimationLoop / Clock` | `GameHost.Advance / Tick` | 初期化済み host が時刻・入力・fixed step を管理。 | [C#](#example-33) |
| **Background and fog** | | | |
| `scene.background / Sky` | `AtmosphereSkyAuthoring.Build` | 大気 pass を構成 callback で接続。実行例 examples/outdoor-sky-fog。 | [C#](#example-34) |
| `Fog / FogExp2` | `VolumeFogAuthoring.Build` | volume medium と距離を指定。実行例 examples/outdoor-sky-fog。 | [C#](#example-35) |
| **Water** | | | |
| `Water / Water2` | `WaterSurfaceAuthoring` | 反射水面は [coastal-water](../examples/coastal-water/README.md)、水際は [coastal-shoreline](../examples/coastal-shoreline/README.md)。 | [C#](#example-36) |
| `depthTexture / transmission` | `ShaderGlslCompiler.CompileTranslucentMaterial / GlslOutputs.TranslucentMaterial` | 不透明色 opaqueColor、線形深度 opaqueViewDepth。vScreenUv は画素 UV、vViewDepth は線形深度。UV ずれは手前も拾う。[例](../examples/glsl-translucent-water/README.md)。 | [C#](#example-37) |
| **Shader** | | | |
| `depthTexture / post-processing` | `GlslInputs.Post / ShaderGlslCompiler.CompilePost` | opaqueViewDepth は任意 UV の不透明線形深度（背景 1000000）。現在画素は vViewDepth・vWorldPosition・vSurfaceValid、視点は cameraPosition。半透明の奥の面を読む。 | [C#](#example-38) |
| `DataTexture` | `ColorPipelineBuilder.DataTexture / ForwardRenderer.ReplaceDataTexture` | RGBA32F が既定。RGBA16F と mip を選べる。mip 付き数値資源の `texture()` は材質フラグメントで暗黙 LOD、頂点・Compute・Post では警告付き LOD 0。後者は `textureLod` で段を選ぶ。Describe の SetDataTexture または ReplaceDataTexture で全段を更新する。[half と mip の例](../examples/glsl-numeric-textures/README.md)。 | [C#](#example-39) |
| **Renderer** | | | |
| `antialias` | `RenderTargetProfile.WindowsForwardFxaa / AuthorShaderComposition.BuildPlan` | Windows の game-skeleton は fxaa-v1 が既定。通常は GameShell.EnableFxaa、作者 GLSL は PostModule の ISkeletonAntialiasing.EnableFxaa を false にすると無効。直接組む場合は BuildPlan の enableFxaa を指定。MSAA は未対応。 | [C#](#example-40) |
| **Shader** | | | |
| `GLSL noise (snoise / fbm)` | `ShaderGlslCompiler.CompileMaterial` | 固定 GLSL ライブラリに 2D/3D simplex、fbm、value、gradient、Worley F1/F2 がある。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-41) |
| `Texture tiling / repetition` | `ShaderGlslCompiler.CompileMaterial` | textureNoTile は、repeat のテクスチャ 1 枚から回転・移動した 3 サンプルを読み、元の UV の勾配で LOD を統一する。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-42) |
| `dFdx / dFdy / fwidth / textureGrad` | `ShaderGlslCompiler.CompileMaterial` | Windows の opaque と半透明の材質フラグメントで使う。textureGrad の RGBA8 は LOD 0。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-43) |
| `#include <common>` | `ShaderGlslCompiler.CompileMaterial` | 組み込みの固定パスは #include "llmge/noise-v1.glsl"。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-44) |

## Example 1

`MeshStandardMaterial.color / roughness / metalness`

```csharp
using Engine.Rendering;
new RenderSceneBuilder().CreateOpaqueMaterial("mat", new(.4f,.2f,.1f,1), metallic: .2f, roughness: .5f);
```

## Example 2

`MeshPhysicalMaterial`

```csharp
using Engine.Rendering;
new RenderSceneBuilder().CreateOpaqueMaterial("mat", new(.4f,.2f,.1f,1), metallic: .2f, roughness: .5f);
```

## Example 3

`MeshStandardMaterial.emissive`

```csharp
using Engine.Rendering;
using System.Numerics;
var b = new RenderShaderBuilder(RenderShaderKind.Material);
var s = b.MaterialSurface() with { Emission = b.Graph.Constant(new Vector3(.4f,.1f,0), ShaderSemantic.LinearColor) };
var program = b.BuildSurface("emissive", s);
```

## Example 4

`MeshStandardMaterial.map`

```csharp
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var tex = scene.CreateTexture("white", new(1,1,[255,255,255,255],TextureColorSpace.Srgb));
scene.SetMaterialTexture(scene.CreateOpaqueMaterial("mat", System.Numerics.Vector4.One), tex);
```

## Example 5

`MeshStandardMaterial.normalMap`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var map = g.Texture2D("normalMap", ShaderSemantic.None);
var n = g.Sample(map, g.Input<ShaderFloat2>("uv"), g.Constant(0f));
var world = MaterialNormalMapping.ToWorld(g, MaterialNormalMapping.Decode(g, n, g.Constant(1f)));
```

## Example 6

`transparent / opacity`

```csharp
using Engine.Rendering;
new RenderSceneBuilder().AddTransparentMaterial("glass", new(.4f,.6f,.8f,.5f));
```

## Example 7

`side`

```csharp
// per-material side 切替の同等物はありません。
```

## Example 8

`MeshBasicMaterial`

```csharp
using Engine.Rendering;
using System.Numerics;
var g = new ShaderGraphBuilder();
var rgba = g.Constant(new Vector4(.4f,.1f,0,1));
var program = g.BuildSurface("unlit", GlslOutputs.Material(g, rgba));
```

## Example 9

`DirectionalLight`

```csharp
using Engine.Rendering;
using System.Numerics;
var light = RenderLight.Directional("sun", Vector3.UnitY, Vector3.One, 2f, true);
```

## Example 10

`AmbientLight / HemisphereLight`

```csharp
using Engine.Rendering;
var camera = ForwardCamera.Create(new(6,5,9), new(), new(-4,8,6), new()) with { Ambient = .4f };
```

## Example 11

`PointLight`

```csharp
using Engine.Rendering;
using System.Numerics;
var light = RenderLight.Point("lamp", new Vector3(0, 2, 0), Vector3.One, 4f, 10f);
```

## Example 12

`SpotLight`

```csharp
using Engine.Rendering;
using System.Numerics;
var light = RenderLight.Spot("spot", new Vector3(0, 2, 0), -Vector3.UnitY, Vector3.One, 4f, 10f, 0.2f, 0.5f);
```

## Example 13

`castShadow / receiveShadow`

```csharp
using Engine.Rendering;
using System.Numerics;
var s = new RenderSceneBuilder();
var box = s.CreateGeometry(ForwardGeometry.Cube());
var i = s.CreateInstance("box", box, s.CreateOpaqueMaterial("mat", Vector4.One), Matrix4x4.Identity, 1);
s.SetCastShadow(i, false);
```

## Example 14

`shadow.mapSize`

```csharp
using Engine.Rendering;
using System.Numerics;
var camera = ForwardCamera.Create(new(6,5,9), new(), new(5,9,4), new());
var light = RenderLight.Directional("sun", camera.DirectionToLight, Vector3.One, 1f, true);
var shadow = new RenderDirectionalShadow("shadow", "scene", light, camera.LightViewProjection, 1024);
```

## Example 15

`PerspectiveCamera.fov / near / far / aspect / lookAt`

```csharp
using Engine.Rendering;
using System.Numerics;
var eye = new Vector3(6,5,9);
var p = Matrix4x4.CreatePerspectiveFieldOfView(.78f,16f/9,.1f,100f);
p.M22 = -p.M22;
var camera = ForwardCamera.Create(eye,new(),new(-4,8,6),new()) with { ViewProjection = Matrix4x4.CreateLookAt(eye,new(),Vector3.UnitY) * p };
```

## Example 16

`OrbitControls`

```csharp
using Engine.Gameplay.Scene;
var rig = new CameraRigController();
_ = CameraRigMode.Orbit;
```

## Example 17

`BoxGeometry`

```csharp
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
var geometry = PrimitiveFactory.Box("box", Fix64.One, Fix64.One, Fix64.One);
```

## Example 18

`SphereGeometry`

```csharp
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
var geometry = PrimitiveFactory.Sphere("sphere", Fix64.One);
```

## Example 19

`PlaneGeometry`

```csharp
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
var geometry = PrimitiveFactory.Plane("plane", Fix64.One, Fix64.One);
```

## Example 20

`BufferGeometry.attribute`

```csharp
using Engine.Rendering;
var box = ForwardGeometry.Cube();
var (p, n, uv) = (box.Vertices[0].Position, box.Vertices[0].Normal, box.Vertices[0].Uv);
var indices = box.Indices;
```

## Example 21

`InstancedMesh`

```csharp
using Engine.Rendering;
using System.Numerics;
var s = new RenderSceneBuilder();
var g = s.CreateGeometry(ForwardGeometry.Cube());
var m = s.CreateOpaqueMaterial("mat", Vector4.One);
s.CreateInstance("a", g, m, Matrix4x4.Identity, 1);
s.CreateInstance("b", g, m, Matrix4x4.CreateTranslation(2, 0, 0), 2);
```

## Example 22

`EffectComposer / RenderPass / ShaderPass / WebGLRenderTarget / ping-pong`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var targets = new ColorPipelineBuilder();
var foam = targets.GlslTarget("foam", 256, 128, previousFrame: "tPrev");
targets.HistoryResetScope(foam.PreviousFrame!, RenderHistoryResetScope.PreserveAppearance);
var graph = new ShaderGraphBuilder(ShaderCapacity.Standard);
var pass = GlslInputs.Pass(graph);
pass.BindResource("tPrev", graph.StorageBuffer("tPrev"));
pass.Bind("uTime", graph.Uniform<ShaderFloat>("uTime"));
pass.Bind("uDt", graph.Uniform<ShaderFloat>("uDt"));
var state = pass.CompilePass("""
    uniform sampler2D tPrev;
    uniform float uTime;
    uniform float uDt;
    void main() {
        vec4 prev = texture(tPrev, vUv);
        float source = 0.1 * (1.0 + sin(uTime + vUv.x));
        gl_FragColor = vec4(clamp(prev.r + uDt * (source - prev.r), 0.0, 1.0), 0.0, 0.0, 1.0);
    }
    """, "foam.glsl");
var program = graph.Build("foamStep", state);
void AddFoamPass(Func<ShaderProgram, PostShaderPackage> cookPass)
{
    targets.Compute("foam", cookPass(program), foam,
        new Dictionary<string, float[]> { ["uTime"] = [0f], ["uDt"] = [0f] },
        new Dictionary<string, ColorSampleBinding>
        { ["tPrev"] = ColorSampleBinding.NumericHistory(foam.PreviousFrame!, TextureFilter.Nearest) });
    targets.HistoryClock("user-foam", "uTime");
    targets.HistoryClock("user-foam", "uDt");
}
_ = (Action<Func<ShaderProgram, PostShaderPackage>>)AddFoamPass;
// Use the host builder in ConfigureTargets and call AddFoamPass(cookPass).
// In GameRules.Describe, update with finite seconds and a nonnegative step.
// draw.SetShaderValue("foam", "uTime", seconds);
// draw.SetShaderValue("foam", "uDt", deltaSeconds);
```

## Example 23

`UnrealBloomPass`

```csharp
using Engine.Rendering;
var settings = new RenderPipelineSettings(Bloom: true, BloomThreshold: 1f, BloomIntensity: 0.2f);
```

## Example 24

`OutputPass`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var configure = (RenderAuthoringComposer c) => c.SetToneMap(ToneMapOperator.None, 1f);
```

## Example 25

`toneMapping ACES / Reinhard / NoToneMapping`

```csharp
using Engine.Rendering;
var noToneMapping = ToneMapOperator.None;
_ = noToneMapping;
```

## Example 26

`toneMappingExposure`

```csharp
using Engine.Rendering;
var settings = new RenderPipelineSettings(Exposure: 1.2f);
```

## Example 27

`outputColorSpace / SRGBColorSpace`

```csharp
using Engine.Rendering;
using System.Numerics;
var g = new ShaderGraphBuilder();
var program = g.Build("display", g.Constant(new Vector4(.5f,.5f,.5f,1), ShaderSemantic.LinearColor), ColorOutputEncoding.DisplaySrgb);
```

## Example 28

`ShaderMaterial / RawShaderMaterial vertexShader / uniform / varying`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var v = GlslInputs.Vertex(g, g.Constant(0f));
v.BindResource("waves", g.StorageBuffer("waves"));
var vertex = g.BuildVertex(v.CompileVertex("uniform sampler2D waves; void main(){transformed=position+vec3(0.0,texelFetch(waves,ivec2(0),0).r,0.0);}", .5f));
```

## Example 29

`multiple ShaderMaterial programs`

```csharp
using Engine.Rendering.Vulkan;
var build = (MaterialShaderPackage sand, MaterialShaderPackage water, ColorPipelinePlan plan) =>
    AuthorShaderComposition.BuildNamedMaterialLibrary([new("sand", sand), new("water", water)], plan);
_ = build;
```

## Example 30

`onBeforeCompile`

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var expressions = new ShaderExpressionCompiler(graph);
var value = expressions.Compile<ShaderFloat>("1.0 + 0.5");
```

## Example 31

`clock.getElapsedTime()`

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var time = graph.Uniform<ShaderFloat>("time");
```

## Example 32

`renderer size`

```csharp
using Engine.Rendering;
var settings = new RenderPipelineSettings();
int width = settings.OutputWidth, height = settings.OutputHeight;
```

## Example 33

`requestAnimationFrame / renderer.setAnimationLoop / Clock`

```csharp
using Engine.Gameplay;
var advance = (GameHost host, long t, InputActionSnapshot i) => { host.Advance(t,i); return host.Tick; };
```

## Example 34

`scene.background / Sky`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var sky = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderColor input, AtmosphereSky a) =>
    AtmosphereSkyAuthoring.Build(c, v, input, "sky", a).Output;
```

## Example 35

`Fog / FogExp2`

```csharp
using Engine.Rendering.Vulkan;
var fog = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderColor input) =>
    VolumeFogAuthoring.Build(c, v, input, "fog", new VolumeFogOptions { Steps = 8, MaxDistance = 32f, Extinction = .012f }).Output;
```

## Example 36

`Water / Water2`

```csharp
using Engine.Rendering.Vulkan;
var water = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderDeferredLayerOutputs donor) =>
    WaterSurfaceAuthoring.Build(c, v, donor, "water").Color;
```

## Example 37

`depthTexture / transmission`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var rgba = GlslInputs.Material(g, g.Constant(0f)).CompileTranslucentMaterial(
    "uniform sampler2D opaqueColor; void main(){gl_FragColor=vec4(texture2D(opaqueColor,vScreenUv).rgb,0.5);}");
_ = g.BuildSurface("glass", GlslOutputs.TranslucentMaterial(g, rgba));
```

## Example 38

`depthTexture / post-processing`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
_ = GlslInputs.Post(g).CompilePost("void mainImage(out vec4 c,in vec2 p){c=vec4(vSurfaceValid ? vViewDepth/20.0 : 0.0);}");
```

## Example 39

`DataTexture`

```csharp
using Engine.Rendering.Vulkan;
var b = new ColorPipelineBuilder();
var waves = b.DataTexture("waves", 1, 1, [0f, .5f, 1f, 0f]);
```

## Example 40

`antialias`

```csharp
using Engine.Rendering.Vulkan;
_ = RenderTargetProfile.WindowsForwardFxaa;
var withoutFxaa = (PostShaderPackage post) => AuthorShaderComposition.BuildPlan(post, null, null, null, enableFxaa: false);
_ = withoutFxaa;
```

## Example 41

`GLSL noise (snoise / fbm)`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileMaterial("""
#include "llmge/noise-v1.glsl"
void main() { gl_FragColor = vec4(vec3(0.5 + 0.5*fbm6(vUv*16.0)), 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

## Example 42

`Texture tiling / repetition`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
glsl.BindResource("detail", g.StorageBuffer("detail", TextureMipFilter.Linear));
var rgba = glsl.CompileMaterial("""
#include "llmge/noise-v1.glsl"
uniform sampler2D detail;
void main() { gl_FragColor = vec4(textureNoTile(detail, vUv*16.0).rgb, 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

## Example 43

`dFdx / dFdy / fwidth / textureGrad`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileMaterial("""
void main() { gl_FragColor = vec4(vec3(fwidth(vUv.x)), 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

## Example 44

`#include <common>`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileMaterial("""
#include "llmge/noise-v1.glsl"
void main() { gl_FragColor = vec4(vec3(hash12(floor(vUv*16.0))), 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

