# 64Hzに向けた整数kernel・接触割当の削減

2026-10-08「15.625ms/Tickにはまだ改善が必要」の工程。既存Converged Solverの軌道・残差・保存形式を維持してCPU計算と割当を削減した。集中短窓の共有ECS中央値は約10〜11%減ったが、安定64Hzは未達。

## 実装

- `Fix64 /`は、分子rawの絶対値が`uint.MaxValue`以下なら、32bit左shiftした厳密な分子がUInt64に入る。`ulong.DivRem`で同じ商・剰余を求め、`r`と`d-r`でnearest-evenを判定する。分母`long.MinValue`、負の結果`long.MinValue`、正のoverflow、0／±Scaleの元処理を保持する。大きい分子は従来のInt128へ戻る。
- `PhysicsMath.SqrtNearest`は、既存の0・unit interval判定後、UInt64に入るradicandだけUInt64整数Newtonを使う。floor rootと`remainder > root`のnearest判定は同じ。floorの平方と更新和は範囲内で、UInt128経路と正のInt64上限を維持する。浮動小数点は使わない。
- Capsuleのroot LeafにはGeometry参照だけを加え、Segment／CapsuleBoxの元の行列評価地点で成功した完全Quaternion一致のmatrixを再利用する。検査前に準備しない。Compound child／null／Legacyは従来経路。
- CapsuleのUniqueとShapeのSortは0／1／2接触を直接arrayへ書く。同Pointは最小Feature、Featureや全identityのtieは先着を保持する。3件以上は元の安定LINQ処理を維持する。
- 既存の通常位置phase所有`RigidBodyValidationReceipt`に、Body検査とは独立したmatrix receiptを追加した。Geometryの参照identityと完全Quaternionをkeyに、Geometry一つにつき最新の成功matrixをstruct値で保持する。容量は既存scopeと同じ。phase内の成功姿勢更新では共有heap memoを作らず、満杯の未登録Geometry／Legacy／scope外は従来経路へ戻る。失敗は登録しない。Disposeで両辞書をclearし、旧ThreadStatic scopeを復帰する。
- 位置witnessのLocal変換は、元のchecked conjugate→point差分の順を維持した上で、同Quaternionのmatrix転置を使う。共役matrixと転置は各signed polynomial・nearest-evenの結果が完全一致する。World変換も同じmatrixを再利用し、各TransformとXYZ加算順は維持する。

PGS順、反復数、終了証明、接触の数値式、残差上限、Scene、Jobの実行順、保存schemaを変更していない。Bodyの全field検査をmatrix receiptで代替しない。

## 必要な確認

Windows x64／SDK10.0.401／CoreCLR10.0.12、Sampleと必要な依存だけRelease Build。完成Productは警告0／error0。最初のbaseline BuildでCore Compile item置換に重複が出たため、Filename条件による正確なRemoveへ修正し、成功Buildだけを計測した。

- [整数oracle](../artifacts/ragdoll-small-kernels/numeric/report.json): product891／division1708／vector2716／matrix190／root722／friction192ケースpassed。小さい分子の適用境界・符号・RNE／overflow、UInt64の平方・nearest閾値・2の冪前後と独立乱数を、BigInteger除算と独立平方比較のoracleへ照合した。
- [接触oracle](../artifacts/ragdoll-small-kernels/contact-oracle/report.json): 110確認passed。公開Betweenとの照合だけでは共通Sort変更を独立検証できないため、前工程の28ケースの全expected／actual接触hash・件数とも直接一致を確認した。
- [最終集中窓](../artifacts/ragdoll-small-kernels/late-final/report.json)と[旧mode短窓](../artifacts/ragdoll-small-kernels/compatibility-old/report.json): 各175確認passed。raw World／共有ECS／Game、逐次／4workerの全保存と対象eventを受理済み原本へ照合した。Game eventは比較範囲外。
- [混在Scene](../artifacts/ragdoll-small-kernels/scene-final/report.json): 581確認passed。元Converged原本の全128Tick state／event hash、Joint／接触の証拠、反復合計1886／最大99が一致。逐次／4worker／途中再開、受理前ECS失敗の元pair保持も維持した。

kernel変更後に必要なCPU確認だけを行った。旧mode全446、GPU／Lab／Console／Native／CI／長期試遊は反復していない。

## 短い同条件比較

開始commit `024ebb6`のCore／Physics sourceを私有Compile overrideへ取り出した改善前Productと、通常Sourceの完成Productを使用。baselineの5 Compile item以外は当時未変更のSourceを通常Compileした。追加したphase cache2fileもbaseline Build時点では元HEAD。baseline source blob、各段階のProduct DLL／設定hashと最終Source hashを残す。既存の全Legacy flagによる比較ではない。

同じ受理済みTick112から113〜114の2warm、115〜122の8timed。別processを逐次実行、`DOTNET_TieredCompilation=0`。Stepは数値World・ECS所有pair検査／encodeを含み、外側のSave／event encode／hash／disk／GPUは時間外。rawだけphase timing有効。[改善前](../artifacts/ragdoll-small-kernels/late-before/report.json)／[中間](../artifacts/ragdoll-small-kernels/late-kernels-v1/report.json)／[最終](../artifacts/ragdoll-small-kernels/late-final/report.json)。

|対象|前 中央値ms|後 中央値ms|前 最大ms|後 最大ms|
|---|---:|---:|---:|---:|
|raw World、逐次|27.13990|23.11070|33.9435|30.9496|
|raw World、4worker|26.60365|23.30155|30.5252|30.8718|
|共有World＋ECS、逐次|28.84080|25.94315|38.4660|31.1787|
|共有World＋ECS、4worker|28.18705|25.20445|30.9846|26.2990|
|Game Step、逐次|29.30315|25.36440|31.5069|26.7895|
|Game Step、4worker|29.09200|24.87420|31.3409|27.4400|

共有ECSの中央値は逐次10.05%／4worker10.58%減。8Tickのall-thread割当は逐次81,721,760→67,078,184bytes、4worker82,948,424→68,303,992bytesで約18%減。rawは約24%減。raw4workerの最大は小幅に悪化しており、全外れ値改善とはしない。単一大IslandのJoint位置は逐次で、Job一般性能の改善率ではない。

raw逐次の位置phase平均18.22406→15.31815ms、内訳Joint6.98925→6.27481、geometry7.48589→6.17708、correction2.64293→1.94229ms。位相平均をStep中央値へ加算しない。最終でもraw位置phaseだけで予算の大半を使う。

通常tieredのSceneは32warm後の96Tickで、逐次中央値8.48945／最大36.0624ms、4worker8.47270／35.1824ms。前工程の37.04／36.53msは別runの観測なので、その差から直接の改善率を主張しない。通常短窓・固定JIT集中窓・描画／IPC込み長期実時間を分ける。

## 記録・整理と残務

[比較](../artifacts/ragdoll-small-kernels/comparison.json)／[Source](../artifacts/ragdoll-small-kernels/source.json)／[Products](../artifacts/ragdoll-small-kernels/products.json)／[整理](../artifacts/ragdoll-small-kernels/cleanup.json)／[完了](../artifacts/ragdoll-small-kernels/completion.json)を保持する。今回のBuild／obj／CLI／baseline overrideと、元の受理済み原本へSHA照合した4つの重複checkpointを削除し、共有工具／NuGet供給と受理済み原本は保持する。

解決済み削除先のcheckout内境界・全ancestor／childのreparseと、重複checkpointのSHAを確認した。cache738file／199,724,451bytesと重複4file／190,612bytes、計742file／199,915,063bytesを削除した。JSONデータを保持してLF改行へ整え、12file／182,598bytesの小さい結果とidentityを残した。

15.625msの安定64Hzは未達。残る主費用はJointと接触が互いの残差を壊す位置連成とCapsule幾何。反復1886／最大99は今回減っていない。次の大幅な改善では、treeのJoint応答と接触を同じ拘束空間で解く明示Solverの検討が必要。既存32row projectionを無条件64へ増やすとdense factor／inverseの費用が増えるため、単なる上限変更を改善扱いしない。未使用Hinge Frame段階の計算削減も、元の例外地点を省く場合は既存modeへ暗黙投入しない。一般rig・複数ragdoll、長期／描画込み、Native／他Targetは未確認。
