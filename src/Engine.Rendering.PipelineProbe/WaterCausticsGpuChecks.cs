using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed record WaterCausticsGpuPoint(string Name, Vector3 World, Vector3 Normal,
        WaterCausticsSurfaceSample Surface, Vector3 Sun, float Visibility, float Footprint);
    private static WaterCausticsGpuPoint[] WaterCausticsGpuPoints()
    {
        var world = new Vector3(.3f, -2, -.7f); var flat = new WaterCausticsSurfaceSample(0, Vector2.Zero, Vector2.Zero, Vector2.Zero);
        var focus = flat with { DerivativeX = new(-.8f, 0), DerivativeZ = new(0, -.8f) };
        var baseline = new WaterCausticsGpuPoint("focus", world, Vector3.UnitY, focus, Vector3.UnitY, 1, .01f);
        return
        [
            baseline with { Name = "flat", Surface = flat },
            baseline,
            baseline with { Name = "defocus", Surface = focus with { DerivativeX = new(.8f, 0), DerivativeZ = new(0, .8f) } },
            baseline with { Name = "near-singular", Surface = focus with { DerivativeX = new(-2, 0), DerivativeZ = new(0, -2) } },
            baseline with { Name = "night", Sun = -Vector3.UnitY },
            baseline with { Name = "dry-land", World = world with { Y = .1f } },
            baseline with { Name = "deep", World = world with { Y = -20 } },
            baseline with { Name = "shadow-zero", Visibility = 0 },
            baseline with { Name = "shadow-half", Visibility = .5f },
            baseline with { Name = "unresolved-footprint", Footprint = 5 },
            baseline with { Name = "receiver-inclination", Normal = Vector3.Normalize(new(.3f, 1, -.1f)) },
            baseline with { Name = "oblique-sun", Sun = Vector3.Normalize(new(.4f, .8f, -.2f)) },
            baseline with { Name = "current-slope", Surface = focus with { Slope = new(.3f, -.2f) }, Sun = Vector3.Normalize(new(.4f, .8f, -.2f)) },
            baseline with { Name = "thin-contact", World = world with { Y = -.02f } },
            baseline with { Name = "low-sun", Sun = Vector3.Normalize(new(1, .03f, 0)) },
            baseline with { Name = "changed-height", Surface = focus with { Height = .35f } }
        ];
    }

    /// <summary>Focused numerical caustics inputs. This fixture compares the public local Snell/receiver
    /// plane approximation, with no FFT, ocean appearance, conserved transport or reference-video claim.</summary>
    private static int WaterCausticsGpuRun(string[] args)
    {
        var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !arguments.TryAdd(args[i], args[++i])) return 2;
        if (arguments.Count != 3) return 2;
        string output = Path.GetFullPath(arguments["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            var points = WaterCausticsGpuPoints(); var recipe = new WaterCausticsOptions();
            using var cooker = new ShaderDevelopmentCooker(arguments["--engine-root"], Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker); string shaders = arguments["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(16, 16, 16, 16); var material = Input(report.BuildHash).Scene.Materials[0];
            var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material)
                .AddInstance("caustics-test", "quad", material.Id, Matrix4x4.Identity, 1, false).AddCamera("view", ForwardCamera.Patch)
                .BuildFrame(Input(report.BuildHash).Binding, "view", shadowEnabled: false);
            var input = scene.ToForwardFrameInput();
            RenderStorageBuffer? field = null; RenderShaderDefinition? definition = null;
            RenderShaderParameter<ShaderFloat>? curvatureScale = null;
            RenderColor Compose(RenderAuthoringComposer c, bool invalid = false)
            {
                var view = c.Forward("scene", "world", "view");
                field = c.Resources.StorageBuffer("caustic-samples", new RenderBufferExtent(points.Length, 1));
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
                curvatureScale = b.Uniform("causticsCurvatureScale", 1f);
                var visibilityScale = b.Uniform("causticsVisibilityScale", invalid ? 2f : 1f);
                string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
                string V2(Vector2 v) => "float2(" + F(v.X) + "," + F(v.Y) + ")";
                string V3(Vector3 v) => "float3(" + F(v.X) + "," + F(v.Y) + "," + F(v.Z) + ")";
                ShaderExpr<T> Pick<T>(string name, ShaderValueType type, ShaderSemantic semantic,
                    Func<WaterCausticsGpuPoint, string> selector) where T : struct
                {
                    string expression = selector(points[^1]);
                    for (int i = points.Length - 2; i >= 0; i--)
                        expression = "(uv.x<" + F((i + 1f) / points.Length) + "?" + selector(points[i]) + ":" + expression + ")";
                    g.EnsureNative(new(name, type, semantic, [new("uv", ShaderValueType.Float2)], expression,
                        [ShaderStage.Compute], ["float32"]));
                    return g.Call<T>(name, new("<WaterCausticsGpuChecks>", Symbol: name), ShaderValue.From(uv));
                }
                var world = Pick<ShaderFloat3>("causticsTestWorld", ShaderValueType.Float3, ShaderSemantic.WorldPosition, p => V3(p.World));
                var normal = Pick<ShaderFloat3>("causticsTestNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal, p => V3(p.Normal));
                var height = Pick<ShaderFloat>("causticsTestHeight", ShaderValueType.Float, ShaderSemantic.None, p => F(p.Surface.Height));
                var slope = Pick<ShaderFloat2>("causticsTestSlope", ShaderValueType.Float2, ShaderSemantic.None, p => V2(p.Surface.Slope));
                var hx = Pick<ShaderFloat2>("causticsTestHessianX", ShaderValueType.Float2, ShaderSemantic.None, p => V2(p.Surface.DerivativeX));
                var hz = Pick<ShaderFloat2>("causticsTestHessianZ", ShaderValueType.Float2, ShaderSemantic.None, p => V2(p.Surface.DerivativeZ));
                var sun = Pick<ShaderFloat3>("causticsTestSun", ShaderValueType.Float3, ShaderSemantic.WorldDirection, p => V3(p.Sun));
                var visibility = g.Multiply(Pick<ShaderFloat>("causticsTestVisibility", ShaderValueType.Float, ShaderSemantic.None, p => F(p.Visibility)), visibilityScale.Expression);
                var footprint = Pick<ShaderFloat>("causticsTestFootprint", ShaderValueType.Float, ShaderSemantic.None, p => F(p.Footprint));
                var value = WaterCausticsAuthoring.SampleEnhancement(b, world, normal,
                    new(height, slope, g.Scale(hx, curvatureScale.Expression), g.Scale(hz, curvatureScale.Expression)),
                    sun, visibility, footprint, recipe);
                g.EnsureNative(new("causticsTestPack", ShaderValueType.Float4, ShaderSemantic.None,
                    [new("enhancement", ShaderValueType.Float), new("height", ShaderValueType.Float), new("visibility", ShaderValueType.Float), new("footprint", ShaderValueType.Float)],
                    "float4(enhancement,height,visibility,footprint)", [ShaderStage.Compute], ["float32"]));
                definition = b.Build("causticsNumericFixture", g.Call<ShaderFloat4>("causticsTestPack", null,
                    ShaderValue.From(value), ShaderValue.From(height), ShaderValue.From(visibility), ShaderValue.From(footprint)));
                c.Compute("caustic-numeric", field, definition, RenderComputeUpdateMode.WhenInputsChange);
                var display = new RenderShaderBuilder(); var dg = display.Graph;
                var sample = dg.Sample(display.Buffer("causticsSamples", field, TextureFilter.Nearest), dg.Input<ShaderFloat2>("uv"), dg.Constant(0f));
                dg.EnsureNative(new("causticsTestDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                    [new("v", ShaderValueType.Float4)], "float4(v.x*0.2,v.x*0.18,v.x*0.12,1.0)", [ShaderStage.Compute], ["float32"]));
                return c.Color("caustics-display", view.Color, display.Build("causticsDisplayFixture",
                    dg.Call<ShaderFloat4>("causticsTestDisplay", null, ShaderValue.From(sample))));
            }
            using var session = job.CreateSession(paths, settings, effects); var observations = new List<(string Phase, float Scale, float[] Actual, WaterCausticsEvaluation[] Expected, double Error)>();
            try
            {
                report.Device = session.DeviceInfo;
                var apply = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(apply, report);
                Check("caustics-gpu-public-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                var acceptedDefinition = definition!; var scaleParameter = curvatureScale!; string resource = field!.ResourceId;
                Check("caustics-gpu-explicit-field-contract", acceptedDefinition.Program.Resources.Length == 0
                    && acceptedDefinition.Program.NativeFunctions.Length == 19 && acceptedDefinition.Program.Parameters.All(p => p.Name is "uv" or "causticsCurvatureScale" or "causticsVisibilityScale")
                    && session.InspectColorHistory().Length == 0,
                    "Sixteen explicit theory inputs use nineteen bounded Native declarations, one tiny diagnostic output, and no sampled source or History.");
                int cooks = cooker.CookCount; long created = session.Resources().Created;
                void Ordinary(string name)
                {
                    var frame = session.Draw(input);
                    Check("caustics-gpu-normal-transfer-zero-" + name, frame.ColorRgba.Length == 0
                        && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                        "Ordinary execution performs no image or tensor transfer; subsequent tiny field reads are explicit diagnostics.");
                }
                float[] Observe(string phase, float scale)
                {
                    var actual = session.ReadPipelineTensor(resource);
                    var expected = points.Select(p => WaterCausticsAuthoring.Evaluate(p.World, p.Normal,
                        p.Surface with { DerivativeX = p.Surface.DerivativeX * scale, DerivativeZ = p.Surface.DerivativeZ * scale },
                        p.Sun, p.Visibility, p.Footprint, recipe)).ToArray();
                    double maximum = 0;
                    for (int i = 0; i < points.Length; i++) maximum = Math.Max(maximum, Math.Abs(actual[4 * i] - expected[i].Enhancement));
                    observations.Add((phase, scale, actual, expected, maximum));
                    WriteWaterCausticsGpuSamples(Path.Combine(output, "numeric-samples.json"), points, observations);
                    Check("caustics-gpu-finite-bound-" + phase, actual.Length == points.Length * 4 && actual.All(float.IsFinite)
                        && actual.Where((_, i) => i % 4 == 0).All(v => v >= 0 && v <= recipe.MaximumEnhancement),
                        "Every actual enhancement is finite and lies in the declared additive envelope.");
                    Check("caustics-gpu-double-reference-" + phase, maximum <= .0003,
                        "Sixteen controlled Sun/normal/wave/depth/visibility/footprint cases match independent double reference with a fixed 0.0003 arithmetic tolerance; max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
                    return actual;
                }
                Ordinary("initial"); var first = Observe("initial", 1);
                Check("caustics-gpu-flat-night-land-deep-shadow", new[] { 0, 2, 4, 5, 6, 7, 9 }.All(i => first[4 * i] == 0),
                    "Flat/defocusing water, night, dry land, excessive depth, zero visibility and unresolved pixels add exactly no solar light.");
                Check("caustics-gpu-focus-and-visibility", first[4] > .1f && first[3 * 4] > first[4]
                    && Math.Abs(first[8 * 4] - first[4] * .5f) < .00002,
                    "Converging Snell footprints illuminate the bed, near-singular focusing remains bounded, and half solar visibility halves the increment.");
                Check("caustics-gpu-current-slope-height", Math.Abs(first[12 * 4] - first[11 * 4]) > .0001
                    && Math.Abs(first[15 * 4] - first[4]) > .0001,
                    "Current wave slope and height change the mapping independently of a texture/time phase.");
                job.SetParameters(session, session.Revision, "user-caustic-numeric", acceptedDefinition.WithParameter(scaleParameter, .5f));
                Ordinary("derivative-edit"); var edited = Observe("derivative-edit", .5f);
                Check("caustics-gpu-value-update-reuses-owner", cooker.CookCount == cooks && session.Resources().Created == created
                    && Math.Abs(first[4] - edited[4]) > .01,
                    "A Hessian edit changes actual focusing on the accepted owner without Cook or native creation.");
                byte[] owned = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "water-caustics.dpv"), owned);
                var package = DevelopmentPipelinePackage.Load(owned);
                Check("caustics-gpu-owned-contract", owned.Length <= DevelopmentPipelinePackage.MaximumBytes
                    && !package.ColorPipeline!.UsesHistoryClocks
                    && package.ColorPipeline.Inspect().Single(p => p.Id == "user-caustic-numeric").Kind == "compute",
                    "The explicit numerical declarations and compiled products fit the unchanged owned DPV limit, without hidden clock or texture state.");
                var pixels = session.Capture(input).ColorRgba; long revision = session.Revision, bytes = session.Resources().AllocationBytes;
                var rejected = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, invalid: true), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(rejected, report);
                Check("caustics-gpu-invalid-visibility-old-owner", !rejected.Applied && session.Revision == revision
                    && session.Resources().AllocationBytes == bytes && owned.SequenceEqual(job.SaveCurrent(session))
                    && rejected.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 },
                    "A finite out-of-range runtime solar visibility is rejected by actual candidate GPU validation, preserving exact owned bytes/revision/allocations and reclaiming the candidate.");
                Ordinary("after-failure");
                Check("caustics-gpu-old-output-after-failure", edited.SequenceEqual(session.ReadPipelineTensor(resource))
                    && pixels.SequenceEqual(session.Capture(input).ColorRgba),
                    "The rejected field candidate leaves the accepted tiny tensor and actual display bytes unchanged.");
                int restoreCooks = cooker.CookCount;
                using var cold = package.CreateRenderer();
                try
                {
                    var capture = cold.CaptureComposition(scene, "world");
                    Check("caustics-gpu-owned-cold-exact", capture.ColorRgba.SequenceEqual(pixels)
                        && cold.ReadPipelineTensor(resource).SequenceEqual(edited) && cooker.CookCount == restoreCooks,
                        "The compiled owned declaration reproduces cold GPU output/display exactly without another authoring Cook call.");
                }
                finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("caustics-gpu-native-reclaimed", report.Teardowns.Count > 0
                && report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
                "Initial, failed candidate, cold restore and final accepted owners reclaim all tracked resources and allocations.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void WriteWaterCausticsGpuSamples(string path, WaterCausticsGpuPoint[] points,
        List<(string Phase, float Scale, float[] Actual, WaterCausticsEvaluation[] Expected, double Error)> observations)
    {
        using var stream = File.Create(path); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("scope", "16 explicit local receiver/Sun/slope/Hessian/height/visibility/footprint cases; no ocean appearance or conserved transport quality claim");
        writer.WriteString("channels", "solarEnhancement,surfaceHeight,solarVisibility,worldFootprint");
        writer.WriteNumber("fixedArithmeticTolerance", .0003); writer.WriteStartArray("observations");
        foreach (var observation in observations)
        {
            writer.WriteStartObject(); writer.WriteString("phase", observation.Phase); writer.WriteNumber("curvatureScale", observation.Scale);
            writer.WriteNumber("maximumError", observation.Error); writer.WriteStartArray("samples");
            for (int i = 0; i < points.Length; i++)
            {
                var point = points[i]; var expected = observation.Expected[i]; writer.WriteStartObject(); writer.WriteNumber("index", i); writer.WriteString("case", point.Name);
                void Values(string name, params float[] values)
                { writer.WriteStartArray(name); foreach (float v in values) writer.WriteNumberValue(v); writer.WriteEndArray(); }
                Values("world", point.World.X, point.World.Y, point.World.Z); Values("receiverNormal", point.Normal.X, point.Normal.Y, point.Normal.Z);
                Values("sunDirection", point.Sun.X, point.Sun.Y, point.Sun.Z); writer.WriteNumber("surfaceHeight", point.Surface.Height);
                Values("surfaceSlope", point.Surface.Slope.X, point.Surface.Slope.Y); Values("hessianX", point.Surface.DerivativeX.X, point.Surface.DerivativeX.Y);
                Values("hessianZ", point.Surface.DerivativeZ.X, point.Surface.DerivativeZ.Y); writer.WriteNumber("visibility", point.Visibility); writer.WriteNumber("footprint", point.Footprint);
                writer.WriteNumber("expectedEnhancement", expected.Enhancement); writer.WriteNumber("expectedJacobian", expected.Jacobian);
                writer.WriteNumber("expectedFlatJacobian", expected.FlatJacobian); writer.WriteNumber("expectedOpticalPath", expected.OpticalPath);
                Values("actual", observation.Actual.AsSpan(i * 4, 4).ToArray());
                writer.WriteNumber("error", Math.Abs(observation.Actual[4 * i] - expected.Enhancement)); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    }
}
