using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly Vector3[] CoastalGpuPoints =
    [
        new(.25f, 0, .25f), new(.75f, 0, .75f), new(.5f, 0, .5f),
        new(.25f, 0, 1.25f), new(.75f, 0, 1.5f), new(1.8f, 0, 1.8f),
        new(.725f, 0, 1.75f), new(-.25f, 0, 1.5f)
    ];
    private static readonly string[] CoastalGpuKinds =
        ["deep-first-triangle", "blend-second-triangle", "diagonal", "uprush-first-triangle",
         "uprush-second-triangle", "dry-land", "partial-film", "clamped-x"];
    private sealed record CoastalGpuObservation(string Phase, int Index, Vector3 World, float Ground,
        Vector3 GroundGradient, CoastalRunupWave Wave, float[] Expected, float[] Actual, double MaximumError);

    /// <summary>One small combined terrain/swash GPU fixture. Its numeric source has eight world positions,
    /// two explicitly authored wave states and no camera inputs, solver, FFT or History dependency.</summary>
    private static int CoastalRunupGpuRun(string[] args)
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
            var terrain = WorldTerrainHeight.Create(3, 3, new[] { -2f, -1.5f, -1f, -.1f, .05f, .3f, .15f, .5f, .8f },
                new() { Size = new(2), Boundary = WorldTerrainHeightBoundary.Clamp });
            File.WriteAllBytes(Path.Combine(output, "terrain.wth"), terrain.Save());
            var recipe = new CoastalRunupOptions
            {
                MeanWaterHeight = 0, RunupGain = 2, MaximumRunupHeight = .6f, MaximumBackwashDepth = .3f,
                CoastBlendDepth = .05f, OffshoreBlendDepth = 1, ShorewardDirection = Vector2.UnitY,
                SourceMaximumHeightDisplacement = 1, SourceMaximumSlope = 10, SourceMaximumHeightRate = 2,
                MinimumBeachSlope = .02f, MaximumFlowSpeed = 4, ContactThickness = .015f
            };
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker); string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(16, 16, 16, 16);
            var inputScene = Input(report.BuildHash).Scene; var material = inputScene.Materials[0];
            var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material)
                .AddInstance("coastal-test", "quad", material.Id, Matrix4x4.Identity, 1, false)
                .AddCamera("view", ForwardCamera.Patch).BuildFrame(Input(report.BuildHash).Binding, "view", shadowEnabled: false);
            var input = scene.ToForwardFrameInput();
            RenderShaderDefinition? definition = null; RenderShaderParameter<ShaderFloat>? height = null, rate = null;
            RenderStorageBuffer? field = null;
            RenderColor Compose(RenderAuthoringComposer c)
            {
                var view = c.Forward("scene", "world", "view");
                field = c.Resources.StorageBuffer("coastal-samples", new(CoastalGpuPoints.Length, 1));
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                height = b.Uniform("waveHeight", .15f); rate = b.Uniform("waveRate", .2f);
                string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
                string P(Vector3 p) => "float3(" + F(p.X) + "," + F(p.Y) + "," + F(p.Z) + ")";
                string positions = P(CoastalGpuPoints[^1]);
                for (int i = CoastalGpuPoints.Length - 2; i >= 0; i--)
                    positions = "(uv.x<" + F((i + 1f) / CoastalGpuPoints.Length) + "?" + P(CoastalGpuPoints[i]) + ":" + positions + ")";
                g.RegisterNative(new("coastalGpuWorldPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                    [new("uv", ShaderValueType.Float2)], positions, [ShaderStage.Compute], ["float32"]));
                var world = g.Call<ShaderFloat3>("coastalGpuWorldPoint", new("<CoastalRunupGpuChecks>"), ShaderValue.From(g.Input<ShaderFloat2>("uv")));
                var ground = WorldTerrainHeightAuthoring.Bind(b, terrain).SampleWithGradient(world);
                g.RegisterNative(new("coastalGpuGroundGradient", ShaderValueType.Float2, ShaderSemantic.None,
                    [new("gradient", ShaderValueType.Float3)], "gradient.xz", [ShaderStage.Compute], ["float32"]));
                var gradient = g.Call<ShaderFloat2>("coastalGpuGroundGradient", new("<CoastalRunupGpuChecks>"), ShaderValue.From(ground.WorldGradient));
                var source = new ShaderCoastalRunupWave(height.Expression, g.Constant(new Vector2(.1f, .05f)), rate.Expression);
                var swash = CoastalRunupAuthoring.SampleExpressions(b, world, ground.Height, gradient, source, recipe);
                definition = b.Build("coastalGpuNumeric", swash.Signal);
                c.Compute("coastal-numeric", field, definition, RenderComputeUpdateMode.WhenInputsChange);
                var display = new RenderShaderBuilder(); var dg = display.Graph;
                var value = dg.Sample(display.Buffer("samples", field, TextureFilter.Nearest), dg.Input<ShaderFloat2>("uv"), dg.Constant(0f));
                dg.RegisterNative(new("coastalGpuDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                    [new("v", ShaderValueType.Float4)], "float4(saturate(v.y),abs(v.z)*0.1,saturate(v.w),1.0)", [ShaderStage.Compute], ["float32"]));
                return c.Color("display", view.Color, display.Build("coastalGpuColour",
                    dg.Call<ShaderFloat4>("coastalGpuDisplay", new("<CoastalRunupGpuChecks>"), ShaderValue.From(value))));
            }
            using var session = job.CreateSession(paths, settings, effects); var observations = new List<CoastalGpuObservation>();
            try
            {
                report.Device = session.DeviceInfo;
                var apply = job.TryApply(session, session.Revision, scene, "world", settings, effects, Compose, RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(apply, report);
                Check("coastal-gpu-public-combined-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                Check("coastal-gpu-no-camera-contract", definition!.Program.Parameters.All(p => p.Name is "uv" or "waveHeight" or "waveRate")
                    && definition.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions,
                    "The combined source declares only texel UV, wave height/rate and an immutable signed terrain resource; no camera or History is sampled.");
                var acceptedDefinition = definition!; var heightParameter = height!; var rateParameter = rate!;
                int cooks = cooker.CookCount; float[]? uprush = null, backwash = null;
                foreach (var state in new[] { (Name: "uprush", Height: .15f, Rate: .2f), (Name: "backwash", Height: -.1f, Rate: -.2f) })
                {
                    var values = acceptedDefinition.WithParameter(heightParameter, state.Height).WithParameter(rateParameter, state.Rate);
                    long created = session.Resources().Created;
                    job.SetParameters(session, session.Revision, "user-coastal-numeric", values);
                    var ordinary = session.Draw(input);
                    Check("coastal-gpu-value-update-" + state.Name, cooker.CookCount == cooks && session.Resources().Created == created,
                        "The authored wave state updates on the existing owner without Cook or native allocation.");
                    Check("coastal-gpu-normal-transfer-zero-" + state.Name, ordinary.ColorRgba.Length == 0
                        && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                        "Ordinary execution copies no image or numeric tensor; the following sparse read is an explicit diagnostic.");
                    var actual = session.ReadPipelineTensor(field!.ResourceId);
                    Check("coastal-gpu-native-finite-" + state.Name, actual.Length == CoastalGpuPoints.Length * 4 && actual.All(float.IsFinite),
                        "Every actual native output channel is finite, including signed height/flow and nonnegative thickness/contact.");
                    double maximum = 0;
                    for (int i = 0; i < CoastalGpuPoints.Length; i++)
                    {
                        var ground = terrain.SampleWithGradient(CoastalGpuPoints[i]);
                        var wave = new CoastalRunupWave(state.Height, new(.1f, .05f), state.Rate);
                        var expected = CoastalRunupAuthoring.Evaluate(CoastalGpuPoints[i], ground.Height,
                            new(ground.WorldGradient.X, ground.WorldGradient.Z), wave, recipe);
                        float[] reference = [expected.SurfaceHeight, expected.Thickness, expected.Flow.Y, expected.Contact];
                        var measured = actual.AsSpan(i * 4, 4).ToArray(); double pointError = 0;
                        for (int channel = 0; channel < 4; channel++) pointError = Math.Max(pointError, Math.Abs(measured[channel] - reference[channel]));
                        maximum = Math.Max(maximum, pointError);
                        observations.Add(new(state.Name, i, CoastalGpuPoints[i], ground.Height, ground.WorldGradient, wave, reference, measured, pointError));
                    }
                    WriteCoastalGpuObservations(Path.Combine(output, "numeric-samples.json"), terrain, observations);
                    Check("coastal-gpu-cpu-reference-" + state.Name, maximum < .00004,
                        "Combined signed triangular terrain and bounded swash match CPU references at eight world positions: max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
                    Check("coastal-gpu-dry-deep-" + state.Name, actual[5 * 4 + 1] == 0 && actual[5 * 4 + 2] == 0 && actual[5 * 4 + 3] == 0
                        && actual[0] == state.Height && actual[2] == 0,
                        "Positive dry land has zero thickness/flow/contact; deep water retains the exact supplied height and has zero coastal flow.");
                    if (state.Name == "uprush") uprush = actual; else backwash = actual;
                }
                Check("coastal-gpu-uprush-backwash-contact", uprush![3 * 4 + 1] > .1f && uprush[3 * 4 + 2] > 0 && uprush[4 * 4 + 2] > 0
                    && backwash![1 * 4 + 2] < 0 && backwash[3 * 4 + 1] == 0 && backwash[3 * 4 + 3] == 0,
                    "Uprush wets both terrain triangles and has positive world Z flow; the subsequent retreat has negative shallow-water flow and leaves the signed beach dry.");
                Check("coastal-gpu-partial-film", uprush[6 * 4 + 1] > 0 && uprush[6 * 4 + 1] < recipe.ContactThickness
                    && uprush[6 * 4 + 3] > 0 && uprush[6 * 4 + 3] < 1,
                    "A sub-contact-thickness water film has partial smooth contact rather than an abrupt binary wet mask.");
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("coastal-gpu-native-reclaimed", report.Teardowns.Count > 0
                && report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
                "Initial and accepted native owners reclaim every tracked resource and allocation; the observations are not summed into independent lifetime counts.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void WriteCoastalGpuObservations(string path, WorldTerrainHeight terrain, List<CoastalGpuObservation> samples)
    {
        using var stream = File.Create(path); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("terrainSha256", terrain.ContentSha256);
        writer.WriteString("channels", "surfaceHeight,thickness,worldFlowZ,contact"); writer.WriteStartArray("samples");
        foreach (var sample in samples)
        {
            writer.WriteStartObject(); writer.WriteString("phase", sample.Phase); writer.WriteNumber("index", sample.Index);
            writer.WriteString("case", CoastalGpuKinds[sample.Index]);
            void Values(string name, params float[] values)
            { writer.WriteStartArray(name); foreach (float v in values) writer.WriteNumberValue(v); writer.WriteEndArray(); }
            Values("world", sample.World.X, sample.World.Y, sample.World.Z); writer.WriteNumber("signedGround", sample.Ground);
            Values("groundGradient", sample.GroundGradient.X, sample.GroundGradient.Y, sample.GroundGradient.Z);
            Values("wave", sample.Wave.Height, sample.Wave.Gradient.X, sample.Wave.Gradient.Y, sample.Wave.HeightRate);
            Values("expected", sample.Expected); Values("actual", sample.Actual); writer.WriteNumber("maximumError", sample.MaximumError); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    }
}
