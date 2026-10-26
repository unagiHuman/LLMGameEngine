# 球形米の同process比較

2026-10-11の[現在接触・行準備の削減](../../plans/physics-rice-preparation-progress.md)では、凍結9bc2267と同じW09二窓・旧CCD一窓を比較する。新private `adaptiveNormalMassFastRows` Int64をaccepted Step後の時計外で読み、Sample.NormalMassFastRowsとsummaryへ記録する。Prepared normal行はTickを跨いで残り、途中Loadではcoldになるため、この実準備数は途中Loadの一致対象にしない。同じcold入力からのReplayでは照合する。全Save／29統計／全公開workのReplay・Load検査は変更しない。未対応製品はnullとする。以下は前工程の記録。

2026-10-11の[初期候補共有・未来集合走査](../../plans/physics-rice-roster-progress.md)では、凍結`af2b018`と同じW09 warm入力をexact比較する。存在する製品のprivate `adaptiveInitialGridReusedThisTrial` boolもStep時計外で読み、sampleとsummaryの再利用件数へ保存する。このboolはLoad直後のcold cacheでは異なり得るため、途中Loadの再現性比較へ含めない。完全Save／29統計と、追加されたFuturePreparedSkips／FutureRankWordsを含む全公開workは、従来どおり自身のReplay／Load suffixで一致を要求する。再利用率・実訪問量の減少と、全Step時間の利益は区別する。

最新は[位置依存幾何共有・細分計測](../../plans/physics-rice-geometry-progress.md)／[契約](../../spec/physics-rice-geometry-v1.md)。凍結7c57d17と同じW09 warm入力のSave／29統計・既存workが一致し、新Geometry workは各自Replay／Loadで全field照合する。通常測定ではtrace markerを無効にし、JIT／GC診断のtrace時間を混ぜない。以下は前工程の記録。

最新は[予測共有・整数SIMD](../../plans/physics-rice-simd-progress.md)。凍結23dbc2bと同じW09入力をexact比較し、同一DLL対照も保持する。予測／Bounds workは製品自身のReplay／Loadで全field照合する。[局所Bounds Probe](../Engine.Physics.RiceBounds.Probe/README.md)のcollector比較と全Step時間は区別する。以下の3184fc1基準は前工程の記録。

候補証明・摩擦走査の[最新結果](../../plans/physics-rice-adaptive-frontier-progress.md)では、凍結3184fc1と同じW09 warm入力をこのexact入口で比較する。製品に存在するSubset／Future／Guard訪問とFriction行数も既存の整数work観測に含まれる。旧新でfieldが異なっても、各製品自身のReplay／Load suffixは全fieldを照合する。

CoreCLR専用の独立比較Probe。Engine.PhysicsへのProjectReferenceを持たず、編集前baselineとcandidateの製品directoryを別々のAssemblyLoadContextへ読み込む。SDKはrepositoryの `global.json` と同じ **10.0.401** を使う。両製品にはそれぞれ同じBuild条件で作成した `Engine.Physics.dll` と `Engine.Core.dll` が必要。既定の `--comparison exact` は同じsolverの完全一致比較、`--comparison quality` は異なるSphere solverの品質・各自の再現性を検査する。

```sh
/path/to/dotnet-10.0.401/dotnet build tests/Engine.Physics.RiceComparison.Probe/Engine.Physics.RiceComparison.Probe.csproj -c Release --artifacts-path /tmp/rice-comparison-build -o /tmp/rice-comparison-build/product
/path/to/dotnet-10.0.401/dotnet /tmp/rice-comparison-build/product/Engine.Physics.RiceComparison.Probe.dll --baseline /path/to/baseline/product --candidate /path/to/candidate/product --input /path/to/before-toss.rice.bin --output /path/to/new-comparison-run --warm 32 --profile true --toss-at 0 --baseline-source BASELINE_COMMIT --candidate-source CANDIDATE_COMMIT
```

`--input` は両製品で読める同一の球形snapshot（W06～W09）を指定する。本Probeは両modeともSphere専用。SphereCcd／SphereAdaptiveはworker1の直列経路を使う。`--toss-at 0` は入力snapshotから最初のStepだけtossを要求する。tossしない比較ではこのoptionを省く。`--output` は存在しない新directoryが必須。

exactモードは同じ入力から各32Tickをwarm実行し、その後元のbytesを再Loadして32Tickを測定する。各Tickで先に動かす製品を交互にし、毎Tickの完全Save bytesとLastStatisticsの全整数property（現行29件）を時計外で照合する。入力と各warm／測定Tickを、qualityモードと同じ独立double全pair／bowl／floor oracleで検査する。入力の形式、body hash、Tick、warm件数／dt、初期品質、最後の31→32Tick境界と各自のSave／Loadをreportへ保存する。測定の各Tickでは製品ごとに統計、存在するAdaptive／Coverage／Geometry work、品質とprofile phaseを記録する。`--warm 16` も利用でき、短いharness確認に限って `--ticks 1 --warm 0` を使える。warm中も同じtoss入力と完全照合を行う。

W09のSphereAdaptive同士を比較する場合も、solver optionを付けず同じW09を渡す。exactは入力のsolverと保存済みwarmを保持し、cold変換を行わない。32Tickのdry-runはJIT等の準備であり、その物理状態や私有cacheは測定へ持ち越さない。測定は元入力のwarm状態から始まる短い窓で、warm実行後の定常窓ではない。測定終了後、各製品自身のReplay32と16Tick目のLoad後16Tick suffixを毎Tickの完全Save／全整数統計／存在する全work dictionaryで検証する。workは旧新間の一致を要求せず、各製品自身の再現性だけを照合する。このexact runで同じwarm入力の品質・Replay・途中Loadも検査できるため、それらのためにcold変換するquality runを追加する必要はない。

異なるsolverの例：

```sh
/path/to/dotnet-10.0.401/dotnet /tmp/rice-comparison-build/product/Engine.Physics.RiceComparison.Probe.dll --comparison quality --baseline /path/to/frozen-ccd/product --candidate /path/to/adaptive/product --baseline-solver SphereCcd --candidate-solver SphereAdaptive --input /path/to/before-first-toss.rice.bin --output /path/to/new-quality-run --warm 32 --profile true --toss-at 0 --baseline-source BASELINE_COMMIT --candidate-source CANDIDATE_COMMIT
```

qualityモードはbaselineの公開Loadで入力を一度 `SphereContacts` へ変換し、warm0の共通W07を作る。その同じbytesを各製品の指定solverへ明示変換し、count／Tick／tossStart／shapeと全body raw bytes、Sphere／bowl geometry、warm件数0／dt0を確認する。solverは各製品に存在するenum名を指定する。既にwarmを持つW07をそのまま使うと共通変換でもwarmが保持されるため、この入口では拒否する。

同じtoss入力で各実装を32Tick dry-run warmし、最後の31→32Tick境界と各自のSave／Loadを確認後、元の変換済みcold状態へ再Loadして32Tickを測る。これは**物理warmが0から始まる変換直後の32Tick窓**であり、warm済み定常窓ではない。1000粒なら各Tickの499,500全pairとopen bowl／floorを独立double oracleで時計外検査し、既存の0.2501mm上限を維持する。oracleはbody位置のQ16 raw、半径・bowl poseの公開Q32 rawからdoubleへ変換し、production grid／距離helperやfloat型を使わない。遠く逃げた粒はbowl shell深度の対象外となり、EscapedGrainsを統計で記録する。

qualityモードでも測定中の各自の完全Saveをmemoryへ保持し、測定終了後に各solver自身のReplay32と16Tick目のLoad後16Tick suffixを、毎Tickの完全Save／全整数統計で検証する。旧新のSave／統計の一致は要求しない。両modeのreportには各contract・形式・開始body hash・warm件数／dt・品質・自再現性・各Tick統計を分けて保存し、存在する製品の `LastAdaptiveWork`、`LastAdaptiveCoverageWork`、`LastAdaptiveGeometryWork` も全整数propertyのdictionaryとして時計外で観測する。coverageはCoverageChecks／ExpandedDomains／DomainPairTests／GlobalQueriesに加え、対応する製品のTreeNodeVisits／TreeLeafVisits／TreeRefits／DenseExpansionBatchesも記録する。GeometryWorkはGapEvaluations／GapReuses／NormalRowBytesを記録し、reportには製品ごとの対応flagも保存する。自身のReplayと途中Load後suffixでは、存在する全work dictionaryも全fieldの一致を確認し、非対応製品のsampleと検査結果はnullとする。workは派生観測であり保存authorityではないが、この有界窓で同じ処理量が再現するかを検証する。診断設定は変更しない。

`report.json` はStepのmean／median／p95／max、15.625ms超過数、現threadの割当、自然GC、各Tickのサンプル、最終Save SHA、全整数property名、製品SHA、入力SHA、Source label、CPU／runtime／時刻／環境変数を保存する。Stepは最初に反射で束縛した閉じた `Action<bool>` で呼び、そのdelegate費用を測定に含める。Load／Save／照合／統計・phase取得／oracle／自再現性検査は測定外。比較処理のGC／cacheへの影響は残るため、以前のoracleなしexact窓と性能値を直接混ぜない。

Linux x64 CoreCLRでは `libc` の `clock_gettime(CLOCK_THREAD_CPUTIME_ID=3)` で呼出threadのCPU時間も採取する。既存wall用Stopwatchの直前／直後でCPU時計を読み、各sampleの `NullableThreadCpuMilliseconds` とCPUのmean／median／p95／max／件数を保存する。CPU時間には近傍の時計取得・Stopwatch費用が少し含まれ、allocation／GC窓にも時計取得が含まれる。threadが実行されない時間や別threadのCPUは含まれないので、hostの割込み・実行待ちを含むwall値とは区別する。非対応OS／architectureではCPU値はnull、`host.threadCpuClockSupported` はfalse。対応環境でのnative時計エラーはrunをfailedとし、成功したCPU測定として扱わない。CPU計測用の追加CLI optionはない。15.625ms超過数とphaseは従来のwall時間のままで、CPU時間だけから64Hz達成を判断しない。

trace診断に限り `--trace-markers true` を指定できる（既定false）。EventSource provider `LLMGameEngine-RiceComparison` をkeyword `0x1`／level `4`で収集すると、`StepStart`（ID1）／`StepStop`（ID2）のproduct、phase、relativeTick、sequenceで各呼出を識別できる。phaseは `warm`／`measured`／`replay`／`load-suffix`、Stopのcompletedは呼出完了を示す。markerは既存Runのwall／CPU／allocation窓の外へ出し、例外時もfinallyでStopを出す。marker区間にはRunの短い計測準備・記録処理も含まれ、Save／oracle／照合は含まれない。無効時は起動時に既存Run delegateを選び、EventSource呼出や追加時計取得を行わない。dotnet-traceのruntime／sample profileに加えてこのproviderを明示的に有効にする必要がある。trace収集とmarkerには追加負荷があるため、診断runの時間を通常の性能証拠と混ぜない。CPU sampleはmarkerのthreadと時刻区間で対応付け、別threadのJIT／GCとの重なりから原因を断定しない。

profile有無はrun全体で固定し、異なる設定の時間を混ぜない。既定 `--profile true` ではLastTimingsのphaseを個別集計する。CandidateCoverage／ContactDiscovery／ContactRowsはPreparationの内訳で、Totalへ足し込まない。tiering／PGO／affinity／GC設定は変更しない。本Probeの短いCPU窓は描画、GPU、NativeAOT、他CPUや長期64Hzの認証を含まない。
