using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int VolumePrecisionWidth = 97, VolumePrecisionHeight = 65;
    private static readonly Vector4 VolumePrecisionIncoming = new(2f, .5f, 1.25f, .375f);
    private sealed record VolumePrecisionWitness(RenderColor Incoming, RenderColor Output,
        RenderStorageBuffer TransmissionWeight, RenderStorageBuffer Depth, RenderStorageBuffer SavedScatter);

    internal static int VolumeTransportPrecisionGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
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
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            VolumeTransportPrecisionGpu(cooker, options["--shaders"], output, report);
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json"));
        return report.Status == "passed" ? 0 : 1;
    }

    private static RenderColor VolumePrecisionCompose(RenderAuthoringComposer composer,
        Action<VolumePrecisionWitness> capture, float transmission = 1f, bool unmatched = false)
    {
        var source = composer.Forward("scene", "world", "view");
        var resolution = new VolumeTransportResolutionOptions { DownsampleLevel = 2, RelativeDepthTolerance = .05f };
        var colorShader = new RenderShaderBuilder();
        var incoming = composer.Color("precision-input", source.Color,
            colorShader.Build("precisionHdrInput", colorShader.Graph.Constant(VolumePrecisionIncoming, ShaderSemantic.LinearColor)));
        var extent = RenderBufferExtent.RenderLevel(resolution.DownsampleLevel);
        var scatter = composer.Resources.StorageBuffer("precision-scatter", extent, lifetime: RenderResourceLifetime.FrameTransient);
        var transmit = composer.Resources.StorageBuffer("precision-transmit", extent, lifetime: RenderResourceLifetime.FrameTransient);
        var s = new RenderShaderBuilder(RenderShaderKind.Compute); var sg = s.Graph;
        var coarseUv = RenderViewShader.TexelUv(sg, sg.Input<ShaderFloat2>("uv"));
        var coarseDepth = unmatched ? sg.Constant(0f) : sg.SampleDepth(s.Depth("sceneDepth", source.Depth), coarseUv);
        composer.Compute("precision-scatter", scatter, s.Build("precisionScatter",
            VolumeTransportShader.ScatteringRecord(sg, sg.Constant(Vector3.Zero, ShaderSemantic.LinearColor), coarseDepth)));
        var t = new RenderShaderBuilder(RenderShaderKind.Compute);
        // Deliberately bypass TransmissionRecord in this fixture. The out-of-range record remains finite, so
        // rejection must come from the consumer's typed unit-RGB validation rather than producer NaN detection.
        composer.Compute("precision-transmit", transmit, t.Build("precisionTransmission",
            t.Graph.Constant(new Vector4(transmission, transmission, transmission, 1f))));

        ShaderExpr<ShaderFloat> CurrentDepth(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> uv)
            => unmatched ? shader.Graph.Constant(1f) : shader.Graph.SampleDepth(shader.Depth("sceneDepth", source.Depth), uv);
        VolumeTransportUpsampleResult Gather(RenderShaderBuilder shader)
        {
            var g = shader.Graph; var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
            return VolumeTransportShader.Upsample(g, shader.Buffer("scatter", scatter, TextureFilter.Nearest),
                shader.Buffer("transmit", transmit, TextureFilter.Nearest), uv, CurrentDepth(shader, uv), resolution);
        }
        var c = new RenderShaderBuilder(RenderShaderKind.Color); var gathered = Gather(c);
        var output = composer.Color("precision-composite", incoming, c.Build("precisionComposite",
            AtmosphereShader.Composite(c.Graph, c.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), gathered.Transport)));
        var w = new RenderShaderBuilder(RenderShaderKind.Compute); var wg = w.Graph; var witnessGather = Gather(w);
        var weights = composer.Resources.StorageBuffer("precision-unit-weight", RenderBufferExtent.Render);
        composer.Compute("precision-unit-weight", weights, w.Build("precisionUnitWeight",
            wg.Compose(witnessGather.Transport.Transmittance, witnessGather.WeightSum)));
        var d = new RenderShaderBuilder(RenderShaderKind.Compute); var dg = d.Graph;
        var fullUv = RenderViewShader.TexelUv(dg, dg.Input<ShaderFloat2>("uv"));
        var depth = composer.Resources.StorageBuffer("precision-depth", RenderBufferExtent.Render);
        composer.Compute("precision-depth", depth, d.Build("precisionDepth",
            dg.Compose(dg.Broadcast(CurrentDepth(d, fullUv)), dg.Constant(1f))));
        var saved = composer.Resources.StorageBuffer("precision-saved-scatter", extent);
        composer.Resources.Copy("precision-save-scatter", scatter, saved);
        capture(new(incoming, output, weights, depth, saved));
        return output;
    }

    private static void VolumeTransportPrecisionGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(VolumePrecisionWidth, VolumePrecisionHeight, VolumePrecisionWidth, VolumePrecisionHeight);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var scene = VolumeResolutionScene(report.BuildHash, VolumePrecisionWidth, VolumePrecisionHeight);
        var input = scene.ToForwardFrameInput(); var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        VolumePrecisionWitness? witness = null;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => VolumePrecisionCompose(c, w => witness = w), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            Check("volume-precision-public-identity-apply", applied.Applied,
                string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            SaveCompositionCapture("volume-precision-identity", applied.Application!.Frame!, report, output);
            var current = witness!;
            var color = session.ReadPipelineTensor(current.Output.ResourceId);
            var incoming = session.ReadPipelineTensor(current.Incoming.ResourceId);
            var unitWeight = session.ReadPipelineTensor(current.TransmissionWeight.ResourceId);
            var depth = session.ReadPipelineTensor(current.Depth.ResourceId);
            var scatter = session.ReadPipelineTensor(current.SavedScatter.ResourceId);
            int foreground = 0, background = 0, fractional = 0, partial = 0, exactComponents = 0;
            bool finite = color.All(float.IsFinite) && incoming.All(float.IsFinite) && unitWeight.All(float.IsFinite);
            bool unit = true, identity = true, alpha = true;
            double maximum = 0d;
            for (int i = 0; i < color.Length; i += 4)
            {
                if (depth[i] == 1f) background++; else foreground++;
                float weight = unitWeight[i + 3];
                if (weight > 0f && weight < .99999f) partial++;
                int pixel = i / 4, x = pixel % VolumePrecisionWidth, y = pixel / VolumePrecisionWidth;
                float px = (x + .5f) / VolumePrecisionWidth * 25f - .5f;
                float py = (y + .5f) / VolumePrecisionHeight * 17f - .5f;
                if (px - MathF.Floor(px) is > .01f and < .99f && py - MathF.Floor(py) is > .01f and < .99f) fractional++;
                alpha &= color[i + 3] == VolumePrecisionIncoming.W && incoming[i + 3] == VolumePrecisionIncoming.W;
                for (int k = 0; k < 3; k++)
                {
                    unit &= unitWeight[i + k] <= 1f && unitWeight[i + k] >= 1f - 2f * (1f - MathF.BitDecrement(1f));
                    double difference = Math.Abs(color[i + k] - incoming[i + k]); maximum = Math.Max(maximum, difference);
                    identity &= difference <= 2d * Math.Abs(MathF.BitIncrement(incoming[i + k]) - incoming[i + k]);
                    if (color[i + k] == incoming[i + k]) exactComponents++;
                }
            }
            Check("volume-precision-convex-unit-finite", finite && unit && alpha && foreground > 50 && background > 100
                && fractional > 1000 && partial > 0 && scatter.Length == 25 * 17 * 4
                && scatter.Where((_, i) => i % 4 != 3).All(v => v == 0f),
                "97x65/25x17 nearest four taps include fractional and depth-rejected weights; S=0, input T=1, final RGB T finite in the physical unit interval, alpha exact. Fractional=" + fractional + "; partial=" + partial);
            Check("volume-precision-vacuum-identity", identity,
                "Constant S=0/T=1 preserves incoming HDR within two f32 ulps; exact RGB components=" + exactComponents + "/" + color.Length / 4 * 3 + "; max=" + maximum.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            File.WriteAllBytes(Path.Combine(output, "identity-color.f32"), MemoryMarshal.AsBytes(color.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output, "identity-unit-weight.f32"), MemoryMarshal.AsBytes(unitWeight.AsSpan()).ToArray());
            var accepted = session.Capture(input); byte[] owned = job.SaveCurrent(session); long revision = session.Revision;
            foreach (bool unmatched in new[] { false, true })
            {
                string name = unmatched ? "unmatched-invalid-tap" : "matched-invalid-tap";
                var invalid = job.TryApply(session, revision, scene, "world", settings, effects,
                    c => VolumePrecisionCompose(c, _ => { }, MathF.BitIncrement(1f), unmatched), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(invalid, report);
                File.WriteAllLines(Path.Combine(output, name + "-diagnostics.ndjson"), invalid.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
                Check("volume-precision-" + name + "-rejects", !invalid.Applied
                    && invalid.Diagnostics.Any(d => d.Code == "COLOR_PASS_NONFINITE_RESULT")
                    && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 } && session.Revision == revision
                    && owned.SequenceEqual(job.SaveCurrent(session)) && accepted.ColorRgba.SequenceEqual(session.Capture(input).ColorRgba)
                    && ComputeReuseBits(color, session.ReadPipelineTensor(current.Output.ResourceId)),
                    "Finite raw RGB T=nextfloat(1) rejects through consumer unit validation and retains accepted owner, Revision, HDR bits and pixels. "
                    + (unmatched ? "All current depths are 1 and all tap depths are 0, so every weight is zero; invalid tap NaN must still be rejected." : "Actual Scene Depth exercises matching taps."));
            }
            long created = session.Resources().Created; var ordinary = session.Draw(input);
            Check("volume-precision-ordinary-no-transfer", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.Resources().Created == created,
                "Ordinary producer/gather/composite Draw uses no CPU image/numerical transfer or new native allocation.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("volume-precision-native-reclaimed", report.Teardowns.Count > 0
            && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted and both rejected renderer candidates release every tracked GPU resource.");
    }
}
