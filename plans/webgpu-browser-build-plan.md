# Windows Vulkanを維持するWebGPU公開ビルド案

2026-10-10。ユーザー依頼「Web公開用WebGPUビルドを検討し、Windows Vulkanで即確認する仕様を維持する」に対応する計画。セッションのNsightスキルと初回WebGPU調査をmainへ統合した`7bfc08f`から、`codex/webgpu`を作成した。その後の実装で、GravityGate限定のNativeAOT-LLVM Browser Host、WebGPU描画、Source公開CLIと独立Browser SDK、Target別WGSL cacheとNative Slang APIを追加した。[実装結果・検証](webgpu-browser-progress.md)／[利用契約](../spec/webgpu-browser-profile-v1.md)を現在地とする。以下の初回4Shader調査と入口案は設計時点の履歴で、全EngineのBrowser対応を保証しない。

## 結論

同じC#ゲーム処理・描画制作コードから、Windows用とWeb用を別々にビルドする構成を採用する。既存WindowsのCoreCLR／NativeAOT、Vulkan SPIR-V、Console／共有Liveを既定として維持し、Webを追加Targetにする。

Shaderの数式は既存の型付きIR／Slangを再利用できる見込みがある。既存Slang 2026.19でForward頂点・Fragment、HDR Fragment、Cook済みBloom Compose Computeの4例をWGSLへ生成できた。ただしVulkanのBinding／Vertex layoutとWebGPUの実行ABIは同一ではなく、コンパイラーのTarget切替だけでエンジン全体を移植できる状態ではない。

通常Editor／ConsoleはCoreCLR、ShaderツールはWindows上のネイティブSlangを使う。開発時はSPIR-V、Web公開時はWGSLを出力する。C#のAOTとShader Cookを独立したBuild段階にし、AOTを選ぶだけでShaderコンパイルが速くなるという前提を置かない。

## 実装ブランチと今回の範囲

- 統合済みmain：Nsightスキル`46ff7e9`、WebGPU調査・変換原本`7bfc08f`。既存Build改善／エンジンとゲームの分離／binary SDKは元からmainに含まれる。
- WebGPUブランチ：`codex/webgpu`。専用checkoutはrepository rootから`artifacts/worktrees/webgpu`。rootの別作業中checkoutを切り替えない。
- P0／P1／P3、P4の初期GravityGate profileを実装・実Browser確認済み。P2は永続cache／Native API／bounded module再利用まで。汎用game profile、高度な描画P5、Vulkan Editorのservice接続とmodule永続化は後続。計画の全Target対応済みの証拠にしない。

## 公開C#のAOT方式を先に確認する

ユーザーが指定したNativeAOTを、最初のP0で実際のBrowser Hostと接続できるか確認する。現行の固定.NET SDKは10.0.401で、標準のBrowser向けAOTはMono系WASM AOTの`RunAOTCompilation`。Windows用`PublishAot`をBrowserへ変更するだけで成立するとは扱わない。

NativeAOTそのものをWASMへ出す候補には、Microsoftの実験版[NativeAOT-LLVM](https://github.com/dotnet/runtimelab/blob/feature/NativeAOT-LLVM/README.md)がある。C# entry、JSとの相互呼出し、例外／GC、共有Game moduleの依存、必要なJSON codecを最小Probeで確認する。Console用WASMが生成できることだけでBrowser／WebGPU公開の成功としない。

採用するツール・runtime・package/feedと版を明示し、Build時間、成果物bytes、HTTP起動、C#→JS／JS→C#、小さなTick処理を記録する。成立しない場合は不足する機能を示して公開Runtimeを決定する。標準Mono WASM AOTをNativeAOT対応と表記せず、NativeAOT固有要件を黙って置き換えない。.NET 11の試験経路を調べる場合も、既存Windowsのglobal.jsonや固定SDKを一括更新せず、独立したツール構成で扱う。

Shader CookはこのRuntime選択から独立して進められる。Slangは開発PCのツールとして置き、公開BrowserにSlang／Roslynを同梱しない。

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

以下は設計時点の任意ゲーム向け入口案。現在実装した入口は`--path src/Samples.GravityGate --target webgpu`と`webgpu sdk build`。普段の確認は従来の入口を使う。

```powershell
# 既存：Windows Vulkan／Consoleで即確認
pwsh -File eng/engine.ps1 project open --path games/MyGame

# 提案：同じゲームSourceからWeb公開用directoryを生成
pwsh -File eng/engine.ps1 project publish --path games/MyGame --target webgpu
```

SDKの独立ゲームBuildにも`build-game.ps1 -Target WebGPU`を追加する案。Windows既定の引数・出力・Source参照SDKの扱いは維持する。Web指定時はBrowserWasmを選び、利用者にWindowsのCoreCLR／NativeAOTを選ばせない。初回はP0で決定したBrowser用ツール構成を準備し、成功時に配信directoryとlocal preview手順を出す。

採用したWeb runtimeはNativeAOT-LLVM。`RunAOTCompilation`によるMono WASM AOTは初期調査の比較候補で、実装のRuntime名には使用しない。最終WASMは約2.89MBで、既存Windows NativeAOTとはBuild経路を分ける。[NativeAOT-LLVM](https://github.com/dotnet/runtimelab/blob/feature/NativeAOT-LLVM/docs/using-nativeaot/compiling.md)

成果物はHTTPSの静的Hostで配信する。AssetとWASMのMIME／base pathを検査し、必要なBrowser capabilitiesを起動時に確認する。WebGPUを使うためにゲームServerは必要ない。オンラインGame機能がある場合は別途Serverを用意する。[WebGPUの起動条件](https://developer.mozilla.org/en-US/docs/Web/API/GPUAdapter/requestDevice)

キャッシュはSource／IR、compiler binary、Target、Binding ABI、Profile、format等のidentityを含めて区別する。既存Vulkan cache／Cook済みSPIR-VとWeb artifactを混ぜない。

## Shaderビルドを速くする設計

現行`ShaderDevelopmentCooker`にはmemory／persistent cacheがあるが、key・compiler引数・保存manifestはSPIR-V固定。これを生かし、Target別CookとWeb専用identityを追加する。既存Vulkan成果物をWGSLへ改名して使わない。

|改善|作業内容と確認|
|---|---|
|依存するShaderだけ再Cook|Source／import／include／IR／entry／stageの依存を記録し、無変更、単独変更、共通module変更を区別する|
|Target別の永続cache|compiler／archive bytes、Target、options、wrapper・Binding ABI、Profile、format、依存hash、artifact schemaをkeyと保存検査へ含める|
|常駐Slang compilation service|CoreCLRから使うWindows側のworkerにSlang APIを接続し、再利用可能なmodule／sessionを保持。session設定や依存Sourceが変わった場合の無効化を明示する|
|共通module事前Compile|照明・数値helper等を`.slang-module`へ分離。固定compilerと元Sourceの一致を検査して再利用し、Target別wrapper／link／最終出力だけを作る|
|Uniform更新|色・強度などの値はShader構造と分ける。対応するUniform更新でSlangのCompile／linkを呼ばない|
|Variant制御|Target／Materialの必要なvariantだけを作る。無制限の`#define`組合せを作らず、entry／specialization／layoutのidentityを追う|
|C# AOTの再利用|Runtime Assemblyと依存・AOT optionsが不変の時だけ再利用する。Shader変更でRuntime Assemblyまで変わる構成では、AOT省略を保証しない|
|Browserの初回GPU準備|WGSL配信後に必要なRender／Compute Pipelineをasync作成してから使用し、毎frame再作成しない|

制作専用のC#宣言から作るShader／Planと、公開RuntimeのC#処理をBuild入口で分離する。これによりShader-only変更でRuntime Assemblyを変えない経路を作る。既存ゲームSourceが直接Vulkan ComposerやCookerへ到達する箇所は、互換入口を保って段階的に移す。

Slang APIのlong-lived sessionと事前moduleは公式に再利用の入口がある。[Compilation API](https://shader-slang.org/docs/compilation-api/)／[module事前Compile](https://shader-slang.org/slang/user-guide/link-time-specialization)。現在のエンジンが常駐APIを利用しているという意味ではない。既存の`-O2`とVulkan outputを保ち、速度改善のためだけに最適化や数値検査を一括で弱めない。

## 工程・変更単位・終了条件

工程表は当初の終了条件。初期GravityGateはP0／P1／P3／P4を限定確認済みで、P2のcache／Native APIも実装した。SDKとSourceの両方からlocalhostの実Browserで描画・保存復元・reset／resize／回収を確認した。外部HTTPS、汎用Game／制作API、P5は未完了。必要機能ごとに分割する。

|工程|実装する内容|主な変更先・新設候補|終了条件|
|---|---|---|---|
|P0 Runtime／ツール|NativeAOTのBrowser接続Probe、固定ツール構成、Browser依存closureと禁止依存の診断|新`eng`のWeb用ツール構成／Browser Probe、現行`global.json`・SDK closureは維持|AOT方式の採用根拠、相互呼出しと小さなTick、Build時間／容量／起動の記録。未解決なら理由と決定点を残す|
|P1 Target別Cook|Web Target／Profile、共通IRからWeb wrapper、WGSL／reflection／所有manifest、validatorとSource map|`ShaderCompiler`、`RenderTargetCatalog`、`ShaderDevelopmentCooker`、Web用Cooker／Artifact|代表4 Shaderを正しいUniform／Vertex ABIでWGSL検証受理。異なるlayoutや対応外入力を具体的に拒否。既存SPIR-V出力を維持|
|P2 Shader高速化|Web persistent cache、依存graph、常駐Slang API、共通module再利用、C# AOTとShader段階の分離|`ShaderCookPersistentCache`、新Windows compilation service、Cook telemetry／Build receipt|無変更Cook・対応Uniform更新は実Compile／link呼出し0。単独変更は依存entryだけCompile。Process起動回数も別記録。古いcacheと失敗候補を拒否し旧版を保持|
|P3 Browser最小実行|共通Game処理、batched JS bridge、Mesh／Texture／Depth／Compute／Tone、Canvas・入力・Asset・resize、inline jobs|新`Engine.Gameplay.Browser`／`Engine.Rendering.WebGpu`（仮名）、共通Runtime契約、Jobs入口|同じ小さなC# GameをWindows VulkanとBrowserで操作できる。通常画像CPU readbackなし。作成／再作成／終了時の所有と回収を確認|
|P4 公開CLI／SDK|`project publish --target webgpu`、Browser SDK profile、静的成果物・manifest／base path／MIME、local preview|`eng/engine.ps1`、`Engine.Cli`、SDK exporter／build-game wrapper／template・lock|Sourceと独立SDKの両方から公開directoryを生成し、localhostとHTTPSで起動。Windows既定Build・Console入口とAI参照Sourceを維持|
|P5 描画拡張|Shadow／Bloom／Compute Geometry、次にHistory／Motion／透明Temporal、最後に海・大気の必要機能|WebGPU executor、公開Capability／format／Pass lowering|Featureごとに同clock／Cameraの代表比較、validation、cold/reset／回収、GPU時間・容量を限定確認|

### このエンジン固有の変更点

- `ShaderCompiler`のSPIR-V限定と、Fold／outlined validation／Native／PreviousViewのguardは、Web用の対応と検証がある機能だけへ個別に接続する。一括解除しない。
- `RenderTargetCatalog.ValidateCompilation`のPush Constant 80bytes等はVulkan用条件。BrowserのUniform／binding／format／workgroup条件を別のBackend要求として検査する。Target名だけを追加して通す変更にしない。
- `DevelopmentPipelinePackage.RecompileTarget`は旧`.spv`を保持する。新しい再Cook入口は所有IR／制作宣言からTarget別のArtifactを生成する。
- 高レベルComposer／Scene／PlanはVulkan namespace内にある。P1で必要な宣言・実行DTOだけを共通に取り出し、旧公開namespace／署名を維持する。一般RHIや全Rendererの一括書換えを初回条件にしない。
- `JobScheduler`はworker 1以上とThread／Monitor待機を前提とする。P3でinline実行方式を明示追加し、依存順・例外・成功時の公開を保つ。workerCount 0の指定だけで対応したことにしない。
- OS File読取／Save、XInput／WinMM、Win32 Window、子ProcessはBrowserサービスへ接続する。必要な機能を黙って除外せず、対応Profileと理由を表示する。
- SDKの`win-x64` guard／lockを一括緩和せず、Browser用依存とツールを別profileへ追加する。Source参照snapshotは配布DLL／WASM製品と出所を結ぶ。
- 現在の海・VFXの各凍結製品はWindows限定の証拠。後発Source、mainの統合Source、Web新製品の結果を分けて記録する。

### 通常確認と速度の判定

確認は変更した工程と代表Sceneへ絞る。CPUのSource／IR生成、Slang frontend・Target出力、cache hit/miss、C# Compile／AOT／link、Browserのdownload／起動／Pipeline準備、通常FrameのCPU／GPU時間を分けて記録する。

Shader速度は同Source・compiler・optionsでcold／warmを比較し、無変更・一Shader変更・共通module変更・Uniform変更を少数の固定条件で測る。Slangの実Compile／link呼出し数、Process起動回数、依存entry数を別々に保存する。中央値短縮とp95・メモリの変化を示し、cache hitだけの値をcold Compile速度と呼ばない。具体的な時間目標は最初のbaselineから決め、既存予算を上書きしない。

失敗確認は、対応外Feature、Binding／format不一致、古いcache、コンパイラー失敗、Device loss等の今回の変更に直結するものを選ぶ。失敗時に旧候補が使えることと、必要な資源回収を確認する。保存schemaや数値契約を変える場合は直接関係する厳密確認を行う。文書変更だけで全root Build・旧GPU suiteを再実行しない。

最初の公開成果は「同じC#の小さなGameをWindowsでは従来CoreCLR／Vulkanで即確認でき、Web向け公開BuildをURLで操作できる」。全Target、全Shader、数値決定性、海の品質、安定60FPSは、その後の対象別確認を伴う。

## 参考・判断の根拠

- [Slang WGSL Target](https://shader-slang.org/slang/user-guide/wgsl-target-specific)：WGSL出力を提供するがStage／intrinsicの制約がある。今回の4例の成功を任意Shaderへ一般化しない。
- [Slang Target一覧](https://shader-slang.org/slang/user-guide/targets)：WebGPU対応は進行中。固定compilerの生成物と実Browser受理を組み合わせて確認する。
- [描画開発の共通設計](../spec/llm-rendering-development-architecture.md)：Browserを共通基盤の必須条件にせず、Shader IR／Pass Graph／制作Job／Targetを分離する。
- [現行公開Target契約](../spec/render-target-composition-v1.md)／[移植性 v2](../spec/render-target-portability-v2.md)、[ビルド入口](../spec/build-workflow-v1.md)、[独立SDK契約](../spec/binary-game-sdk-v1.md)。
## Linux での汎用ビルド引き継ぎ

2026-10-11 の追加工程と 8 機能の現在地は [汎用 WebGPU ビルド計画](webgpu-generic-build-plan.md) を参照。共通 Plan の Linux 公開と早期資源診断を先に進め、Gameplay WASM と海全体の対応を段階的に接続する。
