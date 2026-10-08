using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int ReflectionQualityWidth = 48, ReflectionQualityHeight = 32;
    private static readonly float[] ReflectionQualityRoughness = [.1f, .45f, .85f];
    private static readonly Vector3 ReflectionQualityBase = new(.65f, .55f, .4f);

    private static int StaticProbeReflectionQualityRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var summary = new ReflectionQualitySummary { Runtime = report.Runtime };
        try
        {
            ReflectionQualityCpu(report.BuildHash, summary); AuthoringCatalogCpuChecks();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                ReflectionQualityGpu(new(cooker), options["--shaders"], output, report, summary); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure;
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, ReflectionQualityJson.Default.ReflectionQualitySummary) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static void ReflectionQualityCpu(string hash, ReflectionQualitySummary summary)
    {
        float[] faceValues = [1, 2, 4, 6, 9, 12];
        var cornerControl = new TextureCubeAsset(1, faceValues.Select(value => new[] { value, value, value, 1f }).ToArray());
        var corner = ReflectionQualityCubeSample(cornerControl, Vector3.One, 0);
        var legacyCorner = StaticSpecularCubeSample(cornerControl, Vector3.One, 0);
        Check("reflection-quality-seamless-corner-cpu-control", Math.Abs(corner.X - 14f / 3) < .000002f
            && corner.X == corner.Y && corner.Y == corner.Z && corner.W == 1 && Math.Abs(corner.X - legacyCorner.X) > .1f,
            "Known 1px +X/+Y/+Z face values 1/4/9 yield the recommended incident-corner mean 14/3. This evaluation-only reference differs from the unchanged legacy single-face corner lookup.");
        var room = StaticProbeRoomScene(hash, StaticProbeRoomMaterial()).ToForwardFrameInput().Scene;
        var box = new StaticProbeParallaxBox(new(-2), new(2)); var center = new Vector3(.3f, -.2f, .4f);
        (string Name, Vector3 Point, Vector3 Ray)[] cases = [
            ("axis-parallel-inside", new(.8f, .4f, .25f), Vector3.UnitZ),
            ("face-outward-zero-distance", new(2, .4f, .25f), Vector3.UnitX),
            ("face-inward-positive-exit", new(2, .4f, .25f), -Vector3.UnitX),
            ("edge-tangent-positive-exit", new(2, 2, .25f), Vector3.UnitZ),
            ("outside-fallback", new(2.001f, .4f, .25f), Vector3.UnitZ)
        ];
        foreach (var value in cases)
        {
            var direction = ReflectionQualityBoxDirection(room, box, new(value.Point), new(value.Ray), new(center));
            bool outside = value.Point.X > 2;
            Check("reflection-quality-reference-" + value.Name, double.IsFinite(direction.X) && Math.Abs(direction.Dot(direction) - 1) < 1e-10
                && (!outside || ReflectionQualityAngle(direction, new(value.Ray)) < 1e-6), "Independent triangle exit with explicit boundary direction; outside uses unprojected reflection.");
            summary.ReferenceCases.Add(new(value.Name, ReflectionQualityVector(value.Point), ReflectionQualityVector(value.Ray), ReflectionQualityVector(direction)));
        }
        // A mirrored camera across z=.25 produces the outgoing ray without copying the shader's reflection equation.
        var origin = new VisibilityD3(1, -.5, 5); var point = new VisibilityD3(.25, .2, .25);
        var mirror = new VisibilityD3(origin.X, origin.Y, .5 - origin.Z); var ray = ReflectionQualityNormalize(point - mirror);
        Check("reflection-quality-mirror-plane-reference", ray.Z > 0 && ray.X < 0 && ray.Y > 0, "Plane-mirrored camera gives the reflected ray; independent first triangle gives its actual receiver hit.");
        var actual = SceneTuningFirst(room, point, ray, 1e-8, 100);
        var projected = ReflectionQualityBoxDirection(room, box, point, ray, new(center));
        var truth = ReflectionQualityNormalize(ReflectionQualityAdd(point, ray * actual.Axis) - new VisibilityD3(center));
        Check("reflection-quality-room-triangle-control", actual.ObjectId == 1 && ReflectionQualityAngle(projected, truth) < 1e-6,
            "For a closed AABB room only, the proxy's independent triangle hit equals the real shape hit; this is a fixture identity, not a general quality threshold.");
    }

    private static StaticSpecularProbeCaptureOptions ReflectionQualityOptions(string name, bool room)
        => new(name, room ? new(.3f, -.2f, .4f) : new(-2, -.3f, 1), 8, 32, StaticDiffuseProbeSource.DirectAndEmissionOnly)
        { DiffuseSize = 3, SpecularSize = 16, Samples = 32, NearPlane = .05f, FarPlane = 12,
            ParallaxBox = room ? new(new(-2), new(2)) : new(new(-4, -2.5f, 0), new(0, 2.5f, 2.4f)) };

    private static ForwardCamera ReflectionQualityCamera(bool room, int camera)
    {
        Vector3 target = room ? new(0, 0, .25f) : new(-2, 0, .04f);
        Vector3 eye = target + (camera == 0 ? new Vector3(3, -3, 5) : new Vector3(-3, 3, 5));
        var projection = Matrix4x4.CreateOrthographic(6, 5, .05f, 30); projection.M22 = -projection.M22;
        return ForwardCamera.Patch with { Eye = eye, ViewDirection = Vector3.Normalize(eye - target), Orthographic = true,
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitZ) * projection, Ambient = 0, LightIntensity = 0 };
    }

    private static RenderSceneFrame ReflectionQualityReceivers(string hash, bool room, int camera, float roughness, RenderShaderDefinition? material)
    {
        var input = Input(hash); var b = new RenderSceneBuilder(); b.AddMesh(ForwardGeometry.Quad("receiver", 0));
        b.AddMaterial(input.Scene.Materials[0] with { Id = "receiver", BaseColorLinear = new(ReflectionQualityBase, 1), Metallic = .7f,
            Roughness = roughness, ProgramBinding = material?.MaterialBinding("receiver") });
        Vector3[] positions = room ? [new(-.9f, -.7f, .25f), new(.1f, .2f, .25f), new(.9f, .8f, .25f)]
            : [new(-3, -1, .04f), new(-1.3f, -.8f, .04f), new(-1, 1.6f, .04f)];
        for (int i = 0; i < positions.Length; i++) b.AddInstance("receiver-" + i, "receiver", "receiver", Matrix4x4.CreateScale(.85f, .85f, 1) * Matrix4x4.CreateTranslation(positions[i]), (uint)i + 1, false);
        return b.AddCamera("view", ReflectionQualityCamera(room, camera)).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }

    private static RenderShaderDefinition ReflectionQualityMaterial(StaticSpecularProbe probe, string mode)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var s = b.MaterialSurface();
        ShaderExpr<ShaderFloat3> radiance;
        if (mode == "direction")
        {
            var direction = MaterialSpecularProbe.SampleDirection(b, s, probe);
            g.RegisterNative(new("qualityDirectionColor", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "direction*0.5+0.5", [ShaderStage.Fragment], []));
            radiance = g.Call<ShaderFloat3>("qualityDirectionColor", null, ShaderValue.From(direction));
        }
        else if (mode == "box") radiance = MaterialSpecularProbe.Radiance(b, s, [probe], outsideRadiance: Vector3.Zero);
        else
        {
            // Same owned Cube, BRDF, influence and zero outside as the local helper, with the ordinary unprojected environment direction.
            radiance = MaterialEnvironment.SpecularRadiance(g, s, b.Cube("reflection_0", probe.SpecularCube), probe.SpecularCube.MipCount, g.Constant(1f), g.Constant(0f));
            var position = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
            g.RegisterNative(new("qualityInfluence", ShaderValueType.Float, ShaderSemantic.None,
                [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("radius", ShaderValueType.Float)],
                "pow(max(1.0-dot(point-center,point-center)/(radius*radius),0.0),2.0)", [ShaderStage.Fragment], []));
            var weight = g.Call<ShaderFloat>("qualityInfluence", null, ShaderValue.From(position), ShaderValue.From(g.Constant(probe.Position, ShaderSemantic.WorldPosition)), ShaderValue.From(g.Constant(probe.InfluenceRadius)));
            radiance = g.Scale(radiance, weight);
        }
        return b.BuildSurface("reflectionQuality", s with { LightingRadiance = radiance });
    }

    private static void ReflectionQualityGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report, ReflectionQualitySummary summary)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        foreach (bool room in new[] { true, false })
        {
            string name = room ? "aabb-room" : "workshop";
            var sourceScene = room ? StaticProbeRoomScene(report.BuildHash, StaticProbeRoomMaterial()) : SceneTuningScene(report.BuildHash, false);
            byte[] sourceBytes;
            if (room)
            {
                var settings = new RenderPipelineSettings(32, 32, 32, 32); using var sourceSession = job.CreateSession(paths, settings, effects);
                try
                {
                    report.Device ??= sourceSession.DeviceInfo;
                    var applied = job.TryApply(sourceSession, sourceSession.Revision, sourceScene, "world", settings, effects,
                        c => { c.Material("room", StaticProbeRoomMaterial()); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                    Check("reflection-quality-capture-author-" + name, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
                    if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired); sourceBytes = job.SaveCurrent(sourceSession);
                }
                finally { sourceSession.Dispose(); report.Teardowns.Add(sourceSession.Resources()); }
            }
            else sourceBytes = SceneTuningCapturePackage(job, paths, effects, 32, sourceScene, report);
            File.WriteAllBytes(Path.Combine(output, name + "-capture.dpv"), sourceBytes);
            var package = DevelopmentPipelinePackage.Load(sourceBytes); var options = ReflectionQualityOptions(name, room);
            var baked = new StaticSpecularProbeBakeJob().Bake(package, sourceScene.ToForwardFrameInput(), options); report.Teardowns.Add(baked.Teardown);
            StaticSpecularProbeBakeJob.RequireCurrentSource(baked.Probe, package, sourceScene.ToForwardFrameInput(), options);
            var asset = StaticProbeAsset.Create(baked.Probe, options); File.WriteAllBytes(Path.Combine(output, name + ".spb"), asset.Save());
            for (int face = 0; face < 6; face++) File.WriteAllBytes(Path.Combine(output, name + "-capture-" + face + ".raw"), MemoryMarshal.AsBytes(baked.CapturedRadiance.CopyFace(face).AsSpan()).ToArray());
            var sceneMetric = new ReflectionQualityScene { Name = name, CaptureFaces = baked.CapturedFaces, CaptureSize = options.CaptureSize,
                SpecularSize = options.SpecularSize, Samples = options.Samples, CapturePackageSha256 = package.PayloadSha256,
                SourceInputSha256 = baked.Probe.Provenance.Capture.SourceInputSha256, SpecularCubeSha256 = baked.Probe.SpecularCube.ContentSha256,
                SourceInstances = sourceScene.InstanceCount, SourceTriangles = sourceScene.ToForwardFrameInput().Scene.Instances.Sum(i => sourceScene.ToForwardFrameInput().Scene.Meshes[i.MeshIndex].Indices.Length / 3) };
            summary.Scenes.Add(sceneMetric);
            Check("reflection-quality-one-real-capture-" + name, baked.CapturedFaces == 6 && baked.ExplicitLinearTensorReadbackBytes == 98304,
                "One explicit same-Scene C32 Capture is reused by every Camera/roughness/direction and box on/off draw.");
            var proxy = ReflectionQualityProxy(report.BuildHash, options.ParallaxBox!);
            foreach (string mode in new[] { "none", "box", "direction" })
            {
                var material = ReflectionQualityMaterial(baked.Probe, mode); var settings = new RenderPipelineSettings(ReflectionQualityWidth, ReflectionQualityHeight, ReflectionQualityWidth, ReflectionQualityHeight);
                using var session = job.CreateSession(paths, settings, effects);
                try
                {
                    var firstScene = ReflectionQualityReceivers(report.BuildHash, room, 0, ReflectionQualityRoughness[0], material);
                    var applied = job.TryApply(session, session.Revision, firstScene, "world", settings, effects,
                        c => { c.Material("receiver", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                    Check("reflection-quality-public-apply-" + name + "-" + mode, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public Material/Scene/Camera composed once; values vary without Capture or Cook.");
                    if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                    foreach (int camera in new[] { 0, 1 }) foreach (float roughness in ReflectionQualityRoughness)
                    {
                        var scene = ReflectionQualityReceivers(report.BuildHash, room, camera, roughness, material); var input = scene.ToForwardFrameInput();
                        string tag = name + "-" + mode + "-c" + camera + "-r" + roughness.ToString("0.00", CultureInfo.InvariantCulture);
                        var capture = session.Capture(input); var hdr = session.ReadPipelineTensor("extracted");
                        File.WriteAllBytes(Path.Combine(output, tag + ".raw"), MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray()); PngCapture.Write(Path.Combine(output, tag + ".png"), capture.ColorRgba, ReflectionQualityWidth, ReflectionQualityHeight);
                        var metric = ReflectionQualityMeasure(sourceScene.ToForwardFrameInput().Scene, proxy, input.Scene, baked.Probe, mode, camera, roughness, hdr);
                        sceneMetric.Renders.Add(metric);
                        summary.GpuContractObservations.Add(new("reflection-quality-gpu-contract-" + tag, metric.CheckedPixels >= 8 && metric.ReceiverCount == 3 && metric.MaximumGpuContractError < (mode == "direction" ? .0003 : .006),
                            "GPU contract against independent mirrored camera/triangle exit and CPU Cube+BRDF sampling; geometric quality is a separate recorded metric. pixels=" + metric.CheckedPixels + "; max=" + metric.MaximumGpuContractError.ToString("R", CultureInfo.InvariantCulture)));
                        _ = session.Draw(input);
                        Check("reflection-quality-normal-zero-" + tag, session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Quality readbacks are explicit; normal Draw copies no image/tensor.");
                        if (room && mode == "box" && camera == 0 && roughness == ReflectionQualityRoughness[0])
                        {
                            byte[] owned = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "aabb-owned.dpv"), owned); var loaded = DevelopmentPipelinePackage.Load(owned);
                            using var cold = loaded.CreateRenderer();
                            try
                            {
                                var coldInput = ReflectionQualityReceivers(report.BuildHash, room, camera, roughness, null); var frame = cold.CaptureComposition(coldInput, "world"); var raw = cold.ReadPipelineTensor("extracted");
                                Check("reflection-quality-owned-cold", frame.ColorRgba.AsSpan().SequenceEqual(capture.ColorRgba) && raw.AsSpan().SequenceEqual(hdr), "One fresh owned renderer restores exact HDR/RGBA without source Capture, C# author or Cook.");
                                File.WriteAllBytes(Path.Combine(output, "aabb-owned-cold.raw"), MemoryMarshal.AsBytes(raw.AsSpan()).ToArray());
                            }
                            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                        }
                    }
                }
                finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            }
            Check("reflection-quality-observations-complete-" + name, sceneMetric.Renders.Count == 18,
                "Two Cameras, three roughness values, three receivers and box on/off plus typed direction diagnostics. Quality errors are observations; no monotonic improvement or universal threshold is asserted.");
            if (room) ReflectionQualityDeferredDirection(job, paths, effects, sourceScene.ToForwardFrameInput().Scene, proxy, baked.Probe, output, report, summary);
        }
        summary.TotalCaptureFaces = summary.Scenes.Sum(s => s.CaptureFaces);
        Check("reflection-quality-normal-resource-reclamation", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0 && !t.Poisoned), "All source, candidate, capture, receiver and cold renderer owners reclaim tracked native/GPU resources.");
        // Preserve the complete directional/quality matrix even when a numerical contract fails. This
        // changes only diagnostic timing: every original numerical condition remains authoritative.
        summary.GpuContractObservationsComplete = true;
        foreach (var contract in summary.GpuContractObservations) Check(contract.Name, contract.Passed, contract.Detail);
    }

    private static void ReflectionQualityDeferredDirection(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineShaderPaths effects,
        ForwardScene source, ForwardScene proxy, StaticSpecularProbe probe, string output, PipelineReport report, ReflectionQualitySummary summary)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var direction = MaterialSpecularProbe.SampleDirection(b, b.Surface, probe);
        b.Graph.RegisterNative(new("qualityDirectionColor", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "direction*0.5+0.5", [ShaderStage.Compute], []));
        var lighting = b.BuildRadiance("reflectionQualityDirection", b.Graph.Call<ShaderFloat3>("qualityDirectionColor", null, ShaderValue.From(direction)), false);
        var materialBuilder = new RenderShaderBuilder(RenderShaderKind.Material); var material = materialBuilder.BuildSurface("reflectionQualityGBuffer", materialBuilder.MaterialSurface());
        var scene = ReflectionQualityReceivers(report.BuildHash, true, 0, .45f, material); var input = scene.ToForwardFrameInput();
        var settings = new RenderPipelineSettings(ReflectionQualityWidth, ReflectionQualityHeight, ReflectionQualityWidth, ReflectionQualityHeight);
        using var session = job.CreateSession(paths, settings, effects);
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => { c.Material("receiver", material); return c.Deferred("scene", "world", "view", lighting).Color; }, RenderTargetProfile.WindowsDeferred);
            Check("reflection-quality-deferred-direction-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Same owned Probe and typed SampleDirection on the same-frame G-buffer Surface.");
            if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
            var frame = session.Capture(input); var hdr = session.ReadDeferredLighting().Values;
            File.WriteAllBytes(Path.Combine(output, "aabb-deferred-direction.raw"), MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
            PngCapture.Write(Path.Combine(output, "aabb-deferred-direction.png"), frame.ColorRgba, ReflectionQualityWidth, ReflectionQualityHeight);
            var metric = ReflectionQualityMeasure(source, proxy, input.Scene, probe, "direction", 0, .45f, hdr); summary.DeferredDirectionControl = metric;
            summary.GpuContractObservations.Add(new("reflection-quality-deferred-direction-contract", metric.CheckedPixels >= 8 && metric.ReceiverCount == 3 && metric.MaximumGpuContractError < .0003,
                "One separate Deferred numerical control; independent mirrored Camera/triangle reference, not a repeated quality matrix. max=" + metric.MaximumGpuContractError.ToString("R", CultureInfo.InvariantCulture)));
            _ = session.Draw(input);
            Check("reflection-quality-deferred-normal-zero", session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "The representative Deferred normal Draw copies no image/tensor.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static ForwardScene ReflectionQualityProxy(string hash, StaticProbeParallaxBox box)
    {
        var input = Input(hash); var b = new RenderSceneBuilder(); b.AddMesh(ForwardGeometry.Cube("proxy")); b.AddMaterial(input.Scene.Materials[0] with { Id = "proxy" });
        b.AddInstance("proxy", "proxy", "proxy", Matrix4x4.CreateScale((box.Maximum - box.Minimum) * .5f) * Matrix4x4.CreateTranslation((box.Maximum + box.Minimum) * .5f), 1, false);
        return b.AddCamera("view", ForwardCamera.Patch).BuildFrame(input.Binding, "view", shadowEnabled: false).ToForwardFrameInput().Scene;
    }

    private static ReflectionQualityRender ReflectionQualityMeasure(ForwardScene capturedScene, ForwardScene proxy, ForwardScene receivers,
        StaticSpecularProbe probe, string mode, int camera, float roughness, float[] actual)
    {
        var result = new ReflectionQualityRender { Mode = mode, Camera = camera, Roughness = roughness }; var ids = new HashSet<uint>();
        var eye = new VisibilityD3(receivers.Camera.Eye); var towardEye = ReflectionQualityNormalize(new(receivers.Camera.ViewDirection));
        var forward = towardEye * -1; var right = ReflectionQualityNormalize(forward.Cross(new(0, 0, 1))); var up = ReflectionQualityNormalize(right.Cross(forward));
        for (int y = 0; y < ReflectionQualityHeight; y++) for (int x = 0; x < ReflectionQualityWidth; x++)
        {
            var origin = ReflectionQualityAdd(eye, ReflectionQualityAdd(right * (6 * ((x + .5) / ReflectionQualityWidth - .5)), up * (5 * (.5 - (y + .5) / ReflectionQualityHeight))));
            var visible = SceneTuningFirst(receivers, origin, forward, .05, 30); if (!double.IsFinite(visible.Axis) || visible.EdgeMargin < .03) continue;
            var point = ReflectionQualityAdd(origin, forward * visible.Axis); ids.Add(visible.ObjectId); result.CheckedPixels++;
            // Reflect the camera ray origin in the receiver's actual z plane; this does not use the production reflection equation.
            var mirrored = new VisibilityD3(origin.X, origin.Y, 2 * point.Z - origin.Z); var ray = ReflectionQualityNormalize(point - mirrored);
            var projected = ReflectionQualityBoxDirection(proxy, probe.ParallaxBox!, point, ray, new(probe.Position));
            var selected = mode == "none" ? ray : projected; var position = new Vector3((float)point.X, (float)point.Y, (float)point.Z);
            var sample = ReflectionQualityCubeSample(probe.SpecularCube, new((float)selected.X, (float)selected.Y, (float)selected.Z), roughness * (probe.SpecularCube.MipCount - 1));
            float weight = MathF.Max(1 - Vector3.DistanceSquared(position, probe.Position) / (probe.InfluenceRadius * probe.InfluenceRadius), 0); weight *= weight;
            var brdf = StaticSpecularBrdf(ReflectionQualityBase, .7f, roughness, (float)towardEye.Z);
            var expected = mode == "direction" ? new Vector3((float)(selected.X * .5 + .5), (float)(selected.Y * .5 + .5), (float)(selected.Z * .5 + .5)) : new Vector3(sample.X, sample.Y, sample.Z) * brdf * weight;
            int offset = (y * ReflectionQualityWidth + x) * 4; var gpu = new Vector3(actual[offset], actual[offset + 1], actual[offset + 2]);
            result.MaximumGpuContractError = Math.Max(result.MaximumGpuContractError, Vector3.Distance(expected, gpu));
            var hit = SceneTuningFirst(capturedScene, point, ray, 1e-7, 100); if (!double.IsFinite(hit.Axis)) { result.ReflectionMisses++; continue; }
            result.ReflectionHits++; var truePoint = ReflectionQualityAdd(point, ray * hit.Axis); var trueDirection = ReflectionQualityNormalize(truePoint - new VisibilityD3(probe.Position));
            var probeRay = truePoint - new VisibilityD3(probe.Position); var seen = SceneTuningFirst(capturedScene, new(probe.Position), probeRay, 1e-7, 1.0001);
            bool visibleToProbe = double.IsFinite(seen.Axis) && seen.Axis >= 1 - 1e-5;
            if (!visibleToProbe) result.HitHiddenFromProbe++;
            double angle = ReflectionQualityAngle(selected, trueDirection); result.MeanAngularErrorDegrees += angle; result.MaximumAngularErrorDegrees = Math.Max(result.MaximumAngularErrorDegrees, angle);
            var trueSample = ReflectionQualityCubeSample(probe.SpecularCube, new((float)trueDirection.X, (float)trueDirection.Y, (float)trueDirection.Z), roughness * (probe.SpecularCube.MipCount - 1));
            double colorError = Vector3.Distance(new(sample.X, sample.Y, sample.Z), new(trueSample.X, trueSample.Y, trueSample.Z));
            result.MeanCapturedCubeDirectionColorError += colorError; result.MaximumCapturedCubeDirectionColorError = Math.Max(result.MaximumCapturedCubeDirectionColorError, colorError);
            if (result.Points.Count < 12) result.Points.Add(new(visible.ObjectId, ReflectionQualityVector(point), hit.ObjectId, visibleToProbe, angle, colorError));
        }
        result.ReceiverCount = ids.Count; result.MeanAngularErrorDegrees /= Math.Max(1, result.ReflectionHits); result.MeanCapturedCubeDirectionColorError /= Math.Max(1, result.ReflectionHits); return result;
    }

    // Evaluation-only seamless Cube reference. The Vulkan Cube Map Corner Texel rule recommends averaging
    // the three incident corner texels when a bilinear tap is beyond both face axes. Other driver methods
    // are permitted by the specification; this fixture does not claim a cross-device corner guarantee.
    // The established TextureCubeAsset.Sample used by Bake and every older oracle remains unchanged.
    private static Vector4 ReflectionQualityCubeSample(TextureCubeAsset cube, Vector3 direction, float lod)
    {
        lod = Math.Clamp(lod, 0, cube.MipCount - 1); int low = (int)MathF.Floor(lod);
        return Vector4.Lerp(Level(low), Level(Math.Min(low + 1, cube.MipCount - 1)), lod - low);
        Vector4 Level(int mip)
        {
            var projection = StaticProbeProject(direction); int size = Math.Max(1, cube.Size >> mip);
            float px = (projection.U + 1) * .5f * size - .5f, py = (projection.V + 1) * .5f * size - .5f;
            int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py); float fx = px - x, fy = py - y;
            Vector4 Texel(int face, int tx, int ty)
            { var data = cube.CopyFace(face, mip); int offset = (ty * size + tx) * 4; return new(data[offset], data[offset + 1], data[offset + 2], data[offset + 3]); }
            Vector4 Tap(int tx, int ty)
            {
                bool outsideX = tx < 0 || tx >= size, outsideY = ty < 0 || ty >= size;
                if (outsideX && outsideY)
                {
                    int cx = Math.Clamp(tx, 0, size - 1), cy = Math.Clamp(ty, 0, size - 1);
                    return (Texel(projection.Face, cx, cy) + Tap(tx, cy) + Tap(cx, ty)) / 3;
                }
                if (outsideX || outsideY)
                {
                    var adjacent = StaticProbeProject(StaticProbeRawDirection(projection.Face, 2f * (tx + .5f) / size - 1, 2f * (ty + .5f) / size - 1));
                    return Texel(adjacent.Face, Math.Clamp((int)MathF.Floor((adjacent.U + 1) * .5f * size), 0, size - 1), Math.Clamp((int)MathF.Floor((adjacent.V + 1) * .5f * size), 0, size - 1));
                }
                return Texel(projection.Face, tx, ty);
            }
            return Vector4.Lerp(Vector4.Lerp(Tap(x, y), Tap(x + 1, y), fx), Vector4.Lerp(Tap(x, y + 1), Tap(x + 1, y + 1), fx), fy);
        }
    }

    private static VisibilityD3 ReflectionQualityBoxDirection(ForwardScene proxy, StaticProbeParallaxBox box, VisibilityD3 point, VisibilityD3 ray, VisibilityD3 capture)
    {
        if (point.X < box.Minimum.X || point.Y < box.Minimum.Y || point.Z < box.Minimum.Z || point.X > box.Maximum.X || point.Y > box.Maximum.Y || point.Z > box.Maximum.Z) return ray;
        // The public contract includes a zero-distance outgoing boundary hit. Inward and tangent starts use the first positive triangle.
        bool outgoing = point.X == box.Minimum.X && ray.X < -1e-8 || point.X == box.Maximum.X && ray.X > 1e-8
            || point.Y == box.Minimum.Y && ray.Y < -1e-8 || point.Y == box.Maximum.Y && ray.Y > 1e-8
            || point.Z == box.Minimum.Z && ray.Z < -1e-8 || point.Z == box.Maximum.Z && ray.Z > 1e-8;
        if (outgoing) return ReflectionQualityNormalize(point - capture);
        var hit = SceneTuningFirst(proxy, point, ray, 1e-9, 1e8); if (!double.IsFinite(hit.Axis)) throw new RenderContractException("VERIFY_REFLECTION_BOX_TRIANGLE_EXIT");
        return ReflectionQualityNormalize(ReflectionQualityAdd(point, ray * hit.Axis) - capture);
    }
    private static VisibilityD3 ReflectionQualityNormalize(VisibilityD3 value) => value * (1 / Math.Sqrt(value.Dot(value)));
    private static VisibilityD3 ReflectionQualityAdd(VisibilityD3 a, VisibilityD3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    private static double ReflectionQualityAngle(VisibilityD3 a, VisibilityD3 b) => Math.Acos(Math.Clamp(a.Dot(b) / Math.Sqrt(a.Dot(a) * b.Dot(b)), -1, 1)) * 180 / Math.PI;
    private static StaticProbeAssetVector3 ReflectionQualityVector(Vector3 value) => new(value.X, value.Y, value.Z);
    private static StaticProbeAssetVector3 ReflectionQualityVector(VisibilityD3 value) => new((float)value.X, (float)value.Y, (float)value.Z);
}

internal sealed class ReflectionQualitySummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string? Failure { get; set; }
    public string Scope { get; set; } = "Two opaque static Scenes: a closed AABB control and the existing slanted-wall/column/door Workshop. One C32 Capture each, reused for two orthographic Cameras, three roughness values and three actual receiver planes. Independent double mirror-plane and ray/triangle first-hit references. GPU numerical contract is separate from geometry quality. Hit-direction Cube color is a same-captured-prefilter proxy, not path tracing, a new receiver GGX integral or visibility correction. Hidden true hits and missing reflection rays remain explicit. Roughness smoothing is not asserted to improve quality. No Console, universal GI, 1080p, long-term 60 FPS or other Target certification.";
    public string CubeSamplingReference { get; set; } = "Evaluation-only bilinear/trilinear sampler with Vulkan's recommended three-incident-face corner average; observed current device only. The specification permits alternative corner methods. Existing Bake/TextureCubeAsset.Sample and old regression oracles are unchanged. Fixed GPU contract tolerances are unchanged.";
    public int TotalCaptureFaces { get; set; }
    public ReflectionQualityRender? DeferredDirectionControl { get; set; }
    public bool GpuContractObservationsComplete { get; set; }
    public List<PipelineCheck> GpuContractObservations { get; set; } = [];
    public List<ReflectionQualityReferenceCase> ReferenceCases { get; set; } = [];
    public List<ReflectionQualityScene> Scenes { get; set; } = [];
}
internal sealed record ReflectionQualityReferenceCase(string Name, StaticProbeAssetVector3 Point, StaticProbeAssetVector3 Ray, StaticProbeAssetVector3 Projected);
internal sealed record ReflectionQualityPoint(uint ReceiverId, StaticProbeAssetVector3 Position, uint TrueHitObjectId, bool HitVisibleFromProbe, double AngularErrorDegrees, double CapturedCubeColorError);
internal sealed class ReflectionQualityScene
{
    public string Name { get; set; } = "";
    public int SourceInstances { get; set; }
    public int SourceTriangles { get; set; }
    public int CaptureFaces { get; set; }
    public int CaptureSize { get; set; }
    public int SpecularSize { get; set; }
    public int Samples { get; set; }
    public string CapturePackageSha256 { get; set; } = "";
    public string SourceInputSha256 { get; set; } = "";
    public string SpecularCubeSha256 { get; set; } = "";
    public List<ReflectionQualityRender> Renders { get; set; } = [];
}
internal sealed class ReflectionQualityRender
{
    public string Mode { get; set; } = "";
    public int Camera { get; set; }
    public float Roughness { get; set; }
    public int CheckedPixels { get; set; }
    public int ReceiverCount { get; set; }
    public int ReflectionHits { get; set; }
    public int ReflectionMisses { get; set; }
    public int HitHiddenFromProbe { get; set; }
    public double MaximumGpuContractError { get; set; }
    public double MeanAngularErrorDegrees { get; set; }
    public double MaximumAngularErrorDegrees { get; set; }
    public double MeanCapturedCubeDirectionColorError { get; set; }
    public double MaximumCapturedCubeDirectionColorError { get; set; }
    public List<ReflectionQualityPoint> Points { get; set; } = [];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ReflectionQualitySummary))]
internal sealed partial class ReflectionQualityJson : JsonSerializerContext;
