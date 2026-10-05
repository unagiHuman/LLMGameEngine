# 標準C#描画制作APIの見直し・実装

2026-10-04、ユーザーの「設計に従って既存APIを見直しLLM用に修正」に対応。[再優先ロードマップ](llm-rendering-authoring-roadmap.md)のS0/S1/S2を限定実装した。[契約](../spec/rendering-authoring-workflow-v1.md)を参照。人間とLLMは同じ公開C# APIと診断を使う。

## APIの見直しと変更

|対象|見直した制作上の問題|実装した入口|
|---|---|---|
|Scene / Geometry / Material / Instance / Camera / Light|登録後の変更・削除・共有参照が扱いにくく、string IDだけではownerや登録世代を区別できない|型付きhandle、材質・Texture・Uniform・Transform・Camera・Lightの変更、Instanceの材質/Geometry差替え、参照検査付き削除、Revision付きatomic CPU編集|
|Shader / Parameter / Sampling|IRと現在値、名前付きResource接続を利用者が別々に配線する|`RenderShaderBuilder` → owned `RenderShaderDefinition`。`Uniform`のtyped handle、`WithParameter`、Texture/Color/Buffer/Depth/History接続、`MaterialSurface`とcustom Uniform。Uniform宣言の呼出元をIRへ記録|
|Cook / Package / Pass|IRファイル→CLI→Package load→辞書→Planを毎回組み立てる|`ShaderDevelopmentCooker`と`RenderAuthoringJob`。同じ公開Forward/Compute/Copy/Color Graph上でCook・Binding・owned Material Programを生成し、候補GPU検査・反映へ接続|
|値変更 / 保存|低水準Uniform辞書と現在値のExportを利用者が管理する|Sessionの`SetParameters`。IR/Kind/Resourceの一致を検査し、既存GPU Bindingへ値を書き込む。`SaveCurrent`は受入済みの現在値・Shader・UI/effects製品を所有保存|
|API探索 / 修正|利用可能な契約やStage/Target範囲が分散し、Scene/PassのエラーはCode中心|12契約のCLI Catalog、最小C#例、Capabilityと制約、共通修正用診断。Compilerの出所、Scene参照経路、失敗したGPU Pass/出力Resourceを返す|

既存のstring Scene API、`ShaderGraphBuilder`、低水準Package/Graph/Binding、旧Post ABIを保持する。新しい便利APIは既存公開契約を使い、Sample専用GPU分岐を追加していない。色・数値PassだけのAPIを描画全体の完成とは扱わない。

## 制作の基本形

`basePaths` / `effects` / `sceneFrame` / `settings`はプロジェクト設定とSceneの所有Frameから受け取る。以下と同じCompute→Copy→Color、Material Surface、保存を[コンパイルして実行する例](../src/Engine.Rendering.PipelineProbe/RenderAuthoringChecks.cs)に残した。

```csharp
// using System.Numerics; using Engine.Rendering; using Engine.Rendering.Vulkan;
var compute = new RenderShaderBuilder(RenderShaderKind.Compute);
var gain = compute.Uniform("gain", .8f);
var maskShader = compute.Build("mask",
    compute.Graph.Scale(compute.Graph.Constant(Vector4.One), gain.Expression));

var cooker = new ShaderDevelopmentCooker(engineRoot, newCookDirectory);
var job = new RenderAuthoringJob(cooker);
using var session = job.CreateSession(basePaths, settings, effects);
var applied = job.TryApply(session, session.Revision, sceneFrame, "main-scene",
    settings, effects, c =>
    {
        var geometry = c.Forward("geometry", "main-scene", "main-view");
        var mask = c.Resources.StorageBuffer("mask", new(13, 7));
        c.Compute("create", mask, maskShader);

        var color = new RenderShaderBuilder();
        var uv = color.Graph.Input<ShaderFloat2>("uv");
        var sceneColor = color.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var sampled = color.Graph.Sample(color.Buffer("mask", mask), uv,
            color.Graph.Constant(0f));
        return c.Color("display", geometry.Color,
            color.Build("display", color.Graph.Multiply(sceneColor, sampled)));
    }, RenderTargetProfile.WindowsLight);
if (!applied.Applied) { /* applied.Diagnosticsから原因を修正する */ }
else
{
    job.SetParameters(session, session.Revision, "create",
        maskShader.WithParameter(gain, .6f)); // IR/Cook/GPU資源の再生成なし
    byte[] acceptedPipeline = job.SaveCurrent(session); // 現在値を保存
}
```

Surface Materialは`MaterialSurface()`からBaseColor/Metallic/Roughness/Emission/WorldNormalを変更し、`BuildSurface`で宣言する。`definition.MaterialBinding("programId")`をSceneの材質へbindし、制作callbackで`c.Material("programId", definition)`を登録する。Material値はその定義の`WithParameter`からBindingを作り、Sceneへ差し替えられる。

Sceneは`CreateGeometry` / `CreateOpaqueMaterial` / `CreateInstance`等のhandleを使い、`TryEdit(expectedRevision, edits => ...)`内で複数値を変更する。成功時だけ一つのCPU Revisionへ公開し、失敗では部分変更を残さない。過去の`RenderSceneFrame`は独立して保持する。

SceneのCPU編集とRendererのGPU候補交換は別の境界。GPU失敗で旧Renderer/表示/Historyを維持するが、制作側Builderの宣言を自動巻戻しするAPIではない。`SaveCurrent`が保存するのは描画Pipelineであり、ゲームのSimulation/Scene保存は既存の完全Snapshot側で扱う。

## 探索と確認

```powershell
eng/shader.ps1 catalog
eng/shader.ps1 catalog --id scene.change
eng/shader.ps1 catalog --id shader.intent
eng/shader.ps1 catalog --id development.authoring-job
eng/shader.ps1 catalog --layer declaration
eng/shader.ps1 capabilities

eng/verify-rendering-authoring.ps1 -OutputDirectory artifacts/render-authoring/my-run -Gpu
# 既存のfixed Shader製品を使う場合は -ShaderDirectory <directory>
```

Catalogは明示登録した公開契約から生成する限定索引。任意の全C#メソッドをreflectionで列挙したものではない。Target事実は実装の`RenderTargetCatalog`から取得し、宣言Compile・Runtime実装・実機認証を分ける。

修正用診断はCode/Subject/Node/Source/Expected/Actual/Hint/ConnectionPath/Revision/Targetを持つ。分からないNodeやSourceはnull。GPUの非有限出力は問題のPassとResourceを示し、根本原因の演算ノードを推測しない。

## 主要経路の結果

証拠: [integration-v4集計](../artifacts/render-authoring/integration-v4/report.json)、[CoreCLR](../artifacts/render-authoring/integration-v4/run-CoreCLR/report.json)、[NativeAOT](../artifacts/render-authoring/integration-v4/run-NativeAOT/report.json)。

- Windows x64のCoreCLR / NativeAOTで各128検査。Sceneの共有材質・値/Texture・削除/owner/世代・atomic編集・失敗保持、従来Scene経路、Catalog、型付き値とSource、Cookと実GPUを確認。
- 両RuntimeでComputeの全f32値を独立定数oracleへ比較し、Copy全成分同値、便利制作APIと低水準GraphのGPU画像一致を確認。40×26色と独立13×7数値Bufferを使用。
- 値変更後はCook増加0・native Created増加0。stale Revision、同IDの別owner Resource、Compiler失敗、実GPUの非有限候補を拒否。失敗候補の旧画面とwarm History pixels/frame数を保持。
- 固定UI/effects製品とCook出力のフォルダを独立した検査run内で移動し、現在値のDPV3保存・所有復元と別PIDでの画像一致を確認。保存/Runtime復元はCompilerを起動しない。
- 各Runtimeで7 Renderer（受入・拒否候補を含む）がlive0/allocation0。別PID復元Rendererもlive0/allocation0で終了。通常`Draw`は画像を返さない既存GPU-only経路を使用。
- 両RuntimeのCLI Catalog、旧Post/Surface Materialのshared CookとInspectは成功し、IR SHA/CacheKeyが一致。CompilerエラーのSource/Pass診断も確認。

`try-core1`の検査用Program ID誤り、`try-core2`の抽出CookにおけるMaterial Reflectionのファイル名不一致を修正し、失敗runを保持した。初期のCompileではsourcegen Context参照、Texture enum、nullable/共通helperの不整合を修正した。`try-core3`、`integration-v1/v2/v3`は修正過程の成功runとして保持し、最新結果と混同しない。

## 制限と次の優先

開発CookはWindows固定Slangによる同期・one-owner操作。Cacheは32製品/64MiB、成功したowned製品だけを保持し、hitでも再検査する。値・実資源・extentはABI不変ならCook依存へ含めない。Shipping/所有Runtime復元にCookerやLLMを導入していない。

`SetParameters`は有限値・型・component数と同一IR/Resourceの検査であり、任意式のGPU出力を再評価する操作ではない。除算等の実行時領域を変える編集は`TryApply`で候補GPU検査を通す。legacy Postの値は`RenderPipelineSettings`由来のためtyped Builderで拒否し、従来`ShaderProgram`のCookは維持する。

一般Material closure、Boolのtyped Parameter、任意RW Image/layout/dispatch/Queue、複数Geometry/View、C# watcher/自動Compile、永続Cache、Undo/Redo、Consoleの制作Job UI、他Target Runtimeは後続。Frontendの新便利APIは現行Graphに合わせVulkan assemblyに置き、他Backend用の共通宣言層への移設はTarget拡張で検討する。今回Console/SDK/1080p Present/60FPSを再認証していない。

S0の制作baselineとLLM pilotの実測は未完了。API実装検査からLLM成功率を推定しない。次は小さな同一制作課題で修正回数/操作数/時間を測り、S2の残務を必要分だけ補いながら、S3のNormal/Roughness等の公開画面データへ進む。高度な材質・一般Light/IBLは必要なResourceだけを先行させる。
