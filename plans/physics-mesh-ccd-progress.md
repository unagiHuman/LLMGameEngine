# 静的Mesh CCDとCapsule境界配置

2026-10-04、ユーザー「Mesh CCDとCapsuleの一部境界配置に対応して」に対応。`codex/deterministic-physics-plan`の共有編集を保持し、A6/W35・A11/W43を中心に接触・Joint・Sleep・保存・可視Labへ接続した。[事前契約](../spec/physics-mesh-ccd-v6.md)、[直前のMesh実装](physics-static-mesh-progress.md)、[分岐計画](deterministic-physics-plan.md)を参照する。

## 実装とAPI

`RigidShapeSweep.AgainstMesh` / `AgainstMeshCandidates`で、静的有限Triangle Meshに対するSphere・Box・Capsule・flat Compoundの並進/回転sweepを追加した。Geometryなしの旧Sphere/Boxも受理する。COM経路と全姿勢の半径boundを使ってBVHを検索し、始点・終点のAABBの間に出る回転先端も候補に含める。Triangleの有限face/edge/vertexまで距離を検査し、穴を無限Planeとして埋めない。

`RigidDynamicsWorld(..., meshes: ..., continuousBodies: ...)`へ接続し、dynamic Joint closureとimpact target wakeを維持した。Capsuleが複数Triangleに同時に触れる場合は、最大32 normalを検査した後でJoint projection後の独立basisを固定順に選ぶ。解いた後には元の全normal行でrestitution不等式を検査する。例えば水平Capsuleの3支持点はrank2として扱う。32row、固定12 velocity反復、512Ns/8impact batch、全dynamic位置補正の1/4096m/substep予算を拡大していない。

Capsuleのcoplanar patch外周では、有限segment/triangle prismのfaceと外周edge facetを列挙する。全patchに対するsupportと、実際に丸めた退出translationをexact整数で証明する。convex外周をまたぐ配置と証明可能な一部concave配置を受理する。TwoSidedは反対側の短い退出も選択でき、FrontOnlyはwindingの制約を守る。埋もれたfacetや穴の局所nearestを無条件に退出方向へ使わず、未証明配置は`MESH_CAPSULE_PATCH_SUPPORT`で全Stateを保持して拒否する。

```csharp
long s = Fix64.Scale;
// meshはRigidStaticMesh.Cookで構築した有限Mesh。IDはbody/planeと共有。
var body = RigidShapeMassProperties.CreateBody(1, 2*s,
    RigidGeometry.Sphere(s/8), new(0, s/4, 0), new(0, -32*s, 0));
var world = new RigidDynamicsWorld([body],
    settings: new(default, s/2, 0, true), continuousBodies: [1],
    meshes: [new RigidStaticMeshCollider(100, mesh, default)]);
var sweep = RigidShapeSweep.AgainstMesh(body, world.Meshes[0], s/256);
var step = world.Step();
var resumed = RigidDynamicsWorld.Load(world.Save());
```

## 数値・保存の境界

返すTOIは4096rawのProximityBand候補で、厳密physical first-touchではない。GJK64/advancement64/bisection32、guard1024rawを保持する。curveは固定support方向の射影速度と全残時間の回転変化boundも使う。全方向速度では収束しにくい接線近くでも、距離下界の1024raw marginを保持して進める。非回転supportの固定分離平面で全残経路が離れる場合だけ除外する。

CCDの内部継ぎ目では丸め前の有理differenceを検査し、横向きghost normalを除外する。`RigidMeshCollision.AgainstMesh(..., continuousSeams: true)`で同じ規則を利用できる。既定の離散経路とMeshなしの演算は保持する。片面Meshを背面から出る曲面では、非回転support・純winding外向き並進・非closing normalを証明できるCCD/Joint closureだけ位置排出を省く。Boxや非CCD bodyへは適用しない。

Mesh CCDの位置targetは2048raw、activationは0。Sleepは速度ゼロ後にもMesh接触がこのtarget以内であることを要求し、quiet counterの保存検査にも同じ条件を適用する。外向き速度を失うと深い接触が復活するbodyは眠らせない。改変した合法SHAのSleep保存も`ACTIVITY_MESH_STOP`で拒否する。

新Mesh worldは`PHYMESH6`/version6、最大3MiBでCooked assets・全body/geometry/cache/Joint/CCD IDs/Sleepを所有保存する。Cook形式は変更しない。旧`PHYMESH5`は歴史的fingerprint・canonical・CCDなしを検査して読み、再Saveは6へ移行する。旧5と再Saveのbytes一致は約束しない。Meshなしの旧Snapshotと固定SHAは保持する。

## 検証原本と起動

主要検証は専用の新出力へ保存する。

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/<new>
pwsh -NoProfile -File eng/verify-physics-lab.ps1 -OutputDirectory artifacts/physics-lab/<new> -Gpu
pwsh -NoProfile -File eng/engine.ps1 physics lab --output artifacts/physics-lab/<new> --scenario MeshCcd
```

7番目の`MeshCcd` Labは有限Mesh壁とBall Socketでつながる2本のCapsule。通常のScenario切替、Step、入力pendingを含むSave/Load/Replayを使う。実Vulkan readbackをWin32へ表示する既存経路で、GPU結果をSimulationへ戻さない。

### Windows物理の結果

原本は[物理report](../artifacts/physics/mesh-ccd-20261004-v1/report.json)。Source `299815c`をHEADとする未commit作業ツリーの検証で、Source-before/after、実Build hash、PID、コマンド、logを保存した。

|確認|結果|
|---|---|
|CoreCLR / NativeAOT / CoreCLR別PID repeat|各47,247検査、全15,075行/20,488,401bytes一致。SHA256 `527b81b528dad58d23cff08b014e5a04caa9d871713f8cbc045f0ece28d9175b`|
|完全再開|9領域×両Runtimeで別PIDの128Tick suffix全Save/eventとfinal binary一致。新Mesh CCDはMotor・warm cache・Sleep counter非zeroから再開し、途中wake入力も一致|
|独立幾何/物理|有限face/edge/vertex/穴、全primitiveと旧Sphere/Boxの反発、水平Capsuleの3点/rank2、両triangulationの摩擦なし継ぎ目、tiny Sphere/h0Capsule、Joint連結2体、回転Box/Capsule/Compoundとendpoint AABBを外れる有限壁を確認|
|境界と失敗保持|両面/片面・author順/diagonal/ID/windingのCapsule外周、独立Q128有限距離・実rounded退出、深い退出中Sleep禁止と退出後Sleep、3層再hashした深いSleep保存拒否、late bounds/1024Ns超過/破損hash/異なるMesh配置で旧全State保持|
|旧5移行|v5実runのTick4・warm/Sleep/Joint保存1821bytesをstrict読取→6へ保存、128Tick完全再開一致。歴史的fingerprint改変を再hashしても拒否|
|Meshなしの旧値|14,162行prefix SHA `328572ec71b5a1739dd276c9fe12a765b13d9052a43b3a628f1d1ff4adf306a3`を保持。free/contact/dynamicsの旧固定SHAも維持|
|Source / 比較器|86Source実行中変更0、24commands/296script確認。40比較のうち通常38成功、意図的な2負対照は拒否して先頭差分を検出|

物理は「限定機能を実装・Windows主要経路確認済み」。Harness allocation/timingはSolver性能やG5受入ではない。

### Windows可視Labの結果

最終原本は[Lab-v2 report](../artifacts/physics-lab/mesh-ccd-20261004-v2/report.json)。カメラ修正後の7シーンをCoreCLR/NativeAOTで実行した。

|確認|結果|
|---|---|
|Session / 入力 / GPU|両Runtime各301検査。pendingを含むSave/Load/Replay、Mesh壁へのCCDとJointの反発を確認。実Win32の351操作を全適用、330Step/352Frame/363Paint|
|全raw状態|各247行/651,039bytes、SHA `948244df668d8217ea86ca86a160b508b2e227b752cd695c05b710ebdd08d127`で一致|
|実画面|[CoreCLRの衝突時画面](../artifacts/physics-lab/mesh-ccd-20261004-v2/CoreCLR/mesh-ccd-contact-window.png)、[NativeAOT](../artifacts/physics-lab/mesh-ccd-20261004-v2/NativeAOT/mesh-ccd-contact-window.png)。両PNG SHA `54a183bfb8d5f3a12b49a06048edc8e81f2a086599f788f450a0e66bc6cdd814`で一致。両Capsuleと有限壁を実画像で確認|
|通常終了とSource|各Renderer Created225/Destroyed225/live0/allocation0、submitted/completed371、poisoned=false。126Source実行中変更0|

NVIDIA GeForce RTX 4070 Laptop GPUの実Vulkan Color readback→Win32/GDI表示。物理Present、安定frame rate、性能受入、他GPU/Targetではない。Labのカメラ変更はPresentationだけで、上記CPU物理検証の86Sourceに変更はない。

## 修正と失敗run

`artifacts/physics/mesh-ccd-preflight-v1`〜`v9`を保持した。初期のTwoSided外周goldenは、反対側への退出が短い配置にFrontOnly用の期待値を使っていた。独立segment/triangle解析から面設定別の期待値を修正し、512rawの幾何予算を保持した。FrontOnly背面通過時の誤った位置排出、微小Sphereの継ぎ目から離れる探索上限、回転先端の射影速度、Sleepの速度ゼロ化と改変保存検査を修正した。

late bounds検査の期待診断を、実際にShape bodyを検査する既存`DynamicsMath.Bound`の`DYNAMICS_BOUNDS`へ直した。旧free rigid用の`RIGID_BOUNDS`を誤って期待していたもので、位置・Impulse・反復・失敗保持の予算は変更していない。最初のCoreCLR apphost起動は端末のsystem .NET8へ向かい起動できず、bundled .NET10でDLLを起動した。locked restoreの初回sandbox内NuGet audit失敗とnetwork成功logも保存した。

Labの`mesh-ccd-20261004-v1`は両Runtime各301検査・実GPU操作・raw一致を通ったが、共通Rendering Source2fileが並行更新されたためwrapperは失敗として保存し、単一Sourceの成功とは扱わない。実画面で壁がCapsuleを隠していたため、MeshCcdだけカメラを衝突側へ移した。別出力のv2で両Runtime・Source変更0を再確認した。

## 残る範囲

dynamic/回転Mesh、一般凹patchの全Capsule配置、未証明の回転非closing近接、World Query/filter/trigger/kinematic、一般ECS/SDK/Console Physics統合、大規模・長期性能、ARM64/他OS/Target、G5、全旧エンジン回帰、fresh clone/CI/正式保存点は今回の認証範囲ではない。world共通drift分割による別moving Islandのraw独立性も約束しない。
