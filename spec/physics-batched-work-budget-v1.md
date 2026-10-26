# Batchedのsubstep・反復数比較契約

19.1は既存Q32 Solverの設定を変える明示実験。公開既定4substep×8反復、旧World／制作入口・codec／品質上限を維持する。設定は既存 `BatchedSolverSettings` のSubstepsとVelocityIterationsだけを変え、SurfaceManifolds／SweptPairs／LocalBlocks／Coloredを使う。

候補は事前固定の4×8対照、4×4、4×2、2×4、2×2、1×8、1×4。採用順位は1×4→2×2→1×8→2×4→4×2→4×4→4×8で、性能ノイズやRuntimeに依存せず品質受理だけから選ぶ。各候補の期待される品質拒否は原本に残し、全候補評価の失敗と区別する。対照の品質拒否は工程失敗とする。fresh接触1/128m、Joint anchor／axis／limit1/64、最小支持接触1/1024m、無入力支持energy増加1/1024J／rag1の1/4Jを緩めない。

少数の密集箱／rag／Ball／Hinge／stack／slide／spin／最小支持と混在／高速gapを短く評価する。候補受理後はserial／Jobs4、追加worker、Load／Fork suffix、失敗保持／drain／retryを確認する。異なる予算間の軌道全byte一致は要求せず、同じ候補の同入力再実行、同Runtime／worker／保存再開と同source CoreCLR／NativeAOTは完全保存一致を確認する。

`eng/verify-physics-batched-foundation.ps1 -Probe Budget`。Verifyの固定品質選択をCostが読み、評価を再実行しない。同productの対照と受理候補をpaired warm16／measure16でTickごとに交互に実行し、先行順も交代する。主時計はStepだけ、Save／getter／fresh品質／結果出力を時計の外へ置く。割当は全threadで各Step時計の外に取得し、GCを強制しない。測定Tickの対向再実行／全統計と最終Save・独立品質を計測外で照合する。別paired profile8でCollision／Preparation／Solver／FinalQualityを分け、主窓と別窓を混同しない。

受理は今回の明示fixtureと短窓に限定する。任意Scene、一般CCD、長期・crossCPU、512組やhost全体の64Hzを保証せず、APIの既定へ一般化しない。結果・採用判断・cache整理は[進捗](../plans/physics-large-world-progress.md)、後続の持続manifold／worker構造は[工程計画](../plans/physics-work-reduction-plan.md)へ。

19.1の受理結果は1substep×8反復。既存設定を明示して利用する：

```csharp
var settings = new BatchedSolverSettings
{
    Substeps = 1,
    VelocityIterations = 8,
    ContactSolveMode = BatchedContactSolveMode.SurfaceManifolds,
    CollisionMode = BatchedCollisionMode.SweptPairs,
    JointSolveMode = BatchedJointSolveMode.LocalBlocks,
    ConstraintSchedule = BatchedConstraintSchedule.Colored
};
```

1×4はrag接触、2×2は無入力energyで拒否。4×4／4×2／2×4はprimaryのみでenergy未確認。選択設定はSnapshotへ保存され、外側の固定64Hzを変えない。実験Batchedの試用結果であり、旧WorldやGame／Lab／SDKへ自動適用しない。
