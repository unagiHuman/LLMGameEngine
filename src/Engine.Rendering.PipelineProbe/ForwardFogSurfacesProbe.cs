using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardFogSurfacesProbe(string root, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        const int width = 1920, height = 1080;
        var fog = new ForwardDepthFogSettings(new(.08f, .26f, .54f), Near: 2, Far: 7);
        var atlas = new Texture2DAsset(1, 1, [255, 255, 255, 180], TextureColorSpace.Data);
        var line = new RenderLineDefinition([new(-1, 0, 1), new(1, 0, 1)],
            new() { Width = .35f, Alignment = RenderLineAlignment.FixedNormal });
        RenderShaderDefinition Glass(ForwardDepthFogSettings? settings)
        {
            var material = new RenderShaderBuilder(RenderShaderKind.Material);
            var graph = material.Graph;
            var glsl = GlslInputs.Material(graph, graph.Constant(0f));
            var rgba = glsl.CompileTranslucentMaterial("void main() { gl_FragColor = vec4(.8,.16,.06,.45); }");
            return ForwardMaterialFog.BuildSurface(material, "glass", GlslOutputs.TranslucentMaterial(graph, rgba), settings, premultiplied: true);
        }
        var programs = new Dictionary<string, MaterialShaderPackage>();
        var bindings = new Dictionary<string, MaterialProgramBinding>();
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        void Register(string id, RenderShaderDefinition definition)
        {
            programs.Add(id, cooker.CookMaterial(definition.Program).Package);
            bindings.Add(id, definition.MaterialBinding(id));
        }
        foreach (bool enabled in new[] { false, true })
        {
            string tag = enabled ? "Fog" : "";
            var settings = enabled ? fog : null;
            Register("pbr" + tag, ForwardMaterialFog.Standard("pbr", settings, flatShading: true));
            Register("glass" + tag, Glass(settings));
            Register("particle" + tag, GpuBillboardParticleAuthoring.SpriteMaterial(atlas, new(.8f, .16f, .06f),
                ForwardMaterialBlend.Premultiplied, .65f, .002f, settings));
            Register("line" + tag, line.Material("ribbon", ForwardMaterialBlend.Premultiplied, settings));
        }
        var camera = ForwardCamera.Create(new(0, 0, 6), Vector3.Zero, new(2, 4, 3), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
        projection.M22 = -projection.M22;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, Vector3.Zero, Vector3.UnitY) * projection };
        var paths = TranslucentPaths(shaders) with
        {
            MaterialPackage = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package,
            MaterialPrograms = new MaterialProgramLibrary(programs)
        };
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var renderer = ForwardRenderer.CreatePipeline(paths, new(width, height, width, height), effects, gpuPresentation: true);
        var quad = ForwardGeometry.Quad();
        var frontMesh = ForwardGeometry.Quad("front") with
        {
            Vertices = quad.Vertices.Select(vertex => vertex with { Position = vertex.Position * 1.8f }).ToArray()
        };
        foreach (string mode in new[] { "pbr", "glass", "particle", "line" })
        {
            byte[]? first = null;
            foreach (string tag in new[] { "", "Fog" })
            {
                var builder = new RenderSceneBuilder().AddMesh(quad).AddMesh(frontMesh).AddMesh(line.CreateMesh("ribbon"));
                var backing = builder.CreateOpaqueMaterial("back", new(.23f, .28f, .21f, 1));
                builder.AddInstance("backgroundGeometry", "quad", backing.Id,
                    Matrix4x4.CreateScale(3.5f) * Matrix4x4.CreateTranslation(0, 0, -2), 1, false);
                builder.AddMaterial(new ForwardMaterial("test", new(.8f, .16f, .06f, 1), .12f, .56f,
                    [255, 255, 255, 255], new string('a', 64), "ForwardFogSurfacesProbe")
                {
                    ProgramBinding = bindings[mode + tag],
                    Blend = mode == "pbr" ? ForwardMaterialBlend.Opaque : ForwardMaterialBlend.Premultiplied
                });
                builder.AddInstance("front", mode == "line" ? "ribbon" : "front", "test", Matrix4x4.Identity, 2, false);
                builder.AddCamera("view", camera);
                var frame = builder.BuildFrame(Input(new string('a', 64)).Binding, "view", shadowEnabled: false);
                var input = frame.ToForwardFrameInput();
                var capture = renderer.CapturePipeline(input);
                var rgb = capture.ColorRgba;
                if (first is not null && (first.SequenceEqual(rgb) || !first.AsSpan(0, 4).SequenceEqual(rgb.AsSpan(0, 4))))
                    throw new InvalidOperationException($"Fog should change only geometry for {mode}.");
                first = rgb;
                PngCapture.Write(Path.Combine(output, mode + tag + ".png"), rgb, width, height);
                if (mode == "pbr" && tag == "Fog")
                {
                    var material = input.Scene.Materials.Single(value => value.Id == "test");
                    var binding = material.ProgramBinding!;
                    var uniforms = binding.Uniforms.ToDictionary(pair => pair.Key, pair => pair.Value);
                    uniforms["surfaceFogSettings"] = [0, 7, 2, 0];
                    var invalid = material with { ProgramBinding = binding.WithUniforms(uniforms) };
                    var scene = input.Scene with { Materials = input.Scene.Materials.Select(value => value.Id == "test" ? invalid : value).ToArray() };
                    try
                    {
                        renderer.CapturePipeline(input with { Scene = scene });
                        throw new InvalidOperationException("Invalid fog range was accepted.");
                    }
                    catch (RenderContractException error) when (error.Code == "FORWARD_DEPTH_FOG_RANGE")
                    {
                        if (!renderer.CapturePipeline(input).ColorRgba.SequenceEqual(rgb))
                            throw new InvalidOperationException("The rejected fog range altered the previous image.");
                        Console.WriteLine(error.Code + " retained previous image");
                    }
                }
            }
            Console.WriteLine($"{mode}: foreground changed, background pixel identical");
        }
        renderer.Dispose();
        var resources = renderer.Resources();
        Console.WriteLine(resources);
        A2Reclaimed(resources);
        return 0;
    }
}
