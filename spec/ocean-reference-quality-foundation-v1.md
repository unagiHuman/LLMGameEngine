# 海の参照品質・最初の制作基盤 v1

2026-10-08。[品質ロードマップ](../plans/ocean-reference-quality-roadmap.md)のQ0／Q1へ追加する公開APIとTidal Coveの制作契約。実際の確認結果・残務は[進捗](../plans/ocean-reference-quality-foundation-progress.md)で判断する。参考動画の品質達成やQ2以降の完成を意味しない。

## 波高の意図と安全包絡

`OceanFftDefinition.MeasureSpectrum()`は、所有した量子化・f32 decode済み係数からCPUで次を取得する。GPU／Cook／画像readbackを行わない。通常frameごとに呼ぶ必要はない。

- `EnsembleHeightRms`：独立した一様なmodal phaseを仮定した未減衰高さのRMS、world単位。
- `EnsembleSlopeRms`／`EnsembleCentralDifferenceSlopeRms`：連続微分とFFT格子の中央差分による高さ勾配のRMS。非線形choppy surfaceの最終Normalではない。
- `HeightBound`／`HorizontalDisplacementBound`／`HorizontalDisplacementLipschitzBound`：現在のrecipeの全時刻安全包絡。
- `FourSigmaHeightEstimate`：スペクトルの4σ目安。特定frameのcrest–troughや実測の上位1/3波高とは異なる。

統計はbathymetry減衰、event、band合成、描画格子の補間前の値。Time／TimeScale／Origin／drawing-grid／Choppinessによってこの高さensembleを変更しない。空の係数はRMS0を返す。

```csharp
var recipe = OceanFftAuthoring.BuildForHeightRms(settings, targetHeightRms: .18f);
OceanFftSpectrumStatistics statistics = recipe.MeasureSpectrum();
// Preserve recipe.Bounds when binding the generated stream.
var fields = recipe.ComposeFields(composer, "ocean", includeChoppyMetrics: false);
```

`BuildForHeightRms`はopt-in。`settings.MaximumAmplitude`を解決済みの包絡値へ置換し、他の設定とinitialTimeを維持する。旧`Build`の挙動・seed/hash・保存schemaを変更しない。返した`recipe.Settings`を旧`Build`へ渡すとTexture／Shader／Uniform／boundsを再現できる。

既存の最大包絡100world単位を維持する。非有限／負targetは`OCEAN_FFT_TARGET_RMS`、正targetで非ゼロ係数がない場合は`OCEAN_FFT_RMS_ZERO_SPECTRUM`、包絡上限不足は`OCEAN_FFT_RMS_CAPACITY`、float精度で達成できない場合は`OCEAN_FFT_RMS_PRECISION`。target0は明示flat。最大2回の補正でrelative誤差2e-5以内を要求し、失敗を暗黙に別の波高へ置換しない。

RMSから振幅を増やしてもworld逆写像の収束は保証されない。Tidal Coveは既存のcontracting bound、正Jacobian・world位置残差guardを維持する。目標RMS.18mの全時刻高さ包絡は約4.55mであり、RMS.18をGeometry boundsへ流用しない。

## Fragmentの明示texture footprint

`ShaderTextureFootprint.MipLevel(graph, uv, dimensions)`は同ownerの数値Float2／Semantic.Noneを受け取り、FragmentのUV微分からisotropicなmipを返す。

```csharp
var uv = /* authored projection UV: Float2/None */;
var lod = ShaderTextureFootprint.MipLevel(g, uv, g.Constant(new Vector2(128, 128)));
// Clamp to this texture's last actual mip before explicit sampling.
var sampled = g.Sample(texture, uv, g.Min(g.Max(lod, g.Constant(0f)), g.Constant(7f)));
```

Tidal Coveの実装例は[AppearanceAssets.cs](../assets/showcase/tidal-cove/AppearanceAssets.cs)。自動samplerやTexture bindingを作らず、実際のmip列とLOD選択を作者が宣言する。これはanisotropic filteringやCompute footprintではない。

LODは`max(length(ddx(uv)*dimensions), length(ddy(uv)*dimensions))`から計算し、拡大時は0。定数の不正寸法は`TEXTURE_FOOTPRINT_DIMENSIONS`、owner／意味違いは`SHADER_GRAPH_OWNER`／`TEXTURE_FOOTPRINT_MEANING`。runtimeの非有限UV／導関数、非正寸法、積・dotのoverflowはNaNを出し、既存Material Surface guardが拒否する。

Native `ddx`／`ddy`はFragmentのみ。混在Stage宣言やCompute／Vertex Programからの利用は`SHADER_DERIVATIVE_STAGE`で具体的に拒否する。保存／再loadしたNative宣言も同検査を受ける。導関数をcondition分岐内に隠す構成を避け、Fragmentで評価した結果からLODを選ぶ。

## Tidal Coveの制作

- 目標高さRMS.18mのFFT64を使用。描画格子は97×97、逆写像のcontracting上限を維持する。深度のvisual taperをfullWaveDepth.8mへ変更し、Geometryとfoamの逆写像・接触が同じ値を使う。浅水波速・shoaling・遡上solverの実装ではない。
- 微細法線の振幅を主波に対して減らす。pixel footprintで消える有限帯域の傾斜分散をSun反射のroughnessへ補う。これは作者が選ぶ有限帯域BRDF近似で、GGXの厳密な第二momentを積分したものではない。細波の前時刻guideは別工程。
- 砂／岩／木を3つの128px mip付きTexture slotで制作。worldのdominant面投影と対応する明示tangent frameを使い、湿りで砂Normalを弱める。投影面が切り替わる境界の一般品質は評価対象に残る。
- 岩は3種類の丸み・層付きGeometryを共有。水／金属／発光はplain Material Programを使い、不要な詳細Texture fetchを追加しない。詳細材質と湿り付き砂も公開Material Programの宣言から作る。
- 同じcloud density factoryを照明LUT／visible／reflectionへ共有。worldに固定した9つのcumulus房／塔と3scale noiseを使う。Sky／Sun／雲medium、LUT、16／8stepを揃え、雲だけに異なるSolar energyを与えない。
- Beach／Shore／Offshoreの代表Cameraと固定Timeを選べる。必要時Capture・動くCamera・通常のGPU共有表示を同じrecipeへ接続する。

Sourceだけの診断には任意の`IRenderLiveSourceInspection`を実装し、有限なscalar map／単位等のmetadataを返す。Live hostの`--inspect-source`は標準Compilerで候補を生成し、Compose／Cook／Device／Frameを呼ばずに診断JSONを保存して候補をDisposeする。これはGPU候補受理の証明ではなく、Sourceの宣言・統計を観測する入口である。View／keyは128文字、scalar512件、metadata128件／本文4096文字を上限とし、非有限値・契約違いは具体的に拒否する。既存出力を上書きしない。

CLIの入口はSampleの`run.ps1 -View Beach|Shore|Offshore`、CPUの波診断は`inspect-waves.ps1 -ProductDirectory <current-product>`。Catalogは`pipeline.numeric-buffer`と`material.normal-mapping`からAPIを発見できる。実装済み範囲の最小例・失敗理由・実GPUの結果を一緒に辿れる構成を維持する。
