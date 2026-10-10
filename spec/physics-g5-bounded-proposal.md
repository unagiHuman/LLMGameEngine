# Physics Alpha G5: bounded profile 事前契約案

2026-10-06。工程7の **outer設計草案のみ**。未実装・未Build・未実行・未受入。ここにある数値は、実行前に固定する初回予算の提案であり、達成済みの性能や品質ではない。実行担当がfixture・oracle・manifestとともに凍結し、そのhashを最初のrunへ記録してから検証を始める。actual source／旧golden／codec／plans／specは変更していない。

## 計画の根拠と依存

入口は[計画索引](../worktree/plans/README.md)。[長期計画9章](../worktree/plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)は、決定性と物理的妥当性を別試験とし、同じSimulation仕様・初期値・input・cooked assetの正規State一致を要求する。[104週計画W43〜48](../worktree/plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md)の対応は次のとおり。

|計画|今回の有限受入に必要な証拠|
|---|---|
|W43 Query／限定CCD|受理形状・速度・Joint・拒否条件をprofile別に宣言。離散接触が無いだけで全経路CCD成功としない|
|W44 Snapshot／first divergence|各Tick全raw、完全checkpoint、pending・warm・sleep・generation・RNGの再開、最初の差分field|
|W45 Runtime／CPU|実行したWindows x64 CoreCLR／NativeAOTだけを列挙。ARM64は未確認|
|W46 最適化|同じsourceと入力のraw回帰。single-threadを固定しparallelの証明にしない|
|W47 Lab品質|貫通・Joint誤差・energy・時間・allocationを独立数値oracleと固定予算で判定。可視Labの完成とは別|
|W48 G5|複数seed・有限継続・別PID再起動／復元。限定certificateと失敗原本を残す。原W29〜48全達成へ拡大しない|

[現在の工程](../worktree/plans/physics-next-progress.md)は工程4までの限定受入、5のdraft、6／7の未受入を区別している。工程7着手時に以下の状態を再確認し、最終contract fingerprint／source hash／製品hash／受入原本をmanifestへpinする。

|lane|現時点の根拠と範囲|G5への依存・混同しない点|
|---|---|---|
|R: 旧公開Rigid Step|既存Sphere／回転Box／Capsule／Compound、static Plane／Mesh、Joint、CCD、filter／trigger／sleepの機能別受入。工程4の共通コード変更後、rootが旧全CPU回帰を実行中|その新回帰の完了が前提。旧公開StepのLegacy policyと旧保存意味を固定。過去の機能検査数をG5継続Tickへ加算しない|
|D16: dynamic押し返し|[v16進捗](../worktree/plans/physics-dynamic-controller-progress.md)のWindows x64両Runtime／Core repeat、数値10case・Session8group、runtime1,923＋helper917検査、715全bytes比較・6新別PID128Tick|identity kin Capsule、水平直線、無限UnitY Plane支持、dynamic primitive全明示CCD、Jointなし。限定yaw predictive normalは数値安定化で、一般回転物理・有限床支持の受入ではない|
|Y17: yaw carry|[初回設計](../yaw-design/YAW-CARRY-INITIAL-CONTRACT.md)、outer production／Probe draft。現時点で未Compile・未受入|工程5の数値／Runtime／checkpoint受入が前提。有限fixed-COM pure-yaw Box＋upright Capsuleのprescribed **geometric carry**。全static QueryWorld.Tick=0、outer Tick別。dynamic／Impulse／friction carry／Joint／ECS Sessionを含めない|
|J18: Joint＋Controller|[契約案](../joint-controller-design/joint-controller-v18-proposal.md)／[fixture案](../joint-controller-design/joint-controller-v18-acceptance-plan.md)。未実装・未受入|工程6のnumeric＋Session受入と旧v16／公開Step回帰が前提。予定JNTCTL18／MUTJNT18、単一数値Step、Joint/contact closure・完全owner。yaw支持床との混在は対象外|

J18のrow／rank／endpoint／Motor work契約が未確定の間はG5-J18を実行しない。5／6を含めない先行R／D16結果は、その2laneだけの限定証拠として保存できる。ただし本4lane草案の`coverageComplete`はfalseのままであり、missing laneをpassedへ置換しない。ARM64／他Host／CI／fresh clone／可視Lab／SDK／正式Alpha保存点は工程8以降の別証拠である。

## 初回manifestの固定値

`profileId = physics-g5-bounded-win-x64-single-v0-proposal`。以下は提案値を一組に固定したもの。fixtureが契約上到達不能なら実行前に理由と新proposal版を残す。runでの失敗を受けてseed再抽選・body数減・Tick短縮・許容拡大を同じmanifestで行わない。

|項目|初回固定案|
|---|---|
|CPU／Runtime|Windows x64の同じ実CPU、CoreCLR＋NativeAOT。それぞれfresh processでmainとrepeatを1回ずつ。計4producer。CPUモデル・OS・Runtime・RID・power設定・実行時競合を記録|
|実行順|single-thread／worker=1。CPU validationをserial実行、Build／GPU／Console／別lane計算を測定窓で同時実行しない|
|seed|`0x00000001`, `0x13579BDF`, `0x2468ACE1`, `0xC0FFEE01`。同じ固定PRNG契約とseed→input生成のraw実装hashをpin|
|時間|Rigid系はouter dt=S/64、4 Substep各S/256。Y17はauthoritative outer Tickの離散samplerでありRigid dtの積分と呼ばない。wall clockでinputを変更しない|
|scene容量|総Body≤16、dynamic≤12、static primitive≤4、Plane≤2、Mesh collider≤1／cooked triangle≤64。Joint≤4、`3*Ball+6*Hinge≤24`。D16はJoint0、Y17はallstaticのみ|
|数値域|raw S=2^32、中心±32m、mass1〜4、primitive半径／halfextent1/8〜1m、Capsule halfsegment0〜1m、linear速度各成分±4m/s、angular速度各成分±4rad/s。Compoundは2〜4合法primitive・centroid既存契約を満たす。各laneのより狭い既存制限を優先|
|seed変動域|静的pose／Cookは不変。初期dynamic XZ jitterは各成分±S/1024、合法dynamic impulseと固定tick inputの符号／配置選択だけを整数PRNGから生成。初期支持・Joint整合・残差を保つ構築。無効seedを捨てて再抽選しない|
|通常継続|全normal scenario×4seedで4,096 Tick、64秒相当。warm-up128 Tickを含め全Tick rawと品質を保存し、性能統計は129〜4,096 Tick|
|延長継続|各laneで表の指定1scenario×4seedを16,384 Tickまで継続、256秒相当。同じinput prefixを保持。100scenario×100,000Tickの長期目標に達したとは扱わない|
|Session|D16／J18のSession counterpartは指定各1scenario×4seed×4,096 Tick。ECS schema／fixed UUID／generation／seed・System宣言もpin。Y17へ未存在Sessionを捏造しない|
|変更・資源上限|FIFO同時保留≤8、未使用IDのadd/remove≤8組。全旧codec／contact32／impact8／velocity12／position16等の上限は維持。timeout4時間／producer、証拠storage200GiB／matrixを事前上限。超過はincompleteであり、raw省略でpassedにしない|

長いfull Session Saveにはinput履歴／所有検証費が含まれる。実行前に原format上限・raw保存容量・空き容量・time上限を検査する。十分な資源が無い場合はrun開始前のinfrastructure blockを記録し、一般性能の失敗や成功へ混ぜない。圧縮を使う場合はlossless codec版を事前pinし、復元した全canonical bytesを比較する。hashだけ保存して全raw保存と呼ばない。

## 固定scenario案

独立fixture／oracleを最初のrun前に追加manifestへ凍結する。既存goldenの書換えや製品からのoracle自動生成で妥当性を成立させない。通常scenario内で予期しないStep拒否・budget超過・unsupported fallbackが一度でも出れば、そのscenarioの継続／安定性はfailed。

|ID|lane／構成|主な独立観測|
|---|---|---|
|R01|公開Rigid、Sphere／Box／Capsule各自由運動。閉鎖・gravity0・Motor0、中心±4m／linear各成分±S/16、解析可能な直進と低速pure-yaw|dt／位置／momentum／energy、法線の無いfree state、raw norm。256秒後も±32m内。**R延長対象**|
|R02|公開Rigid、8Boxの小stack＋UnitY Plane、gravity、外乱1回、その後quiet|全貫通、sleep/wake全島、settle energy、warmの実nonzero→保存。過去最大stackの品質へ拡大しない|
|R03|公開Rigid、Sphere／Capsule／2-child Compound各1、固定斜面Box。摩擦有無の対応input|全shape pairの実接触、滑り方向／運動量、energy。対応Compound CCD範囲を契約どおり固定|
|R04|公開Rigid、明示CCD primitive3＋同じ有限64tri cooked Mesh／薄いstatic wall|全Tick clear side／実TOI／壁通過なし、CCD proof refusal集合、Query順／feature。Mesh再Cookを各Runtimeで行わない|
|R05|公開Rigid、Ball振り子2Body＋固定anchor、gravity、Motor0|anchor／axis／limit誤差、全mechanical energy、Joint warm。反復回数増による救済なし|
|R06|公開Rigid、Hinge Box1＋固定anchor、limit／cap付き低Motor、filter／sensor|独立angle／cap、外部Motor work、trigger enter/stay/exit。ragdoll品質はこのcaseから推定しない|
|D01|D16、Actor→mass1/2/4 Sphere鎖、無限Plane、static wall、接触から退く固定script|単一Tick、独立最初のImpulse／momentum、rest closure／wall／filter。**D16延長・Session対象**|
|D02|D16、偏心pure-yaw Box→quiet prelude／再押し、摩擦対照、Capsule別区間|実positive angular witness／workとbiasの区別、warm／sleep／wake、全path proof。多数yaw条件を認証しない|
|Y01|Y17、有限2m halfextent Box、anchor±1m／fractional、upright Capsule、128Tick quarter-yawを順方向／逆方向反復|独立RNE matrix／absoluteTick sampler、endpoint exact、Carry／Ground／支持margin／norm8／QueryTick0。**Y17延長対象**|
|Y02|Y17、oblique source・canonical sign crossing・近unit endpoint・同raw target・4096duration境界|全軌道certificateとexact currentQuery。energy／dynamic responseは適用外、幾何carryの品質だけ|
|J01|J18、予定fixture J02/J03のBall鎖とcontact→Joint固定点closure、unrelated島|独立mass3／Vx2／Impulse6、全endpoint参加、static anchorは島の橋にならない。**J18延長・Session対象**|
|J02|J18、予定J05/J06のyaw Hinge／limit／Motor＋Controller script|全Joint/contact残差、全actual path、Substep Motor cap、外部work、owner寿命。fixture成立とoracleは工程6完了後pin|

延長caseは単に最終stateを繰返すだけにしない。接触・quiet・sleep・wake・input待機・次target等のphaseが固定周期で実際に到達することを要求し、witness countをmanifestへpinする。到達しなかった条件はcoverage gapであり、zero warm／zero angleの一致を検証済みへ昇格しない。Y17終端plan／次idle Carry0とpending／mid samplerを含める。

D01/J01の長いscriptは、押し続けて不可解なjamになったsceneを通常成功caseへ含めない。壁へ到達した後のActor退避／停止、合法な外部Impulseによる再wake、拘束と両立する次入力を事前に構成し、外部workを記録する。±32mから流出するfree driftを入力途中でteleport／Restoreして長い一続きの継続と呼ばない。R01の延長は動き続ける解析対照なのでsleep witnessを要求しない。phase要求もcase別に凍結する。

## 決定性・完全再開のgate D

各Tickのauthoritative full Save、Body definitions／pose／V／L、ordered contacts／feature、normal・tangent impulse、Joint definitions／warm／diagnostics、CCD event、sleep／island、filter／trigger、Controller state／pending、Session full owner／structure FIFO／field／RNG／lifetimeを保存する。公開APIに存在しないderived telemetryは勝手にauthorityへ追加せず、必要観測を実装前に決める。非適用fieldはprofile別に明示する。

同じcooked bytes・input tape・fixture／math／solver fingerprintで4producerのfile集合／行数／全canonical bytesを比較する。製品binaryのhashは各Runtimeの出所をpinする用途であり、CoreCLRとAOT間のbinary同一hashを要求しない。JSONのPID／clock／managed allocation／CPU型・環境はraw比較へ入れない。

checkpointは各scenario／seedのTick1,024と3,072、延長caseのTick8,192を固定。各位置で保留command／Controller input・plan途中／実warm／sleep等の指定phaseを置き、各Runtimeの異なる本物PIDで256Tick suffixを実行する。main producerとの全Tick State／event／fullSaveを比較し、少なくとも128Tick以上の再開を満たす。Sessionはpending FIFO＋RNGとJoint lifetimeを含める。consumer結果をmain fixture全coverageと混同しない。

最初の差分はTick→Collider/UUID/fullHandle/Joint lifetime→field→writerへ絞り、expected／actual rawとsource hashを残す。partial raw／failed reportを保持して新runを作る。片側の新rawをgoldenとして上書きしない。

## semantic破損拒否・候補原子性のgate A

各laneでSHAを再計算した外部candidateも試験する。hash破損だけでsemantic Load成功としない。

- 長さ／flag／magic／version／fingerprint／canonical順序、負Tick、越境pose・q norm、pending epoch／duration／Carry／Ground、CCD/profile不一致を具体コードで拒否。
- Y17は固定COM／anchor／support margin／全orbit actor・floor obstacle証明、current exactRay／Overlapを再検査。conjugate逆変換やendpointだけの成功を受理しない。
- Sessionはzero UUID／full handle generation／ColliderId／同ID別世代、structure old owner、Impulse owner、RNG、FIFO次番号、保護static pose／filter／disabled pairを検査。
- J18はretained同Joint ID＋Generationの全definition／endpoint full ownerを比較し、合法delete/recreate別generationを区別。公開一般nested Loadで合法なcandidateを先に要求するRestore試験と、不正decoder試験を分ける。
- queue中間失敗、CCD／Joint budget refusal、合法field＋RNG後のSystem throw、Save／Restore失敗を含め、旧ownerの全Save・Tick・pending・allocator・warm・arraysを保持。retry／Fork／getter／返却arrayの両方向隔離を確認。

到達不能adversarial fixtureは生成外部入力の具体構築不足をgapとして残す。codecを変更して受理させたり、Load自体が失敗するcandidateでRestore同寿命guardの成功と呼ばない。

## 物理／幾何品質のgate S

S=2^32、全Tick（warm-upを含む）で判定する。既存guardより許容を広げない。数値は物理的な理想ゼロからの有限誤差予算であり、raw一致とは独立である。

|測定|初回固定予算案|
|---|---|
|接触貫通|全対応solid pairの正penetration最大≤S/2048=2,097,152raw、既存MaximumResidualRawと同じ。mean／p95／最大も報告。非対応pairをゼロ扱いしない|
|Joint anchor／axis|全Joint・各Tickの各error≤S/1024=4,194,304raw。limit違反≤S/512=8,388,608raw。既存DYNAMICS_JOINT_RESIDUALに一致、MotorImpulseは既存Substep cap以下|
|CCD|独立wall/mesh halfspace・finite surface oracleで飛び越し0件。accepted sweepの全区間proofを維持。非initial proximity band4096rawはTOI位置の正確さやpenetration許容と混同しない|
|自由運動解析|R01の整数dt解析に対するposition／momentum各成分error≤S/4096。Quaternionは各profileの既存norm許容を保持。時間累積誤差を許容外へ放置しない|
|無外力閉鎖energy|Motor0・prescribed motion0・gravity0は、全Tick `E(t)≤E(0)+max(S/1024,ceil(abs(E(0))/1000))`。0.1%＋絶対raw床は初回固定、energy減少は不弾性／摩擦の別metric|
|gravity・Motor0|上記Eを`kinetic + m*g*y`とした全mechanical energyへ適用。gravity式の離散誤差もこの有限予算に含める。位置補正で増えたenergyを消して記録しない|
|静止stack|input停止後512Tickをsettle猶予とし、以後のkinetic energy≤総massRaw/8192。全Bodyのquiet／sleep witnessと、再外乱時全島wakeを要求|
|kin Actor／Motorの外部work|全Impulse時点の受理前後の接触速度／作用点、kin prescribed速度、Joint Motor torque／角速度から独立workを記録し、`E(t)≤E(0)+Σmax(Wexternal,0)+energyTolerance`。predictive bias／position stabilizationの供給分を分けて報告し、任意大きいbias allowanceで通さない|
|Y17幾何|forward anchor位置・endpoint q・Carry・outer Tick・Groundは独立integer oracleへ完全raw一致。finite margin、norm8、guard20、current exactclearanceと全orbit certificateを維持。kinetic energy／Jointは適用外でありdynamic安定性passedに加算しない|

EnergyはBigInteger rationalでprimitive／Compoundの著者定義mass／inertiaと保存raw V／L／qから独立評価する。並進は`m*dot(v,v)/2`、回転は`dot(L,IworldInverse(q)*L)/2`、gravity potentialは固定原点に対する`-m*dot(Gravity,Position)`とし、Q32.32のscale因子と最終RNEを独立oracleへ明記する。production energy helperや一方のRuntime出力をoracleにしない。momentum・独立二体解析・接触法線・角momentum符号も用い、同じ誤実装のraw一致でenergy品質を通さない。外部work／stabilization分を現在APIから十分観測できなければ、そのcaseのenergy gateは **unmeasured**。都合のよい総energy capへ置換しない。必要な観測境界は後続実装契約として先に固定する。

## 性能とallocationのgate P

64Hzの1Tick予算は **15.625ms**。既存の多重Save／Load／全validationを省いた私有高速入口で、公開Sessionの応答を達成したとは扱わない。setup／fixture生成／Build／JIT初回、raw hash／disk IO／GPU／Consoleを通常numeric時間から除き、その除外費用も別に保存する。GC pauseは測定区間に発生したまま時間へ含め、外れ値を削除しない。

|区間|測定境界|実行前固定する予算案|
|---|---|---|
|P-numeric|公開numeric Step呼出の入口→結果返却。内部候補copy／validation／atomic Saveがあれば含む。入力のqueueは別測定|warm p99≤15.625ms、**最大≤15.625ms**。cumulative managed allocation平均≤64KiB/Tick、最大≤128KiB/Tick、warm測定中Gen2 collection0|
|P-kernel|rigid solverだけの内部instrumentation。public Step全体とは別、caller IO／copy／wrapper validationを含めない|目標は同じ15.625ms以下だが、現時点で純kernel未測定。対応区間が無い場合`unmeasured`とし、消費時間の差分で推定値を作らない。kernelの成功だけでP-numeric/P-sessionを通さない|
|P-session-realtime|公開Session一TickのFIFO適用→唯一のnumeric Step→mirror／System／fullvalidation／canonical Save→交換。Prepare/Commit APIが分割なら両区間＋公開observeを合算|warm p99／最大とも≤15.625ms、平均allocation≤128KiB/Tick、最大≤256KiB/Tick、Gen2 collection0。含むlaneでこのgateが未達ならそのSessionの64Hzはfailed|
|P-session-authoring|同じ完全Session操作の開発応答。リアルタイム予算とは別に常に報告|p95≤500ms、最大≤1,000ms、平均allocation≤64MiB/Tick、最大≤128MiB/Tick。満たしても64Hzの成功にしない|
|P-save|公開full Save入口→独立bytes返却。owner validation費を含む|warm p95≤500ms／最大≤1,000ms。allocation≤32×最大snapshot bytes＋16MiB／call。出力長／live heapと累積allocationを区別|
|P-load|外部canonical Load／Restore、全履歴／幾何／owner検証を含む|cold／warm別、最大120秒／call、allocation≤256MiB／call。checkpoint bytes上限／申告history長もpin。120秒をframe予算やUI良応答と呼ばない|

これらのms／KiBは **proposalの目標予算**。現行の速さを見て逆算した達成値ではない。予算が厳しく現行全validationが未達なら改善工程を別に作り、今回の性能certificateをfalseのまま残す。低速authoring予算や短時間平均TPSでP-numeric／P-session-realtimeを代用しない。

各case／seed／Runtime／cold-warm別に全sample、p50／p95／p99／mean／最大、allocation bytes、GC世代差、Snapshot bytes、contact／Joint／CCD workload・拒否回数を記録する。percentileは昇順nearest-rank `ceil(p*n)-1`を固定、異なるcaseの平均へ統合して最悪caseを隠さない。時刻はStopwatchの単調clock、raw authorityから分離する。single-thread callはGC.GetAllocatedBytesForCurrentThread差、process全体はGC.GetTotalAllocatedBytesの別receiptを使い、報告区間のscopeを記す。raw captureや検証器のallocationをsolverへ混ぜない。

4producerすべての測定case／seedがgateを満たすことを要求する。実CPU・OS・資源競合もcertificateに含め、有限runの最大が15.625ms以下でもhard real-timeの数学的保証／他hardwareの保証とは呼ばない。CPU環境が未記録なら性能受入はincomplete。

## 現時点の性能事実

工程3の[操作計測](../worktree/plans/physics-controller-proof-performance-progress.md)ではSample Core ground PrepareStepの変更後p95は177.5572ms、Core stage214.6949ms、Native ground171.9595ms、Native stage253.6966ms。代表値で約177〜254msという範囲を観測しており、64Hzの15.625msとは別である。ground Core最大844.443ms、64区間累積managed allocationはground約6.06GB／stage約9.17GB。live heapや純solver allocationではない。

v16受入原本の128Tick consumerは、数値Core5,742.2407ms／Native5,403.0124ms（約5.5秒）、Session pending Core29,072.0178ms／Native34,791.6836ms、mixed Core31,544.8827ms／Native36,453.5891ms（約30〜36秒）。数値のreport scopeはCPU Probe全体のvalidation／copy／raw IOを含む。SessionもCPU検証／copy／suffix／raw IOである。数値Coreのprocess累積allocation3,739,395,360bytesも同じ全Probe範囲である。

これらをTick数で割ってpure solver latency、p99、64Hzの実達成値へ換算しない。純solverのperformanceは未測定。v16の決定性・128Tick再開を、G5の長い継続・品質・低allocation・処理時間の代替にしない。参照原本は[数値Core report](../worktree/artifacts/dynamic-controller-v4/Numeric-CoreCLR-resume/report.json)／[数値Native report](../worktree/artifacts/dynamic-controller-v4/Numeric-NativeAOT-resume/report.json)／[Session pending Core report](../worktree/artifacts/dynamic-controller-v4/Session-CoreCLR-resume-pending/report.json)、同階層のNative／mixed report。

## 判定とcertificateの表現

|結果|表示してよい結論|表示してはいけない結論|
|---|---|---|
|D／A成功、S／P未測定または失敗|`bounded-determinism-only`。明記したprofile／seed／Tick／x64 Runtime／checkpoint範囲だけ|Physics Alpha安定性・64Hz・一般Joint／全CCD・他CPU|
|D／A／S成功、P-numericまたは必要P-session-realtime失敗|`bounded-determinism-and-stability`、`realTime64Hz=false`。未達ms／allocation／GCを併記|遅いauthoring予算の成功から64Hz／性能G5成功|
|numeric性能成功、Session性能未達|numericだけの実CPU有限性能証拠。Sessionは上記限定表示|public Session／Game全体の64Hz、純kernel詳細の測定済み|
|4laneすべてD／A／S／必要P成功、coverage完全|`bounded-g5-win-x64-single`。実施した有限case・2Runtime・1CPU・single-thread構成でのAlpha候補|W29〜48全達成、100×100,000Tick、ARM64／CI／fresh clone／全hardware保証|
|未受入J18/Y17除外、Timeout／資源超過／gap|`partial`または`incomplete`。完了laneの各gateだけ列挙|全profileのG5成功、失敗case削除後の同じmanifest passed|
|D／A失敗|failed、first divergenceまたは原子性／ownerの具体反例を保持|その失敗scopeを決定性証明書へ含める|

最終reportはmanifest hash、source／math／solver／codec／cooked／input／製品hash、Runtime／CPU／worker、全case／seed／Tick／checkpoint、D/A/S/P別status、未達予算・coverage gap、failed原本の場所を持つ。証明書は実測範囲の索引であり、古い機能別reportと新G5 reportの検査数を足した認証ではない。source変更の前後で同じvalidation閉包を監査し、実行中変更があればそのrunを無効として保持する。

W48の要求を満たせない場合は、失敗したgate・観測可能性・性能／solver／fixtureの原因を分けて追加WBSを見積もる。長期／週計画の8〜24週再見積りという方針を保持し、今回の草案だけで期間やUE機能相当全完成を約束しない。
