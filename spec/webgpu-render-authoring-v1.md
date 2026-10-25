# 共通制作PlanのWebGPU実行 v1

## Linux build host

Linux x64 でも共通 Plan の `render example-webgpu`／`render check`／`render publish --target webgpu` を使用できる。固定 .NET 10.0.401 を用意し、`DOTNET_ROOT` または PATH から選ぶ。Slang は次で公式 archive の SHA256 を確認して準備する。

```bash
pwsh -File eng/bootstrap-shaders.ps1
pwsh -File eng/engine.ps1 render example-webgpu --recipe motion-history --output artifacts/my-webgpu-input
pwsh -File eng/engine.ps1 render check --plan artifacts/my-webgpu-input/plan.json --scene artifacts/my-webgpu-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/engine.ps1 render publish --plan artifacts/my-webgpu-input/plan.json --scene artifacts/my-webgpu-input/scene.json --target webgpu --output artifacts/my-webgpu-site
```

Linux Slang の設置先は `.tools/slang-2026.19-linux-x86_64`、派生 lock は `.cache/webgpu-tools/locks`。既存 Windows lock を変更せず、初回生成後は locked restore を使う。`SLANGC`／`SLANG_ROOT` で固定 compiler を指定することもできる。sample 生成と Target check に Slang は不要。

Target check の追加項目 `storageBufferBudgets` は Pass ごとの保守的な物理数と内訳を返す。完全な共通 Plan は同一 Kind／ResourceId の sample を統合し、metadata を Uniform Buffer へ置く。まだ上限を超える read-only sample は [arena v2](webgpu-arena-and-shader-ir-v2.md) へ自動配置する。上限 8 は stage ごとの値で、active binding 数は Cook reflection、実 Adapter 対応は Browser で別に確認する。詳細は [共通資源配置](webgpu-resource-layout-v1.md) と [汎用ビルド計画](../plans/webgpu-generic-build-plan.md) を参照する。

この入口は共通描画 site の生成である。C# Gameplay の NativeAOT-LLVM WASM、汎用 Browser SDK、海全体の対応を含むものではない。

2026-10-11。Windows CoreCLR／Vulkanを日常開発の既定として維持し、共通 `RenderAuthoringPlan` schema1～6からBrowser用WGSLと静的サイトを生成する追加経路。Layer／owned Lightingのない Plan は既存 schema／canonical JSON を維持する。GameplayのNativeAOT-LLVM公開は従来のGravityGate専用経路であり、本書の描画Plan公開に任意ゲームのWASM実装は含まない。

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

現 profile は [View／Depth と opaque 作者 Material](render-authoring-view-material-v1.md)、[rigid Motion／PreviousView](render-authoring-motion-v1.md)、[Motion／History](render-authoring-motion-history-v1.md) にも対応する。Retained Compute／ComputePair の `WhenInputsChange` は [入力変更時更新](webgpu-resource-layout-v1.md) の依存制約で実行する。Geometry 前段の Compute は EveryFrame を維持する。

[Fold／outlined Compute IR](webgpu-arena-and-shader-ir-v2.md) と、Windows の固定 source を共有する [FXAA](webgpu-post-v1.md) に対応する。Bloom、TransparentLayer appearance、Scene の実 Shadow／透明 Blend は事前診断で拒否する。WorldGridは [固定グリッド変形Motion](webgpu-surface-uv-and-geometry-motion-v1.md) のnormalizedUV／index順／単一matchingObjectId／identityWorldとUV GBuffer／Motionを満たす場合に実装する。Scene jitter は対応する Motion profile で扱い、その他の Scene 経路では拒否する。海全体や既存の高度な VFX をこの profile へ直ちに移植できる状態ではない。

[共通 GBuffer](webgpu-gbuffer-v1.md) は公開 `GBuffer`／`GBufferLighting`／`RenderAuthoringSample.Normal`／`Roughness`／`SurfaceUv` と schema4 に対応する。StandardHalf の三 RGBA16F＋R32UInt（4 attachment／28 byte/sample）から、同 frame の copied Depth／Identity と共有 guard を使って完全 Surface、normal／roughness guide、作者照明を生成する。HalfUVはlogical layout／hashを保持し、別の `rg32float` rasterと私有Depthの同順replayで全精度UVを生成する。照明 output は LinearColor で、後段 Color、History store、Tone／FXAA へ接続する。暗黙 Forward `SceneColor` はこの geometry では使えない。

GBuffer lighting／guide／UV extractor は共有 `gbufferLightingMain` の8×8×1、Storage出力一本、View Uniform176 byte、作者 Uniform320 byte、extent Uniform16 byteを使用する。UV layoutではplane binding7を追加し、guide だけでも逆変換可能な Camera を要求する。`RenderAuthoringGeometryMotion.Build` は前成功のnumeric vertex Historyから三頂点を補間し、PreviousViewへ投影して明示RGBA32F Motionを生成する。任意topology／skin／非identityWorldの変形Motion、disocclusion、他layout、GBuffer MaterialField／Shadow／Cube は後続。新しい共通 GBuffer／Layer 宣言の Windows adapter は明示未実装で、既存 Windows Forward／Vulkan Deferred の成功とは別に扱う。

[選択Layer](webgpu-selected-layer-v1.md) は owned Include／Exclude ObjectId、同viewの独立Color／Depth、schema5と `CompositeOver` の明示深度・不透明度合成に対応する。HalfUVもLayer私有のIdentity／Depthでreplayする。透明Material MRT／OIT／peelingは未実装。[LightingBindings](webgpu-lighting-bindings-v1.md) は `GBufferLightingBound`／`LayerBound` とschema6で、既存Directional／Point／Spot最大16灯をgroup2/binding6の1040-byte owned Uniformへ接続する。Cameraの単一Lightとは独立し、Light値変更はShader製品を再利用する。Cube／Shadow／CastShadowと動的Light setterは後続。

## 更新・失敗・回収

`WebGpuAuthoringRenderer` は `applyScene(packet,manifest,url)`、`apply(manifest,url,frame)`、`draw(frame)`、`setUniform`、`resetHistory`、`resetComputeReuse(id?)`／`inspectComputeReuse()`、`resizeTo(width,height,frame)`、明示診断 `readBuffer`／`readSceneTexture`、`dispose` を提供する。UIは一コマ描画／resetだけを通常操作として示す。ClockとNumericHistoryInputはappearance resetから除外し、通常Uniformのappearance変更はViewがあるPlanではView Historyだけ、Shared-only Planでは全Historyをresetする。Scene交換はcold Historyへ一括更新する。cameraのcutやepochの管理はcallerが担い、明示resetを使う。自動Camera reprojectionやゲーム保存へのGPU History取り込みは含まない。

候補ownerは独立buffer、pipeline、guard、Historyを所有し、manifestのexact canonical Plan／execution metadata／WGSL hashを検査する。hashは破損・不整合検出で、配信者認証ではない。manifestは8MiBまで。資源budgetは共通storage budget（宣言Buffer一面＋safe stream一面＋各Geometry32byte）を維持し、Browserの二面化・色出力・History・guard等は別の固定256MiB候補budgetへ計上する。色attachmentもallocation前budget判定に含める。測定byte数は論理要求量で、driver物理使用量ではない。

GPU geometry／finite検査は16byte receiptを各段階で読み、検査とcommit error scopeが通ってからaccepted buffer、History、revisionを採用する。通常drawの画像・tensor読取は0、guard receiptの読取は有り。並行apply／draw／read／resizeは拒否する。失敗候補を破棄して旧ownerを保持し、resize成功時は旧extentの資源を回収する。disposeは二回呼びでも安全にし、device-loss時もfinallyでdestroyを行う。

GBuffer の三 plane、guide／照明のfront／back、History、copied Depth、View／extent／Uniform と guard も同じ固定256MiB所有予算へ計上する。UVはtexture8／privateDepth4／extracted二面32 byte/pixelを加え、Motion付きHistoryはfront／backとimmutable initial seedを持つ。guard／error scope 失敗時はRetained accepted front／Depth、Historyのframes／generation／validと前Camera／対応metadataを保持する。FrameTransientは同frame内だけで、前成功byteの保持は保証しない。resize候補失敗は旧ownerとextentを保持して候補を回収し、成功後に旧資源を回収する。MRT／UVのprivate作業attachmentを失敗frameの保存画像として公開する契約はない。

## 対象確認

画面を使わずに build-host／資源配置／入力変更時更新を確認する入口は次のとおり。Node 側は実 executor と fake device を使い、GPU 数値結果や描画品質の成功は宣言しない。

```bash
pwsh -File eng/verify-webgpu-authoring.ps1 -Recipe motion-history -OutputDirectory artifacts/my-resource-check
node eng/verify-webgpu-resources.mjs --site artifacts/my-resource-check/site --output artifacts/my-resource-check/node-report.json
```

```powershell
pwsh -File eng/verify-webgpu-authoring.ps1 -OutputDirectory artifacts/my-webgpu-check
node eng/webgpu-preview.cjs artifacts/my-webgpu-check/site
```

ChromeでURLへ `?verify=scene` を付けて開き「WebGPU検証」を実行する。Build-host receiptとBrowser結果は別。現在の対象は2材質、非対称sRGB色、Linear補間、全Mip／Repeat、Scene候補失敗保持と回収、短いtimestamp／draw wall／logical memory。旧schema1 siteの `?verify` は初回Compute／Geometry／History確認を維持する。全Target、他GPU、安定60、NativeAOT／SDK同梱、既存Windowsの全回帰をこの確認の受入へ合算しない。

guard変更時の追加確認は `?verify=large-guard`。小Geometryと短期時間、1080p Tone-onlyと画面末尾cornerのNaN、旧owner維持／回収へ絞る。finite guardは2D dispatchのflattenで長いBufferを検査し、deviceの各dimension上限を確認する。成功済みの無関係な検査を重複実行しない。

共通 GBuffer の入力生成は `render example-webgpu --recipe gbuffer`。Linux の対象Build、Slang／ABI、実executorのfake-device、History故障時保持、resize／回収の記録は [gbuffer-20261011](../artifacts/webgpu-linux/gbuffer-20261011) へ分離する。最終focused host12件、Node executor253件（legacy3件は省略）、copy元／先を強化したGBuffer focused38件が成功し、対象Buildは警告0／error0、通常公開のcompile／compiler processは0回だった。run間の件数を合算しない。詳細と各原本は [GBuffer仕様](webgpu-gbuffer-v1.md) に記録する。この工程では実GPU／Browser／画面／性能を実行しておらず、上記のBrowser操作や既存Windows検証を今回の成功として合算しない。

その後の入力 `--recipe gbuffer-uv`／`geometry-motion` と同名のfocused host検証は [全精度UV／変形Motion仕様](webgpu-surface-uv-and-geometry-motion-v1.md) を使う。UV host14／Motion host11／最終Node340の結果と通常公開warm compile／process0は [surface-uv-motion-20261011](../artifacts/webgpu-linux/surface-uv-motion-20261011) へ分離する。前工程件数と合算せず、実GPU／Browser／画面／数値・画質・性能は未実行として維持する。

[汎用 HDR Cube](webgpu-cube-sampling-v1.md) は通常 Color／Compute の owned TextureCubeAsset と schema7 に対応する。RGBA32F の六面 array Texture と明示補間を使い、追加の float32-filterable feature は不要。WhenInputsChange は Cube の内容 hash を不変入力として扱う。GBuffer lighting の Cube、実 Shadow、汎用 C# WASM Host／SDK は後続とする。
