# Compute・生成Geometry・Historyの共通素材

[Recipe.cs](Recipe.cs) の `Showcase.CommonRendering.ResourceRecipe.Build()` は `Engine.Rendering` だけを参照する。未CookのCompute／Copy／Geometry／Historyを作り、Windows hostが既存Vulkanへ接続する最小例である。

Numeric Historyの8×1 counterへ一frameにつき1を加え、その値でQuadのZを動かす。生成頂点は8×1のRGBA32BufferからCopyして `plane` Meshへ渡す。SceneColorと前のColor Historyを半分ずつ混ぜ、ToneMapを出力する。Color HistoryはView、counterは既定Sharedへ分類する。`step`は数値状態の入力、`time`はclockとして明示する。

```powershell
pwsh -File eng/engine.ps1 render example-resources --output resources-plan.json
pwsh -File eng/engine.ps1 render check --plan resources-plan.json --target windows
```

コマンドはSource checkoutで実行する。`example-resources` の出力はschema2の新規fileで、GPUを動かさない。実行hostは `ForwardGeometry.Quad("plane", 0)` をSceneへ登録し、通常のFrameInputを供給する。RecipeだけではWindowやSceneを作らない。

Quadの包絡はZ±.2mへ限定しているため、counterを無制限に進める長期Sampleではない。短い対象Probe用に使い、継続制作ではclock／寿命、Geometry Boundsと状態更新を作品に合わせて定義する。`Build(invalidGeometry: true)` はGPU候補拒否の検証用である。

```powershell
pwsh -File eng/verify-render-authoring-common.ps1 -OutputDirectory artifacts/resources-example-check -Resources -ShaderDirectory <fixed-shaders>
```

Windows CoreCLR／HDR Forward・RTX 4070 Laptop GPU・40×26で、旧APIと3frameの画素／頂点／counter／Color History全値一致、失敗Geometry候補の旧warm保持、通常画像転送0・回収を確認した。主runは後続packed fixtureの直接transient readでfailedとなり、その原本は保持する。Probeだけを修正したpacked限定runは12確認passedで、Engineの3 DLLは主runと同じhashである。

公開契約・Packed／Pair／Reuseの使い方は[共通Resource制作契約](../../../spec/render-authoring-resources-v1.md)、原本と限定scopeは[専用進捗](../../../plans/render-authoring-resources-progress.md)。WorldGridの実描画、WebGPUの任意Plan executor、Android runtime、SDK配布、NativeAOT Vulkan GPUの認証をこの素材の確認へ読み替えない。
