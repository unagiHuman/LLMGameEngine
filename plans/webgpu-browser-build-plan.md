# Windows Vulkanを維持するWebGPU公開ビルド案

2026-10-10。ユーザー依頼「Web公開用WebGPUビルドを検討し、Windows Vulkanで即確認する仕様を維持する」に対応する調査・提案。Browser Host／WebGPU Backend／公開コマンドは未実装。今回確認したのは既存Shaderからの限定WGSL生成であり、ブラウザー描画の成功ではない。

## 結論

同じC#ゲーム処理・描画制作コードから、Windows用とWeb用を別々にビルドする構成を採用する。既存WindowsのCoreCLR／NativeAOT、Vulkan SPIR-V、Console／共有Liveを既定として維持し、Webを追加Targetにする。

Shaderの数式は既存の型付きIR／Slangを再利用できる見込みがある。既存Slang 2026.19でForward頂点・Fragment、HDR Fragment、Cook済みBloom Compose Computeの4例をWGSLへ生成できた。ただしVulkanのBinding／Vertex layoutとWebGPUの実行ABIは同一ではなく、コンパイラーのTarget切替だけでエンジン全体を移植できる状態ではない。

```mermaid
flowchart TD
    S[共通C#ゲーム・描画制作Source] --> W[Windowsビルド]
    S --> B[Browser向けビルド・事前Cook]
    W --> V[既存Vulkan・SPIR-V・Windows Host]
    V --> L[既存Consoleで即確認]
    B --> R[C# WebAssembly・Browser Host]
    B --> G[WGSL・WebGPU用PlanとBinding]
    R --> E[WebGPU実行・Canvas]
    G --> E
    E --> P[HTTPSで配信する静的成果物]
```

この図は設計案。C#制作APIのうち現在Vulkan assemblyに置かれた部分は、Build時の制作とRuntime実行を分離するか共通層へ段階的に移す。Browser RuntimeからWin32／Silk.NET.Vulkan／SlangのProcess起動へ到達しない依存構成を作る。

## 今回の確認結果

[原本receipt](../artifacts/webgpu-feasibility-20261010/shader-probe/receipt.json)に引数、入力・compilerのhash、終了コード、出力hashを保存した。

|既存入力／entry|生成WGSL bytes|結果|
|---|---:|---|
|`assets/shaders/w66-forward/forward.slang`／`vertexMain`|2,719|exit 0、stderrなし|
|同／`fragmentMain`|8,420|exit 0、stderrなし|
|`assets/shaders/pipeline/hdr.slang`／`fragmentHdrMain`|7,455|exit 0、stderrなし|
|凍結済みLine RendererのBloom Compose `post.slang`／`authoredMain`|10,237|exit 0、stderrなし|

入力Source、compiler、`eng/shader-toolchain.json`は前後hash一致。Engine Build、SDK生成、GPU／Browser／WGSL validator実行、依存インストールは行っていない。現在の海やVFX全Shaderを確認した結果でもない。

生成物に残る具体的な差：

- [Compute WGSL](../artifacts/webgpu-feasibility-20261010/shader-probe/generated-bloom-compose.wgsl)の21行はPush Constant由来の`var<uniform> p_0`に`@group`／`@binding`がなく、reflectionも`pushConstantBuffer`のまま。Web用Uniform Bindingを持つwrapperが必要。
- [Vertex WGSL](../artifacts/webgpu-feasibility-20261010/shader-probe/forward-vertex.wgsl)ではnormal／UVのinput locationがVulkanの1／2から10／11へ再割当。Web用reflectionとVertex layoutを対応させる。旧Vulkan layoutをそのまま使わない。

したがって「同じShaderの数式をWGSLへ生成できる」は限定確認済み、「その生成物をWebGPUで実行できる」は未確認。

## 現行実装との差

|現状|Web公開に必要な追加|
|---|---|
|SDKは`net10.0`／`win-x64`、CoreCLR／NativeAOTを固定|Browser用Runtime・依存closure・SDK profileを追加|
|Target CatalogにBrowserはない。WindowsだけRuntime実装済み|`webgpu` Target、必須features／limitsを持つProfile|
|ShaderCompiler／CookerはSlang→SPIR-V 1.3を使用|Web用WGSL生成・検証・reflection・Binding ABI|
|`DevelopmentPipelinePackage.RecompileTarget`は既存`.spv`を持ち越す|所有IRから新Targetへ再Cookし、別Artifactを生成|
|公開Composer／Planの一部はVulkan assembly内|公開API互換を保ち、Backendに依存しない宣言とRuntime契約を取り出す|
|Win32 Window／XInput／WinMM、OS File保存、専用Thread|Canvas／DOM入力／Web Audio、fetch／Browser保存、Browser用schedule|
|共有LiveはWin32外部Image／Semaphoreの別Process表示|Browser Hostから同じBrowser RuntimeのCanvasへ直接表示|

主な確認先は`eng/binary-sdk/build-game.ps1`、`eng/export-binary-sdk.ps1`、`src/Engine.Rendering.Vulkan/RenderTargetCatalog.cs`、`DevelopmentPipelinePackage.cs`、`RenderAuthoringJob.cs`、`src/Engine.Rendering/ShaderCompiler.cs`、`src/Engine.Gameplay.Windows/NativeGame.cs`／`NativeDevices.cs`、`src/Engine.Core/Jobs/JobScheduler.cs`。現在の[Target宣言移植性](../spec/render-target-portability-v2.md)は別Backendの実行実装を保証しない。

## 必要な機能

|機能|初期実装の内容|
|---|---|
|Browser用C#実行|.NET WebAssembly Host、共有Game module、固定Tick、Camera／Parameter更新。Windows用NativeAOT製品を変換せず、Browser用に再ビルドする|
|WGSL Cook|同じ型付きShader IR／SlangからWeb wrapperを生成。Uniform・Storage・Texture・Sampler・Vertex layoutをreflectionと照合し、WGSL検証を行う|
|WebGPU Renderer|Buffer、Mesh／Index／Instance、Texture、Depth、Forward、基本Shadow、Compute、Tone／Bloom、Canvas表示、GPU資源の所有と回収|
|Browserサービス|keyboard／pointer／touch／gamepad、resize／devicePixelRatio、visibility、非同期Asset読取、Web Audio、必要なSave／Load、Device loss・エラー通知|
|Target適合診断|Compile時の静的検査と、起動時の実Adapter features／limits照合。不足はPass／Resource／作者symbol付きで報告|
|静的公開パッケージ|`index.html`、JS、WASM／Runtime、WGSL、Cook済みPlan、Content、manifest。相対URL・配信base path、MIME、圧縮、version/hashに対応|
|共通Sourceの照合|少数の同Scene／clock／CameraをVulkanとBrowserで確認。生成、WebGPU validation、描画、操作、性能をそれぞれ区別|

ブラウザーではC#のゲーム処理を残し、GPU操作・Canvas・DOM等は小さなJS bridgeで接続する案を第一候補にする。毎Object／毎演算のInteropを避け、Frameの更新と描画commandをまとめて渡す。通常描画では画像をCPUへ戻さず、Compute生成GeometryもGPU上に保持する。

初期Hostは単一Threadで成立させる。現行のThread／Monitor前提をBrowser向けscheduleまたはinline実行へ接続し、必要な処理を無条件に省略しない。Worker／WASM threadsとその配信条件は測定後に追加する。

RoslynによるWindows ConsoleのSource再Compile、子Process、共有LiveはWindows開発側で引き続き使う。Web成果物には事前CookしたShader／PlanとBrowser対応Game codeを入れる。RuntimeでShaderを新規制作する機能が必要なゲームは、別途その要件を扱う。

## WebGPU向けの表現調整

|既存の利用|方針|
|---|---|
|`vk::push_constant`／`CmdPushConstants`|Web用Uniform Buffer Bindingへlowering。offset／alignmentを検査|
|基礎4 StorageBuffer＋作者resource最大8＋Motion|Shaderごとに実binding数を算定。metadata／uniformの分離、packingやPass分割を検討し、要求limitsをmanifestへ記録|
|RGBA32F HDR、float32 Cubeのlinear filtering|数値fieldのfloat32を維持しつつ、色用rgba16float、手動filter、optional format featureを用途別に選ぶ。精度・見た目の差を検証|
|透明Temporalの7 attachments＋blend|attachmentの合計bytesとformat／blend条件を検査。必要なら明示したWeb向けpacking／Pass分割を追加|
|Vulkan stage／layout／access barrier|共通Pass依存・read/write・lifetimeからWebGPU usageとEncoder境界へlowering|
|同期的なGeometry guard readback|Browserの非同期readback／候補受理へ接続し、失敗候補が旧版を壊さない契約を維持|
|Native helper／Fold／前成功Motion・History|機能ごとにWGSL対応とBrowser実行を確認。現行のSPIR-V固定guardを単に外さない|

WebGPU coreの標準StorageBuffer上限は1stageあたり8、Color attachmentの標準合計bytes/sampleは32。実Adapterが追加limits／featuresを持つ場合も、requestDeviceで必要条件を要求してから実行する。色画像の16bit化を数値fieldの一括16bit化に読み替えない。[WebGPU仕様](https://www.w3.org/TR/webgpu/)

Web ProfileはWindows Profileと別に定義する。必須の作者Pass／表現を暗黙に消さず、作者が許可した代替だけを採用する。WebGPU非対応のBrowser／Adapterには理由を表示する。WebGL対応は別Backendの工程であり、このWebGPU追加に自動で含まれない。

## 人間向けの入口案

以下は**未実装の提案**。普段の確認は従来の入口を使い、公開時にTargetを一つ指定する。

```powershell
# 既存：Windows Vulkan／Consoleで即確認
pwsh -File eng/engine.ps1 project open --path games/MyGame

# 提案：同じゲームSourceからWeb公開用directoryを生成
pwsh -File eng/engine.ps1 project publish --path games/MyGame --target webgpu
```

SDKの独立ゲームBuildにも`build-game.ps1 -Target WebGPU`を追加する案。Windows既定の引数・出力・Source参照SDKの扱いは維持する。Web指定時はBrowserWasmを選び、利用者にWindowsのCoreCLR／NativeAOTを選ばせない。初回だけ固定.NET SDKのWebAssembly toolsを準備し、成功時に配信directoryとlocal preview手順を出す。

Web runtimeは.NETのWebAssembly経路を使う。AOT公開は`RunAOTCompilation`によるWASM生成を候補とし、既存Windows NativeAOTとはBuild経路を分ける。AOTはCPU速度とdownload size／起動時間の交換条件があるため、最小実装を動かしてから公開設定を測定する。[.NET Browser Host](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/wasm-browser-app?view=aspnetcore-10.0)／[WebAssembly AOT](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-build-tools-and-aot?view=aspnetcore-10.0)

成果物はHTTPSの静的Hostで配信する。AssetとWASMのMIME／base pathを検査し、必要なBrowser capabilitiesを起動時に確認する。WebGPUを使うためにゲームServerは必要ない。オンラインGame機能がある場合は別途Serverを用意する。[WebGPUの起動条件](https://developer.mozilla.org/en-US/docs/Web/API/GPUAdapter/requestDevice)

キャッシュはSource／IR、compiler binary、Target、Binding ABI、Profile、format等のidentityを含めて区別する。既存Vulkan cache／Cook済みSPIR-VとWeb artifactを混ぜない。

## 最初の実装単位と完了条件

1. Web Target／WGSL wrapper／reflectionを追加し、今回の4代表ShaderをWGSL validatorで受理させる。Uniform bindingとVertex layoutの差をここで解決する。
2. Browser Host＋WebGPU executorで、同じC# Sourceの小さなSceneを表示する。Mesh／Texture／Depth／Compute Buffer／Toneを含み、keyboard／pointerで操作できる形にする。
3. 公開Buildから作ったdirectoryをlocal HTTPとHTTPSの静的Hostで起動する。Scene表示、Asset読取、resize、非対応通知、Device loss、資源回収を確認し、Windowsの既存入口も変更影響に絞って確認する。
4. Bloom／基本Shadow／生成Geometry、必要なSaveや音を追加し、単純VFXを共有Sourceで確認する。
5. History／Motion／透明Temporal／海・大気等を必要機能ごとに追加する。現在の海全24作者Pass／4Historyの互換や同じ性能を初回到達条件にしない。

最初の成果は「同じC#の小さなGameをWindowsでは従来Vulkanで即確認でき、Web向け公開BuildをURLで操作できる」。全Target、全Shader、数値決定性、海の品質、安定60FPSは、その後の対象別確認を伴う。

## 参考・判断の根拠

- [Slang WGSL Target](https://shader-slang.org/slang/user-guide/wgsl-target-specific)：WGSL出力を提供するがStage／intrinsicの制約がある。今回の4例の成功を任意Shaderへ一般化しない。
- [Slang Target一覧](https://shader-slang.org/slang/user-guide/targets)：WebGPU対応は進行中。固定compilerの生成物と実Browser受理を組み合わせて確認する。
- [描画開発の共通設計](../spec/llm-rendering-development-architecture.md)：Browserを共通基盤の必須条件にせず、Shader IR／Pass Graph／制作Job／Targetを分離する。
- [現行公開Target契約](../spec/render-target-composition-v1.md)／[移植性 v2](../spec/render-target-portability-v2.md)、[ビルド入口](../spec/build-workflow-v1.md)、[独立SDK契約](../spec/binary-game-sdk-v1.md)。
