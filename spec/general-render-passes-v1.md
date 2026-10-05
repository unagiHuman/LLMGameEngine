# 公開数値Compute・Buffer・Copy Pass v1

2026-10-04。[公開Render Graph・Target構成案](render-target-composition-proposal.md)と[公開Forward構成 v1](render-target-composition-v1.md)の上へ、色以外のfloat4データを扱う一般Passの最初の範囲を追加する限定契約。実装の接続点は `GeneralPassBuilder.cs`、`ComputeShaderAuthoring.cs`、`ColorPipelineJson.cs`、`RenderPipeline.cs`。本書はAPI・制限・制作方法を記載し、実測・Runtime検証・性能認証の証拠を兼ねない。

## 公開範囲

ゲーム側C#から、2Dの数値Buffer、型付きCompute、同extentのGPU Copy、後続Color Shaderの読み取りを宣言する。Bufferはfloat32の4成分を要素とするrow-major配列で、意味は `ShaderSemantic.None`。色空間、照明、Simulation Stateとして暗黙に解釈しない。

`RenderTargetCompositionBuilder.Colors` と既存 `ColorPipelineBuilder` に以下を公開する。

|API|契約|
|---|---|
|`StorageBuffer(id, extent, usage)`|同Builderが所有する `RenderStorageBuffer` を宣言する。GPU allocationはRenderer作成時|
|`Compute(id, package, output, uniforms, samples)`|Cook済み数値Shaderを指定Bufferへ実行する。出力には `StorageWrite` が必要|
|`Copy(id, input, output)`|全要素を `vkCmdCopyBuffer` で転送する。Shaderによる再計算やCPUコピーに置き換えない|
|`ColorSampleBinding.Buffer(buffer, filter, address)`|数値Bufferを明示Samplingする。読者Pass追加時に所有権・`StorageRead`・producerを検査|
|`ShaderGraphBuilder.StorageBuffer(name)`|Shader式側へ `storageBuffer / Float4 / None` の読み取りResourceを宣言する|
|`plan.InspectBuffers()`|ID、lower Resource ID、extent、usageの独立した観測を返す|

Geometryは既存の単一Forward producerを維持する。一般Computeはこの共通Plan内で色以外の中間データを作り、既存Scene Color／Depth／History／Textureとも明示Samplingで接続できる。任意Geometry、Lighting方式、一般RW Image／Buffer layout、任意のShader Stage／dispatch／Queueを実装した契約ではない。

## Bufferの所有権・extent・access

`RenderBufferExtent.Render` は `(0,0)` で、実Rendererのrender extentへ解決する。固定extentは各軸 `1..512`。片軸だけ0、負値、上限超過は `RENDER_BUFFER_EXTENT`。固定Bufferは表示extentと独立し、Sampling用メタデータはそのproducerの幅・高さを使う。

`RenderBufferUsage` は `StorageRead`、`StorageWrite`、`TransferRead`、`TransferWrite` のflagsで、既定は `All`。0と未知bitは拒否する。宣言usageは公開accessの許可であり、Native allocationに余分な互換usageがあることを理由に公開検査を省略しない。

- 別Builderのハンドルは `COLOR_PLAN_OWNER`。Readは既に追加されたproducerが必要で、未生成のBufferを読む時は `RENDER_BUFFER_PRODUCER_REQUIRED`。
- 各BufferはComputeまたはCopyによるwriterが一つ必要。重複writerは `RENDER_BUFFER_WRITER_DUPLICATE`、writerなしでBuildは `RENDER_BUFFER_WRITER_REQUIRED`。
- Compute出力とCopy出力を後から再上書きする宣言はない。読むBufferと書くBufferを分け、同Bufferへのfeedbackは拒否する。
- Copyは入力 `TransferRead`、出力 `TransferWrite` が必要。同Resourceは `RENDER_BUFFER_FEEDBACK`。extent宣言が異なる場合は `RENDER_BUFFER_COPY_EXTENT`。render-relativeと固定extentが偶然同じ実寸になる場合も、異なる宣言を暗黙に同一扱いしない。
- Computeは `compute-write` とShaderの明示Resourceからreadsを生成する。Copyは `transfer-read / transfer-write`。Graph Compilerが順序、Barrier、寿命、single writer、read-before-writeを検査する。未使用のABI互換descriptorは公開Graphへdummy readとして追加しない。

最大16Buffer、既存Color／Compute／Copyを合算して最大16作者Pass。Profileが後置するBloom／Tone／FXAAも既存Pass予算に含む。さらに既存64Resource／32Graph Pass、History／Shader／Textureの合算予算を適用する。数値Bufferの論理byte合計は、render-relativeを実寸へ解決して **64MiB以下**。超過はNative device作成前に `RENDER_BUFFER_MEMORY_BUDGET`。この予算は数値Bufferだけのもので、Forward attachments、色中間出力、History、Shader、Textureを含む総VRAM使用量ではない。

実Deviceはstorage rangeが64MiB以上など既存Forward/HDRの条件を満たす必要がある。各数値Bufferのbyte数、固定8×8 dispatchのgroup countも実Device limitsと照合し、不足は `RENDER_BUFFER_DEVICE_LIMIT`。Profile名だけで必要能力や確保成功を保証しない。

## 型付きCompute ShaderとCook

数値Compute ABIは **`engine-storage-compute-64-v1`**。`ComputeShaderAuthoring.Generate / Wrap` で型付きIRを検査・lowerする。ShippingはCook済みSPIR-V／Reflection／Packageを使い、runtimeへSlang Compilerを要求しない。既存Post／Color／View／Material ABIと旧Shader source生成は区別する。

|項目|初回契約|
|---|---|
|Stage／出力|Compute、Float4、`None`|
|自動入力|`uv : Float2 / None` だけ。出力Bufferのpixel中心を正規化したtop-left UV|
|Uniform|Float／Float2／Float3／Float4、`None`、exact name／component数、有限値。Boolは対象外|
|明示Resource|Texture2D、ColorBuffer、StorageBuffer、Depth2D。名前・kind・型・意味・Bindingを照合|
|Native関数|既存の純粋な式・型付き署名・Stage／Capability契約を持つ関数。Native GPU Pass追加口ではない|
|実行|各出力要素に一回、`numthreads(8,8,1)`、ceil(width/8)×ceil(height/8)×1。範囲外threadは書かない|
|Binding|既存実行系と互換な5base＋明示Resource。64byte push、float metadata／Uniform、uint出力sentinel|

自動 `color`／`auxColor`／`depth`／WorldPosition等のView入力は `COMPUTE_SHADER_PARAMETER`。異なるextentへ既存Color wrapperのpointwise入力を転用しない。DepthやScene Colorが必要な数値処理は、正規化UVを使った明示Samplingで読む。数値出力をColor outputとして使う時も、Color Shaderで意味のある式として接続する。

新Compute ABIはresourceがなくても各numeric IR nodeの実結果をfinite検査し、sticky失敗をuint NaN sentinelとして全4成分へ書く。型付きDivideは非有限入力・±0分母・非有限結果を検査する。非選択Select側や未使用nodeの異常も隠して候補を成立させない。型付きExpはfloat32範囲を超える入力（`>88.722839f`）を明示拒否し、GPUの演算clamp等でoverflowが有限値に置換されることへ依存しない。

これらは型付きIRの入力／実結果と定義したintrinsic範囲の検査である。Native式内部の全中間値・すべての数学的domainを解析する契約ではなく、Native nodeでは返却された結果のfinite性を検査する。正確な数値解析、任意native式のsandbox、CPU/GPUの全bit同値を保証しない。

`UniformFloatCount(program)` は宣言したnumeric Uniformの要素数。`FlattenUniforms(program, values)` はexact Uniformを所有コピーして宣言順のfloat配列へ変換する。Sampling metadataはその後ろへexecutorが追加し、Uniform更新で破壊しない。

## ゲーム側だけで組み立てる例

次の例は独自Shaderの制作から始める。13×7でproceduralな数値を作り、21×13へ明示Samplingして係数を掛ける。Copyしたmaskで線形Scene Colorを変調し、WindowsLight ProfileのTone／出力へ接続する。固定Shader原本やSample専用分岐の編集は不要。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using System.Numerics;

var create = new ShaderGraphBuilder();
var uv = create.Input<ShaderFloat2>("uv");
create.RegisterNative(new ShaderNativeFunction(
    "uvData", ShaderValueType.Float4, ShaderSemantic.None,
    [new("coord", ShaderValueType.Float2)],
    "float4(coord.x,coord.y,coord.x*coord.y,1.0)",
    [ShaderStage.Compute], []));
var data = create.Call<ShaderFloat4>("uvData", null, ShaderValue.From(uv));
var createProgram = create.Build("createData",
    create.Scale(data, create.Uniform<ShaderFloat>("gain")));

var process = new ShaderGraphBuilder();
var input = process.Sample(process.StorageBuffer("source"),
    process.Input<ShaderFloat2>("uv"), process.Constant(0f));
var processProgram = process.Build("transformData",
    process.Scale(input, process.Uniform<ShaderFloat>("gain")));

var show = new ShaderGraphBuilder();
var mask = show.Sample(show.StorageBuffer("mask"),
    show.Input<ShaderFloat2>("uv"), show.Constant(0f));
var showProgram = show.Build("useData", show.Multiply(
    show.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), mask));

File.WriteAllText("create.ir.json", createProgram.CanonicalJson);
File.WriteAllText("transform.ir.json", processProgram.CanonicalJson);
File.WriteAllText("display.ir.json", showProgram.CanonicalJson);
```

Cookには新しいoutput directoryを使う。

```powershell
pwsh eng/shader.ps1 compute build --graph create.ir.json --output cooked/new-create
pwsh eng/shader.ps1 compute build --graph transform.ir.json --output cooked/new-transform
pwsh eng/shader.ps1 color build --graph display.ir.json --output cooked/new-display
```

以下の `settings`、`forwardShaders`、`effectShaders`、owned `sceneFrame` はゲーム側で用意する既存契約の入力。Scene IDは `game-world`、Camera IDは `main-view` と一致させる。ShaderをCookしてから続ける。

```csharp
var compose = new RenderTargetCompositionBuilder();
var geometry = compose.Forward("geometry", "game-world", "main-view");
var a = compose.Colors.StorageBuffer("generated", new(13, 7));
var b = compose.Colors.StorageBuffer("processed", new(21, 13));
var c = compose.Colors.StorageBuffer("copied", new(21, 13));

compose.Colors.Compute("create", PostShaderPackage.Load("cooked/new-create/package.json"),
    a, new Dictionary<string, float[]> { ["gain"] = [.8f] });
compose.Colors.Compute("transform", PostShaderPackage.Load("cooked/new-transform/package.json"),
    b, new Dictionary<string, float[]> { ["gain"] = [.5f] },
    new Dictionary<string, ColorSampleBinding> { ["source"] = ColorSampleBinding.Buffer(a) });
compose.Colors.Copy("copy", b, c);
var display = compose.Colors.Shader("display", geometry.Color,
    PostShaderPackage.Load("cooked/new-display/package.json"),
    samples: new Dictionary<string, ColorSampleBinding> {
        ["mask"] = ColorSampleBinding.Buffer(c, TextureFilter.Linear, TextureAddress.Repeat) });

// 実Rendererの選択Deviceを調べる。新しいTargetの認証用factsと混同しない。
RenderDeviceCapabilities capabilities;
using (var probe = new ForwardRenderer(forwardShaders, settings, effectShaders))
    capabilities = probe.Capabilities;
var plan = compose.Compile(display, RenderTargetProfile.WindowsLight, capabilities);
File.WriteAllText("general-plan.json", ColorPipelineJson.Write(plan));

using var renderer = new ForwardRenderer(forwardShaders, settings,
    effectShaders with { ColorPipeline = plan });
renderer.DrawComposition(sceneFrame, "game-world");
Console.WriteLine(RenderTargetCompositionJson.Write(renderer.InspectComposition()!));
var buffers = plan.InspectBuffers();

// 明示診断。通常Drawへ画像・Tensor readbackを足さない。
var capture = renderer.CaptureComposition(sceneFrame, "game-world");
var copied = renderer.ReadPipelineTensor(c.ResourceId);
renderer.SetColorUniforms("user-create", new Dictionary<string, float[]> { ["gain"] = [.6f] });
var currentPlan = renderer.ExportColorPipeline(); // Buffer宣言＋現在のCompute Uniform
```

`ShaderGraphBuilder.StorageBuffer` のShader名と `ColorSampleBinding.Buffer` のBinding名を一致させる。storage dataを線形Colorへ暗黙retagせず、上例では線形色へ数値係数を掛ける。Color Shader側の通常View入力は既存のrender extent契約に従う。

## 保存・候補交換・診断

数値Bufferを含むPlanは **ColorPlan JSON schema5**。Buffer ID／extent／usage、Compute／Copy／Color Pass、Uniform、Shader参照、Sampling、最終出力、任意のComposition／Historyを保存する。plain PlanとProfile付きPlanの両方を扱う。未知・重複field、読み取り先不足、型／意味／所有権／usage違反を拒否する。Profile Recompileは作者の数値PassとBufferを保持し、Profile管理効果だけを組み直す。

JSON内のShader／Texture pathはauthoring参照でありportable保存物ではない。`DevelopmentPipelinePackage.Create(..., colorPipeline: plan)` は既存DPV2でShader／Texture／宣言を所有し、**512KiB** payload予算を維持する。大きいCook製品が入らなければ `DEV_PIPELINE_SIZE`。数値BufferのGPU contentsは保存しない。

Material Program Libraryも渡す時は圧縮DPV3となり、保存512KiB／展開8MiB、既存encoding1／1MiB asset／4MiB wireを維持する。DPV3を一般Plan容量制限をなくす手段としない。所有保存物からの復元は元authoring参照へfallbackせず、GPU資源を作り直して宣言したComputeを再実行する。

`ExportColorPipeline()` はBufferとCompositionを保持し、Rendererで更新した現在のUniformを所有して返す。元Planへの `ColorPipelineJson.Write(plan)` は元の値を書くので、実行中の変更を保存する時はExportしたPlanを使う。Uniformだけの更新では再Cookや新GPU資源確保を要求しない。静的Composition identityにはBuffer ID／extent／usageを含み、Uniform値を含む完全保存物はPayload SHAで識別する。

`PipelineDevelopmentSession.TryApplyComposition` の候補は全Pass出力を明示Tensor診断でfinite確認する。最終Colorへ未接続の数値Passも対象。失敗候補を回収し、旧Plan／Uniform／warm History／Revisionを保持する。成功時は旧GPU完了後に回収し、新Historyは宣言initialからcoldで始まる。GPU History pixels checkpointは保存しない。

通常 `DrawPipeline / DrawComposition / DrawSharedGpuFrame` はGPU経路を使い、画像readback／CPU画像転送を追加しない。Capture、`ReadPipelineTensor`、候補のfinite確認は要求時診断。`ReadPipelineTensor` は独立したstagingへ全byte copyし、Fence完了後にCPUへexportする。GPU結果を権威あるSimulationへ直接戻す契約はない。

## LLMの発見・局所Inspect

```powershell
pwsh eng/shader.ps1 capabilities
pwsh eng/shader.ps1 compute inspect --package cooked/new-create/package.json --node 2
pwsh eng/pipeline.ps1 build --material cooked/material/package.json --color-plan general-plan.json --width 128 --height 96 --output artifacts/new-general-pipeline
pwsh eng/pipeline.ps1 inspect --payload artifacts/new-general-pipeline/pipeline.dpv2
pwsh eng/shader.ps1 frame --report <passed-report.json> --capture general --pass user-create --package cooked/new-create/package.json
pwsh eng/pipeline.ps1 target catalog
```

`capabilities` の `storageComputeAbi`／出力型／Resource kind／scopeから制作可能な入力を発見する。Compute inspectは型付きnodeと出所、owned pipeline inspectはCompositionのPass／Resource／extent／usage／必要能力／Shader CacheKeyを示す。Frame inspectは保存された実frameのGraph、Barrier、timing、製品SHAを選択Passに絞り、指定Packageのbinary SHAが実Passと一致しなければ `RENDER_SHADER_PROVENANCE`。作者宣言Inspectと実draw証拠を同一扱いしない。一般Computeのnodeを所有payloadから直接選択する独立CLIは、この初回契約の入口として約束しない。

## 他Targetの扱い

Target catalogと `RenderTargetProfileJson`／`RenderDeviceCapabilities` の供給factsで、同じScene／Material／Shader／数値Passを保持したoffline compileへ進める。これは別TargetのDevice query、deployment、Present、実機性能の認証ではない。

|Target|初回の扱い|
|---|---|
|Windows|実Device queryと現在のVulkan実行経路。標準／軽量Profile。別GPU・60FPSは別検証|
|Linux／Android|Vulkan SPIR-Vのowned Planを供給factsに従ってoffline Recompile。loader／surface／lifecycle adapterとruntimeは後続|
|Quest 3|Android/Vulkanのmono offline宣言。同じ宣言の保持までで、OpenXR、Multiview、foveation、XR Presentは後続|
|macOS／iOS|Metal Backend／Cook未実装。`TARGET_BACKEND_NOT_IMPLEMENTED`|
|Switch 2|許可されたplatform SDK／Backendが必要。`TARGET_PLATFORM_SDK_REQUIRED`|

要求したTargetと供給factsが違えば `TARGET_CAPABILITY_TARGET_MISMATCH`、Backendの不一致も具体的に拒否する。宣言factsを実行時の実Device検出へ置き換えることはない。別Target PlanをWindows Rendererへ渡す時は `TARGET_EXECUTION_TARGET_MISMATCH`、未実装runtimeは `TARGET_RUNTIME_NOT_IMPLEMENTED`。

Profileの未実装XR機能をfactsのfeature文字列だけで有効にできない。例えば `openxr`／`multiview`／`fixed-foveation`／`msaa` 等の未登録必須featureは `TARGET_FEATURE_UNSUPPORTED`。外部GPU共有の実装済みfeatureもWindowsの対応Device条件を満たす必要がある。独自Compute／Copyの必要能力がなければ `TARGET_PASS_UNSUPPORTED` とPass IDを返し、Profileが無断で省略しない。

```powershell
pwsh eng/pipeline.ps1 target inspect --target-profile-json android-profile.json --capabilities android-declared-facts.json
pwsh eng/pipeline.ps1 target compile --payload artifacts/new-general-pipeline/pipeline.dpv2 --target-profile-json android-profile.json --capabilities android-declared-facts.json --output artifacts/new-android-declaration
```

この範囲の次は、一般Resource layout／RW Image／Geometryと照明の公開入力、新方式、実Target adapterを同じ所有・宣言・能力検査・出所の境界へ追加する。数値Computeの存在を、自由な全RHI、Deferred／GI／反射／Volume、他OSやXRの実装完了としない。
