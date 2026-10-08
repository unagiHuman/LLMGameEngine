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
    private static readonly (int X, int Y)[] VisibilityRois = [(5, 5), (26, 5), (5, 25), (26, 25), (15, 15), (16, 15)];
    private static int StaticProbeVisibilityRun(string[] args)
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
            StaticProbeVisibilityCpu(); AuthoringCatalogCpuChecks();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                StaticProbeVisibilityGpu(new(cooker), options["--shaders"], output, report); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static TextureCubeAsset VisibilitySyntheticCube(int size, float distance = 2, float hit = 1, float spare = 0, bool mips = false)
    {
        var levels = new List<float[][]>();
        for (int mip = 0; mip < (mips ? TextureCubeAsset.FullMipCount(size) : 1); mip++)
        {
            int extent = Math.Max(1, size >> mip); var faces = new float[6][];
            for (int face = 0; face < 6; face++)
            {
                var pixels = new float[extent * extent * 4];
                for (int p = 0; p < extent * extent; p++) { pixels[p * 4] = distance; pixels[p * 4 + 1] = hit; pixels[p * 4 + 2] = spare; pixels[p * 4 + 3] = 1; }
                faces[face] = pixels;
            }
            levels.Add(faces);
        }
        return TextureCubeAsset.FromMips(size, levels);
    }

    private static void StaticProbeVisibilityCpu()
    {
        var options = new StaticSpecularProbeCaptureOptions("room", Vector3.Zero, 6, 16, StaticDiffuseProbeSource.DirectAndEmissionOnly)
        { DiffuseSize = 3, SpecularSize = 8, Samples = 16, FarPlane = 16 };
        // These independently encoded SPB/SPV receipts verify ownership/contracts, not genuine GPU capture provenance.
        var probe = ProbeBudgetSyntheticAsset(options, true); var cube = VisibilitySyntheticCube(16);
        var original = StaticProbeVisibilityAsset.Create(probe, cube); var bytes = original.Save(); var loaded = StaticProbeVisibilityAsset.Load(bytes);
        Check("probe-visibility-standalone-bounded", StaticProbeVisibilityAsset.MaximumBytes == 524288 && bytes.AsSpan(0, 4).SequenceEqual("SPV1"u8)
            && bytes.Length == 372 + options.Id.Length + 96 * options.CaptureSize * options.CaptureSize, "SPV1 has its own unchanged 512KiB ceiling and fixed full six-face distance payload.");
        Check("probe-visibility-strict-roundtrip", loaded.Save().AsSpan().SequenceEqual(bytes) && loaded.ContentSha256 == Hash(bytes)
            && loaded.DistanceCube.ContentSha256 == cube.ContentSha256 && loaded.ProbeContentSha256 == original.ProbeContentSha256,
            "GPU-free Load preserves exact bytes, owned Cube bits and donor receipt.");
        loaded.RequireProbe(probe.DiffuseProbe);
        var kept = original.Save(); bytes[^1] ^= 1; var exported = loaded.Save(); exported[^1] ^= 1; var copy = loaded.DistanceCube.CopyFace(0); copy[0] = 999;
        Check("probe-visibility-public-owned", original.Save().AsSpan().SequenceEqual(kept) && loaded.Save().AsSpan().SequenceEqual(kept), "Caller bytes, Save arrays and face copies cannot edit accepted asset data.");
        VisibilityReject("truncated", () => StaticProbeVisibilityAsset.Load("SPV1"u8));
        VisibilityReject("too-large", () => StaticProbeVisibilityAsset.Load(new byte[StaticProbeVisibilityAsset.MaximumBytes + 1]));
        var corrupt = kept.ToArray(); corrupt[^1] ^= 1; VisibilityReject("digest", () => StaticProbeVisibilityAsset.Load(corrupt));
        VisibilityReject("trailing", () => StaticProbeVisibilityAsset.Load(kept.Concat(new byte[] { 0 }).ToArray()));
        VisibilityReject("hit-flag", () => StaticProbeVisibilityAsset.Create(probe, VisibilitySyntheticCube(16, hit: .5f)));
        VisibilityReject("clear-distance", () => StaticProbeVisibilityAsset.Create(probe, VisibilitySyntheticCube(16, hit: 0)));
        VisibilityReject("spare-channel", () => StaticProbeVisibilityAsset.Create(probe, VisibilitySyntheticCube(16, spare: .1f)));
        VisibilityReject("mips", () => StaticProbeVisibilityAsset.Create(probe, VisibilitySyntheticCube(16, mips: true)));
        VisibilityReject("capture-axis", () => StaticProbeVisibilityAsset.Create(probe, VisibilitySyntheticCube(8)));
        VisibilityReject("near-plane", () => StaticProbeBakePlanning.Estimate(options with { NearPlane = 0 }));
        VisibilityReject("far-plane", () => StaticProbeBakePlanning.Estimate(options with { FarPlane = options.NearPlane }));
        var clear = StaticProbeVisibilityAsset.Create(probe, VisibilitySyntheticCube(16, 0, 0));
        Check("probe-visibility-empty-finite", clear.DistanceCube.CopyFace(0).Where((_, i) => i % 4 == 0).All(v => v == 0), "Empty pixels use an explicit finite zero/clear flag, never an infinite sentinel.");
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var s = b.MaterialSurface(); var p = b.Graph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var binding = StaticProbeVisibility.Bind(b, loaded, probe.DiffuseProbe); var context = new StaticProbeCoverageContext(b.Graph, p, s, options.Id, 0, options.Position, options.InfluenceRadius);
        var first = binding.Factor(context); var second = binding.Factor(context);
        Check("probe-visibility-factor-reuse", first.NodeId == second.NodeId, "Diffuse/specular callbacks share the same declared distance sample and coverage expression.");
        VisibilityReject("bias-negative", () => binding.Factor(context, -.1f)); VisibilityReject("bias-nan", () => binding.Factor(context, float.NaN));
        VisibilityReject("context-id", () => binding.Factor(context with { ProbeId = "other" }));
        VisibilityReject("context-position", () => binding.Factor(context with { ProbePosition = new(.01f, 0, 0) }));
        VisibilityReject("context-radius", () => binding.Factor(context with { InfluenceRadius = 7 }));
        var alien = new RenderShaderBuilder(RenderShaderKind.Material); var alienPosition = alien.Graph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        VisibilityReject("graph-owner", () => binding.Factor(context with { Graph = alien.Graph, WorldPosition = alienPosition }));
        VisibilityReject("expression-owner", () => binding.Factor(context with { WorldPosition = alienPosition }));
        var radiance = b.Graph.Add(MaterialDiffuseProbe.Radiance(b, s, [probe.DiffuseProbe], coverage: c => binding.Factor(c)),
            MaterialSpecularProbe.Radiance(b, s, [probe.SpecularProbe!], coverage: c => binding.Factor(c)));
        var definition = b.BuildSurface("visibilityCpuMaterial", s with { LightingRadiance = radiance });
        Check("probe-visibility-public-forward", definition.Cubes.Count == 3 && ShaderCompiler.Generate(definition.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(definition.Program)).Success,
            "One complete donor plus visibility occupies three existing Cube bindings and generates Fragment Surface IR.");
        var otherProbe = ProbeBudgetSyntheticAsset(options with { Id = "second", Position = new(2, 0, 0) }, false);
        VisibilityReject("donor-receipt", () => loaded.RequireProbe(otherProbe.DiffuseProbe));
        var otherVisibility = StaticProbeVisibilityAsset.Create(otherProbe, cube);
        var d = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        var bindings = new[] { StaticProbeVisibility.Bind(d, loaded, probe.DiffuseProbe, "visibility0"), StaticProbeVisibility.Bind(d, otherVisibility, otherProbe.DiffuseProbe, "visibility1") };
        var lighting = d.BuildRadiance("visibilityCpuLighting", MaterialDiffuseProbe.Radiance(d, d.Surface, [probe.DiffuseProbe, otherProbe.DiffuseProbe], coverage: c => bindings[c.ProbeIndex].Factor(c)));
        Check("probe-visibility-public-deferred-four-cubes", lighting.Cubes.Count == 4 && ShaderCompiler.Generate(lighting.Program, bindingAbi: GBufferLightingShaderAuthoring.AbiFor(lighting.Program)).Success,
            "Two diffuse donors plus two visibility resources fit the existing capacity; no hidden sampler or descriptor ABI.");
        VisibilityReject("five-cube-capacity", () =>
        {
            var over = new RenderShaderBuilder(RenderShaderKind.Material); var surface = over.MaterialSurface();
            for (int i = 0; i < 5; i++) _ = over.Cube("extra" + i, cube);
            _ = over.BuildSurface("overCapacity", surface).MaterialBinding("over");
        });
    }

    private static void VisibilityReject(string tag, Action action, string? expected = null)
    {
        try { action(); }
        catch (RenderContractException error) { Check("probe-visibility-reject-" + tag, expected is null || error.Code == expected, error.Code); return; }
        catch (ShaderBuildException error) { Check("probe-visibility-reject-" + tag, expected is null || error.Diagnostic.Code == expected, error.Diagnostic.Code); return; }
        throw new RenderContractException("VERIFY_PROBE_VISIBILITY_REJECTION_" + tag);
    }

    private static RenderShaderDefinition VisibilityMaterial(StaticSpecularProbe[] donors, StaticProbeVisibilityAsset[] visibility, bool controlled,
        bool full = false, bool invalid = false)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var s = b.MaterialSurface(); StaticProbeCoverageBuilder? coverage = null;
        if (controlled)
        {
            var bindings = donors.Select((p, i) => StaticProbeVisibility.Bind(b, visibility[i], p.DiffuseProbe, "visibility" + i)).ToArray();
            coverage = c => bindings[c.ProbeIndex].Factor(invalid ? VisibilityInvalidContext(c) : c);
        }
        var diffuse = MaterialDiffuseProbe.Radiance(b, s, donors.Select(p => p.DiffuseProbe), outsideIrradiance: ProbeQualityOutside, coverage: coverage);
        var radiance = full ? b.Graph.Add(diffuse, MaterialSpecularProbe.Radiance(b, s, donors, outsideRadiance: ProbeQualityOutside, coverage: coverage)) : diffuse;
        return b.BuildSurface("visibilityReceiver", s with { LightingRadiance = radiance });
    }
    private static RenderGBufferLightingDefinition VisibilityLighting(StaticSpecularProbe[] donors, StaticProbeVisibilityAsset[] visibility, bool controlled,
        bool full = false, bool invalid = false)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); StaticProbeCoverageBuilder? coverage = null;
        if (controlled)
        {
            var bindings = donors.Select((p, i) => StaticProbeVisibility.Bind(b, visibility[i], p.DiffuseProbe, "visibility" + i)).ToArray();
            coverage = c => bindings[c.ProbeIndex].Factor(invalid ? VisibilityInvalidContext(c) : c);
        }
        var diffuse = MaterialDiffuseProbe.Radiance(b, b.Surface, donors.Select(p => p.DiffuseProbe), outsideIrradiance: ProbeQualityOutside, coverage: coverage);
        var radiance = full ? b.Graph.Add(diffuse, MaterialSpecularProbe.Radiance(b, b.Surface, donors, outsideRadiance: ProbeQualityOutside, coverage: coverage)) : diffuse;
        return b.BuildRadiance("visibilityLighting", radiance);
    }
    private static StaticProbeCoverageContext VisibilityInvalidContext(StaticProbeCoverageContext c)
    {
        var g = c.Graph;
        g.RegisterNative(new("visibilityFixtureInvalidPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "float3(asfloat(asuint(p.x)|2139095041),p.y,p.z)",
            [ShaderStage.Fragment, ShaderStage.Compute], []));
        return c with { WorldPosition = g.Call<ShaderFloat3>("visibilityFixtureInvalidPosition", null, ShaderValue.From(c.WorldPosition)) };
    }
    private static RenderAuthoringApplyResult VisibilityApply(RenderAuthoringJob job, PipelineDevelopmentSession session, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, string hash, StaticSpecularProbe[] donors, StaticProbeVisibilityAsset[] visibility, bool deferred, bool controlled,
        out RenderSceneFrame scene, bool full = false, bool invalid = false)
    {
        var material = deferred ? null : VisibilityMaterial(donors, visibility, controlled, full, invalid);
        var lighting = deferred ? VisibilityLighting(donors, visibility, controlled, full, invalid) : null;
        scene = ProbeQualityScene(hash, material, true);
        return job.TryApply(session, session.Revision, scene, "world", settings, effects, c => ProbeQualityCompose(c, deferred, material, lighting),
            deferred ? RenderTargetProfile.WindowsDeferred : RenderTargetProfile.WindowsLight);
    }

    private static void StaticProbeVisibilityGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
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
                Check("probe-visibility-real-source", applied.Applied && captureScene.InstanceCount == 6, applied.Diagnostics.FirstOrDefault()?.Code ?? "Two rooms with an explicit partition and portal.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired); sourceBytes = job.SaveCurrent(session);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        File.WriteAllBytes(Path.Combine(output, "capture-source.dpv"), sourceBytes); var package = DevelopmentPipelinePackage.Load(sourceBytes); var source = captureScene.ToForwardFrameInput();
        var assets = new StaticProbeAsset[2]; var visibility = new StaticProbeVisibilityAsset[2]; var bakeJob = new StaticProbeVisibilityBakeJob();
        var probeBudget = new StaticProbeBakeBudget(24576, 5000, 16000); var visibilityBudget = new StaticProbeVisibilityBakeBudget(6144, 65536);
        var timings = new List<(string Stage, double Milliseconds)>();
        for (int i = 0; i < 2; i++)
        {
            var options = new StaticSpecularProbeCaptureOptions(i == 0 ? "warmRoom" : "coldRoom", new(i == 0 ? -2 : 2, 0, 0), 6, 16, StaticDiffuseProbeSource.DirectAndEmissionOnly)
            { DiffuseSize = 3, SpecularSize = 8, Samples = 16, ParallaxBox = new(new(i == 0 ? -4 : 0, -2, -2), new(i == 0 ? 0 : 4, 2, 2)) };
            var watch = Stopwatch.StartNew(); var probe = StaticProbeBakePlanning.Bake(package, source, options, probeBudget); watch.Stop(); assets[i] = probe.Asset;
            report.Teardowns.Add(probe.Teardown); timings.Add(("spb-" + i, watch.Elapsed.TotalMilliseconds));
            watch.Restart(); var depth = bakeJob.Bake(assets[i], package, source, visibilityBudget); watch.Stop(); visibility[i] = depth.Asset;
            report.Teardowns.Add(depth.Teardown); timings.Add(("spv-" + i, watch.Elapsed.TotalMilliseconds)); var estimate = StaticProbeVisibilityBakeJob.Estimate(assets[i]);
            Check("probe-visibility-real-six-faces-" + i, depth.CapturedFaces == 6 && depth.DepthReadbackBytes == 6144 && estimate.SavedAssetBytes == depth.Asset.Save().Length,
                "Actual six-face opaque Depth produces a distinct owned distance capture; logical Depth bytes are separate from total diagnostics.");
            VisibilityDepthOracle(source, visibility[i], "initial-" + i);
            File.WriteAllBytes(Path.Combine(output, options.Id + ".spb"), assets[i].Save()); File.WriteAllBytes(Path.Combine(output, options.Id + ".spv"), visibility[i].Save());
            for (int face = 0; face < 6; face++) File.WriteAllBytes(Path.Combine(output, options.Id + "-distance-" + face + ".raw"), MemoryMarshal.AsBytes(visibility[i].DistanceCube.CopyFace(face).AsSpan()).ToArray());
        }
        var donors = assets.Select(a => a.SpecularProbe!).ToArray();
        var settings = new RenderPipelineSettings(ProbeQualitySize, ProbeQualitySize, ProbeQualitySize, ProbeQualitySize);
        foreach (bool deferred in new[] { false, true })
        {
            string mode = deferred ? "deferred" : "forward"; using var session = job.CreateSession(paths, settings, effects);
            try
            {
                float[]? sphere = null, controlledValues = null; RenderSceneFrame? acceptedScene = null;
                foreach (bool controlled in new[] { false, true })
                {
                    var applied = VisibilityApply(job, session, settings, effects, report.BuildHash, donors, visibility, deferred, controlled, out var scene);
                    Check("probe-visibility-apply-" + mode + "-" + controlled, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public opaque Depth coverage recipe accepted.");
                    if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                    var frame = session.Capture(scene.ToForwardFrameInput()); var values = session.ReadPipelineTensor("extracted");
                    float roiError = VisibilityRadianceOracle(values, donors, visibility, controlled, false);
                    Check("probe-visibility-radiance-oracle-" + mode + "-" + controlled, roiError < .006f,
                        "Six fixed wall/portal ROIs follow an independent Cube coordinate, snapped-ray, axial comparison and diffuse lighting reference; maximum=" + roiError.ToString("R", CultureInfo.InvariantCulture));
                    string stem = mode + (controlled ? "-depth" : "-sphere"); File.WriteAllBytes(Path.Combine(output, stem + "-extracted.raw"), MemoryMarshal.AsBytes(values.AsSpan()).ToArray());
                    PngCapture.Write(Path.Combine(output, stem + ".png"), frame.ColorRgba, ProbeQualitySize, ProbeQualitySize);
                    if (controlled) { controlledValues = values; acceptedScene = scene; } else sphere = values;
                }
                Check("probe-visibility-wall-leak-reduced-" + mode, ProbeQualityWrongRoomRatio(controlledValues!) < ProbeQualityWrongRoomRatio(sphere!) * .8f,
                    "Actual partition Depth reduces wrong-room contribution at the same fixed solid-wall samples; no author room mask.");
                int portalVisible = VisibilityRois.Skip(4).Sum(r => visibility.Count(v => VisibilityReferenceFactor(v, VisibilityReceiverPoint(r.X, r.Y)) == 1));
                Check("probe-visibility-real-portal-open-" + mode, portalVisible == 4, "Independent nearest-capture ray comparison allows both donors through the modeled portal.");
                var saved = job.SaveCurrent(session); var before = session.InspectColorHistory(); var history = session.ReadColorHistory("qualityHistory"); long revision = session.Revision;
                var rejected = VisibilityApply(job, session, settings, effects, report.BuildHash, donors.Take(1).ToArray(), visibility.Take(1).ToArray(), deferred, true, out _, invalid: true);
                bool gpuFailure = rejected.Application is { CandidateTeardown: not null } && rejected.Diagnostics.Any(d => d.Code == (deferred ? "DEFERRED_LIGHTING_NONFINITE_RESULT" : "MATERIAL_NONFINITE_RESULT")
                    || d.Code.StartsWith("PIPELINE_NONFINITE_RESULT: resource=", StringComparison.Ordinal));
                bool revisionHeld = session.Revision == revision, historyMetadataHeld = before.SequenceEqual(session.InspectColorHistory());
                bool historyHeld = history.AsSpan().SequenceEqual(session.ReadColorHistory("qualityHistory")), saveHeld = saved.AsSpan().SequenceEqual(job.SaveCurrent(session));
                bool tensorHeld = controlledValues!.AsSpan().SequenceEqual(session.ReadPipelineTensor("extracted"));
                Check("probe-visibility-invalid-old-warm-" + mode, !rejected.Applied && gpuFailure && revisionHeld && historyMetadataHeld && historyHeld && saveHeld && tensorHeld,
                    "Runtime bit-generated nonfinite receiver must reject the GPU candidate; applied=" + rejected.Applied + "; gpuFailure=" + gpuFailure
                    + "; candidateTeardown=" + (rejected.Application?.CandidateTeardown is not null) + "; revisionHeld=" + revisionHeld + "; historyMetadataHeld=" + historyMetadataHeld
                    + "; historyHeld=" + historyHeld + "; saveHeld=" + saveHeld + "; tensorHeld=" + tensorHeld + "; diagnostics=" + string.Join(",", rejected.Diagnostics.Select(d => d.Code)));
                if (rejected.Application?.CandidateTeardown is { } failed) report.Teardowns.Add(failed);
                _ = session.Draw(acceptedScene!.ToForwardFrameInput()); Check("probe-visibility-normal-zero-" + mode, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal Draw adds no image or tensor readback.");
                File.WriteAllBytes(Path.Combine(output, mode + "-owned.dpv"), saved); var owned = DevelopmentPipelinePackage.Load(saved);
                VisibilityReject("tpb1-receipt-" + mode, () => StaticProbePipelineAsset.Create(saved, assets,
                    [new(deferred ? StaticProbePipelineBindingTarget.DeferredLighting : StaticProbePipelineBindingTarget.MaterialDefault,
                        "receiver", "probe_0", donors[0].Id, StaticProbePipelineComponent.Diffuse)]),
                    "PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED");
                using (var cold = owned.CreateRenderer())
                {
                    try
                    {
                        using var secondCold = owned.CreateRenderer();
                        try
                        {
                            var scene = ProbeQualityScene(report.BuildHash, null, true, owned: true);
                            var firstFrame = cold.CaptureComposition(scene, "world"); var secondFrame = secondCold.CaptureComposition(scene, "world");
                            Check("probe-visibility-owned-cold-" + mode, firstFrame.ColorRgba.AsSpan().SequenceEqual(secondFrame.ColorRgba)
                                && controlledValues!.AsSpan().SequenceEqual(cold.ReadPipelineTensor("extracted")),
                                "Two cold Post results agree, and restored pre-Post extracted values exactly match the accepted original GPU output, without SPV object, Source or cooker.");
                        }
                        finally { secondCold.Dispose(); report.Teardowns.Add(secondCold.Resources()); }
                    }
                    finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                }
                var full = VisibilityApply(job, session, settings, effects, report.BuildHash, donors.Take(1).ToArray(), visibility.Take(1).ToArray(), deferred, true, out var fullScene, full: true);
                Check("probe-visibility-shared-full-donor-" + mode, full.Applied, full.Diagnostics.FirstOrDefault()?.Code ?? "One diffuse/specular donor shares one visibility binding; three Cubes.");
                if (full.Application?.PreviousTeardown is { } fullRetired) report.Teardowns.Add(fullRetired);
                _ = session.Capture(fullScene.ToForwardFrameInput());
                float fullError = VisibilityRadianceOracle(session.ReadPipelineTensor("extracted"), donors.Take(1).ToArray(), visibility.Take(1).ToArray(), true, true);
                Check("probe-visibility-full-donor-oracle-" + mode, fullError < .006f,
                    "The same accepted distance factor controls Diffuse and GGX contribution through their public callbacks; maximum=" + fullError.ToString("R", CultureInfo.InvariantCulture));
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        var changed = source with { Scene = source.Scene with { Instances = source.Scene.Instances.Select(instance => instance.ObjectId == 3
            ? instance with { World = instance.World * Matrix4x4.CreateTranslation(0, .6f, 0) } : instance).ToArray() } };
        byte[] oldSpb = assets[0].Save(), oldSpv = visibility[0].Save();
        VisibilityReject("geometry-stale", () => visibility[0].RequireCurrentSource(assets[0], package, changed), "PROBE_CAPTURE_SOURCE_STALE");
        VisibilityReject("stale-before-capture", () => bakeJob.Bake(assets[0], package, changed, visibilityBudget), "PROBE_CAPTURE_SOURCE_STALE");
        var updateWatch = Stopwatch.StartNew(); var nextProbe = assets[0].Rebake(package, changed, probeBudget); updateWatch.Stop(); report.Teardowns.Add(nextProbe.Teardown); timings.Add(("spb-update", updateWatch.Elapsed.TotalMilliseconds));
        VisibilityReject("old-distance-new-donor", () => visibility[0].RequireProbe(nextProbe.Asset.DiffuseProbe));
        updateWatch.Restart(); var nextDepth = bakeJob.Bake(nextProbe.Asset, package, changed, visibilityBudget); updateWatch.Stop(); report.Teardowns.Add(nextDepth.Teardown); timings.Add(("spv-update", updateWatch.Elapsed.TotalMilliseconds));
        nextDepth.Asset.RequireCurrentSource(nextProbe.Asset, package, changed); VisibilityDepthOracle(changed, nextDepth.Asset, "updated");
        Check("probe-visibility-explicit-geometry-update", nextDepth.Asset.DistanceCube.ContentSha256 != visibility[0].DistanceCube.ContentSha256
            && nextDepth.Asset.ContentSha256 != visibility[0].ContentSha256 && assets[0].Save().AsSpan().SequenceEqual(oldSpb) && visibility[0].Save().AsSpan().SequenceEqual(oldSpv),
            "Explicit paired SPB/SPV rebakes use current geometry and preserve both immutable old assets.");
        var portalPoint = VisibilityReceiverPoint(16, 15);
        Check("probe-visibility-wall-movement-changes-factor", VisibilityReferenceFactor(visibility[0], portalPoint) == 1 && VisibilityReferenceFactor(nextDepth.Asset, portalPoint) == 0,
            "Moving a real partition into the portal changes the captured first-hit classification at one preselected receiver point.");
        File.WriteAllBytes(Path.Combine(output, "updated.spb"), nextProbe.Asset.Save()); File.WriteAllBytes(Path.Combine(output, "updated.spv"), nextDepth.Asset.Save());
        Check("probe-visibility-resources-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Capture, accepted/rejected candidates and cold restores reclaim their tracked native resources.");
        using var file = File.Create(Path.Combine(output, "visibility-summary.json")); using var writer = new Utf8JsonWriter(file, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("scope", "static opaque first-hit six-face nearest-depth approximation; bounded two-room wall/portal ROIs; not arbitrary ray tracing or general GI");
        writer.WriteNumber("captureSize", 16); writer.WriteNumber("receiverSize", ProbeQualitySize); writer.WriteNumber("radianceFaces", 18); writer.WriteNumber("depthFaces", 18);
        writer.WriteStartArray("timings"); foreach (var timing in timings) { writer.WriteStartObject(); writer.WriteString("stage", timing.Stage); writer.WriteNumber("totalWallMilliseconds", timing.Milliseconds); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteString("timingScope", "single-run observations including creation/cooking/synchronization; no stable60, 1080p rebake or total-readback guarantee"); writer.WriteEndObject();
    }

    private static Vector3 VisibilityReceiverPoint(int x, int y) => new(2f * (x + .5f) / ProbeQualitySize - 1, 2f * (y + .5f) / ProbeQualitySize - 1, .25f);

    // Independent CPU face selection: this does not call Cube.Project/Direction or the Shader implementation.
    private static (int Face, double U, double V) VisibilityProject(VisibilityD3 direction)
    {
        double x = Math.Abs(direction.X), y = Math.Abs(direction.Y), z = Math.Abs(direction.Z);
        if (x >= y && x >= z) return direction.X >= 0 ? (0, -direction.Z / x, -direction.Y / x) : (1, direction.Z / x, -direction.Y / x);
        if (y >= z) return direction.Y >= 0 ? (2, direction.X / y, direction.Z / y) : (3, direction.X / y, -direction.Z / y);
        return direction.Z >= 0 ? (4, direction.X / z, -direction.Y / z) : (5, -direction.X / z, -direction.Y / z);
    }
    private static VisibilityD3 VisibilityFaceRay(int face, double u, double v) => face switch
    {
        0 => new(1, -v, -u), 1 => new(-1, -v, u), 2 => new(u, 1, v), 3 => new(u, -1, -v), 4 => new(u, -v, 1), 5 => new(-u, -v, -1),
        _ => throw new RenderContractException("VERIFY_VISIBILITY_FACE")
    };
    private static float VisibilityReferenceFactor(StaticProbeVisibilityAsset asset, Vector3 point, float bias = .02f)
    {
        var delta = new VisibilityD3(point) - new VisibilityD3(asset.Position); double queryAxis = delta.Axis;
        if (queryAxis < asset.NearPlane || queryAxis >= asset.FarPlane) return 0;
        var projection = VisibilityProject(delta); int size = asset.CaptureSize;
        int x = Math.Clamp((int)Math.Floor((projection.U + 1) * .5 * size), 0, size - 1);
        int y = Math.Clamp((int)Math.Floor((projection.V + 1) * .5 * size), 0, size - 1);
        var pixels = asset.DistanceCube.CopyFace(projection.Face); int offset = (y * size + x) * 4;
        if (pixels[offset + 1] == 0) return 1;
        var ray = VisibilityFaceRay(projection.Face, 2 * (x + .5) / size - 1, 2 * (y + .5) / size - 1);
        double capturedAxis = pixels[offset] / Math.Sqrt(ray.Dot(ray));
        return queryAxis <= capturedAxis + bias ? 1 : 0;
    }
    private static float VisibilityRadianceOracle(float[] actual, StaticSpecularProbe[] donors, StaticProbeVisibilityAsset[] visibility, bool controlled, bool full)
    {
        float maximum = 0;
        foreach (var roi in VisibilityRois)
        {
            var p = VisibilityReceiverPoint(roi.X, roi.Y); var diffuse = Vector3.Zero; var specular = Vector3.Zero; float total = 0;
            for (int i = 0; i < donors.Length; i++)
            {
                var donor = donors[i]; float weight = MathF.Max(1 - Vector3.DistanceSquared(p, donor.Position) / (donor.InfluenceRadius * donor.InfluenceRadius), 0); weight *= weight;
                if (controlled) weight *= VisibilityReferenceFactor(visibility[i], p);
                var diff = StaticProbeCubeSample(donor.DiffuseProbe.DiffuseCube, Vector3.UnitZ); diffuse += new Vector3(diff.X, diff.Y, diff.Z) * weight; total += weight;
                if (full)
                {
                    var direction = StaticSpecularBoxRay(p, Vector3.UnitZ, donor.Position, donor.ParallaxBox);
                    var sample = StaticSpecularCubeSample(donor.SpecularCube, direction, .6f * (donor.SpecularCube.MipCount - 1));
                    specular += new Vector3(sample.X, sample.Y, sample.Z) * StaticSpecularBrdf(ProbeQualityBase, 0, .6f, 1) * weight;
                }
            }
            var expected = (diffuse + ProbeQualityOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total) * ProbeQualityBase;
            if (full) expected += (specular + ProbeQualityOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total);
            maximum = MathF.Max(maximum, Vector3.Distance(expected, ProbeQualityPixel(actual, roi.X, roi.Y)));
        }
        return maximum;
    }
    private static void VisibilityDepthOracle(ForwardFrameInput source, StaticProbeVisibilityAsset asset, string tag)
    {
        double maximum = 0; int checkedRays = 0; bool flags = true; int size = asset.CaptureSize;
        foreach (int face in Enumerable.Range(0, 6))
        {
            var pixels = asset.DistanceCube.CopyFace(face);
            foreach ((int x, int y) in new[] { (0, 0), (size / 2 - 1, size / 2 - 1), (size / 2, size / 2), (size / 3, 2 * size / 3) })
            {
                var ray = VisibilityFaceRay(face, 2 * (x + .5) / size - 1, 2 * (y + .5) / size - 1);
                double axis = VisibilityTriangleFirstAxis(source.Scene, new(asset.Position), ray, asset.NearPlane, asset.FarPlane); int offset = (y * size + x) * 4; checkedRays++;
                bool hit = double.IsFinite(axis); flags &= pixels[offset + 1] == (hit ? 1 : 0);
                if (!hit) { flags &= pixels[offset] == 0; continue; }
                // Derive perspective device depth independently, then invert analytically rather than calling production Unproject.
                double near = asset.NearPlane, far = asset.FarPlane;
                double deviceDepth = far * (axis - near) / (axis * (far - near));
                double reconstructedAxis = near * far / (far - deviceDepth * (far - near));
                double expectedRadial = reconstructedAxis * Math.Sqrt(ray.Dot(ray));
                maximum = Math.Max(maximum, Math.Abs(expectedRadial - pixels[offset]));
            }
        }
        Check("probe-visibility-independent-depth-" + tag, flags && checkedRays == 24 && maximum < .006,
            "24 fixed texel-center rays intersect the actual transformed Scene triangles; double depth inversion and radial distance agree; maximum=" + maximum.ToString("R", CultureInfo.InvariantCulture));
        bool classifications = true;
        foreach (var roi in VisibilityRois)
        {
            var point = VisibilityReceiverPoint(roi.X, roi.Y); var delta = new VisibilityD3(point) - new VisibilityD3(asset.Position); var ray = delta * (1 / delta.Axis);
            double hit = VisibilityTriangleFirstAxis(source.Scene, new(asset.Position), ray, asset.NearPlane, asset.FarPlane);
            float actualRayFactor = delta.Axis <= hit + .02 ? 1 : 0;
            classifications &= VisibilityReferenceFactor(asset, point) == actualRayFactor;
        }
        Check("probe-visibility-scene-ray-roi-" + tag, classifications, "The six selected wall/portal points remain away from silhouette ambiguity: snapped-capture classification agrees with an independent exact point-ray/triangle query.");
    }
    private static double VisibilityTriangleFirstAxis(ForwardScene scene, VisibilityD3 origin, VisibilityD3 ray, double near, double far)
    {
        double first = double.PositiveInfinity;
        foreach (var instance in scene.Instances)
        {
            var mesh = scene.Meshes[instance.MeshIndex];
            for (int i = 0; i < mesh.Indices.Length; i += 3)
            {
                var a = new VisibilityD3(Vector3.Transform(mesh.Vertices[mesh.Indices[i]].Position, instance.World));
                var b = new VisibilityD3(Vector3.Transform(mesh.Vertices[mesh.Indices[i + 1]].Position, instance.World));
                var c = new VisibilityD3(Vector3.Transform(mesh.Vertices[mesh.Indices[i + 2]].Position, instance.World));
                var edge1 = b - a; var edge2 = c - a; var p = ray.Cross(edge2); double determinant = edge1.Dot(p);
                if (Math.Abs(determinant) < 1e-10) continue;
                double inv = 1 / determinant; var t = origin - a; double u = t.Dot(p) * inv;
                if (u < -1e-9 || u > 1 + 1e-9) continue;
                var q = t.Cross(edge1); double v = ray.Dot(q) * inv;
                if (v < -1e-9 || u + v > 1 + 1e-9) continue;
                double axis = edge2.Dot(q) * inv; if (axis >= near && axis < far) first = Math.Min(first, axis);
            }
        }
        return first;
    }
    private readonly record struct VisibilityD3(double X, double Y, double Z)
    {
        public VisibilityD3(Vector3 v) : this(v.X, v.Y, v.Z) { }
        public double Axis => Math.Max(Math.Abs(X), Math.Max(Math.Abs(Y), Math.Abs(Z)));
        public double Dot(VisibilityD3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public VisibilityD3 Cross(VisibilityD3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public static VisibilityD3 operator -(VisibilityD3 a, VisibilityD3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static VisibilityD3 operator *(VisibilityD3 a, double b) => new(a.X * b, a.Y * b, a.Z * b);
    }
}
