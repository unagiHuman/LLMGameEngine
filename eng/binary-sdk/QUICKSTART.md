# Quickstart

This page covers `game-three`, the template that takes Three.js code in C#. For `game-skeleton` and the lower-level engine API see [Getting started](docs/getting-started.md).

## Create a game

From a folder outside the SDK, in PowerShell 7 with .NET SDK 10.0.403 and the Visual Studio C++ tools:

~~~powershell
& "$sdk/new-game.ps1" -Template game-three -Name MyGame
Set-Location MyGame
$sdk = [IO.Path]::GetFullPath((Get-Content ./sdk-path.txt -Raw).Trim(), $PWD.Path)
~~~

## Where the code goes

Write the scene in `AuthorShaders/ThreeScene.cs`. Keep the generated `THREE.IScene` class and its static `Create()` method, which builds the scene and returns the renderer. Helper `.cs` files anywhere under `AuthorShaders/` are compiled with it. Keep `ThreeSceneRules.cs` as generated.

| JavaScript | C# in game-three |
| --- | --- |
| `import * as THREE from 'three'` | `using THREE = Engine.Three.THREE;` |
| addons (`OrbitControls`, `GLTFLoader`, `EffectComposer`, ...) | `using Engine.Three.Addons;` |
| `const scene = new THREE.Scene()` | `var scene = new THREE.Scene();` |
| `uniforms: { t: { value: 0 } }` | `uniforms = new() { ["t"] = new(0f) }` |
| `mat.uniforms.t.value = time` | `mat.uniforms["t"].value = time;` |
| `renderer.setAnimationLoop(t => renderer.render(scene, camera))` | `renderer.setAnimationLoop(t => renderer.render(scene, camera));` |
| `window`, `document` | `THREE.window`, `THREE.document` |

Cook reads the scene at the end of `Create()` and the first animation frame, as WebGL compiles programs at the first draw. Materials, textures, render targets and passes are created in `Create()`, and every `render` call a frame can make appears in the first frame. A call, material or layout that Cook did not see stops with a `THREE_*` diagnostic that names it.

Images, glTF and HDR files go under `assets/` and are loaded with the game-relative path, for example `new THREE.TextureLoader().load("assets/ground.png")`.

## What differs from a browser

- [Three.js differences](docs/threejs-differences.md): the behavior that differs without stopping the game.
- [Reference](docs/threejs-reference.md): rules that stop with a diagnostic, budgets and engine options.
- `& "$sdk/find-api.ps1" -ThreeJs <name>` returns the rows for one Three.js name, for example `-ThreeJs setRenderTarget`. `-Code <diagnostic>` explains a diagnostic. `-Query 'foam advection'` searches techniques and [examples by purpose](docs/examples-by-purpose.md).

## Development session

~~~powershell
# A new directory outside the game and the SDK.
$session = [IO.Path]::GetFullPath('../MyGame-dev-session', $PWD.Path)
& "$sdk/dev-game.ps1" iterate -Project $PWD.Path -SessionDirectory $session -FixedTick 0
& "$sdk/dev-game.ps1" stats 5 -SessionDirectory $session
& "$sdk/dev-game.ps1" stop -SessionDirectory $session
~~~

- `iterate` starts the session if needed, applies the saved C# and GLSL, and prints one full-resolution PNG path per view. Each line ends with `(first capture)`, `(unchanged)` or `(changed N px)`. The default views are `1..9`; `-View 4` or `-Views '3,2'` select views in that order.
- `-Sheet` adds a grid and a diff, `-BeforeAfter` the most changed area before and after at 1:1, and `-Crop '4:x,y,w,h'` a rectangle of view 4. `-Review` adds per-view reviews.
- `dev-game.ps1 update -Views '1..9' -Capture <new-directory>` saves captures without the iterate summary. Add `-CaptureTicks '0..3'` for consecutive frames.
- `dev-game.ps1 inspect -SessionDirectory $session -Pixel '480,270' -View 1` reports the draw, material, shader, depth, world position and later fullscreen passes behind a pixel. See [inspect a pixel](docs/fast-edit-and-delivery.md#inspect-a-pixel).
- `stats` prints mean and p95 frame times of the running session. `status`, `pause` and `resume` are also available. See [Fast edit and full delivery](docs/fast-edit-and-delivery.md).

## Views

The game accepts view names `1` through `9` (`GameRules.ViewNames` in the generated rules). `--view 3` or a session view sets `THREE.window.location.search` to `"?view=3"`, read with `new URLSearchParams(THREE.window.location.search).get("view")`. `Create()` runs with an empty query; the requested view applies from the first displayed frame, so camera choices per view go in the animation callback. See [the three-view example](examples/three-views/README.md).

## Product

~~~powershell
& "$sdk/release-game.ps1" -Project . -Deliver deliverables
~~~

`-Deliver` builds or reuses the NativeAOT product, checks its files and runs it for 30 seconds of `--stats` on view 1. The first line reports GPU times and FPS. Success replaces `deliverables`, including `product/<game>.exe`, `summary.txt` and `stats.txt`; a failed run leaves the previous delivery. `-Stats 0` runs a short launch capture only, `-Views '1..9'` adds development images, `-ProductCaptures` adds product images, `-FullCheck` full validation and `-Zip` a local archive. See the [distribution checklist](docs/distribution-checklist.md).

Launch options of the built executable:

| Option | Effect |
| --- | --- |
| `--view 3` | Selects a view name. |
| `--capture 5 --frames 2 --out still.png` | Draws from tick 0, advances History and saves the image without the host HUD. |
| `CaptureSeekFrames` | A scene posed only by its clock (the `setAnimationLoop` time) can declare `public int CaptureSeekFrames => 1;` beside `ViewNames` in `ThreeSceneRules.cs`: `--capture` and dev captures then step the rules without drawing and draw only the last frame. Keep the default 0 for physics, History or accumulating effects. See [seek captures](docs/fast-edit-and-delivery.md#seek-captures). |
| `--width 1280 --height 720` | Sets the window and output size. |
| `--stats` | Measures 30 seconds after the first Present and warmup and prints mean, p95, present mode and peak pending frames. |
| `--input-replay input.json --out end.png --state-out end.json` | Replays keyboard and mouse events in a hidden window and saves the final image and state. See [product input replay](docs/window-input.md#product-input-replay). |

The executable finds `shaders` beside it and creates a new run directory beside the product directory. See the [launch contract](docs/fast-edit-and-delivery.md#evaluation-and-distribution-launch-options).
