# API authoring reference

## Short API reference

**Shader expressions:** use `Engine.Rendering.ShaderExpressionCompiler` to bind typed graph values and sampled resources, then compile a bounded multiline `let` expression to `ShaderExpr<T>`. It creates ordinary graph nodes and never adds a native function or strips semantics. See [the expression example](../examples/shader-expression/README.md), `find-api.ps1 -Type Engine.Rendering.ShaderExpressionCompiler` or `find-api.ps1 -Code SHADER_NATIVE_DECLARATION`. Construct a separate candidate graph and discard it on a diagnostic.

**Tonemap / exposure:** `RenderAuthoringBuilder.ToneMap(id, linearColor)` keeps the existing Reinhard display pass. Pass `ToneMapOperator.AcesFilmic` explicitly for the direct authoring-plan path, or call `RenderAuthoringComposer.SetToneMap(ToneMapOperator.AcesFilmic, exposure)` inside a profile composition. The latter saves the finite exposure (0.01–16) and replaces the final pass; it does not also use `RenderPipelineSettings.Exposure`, Contrast or Saturation. A changed exposure requires a new candidate. The old profile path keeps the existing Reinhard/settings behavior. See the [tonemap example](../examples/tonemap/README.md), `find-api.ps1 -Type ToneMapOperator`, or `-Code TONEMAP_OPERATOR_UNSUPPORTED`.

Start here, then copy a generic example. Names below are fully qualified; variables such as `shaderPaths`, `frameInput` and `world` mean your cooked shader paths and accepted state. Use the [state example](../examples/state-checkpoint/README.md), [physics preview](../examples/physics-preview/README.md), [small text](../examples/small-text/README.md) or [offscreen example](../examples/offscreen-capture/README.md) for complete setup. Use `find-api.ps1 -Type <full name> -Member <name>` for details; the full index is a reference, not required starting material.

**Scene and geometry — Engine.Gameplay.SceneGraph / Engine.Rendering.RenderSceneBuilder**

`SCENE_BUILDER_CAPACITY` reports the current registration count and the compatible limit. Register a mesh and material once, then call `builder.AddInstance(id, meshId, materialId, world, objectId)` for each object, with distinct nonzero object IDs. For genuinely distinct resources, opt in explicitly with `new RenderSceneBuilder(new RenderBudgetPolicy(nativeBytes: 256L * 1024 * 1024, inputBytes: 32L * 1024 * 1024))` and a compatible DeviceBudget pipeline; choose budgets from the actual workload and device, as in [the DeviceBudget example](../examples/device-budget/README.md). The example numbers do not certify that a particular device can fit them. Keep the accepted scene if a candidate is rejected. `MATERIAL_FIELD_BINDING` lists the declared and bound field names; compare `MaterialShaderAuthoring.FieldResources(program)` with `MaterialProgramBinding.Fields` and bind each declared name exactly. These checks and limits are unchanged. `MATERIAL_FIELD_EXTENT` names the requested dimensions. The standard field allows 1..512 per axis, or a `LayerRows` atlas (2..4 slices, total height at most 1024). Select an explicit `RenderBudgetPolicy` before declaring a larger retained field and include its storage, mip levels, and staging in the budget. `COLOR_PLAN_UNIFORMS` lists the declared uniforms, the supplied initial values and the missing and unexpected names; give one initial value per declared uniform. In a game-skeleton, `GlslInputs.Post` supplies `glslTime` and `glslResolution` when used. For an author uniform, bind its matching GLSL type, provide its initial value in `SkeletonPostPass.Uniforms`, and use `SceneDraw.SetPostShaderValue` in `UpdateScene`.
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
if (!fit.Fits) throw new Engine.Assets.TextAssetException(fit);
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

**GLSL subset:** `ShaderGlslCompiler` compiles GLSL to the owned typed graph. Set `glsl.PreferRuntimeBranches = true` before compiling a Windows Vulkan material fragment, post shader or authored pass to prefer GPU branches for plain `if`/`else`, including small arithmetic branches. `SHADER_GLSL_CONTROL_EAGER` identifies branches that still evaluate both paths and explains how to move derivatives before the branch or preserve cutout coverage. The standard Post helper binds the clock, output extent and SceneColor only when used. [GLSL shader modules](../examples/glsl-shader/README.md)
