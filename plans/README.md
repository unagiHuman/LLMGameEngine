# 計画書の索引

2026-09-30に、ユーザー指定のDownloads内の計画書を内容変更なしでこのプロジェクトへコピーした。
以後、このプロジェクトで計画を参照する際は以下のファイルを入口とする。Downloads側との自動同期は行わない。

|資料|役割|
|---|---|
|[米の持続接触・warm基盤](physics-rice-persistent-progress.md)|明示v4のanchor・Soft Step／relaxation・W04保存、非接触の分離証明と鍋相対速度guard。1,000粒6秒／あおり二回・品質／保存一致を確認、平均102〜116msで64Hz未達。次は局所CCD・Tick準備・非競合Jobs、cached既定維持|
|[米の接触反復・再計算削減](physics-rice-contact-progress.md)|明示v3の局所区間rollback・接触2点block・遅延準備・距離kernel再利用。1,000粒384Tickの一致・品質確認、平均123〜145msで64Hz未達。旧Legacyを保持しLab／Probeへ選択を追加|
|[米と中華鍋の試作](physics-rice-progress.md)|v2のQ16同一Capsuleと動く球面cap、256／512／1,000粒の各384Tickを最大侵入0.25mm以内で受理。1,000粒平均約380〜392msで64Hz未達。限定Save一致・実GPU録画・操作Lab、初回試作の履歴|
|[群衆の脚・足接触停止修正](physics-crowd-recovery-progress.md)|元の16ラグドール＋128 Boxを維持し、移動後の新接触での拒否をv5のbounded recoveryで修正。両runtime512 Tick／8秒・worker1/4・Load448一致、旧v4拒否とdense32一致・失敗保持を確認。18 Tickだけ再計算、最大4×8。実GIF・更新product-v2、再計算ピークとhost64Hzは残る|
|[群衆物理の実表示](physics-crowd-lab-progress.md)|16ラグドール＋128 Box／368 Body・224 Jointの1080p可視Labと実GIF。新Solver1×8は倒れ込み1秒で大腿／足の接触残差により停止。上限は維持し失敗をHUD表示、表示・操作入口と再現条件を保存。速度fixtureの成功を一般倒れ込みへ拡張しない|
|[処理量と所有の再構成](physics-work-reduction-plan.md)／[fresh最終検査](../spec/physics-fresh-quality-v1.md)／[粗いworker試行](../spec/physics-coarse-jobs-v1.md)／[結果](physics-large-world-progress.md)|最新19.3第一試行済み。1×8・Feature寿命分離・fresh Box scratchを採用。19.2b dense平均Core12.070／Native17.398ms・約0.725MB/Tick、177source両runtime一致。粗いworkerは密集利益不足で見送り、177sourceへ復元。private cache約674MB削除。一般SIMD batch／制作ECS・密集64Hzは残る。下段の最新・次は履歴|
|[処理量を減らす構造改善](physics-work-reduction-plan.md)／[予算比較](../spec/physics-batched-work-budget-v1.md)／[結果](physics-large-world-progress.md)|最新19.1。固定品質から1substep×8反復を受理、174同source両runtimeの全verify bytes一致。dense平均38.235→12.474／55.462→18.217ms、公開既定4×8維持。Core最大19.170ms／Native平均超過で安定64Hz未達。次はFeatureと拘束配置の寿命分離、Box face seed、粗いworker。以下の最新・次は履歴|
|[Box SAT軸のFace clip再利用試作](../spec/physics-box-face-axes-v1.md)／[結果](physics-large-world-progress.md)|最新18.4eは通常採用見送り。174同source両runtimeで18pair＋Plane全field、37Tick全Save／全統計・worker8・Load／Fork16・失敗retry一致。dense平均Core34.205→36.120／Native55.121→54.675ms、両p95悪化・割当同量。173sourceへ復元、小試作／原本保持・cache削除。次候補は衝突RoundRatioの商剰余一回化、密集64Hz未達。以下の最新・次は履歴|
|[接触と面warmの昇順照合試作](../spec/physics-warm-merge-v1.md)／[結果](physics-large-world-progress.md)|最新18.4dは通常採用見送り。176同source両runtimeで3構成全Save／全統計122比較・worker8／Load・Fork24と失敗retry一致、速度は不安定でCore dense38.056→65.650ms悪化・Native55.826→54.903ms。受理済み173sourceへbyte復元、小試作と悪化原本保持／cache削除。次はBox SAT軸をFace clipへ再利用、密集64Hz未達。以下の最新・次は履歴|
|[接触面の対角応答再利用](../spec/physics-surface-metric-reuse-v1.md)／[結果](physics-large-world-progress.md)／[基盤計画](physics-batched-foundation-plan.md)|最新18.4c。MakeRow kを直後の面XX/YYへ再利用、173同source両runtimeで全Save・全統計61Tick／worker8／Load・Fork24／fallback・失敗retry一致。dense短窓平均36.613→34.358／57.269→56.368ms、Core別profileとrag微悪化保持、密集64Hz未達。次は接触→面warmの昇順merge、cold Spec／一般bulk／SIMDは後続。下段の最新・次は履歴|
|[拘束準備と単一range Jobs](../spec/physics-preparation-jobs-v1.md)／[結果](physics-large-world-progress.md)／[基盤計画](physics-batched-foundation-plan.md)|最新18.4b。conjugate行列のphase共有と幅16以下のrange＋finish融合、172同source両runtimeで完全Save・統計162組／worker8／Load・Fork64と失敗保持・retry一致。dense準備9.292→6.781／17.293→12.842ms、rag320→256／混在160→128Jobs。rag別profile・Native p95悪化保持、密集64Hz未達。次は面対角応答再利用、cold Spec／一般bulk／SIMDが残る。下段の最新・次は履歴|
|[Box型別処理と出力再利用](../spec/physics-box-bulk-workspace-v1.md)／[結果](physics-large-world-progress.md)／[基盤計画](physics-batched-foundation-plan.md)|最新18.4a。prepared Box SAT／clip／Planeと接触buffer再利用、170同source両runtimeの全接触field・89Tick全Save・worker16・Load／Fork56一致。dense短窓平均42.649→35.536／66.499→60.958ms・割当約68%減、rag別profile悪化保持。実験Swept内採用、64Hz未達。拘束準備／Jobs同期、cold Spec／一般bulk／SIMDが残る。下段の最新・次は履歴|
|[面内Bodyアクセス集約](../spec/physics-surface-body-access-v1.md)／[結果](physics-large-world-progress.md)／[基盤計画](physics-batched-foundation-plan.md)|最新18.3d。面内gather／局所Q32／末scatterで旧新全Save一致。168同source両runtimeで153Tick・worker64・Load／Fork112Step。Core主窓dense42.235→37.394ms、Native63.146→63.308msで横ばい、別profileはSolver寄与未確定。Surface実験内の構造改善として保持、既定Point／旧Worldは維持。次はBox bulk／出力再利用、64Hz未達。下段の最新・次は各時点の履歴|
|[BEPUを参考にした物理基盤再構成](physics-batched-foundation-plan.md)／[結果](physics-large-world-progress.md)／[面Solver v4](../spec/physics-batched-surface-friction-v4.md)|最新18.3c。法線保持・面共有2×2摩擦／ねじれ・群単位Jobs、v4完全面warm。165同source Core／Nativeの512serial／960worker比較・Load／Fork・拒否保持・全verify bytes一致。同product両Sweptのdense平均54.102→37.980／83.968→64.653ms、割当約10%減・色36→9。rag4 Native平均微悪化と割当微増、既定Point／旧Worldは維持。64Hz／512／長期energy未認証。cold距離／bulk／active／ECS制作接続が残る。18.3b以前は履歴保持|
|[位置Body計算・摩擦除算・反復配分](physics-large-world-progress.md#工程17位置body計算摩擦除算反復配分)／[契約](../spec/physics-solver-kernels-v1.md)|追加工程17三段階の試行・整理完了、全て通常採用見送り。位置cacheは効果小と割当増、準備除算はNative悪化、固定反復配分はCore品質通過だがdense whole-Tick／割当悪化。production復元・約755MB削除、小さい原本と試作保持。密集64Hz／host60FPSは未達|
|[速度列の比較・独立Island入力配列](physics-large-world-progress.md#工程16速度列の比較独立island入力配列)／[契約](../spec/physics-column-memory-v1.md)|追加工程16の二段階試行完了。16.1はCore改善／Native dense悪化で通常採用見送り。16.2は両runtime134／167確認・81権威項目一致、静止64独立Island Jobs4でCore9.601→8.735ms／Native5.972→6.411msへ悪化、割当約341／460KB/Tick減として採用。小さい原本とSHAを残し私有cache合計約699MB削除。単一dense64Hz・host60FPSの達成とはしない|
|[速度検証・Tick配列・位置収束の順次試行](physics-large-world-progress.md#工程15速度検証tick配列位置収束の順次試行)／[事前契約](../spec/physics-iteration-cost-v1.md)|追加工程15.1～15.3の順次試行完了。Box成功検証はserial／Jobs1限定、同Tick配列再利用で約300KB/Tick減。固定品質・新接触caseと両runtimeの保存／event一致を確認し、位置収束は明示選択だけを残す。Core dense Jobs4平均61.996→48.628ms、Native88.807→89.952msへ悪化。全条件の時間改善・一般品質・密集64Hz・host60FPSを認証しない|
|[一般ECS数値ページ・接触位置フェーズの残務](physics-large-world-progress.md#工程14一般ecs数値ページ接触位置フェーズの残務)／[契約](../spec/physics-ecs-residuals-v1.md)|追加工程14。Int64／Booleanの32slot数値列、公開chunk／bulk、実Sessionの変更Pose一括同期。両runtimeの数値／Session旧26／新42確認・12権威項目一致。位置waveは保存／event順序を維持する明示試行に限定し、通常位置経路は維持。実Session65の短窓2.228→1.429msだが割当増加、位置の自動採用による時間悪化も保持。密集64Hz・一般Joint位置連成・共有buffer／dirty照合は残る|
|[計算用SoA・Narrowphaseバッチ・拘束フェーズ](physics-large-world-progress.md#工程13計算用soanarrowphaseバッチ拘束フェーズ)／[契約](../spec/physics-ecs-structure-v1.md)|追加工程13。両runtimeの旧121／新143確認・77権威項目、Core実Session後段失敗／再開が一致。通常Jobs4のdense平均CoreCLR55.589→46.406ms／AOT92.769→81.014ms、割当微増・Core最大悪化。幅6の並列化悪化を保持し通常幅16／明示試行を分離。一般ECS数値チャンク・位置連成・密集64Hzは残る|
|[Worldの接触・Joint拘束準備](physics-large-world-progress.md#工程12worldの接触joint拘束準備)／[契約](../spec/physics-world-preparation-v1.md)|追加工程12。通常／Legacy各4製品の79確認・47権威項目、全保存／event一致。実Tickのendpoint配列・回転行列再利用。dense平均CoreCLR54.826→52.337ms／AOT92.426→89.260ms、割当は微増、Core短期phase悪化も保持。既定x64 AOTはこの条件で遅く、密集64Hz未達|
|[連続配列・SIMD・Jobs・NativeAOTのAABB実験](physics-large-world-progress.md#工程11連続配列simdjobsnativeaotのaabb実験)／[契約](../spec/physics-aabb-simd-v1.md)|追加工程11。両runtime各27確認・30hash一致。4,096高hitの256bitはCoreCLR5.091→3.628µs／AOT6.493→3.552µs、早期拒否は悪化。packingと小batch Jobsの費用を記録し、World／treeへ自動採用せず。NativeAOTはAVX2専用|
|[密集の整数除算・座標変換・Tick内scratch](physics-large-world-progress.md#工程10密集の整数除算座標変換tick内scratch)／[契約](../spec/physics-dense-scratch-v1.md)|追加工程10。除算854／座標変換312境界と21public・保存／event一致。密集64Boxの短い通常JIT平均61.023→52.864ms、割当11.638→10.128MB/Tick。初回悪化を保持し、密集64Hzは未達|
|[稼働Body・密集Solverの費用削減](physics-large-world-progress.md#工程9稼働bodyと密集solverの準備)／[契約](../spec/physics-active-cost-v1.md)|追加工程9。41focused・完全保存／event一致。4,000 active128/256 raw割当ほぼ半減、平均14.976／12.469ms、Session21.422／21.665ms。密集の通常JIT改善率は未確定、固定JIT89.360→88.358msで限定。全体copy／ECSと一般64Hzは残る|
|[数千個の物理オブジェクトを扱う計画](physics-large-world-plan.md)／[進捗](physics-large-world-progress.md)|順次実行中。[batch](../spec/physics-mutable-batch-v1.md)・[page](../spec/physics-owned-pages-v1.md)・[空間検索／限定CCD](../spec/physics-spatial-index-v1.md)・[明示容量](../spec/physics-large-scale-v37.md)・[Sleep／Island・Plane行](../spec/physics-sleep-island-v1.md)・[Large共有Ragdoll／ECS](../spec/physics-large-ragdoll-v37.md)・[固定terrain Controller](../spec/physics-large-controller-v37.md)・[既存Large形状混在](../spec/physics-large-shapes-v37.md)を確認。旧完全保存・event・Query一致。4,000全Sleep Session平均6.383ms、active128／256は44.275／38.987ms。32CCD疎配置4,000は66.815ms、骨15／Joint14の新pairは71.829ms。全Static空反復の4,000 filtered短窓450.965→435.957msで改善は限定。全Dynamic4,000混在は完全保存1.361MB。工程7.1aのSession Fork54確認／34hash／5拒否・1,000/4,000完全Load一致を追加。工程7.1bの独立[Large Game／一般ECS](../spec/physics-large-game-v1.md)93確認／55hash／6拒否、1,000/4,000保存0.950/3.797MBと再開一致。4,000 Execute単発28.025ms。工程7.2の[可視Lab／Console](../spec/physics-large-development-v1.md)93確認／11hash、実4,001instance、保留再開・Method／Buildと正常回収。工程7.3の独立SDK10・同状態Save再利用、35cache／18source／12入口確認、Sample／SDK再開・Module2／2 unload、通常JIT・自然GC30秒2条件を追加。Game Step p95は静止疎配置1,000で7.073ms、4,000全Sleepで5.552ms。1,000最大37.690ms・同期生成受付＋完了132.810msとsplit各26～37msを残す。限定試用接続までで、一般active中心・全体copy／割当・host／描画と密集64Hzは未達／未認証。追加工程8の[コピー・接触scratch・host再利用](../spec/physics-large-cost-reuse-v1.md)：通常JIT30秒で1,000／4,000全Sleep割当約50%／67%減、同期生成105.425ms、CPU Console p95 50.996ms。密集1島は割当25%減だが平均68.879msで時間改善なし、cold保存・一般activeとhost全体64Hzは残る|
|[毎Tickの保存データを遅延生成](physics-deferred-snapshots-progress.md)|一般ECSと共有Ragdoll Stepの保存byte・SHAをSave時へ移動。容量は公開前検査、126境界確認、未保存128Tickと毎Tick保存／2・4worker／再開一致。短窓ECS4平均12.73→10.67ms・割当3.22→2.04MB/Tick。Game command末Save・独立Bridge Stepはeager維持|
|[Coupled接触準備の限定Job化](physics-coupled-contact-jobs-progress.md)|16接触以上・2 worker以上で応答と全方向metric準備だけJob化。PGS／Applyは逐次。新43＋既存54、128Tickの逐次／2・4worker／再開448pair/event一致。最終ECS4平均11.032→10.387ms、割当約71KB増、初回悪化も保持し長期64Hzは未認証|
|[疎行列分解・接触準備・Body配列再利用](physics-preparation-cost-progress.md)|3段階の元計算順・所有を維持。新境界64種類、既存54、128Tick／並列／再開320pair/event一致。最終共有ECS平均14.922→13.170／12.957→11.433ms、割当約29KB/Tick減。中間の悪化も保持し、安定64Hzは未達|
|[Coupled位置補正の疎走査・初回解の再利用](physics-coupled-solve-cost-progress.md)|昇順の必要列だけをSolveし、成功初回RHSを一度消費。54境界確認・Mixed643全128Tick／jobs／再開320pair/event一致。共有ECS平均12.200→11.654／11.560→11.156ms、割当約5.35KB増。raw4は再比較で符号逆転、全経路改善・安定64Hzとはしない|
|[物理の時間悪化の切り分け](physics-cost-diagnosis-progress.md)|同一入力・AB／BA／BA／ABの4組で前回の共有ECS大幅悪化は再現せず、逐次13.023→12.044／4worker12.072→11.297ms平均。GC／CPU・cacheだけ無効・外部観測を分離し、100短窓のevent／終端保存一致。次は位置連成の準備・Correction、安定64Hzは未達|
|[ECS候補・保存と数値演算・Island準備の費用削減](physics-ecs-and-island-cost-progress.md)|私有ECS候補の一回copy・成功byte再利用、exact Body math、Jobのcompact Body／Joint。元軌道と失敗保持、一般ECS358／Jobs199／物理Jobs642。共有ECS4worker割当4.042→3.171MB/Tick、独立64Boxのコピー削減13.575→8.197ms。混在短窓の時間悪化も記録、安定64Hzは未達|
|[Tickの一時割当・コピー・拘束準備の削減](physics-tick-memory-progress.md)|既存641／642／643の軌道・保存を維持してStep私有scratch、固定行列消去、Session内部コピー・成功検査を再利用。集中4worker共有ECS割当5.432→4.042MB/Tick、中央値14.096→11.977ms、最大17.376ms。128Tick全hash／公開コピー／失敗保持を確認、安定64Hzは未達|
|[Tree Jointと接触の位置連成](physics-coupled-position-progress.md)|明示Coupled／PHYJP643、tree Joint64rowと接触64件のglobal batch、同残差上限・全反復復元PGS。CoreCLR CPUを確認し、同Product通常Scene4worker最大37.24→25.15ms・予算超23→4／96Tick、反復1886→536。旧128Tick／新643 exact最適化の全hash一致、安定64Hz・新mode可視は未達／未確認。[公開契約](../spec/physics-coupled-position-v3.md)|
|[整数kernel・接触割当の削減](physics-ragdoll-small-kernels-progress.md)|既存軌道／残差のまま小さい除算・sqrt、少数接触とphase行列receiptを改善。集中短窓ECS中央値28.84→25.94／28.19→25.20ms、割当約18%減。元128Tick保存／event一致、通常最大逐次36.06／4worker35.18msで64Hz未達|
|[接触集中区間の準備削減](physics-ragdoll-contact-cost-progress.md)|成功済みprimitive root boundsとJoint行列のexact再利用。集中短窓ECS中央値逐次36.30→30.13／4worker36.30→28.55ms、通常Scene最大37.04／36.53msを観測。元の保存／event一致、64Hz未達|
|[混在ラグドールの試用確認](physics-mixed-trial-progress.md)|依頼4項目の現在地。未確認だったConverged可視Lab20操作／Console20確認と固定時間Play、保存／cold Restart・GPU回収を確認。接触集中約41msと実get-upは残る|
|[物理Consoleの固定時間更新](physics-fixed-timestep-loop-progress.md)|Playの実時間accumulator、固定64Hz、既定8Tickまでの追いつきと超過時間破棄。手動Stepを維持し、batchと完全保存一致、Pause／Loadの時計設定し直し。[公開C#・契約](../spec/physics-fixed-timestep-loop-v1.md)|
|[混在ラグドールの64Hz性能改善](physics-ragdoll-64hz-progress.md)|旧結果完全一致の重複処理削減と、明示Converged PGS／PHYJP642。通常短窓の共有ECSは約6.4ms、接触集中96Tickの最大約41msで安定64Hzは未達。Game／Lab／Consoleの選択・保存・再開。[公開C#・計測](../spec/physics-ragdoll-64hz-v1.md)|
|[共有World・混在ラグドール](physics-shared-ragdoll-progress.md)|床／Dynamic箱3個／15骨を一つのWorld Tickで解決。subset骨map、全BodyのECS一括Pose同期、Game／Lab／Console、完全pair保存。[公開C#・操作](../spec/physics-shared-ragdoll-v2.md)。Recoveryでも数値World継続、実get-up・任意rig・複数ragdollは後続|
|[物理Solver・Island並列化](physics-island-jobs-progress.md)|通常接触／Joint速度と条件付き接触位置の独立成分Job、MutableRigidSessionの物理＋ECS接続。worker1／2／4の全保存／イベント560確認・旧56Tick一致。64独立Boxの4worker中央値14.37→9.94ms、割当増加あり。[公開C#・fallback](../spec/physics-island-jobs-v1.md)。Sleep／Joint／Mesh／CCD位置などは逐次|
|[決定論的Jobs・ECS接続](deterministic-jobs-progress.md)|専用worker1〜32／依存Graph／固定ParallelFor、一般ECSと可変Rigid・固定Physicsの明示StepJobs。worker1／2／4の完全保存・失敗保持、初回CoreCLR199確認。[公開C#](../spec/deterministic-jobs-v1.md)。物理Islandの後続実装は上段、Game／Lab自動設定・他Targetは後続|
|[密な接触性能・ラグドール制作接続](physics-dense-ragdoll-development-progress.md)|64Body床接触Step中央値Box10.57／Hull10.70ms、成功した同一反復・位置witness・全identity検索と数値計算の再利用。旧40Tick状態／64Tick全event一致、完全RAGGAME1／PHYLABR1と実Game／Lab／Console・Method／BuildReload／Restart。[制作契約](../spec/physics-ragdoll-development-v1.md)。短い代表条件で、一般密集・Joint／長期64Hz・共有World部分map／SDKは後続|
|[ラグドール制作・接触Solver](physics-ragdoll-and-contact-solver-progress.md)|15骨／14Joint recipe、fixed骨とCOM v/L、切替／復帰／完全RAGPOSE1・Inspect・実GPU skin。明示discrete position64、旧16／32rowとguard維持。Box約43%／Hull約37%削減・全104Tick状態一致／64Tick全event一致。[公開C#](../spec/physics-ragdoll-authoring-v1.md)。専用Game／Lab／Consoleは上段へ。共有World部分map・一般密接触64Hzは後続|
|[物理の性能・Test256](physics-performance-scale-progress.md)|接触準備の完全一致再利用・Island件数更新、明示256Body／flat PHYSCL31・一般Mutable RIGSES31、旧64既定維持。[公開C#・測定条件](../spec/physics-performance-scale-v31.md)。対象CoreCLR83確認、短い64／256Body計測。Controller Game／Labの大規模化・接触Solver費用は後続|
|[Controller・Compound Hull](physics-hull-controller-progress.md)|Coupled26／Material27／Joint28のHull障害物・面支持・並進床・非回転Dynamic支持／push、flat Compound Hull子・限定面CCD、CPLSES30／PHYCVX30／PHYCGM30／PHYLAB30・source SDK9／可視Lab。[公開C#・限界](../spec/physics-hull-controller-v30.md)。対象63項目、一般回転Hull支持は後続|
|[ConvexHull](physics-convex-hull-progress.md)|単体凸solidの決定論的Cook／体積慣性・接触／Query／限定CCD・PHYCVX29、一般ECS pending生成・source SDK9・可視Lab。[公開C#・限界](../spec/physics-convex-hull-v29.md)。Compound子／Controllerは上段v30、頂点編集UIは後続|
|[物理Queryの制作API](physics-query-usability-progress.md)|World／所有Session／SDK9の最近傍・有無・全hit、簡単な形状、Trigger／Source寿命Filter、明示overflow付きbuffer、現在Entity対応。[公開C#・使用例](../spec/physics-query-usability-v1.md)。v7判定・保存を維持、対象CPU確認|
|[Jointの種類](physics-joint-types-progress.md)|Joint28、Fixed／Distance／Slider／Spring／SixDof、軸別limit／soft drive・所有定義CAS・CCD／Controller、PHYJNT28／RIGSES28／CPLSES28／PHYCGM28／PHYLAB28／SDK9。[公開C#・命令](../spec/physics-joint-types-v28.md)。対象確認と出荷受入を区別|
|[物理Material](physics-materials-progress.md)|Material27、Collider別静止／動摩擦・反発・combine、所有者付きnullable CAS、通常／CCD／Joint、PHYMTL27／RIGSES27／CPLSES27／PHYCGM27／PHYLAB27／SDK9。[公開C#・命令](../spec/physics-materials-v27.md)。対象CPU・生成SDK Consoleを確認、child／triangle別・異方性・出荷受入は後続|
|[3D回転床・Dynamic支持・複数Controller](physics-coupled-controllers-progress.md)|Coupled26、一つのRigid／ECS Tick、固定rosterの全fullhandle input、世界XYZ角速度Box床、有限質量Dynamic支持の実応答・終端probe、CPLSES26／PHYCGM26／PHYLAB26／SDK9。[公開C#・命令](../spec/physics-coupled-controllers-v26.md)。旧24／25を維持、有限質量Actor・実行時roster・26経路合成は後続|
|[保存・再開できる移動床経路](physics-platform-routes-progress.md)|Route25、唯一Integrated24＋ROUSES25、Once／Loop／PingPong・継続pure-Y yaw、PHYCGM25／PHYLAB25／SDK9。Game／Lab／Consoleの経路操作・Reload／Restartを対象確認。[公開C#・命令](../spec/physics-platform-routes-v25.md)。一般3D回転・dynamic支持・出荷受入は後続|
|[Dynamic／Joint応答と回転床の統合](physics-integrated-controller-progress.md)|Integrated24、唯一RIGSES22＋INTSES24、PHYCGM24／PHYLAB24／SDK9。歩行／Jump／段差・primitive Dynamic／Ball／Hinge・pure-Y yaw床を一つのRigid Tickへ接続。[公開C#・命令](../spec/physics-integrated-controller-v24.md)。限定テスト制作で、一般3D回転・dynamic支持・複数Controller・出荷受入は後続|
|[Controllerと移動床の汎用制作](physics-controller-platforms-progress.md)|任意World／Actor UUID／settings、Locomotion23のJump／段差／並進床・fullhandle plan、LOCSES23／PHYCGM23／PHYLAB23／SDK9。[公開C#・命令](../spec/physics-controller-platforms-v23.md)。対象CPU・実Console GPU確認。dynamic／Joint／pure-Y yaw合成は新v24、複数Actor・一般品質は後続|
|[新Controllerと動的Scene編集](physics-controller-scene-editing-progress.md)|MUTEDT22／RIGSES22／PHYCGM22／PHYLAB22、D16／J18のBody CAS・terrain／Joint FIFO、実ECS世代、1秒履歴とLab／Console／SDK9接続。[v22契約](../spec/physics-controller-scene-editing-v22.md)。主要CPU・生成SDK実GPU確認。Yaw／stabilized Mesh・custom systemのGame実行は未対応|
|[Controllerの長時間実行・直近履歴](physics-controller-history-progress.md)|PHYCGM21／PHYLAB21、既定1sのcheckpoint＋64〜127Tick lossless入力、5s／10s／Full、単一Source host v2とcutoff。ログ独立、Full8192command／16MiB・旧20拒否。[v21契約](../spec/physics-controller-history-v21.md)。対象CoreCLR・4097Tick／6,195bytes・NativeAOT短い再開一致。長期品質／64Hz／他Target／全Alphaは別|
|[新Controller・安定化のGame／Lab／SDK9](physics-controller-production-progress.md)|Dynamic16／Joint18／Yaw17、PHYCGM20／PHYLAB20／SDK9。試遊／通常テスト／詳細のログ切替、Console診断512KiB・Lab256UI操作と完全再生保存。ログ変更は対象CPU確認、既存の制作接続12成功receipt／GPU証拠と区別する。[v20制作契約](../spec/physics-controller-production-v20.md)。試遊時間・live可変ECS／64Hz／他Target／全Alphaは後続|
|[Joint付きControllerと限定Session](physics-joint-controller-progress.md)|DYNJNT18／MUTJNT18、Joint-contact閉包・唯一Rigid積分・共同FIFOと完全寿命保存。最終Source jfin-v1は14 report／20,256検査・8別PID128Tick・1,226比較操作、最終D16／Yaw／旧public回帰もpassed。[v18契約](../spec/physics-joint-controller-v18.md)。Numericの3専用境界gapはfalseを保持、性能・制作接続は別受入|
|[G5 numeric検証](physics-g5-numeric-progress.md)|v19-v6のg5-sb6-v1がpassed。3 producer各6,518検査、99 report／96新別PID128Tick、2,128全bytes比較／1,461,524,404bytes。Windows x64の限定数値安定性・決定性受入で、性能・一般G5／全Alpha・ARM64は未認証。旧failed原本は履歴として保持|
|[有限yaw Box床の幾何carry](physics-yaw-carry-progress.md)|YAWCTL17、absolute Tick／finite support／Actor・床の全orbit proof／完全所有保存。各Runtime／repeat16,608検査・4別PID128Tick・444全bytes比較。[v17契約](../spec/physics-yaw-carry-v17.md)。一般Rigid応答・同時歩行・制作接続は別工程|
|[Dynamic Body押し返しと限定Session](physics-dynamic-controller-progress.md)|DYNCTL16／MUTCTL16、水平kin Capsule・primitive CCD・同じRigid積分、原子所有保存。Windows両Runtime／repeat・6別PID128Tick・715全bytes比較。[v16契約](../spec/physics-dynamic-controller-v16.md)。旧共通物理回帰と後続制作接続を区別|
|[Controllerの追加proof削減・操作計測](physics-controller-proof-performance-progress.md)|2 Capsule sourceの私有proof再利用。実Console3経路の限定短縮、18 report・77全bytes比較・4新別PID128Tick。CPU時間の変動と事後tooling移設を区別。[v2契約](../spec/physics-controller-proof-performance-v2.md)|
|[物理側の順次作業と統合回帰](physics-next-progress.md)|v19-v6の限定G5と[Windows clean再現](../spec/physics-source-repro-v1.md)cr6を受入。直近の接触準備／CCD係数共通化でStep平均割当をJoint約7%／D16約3%削減、2Runtime・20全bytes比較一致。時間変動により速度改善率は保留。制作接続は上段v20へ。CIは使用せず、64Hz・他Target・全Alphaは別作業|
|[ControllerのLoad応答改善](physics-controller-load-performance-progress.md)|実Console CoreCLR94.0→48.5秒／NativeAOT102.6→53.0秒。受理済み証明の厳密な依存比較とコピー隔離、外部全履歴検査・4別PID128Tick・SDK8を維持。[再利用・計測契約](../spec/physics-controller-load-performance-v1.md)。残る数十秒と限定受入を記録|
|[Shadow Projection現在値更新とCamera移動](shadow-projection-values-progress.md)|同じMap構成でVP／split／sampling／選択Cameraを明示更新。再Cook・native再確保なし、全読者の現在値／保存、失敗時warm保持。両Runtime各219検査。[制作契約](../spec/shadow-projection-values-v1.md)|
|[Shadow付き静的Probe Capture](shadow-probe-capture-progress.md)|公開opt-inで単一／Cascade Shadowを6面HDRとDiffuse／GGXへ含める。独立Selection Camera、出所／stale、Forward／Deferred・owned復元。両Runtime各173検査。[制作契約](../spec/shadow-probe-capture-v1.md)。一般品質と次工程を分離|
|[少チャネルBuffer・Guide直読・一般Shadow](render-packed-guide-shadow-progress.md)|作者が数値R32／RG32とDeferred Guide Buffer直読を選ぶ公開API、同品質の実メモリ削減、一般Color／ComputeのShadow samplingと公開callbackによる影付きFog。[Buffer・Guide契約](../spec/render-packed-buffers-and-guide-v1.md)／[Shadow・Fog契約](../spec/render-generic-shadow-fog-v1.md)。主要結果と残務を分離|
|[一時Buffer共有と外側計測](render-transient-and-profile-progress.md)|公開FrameTransientの非重複native slot、上書き前全finite検査、実用Deferredで約31.64MiB削減、全保持値一致。再利用UTF8 profile／append handle、試験pipe completion待ち。[共有契約](../spec/render-transient-reuse-v1.md)と性能の範囲|
|[可変ControllerのGame／Lab／SDK Console](physics-mutable-controller-development-progress.md)|MUTCGM01／PHYLAB15／SDK8、完全owner付き支持地形、地形・Capsule編集、実Console／Reload。独立入力snapshotの2段階で10,248検査・10別PID128Tick、公開CLIは終了処理変更後の別21検査。[制作契約](../spec/physics-mutable-controller-development-v1.md)|
|[座標一致・Sampling・公開Imageと環境統合](render-resources-and-environment-progress.md)|固定順View数値、同品質float4読取、R32／RG32／RGBA32 Image、明示寿命・Extended Profile、Cascade＋Fog＋Probe＋Temporalの公開構成。[資源契約](../spec/render-image-resources-v1.md)。性能・検証範囲と次工程を区別|
|[可変地形とCapsule ControllerのSession](physics-mutable-controller-progress.md)|MUTCTL15／唯一のRIGSES14、Ground・段差・保留床targetの完全owner、寿命変更の再probe、FIFO／System失敗時の全保持。両Runtime8,200検査・4別PID128Tick。[限定契約・C#例](../spec/physics-mutable-controller-v15.md)。後続Game／Lab／SDK8は上段の専用進捗|
|[可変地形・Body編集のLab／SDK Console](physics-mutable-authoring-development-progress.md)|Game3／SDK7／Lab14、完全所有Cook・raw CAS、任意Capsule／Mesh表示Asset候補交換、実Console／Reload。Windows両Runtimeの統合5,400検査・14別PID128Tick・88全bytes比較。[制作契約・C#例](../spec/physics-mutable-authoring-development-v3.md)|
|[C#描画制作のHot Reload](render-live-authoring-progress.md)|常駐Roslyn／独立ALC候補、Source watcher／位置付き診断、GPU全float検査の16B reduction、同PID／HWNDで実1080p反映。編集Compile約66〜99ms、Cache有の変更後Present約0.54〜0.68秒。[Module契約](../spec/render-live-authoring-v1.md)|
|[CoreCLRビルド・描画起動の短縮](build-startup-performance-investigation.md)|Shader Cache／Job工具検証共有／CLI製品再利用／制作host分離に、driver Pipeline Cacheを追加。同Source比較でRenderer8.390→0.305秒、first Present10.960→2.877秒、破損修復・GPU PNG全bytes一致・正常回収。最終通常設定はfirst Present2.794秒。[Shader Cache契約](../spec/shader-cook-cache-v1.md)／[Vulkan Cache契約](../spec/vulkan-pipeline-cache-v1.md)|
|[AUREOLE・1080p描画ショーケース](graphics-showcase-progress.md)|公開C#の259 Instance、PBR／3 Cascade／AO・SSR／Volume Fog／Bloomを組み合わせた実Vulkanデモ。再起動CLI、操作、GPU PNGと確認範囲|
|[可変JointのSession／Lab／SDK接続](physics-mutable-joints-progress.md)|Joint生成・削除／ulong寿命、完全RIGSES13／MUTGAME2／PHYLAB13／SDK6と初期SAT面CCD。最終統合受入は進捗参照。[限定契約](../spec/physics-mutable-joints-v13.md)、[後続の地形・Body編集案](../spec/physics-mutable-authoring-extension-plan.md)|
|[可変地形・Body定義の数値／Session](physics-mutable-authoring-progress.md)|Plane／Static Mesh生成・削除、primitive形状／寸法／質量CAS、所有RIGSES14、両Runtime各873検査・別PID128Tick。後続Game3／SDK7／Lab14制作接続は上段の専用進捗。[限定契約・C#例](../spec/physics-mutable-authoring-v14.md)|
|[Cascade → Volume Fog → Scene反射Probe／GI](graphics-cascade-fog-probe-progress.md)|公開C#の1〜4 Shadow Map、Depth-clipped single scattering、Scene由来のGGX反射とDeferred静的Diffuse。主要経路・容量制約・再現入口と次の拡張を記録|
|[Deferred全体のGPU時間・メモリ削減](deferred-performance-and-memory-progress.md)|最新3 Cascade＋全Postの1080p実測。Reset一時upload約63.28MiB→16B、診断pool3MiB・通常約72KiB削減。各Runtime内の変更前後は全値一致、Runtime間の完全一致と安定60は未達。初回108.06MiB削減は履歴として保持。[再利用契約v2](../spec/deferred-memory-reuse-v2.md)|
|[公開DeferredのConsole／SDK・Reload接続](development-deferred-pipeline-progress.md)|DPV5／Plan10の完全診断・実G-buffer出所、Asset Reload／同一codeのRunner再起動、別PID cold復元・共有表示再接続、consumer Resize。Sample両Runtime／SDK v2 CoreCLR各51検査。[統合契約・制作／起動例](../spec/development-deferred-pipeline-v1.md)。性能・変更code Reload等は別確認|
|[公開Deferred guide・AO／SSR／Temporal](deferred-guides-progress.md)|同G-bufferのDepth／Normal／Roughness／exact Identity／rigid Motion・View、任意packingのowned Guide、既存公開画面効果・4 History、DPV5・別PID復元。両Runtime各128検査・1080p実Present各12回。[制作契約](../spec/deferred-pipeline-v1.md)。後続のConsole／SDK・Reloadは上段の統合進捗を参照|
|[公開Deferred Pipeline・制作Job・所有保存](deferred-pipeline-progress.md)|DF3／DF4初回のG-buffer→作者照明→Post／UI／1080p実Present、Plan10／DPV5、現在値保存・別PID復元・候補失敗保持。[制作契約・C#例](../spec/deferred-pipeline-v1.md)。主要経路の最終結果と未確認範囲は専用進捗を参照。後続guide・Consoleは上段の進捗を参照|
|[公開G-buffer読者・DF2独立HDR照明](deferred-lighting-progress.md)|typed CurrentPixel、作者Compute式のDirect／Cube IBL／Directional Shadow、GPU-only HDR・ROI／CLI、両Runtime各141検査と別PID復元。[C#制作例・契約](../spec/deferred-lighting-v1.md)。Post／Present・制作Job／全構成保存の追加は上段のDF3／4進捗を参照|
|[公開G-buffer DF0／限定DF1](deferred-gbuffer-progress.md)|作者指定のSurface属性packing、実Vulkan Raster、GPU-only Draw／保持ROI read、所有製品・CLI Inspect。両Runtime各57検査。[制作契約・C#例](../spec/deferred-gbuffer-v1.md)。後続のDF2照明は上段の進捗を参照|
|[公開Directional Shadow](directional-shadow-progress.md)|初回1Mapの名前付きDepth producer、typed visibility／Light別Direct、Nearest／3×3 PCF、実Graph・所有保存・別PID復元。[限定契約](../spec/directional-shadow-v1.md)。Cascadeの追加は上段の最新進捗を参照|
|[空間・Temporal統合とConsole接続](spatiotemporal-screen-space-progress.md)|公開C#のHi-Z / AO16 / SSR16・4 / 空間filter / 4 History、両Runtimeの1080p実Presentと所有保存、Sample両Runtime / SDKの保存・Reload・再起動。[制作契約](../spec/spatiotemporal-screen-space-v1.md)、[Console契約](../spec/development-screen-pipeline-v1.md)|
|[Scene-local静的Probe GI](static-diffuse-probe-progress.md)|6方向の実HDR Capture・Diffuse積分、公開Cube / Materialによる1〜2 Probe合成・owned復元。両Runtime各54検査。[契約](../spec/static-diffuse-probe-v1.md)、[次のShadow Resource計画](../spec/shadow-resource-extension-plan.md)|
|[可変Bodyの可視Lab／SDK Console](physics-mutable-development-progress.md)|Sphere／Box／Capsuleの生成・削除／ID再利用、UUID／完全handleの可視化、MUTGAME1／PHYLAB12、SDK5と実Reload。新Profile両Runtimeの1,828検査・6別PID128Tick・実GPU。[限定契約・起動例](../spec/physics-mutable-development-v1.md)|
|[可変RigidBodyと一般ECS Session](physics-mutable-session-progress.md)|Body生成・削除、FIFOとEntity generation、warm／JointState保持、構造triggerのUUID対応、完全RIGSES12。両Runtime／repeat各1,155検査、新旧4別PID128Tick。[限定契約](../spec/physics-mutable-session-v12.md)。可視Lab／SDK接続は上段の進捗を参照|
|[一般ECS・SDK Console / Reload](physics-ecs-development-progress.md)|Host所有schema/安定FieldId、構造コマンド/RNG/完全保存、固定Physics root adapter、SDK v4、汎用Console・両ゲームRuntimeのReload。Sample/SDK各2,507 CPU検査、8別PID128Tick、4 Consoleケース。[契約](../spec/physics-ecs-development-v1.md)|
|[16ステップ容量削減・1080p実測](screen-capacity-and-1080p-progress.md)|SSR16 / 4の所有保存、DPV4、相対Hi-Z / 明示Buffer予算、実AOを含む1920×1080の別PID Present・GPU Pass時間。[契約と公開API](../spec/screen-capacity-and-1080p-v1.md)|
|[Physics Walkのゲーム側・SDK接続](physics-walk-game-progress.md)|公開APIの固定6root・64Hzゲーム、入力/pose/完全PHYWALK1、SDK v3生成と専用CLI。Sample/SDK両Runtime各451検査・8別PID再開・実GPU・282Source変更0。[保存契約](../spec/physics-walk-game-v1.md)|
|[Entity Physics Sessionの可視Lab](physics-session-lab-progress.md)|11番目のEntitySession、Entity入力・pose/UUID出所・pending/適用tapeの完全PHYLAB10。Windows両Runtime各837主要検査・4別PID再開、追加実GPU。並行描画変更によるSource全固定監査failedも記録。[限定契約](../spec/physics-session-lab-v10.md)|
|[公開Depth階層・SSR精密化・空間フィルター](screen-space-quality-progress.md)|標準C#のmin/max階層・条件付きfetch・一般Cameraの安全判定・同texel精密化・Surface照合3×3フィルター。[限定契約と制作例](../spec/screen-space-quality-v1.md)。GPU・所有保存・残務の記録|
|[公開Temporal AO・SSR](temporal-screen-space-effects-progress.md)|公開Motion / exact Surface IdentityとDepth / Normal Guideを使い、AOとSSRを別Historyへ蓄積する標準C#の構成。[v1限定契約](../spec/temporal-screen-space-effects-v1.md)。実装・確認状況と残務|
|[公開Motion・数値History・TAA](temporal-rendering-progress.md)|標準C#のrigid Motion / pixel jitter、前完了frameのCamera・pose、数値Depth History、作者が接続するNearest TAA resolve。[v1限定契約と制作例](../spec/temporal-rendering-v1.md)。実装・確認状況と残務|
|[固定Entity Physics Session](physics-session-progress.md)|UUIDと全Colliderの固定登録、Entity入力/移動床target、Body/Mesh pose・Ground/Trigger対応、pending/段差途中の完全PHYSES10。[v10限定契約](../spec/physics-session-v10.md)。Windows両Runtime/repeat各55,811検査・15領域別PID再開・120Source変更0|
|[公開View座標・AO・SSR](screen-space-effects-progress.md)|任意Depthの位置復元 / 投影・Nearest中心、公開AO / SSRの式とColor / Compute構成、現在値の所有保存。[契約・C#例](../spec/screen-space-effects-v1.md)。Windows主要経路と残務|
|[Normal map・複数Light・静的環境IBL](material-lighting-environment-progress.md)|公開C#のTBN / Directional・Point・Spot / HDR CubeとGGX IBL、合成可能なLightingRadiance、現在Bindingの所有保存・別PID復元。[契約と制作例](../spec/material-lighting-environment-v1.md)。Windows両Runtime各88検査と関連回帰|
|[公開Normal / Roughnessの画面データ](render-surface-data-progress.md)|標準C#から任意UVのSurfaceを読むschema6、必要時の第三MRT、Color/View/Compute、所有保存・別PID復元。[契約と例](../spec/render-surface-data-v1.md)。Windows両Runtime主要経路|
|[標準C#描画制作APIの見直し・実装](rendering-authoring-workflow-progress.md)|型付きScene編集、Shader意図・Parameter、開発Cook/Binding生成、GPU候補反映・現在値の所有保存、12契約の探索/修正診断。[契約](../spec/rendering-authoring-workflow-v1.md)。Windows両Runtimeの限定主要経路と残務|
|[標準C#によるLLM向け描画制作ロードマップ](llm-rendering-authoring-roadmap.md)|現状コード確認と再優先計画。制作工程・変更API・探索／診断・画面データ／一般Resource・材質／照明。[Deferred制作DF0〜DF5](llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)へSurface分離／Raster・MRT／独立HDR照明／保存・評価を追加。設計更新であり新規実装の証拠ではない|
|[一般Compute・CopyとTarget宣言移植性](general-render-passes-progress.md)|独立extentの数値Buffer→Compute→実GPU Copy→色Shader、所有保存/Console/1080p。[一般Pass契約](../spec/general-render-passes-v1.md)、[Target移植性](../spec/render-target-portability-v2.md)。Linux/Android/Quest3はoffline Compileのみ|
|[公開Forward・Target構成](render-target-composition-progress.md)|要求・実Device能力・Windows標準/軽量Profile、公開Geometry/Depth→独自Fog→Post、所有保存/候補交換。[実装契約](../spec/render-target-composition-v1.md)、[引継ぎ提案](../spec/render-target-composition-proposal.md)|
|[公開Material Program / Binding](material-program-bindings-progress.md)|名前付きProgram・材質ごとのnumeric / Texture入力・実Forward/Shadow・所有DPV3・Console/SDK。両Runtime Direct各45検査。[契約と制作例](../spec/material-program-bindings-v3.md)|
|[静的Mesh CCDとCapsule境界配置](physics-mesh-ccd-progress.md)|有限全primitive回転sweep・Joint同時応答・証明付きCapsule外周退出・PHYMESH6/旧5移行・7番目Lab。[限定契約](../spec/physics-mesh-ccd-v6.md)|
|[World Query・Filter・Trigger](physics-query-filter-progress.md)|全primitive/有限Mesh Query、mutual Layer/Mask、個別pair除外、Tick終端Trigger・PHYQRY07・8番目Lab。[事前契約](../spec/physics-query-filter-v7.md)|
|[並進Kinematic・移動床](physics-kinematic-progress.md)|固定姿勢/目標batch・無限mass・相対CCD/摩擦/Joint/wake・pending完全保存PHYKIN08・9番目Lab。[事前契約](../spec/physics-kinematic-v8.md)|
|[Capsule controller・滑り/段差/移動床](physics-controller-progress.md)|直立Capsule、最大6.25cm段差・低速途中経路/完全保存、serial carry、Jump・10番目Lab。[v9限定契約](../spec/physics-controller-v9.md)。Windows両RuntimeCPU各53,392検査/実GPU Lab各359検査・正常資源0|
|[公開Opaque Material Surface](material-surface-progress.md)|型付きBaseColor/Metallic/Roughness/Emission/World Normal・schema4・実Forward/HDR。Direct両Runtime各62検査、Core/Native/SDKのConsole保存・1080p共有表示。[限定契約と制作例](../spec/material-surface-v2.md)|
|[公開View入力とゲーム側の距離Fog](render-view-progress.md)|World位置・深度・距離・validityを公開Shaderへ接続、実GPU/DPV2/Console/SDK/1080p。[契約と制作例](../spec/render-view-inputs-v1.md)|
|[静的Triangle Mesh / BVHとTerrain Lab](physics-static-mesh-progress.md)|決定論Cook・有限全primitive接触・摩擦/Joint/Sleep・PHYMESH5、6番目のLab。Windows各46,404物理検査・282Lab検査/実GPU、[限定契約](../spec/physics-static-mesh-v5.md)|
|[History付きPlanのConsole保存](development-history-progress.md)|Plan保存・cold再開、同frame診断、独立1080p共有表示、Core/Native/SDKの実GPU。[契約](../spec/development-history-v1.md)|
|[公開Historyと描画Planの所有保存](render-history-and-portable-plan-progress.md)|前frame色・二重GPU buffer・Reset/Inspect、HistoryなしDPV2/Console/別Runner復元。Direct両Runtime254検査、[限定契約](../spec/render-history-and-portable-plan-v1.md)|
|[Joint付き新形状CCD](physics-joint-ccd-progress.md)|Joint closure・projected同時Impulse・limit/Motor cap・PHYCCD04と5番目の可視Lab。Windows両Runtime44,284物理検査・179Lab検査、[限定契約](../spec/physics-joint-ccd-v4.md)|
|[公開Shader Sampling / Binding](shader-sampling-progress.md)|型付きTexture2D・中間色・Depth参照、所有Binding・実Vulkan・Mip/UV/色空間・候補失敗保持。両Runtime各202検査、[契約と制作例](../spec/shader-sampling-v1.md)|
|[公開Scene・色Passの構築API](render-composition-progress.md)|Three.js型の自由な制作を基本ルールに置く最初の実装。ID Scene、色DAG、Depth/Uniform、実GPU・CLI・候補交換。契約と残る一般化は[API仕様](../spec/render-composition-v1.md)|
|[長期仕様・完成ロードマップ](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)|v1の要求、設計、技術判断、完成条件|
|[104週の実装計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)|各週の作業、受入条件、依存関係、ゲート|
|[LLMを前提にした描画開発環境](../spec/llm-rendering-development-architecture.md)|2026-10-03追加の長期設計。C# / Three.js・TSL型のShader IR、RenderGraph、開発操作、Targetと拡張境界|
|[UE機能対応・段階計画](../spec/ue-rendering-capability-roadmap.md)|UE相当を上位目標とする機能領域、現在との差、依存、機能別の受入・隣接エンジン領域|
|[型付きShader・LLM描画開発基盤の進捗](shader-authoring-progress.md)|実装済みのCompute/Post DSL・Cook・局所Inspect・候補交換と、Windows両Runtimeの実GPU主要経路|
|[Material/Texture拡張と工程1〜8の残務](rendering-expansion-progress.md)|Vertex/Fragment Cook・Texture/mip・候補交換・Console/SDKへのnearest Texture v2統合と、後続の依存|
|[ConsoleのMaterial/Post/Pipeline保存・復元](development-pipeline-progress.md)|同一extent16〜256のowned Pipeline asset、完全診断・Color Preview・別PID復元・失敗保持、設定build/verifyとproject open|
|[決定論的Physics基盤](physics-foundation-progress.md)|複数Sphere/静的AABB、固定Solver・完全Snapshot・Query、両Runtimeのraw同値と残る一般Physics|
|[C#決定論的Physicsの分岐計画](deterministic-physics-plan.md)|W29〜48の依存・受入分解、独立3D数値候補、限定Sphere基盤レビュー・自由回転剛体と次の接触|
|[決定論的Physicsの回転剛体](physics-rotation-progress.md)|Quaternion/Matrix/慣性・自由Sphere/Box・force/torque/重心外Impulseと完全再開、Windows両Runtimeの独立oracleと精度|
|[回転Boxの接触・角Impulse](physics-contacts-progress.md)|15軸SAT/face・edge manifold、normal回転有効質量・接触World/完全再開、Windows独立幾何/物理oracle|
|[摩擦・warm start・Joint・限定CCD](physics-dynamics-progress.md)|永続接触/完全cache保存、Ball Socket・Hinge/limit/motor、Sphere CCDとWindows両Runtimeの独立解析・別PID再開|
|[Capsule・Compound・小型ラグドール](physics-shapes-progress.md)|新形状とfull inertia/ChildId/全Snapshot、接触・Jointの連立位置補正、Windows主要経路と失敗条件|
|[新形状CCD・Sleep/Island・可視Lab](physics-activity-lab-progress.md)|全primitive回転sweep、島単位のsleep/wake、PHYACT03、Win32/Vulkan Labの操作・入力保存/Replay・実GPU主要経路と制約|

## 現在の位置づけ

- 2026-10-05の「Console／Reload統合 よろしく」で[Deferred Console／SDK統合](development-deferred-pipeline-progress.md)を追加。実G-bufferからの完全診断、保持frame非advance、成功Asset Reload・同一codeのRunner再起動、cold復元・共有表示再接続、不正候補保持、固定1080p producer／consumer Resizeを確認。Sample両Runtime／SDK v2 CoreCLR各51検査・各実Present14回、通常画像CPU転送0。変更codeのReload、全Deferred性能・長期60、他Target／DF5の制作評価は別確認。下記のConsole未接続記述は各時点の履歴で、最新の範囲は[制作ロードマップ10.10](llm-rendering-authoring-roadmap.md)を参照する。
- 2026-10-05の継続「よろしく」で[Deferred guideの同View／frame接続](deferred-guides-progress.md)を追加。公開C#からG-buffer→作者照明→Hi-Z／AO／SSR／空間・Temporal→Postを組み立て、owned保存・別PID cold復元と実1080p Presentを確認した。次はConsole／SDK／Reload。4serial submissionの全体性能・長期60FPSやLLM制作評価の確認とは分ける。最新の残務は[制作ロードマップ10.9](llm-rendering-authoring-roadmap.md)を参照する。
- 2026-10-05の「出来るところまでよろしく」で[Deferred PipelineのJob／owned保存](deferred-pipeline-progress.md)へ接続。HDR→作者Color Pass／既存Post／UI／GPU Presentを公開C#から組み立て、旧Forward照明との二重実行を避ける。通常制作例と版付き制限は[公開契約](../spec/deferred-pipeline-v1.md)、残るguide／Console等は[制作ロードマップ10.8](llm-rendering-authoring-roadmap.md#108-df3df4初回の実装現在地)を参照する。
- 両資料は版1.0の設計提案。2026-09-30にユーザー依頼でW1 / Day 1へ着手。全工程の暦日・週区切りは未固定。
- 人間1名・週20時間、LLM実装担当最大2系統、104開発週＋26週予備は計画上の仮定。
- v1はUnity等をHostにしない独立したC#エンジンを対象としている。
- 計画書に記載された作業を、この資料の保存だけを根拠に開始しない。
- 現在の実装・証拠・残作業は[現在の週](current-week.md)、[Day 1報告](day1-report.md)、[W1の追加作業](w1-progress.md)を参照。計画書の原本と進捗は分けて記録する。
- 2026-10-01から[W2の数値試作](w2-progress.md)へ着手。ユーザー指示でWindowsを先行し、実機棚卸し・ARM64比較は後回しとする。
- 2026-10-01にユーザー許可で[W3の描画・Reload成立性](w3-progress.md)へ進む。Windowsの実GPU画像、Shader再現/交換、CoreCLRメソッド更新を試験する。
- 2026-10-01にユーザーがW4以降の継続を許可。[Windowsのエンジン核](windows-foundation-progress.md)と[試験前受入](../spec/windows-foundation-acceptance.md)に実装/証拠/未検証を記録する。
- 同日の「W11進めて」に従い、[最初の3Dコース](w11-progress.md)を実装。Windows両Runtimeの新規clone/実GPU、GitHub CPU CI、独立監査で[W11受入](../spec/w11-course-acceptance.md)を確認した。W12は未着手、他Targetは未検証。
- 追加の「W20まで進めれるところまで」に従い、[W12〜W20の検索・診断Alpha](w12-w20-progress.md)へ着手。[新しい事前受入](../spec/w12-w20-windows-acceptance.md)を固定し、実行可能なWindows範囲と未測定/他Targetを分ける。
- 計画書から参照される機械処理用Backlog JSONと過去設計書は、今回提供されていない。
- 「W21〜W28まで進めてください」に従い、[Reload Alpha](w21-w28-progress.md)を実装。[事前受入](../spec/w21-w28-windows-acceptance.md)を固定し、Source `4f2dfd4`のfresh clone両Runtime/実GPU・同Sourceのhosted CPU CI・独立監査・証拠ZIP保存でWindows限定先行受入を確認。一般World Snapshot・可視操作・他Targetは未認証。W29は未着手。

## 作業時の参照順

2026-10-04の可視実演で、通常Consoleの固定Tick待機を高解像度Timerへ修正し、実Present FPS表示を追加した。1080p/Bloom/FXAAの通常デスクトップ表示は約64 Present/sを観測。[実画面と待機修正](pipeline-memory-progress.md#2026-10-04-通常起動の実画面と待機修正)を参照。物理scanout・他Target・全時間窓の安定60とは区別する。

2026-10-04の「修正して」は[PipelineのGPU専用メモリ化](pipeline-memory-progress.md)。通常配置を修正し、両Runtimeの画像/Tensor同値・Console再開/Reload・回収を確認。CoreCLRの8秒通常1080p実Presentは64.088回/秒。55秒継続・安定60・他Targetは未認証。

2026-10-03の追加「まず計測」は[GPU Game Viewの時間内訳](development-gpu-frame-profile.md)。非device-local中間Bufferを主因と確認し、測定専用のdevice-local比較で187.914→6.780ms/Frame。通常設定への反映・安定60FPS・画素同値は別の次工程として残す。

2026-10-03の次工程は[Console GPU Game View・1080p表示](development-gpu-game-view-progress.md)。Windows同GPUの別process共有・実Present・Resize/Reload/再起動・要求時診断を主要経路確認した。通常画像readback/CPU画像転送0、1080p Pipelineの代表計測5.836 Present/sで60未達。詳細は専用進捗と[事前範囲](../spec/development-gpu-game-view-v1.md)を参照する。

2026-10-03の追加「次の作業にうつって」で、[Console Pipeline保存統合](development-pipeline-progress.md)を追加した。[事前範囲](../spec/development-pipeline-v1.md)と最終integration-v2、CLIの追跡終了確認を参照。Sample両RuntimeとSDK v2 CoreCLRの実GPU・別PID復元・失敗保持を確認した。同一extent16〜256の範囲であり、Neural／独立extent／Historyは後続。下記の未統合記述は先行実装時の履歴として読む。

2026-10-03の最新指示「1〜8まで出来るところまで」で継続実装を許可された。[新しい描画拡張](rendering-expansion-progress.md)、[Console Texture v2](development-texture-v2-progress.md)、[Physics基盤](physics-foundation-progress.md)を確認する。通常Material/Textureの限定Windows主要経路は追加済みだが、1〜8全体や他Targetの受入ではない。以後は依存を満たす範囲へ進め、文書の未実装と実結果を区別する。

2026-10-03の「設計書を参考に、対応できるところまで実装」により、型付きShader制作から実Vulkan Post、局所診断、候補Sessionまで追加した。[限定仕様](../spec/shader-authoring-v1.md)と[進捗・CLI・結果](shader-authoring-progress.md)を確認する。両Runtime各176検査・実GPU主要経路確認済み。通常Material/GI/反射/Fog/他Target/新Pipelineの既存Console統合は未完了であり、長期設計全体の受入ではない。

2026-10-03の「最終的にはUEの出来ている事は全部」「Three.js + TSLの設計思想でLLMありきの描画開発環境」に従い、上記2資料を追加した。描画関連の設計・実装では、関連節と対応Featureの依存を併せて参照する。UE 5.8を初期比較版とし、エンジン全体の機能相当を長期目標に含める。今回の追加は文書であり、型付きShader DSLやUE全機能の実装完了を示さない。原計画を保存したまま長期目標を拡張し、104週内の全機能完成日程や全工程の一括着手許可として扱わない。

2026-10-03の「1-3の順に実装」は[描画パイプライン・Neural進捗](render-pipeline-progress.md)と[限定仕様](../spec/render-pipeline-v1.md)を参照。Windowsのopt-in API/CLIとしてHDR/基本効果/実学習済みFSRCNNを追加。既存Consoleへの新pipeline接続、他Target、P7全受入とは区別する。

2026-10-03の追加依頼「1と2」で、旧Diagnostics返信の直接UTF-8出力とConsole要求JSONバッファ再利用を追加した。[同値・寿命・確保量・主要経路](log-output-progress.md)を参照。確認は`eng/verify-request-buffers.ps1`（実GPU/SDKは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`。部品の一時確保削減と、W20 log負荷/安定60表示/正式保存点の達成を区別する。

2026-10-03のログ改善依頼により、Previewのまとめ書き、typed Telemetry、旧Runnerの差分履歴とKill復旧を実装・主要経路確認した。[ログ出力の進捗](log-output-progress.md)、[Preview仕様](../spec/development-preview.md)、[Diagnostics仕様](../spec/log-output.md)を参照。全行/全Stateを保持し、CoreCLRのlog負荷5%と安定60表示は未達として残す。

2026-10-03のConsoleメタデータ/画像バッファ改善で、sourcegen UTF-8 writer・内部Color/受信領域を再利用し、公開画像の独立性を保持した。55秒のConsole累積allocationは約85%減、Runner約59〜60%減、平均61.9〜62.7 WM_PAINT/秒。全5秒窓60以上はSample CoreCLRのみ。[主要経路・例外ログ修正・条件](p6-development-progress.md)を参照。確認はeng/verify-preview-buffers.ps1。

2026-10-02の追加依頼「CLIコマンド経由で新規プロジェクト作成、既存プロジェクトオープン」に従い、[プロジェクトCLI](../spec/project-cli.md)を追加する。SDK v2と開発Consoleの既存経路を使用する。原計画の次週への着手とは分ける。

同日の「毎Tickの描画・画像転送・検証待ちを改善」により、[固定Tick再生](../spec/development-realtime.md)を追加。最大16 Tickごとに最終状態を描画・転送し、単一Runner所有を維持する。[主要経路とTPS/プレビュー測定](p6-development-progress.md)を記録。60FPS表示は未達として残す。

2026-10-03の「次よろしく」により、[通常再生の軽量プレビュー](../spec/development-preview.md)を追加。通常返信をGameState/Colorに減らし、完全Snapshot/診断情報は操作時に取得する。両RuntimeとSDK v2 CoreCLRの主要経路を確認し、約30〜31 WM_PAINT/秒まで改善した。[結果と未達・後続候補](p6-development-progress.md)を参照。60FPS・長時間・他Targetは未認証。

同日の「次に改善候補を試して」で、通常PreviewをColor専用GPU readbackへ接続した。同じコードのfull対照との比較と、Sample両Runtime/SDK v2 CoreCLRの主要経路を確認。約55〜63 WM_PAINT/秒を観測し、Colorを既定にした。[実測・未達・制約](p6-development-progress.md)を参照。完全診断とGPU確保量は維持し、長時間/Present/他Targetは未認証。

同日の「4つとも対応して」により、block受信・画像binary転送・static描画準備のcache・継続計測を追加した。約1分後の完全返信が4MiBを超える不具合も、全履歴と予算を保持して修正した。修正版の両Runtime/SDK v2 CoreCLRで完全Capture/別process復元とGC・メモリ推移を確認。[結果と次の改善](p6-development-progress.md)を参照。継続観測の表示は約58〜59回/秒で60未達、Present・無期限・他Targetは未認証。

同日の入力記録/Snapshot改善依頼で、private Tape hashの再利用、preview候補の軽量fork、全履歴差分とstrict境界での完全Save遅延構築を追加した。両RuntimeとSDK生成ゲームの主要経路を確認し、55秒Runner allocationは約75〜76%減。60回/秒表示とConsole/Colorの確保は未達・残課題。[結果と条件](p6-development-progress.md)を参照。日常確認は`eng/verify-preview-state.ps1`。
P6 W75〜W76には、ユーザー追加依頼による[新ゲームの開発操作・Reload統合の受入条件](../spec/p6-development-integration-acceptance.md)も適用する。Source `03c3186` でWindows両Runtime・実GPU・同Source CPU CIの主要経路を確認した。[追加統合の進捗と起動](p6-development-progress.md)を参照。追加の全保存監査・複製・ZIPは2026-10-02のユーザー指示で後回しにした。主要経路確認済みと、保存点の正式受入済みを区別する。

2026-10-01の追加依頼で[P6 W65〜W76](p6-progress.md)へ着手。[事前受入](../spec/p6-windows-acceptance.md)・[詳細補遺](../spec/p6-contract-details-v1.md)を凍結した。W29〜64の未達ゲートを残したWindows先行実装であり、全TargetのG7認証とは区別する。

1. 長期計画書の関連仕様とv1完成条件を確認する。
2. 週次計画の対象週・依存・受入条件を確認する。
3. 描画・Shader・開発環境は追加の長期設計とUE機能対応表、現在の実装進捗も確認する。
4. ユーザー依頼の範囲で作業し、実装・試験結果と計画上の予定を区別する。

## 元ファイル

- `C:\Users\tiger\Downloads\CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md`
- `C:\Users\tiger\Downloads\CSharp_LLM_First_Engine_Weekly_Plan_104w.md`
