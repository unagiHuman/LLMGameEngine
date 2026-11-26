using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardMaterialPresetsProbe(string root, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        const int width = 1920, height = 1080;
        var extent = new RenderPipelineSettings(width, height, width, height);
        var settings = new ForwardDepthFogSettings(new(.12f, .24f, .38f), Near: 5, Far: 12);
        var color = new Vector3(.52f, .29f, .12f);
        (string Id, RenderShaderDefinition Material, bool Wireframe)[] materials =
        [
            ("basic", ForwardUnlitMaterials.Basic("basic", color), false),
            ("fog", ForwardUnlitMaterials.Basic("fog", color, fog: settings), false),
            ("normal", ForwardUnlitMaterials.Normal("normal"), false),
            ("flat", ForwardUnlitMaterials.Normal("flat", flatShading: true), false),
            ("depth", ForwardUnlitMaterials.Depth("depth"), false),
            ("matcap", ForwardUnlitMaterials.Matcap("matcap", color), false),
            ("wire", ForwardUnlitMaterials.Basic("wire", color), true)
        ];
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Sphere()).AddMesh(ForwardGeometry.Cube());
        for (int index = 0; index < materials.Length; index++)
        {
            var (id, definition, wireframe) = materials[index];
            scene.AddMaterial(new ForwardMaterial(id, Vector4.One, 0, .5f, [255, 255, 255, 255], new string('a', 64), "ForwardMaterialPresetsProbe")
            {
                ProgramBinding = definition.MaterialBinding(id),
                RasterState = new() { Wireframe = wireframe }
            });
            var transform = Matrix4x4.CreateScale(.54f) * Matrix4x4.CreateTranslation((index - 3) * 1.42f, .7f, 0);
            scene.AddInstance(id, index == 4 ? "cube" : "sphere", id, transform, (uint)(index + 1), false);
        }
        ForwardCamera Camera(Vector3 eye, Vector3 aim)
        {
            var camera = ForwardCamera.Create(eye, aim, new(2, 4, 3), Vector3.Zero);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
            projection.M22 = -projection.M22;
            return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * projection, LightIntensity = 0, Ambient = 0 };
        }
        scene.AddCamera("view", Camera(new(0, 3, 9), new(0, .7f, 0)));
        var frame = scene.BuildFrame(Input(new string('a', 64)).Binding, "view", shadowEnabled: false);
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var programs = materials.ToDictionary(item => item.Id, item => cooker.CookMaterial(item.Material.Program).Package);
        var paths = TranslucentPaths(shaders) with
        {
            MaterialPackage = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package,
            MaterialPrograms = new MaterialProgramLibrary(programs)
        };
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var renderer = ForwardRenderer.CreatePipeline(paths, extent, effects, gpuPresentation: true);
        var wide = renderer.CapturePipeline(frame.ToForwardFrameInput());
        PngCapture.Write(Path.Combine(output, "materials-wide.png"), wide.ColorRgba, width, height);
        var nearInput = frame.WithCamera(Camera(new(.3f, 1.6f, 4), new(0, .7f, 0))).ToForwardFrameInput();
        var near = renderer.CapturePipeline(nearInput);
        for (int sample = 0; sample < 4; sample++) near = renderer.CapturePipeline(nearInput);
        PngCapture.Write(Path.Combine(output, "materials-near.png"), near.ColorRgba, width, height);
        foreach (var timing in near.PassTimings) Console.WriteLine(timing);
        renderer.Dispose();
        var resources = renderer.Resources();
        Console.WriteLine(resources);
        A2Reclaimed(resources);
        return 0;
    }
}
