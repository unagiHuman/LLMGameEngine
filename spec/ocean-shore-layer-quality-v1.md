# 水際の層診断と輸送泡appearanceの支持 v1

2026-10-10。Tidal Cove 10.94の初回改修。[10.93の泡relief契約](ocean-shore-foam-relief-v1.md)を保ち、白い面が泡・薄膜・反射のどこから生じるかを確認するSample診断と、輸送済み泡のappearance支持を追加する。制作候補の根拠は[凍結stage-v4](../artifacts/ocean-shore-layer-quality/stage-v4/freeze.json)の`Pipeline.cs`／`Module.cs`／`run.ps1`である。通常画面の品質受理・GPU性能・参考映像への到達は別途記録する。

## 輸送泡のappearanceを同じ年齢付き支持へ寄せる

既存Coast fieldから読んだcoverageを`q`、coverage-premultiplied ageから復元したmean ageを`a`とする。`S(low,high,x)`は端でクランプした三次smoothstepである。

```text
F(a) = 1 - S(1.5秒, 8秒, a)
qAppearance = (q * F(a))²
```

`TailAppearanceMaterial`は公開`ShaderWaterFoamMaterialSample`の`Coverage`だけをこの式へ置き換える。`Gradient`経路では`ShaderWaterFoamMaterialDeformationSample.Material`へ、`Mean`経路ではmaterial sampleへ同じ変換を適用し、その後に既存の細部coverage readerを使う。

```csharp
transported = transported with
{
    Material = TailAppearanceMaterial(builder, transported.Material)
};
var detailCoverage = detail.SampleDeformedMaterialCoverage(
    transported, footprint, ReferenceWhitewaterDetail);
```

細部readerのcoverageに依存する侵食を通すため、最後の白色opacityだけを下げる調整とは異なる。疎な尾部と古い残留泡の穴を広げる制作上の支持であり、Coast fieldのcoverageや輸送量を変更する処理ではない。

mean age、物質座標、商微分、変形metrics、confidenceは元の輸送sampleを保持する。既存readerのfinite・coverage範囲・変形契約を利用し、無効値の拒否を解除しない。History、packing、donor、泡源、signed flow、時間と座標の契約も維持する。

10.93の尾部Geometry高さは、同じ`qF`を使う`h=.035m*(qF)²*E(contactDepth)`である。今回のappearanceはその二乗の核へ寄せる。`E`はunlifted contactと地形から求める支持なので、rendered depthによる可視gateとの完全一致を意味しない。Geometry高さ・微分・Normal・出生shell・Film・格子配置は変更しない。

引き続き細部readerの年齢侵食を適用し、既存の年齢別opacityは`.9〜4.5秒`で最終`.55`へ落ちる。fresh／storedのunion、display gain `1.10`、最終`S(.01m,.07m,renderedY-exactTerrain)` gateも維持する。fresh入力は現在の画面から得るshallow／slope coverageへheight／front gateを掛けたappearance proxyであり、保存された出生maskや一般contact classifierではない。今回の変換をfresh入力には適用しない。

適用は既存のReference Coast Quality＋Material transportのappearance分岐内に限定する。10.93のLegacy／既定の条件外分岐は維持する。

## SampleのLayers診断

`run.ps1 -ShoreLayerDiagnostic Layers`、または`TIDAL_SHORE_LAYER_DIAGNOSTIC=Layers`で選ぶ。未設定／空／`None`は通常表示。Surface modeかつ他のWater／Shadow診断なしを要求し、不正な値や組合せは具体的に拒否する。これはゲーム側の診断recipeであり、公開`WaterSurfaceDiagnosticView` enumの拡張ではない。

`WaterSurfaceAuthoring`が返すFrameTransientの`Signal`を、Motionへのaliasより前に公開Color Passで読む。現在ViewのDepth、共有shading Normal、反射Color、同じexact terrainから次を構成する。有効なwater signal以外は黒で出力する。

| チャンネル | Tone前の意味 |
| --- | --- |
| R | `Signal.w`：fresh／stored細部、union、rendered depth gateを通った最終泡coverage |
| G | `WaterFilmAuthoring.Coverage(renderedY, exactTerrain)`：再構築位置で評価した薄膜coverage |
| B | `L/(1+L)`：`L = FilmCoverage * (1-FoamCoverage) * Fresnel * max(luminance(Reflection),0)` |

Fresnelは同じViewのincident directionと共有shading Normalによる水のSchlick式、輝度係数は`(.2126,.7152,.0722)`を使う。Bは合成での反射寄与を読みやすく圧縮した値であり、反射textureの生輝度ではない。入力のfinite検査を保ち、無効値を正常な黒へ置き換えない。

Layersは水Colorの後で返し、通常のAir、Motion、Water Temporal、Lensを通さない。作者診断の実構成は[summary-diagnostic-v2](../artifacts/ocean-shore-layer-quality/summary-diagnostic-v2/summary.json)の凍結stage-v2で19作者Pass／2Historyと確認済みである。stage-v4の通常表示に対する品質・性能確認とは区別する。

保存されたPNGはTarget Tone／FXAAとPresentを通った表示画像である。raw tensorやlinear RGBの数値測定ではなく、表示RGBをそのまま上表のcoverage／輝度値として読むことはできない。

## 予算と今回の限界

通常`None`は24作者Pass／4Historyを維持する。`TailAppearanceMaterial`は既存sampleの型付き演算だけを追加し、atlas、texture read数、Resource、Pass、History、Geometry読取を増やさない。Layersは別の診断構成であり、通常構成とのPass列一致を主張しない。両構成でNative32／nodes4096／resources8の既存上限を保つ。

新Engine API／Backend／保存schemaを追加せず、凍結manifestの19 Engine／Live製品を完全hash一致で再利用する。この仕様は輸送泡の完全立体化、自然な破断、複数cohort、freshと出生Geometryの完全な支持一致、Filmの異なる三角格子による不一致、参考品質や安定60FPSの解消を認証しない。
