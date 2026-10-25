# 日本語Font Cook・保存Text・画像UI

2026-10-19。[49カテゴリの実装目標](instant-game-capability-roadmap.md)のG2を継続し、P0-04／10／11の最初の公開経路を実装した。[契約](../spec/text-ui-v1.md)／[独立ゲームの操作](../examples/TextUiStarter/README.md)。Windowsの限定対応で、49カテゴリ全体は継続中。

## 実装

Engine.AssetsへDirectWriteの日本語／Unicode paragraph Cook、文字サイズ／改行／折返し／RTL／fallback、coverageと行metrics、`.texta`の保存・読み戻しを追加した。Cook終了後にnative font参照を残さず、保存済みtextはfont APIなしで復元する。私有TTF取込や公開glyph atlasは未実装。

Engine.Renderingへowned UiCanvas／UiLayerとPanel／画像／clipを追加。Forward inputからVulkanの色処理後のUIへ接続し、SRGB viewでlinear alphaを合成する。入力のhit routingやButton／Focus／Anchorは次工程。旧opaque矩形UIは保持する。

UIのRenderGraphと観測を明示し、world depth／IDを保持する。textureをframeごとに共有・退役し、Score更新で32枠を累積消費しない。通常表示の画像転送は増やさず、診断CaptureはUI後のcolorを取得する。sceneの既存GPU timestampにはUI passを含めない。

## 最終製品と検証

保存先は`artifacts/instant-game-text-20261019/`、最終DLL閉包は`runtime-v5`。前SDKの11 engine DLLからRendering／Assets／Vulkanだけを限定Buildし、残りを同byte再利用した。Rendering9.50秒、Vulkan23.87秒。Assetsの最終Build4.55秒、いずれも警告0error0。Assetはglyph実boundsのclip検査とCOM参照balanceを追加して再Buildした。新SDKのexportはこの工程では行っていない。

|検査|最終保存先|実結果|
|---|---|---|
|Cook／codec／canvas CPU|`cpu-v3`／`cpu-native-v2`|CoreCLR／NativeAOT各33条件。日本語／小大サイズ／結合文字／補助平面／RTL／空文字、拒否、保存、native86/86、clip／UV、Graph access|
|独立DLLゲーム|`window-coreclr-v3`／`window-native-v1`|各3Compile／ProjectReference0、11 engine DLL。各40Present、Score36・9SelfCheck、32種類を超える更新後も最大9texture／2,020,004論理byte|
|GPU色・出力経路|`pipeline-coreclr-v2/gpu`|CoreCLR26条件。Forward Capture、HDR／tone／bloom、UI外pixel・Depth／ID、linear alpha、shared HDR4Presentと1診断、全回収|
|旧compiled CPU回帰|`legacy-v1`|新DLLでInput／Logic71、Picking53、Input／Camera36 passed。fixtureを再Compileしない|
|旧UIなしWindow|`legacy-window-v1`|前SDKのcompiled gameへ新DLLを配置。28Present、133/133＋24/24・handle9/9回収、通常転送0。Session／Logic／input／Graphと5PNGの9fileが前SDK結果と全byte一致|

両runtimeの日本語HUDはnative1920×1080で各5枚（近景、Score、右drag、距離移動、遠景）を取得した。通常readback／CPU画像転送0。renderer470/470、presenter23/23、handle9/9、native text272/272を回収するassertに成功した。診断画像のCPU転送は通常表示と分けて扱う。

両runtimeのSession6,542byte、Logic1,125byteと9個の`.texta`は全byte直接比較で一致した（[data比較](../artifacts/instant-game-text-20261019/data-comparison-v1.json)）。文字Texture hashはCPU両runtimeとも`6334ec1ed94644b819c2b9ef6ace9bd96dddfeb248e782bc5413daeb7f1427fc`。Cookの機械間同一性の保証にはしない。

全画像のruntime間差は近景2pixel／最大1階調、Score2／1、右drag15／26、移動2／94、遠景1／26、background boundary差0（[pixel比較](../artifacts/instant-game-text-20261019/image-comparison-v1.json)）。浮動小数点のscene評価／rasterizationの違いは原因候補で、特定済みとはしない。

両runtimeの実native近遠とcamera移動画像を閲覧し、日本語・16px／48px・折返し・RTLと半透明Panel、意図したclip、Scoreの更新を確認した。UIの位置と文字はcamera移動でも維持した。3Dは影なしのPrimitive校正sceneで、自然な接触陰影・写実・海の参考品質／60FPSを受理した証拠にはしない。

## 途中失敗と継続

最初のlibrary restoreはRIDなしでlock不一致、次のRID付きlibrary buildは非RID参照assemblyとずれ、VulkanがUiLayer未検出。restoreにRID、狭いlibrary buildにRIDなしを使って解消した。初回UI shaderのSPIR-V1.5は既存header guardで拒否され、1.3へcompileし直した。effects entry誤指定とshared GPU出力256pxの拒否も保持し、正しいeffectsMainと1920×1080で最終26条件を完了した。承認レビューの拒否はない。

再実行は`eng/verify-text-assets.ps1`、`eng/verify-text-ui.ps1`。全製品・source／shader hashと結果の集約は`eng/record-text-ui-completion.ps1`／[completion.json](../artifacts/instant-game-text-20261019/completion.json)。

次はG2のUI hit／Button／Focus／Anchorを汎用入力へ接続し、Font cacheとSDKへの配布を整え、Audio Assetへ進む。Textはsystem font・単一formatのmonochrome paragraphに限定。Web、private font file、rich text／IME、共通AssetCache、非同期frames in flight、Hot Reload、Deferred専用検証は残る。全49カテゴリの完了状態は引き続き[バックログ](instant-game-capability-roadmap.md)で管理する。
