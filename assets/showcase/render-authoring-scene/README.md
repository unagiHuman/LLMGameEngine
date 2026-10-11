# 同じC# SceneをWindowsとWebGPUへ

[SceneRecipe.cs](SceneRecipe.cs) は既存公開APIからMesh、2つのMaterial、非対称2×2 texture、3×5のLinear／Repeat／Mip texture、2InstanceとCameraを作る。Windowsは `Build().ToForwardScene()`、Browser出版は `Build().CanonicalJson` を利用する。

操作と対応範囲は [共通Scene契約](../../../spec/render-authoring-scene-v1.md)。Windows CoreCLR／Vulkanを日常の開発入口として維持する。生成Geometry／Historyのレシピは [ResourceRecipe](../render-authoring-resources/Recipe.cs) を再利用する。

以下のコマンドはcheckout rootから実行する。

```powershell
pwsh -File eng/engine.ps1 render example-webgpu --output artifacts/my-scene-input
pwsh -File eng/engine.ps1 render check --plan artifacts/my-scene-input/plan.json --scene artifacts/my-scene-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/engine.ps1 render publish --plan artifacts/my-scene-input/plan.json --scene artifacts/my-scene-input/scene.json --target webgpu --output artifacts/my-scene-site
node eng/webgpu-preview.cjs artifacts/my-scene-site
```

出力は新規directory。公開Hostへのdeployは含まない。
