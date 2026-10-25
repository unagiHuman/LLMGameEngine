2026-10-24：[N2 GPU草の配置・選別・compaction／Indirect](../plans/nature-gpu-grass-indirect-progress.md)を追加。整数heightfield／seed配置、cameraとlightの独立した安定prefix scan、160byte instance／20byte indexed-indirect引数をGPUへ接続。owned Scene9／Web13／GBuffer package2、SDK33profile／1192payload・参照2374file。Sourceなし3空cache／空EM_CACHEの3Runtime各97条件、保存／PCM・Scene結果同byte。両Windows各180Present・renderer442/442／handle9/9、8PNG組同byte。227株のCPU参照一致、近景instance414→110・影414保持／各4Indirect call、選別有無のColor／Depth／ID／影完全一致・風影874texel変化。実Chrome23＋Scene66／Intel1088×520、418→120・影418保持／風影818texel変化、trusted12／近遠・右drag・W/S・保存復元・終了GPU0／audio closed。配布SDKのGPU端数／最大／単体／全除外／負高さ5条件も成功。GPU stage近／遠中央値Core3.271／2.761、Native2.523／2.893、Chrome24.707／24.379ms、Chrome追加Compute約0.20ms。旧481payloadと1MiB／64MiB／Web256MiB・配置診断4MiB枠保持、専用中間物／Temp論理4582121614byte整理。起動eng/play-nature-gpu-grass-indirect.ps1。単一map／opaque固定Mesh・16方向yawの限定対応。Hi-Z遮蔽・密度／材質／時間品質・N3以後／49カテゴリと写実品質・全frame60FPSは継続。

2026-10-24：[N2 GPU草・頂点風と一括描画](../plans/nature-gpu-grass-progress.md)を追加。根元固定matrix＋64Hz時計・二乗曲げ／法線を色とmasked影へ共通接続し、owned Scene8／Web12・SDK33profile／1175payload・参照2368fileを出力。Sourceなし3空cache／空EM_CACHEの3Runtime各94条件、保存／PCM同byte。両Windows各180Present・renderer422/422／handle9/9、8PNG組同byte。草414instanceの色4／影4drawと個別描画のColor／Depth／ID／影完全一致、clockのみのID18187pixel／影868texel変化・静的upload再利用。実Chrome23＋Scene63／Intel1088×520、草418instance／各4draw・影821texel変化、trusted12／右drag・W/S・近遠・保存復元・終了GPU0／audio closed。GPU stage近／遠中央値Core1.918／1.791、Native1.922／1.795、Chrome13.828／11.600ms。Native近景p95約49msを保持し、安定60FPS未達。旧466payloadと1MiB／64MiB／Web256MiB／診断4MiB枠保持、専用中間物／Temp論理4478423644byte整理。起動eng/play-nature-gpu-grass.ps1。配置・距離選別はCPU、Compute／compaction／Indirectは次工程。試作形状・密度／材質・風Motion／Temporal・impostor・N3以後／49カテゴリと写実品質は継続。

# UE相当機能へ向かう能力ロードマップ

2026-10-24の方針追加：UE相当の長期機能範囲と比較版を維持し、[自然環境表現ロードマップ](../plans/nature-world-expression-roadmap.md)へtheHunter: Call of the Wildを具体的な制作基準として追加した。当面はTerrain・植生・風と影、光／天候・水、広域World、動物と環境音を同じシーンへ接続する。R25／R26／A09・E12等の着手順を前へ出し、既存のSSGI／大気／水を再利用する。N0〜N7の表現上の到達度と、以下のUEカテゴリ全体の完成は別に判定する。

2026-10-10の海制作10.91：[局所波面フィルターと格子移動の連続補間](../plans/ocean-lod-filter-progress.md)／[公開C#契約](ocean-lod-local-filter-v1.md)。CameraLodの近景3・中景1・遠景0の解析波を、現在の実格子cornerを中心とするC2 windowで接続した。高さと積微分、Normal・集光のsigned残余を共有し、公開SmoothCellで格子配置をC1連続にした。単一97×97矩形・FFT4〜24mを維持し、clipmap topologyのmorphは別工程。233凍結入力のhelper1本を変更し17製品を再利用、Build43.45秒・警告0・error0。CPU19／小GPU18、最終stage-v3・Product-v2の1080p producer／共有360Present・Camera359変更・通常画像転送0・正常回収を確認。24作者Pass／4History世代1・Native32／nodes4096／resources8を維持した。GPU stage中央値18.998432ms／Draw22.4378msはCapture近傍を含み、安定60未達。次は局所FFT2〜4mと遠景Depth／Motionの接続を検討する。泡・Filmの時間品質、参考品質、owned8MiB、初回Cook待ち、SDK／Native／他Targetは残務。失敗原本・製品照合・6秒の実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.90：[Camera追従の三段密度LOD](../plans/ocean-lod-progress.md)／[公開C#契約](camera-heightfield-multiresolution-v1.md)。単一97×97矩形のセル幅を近.333×.292m／中.667×.583m／遠1.333×1.167mへ配分し、共有頂点・同world三角読取と前成功Motionを接続した。64×56m・HeightOnlyを保つ明示CameraLodで、独立ring stitchではない。FFT4m cutoffとVirtual細波を選び、泡clockによる誤高さ加算を修正した。233凍結Sourceのhelper1変更・232再利用、17製品再利用、Build24.37秒／警告0／error0。CPU15／小GPU17、旧null IR／生成Source一致、最終stage-v3／live-v4の1080p producer・共有720Present／Camera719変更・通常転送0・正常回収を確認。24Pass／4History世代1・Native32／nodes4096／resources8維持。GPU stage中央値18.795984ms／Draw22.41445msはCapture近傍を含み安定60未達。次は局所波面filter・近景heightとsigned残余の復活、snap morph、その後広域choppyと遠景Depth／Motion。参考品質／owned8MiB／SDK・Native・他Targetは残務。描画後のInspect metadataだけstage-v5へCPU修正し、描画Sourceと実runは固定。失敗原本と実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.89：[泡尾部・水膜とCamera追従格子](../plans/ocean-followthrough-progress.md)。公開Coast reliefで輸送済み泡を最大3.5cm持上げ、固定周期の曲がった細部・共通Film・既存Air内の8小型Sprayを制作した。B4は明示HeightOnly矩形、前成功world対応Motion・新strip無効化・world座標の集光まで接続。受理済み231Source＋2新helper、17製品再利用、最終24game入力／16C#。限定Relief30（CPU18含む）／Lattice CPU26・GPU12、同stage-v6の固定1080p共有1800／Camera格子480Present・通常画像転送0・回収を確認し、24Pass／4Historyと既存上限を維持した。固定GPU中央値19.08096ms／Draw22.96465ms、安定60未達。初回の直線network品質を未受理とし曲率・縮小を追加。次はB4の多段格子・stitch／morph・遠景Depth／Motion。泡の自然さ・Film三角筋・小型Spray時間品質／参考品質／owned8MiB／SDK・Native・他Targetは残る。原本・実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10のR27制作10.84：[泡の見かけの伸長・分裂・material filter](../plans/foam-material-deformation-progress.md)／[公開C#契約](foam-material-deformation-v1.md)。現在mean-mapの商微分、SVDと支持confidence、age／伸長の穴を公開制作へ追加。物理strain・粒子identityとは区別する。黒斑点のf32順位逆転を修正し、最終focused45・実1080p共有120・通常転送0・画像解消・回収を確認。24Pass／4History・Native32・追加資源0を維持する。B3照明・B4広域LOD・B5水中・B6spray／浮力、一般cohort時間品質・runtime全field有限通知・参照品質／安定60は残る。

2026-10-10のR27制作10.83：[泡年齢・物質座標の初回輸送](../plans/foam-material-transport-progress.md)／[公開C#契約](foam-material-transport-v1.md)。固定Clear領域、mass-weighted momentsと現在source／flowの分離、同clock保持・反転・Camera／epochを今回104確認し、広いRunup Cameraの1080p／共有表示へ接続した。24Pass／4History・既存上限と論理1MiB増を記録。B2 strain／分裂／footprint、B3照明・B4広域LOD・B5水中・B6spray／浮力・参照品質／安定60は残る。

2026-10-09のR27制作10.82：[主波rate・Coastal結果](../plans/ocean-surface-temporal-progress.md)／[公開C#契約](ocean-surface-temporal-v1.md)。同clockのFFT/event temporal atlas、同bilinear面のcell接線、正Jの固定world rate、岸・遡上・Filmの連鎖を一般APIへ接続。限定focused104・動くCameraの1080p producer/shared Presentを確認し、24Pass/4History・Native32を維持。次はB2泡年齢/物質座標。UE Water全体・物理速度・広域LOD・水中横断・spray・参照品質/安定60の完成ではない。

2026-10-09のR27追加（10.81）：[近景Geometryと残余Normalの結果](../plans/ocean-geometry-detail-progress.md)／[公開C#契約](ocean-geometry-detail-v1.md)。現97格子が解像する1.85m細波heightを岸fade付きでFilm後へ加え、同成分をNormal・集光からsigned差引きし、旧成功頂点Motionへ接続する。Temporalは現在同画素の共有Normal／Footprintを使用し、BRDFの元Pの消失powerと24Pass／4Historyを維持。rasterと連続面の補間差を測り、UE Water全体や参照品質の完成とは区別する。主波rate／一般result、泡時間品質／physical optics／広域LOD／水中／spray・浮力／安定60は残務。

2026-10-09のR27制作10.79〜10.80：[共有主波面・実頂点集光](../plans/ocean-surface-consistency-progress.md)に続き、[中間波長・細波](../plans/ocean-wave-bands-progress.md)を同8解析mode・勾配powerで整理した。Normal／反射／集光の係数とfilter契約を標準C#で共有し、限定実GPU・移動Camera・History維持を確認。輪郭への近景height、連続PSD、全時刻のfilter誤差、泡年齢／物質座標、physical optics／LOD／水中／spray／浮力は残る。UE Water全体や参照映像・安定60の完成ではない。

2026-10-09のR27／Lens追加（10.76）：[細波の時間品質・全輝点PSF・比較と軽量化](../plans/ocean-time-glare-progress.md)。同じ8波のheight／gradient／Hessian、宣言露光と勾配分散のroughness補償、公開[有限Lens PSF](lens-psf-v1.md)を標準C#へ接続した。24Pass／4Historyと既存上限を維持し、限定400確認と同1080p GPU比較を記録。PSF構成で実確保約15.82MiB減、Lens中央値約.61→.70ms。光学／gather共有は改善を確認できず既定を旧経路へ戻し、近似屈折heightは全GPU約2%減でも石edgeの高さ差約6.1cmがあるためExactを標準に保つ。静止／移動の波の時刻と参照Sun・Camera・mean水深を合わせた比較は専用進捗を権威とする。広帯域微細波・広いimage FFT Glare／streak、細い集光、一般motion品質、完全owned容量・安定60とUE Water／Post全体の完成は後続。

2026-10-09のR30／A12追加は、repository rootの描画10.70と既存統合を保ったV2移植＋限定V3初回のSource実装。[公開billboard・煙契約](vfx-billboard-smoke-v1.md) / [rootの進捗・検証台帳](../plans/vfx-billboard-smoke-progress.md)を参照する。元VFX `7f33b71`の有限Emitter／NumericHistoryInputから、Camera rollに追従するquad、GPU stable rank／inverse permutation、Premultiplied Surfaceと同View opaque Depth snapshotを接続する。初回はWindows CoreCLR／HDR Forward／GPU1、既定64／最大128slot、3 NumericHistory／6 Compute、単一identity WorldのPremultiplied Instance、device-depth差のsoft fade、16frame atlasのnearest選択に限定する。

rootの限定V3 38確認passed、1080p共有720frame・通常画像転送0・正常回収を確認。性能・容量は専用台帳に記録した。[元VFXのV2実測](../plans/vfx-gpu-emitters-progress.md)は当該checkoutの履歴であり、root結果へ合算しない。既存24Pass／4History・32byte頂点・保存／容量上限を維持する。V3全体のMotion／reactive／Temporal、Camera cut品質、frame補間、大量粒子・indirect、複数Emitter全体のsort、GPU2、NativeAOT／SDK／他Target、安定60とLLM制作評価は未完成で、Niagara／R30／A12全体の完成とは区別する。以下の他領域の現在地・実測は維持する。

2026-10-09の追加（10.69）：[沿岸Airの低解像度・LUT再利用](../plans/coastal-air-performance-progress.md) / [公開C#契約](coastal-air-performance-v1.md)。既存の公開ComputePair／Pass／ResourceでRGB輸送とDepth-aware復元を構成し、Half／QuarterとDirectを明示選択する。密度LUT、同Sourceのsolar reference、Sky／Cloud合成、一般のimmutable sampler metadata共有を組み合わせ、24Pass／4History・既存上限を維持。CoreCLRの同Product180frame比較でAir GPU中央値3.431→1.619ms、全GPU18.358→14.546ms、native peak約31.63MiB減、移動共有表示・通常転送0・回収を確認。この180frame性能はmistの距離調整前で、.0015/m・近クリップ面から20m以内0／20〜60m smoothstepにした新設定のFPS測定ではない。雲の帯／soft edge、bounded loop／early exit・jitter／reprojection、薄形状の時間品質・安定60、UE Cloud全体は後続。以下は各時点の履歴。

2026-10-09の追加（10.68、公開API・代表経路確認）: [体積雲の厚み・積分品質と環境光](../plans/cloud-volume-appearance-progress.md) / [公開C#契約](cloud-volume-appearance-v1.md)。有限3D volumeの公開view8／16／32・ambient、同密度の可視／反射／照明LUTと保存IR23を接続。CoreCLR30確認、owned cold／失敗旧版保持、Balancedの移動共有表示・通常転送0・回収を確認。既定Balanced16／8の全GPU中央値18.424msは旧18.493msとほぼ同じ、High32／16は別同Product比較で37.577ms。両方に帯／soft edgeが残る。次は型付きbounded Compute loop／early exitで64step以上を全区間展開せず扱い、jitter／reprojectionを明示History予算へ接続する。既存上限／Historyを暗黙に変更しない。内部ambient遮蔽・多重散乱、wind／weather・広域品質、Native／SDK／他Target・安定60・UE Cloud全体は未完成。以下は各時点の履歴。

2026-10-08の追加（10.67）: [影の比較結果補間・進捗](../plans/shadow-interpolation-progress.md) / [公開C#・Filterと保存契約](shadow-interpolation-v1.md)。`RenderShadowFilter`／`WithFilter`でtexel中心のbilinear比較結果補間を公開し、Single／Cascade、Material／G-buffer／Color／Computeへ同じ所有・Capability検査で接続する。radius0は最大4、radius1は重複をまとめて最大16texel。Nearestの旧JSON1／2・IR・生成Source hashは維持し、補間使用時だけJSON3／4・IR22とする。Filter変更は候補Cookを要し、投影・Cascade値更新／Refitは保持する。

Runupの実画面で細かいShadow段差の改善、Beach180frame・Camera179変更・1920×1080 producer→1440×810共有Present、4History世代1・通常画像転送0を確認。producer709／709・consumer23／23・NT9／9の回収、native peak857,786,768bytesは10.66と同じ。新helperの重み加算だけを0〜1へclampし、厳密なcaustics入力検査を維持。Catalog v64／21契約・raw32,737bytesで従来容量内。独立oracle／性能の確定結果は専用進捗へ。UE Shadow全体、Slope bias／contact shadow／一般Cascade・Temporal品質、Native／SDK／他Target・安定60の完成とは区別する。以下は各時点の履歴。

2026-10-08の描画現在地は10.66。[沿岸Sceneの空気輸送・進捗](../plans/coastal-air-progress.md) / [公開C#・同View契約](coastal-air-v1.md)。既存公開APIの1 HDR Color Passで、最前面の同View DepthへRGB大気と明示低層mistを合成し、同Sun／Shadow／近似Sky ambientを使う。24Pass／4Historyと既存上限を維持。同じ実Shadow mapがGraphで重複する問題をexact Scene／ID／hashの照合で訂正した。focused GPU41 passed、最終180frame／Camera179変更・1920×1080 producer→1440×810共有Present・通常画像転送0、producer709／709・consumer23／23・NT9／9の回収を確認。

追加Air Pass GPU中央値2.04288ms／p95 4.24929ms、同条件の短いA/Bで全GPU中央値13.266→17.038ms、native peakは33,177,984bytes（約31.64MiB）増。次は低解像度／LUT等による費用削減と時間品質。一般joint transport／反射光路／広域品質／全Console／安定60、新しい基盤機能全体やLLM制作評価の完成とは区別する。以下は各時点の履歴。

2026-10-08の追加（10.65）: [海SceneのShadow精度改善](../plans/shadow-aliasing-progress.md)。R27の低高度Sunを既存2048 mapで扱い、実形状＋動的海envelopeへ公開C#でfitして縦texel精度を約4.06倍にする。実GPU比較と移動共有表示を確認し、容量は同じ。一般の連続PCF／斜面bias／安定Cascadeは残務で、UE Shadow全体の完成と区別する。

2026-10-08、10.64: [可視太陽円盤](../plans/visible-sun-progress.md) / [公開契約](visible-sun-v1.md)を空・海の品質制作へ追加。表示角直径・limb・pixel filter・任意Flareを同Source Sky Passへ公開し、同View Depth／Cloud遮蔽・照明／水面反射を維持する。API93／代表GPU14・6秒の1080p描画と共有表示／回収を確認。一般lens flare／photometric exposure／全SkyやR27品質の完成とは区別する。以下は各時点の履歴。

2026-10-08、10.63：R27の[水際・泡の時間品質とQ4光学](../plans/water-time-and-optics-progress.md) / [公開C#契約](water-time-and-optics-v1.md)。連続Film／coverageとappearance confidence、実Sceneの同View SSR／Snell方向fallback、同FFT・Sun・地形のbounded局所causticsを追加。一般Deferred Materialの同frame Shadowを実GPU・共有所有へ接続した。23Pass／4History、移動20秒の1080p共有表示と正常回収を確認。GPU中央値13.1788ms／短期51.8016FPSで安定60未達。UE Water全品質・physical caustics・連続水中・breaking／spray／参考映像品質は未完成。以下は各時点の履歴。

2026-10-08、10.62：R27／参照品質Q3の泡の描画用伸長・分裂・細部を公開C#へ接続。[進捗](../plans/foam-detail-q3-progress.md) / [契約](foam-detail-v1.md)。現在flowの同Pass出力、Data／Mipのcellular patch／bubble、erosionと明示footprintを使い、clear背景合成で23Pass／4Historyとする。CPU48／GPU27と20秒の1080p共有表示を確認。物理的な砕波・透明spray、海上／水中の連続横断、参照動画品質・安定60は未完成。Q2の水際／泡の時間品質を整え、Q4の実Scene反射／屈折seed／causticsへ進む。以下は各時点の履歴。

2026-10-08の描画現在地は10.61、R27の[色境界修正とQ2初回](../plans/coastal-runup-progress.md) / [公開C#契約](coastal-runup-v1.md)。signed三角地形、共通水位・厚さ・接触・flow、Geometry／泡／湿りを組み立て、明示光学fallbackを接続した。CPU91・代表GPU15と20秒の実1080p移動共有表示を確認。範囲を制限した描画用swash近似で、SWE・質量保存・実砕波・UE Water全体／参考動画品質は未完成。次は水際／薄膜品質→細泡・砕波のQ3。以下は各時点の履歴。

2026-10-08の描画現在地は10.60。R27水面の参照品質Q0・Q1に、波RMS制作／係数診断、Fragment footprint、CPU-only Source inspectionと実Sceneの主波／素材／雲を追加。[結果・品質残務](../plans/ocean-reference-quality-foundation-progress.md) / [公開契約](ocean-reference-quality-foundation-v1.md)。3視点の1080p共有表示と移動Historyは確認したが、参考動画品質・安定60は未達。次は色境界の診断→遡上・水膜・引き波。全て公開C#／Shader／Pass／Resource／Historyから構成する。

2026-10-08、R27の機能部品と参照品質の差を[海の参照品質ロードマップ](../plans/ocean-reference-quality-roadmap.md)で再評価した。実装現在地は10.59のまま。主波の実振幅・波頭、浅水変形／遡上、泡の細部、同Sceneの反射／集光、素材・Sky、連続水面横断／水中、appearance Temporalを品質の追加工程へ置く。初回FFT／湿り／RGB輸送の確認を、UE Water全体や参考動画の見た目の完成へ拡張しない。Q0・Q1を次に進め、遡上／引き波はQ2として維持する。公開Shader／Pass／Resource／History、明示品質予算・所有保存・診断と動画での受入を全工程の基礎に置く。

2026-10-08の現在地は10.59、R27の[Material field・沿岸の湿り保持と性能](../plans/material-fields-and-coast-progress.md)。[公開C#契約](material-fields-and-coast-v1.md)から一般Compute fieldをMaterial Surfaceへ渡し、同frameのDeferred前依存、泡と湿りの共有History、砂の色／粗さを構成する。公開宣言・Cook・保存・旧版保持・Inspectを維持した限定Windows初回。focused19／CPU Catalog92、1080p Profile180／true NoProfile600、4History・通常転送0・回収を確認。GPU中央値10.404ms／p95 12.111ms、短期66.764FPSだがreply p95 20.026msで安定60未達。十分な遡上／引き波・UE Water／参照映像品質・大容量owned／Console統合は残る。性能は雲・反射、Temporal／出力帯域、host／Present待ちの順。旧10.58のGPU stage重複計上を訂正し、以下の原数値・次工程は時点の履歴として維持する。

2026-10-08の現在地は10.58、R27の[Tidal Cove画質制作](../plans/tidal-cove-progress.md)の1・2初回改善と4の照明接続。[公開水面の法線・泡／屈折confidence](water-surface-appearance-v1.md)から通常C#で構成する。FFT64／細波・雲照明LUT／低解像度輸送・太陽Shadow、1080pの180frame／4History保持・通常画像転送0・回収を確認。GPU stage中央値14.379ms／p95 18.541ms。UE Water／参照品質・安定60・高品質Sceneの大容量owned保存は未完。次の一般Compute→Material binding／Deferred依存と沿岸field・遡上／湿り保持／乾燥を制作ロードマップへ追加した。以下は各工程時点の履歴。

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](../plans/tidal-cove-progress.md) / [公開Live数値更新](render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の現在地は10.56。R27／D6の**泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[公開C#・精度・寿命とConsole契約](foam-motion-console-v1.md) / [詳細結果・残務](../plans/foam-motion-console-progress.md)。world泡・旧頂点・packed Surface・HDRの4 History、明示FrameTransientと完全owned Console Pipelineを既存上限内で組み立てた。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。UE Water全体、全海構成のConsole統合、一般動画品質、長期60FPS、Native全GPU／SDK／他Targetは未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の現在地は10.55。R27／D6の[公開C#・海の追加制作契約](ocean-rendering-priority-v1.md) / [結果・残務](../plans/ocean-rendering-priority-progress.md)。1のchoppy FFT／Jacobian泡、2の2帯域・固定格子LOD、3の同Source Sky／Sun／反射ray Cloudは実GPU確認済み。4の限定旧頂点Motion／Temporal、5のowned海底深度・勾配付き減衰／岸泡、6の平均平面RGB水中輸送、7の有限event ripple／短いwakeは実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。公開C#のShader／Pass／Resource／Historyを使い、既存容量／保存上限を維持する。全海構成のConsole統合／1080p動画・動く海／長期60、一般clipmap／実breaking／physical caustics／透明sprayは未認証で、UE Water全体の完成とは区別する。以下の10.54以前は履歴として読む。

2026-10-08の現在地は10.54。R27の[World泡History・N256 GPU FFT](water-foam-and-large-fft-v1.md) / [結果・残務](../plans/water-foam-and-large-fft-progress.md)。公開Compute／NumericHistoryで泡の蓄積・減衰・移流と同時刻保持を構成し、FFT計算と描画格子を分離した。Clockを含むPlanのみ22、既存の保存・容量上限を維持する。CoreCLR代表149確認（CPU85含む）／実Console25確認passed、N256／格子64／泡64の1080p共有Present、Reload、cold Restartと正常回収を確認。次はchoppy水平変位・Jacobian泡、cascade／LOD、前変形Motionと一般品質。長期60FPS／UE Water全体の完成とは区別し、以下の10.53以前は履歴として読む。

2026-10-08の現在地は10.53。R27の[1080p容量削減・Console統合](water-1080p-console-v1.md) / [結果・残務](../plans/water-1080p-console-progress.md)。一般Attachmentの明示半精度から専用実確保229.92MiBを既存256MiB内へ収め、実1080p共有Present、固定FFT／Tick由来Time、光学値の完全Reload、exact Restartと回収を確認した。次は泡History・choppy FFT・cascade／LOD・前変形Motion・一般品質。長期60FPS／UE Water全体の完成とは区別し、以下の10.52以前の「現在地」「次」は履歴として読む。

2026-10-08の現在地は10.52。R27の[屈折・水深の色・泡・GPU FFT](water-surface-and-fft-v1.md) / [代表結果・残務](../plans/water-surface-and-fft-progress.md)を参照する。1つの同Scene／同View選択Layer、名前付きDepth、空気側のscreen-space屈折・Beer–Lambert減衰・浅瀬／法線勾配の泡、N8／16のGPU radix-2 FFTを公開C#へ接続した。代表保存・GPU・失敗保持・回収を確認したが、1080pの容量、Console全面統合、水中、前変形Motion、一般品質・安定60は後続。UE Water全体の完成とは区別し、以下の10.51以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.51。R27の限定着手として[一般Compute→Geometry・Gerstner海面](compute-geometry-and-ocean-v1.md) / [進捗・残務](../plans/compute-geometry-and-ocean-progress.md)を参照する。公開頂点Bufferから同frameのForward／fused Deferred／Shadowへ接続する一般橋渡しと、少数Gerstner波・解析Normal・Time Uniformによる反射する不透明海面を追加した。FFT／屈折／泡／前変形Motion／岸・水中・LOD／Console全面統合は後続。UE Water全体の完成とは区別し、以下の10.50以前の「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.50。R19の[Console大気統合・地表雲影・Cloud Temporal](development-atmosphere-and-cloud-v1.md) / [結果・残務](../plans/development-atmosphere-and-cloud-progress.md)を参照。完全BundleのDPA1と共有Game View再接続、選択SunだけのBeer–Lambert影、低解像度3 Historyの旧Camera／world anchor再投影を公開C#で接続した。静止world密度の近似で、UE全品質／風／非局所MS／joint transport／安定60の完成ではない。以下の旧「現在地」「次」は履歴として読む。

2026-10-07の現在地は10.49。R19の追加範囲として[大気の背景GPU準備・雲照明LUT](atmosphere-background-and-cloud-lighting-v1.md) / [進捗と残務](../plans/atmosphere-residual-progress.md)を参照する。offscreen Sessionの背景GPU候補準備／idle採用と、公開packed XYZのRetained雲照明LUTを追加した。初回5工程や以前の確認結果は維持し、UE相当品質・共有Console統合・安定60の完成とは区別する。以下の旧「最新」「次」は各工程時点の履歴。

2026-10-07の最新工程10.47: [CPU準備・Compute二出力・共有表示の公開契約](render-60fps-priority-v1.md)／[段階別実測と動画Scene](../plans/render-60fps-priority-progress.md)。最初の4段階にScene typed私有proof／Live最大2件FIFO／Builder exact instance頂点loop receiptを追加。最終v6はCatalog v46／21契約／実32,763bytes。同Product・両FIFOの各600動画Presentで旧Builder検査56.5921→reuse61.1537FPS、入力中央値1.8873→.6440ms。188／567の成功reply host read間隔が16.67ms超で安定60FPS未達。producer1080p／Swapchain1440×810 scaled、NoProfile、scanout未測。追加GPU115／Catalog73確認passed、通常画像転送0・native／NT残存0。DrawのGPU Fenceは維持し、真のGPU複数frame所有／R19全品質／Native全GPU／他Targetは別工程。以前の最新／未実装は履歴として読む。

10.47の最初の4段階（v4時点の履歴）: [CPU準備・Compute二出力・共有Submitの公開契約](render-60fps-priority-v1.md)／[段階別実測と動画Scene](../plans/render-60fps-priority-progress.md)。公開制作経路の同Draw私有準備／全byte再利用、named ComputePair、GBufferImage／center、Postと共有copyの4段階を接続。pair選択時IR19／Plan18、Catalog v45／21契約／32,758bytes。同Productの段階別比較で大気・雲S/T GPU4.74→2.89ms、GBufferImageのnative約65.39MiB減、producer Fence3→2。動画600共有Presentは観測49.71FPSで60FPS未達。追加前v4の結果であり、v5／v6とは別Product。

2026-10-07の最新工程10.46: [再利用LUT・低解像度輸送の公開契約](atmosphere-volume-performance-v1.md)／[主要確認と同条件実測](../plans/atmosphere-volume-performance-progress.md)。R19の大気・雲を一般cached Compute／実EyeのSky View LUT／Depth-aware低解像度RGB輸送へ接続。同Productの1080p producer各240共有Presentで大気＋雲GPU中央値16.50→4.75ms、producer wall33.49→21.61ms、通常画像転送0。60FPSと一般動画品質は未達。薄形状欠落・総native allocation約4.08MiB増、雲lighting 3D LUT／雲影／Temporal／joint transportの未対応を保持する。R19全品質・Native全GPU／他Targetの完成とは区別し、以下の古い最新／未実装は履歴として読む。

2026-10-07の工程10.45: [大気transportの公開制作契約](atmosphere-transport-v1.md)／[主要確認と実測](../plans/atmosphere-transport-progress.md)。GPU透過LUT、local isotropic複数散乱／Lambert ground、背景完全世代、geometry Volume Shadow、Box雲の初回を公開C#へ接続。CoreCLRの保存・候補交換・実GPUと1080p producer／共有Presentを確認した。warm producer中央値33.2229msで60FPS未達。次は再利用LUT／低解像度評価と範囲絞り込み、GPU採用待ち・連続Source政策、雲影／Temporal／joint transport。R19全品質とNative全GPU／他Targetの完成とは区別し、以下の古い最新／未実装は履歴として読む。

2026-10-07の最新工程: [物理大気の公開C#制作](atmosphere-sky-v1.md)／[実測・主要確認](../plans/atmosphere-sky-progress.md)。R19とD1／D2／D3／D5／D8の現在地10.44。球状Rayleigh／Mie単一散乱・任意ozoneと地表遮蔽の同Sourceから、空・直接太陽光・IBL・RGB遠景を公開Shader／Pass／Resourceへ接続。Windows CoreCLR CPU92／GPU12、owned156,394bytes compiler-free cold exact、失敗旧版保持、正常回収と実1080p240frame／通常転送0を確認。一般Cube IR18／Cube Plan16と旧Cubeなしschemaを維持する。雲・複数散乱・動的再Cook・Native全GPU／他Target・長期60は後続で、R19全品質の完成認証とはしない。以下の最新／次は各工程時点の履歴として読む。

最終Catalog v42／21契約／32,537bytesはFog scalar TとAerial RGB T／S、Cube／Capability、Aerial1Pass／追加Bufferなしを明確にしたmetadata修正で、CPU92再確認・描画式不変。計測時32,549bytesとGPU原本を保持する。[実GPU録画GIF](../artifacts/physical-atmosphere/prism-atrium-atmosphere.gif)／[1080p画面PNG](../artifacts/physical-atmosphere/prism-atrium-atmosphere.png)は明示Captureの記録で、通常FPSの測定とは分ける。

2026-10-07の最新工程: [GI更新の同期負荷削減](gi-update-background-preparation-v1.md)／[実測](../plans/gi-update-hitch-progress.md)。R11／A10の現在地10.43。私有CPU準備の背景化とowned GPU全float検査から、開始IPC319／171→17／40ms、採用195／205→122／98msを同条件各1runで観測。CoreCLR対照／改善各34確認passed、旧warm保持・1080p通常転送0・exact Restart・正常回収を維持する。採用sample222／161msは残り、無hitch・長期60・Lumen全品質とはしない。次はfull Snapshot・再検査／reply・audit／consumer・Present境界とproducer世代費用。以下の最新／次は各工程時点の履歴として読む。

2026-10-07の最新工程: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-v1.md)／[進捗と代表対照](../plans/resident-probe-capture-progress.md)。R11／A10とD3／D7／D10の更新経路で、完全Capture世代のRenderer／Deviceとconsumer Device／Swapchainを再利用する。最新現在地は10.42。exact新旧ack、lane世代終了解放、保持liveと固有回収を維持し、CoreCLR対照33／再利用34・API54確認passed。Capture3Renderer→1、Cube全bits一致、採用sample間隔約44〜45%減を確認した。同条件各1runのgate更新全体は約2.14→3.23秒へ悪化し、候補準備中の約1.41秒sample停止が残る。全体高速化・長期60やNative自動GI全GPUを認証せず、次はproducer候補Device／最終Captureと残る停止の分解。一般GI品質／多bounceは後続。以下の常駐化を次とする記述は各工程時点の履歴として読む。

2026-10-07の最新工程: [受理済みSceneの自動GI・Console共有表示](development-automatic-gi-v1.md)／[代表結果](../plans/development-automatic-gi-progress.md)。R11／A10の単一Probe・単一bounceを公開Capture選択／scheduler／generic providerから実Runnerの受理Sceneへ接続し、完全世代を1080p共有表示へ自動反映した。最新現在地は10.41。旧表示継続・strict stale拒否・再起動と回収を確認。常駐Capture／採用待ち削減・一般品質／多bounce／長期60は後続。以下のConsole未接続等は各工程時点の履歴として読む。

2026-10-07の最新工程: [Scene変化からの動的GI](dynamic-gi-runtime-v1.md)／[代表結果](../plans/dynamic-gi-runtime-progress.md)。R11の単一Probe・単一bounceを公開C#のSource／更新policy／background candidateへ接続。最新現在地は10.40。実照明・発光・扉応答、latest-only集約、明示最大ageと旧warm保持を確認した。Console自動scheduler／常駐Capture／一般品質／多bounce／長期60は後続。

2026-10-06の最新工程: [Probe背景更新・Console共有表示](development-probe-background-v1.md)／[結果と残務](../plans/development-probe-background-progress.md)。R10／R11／R13／A10の公開背景準備をPlay継続・段階Asset候補・1080p共有Game Viewへ接続する。最新現在地は制作ロードマップ10.39。host QueueSubmitの初期化時停止と長期60・一般GI品質は別に残る。

2026-10-06の前工程: [予算付きProbe更新と完全世代交換](dynamic-probe-update-v1.md)／[代表結果](../plans/dynamic-probe-update-progress.md)。R10／R13／A10の明示更新を面・texelへ分割し、priority／interval／論理payload上限と排他所有を公開する。現在Source／Revision検査後、最新受理値へrebaseし主照明・追加出力の明示Cube pathへ一括反映する。R11は直接光・発光・geometry変更が間接Diffuseへ反映される単一donor・単一bounceの限定着手。最新現在地は制作ロードマップ10.37。同期spike／連続移動の遅延政策／一般品質・Lumen全体／Console scheduler／長期60は後続。以前の動的Probe・GI未着手の記述は履歴として読む。

2026-10-06の最新工程: [反射点Motion・材質／照明Temporal](screen-reflection-temporal-v1.md)／[主要確認](../plans/screen-reflection-temporal-progress.md)。作者の公開RequirePointを既存共有hit・4 Historyへ接続し、中心hitのrigid Motionとexact source ID／UV／Depth／法線を照合する。受理済み材質・照明・Uniform変更はappearance-changeで派生履歴をcoldにする。最新現在地は制作ロードマップ10.36。中心点の対応はGGX全tap・局所radiance不変を証明せず、次は更新予算付きProbe／動的GI。以下の反射点Motion／照明変化を次とする記述は各時点の履歴として読む。

2026-10-06の前工程: [roughness対応GGX反射filter](screen-reflection-ggx-v1.md)／[主要確認・計測](../plans/screen-reflection-ggx-progress.md)。作者が公開Shader／Pass／Resourceから8／16 sampleを明示構成し、拒否した方向の寄与をProbe fallbackへ残す。実View方向のGGX／Smith kernelと局所平面gatherを区別し、完全visibility積分や一般品質を完成扱いにしない。最新現在地は制作ロードマップ10.35。次は反射点Motion／材質・照明変化とTemporal。以下の「GGXが次」等は各工程時点の履歴として読む。

2026-10-06の制作APIの後続: [影付き追加出力・照明一括Reload・G-buffer guide再利用](surface-lighting-reload-and-memory-v1.md)／[代表確認・計測](../plans/surface-lighting-residual-progress.md)。作者が宣言した出力と更新対象をそのまま実GPU・所有保存へ接続し、固定Pass列や暗黙の成分伝播を制作条件にしない。

2026-10-06の「次は1の制作API整備を優先」で[一般材質の照明成分・SSR／Probe交換](../plans/surface-lighting-authoring-progress.md)を追加。[公開C#契約](surface-lighting-authoring-v1.md)の型付きEmission／直接光全体／間接Diffuse／間接Specular、作者が選ぶ同G-buffer出力から、Specularだけを交換する。Windows CoreCLR20主要確認、2Cameraの全RGB参照、owned cold、未使用非finite候補の旧版保持、通常画像転送0と正常回収を確認。最新現在地は10.33。追加出力のShadowと関連値一括Reloadは後続で、独立Bindingの変更は全候補を再Applyする。次はroughness GGX filter、その後に予算付きProbe／動的GI。2 Probe完全保存容量の延期を維持する。以下の一般材質分離を未実装とする記述は各時点の履歴として読む。

2026-10-06に[R13／A10の色差分解・反射先配置と遮蔽](../plans/probe-colour-and-reflection-placement-progress.md)を追加した。[公開C#契約](probe-colour-and-reflection-placement-v1.md)のGPUなし実hit・donor診断とtyped Box出口を既存SPV／coverageへ接続する。GPU部品再合成は全点一致、色差をCube samplingへ局在したが、旧HDR2条件failedは保持する。新対策10条件は両Runtimeで基準内、Box gateの隠れ寄与削減と正常寄与拒否の代償を記録し、R13全品質やR15 tracing完成へ広げない。次は非AABB補正／明示fallback、斜め法線・Box境界と必要なConsole制作接続。以下の色差分解・配置対策を次とする記述は履歴として読む。

2026-10-06に[R13／A10の反射方向・Box parallax品質評価](../plans/static-probe-reflection-quality-progress.md)を追加した。[公開方向API](static-probe-reflection-quality-v1.md)をForward／Deferredと探索へ接続し、閉じたAABBと斜め壁・柱・戸口の実triangle参照で測定した。平均角度は24.313°→0°／48.701°→5.282°だが、workshop最大140.631°とmiss／隠れたhitを残す。方向13条件は両Runtimeで確認、HDR照合2条件はfailedを保持し、R13の一般品質やR15の実ray tracing完成とはしない。次はHDR差の限定切り分け、重要な反射先のdonor／coverage比較と必要な非AABB補正を選ぶ。以下の反射品質評価を未着手または次工程とする記述は各時点の履歴として読む。

2026-10-06に[SSRの共有hit・Trace負荷削減](../plans/screen-reflection-source-performance-progress.md)を追加した。[公開C#契約](screen-reflection-hit-sharing-v1.md)はhitを一般Float4 Bufferへ保存し、Rawと完全なsource Motionへ共有する。代表GPU区間中央値約18%減、旧ownedと全保持値／RGBA一致・正常回収を確認。追加Bufferのメモリ増と全Post平均の外れ値悪化を保持し、1080p・全品質へ広げない。次は共有容量、薄面／画面端／Depth不連続、GGX screen filter・反射点Motion。以下のTrace重複削減を次とする記述は履歴として読む。

2026-10-06に[R14／A10のSSR hit・反射先filter・Temporal](../plans/screen-reflection-quality-progress.md)を追加した。[公開C#契約](screen-reflection-quality-v1.md)は投影UV追跡、反射先IDの空間tap検査、receiver／sourceのHistory検査をreflection-onlyの公開recipeへ接続する。作者は中間信号・typed Parameterを変更し、材質応答を一度掛けてProbe反射と明示交換する。代表Roomの限定jitter変化はfilter→Temporal約42%減、CoreCLR主要26確認・owned cold／旧状態保持・正常回収を確認した。縞／薄面／画面端、GGX screen convolution、反射点Motionと一般品質は残る。hit-source Passの費用が支配的で、1080p性能／Console新制作操作・他Targetは別工程。次はhit情報共有とsource登録検査の費用削減から進む。以下のSSR合成・filter／Temporalを次とする記述は履歴として読む。

2026-10-06に[R13／R14／A10の実Scene SSR＋Probe合成](../plans/screen-probe-hybrid-progress.md)を追加。[公開C#契約](screen-probe-hybrid-v1.md)の材質応答・反射項交換と明示fallbackをDeferred／作者Passへ接続した。4方式×2Camera、Windows代表13確認。疎ROIではhybridがProbe-onlyより小誤差だが、SSRの縞とhidden0／offscreen1点の制約を残す。一般品質・R15 tracing完成とは分ける。次はhit精度・filter／Temporalと代表品質、2donor完全保存容量は後回し。以下のSSR＋Probe比較を次とする記述は履歴として読む。

2026-10-06に[R13／A10の非AABB補正・fallback比較](../plans/probe-depth-parallax-progress.md)を追加した。[公開C#契約](probe-depth-parallax-v1.md)から保存Depthのtyped補正方向とdonorごとのBox／ray／outsideを構築する。同Workshopではnorthが改善、eastは悪化、誤hit・見落とし・遮蔽制約が残り、明示選択に保つ。両Runtime各105検査・single owned coldを確認したが、2donor TPB2は既存上限で拒否する。R13一般品質・R15幾何tracing完成とは区別する。次はfull SceneのSSR／Probe合成とconfidence／fallback。以下の非AABB補正を未着手または次とする記述は履歴として読む。

2026-10-06に[R10／R13／A10のConsole配置・Capture条件と診断](../plans/development-probe-authoring-progress.md)を追加した。[公開C# author契約](development-probe-authoring-v1.md)から明示Capture Sourceを受け取り、GPUなしInspect、共有6面Bake、作者の完全な照明宣言、単一Deferred lightingの再Cook、owned TPB2候補と一つのAsset transactionへ接続する。初回範囲はWindowsのCoreCLR Console、TPB2、単一Deferred照明Targetの一つのdonorである。CoreCLR Console／CoreCLR Runner、CoreCLR Console／NativeAOT Runner、CoreCLR Console／生成SDK2 CoreCLR Runnerの各26検査passed、通常画像転送0を確認した。候補失敗時は旧Snapshot／frame／warm History／共有接続を保持し、採用した新RendererのHistoryはcold開始する。Source照合は作者が明示提供したpackage／Sceneについての検査で、実Runner Sceneの自動証明ではない。次は反射方向／Box parallax品質の対照評価。自動scheduler、動的GI／多bounce／streaming、一般品質／LLM制作評価、長期60／他Targetは別工程。以下のConsole配置・Capture条件の再authoringを未実装または次工程とする記述は各時点の履歴として読む。

2026-10-06の「次の工程にうつってください」で[R10／R13／A10のCapture共有・積分重複削減](../plans/static-probe-shared-capture-progress.md)を追加した。[公開契約](static-probe-shared-capture-v1.md)の同一SourceのHDR／Depth共有で実Capture12→6面、Renderer2→1、SpecularのDiffuse積分2→1を実装。既存の公開Bake／budget／出所・保存bytesを維持し、実作業量とCapture／Convolution wallを発見できる。両Runtime各139検査、100 payload hash一致、正常回収を確認した。限定同process対照の更新wallは約半分。次はConsoleの配置・Capture条件の再authoring／診断、その後に反射方向／parallaxの実品質。数百msの同期Bakeをframe内更新や動的GIの完成とは扱わない。以下のCapture共有・積分削減を次とする記述は各時点の履歴として読む。

2026-10-06の「一般SceneでのProbe配置・遮蔽品質と更新予算の調整」で[R10／R13／A10の実Scene調整](../plans/static-probe-scene-tuning-progress.md)を追加した。[公開契約](static-probe-scene-tuning-v1.md)のCPU clearance／near clip診断、SPB＋SPVの事前合計予算・明示Bake・実wallを作者へ公開する。斜め壁・細い柱・戸口と実receiverの同world Capture／DeferredでC16／32・bias・近接配置・door更新を比較。両Runtime各95検査、通常転送0・cold復元・正常回収を確認した。有限角度の誤遮蔽と大biasの光漏れを残し、全SceneのGI品質と分ける。次はCapture共有／積分重複削減、Consoleでの配置変更・診断、反射方向／parallaxの実品質。以下の一般Scene配置・実更新budgetを次とする記述は各時点の履歴として読む。

2026-10-06の「ConsoleでProbeと遮蔽Assetをまとめて更新する統合」で[R10／R13／A10のTPB2・paired Asset Reload](../plans/development-probe-visibility-progress.md)を追加した。[公開C#・操作契約](development-probe-visibility-v1.md)の4引数Create／2引数WithProbeがSPB1とexact SPV1を所有し、同配置でCookなしに一つの候補へ交換する。Console／SDKの同pair no-op、不正な片側・古い組合せの旧warm保持、完全保存／別PIDcold復元／Runner再起動・実1080p表示へ接続した。API両Runtime各127、Console3構成各36、旧TPB1 Core経路と公開CLIを主要確認。保存／Texture／wire上限とSource未照合を維持する。次は一般Sceneの配置／角度解像度／bias／parallaxと実更新budget。固定Bake pairと明示receiver写像による表示統合を、GameSceneのCapture品質・動的GI・長期60の認証とは分ける。以下のSPV atomic Reloadを次とする記述は各時点の履歴として読む。

2026-10-06の「実形状に基づく遮蔽判定」で[R10／R13／A10の静的Depth visibility](../plans/static-probe-visibility-progress.md)を追加した。[公開C#契約](static-probe-visibility-v1.md)の実6面first-hit数値Cube／SPV1、exact Probeと現在Source照合、Bind／Factorを既存coverageへ接続する。Forward／Deferredの主要経路・旧warm保持・owned coldを両Runtime各104検査で確認した。有限角度の静的近似で、任意ray／正確な鏡面交差や動的GIの完成とは分ける。Texture上限4を維持し、SPV receiptのないTPB1は明示拒否。次はProbe＋SPV atomic Console／SDK Reloadと一般Scene品質／実更新budget。以下のgeometry visibilityを次とする記述は各時点の履歴として読む。

2026-10-06の「つぎよろしく」で[R10／R13／A10の作者coverage・Bake budget](../plans/static-probe-quality-progress.md)を追加した。[公開C#契約](static-probe-quality-budget-v1.md)のdonor callback、Box／HalfSpaceを既存Diffuse／SpecularとForward／Deferredへ接続する。GPUなし費用見積もり、明示予算、現在Sourceの更新判断と予算付き再Bakeを公開し、既存保存上限を保つ。実2室・戸口・材質2条件・限定Cameraの主要確認と、一般Scene品質・geometry visibilityを分ける。次は実geometry由来のvisibilityの方式と公開Resource／Shader／Pass接続。動的GI／多bounce／streaming・長期60／他Target等は別受入。以下の品質／budgetを次とする記述は各時点の履歴として読む。

2026-10-06の「つぎよろ」で[R10／R13／A10のConsole・SDK Probe Reload](../plans/development-probe-pipeline-progress.md)を追加した。[公開TPB1契約](development-probe-pipeline-v1.md)でowned DPV＋SPB1＋明示Cube Bindingを保存し、同配置のno-Cook交換、同Probe no-op、候補失敗時旧warm保持、完全Snapshot／別PIDcold復元／Runner再接続へ接続する。API両Runtime各154、Console3構成各24、helper138検査と正常回収、公開CLI起動・正常終了を確認した。次は配置／複数donor／visibility・parallaxの実Scene品質とBake／更新budget。自動Bake／watcher、動的GI／多bounce、長期60／他Target等は別受入。以下のProbe Console Reload未実装は各時点の履歴として読む。

2026-10-06の「UEのロードマップに戻って作業を進めて」で[R10／R13の独立Probe保存・再Bake](../plans/static-probe-asset-progress.md)を追加した。[公開C#契約](static-probe-asset-v1.md)のSPB1に全Cube／recipe／Shadow出所を保持し、GPUなしLoad／Inspect、現在Sourceのstale照合、新packageからの明示再Bake、旧Asset保持へ接続する。復元Probeは既存Forward／Deferredで同出力を保つ。Windows両Runtime各201検査・正常回収を確認。次はConsole／SDKのProbe Asset Reload・候補交換と品質／更新budgetで、動的GI／多bounceは別工程。以下の単独codec未実装・Probe保存を次とする記述は各時点の履歴として読む。

2026-10-06の「改善項目を順次実行せよ」で[D7／M3の通常描画最適化](../plans/render-throughput-performance-progress.md)を追加した。公開制作・保存・品質を維持してmetadata／hash／finite scan／Deferred submit／G-buffer culling・連続instancingを軽量化し、CPU確保約56〜58%減、通常SourceのConsole／Native Runner／SDK接続を確認。2／3 PresentとAO／SSR条件fetchは明示選択で、悪化した全wall測定も保持する。実行契約は[こちら](render-throughput-optimization-v1.md)。専用描画thread・producer並列化、全Scene品質・性能、長期60と物理scanoutは別受入。以下のmetadata／逐次Fenceを次工程とする記述は各時点の履歴として読む。

2026-10-05の「Shadow Projectionの値更新とカメラ移動への対応」で[R08の現在値更新](../plans/shadow-projection-values-progress.md)を追加した。公開C#の再Fit／同じMap構成の値setterからMaterial／Deferred／一般Color・Compute・Fogと所有保存へ接続する。Cook／native再確保なし、失敗時旧warm保持、受理済み値と完了DrawをInspectで区別。両Runtime各219検査・正常回収と限定20 raw一致を確認した。次はProbe provenance単独保存・再Bake。一般Shadow品質／1080p更新性能／長期60は別で、以下のProjection候補交換のみ・値更新未実装は各時点の履歴として読む。

2026-10-05の「つぎよろ」で[Shadow付き静的Probe Capture](../plans/shadow-probe-capture-progress.md)を追加した。R08のtyped producerを公開opt-inで6面HDRへ含め、R10／R13の静的Diffuse／GGXとForward／Deferredの公開照明へ接続する。独立Selection Camera、出所／stale、旧既定・保存予算を維持。両Runtime各173検査と正常回収、限定26ファイルのRuntime間全bytes一致を確認した。有限Mapのcoverage・一般GI品質・動的更新は別であり、次はProjection値更新／Camera移動→Probe provenance単独保存・再Bake。以下のShadow付きCapture未実装は各時点の履歴として読む。

2026-10-05の優先科目対応で[少チャネルBuffer・Guide直読・一般Shadow](../plans/render-packed-guide-shadow-progress.md)を追加した。D3／D6の公開数値形式・同frame Guide直読と、R08／R18の一般Color／Compute Shadow sampling・影付きsingle scatteringを公開C#から構成する。旧RGBA32／Material／品質・保存上限を維持し、独自recipe約63.28MiB、Deferred約33.75MiBの実割当削減を別々に確認。両Runtimeの主要経路・保存／失敗保持・正常回収と、Runtime間の限定全bytes一致を確認した。長期安定60と一般品質は未認証。次はShadow付きProbe Capture→Projection値更新→Probe provenance保存・再Bake、Console metadata／逐次Fenceと新Resource統合。以下の少channel／Guide copy／影付きFog未実装は各時点の履歴として読む。

2026-10-05の残務対応で[一時Bufferの実メモリ共有と計測軽量化](../plans/render-transient-and-profile-progress.md)を追加した。D3／D6の実行基盤として、作者が明示する非重複FrameTransientだけをnative slotへ接続し、全finite検査・保持診断・所有保存を維持する。公開AO／SSRの同品質構成で実1080p割当を約31.64MiB削減。opt-in全profileと試験pipe待ちも軽量化した。短時間平均約65 Present／秒と長期安定60を区別する。影付きFog／Shadow Probe Capture、少channel演算／Guide copy削減、動的GIは後続に残る。以下のnative alias未実装は直前工程の履歴として読む。

2026-10-05の次工程で[座標一致・同品質Sampling・公開Imageと環境統合](../plans/render-resources-and-environment-progress.md)へ着手した。D1／D3／D6／D10の基盤として固定順View計算、few-channel float Image、保持／一時寿命、明示Extended Profile、Plan11／Catalog v13／lossless Color DPV6を追加。R08／R18／R13／R10と既存AO／SSR／4 Historyを公開C#で組み合わせる。実装・限定確認と長期安定60／一般品質を区別し、transient native alias、影付きFog／Shadow Probe Capture、動的GIは後続に保つ。

2026-10-05の継続指示で[Cascade → Volume Fog → Scene反射Probe／GI](../plans/graphics-cascade-fog-probe-progress.md)を追加した。R08の1〜4 Map、R18の有限single scattering、R13のScene由来GGX反射とAABB近似、R10のDeferred静的Diffuseを公開C#から構成する。実装・主要経路確認と、各領域全体の品質／動的機能完成を分ける。旧「次Cascade／Volume／specular Probe未実装」は各時点の履歴として読む。

2026-10-05の「Deferred全体のGPU時間計測とメモリ削減」で[R06の全段階計測・容量改善](../plans/deferred-performance-and-memory-progress.md)を追加した。公開Shader／Pass／全Tensor／4 Historyを維持して通常native資源割当108.056MiB削減、Geometry／Lighting／Guide＋PostのGPU時間と区間合計／全spanを記録する。[契約](deferred-performance-and-memory-v1.md)の同製品比較と1080p Console表示・通常画像転送0・正常回収を確認。一般動画品質・長期安定60・Clustered／Hybrid・他Target・LLM制作pilot／DF5の受入は別工程であり、R06全方式の完成としない。

2026-10-05の「Console／Reload統合 よろしく」で[公開DeferredのConsole／SDK接続](../plans/development-deferred-pipeline-progress.md)を追加。R06／D10の限定前進として、owned DPV5／Plan10、実G-bufferの完全診断・製品出所、保持History／Motion非advance、cold復元、Asset Reload／同一codeのRunner再起動とGPU共有再接続、consumer Resizeを確認した。[統合契約・C#例](development-deferred-pipeline-v1.md)を参照。Sample両Runtime／SDK v2 CoreCLR各51検査、各実Present14回・通常画像転送0と正常回収。固定producer1080pの接続確認であり、任意render extent／変更code Reload、全Deferred性能・一般品質・長期60FPS・DF5の制作評価は別確認。下記のConsole未接続・「次Console」は各時点の履歴として読む。

2026-10-05の継続「よろしく」で[同G-buffer guide→AO／SSR／Temporal](../plans/deferred-guides-progress.md)を限定接続した。R06とD6の前進として、Depth／World Normal／作者Roughness／exact Identity／rigid Motion・View、任意packingのowned Guideから既存公開Hi-Z／AO／SSR／空間filter／4 Historyを構成する。標準C#のJob／Graph・現在値DPV5／別PID cold復元・失敗候補保持へ接続し、Windows両Runtime各128検査、実1920×1080 Present各12回・通常CPU画像転送0と正常観測資源回収を確認。[契約と制作例](deferred-pipeline-v1.md)を参照する。数値・保存・提示の主要経路確認であり、4serial submission全体のGPU時間、一般動画品質／安定60FPS／DF5のLLM制作成功率の受入ではない。次はConsole／SDK・Reload／Runner再接続。以下の「明示guide後続」は初回実装時点の履歴として読む。

2026-10-05の継続で[DF3／DF4初回の公開Deferred Pipeline](../plans/deferred-pipeline-progress.md)へ接続。R06の限定構成は公開Job／Graph、作者HDR→独自Color／既存Post／UI／1920×1080実Present、現在Bindingと製品のowned DPV5・別PID再描画まで進んだ。[契約とC#例](deferred-pipeline-v1.md)を参照。Windows CoreCLR／NativeAOT各68検査、実1080p Present各12回・通常画像転送0、owned CLI各2ケースと正常観測資源の回収を確認した。詳細は専用進捗に記録し、R06全方式やDF5の品質／LLM制作・性能受入とは区別する。3serial submissionのGPU timestamp／barrier記録はPostだけ。次は明示guide→AO／SSR／Motion等とConsole。SDK／Resize／Reload、他Target／安定60等は未確認。以下のPost／Job未接続記述は各時点の履歴として読む。

2026-10-05の継続で[公開DF2独立HDR照明](../plans/deferred-lighting-progress.md)を追加。作者のtyped ComputeがG-bufferからDirect／Cube IBL／1Directional Shadow／独自式を合成する。Windows両Runtimeの主要経路・製品の別PID再描画・正常回収を確認した。R06はG-buffer＋照明の限定基盤まで進み、Post／Present／制作Job／全構成保存・Consoleが次工程。下記のDF2未実装は各時点の履歴として読む。

2026-10-05の実装依頼により、[Deferred DF0／限定DF1](../plans/deferred-gbuffer-progress.md)の共通Surface／可変packing／実Vulkan G-buffer producer／CLI・所有製品を追加。Windows両Runtimeの主要経路を確認した。[契約](deferred-gbuffer-v1.md)に示す最初の範囲であり、独立画面照明・Post／Present・制作Job／ConsoleまでのDeferred全体やR01等の全機能完成ではない。DF1読者側＋DF2を次の共通基盤とする。

作成・公式資料確認: 2026-10-03（日本時間）。設計提案 v1.18 / 制作設計・優先順の更新: 2026-10-05。比較UE版と外部資料の確認日は今回変更しない。

2026-10-05に[Deferred制作lane DF0〜DF5](../plans/llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)を追加。現行公開APIを読み取り、Surface／照明の分離、公開Raster／MRT／Image、独立HDR出力、画面側Light／Cube／Shadow Binding、所有保存・診断の不足を実装順へ分解した。R01／R02／R03／R05／R06等の追加計画であり、Deferredの実装・実GPU確認ではない。

今回の追加は[公開Directional Shadow](../plans/directional-shadow-progress.md)。1灯の名前付きDepth producer・型付きVisibility・Light別Direct・Nearest／3×3 PCFを実Graphと所有保存へ接続した。次は[独立projection／Depth ResourceからのCascade](shadow-resource-extension-plan.md)。AO／SSR統合、静的Probe GIと同様に公開Shader／Pass／Resourceで組み立てる。Lightmap・動的GI、画面外反射・Volume、大規模化・RT、一般品質／長期性能・他Targetは後続。

長期目標は、UEの全機能に相当する制作・実行能力を、LLMが扱いやすいC#エンジンと開発環境で実現すること。描画の小さな効果一覧へ目標を縮めず、素材作成、ワールド制作、ゲーム実行、診断、共同制作、配布まで追跡する。描画開発の構成は[LLM向け描画開発環境の設計](llm-rendering-development-architecture.md)を参照する。

これは将来の設計目標と不足項目を保存する文書であり、全機能の実装済み宣言、文書だけを根拠にした全工程の着手指示、104週以内の達成保証ではない。[原104週計画](../plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md)は改変せず、この上位目標との差を追加Backlogとして扱う。初回作成は文書だけだった。その後の明示依頼による実装は各進捗と下の現在地へ反映する。

## 比較基準と「同等」の意味

UEの機能対応に加え、[自然環境の代表シーンと距離・時間品質](../plans/nature-world-expression-roadmap.md)を作品側の評価軸にする。参考作品に見られる体験を目指す設計であり、Apexの内部方式や特定のUE機能を採用すること自体を画質達成の条件にはしない。従来の比較版・Target別受入と未達項目は維持する。

比較基準はUE 5.8。確認時点のEpic公式[What's New](https://dev.epicgames.com/documentation/en-us/unreal-engine/whats-new)が「Unreal Engine 5.8 Documentation」と5.8 Release Notesを掲載している。以下の公式URLは更新されるため、将来の正式な能力カタログには参照版・確認日・機能のStable/Beta/Experimental区分も保存する。

本書は主要領域を横断する初期マップであり、UEの全API・全公式Plugin・全設定を網羅し終えた一覧ではない。「UE全機能相当」の完了判断には、後述する版を固定した詳細カタログと抜けの監査が必要になる。UE側の新規機能を追う場合は比較版を更新し、追加項目・廃止項目を記録する。比較版を無断で動かして完成条件を変えない。

|観点|目指す内容|区別して管理する内容|
|---|---|---|
|機能同等|同じ制作課題を解決し、要求された画像・動作・品質・性能を対象機で達成できる|同名のPassや空のAPIがあるだけでは達成しない|
|制作同等|作成→編集→プレビュー→診断→保存→配布を利用者が完遂できる|C#ソース中心の操作とUEのGUIは同じ見た目である必要はないが、解決できる課題を落とさない|
|LLM向け能力|型・単位・資源・依存・出所を機械可読にし、CLI/MCPから限定変更と検証ができる|GUIを隠しているだけではLLM向け設計の完成としない|
|実装方式|C#がCPU側を所有し、型付きShader表現・RenderGraph・GPU Shaderで構成する|Lumen/Nanite等と同じ内部実装であることは機能同等の条件とは分ける|
|UE互換|API、Asset、Project、Plugin、通信形式ごとに独立した互換要求と試験を定める|機能同等からUObject/Blueprint/.uasset/.uproject互換を推論しない。互換目標の採用範囲は未決|
|利用権・外部サービス|配布可能な実装・Asset・モデル・SDKとその由来を管理する|UE/Fab/第三者Pluginの存在から、このエンジンでの再配布権や接続済みを推論しない|

標準機能、公式Plugin、外部SDK/サービス、第三者拡張はカタログ上で区分する。後回し・権利確認待ち・機種未確認は未達として保持し、目標から消さない。対象機でUE自身が使い分ける描画方式も比較条件へ含める。[Mobile Rendering Features](https://dev.epicgames.com/documentation/unreal-engine/mobile-rendering-features-in-unreal-engine)

## 現在地

2026-10-04の継続で[公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-v1.md)を追加。S3 / S5、R12 / R14とD1 / D2 / D3 / D6 / D10の限定前進として、固定1〜512 extentのFloat4 / None Bufferを公開Computeでmin / max / anySurface / allSurfaceへ縮約し、NPOTを元texelのlevel対応で扱う。IR schema12の条件付きSamplingは実fetchを分岐内に置き、falseで明示fallbackを返す。固定UVのDepth単調性queryは正slopeとno-poleを判定し、実Nearest texel中心で復元したminimumのViewDepthとrayを比較する。証明不能なら通常Depth取得へ戻る。SSRは最初の同texel bracketをmarch後に一回binary refinementし、独立した旧coarse hitをfallbackに保持する。3×3空間filterはDepth / World Normal / exact ObjectIdを照合し、SSRのRGB / Confidenceを正規化、中心current missを0に保つ。旧IR / ABI / sourceと既存予算を維持する。実GPUの最終結果・確認範囲は[専用進捗](../plans/screen-space-quality-progress.md)に従い、成功数や全域の完成認証は本書で先取りしない。これは点ごとのHi-Z cullであり、階層ray traversalや性能改善の認証ではない。以下のHi-Z / refinement / denoise未実装・「次」は各時点の履歴として読む。

2026-10-04の継続「よろしく」で[公開Temporal AO・SSR](temporal-screen-space-effects-v1.md)を追加。R12 / R14とD1 / D2 / D3 / D6 / D10の限定前進として、Motionとexact Surface Identity、同一Nearest donorのDepth / World Normal Guideを使い、AO visibilityとSSR Radiance / Confidenceを公開Color / 数値Compute / Historyへ別々に蓄積する。SSR current missは即0とし、作者が型付き合成・Store・Resetを宣言する。新操作のみIR schema11、Motion-only schema10 / ABIとPlan8、最大4 Historyを維持する。Windows両Runtime各76検査と旧Motion / TAA各50検査、AO / SSR独立Resolve差0、旧warm失敗保持、現在値の所有DPV3 397,363 bytes・別PID cold復元と各15 Rendererの正常資源回収を確認。[結果と残務](../plans/temporal-screen-space-effects-progress.md)を参照。制御信号のフレーム間差二乗比約0.04は限定fixtureの結果で、一般動画品質・性能の受入と分ける。可視Surface再投影の限定で、反射元Motion / 画面外反射、Hi-Z / refinement / 空間denoise、Console / SDK / 他Targetは後続。以下の時間方向未実装・「次Temporal AO / SSR」は各時点の履歴として読む。

2026-10-04の継続「次よろしく」で[公開Motion・数値History・TAA](temporal-rendering-v1.md)を追加。D6 / R17とD1 / D2 / D3 / D7 / D10の限定前進として、現在可視点→前完了frameのUV・device Depth・validity、pixel jitter、前Camera・rigid object世代、数値Depth HistoryとNearest TAA resolveを標準C#のColor / 数値Compute / Storeへ接続した。作者が合成順と履歴 / Resetを宣言し、IR schema10 / Plan schema8、Inspect、候補交換、所有保存・cold再開へつなぐ。Windows両Runtime各50検査と関連制作各128検査、Motion / TAA独立参照、旧warm保持、別PID cold復元と正常資源回収の[結果・残務](../plans/temporal-rendering-progress.md)を参照。単一View・不透明rigidの限定で、skin / deformer / 透明、TAAU / TSR、Temporal AO / SSR、Console / SDK / 1080p / 他Target、動画品質・性能は後続。以下のMotion / TAA未実装・「次」は各時点の履歴として読む。

2026-10-04の「次よろしく」で[公開View座標・AO・SSR](screen-space-effects-v1.md)を追加。R12 / R14とD1 / D2 / D4 / D6 / D7 / D10の限定前進として、任意UVからのWorld位置復元 / 元VP投影 / Texel中心 / Orthographic入射方向、current-frame AOとSSRのhit / confidenceを標準C#でColor / 数値Computeへ組み立てられるようにした。固定Passではなく公開式で合成し、IR schema9 / Plan schema7 / 現在値の所有DPV3・別PID復元・失敗時の旧版保持へ接続した。Windows両Runtime各58検査、関連制作各128検査と正常資源回収の[結果・残務](../plans/screen-space-effects-progress.md)を参照する。Hi-Z / denoise / 時間方向 / planar / 画面外反射、今回のConsole / SDK / 1080p統合確認と性能は後続。次はMotion / jitter / 前frame Camera・Object / 再投影の公開契約を選ぶ。以下の未実装・「次」は各時点の履歴として読む。

2026-10-04の「その順で実装よろしく」で[公開Normal map・複数Light・静的環境IBL](material-lighting-environment-v1.md)を追加。R03 / R04 / R05 / R07 / R13とD1 / D2 / D4 / D8 / D10の限定前進として、derivative TBN、最大16 Directional・Point・Spot、HDR Cube / mip / 静的Diffuse・GGX IBLを標準C#制作Job・実GPUへ接続した。LightingRadianceで作者の照明式を合成し、現在Bindingの所有DPV3・別PID復元を確認。Windows両Runtime各88検査、関連制作各128検査と正常資源回収の[結果・残務](../plans/material-lighting-environment-progress.md)を参照する。新Light Shadow / 動的Probe・GI / 一般Cube Stage / MikkTSpace、今回のConsole / SDK / 1080p統合確認と性能は後続。次の候補は公開AO / SSRから必要依存を選ぶ。

2026-10-04の「次よろしく」で[公開Normal / Roughness Sampling](render-surface-data-v1.md)を追加。D6 / R06とD1 / D2 / D4 / D7 / D10の限定前進として、照明の最終World Normalと作者Roughnessを同UV Depthと共にゲーム側C#のColor / View / Computeへ公開した。必要時の第三MRT、schema6、所有保存 / 別PID復元、既存制作Jobへ接続し、Windows両Runtime各65検査と関連制作各128検査を確認。[結果と残務](../plans/render-surface-data-progress.md)を参照する。Motion / 再投影 / 一般Image、AO / SSR / GI、他Target RuntimeやS3全体の完成は後続。

2026-10-04のユーザー方針に沿った設計確認は[標準C#による描画制作ロードマップ](../plans/llm-rendering-authoring-roadmap.md)へ保存した。その後の明示依頼で[制作APIの限定実装](../plans/rendering-authoring-workflow-progress.md)を追加。型付きScene編集・Shader値/接続と、同期Cook/Binding/候補反映/現在値保存、限定探索/共通修正診断を実GPUへ接続した。次は制作pilot/変更API残務とNormal/Roughness等の画面データ、その後に必要なResourceと一般Light/照明へ接続する。以下の表は限定実装を現在地として記載し、制作の成功率・修正回数・操作数・完成時間は新プランの評価で測る。他Target実行や全制作Jobの完成ではない。

2026-10-04の後続で[一般Compute・Copy](general-render-passes-v1.md)と[Target宣言移植性](render-target-portability-v2.md)を追加。R02/R06・D2/D3/D7/D8/D11の限定前進として、独立extentの数値Bufferと実GPU Copyをゲーム側で組み、Console/SDK保存・1080p表示へ接続した。Linux/Android/Quest3はoffline Compile、Apple/SDK/XRは明示的な不足診断であり、Windows以外のRuntime完成ではない。[確認結果と残務](../plans/general-render-passes-progress.md)を参照する。任意Geometry/Image/layout/dispatch/並列実行、高度な照明、他Target Runtimeは後続。

2026-10-04の新規引継ぎ案に従い、[公開Forward・Target構成](render-target-composition-v1.md)を追加した。要求・実Device能力・Profileから既存Forward/独自Color Shader/Postを生成し、Windows標準/軽量を同じScene/Materialへ適用する。R02/R06とD2/D3/D7/D8/D11の限定前進で、[主要経路と残務](../plans/render-target-composition-progress.md)を参照する。任意Geometry/dispatch、一般Resourceの生成/alias/並列化、新方式・他Targetは後続。この共通契約の上で画面データ/Light/高度な照明へ進める。

2026-10-04の継続で[公開Material Program / Binding v3](material-program-bindings-v3.md)を追加。ゲーム側から材質ごとにProgram・numeric Uniform・名前付きTextureを接続し、実Forward / Shadowと所有DPV3・Console / SDK・Inspectへ到達する。R03/R04とD1/D2/D4/D10の限定前進。Windows両Runtime Direct各45検査、Console3経路の保存 / 別Runner復元と各1080p実Present8回・通常画像転送0を[主要経路確認](../plans/material-program-bindings-progress.md)した。一般Closure / Tangent / Buffer / 透明 / 高度な照明は後続であり、方式自由の完成とはしない。

2026-10-04の継続で[公開Opaque Material Surface](material-surface-v2.md)を追加。ゲーム側の同一型付きGraphからBaseColor/Metallic/Roughness/Emission/World Normalを構築し、schema4と新ABIを実Forward/HDRのGGXへ接続する。R03/R05/A03とD1/D4/D10の限定前進。最終Directは両Runtime各62検査成功。初回統合のalpha透視補間をSurface専用flat入力へ修正し、Core/Native/SDKのConsole保存・別Runner復元、各1080p実Present8回・通常画像転送0を確認した。[Surface進捗](../plans/material-surface-progress.md)を参照する。この後、上記Material Program / Bindingを追加済み。5属性と複数Programを一般ClosureやDeferredの完成とはしない。

2026-10-04の継続で[公開View入力](render-view-inputs-v1.md)を追加。LLMが描画全体を公開APIで組み立てる方針に従い、同pixelのWorld位置・光軸深度・Eye距離・面validityを型付きShaderへ渡す。独自の距離Fogはゲーム側の式としてCookし、既存Color DAGへ組み立てる。D5/D6とR18の限定前進であり、一般View、Normal/Motion、GI/SSR/体積Fogの完成ではない。実施範囲は[View基盤の進捗](../plans/render-view-progress.md)を参照する。

[History付きConsole](development-history-v1.md)も保存・別Runnerのcold再蓄積へ接続済み。GPU cache pixelsは保存しない。[1080p共有Present](../plans/development-gpu-game-view-progress.md)と[device-local配置](../plans/pipeline-memory-progress.md)を通常経路へ追加した。以下の初期設計時の「History/Present未実装」は各時点の履歴として読む。

実装状態は[現在の週](../plans/current-week.md)、[P6進捗](../plans/p6-progress.md)、[描画pipeline進捗](../plans/render-pipeline-progress.md)、[型付きShader](../plans/shader-authoring-progress.md)、[Material/Textureと工程1〜8の継続](../plans/rendering-expansion-progress.md)に従う。本書の「限定」は、その資料にあるWindowsの限定契約・主要経路確認を指す。機能全体やUE相当品質の完了を意味しない。「未」は、その能力を本エンジンで実装・検証した証拠がないこと。「設計」は将来提案を指す。

|既存範囲|確認できる現在の能力|そのまま拡大解釈しない範囲|
|---|---|---|
|Forward基盤|opaque metallic-roughness、直接光GGX、定数Ambient、限定Shadow、frustum culling/sorting/instancing、CPU skin参照、Color/Depth/ObjectId診断。公開SurfaceのNormal map、最大16灯、静的IBL / Scene-local Diffuse Probeを追加|透明・動的GI・大量light・大規模worldの完成ではない。新LightのShadow / Cascadeは次の公開Resource工程|
|Material/Texture追加|Vertex/Fragment C# DSL・IR・固定Cook、owned RGBA8 2D/mip/filter/address、Opaque Surface・derivative Normal map・合成可能なLightingRadiance、HDR Cube全mip・静的IBL。現在BindingのDPV3保存/別PID復元・候補交換・実製品SHA/IR Inspect|最大8 named Program・材質ごと16 numeric / Texture2DとCube合計4 slot。旧SurfaceのConsole統合は確認済み、新Light/Cube構成の統合は別工程。一般Closure、作者Tangent/MikkTSpace、任意Buffer/Image、3D/圧縮/streamingは後続|
|Graph/資源|resource access/lifetime、単一writer、実barrier/fence、Pass/timestamp/資源診断|単一queue・同期完了。subresource、alias、async compute、一般history管理は未整備|
|公開描画構築|ID/typed Scene編集、色DAG、typed numeric Parameter、Texture/中間色/Depth Sampling、GPU History、所有保存・別Runner cold再開、Opaque Surface、最大8 Material Programと16 Uniform / 4 Texture Binding。公開Forward、独立extentのFloat4 / None Buffer・Compute/Copy、同期C#制作Job/開発Cook。数値History / rigid Motionに公開Hi-Z、条件付きfetch / IR12を追加。今回の最終確認は専用進捗|一般Image / mip / subresource、Buffer layout / atomic / 任意dispatch、一般Closure、複数Geometry / View、一般変形の再投影、watcher/Console制作Job UIと他Target Runtimeは後続|
|公開View入力|単一ViewのWorld位置・光軸深度・Eye距離・validity、任意UVの位置復元・元VP投影・Texel中心・入射方向、Normal / Roughness Sampling。実GPU・CLI/Inspect、ゲーム側のFog / AO / SSR式。rigid Motion / pixel jitter / 前Camera・pose、exact Surface Identity / Temporal GuideにDepth単調性の安全query、同texel SSR精密化と空間filterを追加|現在Depth・単一View・不透明rigid。skin / deformer / 透明・複数View、反射元Motion、空間・時間統合、体積散乱と時間方向品質の受入は後続|
|新pipeline|16..512の独立内部/出力extent、RGBA32 float HDR、5×5 Bloom、露出/彩度/contrast、Reinhard→sRGB、基本方向FXAA、bilinear、最後のUI矩形。公開数値Depth HistoryとNearest TAA resolveを追加|最終出力はSDR RGBA8。HDR表示機器出力、一般解像度、TAAの動画品質 / mask / exposure、TAAU / TSR、色管理全体は後続|
|Neural|実学習済みFSRCNN-small x2、固定package/演算、C#参照とVulkan推論、任意選択|入力16..256・出力正確に2倍。一般モデル・時間方向再構成・画質優位を示さない。今回の比較はbilinearが上|
|開発操作|CLI project create/open、別Runner Console、限定Data/Asset/Shader/Code更新、失敗保持、入力記録/Save/状態復元、検索/Context/MCP、Texture v2。[後続のPipeline保存](../plans/development-pipeline-progress.md)でowned Material/Post/settings、linear Texture、Preview/完全診断/別PID復元とCLI openを追加|診断Consoleは同一extent16〜256。ColorPlan/History宣言はDPV2へ保存し、GPU Game Viewは1920×1080へ独立表示。Neural/任意extent、一般Editor/任意State/全platformは後続。[限定仕様](development-pipeline-v1.md)|
|可視比較|Windows CoreCLRで3D比較デモ、Bloom/Color/FXAA/All/任意Neuralの切替|提示デモの上限30回/秒。60FPS・swapchain Present・NativeAOT可視demoの認証ではない|

新pipelineの両Runtime各132検査と実GPU主要経路は上記進捗の限定範囲。P6保存点、追加の主要経路確認、全Target正式受入を区別する。Windows成功をMetal/Mobile/XRへ転用しない。一般PhysicsのW29〜64、原計画G2/G5/G6/G7/G8の未達は[現在の週](../plans/current-week.md)に残る。

## 共通依存

下表は将来の依存を表す。番号は週や実装済みModule名ではない。機能ごとに必要な部分だけを採用し、例えばlightmap GIへ先にGBufferやray tracingを必須化しない。

|ID|基盤|将来必要になる内容|
|---|---|---|
|D0|能力カタログ|比較版、subfeature、Target、入力/出力、品質・性能・制作課題、証拠、未達理由を固定する|
|D1|型付きShader表現|演算/制御/sampling/stage/型/座標系/色空間の検査、再利用関数、特殊Slang経路、source map、reflectionとbinding生成|
|D2|GPU資源|2D/3D/cube/array、mip/layer/view、sampling/storage、圧縮/深度/float形式、upload、budgetと能力照会。現在はRGBA8 2Dの複数mip・1 layerと、独立extent / usage / 単一writerのFloat4数値Buffer・実Compute/Copyまで追加|
|D3|RenderGraph|resource version、subresource access、external/history、resize/reset、複数view、最後のwriter、同期・retirement。最適化としてalias/並列記録/複数queueも追加する|
|D4|Asset/cook|一般mesh/material/texture/animation/volume、importer版、依存hash、再import、圧縮・mip生成、共有cache、配布とmigration|
|D5|RenderWorld/View|camera/単位/座標/normal、可視性、動的geometry、複数view、origin-relative変換、simulationとの明示的な境界|
|D6|画面データと履歴|Depth、Normal/Roughness、rigid Motion、jitter、前frame camera/object、exact Identity / Guide、数値Historyを限定追加。[10.55の公開旧頂点Motion／Temporal契約](ocean-rendering-priority-v1.md) / [進捗](../plans/ocean-rendering-priority-progress.md)ではfull-precision surface UVと成功した旧GPU頂点／旧Cameraを使うidentity-Worldの固定indexed格子を実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。typed Motion／受理済みSurfaceからTAAへ接続する。公開Hi-Z・安全な点cull・同texel refinement・空間filter、既存History／Pass予算を維持。mask / exposure / 一般変形・複数Viewは後続|
|D7|提示と実行性能|swapchain/Present、frame pacing、複数frame in flight、非同期転送、device-local配置、CPU/GC・GPU・VRAM計測|
|D8|照明データ|一般light/単位、環境cube、probe、lightmap/bake、照明更新/無効化、空・volumeとの結合|
|D9|空間表現|BVH/acceleration structure、distance field、cluster/LOD、occlusion情報、streaming、world partition。方式ごとに選ぶ|
|D10|制作データ/取引|型付きScene/Asset/設定、stable ID / handle、自然な値・構造変更、Revision、Undo/Redo、依存Cook/Binding生成→候補検証→公開、保存/復元・共同変更。既存候補Session/owned保存を制作Jobへ統合する|
|D11|Target能力|Vulkan/Metal等のBackend、format/feature/SDKの対応表、device profile、品質選択・fallback、実機/署名/配布|
|D12|評価と由来|独立参照・固定scene・holdout・動画、数値/画質/ちらつき/速度・memory予算、同じ制作課題の成功率/修正回数/操作数/完成時間、license、失敗記録、承認baseline|

Shader表現は「一画素/一頂点/一tensor要素の計算」を、RenderGraphは「資源とPassの実行関係」を扱う。GI・反射・fog等の高水準機能は、この両方に加えて必要な照明/空間データを提供する。DSLだけを増やして機能完了とはしない。UEのGraphにも依存検査・lifetime・同期・診断の役割がある。[Render Dependency Graph](https://dev.epicgames.com/documentation/en-us/unreal-engine/render-dependency-graph-in-unreal-engine)

## 描画能力の対応表

各「主要受入条件」は将来の試験設計の入口。scene、Target、値の許容幅、p95 GPU/CPU時間、VRAM、表示予算は実装・測定前に具体化する。UEの名称は比較項目の識別であり、本エンジンのAPI互換や同方式採用の宣言ではない。

### 基盤・素材・照明

|ID|UE側の比較項目 / 長期目標|現在|依存|主要受入条件|
|---|---|---|---|---|
|R01|RHI相当のgraphics/compute/copyと資源機能|限定Vulkan|D2/D7/D11|形式・view・usage・能力不足を診断し、対象Backendで同じ契約を実行。device loss/復旧も別試験|
|R02|[RDG](https://dev.epicgames.com/documentation/en-us/unreal-engine/render-dependency-graph-in-unreal-engine)相当のPass構築・実行最適化|公開色DAG/Forward producer、限定数値Buffer/Compute/Copy、実barrier、所有保存。一般Image/subresource/alias/並列化は後続|D3/D7|未宣言access/寿命違反を拒否し、実barrierと計画を対応づける。alias/並列化後も画像と回収が同値|
|R03|[Material/Functions/Instances](https://dev.epicgames.com/documentation/unreal-engine/unreal-engine-materials)相当の素材プログラミング|Compute/Postと限定opaque MaterialのVertex/Fragment DSL・5出力Surface IR・関数合成/Cook。最大8 named Program / 材質ごと16 numeric Uniform・4 Textureを追加。一般ClosureとMaterialへの数値Buffer Bindingは後続|D1/D4/D10|関数合成、型エラー、パラメータ変更、stage制約、生成Shader位置をCLIと可視環境で追える|
|R04|一般texture、mip、filter、圧縮、virtual texture|RGBA8 2D 1..1024、sRGB/Data・CPU mip・nearest/linear clamp/repeat。HDR RGBA32F Cube 1..64・全mip所有/linear samplingをFragment Surfaceへ追加。圧縮/VT/一般Cube Stageは後続|D2/D4/D11|色/data区分、mip/圧縮精度とmemoryを比較。streaming欠落時の表示・再公開が安定する。[VT](https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-texturing-in-unreal-engine)|
|R05|[PBR](https://dev.epicgames.com/documentation/en-us/unreal-engine/physically-based-materials-in-unreal-engine)・normal/emissive/anisotropy/coat/SSS、[Substrate相当のlayer合成](https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-substrate-materials-in-unreal-engine)|opaque基本PBRのauthored BaseColor/Metallic/Roughness/Emission/World Normalにderivative TBN / Data Normal mapと作者LightingRadianceを追加。一般Closure/layer合成は後続|D1/D2/D4/D8|各材質を独立参照patchと複数照明で比較し、energy/単位・合成順・色空間と限界を公開|
|R06|Forward/Deferred/clustered等の品質別描画方式|公開Forwardと要求/Device/Profileからの生成、Windows標準/軽量。Deferredは公開G-buffer＋typed Compute照明→Job／Graph・Post／UI／1080p実Present・owned Plan10／DPV5へ限定接続。同G-bufferのDepth／Normal／Roughness／exact Identity／rigid Motion・Viewから公開AO／SSR／空間・Temporal／4 Historyの主要経路と所有復元を確認（[guide進捗](../plans/deferred-guides-progress.md)）。[Console／SDK統合](../plans/development-deferred-pipeline-progress.md)は完全診断・Asset Reload／同一codeのRunner再接続・固定producer1080p／consumer Resizeを確認。変更code Reload、DF5品質・性能・LLM制作評価、Clustered／Hybrid等は後続。[DF0〜DF5制作計画](../plans/llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)を参照|D1/D2/D3/D4/D5/D6/D7/D8/D10|同じ対応Scene／MaterialでGeometry→作者指定G-buffer→独自照明→画面効果→Postを公開C#から制作し、意味／品質差・保存／診断を確認。透明／MSAA／Hybridは別契約。[Forward](https://dev.epicgames.com/documentation/en-us/unreal-engine/forward-shading-renderer-in-unreal-engine)|
|R07|Directional/Point/Spot/Rect/Sky、物理単位、IES/light function|所有最大16 Directional/Point/Spot、線形RGBと強度・距離・角度、GGX/減衰/cone、値変更でnative保持を追加。Rect/IES/light function/新Light Shadowは後続|D1/D5/D8|距離/角度/面積/色温度の対照、複数light、editor→実行一致、予算超過診断|
|R08|従来Shadow、cascade、local light、接触影、bias/filter|公開1灯Directionalの1〜4独立Depth／Camera split・Fit・texel snap・境界blend、Forward／Deferredと一般Color／Computeのtyped visibility、Nearest・3×3 PCF／owned保存。[Cascade契約](cascaded-directional-shadow-v1.md)／[同じMap構成の現在値更新](shadow-projection-values-v1.md)。Camera移動→明示再Fit／setterは再Cook・native再確保なし。構造変更は候補交換。local light／接触影／一般品質は後続|D2/D3/D5/D8|近遠・移動・薄いgeometry・camera切替で漏れ/ちらつき/予算を評価し、品質profileを保存|
|R09|[Virtual Shadow Maps](https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-shadow-maps-in-unreal-engine)相当の大規模高精細影、ray shadow|未|D2/D3/D8/D9|page/cache更新、動的caster、soft shadow、memory上限と従来経路fallbackを比較|
|R10|[焼き込みGI](https://dev.epicgames.com/documentation/en-us/unreal-engine/global-illumination-in-unreal-engine)、lightmap/irradiance probe|[Scene-local静的Diffuse Probe](../plans/static-diffuse-probe-progress.md)の6方向実HDR・cosine積分・1〜2 donor合成をForward／Deferredで利用可能にした。[宣言Shadow付きCapture](../plans/shadow-probe-capture-progress.md)と[独立SPB1／recipe・出所保存／明示再Bake](static-probe-asset-v1.md)を追加。現在Sourceのstale検査とCube／IR所有保存。[TPB1／Console・SDK明示Probe Reload](development-probe-pipeline-v1.md)を追加。[作者coverage／Bake budget](static-probe-quality-budget-v1.md)と[実Depth由来の静的visibility／SPV1](static-probe-visibility-v1.md)と[TPB2／paired Console更新](development-probe-visibility-v1.md)と[実Scene配置／pair更新予算](static-probe-scene-tuning-v1.md)と[共有Capture／積分削減](static-probe-shared-capture-v1.md)を追加。さらに[Console配置・Capture条件の再authoring](development-probe-authoring-v1.md)で、作者の完全なC#照明宣言を単一Deferred lightingだけ再Cookし、owned TPB2候補へ接続した（[限定進捗](../plans/development-probe-authoring-progress.md)）。有限角度近似、cap4。任意ray／多bounce／Lightmap／一般Scene品質は後続|D2/D4/D8|間接diffuse/color bleed/遮蔽を参照と比較。bake→編集無効化→再bake、動的object補間を確認|
|R11|[Lumen相当の動的GI](https://dev.epicgames.com/documentation/en-us/unreal-engine/lumen-global-illumination-and-reflections-in-unreal-engine)|限定実装: 単一donor・単一bounceの[Scene更新・集約・明示age](dynamic-gi-runtime-v1.md)と[Console自動GI／1080p共有表示](development-automatic-gi-v1.md)。一般品質・多bounce・Lumen全体は未|D3/D5/D8/D9、方式に応じD6|light/emissive/geometry変更後の反応、屋内外、漏れ、時間方向安定性、更新遅延とbudgetを測る|
|R12|SSAO/GTAO/distance-field AO等の遮蔽|公開hemisphere AO、Surface一致3×3 filter、Motion / Depth / Normal / exact IdentityとAO別Historyを[空間＋Temporal helper](../plans/spatiotemporal-screen-space-progress.md)へ統合。作者が中間producer / 合成 / Parameterを編集。実1080p / Console / SDKへ接続。GTAO / 空間AO、一般動画品質は後続|画面方式D6。統合は既存History / Pass予算、必要時の一般Image / mip・独立extent。空間方式D9|接触・薄い面・遠景・動的objectの過遮蔽/haloを評価。GIとは別の寄与として調整可能|
|R13|[環境反射/IBL/capture probe](https://dev.epicgames.com/documentation/unreal-engine/reflections-captures-in-unreal-engine)|HDR Cube全mip・GGX prefilter・解析split-sumに[Scene specular Probe](static-specular-probe-v1.md)を追加。[宣言Shadow付きCapture](shadow-probe-capture-v1.md)、Forward／Deferredの1〜2 donor・距離fade／overlap／outside・AABB近似parallax、[独立SPB1全mip／recipe・出所保存／明示再Bake](static-probe-asset-v1.md)とCube／IR所有保存。[TPB1／Console・SDK明示Probe Reload](development-probe-pipeline-v1.md)を追加。[作者coverage／Bake budget](static-probe-quality-budget-v1.md)と[実Depth由来のdonor visibility／SPV1](static-probe-visibility-v1.md)と[TPB2／paired Console更新](development-probe-visibility-v1.md)と[実Scene配置／pair更新予算](static-probe-scene-tuning-v1.md)と[共有Capture／積分削減](static-probe-shared-capture-v1.md)を追加。さらに[Console配置・Capture条件の再authoring](development-probe-authoring-v1.md)で、作者の完全なC#照明宣言を単一Deferred lightingだけ再Cookし、owned TPB2候補へ接続した（[限定進捗](../plans/development-probe-authoring-progress.md)）。[公開方向・実形状品質評価](static-probe-reflection-quality-v1.md)を追加。方向は確認済み、HDR2条件はfailed保持。[部品分解・反射先配置と遮蔽](probe-colour-and-reflection-placement-v1.md)でsamplingへの局在、公開重要hit診断とtyped Box出口を追加。対策の光漏れ削減と正常寄与拒否の代償を記録。[Depth補正と3 fallback](probe-depth-parallax-v1.md)を追加。同Sceneの2Camera合算で改善と悪化が分かれdonor別opt-in、2donor TPB2上限拒否。first-hit shellの誤hit、full SceneのSSR合成／一般parallax品質／BRDF LUT／動的更新は後続|D2/D4/D8|roughness別prefilter、probe遷移/parallax、静的capture更新、金属/非金属の照明対照|
|R14|[SSR/planar反射](https://dev.epicgames.com/documentation/unreal-engine/reflections-environment-in-unreal-engine)|公開SSR16 / 4、Hi-Z点cull・同texel精密化 / coarse保持、Surface一致3×3 filter、別History / current miss即0を[空間＋Temporal helper](../plans/spatiotemporal-screen-space-progress.md)へ統合。実1080p時間とConsole / SDK所有保存を確認。[公開反射項交換／同Scene Probe fallback比較](screen-probe-hybrid-v1.md)を作者Passへ追加。疎ROIの改善とSSRの縞、hidden未評価を記録。画面外・隠れた面はSSRでは取得しない。階層ray traversal、反射元Motion、planar、一般動画品質は後続|SSR:D3/D6とHistory / Pass予算。階層探索は一般Image / mip / 独立extentとD7計測。planar:D3/D5の別View / targetとScene更新|画面外/隠れたobjectの限界とfallbackを明示。鏡、水面、view切替、速度を比較|
|R15|[hardware/software ray tracing](https://dev.epicgames.com/documentation/en-us/unreal-engine/hardware-ray-tracing-in-unreal-engine)、反射/GI/影|未|D2/D3/D5/D9/D11|実交差・AS更新・動的mesh・denoise・能力不足時の代替を検証。dispatchの存在だけで品質同等としない|

### 画像効果・空間効果

|ID|UE側の比較項目 / 長期目標|現在|依存|主要受入条件|
|---|---|---|---|---|
|R16|[Post Process](https://dev.epicgames.com/documentation/en-us/unreal-engine/post-process-effects-in-unreal-engine)：露出、color/LUT、Bloom、DOF、motion blur、lens、volume blend|基本Bloom/露出/彩度/contrastのみ|D1/D2/D3、時間/深度効果D6|数値参照、volume優先/補間、HDR寄与、alpha/透明/UIとの順序、各効果を単独/複合で比較|
|R17|AA、[TSR/TAAU相当の時間方向拡大](https://dev.epicgames.com/documentation/en-us/unreal-engine/temporal-super-resolution-in-unreal-engine)、dynamic resolution|基本FXAA / bilinear。公開rigid Motion / pixel jitter / 数値Depth HistoryとNearest TAA resolveのv1を限定追加。一般変形 / 透明、mask / exposure / variance、TAAU / TSRと品質・性能は後続|D3/D6/D7/D12|動画のalias/ghost/disocclusion、camera cut/resize/history reset、jitter/Motionの整合、品質と速度を同時評価|
|R18|height/distance fog、[volumetric fog](https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-fog-in-unreal-engine)|[公開Volume Fog](volume-fog-v1.md)の作者ray／密度・散乱式、8／16 step single scattering、同Depth clip・Height／Box式、公開透過／RGB BufferとColor合成・所有保存。初回は影なし。froxel／時間蓄積／多重散乱／Light shaft・一般品質は後続|簡易:D1/D3/D5、volume:D2/D8、時間方式D6|密度・透過・散乱・light shaft、geometryとの深度整合。raymarch/volume/履歴の解像度と誤差を公開|
|R19|[Sky Atmosphere](https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-atmosphere-component-in-unreal-engine)、[volumetric cloud](https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-cloud-component-in-unreal-engine)|[公開球状大気・transport／Cloud](atmosphere-transport-v1.md)と[再利用LUT／低解像度輸送](atmosphere-volume-performance-v1.md)。同SourceのSky／直接太陽光／IBL、CPU local isotropic複数散乱／Lambert ground、背景完全世代、geometry Volume Shadowと単一散乱Box雲を制作。CoreCLR実GPU・owned cold／候補保持・1080p producerの限定経路確認。透過／Sky LUTの明示cacheとDepth-aware評価で同条件GPU費用を削減。同期GPU採用、薄形状／動画品質、雲lighting LUT／雲影／Temporal／joint transport、非local MS品質／一般高度／他Target／1080p60は後続|D1/D2/D3/D5/D8|太陽高度・空/地表/遠景の整合、雲影、view高度、時間方向安定性、品質段階を比較|
|R20|[heterogeneous/sparse volume](https://dev.epicgames.com/documentation/en-us/unreal-engine/heterogeneous-volumes-in-unreal-engine)、VDB等の取り込み|未|D2/D3/D4/D8|疎データのimport/stream、密度/発光・透過の参照、時間frame切替、VRAM上限と欠落時挙動|
|R21|masked/translucency、refraction、order/透過照明|opaqueのみ|D1/D2/D3/D5/D8|交差する透明・複数layer・屈折・影/volumeとの合成、制限の通知と対象品質を固定|
|R22|decal、mesh decal、custom depth/stencil、非写実効果|ObjectId選択のみ。一般効果未|D1/D2/D3/D5|projection/法線/深度/受け手mask、重なりと描画順、editor配置→保存→実行一致|

反射はR13→R14→R15を必ず一括実装するものではなく、必要な用途から増やす。R10のlightmap/probe、R13のcube環境反射、R18の単frame簡易fogは、履歴やray tracing完成を待たず独立して成立させられる。高度な方式の能力は別行に未達として残す。

### Geometry・View・提示・評価

|ID|UE側の比較項目 / 長期目標|現在|依存|主要受入条件|
|---|---|---|---|---|
|R23|GPU Scene、indirect draw、occlusion/Hi-Z、LOD/HLOD、crowd描画|CPU frustum/sort/instanceの限定基盤|D2/D3/D5/D9|visible集合・LOD遷移・大量instance・変形の対照、実draw/CPU/GC/GPUとmemoryを測る|
|R24|[Nanite相当のvirtual geometry](https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-virtualized-geometry-in-unreal-engine)|未|D2/D3/D4/D5/D9|cluster/streaming/LOD、極小triangle/遮蔽、材質/変形/影との対応、品質・disk/VRAM/timeを比較|
|R25|[Landscape](https://dev.epicgames.com/documentation/en-us/unreal-engine/landscape-outdoor-terrain-in-unreal-engine)、地形layer/LOD/displacement/spline|限定基礎: 既存`WorldTerrainHeight`に加え、[N0／N1](../plans/nature-terrain-progress.md)の整数高さ・境界保持patch LOD・地表・点接地歩行／保存を3Runtime／SDKへ接続。paint/import・一般Controller・LOD時間品質・streamingは継続|D1/D4/D5/D9/D10|作成/paint/import、境界・LOD・collision連携、広域streaming、保存/再編集を通す|
|R26|foliage/grass、procedural配置、風/変形、密度/LOD|汎用instancing・[距離LOD／crossfade](../plans/instant-game-lod-crossfade-progress.md)は既存基礎。植生の配置／風／cutout影・大規模密度の統合は未。[自然環境N2／N4](../plans/nature-world-expression-roadmap.md)へ|D1/D4/D5/D9/D10|大量植生の配置/再生成、seed/出所、遮蔽・影・時間安定性、品質profile別の実測|
|R27|[Water](https://dev.epicgames.com/documentation/en-us/unreal-engine/water-system-in-unreal-engine)：川/湖/海、波、反射/屈折|限定追加（10.63）: [公開C#・Q4光学契約](water-time-and-optics-v1.md) / [進捗](../plans/water-time-and-optics-progress.md)。既存FFT／choppy／world泡／屈折／水中RGB輸送を維持。連続Film、appearance confidence、同View SSRと環境fallback、同Normal Snell光路、局所FFT Hessian causticsとMaterial Shadowを接続。実1080p移動20秒・23Pass／4History・通常転送0・正常回収を確認|D1/D3/D4/D5/D6/D8/D10|水際の固定格子・泡粒子対応、physical caustics／光束保存、連続水中exit／TIR、実breaking／spray／広域clipmap、川／湖制作、高品質Sceneの全Console／大容量owned・参照品質・安定60は未完成。流れとGame側浮力は描画と別契約|
|R28|skeletal skin/morph/deformer、animation描画LOD|CPU skin/blend参照のみの限定範囲|D1/D4/D5/D9|bind/pose/morphの独立対照、GPU結果、shadow/Motion整合、履歴・LOD・大量characterを確認|
|R29|[Groom/hair](https://dev.epicgames.com/documentation/en-us/unreal-engine/hair-rendering-and-simulation-in-unreal-engine)、cloth/soft-bodyの見た目|未|D1/D2/D3/D4/D5、関連Physics|strand/cards/LOD、影/透明・動きの見た目、データ作成→binding→実行とTarget差を評価|
|R30|[Niagara相当VFX](https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-niagara-effects-for-unreal-engine)：CPU/GPU粒子、ribbon/mesh/fluid|rootへV2有限Emitterを差分移植し、限定V3のbillboard／Premultiplied煙をSource追加。既定64／最大128、3 NumericHistory／6 Compute、Windows CoreCLR／HDR Forward／GPU1・単一identity Instance。限定38確認・1080p共有720frame／回収確認。[root進捗](../plans/vfx-billboard-smoke-progress.md) / [公開契約](vfx-billboard-smoke-v1.md)。[元V1](../plans/vfx-gpu-particles-progress.md)／[元V2](../plans/vfx-gpu-emitters-progress.md)の実測は履歴。透明Motion／reactive／Temporal、大量粒子、複数Emitter sort、GPU2、ribbon／fluid、SDK／AOT／他Targetは未|D1/D2/D3/D4/D5/D10|作成/parameter/event/preview、実computeと描画、衝突/並べ替え/大量粒子、runtime変更の出所を追う|
|R31|[大規模座標](https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-in-unreal-engine-5)、partition/streaming時の描画精度|小scene限定|D3/D4/D5/D9、World管理|遠方precision、origin移動、cell入替、light/影/VFX/Motionの連続性と物理State境界を検証|
|R32|複数camera/view、scene capture、render target、orthographic、stereo|固定小camera、単view capture|D2/D3/D5/D7|viewごとの資源/履歴/選択を隔離し、textureとして再利用。cycleやfeedbackは明示versionで管理|
|R33|2D/Sprite/文字/vector/UI、world-space UI、compositing|UI矩形と限定Win32 controls|D1/D2/D3/D4/D5、UI基盤|font/layout/color/alpha/DPI、入力hit、camera/UI座標、透明との合成と保存/実行一致|
|R34|[Path Tracer](https://dev.epicgames.com/documentation/en-us/unreal-engine/path-tracer-in-unreal-engine)、[Movie Render Pipeline](https://dev.epicgames.com/documentation/en-us/unreal-engine/movie-render-pipeline-in-unreal-engine)相当の映像出力|PNG/captureのみ|D2/D3/D4/D5/D8/D9/D12|sample収束、材質/照明対応、時刻/subframe、tiling/AOV/高精度出力、音声/sequence同期を評価|
|R35|Mobile/XR/品質profileと機能別fallback|Windowsの公開標準/軽量Profile。Linux/Android/Quest3の宣言offline Compileのみ、Questはmono。実機Runtime/XRは後続|D0/D7/D11/D12|実機stereo/heat/latency/battery/memory、機種別機能差、選択根拠とfallbackを保存。[Mobile](https://dev.epicgames.com/documentation/unreal-engine/mobile-rendering-features-in-unreal-engine)|
|R36|Present、frame pacing、HDR display、色管理/広色域|Windows Consoleの共有GPU画像・独立1920×1080実Present・通常画像CPU転送0を追加。新構成ごとの長期安定60、HDR画面出力、他Targetは後続|D2/D3/D7/D11|表示機器/OS別の色とlatency、frame interval/Presentを測る。内部HDRとHDR画面出力を分ける|
|R37|Profiler/可視化/品質比較、frame capture/選択/source追跡|限定Pass時間・plane・provenance・比較demo、Pass→Shader/IR局所Inspect|D0/D3/D5/D7/D10/D12|黒画面/遅いPass/不正値からwriter・Shader・Assetを特定。CPU/GPU/VRAMとholdout動画を同じ条件で比較|
|R38|一般Neural効果/denoise/upscale、外部upscaler拡張|固定FSRCNN x2のみ|D1/D2/D3/D4/D6/D11/D12|実学習済み由来/権利、shape/演算/上限、参照精度、画質・ちらつき・速度、非NN代替を同時検証|

FSRCNNを追加したことをTSR、時間方向upscaler、汎用ONNX、Neural全体の達成に数えない。UEの[Temporal Upscalers](https://dev.epicgames.com/documentation/en-us/unreal-engine/temporal-upscalers-in-unreal-engine)と比較するときは、現frameだけか履歴を使うか、Motion/Depth、入力解像度、透明/UI位置、reset条件を揃える。

## 制作・LLM操作の対応表

描画能力ごとに、画像生成だけでなく「作る・直す・確かめる」経路を揃える。人間用UIとCLI/MCPは同じ型付きデータ/取引/検証を使い、片方だけが扱える隠れた設定を増やさない。ここでのLLM対応は本エンジンの追加設計目標であり、UEの標準LLM API互換を意味しない。

|ID|制作能力 / 比較するUE workflow|現在|依存|主要受入条件|
|---|---|---|---|---|
|A01|Project作成/open/template/version選択|限定SDK v2 CLIあり|D4/D10/D11|利用者が新規作成→起動→保存→再open。依存/版と失敗理由をCLIから追う|
|A02|Scene階層、選択、transform、camera、prefab/override|限定typed Scene/Inspector/Prefab|D5/D10|GUI/CLIで同じ変更が保存され、Undoと別Runner復元が同値。単位/参照/Revision誤りを拒否|
|A03|MaterialをC#表現/構造化Graph/previewから作る|Compute/Post、opaque MaterialのVertex/Fragment C# DSL・5出力Surface・IR編集・局所Node/Source Map・実Cook/GPU・Console保存と別Runner復元|D1/D4/D10|型付き関数合成とnode表示が同じ意味を持つ。preview/parameter/instanceと生成Shader位置が対応。[Material概念](https://dev.epicgames.com/documentation/unreal-engine/essential-unreal-engine-material-concepts)|
|A04|RenderGraph/effectの構築、順序、分岐、debug view|公開色DAG/Forward/数値Compute/Copy、Sampling/History、同期C#制作Job・typed値/接続、Graph検査・実GPU/所有保存/局所Inspect。一般Raster/Image/dispatchと広い制作自動化は後続|D1/D2/D3/D10|LLMが宣言からPassを追加し、必要資源/依存/読書きを検証。無効変更から最後の正常表示へ戻せる|
|A05|Shader/設定/Asset即時更新、compile診断|旧固定契約Reload、新PipelineのCook診断・候補Session交換。[同一extentのConsole統合](../plans/development-pipeline-progress.md)でMaterial/Post/settings保存・別PID復元・失敗保持を追加|D1/D3/D4/D10|候補compile→layout/Graph検査→公開。失敗時旧frame/State保持、resize/history破棄条件を通知|
|A06|DCC import/export/reimport、glTF/FBX/USD等の連携|限定glTF/primitive cook|D4/D10|選定formatのmesh/material/animation等を往復。未知拡張、単位、色空間、出所・権利を追跡|
|A07|Content検索、参照、依存、rename、batch cook/cache|限定hash/cache/Repository検索|D4/D10|変更の影響範囲を列挙し、欠落/循環/staleを診断。大規模cache再利用・破損からの再構築を確認|
|A08|Modeling、UV、mesh paint、geometry変換|未|D4/D5/D10|非破壊編集/履歴、topology・UV・normal/LOD、保存/再importと実描画で同じ結果|
|A09|Landscape/foliage/spline/PCGによるWorld作成|限定基礎: [N0／N1](../plans/nature-terrain-progress.md)の固定規則・高さ／Mesh・地表・歩行を公開C#／SDKへ接続。biome配置・局所再生成・override・共通World保存は[自然環境N2〜N4](../plans/nature-world-expression-roadmap.md)で継続|D4/D5/D9/D10|生成規則/seed/入力から再現し、局所再生成と手動override、streaming・collision連携を追う|
|A10|Light/environment/probe/fogの作成・bake・品質調整|公開C#の最大16 Light、静的environment／1〜2 local Probe、媒体式Fog。Probe Bake→SPB1保存／GPUなしInspect→stale照合→明示再Bakeを追加。[TPB1所有保存／明示Probe Reload](development-probe-pipeline-v1.md)と[作者coverage／Bake見積もり・明示予算](static-probe-quality-budget-v1.md)と[実Depth visibility／SPV1](static-probe-visibility-v1.md)と[TPB2／paired Console更新](development-probe-visibility-v1.md)と[実Scene配置／pair更新予算](static-probe-scene-tuning-v1.md)と[共有Capture／積分削減](static-probe-shared-capture-v1.md)を追加。さらに[Console配置・Capture条件の再authoring](development-probe-authoring-v1.md)で、作者の完全なC#照明宣言を単一Deferred lightingだけ再Cookし、owned TPB2候補へ接続した（[限定進捗](../plans/development-probe-authoring-progress.md)）。限定2室のwall／portalと再Bakeを確認。[反射方向・Box品質の実形状対照](../plans/static-probe-reflection-quality-progress.md)を追加し、平均改善と残る誤差・HDR2条件failedを記録。[重要hitのGPUなし配置Inspectと作者のBox／SPV遮蔽式](probe-colour-and-reflection-placement-v1.md)を追加し、明示配置・coverageの効果と正常寄与を失う代償を比較。[作者のDepth補正・donor方向とfallback](probe-depth-parallax-v1.md)を追加し、形状別の精度・誤hit／見落とし・outside欠落を比較。[SSR＋Probeの材質応答・明示交換と実Scene比較](screen-probe-hybrid-v1.md)を追加。品質preset／一般Scene評価／動的GIは後続|D3/D4/D8/D10|配置・bake・無効化・再bake・品質presetが保存され、画像/時間差と実機previewを比較|
|A11|Rig/animation/deformer/hair/cloth作成とpreview|skin参照のみ。制作環境未|D4/D5/D10、Animation/Physics|import→rig/retarget→clip/blend/イベント→実行、editor表示とGame側入力境界を確認|
|A12|VFX作成、module/function/event、cache、debug|rootへV2の公開finite controller／strict owned input／数値roleを移植し、限定V3のcustom Geometry／billboard／Premultiplied Surfaceと16frame nearest煙例をSource追加。Windows CoreCLR／HDR Forward／GPU1、単一identity Instance。root限定38確認・1080p共有720frame／回収確認。[進捗](../plans/vfx-billboard-smoke-progress.md) / [公開契約](vfx-billboard-smoke-v1.md) / [計画](../plans/vfx-gpu-particles-plan.md)。[元V1](../plans/vfx-gpu-particles-progress.md)／[元V2](../plans/vfx-gpu-emitters-progress.md)の実測をrootへ合算しない。一般module／cache、GPU checkpoint、透明Motion／reactive／Temporal、大量粒子・複数Emitter、GPU2、SDK／AOT／他Target・LLM制作評価は未|D1/D3/D4/D10|同じ効果をCLIから作成・修正し、粒子/tensor/volumeを要約→必要sliceで診断|
|A13|Sequencer相当のcamera/light/animation/audio編集|未|D4/D5/D10、Timeline|timelineのscrub/再生/保存・復元、Gameイベント、固定時刻の再現、映像書出しを通す|
|A14|Play/別Runner、選択/Inspector/Console/Profiler|限定ゲームと開発Console|D3/D5/D7/D10|Game応答とConsoleを分離し、pause/step/capture/restart後も同じStateと描画の出所を保つ|
|A15|LLM向けquery/inspect/patch/build/run/test/capture|限定CLI/Context/MCP、Shader build/inspect・render capabilities/inspect。新Shader MCP未|D0/D1/D3/D4/D10|stable ID/Revision/出所/型/予算を返し、局所差分で変更→検証→失敗保持。隠れたGUI操作なしで課題完遂|
|A16|共同制作、差分、Undo/Redo、Source Control、共有session|限定Data Undo。一般共同編集未|D4/D10|競合・lock・transaction・再接続、human/LLM変更の履歴とmergeを検証。Game通信とは分ける|
|A17|Package/cook/deploy、platform preview/実機、権利一覧|Windows限定配布候補/SDK|D4/D7/D10/D11|clean build→署名/配布→実起動→更新/移行。Editor previewと実機結果を別に保存|
|A18|文書/example/診断説明、利用者による制作課題評価|限定Sample/仕様/進捗、制作比較の評価計画を追加。今回の実LLM比較は未測定|D0/D10/D12|初見利用者とLLMが参照だけで課題を完遂。同じ課題の成功率/修正回数/操作数/完成時間、token/介入/原因特定時間を実測して改善|

GUIのnode editorを作ること自体をA03/A04の完成条件としない。型付きC#表現をShader計算の主な記述の入口とし、構造とsource mapを表示できる構成を先に検討する。最終的にはGUIでしかできない素材・Scene操作を残さず、必要な可視確認もCLIのcaptureへ結びつける。

## エンジン全体の隣接能力

LLMがC#・Scene・素材を生成する場合の着手優先順は、2026-10-08の[LLMゲーム生成ロードマップ](../plans/llm-game-generation-roadmap.md)へ接続する。E01／E02／E17／E18の共通制作・SDK、A15／A18の探索・診断・制作評価、E09／E10／E11の最小ゲーム基盤を先行候補にし、E05／E06のAnimation／NavigationやVFX・広域World・通信・他Targetは作品に応じて追加する。下表の長期Backlogは保持する。既存ECS・物理・描画・Reloadと別checkoutの追加成果を未実装として再開せず、実装済みと共通製品への統合済みを区別する。

「UE全機能」の上位目標は描画だけで閉じない。下表も長期Backlogに保持する。C# ECS/固定Tickを採用する場合も、UEの[Gameplay Framework](https://dev.epicgames.com/documentation/en-us/unreal-engine/gameplay-framework-in-unreal-engine)と[MassEntity](https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-mass-entity-in-unreal-engine)を一つの仕組みとして扱わず、利用者が解決する課題に翻訳する。

|ID|領域・追跡する能力|現在|主な依存 / 将来の受入|
|---|---|---|---|
|E01|Object/Component/ECS、Game lifecycle、Scene/prefab、serialization/reflection|限定Core/ECS/Sceneあり|schema/ID/寿命。任意gameで生成/破棄/継承・構成/保存/移行が通る|
|E02|Gameplay scripting、visual scripting、data-driven logic、ability/tag/event体系|C#と限定生成/Reloadあり|typed code/IR、Game API。LLM/GUI両経路から同じgameを作成・debug・更新できる|
|E03|[Physics](https://dev.epicgames.com/documentation/en-us/unreal-engine/physics-in-unreal-engine)：rigid body、contact、joint、CCD、query、ragdoll|[複数Sphere/静的AABBの固定接触・摩擦・Warm Start・完全Snapshot/Query](../plans/physics-foundation-progress.md)を追加。回転/Joint/CCD/一般Solverは未|決定論数値/shape/cook。stack/joint/高速度の独立参照、replay、他CPU、性能を事前条件で評価|
|E04|[Destruction/cloth/soft等](https://dev.epicgames.com/documentation/unreal-engine/physics-in-unreal-engine)、fracture、geometry collection、fluid、[vehicle](https://dev.epicgames.com/documentation/unreal-engine/chaos-vehicles)|未|Physics/Asset/Animation/描画。作成→実行→cache/replay、game連携と制限を検証|
|E05|[Animation](https://dev.epicgames.com/documentation/en-us/unreal-engine/skeletal-mesh-animation-system-in-unreal-engine)：state machine/blend、IK/Control Rig、retarget、motion matching、deformer|CPU skin/blendの限定基盤|skeleton/clip/pose/event、editor。変形とgame入力/Root Motionの契約、保存・runtime・速度を確認|
|E06|[AI/StateTree](https://dev.epicgames.com/documentation/unreal-engine/overview-of-state-tree-in-unreal-engine)、[navigation](https://dev.epicgames.com/documentation/unreal-engine/basic-navigation-in-unreal-engine)、behavior tree、perception、crowd|未|World/Physics/Gameplay。nav生成・動的障害・判断/eventの再現、可視debugと予算を固定|
|E07|[Networking](https://dev.epicgames.com/documentation/en-us/unreal-engine/networking-and-multiplayer-in-unreal-engine)：replication、prediction、rollback、dedicated server/replay|開発用IPCのみ。Game network未|Game State/通信。遅延/損失/接続復旧、権限・同期・帯域とheadless serverを検証|
|E08|[Online Services](https://dev.epicgames.com/documentation/en-us/unreal-engine/online-services-in-unreal-engine)：session/auth/matchmaking/voice/platform services|未|network/SDK/権利。provider別adapterとmock/実接続、失敗・運用/配布条件を確認|
|E09|[Audio](https://dev.epicgames.com/documentation/unreal-engine/working-with-audio-in-unreal-engine)：mix/DSP/procedural、spatial、attenuation、streaming、同期|限定PCM waveOut/volume|Audio Graph/Asset/clock。独立収録・可聴・latency、空間化/混音とTarget別実機を評価|
|E10|[UI](https://dev.epicgames.com/documentation/en-us/unreal-engine/umg-ui-designer-quick-start-guide-in-unreal-engine)/layout/text/font/style/accessibility、2D/game UI、[localization](https://dev.epicgames.com/documentation/en-us/unreal-engine/localization-overview-for-unreal-engine)|限定controls/矩形/typed Input|UI/Asset/Input。DPI・言語・focus/gamepad/touch、screen reader等を対象別に検証|
|E11|[Enhanced Input](https://dev.epicgames.com/documentation/en-us/unreal-engine/enhanced-input-in-unreal-engine)相当のaction/mapping、controller/touch/haptics、各platform device|keyboard/合成touch等の限定adapter|device/SDK。実controller/touch、remap、hotplug、focus/lifecycleと記録/replayを確認|
|E12|[World Partition](https://dev.epicgames.com/documentation/en-us/unreal-engine/world-partition-in-unreal-engine)、level streaming、HLOD、data layer、大規模座標|限定小Scene/遷移|World/Asset/Physics/描画。cell状態/保存/再ロード、共同編集、origin境界で一貫性を保つ|
|E13|[Editor](https://dev.epicgames.com/documentation/unreal-engine/tools-and-editors-in-unreal-engine)拡張、Asset Editor、Modeling/[PCG](https://dev.epicgames.com/documentation/unreal-engine/procedural-content-generation-overview)、automation、[共同編集](https://dev.epicgames.com/documentation/unreal-engine/getting-started-with-multi-user-editing-in-unreal-engine)|限定Console/CLIのみ|D10/tool API。Pluginが新schema/editor/importerを追加し、Undo・保存・LLM操作が通る|
|E14|[Cinematics/Sequencer](https://dev.epicgames.com/documentation/en-us/unreal-engine/cinematics-and-movie-making-in-unreal-engine)、camera/lens、映画出力、[media](https://dev.epicgames.com/documentation/unreal-engine/media-framework-overview-for-unreal-engine)/Composure|captureのみ|timeline/Audio/render。scrub/subframe、AOV/高精度出力・同期、メディア入出力と合成を評価|
|E15|Virtual Production：Live Link、tracking、VCam、nDisplay/[ICVFX](https://dev.epicgames.com/documentation/en-us/unreal-engine/in-camera-vfx-template-in-unreal-engine)、timecode/genlock|未|device/network/media/多view。実機入出力・校正・同期・multi-node/障害時動作を確認|
|E16|Platform/Host/[XR](https://dev.epicgames.com/documentation/unreal-engine/developing-for-xr-experiences-in-unreal-engine)：Windows/Linux/macOS/mobile/console、OpenXR、hand/body/input、lifecycle|Windows限定。所有実機の他Target起動未|D11/Runtime/SDK/署名。機種別起動/配布/heat/latency、stereo・再開・device lossを検証|
|E17|[Build/cook/package](https://dev.epicgames.com/documentation/unreal-engine/packaging-your-project)/patch/DLC、CI、[automation test](https://dev.epicgames.com/documentation/en-us/unreal-engine/automation-test-framework-in-unreal-engine)、profiling/crash/trace|限定locked build/CI/診断/Windows配布|source/Asset/SDK/証拠。利用者projectの再現、更新/互換、実機テストと障害解析を通す|
|E18|[Plugin](https://dev.epicgames.com/documentation/en-us/unreal-engine/working-with-plugins-in-unreal-engine)/package/extension、repository/source integration、Asset marketplace等の連携|公開Module/固定SDK templateの限定境界|API/版/権利。依存・ABI・配布・更新の破損を診断し、外部機能も独立した証拠で登録|
|E19|Enterprise/industry連携：[Datasmith](https://dev.epicgames.com/documentation/en-us/unreal-engine/datasmith-plugins-for-unreal-engine)相当のCAD/設計データ/Scene変換、metadata、design review|未。glTF等の限定cookと別範囲|format/ライセンス/Asset。複雑なScene・単位・metadataを保持し、reimport後の手動変更・可視化を確認|
|E20|[Pixel Streaming](https://dev.epicgames.com/documentation/en-us/unreal-engine/pixel-streaming-in-unreal-engine)相当の遠隔画像/音声/操作、[Remote Control](https://dev.epicgames.com/documentation/en-us/unreal-engine/remote-control-for-unreal-engine)|ローカル開発IPCのみ。遠隔配信未|media/network/認証/操作契約。実clientでlatency/帯域/再接続/権限、GameとEditor双方の用途を確認|
|E21|[MetaHuman](https://dev.epicgames.com/documentation/en-us/metahuman/metahuman-documentation)相当のcharacter作成、face/body capture、rig/animation、crowd|未|Asset/Animation/Groom/外部capture。作成→capture/retarget→runtime/映像出力、品質・LOD・配布可能なデータを確認|

Console/機種・商用オンライン/virtual production等で未公開SDKや契約が必要なら、必要条件・待ち理由を記録する。v1の既存Target表だけを理由に、将来のconsole等を全機能目標から除外しない。[現在のTarget計画と証拠](platform-matrix.md)とは分けて管理する。

高度な見た目のfloat/GPU/ML結果をauthoritative Simulationへ直接戻さない。Physics、Root Motion、water/cloth等と結合するときは、Simulation所有の入力・量子化・記録・replay境界を定める。描画とGame機能の同等性を、一方の限定成功だけで代用しない。

共同Editorの[Multi-User Replication](https://dev.epicgames.com/documentation/unreal-engine/multi-user-replication-in-unreal-engine)はE13/A16の比較項目で、E07のGame通信とは別。Epic側のBeta/Experimentalも記録し、独自実装の実用品質は自身の受入で判断する。Asset/importは[Interchange](https://dev.epicgames.com/documentation/unreal-engine/importing-assets-using-interchange-in-unreal-engine)と[Asset Management](https://dev.epicgames.com/documentation/en-us/unreal-engine/asset-management-in-unreal-engine)の制作課題も子項目へ展開する。

## 到達段階と依存順

自然環境の制作ではM2／M3と、M4に分類した地形・植生・streamingの必要な部分を横断して進める。M0〜M6をすべて直列に終えるまで森林制作を待たせず、N0〜N7で代表課題の依存を満たす。Nanite／Lumen等の全機能完成は長期目標として残す。

以下は能力の到達段階であり、暦日・週番号・工数の約束ではない。描画以外のE項目も並行して見積もる。段階を通過しても、後続の未達項目は残す。

|段階|目的・主な対象|進むための確認|
|---|---|---|
|M0|UE比較カタログを版付きで展開。型付きC# Shader/Graph/creationの限定基点は実装済み|D0/D1/D3/D10のcurrent/gapを更新。S0の探索情報整合、制作課題/予算/baselineを固定。全件カタログは未完|
|M1|C#からMaterial/effectを作成・変更・確認・保存する実用入口|新プランS1/S2。必要なA01〜07/A14〜15/A18で依存Cook/Binding/候補反映を統合。自然な値/構造変更、修正用診断、失敗保持/復元と制作評価。全Editor完成を小さな制作一巡の前提にしない|
|M2|一般ゲームの材質/照明/空間表現|R05/R07〜08/R10/R13/R16/R18/R21〜22。焼き込み/probe・環境反射・fog等を必要な方式から追加|
|M3|動画と大量Sceneに耐える品質/性能|D6/D7、R17/R23/R28/R30/R32/R36。履歴・Motion・大量描画・Present・実時間budgetを測る。[通常描画の処理量・同期削減](../plans/render-throughput-performance-progress.md)を限定追加。長期・大量Scene・全Targetの完成とは分ける|
|M4|大規模Worldと高度な動的照明|R09/R11/R15/R24〜27/R31、E12。streaming/空間表現/動的更新と従来fallbackを揃える|
|M5|高度なcharacter/VFXと映画/VP制作|R19〜20/R29/R34、A11〜13、E05/E09/E14〜15。作成→runtime→映像/実機出力を通す|
|M6|全体能力の版別・Target別受入|E全領域、D11、品質/制作/配布。詳細カタログの未達・未検証を監査して全機能相当を判断|

初期の色調整DSL→IR→Cook→GPU縦切りは[実装済み](../plans/shader-authoring-progress.md)。直近は[再優先プラン](../plans/llm-rendering-authoring-roadmap.md)のS0/S1/S2により、その部品間の手動配線を減らす。S3の画面データ/必要Resource、S4の材質/Lightへ進み、M2以降の各機能にも公開C#での制作・変更・診断を揃える。IBL/Probe GI、SSR、Temporal、体積Fogは方式ごとの依存を選ぶ。他Target Runtimeは既存offline Compileを基礎に別工程で確認する。初回の文書更新は設計のみだった。追加した制作APIの限定実装と残務は上の現在地から参照する。

公開Hi-Z / refinement / 空間filterの次の候補は、4 History / 16 Passと併用予算内の空間・時間統合、または必要な一般Image / mip / subresource・独立extentの公開である。階層ray traversalは点cullとは別に実fetch・bandwidth・時間を測る。Scene由来の反射は別View / target・Probe更新またはGeometry / AS / Ray Capabilityを、Volumeは密度 / 散乱 / 透過・格子資源 / Light / Depth合成と必要時のHistoryを依存に持つ。目的ごとに必要部分を選び、次回の全域一括実施やUE相当品質の達成を保証しない。

M4/M5で選ぶ高度な方式は、それぞれ事前に設計比較する。既存の512上限、固定model演算、同期queue等の限定契約を無断で一般化しない。将来の新契約を版付けし、既存経路との互換・fallbackを確認する。

## 将来の能力カタログと完了判断

本書のR/A/E行は親項目。例えばR05ならnormal/emissive/coat/SSS/anisotropy/layer合成を、A06ならformat別のmesh/material/skin/animation/reimportを子項目に展開する。正式に着手する単位では次を固定する。

|記録欄|必要な内容|
|---|---|
|比較対象|UE版、公式URL/確認日、機能/設定/Plugin区分と成熟度、対象制作課題|
|契約|公開API/schema版、入力/出力・layout・型・単位/色空間/座標・限界、RenderGraph資源/依存|
|Target|OS/CPU/GPU/driver/Backend/SDK、必要能力、runtime、selected/fallback/unavailable理由|
|制作経路|human UIとCLI/MCPの作成・変更・Undo・保存・復元・更新・配布。source/Asset/Shaderまでの追跡|
|品質|固定参照scene、独立oracle/承認baseline、holdout/動画、許容誤差、artifact/ちらつきの判定|
|性能|内部/出力解像度、品質、warmup/sample/p95、CPU/GC・GPU/Present、VRAM/peak・compile/cook/update時間。実装前予算|
|状態と証拠|設計/実装/主要経路/正式受入、Source/Build/State/Asset/model/設定、report、既知制限/未測定/失敗結果|
|互換・権利|UE互換を要求する範囲、Asset/モデル/SDK/license/再配布、外部依存、migrationと更新方針|

各子項目について、要求された制作課題を最初から最後まで通し、品質・性能・診断・配布を対象機で満たして初めて同等と判断する。完全画素一致や同じ内部algorithmは無条件に要求せず、課題ごとの比較条件を先に定める。UEで成立しないTarget/組合せもそのまま同等要求へ混ぜず、UE側制限と本エンジン側制限を両方残す。

「全機能相当」の判断時には、版付き詳細カタログの全領域について、未展開・未実装・未検証・権利/SDK待ちを明示し、公式資料/Plugin一覧との取りこぼしを監査する。未達がある間は、達成した領域と対象を限定して報告する。新機能を後回しにする決定は、理由・依存・再検討条件を持たせ、全機能目標からの削除として扱わない。

日常開発では、ユーザー合意済みの[検証方針](../AGENTS.md#検証の範囲と完了判断)に従い、変更に対応する主要経路を確認する。ここにある将来の全体受入を、毎回の全旧回帰・多重アーカイブ・全Target試験の要求へ読み替えない。既存の性能予算や承認baselineを緩めず、具体的な未達をBacklogへ保存して次の能力を開発する。

## 10.49 — R19の背景GPU世代更新とCloud lighting格子

[公開C#・所有契約](atmosphere-background-and-cloud-lighting-v1.md) / [主要確認・残務](../plans/atmosphere-residual-progress.md)。R19の初回5工程とRetained／低解像度輸送は実装済みの履歴として維持し、今回の追加範囲を分ける。上の旧時点の「同期GPU採用」「雲lighting LUTは後続」は、この節の限定範囲で更新する。

受理済みoffscreen Sessionでは、完全Sun／Sky／IBL bundleからのGPU候補準備を単一背景laneで行い、同Source／lease／revisionを検査してidle採用する。Completionは候補または旧ownerのGPU回収までを観測する。任意作者callbackの照明内容一致、共有Consoleへのstaged接続、連続Sourceのlag／age／時間blendまで自動認証する契約ではない。

Cloudは公開C#からpacked XYZの太陽側RGB透過率LUTを作り、通常／低解像度Cloudへ明示接続できる。既定32KiBのRetained Computeを依存が同じ間は再利用し、共有medium／densityの変更は完全candidateへ含める。既存のNative／node／資源／Pass／保存予算と、LUTを指定しない旧直接積分を維持する。3D Texture Backend、大気透過／world ShadowのLUTへの暗黙混入、雲→地表Shadowや雲の多重散乱を含む完成形とは区別する。

R19の残務はConsole共有の完全世代更新、係数別CPU表cache、連続Sourceの明示lag／最大age／時間blend、雲lightingの一般品質、雲→地表Shadow／Temporal／3D weather、joint atmosphere-cloud transportと非局所multiple scattering。薄形状・動画／一般高度・他Target・長期60の品質／性能受入も残す。R18の一般froxelやR20の疎volume能力を、このpacked数値格子だけで実現済みとはしない。

## 10.50 — R19のConsole大気世代・地表雲影・Cloud History

[公開C#](development-atmosphere-and-cloud-v1.md) / [代表確認と残務](../plans/development-atmosphere-and-cloud-progress.md)。DPA1の完全BundleとSun receiptをgeneric staged Asset／共有Game View／保存Restartへ接続。選択Sunだけの地表Beer–Lambert影をnamed geometry Shadowと併用し、他Light／Emission／IBLを保持する。低解像度Cloudの3 Historyはworld midpointを旧完了Cameraへ投影し、hit／receiver depth／3×3 clampで物理S/Tをresolveする。一般Previous ViewとHistory extentを公開し、使用時だけIR21／Plan19とする。

初回範囲は静止world密度・midpoint近似、地表影はreceiver積分、Consoleのgeometry Shadowは明示無効化したSampleに限定。風／変形密度、雲影LUT、一般Shadow世代、動画・薄形状品質、連続Source政策／時間blend、非局所MS／joint transportを残す。全部入り一人称240 frameの平均peer ack約62.94FPSはp95 17.73／最大29.48msを含み、安定60・物理scanout・UE全品質の認証ではない。R18／R20、Native全GPU／他Targetの別能力を実装済みにしない。
