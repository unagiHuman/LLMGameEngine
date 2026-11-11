# Build高速化：区切り1（計測と提案）

## 範囲と条件

作業branch `codex/build-speed` は `origin/engine` の `e4fba5d4ac148101f48a300fda19add1e11c74c9` から作成。実装は変更していない。SDKは `current.json` の公開済み `20261110-195252-e4fba5d`（manifest SHA-256 `4127764253357d05de2a4fea02f9e6d1f2ad7a95a9279c9ba8e672d4a806de01`）。BはI2のゲーム源の写しを `artifacts/bs1-b` に置き、このSDKへbindし直した。新規browser-surfaceは短い `artifacts/bs1-new` に生成した。計測用コピーに時刻・cache診断と撮影入口を追加。製品・画像はBのView 1・1920×1080・t=0、新規は1280×720・10 frameで撮影。両者の描画内容は異なる。

Windows、.NET SDK 10.0.401、BのdeviceはNVIDIA GeForce RTX 4070 Laptop GPU／Vulkan 1.4.341。壁時計は一条件につき基本1回。準備時のshader cacheは空、後続は直前世代のcacheを利用。NuGetと.NET toolは既存warm、OS page cacheとdriver内部cacheは初期化していない。`warm`／`cold`はこの範囲であり完全なmachine coldではない。lock待ち・CPU採取待ちは各process wallから除く。監視自体の負荷と同時作業の影響を含み、合算は独立した工程の和で、人間の編集・lock待ちを含む連続壁時計ではない。

各processに総CPU（Get-Counter）、上位process、GPU lock、別build候補を約4〜5秒間隔で記録。採取区間が実行時間と重なるsampleを `timing-summary.json` に結び付け、内部の各dotnet／検証条件にも同じ方法で付けた。短いprocessに重複sampleがない場合は直近値を `nearest-not-overlapping` と明示し、実行中を見たとは扱わない。Cook内の累計markはprocess起動と内部時計のずれを含む拡張windowのsampleを付け、近似と明記する。共通GPU lockは排他取得し他者のlockは30秒ごとに待ち、自分の識別子を確認して解放した。別buildを観測した値は `externalBuildSeen`、独立したcompiler serverのCPU活動だけを見た値は `activeDetachedCompilerPossible` として区別する。前者がfalseでもsample間の短いbuildや、どのclientのものか不明なcompiler serverを排除できない。最初の監視器はserver常駐をbuild候補と誤検出しprocess順位のsortも不正だったため修正した。初期記録の総CPUとlockは残し、旧版のprocess順位は使わない。またbuild名を含む読み取り検索を誤検出したため判定を絞り、原sampleを保持した。まれな総CPU 0%は負荷計数の異常値の可能性があり、上位process CPUと別に扱う。

## B：各工程

|操作と工程|秒|CPU sample範囲%／lock|条件|
|---|---:|---|---|
|準備 restore / Build / Cook|1.968 / 10.000 / 52.308|15.31 / 16.13–44.55 / 21.05–48.53、Cook時owned|新規obj・新規shader cache、NuGet warm|
|logic restore / Build / PNG|0.982 / 6.523 / 8.672|20.74 / 14.74–21.39 / 10.26–25.61、PNG時owned|既存packageを明示、pipeline cache初回書出し|
|shader restore / Build / Cook / PNG|0.724 / 4.919 / 38.021 / 7.069|15.54 / 11.74–44.62 / 15.96–43.92 / 18.52–27.13、Cook・PNG時owned|`0.201→0.202`、shader cache warm、新package|
|同一package再起動→PNG|2.913|10.75–19.93、owned|明示pipeline cache 3,077,633 bytes読込|

logicの工程和16.177秒、shaderは50.733秒。BuildのMSBuild内 `Csc` はlogic 1.013秒／shader 0.897秒、`Exec` は4.456／3.105秒でSDK binding検証等を含む。これらはBuild内の入れ子で壁時計へ重ねて足さない。GPU lockがないCPU工程はsample上 `absent`。shader BuildとCookには活動中の独立compiler serverが見えたが、clientは判別できず他build重複は未確定。

shader Cook内部の累計markはcapability 0.794秒、authoring job終了31.034秒、base material終了32.573秒、package構築終了32.968秒、書出し32.969秒。jobにはGraph構築、cache検査、Slang／SPIR-V生成が混在し、単独Slang時間はそのrunから分離できない。別の1 shader変更診断（`0.202→0.203`）では2 compiler starts合計25.856秒、12 disk hit／2 miss。未変更診断は1 compiler start 21.988秒、13 disk hit／1 miss、Cook wall 31.572秒。CPUとlockはそれぞれ対応 `*-load.jsonl` と `timing-summary.json`。この2診断は上表の同一runの内訳に加算しない。

起動時のB内部累計はpackage読込0.976秒、Scene構築1.139秒、Renderer＋Presenter 2.089秒。初回Present・PNG・process終了の残りは外側2.913秒との差に含まれる。shader撮影と同package再起動のPNG SHA-256はともに `0ff229bb1d2316bd0f6d4b0d28c0265b775eb9fc7e49e416daa5dce1a4e960de`。同package・同cacheの別診断で初期化profileを有効にすると、device-capabilities 0.514秒、driver cache読込0.013秒、render-pipeline 0.127秒、driver cache保存0.032秒。render-pipeline内の個々のmodule／pipelineは `b-profile-startup.log` の `INIT`、親子区間は重複する。この別診断はwall 8.928秒、Renderer＋Presenter累計2.347秒、CPU 17.68–48.71%、lock owned、PNG hashは同じ。clock範囲・負荷の異なる2.913秒runの内訳に加算しない。参考として旧区切り2の別SDK・別runでは明示cacheなしのrender-pipeline 24.216秒、device-capabilities 0.402秒だった。

## cache hit 0 の正体と依存範囲

Bの独自 `--cook` は `ShaderDevelopmentCooker(..., cache)` を呼ぶのでpersistent cache経路を通る。`result.CacheHits` は同一cooker内のmemory hitでありdisk hitを含まない。今回のshader変更診断では表示上 `0 cache hits` でもpersistent 12 hit／2 miss、未変更でも13 hit／1 miss。したがってI2の文字列だけでdisk hit 0とは断定できない。

既定 `ShaderCookCacheBudget.Compatibility` の1ファイル上限は1,048,576 byte。Bの `base.work/cook/cook-0011/post.comp.spv` は1,173,236 byteで、未変更診断は `AUTHORING_PERSISTENT_CACHE_FILE`、write failure 1。2 MiBを明示した旧区切り2bの別SDK診断は同じ内容で14/14 disk hit、compiler start 0、cold／warm package hash一致、warm 4.515秒。予算の適切な明示は有力だが、今回の公開SDK・変更後の2 MiB比較を測ったわけではない。既定予算や検査を勝手に広げない。

Shader 1つの変更では、そのShaderと実際に依存するbinding／生成stageを再compileし、他Shaderは宣言・工具・target・ABI・製品hashが一致した時だけ再利用すべき。Plan／Scene、packet、reload receipt、packageの実際の依存は別に更新・検査する。Bでは変更対象に加え上記上限超過の無変更Shaderが再compileされ、固定base materialの別Cookも残る。新規例の変更でもnative 3 hit／2 miss（7 compiler starts）、Web 6 hit／1 miss（1 start）であり、1変更が常に1 backend productに等しいとは限らない。

## 新規browser-surface

初回Buildは38.032秒（初回の失敗後に新しい出力先へretry）。logic変更Build 31.904秒＋撮影3.136秒＝35.040秒、shader変更Build 34.674秒＋撮影2.904秒＝37.578秒、同一package再起動2.383秒。対象processのCPU sample範囲はそれぞれ4.51–38.75、13.63–27.61／10.28–11.59、11.47–25.95／11.45–12.74%、全てowned。最後の再起動はCPU sampleが0%のみで値は要再確認、lockはowned。logic Buildでは独立compiler server活動が見えたがclient不明。全体の対象を表 `timing-summary.json` で確認できる。

新規ゲームのshader変更直後はpackage key miss、再起動ではpipeline cache 195,219 bytesを読込んだ。これはcache fileを読んだ証拠であり、driver内の各pipelineがhitした証拠ではない。

SDK wrapperを変えずにdotnet起動だけを測定した。logic Build内のwrapperが直接行う2回のSDK整合検査 2.960＋2.989秒、作者exporterのBuild 2.648秒、作者宣言の実行 2.808秒、`surface-game` 1.845秒、game restore 0.813秒、game Build 9.555秒。SDK `build/Engine.BinarySdk.props` はgame Build内でも `--verify-binary-sdk` をExecする。この内側の検証はgame Build 9.555秒に含まれ、単独時間は今回得ていない。`cook-game.ps1` は出力世代ごとに新規 `.render.work/exporter` を作るため、そのexporterには前世代のobjを使わない。合計はBuild全体31.904秒より短く、wrapper・file hash・コピー・process起動などの残りを含まない。`Scene` 差で世代全体を再利用せずnative 5/5、Web 7/7 hit・compiler start 0。shader Build内は対応順に2.954＋2.960、2.806、2.675、4.825、0.664、9.970秒。native compilerの合計1.882秒は4.825秒の内数。Web compiler個別の経過秒、SPIR-V／WGSL出力・package書出しの個別時間はこのrunからは分離できない。

追加の固定authoring入力・`-NoShaderCache` Cookは15.473秒、native compiler 15起動の合計4.250秒、Web 7起動、CPU 15.12–41.42%、lock owned。通常shader Buildと同じauthoring入力を使い、生成27 fileは全byte一致。別監視で短命Slang processを約0.2秒間隔で追跡したが13 processしか観測できず、終了前にcommandを得られたのはSPIR-V 1件だけ、個々の継続時間は全て1 sampleだった。これはcompilerが13回しか起動しなかった証拠ではない。Web個別時間・target別合計を算出できず、package／SPIR-V／WGSLの詳しい境界は後続の計測課題に残す。追加監視の負荷もあるため、この15.473秒を上記通常Buildの工程へ足さない。

初回exporterは計測proxyが `-p:` 等を分割して失敗（`new-initial-build.log`）。引数を復元し、新出力先でretryした。BのNativeAOT初回もprocess PATHからvswhereが見つからず21.657秒で失敗し、既存VS installerのpathを当該processに追加したretryは7.301秒で成功。retryは初回の中間物を使用しており、完全な新規NativeAOT性能ではない。両失敗原本を保持。

## 既存の速い経路

標準SDKの `-CookedDirectory` は指定済み世代を明示入力としてBuildへ渡し、呼出側が作者変更との対応を判断する。自動の一致証明ではない。`-PreviousCookedDirectory` は作者Plan／Scene、SDK・工具・環境・device等と旧成果物を照合し、一致時だけ世代全体を再利用する。今回のlogic変更ではownerの `motionIdentity` を含むSceneが変わりmiss。Sceneを無視するとpacket／reloadのscene hashやHistoryの所有権に影響する。Shader製品の再利用と、現在のSceneを検査・再構築する世代を分ける案が必要。

標準browser-surfaceは `cook-game.ps1` で新世代を作りWindowsの `--reload`／Rで明示採用できる。既存契約はCPU検査・候補GPU描画成功後に入替え、失敗なら旧画面・camera・tick・保存を維持する。任意C# methodの差し替えではなく、C#変更には再Build・再起動と明示checkpoint復元が必要。Bは独自Compose／package／hostなので標準exporter／R入口の自動適用を主張できず、公開契約へのadapterが必要。Source checkout用ConsoleのBuild cacheもbinary SDKゲームの既存高速経路とは限らない。

## 完全検証

Bの写しを公開SDKでNativeAOT化した製品へ、元の全 `verify.ps1` 相当を実施。製品のexeとrender packageは今回作成し、README・license等の同梱物はI2の写しから再利用、全21 fileのhash manifestを再作成した。初回Native publishの失敗とretryは前述のとおり。元の検査内容・閾値を変えず、呼出しの時計だけを計測コピーに追加した。wall **1,020.011秒**、integrity 21 file／CLI／audit合格、実入力9/9、予期しないfatal・Vulkan error・device lost・shader errorは各0。statsは平均24.5／p95 32.9ms、FIFOであり、画質や全frame60 FPSの受理ではない。全体の総CPU sample範囲0–42.22%、lockは全sample owned。compiler serverの活動は見えたが、別buildとの重複は確定できない。

|条件|時間秒|CPU sample%／lock|
|---|---:|---|
|10 views個別|33.054、32.765、33.617、34.945、36.083、38.775、35.521、35.776、35.704、31.288（合計347.528）|個別値は `timing-summary.json`、各owned|
|frame semanticsの2撮影|10.881、11.198|7.82–18.88、4.50–18.88／owned|
|1280×720撮影|4.453|対応sampleは同JSON／owned|
|audit process|583.113|同JSON／owned|
|stats|32.137|8.75–32.13／owned|
|実入力9条件|2.561、2.417、2.889、3.401、3.052、2.462、4.320、3.180、2.444（合計26.726）|各条件の対応sampleは同JSON／owned|

audit自身の時計は時点×view 95秒、motion sequence 22秒、crossing 10秒、extremes 114秒、drying＋foam 335秒、残り5秒＝581秒。これは整数秒に丸めた内訳で、process起動・終了を含む583.113秒と時計範囲が違う。各区間のCPUはclock offset・丸めを含む広めの近似windowで `timing-summary.json` に記録した。入力検査のbad view／missing output等も同JSONに残す。

## ZIP検証

wall **304.392秒**、22 entryの読戻し、展開21 fileのhash、元／展開の6画像組の完全一致、実入力検査が成功（`distribution/zip/zip-check.json`）。pack 0.847秒、readback 0.071秒、展開0.044秒、hash 0.164秒、6画像組の開始から終了296.950秒、UI 5.818秒。短い処理のCPUは最寄りsampleであり、処理中の値とは断言できない。

画像組の経過はhero 60.282秒、shoreline **69.819秒※**、underwater **75.318秒※**、crossing above **28.893秒※**、surface **30.231秒※**、below **32.407秒※**。各値は元・展開側の2起動・比較を含む。※は別のUnity C# compileがsample上重なった区間。該当processの所属trackは不明、他trackを操作していない。全体のCPU sample 5.34–79.50%、GPU lockは全sample owned。各区間のCPU・重複印は `timing-summary.json`、元sampleは `b-zip-verification-load.jsonl`。1回のため他負荷のない場合の時間や5分の因果内訳は推定できない。

## 候補と優先順位

秒は今回の単回内訳による削減可能量の目安であり、効果の検証ではない。重複する候補は単純加算しない。

|順|候補・見込み|変更範囲|危険と確認|
|---|---|---|---|
|1|**B形式のcache予算の明示とdiagnostic**。上限超過の無変更compiler 1回 21.988秒の回避が上限の目安。B shaderの50.733秒から仮に全額引いても約28.7秒で、10秒には届かない。2 MiBの別runは未変更warm 4.515秒を示すが条件が違う。|公開Cook診断、SDK文書／ゲーム側adapter。既定値は維持、必要容量と明示予算を出す。|上限の無制限化・破損製品の再利用・退役後のowner破壊。変更あり／なしでcoldとwarmの全package byte・画像、compiler個数、上限超過・破損・予算拒否と旧owner保持を比較。|
|2|**作者・Sceneの依存分離と重複作業の削減**。新規logicでは作者exporter Build＋実行5.456秒が省略候補。2回のSDK全量照合のうち2.989秒も、同一process内に安全に共有できれば追加候補。最大約8.4秒、35.040→約26.6秒で、変更のないScene製品の検査・再構成費を差し引く。現行の `surface-game` 1.845秒全体を削減可能と仮定しない。|SDK Build／Cook、authoring宣言・世代receipt。作者の安定IDとruntime incarnationを分離し、現Sceneとpacket／reloadは検査・更新。|C#に埋めたShader依存、SDK fileの同mtime変更、同名instanceの削除再生成、候補失敗時Historyを取り違える危険。入力hashを個別変更、破損／同mtime、Scene所有・旧History保持、新旧成果物とGPU画像の比較。SDK検査を省くのでなく、同一実行中に検証結果と参照fileの不変性を証明する。|
|3|**常駐Hostで明示Reloadを通常試行に接続**。B warm単独起動2.913秒、新規2.383秒のうち再利用できる部分が候補。shader変更時はBの新package起動7.069秒から候補準備費を引く。差替え時間自体は未測定で0秒保証はできない。logic 5秒／shader 10秒には、BuildやCook自体の削減も必要。|SDK template／Host／Reload API、B形式のadapter。Shaderは候補GPU準備・受理後切替、C#は別の再Build・状態復元、将来のhot reloadは別設計。|device・swapchain・二世代資源、Historyとcheckpointの整合。未対応の場合は具体的に拒否し、代表画像・状態・失敗時旧版継続と資源回収を実GPUで確認。|
|4|**restore／compileを入力依存でincremental化**。新規logicのrestore 0.813秒、game Build 9.555秒が上限で、変更したC#自体のcompileを消せるとは限らない。BのBuildはCsc 1.013秒、SDK等を含むExec 4.456秒。|SDK wrapper・MSBuild graph・必要なprojectの出力とreceipt。|source／generator／SDK／tool／RID依存の見落としや古いbinaryの採用。同mtime改変、project間依存、SDK破損、失敗時旧製品保持とclean Build比較。|
|5|**配布検証の条件別receiptとZIP重複削減**。今回の完全1,020.01秒、ZIP 304.39秒。ZIPの元製品側3条件と完全CLIのview 1／2／5が完全に同条件なら、それぞれ33.054＋32.765＋36.083＝101.902秒が再利用の上限目安。条件・実行場所が同等だと検証できた場合に限り、生成画像を保持して比較に使う。初回検証全体を丸ごと省けるという意味ではない。|ゲーム固有の完全検査adapter、入力hash付き条件receipt、ZIP検証。展開側captureや実入力検査は残す。|code・product／SDK・driver・解像度・時刻・環境・引数・保存画像・検査器・順序が変わると失効。ZIP内のhash／展開側実描画・画像比較・入力を維持し、日常receiptを配布受理に使わない。失敗条件だけの再試行、tamperと異なるdevice／検査器の拒否、従来全実行との結果一致を検証。|

最初の実装候補は1と2。1はBの繰返しcompiler 1回という明確な原因に直結する。2はSDK全体の安全な依存境界と繰返し検証／exportを扱う。ただし2だけでは5秒目標に届かない見込みなので、実測と設計を確認したうえで3・4を続ける。5は配布の結果を弱めず、同じ入力で以前通った条件だけを再利用する別工程とする。

## 証拠と残件

原本はこのdirectoryの `timings.jsonl`、`timing-summary.json`、各 `*-load.jsonl` とprocess log、`new-dotnet-invocations.jsonl`、`generation-comparison.json`、`distribution/verification/verification.json`、`distribution/zip/zip-check.json`。実行scriptは同directoryに保存し、計測の入力game・製品と別のrunへ出力した。`timing-summary.json` は各条件についてCPU／lock・重複のsampleとその限界を示す。単回値で統計的な安定性・長期性能は未確認。上記の個別Web compiler／package時間と、新規ゲームの起動内部時刻は未分離であり、提案の数値はその部分を仮定していない。

区切り1の調査・報告のみ。engine本体・SDK・元ゲームのproduction code、検査内容、Windows／証明書／電源設定は変更していない。指定branchへの報告／計測scriptのcommitに留め、engineへのmerge、push、SDK公開は行わない。
