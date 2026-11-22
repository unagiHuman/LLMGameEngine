# GLSL ノイズの材質

公開済み SDK の game-skeleton に [MaterialModule.cs.txt](AuthorShaders/MaterialModule.cs.txt) と [PostModule.cs.txt](AuthorShaders/PostModule.cs.txt) をコピーします。Post はシーン色をそのまま渡します。ワールド座標の fbm を変形し、画面微分で模様の境界を滑らかにします。

```powershell
# $publication は共通 SDK の current.json のパス。
$sdk = (Get-Content -LiteralPath $publication -Raw | ConvertFrom-Json).sdk
& "$sdk/new-game.ps1" -Template game-skeleton -Name NoiseDemo -OutputDirectory $game
New-Item -ItemType Directory -Force "$game/AuthorShaders" | Out-Null
Copy-Item "$sdk/examples/glsl-noise-library/AuthorShaders/*.cs.txt" "$game/AuthorShaders/" -Force
& "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR
& "$sdk/build-game.ps1" -Project $game -Runtime NativeAOT
```

ゲーム用の短い新規パスを `$game` に設定してください。製品は Windows Vulkan で起動できます。ミップを持つテクスチャを使う場合は [数値テクスチャの宣言](../glsl-numeric-textures/README.md) を参考に、repeat の sampler を bind して `textureNoTile(detail, p)` を呼びます。[関数・型・値域](../../docs/glsl-noise-library.md)。
