# 専用レンダースレッド v1

2026-10-08の後続[owner直接完了通知・私有Mesh再利用](render-host-publication-v1.md)を参照する。public Taskの非inline continuationを維持してasync relayを外し、dispatch枠解放後に出版する。typed GPU2のbridgeは成功済みのexact私有Meshを再利用する。以下の初回copy／完了実装を未対応として再開しない。

2026-10-08の追加ではConsoleの専用GPU ownerと、限定したfused Deferredのnative GPU容量2を接続した。初回のFence待ちとGPU複数frame未対応は下記の初回時点の記録であり、最新契約は末尾「Console接続とGPU frames in flight」を参照する。

2026-10-08。main統合 `095e02a` を基礎とする初回実装の契約。専用の常駐threadがGPUを所有し、将来のJob SystemがCPUの描画準備を分担する。`codex/render-thread` で公開APIとLive接続を実装し、Windows CoreCLRの代表経路を確認した。[確認条件・性能・後続](../plans/render-thread-progress.md)。

## 責務

| 実行場所 | 初回の責務 |
|---|---|
| ゲーム／Live host | 入力・Simulation・Scene authoring、現在値の確定、所有した描画packetの作成、Present通信 |
| 専用レンダースレッド | Rendererの生成・変更・Draw・GPU完了の観測・資源回収・破棄 |
| 既存背景lane | 既存契約で許可された候補準備。公開先のownerとlease・revisionの条件を維持 |
| Job System | 後続のCPU準備・カリング・描画リスト生成。GPU所有threadへ完成した入力を渡す |

毎frameのGPU仕事を任意のThreadPool workerへ渡さない。Rendererのowner thread検査を維持し、生成から破棄まで同じ常駐threadで実行する。ゲーム側の公開Shader／Pass／Resource／Historyの組み立て方は変更しない。Render threadは実行と所有の境界であり、海や特定Sampleの専用Pass列を追加する入口ではない。

## 描画packetと所有

Sceneとparameter値は、受理後に呼出側から変更できない所有packetとして渡す。Sceneの可変配列・辞書や作者の現在値をDraw時に読むclosureを共有しない。共有する既存Asset／Packageは、immutableかつ寿命を保つ契約が必要である。Frameの識別、Camera、Motion、現在値、State／Build／Asset／epochの対応を保持し、GPU結果をSimulationへ戻さない。

呼出側の元Scene／値を変更しても受理済みpacketは変わらない。packetを作っただけでGPU出力成功やHistory受理を証明したことにはしない。既存の型・所有・finite・資源依存・budget検査は実行側にも残す。毎frameの全ゲームSnapshot保存や画像readbackを、thread間受渡しのために追加しない。

## 有界キューと順序

- Frameは**既定とLiveでは実行中＋待機中で最大2件**。GPU上の同時実行数ではなく、受理済みCPU仕事の上限である。
- 制御命令の既定上限は32、Closeの受理には別枠1を用意する。Frame・制御・Closeは共通FIFOへ入り、Frameの前後関係をまたいで制御命令を追い越させない。
- `TrySubmit` のfalseは未受理を意味する。受理済みFrameを暗黙に捨てたり、最新Frameで上書きしたりしない。呼出側が空きを待つか次の入力を作るかを選び、未受理のFrameへ成功receipt／History更新を出さない。
- Closeを受理した後は新規の通常仕事を止め、それ以前の受理済み仕事を処理してownerを閉じる。キュー満杯でも終了命令を失わない。owner threadから自分の完了を待つ操作は拒否し、循環待ちを作らない。
- 制御命令にも完了と失敗を返す。GPU ownerや可変内部配列を完了値として外へ返さず、公開契約に従う値または所有コピーを返す。

`RenderThreadHost` の設定範囲はFrame 1～3、Control 1～256。Controlも実行中＋待機中を数える。`DrawCompositionAsync`／`CaptureCompositionAsync` は診断用Controlとして数え、Frame枠には含めない。Closeは停止tokenであり、通常Controlの容量を消費せず、受理済みFIFOを処理した後に閉じる。`RENDER_THREAD_CONTROL_CAPACITY`、`RENDER_THREAD_REENTRANT`、`RENDER_THREAD_CLOSED`、`RENDER_THREAD_TERMINAL` を区別する。Frame満杯・閉鎖・終端・handle退役は `TrySubmit=false` とticket無しになる。完了通知の前に受理枠を解放する。

## 公開C#の入口

|型／操作|契約|
|---|---|
|`RenderThreadHost`|常駐所有者。CreateRendererAsync、BarrierAsync、CloseAsync、Inspect、Dispose|
|`RenderThreadRendererDescriptor`|Shader paths、Pipeline Settings、Plan、cache設定を所有して生成を依頼|
|`RenderThreadRenderer`|opaque ID。GPU objectを返さず、描画・共有・検査・保存・退役を型付き操作で実行|
|`RenderFramePacket`|所有済みRenderSceneFrame、SceneId、正のSequence、最大128件の数値更新。更新列挙を呼出時に完了し配列を隔離|
|`RenderFrameCompletion`|RendererId、共有Frame、Readback観測、受理／実行開始／Fence完了のtimestamp|
|`RenderShaderParameterUpdate`|PassIdと既存の所有済みRenderShaderDefinition。複数Pass更新の全体transactionは保証しない|

公開パラメータ列は取得時にもコピーする。Sceneは既存の私有immutable snapshotを参照し、thread間受渡しのために全Sceneをコピーし直さない。Cook済み製品のfile pathsは呼出側が生成完了後に固定する。読み込む前に外部fileを書き換えれば同じShader製品を保証しない。

```csharp
using var host = new RenderThreadHost();
var renderer = await host.CreateRendererAsync(new(paths, settings, effects, gpuPresentation: true));
var connection = await renderer.ConfigureGpuSharingAsync(consumerPid);
// caller: connectionをconsumerへ送り、handles-adoptedを受信する。
await renderer.ConnectionImportedAsync(connection.Id);
var packet = new RenderFramePacket(scene, sceneId, sequence, parameterUpdates);
if (!renderer.TrySubmit(packet, out var ticket)) { /* 未受理。空きを待って再送する。 */ }
else
{
    var completed = await ticket!;
    // caller: completed.Frameをconsumerへ送り、同connection/slot/sequenceのreleaseを取得する。
    await renderer.AcknowledgeSharedGpuReleaseAsync(release);
}
// caller: 全ticket/Releaseをdrainし、consumer importsの破棄と退役を確認する。
await renderer.DisposeAsync(connection.Id);
await host.CloseAsync();
```

作者側のScene Builder／Simulationの所有thread契約は維持する。GPU命令の非同期化は、作者の変更APIを任意のThread Poolから呼ぶ許可にはならない。LiveはCPU制作を同じcaller threadへ保ち、受渡し境界だけ非同期にする。

完全な接続例は `src/Engine.GraphicsShowcase.Live/Program.cs` と `LiveRenderOwner.cs`。GPUなしの契約確認はPipelineProbeの `render-thread-api-probe`、主要確認helperは `eng/verify-render-thread.ps1` を使う。

## FenceとPresentの完了

初回は既存DrawのSubmit／Fence待ちを維持する。専用threadがGPU待ちを担当し、hostが他のCPU仕事を進められるようにする。複数GPU frameの同時進行、Frame別Uniform／Descriptor／Command Poolの分離は後続である。

Drawの完了receiptはproducer側のFence完了を示す。共有Game ViewのPresent成功、物理scanout、consumerによるslot解放とは別である。共有slotはexact connection／slot／sequence／consumer PIDのReleaseを受けてから再利用し、Release処理もownerの順序管理へ戻す。revisionはhostがpending frameと元のownerへ対応付ける情報で、Releaseのfieldではない。Liveは受信済みexact ReleaseをFIFO Controlとして受理し、最大2件のAck ticketを保持する。通常はメインでAck完了を待たず、次のDrawはそのAckより後へ並ぶ。Reload／CloseではAck完了もdrainする。native側の共有slotは3個を維持する。Fence完了だけで共有slotや旧資源を再利用しない。

Timingはpacket準備、受理待ち、queue滞在、owner処理、GPU待ち、hostのPresent返信待ちを区別する。thread追加だけでGPU時間や60FPSが改善したとは説明しない。通常表示のCPU画像転送0を維持し、明示Captureの費用を通常FPS測定へ混ぜない。

## Reload・ALC・終了

Reload／候補交換／ALC解放の前に、それまでの受理済み描画と関連制御をdrainする。owner queueのdrainはGPU仕事の完了境界で、共有slotの外部Releaseを代替しない。旧Renderer／候補／exportを破棄する前に、該当するPresent／Releaseと接続の退役を既存契約で完了させる。

作者のALCや候補への参照を持つpacket／callback／未完了仕事が残ったままUnloadしない。候補が契約検査で拒否された場合は旧版を保持し、正常なownerで後続命令を実行できる。Native資源の生成・交換・回収は正しいowner thread上で行い、終了時の台帳を確認する。

## 拒否と終端

既存の通常契約拒否は該当する命令の失敗として返し、GPU ownerが正常であればFIFO処理を継続する。成功していないFrameのHistory・metadata・共有frameを成功扱いしない。

GPU poisonはworkerの終端となる。後続の描画を継続せず、未完了仕事へ終端理由を返し、owner契約に沿って回収・終了を観測する。未知のNative失敗を通常の候補拒否へ書き換えない。成功したFence serial、未確認のGPU仕事、正常回収できた資源を区別する。

共有consumerの退役証明が不足する場合はGPU資源を保持し、`ResourcesPreserved` とlive資源の観測を返す。Hostのthreadは終端するため、closed Hostから退役を再試行して回収することはできず、現行ではprocess終了まで未回収になる。Liveは候補とALCの解放を独立処理し、正常回収と未回収を別に記録する。consumerが異常終了しexact Releaseを受信できなかったslotの強制回収は初回に含めない。process死亡を明示確認する専用回収契約を後続で追加する。退役を拒否した結果を成功や通常Presentの解放Ackへ置き換えない。

## 初回の接続と確認

最初の接続先はCoreCLR Live showcase。`ENGINE_SHOWCASE_RENDER_THREAD=1` の明示opt-inで使用し、通常経路を比較のため残す。Console全経路・SDK・NativeAOT・他Targetへの接続は、この初回だけで完成扱いしない。

主要確認は有界FIFO・未受理時の保持・packet隔離・制御とCloseの順序、通常拒否後の継続とpoison後の終端、代表Vulkan Draw／共有表示／Reload／Closeと資源回収。統合前後の画面・時間を同じSource／Product／入力条件で比べる。長期安定60FPS、全旧回帰、全Targetの認証は別工程とする。

## Console接続とGPU frames in flight（2026-10-08の追加）

[この工程の結果と未対応範囲](../plans/render-thread-inflight-progress.md)。同じ公開Shader／Pass／Resource／Historyを維持し、ConsoleのGPU所有と、限定Profileでのnative Submitの先行を追加した。

### ConsoleのGPU owner

`ENGINE_DEVELOPMENT_RENDER_THREAD=1` をConsoleへ設定すると、GravityGate Runnerと対応するdevelopment templateが専用GPU ownerを作る。既定のinline経路は維持する。Simulation、ゲームmodule、authoring、診断rendererはRunnerの従来のcallerで実行し、通常Game ViewのGPU producerだけをownerへ移す。

互換入力は公開 `RenderForwardFramePacket(input, sequence)` で呼出側が所有コピーする。Exportもコピーを返し、元の配列やUI変更は受理済みpacketへ影響しない。既存のMotion identity・instance順・Bindingを保持し、Compositionのない入力へ架空のCompositionを付けない。この経路では既存の完全検査を維持する。

`CreateRendererAsync(DevelopmentPipelinePackage)` と、`PreparedRendererSet.TakeRenderThreadCandidateAsync(index, host)` が生成・候補接続の入口。背景laneで完成した未共有・idleのcandidateをticketで永久ownerへ渡す。**queue受理時にcleanup責任をhostへ移し、native採用成功とは区別する**。受理前の拒否は元のsetが保持し、受理後に別命令のpoisonで採用命令が実行されなくても、hostがticketを保持し終了時に回収する。診断candidateの従来laneは変えない。

旧producerの退役には、exact consumer connectionのimport破棄と全slot Releaseを照合する。Rebuild／Restartの成功候補を受理した後も接続中の旧Runnerを保持し、UI ownerがPresenterのPresentをdrainしてimportsを破棄し、pending exact Release付きのgpuDisconnectを完了してから旧Processを終了する。OpenでControllerを交換する場合も交換前に旧Presenterを退役する。候補失敗時は旧Client／接続を保持する。headless呼出側が接続した旧Runnerの終了を要求する場合も、disconnect前の回収はDEV_GPU_RETIRE_DISCONNECT_REQUIREDで拒否する。失敗時はlive ownerを参照したまま診断へ残す。Disposeが以前の失敗によってno-opになっても、Live／AllocationBytesが0になるまで回収receiptを確定しない。candidate teardown観測は失敗も含み、件数を独立した資源寿命の総数へ合算しない。

Runnerは `renderer-evidence/gpu-render-thread.json` にcaller／owner ID・host終了状態・未採用ticket・candidate回収を保存する。GPU退役ごとのexport／NT観測を保存し、回収できなかったownerは `gpu-unrecovered-owners.json` に記録する。

**ConsoleのIPCは現在も1件ずつ完了を待つ。** threadを移したことだけでSimulationの描画待ち解消やConsoleの複数GPU frame進行を実現済みとしない。4 History付き水面はこのGPU容量1の経路を使う。Captureは必要時のreadbackとして残し、通常表示の画像転送は増やさない。

### native GPU容量2の公開指定

`RenderThreadRendererDescriptor(..., gpuFramesInFlight: 2)` を明示する。既定は1。Liveでは `ENGINE_SHOWCASE_RENDER_THREAD=1` と `ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT=2` を併用する。値1は旧経路を選び、無効な値やthread無しの2は具体的に拒否する。

初回の容量2はGPU共有表示を持つfused Deferred／Postで、History／Motionなし、生成Geometry guardなし、WhenInputsChangeのretained cacheなし、query Profileなし、legacy経路なしに限定する。Forwardへの暗黙変換や、History／独自Passの削除をしない。

| 拒否 | 条件 |
|---|---|
| `GPU_FRAMES_FUSED_DEFERRED_REQUIRED` | GPU共有表示またはfused Deferredがない |
| `GPU_FRAMES_TEMPORAL_UNSUPPORTED` | HistoryまたはMotionを使用 |
| `GPU_FRAMES_GEOMETRY_GUARD_UNSUPPORTED` | GPU生成Geometryのguardを使用 |
| `GPU_FRAMES_RETAINED_CACHE_UNSUPPORTED` | WhenInputsChange cacheを使用 |
| `GPU_FRAMES_PROFILE_UNSUPPORTED` | GPU query Profileが有効 |
| `GPU_FRAMES_LEGACY_UNSUPPORTED` | legacy copy／CPU preparationを指定 |
| `GPU_FRAMES_CAPACITY` | 指定が1～2の範囲外 |

```csharp
using var host = new RenderThreadHost(frameCapacity: 2);
var renderer = await host.CreateRendererAsync(
    new RenderThreadRendererDescriptor(paths, settings, effects,
        gpuPresentation: true, gpuFramesInFlight: 2));
// 共有connectionのimportを確認後、最大2件の所有packetを送る。
// ticketはFIFOのGPU Fence完了後に確定する。consumer Releaseは別途返す。
if (renderer.TrySubmit(packet, out var ticket))
{
    var completed = await ticket!;
    // completed.Frame を共有consumerへ送信する。
}
var native = await renderer.InspectGpuInFlightAsync();
```

### Frame別資源と同期

容量2ではCommand Pool／Command Buffer／Fence／CPU側のupload byte列／mapped staging BufferをFrame別に持つ。slotのFence完了を確認するまで再利用しない。CPU queueだけを2件にした経路と区別し、native QueueSubmit後はownerがそのFenceを待たず次の受理済みFrameを準備する。空きqueueでFence statusをpollし、GPU完了後にmetadataと成功receiptをFIFOで確定する。

大きいG-buffer／Post／transient imageとdescriptorの資源・layoutは共有する。前Frameの全GPU read／writeをFrame開始のmemory dependencyで順序付け、共有Bufferへの値更新はFrame私有のbytesからGPU copyする。重複copyにはTransfer→TransferのWAW依存を入れ、最後にshader利用まで依存を接続する。同じqueueのSubmit順だけをmemory visibilityの証明にしない。[Vulkan同期の公式例](https://docs.vulkan.org/guide/latest/synchronization_examples.html)。

この構成はCPUが複数のnative仕事を先行させるもので、2Frameの同時shadingを保証しない。各FrameにCommandとFenceを用意する設計は[Vulkan公式のFrames in flight](https://docs.vulkan.org/tutorial/latest/03_Drawing_a_triangle/03_Drawing/03_Frames_in_flight.html)を参考にする。

Mesh／Texture／Shader bindingの新規作成・交換は先にnative仕事をdrainしてから行う。累積IDの128件制限は資産を増やす前に検査する。値だけの更新はFrame別uploadへ接続する。複数Passのparameter更新は従来同様、個別の受理であり全体transactionではない。Submit前の失敗後は受理済みShader値を再送し、Inspectの値だけがGPU値より先行した状態を次のFrameへ持ち越さない。

uploadはFrameあたり64MiB、4byte alignmentを明示検査し、slot Bufferをpage単位で必要時に増やして再利用する。通常の画像readbackは追加しない。hostの受理枠はqueued CPU仕事と未完了GPU ticketを合わせて数える。CPU受理枠3／native枠2の場合はowner側でbackpressureし、受理済みFrameを黙って落とさない。

通常のInspect／Capture／Export／数値Control／Barrier／Reload／Retire／Closeは先行native仕事をdrainする。exact shared Release Ackと `InspectGpuInFlightAsync` はdrainせず、別connection／slot／sequenceを解放しない。GpuFailureはpending ticketへ失敗を返し、Frame／Historyの成功を捏造しない。

`RenderGpuInFlightObservation` はCapacity、Pending、PeakPending、SubmittedFrames、CompletedFrames、SubmissionsBeforeFirstCompletion、UploadAllocationBytes、UploadBytes、OwnerFenceWaitsを返す。Pendingは未採用のnative completion件数で、全Fenceが物理的に未signaledかを示す値ではない。SubmissionsBeforeFirstCompletionは最初のCPU完了採用までのSubmit数で、GPU同時shading／Present／scanoutの測定ではない。

### 次に一般化する境界

Historyのscheduled／completed世代・parity、前Frame Motion／appearance／Binding、生成Geometryのguard結果、retained Computeの成功receiptをFrame別に予約し、完了成功だけを権威ある状態へcommitする。これが海の4 Historyを容量2へ接続する次の前提となる。続いてConsoleの要求／返信を有界の非同期ticketへ分ける。どちらも今回の専用owner接続だけで完成済みとしない。

## History／Motionを含むGPU2とConsole非同期（追加工程）

上記の初回GPU2制限と各確認結果は、その時点の履歴である。今回の実装はfused Deferred／Postの共通経路でHistory、Motion、generated Geometry guard、Retained Compute cacheを容量2へ拡張する。query profiling、legacy比較経路、一般ForwardへのGPU2は引き続き具体的に拒否する。Plan／Shader schema、保存上限、Historyの2面、公開C#制作の契約を維持する。

### Frameの予定と成功

native QueueSubmitの受理後、次Frameの準備に使うHistory parity、Motion、appearance、Binding、Compute世代を私有の予定状態へ進める。公開のValid／Frames／世代は、FIFOのFence完了と当該FrameのGeometry guard成功後だけ更新する。Frame2がFrame1の受理済み出力を読むことは、Frame1を成功認定したことを意味しない。

Historyの2面はAからB、次にBからAと使う。同一queueの全Frame境界barrierで読み書きを順序付けるため、全画像の3重化は行わない。GPUのFrame本体は順序を維持し、CPUは次Frameの作者処理と提出を先行できる。2件pendingや最初の完了採用前の2Submitを、GPU shadingの同時実行と呼ばない。

各native slotはCommand／Fence／owned uploadに加え、Post Descriptor pool／setsと各Geometry streamの16-byte guard readbackを持つ。空いたslotだけを再bindし、pending commandのDescriptorを更新しない。guardの共有Flagは次Frameで再利用できるが、CPUが読む結果はslot別である。ComputeのUniform／View／Producer世代はFrame別receiptへcopyし、完了時に現在の可変Pending値を読み直さない。

Camera cut、appearance変更、Run／Build／Asset／epoch変更、時刻巻戻し等は、予定状態に対して検出する。先行Frameをdrainして同期Resetを実行する。通常のCamera移動と明示History clockの更新はResetを要求しない。Captureや資源置換も必要な先行Frameをdrainする。

Submit前の失敗は未提出の準備を破棄し、成功状態と先の受理済み予定状態を保持する。Submit後のguard失敗はownerと後続ticketを失敗にし、新ownerが必要となる。公開の最後成功receiptは保持するが、既に上書きされたGPU History pixelの同owner内復元を保証しない。consumerへ未出版の失敗slotを成功Frameとして渡さず、未確認のReleaseを捏造しない。import済み共有資源の退役証拠が不足するterminal経路はprocess exitまで資源保持と報告し、通常Closeの全回収とは区別する。

`RenderGpuTemporalObservation`／`InspectGpuTemporalAsync()`はdrainせず予定と完了のFrames／Tick、History世代／parity、guard receipt bytesを観測する。`RenderFrameCompletion.Temporal`は完了ticketに添付するowned小receiptである。Close後の`TerminalTemporalState`もGPUへアクセスせず最後のCPU状態を確認できる。これらの診断は画像転送ではない。

### Frameに付随する数値更新

`RenderForwardFramePacket(input, sequence, uniformUpdates)`の`RenderShaderUniformUpdate(PassId, Values)`は、辞書とfloat配列をcallerで深copyする。Exportも別copyを返す。ownerはそのFrame直前に更新し、GPU用のbytesをslotへ保持する。通常Time更新を毎Frameの制御命令にするとdrainするため、この入口を使う。pass更新は個別の受理であり、複数passの原子的候補交換とは区別する。ShaderやResource構成の変更は既存の完全候補検査／交換を使う。

### Consoleの受付と完了

`ENGINE_DEVELOPMENT_RENDER_THREAD=1`と`ENGINE_DEVELOPMENT_ASYNC_GPU=1`で、対応するfused Deferred packageのConsole経路を選ぶ。既定の同期経路は維持する。package作成とstaged idle candidate採用は`gpuFramesInFlight: 2`を指定し、未対応の構成を暗黙にGPU1へ落とさない。

- `gpuSubmit`はowned Scene／Frame packetの受付を返信する。RunnerのSimulationはその受理時に確定し、次のSceneを準備できる。GPU失敗後のSimulation巻戻しを偽装しない。
- `gpuComplete`は最古ticketだけをpoll／waitし、元Submitのrequest／Frame sequence／connectionと照合した完成State＋Frameを返す。受付時のStateと表示中の完成Stateを分離する。
- 最大2枠は、pending GPU ticketと完成済み・未ReleaseのFrameを合わせて数える。exact connection／slot／sequenceのReleaseがownerで受理されるまで枠を保持する。
- wireのrequest／reply自体は直列のままである。定常UIはGPU待ちを非同期Taskで行い、1msごとのState返信／ログpollを増やさない。
- Pause／Snapshot／Capture／Asset Reload／Restart／Closeは、ticket完了、Present、exact Releaseをdrainする。制御FIFOは32件で、古いconsumerのimportを破棄してから旧Runnerを退役させる。
- Window Closeはまだwireへ提出していないUI操作を取り消す。受付済みwire／native制御とFrame ticketの完了・退役は省略しない。

実測の範囲、失敗原本、Product hashと次の工程は[追加工程の進捗](../plans/render-temporal-inflight-progress.md)へ記録する。短時間の海／Console確認を、安定60FPS、scanout、全SDK／NativeAOT／他Targetの認証へ拡張しない。

## 遅い透明 layer と View History の GPU2

明示的な容量2の fused Deferred に、背景の後で合成する Premultiplied／Sorted alpha layer と View reset scope の History を追加する。透明 layer の固定 descriptor は共有し、frame 毎に変わる upload／effect descriptor は既存の slot 所有を使う。共有 scratch と各 image の使用は前後の全 frame 境界 memory dependency で順序付ける。通常の有限性・geometry guard・所有権・資源予算は維持する。

View scope を含む plan では、History の2面と直前 frame の読み取り、reset の範囲・順序、最後の成功状態を保つため、次の native frame の記録前に先行 frame を drain して guard を確認する。CPU 側では複数 packet を受理できるが、この構成では native の2 frame 先行を主張しない。View scope がない History は従来どおり native 2 submission を先行できる。候補の構築失敗は現在の owner を交換しない。GPU submit 後の terminal failure と別候補の拒否は前節の契約のまま区別する。

明示の GPU profiler は引き続き `GPU_FRAMES_PROFILE_UNSUPPORTED`、透明 Temporal は `SCOPED_HISTORY_FORWARD_GPU1_REQUIRED`、GPU2 中の shader 差替えは `COLOR_SHADER_REPLACEMENT_GPU1_REQUIRED` で拒否する。既定は GPU1 のままであり、GPU2 の選択を暗黙に行わない。

制作側の最小例（`view` は `Deferred` が返す View、`opaque` はその後段の色、対象 selection は事前に用意する）：

```csharp
var history = c.Resources.History("viewHistory");
c.Resources.HistoryResetScope(history, RenderHistoryResetScope.View);
// resolved は直前 history を参照して組み立てた Color 出力。
c.Resources.StoreHistory(history, resolved);
var composed = c.PremultipliedLayer("transparent", resolved, view.Depth, selection);
// 必要な premultiplied layer capability を Target profile に明示する。
```

完全な executable fixture は `src/Engine.Rendering.PipelineProbe/Gpu2ViewLayerChecks.cs` を参照する。

## CPU Job System と host 診断の接続

2026-10-08、immutable Mesh のコピーと Deferred culling を共通 CPU Job System へ接続した。公開 `RenderCpuJobOptions`、worker所有／join／失敗の契約と scalar timing の読み方は[Render CPU Jobs v1](render-cpu-jobs-v1.md)。既定 worker0 の inline を維持し、Vulkan と History commit は専用 render owner に残す。同条件の6000通常frame比較は[host／Present進捗](../plans/render-host-tail-progress.md)で判定する。初回GPU2／Consoleの成功済み工程を未着手として再開しない。

## Default Forward と画像 UI の GPU2

`RenderThreadWindowPresenter.CreateDefault(window, paths, new RenderWindowPresentationOptions())` は default Forward の shader paths を専用 owner に渡し、共有 local-window と native frame capacity 2 を明示選択する。従来の `ForwardRenderer.CreateDefault`／同期 `CreateWindowPresenter` は維持する。新規 skeleton template は GPU1／FIFO を既定とし、生成 game の第三引数 `--gpu2` で GPU2 を明示選択できる。window を破棄する前に受付済み frame を drain する。非対応 profile・legacy・透明 Temporal 等の診断と GPU1 への暗黙代替禁止は維持する。

各 frame slot は command／Fence／owned upload と必要な timestamp query、画像 UI 頂点 buffer を持つ。各 frame の Forward 描画、sRGB view の画像 UI 合成、shared publication は同じ提出・Fence で順に記録する。共有 image・buffer は frame 境界 memory dependency と転送依存で順序付ける。画像 UI の texture／descriptor は内容ごとに immutable とし、集合が変わる場合は先行 frame を drain してから退役・作成する。pending frame が使う descriptor を更新せず、texture の退役をその frame の Fence より早く行わない。通常の画像 readback は追加しない。

`RenderWindowPresentationOptions.PresentMode` と同期 `CreateWindowPresenter(window, mode)` は FIFO（既定）／Mailbox／Immediate の明示要求を受け付ける。consumer device／surface の対応方式を swapchain 作成時に照合し、非対応は `GPU_PRESENT_MODE_UNSUPPORTED`、未定義値は `GPU_PRESENT_MODE_INVALID` で拒否する。選択方式は Present 観測に記録し、失敗を FIFO に黙って代替しない。source copy の exact Release、present fence による resource 退役と物理 scanout は引き続き別の事象である。

package 型 presenter は RenderWindowPresentationOptions.OverlayShaders で image overlay shader を明示的に受け取る。同期 GPU1 は CreateGpuPresentationRenderer(UiOverlayShaderPaths) を使う。shader を渡さない既存 package と保存形式は変わらず、非空 overlay は既存の具体的診断で拒否する。

local window の `WaitForFrameSlot()` は window owner が入力受付・simulation より先に呼ぶ。最古の producer Fence が完了済みなら満杯前でも Present／exact Release し、満杯なら最古の完了を待つ。1呼出しで最大1件、予約や frame の破棄は行わず、失敗は呼出元へ伝える。FIFO で present ID／present wait が両方使える場合、完了済み frame の前に直近の ID を、その Present を出した時刻から 25 ms（60 Hz の 1.5 周期）まで待つ（実際の戻りは実装依存で指定時間を超える場合がある。J7 で呼んだ時からの 16.67 ms を改めた）。提出 1 つに `WaitForFrameSlot()` は 1 回とする（2 回呼ぶと FIFO の間隔が短い間隔と 33 ms に割れる）。timeout は数え、使用不可は `Observation().PresentWaitStatus` に明示して bounded FIFO を保つ。これは物理 scanout 時刻や全 frame の遅延を保証しない。
