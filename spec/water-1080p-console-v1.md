# 水面の1080p容量削減・Console統合 v1

2026-10-08、[水面・GPU FFT](water-surface-and-fft-v1.md)の後続工程。公開C#のShader／Pass／Resource構成を維持し、容量上限の拡大を使わずに同View Layerを含む水面を1080pへ接続する。

主要資源の計算容量と実GPU観測を区別して記載する。代表確認の結果は[水面の進捗](../plans/water-surface-and-fft-progress.md)と本書の確認原本を参照する。Windows CoreCLRのoffscreen GPU v3と実Console v5で、半精度の容量、実1080p共有Present、完全光学値Reload、Exact Restartを確認した。通常CLI起動の全経路、一般動画品質、長期60FPSは別の確認である。

## 明示するG-buffer精度

`RenderGBufferAttachmentFormat.Rgba32Float/Rgba16Float`から各RGBA attachmentの保存形式を選ぶ。`RenderGBufferAttachment.StorageFormat`、`Format`、`BytesPerPixel`は宣言した形式と16／8bytesを返す。Shaderの型・演算・入出力はfloat32のままで、半精度へ量子化する場所はGPU attachmentへの保存である。

`RenderGBufferLayout.Standard`は従来の3枚のRGBA32Fを保持する。`StandardHalf`は同じBaseColor／Metallic、Normal／Roughness、Emission／Coverageの3枚をRGBA16Fにする。チャンネルを配置した独自Layoutでは形式をattachmentごとに指定できる。Primaryと同View Layer、照明追加出力は同じLayout hashを使う。異なるLayoutを混ぜた照明宣言を暗黙に変換しない。

ObjectIdはR32_UINTのまま、DepthはDeviceが選んだ従来のD32_SFLOAT／D16_UNORMのままである。Rigid Motionも別資源であり、本変更で半精度化しない。`InspectGBuffer`とLayerのInspectは実native形式、論理容量、allocationを返す。Graphの資源形式も実attachmentに一致する。

半精度には有限で表現可能な範囲があり、最大絶対値は65504。値を黙ってclampしない。BaseColor／Emissionの非負条件、Metallic／Roughnessの[0,1]、Coverage、DepthとObjectIdの契約は維持する。float32として有限な値が範囲を超える場合も、Shader作者は値・Time・Uniform変更を含めて出力範囲を守る。

Raster wrapperは**target formatへ変換する前のfloat32出力**を検査し、半精度の各planeに`abs(value)>65504`があれば全planeへ既存のNaN sentinelを出力する。Deviceによって有限の65536を半精度最大値へclampする場合があるため、保存後のInf検査だけには依存しない。float32だけのLayoutではこのguardを追加せず、旧生成Sourceを保持する。混在Layoutでも範囲検査は半精度を選んだplaneだけに適用する。

Backendは選択した実Deviceへ、optimal tilingのColorAttachment／Sampled／TransferSrcの組合せとextent／sample countを問い合わせる。未対応は`GBUFFER_DEVICE_FORMAT`で具体的に拒否する。別形式への無断fallbackや、CatalogをDevice認証として扱うことはしない。

## Normalの読み取りと候補検査

Lighting wrapperは未使用の成分を含む全attachmentを読み、finite・Surface契約を検査してから作者のLighting式を評価する。半精度の保存前範囲guardからのNaN sentinelも不正HDRへ伝播し、既存の候補全出力GPU finite検査で拒否する。追加のG-buffer画像readbackは導入しない。初回候補の検査を、その後の任意のShader値変更の全Time証明として扱わない。

Normalの成分を格納するattachmentのいずれかが半精度なら、Lightingの長さ二乗検査を半精度用の`.002` envelopeで行い、その後にunit normalへ正規化する。全成分float32のLayoutは従来の`.0005`検査と生成Sourceを保持する。混在LayoutでもNormalを含まない色attachmentだけが半精度なら、float32 Normalの経路を変えない。

`GBufferImage`の公開Normal guideはattachmentの値を直接読むため、半精度では量子化したXYZであり、正確なunit lengthを保証しない。例えばunit方向(1,1,1)/√3を半精度へ丸めると長さ二乗は約`.99930096`となる。作者は反射・屈折などunit vectorを前提にする演算の前に安全に正規化する。水面helperはSignalとCompositeの両方でこの正規化を行う。既存のCook済み汎用normal2D製品を、別の精度へ自動で書き換える契約ではない。

## 1080pの計算容量と公開C#例

1920×1080、Depth4bytesでStandard G-bufferは56bytes/pixel、StandardHalfは32bytes/pixelになる。Primary＋Layerの2組とRGBA32F HDR3枚の場合、主要資源は次の計算になる。

|構成|主要資源bytes/pixel|計算容量|
|---|---:|---:|
|RGBA32Fの2 Surface組＋3 HDR|160|316.40625MiB|
|RGBA16Fの2 Surface組＋3 HDR|112|221.484375MiB|

これは専用資源の主要項目である。完全なDeferred専用見積もりにはBinding、照明・Cube・Shadow等の付属資源も加算する。PostのBuffer／Image／History、FFT資源、診断staging、共有Frame slot、allocation alignmentと全native peakはそれぞれ実際の宣言・観測から確認する。上表だけで総VRAMが221.484375MiBだと扱わない。

Deferred予算の既定64MiB／最大256MiBを維持する。1080pのこの構成は作者が256MiBを明示し、実構成の見積もりとnative生成がその予算内に収まることを検査する。水面を選んだだけで予算やPass容量を増やさない。

```csharp
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var layout = RenderGBufferLayout.StandardHalf;
var fft = OceanFftAuthoring.Build(new OceanFftSettings {
    Resolution = 16, Size = new(6, 5), MaximumAmplitude = .35f, Seed = 7
});
// 同じSceneにfft.CreateGeometry("water")のidentity instanceをObjectId=1で追加する。

RenderGBufferLightingDefinition BaseColour(string entry)
{
    var b = new RenderGBufferLightingBuilder(layout);
    return b.BuildRadiance(entry, b.Graph.Rgb(b.Surface.BaseColor), addEmission: false);
}

var mainLighting = BaseColour("waterSceneColour");
var opaqueLighting = BaseColour("waterOpaqueColour");
var reflectionBuilder = new RenderGBufferLightingBuilder(layout);
var incidentReflection = reflectionBuilder.BuildRadiance("waterIncident",
    reflectionBuilder.Graph.Constant(new Vector3(.8f, .9f, 1.2f),
        ShaderSemantic.LinearColor), addEmission: false);

RenderColor ComposeWater(RenderAuthoringComposer c)
{
    c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
    var waves = fft.Compose(c, "fft", "water");
    var view = c.Deferred("scene", "world", "view", mainLighting,
        memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
        outputs: new Dictionary<string, RenderGBufferLightingDefinition> {
            ["incident"] = incidentReflection
        },
        guideStorage: RenderDeferredGuideStorage.GBufferImage,
        layers: [new("opaque", RenderSceneSelection.Exclude(1u), opaqueLighting)]);
    var water = WaterSurfaceAuthoring.Build(c, view, view.Layers["opaque"], "water",
        new WaterSurfaceOptions(), reflection: view.Lighting["incident"]);
    return water.Color;
}
```

この関数を既存の`job.Build/TryApply`へ渡し、WindowsDeferredの実CapabilityでCompile／候補検査する。Sessionの`RenderPipelineSettings`は、例えばRender／Outputとも192×128という小さい診断extentを使う。通常のauthoring／診断入口には軸512／262,144pixelsの上限があり、owned DPVの保存設定はさらに各軸256以下、Render／Output同寸法を要求する。ここへ1920×1080を直接渡さない。

受理済みの現在値をowned DPVへ保存し、表示用の入口で実1920×1080のRender／Output資源を作る。

```csharp
var owned = DevelopmentPipelinePackage.Load(job.SaveCurrent(session));
using var display = owned.CreateGpuPresentationRenderer();
display.DrawComposition(displayScene, "world");
```

`displayScene`は同じrecipe・Geometry／Material／ObjectIdと、表示用のCameraを持つSceneである。`CreateGpuPresentationRenderer`は表示extentを1920×1080へ設定し、公開した256MiBの専用予算をそこで再検査する。保存／候補診断の容量上限を表示解像度のために広げない。実Swapchain Presentはさらに共有Game Viewへ接続する操作であり、上のoffscreen Drawとは区別する。

例の照明は接続を説明するBaseColorと定数入射radianceであり、完成した物理海面の照明モデルではない。作者は同じ公開Lighting／Cube／Shader APIから直接光・IBL・反射を置換できる。追加反射HDRを使わない構成では、その出力を作る必要はない。

## 保存・明示診断

G-buffer Layout JSONは半精度attachmentを含む場合だけschema2になる。全部float32の既存Layoutはschema1、旧Canonical JSONと`gbuffer-layout-v1` hashを維持する。schema2なのに半精度を含まない宣言やschema1で半精度を指定する宣言は拒否する。形式はCook依存とowned製品のLayout hashへ含め、Load時に検査する。

同View LayerのDeferred JSON4／ColorPlan21、Layerなしの従来schema、DPV容量上限は前工程の契約を維持する。半精度を追加しただけでPlanやBinding ABIの容量を増やさない。

`ReadGBuffer`／`ReadDeferredLayerGBuffer`は明示ROI診断である。GPUから転送するrawデータの既存4MiB上限を保持し、半精度のlittle-endianデータをfloat32配列へdecodeする。結果のfloat32配列はraw容量の2倍、最大8MiBになり得る。CPU配列とraw stagingの費用を通常描画や論理G-buffer容量へ混同しない。非finite半精度値の明示Readは`GBUFFER_HALF_NONFINITE`を返す。

## offscreenの代表確認

Windows CoreCLRの[GPU v3原本](../artifacts/water-1080p/gpu-v3/report.json)は111確認passed。[容量・画素差・時間の原本](../artifacts/water-1080p/gpu-v3/water-memory.json)では次を観測した。

- 実1920×1080のPrimaryとLayerに、それぞれ3枚のnative RGBA16Fが存在する。ObjectId／Depthは従来形式を保つ。完全な専用論理見積もりは232,244,896bytes（約221.49MiB）、列挙した専用native allocationは241,092,096bytes（約229.92MiB）で既存256MiB内。全native peakは466,357,424bytes（約444.75MiB）であり、専用予算とは別である。
- 同Scene／同Timeの192×128でRGBA32F構成と比較したRGBA8各成分の絶対差は、平均`.0006510417`byte、p99=0、最大1byte。半精度Normal成分、ObjectId／Depthの一致も検査する。この一つの診断Sceneの比較を一般海面の画像品質として扱わない。
- 完全ownedの半精度Layoutと現在Timeをcold ownerへ復元し、RGBAが完全一致する。未使用Emissionに有限の65536を出す候補は保存前guardから拒否され、旧Revision／owned bytes／画面を保持する。
- 12回のwarm offscreen通常Drawはwall中央値4.80615ms、最大7.6174ms。通常画像／tensor転送0、生成Geometryの小さいguard metadataを維持する。GPU timestampや実Present、長期60FPSの証明ではない。
- 8 ownerのCreated=Destroyed=2,416、live0／allocation0。失敗候補・cold・1080p ownerも対象とする。共有consumer／NT／exportの回収はConsole確認へ分ける。

FFTの`recipe.Settings`は作者のWindDirection値を保持し、計算に使う方向だけを局所的に正規化する。同じ設定からseeded Spectrumを再生成でき、Consoleの保存recipe照合で再正規化の丸め差を持ち込まない。一般設定の全面的な同一性証明とは区別する。

## Console・Reload・共有表示の操作契約

初回統合は明示した不変の水面recipeを使う。Sampleの`DevelopmentWaterConfiguration`はFFT設定、Time Pass ID、SecondsPerTickとCamera移動の選択を持つ。`EnableWater`は読み込んだ設定を所有し、再生成した固定gridのmesh payloadと設定hashをVisual契約へ接続する。自動GI／大気との同時laneを初回範囲で許可しない。

owned DPVは完全なFFT spectrum texture、Compute製品、生成GeometryのBinding／Bounds、半精度Layout、Layer選択と光学値を持つ。候補とsnapshot復元では、設定hash・mesh・Spectrum・Time以外のFFT Uniformが同じrecipeに一致することを検査する。別seedや別topologyのDPVを現在のrecipeとしてラベルし直さない。この初回のReloadではseed／topologyを変更せず、別recipeは新しいSessionとして扱う。

光学値のReloadは既存owned DPVから関連するSignal／Compositeの完全な値候補を用意し、既存のstaged Renderer／Asset取引へ渡す。旧recipeのPlayと共有表示は候補準備中も保持し、候補GPU検査・現在のepoch／manifest照合・採用が成功した時点でまとめて交換する。10.52の2回の`SetParameters`をatomicな公開setterと呼ばず、完全候補の取引と区別する。失敗は旧Asset・表示・Revisionを保持する。

通常Timeは受理済みGame Stateの保存Tickと明示SecondsPerTickから算出し、既存Time Uniformを更新する。Tick増加でSpectrumやCook製品を毎回作り直さない。Exact Restartは保存SnapshotのTick、同じrecipeと受理済みowned DPVから復元し、未受理の設定や最新ファイルで保存状態を上書きしない。

Timeの反映は対象RendererのDraw前に行い、同じTickを同じownerへ重複反映しない。候補の最終検査でも採用対象の現在Tickを使う。Inspectの`currentRenderParameters`から実Timeと両光学PassのUniform、`computeGeometry`から生成資源／Bounds、`geometryValidation`から小さい検査metadataを取得できる。GPUの変形結果は権威あるSimulationへ戻さない。

表示は既存GPU共有Game Viewのproducer／consumer契約を使う。新接続の準備と採用、旧slotのrelease、exact connectionの退役Ack後に旧producerを回収する。通常表示の画像readback／CPU画像転送を加えない。必要時Capture、再起動後の再表示、Present完了、native／NT／export handle回収は代表Console確認で別々に判断する。consumer import失敗を、採用済みproducerまで完全rollbackした証明として扱わない。

PrimaryとLayerの同frame照合には`GBufferProducerInspection.SourceCompletedSubmission`を使う。これは成功したSource Submitの番号を保持し、後の診断copyやexport copyでは変わらない。従来の`CompletedSubmission`はowner全体の完了番号であり、そのような追加Submitも含むため、両者を同じ意味として比較しない。

共通の`OwnedRuntimePaths`は、保存済みMaterial／MaterialPrograms／ColorPlan、UI製品、Effects／ImagePacking／TransientValidation／GeometryValidationの全所有資源を引き継ぐ。直接の`CreateRenderer`、`CreateGpuPresentationRenderer`と背景候補の経路を同じowned製品へ接続し、Compute Geometry候補の検査guardをファイルパスへ依存させない。

## 起動と明示Reload

通常の起動入口は`project open`である。次はrepository rootから、今回のbuilt CLIと保存済みの代表水面製品を指定する例である。

```powershell
& ./.tools/dotnet/dotnet.exe ./artifacts/water-1080p/cli-product-v2/Engine.Cli.dll project open `
    --path ./src/Samples.GravityGate/Samples.GravityGate.csproj --engine-root . `
    --runtime CoreCLR --console --gpu-game-view `
    --water ./artifacts/water-1080p/gpu-v3/console-water.json `
    --pipeline ./artifacts/water-1080p/gpu-v3/console-water.dpv `
    --pipeline-reload ./artifacts/water-1080p/gpu-v3/console-water-alternate.dpv
```

`--water`は現時点ではWindows CoreCLRのGravity Gate Sampleに限定し、owned DPVの`--pipeline`と`--gpu-game-view`を要求する。recipe JSONは8KiB以下、DPVは512KiB以下で、launcherはDPV1〜6を認識する。起動時に実製品の完全なLoad／recipe照合を行い、不一致を拒否する。起動例のCLI→launcher全経路は今回の実行確認には含めず、CLI v2のビルド確認と、下記の実Console経路の確認を区別する。

`--pipeline-reload`はConsoleに候補ファイル欄と**Reload Pipeline**ボタンを表示する。欄のpathを変更してボタンを押した時だけ完全payloadを読み、`assetPrepare`→`assetPoll`→`assetCommit`を行う。watcherによる自動読込は行わない。pollは最低25ms間隔で通常PlayのTickを進める機会を残す。準備中、GI／Probeの別候補が進行中、またはgenerationが変わった場合は競合を拒否／取消する。両光学Passの値は完全owned候補として一括採用する。

## 実Consoleの代表確認

[Console v5原本](../artifacts/water-1080p/console-v5/console/report.json)はWindows CoreCLR／実別processで19確認passed。Console Product v7、CLI Product v2はwarning0／error0でビルドし、[CPU API v4](../artifacts/water-1080p/api-v4/report.json)は81確認passed、上記GPU v3は111確認passed。[検証前](../artifacts/water-1080p/source-before-console-v5.json)／[検証後](../artifacts/water-1080p/source-after-console-v5.json)の24対象source hashは変更0だった。これは対象sourceの照合であり、repository全体の固定を意味しない。

- 実1920×1080の共有Swapchain Present、TickによるFFT animation／現在Time、Primaryと選択Layerの同じSource完了番号を確認した。通常表示の画像readback／CPU画像転送0、GDI scanline0。明示Captureは別操作として8,294,400bytesを読む。
- 通常UIのPlayが旧epoch／旧connectionのTickとPresentを進める間に、完全な2光学Pass候補を背景で準備し、採用後に新epoch／connectionへ接続した。背景setupは2,635.6383msであり、準備完了までの時間と表示停止時間を同一視しない。この確認を無hitch／60FPSの証明とはしない。
- [共有connection切替原本](../artifacts/water-1080p/console-v5/console/gpu-connection-replacements.json)の実測totalは52.0351ms。内訳としてprepare38.5368ms、import5.1207ms、commit7.3485ms、retire.6329msを観測した。背景候補setupとは別の採用切替費用であり、編集後の切替が16.67ms内に収まるとは主張しない。
- malformed payloadの拒否で旧Snapshot／Frame／connectionを保持した。これは形式不正の拒否であり、GPU実行後の失敗を試した証明ではない。GPUの半精度範囲超過候補は上記GPU v3で別に確認した。
- 保存したSnapshotからRunnerをExact Restartし、受理済みrecipe／DPV／Tickの一致、再接続後の表示、明示Capture RGBAの完全一致を確認した。FFT WaterのObjectIdから実装の`DevelopmentPresentation.WaterInput`へSource選択できる。
- [consumer回収原本](../artifacts/water-1080p/console-v5/console/gpu-consumer-retirements.json)の2 lifetimeはCreated=Destroyed=59、NT opened=closed=27、Present=185、submitted=completed=185、pending0。各live0／allocation0／DeviceDestroyedを確認した。
- producerの通常5回収観測は各live0／allocation0。観測の重複を含み得るため、Created／Destroyedを固有ownerの合計として足さない。[背景回収](../artifacts/water-1080p/console-v5/console/connection-0001/runner/renderer-evidence/background-renderer-retirements.json)の2 ownerは343／343と349／349、live0／allocation0。producer exportは背景9／9と最終2 ledgerの18／18で27／27、process handle3／3、outstanding0を確認した。

専用native約229.92MiBはoffscreenのDeferred専用資源の観測であり、Console全体のVRAM量ではない。動画でのCamera・薄形状・画面外fallback品質、通常共有表示の時間分布と総容量、長期60FPS、泡History、choppy FFT、cascade／LOD、水中、複数透明層、正確な前変形Motion、SDK／NativeAOT全GPU／他Targetは引き続き別工程である。

## 発見

Catalog v52の`development.authoring-job`から`RenderGBufferLayout.StandardHalf`、`RenderGBufferAttachmentFormat`、`StorageFormat/BytesPerPixel`を取得できる。`pipeline.surface-data`は半精度G-buffer guideの可能性を明示し、`pipeline.numeric-buffer`はFFT／水面helperを案内する。Catalogは実Device問い合わせやGPU品質の確認を行わない。
