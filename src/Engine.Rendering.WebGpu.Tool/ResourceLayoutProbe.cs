using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

internal static class ResourceLayoutProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory)
    {
        var checks = new List<(string, bool)>();
        var plan = Aliases();
        var pass = plan.InspectPasses().Single(p => p.Program is not null);
        var layout = WebGpuRenderResourceLayout.Create(pass);
        var check = WebGpuRenderAuthoring.Check(plan);
        checks.Add(("resource-layout-aliases-fit-with-independent-samplers", check.CanExecute && layout.StorageBufferBindings == 5
            && layout.Samples.Where(s => s.Kind == "colorBuffer").Select(s => s.Binding).Distinct().Count() == 1
            && pass.Samples.Values.Select(s => (s.Filter, s.Address)).Distinct().Count() > 1));
        checks.Add(("resource-layout-keeps-logical-metadata-and-moves-motion", layout.UniqueSampleBindings == 2
            && layout.MotionTableBinding == 7 && layout.Samples.Select(s => s.UniformOffset).Distinct().Count() == 7
            && layout.UniformByteSize % 16 == 0 && layout.UniformFloatCount == 6));
        var budget = check.StorageBufferBudgets.Single();
        checks.Add(("resource-layout-reports-logical-eleven-physical-five", budget.LogicalDeclaredBindings == 11
            && budget.DeclaredBindings == 5 && budget.PhysicalNamedBindings == 1));
        checks.Add(("resource-layout-plan-roundtrip-preserves-identity", RenderAuthoringPlanJson.Parse(plan.CanonicalJson).Sha256 == plan.Sha256));
        checks.Add(("resource-layout-windows-wrapper-remains-legacy", ColorShaderAuthoring.Wrap(pass.Program!, ColorShaderAuthoring.Generate(pass.Program!))
            .Contains("[[vk::binding(3,0)]] StructuredBuffer<float> uniformValues;", StringComparison.Ordinal)));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "resource-layout-aliases"));
        using var manifest = JsonDocument.Parse(File.ReadAllText(receipt.ManifestPath));
        var metadata = manifest.RootElement.GetProperty("passes")[0];
        var bindings = metadata.GetProperty("artifact").GetProperty("bindings").EnumerateArray().ToArray();
        checks.Add(("resource-layout-reflection-uniform-size-and-single-sample", bindings.Single(b => b.GetProperty("binding").GetInt32() == 3)
            .GetProperty("minBindingSize").GetInt32() == layout.UniformByteSize
            && bindings.Single(b => b.GetProperty("binding").GetInt32() == 3).GetProperty("kind").GetString() == "uniform-buffer"
            && bindings.Count(b => b.GetProperty("binding").GetInt32() == 5) == 1));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "resource-layout-aliases-warm"));
        checks.Add(("resource-layout-warm-cook-starts-no-compiler", warm.Shaders.All(s => s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        var packed = PackedPair();
        var packedReceipt = await WebGpuRenderAuthoring.CookAsync(packed, cooker, Path.Combine(directory, "resource-layout-packed-pair"));
        using var packedManifest = JsonDocument.Parse(File.ReadAllText(packedReceipt.ManifestPath));
        var pair = packedManifest.RootElement.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "pair");
        checks.Add(("resource-layout-packed-inputs-pair-keeps-second-write-binding", pair.GetProperty("artifact").GetProperty("bindings").EnumerateArray()
            .Any(b => b.GetProperty("binding").GetInt32() == 4 && b.GetProperty("kind").GetString() == "storage-buffer")
            && pair.GetProperty("samples").EnumerateArray().Select(s => s.GetProperty("binding").GetInt32()).Distinct().Count() == 2));
        return checks;
    }

    private static RenderAuthoringPlan Aliases()
    {
        var b = new RenderAuthoringBuilder(); var g = new ShaderGraphBuilder();
        var gain = g.Uniform<ShaderFloat>("gain"); var bias = g.Uniform<ShaderFloat3>("bias");
        var shift = g.Uniform<ShaderFloat2>("shift"); var uv = g.Add(g.Input<ShaderFloat2>("uv"), shift);
        var value = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var samples = new Dictionary<string, RenderAuthoringSample>();
        for (int i = 0; i < 6; i++)
        {
            string name = "alias" + i;
            value = g.Add(value, g.Sample(g.ColorBuffer(name), uv, g.Constant(0f)));
            samples[name] = RenderAuthoringSample.Color(b.SceneColor, i % 2 == 0 ? TextureFilter.Linear : TextureFilter.Nearest,
                i % 3 == 0 ? TextureAddress.Repeat : TextureAddress.Clamp);
        }
        var motion = RenderMotionShader.Sample(g, g.Motion2D("motion"), uv);
        value = g.Scale(value, g.Add(gain, g.Dot(bias, bias)));
        value = g.Scale(value, g.Select(motion.Valid, g.Constant(1f), g.Constant(.5f)));
        samples["motion"] = RenderAuthoringSample.Motion();
        var color = b.Shader("aliases", b.SceneColor, g.Build("aliasWitness", value),
            new Dictionary<string, float[]> { ["gain"] = [1], ["bias"] = [0, 0, 0], ["shift"] = [0, 0] }, samples: samples);
        return b.Build(b.ToneMap("tone", color));
    }

    private static RenderAuthoringPlan PackedPair()
    {
        var b = new RenderAuthoringBuilder();
        var usage = RenderAuthoringBufferUsage.StorageRead | RenderAuthoringBufferUsage.StorageWrite;
        var a = b.StorageBuffer("r", new(2, 2), usage, format: RenderAuthoringBufferFormat.R32Float);
        var c = b.StorageBuffer("rg", new(2, 2), usage, format: RenderAuthoringBufferFormat.Rg32Float);
        var x = b.StorageBuffer("first", new(2, 2), usage);
        var y = b.StorageBuffer("second", new(2, 2), usage);
        foreach (var (id, buffer) in new[] { ("rProducer", a), ("rgProducer", c) })
        {
            var producer = new ShaderGraphBuilder(); b.Compute(id, producer.Build(id + "Shader", producer.Constant(Vector4.One)), buffer);
        }
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv");
        var samples = new Dictionary<string, RenderAuthoringSample>();
        var value = g.Constant(Vector4.Zero);
        for (int i = 0; i < 4; i++)
        {
            string name = "packed" + i; value = g.Add(value, g.Sample(g.StorageBuffer(name), uv, g.Constant(0f)));
            samples[name] = RenderAuthoringSample.Buffer(i < 2 ? a : c, i % 2 == 0 ? TextureFilter.Linear : TextureFilter.Nearest);
        }
        b.ComputePair("pair", g.BuildComputePair("packedPair", new("first", value), new("second", g.Scale(value, g.Constant(2f)))),
            new("first", x), new("second", y), samples: samples);
        return b.Build(b.ToneMap("tone", b.SceneColor));
    }
}
