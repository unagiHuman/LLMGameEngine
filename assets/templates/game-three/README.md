# game-three

Edit `AuthorShaders/ThreeScene.cs` to change this scene. Its `Create()` method builds the scene and returns the renderer. Put scene helpers in additional `.cs` files under `AuthorShaders/` so development updates and the product Cook see them.

`new THREE.WebGLRenderer()` and `antialias = false` leave screen AA off. This template requests `antialias = true` for screen MSAA (normally 4×, falling back to 2× or 1×). Set `samples` on each `WebGLRenderTarget` independently, including the target passed to `EffectComposer`. To filter the image with FXAA, add `composer.addPass(new ShaderPass(PostShaders.FXAAShader))` before the output pass.

Register scene input in `Create()` with `THREE.window.addEventListener("keydown", e => ...)` or `renderer.domElement.addEventListener("wheel", (THREE.WheelEvent e) => ...)`. Pointer listeners take `THREE.PointerEvent`. Use the same delegate to remove a listener.

Space and R still trigger their usual host actions and also reach the scene. Choose other keys when you need an independent action.

Keep `ThreeSceneRules.cs` as generated. The standard host supplies input, Inspect, capture and development sessions. See the SDK's `docs/threejs-differences.md` for data limits and the default main depth prepass.

## 毎フレームの確保と GC

`Vector3`、`Matrix4`、`Quaternion` は参照型です。作業用の入れ物はループの外で一度作り、`mesh.getWorldPosition(target)` のように渡します。計算には値型を使い、最後に `set` で戻せます。

```csharp
var target = new THREE.Vector3();
renderer.setAnimationLoop(ms =>
{
    mesh.getWorldPosition(target);
    marker.position.set(target.toNumerics() + System.Numerics.Vector3.UnitY);
    renderer.render(scene, camera);
});
```

`dev-game.ps1 status` と `stats -Json` の `authorAllocations` で、同期コールバック全体の B/回と、上記 3 型・Vector2・Vector4 の生成時に標本を取った呼び出し元（ファイル、行、型）を確認できます。1 標本に複数の呼び出し元が含まれ、回数はバイト比を表しません。最初の 30 回を除き、30 回平均が 2 区間連続で 4 KiB 以上なら `THREE_FRAME_ALLOCATION` を 1 回通知します。製品は標本を取らず、`--stats` の `GAME_GC callbackBytes` を `GAME_STATS frames` で割ると B/フレームが分かります。

製品の `--stats` にも場所を併記するには、同じ版の `dev-game.ps1 status -SessionDirectory <開発セッション>` の JSON を UTF-8 で保存し、そのパスを環境変数 `ENGINE_THREE_DEV_STATUS` に指定します。`GAME_GC_DEV_SITES` は指定した開発時の標本です。版は自動照合しません。

Start with the pinned SDK's `docs/threejs-differences.md` and use `find-api.ps1 -ThreeJs ShaderMaterial` to find the authoring API.

To review every view after an edit, run `dev-game.ps1 iterate -Project $game -SessionDirectory $session`. It starts the session if needed and produces the nine-view sheet and a difference image once there is a previous capture with the same layout. Use `-View 4` for a single view or `-Crop '4:800,400,320,180'` for a native-resolution crop.

Test the built product with `--input-replay input.json --out end.png --state-out end.json`. The replay sends input to the scene listeners and saves the final image and Inspect state. Use product replay and avoid synthesizing OS keyboard or mouse input. See the pinned SDK's `docs/window-input.md` for the file format.
