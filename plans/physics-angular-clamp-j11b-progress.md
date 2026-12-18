# J11b 角速度の制限（2026-12-18）

[前回](physics-boxes-contact-speed-j11-progress.md)の続き。作業枝 `codex/physics-j11` に `origin/engine` の e2007116 を取り込んだ cc6acfe6 が比較基点。統合・公開は未実施。

## 変更と再現

- [回転の契約](../spec/physics-rotation-v0.md#j11b) に従い、速度解・積分の結果を最大 16 rad/s に制限。作者の超過入力、演算範囲、残差の検査は維持。形状の古い warm 行は必要時に破棄。Batched の再試行と拒否は現状維持。
- `RigidDynamicsWorld.LastStatistics` などで直近の成功 tick の対象数、回数、切り詰め前の最大角速度 raw を確認できる。保存は変更なし。Load・Restore 成功時はゼロ。
- CostProbe の `--boxes P2 default 600 <新規絶対パス>` は通常の Step。P1 は 1,000 箱、P2 は 64 箱を目標に毎 tick 4 個を追加。末尾 flat は初期回転なし。水平条件の faces は明示選択、resume はその中間で Save → Load、default-resume は既定の中間復元。NativeAOT の箱単独実行は BoxProbeOnly=true で作る。
- Samples.ThreeJs の `ecs-e2 <出力先> --floor --gpu2 --fps 64 --ticks 600` は窓あり、床高 −3.5 m。40 個ずつ 75 tick で 3,000 個に達して維持。比較用の --floor-grid は 56×56 の独立配置。通常の E2 は変更なし。

## 確認と残件

既定の P1 回転あり／水平は 121／180 tick 目、P2 は 70／72 tick 目に接触残差で停止。位置解の収束が次の課題。接触解法を変えると既存の軌道と保存に影響するため今回は変更せず、StepWithBoxFaces と StepChangesWithBoxFaces を残した。水平四点解は両方 600 tick、J11 の全 tick の保存ハッシュと一致。P2 は回転あり既定 69 tick と水平四点解 600 tick で CoreCLR／NativeAOT 一致。

E2 は密集時 96 tick 目に同じ残差で停止。独立配置は 600 tick 成功、3,000 個の Step 中央値約 1,171 ms。64 Hz 未達。Physics.Probe は基点から dynamics-cache-unknown-rejected で停止し、総合合格は未確認。SDK build、IR・replay・skeleton の回帰は実施していない。実測と試験差分は共通ルートの `artifacts/physics-j11b/report.md` を参照。
