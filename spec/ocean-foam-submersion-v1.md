# 同frameの波面と閉泡の部分水没

2026-10-11。[前成功形状Motion](cpu-deformation-motion-v1.md)に続く、Tidal Coveの水上Camera／Continuous構成の契約。[実装と確認](../plans/ocean-foam-submersion-progress.md)。

## 現在の実形状で前後を決める

主Deferredは現在の変形水面、閉じたCPU泡、地面を描く。背景Layerは水Object1だけを除き、同じ現在の泡と地面を描く。主Depthが背景Depthより手前で、既存air-side facing／monotonic判定を通る画素だけ水として合成する。露出した泡は通常のopaque表示を保ち、水が手前にある部分だけ光学合成に入る。

これは実rasterの可視交差である。CPUの平均水位や近似packet高さで泡を染めず、foldした水面をworldXZから単一高さへ逆変換しない。CPU泡の出生と形状は引き続き作者のWash／terrainに従い、波面接触solverではない。

## 屈折先の表面を区別する

`WaterSurfaceAppearance.ReadRefractionDonorIdentity=true`を宣言すると、背景のDepthとexact ObjectIdを一つのsampled resourceで借りる。`WaterSurfaceRefractionDonorContext.DonorIdentity`は`DonorTexelUv`と同じtexelの`(low16,high16,0,valid)`。`SameUvIdentity`は水画素自身の背景texelで、屈折先とは別の証拠である。読み取りを宣言しなければ両方null、旧ctorと旧Shader経路を保持する。

SurfaceMatchedの静的海底referenceは、閉泡の表面を表さない。ゲームの`tidalTopSurfaceMatchPolicy`は、現在の有効donorが宣言済みの`ShoreFoamObjectId`にexact一致する場合だけ、海底との追加比較倍率を1にする。元のwater-front判定、背景Depth／ViewDepth、Snell方向とのray誤差、画面端confidenceを通り抜けることはできない。非泡には従来の海底／石側面policyを保持する。

既存Signal.zは現在水面から現在donorのWorld位置までの距離を最大光路で制限する。既存Colorはその距離でRGB Beer–Lambert吸収と散乱を一度だけ適用する。泡に固定した色や別の吸収を重ねない。acceptedとfallbackは光学色でconfidence合成し、異なる光路やUVを先に混ぜない。

## 薄膜から白い背景を戻さない

`WaterSurfaceCoverageFromDonor`は既存coverage callbackの明示代替で、同refraction contextと最終Signal.wを受ける。`SurfaceCoverage`／`FromPosition`／`FromFoam`と併用は拒否する。返却値は同builderの有限[0,1]、既存coverage guardで検査し、inactiveや診断でも数値不正を隠さない。

Tidal Coveはsame-UV背景が閉泡にexact一致する画素のcoverageを1にする。水が実際に手前にあるかは外側の既存active maskが決める。これにより、薄いFilmの`lerp(background,water,coverage)`から未吸収の白泡が再流入するのを止める。非泡は従来の`max(Film,foam)`を使用し、旧coverage値の数値／範囲検査もeagerに残す。coverage変更は屈折confidenceやfirst-hitの証明ではない。

## 選択と予算

`run.ps1 -FoamSubmersion Auto/Raster/Legacy`と`TIDAL_FOAM_SUBMERSION`を使用する。Autoは閉泡ありでRaster、なしでLegacy。明示Rasterで閉泡がない構成は具体的に拒否する。Rasterの新接続はSurfaceMatchedだけに適用し、他の境界比較は従来の意味を保持する。Legacyは元の海底policyとcoverage Shaderを使う。

24作者Pass／4History、4096nodes／32Native／8Shader resources、Deferred256MiB、owned8MiB、Cook32製品／64MiBの上限を維持する。Depth／IDのpairは背景が既に所有する2imageのborrowであり、新しいframebufferやHistoryを追加しない。native descriptor数は2枚を正しく数え、Device上限を検査する。Shader resource宣言数とnative descriptor数を混同しない。

## 次の境界

今回の範囲は水上Cameraから見える最前の水面と同View背景donor。隠れた泡の発見、一般ray／triangle first-hit、複数interface、閉体積の内外、Camera／near planeの部分水没、水面裏側のdeformed exitとTIRは後続。既存Underwaterの平均平面処理をこれらの完成と扱わない。

泡の細かい気泡形状・自然な破裂と参考映像の品質、60FPS、完全owned8MiB、全root／SDK／NativeAOT／他Targetの検証は別工程として保持する。
