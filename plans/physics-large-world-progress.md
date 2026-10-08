# 数千Body対応の進捗

2026-10-09。ユーザーの「計画を順番に実行」により[実装計画](physics-large-world-plan.md)の順で開始した。実装checkoutは `artifacts/physics-next/worktree`、branchは `codex/physics-controller-next`。描画の別checkoutへ切り替えない。

|工程|現在地|残る作業|
|---:|---|---|
|0|Test256の基準観測・所有／保存境界の整理済み|大規模profileの最終byte予算は4のcodec実装時に実測照合|
|1|batch受付、私有Fork、Pose一括同期、一般Mutableの遅延保存、限定Tick0生成を実装・短時間確認済み|進行中の一般生成／削除・混在FIFOのjournal集約|
|2|次の実装対象|ECS component page、compact Step、Body page所有／dense adapter|
|3～7|未着手|空間検索→明示容量→Sleep／Island→密なSolver／CCD→制作接続|

## 初回の変更と証拠

[公開契約](../spec/physics-mutable-batch-v1.md)。旧production commitは `2042da8`。raw Git archiveを使い、改行を含むsource bytesを保持した6project最小Release CoreCLR build。旧／新とも警告0・error0。初回baselineと最終比較は異なるrunとして保持する。比較の診断sourceは両productで同一。

環境はWindows x64、CoreCLR10.0.12、論理processor16、seed `0x5363616c65`。疎Sphere、独立Box床接触、Sleep Sphereの64／255 BodyにPlane1を加え、ECS数は65／256。各blockでwarm2／測定4Tick、逐次12cellと255 Box Sessionの4worker1cellをAB／BAの2組で観測した。計測区間はStepだけ、完全保存／event照合は外。測定外の保存が後のGCへ影響する可能性と、coordinator以外の割当を含まない範囲を保持する。

完全状態の確認は6fixtureの初期canonical、6TickのSession／Physics／event、rawとの毎Tick一致、Tick3からの再開suffix、64疎配置の逐次／4worker一致。focusedは旧25／新52確認、拒否は旧7／新14case。失敗fixtureはsystemでの遅い拒否・Job drain・RNG／FIFO保持、古いhandle、途中参照、CCD prefix、最初のdiagnostic、入力と公開arrayの所有、batch容量を含む。64件burstの保留・実行後・eventの6SHAは旧単体列／新単体列／新batchで一致した。床255の4worker測定では全sampleでvelocity Island Jobs1,020を実採用した。

## 短い性能比較

平均ms/Tick。各cell各product8測定Tickであり、p95／p99や長期64Hzの認証ではない。MBは10進coordinator割当。

|Scene・Session|旧平均→新平均ms|旧→新MB/Tick|
|---|---:|---:|
|疎Sphere64|4.850→1.075|7.434→1.520|
|疎Sphere255|50.944→5.378|65.789→6.159|
|Sleep Sphere64|5.998→1.914|11.122→5.104|
|Sleep Sphere255|50.610→10.662|79.618→19.611|
|独立Box床64・逐次|24.932→27.181|15.744→9.230|
|独立Box床255・逐次|129.532→81.952|98.603→36.587|
|独立Box床255・4worker|127.709→72.520|117.182→55.162|

64 Boxの時間は悪化し、新側最大49.830msを保持する。数値kernelを変えないrawの時間にも変動があり、疎255の2.663→2.391ms、床255の78.778→80.461ms、Sleep255の5.415→5.570ms。Session改善率をkernel改善へ転記しない。

旧Pose同期だけを私有ECS上で再現した独立観測では、疎255で35.452ms・25.462MB。reflection呼出費用を含み、Step phaseの厳密な分解ではない。旧Session Save／Loadと子ECS／Physicsの観測は包含するため合計しない。

64件生成burstの旧単体受付は8.048～8.531ms、実行Step24.517～25.130ms。新単体受付3.440～3.486ms、実行2.372～2.390ms。新batchは受付1.661ms・実行2.160ms。削除受付は旧76.938～107.374ms、新単体4.345～4.374ms、新batch0.132ms。削除実行は旧23.400～34.226ms、新単体18.668～18.716ms、新batch18.357msで、構造境界ごとの再構築が残る。受付だけの高速化で大量削除完了とはしない。

## 数千Bodyの容量見積りと境界

現行flat Worldは基本175bytes、Geometry無しBody147、Plane36、persistent contact128、Trigger8、filter13、disabled pair8、material binding36、kinematic target60bytes。これらにはProfile固有header・Sleep・Joint／Mesh／Geometry資産が追加される。Sphere／Box4,096 Bodyの素のBody列は602,112bytes。65,536 contactは8,388,608bytesで、現行World8MiBだけではBodyと合わせて入らない。pair262,144を保存するなら2,097,152bytesも別に必要で、全対数の常設表は採用しない。

工程4で新profile専用のWorld／ECS／Session／Game／checkpoint／wire予算を実装する。初回対象はSphere／Box、Joint64・資産上限は既存維持とし、16MiB Worldを下限候補とする。これは完全形状全組合せを収容する保証ではない。全childと外側envelopeの実長・一括pending・Save／Load中の複製peakを照合してから確定する。既存64／Test256の8MiB World、4MiB ECS、16MiB Session／Game、64MiB checkpoint、66MiB wire、512KiB metadataは維持する。

## 次の順序と整理

まずcomponentのpage所有と同値Pose書込の省略、完全Entity出力を必須にしない明示Stepを実装する。Body側は受理pageと既存dense Solverのadapterを分け、Fork独立性・dirty page・Job完了・Save順を維持する。その後、空間indexへ進む。進行中の一般構造journalはTrigger／warm／wakeの各境界を保持して拡張する。

原本は `artifacts/physics-large-world/stage1/` の小さいJSON6個、約253KB。GPU／Console／SDK／Native全suiteは今回実行していない。最小確認後にtask専用source mirror・Build・CLI cacheの757file・29,103,044bytesを削除した。共有工具・package cacheは維持し、結果とsource／product hashだけを残す。
