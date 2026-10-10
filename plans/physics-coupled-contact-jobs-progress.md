# Coupled接触準備の限定Job化

2026-10-08。ユーザーの「1を限定的に実装してみて」に従い、[前工程](physics-preparation-cost-progress.md)の`40d4218`から、接触応答生成と行列係数生成だけを既存JobSchedulerへ接続した。物理専用`codex/physics-controller-next`を再利用し、長期計画8／9章、W46のworker数非依存とraw回帰、W47の混在Sceneに対応する。[実行契約](../spec/physics-island-jobs-v1.md#coupled接触準備の限定jobs)。

## 対象と所有

既存の明示Coupled64 modeを`StepJobs`で実行し、補正が必要なbatchが16接触以上、2 worker以上、同Stepのworkspace／factor／batch bufferがある場合だけ採用する。`Step`、1 worker、少数接触は従来の準備へ戻る。対象外ではJob用closureを生成しない。Sleep／Mesh／CCDなどの既存profile制約を拡張せず、通常のJoint位置Solverを一般に並列化する変更でもない。

接触数から固定4つの連続範囲を作り、各範囲のRHS／forward／backward／solution／cancel／積和scratchを分離する。数値factor、Joint行、Body候補、index mapは読み取りだけ。scratchは同Stepのbatch layoutへlazy保持し、Joint行数の変更時に交換する。coordinatorがworkspace leaseと数値世代を管理し、Job完了までfactorを更新しない。

同じ補正前姿勢から全接触応答を生成し、join後の単一gateが成功を確定してから、全方向の行列係数を準備する。各cellのchecked演算・nearest-even・行内順、完全metric残差とJoint nullspaceを維持する。丸め後は行列が非対称になり得るため、対称側のコピーで代替しない。範囲内で最初の例外を保持し、全worker回収後に接触index、次に元のrow／column順の最小例外を元の型で再送出する。失敗参照はfinallyで除去する。

後続のcanonical PGS、certify、Motion合成、Apply、非線形検査、全反復復元とfallbackは元の逐次順を保つ。公開API、保存schema、fingerprint、反復予算と残差上限は変更しない。既存Island統計は接触準備Jobを数えない。採用確認は、CoreCLR診断だけが私有Worldの派生counterを計測終了後に読む。Sessionの公開Physics forkではなく実受理ownerを照合し、counterは保存と物理authorityに含めない。

## 必要な確認

Windows x64、SDK10.0.401／CoreCLR10.0.12、Release最小6projectをBuildし、警告0／error0。共有工具・既存win-x64 development-CoreCLR lockを使用した。GPU、Console、Native、SDK、CI、全旧mode、長期運転は追加実行していない。

|確認|最終修正版の結果|
|---|---|
|新境界43項目|read-only Solveを旧dense scalar oracleへ照合。signed／zero／size／overflow／residual／retryと、共有scratch・世代が変わらないことを確認|
|2／4 workerの接触準備|16個の異なる接触の全Row／Motion／target／全方向metric raw一致。丸めたmetricに非対称cellが実在。固定範囲scratchの分離・再利用、最小接触indexのBody失敗とoverflow、drain後retryを確認|
|所有と失敗|busy／disposed／worker内再Schedule拒否、1 worker／15接触／workspaceなしの逐次選択。完全batch pose一致とApply失敗の姿勢保持・lease回収・retry。算術失敗は私有fixtureであり、一般Worldの全failure atomicityを新規に証明したとはしない|
|既存focused54|旧Solveと成功初回解receiptの拒否・失効・retryを再確認|
|混在128Tick|逐次128／2 worker128／4 worker128／Tick64保存から64Tick再開で完全pairとevent各448比較一致。元の全128Tick保存hash、位置反復536／最大11／fallback0を維持|
|実際のJob採用|2／4 workerとも128Tick合計73成功batch。短窓の最終Tick100はWorld／共有ECS4 workerとも2 batch、逐次0。新経路を実行した上で一致|

最終版の[原本](../artifacts/physics-coupled-contact-jobs/final-v2/report.json)と[独立集計](../artifacts/physics-coupled-contact-jobs/analysis-final.json)を参照。focused54と新43は最終97 assertion。初回と修正前の結果も保持し、全3 run計80短区間の実測event640Tick、終端Physics80・完全pair40比較が一致した。clean測定中は中間保存を取らず、非計測companionで中間pair／eventを元原本へ照合する。

## 短い比較と限界

変更前`40d4218`と最終修正版を同一hostの別ALCへロードし、受理Tick90から復元、warm91～92／timed93～100、AB／BA／BA／AB各4組。`DOTNET_TieredCompilation=0`、ServerGC=false。setup／warm後の強制GCは比較用条件。typed StepのWallだけを計り、外部Save／hash／JSONと採用counterのreflectionは区間後に行う。各セル32Tick、MBは10進の全thread managed割当であり常駐量ではない。

|経路|平均ms：前→後|最大ms：前→後|15.625ms超：前→後|割当MB/Tick：前→後|
|---|---:|---:|---:|---:|
|World逐次|10.6867→11.0896|16.0431→16.0626|1→3|1.572596→1.572678|
|World4 worker|9.8428→9.6738|15.4993→14.3600|0→0|1.649482→1.720462|
|共有ECS逐次|11.8424→11.9911|17.7599→18.8192|3→4|3.054073→3.054130|
|共有ECS4 worker|11.0322→10.3866|17.4167→14.1318|3→0|3.147238→3.218274|

最終短窓では4 workerの共有ECS平均が約5.9%短く、World4 workerは約1.7%短い。Job準備のscratchとGraphにより約71KB/Tickの割当が増える。逐次経路の時間は改善せず、全経路の速度改善として扱わない。対象外のguardをJob本体から分離し、修正前にあった逐次約0.8KB/Tickの追加割当は最終約57～82bytes/Tick差に縮小した。小さい残差を厳密な一般改善率へ外挿しない。

平均が短い組は共有ECS4 workerが4／4、World4 workerが3／4、逐次の両経路は1／4だった。両並列経路の中央値は微悪化している。8Tick区間のwhole-process CPU平均はWorld4 workerで78.125→109.375ms、共有ECS4 workerで109.375→97.65625ms。OS計測の粒度と全process観測という制約もあり、CPU負荷が全体に減ったとは扱わない。

[初回](../artifacts/physics-coupled-contact-jobs/initial/report.json)の共有ECS4 workerは平均11.3873→12.8493ms、最大21.5542→25.7884msと悪化した。同じ修正前Productの[全セル比較](../artifacts/physics-coupled-contact-jobs/final/report.json)では共有ECS4 worker平均10.9633→10.5526ms、最大16.1522→14.5083msだった。初回と全セル比較は同じinstrumented Productの別runであり、診断の追加を時間差の原因としない。修正前・最終を区別して全結果を残し、好都合なrunだけで一般高速化を認証しない。

最終4 workerの固定32Tickで予算内でも、初回には25ms超があり、逐次最終最大も18.8ms。自然GC、通常tiered、描画／host込み、別の接触配置、長期安定64Hzは未達／未測定。4つのphase区間はタイマー費用付き補助観測とし、重複subphaseを加算しない。現段階は試用向け限定実装として採用する。

## 記録と整理

CoreCLR専用CostProbeの既存`--mode coupled-projection`へ`--preparation-check contact-jobs`を追加した。既存のfactor／contact／body-math診断も維持する。公開物理やNativeAOTへReflectionを追加していない。

```powershell
$env:DOTNET_TieredCompilation = '0'
& .tools/dotnet/dotnet.exe $currentHostDll --mode coupled-projection `
  --before $beforeProductDirectory --after $currentProductDirectory `
  --before-name before40d4218 --after-name contact-preparation-jobs `
  --checkpoint $absoluteOriginalTick64Path --reference $absoluteOriginalPassedReportPath `
  --output $newAbsoluteOutputDirectory --preparation-check contact-jobs
```

pathは絶対path、出力は未作成directory。最小6projectのsource mirrorとlinked混在fixtureを使い、baselineのproduction3fileはGit `40d4218`からrawで復元、新production ContactJobsを除外した。診断sourceはbefore／after同一。Buildは`-c Release -r win-x64 -m:1 -nr:false -p:EnableGameDevelopment=true -p:PublishAot=false -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --artifacts-path <task-private>`。

`product-before.json`／`product-first.json`／`product-current.json`がsourceとDLLの全manifest。完了・入力hashは[completion.json](../artifacts/physics-coupled-contact-jobs/completion.json)、私有Build／mirror／CLI cacheの削除は[cleanup.json](../artifacts/physics-coupled-contact-jobs/cleanup.json)へ記録する。3 reportは全数値と確認結果を保持し、空白だけを圧縮した。[storage.json](../artifacts/physics-coupled-contact-jobs/storage.json)の`JsonElement.DeepEquals`と圧縮前後hashで、先行集計のoriginalSha256も照合できる。共有NuGet／工具と受理済み入力原本は保持する。
