# Controller・Dynamic／Joint・回転床の統合 v24

2026-10-07の依頼に対応する新しい `Integrated24` 制作モード。[v23](physics-controller-platforms-v23.md)の任意Scene・移動床制作と、v9の歩行／Jump／段差、v18のDynamic／Joint接触応答を同じ物理Tickへ接続する。テスト制作段階の限定契約であり、一般3D回転床や出荷認証を表さない。確認結果は[進捗](../plans/physics-integrated-controller-progress.md)へ記録する。

## 公開C#と唯一の権威

```csharp
var controller = new IntegratedControllerSession(world, bindings, actorUuid,
    new CapsuleControllerSettings(actorColliderId));
var floorHandle = controller.Get(platformUuid).Handle;
controller.SetPlatformMotion(platformUuid, floorHandle, targetPosition,
    durationTicks: 64, yawSpeedRaw: Fix64.Scale / 4);
controller.SetInput(controller.ControllerHandle,
    new CapsuleControllerInput(new(Fix64.Scale / 256, 0, 0), Jump: true));
byte[] pending = controller.Save();
var resumed = IntegratedControllerSession.Load(pending);
resumed.Step();
var game = new PhysicsControllerGame(resumed);
```

型は `Engine.Physics`／`Engine.Physics.Session`、Gameは `Samples.PhysicsController` にある。任意のActor UUID・full handle・Collider ID・Capsule設定を受け取り、共通 `IControllerSceneAuthoring` のBody／Plane／Mesh CASとJoint FIFOを持つ。任意delegateを制作Gameへ保存する契約はないため、custom ECS systemを持つSessionはSessionの直接Stepを使う。

唯一の永続Physics／ECS権威は `MutableRigidSession` のRIGSES22。新 `INTSES24` は設定、Actor寿命、歩行state、input、fullhandle付き床plan／manual targetとこの一つのSessionを保存する。数値 `IntegratedCapsuleController` は私有候補を返すstateless APIであり、二つ目の永続Worldや追加Stepを持たない。FIFO→移動計画→唯一Rigid Step→ECS→完全保存→外側owner検査の成功後にだけ交換する。後段System／RNG、crush、CCD／Joint残差、保存、stale寿命の失敗は旧input／plan／target／FIFO／全bytesを保持する。

## 数値profileと実際の経路

Actorは単一のidentity直立kinematic Capsuleで、無限応答質量のprescribed motionを使う。dynamic Bodyの反力でActor targetを押し戻す有限質量キャラクターではない。歩行・Jump・空中・段差・支持は既存Capsule設定の範囲。支持地形はstatic／kinematicであり、dynamic Bodyを静止した床として扱わない。

BodyはSphere／Box／Capsule、全dynamic Bodyの明示CCDとContactManifoldCcdが必要。BallSocket／Hingeはdynamic–dynamicまたはdynamic–固定static Body、保守的row数 `3*Ball + 6*Hinge <= 32`。Actor／kinematic／Trigger endpointを拒否する。Stabilization19はこのモードへ自動合成しない。

v9のgeometry-only計画ではdynamic Bodyをmask0で除外し、接触応答を静止障害物として近似しない。その計画が提案した終点について、実際にRigidへ渡す一本の直線と各地形の相対運動を全経路検査する。折れ線だけが通れる段差・slideなど、実直線を証明できない配置は `INTEGRATED_STRAIGHT_PATH` で拒否する。Dynamic／Joint応答、角Impulse、摩擦、warm state、wake／CCDは既存Joint18の接触閉包へ一度だけ接続する。

## 床の並進とY軸回転

床planはUUID／index／generation／Collider ID、開始Tick・始点・終点・duration、現在の受理済みorientation、raw yaw速度を所有する。並進はv23と同じ絶対TickのInt128整数補間で終点へexactに到達する。durationは1〜65,536Tick、Actorを除くplan／manual target合計は最大63。各軸±1024m、並進は各軸1/8m/Tick以内。Gameのplan終端は `MaximumTicks` 以内。

Y軸回転はkinematic Boxのpure-yaw姿勢のみ、角速度はrad/sの固定小数点で絶対値4まで。床qはRigidの各certified drift intervalでnormalized Eulerを実行し、CCD／Sweep／接触点速度も同じ角速度を使う。候補だけの角速度contextは成功Tickの保存前に消し、次Tickのrateは保存された外側planから供給する。回転しない旧modeの演算とcodecは変えない。

これはv17の絶対nlerp target・exact local-anchor orbitと別のrate契約。衝突でdrift分割が変われば床qの丸めも変わるが、同じ全State・入力からは同じ結果になる。支持床のcarryは開始時の並進deltaと `omega × (Actor位置 − 床COM) / 64` を足した直線のsurface tangent積分。local anchorの無滑り回転軌道と同値とは扱わない。

ActorのY軸床経路は不変top平面／全回転を覆う外向きcylinderで証明し、終端は実際の床姿勢で支持・skin・clearanceを再検査する。同じ支持IDの実normalを新stateへ保存する。床側面／床下crush等で全経路を証明できない場合は `INTEGRATED_YAW_ACTOR_PATH`、支持消失は `INTEGRATED_FINAL_SUPPORT`。床とdynamic primitiveの回転接触は実角速度を持つSweepと接触solverへ通すが、任意の近接回転配置・速度の成功を約束しない。既存の未証明運動／残差拒否を維持する。

同じ寿命へのplan置換は現在poseから開始する。manual targetと同じ床のplanは競合として拒否し、別床では共存可能。現在qを直接変更するmanual targetは拒否する。移動中の床削除は保留保存できるが、Stepはfullhandleを照合して拒否する。先にplanを止めてから削除する。

## 制作命令・保存・起動

|命令|一次入力|
|---|---|
|`platform-motion`|UUID、index、generation、target XYZ raw、duration（7引数）|
|`platform-yaw`|UUID、index、generation、yaw速度raw、duration（5引数）。現在位置を保持|
|`platform-motion-yaw`|UUID、index、generation、target XYZ raw、duration、yaw速度raw（8引数）|
|`platform-stop`|UUID、index、generation（3引数）|
|`platform-target`|v23と同じ一Tick並進target。現在qのまま|
|`clear-target`|全plan／manual targetを取消|

Gameは `PHYCGM24`、Labは `PHYLAB24`。旧21／22／23、旧Session、numeric CID／writerを読み替えない。Gameは既定1秒の完全checkpoint＋lossless入力suffixを維持する。保存／Replay、移動中のReload／別PID Restartへplanを含める。起動snapshotのprofile省略は保存値を継承し、明示した異なるprofileは準備前に拒否する。live Loadは旧profile／lineageを保持する。

```powershell
pwsh eng/engine.ps1 physics console --profile integrated24 `
  --history 1s --log-level play --output artifacts/my-integrated-console
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction `
  --controller-profile Integrated24 --history 1s --log-level play `
  --output artifacts/my-integrated-lab
```

Scene編集は常に有効、`--scene-editing false`／`--stabilized true` を起動準備前に拒否する。新SDK9 descriptorは21＋22＋23＋24を明示する。旧SDKの対応profileは維持し、24非対応SDKへ新modeを送る場合は具体診断で拒否する。

Lab／ConsoleはJump、床並進・停止、Yaw ±、Dynamic Body／Joint生成を同じmodeで使う。Inspectは実UUID／fullhandle、現在pose、capabilities、grounded／air、`platformMotions`／`platformYawRates`／`platformYawLaw`を公開する。任意target／duration／速度は公開C#または全文命令欄で指定できる。

一般3D回転床、dynamic ground／有限質量Actor、複数Controller同一World、任意経路／loop UIは別工程。今回の主要経路確認はWindows CoreCLRのテスト使用に限定し、NativeAOT新24全制作・他CPU／Target・長期64Hz・全旧回帰／CI／正式出荷受入を認証しない。
