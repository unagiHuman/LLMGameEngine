using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CloudCompactCpuChecks()
    {
        ShaderProgram Declare(bool? compact)
        {
            var g = new ShaderGraphBuilder();
            var parameters = CloudExpressions(g, CloudLutMedium);
            var ray = new ShaderVolumeFogRay(g.Constant(new Vector3(0, 0, 4), ShaderSemantic.WorldPosition),
                g.Constant(-Vector3.UnitZ, ShaderSemantic.WorldDirection), g.Constant(0f));
            var density = g.Uniform<ShaderFloat>("testDensity");
            var self = g.Uniform<ShaderFloat3>("testSelf");
            var air = g.Uniform<ShaderFloat3>("testAir");
            var shadow = g.Uniform<ShaderFloat>("testShadow");
            var value = compact is null
                ? VolumetricCloudShader.Integrate(g, ray, parameters, _ => density, solarTransmission: _ => air,
                    worldShadow: _ => shadow, selfTransmission: _ => self)
                : VolumetricCloudShader.Integrate(g, ray, parameters, _ => density, compact.Value, solarTransmission: _ => air,
                    worldShadow: _ => shadow, selfTransmission: _ => self);
            return g.Build("compactCloudContract", VolumetricCloudShader.Composite(g,
                g.Constant(CloudIncoming, ShaderSemantic.LinearColor), value));
        }
        var legacy = Declare(null); var explicitFalse = Declare(false); var compact = Declare(true);
        Check("cloud-compact-false-old-ir", legacy.CanonicalJson == explicitFalse.CanonicalJson && legacy.IrSha256 == explicitFalse.IrSha256,
            "The current original eight-parameter CLR entry and explicit false overload produce identical declarations and nodes in canonical IR.");
        Check("cloud-compact-three-native-saved", ColorShaderAuthoring.Generate(compact).Success
            && compact.NativeFunctions.Length == legacy.NativeFunctions.Length - 3
            && compact.Resources.Length == legacy.Resources.Length && compact.IrSchemaVersion == legacy.IrSchemaVersion
            && !compact.NativeFunctions.Any(f => f.Name is "cloudDistance" or "cloudDensity" or "cloudSunDirection" or "cloudPhase"),
            $"Native declarations {legacy.NativeFunctions.Length}->{compact.NativeFunctions.Length}; existing schemas/caps and resource meanings are retained.");
        var oldDensity = legacy.NativeFunctions.Single(f => f.Name == "cloudDensity");
        var unit = compact.NativeFunctions.Single(f => f.Name == "cloudUnitScalar");
        var oldPhase = legacy.NativeFunctions.Single(f => f.Name == "cloudPhase");
        var phase = compact.NativeFunctions.Single(f => f.Name == "cloudSharedGuardPhase");
        Check("cloud-compact-same-density-and-phase-expressions", oldDensity.Expression == unit.Expression && oldPhase.Expression == phase.Expression
            && phase.Parameters[1].Semantic == ShaderSemantic.None
            && phase.Expression.Contains("abs(dot(sun,sun)-1.0)<=0.0001", StringComparison.Ordinal),
            "Identical scalar finite/unit validation is shared, and the former numeric Sun unit guard remains inside the same phase expression.");
        bool Guard(string parameter, string native)
        {
            int node = compact.Nodes.Single(n => n.Name == parameter && n.Operation == "Uniform").Id;
            return compact.Nodes.Any(n => n.Operation == "Native" && n.Name == native && n.Arguments[0] == node);
        }
        Check("cloud-compact-eager-zero-ray-inputs", Guard("testDensity", "cloudUnitScalar") && Guard("testShadow", "cloudUnitScalar")
            && Guard("testAir", "cloudUnitRgb") && Guard("testSelf", "cloudUnitRgb")
            && compact.Nodes.Any(n => n.Operation == "Native" && n.Name == "cloudSharedGuardPhase"),
            "Density, external self/atmospheric RGB T, world visibility and Sun remain in a zero-length declaration; no hidden-input guard is removed.");
        Reject("cloud-compact-external-self-required", () =>
        {
            var g = new ShaderGraphBuilder();
            VolumetricCloudShader.Integrate(g, new(g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition),
                g.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection), g.Constant(0f)), CloudExpressions(g, CloudLutMedium),
                _ => g.Constant(0f), compactDeclarations: true);
        });
    }

    private static int CloudCompactGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 3) return 2;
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
            CloudCompactCpuChecks();
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var settings = new RenderPipelineSettings(32, 24, 32, 24);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput();
            var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects);
            RenderStorageBuffer? scattering = null, transmission = null; RenderColor? color = null;
            RenderColor Compose(RenderAuthoringComposer c, bool compact, string fault = "")
            {
                var source = c.Forward("compactScene", "world", "view");
                VolumetricCloudDensityFactory producerDensity = b => _ => b.Graph.Constant(.5f);
                var lut = VolumetricCloudLightingLutAuthoring.Build(c, "compactLighting", CloudLutMedium, CloudLutSmall, producerDensity);
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                g.EnsureNative(new("compactRayOrigin", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                    [new("uv", ShaderValueType.Float2)], "float3((uv.x-0.5)*6.0,(uv.y-0.5)*3.0,4.0)", [ShaderStage.Compute], ["float32"]));
                var origin = g.Call<ShaderFloat3>("compactRayOrigin", null, ShaderValue.From(g.Input<ShaderFloat2>("uv")));
                var ray = new ShaderVolumeFogRay(origin, g.Constant(-Vector3.UnitZ, ShaderSemantic.WorldDirection),
                    b.Uniform("compactDistance", fault.Length == 0 ? 12f : 0f).Expression);
                var parameters = CloudExpressions(g, CloudLutMedium);
                var sun = b.Uniform("compactSun", fault == "sun-nonunit" ? Vector3.UnitY * 2f : CloudLutMedium.SunDirection).Expression;
                var density = b.Uniform("compactDensity", fault == "density-range" ? 1.2f : .5f).Expression;
                if (fault is "sun-nan" or "density-nan")
                {
                    g.EnsureNative(new("compactFault", fault == "sun-nan" ? ShaderValueType.Float3 : ShaderValueType.Float, ShaderSemantic.None,
                        [], fault == "sun-nan" ? "float3(asfloat(2143289344))" : "asfloat(2143289344)", [ShaderStage.Compute], ["float32"]));
                    if (fault == "sun-nan") sun = g.Call<ShaderFloat3>("compactFault");
                    else density = g.Call<ShaderFloat>("compactFault");
                }
                parameters = parameters with { SunDirection = sun };
                var lighting = lut.Bind(b);
                var cloud = VolumetricCloudShader.Integrate(g, ray, parameters, _ => density, compact, steps: 8,
                    solarTransmission: _ => g.Constant(new Vector3(.7f, .8f, .9f)), worldShadow: _ => g.Constant(.6f),
                    selfTransmission: point => VolumetricCloudLightingLutShader.Transmittance(g, lighting, point,
                        g.Constant(CloudLutMedium.LayerMinimum), g.Constant(CloudLutMedium.LayerMaximum), CloudLutSmall));
                g.EnsureNative(new("compactScatterRecord", ShaderValueType.Float4, ShaderSemantic.None,
                    [new("rgb", ShaderValueType.Float3, ShaderSemantic.LinearColor)], "float4(rgb,1.0)", [ShaderStage.Compute], ["float32"]));
                scattering = c.Resources.StorageBuffer("compactScatter", RenderBufferExtent.Render);
                transmission = c.Resources.StorageBuffer("compactTransmission", RenderBufferExtent.Render);
                c.ComputePair("compactTransport", b.BuildComputePair("compactTransportMain",
                    new("scattering", g.Call<ShaderFloat4>("compactScatterRecord", null, ShaderValue.From(cloud.ScatteringRadiance))),
                    new("transmission", g.Compose(cloud.Transmittance, g.Constant(1f)))),
                    new("scattering", scattering), new("transmission", transmission));
                var result = new RenderShaderBuilder(); var r = result.Graph;
                var sample = r.Sample(result.Buffer("compactScatterResult", scattering), r.Input<ShaderFloat2>("uv"), r.Constant(0f));
                color = c.Color("compactColor", source.Color, result.Build("compactColorMain",
                    r.Compose(VolumeFogShader.LinearRadiance(r, r.Rgb(sample)), r.Constant(1f))));
                return color;
            }
            RenderAuthoringApplyResult Apply(bool compact, string fault = "")
            {
                var result = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    c => Compose(c, compact, fault), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(result, report); return result;
            }
            try
            {
                var legacy = Apply(false);
                Check("cloud-compact-gpu-false-apply", legacy.Applied, string.Join(";", legacy.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                var oldS = session.ReadPipelineTensor(scattering!.ResourceId); var oldT = session.ReadPipelineTensor(transmission!.ResourceId);
                var next = Apply(true);
                Check("cloud-compact-gpu-true-apply", next.Applied, string.Join(";", next.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                var newS = session.ReadPipelineTensor(scattering!.ResourceId); var newT = session.ReadPipelineTensor(transmission!.ResourceId);
                double errorS = oldS.Zip(newS).Max(v => Math.Abs((double)v.First - v.Second));
                double errorT = oldT.Zip(newT).Max(v => Math.Abs((double)v.First - v.Second));
                Check("cloud-compact-gpu-same-external-lut-transport", newS.All(float.IsFinite) && newT.All(float.IsFinite)
                    && errorS <= 2e-6 && errorT <= 2e-6 && newS.Where((_, i) => i % 4 != 3).Any(v => v > .0001f)
                    && newT.Where((_, i) => i % 4 != 3).Any(v => v == 1f),
                    $"Independent false/true owners use the same generated 8x8x8 LUT, density, external atmosphere T and world Shadow: max S={errorS:R}, T={errorT:R}; hit and no-hit rays retained.");
                var accepted = session.Capture(input); byte[] saved = job.SaveCurrent(session); long revision = session.Revision;
                foreach (string fault in new[] { "sun-nan", "sun-nonunit", "density-nan", "density-range" })
                {
                    var bad = Apply(true, fault);
                    Check("cloud-compact-gpu-eager-zero-ray-" + fault, !bad.Applied && session.Revision == revision
                        && bad.Diagnostics.Any(d => d.Code == "COLOR_PASS_NONFINITE_RESULT") && job.SaveCurrent(session).SequenceEqual(saved)
                        && session.Capture(input).ColorRgba.SequenceEqual(accepted.ColorRgba),
                        "The invalid input remains rejected even with zero ray distance; the accepted owned declaration and image are retained: "
                        + string.Join(";", bad.Diagnostics.Select(d => d.Code)));
                }
                _ = session.Draw(input);
                Check("cloud-compact-gpu-normal-transfer-zero", session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "Numeric comparisons and explicit Capture remain separate from normal GPU-only Draw.");
                using var metricsStream = File.Create(Path.Combine(output, "metrics.json"));
                using var metrics = new Utf8JsonWriter(metricsStream, new JsonWriterOptions { Indented = true });
                metrics.WriteStartObject(); metrics.WriteNumber("width", 32); metrics.WriteNumber("height", 24);
                metrics.WriteNumber("maximumScatteringDifference", errorS); metrics.WriteNumber("maximumTransmissionDifference", errorT);
                metrics.WriteNumber("ownedBytes", saved.Length); metrics.WriteEndObject();
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("cloud-compact-gpu-resources-recovered", report.Teardowns.All(r => r.Live == 0 && r.AllocationBytes == 0 && r.Created == r.Destroyed),
                "Every accepted, replaced and rejected GPU owner recovers normally.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }
}
