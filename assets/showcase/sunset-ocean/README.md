preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# Sunset Ocean — 外洋の夕景

LLMGameEngine の公開 C# API だけで組み立てた、夕日を向く外洋の独立 Scene。低い夕日、青緑の水、金色の反射、長い波と細かな風波、薄雲と水平線の霞を制作している。

参考：[Sanem Avcil の投稿](https://x.com/Sanemavcil/status/2111739338060906886?s=20)。映像の方向性を参照し、元デモのコードや画像は取り込んでいない。参考と同等の画質の受理とは分ける。

## 起動

Repository root から PowerShell 7 で実行する。

```powershell
# 通常再生。F / 海面上の左・右ドラッグで自由カメラへ切替。
pwsh -File assets/showcase/sunset-ocean/run.ps1

# 高さ1.5m→10m→1.5m、横移動・前進・復帰を含む18秒のカメラ軌道。
pwsh -File assets/showcase/sunset-ocean/run.ps1 -Camera Travel

# 近景・遠景。固定Cameraでも波は動く。
pwsh -File assets/showcase/sunset-ocean/run.ps1 -View Close
pwsh -File assets/showcase/sunset-ocean/run.ps1 -View Far
```

操作：海面上の **左または右ボタンドラッグ** で視線、`WASD` 移動、`Q/E` 下降／上昇、`Shift` 高速、`F` 作者カメラ／自由カメラ、`Space` 一時停止、`C` 実 GPU Capture、`Esc` 終了。ドラッグで自由カメラが有効になり、自動の軌道から離れる。画面端ではボタンを離して再度ドラッグする。自由カメラの水面下表示は対象外。

この入口は `artifacts/sunset-ocean-20261018/mouse-fix-v3/runtime` の26 runtime 製品と `artifacts/render-foundation-api-20261016/fixed-shaders` を使う。従来runtime-v3からLive hostのDLL/PDBだけを更新し、マウスのドラッグを通常のWindowsポインター移動でも受け取れるようにした。OSのカーソル位置取得・固定を必須にせず、短い最初のドラッグも切替ACK待ちで捨てない。描画エンジン・Live compiler・Shaderは同byte再利用。Source は毎回 Live compiler で Compile され、`--watch` で編集を反映する。Shader Cook は専用 `.cache/sunset-ocean-cook-v1` を使う。runtime 製品は repository 内の既存ローカル生成物であり、このサンプルの配布物ではない。

各実行は新しい `artifacts/sunset-ocean-20261018/live-*` に出力し、明示する場合も存在済みフォルダを拒否する。

## Source と調整点

`live-source.json` は `Samples.SunsetOcean.SunsetOceanModule` と `Module.cs` を指定する。

| 部分 | 実装 |
| --- | --- |
| 実海面 | 128² GPU FFT、192m 周期、5〜32m 波長、height RMS 0.32m。129×129 頂点／98,304 index の実メッシュ |
| 風波 | 別の128² GPU FFT、23m 周期、0.55〜5m 波長、height RMS 0.05m。光学Normalへ接続 |
| 微細波 | 64² GPU FFT、4.7m周期、0.18〜0.9m波長、height RMS 6.5mm。距離で弱め、失われる斜面の寄与を反射lobeの粗さへ近似 |
| 夕日と空 | 太陽高度約4.25°、共通 AtmosphereSky。可視Skyと水面のSky反射が同じCubeを使用 |
| 反射 | IOR1.333相当のFresnel、GGX／Smithの直接太陽反射、距離によるroughness、有限Lens PSF |
| 雲・霞 | 共有の静的fBm薄雲、方向依存の空色調整、距離に応じた海面の霞、柔らかな太陽halo |
| Camera | Overview高さ2.6m、Close1.5m、Far10m、Travelは18秒の閉軌道 |

`swell`／`wind` の設定で波高・風・波長を、`sun` で夕日を、`Camera` で構図を調整する。`oceanBody` は深い水の散乱を表す有界な見た目の近似で、体積水の積分ではない。

実メッシュの外側は同FFTのNormalを読む平均水面の背景。遠方の全海面を実変位Geometryとして描いているわけではなく、Depth／反射遮蔽／水面下表示を持たない。背景に反射した方向が下を向く場合は、他の波からの反射を解く代わりに水平線側へ制限する。白波は現在の場から作る疎な見た目の近似で、保存・輸送された泡ではない。微細波の距離filterは画素footprintの厳密積分ではない。

## 再撮影と計測

```powershell
# 同じclock5、同じSource／runtime／照明でCameraだけ変更。
pwsh -File assets/showcase/sunset-ocean/run.ps1 -View Close -FixedTime 5 -Frames 3 -CaptureEvery 1
pwsh -File assets/showcase/sunset-ocean/run.ps1 -View Far -FixedTime 5 -Frames 3 -CaptureEvery 1

# 18秒の作者clockを進める。FixedTimeとは併用しない。
pwsh -File assets/showcase/sunset-ocean/run.ps1 -Camera Travel -Frames 540 -AnimationStep 0.033333333 -CaptureEvery 3

# 通常再生の短いGPU計測。録画とは別run。
pwsh -File assets/showcase/sunset-ocean/run.ps1 -Camera Travel -Frames 240 -Profile
```

PNGは1920×1080の実出力。共有Windowは1440×810。`make-preview.py` は取得済みPNGから960×540 GIFと確認用一覧を作る補助工具で、Pillowが必要。GIFの再生速度は作者clockであり、実測FPSではない。

今回の実行、画像レビュー、計測、既知の残りは [制作・確認記録](../../../plans/sunset-ocean-progress.md) を参照。
