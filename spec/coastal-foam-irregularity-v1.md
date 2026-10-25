# 沿岸泡の不規則性・濡れ砂露出の制作契約 v1

2026-10-13。対象はTidal CoveのContinuous制作モード。広い灰色plateと均一な泡筋を、既存の公開C#、固定Mesh、owned Data atlas、同frameの水面・泡支持の範囲で改善する。泡の保存量を増やす工程ではなく、出生・輸送・形状・光学表示の対応を保った制作工程である。

本書の最終再現基準は[凍結v45 receipt](../artifacts/shoreline-quality-20261012/candidate-v45/receipt.json)とその[source](../artifacts/shoreline-quality-20261012/candidate-v45/source)。v36で局所受理した不均一なconnection grammar、低いcap／carrierの同時drain、灰色plateを生んだcoarseCrown光学Maxの削除を採用する。v37〜v44の不受理試作は撤去し、試作契約は末尾の履歴にのみ記録する。v45の最終近景640Present／Scene360Presentの実描画を確認済み。**波打ち際の参考品質は未達**であり、局所受理を全体の品質完成へ広げない。

## 実際の接続と作者の入口

| 宣言 | 責務と接続 |
| --- | --- |
| [Scene.cs](../assets/showcase/tidal-cove/Scene.cs) | `ShoreFoamClumpRecipe`のCohort carrier・残留小泡を、固定ID・index・UVの同Meshで生成。`RenderSceneBuilder.SetGeometry`へ渡し、前成功頂点によるMotionを使う。 |
| [AppearanceAssets.cs](../assets/showcase/tidal-cove/AppearanceAssets.cs) | 実manifestに含まれる`CoastalFoamDetail.Create`で128×128 RGBAの静的Data atlasを生成する。独立した同名の別ソースを実製品として参照しない。 |
| [CoastalRecipe.cs](../assets/showcase/tidal-cove/CoastalRecipe.cs) | 同packet clock・曲線・width・wet支持を生成。`SurfPacketRecipe.ShaderSurfPacketSample.AeratedBodySupport`はfresh表示用の宣言支持であり、保存された泡massではない。 |
| [Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs) | `AuthorFoamDetail`、`ShoreFoamPattern`、`TailAppearanceMaterial`、`ThinRearSwashFilm`を公開typed Graphへ接続する。Geometry、Signal、Color、Sandは同じ選択済みtextureを使う。 |
| [FoamShapeChecks.cs](../assets/showcase/tidal-cove/FoamShapeChecks.cs) | `TidalCoveFoamCarrierChecksModule`による有限のCPU shape・atlas検査。画質認定とは区別する。 |
| [Module.cs](../assets/showcase/tidal-cove/Module.cs) | `foamTailAppearanceCore`、`foamDetail`、`whitewaterGeometry`、`swashFilmAppearance`等で使用中の制作方針と限界をInspectへ返す。 |

作者は`RenderAuthoringComposer`、`RenderShaderBuilder.Graph`と型付き`ShaderExpr`で式を組み立てる。水面は`OceanGeometryAuthoring.BuildWithVertexField`、`OceanGeometryVertexField.Sample`、`OceanSurfaceAuthoring.AddWorldHeight`、保存泡は`WaterCoastMaterialComposition`のmaterial/deformation読取、光学は`WaterSurfaceAppearance`と`WaterSurfaceAuthoring.BuildAuthoredShared`へ接続する。textureは`Texture2DAsset`→`ForwardTexturePayload.Encode`→`FoamDetailTexture.Load`のowned payloadで渡す。

今回のv33〜v45制作差分はゲームC#内で完結し、今回のatlas／Shader候補のためのengine再Buildは行わない。新しいengine専用Pass、Sample名によるengine分岐、resource型を追加しない。既存の独立泡合成APIは受理済みruntimeから再利用する。receiptにある本工程全体の過去3engine Buildと、この制作候補でのBuild0を区別する。最終はv36のAppearanceAssets／FoamShapeChecks／Pipeline／Moduleへ戻し、Pipelineの未使用coarseCrown／fine aperture式生成を除去、Moduleのtail読取を3tapとし、Yを幾何crown表示に訂正する差分だけを加えた。これは品質を受理してから抽出する沿岸部品の候補であり、汎用沿岸部品の完成を意味しない。

## 不均一な接続grammarと低い断面

12pocketに4種類の`CohortNetworkPattern`を割り当てる。短い両側分岐、深さ・attachmentの異なる両側分岐、skewを持つ片側分岐、左右を交代する片側分岐を含み、全てを同じY型のseed違いにしない。割当は`[0,2,1,3,1,0,3,2,0,1,2,3]`。36strand slotを維持し、存在するbranchは30。非選択のslotは確保したまま支持を0にし、常時30本が画面に見えるとは主張しない。

各strandの13ringは時間不変の単調なparameterを使う。ring位置の微分下限は`1-|a|-|b|>.37`で、逆順を作らず異なる密度で配分する。12pocketの元出生epochからbranch delayを差し引いてageを作り、delayは最大.40秒、寿命は最大3.6秒。別moduloでbranchだけを再出生させない。

幅だけ細くして高い棒を残さないよう、同ageで水平・垂直断面を同時に排水する。`S(x,a,b)`をC1 smoothstepとして、現在のcarrierは次を使う。

```text
widthDrain  = 1 - .35 * S(age,.75,2.40)
heightDrain = 1 - .30 * S(age,.70,2.40)
halfWidth   = (.004 + materialWidth * thin * emerged * widthDrain) * tipScale
radiusY     = (.003 + height * crownProfile * emerged * heightDrain)
              * tipScale * thin * widthDrain
```

`born/gone/contact/cut`による支持、出生時の`BirthWashSupport`、個々の残留IDの出生・消散を保持する。低い残留capはcarrier三角形の座面へ接続するが、有限のmarker支持であり、全側面の溶接・solid union・GPU波面との完全接触ではない。閉shellの50頂点lobe、14side×13ring strand、合計19,424頂点／113,040indices、Bounds、静的UV、固定topology Motionを維持する。Legacyの形状演算と旧UV経路は別に保つ。

## 静的atlasと実mip

Continuousのみ`CoastalFoamDetail.Create(128,731,irregular:true)`を選択する。Legacyは旧payloadを使う。Linear/Repeat、`TextureColorSpace.Data`、area mip生成、8mip、同texture構造・論理87,380bytesを維持する。最終v45はv36のatlasへ復旧し、旧G/Aのbyteを**全mipで保持**する。R/Bのみが不均一なirregular payloadとなる。144capの新G/A、`cellularPores`選択、実threshold平均計算は最終Sourceに残さない。

| channel | 最終v45の役割 |
| --- | --- |
| R | unequalな広い排水massとbridge密度。Geometryの2×2 mipでも差が残る低周波成分を含む。 |
| B | 4個の大小・曲率が異なる連結開口と疎なoff-grid小孔。静的level setを輸送mean age・densityで開く。 |
| G | 旧小孔・grainのcoverage減衰。保存量や気泡volumeではない。 |
| A | 旧fine cap高さのNormal用field。alphaでも主水面Geometryの高さでもない。 |

Aは閉泡Materialのattached UVによる既存4tap Normalへ接続する。主水面の`FoamRadiance`へ新しいcap Normalを接続する試作は撤去する。Gによるcoverageの細部、閉泡MaterialのAによる陰影、水のreflection用Normalを区別し、閉泡の凹凸を水全体のreflectionへ混入させない。

GeometryのBは2.6m tile／固定LOD4の8×8、Rは.70m tile／固定LOD6の2×2を読む。Bは約32.5cm、Rは約35cmのtexel幅を持つため、128px全てがGeometryの孔になるとは扱わない。光学は同texture・同輸送座標からview footprintに応じたLODを読む。R/Bは同atlasにあるがtile scaleが異なり、一つの共通fracture graphや全細孔の形状一致を意味しない。

elapsed clockでtextureを移動せず、同material座標・mean ageによる静的集合の侵食として扱う。area mip平均と非線形thresholdの組合せは、厳密な孔面積保存ではない。

## 輸送泡のcoverageとGeometry crown

Continuousのtail coreは`e=q*(1-S(meanAge,1.5,8))`、`coverage=e²`をGeometry・光学で共有する。四cell premultiplied momentsから読むmean age／出生座標、quotient/product微分、epoch拒否、cold/Clearの0を保持する。

Geometryのbody .004m・rim .008mは実densityを高さと勾配へ乗算する。ground hold、actual vertex field Wのbody-or-rim支持、Wash Leading除外を維持する。YにあるcoarseCrownはGeometry診断として残し、Signalの光学coverageを`Max(fineDensity,coarseCrown)`で押し上げる経路は削除する。最終v45では使わなくなったcoarseCrown／fine apertureのGraph式自体も生成しない。粗い隆起がfine開口を白いplateで埋め戻さないためである。ModuleのY説明も光学独立populationではなく幾何reliefの表示へ一致させる。

`RearCoverage`のtexture読取はB開口、R bridge、G fine grainの**計3tap**。Gは同輸送material座標の.27m tileを`S(G,.62,.78)`で読み、footprint .015〜.060mで明示area .84へ移行する。resolved rimとunresolved tail areaの両方へ乗算し、新しいworld固定の泡列を足さない。water rimの厚い光路、低density interior、coarse W gateは別の役割として保つ。area .84は作者のunresolved appearance近似であり、厳密な非線形面積保存ではない。

## 最終v45 fresh chartの固定条件

freshは瞬間出生のappearance proxyで、輸送済み物質のmaterial trackingとは区別する。`AeratedBodySupport=foamEnvelope*Band(q,-1.05,-.40,.20,.65)`を光学支持に使い、CrestFoam源は引き続き同bodyに`lobes.Density`を掛ける。源mass、collapse、flow、Historyを表示の白さで増量しない。

最終v45はsin warpを持たないrotated REST XZ **1.45m** chartと、実visible Yを使う**.93m** face chartを持つ。Rのsample結果を`normal.y²/max(dot(normal,normal),1e-12)`で連続blendしてから`S(R,.40,.54)`を適用する。各chartのthresholdを先に適用する不受理試作の順序は残さない。footprint .08〜.35mでarea .54へ移行する。world/view footprintは実arclength metricでも輸送物質のmaterial trackingでもない。

face chartの同atlas Gを**.23m**で追加読取し、`S(G,.62,.78)`、footprint .015〜.060mで明示area **.84**へ移行する。同fine maskをdense Edgeへも掛け、freshの開口をEdgeが再充填しない。閉泡shellのattached UV G/A Normalとは別であり、細孔のresolved Geometryやself-shadowを追加したものではない。この主波設定への復旧を、主波の参考品質達成とは扱わない。

## Film、泡合成、濡れ砂の分離

Continuousの通常Colorは`WaterSurfaceFoamCompositing.IndependentCoverage`を使う。raw foamを`f`、光学Filmを`film`として、`s=f+(1-f)*film`を外側coverageへ渡し、内側のfoam mixだけを`f/s`にする。raw Signal、FoamRadiance、Scattering、診断の`f`は保持する。非有限値や`0<=f<=s<=1`に反する候補は拒否し、旧受理版を保持する。

`ConfigureRefractionBoundary`の既存`SurfaceCoverageFromDonor`経路と実raster ObjectId／Depthによる部分水没を保持する。same-UVの宣言済み泡donorは` s=1 `を維持し、泡を背景から二重に復帰させない。Film proxyだけでopaque泡の露出やrejected backgroundを変えない。

`ThinRearSwashFilm`は同6C2 offset、width、rear rise q .7〜1.5m、land start -.12〜.02mを使う。Wash源の上側land ceiling .50m、先端末端cutoff、packet expiryによる除外は使わず、生きた後方の浅い残留へ届かせる。rendered depth .12〜.35mで元のFilmへ戻し、full maskで`geometricFilm*.04`にする。phase seamは.25秒のC1 blend、Color専用`tidalSwashFilmPhase`は同elapsed packet clockから更新する。Signalのclockは変更しない。

これは**泡隆起後の現在rendered depth**に対する光学proxyであり、pre-lift depthや正確なCohort ageを取得していない。ShoreLayersのGはraw geometric Filmのままなので、proxyの強さを直接示さない。

水layerがinactiveの孔では、Filmではなく同UVのbackground Sand／閉泡が表示される。Sandは同輸送座標・age・apertureを共有し、rimは実core densityを使い、water側のrim exponent6を使わない。`interiorDensityMultiplier=0`により**排水孔の中立色BaseColor/Roughness tintを0**にする。全てのSand foamを消す設定ではなく、raised rimは残る。wet albedo .62、Continuous wet roughness .50を維持し、孔では実際の濡れ砂を露出する。

## 容量と確認範囲

Geometryは4,077nodes／Native32／resources5を維持し、上限はnodes4,096／Native32／resources8。既存作者24Pass／4Historyと同owned texture、Mesh容量、同期・Historyの拒否契約を維持する。新texture resource、Native定義、Pass、Historyは追加しない。texture読取回数とGraph node費用は、構造上のresource数と別に扱う。

[CPU v33 carrier report](../artifacts/shoreline-quality-20261012/cpu-v33-carrier/report.json)の**27check／5clock**（0、6.6、7.8、15.3、9.2秒）を最終へ継承する。Scene、CoastalRecipe、AppearanceAssets、FoamShapeChecksの4入力が凍結v45とbyte一致することを照合済み。固定payload、Bounds、有限Normal、静的UV、退役、carrier上の有限marker、30branchの多様性、全mip旧G/A保持、実Geometry mipのR/B contrastを対象とする。Pipeline／fresh Shaderの差分をこのCPU結果で認証しない。旧Legacy79／Cohort99／v19 Network34を再実行・合算しない。v40の30checkは不採用G/A試作だけの証拠で、最終27checkへ合算・付け替えしない。

| 最終が継承するv33 CPU実測・宣言 | 値と範囲 |
| --- | --- |
| Mesh | 19,424頂点／113,040indices／1,073,728bytes。同topology・Motion。 |
| 有限carrier marker | 458点。carrier三角形の投影内かつ上面からの最大高さ1.000109mm。全shell contactの証明ではない。 |
| 全検査頂点の対ground最大高さ | 46.571mm。GPU海面との高さ差ではない。 |
| atlas SHA256 | `39378c744b6ecd6381f7372db8a360dff2150976fd8d0f5481327b2bc39680b5`。 |

4入力のSHA256は[CPU v33 receipt](../artifacts/shoreline-quality-20261012/cpu-v33-carrier/receipt.json)と最終v45の凍結Sourceを基準にする。Module文言やPipelineの未使用式生成削減はこの4入力とは別の差分として保持する。

実画像はCamera、clock列、History開始条件、使用Source／製品を照合して比較する。[画像比較tool契約](shoreline-image-review-v1.md)の白領域・cluster等はscreen-space proxyであり、参考品質をscoreだけで認定しない。v36の局所画質受理、不採用試作、最終v45の描画確認を分けて残す。[近景640Present](../artifacts/shoreline-quality-20261012/quality-v45-close/summary.json)／[Scene360Present](../artifacts/shoreline-quality-20261012/quality-v45-scene/summary.json)は同Source SHA256 `e262fa4d4eedec26e2bef589515fe0004a3539b9635a0f0bec9c14f2f105107f`を使用し、通常画像readback／CPU転送0、全回収を確認した。両runはNoProfileであり、GPU時間・scanout FPS・厳密なcold-History A/Bの認定に使わない。性能、安定60FPS、参考動画全体の品質、全Target、全時刻の接触・非退化は未認証である。

## 候補履歴と残課題

v37の不採用条件は[当時の凍結receipt](../artifacts/shoreline-quality-20261012/candidate-v37/receipt.json)へ残す。sin-warp REST .51m／face .37m、Rを各chart先に`.55〜.80`でthreshold、1.5footprint bound、Gは`.68m／.83〜.90`、unresolved areaは`.68`であった。大きい無地の布片・孔／密度不足を解消できず、最終には残さない。

v38／v39の[CPU report](../artifacts/shoreline-quality-20261012/cpu-v38-carrier/report.json)／[CPU report](../artifacts/shoreline-quality-20261012/cpu-v39-carrier/report.json)は`LIVE_SOURCE_INSPECTION_METADATA`の4096文字上限違反で不受理。compile成功やfixture内部の計算を正式なinspection成功として数えない。v40は新G/Aのプレビューをmip3の16×16 payloadへ縮めて修正し、**Bound自体を増やしていない**。原本と候補の失敗状態を保持する。

v40は144個の大小丸泡capのGdensity／Aheightをsmooth product unionした静的2D atlas試作。旧irregular R/B全mipとLegacy全payloadを保持し、fresh REST .51m／face .37mのRを各chart先に`S(.42,.70)`、G .68mを`S(.62,.78)`、fresh footprint .03〜.10m／tail .015〜.060mを実base threshold平均`.4929928705`へ寄せた。A平均は`.1419304381`。この[CPU30check／5clock](../artifacts/shoreline-quality-20261012/cpu-v40-carrier/report.json)は成功したが、実画質は大きい無地布片・孔／密度不足が残り不採用。最終に144cap、mean計算、新G/Aを残さない。

v42／v43のshared Normal試作は泡の凹凸がwater reflectionにも作用し、v44は青紫の塑性片に見える不受理結果となった。新しいA由来の主水面Normal接続と関連試作設定を全て撤去する。CPUのatlas／shape成立をこれらの画質受理へ読み替えない。

今の残課題は参照写真のbodyから細枝へ続く支持付きの形、密集した微細泡の陰影を水の反射Normalへ混入させず表示する契約、崩れ・孔の成長の時間品質である。最終v45の局所改善を足場とし、次の制作候補も実画像で判断する。波打ち際の品質が受理されるまで、汎用沿岸部品の抽出と自動修正loopによる完成を先取りしない。
