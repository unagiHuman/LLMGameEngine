# 描画の準備と GPU の仕事を重ねる：組み込みの仕上げと Mac の表示（2026-12-24）

branch `claude/overlap-finish`（`engine` の 95d3288c から）。測定は Apple M3・macOS 15・MoltenVK。Windows と iOS では実行していない。

## 変えたこと

- 組み込みの仕上げ（`RenderPipelineSettings` の露出・コントラスト・彩度・FXAA だけを使い、`ColorPipeline` を宣言しない描画）でも、`BeginPresent` が 2 コマまで重なる。以前は `frames-in-flight-forward-pipeline` で必ず待っていた。Deferred とニューラル処理は、これまでどおり待つ。
- `ForwardWindowPresenter.BeginPresent(ForwardFrameInput)` を追加。`Present(ForwardFrameInput)` を呼んでいたゲームは名前を変えるだけでよい。戻った後、渡した配列は書き換えてよい。重ねられない時は `Present` と同じに待つ。
- Mac で描画と同じ GPU 装置に表示する時（`RendererDevice`、Mac の既定）は、窓へ写す命令を描画の直後に並べる（`SharedGpuQueuedPresentation.cs`）。以前は CPU が描画の完了を見てから写す命令を出したので、それが次のコマの描画の後ろに回り、重ねても速くならず遅れだけが増えた。Windows と iOS の順番は変えていない。
- `Present` の意味（戻った時に描画が終わっている）は変えていない。

## 影響する範囲

`BeginPresent` を既に呼ぶもの（`game-skeleton`、`Engine.Js.Game` の three.js のゲーム）は、Mac では呼び方を変えずに新しい順番になる。Windows でも、`BeginPresent` を呼び組み込みの仕上げを使うゲームは、今後は重なる。この場合は Windows では未確認。

ほかの雛形は `Present` のまま。毎コマの観測値を検査していて、Windows 用で、Windows の遅れを測れていないため。

## 確認（Mac）

- `tests/Engine.Rendering.MacQueuedPresent.Probe`：52 件合格。仕上げあり・なし、FIFO・Immediate、2 つの入力形式の 8 通りで、形・数・材質・文字の画像を毎コマ変え、途中 14 コマが `Present` と 1 画素も違わない。2 コマ重なる、壊れた入力を拒否して前の版を保つ、窓の大きさ変更、2 コマ残したままの終了で資源の残り 0。`ColorPipeline` を宣言した仕上げは、宣言できる対象が Windows だけなので Mac では実行できない。
- 肉の試作：816 コマ中 816 コマが重なり、27 コマの画像が一致。検査 61 件合格。
- three.js の魚群ゲーム（2 万匹）：2 場面の画像が 1 バイトも違わない。

速さ（負荷のある Mac、待つ版と交互に 3 回、中央値 ms）：

| 肉の試作 | 1 | 2 | 3 |
|---|---|---|---|
| コマの間隔 | 15.6 → 11.4 | 18.4 → 11.5 | 15.6 → 10.2 |
| 操作から絵ができるまで | 15.7 → 17.9 | 16.0 → 17.0 | 15.2 → 16.0 |

魚群ゲームの間隔は 2 回で中央値 16.7 → 16.7、27.2 → 16.7 ms、p95 48.5 → 34.1、74.6 → 36.9 ms。負荷平均 7.5 で 100 コマほどの短い測定なので、速くなったとまでは言えず、遅くはなっていない。

## 残り

- Windows：既存の GPU 検査（`Engine.Rendering.PipelineProbe` の local frames in flight）と、組み込みの仕上げでの画像・遅れの測定。
- iOS：同じ順番が合うかの確認。
- 重ねた時の CPU の費用約 5.5 ms のうち、メッシュの照合と複製が約 3.2 ms、描画資源の比較の重複が約 1.6 ms。
- 画面に実際に出た時刻は測っていない。
