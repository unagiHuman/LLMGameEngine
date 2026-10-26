# 未Cook Compute／Geometry／Historyの共通制作契約

`Engine.Rendering` の `RenderAuthoringBuilder` に数値Compute、Copy、生成Geometry、Color／Numeric Historyを宣言する。宣言とTargetチェックはShader compilerやGPUを起動しない。Windowsでは `VulkanRenderAuthoring`／既存 `RenderAuthoringJob.Build`・`TryApply` が宣言をCookして既存 `ColorPipelinePlan` に接続する。通常開発のWindows CoreCLR／Vulkanと旧制作APIは維持する。

前工程のForward／Color契約は[共通制作APIとTargetチェック](render-authoring-target-check-v1.md)。今回の最小素材は[ResourceRecipe](../assets/showcase/render-authoring-resources/Recipe.cs)、結果・残務は[専用進捗](../plans/render-authoring-resources-progress.md)に記録する。

## 人が使う入口

Source checkoutを作業ディレクトリにしてPowerShell 7で実行する。出力は新しいfileを指定する。

```powershell
pwsh -File eng/engine.ps1 render example-resources --output resources-plan.json
pwsh -File eng/engine.ps1 render check --plan resources-plan.json --target windows
pwsh -File eng/engine.ps1 render check --plan resources-plan.json --target webgpu
```

`example-resources` は未Cookのschema2 Planを保存する。既存fileは上書きしない。`check` のexit codeは実装上実行可能0、未対応2、入力不正1。Shader経路とRuntime実装を分け、必要Feature／PassとStorage Bufferの宣言上限を診断する。実際のShader compilation、device limits、GPU画質・性能の認証は別の確認である。

このPlanをWindowsで動かす場合は既存Windows hostから次の入口を使う。`input` は既存の `ForwardFrameInput`、`paths`／`settings`／`effects` は既存Windows hostが保持する描画設定である。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var declaration = Showcase.CommonRendering.ResourceRecipe.Build();
var check = RenderTargetSupport.Check(declaration, "windows");
using var cooker = new ShaderDevelopmentCooker(engineToolRoot, newCookDirectory);
var job = new RenderAuthoringJob(cooker);
var built = job.Build(declaration);
var plan = built.RequirePlan();
using var renderer = new ForwardRenderer(paths, settings,
    effects with { ColorPipeline = plan });
renderer.DrawPipeline(input);
```

制作Recipe自身の参照は `Engine.Rendering` だけでよい。CompilerとVulkanはhost側が所有する。Reloadは `job.TryApply(session, session.Revision, declaration, settings, effects, input)` を使い、拒否された宣言やGPU候補を現在のrendererへ適用しない。

## Buffer、Compute、Copy

`StorageBuffer(id, extent, usage, lifetime, format)` は一つのbuilderが所有する宣言であり、この呼出しではGPU資源を確保しない。各Bufferは一つのCompute／ComputePair／Copy producerを持ち、読取側より先にproducerを宣言する。

| 項目 | 共通APIの値と意味 |
| --- | --- |
| Extent | `new RenderAuthoringBufferExtent(width, height)` は固定1〜512。`Render` は描画解像度、`RenderLevel(n)` は各軸を `ceil(render / 2^n)` で解決する。levelは0〜11。 |
| Format | `R32Float`／`Rg32Float`／`Rgba32Float` はFloat4出力の先頭1／2／4成分を保存する。sampleの不足成分は0で、alphaも0。 |
| Usage | StorageRead／StorageWrite／TransferRead／TransferWrite。既定 `All` はこの四つ。Geometry用には `All \| VertexRead` を明示する。 |
| Lifetime | 既定 `Retained`。`FrameTransient` は同frameの中間結果で、旧Vulkan backendの有限性検査・寿命に基づく再利用へ接続する。永続履歴やGeometryには使わない。 |
| UpdateMode | 既定 `EveryFrame`。`WhenInputsChange` は同じ宣言Uniform・View・producer世代に対する、renderer内の完了済み数値結果の再利用。Shader Cook cacheとは別。 |

`Compute(id, program, output, updateMode, uniforms, samples)` はCompute stage／Float4／semantic Noneの `ShaderProgram` を受ける。Uniform値とsampleはProgramの宣言に完全一致させる。sampleには `RenderAuthoringSample.Buffer`／`NumericHistory`、既存Color／History／Depthを使う。

```csharp
var b = new RenderAuthoringBuilder();
var source = b.StorageBuffer("source", new(8, 1));
var copy = b.StorageBuffer("copy", new(8, 1));
var g = new ShaderGraphBuilder();
var program = g.Build("fill", g.Constant(new System.Numerics.Vector4(1, 2, 3, 4)));
b.Compute("fill", program, source);
b.Copy("copy", source, copy);
var declaration = b.Build(b.ToneMap("tone", b.SceneColor));
```

`ComputePair` は `ShaderGraphBuilder.BuildComputePair` の二つの出力名と、`RenderAuthoringComputeOutputBinding` の名前を一致させる。二つの宛先は別Bufferで、RGBA32Float・同Extent・同Lifetimeを要求する。二つを一回のdispatchで書く。Copyは同Extent・同Formatの別Bufferへ全bytesを移す。

FrameTransientはframe後の `ReadPipelineTensor` で直接読めない。診断値を残す場合はframe内に同Extent／同FormatのRetained BufferへCopyし、そのBufferを明示readbackする。中間寿命を診断のために暗黙延長しない。

`WhenInputsChange` はRetainedに限る。今回の共通sample範囲では、読取Bufferも先行するRetained／WhenInputsChange Computeの結果であることを要求する。History、SceneColor、Depth、Copyの結果を入力として再利用する宣言は拒否する。Geometry上流にはEveryFrameが必要である。Texture／Cubeの直接制作bindingを含む旧Vulkan APIの全範囲を、この初回共通Resource APIに含めない。

packed Formatが出力またはsampleに含まれる場合、Windows adapterが対応ABIを選んでCookする。RecipeがABI文字列やSPIR-V pathを選ぶ必要はない。

## Geometryの実行前依存

`GeometryVertices(meshId, vertices, bounds)` はcallerが供給する既存Meshの頂点streamだけを置き換える。Meshのindices、Scene instance、Materialは既存の共通Scene APIで供給する。Mesh自体やSceneをこのPlanへ自動保存しない。

頂点Bufferは固定Extent・Retained・RGBA32Float・VertexRead付きとし、一頂点を二つのFloat4へ配置する。

| Float4 | 成分 |
| --- | --- |
| 第1element | Position.X、Position.Y、Position.Z、Normal.X |
| 第2element | Normal.Y、Normal.Z、UV.X、UV.Y |

これは既存 `ForwardVertex` の32byte ABIである。3〜65,536頂点、偶数element数を要求する。局所座標の有限Boundsを宣言し、実行時のGeometry guardで有限性・Normal・包絡を検査する。instanceは既存のrigid world契約に従い、拡大縮小やshearを含めない。通常描画の画像転送は不要だが、既存Geometry guardの16byte検査receiptは維持する。

Buildは頂点BufferからCompute／Copyを遡り、Raster前の依存閉包を `InspectGeometryPrepassIds()` へ記録する。上流もRetained／EveryFrameとし、数値BufferとNumeric Historyだけを読める。SceneColor、Depth、Color Historyへの依存はRaster前には解決できないため拒否する。Geometry用VertexRead Bufferは必ずMeshへ結び付ける。

`RequireWorldSpaceFixedGrid(meshId, vertices, width, height, objectId)` は宣言済みのGeometryへ明示契約を追加する。Bufferは `width * 2` × `height`、ObjectIdは非zero。callerは一つのidentity World instance、規定のindexed-grid topologyと正確なUVを供給し、Windows backendが実frameで照合する。任意Mesh、一般LOD、未知の頂点対応へ拡張する宣言ではない。Gridはwidth2〜256、height2〜512、総頂点65,536以下・総index196,608以下。

## Color／Numeric History

`History(id, space, initial)` はLinearColorまたはSrgbColorの描画解像度History。`NumericHistory(id, extent, initial)` はsemantic NoneのRGBA32数値Historyで、固定／Render-relative Extentを選べる。各Historyには一つの `StoreHistory` を必ず宣言し、前の完了frameをsampleする。初期RGBAは有限値に限る。

Colorは `RenderAuthoringSample.History`、数値は `RenderAuthoringSample.NumericHistory` で読む。ColorへのStoreは同space・描画解像度、数値へのStoreは同Extent・Retained／RGBA32Float・TransferRead付きproducerを要求する。packed／FrameTransientの直接Storeは拒否する。

既定ResetScopeはShared。`HistoryResetScope(history, View)` はCamera／見た目に属する履歴として明示し、旧backendのView resetへ接続する。新GPU ownerや完全resetは宣言initialから始める。Plan保存はinitial・Store元・scopeを保持し、進行中のGPU History pixelsは保存しない。

| Uniformの役割 | 宣言 |
| --- | --- |
| animation clock | `HistoryClock(passId, uniformName)`。既存Shader／Computeの有限Float Uniformをclockとして扱い、値更新を見た目の変更だけとして全履歴resetしない。作者が時間の範囲・不連続を管理する。 |
| 数値状態の入力 | `NumericHistoryInput(passId, uniformName)`。Numeric Historyを読むComputeのFloat／Float2／Float3／Float4 Uniform。入力値の変更から既存数値状態を継続できる。 |

共通passIdは `user-` を付けないIdである。同じUniformをclockと数値入力の両方へ登録できない。数値状態入力を持つPlanではColor HistoryをViewへ分類し、当該ComputeがView Historyを数値状態として読むことを拒否する。scopeと役割を省略して履歴保持を推測しない。

`HistoryAppearanceScope` の既定はAllAppearance。TransparentLayer enumは将来接続のために存在するが、今回の共通schemaには透明MRT宣言がないためBuildで明示拒否する。既存Vulkanの透明層制作APIは継続利用できる。

## 保存形式と上限

従来の色処理だけの共通Planはschema1を維持する。Resource、History、Geometry、Extended profile、StorageBudget変更、History Uniform役割のいずれかがあるPlanはschema2を使う。schema2はBuffer／History／Geometry／pass metadataと未Cook Shader IR・Uniform値を所有する。既存 `ColorPipelineJson`／DPVのschemaを置き換えず、Windows adapterは同じ既存保存経路へ接続する。

`RenderAuthoringPlanJson.Parse` はschema1／2を読める。schema2では未知field、重複field、未定義Resource、偽のresource名、不要なpass field、数値spaceの不一致を拒否し、builderと同じ所有・依存検査を通す。Inspectで得た配列やUniform値を編集しても、作成済みPlanは変化しない。

| 制限 | Standard | Extended |
| --- | --- | --- |
| 作者Pass | 16 | 24 |
| 数値Buffer | 16 | 24 |
| History | 4 | 4 |
| Geometry入力 | 16 | 16 |
| StorageBudget | 既定64MiB、明示最大256MiB | 同じ |

Extendedは `new RenderAuthoringBuilder(RenderAuthoringResourceProfile.Extended)` で明示する。作者上限内でも、既存Forwardの実行graph／descriptor予算と追加History／Geometry passを越える組合せは `AUTHORING_GRAPH_CAPACITY` で拒否する。最大Geometry入力数を最大Pass数と同時に使用できる保証ではない。固定宣言bytesとGeometry安全streamの下限をBuildで検査し、render-relativeの実容量・device limitはWindows hostの描画解像度で検査する。Plan JSONは8MiBまで。既存保存物の容量上限も引き上げない。

主な拒否は `AUTHORING_BUFFER_OWNER`、`AUTHORING_BUFFER_PRODUCER_REQUIRED`、`AUTHORING_BUFFER_WRITER_DUPLICATE`、`AUTHORING_BUFFER_COPY_FORMAT`、`AUTHORING_COMPUTE_PAIR_NAMES`、`AUTHORING_GEOMETRY_PREPASS_UNSUPPORTED`、`AUTHORING_HISTORY_STORE_REQUIRED`、`AUTHORING_HISTORY_EXTENT`、`AUTHORING_NUMERIC_HISTORY_INPUT_VIEW_STATE_UNSUPPORTED`。未対応Targetは `TARGET_FEATURE_UNSUPPORTED` 等でPass／Meshへ結び付ける。修正は診断で示されたproducer、scope、usage、Formatを明示して行い、未対応の処理を黙って省略しない。

## 確認と残る範囲

```powershell
# 宣言・保存・Target診断とWindows adapterの確認
pwsh -File eng/verify-render-authoring-common.ps1 -OutputDirectory artifacts/resources-check-01 -Resources

# 固定Shaderを使ったWindows CoreCLR／Vulkanの対象GPU確認
pwsh -File eng/verify-render-authoring-common.ps1 -OutputDirectory artifacts/resources-check-02 -Resources -ShaderDirectory <fixed-shaders>
```

別checkoutの工具を読む場合は `-EngineToolRoot <source-checkout>`、共通Target CLIのWindows NativeAOTも確認する場合は `-NativeTargetTool` を加える。GPU操作は既存運用どおり排他にする。検証結果は専用進捗へ追記し、未実行を成功として扱わない。

2026-10-11の限定Windows確認ではschema1／2と旧Plan保存、3frameのGeometry／Numeric／Color History・画素の新旧完全一致、失敗候補の旧warm保持と回収、Packed／Pair／Copy／再利用の対象確認を行った。主runは後続fixtureの直接transient readでfailedの原本を保持し、同じEngine DLLでそのfixtureだけを修正した限定runがpassed。CoreCLR／Windows NativeAOTの共通CLIは三TargetのJSON診断と不正schema2の拒否診断が完全一致し、人の入口も確認した。詳細と未実行範囲は[進捗](../plans/render-authoring-resources-progress.md)を参照する。長期性能や全Targetの認証ではない。

今回の共通化は宣言とWindows adapterである。WebGPUは引き続きGravityGate専用profileであり、このResourceRecipeをBrowserで実行する汎用executorは未実装。Android host、完全なScene／Material libraryのTarget要求、Deferred／Material Field／透明MRTの共通宣言、SDKへの新規export・既存ゲームの移行、長期性能は後続である。
