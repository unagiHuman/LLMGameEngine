# 共通制作PlanのWebGPU実行 v1

2026-10-11。Windows CoreCLR／Vulkanを日常開発の既定として維持し、共通 `RenderAuthoringPlan` schema1／2からBrowser用WGSLと静的サイトを生成する追加経路。GameplayのNativeAOT-LLVM公開は従来のGravityGate専用経路であり、本書の描画Plan公開に任意ゲームのWASM実装は含まない。

## 人の入口

PowerShell 7、固定.NET 10.0.401とSlang 2026.19を準備したSource checkoutで使う。

```powershell
pwsh -File eng/engine.ps1 render example-webgpu --output artifacts/my-webgpu-input
pwsh -File eng/engine.ps1 render check --plan artifacts/my-webgpu-input/plan.json --scene artifacts/my-webgpu-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/engine.ps1 render publish --plan artifacts/my-webgpu-input/plan.json --scene artifacts/my-webgpu-input/scene.json --target webgpu --output artifacts/my-webgpu-site
node eng/webgpu-preview.cjs artifacts/my-webgpu-site
```

Chromeで表示されたlocalhost URLを開く。出力directoryは新規指定で、失敗候補も既存サイトを上書きしない。HTTP配信はlocalhost限定。外部公開は生成directoryをHTTPS対応の静的hostingへ置く別操作であり、このコマンドは外部へ公開しない。

通常Windowsの `sdk build`／`project open`／ゲーム単体Buildは既存入口を使う。WebGPU描画公開ではCoreCLRのBuild hostがSlang CLIを呼び、content-addressed cacheでWGSLを再利用する。Emscriptenは不要。新しい共通vertex wrapperはNative Slang APIで異常終了を観測したため、この入口の既定はCLI。既存GravityGateのNative Slang設定は変更しない。

## 制作と保存の境界

公開C#の例は [ResourceRecipe](../assets/showcase/render-authoring-resources/Recipe.cs)。`Engine.Rendering`だけで未Cook Planを構築し、`CanonicalJson`を保存する。`WebGpuRenderAuthoring.Check`／`CookAsync`は完全Planを要求し、feature文字列だけで実行可能を宣言しない。

初回profile `render-authoring-webgpu-v1` はDefault Forward HDR、ToneMap、Color Shader、EveryFrame Compute／ComputePair／Copy、R32／RG32／RGBA32数値Buffer、Retained／FrameTransient、Color／Numeric History、固定頂点列のCompute Geometryを実装する。Geometry依存ComputeをForwardより前に実行し、normalを正規化した私有streamへ書く。FrameTransientは同frame内読取のみ。Copyは同extent／formatのbyte copy。固定extentとRenderLevel extentを区別し、相対extentはceil除算する。

Scene／default PBR Material／Textureの制作と保存は [共通Scene契約](render-authoring-scene-v1.md)。`render example-webgpu` は公開C#のSceneRecipeからtyped `render-scene-v1` を生成する。publisherがCamera／Instance ABIと材質ごとのTexture／全MipをBrowser packetへ変換する。旧schema1の手書きmesh／52float Frame／40float instanceは互換入口として残す。生成Geometryのworld変換はrigidを要求し、通常Meshのnonuniform scaleはC#で生成する逆転置Normalを使う。

現profileでBloom／FXAA、WhenInputsChange、WorldGrid、View／Depth／PreviousView入力、TransparentLayer appearance、Fold／outlined IRは事前診断で拒否する。Scene側は実Shadow／jitter／custom Material Program／透明Blendを拒否する。海全体や既存の高度なVFXはこのprofileへ直ちに移植できない。次はView／Depthと作者Materialの資源入力を拡張する。

## 更新・失敗・回収

`WebGpuAuthoringRenderer` は `applyScene(packet,manifest,url)`、`apply(manifest,url,frame)`、`draw(frame)`、`setUniform`、`resetHistory`、`resizeTo(width,height,frame)`、明示診断 `readBuffer`／`readSceneTexture`、`dispose` を提供する。UIは一コマ描画／resetだけを通常操作として示す。ClockとNumericHistoryInputはappearance resetから除外し、通常Uniformのappearance変更はViewがあるPlanではView Historyだけ、Shared-only Planでは全Historyをresetする。Scene交換はcold Historyへ一括更新する。cameraのcutやepochの管理はcallerが担い、明示resetを使う。自動Camera reprojectionやゲーム保存へのGPU History取り込みは含まない。

候補ownerは独立buffer、pipeline、guard、Historyを所有し、manifestのexact canonical Plan／execution metadata／WGSL hashを検査する。hashは破損・不整合検出で、配信者認証ではない。manifestは8MiBまで。資源budgetは共通storage budget（宣言Buffer一面＋safe stream一面＋各Geometry32byte）を維持し、Browserの二面化・色出力・History・guard等は別の固定256MiB候補budgetへ計上する。色attachmentもallocation前budget判定に含める。測定byte数は論理要求量で、driver物理使用量ではない。

GPU geometry／finite検査は16byte receiptを各段階で読み、検査とcommit error scopeが通ってからaccepted buffer、History、revisionを採用する。通常drawの画像・tensor読取は0、guard receiptの読取は有り。並行apply／draw／read／resizeは拒否する。失敗候補を破棄して旧ownerを保持し、resize成功時は旧extentの資源を回収する。disposeは二回呼びでも安全にし、device-loss時もfinallyでdestroyを行う。

## 対象確認

```powershell
pwsh -File eng/verify-webgpu-authoring.ps1 -OutputDirectory artifacts/my-webgpu-check
node eng/webgpu-preview.cjs artifacts/my-webgpu-check/site
```

ChromeでURLへ `?verify=scene` を付けて開き「WebGPU検証」を実行する。Build-host receiptとBrowser結果は別。現在の対象は2材質、非対称sRGB色、Linear補間、全Mip／Repeat、Scene候補失敗保持と回収、短いtimestamp／draw wall／logical memory。旧schema1 siteの `?verify` は初回Compute／Geometry／History確認を維持する。全Target、他GPU、安定60、NativeAOT／SDK同梱、既存Windowsの全回帰をこの確認の受入へ合算しない。

guard変更時の追加確認は `?verify=large-guard`。小Geometryと短期時間、1080p Tone-onlyと画面末尾cornerのNaN、旧owner維持／回収へ絞る。finite guardは2D dispatchのflattenで長いBufferを検査し、deviceの各dimension上限を確認する。成功済みの無関係な検査を重複実行しない。
