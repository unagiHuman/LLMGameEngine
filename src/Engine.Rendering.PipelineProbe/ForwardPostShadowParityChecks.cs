using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ForwardPostShadowParityRun(string shaders, string output, bool streamCascades = false)
    {
        Directory.CreateDirectory(output);
        string S(string file) => Path.Combine(shaders, file);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        const int width = 160, height = 96;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var setup = job.CreateSession(paths, settings, effects);
        Console.WriteLine(setup.DeviceInfo);
        var build = job.Build(c =>
        {
            var source = c.Forward("geometry", "world", "view").Color;
            var shader = new RenderShaderBuilder();
            var graph = shader.Graph;
            var glsl = GlslInputs.Post(graph, graph.Constant(0f), graph.Constant(new Vector2(width, height)),
                shader.Color("source", source));
            glsl.BindShadow("sunDepth", shader.ForwardDirectionalShadow("sunDepth", "sun"));
            var rgba = glsl.CompilePost("""
                uniform sampler2DShadow sunDepth;
                void mainImage(out vec4 color, in vec2 pixel) {
                    float visibility = vSurfaceValid ? shadowVisibility(sunDepth, vWorldPosition) : 0.0;
                    bool receiver = vSurfaceValid && vWorldPosition.z < 0.86;
                    color = vec4(visibility, receiver ? 1.0 : 0.0, 0.0, 1.0);
                }
                """);
            return c.Color("visibility", source, shader.Build("shadowVisibility", GlslOutputs.Color(graph, rgba)));
        }, RenderTargetProfile.WindowsLight, setup.Capabilities);
        foreach (var diagnostic in build.Diagnostics) Console.WriteLine($"{diagnostic.Code}: {diagnostic.Message}");
        var plan = build.RequirePlan();
        if (streamCascades)
        {
            CheckStreamCascades(paths, settings, effects with { ColorPipeline = plan });
            return 0;
        }

        foreach (var size in new[] { 16, 17, 1024, 1536, 2047, 2048 })
            Check("cascade-resolution-" + size, ForwardLightShadow.DirectionalCascades([4f], size).MapSize == size,
                "The public factory accepts the exact requested map size.");
        foreach (var size in new[] { 15, 2049 })
        {
            try { _ = ForwardLightShadow.DirectionalCascades([4f], size); }
            catch (RenderContractException e) when (e.Code == "FORWARD_DIRECTIONAL_CASCADE_MAP_SIZE") { continue; }
            throw new InvalidOperationException($"Map size {size} was accepted.");
        }

        var camera = SfxCamera(true);
        var scene = CascadeScene(new string('0', 64), camera: camera).ToForwardFrameInput();
        var direction = Vector3.Normalize(new Vector3(-.65f, .25f, 1));
        var single = ForwardLightShadow.Directional(direction, new(0, 0, .5f), 1.7f, mapSize: 128);
        Reject("post-compatible-fractional-radius", () => (single with { Radius = 1.5f }).WithPostCompatiblePcf());
        Reject("post-compatible-normal-bias", () => (single with { NormalBias = .01f }).WithPostCompatiblePcf());
        foreach (var (id, shadow) in new[]
        {
            ("cascade", ForwardLightShadow.DirectionalCascades([3.4f, 6f], 1536, pcfRadius: 1)),
            ("single", single),
            ("single-matched", single.WithPostCompatiblePcf())
        })
        {
            ForwardSceneLighting Light(float intensity)
                => new(new([RenderLight.Directional("sun", direction, Vector3.One, intensity, true)]),
                    null, null, new Dictionary<string, ForwardLightShadow> { ["sun"] = shadow });
            var document = RenderSceneDocument.FromScene(scene.Scene with { Lighting = Light(2) });
            Check(id + "-saved-post-filter", document.CanonicalJson.Contains("\"postCompatiblePcf\"", StringComparison.Ordinal) == (id == "single-matched")
                && RenderSceneDocumentJson.Parse(document.CanonicalJson).CanonicalJson == document.CanonicalJson,
                "Save and restore the opt-in and omit its member from default scene documents.");
            var renderer = ForwardRenderer.CreatePipeline(paths, settings, effects with { ColorPipeline = plan });
            using (renderer)
            {
                (float[] Color, float[] Visibility) Capture(bool cast, float intensity)
                {
                    var frame = scene with { Scene = scene.Scene with
                    {
                        Lighting = Light(intensity),
                        Instances = scene.Scene.Instances.Select(instance => instance with
                            { CastShadow = cast && instance.CastShadow }).ToArray()
                    } };
                    renderer.CapturePipeline(frame);
                    return (renderer.ReadPipelineTensor("extracted"), renderer.ReadPipelineTensor("user-color-visibility"));
                }

                // The post mask excludes the caster at z = .9. Isolate the receiver's directional term
                // by subtracting the ambient-only frame, then divide by the unoccluded term.
                var ambient = Capture(false, 0).Color;
                var unoccluded = Capture(false, 2).Color;
                var shaded = Capture(true, 2);
                int count = 0, occluded = 0, fractional = 0, over = 0;
                double sum = 0, max = 0;
                for (int pixel = 0; pixel < shaded.Color.Length; pixel += 4)
                {
                    float direct = unoccluded[pixel] - ambient[pixel];
                    if (shaded.Visibility[pixel + 1] < .5f || direct < .02f) continue;
                    float material = (shaded.Color[pixel] - ambient[pixel]) / direct;
                    float post = shaded.Visibility[pixel];
                    double error = Math.Abs(material - post);
                    count++;
                    if (material < .05f) occluded++;
                    if (material is > .05f and < .95f) fractional++;
                    if (error > .02) over++;
                    sum += error;
                    max = Math.Max(max, error);
                }
                Console.WriteLine(FormattableString.Invariant($"{id}: pixels={count}, shadowed={occluded}, penumbra={fractional}, over0.02={over}, meanAbs={sum / count:F6}, maxAbs={max:F6}"));
                Check(id + "-coverage", count > 100 && occluded > 20 && fractional > 0, "The GPU scene supplies a shadow interior and penumbra.");
                if (id != "single") Check(id + "-parity", over == 0, "Compare at the same surface point, including the penumbra.");
            }
            var resources = renderer.Resources();
            Console.WriteLine($"{id}: live={resources.Live}, allocationBytes={resources.AllocationBytes}");
            Check(id + "-teardown", resources is { Live: 0, AllocationBytes: 0 }, "The renderer released all shadow resources.");
        }
        return 0;
    }

    private static void CheckStreamCascades(ForwardShaderPaths paths, RenderPipelineSettings settings, RenderPipelineShaderPaths effects)
    {
        var direction = Vector3.Normalize(new Vector3(.30f, .70f, -.65f));
        var shadow = ForwardLightShadow.DirectionalCascades([8f, 26f, 80f], 1024, casterDepthPadding: 40, depthBias: .0013f, pcfRadius: 1);
        int width = settings.RenderWidth, height = settings.RenderHeight;
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, (float)width / height, .04f, 900);
        lens.M22 = -lens.M22;
        var camera = ForwardCamera.Create(Vector3.Zero, Vector3.UnitZ, direction * 50, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(Vector3.Zero, Vector3.UnitZ, Vector3.UnitY) * lens,
            LightIntensity = 0,
            Ambient = 0
        };
        var input = Input(new string('0', 64));
        var builder = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad", 0));
        builder.AddMaterial(input.Scene.Materials[0] with { Id = "receiver", BaseColorLinear = new(ShadowBase, 1), Metallic = .1f, Roughness = .6f });
        float[] depths = [4f, 16f, 52f];
        float[] centers = [.2f, .5f, .8f];
        for (int index = 0; index < depths.Length; index++)
        {
            float depth = depths[index];
            var center = new Vector3((1 - 2 * centers[index]) * depth / lens.M11, 0, depth);
            var rotation = Matrix4x4.CreateRotationY(MathF.PI);
            builder.AddInstance($"receiver{index}", "quad", "receiver", Matrix4x4.CreateScale(.44f * depth) * rotation * Matrix4x4.CreateTranslation(center),
                (uint)(1 + index * 2), castShadow: false);
            builder.AddInstance($"caster{index}", "quad", "receiver",
                Matrix4x4.CreateScale(.09f * depth) * rotation * Matrix4x4.CreateTranslation(center + direction * (.15f * depth)), (uint)(2 + index * 2));
        }
        var scene = builder.AddCamera("view", camera).BuildFrame(input.Binding, "view", shadowEnabled: false).ToForwardFrameInput();
        var renderer = ForwardRenderer.CreatePipeline(paths, settings, effects);
        using (renderer)
        {
            (float[] Material, float[] Post) Capture(bool cast, float intensity)
            {
                var light = RenderLight.Directional("sun", direction, new(1f, .93f, .82f), intensity, true);
                var lighting = new ForwardSceneLighting(new([light]), null, null, new Dictionary<string, ForwardLightShadow> { ["sun"] = shadow });
                renderer.CapturePipeline(scene with { Scene = scene.Scene with
                {
                    Lighting = lighting,
                    Instances = scene.Scene.Instances.Select(instance => cast ? instance : instance with { CastShadow = false }).ToArray()
                } });
                return (renderer.ReadPipelineTensor("extracted"), renderer.ReadPipelineTensor("user-color-visibility"));
            }

            var ambient = Capture(false, 0).Material;
            var unoccluded = Capture(false, 4.2f).Material;
            var shaded = Capture(true, 4.2f);
            for (int index = 0; index < depths.Length; index++)
            {
                int center = (int)(centers[index] * width);
                int count = 0, shadowed = 0, lit = 0;
                double max = 0;
                for (int y = height / 2 - 4; y <= height / 2 + 4; y++)
                for (int x = center - 10; x <= center + 10; x++)
                {
                    int pixel = (y * width + x) * 4;
                    float direct = unoccluded[pixel] - ambient[pixel];
                    if (direct < .02f) continue;
                    float material = (shaded.Material[pixel] - ambient[pixel]) / direct;
                    float post = shaded.Post[pixel];
                    count++;
                    if (material < .05f) shadowed++;
                    if (material > .95f) lit++;
                    max = Math.Max(max, Math.Abs(material - post));
                    if (y == height / 2 && (x == center || x == center + 10))
                        Console.WriteLine(FormattableString.Invariant($"cascade={index + 1} viewDepth={depths[index]} x={x} material={material:F6} post={post:F6}"));
                }
                Console.WriteLine(FormattableString.Invariant($"cascade={index + 1} pixels={count} shadowed={shadowed} lit={lit} maxAbs={max:F6}"));
                Check($"stream-cascade-{index + 1}", count == 189 && shadowed > 0 && lit > 0 && max <= .02,
                    "The main view's matching surface points include lit and shadowed pixels and use the same PCF visibility.");
            }
        }
        Check("stream-cascade-teardown", renderer.Resources() is { Live: 0, AllocationBytes: 0 }, "All renderer resources were released.");
    }
}
