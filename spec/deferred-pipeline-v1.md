# 公開Deferred Pipeline・制作Job・所有保存 v1

2026-10-05。DF3／DF4の初回契約。Windows Vulkan、単一View、不透明rigid、既定identity Vertex、sample1の[公開G-buffer](deferred-gbuffer-v1.md)と[作者のCompute照明](deferred-lighting-v1.md)を、公開Color Pass／既存Post／UI／GPU Presentへ接続する。結果と検証状況は[専用進捗](../plans/deferred-pipeline-progress.md)に記録する。

## ゲーム側C#の制作例

`basePaths`、`settings`、`effects`は既存の描画起動設定、`sceneFrame`はScene ID `world`／Camera ID `view`の公開`RenderSceneFrame`とする。開発時だけ`ShaderDevelopmentCooker`を用意する。Shipping／別PID復元は保存済み製品を使い、Compilerを必要としない。

```csharp
var job = new RenderAuthoringJob(cooker);
using var session = job.CreateSession(basePaths, settings, effects);

var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
lighting.SetLighting(new RenderLighting([
    RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 2f)
]));
var lightGain = lighting.Uniform("lightGain", 1f);
var radiance = MaterialLighting.Direct(lighting.Graph, lighting.Surface);
var authoredLight = lighting.BuildRadiance("myLighting",
    lighting.Graph.Scale(radiance, lightGain.Expression));

var post = new RenderShaderBuilder();
var postGain = post.Uniform("postGain", .8f);
var grade = post.Build("myGrade", post.Graph.Scale(
    post.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
    postGain.Expression));

var applied = job.TryApply(session, session.Revision, sceneFrame, "world",
    settings, effects, c => {
        var source = c.Deferred("geometry", "world", "view", authoredLight,
            memoryBudget: 256L * 1024 * 1024);
        return c.Color("grade", source.Color, grade);
    }, RenderTargetProfile.WindowsDeferred);
if (!applied.Applied) throw new InvalidOperationException(applied.Diagnostics[0].Code);

session.Draw(sceneFrame.ToForwardFrameInput()); // 通常画像readbackなし
job.SetDeferredLighting(session, session.Revision,
    authoredLight.WithParameter(lightGain, .5f));
job.SetParameters(session, session.Revision, "grade",
    grade.WithParameter(postGain, .6f));
session.Draw(sceneFrame.ToForwardFrameInput());

var geometry = session.InspectDeferredGeometry();
var hdr = session.InspectDeferredLighting();
var region = session.ReadDeferredLighting(20, 20, 3, 2); // 保持HDRの必要時ROI
byte[] owned = job.SaveCurrent(session);
using var restored = DevelopmentPipelinePackage.Load(owned).CreateRenderer();
var captured = restored.CaptureComposition(sceneFrame, "world");
```

Jobは既定Material Surfaceと登録済みMaterial Programを同じlayoutで`CookGBuffer`し、lightingを`CookGBufferLighting`して`RenderDeferredPipelineDefinition`へまとめる。Sessionの既定Material Fragmentをそのまま照合に使う。Material Programは`c.Material(...)`で`c.Deferred(...)`より先に登録し、後から追加する要求は`DEFERRED_MATERIAL_REGISTRATION_ORDER`で拒否する。LightingRadianceを持つ旧Materialの照明を暗黙に削除・移設せず、対応するlighting-free Surfaceと独立照明式を作者が明示する。

Directional Shadowは同じComposerの`c.DirectionalShadow(...)`で宣言し、lighting builderの`Shadow(...)`へそのhandleを渡す。Lighting専用mapはDefinition.Bindingが所有し、旧Forward Material Libraryへ重複登録しない。現在のLightと対応するID／方向／CastShadow、Scene、projection、ownerを検査する。Visibility-only式はLight UBOなしでも使える。

## 公開Graphと版

詳細制御には`RenderTargetCompositionBuilder.Deferred(id, sceneId, viewId, definition)`を使う。戻り値`RenderDeferredOutputs.Color`はLinear HDRの公開rootであり、作者がColor／数値Compute／Copy／Color History・数値Historyを組み立てられる。同じ定義のJobとGraphは同じ実行・保存契約へ接続する。

`RenderDeferredPipelineDefinition`は既定／名前付きGeometry製品、Lighting製品、現在Binding、同一layout、Scene／View、MemoryBudgetを保持する。geometryは1個であり、ForwardとDeferredの同時宣言は拒否する。`WindowsDeferred`は`deferred-surface-v1`を明示選択し、既定ではBloom／Tone／FXAAを追加する。作者は同implementationのProfile／Requirementで許す効果を明示できる。Forward-only Profileや他Targetへの要求をForwardへ代替しない。公開GraphのRecompileはprofile所有の末尾だけを再生成し、独自Pass／Resource／Historyを残す。owned packageの`RecompileTarget`は初回Deferredを具体拒否する。

ColorPlan schema10の`deferred`とComposition declaration v3が新契約。旧ColorPlan1〜9、Forward declaration v1／2、既存ABI・保存読込を維持する。`Composition.GeometryKind`／`GeometryId`、selection、layout／field、製品hash、Pass／Resourceのlowered IDをInspectできる。LightingのUniform／Light値はstatic identityへ含めず、値変更で不要なCook／native再作成をしない。Cube／Shadow等のstatic資源変更は新候補を要求する。

2026-10-05の継続で`RenderDeferredOutputs.Depth / Normal / Roughness / Motion`を公開した。`IRenderScreenOutputs`はForward／Deferred共通の同frame読者契約であり、Geometry方式の選択はCompositionに残す。Depthとexact ObjectIdは選択したG-buffer画像を参照し、Normal／Roughnessは作者packingをdecodeした同frameのcanonical guideから読む。旧Forward attachmentへ代替しない。Neuralは引き続き具体拒否する。後続の[Console統合](development-deferred-pipeline-v1.md)により、同一保存extent16〜256の完全診断Captureは実G-buffer Depth／exact IDと最終Colorへ接続した。

## 同frame guideと画面効果の制作

Depthはdevice値[0,1]／背景1、Normalは正規化World Normal、Roughnessは作者値[0,1]／背景0。Samplingは既存のNearest／Clamp／LOD0を保つ。任意UVでは同じUVでDepth validityを検査し、Nearest texel中心でView位置を復元する。Motion／Surface Identityは同じDepth・uint ObjectId・現在Camera／世代付きrigid poseと、前の成功完了frameを使う。ROI／Inspect、Historyの保持表示はframeを進めない。

JobのDeferred宣言は`RenderDeferredGuidesAuthoring.Definition(layout)`を自動Cookし、owned `Guides`製品を保持する。低水準GraphでSurface読者を追加する場合は同recipeを`CookGBufferLighting`してDefinitionの末尾`guides`引数へ渡す。GuideはFloat4／None `(worldNormal.xyz, authoredRoughness)`で、背景0・非有限拒否。作者のLinearColor照明とは別の契約であり、Lighting製品は従来通り非負RGB／alpha1を要求する。DefinitionのGuideは標準recipeのIR一致・同layout・空Bindingを検査し、照明値やCube／Light／Shadowを混ぜない。

既存のAO／SSR／Hi-Z／空間filter／Temporal helperは、方式を変更する専用Shader文字列なしでDeferred guideへ接続できる。

```csharp
// authoredLightは上記と同じ独立照明定義。
var profile = new RenderTargetProfile("deferred-screen", 1, "windows",
    ["deferred-surface-v1"]); // 作者がBloom／FXAAの省略を明示
var applied = job.TryApply(session, session.Revision, sceneFrame, "world",
    settings, effects, c => {
        var source = c.Deferred("geometry", "world", "view", authoredLight,
            memoryBudget: 256L * 1024 * 1024);
        var screen = ScreenSpaceEffectsAuthoring.Build(c, source, "screen",
            new ScreenSpaceEffectsOptions(256L * 1024 * 1024) {
                HierarchyLevels = 1, Temporal = true
            });
        // screen.Sourceは実Deferred source。中間producerとtyped Parameterも公開。
        return screen.Output;
    }, profile);
```

`ScreenSpaceEffectsComposition.Source`は共通読者契約で実producerを保持する。旧`Scene`はForward専用の互換getterで、Deferredに使用すると`SCREEN_EFFECTS_SOURCE_DEFERRED`。Guide／exact Identity／Motionだけを読む独自Color／数値Computeも公開handleから作れる。効果の設定・照明・反射元が急変した時のHistory Resetは作者が明示する。GPU画像Historyの保存や一般deformer Motionを追加する契約ではない。

公開Composition／実GraphにはG-bufferの`depth`／`objectId` alias、`gbuffer-lighting-<GuidesProducerId>-compute`、`deferred-guide-buffer`、`deferred-guide-copy`→`surface-data`を記録する。Guidesを持たない旧DPV5はColor／Depth／Motion読者に使えるが、Normal／Roughness読者は`DEFERRED_GUIDE_PACKAGE_REQUIRED`で拒否する。存在するGuideが別式／別layoutなら`DEFERRED_GUIDE_PROGRAM`。

## GPU実行・容量・診断

Surface raster→作者lighting→Postの3回の直列submission、Normal／Roughness読者がある場合はtyped guide producerを加えた4回の直列submissionで実行する。lightingのHDR Bufferを`extracted`へaliasし、画像readback、CPU転送、HDRの別allocation／GPU copyを通常表示へ追加しない。Guideだけは16bytes／pixelのGPU BufferをPost先頭でcanonical RGBA32F画像へGPU copyする。旧Forward Color／legacy Shadow／HDR extractは新Deferredの実行Graphに含めない。作者Post後に既存Bloom／Tone／FXAA／UI／出力合成を行い、Emission・Exposureを重複加算しない。

通常CaptureのGPU timestampとExecutedBarrier記録はPost部分を対象とし、Guide image copyを含むがGuide Computeは含まない。後続の[全段階計測・容量改善](deferred-performance-and-memory-v1.md)で、opt-inの共有表示profilingへGeometry／optional Shadow／Lighting／GuideのQueryを追加した。Source＋Postのcompletion区間合計とGeometry start→Post endの全spanを分け、実Pass／SourceDrawRevision／完了Submissionとraw Queryへ辿れる。Postだけの時間を全Deferred GPU時間と解釈しない。実測・容量削減の範囲は[進捗](../plans/deferred-performance-and-memory-progress.md)を参照する。3／4submissionの短縮、実bandwidth・長期安定60FPSは別工程で判断する。

MemoryBudgetは既定64MiB、上限256MiB。G-buffer＋HDR＋専用View／Uniform／Light／Cube／Shadowの論理量を合算する。Surface読者がある場合はGuide Buffer＋canonical画像の32bytes／pixelとGuide View176＋Uniform320bytesを加える。`LogicalBytes(..., includeSurfaceGuides: true)`でその量を取得できる。Post／数値Buffer／Historyの既存予算とは別であり、native allocationと診断stagingはInspectで区別する。標準3plane＋uint ID＋D32はG-bufferだけで56 bytes／pixel、HDR込み72bytes、Guide込み104bytes／pixelのため、1080pは既定64MiBを超える。作者が十分な予算を明示し、実Device形式／総attachment数／extentと作成時容量を再検査する。Pass／Resource予算を超える組合せを暗黙に削除せず、作成時に拒否する。

`InspectDeferredGeometry`／`InspectDeferredLighting`とComposition Inspectから実resource・製品・revisionを辿れる。公開Shadow Passは`gbuffer-lighting-{id}-shadow-producer`、mapは`gbuffer-lighting-{id}-shadow`、lightingは`gbuffer-lighting-{id}-compute`へ対応する。`ReadDeferredGBuffer`／`ReadDeferredLighting`は必要時ROIだけをcopyし、再Draw・producer revision・History更新を行わない。非有限GPU候補は原因の実lighting Passと`resource:extracted`を示し、候補を破棄して旧Renderer／Revision／warm Historyを保持する。

Consoleの完全frame DTOは旧Color／Depth／ObjectId／Shadow planeを保持する。Deferred診断のDepth／IDは同frame G-buffer画像であり、legacy Shadow planeはProfile512／128角へhost生成したclear1。旧Shadow producerを追加実行せず、独立照明のShadow mapへ暗黙代替しない。History／Motion付き保持frameのPreview→fullはcopy-onlyで非advanceとする。必要時の診断copy submissionを通常3／4submissionのGPU-only Drawと分け、詳細と確認範囲は[統合契約](development-deferred-pipeline-v1.md)と[進捗](../plans/development-deferred-pipeline-progress.md)を参照する。

## 所有保存・発見方法・残る境界

`SaveCurrent`は受理済みの現在Material／Post／Lighting値と、Geometry／lighting／optional Guides／fixed UI・effects製品、layout、Light／Cube／Shadow、ColorPlan／History宣言を閉じたDPV5へ保存する。Guide製品を持つ宣言にはoptional `guides`参照を保存し、旧GuideなしDPV5の読込を保つ。旧payloadのColor／Depth／Motion制作と、新Surface guide読者の必要製品を区別する。物理encoding DPV5とlogical PayloadVersion4を区別し、保存512KiB／展開8MiB／各file1MiB、最大768file／UTF-8名96bytesの上限を維持する。IR／Source再生成／Reflection／製品hash／参照集合を検査し、Renderer作成時にMaterial input ABIとIRを照合する。保存Settingsは既存16〜256の契約で、GPU表示用Rendererは1920×1080へ再解決する。任意Resizeの対応を意味しない。GPU pixels、native handle、Scene／Camera／Simulation Snapshotは含めない。別PIDではSceneを別途渡して再描画し、Historyは宣言初期値からcoldで再蓄積する。

```powershell
eng/engine.ps1 render pipeline inspect-deferred --payload <pipeline.dpv>
eng/shader.ps1 gbuffer inspect --package <geometry/package.json>
eng/shader.ps1 gbuffer-lighting inspect --package <lighting/package.json>
eng/verify-deferred-pipeline.ps1 -OutputDirectory <new> -ShaderDirectory <fixed-shaders>
eng/verify-development-deferred-pipeline.ps1 -OutputDirectory <new> -Pipeline <pipeline.dpv> -ShaderDirectory <fixed-shaders> -DevelopmentShaderDirectory <fixed-development-shaders> -Runtime Both -SdkV2
```

owned inspectはbounded JSONで製品／layout／現在Binding／Pass／History／制限を返し、Compiler・作者path参照・GPUを起動しない。Shader inspectの詳細は各G-buffer／lighting契約を参照する。実Presentは`DevelopmentPipelinePackage.CreateGpuPresentationRenderer()`と既存共有出力consumerの限定入口へ接続する。保存内容のInspect成功だけで実Presentを認証しない。

後続の[Console／SDK統合](../plans/development-deferred-pipeline-progress.md)で、owned候補交換・完全Snapshot／Capture・consumer Resize・Asset Reload／同一codeのRunner再起動と共有再接続を確認した。固定producer1080pと任意render extentのResize、同一codeの再接続と変更code／実C# Method差し替えを区別する。Guide接続とその実GPU／所有保存、Console主要経路の確認を、性能・全Deferred GPU時間・長期60FPSの測定へ読み替えない。任意Image／Raster state／format、compact packing、Clustered／Hybrid／透明／MSAA／複数View・XR／deformer、他Target、LLM制作pilot／DF5／正式保存点は本契約では完了扱いしない。
