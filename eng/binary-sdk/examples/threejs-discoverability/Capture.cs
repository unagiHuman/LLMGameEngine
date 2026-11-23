using System.Numerics;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

sealed partial class ThreeJsExamples(string sdk, string output) : IDisposable
{
    private readonly ShaderDevelopmentCooker cooker = new(
        Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
    private static readonly RenderPipelineSettings Size = new(320, 320, 320, 320);
    private string Shader(string name) => Path.Combine(sdk, "shaders", name);
    private string Model(string template, string filename) => Path.Combine(sdk, "templates", template, "Content", filename);
    private ForwardShaderPaths Paths() => new(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
        Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"),
        Shader("forward.frag.spv.reflection.json"));
    private RenderPipelineShaderPaths Effects() => new(Shader("effects.comp.spv"));
    private static ForwardCamera Camera(Vector3 eye, Vector3 target, float ambient = .35f)
        => ForwardCamera.Create(eye, target, new(3, 6, 4), Vector3.Zero) with { Ambient = ambient };
    private static RenderSceneFrame Frame(RenderSceneBuilder scene)
        => scene.BuildFrame(new("threejs-example", new string('0', 64), "capture",
            GameFormat.Hash("capture"), GameFormat.Hash("threejs-example-assets"), 0, 1, 1),
            "view", shadowEnabled: false);
    private static RenderColor Forward(RenderAuthoringComposer c) => c.Forward("geometry", "world", "view").Color;

    private PipelineFrameCapture Capture(string name, RenderSceneFrame scene,
        Func<RenderAuthoringComposer, RenderColor>? compose = null, ForwardScene? replacement = null,
        RenderTargetProfile? profile = null)
    {
        var job = new RenderAuthoringJob(cooker);
        var effects = Effects();
        using var session = job.CreateSession(Paths(), Size, effects);
        Apply(job, session, scene, compose ?? Forward, Size, effects, profile);
        var input = scene.ToForwardFrameInput();
        var capture = session.Capture(replacement is null ? input : input with { Scene = replacement });
        Save(name, capture);
        session.Dispose();
        Released(session.Resources());
        return capture;
    }

    private static void Apply(RenderAuthoringJob job, PipelineDevelopmentSession session, RenderSceneFrame scene,
        Func<RenderAuthoringComposer, RenderColor> compose, RenderPipelineSettings size, RenderPipelineShaderPaths effects,
        RenderTargetProfile? profile = null)
    {
        var candidate = job.TryApply(session, session.Revision, scene, "world", size, effects, compose,
            profile ?? RenderTargetProfile.WindowsLight);
        if (!candidate.Applied)
            throw new InvalidOperationException(string.Join(Environment.NewLine,
                candidate.Diagnostics.Select(d => d.Code + ": " + d.Message)));
    }

    private void Save(string name, PipelineFrameCapture capture)
    {
        int width = capture.OutputWidth, height = capture.OutputHeight;
        using var file = File.Create(Path.Combine(output, name + ".ppm"));
        file.Write(Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
        var rgb = new byte[width * height * 3];
        for (int i = 0; i < width * height; i++)
            capture.ColorRgba.AsSpan(i * 4, 3).CopyTo(rgb.AsSpan(i * 3, 3));
        if (Enumerable.Range(1, width * height - 1).All(i => rgb.AsSpan(i * 3, 3).SequenceEqual(rgb.AsSpan(0, 3))))
            throw new InvalidOperationException($"Uniform capture: {name}");
        file.Write(rgb);
        Console.WriteLine($"{name}: {capture.RenderWidth}x{capture.RenderHeight} -> {width}x{height}");
    }

    private static void Released(ForwardNativeResources resources)
    {
        if (resources.Live != 0 || resources.AllocationBytes != 0)
            throw new InvalidOperationException("Renderer resources retained.");
    }

    public void Dispose() => cooker.Dispose();
}
