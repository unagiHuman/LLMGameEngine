# 細波の選択Normal guide・時間応答 v1

Tidal Coveの反射／屈折は同frameの細波shading Normalで動く。一方、従来のpacked Surface HistoryはG-bufferの幾何Normalを使い、細波の位相・filter変化をnormal acceptanceへ含めなかった。これはGeometry Motionの不具合ではない。Motionは固定SurfaceUVから旧成功GPU頂点と旧Cameraを参照するため、水面の幾何対応は保持している。

## 公開制作入口

`TemporalSurfaceHistoryAuthoring.BuildWithGuideNormal`は、既存のPack／Resolveそれぞれで`TemporalSurfaceGuideNormalFactory`を呼ぶ。Contextは同Viewのpixel UV、幾何DeviceDepth、unit GeometricNormal、現在Guide、exact CurrentIdentityを渡す。返値は同builderのWorldNormalで、visible surfaceではfinite unit（長さ二乗`.99..1.01`）、canonical backgroundではzeroを要求する。幾何guideとidentityはchecked Divideでfactory条件の外側でも有限性を検査し、Normal置換で不正な元データを隠さない。別owner／意味を拒否し、動的不正NormalはGPU候補guardで失敗する。

これは**受入に使うNormal方針の明示選択**であり、元の幾何Normalだけの受入を数学的に厳しくする機能とは限らない。幾何depth、exact ID、Motion対応、同じnearest donorとcold処理は変更しない。旧`Build`のCLR入口とnull方針は従来の幾何Normalを使い、旧canonical IR／generated Sourceを維持する。packed Normalの12＋12bit精度、保守的`.003` dot margin、旧normal cosine thresholdアルゴリズムは変更しない。

`ShaderTemporalSurface`と`TemporalSurfaceAppearanceContext`のnullable `PreviousGuide`／`CurrentIdentity`は、既存再投影が既に算出した同graph式を公開する。PreviousGuideは同nearest packed donorをdecodeした値であり、追加History・sample・buffer・pixel checkpointを作らない。Contextの既存positional constructorは維持し、これらを公開しないrecipeではnullとなる。

## Normal変化による混合率

`TemporalAppearanceAuthoring.NormalConfidence`は、selected current／decoded previousのguideを比較する。両visible unit Normalを正規化した距離から、authorが明示した旧NormalのEuclidean error boundを引く。

`lowerChange = max(length(unitCurrent - unitDecodedPrevious) - previousErrorBound, 0)`

`confidence = 1 - smoothstep(fullDistance, rejectionDistance, lowerChange)`

`TemporalNormalAppearanceOptions`はfiniteな`0 <= full < reject <= 2`、`0 <= previousErrorBound <= 2`を要求する。非finite・非unit visible guideと非canonical backgroundを拒否する。canonical backgroundにはconfidence0を返す。独立double CPU helperはこの応答だけを評価し、packing・再投影・3×3 clamp・蓄積を模擬しない。

距離下限は量子化だけによる偽の変化を避けるためのもので、真の変化をすべて検出する証明ではない。このconfidenceは、選択guideで受理されたHistoryの重みを減らすだけで、depth／identity／Motion受入を緩和できない。guide方針選択自体との区別を保つ。

## Tidalの明示候補

`TIDAL_WATER_TEMPORAL=Legacy|FineWave`をScene候補生成前に固定する。null／空はLegacy、未知値は拒否する。Legacyは従来の`.56` HistoryWeight、`.8` NormalCosThreshold、`.002` DepthTolerance、`.035` absolute／`.2` relative／3倍のColorConfidenceをそのまま使う。

FineWaveではexact ObjectId1の水面だけを公開Whenで選び、同公開`DetailNormal`を現在World位置と幾何Normalから再評価する。非水は従来のGeometricNormalを選ぶ。追加のfull-resolution HDRやSignalの寿命延長を使わず、既存のPackとResolveの2shaderへ`HistoryClockUniform`を宣言し、Signalと同じelapsedをそれぞれ更新する。animation clockはappearance hashのreset対象から既存規約に従って除外される。保存するpacked Normalは、同frameの成功・所有契約と既存History storeに従う。候補失敗、epoch／identity／geometry対応変更、Camera cut等のreset契約を変更しない。

水面のconfidenceは既存ColorConfidenceへNormalConfidenceを乗算する。full distance`.01`、reject`.04`、旧packed normal error`.003`を使う。非水には従来のColorConfidenceを返し、全SceneのHistoryWeightを一律に削減しない。細波はworld位置に基づくEulerian appearanceなので、旧幾何donorが参照する位置の旧shading Normalをそのまま比較する。Patternの仮想移動をGeometry Motionへ混ぜない。移動Cameraによる光学変化には既存HDR差検査も残す。

この応答は現在の8解析波と有限roughness lobeに対する制作presetで、実glintのoptical flowや全表現の最適な時間filterではない。roughness／露出／波数を一律変更せず、微細な反射の残像とalias、guide再評価の費用を同条件の動画・profileで判断する。24Pass／4History／Graph96、Native32／4096node／8resource、旧保存／容量上限を引き上げない。公開APIの[限定fixture](../artifacts/ocean-quality-stability/focused/README.md)と実Sceneの確認は区別する。広帯域FFT細波、SSR donor自体のMotion、連続水中、全Target・参考映像品質・安定60FPSは別工程である。
