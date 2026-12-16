using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed class ReflectionTemporalFixture
    {
        private readonly string hash;
        private readonly ForwardScene original;
        public RenderSceneBuilder Builder { get; } = new();
        public ReflectionTemporalFixture(string hash)
        {
            this.hash = hash; original = LightingAuthoringScene(hash, 0).ToForwardFrameInput().Scene;
            foreach (var mesh in original.Meshes) Builder.AddMesh(mesh);
            foreach (var material in original.Materials) Builder.AddMaterial(material);
            foreach (var instance in original.Instances) Builder.AddInstance(instance.SourceEntityId, original.Meshes[instance.MeshIndex].Id,
                original.Materials[instance.MaterialIndex].Id, instance.World, instance.ObjectId, false);
            Builder.AddCamera("view", original.Camera);
        }
        public RenderSceneFrame Frame(int tick, Vector3 sceneShift = default, Vector3 cameraShift = default)
        {
            foreach (var instance in original.Instances) Builder.SetTransform(instance.SourceEntityId, instance.World * Matrix4x4.CreateTranslation(sceneShift));
            var shift = sceneShift + cameraShift;
            Builder.SetCamera("view", original.Camera with { Eye = original.Camera.Eye + shift, ViewProjection = Matrix4x4.CreateTranslation(-shift) * original.Camera.ViewProjection });
            return Builder.BuildFrame(Input(hash).Binding with { Tick = tick }, "view", shadowEnabled: false);
        }
    }
    private sealed class ReflectionTemporalRecipe
    {
        public RenderDeferredOutputs Source = null!;
        public ScreenReflectionCompositionPlan Reflection = null!;
        public RenderStorageBuffer Decision = null!;
        public RenderGBufferLightingDefinition Lighting = null!;
    }
    private static RenderColor ReflectionTemporalCompose(RenderAuthoringComposer c, StaticProbeAsset asset, ReflectionTemporalRecipe r, bool invalidOutput = false)
    {
        c.Material("mirror", LightingAuthoringSurface()); c.Material("room", HybridSurface(false));
        r.Lighting = LightingAuthoringOutput(asset, "total");
        var outputs = invalidOutput ? new Dictionary<string, RenderGBufferLightingDefinition> { ["invalid-unused"] = LightingAuthoringOutput(asset, "bad") } : null;
        r.Source = c.Deferred("geometry", "world", "view", r.Lighting, outputs: outputs, guideStorage: RenderDeferredGuideStorage.GBufferImage);
        r.Reflection = ScreenReflectionAuthoring.Build(c, r.Source, "point", new(64L * 1024 * 1024) { Filter = ScreenReflectionFilterMode.Ggx });
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv"); var h = r.Reflection.Histories!;
        var motion = b.Motion("motion", r.Source.Motion); var guide = b.Buffer("guide", r.Reflection.Guide, TextureFilter.Nearest);
        var oldGuide = b.NumericHistory("oldGuide", h.Guide); var oldIdentity = b.NumericHistory("oldIdentity", h.Identity);
        var receiver = TemporalScreenSpaceEffects.Reproject(g, motion, g.Sample(guide, uv, g.Constant(0f)), oldGuide, oldIdentity,
            g.Constant(r.Reflection.Options.TemporalDepthTolerance), g.Constant(r.Reflection.Options.TemporalNormalCosine));
        var hit = ScreenReflectionHitRecord.Read(g, b.Buffer("hits", r.Reflection.Hits!, TextureFilter.Nearest), uv);
        var decision = ReflectionHistoryValidation.RequirePoint(g, receiver, hit, b.NumericHistory("oldHits", h.ReflectedPoint!), guide, oldGuide, oldIdentity, motion,
            g.Constant(r.Reflection.Options.TemporalSourcePixelTolerance), g.Constant(r.Reflection.Options.TemporalSourceDepthTolerance), g.Constant(r.Reflection.Options.TemporalNormalCosine));
        r.Decision = c.Resources.StorageBuffer("point-decision", RenderBufferExtent.Render); c.Compute("point-decision", r.Decision, b.Build("reflectionPointDecision", decision.Decision));
        // Diagnostic incident signal. Material response and Probe replacement were independently checked by the GGX fixture.
        return r.Reflection.Resolved;
    }
    private static void ScreenReflectionTemporalCpu()
    {
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv"); var motion = g.Motion2D("motion"); var guide = g.StorageBuffer("guide");
        var oldGuide = g.StorageBuffer("oldGuide"); var oldIdentity = g.StorageBuffer("oldIdentity"); var hits = g.StorageBuffer("hits"); var oldHits = g.StorageBuffer("oldHits");
        var receiver = TemporalScreenSpaceEffects.Reproject(g, motion, g.Sample(guide, uv, g.Constant(0f)), oldGuide, oldIdentity, g.Constant(.002f), g.Constant(.95f));
        var hit = ScreenReflectionHitRecord.Read(g, hits, uv);
        var point = ReflectionHistoryValidation.RequirePoint(g, receiver, hit, oldHits, guide, oldGuide, oldIdentity, motion, g.Constant(1.5f), g.Constant(.002f), g.Constant(.95f));
        var program = g.Build("publicPointDecision", point.Decision);
        Check("reflection-point-public-ir", ShaderProgram.ParseJson(program.CanonicalJson).CanonicalJson == program.CanonicalJson && ComputeShaderAuthoring.Generate(program).Success
            && program.Resources.Length == 6 && program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions, "Public point helper lowers from lossless hit, guide/identity History and rigid Motion without an ABI extension.");
        var foreign = new ShaderGraphBuilder();
        GgxReject("reflection-point-owner", "TEMPORAL_EFFECT_OWNER", () => ReflectionHistoryValidation.RequirePoint(foreign, receiver, hit, oldHits, guide, oldGuide, oldIdentity, motion, foreign.Constant(1f), foreign.Constant(.002f), foreign.Constant(.95f)));
        Check("reflection-point-default", new ScreenReflectionOptions(1).ValidateReflectedPoint, "New typed recipes validate the central reflected point by default; explicit legacy opt-out remains available.");
    }
    private sealed record ReflectionPointSnapshot(float[] Guide, float[] Identity, float[] Hits, float[] Filtered, float[] Resolved);
    private static ReflectionPointSnapshot ReflectionPointRead(PipelineDevelopmentSession session, ReflectionTemporalRecipe r)
        => new(session.ReadPipelineTensor(r.Reflection.Guide.ResourceId), session.ReadPipelineTensor(r.Reflection.Identity.ResourceId), session.ReadPipelineTensor(r.Reflection.Hits!.ResourceId),
            session.ReadPipelineTensor(r.Reflection.Filtered.ResourceId), session.ReadPipelineTensor(r.Reflection.Resolved.ResourceId));
    private static int ReflectionPointIndex(Vector2 uv)
    {
        var snapped = RenderViewInputs.TexelUv(uv, HybridWidth, HybridHeight);
        return (Math.Min(HybridHeight - 1, (int)(snapped.Y * HybridHeight)) * HybridWidth + Math.Min(HybridWidth - 1, (int)(snapped.X * HybridWidth))) * 4;
    }
    private static uint ReflectionPointId(float[] identities, int p)
        => identities[p + 3] == 1 ? (uint)identities[p] | ((uint)identities[p + 1] << 16) : 0;
    private static Dictionary<string, object> ReflectionPointMetric(string name, ForwardFrameInput current, ForwardFrameInput previous,
        ReflectionPointSnapshot now, ReflectionPointSnapshot old, float[] decision, ScreenReflectionOptions settings)
    {
        var table = RenderMotionTable.Create(current, previous, HybridWidth, HybridHeight); int matched = 0, mismatch = 0, mismatchRejected = 0, admitted = 0, accepted = 0;
        double rejectionError = 0, largestSeparation = 0;
        for (int p = 0; p < decision.Length; p += 4)
        {
            if (ReflectionPointId(now.Identity, p) != HybridMirrorId || now.Hits[p + 2] <= 0 || now.Filtered[p + 3] <= 0) continue;
            if (decision[p + 2] == 1) accepted++;
            int pixel = p / 4; var uv = new Vector2((pixel % HybridWidth + .5f) / HybridWidth, (pixel / HybridWidth + .5f) / HybridHeight);
            var receiver = table.Sample(uv, now.Guide[p], HybridMirrorId); if (!receiver.Valid) continue; int donor = ReflectionPointIndex(receiver.PreviousUv);
            if (ReflectionPointId(old.Identity, donor) != HybridMirrorId || old.Hits[donor + 2] <= 0 || old.Resolved[donor + 3] <= 0
                || Math.Abs(old.Guide[donor] - receiver.PreviousDeviceDepth) >= settings.TemporalDepthTolerance - .00005f) continue;
            var hitUv = RenderViewInputs.TexelUv(new(now.Hits[p], now.Hits[p + 1]), HybridWidth, HybridHeight); int source = ReflectionPointIndex(hitUv);
            var oldUv = RenderViewInputs.TexelUv(new(old.Hits[donor], old.Hits[donor + 1]), HybridWidth, HybridHeight); int oldSource = ReflectionPointIndex(oldUv);
            uint id = ReflectionPointId(now.Identity, source); if (id == 0 || ReflectionPointId(old.Identity, oldSource) != id) continue;
            var sourceMotion = table.Sample(hitUv, now.Guide[source], id); if (!sourceMotion.Valid) continue; matched++;
            float separation = Vector2.Distance(sourceMotion.PreviousUv * new Vector2(HybridWidth, HybridHeight), oldUv * new Vector2(HybridWidth, HybridHeight)); largestSeparation = Math.Max(largestSeparation, separation);
            if (separation > settings.TemporalSourcePixelTolerance + 1)
            {
                mismatch++; if (decision[p + 2] == 0) { mismatchRejected++; for (int ch = 0; ch < 4; ch++) rejectionError = Math.Max(rejectionError, Math.Abs(now.Filtered[p + ch] - now.Resolved[p + ch])); }
            }
            else if (separation < settings.TemporalSourcePixelTolerance - .25f
                && Math.Abs(old.Guide[oldSource] - sourceMotion.PreviousDeviceDepth) < settings.TemporalSourceDepthTolerance - .00005f
                && Vector3.Dot(new(now.Guide[source + 1], now.Guide[source + 2], now.Guide[source + 3]), new(old.Guide[oldSource + 1], old.Guide[oldSource + 2], old.Guide[oldSource + 3])) > settings.TemporalNormalCosine + .01f
                && decision[p + 2] == 1) admitted++;
        }
        return new() { ["name"] = name, ["gpuAcceptedFloorHits"] = accepted, ["sameSourceIdCandidates"] = matched, ["independentSeparatedPoints"] = mismatch,
            ["separatedPointsRejected"] = mismatchRejected, ["independentMatchedPointsAccepted"] = admitted, ["largestSeparationPixels"] = largestSeparation, ["maximumRejectedSignalError"] = rejectionError };
    }
    private static int ScreenReflectionTemporalRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++) if (i + 1 >= args.Length || args[i] is not ("--engine-root" or "--output" or "--shaders" or "--probe") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 4 || Directory.Exists(options["--output"]) || File.Exists(options["--output"])) return 2;
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var metrics = new List<Dictionary<string, object>>(); var wall = new List<double>(); var timings = new List<ForwardPassTiming[]>(); int savedBytes = 0; long peak = 0;
        try
        {
            ScreenReflectionTemporalCpu(); var asset = StaticProbeAsset.Load(File.ReadAllBytes(options["--probe"]));
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker); string shaders = options["--shaders"];
            foreach (var invalid in new[] { (Options: new ScreenReflectionOptions(1) { TemporalSourcePixelTolerance = 0 }, Code: "SCREEN_TEMPORAL_POINT_SETTINGS"),
                (Options: new ScreenReflectionOptions(1) { ShareHitInformation = false }, Code: "SCREEN_TEMPORAL_POINT_REQUIRES_SHARED_HITS") })
            {
                int beforeCook = cooker.CookCount; var rejected = job.Build(c => ScreenReflectionAuthoring.Build(c, c.Forward("scene", "world", "view"), "invalid", invalid.Options).Resolved, RenderTargetProfile.WindowsLight, TargetDeclaredCapabilities());
                Check("reflection-point-options-" + invalid.Code, !rejected.Succeeded && rejected.Diagnostics.Any(d => d.Code == invalid.Code) && cooker.CookCount == beforeCook, "Invalid point options fail before Shader Cook or GPU allocation.");
            }
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(HybridWidth, HybridHeight, HybridWidth, HybridHeight);
            var fixture = new ReflectionTemporalFixture(report.BuildHash); var r = new ReflectionTemporalRecipe(); using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo; var scene = fixture.Frame(0);
                LightingResidualApply("reflection-point-public-apply", job.TryApply(session, session.Revision, scene, "world", settings, effects, c => ReflectionTemporalCompose(c, asset, r), RenderTargetProfile.WindowsDeferred), report);
                session.ResetTemporalHistory("point-start"); var input = scene.ToForwardFrameInput(); _ = session.Capture(input); var old = ReflectionPointRead(session, r);
                Check("reflection-point-cold", old.Filtered.SequenceEqual(old.Resolved) && session.ReadPipelineTensor(r.Decision.ResourceId).Where((_, i) => i % 4 == 2).All(v => v == 0), "Cold frame uses the current signal and declines all point History.");
                var next = fixture.Frame(1).ToForwardFrameInput(); _ = session.Capture(next); var now = ReflectionPointRead(session, r);
                var metric = ReflectionPointMetric("stationary", next, input, now, old, session.ReadPipelineTensor(r.Decision.ResourceId), r.Reflection.Options); metrics.Add(metric);
                Check("reflection-point-stationary-accepted", (int)metric["independentMatchedPointsAccepted"] > 100 && session.InspectRenderMotion() is { MatchedObjects: 9 }, "Persistent registration admits the independently matched reflected point.");
                old = now; input = next; next = fixture.Frame(2, cameraShift: new(.25f, 0, 0)).ToForwardFrameInput(); _ = session.Capture(next); now = ReflectionPointRead(session, r);
                metric = ReflectionPointMetric("camera-only", next, input, now, old, session.ReadPipelineTensor(r.Decision.ResourceId), r.Reflection.Options); metrics.Add(metric);
                Check("reflection-point-same-id-different-point", (int)metric["independentSeparatedPoints"] > 10 && (int)metric["separatedPointsRejected"] == (int)metric["independentSeparatedPoints"]
                    && (double)metric["maximumRejectedSignalError"] < .00001, "Same source ObjectId with a distinct independent Motion point rejects history and uses filtered current radiance.");
                input = fixture.Frame(3).ToForwardFrameInput(); _ = session.Capture(input); old = ReflectionPointRead(session, r);
                next = fixture.Frame(4, sceneShift: new(.04f, 0, 0)).ToForwardFrameInput(); var rigidCapture = session.Capture(next); now = ReflectionPointRead(session, r);
                metric = ReflectionPointMetric("common-rigid-translation", next, input, now, old, session.ReadPipelineTensor(r.Decision.ResourceId), r.Reflection.Options); metrics.Add(metric);
                Check("reflection-point-rigid-source", (int)metric["independentMatchedPointsAccepted"] > 100 && session.InspectRenderMotion() is { MatchedObjects: 9, ReprojectionValid: true }, "Source, receiver and Camera share a rigid translation; valid corresponding points retain history.");
                PngCapture.Write(Path.Combine(output, "rigid-incident.png"), rigidCapture.ColorRgba, HybridWidth, HybridHeight);
                var before = session.InspectColorHistory(); fixture.Builder.SetMaterialUniform(fixture.Builder.GetMaterial("red"), "radiance", new Vector3(.1f, 2.4f, .25f)); scene = fixture.Frame(5, sceneShift: new(.04f, 0, 0)); _ = session.Capture(scene.ToForwardFrameInput());
                Check("reflection-point-material-change-warm", session.InspectColorHistory().All(h =>
                    before.Single(previous => previous.Id == h.Id) is var prior && h.Generation == prior.Generation && h.Frames == prior.Frames + 1),
                    "A material emission edit advances the existing reflection histories.");
                _ = session.Capture(fixture.Frame(6, sceneShift: new(.04f, 0, 0)).ToForwardFrameInput()); before = session.InspectColorHistory(); var beforeLightResources = session.Resources(); int cooks = cooker.CookCount;
                var light = r.Lighting.WithLighting(new([RenderLight.Directional("sun", new(.4f, 1, .25f), Vector3.One, 2.2f)])); job.SetDeferredLighting(session, session.Revision, light);
                var afterSetterResources = session.Resources();
                Check("reflection-point-light-values-no-cook", afterSetterResources.Created == beforeLightResources.Created && afterSetterResources.Live == beforeLightResources.Live
                    && afterSetterResources.AllocationBytes == beforeLightResources.AllocationBytes && cooker.CookCount == cooks,
                    "Light setter reuses native resources; Created=" + beforeLightResources.Created + "->" + afterSetterResources.Created + "; Cook=" + cooks + "->" + cooker.CookCount + ".");
                session.ResetTemporalHistory("reflection-light-cut");
                scene = fixture.Frame(7, sceneShift: new(.04f, 0, 0)); _ = session.Capture(scene.ToForwardFrameInput()); var lit = ReflectionPointRead(session, r);
                var afterLightResources = session.Resources(); var afterLightHistory = session.InspectColorHistory();
                Check("reflection-point-light-change-cold", afterLightHistory.All(h => h.Frames == 1 && h.Generation > before[0].Generation && h.ResetReason == "reflection-light-cut")
                    && lit.Filtered.SequenceEqual(lit.Resolved) && afterLightResources.Live == beforeLightResources.Live && afterLightResources.AllocationBytes == beforeLightResources.AllocationBytes && cooker.CookCount == cooks,
                    "An explicit light cut resets incident History; temporary reset seed is recovered. Created=" + beforeLightResources.Created + "->" + afterLightResources.Created
                    + "; Live=" + beforeLightResources.Live + "->" + afterLightResources.Live + "; Allocation=" + beforeLightResources.AllocationBytes + "->" + afterLightResources.AllocationBytes
                    + "; Cook=" + cooks + "->" + cooker.CookCount + "; History=" + string.Join(",", afterLightHistory.Select(h => h.Id + ":" + h.Frames + "/" + h.Generation + "/" + h.ResetReason)));
                scene = fixture.Frame(8, sceneShift: new(.04f, 0, 0)); _ = session.Capture(scene.ToForwardFrameInput());
                before = session.InspectColorHistory(); var history = before.ToDictionary(h => h.Id, h => session.ReadColorHistory(h.Id)); var motion = session.InspectRenderMotion()!;
                job.SetDeferredLighting(session, session.Revision, light); session.SetParameters(session.Revision, r.Reflection.Passes["resolved"].Id, r.Reflection.WithTemporalPointSettings(1.5f, .002f));
                Check("reflection-point-identical-values-warm", history.All(p => session.ReadColorHistory(p.Key).SequenceEqual(p.Value)) && session.InspectColorHistory().Select(h => (h.Frames, h.Generation, h.ReadBuffer)).SequenceEqual(before.Select(h => (h.Frames, h.Generation, h.ReadBuffer)))
                    && session.InspectRenderMotion()!.Frames == motion.Frames, "Identical Light/point values retain warm History bytes and state.");
                scene = fixture.Frame(9, sceneShift: new(.04f, 0, 0)); _ = session.Capture(scene.ToForwardFrameInput());
                Check("reflection-point-identical-next-warm", session.InspectColorHistory().All(h => h.Generation == before[0].Generation && h.Frames == before[0].Frames + 1)
                    && session.InspectRenderMotion() is { ReprojectionValid: true }
                    && session.ReadPipelineTensor(r.Decision.ResourceId).Where((_, i) => i % 4 == 2).Any(v => v == 1), "The next frame after identical values continues the warm sequence and admits point history.");
                before = session.InspectColorHistory(); history = before.ToDictionary(h => h.Id, h => session.ReadColorHistory(h.Id)); motion = session.InspectRenderMotion()!;
                long revision = session.Revision; var rejected = job.TryApply(session, revision, scene, "world", settings, effects, c => ReflectionTemporalCompose(c, asset, new(), invalidOutput: true), RenderTargetProfile.WindowsDeferred); LightingResidualTeardowns(rejected, report);
                Check("reflection-point-failed-candidate-warm", !rejected.Applied && rejected.Diagnostics.Any(d => d.Code.StartsWith("DEFERRED_OUTPUT_NONFINITE_RESULT", StringComparison.Ordinal)) && session.Revision == revision
                    && history.All(p => session.ReadColorHistory(p.Key).SequenceEqual(p.Value)) && session.InspectColorHistory().Select(h => (h.Frames, h.Generation, h.ReadBuffer)).SequenceEqual(before.Select(h => (h.Frames, h.Generation, h.ReadBuffer)))
                    && session.InspectRenderMotion()!.Frames == motion.Frames, "Invalid unused output rejects one complete candidate without altering accepted warm History or Motion.");
                GgxReject("reflection-point-settings-range", "SCREEN_TEMPORAL_POINT_SETTINGS", () => r.Reflection.WithTemporalPointSettings(0, .002f));
                GgxReject("reflection-point-settings-nonfinite", "SCREEN_TEMPORAL_POINT_SETTINGS", () => r.Reflection.WithTemporalPointSettings(float.NaN, .002f));
                session.ResetTemporalHistory("owned-cold-reference"); var cold = session.Capture(scene.ToForwardFrameInput()); var saved = job.SaveCurrent(session); savedBytes = saved.Length; File.WriteAllBytes(Path.Combine(output, "point.dpv"), saved);
                using (var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try { Check("reflection-point-owned-cold", restored.CaptureComposition(scene, "world").ColorRgba.AsSpan().SequenceEqual(cold.ColorRgba) && restored.InspectColorHistory().All(h => h.Frames == 1), "Owned recipe restores current Material/Light/point values; derived History starts cold."); }
                    finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
                }
                Check("reflection-point-four-history", session.InspectColorHistory().Length == 4 && r.Reflection.Histories!.ReflectedPoint is not null && r.Reflection.Histories.ReflectedSource is null, "Existing shared hit record is stored in the fourth History, with no extra current point producer.");
                for (int i = 0; i < 6; i++) { var watch = Stopwatch.StartNew(); _ = session.Draw(fixture.Frame(10 + i, sceneShift: new(.04f, 0, 0)).ToForwardFrameInput()); watch.Stop(); if (i >= 2) wall.Add(watch.Elapsed.TotalMilliseconds); }
                Check("reflection-point-normal-transfer-zero", session.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Normal drawing transfers no image/diagnostic pixels.");
                var warm = session.Capture(fixture.Frame(16, sceneShift: new(.04f, 0, 0)).ToForwardFrameInput()); timings.Add(warm.PassTimings); peak = session.Resources().PeakAllocationBytes;
                report.Status = report.GpuStatus = "passed";
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("reflection-point-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Accepted, failed candidate and owned cold resources are reclaimed.");
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        using (var stream = File.Create(Path.Combine(output, "summary.json"))) using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteString("status", report.Status); json.WriteString("scope", "256x144 mixed-material Room; GGX8 plus central reflected-point Temporal, persistent rigid registration, Material/Light changes. Diagnostic incident radiance only; central point validation does not certify every GGX tap, deformation, visibility or arbitrary time-varying Shader radiance.");
            json.WriteNumber("ownedDpvBytes", savedBytes); json.WriteNumber("peakNativeBytes", peak); json.WriteStartArray("transitions"); foreach (var metric in metrics) ReflectionPointWriteMetric(json, metric); json.WriteEndArray();
            WriteNumbers(json, "normalDrawWallMs", wall); WriteGpu(json, "warmCapturePostGpu", timings); WriteGpu(json, "warmFilterTemporalGpu", timings.Select(t => t.Where(p => p.PassId is "user-point-filtered" or "user-point-resolved").ToArray()).ToList());
            json.WriteString("timingScope", "Two warm + four normal small Draw wall frames and one requested warm Capture Post GPU sample; source GPU, 1080p Present, long-term 60FPS and other targets are separate."); json.WriteEndObject();
        }
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static void ReflectionPointWriteMetric(Utf8JsonWriter json, Dictionary<string, object> metric)
    {
        json.WriteStartObject();
        foreach (var value in metric) switch (value.Value)
        {
            case string text: json.WriteString(value.Key, text); break;
            case int integer: json.WriteNumber(value.Key, integer); break;
            case double number: json.WriteNumber(value.Key, number); break;
            default: throw new RenderContractException("VERIFY_reflection-point-metric-type");
        }
        json.WriteEndObject();
    }
}
