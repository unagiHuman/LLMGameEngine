# Batched PointRowsの摩擦境界再利用

2026-10-15。親`94c5ec5`。[共通物理への反映](../plans/physics-engine-feedback-progress.md)で残したOctagonBoundsの重複を単独で比較する。

- 対象はBatchedConstraintSolver.SolveContactのPointRows経路。同じradiusについてClampOctagon内で既に成功したside／diagonalを呼出元へ返し、接線impulse適用後の二度目の境界計算を省く。
- checked整数の式・丸め・演算順・clamp順・impulse適用順は維持する。既存3引数ClampOctagonは残し、warm準備等の呼出側を変えない。radius0からchecked処理全体を省かない。
- 公開API・settings・固定dt・反復数・品質上限・保存形式・Jobs順は変更しない。side／diagonalはstackの局所値で、cacheや追加永続fieldは持たない。SurfaceManifoldsは変更しない。
- 最大2実装系統（root=通常物理・比較環境・文書、補助=専用Probe）、独立レビューは読取のみ。Buildとengine実行はrootが直列で行う。

## 比較と完了条件

同じcompiled Probe／Coreを使い、親と候補のPhysicsだけを差し替える。Linux x64 CoreCLR、固定SDK10.0.401、Release、既定GC／JIT／affinityで比較する。source／製品／コマンドを新しいignored artifactsへ記録し、元runを上書きしない。

PointRowsの摩擦あり代表World、friction0とSurface対照を短く確認する。各Tickの完全SaveのSHA256／全LastStatistics／独立最終pose品質、Load／Fork suffix、変更に関係する失敗時の旧状態保持と修復再試行を確認する。baselineとの全hash・全統計一致を要求し、閾値を緩めない。直接の全bytes比較は同版のLoad／Fork suffixと計時最終Save対untimed Replayで行い、旧新各Tickのbytesを直接比較したとは記述しない。

時間は同じ入力・warmと測定長の独立process ABBAを一度行う。Step本体だけを計時し、Save／getter／品質／JSONは時計外。平均・中央値・p95・最大・割当／GCを報告する。全Worldの安定利益が確認できなければ高速化達成とは呼ばず、悪化も残して採否を決める。対象演算の削減を全Stepの同率短縮へ読み替えない。

Windows／GPU／NativeAOT／SDK再配布／他CPU／全旧suite／長期性能は対象外。米用RiceGrainWorldと一般Jointの対角再利用・旧RigidContactWorldの有効質量cacheは変更しない。
