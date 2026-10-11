# 球形米の同process比較

CoreCLR専用の独立比較Probe。Engine.PhysicsへのProjectReferenceを持たず、編集前baselineとcandidateの製品directoryを別々のAssemblyLoadContextへ読み込む。SDKはrepositoryの `global.json` と同じ **10.0.401** を使う。両製品にはそれぞれ同じBuild条件で作成した `Engine.Physics.dll` と `Engine.Core.dll` が必要。既定の `--comparison exact` は同じsolverの完全一致比較、`--comparison quality` は異なるSphere solverの品質・各自の再現性を検査する。

```sh
/path/to/dotnet-10.0.401/dotnet build tests/Engine.Physics.RiceComparison.Probe/Engine.Physics.RiceComparison.Probe.csproj -c Release --artifacts-path /tmp/rice-comparison-build -o /tmp/rice-comparison-build/product
/path/to/dotnet-10.0.401/dotnet /tmp/rice-comparison-build/product/Engine.Physics.RiceComparison.Probe.dll --baseline /path/to/baseline/product --candidate /path/to/candidate/product --input /path/to/before-toss.rice.bin --output /path/to/new-comparison-run --warm 32 --profile true --toss-at 0 --baseline-source BASELINE_COMMIT --candidate-source CANDIDATE_COMMIT
```

`--input` は両製品で読める同一のW08 snapshotを指定する。SphereCcdはworker1の直列経路を使う。`--toss-at 0` は入力snapshotから最初のStepだけtossを要求する。tossしない比較ではこのoptionを省く。`--output` は存在しない新directoryが必須。

exactモードは同じ入力から各32Tickをwarm実行し、その後元のbytesを再Loadして32Tickを測定する。各Tickで先に動かす製品を交互にし、毎Tickの完全Save bytesとLastStatisticsの全整数propertyを時計外で照合する。`--warm 16` も利用でき、短いharness確認に限って `--ticks 1 --warm 0` を使える。warm中も同じtoss入力と完全照合を行う。

異なるsolverの例：

```sh
/path/to/dotnet-10.0.401/dotnet /tmp/rice-comparison-build/product/Engine.Physics.RiceComparison.Probe.dll --comparison quality --baseline /path/to/frozen-ccd/product --candidate /path/to/adaptive/product --baseline-solver SphereCcd --candidate-solver SphereAdaptive --input /path/to/before-first-toss.rice.bin --output /path/to/new-quality-run --warm 32 --profile true --toss-at 0 --baseline-source BASELINE_COMMIT --candidate-source CANDIDATE_COMMIT
```

qualityモードはbaselineの公開Loadで入力を一度 `SphereContacts` へ変換し、warm0の共通W07を作る。その同じbytesを各製品の指定solverへ明示変換し、count／Tick／tossStart／shapeと全body raw bytes、Sphere／bowl geometry、warm件数0／dt0を確認する。solverは各製品に存在するenum名を指定する。既にwarmを持つW07をそのまま使うと共通変換でもwarmが保持されるため、この入口では拒否する。

同じtoss入力で各実装を32Tick dry-run warmし、最後の31→32Tick境界と各自のSave／Loadを確認後、元の変換済みcold状態へ再Loadして32Tickを測る。これは**物理warmが0から始まる変換直後の32Tick窓**であり、warm済み定常窓ではない。1000粒なら各Tickの499,500全pairとopen bowl／floorを独立double oracleで時計外検査し、既存の0.2501mm上限を維持する。oracleはbody位置のQ16 raw、半径・bowl poseの公開Q32 rawからdoubleへ変換し、production grid／距離helperやfloat型を使わない。遠く逃げた粒はbowl shell深度の対象外となり、EscapedGrainsを統計で記録する。

測定中の各自の完全Saveをmemoryへ保持し、測定終了後に各solver自身のReplay32と16Tick目のLoad後16Tick suffixを、毎Tickの完全Save／全整数統計で検証する。旧新のSave／統計の一致は要求しない。reportには各contract・形式・開始body hash・warm件数／dt・品質・自再現性・各Tick統計を分けて保存し、存在する製品の `LastAdaptiveWork` と `LastAdaptiveCoverageWork` も整数dictionaryとして観測する。後者はCoverageChecks／ExpandedDomains／DomainPairTests／GlobalQueriesを記録する。自身のReplayと途中Load後suffixでは、存在する両work dictionaryも全値の一致を確認し、非対応製品は検査結果をnullとする。workは派生観測であり保存authorityではないが、この有界窓で同じ処理量が再現するかを検証する。診断設定は変更しない。

`report.json` はStepのmean／median／p95／max、15.625ms超過数、現threadの割当、自然GC、各Tickのサンプル、最終Save SHA、全整数property名、製品SHA、入力SHA、Source label、CPU／runtime／時刻／環境変数を保存する。Stepは最初に反射で束縛した閉じた `Action<bool>` で呼び、そのdelegate費用を測定に含める。Load／Save／照合／統計・phase取得は測定外。比較処理のGC／cacheへの影響は残る。

profile有無はrun全体で固定し、異なる設定の時間を混ぜない。既定 `--profile true` ではLastTimingsのphaseを個別集計する。CandidateCoverage／ContactDiscovery／ContactRowsはPreparationの内訳で、Totalへ足し込まない。tiering／PGO／affinity／GC設定は変更しない。本Probeの短いCPU窓は描画、GPU、NativeAOT、他CPUや長期64Hzの認証を含まない。
