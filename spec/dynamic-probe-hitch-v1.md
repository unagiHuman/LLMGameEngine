# Probe更新とGPU候補交換の停止時間削減

2026-10-06追記: [Console／共有Game ViewとCache・遅延計測](development-probe-background-v1.md)を追加。以下のoffscreen限定は本APIの境界で、共有producerの段階準備は新しいPreparedRendererSet契約へ接続する。

2026-10-06。同期の[分割更新](dynamic-probe-update-v1.md)を維持し、標準C#から背景Capture・所有GPU候補の準備と採用を選べる入口を追加した。測定条件と残るDraw遅延は[進捗](../plans/dynamic-probe-hitch-progress.md)を参照する。

## 公開境界

`DynamicProbeBackgroundUpdate`は、Sourceの私有snapshot・費用・payload上限を呼出し側で検査した後、専用thread上で既存`DynamicProbeUpdateJob`を作成する。Setup、6面HDR／Depth Capture、CPU積分、Visibility、完全AssetのFinalizeとnative回収をすべて同じworker ownerが行う。`workerSlice`の全stage作業数は正とし、進まない予算は`DYNAMIC_PROBE_BACKGROUND_PROGRESS_BUDGET`で拒否する。

`Inspect()`は変更不可の観測値を取得し、待たない。`Completion`は結果作成に加えてCapture ownerの回収と背景lane解放までを表す。`Complete()`はReadyかつCompletion完了時だけ完全世代を返す。`Dispose()`は取消要求だけを送り、threadをJoinしない。実際の終了・回収はCompletionと最終Inspectで確認する。既存のHDR／Depth readbackとCPU積分はworker内に残る。

`RenderAuthoringJob.PrepareProbeUpdate`は、現在のSourceとexpected Revision、Material defaultの上書きを検査し、受理済み値のsnapshotを取る。snapshotのTPB保存、Probe／Visibilityの全明示pathへの反映、新Rendererの初期化、従来と共通の全GPU有限性検査をworkerで行う。候補失敗は旧Renderer・warm History・Archiveを変更しない。

`TryCommitProbeUpdate`はSourceとRevisionを再検査し、準備済みの候補を採用する。準備中に受理値が変わった場合は`PIPELINE_REVISION_CONFLICT`で拒否して再依頼する。同期APIの採用直前rebaseとは異なり、背景APIは準備開始時の受理値を固定する。連続Source変化の最大age／遅延許可政策は未実装。

一般の所有packageにも`PipelineDevelopmentSession.PrepareOwned`／`TryCommitPrepared`を提供する。`PreparedPipelineChange.Inspect`はPreparing／Ready／Committed／Rejected／Canceled／Failedと準備・回収wall時間を返す。Commitの`PipelineApplyResult.PreviousTeardown`は非同期回収のためnullで、最終receiptは`PreparedPipelineChange.Completion`完了後のInspectから取得する。ReadyでDisposeした候補は採用できない。

## 所有と費用

背景laneはprocess内で一つ。Capture、候補準備、採用後の旧Renderer破棄まで排他的に保持し、二重開始は`RENDER_BACKGROUND_BUSY`、同Sessionの未終了候補は`PIPELINE_CANDIDATE_BUSY`で拒否する。作者の通常Drawは継続できる。Queueのpriority／intervalは従来の明示Advance契約のままで、この背景laneとの自動scheduler統合は別工程。

Rendererは私有Device／資源を持ち、同じRendererを二つのthreadから操作しない。candidate検証後と旧Rendererの採用境界で、完了済みFence・正常owner・非共有・非Present・非profile状態を検査する。一回だけ使える内部ticketでidle ownerを渡し、旧Rendererはworkerで破棄する。[Vulkanの外部同期](https://docs.vulkan.org/guide/latest/threading.html)に従い、host操作を重ねない。

この経路はoffscreenの`PipelineDevelopmentSession`向けである。共有slot／GPU Present／profile中のRendererは`RENDER_OWNER_TRANSFER_NOT_IDLE`で具体的に拒否する。Console／watcher／共有Game Viewの接続は別工程。同じ更新では表示ownerと私有Captureまたは候補ownerが一時的に共存する。lane数の上限は全SessionのVRAM上限ではなく、従来のstaging予約もnative／driver／表示VRAMを含まない。

成功時は新RendererのHistoryを採用する。旧warm Historyの移送は行わず、候補検証前はcoldで、検証による最初のframeは通常の契約どおり記録される。Source copy／hash、snapshot取得、採用時のSource再照合は呼出し側の費用として残る。soft時間はworker内の不可分作業を中断せず、表示frameの硬い時間保証にはならない。

## 標準C#の操作順

```csharp
// author threadで一度作成する。以下の二つをDraw間で保持する。
DynamicProbeBackgroundUpdate? update = new(capturePackage, source, options,
    totalBakeBudget, maximumStagingPayloadBytes,
    new DynamicProbeFrameBudget(1, 128, 256, SoftMilliseconds: 2));
PreparedProbeUpdate? pending = null;

// 通常のsession.Draw後に呼ぶ。Wait／Joinは行わない。
void AdvanceUpdate() {
    if (update is { } capture && capture.Completion.IsCompleted) {
        if (capture.Completed) {
            var generation = capture.Complete();
            capture.Dispose(); update = null;
            pending = authoring.PrepareProbeUpdate(session, session.Revision,
                archive, generation, capturePackage, currentSource, displayScene);
        } else {
            var failure = capture.Inspect(); // failure.Codeを診断へ出す。
            capture.Dispose(); update = null;
        }
    }
    if (pending is { } candidate && candidate.PipelineChange.Ready) {
        var applied = authoring.TryCommitProbeUpdate(session, pending,
            capturePackage, currentSource);
        if (applied.Applied) archive = applied.Asset!;
        candidate.Dispose(); // 不成立でも取消を要求し、回収完了まで保持する。
    }
    if (pending is { } finished && finished.PipelineChange.Completion.IsCompleted) {
        var receipt = finished.PipelineChange.Inspect(); // 終了codeとnative回収receipt。
        finished.Dispose(); pending = null;
    }
}
```

上の断片は操作順であり、毎Drawで新しいJobを作るloopではない。実装に一致する最小Scene・pendingの保持と終了処理は[DynamicProbeHitchChecks.cs](../src/Engine.Rendering.PipelineProbe/DynamicProbeHitchChecks.cs)。API探索は`eng/engine.ps1 shader catalog --id material.environment`、代表比較は`eng/engine.ps1 render probe dynamic-gi-hitch --output <new> --shaders <fixed>`。CPU入口はPipelineProbeの`dynamic-probe-hitch-api-probe`。
