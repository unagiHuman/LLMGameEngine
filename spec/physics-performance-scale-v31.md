# 物理の性能改善と明示Test256 World v31

一般Rigid Worldのテスト規模を、明示したprofileで最大256 Bodyへ広げる。既定の64 Body、既存の数値契約、旧保存形式の上限は維持する。接触準備の派生memoとIslandの人数集計を改善するが、solverの反復数・許容誤差・Sleep条件は変更しない。現在はテスト制作向けの契約である。

計測結果と確認の現在地は[進捗](../plans/physics-performance-scale-progress.md)を参照する。一般Sceneの安定64Hz、Controllerの256体化、出荷受入を示すものではない。

## 公開C# API

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

long s = Fix64.Scale;
var sphere = RigidGeometry.Sphere(s / 4);
var bodies = Enumerable.Range(0, 256).Select(i =>
    RigidShapeMassProperties.CreateBody((uint)i + 1, s, sphere,
        new PhysicsVector3((i % 16) * 2 * s, s, (i / 16) * 2 * s)));
var collision = new RigidCollisionConfiguration(
    scaleProfile: RigidWorldScaleProfile.Test256);
var world = new RigidDynamicsWorld(bodies, collision: collision,
    scaleProfile: RigidWorldScaleProfile.Test256);

int capacity = world.BodyCapacity;         // 256
int colliderCapacity = world.ColliderCapacity; // 288
var result = world.Step();
byte[] saved = world.Save();
var resumed = RigidDynamicsWorld.Load(saved);
```

`RigidWorldScaleProfile.Test256`はconstructor末尾の省略可能な`scaleProfile`で選ぶ。省略時は`ScaleProfile == null`、`ScaleProfileEnabled == false`、`BodyCapacity == 64`である。少ないBodyでもTest256を指定すればv31の保存になり、Body増加による暗黙のprofile変更はしない。未定義のenumは`WORLD_SCALE_PROFILE`で拒否する。

`RigidCollisionConfiguration`も独立した`scaleProfile`を持つ。Test256 World内でも旧容量の小さいcollision設定は使える。96件を超えるfilterや4,560件を超えるdisabled pairをauthoringする場合はcollision設定にもTest256を指定する。Test256 collision設定を旧Worldへ接続すると`WORLD_SCALE_PROFILE_REQUIRED`で拒否する。

`RigidDynamicsWorld.WorldScaleContractId`は
`physics-test256-body-input-ccd-kin256-plane16-mesh16-joint64-cache8192-collider288-pair41328-flat-fullstate-atomic-v31`。
既存の`ContractId`、Shape／Hull／Activity等の数値契約は維持し、新しい容量・保存選択はこの契約で区別する。

## 容量と変更しない数値範囲

|対象|旧既定|Test256|
|---|---:|---:|
|Body（Static／Dynamic／kinematicの合計）|64|256|
|1 StepのBodyWrench／BodyImpulse各件数|64|256|
|continuous Body ID／kinematic Body ID／保留kinematic target各件数|64|256|
|Plane|16|16|
|静的Mesh collider|16|16|
|一般Collider IDの合計|96|288|
|collision filter各件数|96|288（collision設定もTest256）|
|disabled pair各件数|4,560|41,328（collision設定もTest256）|
|Trigger pair各件数|4,560|41,328|
|Joint|64|64|
|persistent contact cache|8,192|8,192|
|一般Rigid World保存|既存形式別上限|8 MiB|

41,328は288 Colliderの全unordered pair数である。pair上限は全Bodyが同時に密集して正常に解ける性能保証ではない。Joint、contact cache、Mesh資産、Hull頂点・Compound子数などの既存資産上限は増やさない。固定Tick、4 substep、速度12反復、位置16反復、座標・速度・角速度・impulse・残差の既存検査を維持する。

`WithBodyChanges`／`WithTerrainChanges`／Material／Joint等の新しいWorld候補と所有copyはScaleProfileを引き継ぐ。異なるprofileのRestoreは拒否する。StepとTopology候補の失敗では、受理済みのTick・Body・warm state・Sleep・Trigger・保留入力を保持する。

## 一般ECS Session

`MutableRigidSession`へTest256 Worldと全Colliderの`PhysicsEntityBinding`を渡す。Sessionはnumeric ownerの`ScaleProfile`を保持する。

```csharp
using Engine.Physics.Session;

// bindingsは全Colliderを、互いに異なる有効EntityIdへ対応させる。
var session = new MutableRigidSession(world, bindings);
var profile = session.ScaleProfile;
byte[] fullState = session.Save();
var loaded = MutableRigidSession.Load(fullState);
```

一般ECSの上限は`EcsWorld.MaximumEntities == 256`で変えない。Body／Plane／Meshのbinding Entityと、物理を持たない一般Entityもこの合計へ入る。numeric Worldが最大288 Colliderを持てても、Sessionは全Colliderを別Entityへbindするため288 Colliderを収容できない。256 Body＋1 Planeは257 Entityとなり拒否する。床が必要なら255 Body＋1 Planeなど、一般Entity分も含めて枠を確保する。

Sessionの保留FIFOは`MaximumPendingCommands == 64`、完全保存は`MaximumSnapshotBytes == 16 MiB`である。UUID、index＋generationのfullhandle、Joint lifetime ledger、CASのExpected、一般ECS変更と唯一のRigid／ECS Tickの原子交換を維持する。authoringの1 Body payloadは既存の小さい形式を使い、Test256 Worldをそのpayloadへ入れると`MUTABLE_BODY_SCALE_PAYLOAD_UNSUPPORTED`で拒否する。

Session構築時の容量超過は`MUTABLE_SCALE_ENTITY_COUNT`、FIFO適用後の一般ECS超過は`ECS_ENTITY_COUNT`、profile不一致は`MUTABLE_SCALE_PROFILE`で診断する。公開契約は`MutableRigidSession.WorldScaleContractId`の
`rigid-ecs-test256-totalentities256-fifo64-ownedtopology-flatworld31-fullsave-v31`。

## 保存と復元

Test256のnumeric保存は`PHYSCL31`／version31である。旧64 Worldのdecoderへ大きなcountを渡す入れ子は使わず、以下のpersistent状態を平坦な専用payloadへ保存する。

- Tick、設定、contact-manifold CCD／安定化／Material／Joint種類の有効状態。
- 全Body定義・Geometry・pose・velocity・angular momentum・Static／kinematic属性、Plane、所有Mesh資産。
- Joint資産と通常／advancedの全warm accumulator、persistent contactのanchor／normal／tangent impulse／child／feature。
- continuous／kinematic ID、保留target、Sleep設定と全BodySleepState。
- collision設定自身のprofile、filter、disabled pair、Trigger pair、Collider Material。

Hull29／Compound Hull30とJointの既存資産codecを再利用する。headerはprofileと契約fingerprintを含み、末尾SHA256、count／最小stride／ID順序／canonical flags／余剰bytesを検査する。Load後の再保存も全bytes一致を要求する。snapshot上限は8 MiBで、処理中のController rates等がある保存は`WORLD_SCALE_SNAPSHOT_BUSY`で拒否する。

Sessionは`RIGSES31`／version31で、ScaleProfile、Joint／authoring／editable-controller／Material／Joint種類flagsを明示して保存する。既存ECS完全保存と`PHYSCL31`、lineage、root bindings、全FIFO、Joint世代を保持する。旧Session headerを入れ子にして新容量を隠さない。SessionのLoad／Restoreでも内外profile・flags・lineage・canonical完全状態を検査する。

ScaleProfile未指定のWorld／Sessionは従来のheader・bytes・fingerprintを使う。旧保存のBody上限を緩めず、旧snapshotにTest256のBody数やprofileを混入したものは受理しない。

## Controllerと制作profileの境界

Test256の対象は一般Rigid Worldと`MutableRigidSession`である。既存Capsule／Dynamic／Yaw／Joint／Integrated／Coupled Controllerと、それらのSession wrapperは旧64 Worldの範囲を維持する。Test256 Worldの接続は`CONTROLLER_WORLD_SCALE_UNSUPPORTED`で明示拒否する。64以下のBodyでもTest256を指定したWorldにはこの検査を適用する。

既存Game／Lab／SDKのController profileやActor rosterの上限を今回の一般World拡張から推定しない。Controller30のHull障害物・支持契約は[既存v30](physics-hull-controller-v30.md)を参照する。

## 派生した接触準備の再利用

`RigidDynamicsWorld.ContactPreparationStatistics`は`Requests`／`Reuses`／`Builds`を返す。保存されない観測値で、new／LoadしたWorldごとに集計する。contact geometryの派生memoは所有者内の最大1件であり、persistent impulse cacheや受理Stateの代わりにはしない。

再利用はMeshが0件で、Body配列の順序・長さと全raw状態が完全一致する場合だけ行う。keyはBody Definition・position・velocity・orientation・angular momentum、Static／kinematic属性、immutable Geometryの同一参照、candidateのyaw／angular rate、Coupled Controller contextを含む。Plane／Mesh一覧・filter・Joint接続とphysical exclusionsは同じWorld内でimmutableである。候補の接触準備が成功した後にだけmemoを交換する。

Meshはtransient CCD closure／rateによる出口の適格性を使うため、常に従来の完全準備を通す。Geometry参照が異なる場合は同じ頂点でも再計算する。Load／OwnedForkへmemoや統計を保存・コピーせず、Restore後も完全key一致を再確認する。

内部の結果配列は私有で、公的`Contacts`はcloneを返す。公的Body／Plane／Joint／warm配列等の隔離も維持する。外部配列の編集が次のcontact準備へ混入しない。失敗候補から生まれた派生memoが残っても、その後の完全key検査を省略しない。

## Island人数集計

Sleepのwake／finish処理は全BodySleepStateからIsland IDごとの人数を一度集計する。各BodyのIsland IDを書き換えるたびに旧IDの人数を減らし、新IDを増やす。これにより、分裂／合流を前から順に処理した後の人数を次のIslandが観測する既存順序を維持する。

Islandの最小ID、Join順、QuietTicks、しきい値、motor／kinematic wake、Mesh出口のSleep禁止、warm accumulatorの破棄条件を変更しない。最初の静的な人数表だけを最後まで使う実装とは区別する。

## 小型の計測入口

```powershell
dotnet <built-Samples.PhysicsController.dll> --benchmark-physics-scale `
  --count 64 --output <new-output-directory>
dotnet <built-Samples.PhysicsController.dll> --benchmark-physics-scale `
  --count 256 --output <another-new-output-directory>
```

countは2〜256、既定64。64以下は旧World、65以上はTest256を明示する。5 caseの各2 warm Tick＋8計測Tickを行い、setup／Cook／warm／Save／hash／disk IO／inspectionをStep時間とallocationの測定外へ置く。Stepは同期の単一threadで、allocationは`GC.GetAllocatedBytesForCurrentThread`の差でありlive heapではない。p95はnearest rankのため8件では最大値と同じで、長期tailの保証には使わない。

各Tickの完全Save SHA256、warm／final保存、平均／中央値／p95／最大Step時間、allocation、失敗stageを小さいJSONに残す。中間reportのpreparation countersはStep＋直後Saveを含む。最終fixtureはStep直後・Save前でcaptureしてStepのみとし、`preparationCounters` metadataで区別する。

`DOTNET_TieredCompilation=0`を使った対照は計測processだけの条件であり、engineや通常制作の既定設定へ追加しない。Mesh／Joint／Controller／GPU、長期実行、NativeAOT／他Targetの性能はこの5 caseから認証しない。

確認と条件を揃えた計測は、build済みSampleを次のhelperへ渡す。

```powershell
eng/verify-physics-scale.ps1 -ProgramPath <built-Samples.PhysicsController.dll> `
  -OutputDirectory artifacts/<new-checks>
eng/measure-physics-scale.ps1 -ProgramPath <built-Samples.PhysicsController.dll> `
  -OutputDirectory artifacts/<new-measurement> -Count 256 -DisableTiering
```

verifyは主要境界、別PIDの8Tick再開全bytes一致、影響する旧Hull ControllerのCPU確認だけを行う。measureのDisableTieringはその子processだけへ適用し、呼出し側の環境値は終了時に戻す。出力先はcheckout内の新しいdirectoryを要求する。
