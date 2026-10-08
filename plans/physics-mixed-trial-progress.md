# 混在ラグドールの未確認経路・試用確認

2026-10-08の依頼4項目を既存の実装・受入記録と照合し、未着手だった明示Converged Solverの可視Lab／Console確認を実施した。試用段階の短い確認であり、成功済み旧modeの全回帰を繰り返さない。

## 4項目の現在地

|依頼|現在地|
|---|---|
|共有Worldへの接続|実装・確認済み。15骨をWorldのsubsetへ対応し、床・Dynamic箱3個と同じ物理Tickで解決。全18BodyのPoseをECSへ一括同期する。[共有World進捗](physics-shared-ragdoll-progress.md)|
|混在Sceneと制作入口|Game／Lab／Consoleに実装済み。Hit ragdoll／Launch box、Physics／Recovery／Animation、完全保存／再開を使用できる。今回、新Solverの可視経路を確認した|
|必要な確認・性能改善|同modeの逐次／Jobs／途中再開と接触残差検査は前工程で確認済み。今回、可視保存・cold Restart・固定時間Playを追加確認。短窓約6.4msまで改善済みだが、接触集中最大約41msは残る。[計測条件・原本](physics-ragdoll-64hz-progress.md)|
|記録・整理・コミット|今回のSource／Product／Shader identity、短い受入report・再開checkpoint・必要な画像を記録し、私有Build／cacheと重複生成物を削除。変更を専用branchへコミットする|

Recoveryは固定表示をAnimationへ補間する操作で、普通の箱と数値World／ECSは継続する。物理で立ち上がるget-up制御ではない。接触・下降・傾きを確認したが、完全な横倒しの成立条件は今回認証していない。

## 今回の追加

- Labの`--ragdoll-mixed-converged-gpu-smoke`から既存の短い混在操作を実行できる。pending／RecoveryのLoadとAnimation終端でConverged選択の保持を検査する。
- Consoleの`--profile ragdoll-mixed-converged --verify-mixed-trial`は、混在Sceneの保存・cold Restart確認に固定時間Play／Pause／手動Step／Load確認を続ける専用入口。ほかのverify modeとの同時指定を拒否する。
- 固定時間確認の`gpuVerified`とscopeは今回の実Vulkan captureに合わせる。CPU確認では従来どおりfalseとなる。

Solver、許容誤差、演算順、Scene、保存schemaには変更を加えていない。今回の変更に対応する確認入口だけを実行し、数値581確認／旧446確認や旧GPU suiteは反復していない。

## 短い確認結果

Windows x64、SDK10.0.401／CoreCLR10.0.12、Sample／Lab／Consoleと依存をReleaseでBuild、警告0／error0。固定SlangからForward／Shadow／UI Shaderを生成し、別生成のSPIR-V／reflection bytes一致を確認した。可視実行はLab→Consoleの逐次実行。

[Lab report](../artifacts/ragdoll-mixed-trial/lab-visible/report.json)は20操作／18frame、4確認passed。2回のStep x32による箱↔骨contact、pending Save／Load、Recovery Save／Load、Animation復帰、Game／物理／ECSの共通Tick、Converged選択保持を確認した。実[Physics画面](../artifacts/ragdoll-mixed-trial/lab-visible/ragdoll-mixed-physics-window.png)はTick64、箱contact4。native765／765、live0／allocation0、Fence45／45、poisonなし。

[Console report](../artifacts/ragdoll-mixed-trial/console-visible/report.json)は27操作・20確認passed。別PIDのcold Restartでpending命令・Game bytes・画像・4 workerを保持し、完全Load、Recovery中の数値World／ECS継続、Animation復帰、不正hit／破損Loadの旧状態と画像保持を確認した。続く固定時間Playは64Hz・最大8Tickの自動batch、Pause後のTick保持と手動1Step、完全保存のLoadと古い時間負債の破棄を確認した。[固定時間診断](../artifacts/ragdoll-mixed-trial/console-visible/fixed-loop.json)は自動11Tick、catch-up2回、最大batch8、破棄wall時間0.093594秒。この短いUI遅延の確認を長期64Hzや処理性能の計測として扱わない。

Consoleの2 Runnerはnative85／85＋935／935、全live0／allocation0、Fence8／8＋54／54、両ALC unload、正常終了。可視表示は実Vulkan Color readbackをWin32／GDIへ描く256×256プレビューで、direct GPU Presentではない。

## 再現入口と証拠

BuildとShader準備後、Lab DLLに`--ragdoll-mixed-converged-gpu-smoke --shaders <fixed-shader-directory> --log-level test --output <new-directory>`を渡す。Console DLLには`--physics-development --root <checkout> --project <Samples.PhysicsController.csproj> --program <Samples.PhysicsController.dll> --profile ragdoll-mixed-converged --shaders <fixed-shader-directory> --runtime CoreCLR --log-level test --verify-mixed-trial --output <new-directory>`を渡す。出力は既存directoryを再利用しない。

試遊はConsoleの`eng/physics-console.ps1 --profile ragdoll-mixed-converged`、Lab DLLの`--show-ragdoll-mixed-converged`から入る。従来の`eng/physics-lab.ps1`はこの明示modeを転送しない。操作・保存契約は[共有World仕様](../spec/physics-shared-ragdoll-v2.md)、Solver選択は[64Hz仕様](../spec/physics-ragdoll-64hz-v1.md)、Playは[固定時間仕様](../spec/physics-fixed-timestep-loop-v1.md)を参照する。

証拠は[Source](../artifacts/ragdoll-mixed-trial/source.json)、[Product](../artifacts/ragdoll-mixed-trial/products.json)、[Shader](../artifacts/ragdoll-mixed-trial/shaders.json)、[整理記録](../artifacts/ragdoll-mixed-trial/cleanup.json)、[完了記録](../artifacts/ragdoll-mixed-trial/completion.json)。残すcheckpointはLabのRecovery／AnimationとConsoleのpending／paused Physics。共有工具・NuGet供給、前工程の受理済み原本は保持する。

範囲・reparse・duplicate checkpointのSHAを確認して、今回の私有生成物679 file／137,509,953 bytesを削除した。完全Inspectはmode／Tick／Body数等の小さい要約と原本SHAへ集約する。必要な短いtest操作logとnative／ALC正常回収の原本を残す。

## 次の性能対象

後続の[接触集中区間の準備削減](physics-ragdoll-contact-cost-progress.md)で、下記root AABB／Joint行列の重複計算を削減し、同mode保存／event一致と短い性能比較を確認した。以下の両案未実装という記述は本工程時点の履歴。接触集中最大36.53msの観測はあるが、安定64Hzは引き続き未達。

接触集中時の位置Joint／接触の連成を短いTick112窓で改善する。read-only auditでは、primitive Sphere／Box／Capsuleの受理済みbroadphase AABBと重複するleaf AABB計算、Joint FrameのQuaternion行列と既存immutable Geometry成功memoの重複が候補となった。両案は未実装・未計測。公開Body検査、Compound／Hullの子境界、接触順、同mode hash・残差上限・失敗時保持を維持し、受理済み同mode原本と比較してから採用する。

実get-up、任意rig／複数ragdoll、完全横倒しの試験条件、長期／描画込み64Hz、Lab自動固定更新・Pose描画補間、Native／他Target・SDK全exportは別工程。
