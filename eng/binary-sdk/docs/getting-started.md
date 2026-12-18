# Getting started

If you already use Three.js, start with [Three.js differences](threejs-differences.md) and create a game with `new-game.ps1 -Template game-three -Name MyGame`. Find other Three.js concepts in [the mapping](threejs-map.md).

To run three.js itself (JavaScript, unmodified r174) on the engine, see [JS backend](js-backend.md) and create a game with `new-game.ps1 -Template js-three -Name MyGame` (or `js-ecs` for a C# ECS world drawn by the page).
For tens of thousands of C# entities on several threads, use `js-ecs-fast` ([ECS fast path](ecs-fast.md)); for many falling and stacked boxes with float32 cross-machine determinism, see [SoftStep physics](softstep.md).

[GPU2 local-window presentation](gpu2-local-window.md) explains supported paths, diagnostics and timing. New game-skeleton games use GPU1/FIFO with no extra cap by default. After the shader and output paths, `--gpu1` or `--gpu2`, `--present fifo|mailbox|immediate`, and `--fps-cap display|off|number` select the presentation path and frame cap. Measure your own workload.

[Start with the generic state-checkpoint example](../examples/state-checkpoint/README.md): one state connects Step → display → Inspect → Save/Load. [Window-free capture](../examples/offscreen-capture/README.md) reads that same state.

Start with `../find-api.ps1 -Type RenderPipelineSettings`, `-Type Engine.Gameplay.Scene.UiDocument`, `-Category "UI / Text"` or `-Code SHAPE_DIMENSIONS`. Type search shows short C# signatures. Use `-Member` to show matching signatures alone or `-Json` for full signatures, documentation and related diagnostics. `-Limit` / `-MaxMembers` expand truncated results. `-Category Templates` lists [exact template paths](template-paths.md), including their actual .cs.template / .csproj.template extensions.

Create with new-game.ps1 -Template scene-window -Name MyGame, build with build-game.ps1 -Project MyGame.
PowerShell 7 and the fixed .NET SDK 10.0.403 are required. The wrappers resolve its host; -Dotnet selects it explicitly.

Keep one authoritative game state. Step reads input and updates it; rendering and Inspect read that state. Save serializes the same state, and Load validates a candidate before adopting it. Persist phase and previous input when they affect the next Step. Renderer, camera and other state owners need explicit checkpoints if they must resume.

## Find the pinned SDK from any directory

See [Find the pinned SDK from any directory](sdk-location.md).

## Public API entry points

[API index](api-index.md) groups Scene, Camera, Input, UI / Text, Physics, Save / Inspect and Capture / Renderer. Use `find-api.ps1` for lookups. For all signatures, XML documentation ids and summaries, dot-source `read-api-index.ps1` and call `Read-ApiIndex $sdk`. It reads the 256 Brotli JSON shards under `docs/api-search/`. Assembly paths in search results and profiles.json identify logical runtime variants. Browser profiles use the scene-window DLLs plus the web component's runtime. A missing summary means the existing API has no XML summary; signatures come from actual distributed DLL metadata.

Search diagnostic codes in this guide and api-index.md. Exceptions expose Code; keep the code and the full Message when reporting an error. Text, physics, renderer and scene diagnostics describe invalid values. A failed candidate must preserve the previously accepted game / state. The SDK never silently changes a profile or raises its limits.

For UI, find UiDocument / UiInteraction and their namespaces in the index. For text, start with Engine.Assets.TextCookOptions / WindowsTextRasterizer. For typed scene creation find Scene, SceneGraph and RenderSceneBuilder. For capture / rendering find ForwardRenderer and the Capture APIs.

## Build and launch

new-game.ps1 selects a template from templates/. build-game.ps1 -Project <directory or csproj> [-Runtime CoreCLR|NativeAOT] creates a new product generation and prints its path. CoreCLR is the default. NativeAOT requires Visual Studio C++ tools. Use the fixed dotnet host for CoreCLR DLLs, passing the SDK shaders directory and a new run directory as required by the selected template's README. Older PATH dotnet hosts cannot run the fixed net10.0 products.

Engine DLLs, local NuGet packages, cooked shaders and public API documentation are distributed. Engine source and evaluation answers are not. Generated games pin binary-sdk.json; use a new generation / explicit rebind to update the SDK. Do not edit the pinned hashes.

Use run-game.ps1 -Project <game> [-Runtime CoreCLR] to build and launch with the fixed host.
For GameWindow profiles, -Smoke -Frames 120 -Keys '0:w;30:-;60:a;90:-' closes normally after 120 event-pump frames (simulation tick count is host-owned). Frame indices start at zero, controls persist until changed, '-' releases all. Exit zero requires a complete receipt and normal process exit; timeout, host errors and early close fail. Legacy Physics windows and CPU-only templates have explicit diagnostics for unsupported smoke; their existing CLIs remain available. -ProductDirectory selects a previously built product instead of rebuilding. A custom host must call GameSmokeSession once per displayed frame.

For game-skeleton products, build-game.ps1 itself runs the first frame of a normal launch (tick 0, 1280×720, UI shown) through the CPU checks and stops with `GAME_FIRST_FRAME_REJECTED` when it throws. That covers the first frame only. Before delivery, test the normal launch without arguments: `check-game.ps1 -Gpu -Smoke -AsLaunched -Launcher <name>.cmd`. Checks such as `--capture` that hide UI cannot find UI limits or UI defects. `-AsLaunched` omits template arguments; optionally use `-ProductArguments` for product-specific arguments. A launcher must be an .exe or .cmd inside the product directory. To pass special characters in arguments, specify an .exe launcher instead of .cmd.

An incompatible direct PATH dotnet invocation fails in the .NET host before game code can run. Use run-game.ps1 (which never launches that host) or pass the fixed dotnet.exe explicitly. The generated README gives the exact launcher location.

## UI, text and input diagnostics

UiDocument and UiInteraction live in Engine.Gameplay.Scene (see each type's namespace in the API index); text cooking lives in Engine.Assets.
TEXT_OPTIONS reports the offending field/value and allowed range, including Width/Height/Padding relationships. TEXT_LAYOUT_OVERFLOW includes the canvas, required dimensions, font size and wrapping policy.
Use WindowsTextRasterizer.Measure(text, options) before cooking. It measures at the supplied wrapping width without creating a texture. Choose Fit(text, options) explicitly to shrink the font; keep Wrap=true to wrap; choose AllowClipping=true only when clipping is intended. Fit can still fail at its minimum size and does not raise the 1024px canvas / 256px font limits.

InputActionState.Active is the held state (there is no Held property). Pressed / Released are per-snapshot edges; a same-frame tap may have both with Active=false. Cancelled describes focus/device cancellation. Reading a snapshot repeatedly does not consume an edge. TakeSnapshot clears edges and retains held values. Persist the previous input when your own Step computes edges from held state.

## Physics preflight and profile combinations

See [physics preview](physics-preview.md) before adopting a World.

Call RigidDynamicsWorld.ValidateBody(contactBody) for body settings, or ValidateConfiguration with the same arguments as the constructor before adopting a World. Optional stabilizationV19 and requireBodyStateChanges check those additional contracts. Results report the first production Code / Message; success does not predict future impulses or contacts. The implementation uses the same checks as actual construction.

| Profile / operation | Limits and combinations |
| --- | --- |
| All rigid bodies | Angular speed magnitude <=16 rad/s (Q32.32 maximumRaw=68719476736); velocity components <=32, position components <=1024, momentum components <=4096. Mass 1..16, primitive dimensions use their existing shape-specific validation. |
| Default discrete World | At most 64 bodies, 16 planes, 64 joints; explicit scale profiles retain their own bounds. |
| Stabilization v19 | contactManifoldCcd=true, zero World and material restitution, no meshes. Dynamic/kinematic shape Sphere, Box or Capsule; static nonkinematic shapes retain existing validation. |
| WithBodyStateChanges | Discrete dynamic primitive Sphere/Box/Capsule; legacy BallSocket/Hinge joints. No continuous bodies, manifold/v19, kinematic targets, sleep, meshes or advanced-joint profile. Definitions and identity stay fixed. |

RIGID_ANGULAR_SPEED identifies an invalid authored input, its body, actual angular speed, maximum and shape profile. STABILIZATION_V19_* identifies the incompatible setting / envelope. BODY_STATE_WORLD_PROFILE_UNSUPPORTED lists active flags, body ids/shapes and the supported combination. None of these diagnostics authorizes changing a limit.

## Renderer construction

Use ForwardRenderer.CreateDefault(shaderPaths, gpuPresentation: true) for the default renderer. For an explicit pipeline use ForwardRenderer.CreatePipeline(shaderPaths, settings, pipelinePaths); settings and pipelinePaths must both be supplied. FsrcnnModel and initialization/cache options retain the existing constructor's behavior. The old constructors stay compatible. PIPELINE_ARGUMENTS reports which argument is null and the matching construction API; validation happens before GPU allocation.

## Scene identities and transforms

SCENE_BUILDER_OBJECT_ID reports instance name, requested objectId and zero / duplicate reason (including the conflicting instance). INSTANCE_INVALID reports the instance name, objectId and non-finite / non-invertible transform, invalid index or missing provenance reason. Rejected transforms do not replace the accepted instance.

For typed primitive scenes, Engine.Gameplay.Scene.PrimitiveScene.Create(...).Bind(builder, "scope") assigns stable sequential objectIds starting at 1. Multiple bindings must reserve nonoverlapping ranges via firstObjectId. PrimitiveRenderBinding.Synchronize updates from the accepted simulation state. RenderSceneBuilder.CreateInstance is the lower-level typed-handle API and still requires an explicit unique nonzero objectId.

## Visual building blocks

See [visual authoring and FXAA](visual-building-blocks.md) and the [examples by purpose](examples-by-purpose.md).

## State and checkpoint example

```csharp
// StateCheckpoint.cs is in examples/state-checkpoint; these calls share one accepted state.
var game = new SdkExamples.StateCheckpoint();
game.Step(actionDown: true, pauseDown: false);
var frame = game.BuildFrame(); // display projection; renderer.Capture(frame) or presenter.Present(frame)
string label = game.DisplayLabel;
string inspect = game.Inspect();
byte[] checkpoint = game.Save();
if (!game.TryLoad(checkpoint)) throw new InvalidOperationException("Checkpoint rejected; old state retained.");
// Continue Step with real current input. Saved previous input prevents a fabricated press.
```

[The generic state-checkpoint example](../examples/state-checkpoint/README.md) shows Step → display / Inspect / Save/Load, strict candidate adoption and saved previous input / phase. Existing templates supply Spawn/Wave (scene-spawn-wave), Character (scene-physics2d / physics-walk), and Camera (scene-camera); profiles.json and the API index identify their exact public assemblies. They are unchanged examples, not evaluation answers.

## Capture extents and return values

RenderPipelineSettings() defaults: render 256x256, output 256x256, Bloom=false, BloomThreshold=1, BloomIntensity=0.2, Exposure=Contrast=Saturation=1, Fxaa=false. Optional argument defaults in the index come from distributed DLL metadata.
Query renderer.QueryExtentLimits() for the actual Device/Profile and effective Render/Output/Capture range. Offscreen explicit pipelines use 16..512px per axis and <=262144 pixels per image; output can differ from render. Default offscreen is fixed 256x256; gpuPresentation is fixed 1920x1080, independent of window client size. Neural x2 requires output=2*render and render axes<=256. No automatic clamp occurs.

```csharp
using var renderer = ForwardRenderer.CreatePipeline(shaderPaths,
    new RenderPipelineSettings(), pipelinePaths);
RenderExtentLimits limits = renderer.QueryExtentLimits();
PipelineFrameCapture capture = renderer.CapturePipeline(input);
// Owned RGBA8 bytes, top-left row order; capture width/height are OUTPUT dimensions.
byte[] rgba = capture.ColorRgba;
int width = capture.OutputWidth, height = capture.OutputHeight;
// Also public: RenderWidth/Height, Binding, Settings, Graph, PassTimings, Resources,
// Origin, Scope, ExecutedBarriers, GpuTimestamps, ModelHash, PostShaderHash.
```

shaderPaths, pipelinePaths and input are the game's cooked paths and accepted ForwardFrameInput. CreateDefault(shaderPaths) pairs with Capture(input) returning ForwardFrameCapture; PIPELINE_CAPTURE_REQUIRED explains the explicit-pipeline pairing. PIPELINE_EXTENT reports requested dimensions and the unchanged offscreen range.

## Smoke keys and failures

Keys: a..z, 0..9, space, enter, escape, left, up, right, down. GameWindow additionally supports shift, control, alt, tab; the Gravity legacy host rejects those four. Use `-Keys '0:space+w;20:-'`: zero-based event-pump frames, '+' holds together, '-' releases all. Names are case-insensitive and normalized to lowercase. InputActionBinding.Control matches the semantic name: A => "a", Space => "space". GameWindow uses "key-XX" (uppercase hexadecimal Win32 virtual-key number) only for keys without a named mapping, such as F5 => "key-74". Those key-* fallbacks and f1..f24 are unsupported by -Keys; they are not aliases for semantic keys. GameSmokeSession.SupportedKeys exposes the full GameWindow list.

GAME_RUN_TIMEOUT reports reached/requested pump frames; a custom host that never calls GameSmokeSession reports unknown. Progress is written beside the completed receipt; a completed receipt still requires normal child exit. GAME_RUN_SURFACE_LOST identifies Vulkan surface-loss errors from child stderr. GAME_RUN_CHILD_FAILED reports child exit and log paths. GAME_RUN_PRODUCT_STALE rejects missing build receipts, changed source inputs, SDK/runtime mismatch or changed product bytes; rebuild using this SDK. The receipt parent directory is created before launch, including deeply nested new run paths. Other receipt I/O failures identify GAME_SMOKE_RECEIPT_DIRECTORY. Old products cannot be certified retroactively by copying a receipt.

[Offscreen capture example](../examples/offscreen-capture/README.md): reuse the same game state with no GameWindow or InputActionMap. Window presentation and Capture are separate consumers of rendering state.

## Shape creation preflight order

1. Before constructing a RigidGeometry or mesh Primitive, call `RigidGeometry.ValidatePrimitiveDimensions(kind, dimensions)`; inspect IsValid / Code / Message. These raw Q32.32 dimensions are metres: Sphere=(radius,0,0), Box=(halfX,halfY,halfZ), Capsule=(radius,halfSegment,0). Radius/box half extents remain 0.125..4m, capsule halfSegment 0..4m. Compound and convex hull have separate creation contracts, not primitive dimension preflight.
2. For an existing PrimitiveAsset call `PrimitivePhysics.ValidateBodyDimensions(primitive)` before `CreateBody`. PrimitiveFactory.Box takes full width/height/depth and retains half extents; Capsule takes radius and total tip-to-tip height, retaining radius and halfSegment=height/2-radius. These retained dimensions are fixed shape dimensions; do not feed render mesh floats back into physics. Plane uses CreatePlane.
3. After ContactBody creation call `RigidDynamicsWorld.ValidateBody(body)` for mass/pose/velocity/angular speed. It cannot inspect dimensions before a geometry has been created. Authored states, definition edits, external impulses and torques that exceed 16 rad/s on their own are rejected at entry (`RIGID_ANGULAR_SPEED`). Since the 2026-12-18 decision, completed solver and integration results instead clamp angular momentum to keep speed at or below 16 rad/s. Inspect `world.LastStatistics.AngularClampedBodyCount`, `AngularClampCount` and `MaximumPreClampAngularSpeedRaw` (Q32.32) for the last accepted tick. These counters are not saved. Contact and joint residuals can still reject a tick.
4. Call `RigidDynamicsWorld.ValidateConfiguration(bodies, ...)` with the proposed World arguments before adopting the World. Failure retains the previous accepted owner/state. Shape success does not imply body/profile success or predict future contacts.

```csharp
var dimensions = new PhysicsVector3(Fix64.One.Raw, Fix64.One.Raw, Fix64.One.Raw);
var check = RigidGeometry.ValidatePrimitiveDimensions(RigidGeometryKind.Box, dimensions);
if (!check.IsValid) throw new InvalidOperationException(check.Message);
var shape = RigidGeometry.Box(dimensions);
```

SHAPE_DIMENSIONS reports shape, every actual dimension in metres and raw Q32.32, semantic axis names and permitted ranges. The throwing constructor and preflight share the same dimension checks.

## Text and input authoring preflight

See [Text and input authoring preflight](text-input-preflight.md).

## Physics adjustment guide

See [Physics adjustment guide](physics-adjustment-guide.md).

## Run failure receipts and rebuild

See [Run failure receipts and rebuild](run-receipts.md).

## Fast edit and full delivery

See [fast edit, Reload and delivery](fast-edit-and-delivery.md).

## game-skeleton quickstart

These entries moved here from QUICKSTART, which now covers `game-three`.

For the lower-level `game-skeleton` template, use `-Template game-skeleton` (optionally `-Physics`). Register the scene in `GameRules.SetupScene` and update the camera, shader values and changed transforms in `UpdateScene`. See the [retained instance example](../examples/retained-instances/README.md#static-instances-in-the-game-skeleton) and [retained scene guide](retained-scene.md).

Read `SceneDraw.CaptureView` to choose a camera preset. For flicker, add `-CaptureTicks '0..3'` and run `capture-image.ps1 diff` on consecutive frames. See [Inspect captures](fast-edit-and-delivery.md#inspect-captures).

Use `dev-game.ps1 stats` in the same window to check mean and p95 frame times. Pause the session before a separate product measurement, then resume it. See [Measure development frame cost](fast-edit-and-delivery.md#measure-development-frame-cost).

StateData is saved automatically, including nested properties and fields. Keep serializable state in that type. F5/F9 save/restore; WASD/arrows, Space, R and pointer are inputs to your rules. Existing templates remain available through -Template.

For a product input check, launch the built executable with `--input-replay input.json --out end.png --state-out end.json`. The product replays keyboard and mouse events in a hidden window and writes the final image and `GameRules.Inspect` state. Use this path for input tests and avoid synthesizing OS keyboard or mouse input. See [product input replay](window-input.md#product-input-replay).

If a workspace supplies a formal self-check, see [workspace self-check](evaluation-workspace.md).

### Evaluation and distribution launch options

| Requirement | Windows game-skeleton product |
| --- | --- |
| Choose a named camera | `--view 1` selects a name declared by `ISkeletonProductOptions.ViewNames`. Read it in `SceneDraw.CaptureView`. |
| Save a still or motion frame | `--view 1 --capture 5 --frames 2 --out still.png` draws from tick 0, advances History and skips the host HUD. |
| Jump straight to the capture time | A scene posed only by its clock can declare `public int CaptureSeekFrames => 1;` beside `ViewNames`: `--capture` and `-CaptureTicks` then step the rules without drawing and draw only the last frame. Keep the default 0 for physics, History or accumulating effects. See [seek captures](fast-edit-and-delivery.md#seek-captures). |
| Test keyboard and mouse | `--input-replay input.json --out end.png --state-out end.json` replays the test inside the product and saves the result. |
| Set window and image dimensions | `--width 1280 --height 720` sets the window and its output pixels at launch. |
| Measure the running product | `--view 1 --stats` measures 30 seconds after the first Present and warmup, and prints mean, p95, present mode and peak pending frames. |

Run these commands on the built executable. It finds `shaders` beside the executable and creates a fresh run directory beside the product directory. See the [launch contract and scene clock](fast-edit-and-delivery.md#evaluation-and-distribution-launch-options).

### Find your next step

- **Iterate:** use `dev-game.ps1` for local `game-skeleton` C# edits; eligible changes run in process and other supported changes exchange the process while transferring state. See [setup and limits](fast-edit-and-delivery.md).
- **Render faster:** keep fixed scene data in `SetupScene`, then measure with `dev-game.ps1 stats`. See [where to start](render-performance.md#where-to-start) or run `find-api.ps1 -Query 'draw calls'`.
- **Compose visuals:** discover water, shadow, tone mapping, FXAA, atmosphere, clouds and all distributed samples in [examples by purpose](examples-by-purpose.md). Visual quality is not certified by an example.
- **Investigate errors:** use `find-api.ps1 -Code` with a complete indexed diagnostic code; if it has no match, search the related type or guide. See [API discovery](getting-started.md#public-api-entry-points).
- **Trace shader NaN:** the GLSL skeleton normally checks only final output. A development session automatically re-checks a material that produces a non-finite value. Run `find-api.ps1 -Query "NaN"`.
- **Deliver** with `release-game.ps1 -Project . -Deliver deliverables`. The [distribution checklist](distribution-checklist.md) covers custom checks.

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

[Getting started](getting-started.md) · [Complete generic setup](api-authoring.md) · [Physics preview](physics-preview.md) · [Text / input preflight](text-input-preflight.md) · [Run receipts](run-receipts.md)

Daily edit/capture, exact Cook-generation reuse, reload prerequisites and full delivery checks: see [Fast edit and full delivery](fast-edit-and-delivery.md). Daily Build/check results are not release receipts. Scene budgets: [device-budget example](../examples/device-budget/README.md).

### Reload assets in a Windows game-skeleton

Generate a fresh skeleton and put PNG/JPEG, glTF/GLB and Radiance HDR files under `assets/`. Register their uses in `GameRules.SetupScene` through `draw.Assets.Image`, `draw.Gltf` and `draw.Assets.Hdr`. Use `dev-game.ps1 update` or start the session with `-Watch` to show asset-only saves in the same window and process. Products copy the assets automatically.

Set `draw.Environment` and `draw.EnvironmentBackground` in `SetupScene` and change them in `UpdateScene` when the lighting or background changes. The author shader modules already select HDR Forward. Without modules, put `hdr-forward` in `skeleton-render-profile.txt` at the game root. See [development session details](fast-edit-and-delivery.md#reload-assets-in-a-windows-skeleton) and [the generated studio example](../examples/skeleton-asset-reload/README.md).
