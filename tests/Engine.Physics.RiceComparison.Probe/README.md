# 球形米の同process比較

CoreCLR専用の独立比較Probe。Engine.PhysicsへのProjectReferenceを持たず、編集前baselineとcandidateの製品directoryを別々のAssemblyLoadContextへ読み込む。SDKはrepositoryの `global.json` と同じ **10.0.401** を使う。両製品にはそれぞれ同じBuild条件で作成した `Engine.Physics.dll` と `Engine.Core.dll` が必要。

```sh
/path/to/dotnet-10.0.401/dotnet build tests/Engine.Physics.RiceComparison.Probe/Engine.Physics.RiceComparison.Probe.csproj -c Release --artifacts-path /tmp/rice-comparison-build -o /tmp/rice-comparison-build/product
/path/to/dotnet-10.0.401/dotnet /tmp/rice-comparison-build/product/Engine.Physics.RiceComparison.Probe.dll --baseline /path/to/baseline/product --candidate /path/to/candidate/product --input /path/to/before-toss.rice.bin --output /path/to/new-comparison-run --warm 32 --profile true --toss-at 0 --baseline-source BASELINE_COMMIT --candidate-source CANDIDATE_COMMIT
```

`--input` は両製品で読める同一のW08 snapshotを指定する。SphereCcdはworker1の直列経路を使う。`--toss-at 0` は入力snapshotから最初のStepだけtossを要求する。tossしない比較ではこのoptionを省く。`--output` は存在しない新directoryが必須。

同じ入力から各32Tickをwarm実行し、その後元のbytesを再Loadして32Tickを測定する。各Tickで先に動かす製品を交互にし、毎Tickの完全Save bytesとLastStatisticsの全整数propertyを時計外で照合する。`--warm 16` も利用でき、短いharness確認に限って `--ticks 1 --warm 0` を使える。warm中も同じtoss入力と完全照合を行う。

`report.json` はStepのmean／median／p95／max、15.625ms超過数、現threadの割当、自然GC、各Tickのサンプル、最終Save SHA、全整数property名、製品SHA、入力SHA、Source label、CPU／runtime／時刻／環境変数を保存する。Stepは最初に反射で束縛した閉じた `Action<bool>` で呼び、そのdelegate費用を測定に含める。Load／Save／照合／統計・phase取得は測定外。比較処理のGC／cacheへの影響は残る。

profile有無はrun全体で固定し、異なる設定の時間を混ぜない。既定 `--profile true` ではLastTimingsのphaseを個別集計する。CandidateCoverage／ContactDiscovery／ContactRowsはPreparationの内訳で、Totalへ足し込まない。tiering／PGO／affinity／GC設定は変更しない。本Probeの短いCPU窓は描画、GPU、NativeAOT、他CPUや長期64Hzの認証を含まない。
