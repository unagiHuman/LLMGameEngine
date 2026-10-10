# Controller制作Sample／SDK9

PhysicsControllerGameは作者の公開numeric ownerまたは完全Scene Sessionを所有する。複数Controller・一般3D回転床・Dynamic支持の試用入口はCoupled26。経路制作はRoute25を使う。対応機能をCapabilitiesとController.state.capabilities、複数Controller対応をSupportsCoupledControllers、経路対応をSupportsPlatformRoutesへ公開する。

Coupled26は任意World／全bindingとCoupledControllerDefinitionの固定rosterを受けるCoupledControllerSessionを所有する。SetInputは各Actorのfullhandle、SetPlatformMotionは世界XYZ角速度、QueueBodyImpulseはDynamic ownerを指定する。全Actorを同じ開始Worldから計画し、Rigid／ECSを各一回だけStepする。Dynamic床の実速度・角速度・有限質量・Joint応答を維持し、実終端の支持へ再probeする。詳細と短いC#例はspec/physics-coupled-controllers-v26.md。

|モード|用途|Scene|
|---|---|---|
|Material27|Coupled26＋Collider別静止／動摩擦・反発・combine・owned Material CAS|常に編集可能|
|Coupled26|固定rosterの直立Capsule、世界XYZ回転Box床、Dynamic支持とImpulse|常に編集可能|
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

Runnerは--development-runner --game-profile dynamic16|joint18|yaw17|locomotion23|integrated24|route25|coupled26 --output <new> --shaders <directory>。GPU不要の操作は--cpu。23／24／25／26の--scene-editing false／--stabilized trueは準備前に拒否する。profileの起動省略は既存Dynamic16を維持し、snapshot起動は保存値を継承する。

Coupled26のConsoleはActorを選択してWalk／Jump、kinematic Boxを選択してPitch／Roll／XYZ、Dynamicを選択してImpulseを操作する。LabはActor Nextで入力先を切り替える。`--profile coupled26`、Labの`--controller-profile Coupled26`、SDK project openの`--controller-profile coupled26`で起動する。Inspectorのcontrollers／platformAngularRates／bodyImpulsesは全員の所有者・支持・入力・実角速度planを表示する。

Route25のLab／Consoleには往復／正方形Loop／Spin Loopの3操作があり、床の現在位置から距離1/16m・各leg16Tick、Spinは0.25rad/sを宣言する。Floor Stopで解除する。Jump／床単発並進・Yaw ±／Dynamic Body・Joint生成も共用し、Consoleの全文命令欄から任意raw経路を送れる。

保存は固定PHYCGM21、editable D16／J18 PHYCGM22、Locomotion PHYCGM23、Integrated PHYCGM24、Route PHYCGM25。Lab25はPHYLAB25、Route25時点のSDK9はDEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25を明示する。Route25には25対応SDKが必要で、旧24のpairや形式を暗黙移行しない。profile／Scene／historyを省略したsnapshot起動は保存値を継承し、CoreCLR Method Reload／exact Restartで進行中の経路と現在subplanを保持する。

Coupled26はCPLSES26／PHYCGM26／PHYLAB26と26対応SDK9を使う。新serializerはDEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26。Lab26は選択Actorも保存する。全Actor＋床targetの合計64、角速度norm4rad/s、Body primitive／全Dynamic CCD／Joint32rowの限定で、Actorの応答質量は無限。roster実行時登録・有限質量Actor、26でのLoop／PingPong経路合成は後続。段差中・動く支持上のActor競合など実経路を証明できないTickは旧全状態を保持して拒否する。

--history 1s|5s|10s|fullは保存・再生区間で、既定1sは64〜127Tickの完全checkpoint＋入力suffix。--log-level play|test|detailedは診断保存量で独立する。playは操作logなし、testは短い結果2file・合計512KiB以内、detailedは完全packet。すべて最新完全保存を維持する。

Game Load／Replayは保持入力を再実行し、全保存bytes・Scoreを照合する。live Loadは同じprofile／mode／初期lineage／履歴policyを要求する。返却Session／Observation／保存bytesは独立コピー。custom ECS systemの作者はSessionを直接Stepする。

経路の公開契約はspec/physics-platform-routes-v25.md、数値側はspec/physics-integrated-controller-v24.md、並進制作はspec/physics-controller-platforms-v23.md、旧編集はspec/physics-controller-scene-editing-v22.md。25は単一直立kinematic Actor・primitive Dynamic CCD・Ball／Hinge・static／kinematic支持の限定統合を維持する。折れ線だけが通れる段差等は実Rigidの直線を証明できなければ拒否する。NativeAOT全26／他Target／一般配置・大人数性能／長期64Hz・出荷受入は別工程。

Material27: `--game-profile material27` / Console `--profile material27` / Lab `--controller-profile Material27`. Per-collider static and dynamic friction, restitution and deterministic combine modes use nullable authored Material CAS (`inherit` or raw coefficients and combine names). `MaterialEditCommand(entity, handle, expected, replacement)` owns a complete ECS lifetime. Body, Plane and Mesh are supported; compound child and per-triangle materials are outside this profile. Scene editing is required and Stabilization19 is unsupported. PHYCGM27 preserves applied and pending values through Save, Replay and exact Restart; earlier profile codecs remain available. Console edits the selected collider; Lab material controls target the selected Actor support shown in the HUD.

Joint28 is explicit (`--game-profile joint28` / Console `--profile joint28`) and requires the SDK9 PHYCGM28 pair. It retains Material27, multiple Controllers and general rotation floors. BallSocket, Hinge, Fixed, Distance, Slider, Spring and SixDof use public typed Joint definitions; `JointPresetDefinition` and `CreateJointCommand` create owned endpoints, and `JointEditCommand` compares the complete definition and Joint/Body lifetimes. Descriptor bytes come from `JointDefinitionCodec` (maximum 4096 bytes) and use canonical Base64. Console and Lab kind presets expand to the same saved `joint-spawn28` / `joint-edit28` commands. Old codecs are not migrated.

実Sceneを持つGameはPhysicsQueriesで最近傍／有無／全hit、形状Overlap／短い並進Castを公開する。結果はUUID／完全handle／観測Tickを持つ。Excluding(actorEntity, RigidQueryFilter.Solid())で自己・Triggerを除外でき、保持した入口もExecute後の最新ownerへ追従する。保留inputや構造編集を適用・消費せず、保存bytesを変えない。Controller.state.queriesからcollector・形状・距離／Cast制限を発見できる。内部配列割当は残る。固定presentation mirrorのEntity照会は未対応。詳しいC#例はspec/physics-query-usability-v1.md。
