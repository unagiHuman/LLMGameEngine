# 共通Scene・Material・Texture v1

後続の現在View／Depthと作者Material Program／fieldは[専用契約](render-authoring-view-material-v1.md)／[進捗](../plans/render-authoring-view-material-progress.md)へ。以下は初回Scene工程の範囲と保存契約で、新Material付きScene schema2／packet3の追加と旧schema1／packet2の維持は専用契約に記載する。

2026-10-11。既存 `RenderSceneBuilder`／`ForwardScene`／`Texture2DAsset` を制作APIとして維持し、`RenderSceneDocument` へ所有コピーしてWindowsとWebGPUへ渡す。新しいScene制作モデルや手書きの52／40float packetを通常の制作入口に増やさない。

```csharp
// 既存Frameから保存する場合はshadowEnabled: frame.ShadowEnabledも渡す。
var document = RenderSceneDocument.FromScene(scene);
File.WriteAllText("scene.json", document.CanonicalJson);
var check = document.Check(plan, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile);
ForwardScene windowsScene = document.ToForwardScene();
```

例は [SceneRecipe.cs](../assets/showcase/render-authoring-scene/SceneRecipe.cs)。MeshとMaterialをIDで登録し、opaque sRGB base texture、Metallic／Roughness、InstanceのWorld／ObjectId、Camera／方向光を既存型で制作する。Windowsの通常CoreCLR／Vulkan BuildとShader契約は維持する。

## 保存と対応チェック

人が保存する `scene.json` はschema1、`format: render-scene-v1`。Mesh／index、default PBR Material／明示Mip、provenance、Instance／World／CastShadow／identity、Camera／light／jitter／selection camera、shadowEnabled、clearを保持する。`RenderSceneDocumentJson.Parse`／`Load` は未知・重複項目、非有限値、参照不整合、Texture hash／Mip不一致を拒否する。Mesh／index＋textureのpayloadは64MiB、UTF-8 JSONは128MiB。Textureは既存の1024×1024、opaque sRGB RGBA8、Nearest／Linear、Clamp／Repeat、CPU生成した全Mipを維持する。

`ToForwardScene()` は新しい可変配列を返し、callerの元配列や返した配列の変更がdocumentを変えない。Texture2DAsset自身もprivate pixel／Mipを所有する。`ClearColor` はBrowserの背景指定で、既存Windows rendererへ任意clear値を設定するAPIではない。省略時は既存Windowsの(.02,.025,.04,1)。

以下のコマンドはcheckout rootから実行する。

```powershell
pwsh -File eng/engine.ps1 render example-webgpu --output artifacts/my-render-input
pwsh -File eng/engine.ps1 render check --plan artifacts/my-render-input/plan.json --scene artifacts/my-render-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/engine.ps1 render publish --plan artifacts/my-render-input/plan.json --scene artifacts/my-render-input/scene.json --target webgpu --output artifacts/my-render-site
node eng/webgpu-preview.cjs artifacts/my-render-site
```

PlanとSceneをまとめたcheckは、未対応機能をCook／出力directory作成前に検出する。WebGPUは32Instance、opaque default PBR、単一Camera／方向光を初回対応とする。実Shadow、jitter、Cascade selection、Additive／Premultiplied、custom Material Programは明示拒否する。`CastShadow` flagだけは保持し、ShadowEnabled=falseなら描画しない。生成Geometryは存在するMeshと固定頂点数を一致させ、WebGPUではrigid Worldを要求する。通常Meshのnonuniform scaleは逆転置Normalで接続する。

default Material exportの保存契約にはcustom ProgramBindingを含めない。`RenderSceneDocument.Check(existingScene, target, ...)` はexport前に対応診断を返せる。Windowsの既存Program authoringとrendererは従来入口で使用する。Scene-only Checkは別Planの受入を証明しない。`--scene`を付けたcheckまたは `document.Check(plan, ...)` を使う。

## Browser実行

publisherが生成するBrowser packetはschema2 envelopeで、exact `sceneCanonicalJson`／SHA256と同内容の `scene` を含む。Mesh、Materialごとのtexture、Frameの52float／Instance40float ABIはC# exporterが生成する。Textureは24byte header＋全Mipの既存ContentSha256も照合する。hashは破損検出であり配信元認証ではない。旧手書きschema1は互換入口として残す。

Material samplingはWindowsの公開Material wrapperを再利用し、Nearest／明示float bilinear・trilinear／derivative LOD／addressを共有する。BrowserはRGBA8 unormの各texelをShaderでsRGB decodeしてから補間する。CPUで作ったMipを全てuploadする。Windowsのhardware sRGB decode精度、HDR16float、Tone／出力量子化による差があるため全Backendのbit一致は宣言しない。

`applyScene(packet, manifest, url)` はprivate Mesh／TextureとPlanを一つの候補として準備し、GPU検査成功後にまとめて交換する。失敗候補は回収し、旧Scene／Plan／Revision／Historyを保持する。成功交換ではHistoryを初期化する。Clock進行や通常Camera／Instance更新は `draw(frame)`、cutは明示resetを使う。Shader reprojection／Scene差分更新は未実装。

Browserはhash、形状、f32有限性、Camera範囲、World可逆性、Material参照を確認する。通常Normalの逆転置ABIはC# exporterが生成する。手書きdynamic frameはcallerがこのABIと有限transform契約を維持する。JSで異なる精度の逆行列を再計算して正規C# packetを拒否しない。生成Geometryのrigid World／Normal一致とGPU有限値guardは別に維持する。

Scene payload、Frame buffer、色attachmentをPlan候補の256MiB論理budgetへ合算する。交換中は旧所有者と候補を同時保持するためpeakは一所有者budgetと異なる。Driver／pipelineの物理使用量ではない。通常画像readbackは0、guard receiptは有り。`readSceneTexture(id, level)` は256byte row alignmentの明示Mip診断で、通常Drawには使わない。

## 確認範囲と後続

対象確認・失敗原本は [進捗](../plans/render-authoring-scene-progress.md)。新Sceneの代表CoreCLR／VulkanとChrome WebGPUへ絞る。成功済みのCompute／History全suiteへ件数を合算しない。NativeAOT GPU、SDK同梱、他Browser／GPU／Target、全海／VFX、HTTPS hosting、安定60は未認証。

初回工程の後続であるView／Depthと作者Material Programの資源入力は[専用進捗](../plans/render-authoring-view-material-progress.md)へ。Bloom等、Motion／Temporal、差分Scene更新、Gameplay一般化は別工程。通常のUnicode名を対象とし、病的な不正UTF-16文字列のlossless exportは未認証。
