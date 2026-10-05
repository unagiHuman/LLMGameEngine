# 決定論的Physics：回転剛体の進捗

2026-10-03、ユーザーの「次よろしく」に対応。`codex/deterministic-physics-plan`のA1/W29b・W30の限定部分を実装した。[分岐計画](deterministic-physics-plan.md)、[試験前契約](../spec/physics-rotation-v0.md)、原104週計画W29〜30・長期計画§9を参照する。既存の共有未commit変更を保持し、今回のSourceはHEADだけでは表せない。

Quaternion/Matrix、Sphere/Boxの慣性、自由剛体の力・トルク・重心外Impulse、完全Snapshotを**実装・Windows主要経路確認済み**。接触Solverはまだtranslation-only Sphere基盤の別契約で、回転Worldには接続していない。原W29/W30全体やG5の正式受入ではない。

## 実装と境界

|実装|役割|
|---|---|
|[PhysicsQuaternion](../src/Engine.Physics/PhysicsQuaternion.cs)|XYZW/右手系/local→world、Hamilton積のone-round RNE、checked overflow、max成分rescale正規化、明示canonical sign、unit検証|
|[PhysicsMatrix3](../src/Engine.Physics/PhysicsMatrix3.cs)|row-major/column vector、one-round行列積とTransform、Transpose/Diagonal|
|[FreeRigidBodyWorld](../src/Engine.Physics/FreeRigidBodyWorld.cs)|最大64固定BodyId、Sphere/Box慣性、fixed4substep、world momentum所有、全candidate成功後Tick commit、版付き全binary Save/Load/Restore|
|[RotationSuite](../src/Engine.Physics.Probe/RotationSuite.cs)|BigInteger rational/Newton sqrtと独立Q128回転oracle、解析解、energy、拒否/隔離、全Tick保存|
|[verify-physics](../eng/verify-physics.ps1)|locked restore、独立obj/build、Windows CoreCLR/AOT/repeat/別PID suffix、source/build/hash/実PIDとfirst difference|

Boxの角速度は `R * (IbodyInv * (R^T * L))`、q更新はworld omegaの左積。姿勢更新後のomegaも再計算して範囲を検査する。トルク0でworld Lを保存しつつomegaが変化する異方性回転を扱う。Sphereは等方性を使う。Quaternionの積だけでは自動正規化せず、積分器が毎substepで正規化・canonical化する。

慣性計算のscalar丸め順も固定した。m5/r1 Sphereは厳密2に対してI=2S−2raw、inverse=S/2+1raw、Lz=4SでomegaZ=2S+4rawとなる。oracleは理想2へ丸め直さず、この独立有理数計算を使う。

各Tickの入力は同期で消費し、pending queueは存在しない。Worldはsingle-thread直列呼び出しで、外部threadによる並列Step/Save/Restoreは対応しない。SnapshotはBody定義・位置・速度・q・L・Tick・契約fingerprint・SHA256を保持。公開copyは独立所有、Loadはunit/canonicalを拒否、Restoreは固定topologyも照合してから交換する。

## 実行結果

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/rotation-20261003-v3
```

最終原本: [report](../artifacts/physics/rotation-20261003-v3/report.json)、[比較](../artifacts/physics/rotation-20261003-v3/comparisons.json)、[Source前](../artifacts/physics/rotation-20261003-v3/source-before.json)/[後](../artifacts/physics/rotation-20261003-v3/source-after.json)、[Build hash](../artifacts/physics/rotation-20261003-v3/build-files.json)、[精度観測](../artifacts/physics/rotation-20261003-v3/CoreCLR/rotation-metrics.json)。Windows x64、fixed Q32.32、single-thread。NuGet auditを有効にしたlocked restoreで依存lock変更なし。

|確認|最終結果|
|---|---|
|独立数値/回転/既存補足|CoreCLR/NativeAOT各9,739検査。CoreCLR別PID repeatも9,739成功、各Build warning/error0|
|payload全bytes|各7,385行: math6,261、旧Sphere Save515、回転Save609。全bytes一致、SHA256 `7c980fa0b27a89e6960fa75c9fda35f4823b2a8bff365178aec3d557160db11a`|
|回転中の完全再開|各Runtimeで別PID、2shape/非zero姿勢/L/force/torque/間欠重心外Impulseの128Tick suffixと最終binaryが未中断runに完全一致|
|既存の完全再開|各Runtime別PIDで旧Sphere床接触の128Tick suffixと最終binaryも一致|
|Sphere定速回転4s|独立Q128 normalized Eulerとの最大距離約25.54raw/予算8,192raw。norm²最大差2raw/予算8raw。energy drift0（world L/等方omega固定）|
|連続解析解|最大角距離近似4.0701e−5rad、事前method lag＋量子化余裕以内。normalized Eulerの方法誤差をraw一致と分離|
|world/local規約|X90度初期姿勢＋world Z角速度の32Tick raw oracle一致。初期q/-qから全Save一致。Identityだけの試験では積の左右を区別できないため追加|
|Box torque-free1s|world L bit一致、omega変化、最大energy相対drift406ppm=約0.0406%/事前予算2%|
|Force/torque/Impulse|定加速度解析・world torqueのL・重心外r cross J・COM impulseの角momentum不変を確認|
|拒否/独立所有|遅いbodyの範囲失敗、重複/未知ID/input bounds、角速度超過、破損/版/再hashされたunit/sign/order/shape/count・余剰/不足byte・別topology・Tick overflowを拒否、全旧Save保持|
|比較器/Source|旧hash改変と再hash済みpayload差の両負対照を拒否。対象41files前後変更0、10コマンド/51script確認成功|

最初の[rotation-v1](../artifacts/physics/rotation-20261003-v1/report.json)も成功（各9,655検査/7,335行）し保持した。その後、異なる初期姿勢でworld omegaの左右とq/-qの保存同値性を区別する64検査/32Saveを追加した[v2](../artifacts/physics/rotation-20261003-v2/report.json)も成功。独立レビューで挙がったHamilton正負tie、慣性の正確なmass1/16・寸法1/8/8境界、再hashされた契約fingerprint改変拒否の20検査を追加したv3を最終とする。製品実装や予算の変更で成功まで繰り返した測定ではない。前回A0失敗原本も保持している。

## 使い方

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
long s = Fix64.Scale;
var definition = new RigidBodyDefinition(1, RigidShape.Box, 3 * s, new(s, 2 * s, 3 * s));
var world = new FreeRigidBodyWorld([
    new(definition, default, default, PhysicsQuaternion.Identity, new(0, 0, s))
]);
world.Step([new(1, default, new(0, 0, s / 8))]); // world torque
PhysicsVector3 omega = world.AngularVelocity(1);
byte[] checkpoint = world.Save();
var restored = FreeRigidBodyWorld.Load(checkpoint);
```

Box寸法はhalf extents。長さ[m]、質量[kg]、角速度[rad/s]、torque[N m]、world COM-relative offset。許容寸法/質量/L/omega/inputの範囲は[仕様](../spec/physics-rotation-v0.md)を使う。複数の上限は同時に最大値をとれるとは限らない。

## 次の作業と未確認

この自由回転段階の後、追加依頼でA2/W31〜A4/W33とA8/W37の限定回転接触へ進んだ。新World向けAABB/Broadphase、Sphere–Plane/回転Box、Box SAT、回転有効質量・接触角Impulseの現在の結果は[接触進捗](physics-contacts-progress.md)を参照する。既存translation-only Sphere接触を一括置換せず、別契約のSnapshotと接続範囲を維持している。Quaternion角度関数・Jointは別の事前契約が必要。

Normalized Eulerは高角速度・長時間でmethod lag/energy driftが増える。今回の2%は指定Box1s fixtureだけで、全mass/shape/角速度・長期安定性の予算ではない。一般的なenergy改善は後続の積分器比較として残す。

この自由回転段階ではARM64/他OS、回転接触Solver/Joint/CCD/Sleep、一般ECS World Snapshot、SDK/Consoleへの回転World接続、可視Physics Lab、GPU、全旧回帰、fresh clone、hosted CI、正式保存点/G5を確認していない。後続の回転接触の確認範囲は上記の接触進捗へ分けて記録する。harness時間/allocationにはoracle・JSON・全Save・payloadを含み、Physics性能/zero allocationの認証に使わない。
