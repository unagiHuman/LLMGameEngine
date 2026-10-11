# 米の最適化からエンジン共通部分への反映

2026-10-11。[契約](../spec/physics-engine-feedback-v1.md)／[米の前工程](physics-rice-roster-progress.md)。一般物理にも成立する平方根の厳密hintと、摩擦対角の外積再利用を反映する。

## 適用範囲

PhysicsMathのUInt64平方根を、米で使ったMath.Sqrt hint＋隣接整数平方によるexact floor確認へ変更した。米のGrainVector.Rootもこのinternal helperへ直接接続する。新公開APIやsnapshot fieldを増やさず、Q32.32／Q16.16の結果は保つ。unit値の整数gate、high64!=0のUInt128 Newtonとlong範囲拒否、旧restoring選択はそのまま使う。浮動小数点の値は探索hintであり、整数確認後の結果だけを返す。

RigidFrictionSolverの初回PreparedMetric構築で、Kxx／Kyyだけを専用対角helperへ変更した。Metric(d,d)の同じ接触腕Crossを二度求めず、一度成功した値を共有する。初回摩擦準備一接触あたりCrossを4回削減し、混合Kxy・各Fix64丸めと左結合・inverse inertia順・cache寿命・layout・warm・反復を保つ。

一般RigidDynamicsWorldにはnormal／friction準備やBodyMathのphase cacheが既にある。米のtrial cache・位置世代・prepared候補bitmapは、それぞれの所有と候補寿命を証明せず転用しない。Batched PointRowsのOctagonBounds重複とBall／Hinge block対角共有、旧RigidContactWorldのnormal mass反復cacheは次の候補として残す。radius0からchecked residual計算全体を飛ばす変更は採用していない。

## 比較条件と原本

基準は凍結`0cd92cfd83f05749af4ff3566fdcf733ac701281`、前工程の最終Physics SHA `fe6d29b0e2ddd6cf1a966d2f4acc3891a979b652c5045818b0a90b4c1e15cde2`。製品を`/tmp/llmge-physics-feedback-baseline/product`へ保存した。原本は`artifacts/physics-engine-feedback-cloud-20261011/`の新directoryへ置き、前工程の原本へ追記しない。

SDK10.0.401／CoreCLR10.0.12／Release Linux x64のfocused managed検証・有界kernel／代表World測定に限る。PGO・GC・affinityを変更しない。kernelの局所利益とWorldの全Step時間を区別する。Windows描画／GPU／NativeAOT／SDK／他CPU・worker／長期64Hzは今回の確認範囲へ含めない。

初回WorldProbe BuildはnullableのCS8600／CS8602と、Assembly.GetTypeのtrim解析IL2026／IL2075で失敗した。原本は`world-build.log`へ保持し、Probeの型取得をassembly-qualified literalと非null inner exception束縛へ修正する。productionの数値処理を変更した失敗ではない。Raw Box fixtureの最小半径も、実行前に旧公開Validate範囲へ修正した。

初回の基準側`baseline-verify`は、横並びのGeometry Sphereが自然に分離し、body/bodyの非zero摩擦event2件に対して終端cache0件となるため、Probeの実cache被覆gateで失敗した。平方根・対角検査と4World各32Tick／Load・Fork16 suffix自体は完了したが、このrunを合格として扱わない。途中JSON／logとstage1 source／製品manifestを保持し、Geometry fixtureを重力支持の垂直stackへ修正した。合否を緩めず、最終Probeは4World全ての32Tick／再開も必須とする。production DLLと数値sourceはこの修正で変えていない。

## 数値・代表Worldの主要確認

最終Probeの`feedback-verify`は旧・新とも成功。独立BigInteger参照との平方根67,777case（UInt64内66,670、Int64overflow795）、摩擦対角2,311caseが一致した。対角結果は成功1,357／Overflow952／DivideByZero1／旧RIGID_DEFINITION1。腕減算、Cross丸め・accumulator、逆質量、geometry逆慣性等の最初の例外も一致する。

Raw Box／Raw Sphereの回転・摩擦、Geometry Sphere異質量の垂直stackとPlane、普通4Body＋BallSocket／接触の4Worldを各32Tick受理した。全Save・Body・Contact・イベント・job統計の権威hash648項が旧新一致し、全4例でLoad16suffix／Fork16suffixと親の不変性を確認した。非zero摩擦eventは125／128／256／2,048、非zerocache行は30／32／64／512、warm Tickは各32。stackのbody/body摩擦event128／cache32を実際に通す。今回のWorldは品質拒否を誘発しておらず、Worldの拒否保持成功とは主張しない。変更に直結するkernelのchecked拒否は上記の旧式一致で確認した。

## 初回の有界測定

同じProbeのbaseline process→candidate process各一回、JIT／PGO／GCの既定を維持した。kernelはwarm10,000、固定operand 24／30／16 ×1,024callを32sample、代表Worldはwarm8＋measured16、Save／oracle／reflection binding／JSONは時計外。kernel／Worldのchecksumと最終Save／24Tick event traceは旧新一致、割当は同量、測定内GC0。synthetic corpusを実際のphase分布とは扱わない。

| 対象 | 中央値ms 旧→新 | 平均ms 旧→新 | p95ms 旧→新 |
| --- | --- | --- | --- |
| UInt64 sqrt（24,576call） | 1.2886→1.1731 | 1.345553→1.233109 | 1.5691→1.7038 |
| mixed UInt128 sqrt（30,720call） | 2.2233→2.1775 | 2.232175→2.247872 | 2.3192→2.5262 |
| 摩擦対角（16,384call） | 15.9600→22.5982 | 20.951863→27.169228 | 19.6775→86.0162 |
| Raw Box World Step | .6148→.5790 | .649956→.600206 | 1.0088→.8389 |
| Raw Sphere World Step | .4500→.4708 | .475588→.505994 | .6834→.7673 |
| Geometry stack Step | .7296→.7146 | .737381→.740631 | .9586→.9487 |
| Joint＋contact Step | 3.3325→3.1305 | 3.391681→3.157937 | 4.0124→3.4657 |

UInt64中央値約8.96%短縮、mixed平均とp95は悪化した。摩擦の別process中央値約41.59%悪化を保持する。新helperの処理量減から速度利益を推定せず、同一candidate assembly内の旧Metric／新Diagonalを交互に直接呼ぶ追加の有界比較で、別process／時系列とdispatch分岐の影響を絞って採否を決める。成功値を探す反復は行わない。全World性能利益はこの短い増減だけでは未確定。

## 米への共通helper接続

前工程と同じW09／1,000粒／Tick128・warm5,363／dt1,024raw、input SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`。同process独立ALC・交互順でwarm32＋あおり32TickのSave全byte・整数29統計が旧新一致した。measured32のAdaptive／Coverage／Geometry work全fieldと品質もcross-product一致、各自Replay32／Load16suffixも全workが一致する。独立全pair oracle最大0.246759895mm／鍋0.230203144mm／床0、escape0。

米全Stepは平均19.575765→19.050975ms、中央値14.968058→14.902828ms、p9556.451788→39.743793ms、最大57.514169→71.307661msへ悪化した。15.625ms超過14→13/32、64Hz未達。呼出thread CPU平均19.576692→19.037198ms、割当平均292bytes／最大384bytes同量・測定GC0。米Rootの式は同一helperへの移動なので、全Step差をこの共有の確定効果とはしない。前工程の同一DLL対照約15.8%差と今回の短い一般World増減を保持し、全体速度利益は未確定。

## 同一processの摩擦比較と採用

初回の摩擦別process悪化を解消する疑問に限定し、追加`feedback-paired-cost`を一回実行した。同じcandidate assembly内の変更していない旧Metric(d,d)と新MetricDiagonalをtyped delegateへ束縛し、TrialMetricのoptional分岐を外した対称loopで、同じ16入力×1,024call・各warm10,000・交互優先32pairを測った。input SHA `b352b81b5b96cfe838c647d57a3533d995792352972afe42794eaa1ecde9638d`、result SHA `01bee46f3e562c9668f2849fd137902e591487fabe300c2d2e3c608a98a55294`、全sample checksum `448043435060224` が一致する。

中央値15.5508→13.3734ms（14.00%短縮）、平均15.688934→13.416763ms（14.48%短縮）、p9517.3728→15.2809ms、最大17.6818→15.7634ms。32/32pairで新側が短く、pair差中央値−2.23105ms。両側割当0／測定GC0。別process／時系列／dispatch分岐の影響を減らす診断であり、scheduler／JIT、最初のloop wrapperのtier変化まで除去したものではない。初回別processの悪化結果を置き換えず、全World高速化へ拡張しない。

数値・例外・保存の一致と、重複外積の明確な削減、同一process局所利益を根拠に摩擦対角を採用する。平方根共有も採用する。一般World全Stepは初回の増減と米の64Hz未達をそのまま残す。

## 最終製品・再現と残務

対象BuildはWorldProbe／RiceProbeとも警告0／error0。最終測定用directoryは`/tmp/llmge-physics-feedback-stage1/product`で、Physics SHA `7d811d2ce2d4ab04d44963c7edfafd838867a8535da02b4b30213126c7d027bc`、Core `c982d3cca5b14a4a11d6da8dd0abac4096c52f4f05202f3bcfc8c18979ef3774`、RiceProbe `536c8949d1937ebcd55983c1333ccae47572676b35d3ed5b0887753378890a44`、WorldProbe `abb33b808d2ebb583456fe0031104fd2b20c0e2f4505e83e4b8217ee4c1884e8`。同じ最終WorldProbeへ旧Physics／Coreだけを重ねた`/tmp/llmge-physics-feedback-baseline/world-final-product`を一般旧側に使う。

追加paired用は`/tmp/llmge-physics-feedback-paired/product`、Probe SHA `301c6ce22bf245ab13ffb43b158c6dcf0b189d2f3df42df4a80d1b711666afa6`。Physics／Coreは上記測定用と同じSHAを使用する。追加診断を別製品へBuildし、既に測った製品や原本を上書きしない。初回失敗とstage1 manifest、最終一般／米run、追加paired runは別directoryに保持する。

C#入力はunique217（Core7／Physics183／WorldProbe12／RiceProbe14／比較1）。`final-source-manifest.json`は一般／米測定時点、`paired-source-manifest.json`は最後の追加CLI込みのcommit時点を固定する。差はProbe2fileだけで、数値productionは同一。`final-product-manifest.json`／`paired-product-manifest.json`が各測定製品を結び、`general-verification-summary.json`／`cost-comparison-summary.json`／`rice-integration-summary.json`／`paired-cost-summary.json`へ集約する。新診断の追加後へ旧WorldProbeの測定値を付け替えない。

一般診断入口は`Engine.Physics.WorldProbe --case feedback-verify|feedback-cost|feedback-paired-cost --runtime CoreCLR --variant baseline|candidate --output <new-absolute-directory>`。pairedはcandidateの新Diagonalを必須とする。今後はBatched接触のOctagonBounds重複、Jointの既に作った対角値の共有を、それぞれのchecked順・softness／scratch寿命を証明した小変更として検討する。米側は現在接触discoveryとnormal／friction／supportの更新範囲・二重準備削減を続ける。Windows描画／GPU／NativeAOT／SDK／他CPU・worker／長期64Hzの認証はしていない。

米側の続きは[現在接触・行準備の再利用](physics-rice-preparation-progress.md)／[契約](../spec/physics-rice-preparation-v1.md)。6箇所の重複準備削減を実装し、全Save／29統計・既存workと新7公開workの自己Replay／Load一致を確認。初回normal準備量はprivate診断で別観測する。31/64Tickが予算超過で64Hz未達、速度利益は未確定。原本・悪化結果は専用進捗へ記録し、本書の共通helper工程の測定を保持する。
