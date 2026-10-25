# エンジン上限 第1段階A・Bの実装と確認

2026-10-26。着手指示は2026-10-25。[作業指示書](engine-limits-phase1ab-workorder.md)と[設計書](engine-limits-unity-parity.md)に基づく。

## 結果と作業場所

`engine` の `1292d4c` から `codex/engine-limits-phase1ab` を作り、`artifacts/worktrees/engine-limits` だけで実装した。repository rootと既存engine worktreeのSourceは変更していない。指定された2計画書を同byteでコピーした。

明示した `DeviceBudget` で、小さいGraph／作者／Shaderの件数枠を入力予算と所有メモリ予算へ置き換えた。実device能力を公開し、最終ABIと実確保を検査する。**旧presetが既定のままである。** 旧APIのbinary入口、旧schemaの意味とhash、型・所有・寿命・数値の検査を維持する。

このbranchへのcommitまでが今回の範囲。engineへのmerge、push、SDK公開は実施しない。公開APIの詳細は[契約](../spec/render-device-budget-v1.md)を参照する。

## 実装した契約

| 領域 | 実装 |
| --- | --- |
| 実deviceの取得 | `RenderDeviceLimits`、`RenderDeviceMemory`、`RenderMemoryHeap`。通常descriptorのstage別／全set、buffer range、push、画像寸法、workgroup、framebuffer、heap size／budget／usage |
| 出所の分離 | 実機snapshot、既存の実装経路、offline宣言を分離。実layout検査はrenderer内部の取得値を使う。`PhysicalDeviceIndex` の明示選択を追加 |
| 予算 | `RenderBudgetPolicy`。互換の64MiB、自動の暫定1/16・最大256MiB、明示byte予算。入力、実native、CPU staging、旧owner／候補／退役待ち、追加in-flight余裕を扱う |
| 集計 | Planの論理payloadとruntimeの実確保を別表示。旧storage／geometry／Deferredの重なるUsedBytesを足さない。History両面を明示 |
| Graph／作者 | `RenderGraphCapacity.DeviceBudget`、`RenderResourceProfile.DeviceBudget`、`RenderAuthoringResourceProfile.DeviceBudget`。件数はInspectと警告へ移す |
| Shader | `ShaderCapacity.DeviceBudget`。Native、nodes、資源数を入力予算で扱い、自動追加bindingを含む最終layoutを実deviceで検査 |
| 依存の修正 | uint再利用maskを全skip状態の完全比較へ変更。大きいtimestamp配列はpoolへ、descriptor一時配列はmanaged配列へ切替。積算・castをchecked化 |
| 保存 | Shader IR34、共通作者13、Color Plan36と `device-budget-v1`。旧schemaのwriterを暗黙に拡張せず、新presetとschemaの不一致を拒否 |
| 原子的な候補交換 | 予算拒否で旧owner／Historyを保持。constructor内で拒否した部分候補のteardownもsessionに返す |

自動presetの比率は確定していない。小さいGPU fixtureと海の1候補を確認しただけであり、代表Sceneの規模・解像度・同時owner数の選定前に既定へ採用しない。既定は互換のStandardを継続する提案とする。

## 変更したfile

- 共通API：`src/Engine.Rendering/RenderBudgetPolicy.cs`、`ShaderBudget.cs`、`RenderAuthoringDeviceBudget.cs` を追加。`RenderGraphContracts.cs`、`ShaderGraphBuilder.cs`、`ShaderContracts.cs`、`ShaderCompiler.cs`、`ShaderJson.cs`、`RenderAuthoringPlan.cs`、`RenderAuthoringResources.cs`、`RenderAuthoringResourcesJson.cs` を更新。
- 能力とruntime予算：`src/Engine.Rendering.Vulkan/RenderDeviceLimits.cs`、`RenderDeviceFactsJson.cs`、`RenderDescriptorBudget.cs`、`RenderRuntimeBudget.cs`、`ColorDeviceBudget.cs` を追加。`ForwardDevice.cs`、`ForwardRenderer.cs`、`RenderDeviceCapabilities.cs`、`RenderTargetCompositionJson.cs`、`RenderResourceBudgetInspection.cs` を更新。
- 作者・保存・変換：`ColorPipelineBuilder.cs`、`ColorPipelineJson.cs`、`RenderImageResources.cs`、`GeneralPassBuilder.cs`、`RenderShaderAuthoring.cs`、`VulkanRenderAuthoring.cs`。予算の継承を `ColorHistory.cs`、`ColorShaderReplacement.cs`、`DeferredLightingReload.cs`、`DevelopmentPipelineBudget.cs`、`DevelopmentPipelineProbeBindings.cs`、`RenderTargetComposition.cs` に追加。
- 実行と所有：`ComputeReuseGpu.cs`、`RenderPipeline.cs`、`ColorSampling.cs`、`ForwardFramesInFlight.cs`、`RenderGpuUploadStaging.cs`、`PipelineDevelopmentSession.cs`、`RenderThreadHost.cs`。完成Graphの入力予算を `RenderImageGpu.cs`、`DeferredPipelineGpu.cs`、`GeometryComputeGpu.cs`、`MaterialFieldGpu.cs` へ伝達。
- 最終layout／pool／dispatchの共通検査を `ForwardPasses.cs`、`ForwardGpuSharing.cs`、`DeferredFrameGpu.cs`、`DirectionalShadowsGPU.cs`、`ForwardTexture.cs`、`GBufferLightingGpu.cs`、`MaterialProgramsGPU.cs`、`GrassPopulationGpu.cs`、`PipelineFiniteValidation.cs`、`TransientBufferReuse.cs`、`NeuralPipeline.cs`、`UiOverlayGpu.cs` の該当呼出しにも接続。既存ABIと固定Shaderの意味は変更しない。
- 確認：`src/Engine.Rendering.PipelineProbe/EngineLimitsPhase1AbChecks.cs` と `eng/verify-engine-limits-phase1ab.ps1` を追加し、既存probeの `Program.cs` に入口を追加。文書は本書・公開契約・AGENTS先頭要約・コピーした指示書と設計書。

## 確認と証拠

正本はこのworktree内の `artifacts/`。確認出力は新しいdirへ分け、失敗runを上書きしていない。

| 対象 | 結果と証拠 |
| --- | --- |
| 最終Buildと境界fixture | [最終report](../artifacts/limits-final/report.json)。CoreCLR／NativeAOTで同じ75条件、各8 teardownのlive／allocation0を確認。Buildの警告0／error0 |
| Graph境界 | CPUで129資源／65Passを受理。旧ExtendedGeometryでは129資源と65Passをそれぞれ拒否。600資源／300Passを入力予算内でcompileし、所要時間をreportへ記録 |
| 数百件の実GPU | 作者161Computeを含む353資源／180Pass／180timestampの完成Graphを両GPUで実行。128Passを超えるtimestamp読出しのpool経路を使用 |
| 共通作者 | 33Buffer／34Pass／7Historyのschema13とhashを往復。Vulkanへ変換し、実GPUでBuffer値と描画を確認 |
| Shader境界 | Native33、nodes4097、資源9を実Cookし、GPU値を定数和／数値参照と比較。旧Shader presetは同じ境界を拒否 |
| 再利用 | 161件のretained Computeでindex0→32→64→0を更新。各frameの実行／skip Graphを区別し、uint shiftの衝突を排除 |
| 予算拒否 | 生存する旧ownerと新候補の実確保が重なる状態で拒否。部分候補のlive／allocation0、旧revision・History・描画保持を確認 |
| 実機能力 | Intel GPU0／RTX GPU1の設計書3章にある安定したlimits・heap sizeを全照合。budget／usageは瞬間値として保存。offlineの大きな宣言で実device検査を上書きできないことを確認 |
| 旧decoderとbinary入口 | [旧decoder](../artifacts/limits-old-decoder.json)は新宣言5件を拒否。[新版DLLへの差替え](../artifacts/limits-new-decoder.json)では同じ既存APIでcompileした実行物が新宣言5件を受理。旧constructorとGraph Compileの呼出しも成功 |
| 旧2例の非退行 | 変更前 `1292d4c` と変更後でTarget composition各47条件、Compute reuse各88条件が成功。[PNG 3枚](../artifacts/limits-legacy-png-comparison.json)と[Captureの色hash・Graph・native量](../artifacts/limits-legacy-capture-comparison.json)が全一致 |
| 追加の小さい確認 | [追加report](../artifacts/limits-extra-run-v2/report.json)。333資源／170Pass／170timestampを実行し全回収。共通作者のGPU接続も個別に確認した後、同じ狙いを最終の常設fixtureへ含めた |

再実行例：

```powershell
pwsh -NoProfile -File eng/verify-engine-limits-phase1ab.ps1 `
  -OutputDirectory artifacts/limits-new-run -Gpu -Runtime Both
```

`-LegacyExamples` で旧2例も実行できる。GPU0／1の設計表照合はこのPC向けである。新しい環境ではfixtureの実機対応表を用意する。SDK生成・公開を起動する入口ではない。

### 海のbrk1相当候補

元の `artifacts/breaker-whitewater-texture-20261025/candidate-brk1/source` を専用コピーへ取り出した。変更はPipeline.csのpreset宣言1行だけで、`DeviceBudget`、native 4GiB、入力64MiBを明示した。元候補は129資源／57Passで拒否されていた構成である。通常assetsと保存元は変更していない。

[集約](../artifacts/limits-tidal-summary.json)と[Live原本](../artifacts/limits-tidal-brk1-v2/live.json)。実1920×1080、Breaker固定Camera、AnimationStep .04、4frame／4Present、29作者Pass／5History、最終History各5frame。failure／cleanupFailureなし。producer952／952、consumer25／25、共有handle9／9、live／allocation0、consumer終了、retired context0を確認した。[実画像](../artifacts/limits-tidal-brk1-v2/consumer/aureole-4.png)も保存した。ファイル名aureoleは既存consumerの共通命名で、表示内容はTidal Coveである。

Live Compile 3,950.4221ms、警告0／error0。作者準備103,461.073ms、renderer準備86,326.9298ms、native peak 1,000,865,232byte。新しい空のCook／driver cacheを使った条件である。GPU stageは4標本32.681632〜34.381344msで、全frame時間・速度改善・60FPSではない。短い受理確認であり、泡の絵・時間品質・写実を受理しない。完成Graphの新しい実数はこのLive reportに公開されていないため、元の129／57を今回の新しい実測値へ読み替えない。

Liveの既存development lockには `Engine.Rendering.Live.Contracts` の依存が欠け、locked restoreが失敗した。既存Build helperのPrivateOffline／全Build fallbackをartifacts内で使用し、追跡lock・Live Sourceは変更しなかった。persistent Cookの工具path契約に合わせ、このworktreeへ固定Slangの同byte archive／binをコピーした。Live／SDK向けの新しい制作UI・公開例の反映を完了したとは扱わない。

### 途中の失敗を保持したもの

- `limits-run-v1`：4097個の有限定数を既定の検査展開でCookするとSlangがstack overflow。既存の `ReuseComputeConstantProofs()` を明示した最小fixtureで確認し直した。複雑な4097nodesを一般に安全にCookできると認定していない。
- `limits-run-v2`：新Color JSONのsamples8件検査が残っていた。新presetだけ予算へ切替後に再確認。
- `limits-run-v3`：最後のindex0更新が最初と同値だったfixture誤り。実装の「同値なら再利用」が正しく働いていた。異なる値で確認し直した。
- `limits-baseline-general`：変更前の一般Pass suiteが `general-invalid-usage` の拒否条件で失敗。成功扱いせず、既存2例の比較をTarget compositionとCompute reuseへ絞った。
- `limits-verify-v1`：確認wrapperの単一要素配列が文字列へ縮退した引数誤りを修正。
- `limits-verify-v2` のNativeAOT：既定batchがvswhere／whereを解決できず停止。短いprocess内PATHと既存native工具helperで解決し、後続のNativeAOT確認を完走。
- `limits-tidal-brk1-v1`：工具junctionをpersistent Cookが拒否。非reparseの固定工具コピーで解決。
- 追加ハーネスの初版は署名済みframe state hashの作成誤りで拒否。正しいSHA-256を作り、後続runで確認した。productionの検査を緩めていない。

## 第1段階C・Dへの申し送りとmerge判断

| 継続する項目 | 今回の扱い |
| --- | --- |
| Shader容量、保存、cache | SPIR-V／IR／Source等1MiB、DPV／TPB容量、展開8MiB、closureのslot24等、既存cache上限を維持。件数緩和だけで大きい制作物の保存・再ロードまで通るとは扱わない |
| Catalog | 変更しない。`RenderingAuthoringCatalog.cs` のColorPlanSchemaVersion30とreader36、nodes4096／Native32、sampledResources8、images8、extended24／96、histories4、authorPasses16／24等は旧presetの記載であることをDで明示する必要がある。Material Program／Scene／Temporal固有の枠は今回の対象外 |
| 公開経路 | LiveのUI、Catalog、SDK generator／配布SDK、WebGPUと他Targetの実limit交渉は未反映。特にWebGPUへVulkanの数値を流用しない |
| device／メモリ | 両GPUの `VK_EXT_memory_budget` ありを確認。拡張なしの実機、メモリ逼迫変動、全in-flight／共有表示との組合せ、長時間の複数owner churnは未確認。台帳外のdriver内部量は全VRAMへ含めていない |
| Cook／性能 | 新presetはOOM・極端なCook・driver timeoutを無くすものではない。Slangの大きい展開失敗と海の冷間準備時間を次工程へ残す。自動予算の比率は暫定。安定60FPS、一般画質、Unity相当全体は未認証 |
| 既定値 | 旧既定を保持する提案。新presetは明示opt-inを継続し、C・Dと代表Sceneの確認後に別判断する |

差分は64file、追加約1.9千行／削除約0.2千行で、コピーした2計画書と新しい日本語文書・fixtureを含む。

merge前の判断材料は、公開API／新schemaと共通のnative確保検査まで変更している点、旧2例と両Runtime／両GPUの境界を確認した点、SDK／保存の後段をまだ変更していない点である。ゲーム専用Sourceの変更は含めていない。今回は統合・配布の判断を行わず、指定branchへcommitして引き渡す。
