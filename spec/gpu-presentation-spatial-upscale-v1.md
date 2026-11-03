# GPU presentation の空間拡大 v1

明示 opt-in した GPU presentation に限り、作者の画面依存資源・G-buffer・History を RenderWidth×RenderHeight で作り、最後に OutputWidth×OutputHeight へ拡大する。出力は1920×1080、内部は960×540以上で出力以下、16:9との差は1画素以内。device の実際の制限と作者の予算は通常どおり検査する。内部寸法・方式は renderer の生成時に固定し、変更には新しい renderer が必要。既存 renderer の History を別解像度へ引き継がない。

`RenderPipelineShaderPaths.PresentationUpscale` を指定しない従来の GPU presentation は内部・出力とも1920×1080の制約、診断、描画順序を保つ。offscreen は既存の `RenderPipelineSettings.Validate` と独立した extent 制約を保ち、この opt-in は拒否する。Neural と時間方向の再構成は対象外。

`Bilinear` は texel 中心を合わせ、端を clamp する2軸線形補間。`EdgeAware` は同じ補間値と4方向の隣接標本を使い、輝度勾配差から輪郭の強さと方向を求め、弱い unsharp と輪郭に沿う平均を混ぜる。結果は近傍の最小・最大の間に制限する。いずれもフレーム単独の空間演算で、Motion、jitter、Historyは読まない。低解像度の拡大結果は有限性の候補検査に含め、異常値はNaNとして保持する。UIの矩形は拡大後、出力解像度で合成する。

新しい選択肢を旧 effects shader が黙って無視しないよう、opt-in 時は固定Slang 2026.19で生成した本版 `effects.comp.spv` の SHA-256 を照合し、異なる製品を `GPU_PRESENT_UPSCALE_SHADER_UNSUPPORTED` で拒否する。固定 shader を変更するときは該当 hash と検証を同時に更新する。範囲・縦横比・方式は `GPU_PRESENT_RENDER_EXTENT`、`GPU_PRESENT_RENDER_ASPECT`、`GPU_PRESENT_OUTPUT_EXTENT`、`GPU_PRESENT_UPSCALE_MODE` で拒否する。既存の設定を検査・保存する用途を、GPU presentation の特例で緩めない。

ゲーム側の最小例（公開 C#）：

```csharp
var settings = new RenderPipelineSettings(1440, 810, 1920, 1080);
var shaders = new RenderPipelineShaderPaths(effectsPath) {
    PresentationUpscale = RenderSpatialUpscale.EdgeAware
};
using var renderer = ForwardRenderer.CreatePipeline(paths, settings, shaders, gpuPresentation: true);
```

Live では `ENGINE_SHOWCASE_RENDER_SCALE` に 0.5〜1.0 の有限値、`ENGINE_SHOWCASE_UPSCALE` に `bilinear` または `edge` を指定する。後者の既定は `bilinear`。内部の横・縦はそれぞれの出力寸法に倍率を掛け、端数を四捨五入する。どちらも指定しなければ従来の1.0を使用する。環境変数の不正値は拒否する。
