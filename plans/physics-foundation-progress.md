# 複数Sphereの決定論的Physics基盤 — 進捗

更新日: 2026-10-03。ユーザーの「1〜8まで出来るところまで」に伴う独立したPhysics実装。描画と並行して、原P4の依存を限定範囲で進めた。

## 現在使える機能

|機能|実装と確認した範囲|
|---|---|
|World|最大64動的Sphere＋64静的AABB＋任意floor。固定BodyId、入力順に依存しない正規順序|
|数値・積分|既存Q32.32/Int128/nearest ties-to-even/整数sqrt。translation-onlyの半解析的定加速度積分|
|Broadphase|sweep-and-prune、3軸AABB、静的同士除外、BodyId順の一意pair。24seed fixtureを独立全探索と照合|
|接触|Sphere–Sphere／Sphere–AABB／floor。完全同心SphereとBox内部の同順位規則|
|Solver|固定4 substep、8 velocity iteration、最大16 position iteration。反発、逆質量、蓄積Impulse、translational摩擦、Warm Start、位置補正|
|完全Snapshot|版付きlittle-endian binary、設定・Tick・全物体・最後のsubstepの接触と蓄積Impulse、SHA-256。公開コピー隔離、参照・順序・範囲・正規encode検証|
|取引|Tick入力の一括検証、候補処理後commit。不正入力・範囲超過・壊れたSaveは旧Worldを保持|
|読取Query|Sphere overlap、Sphere／AABB／floorのRaycast。距離・BodyId順、inside・同距離・almost-parallel規則|

公開APIは[DeterministicPhysicsWorld](../src/Engine.Gameplay/DeterministicPhysicsWorld.cs)と[Contracts](../src/Engine.Gameplay/DeterministicPhysicsContracts.cs)。Save/Load/Restoreは[Snapshot](../src/Engine.Gameplay/DeterministicPhysicsSnapshot.cs)、Queryは[Queries](../src/Engine.Gameplay/DeterministicPhysicsQueries.cs)。既存Gravity Gateの`SpherePhysics`、Game State、Console wire、Saveは変更していない。

```csharp
using Engine.Gameplay;
using Engine.Core.Numerics.Prototypes;

long one = Fix64.Scale;
var world = new DeterministicPhysicsWorld(
    [new PhysicsSphere(1, new RawVector(0, 4 * one, 0), default,
        RadiusRaw: one / 2, MassRaw: one)],
    [], new PhysicsFoundationSettings(new RawVector(0, -8 * one, 0)));
world.Step(); // dt=1/64、内部4 substep。GPU/時計を参照しない。
byte[] checkpoint = world.Save();
var restored = DeterministicPhysicsWorld.Load(checkpoint);
restored.Step([new PhysicsImpulse(1, new RawVector(one, 0, 0))]);
PhysicsRayHit? hit = restored.Raycast(new RawVector(0, 10 * one, 0),
    new RawVector(0, -one, 0), 20 * one);
```

Worldは作成Threadが単独所有する。Bodies/Boxes/Contacts/Saveは所有コピー。`Contacts`は最後のsubstepで解いた接触準備時のgeometryと最終Impulseで、現在位置の再検出は`DetectContacts()`。`Restore`は全World定義とStateを検証後に置換する。Step中の物体追加・削除・ID再利用・未処理queueはない。

## 主要経路の結果

事前範囲と数値・貫通基準は[仕様](../spec/deterministic-physics-foundation-v1.md)。最終確認は[main-v2](../artifacts/physics-foundation/main-v2/report.json)。

|確認|CoreCLR|NativeAOT|
|---|---:|---:|
|CPU検査|265成功|265成功|
|正規SnapshotのTick trace|1,344 Tick|1,344 Tick、CoreCLRと全hash一致|
|別processの完全再開|128 Tick一致|CoreCLRのcheckpointから128 Tick一致|
|3sphere積み最大残貫通|52,175 raw|52,175 raw|
|floor静止最大残貫通|2 raw|2 raw|
|64sphere floor／64 Tick累積allocation|29,968,896 bytes|30,558,488 bytes|
|同64 Tickのwall time|126.5948 ms|129.0767 ms|

貫通の事前予算は1/4096＝1,048,576 raw。定速・自由落下はdyadic解析解とraw一致。等質量の弾性速度交換・運動量／エネルギー、16:1質量衝突、非弾性停止、Box反発、摩擦の停止と移動距離を独立の既知値で確認した。再現性試験だけで物理的妥当性を合格としていない。

3sphere積み256 Tickと途中128 Tickのcheckpointは、中断なし、復元後の全Tick、並べ替えた入力定義、別process、CoreCLR／NativeAOTで完全Saveを照合した。壊れたhash／schema／参照／非正規順序、入力ID／順序／量／世界境界の拒否前後に旧Save保持を確認した。

前の[main-v1](../artifacts/physics-foundation/main-v1/report.json)では、position反復を常に16回行い、64sphere/64 TickのallocationはCore 109,648,384、Native 113,076,504 bytesだった。移動0の残反復を決定的に省く変更で約72.7〜73.0%減り、全1,344 Tickの前後raw traceは各Runtimeで一致した。[変更前後の比較](../artifacts/physics-foundation/main-v2/improvement-comparison.json)。時間は短い限定fixtureの観測で、汎用Solverの性能認証ではない。現在も毎Tickの候補配列・接触・完全Saveにallocationがあり、一般World最適化は残る。

```powershell
pwsh -NoProfile -File .\eng\verify-physics-foundation.ps1 `
  -OutputDirectory artifacts/physics-foundation/run-<new-name>
```

新規probeのlockを作成した後はlocked restore。初回restoreのNuGet脆弱性endpoint取得がsandbox内で失敗したため、今回のscriptでは`NuGetAudit=false`で固定cached packageを使う。Package版・hashはlockを維持し、脆弱性照合は未確認としてreportに残す。GPUは使っていない。

## 残る依存・完成判断

これは原W29〜32、W37〜39、W43〜46の一部を進める独立foundationであり、汎用Physics Alpha／G5の正式受入ではない。回転・角速度・慣性・torque、動的Box/Capsule/Compound/Mesh、一般Manifold・filter、Joint/Limit/Motor、Island/Sleep、Sweep/CCD、game/Consoleの完全統合、ARM64・他OS、長時間・全旧回帰・fresh clone・hosted CI・製品性能認証は残る。

Sphereの摩擦はtranslation-onlyで角運動量を計算しない。薄障害の高速度貫通を保証せず、未解消貫通は決まった診断でTickを拒否する。指定boundsはすべての配置・質量比・速度の安定性保証ではない。

次の大きな依存は、一般の固定vector/quaternionと角運動の契約、回転Box／Capsule／Manifoldを経由したJoint・Query/CCD、Scene commandと一般World Snapshotの統合。描画floatをSimulationへ逆流させず、妥当性・raw再現性・性能を別々に確認する。
