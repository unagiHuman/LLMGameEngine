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

渡されたowner／ObservationのPhysics／返却保存bytesは独立コピーです。Gameの外部Loadは完全numeric checkpointから保持区間のaccepted command tapeを再実行し、現在のnumeric全bytesとScoreを照合します。checkpoint以前の全到達履歴は再証明しません。live Loadは同じprofile／mode／初期Scene／保持policyを要求します。入力・Yaw target・logic・保存の失敗は受理済みGameを保持します。

Runnerは `--development-runner --output <new> --game-profile dynamic16|joint18|yaw17 --stabilized true|false [--history 1s|5s|10s|full] --shaders <directory>` で起動します。GPUを使わない操作には `--cpu` を指定します。`--snapshot <DEVHOST1>` と `--restore-mode exact|code-change` で選択profile／modeを保った再起動を行います。CoreCLRは `PhysicsControllerLogic.cs` の実Method Reload、NativeAOTは実publish後の新Runnerへ完全保存を復元します。

ログは `--log-level play|test|detailed` で起動時に選びます。既定の `test` は短い操作・結果・状態hashを最大256KiB×2fileに保存し、`play` は操作ログを省き、`detailed` は各操作の完全な状態・画像packetを保存します。どのレベルも最新の完全保存とGameの再生履歴を維持します。公開Consoleは `physics console --profile joint18 --stabilized true --log-level play --output <new>`、SDK9は `project open --path <project> --log-level play` で選択でき、同じConsoleからのRestart／Buildでも選択を保持します。旧SDKのConsoleにこの指定を渡すと具体的に拒否します。

履歴はログとは独立した `--history 1s|5s|10s|full` で選びます。既定1sは64Hzで直近64～127Tickを完全入力とcheckpointで保持し、4096Tickの旧上限を外します。5s／10sは長い再現区間、fullはReset以後の全入力を8192command／16MiB以内で保持します。新保存はPHYCGM21で旧20を自動移行しません。snapshot起動でhistory省略時は保存policyを採用し、明示値の不一致は拒否します。詳細はエンジンの `spec/physics-controller-history-v21.md` を参照します。

操作は `right`／`left`／`forward`／`back`／`stop`、rawの `input`、`clear-input`、`step`、`yaw-left`／`yaw-right`、rawの `yaw-target`、`clear-target`、`reset` です。歩行はDynamic16／Joint18だけ、Yaw targetはYaw17だけです。resetは作者の初期Scene・選択profile・modeへ戻り、保持policyを維持して履歴を区切ります。

Inspectはprofile／mode／active CID／raw pose／Ground／pending input・target／Yaw plan／Joint診断を表示します。UUIDとindex:generationは固定numeric topologyの表示mirrorであり、可変ECSの寿命や構造編集権限を表しません。Yaw17のQueryWorldはTick0の観測用Worldで、時間はGameの外側Tickを使います。GPU float値はSimulationへ戻しません。

`editableScene: true` または `--scene-editing true` はDynamic16／Joint18を動的Sceneへ接続します。Body生成・削除／raw CAS、Plane／所有Cook済みMesh、Joint18のJoint生成・削除が次StepのFIFOへ入り、実UUID／full handleとJoint世代を保存・表示します。現在の支持Plane交換は同高さで新支持を同じStepへ用意します。Actor削除・Yaw編集・Stabilization19とMeshの組合せは拒否します。

編集可能なGameはPHYCGM22／MUTEDT22、固定Sceneの既定値はPHYCGM21です。新SDK9は `DEVHOST1/PHYCGM21+PHYCGM22` を宣言し、方式を自動移行しません。snapshot起動でScene／mode／history指定省略時は保存値を使い、明示不一致はready前に拒否します。構造命令・CAS expected・Cook全bytesも直近履歴へ含めます。Consoleのauthoring controlsは編集時に有効となり、Clear Pendingは入力と構造FIFOを消します。通常の構造FIFOは公開命令 `clear-commands` だけでも消せます。

作者が登録したcustom ECS systemはSessionを直接Stepします。制作GameにそのSessionを渡すと `CONTROLLER_GAME_CUSTOM_SYSTEMS_UNSUPPORTED` を返します。詳細はエンジンの `spec/physics-controller-scene-editing-v22.md` と進捗を参照してください。

SDK9はこのSourceを `assets/templates/physics-controller-development` から生成します。Yawと歩行／Scene編集の合成、Jump・段差・移動床と新応答の合成、一般Controller品質、NativeAOTの新v22全制作接続、ARM64・他Target、64Hz性能の認証はこの接続範囲に含みません。
