# 予算付きProbe更新と動的GIの初回契約

後続の停止時間削減は[公開背景API](dynamic-probe-hitch-v1.md)へ追加した。本資料の同期Advance／TryApply契約は維持し、描画との並行処理未実装という記述は本工程時点の範囲として読む。

2026-10-06。公開C# API→型付きShader／Pass／Resource→所有実行計画→診断の既存四層を維持する。固定Pass列やSample分岐を描画制作の入口にしない。

## 分割実行

`DynamicProbeUpdateJob`は明示したCapture package／Sourceを私有snapshotに固定する。既存の`StaticSpecularProbeCaptureOptions`またはDiffuse optionsと、`StaticProbePairBakeBudget`を使用する。作成時にSource・全Bake費用・staging payload上限を検査し、GPUはまだ確保しない。

`Advance(DynamicProbeFrameBudget)`を作者のDraw間で呼ぶ。Setup→6面Capture→Capture終了処理→Diffuse／GGX積分→積分終了処理→Depth visibility変換→完全AssetのFinalizeを別呼び出しに分ける。Captureは指定した最大面数、積分／Visibilityは指定した最大texel数を越えない。`EnvironmentLightingBakeSession`はGPUなしの積分入口で、texel単位のAdvanceと完全結果のCompleteを提供する。同期Bakeと同じ演算順・mip0 copyを使う。

`SoftMilliseconds`はwall時間の**soft停止条件**である。面Capture、最大16 texelの積分chunk、Setup／所有Cube・保存hashのFinalizeを途中で中断しない。Renderer初期化や1面のGPU完了待ちが予算を越えることがあり、`ElapsedMilliseconds`／`SoftBudgetOverrun`で観測する。非同期GPU readback、GPU積分、描画threadとの並行更新、1frameの硬い時間保証は未実装。

`ReservedStagingPayloadBytes`はSource配列、HDR／Depth、積分・Cubeコピー・保存Assetの保守的な論理payload予約である。object header、既存Texture2Dの共有owner、native／driver／表示RendererのVRAMは含まない。process全メモリやVRAMの上限と混同しない。1 Job／Queueは最大256MiBの指定上限で検査する。

`Inspect`でstage、累計作業数、Source hash、Capture資源と失敗codeを取得できる。部分結果は公開しない。Jobのcancel／失敗は終端になり、GPUと私有stagingを回収する。旧表示は呼出し側が保持する。CPU積分Session単体のcancelは部分texelを保持し明示再開できる。owner threadを守り、Disposeする。

## 優先度と更新間隔

`DynamicProbeUpdateQueue.Schedule(job, policy, earliestTick)`はpriority、開始可能Tick、同Probe IDの最小開始間隔を受け取る。QueueのAdvanceはeligibleな一つのJobだけへ全frame budgetを渡す。高priorityが先、同priorityは受付順。自動dirty検出・公正性保証・Simulation Tickの進行は行わず、作者が新Sourceと更新依頼を作る。

受理後のJobはQueueが排他的に所有する。別Queueへの二重登録と外部からのAdvance／Complete／Disposeは`DYNAMIC_PROBE_QUEUE_JOB_OWNED`で拒否する。`TakeCompleted`で完全結果を取得するか`Remove`で破棄する。Job数と合計staging予約をSchedule前に検査する。失敗したScheduleのownerは呼出し側に残る。同IDの重複依頼は具体的に拒否する。間隔記録はQueue内最大4,096 Probe ID、Job数は最大64で、Disposeにより全記録を破棄する。Tickは非負・非減少とする。

```csharp
using var queue = new DynamicProbeUpdateQueue(4, 32 * 1024 * 1024);
var update = new DynamicProbeUpdateJob(capturePackage, source, options,
    totalBakeBudget, 16 * 1024 * 1024);
long ticket = queue.Schedule(update,
    new DynamicProbeSchedulingPolicy(Priority: 10, MinimumIntervalTicks: 30), tick);
var slice = new DynamicProbeFrameBudget(1, 128, 256, SoftMilliseconds: 2);
// 各Draw間に進める。SetupとFinalizeも別のAdvanceとなる。
queue.Advance(tick, slice);
if (update.Completed) {
    var generation = queue.TakeCompleted(ticket);
    var applied = authoring.TryApplyProbeUpdate(session, session.Revision,
        archive, generation, capturePackage, currentSource, displayFrame);
    if (applied.Applied) archive = applied.Asset!;
}
```

## 完全世代の候補交換

`DynamicProbeUpdateResult`は完全なSPB1（Diffuse／GGX）＋exact SPV1（遮蔽）とSource binding／hash、Capture回収receiptを保持する。`RenderAuthoringJob.TryApplyProbeUpdate`はexpected Revision、Run／Build／Asset／epoch、現在Capture package／Sourceを照合する。Bake中にSourceが変わった結果は拒否する。連続移動への遅延許可・最大age政策は未実装で、作者は安定snapshotに対して再依頼する。

公開前に`SaveCurrent(session)`を取り直し、最新受理済みLight／Uniform／Shadow値を含むTPB2へrebaseする。`WithProbe(Probe,Visibility)`は全明示Cube pathを交換する。Material defaultをSceneのProgramBindingで上書きする対象は拒否し、暗黙に古いCubeを表示し続けない。

`PipelineDevelopmentSession.TryApplyOwned`はCook不要の所有packageを、既存の実GPU候補検査へ接続する。候補が成功したときだけ一つのRevisionを交換し旧Rendererを回収する。失敗時は旧Renderer／warm Historyと旧Archiveを保持する。成功時の派生Historyはcoldとなる。候補のGPU初期化・全有限性検査・交換は同期の別費用で、上記frame budgetに含まれない。完全世代の公開はAPI呼出し境界で一括であり、GPUを並行操作するlock-free交換ではない。

## 動的GI R11の初回範囲

直接光・発光だけをCaptureし、Diffuse irradiance/piを公開`MaterialDiffuseProbe`と`StaticProbeVisibility.Bind/Factor`へ接続する。作者は同G-bufferの間接Diffuse出力と主照明・追加出力を組み立てられる。照明／発光／実geometry変更から新Probe世代を作り、間接光と遮蔽を一緒に更新する。以前のProbeをCapture Sourceへ戻す再帰は引き続き拒否する。

これは単一donor／単一bounceの限定的な動的GIである。多bounce、連続移動への安定収束、大規模Probe配置／streaming、Lumenのsurface cache／ray tracing／一般品質、長期60FPS、他Targetを完成扱いにしない。2 Probe完全保存容量の延期と旧SPB1／SPV1／TPB2／DPV上限を維持する。

実装に一致する最小SceneとCLIは`DynamicProbeUpdateChecks.cs`と`eng/engine.ps1 render probe dynamic-gi --output <new> --shaders <fixed>`。CPU入口はPipelineProbeの`dynamic-probe-api-probe`、発見は`eng/engine.ps1 shader catalog --id material.environment`。通常Drawの画像readbackと、更新時HDR／Depth・候補検査のreadbackを区別する。代表結果は[進捗](../plans/dynamic-probe-update-progress.md)へ保存する。
