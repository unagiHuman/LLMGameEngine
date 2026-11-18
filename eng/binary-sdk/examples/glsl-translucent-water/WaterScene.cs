using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal sealed class WaterScene
{
    internal const int Width = 1920, Height = 1080;
    internal const float FirstTime = 0, SecondTime = 1.15f, WaveBound = .051f;
    internal const string ShadowId = "poolSun";
    internal static readonly RenderPipelineSettings Settings = new(Width, Height, Width, Height);
    internal static readonly RenderPipelineSettings PreviewSettings = new(256, 144, 256, 144);

    internal const string VertexSource = """
        uniform float time;
        void main() {
            float a = 3.0 * position.x + 1.5 * position.z + 2.0 * time;
            float b = -1.2 * position.x + 3.8 * position.z - 1.4 * time;
            float height = 0.032 * sin(a) + 0.018 * sin(b);
            float dx = 0.096 * cos(a) - 0.0216 * cos(b);
            float dz = 0.048 * cos(a) + 0.0684 * cos(b);
            objectNormal = normalize(vec3(-dx, 1.0, -dz));
            transformed = position + vec3(0.0, height, 0.0);
        }
        """;

    internal const string FragmentSource = """
        uniform sampler2D opaqueColor;
        uniform sampler2D opaqueViewDepth;
        void main() {
            float shallow = max(0.0, texture2D(opaqueViewDepth, vScreenUv).r - vViewDepth);
            vec2 offset = vec2(vNormal.x, -vNormal.z) * 0.17 * smoothstep(0.0, 0.36, shallow);
            vec2 uv = vScreenUv + offset;
            float thickness = texture2D(opaqueViewDepth, uv).r - vViewDepth;
            if (thickness < 0.0) {
                uv = vScreenUv;
                thickness = shallow;
            }
            vec3 transmitted = texture2D(opaqueColor, uv).rgb;
            vec3 transmission = exp(-thickness * vec3(0.64, 0.25, 0.16));
            vec3 color = mix(vec3(0.008, 0.070, 0.090), transmitted, transmission);
            float alpha = 0.95 * smoothstep(0.0, 0.48, shallow);
            gl_FragColor = vec4(color, alpha);
        }
        """;

    private static readonly ForwardCamera Camera = CreateCamera();
    private static readonly ForwardMesh Terrain = Grid("basin", 64, new(5.3f, 3.75f), TerrainSurface);
    private static readonly ForwardMesh Water = Grid("water", 88, new(4.62f, 3.02f), (_, _) => (0, Vector3.UnitY));

    private static (float Height, Vector3 Normal) TerrainSurface(float x, float z)
    {
        float radiusSquared = x * x / (4.37f * 4.37f) + z * z / (2.78f * 2.78f);
        float height = -1.48f + 1.48f * radiusSquared;
        float slope = 1;
        if (height > 0)
        {
            // Round the bank into a low shelf outside the waterline.
            slope = MathF.Exp(-height * 2.4f);
            height = (1 - slope) / 2.4f;
        }
        float ripple = .035f * MathF.Sin(2.4f * x) * MathF.Sin(3.2f * z);
        float dx = slope * 2.96f * x / (4.37f * 4.37f) + .084f * MathF.Cos(2.4f * x) * MathF.Sin(3.2f * z);
        float dz = slope * 2.96f * z / (2.78f * 2.78f) + .112f * MathF.Sin(2.4f * x) * MathF.Cos(3.2f * z);
        return (height + ripple, Vector3.Normalize(new(-dx, 1, -dz)));
    }

    private static ForwardCamera CreateCamera()
    {
        var eye = new Vector3(3.6f, 5.0f, 7.6f);
        var target = new Vector3(0, -.26f, 0);
        var camera = ForwardCamera.Create(eye, target, new(-6, 7, -4), Vector3.Zero);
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
        return new(id, vertices, indices, Hash(id), "GLSL translucent water example");
    }

    internal static RenderAuthoringBuildResult Build(RenderAuthoringJob job, RenderDeviceCapabilities device,
        string vertexSource = VertexSource, string fragmentSource = FragmentSource, float bound = WaveBound)
    {
        var graph = new ShaderGraphBuilder();
        var vertex = graph.BuildVertex(GlslInputs.Vertex(graph, graph.Uniform<ShaderFloat>("clock"))
            .CompileVertex(vertexSource, bound, "water.vert.glsl"));

        var defaults = new Dictionary<string, MaterialProgramBinding>(StringComparer.Ordinal);
        var build = job.Build(composer =>
        {
            var sun = RenderLight.Directional("sun", Camera.DirectionToLight, new(1, .94f, .84f), 2.35f, true);
            var shadow = composer.DirectionalShadow(ShadowId, "world", sun, Camera.LightViewProjection, 1024, .0018f, 1);

            // The same lit surface reads the base color of the terrain and of each marker.
            var land = new RenderShaderBuilder(RenderShaderKind.Material);
            var surface = land.MaterialSurface();
            var map = land.Shadow("sunDepth", shadow);
            land.SetLighting(new RenderLighting([sun]));
            surface = surface with
            {
                Emission = land.Graph.Scale(land.Graph.Rgb(surface.BaseColor), land.Graph.Constant(.22f)),
                LightingRadiance = MaterialLighting.Direct(land.Graph, surface, map)
            };
            var lit = composer.Material("basin", land.BuildSurface("basinSurface", surface));
            foreach (string id in new[] { "basin", "coral", "yellow", "ivory", "blue" })
                defaults.Add(id, lit);

            var water = new RenderShaderBuilder(RenderShaderKind.Material);
            var g = water.Graph;
            var rgba = GlslInputs.Material(g, g.Constant(0f)).CompileTranslucentMaterial(fragmentSource, "water.frag.glsl", vertex);
            defaults.Add("water", composer.Material("water", water.BuildSurface("waterSurface", GlslOutputs.TranslucentMaterial(g, rgba)),
                vertex, Clock(FirstTime)));
            return composer.Forward("geometry", "world", "view").Color;
        }, RenderTargetProfile.WindowsLight, device);
        if (build.MaterialPrograms is not { } programs) return build;
        return build with { MaterialPrograms = new(programs.Programs, defaults, programs.DeclaredShadows) };
    }

    internal static RenderSceneFrame Frame()
    {
        var scene = new RenderSceneBuilder().AddMesh(Terrain).AddMesh(Water).AddMesh(ForwardGeometry.Cube("marker"));
        scene.AddOpaqueMaterial("basin", new(.54f, .39f, .23f, 1), roughness: .87f)
            .AddOpaqueMaterial("coral", new(1, .07f, .025f, 1))
            .AddOpaqueMaterial("yellow", new(.93f, .62f, .025f, 1))
            .AddOpaqueMaterial("ivory", new(.95f, .91f, .77f, 1))
            .AddOpaqueMaterial("blue", new(.035f, .23f, .92f, 1))
            .AddMaterial(new ForwardMaterial("water", Vector4.One, 0, .3f, [255, 255, 255, 255], Hash("water material"), "GLSL water")
                { Blend = ForwardMaterialBlend.Premultiplied })
            .AddInstance("basin", "basin", "basin", Matrix4x4.Identity, 1, false)
            .AddInstance("water", "water", "water", Matrix4x4.Identity, 2, false);

        // Two bars form an L. The remaining blocks give hard edges at different depths.
        Marker("coral-long", "coral", new(-1.40f, -.91f, .25f), new(.64f, .17f, .15f), 3);
        Marker("coral-short", "coral", new(-.91f, -.91f, .56f), new(.15f, .17f, .31f), 4);
        Marker("yellow-block", "yellow", new(.64f, -1.12f, -.72f), new(.43f, .22f, .33f), 5);
        Marker("ivory-block", "ivory", new(1.88f, -.55f, .90f), new(.31f, .19f, .34f), 6);
        Marker("blue-block", "blue", new(1.93f, -.69f, -.76f), new(.24f, .22f, .47f), 7);
        return scene.AddCamera("view", Camera)
            .BuildFrame(new("glsl-translucent-water", new string('0', 64), "pool", Hash("pool"), Hash("pool assets"), 0, 1, 1),
                "view", shadowEnabled: false);

        void Marker(string id, string material, Vector3 center, Vector3 halfSize, uint objectId)
            => scene.AddInstance(id, "marker", material, Matrix4x4.CreateScale(halfSize) * Matrix4x4.CreateTranslation(center), objectId, true);
    }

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
        var frame = Frame();
        var build = Build(job, session.Capabilities);
        var plan = RequirePlan(build);
        var applied = session.TryApplyAuthoring(session.Revision, plan, PreviewSettings, effects, frame, "world", build.MaterialPrograms);
        Require(applied.Applied, Describe(applied));

        using var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPackage = session.MaterialPackage, MaterialPrograms = build.MaterialPrograms },
            Settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
        session.Dispose();
        Reclaimed(session.Resources());
        var input = frame.ToForwardFrameInput();
        Save(renderer.CapturePipeline(AtTime(input, build.MaterialPrograms!, FirstTime)), output, "phase-a");
        Save(renderer.CapturePipeline(AtTime(input, build.MaterialPrograms!, SecondTime)), output, "phase-b");
        Console.WriteLine(renderer.DeviceInfo);
        renderer.Dispose();
        Reclaimed(renderer.Resources());
        Console.WriteLine("live=0 allocationBytes=0");
    }

    internal static void Save(PipelineFrameCapture frame, string output, string name)
        => Samples.Scene.Png.Write(Path.Combine(output, name + ".png"), frame.ColorRgba, frame.OutputWidth, frame.OutputHeight);

    internal static ColorPipelinePlan RequirePlan(RenderAuthoringBuildResult result)
    {
        Require(result.Succeeded, string.Join("; ", result.Diagnostics.Select(d => d.Code + ": " + d.Message)));
        return result.RequirePlan();
    }

    internal static string Describe(PipelineApplyResult result)
        => result.Code + ": " + string.Join("; ", result.AuthoringDiagnostics.Select(d => d.Code + ": " + d.Message));

    internal static void Reclaimed(ForwardNativeResources? resources)
        => Require(resources is { Live: 0, AllocationBytes: 0, Poisoned: false }, "GPU owner retained resources or was poisoned.");

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void NewOutput(string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Choose a new output directory.");
        Directory.CreateDirectory(output);
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static Dictionary<string, float[]> Clock(float seconds) => new(StringComparer.Ordinal) { ["clock"] = [seconds] };
}
