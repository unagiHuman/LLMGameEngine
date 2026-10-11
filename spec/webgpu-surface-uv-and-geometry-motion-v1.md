# 共通 WebGPU SurfaceUv と固定グリッド変形 Motion v1

2026-10-11。Linux の共通 C# Plan、Slang Cook、所有 manifest と WebGPU executor を、全精度 SurfaceUv と前成功生成頂点の Motion へ接続する。既存 Vulkan の固定グリッドの補間式と所有契約を共通 `Engine.Rendering` API へ移し、海専用の branch は作らない。実 GPU／Browser／画面／性能はこの工程で実行しない。

現在のdevice能力別一回MRT／補助MRTと旧publication互換は[描画統合契約](webgpu-gbuffer-raster-paths-v1.md)を参照。以下の二回rasterは初期契約として保持する。

## 全精度 SurfaceUv の二回 raster

公開 layout は既存 `RenderGBufferLayout.StandardHalfWithSurfaceUv` の canonical JSON と hash をそのまま保存する。layout schema3 の四 plane、SurfaceUvXY／zeroZW の意味を維持し、Plan schema は共通 GBuffer の4を使う。物理配置は次の二回で core の四 attachment／28 byte budget に収める。

| 描画 | 色 attachment | Depth | entry |
|---|---|---|---|
| 基本 Surface | 三 `rgba16float` と `r32uint` Identity、28 byte/sample | `depth24plus`、clear1／write／less | `fragmentGBufferBaseMain` |
| SurfaceUv | 一 `rg32float`、8 byte/sample | 私有 `depth24plus`、clear1／write／less | `fragmentGBufferUvMain` |

両描画は同じ `commonMaterialVertexMain`、現在の generated vertex candidate、index buffer、instance／triangle 順、Frame／Material／Texture／Uniform を使う。同じ encoder 内で隣接して実行し、間でこれらの入力を変更しない。私有 UV Depth に同じ less／先勝ちの順を replay するため、同一 ObjectId 内の coplanar／self-overlap／UV seam の同深度 tie も第一描画と一致する。第一 Depth を equal で読む方式にはしない。

投影 entry は full logical layout の共有 `fragmentGBufferMain(i)` を評価してから必要 plane を返す。UV fragment は `float2`／location0／`float32x2` を反射で要求する。group3／binding0 の `Texture2D<uint>` で第一描画の pixel Identity と `i.objectId` を照合し、不一致を discard する。この条件分岐は full Surface 評価の後に置き、作者の derivative／TangentBasis の uniformity を保つ。finite／half 範囲／normal／coverage の既存 guard を省かない。

共有 reader は四 plane を検査し、group0／binding7 の `texture_2d<f32>` から UV を全精度で読む。`gbufferLightingMain`／8×8×1、View176／作者 Uniform320／extent16 は [GBuffer v1](webgpu-gbuffer-v1.md) と共通。UV extractor は RGBA32F の `(SurfaceUv.x, SurfaceUv.y, 0, 0)` を出す。公開 sample は Float2／None で、その Buffer の xy を Nearest／Clamp／LOD0 で読む。

```csharp
var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalfWithSurfaceUv);
var g = new ShaderGraphBuilder();
var uv = g.SampleSurfaceUv(g.SurfaceUvBuffer("surfaceUv"), g.Input<ShaderFloat2>("uv"));
var samples = new Dictionary<string, RenderAuthoringSample>
{
    ["surfaceUv"] = RenderAuthoringSample.SurfaceUv(surface)
};
// 作者照明内では g.SurfaceUv(g.GBufferSurface()) を使う。
```

同一 builder／graph の所有を要求する。UV を持たない layout、異なる owner、型／semantic／parameter の不一致、raster 前の依存、現在 frame の Surface を `WhenInputsChange` に使う入力は拒否する。`Standard` の52 byte MRT と任意 layout は引き続き未対応であり、全精度 UV を Half へ切り詰める代替は行わない。

## 保存 metadata と ABI

UV layout の Plan `gbuffer` だけ派生した `surfaceUvResource: "gbuffer-surface-uv-<id>"` を持つ。manifest `gbuffer` は `surfaceUvResourceId`、`surfaceUvArtifact`、`defaultSurfaceUvArtifact` と `rasterAbi: "engine-webgpu-gbuffer-split-raster-v1"` を追加する。各 named Material は `surfaceUvArtifact` を持つ。これらを execution metadata hash に含め、allocation 前に Plan／layout／資源名／reflection／source ABI を完全に照合する。

基本 raster の source ABI は既存 `engine-webgpu-gbuffer-raster-v1:<layoutHash>:<materialAbi>`、entry は UV layout のときだけ `fragmentGBufferBaseMain`。UV raster は `engine-webgpu-gbuffer-uv-raster-v1:<layoutHash>:<materialAbi>`、extractor は `engine-webgpu-gbuffer-surface-uv-v1:<layoutHash>:engine-gbuffer-lighting-compute-v1`。Half の既存 entry／wrapper 生成を維持する。clip reconstruction は共有 `uv * 2 - 1` と vertex 一箇所の Y mapping を使い、reader に追加の Y flip を入れない。

## 公開固定グリッド Motion

`RenderAuthoringGeometryMotion.Build` は既存 Geometry binding に、world-space fixed-grid 対応と numeric vertex History を宣言する。公開戻り値 `RenderAuthoringGeometryMotionComposition` は Grid、PassId、PreviousVertices、Motion Buffer と typed ShaderProgram を返す。Vulkan namespace の既存同機能とは型名を分ける。

```csharp
// vertices は Compute 生成済みの Retained RGBA32F、extent=(width*2,height)。
b.GeometryVertices(meshId, vertices, bounds);
var correspondence = RenderAuthoringGeometryMotion.Build(
    b, surface, meshId, "deformation", vertices, width, height, objectId,
    RenderAuthoringResourceLifetime.FrameTransient);
// 任意の後段 Shader／Compute から明示 numeric Motion を読む。
var motion = RenderAuthoringMotionBufferShader.Sample(g, correspondence.Motion, screenUv, samples);
```

入力は同じ builder、全精度 SurfaceUv layout、Retained RGBA32F、固定 extent `(2*width,height)`、VertexRead を持つ既存 generated Geometry binding。width2～256、height2～512、頂点65536以下、index196608以下、ObjectId非零を維持する。Motion 出力は render extent RGBA32F の `(previousUv.x, previousUv.y, previousDeviceDepth, valid)`。既定 lifetime は Retained、同 frame だけの consumer には FrameTransient を明示できる。valid は correspondence の成立であり、disocclusion の判定ではない。

Scene の対象 mesh は一つの identity World instance と matching ObjectId を要求する。各 vertex の UV は `(float)x/(width-1), (float)y/(height-1)` と厳密一致し、各 cell の indices は `a,b,a+1 / a+1,b,b+1` の順に一致しなければならない。UV seam、任意 topology、同 mesh の複数 instance、回転／移動 World は拒否する。Scene Check と packet export は `GEOMETRY_WORLD_GRID_UV`／`GEOMETRY_WORLD_GRID_TOPOLOGY`／`GEOMETRY_WORLD_GRID_IDENTITY_INSTANCE` を返す。Target は WorldGrid に UV GBuffer と明示 Motion がない場合 `TARGET_WEBGPU_WORLD_GRID_CONTRACT_REQUIRED` を返す。

共通 generated stream は8 float／32 byteの Position3、Normal3、Uv2。二つの RGBA texelは `(position.xyz, normal.x)`／`(normal.y, normal.z, uv.x, uv.y)` であり、vertex と GPU guard はこの順を共有する。CPU は初期 packet の固定 UV／indices／instance を、runtime は dynamic frame の instance と generated stream の finite／bounds／normal／UV を再検査する。GPU guard の既存48 byte ABIは pad flag、minimum.w に width、maximum.w に height を使い、fixed-grid flag が有効な場合だけ normalized f32 UV を厳密に照合する。

## 前成功頂点・Camera・History の採用

helper は `<id>-vertices` の固定 extent NumericHistory を宣言し、成功時に現在 vertex source を保存する。screen SurfaceUv から cell と対角を選び、前成功 stream の三頂点を raw `LoadBufferTexel` で読み、既存 Vulkan と同じ barycentric weights で前 world point を復元する。`RenderPreviousViewShader.Project` が前成功 Camera へ投影する。宣言した対象 ObjectId はこの変形対応を使い、他の可視物体は従来 rigid Motion を使う。公開 CPU `InterpolatePrevious` は同じ topology／対角／境界を検査する。

`PreviousView.Project.Valid` は global Camera baseline の valid であり、現在 `SurfaceIdentity.w` は以前の object 対応を証明しない。runtime は対象の ObjectId／sourceEntityId／motionIdentity／mesh hash／vertex ABI hash／WorldGrid が変わると `geometry-correspondence-change` として全 NumericHistory を reset 対象にし、前 View を cold にする。run／render identity／simulation discontinuity と明示 full reset も両者を cold にする。reset と新しい頂点／Camera／hash は guard、error scope、queue completion の成功時だけ採用する。失敗・retry で前成功 source と History／Camera metadata を保持する。

数値 producer の時刻は `HistoryClock` で appearance 比較から分ける。通常の作者照明／Material Uniform の appearance 変更と Camera cut は既存 reset scope を使う。View の色 History は View scope として別に宣言でき、Shared の numeric previous vertices と混同しない。一般 Motion reader は前 UV／depth／valid／delta を返し、finite receipt と UV0～1／depth0～1の既存条件を守る。depth rejection、occlusion／disocclusion、clamp／reactive confidence は作者の後段処理であり、この helper の自動処理ではない。

## 所有・費用・入口

UV second raster は一回の追加描画と、UV texture8 byte／pixel＋私有 Depth4 byte／pixelを要する。RGBA32F extracted UV front／backは合計32 byte／pixel。Geometry の safe candidate、numeric previous vertex Historyのfront／backとimmutable initial seed（Motion付きでは計三面）、Motion output、View色History、guardも固定256MiB transaction-owned budgetへ含める。論理 byte 計上であり、実driver peak／GPU時間／copy cost／性能上の損益は未計測。Storage Buffer stage上限8と Planの予算は緩めない。代表 helper は input／output／aux3＋UV／previous vertices2＋Motion table1の保守的6本、IDs／Depthはtextureとして数える。

UVとRetained出力のaccepted front、History／Cameraは通常 transaction の成功後だけ採用する。FrameTransient Motionは同frame内だけの資源であり、失敗後に前成功Motionのbyteを保つ保証はない。resize は新 owner 候補を完全に作り、失敗時は旧 extent／accepted state を維持して候補を回収する。raw Surface plane／UV texture／Identity／raster Depth は私有作業 attachmentで、失敗 frame の未採用値を含み得る。これらを前成功画像として公開する保証はしない。

```bash
pwsh -File eng/engine.ps1 render example-webgpu --recipe gbuffer-uv --output artifacts/uv-input
pwsh -File eng/engine.ps1 render example-webgpu --recipe geometry-motion --output artifacts/motion-input
pwsh -File eng/engine.ps1 render check --plan artifacts/motion-input/plan.json --scene artifacts/motion-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/verify-webgpu-authoring.ps1 -Recipe geometry-motion -OutputDirectory artifacts/motion-check
```

public fixture は [GBufferUvProbe](../src/Engine.Rendering.WebGpu.Tool/GBufferUvProbe.cs) と [GeometryMotionProbe](../src/Engine.Rendering.WebGpu.Tool/GeometryMotionProbe.cs)。後者は固定3×3 grid、clock更新の generated positions、named opaque Surface、rigid隣接物体、numeric previous vertices、View色History、失敗入力、Tone／FXAAを共通入口へ渡す。packetはMotion bindingとstable instance incarnationを持つschema4である。

## 今回の証拠と後続

今回の証拠は [completion.json](../artifacts/webgpu-linux/surface-uv-motion-20261011/completion.json) に集約し、[surface-uv-motion-20261011](../artifacts/webgpu-linux/surface-uv-motion-20261011) の各原本を保持する。

- [UV host](../artifacts/webgpu-linux/surface-uv-motion-20261011/uv-host-first/site/build-report.json) の14件、[Motion host](../artifacts/webgpu-linux/surface-uv-motion-20261011/motion-host-fixed/site/build-report.json) の11件が成功した。対象Buildは警告0／error0。UV初回main Cookは9 compile／9 compiler process、修正後Motion main Cookは0／0だった。Cook failureでaccepted manifestを保持し、同入力warm Cookでcompilerを起動しないことを対象確認に含めた。
- [最終Node executor](../artifacts/webgpu-linux/surface-uv-motion-20261011/node-complete.json) は340件成功し、UV53／旧Half38／Motion34と従来fixtureを含む。[Motion focused](../artifacts/webgpu-linux/surface-uv-motion-20261011/node-motion-fixed.json) の34件はこの最終runへ含まれる別のfocused確認であり、合算しない。これは実moduleをfake deviceで動かした配置／順序／guard接続／故障時保持／retry／reset／resize／回収の確認である。
- 通常 `render publish --target webgpu` の [UV](../artifacts/webgpu-linux/surface-uv-motion-20261011/uv-published/build-report.json) と [Motion](../artifacts/webgpu-linux/surface-uv-motion-20261011/motion-published/build-report.json) もpassedで、両方のmain compile／compiler processは0／0。各focused hostと同じPlan／manifest hashを返した。
- [通常Motion Target check](../artifacts/webgpu-linux/surface-uv-motion-20261011/target-motion.json) は `canExecute=true`／diagnostics0、Motionの保守的Storage必要数6本だった。Cook reflectionのactive Storageは4本。両公開Buildは警告0／error0で、公開した8moduleずつが現在のsourceとbyte一致した。
- 最初の [Motion host失敗](../artifacts/webgpu-linux/surface-uv-motion-20261011/motion-host-first.log) はnegative fixtureのGBuffer shader契約不足を修正して再実行した。最初の [Node Motion失敗](../artifacts/webgpu-linux/surface-uv-motion-20261011/node-motion-first.json) は検証器のJSON `space` 参照を修正して再実行した。原本は保持し、成功結果へ置き換えない。前GBufferの成功件数と今回の途中runを最終件数へ合算しない。

実GPU／Browser／画面は実行していない。UV tieの実画素一致、変形MotionのGPU数値、disocclusion／temporal画質、GPU時間／copy cost／driver使用量／性能は未検証である。fake deviceはshader数値や実GPUのraster／queue動作を証明しない。

Windows新共通GBuffer adapter、StandardFloat／任意layout、MaterialField GBuffer、選択Layer／透明合成、任意mesh／skin／非identity Worldの変形Motion、disocclusion、LightingBindings／Shadow／Cascade／Cube／IBL、任意Game WASMは後続。実GPU／Browser／画面／数値・品質・性能の受入は別工程に残す。
