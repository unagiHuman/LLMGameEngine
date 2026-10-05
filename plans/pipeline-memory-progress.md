# Pipeline中間バッファのGPU専用メモリ化

2026-10-04、ユーザーの「修正して」に従い、[時間内訳の調査](development-gpu-frame-profile.md)で見つかった非device-local配置を通常経路で修正した。Windows x64の主要経路確認済み。正式保存点・全Targetの受入ではない。

## 変更

- private Bufferの用途をCPU mappedとGPU storageに分けた。Pipelineの全中間出力（通常効果・Authored Post・Neural layer・packed）には`DEVICE_LOCAL`を要求し、CPUからの直接mappingを必須にしない。
- uniform、instances、UI、mesh、model weightsのCPU uploadと通常readbackは従来の`HOST_VISIBLE | HOST_COHERENT`。共通型が必要な場合のGPU専用メモリ＋host-visible条件に依存しない。
- `ReadPipelineTensor`は必要時だけhost-visibleのstaging Bufferを確保し、容量内なら再利用する。shader-write→transfer-read、全byteのbuffer copy、transfer-write→host-read、完了Fenceの順で取得する。容量拡大時とDispose時は完了を待って旧Bufferを回収する。
- 通常描画ではTensor stagingを確保・copy・mapしない。既存のGPU表示時の画像readback/CPU画像転送0、RGBA32の中間精度、Shader/payload/Graph、Snapshot/wire容量、Fence/Semaphoreの寿命契約を維持した。
- 明示inspection `PipelineMemoryObservation()`と`LastPipelineTensorReadbackObservation()`を追加。観測用配列は独立コピーを返す。
- 検証の旧配置対照は`ENGINE_GPU_PROFILE_DIRECTORY`と`ENGINE_GPU_PROFILE_LEGACY_BUFFERS=1`がそろった場合だけ使う。通常のConsole測定・今回の機能probeはこれを解除する。前回のhost-visibleなdevice-local比較flagは測定用に維持し、通常配置はGPU-onlyの型を選ぶ。

## 実GPU結果

[集計原本](../artifacts/pipeline-memory/summary-v1.json)、[Direct verification](../artifacts/pipeline-memory/verification-v1/report.json)を参照。

CoreCLR / NativeAOTの直接Rendererは各72主要検査成功。各4 session（通常HDR/Bloom/FXAAと学習済みFSRCNNについて、新配置/旧配置）でそれぞれ3回captureした。同GPU上で最終RGBA8と全取得可能中間Tensorのf32全bytesが旧配置対照と一致し、再取得・再captureのallocation増加0を確認した。正常Renderer計8個はnative live/allocation 0、device idle成功・destroyedを確認。

今回のRTX 4070 Laptop GPUでは、出力は**type 1 / DEVICE_LOCALのみ**へ配置され、直接CPU mappingできない経路を実行した。CPU側はtype 2 / HOST_VISIBLE・COHERENT。通常5Tensor、Neural11Tensorの全取得をstaging経由で実行し、GPU専用メモリとhost-visibleを兼ねるtype 4を必須にしない構成を確認した。Neuralの大きい中間Tensorへのstaging容量拡大と、その後の小さい取得・次Frameでの再利用も含む。

ConsoleはManaged CoreCLR ConsoleからSample CoreCLR / NativeAOT Runnerをそれぞれ操作した。

|経路|主要検査|正常producer Renderer|consumer接続|
|---|---:|---:|---:|
|CoreCLR Runner|10|7|3|
|NativeAOT Runner|9|7|3|

通常1920×1080 Pipeline表示、完全Pause checkpoint、明示診断、実別PIDへの完全復元・再表示、同Tickの1080p画像全bytes一致、Pipeline交換でのGPU再接続、不正Pipeline拒否後の旧状態・表示保持を確認。計14正常producer Renderer / consumer6接続はnative live/allocation 0、device終了、全NT handleの回収とRunner graceful exitを確認した。Normal image transferは0で、1080p画像は要求時の独立artifactだけへ保存した。

## 通常表示の短時間計測

[CoreCLR実測](../artifacts/pipeline-memory/console-CoreCLR-v2/gpu-memory-performance.json)。profiling出力・実験flagを無効にした通常構成、同GPU・同owned DPV1・Bloom/FXAA・1920×1080・FIFO、2秒warmup＋8.00467秒測定。

|項目|結果|
|---|---:|
|実Present|513回|
|Present/s|64.088|
|Simulation Tick/s|64.088|
|平均表示間隔|15.624ms|
|表示間隔p95|19.398ms|
|最大表示間隔|23.224ms|
|100ms超間隔|0回|
|通常画像readback / CPU画像転送 / 診断bytes|各0|

前回の185ms前後のGPU描画待ちを解消し、短い通常再生で平均60 Present/sを超えた。8秒の代表計測であり、55秒継続・各時間窓の安定60・物理scanoutの認証ではない。p95は16.667msを超える。前回の55秒未達記録は、修正前の原本として保持する。NativeAOTの性能値は今回測っていない。

## 途中失敗と検証範囲

`console-CoreCLR-v1`は測定harnessの`DEV_GPU_MEMORY_PRESENT_COUNT`で失敗した。描画が速くなり、1回のUI message drainの間に複数Presentが完了するため、「countは1ずつだけ増える」という試験側の前提が成立しなかった。実際のPresent完了ごとに時刻を記録するopt-inのHost recorderへ直し、CoreCLR v2で上記を取得した。失敗runは保持し、実装の成功や有効な8秒計測として置き換えない。

新しいGPU Shaderや画質設定は変更していない。locked restore / CoreCLR build / NativeAOT publishを使用した。NuGet auditはofflineのため今回無効・未確認。今回のConsole本体のNativeAOT publish、SDK生成ゲーム、他GPU/Target、全旧回帰、新規clone、hosted CI、正式保存点は未実行。必要な主要確認が通ったため、全旧保存物の監査は追加しない。

既存SwapchainのResize再作成が失敗した後のPresenter再利用に、reviewで別の懸念が見つかった。今回の配置・成功時の寿命を妨げる失敗は観測していない。無効Presenterの再利用防止は後続に残し、今回の配置修正の成功へ含めない。

## 確認方法と残作業

```powershell
# Direct Renderer両Runtime、旧配置との完全画像/Tensor比較、staging再利用・回収
pwsh -File eng/verify-pipeline-memory.ps1 -OutputDirectory artifacts/pipeline-memory/my-run -Gpu -Neural
# 既存固定Shader・Authored Postを使う場合
pwsh -File eng/verify-pipeline-memory.ps1 -OutputDirectory artifacts/pipeline-memory/my-run -Gpu -Neural -Shaders <compiled-shaders/a> -Post <post/package.json>
# 開発Consoleの局所機能確認。通常DevelopmentConsoleのroot/project/input/shaders等に次のflagsを渡す。
# --game-development --gpu-pipeline-memory-probe --pipeline <pipeline.dpv1> --runtime CoreCLR|NativeAOT --output <new-run>
```

普段の起動は従来の`eng/engine.ps1 project open --gpu-game-view --pipeline <pipeline.dpv1>`を使う。配置修正のためのflagは不要。

同extentでのScale省略、packedの余剰容量削減、Frame同時進行、Bloom縮小/FP16化は今回追加していない。まず今回の配置で通常開発を続け、残る待機や長時間挙動を必要に応じて扱う。


## 2026-10-04: 通常起動の実画面と待機修正

ユーザーの「起動して60FPSで動いているところをみせて」に従い、Windowsの通常デスクトップでCoreCLR Consoleを実際に起動し、4096Tickの往復入力を再生した。1080pの同じowned Pipeline/Bloom/FXAAを使用。入力は64秒で停止し、既存Reset→Playで再生できる。入力/履歴の上限は緩めず、無期限自動ループは追加していない。

最初の通常MessageLoopは平均44.5 Present/s（33.5秒）、直近43.9。前節の8秒probeは細かいmessage drainで動作しており、通常UI待機の性能を保証していなかった。通常UIの16ms WM_TIMER待ちを解消するため、同じ所有Threadで次の64Hz固定Tickまで高解像度one-shot WaitableTimerとUI/Runner完了messageを同時に待つよう変更した。Simulation/Renderer/共有GPU資源の順序を変えず、busy loopや常時1ms pollingは行わない。TimerはMessageLoopのSafeWaitHandleで終了/例外時にcloseする。

修正後の通常可視Consoleは平均64.0 Present/s（51.5秒）、直近64.0。タイトル/Inspectorに約1秒窓と再生開始以降の平均を表示する。値は成功したPresentCountの差分とStopwatch経過時間から計算し、FPSの固定表示ではない。描画元は1920×1080、最大化時のGame View Swapchainは画面/DPIに合わせて縮小される。画面更新・球の往復・最大化を実UIで確認した。[実画面](../artifacts/live-60fps/demo-v1/after-wakeup.png)、[観測値](../artifacts/live-60fps/demo-v1/live-observation.json)、起動原本・GPU metadataは同run内に保存。

CoreCLR buildは警告/エラー0。変更前の実Consoleは通常closeで終了し、consumer live/allocation 0・NT handles 9/9を確認。変更後の通常返信の画像readback/CPU画像転送は観測範囲で0。新しいMessageLoopのNativeAOT、他Target、全1秒窓、物理monitor scanout、無期限安定性、正式保存点は未認証。最初の隔離desktop起動2回はユーザーdesktopに表示されなかったため所有processを終了し、表示成功や正常Disposeの証拠には含めない。デスクトップでの初回/修正版は別sessionフォルダに保持する。

Win32契約は[高解像度Timer](https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw)と[UI message同時待機](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-msgwaitformultipleobjectsex)を参照。通常開発確認の範囲として、今回無関係な旧回帰や追加CI監査は行っていない。

今回の往復Tapeは4096Tickまで進み、入力終端で通常Pauseへ移行し、完全返信でエラー表示なしを確認。最後のFPS更新は63.6秒平均63.9、直近64.0。ResetでTick0/同じ初期GameStateへ戻り、再Playしてユーザー向けの画面を開いたままにした。
