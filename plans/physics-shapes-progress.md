# Capsule / Compound / 小型ラグドールの進捗

後続の2026-10-04に[新形状CCD・Sleep/Island・可視Lab](physics-activity-lab-progress.md)を追加した。末尾の未実装項目は本v2確認時点の履歴で、新opt-in保存はPHYACT03、v2既存経路は保持する。

2026-10-03開始、2026-10-04検証。ユーザーの「次は？」へのCapsule/Compound・小型ragdollの提案に対する「じゃあそれをよろしく」に対応。ブランチ `codex/deterministic-physics-plan`。[事前契約](../spec/physics-shapes-v2.md)、[直前の摩擦・Joint・CCD](physics-dynamics-progress.md)、[分岐計画](deterministic-physics-plan.md)を参照。

## 実装範囲

|機能|実装と境界|
|---|---|
|Capsule|[RigidShapeCollision](../src/Engine.Physics/RigidShapeCollision.cs)。Y軸中心線＋半径。Sphere/Box/Plane/Capsuleと組み合わせ、有限線分・実OBBのface/edge/corner距離、内部脱出face、平行2点・zero segmentを処理|
|Compound|[RigidGeometry](../src/Engine.Physics/RigidShapeGeometry.cs)。Sphere/Box/Capsuleのprimitive子を最大8。owned子配列、stable uint ChildId、局所position/orientation・weight、COM原点・外接半径上限。再帰Compoundは拒否|
|慣性|[RigidShapeMassProperties](../src/Engine.Physics/RigidShapeMassProperties.cs)。Capsuleの円柱/半球積分、子回転とparallel axisのfull3×3 tensor、exact weight比、対称cofactor inverse。角速度/摩擦/Joint/角Impulse/姿勢補正へ接続|
|永続接触|[RigidDynamicsWorld](../src/Engine.Physics/RigidDynamicsWorld.cs)。body＋child＋featureの明示キー、摩擦円/anchors/蓄積Impulseと全cache。Joint接続root pairを子の展開前に除外。非隣接bodyは衝突|
|全保存|[RigidShapeSnapshot](../src/Engine.Physics/RigidShapeSnapshot.cs)。`PHYSHAP2` version2、全shape/child/weight/局所姿勢/State/Joint/cache/settings/Tick。最大1,126,605bytes。Loadでunit tensor再計算・canonical bytes一致、固定Topology Restore|
|位置拘束の結合|[RigidShapeJointProjection](../src/Engine.Physics/RigidShapeJointProjection.cs)。最大32Joint rowの連立補正と、接触responseのJoint nullspace投影。全bodyへ同時pose反映、v/L不変。上限/rank不足は固定順の既存補正へ戻す|
|試験|[CapsuleCollisionSuite](../src/Engine.Physics.Probe/CapsuleCollisionSuite.cs)・[ShapeDynamicsSuite](../src/Engine.Physics.Probe/ShapeDynamicsSuite.cs)。独立距離/慣性/Plane support、床2×256Tick、6body/5Joint ragdoll512Tickと128Tick再開、旧Physics互換性|

新形状も単一thread/固定1/64Tick・4substep/12velocity/16position、C#の固定小数点と整数有理演算を使う。`ContactBody.Geometry`がnullの旧Sphere/Boxは従来の数値とv0/v1 Saveを維持する。非nullで新形状authoringを接続し、接触イベントとcacheにChildA/ChildBを追加する。

root body質量1〜16kg、primitive半径/halfextent1/8〜4m、Capsule半中心線0〜4m。Compoundはweight1/8〜8、offset各軸±8m、各子offset長さ＋形状外接半径≤16m、weighted centroid各軸≤64rawだけ原点へsnap。重なった子は加算質量。同root内の子同士をSolverへ投入しない。全active contact/cache8192を超えれば原子拒否。

## 今回の検証

最終原本は[shapes-20261004-v20/report](../artifacts/physics/shapes-20261004-v20/report.json)、[比較](../artifacts/physics/shapes-20261004-v20/comparisons.json)、[Source前](../artifacts/physics/shapes-20261004-v20/source-before.json)/[後](../artifacts/physics/shapes-20261004-v20/source-after.json)、[Build hash](../artifacts/physics/shapes-20261004-v20/build-files.json)、[全payload](../artifacts/physics/shapes-20261004-v20/CoreCLR/payload.tsv)。NuGet audit有効・locked restore、依存lock更新なし。run内で独立Build/objを作成した。

|主要経路|結果|
|---|---|
|Windows x64両Runtime/repeat|CoreCLR/NativeAOT各41,715検査成功。CoreCLR別PID repeatも41,715成功。全13,501行をbytes一致|
|全payload SHA256|`acf681dfc64c1c59477e026bd287ae3c0f2e2dd2447df7ee9e314af994c54793`|
|形状/慣性|Capsule全pair、OBB実face/edge/corner/内部、parallel/zero segment、skin64/65raw、Compound最大256manifold・旧8m形状混在・子ID境界。Q128距離・有理mass/tensor/omega・Plane supportの独立oracleで予算内|
|床/位置補正|CapsuleとCompound各256Tick、全Save/自己Load・摩擦減速・独立supportの深さ確認。2点床補正の解析、1raw中心線のsingular fallback、Ball群全体の床移動解析、重複Jointのrank fallbackも成功|
|ragdoll512Tick/8s|6body/5Joint、2m高・gravity−8、floor/非隣接self接触。最大contact depth1,048,178raw（予算2,097,152）、最大Joint anchor7raw/axis85raw（各予算4,194,304）、独立floor最小gap−1,046,742raw。全Tick自己Load/公開範囲を確認|
|warm/形状識別|warm実適用11,413回、Impulse event11,550、Compound子event1,545、非隣接self event3,341。ID/authoring入力順・owned配列・全geometry保持を確認|
|全保存からの再開|Tick133の3,387byte全Snapshot（子の非zero cache/Joint状態あり）から128Tick。入力・全Save・全event・warm/cold件数・finalを同process/別PID/CoreCLR/NativeAOTで一致|
|拒否/保持|寸法・COM64/65・weight・ID・再帰・CCD設定、rehashed version/count/order/child/COM/cache/q overflow破損、違うTopology、入力/late失敗を拒否して全旧State保持。最終omega超過のworld/public solverとwarm A/B原子性も確認|
|旧Physics/実行Source|旧free/contact/v1 dynamicsの固定SHA維持、従来各domainの別PID128Tick suffix/final同値。64対象Source前後変更0、16commands/132script確認。比較器の2負対照も差分を検出|

新形状suffix SHA256は`6043ad4de5c21338fdf78ef693d9cfb45c149c1da24594e1eb87385313883f8e`、final binaryは`3096e77deb173c3885cd9e272f8964cb2bf74fa01334ee7fb384b53258c3efe3`。別の[低重力v19](../artifacts/physics/shapes-20261003-v19/report.json)も両Runtime/repeat各41,715/13,501行一致で成功したが、最終v20は以前失敗したgravity−8の条件へ戻して通過している。

**実装・Windows主要経路確認済み**。ARM64/他OS/GPU/全旧回帰/fresh clone/CI/G5/正式保存点は今回の認証範囲に含めない。Dense補正・全Tick Save/Load・独立oracle・記録を含むハーネス時間はsolver単体性能ではない。zero allocation/大規模/長期安定性の認証は後続。

## 開発中に検出した問題

すべて別runに保存し、失敗を成功結果で置き換えない。旧free/contact/dynamicsの固定SHAと新形状の独立距離・慣性検査は、ragdollを実行した各CoreCLR runで維持した。

- `shapes-20261003-v1/v2/v11/v17` はprobeのnullable・数値literal・不正なテストcacheの接線・Quaternion比較の不備で停止。ハーネスを修正し、受入予算を変更しなかった。
- `v3/v4` の3m/gravity−8候補ではwarm/fresh solve中に角速度上限へ達した。warmのA/B同時反映・無効cacheのcold化を追加し、公開solverの合成row完了時、world内部の12速度反復完了時へomega検査を整理。入力・公開戻り値・積分前・全保存の16rad/s上限は維持し、最終超過のTick保持を追加した。
- `v5〜v10` の2m/gravity−8候補では、COMだけの接触補正、Plane/selfの競合、warm/Jointの途中検査に問題が出た。full tensorの角pose補正・現在anchor追従・zero penetration targetとphase gateを追加した。
- `v13〜v16` の2m/gravity−8では接触深さ/Joint残差が固定16反復で収束せず、全順序反転・全projection・同pair2点blockでも解消しなかった。保存された失敗点は単一endpoint接触で、床→脚同士→hip→胴体→腕の拘束が互いを戻す構造だった。
- `v18` の別2m/gravity−2でもTick100で脚同士のdepth 2,151,290rawが予算2,097,152rawを超えた。条件変更だけでは解決しないため、小型Joint群の同時solveと接触のnullspace投影を追加した。固定16反復・残差・body上限は変更しない。

`v12` はpublic Joint合成後のBall角速度で停止し、`v13` からworldの12反復完了時の検査を追加した。初期失敗の3m条件は最終Sourceでは再検証しておらず、成功範囲を全height/velocity/massへ拡張しない。極端quaternionのloader Overflow診断も専用拒否へ統一し、再hashした負対照で確認した。

新position経路は32Joint rowまで。Hinge軸のdot≤0、LDL pivot≤64raw、逆行列残余>4096rawは補正前にfallbackし、接触の投影有効質量≤64rawは原子拒否する。大規模/強く冗長なJoint群への一般安定性はこの小型試験で認証しない。

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/<new-run>
```

## 使用例

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
long s = Fix64.Scale;
var capsule = RigidGeometry.Capsule(s / 4, s / 2);
var body = RigidShapeMassProperties.CreateBody(1, 2 * s, capsule,
    new PhysicsVector3(0, 2 * s, 0));
var world = new RigidDynamicsWorld([body],
    [new RigidPlane(100, PhysicsVector3.UnitY, 0)],
    new DynamicsSettings(new(0, -8 * s, 0), 0, s / 2, true));
DynamicsStepResult step = world.Step();
byte[] complete = world.Save();
RigidDynamicsWorld resumed = RigidDynamicsWorld.Load(complete);
```

## 残る工程

Capsule/Compound/回転BoxのCCD、Sleep/Island、Mesh Cooking/BVH、filter/kinematic、一般ECS/Gameplayとの完全State統合、可視Physics Lab、性能/大規模/長期fixtureは後続。今回のragdollはheadlessの小型試験で、アニメーション・歩行方策や可視エディタではない。新Geometryを含むworldでCCD設定は明示拒否する。従来Sphere-only CCDはGeometry=nullの従来worldで継続使用する。
