# 独立Texture sampler v1

2026-10-19。[制作基盤G1](../plans/instant-game-capability-roadmap.md)のglTF base-color描画を拡張する。

## 公開データ

`TextureSampler`はMinFilter／MagFilter（Nearest・Linear）、MipFilter（None・Nearest・Linear）、WrapU／WrapV（Clamp・Repeat・MirroredRepeat）を独立に保持する。新しい`Texture2DAsset(width,height,rgba,colorSpace,sampler)`と`ImageAsset.ToTexture(sampler,...)`から指定する。画像の所有・1〜1024のextent・従来の容量上限は維持する。MipFilterがNoneならbase levelだけ、それ以外は既存のlinear-light mip生成を使う。1×1画像は効果のないMipFilterをNoneへ正規化する。

旧constructorとTextureFilter／TextureAddressのenum値は変更しない。従来の設定は同じpixel／mip byte・content hashを保つ。`HasLegacySampler`と`Sampler.TryGetLegacy`で旧形式へ写せるかを照合できる。独立設定を旧`Filter`／`Address`へ写せない場合は`TEXTURE_SAMPLER_DESCRIPTOR_REQUIRED`を返し、部分的な近似をしない。

`GltfTextureSampling.Sampler`はglTFのcore min 6種×mag 2種×S/T各3種を対応させる。`GltfRenderBinding`のopaque base-color adapterで使い、元Imageのalphaとsampler入力は保持する。表示用opaque Textureでのみalphaを無視する。

`Texture2DAsset.Sample(uv,lod)`は独立したCPU参照。LOD≤0はMagFilter、LOD>0はMinFilterを選んでからmip範囲をclampする。MipFilter Noneはbaseだけを読む。軸別のwrapと負の反復座標、Mirrorの折返しでedge texelが連続する補間を扱う。GPUの微分LODやhardware補間の重み量子化をCPUから推測した保証にはしない。

## 保存形式

旧設定は従来どおりFTX2。独立設定の`ForwardTexturePayload.Encode`はFTX3を返し、Decodeは両方を受ける。little-endian headerはmagic 4byte＋Int32×8で、順にwidth／height／colorSpace／min／mag／mip／wrapU／wrapV。offset36から所有RGBA8が続き、mipは設定から再生成する。content hashは独立設定用のversion3 headerと実mip byteに結び付く。旧version2 hashの計算は維持する。

`ForwardReloadPayload.Validate`と`ForwardTexturePayload.Apply`はencodingVersion3を認識し、tagとmagicの不一致・不正enumを拒否する。これはRendering側の候補検査・適用であり、Console／Visual State／SDK Hostの全保存経路がFTX3へ統合済みという意味ではない。

`RenderSceneDocument`は独立samplerを含む場合だけschema5を出力する。Texture内の旧filter／addressの代わりにsampler objectを保存する。schema1〜4と旧canonical byte／hashは維持する。named MaterialのTextureもデータとして保持できるが、下記の実行対象制限は別に検査する。

## Windows Forward

Vulkanへmin／mag／mipとU/V addressを個別に渡す。非mipのMaxLodには0.25を使い、異なるmin／magで縮小時にmag側へ固定されることを避ける。必要なlinear format capabilityはmin／mag／mipの全てから検査する。

既定Material wrapperにはversion2のbase-map sampling経路を追加した。従来の0／1 uniform codeでは既存のfloat補間を使い、独立設定ではsRGB textureのhardware samplerを使う。instance uniformの160byte配置は維持し、追加stateは既存のfilter／address laneに符号化する。

新しいCook製品は`MaterialShaderManifest.TextureSamplingVersion=2`をSource hash／CacheKeyへ含める。`SupportsIndependentBaseSampler`で選択できる。旧manifestの省略値0は従来Sourceで検証する。旧Shaderへ独立samplerを渡すと`TEXTURE_SAMPLER_SHADER_VERSION`で拒否し、旧描画・資源を維持する。単に新しいmetadataを付けた古いSPIR-Vを受け入れない。

linear samplingには従来どおりsRGB対応MaterialShaderPackageが必要。旧固定UNORM Shaderのlinear拒否は維持する。非linear設定のhardware wrapだけは固定Shaderでも扱える。

## 未接続の経路

この段階で実GPUまで確認したのはWindows CoreCLR／Vulkanのdefault base map。名前付きMaterial Texture／Color sampleの汎用補間とWebGPU packetは独立samplerへ未接続。`TARGET_BOUND_TEXTURE_SAMPLER_UNSUPPORTED`／`MATERIAL_BOUND_TEXTURE_SAMPLER_UNSUPPORTED`、Webでは`TARGET_TEXTURE_SAMPLER_UNSUPPORTED`等で拒否する。GPU-readyの代わりにデータ保存の成功を使わない。

normal／metallic-roughness／occlusion／emissive map、alpha／double-sided／vertex color、Console全保存経路、SDK同梱、Web、NativeAOT GPUは残る。全glTF materialや49カテゴリの完了ではない。

## 基準と証拠

対応値は[Khronos glTF sampler schema](https://raw.githubusercontent.com/KhronosGroup/glTF/main/specification/2.0/schema/sampler.schema.json)、非mipのLOD clampは[VkSamplerCreateInfoのOpenGL対応説明](https://docs.vulkan.org/refpages/latest/refpages/source/VkSamplerCreateInfo.html)、min／magの選択は[Vulkan Texel Filtering](https://docs.vulkan.org/spec/latest/chapters/textures.html#textures-texel-filtering)に従う。

実Source・製品・CPU／GPU結果・画像は[進捗](../plans/instant-game-sampler-progress.md)と[独立DLL例](../examples/SamplerSceneStarter/README.md)へ記録する。
