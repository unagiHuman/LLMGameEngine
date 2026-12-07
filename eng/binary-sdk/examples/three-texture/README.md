# Three.js style textures and color

Generate a Windows game with `new-game.ps1 -Template game-three -Name ThreeTexture`.
Copy this example's `AuthorShaders/ThreeScene.cs` and `assets/checker.png` into the game.
Build with `build-game.ps1 -Project <game> -OutputDirectory <new-output>`.

The ground uses an original 32×32 PNG marked as sRGB, tiled eight times per axis.
All three boxes write the same numeric RGB. From left to right they use no output chunk,
`colorspace_fragment`, and `tonemapping_fragment`. The ground uses both chunks.
Try `NoToneMapping` or `LinearSRGBColorSpace` in the renderer settings to see each conversion.

See [Three.js differences](../../docs/threejs-differences.md) for the Cook and sampler rules.
