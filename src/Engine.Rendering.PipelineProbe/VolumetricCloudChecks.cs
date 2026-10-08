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
    private const int CloudWidth = 48, CloudHeight = 32;
    private static readonly Vector4 CloudIncoming = new(2f, 3f, 4f, .73f);
    private static readonly Vector3 CloudSolarTransmission = new(.7f, .8f, .9f);

    internal static void VolumetricCloudCpuChecks()
    {
        var medium = new VolumetricCloudParameters
        {
            LayerMinimum = new(-2f, -1f, -2f), LayerMaximum = new(2f, 1f, 1f),
            ExtinctionPerWorldUnit = new(.08f, .12f, .2f), Coverage = .6f, Anisotropy = 0f,
            SunDirection = Vector3.UnitY, SolarIrradiance = new(.7f, .9f, 1.1f)
        };
        medium.Validate();
        Vector3 expectedT = CloudExp(-medium.ExtinctionPerWorldUnit * (medium.Coverage * 3f));
        Vector3 expectedS = medium.SolarIrradiance * medium.SingleScatteringAlbedo
            * CloudExp(-medium.ExtinctionPerWorldUnit * medium.Coverage) * (1f / (4f * MathF.PI)) * (Vector3.One - expectedT);
        foreach (int steps in new[] { 8, 16 })
        {
            var sample = VolumetricCloudReference.Evaluate(medium, new(0f, 0f, 4f), -Vector3.UnitZ, 12f, steps, _ => 1f);
            Check("cloud-cpu-homogeneous-closed-form-" + steps,
                sample.DistanceWorldUnits == 3f && Vector3.Distance(sample.Transmittance, expectedT) < 1e-6f
                && Vector3.Distance(sample.ScatteringRadiance, expectedS) < 1e-6f,
                "Independent Beer-Lambert T and isotropic single-scattering S: the axis-parallel view crosses 3 units and the sun path is 1 unit; no reference integrator in the oracle.");
            var graph = new ShaderGraphBuilder(); var uv = graph.Input<ShaderFloat2>("uv");
            var ray = VolumeFogShader.Ray(graph, uv, graph.SampleDepth(graph.Depth2D("sameDepth"), uv), graph.Constant(0f), graph.Constant(12f));
            var parameters = CloudExpressions(graph, medium);
            var cloud = VolumetricCloudShader.Integrate(graph, ray, parameters,
                position => VolumetricCloudShader.AnalyticDensity(graph, position, parameters.LayerMinimum, parameters.LayerMaximum,
                    graph.Constant(medium.DetailFrequency), graph.Constant(medium.DensityOffset)), steps);
            var program = graph.Build("cloudCpuBudget", VolumetricCloudShader.Composite(graph,
                graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), cloud));
            var generated = ColorShaderAuthoring.Generate(program);
            Check("cloud-cpu-typed-budget-" + steps, generated.Success && program.Nodes.Length <= ShaderGraphBuilder.MaximumNodes
                && program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions && program.Resources.Length == 1,
                "Public single Color/View program with explicit Depth: Nodes=" + program.Nodes.Length + "; Native=" + program.NativeFunctions.Length
                + "; no new ABI, 3D texture or capacity increase; generator diagnostic=" + generated.Diagnostics.FirstOrDefault()?.Code);
        }
        var origin = new Vector3(0f, 0f, 4f); var direction = -Vector3.UnitZ;
        var shortPath = VolumetricCloudReference.Evaluate(medium with { SolarIrradiance = Vector3.Zero }, origin, direction, 3.5f, density: _ => 1f);
        Check("cloud-cpu-geometry-clips-layer", shortPath.DistanceWorldUnits == .5f
            && Vector3.Distance(shortPath.Transmittance, CloudExp(-medium.ExtinctionPerWorldUnit * (medium.Coverage * .5f))) < 1e-6f,
            "Geometry at 3.5 units cuts the 3-unit cloud path to .5, independently of the 12-unit maximum.");
        foreach (var test in new[] { ("vacuum", medium with { ExtinctionPerWorldUnit = Vector3.Zero }),
                     ("coverage-zero", medium with { Coverage = 0f }) })
        {
            var sample = VolumetricCloudReference.Evaluate(test.Item2, origin, direction, 12f, density: _ => 1f);
            Check("cloud-cpu-" + test.Item1, sample.Transmittance == Vector3.One && sample.ScatteringRadiance == Vector3.Zero
                && sample.Composite(CloudIncoming) == CloudIncoming, "No cloud medium is exact identity transport and retains input alpha.");
        }
        foreach (var test in new[] { "black-solar", "world-shadow", "atmosphere-blocked" })
        {
            var sample = VolumetricCloudReference.Evaluate(test == "black-solar" ? medium with { SolarIrradiance = Vector3.Zero } : medium,
                origin, direction, 12f, density: _ => 1f,
                solarTransmission: test == "atmosphere-blocked" ? _ => Vector3.Zero : null,
                worldShadow: test == "world-shadow" ? _ => 0f : null);
            Check("cloud-cpu-" + test, sample.ScatteringRadiance == Vector3.Zero
                && Vector3.Distance(sample.Transmittance, expectedT) < 1e-6f,
                "Explicit solar/world visibility removes only scattering and leaves independently computed medium transmission.");
        }
        var before = VolumetricCloudReference.Evaluate(medium, origin, direction, 2f, density: _ => 1f);
        var miss = VolumetricCloudReference.Evaluate(medium, new(5f, 0f, 4f), direction, 12f, density: _ => 1f);
        Check("cloud-cpu-front-and-parallel-miss", before.DistanceWorldUnits == 0f && miss.DistanceWorldUnits == 0f
            && before.Transmittance == Vector3.One && miss.Transmittance == Vector3.One,
            "Geometry before the layer and a parallel ray outside its box produce no cloud contribution.");
        var zero = VolumetricCloudReference.Evaluate(medium, origin, direction, 0f, density: _ => 1f);
        Check("cloud-cpu-zero-distance", zero.DistanceWorldUnits == 0f && zero.Transmittance == Vector3.One && zero.ScatteringRadiance == Vector3.Zero,
            "The empty finite interval is exact identity.");
        var zeroDensity = VolumetricCloudReference.Evaluate(medium, origin, direction, 12f, density: _ => 0f);
        Check("cloud-cpu-zero-density", zeroDensity.DistanceWorldUnits == 3f && zeroDensity.Transmittance == Vector3.One
            && zeroDensity.ScatteringRadiance == Vector3.Zero && zeroDensity.Composite(CloudIncoming) == CloudIncoming,
            "A valid zero custom density is exact identity for a nonempty layer; sun self attenuation and world visibility stay separate.");
        var analytic = Enumerable.Range(0, 41).Select(i => VolumetricCloudReference.AnalyticDensity(medium, new(-3f + i * .15f, 0f, -.5f))).ToArray();
        Check("cloud-cpu-analytic-bounded", analytic.All(v => float.IsFinite(v) && v is >= 0f and <= 1f)
            && analytic[0] == 0f && analytic[^1] == 0f && analytic.Any(v => v > .4f),
            "Procedural detail is bounded inside a soft ellipsoid and is zero outside; coverage remains an explicit separate density multiplier.");
        Reject("cloud-reject-steps", () => VolumetricCloudShader.ValidateSteps(12));
        Reject("cloud-reject-layer", () => (medium with { LayerMaximum = medium.LayerMinimum }).Validate());
        Reject("cloud-reject-negative-extinction", () => (medium with { ExtinctionPerWorldUnit = new(-1f) }).Validate());
        Reject("cloud-reject-albedo", () => (medium with { SingleScatteringAlbedo = new(1.01f) }).Validate());
        Reject("cloud-reject-direction", () => (medium with { SunDirection = new(0f, 2f, 0f) }).Validate());
        Reject("cloud-reject-phase", () => (medium with { Anisotropy = 1f }).Validate());
        Reject("cloud-reject-coverage", () => (medium with { Coverage = 1.1f }).Validate());
        Reject("cloud-reject-density", () => VolumetricCloudReference.Evaluate(medium, origin, direction, 12f, density: _ => -1f));
        Reject("cloud-reject-solar-transmission", () => VolumetricCloudReference.Evaluate(medium, origin, direction, 12f, density: _ => 1f,
            solarTransmission: _ => new Vector3(1.1f)));
        Reject("cloud-reject-world-visibility", () => VolumetricCloudReference.Evaluate(medium, origin, direction, 12f, density: _ => 1f, worldShadow: _ => -1f));
        Reject("cloud-reject-density-nan", () => VolumetricCloudReference.Evaluate(medium, origin, direction, 12f, density: _ => float.NaN));
        Reject("cloud-reject-solar-transmission-nan", () => VolumetricCloudReference.Evaluate(medium, origin, direction, 12f, density: _ => 1f,
            solarTransmission: _ => new Vector3(float.NaN)));
        Reject("cloud-reject-world-visibility-nan", () => VolumetricCloudReference.Evaluate(medium, origin, direction, 12f, density: _ => 1f, worldShadow: _ => float.NaN));
        Reject("cloud-reject-distance", () => new VolumetricCloudOptions { MaxDistance = float.PositiveInfinity }.Validate());
    }

    private static ShaderVolumetricCloudParameters CloudExpressions(ShaderGraphBuilder graph, VolumetricCloudParameters parameters)
        => new(graph.Constant(parameters.LayerMinimum), graph.Constant(parameters.LayerMaximum), graph.Constant(parameters.ExtinctionPerWorldUnit),
            graph.Constant(parameters.SingleScatteringAlbedo), graph.Constant(parameters.SunDirection), graph.Constant(parameters.SolarIrradiance),
            graph.Constant(parameters.Anisotropy), graph.Constant(parameters.Coverage));

    internal static int VolumetricCloudGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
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
            VolumetricCloudCpuChecks();
            VolumetricCloudGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report);
            Check("cloud-gpu-scope", true, "48x32 actual public single-scattering box cloud, 8/16 bounded generation, four sun samples, owned cold and no-Cook parameters; no full UE Cloud, multiple scattering, cloud-to-ground Shadow, temporal quality or sustained frame-rate claim.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderColor CloudTestCompose(RenderAuthoringComposer composer, VolumetricCloudOptions options,
        Action<VolumetricCloudComposition, RenderShaderParameter<ShaderFloat>?, RenderShaderParameter<ShaderFloat3>> capture,
        bool procedural = false, float density = 1f)
    {
        var source = composer.Forward("scene", "world", "view");
        var inputShader = new RenderShaderBuilder(); var input = composer.Color("cloud-input", source.Color,
            inputShader.Build("cloudHdrInput", inputShader.Graph.Constant(CloudIncoming, ShaderSemantic.LinearColor)));
        var depth = new RenderShaderBuilder(RenderShaderKind.Compute); var dg = depth.Graph;
        var z = dg.SampleDepth(depth.Depth("sameDepth", source.Depth), dg.Input<ShaderFloat2>("uv"));
        var witness = composer.Resources.StorageBuffer("cloud-depth", RenderBufferExtent.Render);
        composer.Compute("cloud-depth", witness, depth.Build("cloudDepthWitness", dg.Compose(dg.Broadcast(z), dg.Constant(1f))));
        RenderShaderParameter<ShaderFloat>? visibility = null; RenderShaderParameter<ShaderFloat3>? solar = null;
        VolumetricCloudDensityFactory? densityFactory = procedural ? null : shader =>
        {
            var value = shader.Uniform("cloudTestDensity", density); return _ => value.Expression;
        };
        var cloud = VolumetricCloudAuthoring.Build(composer, source, input, "test", options, densityFactory,
            shader => { solar = shader.Uniform("cloudTestSolarT", CloudSolarTransmission); return _ => solar.Expression; },
            shader => { visibility = shader.Uniform("cloudTestVisibility", 1f); return _ => visibility.Expression; });
        capture(cloud, visibility, solar!); return cloud.Output;
    }

    private static RenderColor CloudTypedSunFault(RenderAuthoringComposer composer, VolumetricCloudOptions options)
    {
        var source = composer.Forward("scene", "world", "view");
        var inputShader = new RenderShaderBuilder(); var input = composer.Color("cloud-input", source.Color,
            inputShader.Build("cloudHdrInput", inputShader.Graph.Constant(CloudIncoming, ShaderSemantic.LinearColor)));
        var shader = new RenderShaderBuilder(); var graph = shader.Graph;
        graph.RegisterNative(new("cloudFaultSun", ShaderValueType.Float3, ShaderSemantic.None, [],
            "float3(asfloat(2143289344))", [ShaderStage.Compute], ["float32"]));
        var values = CloudExpressions(graph, options.Medium) with { SunDirection = graph.Call<ShaderFloat3>("cloudFaultSun") };
        var uv = graph.Input<ShaderFloat2>("uv"); var depth = graph.SampleDepth(shader.Depth("sameDepth", source.Depth), uv);
        var ray = VolumeFogShader.Ray(graph, uv, depth, graph.Constant(options.StartDeviceDepth), graph.Constant(options.MaxDistance));
        var result = VolumetricCloudShader.Integrate(graph, ray, values, _ => graph.Constant(1f), options.Steps);
        return composer.Color("typed-cloud-fault", input, shader.Build("cloudTypedSunFault",
            VolumetricCloudShader.Composite(graph, graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), result)));
    }

    private static void VolumetricCloudGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(CloudWidth, CloudHeight, CloudWidth, CloudHeight);
        var job = new RenderAuthoringJob(cooker); var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput();
        var options = new VolumetricCloudOptions { Steps = 16, MaxDistance = 8f,
            Medium = new() { LayerMinimum = new(-5f, -4f, -2f), LayerMaximum = new(5f, 4f, 2f),
                ExtinctionPerWorldUnit = new(.12f, .2f, .3f), Coverage = .75f, Anisotropy = .2f } };
        using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        VolumetricCloudComposition? cloud = null; RenderShaderParameter<ShaderFloat>? visibility = null; RenderShaderParameter<ShaderFloat3>? solar = null;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => CloudTestCompose(c, options, (p, v, t) => { cloud = p; visibility = v; solar = t; }), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            var appliedDiagnostics = CloudApplicationDiagnostics("apply", applied, output);
            Check("cloud-public-gpu-apply", applied.Applied, appliedDiagnostics.Length > 0 ? appliedDiagnostics : "A generic Color/View cloud candidate was accepted.");
            var first = applied.Application!.Frame!; var plan = applied.Build!.RequirePlan();
            var changedRange = cloud!.WithOptions(options with { StartDeviceDepth = .125f, MaxDistance = 6f })
                .WithParameter(visibility!, .375f).WithParameter(solar!, new Vector3(.25f, .5f, .75f));
            var mediumOnly = cloud.WithMedium(options.Medium with { Coverage = .5f }, changedRange);
            var mediumValues = mediumOnly.Uniforms;
            Check("cloud-medium-update-preserves-range-and-callback-values", mediumValues[cloud.StartDeviceDepth.Name][0] == .125f
                && mediumValues[cloud.MaxDistance.Name][0] == 6f && mediumValues[cloud.Coverage.Name][0] == .5f
                && mediumValues[visibility!.Name][0] == .375f && mediumValues[solar!.Name].SequenceEqual(new[] { .25f, .5f, .75f })
                && mediumOnly.Program.IrSha256 == cloud.CloudPass.Definition.Program.IrSha256,
                "WithMedium(current) replaces only medium values and retains the prior WithOptions Start/Max and independent author callback values.");
            Check("cloud-one-pass-no-extra-cloud-buffer", plan.Inspect().Count(p => p.Id == cloud!.CloudPass.Id) == 1
                && plan.InspectBuffers().Length == 1 && plan.InspectBuffers()[0].Id == "cloud-depth",
                "Cloud itself is one actual Color pass; the sole numerical buffer is an explicitly declared test Depth witness.");
            var depths = session.ReadPipelineTensor("user-buffer-cloud-depth");
            var initial = session.ReadPipelineTensor(cloud!.Output.ResourceId);
            CloudGpuOracle("homogeneous", initial, depths, input.Scene.Camera, options, procedural: false, CloudSolarTransmission, 1f);
            SaveCompositionCapture("cloud-homogeneous", first, report, output);
            File.WriteAllBytes(Path.Combine(output, "cloud-hdr.f32"), MemoryMarshal.AsBytes(initial.AsSpan()).ToArray());
            byte[] payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "cloud.dpv"), payload);
            var owned = DevelopmentPipelinePackage.Load(payload);
            Check("cloud-owned-budget", payload.Length <= DevelopmentPipelinePackage.MaximumBytes && owned.ColorPipeline!.Inspect().Any(p => p.Id == cloud.CloudPass.Id),
                "Accepted actual Cloud Shader and values are owned within the unchanged 512KiB limit: " + payload.Length + " bytes.");
            string cookPath = Path.GetFullPath(Path.Combine(output, "cook")), detached = Path.GetFullPath(Path.Combine(output, "cook-detached"));
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar;
            if (!cookPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !detached.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("VERIFY_CLOUD_COOK_PATH");
            int cooks = cooker.CookCount; Directory.Move(cookPath, detached);
            try
            {
                using var restored = owned.CreateRenderer();
                try
                {
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("cloud-owned-compiler-free-cold", cold.ColorRgba.SequenceEqual(first.ColorRgba) && cooker.CookCount == cooks
                        && MemoryMarshal.AsBytes(restored.ReadPipelineTensor(cloud.Output.ResourceId).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(initial.AsSpan())),
                        "A fresh renderer restores full Cloud HDR float bits and displayed pixels with the original Cook folder absent.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            finally { Directory.Move(detached, cookPath); }
            long revision = session.Revision;
            foreach (var fault in new[] { "density", "typed-nan-sun" })
            {
                var invalid = job.TryApply(session, revision, scene, "world", settings, effects,
                    c => fault == "density" ? CloudTestCompose(c, options, (_, _, _) => { }, density: -1f) : CloudTypedSunFault(c, options),
                    RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(invalid, report);
                var invalidDiagnostics = CloudApplicationDiagnostics("invalid-" + fault, invalid, output);
                Check("cloud-invalid-" + fault + "-retains-accepted", !invalid.Applied && session.Revision == revision
                    && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 }
                    && job.SaveCurrent(session).SequenceEqual(payload) && session.Capture(input).ColorRgba.SequenceEqual(first.ColorRgba),
                    "The actual GPU fault rejects its complete candidate and retains accepted Revision, owned bytes and pixels: " + invalidDiagnostics);
            }
            cooks = cooker.CookCount; // The structurally distinct typed fault legitimately needs its own Cook; subsequent value edits do not.
            var current = cloud.CloudPass.Definition;
            foreach (var test in new[] { ("black-solar", options.Medium with { SolarIrradiance = Vector3.Zero }),
                         ("coverage-zero", options.Medium with { Coverage = 0f }), ("vacuum", options.Medium with { ExtinctionPerWorldUnit = Vector3.Zero }) })
            {
                current = cloud.WithMedium(test.Item2, current); long created = session.Resources().Created;
                job.SetParameters(session, session.Revision, cloud.CloudPass.Id, current); var frame = session.Capture(input);
                CloudGpuOracle(test.Item1, session.ReadPipelineTensor(cloud.Output.ResourceId), depths, input.Scene.Camera,
                    options with { Medium = test.Item2 }, false, CloudSolarTransmission, 1f);
                Check("cloud-no-cook-value-" + test.Item1, cooker.CookCount == cooks && session.Resources().Created == created
                    && current.Program.IrSha256 == cloud.CloudPass.Definition.Program.IrSha256,
                    "Validated Cloud medium values update the same accepted Shader and native resources without Cook.");
                if (test.Item1 == "black-solar") SaveCompositionCapture("cloud-dark", frame, report, output);
            }
            current = cloud.WithMedium(options.Medium, current).WithParameter(visibility!, 0f);
            job.SetParameters(session, session.Revision, cloud.CloudPass.Id, current); session.Capture(input);
            CloudGpuOracle("world-shadow", session.ReadPipelineTensor(cloud.Output.ResourceId), depths, input.Scene.Camera, options, false, CloudSolarTransmission, 0f);
            current = current.WithParameter(visibility!, 1f).WithParameter(solar!, Vector3.Zero);
            job.SetParameters(session, session.Revision, cloud.CloudPass.Id, current); session.Capture(input);
            CloudGpuOracle("atmosphere-blocked", session.ReadPipelineTensor(cloud.Output.ResourceId), depths, input.Scene.Camera, options, false, Vector3.Zero, 1f);
            Check("cloud-callback-value-no-cook", cooker.CookCount == cooks, "Author-declared atmosphere transmission and world occlusion values change through the same typed parameter boundary.");
            var procedural = options with { Steps = 8 };
            var next = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => CloudTestCompose(c, procedural, (p, v, t) => { cloud = p; visibility = v; solar = t; }, procedural: true), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(next, report);
            var proceduralDiagnostics = CloudApplicationDiagnostics("procedural-apply", next, output);
            Check("cloud-procedural-public-gpu-apply", next.Applied, proceduralDiagnostics.Length > 0 ? proceduralDiagnostics : "The default public analytic cloud density executes on the GPU.");
            CloudGpuOracle("procedural", session.ReadPipelineTensor(cloud!.Output.ResourceId), session.ReadPipelineTensor("user-buffer-cloud-depth"),
                input.Scene.Camera, procedural, true, CloudSolarTransmission, 1f);
            SaveCompositionCapture("cloud-procedural", next.Application!.Frame!, report, output);
            long native = session.Resources().Created; var ordinary = session.Draw(input);
            Check("cloud-ordinary-gpu-only", ordinary.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && session.Resources().Created == native, "Ordinary cloud display has no image CPU transfer, diagnostic readback or native resource creation.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("cloud-native-resources-returned", report.Teardowns.Count > 0 && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted, failed, replaced and restored Cloud renderers release their tracked native resources and allocations.");
    }

    private static string CloudApplicationDiagnostics(string name, RenderAuthoringApplyResult applied, string output)
    {
        var diagnostics = applied.Diagnostics.Select(RenderingAuthoringDiagnostics.Write).ToArray();
        File.WriteAllLines(Path.Combine(output, "cloud-" + name + "-diagnostics.ndjson"), diagnostics);
        return string.Join("\n", diagnostics);
    }

    private static void CloudGpuOracle(string name, float[] color, float[] depths, ForwardCamera camera, VolumetricCloudOptions options,
        bool procedural, Vector3 solarTransmission, float visibility)
    {
        var view = RenderViewInputs.Create(camera); bool matches = true, alpha = true, transport = true;
        double maximum = 0d; int foreground = 0, background = 0; float minimumPath = float.PositiveInfinity, maximumPath = 0f;
        for (int y = 0; y < CloudHeight; y++) for (int x = 0; x < CloudWidth; x++)
        {
            int index = (y * CloudWidth + x) * 4; float depth = depths[index];
            var uv = new Vector2((x + .5f) / CloudWidth, (y + .5f) / CloudHeight);
            var origin = view.Sample(uv, options.StartDeviceDepth).WorldPosition; var direction = view.IncidentDirection(origin);
            float distance;
            if (depth == 1f) { background++; distance = options.MaxDistance; }
            else { foreground++; var endpoint = view.Sample(uv, depth).WorldPosition; distance = depth <= options.StartDeviceDepth ? 0f : MathF.Min(Vector3.Dot(endpoint - origin, direction), options.MaxDistance); }
            var expected = VolumetricCloudReference.Evaluate(options.Medium, origin, direction, distance, options.Steps,
                density: procedural ? null : _ => 1f, solarTransmission: _ => solarTransmission, worldShadow: _ => visibility);
            minimumPath = MathF.Min(minimumPath, expected.DistanceWorldUnits); maximumPath = MathF.Max(maximumPath, expected.DistanceWorldUnits);
            var rgb = expected.Composite(CloudIncoming);
            float[] values = [rgb.X, rgb.Y, rgb.Z, rgb.W];
            for (int c = 0; c < 4; c++)
            { double error = Math.Abs(color[index + c] - values[c]); maximum = Math.Max(maximum, error); matches &= float.IsFinite(color[index + c]) && error <= 2e-5 + 2e-4 * Math.Abs(values[c]); }
            alpha &= color[index + 3] == CloudIncoming.W;
            if (name is "black-solar" or "world-shadow" or "atmosphere-blocked")
            {
                var independent = new Vector3(CloudIncoming.X, CloudIncoming.Y, CloudIncoming.Z)
                    * CloudExp(-options.Medium.ExtinctionPerWorldUnit * (options.Medium.Coverage * expected.DistanceWorldUnits));
                for (int c = 0; c < 3; c++) transport &= Math.Abs(color[index + c] - (c == 0 ? independent.X : c == 1 ? independent.Y : independent.Z)) <= 2e-5 + 2e-4 * Math.Abs(values[c]);
            }
            if (name is "vacuum" or "coverage-zero")
                transport &= color[index] == CloudIncoming.X && color[index + 1] == CloudIncoming.Y && color[index + 2] == CloudIncoming.Z;
        }
        Check("cloud-gpu-oracle-" + name, matches && alpha && transport && foreground > 10 && background > 20 && maximumPath > minimumPath,
            "All HDR pixels agree with the independent CPU midpoint reference; black transport also matches closed-form Beer-Lambert. Input alpha exact; foreground=" + foreground
            + "; background=" + background + "; path range=" + minimumPath.ToString("R", CultureInfo.InvariantCulture) + ".." + maximumPath.ToString("R", CultureInfo.InvariantCulture)
            + "; max error=" + maximum.ToString("R", CultureInfo.InvariantCulture) + "; frozen tolerance=2e-5+2e-4*abs(reference).");
    }
    private static Vector3 CloudExp(Vector3 value) => new(MathF.Exp(value.X), MathF.Exp(value.Y), MathF.Exp(value.Z));
}
