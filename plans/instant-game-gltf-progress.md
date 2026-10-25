# 制作基盤G1 — GLB／glTF・画像Cook・描画Binding

2026-10-18。[49カテゴリの実装目標](instant-game-capability-roadmap.md)の続き。[Scene Graph／Prefab](instant-game-g1-progress.md)を再利用し、`Engine.Assets`を追加した。公開契約は[取込・材質・診断](../spec/gltf-scene-import-v1.md)、独立例は[GltfSceneStarter](../examples/GltfSceneStarter/README.md)。

2026-10-19追記：初版のsampler制限は[core samplerのWindows接続](instant-game-sampler-progress.md)で拡張した。108設定・旧形式保持と、Khronos BoxTexturedの実GPUを確認。以下の2026-10-18 runは当時のSource／製品の証拠として保持し、新しい製品の結果へ付け替えない。

## 今回の実装

- glTF2 JSON／GLB2、外部／data URI／内蔵bufferとPNG／JPEG。Node階層・複数primitive／material・Mesh再利用・matrix／TRSを取込む。
- offset／stride、unsigned index、normalized属性、疎accessor、triangle strip／fan、Normal欠落時のflat生成。Geometry・画像・依存の所有とhash、参照・長さ・容量・循環の拒否。
- WICを使うWindows PNG／JPEG→所有RGBA8。既存Texture2DAssetとsRGB mipを再利用。COM・pin・native interfaceは呼出し内で解放する。
- core PBRの材質入力を保持。既定Forward adapterに対応しないmap／alpha／samplerは黙って消さず、対象と理由を返す。
- 共通`GltfRenderBinding`でMesh／Materialを一回登録して共有。独立Prefab階層の更新を既存Rendererへ同期し、不正更新・生成失敗で旧登録・Revisionを保持する。
- SourceのエンジンProjectReferenceを持たないDLL使用例。既存Vulkanと公開Cook済みMaterialを使い、実GPUの近景・遠景・Camera移動をCaptureする。

## 検証

最終の実行番号と製品は同artifact rootの`gltf-completion.json`へ記録する。途中の成功・失敗を最終Sourceへ付け替えない。

|最終run|確認結果|
|---|---|
|[gltf-check-v4](../artifacts/instant-game-g1-20261018/gltf-check-v4/report.json)|Windows CoreCLR、44条件passed、Build28.21秒・警告0error0|
|[gltf-native-v6](../artifacts/instant-game-g1-20261018/gltf-native-v6/report.json)|同じ最終SourceのWindows NativeAOT、44条件passed、native code生成と実exe実行。警告／errorなし|
|[gltf-gpu-v4](../artifacts/instant-game-g1-20261018/gltf-gpu-v4/capture/gpu.json)|独立DLL例、実GPU18Capture、近26908／遠6696pixelにObject ID、native73/73回収・終了allocation0、peak4467264bytes|

集約は[最終receipt](../artifacts/instant-game-g1-20261018/gltf-completion.json)。GPU例が参照した4つのCoreCLR DLLはCPU最終製品とhash一致、Vulkan DLLは既存runtime-v3とhash一致を確認した。近遠の[近景](../artifacts/instant-game-g1-20261018/gltf-gpu-v4/capture/near.png)／[遠景](../artifacts/instant-game-g1-20261018/gltf-gpu-v4/capture/far.png)と移動連番はこのrunへ保存する。GPU Pass時間は256p短期の各Captureの生値のみを残し、一般速度の改善値を主張しない。

Windows CoreCLRとNativeAOTのfocused CPU検証を実施。PNGは独立したRGBA期待と完全一致、JPEGはPillowで作った既知RGB画像と照合する。GLB／glTFのGeometryと画像の一致、階層、疎accessor、材質参照、同一Assetの再生成、共有資源、拒否後の旧状態、既存Render Scene Documentへの保存復元を対象にする。

GPUはWindows CoreCLR／Vulkanのnative 256×256。実GLBから2 Mesh／2 Material／4instanceを作り、同じ素材・露出・照明・Historyなしで近／遠を描画する。Camera移動16frameでは既存階層のYawも少量更新する。実GPU attachment由来のRGBA／Depth／Object IDを取得し、PNG・Scene hash・view・GPU Pass時間・資源回収を記録する。全ての画像は実描画で、生成画像による再現ではない。

観察では、二枚の矩形・二つの三角形材質・4色の低解像度textureが近遠で保持され、Camera移動と階層更新でも欠落・非有限値は見られなかった。素材自体がflatな校正用形状であり、自然物の参考画質や完成ゲームの品質を示すものではない。256pの短期GPU値を1080p・安定60FPSの認証にしない。

## 使用製品と途中結果

Assets／Gameplay／Rendering／Coreは今回の対象project閉包をCoreCLRでBuildする。Vulkan／Silk.NETと固定Shaderは`artifacts/render-foundation-api-20261016/runtime-v3`／`fixed-shaders`を再利用する。VulkanのEngineBuildは行わない。新しいAsset DLLの追加と既存Rendererでの使用を確認し、全rootの未コミット変更の受入にはしない。

- 初回テスト例は存在しないRenderSceneDocument.FromJsonとJsonArrayのgeneric overloadでCompileに失敗。既存公開ParseとAOT対応overloadへ修正した。
- 最初のGPU例は旧固定UNORM Shaderでlinear textureを使い、`TEXTURE_LINEAR_REQUIRES_SRGB_SHADER`で拒否された。公開sRGB MaterialShaderPackageのCook／Loadへ接続した。v2の近景は構図右端の余裕が小さかったため、v3で視点中心を調整した。
- NativeAOTは最初に環境内のcmd探索・制限環境のtask host起動で失敗した。通常Windows環境で対象だけをBuildした際の不足した固定Windows SDKのlink pathも、既存projectと同じ宣言へ修正した。`gltf-native-v1〜v3`の失敗を保持し、v4／v5はその工程の成功として保持する。

## 残務と次の作業

P0-01は**静的取込・描画の限定対応**。一般glTFの全材質／sampler／attribute／圧縮・必須拡張・rig／clipは完了していない。P0-04はPNG／JPEG部分、P0-05はRender Binding部分を実装した状態。Physics／Gameplayの自動Binding、配布SDKへの同梱、Browserでの実行、一般Game Hostは残る。

次はG1のPrimitive Factory、sampler／標準材質の不足解消、階層・ECS・Physicsの共通Binding、SDK接続を進める。画像以外のAsset CookはG2へ接続する。既存のECS／Physics／Rendererを新しく作り直さない。
