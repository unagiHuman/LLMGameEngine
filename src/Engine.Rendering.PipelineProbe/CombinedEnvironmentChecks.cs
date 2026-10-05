using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const long CombinedStorageBudget = 256L * 1024 * 1024;
    private const int CombinedWidth = 64, CombinedHeight = 48, CombinedCaptureSize = 16;
    private static readonly RenderTargetProfile CombinedProfile = new("windows-deferred-environment", 1, "windows", ["deferred-surface-v1"]);
    private static readonly ScreenSpaceEffectsOptions CombinedScreenOptions = new(CombinedStorageBudget) { ReflectionThickness = .08f };
    private static readonly VolumeFogOptions CombinedFogOptions = new() { Steps = 8, Extinction = .03f, MaxDistance = 32, ScatteringRadiance = new(.2f, .25f, .3f) };
    private static RenderLighting CombinedLights(bool shadows) => new([
        RenderLight.Directional("sun", Vector3.UnitZ, new(1, .85f, .65f), 2, shadows),
        RenderLight.Directional("fill", Vector3.UnitZ, new(.15f, .25f, .4f), .4f)]);

    private static ForwardCamera CombinedCamera()
    {
        var camera = SfxCamera(); var projection = Matrix4x4.CreateOrthographic(3f * 16 / 9, 3, .1f, 10); projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, Vector3.Zero, Vector3.UnitY) * projection, Ambient = 0, Exposure = 1 };
    }

    // Capture and display share geometry, material fields and transforms. Capture adds only direct
    // lighting to the same Surface; Deferred independently computes direct + static diffuse/specular.
    private static RenderShaderDefinition CombinedSurface(string role, bool capture)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var surface = b.MaterialSurface();
        if (role != "caster") surface = surface with { Normal = b.Graph.Constant(role == "plane"
            ? Vector3.Normalize(new(.835f, 0, .55f)) : Vector3.UnitZ, ShaderSemantic.WorldNormal) };
        surface = surface with { Roughness = b.Graph.Constant(role == "caster" ? .6f : .08f),
            Emission = b.Graph.Constant(role == "target" ? new Vector3(2, .04f, .02f)
                : role == "plane" ? new Vector3(.15f, .2f, .25f) : new Vector3(.03f, .08f, .15f), ShaderSemantic.LinearColor) };
        if (capture) { b.SetLighting(CombinedLights(false)); surface = surface with { LightingRadiance = MaterialLighting.Direct(b.Graph, surface) }; }
        return b.BuildSurface((capture ? "capture" : "surface") + role, surface);
    }

    private static RenderSceneFrame CombinedScene(string hash, bool owned = false, bool capture = false)
    {
        var original = Input(hash); var material = original.Scene.Materials[0];
        var b = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad", 0)).AddMesh(ForwardGeometry.Cube());
        foreach (string role in new[] { "plane", "target", "caster" })
            b.AddMaterial(material with { Id = role, ProgramBinding = owned ? null : CombinedSurface(role, capture).MaterialBinding(role) });
        b.AddInstance("plane", "quad", "plane", Matrix4x4.CreateScale(1.4f, 1.8f, 1) * Matrix4x4.CreateTranslation(-.6f, 0, 0), 1, false);
        b.AddInstance("target", "quad", "target", Matrix4x4.CreateScale(.65f, 1, 1) * Matrix4x4.CreateTranslation(.5f, 0, -.4f), 2, false);
        b.AddInstance("caster", "cube", "caster", Matrix4x4.CreateScale(.15f) * Matrix4x4.CreateTranslation(-.65f, .15f, .6f), 3, true);
        return b.AddCamera("view", CombinedCamera()).BuildFrame(original.Binding, "view", shadowEnabled: false);
    }

    private static RenderShadowCascade[] CombinedCascades() => Enumerable.Range(0, 3).Select(i => new RenderShadowCascade("split" + i,
        Matrix4x4.CreateScale(.5f / (1 + i * .2f), .65f / (1 + i * .2f), -.3f) * Matrix4x4.CreateTranslation(0, 0, .7f),
        64 + i * 32, i == 0 ? .1f : new[] { 3.7f, 4.3f }[i - 1], new[] { 3.7f, 4.3f, 10f }[i], .001f, 1)).ToArray();

    // This is the complete game-side public Compose example. It does not edit renderer branches,
    // shader strings owned by the engine, or the default Standard resource profile.
    private static RenderColor CombinedCompose(RenderAuthoringComposer c, StaticSpecularProbe probe,
        Action<ScreenSpaceEffectsComposition, VolumeFogComposition> capture, bool invalidLighting = false)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        foreach (string role in new[] { "plane", "target", "caster" }) c.Material(role, CombinedSurface(role, false));
        var rig = CombinedLights(true);
        var maps = c.DirectionalCascades("sunMaps", "world", rig.Lights.Single(l=>l.Id=="sun"), CombinedCamera(), CombinedCascades(), .1f);
        var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); lighting.SetLighting(rig);
        var direct = MaterialLighting.Direct(lighting.Graph, lighting.Surface, lighting.Shadow("sunDepth", maps));
        var specular = MaterialSpecularProbe.Radiance(lighting, lighting.Surface, [probe]);
        var diffuse = MaterialDiffuseProbe.Radiance(lighting, lighting.Surface, [probe.DiffuseProbe]);
        var radiance = lighting.Graph.Add(direct, lighting.Graph.Add(specular, diffuse));
        RenderGBufferLightingDefinition definition;
        if (invalidLighting)
        {
            var divisor = lighting.Uniform("candidateDivisor", 1f);
            definition = lighting.BuildRadiance("invalidCombinedLighting", lighting.Graph.Scale(radiance,
                lighting.Graph.Divide(lighting.Graph.Constant(1f), divisor.Expression))).WithParameter(divisor, 0f);
        }
        else definition = lighting.BuildRadiance("combinedLighting", radiance);
        var scene = c.Deferred("geometry", "world", "view", definition, CombinedStorageBudget);
        var screen = ScreenSpaceEffectsAuthoring.Build(c, scene, "screen", CombinedScreenOptions);
        var fog = VolumeFogAuthoring.Build(c, scene, screen.Output, "fog", CombinedFogOptions);
        capture(screen, fog); return fog.Output;
    }

    private static int CombinedEnvironmentRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool present = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--present") { if (present) return 2; present = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            CombinedEnvironmentGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report, present);
            Check("combined-scope", true, "Three independent cascades affect direct surface lighting; one static shadow-free diffuse/specular donor; AO16/SSR16+4/spatial/4 History; shadowless Fog8 and Tone. Dynamic GI, shadow-containing Probe capture and shadowed Fog remain separate work.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void CombinedEnvironmentGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report, bool present)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var job = new RenderAuthoringJob(cooker);
        var sourceScene = CombinedScene(report.BuildHash, capture: true); byte[] sourceBytes;
        var sourceSettings = new RenderPipelineSettings(CombinedCaptureSize, CombinedCaptureSize, CombinedCaptureSize, CombinedCaptureSize);
        using (var sourceSession = job.CreateSession(paths, sourceSettings, effects))
        {
            report.Device = sourceSession.DeviceInfo;
            var sourceApplied = job.TryApply(sourceSession, sourceSession.Revision, sourceScene, "world", sourceSettings, effects, c =>
            {
                foreach (string role in new[] { "plane", "target", "caster" }) c.Material(role, CombinedSurface(role, true));
                return c.Forward("scene", "world", "view").Color;
            }, RenderTargetProfile.WindowsLight);
            CombinedTeardowns(sourceApplied, report); Check("combined-public-capture-source", sourceApplied.Applied, sourceApplied.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
            sourceBytes = job.SaveCurrent(sourceSession); sourceSession.Dispose(); report.Teardowns.Add(sourceSession.Resources());
        }
        File.WriteAllBytes(Path.Combine(output, "capture-source.dpv"), sourceBytes); var sourcePackage = DevelopmentPipelinePackage.Load(sourceBytes);
        var bakeOptions = new StaticSpecularProbeCaptureOptions("sceneProbe", new(0, 0, 1.2f), 4f, CombinedCaptureSize, StaticDiffuseProbeSource.DirectAndEmissionOnly)
            { DiffuseSize = 3, SpecularSize = 8, Samples = 32 };
        var source = sourceScene.ToForwardFrameInput(); var bakeJob = new StaticSpecularProbeBakeJob(); var baked = bakeJob.Bake(sourcePackage, source, bakeOptions);
        report.Teardowns.Add(baked.Teardown); var probe = baked.Probe; StaticSpecularProbeBakeJob.RequireCurrentSource(probe, sourcePackage, source, bakeOptions);
        Check("combined-real-scene-six-face-capture", baked.CapturedFaces == 6 && baked.ExplicitLinearTensorReadbackBytes == 6L * CombinedCaptureSize * CombinedCaptureSize * 16,
            "Exactly six real 16x16 HDR GPU faces; explicit creation readback=" + baked.ExplicitLinearTensorReadbackBytes + " bytes.");
        var captured = Enumerable.Range(0, 6).SelectMany(face => baked.CapturedRadiance.CopyFace(face)).ToArray();
        Check("combined-probe-finite-scene-radiance", captured.All(float.IsFinite) && captured.Where((_, i) => i % 4 != 3).Any(v => v > 0),
            "Every captured component is finite and scene lighting/emission contributes nonzero RGB.");
        var settings = new RenderPipelineSettings(CombinedWidth, CombinedHeight, CombinedWidth, CombinedHeight); using var session = job.CreateSession(paths, settings, effects);
        ScreenSpaceEffectsComposition? screen = null; VolumeFogComposition? fog = null;
        try
        {
            var scene = CombinedScene(report.BuildHash);
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => CombinedCompose(c, probe, (s, f) => { screen = s; fog = f; }), CombinedProfile);
            CombinedTeardowns(applied, report); Check("combined-public-full-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
            var plan = applied.Build!.RequirePlan(); var coldFrame = applied.Application!.Frame!;
            Check("combined-unchanged-quality-declarations", plan.ResourceProfile == RenderResourceProfile.Extended && plan.Inspect().Length == 15
                && plan.InspectHistory().Length == 4 && plan.InspectBuffers().Length == 9 && screen!.Passes.Count == 12
                && screen.Options.Temporal && screen.Options.AmbientOcclusionSamples == 16 && screen.Options.ReflectionSteps == 16
                && screen.Options.ReflectionRefinementSteps == 4 && screen.DepthHierarchy.Count == 3 && fog!.Options.Steps == 8,
                "15 authored/Tone passes + four History stores; nine retained buffers. AO/SSR/filter/History/Fog quality is explicitly preserved.");
            long logicalStorage = plan.InspectBuffers().Sum(buffer => { var extent = buffer.Extent.Resolve(1920, 1080); return (long)extent.Width * extent.Height * 16; });
            Check("combined-1080p-logical-storage-budget", logicalStorage <= CombinedStorageBudget && plan.StorageBufferBudget == CombinedStorageBudget,
                "Public float4 numerical storage=" + logicalStorage + " of " + CombinedStorageBudget + " bytes; History, Color and G-buffer allocations are separate.");
            Check("combined-actual-cascade-producers", session.InspectDeferredShadows().Length == 3 && session.InspectDeferredShadows().Select(m => m.Image).Distinct().Count() == 3
                && session.InspectDeferredShadows().All(m => m.CasterDraws == 1), "Three real images and three draws of the common scene's cube caster.");
            for (int i = 0; i < 3; i++)
            {
                var depth = session.ReadDeferredShadow(i); Check("combined-cascade-depth-" + i, depth.All(float.IsFinite) && depth.Any(d => d < 1), "Each real map contains finite caster depth.");
            }
            Check("combined-actual-graph-budget", coldFrame.Graph.Passes.Length <= 48 && coldFrame.Graph.Resources.Length <= 96,
                "Actual Graph passes=" + coldFrame.Graph.Passes.Length + "; resources=" + coldFrame.Graph.Resources.Length + ".");
            var coldReceipt = CombinedReceipt(coldFrame.ColorRgba, plan, session.ReadPipelineTensor, session.ReadColorHistory);
            File.WriteAllText(Path.Combine(output, "cold-receipts.txt"), coldReceipt, new UTF8Encoding(false));
            SaveCompositionCapture("combined-cold", coldFrame, report, output, session.InspectColorHistory());
            long created = session.Resources().Created; var drawn = session.Draw(scene.ToForwardFrameInput());
            Check("combined-steady-gpu-only", drawn.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && session.Resources().Created == created && session.InspectColorHistory().All(h => h.Valid && h.Frames == 2),
                "Second complete frame accumulates every History without native creation or CPU image transfer.");
            var saveWatch = Stopwatch.StartNew(); byte[] payload;
            try { payload = job.SaveCurrent(session); }
            catch (RenderContractException error) when (error.Code == "DEV_PIPELINE_SIZE")
            {
                throw new RenderContractException("COMBINED_OWNED_SIZE: complete Cascade3/Probe/Fog/AO16/SSR16+4/4History composition exceeds the unchanged 524288-byte DPV cap; quality was not reduced");
            }
            saveWatch.Stop(); string payloadPath = Path.Combine(output, "combined.dpv"); File.WriteAllBytes(payloadPath, payload); var owned = DevelopmentPipelinePackage.Load(payload);
            var ownedCubes = owned.Deferred!.Binding.Cubes.Values.Select(c => c.ContentSha256).Order(StringComparer.Ordinal).ToArray();
            Check("combined-owned-complete-closure", payload.Length <= DevelopmentPipelinePackage.MaximumBytes && owned.ColorPipeline!.ResourceProfile == RenderResourceProfile.Extended
                && owned.ColorPipeline.Inspect().Length == 15 && owned.ColorPipeline.InspectHistory().Length == 4 && owned.Deferred.Binding.Shadows.Values.Single().CascadeCount == 3
                && ownedCubes.SequenceEqual(new[] { probe.SpecularCube.ContentSha256, probe.DiffuseProbe.DiffuseCube.ContentSha256 }.Order(StringComparer.Ordinal)),
                "Owned Shader/Surface/Cascade/Probe/current values and full screen/Fog plan=" + payload.Length + " of 524288 bytes.");
            var histories = session.InspectColorHistory(); var historyBytes = plan.InspectHistory().ToDictionary(h => h.Id, h => session.ReadColorHistory(h.Id));
            long revision = session.Revision; var motion = session.InspectRenderMotion()!;
            var invalid = job.TryApply(session, revision, scene, "world", settings, effects, c => CombinedCompose(c, probe, (_, _) => { }, true), CombinedProfile);
            CombinedTeardowns(invalid, report);
            Check("combined-nonfinite-candidate-retains", !invalid.Applied && invalid.Diagnostics.Single().Code == "DEFERRED_LIGHTING_NONFINITE_RESULT"
                && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 } && session.Revision == revision
                && session.InspectRenderMotion()!.Frames == motion.Frames
                && session.InspectColorHistory().Select(h => (h.Frames, h.ReadBuffer, h.WriteBuffer, h.Generation)).SequenceEqual(histories.Select(h => (h.Frames, h.ReadBuffer, h.WriteBuffer, h.Generation)))
                && historyBytes.All(h => MemoryMarshal.AsBytes(h.Value.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(session.ReadColorHistory(h.Key).AsSpan())))
                && job.SaveCurrent(session).SequenceEqual(payload), "Actual nonfinite lighting candidate is rejected; prior full owned bytes, Revision, Motion and all warm History bits/handles remain unchanged.");
            using (var restored = owned.CreateRenderer())
            {
                Check("combined-owned-starts-cold", restored.InspectColorHistory().All(h => !h.Valid && h.Frames == 0) && restored.InspectRenderMotion() is null, "GPU History/Motion are recreated cold.");
                var restoredFrame = restored.CaptureComposition(CombinedScene(report.BuildHash, owned: true), "world");
                Check("combined-owned-cold-all-bytes", CombinedReceipt(restoredFrame.ColorRgba, owned.ColorPipeline!, restored.ReadPipelineTensor, restored.ReadColorHistory) == coldReceipt,
                    "Every Color byte, full retained Tensor and four current History float byte sequences match the first accepted cold frame; source Shader C#/Cook is not required.");
                restored.Dispose(); report.Teardowns.Add(restored.Resources());
            }
            CombinedChild(payloadPath, output, report.BuildHash, coldFrame.ColorRgba, coldReceipt, report);
            StaticSpecularProbeBakeJob.RequireCurrentSource(probe, sourcePackage, source, bakeOptions);
            CombinedSummary(output, sourcePackage, owned, probe, bakeOptions, logicalStorage, payload.Length, saveWatch.Elapsed.TotalMilliseconds, coldFrame.Graph);
            session.Dispose(); report.Teardowns.Add(session.Resources());
            if (present)
            {
                var presentationScene=CombinedScene(report.BuildHash,owned:true);
                var measured = GpuSharingProbe.Performance(payloadPath, Path.Combine(output, "presentation"), () => presentationScene.ToForwardFrameInput(),
                    saveWatch.Elapsed.TotalMilliseconds, "screen", 3);
                Check("combined-1080p-actual-present", measured.Status == "passed" && measured.Frames.Length > 0 && measured.WarmupFrames > 0
                    && measured.ConsumerProcessId != Environment.ProcessId && measured.Signals is { AoOccludedPixels: > 0, SsrHitPixels: > 0 },
                    "Actual 1920x1080 producer/shared Present, 2s warmup + 3s measurement; normal image transfer zero; raw timing, allocation and signal receipts in presentation/measurement.json.");
                if (measured.ProducerResources is { } producer) report.Teardowns.Add(producer);
            }
            Check("combined-resource-reclamation", report.Teardowns.All(r => r.Live == 0 && r.AllocationBytes == 0 && r.Created == r.Destroyed),
                "Source, real six-face capture, replaced/failed candidates, cold parent/child and optional producer resources are reclaimed; consumer and NT/process handles checked by presentation probe.");
        }
        finally { session.Dispose(); if (!report.Teardowns.Contains(session.Resources())) report.Teardowns.Add(session.Resources()); }
    }

    private static void CombinedTeardowns(RenderAuthoringApplyResult applied, PipelineReport report)
    {
        if (applied.Application?.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
        if (applied.Application?.CandidateTeardown is { } candidate) report.Teardowns.Add(candidate);
    }

    private static string CombinedReceipt(byte[] color, ColorPipelinePlan plan, Func<string, float[]> tensor, Func<string, float[]> history)
    {
        var text = new StringBuilder(); text.Append("color\t").Append(color.Length).Append('\t').Append(Hash(color)).Append('\n');
        foreach (string id in plan.Inspect().Select(p => p.Output).Prepend("extracted").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) Record("tensor", id, tensor(id));
        foreach (var h in plan.InspectHistory().OrderBy(h => h.Id, StringComparer.Ordinal)) Record("history", h.Id, history(h.Id));
        return text.ToString();
        void Record(string kind, string id, float[] data)
        {
            if (!data.All(float.IsFinite)) throw new RenderContractException("COMBINED_NONFINITE_RECEIPT: " + id);
            text.Append(kind).Append('\t').Append(id).Append('\t').Append(data.Length.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(Hash(MemoryMarshal.AsBytes(data.AsSpan()))).Append('\n');
        }
    }

    private static void CombinedChild(string payload, string output, string hash, byte[] color, string receipt, PipelineReport report)
    {
        string restored = Path.Combine(output, "restored");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (RuntimeFeature.IsDynamicCodeSupported) start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll"));
        foreach (string argument in new[] { "combined-environment-restore", "--payload", payload, "--output", restored, "--build-hash", hash }) start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new IOException("COMBINED_CHILD"); var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync(); child.WaitForExit();
        File.WriteAllText(Path.Combine(output, "child.stdout.log"), stdout.GetAwaiter().GetResult()); File.WriteAllText(Path.Combine(output, "child.stderr.log"), stderr.GetAwaiter().GetResult());
        Check("combined-owned-different-pid", child.Id != Environment.ProcessId && child.ExitCode == 0
            && File.ReadAllBytes(Path.Combine(restored, "color.rgba")).SequenceEqual(color) && File.ReadAllText(Path.Combine(restored, "cold-receipts.txt")) == receipt,
            "A different PID restores exact full cold Color/Tensor/History bytes using only the owned package and common scene geometry.");
        report.Teardowns.Add(JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(restored, "resources.json")), PipelineJson.Default.ForwardNativeResources)!);
    }

    private static int CombinedEnvironmentRestore(string[] args)
    {
        var options = new Dictionary<string, string>(); for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--payload" or "--output" or "--build-hash") || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--payload") || !options.ContainsKey("--output") || !options.ContainsKey("--build-hash")) return 2;
        try
        {
            string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
            var package = DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"])); using var renderer = package.CreateRenderer();
            if (renderer.InspectColorHistory().Any(h => h.Valid || h.Frames != 0)) throw new RenderContractException("COMBINED_CHILD_NOT_COLD");
            var frame = renderer.CaptureComposition(CombinedScene(options["--build-hash"], owned: true), "world"); File.WriteAllBytes(Path.Combine(output, "color.rgba"), frame.ColorRgba);
            File.WriteAllText(Path.Combine(output, "cold-receipts.txt"), CombinedReceipt(frame.ColorRgba, package.ColorPipeline!, renderer.ReadPipelineTensor, renderer.ReadColorHistory), new UTF8Encoding(false));
            renderer.Dispose(); var resources = renderer.Resources(); File.WriteAllText(Path.Combine(output, "resources.json"), JsonSerializer.Serialize(resources, PipelineJson.Default.ForwardNativeResources));
            using var stream = File.Create(Path.Combine(output, "identity.json")); using var writer = new Utf8JsonWriter(stream); writer.WriteStartObject(); writer.WriteNumber("processId", Environment.ProcessId); writer.WriteNumber("frames", 1); writer.WriteString("payloadSha256", package.PayloadSha256); writer.WriteEndObject();
            return resources.Live == 0 && resources.AllocationBytes == 0 && resources.Created == resources.Destroyed ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void CombinedSummary(string output, DevelopmentPipelinePackage source, DevelopmentPipelinePackage owned, StaticSpecularProbe probe,
        StaticSpecularProbeCaptureOptions options, long storage, int packageBytes, double saveMilliseconds, CompiledRenderGraph graph)
    {
        using var stream = File.Create(Path.Combine(output, "combined-summary.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("scope", "Cascade3 + static same-scene diffuse/specular Probe + fullTemporal AO16/SSR16+4/spatial/4History + shadowless Fog8 + Tone");
        writer.WriteString("scene", "world"); writer.WriteString("camera", "view"); writer.WriteString("captureSourceSha256", source.PayloadSha256); writer.WriteString("ownedSha256", owned.PayloadSha256);
        writer.WriteString("probeSourceInputSha256", probe.Provenance.SourceInputSha256); writer.WriteString("diffuseCubeSha256", probe.DiffuseProbe.DiffuseCube.ContentSha256); writer.WriteString("specularCubeSha256", probe.SpecularCube.ContentSha256);
        writer.WriteNumber("captureSize", options.CaptureSize); writer.WriteNumber("captureFaces", 6); writer.WriteNumber("diffuseSize", options.DiffuseSize); writer.WriteNumber("specularSize", options.SpecularSize); writer.WriteNumber("samples", options.Samples);
        writer.WriteBoolean("probeCaptureContainsShadows", false); writer.WriteBoolean("fogSamplesShadows", false); writer.WriteBoolean("dynamicGI", false);
        writer.WriteString("resourceProfile", "Extended"); writer.WriteNumber("authorAndTonePasses", 15); writer.WriteNumber("historyStorePasses", 4); writer.WriteNumber("publicRetainedBuffers", 9);
        writer.WriteNumber("graphPasses", graph.Passes.Length); writer.WriteNumber("graphResources", graph.Resources.Length); writer.WriteNumber("logicalStorage1080pBytes", storage); writer.WriteNumber("storageBudgetBytes", CombinedStorageBudget);
        writer.WriteNumber("nativeHistory1080pBytes", 8L * 1920 * 1080 * 16); writer.WriteString("memoryScope", "Numerical storage and double-buffered History are separate; Color, G-buffer, image/staging and driver allocations are additional.");
        writer.WriteNumber("ownedBytes", packageBytes); writer.WriteNumber("ownedBudgetBytes", DevelopmentPipelinePackage.MaximumBytes); writer.WriteNumber("saveMilliseconds", saveMilliseconds);
        writer.WriteString("coldReceipt", "cold-receipts.txt: full-byte SHA256 for Color, every retained author/Tone output, extracted HDR and four readable History values; no tolerance");
        writer.WriteString("sourceMap", "Surface/direct/Cascade/Probe: CombinedCompose; depth/normal/identity/motion: same Deferred View; AO/SSR/spatial/History: ScreenSpaceEffectsAuthoring; shadowless integration/composite: VolumeFogAuthoring; Tone: Target lowering");
        writer.WriteEndObject();
    }
}
