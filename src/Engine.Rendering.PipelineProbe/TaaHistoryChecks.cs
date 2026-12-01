using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int TaaHistoryRun(string shaders, string output)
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
        var camera = ForwardCamera.Patch;
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("surface"))
            .AddMaterial(Material("panel", Vector4.One))
            .AddInstance("panel", "surface", "panel", Matrix4x4.CreateScale(1.8f, 1.8f, .2f) *
                Matrix4x4.CreateTranslation(0, 0, .4f), 1, false)
            .AddCamera("camera", camera).BuildFrame(Input(new string('0', 64)).Binding, "camera", shadowEnabled: false)
            .ToForwardFrameInput();

        foreach (var (policy, authored) in new[]
        {
            (ForwardTaaAppearancePolicy.PreserveOnValueChange, false),
            (ForwardTaaAppearancePolicy.PreserveOnValueChange, true),
            (ForwardTaaAppearancePolicy.ResetOnValueChange, false)
        })
        {
            bool keep = policy == ForwardTaaAppearancePolicy.PreserveOnValueChange;
            string label = $"{policy}-{authored}";
            var build = job.Build(c =>
            {
                var forward = c.Forward("geometry", "world", "view");
                foreach (var program in new[] { "first", "second" })
                {
                    var material = new RenderShaderBuilder(RenderShaderKind.Material);
                    var g = material.Graph;
                    var glsl = GlslInputs.Material(g, g.Constant(0f));
                    glsl.Bind("uMaterialTime", material.Uniform("uMaterialTime", 0f).Expression);
                    var color = glsl.CompileMaterial("""
                        uniform float uMaterialTime;
                        void main() { gl_FragColor = vec4(0.3 + uMaterialTime * 0.01, 0.4, 0.6, 1.0); }
                        """);
                    c.Material(program, material.BuildSurface(program, GlslOutputs.Material(g, color)));
                }
                var post = new RenderShaderBuilder();
                var graph = post.Graph;
                var compiler = GlslInputs.Post(graph);
                compiler.Bind("uEdge", post.Uniform("uEdge", .5f).Expression);
                var animated = compiler.CompilePost("""
                    uniform float uEdge;
                    void mainImage(out vec4 color, in vec2 pixel) {
                        color = vUv.x < uEdge ? vec4(0.9, 0.1, 0.1, 1.0) : vec4(0.0, 0.1, 0.7, 1.0);
                    }
                    """);
                var input = c.Color("moving-edge", forward.Color, post.Build("movingEdge", GlslOutputs.Color(graph, animated)));
                if (authored)
                {
                    var author = c.Resources.History("author");
                    c.Resources.StoreHistory(author, input);
                }
                return c.TemporalAntialiasing("taa", input, new() { AppearancePolicy = policy });
            }, RenderTargetProfile.WindowsForwardTaa, setup.Capabilities);
            if (!build.Succeeded) foreach (var diagnostic in build.Diagnostics) Console.WriteLine(diagnostic);
            var plan = build.RequirePlan();
            var packages = plan.Passes.Where(pass => pass.Shader is not null).Select(pass => pass.Shader!)
                .DistinctBy(shader => shader.Manifest.CacheKey).ToDictionary(shader => shader.Manifest.CacheKey);
            static string WritePlan(ColorPipelinePlan plan) =>
                ColorPipelineJson.Write(plan, package => package.Manifest.CacheKey, _ => throw new InvalidOperationException());
            var json = WritePlan(plan);
            var planPath = Path.Combine(output, label + ".json");
            File.WriteAllText(planPath, json);
            var restored = ColorPipelineJson.Read(File.ReadAllBytes(planPath), output, key => packages[key]);
            using var document = JsonDocument.Parse(json);
            Check("taa-history-ir-" + label, json == WritePlan(restored) &&
                (document.RootElement.GetProperty("schemaVersion").GetInt32() == 42) == keep &&
                json.Contains("preserveTaaOnValueChange", StringComparison.Ordinal) == keep, "Round trip and conditional schema 42.");
            var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPrograms = build.MaterialPrograms },
                settings, effects with { ColorPipeline = restored });
            using (renderer)
            {
                var first = Frame(0, .65f);
                renderer.CapturePipeline(first);
                long cold = renderer.Resources().SubmittedSerial;
                renderer.CapturePipeline(Frame(1, .65f));
                long warm = renderer.Resources().SubmittedSerial;
                renderer.CapturePipeline(Frame(1, .65f));
                long unchanged = renderer.Resources().SubmittedSerial;
                if (!authored)
                    Check("taa-history-no-reset-submit-" + label, warm - cold == unchanged - warm,
                        $"changed={warm - cold}, unchanged={unchanged - warm} submissions");

                // The red edge vacates this three-pixel-safe interior. Keep the
                // underlying depth and object ID constant to exercise the clamp.
                int pixel = (height / 2 * width + width / 2) * 4;
                float before = renderer.ReadPipelineTensor("user-color-taa")[pixel];
                float maxRed = 0;
                for (int i = 2; i <= 36; i++)
                {
                    renderer.CapturePipeline(Frame(i, .34f - i * .001f));
                    if (i <= 4) maxRed = Math.Max(maxRed, renderer.ReadPipelineTensor("user-color-taa")[pixel]);
                }
                var motion = renderer.InspectRenderMotion()!;
                var histories = renderer.InspectColorHistory();
                var observation = renderer.InspectAppearanceReset();
                Check("taa-history-motion-" + label, motion.ReprojectionValid == keep &&
                    motion.Frames == (keep ? 38 : 1) &&
                    histories.Where(h => h.Id.StartsWith("taa-", StringComparison.Ordinal)).All(h => h.Valid && h.Frames == (keep ? 38 : 1)),
                    $"motionFrames={motion.Frames}, matched={motion.MatchedObjects}, reprojection={motion.ReprojectionValid}");
                Check("taa-history-diagnostic-" + label, observation is { ConsecutiveFrames: >= 30, Warning: not null } &&
                    observation.TaaHistoryPreserved == keep &&
                    observation.Warning.Contains(keep ? "TAA motion History" : "PreserveOnValueChange", StringComparison.Ordinal),
                    observation?.Warning ?? "missing warning");
                Check("taa-history-ghost-" + label, before > .85f && maxRed <= 1e-5f,
                    $"red before={before:R}, maximum after first to third frame={maxRed:R}");
                if (authored)
                    Check("taa-history-authored-reset", histories.Single(h => h.Id == "author") is
                        { Frames: 1, ResetReason: "appearance-change" }, "Author History retains its original reset rule.");
                if (keep)
                {
                    renderer.CapturePipeline(Frame(37, .3f, "second"));
                    CheckReset("material-program", renderer, "appearance-change");
                    renderer.CapturePipeline(Frame(38, .3f, "second"));
                    renderer.CapturePipeline(Frame(39, .3f, "second") with { TemporalResetReason = "camera-cut" });
                    CheckReset("camera-cut", renderer, "camera-cut");
                }
            }
            Check("taa-history-resources-" + label, renderer.Resources() is { Live: 0, AllocationBytes: 0 },
                renderer.Resources().ToString());
        }
        foreach (var check in Checks) Console.WriteLine(check);
        return 0;

        ForwardFrameInput Frame(int tick, float edge, string program = "first") => scene with
        {
            Scene = scene.Scene with
            {
                Camera = camera with { Exposure = 1 + tick * .001f, LightIntensity = 1 + tick * .001f },
                Materials = [scene.Scene.Materials[0] with { ProgramBinding = new(program,
                    uniforms: new Dictionary<string, float[]> { ["uMaterialTime"] = [tick / 64f] }) }]
            },
            ColorUniforms = new Dictionary<string, IReadOnlyDictionary<string, float[]>>
            {
                ["user-moving-edge"] = new Dictionary<string, float[]> { ["uEdge"] = [edge] }
            }
        };

        static void CheckReset(string stage, ForwardRenderer renderer, string reason)
        {
            Check("taa-history-" + stage, renderer.InspectRenderMotion() is { ReprojectionValid: false, Frames: 1 } m &&
                m.ResetReason == reason && renderer.InspectColorHistory().Where(h => h.Id.StartsWith("taa-", StringComparison.Ordinal))
                    .All(h => h.Frames == 1 && h.ResetReason == reason), reason);
        }
    }
}
