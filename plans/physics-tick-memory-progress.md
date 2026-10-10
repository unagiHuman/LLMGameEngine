# Tickの一時割当・状態コピー・拘束準備の削減

2026-10-08。開始点`a9a2c7e`、物理用`codex/physics-controller-next`。毎Tickの一時配列・状態コピー・重複検査・拘束準備を削減した。長期計画8／9章、W46の最適化とraw回帰、W47の代表Scenarioに対応する。テスト制作向けのWindows CoreCLR CPU確認であり、安定64Hz・出荷受入とは区別する。[元の連成Solver](physics-coupled-position-progress.md)／[公開計算・保存契約](../spec/physics-coupled-position-v3.md)。

## 実装と維持する条件

- Coupled位置Solverに1Step専有workspaceを追加。前後の姿勢のmetricを独立した2slotに保ち、row／mass／response／factor／CSR／RHS／solve／接触batch／pose適用用配列を再利用する。必要な領域をclearまたは全上書きし、数値factorは毎回現在poseから再構築する。generationとleaseで古いprojection・重複使用を拒否し、別candidateや再入factoryは元割当へ戻す。
- dimension別の保持はprojection合計16、内部接触batch8、外側witness16まで。満杯は通常割当へ戻す。全row Body index列が完全一致するsymbolicだけ最大16件を同じStepの4substepで共有する。旧pose／数値factor／warm multiplierを共有しない。World間・worker間のpoolや永続scratchは追加しない。
- 全Bodyの復元用と通常接触用コピーを分離してStep内で再利用。反復receiptは各substep開始時に無効化する。Coupled batchの未使用cloneを除去し、support-firstの安定順を同じ二分配列で保持する。Sleepなしのcontact列は私有geometry列を読み、filterコピーを避ける。接触準備の私有Body receiptは完全query成功後のArray.Copyで更新する。
- 速度Solverの固定3×3行列は、最初の成功したGaussian消去からswap／divisor／factorを記録し、同じphaseの後続RHSへ元のdivide／subtract順を再生する。inverseへ置換せず、pose不一致やphase開始で記録を無効化する。metric／Joint準備用配列をStep内で再利用し、同時Islandは別slotを所有する。旧CCDは従来どおりこのJoint準備へ入らない。
- 私有Ragdoll Forkで不変binding／animation／recovery配列を共有。内部Session同期の余分なPhysics Forkを除去し、同じ現在poseのimmutable ECS成分を同期後照合に再利用する。私有World参照＋Tick、不変配列、固定root／schema／system定義の成功検査を再利用する。一般ECS callback前の骨限界検査、毎Tickのcurrent pose／entity／protected成分／pending handle検査、完全pair受理は保持する。

全641／642／643の軌道・演算順・checked overflow・残差上限・snapshot形式を維持する。公開getter／Saveの独立コピーと外部Loadの全検査も保持する。trusted readはEngine.Physics.Session内部だけに限定し、一般ECS callbackへ私有Worldを渡さない。

## 必要なCPU確認

SDK10.0.401／CoreCLR10.0.12、Windows x64 Release。Sampleと既存CCD再開用Probeの必要な依存だけBuild、警告0／error0。[Source](../artifacts/ragdoll-tick-memory/source.json)／[Products](../artifacts/ragdoll-tick-memory/products-after.json)は実行対象の識別であり、全repository・依存のfreezeではない。GPU／Console可視／Native／SDK配布／全旧suite／長期運転は今回追加実行していない。

|確認|結果|
|---|---|
|[変更後128Tick混在Scene](../artifacts/ragdoll-tick-memory/scene-after/report.json)|772確認passed。逐次／4worker／再開・限界・fallback・失敗元pair保持。公開配列変更のowner隔離と、ForkのRecovery／Animation更新の独立性を4確認追加|
|[変更前Scene](../artifacts/ragdoll-tick-memory/scene-before/report.json)／[直接比較](../artifacts/ragdoll-tick-memory/comparison.json)|変更前768確認passed。変更後の全128State／event hashが変更前Productと元643原本の双方に一致。保存4種も双方の原本に一致。反復536／最大11、fallback0を維持|
|[変更前集中短窓](../artifacts/ragdoll-tick-memory/before/report.json)／[変更後](../artifacts/ragdoll-tick-memory/after/report.json)|各229確認passed。Tick90からraw World／共有ECS／Gameの逐次／4worker、warm2＋timed8。元pairと全eventを照合、Game eventは対象外|
|[旧641](../artifacts/ragdoll-tick-memory/old641/report.json)／[旧642](../artifacts/ragdoll-tick-memory/old642/report.json)|各175確認passed。受理済みcheckpoint／原本に6routeの全数値pairが一致|
|[既存Joint18 CCD再開](../artifacts/ragdoll-tick-memory/legacy-ccd/report.json)|再開1確認passed。既存Tick4から128suffixの全payloadと最終Worldを元原本へ直接照合。新TOI配置・CCD拡張の確認ではない|

## 短い性能結果

同じTick90入力、TieredCompilation=0、warm91–92／timed93–100。Save・hash・ログ・disk・GPUは外側計測から除き、ECS／Game内部の通常transaction／検査／encodingは含める。割当は全threadのmanaged bytesで、常駐量やGC停止時間の測定ではない。MBは10進。

|経路|中央値ms：前→後|最大ms：前→後|割当MB/Tick：前→後|
|---|---:|---:|---:|
|World逐次|12.517→12.267|17.408→18.782|2.544→1.561（38.6%減）|
|共有ECS逐次|13.089→12.657|18.452→20.165|5.293→3.896（26.4%減）|
|Game逐次|12.863→12.493|19.432→20.487|5.538→4.135（25.3%減）|
|World 4worker|14.557→11.687|30.167→18.089|2.667→1.691（36.6%減）|
|共有ECS 4worker|14.096→11.977|18.982→17.376|5.432→4.042（25.6%減）|
|Game 4worker|12.951→11.538|18.654→17.534|5.677→4.281（24.6%減）|

単一短窓の観測で、CPU scheduling／JIT／GCを分離していない。逐次の最大値は悪化しており、外れ値が一律に改善したとはしない。4worker raw平均のPosition9.433→6.101ms／Velocity5.311→4.798msも同じ短窓の観測である。

TieredCompilation=1の通常Sceneは初期32Tickを除いた96Tickで、変更後の逐次中央値8.000／最大23.567ms、4worker中央値8.356／最大24.228ms、15.625ms超4／3Tickを観測した。今回の変更前は中央値15.518／14.562、最大70.084／40.385msで、前工程のa9a2c7e計測から大きく変動している。この大きな比率を確立した改善率に使わない。全条件・原本を比較記録に保持する。

## 整理と残務

本工程のProduct、build／restore／CLI cacheと、元原本に一致した生成snapshot／CCD payloadの重複だけを削除する。643／641／642／CCDの受理原本、共有工具とNuGet共有packageは維持する。小さい結果、source／product／入力識別、比較と削除記録を本工程のartifactへ残す。

[削除記録](../artifacts/ragdoll-tick-memory/cleanup.json)：804file／206,701,735bytesを削除し、13file／288,408bytesを保持した。再帰削除前に解決済み絶対pathが本工程内にあることと、全祖先・子孫にreparse pointがないことを確認した。

安定64Hzは未達。通常Sceneと集中短窓の最大値が15.625msを超える。現在poseの拘束・接触計算、一般ECSの候補／entity成分コピーと完全encoding、逐次Joint位置phaseなどに費用が残る。新643の可視確認、任意rig・複数ragdoll・実get-up、出荷受入は別工程。
