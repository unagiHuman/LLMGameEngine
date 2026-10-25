2026-10-22：[カメラ追従cascade／Web Shadow値更新](shadow-follow-v1.md)を追加。固定した初期所有宣言と、毎frameの同一layout値更新・GPU失敗時rollbackを使う。

2026-10-22：[透明材質のcascade影受信](straight-alpha-cascades-v1.md)を追加。既存384byte ABI／3段影を透明材質へ接続。選択Cameraを明示固定し、表示Cameraは独立に移動する。自動追従refit／Web毎frame Shadow値更新は継続。

2026-10-22：[透明材質のScene Light table](straight-alpha-lights-v1.md)を追加。明示RenderLightingとDirectional／Point／Spot、owned Scene schema6／Web packet9を通常SDKへ接続。

# G7 材質・影のWindows／Web接続

`browser-surface`／schema34／`browser-surface-v1` は公開Shader Graphのopaque Surface・法線マップ・金属度／粗さ・発光、方向光とPoint補助光、1024²の方向光shadowを通常binary SDKへ接続する。Windows VulkanとWebGPUの既存GBuffer／照明／Tone経路を使い、共通のSurface・照明Shader IRと影の宣言をCookする。補間比較と3×3 PCF、CastShadow、近遠／自由Cameraを扱う。

`RenderWebScene(scene, plan, shadowSceneId)` は既存Scene documentのtarget検査を行い、所有packetを公開する。Updateは全候補を検査してからFrameJson／Revisionを置換する。mesh／texture／program bindingの変更は新ownerを必要とし、Camera／instance値／CastShadowの更新は再Cookを必要としない。既存default constructorの契約を維持する。

SDK作成時に `eng/private/export-browser-surface-sdk.ps1` から共通RecipeをCompileし、固定compilerでWebGPUのWGSL＋manifestとWindows用の所有DPVを出力する。DPVにはnative Shader／GBuffer／照明／影の全閉包を保持する。gameは9所有C#・7engine DLLを参照し、engine ProjectReferenceを持たない。CoreCLR／NativeAOT／LLVM WASMを個別の空cacheから生成・Buildする。

```powershell
pwsh -File EngineSdk/new-game.ps1 -Template browser-surface -Name SurfaceGame
pwsh -File EngineSdk/build-game.ps1 -Project SurfaceGame -Runtime CoreCLR
pwsh -File EngineSdk/build-game.ps1 -Project SurfaceGame -Runtime NativeAOT
pwsh -File EngineSdk/build-game.ps1 -Project SurfaceGame -Runtime Wasm -EmsdkRoot <fixed-toolchain>
```

Web adapterは既存WebGpuAuthoringRendererへ所有packetとmanifestを渡す。非同期GPU処理を直列化し、成功したframeを採用する。通常frameの画像readbackは行わず、既存数値guardの小さなreceiptと、明示的なPNG／ObjectId／shadow診断を区別して記録する。`diagnosticShadows:true` の場合だけshadow imageにCOPY_SRCを付け、readShadowは採用済みfrontを読み、bufferを回収する。

後続の[ゲーム所有Cook／明示Reload](game-cook-reload-v1.md)により、通常build-gameはゲームのSurfaceRecipe／SceneDemoを配布ILへCompileしてCookする。SDKの再生成を必要としない。Web初期化はgameのPlanとCook済みPlanを照合し、不一致はSURFACE_SHADER_PRODUCTS_OUTDATEDとして描画前に拒否する。公開Plan／Scene JSONからのCookと新世代の明示差し替えにも対応する。

Webは新旧2世代を保持したまま既存256MiBの予算に収まる描画寸法を表示面から計算する。実寸法と論理容量は診断へ出力する。候補が予算を超える場合は準備前に拒否する。Windowsは同一windowのSwapchain接続を直列に交換し、接続失敗では保持した旧Rendererへ再接続する。

一般透明材質、複数shadow producer、cascadeの本templateでの受入、全Scene移行、watcher／任意C# methodの差し替え、全GPU frame／60FPS・写実品質の認証は別工程。保存はHostの40byte checkpointと明示cameraであり、描画modeを含む全game保存ではない。
