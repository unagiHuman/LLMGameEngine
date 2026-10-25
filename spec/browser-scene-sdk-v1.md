# G7 既存SceneのWindows／Web接続

`browser-scene`／schema33／`browser-scene-v1` は、同じゲームの `SceneGraph`・`PrimitiveFactory`・`RenderSceneBuilder`・`ForwardScene` をWindows Vulkanと既存WebGPUのdefault material shaderへ渡す。CoreCLR／Windows NativeAOT／LLVM WASMを通常binary SDKから生成・ビルドする。前段階の `browser-host` は保持する。高度なopaque Surface・法線map・照明・影は[追加profile browser-surface](browser-surface-sdk-v1.md)へ接続した。

## 共通境界

`Engine.Rendering.RenderWebScene` は既存 `RenderSceneDocument` の所有コピー・target検査・Web packet形式を利用する。初期PacketJsonは変更せず、Updateの成功時だけFrameJsonとRevisionを置換する。非finite camera、static mesh／textureの変更、32instance超過、custom Material program等は拒否する。defaultの材質scalarはinstance値として更新できる。新しいmesh／textureが必要な場合は新しいownerを作る。

`webgpu-forward-host.mjs` は既存 `WebGpuRenderer` の初期化・HDR／Tone／Present pipelineと `WebGpuSceneResources` のmesh／texture／instance資源を利用する。Frame全体の値・mesh／material参照を検査してからGPU upload／submitする。既存160byte instance ABIに従い、ObjectIdはfloat値と分けてuint bitsでslot36へ書く。初期化後の通常frameはSceneのCamera／World／材質値のみを更新し、CPU画像転送・readbackは行わない。PNG3枚と自己検証のObjectId面1回は明示診断だけ。

このprofileはopaque default PBR、静的resource、動的Camera／Object変換を対象とする。独立texture sampler、custom plan、shadow／motion pipeline、全Scene templateの移行、Hot Reload、安定60FPS・写実品質は別工程。既存WebGPUの高度なauthoring pipelineをこの最小Hostへ暗黙に取り込まない。

## SDKと独立ゲーム

```powershell
pwsh -File EngineSdk/new-game.ps1 -Template browser-scene -Name MyScene
pwsh -File EngineSdk/build-game.ps1 -Project MyScene -Runtime CoreCLR
pwsh -File EngineSdk/build-game.ps1 -Project MyScene -Runtime NativeAOT
pwsh -File EngineSdk/build-game.ps1 -Project MyScene -Runtime Wasm -EmsdkRoot <fixed-emsdk>
```

公開DLLはCore／Gameplay／Browser.Runtime／Assets／Rendering／Platform.Windows／Rendering.Vulkanの7個。gameのCompile対象は所有C#8fileで、engine ProjectReferenceはない。WASMはWindows entryを定数で除外してtrim／ILCし、同じScene authoring・描画packet生成を実行する。Windows Vulkan用依存はSDKのIL参照として配り、WASMへWindows描画entryをrootしない。

WASM出力の `site/` はgameの実JS／WASM、SDKの共通Input／Audio・Scene renderer JS、既存Cook済みdefault WGSLを含む。compiler packageやengine sourceはsiteへ公開しない。SDK内local feed、DLL／JS／shader hash、SDK manifest pinを維持する。外部の固定.NET／MSVC／Node／Emscripten本体は別途必要。

CoreCLR／NativeAOTの実行引数は新しいverification JSON path。Scene結果はそのpathに `.scene.json` を付けて別保存する。Windows表示は `--window <SDK/shaders> <new-output> [--self-test]`。ブラウザーでは画面click後、右drag／WASD／QE、近景／遠景button、Space、保存／復元を利用する。

## 検証

Runtime別の空NuGet／HTTP／scratch／plugin／CLI cacheと新規EM_CACHE、engine sourceを持たない消費SDKから独立生成・Buildする。Host31条件とScene8条件、実WASM C ABI、mesh／材質／近遠Camera／移動packet、Windows実GPUと実Chromeを別々に確認する。整数／保存／PCMの完全一致と、実行系ごとのfloat誤差を区別して記録する。Windows自動確認のmouse／keyboardはInputActionMapへの決定的sampleであり、人のphysical device操作の証拠ではない。
