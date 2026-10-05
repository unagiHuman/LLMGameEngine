# 固定Entity Physics Sessionの実装・進捗

2026-10-04の追加「よろしく」で、[Entity Sessionの可視Lab](physics-session-lab-progress.md)を別の受入範囲として追加した。以下のGPU/Lab未変更・次Labの記述はこのSession library検証時点の履歴であり、Labの実画像・実操作・保存と共有Source監査の状況は追加進捗を参照する。

2026-10-04「次よろしく」。直前の固定Entity登録・入力・姿勢・完全Snapshotという提案を進めた。[v10事前契約](../spec/physics-session-v10.md)、原W44/W45、[v9 Capsule controller](physics-controller-progress.md)を参照する。

## APIと制作例

新しい`Engine.Physics.Session`は`Engine.Physics`と`Engine.Contracts`へ依存する。`PhysicsSession`が完全controllerを所有し、既存`EntityId` UUIDとBody/Plane/Meshの全root ColliderIdを一対一登録する。UUID Ordinal順、最大96で固定し、欠落・余剰・重複・defaultを具体的に拒否する。Child/Triangleを別Entityとして登録しない。

```cs
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
const long S = Fix64.Scale;
var actorId = EntityId.Parse("00000000-0000-0000-0000-000000000001");
var floorId = EntityId.Parse("00000000-0000-0000-0000-000000000002");
var planeId = EntityId.Parse("00000000-0000-0000-0000-000000000003");
var actor = RigidShapeMassProperties.CreateBody(1, S,
    RigidGeometry.Capsule(S/8, S/4), new(0,5*S/8+S/4096,0), isStatic:true);
var floor = RigidShapeMassProperties.CreateBody(100, S,
    RigidGeometry.Box(new(S,S/8,S)), new(0,S/8,0), isStatic:true);
var world = new RigidDynamicsWorld([actor,floor],
    planes:[new(200,PhysicsVector3.UnitY,0)], kinematicBodies:[1,100]);
var session = new PhysicsSession(new CapsuleControllerWorld(world,new(1)),
    [new(actorId,1),new(floorId,100),new(planeId,200)]);
session.SetKinematicTargets([new(floorId,new(S/128,S/8,0),PhysicsQuaternion.Identity)]);
session.SetInput(actorId,new(new(S/64,0,0))); // translation / 64Hz Tick
byte[] pending = session.Save();
var result = session.Step();
var actorPose = session.GetPose(actorId); // authoritative 3D fixed-point pose
EntityId? support = session.GroundEntity;
var resumed = PhysicsSession.Load(pending);
resumed.Step(); // identical nested controller, Entity mapping and pending consumption
```

`Bindings`、`Controller`、`Poses`、`PendingKinematicTargets`は独立コピー。`ControllerEntity`、`GroundEntity`、`PendingInput`はnested controllerから導く。`GetColliderId`/`GetEntity`で明示対応し、Body/Mesh poseだけを返す。Planeには一意な有限COMがないため`SESSION_PLANE_POSE`を返す。

Entity inputはcontrollerだけ、target batchはterrainの並進kinematicだけ。入力とtargetは旧controllerへ一元保存し、外側で二重に所有しない。複数targetの登録順・入力列挙順に依存せず、公開viewはUUID順、Worldへ渡す順は既存Collider順となる。`Step`は候補controllerの成功後にpose/Trigger配列を構築してから交換する。TriggerのCollider A/B順とevent順は維持し、UUID順で左右を入れ替えない。raw Hitのroot/Child/Triangle/FeatureIdも保持する。

## 保存と失敗保持

`PHYSES10`は52byte header、40byte登録×N、完全`PHYCTL09`、外SHA256。UUIDを36byte lowercase ASCIIで持ち、Guid混合endianやlocaleを使わない。最小795bytes、最大controller budget+4096bytes。bindingCount@44、nestedLength@48、entries@52を固定する。

Loadは外hash・version・fingerprint・長さ・件数・strict UUID順・全root coverage、nested controllerのcanonical検証を行う。Restoreは対応表exact一致とnested topology/settingsをprivate clone上で確認する。破損Save、列挙例外、無効target、carryの天井衝突、異なる登録/geometry/settingsで失敗した場合は全Stateと両pendingを保持する。一般生成削除やallocator/RNGを追加した完全ECS保存ではない。

## 検証

最終確認: [session-20261004-v1 report](../artifacts/physics/session-20261004-v1/report.json)。入口は`eng/verify-physics.ps1 -OutputDirectory <new>`。

|実行|主要検査|payload行/bytes|結果|
|---|---:|---:|---|
|CoreCLR|55,811|17,319 / 24,105,046|成功|
|NativeAOT|55,811|17,319 / 24,105,046|CoreCLRと全bytes一致|
|CoreCLR repeat・別PID|55,811|17,319 / 24,105,046|初回と全bytes一致|

全payload SHAは`12fa2d07bcd4b33dbe54d3d093ece6dccbc614b5433fafba23f311d7982add59`。33実行report、36commandのexit0、596 script検査成功、62 positive比較と2 negative controlを確認した。旧v9 prefix16,841行のSHA `d0e960f0cbd0ec55de6eb91e869fac8ffcf178fbc367e37fda754d20d625ae3b`を3実行とも維持した。対象120Sourceは実行中変更0で、Core/Nativeの両Buildも警告0・エラー0。

両Runtimeでfree/rotation/contact/dynamics/shapes/activity/JointCCD/Mesh/MeshCCD/filter-trigger/kinematic/controller/controller-stage/session/session-stageの15領域について、別PID128Tickの全suffix/final bytesが一致した。新Sessionは通常接地・移動床input/target保留と段差途中進行からの再開を扱う。TriggerのEntity写像は地形ペアを含む別40Tick fixture、非zero Trigger cacheの別PID継続は旧filter-trigger領域で確認した。

今回のSourceは未commitの共有作業ツリーであり、HEADだけを検証Sourceの識別子にしない。`source-before.json`/`source-after.json`で対象ファイルの全bytes hashを識別する。実行後の本進捗・索引・AGENTS更新は文書差分確認として分離し、実行原本は変更しない。

事前CoreCLR限定`session-preflight-20261004-v2`は2,418検査成功。登録順、Body/Mesh pose、直接v9入力との全Save/raw Hit/Impulse/Trigger一致、Jump着地、複数移動床の独立終端位置、地形Triggerを含む全pair写像、キャラクター自身のEnter/Exitと逆UUID順を確認した。公開コピー・列挙途中例外・target数値拒否・carry crush・Restoreの登録/geometry/settings差も全pending保持で検査した。通常接地/移動床のpendingと低速段差途中の各128Tick再開、hash・再hashしたcount/length/version/fingerprint/UUID/参照/nested input/stage owner拒否を含む。

初回`session-preflight-20261004-v1`は803項目目`session-trigger-map-exact-0`で失敗した。検査が全Triggerをactor1/trigger150だけと仮定したが、trigger150/plane200も対象だった。全raw pairのTick/kind/ColliderA/B/EntityA/B写像とactor自身のEnter/Exitを別々に要求する検査へ修正した。production Session/旧数値は変更していない。失敗原本は保持する。

Session追加とProbeへの参照追加に必要な2つのlock graphを意図的に更新し、locked restore成功を確認した。外部packageのversion/contentHashは維持した。Core/Contracts/Gameplay/Physicsの旧lock bytesも維持した。

## 範囲と次

固定登録1 controller＋static/translation-only terrain、64Hz・single-thread直列呼び出しに限定する。旧60Hz一軸`DeterministicWorld`とworld-local `EntityHandle`、旧GameSave/Physicsの数値・保存を維持した。Simulationへfloat/GPUの結果を戻さない。

一般mutable ECSの生成削除/ID再利用/構造変更queue/RNG、複数controller/dynamic push、回転platform、SDK/Console/Scene保存、一般System実行器、長期/性能・ARM64/他OS/G5、全旧回帰/Clone/CI/正式保存点は今回認証していない。描画/GPU/Labのコードは変更・再検証していない。v9 Labの検証結果はそのSourceの証拠として維持する。

次は可視Capsule LabをSession経由へ接続し、Entity宛入力・移動床target・pose・保留保存を同じ公開経路で確認する。SDK/Consoleと一般構造変更は別の受入範囲へ分ける。
