# Console GPU Game View・1080p表示の進捗

2026-10-03のユーザー指定工程。独立C#エンジンのWindows x64・同じGPU上のConsole/Runnerを対象とする。[事前範囲と完了条件](../spec/development-gpu-game-view-v1.md)に従い、表示を共有GPU画像へ接続した。実装済み・Windows主要経路確認済み。通常開発の確認であり、全Target/正式保存点の受入ではない。

## 実装

- Vulkan RGBA8 optimal image＋Ready/Released binary SemaphoreをWin32 NT handleで別PIDへ共有する。Device/driver UUIDを照合し、3 slotと接続UUID/sequence/consumer PIDのackで上書きを防ぐ。
- Runnerに独立1920×1080表示Rendererを所有させ、通常のColor readback/画像配列・pixel hash転送を外した。旧Forwardとowned DPV1 Material/Post/Bloom/FXAAを表示できる。
- Console子窓にFIFO Swapchainを作り、GPU blitで合成する。maintenance1 Present fenceを再利用/Resize/Dispose前に待つ。描画FenceとPresent完了を混同しない。
- Resize、Visual Reload、新Runner、新ゲームで共有資源を接続し直す。新sessionは完全Snapshotに保存しない。正常Stop Runnerは最新の完全checkpointを取得して停止する。
- Capture/選択/Sourceで最大256の診断Rendererから完全Frameを取得する。同じcameraを使って子窓座標を診断Object IDへ対応させる。1080p表示画像は明示CaptureのときだけConsole内でreadbackし、8,294,400 bytesの`.rgba`/`.bmp`を独立artifactに保存する。
- asset 1MiB、DPV1 512KiB、Snapshot/wire 4MiBを維持する。診断の容量と表示解像度を分離し、compact wireから復元するcanonical文字列を含むderived full保存物のサイズをwire予算と混同しない。
- GPU metadataもrun/generation/PID/Build/Visual/epoch/Tick/Frame sequenceで検証する。要求拒否で未消費release ackを保持し、不正返信で切断する。import失敗時のNT handle回収を明示した。
- SDK v2に同じproviderを生成する。新11 source-file版と旧10 source-file版のv2 templateをGeneratorが認識する。Sampleの検証専用suiteをSDKへ持ち込まない。

## 起動と確認

```powershell
pwsh -File eng/engine.ps1 project open --path src/Samples.GravityGate/Samples.GravityGate.csproj --gpu-game-view
# owned Pipelineを表示する場合
pwsh -File eng/engine.ps1 project open --path src/Samples.GravityGate/Samples.GravityGate.csproj --gpu-game-view --pipeline <pipeline.dpv1>
# 新しいrunフォルダを指定。実PresentとRuntime/SDKの主要経路
pwsh -File eng/verify-gpu-game-view.ps1 -OutputDirectory artifacts/gpu-game-view/my-run -Gpu -SdkV2 -Performance -Pipeline <pipeline.dpv1>
```

`eng/open-development.ps1 -GpuGameView`でも起動できる。省略時は従来のColor転送表示を使う。対応GPUはexternal memory/semaphore Win32とsurface/swapchain maintenance1が必要で、未対応では理由を返して終了する。

## 途中結果と修正

`artifacts/gpu-game-view/sharing-v2/report.json`は別process試作40検査成功。実1080p Present 12回・3 slot・Resize・明示画像取得・consumer/producer native resource 0と9 NT handle回収を確認した。

Console試作の失敗結果は保持している。integration-v1では退役済みProcess参照を修正、v2では測定用の開始操作をゼロTick終了と誤認する条件を修正、v3では試験途中のSource変更による自動Runner交換後に試験側が表示再接続を待つようにした。helper integration-v4ではSDKの11ファイルdescriptor認識とSample用suiteを含めないtemplateを修正した。

helper integration-v5では55秒の実Present測定を終えたが、終了時の完全診断で`DEV_PIPELINE_REPLY_BUDGET`を検出した。compact返信が4MiB内でも、重複canonical文字列を含むderived full保存物までwire予算で拒否していたため、要求された実wire表現をpublication前に検査するように修正した。integration-v6のnullable compile失敗も原本を残した。

v5の測定値はNVIDIA GeForce RTX 4070 Laptop GPU / Vulkan 1.4.341 / FIFO、1920×1080 owned Pipeline＋Bloom/FXAA、5秒warmup＋55.003秒測定で420 Present、7.636 Present/s、64.033 Tick/s、p95表示間隔138.943ms、最大147.809ms。通常の画像readback/CPU画像転送/測定中の診断bytesは全て0。60 Present/sは未達で、失敗run内の有効な測定結果として保持する。

## 最終結果

[集計原本](../artifacts/gpu-game-view/integration-summary-v9/report.json)は成功。元のrunは変更していない。

|経路|原本|主要検査|正常producer Renderer|consumer接続の回収|
|---|---|---:|---:|---:|
|Sample CoreCLR|`integration-v7/gpu-sample-CoreCLR/report.json`|31|6|5|
|Sample NativeAOT（ConsoleもNativeAOT）|`integration-v7/gpu-sample-NativeAOT/report.json`|29|6|5|
|新規SDK v2 CoreCLR|`sdk-integration-v8/report.json`|29|6|5|

計89主要検査、正常producer Renderer 18個とconsumer接続15個はnative live/allocation 0、正常device終了、全NT handle closeを確認。各経路の1回の意図的なproducer killはOS process終了として数え、native Dispose成功に含めない。通常GPU Frame metadataの最大は2,870 bytes、実full wireは各ケース最大2,874,712 / 2,871,314 / 2,874,598 bytesで4MiB以内。

helper integration-v7のSample両Runtimeは成功したが、SDK試験は自動Source再構築で得た一度限りの完全診断cacheを「通常表示に存在してはいけない」と試験側が誤認して失敗した。deferred Readyに画像がないことと、毎FrameのGPU readback/CPU画像転送0は検証を維持し、そのcache有無だけを試験条件から外してSDK単独v8を実行し成功。helper全体v7を成功に書き換えず、v9で原本を結合した。

修正版の代表計測は同GPU/同Pipelineで5秒warmup＋55.0015秒、321 Present、**5.836 Present/s**、**64.089 Tick/s**、p95間隔183.229ms、最大248.705ms、100ms超320回。測定中の通常画像readback/CPU画像転送/診断bytesは全て0。測定後に完全Snapshot/全Tick journal/有効な診断/Captureを取得できた。60 Present/sは未達で、v5の7.636という先行測定も保持し、再測定成功として置き換えない。通常Forwardのみの55秒性能は今回未測定。

`project open --gpu-game-view --pipeline ...`も実起動を確認。CLI終了後も可視Consoleが存続し、1920×1080の実Present後、所有PIDのConsole本窓にWM_CLOSEを送って通常終了した。CLI証拠は`artifacts/gpu-game-view/cli-open-v1.json`と`cli-close-v1.json`、実sessionは同launch原本の`session`を参照。Console reportはclosed/failure null、consumer live0・NT9/9、Runner exit0。通常起動確認の追加1接続は上の集計15接続に含めない。

## 残る範囲

現版はsubmit/PresentをFenceまで直列に待つ。3 slotは所有権・再接続・安全な再利用の基盤であり、複数FrameのGPU同時進行や描画thread分離の実装ではない。1080p Pipelineの性能改善はBacklogで、Runner描画・Compute・CPU準備・Fence待ちを分けて計測するのが次の作業になる。

突然の外部kill/crashは最後の完全checkpointから再開する。強制停止したproducerのnative Disposeは未確認とし、OS process終了とconsumer回収を別に数える。physical scanout、無期限、他GPU/Target、SDK NativeAOT、DPI/人間操作、全旧回帰/fresh clone/CI/正式保存点は今回の通常確認に含めない。

## 時間内訳の追加調査

2026-10-03の追加依頼で[GPU Game Viewの時間内訳](development-gpu-frame-profile.md)を計測した。現行1080p Pipelineは平均187.914ms/FrameのうちGPU完了区間185.116ms。中間Buffer6本が実際に非device-local配置だった。同じShader・効果をdevice-localへ置く測定用比較は6.780ms/Frame、GPU1.852msで、主因をメモリ選択と判断した。通常設定は未変更。6秒の代表比較を安定60FPS・画素同値・他Runtimeの認証とせず、上記55秒の未達値を保持する。割当用途の分離を描画thread分離より先に進める。

## 通常配置の修正

2026-10-04の「修正して」で[Pipeline GPU専用メモリ化](pipeline-memory-progress.md)を反映した。CPU upload/readbackとGPU中間出力を分離し、明示Tensor診断を再利用stagingへ接続。両Runtimeの画像・全Tensor同値、Consoleの完全再開/Reload/失敗保持・正常回収を確認。CoreCLRの通常1080p Bloom/FXAA・8秒実Presentは64.088回/秒、通常画像転送0。55秒・安定60・他Targetは今回未認証で、前回の未達原本を保持する。
