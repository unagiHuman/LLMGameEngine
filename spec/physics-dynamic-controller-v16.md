# Dynamic Capsule Controller v16

2026-10-06。順次作業の工程4。初回実装の契約を検証前に固定する。検証結果と現在地は `plans/physics-next-progress.md` に追記する。旧PHYCTL09／MUTCTL15／SDK8の契約は維持する。

## 数値契約

`DynamicCapsuleControllerWorld` は単一のidentity直立kinematic Capsuleを水平な直線targetで動かす。入力は64Hz TickごとにXZ各成分±1/32m、Y=0、Jump=false。既存kinematic modeの無限応答質量を使い、有限質量のキャラクター応答を約束しない。

支持地形はexact UnitYの無限static Plane。ActorのYは一定。Mesh／primitiveの有限支持、air／step／carry／回転床は具体拒否する。static obstacleに対する既存の全ShapeCastでskinまでtargetを短縮する。dynamic primitiveはSphere／Box／Capsuleで、全dynamic Bodyを明示ContinuousBodiesへ含め、contact manifold CCDを必須にする。

RigidDynamicsWorldの積分を1回だけ実行する。normal／angular impulse、Coulomb摩擦、restitution、warm contact、Sleep wakeは同じsolverに所属する。支持確認用Queryはdynamicを一時的に除外するが、権威Worldのfilterを変更しない。

新DYNCTL16の内部Stepだけに `controllerccd-primitive-bandclosure-predictiveyaw-bernstein-path-v1` を適用する。現在のprimitive接触を既存4096raw帯で集め、dynamic endpointを通る連鎖を同じ接触行へ含める。追加rest行のrestitution基準は0。旧public Step／旧codecの実行ではこのpolicyを使わない。8 impact batch／32 contact／12 solver iterationと既存残差上限を維持する。

identity kin Capsuleとpure-yaw dynamic Boxの水平face接触には、回転により次の区間で閉じるgapを抑える有限raw normal targetを加える。既存restitution targetと分け、各Solve直前と最終全行残差で現在Stateから再計算する。これは数値的なcontact stabilizationであり、純粋なrestitutionや一般的な物理品質の保証ではない。Sphere等には加えない。補正後も実raw経路のBernstein支持面証明、または正の証明済みprefixと実接触応答を必須とし、全経路を証明できなければ拒否する。初期／終点だけの接触検査で進めず、外部から別Impulseやextra Tickを挿入しない。

候補の全検査・結果生成・完全Save成功後にだけ所有World／State／pendingを交換する。失敗時は全bytesを保持する。single-threadで、getter／Forkは独立所有。外部Load／Resume／Restoreは完全profile・geometry・canonical Saveを検査する。

```csharp
var controller = new DynamicCapsuleControllerWorld(world,
    new DynamicCapsuleControllerSettings(actorColliderId));
controller.SetInput(new CapsuleControllerInput(
    new PhysicsVector3(Fix64.Scale / 64, 0, 0), false));
DynamicCapsuleControllerStepResult result = controller.Step();
byte[] checkpoint = controller.Save();
```

## Session契約

`MutableDynamicControllerSession` は持続する唯一の物理権威として `MutableRigidSession` を所有する。ActorはUUIDと完全EntityHandleを固定し、Groundは定義と完全ownerを保存する。Body生成・削除FIFO64、非物理ECS構造／field、RNG、nested warm／Sleep／Trigger／CCD、nullable Inputを完全保存する。

数値Step→pose mirror→ECS Systems→完全Saveが成功してから原子交換する。Joint、Actor削除、地形編集、Body in-place編集、外部kinematic targetは初回拒否する。Body削除→再生成は別寿命として扱う。

Restoreはlineageとhost schema／systemsに加え、固定地形／Actor、および同UUID・同完全handleで存続するBodyの定義・geometry・mode・filter・static poseと保護disabled pairを比較する。同寿命のBodyと非物理Entityの相互変換は拒否する。異なるgenerationへの合法再生成、dynamic pose／velocity／warmのcheckpoint復元は許容する。Saveは現在Stateの所有保存であり、全編集履歴の権限証明とは扱わない。

新envelopeは数値 `DYNCTL16`／Session `MUTCTL16`。数値は完全PHYPAT13、Sessionは唯一の完全RIGSES14をnested保存する。旧codecの意味を変更しない。

## 受入範囲

Windows x64 CoreCLR／NativeAOT／CoreCLR repeatで数値10caseとSession8group、canonical State／event／final全bytes、数値両RuntimeとSession pending／mixed両Runtimeの計6別PID128Tickを比較する。Source／ProjectReference／import／tool／lock／private製品を実行前後で固定する。拒否・所有隔離・後段System失敗rollback・rehashしたsemantic candidateを別fixtureで検査する。

2026-10-06、`artifacts/dynamic-controller-v4/report.json` の限定受入がpassed。数値各153／Session各470、12 reportのruntime計1,923検査、別にorchestration917検査、715全bytes比較74,173,698bytes、6新別PID128Tickを確認した。詳細・失敗原本・旧回帰の追加状況は [進捗](../plans/physics-dynamic-controller-progress.md) に保存する。

Game／Lab／SDK／Consoleへの制作接続、回転床／一般Controller／Joint混在、長期性能／実時間64Hz、G5／他Target／ARM64／CIはこの初回受入へ含めない。
