# 物理Solver・Island並列化の進捗

2026-10-08「物理Solver／Island自体の並列化」。物理用checkoutの`codex/physics-controller-next`、開始点`56efe2c8ff32b37d4d5031db9fa4bff6e70f655d`。長期8章／W46の逐次基準とworker数非依存へ接続した。[公開C#・範囲・診断](../spec/physics-island-jobs-v1.md)。

## 実装済み

- `RigidDynamicsWorld.StepJobs`で、通常接触／Joint速度SolverをDynamic連結成分ごとの私有Jobへ分ける。Static／Kinematic共通支持を橋にせず、成分内の元の接触／Joint順と演算を維持する。
- Sleep／Joint／Mesh／CCD位置guardのない通常接触位置Solverも分ける。現在接触と成分を毎反復準備し直し、異なる成分が接触した次の反復で連結を反映する。
- 全Jobを待ち、成分が所有する状態を最小Body ID順でmergeする。warm start、CCD drift、Sleep／wakeとイベント生成はcoordinator。失敗は全drain後に元例外を返し、保存authorityを公開しない。
- `MutableRigidSession.StepJobs`から物理JobsとECS Jobsを順に実行し、最後に所有pairを公開する。`LastSolverJobStatistics`で今回の成分Job数・逐次処理・理由を確認できる。保存schemaと既存逐次Stepを維持した。

安定化専用／Joint Controller専用速度phase、Sleep／Joint／Mesh／CCD guard付き位置phaseは逐次。`EcsPhysicsSession`のController Tick、Game／Lab／Consoleの自動Jobs設定は今回の対象外。以下の測定はWindows CoreCLRの限定したテスト制作条件である。

## 必要な検証

Windows x64、.NET SDK10.0.401／CoreCLR10.0.12、Release。最終対象6 projectのBuildは警告0／エラー0。`eng/verify-physics-island-jobs.ps1 -Benchmark`でfocused **560確認passed**、短い計測の状態／イベント比較6確認passed。

|対象|結果|
|---|---|
|worker1／2／4|7 Scenario各8 Tickで、逐次と各Tickの完全保存bytes・全接触／Triggerイベントおよび診断countのbytesが一致|
|実際の経路|Box／Capsule／Hull／旧primitive、共有StaticのBall／Hinge、Dynamic接触＋Joint、Sleepから局所wake、drift後のIsland連結、実CCD impact、安定化fallbackを確認|
|失敗保持|worker内の角速度bounds拒否をdrain後に元診断で返し、完全保存を保持。回復入力の再試行で逐次と状態／イベント一致|
|所有Session|物理→Pose mirror→独立ECSを4 Tick比較。物理後のECS失敗でpendingを含む完全Stateを保持し、再試行一致|
|変更前の逐次基準|開始commitを別の私有sourceからBuild。同じ7 Scenario／56 Tickの全State・全イベントSHA256、計112比較が一致。serial report自体のSHA256も同一|

比較したserial report SHA256は`809c5d95f40b7d7c7bf6ac07a0a3d566c648534f329be4c403f4bcfd8fa2c4f7`。worker比較はhashだけでなく実際の全bytesを照合した。全旧回帰・GPU・NativeAOT・CI・長期soakは実行していない。

## 短い代表計測

同じ最終製品、64個の独立Geometry Boxと共通Plane、warm2＋計測8 Tick。計測processだけ`DOTNET_TieredCompilation=0`、Step時間のみを測りSave／イベントencode／disk保存は範囲外。managed割当は`GC.GetTotalAllocatedBytes(precise: true)`の全thread差分、8 Tick合計。

|実行|中央値ms|最大ms|managed割当 bytes／8 Tick|
|---|---:|---:|---:|
|逐次Step|14.3685|15.6070|27,242,224|
|Jobs worker1|17.1622|18.2394|126,213,856|
|Jobs worker2|12.17635|13.3638|126,213,184|
|Jobs worker4|9.94025|12.4732|126,213,184|

4 workerの中央値は約30.8%短縮した。接触配列を全Worldから成分内の行だけへ絞り、初期Jobs実装の割当211,482,176→126,213,184 bytes（約40.3%減）へ修正した。それでも最終Jobs割当は逐次の約4.63倍であり、worker1は遅い。私有Body／Joint配列・反復memoのcopyとGraph／barrier費用が残る。初期runは別Buildとの重なりがあり、初期の時間値を速度比較には使わない。

全実行の終端Stateと8 Tick全イベントbytesは一致。短い独立床接触条件であり、密集した単一Island、Joint位置の並列性能、一般64Hz、長期GCやtail latencyを認証しない。既定の逐次Stepを保ち、Jobsは明示選択とする。

## 保存と整理

[focused report](../artifacts/physics-island-jobs/report.json)、[benchmark](../artifacts/physics-island-jobs/benchmark.json)、[製品hash](../artifacts/physics-island-jobs/products.json)、[逐次基準照合](../artifacts/physics-island-jobs/baseline-comparison.json)、同一だった一方の[serial report](../artifacts/physics-island-jobs/serial.json)、[Source・整理記録](../artifacts/physics-island-jobs/completion.json)だけを保持する。helperの私有生成物、比較用source／Build／CLI cache／archive、重複serialと初期詳細reportは削除する。共有`.tools`／NuGet supplyと過去の証拠は保持する。

最終整理で比較用の349 file／12,856,384 bytesを削除した。helperが`finally`で削除済みのBuild量はこの件数に含めない。残った証拠は6 JSON、約77KBで、今回のartifact内に生成directoryは残っていない。

## 残る作業

実制作Sceneへの明示StepJobs選択と費用確認、私有候補／memo割当の削減、逐次に残したSleep・Joint projection・Mesh・CCD positionおよび専用速度phaseの独立性整理。Controller wrapper／Game／Lab／Console Reloadでの実Jobs利用、NativeAOT／他CPU／他Targetは別工程。今回で物理Islandの通常速度と条件付き位置を実際のworkerへ接続したが、全Solver経路の並列化完了とは扱わない。
