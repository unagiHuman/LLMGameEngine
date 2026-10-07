# Controller制作Sample／SDK9

PhysicsControllerGameは作者の公開numeric ownerまたは完全Scene Sessionを所有する。新しい試用の入口はRoute25。Integrated24の歩行・Jump・Dynamic／Joint応答へ、保存される任意の折れ線・往復・ループ床を追加する。対応機能をCapabilitiesとController.state.capabilities、経路対応をSupportsPlatformRoutesへ公開する。

|モード|用途|Scene|
|---|---|---|
|Route25|Integrated24の機能＋Once／Loop／PingPong経路、継続Y軸回転|常に編集可能|
|Integrated24|歩行／Jump／段差、Dynamic／Joint応答、並進＋Y軸回転床|常に編集可能|
|Locomotion23|歩行／Jump／段差、並進移動床|常に編集可能、static／kinematicのみ|
|Dynamic16|水平歩行とdynamic押し返し|既定固定、editableScene: trueで編集|
|Joint18|水平歩行、dynamic押し返し＋Joint|既定固定、editableScene: trueで編集|
|Yaw17|有限Box床の幾何yaw carry|固定|

Dynamic16／Joint18だけがstabilized: trueを選べる。Route25はRoutedControllerSessionの内側に唯一のIntegratedControllerSessionを所有し、Scene／ECSと物理を一つのTickで進める。Integrated24と旧modeの契約・保存形式は維持する。

任意World、全physics binding、Actor UUIDとCapsule設定を渡せる。次の例は作者が用意したkinematic床を1m先まで64Tickで往復させる。経路は実UUID／index／generationを固定し、壁時計ではなくSimulation Tickから再開する。

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;

var session = new RoutedControllerSession(new IntegratedControllerSession(
    authoredWorld, bindings, actorEntity,
    new CapsuleControllerSettings(actorColliderId)));
var floorId = session.GetColliderId(floorEntity);
var start = session.Physics.Bodies.Single(b => b.State.Definition.Id == floorId).State.Position;
var game = new PhysicsControllerGame(session);
game.Execute(game.PlatformRouteCommand(floorEntity, game.Handle(floorEntity),
    [new PlatformRouteLeg(start + new PhysicsVector3(Fix64.Scale, 0, 0), 64)],
    PlatformRouteMode.PingPong),
    (score, delta) => checked(score + delta));
game.Execute(new DevelopmentCommand("step", []), (score, delta) => checked(score + delta));
var restored = PhysicsControllerGame.FromSave(game.Save());
game.Execute(game.PlatformStopCommand(floorEntity), (score, delta) => checked(score + delta));
```

Sessionを直接使う場合はSetPlatformRoute(entity, handle, legs, mode)。各PlatformRouteLegは絶対座標のTargetPosition、DurationTicks、任意のYawSpeedRawを持つ。Onceは終端で終了、Loopは最後のtargetを開始位置へ一致させ、PingPongは復路のdurationを維持してyaw速度を反転する。同じ位置の1leg Loopにyaw速度を指定すれば継続回転になる。

Route25は最大63経路、1経路1〜8leg、各leg1〜65,536Tick、全始点／終点の各座標±1024m、並進各軸1/8m/Tick以内。内側のplan／manual target合計63も維持する。非zero yawはpure-yaw Boxだけで絶対値4rad/s以内。並進の終点は整数補間でexact、回転は実Rigid driftのnormalized Eulerで、周期後の姿勢一致は保証しない。支持carryはsurface tangentの直線積分を使う。

経路受理は定義・速度・寿命の検査で、未来の全区間やループ全体の衝突証明ではない。各StepのCCD／接触・Actor経路の証明で拒否した場合は旧保存値を保持する。同じ床の単発plan／manual targetと経路は競合を拒否する。PlatformStopCommand／ClearPlatformMotionは経路と現在subplanを取消し、後のTickで自動再開しない。古いfloor handle、削除・再生成後の別世代へ経路を付け替えない。

Integrated24の一回限りの床planはSetPlatformMotion、手動一Tick並進targetはSetKinematicTargetsを使う。Locomotion23の公開Sessionと固定姿勢の並進planも維持する。Body／Plane／所有Meshの生成・削除、primitive raw CASは共通IControllerSceneAuthoringとfullhandle命令を使う。

GameのPlatformRouteCommandは`platform-route UUID index generation once|loop|pingpong "x,y,z,duration,yaw;x,..."`を作る。数値はraw整数、最大8leg。PlatformMotionCommand／PlatformYawCommand／PlatformStopCommand／PlatformTargetCommandも維持する。`platform-yaw`はUUID／index／generation／yaw速度raw／duration、`platform-motion-yaw`はUUID／index／generation／target XYZ raw／duration／yaw速度rawを受ける。

```powershell
pwsh eng/engine.ps1 physics console --profile route25 --log-level play --output artifacts/my-route-console
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Route25 --log-level play --output artifacts/my-route-lab
pwsh eng/engine.ps1 project open --path <SDK9-project> --console --controller-profile route25 --log-level play
```

Runnerは--development-runner --game-profile dynamic16|joint18|yaw17|locomotion23|integrated24|route25 --output <new> --shaders <directory>。GPU不要の操作は--cpu。23／24／25の--scene-editing false／--stabilized trueは準備前に拒否する。profileの起動省略は既存Dynamic16を維持し、snapshot起動は保存値を継承する。

Route25のLab／Consoleには往復／正方形Loop／Spin Loopの3操作があり、床の現在位置から距離1/16m・各leg16Tick、Spinは0.25rad/sを宣言する。Floor Stopで解除する。Jump／床単発並進・Yaw ±／Dynamic Body・Joint生成も共用し、Consoleの全文命令欄から任意raw経路を送れる。

保存は固定PHYCGM21、editable D16／J18 PHYCGM22、Locomotion PHYCGM23、Integrated PHYCGM24、Route PHYCGM25。Lab25はPHYLAB25、新SDK9はDEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25を明示する。Route25には25対応SDKが必要で、旧24のpairや形式を暗黙移行しない。profile／Scene／historyを省略したsnapshot起動は保存値を継承し、CoreCLR Method Reload／exact Restartで進行中の経路と現在subplanを保持する。

--history 1s|5s|10s|fullは保存・再生区間で、既定1sは64〜127Tickの完全checkpoint＋入力suffix。--log-level play|test|detailedは診断保存量で独立する。playは操作logなし、testは短い結果2file・合計512KiB以内、detailedは完全packet。すべて最新完全保存を維持する。

Game Load／Replayは保持入力を再実行し、全保存bytes・Scoreを照合する。live Loadは同じprofile／mode／初期lineage／履歴policyを要求する。返却Session／Observation／保存bytesは独立コピー。custom ECS systemの作者はSessionを直接Stepする。

経路の公開契約はspec/physics-platform-routes-v25.md、数値側はspec/physics-integrated-controller-v24.md、並進制作はspec/physics-controller-platforms-v23.md、旧編集はspec/physics-controller-scene-editing-v22.md。25も単一直立kinematic Actor・primitive Dynamic CCD・Ball／Hinge・static／kinematic支持の限定統合を使う。折れ線だけが通れる段差等は実Rigidの直線を証明できなければ拒否する。一般3D回転床、dynamic支持／有限質量Actor、複数Controller、NativeAOT全25／他Target／長期64Hz・出荷受入は別工程。
