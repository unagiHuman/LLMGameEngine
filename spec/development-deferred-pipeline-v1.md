# Console / SDKの公開Deferred Pipeline接続 v1

作成: 2026-10-05（日本時間）。ユーザーの「Console／Reload統合 よろしく」に対応する実装契約。ここでは制作と保存の入口、同frame診断、候補交換、共有表示の再接続と確認範囲を定める。実装・実行結果は[専用進捗](../plans/development-deferred-pipeline-progress.md)に記録し、この契約の記載だけで確認済みとしない。最終integration-v2はSample CoreCLR／NativeAOT／SDK v2 CoreCLR各51検査、script137検査passed。旧Forward／画面効果契約の結果を今回の新Deferred結果と混合しない。

## 所有宣言と共通実行経路

[公開Deferred Pipeline](deferred-pipeline-v1.md)のG-buffer Geometry、作者のCompute照明、typed Guide、作者Color／数値Compute／Copy、Hi-Z／AO／SSR／空間filter／4 Historyを標準C#の制作Jobから組み立てる。owned DPV5を既存`render-pipeline` Visual AssetとしてConsoleからRunnerへ渡す。Sample専用のDeferred Pass列や効果分岐を作らず、`DevelopmentPipelinePackage.Load`と同じ公開Plan／実行Graphを使う。SDK v2はSampleと共通の`DevelopmentPresentation`ソースを生成し、同じ契約へ接続する。

保存encoding DPV5とlogical PayloadVersion4、ColorPlan10、Composition declaration v3を区別する。保存512KiB、展開8MiB、各file1MiB、Asset encoding1、要求／完全Snapshot wireの4MiB制限を維持する。Pass／Resource／Historyの既存上限を引き上げたり、作者Passを暗黙削除したりしない。旧Forward、GuideなしDeferred、Historyなしowned保存の読込契約を保つ。

Consoleの完全診断は、保存Settingsの同一Render／Output寸法16〜256を持つ独立Rendererで扱う。Game Viewは同じowned宣言から`CreateGpuPresentationRenderer`で1920×1080の別Rendererを作り、同GPUの別PID画像／Semaphore共有とConsole Swapchain Presentへ接続する。通常表示は画像readback／CPU画像転送0を要求する。要求時の1080p RGBA8診断8,294,400bytesは通常wire／完全Snapshotへ埋めず、別の診断保存物として扱う。

専用Deferred MemoryBudgetとPost／Buffer／History予算は別の契約。Guide付き標準layoutの1080p専用論理量104bytes／pixelは既定64MiBを超えるため、作者が明示的に十分な容量を選ぶ。256MiBの専用上限を全VRAM予算と解釈しない。native allocationの実量は別観測とし、共通RendererのGPU画像を完全Snapshotへ保存しない。

## ゲーム側C#の最小制作例

`cooker`、`basePaths`、`sceneFrame`は既存の開発Compiler、固定Renderer製品、公開Scene入力。`settings`は同一Render／Output寸法の16〜256、`effects`は保存する既存UI／effects製品とする。Scene ID `world`／Camera ID `view`を使う。Compile／Cookは開発時だけ必要で、Console／Shippingのowned復元は元Compilerや作者pathを参照しない。

```csharp
var job = new RenderAuthoringJob(cooker);
using var session = job.CreateSession(basePaths, settings, effects);

var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
lighting.SetLighting(new RenderLighting([
    RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 2f)
]));
var authoredLight = lighting.BuildRadiance("lighting",
    MaterialLighting.Direct(lighting.Graph, lighting.Surface));

// このProfileではBloom／FXAAの省略を作者が明示する。
var profile = new RenderTargetProfile("deferred-screen", 1, "windows",
    ["deferred-surface-v1"]);
var result = job.TryApply(session, session.Revision, sceneFrame, "world",
    settings, effects, c => {
        var source = c.Deferred("geometry", "world", "view", authoredLight,
            memoryBudget: 256L * 1024 * 1024);
        var screen = ScreenSpaceEffectsAuthoring.Build(c, source, "screen",
            new ScreenSpaceEffectsOptions(256L * 1024 * 1024) {
                HierarchyLevels = 3, Temporal = true
            });
        return screen.Output;
    }, profile);
if (!result.Applied)
    throw new InvalidOperationException(result.Diagnostics[0].Code);

File.WriteAllBytes("deferred-screen.dpv", job.SaveCurrent(session));
```

これは公開制作APIの構成例であり、2Quad fixtureの画質やConsoleゲームのSceneを新しく作る例ではない。独自Materialはlighting-free SurfaceとしてDeferred producerより前に登録する。作者がchannel配置や照明式を変える場合も、同じ公開layout／typed reader／Cook／owned候補の契約を使う。

## 完全診断の意味と出所

ColorはDeferred HDR→作者Post→UIを通した最終RGBA8。Depthとexact uint ObjectIdは、そのColorと同じ完了frameのG-buffer画像をcopyする。旧Forward attachmentを診断だけのために描いたり、その古いpixelsを採用したりしない。Normal／作者Roughness／Identity／rigid Motionは同G-buffer／View／Cameraと前完了frameの公開guide契約へ接続する。

旧full frame DTOはColor／Depth／ObjectId／Shadowのplaneを維持する。Deferredでは旧legacy Shadow producerを実行せず、Profileに応じた512／128角の互換Shadow planeへhost側でclear値1を明示生成する。これはGPU Shadowのreadbackではなく、「このplaneに対応するlegacy producerなし」を示す互換値であり、観測にもその意味を出す。独立照明側のDirectional Shadow mapを旧planeへ黙って置き換えない。専用ShadowはDeferred照明の独立Resourceであり、既存Inspectの出所と区別する。任意mapを選んで読む新しいConsole／ROI操作の完成を本工程に含めない。

完全frameのSourceEntityId／Mesh／Material出所、実G-buffer Geometry／lighting／Guideの製品hash・layoutとPass／Resource、現在Binding、History／Motion状態を機械可読のRenderer観測へ接続する。`deferred.geometry`／`lighting`／`guides`が選択したproducerの出所を示し、layout／cacheKey／実image・outputBuffer／sourceDrawRevisionを辿れる。既存Material Program欄のForward製品は所有した共通Materialの情報であり、`drawnForward`と選択producer観測を区別して実G-bufferのfragment製品と混同しない。GPU timestamp／ExecutedBarrierは現状PostとGuide image copyの区間だけであり、G-buffer／照明／Guide Computeを含む全Deferred GPU時間を示したことにしない。

HistoryまたはMotion付きPreviewの同じ診断frameを完全Captureへ拡張する時は、保持attachmentのcopy-onlyを使う。その保持frameのCapture／選択／Source／Snapshot取得だけでG-buffer再Draw、History Store／swap、Motionの前完了frame更新を行わない。History／Motionなしの既存Captureが毎回Drawする経路とは区別する。完全frameがない、異なるVisual／epoch、変更されたScene等は既存の検査に従い、保持pixelsを誤ったSnapshotへ結び付けない。copy-onlyの追加診断submissionを、通常GPU-onlyの3／4serial submissionと合算した性能認証にしない。

## 保存・候補交換・Reload・Runner再接続

完全SnapshotはSimulation、入力記録、pending、Visual owned payload、code／sim／render epochを保存する。描画PackageはGeometry／照明／Guide／Post製品、layout、現在Material／Uniform／Light／Cube／Shadowの値と宣言を所有する。Scene／Camera／SimulationはゲームのSnapshotから再構成し、GPU History pixelsと前完了Camera／pose tableは保存しない。

新Rendererと別Runnerはinitial値からcoldで再蓄積する。warmとcoldのColor同値を要求しない。独立cold Renderer同士、Reload後とRunner再起動後は同じScene・tick・蓄積順で比較する。Camera cut、branch、SimEpoch変更、Tick後退は既存共通Resetを使う。正常な`gpuFrame`要求は描画frameを進めるが、診断の同frame再取得はadvanceしない。

正常Asset候補は同じSimulationを保持してRenderEpochを進め、完全診断Rendererをcoldで作成する。成功の完全Snapshotを受理した後にGame Viewの旧共有接続を回収し、新しいowned Rendererの画像／Semaphoreを接続する。Runner再起動は完全Snapshot同値の新PIDを受理し、新しい共有接続で実Presentを確認する。単なる新handle作成やSceneの読込を再表示の成功と扱わない。今回のprobeが確認するReloadはowned Asset再適用と同一codeのexact Runner再起動。変更C# codeのMethod更新、変更製品へのcode Reload、失敗Build修正の再試行を本Deferred統合で追加認証したことにはしない。

不正Package／非適合候補の拒否では、受理済みSnapshot、完全frame、RenderEpoch、診断History／Motionを保持する。候補が失敗しただけで有効なGPU共有接続を交換しない。GPU数値失敗の一般保持は公開制作Sessionの確認範囲と、Console probeで実際に扱う候補を分けて記録する。Apply結果が不確実な一般Runner失敗を成功拒否として取り扱わない。

## 起動・確認入口

通常の可視起動は既存CLIを使う。これはowned製品の読込とConsole／Game View表示の入口であり、EditorでShaderをCookする操作ではない。

```powershell
eng/engine.ps1 project open `
  --path src/Samples.GravityGate/Samples.GravityGate.csproj `
  --pipeline <deferred-screen.dpv> --gpu-game-view

eng/engine.ps1 render pipeline inspect-deferred --payload <deferred-screen.dpv>
```

専用の確認入口は次のscriptとする。入力は既に所有したDPV5と固定Renderer／development製品で、Authoring IR／Slang／Cookを毎回再生成しない。Console本体はCoreCLR、SampleゲームはCoreCLR／NativeAOT、SDK v2生成ゲームは今回CoreCLRを確認対象にする。

```powershell
pwsh -NoProfile -File eng/verify-development-deferred-pipeline.ps1 `
  -OutputDirectory artifacts/deferred-console/new-run `
  -Pipeline <deferred-screen.dpv> `
  -ShaderDirectory <fixed-pipeline-shaders/a> `
  -DevelopmentShaderDirectory <fixed-development-shaders/a> `
  -Runtime Both -SdkV2
```

低水準入口は`Engine.DebugConsole --game-development --deferred-pipeline-probe --pipeline <owned>`。実装と最終原本は専用進捗を参照する。通常起動と確認probeを分け、probe成功を通常ゲームの品質・性能認証へ読み替えない。`-ConsoleDirectory`／`-InputFile`で固定buildと入力を渡せる。`-Runtime NativeAOT`はSample NativeAOTだけ、`-Runtime CoreCLR -SdkOnly`はSDK v2 CoreCLRだけを選ぶ。

確認は同frameのDeferred出所と4 History／Motion、通常1080p実Present／画像転送0、完全Snapshot、2別PID cold復元、成功Asset Reload・Runner再起動後の再接続と同蓄積順表示、不正候補保持、全正常producer／consumer／NT handle回収を対象とする。実consumer Child Window／Swapchainを1280×720へ変更してPresentし、1920×1080へ戻して再Presentする。共有producerは同じ1920×1080画像・同じ接続を保持し、consumerが縮尺合成する。任意render extentの再構築を黙って加えない。

integration-v2の各ケースは実Present14回（1080p13回・720p1回）、通常画像readback／CPU画像転送0、2 exact交換・5 Runner接続を確認した。各正常producer11 Renderer・Created／Destroyed3,333／3,333、consumer4 Renderer・93／93でlive／allocation0。初回起動の旧Forward Rendererも回収集計へ含む。owned497,973bytesと完全Snapshot850,783bytesはそれぞれ512KiB／4MiB以内で、SnapshotにはGPU pixels checkpointを追加しない。NT exportとconsumer handleは各36／36、process handle各4／4で、接続ごとの原本と失敗runは専用進捗を参照する。

Build／GPU操作を排他にし、Console確認中は`src / eng / assets / tests / spec / third_party`を編集しない。通常`Play`はinventory差を検出して完全Snapshot同値のRunnerへ切り替わる場合があるため、probeはPlay後の実Client・PID・Tick・Present counterへ再bindする。想定した旧PIDのcounterを測って失敗／成功を判定しない。正常交換ごとのexact Snapshot receiptから期待接続数を求め、全接続の資源回収を確認する。

## 限定範囲

Windows同GPU、単一View、不透明rigid、Nearest donor、固定Gravity Gate Scene／SDKを対象とする。固定ゲーム登録のMotionIdentityは`gravity-gate/<SourceEntityId>/registration-1`であり、生成削除する一般Entityの登録世代管理を完成したものではない。fixtureの材質IDとゲームIDが違えば既存fallback Material契約を使い、その表示を材質等価の証明にしない。

広いSceneの画質、反射元Motion、skin／deformer／透明、任意Camera編集、GPU pixels checkpoint、動的登録、任意extent Resize、変更code／実C# Method差し替え、他Target実行、SDK NativeAOT、Console本体AOT、全Deferred GPU時間／長期安定60FPS・物理scanout、LLM制作成功率、全旧回帰・CI・正式保存点は今回の統合probeの認証対象に含めない。主経路が通った後は、新たな重要な不具合や懸念に必要な確認へ絞り、次の描画開発へ進む。
