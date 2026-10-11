# 共通PlanからのWebGPU最小例

共通C# [SceneRecipe](../render-authoring-scene/SceneRecipe.cs) の2材質・Texture・Cameraと、[ResourceRecipe](../render-authoring-resources/Recipe.cs) の生成頂点／Historyを描く。Windows側の公開型と制作Planを共用する。

以下のコマンドはcheckout rootから実行する。

```powershell
pwsh -File eng/engine.ps1 render example-webgpu --output artifacts/webgpu-input
pwsh -File eng/engine.ps1 render check --plan artifacts/webgpu-input/plan.json --scene artifacts/webgpu-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/engine.ps1 render publish --plan artifacts/webgpu-input/plan.json --scene artifacts/webgpu-input/scene.json --target webgpu --output artifacts/webgpu-site
node eng/webgpu-preview.cjs artifacts/webgpu-site
```

生成されたサイトの「一コマ進める」「最初から」を使う。Exampleでは最初のGPU生成後にstepを0へ固定し、頂点boundsを超える無制限のcounter進行を避ける。任意Planの操作ではcounterを要求しない。

profileの対応範囲は [共通Scene契約](../../../spec/render-authoring-scene-v1.md)と[WebGPU契約](../../../spec/webgpu-render-authoring-v1.md)、結果は [今回の進捗](../../../plans/render-authoring-scene-progress.md)へ。Build-host検証siteは `?verify=scene` の「WebGPU検証」を使う。一般ゲームのNativeAOT公開は後続。
