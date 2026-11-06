# ComputeからGeometryへの公開入力・Gerstner海面 v1

2026-10-07。[一般Compute／Buffer／Copy](general-render-passes-v1.md)の数値出力を、同frameのGeometryへ接続する限定契約。対応する[進捗・検証範囲](../plans/compute-geometry-and-ocean-progress.md)を参照する。Water能力R27の波形Geometryに着手する範囲であり、川／湖／海の全Water機能や一般GPU Geometryの完成を示さない。

## 公開制作入口

`RenderAuthoringComposer.Resources.GeometryVertices(meshId, vertices, bounds)` は、同Builderの数値Bufferを指定Meshの頂点streamへ接続する。`ColorPipelineBuilder.GeometryVertices`も同じ契約を使う。既存Meshのindices、Material、instance World、ObjectIdを保持し、生成Position／Normal／UVを既存Forwardまたはfused DeferredのGeometry・Shadowへ渡す。Sample識別やエンジン内の波専用描画分岐は使わない。

|項目|初回契約|
|---|---|
|ABI|`engine-geometry-vertex-32-v1`、1頂点32bytes。local Position.xyz／Normal.xyz／UV.xy。Normalは方向として受け取り、guardがunitへ正規化|
|数値配列|row-majorのRGBA32Floatを2要素で1頂点として解釈。第1要素はPosition.xyz／Normal.x、第2要素はNormal.yz／UV.xy|
|Buffer|固定extent、Retained、同owner、明示`RenderBufferUsage.VertexRead`、既存Compute／Copyの単一writer|
|個数|最大16Mesh binding、1streamは3..65536頂点。実Meshの頂点数と完全一致し、既存indicesの範囲検査を維持|
|Bounds|`RenderGeometryBounds(Minimum, Maximum)`。有限のlocal AABBでMinimum≤Maximum。全受理animation値の生成Positionを含む|
|実行|単一Queue。生成Compute／Copyの依存閉包→GPU guard→Geometry／Shadow→Lighting／Post→通常owner Fence|
|対応Target|Windows Vulkan、明示Capability `compute-geometry-v1`。他Targetの実行・offline対応は本v1に含めない|

`RenderBufferUsage.All`は既存4usageの値15を保持する。頂点入力は`All | VertexRead`などで明示する。GPU allocationにVertexBuffer互換usageを付けても、宣言のVertexRead検査を省略しない。元のBuffer予算・Pass／Resource／Shader／保存上限は変更しない。guard用のsafe vertex bufferと診断metadataの実allocationは別途増える。

Geometryへ必要なwriterからCompute／Copy依存をたどり、Sceneより前に実行する閉包を決める。初回はEveryFrameに限定し、閉包の数値出力もRetainedにする。頂点stream自体は固定RGBA32Floatだが、中間Bufferには既存のrender-relative extentや少channel形式を使える。所有immutable Texture／Cubeと先行数値Bufferを明示Samplingできる。Scene Color／Depth／Normal／Roughness／Shadow／Motion／Historyや同frameのGeometry結果を読む依存、一般Image producer、WhenInputsChange、FrameTransientは具体的に拒否する。Sceneを読んだ変形で同じSceneを生成するcycleを、前frameデータへの暗黙置換で成立させない。

GraphにはCompute／transferから`vertex-input-read`への順序・Barrierを宣言する。Forwardとfused DeferredのShadowも同じ生成streamを読む。旧Deferred逐次Submit比較経路と、Pipelineを通さない単独G-buffer Drawは明示拒否する。mapped instanceのWorldはaffineかつ3軸がorthonormalなrigid行列に限定する。MaterialのVertexはPositionをそのまま`float4(position, 1)`へ渡すidentity式に限定し、追加変形はComputeで宣言する。`worldTangent`／`worldBitangent`を要求するMaterialは、生成UVのtriangle検査を実装するまで拒否する。

mapped instanceは全件を描画対象に含め、CPU Mesh頂点だけを根拠にcullしない。Boundsは生成頂点のdomain検査と変換演算のheadroom検査に使い、この初回実装ではBounds cullingへ使わない。mapped Meshの剛体Motionは無効として返し、静的MeshHashが同じことを前frame変形の証明にしない。

## GPU guard・失敗境界

生成BufferをそのままRasterへ渡さず、GPU guardが全頂点の8成分finite、Normalの二乗長がfiniteかつ`>=1e-8`、Positionが宣言Boundsの閉区間内であることを検査する。成功recordのNormalをunitへ正規化し、別のsafe streamへ書く。既存の候補全float検査だけでは、有限のゼロ法線やBounds外Positionを検出できない。失敗はsticky metadataへ記録し、そのrecordをBounds.Minimum／上向きunit Normal／UV0へ置き換えてGPUの後続処理を保護する。置換によって不正候補を成功扱いしない。

Draw前のCPU検査では、rigid Worldとidentity Vertexの制限の下で、Boundsの8隅から絶対成分の保守的なdouble envelopeを作る。World→現在Camera／main Light／一般Shadow・Cascade・SelectionViewへ伝播し、Eye方向と使用中のPoint／Spot Light距離の二乗も含め、float32のoverflowを避けるheadroomを検査する。これは実GPUの全変換結果をreadbackして走査する検査ではない。実Position／Normal／UVのdomain検査をGPU guardが受け持ち、変換側の安全範囲をhost preflightが受け持つ。

通常owner Fence後に、Meshごとに16bytesの検査metadataだけをCPUへ取得する。通常の波形頂点readback／CPU再計算・upload／画像転送は追加しない。metadata取得の費用は通常Drawへ加わるため、画像転送0をCPU転送0や無料の検査と表現しない。成功Fenceだけで候補品質を認定せず、guard結果が成功した後に完了frame・History等を受理する。

`PipelineDevelopmentSession`の不正候補は回収し、旧Renderer／Plan／Revision／受理済み値／warm Historyを保持する。任意の値変更は次Drawのguard対象となる。既存`SetParameters`は同一IR／Bindingと値型・finiteの検査であり、setter呼出し自体をGPU出力検証としない。

## 標準C#から作る最小例

以下の`job`、`session`、`sceneFrame`、`settings`、`effects`は既存の[制作Job](rendering-authoring-workflow-v1.md)契約の入力。`sceneFrame`には`ocean.CreateGeometry("water")`で作った固定indicesのMeshと、そのinstance／不透明Materialを含め、Scene／Camera IDを一致させる。

```csharp
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var ocean = OceanWaveAuthoring.Build(
    new OceanGridDefinition(65, 65, new Vector2(40f), Vector3.Zero),
    [new OceanWave(new Vector2(1f, .3f), .35f, 8f, .5f)]);
var waterMesh = ocean.CreateGeometry("water"); // Sceneへ一度だけ登録する

var applied = job.TryApply(session, session.Revision, sceneFrame, "world",
    settings, effects, composer =>
    {
        var vertices = composer.Resources.StorageBuffer("water-vertices",
            ocean.Grid.BufferExtent,
            RenderBufferUsage.All | RenderBufferUsage.VertexRead,
            RenderResourceLifetime.Retained, RenderBufferFormat.Rgba32Float);
        composer.Compute("waves", vertices, ocean.Shader);
        composer.Resources.GeometryVertices("water", vertices, ocean.Bounds);
        return composer.Forward("geometry", "world", "view").Color;
    }, RenderTargetProfile.WindowsLight);

if (applied.Applied)
    job.SetParameters(session, session.Revision, "waves", ocean.WithTime(1f));
```

`ocean.Compose(composer, "waves", "water", "water-vertices")`は上のStorageBuffer／Compute／GeometryVertices宣言の便利入口。通常Drawは現在TimeのUniformからGPU頂点を生成する。波の数・方向・波長等の構造変更は完全候補を再制作して採用する。Material表現は別の公開Surface／Lighting契約で作者が組み立てる。

## Gerstner波の限定helper

`OceanWaveAuthoring.Build(grid, waves, initialTime)`は所有した1..8波から型付きComputeを作る。各波はlocal XZ方向、振幅、波長、水平変位係数Steepness、深水angular frequencyに掛けるSpeed、Phaseを持つ。`k=2π/Wavelength`、`ω=sqrt(9.81*k)*Speed`、位相は`k*dot(Direction, baseXZ)-ω*Time+Phase`。水平変位は`Amplitude*Steepness*Direction*cos(phase)`、鉛直変位は`Amplitude*sin(phase)`。Normalは位置の解析的XZ微分のcrossから求める。

|制約|範囲|
|---|---|
|grid|Width2..256、Height2..512、頂点≤65536、triangle indices≤196608。Buffer extentは`(2*Width, Height)`|
|grid domain|Size各軸は正で≤100000、Origin各成分の絶対値≤100000、すべて有限|
|wave domain|有限・非ゼロDirectionを正規化。Amplitude0..10000、Wavelength.01..1000000、Steepness0..1、abs(Speed)≤10、abs(Phase)≤2π|
|slope|`sum(Amplitude*k*Steepness)≤.8`、`sum(Amplitude*k)≤4`。法線の退化を避けるためのhelper制約|
|Time|`initialTime`／`WithTime`は有限・絶対値≤86400秒。Time Uniform名は`oceanTime`|

Boundsはflat gridに全波の水平`sum(abs(Direction.xz)*Amplitude*Steepness)`と鉛直`sum(Amplitude)`を足し、f32丸めの外向きpaddingを含める。時間ごとのCPU波形生成をBounds計算の前提にしない。`CreateGeometry`のflat頂点はScene authoring用の初期Meshであり、毎frameの表示波形ではない。`EvaluateVertex`／`Evaluate`は独立double解析参照の明示診断で、通常Drawや権威あるSimulationへ自動接続しない。長いTimeの三角関数精度や一般海面品質は別に測る。

## 保存・探索・診断

GeometryInputsを使うColorPlanだけschema20。Mesh ID、Buffer Resource、版付きvertex ABI、BoundsとCompute／Copy宣言・現在Uniformを保存する。新機能を使わない旧Planのschema／bytesを維持する。Profile Recompileと`ExportColorPipeline()`はbindingを保持する。Composition identityはbinding・Boundsを含み、現在Uniformを含む完全保存物はPayload SHAで識別する。

owned packageにはCompute製品と`geometry-validate.comp.spv` guard製品を含める。GPU頂点contentsは保存せず、compiler-free cold restoreで宣言から再生成する。authoring参照へのfallbackやCPU波形への暗黙代替は行わない。保存時は元のdefaultsではなく既存`SaveCurrent`／Exportの現在値を使う。

`plan.InspectGeometryInputs()`、`InspectBuffers()`、CompositionのPass／Resource／必要Capability、実frameのGraph／Barrierが入口。宣言Inspectを実行・品質証拠に置き換えない。

`ForwardRenderer.InspectGeometryValidation()`と`PipelineDevelopmentSession.InspectGeometryValidation()`はMeshごとの`RenderGeometryValidationObservation`を返す。Mesh／source Resource／safe Resource、native source／vertex handle、guard SHA、直近writer Pass／Shader SHA、CompletedSubmission／成功Framesを観測する。直近writerがCopyならShader SHAは空で、祖先Computeの出所はGraphからたどる。`LogicalBytes`はsourceを除いた追加量（safe頂点bytes＋flag16＋readback16）。`HostMappedBytes`はowner内の全Meshを合算した累積取得量で、各行に同じ値を持つ。行を合計して転送量を求めない。CompletedSubmissionはownerの完了serialであり、Framesやguard SHAと合わせて解釈する。

|診断|主な原因|
|---|---|
|`COLOR_PLAN_OWNER`／`RENDER_BUFFER_USAGE`|別owner、VertexRead等の明示usage不足|
|`GEOMETRY_BUFFER_LAYOUT`／`GEOMETRY_BUFFER_VERTEX_COUNT`|形式・寿命・固定extent・頂点数が契約外|
|`GEOMETRY_BUFFER_BOUNDS`／`GEOMETRY_BUFFER_MESH_DUPLICATE`|不正Bounds、同Meshへの重複binding|
|`GEOMETRY_BUFFER_PRODUCER_REQUIRED`／`GEOMETRY_BUFFER_CYCLE`|producer不足、依存cycle|
|`GEOMETRY_BUFFER_PREPASS_UNSUPPORTED`／`GEOMETRY_BUFFER_SCENE_DEPENDENCY`|Sceneより前に実行できないproducer・sample依存|
|`GEOMETRY_BUFFER_JSON_VERSION`／`GEOMETRY_BUFFER_ABI`|保存schemaとbindingの不一致、未知ABI|
|`RENDER_GEOMETRY_MESH_REQUIRED`／`RENDER_GEOMETRY_VERTEX_COUNT`|実SceneのMesh不足、生成streamと実Meshの頂点数不一致|
|`RENDER_GEOMETRY_FUSED_SUBMISSION_REQUIRED`／`RENDER_GEOMETRY_PIPELINE_DRAW_REQUIRED`|非fused Deferred、Pipelineを通さない単独G-buffer Draw|
|`RENDER_GEOMETRY_IDENTITY_VERTEX_REQUIRED`／`RENDER_GEOMETRY_TANGENT_UNSUPPORTED`|追加Vertex変形、未対応tangent消費Material|
|`RENDER_GEOMETRY_RIGID_WORLD_REQUIRED`／`RENDER_GEOMETRY_TRANSFORM_ENVELOPE`|Worldがorthonormal affineでない、宣言Boundsからの変換headroom不足|
|`RENDER_GEOMETRY_GPU_INVALID: mesh=… vertex=…`|生成頂点のfinite／Normal／Bounds違反。示すindexは当該Meshの不正頂点|
|`RENDER_GEOMETRY_MEMORY_BUDGET`／`RENDER_GEOMETRY_DEVICE_LIMIT`|source＋safe／metadataの予算、実Device制限不足|
|`RENDER_GEOMETRY_VALIDATION_ABI`／`RENDER_GEOMETRY_VALIDATION_RESULT`|guard製品ABI不一致、検査metadataの不正形式|
|`OCEAN_GRID_SHAPE`／`OCEAN_GRID_DOMAIN`|grid個数・座標の契約外|
|`OCEAN_WAVE_COUNT`／`OCEAN_WAVE_DOMAIN`／`OCEAN_WAVE_SLOPE`|波の個数・係数・合計slopeの契約外|
|`OCEAN_TIME_DOMAIN`|helperのTime範囲外|

FFT spectrum、透明／屈折、泡、岸・深度との相互作用、前frame変形Motion、underwater、LOD／tessellation、流れ・浮力Simulation、Console／SDKの完全制作統合、他Target、一般品質・長期60FPSは後続。

## 網目の外側への続き（2026-11-06）

有限の網目の外に水面を続ける `OceanFarFieldAuthoring` は [水面を水平線までつなぐ v1](ocean-far-field-v1.md) を参照する。物体の陰で波を弱める場は [物体で波が弱まる場 v1](world-obstacle-field-v1.md)。
