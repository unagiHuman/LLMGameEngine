using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderCubeViewsRun(string shaders, string output, string cookDirectory, string? first = null)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string S(string name) => Path.Combine(shaders, name);
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), cookDirectory);
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        glsl.BindCube("liveCube", graph.TextureCube("liveCube"));
        var reflected = glsl.CompileMaterial("""
            varying vec3 vNormal;
            varying vec3 vViewDirection;
            uniform samplerCube liveCube;
            void main() {
                vec3 ray = reflect(-normalize(vViewDirection), normalize(vNormal));
                gl_FragColor = vec4(texture(liveCube, ray).rgb, 1.0);
            }
            """, "live-cube-reflection.frag.glsl");
        var program = cooker.CookMaterial(graph.BuildSurface("cubeReflection", GlslOutputs.Material(graph, reflected))).Package;
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        {
            MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")),
            MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage> { ["cubeReflection"] = program })
        };
        var binding = new ForwardBinding("live-cube-view", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var options = new RenderCubePrefilter(8, 64);
        var origin = new Vector3(0, 1.15f, 0);
        var raw = new RenderCubeCapture("room-cube", origin, 64, ExcludeObjectId: 10, Layers: 1);
        var filtered = raw with { Id = "room-light", FaceSize = 32, ExcludeObjectId = null, Prefilter = options };
        const int width = 1920, height = 1080;
        var reader = new RenderCubeMaterialInput("mirror-ball", "liveCube");
        var cameras = new[]
        {
            Camera(new(3.8f, 2.9f, 6.6f), origin), Camera(new(2.9f, 2.6f, 5.3f), origin),
            Camera(new(2.67f, 2.25f, 3.7f), origin), Camera(new(2.12f, 2f, 2.9f), origin)
        };
        var mesh = ForwardGeometry.Cube("color-box");
        var sphere = ForwardGeometry.Sphere("receiver-sphere");
        Vector3[] hues = [new(1, .035f, .02f), new(.03f, .4f, 1), new(.9f, .81f, .12f),
            new(.2f, .055f, .55f), new(.15f, .95f, .19f), new(.08f, .78f, .89f)];
        Vector3[] centers = [new(2.9f, 1.25f, 0), new(-2.9f, 1.2f, 0), new(0, 3.7f, 0),
            new(0, -1.75f, 0), new(0, 1.3f, 2.9f), new(0, 1.25f, -2.9f)];
        var lightPaints = hues.Select((color, i) => Paint("light-" + i, Vector4.One) with
        { PbrMaps = new() { EmissionColorLinear = color, EmissionStrength = 1.6f }, EnvironmentIntensity = 0 }).ToArray();
        var metrics = new List<string>();
        string[] names = ["cube-camera", "from-scene"];
        if (first is not null)
        {
            if (first is not ("cube-camera" or "from-scene")) return 2;
            TimeCube(first);
            return 0;
        }
        using var renderer = Open();
        for (int scenario = 0; scenario < names.Length; scenario++)
        {
            bool lighting = scenario == 1;
            for (int i = 0; i < cameras.Length; i++)
            {
                var scene = Scene(lighting, i, cameras[i], lighting ? filtered : raw);
                var frame = Capture(scene);
                PngCapture.Write(Path.Combine(output, $"{names[scenario]}-{i}.png"), frame.ColorRgba, width, height);
                var document = RenderSceneDocument.FromScene(scene);
                File.WriteAllText(Path.Combine(output, $"{names[scenario]}-{i}.json"), document.CanonicalJson);
                Check($"{names[scenario]}-{i}", renderer.InspectRenderCube() is { Updated: true } record &&
                    record.Generation == 1 + i && frame.ColorRgba.Any(value => value > 160), recordText());
                if (i != 0) continue;
                Check("cube-scene-schema-" + scenario, document.JsonSchemaVersion == 19 &&
                    RenderSceneDocumentJson.Parse(document.CanonicalJson).CanonicalJson == document.CanonicalJson, document.Sha256);
                if (lighting)
                {
                    var captured = new TextureCubeAsset(filtered.FaceSize, renderer.ReadRenderCube());
                    var cpu = EnvironmentLighting.Cook(captured, new(filtered.FaceSize, options.DiffuseSize, options.Samples)).Lighting;
                    Evaluate("diffuse", ForwardCubePlane.Diffuse, cpu.DiffuseCube, 0);
                    for (int mip = 0; mip < cpu.SpecularCube.MipCount; mip++)
                        Evaluate("specular", ForwardCubePlane.Specular, cpu.SpecularCube, mip);
                    File.WriteAllLines(Path.Combine(output, "cpu-cook-difference.csv"), new[] { "plane,mip,maxRgb,meanAbsoluteRgb" }.Concat(metrics));
                }
                else
                {
                    var cube = renderer.ReadRenderCube();
                    for (int face = 0; face < cube.Length; face++)
                    {
                        int center = (raw.FaceSize / 2 * raw.FaceSize + raw.FaceSize / 2) * 4;
                        var actual = new Vector3(cube[face][center], cube[face][center + 1], cube[face][center + 2]);
                        Check("cube-face-axis-" + face, Vector3.Distance(actual, hues[face] * 1.6f) < .03f, actual.ToString());
                    }
                    var same = Capture(Scene(false, 0, cameras[0], raw with { Update = false }));
                    Check("cube-explicit-hold", frame.ColorRgba.AsSpan().SequenceEqual(same.ColorRgba) &&
                        renderer.InspectRenderCube() is { Updated: false, Generation: 1 }, recordText());
                    Reject("cube-default-limit", () => Capture(Scene(false, 0, cameras[0], raw with { FaceSize = 256 })));
                    var held = Capture(Scene(false, 0, cameras[0], raw with { Update = false })).ColorRgba;
                    Check("cube-rejection-keeps-image", held.AsSpan().SequenceEqual(frame.ColorRgba), recordText());
                }
            }
        }
        renderer.Dispose();
        var found = renderer.Resources();
        Check("cube-teardown", found.Created == found.Destroyed && found.Live == 0 && found.AllocationBytes == 0, found.ToString());
        CheckCubeWithOpaqueSnapshots();
        Console.WriteLine(string.Join(Environment.NewLine, Checks));
        return 0;

        PipelineFrameCapture Capture(ForwardScene scene) => renderer.CapturePipeline(new(binding, scene, "Desktop", false, true, []));
        string recordText() => renderer.InspectRenderCube()?.ToString() ?? "Missing retained cube";

        void CheckCubeWithOpaqueSnapshots()
        {
            var author = new ShaderGraphBuilder();
            var compiler = GlslInputs.Material(author, author.Constant(0f));
            compiler.BindCube("liveCube", author.TextureCube("liveCube"));
            var rgba = compiler.CompileTranslucentMaterial("""
                uniform samplerCube liveCube;
                uniform sampler2D opaqueColor;
                uniform sampler2D opaqueViewDepth;
                void main() {
                    vec3 captured = texture(liveCube, normalize(vNormal)).rgb;
                    vec3 behind = texture(opaqueColor, vScreenUv).rgb;
                    float depth = texture(opaqueViewDepth, vScreenUv).r;
                    gl_FragColor = vec4(mix(captured, behind, clamp(depth * .1, 0., .5)), .85);
                }
                """, "cube-composite.frag.glsl");
            var composite = cooker.CookMaterial(author.BuildSurface("cubeComposite",
                GlslOutputs.TranslucentMaterial(author, rgba))).Package;
            var combinedPaths = paths with { MaterialPrograms = new(
                new Dictionary<string, MaterialShaderPackage> { ["cubeComposite"] = composite }) };
            const int extent = 128;
            using var combined = ForwardRenderer.CreatePipeline(combinedPaths, new(extent, extent, extent, extent),
                new RenderPipelineShaderPaths(S("effects.comp.spv")));
            var automatic = raw with { ExcludeObjectId = null, Update = false, CaptureIfMissing = true };
            var fixture = Scene(false, 0, Camera(cameras[0].Eye, Vector3.Zero), automatic);
            fixture.Materials[6] = fixture.Materials[6] with
            {
                Blend = ForwardMaterialBlend.Premultiplied, ProgramBinding = new("cubeComposite")
            };
            fixture.Instances[6] = fixture.Instances[6] with { World = Matrix4x4.Identity };
            // With no layer override, the cube binding itself excludes the receiver.
            fixture = fixture with { Views = RenderViews.ForCube(automatic, [reader]) };
            PipelineFrameCapture Draw(ForwardScene candidate) =>
                combined.CapturePipeline(new(binding, candidate, "Desktop", false, true, []));
            ExpectReject("cube-hold-without-first-capture",
                fixture with { Views = RenderViews.ForCube(automatic with { CaptureIfMissing = false }, [reader]) },
                "RENDER_CUBE_UPDATE_REQUIRED");
            var saved = RenderSceneDocument.FromScene(fixture);
            var restored = RenderSceneDocumentJson.Parse(saved.CanonicalJson);
            Check("cube-capture-if-missing-roundtrip", saved.CanonicalJson == restored.CanonicalJson, saved.Sha256);
            var firstFrame = Draw(fixture);
            Check("cube-and-opaque-snapshots", combined.InspectRenderCube() is { Updated: true, Generation: 1 }
                && firstFrame.PassTimings.Any(pass => pass.PassId == "opaque-color-snapshot")
                && firstFrame.PassTimings.Any(pass => pass.PassId == "opaque-depth-snapshot")
                && firstFrame.PassTimings.Any(pass => pass.PassId == "transparent-pass"), "Cube and both snapshots rendered");
            var rejected = fixture with
            {
                Views = RenderViews.ForCube(automatic with { Update = true }, [reader]),
                Materials = [.. fixture.Materials, Paint("transparent", Vector4.One) with { Blend = ForwardMaterialBlend.AlphaBlend }],
                Instances = [.. fixture.Instances, new(20, 1, 8, Matrix4x4.Identity, false, "transparent")]
            };
            ExpectReject("cube-transparent-layer", rejected, "TARGET_RENDER_CUBE_TRANSPARENT");
            var secondFrame = Draw(fixture);
            Check("cube-capture-if-missing-holds", combined.InspectRenderCube() is { Updated: false, Generation: 1 }
                && firstFrame.ColorRgba.AsSpan().SequenceEqual(secondFrame.ColorRgba), "Completed cube retained after rejection");
            combined.Dispose();
            var resources = combined.Resources();
            Check("cube-composite-teardown", resources.Live == 0 && resources.AllocationBytes == 0, resources.ToString());

            void ExpectReject(string name, ForwardScene candidate, string code)
            {
                try { _ = Draw(candidate); }
                catch (RenderContractException error) when (error.Code == code)
                {
                    Check(name, true, error.Message);
                    return;
                }
                throw new RenderContractException("VERIFY_REJECTION_" + name, code);
            }
        }

        void Evaluate(string label, ForwardCubePlane plane, TextureCubeAsset expected, int mip)
        {
            var result = renderer.ReadRenderCube(plane, mip);
            double max = 0, sum = 0;
            int count = 0;
            for (int face = 0; face < result.Length; face++)
            {
                var source = expected.CopyFace(face, mip);
                for (int index = 0; index < source.Length; index++)
                {
                    if (index % 4 == 3) continue;
                    double delta = Math.Abs(source[index] - result[face][index]);
                    sum += delta;
                    max = Math.Max(max, delta);
                    count++;
                }
            }
            metrics.Add(FormattableString.Invariant($"{label},{mip},{max},{sum / count}"));
            Check($"cube-filter-{label}-{mip}", double.IsFinite(max) && sum / count < .01, metrics[^1]);
        }

        ForwardScene Scene(bool useLighting, int frame, ForwardCamera camera, RenderCubeCapture capture)
        {
            var material = Paint("mirror-ball", Vector4.One, 1f, useLighting ? .32f : .045f);
            if (!useLighting) material = material with { ProgramBinding = new MaterialProgramBinding("cubeReflection") };
            var materials = new List<ForwardMaterial>(lightPaints) { material, Paint("pbr-box", new(.8f, .76f, .68f, 1), .12f, .63f) };
            var instances = new List<ForwardInstance>(8);
            for (int i = 0; i < centers.Length; i++)
            {
                Vector3 offset = i is 0 or 1 ? new(0, 0, .35f * frame * (i == 0 ? 1 : -1)) : Vector3.Zero;
                instances.Add(new((uint)i + 1, 0, i, Matrix4x4.CreateScale(1.08f) *
                    Matrix4x4.CreateTranslation(centers[i] + offset), false, $"emitter-{i}"));
            }
            var center = useLighting ? new Vector3(-.42f, 1.15f, 0) : origin;
            instances.Add(new(10, 1, 6, Matrix4x4.CreateScale(.86f) * Matrix4x4.CreateTranslation(center), false, "mirror-ball"));
            if (useLighting) instances.Add(new(11, 0, 7, Matrix4x4.CreateScale(.52f) *
                Matrix4x4.CreateRotationY(.47f) * Matrix4x4.CreateTranslation(1.04f, .86f, -.05f), false, "pbr-box"));
            RenderViews views = useLighting
                ? RenderViews.ForCube(capture, instanceLayers: [new(10, 2), new(11, 2)])
                : RenderViews.ForCube(capture, [reader], instanceLayers: [new(10, 2)]);
            return new([mesh, sphere], materials.ToArray(), instances.ToArray(), camera)
            {
                Views = views,
                Environment = useLighting ? ForwardEnvironment.FromScene(capture.Id) : null
            };
        }
        static ForwardMaterial Paint(string id, Vector4 color, float metallic = 0, float roughness = .5f)
            => Material(id, color) with { Metallic = metallic, Roughness = roughness };
        static ForwardCamera Camera(Vector3 eye, Vector3 target)
        {
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9, .1f, 100);
            projection.M22 = -projection.M22;
            return ForwardCamera.Create(eye, target, new(2, 7, 4), Vector3.Zero) with
            { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = 0, LightIntensity = 0 };
        }
        ForwardRenderer Open(ColorPipelinePlan? colorPlan = null)
            => ForwardRenderer.CreatePipeline(paths, new(width, height, width, height),
                new RenderPipelineShaderPaths(S("effects.comp.spv")) { ColorPipeline = colorPlan }, gpuPresentation: true);
        void TimeCube(string firstCase)
        {
            var builder = new ColorPipelineBuilder();
            builder.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes: 512L << 20));
            var plan = builder.Build(builder.ToneMap("encode", builder.SceneColor));
            using var csv = File.CreateText(Path.Combine(output, "gpu-timings.csv"));
            csv.WriteLine("utc,rendererOrder,scenario,frame,forwardMs,cubeNativeBytes");
            for (int order = 0; order < 2; order++)
            {
                bool lighting = (firstCase == "from-scene") == (order == 0);
                using var timed = Open(plan);
                var capture = (lighting ? filtered : raw) with { FaceSize = 256 };
                for (int frame = 0; frame < 72; frame++)
                {
                    var scene = Scene(lighting, frame % 4, cameras[0], capture);
                    var rendered = timed.CapturePipeline(new(binding, scene, "Desktop", false, true, []));
                    double ms = rendered.PassTimings.Single(pass => pass.PassId == "forward-pass").GpuMilliseconds ?? double.NaN;
                    long bytes = timed.InspectRenderCube()!.NativeBytes;
                    csv.WriteLine(FormattableString.Invariant($"{DateTimeOffset.Now:O},{order},{names[lighting ? 1 : 0]},{frame},{ms},{bytes}"));
                }
            }
        }
    }
}
