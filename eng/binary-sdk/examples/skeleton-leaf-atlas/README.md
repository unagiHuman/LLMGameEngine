# Leaf atlas and cutout shadows

The Windows Vulkan Forward skeleton uses one mipmapped RGBA `DataTexture` for a leaf card and its shadow. The notch and hole show through to the ground in both passes. The leaf changes color with `vViewDirection`.

```powershell
& "$sdk/new-game.ps1" -Name LeafAtlas -OutputDirectory $game
$example = Join-Path $sdk 'examples/skeleton-leaf-atlas'
Copy-Item "$example/GameRules.cs" $game -Force
Copy-Item "$example/AuthorShaders" $game -Recurse
& "$sdk/build-game.ps1" -Project $game -OutputDirectory $product
& "$product/LeafAtlas.exe" --capture-view near "$captures/near.ppm" "$sdk/shaders" "$captures/run"
```

Use a new product folder and an existing capture folder. `wide` shows the whole scene. `move1` through `move4` move the camera roughly half a metre. `unshadowed` shows the near view with the sun's shadow disabled.

`PostModule` binds the same texture by name with `MaterialField`. `MaterialModule` uses `textureLod` with a constant LOD, so the two projections use the same mip and alpha cutoff. Use `texture(leafAtlas, atlasUv)` when each pass should choose a mip from its own raster footprint. Changing the view may change coverage if the discard expression itself uses a view-dependent value.

For a Three.js `alphaTest` or `customDepthMaterial` workflow, use `CompileLitMaterial` and put the cutout in `discard`. The same named GLSL material evaluates coverage from the light for shadow drawing. [Inputs and diagnostic examples](../../docs/render-diagnostics.md#shader_glsl_discard_shadow)
