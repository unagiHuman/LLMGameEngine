using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Authoring;
using Engine.Commands;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "project" && (args.Length == 1 || args[1] is "create" or "open" or "--help")) return ProjectCli.Run(args[1..]);
            if (args.Length > 0 && args[0] is "code" or "project" or "context" or "repository" or "mcp") return RepositoryCli.Run(args);
            if (args.Length > 0 && args[0] == "course") return CourseCli.Run(args[1..]);
            if (args.Length == 1 && args[0] == "--help")
            {
                Write(new CliReply { Event = "engine.cli.help", Success = true, Status = "supported",
                    Help = ["inspect --scene <file>", "patch --scene <file> --patch <json>", "run --scene <file> --ticks <0..600>",
                        "test --commands <vectors.json> --output <newdir>", "test --scene <file> --ticks <0..600>",
                        "capture --scene <file> --ticks <0..600> --kind state --output <newdir>",
                        "runtime --scene <file> --entity <UUID> --expectedTick <integer> --output <newdir> [--position <decimal>] [--velocity <decimal>] [--radius <decimal>]",
                        "test --runtime <vectors.json> --output <newdir>", "code --help", "project --help", "context --help", "repository --help", "mcp --help"] }); return 0;
            }
            if (args.Length < 1 || (args.Length - 1) % 2 != 0) return Usage("CLI requires a command and exact option/value pairs.");
            string command = args[0]; var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < args.Length; i += 2)
                if (!options.TryAdd(args[i], args[i + 1])) return Usage("Duplicate option: " + args[i]);
            switch (command)
            {
                case "inspect" when Exact(options, "--scene"):
                    return SceneResult(SceneCommands.Inspect(options["--scene"]));
                case "patch" when Exact(options, "--scene", "--patch"):
                    return SceneResult(SceneCommands.Patch(options["--scene"], SceneCommands.ReadText(options["--patch"], CommandLimits.MaximumPatchBytes)));
                case "test" when Exact(options, "--commands", "--output"):
                {
                    string output = NewOutput(options["--output"]); CommandProbeReport report = CommandProbe.Run(options["--commands"], output);
                    Console.WriteLine(JsonSerializer.Serialize(report, CliJsonContext.Default.CommandProbeReport));
                    if (report.Status != "passed") Console.Error.WriteLine(report.Failure ?? "Command fixture validation failed.");
                    return report.Status == "passed" ? 0 : 1;
                }
                case "test" when Exact(options, "--runtime", "--output"):
                {
                    string output = NewOutput(options["--output"]); RuntimeProbeReport report = RuntimeProbe.Run(options["--runtime"], output);
                    Console.WriteLine(JsonSerializer.Serialize(report, CliJsonContext.Default.RuntimeProbeReport));
                    if (report.Status != "passed") Console.Error.WriteLine(report.Failure ?? "Runtime fixture validation failed.");
                    return report.Status == "passed" ? 0 : 1;
                }
                case "runtime" when RuntimeOptions(options):
                {
                    string output = NewOutput(options["--output"]);
                    var values = new RuntimeEditValues(options.GetValueOrDefault("--position"), options.GetValueOrDefault("--velocity"), options.GetValueOrDefault("--radius"));
                    RuntimeExperimentReport report = RuntimeExperiment.Run(options["--scene"], options["--entity"], options["--expectedTick"], values, output);
                    Console.WriteLine(JsonSerializer.Serialize(report, CliJsonContext.Default.RuntimeExperimentReport));
                    foreach (AuthoringDiagnostic diagnostic in report.Edit.Diagnostics) Console.Error.WriteLine(diagnostic.Code + " " + diagnostic.Message);
                    return report.Success ? 0 : 1;
                }
                case "run" when Exact(options, "--scene", "--ticks"):
                case "test" when Exact(options, "--scene", "--ticks"):
                case "capture" when Exact(options, "--scene", "--ticks", "--kind", "--output"):
                    return Run(command, options);
                default: return Usage("Unknown command or incorrect option set. Use --help.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException or WorldValidationException or OverflowException)
        {
            var reply = new CliReply { Success = false, Status = "rejected", Diagnostics = [new("COMMAND_FAILED", "", e.GetType().Name + ": " + e.Message)] };
            Write(reply); Console.Error.WriteLine(reply.Diagnostics[0].Message); return 1;
        }
    }

    private static int Run(string command, Dictionary<string, string> options)
    {
        string tickText = options["--ticks"];
        if (!int.TryParse(tickText, NumberStyles.None, CultureInfo.InvariantCulture, out int ticks) || ticks is < 0 or > 600 || ticks.ToString(CultureInfo.InvariantCulture) != tickText)
            return Usage("ticks requires a canonical integer from 0 to 600.");
        if (command == "capture" && options["--kind"] != "state") return Usage("W7 capture supports kind=state. GPU image capture belongs to the GameView path.");
        SceneCompilation compiled = SceneCompiler.Compile(SceneCommands.ReadText(options["--scene"], SceneSchema.MaximumInputBytes));
        if (!compiled.Success)
        { Write(new CliReply { Status = "rejected", Diagnostics = compiled.Diagnostics.ToArray() }); foreach (var d in compiled.Diagnostics) Console.Error.WriteLine(d.Code + " " + d.Path + " " + d.Message); return 1; }
        HeadlessRunResult run = RuntimeSession.Run(compiled.Scene!, ticks);
        var reply = new CliReply
        {
            Event = "engine.cli." + command, Success = true, Status = "passed", SceneRevision = compiled.Scene!.Revision.ToString(CultureInfo.InvariantCulture),
            CanonicalIrSha256 = compiled.CanonicalSha256, States = run.States.Select(s => new WorldStateView(s.Tick.ToString(CultureInfo.InvariantCulture), s.CanonicalJson, s.Sha256)).ToArray()
        };
        if (command == "test")
        {
            HeadlessRunResult replay = RuntimeSession.Run(compiled.Scene!, ticks);
            reply.Success = run.States.Count == replay.States.Count && run.States.Zip(replay.States).All(pair =>
                pair.First.CanonicalJson == pair.Second.CanonicalJson && pair.First.Sha256 == pair.Second.Sha256);
            reply.Status = reply.Success ? "passed" : "failed";
            reply.ReplayedStatesEqual = reply.Success;
        }
        if (command == "capture")
        {
            string output = NewOutput(options["--output"]); CanonicalWorldState last = run.States[^1];
            byte[] bytes = Encoding.UTF8.GetBytes(last.CanonicalJson); File.WriteAllBytes(Path.Combine(output, "state.json"), bytes);
            reply.CaptureKind = "state"; reply.CaptureFile = "state.json";
            reply.CaptureSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(reply, CliJsonContext.Default.CliReply) + "\n");
        }
        Write(reply); return reply.Success ? 0 : 1;
    }
    private static int SceneResult(SceneCommandResult result)
    {
        Console.WriteLine(JsonSerializer.Serialize(result, CliJsonContext.Default.SceneCommandResult));
        foreach (AuthoringDiagnostic diagnostic in result.Diagnostics) Console.Error.WriteLine(diagnostic.Code + " " + diagnostic.Path + " " + diagnostic.Message);
        return result.Success ? 0 : 1;
    }
    private static int Usage(string message)
    { Write(new CliReply { Status = "rejected", Diagnostics = [new("COMMAND_USAGE", "", message)] }); Console.Error.WriteLine(message); return 2; }
    private static bool Exact(Dictionary<string, string> options, params string[] names) => options.Count == names.Length && names.All(options.ContainsKey);
    private static bool RuntimeOptions(Dictionary<string, string> options) =>
        new[] { "--scene", "--entity", "--expectedTick", "--output" }.All(options.ContainsKey) && options.Count is >= 5 and <= 7 &&
        options.Keys.All(key => new[] { "--scene", "--entity", "--expectedTick", "--output", "--position", "--velocity", "--radius" }.Contains(key, StringComparer.Ordinal));
    private static string NewOutput(string directory)
    {
        string path = Path.GetFullPath(directory);
        if (File.Exists(path) || Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any()) throw new IOException("Output directory must be new or empty.");
        Directory.CreateDirectory(path); return path;
    }
    private static void Write(CliReply reply) => Console.WriteLine(JsonSerializer.Serialize(reply, CliJsonContext.Default.CliReply));
}

internal sealed class CliReply
{
    public string Event { get; set; } = "engine.cli.command";
    public string ContractId { get; set; } = "w7-cli-v1";
    public bool Success { get; set; }
    public string Status { get; set; } = "rejected";
    public string Mode { get; set; } = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();
    public string RuntimeIdentifier { get; set; } = RuntimeInformation.RuntimeIdentifier;
    public string Architecture { get; set; } = RuntimeInformation.ProcessArchitecture.ToString();
    public string? SceneRevision { get; set; }
    public string? CanonicalIrSha256 { get; set; }
    public bool? ReplayedStatesEqual { get; set; }
    public string? CaptureKind { get; set; }
    public string? CaptureFile { get; set; }
    public string? CaptureSha256 { get; set; }
    public WorldStateView[] States { get; set; } = [];
    public AuthoringDiagnostic[] Diagnostics { get; set; } = [];
    public string[] Help { get; set; } = [];
}
internal sealed record WorldStateView(string Tick, string CanonicalJson, string Sha256);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(SceneCommandResult))]
[JsonSerializable(typeof(CliReply))]
[JsonSerializable(typeof(CommandFixture))]
[JsonSerializable(typeof(CommandProbeReport))]
[JsonSerializable(typeof(RuntimeEditResult))]
[JsonSerializable(typeof(RuntimeExperimentReport))]
[JsonSerializable(typeof(RuntimeFixture))]
[JsonSerializable(typeof(RuntimeProbeReport))]
internal partial class CliJsonContext : JsonSerializerContext;
