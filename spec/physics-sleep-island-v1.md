# 大規模WorldのSleep・Island契約

2026-10-09。明示Test1024／Test4096の独立Island準備と、flat Scale Worldの限定全Sleep処理を改善する。権威ある数値、固定Tick、旧codec・容量・拒否条件を維持する。実測と確認の現在地は[進捗](../plans/physics-large-world-progress.md)へ記録する。

## 全Sleepの受理証明

Test256／Test1024／Test4096、Sleepあり、Sphere／Boxの単純形状とPlaneの限定構成を対象とする。正常Stepが全数値・最終残差・Activity・Triggerを検査して受理し、全DynamicがQuietTicks上限までSleep、速度・角運動量0、warm cache0の場合にだけ私有証明を発行する。Joint、kinematic、CCD、Mesh、安定化、JointTypes／JP64、Controller政策・回復経路は対象外。

証明はexact owner、失効token、immutable Body page、Tick、Settings／profile、Sleep・Joint・cache・Trigger・terrain・material・filter・pending targetの私有所有へ束縛する。受理Bodyの配列参照やTickだけを証明にしない。公開Forkは正常な受理状態からのみ再束縛して継承する。内部編集候補は継承せず、Body受理、Restore、target変更で失効する。外部Load、初期constructor、公開SaveによってStepの証明を発行しない。

入力列の取得・件数・ID・Dynamic対象・外力とoffsetの全検査、およびTick上限は従来どおり先に検査する。wrench／impulseが1件でもあれば通常経路へ戻る。StepJobsは仕事が0件でもschedulerの寿命、busy、worker内再入を検査する。

証明が一致する空入力TickではBody／Sleep／warm／geometryを保持し、Tickを一つ進めて旧順のTrigger Stayを返す。完全結果と次の証明を用意してから公開し、数値積分・Solver・dense Body detachを省く。Query用proxyは維持する。公開`LastIdleTickSkipped`とBody page統計で実採用を観測でき、これらはSave外の診断値である。

## 正確な保存長

内部`MeasureSnapshotLength`が通常の完全payload writerによる検査と正確な長測定に成功した場合、その長を上記の所有証明へ束縛できる。その後の全Sleep Tickでは固定幅Tick以外の保存値が変わらないため、同じ長と上限を再利用する。測定済み長のないowner、Load／Restore／編集後、通常Step後は従来の完全writerで測る。`LastSnapshotLengthReused`で採用を観測する。

公開Saveは従来の全意味検査・容量検査・完全byte列・SHA生成を維持し、この内部省略を使用しない。外部Loadも完全canonical検査を維持する。未保存状態のForkと途中失敗で、受理原本・保留入力・RNG・証明を変更しない。

## Islandの仕事量

各IslandのBody scratchは、そのDynamicと拘束が参照するrigid endpointだけを集める。world indexを昇順に並べ、BinarySearchでlocal indexへ対応付ける。各IslandごとのWorld全長map初期化・全World列走査を除き、元のBody ID順を保つ。Plane／Meshは従来の合成proxyを読み、共有Staticは私有copyとして読む。coordinatorはDynamicの数値と担当拘束行だけを旧Island順でmergeする。

Test1024／Test4096の16以上の独立Islandは、最大worker数の連続区間Jobへまとめる。区間内は旧Island順で実行し、区間の最初の失敗とschedulerの最小Job IDで、元の最小失敗Islandを選ぶ。全区間の完了後にだけmergeする。16未満と旧profileは元の各Island Job方式を維持する。

`LastSolverJobStatistics.VelocityIslandJobs`／`PositionIslandJobs`は処理した論理Island作業数を維持する。新`VelocityJobRanges`／`PositionJobRanges`は実際にscheduleしたJob数を示す。`MaxIslandCount`をJob数と取り違えない。

## 部分activeと限界

大規模WorldでJointがなく、完全接触検査の結果が空の場合、Activityの位置反復は候補を変更しないため、その反復のIsland別処理を省く。接触があれば従来の各Island順へ戻り、先行Islandの補正後のgeometryを再計算する。Sleep graph、分裂・合流・wake、最終残差の全検査は維持する。

部分activeでは全Bodyのdense copy、数値検査、Sleep graph、全体の保存整合・ECS mirrorなどがまだ残る。全Sleepの短縮を、active数だけに比例する一般Solverや接触集中時の高速化の証明にはしない。Joint／CCD／Controllerの大規模化、密な接触、Game／Lab／Console／SDK接続と長時間の64Hzは別の受入である。
