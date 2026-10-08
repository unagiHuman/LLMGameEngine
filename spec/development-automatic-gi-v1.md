# 受理済みSceneからの動的GI・Console共有表示 v1

2026-10-07。結果と残務は[進捗](../plans/development-automatic-gi-progress.md)。[動的GIのSource／遅延契約](dynamic-gi-runtime-v1.md)、[背景Asset・共有表示](development-probe-background-v1.md)を接続する。単一Probe／単一bounceのWindows開発経路であり、一般GI品質・長期60FPSの完成条件とは分ける。

## 公開C#の入口

`DynamicGiSceneCapture`は、受理済みの`ForwardFrameInput`から作者の対象Object ID、Material ID→Capture用Program role、任意のMesh依存を宣言する。Capture製品は作者が公開Shader／Composerで制作したdirect/emission-onlyのowned DPVを使う。表示ShaderからProbeを推測して除去しない。

```csharp
var author = new DynamicGiSceneCapture(capturePackage,
    objectIds: [2u, 3u],
    materialRoles: new Dictionary<string, string> {
        ["gltf-material-1"] = "room", ["gltf-material-2"] = "door"
    },
    captureCamera: ForwardCamera.Game with {
        Ambient = 0, Exposure = 1, JitterPixels = Vector2.Zero
    },
    meshDependencies: ["game-ground", "game-cube"]);

// GravityGateのRunner接続例。別のRunnerは同じgeneric provider契約を実装する。
presentation.EnableAutomaticGi(author, explicitBakeBudget,
    new DynamicGiUpdatePolicy(100), maximumStagingBytes: 8 * 1024 * 1024);
```

`AcceptedDependencyKey`はCapture package、宣言したMeshと材質・Textureの受理Asset依存を表す。表示TPB／RenderEpochを含めない。Mesh依存を省略すると受理Sceneの全Meshへ保守的に依存する。宣言したMeshが存在しない、対象Instanceが未宣言Meshを使う、Material roleが存在しない場合は具体的に拒否する。

`AcceptedChangeKey`は対象Instanceの登録・World、基底材質値・Texture、Captureへ使うCameraの光等の意味値を比較する。Tick、全GameState hash、表示TPBの採用だけでは変更にならない。Asset SHAは受理時に検査し、ownerが保持する不変Assetを前提にする。配列をその場で変更する作者はこのキーへ依存せず、変更通知から`DynamicGiSource.Create`を明示的に呼ぶ。

`CreateSource`は変更時だけ所有Sceneを再構築し、既存Source検査へ接続する。Capture専用RenderEpochは固定1、AssetHashは上記依存keyで、表示世代と分離する。初回helperは影なし専用。`IncludeDeclaredShadows=true`は`DYNAMIC_GI_SCENE_CAPTURE_SHADOW_UNSUPPORTED`で拒否する。影付きSourceを扱う低水準APIは既存のままである。

Capture用Programと値は明示DPVのdefaultsであり、表示側の任意Uniform／Lightingを自動転写しない。作者が異なる直接光・発光構成を供給する一般Source APIは引き続き`DynamicGiSource`を使う。

## Capture世代と候補の所有

`DynamicGiCaptureScheduler`は表示Rendererを所有せず、Capture中1件＋最新Source1件を保持する。

```csharp
scheduler.ObserveSource(source); // 受理済み変更時だけ
scheduler.Advance(updateClock);
if (scheduler.TryGetReady(out var complete)) {
    complete.RequireCurrent(updateClock); // 背景GPU候補を準備する直前
    var candidate = acceptedArchive.WithProbe(complete.Result.Probe, complete.Result.Visibility);
    // staged providerが既存PreparedRendererSetで診断／共有表示の候補を準備する。
    // Commit直前にもcomplete.RequireCurrentを実行する。
    // 同ownerの採用成功後だけscheduler.AcceptReady(validatedClock)を呼ぶ。
}
```

Readyは完全SPB／SPVと実Capture Sourceの証明を持つ。部分Cubeを公開しない。旧proofの再使用は具体的に拒否する。GPU準備中の変更は最新1件へ集約し、strict拒否後は最新を再依頼する。同SourceのCapture失敗は明示`Retry`まで保留する。`RejectReady`は旧publishedを保持する。取消は重量参照を外し、`Completion`が私有Capture GPUの回収を含む。

既定はstrict。明示`AllowSnapshotLag`だけが同Capture identity内の古い内容を許可し、開始時の固定clockからのageを準備前・poll・最終Capture後の採用直前に検査する。Capture Asset／recipe、Run／Build／Code／Sim／branchの変更を跨がない。Scope変更時は旧処理を取消し、回収後に新Scopeを開始する。receiptは実capturedとcurrentを別に記録し、旧snapshotを現在Sourceと呼ばない。

GravityGate adapterのclock単位はhost Stopwatchのミリ秒。Simulation TickやGPU結果でSimulationを変更しない。開始間隔とsoft sliceはGPU締切ではない。

## Consoleとwire

`IDevAutomaticAssetProvider : IDevStagedAssetProvider`はゲーム側opt-in契約。`PollAutomaticAsset`／`ValidateAutomaticAsset`はRunner ownerの受理済み`DevPreviewState`と`AcceptedScene()`を受ける。候補Tickを描画する`CaptureGpu`の途中からSourceを受理しない。

Consoleは`AutomaticAssetReload` Capabilityと小さい`automaticAssetPoll`を使う。replyは既存の64KiB上限、exact Run／generation／PID／Build／request／view結合を維持する。重い候補はprocess-localで、wireへはscalar診断とGUID tokenだけを送る。pollで完全Snapshotや画像を転送しない。

完成世代があればRunner内でowned候補を作り、最大2の`PreparedRendererSet`へ渡す。Consoleは既存single-request列で`assetPoll`→`assetCommit`を自動投入する。workerやmetadata pollだけで受理Stateを変えない。採用時だけ完全Snapshotを保存し、RenderEpoch／manifest CAS、最新Source検査、現在CPU値へのrebase、cold History、共有consumerの再接続を行う。旧producerはexact接続ackと全slot解放後に背景回収する。

通常の共有描画は1920×1080、画像readback／CPU画像転送0の契約を維持する。Capture／診断にはreadbackを使う。Consoleの状態表示にSource revision／published数／stage／codeを追加した。

## 起動と保存された予算

CoreCLR Consoleの`--automatic-gi <config.json>`はRunnerへ設定を渡し、再起動でも引き継ぐ。`--gpu-game-view`とowned `--pipeline`が必要。設定は起動時に読み、watcherは含まない。

```json
{
  "capturePackage": "capture-source.dpv",
  "objectIds": [2, 3],
  "materialRoles": { "gltf-material-1": "room", "gltf-material-2": "door" },
  "meshDependencies": ["game-ground", "game-cube"],
  "minimumIntervalMilliseconds": 100,
  "maximumSourceAgeMilliseconds": 0,
  "maximumStagingBytes": 8388608
}
```

Sample configの`maximumSourceAgeMilliseconds=0`はstrict、正数は明示lag。pair予算を省略すると保存recipeの既存正確見積もりを用い、既存上限は維持する。公開C#では作者のより小さい予算を渡せる。

`RenderDeferredPipelineDefinition.WithMemoryBudget`と`DevelopmentPipelinePackage.WithDeferredMemoryBudget`で、作者が保存済みPlanの専用Deferred予算を明示変更できる。Cook／GPUを使わず、同じShader製品・値・Pass／Resource／Historyを保持してdeclared hashを再構築する。既定64MiB、上限256MiBは変更しない。TPBは`archive.WithPipeline(...)`で保存できる。小解像度用Planを1080pへそのまま使うと予算拒否になる場合がある。

## 未対応

自動配置、複数Probe、影付きhelper、常駐Capture／Device再利用、部分Cube交換、任意作者Uniformへの自動対応、時間blend／一般Sceneの漏れ品質、GPU積分／ray／多bounceは後続。初回Console確認はCoreCLR／Windows／同GPU共有。NativeAOTは変更したsourcegen契約の確認と全自動GPU統合を分ける。2 Probe完全保存容量の延期を維持する。
