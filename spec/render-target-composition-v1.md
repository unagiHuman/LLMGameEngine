# 公開Forward構成・要求・Target Profile v1

## Composition Inspect の予算と部分表示

`DeviceBudget` の構成は `RenderBudgetPolicy.CompositionInspectBytes` を使う。既定は 1 MiB、`WithCompositionInspectBudget` で 1 byte〜16 MiB を明示できる。旧 preset／既定構成は 65,536 byte。全文は従来の schema と byte 表現を維持し、字下げ付きが予算を超えた場合だけ詰めて再出力する。詰めた結果も超えると `TARGET_INSPECT_BOUNDS` に実際の byte、上限、出所を示す。既定と異なる値だけを保存し、既定値の旧保存表現は変えない。保存形式の別予算は別途適用される。

```csharp
var builder = new RenderTargetCompositionBuilder();
builder.Colors.UseDeviceBudget(new RenderBudgetPolicy().WithCompositionInspectBudget(2 * 1024 * 1024));
var forward = builder.Forward("geometry", "scene", "view");
var plan = builder.Compile(forward.Color, RenderTargetProfile.WindowsLight, capabilities);
string full = RenderTargetCompositionJson.Write(plan.Composition!);
string summary = RenderTargetCompositionJson.WriteSummary(plan.Composition!);
string pass = RenderTargetCompositionJson.WriteDetail(plan.Composition!, "pass", "geometry");
```

要約は全文 byte、予算、件数、選択と byte 数上位を返し、詳細は `pass` または `resource` の完全一致 ID を一つ返す。対象なしは `TARGET_INSPECT_ID`。PipelineProbe では `development-pipeline target composition-inspect --color-plan <plan.json> --mode summary`、詳細は `--mode detail --kind pass --id geometry`。`--mode full` で全文。`--payload <pipeline>` でも読め、DPV7 は読込側の `--input-budget <byte>` を明示する。DPV や Color Plan の独立上限は変更しない。

2026-10-04の後続で[一般Pass](general-render-passes-v1.md)と[Target宣言移植性 v2](render-target-portability-v2.md)を追加した。本書の初回Windows限定・一般Buffer未対応という記述はv1着手時点の範囲として読み、現在の確認は[追加進捗](../plans/general-render-passes-progress.md)を参照する。

2026-10-04。[公開Render GraphとTarget別構成の提案](render-target-composition-proposal.md)を、現在のForward実行系へ接続する最初の限定契約。LLMと人間は同じ公開C# APIでGeometryの出力、独自Shader、Resource Binding、品質要求を組み立てる。実装の接続点は `RenderTargetComposition.cs`、`RenderTargetCompositionJson.cs`、`ForwardComposition.cs` と既存のColor Pipeline／Development Session。検証結果や対象Runtimeの認証は進捗資料へ分け、本書だけを実行成功の証拠にしない。

## 今回の公開範囲

`RenderTargetCompositionBuilder.Forward(id, sceneId, viewId)` は一つの公開Geometry producerを宣言し、`RenderForwardOutputs.Color` と `Depth` を返す。Colorは既存Forwardの線形HDRを抽出したrender extentのfloat4 buffer `extracted`、Depthは同frameのdevice depth画像 `depth`。ハンドルは同じ `Colors` Builderに所有される。`ColorSampleBinding.Color` と `Depth(RenderDepth)` で独自Color Shaderへ明示Bindingでき、別Builderのハンドルを拒否する。

Geometry宣言は既存の `shadow-pass`／`forward-pass`、HDR抽出は `extract-pass` へlowerする。独自Color Shaderと既存Bloom／Tone／FXAAは既存descriptor／Compute dispatch／RenderGraph同期へ接続し、最終出力はScale／UI合成／GPU outputへ流れる。制作側はShader式とPass接続を宣言し、固定Shader原本や特定Sampleの分岐を編集する必要がない。

これは登録済みの単一Forward＋HDR抽出＋Color Graph executorの公開入口である。任意Geometry Pass、任意Compute dispatch、一般Buffer／RW Image／任意形式やextent／subresource、複数Queueを公開実行できる段階ではない。現Forwardのopaque、単View、一つのDirectional Light、既存Material Program／Surface／Texture契約を維持する。

## 要求とProfile

`RenderRequirement(id, required, allowedImplementations)` は必須／任意と、制作側が許す実装候補の順序を所有する。現在の選択対象は次の三つ。

|要求ID|実装候補|意味|
|---|---|---|
|`geometry`|`forward-v1`|既存Forwardを必ず採用する|
|`bloom`|`bloom-v1`|Profileが許す時に既存Bloomを追加する|
|`anti-aliasing`|`fxaa-v1`|Profileが許す時に既存FXAAを追加する|

任意要求で省略を許す時だけ `omit` を候補へ入れる。必須要求の `omit` は拒否する。候補は作者の順序、Profileで有効な実装、Device／Backendの対応が一致するものから選ぶ。満たせない必須要求、省略を許していない任意要求は `TARGET_REQUIREMENT_UNSATISFIED`。未実装のReflection／RT等は選択できず、明示した任意省略がある場合だけ省略理由を返す。実装された代替方式であるかのように扱わない。

`RenderTargetProfile` はID、版、Target、実装候補を持つ公開の不変テンプレート。`WindowsStandard` はForward／Bloom／FXAA、`WindowsLight` はForward、`WindowsForwardFxaa` はForward／FXAAを有効にする。SceneLinear の出力はToneでsRGBに符号化してからFXAAへ渡す。DisplaySrgb の出力はToneを省略し、そのまま提示するか最終FXAAだけを通す。Compileへ要求を渡さない場合はgeometry必須、BloomとAAはそれぞれ実装／`omit`を許す既定要求になる。

両Profileは同じScene／Material／Shader、同じrender／output extentと数値設定を使う。違いは明示要求されたBloom／FXAAの採否で、Lightという名前だけで解像度、Shadow、MaterialやLightを変えない。既存 `RenderSceneFrame.Profile` のDesktop／MobileによるShadow設定とは別の契約である。Planが存在する時はPassの有無をPlanが決め、SettingsのBloom／Fxaa flagで再変更しない。

`Compile(linearOutput, profile, capabilities, requirements)` は作者の線形Color DAGを所有した候補Planへコピーし、選択したBloom、必須Tone、選択したFXAAを接続する。作者が宣言したShader／Sample／History Storeと、最終出力に未接続の作者Passも保持する。Profileが独自Passを暗黙に削除・置換しない。`Recompile(plan, profile, capabilities)` は既に付けたProfile管理の三種のPassだけを組み直し、作者の宣言とBindingを残す。

16色Pass、Graphの既存64Resource／32Pass等の予算を維持する。IDはASCII英数字／`-`／`_`、48文字以内。Profile管理の `user-target-*` は予約名で、Forward、抽出、作者Pass、History Store、出力合成の公開Pass ID衝突も拒否する。未登録のProfile実装は `TARGET_IMPLEMENTATION_UNSUPPORTED`、未知Targetは `TARGET_BACKEND_UNSUPPORTED`。任意Native GPU Passや未知実行kindには公開追加口がなく、ColorPlanの未知kindは `COLOR_PLAN_KIND` を返す。既存の型付きShader内のNative関数契約とは区別する。

## 実Deviceと実行時の再確認

`ForwardRenderer.Capabilities` は選択したphysical device、実queue、HDR／Depth／出力形式、limitsから作る不変Snapshotで、`Origin` は `device-query`。`RenderDeviceCapabilities` の公開constructorは宣言facts／compiler fixtureを作る入口で、既定Originは `declared`。実Rendererは作者が渡したfactsでDevice検出を置き換えない。

`Backend=vulkan-forward-v1` の実装IDはBackend対応とDevice互換性を表す。既存HDR経路にはGraphics＋Compute、HDR attachment／sampling、Depth attachment／sampling、出力転送、64MiB storage buffer range、64以上のCompute invocation等を要求する。実装IDにはForward、Color Shader、Tone、Bloom、FXAA、History、Depth samplingがある。`ExternalGpuSharing` はWindows opaque external image／Semaphoreとlinear blitの1920×1080互換queryが成功した条件であり、Presentや他Targetの認証ではない。

新Rendererは選択した実Deviceで保存された要求と全Passの必要実装を再検査する。保存時のDepth形式が変われば `TARGET_DEPTH_FORMAT_CHANGED`、採用方式が変われば `TARGET_DEVICE_SELECTION_CHANGED` として拒否する。Capabilityに合わせて保存Planを勝手に省略・別方式へ変更しない。作者が別Device／Profileへ移す時は明示Recompileする。Target名、GPU名、Profile選択だけでQuest／別OS／Console、画質、性能60FPS、実機認証を保証しない。

## ゲーム側だけで作る例

まず独自距離Fogを型付きShaderで作る。`sceneImage` と `sceneDepth` は制作側で付けたResource名。距離はdevice depthの値を距離と見なさず、公開View入力を使う。Fogは空間の散乱／体積Fogを実装したものではない。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using System.Numerics;

var shader = new ShaderGraphBuilder();
var uv = shader.Input<ShaderFloat2>("uv");
var color = shader.Sample(shader.ColorBuffer("sceneImage"), uv, shader.Constant(0f));
var depth = shader.SampleDepth(shader.Depth2D("sceneDepth"), uv);
var distance = shader.Input<ShaderFloat>(RenderViewInputs.CameraDistanceInput);
var valid = shader.Input<ShaderBool>(RenderViewInputs.SurfaceValidInput);
var density = shader.Uniform<ShaderFloat>("density");
var amount = shader.Subtract(shader.Constant(1f),
    shader.Exp(shader.Multiply(shader.Constant(-1f), shader.Multiply(distance, density))));
var fogged = shader.Lerp(color,
    shader.Uniform<ShaderFloat4>("fogColor", ShaderSemantic.LinearColor), amount);
var result = shader.Select(shader.Less(depth, shader.Constant(1f)),
    shader.Select(valid, fogged, color), color);
var program = shader.Build("gameDistanceFog", result);
File.WriteAllText("distance-fog.ir.json", program.CanonicalJson);
```

既存 `shader color build --graph` でCookする。ShippingはこのCook済みPackageを使い、runtimeへCompilerを要求しない。

```powershell
pwsh eng/shader.ps1 color build --graph distance-fog.ir.json --output cooked/fog
```

以下の `binding` はゲーム側の有効なSimulation／Build identity、`forwardShaders`／`effectShaders` は既存Cook製品の公開paths。Scene／Materialを一度構築し、同じowned Frameを両Profileへ渡す。

```csharp
var scene = new RenderSceneBuilder()
    .AddMesh(ForwardGeometry.Quad("quad"))
    .AddOpaqueMaterial("paint", new Vector4(.8f, .4f, .2f, 1))
    .AddCamera("main", ForwardCamera.Patch)
    .AddDirectionalLight("sun", RenderDirectionalLight.FromCamera(ForwardCamera.Patch))
    .AddInstance("object", "quad", "paint", Matrix4x4.Identity, objectId: 1);
var frame = scene.BuildFrame(binding, "main", "sun");
var settings = new RenderPipelineSettings(128, 128, 128, 128);
RenderDeviceCapabilities device;
using (var probe = new ForwardRenderer(forwardShaders, settings, effectShaders))
    device = probe.Capabilities; // 実Deviceを一度調べる。毎frameの再構築ではない。

var compose = new RenderTargetCompositionBuilder();
var geometry = compose.Forward("opaque", "game-world", "main");
var fog = compose.Colors.Shader("fog", geometry.Color,
    PostShaderPackage.Load("cooked/fog/package.json"),
    new Dictionary<string, float[]> {
        ["density"] = [.06f], ["fogColor"] = [.2f, .3f, .5f, 1f] },
    samples: new Dictionary<string, ColorSampleBinding> {
        ["sceneImage"] = ColorSampleBinding.Color(geometry.Color),
        ["sceneDepth"] = ColorSampleBinding.Depth(geometry.Depth) });
RenderRequirement[] requests = [
    new("geometry", true, ["forward-v1"]),
    new("bloom", false, ["bloom-v1", "omit"]),
    new("anti-aliasing", false, ["fxaa-v1", "omit"]) ];
var standard = compose.Compile(fog, RenderTargetProfile.WindowsStandard, device, requests);
var light = RenderTargetCompositionBuilder.Recompile(standard, RenderTargetProfile.WindowsLight, device);

using (var renderer = new ForwardRenderer(forwardShaders, settings,
    effectShaders with { ColorPipeline = standard }))
{
    var diagnostic = renderer.CaptureComposition(frame, "game-world");
    var draw = renderer.DrawComposition(frame, "game-world"); // ColorRgbaは空。通常画像readbackなし。
    Console.WriteLine(RenderTargetCompositionJson.Write(renderer.InspectComposition()!));
}
using (var session = new PipelineDevelopmentSession(forwardShaders, settings,
    effectShaders with { ColorPipeline = standard }))
{
    var applied = session.TryApplyComposition(session.Revision, light, settings,
        effectShaders, frame, "game-world");
    // applied.Applied、Code、Revision、PreviousTeardown／CandidateTeardownを確認する。
}
File.WriteAllText("standard-plan.json", ColorPipelineJson.Write(standard));
```

`CaptureComposition`／`DrawComposition` は宣言のScene IDと引数の `sceneId`、View IDとowned `RenderSceneFrame.CameraId` を照合し、違えば `TARGET_SCENE_VIEW_BINDING`。Scene IDは呼び出す制作側が明示するラベルで、Frameから自動推定しない。Camera、Mesh、Materialを返却配列の編集で変えられないowned Frame境界を使う。従来 `ForwardFrameInput` のCapture／Drawは、Console等のsingle-Scene互換入口として維持する。型付きScene IDの検査を従来Consoleが行ったことにしない。

## 保存・Identity・候補交換

Compositionを持つColorPlanはJSON schema4で、Profile ID／版／Target／実装、要求、compile時Capability facts、作者Pass／Uniform／Sampling、History宣言／initial／Store、最終出力を保存する。Unknown／重複fieldと、選択に一致しないProfile管理Pass／接続／最終出力を拒否する。ColorPlan JSON自体はPackageへのauthoring参照を持ち、portable Snapshotではない。

既存 `DevelopmentPipelinePackage.Create` はこのPlanを所有DPV2へ閉じる。Material Program Libraryも付ける場合は所有DPV3になる。別Runnerでは元authoring folderへfallbackせずCook製品・Texture・現在宣言を復元し、実Deviceへ再接続する。512KiB payload、DPV3の展開8MiB、encoding1／1MiB asset／4MiB wireを維持する。保存されたCapability factsは署名付きのDevice認証ではなく、実行時は実Deviceを再検査する。

`Composition.Identity` はProfile／要求、Backend／Depth形式、Scene／View／Forward ID、Pass接続、Shader CacheKey、Sample Resource／Filter／Address、出力、History ID／Source／Space／initial float bitsを含む静的構成identity。Cameraのruntime値やnumeric Uniform値は含めず、Uniformだけの変更でShaderを再Cookしない。数値設定や現在Uniformも含めた完全保存物のidentityは別のPayload SHA。`ColorPipelineJson.Write(plan)` はPlanの値を書き、実Rendererで更新した現在値は `ExportColorPipeline()` を使う。ExportはCompositionを保持する。

Profile切り替えは `PipelineDevelopmentSession.TryApplyComposition` にExpected Revisionを渡す。Scene／View、実Device、資源、候補GPU出力の有限性を検査してから交換する。失敗候補は回収し、旧Plan／Uniform／warm History／Revisionを保持する。成功時はGPU完了後に旧Rendererを回収し、新RendererのHistoryは宣言initialからcoldで開始する。候補確認の初回描画自体はHistoryを一回進める。保存復元もcold再蓄積で、GPU History pixelsは保存しない。同じProfile名を理由に旧pixelsを移すことはない。

通常Drawへ候補用の診断readbackやCPU画像転送を追加しない。Capture、有限性検査、必要時Tensor取得は独立した診断操作。表示解像度と診断容量は既存の別予算を維持する。

## CLIと局所Inspect

```powershell
pwsh eng/pipeline.ps1 build --material cooked/material/package.json --color-plan standard-plan.json --target-profile windows-light --width 128 --height 128 --output artifacts/new-light-pipeline
pwsh eng/pipeline.ps1 inspect --payload artifacts/new-light-pipeline/pipeline.dpv2
# --material-library <library.json> を付けた所有保存物は pipeline.dpv3。
```

`--target-profile` は `windows-standard`／`windows-light` のみで、Compositionを持つschema4 Planが必須。既存のschema1〜3 PlanへTarget名だけを付けて公開Geometry宣言があることにしない。Buildは実Deviceを調べてRecompileし、Profile管理効果だけを組み直す。実Device queryを行うため、Target指定Buildを純CPU処理とは扱わない。

`inspect --payload` はComposition付きDPV2／3から要求、compile時Capability、採用方式／省略理由、公開Pass／Resource、実lower Pass／Resource、Shader CacheKey、History方針とidentityを機械可読JSONで返す。実frameのGraph／Barrier／timing／製品SHAはCapture側の別観測で、宣言Inspectだけを実draw成功証拠にしない。Material Programの局所Inspectは既存 `--material-program`／`--node` を併用する。

## 次の共通基盤

この公開producer／Resource／要求／Profile／候補交換の枠へ、Normal／Roughness／Motion等の画面入力、Tangent／Normal map、一般Lightを接続する。先に専用効果だけを増やして固定Pass列へ制作を戻さない。一般Native Pass／Backend拡張、Clustered／Deferred／Visibility Buffer、GI／反射／Volume、Quest／他Targetは追加能力と受入をこの共通契約上で版付けする。初回Profileの存在を、それらの実装完了や長期性能の証拠にしない。

関連契約: [公開描画構築](render-composition-v1.md)、[View入力](render-view-inputs-v1.md)、[Sampling](shader-sampling-v1.md)、[Material Program](material-program-bindings-v3.md)、[History保存](development-history-v1.md)、[長期描画設計](llm-rendering-development-architecture.md)。
## Windows Forward の後処理

AgX・Neutral、SSAO、TAA、Bokeh、選択輪郭、LUT、motion blur は明示されたパスで実行する。GPU 中間資源と履歴バッファには通常の Color plan と DeviceBudget の検査を適用する。WebGPU は新しい既製効果を `TARGET_WEBGPU_POST_EFFECT_UNSUPPORTED`（TAA の専用 profile は `TARGET_WEBGPU_TAA_UNSUPPORTED`）で拒否する。

Bokeh は 41 タップを等加重し、フォーカス前後の色が混ざる。選択輪郭は別 Forward ビューの深度を必要とし、未接続は `FORWARD_OUTLINE_VIEW_REQUIRED`。輪郭処理で読む深度は同じカメラ、同じ render extent のものを使う。LUT は赤が最速で変化する .cube の RGB 行を 2～64³、16 MiB 以下で読み、有限性と domain の順序を検査する。motion blur は 2～32 サンプルで、骨組みでは HDR の TAA 後と tone 前に適用する。
