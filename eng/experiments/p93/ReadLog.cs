// Local, trusted binlogs only. Compiler invocations belong in temporary storage.
using Microsoft.Build.Framework;
using Microsoft.Build.Logging;
using System.Text.Json;

if (args.Length != 2)
    throw new ArgumentException("Expected a binlog and a new JSON path.");

var source = new BinaryLogReplayEventSource();
var clocks = new Dictionary<string, DateTime>();
var commands = new Dictionary<string, string>();
var servers = new Dictionary<string, string>();
var rows = new List<object>();
var origin = DateTime.MinValue;

source.AnyEventRaised += (_, e) =>
{
    // The same project may be running with different properties on different nodes.
    var c = e.BuildEventContext;
    string task = $"{c?.NodeId}/{c?.ProjectContextId}/{c?.TargetId}/{c?.TaskId}";
    string eval = $"eval/{c?.NodeId}/{c?.EvaluationId}";
    string target = $"target/{c?.NodeId}/{c?.ProjectContextId}/{c?.TargetId}";

    void Finish(string key, string? path, string action, string? cmd = null, string? server = null)
    {
        if (!clocks.Remove(key, out var start))
            throw new InvalidDataException($"No start for {action} ({key}).");
        rows.Add(new
        {
            project = Path.GetFileNameWithoutExtension(path) ?? "",
            path,
            action,
            start = Math.Round((start - origin).TotalMilliseconds, 2),
            ms = Math.Round((e.Timestamp - start).TotalMilliseconds, 2),
            cmd,
            server
        });
    }

    switch (e)
    {
        case BuildStartedEventArgs:
            clocks["wall"] = origin = e.Timestamp;
            break;
        case BuildFinishedEventArgs:
            Finish("wall", "", "Wall");
            break;
        case ProjectEvaluationStartedEventArgs:
            clocks[eval] = e.Timestamp;
            break;
        case ProjectEvaluationFinishedEventArgs ev:
            Finish(eval, ev.ProjectFile, "Evaluate");
            break;
        case TargetStartedEventArgs:
            clocks[target] = e.Timestamp;
            break;
        case TargetFinishedEventArgs t:
            Finish(target, t.ProjectFile, "@" + t.TargetName);
            break;
        case TaskStartedEventArgs:
            clocks[task] = e.Timestamp;
            break;
        case TaskCommandLineEventArgs cl when cl.TaskName == "Csc":
            commands[task] = cl.CommandLine;
            break;
        case BuildMessageEventArgs m when m.Message?.StartsWith("CompilerServer:", StringComparison.Ordinal) == true:
            servers[task] = m.Message;
            break;
        case TaskFinishedEventArgs t:
            commands.Remove(task, out var cmd);
            servers.Remove(task, out var server);
            Finish(task, t.ProjectFile, t.TaskName, cmd, server);
            break;
    }
};
source.Replay(args[0]);
if (clocks.Count != 0 || origin == DateTime.MinValue)
    throw new InvalidDataException("Incomplete build log.");
using var output = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write);
JsonSerializer.Serialize(output, rows);
