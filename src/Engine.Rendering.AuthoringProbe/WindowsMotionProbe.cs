using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Showcase.CommonRendering;

namespace Engine.Rendering.AuthoringProbe;

/// <summary>Focused Vulkan execution of current identity and the previous completed camera/rigid pose contract.</summary>
internal static class WindowsMotionProbe
{
    public static int Run(Dictionary<string, string> options)
    {
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var checks = new List<(string Name, bool Passed)>(); var observations = new List<Observation>();
        var teardowns = new List<ForwardNativeResources>(); var wall = new List<double>(); var gpu = new List<double>();
        string? failure = null, adapter = null, sceneHash = null, planHash = null; int cooks = 0, cacheHits = 0, compilerStarts = 0; long peakBytes = 0;
        void Check(string name, bool passed) { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException(name); }
        try
        {
            var source = MotionRecipe.BuildScene(); var authored = MotionRecipe.BuildPlan();
            var document = RenderSceneDocumentJson.Load(options["--scene-json"]);
            var plan = options.TryGetValue("--plan-json", out var path) ? RenderAuthoringPlanJson.Load(path) : RenderAuthoringPlanJson.Parse(authored.CanonicalJson);
            sceneHash = document.Sha256; planHash = plan.Sha256;
            File.WriteAllText(Path.Combine(output, "original-source-scene.json"), source.CanonicalJson);
            File.WriteAllText(Path.Combine(output, "original-source-plan.json"), authored.CanonicalJson);
            Check("windows-motion-source-csharp-and-json-intent-match", source.CanonicalJson == document.CanonicalJson && authored.CanonicalJson == plan.CanonicalJson);
            Check("windows-motion-common-source-precheck", plan.UsesMotion && plan.InspectHistories().Length == 0 && document.Check(plan, "windows").CanExecute);
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var build = new RenderAuthoringJob(cooker).Build(plan);
            if (!build.Succeeded) throw new InvalidOperationException(string.Join(';', build.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var defaultMaterial = cooker.CookMaterial(MaterialShaderAuthoring.Fragment(), MaterialShaderAuthoring.Vertex()).Package;
            cooks = cooker.CookCount; cacheHits = cooker.CacheHits; compilerStarts = cooker.CompilerStarts;
            string shaders = Path.GetFullPath(options["--shaders"]);
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
                Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json")) { MaterialPackage = defaultMaterial };
            var settings = new RenderPipelineSettings(121, 81, 121, 81);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = build.RequirePlan() };
            var initial = new ForwardFrameInput(MotionRecipe.Binding(plan), document.ToForwardScene(), "Desktop", false, false, []);
            using var renderer = new ForwardRenderer(paths, settings, effects);
            try
            {
                adapter = renderer.DeviceInfo.Name;
                void ObserveFrame(string name, ForwardFrameInput current, ForwardFrameInput? previous)
                {
                    var observation = Observe(renderer, current, previous, settings, output, name); observations.Add(observation);
                    Check("windows-motion-" + name + "-native-depth-identity-previous-camera-oracle", observation.MaximumAbsoluteError <= 2e-4);
                    var expected = RenderMotionTable.Create(current, previous, settings.RenderWidth, settings.RenderHeight);
                    var actual = renderer.InspectRenderMotion();
                    Check("windows-motion-" + name + "-completed-baseline-observation", actual is not null && actual.Valid && actual.ReprojectionValid == expected.Valid && actual.MatchedObjects == expected.MatchedObjects);
                    peakBytes = Math.Max(peakBytes, renderer.Resources().PeakAllocationBytes);
                }
                ObserveFrame("cold", initial, null);
                Check("windows-motion-cold-surface-identity-independent-of-reprojection", observations[^1].VisiblePixels > 0 && observations[^1].ValidMotionPixels == 0 && observations[^1].ValidRayPixels == 0);
                var moved = initial with { Scene = MotionRecipe.MovedScene(initial.Scene) }; ObserveFrame("same-tick-moved", moved, initial);
                Check("windows-motion-same-tick-rigid-and-camera-reprojection", observations[^1].ValidMotionPixels > 0 && observations[^1].ValidRayPixels == 121 * 81);
                var jittered = moved with { Binding = MotionRecipe.Binding(plan, 1), Scene = moved.Scene with { Camera = CameraJitter.ApplyPixels(moved.Scene.Camera, new(.25f, -.5f), 121, 81) } };
                ObserveFrame("jitter", jittered, moved);

                var before = renderer.Resources(); var oldMotion = renderer.InspectRenderMotion(); var invalidInstances = jittered.Scene.Instances.ToArray();
                invalidInstances[1] = invalidInstances[1] with { MotionIdentity = null };
                bool rejected = Reject(renderer, jittered with { Scene = jittered.Scene with { Instances = invalidInstances } }, "MOTION_IDENTITY_REQUIRED");
                Check("windows-motion-invalid-incarnation-before-native-mutation", rejected && Stable(before, renderer.Resources()) && SameMotion(oldMotion, renderer.InspectRenderMotion()));
                before = renderer.Resources();
                rejected = Reject(renderer, jittered with { Scene = jittered.Scene with { Camera = jittered.Scene.Camera with { ViewProjection = default } } }, "COLOR_VIEW_CAMERA");
                Check("windows-motion-invalid-camera-keeps-completed-baseline", rejected && Stable(before, renderer.Resources()) && SameMotion(oldMotion, renderer.InspectRenderMotion()));
                var recovered = jittered with { Binding = MotionRecipe.Binding(plan, 2), Scene = MotionRecipe.MovedScene(jittered.Scene) };
                ObserveFrame("invalid-frame-recovery", recovered, jittered);
                var cut = initial with { Binding = MotionRecipe.Binding(plan, 3), TemporalResetReason = "camera-cut" }; ObserveFrame("cut", cut, recovered);
                Check("windows-motion-explicit-cut-invalidates-prior-camera", observations[^1].ValidMotionPixels == 0 && observations[^1].ValidRayPixels == 0 && observations[^1].VisiblePixels > 0);
                var cutRecovery = moved with { Binding = MotionRecipe.Binding(plan, 4) }; ObserveFrame("cut-recovery", cutRecovery, cut);
                var reusedInstances = cutRecovery.Scene.Instances.ToArray(); reusedInstances[1] = reusedInstances[1] with { MotionIdentity = "motion-right:2" };
                var reused = cutRecovery with { Binding = MotionRecipe.Binding(plan, 5), Scene = cutRecovery.Scene with { Instances = reusedInstances } };
                ObserveFrame("objectid-reuse", reused, cutRecovery);

                var projective = initial with { Binding = MotionRecipe.Binding(plan, 6), Scene = initial.Scene with { Camera = Perspective(new(0, 0, 4)) } };
                ObserveFrame("projection-mode-cut", projective, reused);
                var projectiveMovedScene = MotionRecipe.MovedScene(projective.Scene) with { Camera = Perspective(new(.15f, .025f, 4)) };
                var projectiveMoved = projective with { Binding = MotionRecipe.Binding(plan, 7), Scene = projectiveMovedScene };
                ObserveFrame("projective-camera-moved", projectiveMoved, projective);
                Check("windows-motion-projective-previous-ray-valid", observations[^1].ValidRayPixels == 121 * 81 && observations[^1].ValidMotionPixels > 0);
                renderer.DrawPipeline(projectiveMoved); Check("windows-motion-normal-image-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
                for (int i = 0; i < 4; i++) renderer.DrawPipeline(projectiveMoved with { Binding = MotionRecipe.Binding(plan, 8 + i) });
                for (int i = 0; i < 12; i++)
                {
                    long start = Stopwatch.GetTimestamp(); var capture = renderer.CapturePipeline(projectiveMoved with { Binding = MotionRecipe.Binding(plan, 12 + i) });
                    wall.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    var stages = capture.PassTimings.Where(p => p.PassId is not ("readback-pass" or "host-pass" or "diagnostic-copy-pass")).ToArray();
                    if (stages.Length > 0 && stages.All(p => p.GpuMilliseconds is not null)) gpu.Add(stages.Sum(p => p.GpuMilliseconds!.Value));
                }
                renderer.DrawPipeline(projectiveMoved with { Binding = MotionRecipe.Binding(plan, 24) });
                Check("windows-motion-final-normal-draw-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
                Check("windows-motion-values-and-poses-without-additional-cook", cooker.CookCount == cooks && cooker.CompilerStarts == compilerStarts);
            }
            finally { renderer.Dispose(); teardowns.Add(renderer.Resources()); }
            var resizedSettings = new RenderPipelineSettings(125, 83, 125, 83);
            using var resized = new ForwardRenderer(paths, resizedSettings, effects);
            try
            {
                var observation = Observe(resized, initial, null, resizedSettings, output, "resize-new-owner-cold"); observations.Add(observation);
                Check("windows-motion-new-resized-owner-starts-cold", observation.MaximumAbsoluteError <= 2e-4 && observation.VisiblePixels > 0 && observation.ValidMotionPixels == 0 && observation.ValidRayPixels == 0);
                resized.DrawPipeline(initial); Check("windows-motion-resized-normal-image-readback-zero", resized.LastReadbackObservation()?.HostMappedBytes == 0);
                peakBytes = Math.Max(peakBytes, resized.Resources().PeakAllocationBytes);
            }
            finally { resized.Dispose(); teardowns.Add(resized.Resources()); }
            Check("windows-motion-all-native-resources-reclaimed", teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed));
        }
        catch (Exception error) { failure = error.ToString(); }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteString("adapter", adapter);
            writer.WriteString("sceneSha256", sceneHash); writer.WriteString("planSha256", planHash); writer.WriteNumber("cookCount", cooks); writer.WriteNumber("cacheHits", cacheHits); writer.WriteNumber("compilerStarts", compilerStarts);
            writer.WriteStartArray("checks"); foreach (var c in checks) { writer.WriteStartObject(); writer.WriteString("name", c.Name); writer.WriteBoolean("passed", c.Passed); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("observations"); foreach (var o in observations)
            {
                writer.WriteStartObject(); writer.WriteString("name", o.Name); writer.WriteNumber("width", o.Width); writer.WriteNumber("height", o.Height); writer.WriteNumber("tick", o.Tick);
                writer.WriteNumber("visiblePixels", o.VisiblePixels); writer.WriteNumber("validMotionPixels", o.ValidMotionPixels); writer.WriteNumber("validRayPixels", o.ValidRayPixels); writer.WriteNumber("maximumAbsoluteError", o.MaximumAbsoluteError); writer.WriteEndObject();
            } writer.WriteEndArray();
            writer.WriteStartObject("measurement"); writer.WriteNumber("warmFrames", 4); writer.WriteNumber("measuredFrames", wall.Count); Numbers(writer, "captureWallMilliseconds", wall); Numbers(writer, "gpuStageMilliseconds", gpu);
            if (wall.Count > 0) { writer.WriteNumber("captureWallMedianMilliseconds", Percentile(wall, .5)); writer.WriteNumber("captureWallP95Milliseconds", Percentile(wall, .95)); }
            if (gpu.Count > 0) { writer.WriteNumber("gpuStageMedianMilliseconds", Percentile(gpu, .5)); writer.WriteNumber("gpuStageP95Milliseconds", Percentile(gpu, .95)); }
            writer.WriteNumber("nativePeakAllocationBytes", peakBytes); writer.WriteString("scope", "Short 121x81 capture; GPU stage sum excludes readback/diagnostic copy/host, Present and compositor. Wall includes capture/map. Not a 60 FPS claim."); writer.WriteEndObject();
            writer.WriteStartArray("teardowns"); foreach (var t in teardowns) { writer.WriteStartObject(); writer.WriteNumber("created", t.Created); writer.WriteNumber("destroyed", t.Destroyed); writer.WriteNumber("live", t.Live); writer.WriteNumber("allocationBytes", t.AllocationBytes); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteString("scope", "CoreCLR/Vulkan CPU-mesh opaque Motion with current native depth/identity and the previous successful camera/rigid poses. Invalid CPU frame preservation, not GPU post-NaN rollback. Resize is a fresh owner and cold baseline. No History, deformed correspondence, NativeAOT GPU, SDK, other target or full-root acceptance."); writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray()); Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return failure is null ? 0 : 1;
    }

    private static Observation Observe(ForwardRenderer renderer, ForwardFrameInput current, ForwardFrameInput? previous, RenderPipelineSettings settings, string output, string name)
    {
        var full = renderer.CapturePipelineDevelopment(current);
        var packed = renderer.ReadPipelineTensor(MotionRecipe.MotionResource); var identity = renderer.ReadPipelineTensor(MotionRecipe.IdentityResource);
        var project = renderer.ReadPipelineTensor(MotionRecipe.ProjectResource); var ray = renderer.ReadPipelineTensor(MotionRecipe.RayResource);
        int pixels = settings.RenderWidth * settings.RenderHeight;
        if (full.Depth.Length != pixels || full.ObjectIds.Length != pixels || new[] { packed, identity, project, ray }.Any(v => v.Length != pixels * 4 || v.Any(x => !float.IsFinite(x)))) throw new InvalidOperationException("WINDOWS_MOTION_DIAGNOSTIC_SHAPE");
        WriteFloats(Path.Combine(output, name + "-depth.f32"), full.Depth); WriteFloats(Path.Combine(output, name + "-motion.f32"), packed); WriteFloats(Path.Combine(output, name + "-identity.f32"), identity);
        WriteFloats(Path.Combine(output, name + "-previous-project.f32"), project); WriteFloats(Path.Combine(output, name + "-previous-ray.f32"), ray);
        File.WriteAllBytes(Path.Combine(output, name + "-color.rgba"), full.ColorRgba);
        byte[] idBytes = new byte[pixels * 4]; for (int i = 0; i < pixels; i++) System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(idBytes.AsSpan(i * 4, 4), full.ObjectIds[i]); File.WriteAllBytes(Path.Combine(output, name + "-ids.u32"), idBytes);
        var table = RenderMotionTable.Create(current, previous, settings.RenderWidth, settings.RenderHeight); var view = RenderViewInputs.Create(current.Scene.Camera);
        var previousView = previous is null ? null : RenderViewInputs.Create(previous.Scene.Camera);
        double maximum = 0; int visible = 0, validMotion = 0, validRay = 0;
        for (int i = 0; i < pixels; i++)
        {
            var uv = new Vector2((i % settings.RenderWidth + .5f) / settings.RenderWidth, (i / settings.RenderWidth + .5f) / settings.RenderHeight);
            uint id = full.ObjectIds[i]; var sample = table.Sample(uv, full.Depth[i], id); var surface = view.Sample(uv, full.Depth[i]);
            var projected = table.Valid && previousView is not null && surface.SurfaceValid ? previousView.Project(surface.WorldPosition) : default;
            var incident = table.PreviousIncidentDirectionAtUv(uv);
            float[] expectedIdentity = id == 0 ? [0, 0, 0, 0] : [id & 0xffff, id >> 16, 0, 1];
            float[] expectedProject = projected.Valid ? [projected.Uv.X, projected.Uv.Y, projected.DeviceDepth, 1] : [0, 0, 0, 0];
            float[] expectedRay = incident.Valid ? [incident.IncidentDirection.X, incident.IncidentDirection.Y, incident.IncidentDirection.Z, 1] : [0, 0, 0, 0];
            maximum = Math.Max(maximum, Math.Max(Maximum(packed.AsSpan(i * 4, 4), [sample.Packed.X, sample.Packed.Y, sample.Packed.Z, sample.Packed.W]),
                Math.Max(Maximum(identity.AsSpan(i * 4, 4), expectedIdentity), Math.Max(Maximum(project.AsSpan(i * 4, 4), expectedProject), Maximum(ray.AsSpan(i * 4, 4), expectedRay)))));
            if (id != 0) visible++; if (packed[i * 4 + 3] > .5f) validMotion++; if (ray[i * 4 + 3] > .5f) validRay++;
        }
        return new(name, settings.RenderWidth, settings.RenderHeight, current.Binding.Tick, visible, validMotion, validRay, maximum);
    }

    private static ForwardCamera Perspective(Vector3 eye) => ForwardCamera.Create(eye, Vector3.Zero, new(0, 0, 4), Vector3.Zero) with { LightIntensity = 0, Ambient = 1, Exposure = 1 };
    private static bool Reject(ForwardRenderer renderer, ForwardFrameInput input, string code) { try { renderer.DrawPipeline(input); return false; } catch (RenderContractException error) { return error.Code == code; } }
    private static bool Stable(ForwardNativeResources a, ForwardNativeResources b) => a.Live == b.Live && a.AllocationBytes == b.AllocationBytes && a.SubmittedSerial == b.SubmittedSerial;
    private static bool SameMotion(RenderMotionObservation? a, RenderMotionObservation? b) => a is not null && b is not null && a.Frames == b.Frames && a.Generation == b.Generation && a.CurrentViewProjection.SequenceEqual(b.CurrentViewProjection);
    private static double Maximum(ReadOnlySpan<float> actual, ReadOnlySpan<float> expected) { double error = 0; for (int i = 0; i < actual.Length; i++) error = Math.Max(error, Math.Abs((double)actual[i] - expected[i])); return error; }
    private static void WriteFloats(string path, float[] values) { byte[] bytes = new byte[values.Length * 4]; for (int i = 0; i < values.Length; i++) System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4, 4), BitConverter.SingleToInt32Bits(values[i])); File.WriteAllBytes(path, bytes); }
    private static void Numbers(Utf8JsonWriter writer, string name, IEnumerable<double> values) { writer.WriteStartArray(name); foreach (double value in values) writer.WriteNumberValue(value); writer.WriteEndArray(); }
    private static double Percentile(List<double> values, double quantile) { var sorted = values.Order().ToArray(); return sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * quantile) - 1, 0, sorted.Length - 1)]; }
    private sealed record Observation(string Name, int Width, int Height, int Tick, int VisiblePixels, int ValidMotionPixels, int ValidRayPixels, double MaximumAbsoluteError);
}
