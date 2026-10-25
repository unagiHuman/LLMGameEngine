# 透明材質のScene Light table v1

2026-10-22。既存の `BuildBoundStraightAlphaSurface` に、明示的な `RenderLighting` を接続する。共通C# IRからVulkan／WebGPUへCookし、通常のbrowser-surface SDKで配布する。[実行記録](../plans/instant-game-alpha-lights-progress.md)。

## 作者の入力

`ShaderGraphBuilder.DirectLighting(surface, worldPosition, worldViewDirection, shadow)` を作者指定 `LightingRadiance` に使う。最後のshadowは省略できる。Fragmentの `sceneLights` resourceを、同じProgram IDの `MaterialProgramBinding(..., lighting: lights)` で満たす。Directional／Point／Spot、最大16灯、線形色・強度・距離減衰・Spot coneは既存 `RenderLighting` の契約を使う。EmissionはSurface wrapperで一度だけ加える。

Texture／Uniform／照明／Shadowは材質が所有する。照明を変更するときは `binding.WithLighting(nextLights)` を使う。Nativeでは次のFrameのMaterial bindingへ渡し、Webでは `applyScene` による検査済みSceneの明示再公開を使う。opaque deferred pass用の照明と各透明材質用の照明は、それぞれ明示的に所有する。自動同期や材質照明の毎frame転送APIはこの変更では追加しない。

## 保存とGPU ABI

- Light tableを含むowned Scene documentはschema6。`programBinding.lighting` は既存RenderLighting schema1で保存し、Content／Static hashを再計算して照合する。
- Web Scene packetはschema9。material programの `lighting` は `definition`／`contentSha256`／`uniformDataBase64` を持つ。表現意図と1040byteのf32表、hashを検査する。Spotのcosineだけ既存と同じ2ULP以内を許す。
- Fragment group2 binding6は1040byteのuniform buffer。各材質のScene GPU資源と64MiBのScene予算へ算入する。従来のLight tableを持たないdocument／packetの形式は変えない。
- Shadowを参照する場合、材質が持つDirectional lightのID・CastShadow・方向と、同じplanのopaque Shadow producerを照合する。Shadow uniformのordinalはその材質のID順Light tableで決める。非照明材質が使う従来のordinal -1も維持する。
- 候補の公開前に、Light数・形状・非有限値・負の値・cone・bytes・hash・shader bindingと影の対応を検査する。GPU上で不正な作者指定Radianceは候補全体を拒否し、受理済み画像と所有資源を保持する。

## 範囲

Deferred後の単一SortedAlphaLayer、AlphaBlend／AlphaAdditive、identity Vertex、Texture2D／Uniform／Scene Light table、単一opaque Directional Shadowの受信を扱う。透明物体のShadow生成、cascade、Cube／環境光、屈折／OIT、交差透明Mesh、History／変形は継続課題。写実品質や全frame60FPSの受入は別工程。

公開例は [SurfaceRecipe](../assets/showcase/scene-alpha-lights/SurfaceRecipe.cs)、起動は `eng/play-alpha-lights.ps1`。

2026-10-22追記：[透明材質のcascade影受信](straight-alpha-cascades-v1.md)を接続。384byte Shadow uniformと明示的な選択Cameraを使う。Camera追従refit／Web毎frame Shadow値更新は継続する。
