# Probe背景準備とConsole／共有Game View v1

2026-10-06着手、2026-10-07整理。[前工程の背景API](dynamic-probe-hitch-v1.md)へ、背景Cache／pacing、必要時のhost遅延計測、Consoleの段階的Asset準備と共有表示交換を追加した。結果は[進捗](../plans/development-probe-background-progress.md)。標準C#で構成した完全owned packageを扱い、固定Sample用の描画Passを追加しない。

## 制作API

`RenderBackgroundOptions`は任意のdriver Pipeline Cacheディレクトリ、作業間の休止0〜100ms、BelowNormal thread優先度を指定する。既定はCacheなし、1ms休止、BelowNormal。休止はworkerだけで行う。`DynamicProbeBackgroundUpdate`／`RenderAuthoringJob.PrepareProbeUpdate`／`PipelineDevelopmentSession.PrepareOwned`へ同じoptionsを渡せる。Setup／GPU有限性検査の時間とCache観測をInspectへ返す。背景CaptureのTimelineは128区間まで、超過はDroppedIntervalsへ記録する。LoadedBytesだけで個別PipelineのCache hitを証明しない。

`PreparedRendererSet`は同じprocess内の既存single background laneで、1〜2個の`PreparedRendererRequest(package, frame, gpuPresentation)`を私有Device上へ準備する。Source frameの配列を私有化し、GPU候補の全有限性を検査した後だけReadyを公開する。ゲーム作者は同じpackageを表示／診断用途に接続できる。

```csharp
var options = new RenderBackgroundOptions(cacheDirectory, 1);
using var prepared = new PreparedRendererSet([
    new(package, currentFrame),
    new(package, currentFrame, GpuPresentation: true)
], options);
// UI/Drawを進めながらInspectを問い合わせる。待機／Joinはしない。
if (prepared.Ready)
{
    var candidate = prepared.TakeCandidate(0);
    // 最新frameのCapture、metadata、返信budgetを検査してから採用する。
    prepared.CommitRetire(0, previous);
    current = candidate;
}
```

TakeはCreatorへ一回用idle ticketで所有権を渡し、旧Rendererを保持する。最終検査に失敗した場合はRejectCandidateで候補をworkerへ戻す。CommitRetireは旧ownerをworkerへ渡す。GPU表示候補は未共有状態で準備でき、実consumerが確定した後ConfigureGpuSharingする。1候補ずつ解決し、すべてAcceptedならCompleted、取消や拒否があればCanceledとなる。Completionと最終InspectのRetirementsで実回収を確認する。通常Draw中のDisposeは取消依頼であり、同期Joinを置かない。Sampleの完了Set参照は回収し、診断receiptは直近16件と累積Completed／Dropped／Retainedだけを保持する。

共有済みownerのretirementは、consumer imports破棄後のexact connection IDと全slot Outstanding=0を要求する。`GPU_SHARED_RETIRE_ACK_REQUIRED`で拒否したownerはCreatorが保持し、ack後にRejectCandidate(index, connectionId)で回収できる。Disposeが拒否された場合はFailedを最終観測でも保持し、他候補の回収は継続する。失敗workerへのticket追加やshared guardを迂回するCreator破棄をしない。GPU device loss等の回収失敗を正常回収としない。

## Console／Runner

`IDevStagedAssetProvider`のBegin／Inspect／Cancel／Commitが公開制作境界である。capability `StagedAssetReload`を明示し、未対応providerへ`DEV_STAGED_ASSET_UNSUPPORTED`を返す。

`assetPrepare`、`assetPoll`、`assetCancel`は専用の小さい`DevStagedAssetReply`でtoken／stage／PreviewView／時間だけを返す。画像や完全Snapshotを毎pollに含めない。GUID token、同時1候補、CodeEpoch／SimEpoch／BranchId／RenderEpochと完全visual manifestのCASを検査する。世代不一致は`DEV_STAGED_ASSET_GENERATION_CHANGED`で取消／拒否する。`assetCommit`は最新Tickの完全Snapshot／Capture／wire予算を検査する従来DevReplyへ接続する。

ConsoleのProbe Bake／Reauthorは通常のpending操作から分離し、Playの固定Tickと旧GPU Presentを続ける。C#作者、明示Capture Source、Shader Cook、完全TPB2を背景で準備し、小さいpollを通常の単一request列へ挿入する。開始時client、CodeEpoch／SimEpoch／BranchId、RenderEpoch／TPB hashを固定し、変化した候補は拒否／cancelする。Tick進行だけは許可する。明示Capture Sourceの最新性とRunner Sceneの自動一致は別である。

Sample Runnerは診断Rendererと、共有接続中なら表示Rendererの最大2個を背景で準備する。診断候補の最新frame／予算受理後にAssetを交換する。Consoleは新epochを見て旧consumer importsを破棄し、gpuDisconnectで最後のslot releaseを通知する。次のgpuConnectで表示候補をTakeし、共有slotを作成して新connectionへ接続する。旧GPU ownerはack確認後に背景回収する。失敗は旧Asset／warm表示を保持する。

切替時の最終Capture、最新frame検査、shared slot確保、consumer再作成は同期費用が残る。成功後のHistoryはcold。今回の接続はSample CoreCLR Consoleであり、生成SDKへの同機構移植・NativeAOTの再認証は別工程。既存同期assetとApply Probe file操作は維持する。

## 必要時の遅延計測

`ForwardRenderer`と`PipelineDevelopmentSession`のBeginFrameLatencyObservation／EndFrameLatencyObservationで、CPU wall、実QueueSubmit呼出し、Fence待ち、その他host処理、submission数、Stopwatch区間を得る。通常は停止しており画像readback・GPU timestamp・ログFlushを追加しない。scope中のowner移譲は拒否する。QueueSubmit内の時間はdriver内部／OS scheduling／GCを因果分解した値ではない。

driver優先度変更で硬い描画deadlineを約束しない。Vulkanの[Queue優先度契約](https://docs.vulkan.org/spec/latest/chapters/devsandqueues.html)は別Device間の処理時間を保証していない。常駐Device／既存descriptor部分更新、動的GI品質、連続Source変化の最大age、1080p長期60は後続に残る。
