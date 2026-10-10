# 海Sceneの雲照明C1再構成とbody帯域契約 v1

2026-10-10。工程10.96。[10.95の積雲制作](ocean-cloud-edge-quality-v1.md)で残ったLUTの面状陰影と固定stepの帯に対する初回候補。根拠は[凍結stage-v2](../artifacts/ocean-cloud-reconstruction/stage-v2/freeze.json)の`AtmosphereAppearance.cs`／`Scene.cs`／`SkyCloudRecipe.cs`／`Pipeline.cs`／`Module.cs`／`run.ps1`である。最終stage-v2の通常CoastSunは1080p共有720frame／Camera719変更・通常転送0・回収を確認した。[制作結果](../plans/ocean-cloud-reconstruction-progress.md)に限定数式／実Cook照合と性能を記録する。raw異常tap注入・単独Linear対・fallback／他SunのGPU品質は未確認であり、10.95やstage-v1の8frame証拠をその確認へ転用しない。

## C1 convexの8tap reader

ゲーム側`AtmosphereAppearance.LightingTransmittance`を公開Shader／Buffer APIから構成する。`smooth=false`では既存`VolumetricCloudLightingLutShader.Transmittance`へそのまま渡す。`smooth=true`では既存5 Nativeを同数の`tidalCloudC1Grid/Fraction/TapTexel/ReadTap/ReadResult`へ置き換え、同じ8 knotを整数`LoadBufferTexel`で読む。両readerをGPU条件分岐で同時に宣言する方式ではない。

```text
grid = clamp((worldPosition-minimum)/(maximum-minimum),0,1)*(counts-1)
t = frac(grid axis)
w = t²*(3-2t)
value = eight-knot interpolation using wx, wy, wz
```

各軸の`w`は`[0,1]`、8点の積重みは非負で総和1。knot値と定数fieldを保つconvex再構成で、理想実数上では各knot面の法線方向微分を0へ揃えるためC1になる。GPUのfloat丸めを含む連続性や画質は別途確認する。

三次smoothstepの重みを使うが、4点／軸を使う高次補間や物理精度向上ではない。線形fieldの再現性は失い、例えば`0→1`の区間で`t=.25`の値はLinearの`.25`から`.15625`へ変わる。中心付近の勾配は強まり、knot近傍は平らになる。面状陰影の印象が必ず改善するとはせず、LUT解像度や生成時のSun積分誤差は変わらない。

## 数値Bufferと無効tapの契約

既存のRGBA32F／Float4／NoneのstorageBufferとsettingsを使う。格子の両端はBox境界を含み、atlasの整数座標は`(x+z*XSamples,y)`。現在の`16×16×32`はatlas`512×16`／論理128KiBであり、生成はretained／WhenInputsChange／Sun16 stepsを維持する。BindのNearest／Clamp設定による補間を利用しない。

座標を有界化して安全に8点を読むが、最終resultには元のworld位置とBoxを渡す。各tapの全成分がfinite、alphaが正確に1、RGBが`[0,1]`であることを個別検査する。Boxはfinite、各maximumがminimumより大きく、両端の絶対値が1,000,000m以内。元のworld位置がclosed Box外ならNaN診断へ渡し、clampされた正常な照明へ置き換えない。

```text
tapSum = sum(all 8 individually validated tap RGB)
checkedTapSum = Divide(tapSum, one)
result = ReadResult(interpolatedValue, originalPosition, bounds, checkedTapSum)
return Divide(result, one)
```

補間重み0のtapも無条件で読取・検査・加算する。`checkedTapSum`と最終`Divide`は既存のsampled-shader異常通知を維持するための依存であり、重み0の`When`による省略や`0*NaN`だけの伝播へ置き換えない。有限の補間resultを最後にsaturateする前に、原本8記録と元の座標を検査する。

## 同じ密度とconsumerへの接続

`SkyCloudRecipe.BuildCloudTransport`へViewの輸送producerを共通化し、通常のfused表示とfallback表示で同じ再構成選択を使う。Reflectionは引き続き`Pipeline.CloudExpressions`から同じreaderを選ぶ。共通LUT、同じimmutable density factory、同じglobal tight medium／Sun／HG `.68`／Sky mean fill `.4`を維持する。再構成変更はreaderのShader、密度変更はLUT producerと全consumerを含む完全候補として反映する。

`run.ps1 -CloudReconstruction Auto|Linear|Smooth`、または`TIDAL_CLOUD_RECONSTRUCTION`で選ぶ。未設定／空／AutoはCumulusでSmooth、LegacyでLinear。明示Linearは既存public trilinear reader、Smoothはsample C1 reader。不正な名前は具体的に拒否する。Legacy＋Auto／Linearは従来densityとreader／hash分岐を保つ。

Underwater／Water診断、Legacy coast＋Air Off／Directなどのfallback Viewでは、Smoothの場合に共通`BuildCloudTransport`と公開`VolumeTransportAuthoring.Composite`を使う。既存のSky／入力Color／同じDepthへ、半解像度transportをDepth対応upsampleで合成する。Linearの場合は従来の`VolumetricCloudLowResolutionAuthoring.Build`経路をそのまま使う。stage-v1にあったSmooth metadataとfallback ViewのLinear readerの不一致を、stage-v2でこの接続により解消する。

通常CoastSunのfused表示は同じ輸送producerの抽出であり、追加の合成Passを挟まない。fallbackのSmoothは従来の合成Pass位置を公開Compositeで置き換える。専用のCamera・Depth・LUT世代を増やす処理ではなく、Shader／Passの実一致と上限は最終Cook／実runで確認する。

## Cumulus bodyの帯域支持

固定world shape、9 lobe、直交noise基底、`.024/.13/.26 per metre`の三帯域を保つ。`edge=1-S(.15,.9,shape)`とし、Cumulus bodyの中・細部係数だけを次へ変更する。

```text
mediumCoefficient = .85 + .30*edge
highCoefficient = .22 + .48*edge
body = S(0,.65,
    .70*min(shape,1.4) + .45*(low-.5)
    + mediumCoefficient*(medium-.5) + highCoefficient*(high-.5)
    - .18 - edge*(.05+.22*(1-high)))
```

濃いbodyの支持では中帯域`.85`／細部`.22`へ影響を弱め、縁では従来の`1.15`／`.70`を維持する。noiseが平均より上か下かでdensityへの変化は異なるため、density全体の一律減少とはしない。従来のheight／XZ profileとfinite point guard、densityの`[0,1]`契約を保つ。Linear比較にも同じ新Cumulus densityが適用され、再構成だけの比較と10.95全構成との比較を区別する。

## 予算と必要な確認

Balanced16／8、VisibleHigh32／8、High32／16を維持する。新Engine API／Backend／保存schema／LUT texel／texture read／Pass／Historyを追加せず、24作者Pass／4History、Native32／nodes4096／resources8の上限を保つ。凍結manifestでは19 Engine／Live製品を再利用し、Engine Buildを行わない。静的8tap宣言と実GPUの動的fetch費用は区別する。

確認は新readerと今回の変更へ絞る。小型raw tensorの独立CPU oracleでconstant／0・1 tap／任意fraction／knot面／Box両端を照合し、alpha `.5`のcorner111をcorner000で読むzero-weight失敗と箱外queryを実候補で拒否して旧版保持を確認する。Legacy分岐とCookの5 Native／資源数、同条件Linear／Smoothの固定・移動画像とGPU Profileを照合する。Tone／Present後PNGはraw透過率の数値oracleへ使わない。

機能検査を画質受理へ読み替えない。固定16／8の積分帯、LUT生成精度、輪郭の時間品質、multiple scattering、Cloud Temporal／jitter、参考品質と安定60FPSは今回の候補だけでは完成しない。
