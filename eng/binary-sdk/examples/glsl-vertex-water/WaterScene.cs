using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal sealed class WaterScene
{
    internal const int Width = 1920, Height = 1080, WaterCells = 88;
    internal const float FirstTime = 0, SecondTime = 1.15f;
    internal const string ShadowId = "waterSun";
    internal static readonly RenderPipelineSettings Settings = new(Width, Height, Width, Height);
    internal static readonly RenderPipelineSettings PreviewSettings = new(256, 144, 256, 144);

    internal const string VertexSource = """
        uniform float time;
        varying float waveHeight;
        void main() {
            float a = 2.8 * position.x + 1.3 * position.z + 2.0 * time;
            float b = -0.9 * position.x + 4.2 * position.z - 1.4 * time;
            waveHeight = 0.34 * sin(a) + 0.16 * sin(b);
            float dx = 0.952 * cos(a) - 0.144 * cos(b);
            float dz = 0.442 * cos(a) + 0.672 * cos(b);
            objectNormal = normalize(vec3(-dx, 1.0, -dz));
            gl_Position = projectionMatrix * modelViewMatrix * vec4(position + vec3(0.0, waveHeight, 0.0), 1.0);
        }
        """;

    internal const string FragmentSource = """
        varying float waveHeight;
        void main() {
            float crest = clamp(0.5 + waveHeight, 0.0, 1.0);
            gl_FragColor = vec4(mix(vec3(0.01, 0.14, 0.27), vec3(0.15, 0.65, 0.84), crest), 1.0);
        }
        """;

    internal ForwardMesh Terrain { get; } = Grid("terrain", 36, new(5.8f, 4.3f), (x, z) =>
    {
        float a = .8f * x, b = .7f * z, c = 2.2f * z;
        float height = .12f * MathF.Sin(a) * MathF.Cos(b) + .06f * MathF.Sin(c) + .02f * z;
        float dx = .096f * MathF.Cos(a) * MathF.Cos(b);
        float dz = -.084f * MathF.Sin(a) * MathF.Sin(b) + .132f * MathF.Cos(c) + .02f;
        return (height, Vector3.Normalize(new(-dx, 1, -dz)));
    });

    internal ForwardMesh Water { get; } = Grid("water", WaterCells, new(3.15f, 1.85f), (_, _) => (1.05f, Vector3.UnitY));
    internal ForwardCamera Camera { get; } = CreateCamera();

    private static ForwardCamera CreateCamera()
    {
        var eye = new Vector3(7, 7.5f, 9.8f);
        var target = new Vector3(0, .35f, 0);
        var camera = ForwardCamera.Create(eye, target, new(-8, 5.6f, -5), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.66f, (float)Width / Height, .1f, 50);
        projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection };
    }

    private static ForwardMesh Grid(string id, int cells, Vector2 halfExtent, Func<float, float, (float Height, Vector3 Normal)> surface)
    {
        int side = cells + 1;
        var vertices = new ForwardVertex[side * side];
        var indices = new uint[cells * cells * 6];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            var uv = new Vector2((float)x / cells, (float)z / cells);
            var position = (uv * 2 - Vector2.One) * halfExtent;
            var (height, normal) = surface(position.X, position.Y);
            vertices[z * side + x] = new(new(position.X, height, position.Y), normal, uv);
            if (x == cells || z == cells) continue;
            uint a = (uint)(z * side + x), b = a + (uint)side;
            int index = (z * cells + x) * 6;
            indices[index] = a;
            indices[index + 1] = b;
            indices[index + 2] = a + 1;
            indices[index + 3] = a + 1;
            indices[index + 4] = b;
            indices[index + 5] = b + 1;
        }
        return new(id, vertices, indices, Hash(id), "GLSL vertex water example");
    }

    internal RenderAuthoringBuildResult Build(RenderAuthoringJob job, RenderDeviceCapabilities device,
        string vertexSource = VertexSource, string fragmentSource = FragmentSource, float bound = .51f)
    {
        var graph = new ShaderGraphBuilder();
        var vertex = graph.BuildVertex(GlslInputs.Vertex(graph, graph.Uniform<ShaderFloat>("clock"))
            .CompileVertex(vertexSource, bound, "water.vert.glsl"));

        MaterialProgramBinding? terrainBinding = null, waterBinding = null;
        var build = job.Build(composer =>
        {
            var sun = RenderLight.Directional("sun", Camera.DirectionToLight, new(1, .94f, .81f), 2.2f, true);
            var shadow = composer.DirectionalShadow(ShadowId, "world", sun, Camera.LightViewProjection, 1024, .0018f, 1);

            RenderShaderDefinition Lit(RenderShaderBuilder shader, string name, ShaderMaterialSurface surface)
            {
                var map = shader.Shadow("sunDepth", shadow);
                shader.SetLighting(new RenderLighting([sun]));
                return shader.BuildSurface(name, surface with { LightingRadiance = MaterialLighting.Direct(shader.Graph, surface, map) });
            }

            var land = new RenderShaderBuilder(RenderShaderKind.Material);
            var landSurface = land.MaterialSurface() with
            {
                Emission = land.Graph.Constant(new Vector3(.035f, .023f, .013f), ShaderSemantic.LinearColor)
            };
            terrainBinding = composer.Material("terrain", Lit(land, "terrainSurface", landSurface));

            var water = new RenderShaderBuilder(RenderShaderKind.Material);
            var g = water.Graph;
            var waterSurface = water.MaterialSurface();
            var rgba = GlslInputs.Material(g, g.Constant(0f))
                .CompileMaterial(fragmentSource, "water.frag.glsl", vertex);
            var color = g.Add(rgba, g.Constant(Vector4.Zero, ShaderSemantic.LinearColor));
            // A small ambient term keeps the height colors legible in the wave troughs.
            waterSurface = waterSurface with { BaseColor = color, Emission = g.Scale(g.Rgb(color), g.Constant(.16f)) };
            waterBinding = composer.Material("water", Lit(water, "waterSurface", waterSurface), vertex, Clock(FirstTime));
            return composer.Forward("geometry", "world", "view").Color;
        }, RenderTargetProfile.WindowsLight, device);
        if (build.MaterialPrograms is not { } programs) return build;
        var defaults = new Dictionary<string, MaterialProgramBinding>(StringComparer.Ordinal)
        {
            ["terrain"] = terrainBinding!,
            ["water"] = waterBinding!
        };
        return build with { MaterialPrograms = new(programs.Programs, defaults, programs.DeclaredShadows) };
    }

    internal RenderSceneFrame Frame() => new RenderSceneBuilder()
        .AddMesh(Terrain).AddMesh(Water)
        .AddOpaqueMaterial("terrain", new(.65f, .41f, .22f, 1), roughness: .84f)
        .AddOpaqueMaterial("water", Vector4.One, roughness: .3f)
        .AddInstance("terrain", "terrain", "terrain", Matrix4x4.Identity, 1, false)
        .AddInstance("water", "water", "water", Matrix4x4.Identity, 2, true)
        .AddCamera("view", Camera)
        .BuildFrame(new("glsl-vertex-water", new string('0', 64), "waves", Hash("waves"), Hash("wave assets"), 0, 1, 1),
            "view", shadowEnabled: false);

    internal static ForwardFrameInput AtTime(ForwardFrameInput frame, MaterialProgramLibrary materials, float seconds)
    {
        var binding = materials.Defaults["water"].WithUniforms(Clock(seconds));
        return frame with { Scene = frame.Scene with
        {
            Materials = frame.Scene.Materials.Select(m => m.Id == "water" ? m with { ProgramBinding = binding } : m).ToArray()
        }};
    }

    internal static ForwardShaderPaths Paths(string shaders)
    {
        string Shader(string name) => Path.Combine(shaders, name);
        return new(Shader("forward.vert.spv"), Shader("forward.frag.spv"), Shader("shadow.vert.spv"),
            Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
    }

    internal static void Capture(string cookRoot, string shaders, string output)
    {
        NewOutput(output);
        var paths = Paths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(cookRoot, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, PreviewSettings, effects);
        var water = new WaterScene();
        var frame = water.Frame();
        var build = water.Build(job, session.Capabilities);
        if (!build.Succeeded) throw new InvalidOperationException(string.Join("; ", build.Diagnostics.Select(d => d.Code + ": " + d.Message)));
        var plan = build.RequirePlan();
        var applied = session.TryApplyAuthoring(session.Revision, plan, PreviewSettings, effects, frame, "world", build.MaterialPrograms);
        if (!applied.Applied) throw new InvalidOperationException(string.Join("; ", applied.AuthoringDiagnostics.Select(d => d.Code + ": " + d.Message)));

        using var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPackage = session.MaterialPackage, MaterialPrograms = build.MaterialPrograms },
            Settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
        session.Dispose();
        var input = frame.ToForwardFrameInput();
        foreach (var (name, time) in new[] { ("phase-a", FirstTime), ("phase-b", SecondTime) })
        {
            var image = renderer.CapturePipeline(AtTime(input, build.MaterialPrograms!, time));
            Samples.Scene.Png.Write(Path.Combine(output, name + ".png"), image.ColorRgba, image.OutputWidth, image.OutputHeight);
        }
        Console.WriteLine(renderer.DeviceInfo);
        renderer.Dispose();
        var resources = renderer.Resources();
        if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("Renderer resources retained.");
        Console.WriteLine($"live={resources.Live} allocationBytes={resources.AllocationBytes}");
    }

    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static void NewOutput(string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Choose a new output directory.");
        Directory.CreateDirectory(output);
    }

    private static Dictionary<string, float[]> Clock(float seconds) => new(StringComparer.Ordinal) { ["clock"] = [seconds] };
}
