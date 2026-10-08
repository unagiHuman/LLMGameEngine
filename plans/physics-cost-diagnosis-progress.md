# 物理の時間悪化の切り分けと次の改善先

2026-10-08。ユーザーの「悪化する原因を突き止めて改善を検討」に対応する。物理専用`codex/physics-controller-next`の`92460ac`を調査し、[前工程](physics-ecs-and-island-cost-progress.md)で見えた接触集中短窓の悪化を、変更前`70bd9d0`と再比較した。長期計画8／9章、W46の性能・raw回帰とW47の代表Scenarioに対応する。今回の変更はCoreCLR専用の診断コードと記録で、物理kernel・保存形式・Solver modeは変更していない。

この時点で選定した位置Solveの2候補は、後続ユーザー依頼で[疎走査・初回解の再利用](physics-coupled-solve-cost-progress.md)として実装・必要な確認を完了した。以下の「未実装」「候補」は本調査時点の記録である。

## 結論と帰属の限界

前回の共有ECSだけの約4～6ms悪化は、実行順を揃えた今回の比較では再現しなかった。4経路すべてで、現行の8Tick平均は4組とも変更前より短い。前回の単発短窓を実装回帰の証拠として扱わず、現行のECS候補・保存・Island最適化を維持する。

旧測定は固定順の6経路、warm2＋timed8で、各Tick後にPhysicsの公開Fork／Save・event encoding・hash・完全pair照合を実行していた。時間外の処理も次Tickのheap状態に影響し、短窓の実行順とhost負荷も揃っていなかった。今回、その外部観測を区間後へ移し、順番をAB／BA／BA／ABとしてGC・CPUを観測できる診断経路を追加した。**前回にはGC・CPU・schedulerの記録がないため、当時の特定の停止原因は断定できない。** 大幅な悪化の再現性がないことと、測定条件の不足を確認した、という結論である。

本来の重い区間は残る。Tick93～100の位置反復は`5,6,8,8,11,4,4,4`で、Tick97は11反復となる。Jointと接触の位置連成は4workerでも`JointPosition`の逐次経路を使い、位置Island jobは0。Body mathの追加cacheは速度phaseだけを対象とするため、この位置連成の主費用を直接短縮しない。

## 必要な比較の条件

[実測原本](../artifacts/physics-cost-diagnosis/paired/report.json)。Windows x64、SDK10.0.401／CoreCLR10.0.12 Release、`DOTNET_TieredCompilation=0`、Server GC=false。元の受理済みTick64の完全pairからTick90を再構築し、各区間は独立してwarm91～92、timed93～100とする。raw Worldと共有ECSの逐次／4workerだけを比較した。Game・描画・Console・GPU・Native・SDK・長期運転は追加実行していない。

同一host内の独立したAssemblyLoadContextで変更前／現行／Body math無効をロードした。現行Productは`92460ac`の必要な5エンジンprojectと診断projectから作り、**作業私有sourceだけ**に`RigidBodyMathPreparation.Begin`選択用の環境flagを追加した。callerのJoint準備や既存Legacy policyは変えず、同じcandidate binaryの別ALCで有効／無効を固定する。初期化後の実flag値false／trueも原本へ記録した。production sourceへこのflagは追加していない。source・実行DLL・入力hashは[source一覧](../artifacts/physics-cost-diagnosis/before-source.json)／[現行私有source](../artifacts/physics-cost-diagnosis/after-source.json)／[診断・入力](../artifacts/physics-cost-diagnosis/probe-source-and-inputs.json)／[Product](../artifacts/physics-cost-diagnosis/products.json)を参照する。

主比較はsetup・warm終了後にGCを揃えてから、StepだけのWallを測る。これはheapを制御した診断であり、試遊のGC停止を消す運用ではない。自然GCの2組、旧外部観測有無の2組、内部phaseを有効にした単発観測を別に記録し、主比較へ混ぜない。計100区間・800測定Tickで、全旧回帰の再実行ではない。内部phaseのタイマーにも観測費用がある。

各Productの準備26Tickと別の非計測companion10Tickは、元のpassed reportの全pair／eventへ照合した。**実測区間の8eventと終端Worldは直接照合し、Sessionは終端の完全pairも照合した。** clean測定中の各中間stateは取得していない。旧外部観測を有効にした区間だけは各中間stateも直接照合する。別replayの確認を実測中間stateの直接確認と呼ばない。

## 同順比較の結果

各セル4組・32Tick。表は8Tick区間の平均を4組で平均したms/Tickで、前工程の単発中央値とは集計方法が異なる。割当は区間の全thread managed bytes、MBは10進。Step内のtransaction・検査・encodingを含み、区間後の保存・hash・JSONは除く。

|経路|平均ms：変更前→現行|現行が速い組|割当MB/Tick：変更前→現行|
|---|---:|---:|---:|
|World逐次|11.2389→10.8730|4／4|1.561411→1.597411|
|World 4worker|10.5615→10.4346|4／4|1.691330→1.672848|
|共有ECS逐次|13.0225→12.0438|4／4|3.896086→3.078838|
|共有ECS 4worker|12.0718→11.2967|4／4|4.042346→3.170635|

最大は現行の共有ECS逐次17.1878／4worker15.8075ms。短い制御条件でも15.625msを超え、安定64Hzの証明にはならない。主比較の共有ECSのProcess CPU平均も、区間あたり105.46875→97.65625ms（逐次）、136.71875→97.65625ms（4worker）で、大幅な現行回帰を支持しない。ただしCPU値はWindowsの粗いwhole-process観測で、複数ALC／全threadを含む。Tick別CPUや個別workerの待機時間として扱わない。

## cache・GC・外部観測の切り分け

Body mathの無効→有効だけを比較した4組の平均は、World逐次11.3682→10.9747ms、World 4worker10.5028→10.5017ms、共有ECS逐次12.6202→12.1725ms、共有ECS 4worker11.5567→11.3499ms。速い組は各4／2／3／4。全thread割当は有効時に逐次約36KB、4worker約38KB/Tick増えるが、無効化による速度改善は確認できない。cacheの検索・完全pose比較・配列生成には費用がある一方、角速度のexact再利用にも利益がある。混在Sceneでの大幅悪化の原因として削除する根拠はない。

旧外部観測を戻すと、共有ECSで約229KB/Tickを追加で割り当て、Step平均は逐次11.2819→11.8316ms、4worker13.6775→14.3304msとなった。観測の直接処理はStep時間外でも間接影響が出る。ただし2組だけでhost変動もあり、この約0.55／0.65msを前回の約4～6ms悪化の原因全体としない。

自然GC条件の旧実装4worker Sessionに30.3msのTickが出たが、そのTickのGC pauseは0.387ms、別の28.8036ms TickはGC pause0だった。現行の外部観測区間でも29.8824ms／GC pause0の外れ値が出た。**GCだけでは数十msの外れ値を説明できない。** OSの実行配分・CPU状態・worker待ち等の外乱は候補として残る。今回のwhole-process CPUとWallだけで特定のOS待ちに帰属しない。複数ALC共有GC、event配列の区間内保持、自然条件が主比較の後に実行される点も旧runと異なる。

phase有効の現行単発観測では、平均位置6.8248／6.8120ms、速度4.9236／4.4931ms（逐次／4worker）。位置側の観測はJoint約1.82／1.70ms、Correction約2.89／2.88msで、位置連成を次の優先対象とする。subphaseは重複し得るため加算して総時間を作らず、単発差から改善率を主張しない。

## 改善の選定と再現入口

1. **計測を改善済み**：`src/Engine.Physics.CostProbe`のtyped Stepだけの短窓、区間後照合、順序交換、GC／CPU観測を原因調査に使う。試遊にはGC強制・phase timingを入れない。前回の単発短窓は履歴として維持する。
2. **次の物理改善は位置連成の準備とCorrection**：まず[`CoupledFactor.TrySolve`](../src/Engine.Physics/RigidShapeJointProjection.Coupled64.cs)のforward／backward全列走査を、既存のimmutable symbolic patternから作る昇順のindex列へ置き換える案。数値0の判定と同じscalar項・順序、checked／RNE・残差検査を保持する。接触ごとの`ProjectContact`から呼ばれるためCorrectionの費用へ作用する。次は[`TryCreate`／`CorrectJoints`](../src/Engine.Physics/RigidShapeJointProjection.cs)で、成功確認した直後に同じ`-row.ErrorRaw`を再度Solveする重複を、一つのProjection／generationの最初の一回だけ再利用する案。別RHSによるscratch上書き前に失効する必要がある。どちらも未実装・効果未測定で、既存643の全state／eventを維持する短い候補比較を先に行う。pose依存の行列を反復間で無条件に再利用せず、Joint位置を単に並列化してBodyの書込順を変えない。
3. **Body mathの配列再利用は後優先**：Step私有workspaceでphaseの配列を再使用し、phase終了でreceiptをclearする案。削減見込みは約36～38KB/Tickであり、位置の数msより小さい。nested／worker隔離と失敗非採用を維持する必要がある。cache削除やGC強制を性能修正として採用しない。

再現には物理checkoutで6projectだけをRelease buildし、変更前70bd9d0と現行92460acの独立productを用意する。既存共有`.tools/dotnet`とNuGet packageを使い、`--artifacts-path`／`DOTNET_CLI_HOME`をtask私有領域へ向ける。candidateの私有hookの正確な文は上記診断・入力JSONへ保存した。hostはhook実値が合わない候補を拒否する。

```powershell
$env:DOTNET_TieredCompilation = '0'
& .tools/dotnet/dotnet.exe $afterHostDll --before $beforeProductDirectory --after $afterProductDirectory `
  --checkpoint $absoluteOriginalTick64Path --reference $absoluteOriginalPassedReportPath --output $newAbsoluteOutputDirectory
```

各引数は絶対path、出力先は未作成directory。診断hostにはC# reflection／ALCを使うためCoreCLR専用で、NativeAOT・SDK公開契約には含めない。測定code・buildの警告／errorは0で、100区間の数値照合はpassed。[独立集計](../artifacts/physics-cost-diagnosis/agent-analysis.json)／[完了記録](../artifacts/physics-cost-diagnosis/completion.json)を保持する。

[生成cache整理](../artifacts/physics-cost-diagnosis/cleanup.json)では、本工程私有のsource mirror・build／restore／CLI cache計729file／108directoryを削除した。解決済み絶対pathがtask内であること、全祖先・子孫にreparse pointがないこと、workerのClose・対象消滅を確認した。削除byte合計は正しく取得できなかったため数値を主張しない。実測reportは[値を変えない空白圧縮](../artifacts/physics-cost-diagnosis/storage.json)で1,060,761→700,224bytesに整理し、`JsonElement.DeepEquals`で一致を確認した。最終9JSON計789,724bytesと受理原本を保持し、共有工具・NuGet packageは維持する。正式な性能改善率・長期安定64Hz・Game／Lab／Console全経路の時間受入は別工程として残る。
