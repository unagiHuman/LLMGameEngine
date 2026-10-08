# 公開Surface Raster／G-buffer v1

2026-10-05。[Deferred制作lane DF0〜DF5](../plans/llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)のDF0と限定DF1の契約。[実装・主要経路の結果](../plans/deferred-gbuffer-progress.md)を参照する。

最初は単View、不透明、sample1、単Queue、RGBA32FのSurface属性attachmentと別uint ObjectId／sampled Depthを扱う。作者がattachment名と各channelの配置を公開C#で決める。BaseColor RGB／Metallic／正規化World Normal XYZ／作者Roughness／Emission RGB／Coverageの12項目を各一回保存し、paddingはZero。背景clearは0、Depthは1、IDは0。露出・照明・Toneを属性へ掛けない。全fieldが必要なので有効なlayoutは最低3つのfloat4 attachmentになる。宣言上限8に別IDを加え、実Deviceの総attachment数・format／usage・memoryを個別検査する。

共通Surface IRとTexture2D／numeric Uniform／Normal mapは既存契約から再利用する。Surfaceなし、任意LightingRadiance、属性内のLight／Cube等は原因Node／Resourceを伴って具体拒否する。未知のLighting式を捨てない。G-buffer用FragmentはSurfaceを一回評価して格納する。10.63で追加する明示Material Shadowは下記の同frame契約に従い、一般のLightingRadianceを属性へ混ぜる許可とは区別する。

新しいRenderGBufferPackageはlayout・Fragment／Vertex IR・固定source・生成source・SPIR-V／Reflectionを所有する。既存Materialの入力ABIと同じtexture／uniform descriptorを使用し、Fragment出力だけを新しい検査で照合する。旧Material Package／DPVを改変しない。Cook済み製品の読込・実行はCompilerを要求しない。declared producerのPackageと既存default／named Material PackageのIR／ABIは一致が必要。

公開producerはRenderer owner、stable ID、Scene／View、寸法、layoutを持つ。DrawはGPU専用で画像転送0。必要時Readは保持attachmentだけをcopyし、再描画・History advanceをしない。GPU使用完了を待ち、RGBA32Fの有限値／Depth範囲を検査して独立した診断配列を返す。診断寸法と容量は通常描画の寸法から分離する。失敗した作成は部分資源を回収し、既存producerを保持する。GPUの状態が不明なDevice失敗は既存restart-required方針を維持する。

初回producerは既存ForwardRendererのDevice／asset／descriptor基盤を共有する独立描画入口で、ColorPlanのDeferred選択・画面照明・Post／Presentを接続済みと扱わない。指定memory budgetは全G-buffer画像の論理量を含み、既存数値Buffer予算とは別。実allocationもInspectへ返す。GPU結果を権威あるSimulationへ戻さない。

主要確認は標準／別packingの独立Surface参照、背景・ID・Depth、Texture／Uniform／Normal map、GPU-only Draw、必要時Read、所有Packageの変更隔離／別PID再描画、layout／Material不一致の失敗保持、正常資源回収。DF2以降の画面Lighting／一般Image Binding／制作Job・DPV・Console統合、任意Raster式／形式／state、1080p性能／他Target／正式保存点は追加工程とする。

## 同frameのMaterial Shadow（10.63）

公開`ShaderGraphBuilder.ShadowVisibility`をSurfaceのroughness／Emission等へ組み立てられる。Materialが宣言したDirectional ShadowをGeometryより先に一度描き、FragmentとComputeの両方へdepth-write→sampled-read同期を行う。同じ宣言・layoutのDeferred Lighting／追加出力はMaterial ownerのimage／viewを借用し、mapの確保・描画・容量を重複させない。借用Lightingの`OwnedShadowMapCount`／実`ShadowCasterDraws`は0、`SharedMaterialShadowProducerId`から実ownerを辿る。Queryのgeometry区間は先行するMaterial Shadow描画を含む。

Shadowのcaster集合は同frameのScene全体から作る。LayerのSurface選択でcasterを切り替えず、Layerはprimaryのexact Frame参照・hash・submissionのreceiptが一致したmapだけを読む。生成Geometryは最初のShadow vertex読取より前にreadyにする。受理されていない値／別owner／未準備mapは具体拒否する。成功Fence後に`SourceCompletedSubmission`／描画hashを公開し、Projection値更新時は新mapの描画完了までpendingとする。Material ownerだけがmapを回収する。[公開制作・focused確認](water-time-and-optics-v1.md)／[結果と範囲](../plans/water-time-and-optics-progress.md)。

## 公開C#での制作例

`RenderGBufferLayout.Standard`は3 plane。別packingでは各必須fieldを一回だけ配置する。例えばBaseColorRとMetallicを通常とは違うchannelへ移し、layoutをCook製品に含める。

```csharp
var layout = new RenderGBufferLayout("custom", [
    new("surface-a", RenderGBufferChannel.Coverage, RenderGBufferChannel.NormalZ,
        RenderGBufferChannel.BaseColorB, RenderGBufferChannel.Roughness),
    new("surface-b", RenderGBufferChannel.Metallic, RenderGBufferChannel.EmissionR,
        RenderGBufferChannel.NormalX, RenderGBufferChannel.BaseColorR),
    new("surface-c", RenderGBufferChannel.EmissionB, RenderGBufferChannel.NormalY,
        RenderGBufferChannel.EmissionG, RenderGBufferChannel.BaseColorG)
]);
var surface = MaterialShaderAuthoring.SurfaceFragment();
var cooker = new ShaderDevelopmentCooker(engineRoot, cookDirectory);
var material = cooker.CookMaterial(surface).Package;
var geometry = cooker.CookGBuffer(surface, layout).Package;
// fixedPaths/effectsは既存のCook済みShader入口。scene.CameraIdは"view"。
using var renderer = new ForwardRenderer(fixedPaths with { MaterialPackage = material },
    new RenderPipelineSettings(640, 360, 640, 360), effects);
var producer = renderer.CreateGBufferProducer("geometry", "world", "view",
    geometry, programs: null, width: 640, height: 360);
var draw = renderer.DrawGBuffer(producer, scene, "world"); // GPU内に保持、画像転送0
var inspection = renderer.InspectGBuffer(producer);
var roi = renderer.ReadGBuffer(producer, "surface-b", x: 100, y: 80, width: 32, height: 32);
renderer.ReleaseGBufferProducer(producer);
```

named Materialを使う場合は、既存`MaterialProgramLibrary`の各programと同じFragment／Vertex IR・入力ABIのG-buffer Packageを、`programs`へ同じprogram IDで渡す。全Packageのlayout hashも一致させる。値変更は`MaterialProgramBinding`／Sceneを更新して再Drawし、Shader IRとlayoutが同じなら再Cookしない。

`Layout.Find(field)`でattachment／component、`Layout.Meaning(field)`で色／数値の意味を取得する。Packageの`Fragment.SurfaceOutputs`と`SourceMap`から対応Surface NodeとC#の出所を確認できる。`InspectGBuffer`は実Image／View、format、logical bytes／実allocation、完了submit、Draw revision、使用Package keyを返す。返却配列と`ExportFiles`のbyteは所有コピー。

## 対応範囲と容量

producerは1 Rendererに最大4つ、各extentは1〜2048、既定画像予算64MiB（明示範囲1〜256MiB）。標準3 plane＋ID＋D32 Depthの1080p論理量は116,121,600 Bであり、既定予算では拒否する。128MiB等の明示予算と実Device検査により作成可能だが、本工程で1080p性能を認証しない。Inspectの実allocationはlogical budgetと区別する。

Readは単一attachment／ROI、4MiBまで。1080p全planeのreadを暗黙縮小せず、ROIを指定する。Readによるstagingは再利用し、通常Drawはcopy／mapしない。Drawは単Queueの同期完了待ちで、async／並列描画を追加しない。

Rasterは既存rigid Geometry、identity Vertex IR、opaque Surface、固定Depth LESS／write、sample1、既存cull stateを使用する。作者が自由に選べるのはSurface式・現在値・Scene配置・attachment IDと12 fieldのchannel配置。任意format／load／blend／任意Vertex式／一般Image readerは未公開。背景Coverage 0、Geometry Coverage 1は有効画素の印で、SurfaceのAlphaを透過やcutoutとして扱わない。

新Package schema1は旧Material／DPV schemaを変更しない。所有製品の再読込はSlangなしで検査・GPU再描画できる。本工程のportable保存はShader／layout／Material Binding／Textureを扱い、Scene・SimulationのSnapshot、制作Job全体、GPU pixels checkpointを追加しない。GPUの非有限値は明示Readで検出し、通常Drawだけで候補の全画素検査をしたことにしない。
