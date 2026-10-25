# G7 共通Game HostのSDK統合

2026-10-21着手。[共通Host](instant-game-game-host-progress.md)を通常binary SDKへ接続する。`scene-host`／schema31、3game source、既存scene-window familyの11公開assemblyを使う。[公開契約](../spec/scene-host-sdk-v1.md)。

通常入口から新しいSDKを出し、エンジンソースを持たない消費環境へmanifest対象payloadだけをコピーする。CoreCLR／NativeAOTごとに空のNuGet cache／CLI homeを用意し、同梱feedから生成・Buildする。

配布DLLのCPU46条件、生成ゲームの実Windowで各180Present・138更新／最終126tick、入力一度消費／Pause・focus復帰、file保存再開・不正保持、近遠／マウス回転移動と全回収を確認する。旧29templateの生成互換とdescriptor拒否も確認する。

成果物・失敗原本は `artifacts/instant-game-host-sdk-20261021`。出力済みSDKは変更せず、実行結果と補足はcheckout側へ記録する。Web側は既存の描画専用Hostと新共通Hostの接続、固定NativeAOT-LLVM／Emscripten工具の準備を含む別の単位で継続する。Hot Reload・Light／LOD／Audio等と49カテゴリ全体は未完了。

## 出力と互換性

通常入口から出力したSDKは `artifacts/instant-game-host-sdk-20261021/EngineSdk-v1`。30profile／653payload・参照Source2255file。manifest SHA256は `f12741e11e5c799c194c3bfedd7373c7ef8f6344b68c51b2b7a289c3b1fd0666`。API／保存形式の追加変更はなく、前段階のHost APIを生成器と通常配布へ接続した。

export証拠は `artifacts/binary-sdk-export/8fcd0dfefba24940863d9f4637d6a672`、入口ログは `export-v1.log`。Gravity／Physicsの両設定、Scene／Scene WindowのCore設定の6閉包と生成器をBuildし、各警告0・error0。Scene／Scene WindowのNative用ILは対応する受理済み製品を再利用した。NativeAOTゲームの全体ILC／linkはこの後に別途実行する。

G6 SDK-v3とのScene Window DLL比較では、Gameplay／Platform.WindowsがHost APIを含み、Assets／Sceneも新しい参照閉包により異なる。各runtimeの他11DLLは同byte。CPU検証はDevelopmentの新依存を含むPhysics familyの実配布DLL、Window検証はScene Window familyの実配布DLLを使った。

`generator-compat-v1/report.json`で旧29templateの全264生成file（Content含む）をG6 SDK-v3の生成器と比較し、全byte一致を確認した。新descriptorのid／Source／overlay／serializer／Content／factoryの不正6件はgame file0で拒否。比較に使用した現生成器DLL閉包とSDK内toolのhashもcompletionで照合した。旧29gameを今回すべて再Buildした認証ではない。

## Sourceなし・独立した空cache

消費環境は `C:/Users/tiger/AppData/Local/Temp/lh7-539a9d59`。`S/`へmanifest対象のbinary payloadだけをコピーし、engineの`src/`／参照用`sources/`を置いていない。`G/host-coreclr`／`G/host-nativeaot`に別gameを生成し、`P/`のNuGet cacheと`H/`のCLI homeをruntimeごとに空から開始した。

CoreCLRは8package、NativeAOTは13packageを同梱local feedだけからRestore。project.assetsのpackage folderは各game専用1個だけで、nupkg metadataの取得元も消費SDKのpackagesに一致した。固定.NETと既存MSVCは外部工具として使用する。

全10command（生成・Build・Window・Compile列・解決DLL列×2）はexit0。各gameのCompile列はHostGame／Png／Programの3fileだけ、Engine ProjectReference0／engineRoot空。11engine assemblyの解決先は消費SDK内のruntime別DLL。CoreCLR製品へコピーされたDLLとSDK payload、生成fileのpinとhashもcompletionで再照合した。NativeAOTはエンジンC#の再Compileをせず、game＋engine ILを全体ILC／linkした。

## CPUと実Window

`cpu-core-v1`／`cpu-native-v1`で配布DLLに対する各46条件を実行した。30／60／144Hz表示で同じ128tickと入力一度消費、0step入力保留／pointer順序、catchup上限、Pause／focus／最小化、失敗commit境界と明示復旧、thread／再入／Dispose、旧Development時計の互換を確認した。fixture C#1file・Engine ProjectReference0。CPU結果2組は全byte一致。

`consumer-v1/report.json`の生成ゲームは両runtimeとも次の結果。

|項目|各runtimeの結果|
|---|---|
|表示／固定更新|180Present／138更新、途中復元で12tick巻き戻り、最終tick126|
|0／複数更新|102／54frame。明示192000Hz時計、停止6frameとcatchup cap1frame|
|入力と状態|実HWND Space4回・Score4／Impulse、P停止・復帰、実focus喪失1回・復帰|
|保存|F5でfile保存・F9で読み戻し、byte一致。不正保存1件拒否・受理済みstate保持|
|Camera|近・中・遠、右dragの方向変化とD移動8frame、12pose、F10終了|
|通常画像転送|readback0／CPU画像転送0。診断PNGは明示captureのみ|
|回収|renderer1342/1342、presenter23/23、NT handle9/9、Font5369/5369、live／allocation0|

入力はWindow adapterへの同期messageで確認した。self-testは明示時刻列で実GPU／Windowを駆動する。人の物理device操作、実時間60FPS、全GPU frameの性能は今回認証していない。通常試遊の実Stopwatch経路と自己テストの明示時計を区別する。

保存13組＋trace1組＋Font集計1組の計15組は両runtimeで全byte一致。PNG11組も全byte一致。`completion.json`に配布製品・生成file・CPU・Window・比較・目視・source hashをまとめた。

## 見た目・修正・残務

`visual-review.json`で実1920×1080のCoreCLR近景／マウス移動、NativeAOT遠景を確認した。同じShader／材質／光・露出・Sceneで、Cameraとsimulation時刻を進めている。両runtimeの対応PNG11組も同byte。3形状とHUDは近遠で見える。shadowを無効にした機能確認例なので接触の奥行きは弱く、写実の材質・接触光や海の参考品質は受理していない。

生成器は独立したschema31分岐と事前検証を追加し、他templateの分岐を維持した。HostGameへ生成例の明示factoryを加えた。前段階で修正したPNGのnative寸法、checkpointと撮影stateの別名、file復元、focus待機／thread接続解除・同期snapshotを引き継いだ。検証helperのG6固有条件と試遊引数は実行前の確認でHost用に変更した。最終export・両gameの実行は最初の製品で通った。

試遊は `pwsh -File eng/play-host-sdk.ps1`、Nativeは `-Runtime NativeAOT`。このscriptは検証済み生成製品を起動し、新しい出力先を作る。Space／P／F5・F9、右drag／WASD・QE、F10を使う。

次はWeb Host／WASM・Input／Audio接続と公開。今回のschema31はWindows x64用であり、Web版を作った認証ではない。Hot Reload、Light／LOD／Audio、既存全templateの新Host移行、全game ownerのcheckpointなどは[49カテゴリ](instant-game-capability-roadmap.md)で継続する。
