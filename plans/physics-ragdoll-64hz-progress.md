# 混在ラグドールの64Hz性能改善

2026-10-08。開始点`be02071`、物理用`codex/physics-controller-next`。共有Worldの15骨／14Joint／Dynamic Box3個について、旧modeの結果を完全一致で高速化する工程と、誤差上限と決定性を守る明示Converged Solverの追加を進める。[公開契約と確認手順](../spec/physics-ragdoll-64hz-v1.md)。長期計画の8／9章、W46の最適化とraw回帰、W47の代表Scenarioに対応する。テスト制作向けの性能工程であり、出荷受入ではない。

## 維持する条件

- 受理済み`RAGECS01`を使用する。通常窓はTick64、接触集中窓は新modeのTick112。15骨／14Joint／3箱／Plane、重力−2m/s²、摩擦1/2、隣接Jointのcollision exclusionを変更しない。
- 固定Tickは1/64秒、4 substep、速度12反復。旧明示Joint位置modeは64反復／substep、新Converged modeは64を上限に現在残差を証明した完全反復後だけ終了できる。Slop、残差、深い重なり、角速度、Joint limit／motorとchecked overflowの検査を緩めない。
- 完全な物理／ECS保存とwarm状態、allocator、RNG、pending FIFO、イベントの固定順を維持する。Gameの時計／Score／command値を含むwrapperと、数値pairの比較範囲を区別する。

## 旧modeのexact結果を保つ削減

|対象|変更と成功条件|
|---|---|
|Joint projection|受理済みBall／Hingeの最小行数が32を超える通常位置phaseで、必ずfallbackするprojection構築を省く。CCD・高度Jointの元経路を保持|
|Frame／angular mass|同一Quaternionの行列をFrame内で再利用し、同じt／uの成功したangular responseを再利用。固定小数点の演算・検査順を維持|
|Gaussian solve|3×4 heap配列を12要素のstackallocへ変更。pivot tie、swap、非自明な除算／消去の順とnearest-evenを維持。非zero pivotのx/x=One、factor−factor=Zero、zero factor行のidentity演算を省略|
|速度phase|姿勢／定義が固定された通常12反復内でFrame・point／plane／axial metricを遅延準備。v／L、lambda、motor→limitの処理と検査は毎row継続|
|位置phase|Jointと接触の反復全体が成功した完全入力→出力を、最大4件のphase内receiptへ保持。成功miss時だけinput／output arrayを遅延確保。PoseFingerprintは候補を外すだけで、再利用には全Body raw比較が必要。無変更と短い整数丸めcycleも同じ結果を再生|
|Body検査|通常Ball／Hinge位置phase内で、同一の全Body状態とGeometry参照に対する成功検査をID別に保持。角速度検査済みのstrict成功はlenientに利用でき、逆方向は再検査|
|Core除算／sqrt|`Int128.DivRem`で同じ商と剰余を同時取得。UInt128の整数Newtonでfloor rootを求め、従来と同じnearest rounding／Int64 overflowを実行|
|Capsule幾何|contact midpointをInt128のexact nearest-evenへ変更。有理parameterをGCD前にclamp／endpoint選択し、内部fractionは従来どおり約分。exact dotはInt128成功時を使い、prefix overflowでは従来のBigIntegerへ戻す|
|Plane／Bounds準備|同一Planeの成功したunit normal／offsetを単entryで保持。Geometryのexact Quaternion→matrix成功memoをBoundsにも使い、同じmatrixをprimitive boundsへ渡す|
|Session保存|完全pairを検査・encodeして受理した時点のcanonical bytesを私有保持。Saveは独立copy、Forkは変更されない受理済みbytesを共有。候補成功前の公開と外部Loadの検査省略をしない|

phase内scopeとreceiptは保存authorityへ含めず、phase終了で破棄する。Body receiptはThreadStaticの所有scopeで、終了時に旧scopeへ戻す。Geometry／Planeの単entryは同一のimmutable入力に対する純粋な成功計算だけを保持する。位置再利用は通常のnoActivity／noMesh／noCCDと受理済みBall／Hingeに限定する。Sleep、Mesh、CCD、高度Joint、別Targetの性能をこの結果から認証しない。

位置receiptを32件へ拡げても、同じ10 Tickの再生回数1,457／2,560は増えなかったため、採用上限を4件へ戻した。遅延arrayとPoseFingerprintによる候補排除は採用する。

## 旧modeの短い同一条件比較

Tick64から無入力で65〜66をwarm、67〜74の8 Tickを計測する。Windows CoreCLR Release、短い比較processだけtiered compilationを0とする。raw routeのphase timingは明示有効、Session／Game routeは通常transactionを含む。Save・event encode／hash・disk・GPUは計測区間の外。表は中央値msで、異なる改修段階の短い結果を長期安定性と扱わない。

|原本|Raw World|共有ECS Session|Game Step|
|---|---:|---:|---:|
|[legacy-v1](../artifacts/ragdoll-64hz/legacy-v1/report.json)|99.57760|102.38735|103.15825|
|[prepared-v1](../artifacts/ragdoll-64hz/prepared-v1/report.json)|73.31170|75.21330|76.71090|
|[v7時点の旧準備切替、逐次](../artifacts/ragdoll-64hz/legacy-final/report.json)|99.26160|105.35170|114.44185|
|[v7時点のexact改善、逐次](../artifacts/ragdoll-64hz/current-final/report.json)|38.50425|40.90830|39.91235|
|[v7時点の旧準備切替、4worker](../artifacts/ragdoll-64hz/legacy-final/report.json)|128.98100|109.47310|110.70535|
|[v7時点のexact改善、4worker](../artifacts/ragdoll-64hz/current-final/report.json)|38.64905|38.52005|48.03055|

各reportはpassedで、同じ受理済み旧mode baselineの各Tickのpair／eventsと照合した。Gameのevent出力は取得できないため比較していない。v7 A/Bは各175確認。共有Sessionは逐次105.35170→40.90830、4worker109.47310→38.52005msとなった。4worker Gameは改善後48.03055ms／最大91.04660msで、全layerのworker改善や最大値の安定を主張しない。

途中段階v2〜v6の結果は[compact history](../artifacts/ragdoll-64hz/history.json)へ集約する。v2のSession60.75420、v3の52.52835、v4の44.94150、v6逐次40.02010／4worker38.53420msは途中観測として保持する。v4のraw／Session／Gameの8 Tick割当は94,414,296／116,453,832／118,418,144 bytes。位置phase平均36.89604msのJoint17.93860／geometry14.36803／correction4.32059msは平均なので、表の全Step中央値へ加算しない。

v6は175確認passed。8 Tickのraw／Session／Game割当は逐次92,487,480／114,509,024／116,473,496 bytes、4worker93,475,360／115,625,792／117,591,936 bytes。再生回数は両構成1,457／2,560。workerの数ms差は短い代表窓の観測で、一般Joint位置並列化や長期安定改善を示すものではない。

`legacy-v1`は初回の完全旧Physics処理との比較である。後期の同Product Legacy切替でもCore DivRemとSession canonical bytesは現在処理のままであり、純`be02071` binaryの時間とは分けて読む。v7測定時のSample全DLL identityを独立採取していないため、上表を最終製品の完全旧処理との性能比率として扱わない。最終製品の旧互換性は下記の保存／event照合で確認する。

[最終独立数値oracle](../artifacts/ragdoll-64hz/numeric/report.json)はproduct891、division854、matrix190、vector2,716、root567、projection192、想定overflow1,441を確認した。BigInteger参照の商／nearest-evenと独立square比較のrootを使う。旧modeの[全混在CPU suite](../artifacts/ragdoll-64hz/full-mixed/report.json)は446確認passed。一般物理品質や他CPUの証明と区別する。

旧modeの通常tiered compilationによる全混在suiteでは、共有Session中央値は逐次30.78765／4worker27.27175ms、最大40.74200／31.77920ms。表の固定JIT・短いTick67〜74窓とは条件が異なる。両結果の改善率を合算しない。

64Hzの1 Tick予算は**15.625ms**。旧modeは固定JIT・通常tieredのどちらでも共有Session中央値が予算を超え、目標未達。v7はsqrtの整数入力が`[Scale²−Scale+1, Scale²+Scale]`内ならnearest rootがexactにScaleと確定するintervalを採用したもので、近似値や許容値を変えていない。最大値／長期窓、描画やIPCを含む試遊、任意rig／複数ragdollの達成も未確認。

## 明示Converged Solverの追加

ユーザー選択「誤差上限と決定性を守る新しいSolverも追加する」に従い、前半の旧mode完全一致改善を保持したまま新modeを追加する。`WithConvergedJointPosition64()`／`ConvergedJointPosition64Enabled`でTick0に明示選択し、`PHYJP642`へ保存する。旧`PHYJP641`とdefault bytesは維持する。新modeも既存`DiscreteJointPosition64Enabled`をtrueにし、Ball／Hinge・primitive discrete限定のprofileとController制約を継承する。

採用した新位置phaseはprojection blockを使わないJoint ID正順の逐次PGS、完全Joint＋接触反復、joint-first current-contact certificateから構成する。完全反復後に最初のJoint不合格で停止判定をfalseとし、全Joint合格時だけfreshな全接触を照合する。成功時は全Jointと全current contactsが必須。既存のanchor／axis Scale/1024、limit Scale/512、接触残差上限を満たした場合だけ終了し、64反復の上限と最後の拒否検査を保持する。固定少数反復や許容値緩和で性能を達成した扱いにしない。

新modeと旧modeのraw hash一致は要求しない。同じ新mode内の逐次／Jobs、Save／Load／再開、ECS失敗時の元pair／RNG／allocator／FIFO保持を確認する。`LastConvergedPositionIterationCount`は直近成功Tickの4phase合計4〜256で、非保存の診断値。一般Joint DAG並列化はread-only提案段階で、実装／測定済みではない。

公開制作入口は`RagdollMixedScene.Create(converged: true)`、`new RagdollGame(mixed: true, converged: true)`。Profileは`physics-ragdoll-mixed-converged-v1`、Inspectからmodeを確認できる。Fork／Resetは選択を維持し、instance Loadは異なるmodeを拒否する。Game／ECS／Bridge／Labの外側schemaは変更せずnested Worldにmodeを記録する。workerはcaller-owned実行資源として保存から分離する。

Labは`--ragdoll-mixed-converged-only`／`--show-ragdoll-mixed-converged`、Console runnerは`--game-profile ragdoll-mixed-converged`を明示して起動できる。旧ragdoll／mixedの既定選択を変えていない。新modeの可視GPU／Console試遊は今回実行していない。

## 最終製品のCPU結果

[accepted-converged](../artifacts/ragdoll-64hz/accepted-converged/report.json)は581確認passed。同modeの逐次／4worker・Save／Load／resumeのstate／event一致と失敗時の元状態保持を確認した。128 Tickの位置反復合計は1,886、1 Tick最大99（4phase合計、上限256）。全Joint／接触の既存残差上限を維持している。

通常tiered compilationの共有Session計測は以下のとおり。短窓は新modeのTick64から2warm＋8timed。96 Tick窓は最初の32 Scene TickをwarmとしてTick33〜128を計測し、逐次の後に4workerを同Tickで実行した。確認処理はTick間に入り、Save／hash／resume確認はStep計測の外。長期の連続試遊ではない。

|窓とworker|中央値ms|最大ms|p95 ms|15.625ms超|
|---|---:|---:|---:|---:|
|短窓・逐次|6.43160|7.40310|—|0/8|
|短窓・4worker|6.35540|7.42670|—|0/8|
|Tick33〜128・逐次|8.55140|41.49380|30.57520|25/96|
|Tick33〜128・4worker|8.37600|41.24340|31.46870|24/96|

短窓のStep内all-thread managed割当は8 Tick合計で逐次28,832,640／4worker29,848,696 bytes。96 Tick窓の割当は未計測。p95は原本の96値を昇順に並べたnearest-rank（0-based index 91）で、独立集計を[metrics](../artifacts/ragdoll-64hz/metrics-final.json)へ保存する。中央値だけを根拠に全Scene64Hz達成としない。

[late-cost-final](../artifacts/ragdoll-64hz/late-cost-final/report.json)は新modeの受理済みTick112を使用し、113〜114をwarm、115〜122をtimedとした固定JITの集中窓。raw／Session／Gameの各逐次／4worker、6routeで175確認passed、同modeの各Tick保存／eventsを照合した。raw逐次は中央値31.19720／最大38.02460ms。共有Sessionは逐次31.85450／最大36.17150、4worker32.03695／最大34.29730msで、64Hz予算を超える。

raw逐次の位置phase平均は20.55080ms、Joint7.93480／geometry8.45990／correction2.71680ms、速度phase平均5.72940ms。位置内訳の差分にはcertificateと観測外の付随処理が含まれる。これらは平均・重なる部分計測なのでStep中央値へ追加加算しない。次の性能作業は、この集中窓のJoint／接触連成解決を対象とする。

[compatibility-final](../artifacts/ragdoll-64hz/compatibility-final/report.json)は旧mode446確認passed。元baselineの128 Tickのstate／event hashと3checkpointの全bytesが一致した。通常tieredの旧mode短窓は逐次26.14240／最大28.21860、4worker26.33125／最大27.48750ms。新modeは別profile・別trajectoryなので、約6.4msとの比率をpure solver改善率と扱わない。[比較照合](../artifacts/ragdoll-64hz/comparison.json)へ旧互換・代表kernel・失敗保持を記録する。

ID方向の交互sweepは合計2,546／最大152反復、ピーク約205／212ms、SOR150は合計2,185／最大206反復、ピーク約84／87msへ悪化したため不採用。候補の診断はcompact historyへ残し、最終sourceから除去した。採用modeは正順PGSとjoint-first certificateである。

Lab／ConsoleのRelease buildは警告0／error0。新mode可視Lab／Consoleの短い試遊、描画／IPC込みの64Hz、長期運用は未確認。通常短窓は予算内、集中窓は未達という結果を区別する。

最終証拠は[Source](../artifacts/ragdoll-64hz/source-final.json)、[Sample Product](../artifacts/ragdoll-64hz/products-final-sample.json)、[Lab／Console Product](../artifacts/ragdoll-64hz/products-final-frontends.json)、[comparison](../artifacts/ragdoll-64hz/comparison.json)、[history](../artifacts/ragdoll-64hz/history.json)、[cleanup](../artifacts/ragdoll-64hz/cleanup.json)、[completion](../artifacts/ragdoll-64hz/completion.json)へまとめる。最終Productの照合範囲と途中A/Bの条件を分けて読む。

## 必要な確認と残作業

2026-10-08の後続[混在試用確認](physics-mixed-trial-progress.md)で、ここで未実行としていた新mode可視Lab／Consoleと固定時間Playの短いVulkan確認を実施した。Lab20操作／18frame、Console20確認passed、保存／cold Restart／mode保持・正常回収を確認した。以下の未実行という記述は本工程時点の履歴。接触集中の高速化・長期64Hzは引き続き未達。

最終Lab CPUは[newmode](../artifacts/ragdoll-64hz/lab-converged-final/report.json)／[旧mode](../artifacts/ragdoll-64hz/lab-compatibility-final/report.json)各10確認passed。旧Lab終端保存も前工程の原本と全bytes一致。Sample／Lab／ConsoleのRelease Buildは警告0・error0。新modeの可視確認は未実行で、CPUの保存・候補失敗保持と分ける。

[verify-ragdoll-64hz.ps1](../eng/verify-ragdoll-64hz.ps1)は、明示した受理済みcheckpointと同mode baseline reportから短い旧準備／現在準備の比較と独立数値確認を行う。通常はTick64を使い、続く10 Tickの同mode hashがあればTick112等にも対応する。既定は逐次、`-Workers 4`だけ逐次に4workerの同条件経路を追加する。`-FullMixed`だけ全混在CPU suiteを追加し、短窓に固定したtiered compilationをcallerの値へ戻す。`-FullMixed -Converged`だけ全混在suiteを新modeで選択する。短窓のmidpointを変換するflagではない。helperは構文確認済み、helper全体を最終実行した証拠とは扱わない。GPU／Lab／Console／CIは自動実行しない。

残作業は、Jointと接触が連成する集中窓の高速化と、新mode可視Lab／Consoleの短い試遊。最適化は受理済みTick112と同modeのhash suffixへ照合し、残差上限と失敗時保持を維持する。任意rig／複数ragdoll、長期64Hz、NativeAOT／ARM64／他Targetの性能は別工程。成功済みの旧制作UI確認は、今回の数値変更に関わる理由がなければ反復しない。今回のbuild／obj／CLIと途中候補の生成物は範囲・reparseを確認して138,098,670 bytes削除した。途中reportはcompact historyへ集約し、受理済み新checkpoint、最終report、Source／Product照合と小さいcleanup記録を残した。共有依存cacheと前工程の原本を維持する。
