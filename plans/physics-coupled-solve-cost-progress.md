# Coupled位置補正の疎走査・初回解の再利用

2026-10-08。ユーザーが指定した[前工程の改善候補](physics-cost-diagnosis-progress.md)2点を、物理専用`codex/physics-controller-next`の`94ff129`から実装した。長期計画8／9章、W46の性能・raw回帰、W47の代表Scenarioに対応する。既存643の固定小数点演算順、残差上限、保存・再開結果を維持する最適化で、Solver modeや公開契約・fingerprintを追加していない。

## 変更と寿命

`CoupledFactor.TrySolve`のforward／backwardは、symbolic patternに存在する列を昇順に列挙する。既存`CoupledSymbolicMemo`のBody topologyとともにforward offsets／columns、backward offsets／rowsを保持し、不要な全列走査を省く。numeric `lower==0`の判定と、実際に計算するscalar項の元順序・checked／RNEは維持する。factor化・permutation・pivot・完全metricの残差検査は変更していない。完全denseなpatternでは追加index配列を作らず従来の直接昇順loopを使う。memoは位置operation私有・既存最大16件のまま、数値状態やWorld ownerを保持しない。

`TryCreate`で成功確認した`-row.ErrorRaw`の解を、直後の最初の`CorrectJoints`で一度だけ消費する。再利用前も既存のworkspace世代・Body ID検査とchecked RHS生成を実行する。別RHSの`SolveRows`、直接の`TrySolve`、reusable factorの再準備では失効する。Solveのsize拒否・overflow・残差失敗より前にfactorの私有`SolveGeneration`を更新し、上書きされたscratchを使わない。初回Correctionの入口でreceiptを消費するため、Apply／guard失敗後のretryも元のSolveを実行する。

stampは一つの有限Stepに属するderived uintで、boundedなphase／反復数の範囲はwrapへ達しない。Workspace slotが再使用された古いProjectionは、従来の世代guardで拒否する。追加コピーやsnapshotの数値cacheはない。旧32row inverse経路は初回receiptを持たず、従来の演算を使う。位置Job化やBodyの書込順変更、近似・反復打切りの緩和は行っていない。

## 必要な確認

Windows x64、SDK10.0.401／CoreCLR10.0.12 Release、Build警告0／error0。[実測・確認原本](../artifacts/physics-coupled-solve-cost/paired/report.json)。今回は変更境界のfocused確認と既存混在Sceneを実行し、全旧mode・GPU・Game／Console・Native・SDK・CI・長期運転を追加実行していない。

|確認|結果と範囲|
|---|---|
|疎Solve／初回解の境界|54確認passed。旧dense scalar Solve＋独立BigInteger RNE residual oracleとの全raw／例外一致。疎chain／branch・非自明permutation、dense・numeric zero、signed／halfway、size／overflow／retry、factor再準備、初回一回消費・別RHS・失敗Solve・古いworkspace・Apply guard失敗後のretryを含む|
|混在643の128Tick|初期Sceneから逐次128／4worker128、Tick64保存から64Tick再開。完全pair／eventそれぞれ計320比較passed、元のpassed reportの全128Tick State／event hashを維持。位置反復合計536／最大11／fallback0も同じ|
|同順の集中短窓|32clean区間＋内部phase4区間passed。実測288Tickのevent、終端Physics36組・完全pair16組を直接照合。準備26Tickと別非計測companion10Tickは元の完全pair／eventへ照合。clean測定の中間stateを直接取得したとは扱わない|
|World 4workerだけの再比較|同じEngine DLLを使う8clean区間passed。追加64Tickの実eventと終端Physics8組を直接照合し、元のaccepted Tick90も保持。focused／128Tickを再実行せず、この経路だけ確認|

残差失敗のfixtureは明示したprivate metric fault injectionであり、有効World入力の一般品質を証明する試験ではない。private Apply失敗時のpose保持を確認したが、World全体のfailure atomicityを新しく全面検証したとは扱わない。

## 主比較

前`94ff129`と改善版を独立ALCの同一hostに置き、元のTick64から受理済みTick90を再構築する。warm91～92／timed93～100、typed StepだけのWall、setup／warm後のGCを揃えた制御条件、AB／BA／BA／ABの4組を使う。区間後にevent・終端を照合し、外部Save／hash／JSONは時間外。`DOTNET_TieredCompilation=0`、Server GC=false。試遊の自然GC・描画込みlatencyと区別する。

各セル32Tickの平均ms／最大msと、全thread managed割当を示す。MBは10進。以前の別run・単発中央値や通常tiered Sceneとの改善率を合算しない。

|経路|平均ms：前→後|最大ms：前→後|速い組|割当MB/Tick：前→後|
|---|---:|---:|---:|---:|
|World逐次|11.0226→10.3595|19.0899→15.4608|4／4|1.597476→1.602836|
|World 4worker|10.0306→10.3207|14.7678→17.3113|2／4|1.672923→1.678252|
|共有ECS逐次|12.2005→11.6541|21.8084→16.3596|4／4|3.078922→3.084272|
|共有ECS 4worker|11.5597→11.1564|17.1503→16.1578|4／4|3.170698→3.176051|

共有ECSの平均は逐次約0.546ms、4worker約0.403ms短く、各4組とも改善方向。World逐次の平均改善には旧側の外れ値を含む。疎index保持により割当は約5.33～5.36KB/Tick増えており、割当削減とは呼ばない。

主比較のWorld 4workerは平均で悪化した。その4組のProcess CPUはすべて減少または同じだったが、CPUはWindowsで約15.625ms単位のwhole-process観測であり、実際の計算量・OS待ちの特定には使えない。GC pause0の外れ値もあるため、GCや特定の待ちへ断定しない。

この懸念に限って[World 4workerの追加4組](../artifacts/physics-coupled-solve-cost/repeat-raw4/report.json)を実行した。平均10.5217→10.1810ms、最大15.8051→15.1338ms、15.625ms超3→0／32Tick、区間CPU平均は両85.9375ms。初回と再比較で差の符号が逆転しているため、World 4workerの安定した速度改善・回帰のどちらも断定しない。主比較と再比較は別のrunとして保持し、好都合な方だけを採用しない。

内部phaseを有効にした単発観測では、平均Correctionが逐次2.3920→2.2484ms、4worker2.3045→2.1393ms。タイマー自身の費用と外乱があり、各1区間の補助観測に限定する。subphaseを加算して総時間を作らない。反復数は変わらず、今回は重複走査・Solveだけを減らした。

## 再現・記録と整理

`Engine.Physics.CostProbe`の`--mode coupled-projection`は旧／新2productから主32区間＋phase4区間を作り、新側だけでfocused／128Tick continuationを確認する。Body mathのprivate opt-out hookは不要で、productionへ環境flagを加えない。失敗時もロード済みrunnerをCloseする。

```powershell
$env:DOTNET_TieredCompilation = '0'
& .tools/dotnet/dotnet.exe $afterHostDll --mode coupled-projection `
  --before $beforeProductDirectory --after $afterProductDirectory `
  --checkpoint $absoluteOriginalTick64Path --reference $absoluteOriginalPassedReportPath --output $newAbsoluteOutputDirectory
# 既存確認が通った同Productで、懸念のある一経路だけ再比較する場合
# 上の引数に --cell raw-world:4 を追加。全Scene／focused／phaseは再実行しない。
```

引数は絶対path、出力先は未作成directory。既定の旧100区間の診断経路も維持する。Reflection／ALCを使うためdiagnostic hostはCoreCLR専用で、公開物理API・NativeAOT実行にreflectionを加えていない。

主比較の[source前](../artifacts/physics-coupled-solve-cost/source-before-primary.json)／[source後](../artifacts/physics-coupled-solve-cost/source-after-primary.json)／[Product](../artifacts/physics-coupled-solve-cost/products-primary.json)、[再比較Product・最終診断source・受理入力](../artifacts/physics-coupled-solve-cost/repeat-products-and-inputs.json)を保持する。再比較で変更したのはhostのcell選択だけで、前／後それぞれの5Engine DLL hashは主比較と一致する。全runtime依存のfreeze・全Targetの受入ではない。

本工程の実装・必要な確認・記録を完了した。[独立集計](../artifacts/physics-coupled-solve-cost/analysis.json)／[完了記録](../artifacts/physics-coupled-solve-cost/completion.json)を保持する。[整理記録](../artifacts/physics-coupled-solve-cost/cleanup.json)の私有source mirror・Build／restore／CLI cache計731file／27,173,393bytesを削除し、受理原本と10個の小さいJSON、計約452KBを残した。解決済み絶対pathがtask内であること、全祖先・子孫にreparse pointがないこと、runner回収と対象消滅を確認した。[空白圧縮](../artifacts/physics-coupled-solve-cost/storage.json)は`JsonElement.DeepEquals`で全値一致を確認した。共有工具・NuGet packageを維持する。共有ECSの短窓最大16.3596／16.1578msは15.625msを超えるため、長期安定64Hz・描画／hostを含む性能受入は未達のまま。
