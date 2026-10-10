# 肉Sampleの連続配列・依存Job契約

2026-10-10。`codex/venison-butchery`。[既存の体積・切断・接触契約](soft-meat-slice-v1.md)を維持する。Windows CoreCLRのSampleから公開 `Engine.Core.Jobs.JobScheduler` を借用し、数値処理を連続配列と依存graphで実行する。結果とこのPCの性能は[専用進捗](../plans/soft-meat-jobs-progress.md)へ記録する。

## 配列と所有者

`SoftMeatModel.Step(double)` の既存署名と逐次実行を保持し、`Step(double, JobScheduler?)` を追加する。既存署名はnullを渡すためpoolを自動作成しない。追加署名もnullまたは1workerは直接逐次実行する。例:

```csharp
using Engine.Core.Jobs;
using Samples.SoftMeat;

using var scheduler = new JobScheduler(2);
var meat = SoftMeatModel.CreateSliceBlock(.015);
meat.Step(SoftMeatModel.FixedStep, scheduler);
var execution = meat.InspectJobs();
```

Position／Old／Velocity／Mass、tetの4頂点ID／rest逆行列／体積／lambdaを連続配列へ置く。切断用のNode／Tet参照、材料面、ID生成と候補guardは維持する。`TopologyRevision` が変わった成功cut後にworking setを再構築し、毎tickの現在位置・速度を同期する。不変rest情報だけをcacheし、現在の変形を静的情報で代用しない。

Hostがpoolを一つ所有し、モデルresetをまたいで再利用する。全Jobの完了後にNode／Tetへ数値状態を反映し、従来のAdmissible判定と旧状態への復旧を行う。cut／grab操作／Inspect／surface／描画と物理Jobを同時に走らせない。callerのThreadInterruptedにも、working配列を再使用する前に実行中Jobをdrainする。

## 依存関係と同期

最初のwave-v1候補は元tet順を4頂点の依存waveへ変換した。旧結果は一致したが、代表cut後の173wave、最大幅11では小Jobの確保・同期費用が勝った。そのSourceとCPU測定原本を保持する。

最終のcomponent-v2経路は頂点の接続componentごとにtetをまとめ、各componentの元tet相対順を保つ。別componentは頂点を共有しない。単一componentは配列で直接逐次処理し、分離後はcomponent全体をworker数以下、最大4のbatchへ安定配分する。各tetの3対角strain・3shear・volume、double演算式と加算順を保つ。

graphはrevisionと借用schedulerのidentityでcacheする。現在は各batchのcallback内で6反復を続け、反復ごとにVolatileのphaseで参加者を同期する。leaderのbatch 0だけが全batch完了後に接触を処理し、contact phaseを公開してから次反復へ進む。代表2componentでは2graph nodes・一tickあたり1回のSchedule、最大4batchでも4nodesである。従来の19／31nodesは過去の製品として保持し、既存 `JobGraph.MaximumJobs=1024` は変更しない。

各反復末尾のgrab→床→主肉の現在AABB→slice接触をjoin後に行う。4回のvolume barrier／床／slice接触は元の順でleaderが最後に処理する。参加者の例外は共有abortを公開し、phase待機には5秒の失敗上限を設ける。この上限はフレーム予算や任意の停止callbackを強制終了する保証ではない。全callbackをdrainしてからworking setを再使用する。120Hz・6反復・4barrier、係数、刃、解像度、切断予算、guardと静止条件を減らさない。

既存ECSと同様にownerがJob graphを進めて結果を公開する。今回のSampleはEcsWorldへ登録せず、solverのデータ配置と既存worker poolを利用する。ECSのsystem登録だけでtetが自動分割されるとは扱わない。workerから別のgraphをSchedule／Complete／Disposeしない。

## 操作・診断・測定

`eng/soft-meat.ps1 -Workers 1|2|4` または製品の `--workers 1|2|4` で選択する。HostとChecksの既定は2workerで、1は逐次処理する。`-Checks -Workers` も同じpoolで39項目の物理更新を行う。4workerのpoolでも肉が2componentなら同時Jobは最大2である。

`InspectJobs()` とreportの `PhysicsExecution` は、最後のモデルの実行診断を記録する。`ExecutionMode`、`ComponentCount`、`ParallelBatches`、`WorkerCount`、`GraphJobCounts`で最終経路と構成を示す。`DispatchesLastStep`は最後のtickだけ、`ScheduledSteps`／`SerialSteps`は最後のモデルreset以降のtick数であり、run全体の累積ではない。poolはresetをまたいで再利用するが、モデル交換前のtick数をこのsnapshotに合算しない。wave幅は旧候補との比較用に保持し、component-v2の`ParallelWaveCount`は0である。

主測定は旧版と1／2／4workerで、15mm、600frame warmup＋1,800frame、1920×1080 producer／1440×810 consumer、FIFO・3 Present contexts、60Hz pacing、2×120Hzを保持する。Capture・内部GPU Profile・追加latency診断を停止する。Work／frame開始間隔の既存境界を保持し、切断から静止確認までの全frameの16.67ms期限とtailを記録する。

`--latency` は独立した診断runでのみ選択する。公開Begin／EndFrameLatencyObservationでDrawのQueueSubmit、FenceWaitと残りwall時間を記録する。残りwallを純CPU時間、FenceWaitを純GPU実行時間とは呼ばない。録画も主性能とは別runにし、再生速度を実wall FPSの根拠へ換算しない。

`EnableJobTiming`／製品の`--job-timing`は既定OFFの追加診断。`LastJobTiming`は全callback完了・drain後のdeep copyを返し、観測中の取得は拒否する。batchごとに6反復のtet演算・phase待機wall時間、thread／processorの開始・終了、Windowsの生thread cyclesを残す。cyclesを経過msへ換算しない。ScheduleCompleteとbatch時間は重複し、合計してCPU時間としない。callbackの絶対入場時刻は測らない。`Succeeded`はSolveの完了であり、その後のStepのAdmissible受理とは区別する。

`--allocations`はGC allocation／pauseとStep・Inspectの境界を観測する。`--no-gc-window`は512MiB予約の独立実験で、通常起動には使わない。SampleのCoreCLRは初回から最適化JITを使うため`TieredCompilation=false`を指定する。材質・物理の精度は同じで、起動時のコンパイル費用は残る。[今回の最適化と測定](../plans/soft-meat-deadline-progress.md)に旧製品と失敗原本を保持する。

主要確認は旧状態・surface・cut結果の厳密比較、各workerの既存39項目、Job失敗時の旧状態保持、描画込みの同条件比較と資源回収。性能未達や並列処理の費用増を原本へ保持し、閾値や品質を緩めない。SDK／NativeAOT／他Target／一般soft contact／皮・骨・調理は今回の範囲に含めない。
