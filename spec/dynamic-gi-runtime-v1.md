# Scene変化からの動的GI更新 v1

2026-10-07。R11の単一Probe・単一bounceに、標準C#で構成する実行中の更新管理を追加する。実装と代表確認は[進捗](../plans/dynamic-gi-runtime-progress.md)、描画能力全体は[UE対応表](ue-rendering-capability-roadmap.md)を参照する。

## 公開制作API

`DynamicGiSource.Create(capturePackage, captureScene, recipe, sourceRevision, scope)`はGPUなしで既存Capture契約を検査し、私有のSourceを固定する。直接光、発光、Mesh、Material値、Transform、明示Shadowとrecipeが完全hashへ入る。Simulation Tickだけの変化と表示Cameraの移動はCaptureをdirtyにしない。Source revisionは非負の作者世代であり、正しさの証拠は完全hashである。

CaptureのMaterialは作者が明示したdirect/emission-onlyの構成を使う。表示用ShaderからCubeを推測して除去せず、既存のGI再帰入力拒否を維持する。Capture Asset identityはCaptureのMesh・Material・Texture・Shader依存に限定する。表示TPB自身の更新をCapture Assetへ混ぜると再更新ループになるため、表示Assetのidentityは別に保持する。

```csharp
var scope = new DynamicGiScope("world", "world", codeEpoch, branchId);
using var gi = new DynamicGiRuntimeController(
    authoring, session, archive, recipe, bakeBudget, maximumStagingBytes,
    new DynamicProbeFrameBudget(1, 64, 64, 2),
    new DynamicGiUpdatePolicy(MinimumIntervalTicks: 8),
    new RenderBackgroundOptions(pipelineCacheDirectory, 1));

// Sceneの直接光・発光・実形状を変更し、受理したときだけSourceを作る。
gi.ObserveSource(DynamicGiSource.Create(
    capturePackage, captureScene, recipe, ++sourceRevision, scope));

// 作者の非減少clock。通常Drawを続け、更新完了を待たない。
var status = gi.Advance(updateClock, displayScene);
session.Draw(displayScene.ToForwardFrameInput());
var acceptedArchive = gi.Archive;  // 完全世代の採用成功時だけ変わる。
```

実行可能な制作例は[DynamicGiRuntimeChecks.cs](../src/Engine.Rendering.PipelineProbe/DynamicGiRuntimeChecks.cs)。固定Pass列やSample専用のエンジン分岐を変更せず、公開Forward Capture／Deferred間接照明・追加出力を構成する。

## 更新・所有・予算

`ObserveSource`は現在の公開Sourceを更新する。実行中1世代と最新Source1件だけを保持し、中間の要求をまとめる。同hashの再通知は既存の未反映要求を消さない。`Advance`は背景Capture→完全SPB/SPV→背景GPU候補→idle採用→旧Renderer回収を進める。通常Tickごとに全Sourceをコピー・hash化しない。作成時とPrepare/Commitの出所証明は厳密に行う。

`MinimumIntervalTicks`はCapture開始から次の開始までの最小間隔。clockは作者の更新clockで、Simulation Tickやwall期限とは別。workerの面数・texel数はhard上限、millisecondsは分割できない操作の間で見るsoft上限である。背景workerは既定BelowNormal、CaptureのAdvance間にも指定の休止を入れる。

`maximumStagingBytes`は既存の保守的な論理reservationに、別の最新Sourceがある場合のMesh/Texture payloadを加えて検査する。全体上限は256MiB。native VRAM、driver、object header、package metadataの総容量やwall時間を保証しない。process内の既存背景laneは引き続き1つで、BUSYなら要求を保持して後続Advanceで再試行する。

`Cancel`は終端の取消要求で、`Dispose`と同様にworkerをJoinしない。取消後の`Completion`はCapture・候補・退役GPUの回収までを含む。scope変更には新Controllerを作る。同一Sourceの処理失敗は毎Tick繰り返さず、明示`Retry`または変更Sourceで再開する。SessionはControllerが所有しないため、HostはControllerの回収を観測してからSessionを終了する。

## 最新性と明示遅延

既定`RequireCurrentSource`は採用時に現在の完全hash一致を要求する。連続移動による変更がCapture/Prepareより速ければ旧GIを維持して最新を再依頼し続け、採用できない場合がある。

連続変化を許す作者は次を明示する。

```csharp
var policy = new DynamicGiUpdatePolicy(
    MinimumIntervalTicks: 8,
    Freshness: DynamicGiFreshness.AllowSnapshotLag,
    MaximumSourceAgeTicks: 120);
```

`PrepareDynamicGiUpdate`／`TryCommitDynamicGiUpdate`は完成世代を実際のcaptured snapshotへ厳密照合したうえで、検査済み最新Sourceのidentityとhashを別に比較する。最大ageの起点は固定Capture開始clockで、新dirty通知で延長しない。Prepare時と採用直前に再検査する。候補のGPU有限性検査はPrepare時に固定した表示Frameを使い、採用直前の表示FrameにはCPU構成・所有検査を行う。任意の変更済み表示Shader値を再GPU検査済みとしない。完全hashが最新と一致する場合は経過clockだけで失効しない。

lagが許すのは同scope・recipe・Capture package・Run/Build/Asset/Sim/Render epoch内のSource内容差だけ。Scene ID、明示CodeEpoch/Branch、recipeやidentityの相違を跨がせない。表示SceneのRun/Build/Simも一致させる。表示Asset/RenderEpochは表示側の独立世代として保持し、Capture identityと混ぜない。保存されたSPB/SPVの出所は実際の古いCaptureのままであり、現在SourceをCapture済みと偽らない。

`Inspect().LastPublication`はcaptured/current hash・revision、開始/現在clock、age、`CurrentSourceMatched`、`SnapshotLagAllowed`を分ける。遅延採用後に最新Sourceとの差が残れば、最小間隔の後に次の更新を開始する。部分Cube・一部だけ更新された追加出力は公開しない。

## 発見・失敗修正

`eng/engine.ps1 shader catalog --id material.environment`で公開入口、`eng/engine.ps1 render probe dynamic-gi-runtime --output <new-directory> --shaders <fixed-directory>`で代表制作例を取得・実行する。

|Code|作者の対応|
|---|---|
|`DYNAMIC_GI_SOURCE_REVISION`|変更したSourceのrevisionを単調増加させる。同revisionで異なる内容を送らない。|
|`DYNAMIC_GI_CLOCK`|作者clockの逆行を直す。scope再開時は新Controllerを作る。|
|`PROBE_CAPTURE_SOURCE_STALE`|最新Sourceを安定させるか、用途に合う最大ageを明示する。|
|`DYNAMIC_GI_SOURCE_AGE`|最新のCaptureを待つ。最大ageを超えた旧候補は採用しない。|
|`DYNAMIC_GI_SCOPE_CHANGED` / `DYNAMIC_PROBE_SOURCE_IDENTITY`|旧Controllerを取消・回収してから新scopeで作る。|
|`DYNAMIC_GI_RECIPE_CHANGED`|配置や品質変更は明示再制作・新Controllerで行う。|
|`DYNAMIC_GI_DISPLAY_IDENTITY`|同じRun/Build/Simの表示Sceneを渡す。|
|`PIPELINE_REVISION_CONFLICT`|現在の受理済みPipelineを確認してRetryする。旧GIは保持される。|
|`RENDER_BACKGROUND_BUSY`|別の背景ownerのCompletionを待たず観測し、Advanceを続ける。|

## 現在の範囲

offscreen `PipelineDevelopmentSession`での作者制御の単一donor・単一bounce。CPUのDiffuse/GGX積分と6面Raster/Depth visibility、owned保存、旧表示保持を使う。Source変更通知は作者が呼び出す。全ECS変更の自動検出、Consoleの毎Tick scheduler、共有Game Viewの自動GI更新は今回のControllerには未接続。前工程の手動背景Bake→Console共有表示は維持する。

多Probe更新、常駐Capture Device、GPU積分、ray GI、多bounce、時間blend、一般Sceneの光漏れ品質、1080p連続変化での長期60FPS、他Target、LLM制作成功率は後続。R11全体やUE/Lumen相当の完成を意味しない。
