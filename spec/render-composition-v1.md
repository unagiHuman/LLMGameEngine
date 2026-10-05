# 公開描画APIの基礎 v1

2026-10-04。ユーザー依頼に基づく実装前の範囲・契約。長期目標は、LLMと人間がThree.jsのように描画全体をゲーム側C#から組み立てることである。C# Shader IRとGPU Pass Graphを分け、既存のSimulation/保存/性能予算を維持する。

## 今回の縦の実装範囲

1. 名前付きMesh/Texture/opaque Material/Camera/Directional Light/Instance/UIから、所有したScene Frameを構築し、既存ForwardRendererへ渡す。
2. Sceneの線形HDRから、色空間を持つ出力ハンドルで色PassのDAGを構築する。既存Bloom/Tone/FXAAと、Cook済み独自Shaderを分岐・合成する。Shaderは現在pixelのcolor、任意の第二color、同frameのdevice depth（0..1、線形距離ではない）、uv、名前付きfloat/vector Uniformを宣言する。
3. 公開Planを実Vulkan descriptor/dispatch/RenderGraph barrier/timing/provenanceへ接続する。通常のゲーム側制作で固定Pass列を編集しない。出力はsRGB色、既存Scale/UI/GPU出力へ接続する。
4. CLIでShaderのCook/Node Inspect、保存したFrameからPass/Packageの出所を調べる。Sceneの公開コピー出力、Plan/RuntimeのInspectは所有したコピーを返す。

既存Post ABI `engine-post-64-v1` とDPV1を変更しない。新色Shaderは別ABI `engine-color-64-v1` とし、旧Tone専用口に入れた場合は拒否する。新Planは直接APIの境界で、DPV1による任意Planの保存・Consoleでの編集/別Runner復元は後続。Scene APIは現Forward Profile（opaque、一つのDirectional Light、単view）への制作入口であり、一般Light/Scene State Schemaの完成ではない。

## 制限と拡張点

- 16個までの色Pass、RGBA32 float4、Render extent共通、単Queue/同期Fence。一般Buffer/Texture binding、任意extent、subresource、History/async computeは後続。最終Scaleだけが既存Output extentを使う。
- ハンドルはBuilder所有、producerは追加済み、IDは一意。色空間不一致、未定義/外部ハンドル、欠けた/余分なUniform、非有限値、未対応Stage/ABIを拒否する。明示した全Passを実行し、勝手に削除しない。
- Uniformはfloat/float2/float3/float4。IRの64 parameter上限を維持。入力/Uniform/outputの意味はIRで検証する。近傍sample/任意Textureノード/loop/一般Computeは今回未実装。
- Packageは既存の固定Compiler/Reflection/Source/IR/Binary hashを検証して所有する。Plan、Uniform、Sceneの返却配列を変更しても実行中の入力は変わらない。
- 候補更新は既存Revision Sessionを通し、全独自Passの出力が有限か要求時readbackで確認してから交換する。通常表示にこの診断readbackを追加しない。

## 今回の主要確認

CPUはScene参照解決/所有コピー/未定義ID、Planの色空間/所有ハンドル/Uniform/上限、CLI Cook/Inspectを確認する。Windows CoreCLR/NativeAOTで公開APIだけのScene＋色の分岐/合成＋Depthを実GPU実行し、取得したHDR/Depthから独立CPU式で出力を比較する（既存abs 0.003、byte差2）。Graphの実行Barriersと出所、候補失敗保持、正常Disposeのlive/allocation 0を確認する。既存Default Pipelineの主要経路も確認する。全旧回帰/Clone/CI/他Target/長時間60FPSの追加認証はこの範囲に含めない。

## 実装されたAPIの使い方

実装・確認結果は[進捗](../plans/render-composition-progress.md)。以下のAPIは実装済み。`binding`はゲーム側の検証済みState/Build identity、`paths`/`effects`は既存の固定Shader pathsとする。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using System.Numerics;

var scene = new RenderSceneBuilder()
    .AddMesh(ForwardGeometry.Quad("quad"))
    .AddOpaqueMaterial("paint", new Vector4(.8f, .4f, .2f, 1))
    .AddCamera("main", ForwardCamera.Patch)
    .AddDirectionalLight("sun", RenderDirectionalLight.FromCamera(ForwardCamera.Patch))
    .AddInstance("object", "quad", "paint", Matrix4x4.Identity, objectId: 1);
var input = scene.BuildFrame(binding, "main", "sun").ToForwardFrameInput();

var tint = PostShaderPackage.Load("tint/package.json"); // engine-color-64-v1
var mix = PostShaderPackage.Load("mix/package.json");
var graph = new ColorPipelineBuilder();
var warm = graph.Shader("warm", graph.SceneColor, tint,
    new Dictionary<string, float[]> { ["tint"] = [1.2f, .8f, .6f, 1] });
var cool = graph.Shader("cool", graph.SceneColor, tint,
    new Dictionary<string, float[]> { ["tint"] = [.5f, .9f, 1.4f, 1] });
var merged = graph.Shader("merge", warm, mix,
    new Dictionary<string, float[]> { ["weight"] = [.25f] }, auxiliary: cool);
var plan = graph.Build(graph.Fxaa("aa", graph.ToneMap("encode", merged)));

using var renderer = new ForwardRenderer(paths, new RenderPipelineSettings(128, 128, 256, 256),
    effects with { ColorPipeline = plan });
var capture = renderer.CapturePipeline(input);
// Inspect returns the stable execution Pass IDs; this example's runtime ID is user-warm.
renderer.SetColorUniforms("user-warm", new Dictionary<string, float[]> { ["tint"] = [.7f, 1, 1.2f, 1] });
var current = renderer.InspectColorPipeline();
File.WriteAllText("color-plan.json", ColorPipelineJson.Write(plan));
```

`SetColorUniforms`は所有threadで、前のGPU完了を待ってUniform dataだけを更新する。Package/Cook/Graph/native Pipelineを作り直さない。不正更新では既存の値を保持する。`InspectColorPipeline`は現在のUniformを返す。`ColorPipelineJson.Write(plan)`はPlanの**初期値**を書き出すので、実行中の変更を含むSnapshotではない。

Buildは宣言した全Passを残す。最終出力へ未接続のPassも実行し、候補Sessionで有限性を確認する。ID `scene`は入力参照の予約名。各ShaderのUniform名/型/成分数はIRが正本で、余分な値や暗黙のdefaultを使わない。Planを指定した場合、Passの有無はPlanで決まり、SettingsのBloom/Fxaa flagは既定Pipelineを選ぶ場合だけ使う。各builtinの数値設定と最終extentはSettingsを使う。

Scene Builder/Frameは制作側の所有Snapshotであり、毎Tickのzero allocation APIではない。既存のprepared preview/asset cache経路を置き換えない。Mesh/Material/Textureの現在のProfile制限、固定State SDK、単view・一つのLightを維持する。

## CLIと制作Manifest

```powershell
pwsh -File eng/engine.ps1 shader color build --preset tint --output artifacts/my-tint
pwsh -File eng/engine.ps1 shader color build --preset mix --output artifacts/my-mix
pwsh -File eng/engine.ps1 shader color build --preset fog --output artifacts/my-depth-color
pwsh -File eng/engine.ps1 shader color build --graph <program.ir.json> --output <new-directory>
pwsh -File eng/engine.ps1 shader color inspect --package <package.json> --node <id>
pwsh -File eng/engine.ps1 render capture --color-plan <color-plan.json> --output <new-directory>
pwsh -File eng/engine.ps1 render show --color-plan <color-plan.json> --output <new-directory>
pwsh -File eng/engine.ps1 render inspect --report <report.json> --pass user-merge --package <mix/package.json>
```

`fog`は現在画素のdevice depth（0..1）を使った色合成の小例。線形距離Fog、散乱/Volume Fogの完成ではない。現在pixelの`color`/`auxColor`/`depth`/`uv`と、自由な名前のnumeric UniformをC#またはIRで記述できる。近傍/任意Texture sampleはまだ追加できない。

JSONは`schemaVersion:1`、`passes`、`output`を持ち、各Passは`id`/`kind`/`input`を宣言する。kindは`shader`/`bloom`/`tone`/`fxaa`。shaderだけが`package`/`uniforms`/必要時`auxiliary`を持つ。input/outputは追加済みPassの宣言IDか入力`scene`。package pathはManifest所在から解決する。未知・重複field、未定義参照、未対応ABIは拒否する。実際に実行・往復確認した例は検証runの`color-plan.json`。

制作ManifestはPackageへの参照であり、DPV1の所有保存物ではない。JSONをLoadしたPlanとPackageはその時点のbyteを所有するため、その後のファイル改変は既存Rendererへ反映しない。現在は直接APIとrender CLIで使い、`project open --pipeline`へ新Planを保存して復元できるとはしない。
