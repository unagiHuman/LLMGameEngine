using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderPlanarReflectorsRun(string shaders, string output, string cookDirectory, string? first = null)
    {
        if (Directory.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string Shader(string name) => Path.Combine(shaders, name);
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), cookDirectory);
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        foreach (string name in new[] { "projectX", "projectY", "projectW" })
            glsl.Bind(name, graph.Uniform<ShaderFloat4>(name));
        glsl.BindResource("reflectionFeed", graph.Texture2D("reflectionFeed", ShaderSemantic.LinearColor));
        var rgba = glsl.CompileMaterial("""
            varying vec3 vWorldPosition;
            uniform vec4 projectX;
            uniform vec4 projectY;
            uniform vec4 projectW;
            uniform sampler2D reflectionFeed;
            void main() {
                vec4 world = vec4(vWorldPosition, 1.0);
                vec2 uv = vec2(dot(projectX, world), dot(projectY, world)) / dot(projectW, world);
                gl_FragColor = vec4(texture(reflectionFeed, uv).rgb * vec3(0.84, 0.89, 0.93), 1.0);
            }
            """, "projected-reflection.frag.glsl");
        var material = cooker.CookMaterial(graph.BuildSurface("projectedReflection", GlslOutputs.Material(graph, rgba))).Package;
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
            Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"))
        {
            MaterialPackage = MaterialShaderPackage.Load(Shader("material-default/package.json")),
            MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage> { ["reflection"] = material })
        };
        const int width = 1920, height = 1080;
        ForwardRenderer Open() => ForwardRenderer.CreatePipeline(paths, new(width, height, width, height),
            new(Shader("effects.comp.spv")), gpuPresentation: true);
        var floor = new RenderPlanarReflection(3, new(0, .015f, 0), Vector3.UnitY, .001f);
        var wall = new RenderPlanarReflection(4, new(0, 1.55f, -3.71f), Vector3.UnitZ, .001f);
        var extent = RenderViewExtent.Fixed(960, 540);
        var views = new RenderViews([RenderPlanarReflector.View("floor-reflector", floor, extent) with { Layers = 1 },
            RenderPlanarReflector.View("wall-reflector", wall, extent) with { Layers = 1 }],
            [new("floor-mirror", "reflectionFeed", "floor-reflector"), new("wall-mirror", "reflectionFeed", "wall-reflector")],
            [new(3, 2), new(4, 2)]);

        var binding = new ForwardBinding("planar-reflectors", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        ForwardMesh[] meshes = [ForwardGeometry.Cube("room-box"), ForwardGeometry.Quad("mirror-panel", 0)];
        var props = new ForwardInstance[]
        {
            new(1, 0, 0, Box(new(8, .22f, 8), new(0, -.11f, 0)), false, "floor"),
            new(2, 0, 0, Box(new(8, 3.2f, .22f), new(0, 1.6f, -3.84f)), true, "wall"),
            new(3, 1, 1, Matrix4x4.CreateScale(3.8f, 3.4f, 1) * Matrix4x4.CreateRotationX(-MathF.PI / 2) *
                Matrix4x4.CreateTranslation(0, .015f, 0), false, "floor-mirror"),
            new(4, 1, 2, Matrix4x4.CreateScale(3.3f, 2.05f, 1) * Matrix4x4.CreateTranslation(0, 1.55f, -3.71f), false, "wall-mirror"),
            new(5, 0, 3, Box(new(.75f, 1.35f, .8f), new(-.9f, .675f, -.42f)), true, "red"),
            new(6, 0, 4, Box(new(.9f, .68f, .75f), new(.72f, .34f, -.75f)), true, "blue"),
            new(7, 0, 3, Box(new(.38f, .31f, .35f), new(.73f, .835f, -.75f)), true, "red-stack"),
            new(8, 0, 4, Box(new(1.1f, .4f, .6f), new(2.1f, .2f, -2.4f)), true, "box-at-wall")
        };
        var cameras = new[]
        {
            Camera(new(3.8f, 2.7f, 6.2f), new(0, .8f, -1.1f)),
            Camera(new(3.05f, 2.45f, 4.6f), new(0, .65f, -1.1f)),
            Camera(new(2.25f, 1.95f, 3f), new(0, .55f, -.85f)),
            Camera(new(1.55f, 1.48f, 2.05f), new(0, .5f, -1f))
        };
        if (first is not null)
        {
            if (first is not ("baseline" or "mirror")) return 2;
            var oneMirror = new RenderViews([views.Views[0]], [views.MaterialInputs[0]], views.InstanceLayers);
            using var csv = File.CreateText(Path.Combine(output, "gpu-timings.csv"));
            csv.WriteLine("utc,rendererOrder,mirrors,frame,forwardMs,viewNativeBytes");
            for (int order = 0; order < 2; order++)
            {
                bool reflected = (first == "mirror") == (order == 0);
                using var timed = Open();
                var scene = Scene(cameras[0]) with { Views = reflected ? oneMirror : null };
                if (!reflected) scene.Materials[1] = Material("floor-mirror", Vector4.One);
                scene.Materials[2] = Material("wall-mirror", Vector4.One);
                var input = new ForwardFrameInput(binding, scene, "Desktop", true, true, []);
                for (int i = 0; i < 72; i++)
                {
                    var capture = timed.CapturePipeline(input);
                    double ms = capture.PassTimings.Single(pass => pass.PassId == "forward-pass").GpuMilliseconds ?? double.NaN;
                    long bytes = timed.InspectRenderViews().Sum(view => view.NativeBytes);
                    csv.WriteLine(FormattableString.Invariant($"{DateTimeOffset.Now:O},{order},{(reflected ? 1 : 0)},{i},{ms},{bytes}"));
                }
            }
            return 0;
        }
        var renderer = Open();
        using (renderer)
        {
            for (int i = 0; i < cameras.Length; i++)
            {
                var scene = Scene(cameras[i]);
                var frame = renderer.CapturePipeline(new(binding, scene, "Desktop", true, true, []));
                PngCapture.Write(Path.Combine(output, $"engine-{i}.png"), frame.ColorRgba, width, height);
                var inspected = renderer.InspectRenderViews();
                Check("mirror-recorded-" + i, inspected.Length == 2 && inspected.All(view => view.SkipReason is null && view.VisibleInstances > 0),
                    string.Join(" / ", inspected.Select(view => view.ToString())));
                var document = RenderSceneDocument.FromScene(scene, shadowEnabled: true);
                if (i == 0)
                    Check("mirror-schema-18", document.JsonSchemaVersion == 18 &&
                        RenderSceneDocumentJson.Parse(document.CanonicalJson).CanonicalJson == document.CanonicalJson, document.Sha256);
                File.WriteAllText(Path.Combine(output, $"scene-{i}.json"), document.CanonicalJson);
            }
            var back = Scene(Camera(new(1, -.4f, 3), new(0, 0, -1)));
            _ = renderer.CapturePipeline(new(binding, back, "Desktop", true, true, []));
            Check("mirror-back-facing-skip", renderer.InspectRenderViews()[0].SkipReason == "back-facing", "Floor is behind its reflective plane.");
            var outside = Scene(Camera(new(1, 1.4f, 3), new(1, 1.4f, 8)));
            _ = renderer.CapturePipeline(new(binding, outside, "Desktop", true, true, []));
            Check("mirror-offscreen-skip", renderer.InspectRenderViews().All(view => view.SkipReason == "offscreen"), "Neither mirror is in the main frustum.");
        }
        var resources = renderer.Resources();
        Check("mirror-teardown", resources.Live == 0 && resources.AllocationBytes == 0, resources.ToString());
        Console.WriteLine(string.Join(Environment.NewLine, Checks));
        return 0;

        ForwardScene Scene(ForwardCamera camera) => new(meshes, [
            Material("plaster", new(.46f, .39f, .31f, 1)),
            MirrorMaterial("floor-mirror", floor, camera),
            MirrorMaterial("wall-mirror", wall, camera),
            Material("red", new(.83f, .08f, .045f, 1)) with { RasterState = new() { Side = ForwardSide.Front } },
            Material("blue", new(.05f, .26f, .83f, 1)) with { RasterState = new() { Side = ForwardSide.Front } }
        ], props, camera) { Views = views };

        static ForwardMaterial MirrorMaterial(string id, RenderPlanarReflection reflection, ForwardCamera camera)
        {
            var p = RenderPlanarReflector.TextureProjection(camera, reflection);
            return Material(id, Vector4.One) with { ProgramBinding = new("reflection", new Dictionary<string, float[]>
            {
                ["projectX"] = [p.M11, p.M21, p.M31, p.M41],
                ["projectY"] = [p.M12, p.M22, p.M32, p.M42],
                ["projectW"] = [p.M14, p.M24, p.M34, p.M44]
            }) };
        }
        static Matrix4x4 Box(Vector3 size, Vector3 center) => Matrix4x4.CreateScale(size * .5f) * Matrix4x4.CreateTranslation(center);
        static ForwardCamera Camera(Vector3 eye, Vector3 target)
        {
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9, .1f, 100);
            projection.M22 = -projection.M22;
            return ForwardCamera.Create(eye, target, new(2, 7, 4), Vector3.Zero) with
            { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .28f };
        }
    }
}
