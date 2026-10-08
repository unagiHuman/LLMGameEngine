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
    private const int SceneTuningWidth = 48, SceneTuningHeight = 32;
    private static readonly float[] SceneTuningBiases = [0, .02f, .2f];
    private static readonly string[] SceneTuningRoles = ["floor", "wall", "warm", "cold"];

    private static int StaticProbeSceneTuningRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders" or "--baseline" or "--shadow-package") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var summary = new SceneTuningSummary { Runtime = report.Runtime };
        try
        {
            SceneTuningCpu(report.BuildHash, summary); StaticProbeBudgetCpuChecks(); AuthoringCatalogCpuChecks();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                SceneTuningGpu(new(cooker), options["--shaders"], output, report, summary, options.GetValueOrDefault("--baseline"));
                if(options.TryGetValue("--shadow-package",out var shadowPackage))SceneTuningSharedShadow(shadowPackage,report.BuildHash,output,report,summary);
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure;
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, SceneTuningJson.Default.SceneTuningSummary) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static StaticSpecularProbeCaptureOptions SceneTuningOptions(string id, int size, Vector3 position)
        => new(id, position, 8, size, StaticDiffuseProbeSource.DirectAndEmissionOnly)
        { DiffuseSize = 3, SpecularSize = 8, Samples = 16, NearPlane = .05f, FarPlane = 12 };

    private static StaticProbePairBakeBudget SceneTuningExactBudget(StaticProbePairBakeEstimate estimate)
        => new(new(estimate.Probe.CaptureRadianceTensorBytes, estimate.Probe.ConvolutionIterations, estimate.Probe.SavedAssetBytes),
            new(estimate.Visibility.DepthReadbackBytes, estimate.Visibility.SavedAssetBytes), estimate.CombinedSavedBytes);

    private static void SceneTuningCpu(string hash, SceneTuningSummary summary)
    {
        var source = SceneTuningScene(hash, false).ToForwardFrameInput();
        var safe = SceneTuningOptions("center", 32, new(-2, -.3f, 1));
        var near = SceneTuningOptions("nearWall", 32, new(-.045f, 1.2f, 1));
        var placement = StaticProbePlacement.Inspect(source, safe); var risky = StaticProbePlacement.Inspect(source, near);
        Check("scene-tuning-placement-real-clearance", !placement.NearClipRisk && risky.NearClipRisk && risky.NearestSurfaceDistance is > .024 and < .026
            && risky.NearestSurface?.ObjectId == 10, "Safe center and a position 0.025 world units from the actual partition; conservative sqrt(3)*near warning identifies the uncaptured near hole.");
        summary.CpuPlacements.Add(placement); summary.CpuPlacements.Add(risky);
        var estimate = StaticProbePairBakePlanning.Estimate(safe); var budget = SceneTuningExactBudget(estimate); estimate.RequireWithin(budget);
        Check("scene-tuning-pair-inclusive-budget", estimate.TotalCaptureFaces == 6 && estimate.TotalCapturePixels == 6144
            && estimate.Probe.CaptureRadianceTensorBytes == 98304 && estimate.Visibility.DepthReadbackBytes == 24576,
            "One six-face Capture supplies both payloads; standalone logical units are not total GPU readback, VRAM or duration.");
        VisibilityReject("pair-probe-readback", () => estimate.RequireWithin(budget with { Probe = budget.Probe with { MaximumCaptureRadianceTensorBytes = budget.Probe.MaximumCaptureRadianceTensorBytes - 1 } }), "PROBE_BAKE_BUDGET_READBACK");
        VisibilityReject("pair-convolution", () => estimate.RequireWithin(budget with { Probe = budget.Probe with { MaximumConvolutionIterations = budget.Probe.MaximumConvolutionIterations - 1 } }), "PROBE_BAKE_BUDGET_CONVOLUTION");
        VisibilityReject("pair-probe-save", () => estimate.RequireWithin(budget with { Probe = budget.Probe with { MaximumSavedAssetBytes = budget.Probe.MaximumSavedAssetBytes - 1 } }), "PROBE_BAKE_BUDGET_ASSET");
        VisibilityReject("pair-depth", () => estimate.RequireWithin(budget with { Visibility = budget.Visibility with { MaximumDepthReadbackBytes = budget.Visibility.MaximumDepthReadbackBytes - 1 } }), "PROBE_VISIBILITY_BUDGET_DEPTH");
        VisibilityReject("pair-visibility-save", () => estimate.RequireWithin(budget with { Visibility = budget.Visibility with { MaximumSavedAssetBytes = budget.Visibility.MaximumSavedAssetBytes - 1 } }), "PROBE_VISIBILITY_BUDGET_ASSET");
        VisibilityReject("pair-combined-save", () => estimate.RequireWithin(budget with { MaximumCombinedSavedBytes = estimate.CombinedSavedBytes - 1 }), "PROBE_PAIR_BUDGET_ASSET");
        VisibilityReject("pair-negative", () => estimate.RequireWithin(budget with { MaximumCombinedSavedBytes = -1 }), "PROBE_PAIR_BUDGET_VALUES");
        VisibilityReject("pair-cap", () => estimate.RequireWithin(budget with { MaximumCombinedSavedBytes = (long)StaticProbeAsset.MaximumBytes + StaticProbeVisibilityAsset.MaximumBytes + 1 }), "PROBE_PAIR_BUDGET_VALUES");
        VisibilityReject("pair-invalid-options", () => StaticProbePairBakePlanning.Estimate(safe with { NearPlane = float.NaN }), "PROBE_CAPTURE_VALUES");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { _ = StaticProbePairBakePlanning.Bake(null!, null!, safe, budget, cancelled.Token); throw new RenderContractException("VERIFY_PAIR_CANCEL_MISSING"); }
        catch (OperationCanceledException) { Check("scene-tuning-pair-cancel-before-gpu", true, "Pre-cancel is propagated before even package validation; CPU planning and rejection cases construct no GPU owner."); }
        summary.CpuEstimate = estimate;
    }

    private static RenderShaderDefinition SceneTuningMaterial(string role, bool gbuffer = false)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var s = b.MaterialSurface();
        Vector3 emission = role == "warm" ? new(5, .2f, .08f) : role == "cold" ? new(.08f, .2f, 5) : Vector3.Zero;
        s = s with { Emission = g.Constant(emission, ShaderSemantic.LinearColor) };
        if (!gbuffer) s = s with { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface("workshop" + role, s);
    }

    private static RenderSceneFrame SceneTuningScene(string hash, bool closed, bool owned = false)
    {
        var input = Input(hash); var builder = new RenderSceneBuilder();
        builder.AddMesh(ForwardGeometry.Quad("floor", 0)).AddMesh(ForwardGeometry.Cube("box"));
        foreach (string role in SceneTuningRoles) builder.AddMaterial(input.Scene.Materials[0] with
        { Id = role, BaseColorLinear = new(ProbeQualityBase, 1), Metallic = 0, Roughness = .6f, ProgramBinding = owned ? null : SceneTuningMaterial(role).MaterialBinding(role) });
        // The visible floor is the same opaque geometry included in both Capture jobs; receiver coordinates are never remapped.
        builder.AddInstance("01-workroom-floor", "floor", "floor", Matrix4x4.CreateScale(4, 5, 1) * Matrix4x4.CreateTranslation(-2, 0, 0), 1, false);
        builder.AddInstance("02-corridor-floor", "floor", "floor", Matrix4x4.CreateScale(4, 1.5f, 1) * Matrix4x4.CreateTranslation(2, 0, 0), 2, false);
        void Box(string id, string role, Vector3 half, Vector3 center, uint objectId, float rotation = 0)
            => builder.AddInstance(id, "box", role, Matrix4x4.CreateScale(half) * Matrix4x4.CreateRotationZ(rotation) * Matrix4x4.CreateTranslation(center), objectId, false);
        Box("03-west", "warm", new(.05f, 2.55f, 1.2f), new(-4.05f, 0, 1.2f), 3);
        Box("04-north", "wall", new(2, .05f, 1.2f), new(-2, 2.55f, 1.2f), 4);
        Box("05-south", "wall", new(2, .05f, 1.2f), new(-2, -2.55f, 1.2f), 5);
        Box("06-corridor-north", "wall", new(2, .05f, 1.2f), new(2, .8f, 1.2f), 6);
        Box("07-corridor-south", "wall", new(2, .05f, 1.2f), new(2, -.8f, 1.2f), 7);
        Box("08-east", "cold", new(.05f, .85f, 1.2f), new(4.05f, 0, 1.2f), 8);
        Box("09-partition-south", "wall", new(.02f, 1.125f, 1.2f), new(0, -1.375f, 1.2f), 9);
        Box("10-partition-north", "wall", new(.02f, 1.125f, 1.2f), new(0, 1.375f, 1.2f), 10);
        Box("11-door-lintel", "wall", new(.02f, .25f, .25f), new(0, 0, 2.15f), 11);
        Box("12-door-leaf", "wall", new(.0125f, .25f, .95f), new(0, closed ? 0 : .52f, .95f), 12);
        Box("13-slanted-wall", "wall", new(.04f, .7f, 1.1f), new(-2.3f, .6f, 1.1f), 13, MathF.PI * 25 / 180);
        Box("14-thin-column", "wall", new(.05f, .05f, 1.2f), new(-1, -.5f, 1.2f), 14);
        var projection = Matrix4x4.CreateOrthographic(9, 6, .05f, 20); projection.M22 = -projection.M22;
        var camera = ForwardCamera.Patch with { Eye = new(0, 0, 8), ViewDirection = Vector3.UnitZ,
            ViewProjection = Matrix4x4.CreateLookAt(new(0, 0, 8), Vector3.Zero, Vector3.UnitY) * projection, Ambient = 0, LightIntensity = 0 };
        return builder.AddCamera("view", camera).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }

    private static byte[] SceneTuningCapturePackage(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineShaderPaths effects,
        int size, RenderSceneFrame scene, PipelineReport report)
    {
        var settings = new RenderPipelineSettings(size, size, size, size); using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device = session.DeviceInfo;
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
            { foreach (string role in SceneTuningRoles) c.Material(role, SceneTuningMaterial(role)); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            Check("scene-tuning-capture-source-" + size, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public Scene, Material and Forward authoring; real floors and opaque geometry retained.");
            if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired); return job.SaveCurrent(session);
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static void SceneTuningGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report, SceneTuningSummary summary,string? baseline=null)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        string sourceHash=report.BuildHash;
        if(baseline is not null)
        {
            var prior=JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(baseline,"report.json")),PipelineJson.Default.PipelineReport)!;
            Check("scene-tuning-baseline-runtime",prior.Status=="passed"&&prior.GpuStatus=="passed"&&prior.Runtime==report.Runtime,
                "Fixed successful old-runtime inputs are used; no shader recook is used to create the Capture packages.");
            sourceHash=prior.BuildHash;summary.BaselineDirectory=Path.GetFullPath(baseline);summary.BaselineSourceHostSha256=sourceHash;
        }
        var open = SceneTuningScene(sourceHash, false); var closed = SceneTuningScene(sourceHash, true);
        var bytes16 = baseline is null?SceneTuningCapturePackage(job, paths, effects, 16, open, report):File.ReadAllBytes(Path.Combine(baseline,"capture-c16.dpv"));
        var bytes32 = baseline is null?SceneTuningCapturePackage(job, paths, effects, 32, open, report):File.ReadAllBytes(Path.Combine(baseline,"capture-c32.dpv"));
        File.WriteAllBytes(Path.Combine(output, "capture-c16.dpv"), bytes16); File.WriteAllBytes(Path.Combine(output, "capture-c32.dpv"), bytes32);
        var package16 = DevelopmentPipelinePackage.Load(bytes16); var package32 = DevelopmentPipelinePackage.Load(bytes32);
        var recipes = new[] { SceneTuningOptions("center", 16, new(-2, -.3f, 1)), SceneTuningOptions("center", 32, new(-2, -.3f, 1)),
            SceneTuningOptions("nearWall", 32, new(-.045f, 1.2f, 1)), SceneTuningOptions("center", 32, new(-2, -.3f, 1)) };
        string[] names = ["safe-center-c16", "safe-center-c32", "near-wall-c32", "door-closed-c32"];
        var pairs = new StaticProbePairBakeResult[4]; byte[]? keptProbe = null, keptVisibility = null;
        for (int i = 0; i < pairs.Length; i++)
        {
            var source = (i == 3 ? closed : open).ToForwardFrameInput(); var package = i == 0 ? package16 : package32;
            var estimate = StaticProbePairBakePlanning.Estimate(recipes[i]); var budget = SceneTuningExactBudget(estimate);
            if (i == 1)
            {
                // With genuine input, these errors must still arise before either existing job creates a Renderer.
                VisibilityReject("pair-bake-combined-preflight", () => StaticProbePairBakePlanning.Bake(package, source, recipes[i], budget with { MaximumCombinedSavedBytes = estimate.CombinedSavedBytes - 1 }), "PROBE_PAIR_BUDGET_ASSET");
            }
            if (i == 3)
            {
                keptProbe = pairs[1].Probe.Save(); keptVisibility = pairs[1].Visibility.Save();
                Check("scene-tuning-door-stales-old-pair", StaticProbePairBakePlanning.AssessUpdate(pairs[1].Probe, pairs[1].Visibility, package, source) == StaticProbeUpdateState.RebakeRequired,
                    "The same door ObjectId/mesh is translated across the real opening; existing receipt becomes stale.");
            }
            pairs[i] = StaticProbePairBakePlanning.Bake(package, source, recipes[i], budget);
            var pair = pairs[i]; report.Teardowns.Add(pair.CaptureTeardown);
            pair.Visibility.RequireCurrentSource(pair.Probe, package, source);
            Check("scene-tuning-pair-current-" + names[i], StaticProbePairBakePlanning.AssessUpdate(pair.Probe, pair.Visibility, package, source) == StaticProbeUpdateState.Current
                && pair.TotalCaptureFaces == 6 && pair.DedicatedCaptureRenderers==1&&pair.VisibilityBake.CapturedFaces==0
                && pair.Probe.Save().Length + pair.Visibility.Save().Length == estimate.CombinedSavedBytes,
                "Shared six-face owner completed; exact association/current source and predicted independent archive lengths agree.");
            if(baseline is not null)SceneTuningCompareBaseline(baseline,names[i],pair);
            if (i == 1) SceneTuningInvalidBindings(package, source, recipes[i], budget, pair);
            File.WriteAllBytes(Path.Combine(output, names[i] + ".spb"), pair.Probe.Save()); File.WriteAllBytes(Path.Combine(output, names[i] + ".spv"), pair.Visibility.Save());
            for (int face = 0; face < 6; face++) File.WriteAllBytes(Path.Combine(output, names[i] + "-distance-" + face + ".raw"), MemoryMarshal.AsBytes(pair.Visibility.DistanceCube.CopyFace(face).AsSpan()).ToArray());
            var metrics = new SceneTuningCase { Name = names[i], Placement = StaticProbePlacement.Inspect(source, recipes[i]), Estimate = estimate, Timings = pair.Timings,
                ProbeSha256 = pair.Probe.ContentSha256, VisibilitySha256 = pair.Visibility.ContentSha256 };
            summary.Cases.Add(metrics); SceneTuningDepthMetrics(source, pair.Visibility, metrics); SceneTuningPointMetrics(source, pair.Visibility, metrics);
        }
        Check("scene-tuning-four-pairs-only", pairs.Sum(p => p.TotalCaptureFaces) == 24, "Four shared pairs use twenty-four actual Capture faces; standalone compatibility checks are separate.");
        Check("scene-tuning-old-pair-retained", keptProbe!.AsSpan().SequenceEqual(pairs[1].Probe.Save()) && keptVisibility!.AsSpan().SequenceEqual(pairs[1].Visibility.Save())
            && pairs[3].Visibility.ContentSha256 != pairs[1].Visibility.ContentSha256 && pairs[3].Probe.ContentSha256 != pairs[1].Probe.ContentSha256,
            "Explicit update returns new immutable owners while previous SPB/SPV bytes remain exact.");
        VisibilityReject("pair-assessment-mismatch", () => StaticProbePairBakePlanning.AssessUpdate(pairs[1].Probe, pairs[2].Visibility, package32, open.ToForwardFrameInput()), "PROBE_VISIBILITY_PROBE_MISMATCH");
        // The near-wall donor is reused for the bounded four-Cube diffuse comparison. Both are from the same open Scene.
        var sphere = SceneTuningRender(job, paths, effects, open, [pairs[1]], false, "center-sphere", output, report, summary);
        var controlled = SceneTuningRender(job, paths, effects, open, [pairs[1]], true, "center-visibility", output, report, summary, cold: true);
        summary.SphereVisibilityMaximumChannelDifference = sphere.Zip(controlled, (a, b) => Math.Abs(a - b)).Max();
        summary.SphereVisibilityChangedPixels = Enumerable.Range(0, SceneTuningWidth * SceneTuningHeight).Count(p => Enumerable.Range(0, 3).Any(c => Math.Abs(sphere[p * 4 + c] - controlled[p * 4 + c]) > .001));
        Check("scene-tuning-real-sphere-visibility-difference", summary.SphereVisibilityMaximumChannelDifference > .01 && summary.SphereVisibilityChangedPixels > 0,
            "The same real opaque geometry and Camera produce an actual pre-Post HDR difference when geometry coverage is connected; this is not a universal quality-improvement claim.");
        SceneTuningRender(job, paths, effects, closed, [pairs[3]], true, "door-closed-visibility", output, report, summary);
        SceneTuningRender(job, paths, effects, open, [pairs[1], pairs[2]], true, "two-donor-visibility", output, report, summary);
        SceneTuningSharedDiffuse(package16,open.ToForwardFrameInput(),pairs[0].Probe.DiffuseOptions,output,report,summary);
        Check("scene-tuning-native-teardown", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0 && !r.Poisoned),
            "All observed preparation, pair Bake, accepted/cold renderer owners were disposed after completion.");
    }

    private static void SceneTuningInvalidBindings(DevelopmentPipelinePackage package, ForwardFrameInput source,
        StaticSpecularProbeCaptureOptions options, StaticProbePairBakeBudget budget, StaticProbePairBakeResult old)
    {
        var keptProbe = old.Probe.Save(); var keptVisibility = old.Visibility.Save();
        var original = source.Scene.Materials[0]; var valid = original.ProgramBinding!;
        var cases = new[] { ("unknown-program", new MaterialProgramBinding("notDeclared"), "MATERIAL_PROGRAM_MISSING"),
            ("uniform-binding", valid.WithUniforms(new Dictionary<string, float[]> { ["notDeclaredUniform"] = [1] }), "MATERIAL_UNIFORM_BINDING") };
        foreach (var test in cases)
        {
            var materials = source.Scene.Materials.ToArray(); materials[0] = original with { ProgramBinding = test.Item2 };
            var invalid = source with { Scene = source.Scene with { Materials = materials } };
            VisibilityReject("pair-bake-" + test.Item1, () => StaticProbePairBakePlanning.Bake(package, invalid, options, budget), test.Item3);
            VisibilityReject("pair-assess-" + test.Item1, () => StaticProbePairBakePlanning.AssessUpdate(old.Probe, old.Visibility, package, invalid), test.Item3);
        }
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { _ = StaticProbePairBakePlanning.Bake(package, source, options, budget, cancelled.Token); throw new RenderContractException("VERIFY_PAIR_OLD_CANCEL_MISSING"); }
        catch (OperationCanceledException) { Check("scene-tuning-cancel-old-pair", true, "Pre-cancel of a genuine current input constructs neither job owner and returns no replacement pair."); }
        Check("scene-tuning-invalid-binding-old-owners", keptProbe.AsSpan().SequenceEqual(old.Probe.Save()) && keptVisibility.AsSpan().SequenceEqual(old.Visibility.Save()),
            "Malformed Material bindings are rejected before creating a pair; immutable old owners remain exact.");
    }

    private static RenderGBufferLightingDefinition SceneTuningLighting(StaticProbePairBakeResult[] pairs, bool controlled)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); StaticProbeCoverageBuilder? coverage = null;
        if (controlled)
        {
            var visibility = pairs.Select((p, i) => StaticProbeVisibility.Bind(b, p.Visibility, p.Probe.DiffuseProbe, "visibility" + i)).ToArray();
            coverage = c => visibility[c.ProbeIndex].Factor(c, .02f);
        }
        var diffuse = MaterialDiffuseProbe.Radiance(b, b.Surface, pairs.Select(p => p.Probe.DiffuseProbe), outsideIrradiance: ProbeQualityOutside, coverage: coverage);
        return b.BuildRadiance("workshopLighting", diffuse);
    }

    private static float[] SceneTuningRender(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineShaderPaths effects, RenderSceneFrame scene,
        StaticProbePairBakeResult[] pairs, bool controlled, string name, string output, PipelineReport report, SceneTuningSummary summary, bool cold = false)
    {
        var settings = new RenderPipelineSettings(SceneTuningWidth, SceneTuningHeight, SceneTuningWidth, SceneTuningHeight);
        var lighting = SceneTuningLighting(pairs, controlled); using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device??=session.DeviceInfo;
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
            { foreach (string role in SceneTuningRoles) c.Material(role, SceneTuningMaterial(role, true)); return c.Deferred("scene", "world", "view", lighting).Color; }, RenderTargetProfile.WindowsDeferred);
            Check("scene-tuning-deferred-" + name, applied.Applied && lighting.Cubes.Count == pairs.Length * (controlled ? 2 : 1),
                applied.Diagnostics.FirstOrDefault()?.Code ?? "One public Deferred recipe uses real Scene/Camera coordinates, no AO/UI/History, and the existing Texture limit.");
            if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
            var frame = session.Capture(scene.ToForwardFrameInput()); var hdr = session.ReadDeferredLighting().Values;
            var depth = session.ReadDeferredGBuffer("depth").Values; var ids = session.ReadDeferredGBuffer("objectId").ObjectIds;
            File.WriteAllBytes(Path.Combine(output, name + "-lighting.raw"), MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output, name + "-depth.raw"), MemoryMarshal.AsBytes(depth.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output, name + "-object-id.raw"), MemoryMarshal.AsBytes(ids.AsSpan()).ToArray());
            PngCapture.Write(Path.Combine(output, name + ".png"), frame.ColorRgba, SceneTuningWidth, SceneTuningHeight);
            var metric = SceneTuningGpuOracle(scene.ToForwardFrameInput(), pairs, controlled, name, hdr, depth, ids);
            summary.Renders.Add(metric);
            Check("scene-tuning-gpu-oracle-" + name, metric.CheckedPixels >= 50 && metric.MaximumWorldPositionError < .0002 && metric.MaximumRadianceError < .006,
                "Independent camera-center ray/triangle position and independently snapped Cube/factor/diffuse reference; pixels=" + metric.CheckedPixels + "; position=" + metric.MaximumWorldPositionError.ToString("R", CultureInfo.InvariantCulture)
                + "; HDR=" + metric.MaximumRadianceError.ToString("R", CultureInfo.InvariantCulture));
            _ = session.Draw(scene.ToForwardFrameInput());
            Check("scene-tuning-normal-zero-" + name, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal Draw adds no image/tensor readback; explicit quality captures are separate diagnostics.");
            if (cold)
            {
                byte[] dpv = job.SaveCurrent(session); var bindings = new List<StaticProbePipelineBinding>();
                for (int i = 0; i < pairs.Length; i++)
                {
                    bindings.Add(new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "probe_" + i, pairs[i].Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Diffuse));
                    bindings.Add(new(StaticProbePipelineBindingTarget.DeferredLighting, "scene", "visibility" + i, pairs[i].Probe.DiffuseProbe.Id, StaticProbePipelineComponent.Visibility));
                }
                var archive = StaticProbePipelineAsset.Create(dpv, pairs.Select(p => p.Probe).ToArray(), pairs.Select(p => p.Visibility).ToArray(), bindings);
                var saved = archive.Save(); File.WriteAllBytes(Path.Combine(output, name + ".tpb"), saved); var loaded = StaticProbePipelineAsset.Load(saved);
                Check("scene-tuning-tpb2-full-owner", loaded.Save().AsSpan().SequenceEqual(saved) && loaded.Inspect().Version == 2 && !loaded.Inspect().SourceCurrentVerified
                    && loaded.Inspect().Visibilities.Count == pairs.Length, "TPB2 retains exact independent owners plus sampled Cube paths; loading is not a new Source-current proof.");
                using var restored = loaded.Package.CreateRenderer();
                try
                {
                    var coldScene = SceneTuningScene(scene.ToForwardFrameInput().Binding.AssetHash, false, owned: true); var coldFrame = restored.CaptureComposition(coldScene, "world"); var coldHdr = restored.ReadDeferredLighting().Values;
                    File.WriteAllBytes(Path.Combine(output, name + "-cold-lighting.raw"), MemoryMarshal.AsBytes(coldHdr.AsSpan()).ToArray());
                    PngCapture.Write(Path.Combine(output, name + "-cold.png"), coldFrame.ColorRgba, SceneTuningWidth, SceneTuningHeight);
                    Check("scene-tuning-owned-cold", hdr.AsSpan().SequenceEqual(coldHdr) && frame.ColorRgba.AsSpan().SequenceEqual(coldFrame.ColorRgba),
                        "One fresh renderer restores TPB2's owned DPV; no compile/Bake and no History means identical HDR and PNG schedule.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            return hdr;
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static SceneTuningRenderMetric SceneTuningGpuOracle(ForwardFrameInput source, StaticProbePairBakeResult[] pairs, bool controlled,
        string name, float[] hdr, float[] depth, uint[] ids)
    {
        var result = new SceneTuningRenderMetric { Name = name, Donors = pairs.Length, CubeBindings = pairs.Length * (controlled ? 2 : 1), Controlled = controlled };
        var view = RenderViewInputs.Create(source.Scene.Camera);
        for (int y = 0; y < SceneTuningHeight; y++) for (int x = 0; x < SceneTuningWidth; x++)
        {
            int pixel = y * SceneTuningWidth + x; if (ids[pixel] is not (1 or 2)) continue;
            // This camera is an explicitly authored 9x6 orthographic view. Derive a ray without calling production inverse VP.
            var origin = new VisibilityD3(9 * ((x + .5) / SceneTuningWidth - .5), 6 * (.5 - (y + .5) / SceneTuningHeight), 8);
            var ray = new VisibilityD3(0, 0, -1); var hit = SceneTuningFirst(source.Scene, origin, ray, 0, 20);
            if (hit.ObjectId != ids[pixel] || hit.EdgeMargin < 1e-5) continue;
            var point = new Vector3((float)origin.X, (float)origin.Y, (float)(origin.Z - hit.Axis));
            var reconstructed = view.Sample(new((x + .5f) / SceneTuningWidth, (y + .5f) / SceneTuningHeight), depth[pixel]).WorldPosition;
            result.MaximumWorldPositionError = Math.Max(result.MaximumWorldPositionError, Vector3.Distance(point, reconstructed));
            // A comparison exactly on the nearest-Cube/bias step is not a stable floating point contract ROI.
            if (controlled && pairs.Any(p => Math.Abs(SceneTuningCapturedMargin(p.Visibility, point, .02f)) < .0002)) { result.UnstableComparisonPixels++; continue; }
            Vector3 irradiance = Vector3.Zero; float weightSum = 0;
            foreach (var pair in pairs)
            {
                var donor = pair.Probe.DiffuseProbe; float weight = MathF.Max(1 - Vector3.DistanceSquared(point, donor.Position) / (donor.InfluenceRadius * donor.InfluenceRadius), 0); weight *= weight;
                if (controlled) weight *= VisibilityReferenceFactor(pair.Visibility, point);
                var sample = StaticProbeCubeSample(donor.DiffuseCube, Vector3.UnitZ); irradiance += new Vector3(sample.X, sample.Y, sample.Z) * weight; weightSum += weight;
            }
            var expected = (irradiance + ProbeQualityOutside * MathF.Max(1 - weightSum, 0)) / MathF.Max(1, weightSum) * ProbeQualityBase;
            var actual = new Vector3(hdr[pixel * 4], hdr[pixel * 4 + 1], hdr[pixel * 4 + 2]);
            double error = Vector3.Distance(actual, expected); result.MaximumRadianceError = Math.Max(result.MaximumRadianceError, error);
            result.MeanRadianceError += error; result.CheckedPixels++;
        }
        result.MeanRadianceError /= Math.Max(1, result.CheckedPixels); return result;
    }

    private static void SceneTuningDepthMetrics(ForwardFrameInput source, StaticProbeVisibilityAsset asset, SceneTuningCase metrics)
    {
        int size = asset.CaptureSize; var origin = new VisibilityD3(asset.Position); var result = new SceneTuningDepthMetric();
        for (int face = 0; face < 6; face++)
        {
            var pixels = asset.DistanceCube.CopyFace(face);
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                var ray = VisibilityFaceRay(face, 2 * (x + .5) / size - 1, 2 * (y + .5) / size - 1);
                var hit = SceneTuningFirst(source.Scene, origin, ray, asset.NearPlane, asset.FarPlane); int offset = (y * size + x) * 4;
                bool expectedHit = double.IsFinite(hit.Axis), actualHit = pixels[offset + 1] == 1; result.Rays++;
                if (expectedHit != actualHit) result.HitFlagMismatches++;
                double error = expectedHit && actualHit ? Math.Abs(hit.Axis * Math.Sqrt(ray.Dot(ray)) - pixels[offset]) : 0;
                if (expectedHit && actualHit) { result.ComparedDistances++; result.MaximumDistanceError = Math.Max(result.MaximumDistanceError, error); result.MeanDistanceError += error; }
                bool stable = true;
                foreach (var d in new[] { (-.4, 0d), (.4, 0d), (0d, -.4), (0d, .4) })
                {
                    var adjacent = SceneTuningFirst(source.Scene, origin, VisibilityFaceRay(face, 2 * (x + .5 + d.Item1) / size - 1, 2 * (y + .5 + d.Item2) / size - 1), asset.NearPlane, asset.FarPlane);
                    stable &= adjacent.ObjectId == hit.ObjectId;
                }
                if (stable) { result.StableRays++; if (expectedHit != actualHit) result.StableHitFlagMismatches++; result.MaximumStableDistanceError = Math.Max(result.MaximumStableDistanceError, error); }
            }
        }
        result.MeanDistanceError /= Math.Max(1, result.ComparedDistances); metrics.Depth = result;
        Check("scene-tuning-texel-contract-" + metrics.Name, result.StableRays > 50 && result.StableHitFlagMismatches == 0 && result.MaximumStableDistanceError < .006,
            "Independent double transformed triangles at texel centers; stable rays agree with Raster Depth. All silhouette mismatches are retained separately; stable max=" + result.MaximumStableDistanceError.ToString("R", CultureInfo.InvariantCulture));
    }

    private static void SceneTuningPointMetrics(ForwardFrameInput source, StaticProbeVisibilityAsset asset, SceneTuningCase metrics)
    {
        (string Name, string Group, Vector3 Point)[] points = [
            ("room-west", "stable", new(-3, -1.8f, 0)), ("room-center", "stable", new(-2, -1, 0)),
            ("room-north", "stable", new(-.8f, 1.8f, 0)), ("corridor-center", "stable", new(2, 0, 0)),
            ("corridor-far", "stable", new(3.5f, 0, 0)), ("corridor-side", "stable", new(2, .7f, 0)),
            ("partition-face", "stable", new(-.02f, 1.6f, 1)), ("west-face", "stable", new(-4, -.5f, 1)),
            ("door-edge-a", "silhouette", new(1, .50f, 0)), ("door-edge-b", "silhouette", new(1, .52f, 0)),
            ("door-edge-c", "silhouette", new(1, .53f, 0)), ("door-edge-d", "silhouette", new(1, .55f, 0)),
            ("column-edge-a", "silhouette", new(-.4f, -.72f, 0)), ("column-edge-b", "silhouette", new(-.4f, -.69f, 0)),
            ("slant-edge-a", "silhouette", new(-2.8f, 1.6f, 0)), ("slant-edge-b", "silhouette", new(-2.75f, 1.6f, 0)) ];
        foreach (float bias in SceneTuningBiases)
        {
            var classification = new SceneTuningClassification { AxisBias = bias };
            foreach (var point in points)
            {
                var delta = new VisibilityD3(point.Point) - new VisibilityD3(asset.Position); double axis = delta.Axis;
                var hit = SceneTuningFirst(source.Scene, new(asset.Position), delta * (1 / axis), 1e-9, asset.FarPlane);
                // Only endpoint roundoff is forgiven. The exact geometry oracle does not apply the author's leakage bias or discard the floor.
                bool oracle = axis >= asset.NearPlane && axis < asset.FarPlane && axis <= hit.Axis + 2e-5 * Math.Max(1, axis);
                bool actual = VisibilityReferenceFactor(asset, point.Point, bias) == 1;
                if (point.Group == "stable") { classification.StablePoints++; if (actual && !oracle) classification.StableFalseLit++; if (!actual && oracle) classification.StableFalseBlocked++; }
                else { classification.SilhouettePoints++; if (actual && !oracle) classification.SilhouetteFalseLit++; if (!actual && oracle) classification.SilhouetteFalseBlocked++; }
                classification.Points.Add(new(point.Name, point.Group, new(point.Point.X, point.Point.Y, point.Point.Z), oracle, actual,
                    double.IsFinite(hit.Axis) ? axis - hit.Axis : null, SceneTuningFiniteMargin(SceneTuningCapturedMargin(asset, point.Point, bias))));
            }
            metrics.Classifications.Add(classification);
        }
        Check("scene-tuning-quality-measured-" + metrics.Name, metrics.Classifications.Count == 3 && metrics.Classifications.All(c => c.StablePoints == 8 && c.SilhouettePoints == 8),
            "Bias 0/.02/.2 false-lit/false-blocked metrics include exact receiver endpoint geometry. Higher resolution, larger bias and near-wall placement are measured without asserting monotonic quality.");
    }

    private static double? SceneTuningFiniteMargin(double value) => double.IsFinite(value) ? value : null;
    private static double SceneTuningCapturedMargin(StaticProbeVisibilityAsset asset, Vector3 point, float bias)
    {
        var delta = new VisibilityD3(point) - new VisibilityD3(asset.Position); var projection = VisibilityProject(delta); int size = asset.CaptureSize;
        int x = Math.Clamp((int)Math.Floor((projection.U + 1) * .5 * size), 0, size - 1), y = Math.Clamp((int)Math.Floor((projection.V + 1) * .5 * size), 0, size - 1);
        var values = asset.DistanceCube.CopyFace(projection.Face); int offset = (y * size + x) * 4;
        if (values[offset + 1] == 0) return double.NegativeInfinity;
        var ray = VisibilityFaceRay(projection.Face, 2 * (x + .5) / size - 1, 2 * (y + .5) / size - 1);
        return delta.Axis - values[offset] / Math.Sqrt(ray.Dot(ray)) - bias;
    }

    private static SceneTuningHit SceneTuningFirst(ForwardScene scene, VisibilityD3 origin, VisibilityD3 ray, double near, double far)
    {
        var first = new SceneTuningHit(double.PositiveInfinity, 0, 0);
        foreach (var instance in scene.Instances)
        {
            var mesh = scene.Meshes[instance.MeshIndex]; var m = instance.World;
            VisibilityD3 Transform(Vector3 p) => new(p.X * (double)m.M11 + p.Y * (double)m.M21 + p.Z * (double)m.M31 + m.M41,
                p.X * (double)m.M12 + p.Y * (double)m.M22 + p.Z * (double)m.M32 + m.M42,
                p.X * (double)m.M13 + p.Y * (double)m.M23 + p.Z * (double)m.M33 + m.M43);
            for (int i = 0; i < mesh.Indices.Length; i += 3)
            {
                var a = Transform(mesh.Vertices[mesh.Indices[i]].Position); var b = Transform(mesh.Vertices[mesh.Indices[i + 1]].Position); var c = Transform(mesh.Vertices[mesh.Indices[i + 2]].Position);
                var e1 = b - a; var e2 = c - a; var p = ray.Cross(e2); double determinant = e1.Dot(p); if (Math.Abs(determinant) < 1e-12) continue;
                double inverse = 1 / determinant; var t = origin - a; double u = t.Dot(p) * inverse; if (u < -1e-10 || u > 1 + 1e-10) continue;
                var q = t.Cross(e1); double v = ray.Dot(q) * inverse; if (v < -1e-10 || u + v > 1 + 1e-10) continue;
                double axis = e2.Dot(q) * inverse;
                if (axis >= near && axis < far && axis < first.Axis) first = new(axis, instance.ObjectId, Math.Min(u, Math.Min(v, 1 - u - v)));
            }
        }
        return first;
    }
    private readonly record struct SceneTuningHit(double Axis, uint ObjectId, double EdgeMargin);
}

internal sealed class SceneTuningSummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string? Failure { get; set; }
    public string Scope { get; set; } = "One opaque two-sided Workroom/corridor Scene, actual floor/wall receiver coordinates, fixed orthographic Camera and identity vertex. Four shared pairs/24 faces; separate diffuse and optional Cascade compatibility checks are additional. Fixed old package/Scene receipts permit full SPB/SPV bytes comparison. No Console matrix or universal GI quality claim. True point-ray quality is separate from snapped-texel GPU contract. Near-wall clipping holes remain. Wall times are observations, not deadlines; logical units are not total GPU transfer or VRAM.";
    public string? BaselineDirectory { get; set; }
    public string? BaselineSourceHostSha256 { get; set; }
    public StaticProbePairBakeEstimate? CpuEstimate { get; set; }
    public List<StaticProbePlacementInspection> CpuPlacements { get; set; } = [];
    public List<SceneTuningCase> Cases { get; set; } = [];
    public List<SceneTuningRenderMetric> Renders { get; set; } = [];
    public List<SceneTuningCompatibilityMetric> Compatibility { get; set; } = [];
    public double SphereVisibilityMaximumChannelDifference { get; set; }
    public int SphereVisibilityChangedPixels { get; set; }
}
internal sealed class SceneTuningCase
{
    public string Name { get; set; } = "";
    public StaticProbePlacementInspection? Placement { get; set; }
    public StaticProbePairBakeEstimate? Estimate { get; set; }
    public StaticProbePairBakeTimings? Timings { get; set; }
    public string ProbeSha256 { get; set; } = "";
    public string VisibilitySha256 { get; set; } = "";
    public SceneTuningDepthMetric? Depth { get; set; }
    public List<SceneTuningClassification> Classifications { get; set; } = [];
}
internal sealed class SceneTuningDepthMetric
{
    public int Rays { get; set; }
    public int HitFlagMismatches { get; set; }
    public int ComparedDistances { get; set; }
    public double MaximumDistanceError { get; set; }
    public double MeanDistanceError { get; set; }
    public int StableRays { get; set; }
    public int StableHitFlagMismatches { get; set; }
    public double MaximumStableDistanceError { get; set; }
}
internal sealed class SceneTuningClassification
{
    public float AxisBias { get; set; }
    public int StablePoints { get; set; }
    public int StableFalseLit { get; set; }
    public int StableFalseBlocked { get; set; }
    public int SilhouettePoints { get; set; }
    public int SilhouetteFalseLit { get; set; }
    public int SilhouetteFalseBlocked { get; set; }
    public List<SceneTuningPointMetric> Points { get; set; } = [];
}
internal sealed record SceneTuningPointMetric(string Name, string Group, StaticProbeAssetVector3 WorldPosition,
    bool ExactGeometryVisible, bool SnappedCaptureVisible, double? ExactOcclusionAxisDistance, double? CapturedAxisMargin);
internal sealed class SceneTuningRenderMetric
{
    public string Name { get; set; } = "";
    public int Donors { get; set; }
    public int CubeBindings { get; set; }
    public bool Controlled { get; set; }
    public int CheckedPixels { get; set; }
    public int UnstableComparisonPixels { get; set; }
    public double MaximumWorldPositionError { get; set; }
    public double MaximumRadianceError { get; set; }
    public double MeanRadianceError { get; set; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(SceneTuningSummary))]
internal sealed partial class SceneTuningJson : JsonSerializerContext;
