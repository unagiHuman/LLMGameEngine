# 局所ブロック・非競合Jobs・衝突候補の再構成

2026-10-09の「Narrowphase一回化」は[v3の接触モデル契約](physics-batched-manifold-v3.md)を参照する。以下のv2時点の未実装記述と測定は履歴として保持する。既定Full／明示Sweptは維持し、SpeculativeManifoldは別の数値軌道を持つ明示実験mode。v1／v2の保存は旧形式で再保存する。

2026-10-09。[基盤再構成](../plans/physics-batched-foundation-plan.md)の18.2と18.3の候補生成部分。既存Worldは変更せず、実験用 `Engine.Physics.Batched` に追加する。数値品質のhard cap、対応形状／Joint、固定64Hz、二重ownerと失敗保持は[v1](physics-batched-foundation-v1.md)を維持する。

```csharp
using Engine.Core.Jobs;
using Engine.Physics.Batched;
using var jobs = new JobScheduler(4);
var world = new BatchedRigidWorld(bodies, planes, joints, gravity,
    new BatchedSolverSettings {
        JointSolveMode = BatchedJointSolveMode.LocalBlocks,
        ConstraintSchedule = BatchedConstraintSchedule.Colored,
        CollisionMode = BatchedCollisionMode.SweptPairs
    });
world.StepJobs(jobs); // 1/64秒。Step()は同じ色順を逐次実行する。
var checkpoint = world.Save();
var resumed = BatchedRigidWorld.Load(checkpoint);
resumed.StepJobs(jobs);
var cost = world.LastStatistics;
```

## 局所解法

Ballはanchor3自由度、Hingeはanchor3＋axis alignment2自由度を一つの局所ブロックで解く。Hingeのlimit0～2行はその後のscalar解法。準備時に `J M^-1 J^T + softness I` を構築し、丸めによる非対称をnearest-even平均で明示的に対称化する。3×3／5×5のQ32 LDLと逆行列を準備時だけ計算する。反復は同じ更新前速度／Impulseから全残差を読み、Int128積和を一回RNEで丸め、全deltaをchecked／clamp後に固定行順で適用する。反復内の除算、heap割当、全World行列はない。

量子化後pivotが非正の場合は、そのJointだけscalar行へ明示fallbackし `BlockFallbackCount` を記録する。overflowは候補Tick失敗のまま。`ScalarRows` は前工程の解法を比較・v1再開用に残す。新規既定はLocalBlocks／Canonical／FullSubstepsで、色順と衝突再構成は明示選択する。

## 非競合の固定実行順

contact1点のnormal＋2friction、Ball全体、Hinge＋limit全体を一つのgroupとする。入力順はcanonical contact→Ball→Hinge。Dynamic endpointだけを予約するstable greedy coloringで、同じ色に同じDynamic Bodyを置かない。Plane／Staticはread-onlyで共有できる。色順と色内group順はworker数に依存しない。旧Canonicalの軌道との数値完全一致は主張しない。

Body ID／static roster、contact identity、Joint group・limit行構成のexact照合後だけ派生計画を再利用する。準備後は各色のDynamic所有を独立に照合する。固定16groupのrangeと色ごとのjoinを全反復のDAGへ接続し、workerは候補数値ownerとそのgroupのImpulseだけを更新する。小量／幅不足／1024node超は同じ色順の逐次実行。worker数を変更して順序やrangeを変更しない。

同じ色の例外は各groupに保持し、全range完了後に色内canonical最小groupの例外を選ぶ。後続色は実行を省略し、全workerをdrainしてから元例外を返す。外部schedulerのbusy／disposed／worker reentryも入口で検査する。Save／公開統計は成功時だけ確定する。

## 衝突候補

`SweptPairs` はTick開始位置を中心に、primitiveの外接球半径、全Tickの速度上限32m/s×1/64秒、丸めとskin余裕からDynamic AABBを作る。Solverが作る新しい速度もこの上限に入る。incoming velocityだけの予測ではない。Staticはexact root AABB。stable sweepで接続除外とpair容量を検査し、型別のpersistent pair bufferへ格納する。

各substepは現在のexact root boundsがTick包絡内にあることを検査し、実overlapだけを同じ既存Narrowphaseへ渡す。結果はcanonical contact順へ戻す。Solver後・drift前は包絡の証明に必要な速度成分32m/sだけを検査し、完全姿勢／角速度検査は従来と同じdrift後へ保つ。最後には派生候補を使わない既存BVHのfresh全接触とJointを照合する。

既定sub4ではBroadphase構築は4＋最終検査1から1＋最終検査1へ減る。Narrowphaseは4＋最終検査1を維持する。この段階はCCDや、古いanchorでのsubstep実行ではない。speculative contact／persistent manifoldによるNarrowphase一回化は未実装で、18.3全体の完了とは区別する。sweepは密な包絡で二次走査が残り、全形状で速度改善を保証しない。

## 保存と診断

新fingerprintのBATCHQ01 version2はJointSolveMode／ConstraintSchedule／CollisionModeのint32をoffset100／104／108に含む。worker数、派生color／graph／pair bufferは保存しない。未知modeはLoadで拒否する。version1は旧fingerprintとScalarRows／Canonical／FullSubstepsで読み、再Saveも旧byte形式を維持する。旧のwarm authorityを新モードへ黙って変換しない。

`LastStatistics` のLocalBlockCountはfallbackを含む試行Jointのsubstep最大、ScalarRows時0。BlockFallbackCountは全substep合計。色／最大幅はsubstep最大。ScheduledJobCountは実際に提出したrange＋joinの総node数。NonconflictProofCountは色別のDynamic endpoint独立照合の全substep件数。BroadphaseBuildsとNarrowphasePassesは最後の独立quality検査も含む。CandidatePairCountは包絡候補数で、接触数や実Narrowphase実行数とは異なる。ScheduleReusedは全substepで計画を再利用した場合だけtrue。統計は完全保存のauthorityに含めない。

確認は `eng/verify-physics-batched-foundation.ps1 -Probe Stages` の最小Core／Physics／probe closureで行う。独立BigInteger局所oracle、fresh品質、Load／Fork／失敗保持、worker数、衝突候補経路、同source Core／Nativeを確認し、短い段階別Tick費用を記録する。GPU／Console／SDK／旧全suiteは対象外。私有Build／product／source mirror／stdoutは確認後削除し、小さい成功・失敗・SHA記録を残す。

新しい確認では新しいOutputDirectoryを明示する。既存原本を上書きしない。今回の確認は完了しているため、下記は次の変更時の入口例である。

```powershell
pwsh -NoProfile -File eng/verify-physics-batched-foundation.ps1 -Action Build -Runtime CoreCLR -Probe Stages -OutputDirectory artifacts/physics-large-world/stage18-new-run
```
