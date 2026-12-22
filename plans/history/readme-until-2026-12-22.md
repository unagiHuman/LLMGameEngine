# 2026-12-22 までの README

README を書き直す前の全文。作業の記録として残し、更新しない。本文の「最新」「次」「現在」は、書いた時点のもの。リンクの相対パスだけ、この場所に合わせて直した。

---

G7の[LOD crossfade](../../plans/instant-game-lod-crossfade-progress.md)を標準SDKへ接続。Sourceなし・空cacheからCoreCLR／NativeAOT／WASM各115条件、両Windows各180Present・実Chrome42条件で近遠／マウス視点移動とLOD遷移を確認。試遊は `pwsh -File eng/play-lod-crossfade.ps1`。opaque固定topology GBuffer限定。

2026-10-22：[G7 Deferred透明合成](../../plans/instant-game-deferred-alpha-progress.md)を追加。共通SortedAlphaLayer／schema11・Vulkan ColorPlan34を通常SDK33profile／995payload・参照2291fileへ接続。Sourceなし・3空cache／空EM_CACHEからCoreCLR／NativeAOT／実WASM各59条件、Host保存／PCM同byte・Scene数値差0。両Windows各180Present・近遠／反転／mouse、renderer257/257・presenter23/23・handle9/9、9PNG組同byte・opaque Depth／ID保持。実Chrome28条件・HDR拒否前後差0／Depth821440pixel一致・実W移動、終了GPU0／audio closed。旧33template303file同byte、不正Plan／Scene11条件拒否。ゲーム側のresize／非同期captureを修正し失敗原本保持。不要な私有中間物／Temp計約5.70GB論理を整理。起動eng/play-deferred-alpha.ps1。単一既定alpha層・shadow／Historyなしの限定対応。custom透明材質／屈折・OIT、動く影／cascade・LOD遷移等と49カテゴリ、写実品質／全frame60FPSは継続。

2026-10-21：[G7 半透明材質のLinear sampler](../../plans/instant-game-alpha-linear-progress.md)を追加。Straight Alpha Surface IR／sRGB decode-before-filterと専用Web Vertexを通常SDK33profile／993payload・参照2286fileへ接続。Sourceなし・3空cache／空EM_CACHEから3Runtime各51条件、材質GPU等34条件・最大絶対差0.000115未満、両Windows各180Present／全回収・9PNG組同byte、実Chrome26条件／近遠・camera移動／終了GPU0・audio closedを確認。初回Web補間不一致の原本を保持して修正。不要な私有中間物／Temp計約4.39GB論理を整理。起動eng/play-alpha-linear.ps1。次はDeferred透明合成。写実品質／全frame60FPS・全49カテゴリは継続。

2026-10-21：[G7 Scene透明・加算合成](../../plans/instant-game-transparency-progress.md)を追加。標準HDR ForwardのAlphaBlend／AlphaAdditiveと共通C#のobject sortを通常SDK33profile／976payload・参照2284fileへ接続。Sourceなし・空cacheから3Runtime各51条件、Host保存／PCM同byte・Scene数値差0を確認。両Windows各180Present・Camera19／移動16、renderer173/173・presenter23/23・handle9/9、9PNG全組同byte・Depth／ID保持。実Chrome26条件・透明／加算の実画素と反対側sort、trusted入力・保存復元・終了GPU0／audio closedを確認。近遠／mouse画像を保持。起動eng/play-transparency.ps1。初回はdefault HDR／Nearest・非交差Mesh。Linear alpha Material／Deferred接続、cascade／LOD遷移と49カテゴリを継続。写実品質／全frame60FPSは未受理・未認証。

# C# LLM-first Game Engine

G7の[既存Scene描画をWebへ接続](../../plans/instant-game-web-scene-progress.md)。SceneGraph／Primitive／所有Texture・RenderSceneBuilderの同じForwardSceneをWindows Vulkan／既存WebGPUで実行する。通常SDK32profileのbrowser-scene／schema33を、エンジンソースなし・個別空cache／空Emscripten cacheから生成・ビルド。CoreCLR／NativeAOT／WASM各39条件、両Windows各180Present、実Chrome17条件で近遠・マウス視点移動・4Object ID・保存復元／音声／解放を確認。試遊は `pwsh -File eng/play-web-scene.ps1`（`-Runtime CoreCLR`／`NativeAOT`も対応）。標準opaque材質の接続。全template・高度な材質／影・Hot Reload／Light／LOD等は継続。

ポン出し制作基盤は[49カテゴリの実装目標](../../plans/instant-game-capability-roadmap.md)に沿って実装中。G7の[共通Game Hostを通常SDKへ統合](../../plans/instant-game-host-sdk-progress.md)し、scene-host／schema31を追加、30profile／653payloadにした。エンジンソースなし・runtime別2空cacheから生成／Buildし、CoreCLR／NativeAOT各46CPU条件・実Window180Present／138更新で入力保留・停止復帰・file保存再開、近遠／マウス回転移動と全回収を確認。試遊は `pwsh -File eng/play-host-sdk.ps1`（`-Runtime NativeAOT`対応）。全SceneのWeb接続、Hot Reload／Light／LOD／Audio等は継続し、全GPU frame／60FPS・写実画質は未認証。

2026-10-15のCloud米の[50Hzピーク試行](../../plans/physics-rice-peak50-progress.md)／[契約](../../spec/physics-rice-peak50-v1.md)：補正の品質到達は9〜11passだが16passでも812〜890Bodyが動くため、単純早期終了はSaveを変える。区間再試行はpair10／鍋12／床0。補正不変pair再利用・Adaptive二重rollback削除・Sphere残差の同一鍋端点2→1評価を実装・比較し、全体とピークの安定利益がなく今回は全案見送り。52report／2600行／104gzip・52比較で全Save29／公開42・17・7／品質／Replay／Load一致、GC／throttle0。通常236入力は`340197c`から不変、安定50Hz未達。[再現・全試作](../../prototypes/physics-rice-peak50/README.md)。以下は各時点の履歴。

2026-10-15のCloud米の[50Hz候補の個別試行](../../plans/physics-rice-aligned50-candidates-progress.md)／[契約](../../spec/physics-rice-aligned50-candidates-v1.md)：探索木stackless＋終端local版、非dyadic支持cutoff、14Dのgap定数除算、Current早期warm、normal88→64B/cold分離を実装・比較したが全体の安定利益がなく全案見送り。通常228C#／8設定は`f73f9fc`から不変。一次48＋別threadCPU24＋実機会観測2＝74report／3700行／148gzip・86比較で全Save29／公開42・17・7／品質／自己Replay25・Load13一致（layoutの行サイズ診断だけ64）。early実hit68.48／43.64件/Tick、CPUもgap・earlyが符号反転、layoutは+.22／+3.33%。木v2の大変動をfield読取へ因果帰属しない。共通tree144／early22 hash、算術cutoff9924／gap57732、layout既存3suiteが合格。初稿focusedのAOT analyzer5errorと順序未seedをv2で修正し原本保持。通常採用0・安定50Hz未達、追加SIMDは配置の利益未確認のため進めない。[再現・全patch](../../prototypes/physics-rice-aligned50-candidates/README.md)。以下は各時点の履歴。

2026-10-15のCloud米の[現行50Hz・全体負荷調査](../../plans/physics-rice-aligned50-audit-progress.md)／[契約](../../spec/physics-rice-aligned50-audit-v1.md)：通常物理228C#／8設定は`7d70d09`から不変。通常OFF mean20.374／24.612ms、42/100Tickが20ms超過で安定50Hz未達。別ONの準備59〜61%・速度22〜23%、finalrepair重複scope6〜7%。私有観測で支持2.20／2.59ms、全gate約5万に対し実深度積約2万・dirty準備約1万／8千と確認。次候補はpreorder木のstackless query、50Hz非dyadic算術（除算償却を要比較）、Current/Future早期打切りとnormal行配置。最終分類Root2千回共有等はscope約0.13msなので低優先。12report／600行／24gzip・比較14組の全Save29／公開42・17・7／品質／自己Replay25・Load13が一致。通常採用0件、観測時間を速度改善へ混ぜない。[再現と観測patch](../../prototypes/physics-rice-aligned50-audit/README.md)。以下は各時点の履歴。

2026-10-15のCloud米の[残留負荷の再計測](../../plans/physics-rice-load-audit-progress.md)／[計測契約](../../spec/physics-rice-load-audit-v1.md)：通常二窓平均23.35／22.57ms、83/128Tickが64Hz予算超過。準備約半分・速度約4分の1。終端static gridの4件batch対象59.4%、Coverage重複葉、鍋guardの再試行を次の対象へ。prepared最大成分999〜1000で単純island分割は難しい。全Save・統計・work一致の診断だけを追加し、通常214C#／7設定は89bc556から不変。[再現](../../prototypes/physics-rice-load-audit/README.md)。以下は各時点の履歴。

2026-10-13のCloud米の[二接触支持block検証](../../plans/physics-rice-contact-block-progress.md)／[契約](../../spec/physics-rice-contact-block-v1.md)：双方unsafeのv1とsafe partnerへの先取りv2を同一DLL OFF／ONで比較。全18reportの品質・自己Replay／Loadと、blockを実行した拒否Stepの公開状態保持が合格。v2の支持チェックは約5.4〜5.5%減だが、全Step初回+4.8%／二回目−5.8%、両窓p95悪化で通常採用見送り。[再構成patch](../../prototypes/physics-rice-contact-block-candidates/README.md)と失敗を含む全原本を保持。通常214C#／7設定は23e5f46（数値b528705）と同一、64Hz未達。次は局所時間分割・静止判定。以下は各時点の履歴。

2026-10-13のCloud米の追加検証：[NativeAOT・固定予測基準・保存幅hintの結果](../../plans/physics-rice-frame-aot-progress.md)／[契約](../../spec/physics-rice-frame-aot-v1.md)。4方式・全32runの品質と自己Replay／Loadは合格。NativeAOTは速度利益未確認、固定予測基準はbox走査約16〜21%省略だが対象時間の改善不安定、保存幅二案は失敗削減と成功substeps増加が相殺するため通常採用見送り。[再構成patch](../../prototypes/physics-rice-frame-aot-candidates/README.md)と全原本を保持。通常214C#／7設定は32567b2（数値b528705）と同一、64Hz未達。次は木query削減と局所時間分割・静止判定・接触block。以下は各時点の履歴。

2026-10-13のCloud米の[局所更新・探索並列の検証](../../plans/physics-rice-local-parallel-progress.md)／[契約](../../spec/physics-rice-local-parallel-v1.md)：二案を実装し保存・再開・品質と全公開work一致を確認したが通常採用見送り。局所案はcommon変更で全域fallbackが約94〜100%、box省略46.44／0Body/Tick。探索並列2／4workerは結果cell48→16bytesのv2も含む全8窓でCurrentDiscoveryが約7.6〜28.1%悪化。初期化費・同期・割当・ばらつきを保持、sourceを復元できる[patch](../../prototypes/physics-rice-local-parallel-candidates/README.md)を保存。通常214C#／7設定はb528705と同一、64Hz未達。次はcommonに依存する全域予測と密集接触の逐次依存を再検討する。以下は各時点の履歴。

2026-10-12のCloud米kernel：[最新進捗](../../plans/physics-rice-kernel-progress.md)／[契約](../../spec/physics-rice-kernel-v1.md)。closest-point投影を範囲限定Int64へ絞り、端点では除算を省略。Step／接触列・候補列等の6methodを最初から最適化tierでコンパイルする。最終214source／7設定、projection149case、Default二W09＋旧CCD／TierOff二W09の全Save29・全公開work42／17／7と自己Replay／Load、fresh160再開／拒否保持が一致。Default平均24.510→21.410ms／34.871→31.143ms（12.65%／10.69%減）だが、二回目median・最大・超過は悪化し新45/64Tickが予算超過、64Hz未達・全Step利益未確定。TierOffはprocess全体の別診断で新16.688／20.001ms、二回目は微増・28/64超過。R2Rと接線zero算術は見送り、全原本とpatch保持。global PGO／GC／affinityは変更せず、cold費・指定methodのdynamic PGO制限とchild JITを明記。次は現在探索・速度解決・Coverageと保守的な時間分割の恒常処理量。Linux managed CPU限定、製品hashと条件は専用進捗へ。以下は各時点の履歴。

2026-10-12のCloud米の変更範囲最適化：[最新進捗](../../plans/physics-rice-range-progress.md)／[契約](../../spec/physics-rice-range-v1.md)。支持の局所速度比較を31,000→255／26,000→218Bodyへ絞り、Order→Supportで15,688／14,640行の再走査を共有。球CCD族の接線を144→112bytesへ縮め、追加bitmapを含む固定payloadを約1.996MiB削減した。最終213source／7設定、全Save／29統計・既存workと新支持6項の自己Replay32／Load16、focused・旧CCD・fresh160再開／拒否保持は一致。最終平均37.901→36.299ms／24.989→26.150msで二回目は悪化、新側52/64Tickが予算超過で64Hz未達・速度利益未確定。現在位置cache・木SIMD二案は対象phaseの利益未確認で通常採用せずpatchと全原本を保持した。同DLL traceのJIT14/64窓・測定GC0は尾の診断で、通常速度へ混ぜない。次はwarmup／ReadyToRun／NativeAOT等でJITの尾と恒常物理負荷を分ける。Linux managed CPU限定、製品hashと詳細は専用進捗へ。以下は各時点の履歴。

2026-10-11のCloud米予測共有：[最新進捗](../../plans/physics-rice-current-prediction-progress.md)／[契約](../../spec/physics-rice-current-prediction-v1.md)。成功Coverageの予測を同じ試行の直後のCurrentDiscoveryへ共有し、初回54,000／二回目64,000Body分の再計算を省略。追加配列なしで丸め・checked順・候補／反復・warm／保存を維持し、全Save／29統計・既存work、各自Replay32／Load16の新Current2項、focused26＋Future16、旧CCD・fresh160再開／拒否保持が一致した。平均18.978→18.876ms／21.382→20.737msだが両窓p95・最大が悪化し、33/64Tickが15.625ms超過で64Hz未達。旧同一DLL対照約15.8%差も保持し全体速度利益は未確定。次は支持の全Body速度比較・copyを変更Bodyへ絞る案。Linux managed CPUの限定結果で、製品hash・原本は専用進捗へ。以下は前工程の履歴。

Cloudの球形米は[現在接触・行準備の再利用](../../plans/physics-rice-preparation-progress.md)／[契約](../../spec/physics-rice-preparation-v1.md)を実装した。endpoint allowance・成功済み距離平方・normal逆質量・摩擦2軸の速度差・支持topology・dt divisorの6箇所で重複準備を削減し、allowance加算91.01%／91.11%、支持edge準備9.89%／11.03%を省略。全Save／29統計・既存workと新7公開workの自己Replay／Load一致、focused・旧CCD・fresh160の再開／拒否保持を確認し、初回normal準備量はprivate診断で別観測する。平均18.933→18.186ms／21.001→20.504ms、二回目p95と旧CCD平均の悪化も保持。31/64Tickが予算超過で64Hz未達、旧同一DLL対照約15.8%差があるため速度利益は未確定。丸め・checked順と反復・既存準備の失効寿命を維持するLinux managed CPUの限定結果。以下は前工程の記録。

米の最適化から[共通物理への反映](../../plans/physics-engine-feedback-progress.md)／[契約](../../spec/physics-engine-feedback-v1.md)を実装した。PhysicsMathとGrainRootでUInt64平方根のhint＋整数確定を共有し、RigidFrictionの初回対角準備でCrossを一接触あたり4回削減。公開API・丸め・例外・保存・反復を維持する契約で、Linux focusedの平方根67,777／対角2,311caseと4World各32Tick・Load/Fork16、米Save／29統計・workの一致を確認。UInt64局所中央値約9%・同process摩擦32pair約14%短縮、初回摩擦悪化を保持し全World利益は未確定。結果は専用進捗へ。Linux managed CPUの対象に限り、GPU／Native／SDKの確認には広げない。以下は前工程の記録。

Cloudの球形米の最新結果は[初期候補共有・Future集合走査](../../plans/physics-rice-roster-progress.md)／[契約](../../spec/physics-rice-roster-v1.md)。Adaptiveの終端grid共有と準備済みrankの省略でFuture pair訪問を39.38%／39.26%削減。全Save／29統計・品質とFuturePairVisits／SubsetRosterVisits以外の既存work、自己Replay／Loadと旧CCDを維持。平均21.932→20.535ms／24.177→23.486ms、二回目p95は悪化し42/64Tickが15.625ms超過。64Hz未達で、同一DLL対照約15.8%差があるため全Step速度利益は未確定。次は現在接触discoveryとnormal／friction／supportの更新範囲・二重準備削減。Linux CPUの限定結果で、GPU／Native／SDKは未認証。以下は前工程の記録。

Cloudの球形米の最新結果は[同位置retryの幾何再利用](../../plans/physics-rice-geometry-progress.md)／[契約](../../spec/physics-rice-geometry-v1.md)。Adaptiveのpair gapと鍋sample／lazy normalを再利用し、pair gap評価を20.69%／26.23%削減。最終stage3の非trace平均21.711→21.117ms／24.296→23.287ms、全Save／29統計・既存work・品質を維持し、各自Replay32／Load16suffixはGeometryWorkも一致。43/64Tickが15.625ms超過で64Hz未達、同一DLL対照約15.8%差のため全Step速度利益は未確定。次は初期grid／Future候補rosterの訪問量削減。refitは約0.04ms。以下は前工程の記録。

Cloudの球形米の最新結果は[予測共有・整数AABB SIMD](../../plans/physics-rice-simd-progress.md)／[契約](../../spec/physics-rice-simd-v1.md)。追加配列なしのpending共有とAdaptive限定AVX2を実装。計測付きcollector局所中央値は約半減、全Save／29統計・品質・再開・旧CCD一致。全Step速度利益は未確定、64Hz未達。測定の悪化・同一DLL対照も保持する。次はtree query／refitと現在接触の幾何準備。以下は前工程の記録。

Cloudの球形米の最新結果は[候補証明・摩擦行走査](../../plans/physics-rice-adaptive-frontier-progress.md)／[契約](../../spec/physics-rice-adaptive-frontier-v1.md)。dense Future→guard集合再利用と摩擦subsetで、同条件平均21.667→20.262ms／23.977→23.043ms。全Save／29統計・品質・再開・旧CCDを維持し、64Hzは未達。次は初回domain／現在接触の幾何準備。以下は前工程の記録。

Cloudの球形米の続きは[候補探索・支持行走査の最適化](../../plans/physics-rice-adaptive-scan-progress.md)／[走査契約](../../spec/physics-rice-adaptive-scan-v1.md)。空間索引と変更依存の伝播でleaf検査83〜85%／支持gate33〜36%を削減し、全Save／29整数統計を維持。全Tickの速度利益は未確定で、15.625ms/Tickは未達。次段階は候補証明と接触行準備の更新範囲削減。

Cloudの球形米最適化は[支持・衝突と時間分割の再構成](../../plans/physics-rice-adaptive-progress.md)／[v9契約](../../spec/physics-rice-sphere-adaptive-v9.md)。明示SphereAdaptive／W09で全体の分割と全接触再準備を減らし、1,000粒のあおり平均を26〜32%短縮した。15.625ms/Tickは未達。Linux CPUの品質・保存再開・旧CCD互換を確認し、Windows描画は未確認。

AI向けの制作サンプル素材は[素材一覧](../../assets/showcase/README.md)／[JSON索引](../../assets/showcase/ai-samples.json)。炎エフェクトの`vfx.campfire-volume-flow`は、体積炎・流れる煙・火の粉の公開C#、実録画preview、調整点を[Sample](../../assets/showcase/vfx-fire-lab/README.md)に収めている。

エンジンSDKとゲーム単体のビルド方法は[操作ガイド](../../spec/build-workflow-v1.md)。初回は `eng/engine.ps1 sdk setup`、配布エンジンは `sdk build`、独立ゲームはSDKの `new-game.ps1`／`build-game.ps1` を使う。[ビルドスキル](../../.agents/skills/llmgameengine-build/SKILL.md)も利用できる。

物理の最新追加は[ControllerのLoad応答改善](../../plans/physics-controller-load-performance-progress.md)。受理済み状態のコピー・保存・保留編集で証明を再利用し、実ConsoleをCoreCLR94.0→48.5秒／NativeAOT102.6→53.0秒へ短縮した。外部の全履歴・幾何検査と完全保存を維持し、両Runtime各132検査、4別PID128Tick、SDK8・画像一致・正常回収を確認。[再利用条件と計測契約](../../spec/physics-controller-load-performance-v1.md)。全履歴コストが残り、応答は現在も数十秒かかる。以下の証明削減・90秒Loadを「次」とする記述は直前工程の履歴として読む。

物理の最新追加は[可変ControllerのGame／Lab／SDK Console](../../plans/physics-mutable-controller-development-progress.md)。新Controller sceneにMUTCGM01／PHYLAB15／SDK8、支持地形の完全owner表示、地形・Capsule編集、完全保存／Replay／Reloadを接続した。Windows両Runtime・実GPUは独立入力snapshotの2段階で10,248検査・10別PID128Tick・85全bytes比較、公開SDK8の実起動／復元／通常closeは終了処理変更後の別21検査に成功。旧SDK7の公開起動／通常closeも別33検査で確認。[制作契約](../../spec/physics-mutable-controller-development-v1.md)を参照。起動は `eng/engine.ps1 physics lab --scenario MutableController --output <new>`、`physics console --profile controller --output <new>`、生成は `project create --template PhysicsMutableControllerDevelopment`。次は証明の重複削減・実操作性能測定、その後にdynamic押し返し／回転床。

前工程の[可変地形とCapsule ControllerのSession](../../plans/physics-mutable-controller-progress.md)。地形削除・再生成・Body編集時のGround再probeと段差途中経路の解除、完全owner付き保留床target、MUTCTL15の保存・復元を公開C#／一般ECSへ接続した。Windows CoreCLR／NativeAOTの計8,200検査、4別PID128Tick、42全bytes比較が一致。[限定契約とC#例](../../spec/physics-mutable-controller-v15.md)、確認は `eng/verify-physics-mutable-controller.ps1 -OutputDirectory <new>`。後続の新Controller sceneの可視Lab／Game／SDK Consoleは上記へ接続済み。dynamic押し返し・回転床・長期性能／他Target・G5は残る。以下の「次Controller」等は各工程時点の履歴として読む。

前工程の[可変地形・Body編集のLab／SDK Console接続](../../plans/physics-mutable-authoring-development-progress.md)。Plane／Mesh生成・削除、Body形状・寸法・質量編集、所有Cook／raw CAS、完全保存・ReplayをGame3／SDK7／Lab14へ接続した。Windows両Runtime・生成SDKを含む5,400検査、14別PID128Tick、88全bytes比較・実GPU候補交換／回収を確認。[公開C#の制作例](../../spec/physics-mutable-authoring-development-v3.md)を参照。起動は `eng/engine.ps1 physics lab --scenario MutableBodies --output <new>`、`physics console --profile mutable --output <new>`、生成は `project create --template PhysicsMutableDevelopment`。確認は `eng/verify-physics-authoring-development.ps1 -OutputDirectory <new> -Gpu`。次は可変地形とControllerの連携、dynamic押し返し／回転床。長期性能・ARM64／他Target・物理Alpha全体のG5は残る。数値基盤は[Session v14進捗](../../plans/physics-mutable-authoring-progress.md)。以下の「次制作接続」等は旧工程時点の履歴として読む。

描画の最新追加は[公開Directional Shadow](../../plans/directional-shadow-progress.md)。ゲーム側の標準C#でDepth producerと型付きVisibilityを構築し、対応LightのDirectだけへ接続できる。Nearest／3×3 PCF、GPU Graph、所有保存・別PID復元を両Runtimeで確認した。[AO／SSR統合](../../plans/spatiotemporal-screen-space-progress.md)と[静的Probe GI](../../plans/static-diffuse-probe-progress.md)の公開組み立て方針を維持する。次は[複数Depth ResourceからのCascade](../../spec/shadow-resource-extension-plan.md)。一般品質／長期性能・UE全体の完成は別工程。

物理の最新追加は[可変JointのSession／Lab／SDK接続](../../plans/physics-mutable-joints-progress.md)。Ball Socket／Hingeの生成・削除、古い寿命の拒否、完全保存／Replayを可視Lab・Console・SDK6へ接続した。Windows両Runtimeの数値各2,473検査、制作統合3,764検査・14別PID128Tick、公開CLI92検査に成功。起動は `eng/engine.ps1 physics lab --scenario MutableBodies --output <new>` と `physics console --profile mutable --output <new>`、生成は `project create --template PhysicsMutableDevelopment`。地形・Body定義編集は次工程、長期性能・他Target・G5は別確認。以下の一般Joint未接続記述は旧profile時点の履歴として読む。

物理の最新追加は[可変Bodyの可視Lab／SDK Console接続](../../plans/physics-mutable-development-progress.md)。Sphere／Box／Capsuleの生成・削除・ID再利用、UUIDと完全handleの表示、保留入力を含む保存／Replay、実Method／NativeAOT候補交換を接続した。`eng/engine.ps1 physics lab --scenario MutableBodies --output <new>`、`physics console --profile mutable --output <new>`で起動し、`project create --template PhysicsMutableDevelopment`でSDK5を生成できる。Windows両Runtimeの新Profile統合は1,828検査・6別PID128Tick再開・実GPUに成功。[可変Session基盤](../../plans/physics-mutable-session-progress.md)と[限定契約](../../spec/physics-mutable-development-v1.md)を参照し、一般Joint／地形編集、長期性能・G5とは区別する。

SDK／Consoleの物理開発は[一般ECS・SDK Console / Reload](../../plans/physics-ecs-development-progress.md)。安定ComponentId/FieldIdの複数Component、構造コマンド、RNG、保留状態を含む完全保存を公開し、Entity/Field編集・Save/Load/Replay・Method/Build更新を可視Consoleへ接続した。SDK v4は`project create --template PhysicsWalkDevelopment`、Sampleは`eng/engine.ps1 physics console --output artifacts/physics-ecs-dev/<new>`で起動する。物理rootは固定。WindowsでSample/SDK両Runtime各2,507 CPU検査、8別PID128Tick再開、4 Console/Reloadケースを確認。全Source保存点の認証とは分け、検証結果と範囲はリンク先を参照する。以下の一般ECS/SDK Console未接続の記述は先行profileの履歴として読む。

物理の最新追加は[Physics Walkのゲーム側・SDK接続](../../plans/physics-walk-game-progress.md)。動く床からCapsuleを歩かせ、段差へ到達する64Hzの最小ゲームを公開C# APIで構築した。歩行/Jump・入力記録・pose描画・保留入力を含む完全Save/Load/Replayを利用できる。Sample/生成SDKのCoreCLR/NativeAOT各451検査・全状態/画像一致・8別PID再開を確認。`pwsh -File eng/engine.ps1 physics game --output artifacts/physics-game/<new>`で起動し、`project create --template PhysicsWalk --name MyWalk --path games/MyWalk`で同じゲームを生成できる。[起動と操作](../../src/Samples.PhysicsWalk/README.md)を参照。SDK Console/Reload・一般ECS・G5の完成は後続で、以下のSDK未接続記述は履歴として読む。

物理Session基盤: [固定Entity Physics Session](../../plans/physics-session-progress.md)。Entity宛の入力・移動床target、Body/Mesh姿勢・Ground/Trigger対応、保留入力/段差途中の完全保存を追加。Windows両Runtime/repeat各55,811検査・全17,319行一致。一般ECS/SDK・Console統合は後続。[契約と制作例](../../spec/physics-session-v10.md)。

描画の最新追加: [16ステップ構成の容量削減と1080p実測](../../plans/screen-capacity-and-1080p-progress.md)。公開Shader / Pass / ResourceのSSR16 / 4を367,967 Bで保存し、実AOを含む新構成も412,875 Bで所有する。相対Hi-Zと明示Buffer予算を追加し、Windows両Runtimeの6秒実Presentは各84.02回/秒、通常画像転送0。[公開APIと保存契約](../../spec/screen-capacity-and-1080p-v1.md)。長時間安定60・Console / SDKへの新構成接続は別工程。

2026-10-04、静的Triangle Mesh / BVHを追加。決定論Cookした有限地形にSphere/Box/Capsule/Compoundを接触させ、摩擦・Joint・Sleep・完全保存へ接続した。Windows両Runtime/repeat各46,404検査・14,794行bytes一致、Terrain Lab両Runtime各282検査/実GPU/正常終了後live0を確認。[結果・API・制約](../../plans/physics-static-mesh-progress.md)を参照。起動は`pwsh -File eng/engine.ps1 physics lab --output artifacts/physics-lab/<new> --scenario Terrain`。Mesh CCDとCapsuleの一部patch外支持は明示拒否し、一般Mesh/G5の完成とは扱わない。以下のMesh未実装記述は各時点の履歴として読む。

History付き描画PlanをConsoleへ所有保存し、再起動後はHistoryを初期化して再蓄積できる。Previewから完全診断を取得してもHistoryを進めず、独立した1920×1080 GPU共有表示にも接続した。[使い方・結果](../../plans/development-history-progress.md) / [契約](../../spec/development-history-v1.md)。

2026-10-04、Joint付き新形状CCDを追加。Ball Socket/Hinge・limit/MotorとSphere/Box/Capsule/Compoundを併用し、連結bodyへImpulseを伝播する。Windows CoreCLR/NativeAOT各44,284検査・14,162行bytes一致と別PID128Tick再開、Lab各179検査/実GPU/通常終了後live0を確認。[結果・API・制約](../../plans/physics-joint-ccd-progress.md)を参照。可視例は`pwsh -File eng/engine.ps1 physics lab --output artifacts/physics-lab/<new> --scenario JointCcd`。最大32拘束行・位置補正予算・近接帯の限定契約で、一般ragdoll全姿勢やG5の完了ではない。下記のJointCCD未実装記述は履歴として読む。

2026-10-04、新形状CCD・Sleep/Island・可視Physics Labを追加した。Sphere/Box/Capsule/Compoundの回転sweep、島単位のsleep/wake、完全保存と入力Replayを利用できる。Windows両Runtime各42,305物理検査・13,785行bytes一致、Lab各160検査/実Vulkan/通常終了後live0を確認。[結果・Lab起動・制約](../../plans/physics-activity-lab-progress.md)を参照。起動は`pwsh -File eng/engine.ps1 physics lab --output artifacts/physics-lab/<new>`。Joint付き新CCD・Mesh/一般World統合・ARM64/G5/正式保存点は後続。下記の物理未実装記述は各時点の履歴として読む。

2026-10-04の物理分岐では、Capsule・Compound/full慣性・子ID・全保存・小型ラグドールを追加した。Windows両Runtime/repeat各41,715検査、全13,501行と別PID128Tick再開を一致させ、2m落下512Tickの接触/Joint精度を確認。[実装・API・制約](../../plans/physics-shapes-progress.md)を参照。可視Lab/新形状CCD/Sleep/Island/ARM64/正式受入は後続で、以下の旧進捗は各時点の履歴として読む。

独立したC#ゲームエンジンの開発リポジトリ。Windowsを基点に、固定小数点、Vulkan描画/Compute、正規Scene入力、ECS、CLI、Win32 GameView、Component生成とRuntime限定編集を実装している。他Platformを意識し、未実行Targetは未検証とする。
W11では橋・扉・障害物の小型3Dコース、固定入力の失敗→Scene変更→成功→復元、perspective/depth付きGameViewを追加した。[W11の進捗と起動](../../plans/w11-progress.md)を参照する。旧1軸proxyも維持。一般接触物理とMobile Hostは未実装。
W12〜W20ではRepository検索/Roslyn/Context/MCP、Telemetry、限定glTF cook、別Runnerの診断Console、Checkpoint/Replay差分を追加した。[実行証拠と残課題](../../plans/w12-w20-progress.md)を参照する。検索性能とlog負荷、G2の未測定指標は機能受入と分ける。
W21〜W28では限定HostのData/Undo/FieldId移行、CoreCLR method/collectible ALC、実CoreCLR/NativeAOT再起動、GPU Mesh/Texture/Shaderの交換・Fence回収を追加した。Source `4f2dfd4`のfresh clone両Runtime/実GPU・同SourceのGitHub CPU CIで100cycle受入、独立監査と証拠ZIP保存を確認した。[進捗と残課題](../../plans/w21-w28-progress.md)と[使用範囲](../../spec/reload-alpha.md)を参照する。単一実行Threadの限定Reload Alphaで、一般World Snapshot・可視操作・他Targetの認証は後続。
P6 W65〜W76では、Graph・opaque PBR・shadow・CPU skin・実instancing、Asset cache、Input/UI/audio、Scene/Prefab/保存移行、固定Stateの公開APIテンプレート、画像比較候補、Inspectorを追加した。独立した小型ゲームGravity Gateは、新しい1球対floor/static AABBのQ32.32物理を使う。Source `7cb0996` のfresh clone両Runtime/実GPU/ゲーム/配布版と[同Source CPU CI](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36881989751)が成功した。[進捗・起動・検証範囲](../../plans/p6-progress.md)を参照する。W29〜W64の汎用Physics/G5、Metal/Mobile/XR/G6、全Target G7は未認証。

追加の開発Console・Reload統合はSource `03c3186` でGravity Gateと公開SDK v2生成ゲームへ接続し、Windows両Runtimeのfresh clone・実GPUと[同Source CPU CI](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36928867563)で主要経路を確認した。Play/Pause/Step/Reset、Data/Undo、Asset更新、CoreCLR method更新、NativeAOT再ビルド/全State復元を利用できる。[起動手順・結果・制約](../../plans/p6-development-progress.md)を参照する。追加の保存監査・再梱包はユーザー指示で後回しとし、通常開発は変更範囲の検証後に次へ進む。

通常再生は[軽量プレビュー](../../spec/development-preview.md)でGameStateとColorを転送し、GPU readbackもColorだけを取得する。返信のblock読み取り、画像のバイナリ転送、描画準備のstatic cacheを使い、完全Snapshot/診断情報は操作時に取得する。履歴増加後の完全返信は重複canonicalだけを省いて4MiBのwire上限を維持する。Windowsの短い記録入力では約59〜63 WM_PAINT/秒、5秒warmup＋55秒の継続観測では約64 TPS・約58〜59 WM_PAINT/秒。長時間60回/秒の目標は未達、物理モニターPresent性能とさらに長いセッションは未検証。[主要経路・GC/メモリ・条件](../../plans/p6-development-progress.md)を参照。日常確認は`eng/verify-preview-performance.ps1 -Gpu -SdkV2`。

録画入力のprivate Tape hashを再利用し、通常previewは軽量候補とTick履歴だけを蓄積して、完全Snapshotをstrict操作時に組み立てる。両Runtime/SDK v2 CoreCLRの主要経路を確認し、55秒のゲーム側累積allocationは前回比約75〜76%減。表示は約59.4〜59.7 WM_PAINT/秒で60目標は未達。[結果・GC負荷・残課題](../../plans/p6-development-progress.md)を参照。今回の確認は`eng/verify-preview-state.ps1 -Gpu -SdkV2`。
Consoleのメタデータ出力とprivate画像バッファの再利用も追加した。両Runtime/SDK v2 CoreCLRの主要経路を確認し、55秒のConsole累積allocationは前回比約85%減、Runner約59〜60%減。平均61.9〜62.7 WM_PAINT/秒、全5秒窓60以上はSample CoreCLRだけで、NativeAOT/SDKの安定60回/秒・物理Presentは未認証。[結果・条件](../../plans/p6-development-progress.md)を参照。日常確認は`eng/verify-preview-buffers.ps1 -Gpu -SdkV2`。

ログ出力も改善した。Preview原本を3本の追記ログへまとめ、Telemetryの数値を内部で保持し、旧Runnerの履歴は返信前に差分commitを保存する。両Runtime/SDK生成ゲームの主要経路、実Kill復元を確認済み。約1分のPreviewログファイルは前回約1.1万から3本へ削減し、全行を保持する。CoreCLRのlog負荷5%目標と安定60表示は未達を保持。[結果・条件・確認コマンド](../../plans/log-output-progress.md)を参照。

追加で、旧Diagnostics返信をTelemetryのprivate ringから直接UTF-8出力し、Consoleの要求JSON+LFも非同期送信の完了まで保持する領域へ再利用した。両Runtime CPUとSample両Runtime/SDK v2 CoreCLRの短い実GPU主要経路を確認済み。限定したencoding部品の一時確保削減であり、全engineのzero allocationやW20の5%/安定60達成とは区別する。[結果・日常確認](../../plans/log-output-progress.md)を参照。

## 参照入口

[公開Sampling API](../../spec/shader-sampling-v1.md)を追加し、ゲーム側のC# ShaderからTexture・中間色の任意UV/Mip・同frame Depthを参照できる。名前付きBinding、色空間、GPU依存・寿命、Uniform更新と候補失敗保持を検査する。Windows CoreCLR/NativeAOT各202検査・実GPUと全34 Rendererの回収を確認した。[結果と次の基礎](../../plans/shader-sampling-progress.md)を参照する。

LLMと人間がThree.jsのように描画全体を公開C#から組み立てることを基本ルールへ追加した。[Scene・色Passの公開APIと実装結果](../../plans/render-composition-progress.md)、[コード例・CLI・契約](../../spec/render-composition-v1.md)を参照する。現在は名前付きSceneと、2色/Depth/任意Uniformを使う色Passの分岐・合成を実GPU実行できる。

次の実装で、Material／Post／効果設定を開発ConsoleのVisualへ保存し、Preview・完全Capture・別Runner復元・候補失敗時の旧ペア保持へ接続した。`render pipeline build/verify` と `project open --pipeline` で利用できる。WindowsのSample両Runtime／SDK v2 CoreCLRの実GPU主要経路を確認し、19 Rendererの正常回収を確認した。[使い方・結果・制約](../../plans/development-pipeline-progress.md)を参照。Consoleは同一extent16〜256、Neural／独立extent／Historyは後続。以下の未接続の記述は各実装時点の履歴である。

可変解像度・HDR・Bloom・色調整・FXAA・実学習済みFSRCNN x2のopt-in描画API/CLIも追加した。Windows両Runtimeで各132検査と実GPU主要経路に成功。Neuralは今回の画像で通常拡大より画質/時間が不利なため選択式。既存Consoleの既定描画へはまだ接続していない。[起動・結果・制限](../../plans/render-pipeline-progress.md)を参照。

型付きC# Shader DSL→正規IR→Slang→Cook済みPackageを、実VulkanのPostへ接続した。`shader build/inspect`と`render capabilities/inspect`で局所診断でき、公開Session APIで候補の失敗保持・交換・旧資源回収を行える。Windows CoreCLR/NativeAOT各176検査・実GPUの主要経路を確認した。[使い方・結果・残る依存](../../plans/shader-authoring-progress.md)を参照。

「1〜8まで出来るところまで」の継続指示で、opaque MaterialのVertex/Fragment DSL・Cook、RGBA8 Texture2D/mip/filter、Material候補交換とFrame→Shaderの出所診断を追加した。Windows両Runtime各149検査と実GPUで主要経路を確認し、各14 Rendererのlive0/allocation0。旧Console/SDK v2にはnearest Texture v2交換・Preview・完全Snapshot/別process復元を接続した。[追加機能・CLI・工程別残務](../../plans/rendering-expansion-progress.md)を参照。新Pipeline全体のConsole統合、GI/反射/Fog、Present/時間方向/大規模World/他Targetは残る。並行した[決定論的Physics基盤](../../plans/physics-foundation-progress.md)は複数Sphere/静的AABB、接触/摩擦/完全Snapshot/Queryを追加し、両Runtime各265検査と1,344 Tick一致を確認した。

- [計画書](../../plans/README.md)
- [LLMを前提にした描画開発環境の長期設計](../../spec/llm-rendering-development-architecture.md)
- [UE機能対応・依存・段階計画](../../spec/ue-rendering-capability-roadmap.md)
- [型付きShader制作・Cook・描画Inspect・候補交換](../../plans/shader-authoring-progress.md)
- [Material/Texture拡張・Console統合と1〜8の残務](../../plans/rendering-expansion-progress.md)
- [Console Texture v2のSample/SDK主要経路](../../plans/development-texture-v2-progress.md)
- [ConsoleのMaterial/Post/Pipeline保存・復元とCLI](../../plans/development-pipeline-progress.md)
- [Console GPU Game View・1080p表示・起動・実測](../../plans/development-gpu-game-view-progress.md)
- [複数Sphereの決定論的Physics基盤](../../plans/physics-foundation-progress.md)
- [現在の週・次の作業](../../plans/current-week.md)
- [C#決定論的Physicsの分岐計画・最小基盤と検証](../../plans/deterministic-physics-plan.md)
- [Quaternion/慣性・自由回転剛体の実装と検証](../../plans/physics-rotation-progress.md)
- [回転Boxの衝突判定・接触角Impulseと完全再開](../../plans/physics-contacts-progress.md)
- [摩擦・warm start・Joint・限定CCDの実装と検証](../../plans/physics-dynamics-progress.md)
- [Capsule・Compound・小型ラグドールの実装と検証](../../plans/physics-shapes-progress.md)
- [新形状CCD・Sleep/Island・可視Labの起動と検証](../../plans/physics-activity-lab-progress.md)
- [静的Triangle Mesh / BVH・Terrain LabのAPIと検証](../../plans/physics-static-mesh-progress.md)
- [描画パイプライン・Neuralの起動と進捗](../../plans/render-pipeline-progress.md)
- [Day 1の結果と残課題](../../plans/day1-report.md)
- [W1の追加作業](../../plans/w1-progress.md)
- [W2の数値試作と検証](../../plans/w2-progress.md)
- [W3の描画・Reload成立性と検証](../../plans/w3-progress.md)
- [W3の試作仕様](../../spec/rendering-reload-prototype.md)
- [W3の技術判断](../../adr/0003-w3-vulkan-and-reload-feasibility.md)
- [W4以降のWindows核の進捗](../../plans/windows-foundation-progress.md)
- [Windows核の受入条件](../../spec/windows-foundation-acceptance.md)
- [W11の3Dコース・Scenario・起動](../../plans/w11-progress.md)
- [W11の試験前受入](../../spec/w11-course-acceptance.md)
- [W12〜W20の検索・診断Alphaの進捗](../../plans/w12-w20-progress.md)
- [W12〜W20の試験前受入](../../spec/w12-w20-windows-acceptance.md)
- [Repositoryと診断Alphaの使用範囲](../../spec/repository-diagnostics.md)
- [W21〜W28 Reload Alphaの進捗](../../plans/w21-w28-progress.md)
- [Reload Alphaの事前受入](../../spec/w21-w28-windows-acceptance.md)
- [Reload Alphaの公開経路・使用範囲](../../spec/reload-alpha.md)
- [P6の制作基盤・Gravity Gate・実行証拠](../../plans/p6-progress.md)
- [新ゲームの開発Console・Reload統合](../../plans/p6-development-progress.md)
- [P6の事前受入](../../spec/p6-windows-acceptance.md)
- [Windows初期使用範囲とG0の未検証](../../adr/0004-windows-foundation-selection.md)
- [数値候補の契約・試験基準](../../spec/numeric-prototype.md)
- [数値候補の採否記録](../../adr/0002-w2-fixed-point-candidate.md)
- [v1要件](../../spec/requirements.md)
- [Platformの目標と実測状態](../../spec/platform-matrix.md)
- [依存候補と未検証項目](../../spec/dependency-candidates.md)
- [証拠の保存運用](../../spec/evidence-policy.md)
- [SDK・Windows SDKの採用理由](../../adr/0001-day1-dotnet-and-windows-toolchain.md)

## Windowsでの再現手順

新規ゲームの作成と既存ゲームのオープンはエンジンCLIから行える。

```powershell
pwsh -File .\eng\engine.ps1 project create --name MyGame --path .\games\MyGame
pwsh -File .\eng\engine.ps1 project open --path .\games\MyGame
```

Windows x64の開発SDK v2テンプレートを生成し、オープンすると開発Consoleを起動する。フォルダ・`engine-project.json`・`.csproj`で選択でき、CLI終了後もConsoleは動作する。Runtimeの選択、初回lock、制約は[プロジェクトCLI](../../spec/project-cli.md)を参照する。

PowerShell 7以上、Visual StudioのC++ x64 tools、公式NuGetへの接続が必要。
プロジェクトルートで実行する。

```powershell
pwsh -File .\eng\bootstrap.ps1
pwsh -File .\eng\bootstrap-shaders.ps1
pwsh -File .\eng\verify.ps1 -Gpu
```

`bootstrap.ps1`は固定した.NET SDKを`.tools/dotnet`へダウンロードし、Microsoftのリリース情報にあるSHA512を確認して展開する。
既存のシステムSDKやPATHは変更しない。
`verify.ps1`はlocked restore、CoreCLR/NativeAOT起動、各3155数値検査とraw一致、Shader/Component再生成、CoreCLRメソッド更新、Scene/ECS/保存Transaction/Runtime編集、W11の固定入力3Dコース・合法変更・復元を確認する。`-Gpu`で実GPU三角形/Shader交換、Compute、実Win32操作とGameView画像・State、3D perspective/depth対照を検証する。GPU不在のCIではGPU/UI操作を省略し、未検証と記録する。
W20までのRepository/Roslyn/Context/MCP、Telemetry、glTF cook、Checkpoint/Replay差分も全体検証へ含める。`-Gpu`では別Runnerの画像・Stateと実Kill後のConsole保持を確認する。検索p95とlog負荷を別欄で測定し、G2の未取得指標はnull理由を残す。
W28までの限定Host Data/Undo/schema/method/ALC/実再起動も含む。`-Gpu`で各RuntimeのMesh/Texture/Shader各100交換、invalid候補と実compiler失敗の旧画像保持、Fence/資源ledger/Dispose0を測る。CoreCLR/AOT二つの実処理Buildを保存し、100再起動では事前Buildを交互に使う。
P6の両Runtime CPU/新プロセス保存復元・v1移行・別game生成/Build・NativeAOT配布版起動も含む。`-Gpu`はP6の実Vulkan Color/Depth/ObjectId/PNG・影・skin・instancing・32性能sample、Win32ゲームUI/PCM/Inspector、live保存の別PID復元、配布版の既定Shader起動を追加する。比較はcandidateのまま行い、承認baselineの更新は行わない。
NativeAOT用のWindows SDKは復元専用projectに分離し、EngineのRuntime依存に加えない。

Shader compilerは公式Slang 2026.19をworkspaceへ取得しarchive SHA256を固定する。実binとarchiveのbyte一致もbuild時に確認する。システムのcompiler/PATHを変更しない。
結果は毎回、新しい`artifacts/windows-foundation/run-<UTC時刻>/`に保存する。同じ証拠フォルダは再利用しない。W1〜W3の証拠は旧パスで保持する。
`report.json`に実行コマンド、終了結果、起動metadata、ソースと生成物のSHA256を記録する。
Commitが無い場合、sourceRevisionはnullと理由を記録する。

NuGet依存を意図的に変更する際だけ`-UpdateLocks`を指定し、lock差分と変更理由をレビューする。
通常の確認とCIはlock更新を行わない。

ソースをCommit済みで、作業ツリーがcleanな場合は、同じPC上の新規cloneでも確認できる。

```powershell
pwsh -File .\eng\verify-clean.ps1 -Gpu
```

この確認では保存済みCommitをGit bundleへまとめてからcloneし、NuGetのpackages/HTTP/scratch/plugins cacheとbuild生成物を引き継がない。既存の公式SDK ZIPがある場合はコピーし、SHA512を再検証して新しいSDKとして展開する。
Slang archiveも固定hashを再確認して新しく展開する。証拠は`artifacts/windows-foundation/clean-<UTC時刻>/`。同じPCのOS/native toolchainを利用するため、別PCやhosted CIの検証とは分ける。W4〜W10の保存Source `3e2f836`で実GPUを含む拡張版の新規clone再現を確認済み。詳細は[Windows核の進捗](../../plans/windows-foundation-progress.md)。
W11の保存Source `e1b2230`も新規clone・実GPU・GitHub CPU CIで確認済み。固定入力は初期FALL Tick17、橋と扉の変更後SUCCESS Tick55、復元後は初期の全State一致。[起動手順と証拠](../../plans/w11-progress.md)を参照する。
W20の保存Source `bae20ca`も新規clone・両Runtime・実GPU・[CPU CI](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36840309154)で先行受入。検索87/診断82統合検査成功、検索p95は目標達成、log負荷≤5%とG2の未測定指標は残る。[診断Consoleの起動と証拠](../../plans/w12-w20-progress.md)を参照する。

数値試験はBuild済みRunnerに`--numeric-probe tests/numerics/vectors-q32.32-v1.json`を渡して実行する。rawはJSON文字列で保存する。ARM64比較と正式な数値形式の採否は後続作業。

## 現在の構成

|パス|役割|
|---|---|
|`src/Engine.Core`|C#起動入口、Q32.32と1軸運動のW2 prototype|
|`src/Engine.Runner`|CoreCLR/NativeAOTのHostと数値検証CLI|
|`src/Engine.Rendering.Vulkan`|W3のVulkan offscreen三角形、Windows system loader、GPU readback|
|`src/Engine.Rendering.Probe`|Shader交換/拒否・実画像の検証CLI、CoreCLR/NativeAOT|
|`src/Engine.Reload.Probe`|固定SDK Roslynのdelta生成・CoreCLR method更新。AOT更新は対象外|
|`src/Engine.Contracts` / `src/Engine.Authoring`|stable UUID、bounded JSONC検証、readonly IR/compile map、正規化|
|`src/Engine.Foundation.Probe`|凍結したScene入力とECSの受入を両Runtimeで確認|
|`src/Engine.Simulation`|1軸固定Tick、World内generation handle、型別Storage/Deferred、Headless replay|
|`src/Engine.Commands` / `src/Engine.Cli`|保存Scene共通Handler、JSON CLI、single-file patch transaction|
|`src/Engine.DebugConsole`|Win32 Hierarchy/Inspector/GameView、Runtime編集、Stateと実GPU画像のCapture|
|`src/Engine.Generators`|固定SDK RoslynによるComponent定義の限定解析・serializer/schema/registry/source map生成|
|`src/Engine.Course`|W11別形式の3D box course、固定入力、限定kinematic判定、共通patch/restore/session|
|`eng/verify-course.ps1` / `eng/open-course.ps1`|W11のheadless/実GPU/Win32受入と、検証済みBuildの可視起動|
|`src/Engine.Repository` / `src/Engine.Repository.Indexer`|共通query APIと固定SDK CoreCLR Roslyn cooker、再構築可能なIndex|
|`src/Engine.Diagnostics` / `src/Engine.Diagnostics.Runner`|Telemetry/glTF cook/FrameBundle/Replay/差分と別processのSimulation/GPU Host|
|`src/Engine.Reload` / `src/Engine.Reload.CoreClr` / `src/Engine.Reload.Runner`|単一Thread所有のraw Host/Data/schema/Snapshot、固定Roslyn method/ALC、actual CoreCLR/AOT復元Runner|
|`src/Engine.Reload.AssetProbe` / `src/Engine.Rendering.Vulkan/HotAssetRenderer.cs`|Mesh/Texture/Shaderの実交換・Fence回収・fullRGBAと種類別資源計測|
|`eng/verify-reload.ps1` / `eng/verify-reload-restart.ps1`|凍結100cycle、同一PIDのmethod更新、actual別process/Build/Snapshot/branchの受入|
|`src/Engine.Rendering` / `src/Engine.Rendering.Vulkan/Forward*`|公開Graph/PBR/CPU skin/extraction/VisualBaselineと別Vulkan forward backend|
|`src/Engine.Gameplay` / `src/Engine.Gameplay.Windows`|1sphere固定物理・Scene/Prefab・Input/Save/cacheとWin32/XInput/touch/waveOut adapter|
|`src/Samples.GravityGate` / `assets/templates/gravity-gate`|公開APIだけを使う小型パズルと静的登録・固定State schemaのSDKテンプレート|
|`eng/verify-p6.ps1` / `eng/pack-p6-game.ps1`|P6単独受入とNativeAOT Windows配布候補の作成|
|`eng/verify-repository.ps1` / `eng/verify-diagnostics.ps1` / `eng/open-diagnostics.ps1`|検索・診断の凍結受入と、検証済みBuildからの可視起動|
|`assets/shaders/w3`|ソースから再現ビルドするW3 canary Shader|
|`assets/shaders/w4`|StorageBuffer linear Compute canary|
|`assets/shaders/w8`|Scene proxy描画のShader|
|`assets/shaders/w11`|perspective/depth付き3D cube描画のShader|
|`assets/shaders/w22`|固定XY/UV meshとsampled textureのHot Reload用Shader|
|`eng/verify-w3.ps1`|主verifyから呼ぶW3検証、GPUは明示switch|
|`eng/verify-foundation.ps1`|主verifyから呼ぶScene/ECS/CLI検証|
|`eng/build-components.ps1` / `eng/verify-gameview.ps1`|Component再生成・境界入力、Win32/GPU/Runtime分離の検証|
|`eng/shader-toolchain.json`|Slang配布物/target/profile/hashのlock|
|`third_party`|固定取得元/配布物から保持したlicense/notices|
|`tests/numerics`|凍結したgolden・固定seed・motionのfixture|
|`eng/compare-numeric.ps1`|数値reportのpayload/hashを照合|
|`eng/WindowsSdk`|リンク用Windows SDKを取得する復元専用project。build/配布しない|
|`eng/dependencies.json`|SDK取得元、SHA512、Toolchain観測、ライセンス情報|
|`global.json`|SDK `10.0.403`を固定|
|`packages.lock.json`（各project）|NuGet解決版とcontent hash|
|`.github/workflows/windows-core.yml`|同じ検証スクリプトを実行し、証拠を保存するCI設定|

W1保存点`2df6116`の同一PC再現と、W1 hosted CIの起動証拠は[W1報告](../../plans/w1-progress.md)に保持。W2は[GitHubリポジトリ](https://github.com/unagiHuman/LLMGameEngine)へpush済み。[CI run 36799122436](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36799122436)でCommit `0826bab`の各Runtime3155検査、source23件・生成物16件のhash一致、ローカルとのraw全文一致を確認した。詳細は[W2進捗](../../plans/w2-progress.md)。
`.tools`、`.cache`、`artifacts`、`bin`、`obj`はGit管理対象外。CI証拠はGitHubで14日保存し、取得したlog/report/BuildのZIPとSHA256もローカル保存。リモート証拠の長期保管は未整備。
指定リポジトリにあった[MIT License](../../LICENSE)を既存履歴ごと保持する。SDKや外部依存のライセンスとは分けて扱う。

W3はCommit `4131fa4`でWindows最小受入を完了。[CI run 36802347851](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36802347851)も成功した。実GPU描画はローカルのCoreCLR/AOT各17検査と実PNG/rawで確認し、hosted CIはGPU未検証。既存Shader資産は未提供で移行未検証。証拠は[W3進捗](../../plans/w3-progress.md)へまとめる。
