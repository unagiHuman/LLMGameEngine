# 物理Solver・Island Jobs v1

2026-10-08「物理Solver／Island自体の並列化」。長期計画8章とW46の逐次基準・worker数非依存に従う、テスト制作向けの明示実行経路。[実測と残務](../plans/physics-island-jobs-progress.md)。

## 公開C#

```csharp
using Engine.Core.Jobs;

using var jobs = new JobScheduler(workerCount: 4);
var result = world.StepJobs(jobs); // RigidDynamicsWorld
var stats = world.LastSolverJobStatistics;

// 可変Bodyの所有Sessionでは、物理→Pose mirror→ECSを同じpoolで実行する。
var sessionResult = session.StepJobs(jobs, systems: invocations); // MutableRigidSession
var sessionStats = session.LastSolverJobStatistics;
```

`RigidDynamicsWorld.StepJobs(scheduler, wrenches, impulses)`は呼出側が所有する再利用poolを受ける。既存`Step`も維持する。worker／Graph／診断値は保存Stateに含めず、保存schema・数値範囲・反復予算を変えない。poolはWorldの外で所有し、利用が終わったらDisposeする。World／Sessionへの同時Step／Saveは対応しない。

## 並列化する範囲

通常の速度Solverは、各Substepの接触とJointからDynamic endpointの連結成分を作り、二つ以上の独立成分をJobへ分ける。同じStatic／Kinematic支持を共有しても成分を連結しない。各成分内の接触・Joint順、全Worldの形状／memo条件、12反復とnearest-evenの演算を維持する。

通常の位置Solverは、Sleep activity・Joint・Mesh・CCD位置guardがない場合の接触を並列化する。各位置反復の開始時に現在接触を準備して成分を作り直す。補正で生じた接触は次の反復へ反映し、既存の固定接触列による逐次補正と同じ境界を維持する。Box／Capsule／HullなどのGeometryと旧primitive双方を扱う。

workerは私有Body／Joint候補と成分内の接触配列を使う。全Job完了後、最小Body ID順で各成分が所有するDynamic Body・Joint state・接触Impulseだけをmergeする。共有の接触準備cache／位置witnessはworkerから変更しない。warm start、外力、CCD drift、Sleep／wake、最終検査とイベント生成はcoordinator側に残し、イベントの全体順を維持する。

安定化専用速度Solver、Joint Controller専用速度Solver、Sleep／Joint／Mesh／CCD guard付きの通常位置Solverは既存の逐次経路を使う。一つ以下のactive成分も逐次経路を使う。下記の明示Coupled modeには、位置補正の所有をcoordinatorへ残したまま接触準備だけを並列化する限定経路がある。全Solverを一律に並列実行する契約ではない。

## Coupled接触準備の限定Jobs

2026-10-08の追加。既存`WithCoupledJointPosition64()`で選択したWorldを`StepJobs`から実行するとき、補正が必要な接触batchが16件以上、poolが2 worker以上、同Stepのworkspaceと有効なCoupled factor・batch bufferがある場合だけ、接触応答と行列係数の準備を並列化する。小さいbatch、通常`Step`、workspace／bufferなしは元の逐次準備を使う。単一Islandでもこの準備は対象になるが、Sleep activityの位置経路や通常Joint／Mesh／CCD位置Solverを一般に並列化する契約には拡張しない。[実装・確認・費用と残務](../plans/physics-coupled-contact-jobs-progress.md)。

worker数によらない固定4つの連続範囲を使い、各範囲が私有RHS／forward／backward／solution／cancel／積和scratchを持つ。factorの数値配列は読み取りだけとし、元の行内演算順、nearest-even、全metric残差・Joint nullspaceの検査を維持する。scratchは同Stepのbatch layoutにlazy保持し、Joint行数が変われば交換する。workspace leaseは全Jobの完了までcoordinatorが保持し、workerからBody、共有factor scratch、世代、cache、保存Stateを変更しない。

全接触応答の完了を依存joinで待ち、接触準備に失敗した場合は行列準備を実行しない。成功時だけ行列の全方向係数を行ごとに準備する。各範囲の最初の例外を保持し、全Jobをdrainしてから、接触indexを先、次に元の行列row／column順として最小失敗indexの元の例外を再throwする。例外参照は成功・失敗ともに回収する。後続のcanonical PGS、certify、Motion合成、Apply、非線形検査、全反復復元と既存fallbackは逐次のまま。公開API・保存schema・fingerprint・反復予算は変更しない。

## 診断と失敗保持

`RigidSolverJobStatistics`は直近に成功したWorldの`StepJobs`の派生観測で、保存や物理authorityには含めない。Worldの通常`Step`はこの値を更新しない。Load直後はdefault、Sessionでは受理した私有Worldの観測を返す。

|値|意味|
|---|---|
|`WorkerCount`|渡したpoolのworker数|
|`VelocityIslandJobs`／`PositionIslandJobs`|今回のTickで実行完了した成分Job数。VelocityはSubstepごと、Positionは反復ごとに加算。Island内部のCoupled接触準備Job数は含めない|
|`MaxIslandCount`|分割を評価したphaseの最大active制約成分数。制約のない自由Bodyを含めない|
|`SerialVelocityPhases`／`SerialPositionIterations`|逐次経路、または完全一致memoで処理した回数。Coupled接触準備Jobsを使った位置反復でも、位置補正の所有とPGS／Applyは逐次のため後者へ数える|
|`FallbackReasons`|今回使った逐次経路の理由のFlags|

理由は`SingleActiveIsland`、`StabilizedVelocity`、`JointControllerVelocity`、`ActivityPosition`、`JointPosition`、`MeshPosition`、`CcdPosition`、`UnownedConstraint`、`ExactPositionMemo`。最後の値は入力・出力が完全に同じ位置反復の再利用であり、近似収束や精度低下を意味しない。

`JointPosition`や`SerialPositionIterations`は位置補正をcoordinatorが所有する経路を示し、Coupled接触準備まで全計算が逐次だったことの証明には使わない。この追加に新しい公開統計項目は設けていない。

失敗したJobの後も独立Jobをdrainし、元の物理例外を再throwする。Body／warm cache／Joint／Sleep／Trigger／pending／Tickを公開せず、直前の保存Stateを保持する。成功済みのWorld診断値も失敗で更新しない。disposed／busy poolやworker内再入は、成分Jobがゼロでも入口で拒否する。

`MutableRigidSession.StepJobs`は私有物理のJobs完了→Pose mirror→ECS Jobs完了→完全検査／保存→owner公開の順。後段ECSの失敗でも、元の物理・ECS・pendingを保持する。`EcsPhysicsSession.StepJobs`のCapsule Controller Tickは従来どおり逐次で、ECSだけがJobs対象。Controller wrapper、Game／Lab／Consoleの自動worker設定は今回追加していない。

## 実行と費用

対象確認は`eng/verify-physics-island-jobs.ps1`、短い代表計測を含める場合は`-Benchmark`。helperは対象6 projectだけをBuildし、毎回の私有Build／obj／CLI cacheを削除する。結果は`artifacts/physics-island-jobs/`へ小さいJSONで残す。

私有Body配列とmemoには成分数に比例するcopy／割当費用が残る。64独立Boxの短い計測では4 workerでStep中央値を約31%削減したが、managed割当は逐次の約4.63倍だった。単一大Islandや小さいSceneでの高速化は保証しない。実制作Sceneで時間と割当を確認して明示的に選ぶ。[条件と数値](../plans/physics-island-jobs-progress.md)。
