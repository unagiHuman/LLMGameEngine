using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly VolumetricCloudDensityFactory CloudTemporalDensity = shader => _ => shader.Graph.Constant(1f);
    private static readonly VolumeTransportResolutionOptions CloudTemporalResolution = new() { DownsampleLevel = 2, UseComputePair = true };
    private static readonly CloudTemporalOptions CloudTemporalTestOptions = new() { Diagnostics = true, MaximumAnchorDistance = .75f, DeviceDepthTolerance = .005f };

    private static void CloudTemporalCpuChecks()
    {
        var anchorGraph = new ShaderGraphBuilder();
        var anchor = CloudTemporalShader.Anchor(anchorGraph, new(anchorGraph.Constant(Vector3.Zero, ShaderSemantic.WorldPosition),
            anchorGraph.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), anchorGraph.Constant(2f)),
            anchorGraph.Constant(new Vector3(-1f)), anchorGraph.Constant(Vector3.One), anchorGraph.Constant(new Vector4(.5f, 1f, 1f, 1f)));
        var anchorProgram = anchorGraph.Build("cloudTemporalAnchorCheck", anchor);
        var anchorGenerated = ComputeShaderAuthoring.Generate(anchorProgram);
        Check("cloud-temporal-typed-anchor-native", anchorGenerated.Success && ShaderProgram.ParseJson(anchorProgram.CanonicalJson).CanonicalJson == anchorProgram.CanonicalJson,
            "Public ray clipping and optical-hit anchor construction pass the existing pure native-expression contract without new intrinsics; " + anchorGenerated.Diagnostics.FirstOrDefault()?.Code);
        var g = new ShaderGraphBuilder();
        var result = CloudTemporalShader.Resolve(g, g.Motion2D("camera"), g.StorageBuffer("s"), g.StorageBuffer("t"), g.StorageBuffer("anchor"),
            g.StorageBuffer("oldS"), g.StorageBuffer("oldT"), g.StorageBuffer("oldAnchor"), g.Input<ShaderFloat2>("uv"), 2, g.Constant(.85f), g.Constant(.002f), g.Constant(.5f));
        var program = g.BuildComputePair("cloudTemporalPair", new("scatteringDepth", result.ScatteringDepth), new("transmittance", result.Transmittance));
        var generated = ComputeShaderAuthoring.Generate(program); var parsed = ShaderProgram.ParseJson(program.CanonicalJson);
        Check("cloud-temporal-typed-core-ir21", generated.Success && program.IrSchemaVersion == 21 && parsed.CanonicalJson == program.CanonicalJson
            && parsed.IrSha256 == program.IrSha256 && program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions
            && program.Resources.Length <= ShaderGraphBuilder.MaximumResources && !program.Nodes.Any(n => n.Operation == "SampleSurfaceIdentity"),
            "Explicit S/T and airborne midpoint history uses camera metadata projection and raw neighbourhood texels within unchanged public graph limits; " + generated.Diagnostics.FirstOrDefault()?.Code);
        void RejectOptions(string name, CloudTemporalOptions options)
        { bool refused = false; try { options.Validate(); } catch (RenderContractException) { refused = true; } Check(name, refused, "Invalid physical history policy is rejected before Cook/GPU work."); }
        RejectOptions("cloud-temporal-reject-weight", new() { HistoryWeight = .96f });
        RejectOptions("cloud-temporal-reject-depth", new() { DeviceDepthTolerance = 1f });
        RejectOptions("cloud-temporal-reject-anchor", new() { MaximumAnchorDistance = 0f });
        var historyBuilder = new ColorPipelineBuilder(); var extent = RenderBufferExtent.RenderLevel(2);
        var history = historyBuilder.NumericHistory("low", extent, Vector4.One);
        Check("cloud-temporal-public-history-extent", history.Extent == extent && extent.Resolve(49, 33) == (13, 9),
            "Numerical History declares ceil(render/4) explicitly, including odd render extents; full-extent defaults are unchanged.");
    }

    private static RenderColor CloudTemporalCompose(RenderAuthoringComposer composer, VolumetricCloudParameters medium,
        Action<VolumetricCloudLowResolutionComposition> capture, bool invalid = false)
    {
        composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        var source = composer.Forward("scene", "world", "view"); var input = new RenderShaderBuilder();
        var incoming = composer.Color("cloud-temporal-input", source.Color, input.Build("cloudTemporalInput", input.Graph.Constant(CloudIncoming, ShaderSemantic.LinearColor)));
        var lut = VolumetricCloudLightingLutAuthoring.Build(composer, "temporal-light", medium, CloudLutSmall, CloudTemporalDensity);
        var cloud = VolumetricCloudLowResolutionAuthoring.Build(composer, source, incoming, "temporal", new() { MaxDistance = 12f, Medium = medium },
            CloudTemporalResolution, CloudTemporalDensity, lightingLut: lut, temporal: CloudTemporalTestOptions);
        // Explicit diagnostic copies extend the transient producer lifetimes. The normal recipe has no such copies/readback.
        foreach (var tuple in new[] { ("temporal-current-s", cloud.Temporal!.Current.ScatteringDepth), ("temporal-current-t", cloud.Temporal!.Current.Transmittance) })
        {
            var copy = composer.Resources.StorageBuffer(tuple.Item1, tuple.Item2.Extent);
            composer.Resources.Copy(tuple.Item1, tuple.Item2, copy);
        }
        if (invalid)
        {
            var bad = new RenderShaderBuilder(RenderShaderKind.Compute); var bg = bad.Graph;
            _ = bg.Divide(bg.Constant(Vector4.One), bg.Constant(Vector4.Zero));
            composer.Compute("cloud-temporal-invalid", composer.Resources.StorageBuffer("cloud-temporal-invalid", new(1, 1)), bad.Build("cloudTemporalInvalid", bg.Constant(Vector4.Zero)));
        }
        capture(cloud); return cloud.Output;
    }

    private static ForwardCamera CloudTemporalMove(ForwardCamera original, Vector3 translation, bool reverse = false)
    {
        var oldView = Matrix4x4.CreateLookAt(original.Eye, original.Eye - original.ViewDirection, Vector3.UnitY);
        if (!Matrix4x4.Invert(oldView, out var inverse)) throw new RenderContractException("VERIFY_CLOUD_TEMPORAL_CAMERA");
        var projection = inverse * original.ViewProjection; var eye = original.Eye + translation;
        var direction = reverse ? -original.ViewDirection : original.ViewDirection;
        return original with { Eye = eye, ViewDirection = direction, ViewProjection = Matrix4x4.CreateLookAt(eye, eye - direction, Vector3.UnitY) * projection };
    }

    private static void CloudTemporalGpuChecks(ShaderDevelopmentCooker cooker, ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, RenderSceneFrame scene, PipelineReport report, string output)
    {
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects);
        var input = scene.ToForwardFrameInput(); VolumetricCloudLowResolutionComposition? cloud = null;
        RenderAuthoringApplyResult Apply(string name, VolumetricCloudParameters medium, bool invalid = false)
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => CloudTemporalCompose(c, medium, value => cloud = value, invalid), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report); File.WriteAllLines(Path.Combine(output, name + "-diagnostics.ndjson"), applied.Diagnostics.Select(RenderingAuthoringDiagnostics.Write)); return applied;
        }
        try
        {
            var accepted = Apply("cloud-temporal", CloudLutMedium);
            Check("cloud-temporal-public-gpu-apply", accepted.Applied, string.Join(";", accepted.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var temporal = cloud!.Temporal!; var extent = temporal.Anchors.Extent.Resolve(settings.RenderWidth, settings.RenderHeight);
            Check("cloud-temporal-cold-no-donor", session.ReadPipelineTensor(temporal.Decision!.ResourceId).Where((_, i) => i % 4 == 2).All(v => v == 0f),
                "Initial complete GPU generation has no previous completed Camera/anchor donor.");
            var state = session.InspectColorHistory();
            Check("cloud-temporal-low-history-allocation", state.Length == 3 && state.All(h => h.Width == extent.Width && h.Height == extent.Height)
                && state.All(h => session.ReadColorHistory(h.Id).Length == extent.Width * extent.Height * 4),
                "Exactly three ping-pong histories use their declared reduced extents; each exported tensor has the matching channel count.");
            var oldS = session.ReadColorHistory("temporal-cloud-s"); var oldT = session.ReadColorHistory("temporal-cloud-t"); var oldAnchor = session.ReadColorHistory("temporal-cloud-anchor");
            _ = session.Draw(input); CloudTemporalOracle("cloud-temporal-static", session, temporal, scene.Camera, scene.Camera, extent, settings, oldS, oldT, oldAnchor);
            Check("cloud-temporal-static-accepts-cloud-hit", session.ReadPipelineTensor(temporal.Decision.ResourceId).Where((_, i) => i % 4 == 2).Any(v => v == 1f),
                "At least one actual optical cloud hit accepts a spatially verified previous donor; ground object IDs are not sampled.");
            oldS = session.ReadColorHistory("temporal-cloud-s"); oldT = session.ReadColorHistory("temporal-cloud-t"); oldAnchor = session.ReadColorHistory("temporal-cloud-anchor");
            var movedCamera = CloudTemporalMove(scene.Camera, new(.035f, 0f, 0f)); var moved = input with { Scene = input.Scene with { Camera = movedCamera } };
            long historyGeneration = session.InspectColorHistory()[0].Generation; _ = session.Draw(moved);
            CloudTemporalOracle("cloud-temporal-camera-move", session, temporal, movedCamera, scene.Camera, extent, settings, oldS, oldT, oldAnchor);
            Check("cloud-temporal-camera-only-keeps-generation", session.InspectColorHistory().All(h => h.Generation == historyGeneration)
                && session.ReadPipelineTensor(temporal.Decision.ResourceId).Where((_, i) => i % 4 == 2).Any(v => v == 1f),
                "Translation changes actual View/Eye, retains the same history generation and reprojects airborne midpoint donors.");
            oldS = session.ReadColorHistory("temporal-cloud-s"); oldT = session.ReadColorHistory("temporal-cloud-t"); oldAnchor = session.ReadColorHistory("temporal-cloud-anchor");
            var displaced = moved with { Scene = moved.Scene with { Instances = moved.Scene.Instances.Select(instance => instance with
                { World = instance.World * Matrix4x4.CreateTranslation(2.5f, 0f, 0f) }).ToArray() } };
            _ = session.Draw(displaced);
            int depthRejected = CloudTemporalOracle("cloud-temporal-geometry-depth-move", session, temporal, movedCamera, movedCamera, extent, settings, oldS, oldT, oldAnchor);
            Check("cloud-temporal-foreground-background-depth-rejection", depthRejected > 0 && session.InspectColorHistory().All(h => h.Generation == historyGeneration),
                "Moving actual near/far geometry changes cloud ray termination and rejects mismatched foreground/background donors without clearing the whole Camera history.");
            var reverse = moved with { Scene = moved.Scene with { Camera = CloudTemporalMove(movedCamera, Vector3.Zero, true) } };
            _ = session.Draw(reverse);
            Check("cloud-temporal-behind-current-miss-reject", session.ReadPipelineTensor(temporal.Decision.ResourceId).Where((_, i) => i % 4 == 2).All(v => v == 0f),
                "Turning away from the finite cloud Box drops current cloud hits and rejects retained front-view donors.");
            _ = session.Draw(input with { TemporalResetReason = "cloud-camera-cut" });
            Check("cloud-temporal-explicit-cut-reject", session.InspectColorHistory().All(h => h.ResetReason == "cloud-camera-cut")
                && session.ReadPipelineTensor(temporal.Decision.ResourceId).Where((_, i) => i % 4 == 2).All(v => v == 0f), "Explicit cut clears all three histories and previous Camera validity before evaluation.");
            _ = session.Draw(input); var baseline = session.Capture(input); byte[] package = job.SaveCurrent(session);
            var savedS = session.ReadColorHistory("temporal-cloud-s"); var savedT = session.ReadColorHistory("temporal-cloud-t"); var savedAnchor = session.ReadColorHistory("temporal-cloud-anchor");
            long revision = session.Revision; cloud = null; var failed = Apply("cloud-temporal-invalid", CloudLutMedium, true);
            Check("cloud-temporal-failed-candidate-keeps-warm", !failed.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(package)
                && PairBits(savedS, session.ReadColorHistory("temporal-cloud-s")) && PairBits(savedT, session.ReadColorHistory("temporal-cloud-t"))
                && PairBits(savedAnchor, session.ReadColorHistory("temporal-cloud-anchor")) && session.Capture(input).ColorRgba.SequenceEqual(baseline.ColorRgba),
                "GPU-invalid candidate retains exact accepted S/T/anchor history, Revision, owned declaration and warm displayed pixels.");
            File.WriteAllBytes(Path.Combine(output, "cloud-temporal.dpv"), package); var owned = DevelopmentPipelinePackage.Load(package); int cooks = cooker.CookCount;
            using (var restored = owned.CreateRenderer())
            {
                try
                {
                    Check("cloud-temporal-owned-starts-cold", restored.InspectColorHistory().All(h => !h.Valid && h.Frames == 0), "Saved declarations never serialize warm GPU history.");
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("cloud-temporal-owned-cold-exact", cold.ColorRgba.SequenceEqual(baseline.ColorRgba)
                        && restored.ReadPipelineTensor(temporal.Decision.ResourceId).Where((_, i) => i % 4 == 2).All(v => v == 0f) && cooker.CookCount == cooks,
                        "Owned IR21 and Plan19 start a new cold generation, reject history and match the static-scene displayed pixels without Cook.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            var appearanceCamera = scene.Camera with { LightIntensity = scene.Camera.LightIntensity + .1f };
            session.ResetTemporalHistory("cloud-light-cut");
            _ = session.Draw(input with { Scene = input.Scene with { Camera = appearanceCamera } });
            Check("cloud-temporal-explicit-light-cut", session.InspectColorHistory().All(h => h.ResetReason == "cloud-light-cut")
                && session.ReadPipelineTensor(temporal.Decision.ResourceId).Where((_, i) => i % 4 == 2).All(v => v == 0f), "An explicit light cut resets S/T, anchors and Camera history together.");
            var changed = Apply("cloud-temporal-medium-change", CloudLutMedium with { Coverage = .4f, SolarIrradiance = CloudLutMedium.SolarIrradiance * 1.5f });
            Check("cloud-temporal-medium-change-cold", changed.Applied && session.ReadPipelineTensor(cloud!.Temporal!.Decision!.ResourceId).Where((_, i) => i % 4 == 2).All(v => v == 0f),
                "Complete optical-medium and solar update accepts one new declaration with cold histories.");
            var ordinary = session.Draw(input);
            Check("cloud-temporal-ordinary-no-image-transfer", ordinary.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Ordinary temporal GPU execution transfers no images or diagnostic tensors.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static int CloudTemporalOracle(string name, PipelineDevelopmentSession session, CloudTemporalComposition temporal,
        ForwardCamera currentCamera, ForwardCamera previousCamera, (int Width, int Height) extent, RenderPipelineSettings settings,
        float[] oldS, float[] oldT, float[] oldAnchor)
    {
        var currentS = session.ReadPipelineTensor("user-buffer-temporal-current-s"); var currentT = session.ReadPipelineTensor("user-buffer-temporal-current-t");
        var anchor = session.ReadPipelineTensor(temporal.Anchors.ResourceId); var decision = session.ReadPipelineTensor(temporal.Decision!.ResourceId);
        var actualS = session.ReadPipelineTensor(temporal.Resolved.ScatteringDepth.ResourceId); var actualT = session.ReadPipelineTensor(temporal.Resolved.Transmittance.ResourceId);
        var currentView = RenderViewInputs.Create(currentCamera); var previousView = RenderViewInputs.Create(previousCamera);
        bool valid = true; double max = 0d; int accepted = 0, depthRejected = 0;
        for (int y = 0; y < extent.Height; y++) for (int x = 0; x < extent.Width; x++)
        {
            int i = (y * extent.Width + x) * 4; var point = new Vector3(anchor[i], anchor[i + 1], anchor[i + 2]);
            var projection = previousView.Project(point); var donorUv = projection.Valid ? projection.Uv : Vector2.Zero;
            int dx = Math.Clamp((int)MathF.Floor(donorUv.X * extent.Width), 0, extent.Width - 1), dy = Math.Clamp((int)MathF.Floor(donorUv.Y * extent.Height), 0, extent.Height - 1), d = (dy * extent.Width + dx) * 4;
            var uv = RenderViewInputs.TexelUv(new((x + .5f) / extent.Width, (y + .5f) / extent.Height), settings.RenderWidth, settings.RenderHeight);
            var surface = currentView.Sample(uv, currentS[i + 3]); var previousSurface = previousView.Project(surface.WorldPosition);
            bool depth = currentS[i + 3] == 1f && oldS[d + 3] == 1f || currentS[i + 3] < 1f && oldS[d + 3] < 1f
                && previousSurface.Valid && Math.Abs(oldS[d + 3] - previousSurface.DeviceDepth) <= temporal.Options.DeviceDepthTolerance;
            bool use = projection.Valid && anchor[i + 3] == 1f && oldAnchor[d + 3] == 1f
                && Vector3.Distance(point, new(oldAnchor[d], oldAnchor[d + 1], oldAnchor[d + 2])) <= temporal.Options.MaximumAnchorDistance && depth;
            if (use) accepted++; else if (anchor[i + 3] == 1f && !depth) depthRejected++;
            valid &= decision[i + 2] == (use ? 1f : 0f);
            for (int c = 0; c < 3; c++) foreach (bool scattering in new[] { true, false })
            {
                var current = scattering ? currentS : currentT; var old = scattering ? oldS : oldT; var actual = scattering ? actualS : actualT;
                float lo = current[i + c], hi = lo;
                for (int ny = -1; ny <= 1; ny++) for (int nx = -1; nx <= 1; nx++)
                { int n = (Math.Clamp(y + ny, 0, extent.Height - 1) * extent.Width + Math.Clamp(x + nx, 0, extent.Width - 1)) * 4 + c; lo = Math.Min(lo, current[n]); hi = Math.Max(hi, current[n]); }
                double expected = use ? current[i + c] + ((double)Math.Clamp(old[d + c], lo, hi) - current[i + c]) * temporal.Options.HistoryWeight : current[i + c];
                max = Math.Max(max, Math.Abs(actual[i + c] - expected)); valid &= float.IsFinite(actual[i + c]) && Math.Abs(actual[i + c] - expected) <= 2e-6d;
            }
            valid &= actualS[i + 3] == currentS[i + 3] && actualT[i + 3] == 1f;
        }
        Check(name + "-independent-projection-and-transport", valid, "All donors use independent CPU world projection/depth/hit tests and current 3x3 S/T bounds, absolute transport tolerance 2e-6; accepted=" + accepted + ", depthRejected=" + depthRejected + ", max=" + max.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        return depthRejected;
    }
}
