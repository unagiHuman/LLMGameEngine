# WebGPU GBuffer raster の統合

2026-10-11。共有 `StandardHalfWithSurfaceUvAndDeformation` の全精度 UV／前成功 World と Material の Surface guard を保持し、WebGPU の物理描画を減らす。Windows CoreCLR／Vulkan、共有 layout／Plan hash、32 byte vertex と別16 byte前World stream、Motion／History／Layer の制作 API は変更しない。

| device の契約 | 物理描画 | 主出力／補助出力 | 追加 private Depth |
|---|---|---|---|
| 52 byte/sample 以上、6 attachments 以上、owned full artifact | 同じ三角形で一回 | Half3面＋RG32F UV＋RGBA32F前World＋R32UI Identity、52 byte | なし |
| 32 byte/sample、owned auxiliary artifact | 主＋補助の二回 | 主28 byte、補助RG32F UV＋RGBA32F前Worldの24 byte | 一面 |
| 旧 publication の split ABI | 従来の三回 | 主28 byte、UV8 byte、前World16 byte | 二面 |

UV-only の共有 `StandardHalfWithSurfaceUv` は、owned full artifact と36 byte/sample／5 attachments が揃えば一回、その他は従来の二回。追加精度をHalfへ落とさず、原本の `RenderGBufferLayout.Standard` や任意layoutを新たに受理しない。

adapter の上限と `requestDevice` 後の device の上限を区別する。runtime は device.limits と publication に実在する artifact で選択し、方式を `publicationBudget.rasterModes` へ記録する。上限を要求していない device では補助経路を使う。上限 request は adapter の能力内で明示する。[Chrome公式の上限要求例](https://developer.chrome.com/blog/new-in-webgpu-120)も参照。

補助の entry は `fragmentGBufferAuxiliaryMain`。共有の完全な `fragmentGBufferMain` を一回評価し、finite／Half域／Normal guard と derivative 評価を終えてから主 Identity を照合する。output location0 はfloat2 UV、location1はfloat4前World／exact flag。主と同じ triangle／draw順を private Depth clear1／write／strict less で replayする。主Depthのequal読取りへの置換は、同一IDのcoplanar triangleの勝者を変えるため行わない。

full entry は共有 `fragmentGBufferMain` のまま全 plane と Identity を同じfragmentから書く。Material field、Texture、Shadow の bindingと guard を共有する。UVはmaterial UV、前Worldは現在三角形のperspective補間であり、UVをMotion identityに使わない。cold／失敗／再試行の基準形状とHistory commitを変更しない。

Cook metadata は既定 `defaultFullArtifact` と各Materialの `fullArtifact` を所有し、source ABIは `engine-webgpu-gbuffer-full-raster-v1`＋layout hash＋Material ABI。変形layoutの補助方式は `rasterAbi: engine-webgpu-gbuffer-auxiliary-layout-v1`、`defaultAuxiliaryArtifact`／各Materialの `auxiliaryArtifact`、source ABI `engine-webgpu-gbuffer-auxiliary-raster-v1`。UV／deformation compute readerは従来のまま。旧split metadataの読み込みと実行を維持し、方式の混在、部分的full artifact、違うMRT shape／Identity binding／source ABIはallocation前に拒否する。

選択Layerも所有layout／productsで個別に方式を選ぶ。継承Layerは主の方式を継承し、plane／UV／前World／必要なDepthは私有する。別のStandardHalf Layerへ主のfull／補助artifactを持ち込まない。

1080pで旧三回に対し、補助二回はDepth一面8,294,400 byte、一回fullは二面16,588,800 byteを省く。Scene／Surfaceの再描画をそれぞれ一回／二回省くが、GPU時間の改善率は実測する。Color／History bufferの寿命や上限は変えず、preflightと実ownerの計上を選択方式に合わせる。これは論理所有量であり、実VRAM測定ではない。

限定確認：

```powershell
node eng/verify-webgpu-gbuffer-raster-paths.mjs <authoring.manifest.json>
node eng/verify-webgpu-gbuffer-projection.mjs <authoring.manifest.json>
node eng/verify-webgpu-publication-preflight.mjs <manifest> <scene> 1920 1080 32 4
node eng/verify-webgpu-publication-preflight.mjs <manifest> <scene> 1920 1080 52 6
```

前二つはCPU／fake-deviceと実WGSL artifactの確認で、GPU実行ではない。実Browserではdevice32／52の両方式、全shader／pipeline、moving CameraとCPU／GPU変形、Layerとcoplanar同一ID、finite GPU拒否後のaccepted History／Motion保持と同proposal retry、dispose0を確認する。性能は同じadapter／Scene／clock／解像度のbaselineと比較し、異なるGPUの差と混ぜない。
