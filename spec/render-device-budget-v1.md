# 実device能力と制作予算の公開契約 v1

2026-11-01：水面・海の便利 API が使う Shader の場面予算と Inspect は [水面作者 Shader 予算](water-authoring-device-budget-v1.md) を参照する。

2026-10-26。第1段階A・B・C・D。旧presetを既定に保ち、明示した `DeviceBudget` だけに適用する。Live・Console・Catalog・検証用SDKへの接続は末尾のD節を参照する。公開済みSDKの更新は別判断である。

## 能力の出所

- `ForwardRenderer.Capabilities.Limits` は、選択済み物理deviceの `VkPhysicalDeviceLimits` を取得した不変snapshotである。通常のstage別descriptor、全set合計、同時set数、uniform/storage range、push constant、画像各寸法、workgroup、framebuffer、allocation件数を公開する。
- `Capabilities.Memory` は初期取得、`QueryMemoryBudget()` は再取得である。heapごとにsize、device-local属性、利用可能なら `VK_EXT_memory_budget` のbudgetとprocess usageを返す。Intelの共有heapを専用VRAMと呼ばない。取得後の確保成功は保証しない。
- 従来の `Implementations` は、実装済み経路と既存の機能条件である。能力値そのものや他Targetの認証とは区別する。
- `RenderTargetCompositionJson.WriteCapabilities/ReadCapabilities` で宣言snapshotを受け渡せる。offline値を変更しても、renderer内部の取得値を変更できない。`ValidateDeviceBindings()` と実layout生成は常に内部の実値を使う。
- `ForwardShaderPaths.PhysicalDeviceIndex` はloader列挙順の明示選択である。省略時は実ドライバーを変換層より優先し、その中でdiscrete GPUを優先する。deviceNameが `Microsoft Direct3D12` または `Dozen` を含む場合は変換層として後順位にする。利用可能な実ドライバーがない場合は変換層を候補に残す。明示index指定は従来どおり尊重する。同一device UUIDで列挙されたaliasはメモリ台帳で合算する。

## 明示した予算

```csharp
var resources = new ColorPipelineBuilder();
resources.UseDeviceBudget(new RenderBudgetPolicy(
    nativeBytes: 256L * 1024 * 1024,
    inputBytes: 8L * 1024 * 1024,
    reservedInFlightBytes: 0,
    reservedUploadBytes: 0));

var shader = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget);
// または new RenderShaderBuilder(RenderShaderKind.Compute, ShaderCapacity.DeviceBudget)

var common = new RenderAuthoringBuilder(
    RenderAuthoringResourceProfile.DeviceBudget,
    new RenderBudgetPolicy(256L * 1024 * 1024));
```

`RenderBudgetPolicy.Compatibility` は64MiBと入力8MiB。既存の64MiB数値Buffer既定値とは別の、新presetの全所有量に対する保守的な出発点である。旧presetの64MiB／最大256MiBの論理検査は変えない。新presetでは `StorageBudget` をアプリが明示でき、個々のbufferは別に実device rangeを検査する。

`Capabilities.Memory.CreateConservativeAutomaticPolicy()` は、device-local各heapの保守的な空きの最小値の1/16、最大256MiBを使う**暫定の自動preset**である。OS・他process・旧ownerと候補の重複に余裕を取るための実験値であり、代表Sceneに対する最適比率や既定値として確定していない。宣言だけで実deviceのheap値を上書きしない。

確保前に、同じprocess・物理device上で生存する全 `ForwardRenderer` の実 `VkDeviceMemory`、CPU upload staging、今回の追加量を台帳で検査する。旧presetのownerも台帳に載せ、新presetの候補検査に含める。旧owner、新候補、退役待ち、in-flight専用bufferは実際の所有期間だけ重複する。台帳はrenderer間で排他される。

`ReservedInFlightBytes` は、まだ実確保していない追加分の余裕である。既に実確保されたslot資源を再び見積もって入れない。`ReservedUploadBytes` はCPU stagingの事前確保枠で、実stagingが枠を消費する。同じ実体を予約と実量で二重加算しない。native upload bufferはCPU配列とは異なる実体なので別に数える。staging配列の成長中は旧配列と新配列の重複も検査する。

拡張が利用可能なheapは追加確保直前にもbudget／usageを取得する。heap usageには既に存在する確保が含まれるため、台帳の全量をusageへ重ねて加算しない。アプリの所有量予算とheapの余裕は独立した拒否条件である。

## 件数からの切替と安全

| 入口 | 新preset | 互換経路 |
| --- | --- | --- |
| Backend Graph | `RenderGraphCapacity.DeviceBudget`。入力byte予算を割当前に検査 | Standard 64/32、Extended 96/48、ExtendedGeometry 128/64を保持 |
| Vulkan作者 | `RenderResourceProfile.DeviceBudget`。Pass、Buffer、History、combinedは入力と所有量予算で判定 | 既存4presetの件数を保持 |
| 共通作者 | `RenderAuthoringResourceProfile.DeviceBudget` | Standard／Extended／BoundedCompositionを保持 |
| Shader | `ShaderCapacity.DeviceBudget`。Native、nodes、資源数は入力予算で判定 | Native32／nodes4096／資源8を保持 |

件数はInspectと `InspectScaleWarnings()`／`ShaderBudgetInspection.Warnings()` に残す。`ResourceLimit/PassLimit(DeviceBudget)` の `int.MaxValue` は既存int表現の互換APIであり、実際の受理条件ではない。Graphは宣言文字列・配列・edge、Shaderと作者は宣言量とcanonical JSONを検査する。入力量は任意に無制限化しない。ShaderのJSONは既存2MiB、Color Planは1MiB、共通作者は8MiBも別に維持する。

Shaderの最終layoutには、自動のbuffer4／image1、Motion、Identity、cascade、Cube sampler等が追加される。全setのbindingをstage visibility別に集計し、通常descriptorのstage上限とset合計上限、同時set数、push範囲を検査する。sampler単体は `maxPerStageResources` に含めず、combined samplerは1資源として扱う。fragmentではcolor attachmentも加える。pool総set数を `maxBoundDescriptorSets` と比較しない。pool積算、query配列、寸法の積算はcheckedで扱う。

buffer確保ではuniform/storage range、image確保では2D/Cube寸法を検査する。ComputeのSPIR-V LocalSizeと実dispatch件数も取得したworkgroup limitで検査する。formatの対応、既存ABI、純粋な式、安全な数値、所有者、寿命、read-before-write、循環、型・色空間、IDと世代の検査は維持する。任意のVulkan拡張stageや任意のSPIR-V安全性を保証するAPIではない。

再利用Graphは全skip状態の完全比較を使い、32bit maskを廃止する。timestamp読出しは小さい配列だけstackを使い、大きい配列はpoolから借り、finallyで返す。Shader資源数に比例するdescriptor一時配列も大きい場合はmanaged配列へ切り替える。

## 診断と失敗時の扱い

`ColorPipelinePlan.InspectResourceBudget(width,height,...)` は既知の論理payloadを資源identityごとに一度数える。Historyのread/write両面を含む。旧storage／geometry／Deferredの検査は入力範囲が重なるため、各UsedBytesを足さない。

`ForwardRenderer.InspectResourceBudget()`、`PipelineDevelopmentSession.InspectResourceBudget()`、`RenderThreadRenderer.InspectResourceBudgetAsync()` は次を分ける。

- `KnownLogicalPayloadBytes`：Planから分かる論理量。
- `NativeAllocationBytes`：このownerの実native確保。alignmentを含む。
- `HostStagingBytes`：このownerのCPU upload配列。
- `OtherOwnerNativeBytes`／`OtherOwnerHostStagingBytes`：同じprocess/device上の旧owner等。
- 予約量、アプリ上限、二重計上を除いた全commit量、規模の警告、集計外の内訳。

論理payloadはnative量に加算しない。driver内部、pipeline／descriptor poolの非公開確保、他processの実allocation全量、任意の他backendは台帳外であり、全VRAM測定と呼ばない。

予算超過は `DEVICE_BUDGET_INPUT`、`DEVICE_BUDGET_LOGICAL`、`DEVICE_BUDGET_MEMORY`、`DEVICE_BUDGET_HEAP`、`DEVICE_BUDGET_HOST_STAGING` 等で拒否する。既存の候補交換境界で旧ownerとHistoryを保持し、部分確保した候補を破棄する。constructor内で拒否された候補のteardownもsessionの結果に返す。既存資源を暗黙に縮小・削除しない。

## 保存と互換性

- Shader IR schema34は `device-budget-v1`、入力予算、従来の意味を持つ内側IRを包む。旧schemaのwriter・意味・hashは変更しない。
- 共通作者schema13とColor Plan schema36は、同じcapabilityと予算を明示する。新presetとschemaの組合せが不一致なら拒否する。
- 旧decoderは新しい宣言を拒否する。旧presetを新decoderで読む場合も、旧件数で拒否する。旧public constructorと2引数Graph Compileのbinary入口を保持する。
- A・B時点ではShader製品1MiB、DPV／TPB容量、closureのslot resolver、Cook／driver cacheの上限を維持した。第1段階Cの追加契約は次節を参照する。配布SDKへの反映は別工程である。

確認入口は `eng/verify-engine-limits-phase1ab.ps1`。実機fixtureはこのPCの照合用である。IntelはvendorID `0x8086` とintegrated、NVIDIAは `0x10de` とdiscreteで選び、deviceNameでDozen／Microsoft Direct3D12を除き、deviceUUIDでaliasを重複排除する。各vendorが一意でない場合は失敗とし、番号や変換層への代替はしない。設計3章の数値は選択deviceと照合し、許容値を緩めない。列挙番号・UUID・選択理由は `device-selection.json`、既定選択の実GPU確認は `default-device-capabilities.json` に残す。他PCでは取得値の対応表を別に用意する。

descriptor集計とheap budgetの解釈は[Khronosのlimits](https://docs.vulkan.org/spec/latest/chapters/limits.html)と[memory budget](https://docs.vulkan.org/refpages/latest/refpages/source/VK_EXT_memory_budget.html)を参照した。Unityとの機能・画質・性能の同等性を認定する契約ではない。

## 第1段階C：Shader製品と保存予算

2026-10-26追加。旧preset、旧writer、既定値を保つ。`ShaderCapacity.DeviceBudget` のIRに明示した `InputBudgetBytes` を、生成Source、IR、SPIR-V、Reflectionの各fileにも適用する。Material／GBufferの共通製品は関連stageの最大予算を使い、各IR自身はそのstageの予算を別に検査する。旧IRは各file 1MiBで拒否する。IR入力の安全包絡2MiB、Native式4096文字、ABI・型・有限性・実device検査は維持する。この変更を任意サイズのShaderへの対応と解釈しない。

fileの読込長を所有copyの前に検査し、IRのhashをparse前に照合する。compiler出力もpackage読込前に長さを検査する。工具や製品のfile hashはstreamで計算し、hashのためだけにfile全体を確保しない。Compact Reflectionも選択した製品予算を使う。

`RenderResourceProfile.DeviceBudget` のPlanを保存するとDPV7を生成する。Planの `BudgetPolicy.InputBytes=N` から、`PipelineArchiveBudget.FromInputBytes(N)` により保存N、展開N、各file N、一時copy予算12Nを明示する。Shader自身のfile予算は引き続き別に検査する。旧PlanのwriterはDPV1〜6を継続し、暗黙に広げない。

読込側は `DevelopmentPipelinePackage.Load(bytes, budget)` または `ReadFile(path, budget)` を使う。`PipelineArchiveBudget(savedBytes, expandedBytes, fileBytes, workingBytes)` は読込側の上限であり、archive内の要求値で自動的に引き上げない。予算を渡さないDPV7読込は `DEV_PIPELINE_BUDGET_REQUIRED`。旧fileを予算つきAPIへ渡しても旧契約で読む。

### DPV7のbyte契約

すべてlittle endian。headerは80byte。余剰byte、予約外のkind、不完全展開を受理しない。

| offset | 型／長さ | 意味 |
| --- | --- | --- |
| 0 | ASCII 4byte | `DPV7` |
| 4 | Int32 | body種別。2＝Color、3＝Material library、5＝Deferred |
| 8 | Int32 | 正確な展開後byte数 |
| 12 | Int32 | 正確なBrotli圧縮byte数。file長−80と一致必須 |
| 16 | Int64 | 要求する各file予算 |
| 24 | Int64 | 要求する展開予算 |
| 32 | Int64 | 要求する保存予算 |
| 40 | Int64 | 要求する一時copy予算 |
| 48 | 32byte | 展開bodyのSHA-256 |
| 80 | 可変 | Brotli body |

bodyは既存の設定・file表の構造を使う。Colorだけは内側の `DPV2` magicも含む。各 `.spv` はuint32のbyte planeに分離して保存し、読込後に完全復元して既存manifestのhashを検査する。命令・float・Shader意味は変換しない。DPV7のversionがこの符号化を明示する。

Shader等の所有copyを作る前に製品サイズを検査する。設定、正規UTF-8相対path、昇順・重複なし、各file長、stream残量、総展開量、JSON・enum・製品hashを検査する。Shader参照は固定24slotではなく、正規の整数番号を持つarchive内の実在fileに限る。Material slotのresolverも同じ方式だが、Material Programの実ABI上限8は第2段階まで維持する。

一時量には既存所有製品、byte-plane pack／unpackの追加配列、raw body、圧縮用配列、読込copy、復元製品を保守的に含める。読込前の見積りは `8×展開byte＋2×保存byte`、書込前は `8×raw byte＋80`。`WorkingBytes` はこの既知のbyte配列量の上限であり、CLR object／辞書／JSON DOMやcompiler・driver内部を含むprocess全heapの実測値ではない。

### TPB3と旧保存物

`StaticProbePipelineAsset.Create(..., budget)` がTPB3を選択する。48byte headerのmagicをTPB3、versionを3とし、offset12に内側のProbe契約1または2を記録する。body長、SHA-256、canonical再encodeは旧TPBと同様に検査する。読込は `Load(bytes, budget)` を使い、予算なしは `PROBE_PIPELINE_BUDGET_REQUIRED`。外側copyと内包DPVの展開が重なる分も検査する。

TPB1／2のwriterとreader、SPB1／SPV1の独立した上限、Probe2件、bindingのenum・Cube形状・関連hash・明示pathの意味を維持する。新形式は旧readerでsizeまたはmagic/versionの具体的診断により拒否される。新版で以前から読めなかった過去の生成Sourceまで互換化する変更ではない。基点版と新版で読込結果を照合した範囲は[第1段階Cの進捗](../plans/engine-limits-phase1c-progress.md)に記録する。

### Cook／driver cache

`ShaderDevelopmentCooker` の5引数constructorで `ShaderCookCacheBudget` を渡すと、file、entry、memory保持、disk保持と各entry数を明示する。従来のconstructorとconstは維持する。新しいCook recipe／disk namespaceは予算profile・ABI世代を含み、IRのcapacity／入力予算、生成Source、compiler／archive hash、target、flags、binding ABIから作るdependency keyと併用する。

memoryは上限到達時に保持entryを退役し、返却済みのimmutable製品を変更しない。diskは専用namespace内の古い公開entryから、lock・path／reparse検査後にfile単位で退役する。再帰削除は使わない。snapshotと検証済み製品receiptも同じ予算profileを照合する。byte配列cacheとdecoded receiptは別の論理保持枠であり、合計managed heapをMemoryBytes以内と保証する値ではない。

driver cacheはdevice／driver UUIDとversion、compiler、ABI、制作profile／入力予算、明示cache予算をkeyへ含める。`ForwardShaderPaths.PipelineCacheBudget` の `DriverPipelineCacheBudget` でentry byte、保持byte、件数を指定できる。上限到達時は古いentryを退役し、不正cacheや保存失敗は通常のpipeline作成へ戻す。既定の64MiB／8件は増やさない。

### checkpoint／wireとCLI

`PipelineArchiveBudget.EstimateCheckpointBytes()` はbase64の4/3膨張に加え、JSON escapeの最悪6byte／文字と引用符を見積もる。残りのJSONと合わせて `ValidateCheckpoint()` で親の上限と比較できる。既存のcheckpoint64MiB、wire66MiB、control48MiB等は変更していない。旧Consoleのasset encoding／512KiBの入口を自動的に拡張しない。Console CLIはDPV7／TPB3に明示予算が未接続であることを診断する。

新archiveのCLI読込確認はPipelineProbeで行う。

```powershell
dotnet Engine.Rendering.PipelineProbe.dll pipeline-archive `
  --input large.dpv --input-bytes 67108864
```

`development-pipeline archive` も同じ入口である。Shader CLIは2MiBの安全包絡内でIRに明示された予算を検査する。これはC時点の記録である。Dの現在の接続は次節、Cの確認用入口は `eng/verify-engine-limits-phase1c.ps1`。

## 第1段階D：Live・Console・Catalog・公開SDK

2026-10-26。以下が現在の接続であり、上のC時点の「旧Console未接続」を置き換える。既定は旧presetのまま。検証用SDKのexportと公開済みSDKの更新は別操作である。

### 作者C#とLive

Moduleが `IRenderLiveDeviceBudget` を明示実装すると、ホストの通常準備と背景Reloadが、Composeより前に同じpolicyを適用する。

```csharp
public RenderBudgetPolicy DeviceBudget => new(
    nativeBytes: 2L * 1024 * 1024 * 1024,
    inputBytes: 8L * 1024 * 1024);
```

この2GiBは1080pの旧ownerと候補が重なる検証例の選択値であり、既定ではない。Pipeline C#からは、宣言前に `composer.Resources.UseDeviceBudget(policy)` を呼ぶ方法も使える。Shader自身の入力予算は別に `ShaderCapacity.DeviceBudget` と `inputBudgetBytes` を指定する。

`RenderLiveAuthoring.Compose(module,composer)` が共有の適用入口。予算を変更した候補は構造比較でも区別し、高速な値更新で実GPU検査を迂回しない。失敗候補は回収し、受理済みScene・History・revision・GPU所有を保持する。History画素の保存ではない。

入力、論理量、native確保、heap、descriptor／layoutの拒否には必要量と予算／device上限を含める。背景準備は `PreparedRendererSetObservation.FailureDetail` に詳細を保持し、機械判定用の `Code` を維持する。LiveのIキーで開く既存の診断表示と `component-inspection.json`、CLIの失敗出力へ同じ理由を渡す。

### 取得と保存API

- `RenderBudgetSupport.Query(renderer)` は選択実deviceのlimits、再取得したheap情報、現在のnative／staging／他owner所有量、互換policyを返す。旧公開constはそのまま残す。ConstをDLL差替え後の新上限の取得口にしない。
- `RenderPipelineArchive.Read(path,inputBytes)` はfile長を割当前に確認する。`Load(bytes,inputBytes)` はDPV／TPBを共通に扱い、`LoadProbe` はProbe archiveを返す。DPV7／TPB3は呼出側の明示読込予算が必要。旧形式には旧512KiBを適用する。
- `DevelopmentPipelinePackage.WithDeviceBudget(policy)` はDeviceBudgetの所有製品を保持してpolicyを変え、新しいDPV7候補を返す。GPU／Cookを実行せず、採用時に旧新ownerの重複を再検査する。
- Liveの既存保存入口はDeviceBudgetのPlanをDPV7へ保存する。Probe作者は `StaticProbePipelineAsset.Create(...,PipelineArchiveBudget)` でTPB3を保存できる。archiveの要求値だけで読込側の入力予算を増やさない。

### Console

```powershell
engine project open --path <project> --pipeline <pipeline.dpv> `
  --pipeline-input-bytes 8388608 --gpu-game-view
```

値はbyte。PowerShellの `eng/launch-project.ps1`／`eng/open-development.ps1` は `-PipelineInputBytes` を受け付ける。Consoleは起動者の `ENGINE_RENDER_PIPELINE_INPUT_BYTES` を別processのrunnerへ継承し、保存物の要求値でhostの入力予算を増やさない。

共有visualの新しいrender-pipeline encodingは5＝DPV7、6＝TPB3。旧1〜4の意味は維持する。通常適用、背景候補、Reload、Snapshot検査、再起動後の復元を接続する。TPB3の外側version3と内側Probe契約1／2を区別してvisibility更新を扱う。旧assetの1MiB、旧archiveの512KiB、親Snapshot／wireの既存上限は変更しない。新候補はbase64／JSONの保守的見積りと実際の親保存量でも検査する。

### CatalogとSDK例

`RenderingAuthoringCatalog.ApiVersion` はv91、Color Planの対応schemaは36。nodes4096／Native32／sampledResources8／images8／extended24／96／histories4／作者Pass16・24等には旧presetの注記を付ける。`device.budget` に予算の種類、取得API、保存、診断をまとめる。

全体／layer指定は概要であり、`declarationsComplete:false` と完全取得コマンドを表示する。入力・出力・stage・resource種別と完全なC#例は `--id` で取得する。APIの省略数、未対応事項、参照文書の省略も表示する。内容の重複を整理して全体32KiB・選択契約8KiBの既存検査を守り、許容値は変更しない。

SDKの `examples/device-budget/` は、生成したscene-windowゲームのC#だけで130個の独立した組込Bloomを宣言し、16×16で128資源を超えるGraphを実行する。旧preset拒否、実deviceとnative所有量の取得、DPV7保存、別process復元、全回収を確認する。追加ShaderのCookやエンジンSource参照は不要。SDK generatorのAPI索引から例と診断へ移動できる。実行は `eng/verify-engine-limits-phase1d-sdk.ps1`。

### WebGPUと既定

WebGPUには今回DeviceBudgetを実装しない。共通Plan／Shaderのtarget検査、Vulkan compositionのWebGPU指定、Liveの明示Module、WebGPU Shader Cookから `WEBGPU_DEVICE_BUDGET_UNSUPPORTED` で拒否する。Vulkanの取得値や予算をWebGPUへ転用しない。旧WebGPU presetの経路は維持する。

既定を新方式へ変えるには、既存Sceneの解像度・共有表示・旧新owner・staging・in-flightの必要量、heap変動、自動policyの比率と上限、WebGPUの独立契約を別に判断する。今回の代表成功を画質、時間品質、長時間のメモリ逼迫、全frame60FPSやUnity相当全体の認証にはしない。

## 第2段階a：Scene・Mesh・Texture・UIの容量

2026-10-26。`ForwardScene.DeviceBudget` または `RenderSceneBuilder(policy)` と、同じ制作条件のDeviceBudget Planを明示する。未指定のSceneと旧presetは従来の件数・寸法・byte上限を使う。MaterialのUniform／Texture slot／Program／Light ABIは変更しない。

```csharp
var policy = new RenderBudgetPolicy(
    nativeBytes: 2L * 1024 * 1024 * 1024,
    inputBytes: 256L * 1024 * 1024);
var scene = existingScene with { DeviceBudget = policy };
var texture = new Texture2DAsset(width, height, rgba, TextureColorSpace.Srgb,
    TextureSampler.Legacy(TextureFilter.Nearest, TextureAddress.Clamp, false), policy);
var canvas = new UiCanvas(1920, 1080, policy);
var builder = new RenderSceneBuilder(policy);
```

上の2GiB／256MiBは確認例であり、既定値ではない。Meshは `mesh.Validate(policy)`、独立したcontent hashは `new RenderMeshContentHasher(policy)` で検査する。Sceneの入力見積りは `RenderSceneBudget.InputBytes(scene)` で取得する。共有Textureの参照も保守的に課金する入力検査であり、全managed heapの実測ではない。hashのfloat bit・index順序は保持する。

Texture2D／Cubeはコピー・mip生成・hashより前に積算量を検査する。実GPUでは `maxImageDimension2D`／`maxImageDimensionCube` とnative予算、Motion／生成geometryではstorage rangeも検査する。全資産cacheと候補の重複も検査対象。拒否した候補は破棄し、採用済みownerとHistoryを保持する。画像寸法拒否は `DEVICE_IMAGE_DIMENSION` に必要寸法・device上限を含める。

InstanceとUIのCPU／GPU配列、Motion tableは旧初期容量を保ち、使用量に応じて拡張する。拡張したhost stagingはnative allocationと別に計上する。in-flight bufferを交換するときは使用中frameを完了させ、descriptorを更新する。旧presetの通常Sceneに大規模用の初期確保を追加しない。

world gridはDeviceBudgetで幅256／高さ512・65,536頂点／196,608 indexの固定判定を外し、入力byte・storage rangeで判定する。頂点32byte、頂点stream2 texel、uint index、三角形整合、identity World、UV／topologyと有限性の契約は保持する。Motionの件数はfloatで正確な16,777,216以下とし、ObjectIdは従来どおりuint bitcastで保持する。

### 保存と読込側予算

- Scene schema10は `schemaVersion:10`、`capability:"device-budget-scene-v1"`、`budget`、`scene` の4field。内側sceneは従来schema1～9の構造。`RenderSceneDocumentJson.Parse(json, policy)`／`Load(path, policy)` を使う。保存物の要求native/inputを読込側の予算で検査してから内側を読む。旧readerは新schema／fieldを拒否する。
- Material library schema7は同じcapabilityと `budget`、従来のlibrary構造を持つ `library` で包む。`MaterialProgramLibrary(..., deviceBudget)` と `MaterialProgramLibraryJson.Load(path, policy)` を使う。DPV7内のlibraryも外側で承認された予算から読む。Program8、各bindingのUniform16／Texture4／Field4は保持する。
- 旧Scene／libraryを予算付きAPIへ渡しても旧契約で読む。旧writer・canonical hashは保持する。Scene JSONの既存128MiB安全包絡は維持する。
- FMV1、FTX2／3、CUB1の旧Reload／保存上限は保持する。新しい大容量assetを旧形式へ自動的に詰め直さない。必要な新Reload形式は別工程とする。

Catalogは `render-authoring-v92`。`device.budget` にScene・Texture・UIの公開入口と `device-budget-scene-v1` を追加し、Scene／Motionの固定件数を旧presetとして表示する。全体32KiB／選択契約8KiBの検査は維持する。

確認入口は `eng/verify-engine-limits-phase2a.ps1`。CoreCLR／NativeAOT各46条件、RTX／Intelの大容量描画と全回収、旧代表3PNGと15 ownerのnative確保ピーク／生成数一致を確認した。詳細な実行条件と結果は[第2段階aの記録](../plans/engine-limits-phase2a-progress.md#再開4の最終確認)を参照する。
