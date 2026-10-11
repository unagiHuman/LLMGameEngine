# 共通View／Depth・作者Material v1

2026-10-11、`codex/webgpu`。Windows CoreCLR／Vulkanの既存制作APIを維持し、同じ未Cook Plan／Sceneから現在CameraのView／Depthとopaque作者MaterialをWebGPUへ接続する。実行profileは `render-authoring-webgpu-v1`。[公開例](../assets/showcase/render-authoring-view-material/SceneRecipe.cs)、[操作](../assets/showcase/render-authoring-view-material/README.md)、[確認状況](../plans/render-authoring-view-material-progress.md)を参照する。

## 人の入口

checkout rootのPowerShellで次を実行する。入力・出力には未作成のdirectoryを指定する。

```powershell
./eng/engine.ps1 render example-webgpu --recipe view-material --output artifacts/my-view-material-input
./eng/engine.ps1 render check --plan artifacts/my-view-material-input/plan.json --scene artifacts/my-view-material-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
./eng/engine.ps1 render publish --plan artifacts/my-view-material-input/plan.json --scene artifacts/my-view-material-input/scene.json --target webgpu --output artifacts/my-view-material-site
node eng/webgpu-preview.cjs artifacts/my-view-material-site
```

previewが表示したlocal URLを開く。`check` はPlanとSceneを一緒に検査する。`publish` のprofileは同じ `render-authoring-webgpu-v1` に固定され、別の `--profile` 指定は不要。CoreCLR build hostとSlang CLIを使用し、この描画の公開にゲーム用NativeAOT／Emscriptenは不要。静的siteの生成までを行い、外部hostingへの配信は別操作になる。

## 制作するもの

`ViewMaterialRecipe.BuildPlan()` がProgram／field producer／Color処理を宣言し、`BuildScene()` が既存 `RenderSceneBuilder`／`ForwardScene`／`MaterialProgramBinding`／`Texture2DAsset` を使って材質・Mesh・Cameraを保存する。Window側は `VulkanRenderAuthoring.Compile` と `RenderSceneDocument.ToForwardScene()` を既存経路へ渡す。WebGPU専用の手書きShader／Scene packetを制作入口に増やさない。

| 制作項目 | 初回対応 |
|---|---|
| 作者Material | opaque Surface出力、既定identity Vertex、User Uniform |
| Material Texture | named Texture2D、LinearColorに対応するSrgb画像とData画像、明示Mip／Nearest・Linear／Clamp・Repeat |
| Material field | 固定1～512×1～512、Retained RGBA32Float StorageBuffer。Compute／Copyのproducerを描画前に実行 |
| Colorの現在View | `worldPosition`／`viewDepth`／`cameraDistance`／`surfaceValid`、`depth`、`RenderViewShader`の明示演算 |
| numerical Compute／Pair | `RenderAuthoringSample.Depth()` とUVを明示し、`RenderViewShader.Reconstruct`／`ProjectWithDepth`等を使用 |

Programは `builder.MaterialProgram(id, fragment)`、fieldは `builder.MaterialField(programId, sampleName, buffer)` で宣言する。Sceneの `MaterialProgramBinding` は同じProgram ID、Uniform名、Texture名を指定し、`WithFields` に同じresource ID／extent／samplerを渡す。Resourceの名前・型・semantic・寸法をPlanとSceneで照合する。Bool Uniformは0または1、未使用paddingは0とする。

Material fieldと生成Geometryのproducer closureはCook前に検査する。現在Scene Color／Depthを読み、その結果を同じSceneの描画へ戻す依存は拒否する。前のnumerical buffer producerやNumeric Historyを使う経路は既存契約を維持する。EveryFrameを初回対象とし、WhenInputsChangeへの自動置換は行わない。

numerical Computeの暗黙current-pixel View入力は対応しない。UV／device Depthを明示して再構成する。作者Material自身のView演算、PreviousView／Motion、Shadow／Cube／GBuffer、custom Lighting、透明blend、WorldGrid、Bloom／FXAAはこのWebGPU profileの範囲外。未対応宣言は削除せず、Target診断で拒否する。

## View座標とDepthの所有

既存Windowsのrow-vector Camera行列とdevice Depthの0～1を保持する。UVからNDCへの変換は各軸 `2*uv-1`。Browserの共通Vertex出力だけclip Yを反転し、再構成用Camera行列やUVを別の規約へ変換しない。device Depthと、Camera Forward方向の符号付き距離 `viewDepth` を区別する。Depthが1の背景はsurface invalidとして扱う。

現在Cameraの共有入力は24float、projected View depth等を使う場合は44float。逆行列はC#とJSで同じpartial-pivot double演算から最後にf32化し、Forwardは固定順のf32演算で正規化する。通常Camera更新でも有限性・可逆性を検査する。

BrowserはRaster後の `depth24plus` をGPU Computeでowner-private `r32float` へコピーし、そのTextureをColor／明示Computeへ束縛する。受理済みと候補の2Textureを持ち、GPU有限値guard成功後にDepth／History／Revisionをまとめて進める。失敗frame／候補交換／resizeでは旧受理DepthとHistoryを保持する。通常DepthのCPU転送は0。`readSceneDepth()` は明示診断用で、通常Drawからは呼ばない。

## MaterialのShaderと資源

作者Materialは専用Surface Vertexを使い、material color／materialのvaryingsをflatで受け渡す。default Materialと共通のFrame／Base bind-group layoutを明示し、異なるpipelineのauto layoutを流用しない。Uniform／Texture／fieldはCook後のreflectionと宣言の両方を照合して束縛する。

Srgb画像はraw RGBA8 unormでuploadし、各texelをShaderでdecodeしてから既存公開wrapperのfloat補間へ渡す。Data画像はdecodeしない。CPU生成した全Mipを保持する。WindowsのMaterial Shader／hardware samplingは維持し、Backend間の全pixel bit一致は宣言しない。

## 保存・上限・診断

旧宣言のPlan schema1／2、Scene schema1／Browser packet2のcanonical bytesを維持する。作者Material Program／fieldを含むPlanはschema3、ProgramBindingを含むSceneはschema2、そのBrowser packetはschema3。IR／binding／field producer closureを明示保存する。C#はScene保存・復元時にbindingのcontent／static content hashを検証する。Browserはpacket bodyのexact JSON／hashとABI metadataを検証し、C#のbinding hashを独自に再計算する検証とは区別する。Planのcanonical JSON、実行metadata／artifactの対応も検査する。hashは破損検出で、配信元認証ではない。

既存Standard 16Pass／16Buffer、明示Extended 24Pass／24Buffer、4History／16Geometryと既存graph・Shader上限を維持する。追加宣言は8Material Program、各Programの16User Uniform／4Texture／4field、全field binding32まで。Material fieldの容量も既存StorageBudgetへ含め、既定64MiB／最大256MiBを増やさない。[共通Resource契約](render-authoring-resources-v1.md)のproducer順序・所有・alias検査を引き継ぐ。

Browserの候補所有budgetは256MiBで、Scene資源、Frame／Material Uniform、attachment、private Depth 2枚も合算する。交換中の旧所有者＋候補のpeakやdriver／pipelineの物理使用量とは区別する。限度超過、未対応resource、binding不一致、描画前producerのDepth依存は具体的なsubject付き診断で拒否する。

公開Sampleは0History。既存executorのHistory保持契約を維持するが、以前のHistory認証やGPU件数を今回Sampleの確認へ合算しない。`artifacts/webgpu-view-material`の最終原本でhost27、Windows121×81の20、Browser125×83の23項目が成功し、Windowsの直接C#／JSON復元RGBA byte完全一致、両側の正常画像readback0と所有者回収を確認した。原本・短期費用・失敗修正は[専用進捗](../plans/render-authoring-view-material-progress.md)へ。Source／製品の凍結照合は`source-products-v1.json`、最終集約は`completion.json`を参照する。

主要経路確認と正式受入を区別する。NativeAOT GPU／一般ゲームWASM、SDK同梱、他Target／Browser／GPU、全海・VFX、全root Build、長期性能・安定60の認証は含めない。
