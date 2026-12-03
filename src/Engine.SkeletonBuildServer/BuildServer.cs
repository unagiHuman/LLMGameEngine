using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;
using Microsoft.Build.Logging;

namespace Engine.SkeletonBuildServer;

internal sealed record Request(string Id, string Command, string? Project, string? Output, bool Hot, string? HostSource, string? HostTargets);
internal sealed record Response(string Id, bool Success, double ElapsedMs, string? Error);
[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(Response))]
internal partial class ServerJson : JsonSerializerContext;

// These are nested timings inside the overall Build, not additive stages.
internal sealed class BuildTimingLogger : ILogger
{
    private readonly Dictionary<(int Node, int Target, int Task), long> tasks = new();
    private readonly Dictionary<(int Node, int Target), long> targets = new();
    public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Minimal;
    public string? Parameters { get; set; }
    public void Initialize(IEventSource source)
    {
        source.TaskStarted += (_, e) =>
        {
            if (e.TaskName != "Csc" || e.BuildEventContext is not { } c) return;
            tasks[(c.NodeId, c.TargetId, c.TaskId)] = Stopwatch.GetTimestamp();
        };
        source.TaskFinished += (_, e) =>
        {
            if (e.TaskName != "Csc" || e.BuildEventContext is not { } c || !tasks.Remove((c.NodeId, c.TargetId, c.TaskId), out long start)) return;
            Write("compile-csc", start, e.Succeeded);
        };
        source.TargetStarted += (_, e) =>
        {
            if (e.TargetName != "VerifyEngineBinarySdk" || e.BuildEventContext is not { } c) return;
            targets[(c.NodeId, c.TargetId)] = Stopwatch.GetTimestamp();
        };
        source.TargetFinished += (_, e) =>
        {
            if (e.TargetName != "VerifyEngineBinarySdk" || e.BuildEventContext is not { } c || !targets.Remove((c.NodeId, c.TargetId), out long start)) return;
            Write("sdk-target", start, e.Succeeded);
        };
    }
    private static void Write(string name, long start, bool success)
        => Console.WriteLine(FormattableString.Invariant($"GAME_DEV_BUILD_COMPONENT {name} start={start} end={Stopwatch.GetTimestamp()} frequency={Stopwatch.Frequency} success={success}"));
    public void Shutdown() { tasks.Clear(); targets.Clear(); }
}

internal static class BuildServer
{
    internal static int Run()
    {
        using var collection = new ProjectCollection();
        var parameters = new BuildParameters(collection)
        {
            Loggers = Environment.GetEnvironmentVariable("ENGINE_BUILD_TIMING") == "1"
                ? [new ConsoleLogger(LoggerVerbosity.Minimal), new BuildTimingLogger()]
                : [new ConsoleLogger(LoggerVerbosity.Minimal)], MaxNodeCount = 1, EnableNodeReuse = true
        };
        string? line;
        while ((line = Console.ReadLine()) is not null)
        {
            string id = ""; var clock = Stopwatch.StartNew();
            try
            {
                if (line.Length > 65536) throw new InvalidOperationException("GAME_DEV_BUILD_REQUEST_SIZE");
                var request = JsonSerializer.Deserialize(line, ServerJson.Default.Request) ?? throw new InvalidOperationException("GAME_DEV_BUILD_REQUEST");
                id = request.Id;
                if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidOperationException("GAME_DEV_BUILD_ID");
                if (request.Command == "stop") return 0;
                if (request.Command != "build" || request.Project is null || request.Output is null ||
                    !Path.IsPathFullyQualified(request.Project) || !Path.IsPathFullyQualified(request.Output) ||
                    !File.Exists(request.Project) || Directory.Exists(request.Output) || File.Exists(request.Output) ||
                    request.Hot && (request.HostSource is null || !Path.IsPathFullyQualified(request.HostSource) || !File.Exists(request.HostSource)) ||
                    request.HostTargets is { } targets && (!request.Hot || !Path.IsPathFullyQualified(targets) || !File.Exists(targets)))
                    throw new InvalidOperationException("GAME_DEV_BUILD_REQUEST");
                collection.UnloadAllProjects();
                BuildManager.DefaultBuildManager.ResetCaches();
                var properties = new Dictionary<string, string?>
                {
                    ["Configuration"] = "Debug", ["RuntimeIdentifier"] = "win-x64", ["PublishAot"] = "false",
                    ["OutDir"] = Path.TrimEndingDirectorySeparator(request.Output) + Path.DirectorySeparatorChar,
                    ["UseSharedCompilation"] = "true"
                };
                if (request.Hot) { properties["SkeletonDevelopmentHost"] = "true"; properties["SkeletonDevelopmentHostSource"] = request.HostSource; }
                if (request.HostTargets is not null) properties["CustomAfterMicrosoftCommonTargets"] = request.HostTargets;
                var build = new BuildRequestData(request.Project, properties, null, ["Build"], null);
                var result = BuildManager.DefaultBuildManager.Build(parameters, build);
                bool success = result.OverallResult == BuildResultCode.Success;
                Write(new(id, success, clock.Elapsed.TotalMilliseconds, success ? null : "GAME_DEV_COMPILE_FAILED: MSBuild reported failure."));
            }
            catch (Exception error)
            {
                Write(new(id, false, clock.Elapsed.TotalMilliseconds, error.GetType().Name + ": " + error.Message));
            }
        }
        return 0;
    }

    private static void Write(Response response)
    {
        Console.WriteLine("GAME_DEV_BUILD_RESPONSE " + JsonSerializer.Serialize(response, ServerJson.Default.Response));
        Console.Out.Flush();
    }
}
