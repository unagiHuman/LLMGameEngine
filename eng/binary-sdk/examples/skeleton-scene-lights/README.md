# 骨組みの太陽と切り抜き影

標準の `game-skeleton` の地面は `CompileLitMaterial`、岩は `CompileLitPhysicalMaterial`、葉は `discard` を使います。葉の穴は色と太陽の PCF 影の両方に現れます。半球光、点光源とスポットも同じ `Describe` で宣言します。

~~~powershell
& "$sdk/new-game.ps1" -Name SceneSun -OutputDirectory $game
$example = Join-Path $sdk 'examples/skeleton-scene-lights'
Copy-Item "$example/GameRules.cs" $game -Force
New-Item -ItemType Directory "$game/AuthorShaders" -Force
Copy-Item "$example/AuthorShaders/*.txt" "$game/AuthorShaders" -Force
& "$sdk/build-game.ps1" -Project $game -OutputDirectory $product
& "$product/SceneSun.exe" --capture-view near "$captures/near.ppm" "$sdk/shaders" "$captures/run"
~~~

`$product` は新規のパス、`$captures` は作成済みのフォルダを指定します。`wide` は全景、`near` は葉と地面の近景、`move1`〜`move4` は短いカメラ移動です。`standard` は `wide` と同じ値の標準材質で地面と岩を描きます。`unshadowed` は近景で太陽の影を外します。`empty` は影の中心を場面から外し、`FORWARD_DIRECTIONAL_SHADOW_EMPTY` 警告を出します。

`dev-game.ps1` で開発セッションを開き、`MaterialModule.cs.txt` を保存して shader tier で更新できます。CoreCLR の `build-game.ps1` と NativeAOT の `release-game.ps1` でも同じ材質宣言を Cook します。

影の範囲・clip 座標・texel の設定は [Forward の場面光](../forward-scene-lights/README.md) を参照してください。
The leaf uses the same named GLSL material for color and shadow. The generated binary skeleton cooks its coverage and vertex position for the depth pass. See [shadow proxy LOD](../shadow-proxy-lod/README.md) for sampling modes and cascade layers.
