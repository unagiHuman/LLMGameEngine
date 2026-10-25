# PrimitiveSceneStarter

エンジンSourceのProjectReferenceを持たず、DLLだけを参照するWindows CoreCLR例。Box／Sphere／Capsuleを有限Planeへ落とし、同じEntityのgame.healthと物理姿勢を描画に接続する。既存Sessionの保存・復元を使う。

```powershell
pwsh -File examples/PrimitiveSceneStarter/run.ps1 `
  -EngineProductRoot artifacts/instant-game-g1-20261019/primitive-check-v3/product `
  -VulkanProductRoot artifacts/render-foundation-api-20261016/runtime-v3 `
  -Shaders artifacts/render-foundation-api-20261016/fixed-shaders `
  -MaterialPackage artifacts/instant-game-g1-20261018/gltf-gpu-v2/capture/material/package.json `
  -OutputDirectory <new-output-directory>
```

`EngineProductRoot`の9 DLLとVulkan製品を固定して、ゲームだけをBuildする。`run.ps1`はエンジンをCompileしない。正式SDKへの同梱は別途必要。

生成物は実Vulkanの256×256 attachment由来。tick400の同じScene／照明／露出で近景・遠景・Capsuleの近接・12frameのCamera移動を確認し、別にtick0へRestoreして落下を16frame保存する。`gpu.json`はtick・Session hash・Scene hash・RGBA hash・Camera・資源回収を記録する。PNGは取得したRGBAをそのまま梱包する。

操作可能なWindow hostはこの最小例の対象外。無人Capture例であり、1080pの写実画質・安定60FPS・NativeAOT GPU・Webの認証ではない。
