# 実device能力と制作予算の公開契約 v1

2026-10-26。第1段階A・B。旧presetを既定に保ち、明示した `DeviceBudget` だけに適用する。SDK公開・Liveの制作UI・Catalog更新は後続工程である。

## 能力の出所

- `ForwardRenderer.Capabilities.Limits` は、選択済み物理deviceの `VkPhysicalDeviceLimits` を取得した不変snapshotである。通常のstage別descriptor、全set合計、同時set数、uniform/storage range、push constant、画像各寸法、workgroup、framebuffer、allocation件数を公開する。
- `Capabilities.Memory` は初期取得、`QueryMemoryBudget()` は再取得である。heapごとにsize、device-local属性、利用可能なら `VK_EXT_memory_budget` のbudgetとprocess usageを返す。Intelの共有heapを専用VRAMと呼ばない。取得後の確保成功は保証しない。
- 従来の `Implementations` は、実装済み経路と既存の機能条件である。能力値そのものや他Targetの認証とは区別する。
- `RenderTargetCompositionJson.WriteCapabilities/ReadCapabilities` で宣言snapshotを受け渡せる。offline値を変更しても、renderer内部の取得値を変更できない。`ValidateDeviceBindings()` と実layout生成は常に内部の実値を使う。
- `ForwardShaderPaths.PhysicalDeviceIndex` はloader列挙順の明示選択である。省略時は従来のdiscrete優先を保つ。同一device UUIDで列挙されたaliasはメモリ台帳で合算する。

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
- Shader製品1MiB、DPV／TPB容量、closureのslot resolver、Cook／driver cacheの上限は変更しない。大きいPlanの保存や配布まで対応済みとは扱わない。再Build範囲と未対応は進捗書を参照する。

確認入口は `eng/verify-engine-limits-phase1ab.ps1`。実機GPU0／1の固定fixtureはこのPCの照合用であり、他PCでは取得値の対応表を別に用意する。

descriptor集計とheap budgetの解釈は[Khronosのlimits](https://docs.vulkan.org/spec/latest/chapters/limits.html)と[memory budget](https://docs.vulkan.org/refpages/latest/refpages/source/VK_EXT_memory_budget.html)を参照した。Unityとの機能・画質・性能の同等性を認定する契約ではない。
