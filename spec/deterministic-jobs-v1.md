# 決定論的Jobs・ECS接続 v1

2026-10-08「今のうちにjobsystemはやっておきたい」。長期8章の固定merge順と11章のReload停止点、W46のworker数非依存を基礎とする。テスト制作向けの初回実装。[実測と残務](../plans/deterministic-jobs-progress.md)。

## 公開C#

`Engine.Core.Jobs`の`JobScheduler`は明示した1〜32本の専用workerを再利用する。`JobGraph.Add`で依存を宣言し、`Schedule`で提出、`JobCompletion.Complete`で全完了を待つ。Graphは最大1024ノード、依存は同じGraphの既存Handleだけ。default／別Graph／重複依存を拒否するため、循環は作れない。提出時に宣言をcopyし、提出後のGraph編集はそのrunを変更しない。schedulerは一度に一つのGraphを実行する。

```csharp
using Engine.Core.Jobs;

using var jobs = new JobScheduler(workerCount: 4); // World外の実行資源
var values = new long[256];
var graph = new JobGraph();
var ranges = graph.AddParallelFor(values.Length, batchSize: 32, (start, count) =>
{
    for (int i = start; i < start + count; i++) values[i] = (long)i * i;
});
long total = 0;
graph.Add(() =>
{
    // reduction順は作者が固定する。完了順で加算しない。
    for (int i = 0; i < values.Length; i++) total += values[i];
}, ranges);
jobs.Schedule(graph).Complete();
```

`AddParallelFor`はworker数と独立した固定の連続batchを作り、callbackは`(start, count)`を受ける。空rangeでも依存を待つjoinを返す。joinも1024ノードに含む。callbackは私有／重ならない出力を使い、入力の共有変更、時刻、worker ID、実行完了順に依存しない。一般のC# callbackの決定性や外部副作用を自動証明・rollbackする機構ではない。

## ECS・物理Session

既存`EcsWorld.Step`は宣言順の逐次実行を維持する。並列化を選ぶ作者は同じSystem宣言・invocationを`world.StepJobs(jobs, invocations)`へ渡す。`world.DescribeJobs()`は宣言index／名前／wave／依存indexを返し、配列の編集はWorldへ戻らない。

- Reads／WritesのRAW・WAR・WAW競合を、先のSystemから後のSystemへの依存とする。Writesはread権限も含む。
- RNG使用System同士を順序付ける。構造操作を許可するSystemは全前後Systemとのsingleton barrierとする。
- 各waveは同じ候補から私有Storageをcopyして実行する。全Job完了後、宣言した書込Componentだけを宣言順にmergeし、RNG使用Systemのstate／cursorだけを受理する。
- 構造Systemは既存pendingを持つ私有候補を採用し、全Systemの後に従来のFIFOを一度適用する。allocator／generation／Query順・registry fingerprint・既存snapshot schemaは変えない。
- workerのContextはcallbackのthreadだけで使え、終了後に失効する。独自Taskへ渡す利用を拒否する。

```csharp
// 宣言Reads/Writesに基づく依存で実行。jobsは保存Stateの外で所有する。
var plan = world.DescribeJobs();
var result = world.StepJobs(jobs, invocations);
// 既存保存はworker数を含まない。別worker数でLoadして続行できる。
byte[] snapshot = world.Save();
```

`MutableRigidSession.StepJobs(jobs, wrenches, impulses, systems)`と`EcsPhysicsSession.StepJobs(jobs, systems)`へも接続する。後続の[物理Island Jobs](physics-island-jobs-v1.md)により、MutableRigidSessionは物理Jobs→Pose mirror→ECS Jobs完了→全検査／保存→owner公開の順になった。EcsPhysicsSessionのCapsule Controller Tickは逐次で、ECSをJobsで実行する。ECSが失敗したときは物理・pendingも含む元Stateを保持する。既存Game／Labの自動worker設定、Controller wrapperのJobs入口は追加していない。World／Sessionを複数threadから同時にStep／Saveすることは対応しない。

## 失敗・寿命・Reload

失敗依存の子callbackをskipし、独立Jobを全完了まで待つ。`Complete`は実行された失敗の最小Graph indexを`JobExecutionException.JobIndex`とInnerExceptionで返す。ECS入口はwave内をdrain後、元のcallback例外を再throwし、ownerを公開しない。未実行Systemまで含む「逐次Stepと同じ最初の例外」は保証しない。

worker内から任意schedulerへのSchedule／Complete／Disposeを拒否し、依存は提出前にGraphへ宣言する。外部からのDisposeは実行中Graphをdrainして全workerを終了する。強制中断はないのでcallbackは必ず終了する処理とする。

完了したschedulerはcallbackを解放する。作者側のGraphは再提出用delegateを、失敗したCompletionは例外を保持する。Reload時は停止点でCompleteし、旧Graph／Completion／例外／Context／私有出力への参照を解放してからコードを交換する。delegate／Handle／workerはWorld保存へ含めない。既存Consoleの同期Tick経路は維持する。

## 必要な確認

`Engine.Jobs.Probe`で依存・実並列・失敗drainと寿命、逐次／worker1・2・4の完全保存bytes、worker変更のLoad再開、可変Rigidの状態／event保持を確認する。実行入口は`eng/verify-jobs.ps1`。初回受入はWindows x64 CoreCLRのみ。物理Solverの対象確認と短い代表性能は後続の`eng/verify-physics-island-jobs.ps1`／[専用進捗](../plans/physics-island-jobs-progress.md)。物理全回帰、一般性能、NativeAOT／ARM64／他Targetは追加受入の対象とする。
