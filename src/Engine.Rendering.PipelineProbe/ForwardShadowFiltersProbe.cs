using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardShadowFiltersProbe(string shaders, string output)
    {
        Directory.CreateDirectory(output);
        string Shader(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
            Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
        using var renderer = ForwardRenderer.CreatePipeline(paths, new(1920, 1080, 1920, 1080),
            new(Shader("effects.comp.spv")), gpuPresentation: true);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube()).AddMesh(ForwardGeometry.Ground());
        var material = scene.CreateOpaqueMaterial("matte", new(.55f, .4f, .24f, 1));
        var camera = ForwardCamera.Create(new(4, 4, 6), new(0, .4f, 0), new(2, 5, 3), Vector3.Zero)
            with { Ambient = .06f, LightIntensity = 0 };
        scene.AddInstance("floor", "ground", material.Id, Matrix4x4.Identity, 1, false);
        scene.AddInstance("box", "cube", material.Id, Matrix4x4.CreateScale(.55f) * Matrix4x4.CreateTranslation(0, .55f, 0), 2, true);
        scene.AddCamera("camera", camera);
        var frame = scene.BuildFrame(Input(new string('a', 64)).Binding, "camera", shadowEnabled: false);
        foreach (var light in new[]
        {
            RenderLight.Point("point", new(-2, 3, 1), Vector3.One, 36, 12),
            RenderLight.Spot("spot", new(-2, 3, 1), Vector3.Normalize(new(2, -3, -1)), Vector3.One, 55, 12, .40f, .70f)
        })
        {
            byte[]? previous = null;
            foreach (var filter in new[] { ForwardLocalShadowFilter.Legacy, ForwardLocalShadowFilter.Pcf, ForwardLocalShadowFilter.PcfSoft })
            {
                var settings = new ForwardLightShadow(MapSize: 128, Radius: 4, Near: .2f, Far: 12) { Filter = filter };
                var lighting = new ForwardSceneLighting(new RenderLighting([light]), null, null,
                    new Dictionary<string, ForwardLightShadow> { [light.Id] = settings });
                var lit = frame.WithLighting(lighting).ToForwardFrameInput();
                PipelineFrameCapture capture = renderer.CapturePipeline(lit);
                for (int sample = 0; sample < 4; sample++) capture = renderer.CapturePipeline(lit);
                if (previous is not null && capture.ColorRgba.SequenceEqual(previous) != (filter == ForwardLocalShadowFilter.PcfSoft))
                    throw new Exception($"Unexpected equality for {light.Id} {filter}");
                previous = capture.ColorRgba;
                var label = light.Id + "-" + filter;
                PngCapture.Write(Path.Combine(output, label + ".png"), capture.ColorRgba, capture.OutputWidth, capture.OutputHeight);
                Console.WriteLine(label + " " + string.Join(", ", capture.PassTimings.Select(t => t.ToString())));
            }
        }
        renderer.Dispose();
        var resources = renderer.Resources();
        Console.WriteLine(resources);
        if (resources.Created != resources.Destroyed || resources.Live != 0 || resources.AllocationBytes != 0)
            throw new Exception("Local shadow GPU resources were not reclaimed");
        return 0;
    }
}
