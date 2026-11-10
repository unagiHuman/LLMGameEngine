using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

static class Gpu
{
    static void Check(bool yes, string name) { if (!yes) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static double Oracle(double value)
    {
        double x = Math.Max(0, value);
        double a = Math.Clamp(x * (2.51 * x + .03) / (x * (2.43 * x + .59) + .14), 0, 1);
        return a <= .0031308 ? 12.92 * a : 1.055 * Math.Pow(a, 1 / 2.4) - .055;
    }
    public static void Run(string root, string shaders, string output)
    {
        Directory.CreateDirectory(output);
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(160, 104, 160, 104);
        const string state = "tonemap-probe";
        var binding = new ForwardBinding("tonemap", new string('a', 64), state, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))), new string('b', 64), 0, 1, 1);
        ForwardFrameInput Scene(ForwardCamera camera) => new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("plane", 0)).AddOpaqueMaterial("paint", new(.7f, .4f, .2f, 1), .3f, .5f)
            .AddInstance("fixture/plane", "plane", "paint", Matrix4x4.CreateScale(1.4f, 1.4f, 1) * Matrix4x4.CreateTranslation(0, 0, .25f), 101, false)
            .AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false).ToForwardFrameInput();
        var scene = Scene(ForwardCamera.Patch);
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        RenderAuthoringPlan Make(ToneMapOperator? op) { var b = new RenderAuthoringBuilder(); return b.Build(op is null ? b.ToneMap("tone", b.SceneColor) : b.ToneMap("tone", b.SceneColor, op.Value)); }
        var before = job.Build(Make(null)).RequirePlan();
        var explicitReinhard = job.Build(Make(ToneMapOperator.Reinhard)).RequirePlan();
        var authored = Make(ToneMapOperator.AcesFilmic);
        var acesOriginal = job.Build(authored).RequirePlan();
        var aces = job.Build(RenderAuthoringPlanJson.Parse(authored.CanonicalJson)).RequirePlan();
        byte[] oldPixels;
        using (var legacy = new ForwardRenderer(paths, settings, effects with { ColorPipeline = before }))
        { oldPixels = legacy.CapturePipeline(scene).ColorRgba; }
        using (var same = new ForwardRenderer(paths, settings, effects with { ColorPipeline = explicitReinhard }))
        { Check(oldPixels.SequenceEqual(same.CapturePipeline(scene).ColorRgba), "explicit-reinhard-pixels"); }
        using var session = new PipelineDevelopmentSession(paths, settings, effects with { ColorPipeline = aces });
        var frame = session.Capture(scene);
        using (var initial = new ForwardRenderer(paths, settings, effects with { ColorPipeline = acesOriginal }))
        { Check(frame.ColorRgba.SequenceEqual(initial.CapturePipeline(scene).ColorRgba), "aces-save-load-gpu-pixels"); }
        File.WriteAllBytes(Path.Combine(output, "aces.rgba"), frame.ColorRgba);
        File.WriteAllBytes(Path.Combine(output, "reinhard.rgba"), oldPixels);
        var input = session.ReadPipelineTensor("extracted");
        var mapped = session.ReadPipelineTensor("user-color-tone");
        double maxError = 0;
        for (int i = 0; i < input.Length; i++) if (i % 4 != 3) maxError = Math.Max(maxError, Math.Abs(mapped[i] - Oracle(input[i])));
        Console.WriteLine("maximum oracle error=" + maxError);
        Check(maxError < .00003, "gpu-aces-independent-srgb-oracle");
        ForwardFrameInput RichScene(ForwardCamera camera) => new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Ground("ground")).AddMesh(ForwardGeometry.Cube("cube")).AddMesh(ForwardGeometry.Sphere("sphere"))
            .AddOpaqueMaterial("sand", new(.6f, .48f, .32f, 1), 0, .7f)
            .AddOpaqueMaterial("blue", new(.08f, .3f, .65f, 1), .1f, .3f)
            .AddOpaqueMaterial("red", new(.8f, .15f, .05f, 1), 0, .55f)
            .AddInstance("ground", "ground", "sand", Matrix4x4.Identity, 101, false)
            .AddInstance("cube", "cube", "blue", Matrix4x4.CreateTranslation(-.65f, .5f, 0), 102, false)
            .AddInstance("sphere", "sphere", "red", Matrix4x4.CreateTranslation(.65f, .5f, 0), 103, false)
            .AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false).ToForwardFrameInput();
        foreach (var (name, eye) in new[] { ("near", new Vector3(0, 2.2f, 4.5f)), ("move1", new Vector3(.15f, 2.2f, 4.5f)), ("move2", new Vector3(.3f, 2.2f, 4.5f)), ("far", new Vector3(0, 4, 9)) })
        {
            var camera = ForwardCamera.Create(eye, new(0, .4f, 0), new(3, 5, 4), Vector3.Zero);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var capture = session.Capture(RichScene(camera)); timer.Stop();
            Console.WriteLine($"capture {name}: wall {timer.Elapsed.TotalMilliseconds:F3} ms; native peak {session.Resources().PeakAllocationBytes} bytes");
            foreach (var timing in capture.PassTimings) Console.WriteLine($"  pass {timing.PassId}: gpu-ms={timing.GpuMilliseconds?.ToString("F4") ?? "unavailable"}; cpu-record-ms={timing.CpuRecordMilliseconds:F4}");
            File.WriteAllBytes(Path.Combine(output, name + ".rgba"), capture.ColorRgba);
        }
        long revision = session.Revision;
        try { Make((ToneMapOperator)99); throw new Exception("unknown accepted"); }
        catch (RenderContractException e) { Check(e.Code == "TONEMAP_OPERATOR_UNSUPPORTED" && session.Revision == revision && frame.ColorRgba.SequenceEqual(session.Capture(scene).ColorRgba), "rejected-keeps-gpu-owner"); }
        ProfileGpu.Run(job, paths, effects, settings, scene, oldPixels, session.Capabilities, output, RichScene);
        session.Dispose();
        Check(session.Resources() is { Live: 0, AllocationBytes: 0 }, "gpu-teardown");
    }
}
