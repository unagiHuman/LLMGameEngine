using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int PairWidth = 8, PairHeight = 4;
    private static readonly string[] PairTensors = ["user-buffer-first", "user-buffer-second", "user-buffer-sum"];
    private sealed record PairDefinitions(RenderShaderDefinition Pair, RenderShaderDefinition Sum, RenderShaderDefinition Display,
        RenderShaderParameter<ShaderFloat> Gain, RenderShaderParameter<ShaderFloat> SecondGuard);

    private static int ComputePairRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            ComputePairCpuChecks();
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            PairBindingCpu(cooker, output);
            if (gpu) { PairGpu(cooker, options["--shaders"], output, report); report.GpuStatus = "passed"; }
            Check("compute-pair-scope", true, "Named RGBA32F two-output numerical Compute; same extent/lifetime, shared native expression, one retained generation and owned cold restore. No speed or whole-volume quality claim.");
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static PairDefinitions PairDefinition(RenderStorageBuffer first, RenderStorageBuffer second, RenderStorageBuffer sum,
        float gain = 1f, float secondGuard = 1f)
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var g = shader.Graph;
        var gainParameter = shader.Uniform("gain", gain); var guard = shader.Uniform("secondGuard", secondGuard);
        g.RegisterNative(new("pairKernel", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("gain", ShaderValueType.Float)],
            "float4(uv.x*uv.x+0.25,uv.y*uv.y+0.5,uv.x*uv.y+0.75,1.0)*gain", [ShaderStage.Compute], ["float32"]));
        var shared = g.Call<ShaderFloat4>("pairKernel", null, ShaderValue.From(g.Input<ShaderFloat2>("uv")), ShaderValue.From(gainParameter.Expression));
        var divisor = g.Compose(g.Broadcast(guard.Expression), guard.Expression);
        var other = g.Divide(g.Add(shared, g.Constant(new Vector4(.5f, .25f, .125f, .0625f))), divisor);
        var definition = shader.BuildComputePair("pairTransport", new("first", shared), new("second", other));
        var consumer = new RenderShaderBuilder(RenderShaderKind.Compute); var cg = consumer.Graph;
        var uv = cg.Input<ShaderFloat2>("uv");
        var a = cg.Sample(consumer.Buffer("first", first, TextureFilter.Nearest), uv, cg.Constant(0f));
        var b = cg.Sample(consumer.Buffer("second", second, TextureFilter.Nearest), uv, cg.Constant(0f));
        var consumed = consumer.Build("pairSum", cg.Add(cg.Scale(a, cg.Constant(.25f)), cg.Scale(b, cg.Constant(.5f))));
        var display = new RenderShaderBuilder(); var dg = display.Graph;
        var color = dg.Sample(display.Buffer("sum", sum, TextureFilter.Nearest), dg.Input<ShaderFloat2>("uv"), dg.Constant(0f));
        var displayed = display.Build("pairDisplay", dg.Compose(VolumeFogShader.LinearRadiance(dg, dg.Rgb(color)), dg.Constant(1f)));
        return new(definition, consumed, displayed, gainParameter, guard);
    }

    private static RenderColor PairCompose(RenderAuthoringComposer composer, Action<PairDefinitions> capture,
        float gain = 1f, float secondGuard = 1f)
    {
        var scene = composer.Forward("scene", "world", "view");
        var first = composer.Resources.StorageBuffer("first", new(PairWidth, PairHeight));
        var second = composer.Resources.StorageBuffer("second", first.Extent);
        var sum = composer.Resources.StorageBuffer("sum", first.Extent);
        var definitions = PairDefinition(first, second, sum, gain, secondGuard); capture(definitions);
        composer.ComputePair("pair", definitions.Pair, new("first", first), new("second", second), RenderComputeUpdateMode.WhenInputsChange);
        composer.Compute("sum", sum, definitions.Sum, RenderComputeUpdateMode.WhenInputsChange);
        return composer.Color("display", scene.Color, definitions.Display);
    }

    private static void PairBindingCpu(ShaderDevelopmentCooker cooker, string output)
    {
        var initial = new ColorPipelineBuilder(); var a = initial.StorageBuffer("first", new(PairWidth, PairHeight));
        var b = initial.StorageBuffer("second", a.Extent); var sum = initial.StorageBuffer("sum", a.Extent);
        var definition = PairDefinition(a, b, sum); var package = cooker.Cook(definition.Pair).Package;
        void Bind(ColorPipelineBuilder builder, RenderStorageBuffer first, RenderStorageBuffer second)
            => builder.ComputePair("pair", package, new("first", first), new("second", second),
                RenderComputeUpdateMode.WhenInputsChange, definition.Pair.Uniforms);
        initial.ComputePair("pair", package, new("first", a), new("second", b), RenderComputeUpdateMode.WhenInputsChange, definition.Pair.Uniforms);
        // Register the third declared buffer through a real consumer of both pair outputs.
        var sumPackage = cooker.Cook(definition.Sum).Package;
        initial.Compute("sum", sumPackage, sum, RenderComputeUpdateMode.WhenInputsChange, definition.Sum.Uniforms, definition.Sum.Samples);
        var plan = initial.Build(initial.ToneMap("tone", initial.SceneColor));
        var inspected = plan.Inspect().Single(p => p.Id == "user-pair");
        Check("compute-pair-binding-inspection", plan.UsesComputePairOutputs && inspected.ComputeOutputs is { Length: 2 } names
            && names[0] == new RenderComputeOutputInspection("first", a.ResourceId) && names[1] == new RenderComputeOutputInspection("second", b.ResourceId),
            "One public numerical pass exposes two exact ordered output bindings.");
        string json = ColorPipelineJson.Write(plan), path = Path.Combine(output, "pair-plan.json"); File.WriteAllText(path, json, new UTF8Encoding(false));
        Check("compute-pair-plan18-roundtrip", json.Contains("\"schemaVersion\": 18", StringComparison.Ordinal)
            && ColorPipelineJson.Write(ColorPipelineJson.Load(path)) == json,
            "The new named outputs and retained reuse policy roundtrip only through Plan18.");
        Reject("compute-pair-binding-single-entry", () =>
        { var builder = new ColorPipelineBuilder(); builder.Compute("single", package, builder.StorageBuffer("single", new(PairWidth, PairHeight)), definition.Pair.Uniforms); });
        Reject("compute-pair-binding-order", () =>
        { var builder = new ColorPipelineBuilder(); var first = builder.StorageBuffer("first", a.Extent); var second = builder.StorageBuffer("second", a.Extent);
            builder.ComputePair("pair", package, new("second", first), new("first", second), uniforms: definition.Pair.Uniforms); });
        Reject("compute-pair-binding-owner", () =>
        { var builder = new ColorPipelineBuilder(); Bind(builder, builder.StorageBuffer("first", a.Extent), b); });
        Reject("compute-pair-binding-alias", () =>
        { var builder = new ColorPipelineBuilder(); var first = builder.StorageBuffer("first", a.Extent); Bind(builder, first, first); });
        Reject("compute-pair-binding-extent", () =>
        { var builder = new ColorPipelineBuilder(); Bind(builder, builder.StorageBuffer("first", a.Extent), builder.StorageBuffer("second", new(PairWidth + 1, PairHeight))); });
        Reject("compute-pair-binding-lifetime", () =>
        { var builder = new ColorPipelineBuilder(); Bind(builder, builder.StorageBuffer("first", a.Extent), builder.StorageBuffer("second", a.Extent, lifetime: RenderResourceLifetime.FrameTransient)); });
        Reject("compute-pair-binding-format", () =>
        { var builder = new ColorPipelineBuilder(); Bind(builder, builder.StorageBuffer("first", a.Extent), builder.StorageBuffer("second", a.Extent, format: RenderBufferFormat.Rg32Float)); });
        var recovery = new ColorPipelineBuilder(); var recoverA = recovery.StorageBuffer("first", a.Extent); var recoverB = recovery.StorageBuffer("second", a.Extent);
        Reject("compute-pair-binding-failure-before-registration", () => recovery.ComputePair("pair", package,
            new("first", recoverA), new("wrong", recoverB), uniforms: definition.Pair.Uniforms));
        Bind(recovery, recoverA, recoverB);
        Check("compute-pair-binding-recovery", recovery.Build(recovery.ToneMap("tone", recovery.SceneColor)).Inspect().Count(p => p.Id == "user-pair") == 1,
            "A rejected second binding reserves neither writer nor pass ID; the complete pair can then register once.");
    }

    private static float[][] PairExpected(float gain)
    {
        var first = new float[PairWidth * PairHeight * 4]; var second = new float[first.Length]; var sum = new float[first.Length];
        for (int y = 0; y < PairHeight; y++) for (int x = 0; x < PairWidth; x++)
        {
            float u = (x + .5f) / PairWidth, v = (y + .5f) / PairHeight; int i = (y * PairWidth + x) * 4;
            first[i] = (u * u + .25f) * gain; first[i + 1] = (v * v + .5f) * gain;
            first[i + 2] = (u * v + .75f) * gain; first[i + 3] = gain;
            second[i] = first[i] + .5f; second[i + 1] = first[i + 1] + .25f; second[i + 2] = first[i + 2] + .125f; second[i + 3] = first[i + 3] + .0625f;
            for (int c = 0; c < 4; c++) sum[i + c] = first[i + c] * .25f + second[i + c] * .5f;
        }
        return [first, second, sum];
    }
    private static void PairOracle(string id, PipelineDevelopmentSession session, float gain)
    {
        var expected = PairExpected(gain); double maximum = 0d; bool valid = true;
        for (int t = 0; t < PairTensors.Length; t++)
        {
            var actual = session.ReadPipelineTensor(PairTensors[t]); valid &= actual.Length == expected[t].Length;
            for (int i = 0; i < Math.Min(actual.Length, expected[t].Length); i++)
            { maximum = Math.Max(maximum, Math.Abs((double)actual[i] - expected[t][i])); valid &= float.IsFinite(actual[i]); }
        }
        Check(id + "-all-numeric-components", valid && maximum <= .00002d,
            "Independent texel-centre nonlinear first/second and weighted both-buffer consumer reference; absolute f32 tolerance 0.00002, max=" + maximum.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        var display = session.ReadPipelineTensor("user-color-display"); var sum = expected[2]; double displayMaximum = 0d;
        valid = display.Length == AtmosphereWidth * AtmosphereHeight * 4;
        for (int y = 0; y < AtmosphereHeight; y++) for (int x = 0; x < AtmosphereWidth; x++)
        {
            int pixel = (y * AtmosphereWidth + x) * 4;
            int source = ((int)((y + .5f) / AtmosphereHeight * PairHeight) * PairWidth + (int)((x + .5f) / AtmosphereWidth * PairWidth)) * 4;
            for (int c = 0; c < 4 && pixel + c < display.Length; c++)
            { float reference = c == 3 ? 1f : sum[source + c]; displayMaximum = Math.Max(displayMaximum, Math.Abs((double)display[pixel + c] - reference)); valid &= float.IsFinite(display[pixel + c]); }
        }
        Check(id + "-actual-color-consumer", valid && displayMaximum <= .00002d,
            "Full-resolution HDR Color actually samples the both-buffer numerical consumer with nearest addressing; alpha one, max=" + displayMaximum.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }
    private static bool PairBits(float[] a, float[] b) => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
    private static bool PairStatesSame(RenderComputeReuseObservation[] before, RenderComputeReuseObservation[] after)
        => ComputeReuseSame(before, after) && before.Zip(after, (a, b) => (a.Outputs ?? []).SequenceEqual(b.Outputs ?? [])).All(v => v);
    private static void PairTransition(string id, RenderComputeReuseObservation[] before, RenderComputeReuseObservation[] after, bool executed)
    {
        bool valid = before.Length == 2 && after.Length == 2;
        foreach (var old in before)
        {
            var current = after.Single(s => s.PassId == old.PassId);
            valid &= current.Valid && current.Generation == old.Generation + (executed ? 1 : 0)
                && current.Executions == old.Executions + (executed ? 1 : 0) && current.Reuses == old.Reuses + (executed ? 0 : 1);
        }
        Check(id, valid, "The two-output producer and its both-buffer consumer each advance once, or each reuse once, as one completed group.");
    }

    private static void PairGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var job = new RenderAuthoringJob(cooker);
        var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput(); PairDefinitions? definitions = null;
        using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => PairCompose(c, d => definitions = d), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report); Check("compute-pair-gpu-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public paired Compute authoring accepted.");
            var activeDefinitions = definitions ?? throw new RenderContractException("VERIFY_COMPUTE_PAIR_DEFINITION");
            var frame = applied.Application!.Frame!; var states = session.InspectComputeReuse();
            Check("compute-pair-gpu-one-generation", states.Length == 2 && states.All(s => s.Valid && s.Generation == 1 && s.Executions == 1 && s.Reuses == 0)
                && states.Single(s => s.PassId == "user-pair").Outputs!.SequenceEqual(PairTensors.Take(2))
                && states.Single(s => s.PassId == "user-sum").ProducerPasses.SequenceEqual(new[] { "user-pair" })
                && frame.Graph.Passes.Count(p => p.Id == "user-pair") == 1 && frame.Graph.Passes.Single(p => p.Id == "user-pair").ShaderSha256.Length == 64,
                "One actual paired dispatch owns both resource generations; reading both outputs deduplicates the dependent producer key.");
            PairOracle("compute-pair-gpu-cold", session, 1f); SaveCompositionCapture("compute-pair-cold", frame, report, output);
            int cooks = cooker.CookCount; long nativeCreated = session.Resources().Created;
            var before = states; var draw = session.Draw(input); PairTransition("compute-pair-gpu-unchanged-reuse", before, session.InspectComputeReuse(), false);
            Check("compute-pair-gpu-normal-no-transfer", draw.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && session.Resources().Created == nativeCreated, "An ordinary reused Draw maps no image or numeric bytes and allocates no new native object.");
            before = session.InspectComputeReuse(); var updated = activeDefinitions.Pair.WithParameter(activeDefinitions.Gain, 2f);
            session.SetParameters(session.Revision, "pair", updated); activeDefinitions = activeDefinitions with { Pair = updated };
            _ = session.Draw(input); PairTransition("compute-pair-gpu-uniform-regenerates-both", before, session.InspectComputeReuse(), true);
            PairOracle("compute-pair-gpu-updated", session, 2f);
            before = session.InspectComputeReuse(); session.SetParameters(session.Revision, "pair", activeDefinitions.Pair);
            _ = session.Draw(input); PairTransition("compute-pair-gpu-identical-value-reuses", before, session.InspectComputeReuse(), false);
            before = session.InspectComputeReuse(); session.ResetComputeReuse("paired-focused-reset");
            Check("compute-pair-gpu-reset-invalidates-group", session.InspectComputeReuse().All(s => !s.Valid), "An explicit owner reset invalidates both outputs and their dependent generation together.");
            _ = session.Draw(input); PairTransition("compute-pair-gpu-reset-one-regeneration", before, session.InspectComputeReuse(), true);
            Check("compute-pair-gpu-no-recook-update", cooker.CookCount == cooks && session.Resources().Created == nativeCreated,
                "Uniform changes, identical values and resets reuse owned shaders and native buffers.");
            var latest = session.Capture(input); var tensors = PairTensors.ToDictionary(id => id, session.ReadPipelineTensor, StringComparer.Ordinal);
            foreach (var tensor in tensors) File.WriteAllBytes(Path.Combine(output, tensor.Key + ".f32"), MemoryMarshal.AsBytes(tensor.Value.AsSpan()).ToArray());
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "compute-pair.dpv"), saved);
            var owned = DevelopmentPipelinePackage.Load(saved);
            Check("compute-pair-gpu-owned-budget", saved.Length <= DevelopmentPipelinePackage.MaximumBytes && owned.ColorPipeline!.UsesComputePairOutputs
                && owned.ColorPipeline.Inspect().Single(p => p.Id == "user-pair").ComputeOutputs is { Length: 2 },
                "The complete current named pair and shaders fit the unchanged owned package limit; bytes=" + saved.Length);
            long revision = session.Revision; before = session.InspectComputeReuse();
            var failed = job.TryApply(session, revision, scene, "world", settings, effects, c => PairCompose(c, _ => { }, 2f, 0f), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(failed, report);
            Check("compute-pair-gpu-second-only-invalid-keeps-old", !failed.Applied && failed.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 }
                && session.Revision == revision && PairStatesSame(before, session.InspectComputeReuse()) && job.SaveCurrent(session).SequenceEqual(saved)
                && session.Capture(input).ColorRgba.SequenceEqual(latest.ColorRgba)
                && tensors.All(t => PairBits(t.Value, session.ReadPipelineTensor(t.Key))),
                "Only the second expression divides by zero; complete candidate rejection preserves accepted pair bytes, warm generation, pixels and owned archive: " + failed.Diagnostics.FirstOrDefault()?.Code);

            string cookPath = Path.GetFullPath(Path.Combine(output, "cook")), detached = Path.GetFullPath(Path.Combine(output, "cook-detached"));
            string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar;
            if (!cookPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !detached.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("VERIFY_COMPUTE_PAIR_COOK_PATH");
            Directory.Move(cookPath, detached);
            try
            {
                using var restored = owned.CreateRenderer();
                try
                {
                    Check("compute-pair-gpu-owned-starts-cold", restored.InspectComputeReuse().Length == 2
                        && restored.InspectComputeReuse().All(s => !s.Valid && s.Generation == 0 && s.Executions == 0),
                        "An owned renderer starts without serialized GPU tables or valid pair generations.");
                    var cold = restored.CapturePipeline(input); var coldStates = restored.InspectComputeReuse();
                    Check("compute-pair-gpu-owned-cold-exact", cold.ColorRgba.SequenceEqual(latest.ColorRgba)
                        && coldStates.All(s => s.Valid && s.Generation == 1 && s.Executions == 1)
                        && tensors.All(t => PairBits(t.Value, restored.ReadPipelineTensor(t.Key))) && cooker.CookCount == cooks,
                        "With the compiler-product folder absent, owned cold regeneration reproduces every retained f32 bit and displayed pixel.");
                    var ordinary = restored.DrawPipeline(input); PairTransition("compute-pair-gpu-owned-warm-reuses", coldStates, restored.InspectComputeReuse(), false);
                    Check("compute-pair-gpu-owned-normal-no-transfer", ordinary.ColorRgba.Length == 0
                        && restored.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Owned ordinary Draw transfers no image or numeric bytes.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            finally { Directory.Move(detached, cookPath); }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("compute-pair-gpu-native-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted, rejected and owned-restored GPU owners reclaim every tracked native resource and allocation.");
    }
}
