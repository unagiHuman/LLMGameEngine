# 現行50Hz版の全体負荷と改善候補（2026-10-15 JST）

**全体の主対象は接触探索・準備で、診断時計の約59〜61%。次が速度解決の約22〜23%。未試行の改善候補はあるが、小さな重複削減だけで安定50Hzになる根拠はない。** 今回は調査と計測を行い、通常の物理コード・品質・solver設定は変更していない。対象は1,000粒のSphereAdaptive／固定50Hz／TickAligned50。一般Worldや描画全体のprofileではない。[計測契約](../spec/physics-rice-aligned50-audit-v1.md)／[再現](../prototypes/physics-rice-aligned50-audit/README.md)／[全集計](../prototypes/physics-rice-aligned50-audit/results.json)。基準HEAD `7d70d09c4202dfb84448d6b4d33918ab55a90eb7`。

## 通常時間と内訳

前工程のuncapped製品を再利用し、元W11二入力から半秒warm25→元保存再Load→半秒測定25。相対0でToss。独立processの計時OFF→ON→ON→OFF、各窓2process×25標本。通常速度はOFFの直接Step外時計だけで判断する。

| 通常版・ms/Tick | first | second |
| --- | ---: | ---: |
| mean | 20.373569 | 24.612139 |
| median | 18.175711 | 15.943308 |
| p95（nearest rank） | 37.846320 | 60.658721 |
| max | 45.646139 | 137.763287 |
| 20ms超過 | 22/50 | 20/50 |

合計42/100Tickが超過し、安定50Hzは未達。同じ通常source・Save・仕事量でもOFF各processのmeanはfirst19.554196／21.192942、second20.778773／28.445504msで変動した。前工程の62/100とは別cohortで、今回の時間差を最適化利益として扱わない。cgroup throttling増分0と測定GC0は確認したが、OS待機・周波数・JITなどを今回の尾の原因から除外したわけではない。

内訳は同一数値／consumer DLLでCollectTimingsをONにした別processの診断値。ON外時計mean23.612005／25.146870ms、OFFとの差は+15.90%／+2.17%だった。JIT・実行環境の変動も含むため、差を時計の純overheadと解釈しない。以下の割合の分母はそれぞれONのTiming.Total23.606530／25.139510ms。

| 排他的な主phase | first ms / % | second ms / % |
| --- | ---: | ---: |
| Preparation | 13.9128 / 58.94 | 15.2490 / 60.66 |
| Velocity | 5.5165 / 23.37 | 5.5488 / 22.07 |
| Geometry | 2.4479 / 10.37 | 2.3051 / 9.17 |
| Position | 0.7867 / 3.33 | 1.2309 / 4.90 |
| Integration | 0.0318 / 0.13 | 0.0269 / 0.11 |
| 主phase外 | 0.9109 / 3.86 | 0.7788 / 3.10 |

| Preparation内の診断scope | first ms | second ms |
| --- | ---: | ---: |
| CurrentDiscovery | 4.4832 | 5.3811 |
| FutureDiscovery | 2.1658 | 2.6243 |
| CandidateCoverage | 5.3026 | 5.8779 |
| ContactRows | 1.3499 | 0.9783 |
| CoverageTreeQuery（Coverage内） | 2.2653 | 2.0548 |
| MotionGuard（Coverage内） | 1.5584 | 1.9832 |

FinalRepairは1.399986／1.770174ms＝全体の5.93%／7.04%だが、Preparation・Position・Geometryをまたぐ重複scope。これらへ足さない。仮に全repairが消えても、この診断窓の上限は約6〜7%であり、最終投影だけを全体の主対象にするのは狭い。全repairを消せるという提案ではない。

Integrationは約0.1%で、重心積分だけのSIMD・並列化は現在の主要対象ではない。通常Stepの割当は平均399.36／427.52byte、測定GC0なので、大量割当やGC対策もこの窓の第一優先ではない。

## 速度解決と小scopeの追加観測

通常236入力と一致する私有copyの5C#だけに粗い時計とcounterを追加し、別製品4processで各窓50標本を採った。private long29個＝232byte field payload、新配列0・per-row時計0。全Save・公開workが通常版と一致した。try/finally・counter・属性を含めJITの形が変わるため、次の値を通常時間や期待短縮量へ足し引きしない。観測製品の外時計mean19.331826／20.794802msが通常版より小さくても最適化の成果ではない。

| private scope・ms/Tick | first | second |
| --- | ---: | ---: |
| 支持core | 2.204716 | 2.585379 |
| Relax全体 | 1.177512 | 0.909645 |
| 摩擦batch | 0.712550 | 0.602184 |
| normal batch | 0.362228 | 0.440716 |
| BuildPairs | 1.768173 | 1.842148 |
| ContactResidual | 0.603529 | 0.656556 |
| 最終公開分類 | 0.133063 | 0.126790 |
| repairの鍋loop | 0.103373 | 0.139698 |
| PairMarginExhausted | 0.025345 | 0.014815 |

Relaxには内部のnormal・clamp等を含み、それらは上の独立batch時計には含まれない。ContactResidualはEnsurePairsを、EnsurePairsはmargin／場合によりBuildPairsを含む。BuildPairsは全呼出し合計であり、最終Geometryだけの時間ではない。支配scopeも小scopeも、内側全処理を除けるわけではない。

## 次に試す候補

### 1. Coverage木queryのstackless化

[BuildAdaptiveCoverageNode](../src/Engine.Physics/Grains/RiceGrainAdaptiveCoverage.cs)は既にpreorderの連続nodeを構築する。子のbounds合成を終えたあと既存Left欄へsubtree終端を記録し、queryをhit時index++／miss時subtree終端jumpへ変える余地がある。RefitはParentを使い、Left／Rightの後続用途はqueryだけ。新配列なしでpush2回・popとstack配列アクセスを省ける。

対象queryは約2.05〜2.27ms、node訪問149,451／148,364回/Tick。候補・overlap比較数は減らないため、この全時間を短縮見積に使わない。従来の木SIMD（都度pack／128B化）とは別案。最初は旧stack配列を残したOFF/ONでDFS順、node／leaf訪問、append順、pair容量拒否prefixまで一致させる。

### 2. 50Hzの非dyadic算術を専用化

[支持cutoff](../src/Engine.Physics/Grains/RiceGrainAdaptiveSupport.cs)の既存高速路は、dt.Rawが2の累乗のときだけ働く。50HzではSupportCutoffDivisorReuses=0で、全50,959／48,957 gateがfallbackした。`D=dt.Raw`、`L=-InternalDepth/2-gap`として、dirty行で `C=ceil((65536*L-32768+(L&1))/D)` を準備すれば、同じRNE閾値を `speed<min(Target,C)` で判定できる候補がある。既存配列を再利用する。

ただし今回、旧式の第二節（積・RNE・gap加算）への実到達は20,454.80／20,452.12回/Tick、cutoff準備は10,215.04／7,932回だった。**前計算の一般除算1回で省ける積は平均2.00／2.58回**にとどまる。約5万gate全部の積を消せると見積もらず、準備費込みの全Step比較で採否を決める。Dotと支持solve自体も残る。

既存のspeed／gap安全域、`0<D<=65536`、signed ceil、元のchecked Dot・短絡・積・加算の例外順を維持する。前計算overflowは無効cacheにして旧式へ戻す。dyadicの既存高速路は保持する。

同じ非dyadic問題として、[SphereGapTarget](../src/Engine.Physics/Grains/RiceGrainSphereRows.cs)のpositive-gap一般除算にも余地がある。50Hzで到達する有限D別にJITの正確な定数除算を使わせ、RNEと範囲外fallbackを保つ案。近似逆数は使わない。対象回数は未計数なので、先にpositive-gap回数・D分布を数える。上の支持gate数をこの除算数へ流用しない。

### 3. Current／Futureの早期打切りを再調査

合計約6.65〜8.01msと最も大きい接触discovery scope。[RecheckAdaptivePair](../src/Engine.Physics/Grains/RiceGrainAdaptiveCandidates.cs)は、有効warmへ戻る一部のpairでも先にFutureImpactを計算する。axisNear・既知slot・非overflowを証明できる範囲でwarm driftを先に判定する候補がある。その他は旧順fallbackを残す。

ただし旧64Hz観測のFuture-before-warm機会は89.28／136.88回/Tickにとどまり、新50Hzの件数は未計測。大scope全体が削れる案ではない。同RelativePositionのSeparated pairでMarginを共有するRoot削減や、sparse Currentの二度目Body gateをdirty rosterへ置き換える案も残るが、まず今回の入力で機会と実費を測る。旧64Hzのhit率を新50Hzへ外挿しない。

### 4. normal行の配置変更、その後にSIMD

[normal行](../src/Engine.Physics/Grains/RiceGrainSphereRows.cs)は88Bで、pairに不要なWallVelocity24Bもhotデータの間にある。壁速度を別領域へ移し、hot行を64Bにすれば、normal／支持の読み込みとcache負荷を減らせる可能性がある。既採用の接線144→112B化とは別案。追加cold領域の容量、wall identityとの対応、公開NormalRowBytesの意図的な診断差を含め、独立候補として比較する。順番を変えて接触を同時solveする案とは分ける。

SIMDをさらに試すなら、その後に同一接触のDotや摩擦2軸の整数積を対象にする。signed32→64積の成立範囲、checked演算順、fallback、pack費を含めて比較する。接触間には速度の逐次依存があり、単純な並列化では同じ軌道を保てない。既にstatic grid SIMDは採用済みであり、SIMD化そのものを高速化保証とは扱わない。

### 5. 小さな重複削減

- **Sphere最終分類の距離共有**：Half=0で同じlocal点のLengthRawをInsideDepth2回＋escape1回、全測定Tickで各1,000粒が鍋境界より下。毎Tick2,000回のRootと不要なaxis方向回転を省ける。ただし分類scope全体が約0.13msで、全体改善の主役にはならない。先行Bound／軸検査、InsideDepthの外側膜、airborne／escapeの異なる半径とY境界を保つ。
- **同Tick成功receiptによるmargin再走査省略**：BuildPairs／ContactResidual直後、位置変更前のEnsurePairs内の重複確認。元々PairMarginExhausted全体が約0.015〜0.025msなので低優先。maxPairs更新や必要なPreparePairKernelsは残す。
- **SolveBowl(false)の未使用速度算術**：repairでは不要なcontactOffset・surfaceVelocity／Crossを必要分岐へ移す。対象鍋loop全体が約0.10〜0.14msで、削減はその一部。省くchecked算術が拒否しない範囲の証明またはfallbackが必要。
- SphereのContactResidual二端点共有、Grid.Buildのcell結果共有、初期48KB copyの配列交換も低優先。追加管理費と実費を個別に比較する。

Coverage／Currentの共通和は基準時点が違い、単純融合ではchecked prefixと書込順を保てない。minX／Mortonのsortも候補順と空間木で用途が別。既見送りのcommon局所更新・2/4worker探索・木SIMD・packed Morton・半Tick上限を、新しい成立条件なしに繰り返す優先度は低い。

## 検証と引継ぎ

計12report／600 warm・measured行／24 gzip列の全Save bytes・SHA、29統計・公開work42／17／7、独立499,500 pair／鍋／床oracle、自己Replay25／中間Load13が一致した。比較14組、escape0、whole-Tick Retry0、最大侵入は球間0.246049mm／鍋0.230566mm／床0。測定GC0、全process cgroup throttling増分0。private counterの非時計値も反復間一致。独立レビューで通常236入力と製品hash、変換後5source・29field・集計を照合した。

通常228C#／8設定は前工程の計測済みuncapped candidateと全byte同じ。通常の新Buildは不要で、観測runtimeだけoffline Build（警告0・error0）。SDK10.0.401／.NET10.0.12／Debian13 managed Linux／AVX2・4CPU。観測copyの初回freeze先をdefaultの別cacheに作った操作は、Build／engine実行前に今回用pathへ移動し、新規manifestだけを修正して記録した。既存source／製品／旧測定原本は変えていない。

原本はignored `artifacts/physics-rice-aligned50-audit-cloud-20261015/`、私有観測copy／製品は`/workspace/.cache/llmge-rice-aligned50-audit-20261015/`。SDK／DLL／cache／全測定原本は送信しない。通常の最適化採用は0件で、上記候補の速度利益は未検証。品質0.25mm、repair32、fixed50Hzは維持。Windows可視描画／GPU／NativeAOT／他CPU・ISA／長期安定性は今回測定していない。
