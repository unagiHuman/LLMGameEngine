# 別カメラをモニターに映す

Windows の `game-skeleton` で `skeleton-render-profile.txt` に `hdr-forward` を指定します。既存の `Describe(SceneDraw draw)` に次を追加します。

```csharp
var camera = ForwardCamera.Create(new(-2, 3, 4), new(1, 1, 0), new(1, 6, 3), Vector3.Zero);
var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9, .1f, 100);
projection.M22 = -projection.M22;
camera = camera with
{
    ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, new(1, 1, 0), Vector3.UnitY) * projection
};
var monitor = new RenderView2D("monitor", camera, RenderViewExtent.Fixed(512, 288), ExcludeReaders: true);
draw.Views = new RenderViews([monitor], [new("screen", null, monitor.Id)]);
var screen = new ForwardMaterial("screen", Vector4.One, 0, 1, [255, 255, 255, 255],
    new string('a', 64), "monitor.material");
draw.Mesh("monitor", ForwardGeometry.Quad("monitor-panel", 0), screen,
    Matrix4x4.CreateScale(2, 1.125f, 1) * Matrix4x4.CreateTranslation(0, 1.8f, -1), castShadow: false);
draw.Box("subject", new(1.5f, .5f, 0), Vector3.One, new(.8f, .1f, .08f, 1));
```

`ForwardScene.Views` と `RenderSceneFrame.WithViews` でも同じ宣言を渡せます。追加ビューは宣言順、続いて主ビューとその後処理、最後に UI を描きます。色は線形 HDR です。`ExcludeReaders` を指定すると、そのターゲットを読むインスタンスを対象ビューから外します。ターゲット画像の UV 原点は左上です。標準の Quad で上下を合わせるには板の V 座標を反転します。

GLSL 材質は `graph.Texture2D("feed", ShaderSemantic.LinearColor)` に `sampler2D feed` を結び、`new RenderViewMaterialInput("screen", "feed", "monitor")` を追加します。深度では `RetainDepth: true` と `RenderViewPlane.Depth`、サンプラーには `ShaderSemantic.None` を指定します。

後処理では Shader の同じ型の画像スロットを `ColorSampleBinding.RenderViewInput()` で宣言し、`new RenderViewPostInput("pass-id", "feed", "monitor")` を `RenderViews` に渡します。`ForwardRenderer.InspectRenderViews()` にはビュー寸法、色形式、カリング数とネイティブ確保量が出ます。

## 平面の鏡

鏡面のインスタンスに ObjectId を指定し、面上の一点と表側の法線をワールド座標で渡します。次の例では ObjectId 7 の床面を鏡にします。

```csharp
var plane = new RenderPlanarReflection(7, Vector3.Zero, Vector3.UnitY, .001f);
var reflection = RenderPlanarReflector.View("floor-mirror", plane, RenderViewExtent.Fixed(960, 540));
draw.Views = new RenderViews([reflection], [new("mirror-material", "reflectionFeed", reflection.Id)]);
var projection = RenderPlanarReflector.TextureProjection(draw.Camera, plane);
```

GLSL の `reflectionFeed` は線形色の `sampler2D` です。行ベクトル規約の `projection` の第1・2・4列を `vec4 projectX`、`projectY`、`projectW` としてフレームごとに名前付き材質へ渡します。

```glsl
varying vec3 vWorldPosition;
uniform vec4 projectX;
uniform vec4 projectY;
uniform vec4 projectW;
uniform sampler2D reflectionFeed;
void main() {
    vec4 world = vec4(vWorldPosition, 1.0);
    vec2 uv = vec2(dot(projectX, world), dot(projectY, world)) / dot(projectW, world);
    gl_FragColor = vec4(texture(reflectionFeed, uv).rgb, 1.0);
}
```

板の UV で表示する場合は、材質入力のサンプラー名に `null` を指定して標準の色マップへ接続します。2枚以上の鏡で互いを撮影対象から外すには、鏡の ObjectId に専用レイヤーを割り当て、追加ビューのマスクから外します。`InspectRenderViews()` の `SkipReason` は背面で `back-facing`、画面外で `offscreen` です。

次は、骨組みの `Describe(SceneDraw draw)` で標準の色マップへつなぐ例です。投影 UV の GLSL を試すときは、上の名前付き材質に置き換えます。

```csharp
var panel = ForwardGeometry.Quad("mirror-panel", 0);
var material = new ForwardMaterial("mirror-material", Vector4.One, 0, 1,
    [255, 255, 255, 255], new string('a', 64), "mirror.material");
draw.Builder.AddMesh(panel).AddMaterial(material).AddInstance("wall-mirror", panel.Id, material.Id,
    Matrix4x4.CreateScale(3, 2, 1) * Matrix4x4.CreateTranslation(0, 1.3f, -1), 700, castShadow: false);
draw.Box("subject", new(-.5f, .65f, .6f), new(.8f, 1.3f, .8f), new(.9f, .1f, .08f, 1));
var plane = new RenderPlanarReflection(700, new(0, 1.3f, -1), Vector3.UnitZ, .001f);
var mirror = RenderPlanarReflector.View("wall-mirror-view", plane, RenderViewExtent.Fixed(640, 420));
draw.Views = new RenderViews([mirror], [new("mirror-material", null, mirror.Id)]);
```

## GPU cube

`RenderCubeCapture` は面の一辺、撮影中心、近面・遠面、レイヤーを受け取ります。`Update: true` のフレームで6面を撮影します。`Update: false` で、同じ ID・寸法・フィルター設定の直前の撮影を使います。名前付き GLSL に渡すときは `graph.TextureCube("environmentMap")` を `compiler.BindCube` で宣言し、`RenderViews.ForCube(capture, [new("mirror", "environmentMap")])` を設定します。

標準材質の環境光には `ForwardEnvironment.FromScene` を使います。次の `Describe(SceneDraw draw)` では、発光する箱を撮影して球を照らします。球だけを撮影から除外するので、反射は再帰しません。

```csharp
var emitter = new ForwardMaterial("emitter", Vector4.One, 0, .7f,
    [255, 255, 255, 255], new string('a', 64), "emitter.material")
{
    PbrMaps = new() { EmissionColorLinear = new Vector3(1, .18f, .04f), EmissionStrength = 3 },
    EnvironmentIntensity = 0
};
draw.Mesh("source", ForwardGeometry.Cube("emitter-box"), emitter,
    Matrix4x4.CreateScale(.7f) * Matrix4x4.CreateTranslation(2, 1, 0), castShadow: false);
var sphere = ForwardGeometry.Sphere("receiver-ball");
var chrome = new ForwardMaterial("chrome", Vector4.One, 1, .25f,
    [255, 255, 255, 255], new string('b', 64), "chrome.material");
draw.Builder.AddMesh(sphere).AddMaterial(chrome).AddInstance("receiver", sphere.Id, chrome.Id,
    Matrix4x4.CreateTranslation(0, 1, 0), 700, castShadow: false);
var capture = new RenderCubeCapture("reflection", new(0, 1, 0), 64,
    ExcludeObjectId: 700, Prefilter: new RenderCubePrefilter(8, 64));
draw.Views = RenderViews.ForCube(capture);
draw.Environment = ForwardEnvironment.FromScene(capture.Id);
```

`RenderSceneFrame.WithViews(...).WithEnvironment(...)` でも同じ宣言を渡せます。`InspectRenderCube()` が最新の世代・寸法・更新・容量を返し、`ReadRenderCube()` は診断のために指定した mip の6面を読み戻します。毎フレームの環境光には GPU の生成画像を直接使います。

## 複数の viewport

1920×1080 の `hdr-forward` で左右に別カメラを配置する `Describe(SceneDraw draw)` の例です。座標の原点は出力の左上です。`Scissor` は viewport と交差する範囲を描きます。

```csharp
ForwardCamera ViewCamera(Vector3 eye, Vector3 target, float aspect)
{
    var camera = ForwardCamera.Create(eye, target, new(2, 7, 4), Vector3.Zero);
    var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, aspect, .1f, 100);
    projection.M22 = -projection.M22;
    return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection };
}
draw.Box("subject", new(0, .6f, 0), new(1, 1.2f, 1), new(.8f, .23f, .08f, 1));
var left = new RenderOutputView("left", ViewCamera(new(-2, 2, 5), new(0, .6f, 0), 960f / 1080),
    new(0, 0, 960, 1080));
var right = new RenderOutputView("right", ViewCamera(new(4, 2, 5), new(0, .6f, 0), 960f / 1080),
    new(960, 0, 960, 1080), new RenderViewportRect(980, 20, 920, 1040));
draw.Views = RenderViews.ForOutput([left, right]);
```

小窓は、先の viewport に重なる小さい矩形を最後に追加します。`InspectOutputViews()` に viewport と実際の scissor、可視・除外数が出ます。撮影では、重なりの最前面に表示されたカメラの色・深度・ObjectId が得られます。色の後処理は画面共通です。レンダー解像度と出力解像度を一致させ、カメラ座標に依存する後処理と Motion は使いません。UI はすべての viewport の後に合成します。

## Reflections with instance streams

To reflect tinted instances and named GLSL vertex streams, see [Reflected instances](../skeleton-reflected-instances/README.md).
