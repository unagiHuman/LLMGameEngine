# 海の近景Geometry細波・残余Normal v1

2026-10-09、10.81。B1の[中間波長・細波](ocean-wave-bands-v1.md)から、現行格子で解像できる細波heightを実際の描画Geometryへ移す。ゲーム側の公開C#合成で、Geometryに載せた成分をShadingと集光から差し引く。[共通波面・実頂点参照](ocean-surface-consistency-v1.md)と[六工程の設計](ocean-brushup-design-v1.md)を土台にする。

これはSource実装の制作契約である。限定CPU／GPU確認、実画面比較、性能、回収、旧生成の比較結果は別途記録する。限定確認・性能・回収と失敗履歴は[専用進捗](../plans/ocean-geometry-detail-progress.md)を参照し、一般品質の完成とは区別する。

## 選択と互換性

[`GeometryDetailRecipe.cs`](../assets/showcase/tidal-cove/GeometryDetailRecipe.cs)の`ReadGeometryDetail()`は`TIDAL_GEOMETRY_DETAIL`を解決する。

| 入力 | 解決 |
|---|---|
| 未指定／空／`Auto` | `FineWaveQuality=Bands`かつ`CausticSurface=Rendered`なら`Grid`、それ以外は`Virtual` |
| `Virtual` | 細波heightをGeometryへ加えず、従来の仮想細波を使う |
| `Grid` | `Bands`と`Rendered`を必須とし、満たさない候補を具体的な診断で拒否する |

`ReadGeometryDetail()`は未知の文字列を拒否する。水中表示は今回のGrid対象に含めず、Pipelineは明示`Grid`を拒否し、`Auto`／`Virtual`ではGeometry細波を適用しない。水面横断や水中光路の改善は後続工程である。

係数、filter、選択は完全候補のCompile／検査／交換で変更する。通常Parameters更新でpresetを切り替えない。`Legacy`／`Coherent`の係数と、Virtual時の旧Native取得・評価経路を保持し、旧生成／hashの維持は比較検査で確認する。

## Gridに載せる帯域

同じ8modeの波数・phase・gravity/capillary分散・宣言1/60秒露光を使う。露光済み勾配係数を`b_i`、波数を`k_i`、長さを`K_i`とする。Geometry専用の振幅gainは次の固定filterである。

```text
cell = WaterGrid.Size / (WaterGrid.VertexCount - 1)  // 軸別
sigmaG = max(cell.x, cell.z) / sqrt(12)
mask_i = abs(kx_i)*1.25 <= pi/cell.x
         && abs(kz_i)*1.25 <= pi/cell.z
g_i = mask_i ? exp(-0.5*K_i^2*sigmaG^2) : 0
G = sum (b_i*g_i/K_i) * sin(k_i dot worldXZ - omega_i*t + phase_i)
```

現97×97頂点／64×56mではcell約.667×.583m、`sigmaG`約.19245m。Bandsの8波中、1.85mだけがこの軸別maskを通る。1.17m以下を格子へそのまま足さず、残余として評価する。判定は波数長だけでなく各軸に行う。

これは変形前格子に対する固定filterである。1.25の余裕は任意のchoppy Jacobian、岸の急勾配、全時刻、別格子のaliasを保証しない。Cameraに応じてfilter幅を変えないため、通常のCamera移動でGeometryの波形を作り直さない。

`GeometryWaveGain`はmaskとGaussian振幅の積を返す。Shaderの`SampleGeometryRipple`は既存`SampleRippleHeightGradient`へ`footprint=sigmaG, geometryOnly:true`を渡す。共有samplerの`geometryOnly`はmaskだけを適用し、Gaussianを二重に掛けない。高さと勾配は同じ保持係数を使い、空間微分中はfilter幅を固定する。

## Film後の高さと岸fade

[`CoastalRecipe.cs`](../assets/showcase/tidal-cove/CoastalRecipe.cs)は従来どおりFFT、水平choppyと岸taper、interaction、runup、Filmを合成する。Geometry細波を加えるのは、その**Film高さを決めた後**である。

地形の平均面に対する高さを`Hground`として、World-XZで次を評価する。

```text
s = saturate(-Hground / .8m)
A = s*s*(3 - 2*s)
gradA = -6*s*(1-s)/.8m * gradHground
deltaHeight = A*G
gradDeltaHeight = A*gradG + G*gradA
```

岸fadeの勾配を落とすと、位置とNormalが異なる面を表す。`ApplyGeometryEnvelope`は公開の型付き加算・乗算・Dot・Scale・Saturateだけでproduct ruleを構成し、Nativeを追加しない。GはFilm前のWorldPositionから同じ水平XZで評価し、最終Film面へ`OceanSurfaceAuthoring.AddWorldHeight`で足す。高さだけでなく、世界勾配を水平parametric tangentへchain ruleで写した接線も同時に更新する。

接触判定、runup rate、厚さ、wetness、泡sourceとflowは既存macro modelを保持する。細波を接触・泡の新しい砕波sourceや質量保存へ読み替えない。CPU細波height rateも、既存FFT/runupの`-gradient dot (1.3,1.8)`という伝播proxyを置き換えない。

## signed残余と実描画面

画素または集光sourceの要求filterによる細波を`P`とし、表現済み成分を`AG=A*G`とする。

```text
R = P - AG
gradR = gradP - (A*gradG + G*gradA)
```

PにはGeometry用の岸fadeを掛けない。画素footprintとCoarse／Nearのsource filterはそれぞれの従来の要求を使う。遠い画素や粗い集光sourceではPがGより弱くなり、Rが負になることがある。Rや各modeを0へclampせず、その符号を保持する。

Shadingは生成頂点のNormalへ残余勾配だけを加える。反射／屈折／Water Colorは既存の同frame Normal／Footprint共有経路を使う。Rendered集光は現在の生成三角形のPositionと、正規化した頂点Normal補間を読む。そのPositionへ残余height、Normalへ残余勾配を一度加える。頂点Normal補間は三角形のface normalとは異なる。

連続式の`AG+R=P`とRasterの一致を区別する。頂点で評価したAGの高さは三角補間され、Normalも独立に補間・正規化される。残余で差し引くAGは現在World-XZで再評価した解析面であるため、Rasterに残る高さ・Normal補間誤差まで厳密に消すものではない。choppyによる水平座標の補間も誤差に寄与する。Normal誤差は高さ補間誤差の単純な微分とは限らない。近景の三角内・両triangle・境界でこの差を計測し、連続波面や画素単位の完全一致の証明にしない。

## roughnessと相関したpower

BRDFへ渡す消失分散は、Geometryと残余の分け方に依存させない。露光前の有限勾配分散から、画素要求Pで保持する勾配分散を引く。

```text
lostPower = fullSlopeVariance - targetPSlopeVariance
```

既存reflection lobeはこの露光・空間filterの消失分だけを一度受け取る。`full - residualPower`、`full - geometryPower - residualPower`へ変更しない。有限のappearance spectrumと既存roughness近似であり、GGXの無限裾までの厳密な二次momentを定義するものではない。集光の除去powerを追加光量へ変換しない。

AGとRは同じphaseを共有し、独立ではない。固定World-XZでの独立phase ensembleについて、勾配の二乗平均とcross covarianceは次を満たす。

```text
V(P) = V(AG) + V(R) + 2*Cov(AG,R)
```

岸fadeが一定なら、modeごとのGeometry振幅gainは`a_i=A*g_i`、要求gainは`p_i`、残余gainは`r_i=p_i-a_i`で、`q_i=.5*b_i^2`とするとcross covarianceのtraceは`sum q_i*a_i*r_i`である。粗い画素では負になりうる。

岸fadeの勾配がある位置では`f_i=g_i^2*|gradA|^2/K_i^2`を含める。

```text
V(AG)       = sum q_i * (A^2*g_i^2 + f_i)
V(R)        = sum q_i * ((p_i-A*g_i)^2 + f_i)
Cov(AG,R)   = sum q_i * (A*g_i*(p_i-A*g_i) - f_i)
V(P)        = sum q_i * p_i^2
```

product ruleのsin成分はGeometryと残余で逆符号となり、cross covarianceを含めて閉じる。XZ共分散では波向きの外積と`gradA`の外積を使う。これらは係数ensembleの診断であり、実Sceneの非線形NormalやGPU画素の分散測定ではない。

## Clock、Motion、Bounds

既存の生成Geometry Shaderへ`HistoryClockUniform("tidalGeometryDetailTime",0)`を宣言し、[`Pipeline.Parameters`](../assets/showcase/tidal-cove/Pipeline.cs)からFFT／Coast／Shadingと同じelapsedを`WithParameter`で渡す。Uniformはdispatchと再利用の依存に参加し、HistoryClockのroleは通常clock変更で派生Historyをwarmに保つ。新たなHistory slotを割り当てない。

Motionは既存`GeometryDeformationMotionAuthoring`の固定SurfaceUVと**前回成功した頂点stream**を使う。AGを含む実際の旧頂点を読み、前回Cameraへ投影する。失敗したframeを前時刻baselineにせず、CPUの解析rateでMotionを置き換えない。残余の細波は全て実頂点Motionを持つわけではなく、既存Normal／反射appearanceのHistory拒否と区別する。

GridのFineWave／Reflection Temporalは、PackとResolveの現在同Viewの画素UVから既存Signalの`WaterSurfaceShadingData.Sample`を読む。Normal／Footprintの再計算と2つのguide clockを追加せず、Signal clockだけで更新する。現画素のfieldを旧History UVや屈折donor UVで読まない。共有fieldのFrameTransient寿命はTemporal最終readまで延び、実native alias／容量への影響は計測する。Virtualの旧guide再計算・clock・IRは維持する。

`GeometryRippleHeightBound`は保持modeの絶対高さ和、`GeometryRippleSlopeBound`は岸fade前の絶対勾配和、`GeometryRippleHeightRateBound`は固定World-XZの絶対rate和を外向きに丸める。`0<=A<=1`なので高さ包絡は岸でも増えない。terrain勾配の上限Mを与える場合は、`GeometryEnvelopeSlopeBound(M)`が`SlopeBound + HeightBound*(1.5/.8m)*M`を保守的に返す。

共通`CoastalBounds`のY上下をGeometry高さ包絡で拡げ、描画宣言とSun Shadow receiverのfitで同じBoundsを使う。水平Boundsはこの垂直modifierで増やさない。生成Geometryの有限値・Bounds・Normal・UVの既存guard、候補失敗時の旧版保持を維持する。

## 制作APIと検査の発見

一般公開の入口は既存`OceanSurfaceRecipe`／`OceanSurfaceExpressions`／`OceanSurfaceAuthoring.AddWorldHeight`、型付きShader式、`HistoryClockUniform`である。Sampleの選択・帯域・岸fadeをゲーム側C#からcomposeし、新しいBackend分岐やDSLを追加しない。

| ゲーム側の内部helper | 用途 |
|---|---|
| `SampleGeometryRipple`／`ApplyGeometryEnvelope` | 同clockのGと岸product ruleをShaderへ接続 |
| `GeometryResolvesWave`／`GeometryWaveGain` | 軸mask、Gaussian振幅とCPU診断の係数 |
| `EvaluateGeometryRipple`／`EvaluateGeometryEnvelope` | G、AGのheight・勾配・Hessian |
| `EvaluateGeometryResidual` | 呼び出し側のground sampleを使った`P-AG`の同じ導関数 |
| 対応する`...HeightRate` | 固定World-XZ、固定filter、静的groundに対する正確な細波∂h/∂t |
| `GeometryRippleCount`と各`...Bound` | 保持modeと保守的包絡 |

CPU queryは共有細波の有限座標・時刻0〜86400秒・footprint契約を使う。EnvelopeのHessianは公開三角terrainの**局所affineな三角形内**でterrain Hessian=0としてproduct ruleを計算する。地形edgeとsmoothstep端点のsecond derivativeは全域で連続ではない。描画GPU stateのreadbackや、水粒子速度・権威ある浮力queryを提供するものではない。

通常moduleの`--inspect-source`は`fineWaveGeometryHeightApplied`、保持波数、sigma、Nyquist margin、height／slope／rate Boundsと選択metadataを返す。[`GeometryDetailChecks.cs`](../assets/showcase/tidal-cove/GeometryDetailChecks.cs)の公開型`Samples.TidalCove.TidalCoveGeometryDetailChecksModule(string identity)`は、独立係数oracle、空間／時間有限差分、岸product rule、signed残余、cross covarianceと元Pのlost power閉包を確認する専用CPU inspection入口である。Source候補manifestの`type`へこの型を指定し、[`check-geometry-detail.json`](../assets/showcase/tidal-cove/check-geometry-detail.json)は通常wrapperのModule.csを専用CPU moduleへ置き換え、既存16 C# Source上限内で発見できる。通常のゲームComposeはこの検査を呼ばない。

Game recipeのCPU検査と、公開API／実頂点sampler／旧頂点MotionのProbe検査、実SceneのGPU・Raster誤差診断は別の証拠として記録する。成功済みの過去全suiteを反復せず、今回の候補と差分に必要な確認へ絞る。

## 容量と残務

GridのCoastal Computeだけ既存3つの成分取得Nativeを公開`Component`／`Components`へ置き換え、共有細波と高さ・接線modifierの枠を確保する。Float3の数値ground勾配は`Compose`でFloat4へしてXZを取得する。旧Virtual経路は従来のNativeを使う。公開ComponentsのCompute／Float4／None契約と既存IR／Capability宣言を使用し、新たなschemaを増やさない。

このrecipeは追加Pass／常駐Buffer／Historyを所有しない。Native32、Resources8、node4096、既存Pass／4History・保存容量の上限を緩めない。最終Sceneの宣言・実確保・保存・共有表示・通常転送・正常回収は統合候補で確認する。

全時刻・全Jacobianのalias保証、Rasterと連続面の完全一致、主FFTの正確な時間微分、細波を含むcontact／foam source、一般流体・砕波、広域LOD、水面横断、安定60FPSと参照映像の完成品質は残務である。実測GPU性能と完成数値は専用receiptから読み、Source追加だけで達成へ読み替えない。
