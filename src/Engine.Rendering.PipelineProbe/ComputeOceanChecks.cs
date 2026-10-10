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
    private const int OceanWidth = 192, OceanHeight = 128;
    private static OceanWaveShaderDefinition OceanDefinition(float time = 0f) => OceanWaveAuthoring.Build(
        new(17, 11, new(5f, 4f), Vector3.Zero),
        [new(new(1f, .3f), .18f, 3.2f, .45f, 1f, .2f), new(new(-.4f, 1f), .065f, 1.45f, .3f, .8f, -.3f)], time);

    internal static void ComputeOceanCpuChecks()
    {
        var wave = OceanDefinition(); var grid = wave.Grid; var mesh = wave.CreateGeometry("water");
        Check("ocean-cpu-fixed-grid-layout", mesh.Vertices.Length == grid.VertexCount && grid.BufferExtent == new RenderBufferExtent(34, 11)
            && wave.VertexBufferBytes == 17L * 11 * 32 && Marshal.SizeOf<ForwardVertex>() == 32
            && mesh.Indices.Length == 16 * 10 * 6 && mesh.Vertices.All(v => v.Normal == Vector3.UnitY)
            && mesh.Vertices[0].Uv == Vector2.Zero && mesh.Vertices[^1].Uv == Vector2.One,
            "The public fixed grid has two RGBA32F elements per 32-byte Position/Normal/UV vertex and fixed indexed triangles.");
        bool winding = true;
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]].Position; var b = mesh.Vertices[mesh.Indices[i + 1]].Position;
            var c = mesh.Vertices[mesh.Indices[i + 2]].Position; winding &= Vector3.Cross(b - a, c - a).Y > 0;
        }
        Check("ocean-cpu-upward-index-winding", winding, "Both triangles in every grid cell face the positive local Y direction.");
        var generated = ComputeShaderAuthoring.Generate(wave.Shader.Program);
        Check("ocean-cpu-public-typed-compute", generated.Success && wave.Shader.Kind == RenderShaderKind.Compute
            && wave.Shader.Program.OutputSemantic == ShaderSemantic.None && wave.Shader.Program.Resources.Length == 0
            && wave.Shader.Program.NativeFunctions.Any(f => f.Name == "oceanAnalyticNormal")
            && wave.Shader.Program.Parameters.Count(p => p.Kind == "uniform") == 1,
            "Pure typed reusable math composes ordinary numeric Compute; one Time Uniform, no backend shader string or implicit sampled dependency.");
        var changed = wave.WithTime(.75f);
        Check("ocean-cpu-time-keeps-ir", ReferenceEquals(changed.Program, wave.Shader.Program)
            && changed.Program.IrSha256 == wave.Shader.Program.IrSha256 && changed.Uniforms["oceanTime"][0] == .75f
            && wave.Shader.Uniforms["oceanTime"][0] == 0f,
            "Time values change independently of immutable graph, Cook dependency and the initial owned value.");
        var parsed = ShaderProgram.ParseJson(wave.Shader.Program.CanonicalJson);
        Check("ocean-cpu-ir-roundtrip", parsed.CanonicalJson == wave.Shader.Program.CanonicalJson && parsed.IrSha256 == wave.Shader.Program.IrSha256,
            "The wave graph uses the existing numeric Shader IR and exact owned parse contract.");
        float positionMotion = 0, normalMotion = 0, derivativeError = 0; bool envelope = true, normals = true;
        foreach (float time in new[] { -86400f, -2f, 0f, .25f, .75f, 2.5f, 100f, 86400f })
            for (int z = 0; z < grid.Height; z++) for (int x = 0; x < grid.Width; x++)
            {
                var vertex = wave.EvaluateVertex(x, z, time); var p = vertex.Position;
                envelope &= p.X >= wave.Bounds.Minimum.X && p.Y >= wave.Bounds.Minimum.Y && p.Z >= wave.Bounds.Minimum.Z
                    && p.X <= wave.Bounds.Maximum.X && p.Y <= wave.Bounds.Maximum.Y && p.Z <= wave.Bounds.Maximum.Z;
                normals &= float.IsFinite(vertex.Normal.X) && float.IsFinite(vertex.Normal.Y) && float.IsFinite(vertex.Normal.Z)
                    && MathF.Abs(vertex.Normal.Length() - 1f) < .000001f && vertex.Normal.Y > 0;
            }
        for (int z = 1; z < grid.Height - 1; z++) for (int x = 1; x < grid.Width - 1; x++)
        {
            var a = wave.EvaluateVertex(x, z, 0f); var b = wave.EvaluateVertex(x, z, .75f);
            positionMotion = MathF.Max(positionMotion, Vector3.Distance(a.Position, b.Position));
            normalMotion = MathF.Max(normalMotion, Vector3.Distance(a.Normal, b.Normal));
            var uv = a.Uv; const float epsilon = .0005f;
            var tx = wave.Evaluate(uv + new Vector2(epsilon, 0), .37f).Position - wave.Evaluate(uv - new Vector2(epsilon, 0), .37f).Position;
            var tz = wave.Evaluate(uv + new Vector2(0, epsilon), .37f).Position - wave.Evaluate(uv - new Vector2(0, epsilon), .37f).Position;
            var finiteDifferenceNormal = Vector3.Normalize(Vector3.Cross(tz, tx));
            derivativeError = MathF.Max(derivativeError, Vector3.Distance(finiteDifferenceNormal, wave.Evaluate(uv, .37f).Normal));
        }
        Check("ocean-cpu-time-independent-envelope", envelope && normals,
            "All sampled grid vertices across the complete accepted Time domain remain inside the conservative displacement envelope with finite upward unit normals.");
        Check("ocean-cpu-analytic-normal-derivative", derivativeError < .0003f,
            "Independent symmetric finite differences of displaced positions agree with analytic normals; max=" + derivativeError.ToString("R", CultureInfo.InvariantCulture));
        Check("ocean-cpu-position-and-normal-animation", positionMotion > .1f && normalMotion > .1f,
            "Time changes physical vertex height/horizontal position and lighting normal, rather than moving UV or color alone.");
        var callerWaves = new[] { new OceanWave(Vector2.UnitX, .1f, 4f) };
        var owned = OceanWaveAuthoring.Build(new(3, 3, new(2), Vector3.Zero), callerWaves); callerWaves[0] = callerWaves[0] with { Amplitude = 999f };
        Check("ocean-cpu-recipe-ownership", owned.Waves[0].Amplitude == .1f, "Caller mutation cannot alter the accepted wave recipe or envelope.");
        Reject("ocean-cpu-grid-width", () => OceanWaveAuthoring.Build(new(257, 2, new(2), Vector3.Zero), owned.Waves));
        Reject("ocean-cpu-grid-index-budget", () => OceanWaveAuthoring.Build(new(256, 256, new(2), Vector3.Zero), owned.Waves));
        Reject("ocean-cpu-wave-zero-direction", () => OceanWaveAuthoring.Build(new(3, 3, new(2), Vector3.Zero), [new(Vector2.Zero, .1f, 4f)]));
        Reject("ocean-cpu-wave-fold", () => OceanWaveAuthoring.Build(new(3, 3, new(2), Vector3.Zero), [new(Vector2.UnitX, .4f, 1f, 1f)]));
        Reject("ocean-cpu-wave-count", () => OceanWaveAuthoring.Build(new(3, 3, new(2), Vector3.Zero), Enumerable.Repeat(new OceanWave(Vector2.UnitX, .01f, 4f), 9).ToArray()));
        Reject("ocean-cpu-time-nonfinite", () => wave.WithTime(float.NaN));
        Reject("ocean-cpu-time-domain", () => wave.WithTime(86401f));
    }

    private static int ComputeOceanRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            ComputeOceanCpuChecks();
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            ComputeOceanBindingCpu(cooker, output);
            if (gpu) { ComputeOceanGpu(cooker, options["--shaders"], output, report); ComputeOceanAdditionalRoutes(cooker, options["--shaders"], output, report); report.GpuStatus = "passed"; }
            Check("ocean-scope", true, "First bounded fixed-grid Gerstner geometry and analytic normals for an opaque reflective surface. FFT, shore/refraction/foam, buoyancy, deforming Motion and general water quality remain separate work.");
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void ComputeOceanBindingCpu(ShaderDevelopmentCooker cooker, string output)
    {
        var wave = OceanDefinition(); var package = cooker.Cook(wave.Shader).Package; var builder = new ColorPipelineBuilder();
        var buffer = builder.StorageBuffer("vertices", wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        builder.Compute("waves", package, buffer, wave.Shader.Uniforms);
        builder.GeometryVertices("water", buffer, wave.Bounds);
        var plan = builder.Build(builder.ToneMap("tone", builder.SceneColor));
        Check("ocean-cpu-explicit-geometry-input", plan.UsesComputeGeometry
            && plan.InspectGeometryInputs().SequenceEqual(new[] { new RenderGeometryBufferInput("water", buffer.ResourceId, wave.Bounds) }),
            "The public plan identifies the exact mesh, retained numeric vertex stream and conservative local bounds.");
        string json = ColorPipelineJson.Write(plan), path = Path.Combine(output, "ocean-plan.json");
        File.WriteAllText(path, json, new UTF8Encoding(false)); var loaded = ColorPipelineJson.Load(path);
        Check("ocean-cpu-plan-owned-roundtrip", ColorPipelineJson.Write(loaded) == json && loaded.UsesComputeGeometry
            && loaded.InspectGeometryInputs().SequenceEqual(plan.InspectGeometryInputs()),
            "The saved plan roundtrips the explicit geometry producer/consumer declaration and exact bounds.");
        Reject("ocean-cpu-geometry-owner", () => new ColorPipelineBuilder().GeometryVertices("water", buffer, wave.Bounds));
        Reject("ocean-cpu-geometry-usage", () =>
        { var b = new ColorPipelineBuilder(); var v = b.StorageBuffer("vertices", wave.Grid.BufferExtent); b.Compute("waves", package, v, wave.Shader.Uniforms); b.GeometryVertices("water", v, wave.Bounds); });
        Reject("ocean-cpu-geometry-producer", () =>
        { var b = new ColorPipelineBuilder(); var v = b.StorageBuffer("vertices", wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead); b.GeometryVertices("water", v, wave.Bounds); });
        Reject("ocean-cpu-geometry-bounds", () => builder.GeometryVertices("another", buffer, new(Vector3.One, -Vector3.One)));
        Reject("ocean-cpu-geometry-duplicate", () => builder.GeometryVertices("water", buffer, wave.Bounds));
        Reject("ocean-cpu-geometry-unbound", () =>
        { var b = new ColorPipelineBuilder(); var v = b.StorageBuffer("vertices", wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead); b.Compute("waves", package, v, wave.Shader.Uniforms); b.Build(b.ToneMap("tone", b.SceneColor)); });
        Reject("ocean-cpu-geometry-cached-prepass", () =>
        { var b = new ColorPipelineBuilder(); var v = b.StorageBuffer("vertices", wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead); b.Compute("waves", package, v, RenderComputeUpdateMode.WhenInputsChange, wave.Shader.Uniforms); b.GeometryVertices("water", v, wave.Bounds); b.Build(b.ToneMap("tone", b.SceneColor)); });
        Reject("ocean-cpu-geometry-transient", () =>
        { var b = new ColorPipelineBuilder(); var v = b.StorageBuffer("vertices", wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead, RenderResourceLifetime.FrameTransient); b.Compute("waves", package, v, wave.Shader.Uniforms); b.GeometryVertices("water", v, wave.Bounds); });
        var copyBuilder = new ColorPipelineBuilder();
        var source = copyBuilder.StorageBuffer("source", wave.Grid.BufferExtent);
        var destination = copyBuilder.StorageBuffer("destination", wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        copyBuilder.Compute("waves", package, source, wave.Shader.Uniforms); copyBuilder.Copy("vertex-copy", source, destination);
        copyBuilder.GeometryVertices("water", destination, wave.Bounds);
        var copyPlan = copyBuilder.Build(copyBuilder.ToneMap("tone", copyBuilder.SceneColor));
        Check("ocean-cpu-compute-copy-geometry", copyPlan.InspectGeometryInputs().Single().ResourceId == destination.ResourceId,
            "The same public bridge accepts a retained Copy destination and follows its Compute dependency.");
        Reject("ocean-cpu-geometry-graph-budget", () =>
        {
            var b = new ColorPipelineBuilder(); b.UseResourceProfile(RenderResourceProfile.Extended);
            for (int i = 0; i < 10; i++) { var v = b.StorageBuffer("vertices" + i, wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead); b.Compute("waves" + i, package, v, wave.Shader.Uniforms); b.GeometryVertices("water" + i, v, wave.Bounds); }
            b.Build(b.ToneMap("tone", b.SceneColor));
        });
        var caps = TargetDeclaredCapabilities();
        var missing = new RenderDeviceCapabilities("fixture", "1.3", true, true, true, true, true, 8, 128u*1024*1024, 1024, 256, "D32_SFLOAT", false,
            caps.Implementations.Where(i => i != "compute-geometry-v1"));
        Reject("ocean-cpu-required-geometry-capability", () =>
        {
            var target = new RenderTargetCompositionBuilder(); var c = target.Colors;
            var v = c.StorageBuffer("vertices", wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
            c.Compute("waves", package, v, wave.Shader.Uniforms); c.GeometryVertices("water", v, wave.Bounds);
            target.Compile(target.Forward("scene", "world", "view").Color, RenderTargetProfile.WindowsLight, missing);
        });
        Reject("ocean-cpu-target-geometry-graph-budget", () =>
        {
            var target = new RenderTargetCompositionBuilder(); var b = target.Colors; b.UseResourceProfile(RenderResourceProfile.Extended);
            for (int i = 0; i < 8; i++) { var v = b.StorageBuffer("vertices" + i, wave.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead); b.Compute("waves" + i, package, v, wave.Shader.Uniforms); b.GeometryVertices("water" + i, v, wave.Bounds); }
            target.Compile(target.Forward("scene", "world", "view").Color, RenderTargetProfile.WindowsStandard, caps);
        });
    }

    private static RenderShaderDefinition OceanReflectiveMaterial()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var surface = b.MaterialSurface();
        b.SetLighting(new([RenderLight.Directional("ocean-sun", new(-.4f, 1f, .6f), new(1f, .95f, .82f), 2f)]));
        var environment = EnvironmentLighting.Bake(AtmosphereGradientCube(), 2, 4, 16);
        return b.BuildSurface("oceanSurface", surface with { LightingRadiance = b.Graph.Add(
            MaterialLighting.Direct(b.Graph, surface), MaterialEnvironment.Radiance(b, surface, environment)) });
    }

    private static RenderSceneFrame OceanScene(string hash, OceanWaveShaderDefinition waves, RenderShaderDefinition material, float? referenceTime = null)
    {
        var mesh = waves.CreateGeometry("water");
        if (referenceTime is { } time)
        {
            var vertices = new ForwardVertex[mesh.Vertices.Length];
            for (int z = 0; z < waves.Grid.Height; z++) for (int x = 0; x < waves.Grid.Width; x++) vertices[z * waves.Grid.Width + x] = waves.EvaluateVertex(x, z, time);
            mesh = mesh with { Vertices = vertices, SourceSymbol = "ComputeOceanChecks.IndependentCpuGeometry" };
        }
        var camera = ForwardCamera.Create(new(3.5f, 2.8f, 4f), Vector3.Zero, new(-3, 8, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.1f, (float)OceanWidth / OceanHeight, .1f, 30f); projection.M22 = -projection.M22;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, Vector3.Zero, Vector3.UnitY) * projection };
        var scene = new RenderSceneBuilder().AddMesh(mesh).AddOpaqueMaterial("water-material", new(.025f, .09f, .14f, 1), 0f, .09f);
        scene.BindMaterialProgram("water-material", material.MaterialBinding("waterSurface"));
        return scene.AddInstance("ocean", "water", "water-material", Matrix4x4.Identity, 1, false).AddCamera("view", camera)
            .BuildFrame(Input(hash).Binding, "view", shadowEnabled: false, instanced: false);
    }

    private static RenderColor OceanCompose(RenderAuthoringComposer composer, OceanWaveShaderDefinition waves, RenderShaderDefinition material, bool invalidBounds = false)
    {
        var buffer = composer.Resources.StorageBuffer("ocean-vertices", waves.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        composer.Compute("ocean-waves", buffer, waves.Shader);
        composer.Resources.GeometryVertices("water", buffer, invalidBounds ? new(Vector3.Zero, new(.01f)) : waves.Bounds);
        composer.Material("waterSurface", material);
        return composer.Forward("scene", "world", "view").Color;
    }

    private static float[] OceanReference(OceanWaveShaderDefinition waves, float time)
    {
        var expected = new float[waves.Grid.VertexCount * 8];
        for (int z = 0; z < waves.Grid.Height; z++) for (int x = 0; x < waves.Grid.Width; x++)
        {
            var v = waves.EvaluateVertex(x, z, time); int i = (z * waves.Grid.Width + x) * 8;
            expected[i] = v.Position.X; expected[i + 1] = v.Position.Y; expected[i + 2] = v.Position.Z; expected[i + 3] = v.Normal.X;
            expected[i + 4] = v.Normal.Y; expected[i + 5] = v.Normal.Z; expected[i + 6] = v.Uv.X; expected[i + 7] = v.Uv.Y;
        }
        return expected;
    }

    private static float[] OceanGpuOracle(string id, PipelineDevelopmentSession session, OceanWaveShaderDefinition waves, float time)
    {
        var actual = session.ReadPipelineTensor("user-buffer-ocean-vertices"); var expected = OceanReference(waves, time);
        double maximum = 0d; bool valid = actual.Length == expected.Length && actual.All(float.IsFinite);
        for (int i = 0; i < Math.Min(actual.Length, expected.Length); i++) maximum = Math.Max(maximum, Math.Abs((double)actual[i] - expected[i]));
        Check(id, valid && maximum < .00015d, "Independent double analytic reference checks every Position/Normal/UV component, including both vertex elements; max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
        return actual;
    }

    private static void ComputeOceanGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(OceanWidth, OceanHeight, OceanWidth, OceanHeight);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var job = new RenderAuthoringJob(cooker);
        var waves = OceanDefinition(); var material = OceanReflectiveMaterial(); var scene = OceanScene(report.BuildHash, waves, material); var input = scene.ToForwardFrameInput();
        using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => OceanCompose(c, waves, material), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report); File.WriteAllLines(Path.Combine(output, "ocean-apply-diagnostics.ndjson"), applied.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            Check("ocean-gpu-public-apply", applied.Applied, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var before = OceanGpuOracle("ocean-gpu-cold-all-vertices", session, waves, 0f);
            var first = session.Capture(input); SaveCompositionCapture("ocean-time-0", first, report, output);
            int cooks = cooker.CookCount; long created = session.Resources().Created;
            job.SetParameters(session, session.Revision, "ocean-waves", waves.WithTime(.75f));
            var normal = session.Draw(input);
            Check("ocean-gpu-uniform-normal-no-transfer", cooker.CookCount == cooks && session.Resources().Created == created && normal.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                "Time updates reuse the identical Cooked product, native vertex buffer and pipeline; ordinary geometry Draw transfers no image/tensor bytes.");
            var after = OceanGpuOracle("ocean-gpu-animated-all-vertices", session, waves, .75f);
            float positionMotion = 0, normalMotion = 0;
            for (int i = 0; i < after.Length; i += 8)
            {
                positionMotion = MathF.Max(positionMotion, Vector3.Distance(new(before[i], before[i + 1], before[i + 2]), new(after[i], after[i + 1], after[i + 2])));
                normalMotion = MathF.Max(normalMotion, Vector3.Distance(new(before[i + 3], before[i + 4], before[i + 5]), new(after[i + 3], after[i + 4], after[i + 5])));
            }
            var animated = session.Capture(input); SaveCompositionCapture("ocean-time-075", animated, report, output);
            Check("ocean-gpu-geometric-and-reflection-animation", positionMotion > .1f && normalMotion > .1f
                && !animated.ColorRgba.SequenceEqual(first.ColorRgba) && animated.ColorRgba.Length == OceanWidth * OceanHeight * 4,
                "The actual GPU stream moves geometry and analytic lighting normals, and the opaque HDR environment reflection changes the rendered image.");
            ComputeOceanCpuRasterReference(job, paths, settings, effects, waves, material, report, output, animated.ColorRgba);
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "ocean.dpv"), saved);
            var owned = DevelopmentPipelinePackage.Load(saved);
            Check("ocean-gpu-owned-geometry-current-values", saved.Length <= DevelopmentPipelinePackage.MaximumBytes && owned.ColorPipeline!.UsesComputeGeometry
                && owned.ColorPipeline.InspectGeometryInputs().Single().MeshId == "water",
                "The owned package stores the generic geometry declaration, cooked shader and accepted current Time; bytes=" + saved.Length);
            using (var restored = owned.CreateRenderer())
            {
                try
                {
                    var cold = restored.CaptureComposition(scene, "world"); var tensor = restored.ReadPipelineTensor("user-buffer-ocean-vertices");
                    Check("ocean-gpu-owned-cold-exact", cold.ColorRgba.SequenceEqual(animated.ColorRgba)
                        && MemoryMarshal.AsBytes(after.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(tensor.AsSpan())) && cooker.CookCount == cooks,
                        "A fresh GPU owner regenerates identical full vertex bits and displayed pixels from saved current Time without another Cook.");
                    var draw = restored.DrawComposition(scene, "world");
                    Check("ocean-gpu-owned-normal-no-transfer", draw.ColorRgba.Length == 0 && restored.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                        "Owned ordinary animation Draw also remains GPU-only.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            long revision = session.Revision;
            var failed = job.TryApply(session, revision, scene, "world", settings, effects, c => OceanCompose(c, waves, material, true), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(failed, report); File.WriteAllLines(Path.Combine(output, "ocean-invalid-bounds-diagnostics.ndjson"), failed.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            Check("ocean-gpu-failed-bounds-old-hold", !failed.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
                && session.Capture(input).ColorRgba.SequenceEqual(animated.ColorRgba)
                && MemoryMarshal.AsBytes(after.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(session.ReadPipelineTensor("user-buffer-ocean-vertices").AsSpan())),
                "A candidate whose generated stream exceeds its declared envelope keeps accepted current values, owned bytes, vertex stream and pixels.");
            var invalid = new RenderShaderBuilder(RenderShaderKind.Compute);
            var zero = invalid.Build("zeroVertex", invalid.Graph.Constant(Vector4.Zero, ShaderSemantic.None));
            var zeroResult = job.TryApply(session, revision, scene, "world", settings, effects, c =>
            {
                var v = c.Resources.StorageBuffer("ocean-vertices", waves.Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
                c.Compute("ocean-waves", v, zero); c.Resources.GeometryVertices("water", v, waves.Bounds);
                c.Material("waterSurface", material); return c.Forward("scene", "world", "view").Color;
            }, RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(zeroResult, report);
            File.WriteAllLines(Path.Combine(output, "ocean-zero-normal-diagnostics.ndjson"), zeroResult.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            Check("ocean-gpu-finite-zero-normal-old-hold", !zeroResult.Applied
                && zeroResult.Diagnostics.Any(d => d.Message.Contains("RENDER_GEOMETRY_GPU_INVALID", StringComparison.Ordinal))
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
                && session.Capture(input).ColorRgba.SequenceEqual(animated.ColorRgba),
                "Finite numeric output with zero normal is rejected by the GPU geometry guard before publication; the accepted owner remains intact.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("ocean-gpu-native-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted, rejected, independent CPU-reference and owned-cold GPU owners reclaim every tracked native object and allocation.");
    }

    private static void ComputeOceanCpuRasterReference(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, OceanWaveShaderDefinition waves, RenderShaderDefinition material, PipelineReport report, string output, byte[] gpuPixels)
    {
        var cpuScene = OceanScene(report.BuildHash, waves, material, .75f); using var cpu = job.CreateSession(paths, settings, effects);
        try
        {
            var result = job.TryApply(cpu, cpu.Revision, cpuScene, "world", settings, effects, c =>
            { c.Material("waterSurface", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(result, report); Check("ocean-gpu-independent-cpu-raster-apply", result.Applied, string.Join(";", result.Diagnostics.Select(d => d.Code)));
            var frame = cpu.Capture(cpuScene.ToForwardFrameInput()); SaveCompositionCapture("ocean-cpu-reference-075", frame, report, output);
            int maximum = 0; long difference = 0;
            for (int i = 0; i < gpuPixels.Length; i++) { int delta = Math.Abs(gpuPixels[i] - frame.ColorRgba[i]); maximum = Math.Max(maximum, delta); difference += delta; }
            Check("ocean-gpu-independent-cpu-raster-image", maximum <= 8 && difference / (double)gpuPixels.Length < .1d,
                "The independent CPU deformed mesh with identical reflective material/camera agrees with the actual GPU-vertex raster; byte max=" + maximum + ", mean=" + (difference / (double)gpuPixels.Length).ToString("R", CultureInfo.InvariantCulture));
        }
        finally { cpu.Dispose(); report.Teardowns.Add(cpu.Resources()); }
    }
}
