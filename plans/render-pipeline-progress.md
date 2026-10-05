# 描画パイプラインとNeural Renderingの進捗

2026-10-03。ユーザー指示「1-3の順に実装」に従い、可変解像度/中間資源 → HDR/Bloom/色調整/FXAA → 実学習済みNeural Passの順にWindowsで実装した。基点HEAD `6ac6d15` +今回の作業ツリー。原計画のP7全Target/W88正式Alphaとは区別する。[事前範囲](../spec/render-pipeline-v1.md)を参照。

## 使える機能

後続の「次の作業にうつって」で、[Console Pipeline保存統合](development-pipeline-progress.md)を追加した。通常効果・Material/Postは同一extent16〜256のConsole保存／復元へ接続済み。Neuralと独立extentはRenderer APIの範囲であり、Console統合は後続。以下は本資料作成時の試験結果を保持する。

|段階|実装|範囲|
|---|---|---|
|1|内部/出力の独立extent、HDR中間Texture、単一RenderGraphの明示Pass接続|各辺16..512、非正方形対応。bufferのCompute/Host accessも追加。単一queue/同期fence、alias/async computeなし|
|2|線形RGBA32 HDR、明るさ抽出5x5 Bloom、exposure/saturation/contrast、Reinhard+sRGB、方向探索FXAA、bilinear拡大|既存Forwardを別HDR fragmentで描く。各効果のON/OFFはsettings。UI矩形は最後にGPU合成。FXAAは基本方向フィルタで、全品質preset実装ではない|
|3|FSRCNN-small x2の実重み、厳密なpackage/compiler、C#参照、5 Conv/PReLU+PixelShuffleのVulkan推論|入力16..256、出力は正確に2倍。トーンマップ後SDRのYを学習済みモデルへ渡し、bilinear RGB色差を合成。通常拡大へ戻せる選択式|

入口は`ForwardRenderer(paths,settings,pipelinePaths,model)`と`CapturePipeline(input)`。`PipelineFrameCapture`は内部/出力extent・Color・binding・Graph・各Pass実GPU時間・資源・model hashを返す。`ReadPipelineTensor(id)`は明示的な診断exportで、正常な毎frameの処理には使わない。返却Graphのnested arraysと重みは独立コピー。通常Pass間の画像/tensorにCPU経由copyを入れず、同じdevice/queue内で渡す。中間bufferは初期版ではhost-visible coherentメモリを使い、device-local配置最適化は後続。

既存ゲーム/Consoleは従来の既定描画を使用する。新API/CLIはopt-inで、旧完全SnapshotのDepth/ObjectIdを異なる解像度のColorへ偽って結合しない。新pipelineの既存Console/Reloadへの統合、runtime resize/settings更新、任意post Shader Reloadはこの追加で未実装。

## 起動と確認

```powershell
# 固定compilerが未準備の場合
pwsh -File eng/bootstrap-shaders.ps1

# 通常pipelineの小さな描画demo。--outputは新しいフォルダを指定する。
pwsh -File eng/engine.ps1 render capture --settings assets/render-pipeline/demo-settings.json --output artifacts/my-render

# 実学習済みNeuralを選ぶ。settingsの出力は内部の2倍にする。
pwsh -File eng/engine.ps1 render capture --settings assets/render-pipeline/demo-settings.json --model assets/models/fsrcnn-small-x2/package.json --output artifacts/my-neural-render

# 実Vulkanの可視比較デモ。--modelを省略するとNeuralボタンなし。
pwsh -File eng/engine.ps1 render show --output artifacts/my-effects-demo --model assets/models/fsrcnn-small-x2/package.json

# 日常の主要経路。-Gpuなしは実GPU未検証。
pwsh -File eng/verify-render-pipeline.ps1 -OutputDirectory artifacts/my-pipeline-check -Gpu -Neural
```

`render capture`は固定quad Sceneを描く。`render show`は床・球・回転cube・斜めの細い棒を描くWindows比較ウィンドウ。左はHDR/tone mappingの基準、右はBaseline/Bloom/Color/FXAA/All effects/任意Neural x2を切り替える。ボタンまたは1〜6、Spaceで回転停止/再開、Escで閉じる。描画用の回転だけでSimulation stateは変更しない。毎秒30回を上限とする提示デモで、60FPSや物理Presentの性能認証ではない。

任意ゲームの起動/Scene編集コマンドではない。新しいゲームでは公開APIへそのゲームの`ForwardFrameInput`を渡す。captureのCLI出力はJSONのstatus/reportPath/modelHash、保存物はPNG/RGBAとGraph/設定/モデル識別を含むreport。showは起動時の各モードPNG、native window PNG、`demo-state.json`を保存し、終了時にreportを書き出す。

2026-10-03の「描画のエフェクトを確認したい」により比較デモを追加し、CoreCLR build警告/エラー0、実RTX 4070 Laptop GPUで可視起動と回転Sceneを確認。[今回の状態](../artifacts/render-pipeline/demo-v1/live/demo-state.json)、[native表示の起動時capture](../artifacts/render-pipeline/demo-v1/live/window.png)。6モードを同じScene/角度でGPU描画し、Baseline同値と効果モードの画像差、5個の初期一時Renderer Dispose live0/allocation0を確認。通常描画は基準/選択中の2 Rendererを保持し、切り替えはcandidate描画成功後に交換する。起動中の状態fileは更新される。NativeAOTの可視demo、他Target、全旧回帰、fresh clone/CIは今回追加確認していない。エンジン描画資源の変更はなく、既存Console/Reload統合とは別の入口。

## 学習済みモデルと由来

モデルは[Saafke/FSRCNN_Tensorflow](https://github.com/Saafke/FSRCNN_Tensorflow/tree/6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d)の`FSRCNN-small_x2.pb`。同CommitのApache-2.0 LICENSEと原本・sourceを保存。配布元READMEはT91学習/General100 fine-tune/Set14評価を記載するが、その学習や公開数値を本エンジンで再実行したとは扱わない。

- Original 9,595bytes SHA256 `429e4793d049c1ae16ddbbc322fd11c3c08831c0c20137390b4d098976a2b0d9`。
- 56nodeの固定GraphDefをstdlibで検査し、1,622 FP32値/6,488bytesへ変換。TensorFlowやpickleを実行しない。
- Weight SHA256 `1da689a636a969ad095c6c467a0b45f3a629f938e2b95c908e0de3e59aec50e8`。モデルpackage/由来/license/ops/shape/hashを実行前に検査する。
- NHWC/HWIO、SAME zero padding、stride1。Conv 5x5 1→32 /1x1 32→5 /3x3 5→5 /1x1 5→32 /1x1 32→4。最初の4層に学習済みPReLU、最後にDepthToSpace2とscalar bias。
- RGB復元は本エンジンのbilinear色差adapter。配布元OpenCV例のbicubic YCrCb出力と完全同一とは称さない。
- QuickSRNet旧Releaseは現行BSDと旧独自配布条件の対応を確定できなかったため採用していない。

`eng/compile-neural-model.py`で限定変換を再現できる。Python実行環境だけ必要でTensorFlow依存なし。未知op/接続/shape/非有限重み/破損原本は拒否。独立oracleは元GraphDefを各演算ごとFP32で解釈したもの。TensorFlow runtime自身による独立実行ではない。

## 確認結果

1/2の実GPU主要経路はCoreCLR/NativeAOT各58検査に成功後、3のGPU接続へ進んだ。最終版は両Runtime各132検査、各9 RendererのDispose live0/owned allocation0に成功。[最終script report](../artifacts/render-pipeline/final-v1/report.json)、[CoreCLR](../artifacts/render-pipeline/final-v1/CoreCLR/report.json)、[NativeAOT](../artifacts/render-pipeline/final-v1/NativeAOT/report.json)。

確認は非正方形/独立extent、HDR>1、各効果およびNeural全層のCPU/GPU誤差、元GraphDef oracle8x7、公開コピー隔離、破損/不明op/過大shape拒否、モデルなしfallback、binding不変、繰り返し描画、最後のUI、旧256²完全capture、fence/barrier/資源回収。事前に定めたfloat絶対誤差0.003/最終channel2を維持した。GPU推論は本物の重みを使い、形だけのNeuralPassではない。

CLIの新起動経路も実GPUで成功。[CLI report](../artifacts/render-pipeline/cli-v1/report.json)と[画像](../artifacts/render-pipeline/cli-v1/case-0.png)。

共有Forward変更の互換確認は`eng/verify-request-buffers.ps1 -Gpu -SdkV2`で、旧Sample両Runtime/SDK v2 CoreCLRの短いConsole実GPU各29、writer CPU各78、script108に成功。[互換report](../artifacts/render-pipeline/legacy-console-v1/report.json)。新pipelineのConsole統合を確認したものではない。長時間/旧Diagnostics GPU/W20負荷は再測定しない。

### 画質・時間・メモリ

RTX 4070 Laptop GPU、内部128²→出力256²、1枚のengine quadを256²直接描画と比較。3frame warmup+10frame、p95 nearest-rankはsample10。GPU timestampとCPU込みCapture wall timeは別。小さな一画像の結果で、一般画質/ちらつき/ゲーム全体/安定60/物理Presentの認証ではない。

|Runtime/方式|GPU p95 ms|Capture p95 ms|RGB PSNR dB|peak owned bytes|
|---|---:|---:|---:|---:|
|CoreCLR bilinear|1.918656|3.2275|29.92153|7,234,488|
|CoreCLR Neural|3.837856|5.1157|29.53190|12,418,328|
|NativeAOT bilinear|0.237952|1.3363|29.92153|7,234,488|
|NativeAOT Neural|2.914528|4.3527|29.53190|12,418,328|

初期pixelごとの全channelループ版はCoreCLR Neural GPU p95 18.441408ms/whole20.1421msで16.67msを超えた。[初期run](../artifacts/render-pipeline/neural-core-gpu-v1/report.json)は保持。その具体的な超過を受け、channelごとのdispatchで読み書きを連続化した版を1回比較した。短時間測定の揺らぎを含み、比率の保証や成功するまでの再測定とはしない。初期と最終のNeural Color hashは同一。

今回の画質はbilinearが上。Neuralを既定ONにせず、ゲーム画像を増やした品質/ちらつき/端のpadding評価とdevice-local tensor最適化をBacklogに残す。モデルが学習済み/GPUで動くことと、ゲームで有利であることを分ける。

## 次の範囲

- 新pipelineを既存ゲーム/Consoleへ繋ぐ場合は、preview/full Color一致、同一extentのdiagnostic planeまたは明示的な別診断、settings/resize/Reload失敗時保持を設計する。
- 一般texture/透明/IBL/大規模asset、SSAO/temporalAA、Metal/Mobile/XRは未実装・未検証。必要な効果とmodel入力から順に追加する。
- 全旧回帰/fresh clone/hosted CI/正式保存点とP7全Target Alphaは追加していない。既存の性能予算を緩めない。
