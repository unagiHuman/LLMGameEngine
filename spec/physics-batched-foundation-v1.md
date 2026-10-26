# 永続数値Bodyと型別局所拘束の実験契約

初回18.1の契約記録。現在の局所ブロック・非競合Jobs・衝突候補とversion2保存は[v2契約](physics-batched-block-jobs-v2.md)を参照する。version1保存の再開は下記のscalar算法を保持する。

2026-10-09。[基盤再構成計画](../plans/physics-batched-foundation-plan.md)の18.1。公開namespaceは `Engine.Physics.Batched`。Q32.32／checked／nearest-evenの既存数学を使う新Solverで、既存Worldの数値完全一致とは異なる契約である。初回はserial固定順で、クロスCPU／他Targetは未認証。

```csharp
using Engine.Physics.Batched;
var world = new BatchedRigidWorld(bodies, planes, joints, gravity);
world.Step(); // 1/64秒。既定4 substep、各8 velocity反復
byte[] checkpoint = world.Save();
var resumed = BatchedRigidWorld.Load(checkpoint);
var independent = world.Fork();
```

Bodies／Planes／Jointsはauthoringと読取adapterで独立した配列を返す。反復内は数値slotとprecomputed Jacobian／逆effective massを読み書きし、辞書解決、Body検証、姿勢行列作成、除算、全状態flushを行わない。Topology／Geometryは不変。Body位置／回転／速度／角運動量とwarm行はacceptedとcandidateで分離し、Tick開始時一度コピーして4substepで再利用する。成功時のみownerを交換する。Fork／Loadは独立ownerとなる。

接触のnormalと2 tangent、Ball3 anchor、Hinge3 anchor＋2 alignment＋limitを型別の持続bufferで保持する。初回は共通scalar PGSの型別groupであり、BEPUの3×3／5自由度block、AoSoA bundle、Jobsは次工程。各substepの準備で現poseからmassとJacobianを作り、bias速度とsoftnessを同じvelocity rowへ組み込む。接触とJointを一つの固定反復で解き、別の全World位置行列投影を作らない。摩擦coneは内接8角形で、円形に対し最大約7.6%の摩擦低下がある。固定整数の演算順と定数をSnapshotのsolver版へ固定する。

初回は各substepに既存BVH／Narrowphaseを再使用し、最後のdrift後にもfresh接触／Jointを照合する。speculative contactを実装する前に古い接触だけでsolver substepを進めない。Boundaryには既存の姿勢、角速度、速度、角運動量、座標の数値範囲検査が残る。phase内のincremental Omegaはprivate値で、driftはworld角運動量から再計算する。

対応はSphere／Box／Capsule、Static Body／Plane、BallSocket／Hinge＋角度limit。隣接JointのBody pairは衝突除外される。Motor、Advanced Joint、kinematic／Controller、CCD、Sleep、Mesh／Hull／Compound、動的Topology編集、Queries／Trigger／Physics Materialの個別profile、Jobsはこの入口の対象外。入力で表せる非対応Shape／Joint／kinematicはconstructorで具体的な診断を返す。新settingsのsoftnessとbiasはBEPUのFrequency／DampingRatioと同じ値・式を意味しない。

`BatchedSolverSettings` はimmutable。Substepsは1／2／4／8、反復1～32。既定は4／8、CorrectionFraction1/4、Softness1/1024、MaximumRecoverySpeed2m/s、Friction1/2、Restitution0。作者が変更したsettingsは完全保存へ含める。通常Tickの時間は固定1/64、外側の実時間loopは既存hostへ後続接続する。

明示容量はBody8192／Joint32768／contact65536／候補pair262144／Plane16／Snapshot32MiB。容量、pair予算、失敗時の復旧を別に検査する。新容量は数値予算であり、全稼働の実時間性能保証ではない。原版の旧codecと上限は維持する。

完全保存 `BATCHQ01` は新Solver fingerprint、settings、gravity、Tick、完全BodyとGeometry、Plane、Joint、contact identity／local anchors／normal／Impulse、Joint warm値、payload SHA256を含む。派生spatial index、prepared response、adapter、統計、scratchは含めない。count／byte上限、ID順・endpoint、flags、Shape／Joint入力、warm値・identityをLoadで検査し、caller bytesを保持しない。旧World形式との相互Loadを暗黙に行わない。

新backendの品質hard capはfresh contact7.8125mm、Joint anchor15.625mm／axis差1/64／limit0.015625rad。旧精度の認証ではない。rest最小形状には0.9765625mmをprobeで固定する。例外・overflow・fresh残差超過で候補を破棄し、Tick／Body／warm／LastStatisticsの前回成功状態を維持する。失敗後の次Tickはacceptedからcandidateを上書きし、dirtyな派生indexも現在入力へ同期し直す。

`eng/verify-physics-batched-foundation.ps1` のBuild→Verify→CostをCoreCLRで実行し、その同じ凍結sourceからNativeAOTを作る。Native Verifyの後にIdentityで7初期＋224Tickの完全保存traceとfresh品質を直接照合し、成功後だけNative Costへ進む。品質に失敗したcaseは小さいreportに残し、計測値だけで採用しない。Costのtop合否は新backend3cellで、旧reference合否／比較成立は別field。今回の旧／新cellは両方成功した。完了後Cleanupで今回のprivate作業領域のみ削除する。初回の結果、失敗、未測定の範囲は進捗へ記録する。

Forkは初回の安全なLoad(Save())で、一般ECS／Sessionへの高速Fork接続やpage共有の性能改善はまだ含まない。LastStatisticsは最後の成功Tickのsubstep最大件数で、全測定窓の接触活動や反復数を掛けた処理総数ではない。
