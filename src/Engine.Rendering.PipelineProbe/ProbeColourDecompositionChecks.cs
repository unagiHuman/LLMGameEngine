using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // This diagnostic observes the individual contracts. It does not change the existing
    // reflection-quality baseline, its .006 HDR tolerance, the sampler, or any baked product.
    private static int StaticProbeColourDecompositionRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders" or "--input")
                || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (options.Count != 4) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var summary = new ProbeColourDecompositionSummary { Runtime = report.Runtime };
        try
        {
            byte[] saved = File.ReadAllBytes(options["--input"]); summary.InputSha256 = Hash(saved);
            var asset = StaticProbeAsset.Load(saved); var probe = asset.SpecularProbe ?? throw new RenderContractException("VERIFY_PROBE_COLOUR_SPECULAR_INPUT");
            Check("probe-colour-saved-aabb-contract", probe.Position == new Vector3(.3f, -.2f, .4f)
                && probe.InfluenceRadius == 8 && probe.SpecularCube.Size == 16 && probe.SpecularCube.MipCount == 5
                && probe.ParallaxBox is { } box && box.Minimum == new Vector3(-2) && box.Maximum == new Vector3(2),
                "Saved AABB control from reflection-quality; no source capture or Bake. This input receipt is not a current Source certification.");
            summary.SpecularCubeSha256 = probe.SpecularCube.ContentSha256;
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            ProbeColourDecompositionGpu(new(cooker), options["--shaders"], output, report, summary, probe);
            report.GpuStatus = "passed"; report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure;
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, ProbeColourDecompositionJson.Default.ProbeColourDecompositionSummary) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderShaderDefinition ProbeColourDecompositionMaterial(StaticSpecularProbe probe, string mode)
    {
        if (mode == "full") return ReflectionQualityMaterial(probe, "box");
        if (mode == "direction") return ReflectionQualityMaterial(probe, "direction");
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        ShaderExpr<ShaderFloat3> radiance;
        if (mode is "cube" or "ramp")
        {
            var direction = MaterialSpecularProbe.SampleDirection(b, surface, probe);
            var cube = mode == "cube" ? probe.SpecularCube : ProbeColourRampCube(probe.SpecularCube);
            radiance = g.Rgb(g.SampleCube(b.Cube("reflection_0", cube), direction,
                g.Multiply(surface.Roughness, g.Constant(probe.SpecularCube.MipCount - 1f))));
        }
        else if (mode == "brdf")
        {
            var unit = new TextureCubeAsset(1, Enumerable.Range(0, 6).Select(_ => new float[] { 1, 1, 1, 1 }).ToArray());
            radiance = MaterialEnvironment.SpecularRadiance(g, surface, b.Cube("unit", unit), 1, g.Constant(1f), g.Constant(0f));
        }
        else
        {
            var position = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
            if (mode == "position")
            {
                g.RegisterNative(new("decompositionPositionColor", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                    [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "point*0.125+0.5", [ShaderStage.Fragment], []));
                radiance = g.Call<ShaderFloat3>("decompositionPositionColor", null, ShaderValue.From(position));
            }
            else if (mode == "influence")
            {
                g.RegisterNative(new("decompositionSphereColor", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                    [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("radius", ShaderValueType.Float)],
                    "float3(pow(max(1.0-dot(point-center,point-center)/(radius*radius),0.0),2.0))", [ShaderStage.Fragment], []));
                radiance = g.Call<ShaderFloat3>("decompositionSphereColor", null, ShaderValue.From(position),
                    ShaderValue.From(g.Constant(probe.Position, ShaderSemantic.WorldPosition)), ShaderValue.From(g.Constant(probe.InfluenceRadius)));
            }
            else throw new RenderContractException("VERIFY_PROBE_COLOUR_MODE");
        }
        return b.BuildSurface("probeColourDecomposition", surface with { LightingRadiance = radiance });
    }

    private static TextureCubeAsset ProbeColourRampCube(TextureCubeAsset shape)
    {
        var levels = new List<float[][]>();
        for (int mip = 0; mip < shape.MipCount; mip++)
        {
            int size = shape.Extent(mip); var faces = new float[6][];
            for (int face = 0; face < faces.Length; face++)
            {
                var values = new float[size * size * 4]; faces[face] = values;
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    int offset = (y * size + x) * 4;
                    values[offset] = (x + .5f) / size; values[offset + 1] = (y + .5f) / size;
                    values[offset + 2] = mip; values[offset + 3] = 1;
                }
            }
            levels.Add(faces);
        }
        return TextureCubeAsset.FromMips(shape.Size, levels);
    }

    private static void ProbeColourDecompositionGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report,
        ProbeColourDecompositionSummary summary, StaticSpecularProbe probe)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(ReflectionQualityWidth, ReflectionQualityHeight, ReflectionQualityWidth, ReflectionQualityHeight);
        var observations = new Dictionary<string, float[][]>(StringComparer.Ordinal);
        var rampCube = ProbeColourRampCube(probe.SpecularCube); summary.SyntheticRampCubeSha256 = rampCube.ContentSha256;
        File.WriteAllBytes(Path.Combine(output, "synthetic-ramp.cube"), CubePayload.Encode(rampCube));
        foreach (string mode in new[] { "full", "direction", "cube", "brdf", "influence", "position", "ramp" })
        {
            var material = ProbeColourDecompositionMaterial(probe, mode); var values = new float[2][]; observations.Add(mode, values);
            summary.ModeCount = observations.Count;
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device ??= session.DeviceInfo;
                var first = ReflectionQualityReceivers(report.BuildHash, true, 0, .1f, material);
                var applied = job.TryApply(session, session.Revision, first, "world", settings, effects,
                    c => { c.Material("receiver", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                Check("probe-colour-public-apply-" + mode, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public C# Material/Scene/Camera composition, without source Capture.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                foreach (int camera in new[] { 0, 1 })
                {
                    var input = ReflectionQualityReceivers(report.BuildHash, true, camera, .1f, material).ToForwardFrameInput();
                    var capture = session.Capture(input); var hdr = session.ReadPipelineTensor("extracted"); values[camera] = hdr;
                    Check("probe-colour-finite-" + mode + "-c" + camera, hdr.Length == ReflectionQualityWidth * ReflectionQualityHeight * 4 && hdr.All(float.IsFinite),
                        "Explicit RGBA32F observation; failed components are not ignored.");
                    string stem = Path.Combine(output, mode + "-c" + camera);
                    File.WriteAllBytes(stem + ".raw", MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
                    PngCapture.Write(stem + ".png", capture.ColorRgba, ReflectionQualityWidth, ReflectionQualityHeight);
                    summary.RawObservations.Add(new(mode, camera, Hash(MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray())));
                    summary.CaptureCount = summary.RawObservations.Count;
                    _ = session.Draw(input);
                    Check("probe-colour-normal-zero-" + mode + "-c" + camera, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                        "Only the requested component Capture reads back images; normal Draw transfers no image or tensor.");
                }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        foreach (int camera in new[] { 0, 1 })
        {
            var scene = ReflectionQualityReceivers(report.BuildHash, true, camera, .1f, null).ToForwardFrameInput().Scene;
            var measurement = ProbeColourDecompositionMeasure(scene, probe, camera, observations); summary.Cameras.Add(measurement);
            Check("probe-colour-components-complete-c" + camera, measurement.CheckedPixels >= 8 && measurement.ReceiverCount == 3 && measurement.RampInteriorPixels >= 8,
                "Identical independent triangle ROI for all seven observations. The ramp uses a smaller same-face footprint subset. Numerical residuals are recorded, not fitted or accepted by changing the old HDR tolerance.");
        }
        Check("probe-colour-resources", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0 && !t.Poisoned),
            "All accepted, previous and diagnostic renderer owners reclaimed their tracked resources.");
    }

    private static ProbeColourDecompositionCamera ProbeColourDecompositionMeasure(ForwardScene receivers, StaticSpecularProbe probe, int camera,
        Dictionary<string, float[][]> observations)
    {
        var result = new ProbeColourDecompositionCamera { Camera = camera }; var ids = new HashSet<uint>();
        var eye = new VisibilityD3(receivers.Camera.Eye); var towardEye = ReflectionQualityNormalize(new(receivers.Camera.ViewDirection));
        var forward = towardEye * -1; var right = ReflectionQualityNormalize(forward.Cross(new(0, 0, 1))); var up = ReflectionQualityNormalize(right.Cross(forward));
        var proxy = ReflectionQualityProxy(new string('a', 64), probe.ParallaxBox!);
        var cpuBrdf = StaticSpecularBrdf(ReflectionQualityBase, .7f, .1f, (float)towardEye.Z);
        Vector3 Pixel(string mode, int offset) { var raw = observations[mode][camera]; return new(raw[offset], raw[offset + 1], raw[offset + 2]); }
        foreach (int y in Enumerable.Range(0, ReflectionQualityHeight)) foreach (int x in Enumerable.Range(0, ReflectionQualityWidth))
        {
            var origin = ReflectionQualityAdd(eye, ReflectionQualityAdd(right * (6 * ((x + .5) / ReflectionQualityWidth - .5)), up * (5 * (.5 - (y + .5) / ReflectionQualityHeight))));
            var visible = SceneTuningFirst(receivers, origin, forward, .05, 30);
            if (!double.IsFinite(visible.Axis) || visible.EdgeMargin < .03) continue;
            result.CheckedPixels++; ids.Add(visible.ObjectId);
            var point = ReflectionQualityAdd(origin, forward * visible.Axis); var cpuPosition = new Vector3((float)point.X, (float)point.Y, (float)point.Z);
            var mirrored = new VisibilityD3(origin.X, origin.Y, 2 * point.Z - origin.Z); var ray = ReflectionQualityNormalize(point - mirrored);
            var projected = ReflectionQualityBoxDirection(proxy, probe.ParallaxBox!, point, ray, new(probe.Position));
            var cpuDirection = new Vector3((float)projected.X, (float)projected.Y, (float)projected.Z);
            int offset = (y * ReflectionQualityWidth + x) * 4;
            var full = Pixel("full", offset); var gpuCube = Pixel("cube", offset); var gpuBrdf = Pixel("brdf", offset); var gpuWeight = Pixel("influence", offset);
            var gpuDirection = Pixel("direction", offset) * 2 - Vector3.One; var gpuPosition = (Pixel("position", offset) - new Vector3(.5f)) * 8;
            float CpuWeight(Vector3 p) { float value = MathF.Max(1 - Vector3.DistanceSquared(p, probe.Position) / (probe.InfluenceRadius * probe.InfluenceRadius), 0); return value * value; }
            Vector3 CpuCube(Vector3 d) { var sample = ReflectionQualityCubeSample(probe.SpecularCube, d, .1f * (probe.SpecularCube.MipCount - 1)); return new(sample.X, sample.Y, sample.Z); }
            var cpuCube = CpuCube(cpuDirection); var cpuCubeFromGpuDirection = CpuCube(gpuDirection);
            float cpuWeight = CpuWeight(cpuPosition), cpuWeightFromGpuPosition = CpuWeight(gpuPosition);
            var recomposed = gpuCube * gpuBrdf * gpuWeight;
            var row = new ProbeColourDecompositionPixel(x, y, visible.ObjectId, ReflectionQualityVector(cpuPosition), ReflectionQualityVector(gpuPosition),
                ReflectionQualityVector(cpuDirection), ReflectionQualityVector(gpuDirection), ReflectionQualityVector(full), ReflectionQualityVector(gpuCube),
                ReflectionQualityVector(cpuCubeFromGpuDirection), ReflectionQualityVector(gpuBrdf), ReflectionQualityVector(gpuWeight),
                Vector3.Distance(full, cpuCube * cpuBrdf * cpuWeight), Vector3.Distance(full, recomposed),
                Vector3.Distance(gpuCube, cpuCubeFromGpuDirection));
            result.MaximumFullVsGeometricCpu = Math.Max(result.MaximumFullVsGeometricCpu, row.FullVsGeometricCpu);
            result.MaximumFullVsRecomposedGpu = Math.Max(result.MaximumFullVsRecomposedGpu, row.FullVsRecomposedGpu);
            result.MaximumCubeVsGeometricCpu = Math.Max(result.MaximumCubeVsGeometricCpu, Vector3.Distance(gpuCube, cpuCube));
            result.MaximumCubeVsCpuFromGpuDirection = Math.Max(result.MaximumCubeVsCpuFromGpuDirection, row.CubeVsCpuFromGpuDirection);
            result.MaximumFullVsCpuCubeWithGpuBrdfAndInfluence = Math.Max(result.MaximumFullVsCpuCubeWithGpuBrdfAndInfluence, Vector3.Distance(full, cpuCubeFromGpuDirection * gpuBrdf * gpuWeight));
            result.MaximumBrdfVsCpu = Math.Max(result.MaximumBrdfVsCpu, Vector3.Distance(gpuBrdf, cpuBrdf));
            result.MaximumInfluenceVsCpuPosition = Math.Max(result.MaximumInfluenceVsCpuPosition, Vector3.Distance(gpuWeight, new Vector3(cpuWeight)));
            result.MaximumInfluenceVsGpuPosition = Math.Max(result.MaximumInfluenceVsGpuPosition, Vector3.Distance(gpuWeight, new Vector3(cpuWeightFromGpuPosition)));
            result.MaximumGpuPositionDistance = Math.Max(result.MaximumGpuPositionDistance, Vector3.Distance(gpuPosition, cpuPosition));
            result.MaximumGpuDirectionDistance = Math.Max(result.MaximumGpuDirectionDistance, Vector3.Distance(gpuDirection, cpuDirection));
            result.Pixels.Add(row);
            // On a bilinear footprint completely inside one face, an affine texel-center ramp
            // reproduces its normalized face coordinate at every mip. B is constant per mip,
            // so mip mixing is observed separately from the Cube's HDR gradients and BRDF.
            float lod = .1f * (probe.SpecularCube.MipCount - 1); int low = (int)MathF.Floor(lod), high = Math.Min(low + 1, probe.SpecularCube.MipCount - 1);
            var projection = StaticProbeProject(gpuDirection);
            bool Interior(int mip)
            {
                int size = probe.SpecularCube.Extent(mip);
                int tx = (int)MathF.Floor((projection.U + 1) * .5f * size - .5f), ty = (int)MathF.Floor((projection.V + 1) * .5f * size - .5f);
                return tx >= 0 && ty >= 0 && tx + 1 < size && ty + 1 < size;
            }
            if (Interior(low) && Interior(high))
            {
                var ramp = Pixel("ramp", offset); var expected = new Vector3((projection.U + 1) * .5f, (projection.V + 1) * .5f, lod);
                double projectionError = Vector2.Distance(new(ramp.X, ramp.Y), new(expected.X, expected.Y));
                double mipError = Math.Abs(ramp.Z - expected.Z);
                result.RampInteriorPixels++;
                result.MaximumRampProjectionUvDistance = Math.Max(result.MaximumRampProjectionUvDistance, projectionError);
                result.MaximumRampUError = Math.Max(result.MaximumRampUError, Math.Abs(ramp.X - expected.X));
                result.MaximumRampVError = Math.Max(result.MaximumRampVError, Math.Abs(ramp.Y - expected.Y));
                result.MaximumRampMipMixError = Math.Max(result.MaximumRampMipMixError, mipError);
                result.RampPoints.Add(new(x, y, projection.Face, ReflectionQualityVector(expected), ReflectionQualityVector(ramp), projectionError, mipError));
            }
        }
        result.ReceiverCount = ids.Count; return result;
    }
}

internal sealed class ProbeColourDecompositionSummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string? Failure { get; set; }
    public string Scope { get; set; } = "Cause decomposition only. A saved C32/Specular16 AABB Probe, two existing orthographic Cameras, roughness .1, three real receiver planes. Seven public material recipes, 14 requested Captures, separate full Radiance, encoded WorldDirection, Cube RGB, unit Cube split-sum BRDF, sphere influence, encoded WorldPosition and a synthetic per-face/mip texel-center UV/mip ramp. The ramp's low/high footprints must both lie inside the selected face; remaining ramp pixels are excluded from the projection/mip diagnostic, not from the original six component observations. No Bake, no new acceptance tolerance, no change to the failed reflection-quality observations. CPU Cube is the existing evaluation-only seamless reference. Recomposition uses independently captured GPU parts; differences between optimized recipes are retained. Source freshness, device conformance and general GI quality are not certified by loading the saved SPB.";
    public int ModeCount { get; set; }
    public int CaptureCount { get; set; }
    public string InputSha256 { get; set; } = "";
    public string SpecularCubeSha256 { get; set; } = "";
    public string SyntheticRampCubeSha256 { get; set; } = "";
    public List<ProbeColourRawObservation> RawObservations { get; set; } = [];
    public List<ProbeColourDecompositionCamera> Cameras { get; set; } = [];
}
internal sealed record ProbeColourRawObservation(string Mode, int Camera, string RawSha256);
internal sealed class ProbeColourDecompositionCamera
{
    public int Camera { get; set; }
    public int CheckedPixels { get; set; }
    public int ReceiverCount { get; set; }
    public double MaximumFullVsGeometricCpu { get; set; }
    public double MaximumFullVsRecomposedGpu { get; set; }
    public double MaximumCubeVsGeometricCpu { get; set; }
    public double MaximumCubeVsCpuFromGpuDirection { get; set; }
    public double MaximumFullVsCpuCubeWithGpuBrdfAndInfluence { get; set; }
    public double MaximumBrdfVsCpu { get; set; }
    public double MaximumInfluenceVsCpuPosition { get; set; }
    public double MaximumInfluenceVsGpuPosition { get; set; }
    public double MaximumGpuPositionDistance { get; set; }
    public double MaximumGpuDirectionDistance { get; set; }
    public int RampInteriorPixels { get; set; }
    public double MaximumRampProjectionUvDistance { get; set; }
    public double MaximumRampUError { get; set; }
    public double MaximumRampVError { get; set; }
    public double MaximumRampMipMixError { get; set; }
    public List<ProbeColourDecompositionPixel> Pixels { get; set; } = [];
    public List<ProbeColourRampPoint> RampPoints { get; set; } = [];
}
internal sealed record ProbeColourRampPoint(int X, int Y, int Face, StaticProbeAssetVector3 ExpectedUvMip, StaticProbeAssetVector3 GpuUvMip,
    double ProjectionUvDistance, double MipMixError);
internal sealed record ProbeColourDecompositionPixel(int X, int Y, uint ReceiverId, StaticProbeAssetVector3 CpuPosition,
    StaticProbeAssetVector3 GpuPosition, StaticProbeAssetVector3 CpuDirection, StaticProbeAssetVector3 GpuDirection, StaticProbeAssetVector3 Full,
    StaticProbeAssetVector3 GpuCube, StaticProbeAssetVector3 CpuCubeFromGpuDirection, StaticProbeAssetVector3 GpuBrdf, StaticProbeAssetVector3 GpuInfluence,
    double FullVsGeometricCpu, double FullVsRecomposedGpu, double CubeVsCpuFromGpuDirection);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ProbeColourDecompositionSummary))]
internal sealed partial class ProbeColourDecompositionJson : JsonSerializerContext;
