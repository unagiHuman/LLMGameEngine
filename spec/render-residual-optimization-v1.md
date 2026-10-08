# 描画準備・Main採用・Present・背景Reload v1

2026-10-09。対象はWindows Vulkanの専用render threadとGraphicsShowcase Live。実装・測定の進捗は[追加最適化の進捗](../plans/render-residual-optimization-progress.md)へ記録する。本書は契約を定め、性能改善・安定60FPS・他Targetの完成を保証しない。

既存の[render thread・GPU frame同時進行](render-thread-v1.md)、[owner直接出版](render-host-publication-v1.md)、[Uniform準備・Source監視](render-uniform-watch-v1.md)の契約を維持する。Scene／Shader／Pass／Resourceは同じ公開C#から構築し、今回の最適化のためにSample専用Shaderや固定Pass列を追加しない。

## 公開境界と所有

- Simulationと実行中moduleはMainが所有する。GPU／native資源は専用render ownerが所有し、背景CPU workerへ渡さない。
- `RenderFramePacket`は検査済みの私有`RenderSceneFrame`と数値更新を渡す入口。`ParameterUpdates`の公開取得は新しい配列を返し、内部readonly viewはpacket生成時の一つを使う。Shader定義の公開Uniform取得も私有値を変更しない。
- 公開可変`ForwardFrameInput`の互換入口は従来どおりcopy・検査する。typed packetの私有入力に認めた再利用を、その入口の可変配列へ広げない。
- Liveの受理済みframeは最大2件。公開Taskのcontinuationは非inlineのままとし、owner側の枠解放と正しい成功／失敗の確定後に出版する。完成通知の再実装や無界queueは追加しない。
- GPU Fence完了、共有sourceのRelease、Present資源の退役、画面scanoutは別の完了である。前段の完了を後段の証明として使わない。

## Material／AssetのCPU hash再利用

`ForwardRenderer.InspectMaterialHashes()`、threaded rendererの`InspectMaterialHashesAsync()`、退役receiptの`MaterialHashes`で観測する。観測型は次のとおり。

```csharp
public sealed record RenderMaterialHashObservation(
    int OwnerThreadId, string Mode, int Count, long Hits, long Misses,
    long Builds, long CapacityFallbacks, long Pruned, long Failures,
    long StorageBytes, bool Closed);
```

cacheはrenderer別・Material ID別に最大128件。engine所有のBinding／Shader／Textureのexact参照と、現在のShadow／field資源のidentityを照合する。公開可変fallback RGBAはhit時にも値を照合し、検査済み4bytesだけを保持する。128件を超える新しいIDは旧完全hash計算へ戻る。

旧hashのbyte identityを維持し、Uniform・Lighting・現在のProjection値は既存の値hash／uploadで更新する。hash構築失敗は旧entryを保持し、Scene検査成功後に消えたIDをpruneする。CPU hashのhitやentry更新は、Draw成功・GPU Fence・History受理・Backend検査・native資源再利用の証明ではない。Material／UV／Texture容量／Shadow／field producerの検査を省略しない。

`StorageBytes`は保持したfallback RGBAのみを数え、辞書metadata・一時割当・native容量は含めない。Clearで参照と件数を解放し、累積counterと`Closed`を退役後の観測へ残す。

## Present応答待ち中のrender採用

Live Mainは応答Taskと受理済みrender FIFOの先頭Taskだけを有界に待ち、renderが先に完成すれば`SendReadyDraws`をpumpする。新しいframeをこの待機中に生成せず、最大2件とFIFOを維持する。両方がreadyなら必要な応答を優先し、失敗・cancelもreadyとして元の例外型／tokenで受け取る。

30秒の絶対deadlineはpumpを繰り返しても延長しない。helperはMain専用で、privateなTask 2枠をfinallyでclearする。常時1ms poll、frameごとの`WhenAny`／continuation／timer Taskは追加しない。BCL内部の待機割当までゼロと主張しない。

`CompletionWait`観測の`Calls`／`BlockingWaits`／`RequiredReady`／`RenderReady`／`Timeouts`はMainの待機経路のcounterであり、GPU待機時間ではない。`RetainedTasks`は呼出し終了時0となる。旧connectionの共有Releaseは、そのframeを提出したowner・connection・sequence・slotへ返す。

## 有界Present context

Live consumerは既存の`SharedGpuPresenter.PresentPipelined`を2 contextで使う。独立したShowcase consumerの既定は1 context、公開pipelined入口の許容は2～3。使用中contextを退役させてから再利用し、上限を増やしてproducerの共有slotを上書きしない。

source画像copyのFence待ちとexact Releaseは維持する。その後のPresent retirementを有界に重ねる構成であり、source copy Fenceの省略やGPU readbackの追加ではない。Capture、Resize、connection切替、Closeでは既存のPresent drainを実行し、Close時の最終観測を返す。

`QueuedPresentCount`／`PendingPresentCount`／`PeakPending`／`PresentFenceWaits`／`PresentFenceCompletions`／最後の完了sequence・slotを区別する。Present完了counterはmaintenance1による資源退役の観測であり、物理scanoutや長期の表示cadenceを保証しない。

## 一般宣言からの背景GPU候補準備

公開入口は保存済みDPVを必須にしない。

```csharp
public sealed record PreparedRendererDeclarationRequest(
    RenderThreadRendererDescriptor Descriptor,
    RenderFramePacket Frame,
    string FiniteValidationShaderPath,
    bool ValidateFiniteReference = false);
```

次は、既に公開C#で作成したPlanとSceneを候補準備へ接続する例。呼出しthreadがSetのcreatorとなる。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

static PreparedRendererSet BeginCandidate(
    ForwardShaderPaths shaders, RenderPipelineSettings settings,
    RenderPipelineShaderPaths passes, RenderSceneFrame scene,
    string sceneId, string finiteValidatorSpv,
    IEnumerable<RenderShaderParameterUpdate> parameters)
{
    var descriptor = new RenderThreadRendererDescriptor(
        shaders, settings, passes, gpuPresentation: true);
    var packet = new RenderFramePacket(scene, sceneId, 1, parameters);
    return new PreparedRendererSet(new PreparedRendererDeclarationRequest[]
    {
        new(descriptor, packet, finiteValidatorSpv)
    });
}
```

`Settings`と`PipelinePaths.ColorPipeline`が必要で、不足は`RENDER_BACKGROUND_DECLARATION_PIPELINE_REQUIRED`。requestは1～2件、packet数値更新は最大128件、Scene ID／Pass IDは非空・最大128文字、sequenceは正数。保存DPVの512KiB上限を変更せず、実Planの形式・容量・Capability・所有検査も維持する。Shader製品pathの内容は候補準備終了まで固定する。

array overloadは既にownedなdescriptor／packetを受け取る。factory overloadのcallbackはprivate GPU準備laneで実行するため、別thread所有のcooker／制作actorを捕捉して使わない。Liveの常駐CPU workerはarray overloadへ渡す。

private GPU laneはprocess内で一つ。候補を順番に生成し、GPU1の同期warm Drawと16bytesのfinite診断を完了する。`ValidateFiniteReference`は開発用の完全referenceとの一致検査を追加する。通常表示の画像転送へ追加しない。未対応入力やnonfiniteは具体的に拒否し、Passを暗黙削除しない。

creator threadはreadyを確認し、`TakeRenderThreadCandidateAsync(index, host, gpuFramesInFlight)`で未共有・idleな候補をGPU ownerへ渡す。hostがqueueへ受理した時点で所有が移る。受理前の失敗はSet側、受理後のadoption失敗はhost側が候補を保持・回収する。private warm時の容量と、adoptionで明示選択するGPU1／2は区別する。

`Dispose`は準備cancel／未取得候補退役を要求し、`Completion`完了と回収観測の確認までleaseを終了した扱いにしない。accepted rendererはSetが破棄せず、共有consumerのexact Releaseを得たGPU ownerが退役する。

## Liveの常駐CPU workerとmodule opt-in

`IRenderLiveBackgroundModule : IRenderLiveModule`を明示実装したmoduleだけが、private候補のconstructor／初回Frame／Compose／Parametersをworker上で実行し、その後Mainへ排他的にhandoffできる。実行中moduleをworkerへ移さず、Simulationの所有も移さない。handoffに耐えないthread専用actorを候補が保持する設計は対象外。

`Compile(..., requireBackgroundHandoff: true)`はemit／load後にmarkerを確認し、未宣言ならconstructor実行前に`LIVE_BACKGROUND_HANDOFF_NOT_DECLARED`を返す。未宣言moduleはMain同期authoringへ戻す。初回起動もMain同期経路を維持する。

常駐workerは自分でcookerを生成・利用・破棄し、ExecutionContextを継承しない。CPU active1＋最新pending1＋ready1を上限とし、ready未取得中は次を作らない。Liveのprivate GPU準備Setは同時に1つ。新しい変更は最新要求へ置換し、古いCPU結果やGPU候補は退役完了後に捨てる。workerはpublish後にcandidate参照を渡し、Mainだけが以後のmoduleを使う。

Source監視の150ms debounceと強制refreshの完了gateを維持する。途中の変更で候補をcancelした後、Sourceが同じfingerprintへ戻った場合も再要求する。Compile後とauthoring後のfingerprint一致は変更検出guardであり、複数ファイルのatomic snapshotやcompiler内部SourceHashとの同一hash領域を保証しない。通知漏れ等は既存の低頻度照合で収束させる。

旧Playは準備中に継続し、採用直前だけ旧render／Present／Releaseをdrainする。候補失敗・supersedeでは旧activeを保持する。成功した候補をownerへ移し、共有再接続を成立させてから旧ownerと旧moduleを退役する。再接続失敗や未Releaseを成功回収扱いにしない。

CloseはGPU候補lease完了／回収確認、常駐worker join、cooker解放、compiler終了の順を守る。GPU準備の`Completion`未完了ならcandidate／ALC参照を保持し、native回収不完全も別に失敗として報告する。workerの任意moduleコードは強制abortしないため、callbackが戻らない場合の有限時間Closeは保証しない。弱参照のALC監査は最大64件で、超過を報告し、全件回収の証拠にしない。

## 比較flagと診断

flagは対象owner／Main／consumerの生成時に固定する。`1`以外は新経路を選ぶ。

| flag | `1`の旧経路 | 新経路 |
| --- | --- | --- |
| `ENGINE_RENDER_LEGACY_MATERIAL_HASHES` | `legacy-hash` | `exact-input-cache` |
| `ENGINE_SHOWCASE_LEGACY_COMPLETION_WAIT` | `blocking-reply-wait` | `pump-render-while-reply-wait` |
| `ENGINE_SHOWCASE_LEGACY_PRESENT_RETIREMENT` | Live consumer 1 context | Live consumer 2 context |
| `ENGINE_SHOWCASE_LEGACY_BACKGROUND_RELOAD` | `main-synchronous` | render host使用時、宣言済みmoduleの`resident-cpu-private-gpu` |

専用ownerは既存の`ENGINE_SHOWCASE_RENDER_THREAD=1`でopt-in。GPU2は`ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT=2`と対応Planの検査を引き続き要求する。CPU Jobsの既定worker0、Source監視の比較flag、通常画像転送0の契約は変更しない。

focused入口はProbeの`render-material-hash-api-probe`、Liveの`completion-wait-check --output <new>`、`reload-preparation-check --output <new>`。これらの存在と実行結果は区別し、Build／確認の成功件数は進捗に記録する。

## 時間観測の解釈

`ENGINE_SHOWCASE_FRAME_TIMINGS=1`等の既存観測で、入力準備、owner実行、native Submit、Fence観測、Task出版、Main採用、pipe送信／応答、共有Ack、consumer copy／Present退役を分ける。frame記録は最大16,384件の指定容量に制限し、落とした件数を報告する。

各processのStopwatch時刻と周波数はそのprocess内の差分へ使い、異なるprocessの絶対ticksを直接減算しない。GPU2ではframeとphaseが重なるため、各phase時間を合算してframe総時間にしない。native pendingやFence観測までのwall時間は、GPU shader時間に加えてownerの観測・OS scheduling等を含む。GPU timestampを取得していない条件でGPU実行時間へ読み替えない。

consumerのcopy Fence、Present退役、Main採用遅延を区別し、Task出版stampは出版処理の開始を示す。startup／warm／Captureを含む累積counterと定常frameの集計も分ける。process累積割当、現在threadの割当、保持managed容量、native peakは別の量として記録する。
