# 同じC#でView／Depthと作者Materialを制作する

[SceneRecipe.cs](SceneRecipe.cs) の `ViewMaterialRecipe.BuildPlan()`／`BuildScene()` が、opaque作者Material、Srgb＋Data Texture2D、描画前に更新するRetained field、現在CameraのView／Depthを一つの例にまとめる。Windowsは既存CoreCLR／Vulkanへ、Browserは同じPlan／SceneのチェックとCookから渡す。[対応範囲・上限](../../../spec/render-authoring-view-material-v1.md)、[確認状況](../../../plans/render-authoring-view-material-progress.md)を参照する。

checkout rootのPowerShellで実行する。入力・出力directoryは新しい名前にする。

```powershell
./eng/engine.ps1 render example-webgpu --recipe view-material --output artifacts/my-view-material-input
./eng/engine.ps1 render check --plan artifacts/my-view-material-input/plan.json --scene artifacts/my-view-material-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
./eng/engine.ps1 render publish --plan artifacts/my-view-material-input/plan.json --scene artifacts/my-view-material-input/scene.json --target webgpu --output artifacts/my-view-material-site
node eng/webgpu-preview.cjs artifacts/my-view-material-site
```

previewが表示したlocal URLを開く。`publish` はcheckと同じprofileに固定される。静的siteを生成する操作で、外部へuploadする操作は含まない。

調整はC#から行う。`MaterialFragment()` がSrgb albedo／Data gain／fieldを読み、`BuildScene()` がTint・Metallic・RoughnessとTextureを束縛する。`BuildPlan()` のfield producerと `FieldStrength` が描画前の照明fieldを作り、末尾のColor処理が現在Depthで表示を変える。Uniform名、Texture名、field名／resource ID／extentはPlanとSceneの両方で一致させる。制作後に例を再出力し、Plan／Sceneをまとめてcheckする。

Viewの確認用に、明示UV／Depthを使うComputePairと、Colorの暗黙worldPosition／viewDepthを別のdiagnostic resourceへ残す。通常DrawはDepthをGPU内でコピーし、画像／DepthをCPUへ転送しない。`readSceneDepth()` 等は明示診断用になる。

初回はopaque／identity Vertex、現在View／Depth、EveryFrame producerに限定する。Material自身のView、暗黙View入力のnumerical Compute、PreviousView／Motion／Shadow／Cube、custom Lighting／透明blend／WorldGridは未対応。未対応候補と失敗GPU検査は旧Scene／Depth／Historyを保持する。

このSampleは0Historyで、以前のHistory確認件数を今回のGPU確認へ合算しない。host27、Windows121×81の20、Browser125×83の23項目を最終reportで確認した。Windowsの直接C#／JSON復元のRGBA byte完全一致、正常画像readback0と資源回収を確認している。原本と短期費用は[専用進捗](../../../plans/render-authoring-view-material-progress.md)へ。Source／製品の凍結照合は`source-products-v1.json`、最終集約は`artifacts/webgpu-view-material/completion.json`を参照する。NativeAOT／SDK／他Targetの認証や性能保証は含めない。
