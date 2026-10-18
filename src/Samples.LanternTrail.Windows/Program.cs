using System.Text;
using System.Text.Json;
using Samples.LanternTrail.Windows;
using Engine.Rendering.PipelineProbe;

if (args.Length == 2 && args[0] == "--consumer") return GraphicsShowcaseConsumer.Run(args[1]);
if (args.Length == 0 || args[0] is "--player" or "--verify-player" or "--verify-player-fail") return TrailPlayerProgram.Run(args);

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("This host currently supports Windows CoreCLR.");
if (args.Length < 4 || args[0] is not ("--verify" or "--play" or "--smoke-window" or "--verify-boundaries" or "--verify-safety" or "--verify-spear" or "--probe-producer" or "--export" or "--verify-shadows"))
    throw new ArgumentException("Usage: --verify|--play|--smoke-window <engine-root> <shader-directory> <new-output-directory>");
string root = Path.GetFullPath(args[1]), shaders = Path.GetFullPath(args[2]), output = Path.GetFullPath(args[3]);
if (Directory.Exists(output) || File.Exists(output)) throw new IOException("OUTPUT_EXISTS");
Directory.CreateDirectory(output);
if (args[0] == "--smoke-window")
{
    Environment.SetEnvironmentVariable("ENGINE_RENDER_FRAME_TIMINGS", "1");
    Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY", Path.Combine(output, "gpu-profile"));
}
var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
foreach (string folder in new[] { "src/Samples.LanternTrail", "src/Samples.LanternTrail.Windows" })
    foreach (string file in Directory.GetFiles(Path.Combine(root, folder), "*.cs", SearchOption.TopDirectoryOnly))
        sources.Add(Path.GetRelativePath(root, file).Replace('\\', '/'), TrailRuntime.Hash(File.ReadAllBytes(file)));
foreach(string file in Directory.GetFiles(Path.Combine(root,"src/Samples.LanternTrail/Assets/River")))
    sources.Add(Path.GetRelativePath(root,file).Replace('\\','/'),TrailRuntime.Hash(File.ReadAllBytes(file)));
foreach (string name in new[] { "GraphicsShowcaseConsumer.cs", "NativeDemo.cs", "PngCapture.cs" })
{
    string relative = "src/Engine.Rendering.PipelineProbe/" + name;
    sources.Add(relative, TrailRuntime.Hash(File.ReadAllBytes(Path.Combine(root, relative))));
}
string sourceHash = TrailRuntime.Hash(Encoding.UTF8.GetBytes(string.Join('\n', sources.Select(p => p.Key + ":" + p.Value))));
File.WriteAllText(Path.Combine(output, "sources.json"), JsonSerializer.Serialize(new { sourceHash, files = sources }, TrailRuntime.Json));
using var runtime = new TrailRuntime(root, shaders, output, sourceHash, gameId: args[0]=="--verify-spear"?"river-spear":args.Length==5?args[4]:"lantern-trail");
if (args[0] == "--export") TrailPlayerContent.Export(runtime, sourceHash, Path.Combine(output, "content"));
else if (args[0] == "--verify-shadows") TrailShadowChecks.Run(runtime, output, args.Length == 5 ? args[4] : null);
else if (args[0] == "--verify") TrailChecks.Run(runtime, output);
else
{
    using var window = new TrailWindow(runtime, output);
    if (args[0] == "--probe-producer")
    {
        using var activity = window.View.Work("preparing");
        File.WriteAllText(Path.Combine(output, "producer-ready.json"), JsonSerializer.Serialize(new { producer = Environment.ProcessId, consumer = window.View.ConsumerProcessId }));
        Thread.Sleep(60000);
    }
    else if (args[0] == "--verify-boundaries") TrailBoundaryChecks.Run(runtime, window, output);
    else if(args[0]=="--verify-spear")SpearGpuChecks.Run(runtime,window,output);
    else if (args[0] == "--verify-safety") TrailSafetyChecks.Run(runtime, window, output);
    else if (args[0] == "--smoke-window") TrailGpuChecks.Run(runtime, window, output);
    else window.Run();
}
return 0;
