# レンダースレッド・Frame別GPU所有の進捗

最終変更37fileとLive／Probe／Sample／ConsoleのProduct hash、同一backendの照合は[工程の最終原本](../artifacts/render-thread-next-completion.json)に保持する。各検査の件数は独立した総数へ合算しない。

2026-10-08。main統合 `095e02a` を基礎とする `codex/render-thread` の追加工程。[初回の所有thread・Live確認](render-thread-progress.md)／[公開C#と所有・完了契約](../spec/render-thread-v1.md)に接続する。Windows CoreCLRで、v2の各48Frame比較、最終guard変更後v3の各16Frame再確認、Temporal拒否候補の回収、Console v2の50確認passed／failed 0まで完了した。各runの結果と性能値を合算しない。

## 現在できること

専用の常駐threadを維持したまま、明示opt-inのstateless fused Deferred＋PostでGPU Frameを最大2件受理する。Frame別のcommand／Fence／Upload資源を使い、GPU queueへ2回Submitした後に最初のCPU完了採用を行う代表経路を確認した。Camera／World／UIと2つのColor Uniformを毎Frame変更しても、同期方式と同じ画像になる。

ゲーム側は引き続き標準C#のScene／Shader／Pass／Resourceを組み立て、所有packetとtyped rendererへ渡す。GPU ownerやALC所有の作者delegateをFrame間で共有しない。`RenderForwardFramePacket.Export()`もMesh・Material・Texture・UI等の可変配列を隔離した新しいcopyを返す。CPUのpacket所有は、実GPU出力成功やHistory採用とは別の契約である。

GPU2は`ENGINE_SHOWCASE_RENDER_THREAD=1`と`ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT=2`の組合せで選ぶ。既定のGPU1を維持する。GPU2初回範囲はfused Deferred＋Postで、同Viewの背景Layerを許可するが、一般Forwardへ一括対応したとはしない。

| GPU2で未対応の要求 | 具体的な診断 |
|---|---|
| History／Motion | `GPU_FRAMES_TEMPORAL_UNSUPPORTED` |
| generated GeometryとそのGPU guard | `GPU_FRAMES_GEOMETRY_GUARD_UNSUPPORTED` |
| `WhenInputsChange`等のRetained cache | `GPU_FRAMES_RETAINED_CACHE_UNSUPPORTED` |
| GPU query profiling | `GPU_FRAMES_PROFILE_UNSUPPORTED` |
| 対応外の描画構成／共有表示なし | `GPU_FRAMES_FUSED_DEFERRED_REQUIRED` |
| 対照用legacy経路 | `GPU_FRAMES_LEGACY_UNSUPPORTED` |

未対応のHistoryやPassを削除してGPU2へ通さない。hostのFrame受理枠はCPU queue admission前に検査し、満杯の`TrySubmit=false`は未受理・ticketなしを意味する。native実行側ではasset cacheの128件上限を割当て前、共有slotとUploadの条件をnative Submit前に検査する。CPU受理後の実行検査で拒否した仕事には失敗ticketを返し、成功receiptを出さない。完了済みFrameのみをCPUで採用し、制御命令・診断・退役では必要な先行Frameをdrainする。Job SystemによるCPU Jobsは別工程であり、本経路の依存条件に加えない。

## v2の確認条件と結果

原本は[summary.json](../artifacts/render-thread-inflight-v2/summary.json)、[CPU結果](../artifacts/render-thread-inflight-v2/cpu.json)。helperは[verify-render-thread.ps1](../eng/verify-render-thread.ps1)、最小の制作例は[stateless Live template](../eng/fixtures/render-thread-stateless-live.cs.txt)。成功済み原本を上書きせず、再確認は新しいoutputへ保存する。

| 確認 | 結果／範囲 |
|---|---|
| CPU production lane | 24確認passed。fake resourceでowner、FIFO、容量、Close、例外、reentrant拒否、非inline完了、packet隔離を確認 |
| 3modeの親検査 | 47確認passed。CPU結果の照合を含むため、CPU24との単純合計を独立した検査総数としない |
| GPU各mode | inline／専用thread GPU1／専用thread GPU2を逐次48Frameずつ実行 |
| 入力条件 | 同じprivate C# source、固定animationStep 1/60、Historyなし、毎Frame Camera／World／UI／2 Uniform更新 |
| 共有表示 | producer 1920×1080、consumer 1440×810の縮小共有Present、各48Frame完了 |
| 通常表示の画像転送 | 全modeでimage readback／CPU画像転送0。明示seq8・seq48 Captureは別に扱う |
| 完了・順序・回収 | Frame上限2、ownerとcallerのthread分離、closed／drain、native／sharing／consumer／ALC回収passed |
| 画像 | inlineを基準にGPU1・GPU2ともseq8とseq48のPNG byte一致 |

CPU laneの例外・Close race・packet isolationはGPU実行の検査ではない。GPUのCamera／UI／Uniform切替とCaptureは、実際の候補構築・描画・共有consumerの出力まで接続した確認である。v2は正常Close経路であり、一般Reload／consumer異常終了／Device lossの全経路を認証した結果ではない。

### GPU2の実観測

| `RenderGpuInFlightObservation` | v2 |
|---|---:|
| Capacity／Pending／PeakPending | 2／0／2 |
| SubmittedFrames／CompletedFrames | 48／48 |
| SubmissionsBeforeFirstCompletion | 2 |
| UploadAllocationBytes | 8,192 bytes |
| UploadBytes | 48,384 bytes |
| OwnerFenceWaits | 0 |

`SubmissionsBeforeFirstCompletion=2`は、最初のCPU完了採用より前に2件のnative queue Submitが行われた証拠である。最初のFenceが物理的に未完了だった瞬間の確認や、2FrameのShaderがGPUで並列実行された証明には使わない。`OwnerFenceWaits=0`も、この非同期Frame経路の待機観測であり、初期候補準備・診断を含むprocess全体のGPU待ち0を意味しない。

GPU2 ownerのnative回収receiptはcreated／destroyed 170／170、submitted／completed serial 51／51、live／allocation 0。producerのpeakAllocationBytesは314,212,608 bytesであり、これはDeferred公開budgetの256MiBとは異なる全ownerのnative台帳値である。consumerは23／23、NT handles 9／9、deviceDestroyed=true。sharing export 9／9、process handles 1／1、outstandingSlots=0。個々のraw receiptは[GPU2 memory-observations.json](../artifacts/render-thread-inflight-v2/gpu-inflight/memory-observations.json)へ保存した。異なるownerや重複し得るreceiptを独立した資源寿命の総数へ合算しない。

seq8のPNGは50,806 bytes、SHA-256 `ffbc233d8f4bbbf4581f0c385ad965c606578683dabe40300d727da41ebd6369`。seq48は55,353 bytes、SHA-256 `9651003559ac7dc3460333070cb7173ba0943ad32e6bafa931e635c114cb0eb4`。原本は[GPU2 seq8](../artifacts/render-thread-inflight-v2/gpu-inflight/consumer/aureole-8.png)／[seq48](../artifacts/render-thread-inflight-v2/gpu-inflight/consumer/aureole-48.png)。

### 短いhost時間の観測

seq16以降から明示Captureを除き、32Frameのowner観測と31件の隣接返信間隔を集計した。GPU query profilingは実rendererのflagで無効を確認した。

| mode | owner実行中央値／p95（ms） | 返信間隔中央値／p95（ms） | host返信throughput（件/s） | 16.667ms超 |
|---|---:|---:|---:|---:|
| inline | 2.6222／4.7953 | 6.1618／7.5388 | 161.029 | 1／31 |
| thread GPU1 | 3.1107／6.1958 | 5.9450／17.1350 | 160.518 | 2／31 |
| thread GPU2 | 4.2816／6.1220 | 5.9676／16.2061 | 163.032 | 1／31 |

owner実行はCPU検査・Upload・Fence完了のCPU観測を含み、GPU stage時間ではない。callerのloop→inputReadyにはqueue／Present backpressureとpollingが含まれ、純Scene制作CPU時間として使わない。返信間隔はhost protocolのreceiptであり、物理scanout／display FPSとは区別する。実行順とCook／driver cacheのwarm状態が差に影響し得る。

この48Frameの軽いfixtureから、高品質の海で安定60FPS、GPU2による有意な高速化、長期Frame pacing改善を主張しない。v2で確定した成果はFrame別GPU資源の所有、2件Submit、出力一致、転送0、正常回収である。

## 新規ゲームtemplateの接続確認

[template v1 completion](../artifacts/render-thread-template-v1/completion.json)で、`gravity-gate-public-sdk-development-v2`のmanifest対象19生成fileとfacadeのexact一致を確認した。Generatorと生成ゲームをCoreCLRでBuildし、両方warnings／errors 0。SourceLock対象83fileの変更／追加0、参照Engine DLLの変更0を確認した。

この検査のartifact内CSprojは既存の最終Sample Engine DLLへbindingして生成ゲームのCompileを確認したもので、正式なSDK exportの実行ではない。元の生成ProjectReference版は`before-binding`へ保存し、参照変更と結果を混同しない。GPU／NativeAOT／SDK全配布／他Targetの認証は含まない。途中のBuild／restore失敗ログもcompletion記載の原本として保持する。

## 失敗原本と最終確認

初回v1はfixtureのDeferred budget既定64MiBのまま1080pを要求し、`DEFERRED_MEMORY_BUDGET`でGPU比較前に停止した。v1の失敗原本を保持する。fixtureは元からStandardHalf／GBufferImageであり、修正はmemoryBudgetの既定64MiB→明示256MiBだけである。エンジンのbudget上限は緩めていない。v2はその修正版の成功原本である。

最終のteardown guardとhost backpressureの変更後、[v3 summary](../artifacts/render-thread-inflight-v3/summary.json)でCPU24／親47確認passed、同sourceの各mode16Frameを再確認した。GPU2はpending peak 2、最初のCPU採用前Submit 2、Submitted／Completed 16／16、Upload allocation 8,192 bytes／累積16,128 bytes、通常画像転送0、画像byte一致、正常回収を維持した。v2の48Frame性能値を最終変更後v3の性能値として扱わない。

v3のbuilt Live DLL SHA-256は`5f6a93261b90b1540ed016382c48a32977e3aee0b5f91b9b2b5e8e49c98ede79`、同ProductのEngine.Rendering.Vulkan DLLは`5164f3e17899d64356b9e4da12e0c8396241896d2e7b8fe80372366654397626`。後続Temporal拒否確認も同じbuilt Liveを使った。

GPU2へのTemporal拒否は、[private fixture](../artifacts/render-thread-temporal-rejection-fixture-v1/README.md)に公開Historyを1つ追加し、[拒否v1 summary](../artifacts/render-thread-temporal-rejection-v1/summary.json)で6確認passed。Production／Probeを再Compileせず、built Liveがprivate C#だけをCompileした。`GPU_FRAMES_TEMPORAL_UNSUPPORTED`、Frame 0、consumer未起動、正常closed、ALC live 0を確認した。拒否候補はnative created／destroyed 137／137、serial 1／1、live／allocation 0、peakAllocationBytes 387,194,496 bytesで、discoveryも正常回収した。候補作成途中の実資源回収をreceiptで照合しており、consumerや通常producerが存在しないだけで回収passedとはしていない。これはGPU2でHistoryを描画できた結果や、既存live版の保持／Reload中の継続確認とは区別する。

## Console v2の確定結果

実Consoleの最初の確認は20確認passed後、Restart時の旧Runner shutdownで失敗した。未Release slot 1件のまま退役しようとし、`GPU_SHARED_RETIRE_ACK_REQUIRED`により374件のnative資源／687,639,168 bytesを保持した。失敗原本を維持し、そのrunを正常回収passedへ書き換えない。旧Runnerを先に終了する順序を修正し、UI側Presenterのimports破棄→exact Release／`gpuDisconnect`→旧client終了へ接続した。

修正後は[Console v2 completion](../artifacts/render-thread-console-v2/completion.json)／[実Console report](../artifacts/render-thread-console-v2/console/report.json)で50確認passed／failed 0。次の範囲を確認した。

| 実経路 | Console v2の結果 |
|---|---|
| 生成と共有表示 | 別processのRunner／GPU owner、実1920×1080 producerとConsole consumer、4 Historyを維持するGPU1構成 |
| 通常Play | 6 Tick、3共有slot、通常表示のimage readback／CPU画像転送0 |
| 必要時診断 | 明示Capture 3回。小さい診断ownerと1080p共有producerの所有・資源観測を区別 |
| 不正Asset | `DEV_PIPELINE_VERSION`の候補を拒否し、旧State／Frame／connectionを保持 |
| staged owned Reload | 同じRunnerでidle候補を常駐GPU ownerへ渡し、共有再接続と旧owner退役を完了 |
| cold Restart | 新Runnerへ2回exact Snapshot復元、同cold scheduleの2画像一致。warm History pixelsは保存対象としない |
| 終了 | 3 Runnerともexit code 0、host closed／Frame・Control queue 0／pending idle candidate 0、保留GPU退役なし |
| 回収 | 4共有producer世代のexport／NT handle、診断・背景ownerのnative、consumerの回収receiptを照合 |

この検査は既存のbuilt CoreCLR productをprivateにコピーして実行し、検査中のRestore／Buildは行っていない。reportの3件の`builds`はfixed-productの準備記録であり、検査中に3回Compileした意味ではない。現在Sourceのinventoryは変更guardとして用い、fixed Productをその場でCompileしたSourceの証明へ置き換えない。

3 Runnerの最終hostはcaller thread 2に対してowner 13／13／14であり、closed=true、terminalFailureなし、待機／実行中Frame・Control 0。4件のproducer sharing receiptはそれぞれoutstandingSlots 0、export handles 9／9、process handles 1／1、remote duplicated／adopted 9／9。共有Frameを持つGPU ownerと小さい診断ownerのnative receiptは、created=destroyed、submitted=completed、live／allocation 0を確認した。保留旧producerを残したままshutdownを成功扱いしない。

[consumer-retirements.json](../artifacts/render-thread-console-v2/console/gpu-consumer-retirements.json)は3 receiptで、最初の累積receiptがReload前後の2共有世代を含む。初回consumerはnative 36／36、NT handles 18／18、後続のcold 2件はそれぞれnative 23／23、NT handles 9／9で、いずれもlive／allocation 0・deviceDestroyed=true。4共有producer世代を4独立consumer寿命と数えず、重複し得る背景／診断のnative観測も総寿命件数へ合算しない。

Console→Runnerの`gpuAdvance`要求／返信は直列IPCであり、GPU capacityは1。専用ownerを分けただけで入力・Simulation・PresentをFrame間でpipeliningした構成にはならない。GPU2未対応の海／TemporalをGPU2へ暗黙に移行しない。今回の短いPlay／Restart確認はConsoleのCPU／GPU overlap、安定60FPS、任意のconsumer強制終了、NativeAOT／SDK／他Targetの認証を含まない。

## 次の依存

1. History／Motion／generated Geometry guard／cacheへ広げる前に、Frame別のpending成功状態、世代、失敗時の旧版保持、候補退役を設計する。単に拒否条件を外さない。
2. Console IPCのFrame要求・返信と入力制作の待ちを計測し、必要なら有界Frame ticketとexact Releaseを跨いだpipeliningへ接続する。
3. Job Systemが統合可能になった段階で、CPUカリング・描画リスト生成をJobsへ移す。GPU所有は常駐threadに残す。

Consoleのexact Release／終了順修正と4 Historyの実Reload／Restart／回収、GPU2 Temporal拒否と候補回収は上記の範囲で完了した。新しい実装変更がない限り成功済みsuiteを繰り返さず、後続の変更した境界だけを検査する。

NativeAOT／SDK全配布／他Target／長期60FPS／LLM制作評価／一般動画品質は後続である。海の品質制作は[参照品質ロードマップ](ocean-reference-quality-roadmap.md)のQ0／Q1／Q2を維持し、この所有・同期工程の数値passedを画質達成の証拠へ置き換えない。
