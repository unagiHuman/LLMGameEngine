# 数千個の物理オブジェクトを扱う実装計画

2026-10-09。最初に1,000 Body、次に4,000 Bodyを、生成・削除・衝突・Sleep・保存再開まで含めて試用できるようにする。既存の決定論的C#物理、ECS、Jobs、固定64Hzを基礎に、大量生成の一括処理、全状態コピーの削減、空間検索を先に進める。上限拡張だけでリアルタイム動作を達成したとは扱わない。

これは追加の実装計画である。現在の実装は[明示Test256](../spec/physics-performance-scale-v31.md)と[保存データ遅延生成](physics-deferred-snapshots-progress.md)まで。長期計画8・9章とW31、W42、W44、W46、W47を具体化し、元の104週計画へ数千Bodyの対応済みという意味を追加しない。

## 試用の目標

数はGameObjectやragdollの数ではなく、Static／Dynamic／kinematicを合わせた物理Body数で数える。15骨のragdoll1体は15 Bodyと14 Jointを使い、Compoundは子形状の数で接触費用が増える。ECS Entity、Collider、実接触点、active Body、最大Islandの件数も別々に観測する。

最初の対象はSphere／Boxと床で、共有形状・材質を使った一般Mutable Scene。まず1024 Bodyの明示profileで1,000個を扱い、疎配置とSleepが多いSceneで4096 Bodyのprofileへ進む。Capsule／Hull／Compound、Joint、CCD、Controllerは容量と費用を個別に拡張し、普通の箱4,000個の結果をそれらの性能保証へ置き換えない。

|試用Scene|構成|確認すること|
|---|---|---|
|疎配置|1,000→4,000個が離れて動く。X座標が同じ配置も用意|全対走査が残っていないこと、候補数、積分と空間更新の費用|
|独立した床接触|離れた箱がそれぞれ床に接触。256→1,000→4,000個|Narrowphase・SolverとIsland準備が件数に応じて増えること、並列処理の効果|
|Sleepが多いScene|総数4,000、Sleepが90%以上。active0／128／256を別caseにする|静止Bodyの数値処理を省けること、周辺の衝突で正しくwakeすること|
|生成と削除|128／512／1,000個を一括生成、削除と再生成を繰り返す|構造変更の費用、slot再利用、古いhandleの拒否、メモリが増え続けないこと|
|密な接触|箱64→256→512の山。ほかのBodyは離して総数4,000にする|最大Island、貫通・揺れ、Solverの主費用。密集を別条件として評価|
|混在|大量の普通のBodyと少数ragdoll／kinematic／高速Body|既存のJoint・wake・CCDと同じTickで動くこと。各機能の拡張後に追加|

通常の試用目標は基準Windows開発機、Release CoreCLR、固定64Hz。物理とECS同期のStep合計p95を12ms以下、p99を15.625ms以下とする案で、描画・host用の余裕を確保する。実装前の短いbaselineでCPU・worker・形状・active数・接触数を記録して測定条件を固定する。生成burstの時間と通常Stepの時間は別に測り、上限を満たさないcaseは対応規模・配置を限定して残す。4,000個すべてが密集して衝突する性能は、疎配置やSleepの目標とは分ける。

生成burstにも完了条件を置く。初期案は、初期配置・停止中編集の1,000個同期batchを100ms以内、試遊中の明示分割を256個／Tick・1,000個の生成完了を4Tick以内とする。試遊中に1,000個を同じTickで生成するmodeは、生成を含むStepの15.625ms予算を満たした場合に昇格させる。分割modeは別の明示APIと固定入力で扱い、同期batchを黙って分割しない。0でこれらの目標と測定機を固定し、長いfreezeや受付だけの高速化で完了扱いにしない。

## 計画作成時点の制約

以下は計画作成時点の整理である。追加工程8までの限定対応・実測と、残る受入条件は[進捗](physics-large-world-progress.md)を参照する。

|領域|確認できる現状|数千個に向けて必要な変更|
|---|---|---|
|容量|World既定64、Test256はBody256／Collider288。ECS Entity256|新しい明示profileとECS容量、内外保存codec・count・handle検査|
|接触とJoint|persistent contact8,192、Joint64。Test256のpair41,328は288 Colliderの全対数|実際の候補・接触・Triggerを基準に独立した予算。全対数で容量を増やさない|
|動的Scene編集|Mutable FIFO64。Queue／StepでSave→Load、commandごとのBody候補、PoseごとのECS.Set|batch生成・削除、私有候補、Pose一括更新、保存の必要時生成|
|ECS所有|Fork／SetがStorageを全copy。Step結果が全Entity／Componentを生成|変更したpageだけをcopyし、通常Stepの結果・描画同期を小さくする|
|衝突候補|既存X軸sweep。X方向に重なる配置では全対に近づく。filter除外集合やTriggerにも全対走査|空間index、候補時filter、Trigger用の候補抽出|
|SleepとJobs|Sleep／Island／独立Solver Jobsは実装済み。静止中の接触生成やIsland準備は残る|active集合とSleep代理、安定したIsland割当。各IslandでWorld全体を初期化しない|
|CCD|有効Bodyが少なくてもShapeの一部経路は全Body対を走査|移動・回転を含む保守的swept候補。離散時点のAABBだけを流用しない|
|制作接続|ControllerはTest256を明示拒否。Game／Lab／SDKに個別profileと表示予算がある|公開容量情報と大量生成API、対応profileごとの接続。物理と描画性能を別に測る|

根拠は[World容量](../src/Engine.Physics/RigidWorldScaleProfile.cs)、[一般ECS](../src/Engine.Simulation/EcsWorld.cs)、[Mutable Session](../src/Engine.Physics.Session/MutableRigidSession.cs)、[衝突候補](../src/Engine.Physics/RigidContactWorld.cs)、[filterとTrigger](../src/Engine.Physics/RigidCollisionFiltering.cs)、[Solver Jobs](../src/Engine.Physics/RigidSolverJobs.cs)。前工程の遅延保存は一般ECSと共有Ragdoll Stepに適用済みだが、一般MutableのSave→Load経路を置き換えたものではない。

## 実装の順序

|順序|作業と成果物|次へ進む条件|
|---:|---|---|
|0|現在の256Body範囲で疎配置・床接触・Sleep・生成削除の小さいbaseline。copy、Mirror、保存、候補数、接触、Island準備、Solverを分けて観測。大規模profileの容量・寿命・保存案を固定|主費用と、数千個では使えない全対／全copy箇所が特定できる|
|1|Mutableの生成・削除とPose同期を一括化。Queue batchの検査、private Fork、一度の候補検査・公開、必要時Saveを接続|旧256以下のFIFO順・event・完全保存一致、途中失敗で全状態保持。batchの途中結果が外へ出ない|
|2|BodyとECSをpage単位で所有し、変更pageだけcopyする候補へ移行。共有Geometry・材質、scratch容量を再利用。全Entity結果生成を必須にしないStep経路を追加|公開Fork／Save／Getの独立性、失敗rollback、worker間の所有が保たれ、Sleep多数のcopy・割当が減る|
|3|動的AABB treeと静的indexを導入。移動分のrefit、候補時のfilter、Trigger抽出、Queryのindex利用を接続|小さいSceneの全探索oracleと候補が一致し、接触・event順と旧raw結果を維持。疎配置／同X配置で全対列挙を避ける|
|4|新しい明示1024／4096 profile、ECS2048／8192枠、batch FIFO、独立した接触・Trigger・保存予算を実装。まず1,000個の作成・Step・削除・Loadを成立させる|数値容量だけでなく所有SessionとECS・保存まで通り、上限超過は公開前に旧状態保持で拒否|
|5|Sleepの静止代理とactive Body集合、Island単位のscratch／仕事量に応じたJob batchを接続。静止支持への接触・wake・分裂合流を維持|4,000総数／限定activeで費用がactive・変更・接触量を中心に増え、worker1／2／4の結果と再開が一致|
|6|最大IslandのSolver費用、Jointの局所準備、限定CCDのswept候補を改善。Capsule／Hull／Compound、少数ragdollとController接続を順に拡張|各Sceneで誤差上限・反復予算・決定性を守る。密な1Islandや既存fallbackを採用されたJob数だけで高速化済みとしない|
|7|Game／Lab／Console／SDKに大量生成Scene、容量Inspect、保存・再開を接続。最終の短い試遊計測と記録・cache削除|対応件数・形状・active率・接触密度・Step時間・保存費用を明示して試用可能|

手を付ける順序はこの表とし、最初の実装単位は1の「Mutableのbatch生成・削除とPose一括同期」。page化の前でも、同じ候補を1体ごとに作り直す費用を除ける。1,000個の主要経路が成立してから4,000個へ広げ、各段階の必要な確認が通れば次へ進む。計画作成時は保存だけだったが、その後のユーザー依頼により順次実装を開始した。[現在地と実測](physics-large-world-progress.md)を参照し、計画の記載を全工程の実行済みという意味にはしない。

2026-10-09の工程6の分割は、6.1の限定raw Sphere CCD候補、6.2の明示Large共有Ragdoll／ECS、6.3の固定terrainに限定した単一Capsule Controllerの容量・保存接続の順とする。6.3の初回はactor以外のDynamic／kinematic、Joint／CCD／Sleep等を追加せず、既存Controllerの旧拒否を保持する明示入口で扱う。一般Dynamic／回転支持／Joint Controller、Shape／Joint／Mesh CCD、Capsule／Hull／Compoundの大規模混在と密な最大Islandは残る項目として記録する。工程5の一般active中心処理と全体copy／graphも残り、限定改善を全工程の受入としない。性能目標の超過だけで後続の制作接続を停止せず、各対応範囲・失敗保持・保存互換性を確認して工程7へ進む。

工程6.3.1で全Static・接触空のposition反復を限定削減した後、6.4は既存PHYSCL37のCapsule／Hull／Compound混在、公開全探索Narrowphase、完全保存・Fork・asset／byte拒否の必要な確認に絞る。既に対応する資産codecを新API未実装として作り直さず、最大資産を全4,096 Bodyへ使う保存予算やRagdollの一般Hull受理を保証しない。

工程7は7.1の独立Large Game／一般ECS、7.2のLab／Console、7.3のSDKと短い試遊の順に分ける。7.1でaccepted専用Mutable Session Fork、明示large1000／large4000 profile、current-onlyの12MiB Game保存、64Tick／操作ごとの既存host履歴rebase、集計＋選択1体のInspectを接続する。旧64Body Game／MUTGAME codecと外側のGame16MiB／checkpoint64MiB／wire66MiB／metadata512KiBは維持する。Body4,000（保護Bodyを含む）＋Plane表示1の4,001instanceは既存描画4,096枠内とし、PlaneはCollider／Entity／表示には数えるがBody枠には数えない。

工程7.3の30秒連続Stepでは、静止・接触なし・Sleepなし1,000と、通常Sleep後の4,000について、Game Stepのp95／p99は提案予算内だった。これは固定dtのStepを休止なしで実行した費用で、64Hzの実時間Playやhost／描画の認証ではない。同期1,000生成の受付＋完了132.8103msは100ms目標に届かず、明示splitは4Tickで完了しても各26～37msで1Tick予算を超えた。全体copy／割当、一般active中心処理、密接触／Jointと一般Controller／CCD、host費用を残す。限定試用入口の接続を、全工程の性能受入・出荷完了と呼ばない。

大量生成の同期batchは次の固定Tickですべて実行する受付として扱い、明示split modeだけ256Body／Tickの予約backlogを保存する。128／512／1,000の受付を黙ってsplitへ置き換えない。Sleep付き一般生成／削除は工程1のjournal残務で費用が残るため、burst向け状態なしrecipeと自然Sleep recipeの条件を分ける。Sleepの作者入力に診断用snapshot patchやprivate反射を使わない。selected／pending inputはUUID＋完全handle＋Colliderを照合し、削除予約と同じ対象へのImpulseを競合拒否する。resetではclockとordinalを巻き戻さず、sceneの世代を変えて旧handleが新Bodyへ通らないようにする。7.2／7.3でも対応規模・active率・密度・physics Stepとhost／描画費用を別に記録する。

## 大量生成と状態の所有

公開APIはbatchの入力と結果handleをまとめて受け渡し、既存単体操作も維持する。生成EntityId・BodyId、入力順、slot/generation、Joint endpoint lifetimeを検査する。callerの配列や可変参照をaccepted storageに保持しない。

batch内の作成・編集・削除は指定FIFO順で解釈する。相殺や並べ替えで「作成後に編集」「削除後の再利用」の意味を変えない。途中のcount超過やhandle競合も、最後の状態が合法という理由で見逃さない。私有command logの各構造境界で、削除前UUID／generation、Trigger Enter／Exit、warm破棄、既存の全dynamic wake／quiet resetを再現する。最終topologyだけからeventを再構成しない。その上で、Body index・ECS page・mappingの全再構築をまとめる。異なる生成意味が必要なら、旧単体FIFO列の最適化とは別の明示modeにする。

物理、ECS、保留入力、構造event、Sleep／warm state、RNGを同時に公開する。1件でも失敗した場合は元の全状態を維持し、全Job完了後に候補を破棄する。最初のbatch最適化は既存FIFO64枠内で行い、千件の受付は新profileのFIFO件数・payload bytes・保存契約を実装した段階で有効にする。空きslotやscratch不足も公開前に検査し、候補を部分commitしない。

page共有は受理済みの読み取り専用pageだけとし、変更前にowner専用pageへcopyする。workerは割り当てられたBody／拘束だけを書き、完了前にaccepted Worldへ書かない。bufferのpool返却はJob完了後、公開結果やForkが参照しなくなってから行う。世代の異なるBodyのwarm cache／proxy／Jointを引き継がない。

Stepの小さい結果にはTick、event、変更Body／Entity、統計を含め、全状態取得は明示Get／Query／Inspect／Saveへ分ける。既存の完全結果APIを暗黙に縮めない。変更pageの意味検査に加えて、pageをまたぐJoint endpoint、Binding、Trigger、Sleep membership、warm cacheと全体count・保存長の整合を公開前に確定する。未変更pageの検査receiptはexact owner・topology・profile・generationへ紐づけ、全体不変条件の省略に使わない。外部Loadでは従来どおり全canonical状態を検査する。全Bodyがactiveなら全pageが更新されるため、そのcaseのcopy・結果生成量も別に測る。保存遅延だけでは消えないPose mirrorと全Entity cloneの費用も対象にする。

## 空間検索と決定性

物理用の動的tree、Static用のindex、sleeping proxyを使い、全Colliderの禁止pair集合を事前に作らず、近傍候補に対してlayer／mask／明示disabled pair／Joint連結を照合する。候補はBodyId・ChildId・FeatureIdの規則で重複除去と整列を行い、NarrowphaseとSolverへ従来の順で渡す。treeの形やJob完了順を物理結果へ使わない。indexは派生状態として、Load時に受理Bodyから再構築できる。

Physical候補とTrigger候補は同じindexを利用しても選択規則を分ける。通常物理で不要なStatic同士のpairを省くことが、必要なTriggerのStatic pairを落とす理由になってはならない。Plane、Mesh、Compound childとlayer変更・生成削除も候補更新へ反映する。

Sleepでは積分・拘束計算を省いてもproxyを残し、active Body、外力、kinematic移動、Joint／terrain編集によるwakeを検出する。Camera距離や実時間から物理Sleepを決めない。画面外でも衝突・Query・wakeの対象になる。安定したIsland ID／行順と、静的共有支持Bodyへの読み取りを維持する。

CCDは指定continuous Bodyの残り時間区間と回転を含む保守的boundsで候補を抽出する。Query・CCDの高速化で候補を落とさず、同率TOIのID／child／feature順と既存の範囲・batch上限を維持する。全BodyへCCDを暗黙に有効化しない。

## 容量と密な接触

初期の容量案はBody1024／4096、ECS2048／8192で、BodyにはStaticとkinematicも含む。Plane16／Mesh16、資産のHull頂点・Compound子・Triangle数は最初は既存上限を維持する。床、terrain、一般EntityもECS枠へ数える。

4,000 Bodyの全unordered pairは7,998,000件になるため、全対数に合わせた禁止pair表やscratchを常時確保しない。大規模profileでは初期案としてcandidate262,144、persistent contact65,536、Trigger65,536を別予算にし、候補bufferを必要分だけ成長させる。Jointは世界全体と1Islandの行数を分け、既存Coupled64を巨大なdense行列へ拡張しない。CCD、pending batch、material/filter、event、codec byte長、scratch・worker複製・Forkを含むpeak memoryもprofileに含める。具体のbyte上限は0の容量見積りで固定する。

予算は密集に対する安全な境界であり、性能保証ではない。超過した場合は対象件数と必要量を診断し、そのTick／batchを公開せず旧状態を保持する。接触を黙って捨てたり、実時間に応じて反復数・TickHzを変えたりしない。分割生成を選ぶ場合はゲーム側の明示入力として記録する。

新profileのSaveにはprofileと全容量・codec契約を明示し、旧64／Test256のbytes・上限を維持する。保存対象はSettingsとSolver mode、全Bodyとowned Geometry／Mesh、Material、layer／mask／disabled pair、拘束とwarm cache、Sleep、Trigger、CCD／kinematic IDと保留target、ECS世代・RNG・FIFO、bindingとJoint寿命。空間indexやJob scratchを権威ある状態にしない。表現や数値順を変えるSolverが必要になれば明示した新modeとして扱い、旧結果の完全一致最適化と区別する。

既存のTest256 World8MiB、ECS4MiB、Mutable Session16MiB、Game16MiB、checkpoint64MiB、wire66MiB、reply metadata512KiBは別境界である。大規模Saveの子payload、Game履歴・Fork、完全checkpointの重複を含むpeakを0で見積もり、内側の保存が通っても外側のGame／Consoleが拒否する構成を避ける。旧予算は緩めず、新profileで必要な専用予算・保存codec・host契約を同時に定義する。大きなmetadataを許すだけで全Entity出力を継続する方式は採らない。

## 必要な確認と容量管理

各変更では小さいfixtureで全探索・旧raw結果、容量境界、失敗rollback、handle再利用を確認する。page共有・Job分担を変えた時だけworker1／2／4を比較する。大規模では固定seedで生成・削除・Sleep／wakeを含む128Tickを行い、途中Saveからの再開、終端の完全状態とeventを照合する。Body poseだけの比較で保存・決定性を合格扱いしない。

性能は実装段階では同一入力の短い比較を1回行い、昇格時にwarm後30秒の自然GC・通常JITでp50／p95／p99／最大、15.625ms超過、割当、peak memoryを確認する。生成burst、通常Step、明示Save、Loadは分ける。保存を計測外へ移した値でGame全応答の改善を主張しない。失敗は短い再現入力と理由を残し、好都合な結果まで繰り返さない。

Labは範囲・個数・seed・生成batch・削除・外乱・Sleep／wake・保存再開を操作でき、Inspectは選択Entityと集計を標準にする。全4,000 Entityの詳細JSONや全Tick保存を毎frame生成しない。表示更新は変更Bodyを使い、表示用instancing・描画上限は描画側の契約に従って別に確認する。

通常ログは集計と失敗だけ、詳細traceは対象と直近区間へ限定する。大きいtrace・画像・全履歴を自動保存せず、今回必要な小さいJSON、再現seed／入力、必要なcheckpointだけを残す。完了後にtask専用Build・mirror・cacheを削除し、共有工具・受理原本を維持する。

追加工程8では[受理copy・接触scratch・host再利用](../spec/physics-large-cost-reuse-v1.md)を実装し、1,000同期生成105.425ms、4,000全Sleep p95 3.506ms、実CPU Console Step＋HUD16取得p95 50.996msまで進んだ。密集1島64Boxは割当約25%減だが平均68.879msで時間改善なし。100ms生成・split後半、cold保存、密集の計算とhost全体64Hzを次の対象とし、詳しい同条件比較・中間悪化は進捗へ残す。
