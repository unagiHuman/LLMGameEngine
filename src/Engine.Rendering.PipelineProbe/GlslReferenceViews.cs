using System.Diagnostics;
using System.Globalization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslReferenceViews(string engineRoot, string shaders, string fixture, string output, string lowering, int width = 512, int height = 288)
    {
        if (Directory.Exists(output) || File.Exists(output) || lowering is not ("runtime" or "unrolled") || width is < 1 or > 1920 || height is < 1 or > 1080) return 2;
        Directory.CreateDirectory(output);
        try
        {
            var source = File.ReadAllText(fixture);
            if (lowering == "unrolled") source = "#define UNROLLED 1\n" + source;
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var settings = new RenderPipelineSettings(320, 180, 320, 180);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            using var cooker = new ShaderDevelopmentCooker(engineRoot, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            var scene = AtmosphereScene(Hash(File.ReadAllBytes(fixture)));
            using var session = job.CreateSession(paths, settings, effects);
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
            var compiler = GlslInputs.Pass(graph);
            compiler.ForceUnrollForTest = lowering == "unrolled";
            compiler.RuntimeLoopIterationLimit = 64;
            compiler.Bind("viewIndex", graph.Uniform<ShaderFloat>("viewIndex"));
            var program = graph.Build("referenceViews", compiler.CompilePass(source, Path.GetFileName(fixture)));
            var clock = Stopwatch.StartNew();
            var cooked = cooker.Cook(program, RenderShaderKind.Compute);
            clock.Stop();
            int binaryBytes = cooked.Package.ExportFiles()["post.comp.spv"].Length;
            var table = new List<string> { "view,frame,gpuMilliseconds" };
            File.WriteAllText(Path.Combine(output, "device.txt"), session.DeviceInfo.ToString());
            File.WriteAllText(Path.Combine(output, "ir.json"), program.CanonicalJson);
            File.WriteAllText(Path.Combine(output, "cook.txt"), FormattableString.Invariant($"{clock.Elapsed.TotalMilliseconds:F3} ms\n{binaryBytes} bytes\n{program.UsesGlslRuntimeControl}\n{cooked.Package.Manifest.BinarySha256}\n"));
            for (int view = 0; view < 4; view++)
            {
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, composer =>
                {
                    if (width > 512 || height > 512) composer.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes: 512L << 20, inputBytes: 64L << 20));
                    var target = composer.Resources.GlslTarget("reference", width, height);
                    composer.Resources.Compute("reference", cooked.Package, target, new Dictionary<string, float[]> { ["viewIndex"] = [view] });
                    return composer.Forward("forward", "world", "view").Color;
                }, RenderTargetProfile.WindowsLight);
                if (!applied.Applied) throw new InvalidOperationException(string.Join("\n", applied.Diagnostics));
                for (int frame = 0; frame < 9; frame++)
                {
                    var capture = frame == 0 ? applied.Application?.Frame ?? throw new InvalidOperationException("Missing initial frame.")
                        : session.Capture(scene.ToForwardFrameInput());
                    var time = capture.PassTimings.Single(timing => timing.PassId == "user-reference").GpuMilliseconds;
                    if (time is null) throw new InvalidOperationException("No GPU timestamp.");
                    table.Add(string.Create(CultureInfo.InvariantCulture, $"{view},{frame},{time.Value:F6}"));
                }
                var pixels = session.ReadPipelineTensor("user-buffer-reference");
                if (pixels.Length != width * height * 4 || pixels.Any(pixel => !float.IsFinite(pixel)))
                    throw new InvalidOperationException("Invalid readback.");
                byte[] rgba = pixels.Select(pixel => (byte)Math.Clamp(MathF.Round(pixel * 255f), 0f, 255f)).ToArray();
                File.WriteAllBytes(Path.Combine(output, $"view-{view}.rgba"), rgba);
                PngCapture.Write(Path.Combine(output, $"view-{view}.png"), rgba, width, height);
            }
            File.WriteAllLines(Path.Combine(output, "timings.csv"), table);
            session.Dispose();
            var resources = session.Resources();
            File.WriteAllText(Path.Combine(output, "resources.txt"), resources.ToString());
            return resources.Live == 0 && resources.AllocationBytes == 0 ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
