using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

internal static class ArenaProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory)
    {
        var checks = new List<(string, bool)>();
        var plan = WebGpuArenaRecipe.Build();
        var pass = plan.InspectPasses().Single(p => p.Id == "arena-pair");
        var layout = WebGpuRenderResourceLayout.Create(pass);
        var check = WebGpuRenderAuthoring.Check(plan);
        var budget = check.StorageBufferBudgets.Single(p => p.PassId == pass.Id);
        checks.Add(("arena-eight-distinct-resources-fit-one-read-binding", check.CanExecute && layout.LayoutAbi == WebGpuRenderResourceLayout.ArenaAbi
            && layout.StorageBufferBindings == 4 && layout.ReadOnlyArenaBinding == 5 && layout.ReadOnlyArenaResources.Length == 8
            && budget.LogicalDeclaredBindings == 12 && budget.DeclaredBindings == 4));
        var owned = layout.ReadOnlyArenaResources; owned[0] = "forged";
        checks.Add(("arena-inspection-owns-resource-list-and-plan-roundtrip", layout.ReadOnlyArenaResources[0] != "forged"
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).Sha256 == plan.Sha256));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "resource-arena"));
        File.WriteAllText(Path.Combine(directory, "resource-arena", "plan.json"), plan.CanonicalJson + "\n");
        using var manifest = JsonDocument.Parse(File.ReadAllText(receipt.ManifestPath));
        var metadata = manifest.RootElement.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == pass.Id);
        var artifact = metadata.GetProperty("artifact");
        checks.Add(("arena-manifest-preserves-logical-samples-and-pair-destinations", metadata.GetProperty("samples").GetArrayLength() == 8
            && metadata.GetProperty("resourceLayout").GetProperty("readOnlyArena").GetProperty("resources").GetArrayLength() == 8
            && artifact.GetProperty("bindings").EnumerateArray().Count(b => b.GetProperty("binding").GetInt32() == 5) == 1
            && artifact.GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("binding").GetInt32() == 4 && b.GetProperty("kind").GetString() == "storage-buffer")));
        string wgsl = File.ReadAllText(Path.Combine(directory, "resource-arena", artifact.GetProperty("wgsl").GetString()!));
        checks.Add(("arena-cooked-offset-loads-and-uniform-abi", wgsl.Contains("65536", StringComparison.Ordinal)
            && artifact.GetProperty("sourceBindingAbi").GetString()!.Contains(":" + WebGpuRenderResourceLayout.ArenaAbi + ":", StringComparison.Ordinal)
            && artifact.GetProperty("bindings").EnumerateArray().Single(b => b.GetProperty("binding").GetInt32() == 3).GetProperty("minBindingSize").GetInt32() == layout.UniformByteSize));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "resource-arena-warm"));
        checks.Add(("arena-warm-cook-reuses-physical-layout-cache", warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        var colors = WebGpuArenaRecipe.BuildColor();
        var colorReceipt = await WebGpuRenderAuthoring.CookAsync(colors, cooker, Path.Combine(directory, "resource-arena-color"));
        using var colorManifest = JsonDocument.Parse(File.ReadAllText(colorReceipt.ManifestPath));
        checks.Add(("arena-vector-color-samples-lower-to-shared-scalar-storage", colorManifest.RootElement.GetProperty("passes").EnumerateArray()
            .Single(p => p.GetProperty("id").GetString() == "color-arena").GetProperty("resourceLayout").GetProperty("abi").GetString() == WebGpuRenderResourceLayout.ArenaAbi));
        return checks;
    }
}

/// <summary>A generic retained chain mixing compact numeric buffers, two arena consumers and paired outputs.</summary>
public static class WebGpuArenaRecipe
{
    public static RenderAuthoringPlan Build()
    {
        var b = new RenderAuthoringBuilder();
        var usage = RenderAuthoringBufferUsage.StorageRead | RenderAuthoringBufferUsage.StorageWrite;
        var inputs = Enumerable.Range(0, 8).Select(i => b.StorageBuffer("lut" + i, i == 0 ? new(1, 1) : i == 1 ? new(2, 1) : new RenderAuthoringBufferExtent(2, 2), usage,
            format: i == 0 ? RenderAuthoringBufferFormat.R32Float : i == 1 ? RenderAuthoringBufferFormat.Rg32Float : RenderAuthoringBufferFormat.Rgba32Float)).ToArray();
        for (int i = 0; i < inputs.Length; i++)
        {
            var g = new ShaderGraphBuilder(); var gain = g.Uniform<ShaderFloat>("gain");
            b.Compute("lut" + i, g.Build("arenaLut" + i, g.Scale(g.Constant(Vector4.One), gain)), inputs[i],
                uniforms: new Dictionary<string, float[]> { ["gain"] = [i + 1] }, updateMode: RenderAuthoringComputeUpdateMode.WhenInputsChange);
        }
        var first = b.StorageBuffer("first", new(2, 2), usage); var second = b.StorageBuffer("second", new(2, 2), usage);
        var output = b.StorageBuffer("combined", new(2, 2), usage);
        (ShaderGraphBuilder, ShaderExpr<ShaderFloat4>, Dictionary<string, RenderAuthoringSample>) Sum(RenderAuthoringStorageBuffer[] resources)
        {
            var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv"); var value = g.Constant(Vector4.Zero);
            var samples = new Dictionary<string, RenderAuthoringSample>();
            for (int i = 0; i < resources.Length; i++)
            {
                string name = "source" + i; value = g.Add(value, g.Sample(g.StorageBuffer(name), uv, g.Constant(0f)));
                samples[name] = RenderAuthoringSample.Buffer(resources[i], i % 2 == 0 ? TextureFilter.Linear : TextureFilter.Nearest,
                    i % 3 == 0 ? TextureAddress.Repeat : TextureAddress.Clamp);
            }
            return (g, value, samples);
        }
        var (pairGraph, pairValue, pairSamples) = Sum(inputs);
        b.ComputePair("arena-pair", pairGraph.BuildComputePair("arenaPair", new("first", pairValue), new("second", pairGraph.Scale(pairValue, pairGraph.Constant(2f)))),
            new("first", first), new("second", second), samples: pairSamples, updateMode: RenderAuthoringComputeUpdateMode.WhenInputsChange);
        var (consumerGraph, consumerValue, consumerSamples) = Sum([first, ..inputs.Take(7)]);
        b.Compute("arena-consumer", consumerGraph.Build("arenaConsumer", consumerValue), output, samples: consumerSamples, updateMode: RenderAuthoringComputeUpdateMode.WhenInputsChange);
        var color = new ShaderGraphBuilder(); var sampled = color.Sample(color.StorageBuffer("result"), color.Input<ShaderFloat2>("uv"), color.Constant(0f));
        var result = b.Shader("arena-color", b.SceneColor, color.Build("arenaColor", color.Scale(color.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), color.Component(sampled, 0))),
            samples: new Dictionary<string, RenderAuthoringSample> { ["result"] = RenderAuthoringSample.Buffer(output) });
        return b.Build(b.ToneMap("tone", result));
    }
    public static RenderAuthoringPlan BuildColor()
    {
        var b = new RenderAuthoringBuilder(); var inputs = new List<RenderAuthoringColor> { b.SceneColor };
        for (int i = 0; i < 7; i++)
        {
            var producer = new ShaderGraphBuilder();
            inputs.Add(b.Shader("color" + i, b.SceneColor, producer.Build("colorProducer" + i,
                producer.Scale(producer.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), producer.Constant(i + 1f)))));
        }
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv"); var value = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var samples = new Dictionary<string, RenderAuthoringSample>();
        for (int i = 0; i < inputs.Count; i++)
        {
            string name = "color" + i; value = g.Add(value, g.Sample(g.ColorBuffer(name), uv, g.Constant(0f)));
            samples[name] = RenderAuthoringSample.Color(inputs[i], i % 2 == 0 ? TextureFilter.Linear : TextureFilter.Nearest);
        }
        return b.Build(b.ToneMap("tone", b.Shader("color-arena", b.SceneColor, g.Build("colorArena", value), samples: samples)));
    }
}
