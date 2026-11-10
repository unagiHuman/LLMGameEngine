# Quickstart

Create a generic playable skeleton (default):

~~~powershell
& ./EngineSdk/new-game.ps1 -Name MyGame # add -Physics for a rigid World
Set-Location MyGame
# Edit GameRules.cs: StateData, Step, Describe, Hud, Inspect. No host plumbing needed.
$sdk = [IO.Path]::GetFullPath((Get-Content ./sdk-path.txt -Raw).Trim(), $PWD.Path)
pwsh ./check.ps1 -Smoke # Build, checkpoint selfcheck, bounded window run, ALL PASS
~~~

StateData is saved automatically, including nested properties and fields. Keep serializable state in that type. F5/F9 save/restore; WASD/arrows, Space, R and pointer are inputs to your rules. Existing templates remain available through -Template.

Use PowerShell 7. Resolve the SDK pinned by this game from any directory:

~~~powershell
$locator = Get-Item -LiteralPath 'C:/absolute/path/to/MyGame/sdk-path.txt'
$sdk = [IO.Path]::GetFullPath(([IO.File]::ReadAllText($locator.FullName)).Trim(), $locator.DirectoryName)
$game = $locator.DirectoryName
& "$sdk/build-game.ps1" -Project $game
& "$sdk/run-game.ps1" -Project $game -Smoke -Frames 120
~~~

The wrappers select fixed .NET 10.0.401. Build prints a new product directory; use -ProductDirectory to run it again after validation. NativeAOT: add -Runtime NativeAOT (requires Visual Studio C++ tools). Keep the manifest/hash binding; the locator discovers it.

For a real-window representative input check use -Script <input.json> -Frames 12 after registering window.InspectState = game.Inspect; see [input format](docs/window-input.md). Script receipts include actual send times and the current Inspect state after the final input plus the specified frame count. Smoke receipts certify the frame bound and normal exit.

When an evaluation workspace supplies selfcheck.ps1, run its current-final-product check from that workspace:

~~~powershell
& 'C:/absolute/path/to/workspace/selfcheck.ps1'
~~~

It rebuilds and checks with that workspace's formal Runner/replay/GPU default and 30-second deadline. Timeout fails; selfcheck.json includes product SHA256, Build time and case stage times. A standalone generated game has no universal replay checker: use its own documented --self-test or the bounded launcher. Evaluation selfcheck remains advisory to the administrator's formal verdict.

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

Daily edit/capture, exact Cook-generation reuse, reload prerequisites and full delivery checks: see [Fast edit and full delivery](docs/getting-started.md#fast-edit-and-full-delivery). Daily Build/check results are not release receipts. Scene budgets: [device-budget example](examples/device-budget/README.md).
