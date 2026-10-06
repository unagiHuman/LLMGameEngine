# Joint付きControllerと限定Session

2026-10-06、順次作業の工程6。[v18契約](../spec/physics-joint-controller-v18.md)のnumeric DYNJNT18／一般ECS Session MUTJNT18を、Windows x64で限定受入した。最新は私有候補生成・接触共有・NormalMetric再利用を含む最終Sourceのjfin-v1。下記のv3／jnt-v2／owned fork直後の結果は各時点の履歴として保持する。原104週W43〜48／G5全体の受入にはしない。

## 2026-10-06 最終Sourceの正式受入

原本 `artifacts/jfin-v1/report.json`、SHA256 `98b02f228802f1f6bc63867912c79ba5983a6c6904c47533f79ce7b68e2fbdac` はstatus passed／stage complete。CoreCLR／NativeAOTのnumeric・Session、CoreCLR repeat、8新別PIDのpending／mixed各128Tickを新規実行した。14 reportのruntime20,256、helper108,869検査、1,226全bytes比較操作515,719,080bytesがpassed。1,198個の異なるexpected／actual順序付き組と28再検査を含み、1,226固有fileとは数えない。

宣言157 source・共有lock16・私有製品78・raw台帳1,729行の変更0。Numeric J01〜J09・所有保存・再開fixtureは通過したが、exact8-impact batch／exact12-iteration residual／累積JOINT_CCD_POSITION_PATHの専用拒否fixture3件は引き続き未達で、fullNumericFixtureCoverage=false。Sessionの実fixture coverage=trueと区別する。一般Controller／yaw carry合成・Game／Lab／SDK Console／ARM64／全Alpha認証は含まない。

この最終Sourceには `jnm-v2`（SHA256 `dda3af704ddc40c77ff998142393c0df1779b6dcc71f6189577fff63907d6107`）の2 source変更・追加0を含む。単一CCD TOIの同pose・同Projection・同ordered contacts・12 velocity pass内だけdirected NormalMetricをlazy再利用し、別pose／別key／別Projectionへ再利用しない。先行private Focusedの387 named check／13 case／5 exact拒否と既存output保持、12新PID×256Tick・100全bytes比較44,306,015bytes、7 A/B＋3 Focus終端guard変更0を確認した。codec／CID／固定Probe／oracle／solver予算は不変。[G5進捗](physics-g5-numeric-progress.md)のwarm値は診断であり、性能認証へ加算しない。

同じ最終Sourceの旧profile回帰も新規実行した。

|原本とreport SHA256|report／新別PID128Tick|runtime／helper検査|比較範囲|
|---|---:|---:|---|
|D16 `dfin-v1` — `c47a9518aa2501517e1f58b756317b3a53fa88c7e9305f3292d8556a243ab889`|12／6|1,923／917|715全bytes／74,173,698bytes|
|Yaw `yfin-v1` — `3893f925be6106ea8aa085e9b760a68c52b7299b5732c55fcd2dae127dde08ef`|7／4|55,492／7,786|444全bytes／17,184,514bytes|
|公開Physics `pfin-v1` — `ee734c426c11ef70d28ff765469310bf445e35720d093da1d31932b9ff8d9cad`|33／30|167,463／596|62成功全bytes／56,981,982bytes＋2意図的破損拒否|

D16はsource122／lock16／製品78、Yawはsource81／lock7／製品27のsource・lock・製品・raw終端変更0。各原受入との追加全raw照合はD16 1,047file／92,758,921bytes、Yaw621file／16,915,276bytesで、集合と全bytesが一致した。公開Physicsは3 mainの固定payload SHA256 `12fa2d07bcd4b33dbe54d3d093ece6dccbc614b5433fafba23f311d7982add59` を維持。source162（lock16を含む）の変更0とcurrent31製品のhashを独立確認したが、同helperに専用の製品／raw終端変更台帳はない。

固定4 laneの正式G5 `g5-f1` はCoreCLR主producer1／consumer0でfailed。R／D16／J18各4seedに計12failureを検出した。J18の4096Tick積分自体の完走とwarm／quiet／sleep／trigger複合条件の失敗を区別する。私有v2のCoreCLR seed1 J18 4096Tick・276検査／失敗0、contact warm15／quiet Box sleep4081／anchor最大3rawは修復候補の診断に限る。actual Source未採用、旧CID／保存互換・両Runtime／repeat／別PID継続の正式受入ではない。[失敗原本と私有候補](physics-g5-numeric-progress.md)を参照。再現helper／workflow／specは上記4正式matrixより前に配置済みだが、clean Source commit・Windows clean実行・hosted CIは未完了。以下はこれ以前の実装／受入／失敗履歴であり、各時点の「次」の記述を現在の未実行工程へ読み替えない。

工程7の固定長時間fixtureの事前smokeで、v3にJoint-connected Sphereのposition pathと接触摩擦後の法線残差が見つかった。[G5進捗](physics-g5-numeric-progress.md)に失敗原本と修復を保持する。以下の旧public／v16結果はv3時点の履歴であり、v5へ継承しない。

2026-10-06 07:12 JST、v5の新しい正式原本 `artifacts/jnt-v2/report.json`（SHA256 `dcb06ebfdcb19aa8fde9f884a1acd0ea4e38b6e1e8defed217e2a7de3ee68f16`）はstatus passed／stage complete。4私有Build、14 report／runtime20,256検査、helper108,869検査、8新別PID128Tick、1,226全bytes比較515,719,080bytesがpassed。宣言155 source／78私有製品、共有lock／raw変更0。3専用予算境界fixtureの不足とfull numeric coverage=falseを保持する。v5の旧public／v16／Yaw回帰、性能予算、長期G5は別受入で、私有候補生成の最適化を比較検証してから最終Sourceの回帰へ進む。

最新v5のexecution CIDは `controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actor1024-jointsphereplane1024-sphererotation0-predictiveyaw-fullpath-v5` と `physics-joint18-friction-jointnormal-batchschur32-cone64-alpha32-reset-counterlambda-relativework-atomic-v1`。Joint・正active法線への反力を含むbatch摩擦、共通alpha探索、実candidateの相対摩擦work、warm tangent reset、Sphereの幾何回転課金0と早いPlane補正を追加した。公開v18 codec形状と通常Legacy／D16のCIDは維持する。詳細はv18契約とG5進捗を参照する。

## 2026-10-06 私有候補生成の最適化と旧回帰

`artifacts/jof-v1/report.json`（SHA256 `06c4e928dbf9d1c073b9c4caef5a3e6c7cb71ede10afc850c53c2eba86235566`）で、受理済みJoint Controllerからのprivate owned forkを12新PID／CoreCLR・NativeAOT・Core repeatの4 seed各256 Tickへ接続した。60全bytes比較26,583,609bytes、helper9,224検査がpassed。現在のraw・codec・execution CIDを変えず、独立した可変配列／topology containerを所有し、Load直後相当のscratchを初期化する。public Load／外部Snapshot境界は既存経路を維持する。最終Joint numeric／Session・失敗候補保持の正式matrixは、以降の最適化を含む最終Sourceで再実行する。

この変更後Sourceで旧回帰を新規実行した。D16 `jof-old-v1` は12 report／runtime1,923・helper917、6新別PID128Tick、715全bytes比較74,173,698bytes。旧原本との追加1,047ファイル92,758,921bytesも全一致。公開Physics `jof-leg-v1` は33 report／runtime167,463・helper596、30新別PID128Tick、成功62全bytes比較56,981,982bytesと旧main payload固定SHA `12fa2d07bcd4b33dbe54d3d093ece6dccbc614b5433fafba23f311d7982add59` を維持した。残る2比較は意図した破損拒否control。Yaw `jof-yaw-v1` は7 report／runtime55,492・helper7,786、4新別PID128Tick、444全bytes比較17,184,514bytes、旧原本621ファイル16,915,276bytesも全一致。

D16 source122／lock16／製品78、Yaw source81／lock7／製品27の終端変更0。Legacy source162（lock16を含む）の変更0と現在31製品のhashを別に確認したが、同helperに専用の製品／raw終端変更台帳はない。検査数・PID・比較receiptと現fileの独立監査5,462照合を実施した。これらをv5 formal matrixより後の旧回帰証拠とし、以降のSource変更後も合格済みとは扱わない。
## v3受入時の実装と所有境界（履歴）

identity直立kinematic Capsule Actorが、static無限UnitY Plane上の水平直線targetへ移動し、明示CCDのdynamic Sphere／Box／CapsuleとBallSocket／Hingeへ作用する。Actorは無限応答質量のprescribed motionで、設定massを有限相互応答へ読み替えない。有限Mesh／static primitiveは障害物のみ。Jointはdynamic–dynamicまたはdynamic–固定static Bodyに限定し、Actor／kinematic／trigger／static–static／Plane／Mesh／非物理Entity endpointを拒否する。Jump／air／step／移動床／yaw carryとの同時運用／compound／第二kinematic／Body・地形・Jointのin-place編集／破断は含まない。

唯一のRigid Step内で、各TOIのJoint→primitive near-contact→Joint閉包を固定poseの固定点まで展開する。static／kinematicはconstraint endpointとして扱い、別dynamic島の橋にはしない。全incident Jointのdynamic endpointがlocalへ含まれることを検査し、同時接触を既存Joint-nullspace Schur metricへ接続する。impact rowの元restitutionを保持し、追加rest rowのbase targetは0。yaw Box faceのpredictive normal targetは数値stabilizationであり、post-solveの実normalized-Euler全経路proofを置き換えない。

通常velocity phaseも、awake Jointのdynamic endpointからcurrent physical contactを動的endpoint経由で展開した閉包だけ新Schur normal／projected frictionへ接続する。独立free島は同じ12反復内で旧scalar normal→friction順を維持する。閉包側のbasis外warmは物理寄与とJoint accumulatorを差し戻してcoldへ変更し、全閉包rowの不等式／正normal lambda行の等式とJoint残差を検査する。Actor接触position activationはJoint18＋Jointありの場合だけ既存値と1024rawの小さい方とする。8impact／32contact／32bilateral／12velocity iteration、S/65536のnormal許容、既存position・角速度・Impulse・累積position path・全経路証明の予算を増やしていない。Motorの通常substep一回／torque capを維持する。

private execution policyはLegacy／Dynamic16／Joint18で、public Stepとv16入口の旧意味・保存fingerprintを維持する。Joint18専用execution CIDは `controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actorposition1024-predictiveyaw-fullpath-v3`。policyはephemeralで、finallyによりLegacyへ戻す。Joint0のv18/v16比較は実行した対照fixtureの証拠であり、v16全回帰の代わりにはしない。

Sessionの持続physics authorityは完全RIGSES14一個。Actor／GroundのUUID・完全handle、Body／一般Entity／field／Jointの同FIFO64、両Joint endpointのUUID・完全handle、ulong Joint Generation／allocator、warm／Sleep／Trigger／CCD／RNG／保留Inputを完全保存する。FIFO Apply→numeric唯一Step→Pose mirror→System／RNG→完全Save／所有event生成の全成功後に交換し、後段失敗でも全ownerを保持する。同ID・同定義Jointの削除／再生成も寿命・allocatorの変化としてTopologyChangedへ反映する。Restoreは同寿命Body・固定地形・protected pairに加え、same ID＋Generation Jointの完全Definition／両endpoint ownerを保護し、合法なdifferent-generation再生成を許す。

## v3正式原本と検査結果（履歴）

原本はこのcheckoutの `artifacts/jnt-v1/report.json`、SHA256 `21d3218f4600306d7820a29ee2741d2a813eca2f8bd0fec5bc76d4193672646b`。status passed／stage complete。4私有offline Buildから、CoreCLR／NativeAOTのmainとCoreCLR repeat、各Runtimeのpending／mixed consumerを実行した。過去smokeの部分成功を正式検査数へ加えていない。

|実行|回数|各runtime検査数|小計|
|---|---:|---:|---:|
|Numeric main: CoreCLR／NativeAOT／CoreCLR repeat|3|2,062|6,186|
|Session main: CoreCLR／NativeAOT／CoreCLR repeat|3|2,952|8,856|
|Numeric pending consumer: CoreCLR／NativeAOT|2|776|1,552|
|Numeric mixed consumer: CoreCLR／NativeAOT|2|777|1,554|
|Session pending／mixed consumer: 両Runtime|4|527|2,108|
|合計|14||20,256|

helperの108,869検査は上記runtime集計と別。1,226全bytes比較、515,719,080bytesが一致した。runtime／repeatのbin・tsv集合と全bytes、同PID local replay、別PID consumerの全owned／Physics／ECS Save、Joint定義・寿命・warm／sleep／query／contact・trigger eventと最終保存を比較した。比較回数は異なる比較関係を含み、固有file数とは呼ばない。PID・Runtime・時計・allocationを含むJSON receiptは実起動process、入力／最終SHA、契約へ結合し、決定論rawへ入れない。

新consumer PIDは8個で相互に異なる。Numeric pendingはTick0→128、mixedは4→132。Session pending／mixedはともに24→152。各ケースを両Runtimeで実行し、各128Tick suffixのproducer／local replayとの完全保存・event一致を確認した。

宣言152 source／project-reference／import／config／tool／仕様入力、製品監査78行と解決済みpackage graph、shared lock、rawは実行窓の前後で変更0。これは明示offline cacheを使用した同hostの私有Build受入であり、empty NuGet cache／fresh source clone／hosted CIの証明にはしない。

## v3実行fixtureと残る3gap（履歴）

Numeric J01〜J09、snapshot／ownership／pending・mixed継続を実行した。Joint0対照、mass1/2 Ball球の独立外部Impulse6S、Joint→contact→Jointの4球固定点による8S、速度・spin・energy、static橋排除、off-center yaw Hinge、Motor cap／limit／一回適用、sleep／wake／Joint・contact warm、Layer／Mask／DisabledPairs／Trigger、具体profile拒否と全rollbackを確認した。Impulse／速度の4096raw oracleを候補出力へ合わせて広げていない。

Sessionは既存DS01〜DS15とJoint S01〜S08を実行した。共同FIFO／寿命・完全endpoint／new cold・retained warm／System・RNG後段rollback、same-lifetimeの有効外部Joint Restore adversarial、合法な新generation Restore、codec、混在pending／実sleep・warm・triggerの再開を確認した。main producerのfullSessionFixtureCoverageはtrueで、単一consumerのcoverageを全fixture受入へ読み替えない。

Numericの次の専用拒否fixtureは未作成である。

1. exactly既存8-impact-batch境界へ到達するfixture。
2. exactly既存12-velocity-iterationの残差拒否へ到達するfixture。
3. 累積 `JOINT_CCD_POSITION_PATH` 拒否へ到達するfixture。

この3種類をNumericの3 producerで繰り返してreportへ記録するため、総合coverageGapsは9行。unique gapは3件で、coverageComplete／fullNumericFixtureCoverageはfalseのまま。正式status passedは実行済み限定fixtureの成功を示し、J09全拒否領域の完成を意味しない。未知の品質拒否や未到達を成功へ吸収しない。

## 失敗原本と修正の区別

|原本|結果と扱い|
|---|---|
|joint-controller-v16-regression-v1|CS1061: SessionからPhysics internal `CollisionConfiguration.For` を参照してBuild停止。公開Filters照合へ修正。failed reportを保持|
|joint-controller-v16-regression-v2|長いNativeAOT出力pathのLNK1104で停止。source変更なしで短い出力先へ移した。failed reportを保持|
|jnt-old-v3|初期Joint18統合Sourceでv16回帰passed。通常Schur／位置activationの後続修正前の証拠で、現在Source回帰へ代用しない|
|jnt-smoke-v1|smoke helperが存在しないDirectory.Build.targetsを必須としてpreflight停止。製品品質の成功には数えない|
|jnt-smoke-v2／v3|Session ProbeのEntityId using欠落（CS0246）、次にusing配置誤り（CS1529）でCompile停止。failedを保持|
|jnt-smoke-v4|J02／J03で初回CCDの解析Impulseは成立したが、次通常phaseの余分なImpulseで固定oracle失敗。J05は初期rotation proximity、J09は第二kin fixtureの拒否前提、Session S03は同ID再生成のTopologyChangedで失敗|
|jnt-smoke-v5|新通常SchurによりJ02／J03／J05が通過したが、J09の微小Sphere寸法が一般Geometry下限未満。Session Tick6はJoint非接続のpair1/100でnormal正lambda残差200,949rawが65,536raw許容を越え、failedを保持|
|jnt-bound-v1|合法Sphere鎖のcrowded拒否を確認した限定27検査。J09修正の先行証拠であり、正式全coverageへ加算しない|
|jnt-smoke-v6|Numeric2,062／Session joint-owner42のfocused検査passed。全Runtime／全Session／別PIDの正式受入とは分ける|
|jnt-v1|修正後の新しい4私有Build・全14reportを実行して限定passed。failedや先行smokeの成功を継承集計していない|

通常phaseはJoint動的閉包だけにSchurを限定し、独立free島の旧算術・接触順を維持した。Actor位置activationは厳格化し、Joint寿命だけが変わるTopologyChangedを追加した。fixtureの第二kinは一般World canonical前提を先に要求し、crowded Sphereは合法寸法で初期rest接触数を別に確認する構成へ修正した。数値oracle／solver残差／反復・impact・contact予算は維持した。

## v3時点のSourceの追加回帰（履歴）

v3新profile正式受入後、通常Schur／Mesh position activationを含む当時のSourceで以下を新たに実行した。jnt-v1の受入と旧profileの実行証拠は別に扱い、後続v5の旧回帰を代用しない。

|対象|原本／SHA|Runtime・repeat／再開／検査数|固定raw・source照合|
|---|---|---|---|
|v3 SourceのD16 numeric／Session回帰|artifacts/jnt-old-v4/report.json／5f9b61ba01754079d90951f6074d04dae38d4a6de3d44f7cd656c08ed83ad67d|12 report、runtime1,923＋helper917、6新PID128Tick、715全bytes比較74,173,698bytes|source120／製品78、source・lock・product・raw変更0|
|v3 Sourceの旧public Step default Physics回帰|artifacts/jnt-leg-v1/report.json／d6489c29b4f14e162b83e27efeff5289c9ab8d003ad08e3133ffd799770a6b61|各Runtime／repeat55,811、33 report計167,463＋helper596、30新PID128Tick、62正比較56,981,982bytes|source160変更0、旧8 prior SHAとpayload SHAを維持|

## 入口と後続

確認入口は `eng/verify-physics-joint-controller.ps1 -SourceRoot <このcheckout> -OutputDirectory <fresh short output>`。同hostのSDK／明示offline NuGet cacheとlocked WindowsSDK工具を使用し、shared lockを生成・変更しない。実行中はsource／spec／helper／tests／config／lockを凍結する。失敗rawは保持し、比較baseline・oracleを更新して成功扱いしない。

次は工程7の限定G5 numericハーネス。複数seed長時間・再起動・公開Step性能は本14reportに含まれない。3予算境界gap、一般ragdoll／closed loop／高曲率Joint／長時間品質、安定64Hz・大規模／parallel、yaw carry合成、Game／Lab／SDK Console／Reload／GPU、ARM64／他Target、fresh clone／CI／正式Alpha保存点は独立受入を要する。現在Source旧回帰の終了だけで全repository旧suiteやG5を認証しない。

## v3説明更新と実行時source（履歴）

専用進捗／索引／順次表／spec／Probe READMEの説明は全検証終了後に更新した。受入済みsource snapshotへ説明差分を遡及して含めない。公開API／codec／CID v3／solver予算・独立oracleは変更しない。

D16旧受入との追加原本は artifacts/jnt-old-v4/prior-fullbytes.json、SHA256 cc3d4f5a7578cf0ad658fe160ca176a75e37a74834085e695884eb1184e40714。12 producer／repeat／consumerの全bin・tsv集合1,047file／92,758,921bytesを完全比較して一致した。JSONのPID／時計等は除く。旧default payloadの各Runtime／repeat SHAは12fa2d07bcd4b33dbe54d3d093ece6dccbc614b5433fafba23f311d7982add59。負の比較器2件の意図した拒否を正62比較へ加算しない。
