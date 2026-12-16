# game-three

Edit `AuthorShaders/ThreeScene.cs` to change this scene. Its `Create()` method builds the scene and returns the renderer. Put scene helpers in additional `.cs` files under `AuthorShaders/` so development updates and the product Cook see them.

`new THREE.WebGLRenderer()` and `antialias = false` leave screen AA off. This template requests `antialias = true` for screen MSAA (normally 4×, falling back to 2× or 1×). Set `samples` on each `WebGLRenderTarget` independently, including the target passed to `EffectComposer`. To filter the image with FXAA, add `composer.addPass(new ShaderPass(PostShaders.FXAAShader))` before the output pass.

Register scene input in `Create()` with `THREE.window.addEventListener("keydown", e => ...)` or `renderer.domElement.addEventListener("wheel", (THREE.WheelEvent e) => ...)`. Pointer listeners take `THREE.PointerEvent`. Use the same delegate to remove a listener.

Space and R still trigger their usual host actions and also reach the scene. Choose other keys when you need an independent action.

Keep `ThreeSceneRules.cs` as generated. The standard host supplies input, Inspect, capture and development sessions. See the SDK's `docs/threejs-differences.md` for data limits and the default main depth prepass.

Start with the pinned SDK's `docs/threejs-differences.md` and use `find-api.ps1 -ThreeJs ShaderMaterial` to find the authoring API.

To review every view after an edit, run `dev-game.ps1 iterate -Project $game -SessionDirectory $session`. It starts the session if needed and produces the nine-view sheet and a difference image once there is a previous capture with the same layout. Use `-View 4` for a single view or `-Crop '4:800,400,320,180'` for a native-resolution crop.

Test the built product with `--input-replay input.json --out end.png --state-out end.json`. The replay sends input to the scene listeners and saves the final image and Inspect state. Use product replay and avoid synthesizing OS keyboard or mouse input. See the pinned SDK's `docs/window-input.md` for the file format.
