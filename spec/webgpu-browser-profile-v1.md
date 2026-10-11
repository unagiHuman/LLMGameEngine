# WebGPU初期Browser profile

2026-10-10。`codex/webgpu`の初期実装。対応ゲームは`src/Samples.GravityGate`。同じ`GravityGateModule.cs`と`Engine.Gameplay`のGameSession、Q32.32物理、InputRouter、JSON保存を使用する。WindowsのCoreCLR／Vulkan／Consoleと既存binary SDKを既定のまま維持する。

## 人間向けの操作

Source checkoutを作業ディレクトリとし、PowerShell 7を使用する。

```powershell
# 初回のみ。固定Emscriptenをcheckout内へ準備する
pwsh -File eng/engine.ps1 webgpu setup

# HTML・WASM・WGSL・Contentを含む新しい配信directoryを生成する
pwsh -File eng/engine.ps1 project publish --path src/Samples.GravityGate --target webgpu
```

成功時に`site`の絶対pathとpreviewコマンドを表示する。出力の指定は`--output artifacts/webgpu/MyBuild`。既存directoryを上書きしない。非対応ゲームは`WEBGPU_PROFILE_UNSUPPORTED`で停止する。現行Console用の任意ゲーム、Ocean／VFX制作Sourceをそのまま公開する機能は未実装。

```powershell
# publishが表示したsiteを指定。Nodeは配布サイトには不要
node eng/webgpu-preview.cjs artifacts/webgpu/MyBuild/site
```

`http://127.0.0.1:8095/`をChrome等のWebGPU対応Browserで開く。WASMを`file://`で開かない。previewはlocalhostに限定し、WASM／JSのMIMEを指定する。第3引数でport、第4引数で`/play/`等のbase pathを選べる。公開Hostには`site`の全ファイルを配置し、HTTPSと同じMIMEを用意する。今回の実行確認はlocalhostであり、外部HTTPS配信は未検証。

ゲームは開始→左右キー／A・Dまたは左右ボタン→Space／門ボタンで操作する。緑の床がゴール。保存と読込はasset hash別のlocalStorageに置く。visibilityとblurで入力を解除する。明示リセットは入力記録も空にする。動作診断は`?verify`で保存復元、replay、失敗保持、実行後のリセット、resize、GPU validationと短いGPU計測を行う。`?verify&dispose`は最後にNativeとGPU資源を回収する。

## 固定Runtime・依存

`eng/webgpu-toolchain.json`とBrowser project／profile別lockで固定する。.NET SDKは既存10.0.401を使用し、Windowsのglobal.jsonを変更しない。

|工具|固定値|
|---|---|
|NativeAOT方式|実験版NativeAOT-LLVM、`browser-wasm`|
|ILCompiler／win-x64 compiler package|`10.0.0-rc.1.26357.1`|
|feed|dotnet-experimentalとnuget.org|
|Emscripten|3.1.56|
|emsdk commit|`ca7b40ae222a2d8763b6ac845388744b0e57cfb7`|
|Slang|既存2026.19、開発PCだけで実行|

NativeAOT-LLVMの専用packageを使う。[公式のBuild方法](https://github.com/dotnet/runtimelab/blob/feature/NativeAOT-LLVM/docs/using-nativeaot/compiling.md)に従い、`PublishTrimmed`／`SelfContained`とLLVM packageのtargetsでnative codeを生成する。Mono WASM AOTやWindows `PublishAot`のRID変更による実装とは扱わない。GC、JSON、Int128とゲームの実行をNative WASMで確認する。

Native restoreは`RuntimeIdentifier=browser-wasm`をMSBuild propertyにも渡す。`dotnet restore -r`だけでは条件付きLLVM PackageReferenceが選択されない。NativeとCoreCLR Cook toolは別lockを使い、既存Windowsの`packages.lock.json`を更新しない。bootstrapは固定archiveのSHA256を検査する。SDK／Emscripten／compiler packageの版不一致はpublish前に拒否する。

## Runtime境界

Browser assemblyは`Engine.Gameplay`／`Engine.Core`とゲームmoduleに依存する。Win32／Vulkan／Roslyn、OS audio、子ProcessをBrowser runtimeへ含めない。Prefab JSONとasset hashをfetchしてC ABIへ渡し、moduleのOS File読取入口を呼ばない。

`JobScheduler.CreateInline()`はcaller上の1実行laneで、worker Threadを作らない。既存のworker constructorは変更しない。依存順、例外、失敗子のskipと独立Jobのdrainを保ち、WorkerCountは分割利用との互換を保つ1とする。

C ABIはUTF-8入力／返却テキストを1MiBへ制限し、エラーを0と`engine_error`で返す。返却テキストは次のテキスト返却まで有効、frameは次の更新／disposeまで有効。候補init／テキストの割当を完了してから旧所有を交換する。保存の失敗はlocalStorageの旧保存を残す。入力記録は既存GameSessionの4096Tick／16384 raw packet上限を維持し、4096Tickでpauseする。一般の長時間ゲーム用recordingは後続工程。

更新は固定60Hz。JSは1frameに最大6Tick、batched instance packetはheader4float＋最大32instance、1instance160bytes。数値物理は既存Q32.32で、float変換は描画packetだけに用いる。JSがゲーム物理を再実装する構成にはしない。

## Shaderと描画

Forward頂点・Fragment、HDR Fragment、凍結Bloom Compose、Tone Compute、Present頂点・Fragmentの7entryを事前Cookする。Bloom fixtureはWGSL／ABIの確認用で、Browser SceneのBloom実行には接続しない。

Web専用Cookerは共通Slang／型付きIRを受け、Push Constantをgroup0 binding31のUniformへloweringする。Vertex location、field offset、resource種類・数、workgroupを検査する。Web reflectionに基づく32byte mesh、160byte instance、208byte frame uniformを用いる。既存SPIR-V guard／compilerとVulkan cacheを変更しない。

Slangが出すNaN／Infの定数bitcastはWGSL creation-time evaluationに拒否されるため、非有限bit payloadだけをユーザー関数で実行時bitcastへloweringする。finite／negative zeroはそのまま。異常値guardを削除しない。output recipeをcache keyへ含め、raw Slang WGSL hashと最終WGSL hashを別記録する。

RendererはHDR `rgba16float`、object ID `r32uint`、`depth24plus`、Tone `rgba8unorm`を所有する。Forward→Tone Compute→PresentをGPU内で実行し、通常frameのpixel readbackは0。Pipelineは初回async作成して再利用する。Canvas resizeでsize依存textureだけ交換し、終了で全Buffer／Texture／Deviceを回収する。device lossは停止・理由表示までで、自動再作成は未実装。

対応はMesh／instance、texture、depth、HDR Forward、Compute Tone、Canvas、keyboard／touch、保存復元。Shadow、Bloom実行、Compute Geometry、History／Motion／透明Temporal、海／大気、Web Audio／gamepad、汎用Game moduleは未実装。textureは初期white textureで、一般のglTF material／texture importerは未実装。manifestの`features`／`unimplemented`を確認し、非対応機能を暗黙に落とした全engine対応と呼ばない。

## DLLだけを参照するBrowser SDK

```powershell
# Source checkoutで固定ShaderとエンジンILを配布する
pwsh -File eng/engine.ps1 webgpu sdk build

# 表示されたSDKをEngineBrowserSdkとして置いた配布先の例
pwsh -File ./EngineBrowserSdk/new-game.ps1 -Path ./MyBrowserGame
pwsh -File ./EngineBrowserSdk/build-game.ps1 -Project ./MyBrowserGame -EmsdkRoot <emsdk-directory>
```

`gravity-gate-webgpu-v1`の独立profile。既存Windows binary SDKのRIDやguardを変更しない。`Engine.Core.dll`、`Engine.Gameplay.dll`、`Engine.Gameplay.Browser.Runtime.dll`の3IL DLLと、7Shaderの固定WGSL、Renderer／Host JS、meshes、Content、LLVM packageのlocal feedを配布する。ゲーム側は`GravityGateModule.cs`とC ABI glueの`BrowserExports.cs`をCompileし、エンジンC#とSlangを必要としない。NativeAOTの最終whole-program compile／linkは残る。

`BrowserGame`のmoduleは`IGameModule`で注入し、固定ゲーム結合を最終game assembly側へ移した。初期packet／TemplateはGravityGateの1sphere／box形式に限定する。任意Console game、任意Shaderの再制作を独立SDKで扱う機能とは区別する。

SDKはpublication所有のILとSource入力hash、siteの完全payloadを照合して生成する。`browser-sdk.json`の全payload path／bytes／SHA256を、生成ゲームの`browser-game.json`とMSBuild propertyから固定する。wrapperとMSBuildはDLL改変・追加payload・binding不一致を拒否する。SDK／ゲーム／出力の重複とredirect祖先を拒否する。ContentのC#、SDK参照SourceをCompileに入れない。初回は新しいcacheへSDK内packageだけをrestoreし、次から別profile lockを使う。SDK10.0.401／Emscripten3.1.56は外部prerequisiteで、配布wrapperはdownloadしない。

`sources/`はAI／人間向けにCore／Gameplay／Browser Runtime、描画APIとShader Sourceを含める。専用`source-manifest.json`を持ち、DLL／WASMの代わりとしてCompileしない。描画APIの参照Sourceがあることは、そのAPI全部をBrowser SDKで実行できることを保証しない。

## Build cacheと証拠

cache keyはsource＋include closure、entry／stage、compiler distribution、target／profile／Binding ABI、options／output recipeを含む。manifestとWGSL／reflection hash、世代を確認し、破損／古いcacheを拒否する。失敗候補が旧成功世代を上書きしない。Uniform値はCook inputに入らない。

Slang CLIを既定のfallbackとし、`pwsh -File eng/engine.ps1 webgpu shader-setup`で既存C++工具からnative bridgeを作るとpublishがAPI経路を選ぶ。bridgeがないPCでもCLIで公開できる。APIは1cookerで複数entryを処理し、global session／最大8moduleを再利用、64新closureごとに回収する。bridge、compile時header、固定distributionとoptionsをidentityに含める。SlangへのProcess起動は0で、Compile／frontend load／link／emissionを別計数する。`.slang-module`の永続化、Vulkan EditorへのAPI service接続、debounceは未実装。

`build-receipt.json`に工具版、Source revision／dirty、代表Source hash、時間を保存する。`shader-build.json`に実Compile／Process数とcache状態、`webgpu-payload.json`にsite内の相対path・bytes・SHA256を保存する。新しい静的outputをstageから移動するため、配信receiptのpathも相対にする。

WGSL emission／ABI検査の成功、BrowserのShader validation、Pipeline作成、描画、操作、GPU計測を区別する。GPU診断はoptional `timestamp-query`で10warmup＋60frame。Pass timestamp合計でqueue gap／map latency／Browser compositorを含まない。logical bytesはBufferとTextureの論理サイズで、driver実確保量ではない。短い結果を安定60FPSの認証にしない。

実装結果・失敗原本と後続工程は[進捗](../plans/webgpu-browser-progress.md)、全体設計は[計画](../plans/webgpu-browser-build-plan.md)を参照する。
