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
    private const int AtmosphereWidth = 96, AtmosphereHeight = 64;
    private static readonly string[] AtmosphereWitnessResources = ["user-color-cube-color", "user-buffer-cube-witness",
        "user-buffer-atmosphere-depth", "user-color-test-sky", "user-color-test-aerial",
        "user-buffer-atmosphere-scattering", "user-buffer-atmosphere-transmission"];

    private static int AtmosphereGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            AtmosphereGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report);
            Check("atmosphere-gpu-scope", true,
                "96x64 actual GPU Color/Compute HDR Cubes, same-view spectral single scattering, owned cold restore and failure retention; no multiple scattering, cloud, general sky-quality or sustained frame-rate claim.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderSceneFrame AtmosphereScene(string hash)
    {
        var original = Input(hash); var camera = SfxCamera(true);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, (float)AtmosphereWidth / AtmosphereHeight, .1f, 10f);
        projection.M22 = -projection.M22;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, Vector3.Zero, Vector3.UnitY) * projection,
            Ambient = 0f, LightIntensity = 0f, Exposure = 1f };
        var builder = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad", 0f));
        builder.AddMaterial(original.Scene.Materials[0] with { Id = "surface", ProgramBinding = null });
        builder.AddInstance("near", "quad", "surface", Matrix4x4.CreateScale(1.4f, 1.8f, 1f)
            * Matrix4x4.CreateTranslation(-.6f, 0f, 0f), 1, false);
        builder.AddInstance("far", "quad", "surface", Matrix4x4.CreateScale(.65f, 1f, 1f)
            * Matrix4x4.CreateTranslation(.55f, 0f, -.5f), 2, false);
        return builder.AddCamera("view", camera).BuildFrame(original.Binding, "view", shadowEnabled: false);
    }

    // Six bands sample all faces away from seams. CPU and GPU refer to the documented Vulkan convention;
    // the independent face payload is deliberately HDR and varies along three world directions.
    private static TextureCubeAsset AtmosphereGradientCube()
    {
        const int size = 8; var faces = new float[6][];
        for (int face = 0; face < 6; face++)
        {
            var data = new float[size * size * 4]; faces[face] = data;
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                Vector3 n = Cube.Direction((CubeFace)face, (x + .5f) * 2f / size - 1f, (y + .5f) * 2f / size - 1f);
                int index = (y * size + x) * 4;
                data[index] = 4f + 1.25f * n.X; data[index + 1] = 2f + .75f * n.Y;
                data[index + 2] = 3f + 2f * n.Z; data[index + 3] = 1f;
            }
        }
        return new(size, faces);
    }

    private static ShaderExpr<ShaderFloat3> AtmosphereProbeDirection(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat> gain)
    {
        const string u = "((frac(uv.x*6.0)*2.0-1.0)*0.7)", v = "((uv.y*2.0-1.0)*0.7)";
        string expression = "normalize(floor(uv.x*6.0)<1.0?float3(1.0,-" + v + ",-" + u + "):"
            + "floor(uv.x*6.0)<2.0?float3(-1.0,-" + v + "," + u + "):"
            + "floor(uv.x*6.0)<3.0?float3(" + u + ",1.0," + v + "):"
            + "floor(uv.x*6.0)<4.0?float3(" + u + ",-1.0,-" + v + "):"
            + "floor(uv.x*6.0)<5.0?float3(" + u + ",-" + v + ",1.0):float3(-" + u + ",-" + v + ",-1.0))*gain";
        graph.RegisterNative(new("atmosphereProbeDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("uv", ShaderValueType.Float2), new("gain", ShaderValueType.Float)], expression, [ShaderStage.Compute], ["float32"]));
        return graph.Call<ShaderFloat3>("atmosphereProbeDirection", null, ShaderValue.From(uv), ShaderValue.From(gain));
    }

    private static ShaderExpr<ShaderFloat4> AtmosphereProbeNumeric(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> color)
    {
        graph.RegisterNative(new("atmosphereProbeNumeric", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "value", [ShaderStage.Compute], ["float32"]));
        return graph.Call<ShaderFloat4>("atmosphereProbeNumeric", null, ShaderValue.From(color));
    }

    private static RenderShaderDefinition AtmosphereCubeDefinition(TextureCubeAsset cube, RenderShaderKind kind, bool invalid)
    {
        var shader = new RenderShaderBuilder(kind); var g = shader.Graph;
        var uv = g.Input<ShaderFloat2>("uv"); var direction = AtmosphereProbeDirection(g, uv, shader.Uniform("directionGain", invalid ? 0f : 1f).Expression);
        var sampled = g.SampleCube(shader.Cube("probeCube", cube), direction, g.Constant(0f));
        return shader.Build(kind == RenderShaderKind.Color ? "atmosphereCubeColor" : "atmosphereCubeNumeric",
            kind == RenderShaderKind.Color ? sampled : AtmosphereProbeNumeric(g, sampled));
    }

    private static RenderColor AtmosphereTestCompose(RenderAuthoringComposer composer, TextureCubeAsset cube, AtmosphereSky sky,
        AtmosphereAerialOptions options, Action<AtmosphereAerialComposition> capture, bool invalid = false)
    {
        var source = composer.Forward("scene", "world", "view");
        var cubeWitness = composer.Resources.StorageBuffer("cube-witness", RenderBufferExtent.Render);
        composer.Compute("cube-compute", cubeWitness, AtmosphereCubeDefinition(cube, RenderShaderKind.Compute, invalid));
        var cubeColor = composer.Color("cube-color", source.Color, AtmosphereCubeDefinition(cube, RenderShaderKind.Color, invalid));
        var depthShader = new RenderShaderBuilder(RenderShaderKind.Compute); var dg = depthShader.Graph;
        var depth = dg.SampleDepth(depthShader.Depth("sameDepth", source.Depth), dg.Input<ShaderFloat2>("uv"));
        var depthWitness = composer.Resources.StorageBuffer("atmosphere-depth", RenderBufferExtent.Render);
        composer.Compute("atmosphere-depth", depthWitness, depthShader.Build("atmosphereDepthWitness", dg.Compose(dg.Broadcast(depth), dg.Constant(1f))));
        var background = AtmosphereSkyAuthoring.Build(composer, source, cubeColor, "test", sky);
        var aerial = AtmosphereAuthoring.Build(composer, source, background.Output, sky.Model, "test", options);
        capture(aerial);
        foreach (bool transmission in new[] { false, true })
        {
            var witnessShader = new RenderShaderBuilder(RenderShaderKind.Compute); var wg = witnessShader.Graph; var uv = wg.Input<ShaderFloat2>("uv");
            var sameDepth = wg.SampleDepth(witnessShader.Depth("sameDepth", source.Depth), uv);
            var ray = VolumeFogShader.Ray(wg, uv, sameDepth, wg.Constant(options.StartDeviceDepth), wg.Constant(options.MaxDistanceWorldUnits));
            // Clear sky has identity transport for this geometry witness, matching the Color pass's background bypass.
            ray = ray with { Distance = wg.Select(wg.Less(sameDepth, wg.Constant(1f)), ray.Distance, wg.Constant(0f)) };
            var integrated = AtmosphereShader.Integrate(wg, ray, aerial.Reference);
            var record = transmission ? wg.Compose(integrated.Transmittance, wg.Constant(1f))
                : AtmosphereProbeNumeric(wg, wg.Compose(integrated.ScatteringRadiance, wg.Constant(1f)));
            string id = transmission ? "atmosphere-transmission" : "atmosphere-scattering";
            var output = composer.Resources.StorageBuffer(id, RenderBufferExtent.Render);
            composer.Compute(id, output, witnessShader.Build(transmission ? "atmosphereTransmissionWitness" : "atmosphereScatteringWitness", record));
        }
        return aerial.Output;
    }

    private static void AtmosphereGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
        var job = new RenderAuthoringJob(cooker); var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput();
        var model = new AtmosphereModel(new() { ObserverAltitudeMetres = 1_000f, MetresPerWorldUnit = 100f, SolarIrradiance = new Vector3(30f) });
        var sky = AtmosphereSky.Create(model, 8); var cube = AtmosphereGradientCube();
        var options = new AtmosphereAerialOptions { Steps = 16, MaxDistanceWorldUnits = 64f, ReferenceWorldPosition = input.Scene.Camera.Eye };
        using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        AtmosphereAerialComposition? aerial = null;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => AtmosphereTestCompose(c, cube, sky, options, a => aerial = a), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            Check("atmosphere-public-full-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public Cube/Sky/Aerial graph applied.");
            var plan = applied.Build!.RequirePlan(); var frame = applied.Application!.Frame!;
            Check("atmosphere-real-executed-passes", frame.Graph.Passes.Any(p => p.Id == "user-cube-compute")
                && frame.Graph.Passes.Any(p => p.Id == "user-test-sky") && frame.Graph.Passes.Any(p => p.Id == aerial!.AerialPass.Id)
                && plan.InspectBuffers().Length == 4, "The numerical buffers are explicit test witnesses; production Sky+Aerial requires no such buffers.");
            var tensors = AtmosphereWitnessResources.ToDictionary(r => r, session.ReadPipelineTensor, StringComparer.Ordinal);
            AtmosphereGpuOracles(tensors, input.Scene.Camera, cube, sky, aerial!);
            SaveCompositionCapture("atmosphere", frame, report, output);
            File.WriteAllBytes(Path.Combine(output, "cube.cub1"), CubePayload.Encode(cube));
            File.WriteAllBytes(Path.Combine(output, "sky.cub1"), CubePayload.Encode(sky.Radiance));
            foreach (var tensor in tensors) File.WriteAllBytes(Path.Combine(output, tensor.Key + ".f32"), MemoryMarshal.AsBytes(tensor.Value.AsSpan()).ToArray());
            long created = session.Resources().Created;
            var ordinary = session.Draw(input);
            Check("atmosphere-ordinary-draw-gpu-only", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.Resources().Created == created,
                "Ordinary Draw reuses the accepted GPU Cube and complete graph without image readback, CPU image transfer or native creation.");
            byte[] payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "atmosphere.dpv"), payload);
            var owned = DevelopmentPipelinePackage.Load(payload);
            Check("atmosphere-owned-cube-closure", payload.Length <= DevelopmentPipelinePackage.MaximumBytes
                && CubePayload.Encode(owned.ColorPipeline!.SampleCubeAsset("user-cube-color", "probeCube")).SequenceEqual(CubePayload.Encode(cube))
                && CubePayload.Encode(owned.ColorPipeline.SampleCubeAsset("user-cube-compute", "probeCube")).SequenceEqual(CubePayload.Encode(cube))
                && CubePayload.Encode(owned.ColorPipeline.SampleCubeAsset("user-test-sky", "atmosphereSky")).SequenceEqual(CubePayload.Encode(sky.Radiance)),
                "Every Cube face/float, accepted source-dependent Shader product and topology is owned within the unchanged 512KiB DPV limit: " + payload.Length + " bytes.");
            long revision = session.Revision;
            var invalid = job.TryApply(session, revision, scene, "world", settings, effects,
                c => AtmosphereTestCompose(c, cube, sky, options, _ => { }, invalid: true), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(invalid, report);
            Check("atmosphere-invalid-cube-retains-accepted", !invalid.Applied && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 }
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(payload)
                && session.Capture(input).ColorRgba.SequenceEqual(frame.ColorRgba)
                && tensors.All(t => MemoryMarshal.AsBytes(session.ReadPipelineTensor(t.Key).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(t.Value.AsSpan()))),
                "An actual zero-direction GPU Cube sample rejects the complete candidate and retains accepted Revision, owned bytes, pixels and every witness tensor: "
                + (invalid.Diagnostics.FirstOrDefault()?.Code ?? "missing diagnostic"));

            string cookPath = Path.GetFullPath(Path.Combine(output, "cook")), detachedPath = Path.GetFullPath(Path.Combine(output, "cook-detached"));
            string outputPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar;
            if (!cookPath.StartsWith(outputPrefix, StringComparison.OrdinalIgnoreCase) || !detachedPath.StartsWith(outputPrefix, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("VERIFY_ATMOSPHERE_COOK_PATH");
            int cooks = cooker.CookCount; Directory.Move(cookPath, detachedPath);
            try
            {
                using var restored = owned.CreateRenderer();
                try
                {
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("atmosphere-owned-compiler-free-cold", cold.ColorRgba.SequenceEqual(frame.ColorRgba) && cooker.CookCount == cooks
                        && tensors.All(t => MemoryMarshal.AsBytes(restored.ReadPipelineTensor(t.Key).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(t.Value.AsSpan()))),
                        "Fresh GPU renderer reproduces actual display pixels and full tensors from the owned package while the original Cook folder is absent; no compiler call.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            finally { Directory.Move(detachedPath, cookPath); }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("atmosphere-native-resources-returned", report.Teardowns.Count > 0
            && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted, rejected, replaced and compiler-free cold GPU producers release every tracked native resource and allocation.");
    }

    private static void AtmosphereTeardowns(RenderAuthoringApplyResult applied, PipelineReport report)
    {
        if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
        if (applied.Application?.CandidateTeardown is { } rejected) report.Teardowns.Add(rejected);
    }

    private static Vector3 AtmosphereExpectedProbeDirection(int x, int y)
    {
        float across = (x + .5f) / AtmosphereWidth * 6f; int face = Math.Min(5, (int)MathF.Floor(across));
        float u = ((across - MathF.Floor(across)) * 2f - 1f) * .7f, v = (((y + .5f) / AtmosphereHeight) * 2f - 1f) * .7f;
        return Cube.Direction((CubeFace)face, u, v);
    }

    private static void AtmosphereGpuOracles(IReadOnlyDictionary<string, float[]> tensors, ForwardCamera camera,
        TextureCubeAsset cube, AtmosphereSky sky, AtmosphereAerialComposition aerial)
    {
        var color = tensors["user-color-cube-color"]; var numeric = tensors["user-buffer-cube-witness"];
        var depth = tensors["user-buffer-atmosphere-depth"]; var skyColor = tensors["user-color-test-sky"];
        var output = tensors["user-color-test-aerial"]; var scattering = tensors["user-buffer-atmosphere-scattering"];
        var transmission = tensors["user-buffer-atmosphere-transmission"]; var view = RenderViewInputs.Create(camera);
        double cubeError = 0d, skyError = 0d, aerialError = 0d, scatteringError = 0d, transmissionError = 0d;
        bool cubePass = true, skyPass = true, aerialPass = true, witnessesPass = true, backgroundExact = true, alphaExact = true;
        int foreground = 0, background = 0, spectralPixels = 0; var seenFaces = new HashSet<CubeFace>();
        static bool Within(float actual, float expected, double absolute, double relative)
            => float.IsFinite(actual) && Math.Abs(actual - expected) <= absolute + relative * Math.Abs(expected);
        for (int y = 0; y < AtmosphereHeight; y++) for (int x = 0; x < AtmosphereWidth; x++)
        {
            int index = (y * AtmosphereWidth + x) * 4;
            Vector2 uv = new((x + .5f) / AtmosphereWidth, (y + .5f) / AtmosphereHeight);
            Vector3 cubeDirection = AtmosphereExpectedProbeDirection(x, y);
            seenFaces.Add((CubeFace)Math.Min(5, (int)MathF.Floor(uv.X * 6f)));
            Vector4 expectedCube = cube.Sample(cubeDirection);
            float[] cubeComponents = [expectedCube.X, expectedCube.Y, expectedCube.Z, expectedCube.W];
            for (int c = 0; c < 4; c++)
            {
                cubeError = Math.Max(cubeError, Math.Max(Math.Abs(color[index + c] - cubeComponents[c]), Math.Abs(numeric[index + c] - cubeComponents[c])));
                // Hardware Cube filtering has device interpolation precision; this is distinct from aerial arithmetic tolerance.
                cubePass &= Within(color[index + c], cubeComponents[c], .003, 1e-4) && Within(numeric[index + c], cubeComponents[c], .003, 1e-4);
            }
            float z = depth[index]; var origin = view.Sample(uv, aerial.Options.StartDeviceDepth).WorldPosition;
            var direction = view.IncidentDirection(origin); Vector4 incoming = new(skyColor[index], skyColor[index + 1], skyColor[index + 2], skyColor[index + 3]);
            if (z == 1f)
            {
                background++; Vector4 sampled = sky.Radiance.Sample(direction);
                Vector3 solar = Vector3.Dot(direction, sky.Model.Parameters.SunDirection) >= MathF.Cos(sky.Model.Parameters.SolarAngularRadiusRadians)
                    ? sky.Model.DirectSunIrradiance / (MathF.PI * MathF.Pow(MathF.Sin(sky.Model.Parameters.SolarAngularRadiusRadians), 2f)) : Vector3.Zero;
                float[] expectedSky = [sampled.X + solar.X, sampled.Y + solar.Y, sampled.Z + solar.Z, 1f];
                for (int c = 0; c < 4; c++)
                {
                    skyError = Math.Max(skyError, Math.Abs(skyColor[index + c] - expectedSky[c]));
                    skyPass &= Within(skyColor[index + c], expectedSky[c], .005, 2e-4);
                    backgroundExact &= output[index + c] == skyColor[index + c];
                }
                witnessesPass &= scattering[index] == 0f && scattering[index + 1] == 0f && scattering[index + 2] == 0f
                    && transmission[index] == 1f && transmission[index + 1] == 1f && transmission[index + 2] == 1f;
            }
            else
            {
                foreground++; var endpoint = view.Sample(uv, z).WorldPosition;
                float distance = z <= aerial.Options.StartDeviceDepth ? 0f : MathF.Min(Vector3.Dot(endpoint - origin, direction), aerial.Options.MaxDistanceWorldUnits);
                var expected = aerial.Reference.Evaluate(origin, direction, distance); var composed = expected.Composite(incoming);
                float[] expectedScattering = [expected.ScatteringRadiance.X, expected.ScatteringRadiance.Y, expected.ScatteringRadiance.Z];
                float[] expectedTransmission = [expected.Transmittance.X, expected.Transmittance.Y, expected.Transmittance.Z];
                float[] expectedOutput = [composed.X, composed.Y, composed.Z, composed.W];
                for (int c = 0; c < 3; c++)
                {
                    scatteringError = Math.Max(scatteringError, Math.Abs(scattering[index + c] - expectedScattering[c]));
                    transmissionError = Math.Max(transmissionError, Math.Abs(transmission[index + c] - expectedTransmission[c]));
                    witnessesPass &= Within(scattering[index + c], expectedScattering[c], 1e-5, 1e-4)
                        && Within(transmission[index + c], expectedTransmission[c], 1e-5, 1e-4)
                        && scattering[index + c] >= 0f && transmission[index + c] is >= 0f and <= 1f;
                    skyPass &= skyColor[index + c] == color[index + c];
                }
                for (int c = 0; c < 4; c++)
                {
                    aerialError = Math.Max(aerialError, Math.Abs(output[index + c] - expectedOutput[c]));
                    aerialPass &= Within(output[index + c], expectedOutput[c], 1e-5, 1e-4);
                }
                if (transmission[index] > transmission[index + 2] && scattering[index + 2] > scattering[index]) spectralPixels++;
            }
            alphaExact &= output[index + 3] == skyColor[index + 3] && scattering[index + 3] == 1f && transmission[index + 3] == 1f;
        }
        static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        Check("atmosphere-generic-cube-color-compute-oracle", cubePass && seenFaces.Count == 6 && color.Where((_, i) => i % 4 != 3).Any(v => v > 1f),
            "Independent CPU bilinear Cube reference on every face, HDR>1 preserved in Color and numerical Compute; max absolute error=" + Number(cubeError) + "; predeclared Cube filtering tolerance=.003+1e-4*abs(reference).");
        Check("atmosphere-same-source-sky-oracle", skyPass && foreground > 50 && background > 100,
            "Same owned HDR atmosphere Cube displayed only at clear Depth; foreground kept. Background=" + background + "; foreground=" + foreground
            + "; max sky error=" + Number(skyError) + "; predeclared Cube filtering tolerance=.005+2e-4*abs(reference).");
        Check("atmosphere-spectral-aerial-s-t-oracle", witnessesPass && spectralPixels > 50,
            "Actual GPU RGB scattering/transmission agrees with the public 17-knot/16-midpoint CPU approximation; spectral pixels=" + spectralPixels
            + "; scattering max=" + Number(scatteringError) + "; transmission max=" + Number(transmissionError) + "; tolerance=1e-5+1e-4*abs(reference).");
        Check("atmosphere-spectral-aerial-composite-oracle", aerialPass && backgroundExact && alphaExact,
            "Geometry RGB=input*RGB-T+RGB-S; clear background and input alpha are bit-exact. Composite max=" + Number(aerialError)
            + "; tolerance=1e-5+1e-4*abs(reference). This validates the stated bounded approximation, not long-ray sky or multiple scattering accuracy.");
    }
}
