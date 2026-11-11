# Getting started

[GPU2 local-window presentation](gpu2-local-window.md) documents supported paths, diagnostics and lightweight timing. New `game-skeleton` games use synchronous GPU1/FIFO by default; pass `--gpu2` after the shader and output arguments of the built product to opt in. Previously generated games keep their existing code and defaults. Two heavy-scene pairs on an earlier build averaged 25.41–26.23 ms on GPU1 versus 18.56–19.31 ms on GPU2 for B, and 40.38–42.66 ms versus 23.76–24.80 ms for tidal-cove; one tidal GPU2 run overlapped another build. These numbers do not guarantee performance for your game. In three 30-second light-scene pairs on the final implementation, input-to-Present averaged 15.05–15.21 ms on GPU1 versus 33.29–33.78 ms on GPU2. This measures a host Present receipt, not physical input or scanout latency; the additional latency is why GPU2 is opt-in.

[Start with the generic state-checkpoint example](../examples/state-checkpoint/README.md): one state connects Step → display → Inspect → Save/Load. [Window-free capture](../examples/offscreen-capture/README.md) reads that same state.

Start with `../find-api.ps1 -Type RenderPipelineSettings`, `-Type Engine.Gameplay.Scene.UiDocument`, `-Category "UI / Text"` or `-Code SHAPE_DIMENSIONS`. This returns matching public signatures/defaults, examples and related diagnostics without reading the whole index. `-Json` gives structured output; `-Limit` / `-MaxMembers` explicitly expand truncated results. `-Category Templates` lists exact template paths (also in SDK README and the index), including their actual .cs.template / .csproj.template extensions.

Create with new-game.ps1 -Template scene-window -Name MyGame, build with build-game.ps1 -Project MyGame.
PowerShell 7 and the fixed .NET SDK 10.0.401 are required. The wrappers resolve its host; -Dotnet selects it explicitly.

Keep one authoritative game state. Step reads input and updates it; rendering and Inspect read that state. Save serializes the same state, and Load validates a candidate before adopting it. Persist phase and previous input when they affect the next Step. Renderer, camera and other state owners need explicit checkpoints if they must resume.

## Find the pinned SDK from any directory

See [Find the pinned SDK from any directory](sdk-location.md).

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

See [physics preview](physics-preview.md) before adopting a World.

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

## Visual building blocks

These public authoring components are explicit passes, not automatic scene effects. Search the SDK with `find-api.ps1 -Type <name>` or `-Code <diagnostic>`; inspect each target before assuming support. The authoring catalog's `--shader catalog --layer visual` lists focused visual entries; select an ID for its complete example and diagnostics. [Coastal water parts](../examples/coastal-water/README.md) shows `CoastalWaterPreset.BuildGeometry`, FFT, runup, film and surface calls. `ShaderGraphBuilder.DeclareWorldPosition` is an author assertion for already-world numerical coordinates; it does not transform View or local coordinates, and rejects existing non-numeric meanings. For coastal composition the numerical height and tangents must already describe absolute world Y and world X/Z derivatives; a transformed position alone is insufficient.

```csharp
// c is the RenderAuthoringComposer; view and donor belong to its same deferred view.
var ocean = OceanFftAuthoring.Build(new OceanFftSettings());
var water = WaterSurfaceAuthoring.Build(c, view, donor, "water");
var skyColor = AtmosphereSkyAuthoring.Build(c, view, view.Color, "sky", sky, new AtmosphereSolarDiscSettings()).Output;
var clouds = VolumetricCloudAuthoring.Build(c, view, "cloud", new VolumetricCloudOptions());
var fog = VolumeFogAuthoring.Build(c, view, "fog", new VolumeFogOptions());
var bloom = MultiScaleBloomAuthoring.Build(c, "bloom", view.Color);
var jitter = CameraJitter.Halton8(frameIndex);
```

These are independent minimal calls, not a connected pipeline: use the previous linear HDR output as the next input. The water donor must exclude water (`WATER_BACKGROUND_EXCLUSION_REQUIRED`); scene reflection also requires the same registered view (`WATER_REFLECTION_SAME_VIEW_LAYER_REQUIRED`). Caustics needs current wave height and derivatives plus receiver and sun data (`WATER_CAUSTICS_MEANING`). Sky, cloud and fog require same-owner inputs (`COLOR_PLAN_OWNER`); bloom requires linear HDR (`MULTISCALE_BLOOM_COLOR_SPACE`). FFT sizes outside 8/16/32/64/128/256 fail `OCEAN_FFT_RESOLUTION`. Cloud, fog and bloom each need explicitly connected resources and appropriate capacity.

For FXAA, `RenderPipelineSettings.Fxaa` controls the built-in explicit-pipeline path; the existing default is false. For direct `ForwardRenderer.CreateDefault`, opt in separately by setting `ForwardShaderPaths.DefaultFxaaCompute` to this SDK's `shaders/forward-fxaa.comp.spv`. A null path keeps the original graph. The opt-in filters the encoded Forward image including legacy UI rectangles, then draws an explicitly configured image/text UI overlay afterwards; it needs a graphics+compute queue. The fixed shader hash is checked. `RenderTargetProfile.WindowsStandard` and `WindowsDeferred` include `fxaa-v1` for profile composition. TAA is not a profile selection: `TemporalAntiAliasing.Resolve` and `CameraJitter.Halton8` are low-level pieces, requiring declared color/depth History, motion and reset behavior. Enabling `taa-v1` in a profile is rejected with `TARGET_IMPLEMENTATION_UNSUPPORTED`; requiring it without enabling a supported implementation yields `TARGET_REQUIREMENT_UNSATISFIED`. Jitter alone is not TAA. These statements do not certify WebGPU or a particular device.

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

See [Text and input authoring preflight](text-input-preflight.md).

## Physics adjustment guide

See [Physics adjustment guide](physics-adjustment-guide.md).

## Run failure receipts and rebuild

See [Run failure receipts and rebuild](run-receipts.md).

## Fast edit and full delivery

For a browser-surface game, use `build-game.ps1 -Project <game> -Runtime CoreCLR -PreviousCookedDirectory <accepted-render-generation>` for daily edits, then run/capture the new product. The SDK re-exports current authoring declarations before checking the previous generation; a mismatch, unrecognized generation, SDK/tool/device change or damaged product runs a new Cook. Its sibling `.cook-reuse.json` is an acceleration receipt, not a release receipt. Use a new output directory every time. `-CookedDirectory` is a distinct explicit pre-cooked input and cannot be combined with `-PreviousCookedDirectory`.

For a shader/scene-only change use `cook-game.ps1 -Project <game> -OutputDirectory <new-generation> -PreviousCookedDirectory <accepted-generation>`. `--reload <generation>` / R is implemented by the browser-surface Windows host; a custom host must implement the same contract. Scene/device budgets and diagnostic entry: `examples/device-budget/README.md` and `find-api.ps1 -Type Engine.Rendering.RenderBudgetPolicy`. A `GAME_COOK_REUSE_MISS` is a safe re-Cook, while `SHADER_OUTPUT_EXISTS` asks for a new generation path.

The browser-surface template also has an explicit local trial host: `dev-game.ps1 -Project <game> -SessionDirectory <new-directory>`. Send one JSON line on stdin, for example `{"command":"update","capture":"C:/path/new.png"}`; `{"command":"stop"}` ends the session. It does not watch files. The trial Cook uses iteration shaders. A matching change to the emission literal in the otherwise unmodified generated `SurfaceRecipe.cs`, or a change to `plan.json` / `scene.json` in an explicit `-AuthoringDirectory`, is cooked and passed to the existing candidate Reload. A generated Cook contains a `plan.json` and `scene.json` that can be copied to a separate authoring directory. The live host owns its camera and sphere LOD; changing those fields in the document is refused with `GAME_DEV_REBUILD_REQUIRED` instead of silently ignoring them. `-FixedTick 10` fixes the draw tick for repeatable local captures. All other source changes produce `GAME_DEV_REBUILD_REQUIRED`, rebuild, and restart. The generated desktop restart restores its camera, tick and desktop scene switches; it does not restore arbitrary game state or GPU History. A custom game's host needs its own integration. Failed candidates leave the accepted generation in use. Development products omit the product receipt and cannot be used through `run-game.ps1` as release products. This local workflow does not replace Release, NativeAOT, verification or packaging.

When a complete generation cannot be reused, browser-surface Cook uses the game's `.cache/shader/native` persistent shader cache with the unchanged compatibility `ShaderCookCacheBudget` and `.cache/shader/web` with the existing WebGPU cache policy. `GAME_SHADER_CACHE_NATIVE` and `GAME_SHADER_CACHE_WEB` report validated hits, misses, rejected entries and compiler starts. Corrupt entries are rejected and recompiled; the previous accepted render generation is not replaced. For an uncached comparison, use `cook-game.ps1 -NoShaderCache` without `-PreviousCookedDirectory`. The WebGPU cache retains its existing per-artifact checks but currently has no aggregate retention budget or automatic eviction; its game-owned cache directory can grow as shader content changes.

Daily `check-game.ps1` / Build or capture `summary.json` is not a distribution receipt. For delivery, publish NativeAOT and run the game's complete verification and archive checks, including the original audit, input and post-ZIP comparisons; do not use daily checks as a substitute. A game must supply its own full validation and packaging scripts; for Coastal Shallows these are `build-product.ps1`, `verify.ps1`, and `package-zip.ps1`. This SDK does not certify arbitrary game-specific validation.

`package-game.ps1 -ProductDirectory <product> -Receipt <receipt> -OutputZip <new-zip> -FullValidationScript <adapter.ps1> -PackageVerificationScript <adapter.ps1>` is a distribution entry. It rejects daily receipts before either adapter runs. It requires a game-owned receipt with `receiptKind: distribution-validation`, `distributionValidated: true`, `status: passed` and the matching absolute `productDirectory`, followed by both mandatory game-owned adapters. The full-validation adapter receives `-ProductDirectory`; the package adapter receives `-ProductDirectory` and `-OutputZip`. Each adapter must exit nonzero for every failed original audit, input, archive or post-ZIP test. Existing game scripts may need adapters that inspect their result JSON as well as exit codes; for example, Coastal Shallows' scripts write pass fields and cannot be treated as passing solely on exit code. Receipt fields are not a security signature or a substitute for those checks; the SDK does not create a general distribution receipt.

For a game-owned PowerShell build script that invokes several SDK-bound `dotnet` builds in one flow, `invoke-verified-sdk.ps1 -Project <game> -Script <script.ps1> -ScriptArgumentsJson <json-string-array>` can share the SDK verification within that one invocation. On Windows it first holds read-only handles for every SDK payload file and manifest, performs the existing complete SDK hash and inventory verification, and keeps the handles until the child script exits. Existing inner SDK receipt checks still enumerate the SDK and fall back to complete verification for an added, removed or otherwise changed input. The handles prevent writes, deletion and replacement of the verified files during this flow, including a same-size, same-mtime modification. If the handles cannot be obtained, the wrapper still performs a full verification at entry, clears its receipt and runs the child with the original per-build full checks. It never reuses a receipt across invocations. This only shares SDK verification; it does not reuse or skip the game's validation, GPU audit, product hashes, ZIP checks or distribution receipt. Scripts that already use `build-game.ps1` get its own one-build verification and do not benefit from wrapping that single build.

For a game-owned persistent Shader Cook whose existing C# constructor uses the compatibility budget, `invoke-verified-sdk.ps1 -ShaderCacheFileBytes 2097152` explicitly selects a 2 MiB per-file cache budget for that child process. The wrapper explicitly directs it to the game's separate `.cache/sdk-flow-shader` directory, preserving the game's original cache root, and the cooker uses a budget-qualified namespace there. Entry, memory and persistent totals and all content/ABI checks remain unchanged. An explicitly constructed `ShaderCookCacheBudget` still takes precedence; the default remains unchanged without the option. The child reports `GAME_SHADER_CACHE_EXPLICIT_BUDGET`; invalid values are rejected with `AUTHORING_CACHE_BUDGET_POLICY`. This option does not change the chosen Shader profile or make iteration products releasable.

The flow option preserves the compatibility constructor's cache-capacity behavior: exceeding its memory limits is rejected, and reaching its persistent cache capacity reports the original failure instead of silently retiring cache entries. An explicit C# budget retains its existing retirement behavior.

For local Shader trials, `cook-game.ps1 -ShaderIteration` selects Slang `-O0`; the normal default remains `-O2`. `build-game.ps1 -ShaderIteration` performs a local CoreCLR Debug build and Cook. C# authoring can explicitly construct `ShaderDevelopmentCooker` with `ShaderCookProfile.Iteration`. Iteration Shader bytes carry a marker, use separate cache keys, and report `GAME_SHADER_ITERATION_ACTIVE` when read by Vulkan or WebGPU. `GAME_SHADER_ITERATION_NOT_RELEASABLE` rejects marked Shader products at Release/NativeAOT build, full verification and distribution/archive entry points. Use `verify-game.ps1 -ProductDirectory <product> -FullValidationScript <adapter.ps1>` for the full game-owned verification with this guard; it still runs the entire supplied adapter. These scans identify SPIR-V, marked WGSL, DPV and TPB bytes in the checked directory or ZIP even when a custom game renames the file; they do not replace the game's original checks or its runtime resource budgets.

Browser-surface Cook keeps its exporter compiler intermediates under the game's `.cache/render.work/exporter`. The exporter still executes for every generation and remains the authority for Plan and Scene. Its input file bytes are hashed before and after Build; changed inputs force a rebuild even when their modification time is unchanged. `ENGINE_BUILD_TIMING=1` prints optional Build and Cook stage durations for diagnosis.

The wrapper keeps compatibility, explicit-budget, iteration, and iteration-with-budget Shader caches in separate directories. If an older SDK left budget namespaces under the compatibility cache, `GAME_SHADER_CACHE_NAMESPACE_SPLIT` reports a one-time cold compatibility cache in a separate directory; the old cache is retained. This avoids repeated cache publication rejection without changing any cache budget or validation.

Cook diagnostics: `ShaderDevelopmentCooker.CacheHits` counts in-process memory hits; `PersistentCacheHits`, `PersistentCacheMisses`, `PersistentCacheWriteFailures` and `PersistentCacheLastDiagnostic` report the separate disk cache. `InspectCpuWork()` also reports compiler starts and time. Compatibility disk-cache files are bounded to 1 MiB each; a larger product is cooked normally when it cannot be cached. An explicitly budgeted `ShaderCookCacheBudget` can be selected when the game's declared limits allow it; it does not alter the compatibility default or skip product validation.

For `cook-game.ps1`, select an explicit per-file native cache budget with `-ShaderCacheFileBytes 2097152`; the entry, memory and persistent budgets remain the compatibility values. Invalid combinations fail with `AUTHORING_CACHE_BUDGET_POLICY`. A file larger than the selected budget produces `AUTHORING_PERSISTENT_CACHE_FILE_LIMIT` with its required bytes and an example; the successfully cooked product remains owned even when cache publication fails. `GAME_SHADER_CACHE_NATIVE` distinguishes in-memory hits, persistent hits/misses and oversize writes. `CacheHits` on an authoring result retains its existing in-memory meaning; `PersistentCacheHits`, `PersistentCacheMisses`, `PersistentCacheOversizeWrites`, and `PersistentCacheOversizeDiagnostic` report the separate disk activity for that job.

For example, a game that explicitly accepts up to 2 MiB per cache file can opt in without changing the compatibility default:

```csharp
var cacheBudget = new ShaderCookCacheBudget(
    fileBytes: 2 * 1024 * 1024, entryBytes: 32L << 20,
    memoryBytes: 64L << 20, persistentBytes: 256L << 20,
    memoryEntries: 32, persistentEntries: 256);
using var cooker = new ShaderDevelopmentCooker(engineRoot, newCookDirectory,
    persistentCacheDirectory, ShaderCookReflectionEncoding.CompilerJson, cacheBudget);
```

Use a new Cook output directory for each generation and a persistent cache directory owned by the game. Explicit budgets can retire old cache entries; returned products keep their ownership. The file, entry, memory and disk budgets must satisfy `ShaderCookCacheBudget`'s validation, and this only allows caching a larger product; it does not change Shader input or device limits.

`GAME_COOK_REUSE_KEY` reports the previous and current component hashes (not their underlying values). Receipts from before component diagnostics have no component hashes and conservatively cause a new Cook.
