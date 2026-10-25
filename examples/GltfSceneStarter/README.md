# GLB／glTFを既存Rendererへ接続する独立例

エンジンのProjectReferenceを持たず、Engine.Assets／Gameplay／Rendering／Vulkan等のDLLを参照する。公開APIからGLBまたはglTFをImportし、共有Mesh／Material、独立したPrefab階層、World同期、近景・遠景と16frameのCamera移動を実GPUで確認する。固定ゲームSampleを継承しない。

まず`eng/verify-asset-import.ps1`でCPU検証を行い、その製品を使用する。例えばrepository rootから次を実行する。全pathは実際に準備した製品へ置き換える。

```powershell
pwsh -File examples/GltfSceneStarter/run.ps1 `
  -EngineProductRoot artifacts/asset-import/<run>/product `
  -VulkanProductRoot artifacts/render-foundation-api-20261016/runtime-v3 `
  -Model artifacts/asset-import/<run>/state/scene.glb `
  -Shaders artifacts/render-foundation-api-20261016/fixed-shaders `
  -OutputDirectory artifacts/gltf-starter
```

`EngineProductRoot`は新しい4DLL（Core／Gameplay／Rendering／Assets）、`VulkanProductRoot`は対応するVulkan／Silk.NET製品。検証に使った組合せは[進捗](../../plans/instant-game-gltf-progress.md)へ記録する。

初回は既存の公開`ShaderDevelopmentCooker`でsRGB対応の既定MaterialをCookする。既にCook済みなら`-MaterialPackage <package.json>`を指定し、Source／Shader compilerを必要としない経路で再利用できる。出力は実GPUのPNG18枚・Render Scene Document・hash／Camera／GPU Pass時間／native資源の`gpu.json`。native 256×256の機能確認であり、1080pの品質やFPSの認証ではない。

共通Host・配布SDKへの同梱は後続。`GltfSceneImporter`が保持できる入力と、既定Forward adapterが描ける材質／samplerは異なるため、[対応範囲と診断](../../spec/gltf-scene-import-v1.md)も参照する。
