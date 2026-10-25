# 制作基盤G1 — glTF core samplerとWindows Forward

2026-10-19。[49カテゴリの実装目標](instant-game-capability-roadmap.md)P0-01／04の続き。公開契約は[独立sampler](../spec/texture-independent-sampler-v1.md)、使用例は[SamplerSceneStarter](../examples/SamplerSceneStarter/README.md)。

## 実装

TextureSamplerでmin／mag／mip、U/V wrapを分離し、Mirrorを追加した。旧TextureFilter／TextureAddressとconstructor、従来のpixel／mip／hash／FTX2を維持する。独立設定はFTX3とRender Scene schema5へ保存する。

glTFの6 min×2 mag×3 S×3 Tをdefault opaque base-color bindingへ接続。Vulkanの個別sampler、version2 Material wrapper、hash・instance packing・Cook dependencyへ反映した。旧packageは従来SourceでLoadし、独立samplerの適用だけを理由付きで拒否する。

## 検証

最終receiptは`artifacts/instant-game-sampler-20261019/sampler-completion.json`。Source／runtimeの組合せと未確認を固定する。

|run|結果|
|---|---|
|[cpu-v3](../artifacts/instant-game-sampler-20261019/cpu-v3/report.json)|Windows CoreCLR、273条件passed、Build10.77秒、警告0error0|
|[native-v1](../artifacts/instant-game-sampler-20261019/native-v1/report.json)|同じ最終SourceでNativeAOT実exe、273条件passed|
|[vulkan-v2](../artifacts/instant-game-sampler-20261019/vulkan-v2/build.log)|Rendering／Vulkanの限定閉包、Build32.94秒・警告0error0。Silk.NET実行依存を含めた製品|
|[gpu-v3](../artifacts/instant-game-sampler-20261019/gpu-v3/capture/gpu.json)|108設定×拡大／縮小、12,096pixel照合、最大差2階調（上限3）。主Renderer native925/925回収・終了allocation0|
|[gpu-v3/imported](../artifacts/instant-game-sampler-20261019/gpu-v3/capture/imported/gpu.json)|Khronos BoxTexturedを実取込、近21,142／遠2,314pixel、近遠＋移動12枚、native61/61回収・終了allocation0|

273条件には以前の画像／glTF 44条件を含む。108設定の実取込とBinding、Texture payload／Scene Documentの往復、負のMirror座標・折返し・軸別wrap・独立min/mag・mip補間、不正enum／version tag拒否を確認した。追加した凍結旧Sceneは以前のCPU製品が出した4,652byteをそのまま使い、SHA256と全canonical byteが一致する。旧形式を新実装の期待値だけで作り直していない。

GPUの216設定Captureは、CPU explicit-LOD参照と固定の色処理に照合する数値fixtureであり、画質の合格探しではない。旧Materialへ独立samplerを渡した拒否後は旧RendererのRGBAが完全一致し、資源量も保持した。新Shaderでの旧設定は最大1階調以内を検査する。旧Shader検査用RendererもDispose後Live0を確認した。

外部モデルは[公式BoxTextured](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/BoxTextured)の原本。min9986／mag9729の組合せを以前は拒否していた。今回の[近景](../artifacts/instant-game-sampler-20261019/gpu-v3/capture/imported/near.png)・[遠景](../artifacts/instant-game-sampler-20261019/gpu-v3/capture/imported/far.png)・[移動中](../artifacts/instant-game-sampler-20261019/gpu-v3/capture/imported/travel-06.png)では、world階層の回転と全3面のロゴ、距離に応じた縮小表示を確認した。輪郭／texelにaliasが見える。Nearestの縮小指定や256pが原因候補で、比較による切分けは未実施。自然物・写実画質・接触Shadow・1080p／60FPSの証拠にはしない。光・露出・時刻・素材・History条件を固定し、Cameraだけを変更した14枚を保存した。

GPU例は新しいCook済みpackageを再利用するSource不要の実行経路で確認。engineのProjectReferenceはない。参照モデルの取得URL／SHAは`khronos-box-v2/download-receipt.jsonl`、attributionはREADME／SOURCEに残す。

## 途中失敗と制限

cpu-v1はtestがData textureをsRGB専用Reloadへ渡して拒否された。色空間を明示して修正し、cpu-v3／native-v1で通過した。gpu-v1はVulkan単体DLL製品にSilk.NET依存がなく、描画前に終了した。vulkan-v2で実行依存を揃えて再確認した。gpu-v2の6,480pixel検査から、縮小時もtexel中心以外を読む座標へ強めたgpu-v3を最終とする。失敗原本は保持する。公開モデル取得時のsandbox内DNS失敗は、承認済みの読取り・artifact保存で再取得した。

名前付きMaterial Texture／Color sampleの汎用補間、WebGPU、Console／Visual StateへのFTX3全経路、SDK同梱、一般map／alpha／double-sided／vertex colorは未完。対象外を黙って近似せず診断する。NativeAOTはCPU検証のみ。P0-01全体・G1全体・49カテゴリは完了扱いにしない。
