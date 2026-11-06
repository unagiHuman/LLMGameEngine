using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU obstacle-field contracts and source generation. GPU numeric agreement is a separate run.</summary>
internal static class WorldObstacleFieldApiChecks
{
    // A 3 x 2 m rock at the origin, rotated 30 degrees; waves travel toward +Z.
    internal static readonly WorldObstacleFootprint[] Rocks = [new(Vector2.Zero, new(1.5f, 1f), MathF.PI / 6), new(new(6, 4), new(1, 1))];
    internal static readonly WorldObstacleShelter Lee = new() { Direction = new(0, 2), Length = 10, Spread = .2f, Floor = .1f };
    internal static readonly WorldObstacleFieldDomain Domain = new() { Origin = new(-8, -8), Size = new(20, 24) };
    internal static WorldObstacleField Field() => WorldObstacleField.Create(41, 49, Rocks, Domain, Lee);
    internal static ShaderExpr<ShaderFloat3> Pack3(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> y, ShaderExpr<ShaderFloat> z)
        => g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), x), g.Scale(g.Constant(Vector3.UnitY), y)), g.Scale(g.Constant(Vector3.UnitZ), z));

    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new("obstacle-field-api-" + name, passed, detail));
            if (!passed) throw new RenderContractException("OBSTACLE_FIELD_API_VERIFY_" + name);
        }
        void Reject(string name, string code, Action action)
        {
            try { action(); }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, error.Message); return; }
            catch (RenderContractException error) { Check(name, error.Code == code, error.Message); return; }
            Check(name, false, "An invalid obstacle-field operation was accepted.");
        }
        string R(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        var circle = new[] { new WorldObstacleFootprint(Vector2.Zero, new(2, 2)) };
        var exact = WorldObstacleField.Bake(circle, Lee, new(5, 0));
        Check("circle-distance", Math.Abs(exact.Distance - 3) < 1e-9, "A circle's first-order distance is exact: " + R(exact.Distance));
        Check("inside-floor", WorldObstacleField.Bake(circle, Lee, Vector2.Zero) is { Distance: -2, Transmission: var inside } && Math.Abs(inside - Lee.Floor) < 1e-6,
            "Inside a footprint the distance is negative and the transmission is the floor.");
        var behind = WorldObstacleField.Bake(circle, Lee, new(0, 3)).Transmission;
        var front = WorldObstacleField.Bake(circle, Lee, new(0, -4)).Transmission;
        var side = WorldObstacleField.Bake(circle, Lee, new(6, 3)).Transmission;
        var recovered = WorldObstacleField.Bake(circle, Lee, new(0, 10.5f)).Transmission;
        Check("lee-direction", behind < .5 && front == 1 && side == 1 && recovered == 1,
            "Only the downstream lee is sheltered, recovering by Length: behind=" + R(behind) + " front=" + R(front) + " side=" + R(side) + " far=" + R(recovered));
        var near = WorldObstacleField.Bake(circle, Lee, new(0, 2.5f)).Transmission; var mid = WorldObstacleField.Bake(circle, Lee, new(0, 6)).Transmission;
        Check("lee-recovery-monotonic", near < mid && mid < 1, "Transmission recovers downstream: " + R(near) + " < " + R(mid));
        var pair = new[] { circle[0], new WorldObstacleFootprint(new(0, 4), new(.5f, .5f)) };
        Check("obstacles-multiply", WorldObstacleField.Bake(pair, Lee, new(0, 6)).Transmission < mid,
            "A second obstacle in the same lee lowers the transmission further.");
        var reversed = Lee with { Direction = new(0, -1) };
        Check("direction-reverses", WorldObstacleField.Bake(circle, reversed, new(0, -3)).Transmission < .5
            && WorldObstacleField.Bake(circle, reversed, new(0, 3)).Transmission == 1, "The lee follows the declared wave direction.");
        var rotated = WorldObstacleFootprint.FromWorld(Matrix4x4.CreateScale(2, 5, 1) * Matrix4x4.CreateRotationY(.7f) * Matrix4x4.CreateTranslation(3, 1, -2), new(1, 1, 1));
        Check("footprint-from-world", MathF.Abs(rotated.Yaw - .7f) < 1e-5f && Vector2.Distance(rotated.HalfExtents, new(2, 1)) < 1e-5f
            && rotated.Center == new Vector2(3, -2), "Placement matrices map to the same yaw convention and projected half extents.");

        var field = Field();
        var knot = field.Sample(new(Domain.Origin.X + Domain.Size.X * 10 / 40f, 0, Domain.Origin.Y + Domain.Size.Y * 12 / 48f));
        var bakedKnot = WorldObstacleField.Bake(Rocks, Lee, new(Domain.Origin.X + Domain.Size.X * 10 / 40f, Domain.Origin.Y + Domain.Size.Y * 12 / 48f));
        Check("knot-reference", MathF.Abs(knot.Distance - (float)bakedKnot.Distance) < 1e-5f && MathF.Abs(knot.Transmission - (float)bakedKnot.Transmission) < 1e-6f,
            "A bilinear read at a knot returns the baked knot.");
        var away = field.Sample(new(4, 0, -6));
        Check("distance-gradient", away.Distance > 0 && Vector2.Dot(away.DistanceGradient, new Vector2(4, -6) - Rocks[0].Center) > 0,
            "The distance gradient points away from the nearest footprint.");
        var outside = field.Sample(new(-100, 0, 3));
        Check("clamp-outside", outside.DistanceGradient.X == 0 && outside.TransmissionGradient.X == 0,
            "Reads outside clamp to the edge knots with zero derivative across the outside axis.");
        Check("texture-contract", field.Texture.Width == 41 && field.Texture.Height == 98 && field.Texture.ColorSpace == TextureColorSpace.Data
            && field.Texture.Filter == TextureFilter.Nearest && field.Texture.Address == TextureAddress.Clamp && field.Texture.MipCount == 1,
            "Two exact f32 channels share one raw Data texture without filtering or mips.");
        var saved = field.Save(); var restored = WorldObstacleField.Load(saved);
        Check("roundtrip-bits", saved.AsSpan(0, 4).SequenceEqual("WOF1"u8) && saved.SequenceEqual(restored.Save())
            && restored.ContentSha256 == field.ContentSha256 && restored.Domain == field.Domain && restored.Shelter == field.Shelter
            && restored.ObstacleCount == 2, "WOF1 preserves domain, shelter, count and every baked f32.");
        Check("contact-support", WorldObstacleField.ContactSupport(-1, .5f) == 1 && WorldObstacleField.ContactSupport(.25f, .5f) == .5f
            && WorldObstacleField.ContactSupport(.6f, .5f) == 0, "Contact support is one on and inside the footprint and zero beyond the band.");

        Reject("domain-size", "WORLD_OBSTACLE_FIELD_DOMAIN", () => WorldObstacleField.Create(2, 2, Rocks, new() { Size = new(0, 1) }, Lee));
        Reject("shape-large", "WORLD_OBSTACLE_FIELD_SHAPE", () => WorldObstacleField.Create(130, 2, Rocks, Domain, Lee));
        Reject("no-obstacles", "WORLD_OBSTACLE_FIELD_FOOTPRINT", () => WorldObstacleField.Create(2, 2, [], Domain, Lee));
        Reject("footprint-size", "WORLD_OBSTACLE_FIELD_FOOTPRINT", () => WorldObstacleField.Create(2, 2, [new(Vector2.Zero, new(0, 1))], Domain, Lee));
        Reject("footprint-nan", "WORLD_OBSTACLE_FIELD_FOOTPRINT", () => WorldObstacleField.Create(2, 2, [new(new(float.NaN, 0), Vector2.One)], Domain, Lee));
        Reject("shelter-direction", "WORLD_OBSTACLE_FIELD_SHELTER", () => WorldObstacleField.Create(2, 2, Rocks, Domain, Lee with { Direction = Vector2.Zero }));
        Reject("shelter-floor", "WORLD_OBSTACLE_FIELD_SHELTER", () => WorldObstacleField.Create(2, 2, Rocks, Domain, Lee with { Floor = 1.5f }));
        Reject("payload-magic", "WORLD_OBSTACLE_FIELD_PAYLOAD", () => WorldObstacleField.Load(new byte[64]));
        var truncated = saved[..^4]; Reject("payload-truncated", "WORLD_OBSTACLE_FIELD_SHAPE", () => WorldObstacleField.Load(truncated));
        var corrupt = saved.ToArray(); BitConverter.GetBytes(2f).CopyTo(corrupt, WorldObstacleField.HeaderBytes + 41 * 49 * 4);
        Reject("payload-transmission", "WORLD_OBSTACLE_FIELD_VALUE", () => WorldObstacleField.Load(corrupt));
        Reject("position-nan", "WORLD_OBSTACLE_FIELD_POSITION", () => field.Sample(new(float.NaN, 0, 0)));
        Reject("contact-band", "WORLD_OBSTACLE_FIELD_CONTACT", () => WorldObstacleField.ContactSupport(0, 0));

        var compute = new RenderShaderBuilder(RenderShaderKind.Compute); var g = compute.Graph;
        var point = g.Constant(new Vector3(1, 0, 2), ShaderSemantic.WorldPosition);
        var binding = WorldObstacleFieldAuthoring.Bind(compute, field);
        var read = binding.Sample(point); var repeated = binding.Sample(point);
        var contact = WorldObstacleFieldAuthoring.ContactSupport(g, read.Distance, .5f);
        var definition = compute.Build("obstacleCompute", g.Compose(Pack3(g, g.Component(read.TransmissionGradient, 0), g.Component(read.TransmissionGradient, 1),
            g.Add(repeated.Transmission, contact)), read.Distance));
        var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: ShaderGraphBuilder.SampledBindingAbi);
        Check("compute-generation", generated.Success, string.Join(";", generated.Diagnostics.Select(d => d.Code)));
        Check("shared-declarations", definition.Program.NativeFunctions.Length == 5 && definition.Program.Resources.Length == 1,
            "Repeated reads reuse five bounded Native functions and one owned texture declaration: " + definition.Program.NativeFunctions.Length);
        Check("supported-stages", definition.Program.NativeFunctions.All(f => f.Stages.SequenceEqual(new[] { ShaderStage.Compute, ShaderStage.Fragment })),
            "Obstacle reads permit Compute and Material/Color Fragment, without Vertex texture reads.");
        Check("decode-invalid-guard", definition.Program.NativeFunctions.Single(f => f.Name == "obstacleFieldDecode").Expression.Contains("2139095040", StringComparison.Ordinal),
            "Nonfinite decoded knots produce an invalid sentinel.");
        var foreign = new RenderShaderBuilder(RenderShaderKind.Compute); var foreignBinding = WorldObstacleFieldAuthoring.Bind(foreign, field);
        Reject("foreign-position", "SHADER_GRAPH_OWNER", () => foreignBinding.Sample(point));
        Reject("position-meaning", "WORLD_OBSTACLE_FIELD_MEANING", () => foreignBinding.Sample(foreign.Graph.Constant(Vector3.Zero)));

        var material = new RenderShaderBuilder(RenderShaderKind.Material); var surface = material.MaterialSurface();
        var materialPoint = material.Graph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var materialRead = WorldObstacleFieldAuthoring.Bind(material, field).Sample(materialPoint);
        var fragment = material.BuildSurface("obstacleSurface", surface with { Roughness = material.Graph.Saturate(materialRead.Transmission) });
        var fragmentGenerated = ShaderCompiler.Generate(fragment.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(fragment.Program));
        Check("fragment-generation", fragmentGenerated.Success && fragment.Samples.ContainsKey("worldObstacleField"),
            "The same typed obstacle contract generates for Material Fragment.");
        return checks.ToArray();
    }
}

internal static partial class Program
{
    private static int WorldObstacleFieldApiRun() => CoastalFocusedRun(() => Checks.AddRange(WorldObstacleFieldApiChecks.Run()));

    // World positions: in the lee, upstream, inside, on the side, past recovery, between knots, outside the domain.
    private static readonly Vector3[] ObstacleGpuPoints =
        [new(.2f, 0, 2.7f), new(0, 0, -3), new(.1f, 0, .1f), new(4.3f, 0, 1.1f), new(.4f, 0, 11.3f), new(5.37f, 0, 6.91f), new(-12, 0, 2.2f), new(2.5f, 0, 3.3f)];

    /// <summary>GPU reads of one baked field at eight world positions against the CPU bilinear reference.</summary>
    private static int WorldObstacleFieldGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 3) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport
        {
            Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!
        };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            var field = WorldObstacleFieldApiChecks.Field();
            File.WriteAllBytes(Path.Combine(output, "field.wof"), field.Save());
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker); string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(16, 16, 16, 16);
            var inputScene = Input(report.BuildHash).Scene; var material = inputScene.Materials[0];
            var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material)
                .AddInstance("obstacle-test", "quad", material.Id, Matrix4x4.Identity, 1, false)
                .AddCamera("view", ForwardCamera.Patch).BuildFrame(Input(report.BuildHash).Binding, "view", shadowEnabled: false);
            var input = scene.ToForwardFrameInput();
            RenderStorageBuffer? samples = null;
            RenderColor Compose(RenderAuthoringComposer c)
            {
                var view = c.Forward("scene", "world", "view");
                samples = c.Resources.StorageBuffer("obstacle-samples", new(ObstacleGpuPoints.Length, 1));
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
                string P(Vector3 p) => "float3(" + F(p.X) + "," + F(p.Y) + "," + F(p.Z) + ")";
                string positions = P(ObstacleGpuPoints[^1]);
                for (int i = ObstacleGpuPoints.Length - 2; i >= 0; i--)
                    positions = "(uv.x<" + F((i + 1f) / ObstacleGpuPoints.Length) + "?" + P(ObstacleGpuPoints[i]) + ":" + positions + ")";
                g.RegisterNative(new("obstacleGpuWorldPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                    [new("uv", ShaderValueType.Float2)], positions, [ShaderStage.Compute], ["float32"]));
                var world = g.Call<ShaderFloat3>("obstacleGpuWorldPoint", new("<WorldObstacleFieldChecks>"), ShaderValue.From(g.Input<ShaderFloat2>("uv")));
                var read = WorldObstacleFieldAuthoring.Bind(b, field).Sample(world);
                var packed = g.Compose(WorldObstacleFieldApiChecks.Pack3(g, read.Distance, read.Transmission, g.Component(read.TransmissionGradient, 0)), g.Component(read.TransmissionGradient, 1));
                c.Compute("obstacle-numeric", samples, b.Build("obstacleGpuNumeric", packed), RenderComputeUpdateMode.WhenInputsChange);
                var display = new RenderShaderBuilder(); var dg = display.Graph;
                var value = dg.Sample(display.Buffer("samples", samples, TextureFilter.Nearest), dg.Input<ShaderFloat2>("uv"), dg.Constant(0f));
                dg.RegisterNative(new("obstacleGpuDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                    [new("v", ShaderValueType.Float4)], "float4(saturate(v.y),saturate(abs(v.x)*0.1),0.0,1.0)", [ShaderStage.Compute], ["float32"]));
                return c.Color("display", view.Color, display.Build("obstacleGpuColour",
                    dg.Call<ShaderFloat4>("obstacleGpuDisplay", new("<WorldObstacleFieldChecks>"), ShaderValue.From(value))));
            }
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo;
                var apply = job.TryApply(session, session.Revision, scene, "world", settings, effects, Compose, RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(apply, report);
                Check("obstacle-gpu-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                session.Draw(input);
                var actual = session.ReadPipelineTensor(samples!.ResourceId);
                Check("obstacle-gpu-finite", actual.Length == ObstacleGpuPoints.Length * 4 && actual.All(float.IsFinite), "Every GPU output channel is finite.");
                double maximum = 0; var rows = new List<string>();
                for (int i = 0; i < ObstacleGpuPoints.Length; i++)
                {
                    var expected = field.Sample(ObstacleGpuPoints[i]);
                    float[] reference = [expected.Distance, expected.Transmission, expected.TransmissionGradient.X, expected.TransmissionGradient.Y];
                    double error = 0;
                    for (int channel = 0; channel < 4; channel++)
                        error = Math.Max(error, Math.Abs(actual[i * 4 + channel] - reference[channel]) / Math.Max(1, Math.Abs(reference[channel])));
                    maximum = Math.Max(maximum, error);
                    rows.Add(string.Join(',', new[] { ObstacleGpuPoints[i].X, ObstacleGpuPoints[i].Z }.Concat(reference).Concat(actual.AsSpan(i * 4, 4).ToArray())
                        .Select(v => v.ToString("R", CultureInfo.InvariantCulture))));
                }
                File.WriteAllLines(Path.Combine(output, "samples.csv"), ["x,z,cpuDistance,cpuTransmission,cpuTdx,cpuTdz,gpuDistance,gpuTransmission,gpuTdx,gpuTdz", .. rows]);
                Check("obstacle-gpu-cpu-reference", maximum < 2e-5,
                    "GPU bilinear distance, transmission and gradient match the CPU reference at eight world positions: max relative=" + maximum.ToString("R", CultureInfo.InvariantCulture));
                Check("obstacle-gpu-lee", actual[1] < .5f && actual[5] == 1 && MathF.Abs(actual[9] - field.Shelter.Floor) < 1e-6f,
                    "The GPU reads the sheltered lee, the open upstream water and the floor inside the footprint.");
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("obstacle-gpu-native-reclaimed", report.Teardowns.Count > 0
                && report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
                "Every tracked native resource and allocation is reclaimed.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }
}
