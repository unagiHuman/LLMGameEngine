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

## FSR 1・NIS（追加の明示 opt-in）

`PresentationUpscale` に `Fsr1` または `Nis` を指定できる。どちらも motion、depth、History、jitter を読まない。`Fsr1` は AMD FidelityFX FSR 1.0.2 の単精度 EASU の後に独立した RCAS pass を実行する。`Nis` は NVIDIA Image Scaling SDK 1.0.3 の SDR NVScaler を1 pass実行する。元実装の帰属と MIT 全文は各 shader と `third_party/` に保持する。

`PresentationSharpness` は有限の0〜1、既定0.5。NIS には公式 slider 値をそのまま渡す。FSR 1 は値0を2 stops、値1を0 stops とする線形変換を行い、RCAS に公式の `2^(-stops)` を渡す。範囲外・非有限は `GPU_PRESENT_UPSCALE_SHARPNESS` で新 renderer 構築を拒否する。両軸が等倍の場合は従来どおり再構成せず、既存の1.0出力を使う。

入力は既存の `ColorPipelineBuilder.Build` が要求する `SrgbColor`、または標準 tone の sRGB 表示色で、RGB は0〜1、RGBA は有限でなければならない。両社の SDR 要件に従い tone mapping と OETF の後、UI の前に適用する。範囲外や非有限入力は新方式の出力に非有限 marker を伝播させ、既存の完全有限性候補検査で `PIPELINE_NONFINITE_RESULT` と入力条件の詳細を示して拒否する。EASU の中間結果と最終の `scaled` を検査し、旧資源の検査は減らさない。UI は従来どおり出力解像度で後から合成する。HDR／PQ、単独 RCAS、film grain の順序制御は対象外。AMD の原文が推奨する banding や大きいノイズのない入力は画質上の前提であり、静的な型検査では保証しない。NIS の最初の block では、公式式の signed／unsigned 座標演算に依存した端の sampling が生じうるため、境界の見た目は別途確認する。

指定なし、従来 `Bilinear`／`EdgeAware` の経路と固定 effects shader の認証は変えない。新方式は固定 shader `fsr1-upscale.comp.spv`／`nis-upscale.comp.spv` の hash を照合し、一致しない場合は `GPU_PRESENT_SPATIAL_SHADER_UNSUPPORTED` を返す。新しい shader は SDK の `shaders/` に同梱され、対応する MIT notice と取得元は `notices/` にある。

`CompactUpscale = true`（`Fsr1` と標準 effects だけ。既定は無効）は、出力の大きさの RGBA32F 2 枚を各色 10 bit の 1 枚に替える。shader は `fsr1-compact.comp.spv`。`Fsr1` 以外は `GPU_PRESENT_COMPACT_UPSCALE_MODE`、作者の pass や色の計画との併用は `GPU_PRESENT_COMPACT_UPSCALE_STANDARD_ONLY` で拒否する。Windows の 1280×720 → 1920×1080 では、確保量が 172.7 → 117.3 MiB、GPU の合計が 1.31 → 0.92 ms。丸めの誤差を輪郭の強調が広げるので、細かい市松とノイズの絵では、通常の `Fsr1` との差が鋭さ 0.5 で最大 4/255、1.0 で最大 17/255 だった（2026-12-28）。NativeAOT と別の GPU では未確認。

```csharp
var settings = new RenderPipelineSettings(1440, 810, 1920, 1080);
var effects = new RenderPipelineShaderPaths(effectsPath) {
    PresentationUpscale = RenderSpatialUpscale.Fsr1, // or Nis
    PresentationSharpness = 0.5f
};
using var renderer = ForwardRenderer.CreatePipeline(paths, settings, effects, gpuPresentation: true);
```

Live の撮影では `ENGINE_SHOWCASE_RENDER_SCALE=0.75`、`ENGINE_SHOWCASE_UPSCALE=fsr1` または `nis`、必要に応じ `ENGINE_SHOWCASE_UPSCALE_SHARPNESS=0.5` を明示する。指定なしのゲームには適用されない。GPU fixture は `ENGINE_SPATIAL_UPSCALE_TEST=1` のときに追加の参照検証を行う。`tests/render-pipeline/make-spatial-tiny-shaders.cjs` は通常の寸法契約を変えず小入力用 shader を生成し、`make-nis-reference-small.cjs` は別途取得した公式 source から元 shader を生成する。FSR 1 は `fsr1-cpu-oracle.cjs`、NIS は元 shader と全画素比較する。NIS の CPU 参照 `nis-cpu-oracle.cjs` は方向判定の厳密な同値付近で GPU 丸めと分岐が変わりうるため、代表画素の補助確認とする。