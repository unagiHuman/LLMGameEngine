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
    private static readonly Vector3 ReflectionPlacementOutside = new(.025f, .04f, .055f);
    private static readonly string[] ReflectionPlacementModes = ["baseline", "one-better", "pair", "pair-projected", "pair-projected-mask"];
    private static readonly StaticSpecularProbeCaptureOptions[] ReflectionPlacementOptions = [
        ReflectionQualityOptions("baseline", false) with { SpecularSize = 8 },
        ReflectionQualityOptions("east", false) with { Position = new(-.7f, -1.6f, 1), SpecularSize = 8 },
        ReflectionQualityOptions("north", false) with { Position = new(-2, 2, 1), SpecularSize = 8 }];

    private static int StaticProbeReflectionPlacementRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { if (gpu) return 2; gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var summary = new ProbeReflectionPlacementSummary { Runtime = report.Runtime };
        try
        {
            ReflectionPlacementCpu(report.BuildHash, summary); AuthoringCatalogCpuChecks();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                ReflectionPlacementGpu(new(cooker), options["--shaders"], output, report, summary); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure;
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, ProbeReflectionPlacementJson.Default.ProbeReflectionPlacementSummary) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static ProbeReflectionPlacementPixel[] ReflectionPlacementPixels(string hash, int camera)
    {
        var receivers = ReflectionQualityReceivers(hash, false, camera, .1f, null).ToForwardFrameInput().Scene;
        var result = new List<ProbeReflectionPlacementPixel>(); var eye = new VisibilityD3(receivers.Camera.Eye);
        var view = ReflectionQualityNormalize(new(receivers.Camera.ViewDirection)); var forward = view * -1;
        var right = ReflectionQualityNormalize(forward.Cross(new(0, 0, 1))); var up = ReflectionQualityNormalize(right.Cross(forward));
        for (int y = 0; y < ReflectionQualityHeight; y++) for (int x = 0; x < ReflectionQualityWidth; x++)
        {
            var origin = ReflectionQualityAdd(eye, ReflectionQualityAdd(right * (6 * ((x + .5) / ReflectionQualityWidth - .5)), up * (5 * (.5 - (y + .5) / ReflectionQualityHeight))));
            var visible = SceneTuningFirst(receivers, origin, forward, .05, 30); if (!double.IsFinite(visible.Axis) || visible.EdgeMargin < .03) continue;
            var p = ReflectionQualityAdd(origin, forward * visible.Axis);
            result.Add(new(camera, x, y, new("c" + camera + "-p" + (y * ReflectionQualityWidth + x), new((float)p.X, (float)p.Y, (float)p.Z),
                Vector3.UnitZ, receivers.Camera.ViewDirection)));
        }
        return result.ToArray();
    }

    private static void ReflectionPlacementCpu(string hash, ProbeReflectionPlacementSummary summary)
    {
        var source = SceneTuningScene(hash, false).ToForwardFrameInput();
        var pixels = new[] { 0, 1 }.SelectMany(c => ReflectionPlacementPixels(hash, c)).ToArray();
        var queries = pixels.Select(p => p.Query).ToArray();
        summary.Placement = StaticProbeReflectionPlacement.Inspect(source, queries, ReflectionPlacementOptions);
        var placement = summary.Placement; var baseline = placement.Candidates.Single(c => c.ProbeId == "baseline");
        Check("reflection-placement-workshop-same-query-geometry", placement.TriangleCount == 148 && placement.DegenerateTriangleCount == 0
            && placement.QueryCount == 148 && placement.ReflectionHitCount == 117 && placement.ReflectionMissCount == 31,
            "Same 14-instance Workshop, actual three receivers and two slanted orthographic Cameras. Explicit points are copied from independent receiver triangle hits.");
        Check("reflection-placement-baseline-hidden-hits", baseline.ReflectionHitsHiddenFromProbe == 27 && baseline.ReceiversHiddenFromProbe == 0
            && Math.Abs(baseline.MeanBoxDirectionErrorDegrees!.Value - 5.2824079) < .0001,
            "Receiver is visible in all queries while 27 actual reflected hits are hidden from baseline Capture. Receiver visibility cannot certify the reflected hit.");
        var single = StaticProbeReflectionPlacement.Inspect(source, queries, [ReflectionPlacementOptions[1]]);
        var pair = StaticProbeReflectionPlacement.Inspect(source, queries, [ReflectionPlacementOptions[1], ReflectionPlacementOptions[2]]);
        summary.BetterPlacement = single; summary.PairPlacement = pair;
        Check("reflection-placement-explicit-one-better", single.Candidates[0].ReflectionHitsHiddenFromProbe == 11
            && single.Candidates[0].ReceiversHiddenFromProbe == 0 && !single.Candidates[0].Placement.NearClipRisk,
            "Author candidate east (-.7,-1.6,1) has 11 hidden actual hits versus baseline27. This is explicit geometry inspection, not an automatic quality guarantee.");
        Check("reflection-placement-pair-hit-visibility-ceiling", pair.QueriesWithSomeUsableCandidate == 117
            && pair.Candidates.All(c => !c.Placement.NearClipRisk),
            "East and north (-2,2,1) have some donor seeing receiver and true hit for every117 hit query; this union is an oracle ceiling, not the executed Shader selection.");
        foreach (var candidate in placement.Candidates)
        {
            candidate.PairEstimate.RequireWithin(SceneTuningExactBudget(candidate.PairEstimate));
            Check("reflection-placement-estimate-" + candidate.ProbeId, candidate.PairEstimate.TotalCaptureFaces == 6
                && candidate.PairEstimate.LogicalCaptureFaces == 12, "Shared HDR+Depth logical and physical Capture budgets remain explicit.");
        }
        var query = queries[0];
        VisibilityReject("reflection-query-empty", () => StaticProbeReflectionPlacement.Inspect(source, [], ReflectionPlacementOptions), "PROBE_REFLECTION_QUERY_CAPACITY");
        VisibilityReject("reflection-query-bound", () => StaticProbeReflectionPlacement.Inspect(source, Enumerable.Range(0, 257).Select(i => query with { Id = "q" + i }), ReflectionPlacementOptions), "PROBE_REFLECTION_QUERY_CAPACITY");
        VisibilityReject("reflection-candidate-bound", () => StaticProbeReflectionPlacement.Inspect(source, [query], Enumerable.Range(0, 9).Select(i => ReflectionPlacementOptions[0] with { Id = "p" + i })), "PROBE_REFLECTION_CANDIDATE_CAPACITY");
        VisibilityReject("reflection-query-zero-normal", () => StaticProbeReflectionPlacement.Inspect(source, [query with { WorldNormal = Vector3.Zero }], ReflectionPlacementOptions), "PROBE_REFLECTION_QUERY");
        VisibilityReject("reflection-query-invalid-position", () => StaticProbeReflectionPlacement.Inspect(source, [query with { ReceiverPosition = new(float.NaN, 0, 0) }], ReflectionPlacementOptions), "PROBE_REFLECTION_QUERY");
        VisibilityReject("reflection-query-duplicate", () => StaticProbeReflectionPlacement.Inspect(source, [query, query], ReflectionPlacementOptions), "PROBE_REFLECTION_QUERY");
        VisibilityReject("reflection-candidate-duplicate", () => StaticProbeReflectionPlacement.Inspect(source, [query], [ReflectionPlacementOptions[0], ReflectionPlacementOptions[0]]), "PROBE_REFLECTION_CANDIDATE");
    }

    private static RenderShaderDefinition ReflectionPlacementMaterial(StaticProbePairBakeResult[] pairs, string mode)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        var visibility = pairs.Select((p, i) => StaticProbeVisibility.Bind(b, p.Visibility, p.Probe.DiffuseProbe, "visibility" + i)).ToArray();
        var probes = pairs.Select(p => p.Probe.SpecularProbe!).ToArray();
        StaticProbeCoverageBuilder coverage = context =>
        {
            int i = context.ProbeIndex; var factor = visibility[i].Factor(context);
            if (mode.StartsWith("pair-projected", StringComparison.Ordinal))
            {
                var projected = MaterialSpecularProbe.ProjectedPosition(b, surface, probes[i]);
                var projectedFactor = visibility[i].Factor(context with { WorldPosition = projected.Position });
                factor = g.Multiply(factor, g.Add(g.Multiply(projected.Valid, projectedFactor), g.Subtract(g.Constant(1f), projected.Valid)));
            }
            if (mode == "pair-projected-mask")
                factor = g.Multiply(factor, StaticProbeCoverage.HalfSpace(context, context.ProbeId == "east" ? -Vector3.UnitY : Vector3.UnitY,
                    context.ProbeId == "east" ? -.4f : .4f, .4f));
            return factor;
        };
        return b.BuildSurface("reflectionPlacement", surface with { LightingRadiance = MaterialSpecularProbe.Radiance(b, surface, probes,
            outsideRadiance: ReflectionPlacementOutside, coverage: coverage) });
    }

    private static void ReflectionPlacementGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report, ProbeReflectionPlacementSummary summary)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var sourceScene = SceneTuningScene(report.BuildHash, false); var source = sourceScene.ToForwardFrameInput();
        byte[] sourceBytes = SceneTuningCapturePackage(job, paths, effects, 32, sourceScene, report);
        File.WriteAllBytes(Path.Combine(output, "workshop-capture.dpv"), sourceBytes); var package = DevelopmentPipelinePackage.Load(sourceBytes);
        var pairs = new List<StaticProbePairBakeResult>();
        foreach (var options in ReflectionPlacementOptions)
        {
            var estimate = StaticProbePairBakePlanning.Estimate(options);
            var baked = StaticProbePairBakePlanning.Bake(package, source, options, SceneTuningExactBudget(estimate)); pairs.Add(baked);
            report.Teardowns.Add(baked.CaptureTeardown); baked.Visibility.RequireCurrentSource(baked.Probe, package, source);
            File.WriteAllBytes(Path.Combine(output, options.Id + ".spb"), baked.Probe.Save()); File.WriteAllBytes(Path.Combine(output, options.Id + ".spv"), baked.Visibility.Save());
            summary.Captures.Add(new(options.Id, options.Position.X, options.Position.Y, options.Position.Z, baked.TotalCaptureFaces,
                baked.Probe.ContentSha256, baked.Visibility.ContentSha256, baked.Timings, estimate.CombinedSavedBytes));
        }
        foreach (string mode in ReflectionPlacementModes)
        {
            var selected = mode == "baseline" ? new[] { pairs[0] } : mode == "one-better" ? new[] { pairs[1] } : new[] { pairs[1], pairs[2] };
            var material = ReflectionPlacementMaterial(selected, mode);
            var settings = new RenderPipelineSettings(ReflectionQualityWidth, ReflectionQualityHeight, ReflectionQualityWidth, ReflectionQualityHeight);
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                var firstScene = ReflectionQualityReceivers(report.BuildHash, false, 0, .1f, material);
                var applied = job.TryApply(session, session.Revision, firstScene, "world", settings, effects,
                    c => { c.Material("receiver", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                Check("reflection-placement-apply-" + mode, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public author recipe.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                foreach (int camera in new[] { 0, 1 })
                {
                    var scene = ReflectionQualityReceivers(report.BuildHash, false, camera, .1f, material); var input = scene.ToForwardFrameInput();
                    var frame = session.Capture(input); var hdr = session.ReadPipelineTensor("extracted"); string tag = mode + "-c" + camera;
                    File.WriteAllBytes(Path.Combine(output, tag + ".raw"), MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
                    PngCapture.Write(Path.Combine(output, tag + ".png"), frame.ColorRgba, ReflectionQualityWidth, ReflectionQualityHeight);
                    var metric = ReflectionPlacementMeasure(report.BuildHash, source.Scene, selected, mode, camera, hdr); summary.Renders.Add(metric);
                    summary.GpuContractObservations.Add(new("reflection-placement-gpu-contract-" + tag, metric.CheckedPixels == 74 && metric.MaximumGpuContractError < .006,
                        "Same predeclared HDR0.006 criterion; independent real receiver coordinates, nearest SPV/Bias and Cube/BRDF contract. max=" + metric.MaximumGpuContractError.ToString("R", CultureInfo.InvariantCulture)));
                    _ = session.Draw(input);
                    Check("reflection-placement-normal-zero-" + tag, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Only explicit diagnostic captures read images/tensors; normal Draw remains GPU only.");
                    if (mode == "pair-projected" && camera == 0)
                    {
                        var bindings = selected.SelectMany((p, i) => new StaticProbePipelineBinding[] {
                            new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "reflection_" + i, p.Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Specular),
                            new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "visibility" + i, p.Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Visibility) }).ToArray();
                        var archive = StaticProbePipelineAsset.Create(job.SaveCurrent(session), selected.Select(p => p.Probe).ToArray(), selected.Select(p => p.Visibility).ToArray(), bindings);
                        byte[] saved = archive.Save(); File.WriteAllBytes(Path.Combine(output, "pair-projected-owned.tpb"), saved);
                        var loaded = StaticProbePipelineAsset.Load(saved); using var cold = loaded.Package.CreateRenderer();
                        try
                        {
                            var coldScene = ReflectionQualityReceivers(report.BuildHash, false, camera, .1f, null);
                            var restored = cold.CaptureComposition(coldScene, "world"); var raw = cold.ReadPipelineTensor("extracted");
                            Check("reflection-placement-owned-pair-projected", saved.AsSpan().SequenceEqual(loaded.Save())
                                && raw.AsSpan().SequenceEqual(hdr) && restored.ColorRgba.AsSpan().SequenceEqual(frame.ColorRgba),
                                "Existing TPB2/DPV budgets, exact pair owners and public projected+coverage expression restore identical HDR/RGBA without author/Cook/Bake.");
                        }
                        finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                    }
                }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        summary.TotalCaptureFaces = summary.Captures.Sum(c => c.CaptureFaces);
        Check("reflection-placement-capture-bound", summary.TotalCaptureFaces == 18 && summary.Renders.Count == 10,
            "Three shared C32 HDR+Depth pairs, reused by ten small views; no per-camera Bake.");
        Check("reflection-placement-resources", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0 && !t.Poisoned),
            "Source, Capture, candidate and cold owners reclaim tracked resources.");
        summary.GpuContractObservationsComplete = true;
        foreach (var observation in summary.GpuContractObservations) Check(observation.Name, observation.Passed, observation.Detail);
    }

    private static ProbeReflectionPlacementRender ReflectionPlacementMeasure(string hash, ForwardScene captured, StaticProbePairBakeResult[] pairs,
        string mode, int camera, float[] hdr)
    {
        var result = new ProbeReflectionPlacementRender { Mode = mode, Camera = camera, Donors = pairs.Length };
        foreach (var pixel in ReflectionPlacementPixels(hash, camera))
        {
            var point = pixel.Query.ReceiverPosition; var origin = new VisibilityD3(point); var view = ReflectionQualityNormalize(new(pixel.Query.TowardEyeDirection));
            var ray = new VisibilityD3(-view.X, -view.Y, view.Z); var trueHit = SceneTuningFirst(captured, origin, ray, 1e-7, 100);
            bool hitExists = double.IsFinite(trueHit.Axis); if (hitExists) result.ReflectionHits++; else result.ReflectionMisses++;
            var truePoint = hitExists ? ReflectionQualityAdd(origin, ray * trueHit.Axis) : default;
            Vector3 sum = Vector3.Zero; float total = 0; bool anyAccepted = false; double hiddenWeight = 0;
            foreach (var pair in pairs)
            {
                var probe = pair.Probe.SpecularProbe!; float influence = MathF.Max(1 - Vector3.DistanceSquared(point, probe.Position) / (probe.InfluenceRadius * probe.InfluenceRadius), 0); influence *= influence;
                float factor = VisibilityReferenceFactor(pair.Visibility, point);
                var box = probe.ParallaxBox!;
                bool inside = point.X >= box.Minimum.X && point.Y >= box.Minimum.Y && point.Z >= box.Minimum.Z
                    && point.X <= box.Maximum.X && point.Y <= box.Maximum.Y && point.Z <= box.Maximum.Z;
                double Axis(double p, double r, double lower, double upper) => Math.Abs(r) > 1e-8 ? (r > 0 ? upper - p : p - lower) / Math.Abs(r) : 1e30;
                double distance = Math.Min(Axis(point.X, ray.X, box.Minimum.X, box.Maximum.X), Math.Min(Axis(point.Y, ray.Y, box.Minimum.Y, box.Maximum.Y), Axis(point.Z, ray.Z, box.Minimum.Z, box.Maximum.Z)));
                var projected = ReflectionQualityAdd(origin, ray * distance);
                if (mode.StartsWith("pair-projected", StringComparison.Ordinal) && inside)
                    factor *= VisibilityReferenceFactor(pair.Visibility, new((float)projected.X, (float)projected.Y, (float)projected.Z));
                if (mode == "pair-projected-mask")
                    factor *= probe.Id == "east" ? Math.Clamp((.4f - point.Y) / .4f + .5f, 0, 1) : Math.Clamp((point.Y - .4f) / .4f + .5f, 0, 1);
                float weight = influence * factor; total += weight; anyAccepted |= weight > 0;
                if (hitExists)
                {
                    var delta = truePoint - new VisibilityD3(probe.Position); var seen = SceneTuningFirst(captured, new(probe.Position), delta, 1e-7, 1.0001);
                    bool visible = !double.IsFinite(seen.Axis) || seen.Axis >= 1 - 1e-5;
                    var receiverDelta = origin - new VisibilityD3(probe.Position);
                    var receiverSeen = SceneTuningFirst(captured, new(probe.Position), receiverDelta, 1e-7, 1.0001);
                    bool receiverVisible = !double.IsFinite(receiverSeen.Axis) || receiverSeen.Axis >= 1 - 1e-5;
                    if (weight > 0 && !visible) { result.AcceptedHiddenDonorHits++; hiddenWeight += weight; }
                    if (weight > 0 && !receiverVisible) result.AcceptedReceiverBlockedDonorHits++;
                    if (weight == 0 && visible && receiverVisible) result.RejectedVisibleDonorHits++;
                }
                var direction = inside ? ReflectionQualityNormalize(projected - new VisibilityD3(probe.Position)) : ray;
                var sample = ReflectionQualityCubeSample(probe.SpecularCube, new((float)direction.X, (float)direction.Y, (float)direction.Z), .1f * (probe.SpecularCube.MipCount - 1));
                var brdf = StaticSpecularBrdf(ReflectionQualityBase, .7f, .1f, (float)view.Z);
                sum += new Vector3(sample.X, sample.Y, sample.Z) * brdf * weight;
            }
            if (hitExists && !anyAccepted) result.HitQueriesWithNoDonor++;
            if (!hitExists && anyAccepted) result.MissQueriesWithDonor++;
            result.HiddenDonorWeight += hiddenWeight / Math.Max(1, total);
            var expected = (sum + ReflectionPlacementOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total);
            int offset = (pixel.Y * ReflectionQualityWidth + pixel.X) * 4;
            result.MaximumGpuContractError = Math.Max(result.MaximumGpuContractError, Vector3.Distance(expected, new(hdr[offset], hdr[offset + 1], hdr[offset + 2])));
            result.CheckedPixels++;
        }
        result.HiddenDonorWeight /= Math.Max(1, result.CheckedPixels);
        return result;
    }
    private sealed record ProbeReflectionPlacementPixel(int Camera, int X, int Y, StaticProbeReflectionPlacementQuery Query);
}

internal sealed class ProbeReflectionPlacementSummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string? Failure { get; set; }
    public string Scope { get; set; } = "One authored Workshop, explicit important receiver/view queries, GPU-free candidate geometry diagnostics and ten small real Forward views. All new candidates including baseline explicitly use SpecularSize8 to fit the existing TPB2/DPV budgets; the earlier Specular16 quality inputs are unchanged. Receiver SPV gating, Box-projected SPV gating and author region masks are separate approximate interventions. Candidate union is an oracle ceiling. Hidden-hit removal versus rejected valid donors is measured; no universal improvement, reflected-ray guarantee, true radiance/path tracing, scheduler, dynamic GI, Console, 1080p, long-term60 or other Target certification.";
    public StaticProbeReflectionPlacementInspection? Placement { get; set; }
    public StaticProbeReflectionPlacementInspection? BetterPlacement { get; set; }
    public StaticProbeReflectionPlacementInspection? PairPlacement { get; set; }
    public int TotalCaptureFaces { get; set; }
    public List<ProbeReflectionPlacementCapture> Captures { get; set; } = [];
    public List<ProbeReflectionPlacementRender> Renders { get; set; } = [];
    public bool GpuContractObservationsComplete { get; set; }
    public List<PipelineCheck> GpuContractObservations { get; set; } = [];
}
internal sealed record ProbeReflectionPlacementCapture(string ProbeId, float X, float Y, float Z, int CaptureFaces,
    string ProbeSha256, string VisibilitySha256, StaticProbePairBakeTimings Timings, long CombinedSavedBytes);
internal sealed class ProbeReflectionPlacementRender
{
    public string Mode { get; set; } = "";
    public int Camera { get; set; }
    public int Donors { get; set; }
    public int CheckedPixels { get; set; }
    public int ReflectionHits { get; set; }
    public int ReflectionMisses { get; set; }
    public int AcceptedHiddenDonorHits { get; set; }
    public int AcceptedReceiverBlockedDonorHits { get; set; }
    public int RejectedVisibleDonorHits { get; set; }
    public int HitQueriesWithNoDonor { get; set; }
    public int MissQueriesWithDonor { get; set; }
    public double HiddenDonorWeight { get; set; }
    public double MaximumGpuContractError { get; set; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ProbeReflectionPlacementSummary))]
internal sealed partial class ProbeReflectionPlacementJson : JsonSerializerContext;
