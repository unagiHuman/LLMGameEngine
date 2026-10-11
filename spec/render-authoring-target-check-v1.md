# 共通制作APIとTarget事前チェック v1

ゲームのC#は `Engine.Rendering` の `RenderAuthoringBuilder` で未Cookの制作意図を作る。Windows開発ではVulkan adapterが既存のCook／ColorPipelineへ接続する。CoreCLR／Vulkanの既定、既存callback API、保存schema、GPU予算は維持する。

## 制作と実行の境界

|層|入力・責務|依存|
|---|---|---|
|ゲームの制作|ShaderProgram、Uniform、Pass、色／Depthの参照|Engine.Rendering|
|共通Plan|型・所有者・接続検証、未Cook JSON、Target要求|Engine.Rendering|
|Targetチェック|変換経路と実行実装の静的照合、診断JSON|Engine.Rendering|
|Windows adapter|事前チェック → 既存ShaderDevelopmentCooker → ColorPipelinePlan|Engine.Rendering.Vulkan|
|実行・適用|既存ForwardRenderer／PipelineDevelopmentSessionの所有・Revision・候補交換|Engine.Rendering.Vulkan|

初回の共通PlanはHDR ForwardのSceneColor、Compute Color Shader、色Buffer／Depthのsample、Uniform、Bloom／ToneMap／Fxaaに対応する。Scene／Material／Lightの既存共通C#型を使い、ForwardFrameInputはWindows hostが渡す。Deferred、数値Compute、Geometry、History、Material Fieldの制作宣言の移動は後続で、現在のVulkan APIを継続利用できる。

`RenderAuthoringPlan` はSPIR-V、WGSL、Vulkan handleやCook済みpackageを保持しない。独立schema1のCanonicalJsonには元のShader IRと値を含め、SHA256は制作内容の識別に使う。既存ColorPipelineJson／DPVのschemaへ変更を加えない。Inspectorは所有copyを返す。共通Planは16Pass、64明示Feature、JSON8MiB以内で、既存Vulkan側の上限を変更しない。

## 人とAIの入口

Source checkoutを作業ディレクトリにし、PowerShell7で実行する。

```powershell
pwsh -File eng/engine.ps1 render targets
pwsh -File eng/engine.ps1 render example --output artifacts/my-render-plan.json
pwsh -File eng/engine.ps1 render check --plan artifacts/my-render-plan.json --target windows
pwsh -File eng/engine.ps1 render check --plan artifacts/my-render-plan.json --target webgpu
```

`example` は新規fileだけを作成する。通常はゲームが `RenderAuthoringPlanJson.Write(plan)` で出力したJSONをcheckへ渡す。既存VulkanのColorPipelineJsonやDPVはこのCLIの入力ではない。CLIは `Engine.Rendering` だけを参照し、Vulkan、Slang、GPU、ゲームのBuild／NativeAOT publishを起動しない。CLI自身は必要時にBuildされ、次回は同じ製品を再利用する。

固定.NETをcheckoutまたは祖先 `.tools/dotnet/` から探し、未指定のNuGet cacheは同じ工具側を使う。別worktreeから共通工具を使う場合も環境変数の設定は不要。明示 `NUGET_PACKAGES` は優先する。CLI製品のcacheは実行先checkoutに保存する。

exit codeは実行要求が静的に通る場合0、未対応の場合2、入力不正の場合1。報告は `CompilerImplemented`、`ShaderCompileCompatible`、`RuntimeImplemented`、`CanExecute` を分離する。`CanExecute=true` は登録済み実装の静的適合であり、コンパイラー実行、実機、全時刻の有限性、性能の証明ではない。

|Target|シェーダー経路|現在の実行範囲|
|---|---|---|
|windows／steam-windows／steam|SPIR-V|既存Windows Vulkan。Steam名はWindowsのaliasで、Steamworks連携を認証しない|
|webgpu|WGSL|既存Gravity Gate専用 `gravity-gate-webgpu-v1` profile。任意の共通Plan executorは未実施|
|linux／android／quest3|SPIR-V経路|host／surface／lifecycle adapter未実施|
|ios／macos|未実施|Metal compiler／host未実施|
|switch2|platform SDKが必要|compiler／host未実施|

単にWebGPU向けにShaderを変換できることをBrowserで描画できることへ読み替えない。共通PlanからWebGPUを指定すると任意Plan executor未実施と未対応Passを返す。実装していないPassを削除・代替して成功にしない。ExecutionProfileを指定する要求は、既存専用hostの入力を検査するためのもの。任意のゲームにGravity Gateの名前を付けて動作可能とは扱わない。

## C#の接続

[最小の制作例](../assets/showcase/render-authoring-common/Recipe.cs)はVulkanを参照せず、Gain → ToneMapを作る。

```csharp
RenderAuthoringPlan plan = Showcase.CommonRendering.Recipe.Build();
RenderTargetCheckResult report = RenderTargetSupport.Check(plan, "windows");
Console.WriteLine(RenderTargetSupportJson.Write(report));

// Windows host側。cookerは既存の開発Cookサービス。
RenderAuthoringBuildResult build = new RenderAuthoringJob(cooker).Build(plan);
ColorPipelinePlan accepted = build.RequirePlan();
// 既存ForwardRendererへeffects with { ColorPipeline = accepted }で渡す。
```

セッション中は `job.TryApply(session, expectedRevision, plan, settings, effects, input)` で候補を交換する。Revision不一致はCook前に拒否する。Target未対応は最初のCook前に拒否する。Cook／GPU候補の失敗は旧rendererを保持し、成功時は既存transactionの候補検査・旧renderer回収を使う。独立AuthoredPostとの併用は拒否する。既存Forward Material libraryはこの適用で保持される。

## 診断と既存Plan

診断にはCode／Target／Subject／Expected／Actual／Hint／ConnectionPathと、分かる場合は元C# Sourceを含める。暗黙Depth、Surface、Motion、Cube、Shadow、Native関数のStage／Capabilityも推論する。Capabilityの可用性は既存生成器と同じ既定導出を使う。明示custom ShaderTargetProfileの実際の生成・検証は別途行う。

WebGPUのportable profileはStorage Buffer8本を上限とする。Color／数値Computeは宣言ABIの基本4本＋structured sample＋Motion table、専用G-buffer Lightingは出力1本として検査する。pairの第二出力はauxを置き換える。これは宣言数の事前チェックで、最適化後Reflectionや実Adapterのlimit検査を置き換えない。

既存 `ColorPipelinePlan.CheckTarget(target)`／`TargetCheckRequest()` は、そのPlanが所有するPass、Geometry、History、Material Fieldの接続、Deferred Lighting／Guides／Outputs／Layersを共通要求へ写す。完全なScene、Forwardのdefault／named MaterialProgramLibrary、Blend、共有出力surfaceは別入力であり、このAPIだけで全ゲームの対応を認証しない。追加の明示要求は `RenderTargetCheckRequest` へ渡せる。

## 限定検証

```powershell
# 固定工具と既存pipeline Shaderを用意して実行。ShaderDirectory省略時はGPUを実行しない。
pwsh -File eng/verify-render-authoring-common.ps1 -OutputDirectory artifacts/common-check-01 -ShaderDirectory <fixed-shaders>
# NativeAOT版の共通Target CLIとCoreCLR版の同一診断も検査する。
pwsh -File eng/verify-render-authoring-common.ps1 -OutputDirectory artifacts/common-check-02 -ShaderDirectory <fixed-shaders> -NativeTargetTool
```

別worktreeの固定工具を読む場合は `-EngineToolRoot <source-checkout>` を指定できる。証拠のscopeとSource／製品は[進捗](../plans/render-authoring-target-check-progress.md)へ記録する。SDKの新規export、既存ゲームの移行、NativeAOT版Vulkan GPU、Android host、汎用WebGPU executorはこの初回検証へ含めない。
