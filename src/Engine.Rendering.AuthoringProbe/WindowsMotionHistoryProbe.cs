using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Showcase.CommonRendering;

namespace Engine.Rendering.AuthoringProbe;

/// <summary>Focused normal Vulkan draws with scoped View color History and independent Shared numerical state.</summary>
internal static class WindowsMotionHistoryProbe
{
    private enum Reset { None, View, All }
    public static int Run(Dictionary<string, string> options)
    {
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var checks = new List<(string Name, bool Passed)>(); var observations = new List<Observation>(); var teardowns = new List<ForwardNativeResources>();
        var wall = new List<double>(); var gpu = new List<double>(); string? failure = null, adapter = null, sceneHash = null, planHash = null;
        int cooks = 0, cacheHits = 0, compilerStarts = 0; long peakBytes = 0;
        void Check(string name, bool passed) { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException(name); }
        try
        {
            var source = MotionHistoryRecipe.BuildScene(); var authored = MotionHistoryRecipe.BuildPlan();
            var document = RenderSceneDocumentJson.Load(options["--scene-json"]);
            var plan = options.TryGetValue("--plan-json", out var planPath) ? RenderAuthoringPlanJson.Load(planPath) : RenderAuthoringPlanJson.Parse(authored.CanonicalJson);
            sceneHash = document.Sha256; planHash = plan.Sha256;
            File.WriteAllText(Path.Combine(output, "original-source-scene.json"), source.CanonicalJson); File.WriteAllText(Path.Combine(output, "original-source-plan.json"), authored.CanonicalJson);
            Check("windows-motion-history-csharp-json-source-exact", source.CanonicalJson == document.CanonicalJson && authored.CanonicalJson == plan.CanonicalJson);
            Check("windows-motion-history-common-source-precheck", plan.UsesMotion && plan.InspectHistories().Length == 2 && document.Check(plan, "windows").CanExecute);
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var build = new RenderAuthoringJob(cooker).Build(plan);
            if (!build.Succeeded) throw new InvalidOperationException(string.Join(';', build.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var defaultMaterial = cooker.CookMaterial(MaterialShaderAuthoring.Fragment(), MaterialShaderAuthoring.Vertex()).Package;
            cooks = cooker.CookCount; cacheHits = cooker.CacheHits; compilerStarts = cooker.CompilerStarts;
            string shaders = Path.GetFullPath(options["--shaders"]);
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
                Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json")) { MaterialPackage = defaultMaterial };
            var settings = new RenderPipelineSettings(121, 81, 121, 81); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = build.RequirePlan() };
            var initial = new ForwardFrameInput(MotionHistoryRecipe.Binding(plan), document.ToForwardScene(), "Desktop", false, false, []);
            using var renderer = new ForwardRenderer(paths, settings, effects);
            try
            {
                adapter = renderer.DeviceInfo.Name;
                Check("windows-motion-history-new-owner-cold", renderer.InspectColorHistory().All(h => h.Generation == 1 && h.Frames == 0 && !h.Valid && h.ResetReason == "created"));
                float[] expectedHistory = Initial(settings.RenderWidth, settings.RenderHeight); float expectedCounter = 3;
                long viewGeneration = 1, counterGeneration = 1, viewFrames = 0, counterFrames = 0; string viewReason = "created", counterReason = "created";
                void Execute(string name, ForwardFrameInput current, float clock, float step, Reset reset = Reset.None, string reason = "created")
                {
                    renderer.SetColorUniforms("user-" + MotionHistoryRecipe.ResolvePass, new Dictionary<string, float[]> { [MotionHistoryRecipe.ClockUniform] = [clock], [MotionHistoryRecipe.RejectUniform] = [0] });
                    renderer.SetColorUniforms("user-" + MotionHistoryRecipe.CounterPass, new Dictionary<string, float[]> { [MotionHistoryRecipe.StepUniform] = [step] });
                    if (reset != Reset.None) { expectedHistory = Initial(settings.RenderWidth, settings.RenderHeight); viewGeneration++; viewFrames = 0; viewReason = reason; }
                    if (reset == Reset.All) { expectedCounter = 3; counterGeneration++; counterFrames = 0; counterReason = reason; }
                    expectedCounter += step; viewFrames++; counterFrames++;
                    var observation = Observe(renderer, current, settings, expectedHistory, expectedCounter, clock, output, name, out var nextHistory); observations.Add(observation);
                    Check("windows-motion-history-" + name + "-all-pixel-nearest-and-resolve-oracle", observation.MaximumAbsoluteError <= 2e-5 && observation.ExactHistoryStore && observation.Counter == expectedCounter);
                    var histories = renderer.InspectColorHistory(); var view = histories.Single(h => h.Id == MotionHistoryRecipe.ViewHistory); var numeric = histories.Single(h => h.Id == MotionHistoryRecipe.CounterHistory);
                    Check("windows-motion-history-" + name + "-scoped-generation-and-frames", view.Valid && numeric.Valid && view.Generation == viewGeneration && numeric.Generation == counterGeneration
                        && view.Frames == viewFrames && numeric.Frames == counterFrames && view.ResetReason == viewReason && numeric.ResetReason == counterReason);
                    if (reset != Reset.None || name == "cold") Check("windows-motion-history-" + name + "-initial-view-read-and-motion-cut", observation.ValidMotionPixels == 0 && renderer.InspectRenderMotion()?.ReprojectionValid == false);
                    expectedHistory = nextHistory; peakBytes = Math.Max(peakBytes, renderer.Resources().PeakAllocationBytes);
                }
                Execute("cold", initial, 0, 1);
                var stationary = initial with { Binding = initial.Binding with { Tick = 1 } }; Execute("stationary", stationary, 1, 1);
                Check("windows-motion-history-stationary-reads-prior-success", observations[^1].ValidMotionPixels > 0 && observations[^1].SampledPixelsDifferingFromInitial > 0);
                var moved = stationary with { Binding = stationary.Binding with { Tick = 2 }, Scene = MotionHistoryRecipe.MovedScene(stationary.Scene) }; Execute("camera-rigid-moved", moved, 2, 1);
                Check("windows-motion-history-moved-reprojects-prior-color", observations[^1].ValidMotionPixels > 0 && observations[^1].SampledPixelsDifferingFromInitial > 0);
                var cut = moved with { Binding = moved.Binding with { Tick = 3 }, TemporalResetReason = "camera-cut" }; Execute("camera-cut", cut, 3, 1, Reset.View, "camera-cut");
                var afterCut = cut with { Binding = cut.Binding with { Tick = 4 }, TemporalResetReason = null }; Execute("cut-recovery", afterCut, 4, 1);
                var materials = afterCut.Scene.Materials.ToArray(); materials[0] = materials[0] with { BaseColorLinear = new(.8f, .45f, .25f, 1) };
                var appearance = afterCut with { Binding = afterCut.Binding with { Tick = 5 }, Scene = afterCut.Scene with { Materials = materials } }; Execute("appearance", appearance, 5, 1, Reset.View, "appearance-change");
                var numericInput = appearance with { Binding = appearance.Binding with { Tick = 6 } }; Execute("numeric-input-and-clock-update", numericInput, 6, 2);
                Check("windows-motion-history-numeric-input-and-clock-preserve-both-scopes", observations[^1].ValidMotionPixels > 0 && observations[^1].Counter == 11);
                var projected = numericInput with { Binding = numericInput.Binding with { Tick = 7 }, Scene = numericInput.Scene with { Camera = ForwardCamera.Create(new(0, 0, 4), Vector3.Zero, new(0, 0, 4), Vector3.Zero) with { LightIntensity = 0, Ambient = 1, Exposure = 1 } } };
                Execute("projection-mode", projected, 7, 2, Reset.View, "projection-mode-change");
                var projectedWarm = projected with { Binding = projected.Binding with { Tick = 8 } }; Execute("projection-recovery", projectedWarm, 8, 2);
                var run = projectedWarm with { Binding = projectedWarm.Binding with { RunId = "motion-history-next-run", Tick = 9 } }; Execute("run", run, 9, 2, Reset.All, "run-change");
                var buildIdentity = run with { Binding = run.Binding with { BuildHash = new string('c', 64), Tick = 10 } }; Execute("build", buildIdentity, 10, 2, Reset.All, "render-identity-change");
                var assetIdentity = buildIdentity with { Binding = buildIdentity.Binding with { AssetHash = new string('d', 64), Tick = 11 } }; Execute("asset", assetIdentity, 11, 2, Reset.All, "render-identity-change");
                var renderEpoch = assetIdentity with { Binding = assetIdentity.Binding with { RenderEpoch = 2, Tick = 12 } }; Execute("render-epoch", renderEpoch, 12, 2, Reset.All, "render-identity-change");
                var simEpoch = renderEpoch with { Binding = renderEpoch.Binding with { SimEpoch = 2, Tick = 13 } }; Execute("sim-epoch", simEpoch, 13, 2, Reset.All, "simulation-discontinuity");
                var rewind = simEpoch with { Binding = simEpoch.Binding with { Tick = 2 } }; Execute("rewind", rewind, 14, 2, Reset.All, "simulation-discontinuity");
                var warm = rewind with { Binding = rewind.Binding with { Tick = 3 } }; Execute("rewind-recovery", warm, 15, 2);

                var oldResources = renderer.Resources(); var oldHistory = renderer.InspectColorHistory(); var oldMotion = renderer.InspectRenderMotion();
                Check("windows-motion-history-invalid-binding-keeps-old-success", Reject(renderer, warm with { Binding = warm.Binding with { StateSha256 = new string('0', 64) } }, "FRAME_STATE_HASH")
                    && Stable(oldResources, renderer.Resources()) && SameHistory(oldHistory, renderer.InspectColorHistory()) && SameMotion(oldMotion, renderer.InspectRenderMotion()));
                var invalidInstances = warm.Scene.Instances.ToArray(); invalidInstances[1] = invalidInstances[1] with { MotionIdentity = null };
                Check("windows-motion-history-invalid-incarnation-keeps-old-success", Reject(renderer, warm with { Scene = warm.Scene with { Instances = invalidInstances } }, "MOTION_IDENTITY_REQUIRED")
                    && Stable(oldResources, renderer.Resources()) && SameHistory(oldHistory, renderer.InspectColorHistory()) && SameMotion(oldMotion, renderer.InspectRenderMotion()));
                var recovered = warm with { Binding = warm.Binding with { Tick = 4 } }; Execute("cpu-reject-recovery", recovered, 16, 2);
                var epochAndCut = recovered with { Binding = recovered.Binding with { RenderEpoch = 3, Tick = 5 }, TemporalResetReason = "camera-cut" }; Execute("epoch-and-cut-priority", epochAndCut, 17, 2, Reset.All, "render-identity-change");
                var final = epochAndCut with { Binding = epochAndCut.Binding with { Tick = 6 }, TemporalResetReason = null }; Execute("epoch-cut-recovery", final, 18, 2);
                renderer.DrawPipeline(final); Check("windows-motion-history-normal-draw-image-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
                for (int i = 0; i < 4; i++) renderer.DrawPipeline(final with { Binding = final.Binding with { Tick = 7 + i } });
                for (int i = 0; i < 12; i++)
                {
                    long start = Stopwatch.GetTimestamp(); var capture = renderer.CapturePipeline(final with { Binding = final.Binding with { Tick = 11 + i } }); wall.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    var stages = capture.PassTimings.Where(p => p.PassId is not ("readback-pass" or "host-pass" or "diagnostic-copy-pass")).ToArray();
                    if (stages.Length > 0 && stages.All(p => p.GpuMilliseconds is not null)) gpu.Add(stages.Sum(p => p.GpuMilliseconds!.Value));
                }
                renderer.DrawPipeline(final with { Binding = final.Binding with { Tick = 23 } });
                Check("windows-motion-history-final-normal-draw-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
                Check("windows-motion-history-values-without-additional-cook", cooker.CookCount == cooks && cooker.CompilerStarts == compilerStarts);
            }
            finally { renderer.Dispose(); teardowns.Add(renderer.Resources()); }
            var resizedSettings = new RenderPipelineSettings(125, 83, 125, 83); using var resized = new ForwardRenderer(paths, resizedSettings, effects);
            try
            {
                var observation = Observe(resized, initial, resizedSettings, Initial(125, 83), 4, 0, output, "resize-new-owner-cold", out _); observations.Add(observation);
                Check("windows-motion-history-resized-new-owner-cold", observation.MaximumAbsoluteError <= 2e-5 && observation.ExactHistoryStore && observation.Counter == 4 && observation.ValidMotionPixels == 0
                    && resized.InspectColorHistory().All(h => h.Generation == 1 && h.Frames == 1 && h.Valid && h.ResetReason == "created"));
                resized.DrawPipeline(initial); Check("windows-motion-history-resized-normal-readback-zero", resized.LastReadbackObservation()?.HostMappedBytes == 0);
                peakBytes = Math.Max(peakBytes, resized.Resources().PeakAllocationBytes);
            }
            finally { resized.Dispose(); teardowns.Add(resized.Resources()); }
            Check("windows-motion-history-all-native-resources-reclaimed", teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed));
        }
        catch (Exception error) { failure = error.ToString(); }
        using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            w.WriteStartObject(); w.WriteString("status", failure is null ? "passed" : "failed"); w.WriteString("failure", failure); w.WriteString("adapter", adapter); w.WriteString("sceneSha256", sceneHash); w.WriteString("planSha256", planHash);
            w.WriteNumber("cookCount", cooks); w.WriteNumber("cacheHits", cacheHits); w.WriteNumber("compilerStarts", compilerStarts);
            w.WriteStartArray("checks"); foreach (var c in checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteStartArray("observations"); foreach (var o in observations)
            {
                w.WriteStartObject(); w.WriteString("name", o.Name); w.WriteNumber("width", o.Width); w.WriteNumber("height", o.Height); w.WriteNumber("counter", o.Counter); w.WriteNumber("validMotionPixels", o.ValidMotionPixels); w.WriteNumber("sampledPixelsDifferingFromInitial", o.SampledPixelsDifferingFromInitial); w.WriteNumber("maximumAbsoluteError", o.MaximumAbsoluteError); w.WriteBoolean("exactHistoryStore", o.ExactHistoryStore);
                w.WriteStartArray("histories"); foreach (var h in o.Histories) { w.WriteStartObject(); w.WriteString("id", h.Id); w.WriteNumber("generation", h.Generation); w.WriteNumber("frames", h.Frames); w.WriteBoolean("valid", h.Valid); w.WriteString("resetReason", h.ResetReason); w.WriteEndObject(); } w.WriteEndArray(); w.WriteEndObject();
            } w.WriteEndArray();
            w.WriteStartObject("measurement"); w.WriteNumber("warmFrames", 4); w.WriteNumber("measuredFrames", wall.Count); Numbers(w, "captureWallMilliseconds", wall); Numbers(w, "gpuStageMilliseconds", gpu);
            if (wall.Count > 0) { w.WriteNumber("captureWallMedianMilliseconds", Percentile(wall, .5)); w.WriteNumber("captureWallP95Milliseconds", Percentile(wall, .95)); }
            if (gpu.Count > 0) { w.WriteNumber("gpuStageMedianMilliseconds", Percentile(gpu, .5)); w.WriteNumber("gpuStageP95Milliseconds", Percentile(gpu, .95)); }
            w.WriteNumber("nativePeakAllocationBytes", peakBytes); w.WriteString("scope", "Short 121x81 capture. GPU stage sum excludes readback/diagnostic-copy/host, Present and compositor; capture wall includes map. No stable 60 FPS claim."); w.WriteEndObject();
            w.WriteStartArray("teardowns"); foreach (var t in teardowns) { w.WriteStartObject(); w.WriteNumber("created", t.Created); w.WriteNumber("destroyed", t.Destroyed); w.WriteNumber("live", t.Live); w.WriteNumber("allocationBytes", t.AllocationBytes); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "CoreCLR/Vulkan normal opaque CPU-mesh draws with Motion + View color History and Shared numerical History. Independent nearest/clamp History read and resolve arithmetic use the retained Motion coordinates and native extracted HDR. CPU preflight rejection preserves successful state. Windows ordinary post-GPU NaN rollback is not tested or guaranteed. Resize uses a new cold owner. No old suite, NativeAOT GPU, SDK, other target, deformed correspondence or full-root acceptance."); w.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray()); Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return failure is null ? 0 : 1;
    }
    private static Observation Observe(ForwardRenderer renderer, ForwardFrameInput input, RenderPipelineSettings settings, float[] previous, float counterExpected, float clock, string output, string name, out float[] expectedResolved)
    {
        var capture = renderer.CapturePipeline(input); var packed = renderer.ReadPipelineTensor(MotionHistoryRecipe.MotionResource); var sampled = renderer.ReadPipelineTensor(MotionHistoryRecipe.SampledResource);
        var resolved = renderer.ReadPipelineTensor(MotionHistoryRecipe.ResolvedResource); var extracted = renderer.ReadPipelineTensor("extracted"); var counter = renderer.ReadPipelineTensor(MotionHistoryRecipe.CounterResource);
        var viewHistory = renderer.ReadColorHistory(MotionHistoryRecipe.ViewHistory); var numericalHistory = renderer.ReadColorHistory(MotionHistoryRecipe.CounterHistory);
        int pixels = settings.RenderWidth * settings.RenderHeight;
        if (new[] { packed, sampled, resolved, extracted, viewHistory, previous }.Any(v => v.Length != pixels * 4 || v.Any(x => !float.IsFinite(x))) || counter.Length != 4 || numericalHistory.Length != 4 || counter.Any(x => !float.IsFinite(x))) throw new InvalidOperationException("WINDOWS_MOTION_HISTORY_DIAGNOSTIC_SHAPE");
        expectedResolved = new float[pixels * 4]; double maximum = 0; int valid = 0, sampledChanged = 0;
        for (int i = 0; i < pixels; i++)
        {
            int offset = i * 4; int x = Math.Clamp((int)MathF.Floor(packed[offset] * settings.RenderWidth), 0, settings.RenderWidth - 1), y = Math.Clamp((int)MathF.Floor(packed[offset + 1] * settings.RenderHeight), 0, settings.RenderHeight - 1);
            int donor = (y * settings.RenderWidth + x) * 4; bool motionValid = packed[offset + 3] > .5f, changed = false;
            if (motionValid) valid++;
            for (int c = 0; c < 4; c++)
            {
                float old = previous[donor + c], current = extracted[offset + c] + (c == 0 ? clock * .05f : 0);
                float expected = motionValid ? current + (old - current) * .75f : current; expectedResolved[offset + c] = expected;
                maximum = Math.Max(maximum, Math.Max(Math.Abs((double)sampled[offset + c] - old), Math.Abs((double)resolved[offset + c] - expected)));
                changed |= MathF.Abs(sampled[offset + c] - Component(MotionHistoryRecipe.ViewInitial, c)) > 1e-5f;
            }
            if (changed) sampledChanged++;
        }
        bool exact = Bits(viewHistory, resolved) && Bits(numericalHistory, counter) && counter.SequenceEqual(new[] { counterExpected, 0f, 0f, 0f });
        WriteFloats(Path.Combine(output, name + "-motion.f32"), packed); WriteFloats(Path.Combine(output, name + "-sampled.f32"), sampled); WriteFloats(Path.Combine(output, name + "-resolved.f32"), resolved);
        WriteFloats(Path.Combine(output, name + "-extracted.f32"), extracted); WriteFloats(Path.Combine(output, name + "-counter.f32"), counter); File.WriteAllBytes(Path.Combine(output, name + "-color.rgba"), capture.ColorRgba);
        return new(name, settings.RenderWidth, settings.RenderHeight, counter[0], valid, sampledChanged, maximum, exact, renderer.InspectColorHistory());
    }
    private static float[] Initial(int width, int height) { var data = new float[width * height * 4]; for (int i = 0; i < data.Length; i++) data[i] = Component(MotionHistoryRecipe.ViewInitial, i % 4); return data; }
    private static float Component(Vector4 v, int c) => c switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };
    private static bool Bits(float[] a, float[] b) => a.Length == b.Length && a.Zip(b).All(p => BitConverter.SingleToInt32Bits(p.First) == BitConverter.SingleToInt32Bits(p.Second));
    private static bool Reject(ForwardRenderer renderer, ForwardFrameInput input, string code) { try { renderer.DrawPipeline(input); return false; } catch (RenderContractException error) { return error.Code == code; } }
    private static bool Stable(ForwardNativeResources a, ForwardNativeResources b) => a.Live == b.Live && a.AllocationBytes == b.AllocationBytes && a.SubmittedSerial == b.SubmittedSerial;
    private static bool SameHistory(ColorHistoryState[] a, ColorHistoryState[] b) => a.SequenceEqual(b);
    private static bool SameMotion(RenderMotionObservation? a, RenderMotionObservation? b) => a is not null && b is not null && a.Frames == b.Frames && a.Generation == b.Generation && a.ReprojectionValid == b.ReprojectionValid && a.CurrentViewProjection.SequenceEqual(b.CurrentViewProjection);
    private static void WriteFloats(string path, float[] values) { byte[] bytes = new byte[values.Length * 4]; for (int i = 0; i < values.Length; i++) System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4, 4), BitConverter.SingleToInt32Bits(values[i])); File.WriteAllBytes(path, bytes); }
    private static void Numbers(Utf8JsonWriter w, string name, IEnumerable<double> values) { w.WriteStartArray(name); foreach (double value in values) w.WriteNumberValue(value); w.WriteEndArray(); }
    private static double Percentile(List<double> values, double p) { var sorted = values.Order().ToArray(); return sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * p) - 1, 0, sorted.Length - 1)]; }
    private sealed record Observation(string Name, int Width, int Height, float Counter, int ValidMotionPixels, int SampledPixelsDifferingFromInitial, double MaximumAbsoluteError, bool ExactHistoryStore, ColorHistoryState[] Histories);
}
