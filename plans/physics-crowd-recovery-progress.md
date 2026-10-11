# 群衆の脚・足接触停止の修正（2026-10-10）

16ラグドール＋128 Box、368 Dynamic Body・224 Jointの元のCrowdSceneを変更せず、物理時間1秒で止まる問題を修正した。姿勢・形状・重力・自己接触・Tick8／20の入力と、接触7.8125mm／Joint15.625mm／角速度16rad/sの上限を維持する。

## 原因と修正

旧製品の診断ではTick60〜64に右大腿13／足15の接触がなく、次Tickのdriftで深さ45,568,426raw（約10.61mm）の接触が初めて生じた。SweptPairsは候補を保守的に拾うが、現在姿勢で離れているpairの予防拘束を作らない。1/64秒の移動後に品質検査で拒否され、接触を解く次Tickへ進めなかった。失敗時のSave hashは `869ecc6907f851df43b124b9aaefc9e0f23870d79d96142bd2427b207e57d348`。

新しい実験契約v5は、接触・Joint残差または内部の角速度上限違反が生じたTickだけを、受理済みBodyと保存されたwarmからやり直す。Substepsを2／4／8へ増やし、その後必要ならVelocityIterationsを最大32へ増やす。刻みを変える再試行では点法線・面摩擦／twist・Joint全laneのwarmをcoldにする。毎試行で入力を元の状態へ一度だけ適用し、合計物理時間は1/64秒を維持する。途中の失敗姿勢を表示・保存しない。

外部Impulseによる不正な速度は再試行前に拒否する。overflow・capacity・Jobs faultを回復対象にしない。最後のfresh接触とJoint検査、各substepのBody検査は維持する。最大予算でも失敗した場合はTick・Body・warm・LastStatisticsを保持して例外を返す。一般CCDや全Sceneの成功保証ではない。

v5の保存layoutはv4と同じでversion／fingerprintを区別する。v1〜v4のLoad・再Saveと従来の拒否動作は維持し、旧保存に新しい再試行を暗黙適用しない。再試行で採用したwarmは初期推定として保存され、再開判断は保存されないLastStatisticsに依存しない。

## 必要な確認

[CoreCLRのfocused結果](../artifacts/physics-crowd-fix/CoreCLR-final/report.json)は512 Tick／8秒を受理。worker1／4の全Save・fresh接触全fieldと、Tick64 Load後448 Tickのsuffixが一致した。独立した通常Narrowphaseで全Tickの接触・Joint誤差と角速度を確認した。

| 項目 | 結果 |
|---|---:|
| 再試行したTick | 18 / 512 |
| 予算再試行の合計 | 23 |
| 最大採用予算 | 4 substeps × 8 iterations |
| 元の停止Tick65 | 2×8、再試行1回、最大接触約3.57mm |
| 全Tick最大接触 | 約7.651mm / 上限7.8125mm |
| 全Tick最大anchor | 約7.815mm / 上限15.625mm |
| 全Tick最大角速度 | 約14.870rad/s / 上限16rad/s |

小さい確認は、dense64の32 Tickでv5／v4のBody・接触全field・変換Save・統計が一致して再試行0、旧v4のTick65拒否とSave保持、無効外部角Impulseの即時拒否、回復不能なSphere overlapの最大予算後の拒否とSave保持。初回検証コードの64 Body容量不足は失敗原本を残し、Crowdだけ明示8192 Bodyの検証容量へ修正した。

[NativeAOT結果](../artifacts/physics-crowd-fix/NativeAOT-final/report.json)もpassed。[runtime照合](../artifacts/physics-crowd-fix/runtime-identity.json)は数値・codec・全Save trace・接触・budget・negative testを全て照合した。Probeの最終変更はscope説明文字列だけでCore製品とNative製品への反映時期が異なったため、framework／scopeの説明metadataだけを比較対象外にし、両原本と差を保持する。数値検査を再実行して説明差を追い直さない。旧製品の受理Save hashと、新検証の明示v4 fixtureのhashも一致した。

[実GPU録画](../artifacts/physics-crowd-fix/live-final/preview.gif)は66枚全て異なる実RGBA、0〜499 Tick、wall約10.05秒のGIF。[可視run](../artifacts/physics-crowd-fix/live-final/summary.json)はwall10.092秒／Tick507（物理7.922秒）まで失敗なしで終了し、16体の倒れ込みとBoxの接触を実画像で確認した。通常DisposeのNative live／allocation0検査も通過。Step wall平均10.348ms／最大115.865msはcold・再試行を含むこのrunの結果で、画像Readback込みhostの安定64Hzとはしない。採用予算／再試行はCPU確認と同じ最大4×8／18 Tick／23回。[製品台帳](../artifacts/physics-crowd-fix/product-receipt.json)へ178入力と実行製品を記録し、可視製品のPhysics DLLはCoreCLR検証版とbyte一致した。

実効予算はLastStatistics.Substeps／VelocityIterations、追加試行はRecoveryRetryCountへ記録する。Narrowphase・Jobsなどの作業量は拒否試行も含む。失敗phase途中の時間はphase小計に入らないため、総費用には外側Step wallを使う。base1×8の最悪6試行は31 substep／504 sweep分となり、15.625ms以内の保証へ読み替えない。

## 操作と再現

```powershell
# 物理checkoutから、更新済み可視製品・Shaderを再利用。
pwsh -File eng/physics-crowd-lab.ps1 -Product artifacts/physics-crowd-lab/product-v2 -Paused

# 必要になったときだけ、このfocused確認を再構築して実行。
pwsh -File eng/verify-physics-batched-foundation.ps1 -Action Build -Probe Crowd -OutputDirectory artifacts/crowd-recheck
pwsh -File eng/verify-physics-batched-foundation.ps1 -Action Verify -Probe Crowd -OutputDirectory artifacts/crowd-recheck
pwsh -File eng/verify-physics-batched-foundation.ps1 -Action Cleanup -Probe Crowd -OutputDirectory artifacts/crowd-recheck
```

Spaceで開始／停止、Rで初期状態へ戻し、Nで1 Tick。LabのHUDと小さいsummaryへbase／採用予算・再試行回数を表示する。Scene・描画形状は従来のものを使用する。旧停止映像は履歴として保持する。

全旧suite・全root・SDK／一般ECSへの新Solver統合・他Target・長期安定性・512ラグドール認証は今回の範囲に含めない。再試行頻度を減らす予防接触は今後の性能課題。再生用の最新製品とGIF、小さい再現記録を残し、私有Build／NativeAOT中間生成物・重複製品・PNG列を回収する。

[整理結果](../artifacts/physics-crowd-fix/cleanup.json)：今回の私有cache／検証製品／旧product-v1／PNG列から199,146,867bytes（約189.92MiB）を削除済み。最新product-v2とShader、旧失敗・新成功の小記録と実GIFを保持し、共有tools／NuGet packagesへ触れていない。
