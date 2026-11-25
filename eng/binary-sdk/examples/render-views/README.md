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
