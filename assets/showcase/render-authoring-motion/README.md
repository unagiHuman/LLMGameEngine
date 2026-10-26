# PreviousView／Motionの共通C#例

[SceneRecipe.cs](SceneRecipe.cs)から通常Mesh2個のCamera／rigid Motion、現在のObjectId、前Camera投影と視線を制作する。Windows CoreCLR／Vulkanを維持し、同じPlan／SceneをWebGPUへ出力する。Historyは0。

checkout rootのPowerShellで、未作成の出力directoryを指定する。

```powershell
./eng/engine.ps1 render example-webgpu --recipe motion --output artifacts/my-motion-input
./eng/engine.ps1 render check --plan artifacts/my-motion-input/plan.json --scene artifacts/my-motion-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
./eng/engine.ps1 render publish --plan artifacts/my-motion-input/plan.json --scene artifacts/my-motion-input/scene.json --target webgpu --output artifacts/my-motion-site
node eng/webgpu-preview.cjs artifacts/my-motion-site
```

previewのlocal URLを開く。「一コマ進める」で同tickの描画、「最初から」でcold baselineへ戻る。`?verify=1` の「WebGPU検証」は診断用readback、意図的なGPU NaN拒否、Camera／pose移動と回収を実行し、完了後にrendererをdisposeする。

人の制作入口は `RenderAuthoringSample.Motion()` と既存 `RenderMotionShader`／`RenderPreviousViewShader`。動的packetは `RenderSceneDocument.ToWebGpuPacketJson(plan, binding, resetReason)` で生成する。物体の再生成時はMotionIdentityを更新し、Camera cutはresetReasonを一回指定する。ViewProjectionへ適用済みのjitterを再適用しない。

CoreCLR build hostとSlangで静的siteを作る。このSampleの公開にゲーム用NativeAOT／Emscriptenは不要。外部hostingへの配信は別操作。[契約](../../../spec/render-authoring-motion-v1.md)と[検証状況](../../../plans/render-authoring-motion-progress.md)を参照する。
