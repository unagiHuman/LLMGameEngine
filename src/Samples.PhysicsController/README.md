# Controller制作Sample／SDK9

PhysicsControllerGameは作者の公開numeric ownerまたは完全Scene Sessionを所有する。テスト制作の入口で、対応機能をCapabilitiesとController.state.capabilitiesへ公開する。

|モード|用途|Scene|
|---|---|---|
|Integrated24|歩行／Jump／段差、Dynamic／Joint応答、並進＋Y軸回転床|常に編集可能|
|Locomotion23|歩行／Jump／段差、並進移動床|常に編集可能、static／kinematicのみ|
|Dynamic16|水平歩行とdynamic押し返し|既定固定、editableScene: trueで編集|
|Joint18|水平歩行、dynamic押し返し＋Joint|既定固定、editableScene: trueで編集|
|Yaw17|有限Box床の幾何yaw carry|固定|

Dynamic16／Joint18だけがstabilized: trueを選べる。Integrated24は既存のJoint18接触閉包を一つのRigid Tickで使い、Jump・移動床と合成する新契約。古いmodeへ機能を暗黙追加しない。

任意World、全physics binding、Actor UUIDとCapsule設定をIntegratedControllerSessionへ渡せる。固定SampleのIDや寸法へ依存しない。

```csharp
var session = new IntegratedControllerSession(authoredWorld, bindings,
    actorEntity, new CapsuleControllerSettings(actorColliderId));
session.SetPlatformMotion(floorEntity, session.Get(floorEntity).Handle,
    targetPosition, durationTicks: 64, yawSpeedRaw: Fix64.Scale / 4);
var game = new PhysicsControllerGame(session);
game.Execute(PhysicsControllerGame.InputCommand(new(default, Jump: true)),
    (score, delta) => checked(score + delta));
game.Execute(new DevelopmentCommand("step", []), (score, delta) => checked(score + delta));
var restored = PhysicsControllerGame.FromSave(game.Save());
```

床planは実UUID／index／generation、開始Tick／始点／終点／duration、現在の受理済み姿勢とyaw速度を保存する。並進は絶対Tickの整数補間で終点exact、回転は実Rigid driftのnormalized Euler。Integrated24はActorを除くplan／manual target合計63、duration1〜65,536Tick、並進各軸1/8m/Tick、pure-yaw Boxの速度は絶対値4rad/s以内。角速度をCCD／摩擦／Jointへ接続し、支持carryはsurface tangentの直線積分を使う。

古い床handle、manual target競合、crush／未証明経路、late ECS／RNG例外では旧保存値を保持して拒否する。取消はClearPlatformMotion、手動一Tick並進targetはSetKinematicTargets。Scene／ECSを進めるStepは一度だけ。Locomotion23の公開Sessionと固定姿勢の並進planも維持する。

GameのPlatformMotionCommand／PlatformYawCommand／PlatformStopCommand／PlatformTargetCommandは同じ公開命令を作る。`platform-yaw` はUUID／index／generation／yaw速度raw／duration、`platform-motion-yaw` はUUID／index／generation／target XYZ raw／duration／yaw速度rawを受ける。Body／Plane／所有Meshの生成・削除、primitive raw CASは共通IControllerSceneAuthoringとfullhandle命令を使う。

```powershell
pwsh eng/engine.ps1 physics console --profile integrated24 --log-level play --output artifacts/my-integrated-console
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Integrated24 --log-level play --output artifacts/my-integrated-lab
pwsh eng/engine.ps1 project open --path <SDK9-project> --console --controller-profile integrated24 --log-level play
```

Runnerは--development-runner --game-profile dynamic16|joint18|yaw17|locomotion23|integrated24 --output <new> --shaders <directory>。GPU不要の操作は--cpu。23／24の--scene-editing false／--stabilized trueは準備前に拒否する。Lab／ConsoleはJump／床並進・停止／Yaw ±／Dynamic Body・Joint生成と全文命令欄を持つ。

保存は固定PHYCGM21、editable D16／J18 PHYCGM22、Locomotion PHYCGM23、Integrated PHYCGM24。Lab24はPHYLAB24、新SDK9はDEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24を明示し、旧形式を暗黙移行しない。profile／Scene／historyを省略したsnapshot起動は保存値を継承する。CoreCLR Method Reload／exact Restartで進行中の床planを保持する。

--history 1s|5s|10s|fullは保存・再生区間で、既定1sは64〜127Tickの完全checkpoint＋入力suffix。--log-level play|test|detailedは診断保存量で独立する。playは操作logなし、testは短い結果2file・合計512KiB以内、detailedは完全packet。すべて最新完全保存を維持する。

Game Load／Replayは保持入力を再実行し、全保存bytes・Scoreを照合する。live Loadは同じprofile／mode／初期lineage／履歴policyを要求する。返却Session／Observation／保存bytesは独立コピー。custom ECS systemの作者はSessionを直接Stepする。

公開契約はspec/physics-integrated-controller-v24.md、並進制作はspec/physics-controller-platforms-v23.md、旧編集はspec/physics-controller-scene-editing-v22.md。24は単一直立kinematic Actor・primitive Dynamic CCD・Ball／Hinge・static／kinematic支持の限定統合。折れ線だけが通れる段差等は実Rigidの直線を証明できなければ拒否する。一般3D回転床、dynamic支持／有限質量Actor、複数Controller、NativeAOT全24／他Target／長期64Hz・出荷受入は後続。
