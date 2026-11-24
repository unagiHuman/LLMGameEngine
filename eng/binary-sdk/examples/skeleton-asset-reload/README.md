# Skeleton studio

This Windows game uses a Radiance HDR for lighting and background, a standard metallic-roughness map, a GLB model, and a named lit GLSL material that samples the current scene environment. The asset writer generates the studio files locally.

```powershell
$game = Join-Path $PWD 'AssetStudio'
$example = Join-Path $sdk 'examples/skeleton-asset-reload'
& "$sdk/new-game.ps1" -Name AssetStudio -Template game-skeleton -OutputDirectory $game
Copy-Item "$example/GameRules.cs" $game -Force
Copy-Item "$example/AuthorShaders" $game -Recurse
& "$example/write-assets.ps1" -Game $game
$session = Join-Path $PWD 'AssetStudio-session'
& "$sdk/dev-game.ps1" start -Project $game -SessionDirectory $session
& "$example/write-assets.ps1" -Game $game -Only Image -Variant 1
& "$sdk/dev-game.ps1" update -SessionDirectory $session -Capture (Join-Path $PWD 'studio-image.ppm')
& "$sdk/dev-game.ps1" stop -SessionDirectory $session
```

Use `-Watch` on `start` for automatic updates and captures, or save another variant of `Model` or `Hdr` and call `update` again with a new capture path. Use `-View near` for a closer camera. Keep the game and session directories shallow on Windows. To try a skinned clip, use a compatible GLB under the same name, adjust the placement for its scale, and hold Space to advance the absolute sample time. R resets it.

`GameRules.Describe` declares material values and the current lighting and background every frame. Omit either environment assignment for a frame to clear it. `MaterialModule` declares the named program and its GLSL. The material ID `litBands` selects the program. The module pair selects HDR Forward. For standard materials and an environment without modules, write `hdr-forward` to `skeleton-render-profile.txt` in the game root.

Build the same game with `build-game.ps1 -Project $game -Runtime CoreCLR` or `-Runtime NativeAOT`. The built game reads the same asset paths from its product directory. `release-game.ps1` packages the assets and runtime shaders for standalone delivery.
