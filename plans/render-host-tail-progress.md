# 海GPU2の長めhost／Present計測

2026-10-08の後続で[直接通知・私有Mesh再利用](render-host-publication-progress.md)を追加した。本資料のJobs0／2比較と以下の「残る優先工程」は当時の履歴として維持し、次の現在地は後続資料を参照する。成功済みCPU Jobs／GPU2／Console工程を未着手として再開しない。

2026-10-08、`codex/render-thread` の `82aafe3` を基礎とする工程。[Temporal GPU2・Consoleの確定結果](render-temporal-inflight-progress.md)に続き、host返信の外れ値を切り分け、任意のCPU Job準備をrender ownerへ接続した。既存C#のTidal Cove、fixed step 1/60、GPU容量2、true NoProfile、producer1920×1080／従来consumer1440×810の共有表示を維持する。**CPU Jobは実行・所有・画像一致を確認したが、2回の長め比較でJobs0／2の性能順位が逆転し、高速化・安定60は認証しない。** Job無効を既定のまま維持する。過去48Frameの77.349FPS、初回基準計測、各比較の結果を合算しない。

## 条件と観測境界

[専用helper](../eng/measure-render-host-tail.ps1)はbuilt CoreCLRの固定Live productとShaderを受け、Build／Restoreを行わず逐次起動する。通常測定6000Frame、warmup120Frame、末尾診断用1Frameの計6121を基本とする。seq8と最後のCaptureは測定区間外へ置き、Captureとその直後のreply intervalを統計から除外する。測定seq121〜6120は6000Frame／5999通常reply intervalで、600Frameごとの窓と最大30外れ値を保存する。入力／Camera／Historyの進行を止めたり、producerの追加DrawでCaptureしたりしない。

初回は`-BaselineOnly`、`ENGINE_RENDER_CPU_JOBS=0`。Liveの2件FIFOとconsumerの描画方式は別であり、現在のconsumerは`SharedGpuPresenter.Present`の**同期1 context**である。`ENGINE_SHOWCASE_PIPELINED_PRESENT=1`だけではconsumerを`PresentPipelined`へ切り替えない。初回のconsumer費用は主な外れ値より小さかったため、この工程ではconsumerの方式を変えず、同製品・同SceneのCPU Job System無効／2 workerを逐次比較した。最終run後半ではcopy Fenceにも外れ値が現れたため、初回だけからconsumer全体を常に小さい費用と判断しない。

`ENGINE_SHOWCASE_FRAME_TIMINGS=1`と`ENGINE_RENDER_FRAME_TIMINGS=1`で、小さいscalar時刻だけを既存owned completion／consumer replyへ付ける。FrameTimingは明示最大16384件で有界、capacityと捨てた観測数をreportへ保存し、測定helperは全6121件／drop0を要求する。ゲームLoop中の毎Frameファイル出力、新しい画像／tensor転送、GPU queryは追加しない。true NoProfileは実rendererの状態で確認する。

| 区間 | 読める費用／限界 |
|---|---|
| ready presentation pump／容量backpressure | 先行completion送信、consumer reply処理、exact Releaseと2枠の待ち。入力制作時間にまとめない |
| watcher | 定期Fingerprint／request検出。通常runはSource不変で候補Compileが無い |
| 入力制作開始→InputReady／Submit開始→戻り | C# Sceneと値更新の制作、immutable packet受理。LoopStart→InputReady全体を制作CPUと呼ばない |
| owner開始→AssetsReady→Prepared→native Submit戻り | owner queueと資産／Frame検査、Motion／Deferred／culling／uniform／Compute reuse準備、command記録とQueueSubmit呼出しを分ける |
| native Submit戻り→Fence観測→completed | native queue／実行とhost poll・schedule遅延、guard／commit。GPU timestampによるShader時間ではない |
| completed→送信開始→Write／Flush完了 | Main側の採用・待ちとpipe送信費用 |
| consumer受信→Present→診断→UI／reply準備 | consumer内の処理。別processの絶対時刻を引き算せず、consumer自身のFrequencyでdurationにする |
| consumer native context／Acquire／record／Submit／QueuePresent／copy Fence／retirement | swapchain取得・native呼出し・copyとmaintenance1資源退役待ち。物理scanout完了を示さない |
| producer readLine→decode／reply→Ack要求→owner Ack完了 | JSON decode、Mainがreplyへ戻るまでの遅延、ownerへのexact Release通知 |

Frameを跨いでこれらの区間は重なる。足し算で全process wall時間や独立GPU時間にしない。GCはLive Loop開始／終了のGen0〜2と総割当観測、各入力Loopのcollection差分を保存する。同じprocessの別threadによるcollectionが同時に含まれ得るため、特定処理をGCの発生源と断定しない。

## 判定と証拠

通常replyのp50／p95／p99／最大／16.667ms超、各phaseの同統計、窓ごとの変化、対応する最大30Frameを`analysis.json`へ保存する。percentileはnearest rank。時刻の揃った同sequenceを対応付け、単に平均FPSが60を超えたことを安定60の認証としない。実物理scanout、任意長距離Camera／海の画質、NativeAOT／SDK／他Targetは別工程。

各runのraw `live.json`、consumer Capture、正常Native／NT／ALC回収receiptを保持する。Source fingerprintは同じ作者構成の照合、起動前後DLL／JSON hashは固定製品の照合であり、current source inventoryをその場の全Source Compile証明としない。ownerごとのnative peakを合算して同時process容量にせず、失敗原本も残す。

## 初回基準計測

- 初回計測用Live Build: 担当ownerの25.25秒、警告0／error0。
- 初回baseline: [summary原本](../artifacts/render-host-tail-baseline-v1/summary.json)、[phase／窓／外れ値](../artifacts/render-host-tail-baseline-v1/jobs0/analysis.json)、[Live原本](../artifacts/render-host-tail-baseline-v1/jobs0/live.json)。12確認passed／failed0、6121 Publish／Present、測定6000Frame・5999通常reply interval。FrameTiming容量6121・保存6121・drop0。
- GPU2はpeak pending2、Submit／Complete6121、owner Fence wait0。4 Historyはすべて世代1／6122frame、Motionのscheduled／completed6122、Camera6120変更。通常画像転送0、ALC0、host closedを確認した。
- 正常回収はproducer687／687・live0／allocation0、discovery76／76、consumer23／23・6121Submit／Complete・NT9／9、export9／9・outstanding0。producer peak872,717,504bytesとconsumer peak34,836,480bytesはそれぞれの台帳であり、独立した寿命総数や同時容量へ合算しない。
- 初回製品はJob System接続前で`CpuJobs`属性を持たない。Jobs0条件を明記し、この原本を新serviceの実使用確認としない。旧reportの説明文に残っていた「4096」「consumer時刻無し」は次製品の説明文で訂正した。初回の実容量・保存数・時刻欄は上記の原本で確認する。

| 初回baselineの区間 | p50 ms | p95 ms | p99 ms | 最大 ms |
|---|---:|---:|---:|---:|
| 通常reply interval | 12.1026 | 15.0755 | 16.8012 | 30.4230 |
| 入力制作 | .6498 | 2.0740 | 3.7561 | 8.4235 |
| watcher | .2689 | 1.2427 | 2.2478 | 8.9521 |
| owner資産／Frame検査 | .8965 | 1.9938 | 3.9902 | 16.6596 |
| owner Motion／Deferred等準備 | .8725 | 1.9326 | 3.6704 | 9.5343 |
| consumer全体 | .6619 | 1.3074 | 2.3708 | 3.3154 |
| Present retirement待ち | .0038 | .0115 | .0237 | .2416 |

通常replyの16.667ms超は64／5999 interval。600frame窓の平均intervalは11.827〜12.868msで、最後の窓もp95 15.9225msだが最大27.7718msが残る。GPU timestampを採らない条件のnative Submit→Fence観測はp50 18.0805ms／p95 21.4897msであり、2frameの進行が重なるためreply intervalやGPU Shader時間と同じ量ではない。

最大replyのseq5441ではwatcher8.9521ms、入力3.5597ms、owner資産7.8033ms／準備5.2309msが同時に増えている。consumerは1.7873ms、retirementは.0034msで、この代表runの主な遅延をconsumer退役待ちとして説明できない。まずowner CPU準備とMainのwatcher／入力制作を対象にする。各区間は重なるため合計による因果分解は行わない。

Live Loop開始〜drain終了の総割当増分は15,981,397,360bytes、Gen0 908／Gen1 885／Gen2 369。測定6000Frameだけの量ではなく、warmupと診断・drainを含むprocess全体の観測である。大きな割当とcollectionは次の削減候補だが、seq5441の入力Loop内collection差分は0であり、今回の観測だけで最大遅延をGCの停止と同定しない。

## Job接続と最終比較

Liveは公開`RenderCpuJobOptions`へ`ENGINE_RENDER_CPU_JOBS=0/2`を渡し、閉時のowned `TerminalCpuJobs`をreportへ保存する。helperは実WorkerCount・owner一致・閉状態・失敗0、Jobs0のinline／job無し、Jobs2の実ParallelRuns／JobBatchesとowner外worker IDを照合する。Job counterにはsetup／discoveryも含むため、測定frameだけの仕事数としない。ownerだけがVulkan・cacheを扱い、CPU workerは私有入力・独立した出力範囲を処理してjoinする。大きいMesh copyは1 Meshずつのbatch、cullingは明示instance batch／閾値を維持する。

私有immutable MeshのBuildFrameでの重複copyを削減し、登録／Export／RenderInputのcopyと旧Frame保持を維持した。[最終focused CPU v3の原本](../artifacts/render-cpu-jobs-api-v3/report.json)は最終built製品で40確認passed／failed0、GPU未要求。0／1／2 worker、exact出力・私有copy、閾値・容量、失敗drainと次graph、実overlap・worker joinを確認した。[CPU v2の原本](../artifacts/render-cpu-jobs-api-v2/report.json)は前buildの40確認として保持する。artifact pathを変えた再CompileでCore／Rendering／Probeの製品hashが一致しなかったため、同じCPU sourceという説明だけで最終製品の実行証拠へ流用せず、focused CPU40だけを追加した。旧GPU／Console suiteは再実行していない。

- 比較v1: [summary](../artifacts/render-host-jobs-comparison-v1/summary.json)と各`analysis.json`を保持、30確認passed／failed0。
- 最終比較v2: [summaryと製品hash](../artifacts/render-host-jobs-comparison-v2/summary.json)、[Jobs0の分析](../artifacts/render-host-jobs-comparison-v2/jobs0/analysis.json)、[Jobs2の分析](../artifacts/render-host-jobs-comparison-v2/jobs2/analysis.json)、[Jobs0 Live原本](../artifacts/render-host-jobs-comparison-v2/jobs0/live.json)、[Jobs2 Live原本](../artifacts/render-host-jobs-comparison-v2/jobs2/live.json)。30確認passed／failed0。同じbuilt product内でJobs0→Jobs2を逐次実行し、各6121 Publish／6000通常Frame・5999 intervalを保存した。
- v1の後、計測追加時に欠落した`PreparePipelinedPresentation(contextCount)`呼出しをレビューで復元し、最終製品をbuildした。v1の同期1 contextはその経路を使わないが、v1原本を置き換えず最終製品のv2を別に残した。
- 最終CoreCLR Buildは担当ownerのLive30.97秒／Probe41.40秒、各警告0／error0。locked Restoreは`PublishAot=true`のlock契約、後続CoreCLR Buildは`PublishAot=false`で行った。先行したfalse Restoreの`NU1004`、system .NET8での起動失敗はエンジン検査が実行されていない準備失敗であり、原本を保持してCPU／GPU検査のfailed件数へ加えない。

| run／worker数 | 通常reply throughput FPS | reply p95 ms | p99 ms | 最大 ms | 16.667ms超／5999 |
|---|---:|---:|---:|---:|---:|
| v1／0 | 77.1080 | 16.4759 | 20.9387 | 42.5592 | 272 |
| v1／2 | 72.9921 | 17.0707 | 25.0327 | 40.7329 | 363 |
| 最終v2／0 | 62.9842 | 32.3598 | 49.6952 | 114.2983 | 1463 |
| 最終v2／2 | 65.9093 | 18.2787 | 20.0515 | 39.7002 | 1177 |

v1ではJobs2が遅く、v2ではJobs0の後半に大きい外れ値が増えて順位が逆転した。v2のJobs0は600frame窓の平均intervalが先頭11.6279msから末尾23.5343msへ増大し、Jobs2は14.8818〜15.4879msで推移した。単独の良い窓やv2だけを選んでJobによる高速化とはしない。いずれも通常replyの16.667ms超が残り、GPU時間・物理scanout・安定60の証明ではない。

最終v2のJobs0は実WorkerCount0、inline12,244／parallel0／worker ID無し。Jobs2は実WorkerCount2、owner4に対してworker5／6、parallel6,122／batch24,488、inline6,122、失敗0、Closedを確認した。copy6,122回／24,488 Mesh／83,834,668 vertex、culling6,122回／379,564 instanceは両者一致。今回のJobは4 Mesh copyで実使用され、cullingは閾値によってinlineだった。worker IDとbatch数は実行の証拠であり、この海の全準備が並列化された証拠やGPU並列Shader実行の証明としない。

最終v2の両runはSource hash一致・起動前後製品hash不変。GPU2はpeak2、Submit／Complete6,121、最初のCPU採用前Submit2、残りpending0、owner Fence wait0。4 Historyはすべて世代1／6,122frame、scheduled／completed History・Motion6,122で一致し、Camera6,120変更、通常画像転送0を維持した。seq8／6,121のPNGはJobs0／2でbyte一致（969,932／893,842bytes、hashはsummaryへ保存）。Captureは通常測定区間外で、追加producer Drawは行っていない。

最終v2の各runはproducer687／687・live0／allocation0・serial6,140一致、discovery76／76、consumer23／23・6,121 Submit／Complete・NT9／9、export9／9・process handle1／1・remote9 adopted9・outstanding0、ALC0、host／CPU service Closedを確認した。producer peak872,717,504bytes／consumer peak34,836,480bytesを台帳ごとに保持する。GPU2のUpload常駐24,576bytes／guard32bytesは既存GPU2と同じで、新しいHistory面を加えていない。

| processのLoop開始〜drain終了 | 総割当増分 bytes | Gen0 | Gen1 | Gen2 |
|---|---:|---:|---:|---:|
| 初回基準 | 15,981,397,360 | 908 | 885 | 369 |
| v1／0 | 11,338,723,952 | 725 | 720 | 188 |
| v1／2 | 11,356,071,584 | 728 | 716 | 189 |
| 最終v2／0 | 11,345,920,792 | 725 | 716 | 187 |
| 最終v2／2 | 11,360,973,056 | 728 | 718 | 189 |

新製品の総割当は初回比で約29%少ない。私有Meshの重複copy削減を含む製品変更後のprocess観測で、Jobだけの削減効果、通常6000Frameだけの量、特定処理の割当profileとはしない。Jobs0／2の総割当は近く、Job有効化だけで割当を減らした結果ではない。Gen2の停止時間や外部CPU／GPU負荷・温度は今回直接測定していないため、外れ値の原因として断定しない。

## 残る優先工程

最終v2のJobs0最大seq4,874はreply114.2983ms、roundTrip93.6046ms、consumer Present37.9222ms／copy Fence37.5835ms、retirement.0090msだった。同runのcompleted→sendは全体最大85.6932ms／p99 29.1412msで、native完了からTask伝達・Main採用・送信へ戻る待ちも残る。v1の最大replyでは同区間19.8225／25.3593msに対しconsumerは.4455／.4139msだった。したがって単一のconsumer待ち／OS wakeだけで全外れ値を説明せず、process間伝達・host採用・copy Fenceを分けて扱う。

最終v2のJobs2最大seq2,109はwatcher9.9773ms、owner資産8.7672ms／準備7.5984ms、consumer1.4131ms。退役待ちのp95はv2 Jobs0 .0109ms／Jobs2 .0143msで、consumer2 context化をまず性能改善策として採用する根拠は不足する。

1. native完了→ticket通知→Main採用→送信、reply→exact Ackを短い区間へ分け、遅い窓のhost伝達・採用待ちを調べる。既存の有界scalar観測を使い、GPU時間と区別する。
2. 依然約11.35GBあるprocess割当の発生源を限定して調べ、私有Frame／pack／候補の所有・旧版保持を維持した再利用を進める。GC停止との因果は追加証拠で判断する。
3. Main watcher／入力制作とowner資産／準備のCPU外れ値、consumer copy Fenceの外れ値をそれぞれ調整する。Jobは既定0のまま、仕事量とbatchを適切に選べる一般APIとして残す。

今回のhelperはparser errors0、集計は計測区間外で数秒だった。Frameごとの数値変換と各phaseのsortはあるが、大きなO(N²)分析はなく、集計をGPU停止時間と扱わない。最終の[completion・製品hash](../artifacts/render-host-jobs-comparison-v2/completion.json)、[Source inventory](../artifacts/render-host-jobs-comparison-v2/source-inventory.json)、[準備失敗のtool出力からの記録](../artifacts/render-host-jobs-comparison-v2/preparation-attempts.json)を保存した。inventory927ファイルの照合を、全projectのCompile／回帰認証へ読み替えない。

初回GPU2／4 History／Console ReloadとCloseの成功済みsuiteは再実行せず、今回の計測とCPU Job Systemの境界だけを追加する。海の見た目は[参照映像の品質ロードマップ](ocean-reference-quality-roadmap.md)に従い、性能の数値検査と区別する。
