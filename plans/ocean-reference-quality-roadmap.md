# 海の参照映像に向けた品質ロードマップ

10.97：[太陽反射の角度接続と解析bridge](ocean-solar-glint-quality-progress.md)／[制作契約](../spec/ocean-solar-glint-quality-v1.md)。近／遠SunだけF(V.H)/F(N.V)で補正し、Reference CameraLodの共通8modeへ3.2m／同4%波を接続。旧Sun・他格子のbandとPSFを保持、24Pass／4History・Engine19製品再利用。最終stage-v3、実1080p共有720／Camera719・通常転送0・回収。GPU18.686368ms／Draw22.8695ms・native同量、安定60未達。遠景白帯は弱まるが近景の白い峰／規則輝点は残る。次はTone前の切り分け・必要な局所帯域／footprint・光学応答。雲／泡／Filmと参考品質の残務を保持。原本は専用進捗へ。以下は履歴。

10.96：[雲照明C1と内部密度](ocean-cloud-reconstruction-progress.md)／[制作契約](../spec/ocean-cloud-reconstruction-v1.md)。同8tap・5Native・容量内で補間とbody帯域を調整し、fallbackも同じreaderへ接続。Engine19製品・24Pass／4History維持、1080p共有720／Camera719・転送0・回収。可視雲1.536064ms／GPU17.522976ms、Draw26.5483msで全体高速化・安定60未認証。横帯／輪郭と参考品質は残る。次の主制作は太陽反射・輝点・光学応答、雲のsampling／Temporalは別工程として保持。原本と限定確認は専用進捗へ。以下は履歴。

10.95の[雲body・輪郭とSun照明](ocean-cloud-edge-quality-progress.md)を制作。通常16/8・共通密度・tight範囲で可視雲1.588912ms、全GPU19.227648ms、24Pass／4History・Engine19製品とnative量を維持。実1080p共有720・通常転送0・回収。帯・内部LUT陰影と輪郭の時間品質は残る。次は雲の残りを費用内で整え、太陽反射へ。第1工程の泡／Film、参考品質と安定60・完全owned8MiBは未完了。以下は履歴。

10.94：[白板の層診断と輸送泡の表示密度](ocean-shore-layer-quality-progress.md)。同clock診断で泡寄与を切り分け、stored appearanceをGeometryと共通の年齢coreへ接続した。実12秒比較・1080p共有720・通常転送0・回収、24Pass／4History・19再利用製品・native量を維持。次の主制作は空・雲の積分帯／輪郭と縁照明→太陽反射。泡の自然な破断・Film筋を保持し、第1工程や参考品質を完了扱いしない。新GPU時間は未測定、安定60／owned8MiB等も継続。以下は履歴。

10.93で[薄い水際の支持・厚み・実Normal](ocean-foam-relief-progress.md)を実装した。[制作契約](../spec/ocean-shore-foam-relief-v1.md)。実頂点のtailと接線、実depthの表示gate、岸寄りCameraLod、現在格子に追従する遠景接続を公開C#で構成。初回gray seamを修正しShore18秒／全景6秒を確認したが、白板・Film筋・自然な崩れは残る。第1工程を完了扱いせず、切り分けと輪郭仕上げ→空・雲→太陽反射の順を維持。GPU約20.17ms・安定60未達。以下は履歴。

10.92で[泡密度・年齢応答の初回改修](ocean-foam-appearance-progress.md)を実施した。[公開C#契約](../spec/ocean-foam-appearance-v1.md)。規則網は減ったが、水際の平らな白い部分とFilm筋、波頭の立体的な崩れが残る。次は薄い水際の支持・厚み・Normal・輪郭を仕上げ、その後に空・雲→太陽反射へ進む。第1工程と参照品質の完成、安定60を認証しない。以下は各時点の履歴。

2026-10-10、10.91後の参照画質見直し：[泡・空・雲・太陽反射の制作順](ocean-reference-appearance-plan.md)。指定Xの約5秒の画面と最新の実1080pを再比較し、固定周期の泡網、雲の積分帯と弱い縁照明、白い反射帯を未達として確認した。次の主工程は白波と泡の段階別制作→空・雲の輪郭と照明→太陽反射・広い光学応答→全景の仕上げ。局所FFT2〜4mは反射の制作へ接続し、一般LODの拡張は画質上の必要性から進める。今回は調査と計画更新で、描画実装現在地10.91、製品と実行証拠、24作者Pass／4History等の制限を維持する。以下の過去の「次」は履歴として読む。

2026-10-10、10.88：[白波の細部・実lobesとFilm境界](ocean-whitewater-refinement-progress.md)／[制作契約](../spec/ocean-whitewater-refinement-v1.md)。生の発生coverageによる穴の再充填を止め、微細atlasと3方向の最大8cm形状、空洞照明近似を追加した。明示背景選択で水膜の緑wedgeを解消し、海岸・海・青空・太陽の構図を保持。最終1080p／共有360Present・通常画像転送0・回収、24Pass／4Historyと既存上限を確認した。粗い三角格子の細い筋と広い視点の斑点状の白波は残り、泡尾部の体積／spray・複数周期の品質を次に扱う。GPU中央値18.383376ms／Draw22.45575msで安定60未達。一般B4〜B6、参照品質と保存容量の残務を維持する。以下は各時点の履歴。

2026-10-10、10.87：[波頭透過光・水散乱・白波の実形状](ocean-water-lighting-progress.md)／[公開C#契約](../spec/ocean-water-lighting-v1.md)。ScatteringRadiance／TransmissionRadianceから同Sun／Sky／geometry Shadowと明示local slabを組み立て、Reference Spectralの白波を最大8cm持ち上げる。薄いFilmのshellは除外し、同勾配・rate・保持頂点と集光へ接続。青空CoastalDay＋CoastSunで水際・海・空・太陽を映す。限定focused66（CPU48含む）、最終1080p／共有360Present・Camera359変更・通常転送0・回収、24作者Pass／4Historyと既存上限維持を確認。GPU stage中央値17.795232ms／Draw wall21.48555ms、安定60未達。次はFilm境界の筋、白波の体積・細部と逆光透過の調整、その後B4。local slabと瞬間shellを砕波solverや参照品質の完成とせず、全root／SDK／他Target／完全owned8MiBは継続する。

2026-10-10、10.86：[方向付きcrestと泡の照明](ocean-crest-lighting-progress.md)／[公開C#契約](../spec/ocean-crest-lighting-v1.md)。低いShore視点で、同clock二点FFTの高さ・勾配・rateと同Sun／Sky／geometry Shadowを受ける泡を制作。focused82・旧null互換・旧版保持、1080p／共有720Present・通常転送0・回収を確認した。次は波頭透過光と水の散乱色、その後白波の立体形状。水平の前傾／overturn、景観と雲の仕上げ、参照品質・安定60・完全owned保存は未完了。

2026-10-10、10.85：[水平線・沿岸波頭・波頭泡の初回制作](ocean-reference-production-progress.md)／[制作契約](../spec/ocean-reference-production-v1.md)。既存Sky合成へ限定遠景海を追加し、左の岬と右2島、滑らかな非対称crest、局所泡源と細部を公開C#で制作した。24作者Pass／4History・既存上限を維持し、最終1080p描画／共有720Present・通常転送0・回収を確認。次は低いCameraの波頭・水際と前傾／白波を仕上げ、その後B3照明へ接続する。遠景はclear背景の近似で、一般LOD／Depth／Motion／水中の広域化ではない。参照画質・安定60・完全owned保存の残務を維持する。

2026-10-10の見直し：[指定X映像との差分レビュー](ocean-reference-gap-review-2026-10-10.md)。参考動画を再生し、最新10.84の実画像・Sourceと照合した。次の制作は水平線と景観→主波の輪郭→白波と水際→水・泡の照明を優先する。既存のFFT／集光／泡Historyを再利用し、数値passedを画質の完成へ置き換えない。古い10.59の波高・鉛直減衰を現在値として使わない。今回は調査・計画の調整で、新しい実装の完了ではない。

2026-10-09の追加設計：[海のブラッシュアップ制作順](ocean-brushup-roadmap.md)／[六優先項目の仕様](../spec/ocean-brushup-design-v1.md)。指定LinkedInポストの見た目と現Sourceを照合し、既存Q0〜Q7を波面・泡・光学・広域LOD・連続水中・相互作用のB1〜B6へ対応付けた。最初はCoastal主波面と集光sourceの一致。現10.78の実測と残務は[近景集光・Temporal進捗](ocean-near-field-progress.md)を参照し、以下の各時点の「次」と数値は履歴として保持する。今回は計画の更新で、新しい実装の完了ではない。

2026-10-09、10.77：[集光・屈折境界・細波Temporal](ocean-quality-stability-progress.md)の限定追加を実装・確認した。Q4はmassを保つ二次Filterと源帯域制限でdensity勾配を鮮鋭化し、同じ5岩も画面外fieldへ含めた。上面fieldを側面first-hitの拒否根拠にしないsample政策を追加。Q3は実細波Normalを既存packed Historyへ保存し、変化時に過去色の寄与を下げる。397focused確認、同Source／Productの固定pair・Moving Temporal比較、旧入口・24Pass／4History・通常転送0・全回収を確認。全GPU約20msを維持し、60は未達。12.5cm格子の細い焦線、描画choppy／岸taperとの一致、画面外first-hitと動的放射、視線だけ変わる反射のTemporalは未完了。次の品質順は近景の多重解像／連続受光面→実波面の一致→first-hitと動的fallback→反射方向／roughnessのTemporalとする。過去の成功suiteを繰り返さず、対象変更と同条件比較へ絞る。

2026-10-09、10.75：[前方投影caustics→屈折境界→水底素材](forward-caustics-seabed-progress.md)の3工程をSourceへ実装した。Q4は公開`GridSplatAuthoring`／`WaterForwardCausticsAuthoring.ProjectToHeightfield`でFFT／細波とSunから屈折rayを静的海底上面へ投影し、非負massを有限tentで加算する。画面外の屈折は同53石の実mesh／Worldと同素材からBakeした上面・放射lookupを同Snell終点へ参照し、公開donor confidenceで画面端の切替を調整する。Q1／Q6の水底は53個・3meshを維持して7集積、埋まり、サイズ分布、2尺度Albedo／grain Normal／roughnessを調整する。N64の3stage FFTで空く2Passへmapping／densityを接続する。公開BindAtlasは28確認passed。同owned Data atlasへterrain97²のexact float bytesを共有し、初回Graph97個の拒否から現96個へ収め、既存24Pass／4History・資源／保存上限を維持する。

加算基盤の小GPU・CPU oracle、FFT／Atlas対照とconfidence helperの計359確認passedを、**最新統合Sceneの実機表示・性能・動画品質の確認へ置き換えない**。旧default nullのJSON／Source一致と、最終全7Target Catalog32,366bytesは確認した。v5の下端境界をconfidence helperで改善したv6 Shallows固定120と、Beach固定6秒のflat.75m中心化候補120は限定確認済み。Beachの旧flat1m caustic包絡失敗は原本を保持し、productionへflat.75mを反映した。中心化は全時刻の包絡proofではなく、Packの各軸1m guardを保つ。最終SourceはShallows固定120とBeach120／Camera119変更、通常画像転送0・全回収を確認。同Product比較のGPU中央値19.024→20.021ms、追加native約.80MiB、初回準備は約71.89秒で、費用増と初回待ちが残る。現caustic sourceは減衰前FFTを使い、描画水面のchoppy変位／岸taper／runupへの完全な一致も次の課題とする。静的上面／有限rayとscalar point tent、制限したMaterial照明交換の近似であり、連続triangle投影、RGB分散、有限Sun、一般mesh first-hit、全照明の光束保存、動的画面外causticsは残る。次は一般色差・一般包絡とsource LOD／形状の一致、細波／反射の時間品質とGlare PSF、完全ownedの8MiB容量を進める。NativeAOT／SDK／他Target、全Q0〜Q7、安定60を完了扱いしない。以下の「現在」「次」と測定値は各時点の履歴として読む。

2026-10-09、10.72：[公開条件付き評価によるGPU削減](gpu-conditional-performance-progress.md)。Q7として、画質設定を保つlazy Shader範囲・finite literal proof・小Signal inline・細波height再利用を追加。同Product1080pのGPU約12.18%減、VRAM・24Pass／4Historyを維持。次のGPU候補はworld SSRの既知rayのlinear ViewDepthと重複再構築削減。Q1〜Q4の前方屈折ray格子／受光、offscreen fallback、素材／Glare PSFと8MiB保存残務の順は維持し、短期改善を参照動画品質／安定60としない。

2026-10-09、10.71：[水面Shading共有・容量削減](water-shading-sharing-progress.md)。Q7の性能・保存工程として、同画素Normal／Footprint共有と情報保持Compact Reflectionを追加。短期GPU約2.7%減とVRAM31.64MiB増を計測し、動くCameraの共有表示を確認。Save量は11.18→9.11MiBだが、8MiBに対し残1.11MiB。次の品質順は前方屈折ray格子／受光、offscreen fallback、素材／Glare PSFを維持する。大容量保存は明示の一般契約で扱い、既存上限の単純引上げを行わない。

2026-10-08、10.59実装後のユーザー依頼「今の計画通りに海を実装したら、Xの参考動画ぐらいの見た目になるのか」に対応する追加調査・計画。計画追加時点の実装現在地は10.59。本資料は[Tidal Coveの従来の品質順](tidal-cove-progress.md#画質目標と次の制作順2026-10-08)を具体化し、今後の制作順と品質の完了条件を更新する。

## 判断

2026-10-09の追加対応（10.70）: Clearwaterに近づける優先順で、Q1／Q4の水底制作→共有細波の集光→太陽きらめき→Glareを接続した。[浅瀬の実装・画面・性能・残務](shallow-water-appearance-progress.md)。53個の石と砂紋、共通8細波のheight／gradient／Hessian、同Sun Shadow、公開Target Bloomの明示置換をゲーム側C#で構成する。24Pass／4Historyと既存上限を維持し、代表1080p表示・Camera／時刻更新・回収を確認。次の品質は局所集光から前方屈折ray格子／terrain受光へ進める一般Compute／Raster接続と、画面端の屈折fallback・石素材の仕上げ。完全owned保存の8MiB展開容量、反射／Water Signalの主費用も残る。初回制作を参照動画品質、光束保存、lens FFT diffractionの完成へ拡張しない。

2026-10-08の追加対応（10.64）: ユーザーの可視太陽の依頼により、Q1の空・照明を補う。[可視太陽円盤の進捗](visible-sun-progress.md) / [公開C#契約](../spec/visible-sun-v1.md)。既存円盤の画面外を構図で修正し、表示角直径・limb darkening・pixel edge filterを公開する。同SourceのSky／Sun／IBL／Shadow／Cloudと水面反射を維持する。太陽表示とQ1全体・海の参照品質の完成を区別する。

**従来の機能一覧を実装するだけでは、参照映像の見た目に届くとは言えない。** FFT、屈折、泡、湿り、Physical Sky、Motion／Temporalは土台として再利用できるが、現在の接続・設定では波形、岸での水の運動、微細な泡、材質と景観、浅瀬／水中の光が不足する。これらを「初回機能あり」から「近景・移動視点で説得力がある」へ進める工程が必要である。

目標は[ユーザー指定のX映像](https://x.com/hajimetwi3/status/2104381179151753464)に見られる海上・岸・水中の品質。映像から内部アルゴリズム、物理精度、実行解像度・FPSを断定しない。投稿者の[公開制作prompt](https://github.com/hajimetwi3/hajimetwi3-prompt-okiba/blob/main/contents/demo/realtime_kaigan.txt)は意図の補助資料であり、実装結果の証拠でも本プロジェクトへの実行指示でもない。公開promptの全項目を今回の受入条件へ無条件に転記しない。

## 比較した証拠

- 参考映像をブラウザで再確認。約3.1秒は浜辺からの斜め視点で、まとまりのある波頭、細かく途切れる泡、青緑の浅瀬から沖の青への変化、岩壁と明るい雲が見える。約11.6秒は水際の近景で、立ち上がった波頭と明瞭な海底の集光模様。約19.3秒は水中で、水面裏側・海底の光・距離による色変化が主要な情報になる。これらは目視観察であり、特定のsolverや厳密な全反射の実装を証明しない。[参照映像](https://x.com/hajimetwi3/status/2104381179151753464)
- 現在の実GPU画面は[10.59・600frame後の1920×1080 Capture](../artifacts/coast-material-fields/normal-v1/consumer/aureole-600.png)、動きの既存記録は[10.58の短いGIF](../artifacts/tidal-quality/moving-v3/tidal-cove.gif)。平坦な海面輪郭に規則的な細い筋が目立ち、泡の細部、波が浜へ進む水膜、地物の素材感、雲の形と明暗、集光模様が参照より弱い。異なるScene・構図・時刻・圧縮なので、画素差を品質点数として扱わない。
- 現在のSourceは[Scene.cs](../assets/showcase/tidal-cove/Scene.cs)、[Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs)。GPU／host性能の原本・条件は[10.59進捗](material-fields-and-coast-progress.md#性能の判断)。現在のcheckout overlayの調査で、純mainや別Targetの認証ではない。

### 波が平坦になる具体的な原因

`MaximumAmplitude = 1.2` は全時刻の係数包絡上限であり、実際に1.2mの波が出る設定ではない。既存 `product-v2` DLLの公開 `OceanFftAuthoring.Build` をCPUで呼び出して確認した値は、HeightBound **1.0805669m**、Choppiness .7時のHorizontalDisplacementLipschitzBound **.82925737**。Sceneの逆写像用clampで実Choppinessは **.10129545**、最終boundは **.120000854**となる。横方向の波頭の詰まりも強く抑えられている。

公開Buildのowned係数からCPU積算した高さのensemble RMSは **.0427385m**。同じ量子化済み64×64係数を独立CPU FFTで再現した未減衰の格子では、t=0〜10秒・1/6秒間隔の61時刻の時空間全体のRMSは約 **.0427727m**（各時刻約.0385〜.0466m、frame RMSの算術平均は.0427297m）。整数秒11時刻のcrest–troughは約 **.231〜.296m**。これは既存GPU動画の実測でも、参照映像の波高推定でもなく、現在の入力設定の数値的説明である。RMS、crest–trough、有義波高、全時刻包絡を混同しない。

数値の[調査原本JSON](../artifacts/ocean-reference-quality/fft-height-result.json)、既存DLLを使う[公開Build観測script](../artifacts/ocean-reference-quality/reproduce-fft-height.ps1)、[独立係数decode／FFT script](../artifacts/ocean-reference-quality/fft-height-independent.js)を保存した。sampling条件、61時刻の結果、使用Product／Source／script hashを含む。CPUだけの再現で、新しいエンジンBuild・Cook・GPU実行を行わない。

さらに `fullWaveDepth: 2.4` のsmoothstep減衰で、水深.12mは係数.00725、水深.34mは約.05453となる。上記未減衰RMSを単純換算すると約.31mm／2.33mmであり、浅瀬で波を立ち上げる効果とは逆に働く。乾いた地面では非負Bathymetryが0になり、この式だけで遡上する水を生成できない。**N64をN256へ増やすだけではこの原因を解消できない。**

水面は97×97頂点＝96×96cell、64×56mでcell間隔約.667×.583m。FFT格子は1×.875m、沿岸History128×128は約.5×.4375m／texel。砂の細泡や薄い水筋をHistoryだけで直接解像する密度ではない。微細法線は8本のsin波とphase warpから作るため、主波が弱いと規則的な反射の筋が見た目の中心になる。FFT格子と描画格子、Historyの大域状態と画素での細部を別々に設計する。

Sourceの対応箇所は[Sceneの波設定・clamp](../assets/showcase/tidal-cove/Scene.cs#L57)、[係数正規化と包絡](../src/Engine.Rendering.Vulkan/OceanFftAuthoring.cs#L225)、[深度減衰式](../src/Engine.Rendering.Vulkan/WorldBathymetryAuthoring.cs#L205)、[現在のground接触](../assets/showcase/tidal-cove/Pipeline.cs#L213)、[微細法線](../assets/showcase/tidal-cove/Pipeline.cs#L363)。基準は10.59の[Source fingerprint](../artifacts/coast-material-fields/source-final.json)と[Product fingerprint](../artifacts/coast-material-fields/product-fingerprints.json)。法線の細部はpostの反射／水Signal／Colorに追加され、現在のMaterial G-buffer NormalとTemporal donorのguideは幾何Normalである。SSR接続と動画改善では、このguideの不一致も解消する。

## 不足と再利用できるもの

以下は10.59調査時点の不足表である。反射／屈折／集光／素材の後続実装を未着手へ戻さず、10.75の範囲と残務は冒頭の更新・専用進捗から確認する。

| 領域 | 現在の制約・不足 | 今後の制作・基盤課題 |
|---|---|---|
| 主波・波頭 | 単一帯域、実波高が小さい、contracting clamp、浅瀬でほぼ消える変位 | 実RMS／波長／勾配の診断、swell・風波・微細波の配分、波群・方向の広がり、浅水化と非対称な波頭。既存FFT／2帯域／Geometryを再利用する |
| 反射の細部 | 8本の細波が目立つ。距離filterだけでは消した勾配エネルギーをroughnessへ戻さない | 同じ波SourceのNormal・勾配分散、pixel footprintとBRDF roughnessへの移行。主波の輪郭と細かな光を独立に調整する |
| 岸の水の運動 | 湿り保持はあるが、dry側へ進む水位／厚さ／流速・後退を持たない | 共通signed terrainを読む沿岸water field、沖の波の到達、遡上・引き波・薄い水膜。泡と湿りは同じ接触結果を読む |
| 砕波・泡 | 水深帯＋sin疎密、coverage中心。128fieldと一定色では細かな網状泡や気泡群が弱い | 波頭／水深／到達からの生成、流速に従う伸長・分裂・消散。大域coverage＋画素の多段階泡模様／normal／roughness。前傾する波頭・白い崩れ、必要な透明sprayを別段階で扱う |
| 反射・屈折 | 現在の水面反射はSky Cube LOD0・Sun GGX・反射ray Cloud。岩・桟橋の実Scene反射は接続されていない | 既存SSR／GGX filter／Probeを使う。水面receiverとwater除外背景donorのDepth／Normal／Color、detail Normalを選べる公開契約を確認・補完し、confidence付きfallbackへ接続する |
| 浅瀬の光 | 深度による吸収はあるが、海底の集光模様、波頭の薄い光路、散乱の調整が不足 | 同波面・太陽・海底に連動するcaustics、吸収／散乱／Fresnelの一貫した合成。近似と物理的な光輸送の完成を区別する |
| 砂・岩・木・景観 | 岩は粗いGeometry、砂以外は定数材質中心。地形と小物がデモの形に見える | 既存Texture／Normal map／Roughness／Shadow／GIを使う制作。岩壁の層・丸み、砂の多尺度模様、乾湿で変わるnormalと粗さ、遠景形状・植生を整える |
| 空・照明・露出 | Physical Sky／雲LUT／Shadowは存在。Sky face16、Diffuse8／Specular16、雲の形・積分段差・大きい反射塊が制約 | Sun／Sky／水の色・露出を揃え、雲の大域形と侵食・輪郭の明暗、水平線と遠景を調整。品質ごとにLUT／Cube／stepを明示選択する |
| 動画の安定 | 旧変形頂点Motionはあるが、細波Normal・泡・反射／屈折の変化を完全に追跡しない | 前時刻のappearance、reactive／confidence／varianceとHistory棄却。ちらつきを消すため波や泡を一律にぼかさない |
| 水中・水面横断 | 平均平面の別水中構成。変形水面のexit・裏側・連続横断・TIRは未完成 | 同じ波の表裏と光路、部分水没、海上／水中の連続Camera、集光模様・気泡／浮遊物・必要な水滴 |

## 実装順と各工程の成果物

10.63で水際・泡の時間品質改善からQ4の反射・屈折・局所causticsまで初回を接続した。[進捗・費用・残務](water-time-and-optics-progress.md) / [公開C#契約](../spec/water-time-and-optics-v1.md)。連続Film Geometry／coverage、既存HDR donorへのappearance confidence、同Viewのwater receiver／背景Layer SSR、同NormalのSnell方向、既存FFTのHessianと同Sun／地形／Shadowから集光増分を構成する。一般Deferred Material Shadowの実行と借用を補い、32 Native／23Pass／4Historyを維持して20秒の1080p移動共有表示を確認した。GPU中央値13.1788ms、通常短期51.8016FPSで安定60は未達。Q4のphysical照射・一般SSR品質、Q2の固定格子とQ3の泡粒子対応、参考動画品質は未完了。次は反射の評価予算と水際・細泡の動画品質を整え、その後Q5の連続水中へ進む。以下の旧「次」は各時点の履歴。

10.62でQ3の泡の描画用伸長・分裂・細部を接続した。[結果・残務](foam-detail-q3-progress.md) / [公開C#契約](../spec/foam-detail-v1.md)。同Passの現在flow、world固定cellular patch／bubble、二位相の移流・erosionとMip／footprintを使う。20秒の移動Camera・1080p共有表示・4History保持を確認し、明示clear背景合成で24→23Passへ減らした。折れ返る波頭や透明spray、持続的な個々の泡、Q2の水際の角・Q3最終品質受入は未完了。次は水際・泡のTemporal／時間品質、その後Q4。以下の実装順の旧「次」は各時点の履歴。

10.61で光学mask／fallback診断と大きな色境界の修正、Q2のbounded authored初回を接続した。[結果・残務](coastal-runup-progress.md) / [公開C#契約](../spec/coastal-runup-v1.md)。signed三角地形と共通水位／厚さ／接触／flowをGeometry・Coastへ接続し、薄膜の出入りを20秒の実GPU動画で確認した。Q2の品質受入、保存的SWE、実breakingは未完了。次は格子の水際・薄膜／Temporal・到着phase、続いてQ3。Q4では実shading normalを使う屈折seed光路、Scene反射・causticsを補う。既存3視点にRunup近景を追加する。

10.60でQ0の波診断・代表CameraとQ1の初回制作を実GPUへ接続した。[結果と残務](ocean-reference-quality-foundation-progress.md)。10.60時点ではQ0の全光学診断／Q1の品質受入は未完了、Q2以降は「追加計画」だった。10.61の色境界修正・Q2初回実装は上記の最新結果を参照する。既存実装を未着手へ戻すものではない。景観・照明の制作と性能調整は水面工程と並行できるが、単一Productの最終比較では全てを同じSource・時刻・Cameraへ揃える。

| 順 | 制作するもの | 依存・公開API | 完了判断 |
|---|---|---|---|
| Q0 | 代表Camera／天候・時刻／波seedを固定し、波高・勾配・choppiness・岸の接触・光学成分の診断を用意 | 標準C#の制作・Catalog／Inspect。既存field／Captureを再利用し、必要な統計を一般APIとして追加 | 現在画面と不足を各視点で再現できる。包絡値を実波高と誤読しない |
| Q1 | **主波の高さ・輪郭と細波の配分を修正。同時に砂・岩・空・露出を制作** | 既存FFT／帯域構成・Geometry・Material・Sky。RMS目標と保守的boundsを両方持つスペクトル制作、法線／roughnessの距離移行 | 岸に入る前の主波が読め、平行筋だけの水面にならない。近景素材と晴天の水色が同時に成立する |
| Q2 | **遡上→薄い水膜→引き波→湿り保持／乾燥** | signed terrain＋水位／厚さ／流速／接触field。既存Compute→Geometry／Material／Coast Historyへ接続。追加stateは公開Resource／History契約で所有する | 波が乾いた浜へ届いて後退し、湿りが残る。水膜・泡・砂の接触線が一致し、Cameraを動かしてもworld位置を保持する |
| Q3 | 波頭の非対称化・白い崩れと泡の細部 | Q1・Q2のcrest／flow／depth。大域fieldと画素の微細泡を分ける。折れ返る波頭・透明sprayが必要なら一般Geometry／透明Pass／粒子能力を追加 | 波頭から泡が生まれ、岸で伸びて途切れ消える。白帯や同じ模様の周期的な貼付けに見えない |
| Q4 | 近傍地物の反射、屈折品質、海底caustics | 同Viewでreceiver／donorを明示する一般guide接続、既存SSR／Probe／GGX。波面・太陽・terrain共通入力の公開caustics recipe | 岩／桟橋が適切に反射し、浅瀬で海底と光が読める。画面端・水際のfallbackに硬い線や発光を作らない |
| Q5 | 水面横断と水中の見た目 | 同波の表裏・変形水面exit、適用領域付きRGB輸送、部分水没／TIR・水面境界。Q4のcausticsを共有 | 海上→水際→水中を一続きで撮影できる。青い全画面filterへの突然切替・裏面消失・激しい境界点滅がない |
| Q6 | 景観の仕上げと必要な演出 | Q1から作った地形・材質を完成し、植生／魚／鳥／泡の気泡／水滴を追加。実際に必要な表現だけ一般APIを拡張 | 浜辺と水中の情報量を参照に近づける。低品質な小物の数で水と岸の不足を隠さない |
| Q7 | 全品質のConsole／Reload／保存・性能受入 | 大容量owned bundle、明示品質Profile、必要なGraph融合／寿命共有と前時刻appearance。各工程でも先に必要範囲を接続する | 同じ完成Sceneを再起動・編集して再現でき、動くCameraの1080p実表示と品質・費用を記録する |

計画追加時点の最初の着手はQ0＋Q1。10.60の次は色境界のair-side mask／屈折fallback診断と修正、その後Q2。従来の次工程である遡上／引き波はQ2として維持し、波がほぼ平坦な設定と素材・照明の問題を先に切り分ける。Q7までTemporal／保存を放置せず、追加資源・反復処理・前時刻データが必要になった工程で一般基盤を整える。

### 沿岸モデルの選び方

最初は限定した湾で、岸方向座標と沖の波の位相・包絡から到達／遡上／後退を作る公開C# recipeを比較する。**これは制作した遡上近似であり、浅水化・波向の屈折・回折・流量保存を解いたsolverとは区別する。** 動画品質が不足する、または地形変更に追従できない場合は、沿岸の局所SWE（薄い水の高さ・流速）と沖の波の境界入力へ進む。

通常のSWEだけでは深い海の波の分散関係を再現しない。SWEと分散波を組み合わせる研究は浅深水・遡上の参考になるが、heightfieldのままでは折れ返る砕波の形を完成できない。[NVIDIA／ISTAの論文](https://research.nvidia.com/labs/prl/shallow-water-simulation/files/Dispersive_Waves_in_SWE.pdf)

solver導入時はCFLに従うsubstep、wet／dry境界、非負水深、質量誤差、固定更新と描画補間、rewind／gap／失敗時のstate政策を明示する。公開Graphに反復・ping-pong・追加stateの契約が不足すれば、一般Compute実行として追加する。現在の沿岸RGBA4成分へ全stateを無理に詰め込まない。3D流体全体を最初から必須とせず、参照で必要な砕ける輪郭とsprayの品質から選定する。

世界逆写像の安全性も設計対象。Q1で単にChoppiness clampや残差guardを外さない。既存の正Jacobian／world位置残差を保った許容範囲の再調整を先に行い、強い波が必要なら前方写像・探索・泡の座標系を含む一般の契約を設計する。高さや横変位の変更ではGeometry bounds／前頂点Motion／沿岸fieldを同じ候補へ揃える。

## 品質の受入条件

機能数、数値検査passed、停止画一枚だけで参照品質を達成したとしない。次の代表視点を同じWeather／Time／Seed設定で保存し、参照の対応する場面と比較する。Sceneそのものの完全複製や画素一致は要求しない。

| 視点 | 動画で確認するもの |
|---|---|
| 浜辺から斜めに海岸を見る | 波群の輪郭、沿岸方向に揃いすぎない到達、浅瀬の色、雲・岩壁・砂の質感 |
| 低い水際・濡れ砂の近景 | 遡上・引き波を少なくとも3回、薄い水膜と泡の細部、湿りの残留・乾燥、地形との接触 |
| 沖の水面・低い太陽 | 大波と細波の配分、Sun glint／地物反射、距離で変わるroughness、水平線の安定 |
| 浅瀬の海底を見る | 屈折・吸収・集光模様、反射との配分、水際／画面端fallback |
| 一人称で海上から水中へ横断 | 部分水没、同じ波の表裏、境界の安定、連続した色と光路 |
| 水中から海底と水面裏側を見る | caustics、距離によるRGB輸送、明るさと細部、必要な気泡・魚などの景観情報 |

波周期に合わせて3回の到達を含む長さを選ぶ（目安20〜30秒、周期が長ければ延長）。Camera静止と移動の両方で、規則的な筋・均一白帯・三角形の境界・ちらつき・残像・反射の消失を確認する。Capture動画は画質資料、Captureなしの通常runは性能資料として分ける。追加機能に直接関係する確認へ絞り、成功済み全GPU suiteを毎工程再実行しない。

「波形／岸の動き／泡／光学／材質と景観／空と照明／水中と横断／動画安定」の8項目を、未成立・機能表示・説得力あり・参照と同系統の品質、の4段階で記録する。代表視点のいずれかで機能表示に留まる項目があれば全体完成としない。「参照と同系統」は比較映像を提示して判断し、自己採点だけで認証しない。

## 性能・容量を含めた制作方針

現在の1080p producer・1440×810縮小共有PresentはGPU全区間中央値10.4042ms／p95 12.1106ms。true NoProfileのhost Draw p95 15.9702ms、reply間隔p95 20.0260msで安定60未達。native台帳peakはproducer832.2648MiB＋別consumer33.2227MiB。論理budgetと全native peakを混同しない。性能条件・原本は[10.59進捗](material-fields-and-coast-progress.md#性能の判断)。

新しい高品質構成の**設計目標**はGPU p95約13ms以内を目安に、host／共有Presentを含む16.667msのframe予算へ収めること。CPU／GPU／Presentは重なるため単純な加算で保証しない。これは将来の予算案であり達成値ではない。通常runの中央値／p95／最大／deadline超過数と、移動視点での品質を同じProductについて報告する。平均FPSだけで安定60を宣言しない。

1. **先に主費用を削減して品質の余地を作る。** 現在の反射約2.14ms、可視雲約1.88ms、Temporal resolve約.69msと画像store／出力帯域を対象にする。雲noiseの再利用、低解像度の反射雲S/T、粗さによる明示品質、History直接書込み／ping-pong、同extentのscale省略・Post融合を比較する。細波・水際を一律低解像度にしない。
2. **軽い状態計算と高周波の見た目を分ける。** 現在の沿岸field約.017ms、FFT全体約.03〜.036msは主費用ではない。Historyは到達・flow・coverage・wetnessを保持し、微細泡／砂粒／遠距離の勾配は画素とBRDFで評価する。格子を増やす場合は状態／Stencil／solver費用を実測する。
3. **新しい全画面Passを無条件に増やさない。** 既存24Pass／4HistoryとDPV512KiBが制約になる。互換な演算の融合、Retained更新範囲・入力cache、Transient寿命共有、必要な大容量owned bundleを一般APIへ接続する。追加state／substep／透明Passが必要なら、所有・同期・上限・保存・失敗保持を持つ明示Profileを設計する。旧Profileの無条件上限引上げや独自Passの暗黙削除で済ませない。
4. **限定した湾の完成を先に判定する。** 広域clipmap／quadtree LODはCamera範囲が必要になった時点で実装する。近景で必要な分割を保ちつつ遠景を簡略化し、境界のmorphと前頂点Motionを揃える。限定Sceneの完成を無限海・全Targetの完成へ拡張しない。

品質候補は同じSource／Camera／時刻の比較と実GPU費用をセットで採用する。Low／Balanced／Highの品質を作者が明示選択できる方向とし、未対応Targetや予算超過を具体的に拒否する。通常表示はGPU共有を維持し画像readback0、診断は必要時Captureを使う。

## 設計上の根拠と制作基盤

大きい波のGeometryと、その格子より細かいNormalを分ける考え方は[NVIDIA GPU Gemsの水面制作](https://developer.nvidia.com/gpugems/gpugems/part-i-natural-effects/chapter-1-effective-water-simulation-physical-models)を参照する。遠景でGeometry→Normal→BRDFへ移行し、消える細波の勾配分散を反射の粗さへ反映する方針は[Brunetonらの海面研究・著者資料](https://evasion.inrialpes.fr/~Eric.Bruneton/)を参考にする。

屈折・吸収／散乱・SSR／環境反射を同じ水材質として合成する構成は[EpicのSingle Layer Water資料](https://dev.epicgames.com/documentation/unreal-engine/single-layer-water-shading-model-in-unreal-engine)を参考にする。海底集光は[NVIDIA GPU Gemsのcaustics資料](https://developer.nvidia.com/gpugems/gpugems/part-i-natural-effects/chapter-2-rendering-water-caustics)から低費用の近似と光学的な計算を区別し、今回は同波・Sun・terrainとの対応と動画品質をまず求める。これらは参照動画の内部方式を特定する根拠ではない。

全工程は標準C#のScene／Material／Shader／Pass／Resource／History、型付き入出力、Capabilityと所有検査の上で制作する。recipeの入替え・パラメータ編集・最小例・Catalog／Inspect・必要時Capture・候補失敗旧版保持へ接続する。新しい表現のためにエンジン内部のTidal Cove専用分岐を増やさない。制作工程と機能の追加を、LLM制作評価の成功率・手数改善として未測定のまま宣言しない。

初回の計画追加時点に行ったのは参照映像の再確認、Source／既存成果物の調査、既存公開BuildのCPU数値観測と独立計算、および計画更新。描画コード変更・エンジンBuild・新しいGPU suite／通常runは行っていない。
