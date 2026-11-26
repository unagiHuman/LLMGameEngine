using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardMaterialShowcaseProbe(string root, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        const int width = 1920, height = 1080;
        var tint = new Vector3(.52f, .29f, .12f);
        var gradient = new Texture2DAsset(3, 1, [32, 0, 0, 255, 138, 0, 0, 255, 255, 0, 0, 255], TextureColorSpace.Data);
        var fog = new ForwardDepthFogSettings(new(.12f, .24f, .38f), ForwardDepthFogMode.ExponentialSquared, Density: .115f);
        var presets = new Dictionary<string, RenderShaderDefinition>(StringComparer.Ordinal)
        {
            ["basic"] = ForwardUnlitMaterials.Basic("basic", tint),
            ["lambert"] = ForwardClassicMaterials.Lambert("lambert", tint),
            ["phong"] = ForwardClassicMaterials.Phong("phong", tint, new Vector3(Linear(153)), 36),
            ["toon"] = ForwardClassicMaterials.Toon("toon", tint, gradient),
            ["normal"] = ForwardUnlitMaterials.Normal("normal"),
            ["depth"] = ForwardUnlitMaterials.Depth("depth"),
            ["matcap"] = ForwardUnlitMaterials.Matcap("matcap", tint),
            ["flat"] = ForwardUnlitMaterials.Normal("flat", flatShading: true),
            ["wire"] = ForwardUnlitMaterials.Basic("wire", tint),
            ["figure"] = ForwardClassicMaterials.Toon("figure", new(.60f, .23f, .09f), gradient, fog: fog),
            ["terrain"] = ForwardClassicMaterials.Toon("terrain", new(.28f, .42f, .28f), gradient, fog: fog)
        };
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var programs = presets.ToDictionary(item => item.Key,
            item => cooker.CookMaterial(item.Value.Program, default, sceneLighting: true).Package);
        var paths = TranslucentPaths(shaders) with
        {
            MaterialPackage = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package,
            MaterialPrograms = new MaterialProgramLibrary(programs, null, null, new RenderBudgetPolicy(512L * 1024 * 1024))
        };
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var renderer = ForwardRenderer.CreatePipeline(paths, new(width, height, width, height), effects, gpuPresentation: true);
        var lighting = new ForwardSceneLighting(new RenderLighting([RenderLight.Directional("key", Vector3.Normalize(new(-3, 5, 4)), Vector3.One, 2.25f)]),
            new RenderHemisphereLight(new(Linear(194), Linear(219), 1), new(Linear(163), Linear(101), Linear(65)), .75f));
        ForwardCamera Camera(Vector3 eye, Vector3 aim)
        {
            var camera = ForwardCamera.Create(eye, aim, new(-3, 5, 4), Vector3.Zero);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
            projection.M22 = -projection.M22;
            return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * projection, LightIntensity = 0, Ambient = .10f };
        }
        RenderSceneBuilder Scene(params string[] ids)
        {
            var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Sphere()).AddMesh(ForwardGeometry.Cube()).AddMesh(ShowcaseTorus());
            foreach (string id in ids)
                scene.AddMaterial(new ForwardMaterial(id, Vector4.One, 0, .5f, [255, 255, 255, 255],
                    new string('a', 64), "ForwardMaterialShowcaseProbe")
                {
                    ProgramBinding = presets[id].MaterialBinding(id),
                    RasterState = new() { Wireframe = id == "wire" }
                });
            return scene;
        }
        uint objectId = 0;
        void Mesh(RenderSceneBuilder scene, string mesh, string material, Vector3 size, Vector3 position, float roll = 0)
        {
            var world = Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationZ(roll) * Matrix4x4.CreateTranslation(position);
            scene.AddInstance("object" + ++objectId, mesh, material, world, objectId, false);
        }
        void Capture(string name, RenderSceneBuilder scene, ForwardCamera wide, ForwardCamera near)
        {
            scene.AddCamera("view", wide);
            var frame = scene.BuildFrame(Input(new string('a', 64)).Binding, "view", shadowEnabled: false).WithLighting(lighting);
            var capture = renderer.CapturePipeline(frame.ToForwardFrameInput());
            PngCapture.Write(Path.Combine(output, name + "-wide.png"), capture.ColorRgba, width, height);
            var nearInput = frame.WithCamera(near).ToForwardFrameInput();
            for (int sample = 0; sample < 5; sample++) capture = renderer.CapturePipeline(nearInput);
            PngCapture.Write(Path.Combine(output, name + "-near.png"), capture.ColorRgba, width, height);
            Console.WriteLine($"{name} forward gpu-ms={capture.PassTimings.Single(pass => pass.PassId == "forward-pass").GpuMilliseconds}");
        }

        string[] names = ["basic", "lambert", "phong", "toon", "normal", "depth", "matcap"];
        var gallery = Scene([.. names, "flat", "wire"]);
        for (int column = 0; column < names.Length; column++)
        {
            float x = (column - 3) * 1.43f;
            Mesh(gallery, "sphere", names[column], new(.48f), new(x, 2.06f, 0));
            Mesh(gallery, "torus", names[column], Vector3.One, new(x, 1.14f, 0));
            Mesh(gallery, "cube", names[column], new(.37f), new(x, .26f, 0));
        }
        Mesh(gallery, "sphere", "flat", new(.34f), new(-.64f, -.55f, 0));
        Mesh(gallery, "sphere", "wire", new(.34f), new(.64f, -.55f, 0));
        Capture("materials", gallery, Camera(new(0, 4.4f, 10.5f), new(0, 1.15f, 0)), Camera(new(.6f, 2, 5.8f), new(0, 1, 0)));

        var landscape = Scene("figure", "terrain");
        Mesh(landscape, "cube", "terrain", new(6.5f, .06f, 9), new(0, -.06f, -5));
        foreach (var (x, z) in new[] { (0f, -.5f), (-1.8f, -3.5f), (2.1f, -6.9f) })
        {
            Mesh(landscape, "sphere", "figure", new(.24f), new(x, 1.61f, z));
            Mesh(landscape, "cube", "figure", new(.215f, .27f, .135f), new(x, 1.14f, z));
            foreach (float side in new[] { -1f, 1f })
            {
                Mesh(landscape, "cube", "figure", new(.08f, .44f, .11f), new(x + side * .14f, .44f, z));
                Mesh(landscape, "cube", "figure", new(.075f, .28f, .095f), new(x + side * .31f, 1.08f, z), side * .20f);
            }
        }
        foreach (var (x, z, h) in new[] { (-3f, -1f, 1f), (3f, -3f, 1.8f), (-3.5f, -7f, 2f), (1f, -12f, 2.8f) })
            Mesh(landscape, "cube", "terrain", new(.425f, h * .5f, .475f), new(x, h * .5f, z));
        Capture("toon", landscape, Camera(new(4, 3.6f, 9), new(0, 1, -.8f)), Camera(new(.8f, 1.9f, 4), new(0, 1, -.6f)));
        renderer.Dispose();
        var resources = renderer.Resources();
        Console.WriteLine(resources);
        A2Reclaimed(resources);
        return 0;
    }

    private static float Linear(int channel)
    {
        float srgb = channel / 255f;
        return srgb <= .04045f ? srgb / 12.92f : MathF.Pow((srgb + .055f) / 1.055f, 2.4f);
    }

    private static ForwardMesh ShowcaseTorus()
    {
        const int radial = 9, tubular = 16;
        var vertices = new List<ForwardVertex>();
        var indices = new List<uint>();
        for (int j = 0; j <= radial; j++)
        for (int i = 0; i <= tubular; i++)
        {
            float u = i * MathF.Tau / tubular, v = j * MathF.Tau / radial;
            float x = MathF.Cos(u), y = MathF.Sin(u), ring = .32f + .14f * MathF.Cos(v);
            vertices.Add(new(new(ring * x, ring * y, .14f * MathF.Sin(v)),
                new(x * MathF.Cos(v), y * MathF.Cos(v), MathF.Sin(v)), new((float)i / tubular, (float)j / radial)));
            if (i == 0 || j == 0) continue;
            uint current = (uint)(j * (tubular + 1) + i), previous = current - tubular - 1;
            indices.AddRange([current - 1, previous - 1, current, previous - 1, previous, current]);
        }
        return new("torus", vertices.ToArray(), indices.ToArray(), new string('a', 64), "ForwardMaterialShowcaseProbe");
    }
}
