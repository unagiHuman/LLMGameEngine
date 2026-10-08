using System.Diagnostics;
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
    private static readonly VolumetricCloudLightingLutSettings CloudLutSmall = new() { XSamples = 8, YSamples = 8, ZSamples = 8 };
    private static readonly VolumetricCloudParameters CloudLutMedium = new()
    {
        LayerMinimum = new(-2f, -1f, -2f), LayerMaximum = new(2f, 1f, 1f),
        ExtinctionPerWorldUnit = new(.08f, .12f, .2f), Coverage = .6f, Anisotropy = 0f,
        SunDirection = Vector3.UnitY, SolarIrradiance = new(.7f, .9f, 1.1f)
    };

    private static void CloudLightingLutCpuChecks()
    {
        foreach (bool pair in new[] { false, true })
        {
            var graph = new ShaderGraphBuilder(); var buffer = graph.StorageBuffer("texels");
            var load = graph.LoadBufferTexel(buffer, graph.Constant(new Vector2(2f, 1f)));
            var program = pair ? graph.BuildComputePair("loadPair", new("first", load), new("second", graph.Scale(load, graph.Constant(2f))))
                : graph.Build("loadSingle", load);
            var generated = ComputeShaderAuthoring.Generate(program); var parsed = ShaderProgram.ParseJson(program.CanonicalJson);
            Check("numeric-texel-load-" + (pair ? "pair" : "single"), program.IrSchemaVersion == 20 && generated.Success
                && parsed.CanonicalJson == program.CanonicalJson && parsed.IrSha256 == program.IrSha256
                && ComputeShaderAuthoring.Wrap(program, generated).Contains("_engineLoadBufferTexel_texels", StringComparison.Ordinal),
                "Typed integer-coordinate raw storage load and optional pair roots use IR20 with the existing sampled descriptors; diagnostic=" + generated.Diagnostics.FirstOrDefault()?.Code);
            ShaderReject("numeric-texel-reject-old-schema-" + pair, () => ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"schemaVersion\":20", "\"schemaVersion\":19", StringComparison.Ordinal)));
        }
        ShaderReject("numeric-texel-reject-texture", () => { var g = new ShaderGraphBuilder(); g.LoadBufferTexel(g.Texture2D("image"), g.Constant(Vector2.Zero)); });
        ShaderReject("numeric-texel-reject-foreign-resource", () => { var g = new ShaderGraphBuilder(); var foreign = new ShaderGraphBuilder(); g.LoadBufferTexel(foreign.StorageBuffer("foreign"), g.Constant(Vector2.Zero)); });
        ShaderReject("numeric-texel-reject-foreign-coordinate", () => { var g = new ShaderGraphBuilder(); var foreign = new ShaderGraphBuilder(); g.LoadBufferTexel(g.StorageBuffer("local"), foreign.Constant(Vector2.Zero)); });
        {
            var g = new ShaderGraphBuilder(); var input = g.StorageBuffer("mixedInput");
            var raw = g.LoadBufferTexel(input, g.Constant(Vector2.Zero));
            var conditional = g.SampleWhen(input, g.Input<ShaderFloat2>("uv"), g.Constant(0f), g.Constant(false), g.Constant(Vector4.Zero));
            var cube = g.SampleCube(g.TextureCube("mixedCube"), g.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection), g.Constant(0f));
            g.RegisterNative(new("texelCubeView", ShaderValueType.Float4, ShaderSemantic.None,
                [new("raw", ShaderValueType.Float4), new("conditional", ShaderValueType.Float4), new("cube", ShaderValueType.Float4, ShaderSemantic.LinearColor),
                 new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "raw+conditional+cube+float4(abs(eye),0.0)", [ShaderStage.Compute], ["float32"]));
            var mixed = g.Call<ShaderFloat4>("texelCubeView", null, ShaderValue.From(raw), ShaderValue.From(conditional), ShaderValue.From(cube), ShaderValue.From(RenderViewShader.Eye(g)));
            var program = g.BuildComputePair("mixedTexelPair", new("first", mixed), new("second", g.Scale(mixed, g.Constant(2f))));
            var generated = ComputeShaderAuthoring.Generate(program, true);
            Check("numeric-texel-pair-cube-view-conditional-roundtrip", generated.Success && program.IrSchemaVersion == 20
                && ShaderProgram.ParseJson(program.CanonicalJson).CanonicalJson == program.CanonicalJson
                && ComputeShaderAuthoring.Wrap(program, generated).Contains("void _engineConditionalCoordinates", StringComparison.Ordinal),
                "IR20 preserves optional paired roots, HDR Cube, View and guarded conditional sampling with the existing packed ABI.");
        }
        {
            var g = new ShaderGraphBuilder(); var raw = g.LoadBufferTexel(g.StorageBuffer("colorInput"), g.Constant(Vector2.Zero));
            var program = g.Build("texelColor", g.Compose(VolumeFogShader.LinearRadiance(g, g.Rgb(raw)), g.Constant(1f)));
            var generated = ColorShaderAuthoring.Generate(program);
            Check("numeric-texel-color-roundtrip", generated.Success && program.IrSchemaVersion == 20
                && ShaderProgram.ParseJson(program.CanonicalJson).CanonicalJson == program.CanonicalJson,
                "The same integer texel operation is available to ordinary Color passes after an explicit numerical-to-linear boundary.");
        }
        var settings = new VolumetricCloudLightingLutSettings(); settings.Validate();
        Check("cloud-lut-explicit-packed-volume", settings.AtlasWidth == settings.XSamples * settings.ZSamples
            && settings.AtlasHeight == settings.YSamples && settings.LogicalBytes <= 128 * 1024,
            "XYZ endpoint knots, x-fast z tiles, RGBA32F numerical buffer; no 3D texture capability or capacity increase.");
        Reject("cloud-lut-invalid-axis", () => (settings with { XSamples = 9 }).Validate());
        Reject("cloud-lut-invalid-sun-quadrature", () => (settings with { SunSteps = 6 }).Validate());
        Reject("cloud-lut-explicit-payload-cap", () => (settings with { XSamples = 32, YSamples = 32, ZSamples = 32 }).Validate());
        foreach (int steps in new[] { 4, 8, 16 })
        {
            var graph = new ShaderGraphBuilder();
            var output = VolumetricCloudLightingLutShader.Generate(graph, graph.Input<ShaderFloat2>("uv"),
                CloudExpressions(graph, CloudLutMedium), _ => graph.Constant(1f), CloudLutSmall with { SunSteps = steps });
            var program = graph.Build("cloudLightingVolume", output);
            var generated = ComputeShaderAuthoring.Generate(program);
            Check("cloud-lut-producer-budget-" + steps, generated.Success && program.Nodes.Length <= ShaderGraphBuilder.MaximumNodes
                && program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions && !program.Nodes.Any(n => n.Operation.StartsWith("View", StringComparison.Ordinal)),
                "Public Compute producer has no View dependency; nodes=" + program.Nodes.Length + "; native=" + program.NativeFunctions.Length
                + "; diagnostic=" + generated.Diagnostics.FirstOrDefault()?.Code);
        }
    }

    private static int CloudLightingLutGpuRun(string[] args)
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
            CloudLightingLutCpuChecks();
            CloudLightingLutGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report);
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderColor CloudLutCompose(RenderAuthoringComposer composer, VolumetricCloudParameters medium,
        Action<VolumetricCloudLightingLutComposition, VolumetricCloudComposition?, RenderColor> capture,
        bool low = false, bool invalid = false, bool direct = false)
    {
        var source = composer.Forward("scene", "world", "view");
        var inputShader = new RenderShaderBuilder();
        var incoming = composer.Color("lut-incoming", source.Color,
            inputShader.Build("lutIncoming", inputShader.Graph.Constant(CloudIncoming, ShaderSemantic.LinearColor)));
        VolumetricCloudDensityFactory density = shader =>
        {
            var value = shader.Uniform("lutTestDensity", 1f);
            if (!invalid) return _ => value.Expression;
            shader.Graph.RegisterNative(new("cloudLutFaultDensity", ShaderValueType.Float, ShaderSemantic.None, [],
                "asfloat(2143289344)", [ShaderStage.Compute], ["float32"]));
            var fault = shader.Graph.Call<ShaderFloat>("cloudLutFaultDensity", new("<CloudLutProbe>"));
            return _ => shader.Graph.Multiply(value.Expression, fault);
        };
        var lut = VolumetricCloudLightingLutAuthoring.Build(composer, "lighting", medium, CloudLutSmall, density);
        var query = new RenderShaderBuilder(RenderShaderKind.Compute); var g = query.Graph;
        g.RegisterNative(new("cloudLutTestQuery", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("uv", ShaderValueType.Float2)], "float3(-2.0+4.0*uv.x,-1.0+2.0*uv.y,-2.0+3.0*0.371)",
            [ShaderStage.Compute], ["float32"]));
        var position = g.Call<ShaderFloat3>("cloudLutTestQuery", new("<CloudLutProbe>"), ShaderValue.From(g.Input<ShaderFloat2>("uv")));
        var t = lut.Transmittance(query, position, g.Constant(medium.LayerMinimum), g.Constant(medium.LayerMaximum));
        var witness = composer.Resources.StorageBuffer("lut-query", RenderBufferExtent.Render);
        composer.Compute("lut-query", witness, query.Build("cloudLutQuery", g.Compose(t, g.Constant(1f))));
        var cloudOptions = new VolumetricCloudOptions { MaxDistance = 12f, Medium = medium };
        if (low)
        {
            var result = VolumetricCloudLowResolutionAuthoring.Build(composer, source, incoming, "test", cloudOptions,
                new() { DownsampleLevel = 0, UseComputePair = true }, density: density, lightingLut: lut);
            capture(lut, null, result.Output); return result.Output;
        }
        var cloud = VolumetricCloudAuthoring.Build(composer, source, incoming, "test", cloudOptions,
            density: density, lightingLut: direct ? null : lut);
        capture(lut, cloud, cloud.Output); return cloud.Output;
    }

    private static RenderColor CloudLutBadReaderCompose(RenderAuthoringComposer composer, bool outside)
    {
        var source = composer.Forward("scene", "world", "view");
        var producer = new RenderShaderBuilder(RenderShaderKind.Compute); var g = producer.Graph;
        g.RegisterNative(new("cloudLutBadRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("badAlpha", ShaderValueType.Float)],
            "(floor(uv.x*64.0)==9.0&&floor(uv.y*8.0)==1.0?float4(1.0,1.0,1.0,badAlpha):float4(1.0))", [ShaderStage.Compute], ["float32"]));
        var record = g.Call<ShaderFloat4>("cloudLutBadRecord", new("<CloudLutProbe>"), ShaderValue.From(g.Input<ShaderFloat2>("uv")),
            ShaderValue.From(g.Constant(outside ? 1f : .5f)));
        var buffer = composer.Resources.StorageBuffer("bad-lighting", new(64, 8), lifetime: RenderResourceLifetime.Retained);
        composer.Compute("bad-lighting", buffer, producer.Build("cloudLutBadProducer", record));
        var consumer = new RenderShaderBuilder(); var graph = consumer.Graph;
        var position = CloudLutMedium.LayerMinimum - (outside ? new Vector3(.1f, 0f, 0f) : Vector3.Zero);
        var t = VolumetricCloudLightingLutShader.Transmittance(graph, consumer.Buffer("badLighting", buffer, TextureFilter.Nearest, TextureAddress.Clamp),
            graph.Constant(position, ShaderSemantic.WorldPosition), graph.Constant(CloudLutMedium.LayerMinimum),
            graph.Constant(CloudLutMedium.LayerMaximum), CloudLutSmall);
        return composer.Color("bad-lighting-reader", source.Color,
            consumer.Build("cloudLutBadReader", graph.Compose(VolumeFogShader.LinearRadiance(graph, t), graph.Constant(1f))));
    }

    private static void CloudLightingLutGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(CloudWidth, CloudHeight, CloudWidth, CloudHeight);
        var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput();
        NumericBufferTexelGpuChecks(cooker, paths, settings, effects, scene, report, output);
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        VolumetricCloudLightingLutComposition? lut = null; VolumetricCloudComposition? cloud = null; RenderColor? resultColor = null;
        RenderAuthoringApplyResult Apply(string name, VolumetricCloudParameters medium, bool low = false, bool invalid = false, bool direct = false)
        {
            var result = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => CloudLutCompose(c, medium, (l, cl, r) => { lut = l; cloud = cl; resultColor = r; }, low, invalid, direct),
                RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(result, report);
            File.WriteAllLines(Path.Combine(output, name + "-diagnostics.ndjson"), result.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            return result;
        }
        try
        {
            var applied = Apply("homogeneous", CloudLutMedium);
            Check("cloud-lut-public-gpu-apply", applied.Applied, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var originalLut = lut!; var originalCloud = cloud!; string outputId = resultColor!.ResourceId;
            var table = session.ReadPipelineTensor(lut!.Buffer.ResourceId);
            CloudLutGridOracle(table, CloudLutMedium);
            CloudLutQueryOracle(session.ReadPipelineTensor("user-buffer-lut-query"), CloudLutMedium);
            var originalHdr = session.ReadPipelineTensor(outputId);
            File.WriteAllBytes(Path.Combine(output, "homogeneous-volume.f32"), MemoryMarshal.AsBytes(table.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output, "homogeneous-cloud.f32"), MemoryMarshal.AsBytes(originalHdr.AsSpan()).ToArray());
            var initial = session.InspectComputeReuse().Single(r => r.PassId == lut.PassId);
            session.Draw(input with { Scene = input.Scene with { Camera = input.Scene.Camera with { Eye = input.Scene.Camera.Eye + new Vector3(.1f, 0f, 0f) } } });
            var moved = session.InspectComputeReuse().Single(r => r.PassId == lut.PassId);
            Check("cloud-lut-camera-no-dispatch", initial.Valid && moved.Generation == initial.Generation && moved.Executions == initial.Executions
                && moved.Reuses == initial.Reuses + 1, "Actual Draw changes View/Eye while the camera-independent retained lighting volume is reused.");
            var energy = CloudLutMedium with { SolarIrradiance = CloudLutMedium.SolarIrradiance * 2f };
            int cooks = cooker.CookCount;
            job.SetParameters(session, session.Revision, cloud!.CloudPass.Id, cloud.WithMedium(energy)); session.Draw(input);
            var doubled = session.ReadPipelineTensor(outputId); var energyReuse = session.InspectComputeReuse().Single(r => r.PassId == lut.PassId);
            Check("cloud-lut-solar-energy-no-dispatch-no-cook", energyReuse.Generation == initial.Generation && energyReuse.Executions == initial.Executions
                && cooker.CookCount == cooks && doubled.Where((_, i) => i % 4 != 3).Zip(originalHdr.Where((_, i) => i % 4 != 3)).Any(v => Math.Abs(v.First - v.Second) > .001f),
                "Solar energy is a consumer value, while the volume stores only dimensionless self-transmission.");
            Reject("cloud-lut-reject-independent-sun-change", () => originalCloud.WithMedium(CloudLutMedium with { SunDirection = Vector3.UnitX }));
            Reject("cloud-lut-reject-independent-density-change", () => originalCloud.WithMedium(CloudLutMedium with { Coverage = .3f }));
            var oblique = CloudLutMedium with { SunDirection = Vector3.Normalize(new Vector3(.3f, .8f, -.5f)) };
            cooks = cooker.CookCount; var changed = Apply("oblique", oblique);
            Check("cloud-lut-complete-sun-update-no-cook", changed.Applied && cooker.CookCount == cooks,
                "A complete LUT and cloud candidate changes sun pose atomically through unchanged IR/Cook products.");
            CloudLutGridOracle(session.ReadPipelineTensor(lut!.Buffer.ResourceId), oblique);
            CloudLutQueryOracle(session.ReadPipelineTensor("user-buffer-lut-query"), oblique);
            var captured = session.Capture(input); var payload = job.SaveCurrent(session);
            var owned = DevelopmentPipelinePackage.Load(payload); var savedT = session.ReadPipelineTensor(lut.Buffer.ResourceId); var savedHdr = session.ReadPipelineTensor(resultColor!.ResourceId);
            File.WriteAllBytes(Path.Combine(output, "cloud-lighting-lut.dpv"), payload); SaveCompositionCapture("cloud-lighting-lut", captured, report, output);
            using (var restored = owned.CreateRenderer())
            {
                try
                {
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("cloud-lut-owned-cold-generation", payload.Length <= DevelopmentPipelinePackage.MaximumBytes && cold.ColorRgba.SequenceEqual(captured.ColorRgba)
                        && restored.ReadPipelineTensor(lut.Buffer.ResourceId).SequenceEqual(savedT)
                        && restored.ReadPipelineTensor(resultColor.ResourceId).SequenceEqual(savedHdr),
                        "A fresh GPU owner regenerates the packed lighting volume and full cloud output from the saved public declaration: " + payload.Length + " bytes.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            long revision = session.Revision; var failed = Apply("invalid-density", oblique, invalid: true);
            Check("cloud-lut-invalid-candidate-old-hold", !failed.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(payload)
                && session.Capture(input).ColorRgba.SequenceEqual(captured.ColorRgba),
                "Invalid density in the actual GPU LUT candidate is rejected without replacing the accepted complete declaration or pixels.");
            foreach (bool outside in new[] { false, true })
            {
                var bad = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    c => CloudLutBadReaderCompose(c, outside), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(bad, report);
                Check("cloud-lut-reject-" + (outside ? "outside-point" : "zero-weight-invalid-tap"), !bad.Applied
                    && bad.Diagnostics.Any(d => d.Code == "COLOR_PASS_NONFINITE_RESULT") && session.Revision == revision
                    && job.SaveCurrent(session).SequenceEqual(payload),
                    "Actual GPU reader rejects " + (outside ? "a query outside the closed Box" : "alpha .5 at corner 111 despite its zero interpolation weight at corner 000")
                    + "; every producer float remains finite; old owned generation is retained. " + string.Join(";", bad.Diagnostics.Select(d => d.Code)));
            }
            var low = Apply("paired-level0", CloudLutMedium, low: true);
            Check("cloud-lut-paired-volume-consumer", low.Applied && session.ReadPipelineTensor(resultColor!.ResourceId).Zip(originalHdr)
                .All(v => float.IsFinite(v.First) && Math.Abs(v.First - v.Second) <= 2e-6f),
                "Level0 paired S/T consumes the same lighting LUT and matches full-resolution HDR within 2e-6 absolute tolerance.");
            var direct = Apply("direct-reference", CloudLutMedium, direct: true);
            Check("cloud-lut-direct-reference-applied", direct.Applied, string.Join(";", direct.Diagnostics.Select(d => d.Code)));
            var directHdr = session.ReadPipelineTensor(resultColor!.ResourceId);
            double average = directHdr.Where((_, i) => i % 4 != 3).Zip(originalHdr.Where((_, i) => i % 4 != 3)).Average(v => Math.Abs((double)v.First - v.Second));
            double max = directHdr.Zip(originalHdr).Max(v => Math.Abs((double)v.First - v.Second));
            File.WriteAllText(Path.Combine(output, "quality.json"), "{\"homogeneousTrilinearVsDirectRgbMeanAbsolute\":" + average.ToString("R", CultureInfo.InvariantCulture)
                + ",\"maximumAbsolute\":" + max.ToString("R", CultureInfo.InvariantCulture) + ",\"scope\":\"48x32 homogeneous; independent LUT and interpolation tests are the acceptance oracle; no general cloud quality or speed claim\"}\n");
            foreach (var pair in new[] { ("coverage0", CloudLutMedium with { Coverage = 0f }), ("vacuum", CloudLutMedium with { ExtinctionPerWorldUnit = Vector3.Zero }) })
            {
                var identity = Apply(pair.Item1, pair.Item2);
                var tensor = identity.Applied ? session.ReadPipelineTensor(resultColor!.ResourceId) : [];
                Check("cloud-lut-identity-" + pair.Item1, identity.Applied && tensor.Length == CloudWidth * CloudHeight * 4
                    && tensor.Select((value, i) => value == CloudIncoming[i % 4]).All(v => v),
                    "Empty optical medium preserves every input HDR channel and alpha, including no-hit pixels.");
            }
            long native = session.Resources().Created; var draw = session.Draw(input);
            Check("cloud-lut-ordinary-no-image-transfer", draw.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && session.Resources().Created == native, "Accepted ordinary Draw has no diagnostic readback or native allocation.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("cloud-lut-native-balanced", report.Teardowns.Count >= 8 && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Every replaced, rejected, cold and final renderer returns its tracked GPU resources.");
    }

    private static Vector3 CloudLutHomogeneous(VolumetricCloudParameters medium, Vector3 point)
    {
        double distance = double.PositiveInfinity;
        for (int axis = 0; axis < 3; axis++)
        {
            double sun = medium.SunDirection[axis];
            if (sun != 0d) distance = Math.Min(distance, ((sun > 0d ? medium.LayerMaximum[axis] : medium.LayerMinimum[axis]) - point[axis]) / sun);
        }
        distance = Math.Max(0d, distance);
        return new((float)Math.Exp(-medium.ExtinctionPerWorldUnit.X * medium.Coverage * distance),
            (float)Math.Exp(-medium.ExtinctionPerWorldUnit.Y * medium.Coverage * distance),
            (float)Math.Exp(-medium.ExtinctionPerWorldUnit.Z * medium.Coverage * distance));
    }

    private static void CloudLutGridOracle(float[] actual, VolumetricCloudParameters medium)
    {
        bool valid = actual.Length == CloudLutSmall.AtlasWidth * CloudLutSmall.AtlasHeight * 4; double max = 0;
        for (int y = 0; y < CloudLutSmall.YSamples; y++) for (int z = 0; z < CloudLutSmall.ZSamples; z++) for (int x = 0; x < CloudLutSmall.XSamples; x++)
        {
            var point = medium.LayerMinimum + (medium.LayerMaximum - medium.LayerMinimum) * new Vector3((float)x / (CloudLutSmall.XSamples - 1),
                (float)y / (CloudLutSmall.YSamples - 1), (float)z / (CloudLutSmall.ZSamples - 1));
            var expected = CloudLutHomogeneous(medium, point); int index = (y * CloudLutSmall.AtlasWidth + z * CloudLutSmall.XSamples + x) * 4;
            for (int c = 0; c < 3; c++) { max = Math.Max(max, Math.Abs(actual[index + c] - expected[c])); valid &= float.IsFinite(actual[index + c]) && Math.Abs(actual[index + c] - expected[c]) <= 2e-5f + 2e-5f * Math.Abs(expected[c]); }
            valid &= actual[index + 3] == 1f;
        }
        Check("cloud-lut-grid-closed-form-" + (medium.SunDirection == Vector3.UnitY ? "parallel" : "oblique"), valid,
            "All 512 atlas texels and endpoint faces match independent double Beer-Lambert distance to box exit; max=" + max.ToString("R", CultureInfo.InvariantCulture) + "; tolerance=2e-5+2e-5*abs(reference).");
    }

    private static void CloudLutQueryOracle(float[] actual, VolumetricCloudParameters medium)
    {
        bool valid = actual.Length == CloudWidth * CloudHeight * 4; double max = 0;
        for (int y = 0; y < CloudHeight; y++) for (int x = 0; x < CloudWidth; x++)
        {
            var q = new Vector3((x + .5f) / CloudWidth, (y + .5f) / CloudHeight, .371f);
            var grid = q * new Vector3(CloudLutSmall.XSamples - 1, CloudLutSmall.YSamples - 1, CloudLutSmall.ZSamples - 1);
            var lower = new Vector3(MathF.Floor(grid.X), MathF.Floor(grid.Y), MathF.Floor(grid.Z)); var blend = grid - lower;
            var expected = Vector3.Zero;
            for (int iz = 0; iz < 2; iz++) for (int iy = 0; iy < 2; iy++) for (int ix = 0; ix < 2; ix++)
            {
                var knot = lower + new Vector3(ix, iy, iz);
                var p = medium.LayerMinimum + (medium.LayerMaximum - medium.LayerMinimum) * (knot / new Vector3(CloudLutSmall.XSamples - 1, CloudLutSmall.YSamples - 1, CloudLutSmall.ZSamples - 1));
                float w = (ix == 0 ? 1 - blend.X : blend.X) * (iy == 0 ? 1 - blend.Y : blend.Y) * (iz == 0 ? 1 - blend.Z : blend.Z);
                expected += CloudLutHomogeneous(medium, p) * w;
            }
            int index = (y * CloudWidth + x) * 4;
            for (int c = 0; c < 3; c++) { max = Math.Max(max, Math.Abs(actual[index + c] - expected[c])); valid &= float.IsFinite(actual[index + c]) && Math.Abs(actual[index + c] - expected[c]) <= 3e-5f; }
            valid &= actual[index + 3] == 1f;
        }
        Check("cloud-lut-independent-trilinear-" + (medium.SunDirection == Vector3.UnitY ? "parallel" : "oblique"), valid,
            "Every one of the 1536 arbitrary XYZ queries matches eight independent endpoint texels and CPU weights; max=" + max.ToString("R", CultureInfo.InvariantCulture) + "; tolerance=3e-5.");
    }
}
