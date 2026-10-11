# WebGPU初期公開ビルドの実装結果

2026-10-10、`codex/webgpu`。Windows CoreCLR／Vulkanの既定を維持し、GravityGateの同じC#ゲーム処理をNativeAOT-LLVMのWASMへCompileしてWebGPU描画する初期profileを追加した。Source公開と、3つのengine IL DLLを参照する独立Browser SDKの両方を実行確認した。[操作と配布境界](../spec/webgpu-browser-profile-v1.md)／[全体計画](webgpu-browser-build-plan.md)。

## 実装

- Browser Host：共有GameSession、Q32.32物理とInputRouter、source-generated JSON保存、1MiB C ABI、fixed Tick、batched frame packet、keyboard／touch、localStorage、reset／resizeと終了。
- Browser Runtime DLL：IGameModuleを注入する`Engine.Gameplay.Browser.Runtime`。ゲームmoduleとC ABI exportsは最終game assembly側。エンジンSourceをCompileしない独立SDKのIL境界を作った。
- WebGPU Renderer：既存Forward／HDRのSlangを再利用し、Web用Vertex／Uniform ABI、HDR／ID／Depth、Compute Tone、Presentを接続。GPU資源を所有・回収し、通常pixel readbackを行わない。
- Shader Cook：Target別manifest／source map、source／include／compiler distribution／ABI／recipeの永続cacheと候補世代。Native Slang APIは最大8module再利用と64新closureごとの回収、Process起動0。CLI fallbackと旧Vulkan compiler／guardを維持。
- CLI：`webgpu setup`、`project publish --path src/Samples.GravityGate --target webgpu`、任意`webgpu shader-setup`、`webgpu sdk build`。新規directoryだけへ生成し、base path／WASM MIMEに対応するlocalhost previewを添付。
- Browser SDK：3engine IL、固定7WGSL、JS／meshes／Content、LLVM local package feed、manifest binding、ゲーム生成／公開wrapper。AI参照Sourceとそのmanifestを別に持つ。

## 検証と原本

|対象|結果と今回の範囲|
|---|---|
|共有ゲームCoreCLR|`artifacts/webgpu-runtime/coreclr-v3/coreclr.json`。60Tick→save→20Tick、restore／replay完全一致、不正schema保持、実行後reset／save、inline依存失敗／独立drain／再利用passed|
|既存Windows worker経路|`artifacts/webgpu-runtime/jobs-report.json`。既存Job Probe199項目passed。新inlineはthread0／execution lane1で既存の分割利用に対応|
|Shader host最終|`artifacts/webgpu-shaders/verify-native-v3/report.json`、82項目passed、Build警告0／error0。CLI／APIの7WGSLは改行正規化後に全byte一致。ABI検査、Source／include更新、旧候補保持、cache破損、module回収／再利用を限定確認|
|実NativeAOT WASM|Source `publication-v7/runtime-validation`、SDK `game-publication-v3/runtime-validation`。CoreCLRとの全state／save一致、reset／不正save保持／dispose passed|
|Source実Browser|`artifacts/webgpu/publication-v8/browser-validation/report.json`。Chrome／Intel gen-12lp、7Shader validation errors0、Forward／Tone／Present actual pipelines、74Draw、save／restore／replay／reset／resize passed、通常pixel readback0|
|SDK実Browser|`artifacts/webgpu-sdk/game-publication-v3/browser-validation`。同7Shaderと74Draw、base path `/game/`、同機能passed。disposeで12資源回収、所有0／logical bytes0、errors0|
|SDK Compile境界|`compile-inputs.json`と`boundary-checks.json`。ProjectReference0、Compileはgame内のみ、Contentの故意の不正C#は除外。ILC参照はSDK libのCore／Gameplay／Browser.Runtime。DLL改変／追加payload／重複出力を拒否、元SDK復元後accepted|
|公開CLI／SDK|Source v8と公開`webgpu sdk build`→SDK-v4、省略形のゲーム生成／公開。初回SDK-v2は新NuGet cacheへlocal feedだけでrestore／publish。既存Windows lockは更新しない|

最終SDK-v4から生成した`Game-v4`も、省略形wrapperでNativeAOT公開し、`game-publication-v4/runtime-validation/nativeaot-wasm.json`でCoreCLRとの一致を確認した。Chromeの最終`browser-validation/report.json`は7Shaderエラー0、74Draw、save／restore／replay／reset／resize passed。通常画面の開始・Rightキー保持・門切替・一時停止・保存・resetのTick0・読込のTick277／門開は`manual.json`へ、実描画は`preview.png`へ保存した。

終了整理で初期SDK-v1／v2、検証専用Shader cache、スキル検証依存、一時的な旧default lockを削除し、約98.86MiBを回収した。最終SDK-v4、独立境界確認済みSDK-v3、公開site、失敗と成功の原本、再ビルド用の固定工具／通常cacheは残す。削除対象は`artifacts/webgpu/cleanup.json`へ記録した。ビルドスキルの公式quick validationもpassed。

Source v7はNative APIの7Compile／4frontend load／7link／7emission、Slang Process起動0。v8は全7cache hit、Compile／frontend／link／Process各0。v8のwarm公開全体4,667.8295ms、RuntimeとWGSLを再利用した結果で、cold NativeAOT速度ではない。v7はRuntime DLL分離によりAOTを再生成して約17秒。

Native Slangの代表4Compileは35.8〜60.2ms、CLI約234〜253ms。各単発で、service初回準備324.614msとdistribution hashは別計測。warm Cook20〜39msもcache検査を含む。恒常的な倍率／p95短縮やWindows Editor全体の高速化と呼ばない。

最終SourceとSDK-v3のWASMは各2,886,160bytes、JS88,905bytes。Browserの1250×750、10warmup＋60frameのGPU timestampはPass合計中央値／p95とも1.048576ms。Forward中央値.327680、Tone.458752、Present.262144ms。SDK runも同中央値。時刻量子化と短い固定Scene、Tone外れ値を含む全sampleを原本へ保存する。queue／map／compositor、C# Tick費用、長期60FPSを認証しない。

論理GPU所有は12Buffer／Textureで18,764,216bytes、query用buffer込みpeak18,764,312bytes。driver実確保量ではない。size依存4textureを73%幅→元幅へ再作成し、通常描画からGPU timestamp診断を分けた。

## 失敗と修正

1. Native restoreで`-r browser-wasm`だけを指定した最初の公開は、条件付きLLVM packageが選ばれずentry rootで失敗。MSBuildの`RuntimeIdentifier`も明示するよう修正。初期失敗stageを保持。
2. 初回Shader emission／ABI検査はpassedでも、実ChromeがBloom fixtureの定数NaN bitcastを拒否した。`artifacts/webgpu/browser-v4-failed/errors.json`を保持。NaN／Infの正確なpayloadをruntime user-functionへloweringし、guardを維持、recipe／raw output hashを更新。修正版7Shaderを実Browser受理確認した。
3. レビューでreset後の旧入力tape、戻せない巨大saveの上書き、文字列旧bufferの早期freeを発見。empty session候補への交換、同1MiB上限、割当完了後の交換を追加し、CoreCLR／WASM／Browserで対象確認した。
4. inlineのWorkerCount0は既存physicsの分割に適さないためcaller lane1へ変更。既存worker constructorは維持し、199CPU確認passed。
5. SDK exportで古いsiteと現binを混ぜないようpublication所有ILと完全payload／Source hashを追加。ContentとAI SourceのCompile混入、出力重複、redirectを拒否する。

## 残る工程

初期成果はGravityGate profile。汎用Game／Vulkan Composer／Target Catalog全体の共通化、Shadow／Bloom実行／Compute Geometry、History／Motion／透明Temporal、Ocean／大気、Web Audio／gamepad／device loss recovery、一般glTF loader、長時間入力記録は未実装。`.slang-module`永続化、Vulkan Editorの常駐service接続、debounceも後続。

外部HTTPSでの配信、他Browser／mobile／GPU、Vulkanとの同Camera pixel比較、全root Buildや安定60FPSを今回の合格に含めない。次は対象ゲームのprofileを広げ、共通描画宣言からPass／resourceをloweringする境界とShadow／Bloomを個別に実装する。成功済み全suiteを繰り返さず、追加機能の確認に絞る。
