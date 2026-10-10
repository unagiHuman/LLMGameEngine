# 沿岸の方向付き波頭と公開FoamRadiance

2026-10-10、10.86。10.85の続きとして、低いShore Cameraで確認する沿岸波頭と、同SceneのSun／Sky／Shadowを受ける泡を制作した。限定CoreCLR製品のfocused82（CPU60含む）、実旧製品とのnull互換、不正候補の旧版保持、1080p描画と共有720Present・回収を確認した。原本と範囲は[進捗](../plans/ocean-crest-lighting-progress.md)へ記録する。

## 制作の入口

`WaterSurfaceAppearance.FoamRadiance`はゲーム側の標準C#から泡の放射輝度を組み立てる接続点。callbackには同じbuilder、現在のWorldPosition、解決済みのWorldNormal、最終のSignal.w coverageを渡す。返す値は同builderのFloat3／LinearColor、各RGBは有限で0〜65536。coverageを掛ける前の値を返し、既存の光学合成がcoverageを一度だけ適用する。

```csharp
var appearance = new WaterSurfaceAppearance
{
    FoamRadiance = (shader, world, normal, coverage) =>
        shader.Graph.Constant(new Vector3(.8f), ShaderSemantic.LinearColor)
};
```

callback内からUniform、公開Shadow、Cubeや資源を明示して接続できる。暗黙のLightや環境資源は追加しない。`null`は従来の`WaterSurfaceOptions.FoamColour`と同じGraph／生成Source／parameter handlesを保つ。callbackを設定した場合も既存のWithOptions署名・FoamColour handleは残るが、作者のradianceが優先する。Signal／蓄積量／年齢／輸送／吸収／Fresnel／水膜のcoverageを変更しない。

非表示画素、coverage=0、構造診断にも同じ値検査を残す。負値、非有限、上限超過はclampせず失敗として扱う。別ownerやsemantic違いは既存の型付きShader検査で拒否する。新しいPass／Buffer／History／schemaは不要。opt-inだけ使われない旧`waterOpticalColour`を省き、radiance guardのNative1と相殺する。nullの宣言順は維持する。

## 同じatlasの共有

`WorldTerrainHeightBinding.SampledTexture`は、そのbindingが所有し検査済みの同じ`ShaderSampled2D`を返す。新しい資源宣言や別filterを追加しない。同じData atlasの海底lookupとterrain読みをゲーム側で共有し、Sun Shadowの資源枠を確保する。別ownerでの使用には既存owner検査が適用される。

## Tidal Coveの泡照明

`run.ps1 -FoamLighting Auto|Legacy|SunSky`／`TIDAL_FOAM_LIGHTING`で選択する。AutoはReference SurfaceでSunSky、それ以外でLegacy。明示SunSkyはUnderwaterを拒否する。Legacyは固定RGBの旧見た目へ戻す。

SunSkyは泡のalbedo `(.82,.87,.88)`へ、同Sceneの直接太陽照度×`max(dot(n,sun),0)`×geometry Shadow／πと、同じSkyからBakeしたdiffuse irradiance／πを加える。Skyは六軸のCPU sampleを正の二乗normal重みで補間し、Cube samplerを増やさない。単位normalでは重みの和は1。これは有限の環境近似で、全方向のconvolution、泡の体積輸送、self-shadow、波頭透過光ではない。

光学Shaderの上限を引き上げず、重複するterrain／海底atlas samplerを共有する。24作者Pass／4History、Native32／nodes4096／resources8、既存Graph／保存容量の上限を維持する。

## 方向付き波頭

Reference＋Spectralで、現在のFFT parameter点からshore方向へ.75mずらした同clockの高さqを追加で読む。hを主高さ、a=.18、k=.25として

`s = h * (1 + .28*h/sqrt(h*h+a*a) + k*(h-q)/sqrt(h*h+q*q+a*a))`

を既存のgain2.5と滑らかなcrest／trough上限へ渡す。倍率の下限は`1-.28-.25*sqrt(2)>0`で、高さの符号と既存包絡を保つ。h／qの偏微分をworld勾配と固定world時間微分へ接続し、岸weightの積微分も維持する。

qは現在のhorizontal mappingへ載せる。現在のXZ、水平接線とparameter時間微分を保ち、lag側のY成分だけを使って逆Jacobianを通す。current-world eventは両方へ同じ式で加える。source／terrain／正Jacobian／inverse residual／clockの検査を維持する。

Native／Binding／Pass／Historyの追加はないが、FFT sampleとtyped nodesの費用が増える。Proxyは10.85のReference profile、Legacyは従来recipeを保つ。これは方向を持つ高さの非対称化で、水平の前傾変位、一方向の波伝播、shoaling、overturning、保存された砕波energyのsolverではない。

## Cameraと診断

既存の`-View Shore`はEye高さ1.12mの低い比較視点、`-View Runup`は高さ6mの広い視点として維持する。ClearwaterのCamera設定はSunなども変えるため、同Sceneの波頭比較には使わない。

Source Inspectは`foamSunSkyLighting`、`coastCrestLagMetres`、`coastCrestDirectionalSkew`と`foamLighting`／`coastalProduction`を返す。CPU Inspect、Cook、実GPU、画像品質、性能をそれぞれ記録し、数値検査だけで参照動画と同等品質に達したと扱わない。
