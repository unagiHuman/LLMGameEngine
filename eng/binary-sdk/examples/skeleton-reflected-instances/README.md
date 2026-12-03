# Planar reflection with instance color and named streams

Four tinted posts use one mesh and material. The named `lift` stream stretches each post by a different amount. Both the main view and the planar reflector draw the same four retained instances. The mirror's layer excludes the mirror from the reflection.

~~~powershell
& "$sdk/new-game.ps1" -Name ReflectionPosts -OutputDirectory $game
$example = Join-Path $sdk 'examples/skeleton-reflected-instances'
Copy-Item "$example/GameRules.cs" $game -Force
Copy-Item "$example/skeleton-render-profile.txt" $game -Force
New-Item -ItemType Directory "$game/AuthorShaders" -Force
Copy-Item "$example/AuthorShaders/MaterialModule.cs.txt" "$game/AuthorShaders"
& "$sdk/build-game.ps1" -Project $game -OutputDirectory $product
& "$product/ReflectionPosts.exe" --capture 0 --out "$captures/wide.png"
~~~

Choose new directories for `$game` and `$product`, and an existing directory for `$captures`. To inspect the closer camera, use the legacy capture entry `--capture-view near` with a PPM path, the product's shader directory and a new run directory.

`RetainedInstanceSet` takes linear RGB tints and a typed `ForwardAttribute` for each declared row. Bind the stream in the vertex program with `BindInstanceAttribute` and read the tint through the material's `factor`. `RenderPlanarReflector.TextureProjection` projects the world position into the reflected color attachment.

Windows HDR Forward also shares the same material inputs with compatible cube cameras, offscreen 2D views and output viewports. If a view cannot run a material's required transparent pass, the diagnostic identifies the selected instance. Put main-view refractors on a layer outside the reflection mask.

Use `find-api.ps1 -Query 'planar reflection'`, `-Query 'reflector'`, or `-Query 'instance color'`.
