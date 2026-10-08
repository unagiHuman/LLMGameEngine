# 常駐Probe Capture・共有表示の接続再利用 v1

2026-10-07。[受理済みSceneの自動GI](development-automatic-gi-v1.md)と[公開runtime GI](dynamic-gi-runtime-v1.md)のCapture／表示切替を対象とする。Windows代表対照と未確認範囲は[進捗・計測](../plans/resident-probe-capture-progress.md)を参照する。

## 公開C#と所有

`DynamicProbeCaptureContext`はCapture専用のRenderer／Deviceを一つ保持する。ctorはGPUを作らず、最初の背景Captureで生成する。同じ資源依存を持つ次の完全世代ではidleの所有ticketを新workerへ渡す。常駐threadや一般Device poolではなく、表示Rendererや共有producerの所有を兼ねない。

```csharp
var background = new RenderBackgroundOptions(driverCacheDirectory, 1);
var captureContext = new DynamicProbeCaptureContext(background);
var scheduler = new DynamicGiCaptureScheduler(recipe, bakeBudget,
    maximumStagingPayloadBytes: 8 * 1024 * 1024,
    workerSlice: new DynamicProbeFrameBudget(1, 32, 32, 2),
    policy: new DynamicGiUpdatePolicy(100),
    options: background, captureContext: captureContext);

// owner thread: 受理済みのCapture依存が変わった時だけimmutable Sourceを作る。
scheduler.ObserveSource(source);
scheduler.Advance(updateClock);
if (scheduler.TryGetReady(out var complete)) {
    var generation = complete!;
    generation.RequireCurrent(updateClock);
    var assetCandidate = acceptedArchive.WithProbe(
        generation.Result.Probe, generation.Result.Visibility);
    // 外部staged候補を準備する。採用直前にも同じproofのRequireCurrentを実行する。
    // 採用成功の同owner呼出し列でだけAcceptReady(validatedClock)を呼ぶ。
}

// 終了時: CancelはJoinしない。外部staged候補にも取消を発行してからcleanupを待つ。
scheduler.Cancel();
Task cleanup = scheduler.Completion;
// hostは通常のowner/UIループを維持し、cleanup完了を観測してから終了する。
```

`DynamicGiCaptureScheduler`と`DynamicGiRuntimeController`の末尾に任意の`captureContext`を追加した。省略時は従来どおり世代ごとにCapture Rendererを生成・破棄する。渡したcontextはそのScheduler／Controllerが排他所有し、Cancel／Disposeで閉じる。同じcontextを別のScheduler／Controllerへ重ねて渡すと`DYNAMIC_PROBE_CAPTURE_CONTEXT_OWNED`で拒否する。

既存Sessionへの自動採用を使う作者は次の入口を選べる。

```csharp
var gi = new DynamicGiRuntimeController(authoringJob, session, acceptedArchive,
    recipe, bakeBudget, maximumStagingPayloadBytes, workerSlice,
    policy: updatePolicy, backgroundOptions: background,
    captureContext: new DynamicProbeCaptureContext(background));

gi.ObserveSource(source);
gi.Advance(updateClock, currentDisplayScene);
session.Draw(currentDisplayScene.ToForwardFrameInput());
// gi.Archiveは完全世代の採用成功時だけ更新される。
```

`DynamicProbeBackgroundUpdate`のDiffuse／Specular双方のctorにも末尾`captureContext=null`がある。こちらは一世代の借用で、contextの閉鎖はcallerの責任である。背景updateの`Completion`はその世代の処理・lease返却まで、contextの`Completion`はcontextを閉じた後の保持Device回収までを示す。Contextの生成設定はcontextのctorで固定し、別updateの`RenderBackgroundOptions`から暗黙に上書きしない。

## 再利用する依存と現在Draw入力

各Sourceは従来と同じ事前検査と私有Snapshotを通る。互換キーは凍結した世代のSetupで計算し、通常表示の毎FrameでMesh全bytesをhashしない。キーには次を含める。

|依存|再利用条件|
|---|---|
|Capture Package|owned payload SHAの一致。設定・Shader製品・Pass／Resource宣言もこの閉包に含む|
|recipe|完全なDiffuse／Specular optionsの一致|
|Capture identity|Run／Build／Asset／SimEpoch／RenderEpoch、Profileの一致|
|Mesh|固定ID集合、Asset SHA、実vertex／index全bytesの一致|
|Material|固定ID集合、解決済みProgram IDの一致|
|画像資源|BaseTexture、名前付きTexture／CubeとBinding名の内容SHA。BaseTextureがない場合はfallback RGBA 4bytesも含む|
|Shadow|宣言とBindingの内容SHA、選択CameraのEye／方向／ViewProjection／投影種別の一致|

これらが異なる場合は背景worker上で旧Rendererを回収して再初期化する。`Reinitializations`と理由`capture-dependency-change`の退役receiptから確認できる。Scheduler／Runtimeが元から要求するScope／recipe／identity検査は継続し、その境界を跨ぐSourceは従来どおり取消・拒否する。contextが再初期化できることは、SchedulerのScope変更を許可する意味ではない。

World、Instanceの登録・有無・Mesh／Material割当、Cameraの直接光値、Materialのlinear factor／Metallic／Roughness、宣言済みProgramのUniform／Lighting値は現在Draw入力として更新する。固定資源集合と上記identityを維持すれば、これらの値変更だけでDeviceを再初期化しない。fallbackのRGBA画像変更とlinear factor変更は異なる契約である。

Instanceを無効にする時は宣言したMesh／MaterialをSourceへ保持し、Instanceだけを増減できる。資源集合まで縮小したSourceは互換条件が変わる。Capture専用のidle境界では前世代のdevelopment binding、Scene Snapshot、diagnostic planesを解除し、次世代を新しい受理Sourceとして検査する。通常のAsset Reloadや表示Rendererの前Frame照合を緩めない。GPU Material／Mesh資源とpipelineは保持し、現在値の更新とfinite検査を継続する。

## 世代・資源・診断

contextは完全世代の公開条件を変えない。部分face、積分途中のCube、GPU handleを作者の結果やSimulationへ渡さない。Capture終了後のidle Deviceは保持できるが、SPB／SPVの完全化と現在Source照合が成功するまでReadyにはならない。既定strict、明示lag／最大age、最新1件への集約、失敗した候補の旧受理状態保持は既存のままである。

`DynamicProbeUpdateResult.CaptureLifetime`とupdate observationの同名propertyは、`ContextId`、`RendererGeneration`、`DeviceGeneration`、`Reused`、`Retained`、実`Resources`を返す。`Retained=true`は返却時にDeviceがliveであることを表す。後でcontextを閉じた証拠は別の退役receiptにある。

互換性のため`CaptureTeardown`は存続するが、opt-in常駐世代では保持中のlive resources Snapshotであり、実teardownではない。`CaptureLifetime.Retained=true`の世代を正常回収件数やCreated／Destroyedの累計へ加えない。架空のlive0を返さない。

`context.Inspect()`とScheduler／Runtime observationの`CaptureContext`は、保持・busy・closing、生成Renderer数、再利用世代数、再初期化数、現在資源と退役を示す。`Retirements`は実際に破棄した固有`RendererGeneration`の直近16件で、超過分は`DroppedRetirements`へ記録する。同じDeviceを3世代使って終端で閉じた場合、3回のCapture receiptに1回のDevice回収を重ねて加算しない。退役資源のlive／allocation、Created＝Destroyed、DeviceDestroyed、実DeviceWaitIdleResultを確認する。nullableのwait結果を0へ置き換えて成功扱いにしない。

保持Deviceのnative allocationは表示候補と同時に存在する。既存の論理staging payload予算はnative VRAM・driver・全process peakの保証ではなく、この保持分も別に測定する。

## worker laneと終了

各世代は既存の単一背景laneを取得し、Capture／積分／lease返却の処理終了後に解放する。contextはidle中にlaneを占有しないため、後段のGPU表示候補を準備できる。laneがbusyなら既存の具体的診断と後続Advanceでの再試行を使い、別のGPU workerを同時に起動しない。

Contextの`Dispose`は取消要求を発行し、author threadでworkerをJoinしない。borrow中ならworkerが取消を処理し、idleなら背景cleanupがlaneを取得して保持Rendererを回収する。失敗・取消・poison等で安全に再利用できない世代は回収し、成功したidle ticketとして返さない。Capture後の積分失敗もそのgenerationの保持ticketをinvalidateする。

回収完了の判断にはCancel／Dispose後の`Completion`と終端`Inspect()`を使う。Capture-only Schedulerは外部staged候補を所有しない。Ready候補がlaneを保持している時にcontextのCompletionだけを待ち、外部候補の取消を後回しにすると互いに待つため、両方へ取消を発行してから完了を観測する。RuntimeControllerは自身の私有candidateも取消し、双方の回収をCompletionへ含める。

Thread開始やnative teardownの異常では、実owner／live資源の診断を保持し、Completionをfaultにする。回収失敗をempty receiptや正常完了で隠さない。旧受理済みの表示Session／Assetをこのcontextから変更・破棄しない。

## 表示と性能の区別

通常の共有Game Viewが画像readback／CPU転送0であることと、Probe更新がGPUを一切readbackしないことは別である。このCapture経路は引き続き6面HDR／Depthを取得し、CPU積分・visibility生成と所有Asset保存を行う。常駐化はDevice初期化・破棄の反復を対象とし、GPU積分、Capture faceの部分公開、multibounce、watcher、一般GI品質の完成を含まない。

Windows代表対照でCapture Device生成3→1、Cube全数値一致、consumer Device／Swapchain再利用、通常画像転送0、採用待ち短縮と正常回収を確認した。candidate準備中の大きなsample停止と最終Captureの費用は残る。全更新高速化、表示RGBA全画素の対照一致、全GPU区間・総VRAM、1080p長期60FPSは認証していない。

## Consoleの共有接続を再利用する公開境界

`SharedGpuPresenter.PrepareConnection(connection)`は、同じproducer PID・consumer PID・GPU／driver UUID・画像extentの新しい3 slotをimportし、旧importを保持する。owner／process guardの受理後は受け取ったhandleを失敗時も回収する。guard受理前の拒否ではhandle所有は移らない。準備中のPresent／Resize／Captureを`GPU_SHARED_RECONNECT_PENDING`で拒否する。`CancelPreparedConnection()`は新importを破棄し、旧import／接続／累積Present観測を保つ。

producerの採用成功後に`CommitPreparedConnection()`を呼ぶ。この処理は新しいGPU確保やsubmitをせず、旧importを破棄し、新しい接続のframe sequenceだけをresetする。Device・Surface・Swapchain・Present contextを維持する。旧import破棄後にだけ、旧producerのexact接続IDを退役ackへ渡す。

`PreparedRendererSet.AcceptCandidate(index)`はtaken候補の所有をauthorへ確定移譲する。旧producerはauthorの所有として残り、exact consumer退役ackを受けてから`CommitRetire(index, previous, oldConnectionId)`で背景回収へ渡す。setの取消・Disposeが採用済みactive候補を回収することはない。取消済み／失敗したsetの採用は具体的に拒否する。

generic `IDevGpuConnectionReplacementProvider`とwireは次の順序を使う。Consoleは一つのIPC要求ずつ実行し、旧slotのreleaseとPresent Fenceを完了させる。

|操作|所有と検査|
|---|---|
|`gpuReplacePrepare`|旧producerを保持したまま新producerの共有slotを生成。旧releaseを消費し、未release slotがあれば拒否|
|`gpuImported`|新接続IDでhandle受理を通知。consumerが新importを準備|
|`gpuReplaceCommit`|新ID・旧ID、Code／Sim／Branch／RenderEpoch／manifestのCAS、import receiptを検査してproducerを採用|
|consumer `CommitPreparedConnection`|旧import破棄。producer採用後のGPU再確保を避ける|
|`gpuReplaceRetire`|旧IDの明示ack後だけ旧producerを背景回収|
|`gpuReplaceCancel`|採用前の新IDだけ取消。consumerは先に新importを破棄する|

採用前の失敗では旧接続を保持する。採用後の通信／Device異常は結果不確定として報告し、旧状態へrollbackしたと偽らない。Asset自体の受理と共有接続の採用は別の操作であり、受理済みAssetを取り消す意味ではない。終了時も新pending／旧retiredそれぞれをexact IDでackし、汎用Disconnectが未ack世代を暗黙回収しない。

Consoleの既定は再利用で、初回・Runner再起動・非対応provider・通常非staged変更は既存の接続生成経路を使う。比較用`--gpu-recreate-consumer`は従来のconsumer生成を明示選択する。Sampleの自動GI設定`reuseCaptureDevice`は既定true、falseで世代ごとのCapture生成を選べる。変更中のproducer候補は本工程でも新Renderer／Deviceを準備する。任意producer Deviceのpool化を実装済みとはしない。

boundedな`gpu-connection-replacements.json`（直近16切替）はPrepare／Import／Commit／Retire／Totalとconsumer native確保差・peakを記録する。`automatic-gi-capture-contexts.json`と`automatic-gi-capture-lifetimes.json`は保持contextと固有回収を分けて記録する。全更新wall、最終診断Capture／Asset commit、最初の新Presentまでのsample gapは別に評価する。
