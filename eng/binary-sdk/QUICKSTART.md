# Quickstart

## Deliver

1. Check the visuals in the development session as you edit. Skip product builds during iteration.
2. When the visuals are ready, close the development window and run `-Deliver` once.
3. Read the GPU times and FPS on the first line. If the game is too slow, return to development.

From a Windows game folder with its pinned SDK, .NET SDK 10.0.403 and the Visual Studio C++ tools, run this in PowerShell 7.

~~~powershell
$sdk = (Get-Content ./sdk-path.txt -Raw).Trim()
& "$sdk/release-game.ps1" -Project . -Deliver deliverables
~~~

The command builds or reuses NativeAOT, checks every product file and runs the staged product once for 30 seconds of stats on view 1. That run also checks startup. Success replaces the delivery, including `product/<game>.exe`, `summary.txt` and `stats.txt`. A failed run leaves the previous delivery intact.

Use `-Stats 0` for a short launch capture only or `-LaunchCheck` to add that capture to timing. Add `-Views '1..9'` for development images, `-ProductCaptures` with views for product images, `-FullCheck` for full validation or `-Zip` for a local archive. Formal distribution uses `-OutputDirectory <new-folder>` with full validation and ZIP checks. See [capture times and reuse](docs/fast-edit-and-delivery.md#deliver) and the [distribution checklist](docs/distribution-checklist.md).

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

In PowerShell 7, set `$sdk` to the extracted SDK directory. After each C# or GLSL edit, run `dev-game.ps1 iterate`.

## What iterate shows

- `iterate -View 4` or `iterate -Views '3,2'` prints one full-resolution PNG path per view in the requested order. The default views are `1..9`.
- Each line ends with `(first capture)`, `(unchanged)` or a count such as `(changed 12345 px)`.
- `-Sheet` adds a grid and a diff when a matching sheet exists. `-BeforeAfter` adds the most changed area before and after at 1:1. `-Crop '4:x,y,w,h'` adds a specific rectangle from view 4.
- `-Review` adds detailed per-view reviews. `-NoReview` skips them, the default for `iterate`.

In a Windows game-three session, `dev-game.ps1 inspect -SessionDirectory $session -Pixel '480,270' -View 1` returns a summary and JSON with the main draw, depth, world position, visible bounds and later fullscreen passes. [Pixel coordinates and scope](docs/fast-edit-and-delivery.md#inspect-a-pixel).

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

Read `SceneDraw.CaptureView` to choose a camera preset. For flicker, add `-CaptureTicks '0..3'` and run `capture-image.ps1 diff` on consecutive frames. See [Inspect captures](docs/fast-edit-and-delivery.md#inspect-captures).

Use `dev-game.ps1 stats` in the same window to check mean and p95 frame times. Pause the session before a separate product measurement, then resume it. See [Measure development frame cost](docs/fast-edit-and-delivery.md#measure-development-frame-cost).

StateData is saved automatically, including nested properties and fields. Keep serializable state in that type. F5/F9 save/restore; WASD/arrows, Space, R and pointer are inputs to your rules. Existing templates remain available through -Template.

For a product input check, launch the built executable with `--input-replay input.json --out end.png --state-out end.json`. The product replays keyboard and mouse events in a hidden window and writes the final image and `GameRules.Inspect` state. Use this path for input tests and avoid synthesizing OS keyboard or mouse input. See [product input replay](docs/window-input.md#product-input-replay).

If a workspace supplies a formal self-check, see [workspace self-check](docs/evaluation-workspace.md).

## Evaluation and distribution launch options

| Requirement | Windows game-skeleton product |
| --- | --- |
| Choose a named camera | `--view 1` selects a name declared by `ISkeletonProductOptions.ViewNames`. Read it in `SceneDraw.CaptureView`. |
| Save a still or motion frame | `--view 1 --capture 5 --frames 2 --out still.png` draws from tick 0, advances History and skips the host HUD. |
| Jump straight to the capture time | A scene posed only by its clock (the `setAnimationLoop` time) can declare `public int CaptureSeekFrames => 1;` beside `ViewNames`: `--capture` and `-CaptureTicks` then step the rules without drawing and draw only the last frame. Keep the default 0 for physics, History or accumulating effects. See [seek captures](docs/fast-edit-and-delivery.md#seek-captures). |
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
- **Deliver** with `release-game.ps1 -Project . -Deliver deliverables`. The [distribution checklist](docs/distribution-checklist.md) covers custom checks.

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
