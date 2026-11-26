# 動画を Forward の材質に表示する

Windows の Media Foundation でローカル動画の最初の映像ストリームを開く。Vulkan Forward のベースマップまたは GLSL の名前付き sampler2D を、動画と同じサイズの単一 mip RGBA8 として宣言する。映像のマップは sRGB とする。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

using var video = new MediaFoundationVideo("assets/monitor.mp4", budget);
var image = new Texture2DAsset(video.Width, video.Height, video.Pixels.ToArray(),
    TextureColorSpace.Srgb, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false), budget);
// image を標準の材質の BaseTexture、または GLSL の sampler に割り当てて初回描画する。
video.Loop = true;
video.Play();

// 各描画前にゲーム側の経過時間を渡す。
if (video.Advance(elapsed))
    renderer.UploadTextureRgba8("monitor", video.Pixels);

// GLSL でメディアを読んでいる場合は sampler 名を指定する。
// renderer.UploadTextureRgba8("shader-monitor", video.Pixels, sampler: "video");
```

`budget` は Scene のテクスチャとレンダラーに使う `RenderBudgetPolicy` と合わせる。既定の辺長は 1024。1080p には明示予算が要る。初回描画済みのレンダラーとデコーダーをそれぞれ所有スレッドで操作する。デコーダーは終了時に Dispose する。

`Pause()` は表示時刻を保持する。`Stop()` は停止して先頭へ戻る。`Seek(TimeSpan)` と `Stop()` の後は初回描画と同じ寸法のテクスチャに `Pixels` を送る。`Position` はゲームの再生時刻、`FrameTimestamp` は表示中のサンプル時刻。`Loop` が有効なときは末尾の超過分を次の周へ持ち越す。

Windows x64 のローカル MP4/H.264 の SDR を確認対象とする。デコードと色変換は同期処理で、RGBA8 の転送は呼び出し側が行う。音声、ストリーミング、可変寸法、HDR、回転メタデータの適用、WebGPU は対象外。デコーダーが未導入の Windows では Media Foundation の診断を返す。
