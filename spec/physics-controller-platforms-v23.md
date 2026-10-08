# Controllerと移動床の汎用制作 v23

2026-10-07の依頼「Controllerと移動床の汎用化」に対応する。テスト制作で使う公開C#・Game／Lab／SDK Console接続。[v15歩行Session](physics-mutable-controller-v15.md)と[v22編集Session](physics-controller-scene-editing-v22.md)を再利用し、旧Solver・CID・保存形式は維持する。結果は[進捗](../plans/physics-controller-platforms-progress.md)へ記録する。

## 明示するControllerモード

|モード|歩行／Jump／段差|並進移動床|Dynamic押し返し／Joint|Scene編集|
|---|---|---|---|---|
|Locomotion23|対応（v9の範囲）|対応（固定姿勢、v15）|非対応|対応|
|Dynamic16|水平歩行|非対応|押し返し|明示v22|
|Joint18|水平歩行|非対応|押し返し＋Joint|明示v22|
|Yaw17|非対応|有限yaw床のみ|非対応|非対応|

`ControllerCapabilities` とGameの `Capabilities`／`Controller.state.capabilities` に同じ選択を公開する。自動でSolverを切り替えない。`IControllerSceneAuthoring` はLocomotion／editable D16／J18の共通UUID・full handle・CAS／FIFO境界。対応外の生成やJointはそのモードの具体的な診断を返す。

今回はJump／移動床とdynamic／Joint接触応答を一つの数値Solverへ合成した意味ではない。一つのWorldは一つのupright Capsule Controllerを所有する。複数キャラクターが同じWorldを同時に歩く機能や一般回転床は後続。

## 任意Sceneからの公開C#

`LocomotionControllerSession` はゲーム側のWorld、全physics binding、Actor UUID、`CapsuleControllerSettings` を受け取る。固定SampleのID／UUID／形状寸法へ依存しない。既存 `MutableControllerSession` を渡すconstructorもあり、その現在State／pendingを引き継ぐ。

```csharp
long s = Fix64.Scale;
var actorEntity = EntityId.Parse("91000000-0000-4000-8000-000000000011");
var floorEntity = EntityId.Parse("92000000-0000-4000-8000-000000000220");
var actor = RigidShapeMassProperties.CreateBody(17, s,
    RigidGeometry.Capsule(s / 8, s / 4), new(0, s / 2 + s / 4096, 0),
    isStatic: true);
var floor = RigidShapeMassProperties.CreateBody(220, s,
    RigidGeometry.Box(new(2 * s, s / 8, 2 * s)), default, isStatic: true);
var world = new RigidDynamicsWorld([actor, floor],
    settings: new(default, 0, 0, true), kinematicBodies: [17, 220]);
var session = new LocomotionControllerSession(world,
    [new(actorEntity, 17), new(floorEntity, 220)], actorEntity, new(17));
session.SetPlatformMotion(floorEntity, session.Get(floorEntity).Handle,
    new(s / 2, s / 8, 0), durationTicks: 64);
session.SetInput(session.ControllerHandle, new(new(s / 256, 0, 0), Jump: true));
byte[] pending = session.Save();
var resumed = LocomotionControllerSession.Load(pending);
resumed.Step(); // 床・carry・歩行・ECSを一度だけ進める
var game = new PhysicsControllerGame(resumed); // 制作Gameの1秒履歴へ接続
```

型は `Engine.Contracts`、`Engine.Core.Numerics.Prototypes`、`Engine.Physics`、`Engine.Physics.Session`、Gameは `Samples.PhysicsController` にある。ActorのCapsule・skin・ground snap・Jump／gravity／段差設定は公開設定で指定する。static primitive／Plane／所有Mesh、並進kinematic primitiveは既存v15の範囲。dynamic Body・Joint・Stabilization19はこのモードで拒否する。

Sessionの一般ECS schema／system／invocationは利用できる。Gameの保存・自動Stepへ任意delegateを接続する契約はないので、custom systemを持つSessionはGame constructorで拒否する。作者はSessionを直接Stepする。

## 移動床の所有と時間

`SetPlatformMotion(entity, fullHandle, targetPosition, durationTicks)` は現在の受理済みposeを始点とし、同じ寿命の既存planを置き換える。床はActor以外のstaticかつkinematic Body。全planはUUID／index／generation／Collider ID／固定orientation、開始Tick／始点／終点／所要Tick数を所有する。完了時は終点へexactに到達してplanを除去する。

中間位置は各軸 `start + (target-start)*elapsed/duration` をInt128整数で計算し、除算は0方向へ丸める。差分の累積や描画時刻を使わない。durationは1〜65,536Tick、planは最大64、手動targetとの合計も64。raw位置は各軸±1024m、`ceil(abs(delta)/duration)` は各軸1/8m/Tick以内。Gameでは終端Tickも `MaximumTicks` 以内を要求する。

毎Stepで現在位置がplanの絶対sampleと一致することを照合し、手動target＋次sampleを私有v15候補へ設定する。v15の唯一Step、ECS、全owner・全保存検査が成功したときだけ採用する。床の削除・別寿命への再生成、crush、後段ECS／保存の失敗でも旧input／target／plan／FIFO／RNGを保持する。planを持つ床の削除を保留保存することはできるが、Stepは拒否する。先に `ClearPlatformMotion(entity, fullHandle)` で取り消せば削除を進められる。

`SetKinematicTargets` は手動の一Tick target batch。同じ床へplanと手動targetを同時に設定すると競合診断を返す。他の床の手動targetとplanは共存可能。fixed orientationを変えるtarget、Actorへの外部targetは拒否する。床の速度上限だけで全Sceneの衝突成功を約束せず、carry＋歩行・壁／天井・他床の保守的なv9検査も維持する。

## 保存・制作命令

新Session `LOCSES23` が既存 `MUTCTL15` を唯一の物理／ECS権威として内包する。Gameは `PHYCGM23`、Labは `PHYLAB23`。旧21固定／22編集と旧numeric／Session codecを読み替えない。Gameは既定1秒の完全checkpoint＋入力suffixを引き継ぎ、Load／Replayは完全保存bytesを再実行比較する。snapshot起動は未指定のmode／Scene／履歴を保存値から継承する。live Loadでprofile／lineageを変えない。

|Game命令|保存される一次入力|
|---|---|
|`platform-motion`|UUID、index、generation、target X/Y/Z raw、duration Tick（7引数）|
|`platform-stop`|UUID、index、generation（3引数）|
|`platform-target`|UUID、index、generation、position X/Y/Z raw、orientation X/Y/Z/W raw（10引数）|
|`clear-target`|Locomotionでは全plan／手動target取消、Yawでは既存target取消|
|`input`|XZ raw、Jump。保存上Yも存在し、0以外は拒否|
|`body-spawn`|v22の11引数に明示 `kinematic` modeを追加。Locomotionの6引数presetはstaticとして一次展開|

Body／Plane／Meshの生成・削除とprimitive CASはv22と同じfullhandle命令。描画・Inspectは実UUID／世代と現在pose／形状から作る。空中は `groundId=0`／`groundEntity=null`。`platformMotions`／`platformTargets`、grounded／vertical speed、capabilitiesをInspectへ公開する。

```powershell
pwsh eng/engine.ps1 physics console --profile locomotion23 `
  --history 1s --log-level play --output artifacts/my-platform-console
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction `
  --controller-profile Locomotion23 --history 1s --log-level play `
  --output artifacts/my-platform-lab
pwsh eng/engine.ps1 project open --path <新規SDK9-project> --console `
  --controller-profile locomotion23 --log-level play
```

Locomotion23はScene編集を常に持ち、`--scene-editing false`／`--stabilized true` を準備前に拒否する。新SDK9 descriptorは21＋22＋23対応を明示する。旧SDK20／21／22の通常起動は維持し、旧SDKへLocomotion23を指定すると起動準備前に拒否する。

LabにはJump／Floor +X／-X／Up／Stop、Consoleには選択fullhandleの床操作を置く。任意の位置・durationは公開C#または全文命令欄から入力できる。Labの簡便操作は支持床を優先する。成功Reload／Restartでmotionの時間・現在値を保持する。

## 確認範囲

Windows CoreCLRで直接影響する歩行・plan・編集・保存／再開／失敗保持と制作接続を確認する。既存v9の全数値matrix、全旧物理回帰、NativeAOT新v23全制作、他CPU／Target、長時間・安定64Hz・出荷受入を本変更で認証しない。小さい結果と再開用入力を残し、private Build・SDK・Shader・重複logは確認後整理する。
