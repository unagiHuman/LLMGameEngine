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
    private sealed record DepthPair(StaticProbeAsset Probe, StaticProbeVisibilityAsset Visibility);
    private sealed record DepthReference(Vector3 Direction, bool Hit, float Distance, float Width);
    private static readonly string[] DepthModes = ["box", "depth-box", "depth-ray", "depth-outside"];

    private static int ProbeDepthParallaxRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { if (gpu) return 2; gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--input" or "--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--input") || !options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu != options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var summary = new DepthParallaxSummary { Runtime = report.Runtime };
        try
        {
            var pairs = new[] { "east", "north" }.Select(id => new DepthPair(StaticProbeAsset.Load(File.ReadAllBytes(Path.Combine(options["--input"], id + ".spb"))),
                StaticProbeVisibilityAsset.Load(File.ReadAllBytes(Path.Combine(options["--input"], id + ".spv"))))).ToArray();
            foreach (var pair in pairs)
            {
                pair.Visibility.RequireProbe(pair.Probe.DiffuseProbe);
                Check("depth-saved-pair-" + pair.Probe.DiffuseProbe.Id, pair.Probe.SpecularProbe is { SpecularCube.Size: 8 } && pair.Visibility.CaptureSize == 32,
                    "Same saved C32/Specular8 paired inputs; no new Bake or automatic Source-current certification.");
                summary.InputHashes.Add(new(pair.Probe.DiffuseProbe.Id, pair.Probe.ContentSha256, pair.Visibility.ContentSha256));
            }
            DepthCpuChecks(pairs, summary); AuthoringCatalogCpuChecks();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                DepthGpu(new(cooker), options["--shaders"], output, report, summary, pairs); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure; report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, DepthParallaxJson.Default.DepthParallaxSummary) + "\n");
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderShaderDefinition DepthMaterial(DepthPair[] pairs, string mode)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        ShaderExpr<ShaderFloat3> output;
        if (mode is "origin" or "view")
        {
            bool origin = mode == "origin";
            var value = g.Input<ShaderFloat3>(origin ? "worldPosition" : "worldViewDirection", origin ? ShaderSemantic.WorldPosition : ShaderSemantic.WorldDirection);
            g.RegisterNative(new("depthDebugInput", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                [new("v", ShaderValueType.Float3, origin ? ShaderSemantic.WorldPosition : ShaderSemantic.WorldDirection)],
                origin ? "(v+4.0)*0.125" : "v*0.5+0.5", [ShaderStage.Fragment], []));
            output = g.Call<ShaderFloat3>("depthDebugInput", null, ShaderValue.From(value));
        }
        else
        {
            var bindings = pairs.Select((p, i) => StaticProbeVisibility.Bind(b, p.Visibility, p.Probe.DiffuseProbe, "visibility" + i)).ToArray();
            bool traced = mode != "box";
            var traces = traced ? bindings.Select(v => v.TraceReflection(b, surface)).ToArray() : [];
            if (mode.StartsWith("direction-", StringComparison.Ordinal))
            {
                int i = int.Parse(mode.AsSpan(10));
                g.RegisterNative(new("depthDebugDirection", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                    [new("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "v*0.5+0.5", [ShaderStage.Fragment], []));
                output = g.Call<ShaderFloat3>("depthDebugDirection", null, ShaderValue.From(traces[i].Direction));
            }
            else if (mode.StartsWith("trace-", StringComparison.Ordinal))
            {
                int i = int.Parse(mode.AsSpan(6));
                g.RegisterNative(new("depthDebugTrace", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                    [new("hit", ShaderValueType.Float), new("distance", ShaderValueType.Float), new("width", ShaderValueType.Float)], "float3(hit,distance,width)", [ShaderStage.Fragment], []));
                output = g.Call<ShaderFloat3>("depthDebugTrace", null, ShaderValue.From(traces[i].Hit), ShaderValue.From(traces[i].Distance), ShaderValue.From(traces[i].BracketWidth));
            }
            else
            {
                StaticProbeCoverageBuilder coverage = context => mode == "depth-outside"
                    ? g.Multiply(bindings[context.ProbeIndex].Factor(context), traces[context.ProbeIndex].Hit) : bindings[context.ProbeIndex].Factor(context);
                StaticSpecularProbeDirectionBuilder? direction = !traced ? null : context => g.Lerp(
                    mode == "depth-ray" ? context.ReflectionDirection : context.DefaultDirection, traces[context.ProbeIndex].Direction, traces[context.ProbeIndex].Hit);
                output = MaterialSpecularProbe.Radiance(b, surface, pairs.Select(p => p.Probe.SpecularProbe!),
                    outsideRadiance: ReflectionPlacementOutside, coverage: coverage, sampleDirection: direction);
            }
        }
        return b.BuildSurface("depthReflection", surface with { LightingRadiance = output });
    }

    private static void DepthCpuChecks(DepthPair[] pairs, DepthParallaxSummary summary)
    {
        foreach (string mode in DepthModes)
        {
            var definition = DepthMaterial(pairs, mode); var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(definition.Program));
            Check("depth-public-recipe-" + mode, generated.Success && definition.Program.Resources.Length == 4, "Ordinary typed Material graph with two specular and two saved numeric Cubes.");
            summary.Programs.Add(new(mode, definition.Program.Nodes.Length, definition.Program.NativeFunctions.Length, definition.Program.Resources.Length));
        }
        var d = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        var bindings = pairs.Select((p, i) => StaticProbeVisibility.Bind(d, p.Visibility, p.Probe.DiffuseProbe, "visibility" + i)).ToArray();
        var traces = bindings.Select(v => v.TraceReflection(d, d.Surface)).ToArray();
        var light = MaterialSpecularProbe.Radiance(d, d.Surface, pairs.Select(p => p.Probe.SpecularProbe!),
            coverage: c => bindings[c.ProbeIndex].Factor(c), sampleDirection: c => d.Graph.Lerp(c.DefaultDirection, traces[c.ProbeIndex].Direction, traces[c.ProbeIndex].Hit));
        var deferred = d.BuildRadiance("depthDeferred", light, false);
        Check("depth-deferred-public-generation", ShaderCompiler.Generate(deferred.Program, bindingAbi: GBufferLightingShaderAuthoring.AbiFor(deferred.Program)).Success,
            "Same public recipe generates a Compute G-buffer reader; actual GPU quality below is Forward only.");
        foreach (var invalid in new[] { new StaticProbeDepthParallaxOptions(Steps: 9), new(RefinementSteps: 5), new(MaxDistance: float.NaN), new(OriginBias: 8), new(MaximumBracketWidth: 0), new(AxisBias: -1) })
            VisibilityReject("depth-invalid-options", () => { var b = new RenderShaderBuilder(RenderShaderKind.Material); var s = b.MaterialSurface(); StaticProbeVisibility.Bind(b, pairs[0].Visibility, pairs[0].Probe.DiffuseProbe).TraceReflection(b, s, invalid); }, "PROBE_DEPTH_PARALLAX_OPTIONS");
        VisibilityReject("depth-foreign-builder", () => { var a = new RenderShaderBuilder(RenderShaderKind.Material); var b = new RenderShaderBuilder(RenderShaderKind.Material);
            StaticProbeVisibility.Bind(a, pairs[0].Visibility, pairs[0].Probe.DiffuseProbe).TraceReflection(b, b.MaterialSurface()); }, "PROBE_VISIBILITY_GRAPH_OWNER");
    }

    private static void DepthGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report, DepthParallaxSummary summary, DepthPair[] pairs)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var values = new Dictionary<string, float[]>();
        foreach (string mode in new[] { "origin", "view", "direction-0", "trace-0", "direction-1", "trace-1" }.Concat(DepthModes))
        {
            var material = DepthMaterial(pairs, mode); var settings = new RenderPipelineSettings(48, 32, 48, 32);
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                var scene = ReflectionQualityReceivers(report.BuildHash, false, 0, .1f, material);
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => { c.Material("receiver", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                Check("depth-apply-" + mode, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public recipe.");
                if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
                for (int camera = 0; camera < 2; camera++)
                {
                    scene = ReflectionQualityReceivers(report.BuildHash, false, camera, .1f, material); var input = scene.ToForwardFrameInput();
                    var capture = session.Capture(input); var tensor = session.ReadPipelineTensor("extracted"); string tag = mode + "-c" + camera; values.Add(tag, tensor);
                    File.WriteAllBytes(Path.Combine(output, tag + ".raw"), MemoryMarshal.AsBytes(tensor.AsSpan()).ToArray());
                    if (DepthModes.Contains(mode)) PngCapture.Write(Path.Combine(output, tag + ".png"), capture.ColorRgba, 48, 32);
                    _ = session.Draw(input); Check("depth-normal-zero-" + tag, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Diagnostic reads are explicit; normal Draw is GPU only.");
                    if (mode == "depth-box" && camera == 0)
                    {
                        var assetBindings = pairs.SelectMany((p, i) => new StaticProbePipelineBinding[] {
                            new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "reflection_" + i, p.Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Specular),
                            new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "visibility" + i, p.Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Visibility) }).ToArray();
                        var pipeline = job.SaveCurrent(session); summary.PairPipelineBytes = pipeline.Length; File.WriteAllBytes(Path.Combine(output, "depth-pair.dpv"), pipeline);
                        try
                        {
                            var archive = StaticProbePipelineAsset.Create(pipeline, pairs.Select(p => p.Probe).ToArray(), pairs.Select(p => p.Visibility).ToArray(), assetBindings);
                            summary.PairOwnedBytes = archive.Save().Length; summary.PairOwnedStatus = "accepted";
                        }
                        catch (RenderContractException e) when (e.Code == "PROBE_PIPELINE_SIZE")
                        { summary.PairOwnedStatus = e.Code; Check("depth-owned-pair-budget", true, "The larger two-donor IR exceeds the unchanged TPB2 budget and is explicitly rejected; the DPV comparison is retained."); }
                    }
                }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        DepthSingleOwned(job, paths, effects, output, report, summary, pairs[0]);
        DepthMeasure(report.BuildHash, pairs, values, summary);
        Check("depth-resources", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0 && !t.Poisoned), "All normal owners reclaimed.");
        summary.ObservationsComplete = true;
        foreach (var check in summary.ContractObservations) Check(check.Name, check.Passed, check.Detail);
    }

    private static void DepthSingleOwned(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineShaderPaths effects,
        string output, PipelineReport report, DepthParallaxSummary summary, DepthPair pair)
    {
        var material = DepthMaterial([pair], "depth-box"); var settings = new RenderPipelineSettings(48, 32, 48, 32);
        using var session = job.CreateSession(paths, settings, effects);
        try
        {
            var scene = ReflectionQualityReceivers(report.BuildHash, false, 0, .1f, material);
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => { c.Material("receiver", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            Check("depth-single-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Single donor recipe.");
            if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
            var original = session.Capture(scene.ToForwardFrameInput()); var tensor = session.ReadPipelineTensor("extracted");
            StaticProbePipelineBinding[] bindings = [
                new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "reflection_0", pair.Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Specular),
                new(StaticProbePipelineBindingTarget.MaterialDefault, "receiver", "visibility0", pair.Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Visibility)];
            var archive = StaticProbePipelineAsset.Create(job.SaveCurrent(session), [pair.Probe], [pair.Visibility], bindings); var saved = archive.Save();
            summary.OwnedBytes = saved.Length; File.WriteAllBytes(Path.Combine(output, "depth-single-owned.tpb"), saved);
            var loaded = StaticProbePipelineAsset.Load(saved); using var cold = loaded.Package.CreateRenderer();
            try
            {
                var restored = cold.CaptureComposition(ReflectionQualityReceivers(report.BuildHash, false, 0, .1f, null), "world");
                Check("depth-owned-cold", saved.AsSpan().SequenceEqual(loaded.Save()) && restored.ColorRgba.AsSpan().SequenceEqual(original.ColorRgba)
                    && cold.ReadPipelineTensor("extracted").AsSpan().SequenceEqual(tensor), "Single donor fits existing TPB2; exact SPV guards and cold HDR/RGBA restore without Cook/Bake.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static DepthReference DepthCpuTrace(StaticProbeVisibilityAsset visibility, Vector3 origin, Vector3 ray)
    {
        ray = Vector3.Normalize(ray); float low = 0, high = 0; bool found = false;
        bool Range(Vector3 p) { var delta = Vector3.Abs(p - visibility.Position); float axis = MathF.Max(delta.X, MathF.Max(delta.Y, delta.Z)); return axis >= visibility.NearPlane && axis < visibility.FarPlane; }
        var config = new StaticProbeDepthParallaxOptions(); float previousT = config.OriginBias; var point = origin + ray * previousT;
        bool previousRange = Range(point), previousVisible = VisibilityReferenceFactor(visibility, point, config.AxisBias) > .5f;
        for (int step = 1; step <= config.Steps; step++)
        {
            float t = config.OriginBias + (config.MaxDistance - config.OriginBias) * step / config.Steps; point = origin + ray * t;
            bool range = Range(point), visible = VisibilityReferenceFactor(visibility, point, config.AxisBias) > .5f;
            if (!found && previousRange && range && previousVisible && !visible) { found = true; low = previousT; high = t; }
            previousT = t; previousRange = range; previousVisible = visible;
        }
        for (int step = 0; step < config.RefinementSteps; step++)
        {
            float mid = (low + high) * .5f; point = origin + ray * mid; found &= Range(point);
            bool visible = VisibilityReferenceFactor(visibility, point, config.AxisBias) > .5f;
            if (found) { if (visible) low = mid; else high = mid; }
        }
        var deltaHit = origin + ray * low - visibility.Position;
        bool hit = found && Range(origin + ray * low) && Range(origin + ray * high) && high - low <= config.MaximumBracketWidth && deltaHit.LengthSquared() > 1e-12f;
        return new(hit ? Vector3.Normalize(deltaHit) : ray, hit, hit ? low : 0, hit ? high - low : 0);
    }

    private static Vector3 DepthBox(StaticSpecularProbe probe, Vector3 point, Vector3 ray)
    {
        var box = probe.ParallaxBox!; if (point.X < box.Minimum.X || point.Y < box.Minimum.Y || point.Z < box.Minimum.Z || point.X > box.Maximum.X || point.Y > box.Maximum.Y || point.Z > box.Maximum.Z) return ray;
        float Axis(float p, float r, float min, float max) => MathF.Abs(r) > 1e-8f ? MathF.Max((r > 0 ? max - p : p - min) / MathF.Abs(r), 0) : 1e30f;
        float t = MathF.Min(Axis(point.X, ray.X, box.Minimum.X, box.Maximum.X), MathF.Min(Axis(point.Y, ray.Y, box.Minimum.Y, box.Maximum.Y), Axis(point.Z, ray.Z, box.Minimum.Z, box.Maximum.Z)));
        return Vector3.Normalize(point + ray * t - probe.Position);
    }

    private static void DepthMeasure(string hash, DepthPair[] pairs, Dictionary<string, float[]> values, DepthParallaxSummary summary)
    {
        var source = SceneTuningScene(hash, false).ToForwardFrameInput().Scene;
        for (int camera = 0; camera < 2; camera++)
        {
            var rows = DepthModes.Select(mode => new DepthParallaxView { Mode = mode, Camera = camera }).ToArray();
            var donors = pairs.Select(p => new DepthParallaxDonor { ProbeId = p.Probe.DiffuseProbe.Id, Camera = camera }).ToArray();
            foreach (var pixel in ReflectionPlacementPixels(hash, camera))
            {
                int o = (pixel.Y * 48 + pixel.X) * 4; Vector3 Rgb(string mode) { var a = values[mode + "-c" + camera]; return new(a[o], a[o + 1], a[o + 2]); }
                var origin = Rgb("origin") * 8 - new Vector3(4); var view = Vector3.Normalize(Rgb("view") * 2 - Vector3.One); var ray = new Vector3(-view.X, -view.Y, view.Z);
                var geometricOrigin = new VisibilityD3(pixel.Query.ReceiverPosition); var geometricView = ReflectionQualityNormalize(new(pixel.Query.TowardEyeDirection));
                var geometricRay = new VisibilityD3(-geometricView.X, -geometricView.Y, geometricView.Z); var hit = SceneTuningFirst(source, geometricOrigin, geometricRay, 1e-7, 100);
                bool trueHit = double.IsFinite(hit.Axis); var truePosition = trueHit ? ReflectionQualityAdd(geometricOrigin, geometricRay * hit.Axis) : default;
                var traced = new DepthReference[pairs.Length]; var factors = new float[pairs.Length];
                for (int i = 0; i < pairs.Length; i++)
                {
                    var meta = Rgb("trace-" + i); var direction = Rgb("direction-" + i) * 2 - Vector3.One; bool accepted = meta.X > .5f;
                    traced[i] = new(direction, accepted, meta.Y, meta.Z); factors[i] = VisibilityReferenceFactor(pairs[i].Visibility, origin);
                    var expected = DepthCpuTrace(pairs[i].Visibility, origin, ray); var metric = donors[i]; metric.Queries++;
                    if (accepted) metric.CorrectionHits++; else metric.FallbackQueries++;
                    if (accepted && !trueHit) metric.FalseHits++; if (!accepted && trueHit) metric.MissedTrueHits++;
                    if (accepted != expected.Hit) metric.FlagMismatches++;
                    metric.MaximumDirectionContractError = Math.Max(metric.MaximumDirectionContractError, Vector3.Distance(direction, expected.Direction));
                    metric.MaximumDistanceContractError = Math.Max(metric.MaximumDistanceContractError, Math.Abs(meta.Y - expected.Distance));
                    if (trueHit)
                    {
                        var target = truePosition - new VisibilityD3(pairs[i].Visibility.Position); var fallback = DepthBox(pairs[i].Probe.SpecularProbe!, origin, ray);
                        metric.BoxAngles.Add(ReflectionQualityAngle(new(fallback), target));
                        metric.DepthBoxAngles.Add(ReflectionQualityAngle(new(accepted ? direction : fallback), target));
                    }
                }
                foreach (var row in rows)
                {
                    Vector3 sum = Vector3.Zero; float total = 0; double hidden = 0; bool any = false;
                    for (int i = 0; i < pairs.Length; i++)
                    {
                        var probe = pairs[i].Probe.SpecularProbe!; var trace = traced[i]; bool corrected = row.Mode != "box" && trace.Hit;
                        var direction = corrected ? trace.Direction : row.Mode == "depth-ray" ? ray : DepthBox(probe, origin, ray);
                        float weight = MathF.Pow(MathF.Max(1 - Vector3.DistanceSquared(origin, probe.Position) / (probe.InfluenceRadius * probe.InfluenceRadius), 0), 2) * factors[i];
                        if (row.Mode == "depth-outside" && !trace.Hit) weight = 0;
                        if (row.Mode != "box" && !trace.Hit) row.FallbackDonorQueries++;
                        if (trueHit)
                        {
                            var visible = SceneTuningFirst(source, new(probe.Position), truePosition - new VisibilityD3(probe.Position), 1e-7, 1.0001);
                            bool actualVisible = !double.IsFinite(visible.Axis) || visible.Axis >= 1 - 1e-5;
                            if (weight > 0 && !actualVisible) { row.AcceptedHiddenDonors++; hidden += weight; }
                        }
                        var cube = ReflectionQualityCubeSample(probe.SpecularCube, direction, .1f * (probe.SpecularCube.MipCount - 1));
                        sum += new Vector3(cube.X, cube.Y, cube.Z) * StaticSpecularBrdf(ReflectionQualityBase, .7f, .1f, view.Z) * weight; total += weight; any |= weight > 0;
                    }
                    var expected = (sum + ReflectionPlacementOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total);
                    row.MaximumHdrContractError = Math.Max(row.MaximumHdrContractError, Vector3.Distance(expected, Rgb(row.Mode)));
                    row.MeanHiddenWeight += hidden / Math.Max(1, total); row.Queries++; if (trueHit) row.TrueHits++; else row.TrueMisses++;
                    if (trueHit && !any) row.HitQueriesWithNoDonor++;
                }
            }
            foreach (var donor in donors)
            {
                summary.Donors.Add(donor);
                summary.ContractObservations.Add(new("depth-trace-contract-" + donor.ProbeId + "-c" + camera,
                    donor.FlagMismatches == 0 && donor.MaximumDirectionContractError < .0003 && donor.MaximumDistanceContractError < .001,
                    "Replay uses independently sampled saved SPV and observed GPU position/view; flags=" + donor.FlagMismatches + " direction=" + donor.MaximumDirectionContractError + " distance=" + donor.MaximumDistanceContractError));
            }
            foreach (var row in rows)
            {
                row.MeanHiddenWeight /= row.Queries; summary.Views.Add(row);
                summary.ContractObservations.Add(new("depth-hdr-contract-" + row.Mode + "-c" + camera, row.Queries == 74 && row.MaximumHdrContractError < .006,
                    "Same predeclared HDR.006; GPU-observed trace direction/hit, independent Cube/BRDF/weight reference; max=" + row.MaximumHdrContractError));
            }
        }
    }
}

internal sealed class DepthParallaxSummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string? Failure { get; set; }
    public string Scope { get; set; } = "Same saved C32/Specular8 east+north pairs, 148 Workshop queries; no new Bake/current-source proof. First captured-shell 1-to-0 crossing is approximate. Four explicit fallback recipes; existing HDR.006 and direction.0003 unchanged. No general ray tracing, SSR quality, dynamic GI, Console,1080p/60 or other Target certification.";
    public StaticProbeDepthParallaxOptions Options { get; set; } = new();
    public List<DepthParallaxInput> InputHashes { get; set; } = [];
    public List<DepthParallaxProgram> Programs { get; set; } = [];
    public List<DepthParallaxDonor> Donors { get; set; } = [];
    public List<DepthParallaxView> Views { get; set; } = [];
    public int OwnedBytes { get; set; }
    public int PairPipelineBytes { get; set; }
    public int PairOwnedBytes { get; set; }
    public string PairOwnedStatus { get; set; } = "not-run";
    public bool ObservationsComplete { get; set; }
    public List<PipelineCheck> ContractObservations { get; set; } = [];
}
internal sealed record DepthParallaxInput(string ProbeId, string ProbeSha256, string VisibilitySha256);
internal sealed record DepthParallaxProgram(string Mode, int Nodes, int NativeFunctions, int Textures);
internal sealed class DepthParallaxDonor
{
    public string ProbeId { get; set; } = "";
    public int Camera { get; set; }
    public int Queries { get; set; }
    public int CorrectionHits { get; set; }
    public int FallbackQueries { get; set; }
    public int FalseHits { get; set; }
    public int MissedTrueHits { get; set; }
    public int FlagMismatches { get; set; }
    public double MaximumDirectionContractError { get; set; }
    public double MaximumDistanceContractError { get; set; }
    public List<double> BoxAngles { get; set; } = [];
    public List<double> DepthBoxAngles { get; set; } = [];
}
internal sealed class DepthParallaxView
{
    public string Mode { get; set; } = "";
    public int Camera { get; set; }
    public int Queries { get; set; }
    public int TrueHits { get; set; }
    public int TrueMisses { get; set; }
    public int FallbackDonorQueries { get; set; }
    public int AcceptedHiddenDonors { get; set; }
    public int HitQueriesWithNoDonor { get; set; }
    public double MeanHiddenWeight { get; set; }
    public double MaximumHdrContractError { get; set; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(DepthParallaxSummary))]
internal sealed partial class DepthParallaxJson : JsonSerializerContext;
