using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly ScreenSpaceEffectsOptions DeferredGuideOptions = new(256L * 1024 * 1024) { ReflectionThickness = .08f };
    private static readonly Vector3 DeferredGuideNormal = Vector3.Normalize(new(.55f, 0, .835f));
    private static readonly RenderTargetProfile DeferredGuideProfile = new("windows-deferred-screen", 1, "windows", ["deferred-surface-v1"]);

    private static RenderShaderDefinition DeferredGuideMaterial(bool target = false)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material);
        return b.BuildSurface(target ? "deferredGuideTarget" : "deferredGuideMirror", b.MaterialSurface() with {
            Normal = b.Uniform("surfaceNormal", target ? Vector3.UnitZ : DeferredGuideNormal, ShaderSemantic.WorldNormal).Expression,
            Roughness = b.Uniform("sourceRoughness", .08f).Expression,
            Emission = b.Graph.Constant(target ? new Vector3(2, .04f, .02f) : new Vector3(.15f, .2f, .25f), ShaderSemantic.LinearColor)
        });
    }

    private sealed class DeferredGuideFixture
    {
        internal readonly RenderSceneBuilder Builder = new();
        private readonly string hash;
        internal DeferredGuideFixture(string hash, bool owned = false)
        {
            this.hash = hash;
            var material = Input(hash).Scene.Materials[0];
            Builder.AddMesh(ForwardGeometry.Quad());
            Builder.AddMaterial(material with { Id = "plane", ProgramBinding = owned ? null : DeferredGuideMaterial().MaterialBinding("plane") });
            Builder.AddMaterial(material with { Id = "target", ProgramBinding = owned ? null : DeferredGuideMaterial(true).MaterialBinding("target") });
            Builder.AddInstance("plane", "quad", "plane", Matrix4x4.CreateScale(1.4f, 1.8f, 1) * Matrix4x4.CreateTranslation(-.6f, 0, 0), 0x80000000u, false);
            Builder.AddInstance("target", "quad", "target", Matrix4x4.CreateScale(.65f, 1, 1) * Matrix4x4.CreateTranslation(.5f, 0, .4f), 0xffffffffu, false);
            Builder.AddCamera("view", SfxCamera());
        }
        internal RenderSceneFrame Frame(int tick, float targetX = .5f, ForwardCamera? camera = null)
        {
            Builder.SetTransform("target", Matrix4x4.CreateScale(.65f, 1, 1) * Matrix4x4.CreateTranslation(targetX, 0, .4f));
            Builder.SetCamera("view", camera ?? SfxCamera());
            return Builder.BuildFrame(Input(hash).Binding with { Tick = tick }, "view", shadowEnabled: false);
        }
    }

    private static RenderColor DeferredGuideCompose(RenderAuthoringComposer c, Action<ScreenSpaceEffectsComposition> capture,
        ScreenSpaceEffectsOptions? options = null, RenderGBufferLayout? layout = null, bool invalidLighting = false)
    {
        var source = DeferredGuideSource(c, layout, invalidLighting);
        var screen = ScreenSpaceEffectsAuthoring.Build(c, source, "screen", options ?? DeferredGuideOptions);
        capture(screen); return screen.Output;
    }

    private static RenderDeferredOutputs DeferredGuideSource(RenderAuthoringComposer c, RenderGBufferLayout? layout = null, bool invalidLighting = false)
    {
        c.Material("plane", DeferredGuideMaterial()); c.Material("target", DeferredGuideMaterial(true));
        var lighting = new RenderGBufferLightingBuilder(layout ?? RenderGBufferLayout.Standard);
        var radiance = lighting.Graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        RenderGBufferLightingDefinition light;
        if (invalidLighting) {
            var divisor = lighting.Uniform("divisor", 1f);
            light = lighting.BuildRadiance("badGuideEmission", lighting.Graph.Scale(lighting.Surface.Emission,
                lighting.Graph.Divide(lighting.Graph.Constant(1f), divisor.Expression)), false).WithParameter(divisor, 0f);
        } else light = lighting.BuildRadiance("guideEmission", radiance);
        return c.Deferred("geometry", "world", "view", light, 256L * 1024 * 1024);
    }

    // Requested diagnostic records are a separate small public composition. They cannot consume
    // the production composition's unchanged 17-pass History budget or be silently discarded.
    private static RenderColor DeferredGuideDiagnosticCompose(RenderAuthoringComposer c, RenderGBufferLayout? layout = null)
    {
        var source = DeferredGuideSource(c, layout);
        var motion = new RenderShaderBuilder(RenderShaderKind.Compute); var uv = motion.Graph.Input<ShaderFloat2>("uv");
        c.Compute("raw-motion", c.Resources.StorageBuffer("raw-motion", RenderBufferExtent.Render),
            motion.Build("deferredGuideMotion", motion.Graph.SampleMotion(motion.Motion("motion", source.Motion), uv)));
        var rough = new RenderShaderBuilder(RenderShaderKind.Compute); var ruv = rough.Graph.Input<ShaderFloat2>("uv");
        c.Compute("raw-roughness", c.Resources.StorageBuffer("raw-roughness", RenderBufferExtent.Render),
            rough.Build("deferredGuideRoughness", rough.Graph.Compose(rough.Graph.Broadcast(
                rough.Graph.SampleRoughness(rough.Roughness("roughness", source.Roughness), ruv)), rough.Graph.Constant(1f))));
        var normal = new RenderShaderBuilder(RenderShaderKind.Compute); var nuv = normal.Graph.Input<ShaderFloat2>("uv");
        normal.Graph.RegisterNative(new("packNormalRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal)], "float4(normal,1)", [ShaderStage.Compute], []));
        c.Compute("raw-normal", c.Resources.StorageBuffer("raw-normal", RenderBufferExtent.Render),
            normal.Build("deferredGuideNormal", normal.Graph.Call<ShaderFloat4>("packNormalRecord", null,
                ShaderValue.From(normal.Graph.SampleNormal(normal.Normal("normal", source.Normal), nuv)))));
        return source.Color;
    }

    private static int DeferredGuideRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool present = false;
        for (int i = 0; i < args.Length; i++) {
            if (args[i] == "--present") { present = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try {
            AuthoringCatalogCpuChecks();
            DeferredGuideGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report, present);
            report.Status = "passed"; report.GpuStatus = "passed";
        } catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static void DeferredGuideGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report, bool present)
    {
        var material = cooker.CookMaterial(DeferredSurface()).Package;
        var paths = DeferredPaths(shaders, material); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(TemporalWidth, TemporalHeight, TemporalWidth, TemporalHeight);
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects);
        using var diagnostic = job.CreateSession(paths, settings, effects);
        report.Device = session.DeviceInfo; var fixture = new DeferredGuideFixture(report.BuildHash); ScreenSpaceEffectsComposition? screen = null;
        try {
            var applied = job.TryApply(session, session.Revision, fixture.Frame(0), "world", settings, effects,
                c => DeferredGuideCompose(c, s => screen = s), DeferredGuideProfile);
            DeferredGuideApplicationTeardowns(applied, report);
            Check("df-guide-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public Deferred output supplies explicit guides to the existing helper.");
            var declaration = screen!;
            Check("df-guide-public-composition", applied.Build!.RequirePlan().InspectHistory().Length == 4 && declaration.Passes.Count == 12 && declaration.Source is RenderDeferredOutputs,
                "The same public Hi-Z/AO16/SSR16+4/spatial/temporal composition retains all producers and four History declarations.");
            Reject("df-guide-legacy-forward-source-refusal", () => _ = declaration.Scene);
            var diagnosticApplied = job.TryApply(diagnostic, diagnostic.Revision, fixture.Frame(0), "world", settings, effects,
                c => DeferredGuideDiagnosticCompose(c), DeferredGuideProfile);
            DeferredGuideApplicationTeardowns(diagnosticApplied, report);
            Check("df-guide-small-diagnostic-apply", diagnosticApplied.Applied, diagnosticApplied.Diagnostics.FirstOrDefault()?.Code ?? "Raw Motion/Roughness records use a separate small declared composition.");
            DeferredGuideFrames(session, diagnostic, fixture, declaration);
            DeferredGuideNegativeNormal(diagnostic, fixture, cooker);
            long revision = session.Revision; var histories = session.InspectColorHistory(); var aoPixels = session.ReadColorHistory("screen-ao-history"); var motion = session.InspectRenderMotion()!;
            var invalid = job.TryApply(session, revision, fixture.Frame(15), "world", settings, effects,
                c => DeferredGuideCompose(c, _ => { }, invalidLighting: true), DeferredGuideProfile);
            DeferredGuideApplicationTeardowns(invalid, report);
            Check("df-guide-failed-candidate-retains", !invalid.Applied && invalid.Diagnostics.Single().Code == "DEFERRED_LIGHTING_NONFINITE_RESULT"
                && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 } && session.Revision == revision && session.ReadColorHistory("screen-ao-history").SequenceEqual(aoPixels)
                && session.InspectRenderMotion()!.Frames == motion.Frames && session.InspectColorHistory().Select(h => (h.Frames, h.ReadBuffer)).SequenceEqual(histories.Select(h => (h.Frames, h.ReadBuffer))),
                "A nonfinite lighting candidate leaves accepted guide-dependent History, Motion and Revision untouched: " + string.Join(",", invalid.Diagnostics.Select(d => d.Code)));
            var parameter = declaration.Passes["ao-resolved"]; int cooks = cooker.CookCount; long created = session.Resources().Created;
            job.SetParameters(session, session.Revision, parameter.Id, parameter.Definition.WithParameter(parameter.Parameters["weight"], .7f));
            Check("df-guide-values-no-cook", cooker.CookCount == cooks && session.Resources().Created == created, "History weight changes reuse accepted Shader/native products.");
            byte[] payload = job.SaveCurrent(session); string payloadPath = Path.Combine(output, "guides.dpv"); File.WriteAllBytes(payloadPath, payload);
            var package = DevelopmentPipelinePackage.Load(payload);
            Check("df-guide-owned-budget", payload.Length <= DevelopmentPipelinePackage.MaximumBytes && package.Deferred is not null && package.ColorPipeline!.InspectHistory().Length == 4,
                "Owned Deferred/guide/16+4 screen composition saves within the unchanged limit: " + payload.Length + " bytes.");
            Check("df-guide-current-value-owned", package.ColorPipeline!.Inspect().Single(p => p.Id == parameter.Id).Uniforms["weight"][0] == .7f, "Current author parameter is saved, while GPU History pixels are not.");
            byte[] cold;
            using (var restored = package.CreateRenderer()) {
                Check("df-guide-owned-initial-cold", restored.InspectColorHistory().All(h => !h.Valid && h.Frames == 0) && restored.InspectRenderMotion() is null, "Owned restore begins with cold History and no prior completed Camera/pose.");
                cold = restored.CaptureComposition(new DeferredGuideFixture(report.BuildHash, true).Frame(0), "world").ColorRgba;
                Check("df-guide-owned-cold-reaccumulates", restored.InspectColorHistory().All(h => h.Frames == 1) && restored.InspectRenderMotion() is { Frames: 1, ReprojectionValid: false }, "First successful redraw stores current guides/signals and begins rigid Motion cold.");
                restored.Dispose(); report.Teardowns.Add(restored.Resources());
            }
            DeferredGuideChild(output, report.BuildHash, cold);
            // Repacking is an authored layout change, rather than a hardcoded normal-plane assumption.
            var control = new DeferredGuideFixture(report.BuildHash);
            var repacked = job.TryApply(session, session.Revision, control.Frame(0), "world", settings, effects,
                c => DeferredGuideCompose(c, _ => { }, DeferredGuideOptions with { AmbientOcclusionHistoryWeight = .7f }, GBufferRepacked()), DeferredGuideProfile);
            DeferredGuideApplicationTeardowns(repacked, report);
            Check("df-guide-repacked-candidate", repacked.Applied, repacked.Diagnostics.FirstOrDefault()?.Code ?? "Repacked geometry accepted.");
            var repackedDiagnostic = job.TryApply(diagnostic, diagnostic.Revision, control.Frame(0), "world", settings, effects,
                c => DeferredGuideDiagnosticCompose(c, GBufferRepacked()), DeferredGuideProfile);
            DeferredGuideApplicationTeardowns(repackedDiagnostic, report);
            Check("df-guide-repacked-diagnostic-apply", repackedDiagnostic.Applied, repackedDiagnostic.Diagnostics.FirstOrDefault()?.Code ?? "Repacked raw records accepted.");
            var repackedFrame = session.Capture(control.Frame(0).ToForwardFrameInput());
            diagnostic.Capture(control.Frame(0).ToForwardFrameInput());
            Check("df-guide-repacked-cold-color", repackedFrame.ColorRgba.SequenceEqual(cold), "Author-selected attachment/channel packing produces identical cold screen-effects pixels.");
            DeferredGuidePixelOracle(session, "df-guide-repacked", diagnostic);
            File.WriteAllBytes(Path.Combine(output, "repacked.dpv"), job.SaveCurrent(session));
            session.Dispose(); report.Teardowns.Add(session.Resources()); diagnostic.Dispose(); report.Teardowns.Add(diagnostic.Resources());
            Check("df-guide-normal-reclaimed", report.Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0), "All observed accepted/candidate/owned renderer resources are reclaimed.");
            if (present) {
                var displayFixture = new DeferredGuideFixture(report.BuildHash, true); int tick = 0;
                int result = GpuSharingProbe.Run(["producer", "--payload", payloadPath, "--output", Path.Combine(output, "present")], () => displayFixture.Frame(++tick).ToForwardFrameInput());
                Check("df-guide-1080p-present", result == 0, "Owned guide/temporal composition reaches actual 1920x1080 shared Present with zero normal image CPU transfer.");
            }
        } finally { session.Dispose(); if (!report.Teardowns.Any(t => t == session.Resources())) report.Teardowns.Add(session.Resources()); diagnostic.Dispose(); if (!report.Teardowns.Any(t => t == diagnostic.Resources())) report.Teardowns.Add(diagnostic.Resources()); }
    }

    private static void DeferredGuideApplicationTeardowns(RenderAuthoringApplyResult applied, PipelineReport report)
    {
        if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
        if (applied.Application?.CandidateTeardown is { } candidate) report.Teardowns.Add(candidate);
    }

    private static void DeferredGuideNegativeNormal(PipelineDevelopmentSession diagnostic, DeferredGuideFixture fixture, ShaderDevelopmentCooker cooker)
    {
        var negative = Vector3.Normalize(new Vector3(-.55f, 0, .835f));
        var binding = DeferredGuideMaterial().MaterialBinding("plane").WithUniforms(new Dictionary<string, float[]> {
            { "surfaceNormal", [negative.X, negative.Y, negative.Z] }, { "sourceRoughness", [.08f] }
        });
        var input = fixture.Frame(8).ToForwardFrameInput();
        input = input with { Scene = input.Scene with { Materials = input.Scene.Materials.Select(m => m.Id == "plane" ? m with { ProgramBinding = binding } : m).ToArray() } };
        int cooks = cooker.CookCount; long created = diagnostic.Resources().Created;
        diagnostic.Capture(input);
        long createdAfterDraw = diagnostic.Resources().Created;
        var ids = diagnostic.ReadDeferredGBuffer("objectId").ObjectIds;
        var normal = diagnostic.ReadPipelineTensor("user-buffer-raw-normal"); var roughness = diagnostic.ReadPipelineTensor("user-buffer-raw-roughness");
        Check("df-guide-negative-normal-numeric", Enumerable.Range(0, ids.Length).Where(i => ids[i] == 0x80000000u).All(i => {
            int o = i * 4; return normal[o] < 0 && Vector3.Distance(negative, new(normal[o], normal[o + 1], normal[o + 2])) < .003f && MathF.Abs(roughness[o] - .08f) < .003f;
        }) && ids.Count(id => id == 0x80000000u) > 100 && cooker.CookCount == cooks,
            "The owned numeric guide preserves negative World Normal components and Roughness .08 (not alpha one) after a same-program Material value edit; no re-Cook.");
        // The first requested G-buffer ROI may allocate diagnostic staging; the normal draw preceded it.
        Check("df-guide-negative-normal-value-reuse", createdAfterDraw == created, "Current negative-normal drawing reuses the accepted native resources; subsequent requested ROI staging is separate.");
    }

    private static (float[] Depth, uint[] Ids) DeferredGuidePixelOracle(PipelineDevelopmentSession session, string name, PipelineDevelopmentSession diagnostic)
    {
        var before = session.InspectDeferredGeometry(); var motionBefore = session.InspectRenderMotion()!.Frames;
        var depth = session.ReadDeferredGBuffer("depth").Values; var ids = session.ReadDeferredGBuffer("objectId").ObjectIds;
        var plan = session.ExportColorPipeline(); var layout = plan.Deferred!.Layout;
        var planes = layout.Attachments.ToDictionary(a => a.Id, a => session.ReadDeferredGBuffer(a.Id).Values);
        float Field(RenderGBufferChannel field, int pixel) { var at = layout.Find(field); return planes[layout.Attachments[at.Attachment].Id][pixel * 4 + at.Component]; }
        var expected = new float[depth.Length * 4]; var roughness = new float[expected.Length]; var identity = new float[expected.Length]; var hdr = session.ReadPipelineTensor("extracted");
        int planeCount = 0, targetCount = 0; float radianceError = 0;
        for (int p = 0; p < depth.Length; p++) {
            int o = p * 4; expected[o] = depth[p];
            expected[o + 1] = Field(RenderGBufferChannel.NormalX, p); expected[o + 2] = Field(RenderGBufferChannel.NormalY, p); expected[o + 3] = Field(RenderGBufferChannel.NormalZ, p);
            roughness[o] = roughness[o + 1] = roughness[o + 2] = Field(RenderGBufferChannel.Roughness, p); roughness[o + 3] = 1;
            if (ids[p] != 0 && depth[p] < 1) { identity[o] = ids[p] & 65535; identity[o + 1] = ids[p] >> 16; identity[o + 3] = 1; }
            Vector3 normal = ids[p] == 0x80000000u ? DeferredGuideNormal : ids[p] == 0xffffffffu ? Vector3.UnitZ : Vector3.Zero;
            if (ids[p] == 0x80000000u) planeCount++; if (ids[p] == 0xffffffffu) targetCount++;
            if (ids[p] != 0) {
                CheckNormal(normal, new(expected[o + 1], expected[o + 2], expected[o + 3]));
                var emission = ids[p] == 0xffffffffu ? new Vector3(2, .04f, .02f) : new Vector3(.15f, .2f, .25f);
                radianceError = MathF.Max(radianceError, Vector3.Distance(emission, new(hdr[o], hdr[o + 1], hdr[o + 2])));
            }
        }
        void CheckNormal(Vector3 wanted, Vector3 actual) { if (Vector3.Distance(wanted, actual) > .003f) throw new RenderContractException("VERIFY_DEFERRED_GUIDE_AUTHORED_NORMAL"); }
        Close(name + "-surface-record", expected, session.ReadPipelineTensor("user-buffer-screen-guide"));
        Close(name + "-roughness-record", roughness, diagnostic.ReadPipelineTensor("user-buffer-raw-roughness"));
        Close(name + "-exact-identity", identity, session.ReadPipelineTensor("user-buffer-screen-identity"));
        Check(name + "-authored-source", planeCount > 100 && targetCount > 50 && radianceError < .003f,
            "HDR reads the declared emission-only lighting and Surface guide reads the actual G-buffer; plane/target pixels=" + planeCount + "/" + targetCount + ", HDR max=" + radianceError + ".");
        for (int level = 0; level < DeferredGuideOptions.HierarchyLevels; level++) {
            var hierarchy = DepthHierarchyOracle(depth, new(TemporalWidth, TemporalHeight), level);
            Close(name + "-hiz-level-" + level, hierarchy, session.ReadPipelineTensor("user-buffer-screen-hiz-" + level));
        }
        Check(name + "-retained-read-no-advance", session.InspectDeferredGeometry().DrawRevision == before.DrawRevision && session.InspectRenderMotion()!.Frames == motionBefore,
            "Requested guide/G-buffer/Tensor readback does not redraw Surface or advance Motion.");
        return (depth, ids);
    }

    private static void DeferredGuideFrames(PipelineDevelopmentSession session, PipelineDevelopmentSession diagnostic, DeferredGuideFixture fixture, ScreenSpaceEffectsComposition screen)
    {
        float[] Tensor(string role, bool color = false) => session.ReadPipelineTensor((color ? "user-color-screen-" : "user-buffer-screen-") + role);
        var previous = fixture.Frame(0).ToForwardFrameInput(); var initial = session.Capture(previous); diagnostic.Capture(previous);
        var source = DeferredGuidePixelOracle(session, "df-guide-cold", diagnostic);
        DepthHierarchyCompare("df-guide-hiz-independent", source.Depth, new(TemporalWidth, TemporalHeight), screen.DepthHierarchy.ToArray(), session.ReadPipelineTensor);
        var oldGuide = Tensor("guide"); var oldIds = Tensor("identity"); var oldAo = Tensor("ao-resolved"); var oldReflection = Tensor("reflection-resolved", true);
        Close("df-guide-cold-ao", Tensor("ao-spatial"), oldAo); Close("df-guide-cold-reflection", Tensor("reflection-spatial", true), oldReflection);
        int occluded = Tensor("ao-raw").Where((_, i) => i % 4 == 0).Count(v => v < .995f);
        int hits = Tensor("reflection-raw", true).Where((_, i) => i % 4 == 3).Count(v => v > 0);
        Check("df-guide-real-screen-signals", occluded > 0 && hits > 0, "Real G-buffer AO occluded=" + occluded + "; SSR hits=" + hits + ".");
        for (int step = 1; step <= 3; step++) {
            var camera = step == 1 ? SfxCamera() : CameraJitter.ApplyPixels(SfxCamera(), new(.25f, -.3f), TemporalWidth, TemporalHeight);
            var current = fixture.Frame(step, step == 3 ? 1.8f : step == 2 ? .58f : .5f, camera).ToForwardFrameInput(); session.Capture(current); diagnostic.Capture(current);
            var actual = DeferredGuidePixelOracle(session, "df-guide-frame-" + step, diagnostic);
            var motion = TemporalMotionOracle(current, previous, actual.Depth, actual.Ids);
            Close("df-guide-rigid-motion-independent-" + step, motion, diagnostic.ReadPipelineTensor("user-buffer-raw-motion"));
            var guide = Tensor("guide"); var ids = Tensor("identity"); var rawAo = Tensor("ao-raw"); var rawReflection = Tensor("reflection-raw", true);
            var spatialAo = Tensor("ao-spatial"); var spatialReflection = Tensor("reflection-spatial", true);
            Close("df-guide-spatial-ao-independent-" + step, QualityFilterOracle(rawAo, guide, ids, camera, false, DeferredGuideOptions.SpatialDepthTolerance, TemporalWidth, TemporalHeight), spatialAo);
            Close("df-guide-spatial-reflection-independent-" + step, QualityFilterOracle(rawReflection, guide, ids, camera, true, DeferredGuideOptions.SpatialDepthTolerance, TemporalWidth, TemporalHeight), spatialReflection);
            var expected = TemporalEffectsOracle(guide, ids, spatialAo, spatialReflection, oldGuide, oldIds, oldAo, oldReflection, motion);
            var resolvedAo = Tensor("ao-resolved"); var resolvedReflection = Tensor("reflection-resolved", true);
            Close("df-guide-temporal-ao-independent-" + step, expected.Ao, resolvedAo);
            Close("df-guide-temporal-reflection-independent-" + step, expected.Reflection, resolvedReflection);
            Check("df-guide-matching-history-" + step, expected.Accepted > 100, "Independent same-donor decision accepts " + expected.Accepted + " pixels.");
            Check("df-guide-current-ssr-miss-" + step, Enumerable.Range(0, rawReflection.Length / 4).Where(i => rawReflection[i * 4 + 3] == 0).All(i => resolvedReflection.AsSpan(i * 4, 4).SequenceEqual(new float[4])), "Current SSR misses remain empty after spatial and temporal filtering.");
            Check("df-guide-history-stores-" + step, session.ReadColorHistory("screen-guide-history").SequenceEqual(guide) && session.ReadColorHistory("screen-identity-history").SequenceEqual(ids)
                && session.ReadColorHistory("screen-ao-history").SequenceEqual(resolvedAo) && session.ReadColorHistory("screen-reflection-history").SequenceEqual(resolvedReflection), "All stores contain the completed same G-buffer frame.");
            previous = current; oldGuide = guide; oldIds = ids; oldAo = resolvedAo; oldReflection = resolvedReflection;
        }
        var replacement = previous with { Binding = previous.Binding with { Tick = 4 }, Scene = previous.Scene with { Instances = previous.Scene.Instances.Select(i => i.ObjectId == 0x80000000u ? i with { MotionIdentity = i.MotionIdentity + "-replacement" } : i).ToArray() } };
        session.Capture(replacement); diagnostic.Capture(replacement); var replacementSource = DeferredGuidePixelOracle(session, "df-guide-registration", diagnostic);
        var replacedMotion = TemporalMotionOracle(replacement, previous, replacementSource.Depth, replacementSource.Ids);
        var replaced = TemporalEffectsOracle(Tensor("guide"), Tensor("identity"), Tensor("ao-spatial"), Tensor("reflection-spatial", true), oldGuide, oldIds, oldAo, oldReflection, replacedMotion);
        Check("df-guide-new-registration-rejected", Enumerable.Range(0, replacementSource.Ids.Length).Where(i => replacementSource.Ids[i] == 0x80000000u).All(i => replaced.Decision[i * 4 + 2] == 0), "Reusing exact uint identity with a new registration does not borrow the previous pose/history.");
        Close("df-guide-registration-ao-independent", replaced.Ao, Tensor("ao-resolved"));
        var cut = replacement with { Binding = replacement.Binding with { Tick = 5 }, TemporalResetReason = "camera-cut" }; session.Capture(cut); diagnostic.Capture(cut);
        Close("df-guide-cut-ao-cold", Tensor("ao-spatial"), Tensor("ao-resolved")); Close("df-guide-cut-reflection-cold", Tensor("reflection-spatial", true), Tensor("reflection-resolved", true));
        Check("df-guide-cut-resets-all", session.InspectColorHistory().All(h => h.Frames == 1) && session.InspectRenderMotion() is { Frames: 1, ReprojectionValid: false }, "A declared cut resets all four History slots and Motion together.");
        long created = session.Resources().Created; var drawn = session.Draw(cut with { Binding = cut.Binding with { Tick = 6 }, TemporalResetReason = null });
        Check("df-guide-steady-gpu-only", drawn.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.Resources().Created == created, "Steady Deferred guide/Temporal drawing creates no native resource and transfers no image to CPU.");
        Check("df-guide-execution-no-forward", drawn.Graph.Passes.All(p => p.Id is not ("forward-pass" or "shadow-pass" or "extract-pass")) && drawn.Graph.Passes.Any(p => p.Id == "gbuffer-geometry-raster"), "Screen guide readers are backed by declared G-buffer geometry, with no legacy lit Forward pass.");
    }

    private static void DeferredGuideChild(string output, string hash, byte[] expected)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (RuntimeFeature.IsDynamicCodeSupported) start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll"));
        foreach (string a in new[] { "deferred-guides-restore", "--payload", Path.Combine(output, "guides.dpv"), "--output", Path.Combine(output, "restored"), "--build-hash", hash }) start.ArgumentList.Add(a);
        using var child = Process.Start(start)!; var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync(); child.WaitForExit();
        File.WriteAllText(Path.Combine(output, "child.stdout.log"), stdout.GetAwaiter().GetResult()); File.WriteAllText(Path.Combine(output, "child.stderr.log"), stderr.GetAwaiter().GetResult());
        Check("df-guide-owned-another-pid", child.Id != Environment.ProcessId && child.ExitCode == 0 && File.ReadAllBytes(Path.Combine(output, "restored/color.rgba")).SequenceEqual(expected), "A different PID redraws exact cold guide-dependent pixels from owned products without Cook/fixed author paths.");
    }
    private static int DeferredGuideRestore(string[] args)
    {
        var options = new Dictionary<string, string>(); for (int i = 0; i < args.Length; i++) { if (i + 1 >= args.Length || !options.TryAdd(args[i], args[++i])) return 2; }
        try {
            string output = options["--output"]; if (Directory.Exists(output)) return 2; Directory.CreateDirectory(output);
            using var renderer = DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"])).CreateRenderer();
            File.WriteAllBytes(Path.Combine(output, "color.rgba"), renderer.CaptureComposition(new DeferredGuideFixture(options["--build-hash"], true).Frame(0), "world").ColorRgba);
            renderer.Dispose(); var resources = renderer.Resources(); File.WriteAllText(Path.Combine(output, "resources.json"), JsonSerializer.Serialize(resources, PipelineJson.Default.ForwardNativeResources));
            return resources.Live == 0 && resources.AllocationBytes == 0 ? 0 : 1;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
