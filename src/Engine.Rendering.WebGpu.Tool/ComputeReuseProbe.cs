using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>A public common-plan example and host checks; browser dispatch reuse is checked separately.</summary>
internal static class ComputeReuseProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory)
    {
        var checks = new List<(string, bool)>();
        RenderAuthoringPlan plan = Build();
        var check = WebGpuRenderAuthoring.Check(plan);
        checks.Add(("compute-reuse-common-target-accepts-retained-chain", check.CanExecute));
        var retained = plan.InspectPasses().Where(p => p.UpdateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange).ToArray();
        checks.Add(("compute-reuse-public-plan-has-packed-luts-pair-and-frame-consumer", retained.Length == 3
            && retained.All(p => p.Kind == "compute") && retained.Single(p => p.Id == "pair").ComputePairOutputs is not null
            && plan.InspectBuffers().Select(b => b.Format).Distinct().Count() == 3
            && plan.InspectBuffers().All(b => b.Lifetime == RenderAuthoringResourceLifetime.Retained)
            && plan.InspectPasses().Single(p => p.Id == "consumer").UpdateMode == RenderAuthoringComputeUpdateMode.EveryFrame));
        var roundtrip = RenderAuthoringPlanJson.Parse(plan.CanonicalJson);
        checks.Add(("compute-reuse-plan-roundtrip-preserves-policies", roundtrip.Sha256 == plan.Sha256
            && roundtrip.InspectPasses().Count(p => p.UpdateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange) == 3));
        checks.Add(("compute-reuse-rejects-frame-transient-output", Reject(TransientOutput, "AUTHORING_COMPUTE_REUSE_RETAINED_REQUIRED")));
        checks.Add(("compute-reuse-rejects-frame-transient-dependency", Reject(() => FrameDependency(RenderAuthoringResourceLifetime.FrameTransient), "AUTHORING_COMPUTE_REUSE_FRAME_RESOURCE")));
        checks.Add(("compute-reuse-rejects-every-frame-dependency", Reject(() => FrameDependency(RenderAuthoringResourceLifetime.Retained), "AUTHORING_COMPUTE_REUSE_FRAME_RESOURCE")));

        string output = Path.Combine(directory, "compute-reuse");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output);
        using var manifest = JsonDocument.Parse(File.ReadAllText(receipt.ManifestPath));
        var ownedPlan = manifest.RootElement.GetProperty("plan");
        var passes = ownedPlan.GetProperty("passes").EnumerateArray().ToArray();
        var pair = manifest.RootElement.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "pair");
        checks.Add(("compute-reuse-cook-keeps-update-mode-and-pair-output", manifest.RootElement.GetProperty("planCanonicalJson").GetString() == plan.CanonicalJson
            && passes.Count(p => p.GetProperty("updateMode").GetString() == "WhenInputsChange") == 3
            && passes.Single(p => p.GetProperty("id").GetString() == "consumer").GetProperty("updateMode").GetString() == "EveryFrame"
            && pair.GetProperty("artifact").GetProperty("bindings").EnumerateArray().Any(b => b.GetProperty("binding").GetInt32() == 4
                && b.GetProperty("kind").GetString() == "storage-buffer")
            && pair.GetProperty("resourceLayout").GetProperty("abi").GetString() == WebGpuRenderResourceLayout.Abi));

        var viewPlan = View();
        var viewPass = viewPlan.InspectPasses().Single(p => p.Program is not null);
        checks.Add(("compute-reuse-camera-only-view-retains-44-uniform-floats", WebGpuRenderAuthoring.Check(viewPlan).CanExecute
            && viewPass.UpdateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange
            && RenderViewInputs.RequiredUniformFloatCount(viewPass.Program!) == 44));
        string viewOutput = Path.Combine(directory, "compute-reuse-view");
        Directory.CreateDirectory(viewOutput);
        File.WriteAllText(Path.Combine(viewOutput, "plan.json"), viewPlan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        var viewReceipt = await WebGpuRenderAuthoring.CookAsync(viewPlan, cooker, viewOutput);
        using var viewManifest = JsonDocument.Parse(File.ReadAllText(viewReceipt.ManifestPath));
        var viewMetadata = viewManifest.RootElement.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "camera");
        checks.Add(("compute-reuse-camera-only-cook-keeps-view-inputs-and-policy", viewManifest.RootElement.GetProperty("planCanonicalJson").GetString() == viewPlan.CanonicalJson
            && viewMetadata.GetProperty("viewUniformFloatCount").GetInt32() == 44
            && !viewMetadata.GetProperty("requiresDepth").GetBoolean()
            && viewMetadata.GetProperty("resourceLayout").GetProperty("uniformByteSize").GetInt32() == 44 * sizeof(float)));
        return checks;
    }

    private static RenderAuthoringPlan Build()
    {
        var b = new RenderAuthoringBuilder();
        var r = b.StorageBuffer("lut-r", new(2, 2), format: RenderAuthoringBufferFormat.R32Float);
        var rg = b.StorageBuffer("lut-rg", new(2, 2), format: RenderAuthoringBufferFormat.Rg32Float);
        var first = b.StorageBuffer("first", new(2, 2));
        var second = b.StorageBuffer("second", new(2, 2));
        var lut = new ShaderGraphBuilder();
        var lutProgram = lut.Build("reuseLut", lut.Scale(lut.Constant(new Vector4(1, 2, 3, 4)), lut.Uniform<ShaderFloat>("gain")));
        foreach (var (id, output) in new[] { ("lut-r", r), ("lut-rg", rg) })
            b.Compute(id, lutProgram, output, RenderAuthoringComputeUpdateMode.WhenInputsChange,
                uniforms: new Dictionary<string, float[]> { ["gain"] = [2] });

        var pair = new ShaderGraphBuilder();
        var uv = pair.Input<ShaderFloat2>("uv");
        var a = pair.Sample(pair.StorageBuffer("r"), uv, pair.Constant(0f));
        var c = pair.Sample(pair.StorageBuffer("rg"), uv, pair.Constant(0f));
        var combined = pair.Scale(pair.Add(a, c), pair.Uniform<ShaderFloat>("pairGain"));
        b.ComputePair("pair", pair.BuildComputePair("reusePair", new("first", combined), new("second", pair.Scale(combined, pair.Constant(2f)))),
            new("first", first), new("second", second), RenderAuthoringComputeUpdateMode.WhenInputsChange,
            uniforms: new Dictionary<string, float[]> { ["pairGain"] = [1] },
            samples: new Dictionary<string, RenderAuthoringSample> { ["r"] = RenderAuthoringSample.Buffer(r), ["rg"] = RenderAuthoringSample.Buffer(rg) });

        var consumer = new ShaderGraphBuilder();
        var consumerUv = consumer.Input<ShaderFloat2>("uv");
        var x = consumer.Sample(consumer.StorageBuffer("first"), consumerUv, consumer.Constant(0f));
        var y = consumer.Sample(consumer.StorageBuffer("second"), consumerUv, consumer.Constant(0f));
        var amount = consumer.Multiply(consumer.Add(consumer.Component(x, 0), consumer.Component(y, 1)), consumer.Constant(.1f));
        var color = consumer.Scale(consumer.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), amount);
        var result = b.Shader("consumer", b.SceneColor, consumer.Build("reuseConsumer", color),
            samples: new Dictionary<string, RenderAuthoringSample> { ["first"] = RenderAuthoringSample.Buffer(first), ["second"] = RenderAuthoringSample.Buffer(second) });
        return b.Build(b.ToneMap("tone", result));
    }

    private static bool Reject(Action action, string code)
    {
        try { action(); return false; }
        catch (RenderContractException error) when (error.Code == code) { return true; }
    }

    private static RenderAuthoringPlan View()
    {
        var b = new RenderAuthoringBuilder();
        var output = b.StorageBuffer("camera-lut", new(2, 2));
        var g = new ShaderGraphBuilder();
        g.RegisterNative(new("reuseEyeValue", ShaderValueType.Float4, ShaderSemantic.None,
            [new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "float4(eye,1)", [ShaderStage.Compute], ["float32"]));
        var value = g.Call<ShaderFloat4>("reuseEyeValue", null, ShaderValue.From(RenderViewShader.Eye(g)));
        b.Compute("camera", g.Build("reuseCamera", value), output, RenderAuthoringComputeUpdateMode.WhenInputsChange);
        return b.Build(b.ToneMap("tone", b.SceneColor));
    }

    private static void TransientOutput()
    {
        var b = new RenderAuthoringBuilder(); var g = new ShaderGraphBuilder();
        var output = b.StorageBuffer("out", new(2, 2), lifetime: RenderAuthoringResourceLifetime.FrameTransient);
        b.Compute("cached", g.Build("transientReuse", g.Constant(Vector4.One)), output, RenderAuthoringComputeUpdateMode.WhenInputsChange);
    }

    private static void FrameDependency(RenderAuthoringResourceLifetime lifetime)
    {
        var b = new RenderAuthoringBuilder();
        var source = b.StorageBuffer("source", new(2, 2), lifetime: lifetime);
        var output = b.StorageBuffer("out", new(2, 2));
        var producer = new ShaderGraphBuilder();
        b.Compute("source", producer.Build("frameSource", producer.Constant(Vector4.One)), source);
        var reader = new ShaderGraphBuilder();
        var value = reader.Sample(reader.StorageBuffer("source"), reader.Input<ShaderFloat2>("uv"), reader.Constant(0f));
        b.Compute("cached", reader.Build("invalidReuse", value), output, RenderAuthoringComputeUpdateMode.WhenInputsChange,
            samples: new Dictionary<string, RenderAuthoringSample> { ["source"] = RenderAuthoringSample.Buffer(source) });
    }
}
