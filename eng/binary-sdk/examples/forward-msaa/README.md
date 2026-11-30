# Windows Forward の MSAA

Three.js の `antialias: true` に相当する4サンプルを選ぶ場合は、Windows の Vulkan Forward で設定します。既定の game-skeleton は FXAA のままです。

## game-skeleton

組み込み Forward の場合は `GameShell.cs` の宣言を変更してゲームを作り直します。

```csharp
public static RenderMsaaSamples Msaa => RenderMsaaSamples.Four;
```

作者の GLSL を使う場合は `PostModule` に `ISkeletonMultisampling` を実装し、次のプロパティを置きます。

```csharp
public RenderMsaaSamples Msaa => RenderMsaaSamples.Four;
```

MSAA を選ぶと既定の FXAA は外れます。`ISkeletonAntialiasing` でも FXAA を明示的に有効にすると `FORWARD_MSAA_FXAA_CONFLICT` が返ります。

## 作者の描画パイプライン

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var settings = new RenderPipelineSettings { Msaa = RenderMsaaSamples.Four };
var profile = RenderTargetProfile.WindowsForwardFxaa.WithMsaa(RenderMsaaSamples.Four);
```

通常の `ForwardRenderer.CreatePipeline` には `settings`、`RenderAuthoringJob` で組む場合は `profile` を渡します。設定と profile の両方から指定する場合は同じサンプル数を選びます。`Two`、`Four`、`Eight` から選べます。選んだ数をデバイスが扱えない場合は `FORWARD_MSAA_DEVICE_SAMPLE_COUNT`、WebGPU は `TARGET_FORWARD_MSAA` を返します。

HDR 色は線形で平均し、深度・整数 ID・材質の法線と粗さは sample 0 を使います。材質の UV は、輪郭の部分被覆でも三角形の内側で補間します。不透明色や深度を読む材質には不透明パスを解決した値を渡し、透過も選んだサンプル数で描画します。透過の時間フィルター専用のガイドを使う構成は `FORWARD_MSAA_TRANSPARENT_TEMPORAL` を返します。記録には `ForwardRenderer.ForwardAttachmentBytes` と `MultisampleAttachmentBytes` を使えます。

## 主 HDR 色を half float にする

Vulkan Forward の主 HDR 色と MSAA の HDR 色を RGBA16F にできます。組み込み Forward では `GameShell.cs` の `HdrColor` を変更します。

```csharp
public static RenderHdrColorFormat HdrColor => RenderHdrColorFormat.Rgba16Float;
```

作者の GLSL では `PostModule` に `Engine.Rendering.Live.ISkeletonHdrColor` を実装し、次のプロパティを追加します。

```csharp
public RenderHdrColorFormat HdrColor => RenderHdrColorFormat.Rgba16Float;
```

描画パイプラインを直接作る場合は `new RenderPipelineSettings { HdrColor = RenderHdrColorFormat.Rgba16Float }` を `ForwardRenderer.CreatePipeline` に渡します。未指定時は RGBA32F です。Deferred と WebGPU では `RENDER_HDR_COLOR_FORMAT_UNSUPPORTED` が返ります。選択した形式やサンプル数に装置が対応しない場合は `FORWARD_HDR_COLOR_DEVICE_FORMAT` が返ります。
