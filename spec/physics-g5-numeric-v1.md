# G5に向けた初回numeric検証 v1

2026-10-06、順次工程7。全G5認証の前に、既存の公開numeric APIを固定した4 lane／4 seedで検査する。[元の12scenario案](physics-g5-bounded-proposal.md)は別資料として保持する。実測結果は[進捗](../plans/physics-g5-numeric-progress.md)へ記録し、事前宣言を結果に合わせて緩和しない。

## 固定入力と実行範囲

CoreCLR main→NativeAOT main→CoreCLR repeatを直列実行する。Windows x64／single-thread／worker1。固定seedは1、324508639、610839777、3237998081。

|lane|1 seedの実行|公開authority|
|---|---|---|
|R|独立free Sphere／Box／Capsule 4,096 Tick、重力支持Ball pair＋Box 8,192 Tick|2個の独立RigidDynamicsWorld。両Stepの原子合成を約束しない|
|D16|水平Capsule押し返し・独立Box・Trigger、4,096 Tick|DynamicCapsuleControllerWorld|
|Y17|有限fixed-COM yaw Boxの64 Tick planを連続、8,192 Tick|YawBoxCarryWorld。QueryWorld Tick0と外側Tickを分ける|
|J18|水平CapsuleとBall Sphere pair・独立Box・Trigger、4,096 Tick|JointCapsuleControllerWorld。初回はBallだけ|

R／Y17はcheckpoint1,024／3,072／6,144／7,168、D16／J18は1,024／3,072。各producer48点で2個のlocal Loadから128 Tickの全rawを比較し、未中断mainの同128 frameにも結合する。実別PID再開は受入CoreCLR mainの48点×両Runtime＝96 consumerだけ。NativeAOTとrepeatの保存点・expected／local rawもCoreCLR mainと全bytes比較するが、それらを親として別PID再開したとは記録しない。

rawは初期／最終の完全authority、各Tickのstate・接触／Impulse／Trigger・Joint／Sleep／Island／query・yaw支持／orbitを含む。PID／Runtime／時計／allocationはJSON receiptで入力・最終SHAと契約へ結合し、決定性rawへ混ぜない。G5NUM001は検証用envelopeで、製品保存の代替APIではない。

## 独立判定と予算

BigInteger RNE／root／matrix／anchor、free位置・momentum・並進energy、Plane penetration、有限Capsule segmentとSphere距離、Ball anchor、yaw絶対Tick sampler／Carryを独立計算する。許容は事前manifestのcontact S/2048、Joint anchor S/1024、free位置・momentum S/4096、free閉系energy E0＋max(S/1024,ceil(abs(E0)/1000))、中心±32mなどを維持する。S=2^32。D16／J18の外部Actor work／stabilization energy、一般重力energyは未測定。

公開Step入口から戻りまでを測り、queue／getter／oracle／Save／hash／IOは測定外。最初の128 Tickをwarm集計から除き、全sampleを保存する。nearest-rank p99と最大15.625ms、平均allocation65,536／最大131,072bytes、Step内・warm窓Gen2=0を固定する。warm窓GCには検証器の処理が含まれ、pure kernelへ帰属させない。

数値合格、上記の実測budget合格、CPU／power／競合process観測による環境適格性は別のbool。照会不能やactive／unknown工具は理由を保持し環境適格性falseとする。数値検査は継続する。性能認証はbudgetと環境適格性の両方を要求する。full command lineは保存しない。

各producer7,200秒、matrix全体20GiB、authority16MiB、frame1MiB、block開始前1GiB headroomは環境上限。solver予算や性能上限を緩和する目的では使わない。失敗run／prefix／sourceと製品の観測を保持する。

## 検証入力の保存

固定8入力ledgerは `eng/fixtures/physics-g5/draft-manifest.json`。6 compiled sourceは `tests/Engine.Physics.G5.Probe`、README／scopeは同fixtures directoryにあり、helperが各length／SHAを直接検査する。scope SHAはb112d8009f2fa844f361b7f5ea8ee9799c004c0ea065367e421160f59d1cc07b、ledger SHAは2fa32636a319a8d3fcd174cb85b3538988956048885ca4d9ba28275eb50ed5d6。metadataとsourceのdraft名・準備時コメントは履歴として保持した。metadata内の旧outer proposal pathの正式保存先は上記specとする。

入口は `eng/smoke-physics-g5-core.ps1`（4 lane×4 seed×32 Tick、全認証flag=false）と `eng/verify-physics-g5-numeric.ps1`（3 producer＋96 consumer）。SourceRoot／OutputDirectory／ScopeManifest／DraftManifestを絶対pathで指定し、fresh outputを使う。公開APIの通常失敗を成功へ吸収せず、fixture／oracle／threshold／baselineを更新するモードは設けない。

全G5 certificateは常にfalse。元12scenario、長期Session／ECS／Game／SDK／GPU、Hinge limit／Motor品質、一般反復接触と全Joint島sleep、pure kernel、他CPU／ARM64／parallel／正式Alpha保存点は独立工程。
