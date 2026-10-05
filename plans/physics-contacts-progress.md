# 回転Boxの接触・角Impulseの進捗

2026-10-03、ユーザーの「回転Boxの衝突判定と接触時の角Impulseよろしく」に対応。`codex/deterministic-physics-plan`で、原W31〜33/W37の限定部分を実装した。[事前契約](../spec/physics-contacts-v0.md)、[分岐計画](deterministic-physics-plan.md)、[直前の自由回転](physics-rotation-progress.md)を参照。共有未commit変更を保持した通常開発の主要経路確認で、正式保存点/G5ではない。

Sphere–回転Box、Box–Boxの15軸SAT、Sphere/Box–Plane、最大4点manifold、回転有効質量とnormal角Impulse、接触Worldの完全Snapshotを**実装・Windows主要経路確認済み**。friction/warm cache/Joint/CCD/Sleepは後続。

## 実装

|実装|動作|
|---|---|
|[RigidCollision](../src/Engine.Physics/RigidCollision.cs)|Sphere/OBB/Plane、保守的回転AABB、15軸SAT、face clip・finite edge closest points、最大4点・整数feature順。q/-q・引数順に依存しない|
|[RigidContactSolver](../src/Engine.Physics/RigidContactSolver.cs)|共有world接触点、contact速度にomega cross r、有効質量にworld逆慣性、反対向きJとr cross J、非引力normal accumulator|
|[RigidContactWorld](../src/Engine.Physics/RigidContactWorld.cs)|最大64dynamic/static body・16plane、SAP、4substep/8velocity/16position、candidate成功後の全Tick commit、Impulse eventを独立配列で返す|
|[RigidContactSnapshot](../src/Engine.Physics/RigidContactSnapshot.cs)|版/契約/Tick/settings/全body/静的配置/plane/SHA256、strict Loadと固定topology Restore。旧free Saveはnestedで保持|
|[ContactSuite](../src/Engine.Physics.Probe/ContactSuite.cs)|独立Q128 SAT/hull/頂点、全探索pair oracle、解析impact/保存/失敗保持、全Save＋event raw記録|

SATの平行axisは**未丸め**crossが全zeroの場合だけ除外し、非zeroの微小axisをmax成分でrescaleする。Sphere中心がBox内部ではexitの反対向きnormalを返し、ImpulseでSphereを外へ押す。Face clipの座標補間は有理数を1回RNE、有限稜線のdot determinantだけbounded BigInteger exact rationalを使う。Simulationにfloat/trigは追加していない。

共有接触点を使うため、両bodyへのlinear impulseとspinの変化はorbital＋spinの全角momentumと整合する。有効質量のtranslation項にもdot(n,n)を含める。Worldはnormal反発だけで、摩擦はなく、position補正はCOMのみ。最大depth1/2mを超えるoverlapと残差超過・範囲/角速度超過は全Tick拒否する。

接触/λはsubstep scratchで次Tickへ保持しない。Contactsはbodyから再構築、Step eventsはWorldに保存しない観測。完全Saveは再開に必要な全persistent stateを含む（最大10,072bytes）。将来warm/persistent manifoldを加える場合はSnapshot版も拡張する。旧Gameplay Sphere Solver/SDK/Consoleへの暗黙置換は行っていない。

## 修正と独立レビュー

- 許容norm²誤差64rawのauthoring Planeから、返却normalの8raw予算を維持するため、照会内の一時normal/offsetを正規化した。保存定義と`n dot x=offset`の意味を保ち、非zero offsetも独立oracleで確認した。
- Restoreの固定topologyにstatic bodyのposition/qも含めた。同じshape/IDでも別配置のstatic Boxは拒否する。別Worldを作る場合はLoadを使う。
- 自由回転のsubstepを内部helperへ抽出し、旧全payload SHA256 `7c980fa0b27a89e6960fa75c9fda35f4823b2a8bff365178aec3d557160db11a`を両Runtimeで維持した。
- 幾何とsolver/worldを別系統で実装し、さらに読み取りレビューで法線/frame、inertia/単位、候補commit、Snapshot/失敗保持、独立oracleの式を確認した。既存予算を緩めていない。

SATのface/edge軸の原理は[Eberlyの一次資料](https://www.geometrictools.com/Documentation/MethodOfSeparatingAxes.pdf)§4、contact速度・angular impulseの原理は[Baraffの剛体ノート](https://www.cs.cmu.edu/~baraff/sigcourse/notesd2.pdf)を参照した。固定数値の丸め・tie・feature・反復数・保存と受入予算は本プロジェクトの独立契約である。

## Windowsの結果

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/contacts-20261003-v2
```

最終原本: [report](../artifacts/physics/contacts-20261003-v2/report.json)、[比較](../artifacts/physics/contacts-20261003-v2/comparisons.json)、[Source前](../artifacts/physics/contacts-20261003-v2/source-before.json)/[後](../artifacts/physics/contacts-20261003-v2/source-after.json)、[Build hash](../artifacts/physics/contacts-20261003-v2/build-files.json)、[床の観測](../artifacts/physics/contacts-20261003-v2/CoreCLR/contact-metrics.json)。NuGet auditを有効にしたlocked restore、依存lock変更なし。Build/objは新run内へ分離した。

|確認|結果|
|---|---|
|独立数値・幾何・物理・保存|CoreCLR/NativeAOT各14,131検査成功。CoreCLR別PID repeatも14,131成功|
|全payload|8,401行の全bytes一致。旧math6,261/旧Sphere Save515/free rotation Save609、geometry275、contact impact raw2/contact Save＋event739|
|payload SHA256|`12b434b1cbdc2622385adb4910599e9ab2f42418f7375847543a614d1f0d72fb`|
|幾何golden|回転face4点、8角形clip→4点削減、真正edge–edge1点と独立point/normal/depth、edge分離、Sphere–回転Box、内部Sphere、中心一致/tiny/near-parallel/contained Box、Plane authoring正規化|
|独立seed|256OBB pairの高精度SAT・unit・feature順/一意・body順、共有点±normal*depth/2の両hull境界を確認。16×32bodyのSAPを別全探索と一致|
|解析offcenter衝突|k=79/120、e1 J=240/79、e0 J=120/79、Box Lz変化が独立解析/丸め予算内。linear momentum、orbital＋spin angular momentum、elastic energyとinelastic275/158Jを別判定|
|接触による回転|傾いたBox–Planeが正しい向きへtipし、offcenter pairでLとqが変化。回転static Boxへの接触、static pose不変、separatingで非引力も確認|
|床の512Tick/8s|最大depth1,048,577raw≈0.244141mm（予算1/2048m≈0.488281mm）。独立8頂点でも貫通予算内。最大omega12raw≈2.8e−9rad/s、最大abs(vy)14raw≈3.3e−9m/s。全Saveからenergyも再構成できる|
|接触中の完全再開|body/静的Box/planeを含むcheckpointから各Runtime別PIDで128Tick suffixの全Save＋Impulse events、final binary一致。旧Sphere/free rotationの別PID再開も維持|
|拒否と隔離|先の接触でImpulseを適用した後の別body角速度超過、遅いintegrator失敗、static/unknown/duplicate入力、deep overlap、版/hash/contract/flags/count、nested unit/shape/Tick、別静的配置/設定を拒否し旧全Save保持|
|wrapper/Source|12commands/74script確認、実PID/Build hash保存。対象47files前後変更0。改変payload/再hash済み差分の比較器負対照も拒否|

最初の[v1](../artifacts/physics/contacts-20261003-v1/report.json)も両Runtime各13,354検査で成功した。製品Contact値だけに依存せず独立頂点/hullを確認する777検査（Plane式、nested snapshot拒否を含む）を追加し、v2を最終にした。Save/event payloadと製品実装はv1/v2で同じ。両runを保持し、成功するまで予算を緩めた測定ではない。

## API例

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
long s = Fix64.Scale;
var box = new FreeRigidBody(new(1, RigidShape.Box, 3 * s, new(s, s, s)),
    new(0, s, 0), default, PhysicsQuaternion.Identity, default);
var world = new RigidContactWorld([new(box)],
    [new(10, PhysicsVector3.UnitY, 0)], new(new(0, -8 * s, 0)));
ContactImpulseEvent[] impulses = world.Step();
RigidContact[] contacts = world.Contacts;
byte[] checkpoint = world.Save();
var restored = RigidContactWorld.Load(checkpoint);
```

Box寸法はhalf extents。qはlocal→world、normalはA→B（Planeはbody first）。staticは`new ContactBody(body, IsStatic: true)`でv/L=0。`RigidCollision.Between`で独立幾何照会、`RigidContactSolver.ResolveImpact`で積分/position補正なしの単一impactを検査できる。

## 次の作業・未確認

この接触段階の後、追加依頼でpersistent anchors、摩擦/warm、Joint、限定Sphere CCDを別契約へ追加した。現在の結果は[摩擦・Joint・CCD進捗](physics-dynamics-progress.md)を参照する。一般回転位置補正、極端な質量/寸法/速度の組み合わせ、geometry margin帯の精密化・性能/allocation最適化は後続。このv0のnormal-only/COM補正を汎用stackの完成としない。

このv0の実行ではJoint/CCD/Sleep、Capsule/Compound/Mesh、一般ECS World/SDK・Console統合、可視Physics Lab/GPU、ARM64/他OS、全旧回帰/fresh clone/CI/正式保存点/G5を確認していない。後続の確認範囲は上記の新しい進捗へ分けて記録する。harnessにはBigInteger oracle・全Save/event出力を含み、solver p95/zero allocationの達成を認証しない。
