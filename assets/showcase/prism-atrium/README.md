# PRISM ATRIUM

Scene、Geometry、Material、Shader、Pass、Resourceをゲーム側の公開C# APIで組み立てるサンプル。`live-source.json` は従来の固定Camera、`live-first-person.json` は同じ最適化済み描画レシピを目の高さから動かす。

```powershell
./assets/showcase/prism-atrium/run.ps1 -FirstPerson -Frames 600
```

Spaceで停止／再開、Cで現在の1080p出力をCapture、Escで終了する。今回は決まった軌跡の一人称視点であり、WASD入力や当たり判定を持つゲーム用Controllerではない。`--fixed-time 0` を指定すると、Cameraと動く展示物が毎Frame同じ状態になる。

Cameraの初期Eyeは `(0,1.72,12)`。時刻 `t` から次の値を直接計算し、公開 `RenderSceneBuilder.SetCamera` でEye、ViewDirection、ViewProjectionを一緒に更新する。差分を積算せず、同じ時刻なら同じ姿勢を再現する。

|値|式／範囲|
|---|---|
|x|`1.6*sin(.31*t)`：−1.6〜1.6|
|y|`1.72+.045*sin(1.8*t)`：1.675〜1.765|
|z|`12−3*sin(.19*t)`：9〜15|
|yaw|`.24*sin(.37*t)`：−.24〜.24 radians|
|pitch|`.10+.085*sin(.43*t)`：.015〜.185 radians|
|raster FOV／clip|.82 radians、16:9、.1〜1200|

`RenderSceneFrame.Camera` から実Eye、方向、ViewProjectionをコピーなしで確認できる。再構築用の逆行列は実Frame.Cameraから実行基盤が求める。InstanceのMotionIdentityは継続し、Temporal／Motion対応のPassは既存の前Frame Cameraとの契約を使う。サンプルのAO／SSR Temporal設定は固定Cameraレシピと同じ `false` で、今回のサンプル追加だけで新しいTemporal品質を認証しない。

大気と雲の地球局所座標anchorは初回Eyeで固定する。これを移動Eyeへ置換すると地表の高度まで動くため、Camera位置とは別に維持する。Sky View LUTと大気／雲のray、SSR／AOのguideと再構築は公開View入力から実Cameraを読む。Eye変更はSky View LUTの再評価依存となり、固定Eyeの再利用による性能結果と分けて測る。

Shadowは初期Eye／方向の明示selection Cameraを固定し、FOV1.50 radiansで広い範囲を初回にFitする。毎Frameの `BuildFrame(..., directionalShadowSelectionCamera: ...)` に同じselection Cameraを渡し、raster Cameraとは区別する。3 Cascadeのlayout、size、split、samplingは既存のまま。このサンプルは上記の限定歩行範囲であり、任意のCamera移動や無制限探索のShadow coverageを保証しない。一般制作で範囲を広げる場合は、公開 `RenderDirectionalShadow.Refit`／`SetDirectionalShadowValues` でselectionと投影値を一緒に更新する。

性能測定は通常画像転送と明示Captureを分ける。移動Cameraの平均FPS、p95、GPU待機は固定Cameraの結果を流用せず同じProductで測る。

性能のA/B比較はLive hostの `--animation-step 0.0166666667` で同じframe番号に同じ時刻を与えられる（0超〜.1秒）。通常は壁時計から進める。`--fixed-time` はScene全体の停止、animation-stepはCameraと展示物を動かした再現比較用で、Simulation clockを変更しない。

## 雲照明・地表影・Cloud Temporalの公開制作例

`live-weather.json`／`WeatherModule.cs`は、一人称Cameraに次の公開recipeを追加するopt-in構成。

```powershell
./assets/showcase/prism-atrium/run.ps1 -Weather -Frames 600
```

同じ`VolumetricCloudParameters`を、Retained XYZ lighting LUT、低解像度Cloud S/T、地表の`CloudGroundShadowAuthoring`へ渡す。選択Sunの`DirectionToLight`を全bitsそのまま転写し、既存3 Cascadeを明示geometry Shadowとして接続する。雲Beer–Lambert透過率を掛けるのは選択Sunの直接diffuse／GGX成分だけ。rim／Point／Spot、emissionと環境IBLは従来の項を保つ。低い太陽でもgalleryに影が届くよう、雲Box中心をgalleryからSun方向へ高度60まで投影して配置する。半径160×20×85は従来と同じで、旧moduleのBox配置と描画既定値は変えない。

Cloud Temporalはdownsample level2のS/depth・RGB T・world anchorの3 Historyを使い、`Diagnostics=false`。AO／SSRのTemporalは引き続き`false`。WeatherではHi-Zを明示2 levelにして、LUTとTemporalの追加後も16 Storage Buffer上限内へ収める。旧moduleは3 levelを維持する。公開Extended profile、32 Native関数、24 Pass、4 History、256MiBの上限は変更しない。

これは静的な雲密度を世界空間のsegment midpointで再投影する近似。風／密度変形／Sunや照明の変化は完全candidateまたは明示History resetとして扱う。影の品質、移動時History受理率や60FPSは実測するまで認証しない。`-Weather`は他のmodule選択フラグと同時指定できない。
