using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int ProbeQualitySize = 32;
    private static readonly Vector3 ProbeQualityBase = new(.65f);
    private static readonly Vector3 ProbeQualityOutside = new(.01f);
    private static int StaticProbeQualityRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            StaticProbeBudgetCpuChecks(); StaticProbeQualityCpu(options["--engine-root"]);
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                StaticProbeQualityGpu(new(cooker), options["--shaders"], output, report); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static void StaticProbeQualityCpu(string engineRoot)
    {
        // Existing archived old diffuse IR/source baselines and the established low-level GGX contract.
        StaticSpecularCpu(engineRoot);
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var s = b.MaterialSurface();
        var p = b.Graph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var context = new StaticProbeCoverageContext(b.Graph, p, s, "room", 0, Vector3.Zero, 4);
        var box = StaticProbeCoverage.Box(context, new(-2), new(2), .1f);
        var room = StaticProbeCoverage.HalfSpace(context, Vector3.UnitX, 0, .6f);
        var definition = b.BuildSurface("coverageExample", s with { LightingRadiance = b.Graph.Scale(b.Graph.Constant(Vector3.One, ShaderSemantic.LinearColor), b.Graph.Multiply(box, room)) });
        var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(definition.Program));
        Check("probe-quality-public-coverage-fragment", generated.Success && definition.Program.NativeFunctions.Any(f => f.Name == "staticProbeBoxCoverage")
            && definition.Program.NativeFunctions.Any(f => f.Name == "staticProbePlaneCoverage"), "Public C# box/room masks produce typed Fragment IR without new Resource or ABI.");
        var d = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        var dc = new StaticProbeCoverageContext(d.Graph, d.Pixel.WorldPosition, d.Surface, "room", 0, Vector3.Zero, 4);
        var dd = d.BuildRadiance("coverageComputeExample", d.Graph.Scale(d.Graph.Constant(Vector3.One, ShaderSemantic.LinearColor), StaticProbeCoverage.Box(dc, new(-2), new(2))), false);
        Check("probe-quality-public-coverage-compute", ShaderCompiler.Generate(dd.Program, bindingAbi: GBufferLightingShaderAuthoring.AbiFor(dd.Program)).Success,
            "The same public mask permits captured same-pixel G-buffer Compute.");
        Reject("probe-quality-coverage-invalid-box", () => StaticProbeCoverage.Box(context, Vector3.Zero, Vector3.Zero));
        Reject("probe-quality-coverage-negative-feather", () => StaticProbeCoverage.Box(context, new(-2), new(2), -.1f));
        Reject("probe-quality-coverage-nonfinite-plane", () => StaticProbeCoverage.HalfSpace(context, new(float.NaN, 0, 0), 0));
        Reject("probe-quality-coverage-zero-plane", () => StaticProbeCoverage.HalfSpace(context, Vector3.Zero, 0));
        var other = new RenderShaderBuilder(RenderShaderKind.Material); var otherSurface = other.MaterialSurface();
        var otherPosition = other.Graph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var owner = new RenderShaderBuilder(RenderShaderKind.Material);
        try { _ = StaticProbeCoverage.Box(new(owner.Graph, otherPosition, otherSurface, "room", 0, Vector3.Zero, 1), new(-1), new(1)); throw new Exception("COVERAGE_OWNER_REJECTION_MISSING"); }
        catch (ShaderBuildException error) { Check("probe-quality-coverage-graph-owner", error.Diagnostic.Code == "SHADER_GRAPH_OWNER", error.Diagnostic.Code); }
    }

    private static RenderShaderDefinition ProbeQualityWall(string role, bool gbuffer = false)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var s = b.MaterialSurface();
        var p = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var gradient = g.Add(g.Constant(1f), g.Dot(p, g.Constant(new Vector3(0, .12f, .1f), ShaderSemantic.WorldPosition)));
        var color = role == "warm" ? new Vector3(4, .15f, .05f) : role == "cold" ? new Vector3(.05f, .2f, 4) : Vector3.Zero;
        s = s with { Emission = g.Scale(g.Constant(color, ShaderSemantic.LinearColor), gradient) };
        if (!gbuffer) s = s with { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface("qualityWall" + role, s);
    }
    private static ForwardMesh ProbeQualityShell(string id, int omittedFace)
    {
        var mesh = ForwardGeometry.Cube(id); var vertices = mesh.Vertices.Select(v => new ForwardVertex(v.Position, -v.Normal, v.Uv)).ToArray();
        var indices = mesh.Indices.Where((_, i) => i / 6 != omittedFace).ToArray();
        return mesh with { Vertices = vertices, Indices = indices, AssetSha256 = Hash(MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray()
            .Concat(MemoryMarshal.AsBytes(indices.AsSpan()).ToArray()).ToArray()), SourceSymbol = "ProbeQuality.TwoRoomShell" };
    }
    private static RenderSceneFrame ProbeQualityScene(string hash, RenderShaderDefinition? receiver, bool includeReceiver,
        float metallic = 0, float roughness = .6f, float cameraShift = 0, bool owned = false)
    {
        var input = Input(hash); var builder = new RenderSceneBuilder();
        builder.AddMesh(ProbeQualityShell("leftShell", 0)).AddMesh(ProbeQualityShell("rightShell", 1)).AddMesh(ForwardGeometry.Quad("partition", 0));
        foreach (string role in new[] { "warm", "cold", "partition" }) builder.AddMaterial(input.Scene.Materials[0] with
        { Id = role, BaseColorLinear = Vector4.One, Metallic = 0, Roughness = .6f, ProgramBinding = owned ? null : ProbeQualityWall(role).MaterialBinding(role) });
        builder.AddInstance("leftShell", "leftShell", "warm", Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(-2, 0, 0), 1, false);
        builder.AddInstance("rightShell", "rightShell", "cold", Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(2, 0, 0), 2, false);
        uint id = 3;
        foreach (float y in new[] { -1.15f, 1.15f }) builder.AddInstance("partitionY" + id, "partition", "partition",
            Matrix4x4.CreateScale(4, 1.7f, 1) * Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, y, 0), id++, false);
        foreach (float z in new[] { -1.3f, 1.3f }) builder.AddInstance("partitionZ" + id, "partition", "partition",
            Matrix4x4.CreateScale(1.4f, .6f, 1) * Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 0, z), id++, false);
        if (includeReceiver)
        {
            builder.AddMesh(ForwardGeometry.Quad("receiverQuad"));
            builder.AddMaterial(input.Scene.Materials[0] with { Id = "receiver", BaseColorLinear = new(ProbeQualityBase, 1), Metallic = metallic,
                Roughness = roughness, ProgramBinding = owned ? null : receiver?.MaterialBinding("receiver") });
            builder.AddInstance("receiver", "receiverQuad", "receiver", Matrix4x4.CreateScale(1.8f, 1.8f, 1), 20, false);
        }
        var camera = ForwardCamera.Patch with { Eye = new(cameraShift, 0, 4), ViewProjection = Matrix4x4.CreateTranslation(-cameraShift, 0, 0) };
        return builder.AddCamera("view", camera).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }
    private static ShaderExpr<ShaderFloat> ProbeQualityRoomCoverage(StaticProbeCoverageContext c)
    {
        var normal = c.ProbePosition.X < 0 ? -Vector3.UnitX : Vector3.UnitX;
        var room = StaticProbeCoverage.HalfSpace(c, normal, 0); var transition = StaticProbeCoverage.HalfSpace(c, normal, 0, .7f);
        var portal = StaticProbeCoverage.Box(c, new(-4, -.3f, -.6f), new(4, .3f, .6f), .05f);
        return c.Graph.Lerp(room, transition, portal);
    }
    private static RenderShaderDefinition ProbeQualityMaterial(StaticSpecularProbe[] donors, StaticProbeCoverageBuilder? coverage)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var s = b.MaterialSurface();
        var radiance = b.Graph.Add(MaterialSpecularProbe.Radiance(b, s, donors, outsideRadiance: ProbeQualityOutside, coverage: coverage),
            MaterialDiffuseProbe.Radiance(b, s, donors.Select(p => p.DiffuseProbe), outsideIrradiance: ProbeQualityOutside, coverage: coverage));
        return b.BuildSurface("qualityReceiver", s with { LightingRadiance = radiance });
    }
    private static RenderGBufferLightingDefinition ProbeQualityLighting(StaticSpecularProbe[] donors, StaticProbeCoverageBuilder? coverage)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        return b.BuildRadiance("qualityLighting", b.Graph.Add(MaterialSpecularProbe.Radiance(b, b.Surface, donors, outsideRadiance: ProbeQualityOutside, coverage: coverage),
            MaterialDiffuseProbe.Radiance(b, b.Surface, donors.Select(p => p.DiffuseProbe), outsideIrradiance: ProbeQualityOutside, coverage: coverage)));
    }
    private static RenderColor ProbeQualityCompose(RenderAuthoringComposer c, bool deferred, RenderShaderDefinition? material,
        RenderGBufferLightingDefinition? lighting)
    {
        foreach (string role in new[] { "warm", "cold", "partition" }) c.Material(role, ProbeQualityWall(role, gbuffer: deferred));
        RenderColor color;
        if (deferred) color = c.Deferred("scene", "world", "view", lighting!).Color;
        else { c.Material("receiver", material!); color = c.Forward("scene", "world", "view").Color; }
        var history = c.Resources.History("qualityHistory", initial: new(0, 0, 0, 1)); var b = new RenderShaderBuilder(); var g = b.Graph;
        var uv = g.Input<ShaderFloat2>("uv"); var current = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var resolved = g.Lerp(current, g.Sample(b.History("previous", history), uv, g.Constant(0f)), g.Constant(.25f));
        var output = c.Color("qualityResolve", color, b.Build("qualityHistoryResolve", resolved)); c.Resources.StoreHistory(history, output); return output;
    }

    private static void StaticProbeQualityGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var captureSettings = new RenderPipelineSettings(16, 16, 16, 16);
        var captureScene = ProbeQualityScene(report.BuildHash, null, false); byte[] sourceBytes;
        using (var session = job.CreateSession(paths, captureSettings, effects))
        {
            try
            {
                report.Device = session.DeviceInfo;
                var applied = job.TryApply(session, session.Revision, captureScene, "world", captureSettings, effects, c =>
                { foreach (string role in new[] { "warm", "cold", "partition" }) c.Material(role, ProbeQualityWall(role)); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                Check("probe-quality-source-two-rooms", applied.Applied && captureScene.InstanceCount == 6, applied.Diagnostics.FirstOrDefault()?.Code ?? "Two five-face rooms plus four partition panels form an explicit portal.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired); sourceBytes = job.SaveCurrent(session);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        File.WriteAllBytes(Path.Combine(output, "capture-source.dpv"), sourceBytes); var sourcePackage = DevelopmentPipelinePackage.Load(sourceBytes); var source = captureScene.ToForwardFrameInput();
        var budget = new StaticProbeBakeBudget(24576, 5000, 16000); var assets = new StaticProbeAsset[2]; var bakeTimes = new List<(string Id, double Milliseconds)>();
        for (int i = 0; i < 2; i++)
        {
            var options = new StaticSpecularProbeCaptureOptions(i == 0 ? "warmRoom" : "coldRoom", new(i == 0 ? -2 : 2, 0, 0), 6, 16, StaticDiffuseProbeSource.DirectAndEmissionOnly)
            { DiffuseSize = 3, SpecularSize = 8, Samples = 16, ParallaxBox = new(new(i == 0 ? -4 : 0, -2, -2), new(i == 0 ? 0 : 4, 2, 2)) };
            var watch = Stopwatch.StartNew(); var result = StaticProbeBakePlanning.Bake(sourcePackage, source, options, budget); watch.Stop(); assets[i] = result.Asset; report.Teardowns.Add(result.Teardown);
            bakeTimes.Add((options.Id, watch.Elapsed.TotalMilliseconds)); var estimate = StaticProbeBakePlanning.Estimate(options);
            Check("probe-quality-real-bake-budget-" + i, result.CapturedFaces == 6 && result.ExplicitLinearTensorReadbackBytes == estimate.CaptureRadianceTensorBytes
                && result.Asset.Save().Length == estimate.SavedAssetBytes, "Actual six-face Capture and complete SPB bytes meet the author-selected preflight budget.");
            File.WriteAllBytes(Path.Combine(output, options.Id + ".spb"), assets[i].Save()); File.WriteAllBytes(Path.Combine(output, options.Id + "-capture.cub"), CubePayload.Encode(result.CapturedRadiance));
        }
        var donors = assets.Select(a => a.SpecularProbe!).ToArray();
        Check("probe-quality-independent-donors", donors[0].SpecularCube.ContentSha256 != donors[1].SpecularCube.ContentSha256,
            "Two real room positions contain different source radiance; inputs are not synthetic donor colors.");
        Check("probe-quality-source-current", assets.All(a => StaticProbeBakePlanning.AssessUpdate(a, sourcePackage, source) == StaticProbeUpdateState.Current), "Explicit current source matches both stored creation recipes.");
        var oldAssetBytes = assets[0].Save(); var changed = source with { Scene = source.Scene with { Instances = source.Scene.Instances.Select((instance, i) =>
            i == 0 ? instance with { World = instance.World * Matrix4x4.CreateTranslation(-.1f, 0, 0) } : instance).ToArray() } };
        Check("probe-quality-changed-source-needs-rebake", StaticProbeBakePlanning.AssessUpdate(assets[0], sourcePackage, changed) == StaticProbeUpdateState.RebakeRequired,
            "Geometry movement produces an explicit stale state without starting an automatic Bake.");
        StaticProbeReject("quality-over-budget-old-asset", () => assets[0].Rebake(sourcePackage, changed, budget with { MaximumConvolutionIterations = 0 }), "PROBE_BAKE_BUDGET_CONVOLUTION");
        Check("probe-quality-budget-rejection-old-asset-held", assets[0].Save().AsSpan().SequenceEqual(oldAssetBytes), "Rejected preflight keeps the original immutable asset bytes.");
        var rebakeWatch = Stopwatch.StartNew(); var rebaked = assets[0].Rebake(sourcePackage, changed, budget); rebakeWatch.Stop(); report.Teardowns.Add(rebaked.Teardown);
        Check("probe-quality-explicit-rebake", rebaked.Asset.ContentSha256 != assets[0].ContentSha256 && assets[0].Save().AsSpan().SequenceEqual(oldAssetBytes)
            && StaticProbeBakePlanning.AssessUpdate(rebaked.Asset, sourcePackage, changed) == StaticProbeUpdateState.Current,
            "Successful explicit update creates a current new owner and preserves the old SPB; no implicit publication.");
        var noBoxWatch = Stopwatch.StartNew(); var noBox = StaticProbeBakePlanning.Bake(sourcePackage, source, assets[0].SpecularOptions! with { ParallaxBox = null }, budget); noBoxWatch.Stop();
        report.Teardowns.Add(noBox.Teardown); var noBoxDonors = new[] { noBox.Asset.SpecularProbe!, donors[1] };
        Check("probe-quality-box-only-cube-values-held", noBox.Asset.SpecularProbe!.SpecularCube.ContentSha256 == donors[0].SpecularCube.ContentSha256
            && noBox.Asset.DiffuseProbe.DiffuseCube.ContentSha256 == donors[0].DiffuseProbe.DiffuseCube.ContentSha256,
            "Explicit same-source box-off Bake changes the authoring projection receipt while retaining all integral values.");
        var settings = new RenderPipelineSettings(ProbeQualitySize, ProbeQualitySize, ProbeQualitySize, ProbeQualitySize);
        var metrics = new List<(string Mode, float Metallic, float Roughness, float BaselineLeak, float CoverageLeak, float MaxError, double ApplyMilliseconds)>();
        foreach (bool deferred in new[] { false, true })
        {
            string mode = deferred ? "deferred" : "forward"; using var session = job.CreateSession(paths, settings, effects);
            try
            {
                foreach ((float metallic, float roughness) in new[] { (0f, .6f), (1f, .08f) })
                {
                    var resultData = new List<float[]>(); float maximum = 0; double applyMilliseconds = 0;
                    foreach (bool controlled in new[] { false, true })
                    {
                        var watch = Stopwatch.StartNew(); var applied = ProbeQualityApply(job, session, settings, effects, report.BuildHash, donors, deferred, controlled ? ProbeQualityRoomCoverage : null, metallic, roughness);
                        watch.Stop(); applyMilliseconds += watch.Elapsed.TotalMilliseconds; Check("probe-quality-apply-" + mode + "-" + metallic + "-" + controlled, applied.Applied,
                            applied.Diagnostics.FirstOrDefault()?.Code ?? "Public C# room contribution recipe accepted.");
                        if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                        var scene = ProbeQualityScene(report.BuildHash, deferred ? null : ProbeQualityMaterial(donors, controlled ? ProbeQualityRoomCoverage : null), true, metallic, roughness);
                        var frame = session.Capture(scene.ToForwardFrameInput()); var tensor = session.ReadPipelineTensor("extracted"); resultData.Add(tensor);
                        maximum = MathF.Max(maximum, ProbeQualityOracle(tensor, donors, controlled, metallic, roughness, 0));
                        string stem = mode + "-" + (metallic == 0 ? "diffuse" : "metal") + "-" + (controlled ? "room" : "sphere");
                        File.WriteAllBytes(Path.Combine(output, stem + "-extracted.raw"), MemoryMarshal.AsBytes(tensor.AsSpan()).ToArray());
                        File.WriteAllBytes(Path.Combine(output, stem + ".rgba"), frame.ColorRgba); PngCapture.Write(Path.Combine(output, stem + ".png"), frame.ColorRgba, ProbeQualitySize, ProbeQualitySize);
                    }
                    var baselineLeak = ProbeQualityWrongRoomRatio(resultData[0]); var coverageLeak = ProbeQualityWrongRoomRatio(resultData[1]);
                    Check("probe-quality-wall-leak-controlled-" + mode + "-" + metallic, coverageLeak < baselineLeak * .8f,
                        "At two preselected solid-wall receiver ROIs, wrong-room RGB ratio decreases; sphere=" + baselineLeak.ToString("R", CultureInfo.InvariantCulture) + "; room=" + coverageLeak.ToString("R", CultureInfo.InvariantCulture) + "; maxError=" + maximum.ToString("R", CultureInfo.InvariantCulture));
                    Check("probe-quality-independent-roi-" + mode + "-" + metallic, maximum < .006f,
                        "Independent sphere/room/portal weights, Cube samples, box slab direction, BRDF and diffuse reflectance at 12 receiver texels; max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
                    float portalDelta = Vector3.Distance(ProbeQualityPixel(resultData[1], 15, 15), ProbeQualityPixel(resultData[1], 16, 15));
                    float roomDelta = Vector3.Distance(ProbeQualityPixel(resultData[1], 5, 5), ProbeQualityPixel(resultData[1], 26, 5));
                    Check("probe-quality-portal-transition-" + mode + "-" + metallic, portalDelta < roomDelta * .5f,
                        "The two nearest portal samples change less than the separate-room endpoints; measured linear HDR neighbor delta=" + portalDelta.ToString("R", CultureInfo.InvariantCulture));
                    metrics.Add((mode, metallic, roughness, baselineLeak, coverageLeak, maximum, applyMilliseconds));
                }
                // Same declared recipe: changed orthographic View and box correction on/off, without new backend behavior.
                var boxApply = ProbeQualityApply(job, session, settings, effects, report.BuildHash, donors, deferred, ProbeQualityRoomCoverage, 1, .08f);
                Check("probe-quality-box-on-" + mode, boxApply.Applied, boxApply.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
                if (boxApply.Application?.PreviousTeardown is { } boxRetired) report.Teardowns.Add(boxRetired);
                var shifted = ProbeQualityScene(report.BuildHash, deferred ? null : ProbeQualityMaterial(donors, ProbeQualityRoomCoverage), true, 1, .08f, .125f); _ = session.Capture(shifted.ToForwardFrameInput());
                var boxValues = session.ReadPipelineTensor("extracted");
                Check("probe-quality-moving-view-roi-" + mode, ProbeQualityOracle(boxValues, donors, true, 1, .08f, .125f) < .006f,
                    "Camera translation changes the receiver samples and independently reconstructed parallax coordinates.");
                var noBoxApply = ProbeQualityApply(job, session, settings, effects, report.BuildHash, noBoxDonors, deferred, ProbeQualityRoomCoverage, 1, .08f);
                Check("probe-quality-box-off-" + mode, noBoxApply.Applied, noBoxApply.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
                if (noBoxApply.Application?.PreviousTeardown is { } noBoxRetired) report.Teardowns.Add(noBoxRetired);
                shifted = ProbeQualityScene(report.BuildHash, deferred ? null : ProbeQualityMaterial(noBoxDonors, ProbeQualityRoomCoverage), true, 1, .08f, .125f);
                _ = session.Capture(shifted.ToForwardFrameInput()); var noBoxValues = session.ReadPipelineTensor("extracted");
                Check("probe-quality-box-off-independent-roi-" + mode, ProbeQualityOracle(noBoxValues, noBoxDonors, true, 1, .08f, .125f) < .006f
                    && boxValues.Zip(noBoxValues).Any(v => MathF.Abs(v.First - v.Second) > .001f),
                    "Same integral values with author-selected box projection produce a measured view-dependent difference and the expected reference.");
                var saved = job.SaveCurrent(session); var acceptedFrame = session.Capture(shifted.ToForwardFrameInput()); var before = session.InspectColorHistory();
                var historyBytes = session.ReadColorHistory("qualityHistory"); long revision = session.Revision;
                var rejected = ProbeQualityApply(job, session, settings, effects, report.BuildHash, noBoxDonors, deferred,
                    c => c.Graph.Add(c.Graph.Constant(2f), c.Graph.Dot(c.WorldPosition, c.Graph.Constant(Vector3.UnitZ, ShaderSemantic.WorldPosition))), 1, .08f);
                bool gpuNonfinite = rejected.Application is { CandidateTeardown: not null } && rejected.Diagnostics.Any(d =>
                    d.Code == (deferred ? "DEFERRED_LIGHTING_NONFINITE_RESULT" : "MATERIAL_NONFINITE_RESULT") || d.Code.StartsWith("PIPELINE_NONFINITE_RESULT: resource=", StringComparison.Ordinal));
                Check("probe-quality-factor-invalid-old-warm-" + mode, !rejected.Applied && gpuNonfinite && session.Revision == revision && before.SequenceEqual(session.InspectColorHistory())
                    && session.ReadColorHistory("qualityHistory").AsSpan().SequenceEqual(historyBytes) && saved.AsSpan().SequenceEqual(job.SaveCurrent(session))
                    && session.ReadPipelineTensor("extracted").AsSpan().SequenceEqual(noBoxValues),
                    "Coverage outside [0,1] is a nonfinite GPU candidate failure with teardown, preserving the accepted saved declaration and warm History; " + string.Join(",", rejected.Diagnostics.Select(d => d.Code)));
                if (rejected.Application?.CandidateTeardown is { } failed) report.Teardowns.Add(failed);
                _ = session.Draw(shifted.ToForwardFrameInput()); Check("probe-quality-normal-image-transfer-zero-" + mode, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "Normal display Draw performs no image or tensor readback; ROI diagnostics above are explicit.");
                var package = DevelopmentPipelinePackage.Load(saved); File.WriteAllBytes(Path.Combine(output, mode + "-room.dpv"), saved);
                var ownedShifted = ProbeQualityScene(report.BuildHash, null, true, 1, .08f, .125f, owned: true);
                using var restored = package.CreateRenderer();
                try
                {
                    var original = package.CreateRenderer();
                    try
                    {
                        var cold = original.CaptureComposition(ownedShifted, "world"); var replay = restored.CaptureComposition(ownedShifted, "world");
                        Check("probe-quality-owned-cold-" + mode, cold.ColorRgba.AsSpan().SequenceEqual(replay.ColorRgba), "Two cold owned restores agree without Probe object, creation Source or compiler.");
                    }
                    finally { original.Dispose(); report.Teardowns.Add(original.Resources()); }
                    Check("probe-quality-owned-mask-" + mode, deferred ? package.Deferred!.Lighting.Program.NativeFunctions.Any(f => f.Name == "staticProbeCoverageFactor")
                        : package.MaterialPrograms!.Programs["receiver"].Fragment.NativeFunctions.Any(f => f.Name == "staticProbeCoverageFactor"),
                        "Owned Shader IR retains the declared coverage guard and public mask functions.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
                _ = acceptedFrame;
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        Check("probe-quality-resource-reclamation", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Every normal, rejected candidate and owned cold Renderer returns its tracked resources.");
        using var stream = File.Create(Path.Combine(output, "quality-summary.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("scope", "static-two-room-author-coverage; explicit-portal; sphere-vs-mask; AABB-approximation; bounded-ROI; no-geometry-visibility-tracing");
        writer.WriteNumber("captureSize", 16); writer.WriteNumber("receiverSize", ProbeQualitySize); writer.WriteNumber("captureFaces", 24);
        writer.WriteNumber("rebakeMilliseconds", rebakeWatch.Elapsed.TotalMilliseconds); writer.WriteNumber("boxOffBakeMilliseconds", noBoxWatch.Elapsed.TotalMilliseconds);
        writer.WriteStartArray("bakes"); foreach (var timing in bakeTimes) { writer.WriteStartObject(); writer.WriteString("id", timing.Id); writer.WriteNumber("totalWallMilliseconds", timing.Milliseconds); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteStartArray("roiResults"); foreach (var m in metrics) { writer.WriteStartObject(); writer.WriteString("mode", m.Mode); writer.WriteNumber("metallic", m.Metallic); writer.WriteNumber("roughness", m.Roughness);
            writer.WriteNumber("sphereWrongRoomRatio", m.BaselineLeak); writer.WriteNumber("coverageWrongRoomRatio", m.CoverageLeak); writer.WriteNumber("maximumLinearRoiError", m.MaxError); writer.WriteNumber("twoCandidateApplyWallMilliseconds", m.ApplyMilliseconds); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteString("timingScope", "single-run total-wall observations; includes initialization/Cook/synchronization; no 1080p, stable60 or stage latency guarantee"); writer.WriteEndObject();
    }

    private static RenderAuthoringApplyResult ProbeQualityApply(RenderAuthoringJob job, PipelineDevelopmentSession session, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, string hash, StaticSpecularProbe[] donors, bool deferred, StaticProbeCoverageBuilder? coverage, float metallic, float roughness)
    {
        var material = deferred ? null : ProbeQualityMaterial(donors, coverage); var lighting = deferred ? ProbeQualityLighting(donors, coverage) : null;
        var scene = ProbeQualityScene(hash, material, true, metallic, roughness);
        return job.TryApply(session, session.Revision, scene, "world", settings, effects, c => ProbeQualityCompose(c, deferred, material, lighting),
            deferred ? RenderTargetProfile.WindowsDeferred : RenderTargetProfile.WindowsLight);
    }
    private static Vector3 ProbeQualityPixel(float[] tensor, int x, int y)
    { int offset = (y * ProbeQualitySize + x) * 4; return new(tensor[offset], tensor[offset + 1], tensor[offset + 2]); }
    private static float ProbeQualityWrongRoomRatio(float[] tensor)
    {
        var left = ProbeQualityPixel(tensor, 5, 5); var right = ProbeQualityPixel(tensor, 26, 5);
        return .5f * (left.Z / MathF.Max(.0001f, left.X + left.Z) + right.X / MathF.Max(.0001f, right.X + right.Z));
    }
    private static float ProbeQualityOracle(float[] actual, StaticSpecularProbe[] donors, bool coverage, float metallic, float roughness, float shift)
    {
        float maximum = 0;
        foreach ((int x, int y) in new[] { (5, 5), (26, 5), (7, 8), (24, 8), (5, 25), (26, 25), (12, 15), (15, 15), (16, 15), (19, 15), (9, 16), (22, 16) })
        {
            var p = new Vector3(2f * (x + .5f) / ProbeQualitySize - 1 + shift, 2f * (y + .5f) / ProbeQualitySize - 1, .25f);
            float total = 0; var diffuse = Vector3.Zero; var specular = Vector3.Zero;
            foreach (var donor in donors)
            {
                float weight = MathF.Max(1 - Vector3.DistanceSquared(p, donor.Position) / (donor.InfluenceRadius * donor.InfluenceRadius), 0); weight *= weight;
                if (coverage)
                {
                    float room = donor.Position.X < 0 ? p.X <= 0 ? 1 : 0 : p.X >= 0 ? 1 : 0;
                    float soft = Math.Clamp((donor.Position.X < 0 ? -p.X : p.X) / .7f + .5f, 0, 1);
                    float edge = MathF.Min(MathF.Min(MathF.Min(p.X + 4, 4 - p.X), MathF.Min(p.Y + .3f, .3f - p.Y)), MathF.Min(p.Z + .6f, .6f - p.Z));
                    float portal = edge >= 0 ? Math.Clamp(edge / .05f, 0, 1) : 0;
                    weight *= room + (soft - room) * portal;
                }
                total += weight; var direction = StaticSpecularBoxRay(p, Vector3.UnitZ, donor.Position, donor.ParallaxBox);
                var spec = StaticSpecularCubeSample(donor.SpecularCube, direction, roughness * (donor.SpecularCube.MipCount - 1));
                var diff = StaticProbeCubeSample(donor.DiffuseProbe.DiffuseCube, Vector3.UnitZ);
                specular += new Vector3(spec.X, spec.Y, spec.Z) * StaticSpecularBrdf(ProbeQualityBase, metallic, roughness, 1) * weight;
                diffuse += new Vector3(diff.X, diff.Y, diff.Z) * weight;
            }
            var expected = (specular + ProbeQualityOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total)
                + (diffuse + ProbeQualityOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total) * ProbeQualityBase * (1 - metallic);
            maximum = MathF.Max(maximum, Vector3.Distance(expected, ProbeQualityPixel(actual, x, y)));
        }
        return maximum;
    }
}
