# SamplerSceneStarter

Engine.Assets／Gameplay／Rendering／VulkanのDLLだけを参照するWindows CoreCLR例。engine ProjectReferenceは持たない。glTF core sampler 108設定を拡大・縮小で実描画し、明示LODのCPU参照から計算した色と照合する。旧Shaderの拒否後保持と、任意の静的glTFの近遠／Camera移動も確認する。

```powershell
pwsh -File examples/SamplerSceneStarter/run.ps1 `
  -EngineProductRoot artifacts/instant-game-sampler-20261019/cpu-v3/product `
  -VulkanProductRoot artifacts/instant-game-sampler-20261019/vulkan-v2/product `
  -Shaders artifacts/render-foundation-api-20261016/fixed-shaders `
  -LegacyMaterial artifacts/instant-game-g1-20261018/gltf-gpu-v2/capture/material/package.json `
  -MaterialPackage artifacts/instant-game-sampler-20261019/gpu-v2/capture/material/package.json `
  -Model artifacts/instant-game-sampler-20261019/khronos-box-v2/BoxTextured.gltf `
  -OutputDirectory <new-output-directory>
```

MaterialPackageを省くと、現在のSource rootと固定compilerでversion2 MaterialをCookする。Cook済みpackageを指定すればゲーム実行にengine Source／Shader compilerは不要。VulkanProductRootにはSilk.NET.Core／Silk.NET.Vulkanも必要。ライブラリを直接Buildする場合は`CopyLocalLockFileAssemblies=true`で実行依存を揃える。run scriptはエンジンをCompileしない。

設定の評価は16×16の既知RGBA、orthographic full-screen quad、照明direct0／ambient1／exposure1、History／Shadowなし。各設定のUV span4と40で、56pixelずつCPU参照をReinhard＋sRGBへ変換した期待と比較する。非mipのmin/mag差を観察できるよう、texel中心からずれた縮小座標も含める。hardware補間との差を8bit出力の最大3階調以内として検査する。代表PNGだけを保存し、全216設定画像のhash・各誤差をgpu.jsonへ残す。

Model指定時は取込んだ全world頂点のboundsからCameraを決め、同じ素材／runtime／光／露出／時刻で近・遠＋移動12枚を保存する。全PNGは実GPU readbackをそのまま梱包したもの。256pの機能確認であり、写実画質・1080p・60FPSの認証ではない。

検証に使ったBoxTexturedは[Khronos公式Sample Assets](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/BoxTextured)。©2017 Cesium、[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)、Cesium logoの[mark条件](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/main/LICENSES/LicenseRef-LegalMark-Cesium.txt)を参照する。元ファイルを改変せず、取得URL／SHA256とREADMEをartifactに保存している。
