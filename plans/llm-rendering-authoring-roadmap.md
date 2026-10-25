2026-10-24：[N2 GPU草の配置・選別・compaction／Indirect](nature-gpu-grass-indirect-progress.md)を追加。整数heightfield／seed配置、cameraとlightの独立した安定prefix scan、160byte instance／20byte indexed-indirect引数をGPUへ接続。owned Scene9／Web13／GBuffer package2、SDK33profile／1192payload・参照2374file。Sourceなし3空cache／空EM_CACHEの3Runtime各97条件、保存／PCM・Scene結果同byte。両Windows各180Present・renderer442/442／handle9/9、8PNG組同byte。227株のCPU参照一致、近景instance414→110・影414保持／各4Indirect call、選別有無のColor／Depth／ID／影完全一致・風影874texel変化。実Chrome23＋Scene66／Intel1088×520、418→120・影418保持／風影818texel変化、trusted12／近遠・右drag・W/S・保存復元・終了GPU0／audio closed。配布SDKのGPU端数／最大／単体／全除外／負高さ5条件も成功。GPU stage近／遠中央値Core3.271／2.761、Native2.523／2.893、Chrome24.707／24.379ms、Chrome追加Compute約0.20ms。旧481payloadと1MiB／64MiB／Web256MiB・配置診断4MiB枠保持、専用中間物／Temp論理4582121614byte整理。起動eng/play-nature-gpu-grass-indirect.ps1。単一map／opaque固定Mesh・16方向yawの限定対応。Hi-Z遮蔽・密度／材質／時間品質・N3以後／49カテゴリと写実品質・全frame60FPSは継続。

2026-10-24：[N2 GPU草・頂点風と一括描画](nature-gpu-grass-progress.md)を追加。根元固定matrix＋64Hz時計・二乗曲げ／法線を色とmasked影へ共通接続し、owned Scene8／Web12・SDK33profile／1175payload・参照2368fileを出力。Sourceなし3空cache／空EM_CACHEの3Runtime各94条件、保存／PCM同byte。両Windows各180Present・renderer422/422／handle9/9、8PNG組同byte。草414instanceの色4／影4drawと個別描画のColor／Depth／ID／影完全一致、clockのみのID18187pixel／影868texel変化・静的upload再利用。実Chrome23＋Scene63／Intel1088×520、草418instance／各4draw・影821texel変化、trusted12／右drag・W/S・近遠・保存復元・終了GPU0／audio closed。GPU stage近／遠中央値Core1.918／1.791、Native1.922／1.795、Chrome13.828／11.600ms。Native近景p95約49msを保持し、安定60FPS未達。旧466payloadと1MiB／64MiB／Web256MiB／診断4MiB枠保持、専用中間物／Temp論理4478423644byte整理。起動eng/play-nature-gpu-grass.ps1。配置・距離選別はCPU、Compute／compaction／Indirectは次工程。試作形状・密度／材質・風Motion／Temporal・impostor・N3以後／49カテゴリと写実品質は継続。

2026-10-24：[N2 入れ子LOD・草の連続密度](nature-vegetation-transition-progress.md)を追加。共通UV rank／主描画observerのSurfaceで色・影を連続coverage化し、完全fade＋保守半径の外側のみ詳細instanceを除去。SDK33profile／1160payload・参照2364file。Sourceなし3空cache／空EM_CACHEの3Runtime各84条件、保存／PCM同byte。両Windows各180Present・近遠／mouse／接地歩行・renderer422/422／handle9/9、8PNG組同byte。実Chrome18＋Scene53／trusted12・右drag／W/S往復・保存復元・終了GPU0／audio closed。固定camera／影投影で単調fadeと距離戻しのID／影完全一致、旧451payload保持。GPU stage近／遠中央値Core2.366／2.203、Native2.391／2.649ms（RTX1080p）、Chrome13.894／12.845ms（Intel1088×520）。1MiB／64MiB／Web256MiB／診断4MiB枠保持、専用中間物／Temp論理5386987650byte整理。共有export2領域は自動承認レビュー拒否のため保持。起動eng/play-nature-vegetation-transition.ps1。入れ子card限定で、実形状／材質・coverage mip／subpixelちらつき・風Motion／Temporal・impostor・N3以後／49カテゴリ・全frame60FPSは継続。

2026-10-24：[N2の配置・共有prototype・風・cutout影](nature-vegetation-progress.md)をSourceなし3Runtime／実Chromeまで限定受入。形状・材質と密度／LOD・風Motionの時間品質、N3以後と写実品質／全frame60FPSは継続。

2026-10-24：[N0固定／N1のTerrain・地表・接地歩行](nature-terrain-progress.md)を限定受入。Sourceなし3Runtime／実Chromeの確認を保存し、次はN2の植生・風・影・密度／LODへ進む。

# 標準C#によるLLM向け描画制作 — 現状確認と再優先ロードマップ

2026-10-09のVFX追加（V2）：[有限Emitter進捗・性能](vfx-gpu-emitters-progress.md) / [公開C#・入力と保存契約](../spec/vfx-gpu-emitters-v1.md)。汎用NumericHistoryInputUniformの明示役割を公開し、ゲーム側の継続rate／burst／開始停止／Move／Kill／pause-stepと3 NumericHistoryを接続した。JSON26は使用時だけ、旧V1 JSON25／普通のUniform reset／既存容量を維持する。focused34・別process復元2・V1回帰32・既存API90、1080p共有火花600／雨180／加算粉塵180frame・通常画像転送0・回収を確認。有限ringと解析cold再構成の初回範囲。Color History混在／GPU2／alpha煙・billboard／大量粒子・LLM制作評価は後続。通常制作でengine内のSample分岐を追加せず、公開C#から異なる効果を構成する。

ゲーム制作全体の追加優先順は[LLMゲーム生成ロードマップ](llm-game-generation-roadmap.md)を参照する。2026-10-08の議論により、生成物を受け入れる共通SDK／公開API、実装と一致する探索・診断、生成→Build→試遊→観測→修正、汎用入力・UI・音、必要素材の取り込みを先行候補にする。本書の公開描画・四層・自由なPass／Resource構成を再利用し、Animation／Navigation／VFX等は作品に応じて追加する。制作pilotの評価と各描画機能の実GPU・品質・性能確認は区別する。これは追加計画であり、以下の実装現在地・元の長期計画を変更しない。

2026-10-08の追加（10.67）: [影の比較結果補間・進捗](shadow-interpolation-progress.md) / [公開C#・Filterと保存契約](../spec/shadow-interpolation-v1.md)。`RenderShadowFilter`／`WithFilter`を制作入口にし、Single／Cascade、Material／G-buffer／Color／Computeの同じ公開Shader・所有・Capability検査へ接続した。texel中心のbilinear比較結果を使い、radius0は最大4、radius1は重複をまとめて最大16texel。Nearestの旧JSON1／2・IR・生成Source hashを維持し、補間使用時だけJSON3／4・IR22へ進める。Filter変更は候補Cookが必要で、通常の投影・Cascade値更新／Refitでは保持する。

Runupの実画面でShadow段差の改善、Beach180frame・Camera179変更・1920×1080 producer→1440×810共有Present、4History世代1・通常画像転送0・正常回収を確認。producer709／709・consumer23／23・NT9／9、native peak857,786,768bytesは10.66と同じ。重みの丸めは新helperの出力だけを0〜1へclampし、厳密なconsumer検査を維持する。Catalog v64／21契約・raw32,737bytesで従来容量内。独立oracle／性能の確定結果は専用進捗へ記録する。LLM制作評価、一般Cascade／Temporal品質・Slope bias／contact shadow、Native／SDK／他Target・安定60は後続。以下は各時点の履歴。

2026-10-08の追加（10.66）: [沿岸Sceneの空気輸送・進捗](coastal-air-progress.md) / [公開C#・同View契約](../spec/coastal-air-v1.md)。既存公開APIの1 HDR Color Passで、最前面の同View DepthへRGB大気と明示低層mistを合成し、同Sun／Shadow／近似Sky ambientを使う。24Pass／4Historyと既存上限を維持。同じ実Shadow mapがGraphで重複する問題をexact Scene／ID／hashの照合で訂正した。focused GPU41 passed、最終180frame／Camera179変更・1920×1080 producer→1440×810共有Present・通常画像転送0、producer709／709・consumer23／23・NT9／9の回収を確認。

追加Air Pass GPU中央値2.04288ms／p95 4.24929ms、同条件の短いA/Bで全GPU中央値13.266→17.038ms、native peakは33,177,984bytes（約31.64MiB）増。次は低解像度／LUT等による費用削減と時間品質。一般joint transport／反射光路／広域品質／全Console／安定60、新しい基盤機能全体やLLM制作評価の完成とは区別する。以下は各時点の履歴。

2026-10-08の追加（10.65）: [Shadow投影精度改善](shadow-aliasing-progress.md)。公開WithProjection／HasSameLayout／WithShadows／SetMaterialで、実形状と共通Geometry Boundsに基づくゲーム側の一度きりfitを制作。Source inspectionのcoverage／world texel／clip範囲と、公開G-buffer／ShadowVisibilityの可視率表示を追加し、反射と影の問題を切り分ける。既存Productで実移動表示を確認。一般Scene自動fit・連続PCF／斜面bias・LLM制作評価は未完成。

2026-10-08の追加（10.64）: [可視太陽円盤・海Scene](visible-sun-progress.md) / [公開C#契約](../spec/visible-sun-v1.md)。Sunの表示角直径・limb・pixel filter・任意Flareを公開設定へ置き、既存Sky Passへ生成する。Source inspectionでSun高度・表示角直径・投影UV・画面内判定を取得でき、画面外と遮蔽を推測せず切り分ける。API93／代表GPU14・実1080p描画の移動表示／回収を確認した。LLM制作評価・全Sky品質・安定60の完成とは区別する。以下は各工程時点の履歴。

2026-10-08、10.63：[水際・泡の時間品質とQ4光学](water-time-and-optics-progress.md) / [公開C#・同View／Shadow契約](../spec/water-time-and-optics-v1.md)。Film Geometry／coverage、明示appearance confidence、receiver／donor SSR、同NormalのSnell fallback、波Hessianと受光面のbounded causticsを公開Shaderから組み立てる。一般Deferred Material Shadowの実行／共有を補い、既存32 Native内へCloud compact opt-inとcausticsの宣言を整理。実Scene23Pass／4History・移動20秒・1080p共有表示・通常転送0・回収を確認。API／Catalog／実GPUの接続は成立したが、LLM制作成功率と参照品質の完成とは分ける。GPU中央値13.1788ms／通常短期51.8016FPSで安定60未達。次は反射の評価予算と水際・細泡の一般動画品質、その後Q5。以下は各時点の履歴。

2026-10-08、10.62：[Q3のworld泡・現在flow・細部](foam-detail-q3-progress.md) / [公開C#契約](../spec/foam-detail-v1.md)。同Passの二出力とowned Data／Mipからflow stretch・二位相移流・erosion／bubbleを構成する。明示clear背景合成でSampleの別Passを減らし、既存Graph／History／保存上限を維持。CPU48／GPU27確認、20秒の1080p共有表示・移動・4History・通常転送0・回収を確認。制作API／Catalogは接続したが、LLM制作の手数・成功率を未測定のまま改善済みとしない。次の品質・性能残務は専用進捗へ。以下は各時点の履歴。

2026-10-08の現在地は10.61。[光学色境界とQ2の初回接続](coastal-runup-progress.md) / [公開契約](../spec/coastal-runup-v1.md)。signed三角地形と共通水位／厚さ／接触／flowをGeometry・Coastへ接続し、光学診断と明示fallbackを公開。Native契約の安全な再利用もゲームへ公開した。CPU91・代表GPU15・20秒の移動共有表示と回収を確認。次は水際の格子・薄膜の品質→Q3の細泡、Q4ではdonor欠落から検索できる明示屈折seed／Scene反射・caustics。参照品質、保存的solver、安定60、大容量owned／Consoleは完成扱いしない。以下は工程時点の履歴。

2026-10-08の現在地は10.60。[海の参照品質の最初の制作基盤](ocean-reference-quality-foundation-progress.md) / [標準C#の公開契約](../spec/ocean-reference-quality-foundation-v1.md)。CPU係数RMS制作／診断、Fragment footprint、有限scalarのSource-only Live inspectionを追加し、実Sceneの波・素材・雲と3視点へ接続した。CPU31確認・1080p共有表示・20秒の移動と4History保持を確認。Q0全光学診断／Q1の参照品質は未認証。次は色境界の診断・修正、その後Q2。

2026-10-08の海の品質再調査: [参照映像に向けた追加ロードマップ](ocean-reference-quality-roadmap.md)。実装は10.59のまま、機能完成と画質完成を分ける。Q0の波高・成分診断→Q1の主波／細波配分と素材・照明→Q2の沿岸水位／遡上・引き波→Q3の砕波・細泡→Q4のScene反射／caustics→Q5の連続水中視点→Q6の景観仕上げ→Q7の全体統合を追加。Temporal／性能・容量・owned保存は必要になった工程から接続する。既存FFT／2帯域／Normal mapping／SSR／Probeを未実装として再開せず、field velocity、receiver／donor guide、appearance History、反復state等の不足だけ一般の公開C#契約へ追加する。代表動画の品質が未達なら数値passedで完成扱いしない。

2026-10-08の現在地は10.59。[一般Material field・沿岸Historyと性能](material-fields-and-coast-progress.md) / [公開C#・所有・時間契約](../spec/material-fields-and-coast-v1.md)。標準C#の同owner Compute→Material Surfaceを宣言／実行／Cook／所有保存／候補交換／Inspect／Catalogへ接続した。Windows fused Deferredの限定初回で、湿りを泡と同じHistoryへ保持し砂の色・粗さを両Layerへ反映する。focused19／CPU Catalog92、1080pのProfile180／true NoProfile600・通常転送0・回収を確認。GPU中央値10.404ms／p95 12.111ms、host短期66.764FPSだがp95 20.026msで安定60未達。一般の制作APIを先に整備し、専用Postによる色だけの代替は使わない。次は十分な遡上／引き波と、実測に沿った雲・反射／画像帯域／Present待ちの改善。以下は各工程時点の履歴。

2026-10-08の現在地は10.58。[Tidal Coveの品質制作・結果と次の依存](tidal-cove-progress.md) / [公開水面の法線・泡／屈折confidence](../spec/water-surface-appearance-v1.md)。標準C#の組み立てAPIから品質順1・2の初回改善と4の照明接続を実装。FFT64／細波、同Source雲LUT・低解像度輸送、太陽Shadowを接続した。GPU stage中央値14.379ms／p95 18.541ms、4History／通常画像転送0／回収を確認。参照品質・安定60・高品質Sceneの大容量owned保存は未完。次は一般Compute field→Materialの公開bindingとCompute→Deferred依存、同world沿岸fieldの湿り保持／乾燥。現行Materialのnumeric field不足を、postの見かけだけで完了にしない。以下は各工程時点の履歴。

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](tidal-cove-progress.md) / [公開Live数値更新](../spec/render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の現在地は10.56。**泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[詳細結果・残務](foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](../spec/foam-motion-console-v1.md)。公開制作APIからworld泡・旧頂点・packed Surface・HDRの4 History、明示FrameTransientと完全owned Console Pipelineを組み立てた。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。長期60FPS、全海構成のConsole統合、Native全GPU／SDK／他Target、一般動画品質は未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の現在地は10.55。[海の描画・優先順の追加実装](ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](../spec/ocean-rendering-priority-v1.md)。1のchoppy FFT／Jacobian泡、2の2帯域・固定格子LOD、3の同Source Sky／Sun／反射ray Cloudは実GPU確認済み。4の限定前変形Motion／Temporal、5のworld海底深度・勾配付き波減衰／岸泡、6の平面水域RGB輸送、7の有限event ripple／短いwakeは実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。公開C#からsurface・Shader・Pass・Resource・Historyを構成し、既存容量／保存上限を維持する。全海構成のConsole統合／1080p動画・動く海／長期60、一般clipmap／実breaking／physical caustics／透明sprayは未認証。確定結果は専用進捗と末尾10.55へ記録し、以下の10.54以前は履歴として読む。

2026-10-08の現在地は10.54。[World泡の蓄積・大規模GPU FFT](water-foam-and-large-fft-progress.md) / [公開C#・Clock／保存契約](../spec/water-foam-and-large-fft-v1.md)。world平面fieldのHistory／flow／指数減衰→生成、公開Signal.wへの合成、scalar Clock宣言を含むPlan22、N8～256と描画gridの分離を標準C#制作へ接続した。最終Product v10／GPU v8は149確認（CPU85含む）、実Console v2は25確認passed、正常回収を確認。N256／grid64／foam64の実1080p共有Present、旧Playを保持する完全Reload、same-time idempotenceとcold Restartを確認し、FMV1の既存Mesh上限を維持する。次はchoppy／Jacobian・cascade／LOD・前変形Motion・一般品質。UE Water全体／長期60の完成とは区別し、末尾10.54と専用進捗を参照する。以下の10.53以前の現在地は履歴として読む。

2026-10-08の現在地は10.53。[水面の1080p容量削減・Console統合](water-1080p-console-progress.md) / [公開APIと所有・表示契約](../spec/water-1080p-console-v1.md)。専用論理約316.41→221.49MiB、専用実確保約229.92MiBを既存256MiB内へ収める。Halfは作者の明示選択とし、汎用Surface／Layer／Compute／Color・所有候補交換を維持する。Consoleは固定FFT設定とGame.Tick由来Time、完全owned光学値Reload、共有表示とRestartへ接続する。次は泡History／choppy FFT／cascade・LOD／前変形Motion・一般品質で、UE Water全体・長期60の完成とは区別する。詳細は末尾10.53を参照し、以下の10.52以前の現在地は履歴として読む。

2026-10-08の現在地は10.52。[屈折・水深の色・泡・GPU FFT](water-surface-and-fft-progress.md) / [公開C#・同View Layer・所有と保存契約](../spec/water-surface-and-fft-v1.md)。1つの一般選択Layer、名前付きDepth、空気側のscreen-space屈折・Beer–Lambert減衰・瞬間的な泡、N8／16のGPU radix-2 FFTを公開APIから組み立てる。代表確認と容量・費用の限界は末尾10.52を参照する。次は1080p向け背景の軽量化と容量削減、Console／Reload／共有表示、その後に泡History・choppy FFT・cascade／LOD。以下の10.51以前の「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地は10.51。[一般Compute→GeometryとGerstner海面](compute-geometry-and-ocean-progress.md) / [公開C#・GPU検査・所有と保存](../spec/compute-geometry-and-ocean-v1.md)。Retained頂点Bufferを公開`GeometryVertices`で同frameのForward／fused Deferred／Shadowへ接続し、少数Gerstner波・解析Normal・Time Uniformから反射する不透明海面を構成する。R27は限定着手で、Plan20は使用時だけ。範囲と残務は末尾10.51、確認結果と費用は専用進捗を参照し、以下の10.50以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.50。[Console大気統合・雲影・Cloud Temporal](development-atmosphere-and-cloud-progress.md) / [公開C#・所有と保存](../spec/development-atmosphere-and-cloud-v1.md)。完全Bundleのstaged Asset採用と共有Game View、選択Sunだけの地表雲影、低解像度3 Historyのstatic-world雲再投影を公開APIから構成した。IR21／Plan19は使用時だけで旧schema・容量を維持する。代表確認と残務は末尾10.50を参照し、以下の旧「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.49。[大気の背景GPU準備・雲照明LUT](atmosphere-residual-progress.md) / [公開C#・世代と所有契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)を追加した。5工程の初回範囲は実装済みで、今回はoffscreenでの背景GPU候補準備／idle採用と、公開packed XYZのRetained雲照明LUTを進めた。確認結果と残務は末尾10.49・専用進捗を参照し、以下の旧「最新」「次」は履歴として読む。

2026-10-07の最新工程（10.48）: [Camera移動と共通Frame Fence](render-60fps-priority-progress.md) / [公開C#・所有・計測契約](../spec/render-60fps-priority-v1.md)。Camera変更時の保守的CPU headroom／旧full fallback、Frame.Camera／BuildFrame selection Camera、Source Uniform分離とDeferred Source／Post／共有copyの1Submit／owner Fence、bounded first-person fixture、exact immutable Material検査再利用を追加。v8の同Product一人称600は旧Builder＋2Submit 60.1740→新Builder＋2Submit 60.0482→新Builder＋1Submit 62.3077FPS。v9のMaterial cache比較は63.3607→63.8748FPS、reply p95 19.8416→19.1548msだが最大29.5352→30.8118msは悪化し、安定60未達。Catalog v47／21／実32,756bytes・75確認、Material focused57確認passed。通常画像転送0・Camera599変更・true NoProfile・同seq Capture RGBA一致・Reload／旧候補保持／回収を確認。v7予備は履歴として下記10.48で区別する。

10.47の履歴: [CPU準備・輸送二出力・共有表示の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。Scene typed私有proof、Live最大2件FIFO、Builderのexact instance頂点loop receiptまで接続。最終v6はCatalog v46／21契約／実32,763bytes。同Product・両FIFOの各600動画Presentで旧Builder検査56.5921→reuse61.1537FPS、入力中央値1.8873→.6440ms。成功reply host readの平均16.3522msだが188／567間隔が16.67ms超で安定60FPSは未達。producer1080p／Swapchain1440×810 scaled、scanout未測。**当時NoProfileとしたv5／v6は空環境値の不具合で実際にProfilerが有効だった。旧数値は保持し、無効の比較として扱わない。** v5の直接入力／FIFO比較と追加GPU115／Catalog73確認は下記10.47へ。旧「最新」「次」は履歴として読む。

10.47の最初の4段階（v4時点の履歴）: [CPU準備・Compute二出力・画面データ・共有Submitの4段階](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。同Draw私有準備と全byte比較、公開ComputePair、GBufferImage／center再利用、Postと共有copyの同Submitを接続。pair選択時IR19／Plan18、Catalog v45／21契約／32,758bytes。動画600共有Presentの観測throughputは49.71FPSで60FPS未達。段階別の効果と悪化は下記10.47と進捗を参照する。追加前v4の結果であり、v5／v6とは別Product。

2026-10-07の最新工程（10.46）: [大気・雲の再利用LUTと低解像度評価](atmosphere-volume-performance-progress.md) / [公開C#・cache契約](../spec/atmosphere-volume-performance-v1.md)。一般Retained Computeの依存別再利用、Sky View LUT、RGB輸送のDepth-aware低解像度評価を公開Shader／Pass／Resourceから選ぶ。1080p同Productの各240共有Presentで大気＋雲GPU中央値16.50→4.75ms、producer wall33.49→21.61ms、通常画像転送0を確認。60FPS未達、薄形状の欠落、総native allocation約4.08MiB増を保持する。Catalog v44／21契約／32,322bytes、cache使用Planのみ17。次は残るhost／GPU主費用と動画・薄形状品質、dirty CPU表／背景GPU採用待ち、雲lighting LUT／雲影／Temporal。旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.45）: [大気LUT・複数散乱・動的世代・Volume Shadow・雲](atmosphere-transport-progress.md) / [公開C#契約](../spec/atmosphere-transport-v1.md)。提案した5工程の初回範囲を公開Shader／Pass／Resourceへ接続。Windows CoreCLR CPU189、Lookup29／Transport15／Runtime16／Cloud50（CPU28含む）確認、owned cold・失敗旧版保持・通常画像転送0・正常回収。Catalog v43／21契約／32,682bytes。1080p GPU描画と1440×810共有Presentを240回確認したが、warm producer中央値33.2229msで60FPS未達。次は再利用LUT／低解像度評価などのGPU費用削減、動的GPU採用待ちと雲品質。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程: [物理大気の公開制作](atmosphere-sky-progress.md)／[空・太陽光・IBL・遠景合成契約](../spec/atmosphere-sky-v1.md)。現在地10.44。球状Rayleigh／Mie・任意ozoneの単一散乱Sourceを、同じSky Cube／直接太陽光／IBLとRGB遠景Color Passへ接続。Windows CoreCLR CPU92／実GPU12、156,394bytesのowned compiler-free cold exact・失敗旧版保持・正常回収、実1080p240frame／通常画像転送0を確認。Sample15Pass、数値一枚31.64MiBの論理削減。一般Cube IR18／Cube Plan16と旧Cubeなしschemaを維持。雲・複数散乱・動的再Cook・Native全GPU／他Target・長期60は後続。以下の10.43以前の最新／次は履歴として読む。

2026-10-07の最新工程: [GI更新の背景CPU準備・同期負荷削減](gi-update-hitch-progress.md)／[公開契約](../spec/gi-update-background-preparation-v1.md)。現在地10.43。私有完成pair／Snapshotの背景準備、generic opt-in provider／Renderer factory、owned GPU全float検査を接続し、標準C#の宣言と最新性・失敗旧版保持を維持。対照／改善各34確認passed、開始IPC319／171→17／40ms、採用195／205→122／98ms。採用sample222／161msが残るため、次はfull Snapshotと再検査、reply／audit保存、consumer／Present境界。長期60・一般GI品質・Native全GPU／他Targetは後続。以下の10.42以前の最新／次は履歴として読む。

2026-10-07の最新工程: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-progress.md)／[公開C#・所有と切替契約](../spec/resident-probe-capture-v1.md)。最新現在地は10.42。同依存の完全Capture世代とconsumer Device／Swapchainを再利用し、exact新旧ack・lane世代終了解放・保持liveと固有回収を維持する。CoreCLR対照33／再利用34、API54確認passed。Capture3Renderer→1、Cube全bits一致、採用sample間隔約44〜45%減を確認したが、gate更新全体は約2.14→3.23秒へ悪化した。次はproducer候補Device／最終Captureと採用前の残る停止を分解する。一般GI品質・長期60は後続。以下の常駐化を次とする記述は各工程時点の履歴として読む。

2026-10-07の最新工程: [受理済みSceneからの自動GI・Console共有表示](development-automatic-gi-progress.md)／[公開C#・操作契約](../spec/development-automatic-gi-v1.md)。最新現在地は10.41。作者が選ぶCapture依存・Program roleからSourceを作り、公開schedulerとgeneric staged providerで完全世代を1080pへ自動反映する。以降の「Console自動GI未接続」等は各時点の履歴として読む。

2026-10-07の最新工程: [Scene変化からの動的GI](dynamic-gi-runtime-progress.md)／[公開C#・遅延契約](../spec/dynamic-gi-runtime-v1.md)。私有Sourceの検査、active1＋最新dirty1、既定strict／明示最大age、完全世代の背景採用を標準C#から構成する。最新現在地は10.40。単一Probe・単一bounceのruntime更新であり、Console自動scheduler／常駐Capture／多bounce／長期60は後続。

2026-10-06の最新工程: [Probe背景更新の遅延分解とConsole共有表示](development-probe-background-progress.md)／[公開API](../spec/development-probe-background-v1.md)。Cache／pacing、最大2候補の背景準備、小さいmetadata poll、Play継続とshared consumer終了ack付き旧owner回収を接続した。最新現在地は10.39。背景Renderer初期化に重なるQueueSubmitの20〜30ms級停止は残り、常駐context／Device再利用を次の性能候補とする。

2026-10-06の前工程: [予算付きProbe更新・完全世代交換・動的GIの初回](dynamic-probe-update-progress.md)／[公開C#契約・CLI](../spec/dynamic-probe-update-v1.md)。Capture面・Diffuse／GGX texel・Depth visibilityを作者のDraw間で進め、明示Queue予算と現在Source／Revisionを検査する。完全な世代だけを最新受理済み照明値へrebaseして候補交換する。最新現在地は10.37。次は同期Setup／1面Capture／候補交換のspikeとSource遅延政策、その後にConsole scheduler・一般Scene品質。2 Probe完全保存容量の延期を維持する。以前の動的更新を未着手／次工程とする記述は各時点の履歴として読む。

2026-10-06の「次は1の制作API整備を優先」で[一般材質の照明成分・SSR／Probe交換](surface-lighting-authoring-progress.md)を追加。[公開C#契約](../spec/surface-lighting-authoring-v1.md)の型付きEmission／直接光全体／間接Diffuse／間接Specular、作者が選ぶ同G-buffer出力から、Specularだけを交換する。Windows CoreCLR20主要確認、2Cameraの全RGB参照、owned cold、未使用非finite候補の旧版保持、通常画像転送0と正常回収を確認。最新現在地は10.33。追加出力のShadowと関連値一括Reloadは後続で、独立Bindingの変更は全候補を再Applyする。次はroughness GGX filter、その後に予算付きProbe／動的GI。2 Probe完全保存容量の延期を維持する。以下の一般材質分離を未実装とする記述は各時点の履歴として読む。

2026-10-06の「次は色差の切り分け、その後にProbe配置・遮蔽対策」で[部品分解・反射先配置と遮蔽](probe-colour-and-reflection-placement-progress.md)を追加した。[公開契約](../spec/probe-colour-and-reflection-placement-v1.md)のGPUなし重要hit診断とtyped Box出口から、作者がdonor配置／SPV／coverageを標準C#で組み立てる。GPU Cube×BRDF×重みは全154点で通常色と一致し、主差をsamplingへ局在した。旧HDR2条件failedは維持する。新配置・遮蔽10条件は両Runtimeで基準内だが、Box gateは隠れ重み約92%減と正常寄与の拒否増を併記し、明示選択に保つ。最新現在地は10.28。次は非AABB補正と明示fallbackをhit／miss参照で比較する。以下の色分解・配置対策を次とする記述は各時点の履歴として読む。

2026-10-06の「次は反射方向・Box parallaxの品質評価」で[方向API・実形状対照](static-probe-reflection-quality-progress.md)を追加した。[公開契約](../spec/static-probe-reflection-quality-v1.md)の`MaterialSpecularProbe.SampleDirection`をForward／Deferredと探索へ接続し、2Scene・2Camera・3roughness・3receiverの36viewを測定した。AABB平均24.313°→0°、workshop48.701°→5.282°だが、最大140.631°、31miss／27 hidden hitが残る。方向契約13条件は確認済み、低roughnessのHDR2条件は未解決で両Runtimeのfailedを保持した。最新現在地は10.27。次はHDR sampling／BRDF／補間の切り分け、重要反射先のdonor／coverage比較と非AABB補正を必要な範囲で選ぶ。以下の反射品質未着手は各時点の履歴として読む。

2026-10-06の「実SceneでSSR＋Probeの合成とfallback比較」で[公開反射合成と実Scene比較](screen-probe-hybrid-progress.md)を追加。[C#契約](../spec/screen-probe-hybrid-v1.md)の材質応答と反射項交換を作者のDeferred／Compute／Colorへ接続し、単一Probe・4方式・2Cameraを比較した。Windows CoreCLRの13主要確認、通常readback0・owned cold・旧候補保持・正常回収を確認。疎ROIではhybridの色誤差が下がったが、SSRの縞・hidden ROI0・offscreen1点の制約を残す。最新現在地は10.30。次はhit精度・filter／Temporalと重要反射先の代表品質。2 Probe完全保存容量はユーザー判断で後回し。以前のSSR＋Probe実Scene合成を次とする記述は履歴として読む。

2026-10-06の「次は非AABB形状の補正とfallbackの比較よろしく」で[Depth補正・fallback比較](probe-depth-parallax-progress.md)を追加した。[公開C#契約](../spec/probe-depth-parallax-v1.md)のTraceReflection／TraceRayとdonor方向callbackから、Box・未補正ray・outside色を作者が選べる。Workshopの2Camera合算平均角度はnorth 5.325°→3.526°、east 3.598°→4.917°で、改善と悪化を併記してdonor別opt-inに保つ。Depth shellの誤hit7／17と見落とし6／15、遮蔽改善なしを記録。両Runtime各105検査、単一donor owned cold、通常readback0・正常回収を確認した。2donor DPVは受理するがTPB2は既存512KiBを超え明示拒否。最新現在地は10.29。次は反射先を含むfull SceneでSSR／Probeの明示合成とconfidence／fallbackを比較する。以下の非AABB補正を次とする記述は履歴として読む。

2026-10-06の「次はConsoleでのProbe配置・Capture条件変更と診断表」で[公開C#再authoringのConsole統合](development-probe-authoring-progress.md)を追加した。[公開契約](../spec/development-probe-authoring-v1.md)から明示Capture Source→GPUなし配置・予算Inspect→共有SPB／SPV Bake→作者の完全照明宣言→照明限定Cook→owned TPB2候補へ接続する。初回は単一Deferred Targetの一donor。CoreCLR ConsoleでSample Core／Native Runner・SDK2 Core各26確認、失敗旧warm保持・完全保存・別PIDcold・exact Restart後の1080p再表示と通常画像転送0を確認した。現在地は10.26、次は反射方向／Box parallaxの実形状対照。Source照合は作者提供Sourceについての証明で、Runner Sceneの自動認証や一般GI完成ではない。以下の10.25以前の次工程記述は各時点の履歴として読む。

2026-10-08の海の品質再調査: [参照映像に向けた追加ロードマップ](ocean-reference-quality-roadmap.md)。実装は10.59のまま、機能完成と画質完成を分ける。Q0の波高・成分診断→Q1の主波／細波配分と素材・照明→Q2の沿岸水位／遡上・引き波→Q3の砕波・細泡→Q4のScene反射／caustics→Q5の連続水中視点→Q6の景観仕上げ→Q7の全体統合を追加。Temporal／性能・容量・owned保存は必要になった工程から接続する。既存FFT／2帯域／Normal mapping／SSR／Probeを未実装として再開せず、field velocity、receiver／donor guide、appearance History、反復state等の不足だけ一般の公開C#契約へ追加する。代表動画の品質が未達なら数値passedで完成扱いしない。

2026-10-08の現在地は10.59。[一般Material field・沿岸Historyと性能](material-fields-and-coast-progress.md) / [公開C#・所有・時間契約](../spec/material-fields-and-coast-v1.md)。標準C#の同owner Compute→Material Surfaceを宣言／実行／Cook／所有保存／候補交換／Inspect／Catalogへ接続した。Windows fused Deferredの限定初回で、湿りを泡と同じHistoryへ保持し砂の色・粗さを両Layerへ反映する。focused19／CPU Catalog92、1080pのProfile180／true NoProfile600・通常転送0・回収を確認。GPU中央値10.404ms／p95 12.111ms、host短期66.764FPSだがp95 20.026msで安定60未達。一般の制作APIを先に整備し、専用Postによる色だけの代替は使わない。次は十分な遡上／引き波と、実測に沿った雲・反射／画像帯域／Present待ちの改善。以下は各工程時点の履歴。

2026-10-08の現在地は10.58。[Tidal Coveの品質制作・結果と次の依存](tidal-cove-progress.md) / [公開水面の法線・泡／屈折confidence](../spec/water-surface-appearance-v1.md)。標準C#の組み立てAPIから品質順1・2の初回改善と4の照明接続を実装。FFT64／細波、同Source雲LUT・低解像度輸送、太陽Shadowを接続した。GPU stage中央値14.379ms／p95 18.541ms、4History／通常画像転送0／回収を確認。参照品質・安定60・高品質Sceneの大容量owned保存は未完。次は一般Compute field→Materialの公開bindingとCompute→Deferred依存、同world沿岸fieldの湿り保持／乾燥。現行Materialのnumeric field不足を、postの見かけだけで完了にしない。以下は各工程時点の履歴。

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](tidal-cove-progress.md) / [公開Live数値更新](../spec/render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の現在地は10.56。**泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[詳細結果・残務](foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](../spec/foam-motion-console-v1.md)。公開制作APIからworld泡・旧頂点・packed Surface・HDRの4 History、明示FrameTransientと完全owned Console Pipelineを組み立てた。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。長期60FPS、全海構成のConsole統合、Native全GPU／SDK／他Target、一般動画品質は未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の現在地は10.55。[海の描画・優先順の追加実装](ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](../spec/ocean-rendering-priority-v1.md)。1のchoppy FFT／Jacobian泡、2の2帯域・固定格子LOD、3の同Source Sky／Sun／反射ray Cloudは実GPU確認済み。4の限定前変形Motion／Temporal、5のworld海底深度・勾配付き波減衰／岸泡、6の平面水域RGB輸送、7の有限event ripple／短いwakeは実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。公開C#からsurface・Shader・Pass・Resource・Historyを構成し、既存容量／保存上限を維持する。全海構成のConsole統合／1080p動画・動く海／長期60、一般clipmap／実breaking／physical caustics／透明sprayは未認証。確定結果は専用進捗と末尾10.55へ記録し、以下の10.54以前は履歴として読む。

2026-10-08の現在地は10.54。[World泡の蓄積・大規模GPU FFT](water-foam-and-large-fft-progress.md) / [公開C#・Clock／保存契約](../spec/water-foam-and-large-fft-v1.md)。world平面fieldのHistory／flow／指数減衰→生成、公開Signal.wへの合成、scalar Clock宣言を含むPlan22、N8～256と描画gridの分離を標準C#制作へ接続した。最終Product v10／GPU v8は149確認（CPU85含む）、実Console v2は25確認passed、正常回収を確認。N256／grid64／foam64の実1080p共有Present、旧Playを保持する完全Reload、same-time idempotenceとcold Restartを確認し、FMV1の既存Mesh上限を維持する。次はchoppy／Jacobian・cascade／LOD・前変形Motion・一般品質。UE Water全体／長期60の完成とは区別し、末尾10.54と専用進捗を参照する。以下の10.53以前の現在地は履歴として読む。

2026-10-08の現在地は10.53。[水面の1080p容量削減・Console統合](water-1080p-console-progress.md) / [公開APIと所有・表示契約](../spec/water-1080p-console-v1.md)。専用論理約316.41→221.49MiB、専用実確保約229.92MiBを既存256MiB内へ収める。Halfは作者の明示選択とし、汎用Surface／Layer／Compute／Color・所有候補交換を維持する。Consoleは固定FFT設定とGame.Tick由来Time、完全owned光学値Reload、共有表示とRestartへ接続する。次は泡History／choppy FFT／cascade・LOD／前変形Motion・一般品質で、UE Water全体・長期60の完成とは区別する。詳細は末尾10.53を参照し、以下の10.52以前の現在地は履歴として読む。

2026-10-08の現在地は10.52。[屈折・水深の色・泡・GPU FFT](water-surface-and-fft-progress.md) / [公開C#・同View Layer・所有と保存契約](../spec/water-surface-and-fft-v1.md)。1つの一般選択Layer、名前付きDepth、空気側のscreen-space屈折・Beer–Lambert減衰・瞬間的な泡、N8／16のGPU radix-2 FFTを公開APIから組み立てる。代表確認と容量・費用の限界は末尾10.52を参照する。次は1080p向け背景の軽量化と容量削減、Console／Reload／共有表示、その後に泡History・choppy FFT・cascade／LOD。以下の10.51以前の「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地は10.51。[一般Compute→GeometryとGerstner海面](compute-geometry-and-ocean-progress.md) / [公開C#・GPU検査・所有と保存](../spec/compute-geometry-and-ocean-v1.md)。Retained頂点Bufferを公開`GeometryVertices`で同frameのForward／fused Deferred／Shadowへ接続し、少数Gerstner波・解析Normal・Time Uniformから反射する不透明海面を構成する。R27は限定着手で、Plan20は使用時だけ。範囲と残務は末尾10.51、確認結果と費用は専用進捗を参照し、以下の10.50以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.50。[Console大気統合・雲影・Cloud Temporal](development-atmosphere-and-cloud-progress.md) / [公開C#・所有と保存](../spec/development-atmosphere-and-cloud-v1.md)。完全Bundleのstaged Asset採用と共有Game View、選択Sunだけの地表雲影、低解像度3 Historyのstatic-world雲再投影を公開APIから構成した。IR21／Plan19は使用時だけで旧schema・容量を維持する。代表確認と残務は末尾10.50を参照し、以下の旧「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.49。[大気の背景GPU準備・雲照明LUT](atmosphere-residual-progress.md) / [公開C#・世代と所有契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)を追加した。5工程の初回範囲は実装済みで、今回はoffscreenでの背景GPU候補準備／idle採用と、公開packed XYZのRetained雲照明LUTを進めた。確認結果と残務は末尾10.49・専用進捗を参照し、以下の旧「最新」「次」は履歴として読む。

2026-10-07の最新工程（10.48）: [Camera移動と共通Frame Fence](render-60fps-priority-progress.md) / [公開C#・所有・計測契約](../spec/render-60fps-priority-v1.md)。Camera変更時の保守的CPU headroom／旧full fallback、Frame.Camera／BuildFrame selection Camera、Source Uniform分離とDeferred Source／Post／共有copyの1Submit／owner Fence、bounded first-person fixture、exact immutable Material検査再利用を追加。v8の同Product一人称600は旧Builder＋2Submit 60.1740→新Builder＋2Submit 60.0482→新Builder＋1Submit 62.3077FPS。v9のMaterial cache比較は63.3607→63.8748FPS、reply p95 19.8416→19.1548msだが最大29.5352→30.8118msは悪化し、安定60未達。Catalog v47／21／実32,756bytes・75確認、Material focused57確認passed。通常画像転送0・Camera599変更・true NoProfile・同seq Capture RGBA一致・Reload／旧候補保持／回収を確認。v7予備は履歴として下記10.48で区別する。

10.47の履歴: [CPU準備・輸送二出力・共有表示の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。Scene typed私有proof、Live最大2件FIFO、Builderのexact instance頂点loop receiptまで接続。最終v6はCatalog v46／21契約／実32,763bytes。同Product・両FIFOの各600動画Presentで旧Builder検査56.5921→reuse61.1537FPS、入力中央値1.8873→.6440ms。成功reply host readの平均16.3522msだが188／567間隔が16.67ms超で安定60FPSは未達。producer1080p／Swapchain1440×810 scaled、scanout未測。**当時NoProfileとしたv5／v6は空環境値の不具合で実際にProfilerが有効だった。旧数値は保持し、無効の比較として扱わない。** v5の直接入力／FIFO比較と追加GPU115／Catalog73確認は下記10.47へ。旧「最新」「次」は履歴として読む。

10.47の最初の4段階（v4時点の履歴）: [CPU準備・Compute二出力・画面データ・共有Submitの4段階](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。同Draw私有準備と全byte比較、公開ComputePair、GBufferImage／center再利用、Postと共有copyの同Submitを接続。pair選択時IR19／Plan18、Catalog v45／21契約／32,758bytes。動画600共有Presentの観測throughputは49.71FPSで60FPS未達。段階別の効果と悪化は下記10.47と進捗を参照する。追加前v4の結果であり、v5／v6とは別Product。

2026-10-07の最新工程（10.46）: [大気・雲の再利用LUTと低解像度評価](atmosphere-volume-performance-progress.md) / [公開C#・cache契約](../spec/atmosphere-volume-performance-v1.md)。一般Retained Computeの依存別再利用、Sky View LUT、RGB輸送のDepth-aware低解像度評価を公開Shader／Pass／Resourceから選ぶ。1080p同Productの各240共有Presentで大気＋雲GPU中央値16.50→4.75ms、producer wall33.49→21.61ms、通常画像転送0を確認。60FPS未達、薄形状の欠落、総native allocation約4.08MiB増を保持する。Catalog v44／21契約／32,322bytes、cache使用Planのみ17。次は残るhost／GPU主費用と動画・薄形状品質、dirty CPU表／背景GPU採用待ち、雲lighting LUT／雲影／Temporal。旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.45）: [大気LUT・複数散乱・動的世代・Volume Shadow・雲](atmosphere-transport-progress.md) / [公開C#契約](../spec/atmosphere-transport-v1.md)。提案した5工程の初回範囲を公開Shader／Pass／Resourceへ接続。Windows CoreCLR CPU189、Lookup29／Transport15／Runtime16／Cloud50（CPU28含む）確認、owned cold・失敗旧版保持・通常画像転送0・正常回収。Catalog v43／21契約／32,682bytes。1080p GPU描画と1440×810共有Presentを240回確認したが、warm producer中央値33.2229msで60FPS未達。次は再利用LUT／低解像度評価などのGPU費用削減、動的GPU採用待ちと雲品質。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程: [物理大気の公開制作](atmosphere-sky-progress.md)／[空・太陽光・IBL・遠景合成契約](../spec/atmosphere-sky-v1.md)。現在地10.44。球状Rayleigh／Mie・任意ozoneの単一散乱Sourceを、同じSky Cube／直接太陽光／IBLとRGB遠景Color Passへ接続。Windows CoreCLR CPU92／実GPU12、156,394bytesのowned compiler-free cold exact・失敗旧版保持・正常回収、実1080p240frame／通常画像転送0を確認。Sample15Pass、数値一枚31.64MiBの論理削減。一般Cube IR18／Cube Plan16と旧Cubeなしschemaを維持。雲・複数散乱・動的再Cook・Native全GPU／他Target・長期60は後続。以下の10.43以前の最新／次は履歴として読む。

2026-10-07の最新工程: [GI更新の背景CPU準備・同期負荷削減](gi-update-hitch-progress.md)／[公開契約](../spec/gi-update-background-preparation-v1.md)。現在地10.43。私有完成pair／Snapshotの背景準備、generic opt-in provider／Renderer factory、owned GPU全float検査を接続し、標準C#の宣言と最新性・失敗旧版保持を維持。対照／改善各34確認passed、開始IPC319／171→17／40ms、採用195／205→122／98ms。採用sample222／161msが残るため、次はfull Snapshotと再検査、reply／audit保存、consumer／Present境界。長期60・一般GI品質・Native全GPU／他Targetは後続。以下の10.42以前の最新／次は履歴として読む。

2026-10-07の最新工程: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-progress.md)／[公開C#・所有と切替契約](../spec/resident-probe-capture-v1.md)。最新現在地は10.42。同依存の完全Capture世代とconsumer Device／Swapchainを再利用し、exact新旧ack・lane世代終了解放・保持liveと固有回収を維持する。CoreCLR対照33／再利用34、API54確認passed。Capture3Renderer→1、Cube全bits一致、採用sample間隔約44〜45%減を確認したが、gate更新全体は約2.14→3.23秒へ悪化した。次はproducer候補Device／最終Captureと採用前の残る停止を分解する。一般GI品質・長期60は後続。以下の常駐化を次とする記述は各工程時点の履歴として読む。

2026-10-07の最新工程: [受理済みSceneからの自動GI・Console共有表示](development-automatic-gi-progress.md)／[公開C#・操作契約](../spec/development-automatic-gi-v1.md)。最新現在地は10.41。作者が選ぶCapture依存・Program roleからSourceを作り、公開schedulerとgeneric staged providerで完全世代を1080pへ自動反映する。以降の「Console自動GI未接続」等は各時点の履歴として読む。

2026-10-07の最新工程: [Scene変化からの動的GI](dynamic-gi-runtime-progress.md)／[公開C#・遅延契約](../spec/dynamic-gi-runtime-v1.md)。私有Sourceの検査、active1＋最新dirty1、既定strict／明示最大age、完全世代の背景採用を標準C#から構成する。最新現在地は10.40。単一Probe・単一bounceのruntime更新であり、Console自動scheduler／常駐Capture／多bounce／長期60は後続。

2026-10-06の最新工程: [Probe背景更新の遅延分解とConsole共有表示](development-probe-background-progress.md)／[公開API](../spec/development-probe-background-v1.md)。Cache／pacing、最大2候補の背景準備、小さいmetadata poll、Play継続とshared consumer終了ack付き旧owner回収を接続した。最新現在地は10.39。背景Renderer初期化に重なるQueueSubmitの20〜30ms級停止は残り、常駐context／Device再利用を次の性能候補とする。

2026-10-06の前工程: [予算付きProbe更新・完全世代交換・動的GIの初回](dynamic-probe-update-progress.md)／[公開C#契約・CLI](../spec/dynamic-probe-update-v1.md)。Capture面・Diffuse／GGX texel・Depth visibilityを作者のDraw間で進め、明示Queue予算と現在Source／Revisionを検査する。完全な世代だけを最新受理済み照明値へrebaseして候補交換する。最新現在地は10.37。次は同期Setup／1面Capture／候補交換のspikeとSource遅延政策、その後にConsole scheduler・一般Scene品質。2 Probe完全保存容量の延期を維持する。以前の動的更新を未着手／次工程とする記述は各時点の履歴として読む。

2026-10-06の「次は1の制作API整備を優先」で[一般材質の照明成分・SSR／Probe交換](surface-lighting-authoring-progress.md)を追加。[公開C#契約](../spec/surface-lighting-authoring-v1.md)の型付きEmission／直接光全体／間接Diffuse／間接Specular、作者が選ぶ同G-buffer出力から、Specularだけを交換する。Windows CoreCLR20主要確認、2Cameraの全RGB参照、owned cold、未使用非finite候補の旧版保持、通常画像転送0と正常回収を確認。最新現在地は10.33。追加出力のShadowと関連値一括Reloadは後続で、独立Bindingの変更は全候補を再Applyする。次はroughness GGX filter、その後に予算付きProbe／動的GI。2 Probe完全保存容量の延期を維持する。以下の一般材質分離を未実装とする記述は各時点の履歴として読む。

2026-10-06の「次は色差の切り分け、その後にProbe配置・遮蔽対策」で[部品分解・反射先配置と遮蔽](probe-colour-and-reflection-placement-progress.md)を追加した。[公開契約](../spec/probe-colour-and-reflection-placement-v1.md)のGPUなし重要hit診断とtyped Box出口から、作者がdonor配置／SPV／coverageを標準C#で組み立てる。GPU Cube×BRDF×重みは全154点で通常色と一致し、主差をsamplingへ局在した。旧HDR2条件failedは維持する。新配置・遮蔽10条件は両Runtimeで基準内だが、Box gateは隠れ重み約92%減と正常寄与の拒否増を併記し、明示選択に保つ。最新現在地は10.28。次は非AABB補正と明示fallbackをhit／miss参照で比較する。以下の色分解・配置対策を次とする記述は各時点の履歴として読む。

2026-10-06の「次は反射方向・Box parallaxの品質評価」で[方向API・実形状対照](static-probe-reflection-quality-progress.md)を追加した。[公開契約](../spec/static-probe-reflection-quality-v1.md)の`MaterialSpecularProbe.SampleDirection`をForward／Deferredと探索へ接続し、2Scene・2Camera・3roughness・3receiverの36viewを測定した。AABB平均24.313°→0°、workshop48.701°→5.282°だが、最大140.631°、31miss／27 hidden hitが残る。方向契約13条件は確認済み、低roughnessのHDR2条件は未解決で両Runtimeのfailedを保持した。最新現在地は10.27。次はHDR sampling／BRDF／補間の切り分け、重要反射先のdonor／coverage比較と非AABB補正を必要な範囲で選ぶ。以下の反射品質未着手は各時点の履歴として読む。

2026-10-06の「実SceneでSSR＋Probeの合成とfallback比較」で[公開反射合成と実Scene比較](screen-probe-hybrid-progress.md)を追加。[C#契約](../spec/screen-probe-hybrid-v1.md)の材質応答と反射項交換を作者のDeferred／Compute／Colorへ接続し、単一Probe・4方式・2Cameraを比較した。Windows CoreCLRの13主要確認、通常readback0・owned cold・旧候補保持・正常回収を確認。疎ROIではhybridの色誤差が下がったが、SSRの縞・hidden ROI0・offscreen1点の制約を残す。最新現在地は10.30。次はhit精度・filter／Temporalと重要反射先の代表品質。2 Probe完全保存容量はユーザー判断で後回し。以前のSSR＋Probe実Scene合成を次とする記述は履歴として読む。

2026-10-06の「次は非AABB形状の補正とfallbackの比較よろしく」で[Depth補正・fallback比較](probe-depth-parallax-progress.md)を追加した。[公開C#契約](../spec/probe-depth-parallax-v1.md)のTraceReflection／TraceRayとdonor方向callbackから、Box・未補正ray・outside色を作者が選べる。Workshopの2Camera合算平均角度はnorth 5.325°→3.526°、east 3.598°→4.917°で、改善と悪化を併記してdonor別opt-inに保つ。Depth shellの誤hit7／17と見落とし6／15、遮蔽改善なしを記録。両Runtime各105検査、単一donor owned cold、通常readback0・正常回収を確認した。2donor DPVは受理するがTPB2は既存512KiBを超え明示拒否。最新現在地は10.29。次は反射先を含むfull SceneでSSR／Probeの明示合成とconfidence／fallbackを比較する。以下の非AABB補正を次とする記述は履歴として読む。

2026-10-06の「次はConsoleでのProbe配置・Capture条件変更と診断表」で[公開C#再authoringのConsole統合](development-probe-authoring-progress.md)を追加した。[公開契約](../spec/development-probe-authoring-v1.md)から明示Capture Source→GPUなし配置・予算Inspect→共有SPB／SPV Bake→作者の完全照明宣言→照明限定Cook→owned TPB2候補へ接続する。初回は単一Deferred Targetの一donor。CoreCLR ConsoleでSample Core／Native Runner・SDK2 Core各26確認、失敗旧warm保持・完全保存・別PIDcold・exact Restart後の1080p再表示と通常画像転送0を確認した。現在地は10.26、次は反射方向／Box parallaxの実形状対照。Source照合は作者提供Sourceについての証明で、Runner Sceneの自動認証や一般GI完成ではない。以下の10.25以前の次工程記述は各時点の履歴として読む。

2026-10-24の優先順見直し：[自然環境表現ロードマップ](nature-world-expression-roadmap.md)を追加。UE相当の長期能力と公開C#／一般Passによる制作を維持し、theHunter: Call of the Wildのような自然環境を当面の代表課題にする。N0の素材・Scene・予算固定→N1のTerrain／地表・歩行→N2の植生／風・影を先行し、光・天候・水、広域World、動物と環境音を統合する。以下の旧「次」「最優先」は記載日時の履歴として保持する。海・SSGI等の成果と残務は再利用し、局所調整の継続だけを現在の着手順にはしない。

2026-10-13：今回の制作は、ユーザー指定の **波打ち際を参考品質へ仕上げる → 受理した表現を再利用できる沿岸部品へ抽出 → 同条件画像比較とLLMの修正反復** を最優先とする。[制作契約](../spec/coastal-quality-authoring-v1.md)／[実画像・失敗・進捗](coastal-quality-authoring-progress.md)。機能数・CPU/GPU検査・白mask面積だけで画質を受理しない。APIやShaderの構成は標準C#で作者が変更できる入口を維持し、Tidal専用の固定Backend列を新設しない。以下の一般基盤・待ち時間の候補は保持するが、今回の制作順を置き換えない。

2026-10-12：[初回compiler確認・Module生成・Main切替](live-reload-latency-progress.md)。4family正常disk製品は工具確認を待たず、Live idle workerで必要な確認を準備。private候補の宣言Capture共有・分類初期経路の一度準備と、GPU commit前の受理Binding返却でMainの追加Exportを省いた。Default host依存のみ再利用し、fresh作者ALC／instanceと候補拒否・旧版保持を維持する。[契約](../spec/live-reload-latency-v1.md)。最終実cached Dは編集→新Present1.151→.559秒、新Compile Fは.748→.962秒。Module／Main全体とwarm CPU反復の追加短縮は未認定。確認875msは背景で実行しており、早い編集はまだ待つ場合がある。実1080pの画像一致／失敗復旧／交換後numeric反映・復元と全回収を確認した。

残る優先は **①Module初回PE／JIT・作者constructorの生成再利用 → ②Environment Bake約14msと変更Shader生成／Slang Compile → ③GPU候補scratch・検査・owner queue／Present待ち → ④resource付きShader／Compute／Resource／Historyの制作課題と差分交換範囲 → ⑤API探索・失敗箇所／接続経路 → ⑥Session永続保存・復元**。今回不採用のfile-backedロード・Release作者最適化を黙って復活させず、製品と実測を照合する。一般のLLM成功率、全Target／SDK／AOT、海の参考画質／GPU速度／安定60FPSは別の評価として維持する。以下の「次」は履歴として読む。

2026-10-12：[成功した依存生成の再利用](live-cook-dependency-progress.md)。4familyのSource生成／wrapper／hash／keyをcurrent／Session snapshotで再利用し、標準C#によるShader／Pass構成変更と現在の型・resource・C#行診断を維持した。Stage／kind／packed／scalar／vertex／layout／wrapper／生成binaryで区別する。[契約](../spec/live-cook-dependency-reuse-v1.md)。今回同条件のwarm8変更で依存26.34→1.93ms、Build60.52→42.03ms、割当24.83→16.34MB。前回約46msとは測定条件のばらつきがあり、今回のbaselineを基準とする。新実C／D／Fは旧実PNGと一致、失敗旧版保持と回収を確認した。一般LLM成功率や任意編集の即時反映の認定ではない。

残る優先は **①初回workerのcompiler確認・Module生成・Main切替 → ②反復Environment Bake約14msと変更Shaderの生成／Slang Compile → ③GPU候補scratch容量 → ④resource付きShader／Compute／Resource／Historyの制作・差分交換範囲 → ⑤API探索・失敗箇所／接続経路 → ⑥Session永続保存・復元**。固定小課題のCPU反復と初回費用、GPU候補の検査・切替待ちを分ける。海の参考品質／GPU高速化／安定60FPS、全Target／SDK／AOTは別残務。以下の「次」は履歴として読む。

2026-10-12：[CPU Compose／Cookを計測して製品再構築を削減](live-cpu-authoring-progress.md)。標準C#の組み立て方、現在の型・C#行・resource診断と依存key照合を維持し、4familyの検査済み不変Packageをjob／Sessionで再利用する。固定8反復のBuild中央値190.94→84.19ms、割当54.28→24.92MB。実C／D／F画像は変更前と一致、失敗旧版保持と回収を確認。[所有・容量・計測契約](../spec/live-cpu-authoring-reuse-v1.md)。これは一般のLLM制作成功率や初回Compileを含む即時反映の認定ではない。

残る優先は **①約46msのGenerate／Wrap／hash依存生成 → ②初回workerのcompiler確認・Module生成・Main切替 → ③GPU候補scratchの容量 → ④resource付きShaderとCompute／Resource／Historyの制作・差分交換範囲 → ⑤API探索・失敗箇所／接続経路 → ⑥Session永続保存・復元**。Environment Bake約13msは今回は維持する。依存再利用を加える際も、Stage／kind・packed policy・wrapper・ABI・recipeを明示keyにし、Source行が変わった失敗診断をIR cacheで古くしない。最初のworkerのcompiler確認は約642～742ms残り、実初回Dの総待ちは短縮していない。反復CPU時間と初回費用、private候補検査の停止を分けて扱う。海の参考画質・GPU高速化・安定60FPSと全Target／SDK／AOTは別残務。以下の「次」は履歴として読む。

2026-10-12：[同Deviceで単一Color Shaderを交換](live-color-shader-replacement-progress.md)。Shader以外の資源・Uniform・Sceneを維持する編集は、受理済みGPU1 ownerでprivate後段と全float領域を検査し、成功時だけShader／実行graph／Module Bindingを交換する。前段Motionは変更しない。対象外のShader／Pass／Resource／History変更は引き続き完全候補へ送る。新LLM制作Dは47→51nodeの公開C#式変更で、実画像観察まで進めた。GPU準備7.51ms／検査11.90ms、新Present.777秒、拒否旧D保持・復旧PNG一致。Cの部分交換PNGは完全候補と一致した。[適用範囲](../spec/live-color-shader-replacement-v1.md)／[実C・D比較](../artifacts/live-color-shader-replacement-20261012/comparison.html)。1固定構図の制作課題であり、自由変更全般の即時反映や一般成功率は認定しない。

次の優先順は、**①CPU Compose／Cook・Module生成／Main切替の残る待ちと候補scratch費用 → ②resourceを読むShaderとCompute／Resource／Historyを含む制作課題・差分範囲 → ③API探索と失敗箇所・接続経路の案内 → ④Sessionの永続保存・復元**。①は今回のDでCompose／Cook466ms、Module75ms、Main65msを測ったため、CPU処理の内訳と再利用を先に改善する。②は既存の公開制作APIで課題を作り、同Camera／clockのCaptureと資源・状態所有を検証してから交換範囲を広げる。変更の自由を小さな互換経路へ制限せず、対応外は完全候補を使う。複数課題で成功率・修正数・操作数・実画像までの時間を記録する。海の参考画質・GPU性能・安定60FPSと全Target／SDK／AOTは別の残務として維持する。以下の「次」は履歴として読む。

2026-10-12：[構造変更の待ちと実LLM制作課題](live-structural-iteration-progress.md)を追加。Deferredで使わないForward／UI／named Forwardの生成を省き、構造候補準備前の不要Drainを外して初期化内訳を公開。作者LLMが新Color Passを公開C#で制作し、同Camera・clockの実画像を観察してShader IRを29→47nodeへ1回修正した。反映1.44／1.05秒。1課題の制作循環と色の限定確認であり、一般LLM成功率・比較モデル／Three.jsへの優位性は未認証。新Color出力bufferの費用とShader input数を区別する。次の優先は **同Deviceで互換Shader／Passの候補準備＋旧History／Motionの隔離 → Compute／Resource／Historyを含む実制作評価とAPI探索性改善**。Session永続復元も残務として維持する。現在は構造変更で完全Rendererを作り、warm GPU owner作成は旧／新とも約0.26秒である。以下の「次」は履歴として読む。

2026-10-12：[Live比較UIとclock・History世代](live-comparison-ui-generation-progress.md)を追加。Game ViewのKキーから同CameraのBookmark、cold clock列のCapture A／B、条件照合と比較画面へ進める。UI／CLIを共通ProcessRequestへ通し、owner revision・容量・busy・finite clockを同じ契約で検査する。Pause／PlayとCamera切替はconsumerの入力状態へ同期し、操作中の入力と返信IDを対応付ける。cold開始と実Draw完了のclock・sequence・History layout／generation／framesをIR／GPU資源の外側のreceiptへコピーし、途中reset・未完了・scope違いを具体的に拒否する。[画面操作](../spec/live-comparison-ui-v1.md)／[世代契約](../spec/live-session-generation-v1.md)。対象製品、確認結果と途中失敗は専用進捗へ記録する。次の制作支援は**Sessionの永続復元→実LLM制作課題の評価**。保存Camera・条件・画像receiptの復元範囲を明示した後、同じ課題で成功率・修正回数・操作数・完成時間を比較する。一般Simulation rollback、全DebugConsole profile、GPU構造差分、海の参考画質・GPU高速化・60FPSは別の残務として維持する。以下の過去の「次」は各時点の履歴として読む。

2026-10-12：[resource付き部品とLive診断](ocean-resource-components-inspection-progress.md)を追加。owned Textureを明示入力にする泡2factoryをTidalへ接続し、freshな部品port・node・実producer・呼出し元のC#行をIR外で保持する。ComposerのCook前snapshotを受理済み／失敗候補に分け、Live Game ViewのIキーと`eng/render-components.ps1`へ公開した。新CPU24・33・19、Catalog6、代表GPU26、1080p／共有606Presentで拒否・復旧・native text一致・回収を確認。[API](../spec/ocean-resource-shader-components-v1.md)／[診断](../spec/shader-component-inspection-v1.md)。次は比較Session UI→clock／generation snapshot・永続復元→実LLM制作課題の評価を優先する。大きなresource部品、全DebugConsole profileと海の画質・性能は引き続き別の残務である。

2026-10-12：[個別の波・泡・光学部品への初回展開](ocean-shader-component-library-progress.md)を追加。公開OceanShaderComponentsの4 factoryで、浅水包絡・泡coverageとDerivative・可視残余Normal・集光仮想面を作者が交換・再利用できる。Tidalへ実接続し、新CPU46とGPU17の拒否／旧版保持／復旧を確認。[API・入力の制約と最小例](../spec/ocean-shader-components-v1.md)。次はresource付きの大きな部品、Consoleの部品診断・比較UI、clock世代と実LLM制作評価。海の参考画質と性能のロードマップは別に維持する。

2026-10-12：[③共通海面データ→②型付きShader部品](ocean-surface-components-progress.md)を追加した。公開`OceanSurfaceData`は連続作者波面・生成Triangle・raster、接触flow・材質座標・光学Normalを区別して既存consumerへ接続する。`ShaderComponent<TInput,TOutput>`は標準C# recordの明示port／resource／Stageを検査し、返却式再利用と構造費用Inspectを提供する。実例はTidal集光の残余計算。GPU時間／clock一致／参考画質の証明とは分け、次は個別の波・泡・光学部品、世代snapshot、Console診断と実制作評価へ進む。[海面契約](../spec/ocean-surface-data-v1.md)／[部品の最小C#例](../spec/shader-components-v1.md)。

2026-10-12の制作環境追加：[差分反映と比較Session](live-authoring-session-progress.md)／[契約・操作](../spec/live-authoring-session-v1.md)。受理済みRendererへの互換数値・Scene反映、Session内Shader製品の再利用、同Camera／時間列のcold CaptureとA/B比較を追加した。公開C#で組み立てる契約を保ち、構造変更は完全候補へ送る。次の制作支援はGPU構造差分の準備、Console比較UIと永続復元、実制作課題の評価。以下の表現機能・品質の実装現在地をこの追加で完成扱いにしない。

2026-10-10の海制作10.91：[局所波面フィルターと格子移動の連続補間](ocean-lod-filter-progress.md)／[公開C#契約](../spec/ocean-lod-local-filter-v1.md)。CameraLodの近景3・中景1・遠景0の解析波を、現在の実格子cornerを中心とするC2 windowで接続した。高さと積微分、Normal・集光のsigned残余を共有し、公開SmoothCellで格子配置をC1連続にした。単一97×97矩形・FFT4〜24mを維持し、clipmap topologyのmorphは別工程。233凍結入力のhelper1本を変更し17製品を再利用、Build43.45秒・警告0・error0。CPU19／小GPU18、最終stage-v3・Product-v2の1080p producer／共有360Present・Camera359変更・通常画像転送0・正常回収を確認。24作者Pass／4History世代1・Native32／nodes4096／resources8を維持した。GPU stage中央値18.998432ms／Draw22.4378msはCapture近傍を含み、安定60未達。次は局所FFT2〜4mと遠景Depth／Motionの接続を検討する。泡・Filmの時間品質、参考品質、owned8MiB、初回Cook待ち、SDK／Native／他Targetは残務。失敗原本・製品照合・6秒の実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.90：[Camera追従の三段密度LOD](ocean-lod-progress.md)／[公開C#契約](../spec/camera-heightfield-multiresolution-v1.md)。単一97×97矩形のセル幅を近.333×.292m／中.667×.583m／遠1.333×1.167mへ配分し、共有頂点・同world三角読取と前成功Motionを接続した。64×56m・HeightOnlyを保つ明示CameraLodで、独立ring stitchではない。FFT4m cutoffとVirtual細波を選び、泡clockによる誤高さ加算を修正した。233凍結Sourceのhelper1変更・232再利用、17製品再利用、Build24.37秒／警告0／error0。CPU15／小GPU17、旧null IR／生成Source一致、最終stage-v3／live-v4の1080p producer・共有720Present／Camera719変更・通常転送0・正常回収を確認。24Pass／4History世代1・Native32／nodes4096／resources8維持。GPU stage中央値18.795984ms／Draw22.41445msはCapture近傍を含み安定60未達。次は局所波面filter・近景heightとsigned残余の復活、snap morph、その後広域choppyと遠景Depth／Motion。参考品質／owned8MiB／SDK・Native・他Targetは残務。描画後のInspect metadataだけstage-v5へCPU修正し、描画Sourceと実runは固定。失敗原本と実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.89：[泡尾部・水膜とCamera追従格子](ocean-followthrough-progress.md)。公開Coast reliefで輸送済み泡を最大3.5cm持上げ、固定周期の曲がった細部・共通Film・既存Air内の8小型Sprayを制作した。B4は明示HeightOnly矩形、前成功world対応Motion・新strip無効化・world座標の集光まで接続。受理済み231Source＋2新helper、17製品再利用、最終24game入力／16C#。限定Relief30（CPU18含む）／Lattice CPU26・GPU12、同stage-v6の固定1080p共有1800／Camera格子480Present・通常画像転送0・回収を確認し、24Pass／4Historyと既存上限を維持した。固定GPU中央値19.08096ms／Draw22.96465ms、安定60未達。初回の直線network品質を未受理とし曲率・縮小を追加。次はB4の多段格子・stitch／morph・遠景Depth／Motion。泡の自然さ・Film三角筋・小型Spray時間品質／参考品質／owned8MiB／SDK・Native・他Targetは残る。原本・実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10、10.84：[泡mapの変形・分裂とfilter](foam-material-deformation-progress.md)／[公開APIと最小例](../spec/foam-material-deformation-v1.md)。標準C#からmean material atlasの4tap商微分・支持confidence・SVDを読み、age／伸長による穴とmaterial footprintを制作。新History／Passなし、Shader／Resourceの既存検査と保存へ展開。近等方f32で実Sceneに出た黒斑点を安定式と特異値整序で解消し、新Productのfocused45／実1080p共有120／通常転送0・回収で確認した。初回103や前工程104へ合算しない。一般LLM制作評価・全frame有限通知・cohort時間品質は未認証。次はB3の水照明・波頭透過光・泡照明、その後B4広域LOD。

2026-10-10の海制作10.83：[泡の状態と輸送](foam-material-transport-progress.md)／[最小C#と契約](../spec/foam-material-transport-v1.md)。公開BuildCoastMaterialとSampleMaterialCoverageからsource／flow／age／material planeを制作し、InspectのMaterial／幅256とGPUへ接続。1History／同Passの2tile layout、未対応Repeatの明示拒否、失敗旧状態保持・期待診断を確認した。専用Sample Backend分岐・上限拡大なし。一般strain・自然な分裂、Catalog全追加とLLM制作成功率は後続。

2026-10-09の海制作10.82：[共通時間微分とcontact/flow](ocean-surface-temporal-progress.md)／[公開APIと最小C#](../spec/ocean-surface-temporal-v1.md)。一般Surface temporal factory、同clock FFT/event、正Jのworld rateとCoastal/Film結果を公開式で共有した。所有・意味・未対応・候補失敗を具体的に診断し、Spectral/ProxyのSource inspectionと実GPUへ接続。新Sample専用Backend分岐・上限緩和はない。次は泡年齢・物質座標のpacking/輸送、Catalog自動探索とLLM制作評価は別の残務。

2026-10-09の海制作10.81：[近景Geometry・残余Normal](ocean-geometry-detail-progress.md)／[制作契約](../spec/ocean-geometry-detail-v1.md)。既存公開OceanSurfaceRecipe／AddWorldHeightと型付きShaderでpost-film A*G、signed P−A*G、元Pの消失powerを制作し、同画素Normal／FootprintをTemporalへも共有する。新Backend分岐・Pass／Buffer／History追加・上限緩和なし。現在格子の1.85m波のみ、raster補間誤差を実頂点から測り、Source inspectionと専用CPU moduleで発見できる。主波の正確な時間微分／contact・flow、泡年齢・物質座標、LLM制作成功率は残る。

2026-10-09の海制作10.79〜10.80：[共通海面・実頂点の集光参照](ocean-surface-consistency-progress.md)／[中間波長・細波の帯域制作](ocean-wave-bands-progress.md)。公開recipe／modifierと三角Position・補間Normal samplerを一般契約へ追加し、続く帯域／power／filterはゲーム側C#だけで8modeへ組み立てた。制作入口・Inspect・旧候補比較とCPU／実GPUへ接続し、新しいSample専用Backend／Pass列を増やさない。近景heightと残余Normal、主波の正確な時間微分・contact／flow resultを次へ残す。限定passedとLLM制作課題の成功率、一般画質／安定60は区別する。

2026-10-09の追加（10.78、限定実装・代表表示確認済み）：[近景集光と反射方向Temporal](ocean-near-field-progress.md)。公開[FoldRange](../spec/compute-fold-range-v1.md)から最大2048回の非展開Compute bodyを制作し、[2tile grid atlas](../spec/grid-tiled-splat-v1.md)へCoarse12.5cm／Near6.25cmを同2Pass・2Bufferで配置する。world残差1mと既存上限を保ち、nominal Sun offset＋17近景cellのfadeで近景へ置換する。[前View rayとReflectionConfidence](../spec/temporal-reflection-appearance-v1.md)を既存4Historyへ接続し、現在roughnessによる明示appearance政策を公開する。新IR29／30は使用時のみ、旧生成・検査・候補失敗旧ownerと旧Motion5引数署名を保つ。固定・移動1080p共有表示、raw fieldの全source CPU一致、通常転送0・回収、最終8frameとGPU製品32hash一致を確認。GPU20.180→21.312ms／追加512KiBの品質選択として提供し、既定はSharp／FineWaveを維持。完全ownedは11.4629MiBで8MiB保存を拒否し残務。一般品質・安定60・LLM制作成功とはしない。次は可視波面との一致、連続面の集光積分、一般first-hit／動的fallback、保存容量と費用削減。以下のVFXと各描画工程は当該時点の履歴として維持する。

2026-10-09の追加（10.76）：[細波・全輝点PSF・比較と軽量化](ocean-time-glare-progress.md)。公開`LensPsfKernel`／`LensPsfAuthoring.Build/Convolve/Evaluate`から、有限polygon pupilのRGB kernelと全HDR輝点の応答を1 Color Passで制作する。公開水光学／Gridの共有値opt-in、同Atlasの近似height候補も同じ型付きShader／When／Resourceから組み立て、通常のsample専用Backendを増やさない。Catalog v77へ入口・契約・限界を公開し、全7Target32,544bytes／旧default経路・保存／容量上限を維持する。限定400確認・実GPU性能・同条件の静止／移動Captureを制作診断へ接続する。共有opt-inの速度効果は未確認で旧既定を保ち、Baked高さの精度差は明示選択に限定する。公開APIの存在やGPU passedをLLM制作成功率・一般画質・安定60の改善とはしない。

2026-10-09の追加（10.74）：[命中後traceの削減と結果](reflection-hit-skip-progress.md) / [公開trace契約](../spec/reflection-hit-skip-v1.md) / [数値成分取得](../spec/numeric-shader-components-v1.md)。汎用`Components<T>`／`Component`でWhenが返したFloat4／Noneを型付きで再利用し、公開C#からmarch・精密化の実行条件を構成する。使用時だけIR27／能力宣言とし、Scope・型・意味・所有・保存・旧候補保持へ接続した。先行bracketの精密化、同View donor、旧生成経路と既存上限を維持。CPU91／小GPU90／旧構成84確認、同1080p比較の反射約3.64%減・全GPU約1.29%減・固定RGBA一致を確認した。効果は限定的で、全GPU p95／host外れ値・安定60やLLM制作評価の改善とはしない。移動Camera119変更／4History保持とHigh短期共有表示・通常転送0・全回収を確認。次は残る反射先取得・再構築、照明／raster・大気／雲の費用を公開制作で制御できる範囲から検討する。

2026-10-09の追加（10.73）：[公開投影Depthと反射費用](projected-ray-depth-progress.md) / [契約](../spec/render-projected-view-depth-v1.md)。既知World位置をProjectWithDepthで一度投影し、UV／device depth／linear ViewDepth／Validを取得する。使用時だけIR25・能力宣言、同View44-float ABI・公開CPU診断・source map・保存／拒否へ接続する。水面traceの明示opt-inでray逆復元22回を省き、同1080p構成の全GPU約6.94%減・固定RGBA一致を確認。旧API10構成のcanonical／Shader／Manifestを維持する。LLM制作評価・一般交差品質・安定60と完全owned保存容量は別で、次は反射先取得と命中後の不要計算を一般の公開条件付き実行から削減する。

2026-10-09の追加（10.72）：[公開条件付き評価とGPU高速化](gpu-conditional-performance-progress.md) / [When契約](../spec/shader-conditional-regions-v1.md) / [有限定数proof](../spec/compute-constant-proofs-v1.md)。標準C#のfactoryから型付きCompute範囲を宣言し、IR24・能力検査・保存・GPU branch・CPU参照・Catalogへ接続した。内部値漏出・不正保存・未対応Stageを拒否し、Input／Uniform／Bindingを常時検査する。同じ公開APIをTidalに適用してGPU約12%減を短期計測。LLM制作評価・安定60・一般品質は別で、旧Select／旧IRと既存上限を維持する。

2026-10-09のVFX追加は、描画10.70と既存統合を保ったrepository rootへのV2差分移植と限定V3初回のSource実装。[公開C#・billboard／煙契約](../spec/vfx-billboard-smoke-v1.md) / [rootの進捗・検証台帳](vfx-billboard-smoke-progress.md)を参照する。元VFX `7f33b71`の有限Emitter／NumericHistoryInputを再利用し、公開custom Geometry hook、runtime ViewのCamera basis、GPU stable rank／inverse permutation、Premultiplied Surface、同View opaque Depth snapshotから煙を構成する。Windows CoreCLR／HDR Forward／GPU1、既定64／最大128slot、3 NumericHistory／6 Compute、単一identity WorldのPremultiplied Instance、device-depth差のsoft fade、16frame atlasのnearest選択が初回範囲である。

rootの限定V3 38確認と1080p共有720frame・通常画像転送0・owner回収を確認し、短期性能・容量は専用台帳へ記録した。[元checkoutのV2実測](vfx-gpu-emitters-progress.md)をroot結果へ合算しない。既存24Pass／4History・32byte頂点・保存／容量上限とPresentation／Simulation境界を維持する。V3全体のMotion／reactive／Temporal、Camera cut品質、frame補間、大量粒子・indirect、複数Emitter全体のsort、GPU2、NativeAOT／SDK／他Target、安定60とLLM制作評価は未完成。以下の他領域の現在地・実測と元の長期計画は維持する。

2026-10-09の追加（10.69）：[沿岸Airの低解像度・LUT再利用](coastal-air-performance-progress.md) / [公開C#契約](../spec/coastal-air-performance-v1.md)。既存公開Shader／ComputePair／Pass／Resourceで、RGB大気→mistの順序、同Viewの最前面Depth、明示Half／Quarter／Directを構成する。CLI／Source Inspectから品質とLUTを発見でき、Sky／Cloud合成とimmutable metadata共有で既存24Pass／4History・Graph上限へ収めた。CoreCLRの同Product180frame／Camera179変更でAir GPU中央値3.431→1.619ms、全GPU18.358→14.546ms、native peak約31.63MiB減、通常転送0・正常回収。LLM制作評価・一般の薄形状／時間品質・安定60は未完了。次は公開bounded loop／early exitと雲のjitter／reprojection・明示History予算。以下は各時点の履歴。

ゲーム制作全体の追加優先順は[LLMゲーム生成ロードマップ](llm-game-generation-roadmap.md)を参照する。2026-10-08の議論により、生成物を受け入れる共通SDK／公開API、実装と一致する探索・診断、生成→Build→試遊→観測→修正、汎用入力・UI・音、必要素材の取り込みを先行候補にする。本書の公開描画・四層・自由なPass／Resource構成を再利用し、Animation／Navigation／VFX等は作品に応じて追加する。制作pilotの評価と各描画機能の実GPU・品質・性能確認は区別する。これは追加計画であり、以下の実装現在地・元の長期計画を変更しない。

2026-10-09の追加（10.68、公開API・代表経路確認）: [体積雲の厚み・積分品質と環境光](cloud-volume-appearance-progress.md) / [公開C#契約](../spec/cloud-volume-appearance-v1.md)。公開view8／16／32・ambient、同密度の可視／反射／照明LUT、保存IR23を接続。CoreCLR30確認、owned cold／異常値拒否・旧版保持、Balancedの移動共有表示・通常転送0・回収を確認。旧8／16のambientなし契約と既存上限を保持。CLI／Source inspectionでBalanced16／8とHigh32／16を選択・発見する。通常構成の全GPU中央値18.424ms、Highの別同Product比較は37.577ms。帯／soft edgeは残り、次は一般bounded Compute loop／early exitとjitter／reprojection・明示History予算。LLM制作評価・一般品質・安定60は未完了。以下は各工程時点の履歴。

2026-10-08の追加（10.67）: [影の比較結果補間・進捗](shadow-interpolation-progress.md) / [公開C#・Filterと保存契約](../spec/shadow-interpolation-v1.md)。`RenderShadowFilter`／`WithFilter`を制作入口にし、Single／Cascade、Material／G-buffer／Color／Computeの同じ公開Shader・所有・Capability検査へ接続した。texel中心のbilinear比較結果を使い、radius0は最大4、radius1は重複をまとめて最大16texel。Nearestの旧JSON1／2・IR・生成Source hashを維持し、補間使用時だけJSON3／4・IR22へ進める。Filter変更は候補Cookが必要で、通常の投影・Cascade値更新／Refitでは保持する。

Runupの実画面でShadow段差の改善、Beach180frame・Camera179変更・1920×1080 producer→1440×810共有Present、4History世代1・通常画像転送0・正常回収を確認。producer709／709・consumer23／23・NT9／9、native peak857,786,768bytesは10.66と同じ。重みの丸めは新helperの出力だけを0〜1へclampし、厳密なconsumer検査を維持する。Catalog v64／21契約・raw32,737bytesで従来容量内。独立oracle／性能の確定結果は専用進捗へ記録する。LLM制作評価、一般Cascade／Temporal品質・Slope bias／contact shadow、Native／SDK／他Target・安定60は後続。以下は各時点の履歴。

2026-10-08の追加（10.66）: [沿岸Sceneの空気輸送・進捗](coastal-air-progress.md) / [公開C#・同View契約](../spec/coastal-air-v1.md)。既存公開APIの1 HDR Color Passで、最前面の同View DepthへRGB大気と明示低層mistを合成し、同Sun／Shadow／近似Sky ambientを使う。24Pass／4Historyと既存上限を維持。同じ実Shadow mapがGraphで重複する問題をexact Scene／ID／hashの照合で訂正した。focused GPU41 passed、最終180frame／Camera179変更・1920×1080 producer→1440×810共有Present・通常画像転送0、producer709／709・consumer23／23・NT9／9の回収を確認。

追加Air Pass GPU中央値2.04288ms／p95 4.24929ms、同条件の短いA/Bで全GPU中央値13.266→17.038ms、native peakは33,177,984bytes（約31.64MiB）増。次は低解像度／LUT等による費用削減と時間品質。一般joint transport／反射光路／広域品質／全Console／安定60、新しい基盤機能全体やLLM制作評価の完成とは区別する。以下は各時点の履歴。

2026-10-08の追加（10.65）: [Shadow投影精度改善](shadow-aliasing-progress.md)。公開WithProjection／HasSameLayout／WithShadows／SetMaterialで、実形状と共通Geometry Boundsに基づくゲーム側の一度きりfitを制作。Source inspectionのcoverage／world texel／clip範囲と、公開G-buffer／ShadowVisibilityの可視率表示を追加し、反射と影の問題を切り分ける。既存Productで実移動表示を確認。一般Scene自動fit・連続PCF／斜面bias・LLM制作評価は未完成。

2026-10-08の追加（10.64）: [可視太陽円盤・海Scene](visible-sun-progress.md) / [公開C#契約](../spec/visible-sun-v1.md)。Sunの表示角直径・limb・pixel filter・任意Flareを公開設定へ置き、既存Sky Passへ生成する。Source inspectionでSun高度・表示角直径・投影UV・画面内判定を取得でき、画面外と遮蔽を推測せず切り分ける。API93／代表GPU14・実1080p描画の移動表示／回収を確認した。LLM制作評価・全Sky品質・安定60の完成とは区別する。以下は各工程時点の履歴。

2026-10-08、10.63：[水際・泡の時間品質とQ4光学](water-time-and-optics-progress.md) / [公開C#・同View／Shadow契約](../spec/water-time-and-optics-v1.md)。Film Geometry／coverage、明示appearance confidence、receiver／donor SSR、同NormalのSnell fallback、波Hessianと受光面のbounded causticsを公開Shaderから組み立てる。一般Deferred Material Shadowの実行／共有を補い、既存32 Native内へCloud compact opt-inとcausticsの宣言を整理。実Scene23Pass／4History・移動20秒・1080p共有表示・通常転送0・回収を確認。API／Catalog／実GPUの接続は成立したが、LLM制作成功率と参照品質の完成とは分ける。GPU中央値13.1788ms／通常短期51.8016FPSで安定60未達。次は反射の評価予算と水際・細泡の一般動画品質、その後Q5。以下は各時点の履歴。

2026-10-08、10.62：[Q3のworld泡・現在flow・細部](foam-detail-q3-progress.md) / [公開C#契約](../spec/foam-detail-v1.md)。同Passの二出力とowned Data／Mipからflow stretch・二位相移流・erosion／bubbleを構成する。明示clear背景合成でSampleの別Passを減らし、既存Graph／History／保存上限を維持。CPU48／GPU27確認、20秒の1080p共有表示・移動・4History・通常転送0・回収を確認。制作API／Catalogは接続したが、LLM制作の手数・成功率を未測定のまま改善済みとしない。次の品質・性能残務は専用進捗へ。以下は各時点の履歴。

2026-10-08の現在地は10.61。[光学色境界とQ2の初回接続](coastal-runup-progress.md) / [公開契約](../spec/coastal-runup-v1.md)。signed三角地形と共通水位／厚さ／接触／flowをGeometry・Coastへ接続し、光学診断と明示fallbackを公開。Native契約の安全な再利用もゲームへ公開した。CPU91・代表GPU15・20秒の移動共有表示と回収を確認。次は水際の格子・薄膜の品質→Q3の細泡、Q4ではdonor欠落から検索できる明示屈折seed／Scene反射・caustics。参照品質、保存的solver、安定60、大容量owned／Consoleは完成扱いしない。以下は工程時点の履歴。

2026-10-08の現在地は10.60。[海の参照品質の最初の制作基盤](ocean-reference-quality-foundation-progress.md) / [標準C#の公開契約](../spec/ocean-reference-quality-foundation-v1.md)。CPU係数RMS制作／診断、Fragment footprint、有限scalarのSource-only Live inspectionを追加し、実Sceneの波・素材・雲と3視点へ接続した。CPU31確認・1080p共有表示・20秒の移動と4History保持を確認。Q0全光学診断／Q1の参照品質は未認証。次は色境界の診断・修正、その後Q2。

2026-10-08の海の品質再調査: [参照映像に向けた追加ロードマップ](ocean-reference-quality-roadmap.md)。実装は10.59のまま、機能完成と画質完成を分ける。Q0の波高・成分診断→Q1の主波／細波配分と素材・照明→Q2の沿岸水位／遡上・引き波→Q3の砕波・細泡→Q4のScene反射／caustics→Q5の連続水中視点→Q6の景観仕上げ→Q7の全体統合を追加。Temporal／性能・容量・owned保存は必要になった工程から接続する。既存FFT／2帯域／Normal mapping／SSR／Probeを未実装として再開せず、field velocity、receiver／donor guide、appearance History、反復state等の不足だけ一般の公開C#契約へ追加する。代表動画の品質が未達なら数値passedで完成扱いしない。

2026-10-08の現在地は10.59。[一般Material field・沿岸Historyと性能](material-fields-and-coast-progress.md) / [公開C#・所有・時間契約](../spec/material-fields-and-coast-v1.md)。標準C#の同owner Compute→Material Surfaceを宣言／実行／Cook／所有保存／候補交換／Inspect／Catalogへ接続した。Windows fused Deferredの限定初回で、湿りを泡と同じHistoryへ保持し砂の色・粗さを両Layerへ反映する。focused19／CPU Catalog92、1080pのProfile180／true NoProfile600・通常転送0・回収を確認。GPU中央値10.404ms／p95 12.111ms、host短期66.764FPSだがp95 20.026msで安定60未達。一般の制作APIを先に整備し、専用Postによる色だけの代替は使わない。次は十分な遡上／引き波と、実測に沿った雲・反射／画像帯域／Present待ちの改善。以下は各工程時点の履歴。

2026-10-08の現在地は10.58。[Tidal Coveの品質制作・結果と次の依存](tidal-cove-progress.md) / [公開水面の法線・泡／屈折confidence](../spec/water-surface-appearance-v1.md)。標準C#の組み立てAPIから品質順1・2の初回改善と4の照明接続を実装。FFT64／細波、同Source雲LUT・低解像度輸送、太陽Shadowを接続した。GPU stage中央値14.379ms／p95 18.541ms、4History／通常画像転送0／回収を確認。参照品質・安定60・高品質Sceneの大容量owned保存は未完。次は一般Compute field→Materialの公開bindingとCompute→Deferred依存、同world沿岸fieldの湿り保持／乾燥。現行Materialのnumeric field不足を、postの見かけだけで完了にしない。以下は各工程時点の履歴。

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](tidal-cove-progress.md) / [公開Live数値更新](../spec/render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の現在地は10.56。**泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[詳細結果・残務](foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](../spec/foam-motion-console-v1.md)。公開制作APIからworld泡・旧頂点・packed Surface・HDRの4 History、明示FrameTransientと完全owned Console Pipelineを組み立てた。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。長期60FPS、全海構成のConsole統合、Native全GPU／SDK／他Target、一般動画品質は未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の現在地は10.55。[海の描画・優先順の追加実装](ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](../spec/ocean-rendering-priority-v1.md)。1のchoppy FFT／Jacobian泡、2の2帯域・固定格子LOD、3の同Source Sky／Sun／反射ray Cloudは実GPU確認済み。4の限定前変形Motion／Temporal、5のworld海底深度・勾配付き波減衰／岸泡、6の平面水域RGB輸送、7の有限event ripple／短いwakeは実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。公開C#からsurface・Shader・Pass・Resource・Historyを構成し、既存容量／保存上限を維持する。全海構成のConsole統合／1080p動画・動く海／長期60、一般clipmap／実breaking／physical caustics／透明sprayは未認証。確定結果は専用進捗と末尾10.55へ記録し、以下の10.54以前は履歴として読む。

2026-10-08の現在地は10.54。[World泡の蓄積・大規模GPU FFT](water-foam-and-large-fft-progress.md) / [公開C#・Clock／保存契約](../spec/water-foam-and-large-fft-v1.md)。world平面fieldのHistory／flow／指数減衰→生成、公開Signal.wへの合成、scalar Clock宣言を含むPlan22、N8～256と描画gridの分離を標準C#制作へ接続した。最終Product v10／GPU v8は149確認（CPU85含む）、実Console v2は25確認passed、正常回収を確認。N256／grid64／foam64の実1080p共有Present、旧Playを保持する完全Reload、same-time idempotenceとcold Restartを確認し、FMV1の既存Mesh上限を維持する。次はchoppy／Jacobian・cascade／LOD・前変形Motion・一般品質。UE Water全体／長期60の完成とは区別し、末尾10.54と専用進捗を参照する。以下の10.53以前の現在地は履歴として読む。

2026-10-08の現在地は10.53。[水面の1080p容量削減・Console統合](water-1080p-console-progress.md) / [公開APIと所有・表示契約](../spec/water-1080p-console-v1.md)。専用論理約316.41→221.49MiB、専用実確保約229.92MiBを既存256MiB内へ収める。Halfは作者の明示選択とし、汎用Surface／Layer／Compute／Color・所有候補交換を維持する。Consoleは固定FFT設定とGame.Tick由来Time、完全owned光学値Reload、共有表示とRestartへ接続する。次は泡History／choppy FFT／cascade・LOD／前変形Motion・一般品質で、UE Water全体・長期60の完成とは区別する。詳細は末尾10.53を参照し、以下の10.52以前の現在地は履歴として読む。

2026-10-08の現在地は10.52。[屈折・水深の色・泡・GPU FFT](water-surface-and-fft-progress.md) / [公開C#・同View Layer・所有と保存契約](../spec/water-surface-and-fft-v1.md)。1つの一般選択Layer、名前付きDepth、空気側のscreen-space屈折・Beer–Lambert減衰・瞬間的な泡、N8／16のGPU radix-2 FFTを公開APIから組み立てる。代表確認と容量・費用の限界は末尾10.52を参照する。次は1080p向け背景の軽量化と容量削減、Console／Reload／共有表示、その後に泡History・choppy FFT・cascade／LOD。以下の10.51以前の「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地は10.51。[一般Compute→GeometryとGerstner海面](compute-geometry-and-ocean-progress.md) / [公開C#・GPU検査・所有と保存](../spec/compute-geometry-and-ocean-v1.md)。Retained頂点Bufferを公開`GeometryVertices`で同frameのForward／fused Deferred／Shadowへ接続し、少数Gerstner波・解析Normal・Time Uniformから反射する不透明海面を構成する。R27は限定着手で、Plan20は使用時だけ。範囲と残務は末尾10.51、確認結果と費用は専用進捗を参照し、以下の10.50以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.50。[Console大気統合・雲影・Cloud Temporal](development-atmosphere-and-cloud-progress.md) / [公開C#・所有と保存](../spec/development-atmosphere-and-cloud-v1.md)。完全Bundleのstaged Asset採用と共有Game View、選択Sunだけの地表雲影、低解像度3 Historyのstatic-world雲再投影を公開APIから構成した。IR21／Plan19は使用時だけで旧schema・容量を維持する。代表確認と残務は末尾10.50を参照し、以下の旧「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.49。[大気の背景GPU準備・雲照明LUT](atmosphere-residual-progress.md) / [公開C#・世代と所有契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)を追加した。5工程の初回範囲は実装済みで、今回はoffscreenでの背景GPU候補準備／idle採用と、公開packed XYZのRetained雲照明LUTを進めた。確認結果と残務は末尾10.49・専用進捗を参照し、以下の旧「最新」「次」は履歴として読む。

2026-10-07の最新工程（10.48）: [Camera移動と共通Frame Fence](render-60fps-priority-progress.md) / [公開C#・所有・計測契約](../spec/render-60fps-priority-v1.md)。Camera変更時の保守的CPU headroom／旧full fallback、Frame.Camera／BuildFrame selection Camera、Source Uniform分離とDeferred Source／Post／共有copyの1Submit／owner Fence、bounded first-person fixture、exact immutable Material検査再利用を追加。v8の同Product一人称600は旧Builder＋2Submit 60.1740→新Builder＋2Submit 60.0482→新Builder＋1Submit 62.3077FPS。v9のMaterial cache比較は63.3607→63.8748FPS、reply p95 19.8416→19.1548msだが最大29.5352→30.8118msは悪化し、安定60未達。Catalog v47／21／実32,756bytes・75確認、Material focused57確認passed。通常画像転送0・Camera599変更・true NoProfile・同seq Capture RGBA一致・Reload／旧候補保持／回収を確認。v7予備は履歴として下記10.48で区別する。

10.47の履歴: [CPU準備・輸送二出力・共有表示の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。Scene typed私有proof、Live最大2件FIFO、Builderのexact instance頂点loop receiptまで接続。最終v6はCatalog v46／21契約／実32,763bytes。同Product・両FIFOの各600動画Presentで旧Builder検査56.5921→reuse61.1537FPS、入力中央値1.8873→.6440ms。成功reply host readの平均16.3522msだが188／567間隔が16.67ms超で安定60FPSは未達。producer1080p／Swapchain1440×810 scaled、scanout未測。**当時NoProfileとしたv5／v6は空環境値の不具合で実際にProfilerが有効だった。旧数値は保持し、無効の比較として扱わない。** v5の直接入力／FIFO比較と追加GPU115／Catalog73確認は下記10.47へ。旧「最新」「次」は履歴として読む。

10.47の最初の4段階（v4時点の履歴）: [CPU準備・Compute二出力・画面データ・共有Submitの4段階](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。同Draw私有準備と全byte比較、公開ComputePair、GBufferImage／center再利用、Postと共有copyの同Submitを接続。pair選択時IR19／Plan18、Catalog v45／21契約／32,758bytes。動画600共有Presentの観測throughputは49.71FPSで60FPS未達。段階別の効果と悪化は下記10.47と進捗を参照する。追加前v4の結果であり、v5／v6とは別Product。

2026-10-07の最新工程（10.46）: [大気・雲の再利用LUTと低解像度評価](atmosphere-volume-performance-progress.md) / [公開C#・cache契約](../spec/atmosphere-volume-performance-v1.md)。一般Retained Computeの依存別再利用、Sky View LUT、RGB輸送のDepth-aware低解像度評価を公開Shader／Pass／Resourceから選ぶ。1080p同Productの各240共有Presentで大気＋雲GPU中央値16.50→4.75ms、producer wall33.49→21.61ms、通常画像転送0を確認。60FPS未達、薄形状の欠落、総native allocation約4.08MiB増を保持する。Catalog v44／21契約／32,322bytes、cache使用Planのみ17。次は残るhost／GPU主費用と動画・薄形状品質、dirty CPU表／背景GPU採用待ち、雲lighting LUT／雲影／Temporal。旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.45）: [大気LUT・複数散乱・動的世代・Volume Shadow・雲](atmosphere-transport-progress.md) / [公開C#契約](../spec/atmosphere-transport-v1.md)。提案した5工程の初回範囲を公開Shader／Pass／Resourceへ接続。Windows CoreCLR CPU189、Lookup29／Transport15／Runtime16／Cloud50（CPU28含む）確認、owned cold・失敗旧版保持・通常画像転送0・正常回収。Catalog v43／21契約／32,682bytes。1080p GPU描画と1440×810共有Presentを240回確認したが、warm producer中央値33.2229msで60FPS未達。次は再利用LUT／低解像度評価などのGPU費用削減、動的GPU採用待ちと雲品質。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程: [物理大気の公開制作](atmosphere-sky-progress.md)／[空・太陽光・IBL・遠景合成契約](../spec/atmosphere-sky-v1.md)。現在地10.44。球状Rayleigh／Mie・任意ozoneの単一散乱Sourceを、同じSky Cube／直接太陽光／IBLとRGB遠景Color Passへ接続。Windows CoreCLR CPU92／実GPU12、156,394bytesのowned compiler-free cold exact・失敗旧版保持・正常回収、実1080p240frame／通常画像転送0を確認。Sample15Pass、数値一枚31.64MiBの論理削減。一般Cube IR18／Cube Plan16と旧Cubeなしschemaを維持。雲・複数散乱・動的再Cook・Native全GPU／他Target・長期60は後続。以下の10.43以前の最新／次は履歴として読む。

2026-10-07の最新工程: [GI更新の背景CPU準備・同期負荷削減](gi-update-hitch-progress.md)／[公開契約](../spec/gi-update-background-preparation-v1.md)。現在地10.43。私有完成pair／Snapshotの背景準備、generic opt-in provider／Renderer factory、owned GPU全float検査を接続し、標準C#の宣言と最新性・失敗旧版保持を維持。対照／改善各34確認passed、開始IPC319／171→17／40ms、採用195／205→122／98ms。採用sample222／161msが残るため、次はfull Snapshotと再検査、reply／audit保存、consumer／Present境界。長期60・一般GI品質・Native全GPU／他Targetは後続。以下の10.42以前の最新／次は履歴として読む。

2026-10-07の最新工程: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-progress.md)／[公開C#・所有と切替契約](../spec/resident-probe-capture-v1.md)。最新現在地は10.42。同依存の完全Capture世代とconsumer Device／Swapchainを再利用し、exact新旧ack・lane世代終了解放・保持liveと固有回収を維持する。CoreCLR対照33／再利用34、API54確認passed。Capture3Renderer→1、Cube全bits一致、採用sample間隔約44〜45%減を確認したが、gate更新全体は約2.14→3.23秒へ悪化した。次はproducer候補Device／最終Captureと採用前の残る停止を分解する。一般GI品質・長期60は後続。以下の常駐化を次とする記述は各工程時点の履歴として読む。

2026-10-07の最新工程: [受理済みSceneからの自動GI・Console共有表示](development-automatic-gi-progress.md)／[公開C#・操作契約](../spec/development-automatic-gi-v1.md)。最新現在地は10.41。作者が選ぶCapture依存・Program roleからSourceを作り、公開schedulerとgeneric staged providerで完全世代を1080pへ自動反映する。以降の「Console自動GI未接続」等は各時点の履歴として読む。

2026-10-07の最新工程: [Scene変化からの動的GI](dynamic-gi-runtime-progress.md)／[公開C#・遅延契約](../spec/dynamic-gi-runtime-v1.md)。私有Sourceの検査、active1＋最新dirty1、既定strict／明示最大age、完全世代の背景採用を標準C#から構成する。最新現在地は10.40。単一Probe・単一bounceのruntime更新であり、Console自動scheduler／常駐Capture／多bounce／長期60は後続。

2026-10-06の最新工程: [Probe背景更新の遅延分解とConsole共有表示](development-probe-background-progress.md)／[公開API](../spec/development-probe-background-v1.md)。Cache／pacing、最大2候補の背景準備、小さいmetadata poll、Play継続とshared consumer終了ack付き旧owner回収を接続した。最新現在地は10.39。背景Renderer初期化に重なるQueueSubmitの20〜30ms級停止は残り、常駐context／Device再利用を次の性能候補とする。

2026-10-06の前工程: [予算付きProbe更新・完全世代交換・動的GIの初回](dynamic-probe-update-progress.md)／[公開C#契約・CLI](../spec/dynamic-probe-update-v1.md)。Capture面・Diffuse／GGX texel・Depth visibilityを作者のDraw間で進め、明示Queue予算と現在Source／Revisionを検査する。完全な世代だけを最新受理済み照明値へrebaseして候補交換する。最新現在地は10.37。次は同期Setup／1面Capture／候補交換のspikeとSource遅延政策、その後にConsole scheduler・一般Scene品質。2 Probe完全保存容量の延期を維持する。以前の動的更新を未着手／次工程とする記述は各時点の履歴として読む。

2026-10-06の「次は1の制作API整備を優先」で[一般材質の照明成分・SSR／Probe交換](surface-lighting-authoring-progress.md)を追加。[公開C#契約](../spec/surface-lighting-authoring-v1.md)の型付きEmission／直接光全体／間接Diffuse／間接Specular、作者が選ぶ同G-buffer出力から、Specularだけを交換する。Windows CoreCLR20主要確認、2Cameraの全RGB参照、owned cold、未使用非finite候補の旧版保持、通常画像転送0と正常回収を確認。最新現在地は10.33。追加出力のShadowと関連値一括Reloadは後続で、独立Bindingの変更は全候補を再Applyする。次はroughness GGX filter、その後に予算付きProbe／動的GI。2 Probe完全保存容量の延期を維持する。以下の一般材質分離を未実装とする記述は各時点の履歴として読む。

2026-10-06の「次は色差の切り分け、その後にProbe配置・遮蔽対策」で[部品分解・反射先配置と遮蔽](probe-colour-and-reflection-placement-progress.md)を追加した。[公開契約](../spec/probe-colour-and-reflection-placement-v1.md)のGPUなし重要hit診断とtyped Box出口から、作者がdonor配置／SPV／coverageを標準C#で組み立てる。GPU Cube×BRDF×重みは全154点で通常色と一致し、主差をsamplingへ局在した。旧HDR2条件failedは維持する。新配置・遮蔽10条件は両Runtimeで基準内だが、Box gateは隠れ重み約92%減と正常寄与の拒否増を併記し、明示選択に保つ。最新現在地は10.28。次は非AABB補正と明示fallbackをhit／miss参照で比較する。以下の色分解・配置対策を次とする記述は各時点の履歴として読む。

2026-10-06の「次は反射方向・Box parallaxの品質評価」で[方向API・実形状対照](static-probe-reflection-quality-progress.md)を追加した。[公開契約](../spec/static-probe-reflection-quality-v1.md)の`MaterialSpecularProbe.SampleDirection`をForward／Deferredと探索へ接続し、2Scene・2Camera・3roughness・3receiverの36viewを測定した。AABB平均24.313°→0°、workshop48.701°→5.282°だが、最大140.631°、31miss／27 hidden hitが残る。方向契約13条件は確認済み、低roughnessのHDR2条件は未解決で両Runtimeのfailedを保持した。最新現在地は10.27。次はHDR sampling／BRDF／補間の切り分け、重要反射先のdonor／coverage比較と非AABB補正を必要な範囲で選ぶ。以下の反射品質未着手は各時点の履歴として読む。

2026-10-06の「実SceneでSSR＋Probeの合成とfallback比較」で[公開反射合成と実Scene比較](screen-probe-hybrid-progress.md)を追加。[C#契約](../spec/screen-probe-hybrid-v1.md)の材質応答と反射項交換を作者のDeferred／Compute／Colorへ接続し、単一Probe・4方式・2Cameraを比較した。Windows CoreCLRの13主要確認、通常readback0・owned cold・旧候補保持・正常回収を確認。疎ROIではhybridの色誤差が下がったが、SSRの縞・hidden ROI0・offscreen1点の制約を残す。最新現在地は10.30。次はhit精度・filter／Temporalと重要反射先の代表品質。2 Probe完全保存容量はユーザー判断で後回し。以前のSSR＋Probe実Scene合成を次とする記述は履歴として読む。

2026-10-06の「次は非AABB形状の補正とfallbackの比較よろしく」で[Depth補正・fallback比較](probe-depth-parallax-progress.md)を追加した。[公開C#契約](../spec/probe-depth-parallax-v1.md)のTraceReflection／TraceRayとdonor方向callbackから、Box・未補正ray・outside色を作者が選べる。Workshopの2Camera合算平均角度はnorth 5.325°→3.526°、east 3.598°→4.917°で、改善と悪化を併記してdonor別opt-inに保つ。Depth shellの誤hit7／17と見落とし6／15、遮蔽改善なしを記録。両Runtime各105検査、単一donor owned cold、通常readback0・正常回収を確認した。2donor DPVは受理するがTPB2は既存512KiBを超え明示拒否。最新現在地は10.29。次は反射先を含むfull SceneでSSR／Probeの明示合成とconfidence／fallbackを比較する。以下の非AABB補正を次とする記述は履歴として読む。

2026-10-06の「次はConsoleでのProbe配置・Capture条件変更と診断表」で[公開C#再authoringのConsole統合](development-probe-authoring-progress.md)を追加した。[公開契約](../spec/development-probe-authoring-v1.md)から明示Capture Source→GPUなし配置・予算Inspect→共有SPB／SPV Bake→作者の完全照明宣言→照明限定Cook→owned TPB2候補へ接続する。初回は単一Deferred Targetの一donor。CoreCLR ConsoleでSample Core／Native Runner・SDK2 Core各26確認、失敗旧warm保持・完全保存・別PIDcold・exact Restart後の1080p再表示と通常画像転送0を確認した。現在地は10.26、次は反射方向／Box parallaxの実形状対照。Source照合は作者提供Sourceについての証明で、Runner Sceneの自動認証や一般GI完成ではない。以下の10.25以前の次工程記述は各時点の履歴として読む。

2026-10-08の海の品質再調査: [参照映像に向けた追加ロードマップ](ocean-reference-quality-roadmap.md)。実装は10.59のまま、機能完成と画質完成を分ける。Q0の波高・成分診断→Q1の主波／細波配分と素材・照明→Q2の沿岸水位／遡上・引き波→Q3の砕波・細泡→Q4のScene反射／caustics→Q5の連続水中視点→Q6の景観仕上げ→Q7の全体統合を追加。Temporal／性能・容量・owned保存は必要になった工程から接続する。既存FFT／2帯域／Normal mapping／SSR／Probeを未実装として再開せず、field velocity、receiver／donor guide、appearance History、反復state等の不足だけ一般の公開C#契約へ追加する。代表動画の品質が未達なら数値passedで完成扱いしない。

2026-10-08の現在地は10.59。[一般Material field・沿岸Historyと性能](material-fields-and-coast-progress.md) / [公開C#・所有・時間契約](../spec/material-fields-and-coast-v1.md)。標準C#の同owner Compute→Material Surfaceを宣言／実行／Cook／所有保存／候補交換／Inspect／Catalogへ接続した。Windows fused Deferredの限定初回で、湿りを泡と同じHistoryへ保持し砂の色・粗さを両Layerへ反映する。focused19／CPU Catalog92、1080pのProfile180／true NoProfile600・通常転送0・回収を確認。GPU中央値10.404ms／p95 12.111ms、host短期66.764FPSだがp95 20.026msで安定60未達。一般の制作APIを先に整備し、専用Postによる色だけの代替は使わない。次は十分な遡上／引き波と、実測に沿った雲・反射／画像帯域／Present待ちの改善。以下は各工程時点の履歴。

2026-10-08の現在地は10.58。[Tidal Coveの品質制作・結果と次の依存](tidal-cove-progress.md) / [公開水面の法線・泡／屈折confidence](../spec/water-surface-appearance-v1.md)。標準C#の組み立てAPIから品質順1・2の初回改善と4の照明接続を実装。FFT64／細波、同Source雲LUT・低解像度輸送、太陽Shadowを接続した。GPU stage中央値14.379ms／p95 18.541ms、4History／通常画像転送0／回収を確認。参照品質・安定60・高品質Sceneの大容量owned保存は未完。次は一般Compute field→Materialの公開bindingとCompute→Deferred依存、同world沿岸fieldの湿り保持／乾燥。現行Materialのnumeric field不足を、postの見かけだけで完了にしない。以下は各工程時点の履歴。

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](tidal-cove-progress.md) / [公開Live数値更新](../spec/render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の現在地は10.56。**泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[詳細結果・残務](foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](../spec/foam-motion-console-v1.md)。公開制作APIからworld泡・旧頂点・packed Surface・HDRの4 History、明示FrameTransientと完全owned Console Pipelineを組み立てた。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。長期60FPS、全海構成のConsole統合、Native全GPU／SDK／他Target、一般動画品質は未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の現在地は10.55。[海の描画・優先順の追加実装](ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](../spec/ocean-rendering-priority-v1.md)。1のchoppy FFT／Jacobian泡、2の2帯域・固定格子LOD、3の同Source Sky／Sun／反射ray Cloudは実GPU確認済み。4の限定前変形Motion／Temporal、5のworld海底深度・勾配付き波減衰／岸泡、6の平面水域RGB輸送、7の有限event ripple／短いwakeは実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。公開C#からsurface・Shader・Pass・Resource・Historyを構成し、既存容量／保存上限を維持する。全海構成のConsole統合／1080p動画・動く海／長期60、一般clipmap／実breaking／physical caustics／透明sprayは未認証。確定結果は専用進捗と末尾10.55へ記録し、以下の10.54以前は履歴として読む。

2026-10-08の現在地は10.54。[World泡の蓄積・大規模GPU FFT](water-foam-and-large-fft-progress.md) / [公開C#・Clock／保存契約](../spec/water-foam-and-large-fft-v1.md)。world平面fieldのHistory／flow／指数減衰→生成、公開Signal.wへの合成、scalar Clock宣言を含むPlan22、N8～256と描画gridの分離を標準C#制作へ接続した。最終Product v10／GPU v8は149確認（CPU85含む）、実Console v2は25確認passed、正常回収を確認。N256／grid64／foam64の実1080p共有Present、旧Playを保持する完全Reload、same-time idempotenceとcold Restartを確認し、FMV1の既存Mesh上限を維持する。次はchoppy／Jacobian・cascade／LOD・前変形Motion・一般品質。UE Water全体／長期60の完成とは区別し、末尾10.54と専用進捗を参照する。以下の10.53以前の現在地は履歴として読む。

2026-10-08の現在地は10.53。[水面の1080p容量削減・Console統合](water-1080p-console-progress.md) / [公開APIと所有・表示契約](../spec/water-1080p-console-v1.md)。専用論理約316.41→221.49MiB、専用実確保約229.92MiBを既存256MiB内へ収める。Halfは作者の明示選択とし、汎用Surface／Layer／Compute／Color・所有候補交換を維持する。Consoleは固定FFT設定とGame.Tick由来Time、完全owned光学値Reload、共有表示とRestartへ接続する。次は泡History／choppy FFT／cascade・LOD／前変形Motion・一般品質で、UE Water全体・長期60の完成とは区別する。詳細は末尾10.53を参照し、以下の10.52以前の現在地は履歴として読む。

2026-10-08の現在地は10.52。[屈折・水深の色・泡・GPU FFT](water-surface-and-fft-progress.md) / [公開C#・同View Layer・所有と保存契約](../spec/water-surface-and-fft-v1.md)。1つの一般選択Layer、名前付きDepth、空気側のscreen-space屈折・Beer–Lambert減衰・瞬間的な泡、N8／16のGPU radix-2 FFTを公開APIから組み立てる。代表確認と容量・費用の限界は末尾10.52を参照する。次は1080p向け背景の軽量化と容量削減、Console／Reload／共有表示、その後に泡History・choppy FFT・cascade／LOD。以下の10.51以前の「現在地」「次」は各時点の履歴として読む。

2026-10-07の現在地は10.51。[一般Compute→GeometryとGerstner海面](compute-geometry-and-ocean-progress.md) / [公開C#・GPU検査・所有と保存](../spec/compute-geometry-and-ocean-v1.md)。Retained頂点Bufferを公開`GeometryVertices`で同frameのForward／fused Deferred／Shadowへ接続し、少数Gerstner波・解析Normal・Time Uniformから反射する不透明海面を構成する。R27は限定着手で、Plan20は使用時だけ。範囲と残務は末尾10.51、確認結果と費用は専用進捗を参照し、以下の10.50以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.50。[Console大気統合・雲影・Cloud Temporal](development-atmosphere-and-cloud-progress.md) / [公開C#・所有と保存](../spec/development-atmosphere-and-cloud-v1.md)。完全Bundleのstaged Asset採用と共有Game View、選択Sunだけの地表雲影、低解像度3 Historyのstatic-world雲再投影を公開APIから構成した。IR21／Plan19は使用時だけで旧schema・容量を維持する。代表確認と残務は末尾10.50を参照し、以下の旧「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.49。[大気の背景GPU準備・雲照明LUT](atmosphere-residual-progress.md) / [公開C#・世代と所有契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)を追加した。5工程の初回範囲は実装済みで、今回はoffscreenでの背景GPU候補準備／idle採用と、公開packed XYZのRetained雲照明LUTを進めた。確認結果と残務は末尾10.49・専用進捗を参照し、以下の旧「最新」「次」は履歴として読む。

2026-10-07の最新工程（10.48）: [Camera移動と共通Frame Fence](render-60fps-priority-progress.md) / [公開C#・所有・計測契約](../spec/render-60fps-priority-v1.md)。Camera変更時の保守的CPU headroom／旧full fallback、Frame.Camera／BuildFrame selection Camera、Source Uniform分離とDeferred Source／Post／共有copyの1Submit／owner Fence、bounded first-person fixture、exact immutable Material検査再利用を追加。v8の同Product一人称600は旧Builder＋2Submit 60.1740→新Builder＋2Submit 60.0482→新Builder＋1Submit 62.3077FPS。v9のMaterial cache比較は63.3607→63.8748FPS、reply p95 19.8416→19.1548msだが最大29.5352→30.8118msは悪化し、安定60未達。Catalog v47／21／実32,756bytes・75確認、Material focused57確認passed。通常画像転送0・Camera599変更・true NoProfile・同seq Capture RGBA一致・Reload／旧候補保持／回収を確認。v7予備は履歴として下記10.48で区別する。

10.47の履歴: [CPU準備・輸送二出力・共有表示の結果](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。Scene typed私有proof、Live最大2件FIFO、Builderのexact instance頂点loop receiptまで接続。最終v6はCatalog v46／21契約／実32,763bytes。同Product・両FIFOの各600動画Presentで旧Builder検査56.5921→reuse61.1537FPS、入力中央値1.8873→.6440ms。成功reply host readの平均16.3522msだが188／567間隔が16.67ms超で安定60FPSは未達。producer1080p／Swapchain1440×810 scaled、scanout未測。**当時NoProfileとしたv5／v6は空環境値の不具合で実際にProfilerが有効だった。旧数値は保持し、無効の比較として扱わない。** v5の直接入力／FIFO比較と追加GPU115／Catalog73確認は下記10.47へ。旧「最新」「次」は履歴として読む。

10.47の最初の4段階（v4時点の履歴）: [CPU準備・Compute二出力・画面データ・共有Submitの4段階](render-60fps-priority-progress.md) / [公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)。同Draw私有準備と全byte比較、公開ComputePair、GBufferImage／center再利用、Postと共有copyの同Submitを接続。pair選択時IR19／Plan18、Catalog v45／21契約／32,758bytes。動画600共有Presentの観測throughputは49.71FPSで60FPS未達。段階別の効果と悪化は下記10.47と進捗を参照する。追加前v4の結果であり、v5／v6とは別Product。

2026-10-07の最新工程（10.46）: [大気・雲の再利用LUTと低解像度評価](atmosphere-volume-performance-progress.md) / [公開C#・cache契約](../spec/atmosphere-volume-performance-v1.md)。一般Retained Computeの依存別再利用、Sky View LUT、RGB輸送のDepth-aware低解像度評価を公開Shader／Pass／Resourceから選ぶ。1080p同Productの各240共有Presentで大気＋雲GPU中央値16.50→4.75ms、producer wall33.49→21.61ms、通常画像転送0を確認。60FPS未達、薄形状の欠落、総native allocation約4.08MiB増を保持する。Catalog v44／21契約／32,322bytes、cache使用Planのみ17。次は残るhost／GPU主費用と動画・薄形状品質、dirty CPU表／背景GPU採用待ち、雲lighting LUT／雲影／Temporal。旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程（10.45）: [大気LUT・複数散乱・動的世代・Volume Shadow・雲](atmosphere-transport-progress.md) / [公開C#契約](../spec/atmosphere-transport-v1.md)。提案した5工程の初回範囲を公開Shader／Pass／Resourceへ接続。Windows CoreCLR CPU189、Lookup29／Transport15／Runtime16／Cloud50（CPU28含む）確認、owned cold・失敗旧版保持・通常画像転送0・正常回収。Catalog v43／21契約／32,682bytes。1080p GPU描画と1440×810共有Presentを240回確認したが、warm producer中央値33.2229msで60FPS未達。次は再利用LUT／低解像度評価などのGPU費用削減、動的GPU採用待ちと雲品質。以下の旧「最新」「次」は各工程時点の履歴として読む。

2026-10-07の最新工程: [物理大気の公開制作](atmosphere-sky-progress.md)／[空・太陽光・IBL・遠景合成契約](../spec/atmosphere-sky-v1.md)。現在地10.44。球状Rayleigh／Mie・任意ozoneの単一散乱Sourceを、同じSky Cube／直接太陽光／IBLとRGB遠景Color Passへ接続。Windows CoreCLR CPU92／実GPU12、156,394bytesのowned compiler-free cold exact・失敗旧版保持・正常回収、実1080p240frame／通常画像転送0を確認。Sample15Pass、数値一枚31.64MiBの論理削減。一般Cube IR18／Cube Plan16と旧Cubeなしschemaを維持。雲・複数散乱・動的再Cook・Native全GPU／他Target・長期60は後続。以下の10.43以前の最新／次は履歴として読む。

2026-10-07の最新工程: [GI更新の背景CPU準備・同期負荷削減](gi-update-hitch-progress.md)／[公開契約](../spec/gi-update-background-preparation-v1.md)。現在地10.43。私有完成pair／Snapshotの背景準備、generic opt-in provider／Renderer factory、owned GPU全float検査を接続し、標準C#の宣言と最新性・失敗旧版保持を維持。対照／改善各34確認passed、開始IPC319／171→17／40ms、採用195／205→122／98ms。採用sample222／161msが残るため、次はfull Snapshotと再検査、reply／audit保存、consumer／Present境界。長期60・一般GI品質・Native全GPU／他Targetは後続。以下の10.42以前の最新／次は履歴として読む。

2026-10-07の最新工程: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-progress.md)／[公開C#・所有と切替契約](../spec/resident-probe-capture-v1.md)。最新現在地は10.42。同依存の完全Capture世代とconsumer Device／Swapchainを再利用し、exact新旧ack・lane世代終了解放・保持liveと固有回収を維持する。CoreCLR対照33／再利用34、API54確認passed。Capture3Renderer→1、Cube全bits一致、採用sample間隔約44〜45%減を確認したが、gate更新全体は約2.14→3.23秒へ悪化した。次はproducer候補Device／最終Captureと採用前の残る停止を分解する。一般GI品質・長期60は後続。以下の常駐化を次とする記述は各工程時点の履歴として読む。

2026-10-07の最新工程: [受理済みSceneからの自動GI・Console共有表示](development-automatic-gi-progress.md)／[公開C#・操作契約](../spec/development-automatic-gi-v1.md)。最新現在地は10.41。作者が選ぶCapture依存・Program roleからSourceを作り、公開schedulerとgeneric staged providerで完全世代を1080pへ自動反映する。以降の「Console自動GI未接続」等は各時点の履歴として読む。

2026-10-07の最新工程: [Scene変化からの動的GI](dynamic-gi-runtime-progress.md)／[公開C#・遅延契約](../spec/dynamic-gi-runtime-v1.md)。私有Sourceの検査、active1＋最新dirty1、既定strict／明示最大age、完全世代の背景採用を標準C#から構成する。最新現在地は10.40。単一Probe・単一bounceのruntime更新であり、Console自動scheduler／常駐Capture／多bounce／長期60は後続。

2026-10-06の最新工程: [Probe背景更新の遅延分解とConsole共有表示](development-probe-background-progress.md)／[公開API](../spec/development-probe-background-v1.md)。Cache／pacing、最大2候補の背景準備、小さいmetadata poll、Play継続とshared consumer終了ack付き旧owner回収を接続した。最新現在地は10.39。背景Renderer初期化に重なるQueueSubmitの20〜30ms級停止は残り、常駐context／Device再利用を次の性能候補とする。

2026-10-06の前工程: [予算付きProbe更新・完全世代交換・動的GIの初回](dynamic-probe-update-progress.md)／[公開C#契約・CLI](../spec/dynamic-probe-update-v1.md)。Capture面・Diffuse／GGX texel・Depth visibilityを作者のDraw間で進め、明示Queue予算と現在Source／Revisionを検査する。完全な世代だけを最新受理済み照明値へrebaseして候補交換する。最新現在地は10.37。次は同期Setup／1面Capture／候補交換のspikeとSource遅延政策、その後にConsole scheduler・一般Scene品質。2 Probe完全保存容量の延期を維持する。以前の動的更新を未着手／次工程とする記述は各時点の履歴として読む。

2026-10-06の「次は1の制作API整備を優先」で[一般材質の照明成分・SSR／Probe交換](surface-lighting-authoring-progress.md)を追加。[公開C#契約](../spec/surface-lighting-authoring-v1.md)の型付きEmission／直接光全体／間接Diffuse／間接Specular、作者が選ぶ同G-buffer出力から、Specularだけを交換する。Windows CoreCLR20主要確認、2Cameraの全RGB参照、owned cold、未使用非finite候補の旧版保持、通常画像転送0と正常回収を確認。最新現在地は10.33。追加出力のShadowと関連値一括Reloadは後続で、独立Bindingの変更は全候補を再Applyする。次はroughness GGX filter、その後に予算付きProbe／動的GI。2 Probe完全保存容量の延期を維持する。以下の一般材質分離を未実装とする記述は各時点の履歴として読む。

2026-10-06の「次は色差の切り分け、その後にProbe配置・遮蔽対策」で[部品分解・反射先配置と遮蔽](probe-colour-and-reflection-placement-progress.md)を追加した。[公開契約](../spec/probe-colour-and-reflection-placement-v1.md)のGPUなし重要hit診断とtyped Box出口から、作者がdonor配置／SPV／coverageを標準C#で組み立てる。GPU Cube×BRDF×重みは全154点で通常色と一致し、主差をsamplingへ局在した。旧HDR2条件failedは維持する。新配置・遮蔽10条件は両Runtimeで基準内だが、Box gateは隠れ重み約92%減と正常寄与の拒否増を併記し、明示選択に保つ。最新現在地は10.28。次は非AABB補正と明示fallbackをhit／miss参照で比較する。以下の色分解・配置対策を次とする記述は各時点の履歴として読む。

2026-10-06の「次は反射方向・Box parallaxの品質評価」で[方向API・実形状対照](static-probe-reflection-quality-progress.md)を追加した。[公開契約](../spec/static-probe-reflection-quality-v1.md)の`MaterialSpecularProbe.SampleDirection`をForward／Deferredと探索へ接続し、2Scene・2Camera・3roughness・3receiverの36viewを測定した。AABB平均24.313°→0°、workshop48.701°→5.282°だが、最大140.631°、31miss／27 hidden hitが残る。方向契約13条件は確認済み、低roughnessのHDR2条件は未解決で両Runtimeのfailedを保持した。最新現在地は10.27。次はHDR sampling／BRDF／補間の切り分け、重要反射先のdonor／coverage比較と非AABB補正を必要な範囲で選ぶ。以下の反射品質未着手は各時点の履歴として読む。

2026-10-06の「実SceneでSSR＋Probeの合成とfallback比較」で[公開反射合成と実Scene比較](screen-probe-hybrid-progress.md)を追加。[C#契約](../spec/screen-probe-hybrid-v1.md)の材質応答と反射項交換を作者のDeferred／Compute／Colorへ接続し、単一Probe・4方式・2Cameraを比較した。Windows CoreCLRの13主要確認、通常readback0・owned cold・旧候補保持・正常回収を確認。疎ROIではhybridの色誤差が下がったが、SSRの縞・hidden ROI0・offscreen1点の制約を残す。最新現在地は10.30。次はhit精度・filter／Temporalと重要反射先の代表品質。2 Probe完全保存容量はユーザー判断で後回し。以前のSSR＋Probe実Scene合成を次とする記述は履歴として読む。

2026-10-06の「次は非AABB形状の補正とfallbackの比較よろしく」で[Depth補正・fallback比較](probe-depth-parallax-progress.md)を追加した。[公開C#契約](../spec/probe-depth-parallax-v1.md)のTraceReflection／TraceRayとdonor方向callbackから、Box・未補正ray・outside色を作者が選べる。Workshopの2Camera合算平均角度はnorth 5.325°→3.526°、east 3.598°→4.917°で、改善と悪化を併記してdonor別opt-inに保つ。Depth shellの誤hit7／17と見落とし6／15、遮蔽改善なしを記録。両Runtime各105検査、単一donor owned cold、通常readback0・正常回収を確認した。2donor DPVは受理するがTPB2は既存512KiBを超え明示拒否。最新現在地は10.29。次は反射先を含むfull SceneでSSR／Probeの明示合成とconfidence／fallbackを比較する。以下の非AABB補正を次とする記述は履歴として読む。

2026-10-06の「次はConsoleでのProbe配置・Capture条件変更と診断表」で[公開C#再authoringのConsole統合](development-probe-authoring-progress.md)を追加した。[公開契約](../spec/development-probe-authoring-v1.md)から明示Capture Source→GPUなし配置・予算Inspect→共有SPB／SPV Bake→作者の完全照明宣言→照明限定Cook→owned TPB2候補へ接続する。初回は単一Deferred Targetの一donor。CoreCLR ConsoleでSample Core／Native Runner・SDK2 Core各26確認、失敗旧warm保持・完全保存・別PIDcold・exact Restart後の1080p再表示と通常画像転送0を確認した。現在地は10.26、次は反射方向／Box parallaxの実形状対照。Source照合は作者提供Sourceについての証明で、Runner Sceneの自動認証や一般GI完成ではない。以下の10.25以前の次工程記述は各時点の履歴として読む。

2026-10-05のHot Reload依頼で、[C#描画制作のwatcherと常駐Compiler](render-live-authoring-progress.md)を追加した。[公開Module契約](../spec/render-live-authoring-v1.md)からScene／Shader／Passを制作し、全Emitの私有ALC候補・GPU全float検査・共有slot交換へ接続する。編集中のRestore／MSBuild／host再起動を省き、C#結果を画面反映に先行して取得する。実SceneのCompile約66〜99ms、Cache有の変更後Present約0.54〜0.68秒。Windows CoreCLR Showcaseでの初回接続であり、Console／SDK watcher、任意ゲーム状態移行、非同期Cook／長期容量／他Targetは後続。以下のwatcher未接続は対象と時点を区別して読む。

2026-10-05のRenderer初期化改善で、[Shader製品に続くGPU Pipeline Cache](build-startup-performance-investigation.md)を公開Rendererの任意設定とShowcase既定起動へ追加した。初期化stageとShader hash別の実vkCreate時間を取得でき、GPU／driverごとに検査したopaque dataを再利用する。CoreCLRの同Source比較はRenderer8.390→0.305秒、最終通常起動は0.275秒／first Present2.794秒。GPU画素同値・破損復旧・資源回収を確認した。作者Shader／Passの構成は変更せず、Shader Cook Cacheとdriver cacheの責務を分ける。初回・新しいShader／driverのCompileは必要で、他TargetやLLM制作評価の完成とは区別する。

2026-10-05のCoreCLR起動短縮「実装よろしく」で、制作Jobの[永続Shader Cacheと起動工程改善](build-startup-performance-investigation.md)を追加した。[公開契約](../spec/shader-cook-cache-v1.md)のPost／Material／G-buffer／Lighting製品を別プロセスでも依存検査して再利用し、工具全bytes検証をJob内で共有する。Showcaseは通常制作hostへ分離し、CLIの変更なしRestore／Buildも省く。同Sceneのfirst Present40.242→12.584／13.115秒、19 disk hit・0 Cook／Slang、GPU画素同値を確認。公開制作の検査とShippingのowned製品を維持する。残るRenderer初期化8.6〜10.4秒の内訳は未分解で、次の起動短縮候補とする。描画能力の追加工程10.13やDF5の制作評価とは別の工程である。

2026-10-05の再依頼「Deferred全体のGPU時間計測とメモリ削減」で、最新3 Cascade構成の[全段階計測と再利用](deferred-performance-and-memory-progress.md)を追加した。最新の現在地は10.13。History初期化uploadと診断poolを削減し、各Runtime内の変更前後全値一致を確認した。Runtime間の完全一致と通常Frameの速度改善は未達として分けて記録する。

2026-10-05の継続指示で[Cascade → Volume Fog → Scene反射Probe／GI](graphics-cascade-fog-probe-progress.md)を追加した。公開C#と型付き資源から組み立て、便利APIを同じ所有保存・候補交換へ接続する。最新の追加工程は10.12。以前の10.11以前の現在地・未実装記述は各時点の履歴として読む。

2026-10-05の「Deferred全体のGPU時間計測とメモリ削減」で[全段階の時間・容量改善](deferred-performance-and-memory-progress.md)を追加した。Geometry／Lighting／GuideとPostのGPU区間を同じ実frameへ結び、未使用Forward資源・packed容量・readback初期確保を削減した。通常1080pのnative割当108.056MiB／10.713%減、作者Shader・Pass・全公開中間値／4 Historyを維持。この工程の現在地は10.11。以下の全Deferred未計測・容量改善待ちは各時点の履歴として読む。

2026-10-05の「Console／Reload統合 よろしく」で[DeferredのConsole／Reload統合](development-deferred-pipeline-progress.md)を追加した。owned DPV5／Plan10を既存Asset経路へ接続し、実G-buffer診断、保持Capture、現在値保存・cold復元、Asset Reload／Runner再起動、GPU共有表示／consumer Resizeを確認した。Sample CoreCLR／NativeAOT／SDK v2 CoreCLR各51検査、統合137検査、各14実Present・通常画像転送0、正常producer33／consumer12 Renderer回収。10.10が最新現在地。全Deferred性能・容量削減・長期60FPSと品質／DF5／LLM制作評価は次工程。以下のConsole未接続記述は各時点の履歴として読む。

2026-10-05の継続「よろしく」で[Deferred G-bufferと公開画面効果](deferred-guides-progress.md)を接続した。同producerのDepth／exact ID、任意packingのowned numeric Normal／Roughness、実頂点製品・前完了frameのrigid Motionを既存Hi-Z／AO／SSR／空間filter／4 Historyへ公開C#から接続する。Windows両Runtime各128検査と共有probe各40、実1080p Present各12回・通常画像転送0、owned CLI各2・別PID cold復元を確認した。10.9が最新現在地。Guide付きは4serial submission、全Deferred時間／長期60とConsole／SDK／Reloadは次工程。以下のguide未接続記述は各追加時点の履歴として読む。

2026-10-05の「出来るところまでよろしく」で[DF3／DF4初回の公開Deferred Pipeline](deferred-pipeline-progress.md)を追加。[契約とC#例](../spec/deferred-pipeline-v1.md)のJob／Graph自動Cook、方式選択、HDR→作者Color／既存Post／UI／1080p実Present、現在値のPlan10／owned DPV5と別PID再描画へ接続。Windows CoreCLR／NativeAOT各68検査、実Present各12回・通常画像転送0、CLI各2ケースと正常観測資源の回収を確認した。10.8はGuide接続前の現在地。3serial submissionのtimestamp／barrier記録はPostだけで、性能・安定60／DF5は未確認。次は同View／frameの明示guide→AO／SSR／Motion等とConsole／SDK。

2026-10-05の継続「次よろしく」で[DF1読者側／DF2独立HDR](deferred-lighting-progress.md)の初回範囲を追加した。[制作契約](../spec/deferred-lighting-v1.md)の型付き同pixel読者、Compute BRDF／Light／Cube／Shadow、作者式の出力・所有製品／CLIを実GPUへ接続した。次の実装はDF3 Post／Present＋DF4の制作Job・全構成保存。10.1の不足は追加計画時点の監査、10.6／10.7は追加実装の現在地として読む。

作成・更新: 2026-10-06（日本時間）。版: 27。状態: 設計・再優先計画と追加実装の現在地。初回作成は文書のみ。その後の明示依頼で[標準C#制作APIの限定実装](rendering-authoring-workflow-progress.md)、[S3の公開Normal / Roughness](render-surface-data-progress.md)、[S4初回のNormal map・複数Light・静的環境IBL](material-lighting-environment-progress.md)、[S5初回の公開AO / SSR](screen-space-effects-progress.md)、[S3 / S5の公開Motion・数値History・TAA](temporal-rendering-progress.md)、[公開Temporal AO / SSR](temporal-screen-space-effects-progress.md)、[公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-progress.md)、[16ステップ容量削減と1080p実測](screen-capacity-and-1080p-progress.md)を追加した。今回の実GPU最終結果は専用進捗で管理し、全段階の完成とは区別する。

入口: [計画書索引](README.md) / [長期描画設計](../spec/llm-rendering-development-architecture.md) / [UE能力ロードマップ](../spec/ue-rendering-capability-roadmap.md) / [現在の作業](current-week.md)。

2026-10-05の「DeferredをLLMが実装するのに足りないものを検討し、制作ロードマップに加えよ」で、[Deferred制作lane DF0〜DF5](#10-deferredを公開cから制作する追加lane)を追加した。公開Raster／MRT／Image、Surfaceと照明の分離、Forward色に依存しないHDR producer、画面側Light／Cube／Shadow Bindingが主な不足。現行コードの読み取りに基づく追加計画であり、Deferred実装・GPU確認の成果ではない。既存のCascade候補を取り消さず、必要な共通基盤をS3／S4／S5へ組み込む。

2026-10-04の最新追加は[公開Directional Shadow](directional-shadow-progress.md)。標準C#で名前付きproducerとMaterialを構築し、typed Visibility／対応LightのDirectへ接続、実Graph・所有保存・別PID復元を確認した。次は[独立Depth Resourceを使うCascade](../spec/shadow-resource-extension-plan.md)。最初の1 mapを設計上限にしない。AO／SSR・静的Probe GIに続く段階であり、長時間・一般品質／他Targetの受入とは区別する。

## 1. 判断と今回の調整

現行の型付きShader、公開Pass、所有Package、実GPU実行、検査・保存・診断・候補交換は、この方向に沿っている。これらを活かし、**標準C#で記述した描画の意図から、検査した候補の表示・変更・保存までをつなぐ制作工程**を次の中心課題にする。

Three.js / TSLからは、Sceneへ描画物を追加し、GeometryとMaterialを再利用し、値やTransformを変更し、Scene出力へ効果を接続する概念と操作順を採る。本エンジン固有の所有権・型・座標・色空間・Target契約を明示する。同名APIによる互換を装わず、全面的な記法移行を前提にしない。

優先順位を、次のように調整する。

1. 実装と探索情報のずれを解消し、比較する制作課題を小さく固定する。
2. C#宣言からCompile / Cook・Binding・所有Package・候補反映・保存までを自動化する。
3. 自然な変更APIと、原因へ辿れる探索・診断を整える。探索・診断は2の最小実装から並行する。
4. 公開画面データと一般Pass / Resourceを、制作課題に必要な単位で広げる。
5. 材質・Light・間接照明・反射・Volume・描画方式を、その公開契約の上へ足す。

Windowsを主経路として改善する。他Targetの契約を維持し、実機実行は別の依存で進める。高度な描画能力とUE相当の長期目標は保持する。原[104週計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)と[長期計画](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)は原本を変更せず、本書を追加計画として使う。段階番号は暦週・工数・一括着手指示を表さない。

## 2. 現状をコードと確認結果に照合した評価

2026-10-04の初回計画作成時に作業ツリーを読み取った評価。下表は実装前の判断を保存する。その後のS0/S1/S2変更は[API見直し結果](rendering-authoring-workflow-progress.md)と下記6節の現在地で確認する。「不足」は、その基礎がないという意味ではなく、通常の制作工程に必要な接続や公開範囲が残っていることを示す。

|層・対象|利用できる現在の基礎|不足・次の変更|
|---|---|---|
|Scene / Camera / Geometry / Material / Light|[RenderSceneBuilder](../src/Engine.Rendering/RenderSceneBuilder.cs)でID付きMesh、Material、Texture、Camera、Instanceと単一方向Lightを登録。`SetTransform` / `SetCamera`、所有Frameを生成できる|追加中心のAPI。削除、Instanceの材質差替え、Material基本値・Texture・Lightの変更、Geometryと描画物の概念整理、階層・再利用Sceneは後続|
|Shaderの正規入口|[ShaderExpr / 契約](../src/Engine.Rendering/ShaderContracts.cs)、[ShaderGraphBuilder](../src/Engine.Rendering/ShaderGraphBuilder.cs)の型付き式、意味注釈、Surface、Sampling。`+ - * /`は実装済み|広い演算・制御フロー、共有関数Moduleの管理は後続。通常のC#関数で式構築をまとめることと、再利用IR Module・出所・版管理を提供することを区別する|
|Material変更|[MaterialProgramBinding](../src/Engine.Rendering/MaterialProgramBinding.cs)の`WithUniforms`でowned Bindingを差し替え可能。実GPU側は変更値を既存Uniform資源へ書く|利用者はBinding再作成・Sceneへの再bindを行う。型付きParameterと材質変更の一貫した入口を補う|
|色・数値Pass変更|[SetColorUniforms](../src/Engine.Rendering.Vulkan/RenderPipeline.cs)はCook / Graph再構築なしで更新し、現在値をExportできる|辞書の名前・component数を制作側が合わせる。型付きParameterからBindingを生成する上位入口が必要|
|公開Pass / Resource|[Forward構成](../spec/render-target-composition-v1.md)、色DAG、Sampling、History、[一般Compute / Copy](../spec/general-render-passes-v1.md)。数値BufferはFloat4 / None、独立extent、usage、単一writer、実Barrierへ接続|Geometry producerは単一Forward。一般Image / subresource / layout / atomic / 任意dispatch / Queue / Raster Passは未対応。色DAGを任意の照明方式の完成としない|
|Targetと実Device|[Target宣言移植性](../spec/render-target-portability-v2.md)と実Rendererの能力照会。Windowsは実行、Linux / Android / Quest3はoffline Compile|Apple Metal、他OSのloader / surface / Present / lifecycle、XR、SDK統合は後続。宣言Compile、Backend実装、実Device検証を別に示す|
|Cook / Package|IR、固定Slang、Reflection、owned Shader / Texture / Plan、DPV2 / DPV3がある|IR保存→CLI Cook→製品load→名前付きBinding→Plan→DPVの配線が制作側に残る。依存判定・Cache・制作Jobで統合する|
|候補交換 / 保存|[PipelineDevelopmentSession](../src/Engine.Rendering.Vulkan/PipelineDevelopmentSession.cs)のRevision検査、候補GPU検査、失敗時旧版保持。Console保存・別Runner復元・Historyのcold再蓄積|C#変更からこの交換境界までを統合していない。成功候補のHistoryは現在cold開始。GPU History pixelsのcheckpointは別工程|
|探索 / 修正用診断|Shader診断はCode / Node / Source / Expected / Actual / Hint。CLIでPackage、Pass、実frame→Shader / IRを局所Inspectできる|公開APIカタログは分散・手書き。Pass / Scene等はCode中心。接続経路と共通の修正用schema、表現要求→選択方式→実出力の追跡を補う|
|Source位置|一部の構築入口にCallerFilePath / Line、明示Source指定がある|演算や演算子では明示Sourceなしに`<constructed>`となる場合がある。式の失敗を実C#位置へ辿る手段が必要|
|描画表示 / 診断|Consoleの独立1080p共有GPU表示、通常画像転送ゼロ、要求時Capture、Pass時間・資源の出所がある|新しい構成ごとの長期性能・安定60FPS、一般AOV、すべての宣言と性能情報の対応は別に確認する|
|LLM制作評価|最小例、数値参照、実GPU検査、失敗保持の確認結果がある|LLMが初見の制作課題を完遂する成功率、修正回数、操作数、完成時間は今回測定していない|

実装の主な証拠は[Material Program進捗](material-program-bindings-progress.md)、[View進捗](render-view-progress.md)、[History保存進捗](development-history-progress.md)、[一般Pass進捗](general-render-passes-progress.md)。最後の一般Pass DirectはWindows CoreCLR / NativeAOT各86検査、Consoleは3経路の保存・復元・実1080p Presentを確認した。この結果を、他Target実行やLLM制作評価の成功へ読み替えない。

数値BufferのSamplingは現在Color / Computeの経路である。Material Programの公開Bindingはnumeric UniformとTextureで、数値BufferをMaterialへ直接bindする契約は未対応。一般Bufferの追加を、すべてのShader StageへのBinding達成と扱わない。

具体的な探索情報のずれとして、[ShaderCommands](../src/Engine.Rendering.PipelineProbe/ShaderCommands.cs)の`colorPlanScope`には、一般Bufferが保存契約外という旧説明とschema3表記が残る。現在はschema5に限定数値Bufferを保存する。まず説明を現契約に合わせ、続いて契約登録から探索情報を生成する計画にする。**この指摘は計画上の残務であり、今回CLI実装を修正したものではない。**

`BuildFrame`は現在、Mesh / Material / Instance配列を所有copyする。安全なSnapshot契約は維持し、静的Assetと動的変更の世代を分けて再利用する設計を検討する。今回そのallocation量や速度への影響は測定していない。

## 3. 四層の責務と共通契約

|層|責務|利用者に見えるもの|
|---|---|---|
|制作API|Scene、Camera、Geometry、Material、Light、Shader、Passの構築・変更|標準C#、型付きhandle / Parameter、再利用関数・Scene・便利なMaterial / Effect|
|型付き宣言|Shader式、Stage、入出力、色空間・座標、Resource依存・usage・History、表現要求|所有宣言、stable ID、Source Map、依存と期待契約|
|実行計画|Targetと実Device能力の検査、Cook、Binding、資源確保、同期、GPU実行|生成Shader / Layout / Graph、選択理由・不足能力、実Pass / 資源 / 時間|
|開発支援|探索、変更影響、候補反映、Capture / Inspect、計測、保存・復元|版付きCatalog / 診断、Revision、局所Context、Artifact参照、変更結果|

便利APIと詳細制御用の公開Pass / Resource APIは、同じ型付き宣言へ到達する。便利用の隠れた固定Pass列やSample専用分岐を増やさない。生成されたBinding・資源・同期はInspectでき、詳細編集後も同じ検査・候補交換・保存を使う。

「標準C#」は、通常のC#から公開APIを呼び、型付きShader式と描画宣言を構築する意味である。任意のC#メソッド本体・副作用・CPU制御を自動でGPUへ変換する契約へ広げない。Native Shader / Pass / Backend拡張はStage・署名・access・Capabilityを明示した別の拡張口として残す。

C#ソースと制作Assetを編集の正本とし、IR / Cook製品 / owned Runtime Packageは由来・版を持つ生成物にする。保存したPackageだけから実行・復元できることと、元C#へ編集として戻れることは別の要件である。再編集に必要なソース参照・宣言・版を制作側で保存し、PackageがC#ソースを完全復元できると約束しない。

人間用UIとLLM用CLIは同じ変更・検査入口を使う。GPU結果・タイミングから権威あるSimulationを直接変更しない。公開Snapshotの隔離、色空間、寿命、有限値、予算、Cook済み実行とNativeAOTは継承する。

## 4. 通常の制作工程を自動化する設計

以下は将来の工程であり、新しい公開API名・CLIコマンドの実装済み例ではない。

```text
標準C# / 制作Assetの変更
  → 所有宣言と変更Revisionを取得
  → 型・所有・依存・Targetの静的検査 / 変更影響の分類
  → 変更依存だけIR生成・Cook / Reflection・Binding生成
  → owned候補Packageと実行計画
  → 必要な候補GPU検査・Preview
  → Revisionを再照合してFrame境界で反映 / 失敗時は旧版保持
  → Capture / Inspect / 計測 / 制作宣言と成功Packageの保存
```

Shippingは同じ宣言から事前Cookした製品を使い、CompilerやLLMをRuntime必須依存にしない。開発時にC#を再build / Reloadする経路とShader依存をCookする経路を連携させる。NativeAOTに任意C#の動的実行・動的アセンブリ生成を要求しない。

|変更|実行の方針|確認すること|
|---|---|---|
|Uniform、Transform、Camera等の値|既存の更新口と動的世代を利用。Shader意味 / layoutが変わらなければ再Cook不要|型・範囲・有限値・owner。現在値の保存 / Export。GPU使用中領域の安全な更新|
|Texture内容、Geometryデータ|変更Assetと依存だけを再生成・upload。形式 / layout変更を分類|共有参照・由来・upload完了・旧資源の寿命、画像 / 出所、容量|
|Shader式、Pass接続、Resource形式、Materialモデル|候補宣言をCompile / Cookし、実GPU検査後に交換|依存・ABI / Binding / Capability・有限性・要求した品質、失敗時の旧版保持|
|Target / Profile / 必須表現|共通宣言を非破壊で再Compileし、許可した選択を記録|実Device facts、必須 / 任意、未対応の具体理由。独自Passの暗黙削除や無許可の代替を防ぐ|

制作Jobは、Source / 宣言 / Compiler / Target / 依存hashをCache keyへ含める。Cache hitは型・製品由来の検査を省く理由にしない。変更されなかったShaderを再Cookしないことを記録で確認する。

Jobに期待Revisionと対象範囲を持たせ、Compile待ち中に新しい編集が来た場合、古い完了結果を最新として反映しない。watchは明示的に有効化し、重複変更をまとめ、キャンセル・失敗・再試行を観測可能にする。CPUの制作JobとGPU所有threadを分離する設計とし、GPU並列Queueや描画thread化を、この自動化の必須条件にしない。

候補失敗時は旧表示・旧Plan・旧Stateを維持し、候補資源を回収する。成功時のHistoryは現行のcold開始を既定にし、将来の互換History保持は別の公開契約とする。通常の値更新に全画像・全Tensorのreadbackを毎回要求せず、候補検査と要求時診断を通常表示から分ける。

## 5. 自然な変更、探索、診断の設計

制作APIでは、Scene内の描画物、Geometry、Material、Camera、Light、Pass / Resourceを型付きhandleとstable IDで参照する方向を採る。具体的な型名は実装前の限定仕様で決める。既存のstring ID入口は互換経路として保ち、handleのowner・世代・削除済み参照を検査する。

Sceneへの追加・削除、Transform、描画物のGeometry / Material差替え、Material値 / Texture、Camera / Light、Pass接続の変更を同じ変更結果へまとめる。失敗時には部分更新を残さず、期待Revision・影響範囲・再Cookの有無を返す。変更可能な制作Sceneと、所有済みFrame / Packageの不変性を分ける。静的Assetの共有は利用者の公開配列を再利用することではなく、内部所有の版付き資源で成立させる。

CatalogはAPI / schema版、入力・型・意味・Stage、使用可能Resource、制限・予算、必要Capability、TargetのCompile / Runtime / 実機確認状態、最小例と診断を返す。手書き説明を別々に増やす代わりに契約登録から生成する方向を採る。実Device factsは取得元とquery世代を持ち、Target名や利用者の宣言だけで実機確認済みと扱わない。

ShaderとScene / Pass / Resource / Bindingの診断を共通の版付き形式で返す。既存Codeは維持し、対象ID、原因Node / Parameter、Source位置、入力から利用Passまでの接続経路、Expected / Actual、修正候補、Target、Job / Revisionを補う。判明しない位置は不明と示し、推測した行番号を出さない。演算子のSource位置は明示Source、構築helper、生成支援の小さな案を比較し、Roslyn等の追加依存を先に必須化しない。

宣言Passから生成Shader / Package SHA、実GPU Pass、入力 / 出力Resource、Capture、GPU時間を同じRevisionで追えるようにする。CPU wall time、Cook時間、GPU timestamp、待機、Presentは分けて返す。型の診断だけで黒画面原因が分かるとはせず、実出力とvalidityを確認できるようにする。

API例はゲーム側だけで構築できるものを残す。便利なEffectの例に加え、同じ結果を公開Shader / Passで作る小例を置く。一般的なC#関数や既存演算子で十分な場面を優先し、swizzleや関数Module等の記法追加は、小さな比較で修正容易性が改善したものから採用する。

## 6. 再優先した実装段階と完了条件

以下は段階ごとの成果物と完了条件。探索・診断と制作課題の記録は各段階に伴い、全面Catalogや総合Editorの完成待ちにしない。

|段階|成果物・依存|その段階の完了条件|
|---|---|---|
|S0 現状と課題の固定|現契約に一致する探索情報の最小修正、制作工程のbaseline、下記課題のpilot定義。既存APIを利用|限定数値Buffer / 保存 / Target状態を正しく取得。実装に合う最小例へ辿れる。制作の手動工程と未測定指標を記録|
|S1 制作Jobの最小統合|C#でScene / Material / 独自ColorまたはComputeを構築→変更依存Cook→Binding / owned候補→反映→保存。S0の必要範囲|低水準IRファイル・Cook製品・名前辞書を利用者が毎回配線せずに一巡。型 / GPU失敗・stale Revisionでは旧版保持。保存製品だけで別Runner復元。Cook済みNativeAOT実行を維持|
|S2 変更APIと修正の一貫性|値 / Asset / topologyの分類、型付きParameter / handle、追加・削除・差替え、局所Catalog / 共通診断。S1を再利用|値変更は再Cookなし、構造変更は候補交換。共有MaterialとInstance変更、削除参照、失敗で部分変更なし、Source / 接続経路の修正課題を通す。現在値と宣言を保存|
|S3 画面データとResource拡張|Normal / Roughness、rigid Motion / 数値Historyに、固定 / Render相対extentの公開Hi-Z、条件付きfetchとDepth単調性query、明示Buffer予算・所有保存を追加。一般Image / mip / subresource・独立extentの拡張は課題ごとに選ぶ|ゲームC#で独自の画面効果を作り、意味・座標・extent / validity、独立参照・実GPU・Inspect・所有保存を確認。新構成の実1080p・短時間性能を確認。長期性能、複数View / 一般変形は別の受入|
|S4 材質と照明の制作|Normal map / 最大16 Light / 環境IBLに、6方向HDRの静的Diffuse Probeと公開1〜2 donor合成を追加。次は公開Shadow producer / Light別visibility → Cascade、Lightmap / 動的GI。S1 / S2と必要Resourceを使う|Material / Light / 環境の変更→Preview→原因追跡→保存を完遂。固定Sceneの画質・単位・予算を事前基準で確認。専用Sample内分岐を要求しない|
|S5 高度な方式・規模|Hi-Z / AO16 / SSR16・4 / 空間filter / 4 Historyを公開helperへ統合。raw / spatial / resolved producerとtyped Parameter、owned保存・実1080p Present・Console / SDK接続を確認。階層ray traversal、画面外反射 / Volume、Clustered / GPU-driven / Streaming / RTは後続|公開宣言で組立・変更できる制作例、品質 / 時間 / Memory、失敗復帰、制約・許可した代替を残す。点ごとのHi-Z判定を階層探索の達成とせず、長時間・動画品質と全域完了は別に判定|
|DF Deferred制作lane|S1／S2を再利用し、S3の公開Raster／ImageとS4のSurface／LightingをDF0〜DF5で接続。G-bufferの構成、照明式、後段PassをゲームC#から変更できる。詳細は10節|エンジン内部を編集せず、Geometry→G-buffer→独自照明→HDR／Postを実GPUへ出し、Inspect・所有保存／別Runner復元・失敗保持まで一巡。品質／性能とLLM制作指標は別々に測る|
|T 他Target実行|既存offline Compileを維持。Windowsの制作改善と独立したTarget laneでloader / surface / 実Device query / lifecycle / 配布を追加|共通Scene / Computeの実GPU出力、Present、終了 / 再開 / 資源回収を対象機で確認。Quest monoとOpenXR / stereo、Apple Metal、SDK条件を別に判定|

2026-10-04の追加実装では、S0の限定Catalog/共通診断、S1の同期C#→Cook/Binding/Material・Compute/Color候補反映/current保存、S2のtyped Scene edit/Parameterを実GPUへ接続した。主要経路は[実装結果](rendering-authoring-workflow-progress.md)へ保存。その後の「次よろしく」で[S3の公開Normal / Roughness](render-surface-data-progress.md)を、同UV Depth / 実MRT / Color・View・Compute / 所有保存へ接続した。さらに「その順で実装よろしく」で[S4初回](material-lighting-environment-progress.md)のderivative TBN / Normal map、最大16 Directional・Point・Spot、HDR Cube / mip / 静的Diffuse・GGX IBLを実GPU・合成可能なLightingRadiance・現在Bindingの所有保存へ接続した。Windows両Runtime各88検査と関連制作API各128検査が成功し、別PID復元と正常資源回収を確認。S0の制作baseline/LLM pilot、S1のConsole制作UI・watcher、S2の一般変更モデル/IR Module/Undo/Redo、S3のMotion / 複数View / 一般Image、S4の新Light Shadow / 動的Probe / Bake provenance / 作者Tangentは残る。次の制作候補は公開AO / SSR、その後にMotion / 再投影 / TAAと体積Fog / GIの必要依存を選ぶ。各段階全部の完了やLLM成功率改善を宣言しない。

S1の値変更は既存`SetColorUniforms`とMaterial GPU更新から最小限つなぎ、S2で一貫した制作モデルへ広げる。S3以降のBackend機能追加は必要範囲で並行できるが、その制作・変更・診断をS1 / S2へ接続する。Godotを参考にした再利用Scene・Prefab / overrideはS2の所有・参照・変更契約を使うゲーム制作層の別工程とし、描画基盤の置換や照明全体の必須依存にしない。

同日の次の明示依頼で[S5初回の公開AO / SSR](screen-space-effects-progress.md)を追加。任意UVのDepth位置復元 / 元VP投影 / Texel中心 / Orthographic入射方向、current-frameのAO visibilityとSSR Radiance・hit / confidenceをColor / Compute / 所有保存へ接続した。固定Passを追加せず作者が公開式を合成する。次はMotion / jitter / 前frame Camera・Object / 再投影の公開契約を選び、TAAとAO / SSRの時間方向改善へ進む。Hi-Z / denoise / 複数View / 一般BSDFと画面外反射は別の依存であり、S3 / S4 / S5全体を完成扱いしない。

その後の継続「次よろしく」で[S3 / S5のMotion・数値History・TAA](temporal-rendering-progress.md)を追加した。[v1限定契約と制作例](../spec/temporal-rendering-v1.md)の現在可視点→前完了frameのUV / device Depth / validity、pixel jitter、前Camera / rigid object世代、数値Depth History、同じNearest donorのDepth検査とRGB近傍ClampによるTAA resolveを公開C#から構成する。Color / 数値Compute / Store / 合成順を作者が宣言し、専用の固定Pass列を変更させない。IR schema10 / Plan schema8、Inspect / Reset、候補失敗の旧warm保持、現在値・所有製品の保存とcold再開を同じ制作基盤へ接続した。Windows CoreCLR / NativeAOT各50検査と関連制作各128検査、Motion独立参照最大誤差1.7881393E-07 / TAA最大誤差0、別PID cold画像一致、新機能・関連・childの正常資源回収を確認。数値 / lifecycleの主要経路確認と動画品質の受入を分ける。

この初回は単一View・不透明rigid・Nearest donorの限定である。一般skin / deformer / 透明、同一深度で重なる別Surfaceの完全識別、reactive / velocity mask・exposure / variance、TAAU / TSR、Console / SDK / 他Target、動画品質・性能・LLM制作効果は未認証。前段落の「次はMotion / TAA」は実施時点の履歴として読む。次の制作候補は公開Motion / Historyを使うTemporal AO / SSRと、Hi-Z / refinement / denoiseを必要範囲で選ぶ。体積Fog / GIや方式変更の依存をこの限定TAAへ一律に従属させない。

継続「よろしく」では[S5の公開Temporal AO / SSR](temporal-screen-space-effects-progress.md)を追加した。[限定契約](../spec/temporal-screen-space-effects-v1.md)のexact Surface Identityを既存Motion bindingから読み、Depth / World Normal Guideと同じNearest donorで照合する。Float4 / Noneへuintのlow16 / high16を厳密整数として記録し、登録世代はMotion validityで検査する。作者はGuide / Identity / AOのNumericHistoryとSSR色Historyを合計4枠で宣言し、AO visibilityとSSRのRGB / Confidenceを別々に蓄積・合成する。現在3×3の有効AO / hit近傍へvisibility / RGBをClampし、Confidenceは別にblend、SSR current missでは旧反射を残さない。保存信号の合成も公開ApplyAmbientOcclusion / AddReflectionで構築でき、制作側のShader文字列を要求しない。新操作のみIR schema11、Plan8 / Motion-only schema10と既存ABIを維持し、同じ制作Job / 検査 / 保存・cold復元へ接続した。

Windows CoreCLR / NativeAOT各76検査と旧Motion / TAA各50検査、Motion / Decisionの独立参照とAO / SSR Resolve差0、旧warm失敗保持、値変更再Cook / native新規0、所有DPV3 397,363 bytesの別PID cold復元、各15 Rendererの正常資源回収を確認。Catalog v5は17契約 / 32,508 UTF-8 bytesで32KiBを維持した。制御静止信号のフレーム間差二乗比約0.04は限定fixtureの測定であり、一般的なノイズ除去・ghosting・動画品質や性能の達成値へ読み替えない。

これは現在可視Surfaceの再投影であり、SSRが当たった反射元のMotionを追跡しない。回転物体のWorld Normal比較は保守的に履歴を拒否し得る。効果設定・照明・roughness / 反射元が急変した時のResetは作者が宣言する。Hi-Z / refinement / 空間denoise、bilinear全donor / variance / exposure / reactive mask、動画品質・性能、Console / 他Targetは別の依存と受入で進める。前段落の「次はTemporal AO / SSR」は履歴として読む。TAAのdonor識別強化は、今回公開したIdentityを自動的にTAAへ適用したものではなく、別工程として選ぶ。

その後の継続では[S3 / S5の公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-progress.md)を追加した。[限定契約と標準C#例](../spec/screen-space-quality-v1.md)に従い、作者が公開Float4 / None BufferとCompute Passから、device Depthのmin / max / anySurface / allSurfaceを構築する。元extentは各軸1〜512の固定寸法、縮約はceil(size / 2)、NPOTの端と元texelに対応するlevel座標を明示する。`SampleWhen` / `SampleDepthWhen`は実fetchを分岐内に置き、falseでは明示fallbackを返す。UV / LODの有限性はfalseでも検査し、他のupstream式は既存の実行・検査契約を保つ。新操作だけIR schema12を選び、旧IR / ABI / sourceを維持する。

`DepthIsMonotonic`は固定UVでdevice DepthからViewDepthへの正の傾きと、[0,1]でhomogeneous Wにpoleがないことを保守的に判定する。Hi-Z minimumを実DepthのNearest texel中心で復元し、rayのViewDepthと比較する。証明できない場合は通常Depth取得へ戻り、全背景セルまたは証明した手前の点だけをskipする。SSRは固定march中の最初の同texel負→非負bracketを保存し、march後に一回binary refinementを行う。有効で旧hitより手前の結果だけを採用し、独立した旧coarse hitをfallbackとして保持する。これは点ごとのcullであり、階層ray traversalではない。

空間filterは同じNearest donorのDepth / World Normal / exact ObjectIdを照合する3×3。AO visibilityを有効tapで正規化し、SSRは受理したmissも含むweight総和Wとconfidence総和CからRGBをconfidence付きで正規化、出力confidenceをC / Wとする。中心SSR missは0を保ち、色alphaは型付き合成時に保持する。空間filterと既存Temporal resolveを一つの構成へ統合した画質・性能の受入は別工程で、最大4 History・16 PassとHistory併用時の計画予算を維持する。実GPUの最終結果・保存 / 失敗復帰 / 回収の確認状況は[専用進捗](screen-space-quality-progress.md)で管理し、本書に成功数や完成認証を先取りしない。前段のHi-Z / refinement / denoise未実装・「次」は各時点の履歴として読む。

今回の依頼で[16ステップ容量削減と1080p実測](screen-capacity-and-1080p-progress.md)を追加した。O2と可逆DPV4保存で16 / 4の品質fixtureを367,967 Bへ収め、実AO16を含む新構成も412,875 Bへ保存した。作者が公開Render相対ResourceとBuffer予算を宣言し、schema9の所有保存・Target再構成を使う。Windows CoreCLR / NativeAOTの2秒warmup＋6秒測定は実1080p Present各84.02回 / 秒、通常画像転送0。長期60FPS、空間＋Temporal、一般Scene品質、Console / SDKの新構成統合は個別の次工程とする。先の固定extent・16 / 4保存超過・1080p未測定は初回時点の履歴である。

高度な機能の依存は一列に固定しない。

|制作能力|先に必要な基盤|
|---|---|
|画面AO / SSR|Depth、Normal / Roughness、Sampling、位置復元、画面外 / hit validity。Temporalの限定Motion / Surface Identity / Guideと4 History構成に、公開Hi-Z・安全な点cull・同texel refinement・3×3空間filterを追加。今回の確認状況は専用進捗。次は既存予算内の空間・時間統合、反射元追跡、動画評価と必要な資源を個別に選ぶ|
|一般Image / mip・階層探索|固定 / Render相対Float4 BufferによるHi-Zと明示予算を基点に、一般Imageのmip / subresource access・独立extent・寿命 / 同期を公開契約として選ぶ。階層ray traversalは別Algorithmとし、実fetch / bandwidth / GPU時間の比較で性能を判定|
|TAA / 時間方向拡大|rigid Motion、pixel jitter、前完了frame Camera / Object、数値Depth History / resetとNearest TAA resolveのv1を限定実装。一般変形・透明、donor / mask / exposureの拡張、TAAU / TSR、動画品質・時間予算の受入は別に進める|
|環境反射 / IBL・Scene由来の反射|Cube / mip / prefilter、照明単位、Material Roughness、環境更新の由来。Planar / 動的Probeには別View / Render targetとScene更新、Ray方式にはGeometry / AS更新・Capability・denoiseを必要部分から足す|
|焼き込み / Probe GI|Asset / Bake Job、Light / Geometry依存、Probe / Lightmap、更新無効化。DeferredやMotionを一律に必須化しない|
|体積Fog|3Dまたは専用格子資源、密度 / 散乱 / 透過、Light、Depth合成。時間方式ならHistory / 再投影|
|Deferred方式|[DF0〜DF5](#10-deferredを公開cから制作する追加lane)：Surface適合性、公開MRT／sampled Image／Raster、照明前の属性layout、独立HDR producer、画面側BRDF／Light／Cube／Shadow Binding、方式に依存しないView／画面データ、所有保存と制作診断。Clusteredや全Closureは初回必須にしない|
|Clustered / Visibility方式|Light list／overflow、必要なtyped Buffer／Image／layout／Raster、共通Materialの方式別loweringと制限診断。最小Deferredに一律従属させず、必要な能力ごとに進める|

現在のFloat4 Buffer / 固定8×8 Compute / 単一writerを将来の設計上限にせず、新能力は版付き契約として追加する。一般Image、atomic、任意layout / dispatch、async Queue、複数Geometryを一括実装する前提にはしない。

## 7. LLMフレンドリーであることの評価

現在のGPU数値検査は実行の正しさを支える。これとは別に、同じ制作課題を旧APIと改善APIで実行し、制作・修正が容易になったかを測る。**以下は評価計画であり、結果や達成値ではない。**

|課題群|初期pilotの課題|成功の判定|
|---|---|---|
|新規制作|Geometry / Materialを共有した小Scene、独自距離Fog、独立数値Compute→Copy→色消費|エンジン内部を編集せず、指定した見た目・数値結果を公開C#で実GPUへ出す|
|値 / 構造変更|Material / Uniform / Transform変更、独自Pass追加・接続変更|要求した箇所が変わり、共有参照 / 保存値が正しい。値変更の不要なCook、構造変更の暗黙削除がない|
|故障修正|型 / 色空間 / owner / Bindingの誤りから修正、未対応Target / Capabilityの判定|診断から原因を特定して有効な候補へ修正。未対応要求は具体的に拒否し、旧版を保持する|
|保存と再開|成功構成の保存、authoring製品参照なしの別Runner復元|課題が要求する状態・宣言・出力を復元。Historyはcold契約を守り、warm画像同値を条件に混ぜない|

pilotは各群から少数を選び、記録方法と検証器を確認する。少数一回の成功を統計的な優位や本試験の受入と扱わない。正式比較では未公開課題、別Scene、別の誤接続配置、複数試行を使う。API例にholdoutの解答を埋めない。

比較では条件ごとのSource / API版、提供文書・例と、共通のTask / Scene / Camera / 入力、検証器hash、Agent / model / prompt / tool版、時間 / token予算、Target / Runtime / Deviceを固定して記録する。試行ごとに新しいContextを使い、他条件の解答や会話を持ち越さない。条件の実施順を交替または無作為化し、Cache / warmupの条件も合わせて記録する。API条件だけを比較したい場合は、両条件の情報量と診断粒度を合わせる。基盤全体の改善を比較する場合は、増えた情報も変更として明示する。

|指標|定義と記録|
|---|---|
|成功率|要求を満たした試行数 / 全試行数。失敗・timeout・中断も分母に含め、制作 / 修正 / 未対応判定を分ける|
|修正回数|最初の候補から完了までのedit→Compile / Preview→判定のcycle数。初回成功と原因特定までのcycleも記録|
|操作数|制作・検索・Inspect・候補反映・保存等の意味上の操作数。低水準tool call数と手動Binding / Cook工程は補助記録|
|完成時間|全wall time、Agent作業、Compile / Cook待ち、GPU / Preview待ち、人手介入を分ける。成功試行だけの平均で失敗を隠さない|
|介入 / コスト|人手の回数・時間、token、依存再Cook数、Cache hit、変更時allocation / 資源再作成など必要な範囲|

成功の必須条件は、課題の契約、課題が要求する実GPU結果または具体的拒否と旧版保持の確認、要求した保存 / 復元、資源安全性である。未対応判定だけの課題に未実装GPU出力を要求しない。検証器・承認baseline・エンジン内部を評価Agentが変更して通すことを成功に数えない。画質・性能の既存予算は維持する。

S0で現在値と実施可能な課題を確定し、比較回数・目標改善幅・時間上限を実装比較の前に固定する。記法案は同じ意味の小課題で比較し、成功率を落とさず修正回数 / 操作数 / 完成時間が改善するかを判断する。コード行数やThree.jsに似た名前の数は合格基準にしない。

## 8. 元の計画・UE対応表への接続

|本計画|既存の主な依存 / 領域|
|---|---|
|S0 / 探索・診断|P2 W12〜20、P6 W75、UE D0 / D10 / D12、A15 / A18|
|S1 制作工程|P6 W65 / W66 / W69 / W73 / W75、D1 / D3 / D4 / D10、A03 / A04 / A05 / A07 / A14|
|S2 変更とScene再利用|P6 W70 / W72 / W73、D5 / D10、A02 / A03 / A04 / A16|
|S3 / S4 / S5|P6描画とP7 Resource / Compute / MLの共有依存、D1〜D9、UE R項目の方式別依存|
|DF0〜DF5 Deferred制作|S1／S2の制作・変更・保存、S3のRaster／Image／View、S4のMaterial／Lighting。UE D1／D2／D3／D4／D5／D6／D7／D8／D10とR01／R02／R03／R05／R06。P6 W65／W66／W74／W75を基点とする追加工程で、原104週内の全方式完成を約束しない|
|T Target実行|既存Target計画とD11、R35 / R36、E16。Windows先行と実機棚卸し後回しの合意を継承|
|制作評価|原W12の基準とP8 W92へ接続。D12 / A18。正式評価を待たずpilotの結果を次の設計判断に利用|

UEロードマップM0の契約確定とM1の実用入口は限定実装が進んでいる。色調整DSLの最初の縦切りを再実装せず、M1の残務をS1 / S2による制作の一巡として具体化する。M2以降は、その入口から機能を組み立て、変更し、確認できることを機能結果と合わせて評価する。原計画の未達ゲートを、この追加計画で自動的に達成済みへ変えない。

## 9. 次の実装範囲と確認の量

2026-10-24以降の表現開発の第一候補は[自然環境N0／N1](nature-world-expression-roadmap.md)。以下の一般基盤・依存の候補は必要な範囲で同工程へ接続し、現在の制作順と区別する。

初回の第一候補だったS0の必要範囲とS1の最小統合は、[限定実装](rendering-authoring-workflow-progress.md)でScene・Surface・Compute/Copy/Colorの一巡へ接続した。S3の[Normal / Roughness](render-surface-data-progress.md)、S4の[Normal map・複数Light・静的IBL](material-lighting-environment-progress.md)、S5初回の[公開AO / SSR](screen-space-effects-progress.md)、[rigid Motion / jitter / 前Camera・Object / 数値History / TAA](temporal-rendering-progress.md)、[公開Surface再投影と別AO / SSR蓄積](temporal-screen-space-effects-progress.md)も制作Job / 探索 / 診断 / 保存へ接続し、関連主要経路を確認した。今回追加した[公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-progress.md)の実GPU最終結果は専用進捗に従う。次の優先候補は、現在の4 History / 16 Passと所有保存予算内での空間・時間統合、またはそれに必要な一般Image / mip / 独立extentである。階層ray traversalの性能、反射元追跡、Scene由来の反射 / Volume、TAAのdonor / mask / exposureと動画品質は、目的・資源・Camera / Light / Geometry依存を満たす範囲で個別に選ぶ。全候補を次回一括実施する保証ではない。制作pilotとS2修正は成功率等を測る別の課題として残し、画面データを固定エフェクト専用の入口にしない。

新能力の実装前には公開境界、対象Runtime、保存版、Revision / 失敗 / History、Cook依存、計測条件を限定仕様へ固定する。文書の将来工程だけを着手許可に読み替えず、ユーザーの実行範囲に従う。

通常開発は[検証方針](../AGENTS.md#検証の範囲と完了判断)に従う。変更した制作の一巡、対応するRuntime / SDK、関係する失敗保持・保存 / 再開・回収を確認する。静的Catalog / 文書だけの修正は整合確認でよい。無関係な全回帰・fresh clone・全Target・多重アーカイブを毎回追加しない。pilot評価も設計判断に必要な少数から始める。

完了後は実装済み / 主要経路確認済み / 正式受入済み、測定した改善 / 未測定、残る契約を分けて更新する。具体的な重大不具合がなければ次の制作能力へ進み、全体受入はリリース・保存点・正式評価の段階でまとめる。

## 10. Deferredを公開C#から制作する追加lane

2026-10-05追加。**目標は、LLMがゲーム側の標準C#でG-bufferの出力・照明式・Pass接続を組み立て、結果を調べて修正できること。** エンジン拡張を行うAgentがBackend能力を追加する工程と、制作Agentがその公開契約だけで表現を作る工程を分ける。現在は後者に必要な公開境界が不足しており、`Deferred()`という固定テンプレートだけでは目標を満たさない。

### 10.1 コードに照合した不足

下表はDF追加計画時点の作業ツリーの読み取り結果。追加実装の現在地は10.6節で区別する。過去のForward／画面効果のGPU確認をDeferredの実行証拠へ転用しない。

|境界|再利用できる実装|Deferred制作に不足するもの|
|---|---|---|
|Geometryと方式選択|[RenderTargetComposition](../src/Engine.Rendering.Vulkan/RenderTargetComposition.cs)のScene／View／要求／Device／Profileと所有宣言|producerは単一Forward、geometry選択も`forward-v1`のみ。照明を実行しないGeometry Passと、作者が宣言したattachmentへ出すRaster実行、Forward固定のCompile／Recompileの一般化|
|MRTとG-buffer|[MaterialScreenData](../src/Engine.Rendering/MaterialScreenData.cs)のColor／uint ObjectId／必要時Normal・Roughness、既存Vulkan MRT／Depth|BaseColor／Metallic／Emission等の照明前属性、任意の名前付き出力・形式・packing・意味・背景validityを宣言する契約。既存の照明済みColorとNormal・Roughnessだけでは元のSurfaceを復元できない|
|Materialの意味|[ShaderMaterialSurface](../src/Engine.Rendering/ShaderContracts.cs)の5属性と任意LightingRadiance、型付きIR／Uniform／Texture／Normal map|Surface属性評価と照明評価の分離、G-bufferへの表現可能範囲の検査。任意LightingRadianceを捨てたり、任意Materialを同じBRDFへ置換したりしない|
|照明とResource|[MaterialLighting](../src/Engine.Rendering/MaterialLightingShader.cs)の明示Surface／位置／視線からのGGX、最大16 Light、Cube IBL、名前付きDirectional Shadow|[ShaderCompiler](../src/Engine.Rendering/ShaderCompiler.cs)と[RenderShaderAuthoring](../src/Engine.Rendering.Vulkan/RenderShaderAuthoring.cs)はLight／Cube／ShadowをOpaque Fragment Surfaceへ限定。画面側の型付きBinding、Compute用ABI／descriptor／Reflection／同期が必要。Stage拒否だけの解除では足りない|
|照明の出力|[制作Job](../src/Engine.Rendering.Vulkan/RenderAuthoringJob.cs)のMaterial／Color／数値Compute、線形色→Post／Present|Color Passは入力RenderColorが必要で、SceneColorはForward HDR抽出由来。**G-bufferだけを読む照明Passから線形HDR色を生成する入口**を追加し、ダミーのForward照明を実行させない|
|資源と同期|[一般Pass](../spec/general-render-passes-v1.md)のFloat4数値Buffer／固定8×8 Compute／Copy／single writer／実barrier、既存sampled Depth画像|作者所有のrender-relative 2D attachment／sampled Image、typed texel read、Raster→Computeのaccess／layout／寿命。現在のGraphが持つ検査と、作者が実行可能なResource種別を区別する|
|画面効果とView|位置復元、Normal／Roughness、rigid Motion／exact Identity、AO／SSR／History|読者が固定Forward資源IDへ結び付く部分を、同じGeometry／View／frameの明示handleへ接続する。G-bufferのguideを使えるか、既存固定経路に依存するかを検査|
|制作支援と保存|制作Job、候補失敗時の旧warm保持、所有DPV、Catalog／Source／Node／ConnectionPath／Revision診断、Console GPU表示|layout／Geometry・照明製品／全Binding／方式・現在値の所有closure。G-buffer channelから元Surface Node／実GPU出力を追跡するInspect、容量内のCapture、局所Catalogと独自構成の保存／復元|

### 10.2 初回の公開契約

初回はWindows／単一View／不透明rigid Geometry／sample count 1／単一Queueとし、現在のGeometry・頂点契約を再利用する。照明は共通metallic-roughness GGXを基点に、最大16 Lightから始める。Normal mapとFragment専用derivativeはGeometry段階で評価し、最終World Normalを保存する。ComputeでTBN／derivativeを再現したことにしない。

G-buffer layoutは版とstable IDを持ち、各fieldの型・意味・保存先attachment／channel・encode／decode・精度・clearを宣言する。基準構成はLinear BaseColor、Metallic、World Normal、Roughness、Linear Emission、exact ObjectId、sampled device Depthとcoverage／validity。単一照明モデルの初回に可変長Closureや必須Material IDを導入しない。モデル追加時はmodel tag／必要属性／表現予算を別契約にする。World Positionは同じViewとDepthから復元し、jitter・座標系・背景判定を共有する。

RGBへBaseColor、AへMetallicを詰める場合も、RGBだけが色でAは数値というfield単位の意味を保つ。Roughnessは作者値を保存し、照明評価時の既存floorとは分ける。EmissionのHDR範囲、Normalの正規化／座標空間、Depthの方向／範囲／背景clear、露出・pre-exposureを適用する地点を共有契約へ含める。照明前属性へToneやsRGB変換を掛けない。

現行Shader値型に汎用UIntはない。初回ObjectIdはuint attachmentへの既存専用出力と、既存exact Identityのlow16／high16操作を再利用し、新しいproducer／layoutの位置・型・read Bindingへ接続する。IDを一つのfloatやRGBへ丸めず、整数attachmentのReflectionと読み取り契約を検査する。汎用整数値／演算の追加は別の型・IR契約として扱い、初回の必須条件にしない。

最初の2D Imageはrender-relative extent、mip0／layer0、同一sample countの限定から公開する。既存RGBA32F／uint ID／Depthを基準にするが、必要なformat／usageの組合せを実Deviceで個別queryする。Shader出力location／scalar種別／componentとattachment形式、depth test／write／compare、cull、clear／load／store、色空間・meaning、所有権、producerとreaderの世代を検査する。新しいRasterやG-bufferの固定列をSample内部へ埋め込まない。

Light／Cube／Shadowは画面側Shaderから明示handleでBindingし、Scene／View／producerとの一致を検査する。BRDFは明示Surface／位置／視線を取る型付き関数として再利用し、作者は直接光・IBL・独自照明項・Emissionを接続できる。既存の固定8×8 Computeと単一writerでも初回照明は構成できるため、任意dispatch／atomic／async Queueを先に必須化しない。

**既存Material全ての自動Deferred変換は約束しない。** 視線等へ依存するSurface属性はGeometryで評価した値を保存する。任意LightingRadiance、Fragment専用Native関数、追加Closure等について、Geometry側評価・照明側評価・保存すべき値と再構築できる意味を宣言する。表現不能なら原因Node／Stage／不足fieldを返して候補を拒否する。旧legacy照明の省略時挙動も明示recipeへ写し、意味を黙って変えない。作者による照明Passへの移設、prelit格納やForward併用は明示方針として設計し、初回に無許可のfallbackを提供しない。

### 10.3 実装順と完了条件

DF番号は本追加laneの段階であり、UE対応表のD番号、暦週、実装済みModule名ではない。各段階に必要な探索・保存・診断を伴わせ、最終段階まで制作入口を後回しにしない。

下表のS3／S4依存は既存能力と今回必要な追加部分を指し、各段階全体やCascade／GI等の完成待ちを意味しない。

|段階|実装するもの・依存|主要な完了条件|
|---|---|---|
|DF0 Surface／layout適合性|Surface／照明の評価境界、版付きG-buffer field・layout、encode／decode、必須属性／対応モデル／Stage／recipe。S1／S2と既存Surface IR|対応Surfaceの属性式・Normal map・現在値を保ち、lightingの暗黙削除を検出。異なるNode・layout・Stageの失敗から具体的に修正できる。公開名と診断schemaを限定仕様へ固定|
|DF1 公開Raster／MRT／Image producer|Scene／View／共通Geometry／Material→複数attachment。typed Image／Depth、出力Reflection、Raster state、実Device形式query、資源・総容量・access／barrier。DF0とS3|ゲームC#だけで照明前G-bufferを実GPUへ出力。作者がchannel配置を変更できる。uint／float取り違え、format不足、extent／view／owner不一致、feedback／未初期化readを拒否。各fieldを独立参照・Inspectで確認|
|DF2 公開画面照明／独立HDR producer|G-bufferのtyped decode→Surface再構築／View位置→共通BRDF・Light／Cube／Shadow／独自式→Linear HDR。新ABI／Cook／descriptor／同期。DF1とS4|Forward色や固定照明Passを要求せず照明結果を作る。対応LightだけのShadow、IBL／Emissionの合成、背景validityを確認。Light値更新はlayout変更がなければ不要な再Cookをしない。任意の照明項を作者Passで追加できる|
|DF3 実行計画／既存効果へ接続|Forward固定producer／選択／Recompileを方式別計画へ一般化。G-buffer View／guide→AO／SSR／Motion／History、HDR→Tone／Bloom／AA／UI／Present。DF2|同じ対応Scene／Surfaceで方式を明示選択。独自Pass・資源を保持し、必須不足と不許可代替を拒否。Depth／Normal／Identity／Motionの同じView・frameとResetを確認。初回に既存Forward照明との二重実行を要求しない|
|DF4 制作Job／所有保存／Console|新layout・Geometry／lighting製品・Light／Cube／Shadow・現在値・方式のowned closure、Cache依存／ABI、局所Catalog、候補交換、Console／SDK Capture／Inspect。DF1以降へ段階的に接続|元Cook参照なし別Runner復元、失敗候補の旧Plan／warm History／Revision保持、Resize／Reload／Runner再起動後の再接続・資源回収。宣言field→Material Node→Shader製品→実attachment→lighting→GPU時間を追える|
|DF5 制作課題／品質／1080p計測|最小Deferred、packing変更、独自照明追加、誤接続修正、保存再開の公開例と少数pilot。固定Scene／Cameraと独立参照、GPU時間／容量・実Presentを計測。DF3／DF4|対応範囲のForward対照と独立BRDF／field参照が事前許容差内。通常画像転送0、実1080p Present・Pass時間・GPU資源回収を確認。LLM成功率／修正回数／操作数／完成時間を別途記録。速度向上や安定60FPSは実測で判断|

DF1は照明を除いたG-buffer producer、DF2はその読者、DF3／DF4は通常制作の一巡として小さく受け入れる。DF4の保存・診断の設計はDF0から行い、実装は追加される各Resource／Passに追随する。必要な主要経路が通れば次へ進み、毎段階で全旧機能・全Targetの正式受入を繰り返さない。

### 10.4 制作・診断・予算の受入

最小公開例は「共通Scene／Surface→作者指定G-buffer→作者指定lighting→独自Color Pass→既存Post／Present」をC#だけで完結させる。便利なDeferredテンプレートと、同じ出力を公開Raster／Resource／Shaderから組む例を並べる。以後の照明項やpacking変更に、エンジン固定Pass列・Shader文字列・Sample分岐の編集を要求しない。

LLMのpilotには、新規構築、Normal／Roughnessのpacking変更、Direct＋IBL＋Emissionへの独自項追加、整数IDを色として読む／別Viewを結ぶ／未対応LightingRadianceを移す故障修正、保存・再開を含める。成功・失敗・timeoutを含めて7節の指標を使い、評価Agentが検証器やbaselineを書き換える成功は数えない。黒画面はfieldのclear／coverage／数値範囲／lighting入力と接続経路から調べられるようにする。

Catalog v9の全体はLF込み32,608 bytesで32KiBに近いため、Deferredの詳細を全件返信へ詰め込まない。既存の局所取得を使い、layout／field／Pass／Capabilityを選択取得する版付き情報へ整理する。未対応はAPI名を推測させず、Stage／期待型／形式／要求能力／対象ID／原因Node／修正入口を返す。Captureは必要なattachment／channel／ROIだけを容量内で取得し、通常表示へ全G-buffer readbackを加えない。

Image／G-buffer／HDR／History／既存Bufferを分けてbyte数と寿命を記録し、全体のGPU memory予算も持つ。例えばRGBA32F×3＋uint ID＋4byte Depthという参考layoutは56 bytes／pixel、1920×1080で約110.7MiBの論理量になる。これは提案layoutの算術値で、native allocation／tile圧縮／帯域の実測や採用決定ではない。既存64MiB等の数値Buffer予算を総VRAM予算と見なしたり、silentに上限を広げたりしない。形式圧縮やtransient aliasの効果は別計測とする。

所有保存の512KiB、製品・wireの既存予算は維持し、新Shader／layout／bindingを含むpayloadを早期に見積もる。超過時は依存共有・可逆encodingや作者の明示構成変更を選び、Pass／属性の暗黙削除をしない。保存するのは宣言・製品・現在値であり、G-buffer pixelsをSimulation checkpointへ追加しない。別Rendererでは再描画し、GPU Historyは既存cold契約を守る。

Plan／Material Package／owned保存／ABIの新契約は版を明示し、既存schemaの読込を維持する。旧Runtimeが未知のDeferred kind／layout／ABIを受理してForwardへ化けることはなく、具体的に拒否する。GPU時間・実allocation・性能counterで得た帯域と、論理byteから見積もった転送量は別の観測として記録する。

### 10.5 初回後の発展と他工程との関係

初回後は、compact format／Normal encodingと精度、total memory・bandwidth削減、Tiled／Clustered Light listとoverflow、明示Hybrid Forward／透明、MSAA resolve、複数View／XR、skin／deformer、追加Closure／Decal／layerを、それぞれ必要な公開契約と実測へ接続する。これらを最小Deferredの完成条件へ一括で入れない。低機能／mobile向けForwardは維持し、WindowsのDeferred成功をQuest等の実機受入に読み替えない。

Cascade ShadowはDF2から再利用する照明資源の拡張であり、DF0／DF1の必須先行ではない。Lightmap／静的Probe GIやVolumeへDeferredを一律に要求しない。一般Raster／Image／typed照明を共有能力として足すことで、Deferred以外の方式へも接続できる設計を保つ。

### 10.6 DF0／限定DF1の実装現在地

2026-10-05の「ロードマップに加えたら、出来るところまで実装せよ」により、[公開Surface Raster／G-buffer v1](../spec/deferred-gbuffer-v1.md)を追加した。[実行結果と残務](deferred-gbuffer-progress.md)を参照する。これはDF0とDF1の実用的な最初の範囲であり、DF1全体やDeferred描画全体の完成ではない。

共通SurfaceからBaseColor／Metallic／World Normal／作者Roughness／Emission／Coverageを、作者指定の名前とchannel配置のRGBA32F attachmentへ出す。別uint IDとsampled Depth、実Device形式query、所有Package／layout、実Vulkan Raster／shader-read barrier、GPU-only Draw、保持画像のROI read、値変更と旧Forward共存を接続した。Surface内の任意LightingRadiance／Light／Cube／Shadowを具体拒否し、照明を黙って削除しない。

C#制作例、`shader gbuffer build`／`inspect`、field→Surface Node／Source・製品の局所診断、所有Package／Material Binding／Textureからの別PID再描画を用意した。Catalog v9の全件返信と旧DPV／ColorPlanは変更していない。GPU pixelsやScene／Simulation Snapshotを新Packageへ保存しない。

**この時点の次工程はDF1読者側とDF2の縦切りだった（10.7で初回実装を追加）。** attachmentを読む型付きGPU Binding、描いたView／frameに一致する位置復元、Color／Compute用Light／Cube／Shadow ABI、Forward色なしの独立HDR出力を揃える。まず公開C#でG-buffer→独自Lighting→HDRが実GPUに出ることを確認し、その後DF3のPost／PresentとDF4の制作Job・owned全構成／Consoleへ接続する。任意Raster state／format、compact packing精度、1080p性能、LLM制作pilotは別の残務として維持する。

### 10.7 DF1読者側／DF2の実装現在地

継続依頼で[独立HDR照明](deferred-lighting-progress.md)を追加した。`RenderGBufferLightingBuilder`とIR14／専用Compute ABIから、同pixel Surface／Depth／exact Identity、保存CameraによるWorld Position・Surface→Eye方向、共通BRDF／最大16 Light／Cube IBL／1Directional Shadowを接続する。`Build`は作者の式をそのまま実行し、`BuildRadiance`は明示recipeでEmissionを一度加える。背景ではGraphを呼ばずblack／alpha1。作者指定packingをdecodeし、独自Native式も公開契約から実GPUへ出せる。

Windows両Runtime各141検査・CLI各5ケース、独立参照／別packing同値／現在値変更／失敗保持／所有製品・Light／Cube bindingの別PID再描画／正常GPU回収を確認した。通常Draw画像転送0、Uniform／Light変更の再Cook・native新規0。これは単Viewの限定producer／reader経路であり、旧ColorPlanをDeferredへ変更したものではない。固定Renderer製品・fixture Sceneを使う別PID検査をDPV全構成closureへ数えない。

**次はDF3の独立HDR→作者Color Pass／既存Post／UI／Presentと、DF4の制作Job・owned保存を接続する。** 初回は照明前Geometryと独立照明を選択できる通常制作経路を作り、Forward照明を二重に実行しない。引き続きG-buffer guideをAO／SSR／Motion／Historyへ明示接続し、同じView／frame／Resetを検査する。失敗候補の旧warm・Revision保持、全製品／現在Bindingの所有保存・別Runner再描画、Console／SDK・Resize／Reloadの再接続を段階的に確認する。

任意Raster／形式、compact packing／bandwidth、Clustered／Hybrid／透明／MSAA／複数View、1080p実Present・性能、他Target、制作pilotと正式受入は別残務。S4のCascade／GI／Volume等の計画も保持し、今回のlimited DF2を全機能の完成へ読み替えない。

### 10.8 DF3／DF4初回の実装現在地

継続依頼で[公開Deferred Pipeline v1](../spec/deferred-pipeline-v1.md)を追加した。`RenderAuthoringComposer.Deferred`は共通Surfaceと登録済みMaterialのG-buffer製品、作者のlighting製品・現在Bindingを自動Cookして、公開`RenderTargetCompositionBuilder.Deferred`と同じ実行計画へ接続する。作者が選ぶchannel配置・lighting式・Color Pass／数値Compute／Copy／Color・数値Historyを保ち、`WindowsDeferred`／`deferred-surface-v1`の明示選択からBloom／Tone／FXAA／UI／出力へ進む。旧Forward Color／legacy Shadow／HDR extractを二重実行しない。

ColorPlan10／Composition v3、所有DPV5（logical PayloadVersion4）を追加し、旧schema／ABI／DPV1〜4読込を維持した。Geometry／Lighting／fixed UI・effects製品、layout、現在Light／Cube／ShadowとMaterial／Post／Lighting値、独自Pass／History宣言を閉じた保存へ含める。元Cook参照・Compilerなしで別PID再描画でき、GPU Historyはcoldから再蓄積する。Scene／Camera／SimulationとGPU pixelsは保存対象を分ける。Uniform／Light値変更の不要な再Cook・native新規を避け、static資源・構造変更は候補交換、失敗時は旧Renderer／Revision／warm Historyを保持する。

Dedicated MemoryBudgetは既定64MiB／最大256MiBでG-buffer＋HDR＋own Light／Cube／Shadow等の論理量を合算し、Postの既存予算と分ける。通常HDRはPost rootへaliasし、readback／CPU転送／HDR copyを追加しない。`InspectDeferredGeometry`／`InspectDeferredLighting`、field→Node、実Pass／Resource名、必要時ROIを公開し、owned全構成は`render pipeline inspect-deferred`で局所探索できる。Catalog v9の32KiB全件返信を無理に膨らませない。

**今回確認したのはDF3／DF4の最初の縦切りである。** Windows CoreCLR／NativeAOT各68検査、実1920×1080 Present各12回（共有probe各40検査）、owned CLI各2ケース、通常画像readback／CPU転送0を確認した。標準DPV5は44,274 bytes、named Material／Cube構成は84,217 bytes。正常観測fixtureのRenderer Created／Destroyedは各1,908／1,908、Present producer各153／153・consumer各25／25、別PID restore各141／141でlive／allocation0。constructorの容量拒否でteardown観測がnullの経路はこの回収集計へ含めず、静的cleanup確認と分ける。原本・失敗run・検査範囲は[専用進捗](deferred-pipeline-progress.md)を参照する。

実行はG-buffer／lighting／Postの3serial submissionで、GPU timestamp／ExecutedBarrier記録はPost部分だけ。producerも含む全Deferred GPU時間、帯域、1080p性能・長時間の安定60FPSを測定済みとしない。Depth／World Normal・Roughness／exact Identity／Motion・View guide読者は初回具体拒否する。Color／数値Historyの使用は許可するが、G-buffer guide付きAO／SSR／Temporalの接続を完了したものではない。

**次は明示G-buffer guide→既存AO／SSR／Motion等と、Consoleへの接続。** 同じproducerのView／frame／Camera、exact ID／登録世代、前完了frame、cut／Resetを公開Resource契約へ揃え、旧Forward attachmentへ暗黙接続しない。まず現有のAO／SSR／Temporalをゲーム側C#だけで追加できる例とInspectを用意し、その後Console／SDKの候補反映・保存／Capture／Resize／Reload／Runner再起動と正常回収を確認する。compact packing／general Image・Raster／Clustered／Hybrid／透明／MSAA／複数View・XR、他Target、DF5の品質・性能・LLM制作pilot、正式保存点は残る。Cascade／GI／Volume等の既存計画も維持する。

### 10.9 同G-buffer guideからの画面効果・時間方向の接続

[実装記録](deferred-guides-progress.md)と[契約・C#例](../spec/deferred-pipeline-v1.md)を追加した。`RenderDeferredOutputs`の公開Depth／Normal／Roughness／Motion、共通`IRenderScreenOutputs`と`ScreenSpaceEffectsComposition.Source`により、既存の画面効果を同じ制作順序で構築できる。Camera／Scene／所有者と前完了frameを明示し、旧Forwardのattachmentへ黙って接続しない。

任意channel配置は型付きCurrentPixel readerの数値Guide製品で復号し、GPU buffer→imageで既存Normal／Roughness ABIへ渡す。照明のLinearColor規約を数値dataへ適用せず、照明側には引き続き非負RGB／alpha1を要求する。正規Guide recipeのIRとlayoutを検査し、作者の照明結果からSurfaceを偽装しない。Composerの自動Cookとoptional owned GuideのDPV5、現在値の保存・別PID cold復元、失敗候補の旧warm保持へ接続した。旧GuideなしColor-only保存と公開宣言の読込も維持する。

今回の主制作構成はHi-Z3→AO16／SSR16・4→空間filter→4 History→合成→Toneの17ステップ。診断は同Sceneの別小構成へ分け、上限を増やしたり独自Passを黙って落としたりしない。Windows CoreCLR／NativeAOT各128検査、独立Motion／空間／Temporal参照、任意packing同画素、owned497,973bytes／497,927bytesの全bytes一致と別PID復元、実1080p Present各12回・通常画像転送0、正常GPU／NT資源回収を確認した。Catalog v10／Plan10の18項目は32KiB以内。

Guideは32bytes／pixel＋496bytesを専用論理予算へ含める。Guide付きは4serial submissionで、GPU timestamp／barrier記録はPostとGuide copyのみ。1080p producerのpeak native allocationは約1.06GBであり、Dedicated MemoryBudgetや全VRAM使用量と区別する。容量削減・全Deferred性能・品質・長期安定60FPSは未測定。**次はConsole／SDK／必要時Capture／Resize／Reload／Runner再接続。** その他Target・方式・DF5／LLM制作pilotの残務は10.8と上位ロードマップを維持する。

### 10.10 Console／SDK・Reloadと同G-buffer診断

[実装記録](development-deferred-pipeline-progress.md)と[統合契約・C#例](../spec/development-deferred-pipeline-v1.md)を追加した。制作Jobのowned DPV5を既存render-pipeline Asset候補として接続し、ゲームSnapshotのScene／Camera／Material／rigid MotionIdentityからGeometry→作者照明→公開画面効果→Postを実行する。Sample専用のDeferred効果分岐は追加しない。

完全Captureは実G-bufferのDepth／exact IDと最終Colorを読む。History／Motion付きの同じ保持frameへはcopy-onlyで同期し、Geometry／Lighting／Guide／Post／Historyを再advanceしない。旧ShadowDepth planeはlegacy producer不在を示すhost clear-oneであり、作者独立Shadow Mapへ暗黙代替しない。Consoleで実producer／製品hash／layout／View／Revision／native imageを確認でき、旧Material情報と実G-buffer製品を区別する。

WindowsのSample CoreCLR／NativeAOT／SDK v2 CoreCLR各51検査、統合script137検査が成功。現在値・完全Snapshotを所有保存し、2別PIDのcold診断、同じcold蓄積順の表示、Asset Reload／exact Runner再起動、候補拒否時の旧状態・GPU接続保持を確認した。各14実Presentは1080p13回とconsumer1280×720の1回で、producer1920×1080は固定する。通常画像readback／CPU転送0、要求時1080p画像は別artifact、正常producer33／consumer12 Renderer・NT資源の回収を確認した。

**次はDeferred全体のGPU時間・容量の計測と改善。** 4serial submissionと約1.06GBのproducer peakを実測対象にし、Postだけのtimestampを全Deferred時間として扱わない。実Geometryの描画数はdeferred.geometry.drawCallsを参照する。一般動画品質／反射元追跡／skin／deformer／透明／MSAA／複数View、独立Shadow MapのConsole選択・ROI、producerの任意Resize、GPU pixels checkpoint、SDK NativeAOT／他Target、LLM制作pilot／DF5・正式保存点は別の残務として維持する。Cascade／GI／Volume・Clustered／Hybridの長期計画を取り消さない。

### 10.11 全Deferred GPU時間と契約を保つ容量改善

[実装・実測](deferred-performance-and-memory-progress.md)と[計測・容量契約](../spec/deferred-performance-and-memory-v1.md)を追加した。10.10の次工程を実施し、Geometry／Lighting／Guideと全Postを実Pass・SourceDrawRevision・完了Submission・raw Queryへ結び付ける。各submissionのcompletion区間合計と、CPU／Fenceのgapも含むGeometry開始→Post完了spanは別の値で保存する。optional Shadow計測hookは実装したが、今回の代表構成はShadowなし。

未実行ForwardのColor／Depth／IDとlegacy Shadowを1×1のdescriptor互換画像へ縮小し、診断readbackを要求時拡張、mode5のpackedを1uint/pixelにした。作者の実G-buffer／独立照明Shadow／全公開Tensor／8本のHistory bufferを維持する。Windows CoreCLRの通常native資源割当は1,008.61→900.56MiB、108.056MiB（10.713%）減。GPU区間平均は11.095→10.978ms、削減後のPostは10.630msで全GPU区間の96.83%を占める。2秒warmup＋6秒の実1080p PresentはCore60.200／Native60.028回/秒、通常画像転送0。短時間の平均は長期安定60FPSの認証とは分ける。

Direct両Runtime各202検査で16中間Tensor／4 History／Color・Depth・ID・互換Shadowの全bytes一致、Console3測定のraw Query・実Presentと正常GPU／NT回収を確認した。Core同製品before/afterの1080p画像は全bytes一致。Console跨Runtimeの21pixel最大channel差1は既存許容内で、微小差の原因は未特定として記録する。全中間値の保持と253.125MiBの8 Historyが容量の主因として残る。

次の性能・容量改善は、計測結果から次の順で検討する。

1. SSR／AO／空間filterのShaderとbandwidthを実Pass単位で見直す。解像度・march数・品質を暗黙変更せず、同じ公開宣言・診断で比較する。
2. typed numeric GuideのBuffer→sampled image copyを減らせる公開Image／Resource producer契約を設計する。専用内部分岐やSample限定処理で迂回しない。
3. Scalar／少channel／形式指定、明示retained／transient寿命を公開型・Capability・Inspect・保存・診断へ揃え、作者が容量と取得可否を選べるようにする。現在の全Tensor取得契約を壊す隠れたaliasは導入しない。

一般動画品質とLLM制作pilot／DF5、長期安定60、Cascade／GI／Volume、Clustered／Hybrid、他Targetと正式保存点は、それぞれの既存依存に従う別工程として維持する。この時点で後続だったCascade／GI／Volumeの初回能力は次節で追加した。

### 10.12 Cascade → Volume Fog → Scene反射Probe／GI

2026-10-05の継続指示に従い、[実装・主要経路・再現入口](graphics-cascade-fog-probe-progress.md)を追加した。現行のWindows Vulkan／single View／opaque rigidを基礎に、この順で公開能力を進める。

|順|今回の公開制作能力|後続との境界|
|---|---|---|
|1 Cascade|1灯の1〜4独立Depth、Camera距離split／対称blend、Perspective／Orthographic Fit／texel snap、Forward／Deferredのtyped visibility、所有保存・Map別Inspect／GPU時間hook|Camera移動・投影変更は明示再fitと候補交換。per-frame無再確保更新・Point／Spot／接触影・一般品質は後続|
|2 Volume Fog|標準C#でray・Height／Box／任意密度・散乱式を宣言し、8／16 stepの透過／散乱Recordを公開Compute Bufferへ出す。Scene Depth clip→Color合成、Parameter変更・owned復元|初回は影なしsingle scattering。froxel／時間蓄積／多重散乱／light shaft、既存最大17 Pass＋History構成へ追加する容量拡張は後続|
|3 Scene反射Probe／GI|既存6面HDR CaptureからGGX全mipをBakeし、Forward／Deferredの1〜2 local donor、距離fade／overlap／outside、任意AABB projection、specular／diffuse／directの明示合成|静的・shadow-free capture。visibility／一般parallax品質／動的更新／多bounce／Lightmap、独立Probe provenance保存は後続|

API探索は`render-authoring-v12`／20契約。全体32KiB・個別8KiBの既存容量を維持し、FogのRecord／Lightの制約／再Fit／Probeの明示再Bakeを取得できる。効果の固定列やSample専用分岐を足さず、同じShader／Pass／Resource／所有Packageから構成する。

次は公開契約を保って組み合わせの実用性を高める。まず実測する同一SceneでCascade＋Fog＋反射／AO／SSRの候補を作り、必要Pass／Buffer／Context容量とGPU区間を見積もる。現行17 Pass＋Historyを超える構成は明示拒否を維持し、事前仕様と容量・保存・診断の上限を揃えた次Profileとして拡張する。その上で影付きFogの公開Light／Shadow sampling、Shadowを含むProbe capture、投影の値更新・camera移動、Probe provenanceの単独保存と再Bake工程を順に補う。

動的／多bounce GI・一般反射品質は、可視性／scene acceleration／image資源・履歴／Capability／出所Inspectを先に公開する。一般Sceneの品質比較、DF5のLLM制作pilot、長期安定60と他Targetはそれぞれ独立の完了判断を保つ。

### 10.13 最新Cascade構成の全計測と再利用

[追加実測・残課題](deferred-performance-and-memory-progress.md)と[再利用契約v2](../spec/deferred-memory-reuse-v2.md)に従い、同じowned DPV5の3 Cascade（64／96／128角）、Hi-Z／AO／SSR／空間filter／4 History／Toneを測定した。Fog／Probeはこの主構成へ加えていない。Geometry・各Shadow・Lighting・GuideのSource6区間と全21 Postを実Pass ID／raw Query／revision／submissionへ対応付け、map別・Shadow合計・各Pass分布・全spanを保存する。

非zero Historyを16byte seedからGPU内で展開し、Geometry／Lighting／Guide／Shadowの要求時stagingをRenderer所有poolへ共有した。8 History／公開GPU出力をaliasせず、Fence後に独立CPU配列へexportする。1080p warm Reset upload66,355,200→16bytes、診断保持量3MiB、未使用UI73,712bytesの削減を区別する。Direct保持Captureの再描画も修正し、各Runtimeの変更前後全raw値・非advance・失敗候補保持を各314検査で確認した。

3 Console測定1,045frameと正常GPU／共有handle回収を確認。通常の全GPU区間平均はCore10.786ms／Native10.674ms、Core Post10.412ms（96.53%）。SSR raw2.194ms、AO raw1.114ms、AO spatial1.108ms、SSR spatial0.802ms、Guide copy0.635msが次の比較対象となる。実PresentCore54.280／Native56.763回/秒で、通常速度の改善・安定60は確認していない。

総合集計のRuntime間完全hash一致はfailedを保持する。1080pは158pixel・最大channel差29があり、限定cold1frameではCPU逆行列とAO系floatにも微小差があった。これは各Runtime内の容量変更前後一致とは別の残課題であり、許容値変更や品質低下で解消扱いにしない。

次の優先順は、まずRuntime間の座標・逆行列と画像差の原因を限定して修正し、次に同じ品質でSSR／AO／空間filterと外側CPU／RPC／Present時間を短縮する。その後、公開Image producer、Scalar／少channel・数値形式、明示retained／transient寿命をCapability・保存・Inspect・必要時取得へ揃える。作者が容量を選べる基盤の上でCascade＋Fog＋Probeの組み合わせを進め、現行上限は明示拒否を保って次Profileを設計する。長期安定60、一般品質、DF5のLLM制作評価、他Target・正式保存点は別の完了判断を維持する。

### 10.14 座標一致・同品質Sampling・Image・環境の組み合わせ

「では、これらの作業に取り掛かってください」で、10.13の4項目に着手した。[実装と主要結果](render-resources-and-environment-progress.md)、[資源契約](../spec/render-image-resources-v1.md)を参照する。Viewの固定順数値計算、同品質float4 Buffer読取、R32／RG32／RGBA32の公開Image producer、保持／一時寿命、Plan11／Catalog v13と明示Extended Profileを追加した。

新Color-only closureのDPV6は完全な製品を可逆圧縮し、wire512KiB／展開8MiBの既存compressed予算を維持する。旧DPV2と旧Standard上限は変えない。Sessionの候補検査は一時／Image出力を内部で全値確認し、現在値保存はpacking Shaderも所有する。任意Passを削らず、所有／型／format／容量違反を具体的に返す。

同SceneのCascade3／static specular・diffuse Probe／AO16／SSR16＋4／空間filter／4 History／Fog8／Toneは15 authored＋Tone Passと4 Store。公開C#のJobから構成し、所有保存・cold復元・1080p実Presentへ接続する。初回Fogは影なし、Probe Captureはshadow-free静的のまま。Extendedは明示選択し、旧Profileの容量拒否を維持する。

数値・主要経路の結果と、一般品質／速度を分ける。SamplingのCore比較は全値一致とGPU平均の小幅減を確認したが、表示速度改善と安定60は未確認。FrameTransientは契約まででnative aliasは未実装。次は安全な実メモリ再利用・少channel演算／Guide copy削減とCPU／通信／Present連携、続いて影付きFog／Shadow Capture・Projection値更新・Probe provenance保存を進める。DF5／LLM制作pilotと他Targetの受入は維持する。

### 10.15 一時Bufferの実メモリ共有と計測経路

「のこっている残務にとりかかってください」で、[非重複native slotと全finite保持](../spec/render-transient-reuse-v1.md)、[profile writerと試験pipe待ち](../spec/gpu-profile-output-v2.md)を実装した。[主要結果](render-transient-and-profile-progress.md)を参照する。Retained取得とHistoryを維持し、明示FrameTransientだけを3 Graphの寿命で共有する。既存owned fallback・保存／Target再Compileを維持し、作者の論理予算と512KiB／4MiBを変えない。

公開AO／SSR recipeは`IntermediateLifetime`で選べる。両Runtimeの同品質3frameと全123跨Runtime hashが一致し、1080p実割当約31.64MiBを削減した。検査のGPU scan費用でGPU平均は増え、短時間平均約65 Present／秒でも安定60は未認証。profile部品は準備後allocation0、全receiptとFlushを維持する。productionが既に使う非同期pipeと試験pollingを区別する。

次は少channel演算ABI／Guide copy削減と通常Consoleのmetadata／逐次Fence連携を計測する。描画機能は一般Computeの型付きShadow samplingを公開して、影付きFog、Shadowを含むProbe Capture、Projection値更新、Probe provenanceの保存・再Bakeへ進む。新ImageのConsole／Reload統合、長期安定60、一般品質・LLM制作pilot／DF5、他Target・正式保存点は未完として維持する。

### 10.16 少チャネル演算・Guide直読と一般Shadow

「残る優先科目にとりかかってください」で[Buffer形式／Guide直読](../spec/render-packed-buffers-and-guide-v1.md)と[一般ShaderのShadow／影付きFog](../spec/render-generic-shadow-fog-v1.md)へ進んだ。[実装・主要結果・再現](render-packed-guide-shadow-progress.md)を参照する。作者がR32／RG32／RGBA32の実容量を指定でき、取得・Sampling・全finite検査・Cook／Reflection・予算・保存・Inspectを同じ公開契約へ揃える。既定RGBA32、旧製品、AO／Hi-Zの必要成分は維持する。

公開recipeの`GuideStorage=Buffer`はDeferredと同frameのGuideを直接読み、Image読者がない場合だけ専用Imageとcopyを外す。cold／warm／移動の全保持値と最終画像の一致、実1080p割当の約33.75MiB削減を確認した。全GPU平均は減ったが、実Presentの分布改善や長期安定60の認定とは分ける。独自数値recipeの約63.28MiB削減を同じDeferredの差へ合算しない。

一般ShadowはColor／数値Computeへ型付きVisibilityを公開し、既存PCF／Cascade、Scene／宣言hash／producer、全Mapの同期と所有保存を接続する。Fog専用の内部分岐を足さず、作者のmedium callbackで散乱radianceへ掛ける。DeferredはLightingの同じMapを再利用する。IR17／Plan13／Catalog v15と旧Material製品を区別し、既存ProfileとDPV／wire上限を維持する。

次はShadow付きProbe Capture、Projectionの値更新／camera移動、Probe provenanceの単独保存・再Bake。通常Consoleのframe metadata確保・逐次Fence連携、新ResourceのConsole／SDK・Reload、長期安定60、一般品質とLLM制作pilot／DF5、他Target・正式保存点は引き続き個別の受入に残す。

### 10.17 宣言Shadowを含む静的Probe Capture

「つぎよろ」で[Shadow付きCapture契約](../spec/shadow-probe-capture-v1.md)を実装した。[主要結果・再現](shadow-probe-capture-progress.md)を参照する。公開CaptureOptionsの明示opt-inから、既存typed Shadow producerを使う6面HDR→Diffuse／GGX生成→公開Forward／Deferred照明へ接続する。Probe専用の固定Lighting分岐は追加しない。

所有Frameの`WithDirectionalShadowSelectionCamera`で、Raster Viewと宣言Shadowの選択Viewを分ける。通常のCascade照合・既定の拒否・旧影なしhashを維持し、現在Binding・CastShadow・実宣言／選択のprovenanceを検査する。Map／slice外のlitは既存規則であり、全方向のcoverageは作者の宣言で決まる。

Windows両Runtime各173検査、親31＋別PID2 Rendererの正常回収、限定Capture24 raw＋復元Color2ファイルのRuntime間全bytes一致を確認した。既存保存・wire・Catalog予算を維持する。静的Captureの主要数値確認と、一般GI品質・動的更新・長期性能・LLM制作評価は分ける。

次はProjection値更新／Camera移動、その後Probe provenanceの単独保存・再Bake。通常Consoleのmetadata／逐次Fence、新ResourceのConsole／SDK・Reload、1080p／長期安定60、一般品質／DF5、他Target・正式保存点は個別の受入を維持する。

### 10.18 Shadow Projectionの現在値とCamera移動

「Shadow Projectionの値更新とカメラ移動への対応」で[公開現在値契約](../spec/shadow-projection-values-v1.md)を実装した。[主要結果・再現](shadow-projection-values-progress.md)を参照する。標準C#から同じMap構成のVP／split／bias／PCF／blend／選択Cameraを作り、作者がCamera変更→再Fit→Frame Binding更新→expected Revision付きsetterを構成する。追従方式やHistory resetを暗黙固定しない。

Material、Deferred lighting、一般Color／Compute／Fogのmetadataと所有保存を、元製品のまま受理した現在値へ閉じる。失敗時は旧値／出力／warm Historyを保持し、成功時は旧pixelsを新値として取得させない。元所有handleとexact現在hashを区別し、独立producerのtarget別Mapは保持する。Map数／size／ID／Light direction変更は候補交換へ進める。

Windows CoreCLR／NativeAOT各219検査、各21 Renderer（別PID4含む）の正常回収、移動・回転Cameraの独立Depth／Fog／Color／Material参照、4構成owned cold／別PID復元を確認した。更新時のCook／native Created／allocationとMap・Shader handleは変化せず、通常画像転送0。限定20 rawファイルは両Runtime全bytes一致。Catalog v17／21契約、旧保存／wire／Profile予算を維持する。

次はProbe provenanceの単独保存と再Bake recipe。Console／SDKの新操作／Preview実統合、1080p更新性能／長期安定60、一般Shadow／GI品質、通常metadata／逐次Fence、新Resource Reload、LLM制作pilot／DF5、他Target・全旧回帰／CI／正式保存点はそれぞれ別の受入として維持する。

### 10.19 静的Probeの独立Assetと明示再Bake

「UEのロードマップに戻って作業を進めて」で[独立SPB1契約](../spec/static-probe-asset-v1.md)を実装した。[主要結果・再現・残務](static-probe-asset-progress.md)を参照する。標準C#の`StaticProbeAsset`から全Cube／recipe／Capture・Shadow出所を保存・復元し、現在Source照合、現在packageからの明示再Bakeへ接続する。新しい固定PassやProbe専用のLighting分岐を加えず、復元したProbeを同じForward／Deferredの公開照明式へ渡す。

Load／InspectはGPUを起動せず、現在Source未照合を明示する。Cube全float bitsと既存Probe／Environment hashを維持し、失敗／cancel時は旧immutable Assetを保持する。独立上限1MiBとDPV512KiBを分け、既存wire／Graph予算は変更しない。Catalog v18／21契約、全UTF8 32,614bytes／個別8KiB未満でSave／Load／stale診断／Rebakeを発見できる。

Windows両Runtime各201検査、Shadowなし／3 Cascadeのreal Capture、全保存bits／bytes、別PIDInspect、Scene／Projection変更後の明示再Bake、Forward／Deferred・owned cold出力一致と各21 Renderer正常回収を確認した。LLM制作成功率／修正回数／時間や一般GI品質の改善を認証したものではない。

次は保存Probe AssetのConsole／SDK変更検出・候補交換・Reload／Runner再接続。その後、Probe配置／複数donor／visibility・parallaxを実Sceneで評価し、品質と更新budgetを公開制作側から選ぶ。動的GI／多bounce／streaming、1080p再Bake性能／長期60、LLM制作pilot／DF5、他Target・全旧回帰／CI／正式保存点は別受入に残す。10.18以前のProbe単独保存を次工程とする記述はその時点の履歴として読む。

### 10.20 Console／SDKのProbe Asset Reload

「つぎよろ」で[TPB1と明示Cube交換](../spec/development-probe-pipeline-v1.md)を追加した。[実装・主要確認・残務](development-probe-pipeline-progress.md)を参照する。作者が組み立てたowned DPV、SPB1の全recipe／出所、使用するCube Bindingへの参照を公開C#のArchiveで所有する。同じ配置・shapeのProbe更新はCookなしで接続したCubeだけを変更し、Shader／Pass／Resource／History宣言を保持する。配置等の変更は公開宣言から再Buildする。

Consoleの通常`Apply Probe`から明示再読込し、候補失敗時には旧Snapshot／warm History／共有表示を保つ。同一Probeのno-opは元Archiveの全bytesを保ち、通信やEpochを更新しない。完全Snapshot、別PIDcold復元、Runner再起動とGPU共有再接続へ接続する。旧DPV EncodingVersion1とAsset／wire予算を維持し、TPB全体512KiBを上げない。Catalog v19から制作と診断を発見できる。

次はProbe配置、複数donor、visibility／parallaxの実Scene品質とBake／更新budget。自動watcher／自動Bake、動的GI／多bounce／streaming、1080p再Bake性能／長期60、LLM制作pilot／DF5、他Target・全旧回帰／CI／正式保存点は別受入として維持する。10.19以前のConsole Probe Reloadを次とする記述は各時点の履歴として読む。

### 10.21 作者coverageとBake／更新budget

「つぎよろしく」で[型付きcoverageとGPUなし見積もり契約](../spec/static-probe-quality-budget-v1.md)を追加した。[主要結果と残務](static-probe-quality-progress.md)を参照する。既存1〜2donor・sphere混合・Box parallaxの上に、作者が部屋や戸口の寄与を公開Shader式で組み立てる入口を置く。Diffuse／SpecularのForward／Deferredに共通のcallbackを使い、重みの合計とradianceの両方へ反映する。省略時は旧IRを保持し、実GPUの不正factorは候補拒否と旧warm保持へ接続する。

CaptureOptionsからHDR tensor量、Cube logical bytes、現在のCPU積分iteration、SPB保存bytesを見積もり、作者の明示budgetをGPU作成前に検査する。Source変更はGPUなしでCurrent／RebakeRequiredとして確認し、作者が明示再Bakeする。保存／wire上限を維持し、iterationやtensor量を実時間・総readback・VRAMの予測と呼ばない。

確認は実2室・partition／戸口、金属／非金属、sphere対照、限られた移動ViewとBox有無、owned coldと候補失敗保持を対象とする。作者maskはgeometryからのvisibilityではなく、一般GI品質やLLM制作成功率の改善認証とも分ける。次はgeometry由来のvisibilityを公開Resource／Shader／PassとCapture出所へ接続する方式。動的GI／多bounce／streaming、1080p再Bake／長期60、DF5／他Target・CI／正式保存点は別工程として維持する。

### 10.22 実Depth由来の静的Probe visibility

「実形状に基づく遮蔽判定」で[公開C#契約](../spec/static-probe-visibility-v1.md)を追加した。[主要結果・限界・原本](static-probe-visibility-progress.md)を参照する。現在Sourceのopaque形状をProbe位置から6方向Rasterし、radial first-hit距離を数値CubeとしてSPV1へ保存する。作者はBind／Factorを既存donor callbackへ接続し、Forward／Deferredの照明全体を標準C#から組み立てる。専用の固定照明Passを要求しない。

SPV1のexact Probe association、明示現在Source照合、所有保存／GPUなしInspect、GPU作成前budgetを公開する。Texture上限4を維持し、2 Diffuse donor＋Visibility、または1完全donor＋Visibilityを受理する。owned DPVには実行Cube／式を保持するが、SPV receiptを所有しないTPB1は明示拒否する。限定2室で実triangle参照、壁／戸口、移動後の再Bake、cold復元、GPU拒否時旧warm保持を両Runtimeで確認した。

次はProbe＋SPVの所有・候補交換をConsole／SDKのatomic Reloadへ接続する。その後、配置・Capture解像度・axisBiasの一般Scene品質と実更新budgetを評価する。finite angular first-hit近似を任意ray／正確な鏡面交差・動的GI／多bounceの完成としない。1080p再Bake／長期60、DF5／他Target／CI／正式保存点は別工程。10.21以前のgeometry visibilityを次とする記述は各時点の履歴として読む。

### 10.23 Console／SDKのProbe＋遮蔽Asset更新

「ConsoleでProbeと遮蔽Assetをまとめて更新する統合」で[公開TPB2契約](../spec/development-probe-visibility-v1.md)を追加した。[主要確認・原本・残務](development-probe-visibility-progress.md)を参照する。標準C#の4引数Createがowned DPV、SPB1、SPV1と明示Cube経路を所有し、2引数WithProbeが同配置・Capture条件のpairをCookなしで交換する。公開Factorの宣言と保存recipeを照合し、異なるpath／未使用receipt／古い組合せを具体的に拒否する。旧DPV／TPB1と保存／Texture／wire上限を維持する。

ConsoleのProbe／Visibility fileを一つのApply操作へ接続した。同pairは通信なしno-op、両file検査と新Archive作成の後だけ一つのAsset transactionを送る。不正候補では旧Snapshot／frame／warm History／Epoch／共有接続を保持する。EncodingVersion3に全SPV recipe／出所を所有し、完全Save／別PIDcold復元／Runner再起動に元fileやCapture sourceを要求しない。InspectはSource未照合を明示する。

次は一般SceneのProbe配置・角度解像度・axisBias／parallaxと実更新budget。今回の固定Bake pairと作者が指定したreceiver写像による表示確認を、GravityGateのCapture品質や一般GI品質の証明とは扱わない。自動Bake／scheduler、動的GI／多bounce／streaming、1080p再Bake／長期60、LLM制作pilot／DF5、他Target／全旧回帰／CI／正式保存点は別工程。10.22以前のSPV atomic Console Reloadを次とする記述は各時点の履歴として読む。

### 10.24 実Sceneの配置・遮蔽品質・pair更新予算

「一般SceneでのProbe配置・遮蔽品質と更新予算の調整」で[公開C#契約](../spec/static-probe-scene-tuning-v1.md)を追加した。[主要結果・費用・限界](static-probe-scene-tuning-progress.md)を参照する。ゲーム作者は同じ公開SceneからCPUのtriangle clearanceとnear clip警告を取得し、SPB／SPVの個別・合計費用をGPUなしで確認する。全予算を通した明示Bakeは二つのimmutable Assetを返し、Validation／Radiance／Visibility／Totalの実wallを観測できる。Material Programの事前検査は影の有無に依存しない。

斜め壁・細い柱・狭い戸口と同じ床／壁receiverで、C16／32、壁近傍配置、bias0／.02／.2、実door移動の再Bakeを比較した。作者がWorldPositionを別領域へ写像することを要求せず、Deferredの照明全体を既存公開coverageから組み立てる。安全位置C32／bias .02をこのSceneの出発点とし、残る誤遮蔽と大biasの光漏れを記録する。2 Diffuse＋2 Visibilityの既存cap4とowned TPB2 cold、旧Asset保持、通常転送0を確認。両Runtime各95検査、pair一組のwall約.68〜.77秒は同期更新の観測であり、全Scene品質やframe内更新の保証ではない。

次はHDR／DepthのCapture共有と積分重複削減、その後にConsoleの配置・Capture条件の再authoring／診断、実Sceneの反射方向・parallax品質へ進む。自動配置／scheduler、動的GI／多bounce／streaming、1080p再Bake／長期60、LLM制作pilot／他Target・正式保存点は別工程。10.23以前の一般Scene配置／実更新budgetを次とする記述は各時点の履歴として読む。

### 10.25 Probeと遮蔽のCapture共有・積分重複削減

「次の工程にうつってください」で[共有Capture契約](../spec/static-probe-shared-capture-v1.md)を実装した。[主要結果・測定・残務](static-probe-shared-capture-progress.md)を参照する。同じ公開pair Bakeから一つのprivate Source／Rendererの6面HDRとDepthを使い、Specular生成のDiffuse積分を一回へ削減する。Shader、Cube演算、出所hash、SPB1／SPV1の全保存bytesと既存予算を維持する。

実Captureは12→6面、Rendererは2→1。個別consumerの見積もり和はLogicalCaptureFaces/Pixelsへ分け、CaptureTeardownとCapture／Convolution wallを公開する。通常の制作は既存Bake入口のままで、LLMはCatalog v24の既存2 Probe契約から実作業量と観測を発見できる。standalone VisibilityにはHDR readbackを追加しない。

Windows両Runtime各139検査、変更前後の100 payload hash一致、各19 Rendererの正常回収を確認した。同じprocess内のDiffuse-only／3 Cascade対照では更新wallが約半分になったが、依然として数百msの同期Bakeである。全Scene性能、frame内更新や60FPSの保証とは分ける。

次はConsoleの配置・Capture条件を公開再authoringへつなぎ、clearance警告、事前budget、実更新wallをpreviewへ表示する。その後、反射方向／parallaxの実品質を比較する。自動scheduler、動的GI／多bounce／streaming、1080p再Bake／長期60、LLM制作pilot／他Target・正式保存点は別工程。10.24以前のCapture共有・積分削減を次とする記述は各時点の履歴として読む。

### 10.26 ConsoleのProbe配置・Capture条件と作者C#再authoring

「次はConsoleでのProbe配置・Capture条件変更と診断表」で[公開制作・操作契約](../spec/development-probe-authoring-v1.md)を実装した。[主要結果・実測・原本](development-probe-authoring-progress.md)を参照する。`IStaticProbePipelineAuthor`が明示Capture Sourceと完全な照明式を標準C#で返し、`StaticProbeAuthoringJob.Inspect/Bake`から配置・予算診断→共有6面Capture→SPB＋SPV→照明限定Cook→所有TPB2へ進む。固定SampleのLighting分岐を通常制作へ要求しない。

Consoleの位置／半径／Capture・Diffuse・Specular size／Samples／near/farから同じ公開Requestを作り、診断欄にclearance・near警告、個別／合計budget、実work・wall、旧receipt／新候補のSource照合、位置付きC#エラーを示す。workerで処理し、一つの既存Asset transactionで採用する。Geometry・Guide・独自Pass・History・資源・Profile・他Asset／Bindingを保持し、失敗時は旧warm、新Rendererはcold Historyを使う。

初回は単一Deferred Targetの一donor。CoreCLR ConsoleでSample CoreCLR／NativeAOT RunnerとSDK2 CoreCLR各26検査、helper各35検査、各10 Runner Renderer／2 Capture／4 consumerの正常回収と13実1080p Present、通常画像転送0を確認。完全保存、別PIDcold、exact Restartの再表示を確認した。Source照合は作者が提供したCapture Sourceについてだけの証明で、実Runner Sceneを推測しない。実操作全体は約1.6〜4.5秒で、同期更新の費用と60FPSを分ける。

次はCamera・roughness・receiverを変えた実形状対照で反射方向／Box parallax品質を評価する。複数Target／Material再authoring、Console watcher、自動配置／scheduler、動的GI／多bounce／streaming、LLM制作評価／長期60／他Target・正式保存点は別工程。10.25以前のConsole配置・Capture条件と診断を次とする記述は履歴として読む。

### 10.27 反射方向・Box parallaxの実形状品質

[公開方向契約](../spec/static-probe-reflection-quality-v1.md)と[実測・残務](static-probe-reflection-quality-progress.md)を追加した。作者が`MaterialSpecularProbe.SampleDirection`を同じtyped C#から取得し、Cube recipeや一般診断へ接続する。Capture／Cube／重み・BRDFは既存公開APIで明示構成でき、固定Shader文字列やSample分岐の編集を通常制作へ要求しない。

独立した鏡像Camera／実triangle first-hitで2Sceneの36 Forward viewと1 Deferred方向を比較した。AABBにBox補正は有効、不規則Sceneは平均を改善するが非AABB形状／隠れたhit／missを解決しない。CoreCLR／NativeAOTの方向13条件は基準内、代表owned coldのHDR／RGBA一致・各21 Renderer正常回収・通常Draw画像転送0。HDR2条件が元の基準0.006を超えるため全GPU照合はfailedを保持する。品質観測と数値受入を分け、参照fitや基準拡大で成功扱いしない。

次の優先順は、残るHDR差のsampler／BRDF／補間の限定切り分け、重要な反射先を見られるdonor／coverageの比較、斜め法線・Box内外／境界と必要な非AABB補正・明示fallbackである。receiver visibilityを反射hit visibilityの保証にせず、一枚のCubeに無い情報を補正だけで取得できるとは扱わない。動的／多bounce／streaming、1080p・長期60、他Target、LLM制作評価、正式保存点は別受入とする。

### 10.28 Probe色差分解と反射先の配置・遮蔽

[制作契約・C#例](../spec/probe-colour-and-reflection-placement-v1.md)と[実測・原本](probe-colour-and-reflection-placement-progress.md)を追加した。`StaticProbeReflectionPlacement.Inspect`へ作者が重要receiver位置／法線／viewと候補CaptureOptionsを渡し、実triangle first-hit、Probeからreceiver／実hitへの別可視性、範囲／influence、Box誤差、clearance／pair予算をGPUなしで取得する。`MaterialSpecularProbe.ProjectedPosition`のtyped Position／Validを既存SPV contextへ接続し、receiver gate／Box出口gate／領域mask／outsideRadianceを公開C#で構成する。既存Radianceの既定を変えない。

色部品の14 GPU rawは両Runtimeで全bytes一致。GPU Cube×BRDF×重みは通常HDRに全点一致し、主差はsamplingへ局在する。別rampのmip mix値0.3984375とUV差を観測したが、実Deviceのprecision8／8だけでは全残差を証明できない。旧基準0.006とfailed2条件を維持する。

同Workshopの117hit／31miss、明示配置のhidden hit27→11、2候補union117は計画上限として記録する。有限C32 SPVの実対策では、2配置→Box gateで隠れ重み約92.26%減、正常donor拒否22→92／hit無donor6→38。作者が代償を見て選ぶ。各Runtimeの色39／配置88検査、全新10 HDR条件・owned cold・通常readback0／正常回収を確認。実GPUは今回Forwardで、Deferred builderを全Deferred品質確認へ広げない。Catalog v27／21契約／32,733bytes、SPB／SPV／TPB2予算を維持する。

次は重要hitがない領域を公開Depth補正・部屋別donor・SSR等の明示fallbackで比較し、斜め法線／Box境界と必要なConsole制作接続へ進む。Box gateを一律に強めて暗化を品質改善としない。一般GI・動的／多bounce／streaming、1080p・長期60、他GPU／Target、LLM制作評価、全旧回帰／CI／正式保存点は別受入。

### 10.29 非AABB形状のDepth補正と明示fallback

[制作契約・C#例](../spec/probe-depth-parallax-v1.md)と[実測・原本・残務](probe-depth-parallax-progress.md)を追加した。保存済みSPVの既存Factorからtyped Position／Direction／Hit／Distance／BracketWidthを生成し、Forward／Deferredの作者C#へ公開する。donor方向callbackが既存Box方向と未補正rayを受け、coverageとは独立して実Cube samplingを組み立てる。固定Shader文字列やSample分岐を通常制作へ要求しない。

同じC32／Specular8のeast／north pairで117実hit／31miss、4HDR構成×2Cameraを比較した。2Camera合算のDepth＋Boxはnorth平均5.325°→3.526°／p95 45.618°→19.871°、east平均3.598°→4.917°。未補正ray fallbackは両donorで悪化し、outsideは見落とした実hit6／15を失う。隠れdonor14・平均隠れ重みは減らず、実hitのdonor無しはoutsideで6→10。northもCamera1では平均0.958°→4.684°と悪化する。first-hit shellの補正Hitを実形状交差や遮蔽の保証にせず、明示選択を維持する。

両Runtime各105検査と正常回収、単一donor TPB2 334,824bytesのcold全値一致、通常Draw readback0を確認。2donor DPV 398,721bytesは受理するが、TPB2は既存512KiBで明示拒否し容量課題として残す。Catalog v28／21契約32,766bytes。実GPU品質はForwardで、Deferredは式生成を確認した範囲である。旧HDR2条件failed・0.006基準は維持する。

次はfull Sceneで公開SSRとProbeの明示合成・confidence／fallbackを比較し、斜め法線・Box境界とdonor選択を評価する。2donor保存の表現共有化・容量削減、必要なConsole接続、全Deferred品質、動的GI／多bounce／streaming、1080p・長期60、他Target・LLM制作評価・全旧回帰／CI／正式保存点は別工程。10.28以前の非AABB補正・fallback比較を次とする記述は履歴として読む。

### 10.30 実SceneのSSR＋Probe合成とfallback比較

[公開C#契約](../spec/screen-probe-hybrid-v1.md)の`ScreenReflectionComposition.SpecularWeight/BlendShaded`から、SSR入射HDRへreceiver応答を一度掛け、既にshadingしたProbe反射と明示weightで交換する。Confidenceは作者が指定し、missはfallbackへ戻す。LinearColor・owner・hidden非finite値を検査し、固定Pipelineの変更や二重加算を制作条件にしない。独立SSR／診断Buffer／Color Passを同じJob・保存・候補交換へ接続する。

[実測・原本](screen-probe-hybrid-progress.md)の9instanceの実Room、純反射metal床、同Sceneの一回Bakeで4方式×2Cameraを比較した。疎ROIの実hit25点で、Probe-only→hard／confidenceのMAEはCamera0 0.244543→0.202947／0.222026、Camera1 0.002733→0.001053／0.002185。offscreen1点はProbeへ戻る。hidden0点、SSRの縞・黒miss、Probeのにじみを残し、一般反射品質を完成扱いにしない。

Windows CoreCLRの13主要確認、通常画像readback0、不正候補旧pixels保持、190,434bytesのDPV cold RGBA一致、観測7 Renderer1,255／1,255・live0／allocation0。Catalog v29／21契約／32,743bytes。256×144の通常Draw wall平均3.3942ms、Capture Post GPU平均0.44846msはDeferred sourceを除外し、全GPU／実Present／1080p60の証明ではない。

次は同じ公開構成でhit精度・薄面／画面端、roughness filter／Temporalと重要反射先の代表品質を改善し、必要な制作操作へ接続する。2donor完全保存容量は今の必須工程から外す。一般材質の反射項分離、Console新合成操作、全Deferred品質、動的GI／多bounce／streaming、1080p・他Target／LLM制作評価／全旧回帰／CI／正式保存点は別工程。

### 10.31 SSR hit精度・反射先filter・Temporal

[公開C#・CLI](../spec/screen-reflection-quality-v1.md)のProjected Traceとreflection-only recipeを追加した。Raw→source-aware 3×3→receiver／source検査付きTemporalを公開Shader／Pass／Resource／最大4 Historyで組み立て、中間handle・実Pass／typed Parameterを取得する。材質応答・Probe fallbackは同じ作者Color合成に残し、旧加算／旧Traceを変更しない。

[代表結果・原本](screen-reflection-quality-progress.md)の同RoomでCamera0 hit3,036→7,646、疎ROI MAE0.194381→0.126604を観測した。旧16step対新32stepのため方式単独／同予算の証明ではない。限定jitter変化は新追跡0.001306→filter0.001178→Temporal0.000679。Camera0瞬時MAEはTemporalで少し悪化し、縞・missは残る。source再登録1,555画素の旧色拒否、Camera移動／cut、owned cold、typed値更新・不正値旧状態保持、通常readback0と正常回収をCoreCLR26確認で通した。Catalog v30／21契約32,761bytes、DPV495,196bytes。

次はhit情報共有／source登録検査の費用削減、薄面・画面端・Depth不連続の代表対照、roughness依存GGX filterと反射点Motion／lighting変化検査を優先する。hit-sourceは小解像度でもPost平均1.776msで支配的。1080p性能、一般材質の反射項分離、必要なConsole制作接続へ段階的に進む。2donor完全保存容量は延期を維持し、他Target・LLM制作評価・全旧回帰／CI／正式保存点は別工程。10.30以前のhit精度・filter／Temporalを未着手とする記述は各時点の履歴として読む。

### 10.32 反射先検査の共有hitとTrace負荷削減

[公開C#・CLI](../spec/screen-reflection-hit-sharing-v1.md)のhit recordとShareHitInformationを追加し、一つのCompute TraceをRaw色取得と完全なsource Motion検査へ共有する。作者はPlan.HitsをInspectし、Passes["hits"]のtyped Parameterを一度更新する。旧Trace／ABI／DPV schemaと明示共有false経路を維持する。

[代表比較・原本](screen-reflection-source-performance-progress.md)は凍結旧owned対同Room256×144。11frameのjitter／Camera移動／source再登録／cutと測定後で全共通f32／RGBA一致、CoreCLR20確認・正常回収。Trace＋source GPU中央値0.793600→0.654848ms（約17.5%減）、通常Draw wall中央値1.868550→1.670650ms。全Post平均は新側外れ値で悪化し、一律高速化とはしない。native peak589,744bytes増、DPV69,531bytes減、Catalog v31／21契約32,759bytes。

次はhit Bufferの寿命／容量と費用、薄面・画面端・Depth不連続／zero-distanceの代表品質、roughness依存GGX filter、反射点Motion／lighting変化を進める。1080p全GPU性能、必要なConsole制作接続・一般材質分離は別工程。2donor完全保存容量の延期、他Target・LLM制作評価・全旧回帰／CI／正式保存点の区別を維持する。10.31以前の共有hit・Trace重複削減を未着手とする記述は履歴として読む。


### 10.33 一般材質の照明成分とSpecularだけの交換

[公開C#・CLI](../spec/surface-lighting-authoring-v1.md)のShaderLightingTerms／SurfaceLightingCompositionからEmission、直接光全体、間接Diffuse、間接Specularを組む。Composer.Deferredの作者が選ぶ最大4出力を同じG-bufferへ接続し、RenderDeferredOutputs.Lightingの所有handleを通常Color／Computeで読む。便利な固定成分列をエンジンへ追加せず、任意の公開式をGPU実行・検査・保存へ接続した。

[原本・制限](surface-lighting-authoring-progress.md)のmixed metal／dielectric、直接光・発光・Probe付きRoomで2Cameraを確認。Base＋Probeはmainの全RGBと一致し、SSR交換の独立参照差は最大1.1920929e-7。Windows CoreCLR20主要確認、owned cold、未使用nonfinite候補の旧Revision／RGBA保持、通常画像転送0、4 Renderer1,071／1,071・live0／allocation0。DPV211,310bytes。追加出力のLight／Cubeは独立所有、Shadowは具体拒否し、main値setterや既存Probe Reloadの自動伝播はない。

代表256×144の通常Draw wall中央値1.3932ms、Capture Post GPU中央値0.26296ms。全GPU／実Present／1080p／長期60や高速化を証明した測定ではない。native peak12,046,448bytes、dedicated論理5,046,176bytes。型付き制作APIを優先し、性能・保存予算をそのまま維持した。

次はroughness依存GGX screen filterの品質／費用、その後に更新予算付きProbe／動的GI。関連成分の一括値変更・Probe Reload、追加出力のShadow共有、一般G-buffer raw／Light・Cube公開、必要なConsole制作操作へ段階的に進む。2 Probe完全保存容量の延期、他Target／NativeAOT／SDK／LLM制作評価／全旧回帰／CI／正式保存点との区別を維持する。


### 10.34 影付き追加出力・照明一括Reload・1080p guide再利用

[公開C#・CLI契約](../spec/surface-lighting-reload-and-memory-v1.md)から、作者が選んだ照明出力へmainのShadow Map共有と独立sampling metadataを接続する。値は全対象を検査して一Fence後に更新し、IR／Cube変更は一候補Reloadする。TPBの明示output pathは既存Probe交換へ含める。GBufferImageはnormal.xyz／roughness.wの同一planeを公開handleから直接読み、既定の任意packing／Buffer guideを維持する。固定Passや推測による成分伝播を制作条件にしない。

[代表確認・計測](surface-lighting-residual-progress.md)のWindows CoreCLR44確認で、影の単一Raster／native Map共有、Projection／Camera変更、guide／hit／RGBA一致、一括値更新のno-Cook／no-allocation、失敗旧画面保持、owned coldと全明示Probe pathを確認した。正常10 Renderer2,990／2,990・live0／allocation0。3追加出力の実1080pは専用237.35MiBで256MiB内、通常画像転送0。短い通常Draw wall中央値9.50ms、初回Capture Post42.08msは範囲を区別し、実Present／長期60や一律高速化を証明しない。

次はroughness依存GGX screen filterの品質／費用、反射点Motion／照明変化の検査、その後に更新予算付きProbe／動的GIへ進む。複数outputを含む配置変更・再Bake、必要なConsole UI／watcher、Cascade GPU代表確認・History付き比較、他Target／NativeAOT／SDK／LLM制作評価／全旧回帰／CI／正式保存点は別工程。2 Probe容量の延期を維持する。10.33以前のShadow出力／一括Reload／guide容量を残務とする記述は初回工程時点の履歴として読む。


### 10.35 Roughness対応GGX screen reflection filter

[公開C#・CLI](../spec/screen-reflection-ggx-v1.md)のReflectionSignalFilter.GgxSample／Ggxを既存recipeへ接続した。作者はFilter=Ggx、8／16 sample、source距離・法線・pixel半径を選び、WithGgxSettingsから範囲検査した値を変更する。GGX NDFと実View方向のSmith重みを型付きで公開し、既存hitの局所平面へgatherする。固定Pass列や新しいray marchを作者の制作条件にしない。拒否方向のconfidenceをProbeへ戻し、Bilateral既定・既存History／owned契約を維持する。

[主要確認・計測](screen-reflection-ggx-progress.md)はWindows CoreCLR API52／代表run27確認（CPU7を含む）。mixed Roomのroughness .02／.4、Camera移動、独立kernel値、Probe明示合成、no-Cook値更新、候補budget失敗保持、owned coldを確認。正常5 Renderer1,478／1,478・live0／allocation0、通常画像転送0。実1080p専用237.34MiB、numeric94.92MiB、全native peak586.37MiB。warm後CaptureのGGX8 GPU1.738ms、Trace11.230ms、2warm+4Draw wall中央値18.377msで60FPS達成とはしない。異なる前工程との速度単独比較をしない。

次は反射点Motion／材質・照明変更とTemporal履歴拒否、その後に更新予算付きProbe／動的GI。曲面／grazing／画面端品質、16sampleのGPU費用・GGX＋Temporal代表比較、SSR Traceの1080p費用、Console制作操作、他Target／NativeAOT／SDK／LLM制作評価／全旧回帰／CI／正式保存点は別工程。2 Probe完全保存容量の延期を維持する。10.34以前のGGX未実装／次工程記述は各時点の履歴として読む。


### 10.36 反射点Motion・受理済み材質／照明変更のTemporal

[公開C#・CLI](../spec/screen-reflection-temporal-v1.md)のRequirePointは中心SSR hitのrigid Motion予測を、旧hitのnearest texel／device depth／exact source ID／world normalと照合する。既存共有hitを4本目のHistoryへ保存し、4 History／8 sampled Resourceと既存予算を維持する。WithTemporalPointSettingsで有限・範囲検査した値を変更し、公開Passの診断・候補交換・owned coldへ接続する。新しい表現の制作に固定内部Pass列の編集を要求しない。

前completed Drawと受理済み材質・Light・作者Uniform・Shadowの署名を比較し、変更の次Drawでappearance-changeによるcold化を行う。既存hashを再利用しTexture／Cube／Mesh全bytesを再走査しない。Camera／World移動はMotionへ残し、同値更新と失敗候補では旧warmを保持する。[主要確認・費用と原本](screen-reflection-temporal-progress.md)を参照する。

次は更新予算付きProbe／動的GIの制作経路へ進む。今回の中心点照合はGGX全footprint・変形Mesh・view依存radianceの不変性を証明しない。局所材質Revision／局所radiance rejection、GGX曲面／normal map／grazing／画面端品質、16sample費用、SSR Traceの1080p費用、Console UI／watcher、他Target／NativeAOT／SDK／LLM制作評価／全旧回帰／CI／正式保存点は別工程。2 Probe完全保存容量の延期を維持する。10.35以前の中心点Motion／材質・照明変更を次とする記述は各時点の履歴として読む。

### 10.37 予算付きProbe更新と動的GI R11の初回

[公開C#・CLI](../spec/dynamic-probe-update-v1.md)のDynamicProbeUpdateJob／EnvironmentLightingBakeSessionから、私有6面Capture、Diffuse／GGX積分、Depth visibilityとFinalizeを分割する。Queueは優先度、開始Tick、同ID最小開始間隔、Job数・合計論理payload上限と排他所有を検査する。soft時間とhard作業数を区別し、native／driver／表示VRAMをpayload上限に含めない。

完全SPB1＋exact SPV1だけをTryApplyProbeUpdateへ渡す。現在Source／Run・Build・Asset・epochとexpected Revisionを検査し、SaveCurrentで最新Light／Uniform／Shadowへrebaseする。全明示Cube pathを所有GPU候補へ交換し、失敗は旧owner／warm／archiveを保持する。成功したHistoryはcoldとなる。固定Pass列やSample分岐を描画制作の条件にしない。

[代表結果・原本](dynamic-probe-update-progress.md)で、公開Deferredの間接Diffuseだけを表示し、直接光・発光・扉geometryの変化を更新する。主照明と独立追加出力へ同じ世代を接続する。R11の単一donor・単一bounceの初回範囲で、多bounce／Lumenの完全品質・大規模streamingとは区別する。

次は同期Setup／面Capture／候補交換のspikeを減らす実行方式と、連続変化時の明示遅延許可／最大age。その後にConsole scheduler／watcherと一般Sceneの漏れ・更新遅延・時間安定性を評価する。2 Probe完全保存容量、1080p長期60、他Target／LLM制作評価／全旧回帰／CIは別工程。

### 10.38 Probe更新の背景準備とidle候補採用

[公開C#・CLI](../spec/dynamic-probe-hitch-v1.md)からCapture・積分・完全Assetの確定と、所有TPBの保存／受理値rebase／GPU候補初期化／全有限性検査を背景へ移す。Source／Revisionを再照合し、検証済みidle候補を採用した後の旧Renderer回収もworkerで行う。同じRendererを複数threadから同時操作せず、process内一つの背景laneと一回用所有ticketを検査する。一般PrepareOwned／TryCommitPreparedも同じ公開契約を使用する。

[代表比較](dynamic-probe-hitch-progress.md)では同じ3Sourceの全SPB／SPV、主・追加HDR／RGBA、TPB bytesが一致した。旧経路採用約363〜590msに対して背景採用0.28〜1.51ms。worker総費用とUI停止を区別し、通常Draw最大36.808ms、1080p／実Present未測定を保持する。失敗は旧warm／Archiveを維持し、Disposeは取消要求、Completionは実回収までを表す。

次は残る通常Draw外れ値の切り分けとConsole scheduler／共有Game Viewの接続。現行handoffはoffscreen Session限定で共有slot／GPU Present／profile中を拒否する。Queueの自動背景統合、連続Source変化の最大age／遅延政策、一般品質・GPU積分・非同期Capture、1080p長期60／他Targetは別工程。2 Probe完全保存容量の延期を維持する。10.37以前の同期spike／並行更新未実装は各時点の履歴として読む。

### 10.39 Probe背景準備のConsole／共有表示と遅延計測

[公開契約](../spec/development-probe-background-v1.md)から最大2私有RendererのPrepare／Take／CommitRetire／Rejectを提供し、標準C#で作者が作ったowned packageを表示と診断へ接続する。ConsoleのProbe Bake／ReauthorはPlayを止めず、metadataだけで準備状況を取得する。Code／Sim／Branch／RenderEpoch／manifest変化を拒否し、最新Tickのfull Capture／wire budget受理後にAssetを交換する。共有consumer終了と全slot releaseのexact ack後に旧producerを背景回収する。生成SDK／NativeAOTは別認証。

[代表結果](development-probe-background-progress.md)ではCache／BelowNormal／1ms休止で背景総費用を短縮したが、通常Drawの16.667ms超は各run6件残った。外れ値は背景初期化と重なるQueueSubmit host呼出しへ局在し、FenceWaitではなかった。小Sceneの最大43.335→30.209msは順序・Cache warmthを含む一回比較で、安定60の受入とは区別する。API探索・所有保存・具体的な失敗診断と旧warm表示保持を維持する。

次は常駐Capture context／Device再利用、既存descriptor部分更新、同期の最終Capture／共有slot確保／consumer再接続の停止を測定して縮める。連続Source変化の最大age／遅延政策、一般Sceneの漏れ・時間安定性とR11品質、1080p長期60／他Target／LLM制作評価は後続。2 Probe完全保存容量の延期を維持する。10.38のConsole未接続は当時の履歴として読む。

### 10.40 Scene変化からの動的GIと明示Source遅延

[公開API](../spec/dynamic-gi-runtime-v1.md)のDynamicGiSourceは作者のdirect/emission-only Sceneを私有検査済みsnapshotに固定し、DynamicGiRuntimeControllerはactive1＋最新Source1を背景Capture／完全世代準備／idle採用／退役回収へ接続する。Source revisionはhint、完全hashは出所の証拠で、同hash通知で未反映要求を消さない。Scene変更時だけSourceを作り、通常Tickごとの全snapshotコピーは追加しない。

既定は最新exact hash。明示AllowSnapshotLagだけが同scope／recipe／identity内で固定Capture開始clockからの最大ageを許し、PrepareとCommit直前で検査する。captured/current hash・revision・ageを分け、旧snapshotをcurrentSourceとして偽らない。code／branch／Scene ID／Run／Build／Asset／epochを検査し、scope変更は取消する。重量参照は取消時に外し、CompletionでGPU回収を観測する。

[Windows代表結果](dynamic-gi-runtime-progress.md)ではAPI54／GPU54検査、照明2倍・赤発光・扉の実変更による間接Diffuseと追加output、strictのlatest-only集約、lag後の最新追従、候補Prepare後のage超過拒否・旧warm保持を確認。通常883 Drawは画像転送0、22正常回収観測は3,230／3,230／live0。48×32 receiverと16px Captureであり、GPU時間未取得・Draw最大38.968msを保持し長期60を認証しない。Cook再実行なし、owned cold RGBA一致、Catalog v39／21契約／32,745bytes。

次はRunner ownerの受理SceneからのSource生成とConsole／staged Asset／共有表示自動接続、常駐Capture／部分Cube交換、一般Sceneの遅延・遮蔽・時間blendへ進む。多Probe／GPU積分／ray／多bounce、1080p長期60／他Target／NativeAOT／SDK／LLM制作評価は別工程。2 Probe完全保存容量の延期を維持し、10.39以前の最大age／runtime更新未実装は各時点の履歴として読む。

### 10.41 受理済みSceneの自動GI・Console共有表示

[公開C#・操作契約](../spec/development-automatic-gi-v1.md)のDynamicGiSceneCapture／DynamicGiCaptureSchedulerから、実Runner ownerの受理済みScene→背景Capture→完全SPB/SPV→staged Asset→1080p共有表示を接続した。作者がObject ID、Material role、Capture製品とMesh依存を宣言し、Tick／表示TPBの自己反映をdirty理由から除外する。影付きhelperや任意表示Uniformの推測転写は行わず、具体的な対応範囲を返す。人間とLLMは同じC#入口・config・Catalog・scalar診断を使う。

[代表結果](development-automatic-gi-progress.md)はWindows CoreCLR Console/GPU30確認、API54確認、変更したsourcegen契約のCoreCLR／NativeAOT roundtrip成功。実gate変更、旧Tick／Present継続、strict staleの旧TPB／warm History保持、exact Restartと1080p再表示、正常資源回収を確認した。Catalog v40／21契約／32,667bytes、Plan15と既存保存・wire上限を維持。作者が公開WithDeferredMemoryBudgetでfixtureの専用予算を明示256MiBへ変更し、64MiB既定／256MiB上限を緩めていない。

短い更新wallは初回約2.82秒／gate約2.28秒、sample間隔最大約720／592msであり安定60FPSではない。次は常駐Capture context／Device再利用と表示切替の待ち削減、その後に一般Sceneの漏れ／遮蔽・連続変化と時間blend、複数Probe／GPU積分／streaming／ray／多bounceへ進む。Native自動GI全GPU／SDK／他Target／長期60／LLM制作評価／全旧回帰／CI／正式保存点、2 Probe完全保存容量は別工程。10.40以前のoffscreen限定／Console未接続は各時点の履歴として読む。

### 10.42 常駐Probe Captureと共有consumerの再利用

[公開C#・所有契約](../spec/resident-probe-capture-v1.md)のDynamicProbeCaptureContextをScheduler／RuntimeControllerの任意引数から選ぶ。同じCapture Package／recipe／identityと宣言資源を持つ完全世代ではRenderer／Deviceを保持し、World・Instance・材質／照明値は現在Draw入力として検査する。依存が変われば明示再初期化し、失敗・取消・poison世代を安全な再利用として返さない。部分Cubeを公開せず、最新Source／Scope／ageの検査と失敗時の旧受理状態保持を継続する。

Captureのidle ticketはworker間で所有移譲し、背景laneは各世代終了時に解放する。取消は非blockingで、外部staged候補も取消してからCompletionによる実GPU回収を観測する。CaptureLifetimeのRetained=trueはlive資源の保持を表す。正常回収の累計には同じDeviceの世代別Snapshotを重ねず、Contextの固有RendererGeneration退役receiptだけを使う。

共有consumerは新slotのPrepare／import、producerの採用、consumerのCommit、旧connectionのexact退役ackへ分け、Device／Surface／Swapchainを維持する。未採用候補は取消して旧接続を保ち、採用後の異常は結果不確定として報告する。Asset受理と接続切替を分け、一般Disconnectで未ackの旧producerを暗黙に回収しない。公開generic providerを使い、特定SampleのShader分岐を制作条件に加えない。

[代表対照と進捗](resident-probe-capture-progress.md)はWindows CoreCLR対照33／再利用34、API54確認passed。Catalog v41／21契約／32,653bytes、Plan15と既存保存・wire上限を維持した。NativeAOT Runner publishと両Runtimeの設定／scalar／新旧ID request roundtripは成功し、Native自動GI全GPUとは分ける。Source staleの旧warm保持、誤旧ID拒否、通常画像転送0、exact Restart、固有ownerの正常回収を確認。714 Source／project／build設定の検証前後変更0を記録した。

Capture3世代はRenderer3→1、再利用2／再初期化0。同Diffuse／Specular／visibilityの計33,600bytes／8,400 float／全36 face-mipは全bits一致で、表示RGBA全画素一致とは分ける。採用sample間隔は560.589／526.834→312.700／293.117ms、新接続Totalは45.730／34.827ms。保持native資源は論理staging予算とは別に測る。

同条件各1runのgate更新全体は2,144.387→3,225.882msへ悪化し、epoch採用前のcandidate準備中に1,409.426msのsample停止が残った。新接続切替区間の停止ではなく、hidden hostのPresent／message pump／pollを含む詳細原因は未分解。全体更新高速化・無hitch・1080p長期60を認証しない。

次はproducer候補Renderer／Deviceの生成、同期の最終Captureと完全frame検査、採用前の候補準備中に残るsample停止を分解して縮める。一般Sceneの漏れ／遮蔽、連続変更の時間blend、複数Probe／GPU積分／streaming／ray／多bounce、Native自動GI全GPU／SDK／他Target／長期60／LLM制作評価／全旧回帰／CI／正式保存点は別工程。2 Probe完全保存容量の延期を維持する。10.41以前の常駐Captureを次とする記述は各時点の履歴として読む。

### 10.43 GI更新の私有CPU準備と同期負荷削減

[公開契約](../spec/gi-update-background-preparation-v1.md)のgeneric opt-in背景providerとRenderer factoryから、完成pairの保存／候補検査・Snapshot／GPU入力生成を私有データで背景処理する。author側C#宣言と同じ完全Assetを使い、workerがSession／Scheduler／accepted cacheを変更する入口を作らない。最新State／Source／age／Scope／CAS・最終GPU Frame・reply上限を維持し、成功時だけtyped decodeを採用する。

owned validatorの全float GPU検査へ接続し、上書きtransientとpacking前の成分も保持する。背景Setで捨てるColor readbackを省く。旧owned製品のvalidator欠落はCPU fallback、不正owned製品は具体拒否。owner／background／IPCはbounded診断で辿れ、通常Drawへ診断readbackを加えない。

[実測](gi-update-hitch-progress.md)のCoreCLR対照／改善は各34確認、finite transient104／packed84確認passed。開始IPC319／171→17／40ms、採用195／205→122／98ms、採用sample286／279→222／161ms。Cube全bits一致・Source stale旧warm・通常転送0・exact Restart・正常回収を確認。Native publishと既存scalar sourcegenは成功、Native自動GI全GPUや追加timing Native wireは別。同条件各1runで、前工程1.4秒を今回対照で再現していないため直接比較しない。

次はfull Snapshotの複製・再検査、reply／audit保存、consumer接続／Present境界の同期負荷を絞る。完全保存・具体診断・候補失敗旧版保持を削らずに進め、producer世代再初期化／Cube資源更新をその後に評価する。無hitch・16.7ms hard予算・長期60、一般GI品質／時間blend・多Probe／GPU積分／ray／多bounce、他Target／SDK／LLM制作評価／全旧回帰／CI／正式保存点は後続。2 Probe完全保存容量の延期を維持する。

### 10.44 同じ物理大気Sourceから空・太陽光・IBL・遠景を制作する

[公開C#契約](../spec/atmosphere-sky-v1.md)の`AtmosphereParameters`／`AtmosphereModel`／`AtmosphereSky`から、metresで検査する球状Rayleigh／Mie単一散乱、任意ozone吸収と地表球の太陽遮蔽を構成する。準備した同じ所有Sky Cubeを背景とDiffuse／Specular IBLへ渡し、直接太陽光には同Sourceのattenuated beam-normal irradianceを使う。Solar diskはIBL Cubeから除外して表示へ別に加える。作者が世界scale・太陽方向・散乱／吸収を明示し、固定Shader列やSample分岐を通常制作の条件にしない。

一般Color／ComputeのHDR Cubeを実GPU・Device／Target検査・Inspect・owned保存へ接続し、IR18／Cube Plan16／対応ABIを使う。旧Cubeなしschema／ABIと既存容量を維持する。遠景は公開同View Depthから8／16 segment、17高度solar knot、reference周辺最大10kmの局所近似でRGB transmissionとscatteringを合成する。CPU準備を通常Tick／Drawで繰り返さない。

[主要確認・原本](atmosphere-sky-progress.md)はWindows CoreCLR CPU92／GPU12 passed。96×64のCPU参照との最大差はS1.30385e-8／T7.15256e-7／合成2.38419e-6。clear背景・alpha保持、156,394bytes owned compiler-free cold exact、失敗旧候補保持、4owner568／568・live0／allocation0、実1080p240frame／通常画像転送0を確認した。Sampleは15Pass、旧数値一枚33,177,600bytes（31.64MiB）の論理削減。全native容量差や長期60は認証していない。

最終Sampleのwarm207frameではSky GPU中央値0.266240ms、Aerial0.435200ms、同frameの合計0.701440ms。producer wall中央値17.5153／p95 20.1844ms、GPU span中央値12.597344／p95 13.295040msで、全frame16.7ms以内とはしない。native peak758,504,344bytes、producer530／530・discovery76／76・consumer23／23とNT／export／processの回収を確認した。最終のground／far／aerial clipを変えたv2と旧v1は同条件速度比較に使わない。

最終Catalog v42／21契約／32,537bytesは`volume.fog`のFog scalar TとAerial RGB T／S、Cube／Capability、Aerial1Pass／追加Bufferなしを明示するmetadata修正。CPU92を再確認し、描画式・GPU原本は変更していない。計測時の32,549bytesとProductは履歴に残す。[実GPU録画GIF](../artifacts/physical-atmosphere/prism-atrium-atmosphere.gif)／[1080p画面PNG](../artifacts/physical-atmosphere/prism-atrium-atmosphere.png)を保存し、録画の明示Capture readbackを通常FPSへ換算しない。

次は必要な品質・費用の条件を分け、multiple scattering、雲／雲影、ground bounce、地形Volume Shadow、view高度／太陽／mediumの動的LUT更新・再Cookを選ぶ。NativeAOT大気全GPU／SDK／他Target、一般品質／長期60、LLM制作評価／全旧回帰／CI／正式保存点は後続。10.43以前の大気／一般Color・Compute Cube未実装は各時点の履歴として読む。GI更新の同期負荷と2 Probe完全保存容量の延期を維持する。

### 10.45 大気の5工程を公開APIへ接続し、GPU費用を次の優先課題にする

[公開契約](../spec/atmosphere-transport-v1.md)から、GPU透過LUT→local isotropic複数散乱／Lambert ground→背景完全世代→Volume Shadow→Box雲を順に追加した。固定Shader列を増やさず、作者の型付きdensity／solar transmission／Shadowを一般Shader／Pass／Resourceへ接続する。既存Uniform handleをRequireParameter<T>で再利用でき、同じ宣言は値更新・Cook・Inspect・owned cold・候補交換へ進む。一般Colorの保存も既存DPV6圧縮fallbackへ接続し、physical512KiB／expanded8MiBとShader／Pass上限を維持する。

CPU189、Lookup29／Transport15／Runtime16／Cloud50（CPU28含む）がpassed。LUT全texel／世界位置solar、MS／groundのenergy、Volume Shadow、雲の全HDR参照、背景完全Sky／sun／IBL世代、失敗旧版保持、compiler-free owned cold、通常画像転送0・native回収を確認した。詳細と失敗原本は[進捗](atmosphere-transport-progress.md)。Catalog v43／21契約／32,682bytes。

作者Sample16Passの1080p GPU描画／1440×810共有Present240回、warm207frameでは大気＋雲GPU中央値16.243712ms、producer33.2229ms。60FPS未達で、旧局所積分からの速度改善とはしない。GPU LUTは毎Draw生成、複数散乱はCPU local isotropic表、Runtimeはstrict latest／CPU背景準備＋同期GPU交換。Cloudは8／16 view step＋4 sun sampleの単一散乱で、cloud-ground shadow／Temporal／joint transportは後続。

次はSky View／Aerial Perspectiveの再利用LUT、低解像度評価＋Depth-aware upsample、GPU実行範囲の絞り込みを公開制作から選べるようにする。続いてdirty依存cache／背景GPU採用と連続Sourceの明示lag／時間blend、雲影／時間filter／空と雲のjoint transportを進める。現行参照経路と完全世代・具体拒否・候補失敗旧版保持を残す。Native全GPU／SDK／他Target／長期60／LLM制作評価／全旧回帰／CIは別受入。GI同期負荷と2 Probe保存容量の延期を維持する。

### 10.46 再利用LUTと低解像度RGB輸送を公開制作から選ぶ

[公開C#・cache契約](../spec/atmosphere-volume-performance-v1.md)の一般Retained `WhenInputsChange` Computeから、Uniform／実View／immutable sample／成功producer generationに基づく再利用を接続した。pending世代は成功Fence後に確定し、Inspect／Reset／Graph no-dispatchとowned coldの再生成へ接続する。ValidはFence完了を示し、finite品質は候補全float検査で別に確認する。失敗候補は旧ownerを保持する。従来EveryFrame／cache無し保存bytesを維持し、cache使用Planのみ17。

作者のAtmosphere5Passは透過表＋実EyeのSky View、毎frame低解像度Aerial S/T＋合成。Cloud3Passも共通 `VolumeTransportAuthoring` の型付き評価callbackから作る。level0..3、NPOT ceil、Depth中心一致、RGB transmissionと4tapのDepth gateを公開する。Shadowは現在frameで評価する。関連値の変更は完全候補を再制作し、複数Passのatomic no-Cook値変更を実装済みとはしない。Sky view表と再利用大気透過表は実装済みだが、独立cloud lighting／Aerial distance 3D LUTは未対応。

[主要確認と実測](atmosphere-volume-performance-progress.md)はCPU68、cache GPU88、precision7／Volume17／Atmosphere18 passed。owned compiler-free cold・不正候補旧版保持、通常画像転送0、24回収観測3,591／3,591・live0／allocation0。Catalog v44／21契約／32,322bytes、既存Shader／Pass／保存上限を維持する。Sampleは既存Extended profileを明示し21Pass、エンジン内部にSample用分岐を足さない。

同Product・固定時刻、各240共有Presentの207 warm frameで、大気＋雲GPU中央値16.502784→4.748288ms（約71.23%減）、producer wall33.4919→21.6126ms（約35.47%減）。producer1920×1080／Swapchain1440×810。60FPSと動画品質は未認証。logical transient4枚をphysical2枚へ共有するが、総native allocationは4,281,248bytes増加する。固定RGB8画面差MAE .05772／255は一般品質合格とはしない。

次は残るhost／GPU主費用を絞り、薄形状・雲輪郭の直接fallback／Temporalと動画Scene品質を比較する。Depth一致tap無しのidentityは背景漏れを抑える代わりに霧／雲が欠ける。続いてdirty CPU表／背景GPU採用待ち・Source lag／時間blend、雲lighting LUT／雲影／joint transport。Native全GPU／SDK／他Target／長期60／LLM制作評価／全旧回帰／CI／正式保存点は別工程。GI同期負荷と2 Probe保存容量の延期を維持する。

### 10.47 CPU準備・輸送二出力・画面データ・共有表示の高速化

[公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)と[結果・測定条件](render-60fps-priority-progress.md)に従い、通常Deferred DrawのCPU準備、S/Tの共通評価、画面効果の読み取り、共有表示の同期を順に削減した。外部の可変Frameは毎Draw隔離・検査し、同じ同期Draw内の私有準備をGeometry／Shadowへ共有する。Meshは私有Vertex／Index全byte比較、InstanceとUniformはGPU payloadの全bits一致で再利用し、作者SHAやobject identityだけを信頼しない。次Drawの公開入力へ私有準備証明を持ち越さず、失敗候補の旧owner保持を維持する。

一般の公開 `BuildComputePair`／`RenderComputeOutputBinding`／`ComputePair` から、二つの名前付きFloat4／Noneを同extent・同lifetimeの別RGBA32F Resourceへ一度のdispatchで出力する。両root／alias／owner／finite検査、Retained cacheの一世代、Inspect／owned coldへ接続し、pair選択時だけIR19／pair ABI／ColorPlan18を使う。単出力の旧4hashと保存bytes、32Native／4096node／8 sampled Resource等の既存上限を維持する。最初の4段階のCatalogはv45／21契約／32,758bytes。

大気・雲のS/Tを一回のraymarchへまとめ、画面効果は既存 `GBufferImage` を借用してguide生成／copyを省く。`ReuseSpatialCenterFetches` は九tapのうち中心tapの値を共有し、重みと加算順を維持する。Postと共有copyは同Submitへまとめ、Source Fenceを残して定常producerの3→2回を確認した。QueueSubmit単独のhost時間はこの比較では未記録。phaseから同frame Fence待ちを除いた残差にもcommand終了やcache処理等を含むため、単独Submit時間としない。

同Product・同Scene・固定時刻の段階別240共有Presentでは、S/Tの大気＋雲GPU中央値4.740096→2.887680ms（約39.08%減）、GBufferImageの全native allocationは68,567,552bytes（約65.39MiB）減。centerはAO／SSR spatialのGPU時間を減らした一方、wall p95とack throughputは悪化した。conditional一括もGPU合計／wall中央値が悪化し、Sampleで無効を維持する。共有Submitはwall中央値約.49%減だがp95／ack throughputは微悪化。異なる段階の数値を一つの前後runとして合算しない。全比較の固定RGB8画像一致、通常画像転送0・正常回収は、一般動画品質や全HDR参照の認証とは分ける。

最初の4段階を終えたv4レシピの動画600共有Presentでは、当時のNoProfile指定のnormal567frameで成功Present ack throughput49.7103FPS、間隔中央値19.9332／p95 23.7317ms。空環境値問題があるためProfiler無効の証明へ使わない。producer1920×1080／Swapchain1440×810のscaled Presentであり、60FPSとphysical scanout／長期安定性は未達・未認証。前工程の固定時刻・profiler付きFPSから動画の改善率を作らない。最終v4のSource／Product証拠と旧v2／v3の互換修正前の測定を区別する。

追加では、構築時に完全検査した私有 `RenderSceneFrame` のtyped内部proofを共有Drawへ接続した。公開 `ToForwardFrameInput()` はfresh copyを返し、外部の可変FrameとBackend Material／View／Motion／Shadow／ownerの検査を維持する。Live最大2件FIFOは直列reply readerと次のproducer Drawを重ね、queued ownerのexact release、Reload／Save／Close前のdrainを維持する。Draw自身のGPU Fence待ちは外していない。

Builderは私有meshとWorld／VP／LightVP／Eye／Orthoのexact一致でinstance変換頂点loopだけを再利用する。mesh／material／shape／Camera／Binding／UIは毎回検査し、完全Frame成功後だけreceiptを採用する。Remove／geometry変更で無効化し、保持は現在instance最大4096件。`RenderSceneBuilder.InspectValidation()` は走査／再利用回数を返す。最終v6はCatalog v46／21契約／実32,763bytesで、pair選択時IR19／Plan18と既存上限は不変。

v5の同Product・各600動画Presentでは、可変入力＋同期48.9922→typed私有入力＋同期52.1592→typed＋FIFO57.2215FPS。Builder比較は別のv6 Productで、両FIFO・各600動画Present、旧検査56.5921→receipt reuse61.1537FPS、入力中央値1.8873→.6440ms。v6 reuseの成功reply host read間隔567件は平均16.3522／中央値15.9836／p95 20.2378ms、188／567が16.67ms超。観測平均throughputが60を超えても安定60FPSは未達で、v5／v6の異なるProductを一つの前後比較に合算しない。producer1920×1080／Swapchain1440×810 scaled、consumer生成時刻／physical scanoutは未測。NoProfile指定はWindowsに残る空環境値を旧Profilerが有効扱いするため実際にはProfiler有効だった。producer-63484.ndjsonの12,596,371bytesを証拠として旧原本・値を保持し、無効条件とした記述を訂正する。

追加GPU115確認／Catalog73確認passed。通常画像転送0、native live／allocationとNT handleの残存0を確認した。v5ではFIFOのinvalid→valid Reload／Capture／Closeを52frame、同期／FIFO各32 fixed Presentの最終PNG exactを確認した。固定RGB8一致は一般動画品質の認証とは分ける。真のGPU複数frame所有、SSR rawと残るhost外れ値、薄形状・雲輪郭／Temporal／雲lighting LUT・雲影、Native全GPU／SDK／他Target／LLM制作評価／全旧回帰／CI／正式保存点は別工程。GI同期負荷と2 Probe完全保存容量の延期を維持する。

### 10.48 Camera移動のCPU準備とDeferred全Frameの共通Fence

[公開C#・比較契約](../spec/render-60fps-priority-v1.md)のCamera headroomを、初回完全成功したexact私有Mesh／Worldの頂点receiptへ接続する。初回のPosition／実World出力の最大絶対値から、現在clip／lightClipとPerspective Eye差／LengthSquaredに十分なfloat演算余裕をdoubleで示す。余裕不足は旧頂点loopで判定し、有効な大座標cancellationを上界だけで拒否しない。Normalの1e-8境界はexact Mesh／World検査を再利用し、近似boundsへ置換しない。
公開mutable Frame、静的資産／Camera／inverse／clip matrix／shape／ID／Binding／UIは従来検査を維持。receiptは完全Frame成功後だけ採用し、4,096件上限、削除と失敗editの保持も維持する。`InspectValidation()`はCameraHeadroomReuses／Fallbacksを返す。`RenderSceneFrame.Camera`と`BuildFrame(..., directionalShadowSelectionCamera: ...)`で現在の値Cameraと明示Cascade選択を一度のowned検査へ載せる。

DeferredはSource Geometry／Lighting／追加出力とPost、通常共有copyを一つのowner Submit／Fenceへまとめる。Source用208bytes Uniform／descriptorをPostから分離し、同Submit内のhost書き換えを防ぐ。Source metadata／Query／History／View／Motion／Retained compute世代／共有publicationは共通Fence成功後だけ確定する。受理済みSubmit後の失敗はpoisonで扱い、未完了GPU資源へrollback成功と称して戻さない。cold History初期化／explicit reset／診断Captureは別Submitのまま。公開submission modeと比較環境変数から実経路を観測できる。

[moving-camera-v7](../artifacts/render-60fps-priority/moving-camera-v7/report.json)はCPU／GPU182確認passed、2owner640／640。[frame-submission-v7](../artifacts/render-60fps-priority/frame-submission-v7/report.json)は117確認passed、4owner1,248／1,248。[shared-copy-v8](../artifacts/render-60fps-priority/shared-copy-v8/report.json)は親9＋対照32／改善38確認passedで、default Source／Post統合の実定常Fenceはcopy分離2／統合1。共有producer／consumer／discoveryの最終全資源集計は進捗で確認する。Catalogはv47／21契約／実32,756bytes、75確認passed。IR19／pair ABI／Plan18と既存容量を維持する。

v9ではowner内Material ID別最大128件のexact immutable `ShaderProgram`／resolved `MaterialProgramBinding`参照から、成功した`ValidateBinding`／immutable Texture・Cube backend検査と同じ論理容量subtotalだけを再利用する。Shadowを含むBindingは対象外とし、現在Camera／Cascade／mutable Mesh UV／BaseTexture／合計budgetの検査を毎Draw維持する。これはShader GPU出力やFrame／History受理の証明ではない。`ENGINE_RENDER_LEGACY_MATERIAL_VALIDATION=1`はowner構築時に固定し、旧CPU準備比較でもcacheを無効にする。[material-validation-v9](../artifacts/render-60fps-priority/material-validation-v9/report.json)は57確認passed、4owner582／582・live0／allocation0。cold／exact参照／同値の新参照／Uniform変更／public mutable MeshとUV退化／texture意味／予算拒否、旧／新Color・HDR全bits、失敗GPU候補の旧選択保持を確認した。Probe／Live Buildは警告0／error0。public schema／単出力hash／Catalogの追加変更はない。

NoProfileの不具合を修正し、empty／whitespace環境値を無効にする。PowerShell launchは`[NullString]::Value`でunsetし、ownerの`IsGpuProfilingEnabled`を確認する。Profiler無しFPSとProfiler付きPass分析を別runにする。bounded first-person sampleは`run.ps1 -FirstPerson`から毎Frameのtranslation／yaw／pitchを公開SetCameraへ渡し、固定の明示Cascade選択Cameraを使う。v7のtrue NoProfile動画600は予備平均61.78FPS／reply p95約20.13msの履歴で、以下の固定animationStep 1/60のv8／v9から改善率を作らない。10.47のProfiler付き数値との比較も行わない。

v8は同Product・同一軌跡・動画各600共有Presentで、Camera準備とSubmitを個別に比較した。

|v8の構成|平均throughput FPS|入力中央値 ms|
|---|---:|---:|
|旧Builder＋2Submit|60.17395|1.5188|
|新Builder＋2Submit|60.04819|.9262|
|新Builder＋1Submit|62.30774|.7872|

Camera準備のCPU費用は減ったが、2Submitのthroughputは改善していない。1Submitの最終reply read間隔はp95 20.129／最大30.4872ms、16.67ms超164／567（旧245／567）で安定60未達。producer1920×1080／Swapchain1440×810 scaledであり、physical scanoutと長期60を認証しない。

v9は別の同Product内でMaterial検査フラグだけを切り替え、一人称動画各600を比較した。

|v9の観測|旧Material検査|exact参照再利用|
|---|---:|---:|
|平均throughput FPS|63.36068|63.87478|
|reply p95 ms|19.8416|19.1548|
|reply最大 ms|29.5352|30.8118|
|reply 16.67ms超／567|138|113|
|Draw p95 ms|17.8555|17.5400|

平均とp95の改善は小さく、最大reply時間は悪化した。Frameごとのばらつきと安定60は引き続き課題とする。Camera599変更とtrue NoProfile、old/newの同seq8／600 Capture RGBA一致、通常画像転送0を確認した。v8 Reload77frameはfailed候補の旧Capture保持→成功再接続／新Capture→Closeを確認し、2producer1,106／1,106、consumer35／35、discovery76／76、export／NT18／18・outstanding0／ALC0。最終v9のSource384／Product16照合原本は専用進捗とcompletion-v9.jsonを参照する。

次は3 Cascade／casterの頂点重複検査とLighting／cullingのCPU・GPU主費用を削減する。真のframe跨ぎGPU所有、任意長距離移動でのCascade自動配置、Sky LUTのView依存細分化、SSR／雲の一般動画品質、他Target／Native全GPU／SDK／LLM制作評価／全旧回帰／CI／正式保存点は別工程。GI同期負荷と2 Probe保存容量の延期を維持する。

## 10.49 大気の背景GPU準備と公開Cloud lighting LUT

2026-10-07。ユーザーが列挙した5段階は10.45の初回範囲を実装済みとして保持する。今回の対象は[大気残務の進捗](atmosphere-residual-progress.md) / [公開C#契約](../spec/atmosphere-background-and-cloud-lighting-v1.md)に従う追加。標準C#制作→型付きShader／Pass／Resource→実行計画→開発支援の四層と、人間／LLMが同じAPIを使う方針を維持する。

|対象|今回の制作経路|境界|
|---|---|---|
|Sun／Sky／IBL完全世代|AtmosphereRuntimeAuthoring.PrepareUpdate／TryCommitPreparedで私有Job／Cooker・owned package・GPU候補検査を単一背景laneへ接続。idle採用時だけ同Source／lease／Session revisionを照合し、成功だけAck|受理済みoffscreen Session限定。採用前の失敗は旧版保持。取消／退役Completionと採用成功を区別する。共有Game Viewのstaged再接続は別|
|雲の太陽側照明|VolumetricCloudLightingLutAuthoring.Buildからpacked XYZのRetained Computeへ、通常／低解像度Cloudの明示lightingLutへ接続。既定32KiB、cloud-only RGB Tを型付き8 knot補間で読む|Camera／太陽energyは既定LUT生成依存ではない。Box／extinction／sun direction／density変更は完全candidate。同IRのCook cacheを使い、未指定の旧直接積分を維持|
|探索・保存|既存volume.fog契約で新APIと最小C#例を取得し、公開Pass依存・Inspect／Completion・owned coldへ接続|実装済みと主要確認済みを区別する。確認結果と条件は専用進捗へ|

32 Native関数／4096ノード／既存の数値buffer・Pass・保存上限を維持する。これは3D Texture Backendや雲の多重散乱・地表Shadowの実装を意味しない。太陽energy／phase／albedoと大気透過／world Shadowはconsumerで明示合成し、LUTへ混入させない。

次の候補は以下。各項目の通常確認は今回の変更に直接関係する主要経路へ絞り、全旧回帰や全Targetの正式受入は別に置く。

1. Console／共有Game Viewの完全大気Asset採用と明示更新scheduler。
2. 連続Sourceのstrict starvationを扱う明示lag／最大age／時間blend。古いSourceを最新として偽らない。
3. 係数依存CPU表の再利用、背景GPU準備のDevice／最終採用費用とGPU contention。
4. Cloud lighting格子の密度・風・Sun方向／Camera移動の品質、薄形状fallback、雲→地表ShadowとTemporal。
5. 3D weather／streaming、雲の多重散乱、大気・雲joint transportと非局所多bounce。

10.48の3 Cascade／caster重複検査、Lighting／cullingの性能残務、他Target／Native全GPU／SDK／長期60／LLM制作評価は取り消さない。GI同期負荷と2 Probe完全保存容量の延期も維持する。

## 10.50 Console大気統合・選択Sunの雲影・低解像度Cloud Temporal

[公開C#・所有と保存](../spec/development-atmosphere-and-cloud-v1.md) / [代表結果・費用・残務](development-atmosphere-and-cloud-progress.md)。前工程のConsole／地表雲影／Temporal残務を、標準C#→型付き宣言→GPU実行→保存／診断に接続した。

`AtmospherePipelineAsset`のDPA1は同じSource／recipe／Sun／Sky／IBL receiptとowned DPVを保持する。明示Source notificationからgeneric automatic／staged Asset、診断owner、共有Game View再接続とexact Restartへ接続する。Sampleはlegacy geometry Shadow無効化を明示し、一般Shadowの世代一致を偽らない。任意callbackのBundle消費一致は作者の契約で、metadataだけで自動認証しない。

`CloudGroundShadowAuthoring`は選択Sunの直接GGX項だけを雲のRGB透過率とgeometry Shadowで減衰し、他Light／Emission／IBLを保持する。`CloudTemporalAuthoring`は低解像度S/depth・T・world midpointの3 Historyを使い、前の完了Cameraへの空間投影、receiver depth／hit検査、現在3×3 clampからS/Tをresolveする。一般`RenderPreviousViewShader.Project`と`NumericHistory(id,extent,initial)`を公開し、使用時だけIR21／Plan19とする。失敗旧warm／成功cold／cut／appearance reset、旧schemaと資源上限を維持する。

[Weather module](../assets/showcase/prism-atrium/WeatherModule.cs)は一人称Camera、雲LUT、地表影、Temporalを公開APIだけで組み立てる。新構成のHi-Z2段は明示で、16 Storage／32 Native／24 Extended Pass／4 History／256MiBを維持。1080p producer240 frame、通常画像転送0、共有peer ack平均約62.94FPSは確認したがp95 17.73／最大29.48msで安定60は未達。GPU timestampや旧構成A/Bと区別する。

次の順は、変形しない雲の動画品質／薄形状fallback／Shadow費用、明示wind・密度変形の追跡、連続Sourceのlag／age／blendと係数別CPU表reuse、非局所MS／joint atmosphere-cloud transport。Console authoring UI・一般Shadowの大気世代、自動GIと大気lane併用は別の明示契約を要する。Native全GPU／SDK／他Target／LLM制作評価／全旧回帰／CI／正式保存点、GI同期予算と2 Probe保存容量の延期を維持する。

## 10.51 一般Compute→Geometry・反射する不透明Gerstner海面

[公開C#・GPU検査・所有と保存](../spec/compute-geometry-and-ocean-v1.md) / [代表確認・費用・残務](compute-geometry-and-ocean-progress.md)。標準C#→型付き宣言→実行計画→診断・保存の四層に、一般頂点Bufferの橋渡しを追加した。水専用のBackend分岐を通常制作に要求せず、`OceanWaveAuthoring`を公開契約の上に置く。

`RenderAuthoringComposer.Resources.GeometryVertices`は明示`VertexRead`付きの固定Retained RGBA32Floatを、32byteの`ForwardVertex`列として既存Meshの静的indexへ接続する。pre-sceneのCompute／Copy依存閉包を同frameのForward／fused Deferred／Shadowより先に実行する。Scene出力への循環、transient頂点Buffer、tangentを消費する材質、legacy Deferred／単独GBuffer Drawは具体的に拒否する。初回Worldはrigid orthonormal、Vertex Shaderはidentityに限定し、変形したMeshのrigid Motionを有効な対応として扱わない。

host側の保守的Bounds／変換headroom検査に加え、GPU guardが頂点のfinite／Bounds／Normalを検査して安全な頂点Bufferを生成する。通常Fence後にMeshごとの小さい検査metadataを読み、失敗した候補の公開を拒否する。波の頂点列や画像を通常描画でCPUへ戻さない契約で、Bounds、guard資源費用、Inspect出所、旧受理版保持と回収を公開境界へ接続する。新機能を使用したPlanだけschema20とし、guardとComputeのowned productからcompiler-free coldでGPU内容を再生成する。初回TargetはWindowsの`compute-geometry-v1`。

`OceanWaveAuthoring`は最大8のGerstner波、解析Normal、Time Uniform、全時刻を覆う保守的変位envelopeを提供する。既存Material／Lighting／反射APIと組み合わせる反射する不透明海面がR27の限定着手である。最小C#例と診断は公開契約に、CPU・代表GPU・失敗候補の旧状態・資源回収・短い性能観測の実際の結果は専用進捗に記録する。一般動画品質、安定60、LLM制作評価の達成とは区別する。

後続はFFTのスペクトル波、透明・屈折、泡と岸／深度の表現、正確な前変形Motion、水中、LOD／tessellation、Console／SDK全面統合、他Target。流れや浮力など権威あるSimulationへの入力は別契約とし、描画GPU結果を直接戻さない。10.50の大気・雲、10.48のShadow／Lighting／culling性能、Native全GPU／全旧回帰／CI／正式保存点、GI同期予算と2 Probe保存容量の残務を維持する。

## 10.52 同View Layer・空気側の屈折／水深の色／泡・GPU FFT

2026-10-08。[公開C#・同View Layer・所有と保存契約](../spec/water-surface-and-fft-v1.md) / [代表確認・費用・残務](water-surface-and-fft-progress.md)。10.51のCompute→Geometryを維持し、今回依頼された4要素を標準C#→型付き宣言→同frameのGPU実行→診断・保存へ接続した。

一般の`RenderSceneSelection`と最大1つのDeferred Layerは、同じScene／View／instance順序を使い、明示ObjectIdのInclude／Excludeだけを変える。LayerのHDR Colorと名前付きDepthを公開し、primaryと同じfused Submit／Fenceで完了する。Layer照明の値変更・Reload、現在値保存、全HDRの候補finite検査と原因Passへの診断へ接続した。独立layer Shadow／Point・Spot Lightの安全性検査とHistoryのappearance署名にも含めるが、これらの実GPU品質・History consumer品質を今回認証したとはしない。Layer使用時だけColorPlan21／Deferred JSON4とし、旧schema／既存上限を維持する。

`WaterSurfaceAuthoring`は公開Depth／Normal／Viewと背景Colorから、空気側のscreen-space Snell屈折、3回の投影Depth補正、世界単位の光路に沿うBeer–Lambert減衰と明示散乱色を構成する。無効・画面外・前景の屈折先は拒否して明示fallbackへ戻す。反射を入射radiance／応答済みで区別し、Fresnelの二重適用を避ける。浅瀬の距離と法線勾配による泡は瞬間的なcoverageで、流れ・寿命・Historyを備えた泡とは区別する。

`OceanFftAuthoring`はseed付きPhillips spectrumを所有し、N8／16の位相更新→行／列radix-2 inverse FFT→height／slope→生成頂点を通常の公開Compute／Bufferで宣言する。Timeだけの更新は再Cook不要。独立double DFTは診断専用で、毎frameのCPU波形生成や直接DFT Shaderへ置き換えない。初回は1つの周期height-fieldで、水平choppiness・多帯域cascade・LODは後続。

Windows CoreCLRの最終`product-v7`／`api-v7`はAPI85確認、`gpu-v3`は69確認（CPU22を含む）がpassed。FFT107,360bytes／水面131,234bytesのowned coldで現在値・頂点・光学signal・画面の一致を確認した。8回収観測Created=Destroyed=1,891、live0／allocation0。192×128でwarm3後の24 ordinary Drawは各1Submit、通常画像／Tensor転送0、geometry guard16B、Cook0／新native0。Draw wall中央値1.5075／p95 2.7682／最大3.6125msは、小型offscreenの短い観測であり1080p／実Present／安定60の証明ではない。Catalog v51／21契約／32,702 UTF8bytes。

次の順は、**1080p向けの背景軽量化・packed容量削減→Console／Reload／共有Game View→泡History・choppy FFT・cascade／LOD**。2つのStandard G-buffer＋2HDRだけで1080pの専用論理容量は284.77MiB、反射HDR追加で316.41MiBとなる。256MiB上限を増やして完成扱いにせず、背景sourceの費用を減らす。水中・正確な前変形Motion・流れ／浮力、Native全GPU／SDK／他Target、一般動画品質／LLM制作評価／長期60／全旧回帰／CI／正式保存点は別工程として残す。大気・雲と既存性能残務、GI同期予算と2 Probe保存容量の延期も維持する。

## 10.53 水面の1080p容量削減とConsole統合（2026-10-08）

[結果・残務](water-1080p-console-progress.md) / [公開契約・C#例](../spec/water-1080p-console-v1.md)。一般G-buffer Attachmentの明示半精度から実資源・Cook／保存・候補検査へ接続し、水面用の固定Pass列を追加しない。旧32bit契約／strict予算を保ち、単一水面＋同View Layer＋反射出力の1080p専用容量を削減する。Raw guideの量子化、Lighting／水面の正規化、変換前範囲検査、必要時ROIの費用を明示する。

Console制作は固定recipeとowned DPVの検査・TickからのTime更新・完全Pipeline Reload・共有表示・Restartを使う。通常表示と診断容量を分離し、候補失敗時は旧値・画面を維持する。出所のframe完了と後続のdiagnostic copyを区別する。任意設定をwatcherで反映する制作、Topology／seed変更とmesh／DPVの一括再authoring、泡History・前変形Motion・大規模水面品質・長期60・Native／SDK／他Target・LLM制作評価は後続。

Windows CoreCLR API81／GPU111／実Console19確認passed。2 Surface＋3 HDRの専用論理316.41→221.49MiB、専用native229.92MiBで既存256MiB内。実1080p共有Presentと波Time更新、私有候補準備中の旧Play進行、2光学Passの完全Reload、失敗旧版保持、exact Restart後のCapture一致を確認した。通常画像転送0、consumer59／59・NT27／27、producer各回収live0／allocation0・export27／27を確認。Source24fileの前後変更0は全依存閉包証明とは区別する。短期offscreen Draw中央値4.80615ms／最大7.6174ms、候補準備約2.64秒は長期60FPSの認証ではない。

## 10.54 World泡の蓄積・大規模GPU FFT（2026-10-08）

[結果・残務](water-foam-and-large-fft-progress.md) / [公開C#・時刻・所有契約](../spec/water-foam-and-large-fft-v1.md)。泡は公開Compute／NumericHistoryのworld平面fieldで保持し、明示source／一定flow、減衰→生成のoperator splittingから既存水面Signal.wへ接続する。screen Motionを変形水面へ流用せず、完了時刻の差とvalidからsame-time idempotence／rewind／gapを扱う。FFT slopeとworld角点のUV、半セルsample補正を公開し、Sourceを作者が変更できる構成を維持する。

generic scalar `HistoryClockUniform`だけをappearance resetから除き、dispatch依存、有限検査、通常Uniform／材質／照明の保守的resetを維持する。宣言policyを所有保存とInspectへ接続し、使用するPlanだけ22。GPU Historyは保存せず成功Reload／新owner／Restartはcold、失敗候補は旧warm。world泡64²の追加論理192KiB、最大256²で3MiBで、既存History4／Buffer16／Extended Pass24／Native32／DPV512KiB等の上限を変えない。

N8～256のSpectrumと最大128cellの描画gridを分離し、N32以上の二段radix-2 fusionでN256を10 Computeへ収めた。粗いgridを高周波filter／cascade／LODの実装と扱わない。最終Product v10／GPU v8は149確認（CPU85含む）、14回収3,185／3,185・live0／allocation0、Catalog v53／21契約／32,731bytes。N256 sparse DFT最大差.0001405477524は閾値.0002内、FFT単体owned161,293bytes。最終1080pのN256／grid64／foam64合成はowned205,675bytes、全native peak約454.66MiB、warm9 Draw中央値5.0535／最大6.6065msであり長期60やGPU timestampの証明ではない。先行v7のgrid128／中央値5.7382msは履歴として保存し、単一要因の改善率を作らない。

実Console v2は25確認passed。Console v1のFMV1 Mesh上限拒否に対し、上限16,384vertices／49,152indicesを維持してN256／grid64 fixtureへ修正した。Consoleconfigはoptional FoamTimePassIdだけを追加し、domain／flow／sourceは完全owned DPVへ委ねる。実1080p共有Present／両Tick clock／完全Reload旧Play／malformed旧warm保持／別PIDのexact Snapshot・cold Restart／同clock Capture2回同hashを確認。2consumer59／59・NT27／27・Submit=Complete=Present220、pending0／live0／allocation0。producer5回収観測／handle2台帳は重複し得るためunique合算しない。19担当Source前後変更0、Console Product v2はwarning0／error0。共有connection切替80.5539msを無hitch／安定60としない。

次はchoppy／Jacobian source、複数band／cascade・LOD／alias、前変形Motion、world岸sourceと一般Scene品質。水中／川・湖／物理波形・浮力、Native全GPU／SDK／他Target、LLM制作評価／長期60／全旧回帰／CI／正式保存点は別工程。既存大気・雲／GI・性能残務と2 Probe保存容量の延期を維持する。

## 10.55 海の制作部品・優先順の追加実装（2026-10-08、代表GPU・固定Motionの1080p計測済み）

[結果・残務](ocean-rendering-priority-progress.md) / [公開C#・制作と所有契約](../spec/ocean-rendering-priority-v1.md)。Three.js／TSLのように、作者が描画全体を標準C#で組み立てる基礎を維持する。便利な海の表現を公開Shader／Compute／Geometry／Color／Resource／Historyの上に置き、固定SampleのPass列や内部Shader文字列を変更することを通常制作の条件にしない。

1のchoppy水平変位・Jacobianとworld泡、2の明示2帯域／固定格子／距離fade、3の同じ大気SourceからのSky／Sun／world反射ray Cloudは実GPU確認済み。強い波のworld逆写像、重複する帯域、不十分な格子密度、明示されないfiltered Sky上のsharp Cloudなどは、公開契約で具体的に拒否する。これらの限定確認を広大な海や一般品質へ拡張して扱わない。

4～7は実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。`OceanFftFieldComposition.SampleSurface`と`OceanGeometryAuthoring.Build`で一般surface modifierを生成Geometryへ接続する。限定したidentity-World／固定indexed格子の`GeometryDeformationMotionAuthoring`は成功した旧頂点と旧Cameraを使い、`TemporalAntiAliasing.ResolveMotion/ResolveSurface`へ接続する。`WorldBathymetryAuthoring.AttenuateSurface`は深度のworld勾配をproduct ruleで接線へ含め、world岸sourceを泡へ渡す。`UnderwaterAuthoring`は同View LayerのColor／Depthから平均平面の有限RGB輸送を作る。`OceanInteractionAuthoring`は受理済み有限eventの解析height／勾配／泡注入を公開し、Geometry modifierと完全`WithState`へ接続する。APIの存在やCompile結果をGPU品質の確認済み証拠にしない。

旧schema／既存容量・保存・History／Pass／Mesh上限を維持し、新契約を使用した構成だけを新schemaへ進める。候補失敗時の旧受理版保持、成功Fence後のHistory／Camera確定、必要時Tensor／Captureと通常表示の転送分離は共通基盤を使う。確定した数値・保存復元・失敗保持・回収結果は専用進捗へ追記する。

[motion-v3](../artifacts/ocean-priority/motion-v3/report.json)は24確認、[cost-v1](../artifacts/ocean-priority/cost-v1/report.json)は13確認passed（それぞれ共通CPU10確認を含む）。[固定Motionの1080p計測](../artifacts/ocean-priority/cost-v1/motion-1080p/measurement.json)はN32／grid32・固定Time／CameraのMotion＋HDR Temporalを対象に、2秒warmup後の約1秒で119 Presentの資源退役を確認した。Source＋Post stage合計のGPU中央値4.945344ms、最初のGeometryから最後のPostまでのspan中央値4.656864ms、同期RPC中央値8.2634／p95 10.1074／最大19.1169ms。計測のPresent率118.3356/sはmaintenance1 Fence付きQueuePresentKHRの退役率で、物理scanout FPSではない。測定中の通常画像転送0、測定後の別診断Capture、producer／consumerのlive0／allocation0・NT handle回収を確認。producerの所有資源peak697,523,520bytes、consumerの別peak34,836,480bytesを記録し、Buffer一覧のalias合計や論理予算を全native peakと混同しない。既存上限を増やさず、Motion fixtureのStorageBudgetを既存最大256MiBへ明示opt-inした。Catalog v54／21契約のoverviewは30,640bytes、完全APIは個別契約から取得する。

全海構成のConsole統合、1080pでの動く海・移動Camera、長期60FPSは未認証。一般clipmap／動的topology／stitch、強いchoppyの折返しとLagrangian泡、連続Camera LODと泡の入力継続政策、一般変形MeshのMotion、実breaking／shoaling Solver、波面の水中exit／TIR／physical caustics、透明spray／GPU粒子、川／湖と権威ある浮力・流れの別契約は後続。Native全GPU／SDK／他Target／LLM制作評価／全旧回帰／CI／正式保存点、既存大気・雲／性能／GI残務と2 Probe完全保存容量の延期を維持する。

## 10.56 泡＋Motionの容量削減とConsole統合（2026-10-08、主要経路確認済み（Windows CoreCLR））

[詳細結果・残務](foam-motion-console-progress.md) / [公開C#・精度・寿命とConsole契約](../spec/foam-motion-console-v1.md)。公開`PackedTemporalSurfaceHistory`と`TemporalSurfaceHistoryAuthoring`からDepth／Normal／IDの1枚への保存とHDR Temporalを組み立てる。world泡・旧頂点・packed Surface・HDRの4 Historyを使い、通常frameだけに必要なSignal／Motion等の寿命を明示FrameTransientとする。既存History／Pass／Buffer／容量・保存上限を維持し、標準C#の宣言から資源寿命と再利用を選べる基礎を保つ。

旧packed Surfaceと旧HDRは同じ再投影donorを使う。packed Surfaceのraw texel loadは実寸の有限整数座標を要求し、作者は同RenderExtent／RGBA32Float、旧HDRの同RenderExtent／Nearestを宣言する。正規化したNormalとの誤差、IDのexact保持、cold／背景の拒否は公開契約へ記載した。HDR HistoryはTarget post入口へ渡すlinear HDRで、最終display出力とは区別する。

Consoleは明示opt-inのMotion／Temporal設定をowned Pipelineの格子・構成・4 Historyと照合し、既存の完全Reload／共有Game View／cold Restartへ接続した。同clockでの泡保持とHDR Temporalの更新を別に検査する。Windows CoreCLRのAPI88／代表GPU38と`console-v4`の37確認passed／failed0、実1920×1080共有Present・通常画像転送0、候補準備中の旧Play進行、完全Reload／再接続、失敗旧版保持、2つのfresh Restart ownerの同cold scheduleでのCapture一致と正常回収を確認した。確認前後の対象354 source hashは差分0。成功済み`api-v2`／`gpu-v3`／`cost-v1`の原本と中断した`console-v3`を維持する。

matched zero-clockの同Scene／同Shader・実1080p条件でproducer native peakは687.4282→655.7876MiB、31.6406MiB減。これは容量削減の短期観測で、GPU速度改善や長期60の証拠としない。Consoleのproducer retirement7／handle3はbackground台帳と重複し得る観測件数であり、独立した資源寿命総数へ合算しない。確定結果・回収原本は専用進捗を参照し、10.55の測定を新構成の性能証拠へ流用しない。

長期60FPS、一般動画品質、全海表現のConsole認証、Native全GPU／SDK／他Target、LLM制作評価／全旧回帰／CI／正式保存点は別工程。10.55の一般clipmap・実breaking・physical caustics・透明spray等と、既存大気・雲／性能／GI残務、2 Probe完全保存容量の延期を維持する。

### 2026-10-16：Field → Shader数値API → 診断

公開Fieldと型付き数値APIを本体化し、Nativeの費用・CPU論理資源予算・実GPU guardの理由と候補保持へ接続した。[実装・限定検証](render-foundation-api-progress.md)／[契約](../spec/render-foundation-api-v1.md)を参照。海Materialを最初の利用例とし、画質受理やUE相当機能の完了とは区別する。一般GPU関数module、特定中間値のGPU診断、全海Compute helper移行は次の拡張とする。
