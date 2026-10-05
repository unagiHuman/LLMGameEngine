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
    private static readonly RenderLight ProbeCaptureSun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(.8f, 0, 1)), Vector3.One, 1, true);
    private static readonly Vector3 ProbeCaptureDirect = new(.6f, .45f, .3f), ProbeCaptureCasterEmission = new(.07f, .11f, .17f);
    private static Matrix4x4 ProbeCaptureProjection(float width)
    {
        var projection = Matrix4x4.CreateOrthographic(width, width, .1f, 12);
        projection.M22 = -projection.M22;
        return Matrix4x4.CreateLookAt(ProbeCaptureSun.DirectionToLight * 6, Vector3.Zero, Vector3.UnitY) * projection;
    }
    private static RenderDirectionalShadow ProbeCaptureMap(bool cascades, int pcf) => cascades
        ? new("probeMaps", "world", ProbeCaptureSun, ForwardCamera.Patch,
            [new("near", ProbeCaptureProjection(6), 32, .1f, 3, .001f, pcf),
             new("middle", ProbeCaptureProjection(7), 48, 3, 5, .001f, pcf),
             new("far", ProbeCaptureProjection(8), 64, 5, 8, .001f, pcf)], .2f)
        : new("probeMaps", "world", ProbeCaptureSun, ProbeCaptureProjection(6), 64, .001f, pcf);

    private static RenderShaderDefinition ProbeCaptureMaterial(RenderDirectionalShadow? shadow, bool room)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var s = b.MaterialSurface();
        var visibility = shadow is null ? g.Constant(1f) : g.ShadowVisibility(b.Shadow("sunDepth", shadow), g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition));
        g.RegisterNative(new("probeCaptureLambert", ShaderValueType.Float, ShaderSemantic.None,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "max(dot(n,float3(0.6246950475544243,0,0.7808688094430304)),0)", [ShaderStage.Fragment], []));
        var lambert = g.Call<ShaderFloat>("probeCaptureLambert", null, ShaderValue.From(s.Normal));
        var emission = g.Constant(ProbeCaptureCasterEmission, ShaderSemantic.LinearColor);
        if (room)
        {
            g.RegisterNative(new("probeCaptureEmission", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
                "float3(2+3*max(-n.x,0)+6*max(n.x,0),1+5*max(-n.y,0)+8*max(n.y,0),0.5+7*max(-n.z,0)+10*max(n.z,0))", [ShaderStage.Fragment], []));
            emission = g.Call<ShaderFloat3>("probeCaptureEmission", null, ShaderValue.From(s.Normal));
        }
        return b.BuildSurface(room ? "probeCaptureRoom" : "probeCaptureCaster", s with {
            LightingRadiance = g.Scale(g.Constant(ProbeCaptureDirect, ShaderSemantic.LinearColor), g.Multiply(lambert, visibility)), Emission = emission });
    }
    private static RenderSceneFrame ProbeCaptureScene(string hash, RenderShaderDefinition room, RenderShaderDefinition caster)
    {
        var scene = StaticProbeRoomScene(hash, room); var b = new RenderSceneBuilder();
        b.AddMesh(scene.ToForwardFrameInput().Scene.Meshes[0]); b.AddMesh(ForwardGeometry.Quad(z: 0));
        b.AddMaterial(Input(hash).Scene.Materials[0] with { Id = "room", ProgramBinding = room.MaterialBinding("room") });
        b.AddMaterial(Input(hash).Scene.Materials[0] with { Id = "caster", ProgramBinding = caster.MaterialBinding("caster") });
        b.AddInstance("room", "roomMesh", "room", Matrix4x4.CreateScale(2), 1, false);
        b.AddInstance("caster", "quad", "caster", Matrix4x4.CreateScale(.7f, .7f, 1) * Matrix4x4.CreateTranslation(.15f, 0, -1), 2, true);
        return b.AddCamera("view", ForwardCamera.Patch).BuildFrame(Input(hash).Binding, "view", shadowEnabled: false);
    }
    private static ForwardFrameInput ProbeCaptureWithoutCasterShadow(ForwardFrameInput input) => input with {
        Scene = input.Scene with { Instances = input.Scene.Instances.Select(i => i with { CastShadow = false }).ToArray() } };
    private static int ShadowProbeCaptureRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++) {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try {
            StaticProbeCameraChecks(); AuthoringCatalogCpuChecks();
            Check("probe-shadow-default-explicit", !ProbeTestOptions("default", Vector3.Zero).IncludeDeclaredShadows, "Existing capture keeps explicit Shadow rejection by default.");
            if (gpu) { ShadowProbeCaptureGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report); report.GpuStatus = "passed"; }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static void ShadowProbeCaptureGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(ProbeTestSize, ProbeTestSize, ProbeTestSize, ProbeTestSize); var job = new RenderAuthoringJob(cooker);
        var bake = new StaticDiffuseProbeBakeJob(); StaticSpecularProbe? final = null;
        foreach (bool cascades in new[] { false, true }) foreach (int pcf in new[] { 0, 1 })
        {
            string mode = (cascades ? "cascade" : "single") + "-" + pcf; string folder = Path.Combine(output, mode); Directory.CreateDirectory(folder);
            using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
            if (!cascades && pcf == 0) {
                var clearRoom = ProbeCaptureMaterial(null, true); var clearCaster = ProbeCaptureMaterial(null, false);
                var clearScene = ProbeCaptureScene(report.BuildHash, clearRoom, clearCaster);
                var clearApply = job.TryApply(session, session.Revision, clearScene, "world", settings, effects, c => {
                    c.Material("room", clearRoom); c.Material("caster", clearCaster); return c.Forward("scene", "world", "view").Color;
                }, RenderTargetProfile.WindowsLight);
                Check("probe-shadow-free-source-apply", clearApply.Applied, clearApply.Diagnostics.FirstOrDefault()?.Code ?? "Existing source path.");
                if (clearApply.Application?.PreviousTeardown is { } initial) report.Teardowns.Add(initial);
                var clearPackage = DevelopmentPipelinePackage.Load(job.SaveCurrent(session)); var clearOptions = ProbeTestOptions("default", Vector3.Zero);
                StaticProbeReject("shadow-producer-required", () => bake.Bake(clearPackage, clearScene.ToForwardFrameInput(), clearOptions with { IncludeDeclaredShadows = true }), "PROBE_CAPTURE_SHADOW_PRODUCER_REQUIRED");
                var clear = bake.Bake(clearPackage, clearScene.ToForwardFrameInput(), clearOptions); report.Teardowns.Add(clear.Teardown);
                Check("probe-shadow-free-default-maintained", !clear.Probe.Provenance.Shadows && clear.Probe.Provenance.ShadowDeclarationSha256 == "" && clear.Probe.Provenance.ShadowSelectionSha256 == "", "Default capture preserves direct/emission source, old hash suffix behavior and empty Shadow provenance.");
            }
            var declared = ProbeCaptureMap(cascades, pcf); RenderShaderDefinition? room = null, caster = null;
            var built = job.Build(c => {
                var map = cascades ? c.DirectionalCascades(declared.Id, "world", ProbeCaptureSun, ForwardCamera.Patch, declared.Cascades, declared.BlendFraction)
                    : c.DirectionalShadow(declared.Id, "world", ProbeCaptureSun, declared.ViewProjection, declared.Size, declared.DepthBias, declared.PcfRadius);
                room = ProbeCaptureMaterial(map, true); caster = ProbeCaptureMaterial(map, false);
                c.Material("room", room); c.Material("caster", caster); return c.Forward("scene", "world", "view").Color;
            }, RenderTargetProfile.WindowsLight, session.Capabilities);
            Check("probe-shadow-build-" + mode, built.Succeeded, built.Diagnostics.FirstOrDefault()?.Code ?? "Owned typed producer and direct/emission Material.");
            var scene = ProbeCaptureScene(report.BuildHash, room!, caster!); var source = scene.ToForwardFrameInput();
            var applied = session.TryApplyAuthoring(session.Revision, built.RequirePlan(), settings, effects, scene, "world", built.MaterialPrograms);
            Check("probe-shadow-source-apply-" + mode, applied.Applied, applied.Code ?? "Applied"); if (applied.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
            byte[] payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(folder, "capture-source.dpv"), payload);
            var package = DevelopmentPipelinePackage.Load(payload); var captureOptions = ProbeTestOptions("room", Vector3.Zero) with { IncludeDeclaredShadows = true };
            StaticProbeReject("shadow-default-" + mode, () => bake.Bake(package, source, captureOptions with { IncludeDeclaredShadows = false }), "PROBE_CAPTURE_SHADOW_UNSUPPORTED");
            StaticProbeReject("shadow-legacy-" + mode, () => bake.Bake(package, source with { ShadowEnabled = true }, captureOptions), "PROBE_CAPTURE_SHADOW_UNSUPPORTED");
            var changedShadow = cascades ? new RenderDirectionalShadow(declared.Id, "world", ProbeCaptureSun, ForwardCamera.Patch, declared.Cascades.Select(c => c with { DepthBias = .002f }).ToArray(), declared.BlendFraction)
                : new RenderDirectionalShadow(declared.Id, "world", ProbeCaptureSun, declared.ViewProjection, declared.Size, .002f, pcf);
            var wrongBinding = source.Scene.Materials[0].ProgramBinding!.WithShadows(new Dictionary<string, RenderDirectionalShadow> { ["sunDepth"] = changedShadow });
            var wrongSource = source with { Scene = source.Scene with { Materials = source.Scene.Materials.Select((m, i) => i == 0 ? m with { ProgramBinding = wrongBinding } : m).ToArray() } };
            StaticProbeReject("shadow-current-binding-mismatch-" + mode, () => bake.Bake(package, wrongSource, captureOptions), "RENDER_SHADOW_PRODUCER_REQUIRED");
            var result = bake.Bake(package, source, captureOptions); report.Teardowns.Add(result.Teardown);
            var lit = bake.Bake(package, ProbeCaptureWithoutCasterShadow(source), captureOptions); report.Teardowns.Add(lit.Teardown);
            Check("probe-shadow-six-owned-hdr-" + mode, result.CapturedFaces == 6 && result.ExplicitLinearTensorReadbackBytes == 6L * ProbeTestSize * ProbeTestSize * 16 && result.Probe.Provenance.Shadows,
                "Explicit capture includes real typed maps and retains owned HDR pixels after renderer teardown.");
            StaticDiffuseProbeBakeJob.RequireCurrentSource(result.Probe, package, source, captureOptions);
            Check("probe-shadow-provenance-" + mode, result.Probe.Provenance.ShadowDeclarationSha256 == declared.ContentSha256 && RenderMath.Hash(result.Probe.Provenance.ShadowSelectionSha256), "Creation provenance identifies the actual owned declaration and pinned selection domain.");
            var movedRaster = source with { Scene = source.Scene with { Camera = source.Scene.Camera with { Eye = new(.25f, 0, 4) }, DirectionalShadowSelectionCamera = source.Scene.Camera } };
            StaticDiffuseProbeBakeJob.RequireCurrentSource(result.Probe, package, movedRaster, captureOptions);
            Check("probe-shadow-raster-selection-separated-" + mode, true, "An unrelated raster camera edit preserves capture identity when the declared selection camera is explicitly retained.");
            if (cascades) StaticProbeReject("shadow-selection-mismatch-" + mode, () => bake.Bake(package, movedRaster with { Scene = movedRaster.Scene with { DirectionalShadowSelectionCamera = null } }, captureOptions), "RENDER_SHADOW_CASCADE_VIEW_MISMATCH");
            StaticProbeReject("shadow-caster-stale-" + mode, () => StaticDiffuseProbeBakeJob.RequireCurrentSource(result.Probe, package, ProbeCaptureWithoutCasterShadow(source), captureOptions), "PROBE_CAPTURE_SOURCE_STALE");
            float convolution = StaticProbeDiffuseOracle(result.CapturedRadiance, result.Probe.DiffuseCube, captureOptions.Samples);
            Check("probe-shadow-diffuse-convolution-" + mode, convolution < .0002f, "Independent cosine integral from actual shadowed HDR Cube; max=" + convolution.ToString("R", CultureInfo.InvariantCulture));
            ShadowProbeCaptureReference(package, source, captureOptions, declared, result.CapturedRadiance, folder, mode, report);
            int lowered = 0; float increased = 0;
            for (int face = 0; face < 6; face++) {
                var a = result.CapturedRadiance.CopyFace(face); var b = lit.CapturedRadiance.CopyFace(face);
                File.WriteAllBytes(Path.Combine(folder, "captured-" + face + ".f32"), MemoryMarshal.AsBytes(a.AsSpan()).ToArray());
                for (int i = 0; i < a.Length; i++) { if (i % 4 == 3) { if (a[i] != 1 || b[i] != 1) throw new RenderContractException("VERIFY_PROBE_ALPHA"); continue; } if (b[i] - a[i] > .005f) lowered++; increased = MathF.Max(increased, a[i] - b[i]); }
            }
            Check("probe-shadow-cast-toggle-direct-only-" + mode, lowered > 12 && increased < .00001f, "Caster visibility alone changes direct radiance; geometry/emission/background retained. Changed channels=" + lowered);
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            try { _ = bake.Bake(package, source, captureOptions, cancelled.Token); throw new RenderContractException("VERIFY_PROBE_CANCEL_MISSING"); }
            catch (OperationCanceledException) { Check("probe-shadow-pre-cancel-" + mode, result.Teardown.Live == 0, "Cancelled before native creation; accepted Probe remains owned and current."); }
            if (cascades && pcf == 1) {
                var specOptions = new StaticSpecularProbeCaptureOptions(captureOptions.Id, captureOptions.Position, captureOptions.InfluenceRadius, ProbeTestSize, captureOptions.Source) {
                    DiffuseSize = captureOptions.DiffuseSize, SpecularSize = 8, Samples = captureOptions.Samples, IncludeDeclaredShadows = true };
                var specular = new StaticSpecularProbeBakeJob().Bake(package, source, specOptions); report.Teardowns.Add(specular.Teardown); final = specular.Probe;
                StaticSpecularProbeBakeJob.RequireCurrentSource(final, package, source, specOptions);
                Check("probe-shadow-specular-shared-capture", specular.CapturedRadiance.ContentSha256 == result.CapturedRadiance.ContentSha256 && final.DiffuseProbe.DiffuseCube.ContentSha256 == result.Probe.DiffuseCube.ContentSha256,
                    "Specular and diffuse use the same shadowed six-face values and policy.");
                float prefilter = StaticSpecularConvolutionOracle(specular.CapturedRadiance, final.SpecularCube, specOptions.Samples);
                Check("probe-shadow-specular-prefilter", prefilter < .0002f && final.SpecularCube.MipCount == 4, "Independent GGX estimator covers all shadowed roughness mips; max=" + prefilter.ToString("R", CultureInfo.InvariantCulture));
            }
            session.Dispose(); report.Teardowns.Add(session.Resources());
        }
        ShadowProbeReceiver(job, paths, settings, effects, final!, output, report);
        ShadowProbeDeferredSelection(job, paths, settings, effects, report);
        Check("probe-shadow-all-renderers-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Source, dedicated Bake, map reference, receiver, restore and child renderers are reclaimed.");
    }
    private static void ShadowProbeCaptureReference(DevelopmentPipelinePackage package, ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options,
        RenderDirectionalShadow shadow, TextureCubeAsset captured, string folder, string mode, PipelineReport report)
    {
        using var renderer = package.CreateRenderer(); float maximum = 0; int shadowed = 0; ulong[]? handles = null;
        for (int face = 0; face < 6; face++) {
            var input = source with { Scene = source.Scene with { Camera = StaticDiffuseProbeBakeJob.CameraForFace(source.Scene.Camera, options, (CubeFace)face), DirectionalShadowSelectionCamera = source.Scene.Camera } };
            if (face == 0 && shadow.IsCascaded) StaticProbeReject("shadow-raster-default-guard-" + mode, () => renderer.CapturePipelineDevelopment(input with { Scene = input.Scene with { DirectionalShadowSelectionCamera = null } }), "RENDER_SHADOW_CASCADE_VIEW_MISMATCH");
            var frame = renderer.CapturePipelineDevelopment(input); var raw = renderer.ReadPipelineTensor("extracted"); var observed = renderer.InspectDirectionalShadows();
            if (face == 0) {
                var prepared = renderer.PrepareDevelopmentPreview();
                var dynamic = new ForwardPreviewFrameInput(input.Binding, input.Scene.Camera, input.Scene.Instances, input.Profile, input.ShadowEnabled, input.Instanced, input.Ui) { DirectionalShadowSelectionCamera = input.Scene.DirectionalShadowSelectionCamera };
                var preparedInput = ForwardPreviewAssets.Prepare(input).CopyFrame(dynamic);
                var preview = renderer.CapturePipelineDevelopmentPreview(preparedInput);
                Check("probe-shadow-prepared-selection-" + mode, prepared.RunId == input.Binding.RunId && preparedInput.Scene.DirectionalShadowSelectionCamera == source.Scene.Camera && preview.ColorRgba.SequenceEqual(frame.ColorRgba), "Preparation and owned asset Bind preserve the pinned selection; Pipeline uses its declared preview API.");
            }
            var maps = Enumerable.Range(0, shadow.CascadeCount).Select(i => renderer.ReadDirectionalShadow(shadow.Id, i)).ToArray();
            handles ??= observed.Select(m => m.Image).ToArray();
            Check("probe-shadow-map-producers-" + mode + "-" + face, observed.Length == shadow.CascadeCount && observed.Select(m => m.Image).SequenceEqual(handles) && observed.All(m => m.CasterDraws == 1)
                && observed.All(m => frame.Graph.Passes.Any(p => p.Id == m.PassId) && frame.ExecutedBarriers.Any(b => b.Plan.ResourceId == m.ResourceId && b.Plan.PreviousAccess == "depth-write" && b.Plan.NextAccess == "sampled-read")),
                "Fixed declared maps are produced and synchronized for every raster face, without camera guard removal or per-face refit.");
            var actual = captured.CopyFace(face); Check("probe-shadow-reference-face-exact-" + mode + "-" + face, raw.SequenceEqual(actual), "Dedicated creation and independent owned renderer return identical HDR face values.");
            for (int y = 0; y < ProbeTestSize; y++) for (int x = 0; x < ProbeTestSize; x++) {
                var ray = StaticProbeRawDirection(face, 2f * (x + .5f) / ProbeTestSize - 1, 2f * (y + .5f) / ProbeTestSize - 1); var p = ray * 2;
                var n = -StaticProbeRawDirection(face, 0, 0); var emission = StaticProbeEmission(face);
                float t = ray.Z < 0 ? -1 / ray.Z : float.PositiveInfinity; var hit = ray * t;
                if (t < 2 && MathF.Abs(hit.X - .15f) < .35f && MathF.Abs(hit.Y) < .35f) { p = hit; n = Vector3.UnitZ; emission = ProbeCaptureCasterEmission; }
                float visibility = ShadowFogVisibility(shadow, maps, p); if (visibility < .99f) shadowed++;
                var expected = emission + ProbeCaptureDirect * MathF.Max(Vector3.Dot(n, ProbeCaptureSun.DirectionToLight), 0) * visibility;
                int offset = (y * ProbeTestSize + x) * 4; maximum = MathF.Max(maximum, Vector3.Distance(expected, new(actual[offset], actual[offset + 1], actual[offset + 2])));
            }
        }
        Check("probe-shadow-independent-world-pcf-oracle-" + mode, maximum < .0002f && shadowed > 0, "Independent room/caster intersections, emission, Lambert, actual depth PCF and split/blend; max=" + maximum.ToString("R", CultureInfo.InvariantCulture) + "; shadowed=" + shadowed);
        Check("probe-shadow-outside-policy-" + mode, ShadowFogVisibility(shadow, Enumerable.Range(0, shadow.CascadeCount).Select(i => renderer.ReadDirectionalShadow(shadow.Id, i)).ToArray(), new(100, 0, -100)) == 1,
            "Existing outside-map/slice policy remains explicitly lit; this is not a spherical coverage guarantee.");
        renderer.Dispose(); report.Teardowns.Add(renderer.Resources());
    }
    private static void ShadowProbeReceiver(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        StaticSpecularProbe probe, string output, PipelineReport report)
    {
        foreach (bool deferred in new[] { false, true }) {
            string mode = deferred ? "deferred" : "forward"; using var session = job.CreateSession(paths, settings, effects);
            var material = deferred ? null : StaticSpecularMaterial([probe], true); var scene = StaticSpecularReceiverScene(report.BuildHash, material);
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => {
                if (deferred) return c.Deferred("scene", "world", "view", StaticSpecularLighting([probe], true), 256L * 1024 * 1024).Color;
                c.Material("receiver", material!); return c.Forward("scene", "world", "view").Color;
            }, deferred ? RenderTargetProfile.WindowsDeferred : RenderTargetProfile.WindowsLight);
            Check("probe-shadow-receiver-" + mode, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Shared public Cube recipe."); if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
            var frame = session.Capture(scene.ToForwardFrameInput()); var hdr = session.ReadPipelineTensor("extracted"); StaticSpecularFrameOracle("probe-shadow-receiver-oracle-" + mode, hdr, [probe], .6f, true);
            _ = session.Draw(scene.ToForwardFrameInput()); Check("probe-shadow-receiver-gpu-only-" + mode, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal rendering samples baked GPU Cubes without Bake/readback.");
            var payload = job.SaveCurrent(session); string path = Path.Combine(output, "probe-reflections-" + mode + ".dpv"); File.WriteAllBytes(path, payload);
            Check("probe-shadow-receiver-owned-budget-" + mode, payload.Length <= DevelopmentPipelinePackage.MaximumBytes, "Owned outputs fit the existing DPV budget; creation provenance remains separate.");
            using (var restored = DevelopmentPipelinePackage.Load(payload).CreateRenderer()) {
                Check("probe-shadow-receiver-cold-exact-" + mode, restored.CaptureComposition(StaticSpecularReceiverScene(report.BuildHash, null), "world").ColorRgba.SequenceEqual(frame.ColorRgba), "Owned cold restore needs no Bake/authoring source.");
                restored.Dispose(); report.Teardowns.Add(restored.Resources());
            }
            StaticSpecularChild(path, Path.Combine(output, "restored-" + mode), report.BuildHash, frame.ColorRgba, mode, output);
            PngCapture.Write(Path.Combine(output, "probe-reflections-" + mode + ".png"), frame.ColorRgba, ProbeTestSize, ProbeTestSize);
            session.Dispose(); report.Teardowns.Add(session.Resources());
        }
    }
    private static void ShadowProbeDeferredSelection(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineSettings settings, RenderPipelineShaderPaths effects, PipelineReport report)
    {
        using var session = job.CreateSession(paths, settings, effects);
        var raster = ForwardCamera.Patch with { Eye = new(.25f, 0, 4) };
        var scene = CascadeScene(report.BuildHash, camera: raster).WithDirectionalShadowSelectionCamera(ForwardCamera.Patch);
        var declared = ProbeCaptureMap(true, 1);
        var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => {
            var map = c.DirectionalCascades(declared.Id, "world", ProbeCaptureSun, ForwardCamera.Patch, declared.Cascades, declared.BlendFraction);
            var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
            var visibility = b.Graph.ShadowVisibility(b.Shadow("sunDepth", map), b.Pixel.WorldPosition);
            return c.Deferred("scene", "world", "view", b.BuildRadiance("probeSelection", b.Graph.Scale(b.Graph.Constant(Vector3.One, ShaderSemantic.LinearColor), visibility)), 256L * 1024 * 1024).Color;
        }, RenderTargetProfile.WindowsDeferred);
        Check("probe-selection-deferred-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public frame snapshot keeps raster and Cascade selection separate.");
        if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
        var input = scene.ToForwardFrameInput(); var frame = session.Capture(input);
        Check("probe-selection-deferred-real-maps", session.InspectDeferredShadows().Length == 3 && Enumerable.Range(0, 3).All(i => session.ReadDeferredShadow(i).Any(d => d < 1)), "Compute lighting validates and samples three actual maps using the explicit selection camera.");
        StaticProbeReject("selection-retained-capture-mismatch", () => session.Capture(input with { Scene = input.Scene with { DirectionalShadowSelectionCamera = null } }), "RENDER_SHADOW_CASCADE_VIEW_MISMATCH");
        Check("probe-selection-failed-frame-held", session.Capture(input).ColorRgba.SequenceEqual(frame.ColorRgba), "A mismatched selection cannot hit the retained drawing cache or replace accepted pixels.");
        session.Dispose(); report.Teardowns.Add(session.Resources());
    }
}
