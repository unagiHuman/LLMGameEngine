# Console GPU Game Viewの時間内訳

**2026-10-04追記:** [通常配置の修正](pipeline-memory-progress.md)を実装・主要経路確認した。以下の「未反映」は2026-10-03の計測当時の状態として読む。

2026-10-03の「まず計測」「計測せずともわかる遅い原因」への対応。[GPU Game Viewの先行結果](development-gpu-game-view-progress.md)にあった1080p Pipelineの5〜8 Present/sを対象とし、CPU準備、GPU完了区間、Fence待ち、Console往復と表示を計測した。W75 Profilerの局所実装であり、一般Profilerや全Targetの受入ではない。

## 結論と実測

**主因はPipelineの中間出力Bufferのメモリ選択だった。** 汎用Bufferが最初の`HOST_VISIBLE | HOST_COHERENT`型を選び、今回のRTX 4070 Laptop GPUでは非device-localのtype 2 / heap 1へ全中間出力を配置していた。同じShader・DPV1・1920×1080 extentで、中間出力6本だけをdevice-localかつhost-visible/coherentのtype 4 / heap 0へ置く測定用比較を行った。通常設定への反映は行っていない。

|平均時間|元の配置|Device-local配置の試験|
|---|---:|---:|
|要求からConsole Present完了まで|187.914ms|6.780ms|
|GPU描画の全完了区間|185.116ms|1.852ms|
|Runner Renderer全体（共有copyを含む）|185.767ms|2.470ms|
|Console Presenter全体|0.311ms|2.474ms|
|描画準備・asset照合・uniform書込|0.042ms|0.043ms|
|Graph準備・command記録|0.096ms|0.100ms|
|共有copyの記録・submit・Fence待ち|0.204ms|0.197ms|
|全Frame時間p95|202.630ms|17.278ms|

元のGPU描画は全Frame時間の約98.5%。GPU全完了区間は約100分の1、全Frameは約27.7分の1へ下がった。Forwardのみの対照は同じ測定で7.127ms、配置試験側7.023msであり、Consoleや通信経路全体が180msを必要としていたわけではない。

|GPU Passの完了区間|元の配置|Device-local配置の試験|
|---|---:|---:|
|Shadow|0.009ms|0.007ms|
|Forward|0.070ms|0.061ms|
|HDR extract|40.006ms|0.151ms|
|Bloom|16.389ms|0.334ms|
|Authored Post / tone・color|49.197ms|0.271ms|
|FXAA|38.234ms|0.327ms|
|Scale|35.061ms|0.322ms|
|UI / pack|5.883ms|0.181ms|
|Output copy|0.267ms|0.198ms|

元のtype 2は`HostVisibleBit, HostCoherentBit`・非device-local heap、試験のtype 4は`DeviceLocalBit, HostVisibleBit, HostCoherentBit`・device-local heap。中間出力6本は各33,177,600 bytes、計199,065,600 bytes。ダミーBuffer、CPU upload、readback、meshの配置は試験でも変更していない。Vulkanのheap/propertyの実値を保存しており、実バス転送量やGPUキャッシュmiss数は計測していない。

## 測定方法と境界

- Windows x64 / CoreCLR、NVIDIA GeForce RTX 4070 Laptop GPU、同Device UUID / Driver UUID、FIFO。先行測定と同じDPV1を使用し、Bloom/FXAAを有効にした。各caseは2秒warmup＋6秒測定。
- idle入力の固定Tickを1回進めるごとに1Frameを手動同期送信した。元のPipelineは32測定Frame、配置試験は887測定Frame。Forwardは842 / 854測定Frame。通常の64 Hz再生スケジューラとは別の代表計測で、Frame率をSimulation TPSや物理scanout FPSと混同しない。
- CPU時間はStopwatch。GPUは既存QueryPoolの実行したpairだけを描画Fence完了後に取得し、readback/hostの未書込slotを読まない。追加のGPU待機や新規QueryPoolを作らない。
- GPU Passの表は前PassのBOTTOM完了から次のBOTTOM完了までの差分。依存・barrier待ちを含み、Shader単体の占有時間ではない。重複し得るTOP/BOTTOM spanを加算しない。全919測定Pipeline Frameで区間合計と最初のTOP→最後のBOTTOM差が一致し、全Queryが成功した。
- Renderer / PresenterのTotalはprofiling JSON生成・ファイル出力前まで。Server / roundtrip / Publishにはその出力も含む。差分を純粋なIPC時間と呼ばない。FenceWaitsはCPU Phaseの内数として保存し、二重加算しない。
- 元PipelineのServer−Rendererは平均0.521ms、Console往復−Serverは0.439ms、Publish−Presenterは0.876ms。これらはGame/状態検証/プロトコル/log/profiling等を含む合成時間であり、さらに個別化してはいない。
- 配置試験で残るConsoleのdraw Fence待ちは平均2.331ms。Acquire semaphoreやGPU scheduling等を含むCPU待機で、GPU blit単体時間・Present完了時間・scanout待ちとは断定しない。
- 測定中の通常画像readback・CPU画像転送・要求診断bytesは全caseで0。両runの正常producer Renderer計8個・consumer接続計4個はnative live/allocation 0、全NT handle closeを確認した。
- 6秒の局所試験であり、55秒継続、安定60FPS、画素同値、NativeAOT、SDK、他GPU/他Target、clone/CI/正式保存点は今回確認していない。配置試験のp95も16.667msを超えるので安定60達成とは扱わない。先行55秒の未達値を置き換えない。

## 計測前からコードでわかる負荷

1. GPU上の中間演算に、GPU専用メモリを優先しない汎用Bufferを使っていた。今回の実測で非local配置と影響を確認した。
2. GPU表示は表示用blitだけを1080pにする構成ではなく、内部Forwardと全効果も1920×1080にする。256²の約31.6倍の画素を処理する。
3. Bloomは全画素で25近傍を読み、FXAAもbuffer上のbilinearを手動展開する。処理量は多いが、device-local上では今回各約0.33msであり、現状の180ms超の原因として単独で扱わない。
4. Render extentとoutput extentが同じでもScaleを実行する。`packed`は1uint/画素を書き込むが4float/画素分を確保し、約24.9MB余分に保持する。
5. 描画Fence→共有copy Fence→Console draw/Present Fenceを直列で待つ。3 slotは寿命保護であり、複数Frameを同時進行させていない。待機を単純に除去せず、slotごとのcommand/Fence/WSI寿命を設計する必要がある。

Authored Postは事前CookしたCompute ShaderをDispatchする。LLMのIRを毎画素CPU解釈する処理ではない。通常画像readbackも既に省略されている。

## 次の修正の優先順

最初にGPU中間出力、CPU upload、readbackを割当用途で分け、GPU中間出力をdevice-localへ置く。今回のGPUではhost-visibleなdevice-local型も使えたが、それを全GPUの必須条件にしない。一般化にはexplicit tensor診断のstaging転送と、型の非対応時の契約を維持する必要がある。既定動作へ反映する際は実画素・要求時診断・Reload/Disposeの主要経路を確認する。

次に同extentのScale省略とpacked容量の修正。描画thread分離やFrame同時進行は、その後に残るConsole待ちを測って優先する。Bloomの縮小/separable化、RGBA16F化は品質・精度の変更を伴うため、今回の配置修正とは別の候補にする。

## 実装・再実行・原本

`--gpu-game-view-profile`は2caseの代表計測を起動し、`ENGINE_GPU_PROFILE_DIRECTORY`を当該runのtimingフォルダへ設定する。`--gpu-profile-local-buffers`を併用すると、GPU表示Rendererの効果出力だけにdevice-local＋host-visible＋coherentを要求する。対応型がないGPUでは明示失敗する。通常CLIにこの割当を既定適用していない。測定用flagなしでは追加Query取得・メモリ照会・出力を行わない。

```powershell
# Pipeline、入力fixture、固定Shader buildを指定する。出力は必ず新しいworkspace内フォルダ。
.tools/dotnet/dotnet.exe <Engine.DebugConsole.dll> --game-development --gpu-game-view-profile --root <repo> --dotnet <dotnet.exe> --project <Samples.GravityGate.csproj> --runtime CoreCLR --input <input-open.json> --shaders <shaders/a> --development-shaders <development-shaders/a> --pipeline <pipeline.dpv1> --output <new-run>
# 配置だけを変える比較では上のコマンドへ --gpu-profile-local-buffers を追加する。
# 完了した実行原本の局所確認。再Build/GPU実行・原本への追記は行わない。
pwsh -File eng/verify-gpu-frame-profile.ps1 -RunDirectory artifacts/gpu-frame-profile/run-v1
pwsh -File eng/verify-gpu-frame-profile.ps1 -RunDirectory artifacts/gpu-frame-profile/run-v2-local -DeviceLocalBuffers
```

- [集計原本](../artifacts/gpu-frame-profile/measurement-summary-v1.json)
- 元配置: [測定Frame](../artifacts/gpu-frame-profile/run-v1/gpu-frame-profile.json)、[Console結果](../artifacts/gpu-frame-profile/run-v1/report.json)
- 配置試験: [測定Frame](../artifacts/gpu-frame-profile/run-v2-local/gpu-frame-profile.json)、[Console結果](../artifacts/gpu-frame-profile/run-v2-local/report.json)
- GPU raw timestamp・CPU内訳・memoryType/heap: 各runの`timing/producer-<PID>.ndjson`、`timing/consumer-<PID>.ndjson`
- source/buildとGPU/NT寿命: 各runの`build-*`、`connection-*/runner/renderer-evidence`、`gpu-consumer-retirements.json`、`shutdown.json`

locked restoreとCoreCLR buildは成功、NuGet auditはofflineのため今回無効・未確認。実GPU操作とBuildは排他で実行した。正式保存点の受入を追加したものではない。
