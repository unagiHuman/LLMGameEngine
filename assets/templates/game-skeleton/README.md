# Generic game skeleton

For Three.js concepts see the pinned SDK `docs/threejs-map.md` or use its `find-api.ps1 -ThreeJs MeshStandardMaterial`.

During a development session, send `{"command":"resize","width":800,"height":600}` to resize the existing window without restarting the process. Client width is 320–7680 and height is 200–4320; the result reports the actual size.

Edit **GameRules.cs** only: StateData properties are automatically source-generated into Save/Load; Step receives exactly 1/64 second of game time, held buttons and press edges. Describe builds the visible scene from that state; Hud supplies fitted text; Inspect supplies named JSON values. There are no game rules in this template.

Describe registers the whole scene every frame. The shell keeps one `RenderSceneBuilder` and runs Describe inside `RenderSceneBuilder.Declare`: a mesh whose id, metadata and vertex/index bytes equal the previous frame's is kept with its validation, and so are unchanged materials and instances; changed ones are validated and copied again; elements no longer registered are removed. Build large meshes once (for example in a field) and pass the same arrays every frame; a mesh rebuilt every frame is validated every frame. Editing a registered array in place is detected by the byte comparison.

For local C# edits start `dev-game.ps1 -Project <game> -SessionDirectory <new-directory>` from the pinned SDK. Send `{"command":"update","capture":"C:/path/new.ppm"}` on stdin after an edit; `{"command":"stop"}` stops. Use this session for intermediate checks; for delivery run `release-game.ps1` once for NativeAOT, full validation and ZIP. After changes run it again; an unchanged product can reuse a matching full-validation receipt. The window defaults to synchronous GPU1 with FIFO presentation; opt in to GPU2 with `shaders new-output --gpu2`. F5 writes a checkpoint, F9 restores it, Escape closes. WASD/arrows, Space, R and mouse reach Input. GameShell.Create works headless; CapturePpm uses an offscreen real renderer without a window. Run the built product with --self-test for checkpoint/rejection checks.

Root `work/` and `reference/` are for working and reference files only: game execution, Build and Cook must not read them, and the development session excludes them from inputs. Other files remain inputs, including images elsewhere. Changes in these folders are reported as `GAME_DEV_IGNORED_INPUTS`.

Development keeps the window and renderer resident for logic assembly edits. Supported method bodies use a tier 1 delta. Bodies containing lambdas, method groups, local functions, await or yield currently use tier 2, as do changes to methods, signatures, state types or additional C# files. Host and build changes, old skeletons and scripted sessions use the existing Debug CoreCLR process exchange. The resident path transfers Tick, Rules.State, previous and pending Input, and Physics through GameShell.Save/Load, and queues input arriving during an update. Tier 2 keeps the old shell through candidate Load and its first frame trial. Tier 1 checkpoints immediately before applying a delta; an exception quarantines the generation and restores the preceding successful source and checkpoint. File, network and other external side effects are not rolled back. The JSON result reports the tier, outcome, source hashes and this limitation. A process exchange transfers saved state but discards GPU History, temporal and Present state. Save validation checks format compatibility; semantic compatibility of unchanged bytes is not guaranteed. If GAME_DEV_STATE_INCOMPATIBLE is reported, the old process remains active; use {"command":"reset","capture":"C:/path/new.ppm"} to explicitly start from initial state. Development components are unavailable in Release and NativeAOT products. AuthorShaders modules can be exchanged in the development session. build-game and release-game Cook both modules with the Standard profile and include only cooked packages in the product. Regenerate older hosts with the new SDK.

Generate with **new-game.ps1 -Physics** to own a PrimitiveScene rigid World. Edit CreatePhysics in GameRules, apply inputs in Step, and use Physics.Session for commands. The shell runs a 64-tick production PhysicsPreview on an owned clone before adoption, then steps once per game tick, synchronizes poses for rendering and includes the session bytes in checkpoints. The preview covers initial no-input evolution, not every future force. Existing physics limits apply. Avoid drawing the same floor twice in Describe when physics supplies it.

Presentation uses float coordinates; authoritative simulation remains authored state / fixed physics. Keep physics definitions stable across restore. Save version/size/hash/schema and session checks reject invalid candidates before adoption. HUD overflow reports Fit advice; no clipping or check relaxation. Windows CoreCLR / NativeAOT; no Web profile.

GLSL subset authoring uses the same `AuthorShaders` module files. See the SDK `examples/glsl-shader/README.md` for on-demand Post clock, extent and SceneColor bindings, eager evaluation and the Material / Color output boundaries. The Material example uses a fixed clock.

In `PostModule`, `GlslInputs.Post(graph)` provides `texture(opaqueViewDepth, uv).r` for linear view depth at any UV and `vViewDepth`, `vWorldPosition`, `vSurfaceValid`, and `cameraPosition` for the current pixel and camera. The sampler returns `1000000.0` on background pixels, where `vViewDepth` and `vWorldPosition` are zero and `vSurfaceValid` is false. Translucent surfaces leave depth untouched, so the post reads the opaque surface behind them.

For GLSL prepasses, have `PostModule` implement `ISkeletonShaderTargets`. Its `ConfigureTargets` declares `DataTexture` and `GlslTarget`, including their initial values, and uses the supplied `cookPass` with `GlslInputs.Pass` and `CompilePass`. The post binds numerical samplers by the texture or target ID. Register any named material samplers with `MaterialField` and `AuthorShaderComposition.MaterialProgramId`. To link a vertex program, implement `ISkeletonVertexMaterial` in `MaterialModule`.

In `Describe(SceneDraw)`, use `SetDataTexture(id, values)` with the declared full RGBA32F extent, `SetShaderValue(passId, name, value)` with the declaration's pass ID, and `SetMaterialShaderValue(name, value)` for material uniforms. Material author uniforms start at zero. Each accepted texture update takes a snapshot during the call, and omitted values stay at their last accepted setting. Rejections appear under `inputQueue.shaderInputRejections` in the development session's `inspect` result and in the product log. Shader reloads of this composition use a fresh renderer candidate. An accepted candidate starts with its declared texture contents and cold History.

For meshes, scenes or UI beyond the Standard limits (65,536 vertices or 196,608 indices per mesh, 128 meshes or materials, 512 UI quads), have `PostModule` also implement `ISkeletonRenderBudget`. This one declaration sets the policy for `SceneDraw.Builder`, for the author pipeline and as `SceneDraw.RenderBudget`, which you pass to `new UiCanvas(width, height, draw.RenderBudget)`. A scene or UI with its own policy on a pipeline without one is rejected with `SCENE_DEVICE_BUDGET_PIPELINE_REQUIRED` or `UI_DEVICE_BUDGET_PIPELINE_REQUIRED`. See the SDK `examples/skeleton-render-budget/README.md`.

```csharp
public sealed class PostModule : ISkeletonShaderTargets, ISkeletonRenderBudget
{
    public RenderBudgetPolicy RenderBudget { get; } = new(nativeBytes: 512L << 20, inputBytes: 64L << 20);
    // ConfigureTargets and BuildShader as usual.
}
```

To capture the window after game time has passed, run the product with `--capture-view <view> <new.ppm> --capture-seconds <s> <shaders> <new-output>`. From tick 0 the host steps exactly one 1/64 s tick with empty input per presented frame, draws every frame so History and ping-pong passes advance, and reads the window back only on the frame at round(s × 64) ticks (0–600 seconds), writes the PPM and exits. Describe sees `<view>` as `SceneDraw.CaptureView`; the same seconds and view give the same tick sequence. Options such as `--present immediate` may follow to step faster than the display. Without `--capture-seconds` the image is tick 0. Do not request `captureDiagnostic` on every frame in your own capture code: reading the window back stalls presentation and can make each frame several times slower.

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
