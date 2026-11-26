using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string RuntimeLoopFixture = """
        float sum(float bound) {
            float result = 0.0;
            for (int step = int(bound); step >= 0; step -= 1) {
                if (step == 3) continue;
                if (step == 1) return result;
                if (step > 0) result += float(step);
            }
            return 0.0;
        }
        void main() {
            float x = 0.0;
            float bound = ceil(vUv.x * 8.0);
            do {
                x += 1.0;
                if (x < 2.0) continue;
                if (x == 3.0 && bound >= 7.0) break;
            } while (x < bound);
            gl_FragColor = vec4(sum(bound), x, engineLoopLimitReached ? 1.0 : 0.0, 1.0);
        }
        """;

    private static ShaderProgram RuntimeLoopProgram(string source, int limit)
    {
        var graph = new ShaderGraphBuilder();
        var compiler = GlslInputs.Pass(graph);
        compiler.RuntimeLoopIterationLimit = limit;
        return graph.Build("runtimeLoop", compiler.CompilePass(source, "runtime-loop.glsl"));
    }

    private static int GlslRuntimeLoopProbe(string engineRoot, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport
        {
            Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!
        };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(RuntimeFeature.IsDynamicCodeSupported
            ? Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll") : report.HostPath));
        try
        {
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            using var cooker = new ShaderDevelopmentCooker(engineRoot, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            var scene = AtmosphereScene(report.BuildHash);
            var program = RuntimeLoopProgram(RuntimeLoopFixture, 4);
            var expected = new float[] { 0, 1, 0, 1, 2, 2, 0, 1, 2, 3, 0, 1, 6, 4, 0, 1,
                0, 4, 1, 1, 0, 4, 1, 1, 0, 3, 1, 1, 0, 3, 1, 1 };
            var slang = ComputeShaderAuthoring.Generate(program);
            Check("runtime-loop-slang", slang.Success && slang.GeneratedSource.Contains("[loop]", StringComparison.Ordinal),
                slang.Diagnostics.FirstOrDefault()?.ToString() ?? "real loop emitted");
            File.WriteAllText(Path.Combine(output, "typed.ir.json"), program.CanonicalJson);
            File.WriteAllText(Path.Combine(output, "typed.slang"), slang.GeneratedSource);
            var cookClock = Stopwatch.StartNew();
            var cooked = cooker.Cook(program, RenderShaderKind.Compute);
            cookClock.Stop();
            File.WriteAllText(Path.Combine(output, "cook-ms.txt"), FormattableString.Invariant($"{cookClock.Elapsed.TotalMilliseconds:F3}\n"));
            using var session = job.CreateSession(paths, settings, effects);
            report.Device = session.DeviceInfo;
            try
            {
                RenderColor Compose(RenderAuthoringComposer composer, ShaderProgram candidate)
                {
                    var forward = composer.Forward("scene", "world", "view");
                    var target = composer.Resources.StorageBuffer("loop", new(8, 1));
                    composer.Compute("run", target, new RenderShaderDefinition(new object(), RenderShaderKind.Compute, candidate,
                        new Dictionary<string, float[]>(), new Dictionary<string, ColorSampleBinding>()));
                    var display = new RenderShaderBuilder();
                    var graph = display.Graph;
                    var sample = graph.Sample(display.Buffer("loop", target, TextureFilter.Nearest), graph.Input<ShaderFloat2>("uv"), graph.Constant(0f));
                    return composer.Color("display", forward.Color, display.Build("displayLoop",
                        graph.Compose(VolumeFogShader.LinearRadiance(graph, graph.Rgb(sample)), graph.Constant(1f))));
                }
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    composer => Compose(composer, program), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(applied, report);
                Check("runtime-loop-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.ToString() ?? "accepted");
                var values = session.ReadPipelineTensor("user-buffer-loop");
                File.WriteAllBytes(Path.Combine(output, "actual.f32"), MemoryMarshal.AsBytes(values.AsSpan()).ToArray());
                Check("runtime-loop-exact", values.SequenceEqual(expected), "32 float32 channels: " + string.Join(",", values));
                var image = session.Capture(scene.ToForwardFrameInput()).ColorRgba;
                var revision = session.Revision;
                var rejection = job.TryApply(session, revision, scene, "world", settings, effects,
                    composer => Compose(composer, RuntimeLoopProgram(RuntimeLoopFixture, 2049)), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(rejection, report);
                Check("runtime-loop-reject-keeps-old", !rejection.Applied && session.Revision == revision
                    && rejection.Diagnostics.Any(diagnostic => diagnostic.Code == "SHADER_GLSL_LOOP_BOUND" && diagnostic.Source is { Line: > 0, Column: > 0 })
                    && values.SequenceEqual(session.ReadPipelineTensor("user-buffer-loop"))
                    && image.SequenceEqual(session.Capture(scene.ToForwardFrameInput()).ColorRgba), rejection.Diagnostics.FirstOrDefault()?.ToString() ?? "missing rejection");
                var saved = job.SaveCurrent(session);
                File.WriteAllBytes(Path.Combine(output, "loop.dpv"), saved);
                using var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer();
                Check("runtime-loop-save", restored.CaptureComposition(scene, "world").ColorRgba.SequenceEqual(image)
                    && restored.ReadPipelineTensor("user-buffer-loop").SequenceEqual(expected), "saved product executes with the same tensor and pixels");
                restored.Dispose(); report.Teardowns.Add(restored.Resources());
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("runtime-loop-reclaim", report.Teardowns.All(resources => resources.Live == 0 && resources.AllocationBytes == 0), "all tracked resources reclaimed");
            report.GpuStatus = "passed";
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        return report.Status == "passed" ? 0 : 1;
    }
}
