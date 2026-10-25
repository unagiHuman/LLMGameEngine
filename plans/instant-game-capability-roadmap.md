2026-10-24：[N2 入れ子LOD・草の連続密度](nature-vegetation-transition-progress.md)を追加。共通UV rank／主描画observerのSurfaceで色・影を連続coverage化し、完全fade＋保守半径の外側のみ詳細instanceを除去。SDK33profile／1160payload・参照2364file。Sourceなし3空cache／空EM_CACHEの3Runtime各84条件、保存／PCM同byte。両Windows各180Present・近遠／mouse／接地歩行・renderer422/422／handle9/9、8PNG組同byte。実Chrome18＋Scene53／trusted12・右drag／W/S往復・保存復元・終了GPU0／audio closed。固定camera／影投影で単調fadeと距離戻しのID／影完全一致、旧451payload保持。GPU stage近／遠中央値Core2.366／2.203、Native2.391／2.649ms（RTX1080p）、Chrome13.894／12.845ms（Intel1088×520）。1MiB／64MiB／Web256MiB／診断4MiB枠保持、専用中間物／Temp論理5386987650byte整理。共有export2領域は自動承認レビュー拒否のため保持。起動eng/play-nature-vegetation-transition.ps1。入れ子card限定で、実形状／材質・coverage mip／subpixelちらつき・風Motion／Temporal・impostor・N3以後／49カテゴリ・全frame60FPSは継続。

2026-10-24：[SSGI Mesh発光面の重点sampling](instant-game-ssgi-mesh-importance-progress.md)を追加。面積比例の発光面／Probe分離推定・2D scrambleとDisjointVisibilityをSDK33profile／1105payload・参照2351fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各201条件、保存／PCM同byte・Scene差0。両Windows各180Present・補完15＋Mesh／Probe4条件・全回収。実Chrome109＋Scene170／Intel、880×424・trusted15／右drag・W/S・近遠・LOD、終了GPU0／audio closed。独立面積参照の8ray MSE旧比Native0.16145%／Chrome0.16553%、重複発光面の最近接ID所有を確認。補完pass中央値Core1.388／Native1.351／Chrome7.012ms。旧401payload／Mesh Plan維持、1MiB／64MiB／Web256MiB枠保持。専用中間物／Temp論理5342457820byte整理。外側のSDK export2領域は自動承認レビュー拒否のため保持。起動eng/play-ssgi-mesh-importance.ps1。画面内SSGIの遠景帯・斑点、32/16重点上限の一般化／BVH・自動capture／変形・境界品質／49カテゴリ・全frame60FPSは継続。

2026-10-23：[SSGI一般Mesh／Probeの画面外補完](plans/instant-game-ssgi-mesh-probe-progress.md)を追加。静的indexed96三角形／明示CubeのRadiance・DiffuseIrradianceOverPi、共通Vulkan bindingをSDK33profile／1095payload・参照2348fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各195条件、保存／PCM同byte・Scene差0。両Windows各180Present・補完15＋Mesh／Probe4条件・全回収。実Chrome109＋Scene164／Intel、880×424・trusted15／近遠・右drag／W/S／Probe切替・終了GPU0／audio closed。encoding GPU Native5／Chrome4・誤差0。補完pass中央値Core1.252／Native1.674／Chrome8.454ms。旧391payload／sphere graph維持、1MiB／64MiB／Web256MiB枠保持。旧件数156等のfixtureを修正し失敗原本保持。専用中間物／Temp論理10386553515byte整理。起動eng/play-ssgi-mesh-probe.ps1。低ray斑点／遠景帯状ムラ・大規模BVH／自動capture更新・変形・境界品質／49カテゴリ・全frame60FPSは継続。

2026-10-23：[SSGI画面外補完のノイズ低減・時間安定化](instant-game-ssgi-importance-progress.md)を追加。球solid-angle／cos-PDFと対向・補数4ray組をSDK33profile／1085payload・参照2345fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各187条件、保存／PCM同byte・Scene差0。両Windows各180Present・補完15＋重点8条件、MSE旧比0.140〜0.181%・全回収。実Chrome113＋Scene156／Intel、880×424・MSE旧比0.169〜0.203%、trusted15・近遠／右drag／W/S／LOD／方式切替復元・GPU0／audio closed。補完pass中央値Core0.306／Native0.318／Chrome1.049ms（Chrome旧0.983）。旧381payload／6graphと1MiB／64MiB／Web256MiB枠維持。i64のWeb出力等を修正し失敗原本保持。専用中間物／Temp論理13937290432byte整理。起動eng/play-ssgi-importance.ps1。一般Mesh／Probe・部分境界／変形、Cornell評価・49カテゴリ／全frame60FPSは継続。

2026-10-23：[SSGI画面外補完](instant-game-ssgi-offscreen-progress.md)を追加。作者指定のworld発光球／保守AABB・confidence混合と2buffer／1ComputePairをSDK33profile／1075payload・参照2342fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各179条件、保存／PCM同byte・Scene差0。両Windows各180Present・補完15条件／Depth・ID・screen GI差0・CPU混合／energy誤差0・全回収。実Chrome105＋Scene148／Intel、880×424・trusted13／近遠・右drag／WASD・LOD・補完切替復元・未処理例外0・終了GPU0／audio closed。補完pass ON中央値Core 0.329／Native 0.446／Chrome 0.918ms。旧303template／全preset・旧5graph、1MiB／64MiB／Web256MiB上限を維持。Webボタンのbusy reset等を修正し失敗原本保持。専用中間物／Temp論理17770822070byte整理。起動eng/play-ssgi-offscreen.ps1。一般mesh／Probe連携、低ray斑点／変形・per-ray reactive・Cornell評価／49カテゴリ・全frame60FPSは継続。

2026-10-23：[SSGI Webの深度区間事前計算](instant-game-ssgi-interval-web-progress.md)を追加。既存RGBA32 Hi-Zにdevice／View minmaxを収め、queryごとの区間変換を短い比較へ置換。新PrecomputeDepthIntervals・明示layout／guardをSDK33profile／1065payload・参照2337fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各171条件、保存／PCM同byte・Scene差0。両Windows各180Present・18品質条件／GI・HDR・Depth・ID一致、CPU区間参照139条件・全回収。実Chrome90＋Scene140／Intel GPU、trusted11・近遠／右drag／WASD／LOD／GI・終了GPU0／audio closed。同一frame query変換→事前計算のGPU stage中央値Core 7.873→5.916／Native 9.472→5.882／Chrome 30.081→28.836ms。追加buffer／pass0・1MiB／64MiB／Web256MiB上限と旧303template／全SSGI preset・旧4graph維持。専用中間物／Temp論理5601715377byte整理。起動eng/play-ssgi-interval-web.ps1。画面外補完／変形・Cornell評価／49カテゴリ／全frame60FPSは継続。

2026-10-23：[SSGI占有セルの深度区間skip](instant-game-ssgi-interval-progress.md)を追加。同次係数の保守的区間演算・直前depthによるbracket保持と共通fine kernel、View DepthBounds／IR33をSDK33profile／1055payload・参照2334fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各167条件、保存／PCM同byte・Scene差0。両Windows各180Present・13品質条件／GI・HDR・Depth・ID一致、CPU参照267条件・全回収。実Chrome86＋Scene136／Intel GPU、928×448・奇数65×33、trusted入力11・近遠／右drag／WASD／LOD／GI・終了GPU0／audio closed。同一frameのskip無効→有効GPU stage中央値Core 6.967→5.712／Native 6.894→6.388／Chrome 28.049→29.819ms。1MiB／64MiB／Web256MiB上限・旧303template／全SSGI preset・旧3graph維持。専用中間物／Temp論理20707456255byte整理。起動eng/play-ssgi-interval.ps1。Chromeの区間判定費用改善／画面外補完／変形・49カテゴリ／全frame60FPSは継続。

2026-10-23：[SSGI可変step階層走査](instant-game-ssgi-traversal-progress.md)を追加。16／8／4候補の厳密な空cell skip・hit後終了と投影共有をSDK33profile／1045payload・参照2331fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各163条件、保存／PCM同byte・Scene差0。両Windows各180Present・5CameraのGI／HDR／Depth／ID差0・6階層CPU一致・全回収。実Chrome81＋Scene132／Intel GPU、928×448・奇数65×33、trusted入力11・近遠／右drag／WASD／LOD／GI・終了GPU0／audio closed。同一frameのGPU stage中央値Core 8.626→4.542／Native 10.320→5.481ms、Chrome 29.688→28.705ms。31PNG組中30同byte、補間途中1組2298pixel／最大8階調差保持。1MiB shader／64MiB数値／Web256MiB上限維持、旧303template／全SSGI preset・両旧graph維持。専用中間物／Temp論理13909354074byteを整理。起動eng/play-ssgi-traversal.ps1。占有cellの深度区間skip・画面外補完／変形、49カテゴリ／全frame60FPSは継続。

2026-10-23：[SSGI Hi-Z対応](instant-game-ssgi-hiz-progress.md)を追加。選択levelの保守的fine Depth gateとseed／最初の縮小融合をSDK33profile／1035payload・参照2327fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各159条件、保存／PCM同byte・Scene数値差0。両Windows各180Present・Hi-Z6条件／GI・HDR・Depth・ID差0・3階層CPU一致・全回収。実Chrome80＋Scene128／Intel GPU、928×448・奇数65×33、trusted入力11・近遠／右drag／WASD／LOD／GI・終了GPU0／audio closed。PNG29組中28同byte、補間途中1組2298pixel／最大8階調差保持。64MiB数値／Web256MiB上限維持、Hi-Z10,886,400byte。GPU stage中央値Core5.864→15.110／Native6.462→17.535msで速度改善未達・既定0維持。旧303template／全SSGI preset・両旧graph維持。専用中間物／Temp論理10,120,243,309byteを整理。起動eng/play-ssgi-hiz.ps1。可変step階層走査／query・検査演算削減、画面外補完／変形・49カテゴリ／全frame60FPSは継続。

2026-10-23：[SSGI rigid Motion／局所reactive](instant-game-ssgi-motion-progress.md)を追加。前成功Motion／incarnation、4領域の保守的拒否、half代表pixel固定とsemantic frameをSDK33profile／1025payload・参照2325fileへ接続。Sourceなし3空cache／空EM_CACHEの3Runtime各151条件、保存／PCM同byte・Scene数値差0（owner GUIDは全単射対応）。両Windows各180Present・動体11条件／CPU最大3.73e-9・局所拒否236705／影響外60488・全回収。実Chrome74＋Scene120／Intel GPU、976×464・奇数65×33、trusted入力11・近遠／mouse／LOD／GI・終了GPU0／audio closed。PNG29組中28同byte、補間途中1組2298pixel／最大8階調差保持。旧303template・両SSGI graph維持。専用中間物／Temp論理15413324595byteを整理。起動eng/play-ssgi-motion.ps1。変形／per-ray reactive・画面外補完・Hi-Z、49カテゴリ／全frame60FPSは継続。

2026-10-23：[SSGI時間蓄積](instant-game-ssgi-temporal-progress.md)を受入。静止Worldの再投影と半解像度履歴を3Runtime／Sourceなし空cache・実Chromeへ接続した。

2026-10-22：[G7 距離LODのhysteresis／履歴保存](instant-game-lod-hysteresis-progress.md)を追加。Sourceなし3Runtime各87条件、両Windows各180Present・実Chrome30条件で境界の形状保持と保存復元を確認。次はLOD crossfade等。

2026-10-22：[床／箱の縞状自己影を補正](instant-game-shadow-bias-progress.md)。幾何法線を明示したPCFを3Runtime／実Chromeへ接続し、近遠・移動後の床の自己影HDR差0を確認。G7全体と49カテゴリの残項目は継続。

# ポン出しゲーム制作基盤 — 実装目標とバックログ

2026-10-22：[G7 透明材質のTexture・Uniform・影受信](instant-game-alpha-bindings-progress.md)を追加。BuildBoundStraightAlphaSurface／named Material binding・Web packet8を通常SDK33profile／995payload・参照2296fileへ接続。Sourceなし・3空cache／空EM_CACHEからCoreCLR／NativeAOT／実WASM各74条件、Host保存／PCM同byte・Scene数値差0。両Windows各180Present・近遠／反転／mouse／影、全回収・11PNG組同byte・Depth／ID保持。実Chrome headless34条件／Intel GPU、透明receiver15350pixel・Texture／Uniform変更と不正GPU候補後HDR完全一致／owner保持、終了GPU0／audio closed。CUA起動0x800705AAのため物理device追加確認なし。旧33template303file同byte、新17＋旧11契約を確認。不要な私有中間物／Temp計約3.60GB論理を整理。起動eng/play-alpha-bindings.ps1。次は透明材質のScene Light table。Cube／field・cascade／透明cast・屈折／OIT、49カテゴリと写実品質／全frame60FPSは継続。

2026-10-22：[G7 透明材質のcustom照明・発光](instant-game-alpha-radiance-progress.md)を追加。BuildStraightAlphaSurface／作者指定unbound LightingRadianceを通常SDK33profile／995payload・参照2294fileへ接続。Sourceなし・3空cache／空EM_CACHEからCoreCLR／NativeAOT／実WASM各65条件、Host保存／PCM同byte・Scene数値差0。両Windows各180Present・近遠／反転／mouse、全回収・9PNG組同byte・Depth／ID保持。実Chrome headless28条件／Intel GPU・DOM視点移動・終了GPU0／audio closed。CUA起動0x800705AAのため物理device追加確認なし。明示GPU有限検査の拒否／復帰同画像、旧33template303file同byteを確認。不要な私有中間物／Temp計約3.61GB論理を整理。起動eng/play-alpha-radiance.ps1。影／Light table・追加Texture等のresource binding、屈折／OIT・49カテゴリと写実品質／全frame60FPSは継続。

2026-10-18。ユーザーの不足機能一覧を実装目標として採用し、順次実装する。原文は[提供一覧](instant-game-capability-source-20261018.md)に保存した。原文のmain／未マージPRの判定は提供時点の調査であり、このcheckoutへの統合済み証拠ではない。各着手時に現物と照合する。

目標は、独立したC#ゲームが公開APIから素材・Object階層・入力・画面・音・ゲームルールを組み合わせ、Windows／Webの共通経路で試遊・保存・配布できること。[LG0〜LG5](llm-game-generation-roadmap.md)を具体化する実行バックログとし、ECS・物理・Renderer・保存／Replayの既存基盤を再利用する。機能名だけの追加、専用Sampleだけの実装、Build成功だけでは完了にしない。

## 実装順序

2026-10-24の見直し：[自然環境表現ロードマップ](nature-world-expression-roadmap.md)を追加。
UE相当の汎用能力と49カテゴリを維持し、theHunter: Call of the Wildを自然環境の制作基準に加える。
当面の表現開発はN0の代表課題固定→N1地形・地表・歩行→N2植生・風・影を先行し、
光・天候・水、広域streaming、動物、環境音を同じシーンへ順に統合する。
G番号・既存の完了範囲を変更せず、P2-06等の広域・動物に必要な項目をこの課題の実装順では前へ出す。
以下のG1〜G8は共通基盤の工程分類であり、自然環境向けの新しい着手順はN0〜N7を参照する。

|工程|順に実装する対象|完了判断|対応|
|---|---|---|---|
|G1|Scene Graph → Prefab → GLB／glTF、Primitive、Asset Binding|階層付き素材をImport・配置・複製・更新・保存復元。不正参照・失敗時保持も確認|LG1／LG4|
|G2|Input Action、UI Text／Font・Widget、Audio Asset|独自Action、日本語HUD／menu、効果音／BGMを別ゲームから利用|LG3／LG4|
|G3|Event／Trigger、Gameplay Kit、Scene Flow|HP／Score／Pickup／Door／Goalを接続し、開始→進行→終了→Retry／保存再開|LG1／LG3／LG5|
|G4|Camera、Tween、Sprite／2D Physics、Tilemap|標準視点・補間・2D描画／衝突のWindows主要経路と[Source不要の6template SDK](instant-game-g4-sdk-progress.md)を確認。Web等の各残務は下表|LG1／LG3／LG5|
|G5|Skeleton、Skin、Clip、Mixer、State Machine|[3templateの配布SDK](instant-game-g5-sdk-progress.md)まで接続。Sourceなし・空cacheの両runtime各151CPU条件／450PresentでClip・Mixer／Event・State Machineを確認。GPU Skinning／高度なblend・Web等は下表で継続|LG4|
|G6|Navigation、NPC、Combat、Spawn、Inventory、Dialogue|[5templateの配布SDK](instant-game-g6-sdk-progress.md)まで接続。Sourceなし・個別10空cacheからCoreCLR／NativeAOT全10gameを生成／Buildし、各runtime286CPU条件／900Present、保存再開／失敗保持・近遠／自由Camera・全回収を確認。Navmesh／一般Pool／crafting／voice・Web等は継続|LG1／LG5|
|G7|Windows／Web Host・SDK・公開、Hot Reload、材質／Light／LOD・Audio|限定対応。共通Host・Source不要SDK、実WASM／WebGPU・Input／Audio、ゲーム所有Cook／明示Reload、Scene Light／距離LOD・hysteresis／crossfade、透明合成・cascade追従、SSGIの時間蓄積／Motion／Hi-Z・画面外Mesh／Probe／受信面filterまでを各専用進捗の範囲で確認。[最新SSGI](instant-game-ssgi-surface-filter-progress.md)は3Runtime各204条件。自然環境では[N1〜N7](nature-world-expression-roadmap.md)の共通制作・SDK接続として継続。watcher／EnC、全game checkpoint、全templateのWeb移行・高度材質／影／Audio等は残る|LG1〜LG5|
|G8|P2の9カテゴリ|必要ジャンルごとに契約・対応Target・代表課題を定め実装。自然環境ではP2-06のWorld Streaming／HLODと、動物に必要なP2-01／02を優先する|拡張|

Host／SDKの接続は各工程の独立した使用例から不足を拾い、G7で全体の公開経路を完成させる。描画変更は[近景・遠景・Camera移動の品質ルール](../spec/render-distance-quality-review-v1.md)に従う。

状態は「照合待ち」「実装中」「限定対応」「主要経路確認済み」「完了」を区別する。照合待ちは関連コードなしという意味ではない。完了には公開API・最小例・直接関係する成功／重大な失敗・必要な保存／回収・対象製品の確認を要する。Windows成功をWeb／NativeAOT成功へ拡張しない。

## P0 — 20カテゴリ

|ID|実装目標|工程／依存|状態・再利用する基盤|
|---|---|---|---|
|P0-01|GLB／glTFのNode・Mesh・Material・Texture一括Import|G1、02／04|限定対応。静的Node・複数Mesh／材質・PNG／JPEG、Render Bindingを実装。[取込](instant-game-gltf-progress.md)／[core samplerのWindows接続](instant-game-sampler-progress.md)。一般map／alpha、名前付きTexture／Webのsampler、rig／圧縮等は残る|
|P0-02|親子Transform、Attach／Detach、階層更新|G1|主要経路確認済み。Windows CoreCLR CPU・独立DLL例に続き[Scene SDK](instant-game-sdk-progress.md)へ同梱。対応と未確認は[契約](../spec/scene-graph-prefab-v1.md)|
|P0-03|任意Component・子ObjectのPrefab、Instantiate・保存復元|G1、02|限定対応。階層制作データと任意ECS ComponentのPrefabを実装しScene SDKへ同梱。両者と物理の共通Bindingは残る|
|P0-04|PNG／JPEG／Font／Audio／3Dの共通Cook|G1〜G2|限定対応。画像／静的3D、[Font Cook／保存Text](instant-game-text-progress.md)、[paragraph LRU／共通AssetCacheのtyped Text接続とSDK](instant-game-text-sdk-progress.md)。[WAV／canonical Audioの共通cache](instant-game-audio-progress.md)と[音声SDK](instant-game-audio-sdk-progress.md)も追加。private font file／他種別の共通cache統合は残る|
|P0-05|AssetのRender／Physics／Gameplay Binding|G1、01〜04|限定対応。glTF共有Renderと、Primitiveの同一UUIDによる物理／ECS／描画接続を実装。[進捗](instant-game-primitive-progress.md)。任意取込Mesh／階層物理Prefabの統合は残る|
|P0-06|Box／Sphere／Capsule／Plane簡易Factory|G1|主要経路確認済み。fixed寸法からMesh／Collider、各53条件に続き[Source不要SDKのCoreCLR／NativeAOT実GPU](instant-game-sdk-progress.md)を確認。[契約](../spec/primitive-scene-binding-v1.md)。Webは残る|
|P0-07|任意Action名、Key／Mouse／Gamepad／Touch統一|G2|限定対応。[汎用Action Map／Windows adapter](instant-game-window-progress.md)、[Action／Pointer記録・再生とLogic](instant-game-input-replay-progress.md)を[操作・再生SDK](instant-game-interaction-sdk-progress.md)へ接続。Source不要のCoreCLR／NativeAOTで実操作・記録・再生を確認。実Gamepad／Touch・Webは残る|
|P0-08|画面座標→Object選択→Click／Drag|G2〜G4、07／09|限定対応。[owned CPU Meshの選択／世代capture](instant-game-picking-progress.md)と[操作SDK](instant-game-interaction-sdk-progress.md)に加え、[UI矩形hit／gesture所有とworldへの入力分配](instant-game-ui-widgets-progress.md)を実装。GPU変形／coverage、実Touch／Webは残る|
|P0-09|Follow／FPS／TPS／Orbit／Top-down Camera|G4、02／07|限定対応。[共通Camera Rig](instant-game-camera-progress.md)で5mode・Lens・球ShapeCast遮蔽・対象寿命／保存を公開。[G4 SDK](instant-game-g4-sdk-progress.md)のSourceなし両runtime各58条件・100Present／6mode、近遠と回転移動を確認。既存Free Cameraも維持。身体のground／jump等のController Kit（P1-31）接続・Webは残る|
|P0-10|日本語／Unicode・文字サイズ・改行・Font描画|G2、04|限定対応。[Font／GPU HUD](instant-game-text-progress.md)に[cacheとscene-ui SDK](instant-game-text-sdk-progress.md)を接続。Sourceなし両runtimeの日本語HUD・40Present、cache各39条件。private font／rich text／IME／Web・Font自動更新は残る|
|P0-11|Button／Panel／HUD／Anchor／Focus|G2、07／08／10|限定対応。[共通UI／Anchor／Button／Focus](instant-game-ui-widgets-progress.md)を[Source不要のscene-ui SDK](instant-game-text-sdk-progress.md)へ同梱。両runtime各40Present／Logic Score・3D選択・resize。Modal scope／自動layout／scroll・Web等は残る|
|P0-12|音声Asset・効果音／BGM／同時再生|G2、04|限定対応。[WAV／共通Cook・汎用mixer・Windows連続出力](instant-game-audio-progress.md)を[scene-audio SDK](instant-game-audio-sdk-progress.md)へ同梱。Sourceなし両runtime各40Present・配布DLL各56条件。[Web HostのPCM／gesture・停止復帰](instant-game-web-host-progress.md)を実AudioContextで確認。[Web SDK](instant-game-web-sdk-progress.md)もSourceなし3Runtime・実ブラウザーで確認。圧縮codec／streamingは残る|
|P0-13|衝突／接触／入力と共通Event／Trigger接続|G3、07|限定対応。[世代付き共通event・条件合成・保存trigger](instant-game-events-progress.md)。実物理Enter／Stay／Exit・contact impulse、Action／UI／pointerをatomic Logicへ接続し、once／cooldownを保存。両runtimeの独立例で各40Present・扉・Logic再生。[G3 SDK](instant-game-gameplay-sdk-progress.md)のSourceなし両runtime各40Presentも確認。Web・全game checkpointは残る|
|P0-14|HP／Damage／Score／Timer／Pickup／Door／Goal|G3、13|限定対応。[共通Gameplay Kit](instant-game-kit-progress.md)の6部品・別Entity報酬linkを実装。両runtime各65条件、独立DLL例各40PresentでHP／回復／報酬／扉／Timer／Goal、保存再開とLogic再生を確認。[G3 SDK](instant-game-gameplay-sdk-progress.md)のSourceなし両runtime各40Presentも確認。Web・全game checkpointは残る|
|P0-15|Title／Play／Pause／GameOver／Retry／Scene切替|G3、11／13|限定対応。[共通Scene Flow](instant-game-flow-progress.md)で実owner交換・失敗時保持・保存再開を公開。両runtime各53条件と独立DLL例各60Present、物理／TimerのPause停止・Retry・入力cancelを確認。[G3 SDK](instant-game-gameplay-sdk-progress.md)のSourceなし両runtime各60Presentも確認。Web・Camera／UI／音声を含む全game checkpointは残る|
|P0-16|Transform・数値のTween／Curve／Easing|G4、02|限定対応。[共通Tween／Curve](instant-game-tween-progress.md)で33Easing・Step／Linear／Hermite、数値／Quaternion／TRS、再生／Pause／Seek／Loopと保存を公開。[G4 SDK](instant-game-g4-sdk-progress.md)のSourceなし両runtime各63条件・140Presentで停止／復元と近遠／移動を確認。Web／全game checkpointは残る|
|P0-17|Sprite／Atlas／表示順／Flip／2D Camera|G4、04／09|限定対応。[World Sprite／Atlas／Camera](instant-game-sprite-progress.md)を公開。XY変換／Pivot／PPU・sort／Flip／alpha選択・保存。[G4 SDK](instant-game-g4-sdk-progress.md)のSourceなし両runtime各57条件・90Presentで実GPU4画素・近遠／Pan／Zoom／回転を確認。Webは残る|
|P0-18|2D Collider／Trigger／Character Controller|G4、13|限定対応。[既存v15をXYへ接続](instant-game-physics2d-progress.md)。Circle／Box／Capsule・Layer／Trigger・平行移動床・1Character、Query／Sprite同期・全session保存を公開。[G4 SDK](instant-game-g4-sdk-progress.md)のSourceなし両runtime各40条件・180Present、近遠／Camera移動と全回収。dynamic2D／複数Character・構造編集／厳密Boxcast面Normal・Webは残る|
|P0-19|任意の独立C#ゲームのWindows／Web共通Host|各工程・G7|限定対応。[Scene SDK](instant-game-sdk-progress.md)と[操作Window SDK](instant-game-window-sdk-progress.md)を、Sourceなし・空cacheからCoreCLR／NativeAOTの実GPUで確認。[音声付きSDK](instant-game-audio-sdk-progress.md)もSource不要の両runtimeで確認。[G3 SDK](instant-game-gameplay-sdk-progress.md)で実scene切替／明示checkpoint、[G4 SDK](instant-game-g4-sdk-progress.md)で6templateの両runtimeを確認。[G7共通Host／固定更新とWindows adapter](instant-game-game-host-progress.md)を追加し、表示とsimulation・入力保留／一度消費・停止復帰を両runtimeで確認。[Host SDK](instant-game-host-sdk-progress.md)をSourceなし・runtime別空cacheで両runtime検証。[Web adapterの実WASM例](instant-game-web-host-progress.md)を確認。[Web SDK](instant-game-web-sdk-progress.md)をSourceなし・3空cacheと空EM_CACHEから生成・Build／3Runtime各31条件・実Chrome13条件で確認。[標準ForwardScene](instant-game-web-scene-progress.md)を共通Scene Graph／Primitive／Textureから接続し、3Runtime各39条件と近遠／Camera移動を確認。全template移行・全owner保存は残る|
|P0-20|任意ゲームのWASM／WebGPU／Input／Audio統合公開|G7、19／07／12|限定対応。[共通Host Browser adapter](instant-game-web-host-progress.md)・実WASMのclient例を追加。CoreCLR／NativeAOT／WASMで同じ保存・trace・PCM、実ChromeのGPU／入力・focus／保存・音声と解放を確認。描画はclient-owned例。[独立Web SDK](instant-game-web-sdk-progress.md)を通常SDKへ統合し、Sourceなし・空cacheから3Runtimeを生成・Build、実Chromeで入力／保存／音声・近遠／自由視点・終了を確認。[既存ForwardScene描画](instant-game-web-scene-progress.md)も通常SDKへ統合。Sourceなし・空cacheの3Runtime各39条件、実Chrome17条件・4Object ID／近遠／mouse移動・解放を確認。全template／custom plan・影／motion等は継続|

## P1 — 20カテゴリ

|ID|実装目標|工程／依存|状態・再利用する基盤|
|---|---|---|---|
|P1-21|GLB Joint／Inverse Bind Matrix／Skeleton取込|G5、P0-01|限定対応。[glTF Skin／TRS取込](instant-game-skeletal-progress.md)をopt-inで追加。1〜32Joint・IBM／4Weight・共通root／Scene検査、公式CesiumMan19Joint。両runtime各49条件・独立DLL例各120Present。追加influence set／morph・Webは残る。[G5 SDK](instant-game-g5-sdk-progress.md)のSourceなし両runtime生成／Build・実Windowも確認|
|P1-22|Skinned MeshのCPU／GPU Skinning|G5、21|限定対応。[owned CPU変形と描画Binding](instant-game-skeletal-progress.md)で合成matrixのinverse transpose・2体独立・候補失敗保持を接続。両runtimeの実GPUで人物領域23,479pixel変化／近遠／Camera移動・全回収を確認。GPU Skinning・Webは残る。[G5 SDK](instant-game-g5-sdk-progress.md)のSourceなし両runtime生成／Build・実Windowも確認|
|P1-23|AnimationClip再生／Loop／速度|G5、21／22|限定対応。[TRS Clipと共通Tween時計のPlayer](instant-game-skeletal-progress.md)でSTEP／LINEAR／CUBICSPLINE・Pause／Seek／Loop／PingPong／逆再生・200byte保存を公開。両runtime各49条件・独立DLL例各120Present、19Joint／57channelの再生と復元。Root Motion／物理結合・Webは残る。[G5 SDK](instant-game-g5-sdk-progress.md)のSourceなし両runtime生成／Build・実Windowも確認|
|P1-24|Blend／Crossfade／Animation Event|G5、23|限定対応。[local TRS Mixerと明示marker](instant-game-animation-mixer-progress.md)を公開。最大2voice・両voiceの発火weight／reverse／loop／bounded overflow保持、fade中529byte保存。両runtime各49条件・独立DLL例各150Present／3切替・11event、近遠／Camera移動・全回収。非zero fadeの割込み／additive・mask・Webは残る。[G5 SDK](instant-game-g5-sdk-progress.md)のSourceなし両runtime生成／Build・実Windowも確認|
|P1-25|Idle／Walk／Attack等のAnimation状態遷移|G5、24／P0-13|限定対応。[型付きState Machine](instant-game-animation-state-progress.md)で最大64state／parameter・256遷移、Trigger／Any State／優先度・終了gate・単発保持／cut・保存復元を公開。両runtime各53条件・独立DLL例各180Present、4状態10遷移・待機Trigger／単発復帰・近遠／Camera移動・全回収。階層state／blend tree・非zero割込み／Web等は残る。[G5 SDK](instant-game-g5-sdk-progress.md)のSourceなし両runtime生成／Build・実Windowも確認|
|P1-26|Sprite Flipbook／Atlas Frame／再生制御|G4、P0-17|限定対応。[Flipbook Clip／Player](instant-game-flipbook-progress.md)で可変時間・Uniform FPS、速度／停止／Seek／Loop／PingPong／逆再生・保存を公開。[G4 SDK](instant-game-g4-sdk-progress.md)のSourceなし両runtime各52条件・100Present、全4frame・実GPU4画素／近遠／Camera移動を確認。Webは残る|
|P1-27|Tilemap配置／Layer／タイル衝突|G4、P0-17／18|限定対応。[直交Tilemap](instant-game-tilemap-progress.md)の固定grid／atomic編集・Layer表示／衝突・90°／反転・culling／選択・保存とfull-cell Box bakeを公開。[G4 SDK](instant-game-g4-sdk-progress.md)のSourceなし両runtime各77条件・270Present、近遠／Camera移動と全回収。Web・isometric／autotile・状態維持live物理差分等は残る|
|P1-28|Grid／Waypoint経路探索・A*・移動指示|G6|限定対応。[immutable Grid／WaypointとA*・fixed Agent](instant-game-navigation-npc-progress.md)を公開。正cost／探索予算・途中再指示／停止／保存、両runtime各61条件・独立DLL例各180Present／実壁迂回。Navmesh／dynamic障害物／local avoidance・Webは残る。[G6 SDK](instant-game-g6-sdk-progress.md)でSourceなし・個別空cacheの両runtime生成／Build・実Windowを確認|
|P1-29|Patrol／Chase／Flee／Attack／Target選択|G6、28／30|限定対応。[共通NpcController](instant-game-navigation-npc-progress.md)で巡回／追跡／逃走／捜索／可視対象への攻撃要求、記憶／cooldown・保存を公開。両runtimeの5状態・19攻撃要求・保存再開／近遠／Camera移動を確認。高度なAI／Webは残る。[G6 SDK](instant-game-g6-sdk-progress.md)でSourceなし・個別空cacheの両runtime生成／Build・実Windowを確認|
|P1-30|視野／距離／遮蔽／音刺激の共通Perception|G6、P0-13|限定対応。[fixed距離／dot視野・実Physics Raycast・明示音刺激](instant-game-navigation-npc-progress.md)を公開。可視優先の対象選択、音の報告位置／世代・失見後の期限付き記憶を確認。音の伝播／実audio自動接続・Webは残る。[G6 SDK](instant-game-g6-sdk-progress.md)でSourceなし・個別空cacheの両runtime生成／Build・実Windowを確認|
|P1-31|移動／Jump／Slope／StepのController Kit|G4〜G6、P0-07|照合待ち。既存物理Controller|
|P1-32|Projectile／Hitbox／Damage／Cooldown／Knockback|G6、P0-13／14|限定対応。[共通Combat](instant-game-combat-progress.md)でSphere Projectile Sweep／短時間Hitbox・lifetime dedup、team／Cooldown・保存、既存Health／BodyImpulse／Npc要求へ接続。両runtime各53条件・独立DLL例各180Present、実HP／無敵／壁停止／Knockback・飛行中保存再開・近遠／Camera移動を確認。Box等のHitbox／回転連続判定・相対CCD／貫通／反射・animation／武器結合・Webは残る。[G6 SDK](instant-game-g6-sdk-progress.md)でSourceなし・個別空cacheの両runtime生成／Build・実Windowを確認|
|P1-33|時間／条件／範囲によるSpawn／Wave|G6、P0-03／13|限定対応。[共通SpawnDirector](instant-game-spawn-wave-progress.md)で時間／Event条件・fixed Box／Points、seed乱数・pending確定／世代付きlive、生存上限・clear待ち・保存を公開。両runtime各56条件・独立DLL例各180Present、15体の実生成削除／3Wave・途中保存再開・近遠／Camera移動を確認。一般Pool／Navmesh選点・任意形状clearance・大量生成性能・Webは残る。[G6 SDK](instant-game-g6-sdk-progress.md)でSourceなし・個別空cacheの両runtime生成／Build・実Windowを確認|
|P1-34|Item Definition／所持／使用／装備|G6、P0-14|限定対応。[ItemCatalog／Inventory](instant-game-inventory-progress.md)でstack・移動／2bag受け渡し・3部位装備、寿命／atomic plan・保存とHP回復／Combat bonusを公開。両runtime各60条件・独立DLL例各180Present、実取得・使用3／装備5／転送6・5domain保存再開・近遠／Camera移動を確認。重量／耐久／crafting・任意装備slot／bone socket・一般UI drag・Webは残る。[G6 SDK](instant-game-g6-sdk-progress.md)でSourceなし・個別空cacheの両runtime生成／Build・実Windowを確認|
|P1-35|Dialogue／Choice／分岐／表示|G6、P0-10／11／15|限定対応。[Dialogue Script／Session／Panel](instant-game-dialogue-progress.md)でtyped変数／条件・Line／Choice／Branch／End、日本語grapheme文字送り・once event・保存、実Button／Focus／Pointerを公開。両runtime各56条件・独立DLL例各180Present、選択6／実報酬・扉削除／途中保存再開・近遠／Camera移動を確認。外部翻訳table／markup／voice／lip sync・graph editor／自動paging・Webは残る。[G6 SDK](instant-game-g6-sdk-progress.md)でSourceなし・個別空cacheの両runtime生成／Build・実Windowを確認|
|P1-36|Audio Bus／Fade／3D位置音|G7、P0-12／16|限定対応。[公開mixerのvoice／bus／master gain・mute](instant-game-audio-progress.md)を実装。[Web PCM出力](instant-game-web-host-progress.md)を追加。[Web SDK](instant-game-web-sdk-progress.md)へPCM出力を同梱。Fade／crossfade／3D位置音は残る|
|P1-37|Point／Spot等の共通Light Preset|G7|[共通Scene Light](instant-game-light-lod-progress.md)を通常SDKへ接続。Directional／Point／Spotのnode変換・値更新・無効化を3Runtime／実GPUで確認。動く影光源／cascade・編集UIは継続|
|P1-38|Alpha Blend／Additive／透明Sort共通化|G4〜G7、P0-17|限定対応。[2D Sprite](instant-game-sprite-progress.md)に続き、[Scene透明・加算](instant-game-transparency-progress.md)の標準HDR Forward／共通C# object sortをSDKへ接続。Sourceなし3Runtime各51条件、両Windows各180Present・Depth／ID保持・9PNG同byte、実Chrome26条件／近遠・mouse／終了解放。[Linear材質](instant-game-alpha-linear-progress.md)で専用Surface IR／sRGB補間とWeb両StageもSDKへ接続。[Deferred透明合成](instant-game-deferred-alpha-progress.md)も通常SDKへ接続し、3Runtime各59条件・両Windows各180Present／実Chrome28条件、opaque Depth／ID・HDR失敗保持を確認。[named Materialと影受信](instant-game-alpha-bindings-progress.md)も通常SDKへ接続し、3Runtime各74条件・両Windows各180Present／実Chrome headless34条件を確認。Light table／Cube・field、交差面OIT／屈折は継続|
|P1-39|距離別Mesh LODと最適化|G7、P0-01／09|[共通CPU距離LOD](instant-game-light-lod-progress.md)を通常SDKへ接続。任意登録Meshの1〜8段階、安定Object ID・全mesh所有、3Runtime／実GPUで近中遠を確認。[hysteresis／履歴保存](instant-game-lod-hysteresis-progress.md)を追加。再利用reset・atomic保存復元、境界保持を標準SDKの3Runtime／実GPUで確認。[可逆crossfade／途中保存](instant-game-lod-crossfade-progress.md)をopaque固定topology GBufferの標準SDKへ接続。3Runtime／実GPUで5段階・反転／Depth／IDを確認。影crossfade・geomorph・自動簡略化・streamingは継続|
|P1-40|依存追跡・再Import・Asset Hot Reload|各工程・G7、P0-04|[ゲーム所有Cook／明示Reload](instant-game-cook-reload-progress.md)をSDKへ接続。一般再Import／自動watcherは継続|

## P2 — 9カテゴリ

全9カテゴリを長期実装目標に含める。G1〜G7を先行し、代表ジャンルから着手範囲を具体化する。

|ID|実装目標|主な依存／対象|状態|
|---|---|---|---|
|P2-01|NavMesh／Dynamic Navigation|P1-28、TPS／RPG|照合待ち|
|P2-02|高度IK／Retargeting|P1-21〜25、キャラクター|照合待ち|
|P2-03|Vehicle Controller|既存Physics、乗り物|照合待ち|
|P2-04|Gameplay Timeline／Cutscene|P0-15／16／P1-23、ADV|照合待ち|
|P2-05|Resource／Economy Simulation Kit|ECS／保存、経営／RTS|照合待ち|
|P2-06|World Streaming／HLOD|Asset Cache／P1-39／40、広域3D|照合待ち。[自然環境N4](nature-world-expression-roadmap.md)の主要依存へ優先付け。元のP2分類・未実装範囲は維持|
|P2-07|Networking／Replication|Simulation／保存。開発IPCとは別|照合待ち|
|P2-08|XR Input／Stereo Host|P0-07／19、VR／AR|照合待ち|
|P2-09|WebGL2 Fallback|P0-20、非WebGPU環境|照合待ち|

## 横断する統合目標

- ECS／Physics／Render間のEntity・表示・Collider Binding。
- 独自Input ActionからLogicRuleへの接続。
- Shader／VFXのSDK同梱・ゲームからの選択／Instantiate。
- Capture／Inspect／Replayを使う試遊・修正ループ。
- Windows／Web Hostの共通公開手順。
- [SSGIの段階実装](ssgi-implementation-plan.md)。opaqueの1 bounceから、半解像度資源・時間品質・G7 SDK／3Runtime確認へ進める計画。[初期実装](instant-game-ssgi-progress.md)の受入完了。
- Asset Cache／GLBとScene登録、Prefab階層・Component保存復元。

提供一覧にあるPRは参考とし、統合前に現在のSource／API・互換性を確認する。外部PRの状態は着手時に調べる。

## 現在の実行地点

G1〜G6の主要なWindows／SDK経路に続き、G7の共通Host、Web SDK／既存Scene・材質／影、ゲーム所有Cook／明示Reload、Scene Light／距離LODを確認した。[LOD crossfade](instant-game-lod-crossfade-progress.md)では、Sourceなし・空cacheから3Runtime各115条件、両Windows各180Present・実Chrome42条件を確認し、後続でtrusted入力8条件を追加確認した。SSGIは時間蓄積・rigid Motion・Hi-Z／階層走査・画面外Mesh／Probe・重点samplingを経て、[受信面フィルター](instant-game-ssgi-surface-filter-progress.md)までSourceなし3Runtime各204条件・実Chrome109＋Scene173を確認した。各項目の限定範囲は専用進捗に従う。

[N0固定／N1のTerrain・地表・接地歩行](nature-terrain-progress.md)を限定受入。[N2の配置・風・cutout影・離散LOD／密度](nature-vegetation-progress.md)も限定受入。次の表現開発は[自然環境N2](nature-world-expression-roadmap.md)の形状・材質と時間品質、密度／LOD crossfade・impostor、風Motionを第一候補とし、既存SSGI・大気・水を同じ環境へ接続する。SSGIの少数ray斑点／変形・per-ray reactive、透明MaterialのCube・field／shadow生成、屈折・OIT、影のLOD crossfade・geomorph・自動簡略化等は継続する。G7の自動watcher／EnC、全game checkpoint、全templateのWeb移行、Audio拡張と49カテゴリ全体も未完了。写実品質／全frame60FPSは未受理・未認証。
