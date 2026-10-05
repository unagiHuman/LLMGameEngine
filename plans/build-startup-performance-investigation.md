# CoreCLRビルドと描画起動の短縮

2026-10-05追加の[Hot Reload](render-live-authoring-progress.md)は、起動後の編集に常駐Compilerを使い、Restore／MSBuild／host再起動を省く。初回起動の下記Cacheと併用し、C#確認約66〜99ms、Cache有の変更後実Present約0.54〜0.68秒を実Sceneで確認した。

2026-10-05の「CoreCLRなのに時間がかかる。もう少し早くならないか検討」と、続く「実装よろしく」の依頼。先に調査し、その後に下記4項目を実装した。調査時の記録は履歴として残す。Shader品質と描画構成は変更していない。

## Vulkan初期化の追加短縮

続く「その初期化の待ち時間は削減できるか」の依頼で、Renderer内の工程と各`vkCreate*Pipelines`を計測した。`artifacts/renderer-startup/profile-v1/scene.json`ではRenderer7.318秒のうちrender-pipeline7.148秒、Compute Pipeline生成16件の合計7.032秒、Graphics7件の合計0.158秒だった。大部分はCook後のSPIR-VをdriverがPipelineへ変換する処理で、IBL BakeやC# Buildとは別の待ち時間である。工程時間と、その内側の個別Pipeline時間は重複するため加算しない。

Graphics／Computeへ共通の`VkPipelineCache`を渡し、Device／driver依存のopaqueデータを次のプロセスへ保存する任意機能を実装した。[公開契約](../spec/vulkan-pipeline-cache-v1.md)に従い、従来のRenderer呼出しは無効のまま、Showcaseは既定で`.cache/vulkan-pipeline-v1`を利用する。Pass、Shader式、画質設定は変更していない。

同Source比較の`artifacts/renderer-startup/verification-v1/report.json`は5 caseすべてpassed。同じSourceと19件の検査済みShader製品を使う別プロセスで比較した。first Presentはアプリ内Stopwatchで、CLI準備を含まない。

|Driver Cache条件|Renderer構築|first Present|読み込んだpayload|
|---|---:|---:|---:|
|無効|8.390秒|10.960秒|0|
|初回生成|8.140秒|10.614秒|0|
|別プロセス再利用|0.305秒|2.877秒|2,598,848 bytes|
|破損を拒否して再生成|8.845秒|11.491秒|0|
|修復後の別プロセス再利用|0.278秒|2.832秒|2,598,851 bytes|

無効との同Source比較でRenderer構築は約96%、first Presentは約74%短縮した。warmのCompute生成合計は約120ms、Graphics合計は約9ms。`ce3e…`のComputeは調査runの3.309秒からwarmの約26msへ短縮した。読み込んだbyte数は各Pipelineのdriver cache hitや全VRAM容量を表すものではない。

全5 caseで1920×1080描画／1440×810子窓実Present8回、1920×1080 PNGの全bytes一致、通常画像readback／CPU画像転送0を維持した。Cacheありproducer469／469（無効468／468）、consumer23／23・discovery76／76、live／allocation0、NT export／import各9／9、process handle1／1の正常回収を確認した。破損caseは`DRIVER_CACHE_DATA`・loaded0を記録して再保存し、次のプロセスで再利用した。

通常CLIの既定directoryも`artifacts/renderer-startup/default-v1/report.json`でpassed。試験で生成したblobを既定directoryへ置き、通常コードで再検査して読み込んだ。Renderer0.275秒、first Present2.790秒、Shader disk hit19／Slang0、driver payload2,598,851 bytes、同じPNGと正常GPU／NT／process handle回収を確認した。変更なしCLI準備は約0.43秒だった。

独立レビューで、native Cache作成の非Success時は出力handleが未定義になる仕様を確認し、このエラー分岐でhandleをDestroyせず初期値へ戻すよう修正した。成功したhandleだけを回収する。修正後のCoreCLR Buildはwarning／error0、最終`default-v2/report.json`はRenderer0.275秒／first Present2.794秒、同一PNG、Shader19 hit／Slang0と正常GPU／NT／process handle回収を確認した。5 caseの比較はこの防御修正前の記録で、修正後は通常既定Cacheの再起動だけを追加確認した。修正後初回CLI準備11.511秒はSource変更によるBuildを含み、アプリ内first Presentには含めない。

途中確認の`cache-cold-v1`／`cache-warm-v1`はRenderer9.175→0.374秒、first Present11.684→2.898秒だった。上表の同Source比較を主結果とし、これらと旧Shader Cache測定は履歴として残す。今回の確認はWindows x64／CoreCLR／RTX 4070 Laptop GPU。NativeAOT、他Device／Target、長期60FPS、全旧回帰、CI、正式保存点を追加認証していない。確認入口はGPU専用の`eng/verify-renderer-startup.ps1 -OutputDirectory <new> [-CompareUncached]`。

## Shader CookとCLIの短縮

1. Post／Material／G-buffer／G-buffer LightingのCook済みowned製品をディスクへ保存し、別プロセスでも依存key一致時に再利用する。hitでも既存PackageのIR／生成Source／hash／Reflection／SPIR-V検査を行い、壊れたentryは再Cookする。
2. 永続Cacheを有効にしたJobでは工具の全bytes検証を1回にまとめ、manifest／archive／installed工具のread-lockを`Dispose`まで保持する。従来の2引数Cookerは従来動作を維持する。[公開契約](../spec/shader-cook-cache-v1.md)を参照。
3. CLIの入力と製品の全bytesをreceiptで照合し、一致時だけRestore／Buildを省略する。Showcase／Render／Pipeline／ShaderのCLIが安定した製品と共通Build lockを使う。miss時はtimestampだけで古い製品を承認しないよう`--no-incremental`でBuildする。
4. Showcaseを小さな`Engine.GraphicsShowcase`実行projectへ分離した。Scene／Pipeline／表示helperの5 Sourceを共有し、大型Probeの検査群を通常起動でCompileしない。基盤assemblyの変更時は再Buildする。

`artifacts/build-startup/verification-v2/report.json`はpassed。Windows x64／CoreCLR／RTX 4070 Laptop GPUで、同じSceneを固定アニメーション時刻0の別プロセスで比較した。producerは1920×1080で描画し、consumerの1440×810子窓へ各8回実Presentした。下表のfirst Presentはアプリ内Stopwatchで、CLI準備やPowerShell起動を含まない。

|条件|first Present|Cook／Slang起動|工具検証／disk hit|
|---|---:|---:|---:|
|永続Cache無効・従来検証|40.242秒|19／29|19／0|
|永続Cache初回・Job検証共有|29.935秒|19／29|1／0|
|別プロセス再起動・Cacheあり|12.584秒|0／0|1／19|

変更なしのCoreCLR CLI準備は約0.3〜0.5秒でRestore／Buildとも0回。GPU cached runのreceiptでは0.427秒。CLI起動から8 Present・正常終了までのwall timeは、従来42.155秒、初回32.127秒、cached14.606秒だった。

3 runの実GPU PNGは全bytes一致。PNG headerでも1920×1080を確認し、子窓のPresent寸法と分ける。各producer468／468、consumer23／23・discovery76／76の生成／回収、live／allocation 0、NT export／import各9／9、process handle1／1を確認した。通常表示の画像readback／CPU画像転送は0。CPUの4 family別PID復元・owned隔離・Uniform非再Cook・Shader式変更時の再Cook・破損SPIR-V修復、timestampを保存したSource／CLI製品変更の検出も確認した。

レビュー後の最終Sourceは`artifacts/build-startup/verification-v3/report.json`でpassed。不正なCache manifestの`name:null`もmissにし、壊れた1製品だけCook／Slang1回・disk hit3、次の別PIDではCook／Slang0・disk hit4へ復旧した。両case各16検査。CLI製品にsubdirectoryがある場合は、現在のroot file receiptで再利用しない。

v3では通常CLIと既定Cache directoryも確認し、19 hit／Cook0／Slang0／工具検証1回、1920×1080描画／1440×810実Present8回、従来PNGとの全bytes一致、正常GPU／NT／process handle回収を維持した。first Presentは13.115秒、CLI準備のreceiptは0.436秒。v2の12.584秒と合わせて、従来40.242秒から約67〜69%短縮した。Sourceが変更された場合の初回Build時間とは別の測定である。

この時点ではcachedでもRenderer構築がv2約10.0秒、v3約8.6秒を占め、内部は未分解だった。続く個別計測と短縮結果は冒頭を参照する。IBL Bake約21msとは別の区間である。Shader Cacheの確認はCoreCLRだけで、NativeAOT、他Device／Target、全旧回帰、CI、正式保存点の追加認証は行っていない。確認入口は`eng/verify-startup-cache.ps1 -OutputDirectory <new> -Gpu`。

## 実装前の計測と既存証拠

調査時の対象はAUREOLEの`eng/engine.ps1 render showcase`。Windows x64、固定.NET SDK 10.0.401、Release CoreCLR、既存のローカルPackage Cacheを使う。この調査時点ではGPUシーンの再実行や、Cold／変更ありのC#ビルドの追加測定は行っていない。

|工程|時間・回数|証拠と意味|
|---|---|---|
|変更なしlocked Restore|0.986秒|今回の直接計測。`PublishAot=true`で現行lockを使用|
|変更なしCoreCLR Build|1.397秒、1.393秒|今回の直接計測。`PublishAot=false --no-restore`、同じ出力先。Cscは実行されず増分判定が効いている|
|変更後のCoreCLR Build|6.44〜7.22秒|既存`artifacts/graphics-showcase/live-v2`〜`live-v4.stderr.log`。新しい比較測定ではない|
|Shader製品のCook|19件、Slangプロセス29回、cache hit 0|既存`live-v4`。Cookは複数Stageを含む製品単位で、Slang呼出し数とは異なる|
|Cook製品の作成時刻区間|25.627秒|`live-v4/cook`の最初のdirectory作成から最後の製品file更新まで。工程Stopwatch値ではなく、工具検証の初回や前後の初期化を含まない|
|`VerifyCompiler`単独|初回1.298秒、続けて0.574／0.565秒|今回の別プロセスの直接計測。呼出し単位でarchiveとinstalled工具bytesを検証する|

直接計測の原本は`artifacts/build-startup/investigation-v1/timings.json`、MSBuild summary／binlog、`compiler-verification.ndjson`。計測ハーネスは同folderの`CompilerVerifyTiming.cs`で、現行の`ShaderDevelopmentCooker.VerifyCompiler`を3回呼ぶ。GPUを使わない。変更なしBuildはMSBuild全体の評価・依存処理を含む時間で、C#再Compileの時間ではない。

## 実装前に確認した原因

1. `ShaderDevelopmentCooker`のcacheはインスタンス内の辞書だけで、起動をまたがない。Showcaseは毎回新しいCookerを作るため、同じ19製品も毎回Cookする。Material／G-bufferなど複数Stageもあり、今回の構成では29回のSlang起動になる。
2. 各cache missで`VerifyCompiler`を呼ぶ。約60.3MiBのarchiveをhashし、ZIP内のexe／dllを展開しながらinstalled bytesと照合する。同一工具でもこの処理が19回重なる。今回のwarm単独値で19回分を単純換算すると約10.7秒だが、実Cook中の工具検証合計時間を直接計測した値ではない。
3. CLIは起動のたびにRestoreとBuildを呼ぶ。変更なしでも今回の条件で約2.4秒かかる。CoreCLR BuildにNativeAOTのネイティブCompileは含まれないが、現行RestoreはAOT依存込みlockを使い、`IsAotCompatible=true`のAOT／Trim互換Analyzerは有効である。
4. 通常のデモ起動も大型の`Engine.Rendering.PipelineProbe`をBuildする。73 C# file／約1.20MB中、Checks／Oracle／Evidenceは55 file／約959KB。Scene変更だけでもこのhostのコンパイルに検査用コードが含まれる。
5. Showcase／Render／Pipeline／Shader CLIは共通Probeのobjに対して別の`-o`を使う。増分状態・出力の共有と競合に注意が必要。出力先変更だけで毎回全Compileすることは確認していない。

IBL Bake、Scene生成、Vulkan Pipeline作成、Present準備の個別時間は調査時点では未分離。起動時間全体を上記の数値だけで説明したとは扱わない。

## 調査時の改善の優先順

1. **起動をまたぐCook製品Cache。** 既存の依存keyを基礎に、IR／生成Source／ABI／G-buffer Layout／Compilerとwrapper bytes／Target・Profile／最適化条件／Cook recipe版を一致させる。hitでもowned Packageのhash・Reflection・型・由来を検査し、破損・版違いは再Cookする。UniformやTransformだけの変更で再Cookしない現在の性質を保つ。完成済みentryの原子的な公開、容量制限、失敗した候補の旧製品保持が必要。
2. **同じCook Job内で工具検証を共通化。** 検証済み工具をJobへ結び付け、工具変更時は再検証する。検証回数だけを無条件に減らす案ではなく、途中で変更された工具の検出をどの境界で保証するかを契約にする。コンパイラbytesの検査を暗黙に撤去しない。
3. **変更なしCLI製品の再利用。** csproj／参照Source／props・targets／SDK／lock／Build条件と製品bytesが一致した場合、Restore／Buildの両方を省く。DLLが存在するだけでは省かない。共通の安定したCLI製品・objを使う。CoreCLR専用Restoreへ変える場合は専用lockが必要。
4. **軽い制作hostへ分離。** ShowcaseのScene／Pipelineと表示helperを、検査群から独立した小さな実行projectへ移す。基盤assemblyを変更した場合の再Compileは残る。AOT契約のAnalyzer全面無効化を最初の手段にしない。

上記は実装前の提案であり、4項目の現在の実装・実測は冒頭を参照する。段階別の進捗と時間を`scene.json`／`cli-preparation.json`へ記録し、C# Build／Shader Cook／IBL／Renderer／Present準備を分ける。Material／Uniform変更・Shader式変更のCPU検査と、固定Sceneの起動時間測定を区別する。
