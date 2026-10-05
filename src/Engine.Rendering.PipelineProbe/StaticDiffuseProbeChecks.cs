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
    private const int ProbeTestSize = 16;
    private static readonly Vector3 ProbeTestBase = new(.4f, .5f, .6f);
    private static readonly Vector3 ProbeTestLight = new(.1f, .2f, .3f);
    private static readonly Vector3 ProbeTestOutside = new(.05f, .01f, .025f);
    private static StaticDiffuseProbeCaptureOptions ProbeTestOptions(string id, Vector3 position) =>
        new(id, position, .6f, ProbeTestSize, StaticDiffuseProbeSource.DirectAndEmissionOnly) { DiffuseSize = 3, Samples = 32 };

    private static int StaticDiffuseProbeRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            StaticProbeCameraChecks(); AuthoringCatalogCpuChecks();
            if (gpu)
            {
                var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                StaticProbeGpu(new RenderAuthoringJob(cooker), options["--shaders"], output, report);
                report.GpuStatus = "passed";
            }
            Check("probe-scope", true, "Bounded static single-bounce diffuse creation and one/two local donors only. Directional shadow/cascade, visibility moments, dynamic GI and general video quality are outside this test.");
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.GetType().Name + ": " + error.Message; Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void StaticProbeReject(string name, Action action, string code)
    {
        try { action(); }
        catch (RenderContractException error) { Check("probe-reject-" + name, error.Code == code, "Expected " + code + "; received " + error.Code); return; }
        throw new RenderContractException("VERIFY_PROBE_REJECTION_MISSING_" + name);
    }
    private static void StaticProbeCameraChecks()
    {
        var options = ProbeTestOptions("cpu", new(.25f, -.5f, .125f));
        foreach (CubeFace face in Enum.GetValues<CubeFace>())
        {
            var camera = StaticDiffuseProbeBakeJob.CameraForFace(ForwardCamera.Patch, options, face); float maximum = 0;
            foreach (var uv in new[] { new Vector2(0, 0), new Vector2(-.75f, .25f), new Vector2(.375f, -.625f), new Vector2(.875f, .875f) })
            {
                var direction = StaticProbeRawDirection((int)face, uv.X, uv.Y); var point = options.Position + direction * 2;
                var clip = Vector4.Transform(new Vector4(point, 1), camera.ViewProjection);
                maximum = MathF.Max(maximum, Vector2.Distance(new(clip.X / clip.W, clip.Y / clip.W), uv));
            }
            Check("probe-camera-independent-" + face, maximum < 1e-5f && camera.Eye == options.Position && camera.Exposure == 1 && !camera.Orthographic,
                "Independent face-axis table projects top-left cube coordinates to identical NDC; max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
        }
        StaticProbeReject("source-intent", () => StaticDiffuseProbeBakeJob.CameraForFace(ForwardCamera.Patch, options with { Source = StaticDiffuseProbeSource.Unspecified }, CubeFace.PositiveX), "PROBE_CAPTURE_SOURCE_INTENT");
        StaticProbeReject("nan-radius", () => StaticDiffuseProbeBakeJob.CameraForFace(ForwardCamera.Patch, options with { InfluenceRadius = float.NaN }, CubeFace.PositiveX), "PROBE_POSITION_RADIUS");
        StaticProbeReject("tiny-radius", () => StaticDiffuseProbeBakeJob.CameraForFace(ForwardCamera.Patch, options with { InfluenceRadius = float.Epsilon }, CubeFace.PositiveX), "PROBE_POSITION_RADIUS");
        StaticProbeReject("extent", () => StaticDiffuseProbeBakeJob.CameraForFace(ForwardCamera.Patch, options with { CaptureSize = 65 }, CubeFace.PositiveX), "PROBE_CAPTURE_BOUNDS");
    }

    private static RenderShaderDefinition StaticProbeRoomMaterial()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        b.SetLighting(new RenderLighting([RenderLight.Point("center", Vector3.Zero, ProbeTestLight, 8, 8)]));
        g.RegisterNative(new("probeRoomEmission", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "float3(2+3*max(-n.x,0)+6*max(n.x,0),1+5*max(-n.y,0)+8*max(n.y,0),0.5+7*max(-n.z,0)+10*max(n.z,0))", [ShaderStage.Fragment], []));
        return b.BuildSurface("probeRoom", surface with { LightingRadiance = MaterialLighting.Direct(g, surface),
            Emission = g.Call<ShaderFloat3>("probeRoomEmission", null, ShaderValue.From(surface.Normal)) });
    }
    private static RenderSceneFrame StaticProbeRoomScene(string hash, RenderShaderDefinition material)
    {
        var input = Input(hash); var mesh = ForwardGeometry.Cube("roomMesh");
        var vertices = mesh.Vertices.Select(v => new ForwardVertex(v.Position, -v.Normal, v.Uv)).ToArray();
        string sha = Hash(MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray()).ToArray());
        mesh = mesh with { Vertices = vertices, AssetSha256 = sha, SourceSymbol = "StaticProbeRoom.inwardNormals" };
        var b = new RenderSceneBuilder(); b.AddMesh(mesh);
        b.AddMaterial(input.Scene.Materials[0] with { Id = "room", BaseColorLinear = new(ProbeTestBase, 1), Metallic = 0, Roughness = .6f, ProgramBinding = material.MaterialBinding("room") });
        b.AddInstance("room", "roomMesh", "room", Matrix4x4.CreateScale(2), 1, false);
        return b.AddCamera("view", ForwardCamera.Patch).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }
    private static RenderSceneFrame StaticProbeReceiverScene(string hash, RenderShaderDefinition? material)
    {
        var input = Input(hash); var b = new RenderSceneBuilder(); b.AddMesh(ForwardGeometry.Quad());
        b.AddMaterial(input.Scene.Materials[0] with { Id = "receiver", BaseColorLinear = new(ProbeTestBase, 1), Metallic = .25f, Roughness = .6f, ProgramBinding = material?.MaterialBinding("receiver") });
        b.AddInstance("receiver", "quad", "receiver", Matrix4x4.Identity, 1, false);
        return b.AddCamera("view", ForwardCamera.Patch).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }
    private static RenderShaderDefinition StaticProbeReceiverMaterial(StaticDiffuseProbe[] probes)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var surface = b.MaterialSurface();
        var indirect = MaterialDiffuseProbe.Radiance(b, surface, probes, outsideIrradiance: ProbeTestOutside);
        return b.BuildSurface("probeReceiver", surface with { LightingRadiance = indirect });
    }

    private static void StaticProbeGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(ProbeTestSize, ProbeTestSize, ProbeTestSize, ProbeTestSize);
        var roomMaterial = StaticProbeRoomMaterial(); var room = StaticProbeRoomScene(report.BuildHash, roomMaterial); byte[] sourceBytes;
        using (var sourceSession = job.CreateSession(paths, settings, effects))
        {
            report.Device = sourceSession.DeviceInfo;
            var applied = job.TryApply(sourceSession, sourceSession.Revision, room, "world", settings, effects,
                c => { c.Material("room", roomMaterial); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            Check("probe-source-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
            if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
            sourceBytes = job.SaveCurrent(sourceSession); sourceSession.Dispose(); report.Teardowns.Add(sourceSession.Resources());
        }
        File.WriteAllBytes(Path.Combine(output, "capture-source.dpv"), sourceBytes); var package = DevelopmentPipelinePackage.Load(sourceBytes);
        var source = room.ToForwardFrameInput(); var options = ProbeTestOptions("left", Vector3.Zero); var bakeJob = new StaticDiffuseProbeBakeJob();
        var baked = bakeJob.Bake(package, source, options); report.Teardowns.Add(baked.Teardown);
        Check("probe-six-hdr-captures", baked.CapturedFaces == 6 && baked.ExplicitLinearTensorReadbackBytes == 6L * ProbeTestSize * ProbeTestSize * 16,
            "Six dedicated creation captures return real float HDR; explicit tensor bytes exclude other diagnostic transfers.");
        var cubeCopies = Enumerable.Range(0, 6).Select(face => baked.CapturedRadiance.CopyFace(face)).ToArray();
        float rawMaximum = 0; int hdr = 0;
        for (int face = 0; face < 6; face++)
        {
            var normal = -StaticProbeRawDirection(face, 0, 0);
            for (int y = 0; y < ProbeTestSize; y++) for (int x = 0; x < ProbeTestSize; x++)
            {
                var p = StaticProbeRawDirection(face, 2f * (x + .5f) / ProbeTestSize - 1, 2f * (y + .5f) / ProbeTestSize - 1) * 2;
                var expected = StaticProbeEmission(face) + StaticProbeDirect(p, normal); int offset = (y * ProbeTestSize + x) * 4;
                var actual = new Vector3(cubeCopies[face][offset], cubeCopies[face][offset + 1], cubeCopies[face][offset + 2]);
                rawMaximum = MathF.Max(rawMaximum, Vector3.Distance(expected, actual)); if (actual.X > 1 || actual.Y > 1 || actual.Z > 1) hdr++;
            }
        }
        Check("probe-independent-direct-emission-hdr", rawMaximum < .004f && hdr == 6 * ProbeTestSize * ProbeTestSize,
            "Independent ray-plane / Point-GGX / face emission reference; all HDR texels exceed one. max=" + rawMaximum.ToString("R", CultureInfo.InvariantCulture));
        float diffuseMaximum = StaticProbeDiffuseOracle(baked.CapturedRadiance, baked.Probe.DiffuseCube, options.Samples);
        Check("probe-independent-cosine-convolution", diffuseMaximum < .0002f,
            "Independent cube projection / bilinear edges / base-2 radical inverse / cosine estimator; max=" + diffuseMaximum.ToString("R", CultureInfo.InvariantCulture));
        StaticDiffuseProbeBakeJob.RequireCurrentSource(baked.Probe, package, source, options);
        Check("probe-source-provenance", baked.Probe.Provenance.CapturePackageSha256 == package.PayloadSha256
            && baked.Probe.Provenance.SourceStateSha256 == source.Binding.StateSha256 && !baked.Probe.Provenance.Shadows,
            "Capture products, actual source hash and unchanged simulation binding are separate from derived probe pixels.");
        var changed = source with { Scene = source.Scene with { Instances = source.Scene.Instances.Select(i => i with { World = Matrix4x4.CreateScale(2.1f) }).ToArray() } };
        StaticProbeReject("stale-geometry", () => StaticDiffuseProbeBakeJob.RequireCurrentSource(baked.Probe, package, changed, options), "PROBE_CAPTURE_SOURCE_STALE");
        StaticProbeReject("capture-shadow", () => bakeJob.Bake(package, source with { ShadowEnabled = true }, options), "PROBE_CAPTURE_SHADOW_UNSUPPORTED");
        StaticProbeReject("capture-extent-mismatch", () => bakeJob.Bake(package, source, options with { CaptureSize = 17 }), "PROBE_CAPTURE_EXTENT");
        cubeCopies[0][0] = 999; Check("probe-owned-public-cube-copy", baked.CapturedRadiance.CopyFace(0)[0] != 999, "An exported array cannot mutate owned capture or final assets.");
        var secondOptions = ProbeTestOptions("right", new(.5f, 0, 0)) with { InfluenceRadius = 1 }; var second = bakeJob.Bake(package, source, secondOptions); report.Teardowns.Add(second.Teardown);
        float secondDiffuseMaximum = StaticProbeDiffuseOracle(second.CapturedRadiance, second.Probe.DiffuseCube, secondOptions.Samples);
        Check("probe-second-position-convolution", secondDiffuseMaximum < .0002f && second.Probe.ContentSha256 != baked.Probe.ContentSha256,
            "A separate local position is actually captured; both products have independent convolution/provenance.");

        using var receiver = job.CreateSession(paths, settings, effects); byte[] pixels = []; DevelopmentPipelinePackage? savedPackage = null; byte[] saved = [];
        foreach (var probes in new[] { new[] { baked.Probe }, new[] { baked.Probe, second.Probe } })
        {
            var material = StaticProbeReceiverMaterial(probes); var scene = StaticProbeReceiverScene(report.BuildHash, material);
            var applied = job.TryApply(receiver, receiver.Revision, scene, "world", settings, effects,
                c => { c.Material("receiver", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            Check("probe-material-public-apply-" + probes.Length, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
            if (applied.Application?.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
            var input = scene.ToForwardFrameInput(); pixels = receiver.Capture(input).ColorRgba; var actual = receiver.ReadPipelineTensor("extracted"); float maximum = 0; int covered = 0, outside = 0, normalized = 0;
            for (int y = 0; y < ProbeTestSize; y++) for (int x = 0; x < ProbeTestSize; x++)
            {
                var p = new Vector3(2f * (x + .5f) / ProbeTestSize - 1, 2f * (y + .5f) / ProbeTestSize - 1, .25f);
                if (MathF.Abs(p.X) >= .5f || MathF.Abs(p.Y) >= .5f) continue; covered++;
                float total = 0; foreach (var probe in probes) { float weight = MathF.Max(1 - Vector3.DistanceSquared(p, probe.Position) / (probe.InfluenceRadius * probe.InfluenceRadius), 0); total += weight * weight; }
                if (total == 0) outside++; if (total > 1) normalized++;
                var expected = StaticProbeBlendOracle(probes, p, Vector3.UnitZ) * ProbeTestBase * .75f; int offset = (y * ProbeTestSize + x) * 4;
                maximum = MathF.Max(maximum, Vector3.Distance(expected, new(actual[offset], actual[offset + 1], actual[offset + 2])));
            }
            Check("probe-material-independent-linear-" + probes.Length, covered == 64 && outside > 0 && (probes.Length == 1 || normalized > 0) && maximum < .004f,
                "Local sphere weights / outside fallback / overlap normalization / normal sampling / diffuse reflectance match actual HDR. max=" + maximum.ToString("R", CultureInfo.InvariantCulture) + "; outside=" + outside + "; normalized=" + normalized);
            var draw = receiver.Draw(input); Check("probe-normal-draw-no-image-transfer-" + probes.Length, draw.ColorRgba.Length == 0
                && receiver.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal material rendering performs no image or tensor readback.");
            if (probes.Length == 2) { saved = job.SaveCurrent(receiver); savedPackage = DevelopmentPipelinePackage.Load(saved); }
        }
        StaticProbeReject("third-donor", () => StaticProbeReceiverMaterial([baked.Probe, second.Probe, baked.Probe]), "PROBE_LIGHTING_CAPACITY");
        StaticProbeReject("duplicate-donor", () => StaticProbeReceiverMaterial([baked.Probe, baked.Probe]), "PROBE_LIGHTING_CAPACITY");
        string packagePath = Path.Combine(output, "local-probes.dpv"); File.WriteAllBytes(packagePath, saved);
        Check("probe-owned-product-budget", saved.Length <= DevelopmentPipelinePackage.MaximumBytes && savedPackage!.MaterialPrograms!.Defaults["receiver"].Cubes.Values
            .Select(c => c.ContentSha256).Order().SequenceEqual(new[] { baked.Probe.DiffuseCube.ContentSha256, second.Probe.DiffuseCube.ContentSha256 }.Order()),
            "Existing owned Cube / IR / uniform closure retains both irradiance products within unchanged saved capacity.");
        using (var restored = savedPackage!.CreateRenderer())
        {
            var frame = restored.CaptureComposition(StaticProbeReceiverScene(report.BuildHash, null), "world");
            Check("probe-owned-restore-exact", frame.ColorRgba.SequenceEqual(pixels), "Final product restores from Shader / Cube bindings without capture source, probe objects or author C#.");
            restored.Dispose(); report.Teardowns.Add(restored.Resources());
        }
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (RuntimeFeature.IsDynamicCodeSupported) start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll"));
        foreach (string arg in new[] { "static-diffuse-probe-restore", "--package", packagePath, "--output", Path.Combine(output, "restored"), "--build-hash", report.BuildHash }) start.ArgumentList.Add(arg);
        using (var child = Process.Start(start) ?? throw new IOException("PROBE_RESTORE_CHILD"))
        {
            var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync(); child.WaitForExit();
            File.WriteAllText(Path.Combine(output, "restore.log"), stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
            Check("probe-separate-pid-restore-exact", child.ExitCode == 0 && File.ReadAllBytes(Path.Combine(output, "restored", "color.rgba")).SequenceEqual(pixels), "Fresh process and cold native resources produce identical owned pixels.");
        }
        PngCapture.Write(Path.Combine(output, "local-probes.png"), pixels, ProbeTestSize, ProbeTestSize);
        using (var stream = File.Create(Path.Combine(output, "probe-summary.json"))) using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("scope", "static-diffuse-local-one-two-probes; shadows/cascades/dynamic-GI unverified");
            writer.WriteNumber("captureSize", ProbeTestSize); writer.WriteNumber("bakedFaces", 12); writer.WriteNumber("savedBytes", saved.Length);
            writer.WriteNumber("captureOracleMax", rawMaximum); writer.WriteNumber("diffuseOracleMax", MathF.Max(diffuseMaximum, secondDiffuseMaximum));
            writer.WriteString("sourceHash", baked.Probe.Provenance.SourceInputSha256); writer.WriteString("firstCubeHash", baked.Probe.DiffuseCube.ContentSha256); writer.WriteString("secondCubeHash", second.Probe.DiffuseCube.ContentSha256); writer.WriteEndObject();
        }
        receiver.Dispose(); report.Teardowns.Add(receiver.Resources()); Check("probe-normal-resource-reclamation", report.Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0), "Source, dedicated bake, receiver, candidates and restored renderers reclaimed all tracked resources.");
    }

    private static int StaticDiffuseProbeRestore(string[] args)
    {
        if (args.Length != 6 || args[0] != "--package" || args[2] != "--output" || args[4] != "--build-hash") return 2;
        try
        {
            string output = Path.GetFullPath(args[3]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
            using var renderer = DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();
            var capture = renderer.CaptureComposition(StaticProbeReceiverScene(args[5], null), "world"); File.WriteAllBytes(Path.Combine(output, "color.rgba"), capture.ColorRgba);
            renderer.Dispose(); var resources = renderer.Resources(); File.WriteAllText(Path.Combine(output, "resources.json"), JsonSerializer.Serialize(resources, PipelineJson.Default.ForwardNativeResources));
            return resources.Live == 0 && resources.AllocationBytes == 0 ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static Vector3 StaticProbeRawDirection(int face, float u, float v) => face switch
    { 0 => new(1, -v, -u), 1 => new(-1, -v, u), 2 => new(u, 1, v), 3 => new(u, -1, -v), 4 => new(u, -v, 1), 5 => new(-u, -v, -1), _ => throw new ArgumentOutOfRangeException(nameof(face)) };
    private static Vector3 StaticProbeEmission(int face) => face switch
    { 0 => new(5, 1, .5f), 1 => new(8, 1, .5f), 2 => new(2, 6, .5f), 3 => new(2, 9, .5f), 4 => new(2, 1, 7.5f), 5 => new(2, 1, 10.5f), _ => throw new ArgumentOutOfRangeException(nameof(face)) };
    private static Vector3 StaticProbeDirect(Vector3 position, Vector3 normal)
    {
        var light = Vector3.Normalize(-position); float d2 = position.LengthSquared(), distance = MathF.Sqrt(d2), nl = MathF.Max(0, Vector3.Dot(normal, light));
        // The point light and the creation eye coincide, so V=L=H; metallic=0, roughness=.6.
        float rough = .6f, alpha = rough * rough, a2 = alpha * alpha, denominator = nl * nl * (a2 - 1) + 1;
        float distribution = a2 / (MathF.PI * denominator * denominator), k = (rough + 1) * (rough + 1) / 8;
        float geometry = MathF.Pow(nl / (nl * (1 - k) + k), 2);
        var diffuse = ProbeTestBase * (.96f / MathF.PI); var specular = new Vector3(distribution * geometry * .04f / MathF.Max(4 * nl * nl, .0001f));
        float window = MathF.Max(1 - MathF.Pow(distance / 8, 4), 0), attenuation = window * window / MathF.Max(d2, .0001f);
        return (diffuse + specular) * ProbeTestLight * (8 * nl * attenuation);
    }
    private static Vector3 StaticProbeBlendOracle(StaticDiffuseProbe[] probes, Vector3 position, Vector3 normal)
    {
        Vector3 weighted = Vector3.Zero; float total = 0;
        foreach (var probe in probes)
        {
            float weight = MathF.Max(1 - Vector3.DistanceSquared(position, probe.Position) / (probe.InfluenceRadius * probe.InfluenceRadius), 0); weight *= weight;
            var sample = StaticProbeCubeSample(probe.DiffuseCube, normal); weighted += new Vector3(sample.X, sample.Y, sample.Z) * weight; total += weight;
        }
        return (weighted + ProbeTestOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total);
    }
    private static float StaticProbeDiffuseOracle(TextureCubeAsset captured, TextureCubeAsset actual, int samples)
    {
        float maximum = 0;
        for (int face = 0; face < 6; face++)
        {
            var data = actual.CopyFace(face);
            for (int y = 0; y < actual.Size; y++) for (int x = 0; x < actual.Size; x++)
            {
                var n = Vector3.Normalize(StaticProbeRawDirection(face, 2f * (x + .5f) / actual.Size - 1, 2f * (y + .5f) / actual.Size - 1));
                var up = MathF.Abs(n.Z) < .999f ? Vector3.UnitZ : Vector3.UnitX;
                var tangent = Vector3.Normalize(Vector3.Cross(up, n)); var bitangent = Vector3.Cross(n, tangent); double red = 0, green = 0, blue = 0;
                for (uint i = 0; i < samples; i++)
                {
                    uint reverse = 0, bits = i; for (int bit = 0; bit < 32; bit++) { reverse = (reverse << 1) | (bits & 1); bits >>= 1; }
                    float v = (float)(reverse / 4294967296.0), phi = 2 * MathF.PI * ((float)i / samples), radius = MathF.Sqrt(v), z = MathF.Sqrt(1 - v);
                    var direction = Vector3.Normalize(tangent * (radius * MathF.Cos(phi)) + bitangent * (radius * MathF.Sin(phi)) + n * z);
                    var sample = StaticProbeCubeSample(captured, direction); red += sample.X; green += sample.Y; blue += sample.Z;
                }
                var expected = new Vector3((float)(red / samples), (float)(green / samples), (float)(blue / samples)); int offset = (y * actual.Size + x) * 4;
                maximum = MathF.Max(maximum, Vector3.Distance(expected, new(data[offset], data[offset + 1], data[offset + 2])));
            }
        }
        return maximum;
    }
    private static (int Face, float U, float V) StaticProbeProject(Vector3 direction)
    {
        float x = MathF.Abs(direction.X), y = MathF.Abs(direction.Y), z = MathF.Abs(direction.Z);
        if (x >= y && x >= z) return direction.X >= 0 ? (0, -direction.Z / x, -direction.Y / x) : (1, direction.Z / x, -direction.Y / x);
        if (y >= z) return direction.Y >= 0 ? (2, direction.X / y, direction.Z / y) : (3, direction.X / y, -direction.Z / y);
        return direction.Z >= 0 ? (4, direction.X / z, -direction.Y / z) : (5, -direction.X / z, -direction.Y / z);
    }
    private static Vector4 StaticProbeCubeSample(TextureCubeAsset cube, Vector3 direction)
    {
        var projection = StaticProbeProject(direction); int size = cube.Size; float px = (projection.U + 1) * .5f * size - .5f, py = (projection.V + 1) * .5f * size - .5f;
        int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py); float fx = px - x, fy = py - y;
        Vector4 Tap(int tx, int ty)
        {
            int face = projection.Face;
            if (tx < 0 || tx >= size || ty < 0 || ty >= size)
            {
                var adjacent = StaticProbeProject(StaticProbeRawDirection(face, 2f * (tx + .5f) / size - 1, 2f * (ty + .5f) / size - 1)); face = adjacent.Face;
                tx = Math.Clamp((int)MathF.Floor((adjacent.U + 1) * .5f * size), 0, size - 1); ty = Math.Clamp((int)MathF.Floor((adjacent.V + 1) * .5f * size), 0, size - 1);
            }
            var data = cube.CopyFace(face); int offset = (ty * size + tx) * 4; return new(data[offset], data[offset + 1], data[offset + 2], data[offset + 3]);
        }
        return Vector4.Lerp(Vector4.Lerp(Tap(x, y), Tap(x + 1, y), fx), Vector4.Lerp(Tap(x, y + 1), Tap(x + 1, y + 1), fx), fy);
    }
}
