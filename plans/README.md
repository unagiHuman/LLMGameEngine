# 計画書の索引

2026-10-13のCloud米の[局所更新・探索並列の検証](physics-rice-local-parallel-progress.md)／[契約](../spec/physics-rice-local-parallel-v1.md)：二案を実装し保存・再開・品質と全公開work一致を確認したが通常採用見送り。局所案はcommon変更で全域fallbackが約94〜100%、box省略46.44／0Body/Tick。探索並列2／4workerは結果cell48→16bytesのv2も含む全8窓でCurrentDiscoveryが約7.6〜28.1%悪化。初期化費・同期・割当・ばらつきを保持、sourceを復元できる[patch](../prototypes/physics-rice-local-parallel-candidates/README.md)を保存。通常214C#／7設定はb528705と同一、64Hz未達。次はcommonに依存する全域予測と密集接触の逐次依存を再検討する。以下は各時点の履歴。

2026-10-12のCloud米kernel：[最新進捗](physics-rice-kernel-progress.md)／[契約](../spec/physics-rice-kernel-v1.md)。closest-point投影を範囲限定Int64へ絞り、端点では除算を省略。Step／接触列・候補列等の6methodを最初から最適化tierでコンパイルする。最終214source／7設定、projection149case、Default二W09＋旧CCD／TierOff二W09の全Save29・全公開work42／17／7と自己Replay／Load、fresh160再開／拒否保持が一致。Default平均24.510→21.410ms／34.871→31.143ms（12.65%／10.69%減）だが、二回目median・最大・超過は悪化し新45/64Tickが予算超過、64Hz未達・全Step利益未確定。TierOffはprocess全体の別診断で新16.688／20.001ms、二回目は微増・28/64超過。R2Rと接線zero算術は見送り、全原本とpatch保持。global PGO／GC／affinityは変更せず、cold費・指定methodのdynamic PGO制限とchild JITを明記。次は現在探索・速度解決・Coverageと保守的な時間分割の恒常処理量。Linux managed CPU限定、製品hashと条件は専用進捗へ。以下は各時点の履歴。

2026-10-12のCloud米の変更範囲最適化：[最新進捗](physics-rice-range-progress.md)／[契約](../spec/physics-rice-range-v1.md)。支持の局所速度比較を31,000→255／26,000→218Bodyへ絞り、Order→Supportで15,688／14,640行の再走査を共有。球CCD族の接線を144→112bytesへ縮め、追加bitmapを含む固定payloadを約1.996MiB削減した。最終213source／7設定、全Save／29統計・既存workと新支持6項の自己Replay32／Load16、focused・旧CCD・fresh160再開／拒否保持は一致。最終平均37.901→36.299ms／24.989→26.150msで二回目は悪化、新側52/64Tickが予算超過で64Hz未達・速度利益未確定。現在位置cache・木SIMD二案は対象phaseの利益未確認で通常採用せずpatchと全原本を保持した。同DLL traceのJIT14/64窓・測定GC0は尾の診断で、通常速度へ混ぜない。次はwarmup／ReadyToRun／NativeAOT等でJITの尾と恒常物理負荷を分ける。Linux managed CPU限定、製品hashと詳細は専用進捗へ。以下は各時点の履歴。

2026-10-11のCloud米予測共有：[最新進捗](physics-rice-current-prediction-progress.md)／[契約](../spec/physics-rice-current-prediction-v1.md)。成功Coverageの予測を同じ試行の直後のCurrentDiscoveryへ共有し、初回54,000／二回目64,000Body分の再計算を省略。追加配列なしで丸め・checked順・候補／反復・warm／保存を維持し、全Save／29統計・既存work、各自Replay32／Load16の新Current2項、focused26＋Future16、旧CCD・fresh160再開／拒否保持が一致した。平均18.978→18.876ms／21.382→20.737msだが両窓p95・最大が悪化し、33/64Tickが15.625ms超過で64Hz未達。旧同一DLL対照約15.8%差も保持し全体速度利益は未確定。次は支持の全Body速度比較・copyを変更Bodyへ絞る案。Linux managed CPUの限定結果で、製品hash・原本は専用進捗へ。以下は前工程の履歴。

Cloud米の最新は[現在接触・行準備の再利用](physics-rice-preparation-progress.md)／[契約](../spec/physics-rice-preparation-v1.md)。endpoint allowance、成功済み距離平方、normal逆質量、摩擦2軸の速度差、支持topology、call共通dt divisorの6変更を実装。allowance加算91.01%／91.11%、支持edge準備9.89%／11.03%を省略し、全Save／29統計・既存workと各自Replay32／Load16の新7公開work一致、focused・旧CCD・fresh160の再開／拒否保持を確認した。初回normal準備量はprivate診断で別観測する。平均18.933→18.186ms／21.001→20.504ms、二回目p95と旧CCD平均の悪化も保持し、31/64Tickが予算超過で64Hz未達。旧同一DLL対照約15.8%差があり速度利益は未確定。丸め・checked順・候補／warm／反復と既存準備の失効寿命を維持するLinux managed CPUの限定結果で、以下は各時点の履歴。

2026-10-11：[米の知見から共通物理への反映](physics-engine-feedback-progress.md)／[契約](../spec/physics-engine-feedback-v1.md)。PhysicsMath／GrainRootのUInt64平方根hint＋整数確定を共有し、RigidFrictionの初回対角Crossを一接触あたり4回削減。公開API・丸め・checked例外・保存・反復を維持する限定実装。Linux focusedの平方根67,777／対角2,311caseと4World各32Tick・Load/Fork16、米Save／29統計・workの一致を確認。UInt64局所中央値約9%・同process摩擦32pair約14%短縮、初回摩擦悪化を保持し全World利益は未確定。新WorldProbeのfeedback-verify／feedback-cost／feedback-paired-cost、結果・製品hash・確認範囲は専用進捗へ。以下は履歴。

2026-10-11：[球形米の初期候補共有・Future集合走査](physics-rice-roster-progress.md)／[契約](../spec/physics-rice-roster-v1.md)。Adaptiveの終端grid共有と準備済みrank省略でFuture pair訪問39.38%／39.26%減。全Save／29統計・品質とFuturePairVisits／SubsetRosterVisits以外の既存workが一致、自己Replay32／Load16suffixは新workも一致。平均21.932→20.535ms／24.177→23.486ms、二回目p95悪化・42/64Tick予算超過を保持し64Hz未達。過去の同一DLL対照約15.8%差から速度利益は未確定。次は現在接触discoveryとnormal／friction／supportの更新範囲・二重準備削減。Linux CPUの限定結果、製品hash・新規160Tick／旧CCD／focused確認は専用進捗へ。GPU／Native／SDKは未認証。以下は履歴。

2026-10-11：[球形米の同位置retry幾何再利用](physics-rice-geometry-progress.md)／[契約](../spec/physics-rice-geometry-v1.md)。Adaptiveのpair gapと鍋discovery sample／lazy normalを再利用し、pair gap評価20.69%／26.23%減。最終stage3の非trace平均21.711→21.117ms／24.296→23.287ms、全Save／29統計・既存work・品質を維持し、各自Replay32／Load16suffixはGeometryWorkも一致。43/64Tickが予算超過、64Hz未達。同一DLL対照約15.8%差を保持し、全Step速度利益は未確定。次は初期grid／Future候補rosterの訪問量削減、refitは約0.04ms。最終製品・原本は専用進捗へ。以下は履歴。

2026-10-11：[球形米の予測共有・整数AABB SIMD](physics-rice-simd-progress.md)／[契約](../spec/physics-rice-simd-v1.md)。追加配列なしのpending共有とAdaptive限定AVX2。計測付きcollector局所中央値は約半減、全Save／29統計・品質・再開・拒否保持・旧CCD一致。全Step速度利益は未確定、44/64Tickが予算超過で64Hz未達。最終分布・悪化・同一DLL対照・192source／製品hashは専用進捗へ。以下は履歴。

2026-10-11：[球形米の候補証明・摩擦行走査](physics-rice-adaptive-frontier-progress.md)／[契約](../spec/physics-rice-adaptive-frontier-v1.md)。期限失効subsetとdense Future→guard集合再利用、dense最小期限再構築の融合、摩擦必要行／対称応答を実装。全Save／29統計・品質・Replay／Load・拒否保持・旧CCDが一致。平均6.48%／3.89%短縮、41/64Tickが予算超過で64Hz未達。最終分布・初期p95悪化・製品hash・残負荷は専用進捗へ。以下は履歴。

2026-10-11：[球形米の候補探索・支持行走査](physics-rice-adaptive-scan-progress.md)／[走査契約](../spec/physics-rice-adaptive-scan-v1.md)。Morton順AABB木・支持gateの変更世代とdense／sparse伝播を実装。leaf83〜85%／gate33〜36%減、全Save／29統計・品質・Replay／途中Load・旧CCD互換が一致。全Tickの速度利益は未確定、64Hz未達。最終時間・CPU時間・中間悪化とhashは専用進捗へ。次は候補証明／接触行準備の更新範囲。以下は履歴。

2026-10-11：[球形米の支持・衝突と時間分割の再構成](physics-rice-adaptive-progress.md)／[v9契約](../spec/physics-rice-sphere-adaptive-v9.md)。明示SphereAdaptive／W09で共通粗幅、Tick候補domain、衝突後の新行だけの準備を実装。あおり平均35.049→23.842ms／35.934→26.495ms、26〜32%短縮だが64Hz未達。品質・各自Replay／途中Load、adaptive27／sphere7、旧CCD厳密一致、新規1,000粒→288Tickを確認。次はdomain query・失効候補と支持scanの処理量削減。以下は各時点の履歴。

2026-10-11：[球形米の相対COM差・摩擦行準備の再利用](physics-rice-relative-com-progress.md)／[契約](../spec/physics-rice-relative-com-v1.md)／[同process比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)。固定SDKのLinux CPU入口を確認し、SphereCcdだけで重複計算を削減。全128paired TickのSave・整数29項、摩擦6,264case、CCD12／再開／拒否保持／侵入上限が一致。全Tick平均35.475→34.870ms／38.009→37.837ms、短窓の限定改善で64Hzは未達。次はCandidateCoverage／Velocityの処理量を調べる。以下の引継ぎ時点と旧Windows値は履歴。

2026-10-11：[物理セッションのCodex Cloud引継ぎ](physics-codex-cloud-handoff.md)。全ローカル開発を統合したmainから、球形米1,000粒・64Hzへ向けたCPU開発を再開する。最新約22.5ms/Tick、次は接触探索の相対COM差の共有。最小確認、Linuxの未実行コマンド案、固定小数点／保存／品質契約、ローカルだけにある製品と記録、開始指示をまとめた。

2026-10-11：[白波の細部・内部陰影→岸への着水泡](ocean-whitewater-shore-progress.md)／[制作仕様](../spec/ocean-whitewater-shore-v1.md)。孔・密度と同Sun／Skyの局所cavity応答を調整後、wet出生源の岸側fadeを1.8〜3m／patch後1.5〜2.3秒へ広げた。24Pass／4History・Engine19製品再利用、v4実1080p共有480／Camera479・通常転送0・回収。[8秒実録画](../artifacts/ocean-whitewater-shore/recording-v4/preview.gif)。GPU22.490ms、白い面・筋と参考品質／安定60は残務。公開v5の旧モードliteral復元と8Present確認はv4実測から分ける。次はfolded surface metricの細部→岸泡の自然な分裂・薄層輪郭。以下は履歴。

2026-10-11：[不規則な波頭崩れと着水泡](ocean-crest-breakup-progress.md)／[公開C#制作仕様](../spec/ocean-crest-breakup-v1.md)。同packetの四区間で高さ・lip・fresh泡を下げ、薄wetのImpact出生と岸向きflowを既存Historyへ接続。最終stage-v3／coastsun-v2、Engine19製品再利用、24Pass／4History、実1080p共有480／Camera479・通常転送0・回収。[8秒実録画](../artifacts/ocean-crest-breakup/recording-v2/preview.gif)。不要式を省きGPU26.043→22.412ms、代表4画面RGBA一致。旧rollより費用は増え、白い面・筋と着水泡の広がり、参考品質・安定60は残務。次は白波の細部／内部陰影→岸へ広がる泡。以下は履歴。

2026-10-11：[波頭の肩・内側lipと泡座標](ocean-crest-roll-progress.md)／[公開C#制作仕様](../spec/ocean-crest-roll-v1.md)。Continuous＋CoastalParametric＋Virtualの同海面でY/Z別C2断面とfresh rest座標を実装。4game入力変更／Engine19製品再利用、新4群CPU・実1080p共有480／Camera479・通常転送0・回収、24Pass／4History維持。[8秒実録画](../artifacts/ocean-crest-roll/recording-v1/preview.gif)。GPU20.006ms／Draw30.059ms・memory同量、初回407.928秒・安定60未達。肩は丸くなったが正面の白い面／筋・内部遮蔽と自然な破断は残り参考画質未受理。次は輪郭破断と着水泡。以下は履歴。

2026-10-11の[連続波頭の制作結果](ocean-continuous-crest-progress.md)／[公開C#制作契約](../spec/ocean-continuous-crest-v1.md)。Continuous＋CoastalParametric＋Virtualで分節白波を同frame GPU海面へ置換。最終stage-v9、実1080p／共有480Present・Camera479・通常転送0・回収、24Pass／4Historyを維持。[8秒の実録画](../artifacts/ocean-continuous-crest/recording-v9/preview.gif)。GPU19.874ms／Draw31.790ms・安定60未達。薄い面と縦筋が残り参考画質は未受理。次は厚み・内側の巻き込み・自然破断・着水泡。以下は履歴。

2026-10-11、10.99後の[局所白波の前傾・落下試作](ocean-breaking-crest-progress.md)／[公開C#契約](../spec/ocean-breaking-crest-v1.md)。`-SurfPacket Breaking`は固定curl32断面＋48小片を同packet clockで動かす。最終stage-v7、Engine19製品再利用・24Pass／4History、実1080p共有900／Camera899・通常転送0・全回収。[15秒実録画](../artifacts/ocean-breaking-crest/recording-v7/preview.gif)。白い前傾・落下は出たが硬い分節が残り、白波工程全体の画質は未受理。GPU21.074ms／Draw34.469ms・安定60未達。次は連続した波頭Geometry・同frame実波面接続と80姿勢のCPU費用削減。以下は履歴。

海の現在の制作単位は10.99の[泡の輪郭・立体感と砂浜へ残る尾部](ocean-surf-foam-finish-progress.md)／[制作契約](../spec/ocean-surf-foam-finish-v1.md)。同じ波頭へ6 lobeと16cm roller、保存泡のwet residueを接続。実1080p共有900・2周期・通常転送0・回収、24Pass／4History・Engine19製品再利用。GPU22.019msで安定60未達。粗い格子の筋・平らな泡片・自然な巻き崩れは残る。初回10.98は[沿岸波と同じ泡帯](ocean-surf-packet-progress.md)、実録画・原本・再現は各進捗へ。

10.97：[太陽反射の角度接続と解析bridge](ocean-solar-glint-quality-progress.md)／[制作契約](../spec/ocean-solar-glint-quality-v1.md)。近／遠SunだけF(V.H)/F(N.V)で補正し、Reference CameraLodの共通8modeへ3.2m／同4%波を接続。旧Sun・他格子のbandとPSFを保持、24Pass／4History・Engine19製品再利用。最終stage-v3、実1080p共有720／Camera719・通常転送0・回収。GPU18.686368ms／Draw22.8695ms・native同量、安定60未達。遠景白帯は弱まるが近景の白い峰／規則輝点は残る。次はTone前の切り分け・必要な局所帯域／footprint・光学応答。雲／泡／Filmと参考品質の残務を保持。原本は専用進捗へ。以下は履歴。

10.96：[雲照明C1と内部密度](ocean-cloud-reconstruction-progress.md)／[制作契約](../spec/ocean-cloud-reconstruction-v1.md)。同8tap・5Native・容量内で補間とbody帯域を調整し、fallbackも同じreaderへ接続。Engine19製品・24Pass／4History維持、1080p共有720／Camera719・転送0・回収。可視雲1.536064ms／GPU17.522976ms、Draw26.5483msで全体高速化・安定60未認証。横帯／輪郭と参考品質は残る。次の主制作は太陽反射・輝点・光学応答、雲のsampling／Temporalは別工程として保持。原本と限定確認は専用進捗へ。以下は履歴。

10.95：[雲body・輪郭とSun照明](ocean-cloud-edge-quality-progress.md)／[制作契約](../spec/ocean-cloud-edge-quality-v1.md)。共通密度・tight範囲と位相／Skyfillを制作し、Engine19製品・24Pass／4History・native量を維持。32step既定は費用未受理、通常16/8で1080p共有720・転送0・回収。可視雲1.588912ms／全GPU19.227648ms、安定60未達。横帯・内部LUT陰影と時間品質を次に整え、その後太陽反射。以下は履歴。

10.94：[白板の層診断と輸送泡の表示密度](ocean-shore-layer-quality-progress.md)／[制作契約](../spec/ocean-shore-layer-quality-v1.md)。同clockの診断からstored foamを共通の年齢coreへ合わせ、白sheetを薄い欠けた尾部へ変更。通常1080p／共有720・通常転送0・回収、Engine19製品／24Pass・4Historyとnative量を維持。新GPU時間は未測定。次は空・雲の積分帯と縁照明、泡の自然な破断とFilm筋は残務として保持。以下は履歴。

2026-10-10の海制作10.93：[薄い水際の泡支持・厚み・実Normal](ocean-foam-relief-progress.md)／[制作契約](../spec/ocean-shore-foam-relief-v1.md)。unlifted contactの局所支持・積微分、実depthの表示gate、岸寄りCameraLodと現在頂点の遠景接続を制作。Shore1080／CoastSun360共有Present・通常画像転送0・回収、Engine／Live19製品再利用・24Pass／4History維持。GPU20.166432ms・native64bytes増・安定60未達。初回gray seamを修正したが、白板・Film筋・短い尾部の輪郭は残る。第1工程の仕上げ→空・雲→太陽反射の順を維持する。以下は履歴。

2026-10-10の海制作10.92：[泡密度と年齢応答の初回改修](ocean-foam-appearance-progress.md)／[公開C#制作契約](../spec/ocean-foam-appearance-v1.md)。規則的edge網をfilled densityへ交換し、fresh・輸送尾部・古い残留応答と符号付きflow sourceを調整。Engine／Live19製品再利用、CPU12、全景720／Shore1080共有Present・通常画像転送0・回収を確認。24Pass／4History・既存予算・native量を維持。参考品質と第1工程の完成は未達で、次は水際の泡厚み・Normal・Film境界と崩れる輪郭、その後に空・雲。GPU約20ms・安定60未達。実比較と凍結記録は専用進捗へ。

2026-10-10のVFX改修：[参照画像へ向けた夜の焚き火](vfx-campfire-reference-progress.md)／[公開C#制作契約](../spec/vfx-campfire-reference-v1.md)。立て薪5本・炭42個・不規則な石と暗い森、生成土／樹皮Scene textureを制作。16stepの根元体積と128炎atlasの長いsprite層、上昇煙・火の粉・同期光／Bloomへ配分した。12入力・受理済みEngine／Live製品再利用、21Pass／15Compute／20Buffer／4History維持。限定CoreCLR／GPU1のfocused20、owned509,446bytes・同Scene bindingなしcold exact／旧版保持／回収、実1080p共有720／Camera719・通常転送0、4History世代1を確認。[AI素材と12秒実録画](../assets/showcase/vfx-fire-lab/README.md)。短期36stage warm330中央値6.199888ms／体積1.229824msは共有copy／Presentを含まない。参照の細い破断・重なり、石／森と局所影には差が残り、流体／燃焼・SDK／Native／他Target・全root Build・安定60は未認証。失敗原本と凍結hashは専用進捗へ。

2026-10-11の肉Sample追加候補：[処理構造・品質・参考測定と再開](soft-meat-structure-progress.md)。主肉／薄片の一方向公開とtet読取り集約を独立実装し、各Golden10314行・機能39・故障検証を通過。候補patchと実buildを保存し、通常Sourceは受理済みv7を維持する。他開発継続中のため最終の速度比較・採否は終了後待機、安定60未達。[前工程の最適化](soft-meat-deadline-progress.md)を履歴として保持する。

2026-10-10の鹿肉柔らかさ調整：[形状剛性と実動作・再測定](soft-meat-softness-progress.md)。通常6500→4500／Slice1800→1200、体積・減衰・120Hz・反復・切断guardを保つ。CPU39全通過、15mm最大fit RMSは2.898→3.412mm、録画300・自由grab/cut100実画像と回収を確認した。主357frame中央値9.5494ms／p95 17.7306ms／22超過で安定60未達。旧exact状態一致は係数変更の意図ではなく、以下の旧工程の証拠を保持する。

2026-10-10の鹿肉材質制作：[肉の色・繊維・切断面と実測](soft-meat-appearance-progress.md)／[材料座標の契約](../spec/soft-meat-appearance-v1.md)。深い赤、細かな筋と湿った艶、外面／切断面の別画像を公開C#から制作し、Rest UVで変形・分離へ追従させる。物理2,400row・録画300診断は旧Jobs版と一致、CPU39全通過・資源回収・通常転送0。代表切断〜静止351frameは中央値9.4581ms／p95 18.2182ms／22超過で安定60未達。原本・厳密Promptと実録画は[素材ガイド](../assets/showcase/soft-meat-appearance/README.md)へ保存する。

2026-10-10の鹿肉Jobs工程：[連続配列・component並列の品質と性能](soft-meat-jobs-progress.md)／[実行契約](../spec/soft-meat-jobs-v1.md)。最終component-v2は各片の元tet相対順と反復ごとの接触joinを保ち、Hostの既定は2worker。代表2片では19graph nodes・1tickあたり1回のSchedule、同時Jobは最大2。CPU物理単体は約15〜18%短縮、1／2／4workerの旧状態・surfaceと全主2,400row、録画300画素が一致した。描画込みの切断〜静止351frameは旧中央値12.0500ms／42超過、1worker8.3905ms／18、2worker9.9045ms／20、4worker9.4070ms／30で安定60未達。今回の総時間では1workerが最良、失敗wave候補・旧測定・全原本を保持する。

2026-10-10の鹿肉性能工程：[スライスSampleの処理・allocation削減と同条件比較](soft-meat-slice-optimization-progress.md)。既存held coplanar・rest no-straddlingの全0hitだけclone前に返すStage2とcache／一時配列削減を凍結。CPU Cut allocationは約67%減、core1,860 checkpoint／主GPU旧新2,400frameの非時間field完全一致、CPU39/39、旧Engine3DLL／PDB完全再利用を確認した。主切断〜静止351frameは旧中央値24.7615ms→新版26.7642ms、p95 50.6877ms／最大144.8642ms／330超過で、FPS改善は確認できず常時60未達。cold117frameも71超過。実PNG300画像と診断は旧版に完全一致し、実GIFを保存。旧版今回2runも前回より遅かった因果は未確認、Stage1と以下の初回実測・全原本を保持する。

2026-10-10の鹿肉開発追加：[1〜2cmスライス・たわみ・転倒と実測](soft-meat-slice-progress.md)／[契約](../spec/soft-meat-slice-v1.md)。代表15mmの一枚を有限刃で切り離し、体積XPBDでたわみ・重力転倒・床での静止を制作した。CPU39確認、同製品の実PNG300と状態／資源回収を確認。600frame warmup後の切断〜静止351frameは中央値8.5302ms／p95 16.9189ms／最大35.6258ms、20超過で常時60未達。予定材料面20µm未満と+X一方向の非反作用AABB proxy・自己接触なしの限定Sampleで、性能残務を保持する。以下の自由切断はその工程の結果。

2026-10-10の鹿肉開発：[柔らかい肉の自由切断Sampleと実測](soft-meat-sample-progress.md)／[操作入口](../src/Samples.SoftMeat/README.md)／[契約](../spec/soft-meat-sample-v1.md)。`codex/venison-butchery`で肉のgrab・浅切り・分離・断片の再grab／再切断を実装。適合tet接続、CPU27確認、実1080p録画、GPU共有・資源回収を確認した。60Hz測定は平均60.0347frame開始/秒、切断960frameの中央値8.032ms／p95 15.040ms／最大30.058ms、35超過で常時60未達。微小要素となる反復切断は旧状態を保持する制限あり。[剥皮・骨・調理の全体計画](venison-butchery-sample-plan.md)は後続へ保持する。

2026-10-11のWebGPU次工程：[Motion／View History併用](render-authoring-motion-history-progress.md)／[公開契約](../spec/render-authoring-motion-history-v1.md)／[制作例・操作](../assets/showcase/render-authoring-motion-history/README.md)。Windows CoreCLR／Vulkanを維持し、rigid Motionによる前成功View Color読取とShared数値状態を同じPlanへ接続した。cut／appearanceはView、epoch／巻き戻しは全Historyを初期化し、WebGPUは失敗時の受理済みHistory／Motionを保持する。host18／Windows63／Browser93成功、通常画像転送0・全回収。次は生成Geometry対応、続いてdisocclusionと品質用Temporal resolve。条件・短期費用・未確認範囲は専用進捗へ。

2026-10-11のWebGPU次工程：[共通PreviousView／Motionの実装と確認状況](render-authoring-motion-progress.md)／[公開契約](../spec/render-authoring-motion-v1.md)／[制作例と操作](../assets/showcase/render-authoring-motion/README.md)。通常Meshの前成功Camera／rigid Motionと現在ObjectIdを共通Plan／Sceneから接続した。Windows CoreCLR／Vulkanを維持し、0History代表のhost26／Windows32／Browser34成功、通常画像転送0・全回収。Motion＋Historyは上記の後続工程へ、生成Geometry対応と品質用Temporal resolveは引き続き残務。

2026-10-11のWebGPU次工程：[共通View／Depth・作者Materialの実装と確認状況](render-authoring-view-material-progress.md)／[公開契約](../spec/render-authoring-view-material-v1.md)／[制作例と操作](../assets/showcase/render-authoring-view-material/README.md)。Windows CoreCLR／Vulkanを維持し、現在View／Depth、opaque identity Vertexの作者Material、Srgb・Data Texture2Dと描画前Retained fieldを共通Plan／Sceneから接続する。旧保存bytesと上限を維持し、最終証拠は`artifacts/webgpu-view-material/completion.json`へ集約待ち。Native／SDK／他Target・長期性能の認証は含めない。

2026-10-11のWebGPU次工程：[共通Scene／Material／Textureの実装と確認](render-authoring-scene-progress.md)／[公開C#・保存・操作契約](../spec/render-authoring-scene-v1.md)。既存ForwardScene／RenderSceneBuilderからtyped Sceneを保存し、Planと合わせたTarget診断、材質別Texture／全Mip、候補一括交換をBrowserへ接続する。Windows CoreCLR／Vulkanを維持し、次はView／Depthと作者Materialの資源入力。

2026-10-11のWebGPU次工程：[共通PlanのBrowser実行と限定確認](webgpu-render-authoring-progress.md)／[公開操作・対応範囲](../spec/webgpu-render-authoring-v1.md)。同じschema1／2からEveryFrame Compute／Pair／Copy／固定頂点Geometry／Historyを実行する初回profileを追加。Chrome実機で主要経路・失敗保持・resize／回収と1080pの数値guardを確認した。Windows CoreCLR／Vulkanは維持し、完全Scene／Material共通化と一般Gameplay NativeAOTは次工程。

2026-10-11の制作API共通化：[Compute／Geometry／Historyの実装と確認状況](render-authoring-resources-progress.md)／[未Cook Resource契約](../spec/render-authoring-resources-v1.md)。共通schema2の宣言を既存Windows CoreCLR／Vulkanへ接続し、schema1と旧保存経路・上限を維持する。人の入口は `render example-resources`／`render check`、対象確認は `verify-render-authoring-common.ps1 -Resources`。検証結果は専用進捗に記録し、汎用Browser executorと完全Scene要求は後続。

2026-10-10の制作API共通化：[実装と限定検証](render-authoring-target-check-progress.md)／[C#契約とTarget診断](../spec/render-authoring-target-check-v1.md)。`Engine.Rendering` の未Cook Forward／Color Planを既存Windows CoreCLR／Vulkanへ接続し、TargetのShader経路と実行実装をCook前に区別する。共通APIと旧APIの保存／画素一致、旧画面保持・回収、CoreCLR／NativeAOTのCLI診断一致を確認。数値Compute／Geometry／History宣言の共通化、完全なScene要求、汎用Browser executorは次工程。

2026-10-10のWebGPU：[初期公開ビルドの実装結果](webgpu-browser-progress.md)／[操作とSDK契約](../spec/webgpu-browser-profile-v1.md)。GravityGateの同じC#をNativeAOT-LLVMでWASMへ生成し、Source／独立DLL SDKの両方からChromeで7Shader・描画・保存復元／reset／resize／回収を限定確認。Windows CoreCLR／Vulkan既定を維持し、Target cache／Native Slang APIを追加した。高度な描画、汎用game profile、Vulkan EditorのAPI service接続、外部HTTPS／長期性能は後続。

2026-10-10のVFX追加：[着弾・爆発Sample](vfx-hit-samples-progress.md)／[有限clockと保存契約](../spec/vfx-hit-samples-v1.md)。飛来tracer・閃光・方向付き火花と、膨らむ体積火球・上昇煙・火の粉・地表衝撃波を独立制作した。受理済み全Engine／Live DLL再利用、着弾8Pass／0History・爆発20Pass／4History。限定focused各14と資源回収、owned234,815／479,604bytes・同Scene bindingなしcold、各1080p共有360／Camera359変更・通常画像転送0を確認。[AI素材と実録画](../assets/showcase/README.md)。一般衝突・damage・流体／物理破壊、SDK／他Target／安定60・全root Buildの認証とは区別する。

2026-10-10、10.91後の参照画質見直し：[泡・空・雲・太陽反射の制作順](ocean-reference-appearance-plan.md)。指定Xの約5秒の画面と最新の実1080pを再比較し、固定周期の泡網、雲の積分帯と弱い縁照明、白い反射帯を未達として確認した。次の主工程は白波と泡の段階別制作→空・雲の輪郭と照明→太陽反射・広い光学応答→全景の仕上げ。局所FFT2〜4mは反射の制作へ接続し、一般LODの拡張は画質上の必要性から進める。今回は調査と計画更新で、描画実装現在地10.91、製品と実行証拠、24作者Pass／4History等の制限を維持する。以下の過去の「次」は履歴として読む。

2026-10-10の海制作10.91：[局所波面フィルターと格子移動の連続補間](ocean-lod-filter-progress.md)／[公開C#契約](../spec/ocean-lod-local-filter-v1.md)。CameraLodの近景3・中景1・遠景0の解析波を、現在の実格子cornerを中心とするC2 windowで接続した。高さと積微分、Normal・集光のsigned残余を共有し、公開SmoothCellで格子配置をC1連続にした。単一97×97矩形・FFT4〜24mを維持し、clipmap topologyのmorphは別工程。233凍結入力のhelper1本を変更し17製品を再利用、Build43.45秒・警告0・error0。CPU19／小GPU18、最終stage-v3・Product-v2の1080p producer／共有360Present・Camera359変更・通常画像転送0・正常回収を確認。24作者Pass／4History世代1・Native32／nodes4096／resources8を維持した。GPU stage中央値18.998432ms／Draw22.4378msはCapture近傍を含み、安定60未達。次は局所FFT2〜4mと遠景Depth／Motionの接続を検討する。泡・Filmの時間品質、参考品質、owned8MiB、初回Cook待ち、SDK／Native／他Targetは残務。失敗原本・製品照合・6秒の実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10のVFX追加：[三連撃の斬撃Sample](vfx-slash-sample-progress.md)／[有限軌道の契約](../spec/vfx-slash-sample-v1.md)。公開Compute Geometryから3×64segmentの三日月帯、白い刃線と青紫の内側、剣と同じ軌道、24火花・周辺光・Bloomを制作。受理済みEngine DLL再利用、8作者Pass／6Compute／8Buffer／0History、限定CoreCLR／GPU1のfocused16（CPU／Cook含む）、owned236,632bytes・同Scene bindingなしcold exact、1080p共有360／Camera359変更・通常画像転送0・回収を確認。[AI素材と6秒実録画](../assets/showcase/vfx-slash-lab/README.md)。固定作者軌道であり未知武器attachment履歴、衝突／damage、SDK／他Target／安定60・全root Buildの認証とは区別する。

2026-10-10の海制作10.90：[Camera追従の三段密度LOD](ocean-lod-progress.md)／[公開C#契約](../spec/camera-heightfield-multiresolution-v1.md)。単一97×97矩形のセル幅を近.333×.292m／中.667×.583m／遠1.333×1.167mへ配分し、共有頂点・同world三角読取と前成功Motionを接続した。64×56m・HeightOnlyを保つ明示CameraLodで、独立ring stitchではない。FFT4m cutoffとVirtual細波を選び、泡clockによる誤高さ加算を修正した。233凍結Sourceのhelper1変更・232再利用、17製品再利用、Build24.37秒／警告0／error0。CPU15／小GPU17、旧null IR／生成Source一致、最終stage-v3／live-v4の1080p producer・共有720Present／Camera719変更・通常転送0・正常回収を確認。24Pass／4History世代1・Native32／nodes4096／resources8維持。GPU stage中央値18.795984ms／Draw22.41445msはCapture近傍を含み安定60未達。次は局所波面filter・近景heightとsigned残余の復活、snap morph、その後広域choppyと遠景Depth／Motion。参考品質／owned8MiB／SDK・Native・他Targetは残務。描画後のInspect metadataだけstage-v5へCPU修正し、描画Sourceと実runは固定。失敗原本と実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.89：[泡尾部・水膜とCamera追従格子](ocean-followthrough-progress.md)。公開Coast reliefで輸送済み泡を最大3.5cm持上げ、固定周期の曲がった細部・共通Film・既存Air内の8小型Sprayを制作した。B4は明示HeightOnly矩形、前成功world対応Motion・新strip無効化・world座標の集光まで接続。受理済み231Source＋2新helper、17製品再利用、最終24game入力／16C#。限定Relief30（CPU18含む）／Lattice CPU26・GPU12、同stage-v6の固定1080p共有1800／Camera格子480Present・通常画像転送0・回収を確認し、24Pass／4Historyと既存上限を維持した。固定GPU中央値19.08096ms／Draw22.96465ms、安定60未達。初回の直線network品質を未受理とし曲率・縮小を追加。次はB4の多段格子・stitch／morph・遠景Depth／Motion。泡の自然さ・Film三角筋・小型Spray時間品質／参考品質／owned8MiB／SDK・Native・他Targetは残る。原本・実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.88：[泡の細かな破断・実形状と水膜境界](ocean-whitewater-refinement-progress.md)／[公開C#契約](../spec/ocean-whitewater-refinement-v1.md)。発生直後／輸送済み双方の細部をunion前に適用し、3方向の実lobesと空洞照明近似、共通Reference Filmと明示背景選択を追加。focused14（CPU8含む）、最終1080p／共有360Present・Camera359変更・通常転送0・回収、24Pass／4Historyと既存上限を確認。緑の三角wedgeは解消、粗い格子の細い筋と泡尾部の体積は残る。GPU stage中央値18.383376ms／Draw wall22.45575ms、安定60未達。次は泡尾部・破断／sprayと複数周期の品質、その後B4。以下は各時点の履歴。

2026-10-10の海制作10.87：[波頭透過光・水散乱・白波の実形状](ocean-water-lighting-progress.md)／[公開C#契約](../spec/ocean-water-lighting-v1.md)。ScatteringRadiance／TransmissionRadianceから同Sun／Sky／geometry Shadowと明示local slabを組み立て、Reference Spectralの白波を最大8cm持ち上げる。薄いFilmのshellは除外し、同勾配・rate・保持頂点と集光へ接続。青空CoastalDay＋CoastSunで水際・海・空・太陽を映す。限定focused66（CPU48含む）、最終1080p／共有360Present・Camera359変更・通常転送0・回収、24作者Pass／4Historyと既存上限維持を確認。GPU stage中央値17.795232ms／Draw wall21.48555ms、安定60未達。次はFilm境界の筋、白波の体積・細部と逆光透過の調整、その後B4。local slabと瞬間shellを砕波solverや参照品質の完成とせず、全root／SDK／他Target／完全owned8MiBは継続する。

2026-10-10の海制作10.86：[方向付き波頭と泡照明](ocean-crest-lighting-progress.md)／[公開FoamRadiance・atlas共有](../spec/ocean-crest-lighting-v1.md)。Reference Spectralの同clock二点FFTから整合する高さ／勾配／rateを作り、公開C#で同Sun／Sky／geometry Shadowを受ける泡を接続。限定231入力の3helper変更、focused82（CPU60含む）／実旧null互換／不正候補の旧版保持、Shore1080p描画／共有720Present・通常転送0・回収を確認。24作者Pass／4History・Native32／資源8を維持。次はB3の波頭透過光・水の散乱色、白波の立体形状。高さの方向付き非対称化と水平前傾／overturningは区別し、参照品質・安定60・全保存容量は未達。

2026-10-10の海制作10.85：[水平線・沿岸波頭・波頭泡](ocean-reference-production-progress.md)／[公開C#の制作契約](../spec/ocean-reference-production-v1.md)。参照差分の1〜3を先行し、遠景海と岬、滑らかな非対称crest、局所泡源と細部を既存24作者Pass／4Historyへ接続。受理済みDLLを再利用し、最終Sourceの1080p描画・共有720Present／Camera719変更・通常画像転送0・正常回収を確認した。次は低いCameraで波頭・水際を仕上げ、B3の水と泡の照明へ進む。遠景Depth／Motion、実砕波、参照品質、安定60、完全owned保存は未完了。以下の各時点の「次」は履歴として読む。

2026-10-10の参照品質レビュー：[指定X映像との差分と制作順](ocean-reference-gap-review-2026-10-10.md)。最新10.84の実画像・Sourceと参考動画を照合し、有限海面と景観→波頭→泡と水際→B3照明を優先する。B4の固定構図の遠景制作を先行し、一般LOD／連続水中／sprayは継続。今回は調査・計画の調整で、コード変更や追加GPU検証は実施していない。以下の各時点の「次」は履歴として読む。

2026-10-10の海制作10.84：[泡の伸長・分裂・footprint](foam-material-deformation-progress.md)／[公開C#契約](../spec/foam-material-deformation-v1.md)。現在mapの商微分／SVD、連続支持confidence、年齢と伸長の穴を接続。近等方f32の黒斑点を修正し、最終focused45／実1080p共有120／通常転送0／黒斑点解消／回収を確認。24Pass／4History・Native32、追加資源0を維持。次はB3照明と波頭透過光、B4広域格子。一般品質・runtime全field有限通知・安定60・保存8MiBは後続。

2026-10-10の海制作10.83：[泡年齢・物質座標](foam-material-transport-progress.md)／[公開C#の契約](../spec/foam-material-transport-v1.md)。premultiplied moments・停止／反転・同clock保持を今回104確認、新しい広いCameraで1080p／共有120Present、通常画像転送0・回収を確認。24Pass／4History・既存上限、論理1MiB増。次はB2 strain／分裂とmaterial footprint。安定60・全画質・保存8MiBは後続。

2026-10-09の海制作10.82：[主波の正確な時間微分・沿岸result](ocean-surface-temporal-progress.md)／[公開C#・座標と時間の契約](../spec/ocean-surface-temporal-v1.md)。current/rate atlas、同cell接線、固定world rate、岸・Runup・Filmを公開し、Tidal CoveのSpectralへ接続。focused104・動くCameraの新旧各120共有Present・通常転送0・回収、24Pass/4History・Native32維持を確認。次はB2泡年齢・物質座標。全品質・安定60・全Targetは後続。

2026-10-09のVFX追加：[枝分かれする落雷](lightning-sample-progress.md)／[有限clock・保存契約](../spec/lightning-sample-v1.md)。公開Line Renderer・HDR Additive／Bloomで下降leader・白芯／青halo・6枝・再放電・接地arc／ring・20火花と同期照明を制作。engine DLL再利用、7Pass／5Compute／7Buffer／0History。限定CoreCLR／GPU1のfocused16、同Scene bindingなしcold exact・失敗旧版保持／回収、1080p共有360／Camera359・通常画像転送0を確認。[AI素材・6秒の実録画](../assets/showcase/lightning-lab/README.md)。通常CPU Mesh uploadがあり、GPU粒子更新や全root／SDK／安定60認証へ合算しない。

2026-10-09の公開描画追加：[点列のLine Renderer](line-renderer-progress.md)／[公開C#契約](../spec/line-renderer-v1.md)。任意点列・変幅／HDR色・View／固定法線・Loop／UV・丸い端と角を既存Mesh／Surfaceから制作する。新Vulkan helper1file、凍結限定CoreCLR／GPU1のfocused38（CPU／Cook含む）、Material owned40,951bytesと同Scene cold exact、1080p共有360／Camera359・通常画像転送0・回収を確認。[AI制作素材・実録画](../assets/showcase/line-renderer-lab/README.md)。CPU Mesh生成とGPU uploadがあり、前の解析GPUトレイルの転送0へ合算しない。Catalog・SDK・全root Buildは別工程。

2026-10-09の海制作10.81：[近景Geometryの高さ・残余Normal](ocean-geometry-detail-progress.md)／[公開C#・filterとMotion契約](../spec/ocean-geometry-detail-v1.md)。固定格子が解像する1.85m波をFilm後へ移し、signed残余・相関power・同画素Temporal共有を接続。CPU217／実5run・移動119・通常転送0・回収、最大補間誤差1.158mm、GPU中央値20.030→20.544ms／native192bytes増。専用receiptを結果の権威とし、旧10.80のGPU／時間値へ合算しない。次はB1の正確な主波rate／一般result、その後泡年齢・物質座標。

2026-10-09の海制作10.80：[中間波長・細波の帯域整理](ocean-wave-bands-progress.md)／[制作・filterと時間契約](../spec/ocean-wave-bands-v1.md)。同8解析mode・全勾配powerを保ち1.85m〜6.5cm、中間10%／細部90%を公開C#からNormal・反射・集光へ共有。新Pass／Buffer／History／Engine Build不要。限定CPU59／旧56各2、実Sharp旧新・Near／Moving Reflection Temporal・4History／通常画像転送0／正常回収、同Time6 Geometry全bit一致を確認。GPU中央値20.169→20.087ms、p95悪化を記録し性能改善とはしない。次は近景heightと残余Normal、正確な主波rate／一般result、その後泡の時間品質。全B1・六工程や参照動画品質、保存8MiB・安定60の完成とは区別する。

2026-10-09のVFX制作追加：[双彗星の連結トレイル](vfx-trail-sample-progress.md)／[Sample契約](../spec/vfx-analytic-trail-sample-v1.md)。二本の実連結80segment stripと先端・火花を512頂点へまとめ、公開Compute Geometry／Additive／Bloomで制作。8作者Pass／6Compute／8Buffer／0History、engine DLL再利用。限定CoreCLR／GPU1のfocused16（CPU／Cook含む）、owned247,092bytes・bindingなしcold exact、1080p共有360／Camera336・通常画像転送0・回収を確認。[AI素材・制作ガイド](../assets/showcase/vfx-trail-lab/README.md)／[6秒の実録画](../assets/showcase/vfx-trail-lab/preview.gif)。一般attachment履歴とTemporalは後続で、新engine API・全Target認証へ読み替えない。

2026-10-09の海制作は10.79：[共通海面・描画頂点の集光参照](ocean-surface-consistency-progress.md)／[公開API](../spec/ocean-surface-consistency-v1.md)。B1初回のfactory・Coarse／Near接続を実装・限定GPU確認。旧新Geometry全bit一致、追加Buffer／Pass／Historyなし、同品質費用ほぼ同じ、移動Camera・通常転送0・回収を確認。B1帯域／時間微分、B2〜B6と保存・安定60の残務は[制作ロードマップ](ocean-brushup-roadmap.md)へ継続する。

2026-10-09のVFX次工程：[魔法弾・出生点軌道の制作と確認](vfx-magic-flight-progress.md)／[公開契約](../spec/vfx-birth-path-v1.md)。炎を`codex/vfx-campfire`へcommit／push（`d0af0ef`）後、BirthPathとschema3、青白い芯・青紫の粒子残光・時刻指定の着弾火花を追加した。18Pass／14Compute／19Buffer／4History、凍結限定CoreCLR／GPU1のfocused70（CPU含む）／Catalog76、3atlas owned436,228bytes・bindingなしcold、3.2秒の全粒子終了、1080p共有240／Camera178・通常転送0・全回収を確認。[AI素材](../assets/showcase/vfx-magic-lab/ai-sample.json)／[実録画](../assets/showcase/vfx-magic-lab/preview.gif)。衝突／連結ribbon／GPU2／他Target・安定60は未認証。魔法弾は炎commitの後の変更として読む。

2026-10-09の海ブラッシュアップ設計：[制作ロードマップ](ocean-brushup-roadmap.md)／[共通波面と六優先項目の仕様](../spec/ocean-brushup-design-v1.md)。指定LinkedIn映像と現APIを照合し、波面と集光の整合→泡の物質座標・年齢→水の照明→Camera追従LOD→連続水中→航跡・spray・CPU浮力の順を追加した。最初は既存Coastal波面をCoarse／Near集光へ接続する。既存Q0〜Q7と保存8MiB・GPU費用の残務を維持する。今回は設計・計画のみで、実装現在地10.78と各凍結製品の結果は以下から読む。

2026-10-09のVFX追加：[炎の立体感と煙の流れ](vfx-volume-flow-progress.md)／[公開契約](../spec/vfx-volume-flow-v1.md)。一般ellipsoidの発光／吸収2Passと出生点curl変位を追加。Sampleは16stepの体積炎、横風と裂けた煙、21Pass／20Buffer／4History。限定CoreCLRのfocused118（CPU含む）／Catalog76、3atlas owned499,458bytes・bindingなしcold、1080p共有720・Camera719／通常転送0・全回収と[実GIF](../artifacts/vfx-volume-flow/vfx-volume-flow-final.gif)を確認。全36 query span中央値5.499ms、Volume2Pass .785ms。凍結製品の結果として読み、流体／燃焼・joint optics・体積Temporal・煙の広い渦／自然な分裂・GPU2／他Target・安定60は後続。

2026-10-09の描画制作10.78：[近景集光・反射方向Temporal](ocean-near-field-progress.md)。公開Fold／2tile Grid／前成功View ray／roughness付き時間応答を実GPUへ接続。近景6.25cm、24Pass／4History、固定・移動1080p共有表示・通常転送0・回収を確認。[左Sharp／右Nearの実比較](../artifacts/ocean-near-field/static-caustics-comparison-final/water-crop-sharp-near.png)。GPU20.180→21.312ms／native+512KiBの明示品質選択として提供し、既定は維持。旧API署名・最終8frameとGPU製品32hash一致を確認。完全owned11.4629MiBで8MiB保存は未達。次は実波面との一致、連続受光面とflux、first-hit／fallback、保存・GPU費用。以前の結果・並行VFXは別の凍結製品として読む。

2026-10-09のVFX追加：[共有Campfire・広いBloom・Heatの確定結果](vfx-campfire-progress.md)／[公開契約](../spec/vfx-campfire-v1.md)。3Emitter／128slot、暖色PointLightと燃料、明示multiscale Bloom、前景を保つHeatを19Pass／4Historyへ接続。限定CoreCLR製品のComposite67／Bloom84／統合116／旧単体炎34／Catalog76確認、3atlas owned保存520,410／520,409bytes・bindingなし2cold、1080p共有720／Profile180／NoProfile600、通常画像転送0・全回収を確認。[実GIF](../artifacts/vfx-campfire/vfx-campfire-final.gif)。初期Live451,510bytesはatlas0、実測34Graph中央値4.962704msは共有copy／Presentを含まない。炎の立体感・煙の流れ／多視点品質、ribbon／大量粒子／GPU2／他Target・安定60は次工程。root全体／描画の結果へ合算せず、後発Sourceと凍結製品を区別する。

2026-10-09の描画制作10.77：[集光の鮮鋭化・屈折境界・細波Temporal](ocean-quality-stability-progress.md)。公開Filter／donor Surface照合／作者Normal付きHistory、高さだけのreader／選択Native callsを追加。限定397確認、同Source／Productの固定・移動4run各120、通常画像転送0・全回収を確認した。全GPU20.081→19.997msはほぼ維持、WaterColorは増加、24Pass／4History・容量上限を維持。[実比較GIF](../artifacts/ocean-quality-stability/temporal-comparison/moving-temporal-comparison.gif)は左従来Temporal／右FineWave。Shallows通常表示のwrapperは新構成を選ぶ。細い焦線、一般first-hit／時間品質・完全保存・安定60は残務。

2026-10-09の描画制作10.76：[細波の時間品質・全輝点PSF・比較と軽量化](ocean-time-glare-progress.md)。限定400確認、同1080p GPU pair、参照条件の静止／移動4録画・通常転送0・全回収を確認。[実比較GIF](../artifacts/ocean-time-glare/video-comparison.gif)は左旧／右新、上静止／下移動。PSF構成の実確保約15.82MiB減、Lens約.61→.70ms。共有計算は改善未確認で旧既定、近似heightは石edgeの高さ差のため標準Exactを維持する。参照品質・細い集光・広いFFT Glare・一般時間品質、完全owned容量・安定60は残務。

2026-10-09のVFX品質改修：[炎の実画面品質の改修](vfx-fire-quality-progress.md)。ユーザーの炎品質の指摘を受け、素材と粒子設定を作り直した。内蔵ImageGenの16コマ素材を256×256のlinear RGBAへimportし、Source監視対象の生成C#へ埋めた。Rate18／寿命1.05秒／HDR scale6／opacity.45／透明History weight.25で同形反復と黄色い柱を減らす。13Pass／4History／既存上限を維持。受理済みエンジンDLLを再利用した独立Probe34確認（CPU14含む）passed、保存defaultsだけのcold描画・atlas込みDraw後DPV411,444bytesを確認。初期Live DPV368,777bytesはtextureなし。1080p共有720frame／Camera719変更・通常転送0・正常回収と[実GIF](../artifacts/vfx-fire-quality/vfx-fire-improved.gif)を保存。機能確認を炎の制作品質の合格へ読み替えず、根元の明部／多視点・時間方向品質／煙・火花・動的照明は残務。Composite／trailは後続。以下は各時点の履歴。

2026-10-09のVFX制作：[単体の炎・寿命曲線・HDR放射と実測](vfx-fire-appearance-progress.md)／[公開契約](../spec/vfx-fire-appearance-v1.md)。一般size／color／opacity／radiance曲線、rotation／Aspect／有限swayと旧対応点／Boundsを追加。最終GPU32（CPU14含む）／Catalog76、1080p共有180／NoProfile600／実録画720・通常転送0・正常回収、13Pass／4History、初期Live DPV371,314bytes（atlasなし）を確認。[実GIF](../artifacts/vfx-fire-foundation/vfx-fire.gif)。次は[最大3Emitterの共有EffectSystem](vfx-composite-effects-design.md)で炎＋煙＋火花、その後に魔法弾とribbon。Composite、一般制作品質、安定60と他Targetは未完成。

2026-10-09の描画制作10.75（代表GPU・固定／移動共有表示確認済み）：[前方投影caustics・屈折境界・水底素材](forward-caustics-seabed-progress.md)。公開[GridSplat／heightfield ray](../spec/forward-grid-caustics-v1.md)から集光を加算し、[同じ石の画面外屈折](../spec/seabed-refraction-boundary-v1.md)と[7集積・53石の素材](../spec/shallow-seabed-materials-v1.md)へ接続する。N64の明示3stage FFTで2Passを空け、24Pass／4Historyと既存上限を維持する。公開BindAtlasの28確認を通し、同terrain97²のexact float bytesをlookupと共有してGraph97個の拒否を96個へ収めた。focused計359確認・旧default null一致・最終全7Target Catalog32,366bytesを確認し、v5の下端境界を改善したv6 Shallows固定120を確認。Beach固定6秒のcaustic包絡失敗と、flat.75m中心化候補の限定120成功を履歴として残す。最終同Product・Shallows固定各120でGPU中央値19.024→20.021ms（約5.24%増）、追加native約.80MiB。最終Beach120でCamera119変更・通常画像転送0・正常回収を確認した。sourceのchoppy／岸の変形との一致、全時刻の残差包絡は後続。参照品質／光束保存／安定60／完全owned容量の完成と区別する。

2026-10-09のVFX残務追加：[透明Temporalを3Passにする直接Image経路・実測](vfx-transparent-layer-direct-progress.md) / [公開C#契約](../spec/vfx-transparent-layer-direct-v1.md)。旧4PassのSource互換・4History・既存上限を保持。Windows CoreCLR／HDR Forward／GPU1、focused実GPU106・Compute＋Catalog91確認passed、同Product1080p旧→直接→旧各180の画面一致とTemporal中央値1.396／.903／1.309ms、native peak約31.64MiB減を確認。NoProfile600／実共有720・通常転送0・正常回収、[実画面GIF](../artifacts/vfx-temporal-direct/vfx-smoke-direct.gif)を保存。複数Emitter／大量粒子／GPU2／他Target・安定60と一般品質は残務。以下は各時点の履歴。

2026-10-09の描画制作10.74：[反射の命中後・無効区間の不要計算削減](reflection-hit-skip-progress.md) / [公開trace契約](../spec/reflection-hit-skip-v1.md) / [数値成分取得](../spec/numeric-shader-components-v1.md)。公開WhenとComponentから同じtraceを組み立て、先行bracketの精密化・旧入口・step・24Pass／4History・VRAMを維持。同Product・1080p固定各120で反射4.777→4.603ms（約3.64%減）、全GPU19.139→18.891ms（約1.29%減）、固定RGBA一致・通常転送0・producer回収を確認。全GPU p95とhost Drawは改善せず、移動Camera119変更／4History保持・High短期共有表示・全回収を確認。安定60と既存保存容量残務は維持する。

2026-10-09の描画制作10.73：[投影Depth再利用と反射高速化](projected-ray-depth-progress.md) / [公開C#契約](../spec/render-projected-view-depth-v1.md)。新同Product・1080p固定各120で全GPU20.773→19.332ms（約6.94%減）、反射6.187→4.777ms（約22.79%減）。ray逆復元22回を省き、旧入口・donor検査・解像度・step・24Pass／4History・VRAMを維持。固定RGBA一致・移動Camera・通常転送0・回収を確認。安定60／一般品質／完全保存容量は未完了。

2026-10-09の描画制作10.72：[海のGPU高速化](gpu-conditional-performance-progress.md) / [公開条件付きShader評価](../spec/shader-conditional-regions-v1.md) / [有限定数proof](../spec/compute-constant-proofs-v1.md)。同Product・1080p固定各120でGPU中央値23.378→20.531ms（約12.18%減）、水Signal3.070→.955ms。解像度・step・24Pass／4History・VRAMを維持、移動Camera／High短期表示・通常転送0・回収を確認。60FPSと保存容量の残務は維持する。

2026-10-09の描画制作10.71：[水面Shading共有・保存容量の進捗](water-shading-sharing-progress.md) / [公開C#契約](../spec/water-shared-shading-v1.md) / [容量診断・Compact Cook](../spec/owned-deferred-capacity-v1.md)。同画素の細波Normal／Footprintを一度計算し、24Pass／4Historyを維持。短期固定比較のGPU約2.7%減、追加VRAM31.64MiB、動くCameraの1080p共有表示・回収を確認。完全ownedは11.18→9.11MiBへ削減、既存8MiBを超えSave残務。hostばらつき／安定60と一般画質は未完了。

2026-10-09のVFX残務工程：[atlas補間・metre soft intersection・透明Motion／Temporal契約](../spec/vfx-temporal-appearance-v1.md) / [最終結果・Source／Productと残務](vfx-temporal-appearance-progress.md)。packed2＋View2の4History、既存Extended24Pass、旧default falseの経路を維持。各製品のpacked31／appearance25／旧V3 38／Catalog77／透明Temporal36確認passed。最終1080p共有720frame・Camera719変更、true NoProfile600frame・4History保持・通常画像転送0・正常回収と[実映像GIF](../artifacts/vfx-v3-quality/vfx-smoke-temporal.gif)を記録した。単一Premultiplied Instance／GPU1の限定範囲で、重なりの保守的拒否、Cameraだけのresetとepoch全coldを確認。複数Emitter・一般multi-layer・大量粒子／indirect・GPU2・他Target・安定60は残務。

2026-10-09のroot VFX初回履歴：[限定V3のbillboard・煙契約](../spec/vfx-billboard-smoke-v1.md) / [移植・追加範囲と検証台帳](vfx-billboard-smoke-progress.md)。描画10.70と既存統合を保ち、元VFX `7f33b71`の有限Emitter／NumericHistoryInputを差分移植した。限定V3はWindows CoreCLR／HDR Forward／GPU1、既定64／最大128slot、3 NumericHistory／6 Compute、単一identity WorldのPremultiplied Instance。device-depth差によるsoft fade、16frame atlasのnearest選択、runtime ViewによるCamera rollとGPU stable sortをSourceへ接続する。限定V3 38確認、1080p共有720frame・Camera719変更・3 History保持・通常画像転送0・正常回収、true NoProfile600frameを確認。確定Source／Productと短期性能は専用台帳へ記録した。

[元VFXのV2実測](vfx-gpu-emitters-progress.md)は別checkoutの履歴として維持し、rootの確認へ合算しない。V3全体のMotion／reactive／Temporal、Camera cut品質、frame補間、大量粒子・indirect、複数Emitter全体のsort、GPU2、NativeAOT／SDK／他Target、安定60とLLM制作評価は未完成。既存24Pass／4History・32byte頂点・保存／容量上限は維持する。以下のV1や他領域の現在地・実測は各時点の履歴として読む。

2026-10-09の描画制作現在地は10.70：[浅瀬の砂底・細波・集光・太陽きらめきとGlare](shallow-water-appearance-progress.md)。公開C#で水底53石と砂紋、共通8細波の微分、同Sun／Shadow、Temporal後のGlareを接続。24Pass／4History、1080p共有表示・通常転送0・回収を確認。局所集光／芸術的Glareの初回で、参照品質・安定60・完全owned保存は未完了。

2026-10-09の他セッション取り込み：[統合範囲・確認・保存点](session-integration-2026-10-09.md)。rootの描画10.69／距離に応じた霞を維持し、確定済みRenderThread・物理・VFX・Build／SDK成果を統合した。

2026-10-09、10.69の見た目調整：[近景を保つ空気遠近法](coastal-air-performance-progress.md#近景を保つ空気遠近法への調整)。沿岸mistを.0015/m、近景20m以内0／20〜60m smoothstepへ変更し、物理大気・Half密度LUTを維持。Beach／Shoreの実画面・回収を確認。以下の性能値は距離調整前の測定として読む。

2026-10-09の描画現在地は10.69：[沿岸Airの低解像度・LUT再利用と資源共有](coastal-air-performance-progress.md) / [公開C#契約](../spec/coastal-air-performance-v1.md)。公開C#でHalf／QuarterのRGB輸送・Depth-aware合成を選択し、密度LUT／solar referenceと固定sampler metadataを再利用する。24Pass／4Historyと既存上限内で、同Productの180frame／移動共有表示・通常転送0・回収を確認。Direct→HalfのAir GPU中央値3.431→1.619ms、全GPU18.358→14.546ms、native peak約31.63MiB減。薄形状・雲の時間品質、安定60は未完成。条件と失敗原本は専用進捗へ。以下は各時点の履歴。

2026-10-09のVFX現在地: [GPUパーティクル・追加計画](vfx-gpu-particles-plan.md) / [限定V1進捗・検証台帳](vfx-gpu-particles-progress.md) / [公開C#契約](../spec/vfx-gpu-particles-v1.md)。各セッションをmainへ統合して分岐したcodex/vfxで、Windows CoreCLR／HDR Forward／GPU受付容量1（GPU1）を対象に、固定tetrahedral GPU火花・2 NumericHistory・JSON25／Geometry前依存・AdditiveをSource実装した。必要featureをLive Profileへ明示し、GPU state保存はcold再開始とする。Forward GPU2は未対応、focused32／既存API89確認passed、1080p共有180frame・通常画像転送0・回収とNoProfile600frameを確認。安定60／NativeAOT／SDK／他Targetは未認証。Emitter／保存拡張→煙と透明の時間品質→大量粒子→ribbon／Scene連携は後続。元の確認は描画10.67・物理・RenderThreadを基準にした履歴であり、今回のroot10.69統合後の実測とは分ける。

LLMでゲームを生成する開発の優先順: [共通制作基盤・生成→試遊→修正のロードマップ](llm-game-generation-roadmap.md)。2026-10-08の議論を反映した追加計画。共通SDK／公開API、探索・診断・自動反復、汎用入力・UI・音、必要素材の取り込み、小型ゲーム制作pilotを優先し、Animation／Navigation／VFX・広域World・通信・他Targetは作品に応じて進める。既存実装と別checkoutの成果を再利用し、原長期／104週計画・描画現在地は維持する。

2026-10-09の描画現在地は10.68（公開API・代表経路確認、画質は未完成）: [体積雲の厚み・積分品質と環境光](cloud-volume-appearance-progress.md) / [公開C#契約](../spec/cloud-volume-appearance-v1.md)。公開view8／16／32、明示ambient、検査呼出しを保存するIR23を接続。CoreCLR30確認・owned cold／失敗旧版保持、両qualityの実描画とBalanced180frame／Camera179変更・1080p producer／縮小共有Present・通常転送0・回収を確認。既定Balanced16／8の全GPU中央値18.424msは旧18.493msとほぼ同じ、High32／16は別の同Product比較で37.577ms。帯／soft edgeと安定60は未達。次は公開bounded Compute loop／early exitとjitter／reprojection・明示History予算。以下は各時点の履歴。

2026-10-08の描画現在地は10.67。[影の比較結果補間・進捗](shadow-interpolation-progress.md) / [公開C#・Filterと保存契約](../spec/shadow-interpolation-v1.md)。公開`RenderShadowFilter`／`WithFilter`でtexel中心のbilinear比較結果補間を明示し、radius0は最大4、radius1は重複をまとめて最大16texelを読む。Nearestの旧JSON1／2・IR・生成Source hashを維持し、新しいFilterはJSON3／4・IR22と明示Capabilityへ接続する。Filter変更は候補Cookを要し、投影・Cascade値更新／RefitはFilterを保持。Single／Cascade、Material／G-buffer／Color／Computeを同じ所有契約で扱う。

Runupの実画面で細かいShadow段差の改善、Beach180frame・Camera179変更・1920×1080 producer→1440×810共有Present、4History世代1・通常画像転送0を確認。producer709／709・consumer23／23・NT9／9の回収、native peak857,786,768bytesは10.66と同じ。新helperだけで重み加算の丸めを0〜1へclampし、causticsの厳密な入力検査は維持する。Catalog v64／21契約・raw32,737bytesで32,768bytes内。独立oracle／性能の確定結果は専用進捗を参照。Slope bias／contact shadow／一般Cascade・Temporal品質、Native／SDK／他Target・安定60は後続。以下は各時点の履歴。

2026-10-08の描画現在地は10.66。[沿岸Sceneの空気輸送・進捗](coastal-air-progress.md) / [公開C#・同View契約](../spec/coastal-air-v1.md)。既存公開APIの1 HDR Color Passで、最前面の同View DepthへRGB大気と明示低層mistを合成し、同Sun／Shadow／近似Sky ambientを使う。24Pass／4Historyと既存上限を維持。同じ実Shadow mapがGraphで重複する問題をexact Scene／ID／hashの照合で訂正した。focused GPU41 passed、最終180frame／Camera179変更・1920×1080 producer→1440×810共有Present・通常画像転送0、producer709／709・consumer23／23・NT9／9の回収を確認。

追加Air Pass GPU中央値2.04288ms／p95 4.24929ms、同条件の短いA/Bで全GPU中央値13.266→17.038ms、native peakは33,177,984bytes（約31.64MiB）増。次は低解像度／LUT等による費用削減と時間品質。一般joint transport／反射光路／広域品質／全Console／安定60、新しい基盤機能全体やLLM制作評価の完成とは区別する。以下は各時点の履歴。

最新の描画工程（10.65）: [海SceneのShadow投影精度改善](shadow-aliasing-progress.md)。2048のまま実形状＋動的海Boundsへ一度だけfitし、縦texel精度約4.06倍。公開C#の可視率診断、180frameの移動共有表示・通常転送0・同じnative peak・回収を確認。整数PCF等の残務は専用進捗へ。以下は履歴。

最新の描画工程（10.64）: [可視太陽円盤・海Scene](visible-sun-progress.md) / [公開C#契約](../spec/visible-sun-v1.md)。既存Sunが画面外だった構図を修正し、表示角直径・limb darkening・pixel edge filter・任意Flareを公開。API93／代表GPU14・6秒の1080p描画／共有表示・通常転送0・回収を確認。既存Pass／Resource／History・保存上限を維持する。一般lens flare／photometric exposure／安定60と海の参照品質は別工程。以下は各時点の履歴。

最新の描画工程（10.63）: [水際・泡の時間品質→Q4反射・屈折・caustics](water-time-and-optics-progress.md) / [公開C#・同View／Shadow契約](../spec/water-time-and-optics-v1.md)。Film連続化・appearance confidence、同View SSRとSnell方向、同FFTの局所集光・同frame Material Shadowを公開構成へ接続。移動Camera20秒／1080p共有表示と回収を確認。23Pass／4History・32 Native上限を維持。GPU中央値13.1788ms、true NoProfile短期51.8016FPSで安定60未達。品質と性能の残務、確認範囲は専用進捗へ。以下は各時点の履歴。

2026-10-08の現在地は10.62。[Q3の泡の伸長・分裂・細部](foam-detail-q3-progress.md) / [公開C#契約](../spec/foam-detail-v1.md)。Coastの現在flow、world泡のcellular／bubble細部とerosion、明示clear背景合成を接続。CPU48／代表GPU27確認、20秒の1080p共有表示・4History・通常転送0・回収を確認。23Pass／旧上限を維持し、実breaking／spray・水際品質・参照映像と安定60は未完成。条件・性能は専用進捗へ。以下は各時点の履歴。

2026-10-08の現在地は10.61。[色境界の修正とQ2の遡上・水膜・引き波](coastal-runup-progress.md) / [公開契約](../spec/coastal-runup-v1.md)。光学診断と明示ground fallback、signed三角地形・共通水位／厚さ／接触／flowを公開C#で接続。CPU91・代表GPU15確認と20秒の1080p共有表示・History保持・通常転送0・回収を確認。参照品質／保存的流体／安定60は未完成。次は水際の格子・薄膜品質→Q3。性能・条件は専用進捗に記録する。以下は各時点の履歴。

2026-10-08、10.60：[参照品質Q0・Q1の初回制作・実画面／性能](ocean-reference-quality-foundation-progress.md) / [公開契約](../spec/ocean-reference-quality-foundation-v1.md)。波RMS／bounds・Fragment footprint・CPU-only Source診断、主波／素材／雲と3Cameraを接続した。Q0全診断／Q1品質受入は未完了。次は色境界の切り分け→Q2の遡上・水膜・引き波。

2026-10-08、参照動画との品質差を再調査し、[海の参照品質ロードマップ](ocean-reference-quality-roadmap.md)を追加した。実装現在地は10.59のまま。波高上限1.2mを実波高と混同せず、主波・浅瀬減衰／遡上・細泡・Scene反射／caustics・材質と空・連続水中視点を代表動画で評価する。次はQ0の診断とQ1の主波／素材・照明、その後Q2の遡上／引き波。既存能力の未接続と新しい一般APIを区別し、性能・容量と公開C#制作を各工程で維持する。以下の旧「次」は各時点の履歴。

2026-10-08の描画現在地は10.59。[Material field・沿岸の湿り保持と性能](material-fields-and-coast-progress.md) / [公開C#契約](../spec/material-fields-and-coast-v1.md)。同ownerのCompute field→MaterialをDeferred前へ接続し、1沿岸Historyで泡と湿り保持／乾燥を構成する。Tidal Coveへ接続、Windows CoreCLRのfocused19／CPU Catalog92、1080p Profile180／true NoProfile600、4History・通常画像転送0・回収を確認。GPU中央値10.404ms／p95 12.111ms、短期throughput66.764FPSだがreply p95 20.026msで安定60未達。旧GPU stage二重計上を訂正した。次は遡上／引き波の品質、性能は雲・反射→Temporal／出力帯域→host／Present待ち。以下は各工程時点の履歴。

2026-10-08の描画現在地は10.58。[Tidal Coveの画質制作・結果と残務](tidal-cove-progress.md) / [公開水面の法線・泡／屈折confidence](../spec/water-surface-appearance-v1.md)。品質順1・2の初回改善と4の照明接続を実装。FFT64／細波・雲LUT／低解像度輸送・太陽Shadow、1080pの180frame／4History保持・通常画像転送0・回収を確認。GPU stage中央値14.379ms／p95 18.541msで安定60と参照映像品質は未達。高品質Sceneの大容量owned保存は残務。次は一般Compute→Material binding／Deferred前依存、沿岸fieldと遡上／湿り保持・乾燥。以下の現在地は各時点の履歴。

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](tidal-cove-progress.md) / [公開Live数値更新](../spec/render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の現在地（10.56）: **泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[詳細結果・残務](foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](../spec/foam-motion-console-v1.md)。world泡・旧頂点・packed Surface・HDRの4 Historyと明示FrameTransientを既存の容量・保存上限内で構成し、完全owned PipelineをConsoleへ接続した。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。長期60FPS、全海構成のConsole統合、Native全GPU／SDK／他Target、一般動画品質は未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の現在地（10.55）: [海の描画・優先順の追加実装](ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](../spec/ocean-rendering-priority-v1.md)。1のchoppy FFT／Jacobian泡、2の2帯域・固定格子LOD、3の同Source Sky／Sun／反射ray Cloudは実GPU確認済み。4の限定world格子の前変形Motion／Temporal、5のowned海底深度・勾配付き波減衰／岸泡、6の平面水域RGB吸収・散乱、7の有限event ripple／短いwakeは実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。標準C#のShader／Pass／Resource／Historyから組み立て、既存容量・保存上限を維持する。この全海構成のConsole統合／1080p動画・動く海／長期60FPS、一般clipmap、実breaking／physical caustics／透明sprayは未認証。以下の10.54以前は各時点の履歴として読む。

2026-10-08の現在地（10.54）: [World泡の蓄積・大規模GPU FFT](water-foam-and-large-fft-progress.md) / [公開C#・Clockと所有保存契約](../spec/water-foam-and-large-fft-v1.md)。Cameraに依存しない泡field History／flow／減衰→生成、Clockを明示するPlan22、N8～256と最大grid128の分離を追加。最終Product v10／GPU v8は149確認（CPU85含む）、実Console v2は25確認passed。14GPU回収3,185／3,185・live0／allocation0。N256／grid64／foam64で実1080p共有Present、通常画像転送0、完全Reload、同clock idempotenceとcold Restartを確認した。短期offscreen Draw中央値5.0535msを安定60の証明とはしない。Console FMV1上限は維持し、計算N256と表示grid64を分離する。次はchoppy／Jacobian・cascade／LOD・前変形Motion／一般品質。以下の10.53以前の現在地は履歴として読む。

2026-10-08の現在地（10.53）: [水面の1080p容量削減・Console統合](water-1080p-console-progress.md) / [公開C#・保存と表示契約](../spec/water-1080p-console-v1.md)。明示RGBA16Fで専用論理316.41→221.49MiB、専用実確保229.92MiBを既存256MiB内へ収めた。CoreCLR API81／GPU111／実Console19確認passed、1080p共有Present・波Time更新・完全光学値Reload・exact Restart・通常画像転送0・回収を確認。短いoffscreen Draw中央値4.80615msを長期60FPSと区別する。次は泡History・choppy FFT・cascade／LOD・前変形Motion。以下の10.52以前の現在地は履歴として読む。

2026-10-08の現在地（10.52）: [屈折・水深の色・泡・GPU FFT](water-surface-and-fft-progress.md) / [公開C#・同View Layer・所有と保存契約](../spec/water-surface-and-fft-v1.md)。選択した同View Layerの背景Color／名前付きDepthから空気側のscreen-space屈折とBeer–Lambert減衰、浅瀬・法線勾配の泡を構成し、N8／16のGPU radix-2 FFTを公開Compute→Geometryへ接続した。Windows CoreCLRのAPI85／代表run69確認passed、保存復元・失敗旧版保持・正常回収を確認。192×128の短時間Draw中央値1.5075msは1080p／実Present／安定60とは区別する。次は既存256MiB内へ収める背景の軽量化、Console／Reload／共有表示、泡History・choppy FFT・cascade／LOD。以下の10.51以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地（10.51）: [一般Compute→GeometryとGerstner海面](compute-geometry-and-ocean-progress.md) / [公開C#・GPU検査・所有と保存契約](../spec/compute-geometry-and-ocean-v1.md)。Retained頂点Bufferから同frameのForward／fused Deferred／Shadowへ接続する一般APIと、少数Gerstner波・解析Normal・Time Uniformの便利APIを追加した。反射する不透明海面はR27の限定着手で、FFT／屈折／泡／前変形Motion／水中／LOD／Console全面統合は後続。代表確認・失敗旧版保持・資源回収・短い性能観測は専用進捗に記録する。以下の10.50以前の「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地（10.50）: [Console大気統合・雲影・Cloud Temporal](development-atmosphere-and-cloud-progress.md) / [公開C#・所有と保存契約](../spec/development-atmosphere-and-cloud-v1.md)。完全大気Assetのstaged更新、選択Sunの地表雲影、旧Cameraへworld anchorを再投影する低解像度3 Historyを追加した。代表確認・性能と残務は専用進捗に記録する。以下の旧「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地（10.49）: [大気の背景GPU準備・雲照明LUT](atmosphere-residual-progress.md) / [公開C#・世代と所有契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)。5工程の初回実装を維持し、offscreen Sessionの背景GPU候補準備／idle採用と、公開packed XYZのRetained雲照明LUTを追加した。確認結果・測定条件は専用進捗を参照する。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.48）: [Camera移動CPU準備とSource／Post共通Fence](render-60fps-priority-progress.md#1048--camera移動とsourcepostの同一submit) / [公開C#・所有・計測契約](../spec/render-60fps-priority-v1.md)。変更Cameraの保守的headroom／full fallback、値Cameraと明示Cascade選択、Source用Uniform分離による通常共有1Submit／Fence、bounded first-person recipeを追加。v9ではShadow無しのexact immutable Material Program／Binding検査をowner内最大128件で再利用し、現在Camera／Shadow／Mesh UV／BaseTexture／合計budgetの検査を維持する。

同Product・固定animationStep 1/60の一人称動画各600Presentで、v8は旧Builder＋2Submit 60.1740→新Builder＋2Submit 60.0482→新Builder＋1Submit 62.3077FPS。v9のMaterial検査だけを比較すると63.3607→63.8748FPS、reply p95 19.8416→19.1548ms、16.67ms超138→113／567に減少したが、最大29.5352→30.8118msは悪化し安定60は未達。true NoProfile、Camera599変更、old/newの同seq8／600 Capture RGBA一致、通常画像転送0、Reload失敗旧版保持→成功再接続→Closeと正常回収を確認。Material focused57・Catalog75確認passed、Catalog v47／21／実32,756bytes、最終Source384／Product16原本は専用進捗へ。v7予備はv8／v9とは別の履歴として読む。次は3 Cascade／casterの重複検査、Lighting／cullingのCPU・GPU主費用。[ロードマップ10.48](llm-rendering-authoring-roadmap.md#1048-camera移動のcpu準備とdeferred全frameの共通fence)を参照。

10.47の履歴: [60FPS優先工程の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。最初の4段階に、Scene typed私有proof／Live最大2件FIFO／Builder exact instance頂点loop receiptを追加。最終v6はCatalog v46／21契約／実32,763bytes。同Product・両FIFOの各600動画PresentでBuilder旧検査56.5921→reuse61.1537FPS、入力中央値1.8873→.6440ms。188／567の成功reply host read間隔が16.67ms超で、安定60FPSは未達。producer1080p／Swapchain1440×810 scaled、scanout未測。**NoProfile指定でも空環境値の不具合によりv5／v6ではProfilerが実際に有効だった。元データ・数値は保持し、Profiler無効の比較とした記述を訂正する。** 追加GPU115／Catalog73確認passed、通常画像転送0・native／NT残存0。v5比較と制約は[ロードマップ10.47](llm-rendering-authoring-roadmap.md#1047-cpu準備輸送二出力画面データ共有表示の高速化)を参照。以下の旧「最新」「次」は履歴として読む。

10.47の最初の4段階（v4時点の履歴）: [60FPS優先工程の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。同Draw私有準備／全byte比較、公開ComputePair、GBufferImage／center再利用、共有Submitの最初の4段階を追加。pair選択時IR19／Plan18、Catalog v45／21契約／32,758bytes。同Productの段階別比較でS/T GPU4.74→2.89ms、GBufferImageのnative約65.39MiB減、producer Fence3→2。動画600共有Presentは観測49.71FPSで60FPS未達。追加前v4の結果であり、v5／v6とは別Product。

2026-10-07の最新工程（10.46）: [大気・雲の再利用LUTと低解像度評価](atmosphere-volume-performance-progress.md) / [公開C#・cache契約](../spec/atmosphere-volume-performance-v1.md)。一般Retained Computeの依存別再利用、実EyeのSky View LUT、RGB輸送のDepth-aware低解像度評価を追加。同Product・固定時刻の1080p producer各240共有Presentで、大気＋雲GPU中央値16.50→4.75ms（約71%減）、producer wall33.49→21.61ms（約35%減）、通常画像転送0。60FPSは未達で、薄いgeometryの霧／雲欠落と総native allocation約4.08MiB増を記録する。Catalog v44／21契約／32,322bytes、cache使用Planのみ17。次は残るhost／GPU主費用と動画・薄形状品質、dirty CPU表／背景GPU採用待ち、雲lighting LUT／雲影／Temporal。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.45）: [大気LUT・複数散乱・動的世代・Volume Shadow・雲](atmosphere-transport-progress.md) / [公開C#契約](../spec/atmosphere-transport-v1.md)。提案した5工程の初回範囲を公開Shader／Pass／Resourceへ接続。Windows CoreCLR CPU189、Lookup29／Transport15／Runtime16／Cloud50（CPU28含む）確認、owned cold・失敗旧版保持・通常画像転送0・正常回収。Catalog v43／21契約／32,682bytes。1080p GPU描画と1440×810共有Presentを240回確認したが、warm producer中央値33.2229msで60FPS未達。次は再利用LUT／低解像度評価などのGPU費用削減、動的GPU採用待ちと雲品質。以下の旧「最新」「次」は各工程時点の履歴として読む。

最新の描画制作基盤（10.44）: [物理大気の空・太陽光・環境光・遠景合成](atmosphere-sky-progress.md) / [公開C#契約](../spec/atmosphere-sky-v1.md)。同じ球状Rayleigh／Mie・ozone SourceからSky Cube／直接太陽光／IBLとRGB遠景合成を公開Shader／Passへ接続。Windows CoreCLR CPU92／GPU12確認、owned156,394bytes compiler-free cold exact、旧候補保持と4owner568／568回収、実1080p240frame・通常画像転送0を確認。Sample15Pass、数値一枚31.64MiBの論理削減。単一散乱・17高度knot／局所10kmの初回範囲で、雲・複数散乱・動的更新・Native全GPU／他Target・長期60は後続。以下の「最新」「次」は各工程時点の履歴として読む。

最終Catalog v42／21契約はmetadata明確化後32,537bytes、CPU92再確認。計測時の32,549bytes／旧ProductとGPU原本は保持。[実GPU録画GIF](../artifacts/physical-atmosphere/prism-atrium-atmosphere.gif)／[1080p画面PNG](../artifacts/physical-atmosphere/prism-atrium-atmosphere.png)を共有する。録画Captureの時間を通常FPS測定に使わない。

最新の描画制作基盤（10.43）: [GI更新の同期負荷削減](gi-update-hitch-progress.md) / [公開背景準備・計測契約](../spec/gi-update-background-preparation-v1.md)。完全pair保存とprivate Asset検査を背景へ移し、owned GPU全float検査を接続した。CoreCLR対照／改善各34確認passed、開始IPC319／171→17／40ms、採用195／205→122／98ms。同条件各1runで、採用sample約222／161msが残り長期60とはしない。次はfull Snapshot／再検査・reply／audit・consumer／Present境界の同期負荷。以下の「最新」「次」は各工程時点の履歴として読む。

最新の描画制作基盤（10.42）: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-progress.md) / [公開C#・所有と切替契約](../spec/resident-probe-capture-v1.md)。同依存の完全世代でCapture Renderer／Deviceを保持し、共有consumerのDevice／Swapchainを新slot接続へ再利用する。世代ごとに背景laneを解放し、exact新旧connectionの採用／退役ackと保持live／固有回収を分ける。CoreCLR代表対照33／再利用34確認、API54確認passed。Capture3Renderer→1、全Cube bits一致、採用sample間隔約44〜45%減を確認した。gate更新全体は約2.14→3.23秒へ悪化し、候補準備中の約1.41秒sample停止が残る。全体高速化・長期60を認証せず、次はproducer候補Deviceと最終診断Captureの費用を絞る。一般GI品質は後続。以下の「次は常駐Capture」等は各工程時点の履歴として読む。

最新の描画制作基盤: [受理済みSceneからの動的GI・Console共有表示](development-automatic-gi-progress.md) / [公開C#・操作契約](../spec/development-automatic-gi-v1.md)。明示Capture依存と表示世代を分離し、active1＋最新1、背景完全Asset、Play継続と1080p共有表示へ接続。strict stale拒否・exact Restart・正常回収を代表確認。常駐Capture／表示切替の待ち／一般GI品質・長期60は後続。

前工程の描画制作基盤: [Scene変化からの動的GI](dynamic-gi-runtime-progress.md) / [公開C#・遅延契約](../spec/dynamic-gi-runtime-v1.md)。単一Probe・単一bounceを実行中のSource変更へ接続。active1＋最新dirty1、strict／明示age、旧warm保持と取消回収。Console自動scheduler・常駐Capture・多bounceは後続。

前工程の描画制作基盤: [Probe背景更新の遅延分解・Console共有表示](development-probe-background-progress.md) / [公開C#・操作契約](../spec/development-probe-background-v1.md)。必要時にQueueSubmit／Fence待ちを分けて計測し、背景Cache／pacingと最大2候補の段階準備を追加。Play継続・完全Asset受理・consumer終了ack後の旧GPU回収を接続。残る初期化時のhost Submit停止・長期60は進捗に従う。

前工程の描画制作基盤: [Probe更新の停止時間削減](dynamic-probe-hitch-progress.md) / [公開背景API](../spec/dynamic-probe-hitch-v1.md)。offscreen Capture・所有候補準備・旧owner破棄をsingle worker laneへ移し、Source／Revision再検査とidle採用を公開した。

前工程の描画制作基盤: [予算付きProbe更新・完全世代交換・動的GIの初回](dynamic-probe-update-progress.md) / [公開C#・CLI](../spec/dynamic-probe-update-v1.md)。面／texel分割、priority／interval／payload予算、Source／Revision照合と旧表示保持。単一donor・単一bounceの着手で、硬い時間予算・Lumen全品質を完成扱いにしない。

前工程の描画制作基盤: [反射点Motion・材質／照明Temporal](screen-reflection-temporal-progress.md) / [公開C#・CLI](../spec/screen-reflection-temporal-v1.md)。同Objectの別反射点をUV／Depth／法線から拒否し、受理済みappearance変更を次Drawのcoldへ接続。中心hitの対応と全GGX footprintを区別する。

前工程の描画制作基盤: [roughness対応GGX反射filter](screen-reflection-ggx-progress.md) / [公開C#・CLI](../spec/screen-reflection-ggx-v1.md)。GGX／Smithの型付きprimitive、既存hitを再利用する局所gather、明示Probe fallback、範囲検査付き値変更を追加。Windows代表確認と1080p費用は進捗を参照。

前工程の描画制作基盤: [影付き追加出力・照明一括Reload・1080p guide再利用](surface-lighting-residual-progress.md) / [公開C#・CLI](../spec/surface-lighting-reload-and-memory-v1.md)。主出力のShadow共有、関連出力の明示一括更新、既存G-buffer Imageを読む容量削減を追加。計測と未確認範囲は進捗を参照。

2026-10-09の最新追加は[Material Hash・Main採用・Present・背景Reload](render-residual-optimization-progress.md)／[公開契約](../spec/render-residual-optimization-v1.md)。`codex/render-thread`のCoreCLR CPU80／4条件151／同期Reload27・背景31確認passed。Hash生成20,192→8、Main採用p95 .1582→.0668ms、Present Fence待機1,261→2、背景候補準備中旧Play178／108frameを確認。切替80.6／72.7ms、reply最大1541.4→94.0ms。画像一致・4History・通常転送0・回収を維持。短期FPSは改善を示さず安定60未認証。次は反射／雲のGPU費用、共有再接続／旧owner退役と通常host外れ値。main再統合／他Target／映像品質は別工程。以下の旧「次」は履歴。

2026-10-08の最新追加は[Uniform準備の再利用と背景Reload監視](render-uniform-watch-progress.md)／[公開契約](../spec/render-uniform-watch-v1.md)。`codex/render-thread` のCoreCLR CPU32＋32／同製品3条件96／限定Reload20確認passed。全Pass再送と旧版保持を維持しUniform packing68,094→15,153、process割当1.285→1.193GB。ソースhashを専用workerへ移し、通知集約・2秒完全照合・fresh forced Reload・joinを確認。画像一致・4History保持・通常転送0・回収passed。別GPU実行重複とFPS82.939→76.974→70.288を残し、高速化・安定60は認証しない。次は残るMaterial／asset／packet準備とMain採用・native／Present。main再統合／故障回収／他Target／映像品質は別工程。以下の旧「次」は履歴。

2026-10-08の最新追加は[Time値更新・GPU upload割当削減](render-frame-allocation-progress.md)／[公開契約](../spec/render-frame-allocation-v1.md)。`codex/render-thread` のCoreCLR focused CPU80／同製品6000通常Frame比較45確認passed。検査済みimmutable Shader宣言とFrame別CPU arenaを再利用し、process累積割当6.704→3.160GB（52.9%減）、upload配列確保195,872→6回。画像一致・4History保持・通常転送0・回収を確認。reply p95 27.466→18.095msだが平均FPS68.376→67.306／16.667ms超762→967で全体高速化・安定60は未認証。次は残るexport／packet／owner準備の割当とwatcher／native・Present cadence。成功済みGPU2／Console、main再統合・故障同process回収・他Target・海の画質は別工程。以下の旧「次」は履歴。

2026-10-08の最新追加は[owner直接通知・私有Mesh再利用](render-host-publication-progress.md)／[公開契約](../spec/render-host-publication-v1.md)。`codex/render-thread` のCoreCLR focused CPU39／同製品6000通常Frame比較36確認passed、通知p95 .0745→.0105ms、両modeのpayload copy1.516MB／process総割当約6.70GB。全体throughput80.793→76.772FPSで、通知短縮を全体高速化としない。画像一致・4History保持・通常転送0・回収を確認。次は値更新とupload snapshotの割当、CPU準備の外れ値とnative／Present待ち。成功済み工程・主branch再統合・故障回収・他Target・映像品質は別工程。以下の旧「次」は履歴。

2026-10-08の最新追加は[host／Presentの長め計測とCPU Jobs](render-host-tail-progress.md)／[公開C#・所有・失敗／join・計測契約](../spec/render-cpu-jobs-v1.md)。`codex/render-thread`で同条件6000通常frameのJobs0／2比較と、私有Mesh重複copy削減・共通CPU Job System接続を実施。focused CPU40／最終比較30確認passed、画像一致・4History世代保持・通常転送0・正常回収を確認した。総割当15.981→11.346GB（Jobs0）。Jobsの性能差は試行間で逆転したため既定worker0を維持し、長期安定60／高速化は未認証。次はMainへの完了伝達／採用・consumerのcopy Fence待ちとwatcher／CPU準備。成功済みGPU2とConsole工程、main再統合・故障同process回収・NativeAOT／SDK／他Target・映像品質は別工程とする。以下の旧「次」は履歴。

2026-10-08の最新追加は[History／Motionを含むGPU2とConsole非同期](render-temporal-inflight-progress.md)。`codex/render-thread` の共通fused Deferred／PostへFrame別Descriptor／Geometry guardとscheduled／completedのHistory・Motion・cacheを接続し、Consoleは未Releaseを含め最大2枠の受付／完了に分離した。最終CoreCLR4製品Build警告0／error0、API5／海最終46／guard22／Console78確認passed。4 History・移動CameraのGPU1／2画像一致、通常画像転送0、Reload／2 Restart／Complete中Closeと正常回収を確認。Submit後guard失敗の未出版共有資源はprocess exitまで保持し、通常回収とは区別する。短期host throughput50.625→77.349FPSだがreply p95 18.041msで長期安定60未認証。一般Forward／ProfileのGPU2、CPU Jobs、異常consumer、NativeAOT／SDK／他Targetは後続。以下の未対応と旧「次」は各時点の履歴。

2026-10-08の追加は[Console接続・Frame別GPU所有の進捗](render-thread-inflight-progress.md)。`codex/render-thread` で専用Console GPU ownerと、限定stateless Deferred／Postのnative容量2を実装した。最終CoreCLR4Buildは警告0／error0、CPU24／3mode親47／Temporal拒否6／Console50確認passed。4 HistoryのConsoleで1080p共有表示・Reload・2 Restart・失敗旧版保持・回収を確認し、旧Runner終了前のexact Release不足を修正した。GPU2のHistory／Motion／generated Geometry／cache／Profile、Console IPCの非同期化、海の長期60FPSは後続。以下の初回と過去の「次」は履歴として読む。

2026-10-08、描画のmain統合 `095e02a` をpush後、`codex/render-thread` で[専用レンダースレッドの初回範囲](render-thread-progress.md)を実装・確認した。[公開C#・GPU所有・immutable packet・有界FIFO・完了契約](../spec/render-thread-v1.md)。Frame2、制御32＋Close別枠、非同期exact Release、Reload／ALC前drainをLive opt-inへ接続。最終CoreCLR2Build・CPU23／GPU親30／Reload5確認passed、同Source各96frameの画像一致・通常画像転送0・回収を確認した。短期host返信throughput62.327→70.229FPSだがp95 22.156msで安定60未達。次はConsole接続→Frame別GPU所有→Job System統合後のCPU Jobs、異常consumer回収。海の品質計画は維持し、以下の過去の「次」は各工程の履歴として読む。

2026-10-08、参照動画との品質差を再調査し、[海の参照品質ロードマップ](ocean-reference-quality-roadmap.md)を追加した。実装現在地は10.59のまま。波高上限1.2mを実波高と混同せず、主波・浅瀬減衰／遡上・細泡・Scene反射／caustics・材質と空・連続水中視点を代表動画で評価する。次はQ0の診断とQ1の主波／素材・照明、その後Q2の遡上／引き波。既存能力の未接続と新しい一般APIを区別し、性能・容量と公開C#制作を各工程で維持する。以下の旧「次」は各時点の履歴。

2026-10-08の描画現在地は10.59。[Material field・沿岸の湿り保持と性能](material-fields-and-coast-progress.md) / [公開C#契約](../spec/material-fields-and-coast-v1.md)。同ownerのCompute field→MaterialをDeferred前へ接続し、1沿岸Historyで泡と湿り保持／乾燥を構成する。Tidal Coveへ接続、Windows CoreCLRのfocused19／CPU Catalog92、1080p Profile180／true NoProfile600、4History・通常画像転送0・回収を確認。GPU中央値10.404ms／p95 12.111ms、短期throughput66.764FPSだがreply p95 20.026msで安定60未達。旧GPU stage二重計上を訂正した。次は遡上／引き波の品質、性能は雲・反射→Temporal／出力帯域→host／Present待ち。以下は各工程時点の履歴。

2026-10-08の描画現在地は10.58。[Tidal Coveの画質制作・結果と残務](tidal-cove-progress.md) / [公開水面の法線・泡／屈折confidence](../spec/water-surface-appearance-v1.md)。品質順1・2の初回改善と4の照明接続を実装。FFT64／細波・雲LUT／低解像度輸送・太陽Shadow、1080pの180frame／4History保持・通常画像転送0・回収を確認。GPU stage中央値14.379ms／p95 18.541msで安定60と参照映像品質は未達。高品質Sceneの大容量owned保存は残務。次は一般Compute→Material binding／Deferred前依存、沿岸fieldと遡上／湿り保持・乾燥。以下の現在地は各時点の履歴。

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](tidal-cove-progress.md) / [公開Live数値更新](../spec/render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の現在地（10.56）: **泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[詳細結果・残務](foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](../spec/foam-motion-console-v1.md)。world泡・旧頂点・packed Surface・HDRの4 Historyと明示FrameTransientを既存の容量・保存上限内で構成し、完全owned PipelineをConsoleへ接続した。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。長期60FPS、全海構成のConsole統合、Native全GPU／SDK／他Target、一般動画品質は未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の現在地（10.55）: [海の描画・優先順の追加実装](ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](../spec/ocean-rendering-priority-v1.md)。1のchoppy FFT／Jacobian泡、2の2帯域・固定格子LOD、3の同Source Sky／Sun／反射ray Cloudは実GPU確認済み。4の限定world格子の前変形Motion／Temporal、5のowned海底深度・勾配付き波減衰／岸泡、6の平面水域RGB吸収・散乱、7の有限event ripple／短いwakeは実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。標準C#のShader／Pass／Resource／Historyから組み立て、既存容量・保存上限を維持する。この全海構成のConsole統合／1080p動画・動く海／長期60FPS、一般clipmap、実breaking／physical caustics／透明sprayは未認証。以下の10.54以前は各時点の履歴として読む。

2026-10-08の現在地（10.54）: [World泡の蓄積・大規模GPU FFT](water-foam-and-large-fft-progress.md) / [公開C#・Clockと所有保存契約](../spec/water-foam-and-large-fft-v1.md)。Cameraに依存しない泡field History／flow／減衰→生成、Clockを明示するPlan22、N8～256と最大grid128の分離を追加。最終Product v10／GPU v8は149確認（CPU85含む）、実Console v2は25確認passed。14GPU回収3,185／3,185・live0／allocation0。N256／grid64／foam64で実1080p共有Present、通常画像転送0、完全Reload、同clock idempotenceとcold Restartを確認した。短期offscreen Draw中央値5.0535msを安定60の証明とはしない。Console FMV1上限は維持し、計算N256と表示grid64を分離する。次はchoppy／Jacobian・cascade／LOD・前変形Motion／一般品質。以下の10.53以前の現在地は履歴として読む。

2026-10-08の現在地（10.53）: [水面の1080p容量削減・Console統合](water-1080p-console-progress.md) / [公開C#・保存と表示契約](../spec/water-1080p-console-v1.md)。明示RGBA16Fで専用論理316.41→221.49MiB、専用実確保229.92MiBを既存256MiB内へ収めた。CoreCLR API81／GPU111／実Console19確認passed、1080p共有Present・波Time更新・完全光学値Reload・exact Restart・通常画像転送0・回収を確認。短いoffscreen Draw中央値4.80615msを長期60FPSと区別する。次は泡History・choppy FFT・cascade／LOD・前変形Motion。以下の10.52以前の現在地は履歴として読む。

2026-10-08の現在地（10.52）: [屈折・水深の色・泡・GPU FFT](water-surface-and-fft-progress.md) / [公開C#・同View Layer・所有と保存契約](../spec/water-surface-and-fft-v1.md)。選択した同View Layerの背景Color／名前付きDepthから空気側のscreen-space屈折とBeer–Lambert減衰、浅瀬・法線勾配の泡を構成し、N8／16のGPU radix-2 FFTを公開Compute→Geometryへ接続した。Windows CoreCLRのAPI85／代表run69確認passed、保存復元・失敗旧版保持・正常回収を確認。192×128の短時間Draw中央値1.5075msは1080p／実Present／安定60とは区別する。次は既存256MiB内へ収める背景の軽量化、Console／Reload／共有表示、泡History・choppy FFT・cascade／LOD。以下の10.51以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地（10.51）: [一般Compute→GeometryとGerstner海面](compute-geometry-and-ocean-progress.md) / [公開C#・GPU検査・所有と保存契約](../spec/compute-geometry-and-ocean-v1.md)。Retained頂点Bufferから同frameのForward／fused Deferred／Shadowへ接続する一般APIと、少数Gerstner波・解析Normal・Time Uniformの便利APIを追加した。反射する不透明海面はR27の限定着手で、FFT／屈折／泡／前変形Motion／水中／LOD／Console全面統合は後続。代表確認・失敗旧版保持・資源回収・短い性能観測は専用進捗に記録する。以下の10.50以前の「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地（10.50）: [Console大気統合・雲影・Cloud Temporal](development-atmosphere-and-cloud-progress.md) / [公開C#・所有と保存契約](../spec/development-atmosphere-and-cloud-v1.md)。完全大気Assetのstaged更新、選択Sunの地表雲影、旧Cameraへworld anchorを再投影する低解像度3 Historyを追加した。代表確認・性能と残務は専用進捗に記録する。以下の旧「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地（10.49）: [大気の背景GPU準備・雲照明LUT](atmosphere-residual-progress.md) / [公開C#・世代と所有契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)。5工程の初回実装を維持し、offscreen Sessionの背景GPU候補準備／idle採用と、公開packed XYZのRetained雲照明LUTを追加した。確認結果・測定条件は専用進捗を参照する。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.48）: [Camera移動CPU準備とSource／Post共通Fence](render-60fps-priority-progress.md#1048--camera移動とsourcepostの同一submit) / [公開C#・所有・計測契約](../spec/render-60fps-priority-v1.md)。変更Cameraの保守的headroom／full fallback、値Cameraと明示Cascade選択、Source用Uniform分離による通常共有1Submit／Fence、bounded first-person recipeを追加。v9ではShadow無しのexact immutable Material Program／Binding検査をowner内最大128件で再利用し、現在Camera／Shadow／Mesh UV／BaseTexture／合計budgetの検査を維持する。

同Product・固定animationStep 1/60の一人称動画各600Presentで、v8は旧Builder＋2Submit 60.1740→新Builder＋2Submit 60.0482→新Builder＋1Submit 62.3077FPS。v9のMaterial検査だけを比較すると63.3607→63.8748FPS、reply p95 19.8416→19.1548ms、16.67ms超138→113／567に減少したが、最大29.5352→30.8118msは悪化し安定60は未達。true NoProfile、Camera599変更、old/newの同seq8／600 Capture RGBA一致、通常画像転送0、Reload失敗旧版保持→成功再接続→Closeと正常回収を確認。Material focused57・Catalog75確認passed、Catalog v47／21／実32,756bytes、最終Source384／Product16原本は専用進捗へ。v7予備はv8／v9とは別の履歴として読む。次は3 Cascade／casterの重複検査、Lighting／cullingのCPU・GPU主費用。[ロードマップ10.48](llm-rendering-authoring-roadmap.md#1048-camera移動のcpu準備とdeferred全frameの共通fence)を参照。

10.47の履歴: [60FPS優先工程の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。最初の4段階に、Scene typed私有proof／Live最大2件FIFO／Builder exact instance頂点loop receiptを追加。最終v6はCatalog v46／21契約／実32,763bytes。同Product・両FIFOの各600動画PresentでBuilder旧検査56.5921→reuse61.1537FPS、入力中央値1.8873→.6440ms。188／567の成功reply host read間隔が16.67ms超で、安定60FPSは未達。producer1080p／Swapchain1440×810 scaled、scanout未測。**NoProfile指定でも空環境値の不具合によりv5／v6ではProfilerが実際に有効だった。元データ・数値は保持し、Profiler無効の比較とした記述を訂正する。** 追加GPU115／Catalog73確認passed、通常画像転送0・native／NT残存0。v5比較と制約は[ロードマップ10.47](llm-rendering-authoring-roadmap.md#1047-cpu準備輸送二出力画面データ共有表示の高速化)を参照。以下の旧「最新」「次」は履歴として読む。

10.47の最初の4段階（v4時点の履歴）: [60FPS優先工程の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。同Draw私有準備／全byte比較、公開ComputePair、GBufferImage／center再利用、共有Submitの最初の4段階を追加。pair選択時IR19／Plan18、Catalog v45／21契約／32,758bytes。同Productの段階別比較でS/T GPU4.74→2.89ms、GBufferImageのnative約65.39MiB減、producer Fence3→2。動画600共有Presentは観測49.71FPSで60FPS未達。追加前v4の結果であり、v5／v6とは別Product。

2026-10-07の最新工程（10.46）: [大気・雲の再利用LUTと低解像度評価](atmosphere-volume-performance-progress.md) / [公開C#・cache契約](../spec/atmosphere-volume-performance-v1.md)。一般Retained Computeの依存別再利用、実EyeのSky View LUT、RGB輸送のDepth-aware低解像度評価を追加。同Product・固定時刻の1080p producer各240共有Presentで、大気＋雲GPU中央値16.50→4.75ms（約71%減）、producer wall33.49→21.61ms（約35%減）、通常画像転送0。60FPSは未達で、薄いgeometryの霧／雲欠落と総native allocation約4.08MiB増を記録する。Catalog v44／21契約／32,322bytes、cache使用Planのみ17。次は残るhost／GPU主費用と動画・薄形状品質、dirty CPU表／背景GPU採用待ち、雲lighting LUT／雲影／Temporal。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.45）: [大気LUT・複数散乱・動的世代・Volume Shadow・雲](atmosphere-transport-progress.md) / [公開C#契約](../spec/atmosphere-transport-v1.md)。提案した5工程の初回範囲を公開Shader／Pass／Resourceへ接続。Windows CoreCLR CPU189、Lookup29／Transport15／Runtime16／Cloud50（CPU28含む）確認、owned cold・失敗旧版保持・通常画像転送0・正常回収。Catalog v43／21契約／32,682bytes。1080p GPU描画と1440×810共有Presentを240回確認したが、warm producer中央値33.2229msで60FPS未達。次は再利用LUT／低解像度評価などのGPU費用削減、動的GPU採用待ちと雲品質。以下の旧「最新」「次」は各工程時点の履歴として読む。

最新の描画制作基盤（10.44）: [物理大気の空・太陽光・環境光・遠景合成](atmosphere-sky-progress.md) / [公開C#契約](../spec/atmosphere-sky-v1.md)。同じ球状Rayleigh／Mie・ozone SourceからSky Cube／直接太陽光／IBLとRGB遠景合成を公開Shader／Passへ接続。Windows CoreCLR CPU92／GPU12確認、owned156,394bytes compiler-free cold exact、旧候補保持と4owner568／568回収、実1080p240frame・通常画像転送0を確認。Sample15Pass、数値一枚31.64MiBの論理削減。単一散乱・17高度knot／局所10kmの初回範囲で、雲・複数散乱・動的更新・Native全GPU／他Target・長期60は後続。以下の「最新」「次」は各工程時点の履歴として読む。

最終Catalog v42／21契約はmetadata明確化後32,537bytes、CPU92再確認。計測時の32,549bytes／旧ProductとGPU原本は保持。[実GPU録画GIF](../artifacts/physical-atmosphere/prism-atrium-atmosphere.gif)／[1080p画面PNG](../artifacts/physical-atmosphere/prism-atrium-atmosphere.png)を共有する。録画Captureの時間を通常FPS測定に使わない。

最新の描画制作基盤（10.43）: [GI更新の同期負荷削減](gi-update-hitch-progress.md) / [公開背景準備・計測契約](../spec/gi-update-background-preparation-v1.md)。完全pair保存とprivate Asset検査を背景へ移し、owned GPU全float検査を接続した。CoreCLR対照／改善各34確認passed、開始IPC319／171→17／40ms、採用195／205→122／98ms。同条件各1runで、採用sample約222／161msが残り長期60とはしない。次はfull Snapshot／再検査・reply／audit・consumer／Present境界の同期負荷。以下の「最新」「次」は各工程時点の履歴として読む。

最新の描画制作基盤（10.42）: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-progress.md) / [公開C#・所有と切替契約](../spec/resident-probe-capture-v1.md)。同依存の完全世代でCapture Renderer／Deviceを保持し、共有consumerのDevice／Swapchainを新slot接続へ再利用する。世代ごとに背景laneを解放し、exact新旧connectionの採用／退役ackと保持live／固有回収を分ける。CoreCLR代表対照33／再利用34確認、API54確認passed。Capture3Renderer→1、全Cube bits一致、採用sample間隔約44〜45%減を確認した。gate更新全体は約2.14→3.23秒へ悪化し、候補準備中の約1.41秒sample停止が残る。全体高速化・長期60を認証せず、次はproducer候補Deviceと最終診断Captureの費用を絞る。一般GI品質は後続。以下の「次は常駐Capture」等は各工程時点の履歴として読む。

最新の描画制作基盤: [受理済みSceneからの動的GI・Console共有表示](development-automatic-gi-progress.md) / [公開C#・操作契約](../spec/development-automatic-gi-v1.md)。明示Capture依存と表示世代を分離し、active1＋最新1、背景完全Asset、Play継続と1080p共有表示へ接続。strict stale拒否・exact Restart・正常回収を代表確認。常駐Capture／表示切替の待ち／一般GI品質・長期60は後続。

前工程の描画制作基盤: [Scene変化からの動的GI](dynamic-gi-runtime-progress.md) / [公開C#・遅延契約](../spec/dynamic-gi-runtime-v1.md)。単一Probe・単一bounceを実行中のSource変更へ接続。active1＋最新dirty1、strict／明示age、旧warm保持と取消回収。Console自動scheduler・常駐Capture・多bounceは後続。

前工程の描画制作基盤: [Probe背景更新の遅延分解・Console共有表示](development-probe-background-progress.md) / [公開C#・操作契約](../spec/development-probe-background-v1.md)。必要時にQueueSubmit／Fence待ちを分けて計測し、背景Cache／pacingと最大2候補の段階準備を追加。Play継続・完全Asset受理・consumer終了ack後の旧GPU回収を接続。残る初期化時のhost Submit停止・長期60は進捗に従う。

前工程の描画制作基盤: [Probe更新の停止時間削減](dynamic-probe-hitch-progress.md) / [公開背景API](../spec/dynamic-probe-hitch-v1.md)。offscreen Capture・所有候補準備・旧owner破棄をsingle worker laneへ移し、Source／Revision再検査とidle採用を公開した。

前工程の描画制作基盤: [予算付きProbe更新・完全世代交換・動的GIの初回](dynamic-probe-update-progress.md) / [公開C#・CLI](../spec/dynamic-probe-update-v1.md)。面／texel分割、priority／interval／payload予算、Source／Revision照合と旧表示保持。単一donor・単一bounceの着手で、硬い時間予算・Lumen全品質を完成扱いにしない。

前工程の描画制作基盤: [反射点Motion・材質／照明Temporal](screen-reflection-temporal-progress.md) / [公開C#・CLI](../spec/screen-reflection-temporal-v1.md)。同Objectの別反射点をUV／Depth／法線から拒否し、受理済みappearance変更を次Drawのcoldへ接続。中心hitの対応と全GGX footprintを区別する。

前工程の描画制作基盤: [roughness対応GGX反射filter](screen-reflection-ggx-progress.md) / [公開C#・CLI](../spec/screen-reflection-ggx-v1.md)。GGX／Smithの型付きprimitive、既存hitを再利用する局所gather、明示Probe fallback、範囲検査付き値変更を追加。Windows代表確認と1080p費用は進捗を参照。

前工程の描画制作基盤: [影付き追加出力・照明一括Reload・1080p guide再利用](surface-lighting-residual-progress.md) / [公開C#・CLI](../spec/surface-lighting-reload-and-memory-v1.md)。主出力のShadow共有、関連出力の明示一括更新、既存G-buffer Imageを読む容量削減を追加。計測と未確認範囲は進捗を参照。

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
|[History／MotionのGPU2・Console非同期](render-temporal-inflight-progress.md)|共通scheduled／completed、Frame別Descriptor／Geometry guard／Compute receipt、2枠IPC。4 History画像比較・後Fence失敗／Reset・実Consoleと回収・短期性能の確定範囲|
|[Console接続・Frame別GPU所有](render-thread-inflight-progress.md)|前工程のConsole GPU1／直列IPCとstateless native容量2の結果・原本。History／Motionと非同期IPCの追加結果は上記へ|
|[専用レンダースレッドの初回](render-thread-progress.md)|専用GPU所有、Scene／値の所有packet、Frame2／制御32＋Close別枠1の共通FIFO。初回CPU23／GPU親30／Reload5確認。[最新契約](../spec/render-thread-v1.md)。追加工程の結果は上記へ|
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
|[描画機能のmain統合](rendering-main-integration-progress.md)|10.59と参照品質計画を固定し、mainのBuild／SDK更新を保持して統合。別チャットのQ0／Q1、LearningWalk、ログを除外。確認の範囲とCamera差は専用記録を参照|
|[独立ゲーム用バイナリSDK](binary-game-sdk-progress.md)|DLL／固定依存／生成toolsを配布し、AI参照sourcesをBuildから除外する。Windows x64・8テンプレート・両Runtime。[SDK契約](../spec/binary-game-sdk-v1.md)。受入結果は専用進捗を参照|
|[ビルド操作とスキル](build-interface-progress.md)|人間向けのSDK setup／build、ゲーム生成／単体Buildを整理。[操作ガイド](../spec/build-workflow-v1.md)／[スキル](../.agents/skills/llmgameengine-build/SKILL.md)|
|[Windows Vulkanを維持するWebGPU公開ビルド案](webgpu-browser-build-plan.md)|`codex/webgpu`の実装計画。CoreCLR Editor／共通Slangを維持し、P0 AOT方式→P1 Target別Cook→P2 Shader高速化→P3 Browser実行→P4 CLI／SDK→P5描画拡張。既存4 ShaderはWGSL生成のみ確認済み。各工程は未着手|
|[ゲームとエンジンのBuild分離](game-engine-build-separation-progress.md)|既知Console Sample／SDKの共有engine ILとgame-only MSBuild、両Runtime24case／216検査。MSBuildは短縮、追加照合で総待ち時間は増加。[分離契約](../spec/game-engine-build-separation-v1.md)|
|[Console Buildの入力検査・工具準備削減](console-rebuild-validation-performance-progress.md)|工具snapshotの毎回照合、正常Nativeの入力Graph1回、全hash検査の.NET化。Native変更後24.599→20.405秒・同Source6.253→3.581秒（3交互中央値）。失敗復旧と適用範囲は進捗参照。[Build契約](../spec/console-build-cache-v1.md)|
|[Console内のゲーム再ビルド高速化](console-rebuild-performance-progress.md)|実Console builderの固定mirror・Restore／差分Compile・製品再利用、CoreCLRのmemory hit維持、固定manifestに照合する並列コピー。両ゲームRuntime／生成SDKと失敗時旧Runner保持。[Build契約](../spec/console-build-cache-v1.md)|
|[Build成果物検証の高速化](build-publication-performance-progress.md)|移動後manifest共有、read-lock付き入力digest共有、完全bytes検査の最大4 worker、工程別計測とfresh PowerShell比較。破損・移動直後変更・旧世代保持を確認。[Build契約v2](../spec/build-product-cache-v2.md)|
|[エンジンBuild高速化](build-performance-progress.md)|内容依存のproject別差分Compile、Restore分離、Native工具環境共有、Physics固定Shader/製品再利用。[Build契約v2](../spec/build-product-cache-v2.md)。同Source比較・失敗時旧製品保持・適格性fallbackと限定範囲|
|[反射先検査のTrace重複削減](screen-reflection-source-performance-progress.md)|hit record共有でTraceを一度へ集約。代表GPU区間中央値約18%減、全保持値／RGBA一致とメモリ増・全Post外れ値を記録。[公開C#・CLI](../spec/screen-reflection-hit-sharing-v1.md)|
|[SSR hit・反射先filter・Temporal](screen-reflection-quality-progress.md)|公開投影追跡、反射先ID付き3×3 filter／4 HistoryとProbe反射交換。代表jitter変化42%減、Camera移動／再登録／cut、owned復元と費用・残る縞を記録。[公開C#・CLI](../spec/screen-reflection-quality-v1.md)|
|[実SceneのSSR＋Probe合成とfallback比較](screen-probe-hybrid-progress.md)|公開材質応答・反射項交換、4方式×2Camera。疎ROIの改善とSSRの縞、hidden未評価を記録。Windows代表13確認、旧候補保持・owned復元・通常readback0。[公開C#例](../spec/screen-probe-hybrid-v1.md)|
|[非AABBのDepth補正・fallback比較](probe-depth-parallax-progress.md)|公開Trace／donor方向callbackからBox・未補正ray・outsideを選択。同実形状参照で改善と悪化、誤hit／見落とし・遮蔽制約を比較。両Runtimeとsingle owned cold、pair TPB2容量制約を記録。[公開API・C#例](../spec/probe-depth-parallax-v1.md)|
|[Probe色差の分解・反射先の配置と遮蔽](probe-colour-and-reflection-placement-progress.md)|GPU Cube／BRDF／重みを分け、色差をsamplingへ局在。重要receiverの実hit診断と型付きBox出口、明示SPV／coverageを公開C#へ追加。隠れ寄与の削減と正常寄与を失う代償、旧HDR2条件failedを記録。[公開API・制作例](../spec/probe-colour-and-reflection-placement-v1.md)|
|[反射方向・Box parallax品質評価](static-probe-reflection-quality-progress.md)|公開typed方向をForward／Deferredへ接続。実triangle参照で2Scene・36viewを測定し、AABB補正の効果と不規則Sceneの残差を記録。方向は確認済み、HDR照合2条件はfailed保持。[公開API・評価契約](../spec/static-probe-reflection-quality-v1.md)|
|[ConsoleのProbe配置・Capture条件変更と診断表](development-probe-authoring-progress.md)|公開C# author→共有Bake→照明再Cook→owned TPB2をConsoleへ接続。GPUなしInspect、位置・品質・near/far編集、予算・時間・出所診断、失敗旧warm保持・完全保存／再起動。[制作・操作契約](../spec/development-probe-authoring-v1.md)。単一Deferred Targetの限定範囲|
|[Probe＋遮蔽のCapture共有・積分重複削減](static-probe-shared-capture-progress.md)|同じ公開pair APIでRenderer2→1／Capture12→6／Diffuse積分2→1。全旧Asset・描画維持、限定更新比較で約半減。[観測・所有契約](../spec/static-probe-shared-capture-v1.md)。Console配置変更・診断は上段|
|[実SceneのProbe配置・遮蔽品質・pair更新予算](static-probe-scene-tuning-progress.md)|CPU clearance診断、SPB＋SPVの合計予算／明示Bake／wall計測。斜め壁・柱・戸口の同world SceneでC16／32とbiasを比較。[公開C#・条件と限界](../spec/static-probe-scene-tuning-v1.md)。安全な配置と残る誤遮蔽／光漏れ、更新量を記録|
|[Console／SDKのProbe＋遮蔽Asset統合](development-probe-visibility-progress.md)|TPB2にProbe／SPV1／明示Cube経路を所有し、一つのApplyで両Assetを更新。同pair no-op、旧warm保持、完全保存／Runner再接続。[公開C#・操作契約](../spec/development-probe-visibility-v1.md)。実測の範囲と一般Scene品質を分離|
|[静的Probeの実形状による遮蔽](static-probe-visibility-progress.md)|実6面Depth→数値Cube→公開coverage、SPV1独立保存／出所照合／明示再Bake。Forward／Deferred・旧warm保持・owned coldを確認。[公開C#契約](../spec/static-probe-visibility-v1.md)。Console統合は上段、一般Scene品質は後続|
|[静的Probeの作者coverageとBake budget](static-probe-quality-progress.md)|公開C#でdonorごとの部屋／戸口coverageを構成し、GPUなし見積もり・明示予算・更新判断を追加。Forward／Deferredの実2室比較。[公開契約・C#例](../spec/static-probe-quality-budget-v1.md)。geometry visibilityと一般GI品質は別工程|
|[Console／SDKの静的Probe Asset Reload](development-probe-pipeline-progress.md)|作者のDPV＋SPB1＋明示Cube BindingをTPB1へ保存し、同配置のno-Cook更新、Apply Probe、旧warm保持、完全Snapshot／Runner再接続へ接続。[公開契約・C#例](../spec/development-probe-pipeline-v1.md)。確認範囲と品質の次工程を分離|
|[静的Probeの独立保存と明示再Bake](static-probe-asset-progress.md)|Diffuse／Specularの全mip・recipe・Shadow出所をSPB1へ保存。GPUなしInspect、現在Source照合、旧Assetを保持する明示再Bake、復元ProbeのForward／Deferred使用。[公開契約](../spec/static-probe-asset-v1.md)|
|[2回目: 目標距離の比較](learning-walk-distance-progress.md)|同じ小型Transformer・学習予算で固定8歩と混合4／8／12歩を比較し、初期goal6／10を実操作で評価。共通validation・新raw開始配置・旧成果物保持。[実行入口](../eng/learning-walk.ps1)|
|[通常描画の処理量・同期削減](render-throughput-performance-progress.md)|metadata／hash再利用、有限性scan削減、Deferred共通submit、保守的culling／連続instancing。CPU確保約56〜58%減、通常SourceのConsole／SDKを確認。[実行契約](../spec/render-throughput-optimization-v1.md)。AO／SSR条件fetchと2／3 Presentは測定の悪化も残して明示選択|
|[最初の自前学習実験: Learning Walk](learning-walk-pilot-progress.md)|既存PhysicsWalk上で2固定指示を自前の小型Transformerへ模倣学習。CPU・3学習seed・指示mask対照・未使用raw開始配置・全操作記録。[実行と読む順番](../experiments/learning-walk/README.md)。小規模pilotの範囲と結果を記録|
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

## 10.49 — 大気の背景GPU準備と雲照明LUT

[専用進捗](atmosphere-residual-progress.md) / [公開C#契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)。GPU透過率LUT、local isotropic複数散乱／Lambert ground、Sun／Sky／IBL完全世代、geometry direct in-scatteringへのShadow、公開C#のBox雲という5工程の初回範囲は10.45までに実装済み。10.46の再利用LUT／低解像度評価と10.48のCamera移動／共通Fenceも維持する。

今回の追加は、受理済みoffscreen Sessionの背景GPU候補準備とidle採用、Completionによる候補／旧GPU回収の観測、および公開packed XYZのRetained雲自身の太陽側RGB透過率LUT。LUTは既定32KiBで、共有medium／density変更は完全candidateを使い、未指定の旧直接積分を維持する。Native／node／資源／保存・予算の既存上限を変更しない。主要確認・測定結果は専用進捗を参照する。

Console共有表示への完全大気世代更新、連続Sourceの明示lag／最大age／時間blend、係数別CPU表再利用、雲→地表Shadow／Temporal／3D weather／joint transportは残務。GPU contentionや長期安定60、UE相当品質の完成を背景化だけで認定しない。
