# BatchedのTick初回Narrowphaseと接触モデル更新 v3

2026-10-09着手、10-10確認完了。「Narrowphase一回化」の実験Batchedだけへの追加。旧RigidDynamicsWorld、Game／ECS／Lab／Consoleは切り替えない。[基盤計画](../plans/physics-batched-foundation-plan.md)の18.3bであり、[局所block／Jobs／候補pair](physics-batched-block-jobs-v2.md)を前提とする。

## 公開入口と回数

`BatchedSolverSettings.CollisionMode = BatchedCollisionMode.SpeculativeManifold` を明示選択する。既定のFullSubstepsと対照SweptPairsは維持する。sub4／iter8、Q32、fresh接触1/128m・Joint anchor／axis／limit1/64のhard capを維持する。worker数は算法・保存authorityではない。

正常TickはSolver用Narrowphase1回と、最終姿勢で候補cacheから独立したfresh品質Narrowphase1回、**合計2回**。Full／Sweptの4＋1＝5回から減る。一般CCDや任意形状・任意速度での一回化を保証しない。fallbackでやり直した分も診断へ加算する。

## 初回接触モデル

32m/s×Tick時間とprimitive外接球のTick包絡から、接続除外済みの型別候補pairを一回構築する。初回gravity適用後の速度成分最大＋MaximumRecoverySpeed/8＋全Tick gravity余裕を予測速度とし、上限32m/sに抑える。角速度予測は初回norm最大＋1rad/s、上限16rad/s。これは次のdrift前の両速度検査を条件とする予測であり、Solverの出力速度を無条件に保証しない。予測超過は候補全体を破棄して再計算する。

marginは動くBodyごとのceil(√3×予測速度)/64と、予測角速度×1/64秒×外接球半径、skin／丸め余裕の和。Staticの移動量は0。各Bodyの現在AABBを初回だけ準備し、その距離下限がmarginを超えるpairはgeometry生成前に除く。marginが8mを超える場合はclampせずfallbackする。Sphere／Box／CapsuleとPlaneだけに対応する。

接触中のBody pairは既存Narrowphaseの点・深さを使用する。双方の初期witnessを旧共有点とし、局所腕を現在姿勢へ再構成した初期projectionに初期深さを校正する。これは貫通中の真の表面witness復元を意味しない。離隔pairは有限featureのexact rational最近接を使う。Box pairは両側vertex→face、edge→edgeの336候補、curved pairはsegment距離とradiusで判定する。世界法線、別々の表面witness、符号付き間隔と安定feature IDを作る。skin-expanded AABBの距離下限で遠いpairを先に除く。BoxBoxの離隔計算にはBigIntegerの費用が残る。

PlaneはBox8頂点、Sphere1点、Capsule両端の底面候補をmargin内で保持する。Plane側は世界anchor。重なっている候補は同じ共有点と深さ校正、離隔候補は別表面点を使う。feature IDはこのmode専用であり、旧modeとのwarm一致を要求しない。

## substep更新と解法

Tick内の法線とfeatureは固定。Sphereの腕は世界相対、Box／Capsuleの腕はBody局所で保持し、現在姿勢から別々に再構成する。符号付き間隔は現在witness間projectionと初期校正から更新する。毎phaseのJacobian／massは現在Bodyから準備する。単一midpointから両Bodyの腕を作り直さない。

間隔が正ならnormal目標速度は−gap/h、normal warm・restitution・frictionは使わない。normalの非負Impulseだけで接近を制限し、離隔から正の回復エネルギーを作らない。接触後は既存のbias／softness／Coulomb内の8角形frictionを使う。

Box／Capsuleの初回と現在Quaternionのabs dotが999/1000未満、又は相対witnessの接線移動が1/16mを超えた場合は古いfeatureを使い続けない。各phaseの更新と最終poseで検査する。法線を毎phase再探索する処理を更新と呼び替えない。

## atomic再計算

速度・回転・接線・speculative geometryの証明不足、最終接触／Joint品質超過だけを再計算対象とする。overflow、無効入力、容量、bounds等の一般エラーはそのまま失敗。初回試行のworkerを完了・drainした後、Bodyとcontact／Joint warmをacceptedから完全に戻し、検査済みの同じ入力を再適用し、SweptPairsの現在pose Narrowphase4回でTickを一回だけやり直す。再試行も失敗した場合はTick／Save／LastStatisticsを保持する。

公開Settingsと保存modeはSpeculativeManifoldのまま。fallbackもこのmodeの決定論的算法に含む。派生接触モデル・予測速度・候補pair・色／graphをauthorityへ保存しない。

## 保存と統計

BATCHQ01 version3はv2と同じoffset100／104／108にJointSolveMode／ConstraintSchedule／CollisionModeを持ち、新fingerprintでmode2を許可する。v1／v2は各旧fingerprint、旧modeで読み、旧byte形式で再保存する。v1／v2のmode2はBATCHED_SNAPSHOT_MODEで拒否し、未知modeはBATCHED_SETTINGSで拒否する。途中保存の再開時は次Tickのモデルを再生成する。

`SolverNarrowphasePasses` と `QualityNarrowphasePasses` は失敗した初回と採用した再試行の実呼出しを含み、その和を `NarrowphasePasses` とする。`ManifoldRefreshes` は初回モデル生成後、Solverのphase1～3で行った更新試行数。初回モデル校正と最終証明検査は含めない。`SpeculativeContactCount` は正の間隔を持つ準備接触のphase最大、`ManifoldFallbackCount` は0又は1。Broadphase、Jobs、非競合証明も再試行分を含む。成功時だけ統計を公開する。

## 必要な確認

`eng/verify-physics-batched-foundation.ps1 -Probe Manifold`。固定高速接近・回転・入替・全6primitive pair・forced fallback、fresh品質、rest最小形状energy上限1/1024J、無入力1ragのenergy増加上限1/4J、完全warm保存のworker1／2／4・Load／Fork、拒否保持とdrain／再試行、v2再開を確認する。energyはBigIntegerの独立uniform慣性oracleを使う。短い固定fixtureの品質で一般の古い接触によるenergy増加が解決したとは扱わない。

CoreCLR／NativeAOTは同じ凍結sourceで完全traceを照合する。その後4rag／dense64、Colored Jobs4でSwept→Specの各warm16／measure16窓だけを比較する。Save／getter／hash／独立oracle／JSONは窓外。速度、割当、実fallbackを記録し、悪化も保持する。全GPU／Console／SDKや成功済み旧suiteは繰り返さない。

参照はBEPUの[Substepping](https://github.com/bepu/bepuphysics2/blob/c230dd1178d6f481d8b3f03c0f595f8ad910b725/Documentation/Substepping.md)。外側Tickの衝突判定と内側substepの接触近似更新を参考にする。固定小数点の独自契約・独立最終検査・明示fallbackは本実装の選択であり、BEPUとの数値同一性を主張しない。

162凍結sourceのCore／Native確認は完了し、全決定性field・完全保存traceが一致した。[結果](../plans/physics-large-world-progress.md#工程183btick初回narrowphaseと接触モデル更新)を参照する。dense平均はCore52.153→44.196ms、Native94.878→80.672msだが、Native p95は104.218→112.124msへ悪化。rag4は両runtimeで悪化したため既定へ切り替えず明示実験modeを保持する。64Hzは未達。私有cacheを整理し、次の変更に必要な確認まで成功suiteを再実行しない。
