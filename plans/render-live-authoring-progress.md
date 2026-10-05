# C#描画制作のHot Reloadと編集確認の短縮

2026-10-05の「ホットリロードにも対応して、編集後のビルド確認が一瞬で終わるように」の依頼で実装した。現在の描画制作を対象に、常駐Roslynでゲーム側C#だけをCompileし、公開Scene／Shader／Passの候補を同じウィンドウへ反映する。[契約・独自Module例](../spec/render-live-authoring-v1.md)を参照。

## 起動

```powershell
eng/engine.ps1 render showcase --watch --output artifacts/graphics-showcase/live-my-run
```

既定では`GraphicsShowcaseScene.cs`、`GraphicsShowcasePipeline.cs`、`AureoleLiveModule.cs`の保存を監視する。Shader式・材質・Geometry・Light・Pass構成を標準C#の公開APIで編集できる。独自Sourceは`--live-source <manifest.json>`で登録する。`Space`でアニメーションpause、`C`でCapture、`Esc`で終了する。

編集後のRestore／MSBuild／エンジン再ビルドとproducer／consumer再起動を省く。変更fileだけSyntaxTreeを置換し、同bytesは再Parse／Emitを省く。新しいfieldやmethodにも対応する全Emit＋別collectible ALCの候補交換であり、`MetadataUpdater`によるIL delta更新ではない。開発用Compilerは独立したCoreCLR projectに置き、通常Showcase／Shippingへ依存を追加しない。

`live-compile.json`と標準エラーへC#検査結果を先に出し、GPU候補検査と画面反映の完了を待たずに成功／失敗・File／Line／Columnを確認できる。全工程は`live.json`へ記録する。

## 実測

Windows x64／CoreCLR／RTX 4070、1920×1080のAUREOLE、固定animation time 0、既存Shader／driver Cacheを使用した短い編集session。現行実装の最終測定は`artifacts/live-render/integration-v4/gpu/live.json`。

|編集|C# Compile|候補準備・交換|変更後の最初の実Presentまで|
|---|---:|---:|---:|
|材質の発光色|99.356ms|651.042ms|681.463ms|
|CacheにあるShader式|93.423ms|613.021ms|630.941ms|
|元のScene／Shaderへ戻す|87.892ms|518.500ms|539.927ms|
|不正なC#|66.054ms|67.117msで拒否|旧表示を保持|
|Resource予算違反|74.190ms|193.937msで拒否|旧表示を保持|
|GPU NaNを生成する候補|88.045ms|584.381msで拒否|旧表示を保持|

候補時間にはconstructor、Job、Renderer、GPU診断、共有接続、旧資源回収を含む。Compile時間はconstructorを含まない。Presentまでの時間に100ms poll／150ms debounceの待ちとファイル保存の時間は含まない。全コード規模の最大値や性能保証ではなく、このSceneの編集確認である。初回はRoslynの準備なども必要で、最終runのfirst Presentは3.790秒、初回CLIのBuildは別区間。

材質編集はCook／Slang起動0。最終runは全Shader候補がCache hitし、工具の全byte検証はsession全体で1回。最初の未保存Shader編集（`integration-v1`）では変更したMaterial／G-buffer製品2件だけがCook対象となり、それぞれの通常Cook recipeによりSlangを計7回起動した。新しいShaderの初回Cook／driver Compileまで常に一瞬とはしない。

## GPU候補検査の短縮

候補の実Draw後に、抽出HDRと全作者Pass出力の**全float**を有限性検査する。初回のmapped GPU stagingを細かくCPUで読む実装は候補検査約13〜14秒、再利用CPU scratchへのbulk copyでも約1.8〜2.6秒だった。

固定の開発診断Computeを追加し、IEEE-754 exponent bitsでNaN／±Infinityを検出する。全出力を1 Submitで走査し、異常の有無と最初の不良Resource indexを16BのDEVICE_LOCAL flagへ集約する。CPUへ戻すのは16Bだけ。既存全値CPU診断APIは参照用として残す。Descriptor／Pipeline／stagingを再利用し、候補のframe／Historyを再advanceしない。

最終runの候補Draw＋GPU診断は約34〜40ms。`integration-v3-fixed`では正常候補とGPU NaN候補について全値CPU参照と同じ判定・同じResource IDを確認した。通常表示はこの診断を呼ばず、画像readback／CPU画像転送0を維持する。必要時Captureは別途画像を取得する。

## 確認した動作

`eng/verify-render-live.ps1 -OutputDirectory <new>`はCompilerの12検査を行う。`-Gpu`を付けるとSourceをrun内へコピーし、制作Source原本を変更せず実編集する。`-FiniteReference`はGPU診断と全値CPU参照の照合を追加する。

- 最終`integration-v4`: Compiler12／GPU script16検査、実Present117回。初回C#、field追加、同bytes再Emit省略、syntax／constructor失敗と復旧、ALC回収を確認。
- 材質と型付きShader式によるGPU画素変更、syntax／Resource予算／実GPU NaNの拒否、元の構成へ戻した全PNG byte一致。
- 同じproducer PID／consumer PID／HWND、同じSwapchainで共有3 slotを交換。新slotのimportが成功するまで旧connectionを保持する実装。import途中失敗の専用GPU故障注入は今回未実施。
- 正常producer4 Rendererは各Created495／Destroyed495、GPU拒否candidateは483／483、discovery76／76、consumer59／59。全live／allocation0。
- 共有export各9／9、process handle各1／1、consumer NT36／36。正常／失敗の6 Module contextは終了後live0。
- `integration-v3-fixed`: Compiler12／GPU script17検査。GPU reductionと全値CPU参照の一致、各candidateの16B readback。
- 最終ユーザー向けCLI `cli-final`: `--watch --frames 8 --fixed-time 0`はRestore／Buildを省略して正常終了。既定3Source、実Present8回、GPU PNG全bytes一致、producer／consumerとModule context回収を確認。

失敗・中間runも保持する。`first-gpu`はBuildIdentityがSHA-256形式でないためFrame拒否、`second-gpu`は終了監査が呼出し元stackに残るALC参照を含んだためexit1だった。Identity形式を修正し、hostの実行stackを抜けてから回収を監査することで最終runは正常終了した。`integration-v1`／`v2`はCPU診断が遅い実装、`integration-v3`は追加観測値のulong／long変換のBuild失敗。いずれも最終実装の成功として扱わない。

## 対応範囲と次の工程

現在はWindows／CoreCLRの描画制作host。hostのアニメーション時間は保持するが、Module内の任意fieldはconstructorから再生成し、新RendererのHistoryはcold。ゲーム全体のSimState／Physicsを保つ一般C# Reload、既存DebugConsole／SDKへのこのwatcher接続、非同期Cook／GPU候補準備、未保存の大量Shader編集、長期sessionのログ・Cook容量、他Target／NativeAOT上の動的Compile、長時間60FPSは未確認。

次はこのModule／診断契約をConsoleの制作Jobへ接続し、一般ゲームの状態移行と描画候補の交換を分けて設計する。値だけの変更を既存Rendererへ安全に適用する経路と、非同期候補準備は後続の短縮候補。今回の主要経路確認を、全旧回帰・fresh clone／CI・正式保存点受入とは区別する。

Cook後Package／InspectのShader Nodeは既存のcanonical IRによりC#位置が`<shader-asset>:0`となる。Cacheが旧file／lineへ誤帰属させる問題は見つからず、C# CompilerとCook前／Compile失敗の診断は現在位置を使う。Cook後の現在SourceMap復元はLLM向け診断の後続項目に残す。
