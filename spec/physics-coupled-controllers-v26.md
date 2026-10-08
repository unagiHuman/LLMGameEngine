# 一般3D回転床・Dynamic支持・複数Controller v26

Coupled26は直立kinematic Capsuleの固定rosterを、一つのRigid／ECS権威で動かすテスト制作向け契約。旧Integrated24とRoute25の数値・保存契約を変更せず、新CPLSES26／PHYCGM26／PHYLAB26を使う。

## 公開C#

```csharp
using Engine.Physics;
using Engine.Physics.Session;
using Samples.PhysicsController;

var session = new CoupledControllerSession(authoredWorld, bindings,
    [new CoupledControllerDefinition(actorA, new CapsuleControllerSettings(bodyA)),
     new CoupledControllerDefinition(actorB, new CapsuleControllerSettings(bodyB))]);
session.SetInput(session.Get(actorA).Handle, new CapsuleControllerInput(walkA));
session.SetInput(session.Get(actorB).Handle, new CapsuleControllerInput(walkB));
session.SetPlatformMotion(floor, session.Get(floor).Handle,
    targetPosition, durationTicks, worldAngularVelocity);
session.QueueBodyImpulse(dynamicFloor, session.Get(dynamicFloor).Handle,
    impulse, worldOffset);
var result = session.Step();
var restored = CoupledControllerSession.Load(session.Save());
var game = new PhysicsControllerGame(restored);
```

WorldはContactManifoldCcdを有効にし、全DynamicをContinuousBodiesへ登録する。Body形状はSphere／Box／Capsule、Plane／所有Static Mesh地形、Ball／Hingeの合計32rowを維持。Controllerはidentity姿勢の直立kinematic Capsule、Actorとkinematic床はJoint endpointにできない。custom ECS systemはSessionを直接Stepする。Gameはcustom systemを受理しない。

rosterは1〜64、World全Bodyも64以内。Entity／fullhandle／BodyIdが全員固有で、Actorの生成・削除は禁止。Capsule寸法等のCASは全profile検査を受ける。実行時のController登録・解除は今回の契約に含まない。全Actor＋床plan＋manual targetの合計64以内で、単一Actor用の63床上限を各Actorへ重複適用しない。

全Actorのinput／stateを同じ開始Worldから計画し、全Actor targetをまとめて唯一のRigid Stepへ渡す。全poseをECSへ転記してECS Stepを一回だけ行う。結果stateはSessionのEntity順、numeric APIのStatesはBodyId順。単純な静止支持上でのActor同士の接近は、相対castの共通safe fractionで停止する。動く支持との競合、段差開始とActor接近の重なり等、実経路を証明できない場合はTick全体を具体拒否する。

## 支持と回転

kinematic Boxは初期姿勢をpure-Yに制限せず、世界座標の角速度XYZを使う。ノルム4rad/s以内、planは1〜65,536Tick。並進始点／終点の各座標±1024m、各軸1/8m/Tick以内。並進は絶対Tickの整数補間で終端exact、回転は実CCD driftのnormalized Eulerで積分する。終端ではplanを外し、その姿勢で停止する。回転周期後の姿勢一致は保証しない。

carryは開始時の支持体並進と角速度×Actor相対位置を1Tick積分し、Boxでは現在支持faceの予測終端planeへ直立Capsuleを投影する。walkable閾値を越えたfaceは実終端probeで支持を外す。edge／corner支持、投影normal Yが1/4未満、carry／targetの距離超過等は具体拒否する。全TickのActorと回転Boxの経路は、分割driftと丸め誤差を包含するface-plane Bernstein証明で検査する。終端だけの検査を全経路証明の代わりにしない。

Dynamic支持は有限質量・実速度・角速度を保持し、接触／Impulse／Jointを同じRigid solverで解く。carry計画は開始速度を使い、外力・接触・Joint後の実Worldへ再probeして支持ID／normal／groundedを更新する。未来poseは計画用の幾何viewで、追加積分した別Worldを権威として保存しない。Controller本体の応答質量は無限で、有限質量Actorは未実装。

candidate-only角速度は公開World／保存前に消し、次Tickに保存planから再供給する。support metadataは定義hashとUUID／fullhandleを持ち、現在poseはPhysicsで取得する。構造FIFOに変更があれば全Actorを再probeし、同Collider ID再生成でも旧段差／支持世代を引き継がない。

## 命令・保存

`ControllerInputCommand(entity, handle, input)`、`PlatformAngularCommand(entity, handle, omega, duration)`、`BodyImpulseCommand(entity, handle, impulse, worldOffset)`は所有者付き命令を作る。ImpulseはDynamic限定、各軸±32、worldOffset各軸±16、1Bodyにつき最新1件。古いfullhandleや別Entityは拒否する。

|命令|raw引数|
|---|---|
|controller-input|UUID index generation x y z jump|
|platform-angular|UUID index generation omegaX omegaY omegaZ duration|
|platform-motion-angular|UUID index generation targetX targetY targetZ duration omegaX omegaY omegaZ|
|body-impulse|UUID index generation impulseX impulseY impulseZ offsetX offsetY offsetZ|
|clear-impulses|なし|

既存input／Walk／Jump命令はprimary Actorへ接続する。選択Actorにはcontroller-inputを使う。clear-inputは全Actorのpendingを消す。既存並進／Yaw／Stop／manual targetも26で使え、Yawは世界Y角速度へ対応する。Once／Loop／PingPong経路は旧Route25で維持し、26へはまだ合成しない。

全ActorのEntity／fullhandle／settings／state／pending input、床のXYZ角速度plan、manual target、owned Impulse、一つのRIGSES22と構造FIFOを完全保存する。数値・ECS／RNG・canonical保存の最終検査が終わるまで旧ownerを保持し、一人でも失敗した場合は全員のinput・queue・World・RNGを維持する。Restoreは全rosterと初期lineage一致を要求する。

Inspectのprimary Controller.stateへcontrollers／platformAngularRates／bodyImpulsesを追加し、全Actorの実ID・handle・支持・carry・pendingを読む。authoring.pinnedは全Actorに適用する。GameのSupportsCoupledControllers／IsControllerで発見できる。

```powershell
pwsh eng/engine.ps1 physics console --profile coupled26 --log-level play --output artifacts/my-coupled-console
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Coupled26 --log-level play --output artifacts/my-coupled-lab
pwsh eng/engine.ps1 project open --path <SDK9-project> --console --controller-profile coupled26 --log-level play
```

Scene editingは常にtrue、Stabilization19は非対応。明示false／trueは準備前に拒否する。新SDK9のPHYCGM26 pairが必要で、旧SDKへ暗黙移行しない。snapshotでprofile省略時は保存値を継承し、明示不一致は拒否する。既定1秒の履歴とplay／test／detailedログは独立して維持する。

主要経路と既知の限定は[進捗](../plans/physics-coupled-controllers-progress.md)を参照。NativeAOT全26制作、他Target、任意配置／大人数性能、長期64Hz、全旧回帰・出荷受入は別確認。
