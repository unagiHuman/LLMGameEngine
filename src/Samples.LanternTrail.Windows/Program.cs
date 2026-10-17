using System.Text;
using System.Text.Json;
using Samples.LanternTrail.Windows;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("This host currently supports Windows CoreCLR.");
if (args.Length < 4 || args[0] is not ("--verify" or "--play" or "--smoke-window"))
    throw new ArgumentException("Usage: --verify|--play|--smoke-window <engine-root> <shader-directory> <new-output-directory>");
string root = Path.GetFullPath(args[1]), shaders = Path.GetFullPath(args[2]), output = Path.GetFullPath(args[3]);
if (Directory.Exists(output) || File.Exists(output)) throw new IOException("OUTPUT_EXISTS");
Directory.CreateDirectory(output);
var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
foreach (string folder in new[] { "src/Samples.LanternTrail", "src/Samples.LanternTrail.Windows" })
    foreach (string file in Directory.GetFiles(Path.Combine(root, folder), "*.cs", SearchOption.TopDirectoryOnly))
        sources.Add(Path.GetRelativePath(root, file).Replace('\\', '/'), TrailRuntime.Hash(File.ReadAllBytes(file)));
string sourceHash = TrailRuntime.Hash(Encoding.UTF8.GetBytes(string.Join('\n', sources.Select(p => p.Key + ":" + p.Value))));
File.WriteAllText(Path.Combine(output, "sources.json"), JsonSerializer.Serialize(new { sourceHash, files = sources }, TrailRuntime.Json));
using var runtime = new TrailRuntime(root, shaders, output, sourceHash);
if (args[0] == "--verify") TrailChecks.Run(runtime, output);
else
{
    using var window = new TrailWindow(runtime, output);
    window.Run(args[0] == "--smoke-window" ? 4 : 0, smoke: args[0] == "--smoke-window");
}
