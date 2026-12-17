# Generic game skeleton

In the pinned SDK, use `find-api.ps1 -ThreeJs Reflector` for a Three.js name or `find-api.ps1 -Query 'foam advection'` for a technique.

## Edit and review the scene

Open PowerShell 7 in the game directory. Save an edit to `GameRules.cs` or the GLSL in `AuthorShaders` and run `iterate`. It starts the development session if needed and prints full-resolution PNG paths and change counts in view order.

~~~powershell
$sdk = [IO.Path]::GetFullPath((Get-Content ./sdk-path.txt -Raw).Trim(), $PWD.Path)
$session = [IO.Path]::GetFullPath('../MyGame-dev-session', $PWD.Path)
& "$sdk/dev-game.ps1" iterate -Project $PWD.Path -SessionDirectory $session -FixedTick 0
& "$sdk/dev-game.ps1" stop -SessionDirectory $session
~~~

`-Sheet` adds a grid and its difference from the previous matching sheet. `-BeforeAfter` adds a comparison of the most changed area. `-Crop '2:x,y,w,h'` adds a rectangle from view 2. `-Review` adds detailed reviews and `-ReviewReference <folder>` includes reference comparisons.

Read `SceneDraw.CaptureView` in `SetupScene` to choose each camera. Use `-Views 'wide,near'` for named presets or `-CaptureTicks '0..3'` for consecutive ticks. The capture directory contains `captures.tsv` and the images. For large static meshes, opt in by reusing a `RetainedForwardMesh` and calling `draw.Builder.AddRetainedMesh`. Find the commands with `find-api.ps1 -Code scene-capture` and the API with `find-api.ps1 -Type RenderSceneBuilder -Member AddRetainedMesh`.

Use `build-game.ps1` and `check-game.ps1 -Smoke` when checking a standalone product. Use `release-game.ps1` to build, verify and package NativeAOT for delivery. See [scene capture and delivery](../../docs/fast-edit-and-delivery.md#capture-scene-views-and-frames).

Test product input with `--input-replay input.json --out end.png --state-out end.json`. The product captures the final frame and records `GameRules.Inspect`. Use this replay and avoid synthesizing OS keyboard or mouse input. See [product input replay](../../docs/window-input.md#product-input-replay).

## Rendering and game rules

For the mapping and technique notes, see the pinned SDK's `docs/threejs-map.md` and `docs/examples-by-purpose.md`.

Windows game-skeleton enables `fxaa-v1` by default. The built-in Forward path uses it on GPU1 and GPU2. The author GLSL path uses the Forward and FXAA profile with no Bloom. `SceneLinear` post output is tone mapped and encoded before FXAA. `DisplaySrgb` post output goes directly to FXAA and stays encoded.

To opt out with built-in Forward, set `GameShell.EnableFxaa` to `false` in `GameShell.cs`. With author GLSL, implement `Engine.Rendering.Live.ISkeletonAntialiasing` on `PostModule` and add `public bool EnableFxaa => false;`, then rebuild. Restart the development host when changing the FXAA declaration. Existing games pinned to earlier SDKs keep their rendered output until their hosts are regenerated against the new SDK. The browser templates retain their previous rendering defaults. Use `find-api.ps1 -ThreeJs antialias` for the public API and example.

For Windows Forward MSAA, set `GameShell.Msaa` to `RenderMsaaSamples.Two`, `Four`, or `Eight` when using the built-in renderer. With author GLSL, implement `Engine.Rendering.Live.ISkeletonMultisampling` on `PostModule` and return the sample count from `Msaa`. Selecting MSAA removes the default FXAA pass. A device that lacks the chosen count, or a module that explicitly enables FXAA too, receives a diagnostic. See the [MSAA example](../../examples/forward-msaa/README.md).

Use `find-api.ps1 -Query 'faster'` to compare MSAA and alpha-to-coverage, RGBA16F HDR color, TAA, and two frames in flight.

The unedited skeleton's 256×256 tick-zero offscreen PPM has SHA-256 `3d987037e48f1431c41afb59f8eee800d2fcdc76bde67cfec75b54e80b475d64`. Opt-out uses the previous default image, SHA-256 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`.

During a development session, send `{"command":"resize","width":800,"height":600}` to resize the existing window without restarting the process. Client width is 320–7680 and height is 200–4320; the result reports the actual size.

Edit **GameRules.cs** to add game logic. StateData properties are automatically source-generated into Save/Load; Step receives exactly 1/64 second of game time, held buttons and press edges. SetupScene registers the scene and UpdateScene applies presentation changes from that state; Hud supplies fitted text; Inspect supplies named JSON values. There are no game rules in this template.

The default rules implement `IRetainedSceneRules`. Register resources and instances once in `SetupScene` and keep handles for `UpdateScene`. Use `AddRetainedInstances` for static groups and `ReplaceRetainedInstances` when a group's contents change. For moving groups, register with `AddInstances` in `SetupScene` and send changed rows with `SetInstanceTransforms` in `UpdateScene`. Existing rules can keep `Describe` as a compatibility entry point. Look up the example with `find-api.ps1 -ThreeJs InstancedMesh` in the pinned SDK.

For local C# edits start `dev-game.ps1 -Project <game> -SessionDirectory <new-directory>` from the pinned SDK. Send `{"command":"update","capture":"C:/path/new.ppm"}` on stdin after an edit; `{"command":"stop"}` stops. Use this session for intermediate checks; for delivery run `release-game.ps1` once for NativeAOT, full validation and ZIP. After changes run it again; an unchanged product can reuse a matching full-validation receipt. The window defaults to synchronous GPU1 with FIFO presentation; opt in to GPU2 with `shaders new-output --gpu2`. F5 writes a checkpoint, F9 restores it, Escape closes. WASD/arrows, Space, R and mouse reach Input. GameShell.Create works headless; CapturePpm uses an offscreen real renderer without a window. Run the built product with --self-test for checkpoint/rejection checks.

Root `work/` and `reference/` are for working and reference files only: game execution, Build and Cook must not read them, and the development session excludes them from inputs. Other files remain inputs, including images elsewhere. Changes in these folders are reported as `GAME_DEV_IGNORED_INPUTS`.

Development keeps the window and renderer resident for logic assembly edits. Supported method bodies use a tier 1 delta. Bodies containing lambdas, method groups, local functions, await or yield currently use tier 2, as do changes to methods, signatures, state types or additional C# files. Host and build changes, old skeletons and scripted sessions use the existing Debug CoreCLR process exchange. The resident path transfers Tick, Rules.State, previous and pending Input, and Physics through GameShell.Save/Load, and queues input arriving during an update. Tier 2 keeps the old shell through candidate Load and its first frame trial. Tier 1 checkpoints immediately before applying a delta; an exception quarantines the generation and restores the preceding successful source and checkpoint. File, network and other external side effects are not rolled back. The JSON result reports the tier, outcome, source hashes and this limitation. A process exchange transfers saved state but discards GPU History, temporal and Present state. Save validation checks format compatibility; semantic compatibility of unchanged bytes is not guaranteed. If GAME_DEV_STATE_INCOMPATIBLE is reported, the old process remains active; use {"command":"reset","capture":"C:/path/new.ppm"} to explicitly start from initial state. Development components are unavailable in Release and NativeAOT products. AuthorShaders modules can be exchanged in the development session. build-game and release-game Cook both modules with the Standard profile and include only cooked packages in the product. Regenerate older hosts with the new SDK.

Generate with **new-game.ps1 -Physics** to own a PrimitiveScene rigid World. Edit CreatePhysics in GameRules, apply inputs in Step, and use Physics.Session for commands. The shell runs a 64-tick production PhysicsPreview on an owned clone before adoption, then steps once per game tick, synchronizes poses for rendering and includes the session bytes in checkpoints. The preview covers initial no-input evolution, not every future force. Existing physics limits apply. When physics supplies the floor, omit the separate floor registration in SetupScene.

Presentation uses float coordinates; authoritative simulation remains authored state / fixed physics. Keep physics definitions stable across restore. Save version/size/hash/schema and session checks reject invalid candidates before adoption. HUD overflow reports Fit advice; no clipping or check relaxation. Windows CoreCLR / NativeAOT; no Web profile.

To start GLSL authoring, copy the SDK's `templates/game-skeleton/AuthorShaders` directory into the game. Its optional MaterialModule and PostModule use a bounded DeviceBudget and normally check only final output. The development session automatically re-checks a material that produces a non-finite value and reports the expression in `nonfiniteRecheck`. Run `find-api.ps1 -Query "NaN"`. You can select `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.PerNode)` to inspect intermediates manually, including in PostModule. The parameterless engine API still selects Standard and PerNode. For Post clock, extent, SceneColor and output boundaries, see the SDK `examples/glsl-shader/README.md` or run `find-api.ps1 -Code SHADER_NODE_BOUNDS`.

In `PostModule`, `GlslInputs.Post(graph)` provides `texture(opaqueViewDepth, uv).r` for linear view depth at any UV and `vViewDepth`, `vWorldPosition`, `vSurfaceValid`, and `cameraPosition` for the current pixel and camera. The sampler returns `1000000.0` on background pixels, where `vViewDepth` and `vWorldPosition` are zero and `vSurfaceValid` is false. Translucent surfaces leave depth untouched, so the post reads the opaque surface behind them.

For GLSL prepasses, have `PostModule` implement `ISkeletonShaderTargets`. Its `ConfigureTargets` declares `DataTexture` and `GlslTarget`, including their initial values, and uses the supplied `cookPass` with `GlslInputs.Pass` and `CompilePass`. The post binds numerical samplers by the texture or target ID. Register any named material samplers with `MaterialField` and `AuthorShaderComposition.MaterialProgramId`. To link a vertex program, implement `ISkeletonVertexMaterial` in `MaterialModule`.

In `UpdateScene(SceneDraw)`, use `SetDataTexture(id, values)` with the declared full RGBA32F extent, `SetShaderValue(passId, name, value)` with the declaration's pass ID, and `SetMaterialShaderValue(name, value)` for material uniforms. Material author uniforms start at zero. Each accepted texture update takes a snapshot during the call, and omitted values stay at their last accepted setting. Rejections appear under `inputQueue.shaderInputRejections` in the development session's `inspect` result and in the product log. Shader reloads of this composition use a fresh renderer candidate. An accepted candidate starts with its declared texture contents and cold History.

For meshes, scenes or UI beyond the Standard limits (65,536 vertices or 196,608 indices per mesh, 128 meshes or materials, 512 UI quads), have `PostModule` also implement `ISkeletonRenderBudget`. This one declaration sets the policy for `SceneDraw.Builder`, for the author pipeline and as `SceneDraw.RenderBudget`, which you pass to `new UiCanvas(width, height, draw.RenderBudget)`. A scene or UI with its own policy on a pipeline without one is rejected with `SCENE_DEVICE_BUDGET_PIPELINE_REQUIRED` or `UI_DEVICE_BUDGET_PIPELINE_REQUIRED`. See the SDK `examples/skeleton-render-budget/README.md`.

```csharp
public sealed class PostModule : ISkeletonShaderTargets, ISkeletonRenderBudget
{
    public RenderBudgetPolicy RenderBudget { get; } = new(nativeBytes: 512L << 20, inputBytes: 64L << 20);
    // ConfigureTargets and BuildShader as usual.
}
```

To capture the window after game time has passed, run the product with `--capture-view <view> <new.ppm> --capture-seconds <s> <shaders> <new-output>`. From tick 0 the host steps exactly one 1/64 s tick with empty input per presented frame, draws every frame so History and ping-pong passes advance, and reads the window back only on the frame at round(s × 64) ticks (0–600 seconds), writes the PPM and exits. The scene rules receive `<view>` as `SceneDraw.CaptureView`; the same seconds and view give the same tick sequence. Options such as `--present immediate` may follow to step faster than the display. Without `--capture-seconds` the image is tick 0. Do not request `captureDiagnostic` on every frame in your own capture code: reading the window back stalls presentation and can make each frame several times slower.

With author shaders the host shows each frame with `ForwardWindowPresenter.BeginPresent(scene, sceneId)`: it submits the frame and returns before the GPU finishes, so the next frame's Step and UpdateScene run while the GPU draws. The next `BeginPresent`, `Present`, `Resize` or capture first waits for that frame and shows it, and any renderer call in between first completes it, so the game sees the same renderer state as with `Present`. `EndPresent(captureDiagnostic: true)` completes and reads back the submitted frame. If you change the present call, keep `BeginPresent`; `Present` waits for the GPU on every frame.

`build-game.ps1` ends by running the new product's first frame (tick 0, 1280×720, with the UI that `--capture` hides) through the CPU checks. If that frame throws, for example a HUD or UI text that does not fit (`TEXT_OPTIONS`, `TEXT_LAYOUT_OVERFLOW`), the build stops with `GAME_FIRST_FRAME_REJECTED`, because a normal launch would fail the same way. Keep `--first-frame` working if you change the argument handling in `Program.cs`; otherwise the build prints `GAME_FIRST_FRAME_UNANSWERED` and the UI is not checked.
`check-game.ps1` builds the product and runs its first presented frame through the renderer's checks before distribution. Without `-Gpu`, only the CPU checks run and the GPU part is reported as `FirstFrameGpu SKIPPED`. With `-Gpu` and author shaders, the GPU part draws the scene at 512×288 without the UI overlay (the offscreen pipeline limit) and reports `FirstFrameGpuUi SKIPPED`.
For multiple material shaders, implement `ISkeletonMaterialPrograms` from `Engine.Rendering.Live` in `AuthorShaders/MaterialModule.cs.txt`. Implement `BuildMaterialPrograms()` in that file and return one `SkeletonMaterialProgram` per program. Build its fragment with `CompileMaterial` or `CompileTranslucentMaterial`, and supply a `CompileVertex` result when it needs a vertex program. The module uses `BuildMaterialPrograms` alone.

```csharp
public IReadOnlyList<SkeletonMaterialProgram> BuildMaterialPrograms() =>
[
    new("sand", BuildSand(), InitialUniforms: new Dictionary<string, float[]> { ["wetness"] = [.25f] }),
    new("water", BuildWater(), BuildWaterVertex(), MaterialIds: ["waterEdge"])
];
```

Each program claims its own material ID and its optional `MaterialIds`. Each ID belongs to one program. Unmatched scene materials use the standard shader. Register fields in `PostModule.ConfigureTargets` with the corresponding program ID. Call `draw.SetMaterialShaderValue("sand", "wetness", value)` to update all materials assigned to `sand`. Unspecified initial uniforms are zero. Add translucent instances farthest first, using identity transforms and disabling cast shadows. The host draws these instances in registration order. Inspect reports declared and frame material IDs under `inputQueue.materialPrograms` and programs with no frame instances under `inputQueue.unusedMaterialPrograms`. An accepted module reload starts the new programs and targets from their declared initial values.

Set `GameShell.AuthorRenderScale` to `0.67f` to reconstruct linear HDR before an author `DisplaySrgb` pass. Windows development marks non-finite output in magenta and reports the producer. For strict candidate rejection set `ENGINE_DEV_NONFINITE=reject`. Search either diagnostic with `find-api.ps1 -Code`.
## Cutout shadows

The generated binary skeleton selects `CoverageProjectedMip` in `skeleton-shadow-depth.txt` for authored cutout shadow Cook. A named GLSL material can supply both its color and caster coverage. Select `Coverage` to hold the authored sampling rules or `Legacy` to use the original Surface shadow shader. Rebuild the game or restart its development session after changing the setting. See the SDK's `examples/shadow-proxy-lod/README.md` for caster layers and GPU measurements.

## Main-view depth prepass

New binary skeletons set `skeleton-depth-prepass.txt` to `Main`. Set it to `Off` to disable the prepass. Existing skeletons without the file use `Off`. Rebuild or restart the development session after changing the setting.
