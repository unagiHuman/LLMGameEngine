# SSGI 発光球の重点サンプリング

2026-10-23。公開C# `ScreenGiProxyScene.CreateImportanceSampledFallback()` を既存 `OffscreenFallback` に渡す。旧 `CreateFallback()` と全既存presetは維持する。

```csharp
var proxy = new ScreenGiProxyScene(
    [new(new(-14,5,10), 2.25f, new(24,3,.5f))],
    [new(new(-11.5f,0,4.5f), new(-10.5f,6,9.5f))]);
var options = new ScreenGlobalIlluminationOptions {
    Rays=8, Temporal=true, Motion=true,
    OffscreenFallback=proxy.CreateImportanceSampledFallback()
};
```

受信点から見た球のsolid angleを一様にサンプルし、`2*(1-cosThetaMax)*max(dot(normal,direction),0)` でirradiance/piへ補正する。接線方向を反転した2rayと半径方向を補数にした2rayを組み合わせる。遮蔽／半球境界／画面境界を横切らない球は、全ray組の方向成分が相殺され、非遮蔽球の解析値 `radiance*(r/d)^2*dot(normal,axis)` に一致する。独立の2次元整数hashでphaseを変える。小さい球のcone幅は `sin²/(1+sqrt(1-sin²))` で桁落ちを抑える。

Raysは発光体ごと4〜32本・4の倍数。最大4発光体なので最大128本。対応しない数は `SCREEN_GI_IMPORTANCE_RAYS`。球内部／近すぎる受信点、最大距離、幾何法線の背面、AABB遮蔽、他の発光球による前面遮蔽、current camera内のhit除外を維持する。同距離は宣言順の最初をownerとし二重加算しない。診断Wは発光体数とray数で正規化した0..1のcoverageで、PDFやRGBの重みではない。

`includeCosineReference:true` は比較用uniform `ssgiOffscreenSampling`（0=旧cosine、1=重点）を追加し、共通の交差／遮蔽kernel内で方向と重みを切り替える。既定falseは重点経路だけを生成する。比較variantは両方向の式を含むため、計測値は比較可能な同一variantの0／1であり、旧SDKの別Shaderとの直接速度比較ではない。uniformは0/1以外を拒否する。既存のTint／Occlusion／Strengthの範囲を維持する。方式・光源・proxy・色／光量の変更はappearance revisionの変更／History resetが必要。通常のcamera移動には既存のrigid Motion、depth／normal／exact IDと局所reactive、clampを引き続き使う。追加buffer／pass／Historyはない。

hashの定数は符号付き32bitの正の範囲へ限定する。uint3成分との乗算／xorは32bitで行う。上限を超える符号なしsuffixのない定数はCook時にi64へ推論され、ChromeのWGSLで拒否されるため使用しない。実Cook済みShaderの旧i64拒否／修正後エラー0を実Chromeで別確認する。

独立CPU境界は `SampleEmitter`。doubleでcone幅と角度を計算し、float方向と `TraceRay` でworld遮蔽を確認する。返値のWeightはcos/(pi*PDF)であり、発光体ごとのray数による平均、幾何法線の半球gateとcameraの画面内hit除外は呼出側が所有する。ゲームのSimulationにGPU値を戻さない。

球solid angleとPDFの根拠：[Physically Based Rendering, 4th ed., Spheres / Sampling](https://pbr-book.org/4ed/Shapes/Spheres#Sampling)。対向・補数サンプルは本実装の分散低減策。全面積の数値積分と非遮蔽解析値で光量を別検証する。

初版と同じ作者指定球／静的AABBの範囲。部分遮蔽や画面境界の低rayノイズ、保守AABBの過遮蔽、一般Mesh／Probe、変形／per-ray reactive、複数bounce、全面的なpath tracing比較と全frame60FPSは別の残項目。
