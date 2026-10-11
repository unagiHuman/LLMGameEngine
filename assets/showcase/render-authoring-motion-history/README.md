# MotionとView Historyの共通制作例

[SceneRecipe.cs](SceneRecipe.cs)だけからPlan／Sceneを制作する。Windows CoreCLR／Vulkanを維持し、同じ宣言をWebGPUへCookする。[契約](../../../spec/render-authoring-motion-history-v1.md)／[検証](../../../plans/render-authoring-motion-history-progress.md)。

```powershell
# 空いている新規出力名を使う
pwsh -File eng/engine.ps1 render example-webgpu --recipe motion-history --output artifacts/my-motion-history-input
pwsh -File eng/engine.ps1 render check --plan artifacts/my-motion-history-input/plan.json --scene artifacts/my-motion-history-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/engine.ps1 render publish --plan artifacts/my-motion-history-input/plan.json --scene artifacts/my-motion-history-input/scene.json --target webgpu --output artifacts/my-motion-history-site
node eng/webgpu-preview.cjs artifacts/my-motion-history-site
```

表示されたlocalhost URLをChromeで開く。`?verify=1`の検証ボタンは新しいMotion＋Historyの代表確認を実行し、JSON reportを表示する。公開は生成siteの静的配信で行う。

Windowsは`MotionHistoryRecipe.BuildPlan()`を`VulkanRenderAuthoring.Compile`へ、`BuildScene().ToForwardScene()`とcallerの`ForwardBinding`を既存`ForwardFrameInput`へ渡す。通常のCoreCLR／Vulkanホストを使う。

View ColorはMotion.PreviousUvから前成功Historyを読む。Motionが無効なら現在Colorを使い、Shared数値カウンターはCamera cutでも進める。epoch／巻き戻しは両方を初期化する。shaderのclockと数値stepは意味を宣言してHistoryを継続する。実装用diagnostic buffersを含む小さい例で、完成したTAAや海のTemporal品質を示すものではない。
