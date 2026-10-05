# Joint付き新形状CCD

後続の「次よろしく」で[静的Triangle Mesh / BVHとTerrain Lab](physics-static-mesh-progress.md)を追加した。以下のMesh未実装記述は本Joint CCD確認時点の履歴である。後続Mesh接触は離散で、MeshとCCDの併用は明示拒否する。

2026-10-04、ユーザー「joint付きccdよろ」に対応。ブランチ`codex/deterministic-physics-plan`の共有編集を保持して実装した。[試験前契約](../spec/physics-joint-ccd-v4.md)、[直前のCCD/Sleep/Lab](physics-activity-lab-progress.md)、[W29〜48の分岐計画](deterministic-physics-plan.md)を参照する。独立C#の限定Physicsであり、Unity Physicsや一般ECS Worldへ接続したものではない。

## 実装とAPI

Geometryを持つWorldで`joints`と`continuousBodies`を併用できる。Sphere/Box/Capsule/flat CompoundにBall Socket/Hinge・limit・既存Motorを接続し、指定bodyからdynamic Joint連結体へCCDを伝播する。衝突したdynamic targetの連結体も残時間へ加える。static anchorは別のdynamicを橋渡しせず、直接Joint接続pairの自己衝突を離散接触/CCDで除外する。

```csharp
var world = new RigidDynamicsWorld(
    bodies, planes,
    settings: new DynamicsSettings(gravity, restitutionRaw, frictionRaw, true),
    joints: joints, continuousBodies: [1], sleep: new SleepSettings());
var step = world.Step();
bool usesJointCcd = world.JointCcdProfile;
byte[] complete = world.Save(); // PHYCCD04: all shape/Joint/cache/CCD/Sleep State
var resumed = RigidDynamicsWorld.Load(complete);
```

`bodies`は`RigidShapeMassProperties.CreateBody`と`RigidGeometry`で構築する。再現できるゲーム側の小例は[LabFixtures.cs](../src/Engine.Physics.Lab/LabFixtures.cs)の`JointCcd`、独立解析fixtureは[JointShapeCcdSuite.cs](../src/Engine.Physics.Probe/JointShapeCcdSuite.cs)と[Box/Compoundの連結例](../src/Engine.Physics.Probe/JointCcdShapeCoverageSuite.cs)にある。

TOIではbilateral Jointの最大32row Schur metricを使い、全連結bodyへgeneralized momentumをまとめて適用する。同じraw Fractionの最大32normal接触は固定順active setのblockで解く。12 velocity反復のまま、pre-impact反発target、2接線Coulomb摩擦、Joint反応Impulseを保つ。TOIでgravity/warm/Motorを再適用せず、Motorは通常Substep一回のtorque×時間capを保持する。最後の接触後にもHinge limit速度を検査する。

`PHYCCD04`は既存形状保存を内包し、全JointState・contact cache・指定CCD IDs・Sleep Stateと新fingerprintを保存する。伝播集合はtopologyから再構築する。Load/Restoreはhashだけでなく、header/profileの取り違え、再帰envelope、再hash済み不正count/flag、topologyの不一致も検査する。旧PHYACT03/PHYSHAP2/PHYDYN01と、全bodyのGeometryがnullである旧Sphere CCD profileのJoint拒否を保持する。

## 予算と失敗時の動作

Q32.32・64Tick/s・4Substep・12 velocity/16 positionを保持。normal/tangent各成分512Ns、角速度16rad/s、既存contact残差1/2048m・Joint anchor/axis1/1024・limit1/512を緩めていない。

全dynamic bodyの位置補正を各Applyで監視し、COM移動と実shape半径による回転移動上界を累積する。bodyあたり1/4096m/Substepを超える補正、Joint metricのrow/rank/精度不足、反復境界、未証明の回転近接は明示拒否し、Tick・body・Joint・cache・Sleepを全て保持する。position projectionのfallbackも新profileでは拒否し、内部の角補正の往復が監視から漏れないようにした。

全CCD hitは4096rawの`ProximityBand`であり、厳密なphysical first-touch TOIではない。回転非closing近接は、離脱速度または残時間の全相対travelが帯内であることを証明できる場合に限り通過する。Sphere/half-segment=0 Capsuleの中心周りのspinはsupportを動かさない。Compoundのoffsetは回転半径に含める。

新profileのTOI分割はworld共通clockを使う。別のmoving Islandのdrift分割も増え得るので、異なるSceneに含まれる無関係なmoving Islandとのraw独立性は約束しない。32row/32同時接触の範囲、Jointの曲率・位置補正予算に収まるfixtureで確認したもので、一般ragdollの全姿勢/長期やrank不足のclosed loopの完了ではない。

## 検証

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/joint-ccd-20261004-v1
pwsh -NoProfile -File eng/verify-physics-lab.ps1 -OutputDirectory artifacts/physics-lab/joint-ccd-20261004-v2 -Gpu
```

Physicsの最終集計は[report.json](../artifacts/physics/joint-ccd-20261004-v1/report.json)、Labは[report.json](../artifacts/physics-lab/joint-ccd-20261004-v2/report.json)。Windows x64の主な結果:

|対象|結果|
|---|---|
|Physics CoreCLR/NativeAOT・CoreCLR repeat|各44,284検査成功、全14,162行bytes一致、SHA256=`328572ec71b5a1739dd276c9fe12a765b13d9052a43b3a628f1d1ff4adf306a3`|
|別PID再開|translation/rotation/contact/dynamics/shapes/activity/Joint CCDの7領域、両Runtime各128Tickの全Save/event suffixとfinal一致|
|旧経路/Source|free/contact/dynamicsの旧固定SHAを保持。script206検査、75Source実行前後変更0|
|独立解析|2/4 Capsule→Box/Planeの同時stop、2 Sphereの単一弾性接触で全連結mass反発、運動量/energy/Impulse、Hinge角Impulse/Motor capとlimit、Box/Compound child CCD|
|境界|512Nsのnormal/tangent、終端接触によるHinge limit速度違反、position teleport、32row超/rank、入力/late body boundsを全Save保持で拒否|
|保存|不正envelope16種をLoad/Restore双方で拒否、正規foreign topology10種のRestore拒否、全State自己Save/LoadとSleep targetwake|
|Lab CoreCLR/NativeAOT|各179検査・実GPU、228可視操作/216Step/229Frame。両方Renderer Created217/Destroyed217/live0/allocation0|
|Lab raw State|各137行SHA256=`4517e1e1aebca2b3030293f792067612dc46d538890a838bbad9d13c374bfb76`、Runtime間の全文一致|
|Lab Source|108ファイル、実行前後変更0|

Labは5番目の`JointCcd`シーンで、先頭CapsuleだけをCCD指定し、Ball Socketで連結した後続Capsuleも反発する。保留された重心外ImpulseからのSave/Load・raw ReplayをCPUで確認し、実Win32ボタンから16Step・接触時Capture・Replayを確認した。[Tick10の接触表示](../artifacts/physics-lab/joint-ccd-20261004-v2/CoreCLR/joint-ccd-contact-window.png)にはCCD impact、Jointと法線が表示される。

ARM64/他OS/長期性能/G5、一般ECS・SDK・Console、Mesh/filter/kinematic、全旧回帰/fresh clone/hosted CI/正式保存点は追加認証していない。実行後の引継ぎ文書更新は検証済みSourceから分けて記録する。

## 起動

```powershell
pwsh -File eng/engine.ps1 physics lab --output artifacts/physics-lab/manual-joint-001 --scenario JointCcd
```

出力は毎回新しいdirectoryを指定する。StepまたはRunで壁への接触を確認できる。Impulseは次Tickへ記録、Save/Load/Replayは保留入力を含む完全Sessionに接続する。上限や物理契約違反時はPauseし、診断を表示する。表示はVulkan Color readback→Win32/GDIで、physical Present/60FPSの認証ではない。

## 保存した失敗runと修正

- [preflight-v2](../artifacts/physics/joint-ccd-preflight-v2/CoreCLR/report.json)では4体の逐次contact解法に反発target残差が残った。同時normalをblockで解き、予算を保持して解析goldenへ合わせた。
- [preflight-v3](../artifacts/physics/joint-ccd-preflight-v3/CoreCLR/report.json)ではJoint metricのraw丸めに残る微小spinがrest近接拒否になった。残時間の全travelを既存帯内へ証明するnew profile専用経路を追加した。
- [preflight-v5](../artifacts/physics/joint-ccd-preflight-v5/CoreCLR/report.json)〜[v7](../artifacts/physics/joint-ccd-preflight-v7/CoreCLR/report.json)ではsleep targetのhalf-segment=0 Capsuleのspinをsupport回転と誤認した。中心Sphereのspin不変性とCompound offsetの回転半径を分けた。
- [Lab-v1](../artifacts/physics-lab/joint-ccd-20261004-v1/report.json)と[Lab preflight-v2](../artifacts/physics-lab/joint-ccd-preflight-v2/CoreCLR/report.json)は並列Capsuleへの非対称入力後に角速度16を超え、[Lab preflight-v3](../artifacts/physics-lab/joint-ccd-preflight-v3/CoreCLR/report.json)は位置補正予算を超えた。入力後も有限契約に収まる直列Capsule配置へ変更し、上限は保持した。
- 読み取りレビューで見つかったposition fallbackの角往復、終端contact後のlimit速度、tangent成分上限を修正した。後者2件は独立fixtureで具体的にatomic拒否を確認した。
- [preflight-v10](../artifacts/physics/joint-ccd-preflight-v10/CoreCLR/report.json)は追加Box fixtureの半extentが既存最小1/8未満だったためauthoringで拒否された。fixtureだけを既存範囲へ修正し、[v11](../artifacts/physics/joint-ccd-preflight-v11/CoreCLR/report.json)の専用1,979検査で確認した。
