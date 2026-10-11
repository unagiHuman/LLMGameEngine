# 共通制作APIとTargetチェックの実装結果

2026-10-10、`codex/webgpu`（基点 `3dfcde7`）で実装した。並行作業中のroot checkoutを変更せず、専用worktreeで作業した。

制作側の `RenderAuthoringBuilder`／未Cook `RenderAuthoringPlan` と、静的 `RenderTargetSupport.Check` を `Engine.Rendering` に追加した。Windows hostへは `VulkanRenderAuthoring`／既存 `RenderAuthoringJob.Build`・`TryApply` の追加overloadで接続する。Windows CoreCLR／Vulkan、旧API／保存schema・既存上限を維持する。[契約と操作](../spec/render-authoring-target-check-v1.md)／[最小C#例](../assets/showcase/render-authoring-common/Recipe.cs)。

TargetチェックはShader経路とRuntime実装を区別する。共通CLIは `render check --plan ... --target ...`、候補Target一覧は `render targets`。未対応のFeature／Pass、Native関数のStage・既定Capability、暗黙Depth、宣言Storage Buffer上限を、Cook前に元の制作要素へ結び付けて報告する。既存ColorPipelineのHistory／Geometry／Material Field接続とDeferred Lighting IRからも要求を取り出せる。

## 限定検証

証拠は `artifacts/render-authoring-common/completion.json`。Source372fileと受理製品のhash／receipt、各runの原本を保存した。受入scopeはこの初回APIとadapterに絞る。

- CoreCLR／Vulkanの最終Probe29確認：共通PlanのJSON往復・所有、Windows／Steam alias、未対応Target、9本Storage Buffer、Native Capabilityと生成器の同じ拒否、暗黙Depth、専用Browser profile、128文字MeshId、旧APIと保存JSON／40×26画素の完全一致。
- 共通TryApplyの失敗ではCook開始／GPU候補作成なし・Revision／旧画面を保持。古いRevisionもCook前に拒否。成功時は旧renderer回収を確認。通常Drawの画像転送0、二つのrendererのlive0／allocation0。原本は `final-v2/run-CoreCLR/report.json`。
- 共通Target CLIのCoreCLRとWindows NativeAOTを実行。Windows0／WebGPU2／Android2のexit codeと報告JSONが一致。入力不正1、Target一覧0。`final-v3/report.json` はpassed、11 processを記録する。VulkanのNativeAOT GPUを実行したという意味ではない。
- `ShaderCompiler` の既定Capability導出を共有した後も、最小commonGainのfunction／wrapper／manifestは変更前とbyte一致。
- `eng/engine.ps1 render check` の入口も確認。固定工具／NuGetの祖先検索を使い、環境変数の手設定なしで成功。次の起動ではrestore／buildを省略した。約1.94秒はCLI準備を含む一回の観測で、一般的な速度保証ではない。

新Rendering／Vulkan／Probe／Target CLIの限定Buildは警告0／error0。全root Build・旧suiteを再実行したものではない。

## 修正した検証途中の失敗

初期ProbeのGeometry fixtureでVertexRead usageを付け忘れ、`RENDER_BUFFER_USAGE` を受けた。検証fixtureを修正し、最終29確認がpassed。最初のCLI検証scriptはPowerShellの単要素array展開によりDLL pathと引数が連結されたため、明示 `string[]` に修正した。GPU確認の成功済み原本は保持し、修正後CLIはGPUを再実行せず検査した。

NativeAOTはsandbox内のMSBuild task host接続でMSB4216、通常実行後は新CLIの固定Windows SDK参照不足でLNK1181を受けた。既存projectと同じSDK参照・guardを新TargetToolへ追加し、最終NativeAOT実行を確認した。worktree専用の空NuGet cacheによるNU1301は、固定工具側の共有cacheを既定にすることで解消した。明示 `NUGET_PACKAGES` は維持する。

## 次の実装単位

今回の共通制作はForward色処理の初回範囲。次は数値Compute／Geometry／Historyの未Cook宣言と完全なScene／Material libraryの要求を共通Planへ接続し、その後Browserの共通Plan executorを実装する。WebGPUは引き続きGravity Gate専用profileで、汎用海・VFX実行は未対応。Androidのhost／lifecycle、SDK新規export、旧ゲームの移行、性能認証は別作業として残す。
