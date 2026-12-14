# Quickstart

## Start with game-three

First write the same scene and draw calls in the same order as you would in Three.js. Edit `AuthorShaders/ThreeScene.cs`. Keep the generated `THREE.IScene` class and return the renderer from `Create()`.

| JavaScript | C# in game-three |
| --- | --- |
| `import * as THREE from 'three'` | `using THREE = Engine.Three.THREE;` |
| `const scene = new THREE.Scene()` | `var scene = new THREE.Scene();` |
| `uniforms: { t: { value: 0 } }` | `uniforms = new() { ["t"] = new(0f) }` |
| `mat.uniforms.t.value = time` | `mat.uniforms["t"].value = time;` |
| `renderer.setAnimationLoop(() => renderer.render(scene, camera))` | `renderer.setAnimationLoop(() => renderer.render(scene, camera));` |

- In `Create()`, construct materials, textures, targets and passes. Cook fixes the GLSL, uniform types, texture layouts and draw dependencies from the first frame. Include each intended pass on that frame.
- In the loop, move objects and cameras, update numeric uniform values, and mark edited data and instance attributes with `needsUpdate = true`. For feedback, keep the same target pair and swap their roles. Rebuild after changing the pass order or shader interface.

For realistic water, start with [flow, previous-frame foam and depth compositing](docs/threejs-differences.md#river-water). [Skeleton stream techniques](examples/skeleton-stream-techniques/README.md) combines all three with reflections, caustics and light shafts. [three-river-foam](examples/three-river-foam/README.md) and [three-targets](examples/three-targets/README.md) demonstrate APIs. Their colors and shapes are not a look reference.

Use PowerShell 7. Point `$sdk` at the extracted SDK directory. Save a C# or GLSL edit and run `dev-game.ps1 iterate` to apply it and capture a sheet from the running game.

## Review loop

- While you adjust the look, capture only the view you are changing, for example `iterate -View 4`. Open its full-resolution PNG, or a `-Crop '4:x,y,w,h'` crop at 100%. The nine-view sheet is reduced and hides patterns one or two pixels wide.
- Use `iterate` without `-View` for an overall check after a group of edits.
- Make each change as a small, targeted replacement. Do not rewrite a whole file. Then each turn of the loop applies and captures in seconds.
- Compare the image with what the subject looks like in reality: color, shape, edges and transparency. Fix the largest visible difference first.
- Build the product, NativeAOT and `--stats` measurements once, at delivery.

Find a Three.js name with `& "$sdk/find-api.ps1" -ThreeJs Reflector`, or a technique with `& "$sdk/find-api.ps1" -Query 'foam advection'`. See [examples by purpose](docs/examples-by-purpose.md).

Porting a Three.js scene? Start with [geometry and instancing](docs/threejs-differences.md#geometry-and-instancing), [shader materials](docs/threejs-differences.md#shadermaterial-and-uniforms), [depth targets](docs/threejs-differences.md#render-targets-and-light-depth), [fullscreen passes](docs/threejs-differences.md#fullscreen-passes-and-feedback) or [input events](docs/threejs-differences.md#keyboard-and-pointer-events).

~~~powershell
& "$sdk/new-game.ps1" -Template game-three -Name MyGame
Set-Location MyGame
$sdk = [IO.Path]::GetFullPath((Get-Content ./sdk-path.txt -Raw).Trim(), $PWD.Path)
# Choose a new directory outside the game and SDK for this session.
$session = [IO.Path]::GetFullPath('../MyGame-dev-session', $PWD.Path)
# Save edits in GameRules.cs or AuthorShaders, then repeat this command after each edit.
& "$sdk/dev-game.ps1" iterate -Project $PWD.Path -SessionDirectory $session -FixedTick 0
& "$sdk/dev-game.ps1" stats 5 -SessionDirectory $session
& "$sdk/dev-game.ps1" status -SessionDirectory $session
& "$sdk/dev-game.ps1" stop -SessionDirectory $session
~~~

For the lower-level `game-skeleton` template, use `-Template game-skeleton` (optionally `-Physics`). Register the scene in `GameRules.SetupScene` and update the camera, shader values and changed transforms in `UpdateScene`. See the [retained instance example](examples/retained-instances/README.md#static-instances-in-the-game-skeleton) and [retained scene guide](docs/retained-scene.md).

Read `SceneDraw.CaptureView` to choose a camera preset. Open the review's original-size crops at 100% and use `overview.png` to locate them in the full frame. Add `-CaptureTicks '0..3'` and run `capture-image.ps1 diff` on consecutive frames to find flicker. See [Inspect captures](docs/fast-edit-and-delivery.md#inspect-captures).

Use `dev-game.ps1 stats` in the same window to check mean and p95 frame times. Pause the session before a separate product measurement, then resume it. See [Measure development frame cost](docs/fast-edit-and-delivery.md#measure-development-frame-cost).

StateData is saved automatically, including nested properties and fields. Keep serializable state in that type. F5/F9 save/restore; WASD/arrows, Space, R and pointer are inputs to your rules. Existing templates remain available through -Template.

## Verify a product and prepare delivery

Resolve the SDK pinned by the game, then build and smoke-test the product.

~~~powershell
$locator = Get-Item -LiteralPath 'C:/absolute/path/to/MyGame/sdk-path.txt'
$sdk = [IO.Path]::GetFullPath(([IO.File]::ReadAllText($locator.FullName)).Trim(), $locator.DirectoryName)
$game = $locator.DirectoryName
& "$sdk/build-game.ps1" -Project $game
& "$sdk/run-game.ps1" -Project $game -Smoke -Frames 120
~~~

The wrappers select fixed .NET 10.0.403. Build prints a new product directory; use -ProductDirectory to run it again after validation. For NativeAOT delivery, use `release-game.ps1` (requires Visual Studio C++ tools). Keep the manifest/hash binding; the locator discovers it.

For a product input check, launch the built executable with `--input-replay input.json --out end.png --state-out end.json`. The product replays keyboard and mouse events in a hidden window and writes the final image and `GameRules.Inspect` state. Use this path for input tests and avoid synthesizing OS keyboard or mouse input. See [product input replay](docs/window-input.md#product-input-replay).

If a workspace supplies a formal self-check, see [workspace self-check](docs/evaluation-workspace.md).

## Evaluation and distribution launch options

| Requirement | Windows game-skeleton product |
| --- | --- |
| Choose a named camera | `--view 1` selects a name declared by `ISkeletonProductOptions.ViewNames`. Read it in `SceneDraw.CaptureView`. |
| Save a still or motion frame | `--view 1 --capture 5 --frames 2 --out still.png` draws from tick 0, advances History and skips the host HUD. |
| Test keyboard and mouse | `--input-replay input.json --out end.png --state-out end.json` replays the test inside the product and saves the result. |
| Set window and image dimensions | `--width 1280 --height 720` sets the window and its output pixels at launch. |
| Measure the running product | `--view 1 --stats` measures 30 seconds after the first Present and warmup, and prints mean, p95, present mode and peak pending frames. |

Run these commands on the built executable. It finds `shaders` beside the executable and creates a fresh run directory beside the product directory. See the [launch contract and scene clock](docs/fast-edit-and-delivery.md#evaluation-and-distribution-launch-options).

## Find your next step

- **Iterate:** use `dev-game.ps1` for local `game-skeleton` C# edits; eligible changes run in process and other supported changes exchange the process while transferring state. `browser-surface` supports Shader authoring Reload and local `-ShaderIteration` Cook; [setup and limits](docs/fast-edit-and-delivery.md).
- **Render faster:** keep fixed scene data in `SetupScene`, then measure with `dev-game.ps1 stats`. See [where to start](docs/render-performance.md#where-to-start) or run `find-api.ps1 -Query 'draw calls'`.
- **Compose visuals:** discover water, shadow, tone mapping, FXAA, atmosphere, clouds and all distributed samples in [examples by purpose](docs/examples-by-purpose.md). Visual quality is not certified by an example.
- **Investigate errors:** use `find-api.ps1 -Code` with a complete indexed diagnostic code; if it has no match, search the related type or guide. See [API discovery](docs/getting-started.md#public-api-entry-points).
- **Trace shader NaN:** the GLSL skeleton normally checks only final output. A development session automatically re-checks a material that produces a non-finite value. Run `find-api.ps1 -Query "NaN"`.
- **Deliver:** game-owned adapters and a matching receipt are required after NativeAOT Build; see the [distribution checklist](docs/distribution-checklist.md).

Minimal public building blocks:

| Purpose | Types |
| --- | --- |
| Scene / geometry | Engine.Gameplay.SceneGraph; Engine.Rendering.RenderSceneBuilder; Engine.Assets.PrimitiveFactory |
| Camera | Engine.Rendering.ForwardCamera; Engine.Gameplay.Scene.CameraRigController |
| Input / window | Engine.Gameplay.InputActionMap; Engine.Gameplay.InputActionBinding; Engine.Platform.Windows.GameWindow |
| UI / text | Engine.Gameplay.Scene.UiDocument; Engine.Assets.WindowsTextRasterizer; Engine.Assets.TextCookOptions |
| Physics | Engine.Physics.RigidDynamicsWorld; Engine.Physics.RigidGeometry; Engine.Physics.PhysicsPreview |
| Save / inspection | Engine.Gameplay.GameFormat; your game's same accepted state and explicit checkpoints |
| Capture | Engine.Rendering.Vulkan.ForwardRenderer; Engine.Rendering.ForwardFrameInput |

Get exact signatures, defaults, diagnostics and relevant examples only when needed:

~~~powershell
& "$sdk/find-api.ps1" -Type Engine.Rendering.UiCanvas
& "$sdk/find-api.ps1" -Type Engine.Gameplay.Scene.UiDocument -Member AddImage
& "$sdk/find-api.ps1" -Code SHAPE_DIMENSIONS
~~~

Keep Code and full Message/advice. Validate candidates before adoption and retain old state on failure. GPU output and float presentation never update authoritative simulation directly. No silent clamping or limit changes.

[Getting started](docs/getting-started.md) · [Complete generic setup](docs/api-authoring.md) · [Physics preview](docs/physics-preview.md) · [Text / input preflight](docs/text-input-preflight.md) · [Run receipts](docs/run-receipts.md)

Daily edit/capture, exact Cook-generation reuse, reload prerequisites and full delivery checks: see [Fast edit and full delivery](docs/fast-edit-and-delivery.md). Daily Build/check results are not release receipts. Scene budgets: [device-budget example](examples/device-budget/README.md).

## Reload assets in a Windows game-skeleton

Generate a fresh skeleton and put PNG/JPEG, glTF/GLB and Radiance HDR files under `assets/`. Register their uses in `GameRules.SetupScene` through `draw.Assets.Image`, `draw.Gltf` and `draw.Assets.Hdr`. Use `dev-game.ps1 update` or start the session with `-Watch` to show asset-only saves in the same window and process. Products copy the assets automatically.

Set `draw.Environment` and `draw.EnvironmentBackground` in `SetupScene` and change them in `UpdateScene` when the lighting or background changes. The author shader modules already select HDR Forward. Without modules, put `hdr-forward` in `skeleton-render-profile.txt` at the game root. See [development session details](docs/fast-edit-and-delivery.md#reload-assets-in-a-windows-skeleton) and [the generated studio example](examples/skeleton-asset-reload/README.md).
