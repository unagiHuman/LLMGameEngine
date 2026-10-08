# 有限yaw Box床の幾何carry v17

2026-10-06、順次作業の工程5。実行前に固定する初回契約。`YawBoxCarryWorld`／`YAWCTL17` はfixed COMの有限Box床に載る単一identity直立Capsuleの幾何carryを扱う。物理的な摩擦・慣性応答、dynamic Impulse、同時歩行、一般回転kinematic CCDは別工程。旧PHYKIN08／PHYCTL09／MUTCTL15／DYNCTL16の意味を変えない。

## 所有Worldと時計

床とActor、およびstatic Sphere／Box／Capsule障害物だけを所有する。Plane／Mesh／Compound、dynamic、Joint、kinematic target、CCD、Sleep・contact cache、collision／Trigger metadataを具体拒否する。Gravity／restitution／frictionは0。WarmStart値は保存・復元の固定設定として照合する。

権威Tickは外側WorldのTick。`QueryWorld` は独立所有のall-static Tick0 viewで、各姿勢で既存のexact Queryを使う。RigidDynamicsWorld.Stepを実行して回転を模倣しない。床COM、形状・定義・障害物姿勢・ID、作者指定のLocalAnchor、Skinは固定。

## 移動と支持

S=2^32。床qはcanonical pure yaw、one-round squared normの差は8raw以内。水平matrixのscaleをS±20rawで囲む。Actor XZは床COM＋q.Rotate(LocalAnchor)のforward計算、Yは床COM.Y＋床半高さ＋Capsule半segment＋radius＋Skin。入力Actor位置の不一致はsnapせず拒否する。LocalAnchor.Y=0。SkinはS/4096〜S/1024。

床の各水平half extentからabs(anchor)を引いた余白は `ceil((radius+Skin+1)*S/(S-20))+1` 以上。有限床内にCapsule全投影diskとclearanceが含まれることを証明する。currentではexact Overlapと下向きRayを独立実行し、床ID・UnitY normal・distance=Skinを照合する。

target durationは1〜4096Tick、carryはXZ各成分S/8以内、Y=0。source／target／StartedTick／durationから絶対elapsedを算出する。shortest hemisphereへ合わせた成分の一回rational RNE→既存TryNormalize→canonicalでinteriorを生成する。source==targetは全elapsedでsource rawをそのまま保持する。k=0／durationは作者指定endpoint rawをそのまま使い、以前のqへ繰り返し積算しない。target受理前に全整数sampleのcarry予算を確認する。

## 全回転経路のclearance

Actorの全水平orbitを、anchorの外向きlengthとmatrix guardから求めたfilled cylinderに含める。床自体の全orbitにも別のfilled cylinderを作る。各障害物の実raw Query geometryから作る外向きAABBと、Y区間／水平最短距離のexact整数比較で両cylinderのclearanceを証明する。接触を含む交差は拒否。初期／終点やchordのみの検査では進めない。

これは全orbitを囲む保守的な証明で、短いarcでもclearな配置を拒否し得る。拒否は正確な物理衝突／TOIの主張ではない。source==targetの定姿勢はcurrent exact Queryだけで検査する。Actorと支持床の相互除外は有限支持証明に限る。床だけが壁を掃く場合も拒否する。全enclosureは±1024m内へ限定し、Geometry.Boxの4m寸法上限をenclosureの保存形式へ流用しない。

## 保存と候補交換

pending target、active／terminal plan、outer Tick、current q／Actor位置／Carry、固定scene identity・settings、完全canonical QueryWorldをYAWCTL17に保存する。terminal planは次の成功Stepまで保持し、最後の非zero Carryをk−1→kの独立sampleで証明する。次のStepで新pendingを開始するか、planをclearしてCarry0にする。unfinished planの置換は拒否する。

外部Loadはprofile、norm、支持、全軌道、plan範囲／current pose／Carry、scene identity、完全canonical再Saveを検査する。Restoreはdigestだけでなく全Body定義・geometry・mode・fixed COM・obstacle pose・settingsを値で照合する。Stepは私有候補の全Load／Saveと結果配列の生成を終えてから交換する。失敗時はTick／pose／pending／plan／全保存bytesを保持する。getter／Fork／返却配列は独立所有。single-thread。

```csharp
long s = Fix64.Scale;
var floor = RigidShapeMassProperties.CreateBody(100, s,
    RigidGeometry.Box(new(2 * s, s / 8, 2 * s)), default, isStatic: true);
var actor = RigidShapeMassProperties.CreateBody(1, s,
    RigidGeometry.Capsule(s / 8, s / 4),
    new(s, s / 2 + s / 4096, 0), isStatic: true);
var queryScene = new RigidDynamicsWorld([actor, floor], settings: new(default, 0, 0, true));
var carry = new YawBoxCarryWorld(queryScene, new(1, 100, new(s, 0, 0)));
carry.SetTarget(new(new PhysicsQuaternion(0, 3037000500, 0, 3037000500), 128));
for (int i = 0; i < 128; i++) {
    YawBoxCarryStepResult frame = carry.Step();
    // frame.Tickとframe.Stateのraw poseを、ゲーム側からPresentationへ渡す。
}
byte[] checkpoint = carry.Save();
```

## 初回受入

Windows x64 CoreCLR／NativeAOT／CoreCLR repeatの9case group。BigIntegerによる独立quarter rotation／sampler／margin、両方向・sign crossing・near-unit定姿勢raw保持、絶対Tick・long schedule、有限支持境界、curve trap、床だけのwall／ceiling、保存・所有隔離・rehashしたsemantic拒否と全保持を検査する。pending／mid各128Tickを両Runtimeの4新別PIDで再開し、全State／QueryWorld Save／support result／event／final bytesを比較する。Source／依存／lock／tool／私有製品を実行窓で固定する。

2026-10-06、Windows x64限定受入がpassed。CoreCLR／NativeAOT／repeat各16,608検査、4新別PID128Tick、444全bytes比較17,184,514bytes。原本／helper修正／範囲は[専用進捗](../plans/physics-yaw-carry-progress.md)を参照する。歩行・Jump・dynamic押し返し・Jointとの同時運用、回転床の一般Rigid応答、ECS／Game／Lab／SDK／Console接続、長時間品質／安定64Hz、G5／ARM64／他Target／CIの認証をこの初回から推論しない。
