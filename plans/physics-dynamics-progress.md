# 摩擦・warm start・Joint・限定CCDの進捗

後続の2026-10-04に[Capsule・Compound・小型ラグドール](physics-shapes-progress.md)を追加した。新Geometryは独立v2 Snapshotを使い、Geometry=nullの本v1の数値・保存・CCDを維持する。末尾のCapsule/Compound未実装は本v1確認時点の履歴として読む。

2026-10-03、ユーザーの「摩擦・warm start・Joint・CCDをよろしく」に対応。ブランチ`codex/deterministic-physics-plan`。[事前契約](../spec/physics-dynamics-v1.md)、[直前の接触実装](physics-contacts-progress.md)、[分岐計画](deterministic-physics-plan.md)を参照。共有未commit編集を保持したWindows先行の通常開発で、正式保存点/G5を認証する工程ではない。

## 実装範囲

|機能|追加実装と境界|
|---|---|
|摩擦|[RigidFrictionSolver](../src/Engine.Physics/RigidFrictionSolver.cs)。接線2×2有効質量、合成蓄積ImpulseのCoulomb円、共有接触点のlinear/角Impulse。mu[0,2]共通1値|
|warm start|[RigidDynamicsWorld](../src/Engine.Physics/RigidDynamicsWorld.cs)。pair/feature/local anchors/normalとnormal・world tangent蓄積Impulse。最新幾何へ再結合し、離れた/不一致のcacheを削除|
|Joint|[RigidJointSolver](../src/Engine.Physics/RigidJointSolver.cs)。Ball Socket、Hinge、signed angleの整数CORDIC、limit/固定角、最大torque×substepで制限するspeed motor。診断と全蓄積Impulseを公開コピーで取得|
|限定CCD|[RigidSweep](../src/Engine.Physics/RigidSweep.cs)。Sphere→Plane/並進Sphere/静的OBB、実rounded-box face/edge/corner。Worldは同じTOIまで全bodyを進め、Impulse後に残時間を処理|
|完全保存|[RigidDynamicsSnapshot](../src/Engine.Physics/RigidDynamicsSnapshot.cs)。全body/static pose/plane/settings、Joint定義/state、CCD ID、全contact cacheをcanonical binary/SHAで保存。strict Loadと固定topology Restore|
|検証|[DynamicsSuite](../src/Engine.Physics.Probe/DynamicsSuite.cs)、[JointCcdSuite](../src/Engine.Physics.Probe/JointCcdSuite.cs)、[wrapper](../eng/verify-physics.ps1)。独立解析、床/斜面/stack/振り子/扉、全Saveとevent、別PID再開|

4substep/12velocity/16position、single-thread、symplectic kick後linear driftとnormalized Euler。既存`FreeRigidBodyWorld`/`RigidContactWorld`とschemaは保持する。新Worldの最大64body/16plane/64joint、normalとaccumulator512Ns、contact depth/残差やbody boundsは[仕様](../spec/physics-dynamics-v1.md)を使う。摩擦とJointはsimulationの固定小数点だけで計算する。CCDの指定SphereにJointがあるScene、dynamic Boxを含むCCD Sceneは明示拒否する。未指定bodyのcontinuous collisionを保証しない。

新Snapshotの最大長は1,010,245bytes。contact/Jointのscratchだけでなく次substep/Tickへ引き継ぐ全cacheを保存し、Loadでgeometry/order/円/normal/anchors/Joint limit・motor上限を再検査する。allocator/pending/RNG/SleepはこのWorldにない。候補body/cache/Joint state/返却eventの準備後だけcommitし、失敗では全Save bytesを保持する。

原理は[CattoのSequential Impulses](https://box2d.org/files/ErinCatto_SequentialImpulses_GDC2006.pdf)の蓄積Impulse/摩擦/warm startと[Baraffの剛体ノート](https://www.cs.cmu.edu/~baraff/sigcourse/notesd2.pdf)を参照。固定数値/幾何帯/順序/保存と対応範囲は本プロジェクトの契約である。

## 開発中の修正・原本

- 摩擦円のprojectionを、量子化したratioを大きいvectorへ掛ける方式から、各成分をInt128有理数で一度だけRNEする方式へ変更。normal512Ns/mu0.5+1raw/対角JTで64raw余裕を超える例を独立レビューで発見し回帰を追加した。
- CCDのsubstep最後で時間を使い切っても、同時刻の残るclosing bodyをID順ですべて解決する。二SphereがTick終端に同じPlaneへ達する回帰を追加した。
- Hingeのprincipal angleが±piを跨いだ時は、許容区間外から近いwrapped endpointを選ぶ（同距離はlower）。limit方向、position補正、warm/state validation、残差判定を同じ規則に揃えた。unwrapped予測で次substepの端点通過も制限し、上限pi/下限−piを穏やかに跨ぐ両方向256Tickの回帰を追加した。
- cacheに残らず離れるnormal/CCD impulseにも512Ns上限を適用。mass16/速度32/e1で1024Nsを要するケースは全Tickを拒否する。
- 4096raw接触帯はtrue-radiusの正確なhitを優先し、true hitがない近接/掠めへfallbackする。exact tangent/tiny displacementのTOI予算と、拡大Box角のfalse hit拒否を両立する。
- [初期v1](../artifacts/physics/dynamics-20261003-v1/report.json)は床/滑り/stack通過後、斜面の検証側が下りZ方向の符号を逆にしたため失敗。Plane法線のgravity射影と原本の全Save（最終Z約+17.39m）から確認して検証式を修正した。予算を緩めていない。
- 最初のlibrary precheckはCLI引数とAOT lock設定/監査接続で失敗。[setup記録](../artifacts/physics/dynamics-library-20261003-v1/precheck.json)を保持。PublishAot付きlocked restoreと許可されたNuGetアクセスで別library buildは警告/エラー0。製品物理検査の結果とは分離する。

## Windows主要経路の結果

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/dynamics-20261003-v2
```

最終原本: [report](../artifacts/physics/dynamics-20261003-v2/report.json)、[比較](../artifacts/physics/dynamics-20261003-v2/comparisons.json)、[Source前](../artifacts/physics/dynamics-20261003-v2/source-before.json)/[後](../artifacts/physics/dynamics-20261003-v2/source-after.json)、[Build hash](../artifacts/physics/dynamics-20261003-v2/build-files.json)、[床の観測](../artifacts/physics/dynamics-20261003-v2/CoreCLR/dynamics-metrics.json)、[全payload](../artifacts/physics/dynamics-20261003-v2/CoreCLR/payload.tsv)。NuGet audit有効のlocked restore、依存lock更新なし。新run内の独立Build/objを使った。

|主要確認|結果|
|---|---|
|Runtime/完全一致|Windows x64 CoreCLR/NativeAOT各32,389検査成功。別PID CoreCLR repeatも32,389成功。全12,174行のbytes一致|
|全payload SHA256|`6181cb56ff0dec17a5b04f7c5dad58ada63761be0faf7c3cff179333314d6c53`|
|解析摩擦|cube/cube kN=2/3、kT=5/3、JN=3/2、自由接線3/5と制限円の独立解析を1024raw以内。linear/orbital＋spin momentum、energy減少を別判定。大Impulseの丸め回帰も通過|
|床512Tick/8s|静止Contact値の最大depth7raw（独立頂点も1/2048m予算内）、最大speed1raw/omega4raw。warm実適用8,188回。mu0.5でcubeが減速・静止し、mu0では水平速度を保持。全Tick Save/cache円/自己Load確認|
|斜面/stack|tan勾配0.1/mu0.5は256Tick drift<=1/64m、勾配1は滑り。2段cube256Tickはdepth1/2048m、全cache/自己Load/範囲内を確認|
|Joint解析/安定性|Ball Socketのcoupled J=(5520,900,0)/3409を独立有理数で判定。振り子256Tick最大anchor21raw、両方向扉256Tick最大anchor237raw/axis2raw。anchor/axis各1/1024予算内、limit±0.5radへ到達|
|limit/motor/warm|torque*h上限、反転、両符号固定角、±pi境界両方向256Tick、closest endpoint/tie/full range/狭い禁止arcの飛び越しを検査。非zero signed stateの保存とwarm再利用、誤符号拒否も確認|
|CCD幾何|Sphere/相対Sphere/Plane/回転OBB face・edge・corner、exact tangent、tiny 1raw/2raw、帯100/4096と帯外4097、拡大Box角のfalse hit拒否を独立解析|
|CCD World|半substep/終端衝突の反発と残時間、両Sphereの同時drift、2TOI、body/target ID tie、Tick終端の二Sphere反射、static Box実接触を確認。unsupported authoringと8impact超過は拒否|
|完全再開|slidingのnonzero JT/normalとJoint motor/linear stateを持つcheckpointから128Tick suffixの全Save/event/warm件数とfinalを同process/別PID・両Runtimeで一致|
|拒否/完全保持|再hashされたcache pair/order/count/normal/anchors/円、Joint motor、nested長/余剰byte/flag、static位置/q・Joint/CCD/settings topology、warm適用後のlate drift、1024Ns要求と多TOIを拒否し旧全Save保持。離れた接触のcache削除/公開コピー隔離も確認|
|旧v0/Source|旧free payload SHAと旧contact全8,401行SHAを維持。Sphere/free/contactの別PID128Tickも保持。55対象Source前後変更0、14commands/101script確認、比較器の2負対照は差分を検出|

新dynamicsの128Tick suffix SHA256は`2644bdb240465e8b7715e04eb70523f06f80f66ad266766d3a9353e022c5ac4b`、final binaryは`08faed344010ca2fba4dc8a9cfdf81a35d3ec481c94003cdd9c375a0c2888493`。実PID/Build hashも原本へ保存した。CoreCLR Build警告/エラー0、NativeAOT publish/実行成功。これを**実装・Windows主要経路確認済み**とし、各週全体やG5/正式保存点の完成とは区別する。

## API例

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
long s = Fix64.Scale;
var cube = new FreeRigidBody(new(1, RigidShape.Box, 3*s, new(s/2,s/2,s/2)),
    new(0,s/2,0), new(s,0,0), PhysicsQuaternion.Identity, default);
var world = new RigidDynamicsWorld([new(cube)],
    [new(10,PhysicsVector3.UnitY,0)], new(new(0,-8*s,0),0,s/2,true));
DynamicsStepResult step = world.Step();
PersistentContact[] cache = world.ContactCache;
byte[] checkpoint = world.Save();
var restored = RigidDynamicsWorld.Load(checkpoint);
```

Jointはconstructorの`joints:`へ`JointDefinition`を渡し、`JointDiagnostics`からanchor/axis/angle、`JointStates`からmotor/limit impulseを取得する。接続pairのbody間衝突は無効。CCDは別のSphere Sceneで`continuousBodies: [bodyId]`を指定する。`RigidSweep`で単独照会もできる。

## 次の作業と未確認

Capsule/Compound/Mesh、Box/Capsule CCD、sleep/island、生成削除、一般ECS/SDK・Console接続、可視Physics Labは後続。指定fixture外の大規模stack/極端なmass・寸法・速度域と長期安定性、性能/zero allocation、ARM64/他OS、GPU、全旧回帰/fresh clone/CI/正式保存点/G5は今回認証しない。
