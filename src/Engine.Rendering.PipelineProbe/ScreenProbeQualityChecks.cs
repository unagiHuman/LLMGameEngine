using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly string[] ReflectionQualityModes = ["legacy", "projected", "filtered", "temporal"];
    private sealed class ReflectionQualityRecipe
    {
        public ScreenReflectionCompositionPlan Plan = null!;
        public RenderColor Legacy = null!;
        public Dictionary<string, RenderColor> Composites = new(StringComparer.Ordinal);
    }
    private static RenderColor ReflectionQualityCompose(RenderAuthoringComposer c, StaticSpecularProbe probe, ReflectionQualityRecipe recipe)
    {
        // Four comparison outputs share one completed frame; this is an explicit diagnostic capacity choice.
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        c.Material("mirror", HybridSurface(true)); c.Material("room", HybridSurface(false));
        var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var lg = lighting.Graph;
        lg.RegisterNative(new("qualityMirrorLighting", ShaderValueType.Bool, ShaderSemantic.None,
            [new("id", ShaderValueType.Float2), new("coverage", ShaderValueType.Float)], "id.x==1&&id.y==32769&&coverage>0.5", [ShaderStage.Compute], []));
        var reflection = lg.Select(lg.Call<ShaderBool>("qualityMirrorLighting", null, ShaderValue.From(lighting.Pixel.Identity), ShaderValue.From(lighting.Pixel.Coverage)),
            MaterialSpecularProbe.Radiance(lighting, lighting.Surface, [probe]), lg.Constant(Vector3.Zero, ShaderSemantic.LinearColor));
        var source = c.Deferred("geometry", "world", "view", lighting.BuildRadiance("qualityLighting", reflection), 64L * 1024 * 1024);
        recipe.Plan = ScreenReflectionAuthoring.Build(c, source, "quality", new ScreenReflectionOptions(64L * 1024 * 1024)
        // Preserve the original source-ID fixture and its frozen sharing-cost baseline; point motion has a separate fixture.
        { GuideStorage = ScreenSurfaceGuideStorage.Buffer, Steps = 32, RefinementSteps = 4, ValidateReflectedPoint = false });
        var legacy = new RenderShaderBuilder(); var old = HybridTrace(legacy, source);
        recipe.Legacy = c.Color("quality-legacy", source.Color, legacy.Build("qualityLegacy", TemporalScreenSpaceEffects.ReflectionRecord(legacy.Graph, old)));
        foreach (var (name, signal) in new[] { ("legacy", recipe.Legacy), ("projected", recipe.Plan.Raw), ("filtered", recipe.Plan.Filtered), ("temporal", recipe.Plan.Resolved) })
        {
            var b = new RenderShaderBuilder(); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
            var original = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
            var record = g.Sample(b.Color("reflection", signal, TextureFilter.Nearest), uv, g.Constant(0f));
            var id = RenderMotionShader.SurfaceIdentity(g, b.Motion("identity", source.Motion), uv);
            var depth = g.SampleDepth(b.Depth("depth", source.Depth), uv);
            g.RegisterNative(new("qualityMirror", ShaderValueType.Bool, ShaderSemantic.None,
                [new("id", ShaderValueType.Float4), new("depth", ShaderValueType.Float)], "id.x==1&&id.y==32769&&id.w==1&&depth>=0&&depth<1", [ShaderStage.Compute], []));
            g.RegisterNative(new("qualityAlpha", ShaderValueType.Float, ShaderSemantic.None,
                [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "color.w", [ShaderStage.Compute], []));
            var mask = g.Call<ShaderBool>("qualityMirror", null, ShaderValue.From(id), ShaderValue.From(depth));
            var normal = g.Select(mask, g.SampleNormal(b.NormalBuffer("normal", source.Normal), uv), g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
            var position = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, uv), g.Select(mask, depth, g.Constant(0f))).WorldPosition;
            var response = ScreenReflectionComposition.SpecularWeight(g, new(g.Constant(Vector4.One, ShaderSemantic.LinearColor), g.Constant(1f), g.Constant(.1f),
                g.Constant(Vector3.Zero, ShaderSemantic.LinearColor), normal), g.Scale(RenderViewShader.IncidentDirection(g, position), g.Constant(-1f)));
            var confidence = g.Call<ShaderFloat>("qualityAlpha", null, ShaderValue.From(record));
            var ssr = new ShaderScreenReflection(g.Rgb(record), g.Less(g.Constant(0f), confidence), confidence, g.Constant(Vector2.Zero), g.Constant(0f));
            var blend = ScreenReflectionComposition.BlendShaded(g, ssr, g.Multiply(ssr.Radiance, response), g.Rgb(original), confidence);
            recipe.Composites.Add(name, c.Color("quality-composite-" + name, source.Color, b.Build("qualityComposite", g.Compose(g.Select(mask, blend.Radiance, g.Rgb(original)),
                g.Call<ShaderFloat>("qualityAlpha", null, ShaderValue.From(original))))));
        }
        return recipe.Composites["temporal"];
    }
    private static ForwardFrameInput ReflectionQualityFrame(string hash, int tick, int camera = 0, bool jitter = false, bool cut = false, bool replaceSource = false)
    {
        var input = HybridScene(hash, camera).ToForwardFrameInput();
        var view = jitter ? CameraJitter.ApplyPixels(input.Scene.Camera, CameraJitter.Halton8(tick), HybridWidth, HybridHeight) : input.Scene.Camera;
        // This fixture represents persistent Scene instances; rebuilding descriptions does not re-register objects.
        var instances = input.Scene.Instances.Select(i => i with { MotionIdentity = "quality-room:" + i.SourceEntityId + (replaceSource && i.ObjectId == 9 ? ":new-registration" : "") }).ToArray();
        return input with { Binding = input.Binding with { Tick = tick }, Scene = input.Scene with { Camera = view, Instances = instances }, TemporalResetReason = cut ? "camera-cut" : null };
    }
    private static int ScreenProbeQualityRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++) if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders" or "--probe") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 4) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var views = new List<Dictionary<string, object>>(); var transitions = new List<Dictionary<string, object>>(); var timings = new List<ForwardPassTiming[]>(); double wall = 0; long peak = 0; int savedBytes = 0;
        try
        {
            ProjectedReflectionCpu();
            var asset = StaticProbeAsset.Load(File.ReadAllBytes(options["--probe"])); var probe = asset.SpecularProbe ?? throw new RenderContractException("PROBE_ASSET_KIND");
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker);
            string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(HybridWidth, HybridHeight, HybridWidth, HybridHeight);
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo; var recipe = new ReflectionQualityRecipe();
                var applied = job.TryApply(session, session.Revision, HybridScene(report.BuildHash, 0), "world", settings, effects, c => ReflectionQualityCompose(c, probe, recipe), RenderTargetProfile.WindowsDeferred);
                if (applied.Application?.CandidateTeardown is { } rejected) report.Teardowns.Add(rejected);
                Check("reflection-quality-public-compose", applied.Applied, applied.Diagnostics.FirstOrDefault() is { } d ? d.Code + ": " + d.Message : "Public projected trace, filter, four Histories and Probe replacement.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                session.ResetTemporalHistory("quality-start");
                float[] Tensor(RenderColor color) => session.ReadPipelineTensor(color.ResourceId);
                float[] Buffer(RenderStorageBuffer buffer) => session.ReadPipelineTensor(buffer.ResourceId);
                float[][] Signals() => [Tensor(recipe.Legacy), Tensor(recipe.Plan.Raw), Tensor(recipe.Plan.Filtered), Tensor(recipe.Plan.Resolved)];
                float[][]? previousSignals = null; float[]? previousGuide = null, previousIds = null, previousSources = null; ForwardCamera? previousCamera = null;
                for (int tick = 0; tick < 8; tick++)
                {
                    var input = ReflectionQualityFrame(report.BuildHash, tick, jitter: true); var capture = session.Capture(input); timings.Add(capture.PassTimings);
                    var signals = Signals(); var guide = Buffer(recipe.Plan.Guide); var ids = Buffer(recipe.Plan.Identity); var sources = Buffer(recipe.Plan.ReflectedSource!);
                    Check("reflection-current-miss-" + tick, Enumerable.Range(0, signals[1].Length / 4).Where(i => signals[1][i * 4 + 3] == 0)
                        .All(i => signals[2].AsSpan(i * 4, 4).SequenceEqual(new float[4]) && signals[3].AsSpan(i * 4, 4).SequenceEqual(new float[4])), "Filter and Temporal preserve current misses for immediate Probe fallback.");
                    if (tick == 0) Check("reflection-cold-current", signals[2].AsSpan().SequenceEqual(signals[3]), "First frame resolves without history.");
                    if (previousSignals is not null) transitions.Add(ReflectionJitterMetric(tick, input.Scene.Camera, previousCamera!, guide, previousGuide!, ids, previousIds!, sources, previousSources!, signals, previousSignals));
                    if (tick == 7) RecordView(0, input, capture, signals, guide, ids);
                    previousSignals = signals; previousGuide = guide; previousIds = ids; previousSources = sources; previousCamera = input.Scene.Camera;
                }
                Check("reflection-temporal-effective", transitions.Any(t => (int)t["temporalChangedPixels"] > 0) && session.InspectRenderMotion() is { MatchedObjects: 9 }, "Persistent Scene registration permits real History use and changes the resolved signal.");
                var moving = ReflectionQualityFrame(report.BuildHash, 8, jitter: false) with { Scene = ReflectionQualityFrame(report.BuildHash, 8).Scene with { Camera = ReflectionMovedCamera() } };
                var movedCapture = session.Capture(moving); Check("reflection-camera-move-history", session.InspectRenderMotion() is { ReprojectionValid: true } && session.InspectColorHistory().All(h => h.Frames == 9), "Small Camera move keeps one coherent completed History sequence.");
                var replaced = ReflectionQualityFrame(report.BuildHash, 9, replaceSource: true); _ = session.Capture(replaced);
                var afterSources = Buffer(recipe.Plan.ReflectedSource!); var filtered = Tensor(recipe.Plan.Filtered); var resolved = Tensor(recipe.Plan.Resolved);
                int replacedHits = 0; double replacementDifference = 0;
                for (int i = 0; i < afterSources.Length; i += 4) if (afterSources[i] == 9 && afterSources[i + 1] == 0 && afterSources[i + 3] == 1)
                { replacedHits++; CheckMotion(); for (int j = 0; j < 4; j++) replacementDifference = Math.Max(replacementDifference, Math.Abs(filtered[i + j] - resolved[i + j])); void CheckMotion() { if (afterSources[i + 2] != 0) throw new RenderContractException("VERIFY_reflection-source-registration-motion"); } }
                Check("reflection-source-registration-rejects-history", replacedHits > 0 && replacementDifference < .00001, "Same uint ObjectId with new source registration: " + replacedHits + " hit pixels use current signal. max=" + replacementDifference);
                var cut = ReflectionQualityFrame(report.BuildHash, 10, 1, cut: true); var cutCapture = session.Capture(cut); var cutSignals = Signals();
                Check("reflection-cut-cold", session.InspectColorHistory().All(h => h.Frames == 1) && cutSignals[2].AsSpan().SequenceEqual(cutSignals[3]), "Explicit Camera cut resets all four Histories; no old reflected color.");
                RecordView(1, cut, cutCapture, cutSignals, Buffer(recipe.Plan.Guide), Buffer(recipe.Plan.Identity));
                var saved = job.SaveCurrent(session); savedBytes = saved.Length; File.WriteAllBytes(Path.Combine(output, "quality.dpv"), saved);
                using (var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try { var cold = restored.CapturePipeline(cut); Check("reflection-owned-cold", cold.ColorRgba.AsSpan().SequenceEqual(cutCapture.ColorRgba), "Owned products restore the current recipe; History starts cold."); }
                    finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
                }
                int cooks = cooker.CookCount; long created = session.Resources().Created; var pass = recipe.Plan.Passes["resolved"];
                session.SetParameters(session.Revision, pass.Id, pass.Definition.WithParameter(pass.Parameters["weight"], .6f));
                _ = session.Draw(ReflectionQualityFrame(report.BuildHash, 11, 1));
                Check("reflection-value-update-no-cook", cooks == cooker.CookCount && created == session.Resources().Created, "History weight changes through the public typed parameter; no Cook/native allocation.");
                var current = ReflectionQualityFrame(report.BuildHash, 12, 1); var old = session.Capture(current).ColorRgba; var revision = session.Revision;
                try { session.SetParameters(revision, pass.Id, pass.Definition.WithParameter(pass.Parameters["weight"], float.NaN)); throw new RenderContractException("VERIFY_reflection-invalid-parameter"); }
                catch (RenderContractException e) when (e.Code == "AUTHORING_PARAMETER_NONFINITE" || e.Code == "COLOR_PLAN_UNIFORM_VALUE") { }
                Check("reflection-invalid-value-keeps-old", session.Revision == revision && session.Capture(current).ColorRgba.AsSpan().SequenceEqual(old), "Invalid update preserves accepted revision and retained image.");
                for (int i = 0; i < 10; i++) { var watch = Stopwatch.StartNew(); _ = session.Draw(ReflectionQualityFrame(report.BuildHash, 13 + i, 1)); watch.Stop(); if (i >= 2) wall += watch.Elapsed.TotalMilliseconds; }
                Check("reflection-normal-readback-zero", session.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Normal Draw transfers no images or diagnostics."); peak = session.Resources().PeakAllocationBytes;
                Check("reflection-four-history-budget", session.InspectColorHistory().Length == 4, "Guide, receiver ID, reflection and source ID use the unchanged four-History limit.");
                report.Status = "passed"; report.GpuStatus = "passed";
                void RecordView(int camera, ForwardFrameInput frame, PipelineFrameCapture capture, float[][] signals, float[] guide, float[] ids)
                {
                    var composites = ReflectionQualityModes.Select(m => Tensor(recipe.Composites[m])).ToArray();
                    var metric = ReflectionQualityMetric(camera, frame.Scene, composites, signals, guide, ids, Buffer(recipe.Plan.ReflectedSource!)); views.Add(metric);
                    for (int mode = 0; mode < ReflectionQualityModes.Length; mode++)
                    {
                        // Explicit diagnostic preview of the actual GPU HDR tensor; normal display uses GPU Tone/Present.
                        var tone = RenderPipelineReference.ToneColor(composites[mode], HybridWidth, HybridHeight, settings);
                        var pixels = tone.Select(v => (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255)).ToArray();
                        PngCapture.Write(Path.Combine(output, ReflectionQualityModes[mode] + "-c" + camera + ".png"), pixels, HybridWidth, HybridHeight);
                    }
                    PngCapture.Write(Path.Combine(output, "gpu-final-c" + camera + ".png"), capture.ColorRgba, HybridWidth, HybridHeight);
                }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("reflection-resources", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "All observed accepted/restored renderers recovered.");
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        using (var file = File.Create(Path.Combine(output, "summary.json")))
        using (var json = new Utf8JsonWriter(file, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteString("status", report.Status); json.WriteString("scope", "One emissive Room; reflection-only metal floor, 256x144; projected32/refine4, bilateral3x3, receiver/source identity Temporal. Frozen SPB source provenance is not re-certified. No GGX screen convolution or reflected-point Motion.");
            json.WriteNumber("savedDpvBytes", savedBytes); json.WriteNumber("peakNativeBytes", peak); json.WriteNumber("meanNormalDrawWallMilliseconds", wall / 8);
            json.WriteString("previewScope", "Mode PNGs are CPU Tone previews of actual GPU HDR intermediate tensors; gpu-final PNGs are actual final GPU Capture.");
            json.WriteStartArray("views"); foreach (var v in views) WriteMetric(json, v); json.WriteEndArray();
            json.WriteStartArray("jitterTransitions"); foreach (var v in transitions) WriteMetric(json, v); json.WriteEndArray();
            json.WriteStartArray("captureGpuPasses"); foreach (var t in timings) { json.WriteStartArray(); foreach (var p in t) { json.WriteStartObject(); json.WriteString("pass", p.PassId); if (p.GpuMilliseconds is { } ms) json.WriteNumber("gpuMs", ms); else json.WriteNull("gpuMs"); json.WriteEndObject(); } json.WriteEndArray(); } json.WriteEndArray();
            json.WriteString("timingScope", "Capture Post queries include readback and exclude Deferred source stages. Normal Draw wall includes all stages; no physical Present/1080p certification."); json.WriteEndObject();
        }
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static ForwardCamera ReflectionMovedCamera()
    {
        var eye = HybridCamera(0).Eye + new Vector3(.035f, 0, 0); var projection = Matrix4x4.CreatePerspectiveFieldOfView(1.05f, 16f / 9, .1f, 20); projection.M22 = -projection.M22;
        return HybridCamera(0) with { Eye = eye, ViewProjection = Matrix4x4.CreateLookAt(eye, new(0, .6f, -.8f), Vector3.UnitY) * projection };
    }
    private static Dictionary<string, object> ReflectionQualityMetric(int camera, ForwardScene scene, float[][] composites, float[][] signals, float[] guide, float[] ids, float[] sources)
    {
        var sums = new double[4]; int queries = 0, hits = 0; var hitCounts = new int[4]; var visibleHits = 0; var hiddenHits = 0; var outsideHits = 0;
        int projectedFalseHit = 0, projectedWrongSource = 0, projectedCorrectSource = 0, projectedVisibleMiss = 0;
        Matrix4x4.Invert(scene.Camera.ViewProjection, out var inverse);
        for (int y = 0; y < HybridHeight; y++) for (int x = 0; x < HybridWidth; x++)
        {
            int i = (y * HybridWidth + x) * 4; if (ids[i] != 1 || ids[i + 1] != 32769 || ids[i + 3] != 1) continue;
            for (int m = 0; m < 4; m++) if (signals[m][i + 3] > 0) hitCounts[m]++;
            if (x % 24 != 12 || y % 20 != 10) continue; queries++;
            var projected = Vector4.Transform(new Vector4(2f * (x + .5f) / HybridWidth - 1, 2f * (y + .5f) / HybridHeight - 1, guide[i], 1), inverse); var position = new Vector3(projected.X, projected.Y, projected.Z) / projected.W;
            var ray = Vector3.Reflect(Vector3.Normalize(position - scene.Camera.Eye), Vector3.UnitY); var actual = HybridTriangleHit(scene, position + Vector3.UnitY * .06f, ray, true);
            if (actual is null) { if (sources[i + 3] == 1) projectedFalseHit++; continue; } hits++;
            var target = actual.Value; var clip = Vector4.Transform(new Vector4(target.Position, 1), scene.Camera.ViewProjection); var uv = new Vector2(clip.X, clip.Y) / clip.W * .5f + new Vector2(.5f);
            var visible = HybridTriangleHit(scene, scene.Camera.Eye, Vector3.Normalize(target.Position - scene.Camera.Eye), false);
            if (clip.W <= 0 || uv.X < 0 || uv.X > 1 || uv.Y < 0 || uv.Y > 1) outsideHits++; else if (visible is null || visible.Value.Id != target.Id || Vector3.Distance(visible.Value.Position, target.Position) >= .04f) hiddenHits++; else { visibleHits++; if (sources[i + 3] == 0) projectedVisibleMiss++; }
            if (sources[i + 3] == 1) { if (sources[i] == (target.Id & 65535) && sources[i + 1] == (target.Id >> 16)) projectedCorrectSource++; else projectedWrongSource++; }
            var oracle = target.Color * .945f; // Existing white-metal analytic fit at roughness .1: r.x+r.y = 1-.55*rough.
            for (int m = 0; m < 4; m++) sums[m] += (Math.Abs(composites[m][i] - oracle.X) + Math.Abs(composites[m][i + 1] - oracle.Y) + Math.Abs(composites[m][i + 2] - oracle.Z)) / 3;
        }
        var result = new Dictionary<string, object> { ["camera"] = camera, ["queries"] = queries, ["referenceHits"] = hits, ["visibleHits"] = visibleHits, ["hiddenHits"] = hiddenHits, ["offscreenHits"] = outsideHits,
            ["projectedFalseHitOnPhysicalMiss"] = projectedFalseHit, ["projectedWrongSourceHit"] = projectedWrongSource, ["projectedCorrectSourceHit"] = projectedCorrectSource, ["projectedVisibleMiss"] = projectedVisibleMiss };
        for (int m = 0; m < 4; m++) { result[ReflectionQualityModes[m] + "HitPixels"] = hitCounts[m]; result[ReflectionQualityModes[m] + "ReferenceMae"] = sums[m] / Math.Max(1, hits); }
        return result;
    }
    private static Dictionary<string, object> ReflectionJitterMetric(int tick, ForwardCamera camera, ForwardCamera previousCamera,
        float[] guide, float[] oldGuide, float[] ids, float[] oldIds, float[] sources, float[] oldSources, float[][] signals, float[][] oldSignals)
    {
        var sum = new double[4]; int samples = 0; Matrix4x4.Invert(camera.ViewProjection, out var inverse);
        for (int y = 3; y < HybridHeight - 3; y += 2) for (int x = 3; x < HybridWidth - 3; x += 2)
        {
            int i = (y * HybridWidth + x) * 4; if (ids[i] != 1 || ids[i + 1] != 32769 || sources[i + 3] != 1) continue;
            var p = Vector4.Transform(new Vector4(2f * (x + .5f) / HybridWidth - 1, 2f * (y + .5f) / HybridHeight - 1, guide[i], 1), inverse); p /= p.W;
            var old = Vector4.Transform(p, previousCamera.ViewProjection); if (old.W <= 0) continue; var uv = new Vector2(old.X, old.Y) / old.W * .5f + new Vector2(.5f);
            if (uv.X < 0 || uv.X >= 1 || uv.Y < 0 || uv.Y >= 1) continue; int j = ((int)(uv.Y * HybridHeight) * HybridWidth + (int)(uv.X * HybridWidth)) * 4;
            if (ids[i] != oldIds[j] || ids[i + 1] != oldIds[j + 1] || oldIds[j + 3] != 1 || sources[i] != oldSources[j] || sources[i + 1] != oldSources[j + 1] || oldSources[j + 3] != 1) continue;
            samples++; for (int m = 0; m < 4; m++) for (int c = 0; c < 3; c++) sum[m] += Math.Abs(signals[m][i + c] * signals[m][i + 3] - oldSignals[m][j + c] * oldSignals[m][j + 3]) / 3;
        }
        int changed = Enumerable.Range(0, signals[2].Length / 4).Count(i => !signals[2].AsSpan(i * 4, 4).SequenceEqual(signals[3].AsSpan(i * 4, 4)));
        int validSources = Enumerable.Range(0, sources.Length / 4).Count(i => sources[i * 4 + 3] == 1 && sources[i * 4 + 2] == 1);
        var result = new Dictionary<string, object> { ["tick"] = tick, ["sameSourceReceiverSamples"] = samples, ["temporalChangedPixels"] = changed, ["sourceMotionValidHits"] = validSources };
        for (int m = 0; m < 4; m++) result[ReflectionQualityModes[m] + "ReprojectedChange"] = sum[m] / Math.Max(1, samples); return result;
    }
    private static void WriteMetric(Utf8JsonWriter json, Dictionary<string, object> metric)
    { json.WriteStartObject(); foreach (var (key, value) in metric) { if (value is int i) json.WriteNumber(key, i); else if (value is double d) json.WriteNumber(key, d); } json.WriteEndObject(); }
}
