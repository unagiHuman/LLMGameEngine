using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardCookieMaterialsProbe(string root, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        const int width = 1920, height = 1080;
        var builder = new RenderShaderBuilder(RenderShaderKind.Material);
        var graph = builder.Graph;
        var glsl = GlslInputs.Material(graph, graph.Constant(0f)).CompileLitMaterial("""
            void main() { materialBaseColor = vec3(.55,.4,.24); materialRoughness = .56; }
            """);
        var definitions = new Dictionary<string, RenderShaderDefinition>
        {
            ["glsl"] = builder.BuildSurface("glslCookie", glsl),
            ["classic"] = ForwardClassicMaterials.Lambert("classicCookie", new(.55f, .40f, .24f))
        };
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var programs = definitions.ToDictionary(entry => entry.Key,
            entry => cooker.CookMaterial(entry.Value.Program, default, sceneLighting: true, localShadows: true).Package);
        var paths = TranslucentPaths(shaders) with
        {
            MaterialPackage = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package,
            MaterialPrograms = new MaterialProgramLibrary(programs)
        };
        using var renderer = ForwardRenderer.CreatePipeline(paths, new(width, height, width, height),
            new(Path.Combine(shaders, "effects.comp.spv")), gpuPresentation: true);
        var light = RenderLight.Spot("lamp", new(-1.2f, 4, 2), Vector3.Normalize(new(1.2f, -4, -2)), Vector3.One, 70, 15, .48f, .7f);
        var lights = new RenderLighting([light]);
        var shadow = new Dictionary<string, ForwardLightShadow>
        {
            [light.Id] = new(128, NormalBias: .009f, Radius: 3, Near: .2f, Far: 15) { Filter = ForwardLocalShadowFilter.Pcf }
        };
        var cookie = new Dictionary<string, Texture2DAsset>
        {
            [light.Id] = new(3, 1, [255,255,255,255,0,0,0,255,255,255,255,255], filter: TextureFilter.Linear)
        };
        var camera = ForwardCamera.Create(new(3, 4, 6), Vector3.Zero, new(1, 5, 2), Vector3.Zero)
            with { LightIntensity = 0, Ambient = .10f };
        var projectedLighting = new ForwardSceneLighting(lights, null, null, shadow, cookie);
        try
        {
            _ = new ForwardSceneLighting(lights, null, null,
                new Dictionary<string, ForwardLightShadow> { [light.Id] = shadow[light.Id] with { Filter = ForwardLocalShadowFilter.Variance } });
            throw new InvalidOperationException("Unsupported variance shadow was accepted.");
        }
        catch (RenderContractException error) when (error.Code == "FORWARD_LOCAL_SHADOW_VSM_UNSUPPORTED")
        { Console.WriteLine(error.Code); }
        foreach (var (id, definition) in definitions)
        {
            var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground()).AddMesh(ForwardGeometry.Cube());
            scene.AddMaterial(new ForwardMaterial("receiver", Vector4.One, 0, .56f, [255,255,255,255], new string('a', 64), "CookieProbe")
            { ProgramBinding = definition.MaterialBinding(id) });
            scene.AddInstance("floor", "ground", "receiver", Matrix4x4.Identity, 1, false);
            scene.AddInstance("box", "cube", "receiver", Matrix4x4.CreateScale(.45f) * Matrix4x4.CreateTranslation(0, .45f, 0), 2, true);
            scene.AddCamera("view", camera);
            var frame = scene.BuildFrame(Input(new string('a', 64)).Binding, "view", shadowEnabled: false);
            var check = RenderSceneDocument.Check(frame.WithLighting(projectedLighting).ToForwardFrameInput().Scene,
                "webgpu", "render-authoring-webgpu-v1");
            var codes = check.Diagnostics.Select(diagnostic => diagnostic.Code).ToHashSet(StringComparer.Ordinal);
            if (!codes.Contains("TARGET_WEBGPU_SPOT_COOKIE_UNSUPPORTED") || !codes.Contains("TARGET_WEBGPU_LOCAL_SHADOW_FILTER_UNSUPPORTED"))
                throw new InvalidOperationException("WebGPU did not diagnose the spot cookie and PCF filter.");
            byte[] Capture(string name, ForwardSceneLighting lighting)
            {
                var capture = renderer.CapturePipeline(frame.WithLighting(lighting).ToForwardFrameInput());
                PngCapture.Write(Path.Combine(output, id + "-" + name + ".png"), capture.ColorRgba, width, height);
                return capture.ColorRgba;
            }
            var unmasked = Capture("shadow", new(lights, null, null, shadow));
            var projected = Capture("cookie", projectedLighting);
            if (unmasked.SequenceEqual(projected))
                throw new InvalidOperationException($"{id} ignored the cookie with shadows enabled.");
            Console.WriteLine($"{id}: cookie changed the lit image while the spot shadow was active");
        }
        renderer.Dispose();
        var resources = renderer.Resources();
        Console.WriteLine(resources);
        A2Reclaimed(resources);
        return 0;
    }
}
