using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxMagic;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int VfxBirthPathRun(string[] args)
    {
        var arguments = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !arguments.TryAdd(args[i], args[++i])) return 2;
        }
        if (!arguments.ContainsKey("--output") || !arguments.ContainsKey("--engine-root")
            || gpu && !arguments.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(arguments["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!,
            BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe"))) };
        try
        {
            VfxBirthPathCpu();
            using var cooker = new ShaderDevelopmentCooker(arguments["--engine-root"], Path.Combine(output, "cook"),
                null, ShaderCookReflectionEncoding.CompactJson);
            var job = new RenderAuthoringJob(cooker);
            VfxBirthPathCook(job, cooker, arguments["--engine-root"], output);
            if (gpu)
            {
                cooker.BeginJob(); VfxBirthPathGpu(job, arguments["--shaders"], output, report);
                cooker.BeginJob(); VfxBirthPathMagicGpu(job, arguments["--shaders"], output, report);
                Check("birth-path-all-owners-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed
                    && r.Live == 0 && r.AllocationBytes == 0), "Individual accepted, rejected and saved-cold receipts reclaim every tracked native handle.");
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static GpuParticleBirthPathOptions VfxBirthPathOptions() => new() { StartTime = .25f, EndTime = 1.25f,
        StartOffset = new(-.8f, -.2f, -.1f), ControlOffset = new(.5f, 1.2f, .3f), EndOffset = new(.8f, .2f, -.2f) };

    // Match the actual MagicModule: its scoped layer confidence is explicit in both
    // the author-selected profile and the declared device facts, unlike the plain fixture.
    private static RenderTargetProfile VfxBirthPathMagicProfile() => new("windows-vfx-magic", 1, "windows", ["forward-v1"],
        requiredFeatures: ["forward-premultiplied-hdr-v1", ColorPipelinePlan.ForwardMaterialFieldCapability,
            ColorPipelinePlan.ScopedHistoryCapability, MaterialShaderAuthoring.TransparentTemporalCapability,
            ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability]);
    private static RenderDeviceCapabilities VfxBirthPathMagicFacts() => new("declared birth-path magic fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false,
        features: ["forward-premultiplied-hdr-v1", MaterialShaderAuthoring.TransparentTemporalCapability,
            ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability]);

    // Independent double Bernstein evaluation; never invoke the production CPU/Shader evaluator here.
    private static Vector3 VfxBirthPathBernstein(GpuParticleBirthPathOptions path, double birthTime)
    {
        double u = Math.Clamp((birthTime - path.StartTime) / ((double)path.EndTime - path.StartTime), 0, 1), v = 1 - u;
        double Axis(float a, float b, float c) => a * v * v + 2 * b * u * v + c * u * u;
        return new((float)Axis(path.StartOffset.X, path.ControlOffset.X, path.EndOffset.X),
            (float)Axis(path.StartOffset.Y, path.ControlOffset.Y, path.EndOffset.Y),
            (float)Axis(path.StartOffset.Z, path.ControlOffset.Z, path.EndOffset.Z));
    }
    private static bool VfxBirthPathContains(RenderGeometryBounds bounds, Vector3 p) =>
        p.X >= bounds.Minimum.X && p.Y >= bounds.Minimum.Y && p.Z >= bounds.Minimum.Z
        && p.X <= bounds.Maximum.X && p.Y <= bounds.Maximum.Y && p.Z <= bounds.Maximum.Z;

    private static GpuParticleEffectOptions VfxBirthPathEffectOptions()
    {
        var baseline = VfxCompositeOptions();
        return new(baseline.Emitters.Select((e, i) => e with { Geometry = e.Geometry with {
            Emitter = e.Geometry.Emitter with { Rate = i == 0 ? 8 : i == 1 ? 4 : 0,
                BirthPath = VfxBirthPathOptions(), LifetimeSeconds = 2 + i } } }));
    }

    private static void VfxBirthPathCpu()
    {
        var path = VfxBirthPathOptions(); path.Validate();
        Reject("birth-path-negative-clock", () => (path with { StartTime = -1 }).Validate());
        Reject("birth-path-nonfinite-clock", () => (path with { EndTime = float.NaN }).Validate());
        Reject("birth-path-max-clock", () => (path with { EndTime = 86400.01f }).Validate());
        Reject("birth-path-min-span", () => (path with { EndTime = path.StartTime }).Validate());
        Reject("birth-path-max-span", () => (path with { EndTime = path.StartTime + 60.01f }).Validate());
        Reject("birth-path-nonfinite-offset", () => (path with { ControlOffset = new(0, float.PositiveInfinity, 0) }).Validate());
        Reject("birth-path-offset-limit", () => (path with { StartOffset = new(1000001, 0, 0) }).Validate());
        Reject("birth-path-evaluate-invalid-clock", () => path.Evaluate(float.NaN));
        Reject("birth-path-evaluate-negative-clock", () => path.Evaluate(-.001f));
        Reject("birth-path-evaluate-max-clock", () => path.Evaluate(86400.01f));
        double maximum = 0; bool bounded = true;
        foreach (var selected in new[] { path, path with { StartTime = 86340, EndTime = 86400,
            StartOffset = new(1e6f, -1e6f, 1e6f), ControlOffset = new(-1e6f, 1e6f, 0), EndOffset = new(1e6f, 1e6f, -1e6f) } })
        {
            var bounds = selected.OffsetBounds;
            for (int i = 0; i <= 1024; i++)
            {
                float time = selected.StartTime + (selected.EndTime - selected.StartTime) * i / 1024f;
                var actual = selected.Evaluate(time); var expected = VfxBirthPathBernstein(selected, time);
                double scale = 1 + Math.Max(selected.StartOffset.Length(), Math.Max(selected.ControlOffset.Length(), selected.EndOffset.Length()));
                maximum = Math.Max(maximum, Vector3.Distance(actual, expected) / scale); bounded &= VfxBirthPathContains(bounds, actual);
            }
        }
        Check("birth-path-double-bernstein-and-control-hull", maximum < .000002 && bounded,
            "Independent double Bernstein oracle at 2,050 finite float clocks, including high clock and million-metre control points; scaled error=" + maximum);
        Check("birth-path-exact-end-clamp", path.Evaluate(0) == path.StartOffset && path.Evaluate(path.StartTime) == path.StartOffset
            && path.Evaluate(path.EndTime) == path.EndOffset && path.Evaluate(86400) == path.EndOffset,
            "Finite birth clocks before/after the path select exact authored endpoints.");
        var zero = path with { StartOffset = Vector3.Zero, ControlOffset = Vector3.Zero, EndOffset = Vector3.Zero };
        Check("birth-path-zero-offset", zero.Evaluate(.5f) == Vector3.Zero, "An explicit zero path evaluates exactly to zero.");
        var flowGeometry = VfxCurlOptions().Emitters[0].Geometry;
        (flowGeometry with { Emitter = flowGeometry.Emitter with { BirthPath = path } }).Validate();
        Check("birth-path-flow-small-combination", true, "Small finite birth-path offsets and analytic curl explicitly compose within the existing flow birth-coordinate domain.");
        var high = path with { StartOffset = new(1e6f, 0, 0), ControlOffset = new(1e6f, 0, 0), EndOffset = new(1e6f, 0, 0) };
        Reject("birth-path-flow-control-hull-pad-refusal", () => (flowGeometry with { Emitter = flowGeometry.Emitter with {
            Origin = Vector3.Zero, OriginMinimum = Vector3.Zero, OriginMaximum = Vector3.Zero, SpawnExtent = Vector3.Zero, BirthPath = high } }).Validate());
        Reject("birth-path-flow-spawn-domain-refusal", () => (flowGeometry with { Emitter = flowGeometry.Emitter with {
            Origin = new(10, 0, 0), OriginMinimum = new(10, 0, 0), OriginMaximum = new(10, 0, 0), SpawnExtent = new(1, 0, 0),
            BirthPath = high with { StartOffset = new(999995, 0, 0), ControlOffset = new(999995, 0, 0), EndOffset = new(999995, 0, 0) } } }).Validate());
        // A path-only declaration does not acquire the curl-specific world-coordinate contract.
        (VfxCompositeOptions().Emitters[0].Geometry with { Emitter = VfxCompositeOptions().Emitters[0].Geometry.Emitter with { BirthPath = high } }).Validate();
        Check("birth-path-flow-domain-explicit-optin", true, "The extra padded hull/spawn validation belongs to the new path-plus-flow combination; the path-only recipe remains valid.");

        foreach (bool packed in new[] { false, true })
        {
            var old = VfxEmitterOptions() with { Capacity = 8, PackStateHistory = packed };
            var legacy = new GpuParticleEmitterController(old); legacy.Seek(.5f); string oldJson = legacy.Save();
            using var oldDoc = JsonDocument.Parse(oldJson);
            Check("birth-path-null-emitter-schema-" + packed, oldDoc.RootElement.GetProperty("schemaVersion").GetInt32() == (packed ? 2 : 1)
                && !oldJson.Contains("birthPath", StringComparison.Ordinal) && GpuParticleEmitterController.Restore(oldJson).Save() == oldJson,
                "Null path retains the exact old canonical format and selected legacy packed-state schema.");
            var emitter = new GpuParticleEmitterController(old with { BirthPath = path }, running: false);
            emitter.Burst(.125f, 1, 2); emitter.Move(.25f, new(.3f, 1, .2f)); emitter.Start(.25f); emitter.Seek(.625f);
            string json = emitter.Save(); using var doc = JsonDocument.Parse(json); var restored = GpuParticleEmitterController.Restore(json);
            Check("birth-path-emitter-schema3-" + packed, doc.RootElement.GetProperty("schemaVersion").GetInt32() == 3
                && restored.Options.BirthPath == path && restored.Options.PackStateHistory == packed && restored.Save() == json,
                "Schema3 explicitly owns the finite path for both separate and packed state Histories.");
            var withoutPath = old.Bounds; var withPath = emitter.Options.Bounds;
            Check("birth-path-keeps-old-dead-envelope-" + packed,
                VfxBirthPathContains(withPath, withoutPath.Minimum) && VfxBirthPathContains(withPath, withoutPath.Maximum),
                "The path extends the conservative live envelope while retaining the old dead mesh envelope.");
            Reject("birth-path-snapshot-unknown-" + packed, () => GpuParticleEmitterController.Restore(json.Insert(1, "\"unexpected\":0,")));
            Reject("birth-path-snapshot-duplicate-" + packed, () => GpuParticleEmitterController.Restore(json.Insert(1, "\"schemaVersion\":3,")));
            var invalid = JsonNode.Parse(json)!; invalid["options"]!["birthPath"]!["endTime"] = path.StartTime;
            Reject("birth-path-snapshot-invalid-duration-" + packed, () => GpuParticleEmitterController.Restore(invalid.ToJsonString()));
        }
        var legacyEffect = new GpuParticleEffectController(VfxCompositeOptions(), running: false);
        var flowEffect = new GpuParticleEffectController(VfxCurlOptions(), running: false);
        var effect = new GpuParticleEffectController(VfxBirthPathEffectOptions(), running: false);
        effect.Start("fire", 0); effect.Move("fire", .25f, new(4.35f, .1f, .5f)); effect.Burst("smoke", .125f, 1, 2);
        effect.Burst("sparks", .5f, 1, 2); effect.Seek(.75f);
        string effectJson = effect.Save(); using var effectDoc = JsonDocument.Parse(effectJson);
        using var oldEffectDoc = JsonDocument.Parse(legacyEffect.Save()); using var flowDoc = JsonDocument.Parse(flowEffect.Save());
        Check("birth-path-effect-schema-selection", oldEffectDoc.RootElement.GetProperty("schemaVersion").GetInt32() == 1
            && flowDoc.RootElement.GetProperty("schemaVersion").GetInt32() == 2 && effectDoc.RootElement.GetProperty("schemaVersion").GetInt32() == 3
            && GpuParticleEffectController.Restore(effectJson).Save() == effectJson && !legacyEffect.Save().Contains("birthPath", StringComparison.Ordinal)
            && !flowEffect.Save().Contains("birthPath", StringComparison.Ordinal),
            "No-flow/no-path keeps outer1; flow-only keeps outer2; a path explicitly owns outer3 without changing old input serialization.");
        effect.Pause(); float held = effect.Time; effect.Advance(.125f);
        effect.Step(.125f); var stepped = effect.Frame(); effect.Resume(); effect.Advance(.125f);
        Check("birth-path-shared-clock-playback", held == .75f && stepped.Time == .875f && stepped.Paused
            && effect.Time == 1 && effect.Frame().Emitters.All(e => e.Frame.Time == effect.Time),
            "One finite Effect clock governs all path-bearing emitters through pause, one step and resume.");
        Reject("birth-path-effect-snapshot-unknown", () => GpuParticleEffectController.Restore(effectJson.Insert(1, "\"unexpected\":0,")));
        var roots = JsonNode.Parse(effectJson)!;
        foreach (var row in roots["emitters"]!.AsArray()) row!["emitter"]!["options"]!["birthPath"] = null;
        Reject("birth-path-schema3-requires-path", () => GpuParticleEffectController.Restore(roots.ToJsonString()));
    }

    private static void VfxBirthPathCook(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string engineRoot, string output)
    {
        var fixture = new VfxCompositeFixture(new string('a', 64), VfxBirthPathEffectOptions());
        var built = job.Build(fixture.Compose, VfxTemporalProfile(), VfxTemporalFacts());
        Check("birth-path-public-effect-cook", built.Succeeded, string.Join(';', built.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var plan = built.RequirePlan(); File.WriteAllText(Path.Combine(output, "effect-plan.json"), ColorPipelineJson.Write(plan));
        Check("birth-path-no-new-history-or-packet", plan.InspectHistory().Length == 4 && fixture.Options.TotalCapacity == 32
            && fixture.Particles!.Packet.Extent == new RenderBufferExtent(8, 16)
            && plan.Passes.Where(p => p.Shader is not null).All(p => p.Shader!.Program.NativeFunctions.Length <= 32),
            "Birth-path constants fit the existing shared packet, global fixed mesh, four Histories and Native32 limit.");
        string legacy = Path.Combine(engineRoot, "artifacts/vfx-volume-flow/focused-v1/flow.dpv");
        if (File.Exists(legacy))
        {
            cooker.BeginJob(); var old = new VfxCompositeFixture(new string('a', 64), VfxCurlOptions());
            var oldBuild = job.Build(old.Compose, VfxTemporalProfile(), VfxTemporalFacts());
            Check("birth-path-null-flow-public-cook", oldBuild.Succeeded, string.Join(';', oldBuild.Diagnostics.Select(d => d.Message)));
            var baseline = DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacy)).ColorPipeline!;
            var hashes = baseline.Passes.Where(p => p.Shader is not null).ToDictionary(p => p.Shader!.Program.EntryPoint, p => p.Shader!.Manifest.SourceSha256);
            var shaders = oldBuild.RequirePlan().Passes.Where(p => p.Shader is not null).ToArray();
            Check("birth-path-null-old-generated-source-exact", shaders.Length == hashes.Count && shaders.All(p =>
                hashes.TryGetValue(p.Shader!.Program.EntryPoint, out string? hash) && p.Shader.Manifest.SourceSha256 == hash
                && !p.Shader.Program.NativeFunctions.Any(n => n.Name.StartsWith("particleBirthPath", StringComparison.Ordinal))),
                "Exact accepted flow.dpv generated Source hashes for the null-path recipe; the old-path oracle never invokes either path evaluator.");
        }
        cooker.BeginJob(); var magic = new MagicLabScene(new string('a', 64)); var magicBuild = job.Build(magic.Compose, VfxBirthPathMagicProfile(), VfxBirthPathMagicFacts());
        Check("birth-path-magic-public-cook", magicBuild.Succeeded, string.Join(';', magicBuild.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var magicPlan = magicBuild.RequirePlan(); File.WriteAllText(Path.Combine(output, "magic-plan.json"), ColorPipelineJson.Write(magicPlan));
        Check("birth-path-magic-finite-owned-input", magic.Options.Emitters.Count == 3 && magic.Options.TotalCapacity == 128
            && magic.Options.Emitters.Count(e => e.Geometry.Emitter.BirthPath is not null) == 1
            && magicPlan.InspectHistory().Length == 4 && GpuParticleEffectController.Restore(magic.Controller.Save()).Save() == magic.Controller.Save(),
            "One finite shot has a ballistic core, path-born afterglow, identified impact, three actual atlases and four existing Histories.");
    }

    // The existing independent timeline/ring/random oracle determines birth clocks and section origins.
    // Add only a double Bernstein offset at each retained birth; never use the current frame clock here.
    private static VfxCompositeBirth?[] VfxBirthPathReference(GpuParticleEffectOptions options, GpuParticleEffectFrame frame)
    {
        var births = VfxCompositeReference(options, frame);
        for (int slot = 0; slot < births.Length; slot++)
            if (births[slot] is { } birth && options.Emitters[birth.Emitter].Geometry.Emitter.BirthPath is { } path)
                births[slot] = birth with { Origin = birth.Origin + VfxBirthPathBernstein(path, birth.Time) };
        return births;
    }

    private static void VfxBirthPathGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var settings = new RenderPipelineSettings(192, 128, 192, 128); var paths = VfxVolumePaths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var fixture = new VfxCompositeFixture(report.BuildHash, VfxBirthPathEffectOptions()); var control = fixture.Controller;
        control.Start("fire", 0); control.Move("fire", .25f, new(4.35f, .1f, .5f)); control.Burst("smoke", .125f, 1, 2);
        control.Burst("sparks", .5f, 1, 2); control.Seek(.75f);
        var camera = VfxCompositeCamera(0, 0, 192, 128); using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device = session.DeviceInfo; var applied = job.TryApply(session, session.Revision, fixture.Frame(camera), "world", settings, effects, fixture.Compose, VfxTemporalProfile());
            AtmosphereTeardowns(applied, report); Check("birth-path-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Message)));
            var p = fixture.Particles!;
            void Update() => job.SetParameters(session, session.Revision, p.PassId, p.WithFrame(control.Frame()));
            void Draw() => session.Draw(fixture.Frame(camera).ToForwardFrameInput());
            void Verify(string name, GpuParticleEffectFrame? accepted = null) => VfxBirthPathStateOracle(name, fixture.Options, p, accepted ?? control.Frame(), camera, session.ReadPipelineTensor);
            Draw(); Verify("birth-path-rate-burst-move-cold-oracle");
            var accepted = control.Frame(); var oldCamera = camera; var birthRecords = session.ReadPipelineTensor(p.Births.ResourceId); var identities = session.ReadPipelineTensor(p.Velocities.ResourceId);
            control.Seek(.875f); Update(); camera = VfxCompositeCamera(.13f, .19f, 192, 128); Draw();
            Verify("birth-path-advance-rolled-current-oracle");
            VfxBirthPathPriorOracle(fixture, accepted, control.Frame(), session.ReadPipelineTensor);
            VfxBirthPathMotionOracle("birth-path-rolled-camera-material-motion", fixture, accepted, control.Frame(), oldCamera, camera, 192, 128, session.ReadPipelineImage);
            var nowBirths = session.ReadPipelineTensor(p.Births.ResourceId); var nowIds = session.ReadPipelineTensor(p.Velocities.ResourceId);
            int preserved = 0; bool exact = true;
            for (int slot = 0; slot < fixture.Options.TotalCapacity; slot++)
                if (identities[slot * 4 + 3] > 0 && identities[slot * 4 + 3] == nowIds[slot * 4 + 3])
                { preserved++; for (int c = 0; c < 4; c++) exact &= BitConverter.SingleToInt32Bits(birthRecords[slot * 4 + c]) == BitConverter.SingleToInt32Bits(nowBirths[slot * 4 + c]); }
            Check("birth-path-current-clock-never-moves-births", preserved >= 8 && exact,
                "Retained generations preserve exact xyz/w birth records while the path and Camera advance; retained=" + preserved);
            accepted = control.Frame(); var held = session.ReadPipelineTensor(p.PackedState.ResourceId); var packet = session.ReadPipelineTensor(p.Packet.ResourceId);
            control.Burst("smoke", .875f, 2, 2); Update(); Draw();
            Check("birth-path-sameclock-holds-event", SameBits(held, session.ReadPipelineTensor(p.PackedState.ResourceId)) && SameBits(packet, session.ReadPipelineTensor(p.Packet.ResourceId)),
                "A new same-clock event holds the accepted packet and birth records until the next advance.");
            Verify("birth-path-sameclock-accepted-oracle", accepted);
            control.Pause(); control.Advance(.125f); Update(); Draw();
            Check("birth-path-pause-holds-records", SameBits(held, session.ReadPipelineTensor(p.PackedState.ResourceId)), "Paused frame count never advances the birth path.");
            control.Step(.125f); Update(); camera = VfxCompositeCamera(-.17f, -.2f, 192, 128, true); Draw(); Verify("birth-path-step-orthographic-oracle");
            control.Burst("fire", 1, 3, 12); control.Step(.125f); Update(); Draw(); Verify("birth-path-ring-reuse-oracle");
            Check("birth-path-ring-replaces-generations", session.ReadPipelineTensor(p.Velocities.ResourceId).Where((_, i) => i < 8 * 4 && i % 4 == 3).All(v => v >= 25),
                "A larger identified burst replaces every eight-slot local generation with its independently scheduled birth clock.");
            control.Step(.25f); Update(); Draw(); Verify("birth-path-after-end-clamp-oracle");
            control.Seek(.375f); Update(); Draw(); Verify("birth-path-rewind-reconstructs-birth-clock");
            Check("birth-path-rewind-invalidates-prior", session.ReadPipelineTensor(p.Correspondence.ResourceId).Where((_, i) => i % 4 == 0).All(v => v == 0),
                "Finite timeline rewind reconstructs path-born particles and rejects old correspondence.");
            var normal = session.Draw(fixture.Frame(camera).ToForwardFrameInput());
            Check("birth-path-normal-transfer-zero", normal.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                "Ordinary GPU emission/Geometry/Temporal rendering transfers no image or particle records to the CPU.");
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "birth-path.dpv"), saved); File.WriteAllText(Path.Combine(output, "birth-path-input.json"), control.Save());
            var state = session.ReadPipelineTensor(p.PackedState.ResourceId); long revision = session.Revision;
            var histories = session.InspectColorHistory().Select(h => (h.Id, h.ReadBuffer, h.WriteBuffer)).ToArray();
            var rejected = job.TryApply(session, revision, fixture.Frame(camera), "world", settings, effects,
                c => { var color = fixture.Compose(c); _ = c.Resources.NumericHistory("invalid-fifth-history"); return color; }, VfxTemporalProfile());
            AtmosphereTeardowns(rejected, report);
            Check("birth-path-invalid-candidate-keeps-owner", !rejected.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
                && histories.SequenceEqual(session.InspectColorHistory().Select(h => (h.Id, h.ReadBuffer, h.WriteBuffer))),
                "Rejected candidate preserves accepted revision, all native History buffers and exact saved bytes.");
            Draw(); Check("birth-path-invalid-candidate-keeps-state", SameBits(state, session.ReadPipelineTensor(p.PackedState.ResourceId)), "The accepted owner continues after failed preparation.");
            var package = DevelopmentPipelinePackage.Load(saved);
            Check("birth-path-owned-three-atlas-defaults", package.MaterialPrograms!.Defaults.TryGetValue("effect-material", out var defaults) && defaults.Textures.Count == 3
                && fixture.Options.Emitters.All(e => defaults.Textures.Values.Any(t => t.ContentSha256 == e.Atlas.ContentSha256)), "Saved defaults own all three actual fixture atlases.");
            using var cold = package.CreateRenderer();
            try
            {
                var input = fixture.Frame(camera).ToForwardFrameInput(); input = input with { Scene = input.Scene with { Materials = input.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(input); VfxBirthPathStateOracle("birth-path-bindingless-cold-oracle", fixture.Options, p, control.Frame(), camera, cold.ReadPipelineTensor);
                Check("birth-path-bindingless-cold-exact", SameBits(state, cold.ReadPipelineTensor(p.PackedState.ResourceId))
                    && cold.ReadPipelineImage(fixture.View!.TransparentMotion.ResourceId).Where((_, i) => i % 4 == 3).All(v => v == 0),
                    "Owned constants and finite input reconstruct exact path-born state without incoming game bindings; the first prior Camera is invalid.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }

        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static void VfxBirthPathPriorOracle(VfxCompositeFixture fixture, GpuParticleEffectFrame previous,
        GpuParticleEffectFrame current, Func<string, float[]> read)
    {
        var old = VfxBirthPathReference(fixture.Options, previous); var now = VfxBirthPathReference(fixture.Options, current);
        var shape = read(fixture.Particles!.PreviousShape.ResourceId); var correspondence = read(fixture.Particles.Correspondence.ResourceId);
        double error = 0; int witnessed = 0;
        for (int slot = 0; slot < old.Length; slot++)
            if (old[slot] is { } born && now[slot] is { } next && born.Ordinal == next.Ordinal && correspondence[slot * 4] == 1)
            {
                var expected = VfxCompositeShape(fixture.Options, born, previous.Time);
                error = Math.Max(error, Vector3.Distance(expected.Center, new(shape[slot * 4], shape[slot * 4 + 1], shape[slot * 4 + 2])));
                error = Math.Max(error, Math.Abs(expected.Radius - shape[slot * 4 + 3])); witnessed++;
            }
        Check("birth-path-independent-prior-shape", witnessed >= 8 && error < .0006,
            "Previous geometry uses the same retained birth-clock offset plus prior age/size; correspondences=" + witnessed + " error=" + error);
    }

    private static void VfxBirthPathMagicGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var settings = new RenderPipelineSettings(192, 128, 192, 128); var paths = VfxVolumePaths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var magic = new MagicLabScene(report.BuildHash); const float time = 1.1f;
        var frame = magic.Frame(time, 192, 128); var input = frame.ToForwardFrameInput(); using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device = session.DeviceInfo; var applied = job.TryApply(session, session.Revision, frame, "world", settings, effects, magic.Compose, VfxBirthPathMagicProfile());
            AtmosphereTeardowns(applied, report); Check("birth-path-magic-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Message)));
            var p = magic.Particles!; job.SetParameters(session, session.Revision, p.PassId, p.WithFrame(magic.Controller.Frame())); session.Draw(input);
            VfxBirthPathStateOracle("birth-path-magic-shot-independent-oracle", magic.Options, p, magic.Controller.Frame(), input.Scene.Camera, session.ReadPipelineTensor);
            var core = VfxBirthPathReference(magic.Options, magic.Controller.Frame())[0]!.Value;
            var corePoint = VfxCompositeShape(magic.Options, core, time).Center;
            Check("birth-path-magic-core-and-trail-same-trajectory", Vector3.Distance(corePoint, VfxBirthPathBernstein(MagicLabScene.Path, time)) < .0002,
                "Independent ballistic core and Bernstein birth path agree at the authored shot clock.");
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "magic.dpv"), saved); File.WriteAllText(Path.Combine(output, "magic-input.json"), magic.Controller.Save());
            var package = DevelopmentPipelinePackage.Load(saved); var defaults = package.MaterialPrograms!.Defaults;
            Check("birth-path-magic-all-atlases-owned", saved.Length <= DevelopmentPipelinePackage.MaximumBytes
                && defaults.TryGetValue("magic-effect", out var binding) && binding.Textures.Count == 3
                && magic.Options.Emitters.All(e => binding.Textures.Values.Any(t => t.ContentSha256 == e.Atlas.ContentSha256 && t.Width == e.Atlas.Width && t.Height == e.Atlas.Height)),
                "Draw-time SaveCurrent owns all three actual magic atlases within unchanged 512KiB; bytes=" + saved.Length);
            string json = magic.Controller.Save(); using var doc = JsonDocument.Parse(json);
            Check("birth-path-magic-schema3-input", doc.RootElement.GetProperty("schemaVersion").GetInt32() == 3 && GpuParticleEffectController.Restore(json).Save() == json,
                "Fully owned schema3 input carries the path, finite shot/impact schedule and three exact texture payloads.");
            var state = session.ReadPipelineTensor(p.PackedState.ResourceId);
            using var cold = package.CreateRenderer();
            try
            {
                Check("birth-path-magic-fresh-cold-histories", cold.InspectColorHistory().Length == 4 && cold.InspectColorHistory().All(h => !h.Valid), "No GPU checkpoint or prior Camera is imported.");
                var noBindings = input with { Scene = input.Scene with { Materials = input.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(noBindings); VfxBirthPathStateOracle("birth-path-magic-bindingless-cold-oracle", magic.Options, p, magic.Controller.Frame(), input.Scene.Camera, cold.ReadPipelineTensor);
                var observed = cold.InspectMaterialPrograms().Single(m => m.MaterialId == "magic-effect");
                Check("birth-path-magic-bindingless-three-atlas-state", SameBits(state, cold.ReadPipelineTensor(p.PackedState.ResourceId))
                    && observed.DrawnForward && observed.Textures.Length == 3
                    && magic.Options.Emitters.All(e => observed.Textures.Any(t => t.ContentSha256 == e.Atlas.ContentSha256 && t.Image != 0 && t.ImageView != 0)),
                    "Bindingless fresh owner reconstructs exact finite birth records and real sampled atlas images from saved defaults.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            // Inspect just beyond every finite lifetime, avoiding exact endpoint
            // subtraction at 2.85f where one float ULP can leave age slightly below one.
            const float finished = 3.2f;
            var finishedFrame = magic.Frame(finished, 192, 128);
            job.SetParameters(session, session.Revision, p.PassId, p.WithFrame(magic.Controller.Frame()));
            var normal = session.Draw(finishedFrame.ToForwardFrameInput()); var transfer = session.LastReadbackObservation();
            var keys = session.ReadPipelineTensor(p.Keys.ResourceId); var centers = session.ReadPipelineTensor(p.Centers.ResourceId);
            var vertices = session.ReadPipelineTensor(p.Vertices.ResourceId); bool collapsed = true;
            for (int rank = 0; rank < magic.Options.TotalCapacity; rank++)
                for (int corner = 1; corner < 4; corner++)
                    for (int channel = 0; channel < 3; channel++)
                        collapsed &= vertices[(rank * 4 + corner) * 8 + channel] == vertices[rank * 4 * 8 + channel];
            Check("birth-path-magic-finite-end", keys.Where((_, i) => i % 4 == 3).All(v => v == 0)
                && centers.Where((_, i) => i % 4 == 3).All(v => v == 1) && collapsed && vertices.All(float.IsFinite)
                && normal.ColorRgba.Length == 0 && transfer is { HostMappedBytes: 0, Copies.Length: 0 },
                "At 3.2s the stopped trail, ballistic core, impact and padding all have live key0/age1 and collapsed zero-radius quads; ordinary rendering transferred no records.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }
    private static void VfxBirthPathStateOracle(string name,GpuParticleEffectOptions o,GpuParticleEffectComposition p,GpuParticleEffectFrame frame,ForwardCamera camera,Func<string,float[]> read)
    {
        var expected=VfxBirthPathReference(o,frame);int n=o.TotalCapacity,m=o.Emitters.Count;
        var births=read(p.Births.ResourceId);var velocities=read(p.Velocities.ResourceId);var packed=read(p.PackedState.ResourceId);
        var centers=read(p.Centers.ResourceId);var keys=read(p.Keys.ResourceId);var ranks=read(p.Ranks.ResourceId);var order=read(p.SortedSlots.ResourceId);var vertices=read(p.Vertices.ResourceId);
        var basis=VfxTemporalBasis(camera);var normal=Vector3.Normalize(Vector3.Cross(basis.Right,basis.Up));
        var midpoint=VfxTemporalUnproject(camera,new(.5f),.5f);if(Vector3.Dot(normal,midpoint-camera.Eye)>=0)normal=-normal;
        bool Alive(int slot)=>expected[slot] is{} b&&frame.Time-b.Time<o.Emitters[b.Emitter].Geometry.Emitter.LifetimeSeconds;
        float Depth(int slot)=>expected[slot] is{} b&&Alive(slot)?Vector3.Dot(VfxCompositeShape(o,b,frame.Time).Center-camera.Eye,-normal):0;
        int[] permutation=Enumerable.Range(0,n).OrderByDescending(Alive).ThenByDescending(Depth).ThenBy(s=>s).ToArray();
        bool packet=SameBits(VfxCompositePacketReference(o,frame),read(p.Packet.ResourceId));
        double stateError=0,geometryError=0;bool identities=true,sorting=true,inBounds=true,packing=true;
        Vector2[] corners=[new(-1,-1),new(1,-1),new(1,1),new(-1,1)];var bounds=o.GeometryBounds;
        for(int slot=0;slot<n;slot++)
        {
            int record=slot*4;var birth=expected[slot];identities&=velocities[record+3]==(birth is{} b?b.Identity(m):0);
            if(birth is{} born)
            {
                stateError=Math.Max(stateError,Vector3.Distance(born.Origin,new(births[record],births[record+1],births[record+2])));
                stateError=Math.Max(stateError,Math.Abs(born.Time-births[record+3]));
                stateError=Math.Max(stateError,Vector3.Distance(born.Velocity,new(velocities[record],velocities[record+1],velocities[record+2])));
                var shape=VfxCompositeShape(o,born,frame.Time);stateError=Math.Max(stateError,Vector3.Distance(shape.Center,new(centers[record],centers[record+1],centers[record+2])));
                stateError=Math.Max(stateError,Math.Abs(shape.Age-centers[record+3]));
            }
            else
            {
                identities&=births[record]==0&&births[record+1]==0&&births[record+2]==0&&births[record+3]==-86400
                    &&velocities[record]==0&&velocities[record+1]==0&&velocities[record+2]==0&&velocities[record+3]==0;
                stateError=Math.Max(stateError,Vector3.Distance(o.DeadPosition,new(centers[record],centers[record+1],centers[record+2])));
                stateError=Math.Max(stateError,Math.Abs(centers[record+3]-1));
            }
            for(int c=0;c<4;c++)packing&=BitConverter.SingleToInt32Bits(packed[slot*8+c])==BitConverter.SingleToInt32Bits(births[record+c])
                &&BitConverter.SingleToInt32Bits(packed[slot*8+4+c])==BitConverter.SingleToInt32Bits(velocities[record+c]);
        }
        for(int rank=0;rank<n;rank++)
        {
            int slot=permutation[rank],record=slot*4,id=expected[slot] is{} b?b.Identity(m):0;float alive=Alive(slot)?1:0;
            sorting&=order[rank*4]==slot&&order[rank*4+1]==id&&order[rank*4+2]==alive&&ranks[record]==rank
                &&keys[record+1]==slot&&keys[record+2]==id&&keys[record+3]==alive;
            if(Alive(slot))stateError=Math.Max(stateError,Math.Abs(keys[record]-Depth(slot)));
            for(int corner=0;corner<4;corner++)
            {
                int index=(rank*4+corner)*8;var point=new Vector3(vertices[index],vertices[index+1],vertices[index+2]);
                inBounds&=point.X>=bounds.Minimum.X&&point.Y>=bounds.Minimum.Y&&point.Z>=bounds.Minimum.Z&&point.X<=bounds.Maximum.X&&point.Y<=bounds.Maximum.Y&&point.Z<=bounds.Maximum.Z;
                if(expected[slot] is{} birth)
                {
                    var shape=VfxCompositeShape(o,birth,frame.Time);var aspect=o.Emitters[birth.Emitter].Geometry.Shape!.Aspect;
                    var local=VfxFireRotate(corners[corner]*aspect,shape.Angle)*shape.Radius;
                    geometryError=Math.Max(geometryError,Vector3.Distance(point,shape.Center+basis.Right*local.X+basis.Up*local.Y));
                }
                else geometryError=Math.Max(geometryError,Vector3.Distance(point,o.DeadPosition));
                geometryError=Math.Max(geometryError,Vector3.Distance(normal,new(vertices[index+3],vertices[index+4],vertices[index+5])));
                geometryError=Math.Max(geometryError,Math.Abs(vertices[index+6]-(rank*2+(corner is 1 or 2?1:0))));
                geometryError=Math.Max(geometryError,Math.Abs(vertices[index+7]-(corner>=2?1:0)));
            }
        }
        Check(name,packet&&identities&&sorting&&packing&&inBounds&&stateError<.0005&&geometryError<.0007
            &&births.All(float.IsFinite)&&velocities.All(float.IsFinite)&&vertices.All(float.IsFinite),
            "Independent finite-event birth-clock Bernstein/global-ID/local-generation shape/depth sort/quad oracle; state="+stateError+" geometry="+geometryError
            +" packet="+packet+" identities="+identities+" sorting="+sorting+" packing="+packing+" bounds="+inBounds);
    }

    private static void VfxBirthPathMotionOracle(string name,VfxCompositeFixture fixture,GpuParticleEffectFrame previous,GpuParticleEffectFrame current,
        ForwardCamera oldCamera,ForwardCamera camera,int width,int height,Func<string,float[]> read)
    {
        var now=VfxBirthPathReference(fixture.Options,current);var old=VfxBirthPathReference(fixture.Options,previous);
        var basis=VfxTemporalBasis(camera);var oldBasis=VfxTemporalBasis(oldCamera);
        var motion=read(fixture.View!.TransparentMotion.ResourceId);var guide=read(fixture.View.TransparentGuide.ResourceId);int count=0;double uvError=0,depthError=0;
        for(int pixel=0;pixel<width*height;pixel++)
        {
            int i=pixel*4,id=(int)guide[i+1];if(motion[i+3]!=1||guide[i+2]<.01f||id<1)continue;
            int e=(id-1)%fixture.Options.Emitters.Count,ordinal=(id-e-1)/fixture.Options.Emitters.Count;
            int offset=fixture.Options.Emitters.Take(e).Sum(x=>x.Geometry.Emitter.Capacity),slot=offset+ordinal%fixture.Options.Emitters[e].Geometry.Emitter.Capacity;
            if(now[slot] is not{} birth||old[slot] is not{} prior||birth.Ordinal!=ordinal||prior.Ordinal!=ordinal
                ||current.Epoch!=previous.Epoch||current.Emitters[e].Frame.Epoch!=previous.Emitters[e].Frame.Epoch)continue;
            var shape=VfxCompositeShape(fixture.Options,birth,current.Time);var before=VfxCompositeShape(fixture.Options,prior,previous.Time);
            if(shape.Radius<=0)continue;var aspect=fixture.Options.Emitters[e].Geometry.Shape!.Aspect;
            var uv=new Vector2((pixel%width+.5f)/width,(pixel/width+.5f)/height);var world=VfxTemporalUnproject(camera,uv,guide[i]);var delta=world-shape.Center;
            var plane=new Vector2(Vector3.Dot(delta,basis.Right),Vector3.Dot(delta,basis.Up));var local=VfxFireRotate(plane,-shape.Angle)/(shape.Radius*aspect);
            var oldPlane=VfxFireRotate(local*before.Radius*aspect,before.Angle);var point=before.Center+oldBasis.Right*oldPlane.X+oldBasis.Up*oldPlane.Y;
            var clip=Vector4.Transform(new Vector4(point,1),oldCamera.ViewProjection);var expectedUv=new Vector2(clip.X/clip.W,clip.Y/clip.W)*.5f+new Vector2(.5f);
            uvError=Math.Max(uvError,Vector2.Distance(expectedUv,new(motion[i],motion[i+1])));depthError=Math.Max(depthError,Math.Abs(clip.Z/clip.W-motion[i+2]));count++;
        }
        Check(name,count>=8&&uvError<.002&&depthError<.0001,
            "Independent birth-clock path/global-to-local identity, inverse current shape and prior Camera shape/basis predict actual transparent prior points; pixels="+count+" uv="+uvError+" depth="+depthError);
    }
}
