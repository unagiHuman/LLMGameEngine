# Development Shader replacement

This CoreCLR-only development example uses a separate SDK tool bundle. It does not add development components or iteration shaders to a game product. Run from PowerShell with a new output directory and the fixed SDK .NET host:

```powershell
$sdk = '<absolute SDK path>'
$dotnet = '<fixed .NET 10.0.403 dotnet.exe>'
$output = '<new output directory>'
& $dotnet "$sdk/tools/shader-dev/Engine.GraphicsShowcase.Live.dll" shader-dev-cook-image-check `
    --engine-root "$sdk/tools/surface-cook/root" --shaders "$sdk/shaders" `
    --output $output --worker "$sdk/tools/shader-dev-worker/slang-worker.exe"
```

The example prepares a changed post shader, builds its pipeline away from the renderer owner, retains the old image until the candidate is checked, and compares the changed image against a normal Cook. It is an offscreen example, not a first-Present benchmark. Obtain the required GPU exclusion lock in shared environments before running it. See `find-api.ps1 -Type Engine.Rendering.Live.ShaderDevelopmentReload` and `-Code SHADER_DEV_SOURCE_CHANGED` for the public entry and diagnostics.

The service is development-only: wait for `Ready`, request the configured saved file, verify a successful candidate, then use the background apply operation with the matching renderer and pass. A rejected candidate leaves the accepted version in place. The default Material path accepts the explicitly checked unbound, resource-free opaque and default straight-alpha subsets and GPU1. Alpha blend and alpha-additive pipelines are staged together; a change in their targets before commit is rejected. The separate named Material path accepts opaque programs with unchanged texture2D and Uniform declarations; other bound resources, transparent named programs, and automatic file watching require separate integration. Iteration products cannot be released; use a normal Cook for delivery.

For bounded emission-only edits on the same immutable scene and simple stateless plan, Material proof may reuse a dedicated renderer. It still draws and checks the complete candidate output, checks retained allocations on each reuse, and validates full teardown when the owner is disposed. Other cases use the original fresh-renderer proof.

For an opaque named program with existing texture bindings, invoke both operations on the renderer owner, keeping `paths.MaterialPrograms` synchronized with the returned library. Continue drawing the accepted version until `Ready` is complete:

```csharp
// Inside the development module's BuildShader; bind "image" on the Scene material.
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
var surface = shader.MaterialSurface();
var image = shader.Graph.Sample(shader.Graph.Texture2D("image"),
    shader.Graph.Input<ShaderFloat2>("uv"), shader.Graph.Constant(0f));
var emission = shader.Graph.Scale(shader.Graph.Rgb(image), shader.Graph.Constant(.2f));
return shader.Graph.BuildSurface("boundSurface", surface with { Emission = emission });
```

```csharp
var pending = renderer.BeginBackgroundBoundMaterialShader(
    programId, prepared.Material!, paths, settings, effects, scene, finiteValidatorPath);
// Poll pending.Ready on the host; on the renderer owner after it completes:
var installedLibrary = renderer.FinishBackgroundBoundMaterialShader(pending);
paths = paths with { MaterialPrograms = installedLibrary };
```

The renderer retains the existing texture images, Uniform buffers and descriptors for matching inputs. A changed declaration or a changed set of active targets is rejected; use a complete candidate reload or restart for other contracts.

When the host already has a prepared Color result and the accepted renderer, it can build the candidate from the currently exported bindings without reauthoring the entire plan:

```csharp
var accepted = await renderer.ExportColorPipelineAsync();
var candidate = ColorShaderReplacement.CreateCandidate(accepted, passId, prepared.Color!);
var result = await service.ApplyColorBackgroundAsync(prepared, renderer, candidate, passId, finiteValidatorPath);
// A successful result reports "preserved" when existing History was kept.
Console.WriteLine(result.HistoryDisposition);
```

The `CreateCandidate` helper retains the existing shape. To change the extent of an existing retained storage buffer or History, build the complete candidate plan with the changed extents and the prepared shader, then apply that plan directly. For example, the post module can sample the History and a numerical buffer:

```csharp
var graph = new ShaderGraphBuilder();
var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
var uv = graph.Input<ShaderFloat2>("uv");
var previous = graph.Sample(graph.ColorBuffer("previous"), uv, graph.Constant(0f));
var seed = graph.Sample(graph.StorageBuffer("seed"), uv, graph.Constant(0f));
return graph.Build("post", graph.Add(graph.Add(color, previous), seed));
```

The host composes the same pass and binding identities with the candidate dimensions. `seedPackage` is an already cooked Compute shader producing Float4 values; `capabilities` and `requirements` are the host's target declarations:

```csharp
ColorPipelinePlan MakeCandidate(PostShaderPackage post, int seedSize, int historySize)
{
    var target = new RenderTargetCompositionBuilder();
    target.Forward("geometry", "scene", "camera");
    var b = target.Colors;
    var seed = b.StorageBuffer("seed", new(seedSize, seedSize));
    b.Compute("seed", seedPackage, seed);
    var historySource = b.StorageBuffer("history-source", new(historySize, historySize));
    b.Compute("history-source", seedPackage, historySource);
    var history = b.History("previous", new RenderBufferExtent(historySize, historySize));
    b.StoreColorHistory(history, historySource, ShaderSemantic.LinearColor);
    var postColor = b.Shader("post", b.SceneColor, post, samples: new Dictionary<string, ColorSampleBinding>
    {
        ["previous"] = ColorSampleBinding.History(history, TextureFilter.Nearest),
        ["seed"] = ColorSampleBinding.Buffer(seed, TextureFilter.Nearest)
    });
    return target.Compile(postColor, RenderTargetProfile.WindowsLight, capabilities, requirements);
}

var candidate = MakeCandidate(prepared.Color!, seedSize: 32, historySize: 16);
var result = await service.ApplyColorBackgroundAsync(prepared, renderer, candidate, "user-post", finiteValidatorPath);
if (result.Applied)
    Console.WriteLine($"History={result.HistoryDisposition}; reset={string.Join(',', result.ResetHistories)}; recreated={string.Join(',', result.RecreatedResources)}");
else
    Console.Error.WriteLine(result.Code); // the accepted generation remains installed
```

This shape path is limited to one changed Color shader, unchanged pass and binding identities, retained buffer extents and History extents. It uses GPU1 and rejects transient resources, compute reuse, generated geometry, material fields, motion, Deferred, authored images, generic shadows, cube sampling and FSR/NIS in this path. Candidate storage and actual device budgets still apply; the private replay keeps the 256 MiB scratch limit. The shape path replays the full effect chain and rejects more than eight non-extraction steps. Unsupported requests are diagnosed; use a complete candidate reload or restart. The unchanged-shape private suffix retains its eight-step limit; `COLOR_SHADER_REPLACEMENT_DOWNSTREAM_UNSUPPORTED` includes an unsupported step or a longer replay.

`SHADER_DEV_NATIVE_NONFINITE_LITERAL` diagnoses a directly called native function whose entire expression is a scalar `asfloat` of a literal NaN or infinity bit pattern. It is not a general proof that arbitrary native expressions are finite. The complete candidate finite check remains in place. Find the entry or diagnostic with `find-api.ps1 -Type Engine.Rendering.Live.ShaderDevelopmentReload` or `-Code SHADER_DEV_NATIVE_NONFINITE_LITERAL`.

If an authoring function returns a `RenderShaderDefinition`, a development module can capture just that declaration without cooking an entire plan:

```csharp
public ShaderProgram BuildShader() => RenderAuthoringComposer.CaptureDevelopmentShader(
    composer => MyShaders.Post(composer), MyShaders.Budget());
```

Capture does not validate the candidate against a renderer; create and check the candidate before applying it as above.
