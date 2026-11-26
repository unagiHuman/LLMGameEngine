using System.Numerics;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string ParticleAdvance = """
        uniform sampler2D priorPosition;
        uniform sampler2D priorVelocity;
        layout(location=0) out vec4 nextPosition;
        layout(location=1) out vec4 nextVelocity;
        void main() {
            nextPosition = vec4(texture(priorPosition,vUv).xy + texture(priorVelocity,vUv).xy,0.0,1.0);
            nextVelocity = vec4(texture(priorVelocity,vUv).xy + vec2(0.001953125,-0.0009765625),0.0,1.0);
        }
        """;

    private static int GlslResourceViews(string engineRoot, string shaders, string fixture, string output, int width, int height)
    {
        var kind = Path.GetFileNameWithoutExtension(fixture);
        if (Directory.Exists(output) || File.Exists(output) || kind is not ("terrain" or "mist" or "particles") || width is < 1 or > 1920 || height is < 1 or > 1080) return 2;
        Directory.CreateDirectory(output);
        try
        {
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var settings = new RenderPipelineSettings(320, 180, 320, 180);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            using var cooker = new ShaderDevelopmentCooker(engineRoot, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            string source = File.ReadAllText(fixture);
            var scene = AtmosphereScene(Hash(File.ReadAllBytes(fixture)));
            using var session = job.CreateSession(paths, settings, effects);
            File.WriteAllText(Path.Combine(output, "device.txt"), session.DeviceInfo.ToString());
            var table = new List<string> { "view,frame,gpuMilliseconds" };
            var stats = new List<string> { "steps,order,view,frame,pass,gpuMilliseconds,allocationBytes" };
            var states = new List<string> { "view,steps,x,y,vx,vy" };
            var variants = kind == "particles" ? new[] { 1, 4, 4, 1 } : new[] { 0 };
            for (int order = 0; order < variants.Length; order++)
            for (int view = 0; view < (variants[order] == 1 || order == 2 ? 1 : 4); view++)
            {
                int steps = variants[order];
                string key = $"reference{order}v{view}";
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, composer =>
                {
                    composer.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes: 1536L << 20, inputBytes: 512L << 20));
                    composer.Resources.StorageBudget(512L << 20);
                    var target = composer.Resources.GlslTarget(key, width, height);
                    var shader = new RenderShaderBuilder(RenderShaderKind.Compute, ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
                    var compiler = GlslInputs.Pass(shader.Graph);
                    compiler.Bind("viewIndex", shader.Graph.Constant((float)view));
                    if (kind == "terrain")
                    {
                        float[] colors = Enumerable.Range(0, 8 * 8 * 4).SelectMany(index =>
                        {
                            int layer = index / 64;
                            float value = (index % 7) / 64f;
                            return new[] { .125f + layer * .15625f + value, .375f - layer * .0625f + value, .1875f + layer * .03125f + value, 1f };
                        }).ToArray();
                        shader.BindGlslDataTexture(compiler, "terrainLayers", composer.Resources.DataTexture("terrainLayers", new Texture2DArrayAsset(8, 8, 4, [colors], TextureFilter.Nearest)));
                    }
                    else if (kind == "mist")
                    {
                        float[] density = Enumerable.Range(0, 8 * 8 * 8).SelectMany(index => new[] { (index * 41 % 97) / 128f, 0f, 0f, 1f }).ToArray();
                        shader.BindGlslDataTexture(compiler, "mistVolume", composer.Resources.DataTexture("mistVolume", new Texture3DAsset(8, 8, 8, [density])));
                    }
                    else
                    {
                        var position = composer.Resources.GlslTarget(key + "Position", width, height, previousFrame: "priorPosition", initial: new Vector4(0, 0, 0, 1));
                        var velocity = composer.Resources.GlslTarget(key + "Velocity", width, height, previousFrame: "priorVelocity", initial: new Vector4(.0078125f, .01171875f, 0, 1));
                        var advance = new RenderShaderBuilder(RenderShaderKind.Compute);
                        var pair = advance.BuildGlslPassPair("particleAdvance", ParticleAdvance, "advance.glsl", code =>
                        {
                            code.BindResource("priorPosition", advance.NumericHistory("priorPosition", position.PreviousFrame!));
                            code.BindResource("priorVelocity", advance.NumericHistory("priorVelocity", velocity.PreviousFrame!));
                        });
                        composer.ComputeGlslSteps("advance", new("nextPosition", position), new("nextVelocity", velocity), pair, steps);
                        compiler.BindResource("particlePosition", shader.Buffer("particlePosition", position, TextureFilter.Nearest));
                        compiler.BindResource("particleVelocity", shader.Buffer("particleVelocity", velocity, TextureFilter.Nearest));
                    }
                    composer.Compute("reference", target, shader.Build("reference", compiler.CompilePass(source, Path.GetFileName(fixture))));
                    return composer.Forward("forward", "world", "view").Color;
                }, RenderTargetProfile.WindowsLight);
                if (!applied.Applied) throw new InvalidOperationException(string.Join("\n", applied.Diagnostics));
                bool takeImages = steps == 0 || order == 1;
                for (int frame = 0; frame < 9; frame++)
                {
                    var capture = frame == 0 ? applied.Application?.Frame ?? throw new InvalidOperationException("Missing initial frame.")
                        : session.Capture(scene.ToForwardFrameInput());
                    var imageTime = capture.PassTimings.Single(timing => timing.PassId == "user-reference").GpuMilliseconds
                        ?? throw new InvalidOperationException("Missing image GPU timestamp.");
                    if (takeImages) table.Add(FormattableString.Invariant($"{view},{frame},{imageTime:F6}"));
                    var substeps = capture.PassTimings.Where(timing => timing.PassId.StartsWith("user-advance", StringComparison.Ordinal)).ToArray();
                    if (substeps.Length != steps || substeps.Any(timing => !timing.GpuMilliseconds.HasValue)) throw new InvalidOperationException("Missing substep GPU timestamps.");
                    foreach (var pass in substeps)
                        stats.Add(FormattableString.Invariant($"{steps},{order},{view},{frame},{pass.PassId},{pass.GpuMilliseconds:F6},{capture.Resources.AllocationBytes}"));
                    if (!takeImages || frame != (kind == "particles" ? view * 2 : 8)) continue;
                    if (kind == "particles")
                    {
                        var position = session.ReadPipelineTensor("user-buffer-" + key + "Position");
                        var velocity = session.ReadPipelineTensor("user-buffer-" + key + "Velocity");
                        int count = steps * (frame + 1), center = (height / 2 * width + width / 2) * 4;
                        var initial = new Vector2(.0078125f, .01171875f);
                        var acceleration = new Vector2(.001953125f, -.0009765625f);
                        var actualPosition = new Vector2(position[center], position[center + 1]);
                        var actualVelocity = new Vector2(velocity[center], velocity[center + 1]);
                        if (actualPosition != count * initial + (count * (count - 1) / 2) * acceleration || actualVelocity != initial + count * acceleration)
                            throw new InvalidOperationException($"The paired history differs at view {view}: {actualPosition}/{actualVelocity} after {count} steps.");
                        states.Add(FormattableString.Invariant($"{view},{count},{actualPosition.X},{actualPosition.Y},{actualVelocity.X},{actualVelocity.Y}"));
                    }
                    var values = session.ReadPipelineTensor("user-buffer-" + key);
                    if (values.Length != width * height * 4 || values.Any(value => !float.IsFinite(value))) throw new InvalidOperationException("Invalid image readback.");
                    byte[] rgba = values.Select(value => (byte)Math.Clamp(MathF.Round(value * 255), 0, 255)).ToArray();
                    File.WriteAllBytes(Path.Combine(output, $"view-{view}.rgba"), rgba);
                    PngCapture.Write(Path.Combine(output, $"view-{view}.png"), rgba, width, height);
                }
            }
            File.WriteAllLines(Path.Combine(output, "timings.csv"), table);
            File.WriteAllLines(Path.Combine(output, "substeps.csv"), stats);
            if (kind == "particles") File.WriteAllLines(Path.Combine(output, "particle-state.csv"), states);
            session.Dispose();
            var resources = session.Resources();
            File.WriteAllText(Path.Combine(output, "resources.txt"), resources.ToString());
            return resources.Live == 0 && resources.AllocationBytes == 0 ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
