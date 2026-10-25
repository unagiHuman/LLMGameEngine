# Getting started

<!-- quick-api-start -->
## Short API reference

Start here, then copy a generic example. Names below are fully qualified; variables such as `shaderPaths`, `frameInput` and `world` mean your cooked shader paths and accepted state. Use the [state example](../examples/state-checkpoint/README.md), [physics preview](../examples/physics-preview/README.md), [small text](../examples/small-text/README.md) or [offscreen example](../examples/offscreen-capture/README.md) for complete setup. Use `find-api.ps1 -Type <full name> -Member <name>` for details; the full index is a reference, not required starting material.

**Scene and geometry — Engine.Gameplay.SceneGraph / Engine.Rendering.RenderSceneBuilder**
```csharp
var graph = new Engine.Gameplay.SceneGraph();
graph.Create("root", System.Numerics.Matrix4x4.Identity);
graph.SetWorldTransform("root", System.Numerics.Matrix4x4.Identity);
var builder = new Engine.Rendering.RenderSceneBuilder();
```
For mesh/material/instance composition: `Engine.Assets.PrimitiveFactory`, `builder.CreateGeometry`, `CreateOpaqueMaterial`, `CreateInstance(..., objectId: 1)`. Instance ids must be unique/nonzero. `Engine.Gameplay.Scene.PrimitiveScene.Create(objects).Bind(builder, "scope")` supplies stable ids for typed primitives; synchronize that binding after accepted simulation updates. SceneGraph float transforms are presentation state.

**Camera — Engine.Rendering.ForwardCamera / Engine.Gameplay.Scene.CameraRigController**
```csharp
var camera = Engine.Rendering.ForwardCamera.Game;
builder.AddCamera("main", camera);
builder.SetCamera("main", camera); // replace with your accepted camera pose
```
Use CameraRigController / CameraTargetPose for follow/orbit modes, or Engine.Gameplay.Scene.FreeCameraController for a free view. Camera matrices never implicitly update Simulation.

**Input — Engine.Gameplay.InputActionMap / InputActionBinding / InputActionState**
```csharp
Engine.Gameplay.InputActionBinding[] bindings = [new("confirm", Engine.Gameplay.InputSource.Keyboard, "space")];
Engine.Gameplay.InputActionMap.ValidateBindingCount(bindings.Length); // before map construction
var actions = new Engine.Gameplay.InputActionMap(bindings);
var snapshot = actions.TakeSnapshot(); bool held = snapshot["confirm"].Active;
```
Validate the full candidate binding array before constructing the map; BindingCount/RemainingBindingCapacity inspect it after construction. A GameWindow pumps real events into the map; call `window.PumpEvents()` for its snapshot. Pressed/Released are edges; Active is held. Persist previous input when your Step derives edges. Smoke uses semantic names such as space/w, not key-* fallbacks.

**UI and Text — Engine.Assets.WindowsTextRasterizer / Engine.Gameplay.Scene.UiDocument**
```csharp
var options = new Engine.Assets.TextCookOptions(Width: 224, Height: 72, FontSize: 20);
var measured = Engine.Assets.WindowsTextRasterizer.Measure("Ready", options);
var fit = Engine.Assets.WindowsTextRasterizer.FitWithCanvasAdvice("Ready", options, 12);
if (!fit.Fits) throw new System.InvalidOperationException(fit.Message);
var text = Engine.Assets.WindowsTextRasterizer.Cook("Ready", fit.Options);
var ui = new Engine.Gameplay.Scene.UiDocument();
```
Text is a texture: `ui.AddImage("label", Engine.Gameplay.Scene.UiRectTransform.Fixed(16,16,224,72), text.Texture)`; `ui.Layout(256,256).Draw(new Engine.Gameplay.Scene.UiInteraction())` gives an overlay. Use SetImage to update. A UiCanvas is the immediate alternative. Cook for actual output pixels; Fit does not raise the 1024px bound. Minimum-font failure gives required canvas dimensions; explicitly adopt a remeasured suggestion only after viewport checks. Supply the SDK UI overlay shader pair when rendering textured UI.

**Physics — Engine.Physics.RigidDynamicsWorld / PhysicsPreview**
```csharp
long s = Engine.Core.Numerics.Prototypes.Fix64.Scale;
var dimensions = new Engine.Physics.PhysicsVector3(s/2, s/2, s/2);
var check = Engine.Physics.RigidGeometry.ValidatePrimitiveDimensions(Engine.Physics.RigidGeometryKind.Box, dimensions);
if (!check.IsValid) throw new System.InvalidOperationException(check.Message);
var shape = Engine.Physics.RigidGeometry.Box(dimensions); // only after dimension preflight
// CreateBody -> ValidateBody -> ValidateConfiguration -> construct World.
var preview = Engine.Physics.PhysicsPreview.Run(world, 24);
```
Run ValidatePrimitiveDimensions before geometry/mesh creation; for an existing PrimitiveAsset use Engine.Gameplay.Scene.PrimitivePhysics.ValidateBodyDimensions before CreateBody. Use Engine.Physics.RigidShapeMassProperties.CreateBody for a shape; PrimitivePhysics.CreateBody for retained PrimitiveAsset dimensions. Preview uses the real Step on a saved clone, reports body speed/contact/bounds observations and first failure tick/code/message. Inspect the full diagnostic and tuning guide before changing settings; angular speed remains <=16 rad/s.

**Save and Inspect — Engine.Gameplay.GameFormat / Engine.Physics.RigidDynamicsWorld**
```csharp
byte[] saved = world.Save();
var candidate = Engine.Physics.RigidDynamicsWorld.Load(saved);
string sceneInspect = graph.ToJson();
using var strictJson = Engine.Gameplay.GameFormat.ParseStrict(System.Text.Encoding.UTF8.GetBytes(sceneInspect));
```
Adopt a fully validated candidate; preserve the accepted owner on failure. Persist every relevant state owner, phase and previous input. The bundled SdkExamples.StateCheckpoint exposes Step / BuildFrame / Inspect / Save / TryLoad on the same state. There is no invented universal game serializer implied by these snippets.

**Capture and Renderer — Engine.Rendering.Vulkan.ForwardRenderer**
```csharp
using var renderer = Engine.Rendering.Vulkan.ForwardRenderer.CreateDefault(shaderPaths);
Engine.Rendering.RenderExtentLimits limits = renderer.QueryExtentLimits(); // before choosing UI/capture extents
Engine.Rendering.ForwardFrameCapture image = renderer.Capture(frameInput);
byte[] rgba = image.ColorRgba; int width = image.Width, height = image.Height;
```
Read limits.Device/Profile and effective Render/Output ranges before layout or capture; window client size does not set render resolution. CreateDefault+Capture is fixed 256x256 offscreen; gpuPresentation:true is fixed 1920x1080. CreatePipeline(shaderPaths, settings, pipelinePaths)+CapturePipeline returns PipelineFrameCapture with OutputWidth/Height. Window Present consumes the same accepted frame. Dispose renderer/presenter; keep GPU and float display results out of authoritative Simulation.

Build/run: resolve this game's sdk-path.txt, then `& "$sdk/build-game.ps1" -Project <game>` or `& "$sdk/run-game.ps1" -Project <game> -Smoke -Frames 120`. A `.run.json` receipt records the stopped stage/diagnostic; stale products include the exact rebuild command. Limits/profile mismatches are errors, never implicit clamps or fallbacks.
<!-- quick-api-end -->

[Start with the generic state-checkpoint example](../examples/state-checkpoint/README.md): one state connects Step → display → Inspect → Save/Load. [Window-free capture](../examples/offscreen-capture/README.md) reads that same state.

Start with `../find-api.ps1 -Type RenderPipelineSettings`, `-Type Engine.Gameplay.Scene.UiDocument`, `-Category "UI / Text"` or `-Code SHAPE_DIMENSIONS`. This returns matching public signatures/defaults, examples and related diagnostics without reading the whole index. `-Json` gives structured output; `-Limit` / `-MaxMembers` explicitly expand truncated results. `-Category Templates` lists exact template paths (also in SDK README and the index), including their actual .cs.template / .csproj.template extensions.

Create with new-game.ps1 -Template scene-window -Name MyGame, build with build-game.ps1 -Project MyGame.
PowerShell 7 and the fixed .NET SDK 10.0.401 are required. The wrappers resolve its host; -Dotnet selects it explicitly.

Keep one authoritative game state. Step reads input and updates it; rendering and Inspect read that state. Save serializes the same state, and Load validates a candidate before adopting it. Persist phase and previous input when they affect the next Step. Renderer, camera and other state owners need explicit checkpoints if they must resume.

## Find the pinned SDK from any directory

Generated games contain `sdk-path.txt`, matching their manifest's relative SDK path. Resolve it against the locator's directory:

```powershell
$locator = Get-Item -LiteralPath 'C:/absolute/path/to/MyGame/sdk-path.txt'
$sdk = [IO.Path]::GetFullPath(([IO.File]::ReadAllText($locator.FullName)).Trim(), $locator.DirectoryName)
& "$sdk/find-api.ps1" -Type Engine.Gameplay.Scene.UiDocument
& "$sdk/find-api.ps1" -Type UiDocument -Member AddImage
```

For older games, read `game-sdk-manifest.json` by absolute path and resolve `.binarySdk.sdkRoot` against that manifest's directory. The locator is discovery only; build/run still validate the pinned SDK manifest/hash. `find-api.ps1 -Regex -Type 'Scene|Camera' -Limit 3 -MaxMembers 5` explicitly opts into regex; default queries use literal substrings. Empty searches return `API_FIND_EMPTY` with nearby real full names, also in `-Json`. Truncation reports counts and a narrower query hint without dumping omitted types.

## Public API entry points

[API index](api-index.md) groups Scene, Camera, Input, UI / Text, Physics, Save / Inspect and Capture / Renderer. api-index.json lists each assembly path, namespace, type, member signature, XML documentation id and available summary. profiles.json maps template ids to public assemblies and runtime paths. A missing summary means the existing API has no XML summary; signatures come from actual distributed DLL metadata.

Search diagnostic codes in this guide and api-index.md. Exceptions expose Code; keep the code and the full Message when reporting an error. Text, physics, renderer and scene diagnostics describe invalid values. A failed candidate must preserve the previously accepted game / state. The SDK never silently changes a profile or raises its limits.

For UI, find UiDocument / UiInteraction and their namespaces in the index. For text, start with Engine.Assets.TextCookOptions / WindowsTextRasterizer. For typed scene creation find Scene, SceneGraph and RenderSceneBuilder. For capture / rendering find ForwardRenderer and the Capture APIs.

## Build and launch

new-game.ps1 selects a template from templates/. build-game.ps1 -Project <directory or csproj> [-Runtime CoreCLR|NativeAOT] creates a new product generation and prints its path. CoreCLR is the default. NativeAOT requires Visual Studio C++ tools. Use the fixed dotnet host for CoreCLR DLLs, passing the SDK shaders directory and a new run directory as required by the selected template's README. Older PATH dotnet hosts cannot run the fixed net10.0 products.

Engine DLLs, local NuGet packages, cooked shaders and public API documentation are distributed. Engine source and evaluation answers are not. Generated games pin binary-sdk.json; use a new generation / explicit rebind to update the SDK. Do not edit the pinned hashes.

Use run-game.ps1 -Project <game> [-Runtime CoreCLR] to build and launch with the fixed host.
For GameWindow profiles, -Smoke -Frames 120 -Keys '0:w;30:-;60:a;90:-' closes normally after 120 event-pump frames (simulation tick count is host-owned). Frame indices start at zero, controls persist until changed, '-' releases all. Exit zero requires a complete receipt and normal process exit; timeout, host errors and early close fail. Legacy Physics windows and CPU-only templates have explicit diagnostics for unsupported smoke; their existing CLIs remain available. -ProductDirectory selects a previously built product instead of rebuilding. A custom host must call GameSmokeSession once per displayed frame.

An incompatible direct PATH dotnet invocation fails in the .NET host before game code can run. Use run-game.ps1 (which never launches that host) or pass the fixed dotnet.exe explicitly. The generated README gives the exact launcher location.

## UI, text and input diagnostics

UiDocument and UiInteraction live in Engine.Gameplay.Scene (see each type's namespace in api-index.json); text cooking lives in Engine.Assets.
TEXT_OPTIONS reports the offending field/value and allowed range, including Width/Height/Padding relationships. TEXT_LAYOUT_OVERFLOW includes the canvas, required dimensions, font size and wrapping policy.
Use WindowsTextRasterizer.Measure(text, options) before cooking. It measures at the supplied wrapping width without creating a texture. Choose Fit(text, options) explicitly to shrink the font; keep Wrap=true to wrap; choose AllowClipping=true only when clipping is intended. Fit can still fail at its minimum size and does not raise the 1024px canvas / 256px font limits.

InputActionState.Active is the held state (there is no Held property). Pressed / Released are per-snapshot edges; a same-frame tap may have both with Active=false. Cancelled describes focus/device cancellation. Reading a snapshot repeatedly does not consume an edge. TakeSnapshot clears edges and retains held values. Persist the previous input when your own Step computes edges from held state.

## Physics preflight and profile combinations

First run [headless PhysicsPreview.Run(world, ticks)](../examples/physics-preview/README.md) on the proposed World. It uses production Step on an owned saved clone, reports per-body speed/contact/bounds observations and the first failure tick/diagnostic, and preserves the original World. Use the same per-tick inputs as your game; inspect the sample scope before treating a maximum as a safety proof.

Call RigidDynamicsWorld.ValidateBody(contactBody) for body settings, or ValidateConfiguration with the same arguments as the constructor before adopting a World. Optional stabilizationV19 and requireBodyStateChanges check those additional contracts. Results report the first production Code / Message; success does not predict future impulses or contacts. The implementation uses the same checks as actual construction.

| Profile / operation | Limits and combinations |
| --- | --- |
| All rigid bodies | Angular speed magnitude <=16 rad/s (Q32.32 maximumRaw=68719476736); velocity components <=32, position components <=1024, momentum components <=4096. Mass 1..16, primitive dimensions use their existing shape-specific validation. |
| Default discrete World | At most 64 bodies, 16 planes, 64 joints; explicit scale profiles retain their own bounds. |
| Stabilization v19 | contactManifoldCcd=true, zero World and material restitution, no meshes. Dynamic/kinematic shape Sphere, Box or Capsule; static nonkinematic shapes retain existing validation. |
| WithBodyStateChanges | Discrete dynamic primitive Sphere/Box/Capsule; legacy BallSocket/Hinge joints. No continuous bodies, manifold/v19, kinematic targets, sleep, meshes or advanced-joint profile. Definitions and identity stay fixed. |

RIGID_ANGULAR_SPEED identifies body, actual angular speed, maximum and shape profile. STABILIZATION_V19_* identifies the incompatible setting / envelope. BODY_STATE_WORLD_PROFILE_UNSUPPORTED lists active flags, body ids/shapes and the supported combination. None of these diagnostics authorizes changing a limit.

## Renderer construction

Use ForwardRenderer.CreateDefault(shaderPaths, gpuPresentation: true) for the default renderer. For an explicit pipeline use ForwardRenderer.CreatePipeline(shaderPaths, settings, pipelinePaths); settings and pipelinePaths must both be supplied. FsrcnnModel and initialization/cache options retain the existing constructor's behavior. The old constructors stay compatible. PIPELINE_ARGUMENTS reports which argument is null and the matching construction API; validation happens before GPU allocation.

## Scene identities and transforms

SCENE_BUILDER_OBJECT_ID reports instance name, requested objectId and zero / duplicate reason (including the conflicting instance). INSTANCE_INVALID reports the instance name, objectId and non-finite / non-invertible transform, invalid index or missing provenance reason. Rejected transforms do not replace the accepted instance.

For typed primitive scenes, Engine.Gameplay.Scene.PrimitiveScene.Create(...).Bind(builder, "scope") assigns stable sequential objectIds starting at 1. Multiple bindings must reserve nonoverlapping ranges via firstObjectId. PrimitiveRenderBinding.Synchronize updates from the accepted simulation state. RenderSceneBuilder.CreateInstance is the lower-level typed-handle API and still requires an explicit unique nonzero objectId.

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
3. After ContactBody creation call `RigidDynamicsWorld.ValidateBody(body)` for mass/pose/velocity/angular speed. It cannot inspect dimensions before a geometry has been created.
4. Call `RigidDynamicsWorld.ValidateConfiguration(bodies, ...)` with the proposed World arguments before adopting the World. Failure retains the previous accepted owner/state. Shape success does not imply body/profile success or predict future contacts.

```csharp
var dimensions = new PhysicsVector3(Fix64.One.Raw, Fix64.One.Raw, Fix64.One.Raw);
var check = RigidGeometry.ValidatePrimitiveDimensions(RigidGeometryKind.Box, dimensions);
if (!check.IsValid) throw new InvalidOperationException(check.Message);
var shape = RigidGeometry.Box(dimensions);
```

SHAPE_DIMENSIONS reports shape, every actual dimension in metres and raw Q32.32, semantic axis names and permitted ranges. The throwing constructor and preflight share the same dimension checks.

## Text and input authoring preflight

TextCookOptions.MaximumCanvasDimension is 1024 pixels per axis, including Padding. Call options.Validate() before any native text/layout/texture is created. Then Measure the actual string; if it does not fit, explicitly Fit (which returns adjusted options), and only then Cook. Fit cannot repair a 1025px canvas or invalid padding, and cannot fit below its minimumFontSize. Use `WindowsTextRasterizer.FitWithCanvasAdvice` for a structured result: Fits=false includes RequiredCanvasWidth/Height at the minimum font, and SuggestedCanvasOptions only after a supported canvas was remeasured successfully. Explicitly adopt it after checking your UI region/viewport, or shorten/reflow and remeasure. [Small Capture and Window example](../examples/small-text/README.md) cooks text for both output sizes without implicit clipping. Wrap controls line wrapping; no automatic clipping is enabled.

```csharp
var options = new TextCookOptions(FontSize: 32, Width: 512, Height: 128);
options.Validate();
var measurement = WindowsTextRasterizer.Measure(label, options);
if (!measurement.Fits)
    options = WindowsTextRasterizer.Fit(label, options, minimumFontSize: 12);
var text = WindowsTextRasterizer.Cook(label, options);
var ui = new UiDocument();
var image = ui.AddImage("label", UiRectTransform.Fixed(0, 0, 512, 128), text.Texture);
UiLayoutFrame layout = ui.Layout(512, 128);
UiLayer layer = layout.Draw(new UiInteraction());
// Later: ui.SetImage(image, updatedText.Texture); ui.SetTransform(image, rect);
```

UiDocument has AddPanel/AddImage/AddButton, SetImage/SetTransform/SetVisible/SetEnabled/Remove and Layout; it has no text-node or string-label setter. Text is a Texture2DAsset. Use `find-api.ps1 -Type Engine.Gameplay.Scene.UiDocument` for actual member signatures and optional defaults. Keep the native text canvas size when placing the image if native text pixels are desired.

```csharp
int proposedCount = bindings.Count;
InputActionMap.ValidateBindingCount(proposedCount); // before construction
var actions = new InputActionMap(bindings); // validates every binding as well
int count = actions.BindingCount, available = actions.RemainingBindingCapacity;
```

InputActionMap.MaximumBindings remains 256 total bindings, minimum 1. ACTION_BINDINGS_LIMIT includes currentCount/minimum/maximum; count means the proposed full array, not action names. No clipping or capacity increase occurs. Count preflight does not replace individual binding validation or action-mode conflict checks.

## Physics adjustment guide

For JOINT_CCD_CONTACT_COUNT, inspect contactCount (maximum 32) and involved bodies, then reduce simultaneous contact complexity by reviewing shape kind and layout. Do not remove valid contacts or raise the limit. DYNAMICS_BOUNDS includes the failed vector and allowed raw Q32.32 component range; body validation identifies the body/shape. World Step adds tick, zero-based substep (−1 is input/pre-step), and activeProfile. Preserve the complete Message.

Review supported mass ratios (mass stays 1..16), input impulse/torque, explicitly authored damping in your Step, friction and restitution. Large friction or restitution can transfer energy into rotation; small shapes amplify angular velocity. Review primitive/compound/mesh geometry and the active discrete/CCD/stabilization profile before changing it. Damping is game-owned; this guide does not invent a World damping property. Use find-api.ps1 -Code JOINT_CCD_CONTACT_COUNT for this guide. A refusal keeps the previously accepted World; validate a new candidate and reproduce before adoption.

## Run failure receipts and rebuild

Every validated run output prefix has a sibling `.run.json` wrapper receipt, established before Build/launch. It records status and stage (Preflight, Build, ProductValidation, Launch, Frames, Completed), Build/child exit codes, requested/reached event-pump frames, wrapper diagnosticCode and the first child exceptionCode / exceptionTick when available. Missing progress or a diagnostic absent from child output stays null, never a guessed zero. Empty child stdout/stderr still leaves the stage and exit code. Logs use the same prefix (`.build.log`, `.stdout.log`, `.stderr.log`). The existing child `.smoke.json` completion contract is unchanged: normal child exit and all requested frames are still required.

GAME_RUN_PRODUCT_STALE includes a concrete quoted command for this pinned SDK and absolute game directory. Run it to create a new product generation, then launch that generation; copying an old product receipt cannot certify changed inputs. The receipt's rebuildCommand is the same command. Failed Build and launch receipts do not certify gameplay or GPU work.
