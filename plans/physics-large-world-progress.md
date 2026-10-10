# 数千Body対応の進捗

最新19.3の[粗いworker試行](../spec/physics-coarse-jobs-v1.md)は通常採用を見送った。178同source Core／Nativeで52Tickの旧新serial完全Save・比較統計、Load／Fork16・直接7遷移・旧node予算fallback、正規拘束／callback／finish／late失敗の保持・drain・retryと全verify bytes一致。dense callbacks248→3・約92KB/Tick減だが、平均短縮はCore16.447→16.075／Native17.723→17.447msと約1〜2%、両最大悪化・Native別profile利益なし。productionを19.2b受理済み177sourceへbyte復元。19.1の固定1×8と19.2a／bを採用し、未Build Box seedと19.3試作・小原本だけ保持する。密集64Hz／制作ECS移行は残る。以下19.2b以前の「最新」「次」は履歴。

容量整理後、今回4工程の詳細原本は `report.json.gz` へ圧縮した。各 `evidence-compressed.json` に元path／SHAと展開bytes完全一致を記録し、原本SHAは圧縮前bytesを指す。completion／identity／source ledgerは通常JSONで読める。私有cache・重複・圧縮差分で計676,858,276bytesを回収し、今回の記録と小試作は約524KBだけ保持した。共有tools／packagesと以前の工程は削除しない。

## 工程19.3：callbackを粗くまとめて比較し、通常採用を見送る

一つのgraphにN=min(workers,ceil(最大color幅/16))個の長いcallbackを置いた。固定16group rangeとstable color・group内の数値順を維持し、range rをlane r%Nへ分担する。各色の末尾をMonitor generationで同期し、最後の参加者が最小canonical ordinalの失敗を選ぶ。graphは配置・反復・参加数変更で破棄し、callbackは今回のstore／最新rowを読む。旧eligibility・estimated node1024超のserial fallback、全drain後公開を維持する。N=1ではphase lockを使わない。

callback／finishのinfrastructure失敗はabortを設定し、finallyの世代更新・PulseAllで全待機を解除する。finishはphase lock内でabortを公開してから解放する。ownerは全callbackのdrainまでcandidateを保持し、公開しない。通常拘束失敗はcanonical ordinal、infrastructureは記録済みlane昇順。infrastructureで未完了の色の拘束失敗優先順位は追加保証しない。同期／最新store／graph失効の独立read-only reviewも完了し、最終Jobs source SHAは `2895ce9a31355d7cd337f133f14056dda5208608b531aaaad02432efcc72b9ca`。

`-Probe CoarseJobs`の試作。準備済み64独立groupでworkers1／2／4・同Nで8→4反復・別store・配置変更・15group fallbackの7遷移とestimated1056-node fallbackを確認した。synthetic rowはgeometry品質の認証と分ける。実Worldはdense16、rag4／sliding／Ball／Hinge各8、旧4substep PointRows dense4の52Tickで旧graph／新worker／serialの完全Save・全比較統計が一致。除外は実ScheduledJobCountだけ。dense／rag LoadとForkの16suffix Stepでは派生ScheduleReusedも除外した。

正規拘束故障は旧新、callback／finish故障は各一回、late DYNAMICS_BOUNDSは旧新で、Tick／完全Save／全公開統計保持・全drain・同scheduler再利用・serial一致retryを確認した。178凍結source Core／Native全verify bytes SHA256 `af2a384c73e213fd11b65f497a2b6e5eeaefb3d265d9e44e8d17734d31f30469` が一致。Core Build26.544秒・警告0／error0、Native publish成功。旧全suiteを反復しない。

同product paired warm16／measure16、自然GC・Step時計外の全thread割当検査。全測定統計・最終Saveを旧新と対向serial replayで照合し、fresh品質も計測外で確認した。別paired profile8を実行。16sampleのp95は最大と同じ。

|Runtime／fixture|主窓平均ms：依存graph→粗いcallback|中央値ms：旧→新|p95＝最大ms：旧→新|割当B/Tick：旧→新|
|---|---:|---:|---:|---:|
|Core dense64|16.446831→16.074831|16.6428→16.3519|18.7059→20.0624|725,886.0→633,848.5|
|Native dense64|17.722869→17.447450|17.8289→17.2352|18.8090→19.2030|725,312.5→633,744.5|
|Core rag4|2.041325→1.464300|1.5685→1.3761|8.7298→1.7752|95,909.0→81,483.5|
|Native rag4|2.368188→2.112350|2.2174→2.1321|2.9101→2.3893|113,972.5→99,619.5|

dense末尾は248→3callback、ragは64→2。最大幅36のdenseでも72回の色同期は残る。別profile denseはCore Total12.169→11.359／Solver3.927→3.585ms、Native Total18.753→18.760／Solver5.026→5.038msで利益なし。rag別profile TotalはCore1.491→1.300／Native2.330→2.142msと減った。主窓とprofile・19.2bの別product間にも時間差があり、違う窓の値を連結して倍率を算出しない。

割当とragの利益は保持するが、今回の密集箱目標では両主窓平均の短縮が約1〜2%に留まり、両最大悪化とNative別profileの結果から、rendezvousの複雑さを通常経路へ追加する利益が不足したと判断した。良い結果まで再測定せず、試作を保存し、今回の3fileだけを19.2b受理済みledgerへbyte一致で戻した。CoarseJobsStagesはproductionから削除し、受理済みCore／Physics／Probe177source全一致を確認。復元後に旧成功検査を繰り返さない。

原本は `artifacts/physics-large-world/stage19-coarse-jobs-v1/`。私有Build／product／CLI cache170,006,895bytesを削除し、完全同一verifyはSHAとrun記録を残して一本化した。試作は `stage19-foundation-design/coarse-jobs/tracked.patch` とCLI／helperの `wiring.patch`、設計とmanifestへ保存。mixed CRLF contextのため適用は `git apply --ignore-space-change`、同flagのdry runは成功。重複するsourceコピーは削除しpatchから再構成する。共有tools／packagesは維持する。

今回の根本改善は、1×8への必要処理量削減と独立最終検査の型別所有へ移った点。Box cold face seedは未Build、一般SIMD numerical batch・衝突／品質の一括数値処理、制作World／ECS接続は残る。同期数だけで密集箱の不足を解消できたとはしない。

最新19.2bは[独立最終検査のBox準備・作業領域](../spec/physics-fresh-quality-v1.md)。177同source Core／Nativeで境界12case・World32完全Save／全統計／全fresh接触field、worker8・Load／Fork16・最終capacity失敗保持／drain／retryと全verify bytes一致。dense短窓平均Core14.097→12.070／Native18.304→17.398ms、割当約2.26→0.725MB/Tickとして採用。Nativeの64Hz15.625msは未達。次は同じcolor数値順を保つ粗いworkerで投入・同期費用を比較する。以下19.2a以前の「最新」「次」は履歴。

## 工程19.2b：最終検査のBox準備と一時配列をWorldで所有する

最終品質の検査回数を減らさず、candidateの現在姿勢から独立tight broadphaseを取り直す経路を保持した。Box／BoxとBox／Planeだけ既存prepared kernelへ接続し、World私有のPreparedBox・mask・workspace・sort／output配列を再利用する。初回使用時の姿勢準備は各Box一回、maskは検査ごとclearする。非Boxは旧generic経路、外側の旧collision Jobs scopeと公開Contacts getterも旧builderを使う。

canonical pair／Plane順・除外・全接触fieldを維持し、sortの完全key tieへ元ordinalを加えて旧stable orderingを保った。旧capacity guardの位置とSHAPE／WORLD_SCALE診断を維持し、全接触残差とJoint診断を従来どおり検査する。Solver候補・swept bounds・warm接触や古い姿勢を最終品質へ流用しない。公開設定・Statistics・Snapshot v4・数値算法は不変。

`-Probe FreshQuality`。raw／Geometry×微小gapの12World、dense16・回転primitive6組の混在8・rag4の8Tickで全fresh接触field／順・完全Save・全公開統計を旧新照合した。workers1／2の8Tick、dense／混在LoadとForkの16suffix Stepも一致。実Box work後の最終capacity0失敗を旧新で発生させ、Tick・完全Save・全統計保持、drain後scheduler再利用・対向serial retryのSaveと全fresh接触一致を確認。新数値算法ではないため既存energyや旧数学／codec／Box全suiteは反復しない。

177凍結sourceのCore／Native全verify原本bytes SHA256 `b67eb9e34f8c9c65ebf7942ece1d7f6825ab374deaa1f6f156763cbb01a9f0f9` が一致。Core Build警告0／error0、Native publish成功。Core Build21.408秒、同source一致を測定後に確認した。

同product paired warm16／measure16、別profile8、自然GC。Step時計からSave／getter／品質と全thread割当取得を外し、対向serial replayで全測定統計・最終Save／fresh接触を確認した。

|Runtime／fixture|主窓平均ms：旧配列→私有scratch|中央値ms：旧→新|p95＝最大ms：旧→新|割当B/Tick：旧→新|
|---|---:|---:|---:|---:|
|Core dense64|14.097219→12.070281|13.7415→12.0062|16.6189→12.6577|2,286,745.0→725,880.5|
|Native dense64|18.304100→17.398131|18.1448→17.1840|19.7475→19.2652|2,259,920.5→725,312.5|
|Core rag4|1.787931→1.490075|1.4074→1.4090|6.5525→2.0194|100,549.0→95,903.5|
|Native rag4|2.375469→2.399881|2.4178→2.2120|3.3451→3.9641|119,604.5→113,969.5|

別profileのdense最終検査はCore3.412→2.820／Native5.841→4.903ms。主な対象のdenseで両runtime時間・割当が減ったため実験Batchedへ採用する。ragはBox4個のPlane判定しか対象がなく、Core中央値・Native平均／最大の悪化も保持し、全Scene速度向上としない。短窓Core denseは全16sample予算内だがNative平均は超過、安定64Hz／host60FPSや数千active・512ragの証明ではない。

原本は `artifacts/physics-large-world/stage19-fresh-quality-v1/`。測定sourceの一致後に私有Build／product／CLI cacheを削除し、完全同一verifyはSHAとrun記録を残して一本化する。次は旧color順と失敗順位・全drain後公開を維持した一括worker試行。Box speculative face seed／Tick間manifoldは19.1選択budgetにはNarrowphase回数削減がないため保留する。

最新19.2aは[拘束配置と接触Featureの寿命分離](../spec/physics-schedule-cache-v1.md)。175同source Core／Nativeで10直接Jobs遷移・World32全Save／統計、workers8・Load／Fork16・旧新失敗保持／drain／retryと全verify bytes一致。回転混在で実Featureだけの変更1Tickを観測し、配置／graphを保持した。dense／rag主窓は対象Feature変更0なので速度差を今回の効果としない。依存関係の整理として実験Batched内に保持。19.1の1×8と同じ数値結果で、密集64Hz・制作移行は未達。1substepでSolver Narrowphaseは既に1回となったため、次は独立fresh最終接触検査の型別処理・作業領域を優先する。Box speculative face seedと粗いworkerは後続。以下19.1以前の「最新」「次」は履歴。

## 工程19.2a：接触キーと並列配置の寿命を分ける

19.1凍結・整理後、旧Feature一致の失効条件をcolor／graphの依存関係から外した。全Body IDとDynamic区分、件数と順序付きKind／Index／Dynamic A/B／RowStart／RowCount／JointIdは維持する。featureが変わっても署名が一致すれば元のstable colorとgraphを保持し、最新のnumerical rowと実行storeから解く。warm辞書／Impulse・数値順・codec・公開既定は不変。毎Prepareの所有proofとcanonical failure scan／全drain後公開も維持する。変わる公開統計ScheduleReusedだけを旧新比較から除外した。

`-Probe Schedule`、1substep×8反復。直接width32のJobsで10遷移を確認：同じ行、Featureのみ、最新腕／target、Dynamic endpoint、未使用BodyのDynamic区分・ID・件数、接触件数、同件数で面の行配置変更、摩擦eligible0への変化。Featureだけの変更では旧rebuild／新reuse、行・Body変更では両rebuildとなり、全Body／全warmとcolor／proof／実Job数は一致した。古い腕・targetの対照が別結果になるため、保持graphが新rowを実際に読んだことも確認した。

Worldはdense16Tick・rigidに回転した6primitive pair8Tick・rag4の8Tickで完全Save・全比較統計一致、実6pair接触を確認。workers1／2の8Tick、dense／混在Load・Fork16suffix Stepも一致。旧新各1caseのlate DYNAMICS_BOUNDSでTick／全統計／完全Save保持、実wide Jobsを使うretryとdrain後scheduler再利用も確認。175同sourceのCore／Native全verify原本SHA256 `d7b62559a27b30a9ead1197c901fc0ab84bb03dffd2fbc9624af822ddae2530e` が一致。Core警告0／error0、Native publish成功。成功済み旧全suiteは反復しない。

診断は最後のaccepted Prepareだけ。二重solver ownerは交互に使い、Feature変更は当該ownerの前回Prepareとの比較であって必ずしも直前World Tickではない。回転混在でFeature-only1Tick・reuse旧1／新2を観測。dense16は両reuse0、rag8は両6。Count等で署名が失敗した際のChangedContactKeys0はキー不変を認証しない。

同product paired warm16／measure16、別profile8、自然GC。対向serial replayで全測定Tick統計とfresh品質・最終Saveを計測外照合した。両Costの最終保存hashは19.1受理1×8とも一致。

|Runtime／fixture|主窓平均ms：Feature比較→構造比較|中央値ms：旧→新|p95＝最大ms：旧→新|割当B/Tick：旧→新|
|---|---:|---:|---:|---:|
|Core dense64|14.722938→14.201569|14.3904→14.0647|17.7493→15.2004|2,286,745.0→2,286,739.5|
|Native dense64|17.994375→17.733319|17.8730→17.7657|18.8516→17.9754|2,259,920.5→2,259,920.5|
|Core rag4|1.807450→1.487213|1.4476→1.4643|6.5029→1.7191|100,549.0→100,543.5|
|Native rag4|2.300163→2.183125|2.0818→2.0588|2.8872→2.9558|119,625.5→119,601.5|

主窓のFeature-only対象は両fixtureとも0、ragのreuse11／graph保持11も旧新同じ。時間差を今回の再構築削減の効果へ帰属しない。Native dense別profile Total17.893→18.728ms・Solver4.271→4.781msと逆方向も保持する。数値結果を変えず正しいcache依存へ整理する構造として採用し、速度改善は未確定。Narrowphase／行準備を減らした変更ではない。

原本は `artifacts/physics-large-world/stage19-schedule-v1/`。今回の私有Build／product／CLI cacheは整理し、同一verify原本は一本化する。共有tools／packagesは維持する。19.1でsubstep反復を減らした結果、cold Specによる「4回を1回へ」の利益は選択1×8には適用できない。次は独立final broadphase／現在姿勢を維持したfresh Box判定のbatch・workspace化へ進み、幾何cacheを使って検査そのものを省くことはしない。

最新19.1は[処理量を減らす構造改善](physics-work-reduction-plan.md)の[予算比較](../spec/physics-batched-work-budget-v1.md)。事前固定7候補の品質から1substep×8反復を選択、174同sourceのCore／Nativeで全verify bytes一致。dense64短窓平均38.235→12.474／55.462→18.217ms、rag4は4.625→1.863／6.781→1.959ms。公開既定4×8は維持。Core密集平均は15.625ms未満だが最大19.170ms、Native平均超過で安定64Hzは未達。まず必要回数の削減に大きな効果があり、次はFeatureと拘束配置の寿命分離、Box face seed、粗いworker。以下18.4e以前の「最新」「次」は履歴。

## 工程19.1：必要なsubstep・反復数を品質から選ぶ

2026-10-10の「そのように進めて」に従い、開始 `6b4b219` のphysics専用checkoutで実施した。[契約](../spec/physics-batched-work-budget-v1.md)の4×8対照、4×4、4×2、2×4、2×2、1×8、1×4を固定し、SurfaceManifolds／SweptPairs／LocalBlocks／Coloredと既存softness／回復速度を維持。選択は固定順位だけで行い、Costから候補を選ばない。

各候補の9fixture×32Tickとprimitive混在／既存1m/s接近各16Tickを評価した。接触1/128m、Joint anchor／axis／limit1/64、最小支持1/1024mを緩めず、実接触・滑り／spinの減衰・Hinge limit到達も確認。1×4はrag4で12Tick目に接触残差36,054,372raw（約8.395mm）が上限33,554,432rawを越えた。他6候補はprimaryを通過。より優先する2×2は無入力rag1の15Tick目でenergy増加4,615,990,650raw（約1.075J）が既存1/4Jを越えたため拒否。対照と選択1×8はrest Box／Sphere／rag1の各64Tickを通過した。残り4×4、4×2、2×4のenergyは未実行で、全面受理済みとはしない。

選択1×8は320Tickのserial／Jobs4完全Save・全比較統計、dense／ragのworkers1／2計32Tick、Loadと2Forkの48suffix Stepで一致した。serial対Jobsの実投入Job数、再開時の派生ScheduleReusedだけを該当比較で除外。実wide Joint JobsとBox接触面を通った後のDYNAMICS_BOUNDSでもTick／全統計／Save保持、drain後scheduler再利用、独立serialへのretry保存一致を確認した。

同174凍結sourceのCoreCLR／NativeAOTで全verify原本bytesが一致、SHA256 `0dd419bb16100cde8ee5a8301b8d29faeb64985404fca10b7152720ca5cb5ad2`。Core Build警告0／error0、Native publish成功。既知TaskHost制約を避けNative Buildだけ同source／既存local packageで制限外実行した。旧数学／codec／Surface等全suite、GPU／SDK／Gameは反復していない。

### 短窓の全Tick費用

同productで対照と候補を毎Tick交互に先行させ、warm16／measure16、Jobs4・自然GCで比較。Step時計内にSave／getter／品質／JSONは置かず、全thread割当取得も時計外。各設定の独立serial replayで全測定Tick統計・fresh品質と最終完全Saveを照合した。設定間の軌道一致は要求しない。

|Runtime／fixture|平均ms：4×8→1×8|中央値ms：4×8→1×8|p95＝最大ms：4×8→1×8|割当B/Tick：4×8→1×8|
|---|---:|---:|---:|---:|
|Core dense64|38.234669→12.473806|34.8471→11.3899|76.5793→19.1697|2,830,780.5→2,267,360.5|
|Native dense64|55.461756→18.217194|54.5055→18.0163|62.0739→19.2553|2,818,108.5→2,259,920.5|
|Core rag4|4.625200→1.862569|4.4544→1.3703|5.4093→7.2410|289,521.5→108,165.0|
|Native rag4|6.780756→1.958669|6.7094→1.9706|7.5655→2.0303|305,001.5→119,604.5|

別warm16／profile8のdense工程平均はCore：Collision10.485→2.586、準備6.452→1.553、Solver13.187→3.094、最終品質3.477→3.476ms。Native：18.912→4.684、11.082→2.656、18.152→4.331、6.255→5.952ms。Solver反復32→8、Solver Narrowphase4→1・最終独立1を含む合計5→2、準備4→1が大きい削減原因。残る最終品質は新Solverの接触を再利用せずfresh検査する。dense64は8×8の密な床配置であり、64段stackや任意Sceneの保証ではない。

今回の明示Batched試用には1×8を受理する。既存APIの設定値・codecを使い公開既定4×8は変更しない。Core平均は64Hz予算内でも最大超過、Native平均18.217msは予算15.625ms超過。Core ragの最大悪化も保持し、長期・host60FPS・任意CCD／512ragを認証しない。

原本は `artifacts/physics-large-world/stage19-budget-v1/`。174対象source一致を確認してから私有Build／product／CLI cache167,182,530bytesを削除。Native verifyの完全同一502,898bytesだけはSHAとrun記録を残してCore原本へ一本化した。共有tools／packagesと異なるCost原本は保持する。後続19.2のsource／productはこの凍結実測と分ける。

最新18.4eは[Box SAT軸のFace clip再利用試作](../spec/physics-box-face-axes-v1.md)を両Runtimeで確認し、通常採用を見送った。174同sourceで18pair＋Plane全field・37Tick全Save／全統計、worker8・Load／Fork16、失敗保持／drain／retryと全verify bytes一致。dense主窓平均Core34.205→36.120ms、Native55.121→54.675ms、両p95悪化・割当同量。別profileのCollision短縮を保持するがwhole Tickの安定した改善は不足。試作を保存しproduction173sourceへbyte復元、必要な小原本以外のprivate cacheを削除する。次の候補は衝突専用RoundRatio(Int128)の商・剰余一回化。密集64Hz・数千active Body／ECS制作移行は残る。以下18.4d以前の「最新」「次」は履歴。

## 工程18.4e：SAT正規化済み軸を同pairのFace clipへ再利用する試作

2026-10-10の「よろしく」「続きを」に従い、開始HEAD `302b910` のphysics checkoutで一件を試した。BoxWorkspaceの元SAT index0〜5でNormalizeが成功した直後、CanonicalAxis前の値を私有6slotへ記録。Facesでreference Aならoffset0、Bならoffset3から同じraw符号の軸を取り、元のsign乗算を行った。raw center／planePoint・extent、SAT15軸の評価順・strict winner／tie・early return、clip side順・境界・Q32丸め、Featureと全接触出力を維持し、実行した最大4sideの再Normalizeを省いた。先に6軸を評価せず、edge／Plane・Spec初回seedと独立fresh最終品質は元経路を維持する。

Facesまで来るpairでは全6slotが上書き済みで、早期拒否やedge・失敗後の古いslotを読まない。World逐次collisionの私有workspaceでSolver Jobsと共有せず、別World／Forkは別owner。Load／Reset／Snapshotへ派生軸をコピーしない。friend旧対照はslot記録を省きsideごとのNormalizeを実行した。公開設定・v4／fingerprint・全Statisticsは不変。

診断counterはworkspaceでは最後のBetweenだけ、Worldではouter Step入口から試行した全Betweenの実行side合計。途中失敗やSpec再試行の部分workも含み、受理された最後Prepare phase・保存authorityと区別する。AgainstPlaneはcounterを変更せず、WorldはBetweenだけ合算する。

### 必要な差分確認

試作版 `eng/verify-physics-batched-foundation.ps1 -Probe FaceAxes`。174凍結sourceのWindows x64 CoreCLR／NativeAOT Build成功、compiler警告／error0、測定時workspace一致。両verify全bytes SHAは `062bc78a2ebef065e79448532c97fcc5dd6cb52a20a873a6e4dd4ee9f1cdd09a` と一致。Nativeは既知sandbox TaskHost制約を避け、同source／既存local packageのみ制限外publishした。現行helperはproduction復元時に元へ戻したため、再現は保存prototypeを使う。

直接18pair＋1Planeを旧side Normalize／新slot／独立public配列oracleの全接触fieldで照合した。reference A12／B2、edge Feature1、empty3、4点11、実行56sideを観測。canonical ID／引数反転、一般3Dと負raw軸、strict tie、64／65margin境界、raw／Geometry4組合せ、edge・空→Plane→Faceの同workspace再利用を含む。旧234pair等の成功suiteは反復しない。

Worldはdense16／回転raw・Geometry混在8／rag4の8／実Spec fallback1／Point・Plane4の37Tickで、両Jobs4の完全Save・全Statisticsが一致。dense workers1／2計8Tick、dense／混在のLoadとFork計16Stepも一致。fresh接触1/128m、Joint anchor／axis／limit1/64を維持する。dense実43,820side・混在380side、plane-only負対照は0、実Spec fallback1を確認。旧新各1caseの実Box面処理後のlate DYNAMICS_BOUNDSでTick／統計／完全Save保持、drain後scheduler再利用と反対経路serial referenceへのretry Save一致も通った。retryのJob統計はserial参照と比較しない。

初回v1はkernel第3 reference-bの半幅S/10が公開raw最小S/8未満でRIGID_DEFINITIONを返した。最初2pairだけ完了、World・Cost・Nativeは未実行。Probe入力だけS/8へ訂正しrefBとID反転refAの条件を保持、上限やengineは変更しない。v1失敗report・Build摘要・ledger SHAを保持する。

### 短窓費用と通常採用見送り

Surface／Swept／LocalBlocks／Colored Jobs4、sub4×iter8と前工程の構造を固定。同productで旧新をwarm16から各Tick交互に実行し、先行順も各Tick交代、measure16。主窓の工程時計は無効、自然GC／JIT、全thread割当取得は各Step時計の外。両World常駐の短窓で、CPU競合／JIT等の寄与を全て分離するものではない。対向経路の完全最終Save・全測定Tick統計と独立fresh品質は計測外で確認した。

|Runtime／fixture|平均ms：旧→再利用|中央値ms：旧→再利用|p95／最大ms：旧→再利用|割当B/Tick：旧→再利用|
|---|---:|---:|---:|---:|
|Core dense64|34.205256→36.119569|33.5222→33.4241|38.5548→55.4792|2,830,778.5→2,830,778.5|
|Native dense64|55.120900→54.674956|54.8445→54.1764|57.0105→59.6725|2,818,108.5→2,818,108.5|
|Core rag4|6.587569→5.937731|6.3204→5.8323|11.4451→7.5597|259,031→259,025.5|
|Native rag4|6.782994→6.809381|6.754→6.7213|7.1444→8.0008|305,004.5→305,001.5|

denseの全試行Step合計は両Runtimeとも43,988sideの旧Normalize／新再利用が一致。rag主窓は両経路とも対象side0のため、時間差を今回の再利用の効果にしない。末尾Jobsはdense992／rag256で不変。16sampleのp95は最大と同じ。Core dense Gen0は3→4、Nativeは2→5だが、Core新最大55.4792msのTick21は各世代GC0であり悪化原因をGCと断定しない。

別paired warm16／profile8は次の通り。FinalQualityは新slotを使わない独立旧geometry検査を維持する。

|Runtime／fixture|Total平均ms：旧→再利用|Collision平均ms：旧→再利用|準備平均ms：旧→再利用|Solver平均ms：旧→再利用|
|---|---:|---:|---:|---:|
|Core dense64|37.306500→36.417138|11.077350→10.426038|6.758200→6.603225|14.901488→14.852638|
|Native dense64|56.746013→56.014150|19.292750→18.423263|11.083025→11.092088|18.827288→18.828250|
|Core rag4|5.914638→5.480338|0.299788→0.259575|1.762525→1.504000|3.051713→2.926963|
|Native rag4|7.391275→7.035513|0.406063→0.403375|2.312813→2.208163|3.403400→3.195525|

重複正規化の削除と数値一致は成立した。別profileでdense Collisionは両Runtime短縮したが、Core主窓平均約5.6%悪化・両p95悪化、Native主窓平均改善は約0.8%に留まり割当同量。通常経路へ採用する安定したwhole Tick利益が不足したため採用を見送る。良い結果まで再測定せず、試作patch＋1新sourceを保存し、productionのCore／Physics／Probe173sourceを開始時受理済みledgerへbyte一致で復元した。patch適用dry runも成功。復元後に旧成功suiteを反復しない。

原本は `artifacts/physics-large-world/stage18-face-axes-v2/` の両verify／cost・source/product ledger・identity・measured-source-match・production-restored・prototypeとcompletion／cleanup。v1は失敗摘要と小report、不要ledgerのSHAだけ。v1私有cache8,056,659bytes＋不要ledger37,262bytes、v2私有source／Build／product／CLI cache165,915,739bytesを削除し、合計174,009,660bytes（約174MB）を回収、22小ファイル約226KBだけを保持した。共有tools／packagesと過去原本は維持する。削除量と残す小記録はcompletion／cleanupへ記録する。

次に残る一件は `RigidCollision.RoundRatio(Int128)` の同じunsigned magnitudeに対する `n/d` と `n%d` をUInt128.DivRem等へまとめる候補。Normalize／CrossAxis／clip補間／midpointが使う小helperで、zero guard・符号・nearest-even・Int128.MinValue・checked Int64境界と例外順を維持する必要がある。JITが既に統合する可能性があり速度は未確認。既存PhysicsMathの2^32 shift／maskやFix64 DivRemを再提案せず、未対応の衝突専用helperだけを対象にする。edge BigIntegerの分母と補間積は単純Int128化不可、別工程。密集64Hz15.625ms／512ragdoll／数千active／ECS制作移行・host60FPS／長期は未達・未認証。

最新は18.4dの[接触と面warmの昇順照合試作](../spec/physics-warm-merge-v1.md)。176同source Core／Nativeで3構成の全Save・全統計122比較／worker8／Load・Fork24と5遷移、失敗保持・retry／全verify bytesは一致した。速度は安定せず、dense主窓旧→両mergeがCore38.056→65.650ms、Native55.826→54.903ms、rag Nativeも悪化。通常採用を見送り、productionを前回受理済みの173source／6903464へbyte一致で復元した。小さい再現試作と悪化原本を保持し、私有cacheを削除する。次はBox SATのpair内正規化済み軸をFace clipへ再利用する一件。密集64Hz・数千active Body／ECS制作移行は残る。以下18.4c以前の「最新」「次」は各時点の履歴。

## 工程18.4d：接触と面warmの昇順照合を試行し、通常採用を見送り

2026-10-10の「よろしく」に従い、開始HEAD `6903464` のphysics checkoutで試した。旧warmは厳密canonical昇順で、面warmも非重複group先頭キーの昇順。接触と面の独立local cursorが旧小キーを進め、一致indexを一回消費する方式へ、接触→面の順に置き換えた。通常mergeでは辞書を生成せず、旧対照だけlazy DictionaryのClear／Add／TryGetValueを使う。Body indexは対象外。normal／anchor／count／maskの採用条件、Impulse clamp、Q32計算順、v4／fingerprint・全Statisticsを保った。

separated接触とeligible0面は元位置でlookupを飛ばし、次に検索するキーが旧要素を進める。mixed面の先頭だけseparatedでもgroup先頭Featureを使う。cursorは各Prepareで0へ戻すlocalで、Load／Resetや拒否候補から持ち越さない。比較counterはaccepted最後Prepare phaseだけで、全substep／Tickや再試行の合算ではない。key hitはImpulse採用数ではない。

### 必要な差分確認

試作版 `eng/verify-physics-batched-foundation.ps1 -Probe WarmMerge`。176凍結sourceのWindows x64 CoreCLR／NativeAOT Build成功、compiler警告／error0、測定前workspace176file一致。両verify全bytes SHAは `28b2252419ed22f2e19f110945f97f8cd4c2453824b9d200a73f7384b520b036` と一致。Nativeは既知sandbox TaskHost制約を避け、同source／既存local packageだけ制限外publishした。現行helperのWarmMerge入口はproduction復元時に戻したため、再現は保存したprototype patchを使う。

同productの旧辞書、接触merge、接触＋面mergeの3構成を両Jobs4で比較。11case61Tick、旧対二候補の完全Save・全Statistics122組（JobCount含む）が一致。dense64、rag4、回転raw／Geometry、共有static A/B、Point／slide、準備済み面coordinate fallbackと実Spec再試行・positive gap／mixedを対象にした。追加worker1／2計8Tick、dense／回転／fallbackのLoadとFork計24Stepも一致。coordinate fallback16、実Spec fallback1とgap lookup省略を観測し、固定fresh接触1/128m／Joint1/64を維持した。

直接Solverを使う5遷移をPoint／Surfaceと3構成で確認。消滅／挿入と後続一致、空→生成→消滅→復帰、早い全離隔group・先頭離隔mixed面と後続一致、先頭Feature変更とnormal境界の分割／結合、ulong Featureのlong境界越えを含む。Prepare→WarmStartとSolve後の全WriteState／Bodyが一致し、後続phaseで非ゼロの法線と面摩擦warmが実際に採用されたことも検査した。

3構成各1caseのSolver後 `DYNAMICS_BOUNDS` でTick／統計／完全Save保持、drain後のscheduler再利用、反対経路のserial referenceとのretry Save一致を確認。旧新・両runtimeのheld／retry SHAも一致した。成功済み数学／codec／Box／Surface／Jobs失敗注入／GPU／Console／SDK全suiteは繰り返さない。

### 短窓費用と不採用の判断

Surface／Swept／LocalBlocks／Colored Jobs4、sub4×iter8と前工程の全構造改善を固定。同productの旧辞書→接触merge→接触＋面merge、warm16／measure16、自然GC／JIT、主窓工程時計は無効。対向経路の完全最終Save・全統計と全測定Tickの独立fresh品質は計測外。16sampleのp95は今回の最大と同じ。前工程の倍率と合算しない。

|Runtime／fixture|平均ms：旧→接触→両方|中央値ms：旧→接触→両方|p95／最大ms：旧→接触→両方|割当B/Tick：旧→接触→両方|
|---|---:|---:|---:|---:|
|Core dense64|38.055644→38.438056→65.650481|35.5909→35.8033→61.9536|51.0608→47.5939→94.3968|2,839,894→2,830,809→2,830,809|
|Native dense64|55.825869→54.304188→54.903006|54.6475→54.1067→54.0213|68.035→56.8652→61.8285|2,818,171.5→2,818,169→2,818,169|
|Core rag4|5.858438→7.599475→9.035519|5.3363→6.006→6.6335|12.2273→21.0823→30.4816|255,491.5→256,257→255,486|
|Native rag4|6.892300→6.809594→7.665913|6.7835→6.7899→6.8383|8.5138→7.3058→10.0751|301,465→301,462→301,462|

dense測定の最後Prepare sample合計はcontact lookup15,635／key hit13,295、surface lookup4,384／key hit3,490で全構成・両runtime一致。旧index entries15,656／4,384を、新merge比較17,996／5,278へ置き換えた。全Tickの実行回数ではない。ragの測定窓にもcontact／surface lookup72と非ゼロwarmがあり、末尾manifold0や検証先頭8Tickだけから全測定を無作用と扱わない。Jobsはdense992／rag256で不変、割当減は小さい。Core contact-only ragの割当増・Gen0増（0→1）も保持する。

別warm16／profile8の全体と準備（WarmStart込み）は次の通り。

|Runtime／fixture|Total平均ms：旧→接触→両方|準備平均ms：旧→接触→両方|
|---|---:|---:|
|Core dense64|50.677713→44.821600→40.361500|9.805375→7.914563→6.681425|
|Native dense64|56.094513→60.928488→59.772763|11.000288→11.641275→11.799188|
|Core rag4|5.427750→4.324050→5.514613|1.501538→1.127613→1.496138|
|Native rag4|8.462038→6.681813→7.115988|2.908088→2.122513→2.264200|

Core denseの主窓とprofileが逆方向、Native denseのprofileは主窓に反して悪化した。Core denseのprofileではCollision13.608→13.088→10.842、Solver20.846→19.097→17.715msも変わり、照合だけの寄与とは分離できない。Native dense Collision18.847→20.225→20.070、Solver19.032→20.601→19.792ms。計測順・JIT／GC／CPU競合等の寄与は未分離で、原因を断定せず、良い結果が出るまで再計測しない。

辞書依存と照合構造の削減自体は成功したが、通常経路へ採用するwhole Tickの安定した改善が不足した。接触だけもCore ragが悪化、面追加はNative ragを悪化させたため、両候補とも通常採用を見送り。productionのCore／Physics／Probe173sourceを前回受理済みledgerとbyte一致で復元した。数値を変えない試作でも性能悪化を無視して既定へ入れない。復元後の成功済みsuiteは繰り返さず、測定製品176sourceと復元production173sourceを別記録で区別した。

次はBox SATで既に正規化した6軸のCanonicalAxis前の値を、同じpairのFace clipで使う候補。現在Facesは同じ2軸を4sideで再正規化する。workspace私有slotへ記録し、SAT15軸順・winner／tie・early return、signとQ32接触出力を維持すれば最大4回のsqrt／divisionを省ける。Plane／edgeと独立fresh品質検査は対象外。edgeのBigIntegerは分母と補間積がInt128を越え得るため、単純置換せず別工程とする。密集64Hz15.625ms、512ragdoll／数千active Body／ECS制作移行、host60FPS・長期は依然未達／未認証。

原本は `artifacts/physics-large-world/stage18-warm-merge-v2/` の両runtime verify／cost、source/product ledger、identity、measured-source-match、production-restored、completion／cleanupと小さいprototype。弱いwarm assertionのv1 Buildは、非ゼロ再利用検査へ強化する前にsupersedeし、verify／costを実行していない。v1はBuild摘要・理由・不要ledgerのSHAだけを保持し、private cache8,065,242bytesと不要ledger37,685bytesを削除した。v2のprivate source／Build／product／CLI cache166,520,810bytesも削除し、今回合計174,623,737bytes（約175MB）を回収、22小ファイル約307KBだけを保持した。prototype patchのbaseline適用dry runも成功。共有tools／packagesと過去の原本を維持し、削除量をcleanup.jsonへ記録する。

最新は18.4cの[接触面の対角応答再利用](../spec/physics-surface-metric-reuse-v1.md)。MakeRowのpre-softness kを直後の面XX／YYへ使い、同じ自己metricの再計算を削除した。173同source Core／Nativeで全Save・全統計61Tick、worker8、Load／Fork24、強制coordinate fallback16・実Spec再試行1、旧新late失敗保持／drain／retryと全verify bytes一致。dense同product短窓平均36.613→34.358／57.269→56.368ms、Core別profileの全体・準備悪化とrag Nativeの割当微増を保持する。実験Batched内採用、密集64Hz未達。次は接触warmの辞書再構築／lookupを昇順mergeへ置換し、その後に面warmへ適用する。cold Spec／一般bulk／SIMD／active・ECS制作移行は後続。以下18.4b以前の「最新」「次」は各時点の履歴。

## 工程18.4c：接触面の対角応答を直後の連立準備へ再利用

2026-10-10の「つぎよろ」に従い、開始HEAD `0465ce7` のphysics checkoutを再利用した。MakeRowのkとBlockMetric(row,row)は、同じmass条件とresponseを使う同じ左結合Q32式。元のresponseA→B→k→正値検査→softness加算／scalar逆数の後、pre-softness k.Rawをoutで返す。Surface X→Y→Twist順を保ち、元のTwist後のXX／YY checked softness加算へ再利用する。両scalar逆数、別々に丸めたXY／YXとSymmetricAverage、coupled逆行列／coordinate fallback、warmと全Solver処理を維持する。ScalarRowサイズ・公開設定・v4／fingerprint・全統計・旧World／制作入口は変更しない。

内部旧自己metricスイッチは両Solver ownerへ設定する。counterは最後に受理されたPrepareSurfaces phaseだけで、eligible面につきX／Yの2行を数える。全substep／Tick／拒否候補やSpec再試行の総計ではなく、Save／公開Statisticsへ追加しない。out値はlocalで直後に消費し、Snapshotや次phaseに残さない。前工程の行列共有・Box workspace・Job融合は旧新の双方で使用する。

### 必要な差分確認

`eng/verify-physics-batched-foundation.ps1 -Probe SurfaceMetric`。173凍結sourceのWindows x64 CoreCLR／NativeAOT Build成功・compiler診断0、最終workspace173fileも一致。両verify全bytes SHAは `28d5be10d3f5a90acdd41151269c6058d19db7d3294d5ce3e7d08f3f7304ca00` と一致した。Nativeは既知sandbox TaskHost制約を避け、同source／local packageのみ制限外publishした。

11case61Tickを両Jobs4で完全Save・全Statistics（JobCount含む）比較。dense64、rag4の短いJoint対照、Plane spin／slide、回転raw／Geometry、共有static A/B、Point無作用対照、softness0、準備済み面の強制coordinate fallbackと実Spec再試行を含む。追加Jobs1／2各4Tick（計8）、dense／回転／fallbackのLoadとFork各4Tick（計24Step）も一致。強制coordinate fallback16、実Spec fallback1を観測し、fresh接触1/128m／Joint1/64を維持した。自然な特異配置・算術overflowの全認証ではない。

旧新各1caseのSolver後 `DYNAMICS_BOUNDS` でTick／統計／完全Save保持、全drainとscheduler再利用、反対準備経路のserial referenceとのretry完全Save一致を確認した。初期／retry SHAも両経路・両runtimeで一致。成功済み数学／codec／Box kernel／前工程Jobs失敗注入／GPU／Console／SDK suiteは反復していない。

### 同productの短窓費用と採用判断

Surface／Swept／LocalBlocks／Colored Jobs4、sub4×iter8を固定。旧自己metric→対角再利用、warm16／measure16、自然GC／JIT、主窓の工程時計は無効。対向経路の完全最終Save・全統計と全測定Tickの独立fresh品質は計測外。16sampleのp95は今回の最大と同じ。前工程の倍率と合算しない。

|Runtime／fixture|平均ms 旧→新|中央値ms 旧→新|p95／最大ms 旧→新|割当B/Tick 旧→新|
|---|---:|---:|---:|---:|
|Core dense64|36.61276875→34.3581|35.0033→33.7739|48.3391→36.0819|2,833,561→2,830,809|
|Native dense64|57.26895→56.3675625|56.9055→55.859|60.7343→60.243|2,818,171.5→2,818,169|
|Core rag4|5.28188125→4.913425|4.874→4.9028|10.1803→5.3924|255,491.5→255,486|
|Native rag4|7.629775→7.2792625|7.6629→7.0791|8.8338→8.4103|301,486→301,528|

dense主窓平均は約6.16%／1.57%減、中央値は約3.51%／1.84%減。denseの最後Prepareサンプル計8768行、ragは144行が、旧self metricから新reuseへ一致して移った。rag検証先頭8Tickは0でも、測定17〜32Tickには面があり無作用窓ではない。末尾のrag manifold0だけから全窓の経路非使用を推定しない。Jobsはdense992／rag256で同じ、割当を減らす変更ではない。Native ragは42B/Tick増、主窓Gen1は0→1回。Core rag中央値は約0.59%悪化し、平均だけを普遍倍率にしない。

別warm16／profile8のdense TotalはCore34.1783625→43.4285125msへ悪化、Native57.2639125→56.0627375ms。準備（WarmStart込み）は6.526375→8.238125／11.515775→11.26045ms、Solver（Jobs待ち／warm finish込み）は13.0770375→16.78815／18.93045→18.43685ms。CoreはCollision10.3918875→13.17675、FinalQuality3.3571→4.200875msも増えた。計測順・JIT／GC／温度等の寄与は未分離で、主窓の改善を準備計算だけの確かな倍率にしない。

rag別profile TotalはCore6.474325→4.437msへ減少、Native7.119575→7.31425msへ悪化。準備1.7804→1.2296625／2.3298125→2.30665、Solver3.362575→2.3069／3.123725→3.4186125ms。これらの逆方向と割当微増を保持し、成功するまで再計測しない。

全数値・全統計一致と自己metricの重複除去、両runtime主窓の小さい改善を根拠に実験Batched内で採用する。新dense34.358／56.368msで64Hzの15.625ms、512ragdoll／全active数千Body／host60FPS・長期は未達／未認証。次は接触warmのcanonical昇順を使って辞書のClear／Add／lookupを独立cursorのmergeへまとめ、その後に面warmへ適用する。キーの追加／削除・Feature変更・面分割・separatedやmask0からの復帰、Loadと失敗resetを短く対照する。面キーの昇順は、Loadの厳密接触warm順と増加する非重複groupの先頭キー一致で保証される。cold Spec距離、一般bulk／SIMD／activeとECS制作移行は別の残務。

原本は `artifacts/physics-large-world/stage18-surface-metric-v1/` の両runtime verify／cost、source/product ledger、runtime identity、completion、cleanup。私有source／Build／product／CLI cacheの165,191,301bytes（約165MB）を削除し、約191KBの13小JSONだけを保持した。削除量と保持量をcleanup.jsonへ記録し、共有tools／packagesと旧工程の証拠を維持する。

最新は18.4bの[拘束準備と単一range Jobs](../spec/physics-preparation-jobs-v1.md)。接触点／面centroidのconjugate行列を準備phase内だけBody別に共有し、幅16以下の色のrange＋finishを一つのJobへまとめた。172同sourceのCore／Nativeで162組完全Save・統計比較、worker8Tick、Load／Fork64Step、worker失敗注入／late失敗の保持・drain・retryと全verify bytesが一致。dense別profileの準備は旧→行列共有で9.292→6.781／17.293→12.842ms、rag Jobs320→256、混在160→128。dense観測最大／末尾Jobs992維持で融合の速度寄与は未確定、rag別profileとNative p95の悪化も保持する。実験Batched内に採用、密集64Hz未達。次は面準備の対角応答再利用、cold Spec／一般bulk／SIMDは残る。以下18.4a以前の「最新」「次」は各時点の履歴。

## 工程18.4b：拘束準備の局所行列共有と単一range Jobs融合

2026-10-10の「つぎよろ」に従い、開始HEAD `94d435f` のphysics checkoutを再利用した。接触点localA/Bと面centroidの元 `Conjugate().Rotate` を、同じconjugate quaternionから作るBody別行列へまとめる。Rotateと同じToMatrix3→Transform、checked／RNEと初回評価位置を維持し、元のforward行列transposeで代用しない。各Solver ownerが私有行列／validを持ち、毎Prepareでvalidを破棄、lazy初回生成する。準備中の姿勢は不変で、次substep・再試行では生成し直す。ResetFrom／Snapshotへ派生行列をコピーしない。

Jobsは変更前から全色・全反復を一つのgraphへまとめ、Schedule／Completeはsubstepごとに一回だった。今回削るのは幅16以下の色の別finish nodeであり、同じrange順→canonical失敗scanを一つのcallbackで実行する。幅17以上の並列range＋join、色間の依存barrier、旧1024node予算でのserial fallback、全worker drain後の候補Store解放を維持する。公開設定・v4／fingerprint・数値順を変えず、ScheduledJobCountだけは実node数の派生統計として減り得る。

### 必要な差分確認

`eng/verify-physics-batched-foundation.ps1 -Probe PreparationJobs`。Core／Physics／Probeの172凍結source、Windows x64 CoreCLR／NativeAOTでBuild成功・compiler診断0。最終workspace172fileも凍結manifestと一致。両verify全bytesのSHAは `34a32ef60670acc5f153d7411292b208c1fcc904f26687b06e2a08bc96f94fb5` と一致した。identityのscope文言は実際に存在するfocused field照合へ修正し、実行していないmath／codec suiteを認証しない。

同productの旧準備／旧graph、行列共有／旧graph、行列共有／融合graphの三構成。9fixture81Tickで旧→二構成の完全Save＋ScheduledJobCount以外の統計162組が一致した。dense64／rag4、回転raw／Geometry混在、spin／Point、static A/B共有、実Speculative再試行1回を含む。追加Jobs1／2各4Tick（計8）、Load／Fork各末尾4Tick（計64Step）も一致し、fresh接触1/128m・Joint1/64を維持した。

共有static支持Box32＋Ball16のfixtureは実際にwide32／narrow16の二色を持ち、旧160→新128Jobs/Tick。rag4の観測最大／末尾Jobsは320→256、denseは992を維持した。wide／narrow各旧新の4caseで、選択色の最初／最後に異なる失敗を注入し、実range catch／FinishColorがcanonical最初のCodeを採ること、Tick／統計／完全Save保持、drain後scheduler再利用、注入解除後のretry Save一致を確認した。自然な算術overflowの新規認証ではない。Solver後のlate `DYNAMICS_BOUNDS` も保持・drain／retryが一致。成功済み数学／codec／Box kernel／GPU／Console／SDK suiteは反復しない。Nativeは既知sandbox TaskHost制約を避け、同source・local packageだけを制限外publishした。

### 同productの短窓費用と採用判断

Surface／Swept／LocalBlocks／Colored Jobs4、prepared Box／面Body local、sub4×iter8を固定。以下は旧→行列共有→行列共有＋融合、warm16／measure16、自然GC／JIT、主窓の工程時計は無効。対向経路の完全最終Saveと全測定Tickの独立fresh品質は計測外。16sampleのp95は今回の最大と同じ。前工程の倍率と合算しない。

|Runtime／fixture|平均ms：旧→共有→共有＋融合|中央値ms：旧→共有→共有＋融合|p95／最大ms：旧→共有→共有＋融合|割当B/Tick：旧→共有→共有＋融合|
|---|---:|---:|---:|---:|
|Core dense64|44.236975→35.02794375→36.09033125|43.1364→35.2934→35.0807|59.5034→37.2568→44.1821|2,840,764→2,830,809→2,830,809|
|Native dense64|67.68145→67.42043125→57.9029125|64.0023→63.9691→56.1411|84.995→113.3817→64.7397|2,818,171.5→2,818,169→2,818,169|
|Core rag4|5.2756375→4.62374375→4.31915625|4.841→4.5541→4.236|10.7651→6.5537→4.811|269,036→269,030.5→255,486|
|Native rag4|7.67524375→7.470475→7.1319875|7.6303→7.0351→6.9096|8.7603→9.204→9.197|314,854.5→314,830.5→301,462|

別warm16／profile8のdense準備はCore9.2917625→6.7811875→6.7738125ms、Native17.29335→12.8415375→11.7146375ms。旧→行列共有の約27.0%／25.7%減は重複行列生成の削減と整合する。Totalは38.665175→36.18335→34.19645／67.129→63.8157→58.1160625ms、Solver（Jobs待ち／warm finish込み）は14.284375→14.297975→12.454125／21.1232125→21.621675→20.25775ms。最大／末尾Jobs992は同じで、全測定Tickのnode内訳は記録していないため、Solver時間差を融合の効果と断定しない。

rag別profile TotalはCore4.2106875→4.4869125→4.5192375、Native7.0676875→7.2467→7.1613875msで旧より悪化した。Solverも2.220875→2.3529125→2.4120875／3.238775→3.334125→3.3549875msで改善を裏付けない。Native主窓ragの最大も8.7603→9.197msへ悪化し、dense行列共有のみの113.3817ms外れ値を保持する。計測順・JIT／GC／温度の寄与を未分離とし、安定倍率や純粋な同期費用の認証にはしない。

完全数値一致、両runtimeの準備重複削減、rag／混在のnode削減とrag割当約13.4KB/Tick減を根拠に、実験Batched内で採用する。既定Point／旧World／制作入口は維持。新構成dense平均36.090／57.903msで、64Hzの15.625ms／512ragdoll／全active数千Body／host・長期は未達・未認証。次の小さい施策は、面のMakeRowで求めた対角kを直後の同一BlockMetric(X,X)／(Y,Y)へ再利用する案。warmのcanonical索引、cold Spec距離、一般bulk／SIMDとactive／ECS制作移行は後続として区別する。

原本は `artifacts/physics-large-world/stage18-preparation-jobs-v1/` の両runtime verify／cost、source/product ledger、runtime identity、completion、cleanupへ保存した。私有source／Build／product／CLI cacheの164,794,937bytes（約165MB）を削除し、約207KBの13小JSONだけを残した。削除量・保持量はcleanup.jsonへ記録し、共有tools／packagesと旧工程の証拠は維持する。

最新は18.4aの[Box型別処理と出力再利用](../spec/physics-box-bulk-workspace-v1.md)。単一Boxの現在行列／raw軸をphase共有し、SAT／clip／Plane作業領域と接触出力を再利用する。170同sourceのCore／Nativeでkernel接触全field、89Tick完全Save、worker16Tick、Load／Fork56Stepと全verify bytesが一致。dense64の同product短窓平均42.649→35.536／66.499→60.958ms、割当約68%減。rag4の別profile悪化を保持し一般速度倍率にはしない。実験Swept内で採用、64Hz未達。次は拘束準備の共有とJobs同期費用の削減を検討し、cold Spec距離／一般bulk・SIMDは残務。以下18.3d以前の「最新」「次」は各時点の履歴。

## 工程18.4a：Box判定の作業領域と接触出力の再利用

2026-10-10の「つぎよろしく」に従い、開始HEAD `ac93df6` のphysics checkoutを再利用した。BEPUの型別pair処理とmanifold出力を参考にしたscalar Q32の第一段階。既存の型別候補列でBoxBoxだけをprepared kernelへ送り、BoxPlaneにも同じ準備を使う。現在root検証と包絡包含を保持し、毎substepの回転行列とraw三軸を一度準備する。Normalizeは旧SAT／clipと同じ評価位置で実行する。

Faceの四隅配列・clip List・候補List・Reduce Listとpair出力配列を、owner専用64slotの二面clip／候補と4接触へ置換した。4頂点から4clip各最大2倍の保守上限で、容量を幾何の浮動小数点近似に依存させない。strict SAT勝者、exact-zero cross、Q32のchecked／RNE、mask／Feature、uniqueと4点選択順は維持する。edgeは既存の厳密BigInteger演算と内部割当を残す。

Worldの接触bufferは65536以内で増容量し、毎phaseで件数0から構築してcanonical sortする。Solver.PrepareはReadOnlySpanを同期消費し、自己所有row／warmへ値をコピーした後にJobsを開始する。借用Spanを保持せず、失敗後の再試行でも全Box姿勢と件数を再作成する。Sphere／Capsuleを含むpair、Speculative初回geometry、最終fresh broad/narrowと公開Contactsは旧経路。Snapshot v4／fingerprint、公開設定・統計、既定Point／旧World／制作入口は変更しない。

### 必要な差分確認

`eng/verify-physics-batched-foundation.ps1 -Probe BulkBox`。Core／Physics／Probeの170同source、Windows x64 CoreCLR／NativeAOTでBuild成功・警告／error0。凍結sourceと最終workspaceの170fileも一致した。両verify report bytesのSHAは `4c4eb55b2d2ec23d5727104599ea1fb2a7e7b63cb93ce6a1d141ae4bc694cf24` と一致した。

元の配列SAT／List経路を独立oracleとして残し、234pair＋48Planeの接触全field、raw／Geometry4組合せを比較した。実観測は4点pair104、edge Feature57、referenceB Feature147、empty42。margin0／64／65と接触境界、1raw回転、clip境界、ID逆順、workspace4→0→4、短Span6拒否の出力保持を確認した。

8fixtureの旧serial／新Jobs4で89Tickの完全Save＋決定論的統計が一致。dense64／rag4、raw／Geometry回転混在、S/B/C fallback、static A/B共有、Point対照、実Speculative→Swept再試行1回を含む。追加Jobs1／2各8Tick（計16）、Load／Fork各末尾4Tick（計56Step）も一致し、public Contactsを変更してもWorldは保持された。接触1/128m／Joint1/64mを維持する。

friend probeの低接触buffer上限で `BATCHED_CONTACT_COUNT` を発生させ、Tick／統計／完全Save保持、scheduler再利用、上限復旧後の旧経路とのretry一致を確認した。Solver完了後のlate bounds失敗も保持・drain／再使用・retry一致を確認する。worker内算術例外の新規認証ではない。成功済み数学／codec／GPU／Console／SDK／全旧suiteは再実行していない。Native Buildは前回既知のsandbox TaskHost問題を避け、今回の同source・local packageだけを制限外publishし、新規失敗はなかった。

### 同productの短窓費用と採用判断

両経路Surface／Swept／LocalBlocks／Colored Jobs4、面Body local、sub4×iter8を固定。同product内LegacyArrays→PreparedScratch、warm16／measure16、自然GC／JIT、主窓の工程時計は無効。対向経路の完全最終Saveと全測定Tickの独立品質は計測外。前工程の倍率と合算しない。

|Runtime／fixture|Legacy→新 平均ms|Legacy→新 中央値ms|Legacy→新 p95／最大ms|割当B/Tick Legacy→新|
|---|---:|---:|---:|---:|
|Core dense64|42.648875→35.5362625|37.2249→35.2509|80.8882→37.681|8,844,340.5→2,830,809|
|Native dense64|66.49859375→60.95823125|66.7456→60.3931|68.6792→66.1352|8,789,455→2,818,169|
|Core rag4|5.8392375→4.79529375|4.8142→4.5915|14.5003→5.8271|285,600.5→269,030.5|
|Native rag4|7.47021875→6.85909375|6.9178→6.873|11.1123→7.1339|335,422→314,830.5|

denseの割当はCore約68.0%／Native約67.9%減、主窓Gen0は12→4／11→4回。平均は約16.7%／8.3%減。ただしCoreの中央値は約5.3%減で、旧80.9msの外れ値を含む平均を一般速度倍率にしない。16sampleのp95は今回の最大と同じ。rag主窓平均は約17.9%／8.2%減でも、Native中央値は約0.65%減であり全用途の高速化を確定しない。

別warm16／profile8のdense TotalはCore36.5325→34.7906ms／Native63.8912→59.5894ms。Collisionは12.0670→10.5512／23.0578→18.7857msへ減り、密集Boxの配列／作業領域削減と整合する。新経路のConstraintPreparationは8.3558／15.6611、Solver（Jobs待ち込み）は11.9017／17.8286、独立FinalQualityは3.2060／5.9124msで、残る費用が大きい。

ragの別profile Totalは4.2465→4.4796／7.3547→8.8308msへ悪化し、Collisionも.2102→.2838／.4316→.5865msへ増えた。他phaseも増えているため、この短窓だけでkernel因果の改善・悪化を断定しない。JIT／GC／温度・計測順の寄与は未分離。悪化原本を保持し、成功するまで再測定しない。

完全数値一致と両runtimeの密集割当削減を根拠に実験Swept内で採用する。64Hzの15.625ms、512ragdoll、数千active Body、host／長期は未達・未認証。次は拘束準備の数値共有と、色／反復ごとのJobs投入・完了待ちの費用を減らす候補を調べる。Solver時計は待機を含み、同期だけが原因とは未確定。cold Spec Box距離、Sphere／Capsuleのbulk、SIMDは18.4残務として扱う。

原本は `artifacts/physics-large-world/stage18-box-bulk-v1/` の両runtime verify／cost、source/product ledger、runtime identity、completion、cleanupへ保存した。私有source／Build／product／CLI cacheの164,115,799bytes（約164MB）を削除し、約156KBの13小JSONだけを保持した。共有tools／packagesと旧工程の証拠を維持する。

最新は18.3dの[面内Bodyアクセス集約](../spec/physics-surface-body-access-v1.md)。面全体でA/Bを一度gather、同じQ32行順で局所更新、成功後Dynamicだけscatterする。168同sourceのCore／Nativeで旧新153Tick、追加worker64Tick、Load／Fork112Stepとverify全bytes一致。Core短窓dense42.235→37.394ms、Native63.146→63.308msでほぼ横ばい。速度寄与は未確定の構造改善としてSurface実験modeに保持する。工程別診断では衝突生成・拘束準備・最終品質の費用が大きく、次はBox専用bulk／出力再利用。64Hz未達、既定PointRows／旧World／制作入口は維持。以下18.3c以前の「最新」「次」は各時点の履歴。

## 工程18.3d：面内Body読み書きの一回化

2026-10-10の「つぎよろ」に従い、BEPUのgather→Solve→scatterを参考にした第一段階。開始HEAD `b2055f2`、既存physics checkoutを再利用。A/BのV・Momentum・Omega・逆質量・staticを一度取得し、全法線→共有接線2×2／円幅X→Y fallback→ねじれを同じQ32演算順で局所更新する。面成功後だけDynamicを書き戻し、eligible0も法線を反映する。共有static／Planeは書かない。WarmStart、Point、Joint、衝突処理と公開設定、v4／fingerprintは変更しない。比較用Legacy経路と時計はfriend probeの派生状態で保存しない。

### 必要な差分確認

`eng/verify-physics-batched-foundation.ps1 -Probe BodyAccess`。Core／Physics／Probeの168同source、Windows x64 CoreCLR／NativeAOTで全verify report bytesのSHAが `7155079d7e001293432da358dcba857cb21db664e02ae77ad7cd74bbcd37215d` と一致した。15fixtureの旧serial／新Jobs4の完全Save＋決定論的統計153Tick、denseの追加worker1／2各32Tick（計64）、Load／Fork各4Tick suffix（計112Step）が一致。fresh接触1/128m・Joint1/64・最小支持1/1024mを維持する。

staticのA/B双方でSphere32点／Box128点、実96Jobs/Tickを確認。滑り・純spin・stack、混在Speculativeと正gapの法線のみ、Point対照を含む。準備済み面をprobeだけでcoordinate fallbackへ切り替え、実旧／新SolveSurfaceの8Tick・32fallbackを比較した。自然な近特異の認証ではない。回転による実Speculative fallback1回も完全一致。late boundsの候補失敗保持、全drain／scheduler再使用、retryを確認した。成功済み数学oracle／旧codec／GPU／Console／SDK／旧全suiteは反復しない。

初回の追加static床20mはprimitive half-extent上限4mを超え、fixture構築で `SHAPE_DIMENSIONS`。比較Tick0で停止した。中間8mのBuildも未使用として破棄し、床4mと内部gridへ修正したv3の同sourceで全確認と費用を実施した。上限を緩めていない。初回failureとsource/product ledger・小さい摘要を残し、中間cacheは削除した。Native Buildは前回既知のsandbox TaskHost起動失敗を踏まえ制限外でlocal packageのみpublishし、今回は新しい失敗なし。

### 同productの短窓費用と判断

両経路Surface／Swept／LocalBlocks／Colored Jobs4／sub4×iter8を固定。同product内のLegacy→Local、warm16／測定16、自然GC／JIT、主窓の工程時計は無効。対向アクセスの完全最終Save再実行と全測定Tickの独立品質は計測外。前工程の倍率と合算せず、計測順・JIT／GC／温度の寄与も分離未測定とする。

|Runtime／fixture|Legacy平均ms|Local平均ms|Legacy→Local p95／最大ms|割当B/Tick Legacy→Local|
|---|---:|---:|---:|---:|
|Core dense64|42.2349|37.3938625|58.994→45.0154|8,887,321.5→8,844,308.5|
|Native dense64|63.1456625|63.30805|67.9503→64.844|8,789,455→8,789,452.5|
|Core rag4|4.737975|4.32186875|9.7644→4.9402|285,600.5→285,595|
|Native rag4|6.67051875|6.68505625|6.8548→7.1336|335,401→335,398|

Core主窓は約11.5%／8.8%減、Native平均は約0.26%／0.22%増でほぼ横ばい。割当を削る変更ではなく、Coreの約43KB差をBody local化の確定効果としない。Surface実験modeの数値一致を保つ構造改善として保持するが、Solver高速化が確定したとは扱わない。

別のwarm16／profile8ではdense Total Core36.4398→36.9942ms、Native63.3328→63.2152ms、Solver（Jobs待機込み）は11.9311→12.3009／17.4195→17.7239msへ微悪化した。主窓の改善との一貫した因果は示せない。LocalのCollision／ConstraintPreparation／FinalQualityはCore12.266／8.388／3.228ms（計23.882）、Native22.879／15.324／5.922ms（計44.125）で、Solver12.301／17.724msより合計費用が大きい。Collision単体とSolverも同規模で、純計算とqueue待機の内訳は未測定。

時計はStepCore内で、入口の空JobGraph検査やhostを含まない。PrepareにはWarmStart、Solverには待機／FinishWarmState、FinalQualityには独立fresh broad/narrowを含む。毎Tickの保存は計測外で、今回の支配原因として再提案しない。次は18.4のBox専用bulk Narrowphase・cold距離と出力／作業領域再利用、その後拘束準備とJobs同期へ進む。64Hz／512／全active数千Body／長期energy／制作入口移行は未達／未認証。

原本は `artifacts/physics-large-world/stage18-surface-body-access-v3/` の両runtime verify／cost、source/product ledger、runtime identity、completion、failure摘要、cleanup。private source／Build／product／CLI cacheをv3で163,389,167bytes、先行2Buildで15,208,934bytes削除し、不要な中間metadata74,852bytesも回収した（合計178,672,953bytes、約179MB）。約222KBの小原本だけを残し、共有tools／packageと前工程の証拠を保持する。最終workspaceの168sourceと凍結manifestは全て一致した。

最新は18.3cの[接触面単位Solver](../spec/physics-batched-surface-friction-v4.md)。全Feature法線を保持し、面で2×2接線摩擦・荷重付きねじれ摩擦を共有、Jobsも面単位へ変更した。165同sourceのCore／Nativeで限定品質・完全保存・worker／Load／Fork・拒否保持が一致。dense64の同product短窓は平均54.102→37.980／83.968→64.653ms、約30%／23%減。64Hzの15.625msは未達。明示SurfaceManifoldsを保持し、既定PointRows／旧World／制作入口は切り替えない。以下18.3b以前の「最新」「次」は各時点の履歴。

## 工程18.3c：接触面の共有摩擦と群単位Jobs

2026-10-10の「接触点単位のSolverを、接触面単位へまとめる」依頼。開始HEAD75e3b8f、既存physics checkoutを再利用した。新明示 `BatchedContactSolveMode.SurfaceManifolds` は同pair／child・exact normalの最大連続run（最大8点）で法線点をまとめる。全Featureの法線row／warmを残し、接触中の点の別々のA／B腕を平均した中心に2×2接線摩擦とねじれ摩擦を置く。離隔Speculative点は摩擦荷重に含めない。2×2の交差項はRNE平均、円内投影はUInt128／ceil sqrt／ゼロ方向丸め。ねじれ上限はμ×Σ(normal impulse×接線半径)。法線は逐次であり4×4の連立法線解法ではない。

群全体を一つのJobs拘束としてgreedy colorへ配置し、同じDynamic Bodyを同じ色で書かない。点warmは法線だけ、面warmは中心／mask／世界接線Impulse／ねじれを一回保存する。v4／warm2と明示ContactSolveModeを追加し、Pointはwarm1・v1～v3の旧layoutと再保存versionを保持する。旧RigidDynamicsWorld／ECS／Game／Lab／Console／SDKを変更していない。

レビューでnear-singular異方行列の同時対角更新＋円の放射投影にexact energy増加49,682,668raw（約0.01157J）の反例を見つけた。fallbackを円のcoordinate幅内のX→Y逐次へ修正し、同じ入力で−32raw、6有限caseで事前固定16raw上限内を確認した。荷重縮小時のfeasibility補正と、固定荷重での座標解法を区別する。全World受入では2×2 fallback発生0であり、この境界はpure oracleの確認である。

### 必要な確認

`eng/verify-physics-batched-foundation.ps1 -Probe Surface`。Core／Physics／Probeの165凍結source、Windows x64 CoreCLR／NativeAOTでverify全report byteのSHAが `f6988ef46c2a6c7164e35f0e9a829fba76f6722b683e014e68198fa3499b306b` と一致した。10primaryのserial320Tick＋worker1／2／4の960Tickを完全Saveで比較し、各Load／2独立Forkの8Tick suffix（合計240Step）も完全一致。滑りと純spinの減衰、3段stack、最小支持、Speculative全6primitive pairの混在・正のgapの摩擦0を限定確認した。独立fresh接触1/128m・Joint1/64、最小支持1/1024mの事前基準を維持する。

無入力Box／Sphere／rag1の各64Tick、計192Tickは独立BigInteger energy増加最大0。primaryと合わせserial512Tick。pure2×2 inverse37／multiply148／guard6／円投影30、coordinate幅5／拒否3、fallback energy6caseを確認した。未知enum、rehashed radius0／twist1の拒否、v1／v2空roundtrip、v3 PointのSwept／Spec各8prefix＋8suffix、Step後半bounds失敗時の全authority保持・worker完了／scheduler再使用・同入力retryを確認した。warm全保存を含む必要な確認であり、成功済み旧suite／GPU／Console／SDKは再実行していない。

Native publishの初回はsandbox内のMSBuild TaskHost通信でMSB4216／4027。既存の同障害記録を照合し、同じ165source／同じpublish／no-restoreを制限外で再試行して成功した。失敗ledger・小さい原因摘要・SHAと復旧ledgerを保持し、ソースは変えていない。

### 同productの短窓費用

各Runtime内でPoint→Surfaceを一回比較。両方SweptPairs／LocalBlocks／Colored Jobs4／sub4×iter8、同Sceneと同入力、warm16／測定16、自然GC／JIT。独立品質と完全同mode replayは計測外で全測定Tickを確認。新旧摩擦・色順・軌道が異なるため、旧数値完全一致の高速化とは呼ばない。18.3bのSpec窓や他Productと倍率を合算しない。

|Runtime／fixture|Point平均ms|Surface平均ms|Point→Surface p95／最大ms|割当B/Tick Point→Surface|
|---|---:|---:|---:|---:|
|Core dense64|54.1023625|37.979775|70.9818→42.274|9,832,301→8,844,248|
|Native dense64|83.96824375|64.65340625|87.2627→67.765|9,770,235.5→8,789,392|
|Core rag4|4.9099125|4.6752|9.7146→5.4323|284,496.5→285,534.5|
|Native rag4|6.87396875|6.920925|7.2362→7.1414|334,350→335,337.5|

denseの時間は約29.8%／23.0%減、割当は両方約10%減。rag4はNative平均約0.68%悪化し、両runtimeで割当が少し増えた。rag4測定窓は接触の少ない既存fixtureであり、密集ragdollや全Sceneの改善とは扱わない。denseの最終Tickのphase最大統計は法線点1007→995／row3021→1817、色36→9。Surface測定窓の面数274、法線点985～1009、row1807～1831、Jobs992/Tickを実観測した。点数は軌道差で変わり、法線点を削除して速くしたものではない。

原本は `artifacts/physics-large-world/stage18-surface-friction-v4/` の両verify／cost、runtime-identity、completion、product／run ledger。確認後にprivate .work／productsの163,016,490bytesを削除した。cleanup直前の必要原本15file／1,022,702bytesとSHAを照合し、cleanup.jsonを追加保存した。共有工具・packageは削除していない。現checkoutの165sourceも凍結ledgerと変更0を照合した。

### 判断と残務

Surfaceは密集箱に効果が出た明示実験として保持する。既定はPointRows。64Hz／512組／全active数千Body／host60／長期energy／一般feature維持・CCD・新backendの全形状とJoint・ECS制作移行は未達／未認証。SweepとSpecを組み合わせたdense費用は今回未測定。phase別costを測っていないため、残る支配箇所を断定しない。次は18.4のBox専用cold距離／型別bulk Narrowphase・出力と作業領域を整理する。成功済み今回のsuiteを最初から再実行せず、次の変更に必要な差分確認を行う。

最新は18.3bの[Tick初回Narrowphaseと接触モデル更新](../spec/physics-batched-manifold-v3.md)。正常TickはSolver1＋独立最終品質1で5→2回、証明不足は全状態を戻して再試行する。162同source Core／Nativeで新品質・完全保存／worker／再開・失敗保持が一致。dense平均Core52.153→44.196／Native94.878→80.672msだがNative p95／rag4は悪化。明示実験modeとして保持し、既定Fullと旧World／制作入口は切り替えない。64Hz／一般CCD・feature維持／長期energy／512組は未認証。今回private cache約169MBを削除し、必要な小原本を保持。以下は各時点の履歴。

## 工程18.3b：Tick初回Narrowphaseと接触モデル更新

2026-10-09着手、10-10確認・記録。「Narrowphase一回化」に従い、実験BatchedにSpeculativeManifoldを追加した。初回の離隔witnessと符号付きgap、substepの別々の接触腕と深さ更新、離隔時−gap/hとwarm／friction／restitution無効、条件付きV／Ω予測・回転／接線guard、accepted Body＋contact／Joint warmへ戻す全Tick Swept再試行を接続した。最後のfresh全接触／Joint hard capは維持する。

正常TickのSolver用Narrowphaseは4→1、独立最終品質を含む合計は5→2。BroadphaseはSweep＋最終検査の2を維持。初回試行を捨ててから4substepをやり直す場合は、実際のSolver5＋品質1＝6回等を数える。一般CCDや全小形状のfeature維持を保証しない。接触中の共有点校正と離隔時の真の別表面witnessを区別する。v3保存で新modeを明示し、v1／v2は旧fingerprint／形式／modeを維持する。

初回candidate-v1のCore品質は通過したが、広いmarginでrag4の最大準備76接触・測定17.474MB/Tickとなった。短窓平均はSwept8.028→Spec44.394ms、dense59.954→54.248ms。Nativeはこの案で実行せず、別sourceのcandidate-v2へ進めた。原本は上書きしない。

candidate-v2は予測headroomをRecovery/8、角速度norm＋1rad/sへ絞り、初回Body AABBの距離下限を再利用した。両上限は各drift直前に検査し、超過は全Tick再試行する。hard cap、sub4／iter8、quality／energy上限は変えていない。初回案との時間差は窓・JIT／GCも異なり、純粋な改善率を合算しない。位相別費用・支配原因は今回未計測。

162凍結sourceのCoreCLR／NativeAOTで各7primary、serial193Tickとworker1／2／4の579Tick比較を完了し、完全Saveの全trace・数値品質・統計が一致した。通常5case（dense、fast gap、回転、入替、全6primitive pair）は各32normal。rag4は31normal＋Tick11の1fallback、強い回転のcaseは1Tickの1fallback。強い回転の採用結果は同じ初期状態のSweptとmodeだけを正規化して全warm Save一致。高速Sphereは独立距離／減速・中心非交差を確認した。途中Loadの97suffixTick、各Fork、v2 hinge warm16＋suffix16、拒否保持、後段bounds失敗のSave／Tick／統計保持とscheduler drain／retryが通った。

最小Sphere／Box支持と無入力1ragを各64Tick確認。energy増加の観測最大は各0で、保存則の一般証明とはしない。支持物体は64normal、無入力rag1は62normal＋2fallback。fresh最大接触は混在pair11,206,761raw（約2.609mm）、rag4 anchor1,358,382raw（約0.316mm）。最小支持深さSphere32,768raw／Box9,195rawで1/1024m target内。全caseで同じ接触1/128m／Joint1/64 hard capを維持し、energyは独立BigInteger uniform慣性oracleを使用した。

|同product・Colored Jobs4、warm16／測定16|平均ms Swept→Spec|p95／最大ms Swept→Spec|割当B/Tick Swept→Spec|測定Spec normal／fallback|
|---|---:|---|---|---|
|CoreCLR rag4|11.203556→51.395225|16.6461→105.7330|325,330→7,716,095.5|16／0|
|CoreCLR dense64|52.152569→44.196100|55.1627→47.4925|9,832,269→5,556,160|16／0|
|NativeAOT rag4|6.989719→22.641756|7.5012→44.7883|334,331.5→8,072,517.5|16／0|
|NativeAOT dense64|94.878038→80.671844|104.2184→112.1241|9,770,233→5,536,220|16／0|

全8cellは同modeの32Tick完全Save再演算と測定16Tickすべての独立fresh品質を通過した。Save／getter／hash／oracle／JSONは計測外。各cell一窓・自然JIT／GC・Windows x64、16samplesのp95と最大は同じsampleである。別算法の軌道なので同一数値結果の高速化とはしない。rag4の測定末対照contact0／Spec20、denseは1,007／1,015準備点。Narrowphase回数削減だけではcold離隔距離・余分なrow準備の費用は解消しない。

dense平均と割当約44%は改善したが、Native p95は悪化、rag4は両runtimeで悪化。既定Fullは維持し、Specを明示実験入口として保持する。dense64は15.625ms/Tick未達で、512組・host／描画込み60FPS、長期倒れ込み・一般energy／CCD、active／sleep、ECS／Game／Lab／Console／SDKの移行は未認証。次はcold離隔距離と形状別bulk準備・ゼロImpulse rowの費用を切り分ける。

原本は `artifacts/physics-large-world/stage18-manifold-once/candidate-v1` と `candidate-v2`。Current sourceは凍結台帳162fileに一致。絶対target／祖先／子孫・リンク不在と残す原本SHAを検査し、私有source／Build／Product／CLI／stdoutを7,293,185＋161,714,932＝169,008,117bytes削除。共有工具・NuGetは維持する。小さい成功／悪化report、16samples、完全保存traceのSHA・source／product台帳だけを保持し、成功済みGPU／Console／SDK／旧全suiteは繰り返していない。

## 工程18.2／18.3a：局所block・非競合JobsとTick包絡候補

2026-10-09の「局所ブロック解法と非競合Jobs、その後に衝突処理の再構成」に従い、HEAD03f47c2から順に実装した。Ball3／Hinge5の対称Q32 LDL、Hinge limit scalar継続、Dynamic endpointだけのstable greedy colorと固定range16・色joinのJobs、外接球＋32m/s上限によるTick包絡から型別pairを一回作る経路を追加。既存Worldは変更せず、実験入口だけversion2へ進めた。[公開契約](../spec/physics-batched-block-jobs-v2.md)／[実装順](physics-batched-foundation-plan.md#182183aの実装)を参照する。

衝突再構成は各substepで現pose root boundsを包絡へ照合し、exact overlapから同じNarrowphaseを呼び、最後は既存BVHの独立fresh全接触を検査する。初期Impulseが速度上限を一時超過し重力で戻る入力をSweptだけ早く拒否する検査差を静的監査で発見し修正した。速度検査は必要なdrift直前の成分上限に限定し、角速度／姿勢検査の時点を変えない。回帰fixtureも通過した。Sphere／Box／Capsule／PlaneとBall／Hinge＋limitの範囲を維持する。

### 必要な確認

最小Core／Physics／probeの159sourceを凍結し、CoreCLRとportable/default ISAのNativeAOTでBuild／Verify／Identity／Costを一回ずつ実行した。両Buildは警告／error0、両Verify・Identity・各10Cost cellはpassed。原本は `artifacts/physics-large-world/stage18-block-jobs-collision/candidate-v1`。

- 独立BigInteger rational Gauss-Jordanによる3×3／5×5の4 SPD・4 nonSPD、84数値比較・28確認。逆／解の最大差1raw、結合残差2raw。対角だけの残差1,789,569,705rawと区別した。
- 5fixture（1／4rag、limited Hinge、dense64、連結43Ball）×Canonical／Colored serial／1・2・4workerで各32Tick。各runtime25初期＋800完全Save trace、480worker TickがColored serialと一致。Joint fixtureの全成功Tickで実inverse解採用を確認した。
- 43Joint／44Bodyの一つの連結系は色幅22、実192range＋join node/Tick、1／2／4workerで完全保存・Dynamic endpoint照合件数が一致。Static／Planeはread-only共有。Load suffixとForkも確認した。
- 高速接近・回転Box・接触入替各8Tick、速度上限／重力順1Tick、最小Sphere／Box rest各64Tickの計153TickでFull／SweptのBodyと全warm保存が一致。設定のcollision enumだけ公開Load／Saveで正規化した。新しい接触、回転、左右入替、中心の通り抜け無しを実観測。restの独立並進＋回転＋位置energy増加最大0、接触S/1024 targetを通過。一般CCD／長期energy認証ではない。
- artificial v1 schemaのemptyとwarm Hinge保存を旧設定で完全再保存、16Tick suffix一致。未知mode3件／未知versionを拒否した。前productを再Buildして比較したものではない。
- Jointと接触を処理した後のdrift失敗でTick／全保存／公開統計を保持、scheduler正常再使用、候補reset後の再試行も全warm保存一致。worker内例外の注入、1024node単独境界は未検証。

### 短い段階比較

同product、通常JIT／自然GC、warm16／測定16Tickを各cell一回。保存・公開getter・hash・JSON・独立qualityは窓外で、測定16Tickのfresh品質と32Tick再実行を照合。Colored serial／Jobs、Full／Sweptは完全warm trace一致。Scalar／block、Canonical／Coloredは別軌道なので同じhard capの品質比較。固定順窓のJIT・外れ値・接触活動も含む短い観測で、長期性能や純粋な算法の因果効果とは区別する。

|runtime／fixture|Scalar canonical full 平均／p95 ms|Block canonical full|Block colored serial|Block colored Jobs4 full|Block colored Jobs4 swept|
|---|---:|---:|---:|---:|---:|
|Core4rag|8.187／13.474|7.678／9.880|6.190／9.618|6.684／7.730|5.834／7.195|
|Native4rag|5.151／5.649|6.367／8.196|6.375／6.932|10.471／24.255|7.664／12.630|
|Core dense64|49.452／52.794|50.535／53.980|51.317／55.160|56.520／63.123|53.175／54.504|
|Native dense64|91.993／94.627|88.581／97.293|89.889／92.226|82.880／85.518|83.680／88.961|

CoreのColored serial→Jobs4はdenseで平均約5.20ms／1.43MB増、Swept追加でJobs4 fullから約3.34ms／1.18MB回復した。NativeはdenseのJobs4で平均約7.01ms減だが、ragのJobs4 fullはp95 24.255msまで悪化した。blockもNative ragではscalarより遅い。すべてのmodeを高速化扱いにせず、Colored／Sweptをopt-inとして保持する。denseはJoint0なのでScalar→blockの時間差を局所Joint解法の効果へ帰属しない。前工程のCore3.496msなどとの直接倍率も作らない。

Swept新構成の割当はCore4rag284,523／dense9,832,269 bytes/Tick、Native334,326／9,770,233。最後の成功Tickでragはcolor4／幅20／320node、denseは36／幅37／3,856node。node数は全substep合算で、各graphの1024上限とは別。reuse=trueは全substep再利用のANDで、dense=falseを全phase再構築の証拠としない。最後のprepared rag接触0は、測定窓内接触／最終fresh接触が無かったことを意味しない。新構成rag測定16Tickの接触最大1.710mm、anchor最大0.336mmでhard cap内、旧0.488mm接触精度の認証とは異なる。

### 整理と残務

必要確認は完了した。Cleanupで今回のprivate source mirror／Build／product／CLI cache／stdoutの160,044,573bytesを削除し、小さいreport／source・product SHA／完了・整理記録13file・550,757bytesだけを残した。削除前に全target／ancestor／descendantの範囲とReparsePointを検査、保持記録のSHAを削除前後照合。共有dotnet／NuGet、前工程の小原本、他作業のcacheは触らない。整理の実bytesは同directoryのcleanup.jsonに記録した。

密集64の15.625ms/Tick、512組、host60FPS、旧厳密精度、長期energy、ECS／制作移行は未達／未認証。18.2の機能と18.3a候補生成は完了したが、18.3全体のpersistent manifold／speculative contactとNarrowphase一回化は未実装。次はcolor配置署名とwarm identityの分離、graph実行領域の再利用、型別Narrowphaseのcaller-owned出力を検討する。今回phase別費用は測っていないため、支配箇所を断定しない。旧接触を無条件に再使用して検査を減らす変更はしていない。

## 工程18：BEPUを参考にした基盤再構成

ユーザーの「BEPUとの差を把握し、基盤を作り変える勢いで参考にする」により、18.1を実装した。開始前HEADはbe12d694d798e0ade9e178ae83ea9d1731b25fba。既存Core／Physics／Sessionのtracked実装は変更していない。別の明示 `Engine.Physics.Batched.BatchedRigidWorld` に、永続数値二重owner、型別contact／Ball／Hingeの局所scalar row、bias／softness、prepared角応答／逆effective mass、warm、原子的なTick公開、完全新Snapshotを接続した。反復内の辞書・Body再構築・検証・行列・除算・全状態flushを外した。Sphere／Box／Capsule／Plane、Ball／Hinge＋limitを扱い、Motor／kinematic／Advanced／Hull等は具体的に拒否する。

公式512組Demoは16Body／58拘束descriptor×512＝8192 Dynamic／29696 descriptor、TubeBenchmarkは32組512 Dynamicである。参照版はc230dd1178d6f481d8b3f03c0f595f8ad910b725。CPU／実測ms／active・接触率は公式sourceから未確認で、BEPUをBuild／実測していない。Bodyの参照実装は数値AoS、拘束がAoSoA。今回の新backendは型別scalar groupで、3×3／5自由度blockとSIMD／Jobsは後続である。

### 必要な確認

Core／Physics／新Probeだけの154sourceをprivate mirrorへ凍結し、Release CoreCLR／portable win-x64 NativeAOTを同じsourceでBuildした。Core警告0／error0、Native publish成功。新7fixture（4rag／1rag／dense64／Ball振り子／Hinge limit／最小SphereとBoxのrest）各32Tick、各runtime820 fixture確認＋11codec境界、途中Load16Tickのsuffix完全一致、Fork独立、公開getter copy、後段DYNAMICS_BOUNDSでSave／Tick／統計保持と取消Impulseによるretry完全一致を確認した。失敗codeは実観測で、特定code固定assertではない。

7初期＋224Tickの完全Save trace、final、fresh品質、late retry、codecをCore／Nativeで直接照合し全一致した。Windows x64同一host・logical16・serialであり、クロスCPU／ARM／Jobsの認証ではない。Snapshot容量試験の8ragは120 Body／112 JointのconstructorとSave／Loadだけ、Tick0・Step0。Joint64上限を越えたcodec接続の証拠で、8ragの動作／速度を証明しない。512組は未実行。

事前capはfresh接触7.8125mm、anchor15.625mm／axis-vector差1/64／limit0.015625rad、restの最小形状は0.9765625mm。4rag／1ragの最大接触1.552987mm、anchor0.205777mm、axis2.536e-6。dense接触0.154825mm、Ball anchor0.000862mm、Hinge anchor0.009435mm／limit近傍到達、rest Sphere0.003815mm／Box0.028808mm。新cap内だが、rag接触は旧S/2048（0.488281mm）精度に届かない。長期rest、energy、倒れ込み全般、一般高質量比とモータは未認証。

### 同じ作者Sceneの短いTick費用

natural JIT／GC、Sleep無し、gravity−2、friction0.5、restitution0、公開外乱、serial、warm16／測定16Tick。15骨1rag／4rag、64Box密集を同product内の旧／新で各一窓だけ比較した。新旧各3cellは両runtime成功。Save／getter／hash／JSONは窓外、測定16Tickのfresh品質は窓外の同backend完全replayで毎Tick照合した。新Step内のfresh品質gateは費用に含む。

|runtime／Scene|旧→新平均ms|旧→新p95 ms|旧→新割当MB/Tick（10^6bytes）|
|---|---:|---:|---:|
|Core／1rag（15Body／14Joint）|15.7523→1.19835|21.2890→1.3543|1.0954→0.07465|
|Core／4rag（60Body／56Joint）|42.5260→3.49636|58.5049→4.0311|3.9764→0.27344|
|Core／dense64|58.8996→48.86377|69.2627→60.2548|16.1723→9.59373|
|Native／1rag|17.4600→1.64461|18.8209→2.6390|1.1225→0.07690|
|Native／4rag|65.0189→5.09142|68.7342→5.4723|4.0962→0.28260|
|Native／dense64|106.1099→88.48988|131.7639→90.2570|16.3803→9.50083|

これは旧4×12 velocity＋position最大16と、新4×8 velocity＋biasの別算法・別軌跡の比較で、永続配置だけの改善率ではない。品質許容、摩擦8角形、接触活動と反復仕事量の差を含む。以前の工程のdense約49msから今回の新値への改善率を作らない。今回のdense64は最小Box S/8・固定外乱で、旧工程のfixture／窓とは別。最後の成功Tickのsubstep最大値はdense1011 contact／3033 scalar rows、4ragは56 Joint／232 rowsで、fresh終点に16 contactがある。これは全窓の接触処理量や位相費用の測定ではない。

1／4ragには大きな費用削減が出たため、18.1を実験公開入口として保持する。既存defaultを置換せず、密集64Hz、512組、host60FPS、ECS／Game／Lab／Console／SDKを達成扱いにしない。次は18.2の局所block＋非競合batch／Jobs、18.3のspeculative接触とsolver内substep、18.4以降のshape bulk／SIMD／active・制作接続へ進める。並列前に既存の数値順と違う新固定batch順を定義し、worker数非依存を確認する。

原本は `artifacts/physics-large-world/stage18-batched-foundation`。Core初回Verifyはwrapperの1要素引数が文字列連結になり起動前に失敗、typed string[]へ修正して初めて実行した。Identity追加時のPowerShell改行parse失敗も修正し、既存raw reportの照合だけ再実行した。これらは物理結果の失敗や都合のよい再計測ではない。小さい失敗記録も保持し、必要確認後のprivate Build／source／product／CLI／stdoutは削除する。

整理完了。全target／ancestor／descendantのscopeとReparsePointを削除前に照合し、157,329,859bytes（約157MB）のprivate source／Build／product／CLI／stdoutを削除した。14小原本285,819bytes（約286KB）、source／product SHAと全Tick品質・短窓サンプルを維持、DLL／EXE／PDB／LOG／ZIP0、work／products0。共有工具／NuGetと他工程のcacheは保持。Cleanup集計のOrderedDictionary Measureがnullを返す表示だけを明示foreach合計へ修正し、実削除量を上書き再実行せず最終実filesからretained byte値を補正した。

2026-10-09。ユーザーの「計画を順番に実行」により[実装計画](physics-large-world-plan.md)の順で開始した。実装checkoutは `artifacts/physics-next/worktree`、branchは `codex/physics-controller-next`。描画の別checkoutへ切り替えない。

工程10の結果。[密集の整数除算・座標変換・scratch契約](../spec/physics-dense-scratch-v1.md)。Tick内の位置witness容量、正確な2^32共通係数の除去、warm contact座標変換の既存matrix再利用を接続した。密集64Box／初期1096接触の短い通常JIT比較で平均61.023→52.864ms、p95 68.315→55.621ms、割当11.638→10.128MB/Tick、Gen2 192→164／96Tick。約13%の時間・割当削減だが、全Tickが15.625msを超える。除算854／座標変換312境界と21public、完全保存・event一致。初回2変更だけの時間悪化／横ばいも保持する。一般active処理・密集／host64Hzと全体copy／ECS照合は残る。以下の各工程結果はその時点の履歴。

|工程|現在地|残る作業|
|---:|---|---|
|0|Test256基準観測・所有／保存境界を整理し、工程4で大規模byte予算、工程7.3で通常JIT・自然GCの30秒2条件を照合済み|稼働4,000・密集・host／描画を含む性能は未確認|
|1|batch受付、私有Fork、Pose一括同期、遅延保存、限定Tick0生成と状態なし連続生成／削除を確認済み|状態のある一般生成／削除・混在FIFOのjournal集約|
|2|ECS component page、compact Step、Bodyの受理page／dense adapterを実装・短時間確認済み|Solver denseの全copy・全page比較・二重保持、allocator copyは残る|
|3|Body空間index・候補filter・Ray／Overlap／Triggerを確認済み。工程6.1でraw Sphere CCD候補を限定接続|一般Cast／Shape／Joint／Mesh CCD、索引copy・全witness検査|
|4|Test1024／4096・ECS2048／8192・FIFO・専用保存、1,000／4,000基本所有、128Tick再開と限定burst、外側制作容量を確認済み|工程8で1,000同期生成105.425msまで削減。100ms目標とsplit Tick予算は未達|
|5|全Sleep証明、compact Island・Job区間、同値位置反復、UUID比較、Plane行を確認済み|一般active中心の全体処理、dense copy／Sleep graph／全ECS mirror、15.625ms予算|
|6|限定raw Sphere CCD、明示Large共有Ragdoll／ECS、固定terrain限定Capsule Controllerと空位置反復、既存Capsule／Hull／Compoundの大規模混在・codecを確認済み|密な最大Island／Jointの局所費用、一般Controller／CCD、Hull／Compound Ragdollは残る|
|7|7.1a accepted Fork、7.1b Large Game／ECS、7.2可視Lab／Console、7.3独立SDK10・保存再利用・必要な再開・30秒2条件を確認済み|限定試用入口まで接続。host／描画を含む64Hz、稼働4,000・密集と生成burst予算は未達／未確認|
|8|ECS allocator／Game容器のCOW、私有Body authoring証明・Pose lookup、空拘束と位置scratch、witness辞書容量、host完全保存／client返信再利用を確認済み|active中心処理、密集の計算時間、cold保存・wire・固定Play全体、生成budgetは残る|
|9|完全成功Island接続の再利用、形状・姿勢部分証明、exact axis摩擦射影と同Vector慣性応答を41focused確認。4,000 activeの割当ほぼ半減|全体Body／Activity走査・dense copy／ECS mirror、密集の大きいSolver時間、通常実行／hostの64Hzは残る|
|10|Tick内の位置witness容量、整数除算の正確な約分、warm contact座標変換を再利用。密集64Boxの通常JIT平均61.023→52.864ms・割当約13%減、保存・event一致|大きいcontact／event配列、拘束ごとの速度演算と位置準備、全体copy／ECS／host、安定64Hzは残る|
|11|整数AABBの連続配列kernel、Scalar／128／256、Jobs1/2/4と同source NativeAOT共有DLLをCoreCLR／AOTで実測。各27確認・30hash一致|高hitに限定したSIMD利益、毎回packingと小batch Jobsは不利。Worldへ未昇格、状態比較・拘束準備の実経路への適用と密集64Hzは残る|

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

component page、同値Pose書込の省略、完全Entity出力を必須にしない明示Stepは次節の工程2まで実装した。次は空間indexへ進む。進行中の一般構造journalはTrigger／warm／wakeの各境界を保持して拡張する。

原本は `artifacts/physics-large-world/stage1/` の小さいJSON6個、約253KB。GPU／Console／SDK／Native全suiteは今回実行していない。最小確認後にtask専用source mirror・Build・CLI cacheの757file・29,103,044bytesを削除した。共有工具・package cacheは維持し、結果とsource／product hashだけを残す。

## 工程2: ページ所有と小さいStep

基準は工程1コミット `7e09532`。[所有・差分の公開契約](../spec/physics-owned-pages-v1.md)。ECSのcomponentを32slot/pageとし、コピー元・先のfirst-write分離、同値Setの省略、既存全検査・保存順を維持した。MutableのBindings／Validateは全Entity生成をやめ、immutable componentとfull handleだけを取得する。Sleepの同値Poseは生成・書込を省く。新StepChanges／StepChangesJobsは旧完全Stepを維持したまま、生成／破棄／同寿命componentの最終差分を公開する。

Physicsは32Body/pageの受理状態とdense read adapterを共有し、Joint／warm／Sleepの直接変更配列をcloneする。既存Solverへのdense全detach、accept時の全page照合、pageとdenseの二重保有は残る。ページ全体のraw値が同じならそのページと、全同値時のdense adapterを再利用する。active数だけに比例するSolverを実現したとはしない。

旧／新最小buildは警告0・error0。同一診断sourceで旧36／新67focused確認。65slotの32境界、Fork両側の変更・同値共有・receipt／FIFO／RNG保持、worker1／2／4の依存wave・失敗drain、Bodyの局所page変更、advanced Jointの実warmを持つSave transportの親非破壊を確認した。ECS／Bodyとも1ページ変更・2ページ共有を実観測。compactは同UUID再作成の旧／新世代、net-zero変更、component削除、全文再構築、Sleep空差分、Session／Jobs4の完全保存・eventを確認した。

工程1と同じ6fixture×6Tickの完全保存・event、Raw／Session・Jobs4・Tick3再開manifestも一致。性能は255 Bodyの完全Session Stepの3cellだけAB／BAで各product8sampleを追加し、旧13cellを再実行していない。compactの性能は測定していない。

|255 Body・完全Session Step|平均ms 旧→新|coordinator MB/Tick 旧→新|
|---|---:|---:|
|疎Sphere|4.592→4.442|6.159→4.662|
|Sleep Sphere|11.201→13.151|19.600→16.926|
|独立Box床|80.902→80.027|36.585→34.959|

Sleep時間は平均が悪化、最大は25.242→21.486ms。新側Tick4／6は15.816～21.486msでGen0を2回観測し、Tick3／5は6.157～7.085msだった。計測外の保存も後のGCへ影響し得るため、GCのみを原因と断定せず、時間改善・安定64Hzは未認証として残す。少ないsampleからp95／p99を算出しない。割当はworker・retained peakを含まない。

結果・source／product hashは `artifacts/physics-large-world/stage2/`。次は同X疎配置でも全対を避ける空間検索、候補時filter、Trigger／Queryの順に進める。Cast／CCDの拒否・swept契約は旧経路を維持しながら個別に接続する。

工程2の私有source／Build／CLI cacheは766file・29,600,547bytesを削除済み。小さい結果4JSONと共有工具を維持する。

## 工程3: 空間検索と候補filter

基準は工程2コミット `64bcf1b`。[索引・Queryの契約](../spec/physics-spatial-index-v1.md)。Staticとmovingのmedian AABB tree、tight／fat bounds、移動leafのrefitと決定論的rebuild、Fork後のfirst-write分離を追加した。filter／Trigger属性は候補時に照合し、全Colliderの禁止pair表を廃止する。Ray／OverlapとTriggerには既存exact rational leaf boundsを使い、Static Trigger同士、Plane／Mesh、旧hit順と各拒否を維持する。ShapeCast／Controller Cast／CCDの全走査は後続に残す。

旧／新最小Release CoreCLR buildは警告0・error0。同一診断sourceの旧129／新205focused確認、21 semantic hashと従来6fixtureの完全Save／event／raw／Jobs4／途中再開manifestが一致した。期待側は全unordered Body pair・全Narrowphase・全Query leaf／Mesh triangleを列挙し、Body treeを使用しない。skin境界、回転Capsule／Box／Hull／Compound、Static Trigger、kinematic、filter／Joint、Fork双方の変更、refit後の遅いJob失敗・RNG／FIFO保持、BodyId再利用を確認した。

同X疎配置255 Bodyの全対数32,385に対し、索引のbranch検査4,799・leaf判定0・返却pair0を実観測した。mask0設定では、旧Body255＋Plane1の除外集合32,640が新0になり、物理結果は一致する。filter構築を通常Step測定へ含めた改善率として扱わない。

|255 Body・完全Session Step|平均ms 旧→新|最大ms 旧→新|coordinator MB/Tick 旧→新|
|---|---:|---:|---:|
|同X疎Sphere|6.720→3.999|7.233→4.297|4.661→4.109|
|mask0疎Sphere|6.278→3.630|6.835→4.304|3.745→3.193|
|独立Box床|82.240→86.544|88.055→93.702|34.959→34.831|

各cell各product8sample、warm2／測定4をAB／BAの2組。従来13cellの時間測定を繰り返していない。床接触の時間悪化を保持し、索引だけでNarrowphase／Solver費用を解消したとはしない。計測外の完全Save／event照合が後のGCへ影響し得る。p95／p99、1,000／4,000 Body、安定64Hzは未認証。

初回は診断のreflection JSON出力で停止した。明示writerへ修正し、同じ診断を両productへ適用して成功した。製品Runtime設定を変更していない。小さい失敗記録と成功結果・source／product hashは `artifacts/physics-large-world/stage3/` に保持する。次は工程4の専用1024／4096 World、2048／8192 ECS、FIFOと内外保存予算を接続し、まず1,000個の作成・Step・削除・Loadを確認する。

工程3の私有source／Build／CLI cacheは774file・30,200,624bytesを削除済み。診断source12fileの全hashを両productで照合し、小さいJSON5個と共有工具を維持する。

## 工程4: 明示容量と保存予算

基準は工程3コミット `3ac0842`。[専用profileとcodec](../spec/physics-large-scale-v37.md)。WorldのTest1024／Test4096、ECSのTest2048／Test8192、MutableのFIFO1024／4096とpending payload4／8MiBを接続した。新World16MiB／ECS8・16MiB／Session32・48MiBを独立に検査し、新headerのprofile・容量表・fingerprintをLoadで照合する。候補262,144、接触・warm・Trigger65,536はBody数とは別に制限し、候補・Trigger・保留payloadは追加・配列確保前に拒否する。旧codec・fingerprint・旧容量は維持した。Game／checkpoint／wire／metadataは既存境界であり、このSession合格から外側の対応完了を推定しない。

旧／新最小Release CoreCLR buildは警告・error0。同一診断sourceの旧6／新176確認、新71拒否。旧World／ECS／Sessionの3完全保存hashと従来6fixture manifestが一致。新1,000 Bodyの生成・999削除／再生成、full handle世代、遅いJobs失敗のRNG／FIFO／完全保存保持、固定seed128TickとTick64のpending付き再開を確認した。全TickのeventとTick96／128完全保存が一致。4,000 Bodyは構築・canonical Loadと64個の生成／削除までで、密集4,000や全破棄を試していない。

|単発の操作|時間ms|coordinator割当MB|
|---|---:|---:|
|1,000個にする999生成受付／実行|52.495／66.029|45.190／52.211|
|999削除受付／実行|4.748／5,658.504|3.176／6,334.452|
|999再生成受付／実行|27.777／5,787.885|45.279／6,599.567|
|4,000個構築／Save／Load|88.392／14.642／99.660|133.240／46.283／153.645|
|4,000個で64生成／削除実行|106.245／2,981.158|119.482／3,204.689|

1,000個の短い通常StepChangesはwarm2後の4Tickで16.011〜17.539ms、21.766MB/Tick。1,000個Sessionは909,296bytes、4,000個は3,621,227bytesだった。単発・短窓なのでp95／p99、長期64Hz、retained peak・worker割当の証明にはしない。

大規模化で露出した削除・Tick0以外の生成の逐次構造費用を、Sleep工程より先に限定改善する。中間のTrigger／warm／wake・参照寿命・最初の拒否を保存し、条件を満たさなければ従来の各境界へ戻す。一般journalが完了したとは扱わない。

結果・source／product hashは `artifacts/physics-large-world/stage4/` の小さいJSON4個。両productの診断12fileを照合し、私有source／Build／CLI cache780file・30,729,480bytesを削除した。共有工具・package cacheを維持する。次はこの構造費用、工程5のSleep／Island、工程6の接触・CCD、工程7の制作接続の順。

## 工程4.1: 稼働時の連続生成・削除

基準は工程4コミット `080d3b6`。[batch契約](../spec/physics-mutable-batch-v1.md)。flat31／37・Sphere／Box、全filter非Trigger、実warm cache／Trigger pair／Sleep／Joint／kinematic／CCD／Mesh／安定化なしに限定して、Tick進行後の連続CreateBodyとBody削除を一括化した。別Kindの区間を跨がず、ECSとPhysicsの別候補が両方成功した場合だけ採用する。試行拒否は元の単体FIFOへ戻り、先頭診断を保持する。参照付きMutable削除や状態のある構造境界は従来経路に残る。

ECSの`DestroyEntities`は入力順のfull handle・世代更新・重複拒否を維持する。非null Entity参照があると各削除後に参照整合を検査し、後の削除による修復を許さない。参照なしではallocator copyと公開前検査を一度にする。

最小build両版は警告・error0。旧18／新18＋新API6focused、両版の1,000個15確認。途中の未来参照、重複削除、参照target先削除、最初のECS／Body conflict、混在FIFO・同UUID再生成、公開Fork、iterator失敗・empty・reference prefixを確認した。完全Save／event／世代／RNG／FIFO hash、保存長と拒否列が一致した。

|1,000個Scene・999操作|旧→新実行ms|旧→新coordinator MB|
|---|---:|---:|
|削除|5,259.208→15.553|6,335.382→5.845|
|再生成|6,181.886→41.764|6,600.828→52.078|
|Tick0生成|150.224→145.964|52.183→52.174|

各burst各product1回。受付は削除5.111→5.600ms・再生成27.582→28.610msで、改善の主対象は実行時の再構築である。初期生成の前工程66.029msとの差や短い通常Stepの変動を保持する。通常Step4sample平均17.917→18.612ms・約21.766MB/Tickで、定常速度の改善としない。100ms初期受付・実行目標、p95／p99、長期64Hzは未認証。

前工程128Tick・4,000個・header・既存6scene時間は再実行していない。結果4JSONは `artifacts/physics-large-world/stage4-burst/`。同一診断13fileを照合し、私有cache784file・31,044,331bytesを削除済み。次は工程5のSleep／Islandへ進む。

## 工程5: 全Sleep証明とcompact Islandの初回

基準は工程4.1コミット `7dc1248`。[Sleep・Island契約](../spec/physics-sleep-island-v1.md)。正常Stepの完全検査後に、全Dynamic Sleep・飽和quiet・速度と角運動量0・warm0のexact owner証明を発行する。空入力の後続Tickと、完全writerで測定済みの内部保存長だけを再利用する。公開Forkの正常所有コピーは継承、外部Load／Restore／内部編集は失効、公開Saveは全検査を維持する。Joint／CCD／kinematic／Mesh／Controller等は対象外。

Island scratchをDynamicと拘束endpointだけに縮小し、全World長map初期化と各Islandの全World走査を除いた。大規模profileの16以上の独立Islandは最大worker数の連続区間Jobへまとめ、旧順の実行・最小失敗Island・全完了後mergeを維持する。論理Island作業数と実Job区間数を別々に公開する。大規模・Jointなし・完全検査の接触0の場合、Activity位置反復のIsland別無変更処理も省く。

旧／新最小buildは警告・error0。同一診断sourceで旧126／新126＋新API70focused、41完全保存・event hashと11拒否が一致。15／16／17 Island境界、shared Static・非連続ID、worker1／2／4、両側Fork wake、Load／Restore／編集の失効、Trigger Stay、Tick上限、scheduler寿命・busy・再入、内部長と公開Save、遅いECS失敗のdrain・RNG／FIFO保持を確認した。初回は検証fixtureの直接Tick変更とECS canonical byte cacheが食い違って停止した。公開Restoreでfixtureを修正し、製品Runtimeを変更せず両版の同一診断で再確認した。

|Scene・Step|旧→新平均ms|旧→新coordinator MB/Tick|
|---|---:|---:|
|1,000全Sleep raw|21.639→0.000588|57.822→0.000672|
|1,000全Sleep Session|24.851→2.898|68.331→9.194|
|4,000全Sleep raw|86.845→0.010762|220.523→0.000672|
|4,000全Sleep Session|107.428→12.474|271.251→45.559|
|4,000・active128 Session|2,088.496→100.699|6,587.850→208.232|
|4,000・active256 Session|3,806.413→98.631|12,891.634→208.792|

全Sleepは各product8sample、部分activeは各2sample。canonicalな既存Sleep fixtureをLoadして正常Stepで証明を得た後の短窓で、構築・wake・完全Saveは計測外。rawには公開Forkを含む前準備を行った。新全Sleep Session最大13.096ms。新側だけの4,000 awakeから2正常Tickは72.628／79.878ms・各約143.554MBで、旧版との改善率ではない。全Sleepの結果をactive中心の一般処理、接触集中、p95／p99・長期64Hzへ広げない。

部分activeは全数値検査・graph・位置反復・dense copy・ECS所有／mirrorが残る。工程5の受入はまだ途中で、次は同値位置反復とTick内の成功数値検査を限定再利用する。その後に工程6の接触・CCD・新形状／Controller、工程7の制作接続へ進む。前工程burst／128Tick／headerと旧13sceneは繰り返していない。

小さい結果・fixture失敗理由・source／product hashは `artifacts/physics-large-world/stage5/` の5JSON。診断15fileを両productで照合し、task専用source／Build／CLI cache787fileを削除済み。正確な削除byte数は未記録。共有工具・package cacheは維持する。

## 工程5.1: 完全同値の位置反復・Tick数値検査

基準は工程5コミット `b9bce15`。[同値位置反復の契約](../spec/physics-sleep-island-v1.md)。明示Test1024／4096の単純Sphere／Box／Planeへ限定し、位置passの前後と次入力で全Body raw・Geometry参照・追加flags・Sleep全fieldを照合する。完全成功で無変更なら実計算を省く。各substepで証明を失効し、私有bufferだけ4substepで再利用する。logical16反復・最終残差・warm／Activity／Trigger・全体容量検査を維持。Sleepなし位置Jobsは元経路、serial／Sleep位置のみmemoを使い、scheduler診断を省略・追加しない。

Tick内数値receiptは入力全検査／全Sleep判定後に開始し、exact Bodyと厳密Angular検査成功を保持する。変更値は全検査へ戻り、workerはThreadStaticで別検査、成功／例外で破棄する。外部Load／公開Save／入力iterator／後続ECSへ持ち越さない。正常Stepの`LastNoChangePositionIterationCount`で省略数を観測でき、Saveには含めない。Legacy preparationでは両追加を使わない。

両版最小buildは警告・error0。旧54／新54＋新観測127focused、20完全保存・event hashと3拒否が一致。primitiveと明示GeometryのSphere／Box、補正が動くpass、slop+1／2／3／5raw境界、Sleep wake、worker1／2／4、深いoverlap・locked chain最終残差の拒否、遅いECS失敗のRNG／FIFO／drain・receipt破棄を確認。独立ALCのLegacy2caseもauthority hashが一致した。小さい疎配置serialで60pass省略、SleepなしJobsの省略0を実観測した。

|4,000 Body Session|旧→新平均ms|旧→新最大ms|旧→新coordinator MB/Tick|
|---|---:|---:|---:|
|active128|96.236→54.967|97.580→55.451|208.232→96.691|
|active256|104.601→57.808|112.124→58.039|208.792→97.251|

各版各cell warm1／測定2の1窓。前工程の同じcanonical Sleep fixtureと外乱を使用し、終端完全Save・event・長が一致。初期構築・証明成立・wake・Saveは計測外。測定ownerの新counterは推測せず、小fixtureの正常ownerで採用を観測した。旧全Sleep／cold4,000／burst／128Tick／header／床性能は再実行していない。短窓なのでp95／p99・長期64Hz・一般active中心の処理は未認証。

次は工程5.2のID比較を直す。`EntityId.CompareTo`が比較ごとGUID文字列2本を作り、4,001 EntityのsortをSession StepChangesで6回行うため、全Sleepでも数十MBを割り当てている。旧Ordinal順を保つ割当なしの比較を確認し、その後に残るgeometry・graph・copyと工程6／7へ進む。

結果とsource／product hashは `artifacts/physics-large-world/stage5-position/`。診断15fileを両productで照合し、私有source／Build／CLI cache791file・31,740,347bytesを削除した。小さい4JSONと共有工具を残す。

## 工程5.2: UUID比較の文字列割当削減

基準は工程5.1コミット `1b726d9`。EntityId／ComponentId／FieldIdのCompareToをGuid.CompareToへ接続した。固定幅の小文字D形式はa／b／c／d..k順に出力され、その数値順とOrdinal順が一致する。[.NET 10の一次実装](https://raw.githubusercontent.com/dotnet/runtime/v10.0.0/src/libraries/System.Private.CoreLib/src/System/Guid.cs)でも順を確認した。Guid.Empty・符号境界を含む順と同値0を維持し、戻り値はIComparableの符号契約で使う。Parse／表示／hash／codec／registry fingerprintは変更していない。

最初の36char×2 stackalloc＋TryFormat＋SequenceCompareTo案は、割当0・完全結果一致でもCPUが悪化した。65,536比較が旧約2～3msに対して約20ms、4,000全Sleep Sessionは平均18.191→76.627msだったため採用しなかった。悪化した候補の小さい結果・product hashを残し、最終方式を同じ診断で再確認した。

最終最小buildは警告・error0。旧39／新39focused、18 authority hashが一致。145入力×145入力×3型の63,075比較を旧D文字列のOrdinal oracleと照合し、逆順入力、既定無効値、7fff／8000等、ECS schema／field／entity、Fork双方、RNG／FIFO、worker1／2／4、Mutable Triggerの順と完全Saveを確認した。新比較は各型65,536呼出で実割当0、約0.20ms。旧は各型12,582,912bytes・1.726～3.142msだった。

|4,000 Body Session|旧→新平均ms|旧→新最大ms|旧→新coordinator MB/Tick|
|---|---:|---:|---:|
|全Sleep|17.484→6.383|29.920→6.528|45.559→4.364|
|active128|68.583→49.602|69.688→50.422|96.691→55.276|

全Sleepはwarm2／測定4、部分activeはwarm1／測定2の各1窓。完全終端Save・event・保存長が一致。旧側のGC外れ値を保持し、前工程との違うrunの比率を合算しない。前のfocused suite／cold4,000／burst／header／床測定は繰り返していない。比較microとSession費用を分け、p95／p99・長期64Hzは未認証。

次は工程5.3で、全Bodyが変わらない位置反復の残り回数をまとめて省き、静止BodyとPlaneの成功接触行をexact witnessで再利用する。全体の検査・残差・wakeを維持し、全数geometry準備を限定して減らす。工程6／7は引き続き未着手分が残る。小さい結果とsource／product hashは `artifacts/physics-large-world/stage5-id-order/` の6JSONに保存する。診断16fileのhashを両版で照合し、私有source／Build／CLI cache794file・32,021,117bytesを削除済み。

## 工程5.3: Plane行と残りの無変更反復

基準は工程5.2コミット `90a0acb`。[限定再利用の契約](../spec/physics-sleep-island-v1.md)。単純Sphere／Box／PlaneのLarge2/3で、coordinatorの成功接触行を完全Body値・Geometry参照・全flag・Plane値で再利用する。空行も対象とし、旧全Body検査・filter／除外・Plane検査／ID guard・総数上限・接触順・最終残差を維持した。Body×Plane以下の表はimmutable行とFork別wrapperで所有し、最初の成功書込で辞書を分離する。workerへproviderを共有しない。全入力が変わらなかった完全成功passの次入口で一度再照合し、残りの無変更位置反復を一括して省く。logical16と終端検査は維持する。

最小build両版は警告・error0。旧57／新88focused、16完全保存・event・接触等hashと3拒否が一致。primitive／明示Geometryの空行・接触、skin／slop境界、velocity／momentum・mass・Material・Plane offset／filter・削除ID再利用、Fork双方とcaller配列、Sleep wake、worker1／2／4、遅いECS失敗のdrain・RNG／FIFO保持を確認した。独立のpublic全Body×Plane Narrowphaseをoracleに使い、Legacyの別ALCも同じ結果だった。

初回の検証は、無変更Tickでも行providerを必ず呼ぶと仮定して停止した。実際には既存の接触全体cacheが先に返し、Build／Reuse0が合法である。製品を変えず、変化する入力trace全体で採用を確認する診断へ修正した。実観測はmixed無変更0／0、次Tick実計算8／再利用24、その次16／16。Sleep traceも24／16／8行を再利用し、serialとSleep Jobsで無変更60pass省略、SleepなしJobsは省略0を維持した。

|4,000 Body Session|旧→新平均ms|旧→新最大ms|旧→新coordinator MB/Tick|
|---|---:|---:|---:|
|active128|50.868→44.275|51.175→46.429|55.277→41.333|
|active256|58.015→38.987|65.218→39.511|55.618→42.179|

各版各cell warm1／測定2の1窓、終端完全Save／event／長が一致。GCを含む短窓の変動を保持し、active128と256の単調な費用関係やp95／p99を推定しない。全Sleep／cold4,000／床性能／burst／header／128Tickを繰り返していない。全Body検査・dense copy・Sleep graph／全ECS mirrorと、Forkごとの行辞書copyは残る。一般active中心の処理・15.625ms予算・長期64Hzは未達で、この限定改善を工程5全体の受入完了としない。

次は工程6で限定Sphere CCDの保守的移動候補、接触／Joint・新形状と少数ragdoll／Controllerの大規模profile接続を順に扱う。工程5の残る全体準備はbacklogとして維持し、性能目標の超過だけで他の制作機能を止めない。小さい5JSONは `artifacts/physics-large-world/stage5-plane/`。両版診断17fileのhashを照合し、私有source／Build／CLI cache797file・32,291,358bytesを削除済み。

## 工程6.1: 限定raw Sphere CCDの移動候補

基準は工程5.3コミット `eb86d72`。[移動候補の契約](../spec/physics-spatial-index-v1.md)。Large2/3のraw Sphere／Box通常CCDに限定し、各impact区間で全Sphereの現在位置・残り時間・速度から保守的なtreeを作る。CCD無効Dynamicの移動も含め、band4096rawの候補とすべてのBoxを旧ID順にmergeする。未来のBody数値検査を旧PoseDriftより先に加えず、旧Sweep／Plane検査、closing・同率順、duration0、impact8／no-progress拒否を維持した。Geometry／Joint／Mesh／kinematic／特殊modeと旧profile／Legacyは元経路。

両版の最小buildは警告・error0。旧33／新61focused、22完全保存・event・全探索Sweep等hash、3拒否が一致。相対移動する非CCD target、bandと257raw終点の±1境界、同時終点衝突とID順、同poseで速度だけ変更、遠いBox、filter／Material、Fork双方・worker1／2／4、impact上限と遅いECS失敗のdrain・RNG／FIFO保持を確認した。候補oracleは公開Sphere Sweepによる全探索を使い、新counterはauthority hashと分ける。安価な合法no-progress fixtureは今回追加しておらず、その新確認を主張しない。

|疎配置・CCD32個のSession|旧→新平均ms|旧→新最大ms|旧→新coordinator MB/Tick|
|---|---:|---:|---:|
|1,000 Body|216.814→15.611|217.409→16.312|154.091→5.528|
|4,000 Body|841.756→66.815|846.859→67.777|600.245→20.644|

各版各cell warm1／測定2の1窓で、終端完全Session／Physics Save・event・長が一致。正常Tickの実観測はtree構築4／query128／selfを含む候補128／Body Narrowphase0。全Sphereのtree構築とSessionの全体準備は残る。構築・公開Saveを計測外にした疎な非衝突配置であり、全Body CCD・密な衝突・一般Shape／Joint／Controller CCD・p95／p99・長期64Hzの保証ではない。

次は工程6.2として、明示Large共有RagdollとECSの容量・新codecを接続する。旧factoryと旧bytesを維持し、新経路だけ子profile／保存予算を照合する。その後に残る新形状／Controllerと制作接続へ進む。旧5.x suite／128Tick／header／burst／GPUを繰り返していない。小さい4JSONは `artifacts/physics-large-world/stage6-sphere-ccd/`。両版診断18fileのhashを照合し、私有source／Build／CLI cache801file・32,616,013bytesを削除済み。

## 工程6.2: 明示Large共有Ragdoll・ECS

基準は工程6.1コミット `51e4b31`。[公開契約と容量](../spec/physics-large-ragdoll-v37.md)。`CreateLargeSharedWorld`だけが大規模共有flagと新`RAGSHR37`を選び、`RagdollEcsSession`は対応ECS2048／8192と新`RAGECS37`を使う。初期rootは一括生成、全Colliderと骨subsetの保護・共通Tick・完全pair公開を維持。旧factoryで受理される小さいLarge Worldは旧`RAGSHR01`、旧`RAGECS01`で受理される小さい`ECSWRL02`子も維持し、new matching規則を後付けしなかった。

World子16MiB＋80bytes、Bridge32MiB＋64KiB、pair42,090,608／50,724,976bytesの明示header／fingerprintを実装。count／byte／profileをarray前にchecked longで検査し、全外部Loadは意味検査とcanonical reencodeを行う。Fork／Restoreはnew flagとprofileを照合する。既存のRagdoll高速保存長receiptをLargeへ拡張せず、完全writer fallbackを維持した。

両版最小buildは警告・error0、旧14／新74focused。共通8 authority hashが一致し、新codec自己検査5hashを保持。実Humanoidの元JP64／RAGPOSE1とPhysics・Recovery、混在旧codec、旧小Large factoryと実際に受理される旧pairの新ECS子を確認。1,000／4,000 rootは独立のpublic World＋明示profile ECSの手動mirrorを参照とし、各2Tickの完全子Save・Entity／handle／component・RNG／FIFO・event、骨15／BallSocket14、完全Load／Restore suffixが一致した。新小sceneでworker1／2／4、Fork双方、後段ECS失敗のdrain・RNG／pending保持、header／profile／count／子byte／Restore mismatch拒否を確認した。

|新しい実RagdollEcsSessionのみ|平均／最大ms|coordinator MB/Tick|完全pair保存bytes|
|---|---:|---:|---:|
|1,000 root|17.490／18.344|12.613|1,124,125|
|4,000 root|71.829／77.101|43.505|4,421,125|

各cell warm1／測定2のserial1窓、自然GCを含む。15骨は接触のない整列Sphere／Box、全Body同速度1/64、重力0で、実Humanoidの一般床接触品質とは別。構築・イベントhash・終端公開Save／Loadは計測外だが、Step内のLarge完全保存長fallbackは含む。旧版に大規模pairがないため、参照経路の時間から旧→新改善率を作らない。一般密集／長期64HzとGame／Lab／Console／SDKは未認証。

次は工程6.3の固定terrain限定Capsule Controllerの明示Large入口と保存・Query profile引継ぎへ進む。一般Dynamic／回転支持／Joint Controller、Capsule／Hull／Compound混在、Shape／Joint／Mesh CCD、最大Island費用は後続として残す。旧5.x suite／128Tick／GPU／hostを繰り返していない。小さい4JSONは `artifacts/physics-large-world/stage6-ragdoll-ecs/`。両版診断19fileのhashを照合し、私有source／Build／CLI cache806file・32,992,642bytesを削除済み。

## 工程6.3: 固定terrainの単一Large Capsule Controller

基準は工程6.2コミット `17b326c`。[公開契約](../spec/physics-large-controller-v37.md)。明示 `CreateLargeWorld`／`ResumeLarge` だけがTest1024／4096の単一upright Capsuleと固定Sphere／Box／Planeを受理する。成功Step・Load・topology候補・RestoreでLarge flagとprofileを保持し、Query用Worldとsupport除外filterも元容量を引き継ぐ。旧constructor／Resume、PHYCTL09のbytes・拒否順は維持した。新PHYCTL37にはprofile・Body上限・子16MiB・全体16MiB＋512bytesを認証して保存する。

最小build両版は警告・error0。旧20／新70focused、共通6 authority hashと7拒否が一致し、新codec自己検査3hashを保持。旧小Sceneのground／wall／Jump・公的step certificate・pending suffix、旧Test256拒否、1,000／4,000 Bodyの同じ近傍terrainとのState／hits／event一致、完全Load／Restore／ResumeLarge、独立getter／topology copy、強制reprobe、profile／flag／認証header不一致拒否を確認した。

初回は境界fixtureがDYNAMICS_BOUNDSを期待したため停止した。実際はControllerShapeCastのendpoint QueryBoundが先にQUERY_BOUNDSを返す。製品を変えず、合法初期位置1024m−1/64mから+1/32mの移動で越境する診断と期待値を修正した。失敗理由を小さいJSONに残す。

|新Controllerのみ・総Body数|平均／最大ms|coordinator MB/Tick|完全保存bytes|
|---|---:|---:|---:|
|1,000（固定terrain999）|65.535／66.479|29.289|160,548|
|4,000（固定terrain3,999）|435.109／436.091|104.248|640,548|

各cell warm1／測定2のserial1窓。遠隔BodyはLayer2／Mask2でController Layer1／Mask1から除外され、近傍Box／Sphere／PlaneだけがQuery対象になる。これは容量・filtered terrainの費用で、4,000候補の一般narrowphase性能ではない。入力代入・構築／Load・hash・終端公開Saveは計測外。旧大規模ownerがないため改善率を作らず、自然GC・実割当と未達予算を保持する。

次は工程6.3.1として、Largeの全Static・serial・物理接触空の完全証明に限定して残りのposition passを省略する。最終残差・kinematic検査・Triggerと旧Jobs経路を維持する。その後は既存LargeのCapsule／Hull／Compound混在確認、制作接続へ進む。一般Dynamic／回転支持／Joint／複数Controller、一般Cast高速化と64Hzは残る。旧5.x suite／128Tick／GPU／hostは繰り返していない。

小さい5JSONは `artifacts/physics-large-world/stage6-capsule-controller/`。両版診断20fileのhashを照合し、私有source／Build／CLI cache811file・33,333,193bytesを削除済み。

## 工程6.3.1: 全Static・接触空のposition反復

基準は工程6.3コミット `7ffff85`。[限定反復の契約](../spec/physics-large-controller-v37.md)。Large2/3・serial・全IsStaticでJoint／Activity／CCD等の特殊経路がないphaseに限定し、初回の従来と同じ完全ContactsForが成功して空なら残り15passを省く。kinematicの各substep Advance・厳密検査、logical16・最終残差・後続State／Triggerを維持し、scheduler付き／旧profile／Legacyは従来経路。派生counterは成功時だけ公開、Forkへ継承、idle0、Saveから除外する。

両版最小buildは警告・error0。旧37／新61focused、13完全保存・hits／event等hashと6拒否が一致。小LargeControllerのground／壁／Jump・step certificate／pending Load suffix、全Static Trigger Enter→Stay、Fork独立、worker1／2／4・disposed／busy／worker reentry、Static入力の拒否先行、旧小profile・Dynamicのfallbackを確認。独立ALCのLegacy1sceneも通常hashと一致し、counter0だった。正常serialの実観測は60、省略対象外は0で、失敗後の前counter保持も確認した。

|固定terrain Controller・総Body|旧→新平均ms|旧→新最大ms|旧→新coordinator MB/Tick|
|---|---:|---:|---:|
|1,000|67.436→65.262|67.601→65.686|29.297→28.526|
|4,000|450.965→435.957|455.843→436.465|104.259→101.177|

各版各cell warm1／測定2・AB1窓で、終端完全Save／数値・hits／event・保存長が一致。遠隔Layer2除外の同じfiltered terrainと自然GCで、一般4,000候補narrowphaseではない。構築／入力代入／hash／終端公開Saveは計測外。60passを省いても短窓の改善は約3%に留まり、ControllerのfullSave→Load・Query用World構築・全体準備が残る。15.625ms・p95／p99・長期64Hzは未達とする。

次は既存PHYSCL37が保存できるCapsule／Hull／Compoundの大規模混在・asset／byte予算を最小確認し、その後に工程7のGame／Lab／Console／SDKへ進む。最大assetを4,096 Bodyすべてに使う保存予算は保証しない。旧full6.3 suite／header／128Tick／GPU／hostは繰り返していない。

小さい4JSONは `artifacts/physics-large-world/stage6-static-position/`。両版診断21fileのhashを照合し、私有source／Build／CLI cache815file・33,564,724bytesを削除済み。

## 工程6.4: 既存LargeのCapsule／Hull／Compound混在

確認productionは工程6.3.1コミット `1b32614`。[対応範囲](../spec/physics-large-shapes-v37.md)。既存PHYSCL37のgeometry writer／readerで全形状が既に扱えるため、新production APIやcodec変更をせず、Current最小build1回と単一product確認に絞った。buildは警告・error0、35focused、9完全保存・contact／event等hashと6拒否を記録し、初回でpassed。

小6Body＋PlaneはCapsule／Hull／Hull2子Compoundの独立した浅い接触を公開Narrowphase全探索と全struct・Body／Child／Feature順で照合。各2Tick・canonical Load・Fork双方の独立性・worker1／2／4の完全Save／eventが一致した。1,000／4,000はSphere／Box／Capsule／8頂点Hull／Sphere2子Compound／Hull2子Compoundを共有する全Dynamic・2m間隔・Y4m・重力／速度／角運動量0で、各1正常Tickと完全codecを確認した。保存は340,123／1,361,123bytes。

既存assetの頂点33・子9・nesting・不正重心拒否を保持。32頂点Hull8子の最大Compoundは親1Body Save7,330bytes、2,355追加の候補2,356Body／16,781,995bytesがWorld16MiBを超えて拒否され、親のTick・Geometry参照・完全bytesを保持した。候補の大きい成功Load／dense Solverは行っていない。Ragdollで骨へ対応しないStatic Hullを追加しても旧profile拒否を維持することも確認した。

これは大規模混在の機能・保存・容量確認で、旧→新性能比較や4,000全対Narrowphase、密接触・64Hz・一般CCD／Controller／Ragdoll Hull対応ではない。前suite／header／128Tick／GPU／hostを繰り返していない。次は工程7.1の新Large Game／一般ECSとaccepted専用Fork、集計・選択Inspect、同期batchと明示split、独立保存予算へ進む。

小さい3JSONは `artifacts/physics-large-world/stage6-mixed-shapes/`。診断22fileのsource hashを実checkoutと照合し、私有source／Build／CLI cache408file・16,508,262bytesを削除済み。

## 工程7.1a: accepted専用Mutable Session Fork

基準は工程6.4コミット `47ca501`。[公開所有契約](../spec/physics-owned-pages-v1.md)の `MutableRigidSession.Fork()` を追加した。受理済み状態からECS／Physicsの公開Forkを使い、全profile・容量・flags・次のJoint世代を保持する。Binding・lineage・Joint寿命・FIFO・command・Body payloadは独立所有し、immutable componentだけ共有する。外部Load／Restore／Saveを変更せず、accepted複製でSave→Loadや全decoded検査を繰り返さない。

単一currentの最小6project Release CoreCLR buildは警告0・error0、54focused確認、34完全状態／差分／event等hashと5拒否がpassed。小plain12／joint13／authoring14／Large37の保留FIFO、両側Queue／RNG／component、Body・Joint寿命再利用、workers1／2／4、遅いECS失敗drainと再入拒否後の完全状態保持を公開完全Load参照と照合した。通常の公開Stepで作ったSleep proofはForkで引き継ぎ、外部Loadでは派生proofが初期化されても完全数値状態は一致する。

総Body1,000／4,000はForkと完全Loadを各1回だけ行い、保存906,257／3,621,257bytes、完全保存・Binding・容量一致を確認した。大規模Step／性能比較、128Tick再試験、旧header全suite、Game／GPUは今回実行していない。

記録は `artifacts/physics-large-world/stage7-mutable-fork/` の3JSON。最終診断source23CSのhash・bytesをbuild台帳と照合し、私有source／build／CLI cache410file・16,613,035bytesを削除した。次は7.1bの新Large Game／一般ECS、12MiB current-only保存、同期batch／明示splitと集計＋選択1体Inspect。その後7.2のLab／Console、7.3のSDK・短い試遊へ進む。hostの完全保存費用、全体copy／graphと64Hz残務はこのForkだけでは解消しない。

## 工程7.1b: 独立Large Game・一般ECS

基準は工程7.1aコミット `3bb100d`。[公開Game／保存契約](../spec/physics-large-game-v1.md)。新しい `PhysicsLargeMutableGame` はWorld1024／4096とECS2048／8192、Game Body容量1024／4000を明示する。保護Static Body1と別Plane床1、再利用slot・UUID／完全handleの寿命、同期128／512／1000と明示256/Tick split、保留入力／削除、単調Game時計・Scene世代、64Tick／操作のbounded historyを接続した。通常Executeはaccepted Session Forkと正確な保存長計数を使う。独立LMUTGM01はcurrent-only・12MiB、外部Loadは完全検査とcanonical一致を維持する。

実Sampleの11project Release CoreCLR CPU buildを使い、93focused・55hash・6拒否がpassed。旧3Game codecの初期／保留／1Step Load・Fork一致、小さい同期128とsplit512の256／256・予約中再開、完全寿命の入力・削除・slot再利用・保護Body、後段logic失敗時の全状態保持、resetの単調clock、通常3Bodyの64Tick Sleepを確認した。DevelopmentOwnerのbounded rebase・保留checkpoint・Restart／wireもCPU fixtureで確認した。metadataは集計と選択1体で約8.42KB。実Console／画像は次工程である。

1,000／4,000は初期と1Tick、保留Impulse／RNGから完全Loadして2操作のsuffixを比較した。GameとSessionの計数長は完全Saveの実長と一致。保存は950,304／3,797,304bytes、Entity数1001／4001。単一fresh Gameの観測は次の通りで、小fixture後のJIT・自然GC条件、cold／warm窓・旧→新改善率・p95／p99ではない。

|総Body|構築ms|Game Execute Step ms|明示完全Save ms|保留完全Load ms|
|---|---:|---:|---:|---:|
|1,000|23.5244|6.7997|4.7112|104.1040|
|4,000|85.2002|28.0251|18.3709|383.9531|

4,000の28msとhostの繰り返す完全保存は64Hz残務。ゼロ重力・疎なraw Sphere／Boxの機能接続であり、床へ落下する密集Scene・一般Joint／CCD／Controllerや描画性能を保証しない。Native／SDK／GPU、旧128Tick・全旧suiteは実行していない。

初回buildはsnapshot検査の局所変数名衝突CS0136が2件で停止した。最終選択lookup名だけを修正し、同mirrorの2回目buildは警告0・error0。失敗理由を小さいJSONへ残した。最終source427file・診断6fileのhashを実checkoutと照合し、私有source／Build／CLI cache794file・107,769,712bytesを削除した。記録は `artifacts/physics-large-world/stage7-large-game/` の4JSON。次は7.2の差分表示・可視Lab／Console、その後7.3のSDKと短い試遊へ進む。

## 工程7.2: 差分表示・可視Lab／Console

基準は工程7.1bコミット `46c272a`。[公開制作契約](../spec/physics-large-development-v1.md)。opaque参照tokenと直前Stepのpredecessorから、同じ状態はReuse、直接の変更分はDelta、Load／reset／別Fork／欠落は完全ECS Bootstrapへ分ける。表示Frameは私有候補で作り、Captureと公開準備成功後のCommitでcacheを採用する。UUID・完全handle・Colliderの寿命、PlaneのBinding-only、選択／Sleepの色、共有2Mesh／5Materialを接続。tokenと表示集合は保存外で、旧1,000／4,000初期Save hashはそのまま一致した。

新Sample入口large1000／large4000、独立Large Lab、既存Consoleへの明示aliasを接続。初期総数、Burst／NaturalSleep、caller workers1～32（既定4）、ログ3level（既定Test）を選べる。保存起動は受理された最後のbranch initial Gameからrecipe／seedを引き継ぐ。Clearは保護Body1を残し、同期128／512／1000、明示split、完全寿命のImpulse／削除、集計と選択1体Inspect、Save／Load／Restart／Reloadを使う。手動Stepと固定64Hz・最大8Tickの試遊Loopを維持し、Labは上限と破棄実時間をHUDへ出す。

必要な93focused（表示CPU60、Lab CPU7、最大GPU frame4、可視Lab2、Console20）と11hashがpassed。表示は私有Frame配列、discard、非Pose入力のReuse、正しいDelta、遅いlogic失敗、Fork同状態／2Tick欠落／同epochで連続Tickの別Fork反例、削除／128再生成の世代、正常3BodyのSleep64／完全Load色を確認した。CPU表示の参照は新しい完全ECS Bootstrapであり、独立した物理数学の参照とは呼ばない。

実VulkanでBody4,000＋Plane1の4,001instanceを1frame Captureし、小さいFrameCommitmentで既存4,096枠を通した。可視Labは14frame／16paintで、Clear→同期128→選択Impulse→保留Save／Load→削除→split512を完了し640Bodyとなった。Consoleは23操作で保留split再開・完全Load／Replay・別PID Restart、実Methodのscore変更、失敗Method／破損Restore／実際の失敗Build候補の旧owner保持、成功Buildの再接続・画像一致、Clear後の保存総数による再起動を確認した。Testログは短い循環保存。6GPU ownerのNative合計582／582、live／allocation0、CoreCLR Module4／4 unloadを確認した。通常の直接GPU PresentではなくVulkan readbackをWin32/GDIで表示する経路である。

ビルドはSample／Console／Labの最小CoreCLRだけ。CaptureとLab Windowの各namespace参照不足、普通のNative lockとCoreCLRのNU1004を3小JSONに残し、型参照と私有offline restore設定を修正した。成功済みSample／ConsoleはLab-only修正で再実行せず、各製品の最終compileは警告0・error0。外部共有lockは変更せず、私有mirror／cache-only restoreで検査した。長いPlay／性能／Native／SDK／旧128Tick・全旧suiteは今回行っていない。

最終source642fileのhashを実checkoutと照合し、私有mirror／build／shader／Reload候補・終了済みRunner、不要な途中保存1,898file・260,713,337bytesを削除。記録は `artifacts/physics-large-world/stage7-development/`。短いJSON、PNG、Console final8,588bytes、Lab latest610,954／明示pending125,067bytesを残した。次は7.3の独立SDK10、作者側の生成・再開と短い通常JIT／自然GCの試遊計測へ進む。全体copy／host完全保存と64Hz残務は保持する。

## 工程7.3: 独立SDK10・保存再利用・30秒のStep費用

基準は工程7.2コミット `421df54`。[制作契約](../spec/physics-large-development-v1.md)の独立SDK10と、[保存の再利用](../spec/physics-large-game-v1.md)を追加した。完全writer・長さ・SHAが成功した私有bytesだけを共有し、公開Saveは独立copyを返す。全Execute候補で失効させ、failed候補は元cacheを保持する。外部Load・codec・fingerprint・保存長計数は維持した。これは同じ受理状態の繰り返しwriterの削減であり、毎Tickの新保存やhostのcopy／hash／wireを省く変更ではない。

SDK10はschema／ID／serializer／migration／factoryを厳密に照合し、Large専用Programと公開Game／表示／Capture sourceを生成する。CLIの `PhysicsLargeMutableDevelopment` create／専用openと、Consoleの明示Large alias推定を接続した。SDKはSample assemblyや旧64Body sourceを要求せず、framework・language・development・compiled Logic SHAを自身で宣言する。保存からprofile／recipe／seedを継承し、fresh-onlyの初期countと保存の同時指定を拒否する。旧SDK7のLarge options拒否を維持した。

最小Release CoreCLRのSample11project、CLI10project、独立SDK11project、修正したConsole12projectを逐次compileし、すべて最終警告0・error0。SDK生成は実CLIから行い、空の私有親Directory.Build.propsでrepositoryの設定継承を遮断してbuildした。namespaceのみの生成10sourceと現production8template、全manifest receiptを照合した。Sample source432fileとSDK側の凍結source583file、全記録productのhashを実checkoutと照合してから整理した。

保存cacheの35focusedは公開配列所有、Fork共有と独立編集、全action失効、完全Load、遅いlogic失敗のFIFO／RNG保持と再開に絞った。CLI／Consoleの12確認はstrict tuple・option・旧SDK7拒否と新入口の引数解決。正しい引数の確認は私有の意図的失敗launcherまでで、可視Consoleの再認証とは呼ばない。可視GPUの根拠は7.2を維持し、今回のGPU／旧full suiteを繰り返していない。

実Sample／SDKの別PID CPU Runnerを、NaturalSleep・独自seed・3BodyのDEVHOST1から起動した。Play→固定8Tick→Pause→Exitが正常で、完全LMUTGM01は別の公開手動8Step ownerと一致、Sample／SDKの完全checkpointも一致した。Playログは操作packet／NDJSONを生成せず、実Module2／2 unloadを確認。初回の起動確認は診断が既存Reload必須の `DOTNET_MODIFIABLE_ASSEMBLIES=debug` を渡さずMETHOD_UPDATE_DISABLEDでready前停止した。診断の子環境と失敗stderr保存だけを直し、Sampleだけ再compileして起動確認を再実行した。先に成功した35cache確認のproductionは変更していない。小さいfailure JSONを保持する。

### 30秒連続Stepの観測

Windows x64、CoreCLR10.0.12、論理16、caller workers4、通常tiered JIT・自然workstation GC／Interactive。固定dtのGame Execute Stepを休止なしで各30秒実行した。物理・ECS・trusted候補・内部保存長計数を含み、明示Save／Load・Inspect／host／描画は窓外。固定64Hzの実時間Playや描画FPSを測った値ではない。静止・接触なし・ゼロ重力のraw Sphere／Box、Joint／CCDなし。今回の実Island Jobs／rangesは0で、workers4を並列負荷の実績としない。

|条件|通常warm Tick|測定Tick|p50／p95／p99 ms|最大ms|15.625ms超|全thread割当MB/Tick|
|---|---:|---:|---|---:|---:|---:|
|1,000総Body、Dynamic999、Sleepなし|16|5,062|5.7122／7.0727／8.3486|37.6902|16|3.6225|
|4,000総Body、Dynamic3,999が通常Stepで全Sleep|64|6,663|4.3758／5.5522／6.4653|11.7210|0|6.2175|

MBは10進。両条件のp95≤12／p99≤15.625msは満たしたが、1,000には16回の外れ値があり安定64Hzとしない。4,000はactive0の限定結果で、一般稼働4,000や密集の保証ではない。Gen0／1／2は1,000で1760／908／908、4,000で3466／2802／2138。毎Tickの全体copyと割当は残る。

親の1秒間隔sampleによるprivate peakは70,234,112／81,723,392bytes。子の構築・warmを含むwindow終了までのprocess lifetime working-set peakは102,625,280／180,264,960bytes。前者は瞬間最大ではなく、両値とも窓外の完全Save／Loadのpeakを含まない。毎Tickの詳細traceを残さず、小さい集計とsampleだけを保持した。

|窓外の単発観測|1,000 ms／割当MB|4,000 Sleep ms／割当MB|
|---|---:|---:|
|明示cold Save|11.6647／19.274|38.6196／78.973|
|同状態のcache-hit Save|2.0149／0.950|0.6514／3.849|
|完全外部Load|137.1956／113.599|508.5053／467.280|

coldとhitは同じ状態の別経路各1回で、旧→新AB改善率や平均として扱わない。完全保存は950,304／3,849,328bytes。終了状態と、Impulse／RNGを保留した完全保存から1Step再開した状態・全delta／event hashが一致した。以前の128Tickを再実行していない。

別の保護Body1 ownerで、同期1,000受付62.3905＋次Tick全件完了70.4198＝132.8103ms。停止中生成の100ms目標には届かず、稼働中の1Tick予算も超える。明示split1,000受付0.8907ms、続く4Tickは37.4389／26.2117／33.0170／35.2435msで256／256／256／232を生成した。4Tick完了は確認できたが、分割しても各Tickの15.625ms目標を満たさない。fresh ownerでの単発観測であり、両modeのJIT／GC条件を揃えた改善率は作らない。

### 整理と次の優先順

`stage7-sdk/` と `stage7-trial/` に小さいJSON・source／product hash、起動失敗1件、必要な初期／終端checkpointだけを残した。8記録processの終了とModule2／2の回収を確認し、私有mirror／build／生成SDK／offline CLI cache・終了済みcompiler、不要log／marker、同一checkpointの重複を2,267file・258,411,351bytes削除した。共有工具／NuGet cacheは保持する。

工程7.3までの限定試用入口は接続済みで、計画全体の性能受入・出荷完了とは区別する。残る作業は次の順とする。

1. 工程1の状態を持つ生成／削除journalを集約し、1,000生成の受付＋完了とsplit Tick費用を下げる。
2. 工程2／5の全体copy・寿命集合・allocator・ECS mirrorとSleep graphを削減し、一般active数を中心に処理する。3.62／6.22MB/Tickを残したまま規模保証を広げない。
3. 工程6の密な最大Island／Joint準備、一般Controller／Cast／Shape・Joint・Mesh CCDを必要なSceneから拡張する。既存の限定結果を一般4,000性能へ置き換えない。
4. 工程7の新状態cold Save・外側checkpoint／wire・描画を含むPlay応答を短く測り、必要な費用を削減する。現在の同状態Save再利用だけでhost64Hzを達成したとはしない。

## 工程8：生成・コピー・密集割当・host応答

2026-10-09。旧productionは `9737b78`。[公開契約](../spec/physics-large-cost-reuse-v1.md)、再現helper `eng/verify-physics-large-cost.ps1`。最小Sample／CPU ConsoleのRelease CoreCLR closureだけをoffline buildし、警告0／error0。GPU、Lab、Native、全SDK生成、全旧suiteは追加実行しない。変更したGame3ファイルはSDK10 templateへ同bytesを反映し、共通8 C# sourceの照合を記録した。

一般ECSの受理Storageとallocator metadata、Large Gameのlive／pending／backlog／input容器を読み取り専用共有し、最初の書込み前に分離する。完全寿命・metadata検査の成功をexact参照で再利用する。MutableのBody authoring bytesは完全Decode成功時に私有証明を作り、受付／Stepで同じ値を再解析しない。Pose同期は凍結Body lookupを読み、追加dense配列と辞書を作らない。公開getter／Saveは防御copy、外部Loadは完全検査を維持する。

空拘束のIsland準備を省き、通常形状の位置補正用OriginalsはTick私有scratchをrefillする。密集時の位置witness辞書は、最初の成功計算後に既知contact数を最大8192へ切り詰めて予約し、大きな配列の段階的成長を減らす。数値順・反復数・上限・失敗保持とworker隔離は変更しない。hostは完全検査・writer・footer／wire SHA成功済みのDEVHOST1を再利用し、同候補のhash／checkpointを重複生成しない。Console clientは受信時に全検査してから返信を一括採用し、HUD getterでStateを再解析しない。pluginに渡すLoad／Replay配列も分離する。

### 必要な確認と出所

既存Large Game93確認／55hash／6拒否とcache35を確認した。追加のCost12確認／11hashはECS Default／Test2048の両方向Fork、allocator世代／minfree／FIFO／RNG／Restore、Large共有Ragdollの遅いcallback／Job失敗・drain／retryを含む。64 Geometry Boxは一つの接触島と32独立pair島を32Tick、逐次と4workerで毎Tick完全保存・全eventを照合し、Tick16に完全Loadした。最終の辞書予約変更後も11hashと128Tickの計測終端が旧版に一致した。

Body receiptの16確認／10hash／4拒否は、Continuous raw Sphere＋filter、static Geometry Box、Trigger Capsuleの混合保留、両ownerで異なるFIFO／RNG、caller・Save配列の所有、jobs4／逐次・jobs2再開suffix、遅いECS失敗保持／retry、duplicate Bodyとfuture referenceの先頭診断を確認した。Host32確認／4hashはpublic Control／Save／Game、悪いcustom Fork、Replay入力変更＋失敗保持、固定8Tick／manual一致、isolated late captureの破棄・retry、Inspectorの実JSON容量を含む。実CPU Consoleは完全Restartとsuffixが旧版と同じ4hash、候補側public返信・packet所有と拒否保持8確認、4runner正常終了／Module4回収を確認した。合計84の共通保存／event hashと共通拒否が一致した。

原本は `artifacts/physics-large-world/stage8-cost/`。最初のcandidate productを使ったGame／cache／Host／Consoleとreceipt、辞書予約を加えた最終Sampleのcost-reserved／30秒窓を区別し、`product-cost.json`／`product-final.json`へraw source／product SHAを残した。baseline30秒はproduction変更前に固定した旧sourceで、元診断の古いcheckpoint文字列 `421df54` をproduction証拠として使わない。実出所はsource inventoryと旧HEAD `9737b78`。起動時のJIT環境指定の拒否2件は短い失敗記録へ整理し、通常JIT窓と固定JITの既存Game確認を分けた。

### 通常JIT・自然GCのGame Step窓

Windows x64、CoreCLR10.0.12、論理CPU16、Workstation GC／Interactive。同条件の旧／新各30秒、4worker、無休止Game.Execute(Step)。1,000は接触なし・zero gravity・Sleepなしのraw Sphere／Box、4,000は通常64Tick後に3999 Dynamic全Sleep。両窓はhost Save／wire／描画を含まない。毎Tick保存・公開World getterや強制GCは使わない。

|条件|旧→新 p95 ms|旧→新 p99 ms|旧→新最大 ms|旧→新割当 MB/Tick|15.625ms超 旧→新／測定Tick|
|---|---:|---:|---:|---:|---:|
|接触なし1,000|7.5665→7.3239|10.3215→8.8635|34.3661→25.0487|3.622→1.809|7→3／4876→5105|
|4,000全Sleep|6.3298→3.5064|8.1629→4.1152|14.8084→7.6933|6.217→2.057|0→0／6366→10873|

1,000の割当は約50%、4,000全Sleepは約67%減った。1,000には予算超過が残る。窓中の1秒sample private peakは候補54,259,712／73,121,792bytesで、瞬間最大や構築・完全保存時peakではない。各窓後に完全Save→保留Impulse／RNG→Load→1Stepの状態とdelta／event一致を確認した。壁時計窓の終了Tickは異なるため、旧／新の窓終端hash自体を同一入力の一致としない。

### 生成・保存の窓外単発観測

保護Body1を持つfresh ownerの同期1,000生成は、受付59.1770→47.3801ms、次Tick全件完了77.0322→58.0449ms、合計136.2092→105.4250ms。前工程の132.8103msとは別runで、改善率を合算しない。受付／完了の割当は46.937→31.053／38.385→18.018MB。100ms目標には未達。

明示splitは256／256／256／232を4Tickで生成。旧22.2663／27.5132／30.8743／44.1116ms、新15.1294／20.3270／25.5632／48.0270ms。最後のTickは悪化しており、全Tick予算達成や一般稼働生成の改善済みとはしない。

|明示操作|1,000 旧→新 ms|4,000 Sleep 旧→新 ms|
|---|---:|---:|
|cold完全Save|11.6694→13.1789|36.9984→59.3336|
|同状態cache-hit Save|0.0938→0.2434|0.5956→0.6168|
|完全外部Load|129.6378→147.4263|483.5199→560.2338|

各1回・窓後のGC状態や終了Tickも異なるため、独立したold/new短観測として保持し、改善としない。保存形式／正確な予算／canonical検査を維持したままcold保存と外部Loadの費用は残る。

### 密集接触と実CPU Console

密集はGeometry Box64＋Plane、serial、warm32／測定96Tick。1島は1096接触、32独立pair島は384接触。最初のscratch変更だけでは割当15.424→15.107／3.705→3.570MB、時間66.606→66.158／9.466→9.728msで効果は小さかった。辞書予約を加えた最終候補は次の通り。途中結果を削除して成功だけを選ばない。

|形状接触|旧→最終平均 ms/Tick|旧→最終最大 ms|旧→最終割当 MB/Tick|Gen2回数 旧→最終／96Tick|
|---|---:|---:|---:|---:|
|64Box接触1島|66.6058→68.8794|93.7040→91.8833|15.424→11.617|288→192|
|32独立pair島|9.4662→9.5945|11.6606→11.3726|3.705→3.146|26→26|

割当は約25%／15%減ったが時間の改善は確認できず、最大島の64Hzは未達。分離した公開timingや数値準備／Narrowphase費用を次に調べ、近似収束やcontact削除で成功扱いにしない。

実CPU ConsoleはLarge1000／workers4、8warm後32回のSend(step)＋16回のHUD getter。wallはchild Game・host完全checkpoint・codec／wire・client受信検査を含む。p50 146.2544→34.3044ms、p95 188.2069→50.9963ms、最大195.2198→62.6863ms、親client割当151.608→10.612MB／操作。親割当にchild分は含めない。固定8Tick一括は278.3632→175.8574ms、完全Restart／Load／readyは3112.9933→2455.5483ms。checkpoint disk writeは1.1041→1.1995msだが、旧packet getterはalias、新版は独立copyを含むため、そのcopy量を性能悪化として比較しない。

短い一組の観測であり、通常の実時間accumulator／GPU描画／一般host64Hzの認証ではない。32操作すべて15.625ms超。外側の完全保存・JSON／wireとPlay操作の頻度は次に削減する対象。

### 次の優先順

1. 同期生成の残るBody codec／ECS構造準備とsplit後半の費用を分け、100ms／Tick予算を目指す。状態のある一般journalは未集約。
2. 密集の一島について公開timingで速度／位置／geometryを切り分け、exact数値準備と接触構築を改善する。最大島を巨大dense行列へ拡張しない。
3. cold保存とhostのcheckpoint／wireを分け、手動Stepの検証経路を維持しながら実時間Playの1frameあたり費用を下げる。
4. 一般active中心処理、Joint／Controller／Cast／Shape・Mesh CCDと描画を含む試用条件を必要Sceneから広げる。今回の疎配置／全Sleepを数千全activeの保証へ置き換えない。
工程8の整理は、記録した19process IDが終了済みであることをGet-Processで確認し、task内部のリンクなし・絶対prefixを検査後に実行した。私有source mirror／build／CLI cache、再生成できるcheckpointとplugin product、空stderr・窓marker等を 2971 file・375323570 bytes 削除した。小さいreport／source・product hash／失敗要約／中間結果／終了・Module回収記録を保持し、共有工具／NuGetと他taskには触れない。詳細は cleanup.json。

## 工程9：稼働Bodyと密集Solverの準備

2026-10-09。旧production `3032a9a`。[契約](../spec/physics-active-cost-v1.md)、helper `eng/verify-physics-active-cost.ps1`。今回も最小Sample closureのRelease CoreCLRだけをoffline buildし、最終警告0／error0。GPU、Console、Native、全SDK生成・全旧suiteを追加実行しない。

### 実装と必要な一致確認

Large／Meshなしの完成graphをowner私有で保持する。ContactsForの元の呼出・全検査を残し、owner索引・Body Id/Static・全Joint・順序付きcontact辺が同じ場合にunion/find、GroupBy、sortとBodyIds再生成を省く。姿勢が動いても接続が同じなら使える。接触出現・消失や構成変更は再構築し、caller提供contactは現在のprepared entry＋poseを照合する。公開Islands.BodyIdsは防御copy、Fork/Load scratchは独立。

完全Body検査成功のshape/poseだけを再利用し、変化したV/L bounds、必要なstrict角速度の三丸め変換、kin/static/rate/context guardを維持する。摩擦の正確な±座標軸の射影は元のInt128/RNEと同じ成分ゼロ化で処理する。慣性応答はphase/worker私有の最後のVector/result1組だけ保持し、同pose・同raw Vectorの直後反復を省く。失敗計算を記憶せず、pose変更とscope終了で失効する。数値mode、演算順、反復数、保存形式と容量は変えない。

21public確認は自然Sleep・外力wake、接触Island merge/split、Trigger、両方向Fork、公開BodyIds所有、workers1/2/4・midpoint Load、Ball JointとKinematic旧fallback、遅いECS失敗・drain／FIFO・RNG保持とretryを含む。16shape境界は既存内部scope/Validateを正規入力で呼び、bounds・診断順・全proof key・defer→strict・nested／worker隔離を確認。4math集約はpublic projection727、long極値／Overflow66、慣性応答16正常＋11retryを元演算／scope外の公開値と照合した。private証明・snapshotを改ざんしない。

共通verify21hash、phase初期／終端／event9hash、初回Cost15hashが一致し、全6追加dense runの初期／終端／全eventも同じ3hashだった。最終value Productでpublic21とmath4を再確認し、変更11sourceのraw SHAが実Productに一致。shape16は同じshape sourceの直前Productでも再確認済み。

### 稼働4,000個の短い通常JIT窓

Windows x64／CoreCLR10.0.12、論理CPU16、自然Workstation GC、serial、timing無効、warm32／測定96Tick。raw Sphere、zero gravity、接触・Joint・CCDなし。通常Stepで4000全Sleepにした完全保存をLoadし、128／256件へ一度だけ公開Impulseを与える。WorldとMutable Session StepChangesを分ける。明示Save/Load、getter、event hashと独立replayは窓外。host／描画・長期64Hzの測定ではない。MBは10進。

|条件|旧→候補 平均ms/Tick|旧→候補 最大ms|旧→候補 割当MB/Tick|
|---|---:|---:|---:|
|raw／active128|23.260→14.976|47.407→37.822|32.519→15.921|
|Session／active128|33.661→21.422|99.321→40.484|38.521→21.956|
|raw／active256|19.913→12.469|37.426→29.416|33.018→16.421|
|Session／active256|28.926→21.665|57.616→39.024|39.364→22.798|

raw割当は約51%／50%、Sessionは約43%／42%減。rawの平均が15.625ms以下でも最大は超え、Session平均は超える。全Body copy、Activity／形状／ECS全体照合をなくしたわけではない。これはgraph/shapeのみの中間Product `candidate/product-final.json` の窓で、最終追加math2fileは接触なしraw Sphereのこの経路では使われない。数千全稼働や密集へ外挿しない。

### 密集の途中結果と最終判定

Geometry Box64＋Plane、初期1096contact／1島、serial、同warm32／測定96、全状態・event完全一致。初回graph/shapeだけでは通常JIT平均70.838→70.913ms、割当11.354→11.635MBで時間改善なし。そのためexact axis射影とlast Vector応答を追加した。

専用fresh processでは、旧76.153msに対して中間のreadonly参照引数を含む候補123.035msへ悪化した。数値は同じだがその引数変更を採用せず元valueへ戻した候補は62.887msだった。直後の旧版controlも200.312msに振れたため、参照渡しを原因と断定せず、通常JITの改善率を作らない。これらの原本と各source/product inventoryを保持する。

最後にTieredCompilation=0／TieredPGO=0だけを指定した一組で実装費用を比較した。自然GC、同じ96Tick、旧／最終の平均89.360→88.358ms、中央値88.691→87.887ms、最大107.392→108.923ms、割当11.640→11.643MB、Gen0/1/2は両方224/192/192。演算省略は数値／例外を保って実装できたが、総時間の効果は約1%と小さく、最大は悪化。固定JITの比較を通常Playや一般64Hzの実績としない。追加計測はこの切り分けで止める。

### 出所・整理・残る費用

原本は `artifacts/physics-large-world/stage9-active-cost/`。旧archiveは3032a9a。`product-phase`、診断だけ更新した`product-checks`／`product-dense`、中間候補`product-final`、追加math＋実験引数`product-dense`、引数を戻した最終`product-value`を区別する。overlay JSONは変更2fileの実SHA、comparison.jsonは出所・共通hash・全窓の結果を記録する。初回reflection診断のtrimming analyzer5errorはliteral Type.GetTypeとDAM属性で修正し、productionを変更して通したものではない。失敗要約だけ残す。

次の主な費用は、全体denseコピーとActivity membership走査、ECS binding／Pose／完全validate、密集の速度Solver・毎行の整数演算、位置witness用の大きい割当、cold保存とhost wireである。今回で密集／ECS／hostの64Hzを完成扱いしない。
工程9の整理は記録した 10 process ID の終了を確認し、task絶対prefix・ReparsePointなしを検査してから実行した。私有source mirror／build／CLI cacheを1613file・217,408,719bytes削除。小さい結果・失敗要約・悪化を含む全中間結果・source/product SHAだけ保持し、共有工具／NuGetと他taskは保持した。詳細はcleanup.json。

容量整理の最後に、性能窓の1536件の毎Tick数値sampleを集計・p95／p99・SHAへ置換し、全JSONをcompact化した。必要なphase8sample／semantic hash／全source・product台帳／中間悪化は保持。最終記録は31file・約509.5KiBで、毎Tick traceや同一checkpointは残さない。

## 工程10：密集の整数除算・座標変換・Tick内scratch

2026-10-09。旧production `99bc953`。[契約](../spec/physics-dense-scratch-v1.md)、helper `eng/verify-physics-dense-scratch.ps1`。工程9のphaseでは密集のvelocityが約54～56%、validation約20%を占めた。今回はその結果から、領域の再作成と整数演算・warm contactの座標変換を改善した。

### 実装と必要な確認

1. PositionWitnessMemoをTickPositionWorkspaceに保持し、4substepで辞書容量だけを再利用する。PositionSolve入口でgeometry参照・unchanged入力・全entryを破棄し、phaseの成功証明を引き継がない。既存のMesh／CCD／activity条件、worker非共有とStep候補の寿命を維持する。
2. DynamicsMath.Divideの非power2経路で、unsigned分子・正の分母が両方2^32倍の場合だけ約分する。商・剰余の比率・nearest-evenとchecked境界は同じ。先行するchecked numeratorとdenominator拒否の順を維持する。
3. warm contactのLocalを既存PositionLocalへ接続する。Conjugate→point差→回転の順を保ち、Geometryの成功matrix.Transposeを再利用する。Compatible／Cached／ValidateStateの位置と短絡順、保存値・反復数・誤差上限は変えない。

最小11project Sample closureをRelease CoreCLR／Windows x64でoffline build。最終警告0／error0。新診断の最初のJSON出力はIL2026／IL3050で拒否されたためUtf8JsonWriterへ直し、productionやanalyzer設定を変更して通したものではない。失敗は小さい要約だけ保持する。

除算854caseは独立BigInteger oracleと比較し、308caseが非power2で共通係数を持つ。符号極値、denominator拒否の先頭順、2^32係数の有無、同率丸めとInt64境界を含む。Local312caseは元のConjugate.Rotateをoracleにし、raw／Geometry、正負identity、一般3D回転、norm64境界、nonunit、共役とpoint差のOverflow、同Geometryでの反復とPosition変更を比較した。いずれも内部pure-mathへ正規入力を渡し、private fieldを書き換えない。

21publicは既存の自然Sleep／wake・Fork・Trigger・密集64Boxの逐次／worker2/4とmidpoint Load、Joint／Kinematic fallback、後段ECS失敗・drain／FIFO／RNG保持とretry。最終Local Productで再確認し、旧21 semantic hashが一致した。全6性能runの初期／終端／全eventの共通3hashも一致。性能窓後の独立replayと完全Load/reencodeを確認した。最終変更4production＋Program＋2診断の7source raw SHAを実Productへ照合した。Programは診断hook挿入の改行だけをcompiled mirrorに合わせ、内容を変えていない。

### 短い密集比較

Windows x64、CoreCLR10.0.12、論理CPU16、serial、自然Workstation GC、timing無効。Geometry Box64＋Plane、初期1096contact／1島、warm32／測定96Tick。保存、getter、event hashと独立replayは窓外。MBは10進、Gen2は96Tick全体。p95はnearest rank。通常JITと固定JITを合算しない。

|候補・条件|旧→新 平均ms|旧→新 p95 ms|旧→新 最大ms|旧→新 割当MB/Tick|Gen2旧→新|
|---|---:|---:|---:|---:|---:|
|最初のscratch＋Divide、固定JIT|88.626→98.387|92.809→158.861|94.529→189.940|11.643→10.409|192→163|
|同2変更、通常JIT|61.309→61.692|71.812→70.947|76.781→85.826|11.639→10.128|192→163|
|Localも接続した最終版、通常JIT・fresh pair|61.023→52.864|68.315→55.621|75.602→69.371|11.638→10.128|192→164|

最初の2変更だけでは割当は減ったが、固定JITの時間は悪化し通常JITはほぼ横ばいだった。このため、以前の読取監査で次順位だったLocalのmatrix経路を追加した。新しい変更に対してfresh通常JIT pairを一組だけ実行し、約13.4%の平均時間・13.0%の割当削減を確認した。個々の変更の改善率を足さず、初回の悪化も残す。最終版の固定JITは再実行していない。

最終両窓は96/96Tickが15.625msを超え、密集64Hzは未達。通常JIT一組の短い観測であり、長期安定性、host／描画、一般4,000全稼働やJoint／Controller／CCDへ外挿しない。次の主対象はcontact／eventの大配列と辞書の残るLOH候補、毎rowの速度演算・位置準備、全体copy／ECS照合とhost保存・wire。実LOH容量・GC停止時間を計測したとは扱わない。

### 出所と整理

原本は `artifacts/physics-large-world/stage10-dense-scratch/`。旧は99bc953 archive。`product-final.json`は最初のscratch＋Divideと共通診断、`product-local.json`は最終Local＋共通追加診断。baselineのproductionは不変。候補の唯一の追加production変更はlocal-overlay.json、全比較と実source照合はcomparison.jsonへ記録した。GPU／Console／Native／全SDK／全旧suite／長期運転は追加実行しない。

工程10の整理では、全foreground実行セッションの終了後、task内の絶対prefix・祖先／子孫のReparsePoint不在を確認して私有source／build／CLI cacheを削除した。1,618file・217,550,424bytesを回収。性能の576件の毎Tick sampleはp95／p99・予算超過数・SHAへ置換し、全JSONをcompact化した。21file・約320KBの集計、全中間悪化、数値境界・保存／event hash、source／product台帳と失敗要約を保持する。共有工具／NuGet・他taskは保持。詳細はcleanup.json。

## 工程11：連続配列・SIMD・Jobs・NativeAOTのAABB実験

2026-10-09。ユーザー依頼の4段階を整数AABBで試した。[契約](../spec/physics-aabb-simd-v1.md)、helper `eng/verify-physics-aabb-simd.ps1`。出所はff663b9、結果は `artifacts/physics-large-world/aabb-simd-v2/`、初回ビルド失敗は兄弟の `aabb-simd/`。今回のkernelはWorld／treeから呼ばず、既存数値・保存・event・候補順を変更しない。工程10の52.864ms/Tickを短縮した結果ではない。

### 実装と最小確認

MinXYZ／MaxXYZの6列long SoAへ小さいpure Scanを分離。signed比較だけで閉AABBを判定し、Scalar／128／256／Auto、caller所有byte出力、全検査前書込なし、端数Scalar、割当・辞書・Worldコピーなしとした。既存Core Jobs4sourceで固定範囲を分担し、Complete後にhit数・全出力を照合。共通kernel sourceをCoreCLR probe／NativeAOT probe／NativeAOT共有DLLへCompile Linkし、pointer/count/status ABIとhost／DLLそれぞれのGC counterを接続した。

.NET SDK10.0.401／runtime10.0.12、Release win-x64、Workstation GC・論理16。NativeAOTはAVX2専用targetで、実CoreCLRのISAをpublish／起動前に確認する。全Target／portable AOTやC++比較ではない。DLLはprocess終了まで保持し、unloadしない。全経路のbuffer確保／pin、DLL Load・bootstrapとgraph宣言は窓外、Schedule／CompleteとDLL callは窓内である。

初回はCoreCLR compile後、Native publishのComputeManagedAssemblies taskhost接続がMSB4216／4027で停止。固定host変数のretryも失敗し、同source・同publishを承認済みsandbox外経路で実行したところ成功した。fresh v2の3製品buildも成功。共有工具やSDKを変更せず、失敗2回と復旧を小さいsummary／log SHAへ残した。

両runtime各27確認group・30結果hashが一致。空／尾部・signed極値・touch・mode／長さ／容量・全6入力列alias・query alias・巨大count metadata拒否、Jobs1/2/4を含む。Costの372窓も6種の共通input／全出力hashをVerify oracleと照合した。rootの13source SHAと凍結mirror、9product SHA一致。追加のWorld／GPU／Console／全SDK回帰は行わない。

### 短い実測と採用判断

通常JIT flag unset・自然GC、各runtime1run。mode別4096の10000call warmと各cell8warm、32sampleの固定内loop。全窓の計測時間合計はCoreCLR2.65秒／AOT2.38秒。p95／最大はsample平均call値で、個別call／Tickのtailではない。以下は事前packed・直接callの中央値、単位µs。

|条件|CoreCLR Scalar→256|NativeAOT Scalar→256|
|---|---:|---:|
|4,096 高hit|5.091→3.628（約29%減）|6.493→3.552（約45%減）|
|4,096 早期X拒否|2.520→3.887（悪化）|2.767→5.007（悪化）|
|4,096 高hit・packing込み|16.476→15.093|17.922→14.912|
|65,536 高hit・256・逐次→Jobs4|72.225→49.250|76.700→38.200|

4,096高hit・256のJobs4はCoreCLR20.353µs／AOT18.938µsで逐次より遅い。JobのScheduleごとのcaller割当は4workerで1008／1032bytes。65,536ではJobs4の中央値改善があるが、CoreCLR最大sample平均402.4µsという外れも保持する。4,096高hitの同source DLL256はCoreCLR3.491µs、直接3.628µsとの差は小さく、nativeへ全面移植する根拠にはならない。初回64件のpacking窓などを含む全中間結果を保持し、都合のよいwindowだけへ置き換えない。

通常のserial scan窓はcaller／DLLで割当0を観測。別のpack窓にcaller24／40bytesがあり、全process常時0とはしない。DLL側のserial窓は0。peak working setはCoreCLR59.19MiB／AOT36.01MiBで、World memoryの比較ではない。毎回のpackingは4096件で約10.5～11.5µsとなり、多くのkernel時間より大きい。

結論は内部実験として保持し、World／treeへ自動採用しない。疎なtreeは比較自体を省くので全Body SIMD scanへ置き換えず、次の実適用ではdirty列の準備・必要範囲だけのbatch化と、主費用の状態比較／拘束準備を対象にする。SIMD幅とJobs分担は入力量・拒否分布込みで選ぶ。密集／ECS／hostの64Hzは未達のまま。

### 整理

全foreground実行終了後、task絶対prefix・祖先／子孫ReparsePoint不在を確認して、初回／v2の製品・私有mirror／build／CLI cacheと重複capability・空ログを削除。415file・147,286,747bytes（約147MB）を回収した。12JSON・約350KBの集計、全悪化・拒否／復旧、Source／Product SHAを保持。Build ledgerは原byte／SHAを維持し、runからの参照も照合済み。共有.NET／NuGetと他taskは保持。`comparison.json`／`cleanup.json`を参照する。

## 工程12：Worldの接触・Joint拘束準備

2026-10-09。旧productionはce3f700。[契約](../spec/physics-world-preparation-v1.md)、helper `eng/verify-physics-world-preparation.ps1`。工程11の連続配列と成功計算の再利用を実際のWorldへ接続した。新しい数値mode、SIMDのrow並べ替え、反復数削減や接触省略は追加しない。

### 実装と必要な確認

通常velocity接触の両Body位置をphase私有の2int連続配列へ一度だけ解決する。初回は元のA→B Readが成功した位置で準備し、以後も同じcandidateの現在速度・角運動量を毎回読む。rigid両endpointの行だけ直接A→B Storeし、Plane／Mesh代理endpointを含む行とLegacyは旧経路。serial／island別workspace、worker-local添字、毎phase reset、全Jobs drain後だけ同Step容量再使用を維持する。次Tick／World／Fork／Load／保存へ準備を引き継がない。

Joint ProjectionのBall／Hinge anchor、axis、referenceを既存成功行列へ接続した。Geometryは完全Quaternion-keyのMatrixForOrientation、rawは元のToMatrix3とTransformを使う。A→B・後続Unit／Evaluateの順、Validate、反対軸fallback、row数・factor・世代／lease・初回RHS・残差を維持する。Advanced JointとCoupled contact Jobs／PGSは変更していない。

新しいWorldProbeはEngine.Core／Engine.Physicsだけの最小2engine closure。Release win-x64、SDK10.0.401／runtime10.0.12、NativeAOTは既定x64命令セットでAVX2指定なし。実DynamicCodeSupportedはCoreCLR true／AOT false、両Workstation GC・論理16。4製品のcompile／publishは警告0／error0。初回Nativeは既知のsandbox taskhost MSB4216／4027で停止し、同source・同publishをsandbox外で復旧した。failed原台帳・短い失敗／復旧要約を保持し、sourceやSDKを変更して通したものではない。

通常／Legacyの各4製品が79focused確認・47権威項目で一致。密集64Box、Coupled6Box／3Ball、一般3D回転Hinge raw／Geometry、非連続ID・共有Static、同contact数のendpoint置換／merge／split、materials、Plane／Mesh、Fork、Jobs1/2/4とmidpoint Loadの完全Save／eventを比較した。共有Staticでは実VelocityIslandJobs／JobRanges採用も検査した。raw Hingeには遠方Static Geometryを加え、raw endpointを維持してProjection分岐を実行する。接触を持つ候補の後段drift bound失敗はDYNAMICS_BOUNDSが一致し、元保存保持とretry成功を確認した。

Cost／Phaseは各2cell×4製品を一組だけ実行。窓後の完全Load／reencodeと独立replayの終端Saveが一致し、replay event hashも共通。Phaseは測定中に返された全4Tick eventもreplayと照合した。Costのevent hashは窓外replay由来であり、測定中のevent traceを保持した値とは区別する。成功suiteの追加反復、ECS／Session／GPU／Console／全SDKの再検証はしない。変更していないECS／FIFO／RNG／Module契約は以前のfocused結果を維持する。

### 短いWorld Tick比較

通常JIT flag unset・自然GC、serial、timing無効、warm32／測定32Tick。Save／Load、getter、JSON、hashと完全replayは窓外。p95はnearest rank、割当MBは10進。次は同じ一組の旧→新で、以前の工程10やAABB実験の改善率を合算しない。

|条件|平均ms|p95 ms|最大ms|割当MB/Tick|Gen2旧→新／32Tick|
|---|---:|---:|---:|---:|---:|
|CoreCLR dense64／初期1096接触|54.826→52.337|71.474→65.781|73.415→66.848|10.126→10.135|53→54|
|NativeAOT dense64／初期1096接触|92.426→89.260|103.815→92.828|114.456→96.127|10.338→10.348|53→55|
|CoreCLR Coupled6／初期24接触・3Ball|1.578→1.520|1.821→1.725|2.157→1.823|.1626→.1628|0→0|
|NativeAOT Coupled6／初期24接触・3Ball|1.824→1.802|1.959→1.930|2.006→2.049|.1633→.1636|0→0|

denseの平均は約4.5%／3.4%減。配列を追加するため割当は約8.56KB／9.93KB/Tick増え、GC回数も減っていない。この条件ではAOTがCoreCLRより遅く、native化すれば自動で物理Tickが速くなるという結果ではない。Native Coupledの最大は悪化した。Coupled6は安定した床接触の小sceneで、PositionJoint timingが0だったためProjection行列準備の時間短縮を実証した窓とはしない。Projectionの数値／経路一致は上記Hinge確認で検証した。

別processのphase診断はwarm2／測定4、timing有効の短い窓。CoreCLR denseの総wall平均115.466→165.697ms、velocity65.792→101.263msへ悪化し、preparation／validation等も高くなった。Native denseは総92.541→88.969ms、velocity62.533→60.211ms。Core Coupled総1.938→3.485ms、Native1.958→2.010msも悪化として保持する。初期JIT／観測条件の影響も考えられる短窓だが、原因を特定したとはせず、warm32のCostと合算・置換しない。phase内position詳細は重複計測で総時間へ足さない。

denseは両runtimeの全32Tickが15.625msを超え、64Hz未達。今回の採用は演算／保存／失敗契約を維持した小さい検索・準備削減で、長期Playや全入力の改善認証ではない。残る主費用は速度Solverの整数演算とBodyMath照合、位置／完全validation、全体copy・割当とECS／host。AABB scanの全面導入やnativeへの全面移植へは進めない。

### 出所と整理

結果は `artifacts/physics-large-world/stage12-world-preparation/`。旧archive／新freezeは各150source、各15productをSHA照合し、共通probe／helper3fileは同byte。全run参照raw product／report SHAも確認した。`completion.json`は比較・意味確認・出所をまとめる。Product台帳は原byteで保持する。

全foreground終了後、今回の私有source／product／build／CLI cacheと重複成功stdoutだけを削除。task絶対prefix・祖先／全子孫ReparsePoint不在を検査し、1,029file・320,722,131bytes（約321MB）を回収した。29JSON・約330KBの集計、失敗／復旧、source／product／runのraw台帳を保持。Costの32Tick数値sampleは小さい必要な計測記録として残し、全Body保存／eventの毎Tick traceは出力していない。全保持SHAとrunからのreport／product参照は不変。共有工具／NuGetと他taskは保持。`cleanup.json`を参照する。

## 工程13：計算用SoA・Narrowphaseバッチ・拘束フェーズ

2026-10-09。旧productionはf4369c5。[契約と公開入口](../spec/physics-ecs-structure-v1.md)、helper `eng/verify-physics-ecs-structure.ps1`。ユーザーのECS性能構造の依頼に従い、計算用データ配置→Body-pair並列判定→同一Island内の依存フェーズを追加した。

### 実装と選択

通常velocity phaseで拘束に参加するBodyだけを一度解決し、位置・質量・速度・角運動量を連続long列へ配置する。Quaternion／Geometry／定義はreadonly metadata。phase私有で反復末尾にcandidateへflushし、同Tick容量だけ再使用する。小Islandへ一律32slotを確保せず、endpointの上限を一度予約する。Jointの既存BodyMath準備、全Body検証・位置補正・最終残差とwarm cacheは維持する。

StepJobsのBody-pair Narrowphaseを256window／32pair以上で連続range化する。既存BVH・filter callback・default-comparer owned除外set・Plane／Mesh・canonical sortはownerに保持。workerのordinal別結果を全drain後に元pair順で採用し、各pair直後の容量拒否と最初の例外を保持する。

contact→Jointのcanonical順に、同じDynamic Bodyを更新する前行より後の依存フェーズを作る。Staticはread-only。同一Bodyの演算順を変えず、数値mode／codecを増やさない。thin waveを一つのserial graph nodeへ連結し、各waveの失敗cutoffを維持する。成功行だけBody／Impulse／JointStateを反映し、後ordinalが先waveで失敗しても前ordinalの後waveを完了して元の最初の例外を返す。

通常`StepJobs`は幅16以上、明示`StepJobsWithVelocityWaves`は幅6以上のwaveを3row目安のrangeへ割り当てる。既存3引数API・独立Island並列化を維持し、試行設定は呼出ごとで保存しない。Controller／Advanced Joint／CCD／Legacyの旧fallbackを保持する。内部phase並列化はvelocityに限定し、positionの一般連成や一般ECS数値チャンクの全面改造とは区別する。

### 初期非採用と悪化の調査

初期v1のCore Verifyは最初のdense Tickで全Save／event一致後、wave採用assertだけに失敗した。私有の小compileから凍結v1 DLLを呼び、public Contacts／Bodiesで依存レベルを独立再現した。1096行／216wave、最大幅7、旧nodeBudget432で、1024node上限ではなく幅16条件が非採用の原因だった。私有cacheや証明のreflection／書換えは行わない。v1 failure、product／runとstats-proofを保持する。

v2では幅6を通常経路へ試し、Core121／137確認・77権威項目、実Mutable Sessionの失敗／再開を通過した。denseの実wave採用はColumnBodies64／論理864wave／1092range（4phase配置数、反復dispatch総数ではない）。moving traceではNarrow840pair／16rangeも採用した。通常JIT warm32／測定32の一組で、dense serial61.172→47.528msは改善したが、Jobs4は57.195→73.486ms、割当10.604→12.356MB/Tickへ悪化した。幅6試行の全体費用が利益を上回った実測を受け、v3で通常経路の幅16条件へ戻した。queue／join・反復graph copy・worker完全validation等の個別寄与は未計測。v2の悪化を消さず、明示入口だけで狭いwaveを試せるようにした。

### 最終確認

v3のWindows CoreCLR／NativeAOTは旧121／新143focused確認、共通77権威項目がruntime間でも完全一致。dense、moving密集、一般3D回転raw Sphere／Boxの摩擦、tiny CompoundHull、ordinary contact＋Ball、raw／Geometry Hinge、materials、Plane／Mesh、非連続ID／共有Static、endpoint置換／merge／split、Fork、workers1/2/4、midLoad、後段bound失敗保持を確認した。総4000／128Dynamic＋3872遠隔Staticも2Tick保存・eventが一致し、列のDynamic集合128を確認した。4000全稼働／自然Sleep性能の確認ではない。

新入口は固定public signatureから発見し、workers1/2/4のdense2Tickの全Save／event・midLoadと実採用を6aggregateで確認。純粋なwave helperも同sourceのlinked testで、canonical Body順、後rowの先wave失敗より前rowの後wave失敗が優先されること、同waveの61peer完了とscheduler再使用を検査した。

CoreCLRはCore／Physics／Contracts／Simulation／Physics.Sessionの最小5engine closure。実`MutableRigidSession.StepChangesJobs`でWorldの列計算→ECS pose同期→遅いRNG system失敗を起こし、peer drain、全Physics／ECS／FIFO／RNG保持、retryとmidLoad suffixの完全Save・compact delta／全eventを3aggregateで比較した。NativeはWorldのCore／PhysicsだけでSession／Game／GPUを追加実行しない。

全4製品のcompile／publishはwarning0／error0。SDK10.0.401／runtime10.0.12、Workstation GC、論理16。AOTは既定portable win-x64で命令セットoverrideなし、DynamicCodeSupported=false。既知taskhost制約を避ける固定承認経路でpublishし、同sourceとanalyzerを維持した。Native Verifyの初回RunName重複は実行前guardに拒否され、Core成功原本を保持して`final-native`へ変更した。Native suiteの失敗や再実行ではない。

### 最終の短いTick比較

通常JIT flag unset・自然GC、timing無効、warm32／測定32Tick、serial／通常Jobs4。Save／Load、getter、hash／JSONと独立replayは窓外。全8cellの測定終端Saveが独立replayと一致し、旧／新／runtimeのstart／finalとreplay event hashも一致した。Costの測定32Tick eventを直接収集・比較したとはしない。p95はnearest rank、MBは10進。

|条件|平均ms 旧→新|p95 ms 旧→新|最大ms 旧→新|割当MB/Tick 旧→新|Gen2旧→新／32Tick|
|---|---:|---:|---:|---:|---:|
|CoreCLR dense64 serial|54.822→45.836|68.381→56.335|82.039→57.610|10.415→10.448|54→54|
|CoreCLR dense64 Jobs4|55.589→46.406|71.700→57.466|72.638→78.130|10.603→10.786|36→37|
|Native dense64 serial|94.865→84.066|101.147→86.376|110.062→92.518|10.347→10.381|54→54|
|Native dense64 Jobs4|92.769→81.014|108.444→85.569|122.709→86.812|10.537→10.719|36→37|
|CoreCLR Coupled6 serial|1.803→1.153|3.441→1.272|3.787→1.299|.1628→.1693|0→0|
|CoreCLR Coupled6 Jobs4|1.463→.800|1.877→.939|2.072→.950|.2178→.2286|0→0|
|Native Coupled6 serial|1.830→1.392|1.910→1.607|1.931→2.058|.1636→.1700|0→0|
|Native Coupled6 Jobs4|1.027→.798|1.335→.859|2.287→.941|.2210→.2318|0→0|

dense平均はCore serial／Jobsで約16.4／16.5%、AOTで約11.4／12.7%減。割当はserial約33KB／Jobs約183KB増え、GC削減ではない。Core Jobs最大、Native Coupled serial最大は悪化した。異なるv2窓や工程12の改善率を合算しない。通常dense終端counterはColumns64／Waves0／Narrow0（cache再使用）、Coupled JobsはColumns6／既存Island12job。通常密集の時間短縮は列計算の効果で、狭いwaveやNarrowphaseの短縮を実証したCost窓ではない。

全dense32Tickが両runtimeで15.625msを超え、64Hz未達。一般ECSは32slot Component参照のままで、Worldと同一bufferのarchetype／SoAや全体copy削減、dirty Body中心の完全走査省略は残る。位置Solverの連成並列化、数値順を変えるcoloring modeと誤差上限の評価、Narrowphaseの動くSceneでの性能、一般形状／Controller／CCD・4000全稼働・host／描画・長期Playは別工程。

### 出所と整理

初期記録は `artifacts/physics-large-world/stage13-ecs-structure/`、悪化候補は `stage13-ecs-structure-v2/`、最終は `stage13-ecs-structure-v3/`。最終旧227／新231source、Core各20／Native各4productを凍結し、source／product／全run参照SHAを再照合した。同じ4診断sourceを旧／新へoverlayし、NativeへCore凍結sourceを引き継いだ。raw台帳とCostの小さい32Tick数値sampleを保持する。最終照合・整理は `completion.json`／`cleanup.json` を参照する。

全foreground終了後、3候補の私有source／product／build／CLI cacheと不要なstdout／logを整理した。task絶対prefixと祖先・全子孫のReparsePoint不在を検査し、2,839file・382,887,084bytes（約383MB）を削除。44JSON・1,037,231bytes（約1.04MB）の必要な成功／失敗原本、SHA・集計台帳だけを残し、保持原本のSHA不変を確認した。共有工具／NuGetと他taskは変更していない。
## 工程14：一般ECS数値ページ・接触位置フェーズの残務

2026-10-09。旧productionは1b56241。[公開契約と範囲](../spec/physics-ecs-residuals-v1.md)、helper `eng/verify-physics-ecs-residuals.ps1`。工程13の残務から、一般ECSの数値配置、実Mutable Sessionの一括Pose同期、接触位置補正の順序保持並列化と、動くSceneの短い実Tick比較を進めた。

### 実装

Int64／Booleanだけのschemaを32slotのfield別long列と存在maskへ格納した。Forkは所有tokenを分離して変更pageだけをCOWし、immutable ComponentはGet等の境界で復元する。String／EntityReference混在schema、全range／generation／owner／容量検査、従来codecと保存byteは維持する。公開`NumericChunks`は独立したreadonly snapshot、`CopyNumericRow`は完全handleの行コピー、`SetNumericRows`は全行を検査してから一度公開する。SystemContextは既存read／write・thread／lease権限を適用し、bulkの途中失敗をcatchしてもprefixを残さない。

実`MutableRigidSession`のPose同期は、stackallocの10raw値で現在列と照合し、変更行だけを一度の数値bulkへ渡す。最終Pose照合もraw列を使う。World／ECS／FIFO／RNGのatomic確定を維持する。公開chunkとbulkのコピー、全Bodyの変更照合、完全Get／Saveの復元は残り、一般archetype化や物理Worldとの同一buffer所有の完成とはしない。

projection無しの形状位置補正は支持firstのcanonical group、primitiveは従来のpair内代表を一行として、同じDynamic Bodyへ触れる前行より後のwaveへ配置する。2点manifoldは一つのCorrectPairで実行し、全row算術が成功してからDynamicだけを公開する。Static／kinematic／proxyへの同値Storeも省き共有書込みを避ける。全Jobs drainと最初のcanonical例外、元のBody内演算順を維持する。

v2／v3では通常Jobsは幅16以上、公開`StepJobsWithPositionWaves`は明示試行として幅6以上、64group以上／既存1024node内だけを採用した。速度Solverの選択と既存3引数入口は変えない。幅不足では準備済みgroupをownerの旧ループで再使用する。Joint補正後のprojection-nullだけが対象で、global Joint projection、Sleep／Mesh／CCD／特殊Controller policy／Legacy／private Island workerは従来経路を維持する。最終v4の採用判断は下記を参照する。

### 確認範囲と初期記録

初回v1は両Core buildがwarning／error0。実行前のprobeレビューでMixedSchemaのFieldIdが他schemaと重複していることを見つけ、番号を固有にした。Verify／Numeric／Costは実行していない。reviewとsource／product／buildの原台帳を保持し、物理の実行失敗とは区別する。

v2はCoreCLR／NativeAOTともCore／Physics／Contracts／Simulation／Physics.Sessionの最小5engine closureを構築した。SDK10.0.401／runtime10.0.12、Release win-x64、Workstation GC、論理16。AOTは既定portable x64、ISA override無し、実DynamicCodeSupported=false。4製品のcompile／publishはwarning0／error0。既知sandbox taskhost制約を避ける固定承認経路で同source／analyzerを使った。

新しいWorld確認は各runtime旧69／新101、共通22権威項目がruntime間でも完全一致。shape／primitive／ladder／moving密集のworkers1／2／4、通常／明示位置入口、全Save／event、Fork／midpoint Load、後段bound失敗保持／retry、canonical最初例外とpeer drainを確認した。

数値ECS／実Session確認は各runtime旧26／新42、共通12権威項目がruntime間でも完全一致。65Entityの3page境界、gap／削除再利用generation、Fork双方書込み、mixed String／Reference、重複／後段不正／stale／権限／thread／lease拒否、catch後のbulk prefix不在を確認した。実65Body Sessionの10Pose raw、遅いRNG callback失敗時のPhysics／ECS／FIFO／RNG保持、peer drain、retry／再開suffixとcompact deltaも一致した。旧143suite／Legacy／Phase／GPU／Console／全SDKは追加実行していない。

### v2の短い計測と割当増加

通常JIT flag unset、自然GC、timing無効、warm32／測定32Tickを条件ごとに一組だけ実行した。Core6cell／AOT3cell。Save／hash／Load／独立replayと採用counterの読取りは時間外。測定終端Saveはreplayと一致、event hashは時間外replay由来で測定中traceとは区別する。以下のMBは10進、p95はnearest rank。他工程やv3の改善率を合算しない。

|v2条件|平均ms 旧→新|p95 ms|最大ms|割当MB/Tick|Gen2／32Tick|
|---|---:|---:|---:|---:|---:|
|Core dense serial|50.503→50.101|68.068→66.641|78.644→67.665|10.430→10.150|54→54|
|Core dense Jobs4通常|52.517→48.960|67.675→62.322|71.278→64.415|10.766→13.514|36→43|
|Core dense Jobs4明示位置|50.509→48.126|73.002→58.360|82.024→63.003|10.767→13.515|39→40|
|Core moving serial|18.138→17.129|22.484→18.902|24.607→19.103|13.012→12.733|26→25|
|Core moving Jobs4|15.545→15.983|16.391→17.274|16.419→18.905|13.462→15.906|26→25|
|Core 実Session65 Jobs4|2.228→1.429|3.000→2.507|3.466→2.841|.3784→.4041|0→0|
|AOT dense serial|92.386→90.826|113.050→103.989|122.286→113.382|10.361→10.363|54→53|
|AOT dense Jobs4通常|96.644→91.314|130.612→100.057|133.242→138.187|10.701→13.740|48→54|
|AOT dense Jobs4明示位置|101.110→96.646|145.161→121.812|145.816→130.340|10.701→13.744|49→54|

denseの通常Jobs平均は改善したが、位置groupごとの辞書を4substepで作り直し、割当はCore約2.75MB／AOT約3.04MB増えた。moving Jobsの時間・予算超過15→24／32TickとAOT通常の最大も悪化として保持する。個別費用の寄与を分離計測したものではない。動くSceneはNarrowphase採用を含む実Tick全体の比較で、Narrowphase単独kernelの高速化を証明しない。実Sessionの時間短縮と約25.63KB/Tickの割当増加も両方残す。

v3ではgroup witnessの辞書容量だけを同Tickのworkspaceで再使用する。各substepと新しいgeometry planで全証明・参照をclearし、未使用slotもresetする。全Jobs join後だけ再使用し、次Tick／Fork／Load／保存へ持ち越さない。読み取りレビューでbarrier、拡張失敗保持、row私有、元算術／最初例外／Dynamic出版の維持を確認した。

### 自動採用の判断

v3のCore CostPoolは通常Jobs4のdense／movingだけを一組で比較した。dense平均47.642→48.485ms、割当10.768→11.222MB/Tick、Gen2 53→52／32Tick。moving平均16.000→17.749ms、p95 21.714→34.076ms、最大21.960→35.155ms、割当13.463→13.619MB/Tick、Gen2 26→23、15.625ms超11→19／32Tickだった。AOTのdense通常Jobs4は平均92.248→95.214ms、p95 98.258→101.293ms、最大99.891→102.528ms、割当10.701→11.457MB/Tick、Gen2 54→53、全32Tick予算超で悪化した。辞書容量再使用で大きい割当増加は縮小したが、別runの比率を合算せず時間改善の認証とはしない。

movingはv2／v3とも時間が悪化したため、位置waveは明示`StepJobsWithPositionWaves`だけへ限定する。通常`StepJobs`と`StepJobsWithVelocityWaves`は、group／graph／poolを準備する前に新位置経路を抜け、従来の位置補正を使う。既存の独立Island位置Jobs、velocity列／wave、Narrowphaseバッチは維持する。入力ごとの幅閾値をさらに探索したり、都合のよいCost窓へ置き換えたりせず、この採用判断の必要なSave／event確認だけを行う。

数値ECS7sourceと実Session1sourceはv2以後同じ。Session fixtureは半径1/8mのraw Sphere65個を2m格子に置き、gravity／Plane／Mesh／Jointなし。速度と64Tick（1秒）の移動範囲を含めても接触しないため、新位置poolの64geometry条件を満たさない。v2の数値／Session確認と2.228→1.429msの短窓は、この変更しない経路の証拠として保持し、最終版で追加実行したとは記さない。dense64Hz、一般Joint位置連成、共有数値buffer／dirty照合とhost長期Playは残る。

### 最終確認と整理

v4は候補だけのCoreCLR／NativeAOTを同じ5engine closureとfreezeからbuild／publishし、warning0／error0。Worldは両runtime各113確認passed、共通22権威項目がv3の保持済みbaseline raw両runtimeへ完全一致した。baselineの再build／再runはしない。通常またはworker1の32観測はPositionWaves／Ranges／Groups全0、明示3Sceneのworker2／4の12観測は採用を確認した。v3→v4のsource変更は予定したgate2fileとprobe assertion1fileのみ。現checkout・product・raw report／ledger参照のSHA差分0、ECS8sourceはv2／v3／v4で同一。最終v4のCostは追加実行していない。

結果は `artifacts/physics-large-world/stage14-ecs-residuals{,-v2,-v3,-v4}/`。最終v4の`completion.json`に採用判断・各revisionの意味・必要な確認・全Cost履歴と原台帳SHAをまとめた。`audit.json`は実行source／productと保持baselineの照合を記録する。初期setupのレビュー、v2／v3の全悪化、32Tick数値sampleと原product／run台帳を変更せず残す。

全foreground終了後、4taskの絶対prefix・祖先／全子孫ReparsePoint不在と実行lock不在を確認し、今回の私有source／build／CLI cache・CoreCLR／NativeAOT製品・重複成功stdoutだけを削除。4,495file・1,035,376,761bytes（約1.04GB）を回収し、59JSON・1,171,761bytes（約1.17MB）を保持した。保持58fileの削除前後SHA差分0、追加1fileは`cleanup.json`。共有.NET／NuGetと他taskは保持する。密集64Hz、一般Joint位置連成、同一World／ECS数値所有・dirty照合とhost長期Playを完成扱いしない。

## 工程15：速度検証・Tick配列・位置収束の順次試行

2026-10-09。ユーザー依頼「その順番に試してください」。初期baseline `3e6ba740f1822f0af027734c6c124c0ecf5e725b`。[事前契約と位置modeの固定受入](../spec/physics-iteration-cost-v1.md)。1：phase内で不変の速度検証、2：同Tickの未再利用配列、3：Joint／CCDなしBoxの明示位置収束modeの順で、前段の凍結・確認・採用判断後に次へ進める。graph coloringは今回の範囲外。

### 15.1 初回：速度列の成功検証再利用

原本 `artifacts/physics-large-world/stage15-velocity-validation/`。通常Geometry Boxで完全validatorに成功した同workerの不変pose／定義を再利用し、各Impulseの速度→角運動量boundsと角速度要求時の旧検証を維持した。CoreCLRの旧105／新117確認、保存・event29権威項目と3cellの完全状態が一致。raw／Jointは旧経路、再利用診断は時間外で確認した。

通常JIT・自然GC、warm32／測定32、Stepだけの一組。時間内のgetter／Save／JSON／replayは無し。平均／p95／最大ms、全thread割当とGen2を含め、悪化も保持する。

|Scene・実行|平均旧→新ms|p95旧→新ms|最大旧→新ms|割当旧→新MB/Tick|15.625ms超旧→新|
|---|---:|---:|---:|---:|---:|
|dense64 serial|61.7741→45.2036|91.4817→67.3106|99.3183→77.5544|10.14935→10.14980|32→32|
|dense64 Jobs4|45.4339→49.1252|48.3416→92.5449|49.5384→93.8559|10.48497→10.48660|32→32|
|moving64 Jobs4|17.0460→17.2241|23.9883→21.8751|25.9637→27.2536|13.18241→13.18215|14→20|

Gen2は55→54／21→25／23→24。Jobs4が悪化したため、全経路版を採用しない。改善が出たcoordinator serial／Jobs1へ限定するv2に変更し、Jobs2以上／私有Islandでは旧validatorを使い、新proof配列も割当しない。v2は短い全経路の完全一致とserialだけの費用を確認する。初回候補を同じ条件で再測定して有利なrunを探さない。Nativeは初回候補では未実行。

### 15.1 v2：coordinator逐次限定

新原本 `artifacts/physics-large-world/stage15-velocity-validation-v2/`。CoreBuildは警告0／error0、旧117／新121確認・29権威項目一致。全Jobs2／4の再利用counter0、通常Geometry／回転BoxのJobs1で採用、raw／Jointは0を確認した。

serialだけwarm32／測定32の一組で平均47.8877→41.4295ms、p95 64.8136→54.0076ms、最大66.0508→68.7511ms。全thread割当10.14966→10.43054MB/Tickは増加し、原因を特定済みとしない。Gen2 54→54、全32Tickが15.625ms超。v1とv2の異なるrunの改善率を合算しない。Coreの約13.5%改善を受け、同freezeのportable x64 NativeAOTを確認する。

NativeAOTも旧117／新121確認・同じ29権威項目がCoreCLRと一致。portable x64のserial一組は平均88.7762→78.1441ms、p95 93.2277→80.9395ms、最大94.5538→84.2583ms。割当10.36222→10.36247MB/Tick、Gen2 54→54、32／32Tickが予算超。NativeもCoreより遅く、ISA指定や強制GCで数字を変えていない。

採用はv2のcoordinator逐次限定。旧／新とruntimeの保存・eventは完全一致する。Core最大／割当の悪化と初回Jobs悪化を残し、GC削減とは呼ばない。Native／Coreとも両Build警告0・error0。Worldを呼ぶhost／描画の実時間性能、Joint／CCD一般経路、密集64Hzは未達／未確認のまま。

最終auditの4source／product台帳、4rawrun、旧新Core／AOTの29権威項目とserial完全replay、currentcheckoutは差分0。初回v1原本も変更0。全process終了後、今回の私有source／build／CLI／productと不要stdout 1,516file・357,228,079bytesを削除した。JSONと初回候補・診断の小patchだけ保持し、共有工具／NuGet／別工程の証拠は維持する。次段baselineはこの採用commitを使う。

### 15.2：同Tickの配列容量

baselineは15.1採用 `818e563bb78f8b943a4d6697a5e593473f0be8a8`。原本 `artifacts/physics-large-world/stage15-tick-buffers/`。coordinatorのnormal／tangent／targetをcontactCount別に保持し毎substep全clear、phase私有のendpoint／writableをexact-lengthで全上書き、既存VelocityIterationMemoをBody／contact寸法別に保持しBeginで全保存値を再設定する。各poolは最大16寸法、超過は局所new。4substep内の全Jobs join後だけ再使用し、Tickを跨がない。既存metrics／Columns／BodyMath／position witnessを重複実装せず、権威を持つsolved contact配列は再利用対象に含めない。

4productionfileのみ変更。旧checked／比較順、private Island、失敗時の旧権威保持とscratchの外部非流出をread-onlyレビュー済み。確認・費用比較はCore先、結果後にNative実行／採用を判断する。

Core旧／新Buildは警告0／error0、121／121確認・29権威項目と全3cellの完全Save／event一致。通常JIT・自然GC、warm32／測定32の一組を保持する。

|Scene・実行|平均旧→新ms|p95旧→新ms|割当旧→新MB/Tick|15.625ms超旧→新|
|---|---:|---:|---:|---:|
|dense64 serial|42.1260→39.4066|57.0695→53.2965|10.43071→10.13122|32→32|
|dense64 Jobs4|46.7777→46.1366|49.3661→52.8612|10.76591→10.46601|32→32|
|moving64 Jobs4|15.6285→15.5185|20.4890→24.3547|13.46208→13.16177|5→4|

全3cellで約299～300KB/Tick削減、serial平均約6.46%改善。Jobs／moving平均の改善は小さく、p95は悪化した。movingの平均が予算を僅かに下回っても、4／32Tickが超過し安定64Hzの証拠ではない。採用counter／Narrowphaseの観測は時間外の同Scene replayだけ。Coreのこの混在結果を保持し、同freezeでNativeを一組確認する。

Core最大msはserial60.1518→54.5368、Jobs4 50.5141→56.1869、moving32.9040→28.6546。Gen2は54→54／25→20／24→24。割当／collection回数と個々の遅いTickは同じ指標ではなく、p95悪化の原因を特定済みとは扱わない。

Native旧／新Buildも警告0／error0、121／121確認・29権威項目と全3cellのSave／eventがCoreと一致。Nativeの一組は以下。

|Scene・実行|平均旧→新ms|p95旧→新ms|最大旧→新ms|Gen2旧→新|
|---|---:|---:|---:|---:|
|dense64 serial|79.4880→79.6829|85.5877→87.7543|89.1582→92.7245|54→54|
|dense64 Jobs4|88.9741→87.6540|95.7931→92.7429|109.5214→98.2372|30→29|
|moving64 Jobs4|28.5160→26.5670|45.0143→27.9371|66.1848→29.9270|25→24|

全Native条件でも約299～301KB/Tickの割当を削減。Native serial平均約0.25%悪化とCore Jobs／moving p95悪化を保持し、時間が全条件で改善したとはしない。割当の確実な削減とCore serial／Native Jobs・movingの利益を受け、この4fileを採用する。全NativeTickが15.625msを超え、host／描画の64Hz・60FPSや長時間安定性を認証しない。次は別の明示Box位置収束modeを、事前固定の品質boundから評価する。

最終audit：4source／product台帳、4rawrun、121確認／29権威項目、全3cellの完全replayとcurrentcheckoutは差分0。全process終了後、私有source／build／CLI／productと不要stdout 1,040file・344,038,191bytesを削除し、小さいJSONだけ保持した。前段と合わせ701,266,270bytesを整理。次段はこの採用commitをbaselineにする。

### 15.3：明示Box位置収束modeの試行

baselineは15.2採用 `227333c617f166659f57a3e5e958d75c2ec5dc3b`。原本予定 `artifacts/physics-large-world/stage15-box-convergence/`。旧default／Joint64を保ち、Tick0の `WithConvergedBoxPosition16()` でGeometry Box／Planeだけの独立modeを選ぶ。完全反復とjoin後にfresh全接触が固定3*Scale/8192以下なら終了し、未収束は16上限と旧MaximumResidual検査を維持する。mode識別は80byte outer、保存・再開／Fork／Restore／topology／Sessionの固定契約へ接続する。

事前specの32Tick・各Dynamic COM位置差Scale/512、回転差0.5度、運動エネルギー旧＋max(1%, Dynamic数×10µJ)、fresh接触／支持沈みScale/2048を変更しない。potential差は別に記録する。Core品質boundを通るまでNative／性能計測へ進まない。common旧defaultの完全bit検査と新mode内の決定性を分離し、APIの無いbaselineをmode成功扱いにしない。Sessionは変更fileのcompileとmode flag保存／Restoreの1fixtureだけで、性能窓には含めない。

初回CoreBuildは旧新とも警告0／error0、common121／121確認・29権威項目一致。Modeはbaselineのanisotropic6構築で `SHAPE_DIMENSIONS`。検証fixtureのZ半寸法Scale/(16+i)が公開最小Scale/8を下回っており、新modeを一度も実行していない。誤ったfixtureによる失敗を品質評価成功／品質bound違反と扱わない。有効failed JSONと元source／product台帳を維持し、診断setupだけX=Scale/2、Y=Scale/4、Z=Scale/8+i*Scale/64へ修正する。productionと事前品質boundは変更せず、別freeze `stage15-box-convergence-v2/` で確認する。初回でNative／Costは未実行。

v2のCoreBuildは警告0／error0、common121／121確認・29権威項目一致。旧defaultの3fixture・195保存／event hashが旧新で一致し、候補modeは820確認・208権威項目を通った。dense64／moving64／anisotropic6の各32Tickは固定品質bound内、workers1／2／4と途中Load／Fork、新modeの拒否・後段失敗保持／retry、1Session fixtureの保存／Restoreが一致した。Source／Product／currentcheckoutの差分0を `audit-CoreCLR.json` へ記録した。

ただし、この3fixtureは最初から接触残差が小さく、全96Tickが4反復、旧との位置／回転差0、新pair0だった。大きい初期めり込みと新接触を含む停止判断の証拠が不足するため、凍結候補Core DLL2本だけを使うstandalone `stage15-box-boundary/` を追加した。Dynamic Box A／BはScale/64めり込み、Bの右にはScale/256隙間のStatic Box Cを置く。A-B補正により新B-C接触を作り、初回実反復数が4を超え新BCpairを検出することをfixture成立条件とした。品質閾値は変更せず、Engine再Build・旧820確認・Costは繰り返していない。

境界Coreは295確認・324権威項目passed。初回12反復で新BCpair1、fresh最大残差906,496raw（約0.211mm）、支持沈み0。32Tickの各Body位置／回転差と運動／potential差は0、workers1／2／4の完全Save／eventとmidLoad／Fork suffixが一致した。probe Build警告0／error0、元Engine DLL／凍結Source／probe Sourceの前後SHA差分0。採用前に同freezeのNativeで決定性を確認する。

Coreの短い費用比較は通常JIT・自然GC、warm32／測定32Tickを各配置で一組だけ実行した。窓内にSave／getter／hash／reflectionは入れず、完全replayと反復数は窓外で照合した。

|Scene・Jobs4|平均旧→新ms|p95旧→新ms|最大旧→新ms|割当MB/Tick旧→新|15.625ms超／32Tick|
|---|---:|---:|---:|---:|---:|
|dense64|61.9957→48.6276|92.4523→63.7186|100.9636→66.4015|10.18795→10.46566|32→32|
|moving64|18.6762→16.8809|26.8935→22.7355|29.3900→33.7786|12.88177→13.16071|30→17|

両平均／p95は短縮したが、新modeの割当は約278～279KB/Tick増え、moving最大は悪化した。Gen2はdense55→54／moving24→24。fresh接触検査等を含むmode全体の差で、費用の寄与を個別に分離した測定ではない。新mode反復数4は時間外replayの観測で、深いめり込みの費用を測った窓ではない。工程15.2の別runや過去工程の改善率と合算しない。密集64Hz／host60FPS・長期品質は未認証。Nativeは同v2 Sourceを使い、共通195と新mode208、追加境界のCore／Native一致を採用前に確認する。

### 15.3のNative確認・採用判断

同v2 SourceのNative旧新Buildは警告0／error0。Verify121／121、新mode820確認・96品質Tickを通り、全4製品の共通29・旧default195と候補2製品の新mode208権威項目が完全一致した。両runtimeのSource238／239、Core各20／Native各7Productとcurrentcheckoutは差分0。Nativeは既定portable win-x64、ISAoverride無し、同じanalyzerとoffline工具を使用した。

追加境界は凍結Core Engine DLL2本・同Programからstandalone Nativeをpublishした。初回は既知taskhostのMSB4216／MSB4027で実行前に停止し、failed台帳を保持して同じpublish command・analyzerの承認経路で再試行した。成功publishと実行は各一回。実DynamicCodeSupported=false／Compiled=false、.NET10.0.12 X64を記録した。Coreの295確認・324 authority・32品質Tick・fixture条件を含むreport全bytesまで一致し、SHAはa5ad5e2f9d6dec28b54f27245f4df2fd2dd3e4652d62f20d8d9abeca7697a18a。probe／元DLL／元Core原本／補足sourceの前後SHA差分0。読み取りレビューでも追加caseの主張に明確なblockerは無かった。

Native Costはdense Jobs4だけ、同じwarm32／測定32Tickの旧→新一組を実行した。平均88.8066→89.9522ms、p95 91.4302→97.0537ms、最大91.6328→97.7554msで悪化。割当10.40179→10.39954MB/Tick、Gen2 54→53、両方とも全32Tick予算超。各variantのCore／Native initial／start／final／時間外全eventと同modeの完全replayが一致した。旧新の保存はmodeを識別するため、その間のbit一致を要求する比較ではない。Native moving・Core Cost再実行・閾値探索は追加していない。

固定品質と決定性を通ったため、`WithConvergedBoxPosition16` はCoreCLRで試すための明示選択として残す。通常mode／Joint64を自動変更せず、Nativeでの時間改善を主張しない。短いCore密集平均約21.6%／moving約9.6%改善と、Native全時間指標・Core moving最大／割当の悪化を両方保持する。限定Boxの32Tickと新接触1caseの証拠であり、一般Sceneのenergy／軌道保証、深い密集接触の性能・Joint／CCD／Controller／host60FPS・長期64Hzは未認証。三段階の試行はここで終了し、graph coloring等へ自動着手しない。使い方は[公開契約](../spec/physics-iteration-cost-v1.md#明示box-modeの試用)を参照する。

### 工程15の最終整理

rootは6製品台帳の全Source／Productと最終candidate checkout、境界reportの完全SHAを再照合し差分0。`stage15-box-convergence-v2/completion.json`／`audit.json` と各raw原本へ出所・採用判断を残した。全foreground終了後、初回／v2／追加境界の私有source／build／CLI／productと不要stdoutだけを削除した。各絶対targetをphysics workspace内へ限定し、祖先・全子孫のReparsePoint不在を検査した。

工程15.3では2,547file・587,049,343bytes、三段階合計1,288,315,613bytes（約1.29GB）を削除した。残した約1.36MBの原本49fileとcleanup台帳は、成功／失敗JSON・SHA・短いtiming samples・境界probe Sourceだけ。保持原本のSHA不変を確認し、共有工具／NuGet・他taskは変更していない。詳細は `stage15-box-convergence-v2/cleanup.json`。追加runや全回帰を繰り返さず、この試行を完了する。

## 工程16：速度列の比較・独立Island入力配列

2026-10-09。ユーザーの「有効なものを順に試して」により、[事前契約](../spec/physics-column-memory-v1.md)の二段階を順次試す。初期baselineは40ebf13。最初はcontact-only columnの全Body memo／毎反復Flushを6raw列＋Impulseの完全比較／成功phase末Flushへ置き換える。次は独立Islandの入力配列を同Step workspaceへ再使用する。既存SoA／Jobs／poolや悪化した狭いwaveを新施策として再試行しない。

第1段階のproduction4fileは凍結・読み取りレビュー済み。row式・checked検査・warm・元の全World Joint無しmemo条件を維持し、mixed／Jointは従来の書戻し。取消し変更を許す始点／終点の完全比較を同source helperで確認する。Build／確認・測定の結果が出るまで効果を改善済みとしない。必要な旧新Save／event・worker／再開・失敗保持だけの新caseを準備し、成功済み旧suiteやGPU／Console／全SDKは反復しない。

### 16.1：列の完全比較と成功末scatter

CoreCLRの旧162／新163source・各11productを凍結し、最小Core／Physics closureを警告・error0でBuildした。同じ新診断をoverlayした旧132／新159確認、共通92項目の完全Save／event／contact権威hashが一致した。6fixture・worker1／2／4、摩擦／回転／共有Static／Plane／参照外Body／raw／Joint fallback／明示Box位置mode、midLoad／Forkを短く確認。追加27確認は実際のmemo sourceをlinkし、6成分・normal／tangent差分、反復内の相殺、寸法拒否・phase全上書きを調べた。接触の成立後にdrift boundへ到達する失敗、Sphereの実row impulse bound失敗とWorld保持／drain／修正retryも確認した。

通常JIT・自然GC、warm32／測定32、各条件の旧→新一組でTick全体を比較した。Save／hash／全event replayと統計は窓外。各variantの完全replayと、旧新の保存・event・contact authorityが一致した。

|CoreCLR条件|平均ms/Tick（旧→新）|p95 ms（旧→新）|最大ms（旧→新）|割当差B/Tick|
|---|---:|---:|---:|---:|
|dense64 serial|41.627→40.769|55.689→53.731|56.754→64.511|-8,342|
|dense64 Jobs4|46.679→45.232|48.036→47.599|50.278→52.619|-8,149|
|dense64-moving Jobs4|58.574→55.131|61.499→58.164|62.091→58.564|-30,886|

平均は約2.1／3.1／5.9%短縮したが、denseの2条件は最大が悪化した。全条件の全32Tickが15.625msを超え、密集64Hzの達成とはしない。原本は `artifacts/physics-large-world/stage16-column-memory/core-audit.json` と参照先JSON。candidateの現checkout163sourceとのSHA一致も確認済み。同freezeのNativeAOTを比較して採用判断し、その後に第2段階へ進む。Coreの再測定・成功済み旧suite・host／描画確認は追加しない。

同freeze・既定portable x64 NativeAOTも警告・error0でBuildし、旧132／新159確認・共通92authorityがCoreを含む4product間で完全一致した。Native Costも三条件各一組だけ、完全replay／全eventと各variantのCore／Native endpointが一致した。

|NativeAOT条件|平均ms/Tick（旧→新）|p95 ms（旧→新）|最大ms（旧→新）|割当差B/Tick|
|---|---:|---:|---:|---:|
|dense64 serial|78.022→81.854|81.649→102.904|90.439→117.305|-9,500|
|dense64 Jobs4|89.717→99.462|92.011→121.069|92.098→155.679|-8,717|
|dense64-moving Jobs4|122.688→115.714|158.300→154.374|166.265→165.613|-31,955|

Native dense平均は約4.9／10.9%悪化し、movingは約5.7%改善した。全32Tick予算超は維持。小さい割当減とCore短窓改善だけでは両runtimeの通常経路を置き換える根拠が足りないため、**16.1の標準採用を見送る**。測定反復・閾値探索・runtimeによる暗黙Solver選択は追加しない。試作の3file差分と新memo sourceを小さい `prototype/` に保存し、SHA照合・私有cache整理後にproductionを40ebf13へ戻す。`final-audit.json` はrollback前に凍結source／productと候補checkoutを照合した記録であり、戻したproductionの実行結果とは区別する。診断入口とraw原本を残し、その判断commitを16.2のbaselineにする。

rootの4台帳source／product・候補checkout再照合は差分0。foreground終了後、絶対target・祖先・全子孫のReparsePoint不在を検査し、私有source／build／CLI／product・不要stdoutの1,041file・349,263,145bytesを削除した。共有工具／NuGet／他taskは変更していない。`rollback.json` で3production fileのGit blob／byte一致と新helper不在を確認した。保持原本24file・506,797bytesとcleanup台帳には、成功JSON・SHA・timing samples・小さい試作patch／memo Sourceだけを残す。参照SHAはcleanup後も一致。未採用を改善済みとして合算せず、第2段階へ進む。

### 16.2：独立Island入力配列

16.1判断commit `bdc076f279709d2dc423d2442d82e7b79bc0cbce` をbaselineとして開始。速度JobsだけのBodies／WorldIndices／Contacts／Target／JointState／Normal／Tangentを、Island slot私有のexact（closure Body数／contact数／Joint数）bundleへ置く。最大16寸法、毎phaseで現在のcanonical closureと全入力を上書きし、別Island／次Tickへ共有しない。新pool Body参照はsetup失敗時、または全drain／merge後に解除する。位置layoutとJobGraph／outputsは従来生成を維持する。

実helperを同sourceリンクした寸法／alias／上限／参照解除確認と、複数Islandのworker／共有Static／Plane／Joint／寸法変化／再開／失敗保持を短く調べる。eventの非zero impulse row／endpoint数を実Solver配列の寸法と読み替えない。性能は独立Island Jobs4の一組だけで判断し、単一dense島の改善として合算しない。Build／確認／比較前のため現時点の効果は未測定。

読み取りレビューでproduction3fileと診断2fileを凍結。実Joint入力のcurrent値copyを検査するため、上側Bodyへ合法なVX=S/64を与え、firstTick後の公開JointStatesのImpulse非zeroを要求した。ゼロのJointStateだけを比べるfixtureではcopy漏れを調べられないため、Build前にこの最小修正だけを加えた。

CoreCLRの旧162／新163source・各11productは警告・error0でBuild。旧134／新167確認、共通81完全Save／event／contact authorityが一致した。追加33確認はactual bundle／pool sourceのexact寸法／同tuple再使用／別tuple・別owner非alias／16寸法上限／Body参照clear。手動sentinel refillの配列確認を実coordinator入力copyの証拠とは区別し、実Worldの全authorityを主証拠とする。

5fixtureの3Tick、worker1／2／4、midLoad／Fork、raw、contact row失敗／後段bound失敗と保持・drain／修正retryが成功。共有Static／Plane／Jointの実独立Jobs、firstTick非zero JointStateも旧新で確認した。many-islandsのJobs4 firstTickはVelocityIslandJobs256／range16（4substep計）・最大writable columns64。changingの非zero impulse event row数32／12／0／0はevent観測であり、実Solver array Lengthの観測ではない。続いて同freezeのmany-islands Jobs4だけを一組比較する。

Core Costは128Body（Dynamic64＋Static64）・共通Plane・64独立Islandの静止接触、Jobs4だけ、通常JIT／自然GCのwarm32／測定32で旧→新を一組実行。平均9.600825→8.734853ms（約9.0%短縮）、p95 13.2326→11.0683ms、最大13.5810→11.6515ms、割当3,947,393→3,606,537B/Tick（340,856B削減）。両方0／32が15.625ms超で、この条件は旧版から短窓予算内だった。各variantの時間外全Save／event replay・統計と旧新authorityが一致し、全replay Tickで独立Jobs採用を確認した。原本 `stage16-island-memory/core-audit.json` の9参照先とcandidate現checkout163source SHAも保持。単一dense島／動く一般Scene／host・長期64Hzの達成とはしない。同freezeのNative比較後に採用判断する。

同freezeの既定portable x64 NativeAOTも警告・error0でBuildし、旧134／新167確認・81完全authorityが4product間で一致した。actual pool33確認、実Joint非zero、worker／全保存・再開・失敗保持の結果を含む。Nativeもmany-islands Jobs4の旧→新一組だけを測定し、Coreを追加実行していない。各variantのCore／Native initial／start／final Saveと時間外全eventが一致した。

|64独立Island Jobs4|平均ms/Tick（旧→新）|p95 ms（旧→新）|最大ms（旧→新）|割当B/Tick（旧→新）|測定32TickのGen0回収（旧→新）|
|---|---:|---:|---:|---:|---:|
|CoreCLR|9.601→8.735|13.233→11.068|13.581→11.652|3,947,393→3,606,537|10→9|
|NativeAOT|5.972→6.411|7.454→8.696|8.163→10.119|4,163,931→3,704,419|11→10|

Native平均は約0.438416ms／7.34%悪化し、p95／最大も悪化した。一方、割当はCore約341KB／Native約460KB/Tick減り、Gen0は各1回減少、Gen1／2は全窓0。**16.2は割当削減とCoreの短窓時間改善として採用する**。Nativeの速度改善や一般GC／長期FPS改善を主張しない。4窓全て予算超0／32はこの静止・独立Sceneだけの結果であり、単一dense／一般移動／大量active／host64Hzの受入ではない。両runtimeの一組結果と全timing samplesを `stage16-island-memory/final-audit.json` と19原本参照へ保持する。再測定・有利な窓の選び直し・runtimeごとの暗黙Solver選択・新しいgraph coloringは追加せず、二段階の試行をここで終了する。

### 工程16の最終整理

16.2のroot auditでも4台帳の全source／product・現candidate163sourceのbyte／SHAに差分0。全foreground終了後、全絶対targetと祖先・子孫のReparsePoint不在を確認して私有source／build／CLI／product・不要stdoutの1,041file・349,514,473bytesを削除した。補助の私有整理scriptも、両段階の終了後に絶対path・祖先を検査して削除した。`stage16-island-memory/completion.json`／`cleanup.json` に採用・悪化・保存範囲を記録。

二段階合計2,082file・698,777,618bytes（約699MB）のcacheを削除し、原結果45file・866,235bytesと2cleanup台帳を保持した。全保持原本のSHAは不変。共有工具／NuGet・他taskは変更していない。16.1見送りを性能改善へ合算せず、16.2の割当削減・Core短窓改善とNative悪化を並べて記録する。工程15までの限定採用・試用は維持し、密集64Hzとhost60FPSは残る。

## 工程17：位置Body計算・摩擦除算・反復配分

2026-10-09。ユーザー依頼により三段階を順次実行する。[事前契約](../spec/physics-solver-kernels-v1.md)で完全一致と別Solverの固定品質boundを分けた。最初は位置補正の行列・慣性数値だけをBody別に再利用し、Originals／fullSameや拘束順を維持する。各段階の試行終了後に採否・悪化・原本SHAと容量整理を追記する。

### 17.1：位置Body数値の試行

Originals／fullSame・validation・group順は維持し、通常owner位置iterationだけBody別original／current行列とinverse tensorの成功値を再利用する。容量だけ同Tickへ持ち、各iteration出口で全key／参照を消す。Joint／CCD profile（dormant flagを含む）／Sleep／Mesh／kinematic／特殊Controller／Legacy／private layout／実waveは旧経路。

初回は新診断のnullable-flow CS8602でCompile失敗し、明示Current ?? throw guardへ修正した。v2は旧版でもJobs1がprivate Islandを使う点を誤ってownerと仮定した診断を拒否。gravity／V／L=0の通常Stepで実補正を確認し、Jobs1／2／4は全てprivate Islandと照合するv3へ修正した。計算実装をこの二修正で変えず、失敗原本・SHAを保持、v1／v2のcache合計27,118,333bytesを削除した。性能・candidate品質の失敗として数えない。

v3 CoreCLRは旧152／新210確認・共通101完全Save／event／contact権威項目が一致。回転・共有Geometry・異質量・実補正、workers1／2／4、途中Load／Fork、位置scope後のbound失敗保持とretry、actual helperのexact key／original-current交互／三丸め／失敗非採用／scope破棄を確認した。Core／Physics＋共通新診断だけをBuildし、警告／error0。

|CoreCLR Jobs4・warm32／測定32|旧平均ms|試作平均ms|旧p95→試作ms|旧最大→試作ms|割当B/Tick 旧→試作|
|---|---:|---:|---|---|---|
|dense64|50.2171|49.4867|66.7230→66.6630|69.4937→69.6614|10,187,780.5→10,500,596|
|dense64-moving|58.9953|57.1403|61.1470→59.1198|76.6973→59.3904|9,518,039.75→9,711,054|

両cell全32Tickが15.625ms超。時間差は小さく、割当が約313／193KB/Tick増えた。dense最大は悪化。通常JIT／自然GCの一組の結果であり、改善率を前工程や別runへ合算しない。このfreezeの既定portable NativeAOTを一組比較して採否を決める。

|NativeAOT Jobs4・同freeze・warm32／測定32|旧平均ms|試作平均ms|旧p95→試作ms|旧最大→試作ms|割当B/Tick 旧→試作|
|---|---:|---:|---|---|---|
|dense64|89.3633|88.6747|93.2496→91.9003|93.5773→92.4146|10,402,506.75→10,431,562.75|
|dense64-moving|103.3967|101.4500|105.1661→105.8092|125.5660→107.4766|9,654,607→9,684,814.25|

Nativeも旧152／新210・共通101権威項目がCoreと一致、Build警告／error0。ISA指定無しのportable x64。初回Native Costは確認済みrun名を誤指定してguard停止し、測定実行0。正しいNative Verify名からnative-costを1組だけ実行した。成功窓を繰り返していない。

採否は**通常採用見送り**。Core平均約1.5／3.1%、Native約0.8／1.9%の小差に対し、両runtimeの割当増と一部指標の悪化があり、新cacheの費用・複雑さを正当化する明確な利点としない。数値品質の失敗ではない。prototype patch＋helperを保存し、production3fileをbb54067へbyte完全一致で戻し、新helperを削除した。復元後の全suiteを再実行せずGit archiveとSHAで照合した。

v3の4product source／product／report SHAとcandidate current sourceを監査後、私有source／build／CLI／productとログ1,045file・351,425,630bytesを削除した。v1／v2を含む17.1合計378,543,963bytes（約379MB）を削除。小さい成功／失敗原本・SHA・timingと試作を保持し、cleanup台帳に全保持原本を列挙した。final-auditはrollback前、rollback.jsonが現在productionの根拠。次はこの判断commitをbaselineに摩擦の準備済み整数除算を試す。

### 17.2：摩擦の準備済み整数除算

17.1判断commit 2b83d8795fda4084fc60ac8da852ed9bb2628fbe をbaselineとする。まずpure helperだけを試す。摩擦の成功分子はchecked(... * Scale)で低32bitが0となるため、分母も共通因子を持つ場合は縮約後のreciprocalを1本だけ準備する。任意の非縮約分子は旧native全除算へ戻し、pow2・RNE・符号・checked境界を維持する。

入力は公開式で計算した初期poseのBox接触代表値であり、実Solver各phaseの分布を収集したものではない。準備込み・各反復2除算×2／12反復の固定kernel比較を行い、利点がなければWorldに接続しない。actual pure helper source-linkと独立BigInteger oracleを使い、計測中へJSON／oracleを入れない。

CoreCLRはsigned／tie／pow2／共通32因子／fallback／Min／overflow／無効denominatorの7,985caseが独立BigInteger oracleと一致。試作の四limb high積49caseも一致した。初期接触のdistinct corpusは14tuple、全28分子がfull non-pow2で、pow2／縮約／fallbackはこの性能入力へ含まれない（品質caseでは確認）。実phase分布とは区別する。

|CoreCLR kernel・各sample1024回・14tuple|旧平均ms|試作平均ms|旧p95→試作ms|旧最大→試作ms|
|---|---:|---:|---|---|
|2反復・57,344除算/sample|1.03117|1.05167|1.5905→1.4125|1.8458→1.4138|
|12反復・344,064除算/sample|5.81773|2.69926|6.9513→3.5538|7.8345→3.7209|

Candidateは毎sample14,336回の準備を時間内に含む。warm32／測定32、両variant総割当40bytes、全input／class／result／件数のauthority一致。12反復は約54%短縮、2反復平均は約2%悪化。このfreezeだけのNativeを1組比較する。まだWorld／通常Stepへ接続しておらず、物理Tickが54%速くなったという結果ではない。

|NativeAOT kernel・同freeze・各sample1024回・14tuple|旧平均ms|試作平均ms|旧p95→試作ms|旧最大→試作ms|
|---|---:|---:|---|---|
|2反復・57,344除算/sample|1.64472|2.28570|1.7911→2.3725|2.0512→2.4912|
|12反復・344,064除算/sample|9.67287|10.63733|11.1959→12.8972|14.2422→13.7917|

Nativeも7,985oracle caseと試作high積49case、全input／class／result authorityがCoreと一致。Build警告／error0。2反復平均約39%、12反復約10%悪化したため、**pure kernel段階で通常採用を見送り**、World接続とwhole-Tick Costを実行しない。数値品質の失敗ではない。Coreだけ有利な結果を通常Stepの改善として採用せず、結果後の配分探索／再測定／runtimeによる暗黙切替を追加していない。

4台帳source／product／reportとcurrent candidate productionを監査し、試作helper sourceを保持後、私有source／build／CLI／productとログ1,047file・354,514,508bytesを削除。小さい原本22file・293,453bytesとcleanup台帳を保持した。新helperをproductionから削除し、既存productionは17.1判断commitとbyte不変。次はこの判断commitから事前固定[4,2,2,2]の明示Solverを試す。

### 17.3：固定配分の明示Velocity Solver

17.2判断commit `5ae98f905e351a1a4f131f5150268b77ebe74831` をbaselineに着手。四substepの時間幅とposition16を維持し、velocity上限だけ固定[4,2,2,2]にするTick0明示modeを試作する。defaultの4×12は維持する。Box Geometry＋Planeのcontact-only、既存position mode／Joint／CCD／Sleep／kinematic／Controller等を拒否し、mode保存・Fork／Restore・topologyと実Session一fixtureを接続する。

dense64／dense64-moving／anisotropic6の各32TickでCOM S/512、符号不変回転0.5度、fresh全接触と8頂点床支持S/2048、Dynamic運動energy旧＋max(1%, N×10µJ)を初回前に固定する。旧default full Save／event authority195を両製品で照合し、modeは先にserial各Tick品質を判定する。最初の品質違反ではvalid failed JSON・試作を保存して停止、Native／Costを実行しない。品質成功の場合だけworker1／2／4・途中Load／Fork・拒否／失敗保持とSessionを完遂する。成功済み旧suiteの再実行や結果後のbound／配分探索はしない。

Coreの最小5projectを旧243／新244source・各20productからBuildし、警告／error0。既定32Tick×3fixtureの195完全Save／event authorityが旧新で一致した。試作は830確認、serial品質96Tick、worker1／2／4の288Tick、208mode authority、途中Load／Fork／Restore、unsupported profile、後段bound失敗保持・retry、実SessionのECS失敗drain／FIFO／RNG／mode保持とretryを通過した。最大COM差0.0000258975m（約0.026mm）、符号不変回転0.00500324度、fresh残差557,290raw／8頂点床支持537,541rawで固定bound内。denseの運動energyは旧値がほぼ0のため絶対N×10µJ側で通過しており、「全energy差1%以内」とはしない。新BodyPair出現は0、一般的新接触の品質は未確認。

|CoreCLR Jobs4・warm32／測定32|旧平均ms|試作平均ms|旧p95→試作ms|旧最大→試作ms|割当B/Tick 旧→試作|15.625ms超（旧→試作）|
|---|---:|---:|---|---|---|---|
|dense64|48.83474|61.48190|63.6428→77.4867|65.3828→89.8091|10,188,671.75→15,065,560.75|32→32／32|
|dense64-moving|18.74360|15.24787|30.9259→16.8590|34.6118→17.0010|12,880,932→12,882,924.25|29→8／32|

whole-Tick一組の結果は、主対象denseで平均約26%、p95／最大も悪化し、割当が4,876,889B/Tick増加した。moving平均は約19%短縮したが8／32Tickが予算超。**17.3は通常採用見送り**。密集の明確な悪化があるため、Native Build／品質／Costを実行しない。結果後の配分変更、品質bound緩和、有利な窓の再測定を行っていない。数値品質失敗や、反復数を減らす全方式が無効という結論ではなく、この固定配分実装のwhole-Tick採否である。位相別費用・悪化原因は今回測定していない。

今回のmovingは工程15と同じVx=S/64・L=0・gravity=0。17.1の二軸velocity＋momentum構成とはinitial／start Save SHAが違うため、前工程の約59ms等からの改善率を合算しない。denseのinitial／startは17.1baselineと一致する。品質判定はTick1～32、Costはwarm32後のTick33～64で、後半32Tickのper-Tick品質は認証していない。短窓の限定品質・決定性と、一般Scene／長期品質・host60FPS／密集64Hzを区別する。

rootと独立reviewで2productの全source／product／report SHAを照合し、prototype patch＋helperを保存後、私有source／build／CLI／productとログ769file・21,441,719bytesを削除。Physics／Session既存15fileを判断commitへGit archive byte完全一致で戻し、新helperを削除した。`final-audit.json`は復元前、`rollback.json`が現在productionの根拠。原本・SHA・96品質row・短いtiming samples・試作だけを保持する。

### 工程17の最終整理

三段階を順番に試し、全て通常採用を見送った。17.1は効果の小ささと割当増、17.2はNative kernel悪化、17.3はCore密集whole-Tickと割当悪化。production Physics／Sessionは工程17開始前の実装を維持し、採用されなかった効果を合算しない。

全foreground終了と絶対target／祖先／子孫のリンク不在、保持原本SHAを検査して今回の私有cache合計754,500,190bytes（約755MB）を削除した。共有工具／NuGet・他taskは対象外。約1.24MBの小さい原本・台帳・試作だけを保持し、成功済み確認／Costや復元後の全suiteを繰り返していない。密集64Hz／host60FPSは残る。
