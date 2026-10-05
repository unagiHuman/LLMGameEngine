# Capsule controller の実装・進捗

2026-10-04「次よろしく」。直前に提案したCapsule controllerの滑り・段差・移動床追従を進めた。[事前v9契約](../spec/physics-controller-v9.md)、原P4 W43/W44/W47、[v8 Kinematic](physics-kinematic-progress.md)を参照する。

## APIと制作例

`CapsuleControllerWorld`が完全Worldを所有し、公開`World`は独立cloneを返す。`Settings`、`State`、`PendingInput`、`Tick`、`SetInput`、`SetKinematicTargets`、`Step`、`Save/Load/Restore`を公開した。既存kinematic Capsuleをcontrollerとして指定し、terrainのtargetとcontrollerの終端targetを成功時だけ消費する。

```cs
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
const long S = Fix64.Scale;
var capsule = RigidShapeMassProperties.CreateBody(1, S,
    RigidGeometry.Capsule(S/8, S/4), new(0,5*S/8+S/4096,0), isStatic:true);
var floor = RigidShapeMassProperties.CreateBody(100, S,
    RigidGeometry.Box(new(S,S/8,S)), new(0,S/8,0), isStatic:true);
var terrain = new RigidDynamicsWorld([capsule,floor],
    planes:[new(200,PhysicsVector3.UnitY,0)], kinematicBodies:[1,100]);
var controller = new CapsuleControllerWorld(terrain, new(1));
controller.SetKinematicTargets([new(100,new(S/128,S/8,0),PhysicsQuaternion.Identity)]);
controller.SetInput(new(new(S/64,0,0))); // pending horizontal translation / 64Hz Tick
byte[] pending = controller.Save();
var result = controller.Step();
var restored = CapsuleControllerWorld.Load(pending);
restored.Step(); // same ground, carry, nested World and endpoint Trigger bytes
```

対象は直立identity Capsuleとstatic/並進kin terrainのみ。Plane、finite Mesh、primitive/flat Compound、Layer/Mask/disabled pairを扱い、Triggerを阻止しない。動的body/Joint/自身がTriggerのcontroller、初期solid overlap/touchは具体的に拒否する。dynamic push/回転platform/MTD/同時moving terrain全般の応答は後続。

## 経路と保存

64Hz整数入力で、最大4反復の壁/角slide、walkable slope、上限1/16m step、gravity/jump、接地snapを実装した。Capsuleの丸い端でwalkableな小段差をslideで越える場合もある。step代替はup→horizontal→walkable downを全部Castし、頭上・終端clearance・通常slideより前進する条件を満たして採用する。遅い入力では最大1/8m前方の有限着地点を先に証明し、実入力分だけ高い位置で前進する。`State.StepProgress`に開始位置・着地点・support・開始Tick・方向を保存し、毎Tickの経路を再Castする。停止/方向変更/Jump/阻止/64Tick上限で解除し、繰り返し持ち上げない。

kin terrainのcarryを先に行い、terrain終端を固定して歩行pathを評価する直列phaseである。supportは相対位置が一定のcarry phaseだけ除外し、歩行phaseでは全child/triangleを検査する。他moving terrainはswept AABB交差で保守拒否し、carryの天井等への衝突も全状態保持で拒否する。nested Worldの直線driftをstep polylineの安全証明としない。dynamic/Jointがないprofileの終端poseと終端Trigger観測へ接続する。

controller専用Castでは現在support planeの全closing pathを保守評価し、平行歩行や角の最近法線変化でglobal speedだけのCAが止まる問題を修正した。8raw投影guardと64raw退避guard、dot−4rawまでのslide丸め残差、mandatory recast/exact終端overlap拒否を使う。旧Queryの公開処理・64反復・1024raw guard・4096raw近接帯は保持する。

`PHYCTL09`は設定、接地/垂直速度/step/carry/displacement、nullable pending入力、nullable段差経路、terrain pendingを含む完全nested Worldとhashを保存する。設定・flag・ID・値域・ground probe・body速度とdisplacementの一致・段差経路の再証明・長さ・canonicalを検査する。Tick0のground省略改竄も拒否し、Restoreのtopology比較は独立clone上で実施する。

## 検証と起動

最終CPU原本は`artifacts/physics/controller-20261004-v2`。CoreCLR・NativeAOT・CoreCLR repeat各53,392検査、16,841行/23,296,942bytesが全bytes一致した。payload SHA256は`d0e960f0cbd0ec55de6eb91e869fac8ffcf178fbc367e37fda754d20d625ae3b`。旧v8の15,495行とSHAを含む各旧版guardを維持し、接地/入力/platform pendingと段差途中を含む13領域で両Runtime別PID128TickのSave/event/finalを照合した。32 command、495 wrapper検査、56比較（54同値・2負対照）、104Source前後変更0。未commitの共有Source確認であり正式保存点とは区別する。

実行後、`eng/verify-physics.ps1`のreport `scope`説明が旧9領域のままだったため、実装済みcontroller等と13領域へ文言だけ訂正した。検証処理・閾値・production Sourceは変更していない。上記runは旧説明文を含む原本のまま保持し、この訂正は差分確認として分ける。

可視Lab最終原本は`artifacts/physics-lab/controller-20261004-v3`。両Runtime各359検査/実GPU、504操作/470Step/505Frame、286行の完全physics State一致、163Source前後変更0。各Renderer Created229/Destroyed229/live0/allocation0、submitted/completed serial524を確認した。State SHA256は`ac8fa1974337cc3d1e40955b9897bf6de25d734d8d8088625b70399347fa0004`。カメラ変更前v2のStateとも一致する。実画面のTick80では位置(約1.480,0.688,0.125)m、GroundId101、normalY1で段差上に着地し、32Tick合計carry(0.25,0,0)mを検査した。

通常確認は`eng/verify-physics.ps1`と`eng/verify-physics-lab.ps1 -OutputDirectory <new> -Gpu`。

```powershell
eng/engine.ps1 physics lab --output artifacts/physics-lab/controller-interactive-new --scenario CapsuleController
```

10番目のLabはmoving floor、6.25cm step、wall、直立Capsuleを表示する。32Tickのfloor carryからstepへ進み、ground normal・位置・垂直速度・carryをHUDへ接続する。Jumpボタン/キーIのpending入力をSession tapeに保存し、`PHYLAB09`でcontroller/初期/current/全commandを所有する。Save/Load/Replayはcontroller stateも全bytes照合し、旧9シーンの`PHYLAB01`は維持する。表示はVulkan Color readback→Win32/GDIで、直接Present/60FPSの認証ではない。

[段差途中の実画面](../artifacts/physics-lab/controller-20261004-v3/CoreCLR/capsule-controller-step-window.png)と[段差上に着地した実画面](../artifacts/physics-lab/controller-20261004-v3/CoreCLR/capsule-controller-window.png)を保存した。表示側のカメラだけをcontroller用に調整し、物理をfloat表示から変更していない。

## 初期失敗と修正

- 最初のpreflight restoreはworkspace cache環境を設定しておらずNU1301/NU1900で失敗した。既存lockのまま適切なcache環境で再restoreした。lock更新は行っていない。
- preflight v1は1/32m stepを越えた位置は正しかったが、丸い端のwalkable slideでも明示step flagを要求したfixtureが失敗した。位置・skin受入は維持し、明示step flagは1/16m代替stepへ要求する。
- v2はstep角の最近法線変化でCAの64反復上限へ達した。controller専用の支持面closing rateをbody/plane/meshへ接続し、公開Queryは維持した。
- v3は斜面の丸め接線をstrict dot≥0で捨て、歩行が進まない問題を検出した。−4rawまでの候補丸めを許容し、次Cast/終端exact overlapの検査は維持した。
- source reviewでcontroller Trigger入力とTick0 ground省略改竄の拒否、結果hit配列のcommit前確保を追加した。
- 段差途中経路の修正前preflight v4はCoreCLR 3,209検査/895行で成功。全初期原本を保持し、後続両RuntimeとLabの認証と区別する。
- 最初の全CPU run `artifacts/physics/controller-20261004-v1`は両Runtime/repeat各51,908検査・16,390行/22,634,346bytes一致、12領域の別PID128Tick再開、104Source変更0で成功。ただし段差の途中経路を保存する修正前の結果である。
- 最初の可視Lab `artifacts/physics-lab/controller-20261004-v1`はCoreCLR CPU355検査後、実UIで`LAB_UI_CONTROLLER_MOVE`に失敗した。1/64mの遅い歩行が丸い段差角で止まり、1Tick入力だけで着地点を評価する問題を検出した。Labの速度を上げず、最大64Tickの保存可能な段差経路と1/64m・1/256m入力/解除/再hash改竄/別PID途中再開の回帰を追加した。失敗時のGPU回収観測は取得できず、正常回収成功とは扱わない。原本は保持した。
- 段差修正後のpreflight v5は低速1/256mで段差へ接地したが、壁に阻止された分の入力を捨てるため168Tickの終了時Xが約0.612mで、fixture要求0.625mへまだ届かず失敗した。経路・速度・位置受入を変更せず、進入に必要な時間として実行を184Tickへ延ばした。
- preflight v6はCoreCLR 4,693検査/1,346行で成功。段差中の128Tick再開、方向変更/期限解除、途中保存の再hash改竄、moving terrainによる証明失敗のatomic保持を含む。
- Lab v2は両Runtime各359検査/実GPU、504操作/470Step/505Frame、各Renderer Created229/Destroyed229/live0/allocation0でcontrollerの段差上着地・25cm carry・Jump・Save/Load/Replayを通過した。しかし実行中に別描画作業の4Source（ForwardRenderer/MaterialProgramsGPU/RenderPipeline/RenderingAuthoringCatalog）が変わり、wrapperのSource整合性検査は失敗した。原本を保持し、同Sourceの最終成功とは扱わない。実画面で段差上のCapsuleが壁に隠れていたためcontroller専用カメラを左前方へ変更し、再検証する。

本結果はWindows x64限定主要経路である。一般ECS/SDK/Console、大きな段差、dynamic押し返し、回転platform、長期/性能、ARM64/他OS/G5、全旧回帰/fresh clone/CI/正式保存点は追加認証しない。

次はW44の固定Entity登録を持つPhysics Session。EntityIdとColliderIdの固定対応、64Hz入力・pending所有、3D pose読取と完全controller Snapshotの保存を一つのSessionへ接続する案を優先する。現行`Engine.Simulation.DeterministicWorld`は60Hz一軸SphereMotion、`GameState`とSDK生成も固定Sphereで、新Physicsの登録/復元とは別の実装である。生成削除・旧GameSave移行・SDK/Console接続は依存を確認して別受入へ分ける。今回その実装へは着手していない。
