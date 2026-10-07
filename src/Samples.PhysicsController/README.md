# Controller制作Sample

`PhysicsControllerGame` は `Dynamic16`、`Joint18`、`Yaw17` のどれか一つの公開numeric ownerを所有します。Dynamic16／Joint18はconstructorの `stabilized: true` でStabilization19を明示選択します。Yaw17との組合せは具体的に拒否します。旧MutableController v15／SDK8の保存・動作は独立しています。

作者のC#でSceneを作る場合は、公開numeric factoryからGameへ渡します。

```csharp
var controller = JointCapsuleControllerWorld.CreateStabilized(
    authoredWorld, new JointCapsuleControllerSettings(actorId));
var game = new PhysicsControllerGame(controller);
game.Execute(PhysicsControllerGame.InputCommand(
    new CapsuleControllerInput(new PhysicsVector3(Fix64.Scale / 256, 0, 0))),
    (score, delta) => checked(score + delta));
game.Execute(new DevelopmentCommand("step", []), (score, delta) => checked(score + delta));
byte[] save = game.Save();
var restored = PhysicsControllerGame.FromSave(save);
```

渡されたowner／ObservationのPhysics／返却保存bytesは独立コピーです。Gameの外部Loadは作者の初期numeric Sceneと全accepted command tapeを再実行し、現在のnumeric全bytesとScoreを照合します。live Loadは同じprofile／mode／初期Sceneを要求します。入力・Yaw target・logic・保存の失敗は受理済みGameを保持します。

Runnerは `--development-runner --output <new> --game-profile dynamic16|joint18|yaw17 --stabilized true|false --shaders <directory>` で起動します。GPUを使わない操作には `--cpu` を指定します。`--snapshot <DEVHOST1>` と `--restore-mode exact|code-change` で選択profile／modeを保った再起動を行います。CoreCLRは `PhysicsControllerLogic.cs` の実Method Reload、NativeAOTは実publish後の新Runnerへ完全保存を復元します。

ログは `--log-level play|test|detailed` で切り替えます。既定の `test` は状態・画像を含まない短い結果を2本、合計512KiB以内で保持します。`play` は操作ログを保存せず、`detailed` は従来の完全packetを全件保存します。すべて最新checkpointとGameの完全再生入力を維持します。Console Restartは設定を引き継ぎ、Runnerを直接再起動する場合は希望するlevelを再指定します。

操作は `right`／`left`／`forward`／`back`／`stop`、rawの `input`、`clear-input`、`step`、`yaw-left`／`yaw-right`、rawの `yaw-target`、`clear-target`、`reset` です。歩行はDynamic16／Joint18だけ、Yaw targetはYaw17だけです。resetは作者の初期Scene・選択profile・modeへ戻します。

Inspectはprofile／mode／active CID／raw pose／Ground／pending input・target／Yaw plan／Joint診断を表示します。UUIDとindex:generationは固定numeric topologyの表示mirrorであり、可変ECSの寿命や構造編集権限を表しません。Yaw17のQueryWorldはTick0の観測用Worldで、時間はGameの外側Tickを使います。GPU float値はSimulationへ戻しません。

SDK9はこのSourceを `assets/templates/physics-controller-development` から生成します。live Body／Joint CRUD、Yawと歩行の合成、一般Controller品質、ARM64・他Target、64Hz性能の認証はこの接続範囲に含みません。
