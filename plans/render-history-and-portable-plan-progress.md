# 公開Historyと描画PlanのConsole保存・復元

2026-10-04の「では実装よろ」で[History付きPlanのConsole保存](development-history-progress.md)へ進んだ。現在はHistory宣言を保存し、再起動時にcoldで再蓄積する。同frame診断と1080p共有表示を接続済み。以下は先行Historyなし工程の受入結果・制約として読む。

2026-10-04の「次をよろしく」に続く「よろしく」で実装。[限定契約・ゲーム側の制作例](../spec/render-history-and-portable-plan-v1.md)を参照する。Three.js型の公開組み立てAPIに、前フレーム参照と所有保存を足す工程である。

## 追加した能力

- `ColorPipelineBuilder.History` / `StoreHistory` / `ColorSampleBinding.History`。型付きColorBufferで前回完了frameを参照し、任意の色Pass出力を次frameへ保存する。
- 二重DEVICE_LOCAL buffer、実GPU copy、Graph/barrier、完了Fence後swapとdescriptor再接続。通常のHistory処理にCPU画像転送とNative作成を加えない。
- 任意有限RGBAのinitial、明示Reset、状態/世代/理由/資源のInspect。Camera cut/Simulation branchはDirect制作側でResetする。新Renderer/交換/再起動はcold。
- `DrawPipeline`のGPU専用実行。返却Graphからreadback/host Passを外し、空のColorRgbaと完了Frame metadataを返す。`ReadColorHistory`は明示診断でframeを進めない。
- schema3のHistory宣言と参照・Store元の保存。`ExportColorPipeline`は現在のUniformを所有コピーして宣言を返す。GPU cacheの画素は保存しない。
- DPV2によるHistoryなしColorPlanの所有保存。Material/UI/Effects、Color ShaderのCook製品、Texture全Mip、接続とUniformを512KiB以内にまとめる。元のShader/Texture参照なしで読み込み、外部参照・不足・改ざん・余剰を拒否する。
- Consoleの既存asset交換/RenderEpoch、Color Preview、完全Capture、別Runner復元、失敗保持へ接続。SampleとSDK templateの機械可読観測にPass/Shader/Uniform/Sampleの出所を追加した。外部asset EncodingVersion=1とDPV1、1MiB asset/4MiB wireは維持する。

Historyを毎Simulation Tickで進める契約にはしない。直接描画の呼出しごとに進み、同じTickでも画像は変化する。**History付きConsole package/Development Captureは`DEV_PIPELINE_HISTORY_UNSUPPORTED`で明示拒否する。** 完全Snapshotの画像一致を緩めて統合済みと扱わない。

## 主要経路の結果

Windows x64 / RTX 4070 Laptop GPU / Vulkan / 固定Slang 2026.19。

|範囲|結果|証拠|
|---|---|---|
|Direct API CoreCLR|254検査・実GPU、22 Rendererのlive0/allocation0|`artifacts/render-history/verify-v1/run-CoreCLR/report.json`|
|Direct API NativeAOT|254検査・実GPU、22 Rendererのlive0/allocation0|`artifacts/render-history/verify-v1/run-NativeAOT/report.json`|
|DPV2 package|CPU31、GPU6検査|`artifacts/development-color-pipeline/integration-v1/package-*/report.json`|
|Core Console→Sample CoreCLR|32検査、別PID復元、7 Renderer正常回収|`integration-v1/gpu-sample-CoreCLR/report.json`|
|Core Console→Sample NativeAOT|30検査、別PID復元、6 Renderer正常回収|`integration-v1/gpu-sample-NativeAOT/report.json`|
|Core Console→SDK v2 CoreCLR|30検査、別PID復元、6 Renderer正常回収|`integration-v1/gpu-sdk-v2-CoreCLR/report.json`|
|Console集計|87 script確認、fresh authoring copyの参照元を移動して不在にした状態で成功|`artifacts/development-color-pipeline/integration-v1/report.json`|
|CLI frontend|`engine.ps1 render pipeline build --color-plan`でDPV2生成、CPU verify31成功|`artifacts/development-color-pipeline/cli-build-v1/pipeline.dpv2` / `cli-verify-v1/report.json`|
|Capability CLI|History最大4・DPV2上限512KiB・Console History未対応を機械可読で公開|`artifacts/render-history/verify-v1/cli-capabilities.json`|
|局所Inspect/拒否|CoreのStore Pass、NativeのShaderと二Historyを取得。Native CLIのHistory package作成をNative作成前・出力生成前に拒否|`artifacts/render-history/verify-v1/history-*-inspect.json` / `history-console-rejection.json`|

Console evidence表の`integration-v1`は`artifacts/development-color-pipeline/integration-v1`。正常retirementsに加え各Runnerの最終Disposeもlive0/allocation0、全実wireは4MiB以下。main/alternate/failureのDPV2は各442,401 / 442,403 / 443,321 bytes。settingsと宣言Uniformの変更後も、保存/別PID復元でColor・Depth・ObjectId・全State、別artifactのexact Shadowが一致した。SDKは生成してから検証した。

DirectはRGBA別initial、同Tick3frameの独立漸化式、二Historyの異なるStore元、swap・barrierの実行、GPU-only画像転送0/Native再利用、Reset初回画像一致、zero/Srgb cache、失敗候補からの旧warm cache保持を確認した。通常GPU描画と必要時診断を区別し、診断取得でFramesが増えないことを確認した。旧Scene/Color/Samplingの主要回帰も同じ254検査に含む。許容値は既存float abs0.003 / channel2を維持。

`dev-run-v1`の先行Core GPU249検査を保持する。その後zero/SrgbとGPU専用Graph/Inspectを足した最終結果は`verify-v1`。初回dev buildの診断property名誤記を修正した。レビューでread/write namespace衝突とFence失敗中のupload解放を修正し、後者は未完了資源を既存terminal teardownへ保持する。GPU device loss/timeoutの実機故障注入は行っていない。最終GPU/Console確認後のCapability文言・上限表示の更新は、CoreCLRの再Buildと実CLI出力確認として分離した。GPU経路は変更していない。

## 利用と確認

```powershell
eng/verify-render-history.ps1 -OutputDirectory artifacts/render-history/new-run -Gpu

eng/engine.ps1 render pipeline build `
  --material <material/package.json> --color-plan <plan.json> `
  --width 192 --height 128 --output <new-directory>
eng/engine.ps1 render pipeline verify --payload <pipeline.dpv2> --gpu --output <new-directory>

eng/engine.ps1 render inspect --report <history-report.json> `
  --capture history-after-reset --pass history-store-trail
```

Console主経路は`eng/verify-development-color-pipeline.ps1 -OutputDirectory <new> -ColorPlan <plan.json> -AlternateColorPlan <changed-plan.json> -FailureColorPlan <nonfinite-plan.json> -Gpu -SdkV2`。通常の固定Shaderがある場合は`-ShaderDirectory` / `-DevelopmentShaderDirectory`で再Cookを省ける。GPUと共通objを触るBuildは排他とする。

## 残る依存

History付きConsoleでの同frame診断/再Captureと完全Snapshot/別Runner画像再現の契約、Viewごとのcache・Camera cutの共通制御、motion vector/reprojection/disocclusion、一般Buffer/Image/Subresource、任意Material/複数Lightが残る。DPV2の新ColorPlanをGPU共有Present/1920×1080・Neuralへ接続する能力はコード上の入口と実測認証を区別し、今回のConsole検証はreadback Previewである。

Console本体NativeAOT、SDK NativeAOT、他GPU/Target、TAA/SSR/GI/Volume/UE品質、性能/安定60FPS、全旧回帰/fresh clone/CI/正式保存点は今回追加していない。共有未commit Sourceの主要経路確認であり、過去の正式保存点を拡張しない。
