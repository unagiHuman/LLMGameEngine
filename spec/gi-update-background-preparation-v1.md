# GI更新の背景CPU準備と有限値検査 v1

標準C#から宣言したPipeline／Assetの更新を、私有候補の準備と受理済みStateの採用へ分ける。[実測と現在地](../plans/gi-update-hitch-progress.md)／[既存所有・共有接続](resident-probe-capture-v1.md)を参照する。Scene・Pass・Shader・Resourceの公開宣言を維持し、Sample専用Shader分岐を制作要件にしない。

## opt-in provider

`Engine.Gameplay.Development.IDevBackgroundStagedAssetProvider : IDevStagedAssetProvider`は次を追加する。

```csharp
string BeginBackgroundAssetPreparation(
    DevCaptureContext context, DevSnapshot before, DevAssetCandidate candidate);
DevVisualContract PreparedAssetVisual(string token);
```

Beginはownerで呼ぶ。入力のmutable配列等を私有化してから返し、workerはSession、Scheduler、accepted描画cacheを参照・変更しない。PreparedAssetVisualは成功したready候補の完全検査済みVisualのowned copyだけを返す。Source／Run・Build・Code・Sim・Branch・manifest／epochが変わった候補を現在値として偽らない。

Serverはこの明示opt-inだけ開始時のPrepare／PrepareVisualを遅延する。採用時は最新owner Stateに対するSession.PrepareVisual、最終GPU Capture・frame／reply上限、Source／age、完全State採用を維持する。workerが状態をpublishしない。従来providerのCPU-only Prepareをthread-safeと仮定せず、従来経路も保持する。

GravityGateの実装はSnapshotをprivate bytesへ固定し、背景でParse・完全Asset検査・warming用Snapshot・Mesh／Material／Package・GPU inputを生成する。前後Visualの全recordと候補全fieldが一致する場合だけ、検査済みtyped decodeを再利用する。最新Snapshotのseal／上限／VisualHash／module検査を省略しない。成功時だけaccepted typed cacheを採用し、取消・失敗・成功後は不要なprivate結果を解放する。

## Renderer候補factory

```csharp
using var candidates = new PreparedRendererSet(
    2,
    cancellation =>
    {
        cancellation.ThrowIfCancellationRequested();
        // package/privateFrameは作者が固定した私有データ。
        return new PreparedRendererRequest[]
        {
            new(package, privateFrame),
            new(package, privateFrame, GpuPresentation: true)
        };
    },
    new RenderBackgroundOptions(cacheDirectory, MinimumYieldMilliseconds: 1));
```

factoryとFrame freezeは既存のsingle background laneで実行する。expected countは1〜2、返す数の不一致や取消は具体拒否し、Completionまで回収を観測する。constructorを呼んだthreadがTake／Accept／CommitRetire ownerであり、workerからowner専用の公開操作を呼ばない。factoryは重い処理の境界で取消を検査する。従来の配列constructorは、呼び出し時の同期freeze契約を保つ。

## GPU全float検査

owned finite-validatorがある製品では、全extracted／追加Deferred／作者Pass・packing出力を既存Compute製品で検査し、16byte flagを読む。上書きされるtransientと、格納形式で落ちるauthored成分は既存inline検査を先に行い、必要なら別の16byte flagを読む。単なる最終RGBA検査へ弱めない。

owned製品が無い旧版だけCPU全走査を維持する。不正なowned製品／ABI／Device limit／flagは具体拒否し、成功として通さない。候補診断は原因resource／Passへ対応付ける。複数同時faultの最初のresourceはGPU順で、旧CPU走査順との一致を保証しない。

`ForwardRenderer.InspectPipelineFiniteValidation()`は直近の明示検査のMethod／OutputResources／HostMappedBytes／Submissions／ElapsedMilliseconds／Codeを返す。Frame／tensor／Historyを保持せず、現在Frameの検査済み証明として使わない。通常Drawへこの診断readbackを毎frame追加しない。

背景Setで公開結果として使わないColorはGPU-only Drawで検査する。最新Tick／Pose／UIに対応する採用時の完全Captureは保持し、warm入力の検査を現在Frameの証明へ流用しない。

## 機械可読の計測

`automaticAssetPoll`／`assetPoll`の小さいmetadataは主Timingsを従来1件に保つ。任意OwnerPhaseTimings、Preparation.OwnerTimings／BackgroundTimingsは各最大12件で、有限・非負のmsとActualAdvancedTicks=0を検査する。前者はowner段階、後者はworker wallで、含まれる時間を重ねて合計しない。旧readerの未知property処理と65536byte上限を維持する。

Consoleの代表検証は`eng/verify-development-automatic-gi.ps1`。`automatic-gi-measurement.json`のStagedRequestsからIPC／owner／backgroundを分け、既存Runner operation記録のAssetCommitPhasesからVisual／最新State／最終GPU・Frameを辿る。Saved Stateや標準full replyのTimings件数は変えない。検査不足・Source staleは旧受理／History／接続を保持し、採用後の不確定をrollback成功と偽らない。

この契約は背景準備と負荷削減であり、16.7msのhard予算、GI即時反映、全Sceneの品質、長期60FPSを保証するものではない。
