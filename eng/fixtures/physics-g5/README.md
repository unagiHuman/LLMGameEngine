# 工程7 初回 G5 numeric harness — OUTER draft

2026-10-06。コード・fixture・oracle の準備草案です。未Build・未実行・未受入です。actual source、旧 golden、工程6の fixture、計画書・spec は変更していません。工程6の正式受入と root による事前 freeze を終えるまで実行しません。

入口は plans/README.md、長期計画9章、104週計画 W43–48 です。元の 12 scenario／4時間 producer／200 GiB matrix の設計は ../g5-design/G5-BOUNDED-PROFILE.md にそのまま保持します。root が今回選んだ 4 numeric lane／2時間 producer／20 GiB matrix は別の scope-manifest.json に保存しています。原提案の全受入、正式工程7完了、一般 Physics Alpha と区別します。

## 固定した初回範囲

Windows x64、単一呼出 thread、worker1、固定 seed 1／0x13579BDF／0x2468ACE1／0xC0FFEE01。公開 numeric Step を使用します。実 matrix は CoreCLR main → NativeAOT main → CoreCLR repeat の計3 producerを順番に実行し、各 producer の全 raw file 集合と全 bytes を比較します。正式helperは別OUTER草案として準備中で、未実行です。

|lane|authoritative 構成|Tick と独立期待|
|---|---|---|
|R|独立した2つの RigidDynamicsWorld。自由 Sphere／Box／Capsule の閉鎖 world と、gravity Plane 支持の水平 Ball Sphere2個＋遠方 Box の world|自由運動4,096 Tick、支持world8,192 Tick。延長中 free world の本当の Tick は4,096で保持。自由3 Bodyの質量1／2／3、L=0、q=Identity、gravity0／friction0。BigInteger の4×S/256積分位置、全運動量、全並進energyを毎Tick照合|
|D16|単一 pinned upright kin Capsule、無限 UnitY Plane、dynamic Sphere1個、独立 quiet Box、static trigger sensor|4,096 Tick。真正のkinematic relative CCD／contact responseを観測。Sphere中心Y=r+SkinはActor下端segment中心と一致|
|Y17|all-static Query Tick0。fixed COM finite Box、upright Capsule、fractional local anchor|8,192 outer Tick。64 Tickの quarter → near-unit half-turn → 同一near-unit half-turn → reverse quarter → Identity → seed依存oblique を反復。BigInteger RNE／root／shortest nlerp／matrix forward anchor／Carryを全Tick raw一致|
|J18|D16と同じActor／Plane／sensor。水平 Ball Sphere pair（mass1／2）、別島の quiet Box|4,096 Tick。接触とJointの実normal／Joint warm、独立anchor、全current state／event／warm／sleep保存。Ball-onlyでありHinge／limit／Motorの到達を証明しない|

4種とも seed は snapshot metadata だけに使わず、fixtureのrawにも反映します。R自由速度は256 rawの倍数、R支持／D／Jの初期Xは ((seed xor (seed >> 16)) and255)×17 rawの微小差、Yのanchorとoblique endpointはseed依存です。支持とJointの距離関係を保ち、seedの再抽選をしません。

D／Jの入力は最初のTickにX=S/32、以後は受理前の絶対Tick modulo128が64未満なら+S/128、それ以外は−S/128です。Actor Xは独立した整数和で毎Tick照合します。Plane gravity=-8S、friction=S/2、Sphere半径S/8、COM Y=S/8+Skin、Actor半segmentS/4、Skin=S/4096です。sensorはX=S/2、half(S/8,S/2,S/2)で、Actor Enter／Exitを実観測します。far quiet BoxはX=6Sです。Worldのteleport、Tick巻戻し、途中Restore、warm stateの捏造を継続へ混ぜません。

## 固定quality／witnessと未測定

全Tickに公開contactsの正penetration≤S/2048、独立primitive→UnitY Planeのpenetration≤S/2048、D／Jの独立Sphere→Actor有限segment距離penetration≤S/2048、Ball独立anchor≤S/1024、q norm許容と中心±32mを要求します。原提案のJoint axis≤S/1024・limit≤S/512は保持していますが、本fixtureのBall axisは0、Hinge／limitは未到達と明示します。rootのsolver／CCD予算、反復数、残差guardを変更しません。

R自由worldは L=0 を独立に要求し、並進energyが全mechanical energyです。energy Q32 rawは RNE(ΣmassRaw×dot(Vraw,Vraw)/(2S²))、momentum各成分は RNE(ΣmassRaw×Vraw/S)、位置はP0＋4Tick×RNE(Vraw/256)です。位置／運動量のerror上限S/4096、energy上限E0＋max(S/1024,ceil(abs(E0)/1000))を固定します。R支持worldのgravity/contact/stabilization energy、D／Jのprescribed Actor workとposition stabilization work、pure kernel timingは unmeasured です。観測不能なenergyを任意の総energy上限へ置換しません。Yは幾何carryなのでenergyは適用外です。

D／Jは firstActorContactTick≥1、positive actual Actor normal event≥1、nonzero actual ContactCache Tick≥1、far quiet BoxのQuietTicks>0のTick≥1／IsSleeping Tick≥1、Actor sensor Enter≥1／Exit≥1を要求します。Jは actual JointState nonzero Tick≥1も要求します。R支持worldもreal contact warm／far Box quiet／sleepを要求します。Yは全8,192 exact Tick、constant raw／signed-shortest／terminal Tickの実到達を要求します。全カウンタをreportへ残します。

far Box sleepは押されたSphereやJoint pair全体のsleepとは区別します。長い入力／Trigger反復が成功しても、全周期のsolid contact再到達、全Joint島sleep/wake、一般phase coverage、quietへ必ず収束する物理を認証しません。未到達・拒否は failed の原本を保持し、新profileでfixtureを修正する際も予算／oracleを緩めません。

## 完全保存・128 suffix

各lane×seedにTick1,024／3,072 checkpoint、R／Y延長には8,192より前のTick6,144／7,168 checkpointを追加します。D／Jは次のInput、Yは次のTargetを公開APIで保留してからcheckpointを保存します。Rは保留入力を持たないため2つの完全Authorityをそのまま保存します。全checkpointを公開Loadでcanonical検査し、2つの独立Load ownerから128 Tickを再生して全frame／file／final bytesを照合します。元producerを巻戻さず、以降の実main128 Tickの完全frame bytesとも照合します。

checkpointはverification-only G5NUM001 envelopeです。version1、manifestSHA32、lane index、seed、logicalTick、authority数、各length／full public Save、末尾SHA32を持ちます。Rの2Authority以外は1つで、outerlogicalTickと実Authority Tickを検査します。新production codecではありません。各Authority≤16 MiB、frame≤1 MiB、全tailとfull public Load→Save canonicalを検査します。

root固定の正式consumer親は、受入済みCoreCLR main producerだけです。その48 checkpoint（R16／D16 8／Y17 16／J18 8）それぞれをCoreCLR／NativeAOTで再開し、合計96個の本物の新PIDで128 Tickを検査します。独立helperはproducer／consumer JSONの実PID、runtime、architecture、profile／manifest／executionContract、start／end128、input／finalSHAをOS launch receiptと照合する必要があります。NativeAOTおよびCoreCLR repeat producerも48 checkpointのreceiptを全検査し、checkpoint／expected／localを含む全raw集合・全bytesをCoreCLR mainへ拘束します。それら別producerを実親として再開したという証拠にはしません。

公開consumer入口は他Runtime producerのcheckpointも扱えるためproducerRuntimeを保持しますが、今回の正式helperはCoreCLR mainの親PID／Runtime／accepted reportを具体的に要求します。consumerの128成功をproducerの4 seed／全phase coverageへ加算しません。

raw filesはlane directoryの initial.bin／final.bin、states.tsv、events.bin、snapshots.binです。states.tsvはlane／seed／absolute Tick／snapshotSHAと公開pose/V/L/qの読みやすい索引で、完全rawはsnapshots.binとevents.binにあります。snapshots.binはheader G5SAVE01＋version1、各Tick long＋length＋完全G5NUM001 envelopeです。events.binはG5EVNT01＋version1とlength-prefixed fullframeです。fullframeはfull snapshot＋public Physics Save＋全Impulse／Trigger／StaticHit／current Contact／JointDiagnostic／Island／公開Query、YのQuerySave／SupportHits／OrbitBoundsを保存します。definition／warm／sleep／filter／targetなどの全Authorityはpublic Saveに保持されています。PID／Runtime／clock／allocationはrawに入りません。

checkpoint directoryは checkpoint.bin、producer.json、expectedとlocalの2directoryです。expected／localには同じ states.tsv／events.bin／snapshots.bin／final.bin の4 rawがあります。新PID consumerの同4 rawをexpectedの全bytesと照合します。hash一致だけを完全比較と呼びません。raw集合、行数、全bytes、mainへの128 frame一致、source/product pinsをhelperが再検査します。quality failureの当該rawはvalidationより前にflushします。Step拒否は保留Input／Targetを含む直前full Saveと直後full Saveを failed-before.bin／failed-after.binへ保持し、拒否した公開Authorityそのものも failed-authority-before.bin／failed-authority-after.binへ保存して完全保持を確認します。Rの2worldは別の公開Stepなので、freeが進んだ後supportが拒否した場合の複合transactionを約束しません。そのpartial outer envelopeは失敗診断資料でありcheckpointに使いません。検査失敗のpartial raw／partial-final.binは削除しません。

## performanceと環境上限

Stopwatch／current-thread allocationは公開 Step入口→結果返却だけです。input queue、getterによるpublic Load、oracle、full Save／hash／disk IOは外です。coldを含む全Step sampleは step-performance.jsonlへ保存し、Tick129以降だけをnearest-rank ceil(p*n)-1で集計します。R-free／R-supportは別群です。全5 role×4seed=20群それぞれp99／max≤15.625ms、mean allocation≤64 KiB／max≤128 KiB、Gen2=0を提案値のまま判定します。失敗をfalseとして保存し、遅いsampleを捨てません。

Gen2はStep内の差と、各群の最初のwarm call前〜最後のwarm call後の差を両方保存します。後者には間に行う検証器／raw IOのallocationも含むため、pure solver由来とは呼びません。gateは両方0を要求し、pure kernelはunmeasuredです。whole processのelapsed／cumulative allocation／Gen2も別JSONです。1-MiB frame capと1-GiB headroomを伴う共有matrix20 GiB上限を64 Tick block／checkpoint前後／終了時に検査します。producer wall2時間上限は検証器／suffix／raw IOを含む環境上限であり、性能予算を緩める値ではありません。

CPU／OS／Framework／Runtime／architecture／StopwatchはJSONに残します。power設定、実CPUの同一性、測定窓の競合、actual source／lock／cooked／productsの出所、親子PIDは独立helperが実環境からpinします。現ハーネス単独ではこれらを受入済みとしません。Build／GPU／Console／他lane同時進行を測定窓へ入れません。

## 実行入口（未実行）

csprojは独立私有input snapshotへ tests/Engine.Physics.G5.Probe としてコピーし、同snapshotのsrc/Engine.Physicsと共通Directory.Build.props等を参照します。OUTERから直接Buildしません。NativeAOTのJsonはsource generationです。rootの正式helperでfresh productを作り、SHAを凍結してから以下の入口を使用します。

    dotnet <private-product>/Engine.Physics.G5.Probe.dll --output <matrix>/CoreCLR --matrix-root <matrix> --manifest <frozen>/scope-manifest.json
    <private-product>/Engine.Physics.G5.Probe.exe --output <matrix>/NativeAOT --matrix-root <matrix> --manifest <frozen>/scope-manifest.json
    dotnet <private-product>/Engine.Physics.G5.Probe.dll --output <matrix>/CoreCLR-repeat --matrix-root <matrix> --manifest <frozen>/scope-manifest.json
    <consumer-product> --output <matrix>/<new-resume-dir> --matrix-root <matrix> --manifest <frozen>/scope-manifest.json --resume <producer>/<lane-seed>/checkpoints/tick-1024/checkpoint.bin

smokeは --lane D16 --seed 1 --ticks 32 等で限定できます。seedは固定4値のdecimal入力だけです。diagnosticはNumericCoverageComplete=false、G5Certificate=falseです。checkpoint直後128 Tick未満で終わるdiagnosticは拒否します。full mainでは --ticks を指定せず既定4,096／8,192を使用します。outputはmatrix-rootのfresh childだけで、failed evidenceを上書きしません。

report.status=passed／exit0 はこの実行範囲のnumeric／raw／oracle検査成功を意味します。NumericPerformancePassedは全20群を別判定し、未達をfalseにします。numeric residual／geometryの限定安定性とlocal checkpoint決定性を別fieldへ保存します。一般energy・原12scenario・Session／Game／GPU・kernel・他Hostのscope不足があるためG5Certificateは必ずfalseです。matrix determinismは独立helper受入までunmeasuredです。正式task7完了へ読み替えません。

最初のrun前に code／fixture／threshold／manifest／source／製品の全hashをfreezeします。失敗が出たら同manifestの失敗原本を保持し、修正した新版のhash／profileを別runへ保存します。oracle・閾値・旧accepted receiptを成功値へ書き換えません。
