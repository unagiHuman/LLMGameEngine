# Three.js concepts and the public engine API

Generated from `api-search/threejs-map.json` by `eng/generate-threejs-map.ps1`; edit the JSON source. Examples construct declarations; rendering additionally requires the appropriate scene, pipeline, Cook and host. ShaderGlslCompiler accepts the documented GLSL subset; the expression compiler remains a separate typed-expression entry.

| Three.js | Engine entry | Difference | Example |
| --- | --- | --- | --- |
| **Material** | | | |
| `MeshStandardMaterial.color / roughness / metalness` | `RenderSceneBuilder.CreateOpaqueMaterial` | 色は linear RGBA。metallic と roughness は明示値、既定は 0 と 0.5。 | [C#](#example-1) |
| `MeshPhysicalMaterial` | `RenderSceneBuilder.CreateOpaqueMaterial` | 金属度・粗さのみ。拡張材質は未対応。 | [C#](#example-2) |
| `MeshStandardMaterial.emissive` | `ShaderMaterialSurface.Emission / ShaderGraphBuilder.BuildSurface` | 発光を線形 RGB の型付き surface 入力として宣言する。 | [C#](#example-3) |
| `MeshStandardMaterial.map` | `RenderSceneBuilder.CreateTexture / SetMaterialTexture` | base texture は sRGB と所有 handle を明示する。 | [C#](#example-4) |
| `MeshStandardMaterial.normalMap` | `MaterialNormalMapping.Decode / ToWorld` | Data texture を world normal に変換。接線 Y は正。 | [C#](#example-5) |
| `transparent / opacity` | `RenderSceneBuilder.AddTransparentMaterial / GlslOutputs.TranslucentMaterial` | straight alpha は明示。GLSL の straight RGBA を作者順で Forward premultiplied 合成。ソート・depth 書込みなし。 | [C#](#example-6) |
| `side` | `RenderSceneBuilder` | glTF の side 情報は保持。描画側の材質別切替は未対応。 | [C#](#example-7) |
| `MeshBasicMaterial` | `ShaderMaterialSurface.Emission / ShaderGraphBuilder.BuildSurface` | 反射ゼロの base と線形 emission で unlit を近似。 | [C#](#example-8) |
| **Light and shadow** | | | |
| `DirectionalLight` | `RenderLight.Directional` | 方向は光に向かう方向、色は linear、強度は radiance。 | [C#](#example-9) |
| `AmbientLight / HemisphereLight` | `ForwardCamera.Ambient` | scalar ambient の近似。空・地面の二色は未対応。 | [C#](#example-10) |
| `PointLight` | `RenderLight.Point` | 線形色、radiant intensity、明示 range。対応は pipeline による。 | [C#](#example-11) |
| `SpotLight` | `RenderLight.Spot` | 方向と内外角（radians）。対応は pipeline による。 | [C#](#example-12) |
| `castShadow / receiveShadow` | `RenderSceneBuilder.SetCastShadow` | caster は instance 単位。receiveShadow の同名 per-object switch は無い。 | [C#](#example-13) |
| `shadow.mapSize` | `RenderDirectionalShadow.Size` | 方向光 shadow は正方形 size。光と projection の方向を一致させる。 | [C#](#example-14) |
| **Camera** | | | |
| `PerspectiveCamera.fov / near / far / aspect / lookAt` | `ForwardCamera.Create / ViewProjection` | Create で lookAt。ViewProjection に fov（rad）等を指定し Vulkan 用に Y 反転。 | [C#](#example-15) |
| `OrbitControls` | `CameraRigController / CameraRigMode.Orbit` | rig と input binding が操作と既定値を決める。 | [C#](#example-16) |
| **Geometry and mesh** | | | |
| `BoxGeometry` | `PrimitiveFactory.Box` | 幅・高さ・奥行きは full size、固定小数点。 | [C#](#example-17) |
| `SphereGeometry` | `PrimitiveFactory.Sphere` | 半径は固定小数点、segments=32 / rings=16 が既定。 | [C#](#example-18) |
| `PlaneGeometry` | `PrimitiveFactory.Plane` | 幅と奥行き、固定小数点。 | [C#](#example-19) |
| `BufferGeometry.attribute` | `ForwardMesh.Vertices / Indices / ForwardVertex.Position / Normal / Uv` | 頂点は Position・Normal・Uv 固定、index は uint。 | [C#](#example-20) |
| `InstancedMesh` | `RenderSceneBuilder.CreateInstance` | instance の geometry と material を共有し objectId を各々指定する。 | [C#](#example-21) |
| **Post-processing** | | | |
| `EffectComposer / RenderPass / ShaderPass / WebGLRenderTarget / ping-pong` | `ShaderGlslCompiler.CompilePost / GlslOutputs.Color / ShaderGlslCompiler.CompilePass` | mainImage→Color、SceneLinear 既定、符号化済み DisplaySrgb。FinalOutput/PerNode。HalfFloatType→RGBA32F、mip は別途 bake。1 frame 1 回、時間差は uniform。gl_FragCoord は pass 左上・post 左下。 | [C#](#example-22) |
| `UnrealBloomPass` | `RenderPipelineSettings.Bloom` | 既定は Bloom=false、threshold=1、intensity=0.2。 | [C#](#example-23) |
| `OutputPass` | `RenderAuthoringComposer.SetToneMap` | 線形色は tone と sRGB、None は clamp と sRGB。DisplaySrgb はそのまま。 | [C#](#example-24) |
| **Tone and color** | | | |
| `toneMapping ACES / Reinhard / NoToneMapping` | `ToneMapOperator` | 既定は Reinhard。None は線形色を clamp して sRGB に符号化。転送曲線は独立。 | [C#](#example-25) |
| `toneMappingExposure` | `RenderPipelineSettings.Exposure` | 既定 1。SetToneMap の露出は別指定。None も露出後に clamp。 | [C#](#example-26) |
| `outputColorSpace / SRGBColorSpace` | `ColorOutputEncoding / ToneMapOperator.None` | SceneLinear は tone と sRGB。符号化済みの最終 Color は DisplaySrgb。LinearToSrgb は出力契約を維持。 | [C#](#example-27) |
| **Shader** | | | |
| `ShaderMaterial / RawShaderMaterial vertexShader / uniform / varying` | `ShaderGlslCompiler.CompileVertex / ShaderGraphBuilder.BuildVertex / ShaderGlslCompiler.CompileMaterial` | Forward opaque。CompileMaterial で smooth varying をリンク。transformed または gl_Position = projectionMatrix * modelViewMatrix * vec4(<vec3>, 1.0);。displacementBound はローカル変位上限。 | [C#](#example-28) |
| `onBeforeCompile` | `ShaderExpressionCompiler` | 候補 graph を構築し、失敗時は旧版を保持。文字列 hook は未対応。 | [C#](#example-29) |
| `clock.getElapsedTime()` | `ShaderGraphBuilder.Uniform` | 経過秒をゲームから明示供給する。型付き uniform 宣言だけでは値は更新されない。 | [C#](#example-30) |
| `renderer size` | `RenderPipelineSettings.OutputWidth / OutputHeight` | render 解像度と output 解像度は別々。既定は各 256。 | [C#](#example-31) |
| **Time and loop** | | | |
| `requestAnimationFrame / renderer.setAnimationLoop / Clock` | `GameHost.Advance / Tick` | 初期化済み host が時刻・入力・fixed step を管理。 | [C#](#example-32) |
| **Background and fog** | | | |
| `scene.background / Sky` | `AtmosphereSkyAuthoring.Build` | 大気 pass を構成 callback で接続。実行例 examples/outdoor-sky-fog。 | [C#](#example-33) |
| `Fog / FogExp2` | `VolumeFogAuthoring.Build` | volume medium と距離を指定。実行例 examples/outdoor-sky-fog。 | [C#](#example-34) |
| **Water** | | | |
| `Water / Water2` | `WaterSurfaceAuthoring` | 反射水面は [coastal-water](../examples/coastal-water/README.md)、水際は [coastal-shoreline](../examples/coastal-shoreline/README.md)。 | [C#](#example-35) |
| `depthTexture / transmission` | `ShaderGlslCompiler.CompileTranslucentMaterial / GlslOutputs.TranslucentMaterial` | opaqueColor・opaqueViewDepth は不透明物のみ。vScreenUv は画素 UV、vViewDepth は線形深度。UV のずれで手前の物を拾う。[水面の例](../examples/glsl-translucent-water/README.md)。 | [C#](#example-36) |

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
var scene = new RenderSceneBuilder();
scene.CreateOpaqueMaterial("material", new(.4f, .2f, .1f, 1), metallic: .2f, roughness: .5f);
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
var g = new ShaderGraphBuilder();
var map = g.Texture2D("normalMap", ShaderSemantic.None);
var n = g.Sample(map, g.Input<ShaderFloat2>("uv"), g.Constant(0f));
var world = MaterialNormalMapping.ToWorld(g, MaterialNormalMapping.Decode(g, n, g.Constant(1f)));
```

## Example 6

`transparent / opacity`

```csharp
using Engine.Rendering;
var scene = new RenderSceneBuilder();
scene.AddTransparentMaterial("glass", new(.4f, .6f, .8f, .5f));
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
var camera = ForwardCamera.Create(eye, target, new(-4, 8, 6), target);
var p = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9f, .1f, 100f);
p.M22 = -p.M22;
camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * p };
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
var mesh = ForwardGeometry.Cube();
var v = mesh.Vertices[0];
var (position, normal, uv) = (v.Position, v.Normal, v.Uv);
var indices = mesh.Indices;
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
using System.Numerics;
var g = new ShaderGraphBuilder();
var rgba = GlslInputs.Post(g, g.Constant(0f), g.Constant(new Vector2(1920,1080)))
    .CompilePost("uniform vec3 iResolution; void mainImage(out vec4 c,in vec2 p){c=vec4(p/iResolution.xy,0.5,1.0);}");
var program = g.Build("glslColor", GlslOutputs.Color(g, rgba, ColorOutputEncoding.DisplaySrgb));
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
var graph = new ShaderGraphBuilder();
var rgba = graph.Constant(new Vector4(0.5f, 0.5f, 0.5f, 1f), ShaderSemantic.LinearColor);
var program = graph.Build("display", rgba, ColorOutputEncoding.DisplaySrgb);
```

## Example 28

`ShaderMaterial / RawShaderMaterial vertexShader / uniform / varying`

```csharp
using Engine.Rendering;
var v = new ShaderGraphBuilder();
var vertex = v.BuildVertex(GlslInputs.Vertex(v, v.Constant(0f)).CompileVertex("varying float h; void main(){h=position.y; transformed=position;}", 0));
var f = new ShaderGraphBuilder();
var rgba = GlslInputs.Material(f, f.Constant(0f)).CompileMaterial("varying float h; void main(){gl_FragColor=vec4(clamp(h,0.0,1.0),0.4,0.3,1.0);}", "water.frag.glsl", vertex);
var fragment = f.BuildSurface("glslMaterial", GlslOutputs.Material(f, rgba));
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
var advance = (GameHost host, long timestamp, InputActionSnapshot input) =>
{
    host.Advance(timestamp, input);
    return host.Tick;
};
```

## Example 33

`scene.background / Sky`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var sky = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderColor input, AtmosphereSky a) =>
    AtmosphereSkyAuthoring.Build(c, v, input, "sky", a).Output;
```

## Example 34

`Fog / FogExp2`

```csharp
using Engine.Rendering.Vulkan;
var fog = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderColor input) =>
    VolumeFogAuthoring.Build(c, v, input, "fog", new VolumeFogOptions { Steps = 8, MaxDistance = 32f, Extinction = .012f }).Output;
```

## Example 35

`Water / Water2`

```csharp
using Engine.Rendering.Vulkan;
var water = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderDeferredLayerOutputs donor) =>
    WaterSurfaceAuthoring.Build(c, v, donor, "water").Color;
```

## Example 36

`depthTexture / transmission`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var rgba = GlslInputs.Material(g, g.Constant(0f)).CompileTranslucentMaterial(
    "uniform sampler2D opaqueColor; void main(){gl_FragColor=vec4(texture2D(opaqueColor,vScreenUv).rgb,0.5);}");
_ = g.BuildSurface("glass", GlslOutputs.TranslucentMaterial(g, rgba));
```

