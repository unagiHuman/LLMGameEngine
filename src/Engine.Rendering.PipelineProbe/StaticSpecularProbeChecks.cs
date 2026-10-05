using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly Vector3 SpecularProbeOutside = new(.015f, .025f, .035f);
    // Captured before this change: integration-v1/cook-0003 has one donor; cook-0004 / local-probes.dpv has two.
    private const string OldDiffuseProbeSingleFunctionHash = "89304036b5d0d8ba9f4e75a9fafc1f94750e009e1fd738f41303afa478b4ee9a";
    private const string OldDiffuseProbePairFunctionHash = "a0781dd764dfe345c44ca812bef8e5d25d8d7ce2a29e8f70d8140f47af74ed70";
    private static StaticSpecularProbeCaptureOptions SpecularProbeOptions(string id, Vector3 position) =>
        new(id, position, .6f, ProbeTestSize, StaticDiffuseProbeSource.DirectAndEmissionOnly)
        { DiffuseSize = 3, SpecularSize = 8, Samples = 32 };

    private static int StaticSpecularRun(string[] args)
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
            StaticSpecularCpu(options["--engine-root"]);
            if (gpu)
            {
                var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                StaticSpecularGpu(new RenderAuthoringJob(cooker), options["--shaders"], output, report);
                report.GpuStatus = "passed";
            }
            Check("specular-probe-scope", true, "Static shadow-free six-face creation, bounded GGX products, one/two local donors and optional AABB projection. Dynamic GI, visibility and general reflection quality are unverified.");
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.GetType().Name + ": " + error.Message; Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void StaticSpecularCpu(string engineRoot)
    {
        AuthoringCatalogCpuChecks();
        var faces = new float[6][];
        for (int face = 0; face < 6; face++)
        {
            faces[face] = new float[8 * 8 * 4];
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
            {
                int offset = (y * 8 + x) * 4;
                faces[face][offset] = .2f + face + x * .07f; faces[face][offset + 1] = .4f + y * .1f;
                faces[face][offset + 2] = .3f + (x + y) * .04f; faces[face][offset + 3] = 1;
            }
        }
        var source = new TextureCubeAsset(8, faces); var environment = EnvironmentLighting.Bake(source, 3, 4, 32);
        float maximum = StaticSpecularConvolutionOracle(source, environment.SpecularCube, 32);
        Check("specular-probe-independent-cpu-prefilter", maximum < .0002f, "Independent weighted GGX/Hammersley convolution, face projection and edge sampling across all mips; max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
        var encoded = CubePayload.Encode(environment.SpecularCube); var decoded = CubePayload.Decode(encoded);
        Check("specular-probe-owned-cube-mips", decoded.MipCount == TextureCubeAsset.FullMipCount(4) && decoded.ContentSha256 == environment.SpecularCube.ContentSha256 && CubePayload.Encode(decoded).SequenceEqual(encoded), "Every face and float bit of each roughness mip survives CUB1.");
        var builder = new RenderShaderBuilder(RenderShaderKind.Material); var surface = builder.MaterialSurface();
        var light = MaterialEnvironment.SpecularRadiance(builder.Graph, surface, builder.Cube("specular", environment.SpecularCube), environment.SpecularCube.MipCount, builder.Graph.Constant(1f), builder.Graph.Constant(0f));
        var definition = builder.BuildSurface("specularOnly", surface with { LightingRadiance = light });
        var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(definition.Program));
        Check("specular-probe-public-ir-fragment", generated.Success && definition.Program.Resources.Count(r => r.Kind == "textureCube") == 1 && generated.GeneratedSource.Contains("environmentSpecularWeight", StringComparison.Ordinal), "Specular-only recipe uses an ordinary owned sampled Cube and the existing Material ABI.");
        var deferred = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        var deferredLight = MaterialEnvironment.SpecularRadiance(deferred.Graph, deferred.Surface, deferred.Cube("specular", environment.SpecularCube), environment.SpecularCube.MipCount, deferred.Graph.Constant(1f), deferred.Graph.Constant(0f));
        var lighting = deferred.BuildRadiance("specularOnly", deferredLight, false);
        var generatedDeferred = ShaderCompiler.Generate(lighting.Program, bindingAbi: GBufferLightingShaderAuthoring.AbiFor(lighting.Program));
        Check("specular-probe-public-ir-compute", generatedDeferred.Success && lighting.Program.Resources.Count(r => r.Kind == "textureCube") == 1, "The same BRDF helper permits Compute only on the captured same-pixel G-buffer contract.");
        StaticProbeReject("specular-mip-count", () =>
        {
            var invalid = new RenderShaderBuilder(RenderShaderKind.Material);
            _ = MaterialEnvironment.SpecularRadiance(invalid.Graph, invalid.MaterialSurface(), invalid.Cube("invalid", environment.SpecularCube), 8, invalid.Graph.Constant(1f), invalid.Graph.Constant(0f));
        }, "ENVIRONMENT_MIP_COUNT");
        string legacy = Path.Combine(engineRoot, "artifacts", "static-diffuse-probe", "integration-v1", "run-CoreCLR", "local-probes.dpv");
        if (File.Exists(legacy))
        {
            var package = DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacy)); var old = package.MaterialPrograms!.Programs.Values.Single(p => p.Fragment.EntryPoint == "probeReceiver");
            var oldGenerated = ShaderCompiler.Generate(old.Fragment, bindingAbi: MaterialShaderAuthoring.AbiFor(old.Fragment));
            Check("specular-probe-legacy-diffuse-source-cpu", old.Fragment.Resources.Count(r => r.Kind == "textureCube") == 2
                && oldGenerated.Success && Hash(Encoding.UTF8.GetBytes(oldGenerated.GeneratedSource)) == OldDiffuseProbePairFunctionHash,
                "The archived owned two-donor Forward diffuse IR still generates the exact pre-change cook-0004 Shader source; no GPU or re-Cook.");
            string singlePath = Path.Combine(Path.GetDirectoryName(legacy)!, "cook", "cook-0003", "fragment.ir.json");
            if (File.Exists(singlePath))
            {
                var single = ShaderProgram.ParseJson(File.ReadAllText(singlePath)); var singleGenerated = ShaderCompiler.Generate(single, bindingAbi: MaterialShaderAuthoring.AbiFor(single));
                Check("specular-probe-legacy-diffuse-single-source-cpu", single.Resources.Count(r => r.Kind == "textureCube") == 1
                    && singleGenerated.Success && Hash(Encoding.UTF8.GetBytes(singleGenerated.GeneratedSource)) == OldDiffuseProbeSingleFunctionHash,
                    "Archived one-donor cook-0003 has its distinct preserved source baseline.");
            }
        }
        else Check("specular-probe-legacy-fixture-unavailable", true, "Archived local diffuse fixture is absent; generation compatibility is checked again from actual new captures when --gpu is used.");
    }

    private static RenderSceneFrame StaticSpecularReceiverScene(string hash, RenderShaderDefinition? material, float roughness = .6f)
    {
        var input = Input(hash); var b = new RenderSceneBuilder(); b.AddMesh(ForwardGeometry.Quad());
        b.AddMaterial(input.Scene.Materials[0] with { Id = "receiver", BaseColorLinear = new(ProbeTestBase, 1), Metallic = .25f, Roughness = roughness, ProgramBinding = material?.MaterialBinding("receiver") });
        b.AddInstance("receiver", "quad", "receiver", Matrix4x4.Identity, 1, false);
        return b.AddCamera("view", ForwardCamera.Patch).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }
    private static RenderShaderDefinition StaticSpecularMaterial(StaticSpecularProbe[] probes, bool diffuse)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var surface = b.MaterialSurface();
        var radiance = MaterialSpecularProbe.Radiance(b, surface, probes, outsideRadiance: SpecularProbeOutside);
        if (diffuse) radiance = b.Graph.Add(radiance, MaterialDiffuseProbe.Radiance(b, surface, probes.Select(p => p.DiffuseProbe), outsideIrradiance: ProbeTestOutside));
        return b.BuildSurface("localReflection", surface with { LightingRadiance = radiance });
    }
    private static RenderGBufferLightingDefinition StaticSpecularLighting(StaticSpecularProbe[] probes, bool diffuse)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        var radiance = MaterialSpecularProbe.Radiance(b, b.Surface, probes, outsideRadiance: SpecularProbeOutside);
        if (diffuse) radiance = b.Graph.Add(radiance, MaterialDiffuseProbe.Radiance(b, b.Surface, probes.Select(p => p.DiffuseProbe), outsideIrradiance: ProbeTestOutside));
        return b.BuildRadiance("localReflection", radiance, false);
    }

    private static void StaticSpecularGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(ProbeTestSize, ProbeTestSize, ProbeTestSize, ProbeTestSize);
        var roomMaterial = StaticProbeRoomMaterial(); var room = StaticProbeRoomScene(report.BuildHash, roomMaterial); byte[] sourceBytes;
        using (var sourceSession = job.CreateSession(paths, settings, effects))
        {
            report.Device = sourceSession.DeviceInfo;
            var applied = job.TryApply(sourceSession, sourceSession.Revision, room, "world", settings, effects,
                c => { c.Material("room", roomMaterial); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            Check("specular-probe-source-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
            if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
            sourceBytes = job.SaveCurrent(sourceSession); sourceSession.Dispose(); report.Teardowns.Add(sourceSession.Resources());
        }
        File.WriteAllBytes(Path.Combine(output, "capture-source.dpv"), sourceBytes); var package = DevelopmentPipelinePackage.Load(sourceBytes);
        var source = room.ToForwardFrameInput(); var firstOptions = SpecularProbeOptions("left", Vector3.Zero);
        var secondOptions = SpecularProbeOptions("right", new(.5f, 0, 0)) with { InfluenceRadius = 1, ParallaxBox = new(new(-2), new(2)) };
        var bakeJob = new StaticSpecularProbeBakeJob(); var first = bakeJob.Bake(package, source, firstOptions); var second = bakeJob.Bake(package, source, secondOptions);
        report.Teardowns.Add(first.Teardown); report.Teardowns.Add(second.Teardown);
        Check("specular-probe-real-six-hdr-faces", first.CapturedFaces == 6 && second.CapturedFaces == 6 && first.ExplicitLinearTensorReadbackBytes == 6L * ProbeTestSize * ProbeTestSize * 16
            && second.ExplicitLinearTensorReadbackBytes == first.ExplicitLinearTensorReadbackBytes, "Two independent capture positions use exactly six real HDR faces each, not synthetic probe colors.");
        float rawMaximum = 0; int hdr = 0;
        for (int face = 0; face < 6; face++)
        {
            var data = first.CapturedRadiance.CopyFace(face); var normal = -StaticProbeRawDirection(face, 0, 0);
            for (int y = 0; y < ProbeTestSize; y++) for (int x = 0; x < ProbeTestSize; x++)
            {
                var p = StaticProbeRawDirection(face, 2f * (x + .5f) / ProbeTestSize - 1, 2f * (y + .5f) / ProbeTestSize - 1) * 2;
                var expected = StaticProbeEmission(face) + StaticProbeDirect(p, normal); int offset = (y * ProbeTestSize + x) * 4;
                var actual = new Vector3(data[offset], data[offset + 1], data[offset + 2]); rawMaximum = MathF.Max(rawMaximum, Vector3.Distance(expected, actual));
                if (actual.X > 1 || actual.Y > 1 || actual.Z > 1) hdr++;
            }
        }
        Check("specular-probe-independent-capture-hdr", rawMaximum < .004f && hdr == 6 * ProbeTestSize * ProbeTestSize, "Independent room ray planes, direct Point GGX and directional wall emission; max=" + rawMaximum.ToString("R", CultureInfo.InvariantCulture));
        float prefilterMaximum = MathF.Max(StaticSpecularConvolutionOracle(first.CapturedRadiance, first.Probe.SpecularCube, firstOptions.Samples), StaticSpecularConvolutionOracle(second.CapturedRadiance, second.Probe.SpecularCube, secondOptions.Samples));
        Check("specular-probe-independent-captured-prefilter", prefilterMaximum < .0002f && first.Probe.SpecularCube.MipCount == 4 && first.Probe.ContentSha256 != second.Probe.ContentSha256, "All actual captured Cube roughness mips match an independent GGX importance estimator; max=" + prefilterMaximum.ToString("R", CultureInfo.InvariantCulture));
        float diffuseMaximum = MathF.Max(StaticProbeDiffuseOracle(first.CapturedRadiance, first.Probe.DiffuseProbe.DiffuseCube, firstOptions.Samples), StaticProbeDiffuseOracle(second.CapturedRadiance, second.Probe.DiffuseProbe.DiffuseCube, secondOptions.Samples));
        Check("specular-probe-shared-diffuse-product", diffuseMaximum < .0002f && first.Probe.Environment.DiffuseCube.ContentSha256 == first.Probe.DiffuseProbe.DiffuseCube.ContentSha256, "Diffuse and specular derive from the same six captured faces, without a second GPU capture.");
        StaticSpecularProbeBakeJob.RequireCurrentSource(first.Probe, package, source, firstOptions); StaticSpecularProbeBakeJob.RequireCurrentSource(second.Probe, package, source, secondOptions);
        Check("specular-probe-provenance", first.Probe.Provenance.Capture.CapturePackageSha256 == package.PayloadSha256 && first.Probe.Provenance.Capture.SourceStateSha256 == source.Binding.StateSha256
            && first.Probe.Provenance.EnvironmentSha256 == first.Probe.Environment.ContentSha256 && first.Probe.Provenance.SpecularCubeSha256 == first.Probe.SpecularCube.ContentSha256 && !first.Probe.Provenance.Capture.Shadows,
            "Actual creation inputs, simulation binding and derived Cube hashes have separate immutable provenance.");
        var changed = source with { Scene = source.Scene with { Instances = source.Scene.Instances.Select(i => i with { World = Matrix4x4.CreateScale(2.1f) }).ToArray() } };
        StaticProbeReject("specular-stale-geometry", () => StaticSpecularProbeBakeJob.RequireCurrentSource(first.Probe, package, changed, firstOptions), "PROBE_CAPTURE_SOURCE_STALE");
        StaticProbeReject("specular-stale-prefilter", () => StaticSpecularProbeBakeJob.RequireCurrentSource(first.Probe, package, source, firstOptions with { SpecularSize = 4 }), "PROBE_CAPTURE_SOURCE_STALE");
        StaticProbeReject("specular-stale-box", () => StaticSpecularProbeBakeJob.RequireCurrentSource(second.Probe, package, source, secondOptions with { ParallaxBox = new(new(-3), new(3)) }), "PROBE_CAPTURE_SOURCE_STALE");
        StaticProbeReject("specular-shadow", () => bakeJob.Bake(package, source with { ShadowEnabled = true }, firstOptions), "PROBE_CAPTURE_SHADOW_UNSUPPORTED");
        StaticProbeReject("specular-bounds", () => bakeJob.Bake(package, source, firstOptions with { SpecularSize = 65 }), "PROBE_SPECULAR_BOUNDS");
        StaticProbeReject("specular-box-boundary", () => bakeJob.Bake(package, source, firstOptions with { ParallaxBox = new(Vector3.Zero, Vector3.One) }), "PROBE_PARALLAX_BOX");
        using (var cancellation = new CancellationTokenSource()) { cancellation.Cancel(); try { _ = bakeJob.Bake(package, source, firstOptions, cancellation.Token); throw new Exception("SPECULAR_CANCEL_MISSING"); } catch (OperationCanceledException) { Check("specular-probe-cancel-before-gpu", true, "A canceled creation job rejects before allocating a capture renderer."); } }
        var copy = second.Probe.SpecularCube.CopyFace(0, 2); copy[0] = 999;
        Check("specular-probe-public-copy-owned", second.Probe.SpecularCube.CopyFace(0, 2)[0] != 999, "Exported mip arrays cannot mutate the accepted product.");
        foreach (var oldDonors in new[] { new[] { first.Probe.DiffuseProbe }, new[] { first.Probe.DiffuseProbe, second.Probe.DiffuseProbe } })
        {
            var oldDefinition = StaticProbeReceiverMaterial(oldDonors); var oldGenerated = ShaderCompiler.Generate(oldDefinition.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(oldDefinition.Program));
            string expectedHash = oldDonors.Length == 1 ? OldDiffuseProbeSingleFunctionHash : OldDiffuseProbePairFunctionHash;
            Check("specular-probe-old-diffuse-recipe-source-" + oldDonors.Length, oldGenerated.Success && Hash(Encoding.UTF8.GetBytes(oldGenerated.GeneratedSource)) == expectedHash,
                "Existing Forward diffuse helper produces its exact pre-change one/two-donor source from the same position/radius recipe.");
        }

        byte[]? deferredBytes = null;
        foreach (bool deferred in new[] { false, true })
        {
            using var session = job.CreateSession(paths, settings, effects); string mode = deferred ? "deferred" : "forward";
            float[]? smooth = null; byte[] pixels = []; byte[] saved = [];
            foreach (var fixture in new[] { (Count: 1, Roughness: .1f, Diffuse: false), (Count: 1, Roughness: .85f, Diffuse: false), (Count: 2, Roughness: .6f, Diffuse: true) })
            {
                var donors = fixture.Count == 1 ? new[] { first.Probe } : new[] { first.Probe, second.Probe };
                var material = deferred ? null : StaticSpecularMaterial(donors, fixture.Diffuse); var scene = StaticSpecularReceiverScene(report.BuildHash, material, fixture.Roughness);
                var lighting = deferred ? StaticSpecularLighting(donors, fixture.Diffuse) : null;
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
                {
                    if (deferred) return c.Deferred("scene", "world", "view", lighting!, 256L * 1024 * 1024).Color;
                    c.Material("receiver", material!); return c.Forward("scene", "world", "view").Color;
                }, deferred ? RenderTargetProfile.WindowsDeferred : RenderTargetProfile.WindowsLight);
                string tag = mode + "-" + fixture.Count + "-" + fixture.Roughness.ToString("R", CultureInfo.InvariantCulture);
                Check("specular-probe-apply-" + tag, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Applied");
                if (applied.Application?.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
                pixels = session.Capture(scene.ToForwardFrameInput()).ColorRgba; var actual = session.ReadPipelineTensor("extracted");
                StaticSpecularFrameOracle("specular-probe-linear-" + tag, actual, donors, fixture.Roughness, fixture.Diffuse);
                if (fixture.Roughness == .1f) smooth = actual;
                if (fixture.Roughness == .85f) Check("specular-probe-roughness-visible-" + mode, smooth!.Zip(actual, (a, b) => MathF.Abs(a - b)).Max() > .03f, "Roughness selects different owned prefilter mips and the existing BRDF.");
                var draw = session.Draw(scene.ToForwardFrameInput());
                Check("specular-probe-gpu-only-" + tag, draw.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal local reflection draws sample GPU Cube resources without image or tensor readback.");
                if (fixture.Count == 2) saved = job.SaveCurrent(session);
            }
            var loaded = DevelopmentPipelinePackage.Load(saved); string savedPath = Path.Combine(output, "local-reflections-" + mode + ".dpv"); File.WriteAllBytes(savedPath, saved);
            var cubes = deferred ? loaded.Deferred!.Binding.Cubes.Values : loaded.MaterialPrograms!.Defaults["receiver"].Cubes.Values;
            var expectedHashes = new[] { first.Probe.SpecularCube.ContentSha256, second.Probe.SpecularCube.ContentSha256, first.Probe.DiffuseProbe.DiffuseCube.ContentSha256, second.Probe.DiffuseProbe.DiffuseCube.ContentSha256 };
            Check("specular-probe-owned-closure-" + mode, saved.Length <= DevelopmentPipelinePackage.MaximumBytes && cubes.Select(c => c.ContentSha256).Order().SequenceEqual(expectedHashes.Order()), "Owned Shader IR, local bounds/constants, current uniform and four Cube products fit the existing package capacity.");
            using (var restored = loaded.CreateRenderer())
            {
                var frame = restored.CaptureComposition(StaticSpecularReceiverScene(report.BuildHash, null), "world");
                Check("specular-probe-cold-exact-" + mode, frame.ColorRgba.SequenceEqual(pixels), "Owned products render cold without capture source, author C# or creation probe objects.");
                restored.Dispose(); report.Teardowns.Add(restored.Resources());
            }
            StaticSpecularChild(savedPath, Path.Combine(output, "restored-" + mode), report.BuildHash, pixels, mode, output);
            PngCapture.Write(Path.Combine(output, "local-reflections-" + mode + ".png"), pixels, ProbeTestSize, ProbeTestSize);
            if (deferred) deferredBytes = saved;
            session.Dispose(); report.Teardowns.Add(session.Resources());
        }
        StaticProbeReject("specular-deferred-capture", () => bakeJob.Bake(DevelopmentPipelinePackage.Load(deferredBytes!), source, firstOptions), "PROBE_CAPTURE_PIPELINE");
        StaticProbeReject("specular-third-donor", () => StaticSpecularMaterial([first.Probe, second.Probe, first.Probe], false), "PROBE_LIGHTING_CAPACITY");
        StaticProbeReject("specular-duplicate-donor", () => StaticSpecularLighting([first.Probe, first.Probe], false), "PROBE_LIGHTING_CAPACITY");
        Check("specular-probe-resource-reclamation", report.Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0), "Source, capture, old candidates, Forward/Deferred receivers and cold renderers reclaim all tracked GPU/native allocations.");
        using var stream = File.Create(Path.Combine(output, "probe-summary.json")); using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject(); writer.WriteString("scope", "static-shadow-free-scene-specular; one-two-donors; optional-AABB; Forward-Deferred-diffuse-GI");
        writer.WriteNumber("captureFaces", 12); writer.WriteNumber("captureSize", ProbeTestSize); writer.WriteNumber("specularSize", firstOptions.SpecularSize); writer.WriteNumber("samples", firstOptions.Samples);
        writer.WriteNumber("captureOracleMax", rawMaximum); writer.WriteNumber("prefilterOracleMax", prefilterMaximum); writer.WriteNumber("diffuseOracleMax", diffuseMaximum);
        writer.WriteString("firstSourceHash", first.Probe.Provenance.SourceInputSha256); writer.WriteString("secondSourceHash", second.Probe.Provenance.SourceInputSha256);
        writer.WriteString("firstSpecularHash", first.Probe.SpecularCube.ContentSha256); writer.WriteString("secondSpecularHash", second.Probe.SpecularCube.ContentSha256); writer.WriteEndObject();
    }

    private static void StaticSpecularFrameOracle(string name, float[] actual, StaticSpecularProbe[] donors, float roughness, bool diffuse)
    {
        float maximum = 0, largestParallaxDifference = 0; int covered = 0, outside = 0, normalized = 0;
        for (int y = 0; y < ProbeTestSize; y++) for (int x = 0; x < ProbeTestSize; x++)
        {
            var p = new Vector3(2f * (x + .5f) / ProbeTestSize - 1, 2f * (y + .5f) / ProbeTestSize - 1, .25f);
            if (MathF.Abs(p.X) >= .5f || MathF.Abs(p.Y) >= .5f) continue; covered++;
            float total = 0; var weighted = Vector3.Zero; var brdf = StaticSpecularBrdf(ProbeTestBase, .25f, roughness, 1);
            foreach (var donor in donors)
            {
                float weight = MathF.Max(1 - Vector3.DistanceSquared(p, donor.Position) / (donor.InfluenceRadius * donor.InfluenceRadius), 0); weight *= weight; total += weight;
                var direction = StaticSpecularBoxRay(p, Vector3.UnitZ, donor.Position, donor.ParallaxBox); var sample = StaticSpecularCubeSample(donor.SpecularCube, direction, roughness * (donor.SpecularCube.MipCount - 1));
                weighted += new Vector3(sample.X, sample.Y, sample.Z) * brdf * weight;
                if (donor.ParallaxBox is not null) largestParallaxDifference = MathF.Max(largestParallaxDifference, Vector3.Distance(direction, Vector3.UnitZ));
            }
            if (total == 0) outside++; if (total > 1) normalized++;
            var expected = (weighted + SpecularProbeOutside * MathF.Max(1 - total, 0)) / MathF.Max(1, total);
            if (diffuse) expected += StaticProbeBlendOracle(donors.Select(d => d.DiffuseProbe).ToArray(), p, Vector3.UnitZ) * ProbeTestBase * .75f;
            int offset = (y * ProbeTestSize + x) * 4; maximum = MathF.Max(maximum, Vector3.Distance(expected, new(actual[offset], actual[offset + 1], actual[offset + 2])));
        }
        Check(name, covered == 64 && (donors.Length == 1 ? outside > 0 : normalized > 0 && largestParallaxDifference > .1f) && maximum < .004f,
            "Independent roughness trilinear Cube / analytic BRDF / ray-AABB / local sphere blend" + (diffuse ? " plus cosine diffuse GI" : "") + "; max=" + maximum.ToString("R", CultureInfo.InvariantCulture) + "; outside=" + outside + "; normalized=" + normalized + "; parallax=" + largestParallaxDifference.ToString("R", CultureInfo.InvariantCulture));
    }
    private static Vector3 StaticSpecularBrdf(Vector3 color, float metallic, float roughness, float nv)
    {
        var f0 = Vector3.Lerp(new(.04f), color, metallic);
        float a004 = MathF.Min((1 - roughness) * (1 - roughness), MathF.Pow(2, -9.28f * nv)) * (1 - roughness) + .0425f - .0275f * roughness;
        return Vector3.Max(f0 * (-1.04f * a004 + 1.04f - .572f * roughness) + new Vector3(1.04f * a004 - .04f + .022f * roughness), Vector3.Zero);
    }
    // Slab intersection is independent of the shader's per-axis positive-distance expression.
    private static Vector3 StaticSpecularBoxRay(Vector3 p, Vector3 direction, Vector3 capture, StaticProbeParallaxBox? box)
    {
        if (box is null || p.X < box.Minimum.X || p.Y < box.Minimum.Y || p.Z < box.Minimum.Z || p.X > box.Maximum.X || p.Y > box.Maximum.Y || p.Z > box.Maximum.Z) return direction;
        double exit = double.PositiveInfinity, enter = double.NegativeInfinity;
        for (int axis = 0; axis < 3; axis++)
        {
            double origin = axis == 0 ? p.X : axis == 1 ? p.Y : p.Z, ray = axis == 0 ? direction.X : axis == 1 ? direction.Y : direction.Z;
            double lower = axis == 0 ? box.Minimum.X : axis == 1 ? box.Minimum.Y : box.Minimum.Z, upper = axis == 0 ? box.Maximum.X : axis == 1 ? box.Maximum.Y : box.Maximum.Z;
            if (Math.Abs(ray) <= 1e-8) continue;
            double first = (lower - origin) / ray, last = (upper - origin) / ray; enter = Math.Max(enter, Math.Min(first, last)); exit = Math.Min(exit, Math.Max(first, last));
        }
        if (exit < Math.Max(enter, 0) || !double.IsFinite(exit)) throw new Exception("SPECULAR_RAY_AABB");
        return Vector3.Normalize(p + direction * (float)exit - capture);
    }

    private static float StaticSpecularConvolutionOracle(TextureCubeAsset source, TextureCubeAsset actual, int samples)
    {
        float maximum = 0;
        for (int mip = 0; mip < actual.MipCount; mip++) for (int face = 0; face < 6; face++)
        {
            int size = Math.Max(1, actual.Size >> mip); var data = actual.CopyFace(face, mip); float roughness = (float)mip / (actual.MipCount - 1);
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                var n = Vector3.Normalize(StaticProbeRawDirection(face, 2f * (x + .5f) / size - 1, 2f * (y + .5f) / size - 1)); Vector3 expected;
                if (mip == 0) { var v = StaticProbeCubeSample(source, n); expected = new(v.X, v.Y, v.Z); }
                else
                {
                    var up = MathF.Abs(n.Z) < .999f ? Vector3.UnitZ : Vector3.UnitX; var tangent = Vector3.Normalize(Vector3.Cross(up, n)); var bitangent = Vector3.Cross(n, tangent);
                    double red = 0, green = 0, blue = 0, weights = 0;
                    for (uint i = 0; i < samples; i++)
                    {
                        uint reverse = 0, bits = i; for (int bit = 0; bit < 32; bit++) { reverse = (reverse << 1) | (bits & 1); bits >>= 1; }
                        float v = (float)(reverse / 4294967296.0), phi = 2 * MathF.PI * ((float)i / samples), a = roughness * roughness;
                        float z = MathF.Sqrt((1 - v) / (1 + (a * a - 1) * v)), radius = MathF.Sqrt(MathF.Max(0, 1 - z * z));
                        var h = Vector3.Normalize(tangent * (radius * MathF.Cos(phi)) + bitangent * (radius * MathF.Sin(phi)) + n * z);
                        var direction = Vector3.Normalize(h * (2 * Vector3.Dot(n, h)) - n); float weight = MathF.Max(0, Vector3.Dot(n, direction));
                        if (weight <= 0) continue; var sample = StaticProbeCubeSample(source, direction); red += sample.X * (double)weight; green += sample.Y * (double)weight; blue += sample.Z * (double)weight; weights += weight;
                    }
                    expected = new((float)(red / weights), (float)(green / weights), (float)(blue / weights));
                }
                int offset = (y * size + x) * 4; maximum = MathF.Max(maximum, Vector3.Distance(expected, new(data[offset], data[offset + 1], data[offset + 2])));
            }
        }
        return maximum;
    }
    private static Vector4 StaticSpecularCubeSample(TextureCubeAsset cube, Vector3 direction, float lod)
    {
        lod = Math.Clamp(lod, 0, cube.MipCount - 1); int low = (int)MathF.Floor(lod);
        return Vector4.Lerp(Level(low), Level(Math.Min(low + 1, cube.MipCount - 1)), lod - low);
        Vector4 Level(int mip)
        {
            var projection = StaticProbeProject(direction); int size = Math.Max(1, cube.Size >> mip); float px = (projection.U + 1) * .5f * size - .5f, py = (projection.V + 1) * .5f * size - .5f;
            int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py); float fx = px - x, fy = py - y;
            Vector4 Tap(int tx, int ty)
            {
                int face = projection.Face;
                if (tx < 0 || tx >= size || ty < 0 || ty >= size)
                {
                    var adjacent = StaticProbeProject(StaticProbeRawDirection(face, 2f * (tx + .5f) / size - 1, 2f * (ty + .5f) / size - 1)); face = adjacent.Face;
                    tx = Math.Clamp((int)MathF.Floor((adjacent.U + 1) * .5f * size), 0, size - 1); ty = Math.Clamp((int)MathF.Floor((adjacent.V + 1) * .5f * size), 0, size - 1);
                }
                var data = cube.CopyFace(face, mip); int offset = (ty * size + tx) * 4; return new(data[offset], data[offset + 1], data[offset + 2], data[offset + 3]);
            }
            return Vector4.Lerp(Vector4.Lerp(Tap(x, y), Tap(x + 1, y), fx), Vector4.Lerp(Tap(x, y + 1), Tap(x + 1, y + 1), fx), fy);
        }
    }

    private static void StaticSpecularChild(string package, string output, string buildHash, byte[] expected, string mode, string root)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (RuntimeFeature.IsDynamicCodeSupported) start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll"));
        foreach (string arg in new[] { "static-specular-probe-restore", "--package", package, "--output", output, "--build-hash", buildHash }) start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new IOException("SPECULAR_RESTORE_CHILD");
        var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync(); child.WaitForExit();
        File.WriteAllText(Path.Combine(root, "restore-" + mode + ".log"), stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        var resources = child.ExitCode == 0 ? JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(output, "resources.json")), PipelineJson.Default.ForwardNativeResources) : null;
        Check("specular-probe-separate-pid-exact-" + mode, child.ExitCode == 0 && child.Id != Environment.ProcessId && File.ReadAllBytes(Path.Combine(output, "color.rgba")).SequenceEqual(expected)
            && resources is { Live: 0, AllocationBytes: 0 }, "A separate process uses cold owned Cube/IR products with identical pixels and reclaims its renderer.");
    }
    private static int StaticSpecularRestore(string[] args)
    {
        if (args.Length != 6 || args[0] != "--package" || args[2] != "--output" || args[4] != "--build-hash") return 2;
        try
        {
            string output = Path.GetFullPath(args[3]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
            using var renderer = DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();
            var capture = renderer.CaptureComposition(StaticSpecularReceiverScene(args[5], null), "world"); File.WriteAllBytes(Path.Combine(output, "color.rgba"), capture.ColorRgba);
            renderer.Dispose(); var resources = renderer.Resources(); File.WriteAllText(Path.Combine(output, "resources.json"), JsonSerializer.Serialize(resources, PipelineJson.Default.ForwardNativeResources));
            return resources.Live == 0 && resources.AllocationBytes == 0 ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
