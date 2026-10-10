# 海の中間波長・細波の帯域制作 v1

2026-10-09。B1の共有波面に続き、既存FFTと仮想細波の間を整理する。これはゲーム側C# recipeの実装契約で、新しいBackend、連続海洋スペクトルやGeometry能力ではない。[六工程の仕様](ocean-brushup-design-v1.md)／[進捗と実画面](../plans/ocean-wave-bands-progress.md)。

## 制作入口

[`FineWaveRecipe.cs`](../assets/showcase/tidal-cove/FineWaveRecipe.cs)を同じゲーム側Shader／Pass／Resource構成から使う。`run.ps1 -FineWaveQuality Bands`が新しい既定。`Coherent`は10.79の係数、`Legacy`はさらに前の係数とfilterを明示選択できる。未対応の文字列は拒否する。

主FFTは64×56m／64²、波長2〜24m、seed23と既存RMSを維持する。FFT latticeの各軸間隔は1m／.875mで、Nyquist近傍のNormalは中央差分の影響も受ける。可視格子97²を細かくしただけでは、FFTの未解像帯域は増えない。

| Bandsの波長m | 1.85 | 1.17 | .74 | .47 | .30 | .19 | .12 | .065 |
|---|---|---|---|---|---|---|---|---|
| 全勾配powerの比率 | .04 | .06 | .20 | .24 | .20 | .14 | .08 | .04 |
| 風方向からの角度rad | .42 | -.65 | 1.37 | -1.12 | 2.31 | -2.46 | .89 | -.37 |

各方向はFFTと同じ風(.8,.3)の角度に上表を加える。旧Coherentの全勾配分散を基準とし、比率の和で正規化して振幅を解決する。中間.85〜2mへ10%、細波<.85mへ90%を渡す。FFT≥2mと解析波<2mは重複しない。8つの代表modeによる有限appearanceで、連続PSDやJONSWAPの実装とは区別する。

## 同じ波と用途別filter

波数ベクトル、gravity/capillary分散による角周波数、固定phase、宣言した1/60秒の対称box露光を一度解決する。Height、勾配、Hessian、Normal、集光と反射lobeが同じ係数とclockを使う。通常clock更新はUniformで行い、Cameraの移動でseedやphaseを作り直さない。

高さ振幅は勾配振幅／波数長。露光はsincで振幅へ折り込み、空間filterは固定local footprintでGaussian振幅を掛ける。微分するときはCamera filter幅を一定として扱う。pixelは既存6mm最小／1.35scaleのfootprintを使う。

Sharp／Near集光はsource cell幅/√12のGaussianと各軸Nyquistを使う。Bandsではworld波数に1.25の余裕を掛けて判定し、変形したparameter格子で限界に近い細波を入れない。Coherent／Legacyの旧maskは保つ。world-XZ位相とparameter格子の対応は近似であり、任意の水平Jacobian、全時刻、全Sceneのalias保証ではない。現Sceneの実頂点からのJacobianとmapping残差は進捗に記録する。

Geometryは現在の主波＋沿岸変形のまま。仮想細波はその上へ一度だけ加え、同じ細波をGeometry Normalに重ねて加算しない。現67×58cm格子へ全細波heightを入れる操作は行わない。次の近景height工程ではGeometry成分と残余Shading成分を分け、full powerから画素で保持するpowerを引いてBRDFへ渡す必要がある。

## 診断と時間の意味

`MeasureRippleBand`は最小波長inclusive／最大exclusiveで、独立phaseのensemble height RMS、height-rate RMS、全勾配分散、保持分散とXZ共分散を返す。任意のsource cell指定はaxis Nyquist maskを追加する。除去分散はfull−resolvedで、露光・空間filterの振幅を二乗してpowerを求める。画素の除去分は既存reflection roughness近似へ渡す。集光で失ったpowerを追加の光量へ読み替えない。

`EvaluateRippleHeightRate`は固定world XZ／固定filterでの正確な仮想細波の∂h/∂tをCPU診断として評価する。水粒子速度、泡輸送、権威ある物理queryではない。FFT＋runupの現在のrate proxyは別に残る。

`--inspect-source`から帯域の本数、wave長、power比率、RMS、共分散、Coarse／Nearとpixelの保持・除去分散、最大height／slope／rateを取得できる。[専用CPU入口](../assets/showcase/tidal-cove/WaveBandChecks.cs)は係数oracle、空間／時間有限差分、分散閉包と包絡を検査する。通常ゲームのComposeはこの検査を呼ばない。

## 所有・容量と未完了範囲

係数と構成の変更は通常の完全候補Compile／検査／交換へ接続する。Shader、Pass、Resource、4History、Motionと成功後採用、候補失敗時の旧版保持は既存経路を使う。追加Buffer／Pass／History、IR・Plan schema変更、上限緩和は不要。

近景heightと残余Normal、主FFTの正確な時間微分、一般contact／coverage／flow result、全consumerのparametric filter誤差はB1残務。泡の物質座標・年齢はB2、波頭の照明はB3、輪郭と遠方格子はB4へ続く。保存8MiB、GPU14ms／安定60FPS、参照映像の完成品質は別の未達条件である。
