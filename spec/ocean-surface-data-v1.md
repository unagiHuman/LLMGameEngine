# 海の共有表面データ制作契約

2026-10-12。改善案③「波・泡・光学が参照する共通データ契約」を先に整え、②[型付きShader部品](shader-components-v1.md)へ接続する。[①差分反映・④比較Session](live-authoring-session-v1.md)は引き続き利用する。

## 公開C#入口

`OceanSurfaceData`は、既存の型付き式を同じGraph上で束ねる不変の制作データである。`FromParametric`／`FromTemporal`／`FromRendered`／`FromRaster`を使い、`Require…`で必要なchannelを要求する。未提供の時間微分・Normal・材質座標は具体的に拒否し、0や平面へ置き換えない。Graphと意味を検査し、実生成頂点／Viewの式については、既存sample依存と渡された資源も照合する。依存の存在は任意の作者式の形状一致・時計一致・全GPU世代一致の証明ではない。

`OceanSurfaceQuery.GridUv`は変形前の正規化格子座標、`WorldRest`はY-upのworld rest位置である。`RequireGridUv`／`RequireWorldRest`で型付きの元の式を取得できる。どちらも輸送泡の出生座標ではない。Camera latticeがworld restから内部UVを求める場合、metadataのための追加UV式を作らない。

```csharp
// fieldsは公開FFTなどの作者が選んだ同frameのproducer。
var recipe = new OceanSurfaceDataRecipe((shader, query) =>
{
    var uv = query.RequireGridUv(shader);
    var wave = fields.SampleTemporalSurface(shader, uv, "waveField");
    return OceanSurfaceData.FromTemporal(shader, "main-wave", query, wave);
});
var data = recipe.Sample(shader, OceanSurfaceQuery.GridUv(parameterUv));
var wave = data.RequireTemporal(shader); // 同じ式をGeometryと他の作者部品へ渡す
```

factoryは普通のC#で差し替える。サンプリングごとに同じGraphの同じquery objectを返す契約であり、可変closureの暗黙cacheを持たない。既存`OceanSurfaceRecipe`も維持する。

## 異なるデータの意味

| channel／領域 | 意味 |
|---|---|
| ParametricRecipe | 作者が選んだ連続再構築のPositionとTangentX/Z。接線は変形basisで、実Triangle補間とは異なる |
| ParameterTimeDerivative | 固定parameterでのdPosition/dTime。流体の粒子速度、泡flow、Motionではない |
| GeneratedTriangles | 現在の生成TriangleのPositionと正規化した補間頂点Normal。実Geometry handleを保持し、両式の既存頂点Buffer依存を確認する |
| RasterPixel | 既に復元した同ViewのPosition／幾何Normal。既存Depth／Normal依存を確認する |
| AuthoredContact | 持上げ前のRunupモデルの水厚・接触・地形と泡flow。Film・fold後の実raster水深や光路長ではない |
| FoamMaterial | 既存cohortのcoverage・質量平均年齢・出生座標。個々の粒子IDではない |
| OpticalShading | 作者が選んだ残余細波込みのworld Normalとfootprint。幾何Normalとは分けて扱う |

`WithAuthoredContact`／`WithFoamMaterial`／`WithOpticalShading`は既存式を取り付けた新しい束を返す。ContactはParametricRecipeだけへ取り付ける。sample-and-holdの輸送泡reliefに連続時間微分を発明せず、前成功頂点Motionを維持する。物理／Simulationへfloat結果を戻す入口は追加しない。

`Inspect()`は利用可能channel、座標／query領域、生成頂点resource、Viewの有無を返す。Source IDは作者のラベルである。

## Tidal Coveへの接続

- Coastalのspatial／temporal sampleを束ねる。contact producerのincoming waveと、Film／細波後のrender recipeを別IDにする。Geometryは束の同じ時間付き表面を使う。
- 泡の出生、地形contact、flow callbackは同じ束の持上げ前contactを読む。
- coarse／near集光は現在の生成Triangleを束へ通す。残余細波は既存モデルのまま、公開`ShaderComponent`の明示Position／Normal／Residual入出力へ接続する。
- Signalの水面shadingはraster束のOpticalShadingから返す。既存shared shading Bufferを通して反射／Colorへ渡す。

束と部品境界はPass／Buffer／History／Native／算術式を追加しない。制作Sourceの配置変更に伴うsource mapやCook keyの変化とは区別する。保存は従来どおり展開されたShader／Pass／Resourceが対象であり、このC# objectを新しいGPU保存形式にはしない。

## 残る制作工程

今回の束は全consumerが同じ一枚のGPU fieldを読む仕組みではない。clock／generationの一般snapshot契約、共通の実波面との全contact一致、任意形状のfirst-hit、物理速度、三角面の物質変形と連続時間微分は後続である。算術部分の浅水包絡・泡coverage・残余Normal・集光仮想面は [OceanShaderComponents](ocean-shader-components-v1.md) へ移した。resourceを持つ波・泡・屈折・雲部品へ順次展開し、泡の密集／孔縁の画質は別の品質工程で進める。Shaderの未使用式を暗黙削除して異常値検出を変えない。LLM制作の成功率・完成時間の評価は未実施。
