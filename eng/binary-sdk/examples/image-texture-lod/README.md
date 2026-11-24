# 画像テクスチャの LOD と異方性

公開済み SDK の `new-game.ps1 -Template game-skeleton` で作ったゲームに [Program.cs](Program.cs) をコピーし、同じ SDK の `build-game.ps1` でビルドします。製品に SDK のパスと新しい出力ディレクトリを渡すと、Windows Forward の実 GPU で地面を撮影します。

GLSL の `texture()` と `texture2D()`、C# の `ShaderGraphBuilder.SampleImage` は、材質フラグメントで mip 付き画像の画面上の微分から LOD を選びます。`textureLod` と `ShaderGraphBuilder.Sample` は段を明示します。`TextureMipFilter.None` は mip を生成せず、読み取りは LOD 0 です。

`TextureSampler.Anisotropy` は 1〜16 で、既定は 1 です。選んだ実デバイスの上限を `RenderDeviceCapabilities.MaxTextureAnisotropy` で取得できます。上限を超えた候補は `TEXTURE_ANISOTROPY_DEVICE_LIMIT` を返します。異方性とフラグメントの暗黙 mip を使う例の対象は Windows Forward です。
