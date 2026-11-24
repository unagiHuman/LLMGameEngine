# 標準 PBR 材質の画像マップ

公開済み SDK の `new-game.ps1 -Template game-skeleton` で作ったゲームに [Program.cs](Program.cs) と [StudioHdr.cs](../scene-environment/StudioHdr.cs) をコピーします。同じ SDK の `build-game.ps1` でビルドし、製品に SDK のパスと新しい出力ディレクトリを渡します。Windows Forward の実 GPU で球、切り抜き影、半透明を撮影します。

| 入力 | 指定 |
| --- | --- |
| 基本色 | `ForwardMaterial.BaseTexture` に sRGB。RGBA の A×基本色の A をマスクと半透明に使用 |
| 法線 | `ForwardPbrMaps.Normal` に線形の接線空間 RGB。`NormalScale` で XY の強さを指定 |
| 粗さ・金属度 | `MetallicRoughness` に線形画像。G が粗さ、B が金属度。それぞれ材質の係数と掛ける |
| AO | `Occlusion` に線形画像の R。`OcclusionStrength` で間接光を調節 |
| 発光 | `EmissionColorLinear × EmissionStrength`。`Emission` の sRGB 画像を線形にして掛ける |
| UV | 各 map の `TextureUvTransform` と基本色の `BaseTransform`。UV0 を拡大、原点回りに回転し、オフセットを足す |

Three.js の `roughnessMap` と `metalnessMap` が別画像なら、前者の G と後者の B を同じ線形画像に詰めます。`alphaMap` を使う場合は、その G を基本色画像の A に掛けてから画像を作ります。マスクは `AlphaCutoff`、半透明は `Blend = ForwardMaterialBlend.AlphaBlend` を使います。

`ForwardMesh.Tangents` を渡した箇所では XYZ と W の符号を使います。`RenderMeshTangents.GenerateMikkTSpace` は UV0 と形状から接線を作り、接線の不連続位置で頂点を分けます。接線を省略した箇所は画面上の微分で接線枠を計算します。実行例は両方の球を配置し、別の描画で GLSL の `materialWorldNormal` に画像の値を渡します。
