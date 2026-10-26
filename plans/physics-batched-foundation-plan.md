# BEPU v2を参考にした物理基盤の再構成

2026-10-09のユーザー依頼。小さいmemoの追加を中心とした工程17は3案とも採用を見送った。ここからは、拘束と数値Bodyの所有、安定化、実行順、衝突生成の責務をまとめて再構成する。[数千Body計画](physics-large-world-plan.md)の追加工程18で、W40–47のJoint／決定性／Snapshot／最適化を具体化する。固定小数点の決定性を維持し、新しいSolverは別の数値契約として公開する。

2026-10-10の追加[工程19](physics-work-reduction-plan.md)は必要な処理回数・持続配置・実行単位へ進む。19.1は固定品質から1substep×8反復を受理、dense短窓平均Core12.474／Native18.217ms。公開既定4×8と旧Worldは維持、安定64Hz／制作移行は未達。[結果と残務](physics-large-world-progress.md)を最新とし、以下18の工程順は履歴と実装内訳として保持する。

工程19第一試行は19.3まで記録済み。Featureと配置の寿命分離、独立fresh最終Box検査の私有scratchを採用し、後者の同product dense平均Core14.097→12.070／Native18.304→17.398ms、割当約2.26→0.725MB/Tick。粗いworkerはcallback／割当を減らしたが密集時間の利益不足で見送り、productionは受理済み177sourceへbyte復元した。一般SIMD numerical batch・衝突／品質の一括処理、制作World／ECS移行と密集64Hzは残る。別窓／別productの時間を連結して倍率を作らない。

## 参照版と512の意味

公式参照はBEPUphysics v2のcommit [`c230dd1178d6f481d8b3f03c0f595f8ad910b725`](https://github.com/bepu/bepuphysics2/commit/c230dd1178d6f481d8b3f03c0f595f8ad910b725)（2026-09-19）。public source／docsをread-onlyで確認した。repository全体のclone、BEPUのBuild／実測は行っていない。参考にするのは処理構造であり、BEPUのfloat SIMD式を固定小数点へそのまま移すものではない。

|条件|512組RagdollDemo|RagdollTubeBenchmark|自前の比較入口|
|---|---|---|---|
|組数／Dynamic Body|512組／8192|32組／512|既存15骨を1／4組、15／60|
|関節と拘束|15接続／58 descriptor×512|15接続／58 descriptor×32|14 Joint×組数。limit内包|
|dt／反復|1/60、substep1、velocity8|1/60、substep1、velocity4|1/64、旧sub4×12＋position最大16、新sub4×8＋bias|
|thread|DemoのCPU数依存dispatcher|single thread|初回serial|
|形状|Capsule11／Box4／Sphere1、床Box|同じ16骨、床＋回転Compound筒|既存Recipeの15骨／同一作者条件|
|CPU／実測ms／active／接触数|公式sourceから未確認|公式sourceから未確認|今回の短窓の実観測を記録|

512組の根拠は[RagdollDemo](https://github.com/bepu/bepuphysics2/blob/c230dd1178d6f481d8b3f03c0f595f8ad910b725/Demos/Demos/RagdollDemo.cs)、32組のBenchmarkは[RagdollTubeBenchmark](https://github.com/bepu/bepuphysics2/blob/c230dd1178d6f481d8b3f03c0f595f8ad910b725/DemoBenchmarks/RagdollTubeBenchmark.cs)。デモは物理profilerであり、描画／ECS／host込みの60FPS認証ではない。形状、質量、接続除外、sleep、substep、品質が異なる測定の速度倍率を作らない。

## 基盤の差

|責務|BEPUの参照構造|既存実装と再構成|
|---|---|---|
|Body配置|数値BodyDynamicsはAoS、Collidable／Activityは別buffer。拘束からgather/scatter|ECS32slot参照pageとPhysicsのContactBodyは別。phaseごとのcolumns pack／Body再構築を永続数値ownerへ移す|
|拘束|TypeBatchのBodyReferences／Prestep／ImpulseをAoSoAで保持|接触／Ball／Hingeの数値行を型別に保持。metadata解決、mass／Jacobian準備と反復を分離|
|局所解法|contactとJointのbias／spring／softnessを速度Solverへ統合|新Solverは局所固定Q32行で一巡O(contact＋Joint)。別の位置投影／全Body応答配列を使わない|
|並列|Dynamic Bodyを共有しないbatch、型別SIMD bundle|旧結果完全一致の依存waveはdense64で最大幅7。新契約では安定greedy coloringで幅を作り、worker数非依存のbatch順にする|
|substep|衝突検出はTickごと、solver内のdepth更新|現sub4とposition反復からのContactsFor要求を整理。最初は各substep衝突判定を維持し、speculative候補＋新規接触保証後に頻度を減らす|
|所有／割当|BufferPool、persistent batchとactive set|accepted／candidateの二重数値owner、warm authorityとworkspaceを分離。失敗時は公開前ownerを保持|

Body全体をSoAと呼ぶのは参照実装に一致しない。[BodySet](https://github.com/bepu/bepuphysics2/blob/c230dd1178d6f481d8b3f03c0f595f8ad910b725/BepuPhysics/BodySet.cs)、[TypeBatch](https://github.com/bepu/bepuphysics2/blob/c230dd1178d6f481d8b3f03c0f595f8ad910b725/BepuPhysics/Constraints/TypeBatch.cs)、[BallSocket](https://github.com/bepu/bepuphysics2/blob/c230dd1178d6f481d8b3f03c0f595f8ad910b725/BepuPhysics/Constraints/BallSocket.cs)、[substepと古い接触の限界](https://github.com/bepu/bepuphysics2/blob/c230dd1178d6f481d8b3f03c0f595f8ad910b725/Documentation/Substepping.md)を照合する。

自前dense64のJointは0であり、全体行列投影を通らない。Joint付きposition Jobsは既存経路で拒否されるが、それをdense64の約49msの支配原因とは扱わない。旧stage12のphase割合は別凍結版の診断で、現版の割合へ転用しない。接触cacheのhitにも全入力照合が残る一方、ContactsFor要求すべてがfull Narrowphaseを実行するわけではない。Sessionの遅延保存／変更pose同期は実装済みで、毎Tickのfull Saveを未実装の原因として再提案しない。

## 実装順と受入

|順序|変更|その段階の完了条件|
|---:|---|---|
|18.1|永続数値Body二重owner、contact／Ball／Hinge局所row、bias／softness、warm、固定64Hz、完全Snapshotを実際のTickへ接続|新serial実行のCoreCLR／NativeAOT再実行とLoad suffix一致、失敗保持。fresh接触／Joint品質と短いTick費用を記録|
|18.2|Ball／Hinge局所block、Dynamic Body非競合の安定color＋typed bundle。Jobsとscratchをpersistent graphへ|1／2／4 workerで新backend完全一致、幅／仕事量とbarrier費用を実観測。大きいJoint Islandでも並列に動く|
|18.3|speculative AABB／contact margin、Tick内manifold、substep内のanchor／depth更新|高速／回転／接触入替の固定fixtureとエネルギーgateが通る。正常TickのSolver用Narrowphase1＋独立最終検査1へ減らし、証明不足の再試行を数える|
|18.3c（追加）|接触面共有2×2摩擦／ねじれと群単位Jobs|全法線点を保持し、worker／Load／Fork／面warmの完全一致、滑り／spin／stack／rest energy、同product Point→Surfaceの短窓を確認|
|18.3d（追加）|面内Body一度gather／局所Q32更新／末scatter、工程別診断|旧新完全Save153Tick、worker64Tick、Load／Fork112Step、static共有とfallback／失敗保持。両runtimeの同product比較で因果未確定・横ばいも記録|
|18.4a（第一段階）|Box型別prepared判定、clip／出力／contact buffer再利用|170同source両runtimeのkernel全field／完全Save89Tick／worker16／Load・Fork56一致、容量失敗保持。dense短窓平均改善・割当約68%減、rag別profile悪化も保持。scalar、cold Spec／一般bulk／SIMDは残る|
|18.4b（追加）|準備phaseのconjugate行列共有、幅16以下のrange＋finish Job融合|172同source両runtimeの全Save・統計162組／worker8／Load・Fork64一致、注入worker失敗とlate失敗の保持・drain・retry。dense準備削減、rag320→256／混在160→128Jobs。別profile／p95悪化も保持、密集64Hz未達|
|18.4c（追加）|Surface X/YのMakeRow対角kを直後の自己metricへ再利用|173同source両runtimeの全Save・全統計61Tick／worker8／Load・Fork24一致、fallback／softness0／回転／static／Point／late失敗retry。dense短窓平均36.613→34.358／57.269→56.368ms、Core別profile悪化保持。密集64Hz未達、次は接触／面warm昇順merge|
|18.4d（追加）|接触→面warmの辞書をcanonical昇順mergeへ置換して比較|試行完了・通常採用見送り。176同source両runtimeで全Save／全統計122比較／worker8／Load・Fork24、5遷移／失敗retry一致。Core dense38.056→65.650ms悪化・Native55.826→54.903ms、ragも悪化／profile逆方向。173sourceへbyte復元、小試作／原本保持・cache削除。次はBox SAT軸のFace clip再利用|
|18.4e（追加）|SAT正規化済み6軸を同pair Face clipへ再利用して比較|試行完了・通常採用見送り。174同source両runtimeで18pair＋Plane全field、37Tick全Save／全統計・worker8・Load／Fork16・失敗retry一致。dense平均Core34.205→36.120／Native55.121→54.675ms、両p95悪化・割当同量。173sourceへbyte復元、小試作／原本保持・cache削除|
|18.4|形状pair別のbulk Narrowphase、数値bundleのSIMD適性評価|Sphere／Capsule／Box混在の同入力品質、Core／AOT、scalar対照。固定Q32のoverflow／RNEを守る|
|18.5|active／sleep owner、安定handle／topology編集、大規模Jointと独立Island|8→32→128→256→512組を段階測定。全activeとsleep率を別記録、数値／保存容量だけで速度を保証しない|
|18.6|一般ECS／共有Ragdoll／Game／Lab／Console／SDK、Controller／CCD／他Joint移行|Physics＋ECSのatomic公開、途中保存とRestart、試遊fixed loopを接続。対応範囲別に旧入口から切替|

初回の公開入口は `Engine.Physics.Batched.BatchedRigidWorld`。容量8192 Body／32768 Jointは新backendの明示数値予算で、512組の実時間性能の受入ではない。既存Worldの4096 Body／64 Joint上限を黙って変えない。初回はserial、Sphere／Box／Capsule／PlaneとBallSocket／Hinge＋limit。fixed topologyで、Motor、CCD、Sleep、kinematic、Controller、Mesh／Hull／Compoundの移行は後続。

費用測定前の初回品質契約はfresh接触S/128（7.8125mm）、Joint anchor／axis／limit S/64（15.625mm／axis差約0.895°）をhard capとする。rest Planeの最小形状には接触S/1024（0.9765625mm）の別targetを固定する。旧接触S/2048とJointS/1024の精度採用と区別する。warm16／測定16Tickは短い局所費用であり、長期安定性、1秒の倒れ込み、512組、hostの60FPSとは区別する。検査に失敗したcaseの速度倍率を出さない。

性能確認は新しい公開probeをCore／Physicsの最小closureへ接続し、同product内の旧Worldと比較する。旧Worldは変更しない。保存／getter／hashは費用窓外、runtime・CPU・ISA・Body／Joint／接触・実サンプルを小さいreportへ残す。必要な確認後、今回の私有source mirror、Build、product、CLI cache、stdoutを削除し、成功と失敗の小集計／SHAを維持する。成功済みGPU／Console／全SDK suiteは繰り返さない。

18.1の初回はCore／Nativeの新7fixture224Tick、保存境界、全Tick完全保存trace一致と新旧各3短窓を通過した。[結果と残務](physics-large-world-progress.md#工程18bepuを参考にした基盤再構成)を参照する。1／4ragの費用が大きく減ったが、密集64の64Hzは両runtime未達。新scalar実験入口として保持し、Jobs／local block／speculative接触へ次工程を進める。512組・長期・energy・ECS／制作接続と旧厳密精度は未認証。

## 18.2／18.3aの実装

続く「局所ブロック解法と非競合Jobs、その後に衝突処理の再構成」に従い、Ball3／Hinge5の局所LDL、Dynamic Body非競合の固定colorとrange16のJobs、Tick包絡の型別候補pairを接続する。[v2公開契約](../spec/physics-batched-block-jobs-v2.md)を参照する。ScalarRows／Canonical／FullSubstepsの対照を明示modeとして保持し、v1保存は旧算法で再開・再保存する。

衝突の初回再構成は18.3aとする。32m/sのdrift上限とprimitive外接球から保守的候補をTick一回構築し、各substepに現在root bounds包含を検査して同じNarrowphaseを実行する。sub4のBroadphase構築は最終独立検査を含め5→2、Narrowphaseは5を維持する。旧接触を使い続ける方式に進む前に、新規pair／回転／入替の一致と失敗保持を確認する。18.3全体のpersistent manifold／speculative contactとNarrowphase一回化は引き続き次工程であり、18.4のbulk Narrowphase／SIMDと混同しない。

今回の受入は独立BigInteger局所oracle、同設定のColored逐次と1／2／4worker完全保存、Full／Swept経路一致、Load／Fork／旧v1／拒否保持、短いrest energyとfresh geometry。同source Core／Nativeの全trace照合後、段階別にScalar→block→Colored逐次→Jobs→Sweptの短窓を一回ずつ測る。異なる色順の軌道完全一致は要求しないが、品質gateは同じに保つ。計測で悪化したmodeも結果に残し、既定や性能達成の表現へ反映する。

159同sourceのCore／Nativeで全受入と各10Cost cellはpassed。[18.2／18.3aの結果](physics-large-world-progress.md)に短窓の悪化も保存した。新構成4rag平均5.834／7.664ms、dense53.175／83.680msで64Hz未達。Colored／Sweptをopt-inとして保持し、旧Worldは切り替えない。今回private cacheを整理して正式記録へ残す。18.3全体と18.4以降の完了とは区別する。

## 18.3b：Tick初回Narrowphaseと接触モデル更新

「Narrowphase一回化」に従い、明示SpeculativeManifoldを追加する。[v3契約](../spec/physics-batched-manifold-v3.md)に初回witness、substepの別々の腕・符号付き間隔、離隔の−gap/h、速度／回転／接線guard、全状態を戻したSwept再試行、v1／v2保存保持を定義する。通常はSolver1＋独立最終品質1の合計2回であり、最終検査を削除して一回と表示しない。

初回案の広いmarginはCoreの4ragを悪化させたため、条件付き速度headroomと角速度予測を絞り、Body AABB下限の初回再利用を追加する。再試行は両案で維持し、品質boundを変えない。結果は[18.3bの進捗](physics-large-world-progress.md)に記録する。通常採用は費用と品質を区別して判断し、一般CCD・小形状のfeature維持・長期energy・512組・ECS制作入口の完成としない。次は18.4のcold距離／型別bulk Narrowphaseで、成功した今回の確認を再実行せず新しい変更に必要な確認を行う。

## 18.3c：接触面共有摩擦と群単位Jobs（追加）

2026-10-10の追加依頼に従い、18.4の前に[面Solver v4](../spec/physics-batched-surface-friction-v4.md)を実装した。全Feature法線を残し、exact-normal面で接線2方向とねじれを共有する。連立2×2、円の保守投影、離隔除外、面warmの所有・v4、面単位の非競合Jobsへ接続する。近特異行列のfallbackは円のcoordinate幅で逐次解き、energy増加反例を除いた。

165同sourceのCore／Nativeで512serial／960worker比較・240Load／Fork suffix・旧codec／拒否保持と全verify report bytesが一致した。同product・両Swept／Colored Jobs4のdense64平均54.102→37.980／83.968→64.653ms、約30%／23%減。既定PointRowsを維持し、64Hz未達・rag4 Native平均微悪化・割当微増も[進捗](physics-large-world-progress.md)に保持する。次は18.4のcold距離と型別bulkで、18.3bとの性能倍率合算・未測定のphase支配原因の断定をしない。

## 18.3d：面内Bodyアクセスの集約（追加）

2026-10-10の「つぎよろ」で[面Bodyアクセス契約](../spec/physics-surface-body-access-v1.md)を実装した。A/Bを一度取得し、同じQ32行順で局所更新、成功後Dynamicだけ書き戻す。168同sourceのCore／Nativeで旧新完全Save153Tick／追加worker64Tick／Load・Fork112Stepと全verify bytesが一致。Core主窓dense42.235→37.394ms、Native63.146→63.308msで横ばい。別profileではSolver改善を裏付けず、構造改善としてSurface実験内に保持する。衝突生成・拘束準備・独立fresh検査の合計費用が大きいため、次は予定18.4のBox bulk／出力再利用。詳細・失敗fixture修正・全原本・整理は[進捗](physics-large-world-progress.md)へ。既定Point／旧World／制作入口を切り替えず、成功した差分確認を反復しない。

## 18.4a：Box型別処理と出力再利用（第一段階）

2026-10-10の「つぎよろしく」で[Box workspace契約](../spec/physics-box-bulk-workspace-v1.md)を実装した。phaseで現在Box行列／raw軸を一度準備し、従来と同じSAT／clip／Planeを私有workspaceへ出力する。Worldも接触bufferを実件数Spanで同期Prepareへ渡す。170同sourceのCore／Nativeで234pair／48Plane／Geometry4組合せの全接触field、89Tick完全Save、worker16、Load／Fork56Step、容量とlate失敗保持が一致。両verify全bytesも一致した。

同product短窓のdense64平均は42.649→35.536／66.499→60.958ms、割当約68%減。Core中央値は約5.3%減で平均倍率を一般化せず、rag4の別profile悪化を保持する。完全一致と密集割当削減として実験Swept内で採用し、既定Point／旧World／制作入口を維持する。次は拘束準備とJobs同期費用の共有・削減候補。edge BigInteger、Speculative初回cold距離、一般形状bulk／SIMDは残り、18.4全体／64Hz／512の完了ではない。結果と私有cache整理は[進捗](physics-large-world-progress.md)へ記録し、成功した今回のsuiteを反復しない。

## 18.4b：準備の局所行列共有と単一range Jobs融合（追加）

2026-10-10の「つぎよろ」で[準備／Jobs契約](../spec/physics-preparation-jobs-v1.md)を実装した。接触点／面centroidのconjugate行列をBody別にlazy共有し、phaseごとに破棄して同じQ32 Transformを行う。既存の全色・全反復一graphは維持し、幅16以下のrange＋finishだけ一callbackへ融合。wide並列、canonical例外選択、旧node予算、drainと候補保持を維持する。

172同source Core／Nativeの完全Save・統計162組、worker8Tick、Load／Fork64Step、注入worker失敗／late失敗・再試行と全verify bytes一致。dense別profile準備は旧→共有9.292→6.781／17.293→12.842ms、rag320→256／混在160→128Jobs。主窓新dense36.090／57.903msで64Hz未達。rag別profile・Native p95悪化とdense観測最大／末尾992Jobs維持も記録し、普遍的倍率・純同期利益へ読み替えない。実験Batched内の完全一致・準備重複とnode／割当削減として採用する。次は面の対角応答再利用、cold Spec／一般bulk／SIMD／activeとECS制作移行は後続。[結果と今回のcache整理](physics-large-world-progress.md)を参照し、成功した限定確認を反復しない。

## 18.4c：面の対角応答再利用（追加）

2026-10-10の「つぎよろ」で[対角応答契約](../spec/physics-surface-metric-reuse-v1.md)を実装。MakeRowの同じ左結合Q32のpre-softness kをX/Yから返し、元位置のXX／YYへ使う。scalar逆数とXY／YX、fallback、数値順と全公開状態は維持。173同source Core／Nativeの全Save・全統計61Tick／worker8／Load・Fork24、coordinatefallback16・Spec再試行1、旧新late失敗保持／drain／retryと全verify bytes一致。

dense短窓平均36.613→34.358／57.269→56.368ms、Core別profileの全体／準備悪化、rag Core中央値／Native profileと割当微増を[進捗](physics-large-world-progress.md)へ保持した。完全一致と自己metric重複削減、主窓の小さい改善として実験Batched内に採用、密集64Hz未達。次は接触warmの辞書再構築／lookupを昇順cursor mergeへ、その後に面warmへ適用する。cold Spec／一般bulk／SIMD／active／ECS制作移行は別残務。成功した今回の限定検査を反復しない。

## 18.4d：接触と面warmの昇順照合試作・通常採用見送り

2026-10-10の「よろしく」で[試作契約](../spec/physics-warm-merge-v1.md)を確認した。昇順warmの独立cursorによりDictionary再構築／lookupを省き、数値・採用条件・v4／全統計を維持。176同source両runtimeで3構成の全Save・全統計122比較、worker8、Load／Fork24、非ゼロ再利用を含む5遷移・失敗drain／retryと全verify bytes一致。

whole Tickの速度は安定せず、dense旧→両mergeの主窓はCore38.056→65.650ms悪化、Native55.826→54.903ms。ragも悪化、別profileは逆方向で照合だけの寄与を分離できないため、両候補とも通常採用を見送った。小さい再現patch／3sourceと悪化原本を残し、productionは前回受理済み173source／6903464へbyte一致で復元した。約175MBの私有cache／不要ログを削除、成功済みsuiteを繰り返さない。次はBox SATの正規化済み6軸を同pair Face clipへ再利用する一件。BigInteger edgeはwider整数／条件fallbackが必要で別工程、密集64Hz・active／ECS制作移行は残る。

## 18.4e：Box SAT軸のFace clip再利用試作・通常採用見送り

2026-10-10の「よろしく」「続きを」で[軸再利用契約](../spec/physics-box-face-axes-v1.md)を試した。元SAT位置で正規化後・canonical化前の6軸を私有slotに記録し、同pairのreference A/Bのclipへ使う。174同source両Runtimeの18pair＋Plane全接触field、37Tick完全Save／全統計・worker8・Load／Fork16、実面処理後の失敗保持／drain／retryと全verify bytes一致。公開状態・品質boundを維持した。

dense主窓の旧→再利用は平均Core34.205→36.120ms、Native55.121→54.675msで、両p95は悪化・割当同量。別profileのCollision11.077→10.426／19.293→18.423msと実43,988sideの重複Normalize除去を保持するが、安定whole Tick改善不足で通常採用を見送った。ragの主窓は対象side0で効果に含めない。小試作patch＋1source／原本を残し、production173sourceへbyte復元・private cache削除、成功suiteを反復しない。次候補は衝突専用RoundRatio(Int128)の商・剰余一回化。JIT既存統合と速度は未確認、密集64Hz・active／ECS制作移行は残る。
