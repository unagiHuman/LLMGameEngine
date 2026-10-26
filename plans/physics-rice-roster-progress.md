# 球形米の初期候補共有・未来集合走査の進捗

後工程は[米の知見から共通物理への反映](physics-engine-feedback-progress.md)／[契約](../spec/physics-engine-feedback-v1.md)。UInt64平方根のhint＋整数確定共有とRigidFriction対角Cross再利用を実装し、一般数値／4World再開・米の厳密一致を確認。UInt64局所約9%・同process摩擦約14%短縮、初回悪化を保持し全World利益は未確定。以下の計測・「次」は米roster工程時点の記録として保持する。

2026-10-11。[契約](../spec/physics-rice-roster-v1.md)、[前工程](physics-rice-geometry-progress.md)。明示SphereAdaptive／Sphere／W09で、受理終端の静的候補を次Tickへ共有し、dense Futureが準備済み接触を再訪する仕事を省く。**初期gridは27/32・21/32Tickで再利用、Future訪問は約39%減。全Save／29統計・品質と自身の全公開work再現性を維持したが、全Step速度利益は未確定で64Hz未達。**

## 実装

初期gridは、受理終端の静的BuildPairsが成功し、全candidatePositionがpairOriginと完全一致するときだけ共有する。次trialでvalidを一度消費し、accepted位置全rawとrevisionを再確認する。候補全tuple・順序と旧成功Buildのrevision増分を保ち、Load／拒否後／外側retryや証明がない場合は元の生成へ戻る。追加候補配列はない。位置repairの統計だけからhit率を推定せず、比較Probeでprivate boolを時計外に観測する。

Futureは現在rosterのrankを8KBのprivate bitmapへ保持する。ActiveかつContactSlot>=0かつ今回activate済みの行だけを省略し、Unknown／Separated／inactive Activeは従来のexpiry・checked短絡式と順序で訪問する。whole trial／current discovery／mapping全交換で消去し、prefixとstate変更で更新する。prepared bitsをword単位で既存subsetへ加え、残りの訪問を併合し、新rowが0の成功時だけ従来と同じ集合を直後guardへ渡す。

追加のFuturePreparedSkips／FutureRankWordsは派生公開workであり、accepted時だけ公開する。候補数、保存、warm、固定小数点の丸め、解法、0.25mm／repair32は維持する。private grid boolはLoad直後にcoldとなるため、自身の公開workとは別の処理量観測である。

## 比較条件

基準は凍結`af2b01868cdd08b4a8a5ccccbf126dc05ca01714`。SDK10.0.401／CoreCLR10.0.12／Release Linux x64／worker1／profile true、traceとmarkerは無効。各warm32後に同じW09 warm入力へ再Loadし、各32Tickを同processの独立ALCで交互先行順に測る。Save／29統計／oracle／work取得／自己検証は時計外。共有判定・sealとbitmap管理の費用は全Step時計に含める。tiering／PGO／affinity／GC設定は変更しない。

測定原本は`artifacts/physics-rice-roster-cloud-20261011/`。前工程の同一DLL対照で約15.8%のmean差があったため、短い二窓の時間差を確定高速化率へ拡張しない。

## 全Stepと処理量

| 窓 | mean ms 旧→新 | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初回あおり | 21.932→20.535 | 16.944→16.989 | 53.253→51.598 | 54.564→53.658 | 22→20 |
| 二回目あおり | 24.177→23.486 | 21.354→19.424 | 42.101→51.070 | 51.260→53.552 | 24→22 |

`final-first`／`final-second`の値。CPU平均も21.921→20.528ms／24.171→23.490ms。測定内の自然GCは全世代0、旧新とも割当292／284byte/Tick。新側42/64Tickが予算超過する。二回目p95／maxの悪化を含めて保持し、短い窓の平均低下だけから安定64Hzや確定改善率を主張しない。

| 実訪問・再利用（Tick平均、hitは件数） | 初回 旧→新 | 二回目 旧→新 |
| --- | ---: | ---: |
| 初期grid hit | 対応なし→27/32 | 対応なし→21/32 |
| FuturePairVisits | 29,335.500→17,782.219 | 31,271.156→18,992.813 |
| SubsetRosterVisits | 30,512.344→18,959.063 | 32,151.531→19,873.188 |
| 新FuturePreparedSkips | 対応なし→11,553.281 | 対応なし→12,278.344 |
| 新FutureRankWords | 対応なし→459.625 | 対応なし→489.969 |

Future実訪問は39.38%／39.26%減少した。既存Adaptive workの差はFuturePairVisits／SubsetRosterVisitsだけで、GuardPairVisits／GuardProofReuses・支持・摩擦など他の既存field、CoverageWork／GeometryWorkは毎Tick旧新一致した。省略したFuture rankはguard集合から除かない。

CoverageBuildの計測付き平均は2.659→1.457ms／2.715→1.794ms、FutureDiscoveryは1.214→1.070ms／1.170→0.997ms。これは管理費込みのphase観測であり、初期grid単独のkernel計測や全Stepの確定利益とはしない。hit率は測定窓の実boolであり、Load直後の最初のTickはcold。位置修正の公開PositionRepairs=0から全Tick共有可能と推定しない。

## 検証と再開

初回Buildはreflectionから読むprivate boolがCS0414へ該当した。該当field一つだけに理由付き警告抑制を置き、警告0／error0で対象ProbeをBuildした。失敗原本は`stage1-build-failed.log`へ保持する。

新Future fixtureは本来Step入口で行うBeginPersistentContactsを呼ばず、generation0の空hashをFindPersistentが探索し続けた。最初の実行とstage2／stage3は中断し、stderr checkpoint・MethodInfo lookup cacheでactual zero-row phaseへ特定した。初期化を本来の順に追加し、oracle・ケース・合否条件を緩めずstage4で全て通過した。途中Build／中断stderr・空の未完report directoryを保持する。診断attachは通常sandboxとescalatedの両方でソケット接続に失敗し、CPU sampleは取得していない。性能runは全てこの検査終了後、traceなしで行った。数値productionはこのfixture修正前後で不変。

- Adaptive27ケースと既存支持／行／subset／予測／SIMD／幾何fixtureが通過。新InitialGridCache12ケース（拒否3を含む）、FutureRanks54ケース（境界39／lifetime9／checked3うちoverflow2／zero-row＋guard2／authority1）も通過。stage4 stderrに各完了checkpoint、JSONに合否を保存する。
- 初回／二回目のW09 warm保持入力でwarm32＋測定32の全Save bytes・29整数統計が旧新一致。独立double oracleの測定最大米間0.246760／0.246422mm、鍋0.230203／0.208593mm、床0、逃出0。各製品自身のReplay32／16Tick checkpoint後Load16suffixでは全Save／29統計と、追加2fieldを含むAdaptive／Coverage／Geometry全公開workが一致した。private grid boolはcache処理量であり、このLoad比較へ含めない。
- 旧SphereCcd／W08の同入力warm32＋測定32も全Save／29統計・品質と各自Replay32／Load16suffixが一致。最終Save SHA `894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`。今回は旧CCD12fixtureの反復ではない。
- profileなしfresh1,000粒→160Tickを実行。Replay16／Load32suffix／negativeとcopy・拒否保持が通過、最終Save SHAは前工程と同じ`a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`。位置統計最大米間0.247345mm／鍋0.240479mm、逃出0。32Tickごとと末尾の独立oracle最大米間0.239407mm／鍋0.165138mmを全160Tickの独立double検査へ拡張しない。

205のCore7／Physics183／RiceProbe14／比較Probe1 sourceを`final-source-manifest.json`へ凍結。private Buildとproductは`/tmp/llmge-rice-roster-stage1/`、独立比較Probeは`/tmp/llmge-rice-roster-harness/`、基準は`/tmp/llmge-rice-roster-baseline/product`。最終stage4Probe Buildと独立比較Buildはいずれも警告0／error0。以後source変更なしで上記全runを実行した。新製品とinput hashは`final-product-manifest.json`と各reportへ保存する。SDK／package cache／測定原本はpush対象へ入れない。

| 保存製品／入力 | SHA-256 |
| --- | --- |
| 基準Physics（af2b018） | `89488919082fc094143204ecae60a83cc9286ad053876f8bd1428418721c6ef3` |
| 最終Physics | `fe6d29b0e2ddd6cf1a966d2f4acc3891a979b652c5045818b0a90b4c1e15cde2` |
| 最終Core | `56a9448cc394277fb7784fe0f9c14ad43b3fb9363e9205a92c2030b075000d08` |
| 最終RiceProbe | `816f5925d08f3588d7b05243ff7deede30db8905725a285bf3afb1d981599006` |
| 比較Probe | `fe5d0ba0201aa335171c037a2b9da6acaa6597db30fa7194dc8eeec89bcc36fc` |
| 初回W09 Tick128／warm5363／dt1024 | `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834` |
| 二回目W09 Tick256／warm5412／dt1024 | `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593` |

初回測定の最終Saveはfresh160と同じa2197、二回目は`1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`。同じCore sourceのprivate再BuildでCoreのSHAも変わったが、Core7sourceの全hashは前工程と一致する。CoreのSHA変化をCore数値source変更とはしない。SDK固定・private artifactsとlock overrideでtracked Windows依存lockは変更していない。

## 次の対象

CurrentDiscoveryは新平均4.004／4.159ms、ContactRowsは1.784／2.043ms、Velocityは4.422／5.274msでまだ大きい。次は現在接触の証明・witness準備を変更範囲に限定し、normal／摩擦／支持行の重複準備を減らす。固定小数点の順序を守れる範囲で、同call内のendpoint allowanceと証明判定の重複も調べる。疎経路は今回の二窓では主負荷ではないため、疎専用cacheの配列・管理費を先行導入しない。

Windows描画／GPU／NativeAOT／SDK／他CPU・worker／長期host64Hzは今回の確認対象へ含めていない。PRは既存branchへ更新し、mainへmergeしない。GitHub Actionsはユーザー指示に従い`[skip ci]`で省略する。
