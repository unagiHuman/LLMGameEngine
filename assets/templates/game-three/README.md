# game-three

Edit `AuthorShaders/ThreeScene.cs` to change this scene. Its `Create()` method builds the scene and returns the renderer. Put scene helpers in additional `.cs` files under `AuthorShaders/` so development updates and the product Cook see them.

Register scene input in `Create()` with `THREE.window.addEventListener("keydown", e => ...)` or `renderer.domElement.addEventListener("wheel", (THREE.WheelEvent e) => ...)`. Pointer listeners take `THREE.PointerEvent`. Use the same delegate to remove a listener.

Space and R still trigger their usual host actions and also reach the scene. Choose other keys when you need an independent action.

Keep `ThreeSceneRules.cs` as generated. The standard host supplies input, Inspect, capture and development sessions. See the SDK's `docs/threejs-differences.md` for data limits and the default main depth prepass.

Start with the pinned SDK's `docs/threejs-differences.md` and use `find-api.ps1 -ThreeJs ShaderMaterial` to find the authoring API.
