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
    internal static int AtmosphereLowResolutionGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            AtmosphereLowResolutionGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report);
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderColor AtmosphereLowTestCompose(RenderAuthoringComposer composer, AtmosphereModel model,
        AtmosphereGpuOptions options, VolumeTransportResolutionOptions resolution, bool low,
        Action<RenderColor, AtmosphereLowResolutionComposition?> capture, bool invalid = false)
    {
        var source = composer.Forward("scene", "world", "view"); var shader = new RenderShaderBuilder();
        var incoming = composer.Color("atmos-low-input", source.Color,
            shader.Build("atmosLowHdrInput", shader.Graph.Constant(CloudIncoming, ShaderSemantic.LinearColor)));
        var ds = new RenderShaderBuilder(RenderShaderKind.Compute); var g = ds.Graph;
        var z = g.SampleDepth(ds.Depth("sameDepth", source.Depth), g.Input<ShaderFloat2>("uv"));
        var db = composer.Resources.StorageBuffer("atmos-low-depth", RenderBufferExtent.Render);
        composer.Compute("atmos-low-depth", db, ds.Build("atmosLowDepthWitness", g.Compose(g.Broadcast(z), g.Constant(1f))));
        AtmosphereGpuVisibilityFactory visibility = s =>
        {
            if (!invalid) return _ => s.Graph.Constant(.7f);
            s.Graph.RegisterNative(new("atmosLowInvalidVisibility", ShaderValueType.Float, ShaderSemantic.None, [],
                "asfloat(2143289344)", [ShaderStage.Compute], ["float32"]));
            return _ => s.Graph.Call<ShaderFloat>("atmosLowInvalidVisibility");
        };
        if (!low)
        {
            var direct = AtmosphereGpuAuthoring.Build(composer, source, incoming, model, "atmos-direct", options, visibility);
            capture(direct.Output, null); return direct.Output;
        }
        var composition = AtmosphereLowResolutionAuthoring.Build(composer, source, incoming, model, "atmos-low", options, resolution,
            skyWidth: 128, skyHeight: 64, visibility: visibility);
        capture(composition.Output, composition); return composition.Output;
    }

    private static void AtmosphereLowResolutionGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
        var model = new AtmosphereModel(new() { ObserverAltitudeMetres = 1_000f, MetresPerWorldUnit = 100f, SolarIrradiance = new(3f),
            GroundAlbedo = new(.2f, .3f, .15f), MultipleScatteringScale = 1f }, new()
            { MultipleScattering = new() { AltitudeSamples = 4, SunZenithSamples = 8, DirectionSamples = 16, GroundHemisphereSamples = 8 } });
        var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput();
        var options = new AtmosphereGpuOptions { Steps = 16, MaxDistanceWorldUnits = 64f, ReferenceWorldPosition = input.Scene.Camera.Eye };
        var resolution = new VolumeTransportResolutionOptions { DownsampleLevel = 0, RelativeDepthTolerance = .05f };
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        RenderColor? outputColor = null; AtmosphereLowResolutionComposition? composition = null;
        RenderAuthoringApplyResult Apply(string name, bool low, AtmosphereModel medium, AtmosphereGpuOptions gpu,
            VolumeTransportResolutionOptions reduced, bool invalid = false)
        {
            var result = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => AtmosphereLowTestCompose(c, medium, gpu, reduced, low, (color, transport) => { outputColor = color; composition = transport; }, invalid),
                RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(result, report);
            File.WriteAllLines(Path.Combine(output, name + "-diagnostics.ndjson"), result.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            return result;
        }
        try
        {
            var directApply = Apply("direct", false, model, options, resolution);
            Check("atmos-low-direct-reference-apply", directApply.Applied, string.Join(";", directApply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var direct = session.ReadPipelineTensor(outputColor!.ResourceId); var depths = session.ReadPipelineTensor("user-buffer-atmos-low-depth");
            File.WriteAllBytes(Path.Combine(output, "direct-hdr.f32"), MemoryMarshal.AsBytes(direct.AsSpan()).ToArray());
            var level0 = Apply("level0", true, model, options, resolution);
            Check("atmos-low-level0-apply", level0.Applied, string.Join(";", level0.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            AtmosphereLowQuality("level0", direct, session.ReadPipelineTensor(outputColor!.ResourceId), depths, model,
                input.Scene.Camera, options.ReferenceWorldPosition, output, requireGeometryAgreement: true);
            SaveCompositionCapture("atmos-low-level0", level0.Application!.Frame!, report, output);
            var current = composition!;
            var before = session.InspectComputeReuse(); var mediumBefore = before.Single(r => r.PassId == current.Lookup.PassId);
            var skyBefore = before.Single(r => r.PassId == current.SkyPassId);
            var same = session.Draw(input); var after = session.InspectComputeReuse();
            var mediumSame = after.Single(r => r.PassId == current.Lookup.PassId); var skySame = after.Single(r => r.PassId == current.SkyPassId);
            Check("atmos-low-cache-same-view", mediumBefore.Valid && skyBefore.Valid && mediumSame.Generation == mediumBefore.Generation
                && skySame.Generation == skyBefore.Generation && mediumSame.Executions == mediumBefore.Executions && skySame.Executions == skyBefore.Executions
                && mediumSame.Reuses == mediumBefore.Reuses + 1 && skySame.Reuses == skyBefore.Reuses + 1,
                "Unchanged Draw reuses the retained medium and Sky tables with no producer dispatch. Medium/Sky generation=" + mediumSame.Generation + "/" + skySame.Generation);
            var eye = input.Scene.Camera.Eye + new Vector3(.05f, .02f, 0f);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, (float)AtmosphereWidth / AtmosphereHeight, .1f, 10f); projection.M22 = -projection.M22;
            var camera = input.Scene.Camera with { Eye = eye, ViewDirection = Vector3.Normalize(eye), ViewProjection = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * projection };
            var movedInput = input with { Scene = input.Scene with { Camera = camera } };
            session.Draw(movedInput); after = session.InspectComputeReuse();
            var mediumMoved = after.Single(r => r.PassId == current.Lookup.PassId); var skyMoved = after.Single(r => r.PassId == current.SkyPassId);
            Check("atmos-low-camera-only-sky-regenerates", mediumMoved.Generation == mediumSame.Generation && mediumMoved.Executions == mediumSame.Executions
                && mediumMoved.Reuses == mediumSame.Reuses + 1 && skyMoved.Generation == skySame.Generation + 1 && skyMoved.Executions == skySame.Executions + 1
                && skyMoved.LastReason == "view-input-changed" && session.ReadPipelineTensor(current.Output.ResourceId).All(float.IsFinite),
                "A physical Eye/VP change regenerates Sky alone and keeps the immutable medium GPU table.");
            session.Draw(input);

            resolution = resolution with { DownsampleLevel = 2 };
            var level2 = Apply("level2", true, model, options, resolution);
            Check("atmos-low-level2-apply", level2.Applied, string.Join(";", level2.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            current = composition!;
            var tensor = session.ReadPipelineTensor(current.Output.ResourceId);
            AtmosphereLowQuality("level2", direct, tensor, depths, model, input.Scene.Camera, options.ReferenceWorldPosition, output, false);
            var captured = session.Capture(input); SaveCompositionCapture("atmos-low-level2", captured, report, output);
            var payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "atmos-low.dpv"), payload);
            var owned = DevelopmentPipelinePackage.Load(payload);
            Check("atmos-low-owned-budget", payload.Length <= DevelopmentPipelinePackage.MaximumBytes
                && owned.ColorPipeline!.Inspect().Count(p => p.Kind == "compute" && p.UpdateMode == RenderComputeUpdateMode.WhenInputsChange) == 2,
                "Owned package retains the two explicit reusable producers, low geometry resources and HDR transport table within the unchanged physical save limit: " + payload.Length);
            string cookPath = Path.GetFullPath(Path.Combine(output, "cook")), detached = Path.GetFullPath(Path.Combine(output, "cook-detached"));
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar;
            if (!cookPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !detached.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("VERIFY_ATMOS_LOW_COOK_PATH");
            int cooks = cooker.CookCount; Directory.Move(cookPath, detached);
            try
            {
                using var restored = owned.CreateRenderer();
                try
                {
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("atmos-low-owned-compiler-free-cold", cold.ColorRgba.SequenceEqual(captured.ColorRgba) && cooker.CookCount == cooks
                        && MemoryMarshal.AsBytes(restored.ReadPipelineTensor(current.Output.ResourceId).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(tensor.AsSpan())),
                        "Fresh owner regenerates both cached tables and low geometry, restoring full HDR bits and pixels with the original Cook folder absent.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            finally { Directory.Move(detached, cookPath); }
            long revision = session.Revision;
            var invalid = Apply("invalid", true, model, options, resolution, invalid: true);
            Check("atmos-low-invalid-complete-candidate-retains", !invalid.Applied && session.Revision == revision
                && job.SaveCurrent(session).SequenceEqual(payload) && session.Capture(input).ColorRgba.SequenceEqual(captured.ColorRgba)
                && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 },
                "Invalid typed visibility rejects the complete candidate; accepted revision, owned values and displayed pixels survive. " + string.Join(";", invalid.Diagnostics.Select(d => d.Code)));
            long native = session.Resources().Created; var ordinary = session.Draw(input);
            Check("atmos-low-ordinary-image-zero", same.ColorRgba.Length == 0 && ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.Resources().Created == native,
                "Cached GPU tables, current-depth reduced geometry and full-resolution composite draw without CPU image transfer or native creation.");

            // The exact same physical Eye is described in two complete authoring candidates. The full-resolution
            // hard-edged disk must use that Eye; changing the observer/reference description is not a new atmosphere.
            var view = RenderViewInputs.Create(input.Scene.Camera);
            var solarUv = new Vector2((AtmosphereWidth / 2 + .5f) / AtmosphereWidth, 4.5f / AtmosphereHeight);
            var sun = view.IncidentDirection(view.Sample(solarUv, 0f).WorldPosition);
            var displacedModel = new AtmosphereModel(model.Parameters with { SunDirection = sun, SolarAngularRadiusRadians = .03f }, model.Settings);
            var displacedOptions = options with { ReferenceWorldPosition = input.Scene.Camera.Eye - new Vector3(0f, 800f, 0f) };
            var distantGeometry = Apply("eye-distant-geometry", true, displacedModel, displacedOptions, resolution);
            Check("atmos-low-distant-geometry-domain-retains", !distantGeometry.Applied && session.Revision == revision
                && distantGeometry.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 }
                && job.SaveCurrent(session).SequenceEqual(payload) && session.Capture(input).ColorRgba.SequenceEqual(captured.ColorRgba),
                "Geometry 80km from the author reference exceeds the explicit 10km local aerial domain. The candidate is rejected and the old revision, package and display remain intact. "
                + string.Join(";", distantGeometry.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            // The physical Eye comparison concerns the spherical Sky and disk. Keep the same Camera but move the
            // required dummy mesh behind it, so neither candidate exercises an out-of-domain local geometry ray.
            var skyScene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("atmos-sky-dummy", 0f))
                .AddMaterial(input.Scene.Materials[0]).AddInstance("behind-camera", "atmos-sky-dummy", input.Scene.Materials[0].Id,
                    Matrix4x4.CreateTranslation(input.Scene.Camera.Eye + new Vector3(0f, 0f, 2f)), 1, false)
                .AddCamera("view", input.Scene.Camera).BuildFrame(input.Binding, "view", shadowEnabled: false);
            scene = skyScene; input = scene.ToForwardFrameInput();
            var displaced = Apply("eye-displaced", true, displacedModel, displacedOptions, resolution);
            Check("atmos-low-eye-displaced-apply", displaced.Applied, string.Join(";", displaced.Diagnostics.Select(d => d.Code)));
            var displacedHdr = session.ReadPipelineTensor(outputColor!.ResourceId);
            depths = session.ReadPipelineTensor("user-buffer-atmos-low-depth");
            var recenteredModel = new AtmosphereModel(displacedModel.Parameters with { ObserverAltitudeMetres = 81_000f }, model.Settings);
            var recentered = Apply("eye-recentered", true, recenteredModel, options, resolution);
            Check("atmos-low-eye-recentered-apply", recentered.Applied, string.Join(";", recentered.Diagnostics.Select(d => d.Code)));
            var recenteredHdr = session.ReadPipelineTensor(outputColor!.ResourceId);
            var recenteredDepths = session.ReadPipelineTensor("user-buffer-atmos-low-depth");
            Check("atmos-low-eye-comparison-sky-only", depths.Length == AtmosphereWidth * AtmosphereHeight * 4
                && recenteredDepths.Length == depths.Length && depths.Where((_, i) => i % 4 == 0).All(z => z == 1f)
                && recenteredDepths.Where((_, i) => i % 4 == 0).All(z => z == 1f)
                && displacedHdr.Where((_, i) => i % 4 == 3).All(a => a == 1f) && recenteredHdr.Where((_, i) => i % 4 == 3).All(a => a == 1f),
                "The same Camera sees exact clear Depth 1 everywhere in both complete candidates, with opaque Sky alpha. The dummy Quad is behind the camera.");
            bool sameEye = true; double max = 0d; float peak = 0f; int skyPixels = 0;
            for (int i = 0; i < depths.Length; i += 4) if (depths[i] == 1f)
            {
                skyPixels++;
                for (int k = 0; k < 3; k++) { double delta = Math.Abs(displacedHdr[i + k] - recenteredHdr[i + k]); max = Math.Max(max, delta);
                    peak = MathF.Max(peak, recenteredHdr[i + k]); sameEye &= float.IsFinite(displacedHdr[i + k]) && float.IsFinite(recenteredHdr[i + k])
                        && delta <= 2e-4 + 2e-5 * Math.Abs(recenteredHdr[i + k]); }
            }
            File.WriteAllBytes(Path.Combine(output, "eye-displaced.f32"), MemoryMarshal.AsBytes(displacedHdr.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output, "eye-recentered.f32"), MemoryMarshal.AsBytes(recenteredHdr.AsSpan()).ToArray());
            Check("atmos-low-actual-eye-sky-disk-consistency", sameEye && skyPixels == AtmosphereWidth * AtmosphereHeight && peak > 100f,
                "1km observer with Eye 800 world units above at 100m/unit and recentered 81km observer produce the same background Sky and visible disk; max="
                + max.ToString("R", CultureInfo.InvariantCulture) + "; peak=" + peak.ToString("R", CultureInfo.InvariantCulture) + "; frozen tolerance=2e-4+2e-5*abs(reference).");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("atmos-low-resources-returned", report.Teardowns.Count > 0
            && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Every accepted, replaced, failed and cold GPU owner releases all tracked native resources and allocations.");
    }

    private static void AtmosphereLowQuality(string name, float[] direct, float[] low, float[] depths, AtmosphereModel model,
        ForwardCamera camera, Vector3 referencePosition, string output, bool requireGeometryAgreement)
    {
        var view = RenderViewInputs.Create(camera); var skyFrame = AtmosphereSkyViewShader.ReferenceFrame(model, camera.Eye, referencePosition);
        bool geometryMatches = true, alpha = true; int foreground = 0, background = 0, band = 0;
        double geometryMax = 0d, skyMax = 0d, skySum = 0d, bandMax = 0d, bandSum = 0d, outsideMax = 0d, outsideSum = 0d;
        for (int y = 0; y < AtmosphereHeight; y++) for (int x = 0; x < AtmosphereWidth; x++)
        {
            int index = (y * AtmosphereWidth + x) * 4; bool sky = depths[index] == 1f;
            var uv = new Vector2((x + .5f) / AtmosphereWidth, (y + .5f) / AtmosphereHeight);
            var direction = view.IncidentDirection(view.Sample(uv, 0f).WorldPosition);
            bool discontinuity = sky && MathF.Abs(Vector3.Dot(direction, skyFrame.Up) - skyFrame.HorizonCosine) < .02f;
            if (sky) { background++; if (discontinuity) band++; } else foreground++;
            alpha &= low[index + 3] == (sky ? 1f : CloudIncoming.W);
            for (int k = 0; k < 3; k++)
            {
                double delta = Math.Abs(low[index + k] - direct[index + k]);
                if (!sky) { geometryMax = Math.Max(geometryMax, delta); geometryMatches &= float.IsFinite(low[index + k])
                    && delta <= 2e-5 + 2e-4 * Math.Abs(direct[index + k]); }
                else { skyMax = Math.Max(skyMax, delta); skySum += delta;
                    if (discontinuity) { bandMax = Math.Max(bandMax, delta); bandSum += delta; }
                    else { outsideMax = Math.Max(outsideMax, delta); outsideSum += delta; } }
            }
        }
        File.WriteAllBytes(Path.Combine(output, name + "-hdr.f32"), MemoryMarshal.AsBytes(low.AsSpan()).ToArray());
        string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        string metrics = "foreground=" + foreground + "; background=" + background + "; geometryMax=" + N(geometryMax)
            + "; skyMean=" + N(skySum / Math.Max(1, background * 3)) + "; skyMax=" + N(skyMax) + "; discontinuityAbsMuBand=.02"
            + "; bandPixels=" + band + "; bandMean=" + N(bandSum / Math.Max(1, band * 3)) + "; bandMax=" + N(bandMax)
            + "; outsideMean=" + N(outsideSum / Math.Max(1, (background - band) * 3)) + "; outsideMax=" + N(outsideMax)
            + "; frozen Geometry tolerance=2e-5+2e-4*abs(direct). Sky LUT errors are observed, not a quality approval threshold.";
        File.WriteAllText(Path.Combine(output, name + "-quality.txt"), metrics + "\n");
        Check("atmos-low-finite-alpha-" + name, low.All(float.IsFinite) && alpha && foreground > 50 && background > 100,
            "Both classes are finite; geometry input alpha and opaque Sky alpha are exact. " + metrics);
        if (requireGeometryAgreement) Check("atmos-low-level0-geometry-direct", geometryMatches,
            "Full-resolution aerial evaluation matches the former direct integration with explicit local world Shadow, MS and ground. " + metrics);
    }
}
