using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Reload;

namespace Engine.Reload.Runner;

internal static class Program
{
#if RELOAD_FACTOR_THREE
    private const int CodeFactor = 3;
#else
    private const int CodeFactor = 1;
#endif
    private static int Main(string[] args)
    {
        Console.OutputEncoding = ReloadFormat.Utf8; Console.Out.NewLine = "\n";
        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal); bool serve = false, allowCodeChange = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--serve") { if (serve) return 2; serve = true; continue; }
                if (args[i] == "--allowCodeChange") { if (allowCodeChange) return 2; allowCodeChange = true; continue; }
                if (i + 1 >= args.Length || !new[] { "--suite", "--output", "--inputSha256", "--snapshot" }.Contains(args[i], StringComparer.Ordinal)) return 2;
                string name = args[i]; if (!options.TryAdd(name, args[++i])) return 2;
            }
            string mode = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
            if (!serve && !allowCodeChange && options.Count == 2 && options.ContainsKey("--suite") && options.ContainsKey("--output"))
            {
                var report = ReloadHostSuite.Run(options["--suite"], options["--output"], mode);
                string json = JsonSerializer.Serialize(report, HostSuiteJsonContext.Default.HostSuiteReport); File.WriteAllText(Path.Combine(options["--output"], "report.json"), json + "\n", ReloadFormat.Utf8); Console.WriteLine(json); return report.Status == "passed" ? 0 : 1;
            }
            if (!serve || !options.ContainsKey("--inputSha256") || options.ContainsKey("--suite") || allowCodeChange && !options.ContainsKey("--snapshot")) return 2;
            return Serve(options, allowCodeChange, mode);
        }
        catch (Exception error) { Console.Error.WriteLine(error.GetType().Name + ":" + error.Message); return 1; }
    }
    private static long Gameplay(long stateRaw, long deltaRaw) => checked(stateRaw + checked(deltaRaw * CodeFactor));
    private static int Serve(Dictionary<string, string> options, bool allowCodeChange, string mode)
    {
        ReloadBuildFile[] files = BuildFiles(mode); string buildHash = ReloadFormat.Hash(JsonSerializer.Serialize(files, RunnerJsonContext.Default.ReloadBuildFileArray));
        string codeHash = ReloadFormat.Hash("limited-gameplay-compile-time-factor:" + CodeFactor + ":actual-build:" + buildHash);
        string runtimeHost = Environment.ProcessPath ?? throw new ReloadException("RUNTIME_HOST");
        string runtimeHostHash = ReloadFormat.Hash(File.ReadAllBytes(runtimeHost));
        var host = new ReloadHost(options["--inputSha256"], codeHash);
        if (options.TryGetValue("--snapshot", out string? snapshotPath)) host.Restore(ReloadFormat.ReadSnapshot(snapshotPath), allowCodeChange, allowCodeChange ? codeHash : null);
        string? output = options.GetValueOrDefault("--output"); if (output is not null) ReloadFormat.NewOutput(output);
        int sequence = 0;
        void Reply(string status, string? code, TransactionResult[] transactions)
        {
            var reply = new RunnerReply(1, sequence, status, code, Environment.ProcessId, mode, CodeFactor, buildHash, codeHash, files,
                host.Capture(), host.CanonicalState, host.StateSha256, host.Snapshot(), transactions, false, "Compiled Gameplay; NativeAOT performs no dynamic code load/update. Host is bounded primitive DTO State.",
                Environment.Version.ToString(), RuntimeInformation.ProcessArchitecture.ToString(), RuntimeInformation.RuntimeIdentifier, runtimeHost, runtimeHostHash);
            string json = JsonSerializer.Serialize(reply, RunnerJsonContext.Default.RunnerReply);
            if (ReloadFormat.Utf8.GetByteCount(json) > 4 * 1024 * 1024) throw new ReloadException("IPC_REPLY_SIZE");
            if (output is not null) File.WriteAllText(Path.Combine(output, "reply-" + sequence.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + ".json"), json + "\n", ReloadFormat.Utf8);
            Console.WriteLine(json); Console.Out.Flush();
        }
        Reply("ready", null, []);
        while (true)
        {
            string? line = ReadLine(); if (line is null) return 0;
            ReloadFormat.ValidateJson(ReloadFormat.Utf8.GetBytes(line));
            var request = JsonSerializer.Deserialize(line, RunnerJsonContext.Default.RunnerRequest) ?? throw new ReloadException("IPC_REQUEST");
            if (request.SchemaVersion != 1 || request.Sequence != sequence + 1 || request.Action is not ("snapshot" or "step" or "queue" or "exit")) throw new ReloadException("IPC_SEQUENCE");
            sequence = request.Sequence; string status = "ok"; string? code = null; TransactionResult[] transactions = [];
            try
            {
                if (request.Action == "queue") host.Queue(request.Transaction ?? throw new ReloadException("IPC_TRANSACTION"));
                if (request.Action == "step") { var result = host.Tick(ReloadFormat.Raw(request.InputRaw), Gameplay); if (!result.Applied) { status = "rejected"; code = result.Code; } transactions = result.Transactions; }
            }
            catch (ReloadException error) { status = "rejected"; code = error.Code; }
            Reply(status, code, transactions); if (request.Action == "exit") return 0;
        }
    }
    private static string? ReadLine()
    {
        var chars = new System.Text.StringBuilder(); while (true)
        {
            int value = Console.In.Read(); if (value < 0) return chars.Length == 0 ? null : throw new ReloadException("IPC_TRUNCATED");
            if (value == '\n') return chars.ToString(); if (value == '\r') throw new ReloadException("IPC_NEWLINE");
            if (chars.Length >= 4 * 1024 * 1024) throw new ReloadException("IPC_REQUEST_SIZE"); chars.Append((char)value);
        }
    }
    private static ReloadBuildFile[] BuildFiles(string mode)
    {
        string directory = AppContext.BaseDirectory;
        string[] paths = mode == "NativeAOT" ? [Environment.ProcessPath ?? throw new ReloadException("BUILD_PROCESS")] :
            [Path.Combine(directory, "Engine.Core.dll"), Path.Combine(directory, "Engine.Reload.Runner.dll"), Path.Combine(directory, "Engine.Reload.dll")];
        return paths.Order(StringComparer.Ordinal).Select(path => new ReloadBuildFile(Path.GetFileName(path), ReloadFormat.Hash(File.ReadAllBytes(path)), new FileInfo(path).Length)).ToArray();
    }
}
internal sealed record RunnerRequest(int SchemaVersion, int Sequence, string Action, string? InputRaw = null, DataTransaction? Transaction = null);
internal sealed record RunnerReply(int SchemaVersion, int Sequence, string Status, string? Code, int ProcessId, string Mode, int CodeFactor, string BuildHash, string CodeHash,
    ReloadBuildFile[] BuildFiles, ReloadState State, string CanonicalState, string StateSha256, ReloadSnapshot Snapshot, TransactionResult[] Transactions, bool DynamicCodeUpdatePerformed, string Scope,
    string RuntimeVersion, string Architecture, string RuntimeIdentifier, string RuntimeHostPath, string RuntimeHostSha256);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RunnerRequest))]
[JsonSerializable(typeof(RunnerReply))]
[JsonSerializable(typeof(ReloadBuildFile[]))]
internal partial class RunnerJsonContext : JsonSerializerContext;
