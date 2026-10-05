# History付きPlanのConsole保存・cold再開

2026-10-04の「では実装よろ」で実装。[契約](../spec/development-history-v1.md)と[公開APIの制作例](../spec/render-history-and-portable-plan-v1.md)を参照する。通常の制作ではPlanを保存し、再起動後はHistoryを初期化して再蓄積する。

## 実装したこと

- DPV2がHistoryの宣言・initial RGBA・Store元を所有保存する。GPU pixelsは保存しない。外部Cook/Texture参照なしのclosureと512KiB payload/4MiB wireを維持した。
- Console Preview→完全Captureは、直前frameの保持画像からcopy-only Graphで診断する。Historyを進めず、Preview Colorとfull Colorが一致する。Pause/Capture/Selection/Source・拒否後の同期でも再蓄積しない。
- Uniform更新・Reset・直接描画はcacheを無効化する。公開PreviewのColor/Graph/Pass配列をprivate cacheから隔離した。
- 別Runnerはcold。完全Simulation/入力/assetを復元し、Depth/Object ID/Shadowの一致と現frameの各hash検証を維持する。warm→coldのColor一致は要求しない。別のcold Runner同士の初回Color一致を確認した。
- SampleとSDK templateにbranch/SimEpoch/Tick後退のReset、独立GPU表示cache、Frames/Generation/ResetReasonとplan-only保存方針のInspectを接続した。
- GPU Historyを進めた後の返信予算失敗はrestart-requiredへ流す。asset候補は別Rendererで検査し、失敗時は旧warm cache・全State/frameを保持する。

## 確認結果

|対象|結果|証拠|
|---|---|---|
|Direct公開API・Windows CoreCLR/NativeAOT|各261検査/実GPU、正常23 Rendererずつlive0/allocation0。旧Scene/色/Sampling回帰を含む|`artifacts/development-history/direct-v2/report.json`|
|DPV2所有Package|CPU30/GPU18。初期RGBA全float bits、Store元、Reset初回、別Renderer cold同値、回収|`artifacts/development-history/integration-v5/package-cpu/report.json`、`package-gpu/report.json`|
|Core Console→Sample CoreCLR|43検査、正常9 producer Renderer回収|`artifacts/development-history/integration-v5/gpu-sample-CoreCLR/report.json`|
|Core Console→Sample NativeAOT|41検査、正常8 producer Renderer回収|`artifacts/development-history/integration-v5/gpu-sample-NativeAOT/report.json`|
|Core Console→生成SDK v2 CoreCLR|41検査、正常8 producer Renderer回収|`artifacts/development-history/integration-v5/gpu-sdk-v2-CoreCLR/report.json`|
|統合集計|108 script検査、authoring copiesをdetach後にpackage/Consoleを起動。payload main425818/alternate425822/failure426745bytes、全wire予算内|`artifacts/development-history/integration-v5/report.json`|
|1920×1080実Present/回収|各case10回Present。通常画像readback/CPU転送0、同Tick描画でHistory画像が変化。consumer各live0/allocation0、producer export9/9・process1/1ハンドル回収、remote9/9adopted|`artifacts/development-history/disposal-review-v1/report.json`|
|HistoryなしのConsole回帰|CoreCLR実GPU33検査、別PIDのColor/Depth/Object ID/Shadow一致と失敗保持を維持|`artifacts/development-history/history-free-regression-v1/report.json`|
|CLI discovery|consoleColorHistory=true/historySnapshotPixels=false|`artifacts/development-history/integration-v5/capabilities.json`|

画像取得は要求時だけ行い、GPU表示の1080p診断artifactをbounded Snapshot/wireとは分離する。小さい診断Rendererと表示RendererのHistoryは独立であり、frame countや画像は混同しない。短い10 Presentの機能確認で、60FPS/長期性能の認証ではない。

## 失敗runと修正

`direct-v1`は最初の成功Sourceで、公開Previewがprivate cache配列を共有していた指摘後、deep copyと公開Color/Graph/Passの変更検査を加えた`direct-v2`を採用した。

`integration-v1`はschema3宣言のfield数を5とした検証側の誤り（実際は4）を修正。`v2`はtemporal条件分岐のnullable警告を修正。`v3`は先のConsole host DisposeがRunnerを終了し共有表示を試せなかったため同一hostへ統合。`v4`は検証のawaitがGPU所有threadを跨いだため、同threadの同期操作へ修正。いずれも原runを保持し、最終`v5`で3経路すべての正常終了を確認した。失敗時OS process終了をnative正常Dispose成功と称さない。

## 起動・継続

```powershell
# 実際のCookを参照するHistory schema3を、所有packageへ保存
./eng/engine.ps1 render pipeline build --material <material/package.json> --color-plan <history-plan.json> --width 192 --height 128 --output <new>
./eng/engine.ps1 project open --path <game.csproj> --pipeline <new/pipeline.dpv2> --gpu-game-view
```

毎回新しいoutputを使う。制作例・CLIとReset理由は契約を参照する。通常確認は`eng/verify-render-history.ps1`と`eng/verify-development-color-pipeline.ps1`。この進捗は共有未commit Sourceの主要経路確認で、正式保存点・全旧回帰・fresh clone・CIではない。

次はViewの一般化・Camera cut共通制御、motion vector/reprojection/disocclusion、一般Buffer/Image/Material/複数Light、Neural Console併用へ進める。GPU History pixel checkpoint、Console本体AOT/SDK NativeAOT、他Target、長時間安定60は未認証。
