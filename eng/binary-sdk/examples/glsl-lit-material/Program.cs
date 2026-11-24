using System.Numerics;
using System.Text;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            Run(args);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void Run(string[] args)
    {
        if (args.Length is < 2 or > 3)
            throw new ArgumentException("Pass the SDK root, a new output directory and optionally a Radiance HDR path.");
        string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
        GameFormat.NewDirectory(output);
        string hdr = args.Length == 3 ? args[2] : Path.Combine(output, "studio.hdr");
        if (args.Length == 2) StudioHdr.Write(hdr);
        var lighting = EnvironmentLighting.Cook(EnvironmentImageCooker.Load(hdr),
            cacheDirectory: Path.Combine(output, "environment")).Lighting;
        var environment = new ForwardEnvironment(lighting);

        var patterned = new RenderShaderBuilder(RenderShaderKind.Material);
        var lit = patterned.BuildSurface("patterned", GlslInputs.Material(patterned.Graph, patterned.Graph.Constant(0f))
            .CompileLitMaterial(LitGlsl.Pattern, "pattern.frag.glsl"));

        var vertexGraph = new ShaderGraphBuilder();
        var vertex = vertexGraph.BuildVertex(GlslInputs.Vertex(vertexGraph, vertexGraph.Constant(0f)).CompileVertex("""
            varying vec2 cardUv;
            void main() {
                cardUv = uv;
                transformed = position;
            }
            """, displacementBound: 0, module: "card.vert.glsl"));
        var card = new RenderShaderBuilder(RenderShaderKind.Material);
        var cutout = card.BuildSurface("perforated", GlslInputs.Material(card.Graph, card.Graph.Constant(0f))
            .CompileLitMaterial(LitGlsl.Card, "card.frag.glsl", vertex));

        string Shader(string name) => Path.Combine(sdk, "shaders", name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
            Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
        var extent = new RenderPipelineSettings(512, 288, 512, 288);
        using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, extent, effects);

        RenderColor Compose(RenderAuthoringComposer composer)
        {
            composer.Material("pattern", lit);
            composer.Material("card", cutout, vertex, vertexUniforms: null);
            composer.SetToneMap(ToneMapOperator.AcesFilmic, 1);
            return composer.Forward("geometry", "world", "view").Color;
        }

        var frame = LitGlsl.Scene(lit.MaterialBinding("pattern"), cutout.MaterialBinding("card"))
            .WithEnvironment(environment);
        var result = job.TryApply(session, session.Revision, frame, "world", extent, effects, Compose, RenderTargetProfile.WindowsLight);
        if (!result.Applied)
            throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Code + " " + d.Message)));
        LitGlsl.Save(output, "wide", result.Application!.Frame!);
        var eye = new Vector3(3.1f, 2.45f, 5.5f);
        var aim = new Vector3(0, .95f, 0);
        for (int i = 1; i <= 12; i++)
        {
            float amount = i / 12f;
            var camera = LitGlsl.Camera(Vector3.Lerp(eye, new(-.9f, 1.7f, 2.9f), amount),
                Vector3.Lerp(aim, new(-.5f, .95f, 0), amount));
            var capture = session.Capture(frame.WithCamera(camera).ToForwardFrameInput());
            if (i is 4 or 8 or 12) LitGlsl.Save(output, i == 12 ? "near" : $"move-{i}", capture);
        }
        LitGlsl.Save(output, "shadow", session.Capture(frame.WithCamera(
            LitGlsl.Camera(new(2.5f, 2.5f, 2.7f), new(.65f, .56f, 0))).ToForwardFrameInput()));
        session.Dispose();
        var resources = session.Resources();
        if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("GPU resources are still live.");
        Console.WriteLine(resources);
    }
}

internal static class LitGlsl
{
    public const string Pattern = """
        #include "llmge/noise-v1.glsl"
        varying vec3 vNormal;
        varying vec3 vWorldPosition;
        void main() {
            vec3 p = vWorldPosition * 6.0;
            float n = valueNoise3(p);
            materialBaseColor = mix(vec3(0.045, 0.13, 0.19), vec3(0.83, 0.51, 0.19), smoothstep(0.36, 0.66, n));
            materialMetallic = 0.32;
            materialRoughness = mix(0.25, 0.76, n);
            vec3 ripple = vec3(valueNoise3(p + vec3(0.30, 0.0, 0.0)) - n,
                               valueNoise3(p + vec3(0.0, 0.30, 0.0)) - n,
                               valueNoise3(p + vec3(0.0, 0.0, 0.30)) - n);
            materialWorldNormal = normalize(vNormal + ripple * 0.32);
        }
        """;

    public const string Card = """
        #include "llmge/noise-v1.glsl"
        varying vec2 cardUv;
        void main() {
            float grain = valueNoise2(cardUv * 9.0 + vec2(0.25, 0.35));
            if (grain < 0.43) discard;
            materialBaseColor = mix(vec3(0.04, 0.19, 0.075), vec3(0.25, 0.46, 0.12), grain);
            materialRoughness = 0.62;
        }
        """;

    public static RenderSceneFrame Scene(MaterialProgramBinding? sphere, MaterialProgramBinding? card,
        float metal = .32f, float roughness = .5f, bool includeCard = true)
    {
        var scene = new RenderSceneBuilder()
            .AddMesh(PrimitiveFactory.Sphere("sphere", Fix64.FromInt64(1), 48, 32).Mesh)
            .AddMesh(ForwardGeometry.Quad("card", 0))
            .AddMesh(ForwardGeometry.Quad("ground", 0))
            .AddCamera("view", Camera(new(3.1f, 2.45f, 5.5f), new(0, .95f, 0)));
        var ground = new Vector4(.27f, .25f, .22f, 1);
        scene.CreateOpaqueMaterial("ground", ground, 0, .87f);
        scene.AddMaterial(new ForwardMaterial("sphere", new(.83f, .66f, .40f, 1), metal, roughness,
            [255, 255, 255, 255], GameFormat.Hash("lit-glsl-sphere"), "LitGlsl.Sphere") { ProgramBinding = sphere });
        scene.AddInstance("ground", "ground", "ground", Matrix4x4.CreateScale(12) * Matrix4x4.CreateRotationX(-MathF.PI / 2), 1, castShadow: false);
        scene.AddInstance("sphere", "sphere", "sphere", Matrix4x4.CreateScale(.84f) * Matrix4x4.CreateTranslation(-.88f, .85f, 0), 2);
        if (includeCard)
        {
            scene.AddMaterial(new ForwardMaterial("card", new(.18f, .35f, .08f, 1), 0, .62f,
                [255, 255, 255, 255], GameFormat.Hash("lit-glsl-card"), "LitGlsl.Card") { ProgramBinding = card });
            scene.AddInstance("card", "card", "card", Matrix4x4.CreateScale(1.4f) *
                Matrix4x4.CreateRotationY(-.22f) * Matrix4x4.CreateTranslation(.94f, 1.02f, .1f), 3);
        }
        return scene.BuildFrame(new("litGlsl", new string('0', 64), "capture", GameFormat.Hash("capture"),
            GameFormat.Hash("lit-glsl-assets"), 0, 1, 1), "view");
    }

    public static ForwardCamera Camera(Vector3 position, Vector3 target)
    {
        var camera = ForwardCamera.Create(position, target, new(2.5f, 4f, 3f), Vector3.Zero)
            with { Ambient = .035f, LightIntensity = 2.4f, LightColor = new(1, .94f, .82f) };
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9, .1f, 100);
        projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(position, target, Vector3.UnitY) * projection };
    }

    public static void Save(string output, string name, PipelineFrameCapture capture)
    {
        using var file = File.Create(Path.Combine(output, name + ".ppm"));
        file.Write(Encoding.ASCII.GetBytes($"P6\n{capture.OutputWidth} {capture.OutputHeight}\n255\n"));
        for (int i = 0; i < capture.ColorRgba.Length; i += 4) file.Write(capture.ColorRgba.AsSpan(i, 3));
    }
}
