using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int TaaViewsShadowRun(string shaders, string output)
    {
        Directory.CreateDirectory(output);
        string S(string file) => Path.Combine(shaders, file);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        const int width = 160, height = 96;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"));
        var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var setup = job.CreateSession(paths, settings, effects);
        Console.WriteLine(setup.DeviceInfo);
        var camera = SfxCamera(true);
        var baseScene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("mirror"))
            .AddMesh(ForwardGeometry.Cube("shape"))
            .AddMaterial(Material("glass", Vector4.One))
            .AddMaterial(Material("marker", new(.8f, .15f, .05f, 1)))
            .AddInstance("mirror", "mirror", "glass", Matrix4x4.CreateTranslation(0, 0, -.25f), 1, false)
            .AddInstance("marker", "shape", "marker", Matrix4x4.CreateScale(.4f) * Matrix4x4.CreateTranslation(.25f, 0, .4f), 2, false)
            .AddCamera("camera", camera).BuildFrame(Input(new string('0', 64)).Binding, "camera", shadowEnabled: false)
            .ToForwardFrameInput();
        var reflection = RenderPlanarReflector.View("mirror", new(1, new(0, 0, -.25f), Vector3.UnitZ),
            RenderViewExtent.Fixed(width, height));
        var reflectedColor = new RenderShaderBuilder();
        var graph = reflectedColor.Graph;
        var feed = reflectedColor.Texture("feed", RenderViews.SamplerLayout(RenderViewPlane.Color));
        var witness = job.Build(c =>
        {
            var forward = c.Forward("geometry", "world", "view").Color;
            var sampled = c.Color("witness", forward, reflectedColor.Build("reflectionWitness",
                graph.Sample(feed, graph.Input<ShaderFloat2>("uv"), graph.Constant(0f))));
            return c.TemporalAntialiasing("taa", sampled);
        }, RenderTargetProfile.WindowsForwardTaa, setup.Capabilities);
        var renderer = ForwardRenderer.CreatePipeline(paths, settings, effects with { ColorPipeline = witness.RequirePlan() });
        using (renderer)
        {
            var views = new RenderViews([reflection], postInputs: [new("witness", "feed", reflection.Id)]);
            var frame = baseScene with { Scene = baseScene.Scene with { Views = views } };
            var first = renderer.CapturePipeline(frame);
            float[] image = renderer.ReadPipelineTensor("user-color-witness");
            var firstMotion = renderer.InspectRenderMotion()!;
            var later = renderer.CapturePipeline(frame);
            Check("taa-reflection-stable", image.SequenceEqual(renderer.ReadPipelineTensor("user-color-witness"))
                && image.Where((_, index) => index % 4 == 0).Distinct().Count() > 1
                && renderer.InspectRenderViews() is [{ SkipReason: null, VisibleInstances: > 0 }]
                && !firstMotion.CurrentJitterPixels.SequenceEqual(renderer.InspectRenderMotion()!.CurrentJitterPixels),
                "Actual reflection pixels are identical across different main jitter phases.");
            PngCapture.Write(Path.Combine(output, "reflection-0.png"), first.ColorRgba, width, height);
            PngCapture.Write(Path.Combine(output, "reflection-1.png"), later.ColorRgba, width, height);
        }
        Check("taa-reflection-resources", renderer.Resources() is { Live: 0, AllocationBytes: 0 }, renderer.Resources().ToString());

        var build = job.Build(c => c.TemporalAntialiasing("taa", c.Forward("geometry", "world", "view").Color),
            RenderTargetProfile.WindowsForwardTaa, setup.Capabilities);
        renderer = ForwardRenderer.CreatePipeline(paths, settings, effects with { ColorPipeline = build.RequirePlan() });
        using (renderer)
        {
            var layers = new RenderViewInstanceLayers[] { new(2, 2) };
            var first = baseScene with { Scene = baseScene.Scene with { Views = RenderViews.ForMainLayers(3, layers) } };
            renderer.CapturePipeline(first);
            renderer.CapturePipeline(first);
            Check("taa-layers-reprojection", renderer.InspectRenderMotion() is { ReprojectionValid: true }, "Warm main camera.");
            var excluded = first with { Scene = first.Scene with { Views = first.Scene.Views!.WithMainLayers(1) } };
            CaptureReset(excluded, "taa-main-layers-change");
            var withReflection = excluded with { Scene = excluded.Scene with { Views = new RenderViews([reflection], instanceLayers: layers).WithMainLayers(1) } };
            CaptureReset(withReflection, "taa-view-layout-change");
            CaptureReset(excluded, "taa-view-layout-change");
            var moved = excluded with { Scene = excluded.Scene with { Camera = camera with
                { Eye = camera.Eye + new Vector3(.2f, 0, 0), ViewProjection = Matrix4x4.CreateTranslation(-.2f, 0, 0) * camera.ViewProjection } },
                TemporalResetReason = "camera-cut" };
            CaptureReset(moved, "camera-cut");
            var cube = new RenderCubeCapture("cube", Vector3.Zero, 16);
            var overlay = new RenderOutputView("inset", camera, new(0, 0, 48, 24));
            var combined = RenderViews.ForCube(cube, instanceLayers: layers).WithMainLayers(1).WithOutputViews([overlay]);
            var all = excluded with { Scene = excluded.Scene with { Views = combined } };
            var a = renderer.CapturePipeline(all);
            var faces = renderer.ReadRenderCube();
            var b = renderer.CapturePipeline(all);
            Check("taa-cube-viewport", renderer.InspectRenderCube() is { Generation: 2 }
                && renderer.InspectOutputViews() is [{ Skipped: false }]
                && faces.Zip(renderer.ReadRenderCube()).All(face => face.First.SequenceEqual(face.Second))
                && Enumerable.Range(0, 24).All(y => a.ColorRgba.AsSpan(y * width * 4, 48 * 4)
                    .SequenceEqual(b.ColorRgba.AsSpan(y * width * 4, 48 * 4))),
                "Cube texels and viewport pixels are stable as the main jitter changes.");
            PngCapture.Write(Path.Combine(output, "cube-viewport.png"), b.ColorRgba, width, height);
        }
        Check("taa-layout-resources", renderer.Resources() is { Live: 0, AllocationBytes: 0 }, renderer.Resources().ToString());
        TaaShadowSamples(job, setup, paths, effects, settings, output);
        Console.WriteLine(string.Join(Environment.NewLine, Checks));
        return 0;

        void CaptureReset(ForwardFrameInput frame, string reason)
        {
            var capture = renderer.CapturePipeline(frame);
            Check("taa-reset-" + reason, renderer.InspectRenderMotion() is { ReprojectionValid: false } motion
                && motion.ResetReason == reason
                && renderer.ReadPipelineTensor("extracted").SequenceEqual(renderer.ReadPipelineTensor("user-color-taa")),
                "Reset uses exactly the current color.");
            PngCapture.Write(Path.Combine(output, reason + "-" + Checks.Count + ".png"), capture.ColorRgba, width, height);
        }
    }

    private static void TaaShadowSamples(RenderAuthoringJob job, PipelineDevelopmentSession setup,
        ForwardShaderPaths paths, RenderPipelineShaderPaths effects, RenderPipelineSettings settings, string output)
    {
        var camera = ForwardCamera.Patch;
        var sun = RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 2, true);
        var input = CascadeScene(new string('0', 64)).ToForwardFrameInput();
        var receiver = input.Scene.Instances.Single(instance => instance.ObjectId == 1);
        var original = input.Scene.Meshes[receiver.MeshIndex];
        Matrix4x4.Invert(receiver.World, out var inverse);
        var normalMatrix = Matrix4x4.Transpose(inverse);
        // The generic premultiplied path uses an identity instance. Bake the
        // original plane into a shared mesh so each blend shades the same geometry.
        var plane = original with
        {
            Id = "receiver-plane",
            AssetSha256 = Hash("taa-receiver-plane"u8),
            Vertices = original.Vertices.Select(vertex => vertex with
            {
                Position = Vector3.Transform(vertex.Position, receiver.World),
                Normal = Vector3.Normalize(Vector3.TransformNormal(vertex.Normal, normalMatrix))
            }).ToArray()
        };
        input = input with { Scene = input.Scene with
        {
            Meshes = [..input.Scene.Meshes, plane],
            Instances = input.Scene.Instances.Select(instance => instance.ObjectId == receiver.ObjectId
                ? instance with { MeshIndex = input.Scene.Meshes.Length, World = Matrix4x4.Identity }
                : instance).ToArray()
        } };
        var cases = new[] { ("opaque", ForwardMaterialBlend.Opaque), ("glass", ForwardMaterialBlend.Premultiplied),
            ("pbr", ForwardMaterialBlend.AlphaBlend), ("rays", ForwardMaterialBlend.Opaque) };
        foreach (var (id, blend) in cases)
        {
            RenderDirectionalShadow? map = null;
            var build = job.Build(c =>
            {
                var scene = c.Forward("geometry", "world", "view");
                if (id == "pbr") return c.TemporalAntialiasing("taa", scene.Color);
                if (id == "rays")
                {
                    var shader = new RenderShaderBuilder();
                    var graph = shader.Graph;
                    var glsl = GlslInputs.Post(graph, graph.Constant(0f),
                        graph.Constant(new Vector2(settings.RenderWidth, settings.RenderHeight)),
                        shader.Color("source", scene.Color));
                    glsl.BindShadow("sunDepth", shader.ForwardDirectionalShadow("sunDepth", "sun"));
                    var rgba = glsl.CompilePost("""
                        uniform sampler2DShadow sunDepth;
                        uniform sampler2D iChannel0;
                        void mainImage(out vec4 color, in vec2 pixel) {
                            vec3 p = vWorldPosition;
                            float beam = exp(-5.0 * abs(p.x - 0.2 + 0.4 * p.y));
                            vec3 nearSurface = mix(p, cameraPosition, 0.01);
                            float light = mix(shadowVisibility(sunDepth, p),
                                shadowVisibility(sunDepth, nearSurface), 0.35);
                            if (!vSurfaceValid) light = 0.0;
                            color = vec4(texture(iChannel0, vUv).rgb + vec3(beam * light * 0.8), 1.0);
                        }
                        """);
                    return c.Color("rays", scene.Color, shader.Build("shadowedRays", GlslOutputs.Color(graph, rgba)));
                }
                map = c.DirectionalCascades("sunMaps", "world", sun, camera, CascadeMaps(0), .1f);
                var material = new RenderShaderBuilder(RenderShaderKind.Material);
                var g = material.Graph;
                var compiler = GlslInputs.Material(g, g.Constant(0f));
                compiler.BindShadow("sunDepth", material.Shadow("sunDepth", map));
                string source = """
                    uniform sampler2DShadow sunDepth;
                    float sunlight(vec3 p) { return shadowVisibility(sunDepth, p); }
                    void main() { gl_FragColor = vec4(vec3(0.12 + 0.8 * sunlight(vWorldPosition)), ALPHA); }
                    """.Replace("ALPHA", blend == ForwardMaterialBlend.Opaque ? "1.0" : "0.65", StringComparison.Ordinal);
                var surface = blend == ForwardMaterialBlend.Opaque
                    ? GlslOutputs.Material(g, compiler.CompileMaterial(source))
                    : GlslOutputs.TranslucentMaterial(g, compiler.CompileTranslucentMaterial(source));
                c.Material(id, material.BuildSurface(id + "Receiver", surface));
                return c.TemporalAntialiasing("taa", scene.Color);
            }, id == "rays" ? RenderTargetProfile.WindowsLight : RenderTargetProfile.WindowsForwardTaa, setup.Capabilities);
            var view = new RenderView2D("second", camera, RenderViewExtent.Fixed(64, 48));
            var materialInput = input.Scene.Materials.Single(material => material.Id == "receiver") with
            {
                Blend = blend,
                PbrMaps = id == "pbr" ? new() : null,
                BaseColorLinear = new(.6f, .5f, .4f, id == "pbr" ? .65f : 1f),
                ProgramBinding = map is null ? null : new(id, shadows: new Dictionary<string, RenderDirectionalShadow> { ["sunDepth"] = map })
            };
            var localSun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(-.65f, .25f, 1)),
                Vector3.One, 2, true);
            var lighting = map is not null ? null : new ForwardSceneLighting(new([localSun]), null, null,
                new Dictionary<string, ForwardLightShadow> { ["sun"] = ForwardLightShadow.DirectionalCascades([3.4f, 6f], mapSize: 128, pcfRadius: 0) });
            var sceneInput = input with { Scene = input.Scene with
            {
                Materials = input.Scene.Materials.Select(material => material.Id == "receiver" ? materialInput : material).ToArray(),
                Lighting = lighting,
                Camera = lighting is null ? camera : SfxCamera(true),
                Instances = id == "rays" ? input.Scene.Instances.Select(instance => instance with { ReceiveShadow = false }).ToArray()
                    : input.Scene.Instances,
                Views = id == "rays" ? null : new RenderViews([view])
            } };
            var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPrograms = build.MaterialPrograms }, settings,
                effects with { ColorPipeline = build.RequirePlan() });
            using (renderer)
            {
                var shaded = renderer.CapturePipeline(sceneInput);
                var casters = renderer.InspectDirectionalShadows();
                float[]? shadedRays = id == "rays" ? renderer.ReadPipelineTensor("user-color-rays") : null;
                if (id != "rays") renderer.ResetTemporalHistory("shadow-comparison");
                var unshaded = renderer.CapturePipeline(sceneInput with { Scene = sceneInput.Scene with
                    { Instances = sceneInput.Scene.Instances.Select(instance => instance with { CastShadow = false }).ToArray() } });
                int changed = shaded.ColorRgba.Where((value, index) => index % 4 == 0 &&
                    unshaded.ColorRgba[index] > value + 5).Count();
                PngCapture.Write(Path.Combine(output, id + "-shadow.png"), shaded.ColorRgba, settings.RenderWidth, settings.RenderHeight);
                PngCapture.Write(Path.Combine(output, id + "-no-shadow.png"), unshaded.ColorRgba, settings.RenderWidth, settings.RenderHeight);
                if (shadedRays is not null)
                {
                    var unshadedRays = renderer.ReadPipelineTensor("user-color-rays");
                    int changedRays = shadedRays.Where((value, index) => index % 4 == 0 && unshadedRays[index] > value + .02f).Count();
                    Console.WriteLine($"Rays linear change: {changedRays} pixels. Encoded change: {changed} pixels.");
                }
                Check("taa-shadow-" + id, changed > 20, $"{changed} red-channel pixels brighten when the caster is disabled.");
                if (map is not null)
                    Check("taa-shadow-casters-" + id, casters.Length == map.CascadeCount && casters.All(shadow => shadow.CasterDraws <= 1)
                        && casters.Any(shadow => shadow.CasterDraws == 1),
                        "Only the opaque caster enters the named maps: " + string.Join(", ", casters.Select(shadow => shadow.CasterDraws)));
            }
            Check("taa-shadow-resources-" + id, renderer.Resources() is { Live: 0, AllocationBytes: 0 }, renderer.Resources().ToString());
        }
    }
}
