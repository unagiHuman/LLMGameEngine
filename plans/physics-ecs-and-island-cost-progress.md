# ECS候補・保存と数値演算・Island準備の費用削減

2026-10-08。開始点`70bd9d0`、物理用`codex/physics-controller-next`。ユーザーが承認した4工程の実装・必要なCPU確認を完了した。[前工程のTick割当削減](physics-tick-memory-progress.md)を基準に、既存の数値軌道・保存形式・失敗時の元状態保持を維持して費用を減らした。長期計画8／9章、W46の最適化とraw回帰、W47の代表Scenarioに対応する。テスト制作向けのWindows CoreCLR CPU確認であり、安定64Hz・出荷受入とは区別する。

共有ECS／Gameの割当と独立Islandの費用は減った。最終の混在Scene集中短窓ではCPU時間が悪化した経路もあり、一律の時間改善とはしない。安定64Hzは未達。

## 工程順と現在地

|工程|対象|現在地|
|---|---|---|
|1|ECS候補とentity成分コピー|実装・必要なCPU確認済み。未公開候補の一回のStorageコピーでPose同期とStepを処理し、Step結果の現在entity列を公開前の同期照合へ使用|
|2|成功した完全保存byteの再利用|実装・必要なCPU確認済み。完全成功したStorage専有のcanonical bytesを保持し、Session内部encodeへ再利用|
|3|数値演算の費用削減|実装・必要なCPU確認済み。ordinary速度phaseの私有receiptで、同poseの回転／逆慣性と同AngularMomentumの角速度をexact再利用|
|4|Island準備・成分コピーの削減|実装・必要なCPU確認済み。Job候補をIslandの全rigid endpointへ限定し、local Body／JointStateとWorld indexの明示対応を保持|

## 工程1／2の実装と維持する条件

`EcsWorld.ForkStepWithAcceptedUpdates`は`Engine.Physics.Session`だけが使う内部factory。元Worldから独立した未公開候補を一度作り、Pose更新→一般ECS system→pending FIFO→Tick→全検査・完全encodingをその候補で実行する。全工程が成功したときだけ候補WorldとStep結果を返す。公開`SetComponents`／`Step`／`StepJobs`／`Fork`は、それぞれの独立した候補と失敗原子性を維持する。

Pose更新後の完全Storage検査と容量拒否は、従来どおりsystem invocationの列挙・callback前に置く。中間の完全保存生成は、既存`ECSWRL01`の正確なencoded length検査へ置き換える。registry、slot、free list、entity／component、UTF-8 string、pending種別、SHA256の長さを含み、既存4MiB上限と例外の検査順を維持する。最終受理では通常のcanonical encodingを実行する。

allocatorの最小free slot・generation、RNG state／cursor、pendingのFIFO順を保持する。invocation列挙とcallbackの再入guard、contextの期限とworker thread制約、宣言read／writeの検査も維持する。Jobsはwave内の私有system候補を維持し、全active callbackがdrainした後に例外を再throwする。後段ECSの失敗では、Sessionの元Physics／ECS／pending／保存byteを一組のまま保持する。

保存receiptは完全成功した私有Storageの参照とcanonical byte配列に限定する。公開Saveは毎回独立したbyte配列を返し、Forkはimmutable bytesだけを共有してmutable Storageをコピーする。未公開候補を変更する前には継承receiptを無効化し、失敗候補を返さない。外部Loadの全検査・canonical照合と、Restoreのregistry／seed照合を維持する。

Sessionは返却前の`EcsStepResult.Entities`を、そのTickのPhysics pose・entity・protected成分の照合だけに使用する。公開後に可変配列をreceiptとして保持しない。一般ECS callbackへmutableな私有WorldやStorageを渡さない。schema／contract fingerprint、641／642／643の数値契約・残差上限、外側の完全pair保存形式は変更しない。

## 工程3／4の実装と維持する条件

Body演算はordinary速度phaseの私有scopeで、同一Definition／pose／immutable Geometry参照・候補flagの成功した回転`R`、transpose`Rt`、Body逆慣性`I`を保持する。角速度には完全なAngularMomentum一致も必要とする。`R.Transform(I.Transform(Rt.Transform(vector)))`の3回のTransform・原operand順・checked overflow・RNEを維持し、world tensorへの再結合や角速度の増分近似は行わない。receiptは純演算の成功だけを示し、Body検査を省かない。失敗した準備／角速度を採用せず、workerごとのscope終了でclear・復元する。disabledなnested scopeは外側receiptを一時遮断する。Legacy比較policy、geometry無しのBody、CCD／Controller／高度Jointなど準備の対象外は従来経路を維持する。

Island候補には明示した`worldToLocal`対応表を伴わせ、未収録indexは`-1`として`DYNAMICS_ISLAND_CLOSURE`で拒否する。動的ownerだけでなく、接触／Jointの全rigid endpointを含める。複数Islandが使うStatic／KinematicのBody値も各Jobへ私有コピーし、Plane／Mesh proxyの合成は従来のReadを維持する。候補Bodyは元Worldのcanonical ID順、接触／Joint rowも従来順を保つ。

local JointStateはlocal rowから元のworld Joint indexへ対応させる。shape mode、World全Jointに依存する反復再利用、Sleep／CCD／Meshなど位置Jobの採用条件は、縮小した候補の長さや局所rowから再判定しない。全Jobをdrainした後、各Islandが所有する動的Body・JointState・接触rowだけを安定順でmergeする。Worldのindex表をworker用に書き換えず、途中失敗で部分結果を公開しない。

## 必要なCPU確認

Windows x64、CoreCLR10.0.12 Release。変更境界に必要なfocused確認を実行した。公開配列のowner隔離、保存receiptの更新・Fork分離、RNG／FIFO／allocatorを変更した失敗後の再試行、同schedulerの再利用を含む。

|確認|結果と範囲|
|---|---|
|[一般ECS](../artifacts/ragdoll-ecs-solver-followup/ecs-focused/report.json)／[Jobs](../artifacts/ragdoll-ecs-solver-followup/jobs-focused.json)|各358／199確認passed。保存独立性・cache更新と既存callback／Jobs契約を確認|
|[Body演算](../artifacts/ragdoll-ecs-solver-followup/math-focused/report.json)|15安全確認と既存4World各16Tick passed。依存変更・失敗非採用・nested／worker寿命と、全State／event一致を確認|
|[Island](../artifacts/ragdoll-ecs-solver-followup/island-focused.json)|642確認passed（既存560＋共有移動床82）。旧7Sceneの計56Tick／State・event計112hashが原本と一致。共有Static／Kinematic、local JointState、失敗drain・retryを含む|
|[最終128Tick混在Scene](../artifacts/ragdoll-ecs-solver-followup/scene-final/report.json)|772確認passed。逐次／4worker／再開、元pair保持、実pending投入を含む。元の全128Tick State／event hashと保存が一致し、反復536／Tick最大11、fallback0を維持|
|[最終接触集中短窓](../artifacts/ragdoll-ecs-solver-followup/after/report.json)|229確認passed。Tick90からraw World／共有ECS／Gameの6routeを確認。全数値pairとeventを原本へ照合し、Game eventは対象外|
|[旧641](../artifacts/ragdoll-ecs-solver-followup/old641/report.json)／[旧642](../artifacts/ragdoll-ecs-solver-followup/old642/report.json)|各175確認passed。既存checkpointからの6routeが原本と一致|
|[既存Joint18 CCD再開](../artifacts/ragdoll-ecs-solver-followup/legacy-ccd/report.json)|再開1確認passed。原本との全event payload／最終Worldのbyte比較2確認一致。新TOI配置・CCD拡張の確認ではない|

工程1／2の中間[混在Scene](../artifacts/ragdoll-ecs-solver-followup/scene-ecs-stage/report.json)も772確認、[集中短窓](../artifacts/ragdoll-ecs-solver-followup/ecs-stage/report.json)と[Body演算段階の短窓](../artifacts/ragdoll-ecs-solver-followup/math-stage/report.json)も各229確認passed。中間結果と最終結果を区別して保持する。

## 混在Scene集中短窓の最終結果

[変更前](../artifacts/ragdoll-ecs-solver-followup/before/report.json)と[全4工程後](../artifacts/ragdoll-ecs-solver-followup/after/report.json)は、同じ受理済みTick90入力、`DOTNET_TieredCompilation=0`、warm91～92／timed93～100の短窓。Stepに内部transaction・検査・encodingを含み、外部Save／event encoding・hash／disk／GPUは時間外。割当は全threadのmanaged bytesで、MBは10進。常駐量・GC停止時間・描画込み時間の測定ではない。

|経路|中央値ms：前→後|最大ms：前→後|割当MB/Tick：前→後|
|---|---:|---:|---:|
|World逐次|11.53535→12.03530|16.1877→17.9047|1.561291→1.597291|
|共有ECS逐次|11.24740→15.68755|17.3108→26.3735|3.895719→3.078511|
|Game逐次|12.30665→11.25735|16.5572→15.8989|4.135182→3.317959|
|World 4worker|9.46425→10.77985|15.0519→19.8403|1.691240→1.672728|
|共有ECS 4worker|10.97505→16.76635|16.6256→24.2609|4.042019→3.170700|
|Game 4worker|14.88015→14.99830|20.5590→18.7778|4.281451→3.409716|

共有ECS／Gameの4worker割当は約0.87MB/Tick減った。工程1／2だけの中間値は共有ECS3.188876／Game3.428228MB/Tickで、全4工程後の値と区別する。最終の共有ECS時間は逐次／4workerとも悪化し、raw World逐次割当も増えた。単一短窓ではhost scheduling／JIT／GCの影響を分離していないため、割当削減を一律のCPU時間改善や安定64Hzの達成としない。

## 独立Islandの比較

[縮小前](../artifacts/ragdoll-ecs-solver-followup/island-before.json)と[縮小後](../artifacts/ragdoll-ecs-solver-followup/island-after.json)は、同じBody演算kernelを含むProductで、64個の独立Box床Island・warm2＋timed8を比較した。両runのworker1／2／4のState／event一致は各6確認passed。開始点`70bd9d0`からの全4工程比較とは別の、Island候補縮小だけの比較である。

|4worker|縮小前|縮小後|
|---|---:|---:|
|中央値ms|13.57455|8.19720|
|最大ms|16.8514|8.7037|
|割当MB/Tick|23.533827|3.466312|

独立した小Islandでは全World候補の反復コピーを減らす効果が出た。8Tickの短窓であり、共有ラグドールの大きな一Island・通常Scene・描画込み時間へこの比率を適用しない。

## 通常Sceneと整理・残務

[最終通常Scene](../artifacts/ragdoll-ecs-solver-followup/scene-final/report.json)は`DOTNET_TieredCompilation=1`、初期32Tickを除いたTick33～128の96Tick。逐次中央値7.4897／最大35.7664ms、4worker中央値7.8804／最大23.2261msを観測した。15.625msを超えるTickが残り、安定64Hzは未達。固定JITの集中短窓と通常tieredの結果を合算しない。

本工程の実装・必要な検証・記録・生成cache整理を完了した。[比較](../artifacts/ragdoll-ecs-solver-followup/comparison.json)／[sourceと入力](../artifacts/ragdoll-ecs-solver-followup/source.json)／[実行Product](../artifacts/ragdoll-ecs-solver-followup/products-after.json)／[完了記録](../artifacts/ragdoll-ecs-solver-followup/completion.json)を保持する。[整理記録](../artifacts/ragdoll-ecs-solver-followup/cleanup.json)の892file／214,378,738bytesを削除し、24個の小さいJSON、計475,232bytesを残した。解決済み絶対pathが本工程内にあることと、全祖先・子孫にreparse pointがないことを確認した。受理原本・共有工具・NuGet共有packageは維持する。

GPU／Console可視／Native／SDK配布／他Target／長期運転は今回追加実行していない。任意rig・複数ragdoll・実get-up、CoupledとCCD／Sleep／高度Jointの合成、描画・hostを含む安定64Hzは別工程として残る。
