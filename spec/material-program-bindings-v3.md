# 公開Material Program / Uniform・Texture Binding v3

2026-10-04。[公開Opaque Material Surface](material-surface-v2.md)を、名前付きCook製品とMaterialごとの所有入力へ進める限定契約。ゲーム側の型付きC#式で5つのSurface属性を構成し、同じScene内で異なるProgramを選択する。現在の対象はWindows VulkanのOpaque Forward/HDRである。本文は実装契約を記録し、今回のCoreCLR/NativeAOT・実GPU・Consoleの検証成功を主張しない。

## 公開APIと選択規則

`MaterialProgramLibrary`は1〜8個の`programId → MaterialShaderPackage`と、任意の最大128件の`materialId → MaterialProgramBinding` defaultsを所有する。Program IDは最大64文字の有効な非予約ASCII Shader識別子で、Material IDは空白だけを不可とし最大128文字。Cook製品は従来のvertex/fragment/shadow/hdrの4製品を保持する。

`ForwardShaderPaths.MaterialPrograms`にLibraryを指定し、Materialは`ForwardMaterial.ProgramBinding`、または`RenderSceneBuilder.BindMaterialProgram(materialId, binding)`で選ぶ。選択は次の順である。

1. Sceneの明示`ProgramBinding`があれば、その完全Bindingを使用する。
2. 明示Bindingがなければ、Libraryの同じMaterial IDのdefaultを使用する。
3. 両方なければ、Renderer共通の`ForwardShaderPaths.MaterialPackage`を使用する。

明示BindingとdefaultのUniform/Textureを部分的にmergeしない。明示Bindingが不足していてもdefaultで補わず、そのProgramの宣言との不一致を拒否する。defaultsはConsole等の既存ゲームの安定Material IDにも公開契約から適用できる経路であり、特定Sample専用のShader分岐ではない。

Libraryを指定するときも、共通fallbackの`MaterialPackage`は必要である。fallbackへBound Surfaceを直接指定することは`MATERIAL_PROGRAM_DEFAULT_BOUND`で拒否する。Bound SurfaceはLibrary内のProgramとして指定する。Libraryなしの明示Scene Bindingは`MATERIAL_PROGRAM_LIBRARY_REQUIRED`、未知のProgram IDは`MATERIAL_PROGRAM_MISSING`となる。

## Surface、Uniform、Textureの型

BaseColor / Metallic / Roughness / Emission / World Normalの出力型、色空間、Opaque Alpha=1、範囲・有限性・Normal検査は[Surface v2](material-surface-v2.md)と同じ。既存7入力`sampled/factor/uv/metallic/roughness/worldNormal/worldPosition`も維持する。`sampled`は既存BaseTexture、その他はwrapperの固定入力であり、追加Bindingに重複指定しない。

|追加入力|現在の上限・契約|
|---|---|
|Uniform|Programごと最大16個。Float/Float2/Float3/Float4/Bool。Bindingは宣言された名前すべてをちょうど1回指定|
|Uniform値|対応する1〜4成分の有限f32配列。Boolは1成分の0または1|
|Texture|Programごと最大4個の`Texture2D` / Float4。BindingはResource宣言の名前すべてをちょうど1回指定|
|Texture Semantic|LinearColorにはSrgb、NoneにはDataの`Texture2DAsset`を指定。暗黙変換しない|
|Sampling|`ShaderGraphBuilder.Sample(texture, uv, lod)`で明示LOD。UV/LODは有限、LODは0〜MipCount−1。範囲外は無効Surfaceとして検出|
|Filter / Address|Texture所有設定のNearest/Linear、Clamp/Repeat。Linearはbilinearと隣接Mipの補間、Nearestは最寄りMip|

`Texture2DAsset`はRGBA8と自身のMipを所有する。追加TextureのAlphaはデータとして式で利用できるが、最終BaseColorのAlphaは厳格に1である。既存BaseTextureは従来通りOpaque Srgbである。追加TextureのLODはderivativeから自動選択しない。既存`sampled`のderivative LODと区別する。

`MaterialShaderAuthoring.IsBound(fragment)`は、Surfaceに追加UniformまたはResourceがあればtrue。ABIは`engine-opaque-surface-bindings-v3`となる。Texture Resourceを持つSurfaceはIR schema5、追加UniformだけのSurfaceはschema4である。`AbiFor`とIRのSurface/Resource/追加UniformからABIを決め、ManifestのABIだけの偽装は拒否する。

追加UniformはOrdinalの名前順で320 byteの20×float4 UBOの先頭16 slotへ配置する。未使用成分・slotは0。TextureもOrdinalの名前順で、残る4 slotにMipCount/filter/addressを配置する。set2 binding0はUBO、binding1〜4は追加SampledImage。ReflectionではUBOの320 byte/stride16とTextureの型・set/bindingを検査する。一般Buffer、StorageImage、Samplerの自由な宣言をこのABIで受け入れない。

## ゲーム側の制作例

次は追加Textureの色と数値Uniformから発光を組み立てる。式の変更はCookを行い、値の変更は所有Bindingを交換する。

```csharp
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var b = new ShaderGraphBuilder();
var detail = b.Texture2D("detail", ShaderSemantic.LinearColor);
var uv = b.Input<ShaderFloat2>("uv");
var gain = b.Uniform<ShaderFloat>("emissionGain");
var detailColor = b.Sample(detail, uv, b.Constant(0f));
var color = b.Multiply(detailColor,
    b.Uniform<ShaderFloat4>("factor", ShaderSemantic.LinearColor));
var program = b.BuildSurface("detailGlow", new ShaderMaterialSurface(
    BaseColor: b.Compose(b.Rgb(color), b.Constant(1f)),
    Metallic: b.Uniform<ShaderFloat>("metallic"),
    Roughness: b.Uniform<ShaderFloat>("roughness"),
    Emission: b.Scale(b.Rgb(color), gain),
    Normal: b.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)));

bool bound = MaterialShaderAuthoring.IsBound(program); // true
string abi = MaterialShaderAuthoring.AbiFor(program); // bindings-v3
File.WriteAllText("detail-glow.ir.json", program.CanonicalJson);
```

```powershell
pwsh eng/shader.ps1 material build --graph detail-glow.ir.json --output artifacts/detail-glow
pwsh eng/shader.ps1 material inspect --package artifacts/detail-glow/package.json --stage fragment
```

Cook後は次のように接続する。`mesh`、`simulationBinding`、`fixedPaths`、`effectsPath`はゲームが既存の公開契約で用意したGeometry、権威Stateの出所、Cook済み固定UI Shader、Effects Shaderの値とする。

```csharp
var detailTexture = new Texture2DAsset(2, 2,
    [255, 80, 40, 255, 40, 220, 80, 255,
     40, 80, 255, 255, 240, 220, 40, 255],
    TextureColorSpace.Srgb, TextureFilter.Linear, TextureAddress.Repeat,
    generateMips: true);
var inputs = new MaterialProgramBinding("glow",
    new Dictionary<string, float[]> { ["emissionGain"] = [.5f] },
    new Dictionary<string, Texture2DAsset> { ["detail"] = detailTexture });
var glow = MaterialShaderPackage.Load("artifacts/detail-glow/package.json");
var fallback = MaterialShaderPackage.Load("artifacts/default-material/package.json");
var library = new MaterialProgramLibrary(
    new Dictionary<string, MaterialShaderPackage> { ["glow"] = glow },
    new Dictionary<string, MaterialProgramBinding> { ["panel"] = inputs });

var scene = new RenderSceneBuilder()
    .AddMesh(mesh)
    .AddOpaqueMaterial("panel", Vector4.One, roughness: .4f)
    .BindMaterialProgram("panel", inputs) // defaultsよりこの完全Bindingを優先
    .AddCamera("main", ForwardCamera.Game)
    .AddInstance("panelObject", mesh.Id, "panel", Matrix4x4.Identity, 1);
var frame = scene.BuildFrame(simulationBinding, "main");
var paths = fixedPaths with { MaterialPackage = fallback, MaterialPrograms = library };
using var renderer = new ForwardRenderer(paths, new RenderPipelineSettings(),
    new RenderPipelineShaderPaths(effectsPath));
var capture = renderer.CapturePipeline(frame.ToForwardFrameInput());
var programs = renderer.InspectMaterialPrograms();
```

`MaterialProgramBinding`はUniform配列をcopyして所有し、getterも独立copyを返す。Texture2DAssetとCook製品は公開境界で内部配列を露出しない。`WithUniforms`は追加Uniformの辞書全体を置き換え、Textureは保持する。`ContentSha256`は現在の追加Uniform値も含む描画入力の識別、`StaticContentSha256`はProgram IDと名前付きTexture content hashの識別である。Cook製品の識別はLibraryのCacheKeyから別に検査する。

```csharp
var brighter = inputs.WithUniforms(
    new Dictionary<string, float[]> { ["emissionGain"] = [1.25f] });
scene.BindMaterialProgram("panel", brighter);
var next = scene.BuildFrame(simulationBinding, "main");
var nextCapture = renderer.CapturePipeline(next.ToForwardFrameInput());
```

Program/Textureが同じ場合、追加UniformのUBOだけを更新し、Cook製品・Pipeline・Textureを再生成しない。RenderSceneBuilderの生成Material identityは明示Bindingの`StaticContentSha256`を使うため、追加Uniform値だけの変更では`AssetSha256`を変えない。同じ静的Sceneとbinding epochを維持する開発Captureでも、追加Uniformを動的入力として扱う。旧7入力のfactor/metallic/roughness等のScene Material属性は従来の静的asset検査を維持し、この変更によって全Material属性を動的扱いにしない。

ProgramまたはTexture内容を変える場合、Directの通常描画はMaterialのGPU入力を交換できる。開発Captureでは静的asset検査に従い、新候補または別Rendererで反映する。Library defaultからSceneの明示Bindingを追加する操作も、生成Material identityが変わる場合は静的変更となる。同じProgramを結果的に選ぶことと、Sceneに同じ静的宣言があることを混同しない。Consoleの保存assetを更新する場合は現在値を含む新しいDPV3候補を作る。Direct/開発Captureの動的追加Uniform更新と、Console/Reloadの保存asset・候補交換を区別する。

## 実行・失敗保持・出所

Material Programの型・名前・色空間とBackendのTexture形式を、GPU upload/cache変更とHistory reset/swapの前に検査する。Surfaceを含むLibraryにはHDR Pipelineが必須で、設定なしは`MATERIAL_SURFACE_HDR_REQUIRED`となる。実行は既存のsingle queue/Fence待ちに従い、Materialごとのforward/shadow Pipelineとdescriptorをbindする。

Rendererの最終Material cacheは、各MaterialのBaseTextureと解決後の追加Textureを合わせて64MiBの論理byte予算を持つ。今回のSceneにない保持済みcacheも含め、今回のScene IDに対応する旧cacheは新しいBindingへ置き換えて数える。同じTextureを複数Materialが使うと実imageもMaterial単位で作るため、各Material分を加算する。超過はupload/History変更の前に`MATERIAL_PROGRAM_TEXTURE_BUDGET`で拒否する。失敗保持のため旧入力を持ちながら候補を作る一時的な旧+新の資源量は別であり、64MiBをnative peak allocation上限としない。Material IDのRenderer cache上限128も維持する。

IR Divide、追加Sampling、Surface fieldのguardは無効値をstickyに保持する。LOD異常や隠されたゼロ除算もHDR NaN sentinelとなり、Consoleの候補診断は`PIPELINE_NONFINITE_RESULT`で拒否する。Native Slang内部はIR演算guardの対象外で、返されたSurface fieldを検査する。GPU装置エラーによるpoisonは通常の候補拒否と区別し、restart-requiredとする。

`InspectMaterialPrograms()`は、upload済みMaterialについてProgram ID、CacheKey、ABI、Binding hash、実製品SHA、Pipeline/Layout/UBO/descriptor/Imageのhandle、Uniform slot/value・更新回数、Texture hash/extent/mips/filter/addressを所有copyで返す。`DrawnForward` / `DrawnShadow`は直近の各Passの記録で、そのMaterialのdrawを発行したかを表す。cacheにupload済みでも、今回のSceneにない、culled、Shadow無効等の場合は対応するboolがfalseとなる。画素が可視になったことやphysical scanoutの証明とは区別する。SceneのShader出所は既存Object/Material provenanceも維持する。Graphの`material-inputs`は追加Texture群を表すimported resourceであり、個別imageはBinding/native観測で追う。一般Resource Graphの自由な宣言を実装済みとしない。

候補Sessionは別RendererでMaterial LibraryとScene/ColorPlanを描画し、診断成功後に交換する。候補の失敗は旧RendererのProgram/Binding/Historyを保持する。GPU結果を権威Simulationへ戻さない。資源回収・失敗保持の実測結果は進捗へ別途記録する。

## Library JSONとDPV3保存

authoring用Library JSONはschema1。相対参照はLibraryファイルのディレクトリから解決し、TextureのhashはFTX2ファイルのSHAではなく、復元した`Texture2DAsset.ContentSha256`である。

```json
{
  "schemaVersion": 1,
  "programs": { "glow": "detail-glow/package.json" },
  "defaults": {
    "panel": {
      "program": "glow",
      "uniforms": { "emissionGain": [0.5] },
      "textures": {
        "detail": { "path": "textures/detail.ftx2", "hash": "<ContentSha256>" }
      }
    }
  }
}
```

`MaterialProgramLibraryJson.Load`は未知key・重複key・宣言とBindingの不一致を拒否する。JSONと参照Textureは各1MiB以下。書き出しは`Write(library, programReference, textureReference)`でゲーム側の参照関数を渡せる。Textureを持つLibraryを参照関数なしの`Write(library)`へ渡すと`MATERIAL_TEXTURE_EXPORT_REQUIRED`となる。`ForwardTexturePayload.Encode`でFTX2を保存し、参照関数はその保存先を返す。

`DevelopmentPipelinePackage.Create(..., colorPipeline: plan, materialPrograms: library)`はDPV3を選ぶ。Material Libraryなしでは従来通りDPV1/2を選ぶ。DPV3は次を保存する。

- fallback MaterialとLibrary全ProgramのIR/生成source/原本source/4 Cook製品とReflection。
- defaultsのProgram ID、現在の追加Uniform、Texture内容・色空間・Mip生成/filter/addressとcontent hash。
- Pipeline settings、固定Effects/UI、任意の旧PostまたはColorPlanのowned Shader/Texture/History宣言。

任意のScene、Geometry、権威State、Sceneの明示Bindingをこのclosureへ自動保存しない。Sceneの明示Bindingはゲーム側で再構築する。defaultsで持つBindingとTextureはDPV3から復元できる。GPU handle・History pixelsは保存せず、別Rendererはcoldから描く。

外側は`DPV3` magic、展開byte数i32、圧縮byte数i32、Brotli bodyの12 byte header付きenvelope。作成時はquality5/window22で圧縮し、payload全体を従来の512KiB以下に保つ。展開後は8MiB以下、18〜768 files、各fileは1MiB以下、settingsは4096 bytes以下。宣言サイズに従って展開し、余分な圧縮byte・不足/過剰展開・重複file・未使用file・不正参照・製品hash/生成source/ABI/Reflection不一致を拒否する。

ProgramはCacheKey、TextureはContentSha256でclosure内の重複を除く。圧縮によってTexture/資源の論理容量制限やwire予算を緩めない。FTX2は既存1MiB asset予算を維持するため、Direct Texture2DAssetの最大1024×1024すべてをportable経路で保存できるとは限らない。

従来のsingle-output `engine-opaque-material-v1`、追加Bindingのない`engine-opaque-surface-v2`とその生成source、IR schema1〜4、DPV1/2の保存経路を維持する。新ABIでは生成localに予約prefixを使い、追加Uniform名と衝突させない。Surfaceの有無やBindingを加えない旧Materialのsource identityを一括で変更しない。GPU実行はCook製品を使い、動的C#コンパイルを要求しない。

DPV3の診断設定は従来通り同一render/output extentの16〜256。`CreateGpuPresentationRenderer()`は表示用の1920×1080へ展開し、診断容量制限と表示解像度を分ける。ColorPlanのHistory/Viewと併用できる宣言・復元口を保持するが、今回の併用実GPU結果は別途確認する。

## CLIによる発見

```powershell
pwsh eng/shader.ps1 capabilities
pwsh eng/pipeline.ps1 build --material artifacts/default-material/package.json --material-library material-library.json --output artifacts/my-bound-pipeline
pwsh eng/pipeline.ps1 inspect --payload artifacts/my-bound-pipeline/pipeline.dpv3 --material-program glow --node 3
pwsh eng/pipeline.ps1 verify --payload artifacts/my-bound-pipeline/pipeline.dpv3 --output artifacts/my-bound-pipeline-check
```

`build`に`--color-plan`、または`--post`を追加できる。両方の同時指定は拒否する。`verify`の`--gpu`は必要時の実描画診断であり、通常の`inspect`はGPUを起動しない。出力先は新規directoryを使う。

所有payloadの`inspect`はProgram単位のABI/schema/追加入力/Surface出力/Nodeを返す。通常は先頭16 Nodeと16 defaultsへ限定し、省略件数を返す。`--node`で局所化する。authoringフォルダが消えてもDPV3から発見できる。

保存済みのGPU capture reportとDPV3を結び付ける場合は、共通Passの単一SHAからProgramを推測せず、記録されたMaterial BindingのCacheKeyと実製品SHAを照合する。`forward-pass`は`DrawnForward`、`shadow-pass`は`DrawnShadow`がtrueのBindingだけを対象にする。Programがupload済みでも、そのPassのdrawがなければ`RENDER_MATERIAL_NOT_DRAWN`で拒否する。これは保存された報告に対する照合であり、新しいGPU実行や報告の真正性認証は行わない。

```powershell
pwsh eng/shader.ps1 frame --report <report.json> --capture <capture-name> --pass forward-pass --pipeline-payload artifacts/my-bound-pipeline/pipeline.dpv3 --material-program glow
```

## 確認範囲と後続

今回の受入で確認する項目は、schema4/5往復・旧source/ABI維持、名前順UBO・型・色空間・LOD拒否、異なるProgramの混在・数値更新時のGPU入力再利用、独立CPU sampling参照、DPV3 detached所有・圧縮破損/容量拒否、Console/SDKの候補失敗保持・完全復元、必要時Captureと通常共有Present、正常資源回収である。実施Runtime・結果・失敗runは進捗文書へ記録してから達成判断する。

Program8/Uniform16/Texture4は現在Profileの実装上限であり、将来の描画設計上限ではない。Tangent Normal、一般Buffer/Image/任意Compute、透明/Alpha clip、任意BSDF Closure、複数Light、GI/反射/体積Fog、Deferred/Clustered、他Backend/Target、長時間性能・安定60FPS・全旧回帰・正式保存点の完成は今回の契約に含めない。[長期設計](llm-rendering-development-architecture.md)と[UE機能対応表](ue-rendering-capability-roadmap.md)へ公開の構築能力を積み上げる。
