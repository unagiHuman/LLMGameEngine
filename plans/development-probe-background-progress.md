# Probe背景更新の遅延分解とConsole／共有Game View

2026-10-06着手、2026-10-07整理。ユーザーの「次はこの遅延の削減とConsole／共有Game Viewへの接続」に対応。[公開契約・C#例](../spec/development-probe-background-v1.md)。通常描画のhost遅延を分解し、背景Cache／pacingと段階的Asset APIを追加した。

## 実装

背景Capture／所有候補の準備へdriver Pipeline Cache、BelowNormal worker、作業間1ms休止を接続した。必要時のFrameLatencyObservationは実QueueSubmit／FenceWait／その他host wallを分け、通常Drawへ画像転送やログFlushを追加しない。

PreparedRendererSetは私有packageとframeから最大2Rendererをsingle background laneで準備する。Takeは旧ownerを保持し、最新Capture／wire予算の受理後だけCommitRetireする。共有旧producerはconsumer imports破棄・exact connection ID・全slot解放を要求し、workerで回収する。失敗worker／取消のticket競合、回収例外で後続候補を取り残す経路、共有未ackのCreator破棄、Dispose失敗の観測上書きをread-only監査で修正した。

ConsoleのProbe Bake／Reauthorを通常pendingから分離し、PlayのTick／旧共有Presentを続ける。準備／poll／cancel返信は小さいmetadataのみで、完全Snapshotや画像を送らない。最新frameのfull AssetCommit後に新共有producerへ接続する。client／Code／Sim／Branch／RenderEpoch／visual hash変化は古い候補を拒否し、Tick進行を許可する。成功したHistoryはcold。Sample CoreCLRが今回の接続対象で、SDK移植やNativeAOTの再認証と分ける。

## 小Sceneでの遅延測定

原本は`artifacts/dynamic-probe-console/gpu-unpaced-v1`と`gpu-paced-v1`、集計`performance-comparison.json`。同じ`products/probe-v1`を別processで順に実行した。48×32 receiver／16 Capture、同じ3Source世代、各GPU75確認passed。各経路で従来同期更新との全SPB／SPV・主／追加HDR・RGBA・TPB一致、通常画像転送0、旧warm／owned保持・回収を検査する。

|通常背景中DrawのCPU wall|回数|中央値|p95|最大|16.667ms超|
|---|---:|---:|---:|---:|---:|
|従来優先度・休止なし・Cacheなし|745|0.8757ms|2.6357ms|43.3347ms|6|
|BelowNormal・1ms休止・Cache利用|346|0.6076ms|2.5784ms|30.2094ms|6|

nearest-rank p95。変更をまとめた一回ずつの観測で、Cache warmth／JIT／順序の影響を分離していない。改善率やstable60の認証としない。両runの16.667ms超全6件はCapture Setupまたは候補初期化と重なり、時間の大半はQueueSubmit host呼出しだった。submit最大42.4267→29.4625ms、FenceWait最大3.9951→2.0305ms。driver内部lock、Device作成、OS scheduling、GCの因果寄与は未証明だが、面CaptureのGPU完了待ちを原因と断定する仮説は測定と一致しない。

|Source|従来worker Capture／候補|Cache等適用後Capture／候補|適用後Commit|
|---|---:|---:|---:|
|直接光|259.4967／317.2137ms|267.2752／195.9951ms|1.0725ms|
|発光|319.1279／411.8654ms|117.5002／124.8226ms|0.1855ms|
|扉移動|456.2713／340.5740ms|115.8180／123.6529ms|0.1692ms|

Cache初回の直接光CaptureはLoadedBytes=0、後続は214,031bytesを読み込み、破損拒否なし。個別Pipeline hitの証明ではない。背景開始／poll／採用とworker総費用を別々に保持し、Prepare中の通常Draw回数減少をFrame rate低下と解釈しない。

## Console確認

最終Console製品`products/console-v5`、GPU原本`console-core-v3/report.json`／`probe-background-measurement.json`。Windows CoreCLRの23確認passed、Console／実Runner Buildは0警告／0エラー。Probe配置変更と再Bake／再authoringを実Playへ接続し、epoch2→3の一回だけ完全owned交換を確認した。

作者の操作は4,383.9649ms、停止／Pauseまでのfixture測定4,662.5891ms。開始Tick0→受理Pause時256、旧connectionの実Present1→186。1370時系列sampleで候補準備中に旧epochのTickとPresentが進み、完了前のepoch変更は0。通常1920×1080表示の画像readback／CPU画像転送0、GDI scanline0。成功後は新connectionの実Presentを確認した。

|切替の観測|時間|範囲|
|---|---:|---|
|最大2Rendererの背景Setup・全有限性検査|1,417.2125ms|UI停止ではない。index0はCache初回、index1は196,525bytes読込|
|最新TickのassetCommit|129.0559ms|full Snapshot・Capture・wire予算・受理。Tick進行はここで待つ|
|staged GPU再接続|18.6836ms|prepared producerの共有slot作成と返信。consumer作成を含まない|
|最後の旧表示sample→最初の新表示sample|418.0685ms|主frame検査・GPU再接続・consumer再作成・最初のPresentを含む観測間隔|
|採用後の旧2owner回収|57.2927ms|worker。CreatorはJoinしない|

初回の同期GPU接続は319.5506ms、Restart接続343.0704msだった。新Asset／初回Cache／異なる接続条件なので同じSourceの独立before/after高速化率とはしない。表示更新は準備中に継続するが、切替には約0.42秒の空白が残る。60FPSの受入ではない。

samples256の予算超過はCapture前に`PROBE_BAKE_BUDGET_CONVOLUTION`で拒否し、完全Snapshot／frame／History warm／connectionを保持した。exact Runner再起動で同owned SPB／SPV／TPBを復元し、別PIDの新connectionで1080p実Presentを確認した。3consumer正常終了のnative／allocation／NT handle回収、両Runnerの最終ownerと旧retirementを確認。背景で退役した2RendererはCreated=Destroyed193／199、live0／allocation0／DeviceDestroyed、GPU側export9／9・process handle1／1・outstanding0だった。

失敗原本を保持する。Console-v1 Buildはfixtureのsourcegen2型登録不足、v4は重複usingで失敗し修正した。最初のrun `console-core-v1`は外部NuGetAudit取得不能のNU1900でchecks0、runtime既定は変えず検証processだけ`NuGetAudit=false`で再実行した。`console-core-v2`は背景GPU候補へ診断extentを渡した`GPU_PRESENT_EXTENT`と、async completionがUIのSetTextを待つ終了停止を観測した。候補は旧表示を保持して拒否し、背景candidate回収receiptを残したが、最終owner回収は未確認。PID／親子／起動引数を照合したその検証processだけを終了し`interrupted-observation.json`を保存した。1920×1080 factoryとの一致、Finish／状態遷移をUI owner callbackへ移す修正後のv3で正常終了・回収がpassed。

正常GPU確認後に、共有setup失敗時だけのpending解除／exact ack付き旧producer回収／現受理packageからの再接続を補足した。通常成功経路を変更せず、最終Sampleのtargeted Build `products/sample-final-v1`は0警告／0エラー。補足失敗経路はread-only監査とBuild確認で、故障注入GPUの再確認とは区別する。全GPU fixtureの追加反復は行っていない。

## 再実行

```powershell
./.tools/dotnet/dotnet.exe artifacts/dynamic-probe-console/products/probe-v2/Engine.Rendering.PipelineProbe.dll dynamic-probe-hitch-api-probe
./.tools/dotnet/dotnet.exe artifacts/dynamic-probe-console/products/probe-v2/Engine.Rendering.PipelineProbe.dll probe-dynamic-gi-hitch --engine-root . --output artifacts/dynamic-probe-console/retry-new --shaders artifacts/render-authoring/integration-v4/run-CoreCLR/fixed --background-mode paced --gpu
```

Catalog v38／21契約／32,549 UTF8 bytes、API51確認passed。例の重複した準備記述を短縮し、公開API／入力／Capability／限界／仕様参照を保持した。Plan15、SPB1／SPV1／TPB2、既存容量上限は変更しない。Console再実行は`products/console-v5/Engine.DebugConsole.dll --game-development --probe-background-probe`へ、`--pipeline artifacts/probe-visibility-development/api-core-v2/probe-visibility-pipeline/baseline.tpb`、`--root <repo>`、`--dotnet <repo>/.tools/dotnet/dotnet.exe`、`--project <repo>/src/Samples.GravityGate/Samples.GravityGate.csproj`、`--runtime CoreCLR`、`--input artifacts/probe-pipeline-development/integration-v1/input-fixtures/input-open.json`、`--shaders artifacts/render-resources/shaders-v1/a`、`--development-shaders artifacts/development-pipeline/integration-v2/development-shaders/a`、`--output <new>`を渡す。今回のoffline検証と同じ環境は`$env:NuGetAudit='false'`で、production設定の変更を意味しない。

通常GPUなし探索は`eng/engine.ps1 shader catalog --id material.environment`。

## 残務

背景初期化に重なるQueueSubmitの20〜30ms級停止は残る。次の高速化候補は常駐Capture context／Device再利用と既存descriptor部分更新であり、共有Deviceへ単純にthreadを増やす設計変更はしない。最終Capture・shared slot確保・consumer再接続は同期のままで、今回の代表切替は約418ms残る。連続Source変化の最大age／遅延政策、1080p長期60、一般GI／Lumen全品質、GPU積分／非同期Capture、SDK／NativeAOT／他Target／全旧回帰／CI／LLM制作評価は未確認。R11の単一donor・単一bounceと2 Probe完全保存容量の延期を維持する。branch／commit／pushは行っていない。
