# Lit textures, fog and tone mapping

Create a game with `new-game.ps1 -Template game-three -Name ThreeLitTexture`.
Copy `AuthorShaders/ThreeScene.cs` into the game, along with `../three-texture/assets/checker.png` from the SDK examples at `assets/checker.png` in the game.
Build with `build-game.ps1 -Project <game> -OutputDirectory <new-output>`.

The ground uses an sRGB image repeated on both axes. The box and sphere cast directional shadows. Compare `NoToneMapping` with `ACESFilmicToneMapping`, and set `scene.fog` to `null` to see the scene without fog.
