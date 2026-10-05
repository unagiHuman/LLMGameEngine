# 新形状CCD・Sleep/Island・可視Physics Lab

2026-10-04の追加「joint付きccdよろ」で[Joint付き新形状CCDと5番目のLab](physics-joint-ccd-progress.md)へ進んだ。以下のJoint CCD拒否・4シーンの記述は本v3時点の履歴であり、新profileの32row/位置予算/PHYCCD04は[追加契約](../spec/physics-joint-ccd-v4.md)を参照する。本v3保存runは変更していない。

2026-10-04、ユーザー「新形状のCCD、Sleep／Island、可視Lab」に対応。ブランチ `codex/deterministic-physics-plan`。共有の未commit編集を保持し、Windows x64で実装・主要経路を確認した。[事前契約](../spec/physics-activity-lab-v3.md)、[直前の形状実装](physics-shapes-progress.md)、[分岐計画](deterministic-physics-plan.md)を参照。G5や正式保存点の認証ではない。

## 利用できる機能

|領域|実装と境界|
|---|---|
|新形状CCD|Sphere/Box/Capsule/flat Compoundの全primitive pairとPlane、両側移動・回転。全leaf候補から固定順で選び、接触時の角Impulse・摩擦・残時間・sleep targetのwakeへ接続|
|Island|接触/Jointでdynamic bodyを連結し、最小BodyIdを島IDにする。static body/Planeは島を橋渡ししない。独立島ごとに位置投影、single-thread固定順|
|Sleep|`SleepSettings`を渡したWorldで有効。既定は線速度/角速度1/128以下が64 Tick。島全体を停止し、非zero入力・接触・Motor・構成変更で島全体をwake|
|完全保存|新opt-in profileの`PHYACT03`は従来全Snapshot、CCD IDs、Sleep設定と全counter/flag/島IDを保存。不正な再hash済み保存物も検査し、失敗時は旧Worldを保持|
|可視Lab|独立C# Win32/Vulkan。Ragdoll/RestingIslands/CapsuleCcd/CompoundCcd、Pause/Run・Step・Reset・Impulse・Save・Load・Replay・Scenario。島色、Sleepの減光、赤い接触法線、黄色Joint、Tick/残差/CCD数を表示|

権威ある物理はQ32.32・64Tick/s・4Substepのまま。GPU表示へ片方向にfloat変換し、描画やclockから物理値を返さない。LabはVulkan Color readback→GDI表示で、独立GPU共有Presentは使用しない。固定mesh/materialを一度登録し、接触法線とJointは最大512個のUI Quadで重ねて見えるようにした。

Sleep無効かつ新形状CCDなしでは旧`PHYDYN01`/`PHYSHAP2`の形式と数値経路を維持する。Lab専用`PHYLAB01`はinitial/current World、適用済み/保留入力テープ、sequence/cursor、Pause/Scenarioを保存し、Load時は適用済みprefixを再実行して全raw Save一致を確認してから交換する。

## 起動と操作

リポジトリ直下、PowerShell 7で実行する。出力先は新しいディレクトリを指定する。

```powershell
pwsh -NoProfile -File eng/engine.ps1 physics lab --output artifacts/physics-lab/manual-001
pwsh -NoProfile -File eng/engine.ps1 physics lab --output artifacts/physics-lab/manual-ccd-001 --scenario CapsuleCcd
```

起動時はPause。SpaceでRun/Pause、Nで1Tick、RでReset、IでBody1へ固定の重心外Impulse、S/Lで`session.phylab`へSave/Load、Pで同じ初期WorldとテープをReplay、Tabでシーン切替、Escで終了する。ボタンも同じ操作へ接続する。Reset/Scenarioは新しい入力記録を始める。Impulseは次Tickへ記録する。最大4096Tick・8192commands・Lab保存5MiBの限定Sessionで、上限や物理契約違反時はPauseして理由を表示する。

## 実装中に発見した問題

失敗runは保持し、旧contact残差1/2048・Joint anchor/axis1/1024・limit1/512・角速度16rad/s・反復数の予算を緩めていない。

- Labの[early-cpu-v1](../artifacts/physics-lab/early-cpu-v1/report.json)/[v2](../artifacts/physics-lab/early-cpu-v2/report.json)でCapsule–Box sweepが64回の距離収束上限へ到達した。Sphere/Capsuleの有限segment、Boxとの区分二次距離から有効なworld witnessを先に求め、support planeの下界とは別に距離証明を行うよう修正した。証明できない上限超過は引き続き明示拒否する。
- Physicsの[activity-v1](../artifacts/physics/activity-20261004-v1/report.json)で、平行なCapsule面の同距離候補が端点を選び、不必要な角Impulseと角速度超過を起こした。同距離区間の中央を固定tieとして選び、中央接触のL=0と具体的な失敗poseを回帰へ追加した。
- Labの[activity-v1](../artifacts/physics-lab/activity-20261004-v1/report.json)で、Impulse後のragdollを96Tick操作すると`JOINT_STATE_LIMIT`を検出した。Sleep profileの位置投影が予測limitから離れた場合、既に適用したv/Lを維持し、次のwarm startへ使えないlimit蓄積だけを消去する。Physics probeにも同じImpulse付き96Tickの全Save自己復元を追加した。
- Physicsの[activity-v2](../artifacts/physics/activity-20261004-v2/report.json)は各42,113検査とRuntime/repeat比較が通過したが、上記修正が検証末尾と重なりSourceChangedでwrapperが失敗した。同一Sourceの成功として扱わず、修正を固定したv3で再確認した。
- Labの[activity-v2](../artifacts/physics-lab/activity-20261004-v2/report.json)はCPU/実GPUに成功したが、画像ではJoint/法線が剛体や床に隠れていた。最終UI表示を追加し、別v3 runでCPU/実GPUを確認した。

## Windows主要経路の結果

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/activity-20261004-v3
pwsh -NoProfile -File eng/verify-physics-lab.ps1 -OutputDirectory artifacts/physics-lab/activity-20261004-v3 -Gpu
```

日常確認時も`-OutputDirectory`には新しいrun名を使う。Labの`-Gpu`なしはCPU Session検証のみ。固定Slang 2026.19をbootstrapしてGPU検証を実行した。新Lab lockを固定し、検証時はlocked restoreを使った。

|確認|実測と証拠|
|---|---|
|Physics|[最終report](../artifacts/physics/activity-20261004-v3/report.json)。CoreCLR/NativeAOT/別PID CoreCLR repeat各42,305検査成功、wrapper167検査成功|
|全raw payload|各13,785行の全bytes一致。SHA256 `028101adc1ce7a097b0e8f7f6cdc426c21b23d3c642344d92da08203faed905a`。[比較](../artifacts/physics/activity-20261004-v3/comparisons.json)、[payload](../artifacts/physics/activity-20261004-v3/CoreCLR/payload.tsv)|
|完全別process復元|Sphere/free rotation/contact/dynamics/shapes/activityの6領域それぞれ、両Runtimeの別PIDで128Tick全suffixと最終binary一致。activityはTick24のSleep中1121bytesから入力で連結bodyだけをwake|
|activity保存|[Snapshot](../artifacts/physics/activity-20261004-v3/CoreCLR/activity-resume-snapshot.bin)、suffix SHA256 `5d1832c64f2252aa2354353fdb7c2458291d5341c401ea5cf6e0041890b0d73c`、final SHA256 `305a291d1630a95bd79861f715eeb249f5de84c14b41ca5237085321f41a49e7`|
|CCD|9primitive組合せ、Plane、両側移動、回転、64leaf Compound/tie、miss、近接帯、角Impulse、CCD wake、拒否とlate failureのatomic保持。解析fixtureとBigInteger幾何oracle|
|Sleep/Island|author順・公開copy隔離・static非連結、分裂/合流、独立島のraw同値、quiet/sleep/入力wake/Motor、再hash済み不正counter/flag/cache/island/settingsの拒否|
|旧契約維持|free/contact/dynamicsの固定SHA guardと旧別process再開が通過。新Shapeの旧opt-out経路も維持|
|Physics Source|[前](../artifacts/physics/activity-20261004-v3/source-before.json)/[後](../artifacts/physics/activity-20261004-v3/source-after.json)71files変更0。実Build hash/PID/command/logを保存。未commit作業ツリーの証拠|
|Lab Session|[最終report](../artifacts/physics-lab/activity-20261004-v3/report.json)。両Runtime各160検査（CPU＋GPU）、[全raw states](../artifacts/physics-lab/activity-20261004-v3/CoreCLR/states.tsv)124行bytes一致、SHA256 `92b33d2f84108fb914998bb2151724a584028f817f80e4ff0d43b35a8de0442c`|
|実可視操作|各Runtimeで実HWND・実WM_COMMANDの210操作（200Step）。保留ImpulseのSave/Load、ragdoll96Tick Replay、Resetと全4シーンを確認。各211描画Frame、操作失敗0。clockによる連続Runの持続性能は今回測定していない|
|実GPU資源|RTX 4070 Laptop GPU/Vulkan1.4.341。各Renderer Created217/Destroyed217、通常WM_CLOSE/Dispose後live0/allocation0、submitted/completed230、poisonなし。Vulkan validation layerは未有効/未検証|
|Lab Source|[前](../artifacts/physics-lab/activity-20261004-v3/source-before.json)/[後](../artifacts/physics-lab/activity-20261004-v3/source-after.json)104files変更0。CoreCLR/NativeAOT別Build hashとPIDを確認|

実画面: [ragdollとJoint/法線](../artifacts/physics-lab/activity-20261004-v3/CoreCLR/ragdoll-window.png)、[Sleep表示](../artifacts/physics-lab/activity-20261004-v3/CoreCLR/sleep-window.png)、[Capsule CCD](../artifacts/physics-lab/activity-20261004-v3/CoreCLR/capsule-ccd-contact-window.png)、[Compound CCD](../artifacts/physics-lab/activity-20261004-v3/CoreCLR/compound-ccd-contact-window.png)。Sleep画面Tick72では4body/3islandsのうち3body（2islands）がsleepしている。表示成功と決定性認証を分け、raw比較で別に確認した。

最終実行後の文書レビューで、事前契約のprofile条件、dynamic/staticのQuaternion許容、残時間中の回転近接拒否、Lab記録上限/Replayを明確化した。実装・予算・contract IDは変更していない。上記Source前後0は実行中の検査であり、文書の最終表現はその後の差分確認で扱う。

## APIと現在の限界

`RigidDynamicsWorld`の`continuousBodies`にdynamic BodyIdを指定し、`sleep: new SleepSettings()`で島/Sleepを有効にする。`SleepStates`と`Islands`は独立copy。`RigidShapeSweep.Between`/`AgainstPlane`および全leaf版`BetweenCandidates`/`AgainstPlaneCandidates`はfraction/child/feature/point/normalを返す。

CCDの全hitは`ProximityBand=true`。最大4096raw（約0.000000954m）の近接帯と、丸め済み数値overlap predicateのbracketを扱う。厳密な物理first-touch TOI保証ではない。初期浅い近接でCOM離脱が全角運動＋量子化上界を超える場合だけ残時間の離脱を認定する。認定できない非closingの回転近接、Jointを含む新CCD Scene、8impact/Substep超、反復/数値境界は明示拒否して全Stepを保持する。未指定bodyのCCDは保証しない。

大規模/多seed/長期、性能・zero allocation、並列worker、ARM64/他OS、Mesh cook/BVH、filter/kinematic、一般ECS/Gameplay/SDK/Consoleの完全State統合は後続。Labは固定4シーンの検査用で一般Editorではない。全旧エンジン回帰/fresh clone/CI/正式保存点、G5、60FPSやphysical Presentを今回確認済みとしない。

次は静的MeshのCook/BVHとQuery/filter/kinematicを小さい契約で追加し、対応shapeの失敗fixtureとLabを拡充する。Joint付きCCDや長期ragdollは別の受入範囲を定めて進める。
