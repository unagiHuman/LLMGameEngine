# Three.js G3 の段階別進捗

## 区切り1　画像テクスチャの LOD と異方性

Windows Forward の GLSL 材質で `texture()` と `texture2D()` が mip 付き RGBA8 の画面微分から LOD を選ぶ。型付きグラフの入口は `ShaderGraphBuilder.SampleImage`。標準 Forward の基本色は既にハードウェアの暗黙サンプルを使っている。

`TextureSampler.Anisotropy` は 1〜16、既定は 1。`RenderDeviceCapabilities.MaxTextureAnisotropy` は選択した Vulkan デバイスの上限を返す。上限超過はデバイス名と上限付きの診断を返す。異方性を使う場合は RGBA8 のサンプラーを FTX4 またはバージョン付き JSON の sampler に保存する。従来の FTX2／FTX3 と従来の明示LODを保持する。

確認範囲と統合・SDK公開の結果は [作業報告](../artifacts/threejs-pbr-maps/report.md) を参照。標準材質の PBR マップと接線は区切り2、glTF の既定材質は区切り3。
