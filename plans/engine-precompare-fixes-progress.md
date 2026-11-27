# 本格比較前の夜景 SSR

基点は `acac1be8`、公開 SDK は `20261126-235627-acac1be`。対象は[作業指示](engine-precompare-fixes-workorder.md)の項目1。

Windows Vulkan の HDR Forward で、SSR の法線・粗さ出力を使うときも、既存の半球光と環境背景を同じフレームに使える。標準の不透明材質は HDR 色・オブジェクト ID・法線と粗さを出力する。発光だけの GLSL 材質や作者が光の寄与を明示する材質はその出力を使い、背景は HDR 色にだけ描く。

既存の `ForwardSceneLighting` に `RenderHemisphereLight` を渡し、`RenderSceneFrame.WithLighting` と `WithEnvironment(null, background)` でフレームに設定する。色パイプラインでは `ForwardScreenSpaceReflection.Add` を使う。点光源・スポットなどの追加直接光、矩形光、環境 IBL、標準以外の暗黙照明を使う材質は、面データとの組合せで個別の診断を返す。

夜景の路面では SSR の 24 ステップで反射に縞が出た。反射強度をゼロにした対照と 64 ステップの撮影で切り分け、夜景専用の設定で `Steps: 64` を使う。4視点の撮影、回帰・統合・公開は[作業報告](../artifacts/precompare-fixes/report.md)に記録する。
