# Compute／Geometry／History宣言の共通化

2026-10-11、ユーザーの「次はCompute／Geometry／History宣言の共通化」に対応し、`codex/webgpu` の専用worktreeで実装した。Windowsの通常開発環境CoreCLR／Vulkan、既存制作API・Shader ABI・保存経路・資源上限を維持する。前工程は[Forward／Color共通化の結果](render-authoring-target-check-progress.md)。

## 今回の実装範囲

`Engine.Rendering` に未CookのStorageBuffer、Compute／ComputePair／Copy、GeometryVertices／WorldGrid、Color／Numeric HistoryとUniformのclock／数値状態入力役割を追加した。共通Planはbuilder所有・producer順序・単一writer・History Store・Geometry前依存を検査する。Windows adapterが既存APIへ写し、packed ABIとHistory metadataをCookへ渡す。

Resourceを持つ共通Planはschema2。Resourceを使わない従来の共通Planはschema1を維持し、既存VulkanのColorPipelineJson／DPVは変更しない。Targetチェックは共通PlanからCompute／Pair／Copy／Geometry／Historyの要求を取り出し、GPU・Compilerを起動せず未対応箇所を報告する。

人の入口は `eng/engine.ps1 render example-resources --output <new.json>` と `render check --plan <new.json> --target <target>`。公開C#・保存・厳密な拒否は[契約](../spec/render-authoring-resources-v1.md)、素材は[ResourceRecipe](../assets/showcase/render-authoring-resources/README.md)。

## 主要確認と現在地

対象の確認は `eng/verify-render-authoring-common.ps1 -OutputDirectory <new> -Resources`。実GPU確認では `-ShaderDirectory <fixed-shaders>` を追加する。これは前工程の全旧suiteを繰り返す入口ではなく、今回の直接変更へ絞った確認である。

実GPUの対象はWindows CoreCLR／HDR Forward、NVIDIA GeForce RTX 4070 Laptop GPU、Vulkan 1.4.341、40×26。主runの[run-v5原本](../artifacts/render-authoring-resources/run-v5/run-CoreCLR/report.json)は、以下の27 CPU／lowering確認と28 Geometry／History GPU確認を通した後、packed fixtureがFrameTransientを直接ReadPipelineTensorで読もうとして失敗した。**このrun全体のstatusはfailedのまま保持する。**

- 27 CPU／lowering確認：schema2往復・Inspect所有、既存schema1のbyte互換、render-relative切上げ、Windows／WebGPUのFeature診断、未知field、別owner、未書込・重複writer、History Store／Extent、Geometryの再利用・Scene依存・safe stream／graph予算、Pair alias、Cook前拒否、旧APIとのPlan保存一致。WorldGridはlowering／JSON往復までで、実WorldGridの描画確認ではない。
- 28 Geometry／History GPU確認：同じ3frameの新旧全画素、counter／vertex-source／vertices／blendの全Tensor、Numeric／Color History値が完全一致。counterのrecurrenceとHistory世代1を確認。非finite Geometry候補は拒否され、Revision・旧warm History／画面を保持した。通常Drawの画像転送0、数値入力Uniform変更後のcounter継続を確認。失敗候補・session・controlの3teardownはlive0／allocation0。

失敗したpacked fixtureだけを修正し、[packed-v1](../artifacts/render-authoring-resources/packed-v1/report.json)の12確認はpassed。R32／render-half BufferをFrameTransientへCopyし、sampleとRetained receiptへ渡す。Copy全bits一致、不足3channelのzero、Pairの二つの実出力、同値2frameの再利用、Uniform変更時の再dispatch、直接transient readbackの明示拒否を確認した。rendererのteardownはlive0／allocation0。この修正はProbeだけで、Engine.Core／Rendering／Vulkanの3 DLL hashは主runと完全一致した。[製品照合](../artifacts/render-authoring-resources/runtime-product-match.json)を残し、成功済みGeometry／History GPUを再実行していない。

共通Target CLIはCoreCLR／Windows NativeAOTのBuildと実行を確認した。Windowsはexit0、WebGPU／Androidは未対応を明示するexit2、未知fieldを持つschema2はexit1。三TargetのJSON診断と不正入力の診断はCoreCLR／NativeAOTで完全一致し、NativeAOTのexample-resources出力もschema2の原本と一致した。[CoreCLR原本](../artifacts/render-authoring-resources/cli-checks/CoreCLR-report.json)／[NativeAOT原本](../artifacts/render-authoring-resources/cli-checks/NativeAOT-report.json)を保存した。CLIはRenderingとTargetToolの2製品だけを参照する。人の入口 `eng/engine.ps1 render example-resources`／`render check` も通り、同条件の二回目はrestore／buildを省略した。

受理した宣言Sourceは[主GPU時のSource記録](../artifacts/render-authoring-resources/source-geometry-history-v5.json)、対象製品は[主Probe製品記録](../artifacts/render-authoring-resources/run-v5/probe-product.json)。最終Sourceと対象別の確認を[completion](../artifacts/render-authoring-resources/completion.json)へまとめ、不要Cook出力・binlog・古いprivate製品だけを整理した。成功・失敗原本と次の増分Buildに使う製品／中間cacheは保持した。NativeAOT Vulkan GPU、全root Build、SDK export、他Target実機、長期性能の確認へ拡張しない。

## 検証fixtureの失敗と修正

run-v1／v2はProbeが既存public APIを誤って呼び、Buildに失敗した。run-v3はNative関数へ複数statementを入れて `SHADER_NATIVE_EXPRESSION` となり、許可される純粋な単一expressionに修正した。run-v4はGeometry instanceにscaleを使って `RENDER_GEOMETRY_RIGID_WORLD_REQUIRED` となり、既存Rigid World契約に合うtranslationだけへ修正した。

run-v5末尾の `PIPELINE_RESOURCE_TRANSIENT: user-buffer-copy` は寿命の終わった中間Bufferを直接読むfixtureの誤り。FrameTransientからframe中にRetained receiptへCopyし、診断はそのreceiptを読む構成へ修正した。直接readの拒否自体もpacked-v1で確認した。いずれもengineの所有・数値・Geometry／寿命の拒否規則を緩めず、各failed原本を保持する。

## 次の範囲

Windowsの描画executorは継続利用する。Browserの汎用共通Plan executor、Android host、Scene／Material libraryを含む完全なTarget要求、Deferred／Material Field／透明MRTの共通宣言は後続である。TransparentLayer History scopeは共通入力が不足するため明示拒否し、既存Vulkan制作経路を維持する。SDK export、既存の海・VFXの移行、長期性能と他Target実機の認証も今回へ含めない。
