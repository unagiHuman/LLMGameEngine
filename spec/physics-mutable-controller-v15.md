# 可変地形とCapsule ControllerのSession v15

2026-10-05、「次の作業にはいってください」による[地形・Body編集の後続](physics-mutable-authoring-extension-plan.md)。原104週W43〜45、[v9 Controller](physics-controller-v9.md)、[RIGSES14](physics-mutable-authoring-v14.md)を参照する。今回の限定契約と公開C#例。実行結果・失敗原本・次工程は[専用進捗](../plans/physics-mutable-controller-progress.md)を参照する。

## 所有と範囲

新 `MutableControllerSession` がRIGSES14一般ECS・Physicsを唯一の持続するWorld所有者とし、Controllerの設定・State・pending入力を値として所有する。実行時だけ既存Controllerを独立候補に構築する。単一のpinned UUID／完全handle／ColliderIdに対応するidentity直立kinematic Capsuleと、static／並進kinematic地形を扱う。dynamic Body・Joint・回転床・押し返しは具体拒否する。Game3のdynamic Actor／Joint sceneをそのままController sceneと称しない。

Body64／Plane16／Mesh16／Collider96、構造FIFO64、Controllerのslide4・step最大1/16m・64Tick途中経路・serial carry・重力／Jump・入力予算は既存契約を維持する。Controllerの削除とCapsule以外への編集を拒否する。Capsuleの寸法／質量編集、他のstatic／kinematic Body編集、Plane／所有Cook済みMeshの生成・削除・再利用を扱う。旧Controller／固定Session／RIGSES12〜14の保存bytesと既定Step経路を変更しない。

## 構造境界と失敗

FIFOを私有候補へ適用し、実際のPhysics保存値または物理Entityの完全寿命が変わった場合は旧StepProgressとSteppedを解除し、現在のGroundを再probeする。接地／段差TargetはUUID＋完全handle＋ColliderId＋kind＋定義hashへ結合する。同ColliderId／UUIDの別寿命を旧ownerとして引き継がない。数値定義が同じ削除→再生成も、完全handleの変更により再probeを必須にする。再probeで新supportへ接地する場合も新しいownerとして記録する。no-op／物理bindingに関係しないECSだけの変更はController Stateを維持する。

この境界はTickを進めず、過去TickのDisplacement／CarryとBody速度の整合を保つ。air時の垂直速度とpending入力を保持し、新しい接地時だけ垂直速度を0にする。solid overlapを押し出して修復しない。変更後のclearance／profile／current Ground検査に失敗した場合は拒否する。

FIFO→Controller数値Stepを1回→Pose mirror→ECS Systems→完全Save検査→全層交換の順で実行する。普通のRigid Stepを追加で実行しない。後段System／RNG／保存エラーでも全Session／Controller State／入力／target／FIFOを保持する。kinematic targetはEntityの完全handleを検査し、Controller自身の外部targetを拒否する。新規生成直後のtargetは、生成がcommitした後に指定する。

## 保存

新envelope `MUTCTL15` はfingerprint／lineage、pinned Controller lifetime、settings／State／nullable input／step経路、GroundとStepTargetの完全owner・定義hash、保留terrain targetの元UUID／完全handle／ColliderId、唯一のRIGSES14、SHA256を保存する。targetの位置・姿勢はnested数値Worldだけを権威とし、outerは最大64件の元ownerだけを所有する。Loadはcurrent State・support・target owner witnessを厳密検査し、古い参照を自動補正しない。Restoreは同profile／lineage／settings／pinned actorを要求し、可変地形の現在値とpendingは保存内で所有する。最大保存量はRIGSES14上限16MiB＋4096bytes。現在値CASと同様に、snapshotは全履歴・変更権限の証明ではない。

## 今回の確認

地形削除→空中、同UUID／ColliderId再生成→別handleの新接地、support定義編集、Capsule寸法編集とoverlap拒否、段差途中の削除／変更／no-op、並進床carry、pending Jump・構造FIFO・targetと別PID128Tick再開、完全State／全event／最終保存のRuntime間一致、古いowner／破損witness／profile／遅い失敗の全保持を確認する。旧RIGSES14結果と旧Controllerの直接関連経路も検査する。

初回は数値・一般ECS Sessionの公開C#接続。新Controller sceneの可視Lab／Game／SDK Console、dynamic push／回転床、長期性能、ARM64／他Target、全旧回帰／G5／CI／正式保存点は次の別工程とする。

## 公開C#の最小例

```csharp
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

long s = Fix64.Scale;
var actorId = EntityId.Parse("7a000000-0000-4000-8000-000000000001");
var floorId = EntityId.Parse("7a000000-0000-4000-8000-0000000000c8");
var body = RigidShapeMassProperties.CreateBody(1, s,
    RigidGeometry.Capsule(s / 8, s / 4),
    new(0, 3 * s / 8 + s / 4096, 0), isStatic: true);
var world = new RigidDynamicsWorld([body],
    [new(200, PhysicsVector3.UnitY, 0)], kinematicBodies: [1]);
var session = new MutableControllerSession(world,
    [new(actorId, 1), new(floorId, 200)], actorId, new(1));

session.SetInput(session.ControllerHandle, new(new(s / 256, 0, 0)));
var support = session.Ground!.Value; // UUID / index / generation / kind / hash
session.QueueDestroyTerrain(support.Handle);
byte[] pending = session.Save(); // input + FIFO + current support are all owned
var restored = MutableControllerSession.Load(pending);
var result = restored.Step(); // apply FIFO, re-probe, one 64Hz Step, publish
bool airborne = !restored.State.Grounded;
```

`QueueCreatePlane`／`QueueCreateMesh`／`QueueCreateBody` は生成後の完全handleを成功Step後に解決する。`QueueEditBody(handle, expected, replacement)` は現在のraw primitive定義CASで、Capsule actorはCapsuleのまま寸法／質量を変更できる。既存形状の寸法下限を維持する。`Ground`／`StepTarget` は現在の完全ownerと定義hashを返し、kinematic位置変化は定義hashを変えない。`PendingCount` と `ClearCommands` は構造FIFOだけを扱い、保留入力と床targetはそれぞれ `PendingInput`／`PendingKinematicTargets` で確認する。

再現入口は `eng/verify-physics-mutable-controller.ps1 -OutputDirectory <fresh-workspace-directory>`。私有Buildと両Runtime repeat、mixed pending／段差途中の各別PID128Tick再開を行い、状態全bytes・contact／trigger／構造owner event／query hit全field・最終保存を比較する。
