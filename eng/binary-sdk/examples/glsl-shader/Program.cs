using System.Numerics;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Pass SDK root, a new output directory, and RaymarchPostModule.cs.txt.
if (args.Length != 3) throw new ArgumentException("Pass SDK root, a new output directory, and the raymarch module (or --stats for paired ping-pong).");
string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
bool stats = args[2] == "--stats";
string Shader(string name) => Path.Combine(sdk, "shaders", name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("forward.frag.spv"), Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var settings = new RenderPipelineSettings(256, 256, 256, 256);
var camera = ForwardCamera.Create(new(6, 4, 8), Vector3.Zero, new(5, 9, 4), Vector3.Zero);
var builder = new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground())
    .AddOpaqueMaterial("ground", new(.3f, .3f, .3f, 1))
    .AddInstance("ground", "ground", "ground", Matrix4x4.Identity, 1, false).AddCamera("view", camera);
const string state = "glsl-raymarch";
var scene = builder.BuildFrame(new("raymarch-example", new string('0', 64), state, GameFormat.Hash(state), GameFormat.Hash("raymarch-assets"), 0, 1, 1), "view", shadowEnabled: false);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
var job = new RenderAuthoringJob(cooker);
using var session = job.CreateSession(paths, settings, effects);
var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
{
    var sceneColor = c.Forward("geometry", "world", "view").Color;
    if (stats)
    {
        var position = c.Resources.GlslTarget("position", 8, 8, previousFrame: "previousPosition");
        var velocity = c.Resources.GlslTarget("velocity", 8, 8, previousFrame: "previousVelocity", initial: new Vector4(1, 0, 0, 1));
        var advance = new RenderShaderBuilder(RenderShaderKind.Compute);
        var pair = advance.BuildGlslPassPair("advance", """
            uniform sampler2D previousPosition;
            uniform sampler2D previousVelocity;
            layout(location=0) out vec4 nextPosition;
            layout(location=1) out vec4 nextVelocity;
            void main() {
                float speed = texture(previousVelocity, vUv).x;
                nextPosition = vec4(texture(previousPosition, vUv).x + speed, 0.0, 0.0, 1.0);
                nextVelocity = vec4(speed + 1.0, 0.0, 0.0, 1.0);
            }
            """, bind: compiler =>
        {
            compiler.BindResource("previousPosition", advance.NumericHistory("previousPosition", position.PreviousFrame!));
            compiler.BindResource("previousVelocity", advance.NumericHistory("previousVelocity", velocity.PreviousFrame!));
        });
        c.ComputeGlslSteps("advance", new("nextPosition", position), new("nextVelocity", velocity), pair, 4);
        return sceneColor;
    }
    string module = File.ReadAllText(args[2]);
    int start = module.IndexOf("\"\"\"", StringComparison.Ordinal) + 3;
    int end = module.IndexOf("\"\"\"", start, StringComparison.Ordinal);
    if (start < 3 || end < start) throw new InvalidOperationException("Missing GLSL source.");
    var shader = new RenderShaderBuilder(RenderShaderKind.Color, ShaderCapacity.DeviceBudget);
    var graph = shader.Graph;
    var compiler = GlslInputs.Post(graph, graph.Constant(0f), graph.Constant(new Vector2(256, 256)));
    var rgba = compiler.CompilePost(module[start..end], "Raymarch.glsl");
    foreach (var diagnostic in compiler.Diagnostics) Console.WriteLine(diagnostic);
    return c.Color("raymarch", sceneColor, shader.Build("raymarch", GlslOutputs.Color(graph, rgba)));
}, RenderTargetProfile.WindowsLight);
if (!applied.Applied) throw new InvalidOperationException(string.Join("; ", applied.Diagnostics.Select(d => d.Code + ": " + d.Message)));
var frame = stats ? applied.Application?.Frame ?? throw new InvalidOperationException("Missing first frame.") : session.Capture(scene.ToForwardFrameInput());
if (stats)
{
    var timings = frame.PassTimings.Where(timing => timing.PassId.StartsWith("user-advance", StringComparison.Ordinal)).ToArray();
    if (timings.Length != 4) throw new InvalidOperationException("Expected four GPU dispatches.");
    using var inspect = File.CreateText(Path.Combine(output, "inspect.csv"));
    inspect.WriteLine("pass,gpuMilliseconds,resources");
    foreach (var timing in timings)
    {
        var dispatch = frame.Graph.Passes.Single(pass => pass.Id == timing.PassId);
        var elapsed = timing.GpuMilliseconds?.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException($"GPU timestamp unavailable for {timing.PassId}.");
        inspect.WriteLine($"{timing.PassId},{elapsed},{string.Join(';', dispatch.Accesses.Select(access => access.ResourceId))}");
        Console.WriteLine($"{timing.PassId} gpuMs={elapsed}");
    }
    if (session.ReadPipelineTensor("user-buffer-position")[0] != 10f || session.ReadPipelineTensor("user-buffer-velocity")[0] != 5f)
        throw new InvalidOperationException("Incorrect paired history.");
}
else using (var stream = File.Create(Path.Combine(output, "raymarch.ppm")))
{
    stream.Write(Encoding.ASCII.GetBytes($"P6\n{frame.OutputWidth} {frame.OutputHeight}\n255\n"));
    for (int i = 0; i < frame.ColorRgba.Length; i += 4) { stream.WriteByte(frame.ColorRgba[i]); stream.WriteByte(frame.ColorRgba[i + 1]); stream.WriteByte(frame.ColorRgba[i + 2]); }
}
session.Dispose();
if (session.Resources().Live != 0 || session.Resources().AllocationBytes != 0) throw new InvalidOperationException("Renderer resources retained.");
Console.WriteLine(stats ? "Paired ping-pong stats completed." : "Raymarch capture completed.");
