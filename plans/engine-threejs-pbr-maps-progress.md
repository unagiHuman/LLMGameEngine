# Three.js G3 の段階別進捗

## 区切り1　画像テクスチャの LOD と異方性

Windows Forward の GLSL 材質で `texture()` と `texture2D()` が mip 付き RGBA8 の画面微分から LOD を選ぶ。型付きグラフの入口は `ShaderGraphBuilder.SampleImage`。標準 Forward の基本色は既にハードウェアの暗黙サンプルを使っている。

`TextureSampler.Anisotropy` は 1〜16、既定は 1。`RenderDeviceCapabilities.MaxTextureAnisotropy` は選択した Vulkan デバイスの上限を返す。上限超過はデバイス名と上限付きの診断を返す。異方性を使う場合は RGBA8 のサンプラーを FTX4 またはバージョン付き JSON の sampler に保存する。従来の FTX2／FTX3 と従来の明示LODを保持する。

確認範囲と統合・SDK公開の結果は [作業報告](../artifacts/threejs-pbr-maps/report.md) を参照。標準材質の PBR マップと接線は区切り2、glTF の既定材質は区切り3。

## 区切り2　標準PBRマップと接線

標準の Windows Forward 材質に `ForwardPbrMaps`、画像ごとの `TextureUvTransform`、mesh の `Tangents`、`RenderMeshTangents.GenerateMikkTSpace` を追加。接線を省略した箇所は UV の画面微分を使う。glTF の既存 TANGENT を描画へ渡し、CPU スキニングでは接線も変形する。材質と接線は Scene JSON schema 11、旧記述は従来の schema。

発光と基本色は sRGB、法線・MR・AO は線形。MR は G が粗さ・B が金属度、AO は R で間接光だけに掛かる。切り抜きの色と影に同じ画像アルファを使う。実 GPU の画像と既存製品の照合は専用報告を参照。

## 区切り3　glTF 既定PBRと骨格付きの材質更新

`GltfRenderBinding.Register` と `GltfAnimatedInstance.Register` の既定で glTF の標準マップ、MASK・BLEND、KHR_texture_transform、KHR_materials_emissive_strength を接続。骨格付きは同じ既定材質と `SetMaterial` を使え、変更は描画と影にアトミックに反映する。TANGENT を省いた箇所では法線マップのUV微分を使うため、スキニングの頂点対応を追加分割しない。

両面、未対応の材質拡張と必須拡張、UV1 以降は診断を返す。既存の OPAQUE 基本色・scalar は旧シェーダー経路を継続。実 GPU と SDK の照合は専用報告を参照。
