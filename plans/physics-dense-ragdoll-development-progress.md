# 密な接触の64Hz性能とラグドール制作接続の進捗

2026-10-08の「密な接触の64Hz性能とGame／Lab／Consoleへのラグドール統合」への対応。前工程 `cc946ab` をbaselineとして、同じ固定小数点の接触処理を再利用し、独立したラグドールGameと可視Labを制作環境へ接続した。[前工程](physics-ragdoll-and-contact-solver-progress.md)／[Game・Lab・Consoleの公開契約](../spec/physics-ragdoll-development-v1.md)を参照する。テスト制作のための工程で、出荷受入とは区別する。

## 接触性能の現在地

Windows x64 CoreCLR .NET 10.0.12、測定processのみtiering0、64Body、2 warm＋8 Tick。時間とallocationは同期 `World.Step` のみで、Save・hash・disk IO・Inspect・描画は計測外。[baseline](../artifacts/physics-dense-ragdoll/before64/report.json)と[最終production DLLの今回](../artifacts/physics-dense-ragdoll/accepted64/report.json)を同じfixtureで比較した。allocationは現在threadの累積割当で、保持中のメモリ量ではない。

|case|旧中央値 ms|今回中央値 ms|今回8回の最大 ms|旧割当 bytes/Step|今回割当 bytes/Step|
|---|---:|---:|---:|---:|---:|
|離れたSphere|1.38125|0.53695|0.7137|1,047,008|287,144|
|同じXのStatic Box|0.79425|0.4023|0.4909|1,047,008|287,144|
|独立BoxとPlaneの接触|103.96385|10.57445|13.6588|16,278,960|3,405,128|
|独立HullとPlaneの接触|131.2493|10.69775|11.5238|24,688,048|3,405,128|
|Sleep Sphere|1.70265|1.56495|1.8349|3,898,920|3,917,848|

密な2ケースは、相互に接触しない64Bodyが同じPlaneに接触する設定で、1 Tickに1,024接触イベントを発生させる。中央値はBox約89.8%、Hull約91.8%減り、最終runで測った各8 Tickはすべて64Hzの15.625ms以内だった。Sleepの割当は18,928 bytes増えた。これは短い静止支持fixtureの観測であり、一般の積み重ね／動く密集物／摩擦配置／Joint付きragdoll／長時間tail／描画込みの安定64Hzを保証しない。前工程の別runの値へ改善率を合算しない。

比較履歴も保持する。[先のdriver run](../artifacts/physics-dense-ragdoll/final64/report.json)はBox中央値11.0743／最大11.4303ms、Hull中央値10.71285／最大11.357msだったが、同Sourceから別buildのDLLを使っていた。[その後のproduction DLL照合](../artifacts/physics-dense-ragdoll/product64/report.json)はBox中央値11.1131／最大24.4199ms、Hull中央値10.62605／最大11.5038msで、Boxに予算超過が1回あった。最後に成功した全入力不変の位置反復だけ不要なBody配列Cloneを遅延し、最終runの接触ケースの割当を4,143,848→3,405,128 bytes/Stepへ738,720 bytes（約17.8%）減らした。最終8回の結果から、長時間の外れ値がなくなったとは判断しない。

## 同じ計算を再利用する条件

- `Fix64`乗算とvector積の2³² RNEを、同じ符号・ties-even・丸め後overflowのshift／maskへ置換した。平方根は旧準備loopが到達する同じ初期bitから始める。一般除算は正の2冪分母の同じ商余り、その他は `n - q*d` の厳密な余りを使う。
- scalarの0／±1、単項Dot、片側0のCross、0／単位／対角Matrix、正負の完全Identity Quaternionは、省略項が厳密な0となる場合だけ同じ出力へ進む。zero divideの拒否、Int64.MinValueのnegation overflow、X→Y→Zの拒否順を保持する。
- immutable Geometryの成功済みQuaternion全raw→Matrixを最大1件だけ保持する。完全なentryをVolatileで公開し、現在のcanonical・定義・bounds・角速度検査を続ける。既存の三段の丸めをworld tensorへ組み替えない。
- noMeshの接触準備は、全Definition／Pose／static／Geometry参照／kinematic rate・contextが同じときだけgeometryを保持する。V/Lだけ変わる場合も、全Bodyを旧順序でCanonicalize→Validateしてから成功receiptを更新する。並び替え／subsetは旧構築経路へ戻る。
- warm／refresh／保存検査のidentity検索は、全5 fieldのindex chainを使う。duplicateを含む元順の全候補を保持し、Compatibleと正Impulseのpredicate、最初の成功、0件／複数件の拒否を変えない。Dictionary列挙をsolver順に使わない。
- Position witnessはcontact全rawとoriginal／current Poseが完全一致する成功結果だけを再利用する。同じgeometry・全Bodyで、成功したcontact反復がbit単位で何も変えなかった場合に、その結果を再利用する。現在のContactsForを先に行い、完全一致の成功receiptが使えない場合だけoriginal Body配列をCloneする。接触準備は入力配列を変更・保持せず、receiptも配列identityでなく全値を比較する。projection／island／projected bodyにはこの反復receiptを使わず、Mesh／activity／CCD position budgetは従来経路を保つ。
- 通常のJointなし速度phaseでは、全Body raw／Geometry参照／rate、normalとtangentの全bitが成功した1反復の前後で一致すると、その同じ結果を残る反復で再利用する。contact／target／materialはphase内で不変で、metricは成功済みの派生値である。Joint付きは従来反復を続ける。

速度12回・位置16回（明示Joint64 profileでは64回）の外側loopと、既存の残差・角速度・deep overlap・Impulse・32 row上限を維持する。許容誤差による収束判定は加えない。反復receiptは各phase内だけに保持し、成功前や別substep／Worldへ移さず、保存authorityには含めない。

## 旧状態とイベントの照合

最終production DLLによる5性能ケースのwarm／finalと、全40 TickのSave SHA256がbaselineと一致した。別の[旧event fixture](../artifacts/physics-dense-ragdoll/events-before/report.json)と[最終の今回](../artifacts/physics-dense-ragdoll/events-accepted/report.json)では、回転滑りBox／Capsule／異なる質量の非対角Compound／Ball・Hinge chainの各16 Tick、計64 Tickの完全状態と全event payload hashが一致した。payloadは順序付きcontactの全field、warm／CCD／discard count、Triggerを含み、接触件数だけの比較ではない。過大入力の `DYNAMICS_BOUNDS` 拒否後も保存hashを保持した。

[production DLLの数値oracle](../artifacts/physics-dense-ragdoll/numeric-product/report.json)は、製品とは独立したBigInteger積・逐次Int128 prefix bounds・符号付きRNE・Int64 bounds、Newton整数平方根、厳密な摩擦投影を使用する。report counterはProduct891、Division342、Matrix190、Vector2,716、Root138、Projection192。期待されるoverflow1,434を確認し、この拒否観測数を別の成功件数へ合算しない。最後の配列Clone遅延では数値演算を変更していない。

## Gameと可視Lab

`RagdollGame`は既存の公開 `IDevelopmentGameFork`／`IDevelopmentGameBoundedHistory` を使い、前工程の15Body／14Jointのrecipe、重力-2、床、Physics／Animation／Recoveryの完全所有者を制作hostへ渡す。Game時計・Score・受理command countはPhysics時計と別に保存し、再入時にはGame時計を保持して新しいPhysics世代を始める。`RAGGAME1`は完全bridgeを含み、候補Forkで全操作と保存検査を終えてから交換する。host履歴は64Game Tickまたは64commandで現在状態へrebaseし、全操作の履歴を要求しない。

[最終Gameの16項目](../artifacts/physics-dense-ragdoll/game-accepted/report.json)は、時計／世代・mode拒否・完全保存・warm suffix・独立getter・bounded host履歴・Method・一方向skinを確認した。通常操作の初期速度0から床へ128 Tick、Tick64保存からの残り64 Tick、着地後のRecovery→Animation→世代2の8 Tickも通過した。数値の許容を緩めず、Game側の操作そのものを対象とする。

可視Labは同じGameを使う独立 `PHYLABR1` を追加し、pause／選択Bone／完全Gameを保存する。Physics、Step、Recovery、fixed Blend、Animation、Pose移動、骨選択、Save／Load、Inspectを操作できる。GPU候補Capture／Commitが成功するまで旧ownerを保持し、交換に不確実さがあれば進行を停止する。[CPUの7項目](../artifacts/physics-dense-ragdoll/lab-cpu/report.json)は途中Recoveryと正確なsuffix、破損・authenticated不正骨選択の旧状態保持、Capture前失敗、Commit順、完全Frame bindingを確認した。

[coreの57項目](../artifacts/physics-dense-ragdoll/ragdoll-core-checks/report.json)の内訳は逆慣性／姿勢memo14、profile5、bridge・着地31、CPU skin7。前工程の機能に対する今回の影響確認であり、新規機能件数ではない。

[実Lab](../artifacts/physics-dense-ragdoll/lab-gpu/report.json)は可視Win32 HWNDと実WM_COMMAND操作から22 frame／24操作を確認した。Physics転送、8 Tick、Physics／RecoveryのSave・Load、Blend完了、Animation復帰、Inspectがすべて受理された。実VulkanのColor readbackをWin32／GDIへ表示し、window／GPUのPNGを保持した。通常Close後のnative resourcesは1,314 created／1,314 destroyed、live0／allocation0、submitted58／completed58。可視・操作・画像・回収のGPU4項目をCPU7項目とは別に記録する。direct GPU Presentやskinの64Hz性能はこの確認範囲へ含めない。

## Consoleの実確認

[実Console](../artifacts/physics-dense-ragdoll/console-final/report.json)のCoreCLR smokeは15確認／15 control操作passed。Animationの15BoneからPhysicsへ移し、途中RecoveryのRestart、Animation復帰、Physics保存の完全状態・画像Load、host replayを確認した。Method Reloadは現在ownerを保持し、新コードのScore変更を実行した。Build／Reloadでは別PIDへ完全Gameと画像を引き継ぎ、built sourceの新コードを実行した。不正mode・破損Loadでは旧ownerと画像を保持し、cold Restartでも完全状態・画像が一致した。

4 Runnerはすべて正常終了した。native resourceは各219／219、292／292、146／146、73／73、合計730 created／730 destroyed、各live0／allocation0、submittedとcompletedは各12／12、16／16、7／7、3／3。[Runner1](../artifacts/physics-dense-ragdoll/console-final/runner-0001/exit.json)／[Runner2](../artifacts/physics-dense-ragdoll/console-final/runner-0002/exit.json)／[Runner3](../artifacts/physics-dense-ragdoll/console-final/runner-0003/exit.json)／[Runner4](../artifacts/physics-dense-ragdoll/console-final/runner-0004/exit.json)に原本を残した。初回のstaged Restoreは通常起動で失敗した。原因の詳細はログに出なかったが、1 nodeのRestoreで成功を確認し、逐次・build server無効・工程専用CLI homeへ変更して実Build／Reloadを通した。

LabとConsoleの可視確認は、最後のClone遅延前のproduction DLLで行った。最後の変更は、完全に同じ入力と成功した不変反復における配列割当の遅延だけである。最終DLLでは上記40 Tickの完全保存・64 Tickの全event・Game16項目を再照合し、UI／GPU smokeは重複実行しなかった。数値oracleとcore57項目も、その最後の割当変更前の確認である。

## 必要な確認と容量の整理

ユーザーの「本当に必要な検証のみ」「容量を圧迫する不要cacheは削除」に従い、変更した数値の独立oracle、既存状態／イベント照合、Game／Labの保存・候補失敗保持、短い可視操作と回収に絞る。別条件の長期run、全旧回帰、CI、NativeAOT／他CPU、SDK全生成は今回の受入へ加えない。読取reviewを実行検証件数に含めない。

小型report／照合JSON、Source166 file／Product hash、必要な完全保存、実画面PNG、正常回収・ALC unloadと簡易失敗記録を残した。[性能照合](../artifacts/physics-dense-ragdoll/performance-comparison.json)／[状態・eventの照合](../artifacts/physics-dense-ragdoll/contact-comparison.json)／[受入要約](../artifacts/physics-dense-ragdoll/summary.json)から結果を追える。保存原本20比較は削除前に全byteで一致し、前工程の着地64／128状態も一致した。

[容量整理](../artifacts/physics-dense-ragdoll/cleanup.json)は完了。今回専用のDLL・build中間物・private CLI home・重複保存／shader中間物・不要ログなど1,323 file／147,535,682 bytes（140.701MiB）を削除した。証拠は42 file／559,262 bytes（約546KiB）である。resolved absolute pathが工程内であることとreparse pointなしを確認してから削除した。共有NuGet供給、`.tools`、他工程の証拠を維持した。

## 次に分ける作業

2026-10-08の後続で、共有Worldの部分骨map・全BodyのECS同期と混在Game／Lab／Consoleを[共有World進捗](physics-shared-ragdoll-progress.md)へ接続した。以下の共有統合未完了はこの工程時点の履歴として読む。

一般の密集／積み重ね、Joint付きragdoll、長時間の64Hzと描画込みの費用は別の制作課題で測る。共有Game Worldの一部Bodyだけと骨を対応させる統合、SDK全出力、実rig import／retarget・部分ragdoll・立ち上がりanimation、32 row超Joint CCD、出荷段階の全受入は未完了の別工程として維持する。
