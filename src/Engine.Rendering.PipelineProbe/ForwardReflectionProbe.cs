using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardReflectionProbe(string root, string shaders, string output)
    {
        Directory.CreateDirectory(output);
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        string Shader(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
            Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"))
        {
            MaterialPackage = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), screenData: true).Package
        };
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube()).AddMesh(ForwardGeometry.Ground());
        var floor = scene.CreateOpaqueMaterial("floor", new(.22f, .24f, .28f, 1), metallic: .25f, roughness: .12f);
        var box = scene.CreateOpaqueMaterial("box", new(.9f, .15f, .02f, 1), roughness: .85f);
        scene.AddInstance("floor", "ground", floor.Id, Matrix4x4.Identity, 1, false);
        scene.AddInstance("box", "cube", box.Id, Matrix4x4.CreateScale(.55f) * Matrix4x4.CreateTranslation(0, .55f, -.5f), 2, false);
        var camera = ForwardCamera.Create(new(0, 2.4f, 4.4f), new(0, .35f, -.5f), new(3, 5, 4), Vector3.Zero);
        scene.AddCamera("view", camera);
        var frame = scene.BuildFrame(Input(new string('a', 64)).Binding, "view", shadowEnabled: false);
        var target = new RenderTargetCompositionBuilder();
        target.Forward("geometry", "scene", "view");
        var reflection = ForwardScreenSpaceReflection.Add(target.Colors, cooker, "reflection", target.Colors.SceneColor,
            new(MaxDistance: 8, Thickness: .23f, Strength: 1, ReflectionOnly: true));
        var plan = target.Compile(reflection, RenderTargetProfile.WindowsLight, RenderLineFacts(),
            [new RenderRequirement("geometry", true, ["forward-v1"])]);
        var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv")) { ColorPipeline = plan };
        using var renderer = ForwardRenderer.CreatePipeline(paths, new(1920, 1080, 1920, 1080), effects, gpuPresentation: true);
        var image = renderer.CapturePipeline(frame.ToForwardFrameInput());
        var pixels = image.ColorRgba.Chunk(4).Count(pixel => pixel[0] > 0 || pixel[1] > 0 || pixel[2] > 0);
        if (pixels == 0) throw new Exception("Reflection-only image is black");
        PngCapture.Write(Path.Combine(output, "reflection-only.png"), image.ColorRgba, image.OutputWidth, image.OutputHeight);
        Console.WriteLine($"reflection nonblack pixels={pixels}");
        foreach (var sample in image.PassTimings) Console.WriteLine(sample);
        renderer.Dispose();
        var resources = renderer.Resources();
        Console.WriteLine(resources);
        if (resources.Created != resources.Destroyed || resources.Live != 0 || resources.AllocationBytes != 0)
            throw new Exception("Reflection GPU resources were not reclaimed");
        return 0;
    }
}
