using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int MultiScaleBloomRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId,
            HostPath = Environment.ProcessPath!, BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll"))) };
        try
        {
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker);
            MultiScaleBloomCpu(job, output);
            if (gpu) { cooker.BeginJob(); MultiScaleBloomGpu(job, options["--shaders"], output, report); report.GpuStatus = "passed"; }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderDeviceCapabilities MultiScaleBloomFacts() => new("declared bloom fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false);

    private static void MultiScaleBloomCpu(RenderAuthoringJob job, string output)
    {
        var options = new MultiScaleBloomOptions(); options.Validate();
        Reject("multibloom-nonfinite", () => (options with { Intensity = float.NaN }).Validate());
        Reject("multibloom-threshold-negative", () => (options with { Threshold = -1 }).Validate());
        Reject("multibloom-radius-order", () => (options with { NarrowRadiusPixels = 50 }).Validate());
        Reject("multibloom-radius-spacing", () => (options with { WideRadiusPixels = 65 }).Validate());
        Reject("multibloom-radius-maximum", () => (options with { DownsampleLevel = 4, WideRadiusPixels = 129 }).Validate());
        Reject("multibloom-downsample-budget", () => (options with { DownsampleLevel = 5 }).Validate());
        Reject("multibloom-prefilter-level-zero", () => (options with { MaximumPrefilterLevel = 0 }).Validate());
        Reject("multibloom-prefilter-level-three", () => (options with { MaximumPrefilterLevel = 3 }).Validate());
        Reject("multibloom-weight-range", () => (options with { WideFraction = 1.1f }).Validate());
        var fixture = new MultiScaleBloomFixture(options);
        var build = job.Build(fixture.Compose, RenderTargetProfile.WindowsLight, MultiScaleBloomFacts());
        Check("multibloom-public-cook", build.Succeeded, string.Join(';', build.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var plan = build.RequirePlan(); var buffers = plan.InspectBuffers();
        Check("multibloom-five-pass-zero-history", plan.Inspect().Count(p => p.Id.StartsWith("user-multi-", StringComparison.Ordinal)) == 5
            && plan.InspectHistory().Length == 0 && buffers.Length == 6 && buffers.All(b => b.Lifetime == RenderResourceLifetime.FrameTransient
                && b.Format == RenderBufferFormat.Rgba32Float) && buffers.Count(b => b.Extent == RenderBufferExtent.RenderLevel(2)) == 1
            && buffers.Count(b => b.Extent == RenderBufferExtent.RenderLevel(3)) == 5,
            "Maximum 4x4 bright extraction, area-weighted reduction, horizontal/vertical narrow-wide ComputePairs and HDR composition use six transient numerical fields and no temporal state.");
        Check("multibloom-no-builtin-substitution", !plan.Inspect().Any(p => p.Kind == "bloom")
            && plan.Passes.Where(p => p.Shader is not null).All(p => p.Shader!.Program.Parameters.Length <= 64
                && p.Shader!.Program.NativeFunctions.Length <= 32), "The opt-in graph uses ordinary authored shaders; the legacy 5x5 builtin is not selected or changed.");
        Check("multibloom-1080p-logical-buffer-budget", buffers.Sum(b => { var size = b.Extent.Resolve(1920, 1080); return (long)size.Width * size.Height * 16; }) == 4665600,
            "One level2 plus five level3 RGBA32F fields at 1920x1080 require 4,665,600 logical bytes; actual native allocation is measured separately.");
        // Fixed generated Source receipts from the accepted bloom-v3 product, rather than a second build of the new implementation.
        var originalSources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["user-multi-prefilter"] = "417ecb28121320751aefcc6b3f1569f16dae19a8ab9970aac05e2b6446918aeb",
            ["user-multi-reduce-3"] = "26fadc36a8e7f1aa9ab86dd8850958317c605e026145a5dba63697a04cead1e0",
            ["user-multi-horizontal"] = "835c5b9276fbe0d54ce03fc8c1dfaaca4a537405bd63e4a928736cd212f1136c",
            ["user-multi-vertical"] = "5f37ba6f55e08ef9b597417bac4c46d96740588705cab90213dfd1280b0f0f98",
            ["user-multi-compose"] = "fe0e5f3e5d3f62a35292ec9b2a4f6c0bb09c6bdbc05616ddd3c5accd51d0b2e5"
        };
        Check("multibloom-default-source-preserved", options.MaximumPrefilterLevel == 2
            && originalSources.All(item => plan.Passes.Single(p => p.Id == item.Key).Shader!.Manifest.SourceSha256 == item.Value),
            "Default level2 extraction preserves all five generated production shader Source hashes from bloom-v3; fixture shader and diagnostic source maps are separate.");
        var smallFixture = new MultiScaleBloomFixture(options with { MaximumPrefilterLevel = 1 });
        var smallBuild = job.Build(smallFixture.Compose, RenderTargetProfile.WindowsLight, MultiScaleBloomFacts());
        Check("multibloom-small-prefilter-public-cook", smallBuild.Succeeded, string.Join(';', smallBuild.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var smallPlan = smallBuild.RequirePlan(); var smallBuffers = smallPlan.InspectBuffers();
        Check("multibloom-small-prefilter-six-pass-seven-buffer", smallPlan.Inspect().Count(p => p.Id.StartsWith("user-multi-", StringComparison.Ordinal)) == 6
            && smallPlan.InspectHistory().Length == 0 && smallBuffers.Length == 7
            && smallBuffers.All(b => b.Lifetime == RenderResourceLifetime.FrameTransient && b.Format == RenderBufferFormat.Rgba32Float)
            && smallBuffers.Count(b => b.Extent == RenderBufferExtent.RenderLevel(1)) == 1
            && smallBuffers.Count(b => b.Extent == RenderBufferExtent.RenderLevel(2)) == 1
            && smallBuffers.Count(b => b.Extent == RenderBufferExtent.RenderLevel(3)) == 5,
            "Explicit level1 extraction uses 2x2 bright samples, reductions2/3 and the same Gaussian pair stages: six passes/seven transient fields, no History.");
        int defaultPrefilterBytes = plan.Passes.Single(p => p.Id == "user-multi-prefilter").Shader!.ExportFiles()["post.comp.spv"].Length;
        int smallPrefilterBytes = smallPlan.Passes.Single(p => p.Id == "user-multi-prefilter").Shader!.ExportFiles()["post.comp.spv"].Length;
        Check("multibloom-small-prefilter-package-reduced", smallPrefilterBytes < defaultPrefilterBytes
            && smallPlan.Passes.Where(p => p.Shader is not null).All(p => p.Shader!.Program.Parameters.Length <= 64 && p.Shader!.Program.NativeFunctions.Length <= 32),
            "Explicit 2x2 extraction SPV=" + smallPrefilterBytes + " bytes; original 4x4 extraction SPV=" + defaultPrefilterBytes
            + " bytes. Package, parameter and Native function limits remain unchanged.");
        File.WriteAllText(Path.Combine(output, "small-prefilter-plan.json"), ColorPipelineJson.Write(smallPlan,
            p => "owned/" + p.Manifest.CacheKey + "/package.json", _ => throw new RenderContractException("VERIFY_MULTIBLOOM_NO_TEXTURE")));
        string Reference(PostShaderPackage package) => "owned/" + package.Manifest.CacheKey + "/package.json";
        var packages = plan.Passes.Where(p => p.Shader is not null).Select(p => p.Shader!).GroupBy(Reference, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().ExportFiles(), StringComparer.Ordinal);
        string json = ColorPipelineJson.Write(plan, Reference, _ => throw new RenderContractException("VERIFY_MULTIBLOOM_NO_TEXTURE"));
        var restored = ColorPipelineJson.Read(Encoding.UTF8.GetBytes(json), output, r => PostShaderPackage.LoadFiles(packages[r]));
        Check("multibloom-owned-roundtrip", json == ColorPipelineJson.Write(restored, Reference, _ => throw new RenderContractException("VERIFY_MULTIBLOOM_NO_TEXTURE")),
            "Owned shader bytes and typed recipe constants roundtrip independently of diagnostic Cook paths.");
        File.WriteAllText(Path.Combine(output, "plan.json"), json);
        var foreign = job.Build(c => MultiScaleBloomAuthoring.Build(c, "foreign", new ColorPipelineBuilder().SceneColor).Color,
            RenderTargetProfile.WindowsLight, MultiScaleBloomFacts());
        Check("multibloom-foreign-owner-rejected", !foreign.Succeeded && foreign.Diagnostics.Any(d => d.Code == "RENDER_RESOURCE_OWNER"),
            "A foreign color handle is rejected before the helper inserts resources.");
        var encoded = job.Build(c => { var hdr = c.Forward("scene", "world", "view").Color; return MultiScaleBloomAuthoring.Build(c, "encoded", c.Resources.ToneMap("encode-first", hdr)).Color; },
            RenderTargetProfile.WindowsLight, MultiScaleBloomFacts());
        Check("multibloom-encoded-source-rejected", !encoded.Succeeded && encoded.Diagnostics.Any(d => d.Code == "MULTISCALE_BLOOM_COLOR_SPACE"),
            "The new additive recipe requires linear HDR, before encoding.");
        // This reference uses double precision numerical loops, not production shader expressions or a production CPU helper.
        var constant = MultiScaleBloomSignal(97, 65, 0); var oracle = MultiScaleBloomOracle(constant, 97, 65, options);
        double luminance = 4 * .2126 + 2 * .7152 + .0722; double expectedRed = 4 * (1 + options.Intensity * (luminance - 1) / luminance);
        Check("multibloom-independent-normalization", oracle.Final.Where((_, i) => i % 4 == 0).All(v => Math.Abs(v - expectedRed) < .000002)
            && oracle.Final.Where((_, i) => i % 4 == 3).All(v => v == .37f),
            "Normalized positive kernels and Clamp edges preserve constant bright radiance at every interior and border pixel while alpha is unchanged.");
        var impulse = MultiScaleBloomOracle(MultiScaleBloomSignal(97, 65, 1), 97, 65, options);
        Check("multibloom-independent-broad-halo", impulse.Final[(32 * 97 + 65) * 4] > 0 && impulse.Wide.All(float.IsFinite),
            "An isolated source deposits a finite wide halo outside the original pixel and narrow support.");
    }

    private sealed class MultiScaleBloomFixture(MultiScaleBloomOptions options, bool gpuWitnesses = false)
    {
        internal MultiScaleBloomComposition? Bloom;
        internal RenderColor? Signal;
        private readonly Dictionary<string, RenderStorageBuffer> witnesses = new(StringComparer.Ordinal);
        internal RenderStorageBuffer Witness(RenderStorageBuffer source) => witnesses[source.ResourceId];
        private RenderShaderDefinition? signalDefinition;
        private RenderShaderParameter<ShaderFloat>? modeParameter;
        internal RenderShaderDefinition WithMode(float mode) => signalDefinition!.WithParameter(modeParameter!, mode);
        internal RenderColor Compose(RenderAuthoringComposer composer)
        {
            var source = composer.Forward("scene", "world", "view").Color;
            var builder = new RenderShaderBuilder(); var g = builder.Graph;
            var uv = g.Input<ShaderFloat2>("uv"); var texel = RenderViewShader.TexelSize(g); var mode = builder.Uniform("fixtureMode", 0f);
            string p = "floor(uv*floor(1.0/texel+0.5))", size = "floor(1.0/texel+0.5)";
            g.EnsureNative(new("multibloomFixture", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                [new("uv", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("mode", ShaderValueType.Float)],
                "float4(mode<0.5?float3(4.0,2.0,1.0):mode<1.5?(all(" + p + "==floor(" + size + "/2.0))?float3(40.0,8.0,2.0):float3(0.0)):"
                + "mode<2.5?(all(" + p + "==float2(0.0))?float3(20.0,30.0,4.0):float3(0.0)):mode<3.5?float3(0.1,0.2,0.15):mode<4.5?float3(65504.0):"
                + "(all(" + p + "==" + size + "-1.0)?float3(23.0,14.0,9.0):float3(0.0)),0.37)",
                [ShaderStage.Compute], ["float32"]));
            var value = g.Call<ShaderFloat4>("multibloomFixture", null, ShaderValue.From(uv), ShaderValue.From(texel), ShaderValue.From(mode.Expression));
            signalDefinition = builder.Build("multiScaleBloomFixtureMain", value); modeParameter = mode;
            Signal = composer.Color("bloom-fixture", source, signalDefinition);
            var bloom = MultiScaleBloomAuthoring.Build(composer, "multi", Signal, options); Bloom = bloom;
            witnesses.Clear();
            if (gpuWitnesses)
            {
                // Diagnostic-only retained copies. Production Bloom keeps its transient fields and reads them directly on the GPU.
                foreach (var (name, buffer) in new[] { ("prefilter", bloom.Prefilter), ("horizontal-narrow", bloom.NarrowHorizontal),
                    ("horizontal-wide", bloom.WideHorizontal), ("narrow", bloom.Narrow), ("wide", bloom.Wide) })
                {
                    var witness = composer.Resources.StorageBuffer("multi-witness-" + name, buffer.Extent,
                        lifetime: RenderResourceLifetime.Retained, format: buffer.Format);
                    composer.Resources.Copy("multi-witness-" + name, buffer, witness);
                    witnesses.Add(buffer.ResourceId, witness);
                }
            }
            return bloom.Color;
        }
        internal static RenderSceneFrame Frame(string build) => new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("bloom-quad"))
            .AddOpaqueMaterial("bloom-material", Vector4.One).AddInstance("bloom-object", "bloom-quad", "bloom-material", Matrix4x4.Identity, 1, false)
            .AddCamera("view", ForwardCamera.Patch).BuildFrame(Input(build).Binding, "view", shadowEnabled: false);
    }

    private static void MultiScaleBloomGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(97, 65, 97, 65);
        var fixture = new MultiScaleBloomFixture(new(), gpuWitnesses: true); var frame = MultiScaleBloomFixture.Frame(report.BuildHash); var input = frame.ToForwardFrameInput();
        using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        try
        {
            var applied = job.TryApply(session, session.Revision, frame, "world", settings, effects, fixture.Compose, RenderTargetProfile.WindowsLight); AtmosphereTeardowns(applied, report);
            Check("multibloom-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var buffers = applied.Build!.RequirePlan().InspectBuffers();
            Check("multibloom-gpu-explicit-witnesses", buffers.Count(b => b.Lifetime == RenderResourceLifetime.FrameTransient) == 6
                && buffers.Count(b => b.Lifetime == RenderResourceLifetime.Retained) == 5,
                "Five GPU-only retained Copy witnesses observe the production prefilter and separable blur fields without changing their transient lifetimes.");
            var defaultPrefilters = new Dictionary<int, float[]>();
            for (int mode = 0; mode <= 4; mode++)
            {
                job.SetParameters(session, session.Revision, "user-bloom-fixture", fixture.WithMode(mode));
                session.Draw(input); var expected = MultiScaleBloomSignal(settings.RenderWidth, settings.RenderHeight, mode);
                var oracle = MultiScaleBloomOracle(expected, settings.RenderWidth, settings.RenderHeight, fixture.Bloom!.Options);
                MultiScaleBloomClose("multibloom-gpu-source-" + mode, expected, session.ReadPipelineTensor(fixture.Signal!.ResourceId));
                var actualPrefilter = session.ReadPipelineTensor(fixture.Witness(fixture.Bloom.Prefilter).ResourceId);
                MultiScaleBloomClose("multibloom-gpu-prefilter-" + mode, oracle.Prefilter, actualPrefilter);
                if (mode is 0 or 4) defaultPrefilters.Add(mode, actualPrefilter);
                MultiScaleBloomClose("multibloom-gpu-horizontal-narrow-" + mode, oracle.NarrowHorizontal, session.ReadPipelineTensor(fixture.Witness(fixture.Bloom.NarrowHorizontal).ResourceId));
                MultiScaleBloomClose("multibloom-gpu-horizontal-wide-" + mode, oracle.WideHorizontal, session.ReadPipelineTensor(fixture.Witness(fixture.Bloom.WideHorizontal).ResourceId));
                MultiScaleBloomClose("multibloom-gpu-narrow-" + mode, oracle.Narrow, session.ReadPipelineTensor(fixture.Witness(fixture.Bloom.Narrow).ResourceId));
                MultiScaleBloomClose("multibloom-gpu-wide-" + mode, oracle.Wide, session.ReadPipelineTensor(fixture.Witness(fixture.Bloom.Wide).ResourceId));
                var actual = session.ReadPipelineTensor(fixture.Bloom.Color.ResourceId); MultiScaleBloomClose("multibloom-gpu-hdr-compose-" + mode, oracle.Final, actual);
                Check("multibloom-gpu-alpha-exact-" + mode, actual.Where((_, i) => i % 4 == 3).All(v => BitConverter.SingleToInt32Bits(v) == BitConverter.SingleToInt32Bits(.37f)),
                    "The artistic halo changes RGB only, including the extreme finite HDR signal.");
            }
            var captured = session.Capture(input); SaveCompositionCapture("multibloom-maximum", captured, report, output);
            var normal = session.Draw(input);
            Check("multibloom-normal-transfer-zero", normal.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                "Ordinary rendering remains on the GPU; explicit oracle reads are separately requested observations.");
            byte[] saved = job.SaveCurrent(session); long revision = session.Revision; File.WriteAllBytes(Path.Combine(output, "multibloom.dpv"), saved);
            var rejected = job.TryApply(session, revision, frame, "world", settings, effects,
                c => MultiScaleBloomAuthoring.Build(c, "invalid", c.Forward("scene", "world", "view").Color, new() { Intensity = float.PositiveInfinity }).Color,
                RenderTargetProfile.WindowsLight); AtmosphereTeardowns(rejected, report);
            Check("multibloom-failed-candidate-retains-owner", !rejected.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved),
                "Nonfinite recipe options leave the accepted owner and owned bytes untouched.");
            session.Draw(input);
            Check("multibloom-no-history", session.InspectColorHistory().Length == 0, "Production low-resolution fields remain transient; the explicit diagnostic copies allocate no temporal history generations.");
            job.SetParameters(session, session.Revision, "user-bloom-fixture", fixture.WithMode(5)); session.Draw(input);
            var partialExpected = MultiScaleBloomOracle(MultiScaleBloomSignal(97, 65, 5), 97, 65, fixture.Bloom!.Options);
            defaultPrefilters.Add(5, session.ReadPipelineTensor(fixture.Witness(fixture.Bloom.Prefilter).ResourceId));
            MultiScaleBloomClose("multibloom-default-partial-block", partialExpected.Prefilter, defaultPrefilters[5]);
            var smallFixture = new MultiScaleBloomFixture(new() { MaximumPrefilterLevel = 1 }, gpuWitnesses: true);
            var smallApplied = job.TryApply(session, session.Revision, frame, "world", settings, effects, smallFixture.Compose, RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(smallApplied, report);
            Check("multibloom-small-prefilter-gpu-apply", smallApplied.Applied, string.Join(';', smallApplied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var smallBuffers = smallApplied.Build!.RequirePlan().InspectBuffers();
            Check("multibloom-small-prefilter-gpu-budget", smallBuffers.Count(b => b.Lifetime == RenderResourceLifetime.FrameTransient) == 7
                && smallBuffers.Count(b => b.Lifetime == RenderResourceLifetime.Retained) == 5,
                "Seven production transient fields and five separate diagnostic retained copies; the old default path remains six transient fields.");
            foreach (int mode in new[] { 0, 5, 4 })
            {
                job.SetParameters(session, session.Revision, "user-bloom-fixture", smallFixture.WithMode(mode)); session.Draw(input);
                var expected = MultiScaleBloomOracle(MultiScaleBloomSignal(97, 65, mode), 97, 65, smallFixture.Bloom!.Options);
                var actualPrefilter = session.ReadPipelineTensor(smallFixture.Witness(smallFixture.Bloom.Prefilter).ResourceId);
                MultiScaleBloomClose("multibloom-small-prefilter-oracle-" + mode, expected.Prefilter, actualPrefilter);
                MultiScaleBloomClose("multibloom-small-default-equivalence-" + mode, defaultPrefilters[mode], actualPrefilter);
                var actual = session.ReadPipelineTensor(smallFixture.Bloom.Color.ResourceId);
                MultiScaleBloomClose("multibloom-small-hdr-compose-" + mode, expected.Final, actual);
                Check("multibloom-small-alpha-exact-" + mode, actual.Where((_, i) => i % 4 == 3).All(v => BitConverter.SingleToInt32Bits(v) == BitConverter.SingleToInt32Bits(.37f)),
                    "Constant, odd bottom/right partial block and maximum finite HDR signals retain the original alpha through the explicit small-prefilter route.");
            }
            var smallNormal = session.Draw(input);
            Check("multibloom-small-normal-transfer-zero", smallNormal.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.InspectColorHistory().Length == 0,
                "The smaller shader recipe keeps ordinary image transfers at zero and allocates no temporal state.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("multibloom-native-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted and rejected preparation owners reclaim tracked native resources.");
    }

    private static void MultiScaleBloomClose(string name, float[] expected, float[] actual)
    {
        Check(name, expected.Length == actual.Length && actual.All(float.IsFinite)
            && expected.Zip(actual, (a, b) => Math.Abs(a - b) <= .00015f + Math.Abs(a) * .000001f).All(v => v),
            "Independent double-precision block averaging, normalized Gaussian gather and Clamp bilinear reconstruction; abs1.5e-4 plus relative1e-6.");
    }

    private static float[] MultiScaleBloomSignal(int width, int height, int mode)
    {
        var values = new float[width * height * 4];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            Vector3 rgb = mode switch { 0 => new(4, 2, 1), 1 when x == width / 2 && y == height / 2 => new(40, 8, 2),
                2 when x == 0 && y == 0 => new(20, 30, 4), 3 => new(.1f, .2f, .15f), 4 => new(65504),
                5 when x == width - 1 && y == height - 1 => new(23, 14, 9), _ => Vector3.Zero };
            int i = (y * width + x) * 4; values[i] = rgb.X; values[i + 1] = rgb.Y; values[i + 2] = rgb.Z; values[i + 3] = .37f;
        }
        return values;
    }

    private sealed record MultiScaleBloomExpected(float[] Prefilter, float[] NarrowHorizontal, float[] WideHorizontal, float[] Narrow, float[] Wide, float[] Final);
    private static MultiScaleBloomExpected MultiScaleBloomOracle(float[] source, int width, int height, MultiScaleBloomOptions options)
    {
        int scale = 1 << options.DownsampleLevel, lowWidth = (width + scale - 1) / scale, lowHeight = (height + scale - 1) / scale;
        var pre = new double[lowWidth * lowHeight * 4];
        for (int by = 0; by < lowHeight; by++) for (int bx = 0; bx < lowWidth; bx++)
        {
            int count = 0;
            for (int y = by * scale; y < Math.Min(height, (by + 1) * scale); y++)
                for (int x = bx * scale; x < Math.Min(width, (bx + 1) * scale); x++)
                {
                    int i = (y * width + x) * 4; double luminance = source[i] * .2126 + source[i + 1] * .7152 + source[i + 2] * .0722;
                    double amount = Math.Max(luminance - options.Threshold, 0) / Math.Max(luminance, .000001); count++;
                    for (int c = 0; c < 3; c++) pre[(by * lowWidth + bx) * 4 + c] += source[i + c] * amount;
                }
            for (int c = 0; c < 3; c++) pre[(by * lowWidth + bx) * 4 + c] = Math.Clamp(pre[(by * lowWidth + bx) * 4 + c] / count, 0, 65504);
        }
        double Sample(double[] data, double u, double v, int channel)
        {
            double px = Math.Clamp(u, 0, 1) * lowWidth - .5, py = Math.Clamp(v, 0, 1) * lowHeight - .5;
            int x = (int)Math.Floor(px), y = (int)Math.Floor(py); double tx = px - x, ty = py - y;
            double At(int sx, int sy) => data[(Math.Clamp(sy, 0, lowHeight - 1) * lowWidth + Math.Clamp(sx, 0, lowWidth - 1)) * 4 + channel];
            return (At(x, y) * (1 - tx) + At(x + 1, y) * tx) * (1 - ty) + (At(x, y + 1) * (1 - tx) + At(x + 1, y + 1) * tx) * ty;
        }
        // Independently normalize the continuous Gaussian values; no production native expression or kernel table is called.
        double normalization = 0; for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) normalization += Math.Exp(-(x * x + y * y) / (2 * 1.65 * 1.65));
        double[] Blur(double radius)
        {
            var result = new double[pre.Length];
            for (int y = 0; y < lowHeight; y++) for (int x = 0; x < lowWidth; x++) for (int c = 0; c < 3; c++)
            {
                double value = 0;
                for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++)
                    value += Sample(pre, (x + .5) / lowWidth + dx * radius / (4 * width), (y + .5) / lowHeight + dy * radius / (4 * height), c)
                        * Math.Exp(-(dx * dx + dy * dy) / (2 * 1.65 * 1.65)) / normalization;
                result[(y * lowWidth + x) * 4 + c] = Math.Clamp(value, 0, 65504);
            }
            return result;
        }
        double[] Horizontal(double radius)
        {
            double total = 0; for (int tap = -4; tap <= 4; tap++) total += Math.Exp(-tap * tap / (2 * 1.65 * 1.65));
            var result = new double[pre.Length];
            for (int y = 0; y < lowHeight; y++) for (int x = 0; x < lowWidth; x++) for (int c = 0; c < 3; c++)
                for (int tap = -4; tap <= 4; tap++) result[(y * lowWidth + x) * 4 + c] += Sample(pre, (x + .5) / lowWidth + tap * radius / (4 * width), (y + .5) / lowHeight, c)
                    * Math.Exp(-tap * tap / (2 * 1.65 * 1.65)) / total;
            return result;
        }
        var narrow = Blur(options.NarrowRadiusPixels); var wide = Blur(options.WideRadiusPixels); var final = new float[source.Length];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int i = (y * width + x) * 4;
            for (int c = 0; c < 3; c++) final[i + c] = (float)(source[i + c] + options.Intensity * ((1 - options.WideFraction)
                * Sample(narrow, (x + .5) / width, (y + .5) / height, c) + options.WideFraction * Sample(wide, (x + .5) / width, (y + .5) / height, c)));
            final[i + 3] = source[i + 3];
        }
        return new(pre.Select(v => (float)v).ToArray(), Horizontal(options.NarrowRadiusPixels).Select(v => (float)v).ToArray(),
            Horizontal(options.WideRadiusPixels).Select(v => (float)v).ToArray(), narrow.Select(v => (float)v).ToArray(), wide.Select(v => (float)v).ToArray(), final);
    }
}
