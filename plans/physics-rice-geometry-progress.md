# 球形米の幾何共有・細分計測の進捗

後工程の最新結果は[初期候補共有・Future集合走査](physics-rice-roster-progress.md)／[契約](../spec/physics-rice-roster-v1.md)。Adaptiveの終端grid共有と準備済みrank省略を実装した。以下の計測・「次」は幾何工程時点の記録として保持する。

2026-10-11。[契約](../spec/physics-rice-geometry-v1.md)、[前工程](physics-rice-simd-progress.md)。位置不変の再試行で粒間gapと鍋のdiscovery幾何を共有した。**全Save／29統計・既存workは一致。再計算量は減ったが、全Step速度利益はまだ未確定で64Hz未達。**

## 実装

pair gapは既存persistentGapsとnormal row末尾の位置epochを使う。A／B／normal変更とCOM積分、whole trial開始で失効し、幅縮小の同位置だけ共有する。normal rowはLinux x64で88byte、追加全slot配列なし。checked endpoint／armの左結合とDotの丸め、dt／warm／摩擦／solveを維持する。

鍋は既存point／localY／lengthと物理Position／CosRaw／SinRawを鍵にする。normalだけeligible時にlazy計算し、Adaptive構築時に約25KB／1,000粒を追加する。未来接触・床条件・壁速度は毎回更新し、旧BowlGeometryReusesも全29統計で一致する。

acceptedのLastAdaptiveGeometryWorkを追加し、試行累積・拒否保持と自己Replay／Loadの全field検査を用意した。旧CCDは元計算。詳細timingsとoptional trace markerは[契約](../spec/physics-rice-geometry-v1.md)のscopeに従う。

## 全Step比較

基準は凍結 `7c57d17d0e98ebe91b6e8b0068dc190c5ba8933e` の前製品。SDK10.0.401／CoreCLR10.0.12／Release Linux x64／worker1／profile trueを固定。各warm32後に同じW09 warm入力へ再Load、各32Tickを同processの独立ALCで交互先行順に測る。Save／29統計／oracle／work取得／自己検証は時計外。trace marker・traceは無効。tiering／PGO／affinity／GC設定は変更しない。

| 窓 | mean ms 旧→新 | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初回あおり | 21.711→21.117 | 19.301→18.758 | 53.506→43.324 | 74.146→54.037 | 22→20 |
| 二回目あおり | 24.296→23.287 | 21.452→20.438 | 44.084→40.215 | 52.008→51.999 | 23→23 |

これは `stage3-final-first`／`stage3-final-second` の最終Physics製品の比較。CPU平均は21.715→21.117ms／24.299→23.290ms、割当は旧新292／284byte/Tickで同じ、測定内GCは全世代0。新43/64Tickが予算超過する。前工程の同一DLL対照で約15.8%のmean差があったため、この短い二窓の2.74%／4.15%低下を確定高速化率としない。

先にPhysics projectを直接RID付きでBuildした `stage2-first`／`stage2-second` も保持する。mean20.918→20.838ms／23.610→22.429ms、median17.015→16.234／21.045→19.936、p9552.817→50.193／42.264→38.926、max56.900→53.567／43.172→39.999、超過20→19／24→23。こちらのPhysics SHAは `b8c12cb2deafcf432c61c932012ca4ba6c983ffb3e0fcce16069b444e0abfbb2`。続くProbe BuildのProjectReferenceがRIDなし構成を選び、source変更なしでもDLLが異なった。188 Core／Physics sourceのhash差0を確認し、旧製品を `/tmp/llmge-rice-geometry-stage2-engine/product` へ復元保存した。上表はBuild後の最終8948891製品で改めて比較した値であり、stage2の時間を付け替えていない。

| Geometry work平均／Tick | 初回 | 二回目 |
| --- | ---: | ---: |
| GapEvaluations／GapReuses | 10,596.812／2,763.781 | 11,434.062／4,065.500 |
| BowlEvaluations／BowlReuses | 1,375.000／312.500 | 1,531.250／468.750 |
| BowlNormalEvaluations／BowlNormalReuses | 975.594／160.594 | 1,083.031／245.594 |

同じgap呼出点の再計算は20.69%／26.23%、鍋sampleは18.52%／23.44%、normalは14.13%／18.49%を共有する。これは全Step改善率ではない。既存AdaptiveWork／CoverageWorkは二窓の全32対で全field一致する。

## 計測だけの対照と残負荷

最適化前に細分計測だけを追加したstage1も二窓で全Save／29統計・既存workが一致。meanは29.851→30.106ms／25.282→26.020msで、良いrunへの置換をしない。CurrentDiscoveryは5.070／4.232ms、FutureDiscoveryは1.901／1.300ms、tree queryは1.884／1.249ms、refitは0.038／0.036ms。refitだけでは予算差を埋められない。

最終のCurrentDiscoveryは3.762／4.045ms、FutureDiscoveryは1.243／1.208ms、tree queryは1.147／1.080ms、refitは0.042／0.039ms、CoverageBuildは2.683／2.661ms、MotionGuardは1.045／1.090ms、FinalRepairは0.572／1.873ms。これらを別run間の確定改善率にはしない。先のSIMDは整列sweepを対象にしており、初期grid／未来・現在rosterの訪問を削減していない。

遅いTickは細分化で局所化できるが、根本原因の断定は保留する。stage1初回relative Tick11はsubstep1／retry0／halve0／repair0でも74.035ms中Integration39.27ms。二回目Tick6はrepair8のFinalRepair30.08msが支配する。CPUもwallとほぼ一致し、単純な実行待ちだけとは扱わない。

別の診断窓でdotnet-trace10.0.750501のmanaged thread sampling＋runtime eventを採取した。cold160Tick全体のexclusive stack推定では初期BuildSphereGridPairs約13.63%、PrepareAdaptiveFutureRows約7.44%、現在pair準備約5.14%が主項。100Hz程度のthread samplingであり、計測窓別CPU時間や因果証明ではない。traced時間は上の通常比較へ混ぜない。

最終製品の初回W09比較をmarker付きで診断した。各warm32／測定32／自己Replay32／Load16suffixの224呼出でStart／Stop同sequence・thread・payloadが一致し、eventsLost0。通常profileのruntime level4ではJIT詳細が得られなかったため、同keyword mask `Microsoft-Windows-DotNETRuntime:0x100003801D:5` とmarker `LLMGameEngine-RiceComparison:0x1:4` を明示した別traceを保存した。level4のJIT0を「発生なし」と解釈しない。私有parserの最初のnettrace→ETW誤変換失敗も保持し、実EventPipe converterへ修正した。

Verbose診断ではJIT開始／MethodLoad各4,682件を対応付け、GC6件を収集した。両製品の測定Stepと重なるGCは0件。candidate relative Tick13はwall46.466ms／threadCPU43.993msで、PredictionIntegration18.987msと同threadの `StepPersistent` JIT-start→MethodLoad18.707msが重なる。Tick14はCurrentDiscovery22.790msに `PrepareDenseAdaptivePairs` の同threadJIT13.131ms、Tick17はCoverageBuild17.135msに `BuildSphereSweeps`／`CopySortedSphereBounds`／`BuildAdaptiveCoverageTree` の同threadJIT計11.361msが重なる。一方Tick0／24の遅さには同threadJITがなく、全ての遅さをJITだけで説明しない。JIT区間は専用compiler CPU時間ではなく、sample数はCPU msではない。warm32でJIT影響を全て除けるとは扱わず、PGO／tiering設定を変えて性能利益を主張しない。

## 品質・原本

二窓の全warm／測定TickでSave全byte・29統計が一致。各自Replay32／checkpoint16後16suffixはSave／統計／既存work／新GeometryWorkを全field一致。raw doubleの全499,500pair／鍋／床oracleは、初回max米間0.246760mm／鍋0.230203mm、二回目0.246422mm／鍋0.208593mm、床0。最終Save SHAは初回 `a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`、二回目 `1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`。

入力は前工程と同じTick128／256・warm5,363／5,412・dt raw1,024のW09。SHAは初回 `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`、二回目 `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。

最終Physics DLL SHA `89488919082fc094143204ecae60a83cc9286ad053876f8bd1428418721c6ef3`、Core `9daa2ea8f14a9343812d160af3501e52016aa04d8969d16e6d9632842e33f9ac`。stage3通常比較のProbeは `43b159baebea232712ed1e6aa7ba3817f4c077f295246b70a0823ca24745bb09`、fixture初期化修正後の最終Probeは `1922dd04ac1e607dd72121c3db4ccfc0869b6c5e3c64d56c38da431937cb37ac`。再Build後のPhysics／Core hashは同じで、通常比較はこのProbeを直接呼ばず比較harnessからPhysicsをLoadしている。最終通常比較とtraceに使うmarker-harnessのSHAは `8d8865798253cb6459fe36fd61e8739ae0d64b884d809df1f5416b926d824d67`。通常比較ではmarkerを無効にした。

ignored原本は `artifacts/physics-rice-geometry-cloud-20261011/`、最終製品 `/tmp/llmge-rice-geometry-stage2/product`、基準 `/tmp/llmge-rice-simd-stage4/product`。stage2はgeometry-harness、stage3はmarker-harnessと区別する。最初の誤ったlocked restoreのNU1004、制限内のNuGet／Unix socket失敗も原本に残し、私有restore・許可された診断で解消した。tracked lock・SDKを変更しない。

`final-source-manifest.json` はCore／Physics／RiceProbe／比較Probeの201 C#入力、`final-validation-summary.json` は通常・traceを分けた9比較とfixture／freshの小集約を記録する。188 production入力のstage2凍結時とのhash差は0。最終の名前付きtrace対応は `final-marked-first-verbose-analysis-names/report.json` に残す。

Sphere8／旧CCD12、Adaptive27とGeometryCacheのgap58case／overflow4／bowl11caseがpassed。位置世代・normal／ID／kind変更・rollback／warm／dt・wrap、例外後stamp、lazy鍋normal、物理poseと壁速度の独立性、旧scalar raw結果を検査した。normal rowは88byte、derived scratchはSave authorityへ含めない。最初のAdaptive fixtureは `RICE_SPHERE_CONTACT_ORDER` で失敗した。手動鍋worldが通常Tick入口の `BeginPersistentContacts` を通さずwall slot初期値0を再利用したためで、fixtureだけを実入口と同じ初期化へ修正し、旧失敗原本を保持した。production変更で回避していない。

最終製品の新規1,000粒0→160Tickは拒否なし、Replay16／Load32／negative-copy checksがpassed。旧統計の最大米間0.247345mm／鍋0.240479mm・逃出0、終端独立oracle米間0.239407mm／鍋0.165138mm。最終Saveは上の初回比較と同じ `a2197b3…`。identity確認の別runでprofileなし・冷開始なので、通常比較の時間へ合算しない。

旧W08 SphereCcdの同じ初回あおり入力も各warm32＋測定32で、全Save／29統計・品質と各自Replay32／Load16suffixが一致した（`final-legacy-ccd`）。旧CCDの幾何計算を変更したものではなく、共通step／Probeの変更による回帰を確認した。

読み取りレビューでcacheの失効・例外順・accepted work・旧CCD／marker無効経路に問題は見つからなかった。MotionGuardが被覆失敗時のreset処理も含む点を、実装どおり契約へ明記した。

次は初期gridと未来rosterの走査削減を、実際の訪問量・管理費とともに検討する。Windows描画／GPU／NativeAOT／他CPU／複数worker／長期64Hzは未確認。
