# C3 骨組みの太陽影

`GameRules.Describe` の `SceneDraw.DirectionalLight` に `ForwardLightShadow.DirectionalCascades` を渡すと、主カメラの正の ViewDepth で 1〜4 区間を指定できる。平面反射も主カメラと同じマップを読む。前の固定正射影は従来の書き方で選べる。

`PostModule` の `ColorSampleBinding.ForwardDirectionalShadow` は名前付き太陽の深度を参照できる。1 枚と複数枚の両方に `ShadowCascades2D` と `ShadowVisibility` を使う。追加ビューへ出す繰り返し配置は変換だけの `AddInstances` を使える。

1080p の計測、C2 と渓流の画像、互換性、SDK の結果は [作業報告](../artifacts/technique-combo/c3/report.md) を参照。
