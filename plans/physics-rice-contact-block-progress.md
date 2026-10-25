# 球形米の支持補正を二接触blockにする検証

2026-10-15の[残留負荷の再計測](physics-rice-load-audit-progress.md)／[計測契約](../spec/physics-rice-load-audit-v1.md)：通常平均23.35／22.57ms、83/128Tickが予算超。終端static gridのbatch／SIMD、Coverage重複葉、鍋guardを次の対象へ。prepared最大成分999〜1000で単純island分割は難しい。計測用patchのみ、通常214C#／7設定は89bc556と同一。以下は履歴。

2026-10-13。[試験契約](../spec/physics-rice-contact-block-v1.md)／[再構成patch](../prototypes/physics-rice-contact-block-candidates/README.md)。同じ粒子へ作用する二接触を連立で補正するv1と、現在safeな隣接接触へ補正を先取りするv2を実装し、二W09の同一DLL OFF／ONを比較した。品質・自己Replay／途中Load・実block処理後の拒否時公開状態保持は合格。v2は支持チェック約5.4〜5.5%を減らしたが、全Stepは初回悪化・二回目改善、両窓p95は悪化し、**両版の通常採用を見送る**。通常214 C#／7設定は基準23e5f46（数値sourceはb528705）と同一で、64Hzは未達である。

## 条件と比較範囲

基準`23e5f469ac8bce52634a20a662e13d37053aadc7`の米検証対象214 C#／7設定を凍結。候補＋focusedのsnapshotは216／7、型付き入口付き217／8、実Runtime compile closureはCore7＋Physics187＋入口1＝195 C#。旧scalar＋型付き入口は215／8、実compile194。元のRiceProbe／Comparison sourceもsnapshotに記録するが、型付き入口ではcompileされない。通常Core／Physics／RiceProbe／Comparison sourceを変更しない。

SDK10.0.401／CoreCLR10.0.12／Linux x64／Xeon Platinum8573C／Release／CPU4／cgroup cpu.max=400000/100000。通常Tier／PGO／GC／affinity、既採用6methodのcompile policyを維持。AVX2=true、DynamicCodeSupported／Compiled=true、IsAotCompatible解析は有効のまま全6managed Build警告0／error0。今回の新blockをNativeAOTで実行した確認ではない。

元W09はTick128／warm5363、Tick256／warm5412、SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`／`cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。dt1024raw＝1/64秒・予算15.625ms、侵入0.25mm／repair32を維持する。元warmをcold solverへ変換しない。

各版で**同じ凍結numerical DLLと型付き入口**を使い、private flag=false／trueを別processでABBA（scalar-a→block-a→block-b→scalar-b）実行。各blockはfirst→second。dry warm32→元serialized bytesを再Load→measured32、relative0であおり、profile=true、非trace。Step(bool)だけを計時、Save／lossless gzip全byte trace／29統計・公開work／独立double品質／private診断辞書／JSONは時計外。FieldInfo配列は一回setupで作る。検証・圧縮は次Tickのcache／GCへ影響し得る。強制GCを使わず、自然GCのclock包囲差分を保持、phaseは重なるため合算しない。

v1とv2は異なるsource／製品・別時刻なので、版間の絶対meanから短縮率を算出しない。v1の10report（OFF／ON8＋旧scalar2）とv2の8reportを全保持。旧scalar二窓は機能同値の対照で、各版OFFのwarm32／measured32の全Save byte・29統計・42／17／7が一致した。旧scalar時間を今回ABBAの速度対照へ混ぜない。同一設定a／bも全byte・29／全公開work一致、時間一致は求めない。

## 実装した範囲

初期normalのsoft処理にはwarm impulseの縮小があり、hard連立へ置き換えるとcomplianceを変える。この試験は**dense支持補正の隣接canonical二行だけ**をまとめ、soft normal／摩擦／sparse・local支持を元のまま残す。支持callあたり最大4pass、Coverage／sweep guard／最大32repair／W09保存形式を維持する。

各行のJacobianはdynamic Aに−n、Bに＋n。共有dynamic Bodyが一つなら交差係数はendpoint符号積×Dot(n0,n1)、対角はdynamic endpoint数×Dot(n,n)。少なくとも一方pair、norm∈S±32、cross∈[−S−33,−S/4]に限定し、二wall／重複endpoint／不正norm／弱又は正の結合はscalarへ戻す。

対角a,c、cross=−q、補正e0/e1として、det=ac−q²、増分δ0=RNE(S·(c·e0+q·e1)/det)、δ1=RNE(S·(q·e0+a·e1)/det)。係数と補正を限定すると分子<4.43e17・det<1.8e10でchecked Int64に収まり、Int128除算を追加しない。両増分が正、残りcap（512S−oldImpulse）内の場合だけ候補にする。cap-active／releaseの全active-setを解く実装ではなく、成分を個別clampせずscalarへ戻す。

最大3Bodyのstack値で元ApplySphereNormalのQ16丸め・checked加減算をcanonical二行順に模擬し、**両方の実際の支持gateがsafeになった時だけ**canonical impulse／velocityへ反映する。行列残差だけで受理しない。2回分のdependency generation roomも事前確認。実Apply→Body generationを行ごとに更新し、両行のgateを最後の世代へstamp。velocity touched hookと後続sparseの失効を維持する。speculative例外を捕捉するのはpreflightだけで、commit後例外はStep rollbackへ伝播する。

追加固定配列無し、dryrunは最大3Body。worldにはflagとprivate診断long12（v1）／15（v2）が増える。支持の論理VelocitySolvesは成立blockでも2行として数え、実block／fallbackはprivateへ分ける。BeginのresetWork=falseでは失敗したwhole-trialのprivate仕事も累積保持する。private診断はSave／Loadの正式公開workには追加せず、自身の途中Load同値条件へ混ぜない。

## v1：双方unsafeのみ、見送り

| run／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| block-runtime-scalar-a-first | 15.972566 | 12.716845 | 33.112314 | 48.948436 | 9 |
| block-runtime-scalar-a-second | 18.147092 | 17.064540 | 33.545414 | 37.966264 | 18 |
| block-runtime-block-a-first | 17.830546 | 13.581087 | 43.123630 | 43.647930 | 12 |
| block-runtime-block-a-second | 20.967473 | 15.653842 | 47.713278 | 60.903224 | 16 |
| block-runtime-block-b-first | 15.736667 | 13.618880 | 28.622890 | 32.153661 | 10 |
| block-runtime-block-b-second | 19.108549 | 14.755515 | 40.234965 | 44.434856 | 13 |
| block-runtime-scalar-b-first | 17.260407 | 13.710956 | 33.975809 | 57.374379 | 10 |
| block-runtime-scalar-b-second | 16.952345 | 16.003949 | 31.809196 | 33.846473 | 16 |

各窓a＋b＝64Tickの平均first16.616486→16.783607ms（観測+1.01%）、second17.549718→20.038011ms（+14.18%）。全128平均17.083102→18.410809ms（+7.77%）、超過53→51/128。割当OFF292／284bytes、ON326／320、測定GC0。Velocity全体平均4.347092→4.848242ms（+11.53%）で、時間利益を確認できず見送る。

| private仕事／1Tick平均 | first | second |
| --- | ---: | ---: |
| Attempts | 4943.437500 | 5227.062500 |
| EligiblePairs | 1395.406250 | 1521.312500 |
| AcceptedPairs | 250.843750 | 264.468750 |
| IncidenceFallbacks | 3548.031250 | 3705.750000 |
| PartnerGateFallbacks | 1144.562500 | 1256.843750 |
| SolvedRows | 501.687500 | 528.937500 |
| DensePasses（複数support call合計） | 6.750000 | 7.250000 |

全Attempts650,912のうち成立32,980＝5.07%。負の結合条件に合う186,670組でも153,690（約82.33%）はpartnerが現在safeなため拒否される。bounds／cap／math／residual fallbackはこの窓で0。first支持チェック34,671.90625→36,411.90625で増加、second38,393.40625→37,209.25で減少。支持解決6,307.71875→6,406.46875／6,929.3125→6,481.9375。成立率と費用を踏まえ、safe partnerへの先取りを別v2で試した。

## v2：safe partnerへ先取り、仕事削減は確認したが見送り

先頭unsafeを維持し、partnerのe1を[−512S,512S]へ許可する。現在safeでも、その接触が先頭補正後に再閉鎖する場合を連立で先取りする。q>0ならe1>−q·e0/aでfreeδ1>0。負／zero分子やRNE後zeroはscalarへ戻し、**正の分子だけ**を既PositiveRatioへ渡す。cap／実Q16 post gate／generation／4pass等の条件はv1と同じ。

| run／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| block-v2-runtime-scalar-a-first | 15.656089 | 12.913214 | 31.901475 | 44.330111 | 9 |
| block-v2-runtime-scalar-a-second | 17.522218 | 15.346960 | 30.155294 | 33.639299 | 15 |
| block-v2-runtime-block-a-first | 17.585032 | 14.601880 | 36.424111 | 37.233504 | 14 |
| block-v2-runtime-block-a-second | 16.646223 | 13.133002 | 36.658594 | 48.832301 | 9 |
| block-v2-runtime-block-b-first | 16.430517 | 12.924976 | 38.618364 | 55.700719 | 10 |
| block-v2-runtime-block-b-second | 16.487662 | 12.932896 | 40.540951 | 49.561948 | 9 |
| block-v2-runtime-scalar-b-first | 16.802349 | 12.680449 | 33.486638 | 57.304951 | 12 |
| block-v2-runtime-scalar-b-second | 17.644697 | 16.798874 | 30.663094 | 34.036916 | 19 |

| 各64Tick集計 | first OFF→ON | second OFF→ON |
| --- | ---: | ---: |
| mean ms | 16.229219→17.007775 | 17.583457→16.566943 |
| median ms | 12.680449→13.456449 | 16.630616→12.975210 |
| p95 ms | 31.901475→36.424111 | 30.155294→36.658594 |
| max ms | 57.304951→55.700719 | 34.036916→49.561948 |
| 超過／64 | 21→24 | 34→18 |

全128平均16.906338→16.787359ms（観測−0.70%）、p9530.663094→36.658594ms、超過55→42/128。first meanは+4.80%、second−5.78%、両窓p95悪化・second最大悪化を保持し、通常採用を見送る。128samplesは二元入力を繰り返した集計で、独立128軌跡や長期64Hzの認証ではない。

| 1Tick平均の仕事 | first OFF→ON | second OFF→ON |
| --- | ---: | ---: |
| SupportRowChecks | 34671.906250→32784.218750 | 38393.406250→36267.875000 |
| SupportSolves | 6307.718750→6055.281250 | 6929.312500→6626.250000 |
| Substeps | 1.375000→1.312500 | 1.531250→1.437500 |
| SegmentRetries | 0.312500→0.281250 | 0.468750→0.343750 |
| VelocitySolves | 21714.937500→20480.093750 | 24716.906250→22461.062500 |

支持チェックはfirst5.44%／second5.54%削減。ただしVelocity平均first4.140285→4.449901ms／second4.443547→4.204203msと混在、全体4.291916→4.327052ms。FinalRepairもfirst0.484828→1.384079ms／second1.474680→0.582935msと仕事が移る。phaseは加算しない。支持走査の削減率を全Step短縮率と扱わず、連立準備・dryrunの費用とguard／repair仕事の変化を含めて評価する。

| v2 private仕事／1Tick平均 | first | second |
| --- | ---: | ---: |
| Attempts | 4606.843750 | 4963.000000 |
| EligiblePairs | 1303.406250 | 1414.562500 |
| AcceptedPairs | 619.375000 | 646.250000 |
| SafePartnerCandidates | 1070.406250 | 1183.875000 |
| SafePartnerAcceptedPairs | 386.375000 | 415.562500 |
| NonPositiveFallbacks | 684.031250 | 768.312500 |
| DensePasses | 6.375000 | 7.125000 |

全Attempts612,470のうち成立81,000＝13.23%、現在safeだったpartnerへの成立51,324は全成立の63.36%。Incidence拒否438,520、NonPositive拒否92,950、bounds／cap／math／residual0。割当OFF292／284bytes、ON300／326、測定GC0。pairの成立数増加も、時間利益の根拠とは区別する。

## focused・拒否・品質

初回outside-floor pileをx12／y−4へ置きescape0を要求したfixtureは7quality項目で失敗。独立Kernel27／Incidence5／Fallback12／DryRun3／Dense8／WarmRestore1／Codec2、Replay4／Load4、block実行prefix2・拒否3／外部復帰1は通り、最大pair0.186920mmだったが、鍋外の配置は今回の逃出ゼロ契約に合わない。失敗source・reportを保持し、quality／escape条件を緩めなかった。

Physics187 C#を全byte一致のまま別fixture-v2でpileを鍋内x0／底へ移し、拒否Step自身のblock成功数も検査した。v1 final focusedは27／5／12／3／8、WarmRestore1／Codec2、Replay4／Load4、accepted prefix2でblock12、反復拒否3の主worldでblock18、replay／loadedの拒否各Stepでもblock>0、公開Save／全統計・work／timings・diagnostic参照保持と外部復帰1が合格。分類は重複し得るため合算しない。

v2 focusedはKernel39／Incidence7／Fallback12／DryRun3／Dense9、warm／codec／Replay／Loadは同じ範囲、prefix block20・主world拒否3Stepのblock30、replay／loaded拒否も各block>0、全公開authority保持・復帰が合格。signed補正、inactive boundary、分子は正でもRNE0、cap拒否、4endpoint符号、最大4pass、odd末尾、旧CCDでflag無影響、warm直接restoreを含む。内部Step subdivision retryを制御注入して認証したものではない。soft／release／cap-active／sparse・local block／一般Sceneの品質をこのfocusedへ含めない。

18report全passed（warm576／measured576Tick）。各設定自身のReplay32／Load16suffixはSave全byte・29統計・公開Adaptive42／Coverage17／Geometry7を厳密比較。旧scalarとOFF、同設定a／bのstrict cross12本・768行は全一致。新algorithm ONとのcross8本・512行は軌道／Save／統計／work差を保持し、旧側との一致を合格条件にしない。全Tickで独立double全499,500pair／鍋・床とescape0、既oracle0.2501mm・production0.25mm／repair32を維持した。保存形式が同じことと旧軌道が同じことを区別する。

| 測定最大品質mm | scalar | v1 | v2 |
| --- | ---: | ---: | ---: |
| first pair | 0.246759895 | 0.248618366 | 0.240805400 |
| first bowl | 0.230203144 | 0.193354198 | 0.213478041 |
| first floor | 0.000000000 | 0.000000000 | 0.000000000 |
| second pair | 0.246422311 | 0.248631261 | 0.244433615 |
| second bowl | 0.208592738 | 0.193087391 | 0.227961818 |
| second floor | 0.000000000 | 0.000000000 | 0.000000000 |

## 保存原本・製品

ignored `artifacts/physics-rice-contact-block-cloud-20261013/`にconditions／run-order／正確なBuild・run commands、全source／product manifest、18report／lossless warm・measured全Save trace、20cross、失敗／成功focused、aggregate／verification-summary／source-patch-verificationを保持する。凍結sourceと製品は `/workspace/.cache/llmge-rice-contact-block-20261013/<name>/source`／`product`。型付き入口のC#は旧scalar／v1／v2で全byte同一。測定後も全source／config／製品hashを確認し、4patchから全6候補・入口snapshotをbyte再構成した。通常214／7は基準に一致する。 自分で作成した再build可能な中間6folderだけ23,762,249bytes削除し、凍結source／製品／raw traceと共有SDK／package cacheは保持した。

| 型付き製品 | Physics SHA-256 | Runtime Probe DLL SHA-256 |
| --- | --- | --- |
| baseline-runtime | `74ba7760cbc6e2ab49a43ab33ef280805b3fe059b136378e2f4df221124badb6` | `ccd2acea00a0f80d1f52f09717f514b2b36276d0a8abdb93db37839ac9b2e283` |
| block-runtime | `e1b6f1c0e816055ca12c081b48807772724fe103f30a2aa8a27d5934c688f1af` | `8d57745b596d4d97e8c9f89afe763a7175fae48833167ca78323ee7b385738b1` |
| block-v2-runtime | `030822233b257dd6b70c6d0d9c857470de2b2a9156477f4388edb00aefddf4d6` | `6533a2b2ee7f68f24eef487cd2ba6794901847fd62ec20fb8ffb940f50310eb1` |

SDK／package cache／DLL／測定原本はGitへ入れず、source patch・比較入口・契約・結果だけをpushする。Actionsはユーザー指示に従いskip。Windows描画／GPU／他CPU・ISA／新block NativeAOT／fresh1,000粒長窓／全一般Scene／長期64Hzは今回未確認で、前工程の成功へ付け替えない。

今回の二接触・隣接・負結合・単調増分という小範囲で、時間採用利益は未確認。三行以上・非隣接incident・全soft／摩擦blockまで否定した結果ではない。ただし拡張は行列準備・active-set・丸め・保存再開のコストが増えるため、成立率だけを理由に採用しない。次の別設計候補は局所時間分割と静止判定を優先し、品質と決定性／保存の契約を先に定める。
