# 型付きShader・LLM描画開発基盤の進捗

後続の「1〜8まで出来るところまで」によるVertex/Fragment・通常Material・Texture/mip・Console v2の追加は[描画拡張の進捗](rendering-expansion-progress.md)を参照する。本書は先のCompute/Post追加runの範囲を保持する。

2026-10-03。ユーザーの「設計書を参考に、対応できるところまで実装」により、[長期設計](../spec/llm-rendering-development-architecture.md)の最初のShader制作・診断・候補交換を実装した。[今回の事前範囲](../spec/shader-authoring-v1.md)を参照する。UE相当の全機能完成とは区別する。

## 使える機能

|領域|実装と範囲|
|---|---|
|C# Shader DSL|`ShaderGraphBuilder` / `ShaderExpr<T>`。float/float2/3/4/bool、式合成、比較/選択、Pure Native関数。C#はIRを構築する|
|型・意味検査|型、別Builder混在、Linear/sRGB境界、World/Viewの意味混在、Stage/Capability、非有限定数、Input/Uniform/NativeのSignatureを検査|
|IR Asset|Schema 1のJSON保存/復元、4096 Node・64 Parameter・32 Native function等の上限、未知/重複field・不正依存を拒否。Source位置は意味hashから分離|
|生成・診断|決定的なIR/Slang/hash、Source Map、構造化diagnostics、CPU interpreter。Native式のCPU実行は明示未対応|
|Cook済みPackage|固定Slang 2026.19、SPIR-V 1.3、Compute Entry/8×8×1、64byte push/descriptor Reflection、IR/Source/Binary/Reflection/Compiler hashを検査|
|実Vulkan接続|既存tone-color-passをCook済みShaderへopt-in差し替え。Tone/Warm/Monochrome、または編集したIR Assetを使える。Bloom/FXAA/FSRCNN/UIのGraphを維持|
|候補交換|`PipelineDevelopmentSession`。期待Revision→候補Renderer作成→Capture/有限値確認→交換→旧資源回収。失敗/競合時は旧版を維持|
|LLM用Inspect|Shader Nodeと直接依存を局所取得。FrameのPassからResource/Producer/Barrier/時間/Shader/IRへ追跡し、別Shaderとの結合を拒否|

新Pipelineに画像資源を増やさず、生成・Cook・Reflectionは毎Frameの外で行う。任意選択のPostでCompute Pipelineを1個追加する。開発Sessionの候補確認では一時的に新旧Rendererを保持し、候補境界だけでtone tensorの有限値を取得する。通常Captureにその追加readbackは入れない。

Packageは読み込み時の検査済みBinaryとIRをprivateに保持し、後からファイルが変更されても実行対象を差し替えない。公開IR/Parameter/Manifest配列は内部を変更できない。Compilerの実ファイルは固定archiveの内容と照合する。Packageは開発者のCook済みShaderを扱うもので、敵対的なGPUコードのSandboxや発行者の署名証明ではない。

## CLI

```powershell
# 対応範囲・未実装/未確認をJSONで取得
pwsh -File eng/engine.ps1 render capabilities

# C# presetのIR/生成Source/Source Mapを保存、またはNodeを局所Inspect
pwsh -File eng/engine.ps1 shader inspect --preset tone --output artifacts/my-shader-inspect
pwsh -File eng/engine.ps1 shader inspect --preset tone --node 17

# 固定CompilerでCook。各outputは新しいフォルダにする
pwsh -File eng/engine.ps1 shader build --preset warm --output artifacts/my-warm-shader

# 保存したIRを編集し、新たにCookできる
pwsh -File eng/engine.ps1 shader build --graph artifacts/my-shader-inspect/program.ir.json --output artifacts/my-authored-shader

# 実GPU capture。可視比較は render show --post ... --output ...
pwsh -File eng/engine.ps1 render capture --post artifacts/my-warm-shader/package.json --output artifacts/my-warm-frame

# Frameの実行PassとShaderの出所を結ぶ。画像全体を返信へ載せない
pwsh -File eng/engine.ps1 render inspect --report artifacts/my-warm-frame/report.json --pass tone-color-pass --package artifacts/my-warm-shader/package.json
pwsh -File eng/engine.ps1 shader inspect --package artifacts/my-warm-shader/package.json --node 20

# 日常の主要経路。-Gpuを省いた場合、実GPU未確認
pwsh -File eng/verify-shader-authoring.ps1 -OutputDirectory artifacts/my-authoring-check -Gpu -Neural
```

`shader inspect`の既定返信は先頭16 Node、`--node`はそのNodeと直接依存だけ。`--output`では完全なIR/Source/診断等を保存する。`render inspect`は保存済みreportの一つのcapture（既定は先頭、`--capture`で選択）とPassだけを扱い、返信は64KiBまで。Shader Packageを指定する場合は、実行PassのBinary hashが一致しなければ拒否する。

CLIのBuild/Restore情報はstderr、結果JSONはstdout。IRの`IrSha256`、生成関数の`CacheKey`、Cook済みPost Packageの`CacheKey`、実Binaryの`BinarySha256`を区別する。CacheKeyは識別を実装したもので、一般Shader/PSO永続Cacheの完成を意味しない。既存の固定Shader cacheには新Packageを紛れ込ませない。

## 公開APIの入口

実行できる構築例は[PostShaderAuthoring](../src/Engine.Rendering/PostShaderAuthoring.cs)。入力は線形float4 `color`、任意のfloat2 `uv`、Uniformは`exposure/contrast/saturation`。出力はsRGBのfloat4。Depth/Texture/任意Storageを読むShader ABIはこの版にはない。

```csharp
var graph = PostShaderAuthoring.Preset("tone");
var generated = PostShaderAuthoring.Generate(graph);
var source = PostShaderAuthoring.Wrap(graph, generated);
// sourceを固定CompilerでCookした後:
var package = PostShaderPackage.Load(packageJsonPath);
var effects = new RenderPipelineShaderPaths(effectsSpvPath, neuralSpvPath)
    { AuthoredPost = package };
using var session = new PipelineDevelopmentSession(forwardPaths, settings, effects);
var frame = session.Capture(input);
var result = session.TryApply(session.Revision, nextSettings, nextEffects, input);
```

`Wrap`は異なるIRのBuild結果や異なるBinding ABIを拒否する。Sessionは単一Thread所有。Uniform値はIRへ埋め込まれず、設定を変えてもShaderのIR/Source identityは変わらない。設定変更は現在、候補Renderer交換で行う。一般のundo/共同編集/idempotency transaction、Shaderの実行中Compile、旧Consoleの新Pipeline完全Snapshot統合は後続。

## 主要経路の結果

初期CPU/実GPU確認は[initial-cpu-v1](../artifacts/shader-authoring/initial-cpu-v1/report.json)、[initial-gpu-v1](../artifacts/shader-authoring/initial-gpu-v1/report.json)に保持。初期GPUは104検査。独立レビューでCompiler hashの固定照合、IRとBuild結果の一致、巨大entry名の早期拒否、未使用Native宣言のSource Mapを修正した。

[main-v1](../artifacts/shader-authoring/main-v1/report.json)はWindows x64 CoreCLR/NativeAOT各176検査、実RTX 4070 Laptop GPU、各13 Rendererのlive0/allocation0を確認。固定Compiler Cook/局所Inspect、CPU独立Tone参照、GPU float abs0.003/channel2、非正方形・Bloom/FXAA/実FSRCNN併用、Package破損・Compiler/Reflection拒否、候補失敗保持・交換・従来fallbackを含む。両RuntimeのCook済みTone CacheKeyと主要画像hashは一致した。

保存Frame→Shader/IRのInspectとPackageのIR所有を含む最終の[main-v2](../artifacts/shader-authoring/main-v2/report.json)も、両Runtime各176検査・実GPUに成功し、各13 Rendererのlive0/allocation0を確認した。Node/Frameの局所Inspectと別Packageの拒否を両Runtimeで実行した。実Public CLIのWarm captureは[cli-warm-v1](../artifacts/shader-authoring/cli-warm-v1/report.json)。PowerShell wrapperの複数引数転送を局所確認で修正し、再度Inspect成功を確認した。

元の性能/品質予算は保持。単一固定quadの短い比較では、従来拡大がFSRCNNよりMSEで良いままで、Neuralは任意選択。今回の確認は安定60FPS/Present/長時間/全旧Console/SDK全ゲーム/Clone/CI/他Target/UE機能全体の受入ではない。

## 次の依存

この版でD1/R03/A03〜05/A15の入口を実GPUまで接続した。型付きVertex/Fragment、通常Texture/Material/Closure、一般Resource/Subresource/View/History、照明/GI/反射/Fog、GPU Present、他Backendは未実装として保持する。[能力対応表](../spec/ue-rendering-capability-roadmap.md)の残項目は削除しない。次はShaderのStage/Resource契約を通常Materialへ拡張し、新Pipelineと既存Console/Reloadの設定・extent・完全Captureを一致させる。
