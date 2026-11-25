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
