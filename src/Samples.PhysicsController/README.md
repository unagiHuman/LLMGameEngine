# Controller制作Sample／SDK9

PhysicsControllerGameは作者の公開numeric ownerまたは完全Scene Sessionを所有する。テスト制作の入口で、対応機能はCapabilitiesとController.state.capabilitiesへ公開する。

|モード|用途|Scene|
|---|---|---|
|Locomotion23|歩行、Jump／空中、段差、並進移動床|常に編集可能、static／kinematicのみ|
|Dynamic16|水平歩行とdynamic押し返し|既定固定、editableScene: trueで編集|
|Joint18|水平歩行、dynamic押し返し＋Joint|既定固定、editableScene: trueで編集|
|Yaw17|有限Box床の幾何yaw carry|固定、歩行やScene編集との合成なし|

Dynamic16／Joint18だけがstabilized: trueを選べる。Locomotion23へdynamic／Jointを加える、Yaw17とJumpを合成するなどの未対応条件は拒否する。

任意のWorld、全physics binding、Actor UUIDとCapsule設定をLocomotionControllerSessionへ渡せる。固定SampleのIDや寸法へ依存しない。

```csharp
var session = new LocomotionControllerSession(authoredWorld, bindings,
    actorEntity, new CapsuleControllerSettings(actorColliderId));
session.SetPlatformMotion(floorEntity, session.Get(floorEntity).Handle,
    targetPosition, durationTicks: 64);
var game = new PhysicsControllerGame(session);
game.Execute(PhysicsControllerGame.InputCommand(new(default, Jump: true)),
    (score, delta) => checked(score + delta));
game.Execute(new DevelopmentCommand("step", []), (score, delta) => checked(score + delta));
var restored = PhysicsControllerGame.FromSave(game.Save());
```

床planは実UUID／index／generationと固定姿勢、開始Tick／始点／終点／durationを保存し、整数の絶対位置から一Tick targetを作る。最大64床、duration1〜65,536Tick、各軸1/8m/Tick以内。終点はexact。古い床handle、同じ床へのmanual target競合、crush等は旧保存値を保持して拒否する。取消はClearPlatformMotion、手動一Tick targetはSetKinematicTargets。Scene／ECSを進めるStepは一度だけ。

GameのPlatformMotionCommand／PlatformStopCommand／PlatformTargetCommandは同じ公開命令を作る。Body／Plane／所有Meshの生成・削除、primitive raw CASは共通IControllerSceneAuthoringとfullhandle命令を使う。kinematic Bodyの追加はRigidShapeMassProperties.CreateKinematicBodyまたはbody-spawnの明示kinematic modeから行える。

```powershell
pwsh eng/engine.ps1 physics console --profile locomotion23 --log-level play --output artifacts/my-platform-console
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Locomotion23 --log-level play --output artifacts/my-platform-lab
pwsh eng/engine.ps1 project open --path <SDK9-project> --console --controller-profile locomotion23 --log-level play
```

Runnerは--development-runner --game-profile dynamic16|joint18|yaw17|locomotion23 --output <new> --shaders <directory>。GPU不要の操作は--cpu。Locomotion23への--scene-editing false／--stabilized trueは準備前に拒否する。LabにはJump／床移動／停止、Consoleには現在選択中のfullhandleに結び付く床操作と全文命令欄がある。

保存は固定PHYCGM21、editable D16／J18 PHYCGM22、Locomotion PHYCGM23。新SDK9はDEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23と宣言し、旧形式を暗黙移行しない。Scene／mode／historyを省略したsnapshot起動は保存値を継承する。CoreCLR Method Reload／exact Restartで現在の床planを保持する。NativeAOT新v23の制作経路は今回の検証範囲外。

--history 1s|5s|10s|fullは保存・再生区間で、既定1sは64〜127Tickの完全checkpoint＋入力suffix。--log-level play|test|detailedは診断保存量で独立する。playは操作logなし、testは短い結果2file・合計512KiB以内、detailedは完全packet。すべて最新完全保存を維持する。

Game Load／Replayは保持入力を再実行し、全保存bytes・Scoreを照合する。live Loadは同じprofile／mode／初期lineage／履歴policyを要求する。返却Session／Observation／保存bytesは独立コピー。custom ECS systemが必要な作者はSessionを直接Stepし、制作Gameへ登録済みsystemのSessionを渡すと具体拒否する。

公開例と制限はエンジンrootのspec/physics-controller-platforms-v23.md、v22編集はspec/physics-controller-scene-editing-v22.md。新Session／Game／Lab／SDK ConsoleをWindows CoreCLRの短い主要経路で確認しており、一般品質、複数Actor同時World、任意回転床、Jumpとdynamic／Joint応答の合成、NativeAOT全v23、他Target、安定64Hz・出荷認証は後続。
