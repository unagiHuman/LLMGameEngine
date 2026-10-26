# Batched Jointの既準備対角値共有

2026-10-15、親`2aff1d3`。Ball／Hingeのblock準備で、MakeRowが既に求めたsoftness前の対角値を共有する。[前工程](../plans/physics-batched-octagon-reuse-progress.md)の次の一般側候補。

結果は[試行記録](../plans/physics-batched-joint-diagonal-progress.md)へ記載。全体の安定利益がなく通常採用0、以下は保存した試作patchの契約である。

## 数値と寿命

MakeRowのkとBlockMetric(row,row)は、線形A項→線形B項→角A項→角B項を同じFix64演算・左結合・丸めで計算する。MakeRowはk>0／softness加算／逆数を成功してからout kを返す。Jointの行準備からblock準備までbody mass／response／poseと行は変わらない。

既存JointBlock.Inverseの先頭3／5laneを、各Joint行準備からblock反転までの一時領域として使う。全metricを別stackへ完成させてから同じInverseを反転結果で上書きする。既存block配列の確保をconstructorへ移し、0件は既存空配列のままにする。追加field／配列／ScalarRow payloadは増やさない。coldの確保時点は変わるため、全構築費が消えたとは扱わない。

scratch書込前にPreparedを無効化し、成功Prepareごとに全基底3／5laneを上書きする。Load／ResetFrom／失敗retryでreceiptを復元・転用しない。ScalarではPrepared=falseでinverseを使わない。PrepareJointBlocksは全Joint行準備直後に一度だけ呼ぶ内部経路であり、単独・連続再呼出しをしない。

対角以外の両方向metric、softness整合検査→checked加算→SymmetricAverage、反転・fallback、Hinge limit行は元通り。公開API／settings／snapshot／固定dt／反復／品質上限を変えない。

## 比較と完了条件

最大2実装系統（通常Physics／Probe・比較・文書）、独立レビューは読取。Build／engineは直列。新しいprivate source／製品とignored artifactsへ原本を保存し、旧runを上書きしない。Linux x64 CoreCLR Release、固定SDK10.0.401、既定JIT／GC／affinity、同compiled consumer／CoreにPhysicsだけを差し替える。

Ball／Hinge混在ragdollとBall chain、static端点、回転・異質量、Hinge limit0／1／2行の混在、softness0、Scalar／Surface／Jointなし対照を短く確認する。旧新の全Tick Save SHA256／全24統計／独立最終pose品質の一致、同版のLoad／Fork suffix全bytes、Joint chainの実late拒否保持／drain／修復retryを要求する。

代表3条件はwarm16＋measure16の独立process ABBAを一度比較し、平均／中央値／p95／最大／割当・GCを報告する。Stepの準備を含めて計時し、Body getter／Save／oracle／JSONは時計外、LastStatisticsは時計外struct copy。各版の実最終Save全bytesと別untimed Replay、全Tick統計を比較する。数値・保存・寿命に問題があれば通常採用しない。時間の増減・cold確保移動も残して採否を決め、仕事削減から全Worldの速度利益を推定しない。好結果まで再測定しない。

Windows／GPU／NativeAOT／SDK配布／他CPU／全旧suite／長期性能、米用Worldと旧RigidContactWorldは対象外。
