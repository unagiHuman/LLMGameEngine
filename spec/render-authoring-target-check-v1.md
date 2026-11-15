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

初回の共通PlanはHDR ForwardのSceneColor、Compute Color Shader、色Buffer／Depthのsample、Uniform、Bloom／ToneMap／Fxaaに対応した。Scene／Material／Lightの既存共通C#型を使い、ForwardFrameInputはWindows hostが渡す。その後の数値Compute、Geometry、History、Material FieldとTargetごとの範囲は個別仕様に記録する。現在のVulkan APIを継続利用できる。

`RenderAuthoringPlan` はSPIR-V、WGSL、Vulkan handleやCook済みpackageを保持しない。独立schema1のCanonicalJsonには元のShader IRと値を含め、SHA256は制作内容の識別に使う。既存ColorPipelineJson／DPVのschemaへ変更を加えない。Inspectorは所有copyを返す。共通Planは16Pass、64明示Feature、JSON8MiB以内で、既存Vulkan側の上限を変更しない。

[共通 WebGPU GBuffer](webgpu-gbuffer-v1.md) は `GBuffer`／`GBufferLighting`／`Normal`／`Roughness` を所有Planへ追加し、そのPlanだけschema4／`deferred-surface-v1`を使用する。GBufferのないPlanは従来canonicalを維持する。新宣言のWindows adapterは未実装であり、旧Forward／既存Vulkan Deferredを使えることと新共通adapter対応は分ける。

[選択Layer](webgpu-selected-layer-v1.md) はschema5の独立Color／DepthとObjectId Include／Exclude、[LightingBindings](webgpu-lighting-bindings-v1.md) はschema6のowned Directional／Point／Spotへ対応する。Lighting／LayerのStorage必要数は出力一本で、sceneLightsの1040-byte Uniformは別にreflection／Device／所有予算を検査する。新共通Windows adapter、透明Material MRT、実ShadowとGBuffer lighting内Cubeは未対応として診断する。通常Color／Computeの[owned HDR Cube](webgpu-cube-sampling-v1.md)はschema7とcore array Textureのv3配置に対応する。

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
|webgpu|WGSL|完全な共通 Plan の `render-authoring-webgpu-v1` と既存 Gravity Gate 専用 `gravity-gate-webgpu-v1`。詳細は [共通 WebGPU 実行](webgpu-render-authoring-v1.md)|
|linux／android／quest3|SPIR-V経路|host／surface／lifecycle adapter未実施|
|ios／macos|未実施|Metal compiler／host未実施|
|switch2|platform SDKが必要|compiler／host未実施|

単に WebGPU 向けに Shader を変換できることを Browser で描画できることへ読み替えない。共通 profile は完全な Plan を要求し、profile 未指定や feature 文字列だけの request は実行可能と扱わない。未対応 Pass は診断し、削除・代替して成功にしない。既存専用 profile はその host の入力を検査するもので、任意のゲームに Gravity Gate の名前を付けて動作可能とは扱わない。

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

WebGPU の portable profile は Storage Buffer 8 本を上限とする。完全な共通 Plan の `render-authoring-webgpu-v1` は [物理資源配置](webgpu-resource-layout-v1.md) を使い、基本 input／output／aux 3 本＋同一資源を統合した structured sample＋Motion table で検査する。まだ超える場合は [read-only arena v2](webgpu-arena-and-shader-ir-v2.md) へ配置する。Uniform と sample／View metadata は Uniform Buffer に置く。共通 Fxaa は固定二本。Plan を持たない汎用 request は従来の基本 4 本＋論理 structured sample＋Motion table、専用 G-buffer Lighting は出力 1 本で判定する。Pair の第二出力は aux を置き換える。これは保守的な事前チェックで、最適化後 reflection や実 Adapter の limit 検査を置き換えない。

schema4の共通GBufferでは `scene:gbuffer` をdeferred要求として登録し、`gbuffer-lighting`の保守的Storage必要数は出力一本にする。StandardHalfの三RGBA16F＋R32UIntは28 byte/sample、4 color attachmentで、Surface plane／Depth／Identityはtextureとして照合する。HalfUVは同じ基本MRTと別の `rg32float` UV rasterを使い、全精度のlogical layout／hashを保存する。guide／UVを読む後段Passは通常の物理配置へ接続する。作者Uniform320、View176、extent16とUV readerのbinding7、実Deviceのattachment／Uniform limitsはCook／Browserで別に検査する。

layoutはStandardHalf／StandardHalfWithSurfaceUvの完全canonical／hash一致を受け入れ、StandardFloatと他layoutは `TARGET_WEBGPU_GBUFFER_LAYOUT_UNSUPPORTED` を返す。全opaque Materialに共有 `ValidateGBuffer` を適用し、GBuffer MaterialFieldは `TARGET_WEBGPU_GBUFFER_MATERIAL_FIELD_UNSUPPORTED`、新宣言のWindows等backendは `TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED` で拒否する。暗黙Forward色の利用はbuilder／JSONが `AUTHORING_GBUFFER_FORWARD_COLOR_UNAVAILABLE` で拒否し、明示照明出力をHistory／Tone／FXAAへ渡す。guideの再構成が必要なため、定数照明でもSceneのinvertible ViewProjectionを要求し、不正Cameraは `COLOR_VIEW_CAMERA` を返す。

WorldGridを持つGeometryはUV GBufferと明示Motionを必要とし、欠落時は `TARGET_WEBGPU_WORLD_GRID_CONTRACT_REQUIRED` を返す。Scene付きcheck／packet exportはexact normalized f32 UV／固定index順／単一matching ObjectId／identityWorldを `GEOMETRY_WORLD_GRID_UV`／`GEOMETRY_WORLD_GRID_TOPOLOGY`／`GEOMETRY_WORLD_GRID_IDENTITY_INSTANCE` で拒否する。動的生成UVとbounds／normalはruntimeのGPUguardで別に検査する。詳細は [全精度UV／固定グリッド変形Motion](webgpu-surface-uv-and-geometry-motion-v1.md) を参照する。

`RenderTargetCheckResult.StorageBufferBudgets`／JSON の `storageBufferBudgets` は Pass の stage、wrapper 数、論理 named resource の名前・kind、Motion table、caller 宣言数、必要数と WebGPU 上限を返す。必要数は `max(caller, wrapper + physical named + motionTable)`。共通配置を適用する場合は `resourceLayoutAbi`／`logicalDeclaredBindings`／`physicalNamedBindings` を追加し、`basis` は `conservative-physical-layout` を示す。Scene 付き check でも内訳を保持する。`TARGET_STORAGE_BUFFER_LIMIT` の Actual は従来どおり必要数の数値で、元 C# Source も維持する。上限は stage ごとの値であり、bind group の追加では解消しない。Plan 保存 schema、caller 下限、Windows の既存判定は維持する。

Linux x64 の CLI も同じ入口を使う。固定 .NET 10.0.403 を `DOTNET_ROOT`／PATH から探索し、CoreCLR と `.cache/webgpu-tools/locks` の派生 lock でビルドする。Slang／GPU は不要。Windows の既存製品 cache と入口は維持する。

既存 `ColorPipelinePlan.CheckTarget(target)`／`TargetCheckRequest()` は、そのPlanが所有するPass、Geometry、History、Material Fieldの接続、Deferred Lighting／Guides／Outputs／Layersを共通要求へ写す。完全なScene、Forwardのdefault／named MaterialProgramLibrary、Blend、共有出力surfaceは別入力であり、このAPIだけで全ゲームの対応を認証しない。追加の明示要求は `RenderTargetCheckRequest` へ渡せる。

## 限定検証

```powershell
# 固定工具と既存pipeline Shaderを用意して実行。ShaderDirectory省略時はGPUを実行しない。
pwsh -File eng/verify-render-authoring-common.ps1 -OutputDirectory artifacts/common-check-01 -ShaderDirectory <fixed-shaders>
# NativeAOT版の共通Target CLIとCoreCLR版の同一診断も検査する。
pwsh -File eng/verify-render-authoring-common.ps1 -OutputDirectory artifacts/common-check-02 -ShaderDirectory <fixed-shaders> -NativeTargetTool
```

別worktreeの固定工具を読む場合は `-EngineToolRoot <source-checkout>` を指定できる。証拠のscopeとSource／製品は[進捗](../plans/render-authoring-target-check-progress.md)へ記録する。SDKの新規export、既存ゲームの移行、NativeAOT版Vulkan GPU、Android host、汎用WebGPU executorはこの初回検証へ含めない。

追加した共通GBufferの記録は [gbuffer-20261011](../artifacts/webgpu-linux/gbuffer-20261011)。[最終通常check](../artifacts/webgpu-linux/gbuffer-20261011/target-check-final.json) は `canExecute=true`／diagnostics0、lighting1／surface-consumer5／Fxaa2本のStorage bindingを返した。focused host12件、Node executor253件（legacy3件省略）、GBuffer focused38件と通常公開warm compile／process0の結果は [GBuffer仕様](webgpu-gbuffer-v1.md) に記録する。run間の件数を合算しない。Targetの `CanExecute`、Slang reflectionとfake-device確認は実GPU／Browser／画面／性能の受入とは区別する。このGBuffer工程ではそれらを実行していない。

その後の [通常固定グリッドMotion check](../artifacts/webgpu-linux/surface-uv-motion-20261011/target-motion.json) は `canExecute=true`／diagnostics0。Motion passは保守的必要数6、Cookのactive Storage4本を返した。UV host14／Motion host11／最終Node340の別工程結果は [専用仕様](webgpu-surface-uv-and-geometry-motion-v1.md) に分離し、初期GBuffer件数や実GPU受入へ合算しない。
