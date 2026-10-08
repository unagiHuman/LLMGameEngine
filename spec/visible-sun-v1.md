# 公開C#で制作する可視太陽円盤

2026-10-08、10.64。ユーザーの「空に太陽がない、HDRPの太陽のような表現」への対応。実GPU結果・適用範囲は[進捗](../plans/visible-sun-progress.md)で区別する。

## 制作と照明の契約

`AtmosphereSkyAuthoring.Build`の既存入口・`SolarDisc(graph,direction,model)`の宣言を維持し、設定付きoverloadを追加する。公開`AtmosphereSolarDiscSettings`から、表示用角直径、limb darkening、pixel edge filteringを選ぶ。SceneやBackendにSample専用の分岐を追加しない。

```csharp
var disk = new AtmosphereSolarDiscSettings
{
    ApparentAngularDiameterDegrees = 1.2f,
    LimbDarkening = .6f,
    PixelEdgeFiltering = true,
    FlareAngularDiameterDegrees = 10f,
    FlareFalloff = 4f,
    FlareMultiplier = .8f
};
var skyColor = AtmosphereSkyAuthoring.Build(
    composer, sameViewOutputs, backgroundColor, "coast", sky, disk).Output;
// このHDR出力を公開Cloud transportへ接続し、最後にBloom／Toneへ送る。
```

`ApparentAngularDiameterDegrees`は表示のための明示的な角直径。未指定なら`AtmosphereParameters.SolarAngularRadiusRadians`の2倍を使う。Sun方向と大気で減衰した`DirectSunIrradiance`は同じModelを使い、表示サイズだけではSceneのLight／Shadow／BRDFの形状を変更しない。HDRPのCelestial Bodyの表示角直径の考え方を参考にするが、互換APIやlux単位の一致を装わない。[Unity公式Light component reference](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/reference-light-component.html#celestial-body-directional-only)

円盤の線形HDR放射輝度は`E / (π sin²(radius))`、limb係数は`1-u+u*sqrt(1-r²)`。ここで`r=sin(theta)/sin(radius)`は投影円盤上の正規化した距離。投影円盤での平均`1-u/3`で正規化する。表示を大きくしても、filter前の円盤が持つbeam-normal irradianceを保つ。方向からchord距離を求め、`acos`や小さい角の`1-dot`の桁落ちを避ける。

pixel edge filteringは同ViewのUVとTexelSizeから隣接rayを評価する。画素の角幅を近似して円盤の境界を連続化し、角平面でのfilter面積を正規化してサブ画素サイズの円盤の明るさが膨らむことを抑える。解像しないlimbは平均輝度へ移す。解析的な画素積分・任意の解像度での厳密なエネルギー保存とは区別する。独自Shaderで`SolarDisc`を直接呼ぶ場合、filterを有効にするならpixel chord footprintを明示して渡す。

## 合成・所有と保存

任意の`FlareAngularDiameterDegrees`／`FlareFalloff`／`FlareMultiplier`は、太陽周辺の柔らかい光を制作するための芸術的な表示設定。方向からのchord距離`d`に対し`E * multiplier * saturate(1-d/flareRadius)^falloff`をHDR円盤へ加える。これは追加の表示エネルギーであり、物理的な大気散乱・一般lens flare・エネルギーを再配分するBloomではない。既定は無効で、Cube／Light／反射／Shadowのエネルギーは変えない。円盤とともに同View Depthと雲で遮蔽する。

表示角直径は公開constの約.0011459〜11.4592°、limb係数は0〜1の有限値に制限する。直接helperのrayは有限の単位方向（長さの二乗の誤差1e-5以内）、footprintは有限の0〜4。filter有効でfootprintがない場合は`ATMOSPHERE_SOLAR_FOOTPRINT_REQUIRED`。動的なray／footprint違反は非有限出力として既存GPU候補検査で拒否する。Compute／Fragmentで利用でき、Vertexの能力を追加しない。

Flareの角直径は0〜90°、falloffは.1〜16、multiplierは0〜8の有限値。直径かmultiplierが0なら無効で、追加のNative宣言も生成しない。新Buildはfilter時Native3個、flareを含めて4個。既存32上限を維持する。

- 同ViewのDepthが1未満のgeometryでは入力Colorを保持する。円盤を画面上の固定位置へ重ねない。
- 可視Skyの後でCloudのRGB S/Tを適用し、円盤も雲の透過率で減衰する。geometryの遮蔽とCloud輸送を混同しない。
- 太陽円盤を環境Cubeへ追加しない。直接SunとIBLの二重計上を避け、従来の同Source Sky／Sun／IBLを維持する。
- HDR値をTone前に保持する。追加のPass／Resource／Historyは使わず、既存Sky Color PassのShader宣言に収める。
- 設定は制作時にShaderの定数へ解決する。通常のShader／Plan／owned Pipeline保存で保持し、新しいschemaや保存上限を要求しない。変更は完全候補として再authoringする。
- 既存overloadは従来の一様なhard-edge円盤を保持する。未対応Targetを暗黙に置換しない。

## 発見と診断

`eng/engine.ps1 shader catalog --id volume.fog`から入口を探索できる。Tidal Coveの`--inspect-source`にはSun高度、物理角直径、表示角直径、初期CameraでのSun UVと画面内判定を追加する。カメラの構図による画面外と、遮蔽による非表示を区別して制作できる。

未対応: 複数天体／月相／surface texture、一般lens flare、PCSSのSun角直径連動、lux／photometric exposureの全面対応、動画全般のちらつき品質保証。
