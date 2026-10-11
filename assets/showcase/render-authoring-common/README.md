# 共通C#制作の最小例

[Recipe.cs](Recipe.cs)は `Engine.Rendering` だけで、HDRのGainとToneMapを宣言する。制作時にはVulkanもSlangも起動しない。

```csharp
var plan = Recipe.Build();
File.WriteAllText("render-plan.json", plan.CanonicalJson);
var report = RenderTargetSupport.Check(plan, "webgpu");
Console.WriteLine(RenderTargetSupportJson.Write(report));
```

```powershell
pwsh -File eng/engine.ps1 render example --output artifacts/render-plan.json
pwsh -File eng/engine.ps1 render check --plan artifacts/render-plan.json --target windows
pwsh -File eng/engine.ps1 render check --plan artifacts/render-plan.json --target webgpu
```

Windowsでは共通Planを `RenderAuthoringJob.Build(plan)` で既存ColorPipelineへ接続できる。開発セッションには `TryApply(session, revision, plan, settings, effects, input)` を使う。WebGPUの汎用Color executorはまだ未実施なので、この例のWebGPUチェックは未対応を返す。

対応範囲、診断、検証入口は[契約](../../../spec/render-authoring-target-check-v1.md)を参照する。このSampleは制作品質・性能の見本ではなく、制作と実行の境界を確認する最小例。
