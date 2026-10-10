# 決定論的Job System・ECS接続の進捗

2026-10-08「今のうちにjobsystemはやっておきたい」。物理用checkoutの`codex/physics-controller-next`、開始点`8a335a9`へ追加。[公開契約・C#例](../spec/deterministic-jobs-v1.md)。長期8／11章の固定mergeとReload停止点、W46のworker数非依存に対応する初回のテスト制作基盤。

同日の後続で[物理Solver・Island並列化](physics-island-jobs-progress.md)を実装した。MutableRigidSessionのStepJobsは通常物理Island Jobs→Pose mirror→ECS Jobsとなる。下記199確認は汎用Jobs初回の記録として維持する。

## 実装

- `Engine.Core.Jobs`に専用worker1〜32の再利用pool、最大1024ノードの依存Graph、固定batchのParallelFor、Schedule／Complete／Disposeを追加した。
- `EcsWorld.DescribeJobs`でRead／Write・RNG・構造の依存を確認できる。`StepJobs`は独立Systemの私有候補を並列実行し、wave完了後に宣言書込Componentだけを固定順でmergeする。構造Systemはsingleton、FIFOは最後に一度だけ適用する。
- `MutableRigidSession`と`EcsPhysicsSession`の`StepJobs`へ接続した。物理Tick・Pose mirrorの後にJobsを完了し、全検査／保存後だけownerを公開する。失敗時は物理・ECS・pendingを含む元保存bytesを保持する。
- Contextはworker threadに束縛し、callback終了後に失効する。失敗依存の子はskip、独立Jobはdrain、最小失敗indexを返す。Disposeは実行中runをdrainしてworkerをjoinする。schedulerは完了callbackを解放し、workerの各反復frameも終了する。

既存の逐次Step、registry fingerprint、World／Session保存schemaと数値Solver順は維持した。scheduler／Graph／Handle／delegateは保存Stateに含めない。任意callbackの外部副作用はrollbackの対象にできないので、作者はContextと私有出力を使う。

## 必要な検証の結果

Windows x64、.NET SDK10.0.401／CoreCLR10.0.12、Release。`eng/verify-jobs.ps1`から対象6 projectだけをBuildし、警告0／エラー0。最終focused probeは199確認passed。出荷受入・全旧回帰・NativeAOT・GPU・CI・長期soakは実行していない。

|対象|今回の確認|
|---|---|
|実並列・依存|2／4個のcallbackが別専用threadで同時に開始。依存先の結果可視性、固定range＋join、提出snapshot、scheduler再利用|
|失敗・寿命|最小indexの失敗、子skip・独立drain、default／別Graph依存拒否、worker内再入拒否、実行中Disposeと終了後Complete、終了したContext／別thread Context拒否|
|一般ECS|逐次とworker1／2／4の32Tick、各Tickの完全保存bytes一致。RNG2System、RAW／WAR／WAW、非連続indexの同wave、既存pending＋構造FIFO、Entity generation再利用|
|ECS再開・失敗|Save／Load後のworker変更再開一致、宣言権限・再入・callback失敗で完全State保持。独立Systemの実worker同時実行とComponent別merge|
|可変Rigid|8Tick、逐次とworker1／2／4の完全Session保存・全接触／Trigger／Topology eventと診断count一致。物理後のECS失敗でpendingを含む全保持・再試行一致|
|固定Physics|移動Capsule4Tickの逐次／worker2完全保存一致、途中Loadからworker1再開、Pose mirror|

実行中Disposeはworkerを待機させたまま新しいScheduleのObjectDisposed拒否を観測し、Dispose開始を確定してからworkerを解放して確認した。必要な確認をfocused probeにまとめ、追加した確認経路に合わせて再実行した。一般的な高速化率は測っていない。Storage copyとwave barrierには費用があり、小さいSystemで必ず速くなるとは判断しない。

## 保存と整理

今回分は[短いreport](../artifacts/deterministic-jobs/report.json)、[製品hash](../artifacts/deterministic-jobs/products.json)、[Source・完了記録](../artifacts/deterministic-jobs/completion.json)を保持する。helperはrun固有のBuild／obj／CLI cacheを`finally`で削除する。最初の手動Buildと専用CLI cacheも最終整理対象とし、削除件数・容量はcompletionへ記録する。共有`.tools`／NuGet supplyと過去の受入記録は保持する。

## 残る作業

今回で汎用Jobsと一般ECS／物理Sessionの明示接続が使える。物理Solverの通常速度・条件付き位置の独立Island並列化は[後続進捗](physics-island-jobs-progress.md)で実装・対象確認済み。次の工程は、実ゲームの独立AI／移動計算などのSystemへ作者が`StepJobs`を選び、代表制作Sceneで並列化の効果を測ること。Controller wrapper／Game／Labのworker設定、Console Reloadを含む実Jobs利用、NativeAOT／ARM64／他Targetは別工程。既存Consoleの同期Tickは維持するので、現時点のConsoleに実並列Jobs適用済みとは扱わない。
