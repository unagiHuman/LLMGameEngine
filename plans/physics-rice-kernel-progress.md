# 球形米のruntime構成とhot Step

2026-10-15の[残留負荷の再計測](physics-rice-load-audit-progress.md)／[計測契約](../spec/physics-rice-load-audit-v1.md)：通常平均23.35／22.57ms、83/128Tickが予算超。終端static gridのbatch／SIMD、Coverage重複葉、鍋guardを次の対象へ。prepared最大成分999〜1000で単純island分割は難しい。計測用patchのみ、通常214C#／7設定は89bc556と同一。以下は履歴。

2026-10-13のCloud米の[二接触支持block検証](physics-rice-contact-block-progress.md)／[契約](../spec/physics-rice-contact-block-v1.md)：双方unsafeのv1とsafe partnerへの先取りv2を同一DLL OFF／ONで比較。全18reportの品質・自己Replay／Loadと、blockを実行した拒否Stepの公開状態保持が合格。v2の支持チェックは約5.4〜5.5%減だが、全Step初回+4.8%／二回目−5.8%、両窓p95悪化で通常採用見送り。[再構成patch](../prototypes/physics-rice-contact-block-candidates/README.md)と失敗を含む全原本を保持。通常214C#／7設定は23e5f46（数値b528705）と同一、64Hz未達。次は局所時間分割・静止判定。以下は各時点の履歴。

2026-10-13のCloud米の追加検証：[NativeAOT・固定予測基準・保存幅hintの結果](physics-rice-frame-aot-progress.md)／[契約](../spec/physics-rice-frame-aot-v1.md)。4方式・全32runの品質と自己Replay／Loadは合格。NativeAOTは速度利益未確認、固定予測基準はbox走査約16〜21%省略だが対象時間の改善不安定、保存幅二案は失敗削減と成功substeps増加が相殺するため通常採用見送り。[再構成patch](../prototypes/physics-rice-frame-aot-candidates/README.md)と全原本を保持。通常214C#／7設定は32567b2（数値b528705）と同一、64Hz未達。次は木query削減と局所時間分割・静止判定・接触block。以下は各時点の履歴。

2026-10-13のCloud米の[局所更新・探索並列の検証](physics-rice-local-parallel-progress.md)／[契約](../spec/physics-rice-local-parallel-v1.md)：二案を実装し保存・再開・品質と全公開work一致を確認したが通常採用見送り。局所案はcommon変更で全域fallbackが約94〜100%、box省略46.44／0Body/Tick。探索並列2／4workerは結果cell48→16bytesのv2も含む全8窓でCurrentDiscoveryが約7.6〜28.1%悪化。初期化費・同期・割当・ばらつきを保持、sourceを復元できる[patch](../prototypes/physics-rice-local-parallel-candidates/README.md)を保存。通常214C#／7設定はb528705と同一、64Hz未達。次はcommonに依存する全域予測と密集接触の逐次依存を再検討する。以下は各時点の履歴。

2026-10-12。[契約](../spec/physics-rice-kernel-v1.md)。SphereCcd族のclosest-point投影を範囲限定Int64と除算不要の端点へ絞り、StepPersistentほか6methodを最初から最適化tierでコンパイルする。TierOff／固定ILのReadyToRunと接線zero算術も別製品で比較し、R2R・zero算術は通常採用を見送った。全試行を最終組合せの値へ付け替えず記録する。

## 固定条件と保存・品質のscope

基準は`7879ceeda2b6e3931dd90592d8dc94e2b51ae57e`、製品は`/tmp/llmge-rice-range-final/product`。Physics SHA `e6505727b8bc1e45ed02959209b7d3d992a0c93b8805665a238f04e0b5f00033`。SDK10.0.401／CoreCLR10.0.12／Debian13 Linux x64／Xeon Platinum8573C／worker1／Release managed／profile=true、非trace。通常workstation GC／Interactiveでaffinityを変えず自然GCを採取する。

各processで元W09のserialized warmを保持し、dry warm32後に元bytesを再Loadし、あおりからmeasured32Tick。同process内の2独立ALCは交互先行順。Save／oracle／統計・work／binding／JSON／自己検証はStep時計外。phase内訳は重なりがあるため足し合わせない。

- 初回：W09 Tick128／warm5,363／dt1024raw、input SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`。
- 二回目：W09 Tick256／warm5,412／dt1024raw、input SHA `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。

完了済みRuntime8run、R2R2窓、hotstep2窓は全てpassed。各run内部のwarm32／measured32で全Save byte・整数29統計が二ALC間で一致し、measured32のAdaptive42／Coverage17／Geometry7の全既存公開workと品質も一致する。各製品のReplay32／途中Load16suffixでは全Save／統計／全公開workが一致する。normal実初回準備数は従来のprivate cache診断で、同じcold inputからの自己Replayのみ一致対象とし、途中Loadには含めない。

Runtime条件跨ぎではJSONの同relativeTickの29統計・公開work・品質と各窓final Saveが一致する。cross-runtime全Tick Saveの直接照合hashはreportに記録されていないため、run内の全Tick byte比較のscopeへ混ぜない。

各測定窓は独立double全pair15,984,000検査、最大米間0.246759895／0.246422311mm、鍋0.230203144／0.208592738mm、床0／escape0。final Saveは初回`a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`、二回目`1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`。旧CCD・fresh160と最終組合せは末尾の別runに記す。NativeAOT実行は未確認。

## 同DLL Runtime ABBA

事前順は`default-a → tieroff-a → tieroff-b → default-b`で、各blockが初回／二回目を別processで実行する。baseline／candidateは両方同7879製品を読み、source最適化の差はない。DefaultのTieredCompilation／TieredPGO／ReadyToRun関連envは未指定、TierOffは`DOTNET_TieredCompilation=0`だけをprocess起動時に指定する。

TierOffはprocess全体へ適用され、production二ALCとharness／frameworkのJIT環境にも作用する。ALCごとにruntime設定をON／OFFへ割り当てた同時対照ではない。ABBAは時系列を抑える一回の有界順で、host・JIT履歴・schedulerの変動を除去しない。各条件・各窓の128samplesは2run×2ALC×32Tickで、独立128process・128trajectoryを意味しない。特定method／PGOだけの因果効果へ切り分けない。

| 条件／窓 | samples | mean ms | median ms | p95 ms | max ms | 15.625ms超過 | thread CPU mean ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| default／w09-first | 128 | 20.458716 | 16.065413 | 46.562664 | 89.176359 | 66/128 | 20.457535 |
| default／w09-second | 128 | 22.523692 | 19.468114 | 41.267006 | 67.053652 | 82/128 | 22.513202 |
| tieroff／w09-first | 128 | 16.416647 | 13.716304 | 34.215297 | 36.563487 | 42/128 | 16.410836 |
| tieroff／w09-second | 128 | 18.758674 | 17.006861 | 34.726627 | 37.526063 | 70/128 | 18.758676 |

集約は`runtime-summary.json`。Defaultは148/256、TierOffは112/256Tickが15.625msを超え、TierOffでも64Hz未達。全条件の測定内GCはGen0／1／2とも0。runtime候補の有界改善であり、既定runtimeを変更した採用宣言やsource最適化の確定改善率へ広げない。

同DLL二ALCの個別mean／p95／超過を保持する（左baseline／右candidate、超過は各32）：

| block／窓 | mean ms 二ALC | p95 ms 二ALC | 超過 二ALC |
| --- | ---: | ---: | ---: |
| default-a／w09-first | 21.396166／21.634917 | 51.090543／53.514938 | 18／17 |
| default-a／w09-second | 21.608204／22.312010 | 40.270911／41.267006 | 21／20 |
| tieroff-a／w09-first | 16.402314／16.468426 | 34.215297／34.961599 | 10／10 |
| tieroff-a／w09-second | 19.121364／18.922193 | 37.120111／34.726627 | 18／19 |
| tieroff-b／w09-first | 16.422709／16.373139 | 35.159334／33.976139 | 11／11 |
| tieroff-b／w09-second | 18.451918／18.539221 | 33.933787／35.021438 | 17／16 |
| default-b／w09-first | 19.515973／19.287807 | 46.203639／41.064208 | 16／15 |
| default-b／w09-second | 23.467854／22.706699 | 49.787319／50.433503 | 21／20 |

通常性能値と以前のtrace値を混ぜず、各processの環境・時刻・製品hashを元reportで参照する。

## 固定ILのR2R：見送り

前工程の凍結DLLを入力ILとしてhash照合し、213source／7設定が基準と一致する状態から`dotnet publish --no-build --no-restore`、`PublishReadyToRun=true`、`PublishReadyToRunComposite=false`、`PublishTrimmed=false`、`PublishSingleFile=false`、`SelfContained=false`でpublishした。C#を再Buildした比較ではない。新画像のManagedNativeHeader RVA／bytesとR2R signature`52545200`を確認した：RiceProbe67712／196、Core67016／184、Physics67056／196。これはR2R画像が存在する確認であり、全hot methodがnative imageから実行された証明ではない。CoreCLRで実行し、NativeAOT hostの結果ではない。

v1の通常sandbox restoreはapi.nuget.orgへのproxy接続がPermission deniedとなりNU1301で失敗。`r2r-restore.log`／v1 source manifest／commandを保持し、性能成功runとして扱わない。rootがnetwork許可を得たv2でcrossgen／runtime packageを正常restoreし、元の固定ILを入力してpublish成功。`r2r-v2-restore.log`／`r2r-v2-publish.log`／`r2r-native-image-verification.json`／source・product manifestを保存する。package cacheとsourceを含む私有出力は通常repoへ混ぜない。

IL→R2Rの二窓比較は同processの両ALCへTieredCompilation=0を適用した固定条件。R2R以外のruntime属性を個別ALCへ割り当てず、Default ABBAの平均へ付け替えない。初回mean18.813324→21.013905ms、p9539.386118→40.907549ms、max40.612025→48.320120ms、超過17→20/32が悪化。二回目mean25.155165→29.743364ms／median20.939268→28.360888ms／超過24→29/32も悪化した。二回目p95／maxの低下も表に残す。両窓のmean／予算超過が悪化し、通常採用を見送る。全Stepが速い値を探す反復ではなく、一回の二窓原本を保持する。

## StepPersistent AggressiveOptimization：採用

213source／7設定のうち変更は`RiceGrainPersistentContacts.cs`のStepPersistent一methodへの`MethodImplOptions.AggressiveOptimization`だけ。数値演算、Body／接触・候補・warm・Save・品質／反復は変更しない。Core7数値sourceと他sourceは基準と一致する。標準runtime envの同processで凍結基準と候補を比較した。hotstep Buildは警告0／error0で、既に測った製品を上書きしていない。

PredictionIntegrationは初回0.843044969→0.042857719ms、二回目0.671018188→0.045872469ms。二窓meanは20.381905→19.460353ms／21.215933→20.099290msと低下した。しかし初回median14.755988→15.379213ms、超過14→15/32、平均割当292→514.75bytes、最大割当384→7,320bytesが悪化。二回目割当284bytesは同量。全測定GC0で、新側34/64Tickが予算超過する。

二回目は未変更のFinalRepairも2.211222→1.674845msと低下した。PredictionIntegration短縮や全Step差を数式変更のkernel削減率へ読み替えず、JIT／tier／code生成の影響とhost変動を含む観測として扱う。JIT排他的CPUの直接計測やphaseの絶対開始／終了はこのrunに無いため、全差を特定のJIT要因へ帰属しない。グローバルTierOffのABBA結果を一method hotstepの効果として流用しない。NativeAOT、長期性能、他solverの拒否保持をこの2窓だけから認証しない。

| 比較／窓 | mean ms 旧→新 | median ms 旧→新 | p95 ms 旧→新 | max ms 旧→新 | 15.625ms超過 旧→新 |
| --- | ---: | ---: | ---: | ---: | ---: |
| r2r／w09-first | 18.813324→21.013905 | 15.831723→16.529941 | 39.386118→40.907549 | 40.612025→48.320120 | 17→20/32 |
| r2r／w09-second | 25.155165→29.743364 | 20.939267→28.360888 | 59.085676→52.929006 | 59.603847→58.924802 | 24→29/32 |
| hotstep／w09-first | 20.381905→19.460353 | 14.755987→15.379213 | 56.363250→43.036407 | 73.959946→48.032968 | 14→15/32 |
| hotstep／w09-second | 21.215933→20.099290 | 18.920630→17.873010 | 38.612602→37.469754 | 39.754858→39.327251 | 19→19/32 |

| phase平均ms | PredictionIntegration | CurrentDiscovery | Velocity | FinalRepair |
| --- | ---: | ---: | ---: | ---: |
| r2r／w09-first | 0.051517→0.041479 | 3.494618→3.841374 | 4.463505→4.848526 | 0.741901→1.071513 |
| r2r／w09-second | 0.053923→0.052915 | 3.940912→5.471497 | 6.593856→6.555807 | 1.858310→3.163338 |
| hotstep／w09-first | 0.843045→0.042858 | 4.187387→4.128236 | 4.566591→4.566170 | 0.549885→0.565400 |
| hotstep／w09-second | 0.671018→0.045872 | 3.655508→3.622827 | 4.887300→4.893523 | 2.211222→1.674845 |

R2Rの割当は初回292／二回目284bytes同量。R2R／hotstepは全測定GC0。phaseは計測付き全Stepの内訳であり、単独kernel測定ではない。

## 凍結製品と再現入口

| 製品 | Physics SHA-256 | Core SHA-256 | RiceProbe SHA-256 |
| --- | --- | --- | --- |
| 基準7879／Runtime ABBA | `e6505727b8bc1e45ed02959209b7d3d992a0c93b8805665a238f04e0b5f00033` | `5ab072fffbdfeee5ac3ef6676f39c306e2fb706c062326f0b8af31dfaa68d248` | `e6bdf0e9b38b06178dad74b005e5b248f7c849c5b334d3973b0cb4d1455929cc` |
| hotstep | `cd79945c3e2dceb1403f5904282ff6b31b8479063f161701285b719d230aa11a` | `1f7a739ab9384a1c981d047a6f41c36948145066df5d77c956cc5bfecbb46dcb` | `c491b616705ba6f865d7d1c44a732e6ce08332fc206e804fef2cde0b761ec81d` |
| R2R v2 | `27907fc42e92292136e277218deba35d46d36246c912da17a24e2cda4ba2c833` | `78c434cd48be1ccee94e763340ddce97e3105ded1db753e466aa5783e1d04344` | `36ea1f4c9f5a9b60f89b8bbaf52e5362a6768e23bba286eb4bf9943cdbc0052b` |

製品directoryは基準`/tmp/llmge-rice-range-final/product`、hotstep`/tmp/llmge-rice-kernel-hotstep/product`、R2R`/tmp/llmge-rice-kernel-r2r-v2/product`。比較Probeは固定`/tmp/llmge-rice-preparation-harness/product/Engine.Physics.RiceComparison.Probe.dll`、SHA `f209f3c88412b350483c0732c18493169de23172cb96c8c6499c6524731d57cc`。Core DLL hash差だけを数値source変更と見なさない。

| manifest | C# source | configs | manifest SHA-256 |
| --- | ---: | ---: | --- |
| `baseline-manifest.json` | 213 | 7 | `8b25a84cdbc9e5105becfad638f625001945e6cdb89f0fb76508e2bdb56507f7` |
| `r2r-source-manifest.json` | 213 | 7 | `357f043ca5fe9e2ce1700333bc87d59dc59e29ebfdd14cbf29f1ce872a16b714` |
| `r2r-v2-source-manifest.json` | 213 | 7 | `8492f4e06394660b87fab11c104675a74710808f925998785b8cc8e4c210e04a` |
| `hotstep-source-manifest.json` | 213 | 7 | `22cb00309e4c7690051ef60a2e0f668bf64cbd61d2ed9be7b28687d291fdf67c` |

R2R source manifestの`baselineSource=819...`は前工程で作った213source記録のmetadataを引き継ぐ。実際の入力製品はbaseline-manifestに固定した7879のe650...であり、全213sourceはこの基準記録と一致する。Source labelだけで製品を識別せず、source／input IL／画像hash／reportの対応を保存する。

正確な再現引数は`runtime-command.sh`（ABBA）、`r2r-command.sh`（v1失敗）、`r2r-v2-command.sh`（許可後restore＋固定IL publish）、`r2r-compare-command.sh`（TC0 IL→R2R）、`hotstep-command.sh`（private Build＋標準runtime比較）へ保存する。各コマンドは新absolute output directoryを使用し、完了runへ追記しない。Defaultを再現する場合は既存のTieredCompilation等overrideが無いことを確認し、TierOffをrepoの既定envへ書き込まない。

```sh
DOTNET_TieredCompilation=0 /workspace/.tools/dotnet-10.0.401/dotnet /tmp/llmge-rice-preparation-harness/product/Engine.Physics.RiceComparison.Probe.dll --baseline /tmp/llmge-rice-range-final/product --candidate /tmp/llmge-rice-range-final/product --input /workspace/LLMGameEngine/artifacts/physics-rice-scan-cloud-20261011/baseline-before-first/final.rice.bin --output /tmp/llmge-kernel-tieroff-repro-first --warm 32 --ticks 32 --profile true --toss-at 0 --baseline-source 7879ceeda2b6e3931dd90592d8dc94e2b51ae57e --candidate-source 7879ceeda2b6e3931dd90592d8dc94e2b51ae57e
```

rootが逐次実行した原本の再現入口である。SDK／package cache／raw report／DLLをpushせず、採用source・Probe・仕様・進捗と必要な小patchだけを送る。Windows描画／GPU／NativeAOT実行／SDK／他CPU・worker／長期64Hzは未確認。

## 範囲限定投影：採用

全componentのdelta±2^24／move±2^16を例外のないmodular unsigned guardで確かめ、closest parameterの積・和・負号・除算をInt64へ絞る。square<=3*2^32、abs(dot*S)<=3*2^56なので元のInt128計算と同じ。dot>=0／dot<=-squareはそれぞれ端点0／Sを除算なしで確定し、interiorだけtoward-zero除算する。範囲外は元のunchecked Int128式、zero moveとtailの丸め・checked積／点加算／距離評価順を維持する。cache・配列・公開workは追加しない。

focused149case、fast118／fallback31／zero move7、独立parameter116／distance147、端点境界12／half tie4／observed overflow18が成功。parameter116caseの分類はlower47／upper54／interior15だが、これはfixtureの分布でproductionのhit率や除算省略率ではない。旧Wide参照と独立BigInteger checked/RNE／整数sqrtで比較した。

TierOff固定の同process二窓は全Save29／公開work／品質・自己Replay／Loadが一致。CurrentDiscoveryは4.416678→4.301338ms／5.376174→4.999383msと下がったが、全Stepmeanは22.829909→21.810842ms／28.819168→30.015986msで二回目は悪化した。FutureDiscoveryも1.639961→1.951767ms／1.588223→1.649857msと悪化。範囲内の重い除算削減と対象Currentの低下を採用根拠にするが、全Stepの確定利益は主張しない。既存論理workは全項同じ、割当292／284bytes同量・測定GC0。

## 接線zero算術：見送り

X／Yが厳密zeroになる線形Dot・Applyの積／加算／Round0だけを省略する候補。独立BigInteger参照のDot1,292／Product323／Relative190／Apply322、overflow755／71、既存packing・SphereRows227apply／137filter・checked順4caseを通過。保存・既存公開work・各自再開・品質は一致した。

TierOff固定でfirst mean16.951213→17.235459ms（悪化）／second28.230475→27.831241ms、Velocity4.319759→4.344134ms／7.178469→6.855468msで一貫した対象利益を確認できず見送る。割当292／284bytes同量・GC0。元の112B接線を通常sourceへbyte復元し、[独立3file patch](../prototypes/physics-rice-kernel-candidates/README.md)と全原本を保持した。

## 残ったJIT対象のcompile policy

最初の組合せv1（StepPersistent一指定＋投影）は全Save・再開・品質を通過したが、default初回relative18でCurrentDiscovery118.308230msの尾が残った。既存819traceの測定窓にJIT区間が重なったBeginPersistentContacts／PublishPersistentContacts／PrepareDenseAdaptivePairs／BuildSphereSweepsCore／BuildAdaptiveCoverageTreeの5methodを、別候補で追加の最初から最適化対象にした。これは候補選定の根拠であり、v1の尾の原因やその排他的CPUを証明しない。

v1→hotsetの同processdefault二窓は全Save29／公開work・品質／自身Replay／Load一致。平均23.129006→22.125440ms／23.286267→22.116284ms、CurrentDiscovery4.564350→4.025014ms／4.807562→4.132742ms、CandidateCoverage5.088542→4.655058ms／4.531693→4.177980ms。初回p9539.677518→40.187482ms／超過20→21/32、Velocity4.877873→5.526565msは悪化した。二回目割当284→463bytesも増えた。新45/64Tick超過で未達。対象phaseの低下を採用根拠とし、初回同期コンパイル費と指定6methodでdynamic PGOを使えない影響、子／framework JITの残りを別に保持する。

v1 source214／7設定は/tmp/llmge-rice-kernel-final/sourceへ全byte一致で保存し、manifest自体は変更しない。hotsetはv1から5attributeだけを加えた別private製品で、v1・原本・製品は上書きしない。最終v2の測定は次節の別source／製品へ結ぶ。

## 最終v2

最終v2は範囲限定／端点投影＋6method compile policyだけを通常採用した。通常のglobal TieredCompilation／PGO／GC／affinityは変更していない。source214 C#（Core7／Physics186／RiceProbe20／比較1）と7設定を固定し、BuildはAOT互換解析を有効のまま警告0／error0。Projection focused149caseを再確認した。接線／支持／generic Velocity／保存／既存work定義は基準7879とbyte同一で、成功済みの別suiteを反復・合算しない。

Default W09二窓＋元W08の旧CCD一窓、TierOff W09二窓はいずれもwarm32→元bytes再Load→measured32。各run内部で全Save byte／29統計・独立品質と全公開Adaptive42／Coverage17／Geometry7が旧新一致。各自Replay32／途中Load16suffixは全公開work・保存・統計が一致した。private normal初回準備数は従来どおりcold自己Replayだけを照合し、公開workのLoad検査は維持する。

| 条件／窓 | mean ms 旧→新 | median ms 旧→新 | p95 ms 旧→新 | max ms 旧→新 | 15.625ms超過 旧→新 |
| --- | --- | --- | --- | --- | --- |
| Default初回 | 24.509785→21.410220 | 17.965072→15.870579 | 57.663450→50.279564 | 99.919472→60.681097 | 18→16/32 |
| Default二回目 | 34.870909→31.142555 | 27.855297→28.288375 | 82.991356→60.814517 | 84.557607→103.167067 | 28→29/32 |
| Default旧CCD | 35.744730→35.044999 | 31.448270→30.148157 | 75.840160→69.368428 | 80.042588→75.770109 | 32→32/32 |
| TierOff初回 | 17.007807→16.688324 | 14.233118→13.909342 | 35.275806→35.733289 | 38.663496→37.115065 | 12→10/32 |
| TierOff二回目 | 19.863182→20.000541 | 18.478196→19.162430 | 39.137132→38.276078 | 40.471215→38.412564 | 20→18/32 |

Default平均は12.65%／10.69%短縮したが、新45/64Tickが予算超過（旧46/64）で64Hz未達。二回目median27.855298→28.288375ms、max84.557607→103.167067ms、超過28→29/32は悪化した。旧CCD平均35.744730→35.044999ms／両p95・maxは下がるが32/32が超過で未達。以前の同DLL短窓約15.8%差とtrace同DLL約15.1%差、今回のbaseline時系列変動を保持し、全Stepの確定利益・長期合格へ拡張しない。

TierOffでは平均17.007807→16.688324ms／19.863182→20.000541msと小差で、二回目は悪化。新28/64が予算超過（旧32/64）。初回p95、二回目medianも悪化した。Default／TierOffのこの二窓は別process・別時刻なので、一方の時間を別方のsourceだけの差へ帰属しない。数値kernelの小変更だけで64Hzへ届いたという結果ではない。

| phase平均ms | Default初回 旧→新 | Default二回目 旧→新 | TierOff初回 旧→新 | TierOff二回目 旧→新 |
| --- | --- | --- | --- | --- |
| PredictionIntegration | 1.669975→0.044173 | 1.050394→0.178174 | 0.043410→0.041977 | 0.047576→0.048397 |
| CurrentDiscovery | 4.692177→3.885159 | 7.031528→5.440928 | 3.101256→3.063400 | 3.393788→3.530450 |
| FutureDiscovery | 1.094135→1.003564 | 1.371719→1.268705 | 1.152605→1.160675 | 1.179779→1.154900 |
| Velocity | 5.074699→4.948572 | 7.527829→7.960800 | 4.225905→4.192756 | 4.941687→5.076876 |
| CandidateCoverage | 4.645072→4.272529 | 5.797010→6.057383 | 3.432647→3.295023 | 3.621340→3.630848 |
| CoverageBuild | 1.987539→1.436567 | 2.612411→2.727437 | 1.051539→1.050117 | 1.338503→1.375901 |
| Geometry | 2.313382→2.758480 | 3.521819→3.083388 | 1.925239→1.838682 | 2.124951→2.096281 |
| FinalRepair | 0.604731→0.553714 | 3.866811→2.295772 | 0.546538→0.547211 | 1.884603→1.796304 |

DefaultのPredictionIntegration／CurrentDiscoveryは両窓で低下する一方、二回目Velocity7.527829→7.960800msとCandidateCoverage5.797010→6.057383msは悪化した。未変更数式のFinalRepairも差が出ており、全mean差をJITや投影の確定CPU削減量として足し上げない。6methodのJIT境界を選んだ根拠と今回のphase観測を分け、child callee・frameworkのJITが全て消えたとは言わない。

平均割当はDefault／TierOffともW09初回292／二回目284bytes、旧CCD6,090bytesで旧新同量、測定GC0。個別hotstep／hotset／v1に出た割当増を最終v2の値で消さない。同期最適化のcold費をwarm済み窓から認証せず、freshのcold窓は別に観測する。

旧CCDはinput SHA `3510f73bd4ee1316ed294a10ffe494749704f6489df0fdb52c28f2f77412f115`をsolver変換せず用い、全pair oracle最大米間0.247919288mm／鍋0.155982284mm／床0／escape0。最終Saveは`894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`。W09品質・最終Saveは前記と同じ。oracle0.2501mm診断閾値とproduction0.25mm予算は変更しない。

fresh1,000粒→160TickはReplay16／Load32suffix／negative・copy・拒否保持が成功し、最終Saveは前工程と同じa2197。統計最大米間0.247345mm／鍋0.240479mm／escape0、32Tickごとと末尾の独立oracle最大米間0.239407mm／鍋0.165138mm。このoracleを全160Tickの独立double確認へ拡張しない。

freshのcold-drop32はMeanMilliseconds=32.544747／P95Milliseconds=95.114700／MaximumMilliseconds=106.073600ms、予算超過21/32。この値は基準とのpaired比較ではなく、初回同期コンパイルの増減をここだけで判断しない。

最終製品は`/tmp/llmge-rice-kernel-final-v2-v2/product`、Core SHA `3d938d705361bf1fa918e7e9c91c88d9d91d0f1b5b001d93adbeb9db68c43515`／Physics.RiceProbe SHA `d35e4525d842451ad25a833558a3f5eee27f8dc3855b5b0e52f4429f587d9f83`／Physics SHA `87deab839009553a6a28741c721334e64225ddc14258df1811993e0072fa9623`。final-v2-source-manifest.json／final-v2-product-manifest.jsonは同じ214source／7設定とこの製品へ結ぶ。Core7数値sourceと比較Probeは基準とbyte同一、tracked lock・global.json・Directory.Build.props・NuGet.Configは変更しない。

原本はignoredの`artifacts/physics-rice-kernel-cloud-20261012/`。runtime／r2r／hotstep／projection／tangent-zero／hotset／final-v1／final-v2の各source・product manifest、正確なcommand、Build／failed restore、focused／comparison／fresh160とsummaryを保持する。最終はfinal-v2-command.sh、final-v2-summary.json／final-v2-tieroff-summary.json、post-measurement-verification.jsonへ結び、測定後も製品・harness・入力は不変。全214source／7設定とcommitの一致はcommitted-source-verification.jsonで確認する。

SDK・compiler package cache・DLL・測定原本は送信せず、採用source／Probe・仕様／進捗と未採用patchだけを既存PRへpushする。Actionsはユーザー指示に従いskipする。Windows描画／GPU／NativeAOT実行／SDK／他CPU・worker／長期64Hzは未確認。6methodのcompile指定はその範囲へ認証を拡張しない。

残る優先はCurrentDiscovery・Velocity・Coverageの恒常処理量と時間分割の回数。JIT対策だけで予算へ届く根拠はなく、候補の集合・支持の更新・保守的なsweep／guardを同一の局所区間へさらに統合する再設計を検討する。数値式／checked順・保存結果の同一性を維持する案と、新solverとして品質0.25mm・自己再現／再開を保つ時間分割の変更を区別して評価する。制約を無断で緩めず、次の変更は実際の訪問量・同期量・品質を先に比較する。
