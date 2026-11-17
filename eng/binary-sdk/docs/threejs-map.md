# Three.js concepts and the public engine API

Generated from `api-search/threejs-map.json` by `eng/generate-threejs-map.ps1`; edit the JSON source. Examples construct declarations; rendering additionally requires the appropriate scene, pipeline, Cook and host. ShaderGlslCompiler accepts the documented GLSL subset; the expression compiler remains a separate typed-expression entry.

| Three.js | Engine entry | Difference | Example |
| --- | --- | --- | --- |
| **Material** | | | |
| `MeshStandardMaterial.color / roughness / metalness` | `RenderSceneBuilder.CreateOpaqueMaterial` | 色は linear RGBA。metallic と roughness は明示値、既定は 0 と 0.5。 | [C#](#example-1) |
| `MeshPhysicalMaterial` | `RenderSceneBuilder.CreateOpaqueMaterial` | 完全な同等物は無い。基本の金属度・粗さを使う代替で、拡張物理材質の全機能ではない。 | [C#](#example-2) |
| `MeshStandardMaterial.emissive` | `ShaderMaterialSurface.Emission / ShaderGraphBuilder.BuildSurface` | 発光を線形 RGB の型付き surface 入力として宣言する。 | [C#](#example-3) |
| `MeshStandardMaterial.map` | `RenderSceneBuilder.CreateTexture / SetMaterialTexture` | base texture は sRGB と所有 handle を明示する。 | [C#](#example-4) |
| `MeshStandardMaterial.normalMap` | `MaterialNormalMapping.Decode / ToWorld` | Data 色空間の texture を型付き graph で sample し、接線空間から world normal に変換する。正の tangent Y を使用。 | [C#](#example-5) |
| `transparent / opacity` | `RenderSceneBuilder.AddTransparentMaterial` | straight alpha の明示経路。opaque と自動で切り替わらない。 | [C#](#example-6) |
| `side` | `RenderSceneBuilder` | 描画側の同名 per-material side 切替は今は無い。glTF の情報だけを実描画の対応とみなさない。 | [C#](#example-7) |
| `MeshBasicMaterial` | `ShaderMaterialSurface.Emission / ShaderGraphBuilder.BuildSurface` | 同名の汎用 unlit material は無い。反射しない base と線形 emission による近似を明示する。 | [C#](#example-8) |
| **Light and shadow** | | | |
| `DirectionalLight` | `RenderLight.Directional` | 方向は光に向かう方向、色は linear、強度は radiance。 | [C#](#example-9) |
| `AmbientLight / HemisphereLight` | `ForwardCamera.Ambient` | scalar ambient は近似であり、空・地面の二色 HemisphereLight 相当は無い。 | [C#](#example-10) |
| `PointLight` | `RenderLight.Point` | linear 色、radiant intensity と明示 range。対象 pipeline の対応を確認する。 | [C#](#example-11) |
| `SpotLight` | `RenderLight.Spot` | 発光方向と内外角を radians で明示する。対象 pipeline の対応を確認する。 | [C#](#example-12) |
| `castShadow / receiveShadow` | `RenderSceneBuilder.SetCastShadow` | caster は instance 単位。receiveShadow の同名 per-object switch は無い。 | [C#](#example-13) |
| `shadow.mapSize` | `RenderDirectionalShadow.Size` | 方向光 shadow は正方形 size。光と projection の方向を一致させる。 | [C#](#example-14) |
| **Camera** | | | |
| `PerspectiveCamera.fov / near / far / aspect / lookAt` | `ForwardCamera.Create / ViewProjection` | Create の eye と target は lookAt の代替。独立プロパティは無く ViewProjection に投影を指定する。fov は radians、Vulkan 向け Y を反転する。 | [C#](#example-15) |
| `OrbitControls` | `CameraRigController / CameraRigMode.Orbit` | 同じ操作・既定値の保証は無い。rig と input binding の明示構成を使う。 | [C#](#example-16) |
| **Geometry and mesh** | | | |
| `BoxGeometry` | `PrimitiveFactory.Box` | 幅・高さ・奥行きは full size、固定小数点。 | [C#](#example-17) |
| `SphereGeometry` | `PrimitiveFactory.Sphere` | 半径は固定小数点、segments=32 / rings=16 が既定。 | [C#](#example-18) |
| `PlaneGeometry` | `PrimitiveFactory.Plane` | 幅と奥行き、固定小数点。 | [C#](#example-19) |
| `BufferGeometry.attribute` | `ForwardMesh.Vertices / Indices / ForwardVertex.Position / Normal / Uv` | 頂点は Position・Normal・Uv の固定形式、index は uint。任意の attribute 宣言と同じではない。 | [C#](#example-20) |
| `InstancedMesh` | `RenderSceneBuilder.CreateInstance` | instance の geometry と material を共有し objectId を各々指定する。 | [C#](#example-21) |
| **Post-processing** | | | |
| `EffectComposer / RenderPass / ShaderPass` | `ShaderGlslCompiler.CompilePost / GlslOutputs.Color` | mainImage の GLSL subset を Color Graph へ変換する。表示符号化済み色は DisplaySrgb を宣言して最後に出す。SceneLinear が既定。遅い shader は new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput) を選べる。RenderShaderBuilder では new RenderShaderBuilder(kind, capacity, ShaderNumericChecks.FinalOutput) を使う。途中の非有限値は検出しないため、NaN の調査では PerNode に戻す。 | [C#](#example-22) |
| `UnrealBloomPass` | `RenderPipelineSettings.Bloom` | 同じ実装では無い。既定は Bloom=false、threshold=1、intensity=0.2。 | [C#](#example-23) |
| `OutputPass` | `RenderAuthoringComposer.SetToneMap` | 線形色に tone と sRGB を適用する。None は clamp 後に sRGB に符号化する。DisplaySrgb 出力では追加しない。 | [C#](#example-24) |
| **Tone and color** | | | |
| `toneMapping ACES / Reinhard / NoToneMapping` | `ToneMapOperator` | None は線形色を clamp して sRGB へ符号化する。既定は Reinhard。Three.js の他の曲線との画素一致は保証しない。 | [C#](#example-25) |
| `toneMappingExposure` | `RenderPipelineSettings.Exposure` | 既定 1。SetToneMap で明示した露出はこの設定とは別。None も指定された露出を適用してから clamp する。 | [C#](#example-26) |
| `outputColorSpace / SRGBColorSpace` | `ColorOutputEncoding / ToneMapOperator.None` | SceneLinear は tone と sRGB 符号化を通る。既に表示符号化済みなら DisplaySrgb を最後の Color に宣言する。LinearToSrgb 単体は出力契約を変更しない。 | [C#](#example-27) |
| **Shader** | | | |
| `ShaderMaterial / RawShaderMaterial uniform / varying` | `ShaderGlslCompiler.CompileMaterial / GlslOutputs.Material` | GLSL subset を typed Graph に変換する。入力は明示 binding、Surface は opaque のみで Emission を使う。 | [C#](#example-28) |
| `onBeforeCompile` | `ShaderExpressionCompiler` | ソース文字列を横取りする同等 hook は無い。候補 graph を構築し、失敗時は旧候補を保持する。 | [C#](#example-29) |
| `clock.getElapsedTime()` | `ShaderGraphBuilder.Uniform` | 経過秒をゲームから明示供給する。型付き uniform 宣言だけでは値は更新されない。 | [C#](#example-30) |
| `renderer size` | `RenderPipelineSettings.OutputWidth / OutputHeight` | render 解像度と output 解像度は別々。既定は各 256。 | [C#](#example-31) |
| **Time and loop** | | | |
| `requestAnimationFrame / renderer.setAnimationLoop / Clock` | `GameHost.Advance / Tick` | ブラウザー callback の同等物は無い。host が時刻と入力を渡し fixed step を管理する。呼出しには初期化済み host が必要。 | [C#](#example-32) |
| **Background and fog** | | | |
| `scene.background / Sky` | `AtmosphereSkyAuthoring.Build` | 同名の背景設定ではない。大気 pass を構成 callback で入出力に接続する。完全な実行例は examples/outdoor-sky-fog。 | [C#](#example-33) |
| `Fog / FogExp2` | `VolumeFogAuthoring.Build` | 同一の線形 fog / FogExp2 の式ではない。volume medium と距離を明示する。完全な例は examples/outdoor-sky-fog。 | [C#](#example-34) |
| **Water** | | | |
| `Water / Water2` | `WaterSurfaceAuthoring` | Three.js の addon Water は反射を持つ水面。対応する構成は WaterSurfaceAuthoring と [coastal-water](../examples/coastal-water/README.md)、水際は [coastal-shoreline](../examples/coastal-shoreline/README.md)。同じ見た目の drop-in ではない。 | [C#](#example-35) |

## Example 1

`MeshStandardMaterial.color / roughness / metalness`

```csharp
using Engine.Rendering;
using System.Numerics;
var scene = new RenderSceneBuilder();
var material = scene.CreateOpaqueMaterial("material", new Vector4(0.4f, 0.2f, 0.1f, 1), metallic: 0.2f, roughness: 0.5f);
```

## Example 2

`MeshPhysicalMaterial`

```csharp
using Engine.Rendering;
using System.Numerics;
var scene = new RenderSceneBuilder();
var material = scene.CreateOpaqueMaterial("material", new Vector4(0.4f, 0.2f, 0.1f, 1), metallic: 0.2f, roughness: 0.5f);
```

## Example 3

`MeshStandardMaterial.emissive`

```csharp
using Engine.Rendering;
using System.Numerics;
var graph = new ShaderGraphBuilder();
var surface = new ShaderMaterialSurface(graph.Constant(Vector4.One, ShaderSemantic.LinearColor), graph.Constant(0f), graph.Constant(0.5f), graph.Constant(new Vector3(0.4f, 0.1f, 0f), ShaderSemantic.LinearColor), graph.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
var program = graph.BuildSurface("surface", surface);
```

## Example 4

`MeshStandardMaterial.map`

```csharp
using Engine.Rendering;
using System.Numerics;
var scene = new RenderSceneBuilder();
var texture = scene.CreateTexture("white", new Texture2DAsset(1, 1, new byte[] { 255, 255, 255, 255 }, TextureColorSpace.Srgb));
var material = scene.CreateOpaqueMaterial("material", Vector4.One);
scene.SetMaterialTexture(material, texture);
```

## Example 5

`MeshStandardMaterial.normalMap`

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var texture = graph.Texture2D("normalMap", ShaderSemantic.None);
var uv = graph.Input<ShaderFloat2>("uv");
var sample = graph.Sample(texture, uv, graph.Constant(0f));
var normal = MaterialNormalMapping.ToWorld(graph, MaterialNormalMapping.Decode(graph, sample, graph.Constant(1f)));
```

## Example 6

`transparent / opacity`

```csharp
using Engine.Rendering;
using System.Numerics;
var scene = new RenderSceneBuilder();
scene.AddTransparentMaterial("glass", new Vector4(0.4f, 0.6f, 0.8f, 0.5f));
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
var graph = new ShaderGraphBuilder();
var surface = new ShaderMaterialSurface(graph.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor), graph.Constant(0f), graph.Constant(0.5f), graph.Constant(new Vector3(0.4f, 0.1f, 0f), ShaderSemantic.LinearColor), graph.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
var program = graph.BuildSurface("surface", surface);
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
using System.Numerics;
var camera = ForwardCamera.Create(new Vector3(6, 5, 9), Vector3.Zero, new Vector3(-4, 8, 6), Vector3.Zero);
camera = camera with { Ambient = 0.4f };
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
var g = s.CreateGeometry(ForwardGeometry.Cube());
var m = s.CreateOpaqueMaterial("mat", Vector4.One);
var i = s.CreateInstance("cube", g, m, Matrix4x4.Identity, 1);
s.SetCastShadow(i, false);
```

## Example 14

`shadow.mapSize`

```csharp
using Engine.Rendering;
using System.Numerics;
var camera = ForwardCamera.Create(new Vector3(6, 5, 9), Vector3.Zero, new Vector3(5, 9, 4), Vector3.Zero);
var light = RenderLight.Directional("sun", camera.DirectionToLight, Vector3.One, 1f, true);
var shadow = new RenderDirectionalShadow("shadow", "scene", light, camera.LightViewProjection, 1024);
```

## Example 15

`PerspectiveCamera.fov / near / far / aspect / lookAt`

```csharp
using Engine.Rendering;
using System.Numerics;
var eye = new Vector3(6, 5, 9);
var target = Vector3.Zero;
var camera = ForwardCamera.Create(eye, target, new Vector3(-4, 8, 6), target);
var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9f, 0.1f, 100f);
projection.M22 = -projection.M22;
camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection };
```

## Example 16

`OrbitControls`

```csharp
using Engine.Gameplay.Scene;
var rig = new CameraRigController();
var mode = CameraRigMode.Orbit;
_ = mode;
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
using System.Numerics;
var mesh = ForwardGeometry.Cube();
ForwardVertex vertex = mesh.Vertices[0];
Vector3 position = vertex.Position, normal = vertex.Normal;
Vector2 uv = vertex.Uv;
uint[] indices = mesh.Indices;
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

`EffectComposer / RenderPass / ShaderPass`

```csharp
using System.Numerics;
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.Post(graph, graph.Constant(0f), graph.Constant(new Vector2(1920,1080)));
var rgba = glsl.CompilePost("uniform vec3 iResolution; void mainImage(out vec4 c,in vec2 p){c=vec4(p/iResolution.xy,0.5,1.0);}");
var program = graph.Build("glslColor", GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb));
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
static void ConfigureOutput(RenderAuthoringComposer composer)
{
    composer.SetToneMap(ToneMapOperator.None, 1f);
}
_ = (System.Action<RenderAuthoringComposer>)ConfigureOutput;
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
var graph = new ShaderGraphBuilder();
var rgba = graph.Constant(new Vector4(0.5f, 0.5f, 0.5f, 1f), ShaderSemantic.LinearColor);
var program = graph.Build("display", rgba, ColorOutputEncoding.DisplaySrgb);
```

## Example 28

`ShaderMaterial / RawShaderMaterial uniform / varying`

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
var rgba = glsl.CompileMaterial("void main(){gl_FragColor=vec4(0.5,0.4,0.3,1.0);}");
var program = graph.BuildSurface("glslMaterial", GlslOutputs.Material(graph, rgba));
```

## Example 29

`onBeforeCompile`

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var expressions = new ShaderExpressionCompiler(graph);
var value = expressions.Compile<ShaderFloat>("1.0 + 0.5");
```

## Example 30

`clock.getElapsedTime()`

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var time = graph.Uniform<ShaderFloat>("time");
```

## Example 31

`renderer size`

```csharp
using Engine.Rendering;
var settings = new RenderPipelineSettings();
int width = settings.OutputWidth, height = settings.OutputHeight;
```

## Example 32

`requestAnimationFrame / renderer.setAnimationLoop / Clock`

```csharp
using Engine.Gameplay;
static long Advance(GameHost host, long timestamp, InputActionSnapshot input)
{
    host.Advance(timestamp, input);
    return host.Tick;
}
_ = (System.Func<GameHost, long, InputActionSnapshot, long>)Advance;
```

## Example 33

`scene.background / Sky`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
static RenderColor AddSky(RenderAuthoringComposer composer, IRenderScreenOutputs view, RenderColor color, AtmosphereSky sky)
{
    return AtmosphereSkyAuthoring.Build(composer, view, color, "sky", sky).Output;
}
_ = (System.Func<RenderAuthoringComposer, IRenderScreenOutputs, RenderColor, AtmosphereSky, RenderColor>)AddSky;
```

## Example 34

`Fog / FogExp2`

```csharp
using Engine.Rendering.Vulkan;
static RenderColor AddFog(RenderAuthoringComposer composer, IRenderScreenOutputs view, RenderColor input)
{
    var options = new VolumeFogOptions { Steps = 8, MaxDistance = 32f, Extinction = 0.012f };
    return VolumeFogAuthoring.Build(composer, view, input, "fog", options).Output;
}
_ = (System.Func<RenderAuthoringComposer, IRenderScreenOutputs, RenderColor, RenderColor>)AddFog;
```

## Example 35

`Water / Water2`

```csharp
using Engine.Rendering.Vulkan;
static RenderColor AddWater(RenderAuthoringComposer composer, IRenderScreenOutputs view, RenderDeferredLayerOutputs donor)
{
    return WaterSurfaceAuthoring.Build(composer, view, donor, "water").Color;
}
_ = (System.Func<RenderAuthoringComposer, IRenderScreenOutputs, RenderDeferredLayerOutputs, RenderColor>)AddWater;
```

